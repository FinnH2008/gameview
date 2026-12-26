using System.Text;
using System.Text.Json;
using Gameview.Core.Online;

namespace Gameview.Core.Library;

public sealed record Trophy(string Id, string Name, string Text, bool Hidden, string? Icon, string? IconGray)
{
    public DateTime? Unlocked { get; init; }
    /// <summary>Wie viele Spieler sie haben, in Prozent.</summary>
    public double? Percent { get; init; }
    public bool Rare => Percent is > 0 and < 10;
}

/// <param name="Game">Name laut Steam.</param>
/// <param name="At">Ortszeit.</param>
public sealed record UnlockedTrophy(uint App, string Game, Trophy Trophy, DateTime At);

/// <summary>
/// Steam-Erfolge aus den Dateien, die Steam selbst auf diesem PC ablegt. Braucht weder Schlüssel noch öffentliches Profil.
/// Wie selten ein Erfolg ist, verrät Steam öffentlich.
/// </summary>
public sealed class SteamTrophies(string? root, Func<ulong?> account, Fetch? fetch = null) : ITrophySource
{
    public bool Remote => false;
    public bool Covers(Game g) => AppOf(g) is not null;
    public IReadOnlyList<Trophy> Known(Game g) => AppOf(g) is { } app ? Of(app) : [];
    async Task<IReadOnlyList<Trophy>> ITrophySource.Fetch(Game g) => AppOf(g) is { } app ? await WithRarity(app, await Task.Run(() => Of(app))) : [];

    private const ulong IdBase = 76561197960265728;
    private readonly Fetch _fetch = fetch ?? Web.Get;
    private readonly Dictionary<uint, Dictionary<string, double>> _percent = [];
    private string Folder => Path.Combine(root!, "appcache", "stats");
    private string? Progress(uint app) => account() is { } id && id > IdBase ? Path.Combine(Folder, $"UserGameStats_{id - IdBase}_{app}.bin") : null;

    public static uint? AppOf(Game g) => g.Id.StartsWith("steam:") && uint.TryParse(g.Id[6..], out var id) ? id : null;

    /// <summary>Alle Erfolge eines Spiels. Leer, wenn es keine hat oder Steam sie hier noch nie geladen hat.</summary>
    public IReadOnlyList<Trophy> Of(uint app) => root is null ? [] : Safe.Try(() => Read(app)) ?? [];

    private List<Trophy>? Read(uint app)
    {
        var schema = Path.Combine(Folder, $"UserGameStatsSchema_{app}.bin");
        if (!File.Exists(schema)) return null;
        var stats = BinaryVdf.Parse(ReadShared(schema))[app.ToString()]?["stats"];
        var mine = Progress(app) is { } file && File.Exists(file) ? BinaryVdf.Parse(ReadShared(file))["cache"] : null;
        var list = new List<Trophy>();
        foreach (var (stat, node) in stats?.Children ?? [])
        {
            if (node["bits"] is not { } bits) continue;
            long.TryParse(mine?[stat]?.Text("data"), out var done);
            foreach (var (bit, a) in bits.Children)
            {
                if (!int.TryParse(bit, out var n) || n is < 0 or > 31 || a.Text("name") is not { Length: > 0 } id) continue;
                var show = a["display"];
                DateTime? at = null;
                if ((done >> n & 1) != 0)
                    at = long.TryParse(mine?[stat]?["AchievementTimes"]?.Text(bit), out var time) && time > 0 ? DateTimeOffset.FromUnixTimeSeconds(time).UtcDateTime : DateTime.UnixEpoch;
                string? Image(string key) => show?.Text(key) is { Length: > 0 } hash && !hash.Contains('/')
                    ? $"https://cdn.cloudflare.steamstatic.com/steamcommunity/public/images/apps/{app}/{hash}" : null;
                list.Add(new Trophy(id, Local(show?["name"]) ?? id, Local(show?["desc"]) ?? "", show?.Text("hidden") == "1", Image("icon"), Image("icon_gray")) { Unlocked = at });
            }
        }
        return list;
    }

    private static string? Local(Vdf? text) => text is null ? null
        : text.Value is { Length: > 0 } plain ? plain
        : new[] { Lang.Steam, "english" }.Select(text.Text).FirstOrDefault(t => t.Length > 0) ?? text.Children.Where(c => c.Key != "token").Select(c => c.Value.Value).FirstOrDefault(v => v is { Length: > 0 });

    // Steam hält die Dateien während des Spiels offen
    private static byte[] ReadShared(string file)
    {
        using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var data = new byte[stream.Length];
        stream.ReadExactly(data);
        return data;
    }

