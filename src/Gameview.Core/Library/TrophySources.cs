using System.Globalization;
using System.Text.Json;
using System.Xml.Linq;
using Gameview.Core.Compat;

namespace Gameview.Core.Library;

/// <summary>Woher die Trophäen eines Spiels kommen.</summary>
public interface ITrophySource
{
    bool Covers(Game g);
    /// <summary>Muss übers Netz fragen und kennt von sich aus nur den letzten Stand.</summary>
    bool Remote { get; }
    /// <summary>Sofort und ohne Netz.</summary>
    IReadOnlyList<Trophy> Known(Game g);
    /// <summary>Der neueste Stand samt Seltenheit, soweit erreichbar.</summary>
    Task<IReadOnlyList<Trophy>> Fetch(Game g);
}

/// <summary>Letzter Stand der Trophäen, die nur übers Netz zu haben sind.</summary>
public sealed class TrophyCache(string? folder)
{
    private sealed record Page(DateTime At, IReadOnlyList<Trophy> List);
    private readonly Dictionary<string, Page> _pages = [];

    private string? FileOf(string id) => folder is null ? null : Path.Combine(folder, string.Concat(id.Select(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' ? c : '_')) + ".json");

    private Page? Get(string id)
    {
        lock (_pages)
        {
            if (_pages.TryGetValue(id, out var known)) return known;
            if (FileOf(id) is not { } file || !File.Exists(file) || Safe.Try(() => JsonSerializer.Deserialize<Page>(File.ReadAllText(file))) is not { List: not null } read) return null;
            return _pages[id] = read;
        }
    }

    public IReadOnlyList<Trophy> Of(string id) => Get(id)?.List ?? [];
    public bool Fresher(string id, TimeSpan age) => Get(id) is { } p && DateTime.UtcNow - p.At < age;

    public void Put(string id, IReadOnlyList<Trophy> list)
    {
        var page = new Page(DateTime.UtcNow, list);
        lock (_pages)
        {
            _pages[id] = page;
            if (FileOf(id) is not { } file) return;
            Safe.Try(() => { Directory.CreateDirectory(folder!); File.WriteAllText(file, JsonSerializer.Serialize(page)); return ""; });
        }
    }

    /// <summary>Nach dem Abmelden bleibt nichts zurück.</summary>
    public void Clear(string start)
    {
        lock (_pages)
        {
            foreach (var id in _pages.Keys.Where(k => k.StartsWith(start)).ToList()) _pages.Remove(id);
            if (folder is null || !Directory.Exists(folder)) return;
            foreach (var file in Directory.EnumerateFiles(folder, start.Replace(':', '_') + "*.json").ToList()) Safe.Try(() => { File.Delete(file); return ""; });
        }
    }
}

/// <summary>GOG Galaxy führt je Spiel eine kleine Datenbank. Sie liegt auf diesem PC, es braucht also weder Netz noch Anmeldung.</summary>
/// <param name="root">Ordner „Applications“ von Galaxy.</param>
public sealed class GogTrophies(string? root) : ITrophySource
{
    public static string? DefaultRoot => OperatingSystem.IsWindows() ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GOG.com", "Galaxy", "Applications") : null;

    public bool Remote => false;
    public bool Covers(Game g) => root is not null && g.Id.StartsWith("gog:");
    public Task<IReadOnlyList<Trophy>> Fetch(Game g) => Task.Run(() => Known(g));

    public IReadOnlyList<Trophy> Known(Game g)
    {
        if (Safe.Try(() => Database(g)) is not { } file) return [];
        // Der Aufbau ist nirgends beschrieben und kann sich ändern: nehmen, was da ist
        return Safe.Try(() => Sqlite.Read(file, "SELECT * FROM achievement").Select(Read).OfType<Trophy>().ToList()) ?? [];
    }

    private string? Database(Game g)
    {
        // Welche Kennung das Spiel bei Galaxy hat, steht neben dem Spiel
        var client = g.Folders.Select(f => Path.Combine(f, $"goggame-{g.Id["gog:".Length..]}.info")).Where(File.Exists).Select(f =>
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(f), new JsonDocumentOptions { AllowTrailingCommas = true });
            return doc.RootElement.TryGetProperty("clientId", out var id) ? id.ToString() : null;
        }).FirstOrDefault();
        if (string.IsNullOrEmpty(client) || !client.All(char.IsAsciiDigit)) return null;
        var players = Path.Combine(root!, client, "Gameplay");
        // Mehrere Konten auf einem PC: das zuletzt benutzte
        return Directory.Exists(players) ? Directory.EnumerateFiles(players, "gameplay.db", SearchOption.AllDirectories).MaxBy(File.GetLastWriteTimeUtc) : null;
    }

    private static Trophy? Read(Dictionary<string, string?> row)
    {
        string? Text(params string[] names) => names.Select(n => row.GetValueOrDefault(n)).FirstOrDefault(v => !string.IsNullOrEmpty(v));
        string? Link(params string[] names) => Text(names) is { } u && u.StartsWith("https://") ? u : null;
        if (Text("key", "achievement_key", "id") is not { } key) return null;
        return new Trophy(key, Text("name") ?? key, Text("description") ?? "", Text("visible_while_locked", "visible") is "0" or "false", Link("image_url_unlocked"), Link("image_url_locked"))
        {
            Unlocked = Moment(Text("unlock_time", "date_unlocked")),
            Percent = double.TryParse(Text("rarity"), CultureInfo.InvariantCulture, out var p) && p is > 0 and <= 100 ? p : null
        };
    }

    /// <summary>Mal Text, mal Sekunden seit 1970. 0 und leer heißen: noch offen.</summary>
    internal static DateTime? Moment(string? text)
    {
        if (string.IsNullOrWhiteSpace(text) || text == "0") return null;
        if (long.TryParse(text, out var seconds)) return seconds > 0 ? DateTimeOffset.FromUnixTimeSeconds(seconds > 100_000_000_000 ? seconds / 1000 : seconds).UtcDateTime : null;
        return DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var at) && at.Year > 1980 ? at.UtcDateTime : null;
    }
}