    /// <summary>Dieselbe Liste mit Seltenheit, oder unverändert, wenn Steam nicht antwortet.</summary>
    public async Task<IReadOnlyList<Trophy>> WithRarity(uint app, IReadOnlyList<Trophy> list)
    {
        if (list.Count == 0) return list;
        Dictionary<string, double>? known;
        lock (_percent) known = _percent.GetValueOrDefault(app);
        if (known is null)
        {
            if (await _fetch($"https://api.steampowered.com/ISteamUserStats/GetGlobalAchievementPercentagesForApp/v2/?gameid={app}") is not { } json) return list;
            known = Safe.Try(() => ReadRarity(json)) ?? [];
            lock (_percent) _percent[app] = known;
        }
        return list.Select(t => known.TryGetValue(t.Id, out var p) ? t with { Percent = p } : t).ToList();
    }

    public static Dictionary<string, double> ReadRarity(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var result = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        foreach (var a in doc.RootElement.GetProperty("achievementpercentages").GetProperty("achievements").EnumerateArray())
        {
            // Steam liefert die Zahl mal als Text, mal als Zahl
            var p = a.GetProperty("percent");
            if (double.TryParse(p.ValueKind == JsonValueKind.String ? p.GetString() : p.GetRawText(), System.Globalization.CultureInfo.InvariantCulture, out var value)) result[a.GetProperty("name").GetString()!] = value;
        }
        return result;
    }

    /// <summary>Alles, was in einem Jahr freigeschaltet wurde, über alle Spiele hinweg.</summary>
    public async Task<IReadOnlyList<UnlockedTrophy>> InYear(int year, bool online)
    {
        if (root is null || account() is not { } id || id <= IdBase || !Directory.Exists(Folder)) return [];
        var result = new List<UnlockedTrophy>();
        foreach (var file in Directory.EnumerateFiles(Folder, $"UserGameStats_{id - IdBase}_*.bin"))
        {
            // Vor dem Jahreswechsel zuletzt geschrieben: da kann nichts Neues drinstehen
            if (File.GetLastWriteTime(file).Year < year || !uint.TryParse(Path.GetFileNameWithoutExtension(file).Split('_')[^1], out var app)) continue;
            var schema = Path.Combine(Folder, $"UserGameStatsSchema_{app}.bin");
            if (!File.Exists(schema)) continue;
            var name = Safe.Try(() => BinaryVdf.Parse(ReadShared(schema))[app.ToString()]?.Text("gamename")) is { Length: > 0 } n ? n : T("Steam-Spiel");
            result.AddRange(Of(app).Where(t => t.Unlocked?.ToLocalTime().Year == year).Select(t => new UnlockedTrophy(app, name, t, t.Unlocked!.Value.ToLocalTime())));
        }
        if (!online) return result;
        // Seltenheit nur für die fleißigsten Spiele nachfragen
        var rated = new List<UnlockedTrophy>();
        foreach (var (group, i) in result.GroupBy(t => t.App).OrderByDescending(g => g.Count()).Select((g, i) => (g, i)))
        {
            var list = i < 10 ? await WithRarity(group.Key, group.Select(t => t.Trophy).ToList()) : group.Select(t => t.Trophy).ToList();
            rated.AddRange(group.Zip(list, (t, trophy) => t with { Trophy = trophy }));
        }
        return rated;
    }
}

/// <summary>Valves Binärformat, in dem Steam seine Zwischenspeicher ablegt.</summary>
public static class BinaryVdf
{
    public static Vdf Parse(byte[] data)
    {
        var pos = 0;
        return Block(data, ref pos, 0);
    }

    private static Vdf Block(byte[] d, ref int pos, int depth)
    {
        if (depth > 32) throw new FormatException("Zu tief verschachtelt");
        var node = new Vdf();
        while (pos < d.Length)
        {
            var type = d[pos++];
            if (type is 8 or 11) break;
            var key = Text(d, ref pos);
            node.Children[key] = type switch
            {
                0 => Block(d, ref pos, depth + 1),
                1 => new Vdf(Text(d, ref pos)),
                2 or 4 or 6 => new Vdf(BitConverter.ToInt32(Take(d, ref pos, 4)).ToString()),
                3 => new Vdf(BitConverter.ToSingle(Take(d, ref pos, 4)).ToString(System.Globalization.CultureInfo.InvariantCulture)),
                7 => new Vdf(BitConverter.ToUInt64(Take(d, ref pos, 8)).ToString()),
                10 => new Vdf(BitConverter.ToInt64(Take(d, ref pos, 8)).ToString()),
                _ => throw new FormatException($"Unbekannter Typ {type}")
            };
        }
        return node;
    }

    private static ReadOnlySpan<byte> Take(byte[] d, ref int pos, int count)
    {
        if (pos + count > d.Length) throw new FormatException("Datei endet mittendrin");
        pos += count;
        return d.AsSpan(pos - count, count);
    }

    private static string Text(byte[] d, ref int pos)
    {
        var end = Array.IndexOf(d, (byte)0, pos);
        if (end < 0) throw new FormatException("Datei endet mittendrin");
        var s = Encoding.UTF8.GetString(d, pos, end - pos);
        pos = end + 1;
        return s;
    }
}