/// <summary>Epic verrät Trophäen nur angemeldeten Spielern. Das erledigt legendary.</summary>
public sealed class EpicTrophies(Legendary epic, TrophyCache cache) : ITrophySource
{
    public bool Remote => true;
    public bool Covers(Game g) => g.Id.StartsWith("epic:") && epic is { Ready: true, SignedIn: true };
    public IReadOnlyList<Trophy> Known(Game g) => cache.Of(g.Id);

    public async Task<IReadOnlyList<Trophy>> Fetch(Game g)
    {
        if (cache.Fresher(g.Id, TimeSpan.FromMinutes(2))) return Known(g);
        if (await epic.Achievements(g.Id["epic:".Length..]) is not { } text) return Known(g);
        var list = Safe.Try(() => Parse(text));
        if (list is not null) cache.Put(g.Id, list);
        return list ?? Known(g);
    }

    /// <summary>Leer, wenn das Spiel keine hat.</summary>
    internal static List<Trophy> Parse(string text)
    {
        var start = text.IndexOf('{');
        if (start < 0) return [];
        using var doc = JsonDocument.Parse(text[start..]);
        var list = new List<Trophy>();
        foreach (var group in new[] { "completed", "in_progress", "uninitiated", "hidden" })
        {
            if (!doc.RootElement.TryGetProperty(group, out var items) || items.ValueKind != JsonValueKind.Array) continue;
            foreach (var a in items.EnumerateArray())
            {
                string? Text(string name) => a.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
                if (Text("name") is not { Length: > 0 } id) continue;
                var icon = Text("icon_link") is { } link && link.StartsWith("https://") ? link : null;
                var done = a.TryGetProperty("unlocked", out var u) && u.ValueKind == JsonValueKind.True;
                double? percent = a.TryGetProperty("rarity", out var r) && r.ValueKind == JsonValueKind.Object && r.TryGetProperty("percent", out var p) && p.TryGetDouble(out var value) && value > 0 ? value : null;
                list.Add(new Trophy(id, Text("display_name") ?? id, Text("description") ?? "", group == "hidden", icon, icon)
                {
                    Unlocked = done ? GogTrophies.Moment(Text("unlock_date")) ?? DateTime.UnixEpoch : null, Percent = percent
                });
            }
        }
        return list;
    }
}

/// <summary>Erfolge für Spiele aus dem Microsoft Store und dem Game Pass.</summary>
public sealed class XboxTrophies(Online.XboxLive live, TrophyCache cache) : ITrophySource
{
    public bool Remote => true;
    public bool Covers(Game g) => g.Id.StartsWith("xbox:") && live.SignedIn;
    public IReadOnlyList<Trophy> Known(Game g) => cache.Of(g.Id);

    public async Task<IReadOnlyList<Trophy>> Fetch(Game g)
    {
        if (cache.Fresher(g.Id, TimeSpan.FromMinutes(2)) || TitleOf(g) is not { } title || await live.Achievements(title) is not { } list) return Known(g);
        cache.Put(g.Id, list);
        return list;
    }

    /// <summary>Die Nummer des Spiels bei Xbox steht in seiner Konfiguration, als Hexadezimalzahl.</summary>
    internal static uint? TitleOf(Game g) => g.Folders.Select(f => Path.Combine(f, "MicrosoftGame.config")).Where(File.Exists)
        .Select(f => Safe.Try(() => XDocument.Load(f).Descendants().FirstOrDefault(e => e.Name.LocalName == "TitleId")?.Value.Trim()))
        .Select(t => uint.TryParse(t?.Replace("0x", ""), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var id) && id > 0 ? id : (uint?)null).FirstOrDefault(id => id is not null);
}
