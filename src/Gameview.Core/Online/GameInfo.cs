using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Gameview.Core.Online;

public sealed class GameInfo
{
    public uint? AppId { get; set; }
    public string? Cover { get; set; }
    public string? Hero { get; set; }
    public string? Description { get; set; }
    public DateTime Checked { get; set; }

    public string? MusicUrl { get; set; }
    public string? MusicTitle { get; set; }
    public string? MusicLink { get; set; }
    public string? MusicFile { get; set; }
    /// <summary>Wann im Spielordner und wann im Netz gesucht wurde.</summary>
    public DateTime MusicFolderChecked { get; set; }
    public DateTime MusicChecked { get; set; }
}

[JsonSerializable(typeof(Dictionary<string, GameInfo>))]
internal partial class GameInfoJson : JsonSerializerContext;

/// <summary>Sucht Bilder, Beschreibung und Musik zu einem Spiel und merkt sich das Ergebnis.</summary>
public sealed partial class GameInfoService
{
    private static readonly TimeSpan KeepFound = TimeSpan.FromDays(30), KeepMissing = TimeSpan.FromDays(7);
    private readonly string? _file;
    private readonly Fetch _fetch;
    private readonly Lock _gate = new();
    private readonly Dictionary<string, GameInfo> _all = [];

    public GameInfoService(string? file, Fetch? fetch = null)
    {
        _file = file;
        _fetch = fetch ?? Web.Get;
        if (file is null || !File.Exists(file)) return;
        try { _all = JsonSerializer.Deserialize(File.ReadAllText(file), GameInfoJson.Default.DictionaryStringGameInfo) ?? []; }
        catch (JsonException) { } // nur ein Zwischenspeicher: wird neu aufgebaut
    }

    public GameInfo? Get(Game g) { lock (_gate) return _all.GetValueOrDefault(g.Id); }

    private GameInfo Entry(Game g)
    {
        lock (_gate) return _all.TryGetValue(g.Id, out var i) ? i : _all[g.Id] = new GameInfo();
    }

    private void Save()
    {
        if (_file is null) return;
        lock (_gate)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
            File.WriteAllText(_file + ".tmp", JsonSerializer.Serialize(_all, GameInfoJson.Default.DictionaryStringGameInfo));
            File.Move(_file + ".tmp", _file, true);
        }
    }

    public bool NeedsArt(Game g) => g.Emulator is null && (Get(g) is not { } i || DateTime.UtcNow - i.Checked > (i.AppId is null ? KeepMissing : KeepFound));

    public void Apply(Game g)
    {
        if (Get(g) is not { } i) return;
        g.FoundCover = i.Cover;
        g.FoundHero = i.Hero;
    }

    // ---------- Bilder und Beschreibung ----------

    /// <summary>true, wenn es etwas Neues gibt.</summary>
    public async Task<bool> LoadArt(Game g)
    {
        uint? id = g.Id.StartsWith("steam:") && uint.TryParse(g.Id[6..], out var own) ? own : null;
        if (id is null)
        {
            // Bei eigenen Spielen steht im Programm oft Unsinn, der Ordnername hilft dann weiter.
            var names = new List<string> { g.Title };
            if (g.Folders.Count > 0 && FolderTitle(g.Folders[0]) is { } folder) names.Add(folder);
            foreach (var name in names.Where(n => Normalize(n).Length > 1).DistinctBy(Normalize))
            {
                if (await _fetch($"https://store.steampowered.com/api/storesearch/?term={Uri.EscapeDataString(name)}&l={Lang.Steam}&cc={Lang.Country}") is not { } json) return false;
                id = MatchSearch(json, name);
                if (id is not null) break;
            }
        }

        var info = Entry(g);
        if (id is null)
        {
            lock (_gate) { info.AppId = null; info.Checked = DateTime.UtcNow; }
            Save();
            return false;
        }

        var query = $$$"""{"ids":[{"appid":{{{id}}}}],"context":{"language":"{{{Lang.Steam}}}","country_code":"{{{Lang.Country}}}"},"data_request":{"include_assets":true}}""";
        var assets = await _fetch("https://api.steampowered.com/IStoreBrowseService/GetItems/v1/?input_json=" + Uri.EscapeDataString(query));
        var details = await _fetch($"https://store.steampowered.com/api/appdetails?appids={id}&l={Lang.Steam}&cc={Lang.Country}");
        if (assets is null && details is null) return false;
        var (cover, hero) = ReadAssets(assets);
        var (text, screenshot) = ReadDetails(details, id.Value);
        lock (_gate)
        {
            info.AppId = id;
            info.Cover = cover ?? info.Cover;
            info.Hero = hero ?? screenshot ?? info.Hero;
            info.Description = text ?? info.Description;
            info.Checked = DateTime.UtcNow;
        }
        Save();
        Apply(g);
        return true;
    }

    /// <summary>Ordnername als Spieltitel. Persönliche Ordner wie C:\Users\Name gehen niemanden etwas an.</summary>
    internal static string? FolderTitle(string path)
    {
        var parts = path.Split(['\\', '/'], StringSplitOptions.RemoveEmptyEntries);
        var users = Array.FindIndex(parts, p => p.Equals("Users", StringComparison.OrdinalIgnoreCase));
        return parts.Length < 2 || users >= 0 && parts.Length < users + 4 ? null : parts[^1];
    }

    private static readonly HashSet<string> ReleaseWords = ["remastered", "enhanced", "legacy", "edition", "definitive", "complete", "special", "anniversary", "directors", "cut"];

    /// <summary>Nur ein eindeutiger Treffer zählt: lieber kein Cover als ein falsches.</summary>
    internal static uint? MatchSearch(string json, string title)
    {
        var wanted = Normalize(title);
        return Read(json, root =>
        {
            var items = root.GetProperty("items").EnumerateArray().Select(i => (Name: Normalize(Text(i, "name") ?? ""), Id: (uint?)i.GetProperty("id").GetUInt32())).ToList();
            // Manche Spiele heißen im Shop inzwischen "Titel Remastered" oder "Titel Enhanced"
            return items.FirstOrDefault(i => i.Name == wanted).Id
                   ?? items.FirstOrDefault(i => i.Name.StartsWith(wanted + " ") && i.Name[wanted.Length..].Split(' ', StringSplitOptions.RemoveEmptyEntries).All(ReleaseWords.Contains)).Id;
        });
    }

    internal static (string? Cover, string? Hero) ReadAssets(string? json) => Read(json, root =>
    {
        return ItemAssets(root.GetProperty("response").GetProperty("store_items")[0]);
    });

    private static (string? Cover, string? Hero) ItemAssets(JsonElement item)
    {
        if (!item.TryGetProperty("assets", out var a)) return default;
        var format = Text(a, "asset_url_format")!;
        string? Url(string name) => Text(a, name) is { Length: > 0 } f ? "https://shared.akamai.steamstatic.com/store_item_assets/" + format.Replace("${FILENAME}", f) : null;
        return (Url("library_capsule"), Url("library_hero"));
    }

    /// <summary>Alle echten Spiele aus einer Sammelabfrage, ohne Soundtracks, Demos und Werkzeuge.</summary>
    internal static List<OwnedGame>? ReadItems(string? json) => Read(json, root =>
        root.GetProperty("response").GetProperty("store_items").EnumerateArray()
            .Where(i => i.TryGetProperty("success", out var ok) && ok.GetInt32() == 1 && i.TryGetProperty("type", out var t) && t.GetInt32() == 0 && Text(i, "name") is { Length: > 0 })
            .Select(i =>
            {
                var (cover, hero) = ItemAssets(i);
                var text = i.TryGetProperty("basic_info", out var info) ? Text(info, "short_description") : null;
                return new OwnedGame { Id = i.GetProperty("id").GetUInt32(), Title = Text(i, "name")!, Cover = cover, Hero = hero, Description = WebUtility.HtmlDecode(text) };
            }).ToList());

    internal static (string? Text, string? Screenshot) ReadDetails(string? json, uint id) => Read(json, root =>
    {
        var d = root.GetProperty(id.ToString()).GetProperty("data");
        var shot = d.TryGetProperty("screenshots", out var s) && s.GetArrayLength() > 0 ? Text(s[0], "path_full") : null;
        return (WebUtility.HtmlDecode(Text(d, "short_description")), shot);
    });

    private static string? Text(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static T? Read<T>(string? json, Func<JsonElement, T?> read)
    {
        if (json is null) return default;
        try
        {
            using var doc = JsonDocument.Parse(json);
            return read(doc.RootElement);
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException or IndexOutOfRangeException or FormatException) { return default; }
    }

    [GeneratedRegex(@"\b(game of the year|goty|definitive|standard|deluxe|ultimate|complete|gold|premium|digital|windows|pc)( edition)?$|\bedition$")]
    private static partial Regex EditionSuffix();

    public static string Normalize(string title)
    {
        var sb = new StringBuilder();
        foreach (var c in title.Normalize(NormalizationForm.FormKC).ToLowerInvariant())
        {
            if (char.IsLetterOrDigit(c)) sb.Append(c);
            else if (c is '\'' or '’' or '™' or '®' or '©') continue;
            else if (sb.Length > 0 && sb[^1] != ' ') sb.Append(' ');
        }
        // FormKC macht aus ™ die Buchstaben "tm"
        var s = Regex.Replace(sb.ToString(), @"(?<=\w)tm(?=\s|$)", m => title.Contains('™') ? "" : m.Value).Trim();
        var shorter = EditionSuffix().Replace(s, "").Trim();
        return shorter.Length > 0 ? shorter : s;
    }

    // ---------- Musik ----------

    /// <summary>Quelle der Titelmusik: Datei oder Adresse, null wenn es keine gibt.</summary>
    public async Task<string?> LoadMusic(Game g, bool online)
    {
        var info = Entry(g);
        if (info.MusicFile is { } known && File.Exists(known)) return known;
        if (info.MusicFile is not null || DateTime.UtcNow - info.MusicFolderChecked > KeepMissing)
        {
            var file = await Task.Run(() => LocalMusic.Find(g));
            lock (_gate)
            {
                info.MusicFile = file;
                info.MusicFolderChecked = DateTime.UtcNow;
                if (file is not null) (info.MusicTitle, info.MusicLink) = (Path.GetFileNameWithoutExtension(file), null);
            }
            Save();
            if (file is not null) return file;
        }
        if (!online) return null;
        if (DateTime.UtcNow - info.MusicChecked < (info.MusicUrl is null ? KeepMissing : KeepFound)) return info.MusicUrl;
        var json = await _fetch("https://itunes.apple.com/search?media=music&entity=song&limit=100&country=" + Lang.Country + "&term=" + Uri.EscapeDataString(g.Title + " soundtrack"));
        if (json is null) return null;
        var hit = MatchMusic(json, g.Title);
        lock (_gate)
        {
            (info.MusicUrl, info.MusicTitle, info.MusicLink) = hit ?? default;
            info.MusicChecked = DateTime.UtcNow;
        }
        Save();
        return hit?.Url;
    }

    [GeneratedRegex(@"\b(soundtrack|ost|score|game music|music from)\b")]
    private static partial Regex Soundtrack();
    [GeneratedRegex(@"\b(motion picture|film|movie|tv|television|series|netflix|musical|cast|tribute|cover|covers|karaoke|lullaby|piano|lofi|lo fi|remix|remixes|remixed)\b")]
    private static partial Regex NotTheGame();

    internal static (string Url, string Title, string Link)? MatchMusic(string json, string title)
    {
        var wanted = Normalize(title);
        return Read(json, root =>
        {
            var songs = root.GetProperty("results").EnumerateArray().Select(r => new
            {
                Url = Text(r, "previewUrl"), Name = Text(r, "trackName") ?? "", Link = Text(r, "trackViewUrl") ?? "", Album = Words(Text(r, "collectionName") ?? ""),
                Number = r.TryGetProperty("trackNumber", out var n) ? n.GetInt32() : 99
            });
            var best = songs
                .Where(s => s.Url?.StartsWith("https://") == true && (s.Album + " ").StartsWith(wanted + " "))
                // Direkt hinter dem Titel darf kein "2" stehen, sonst wäre es der Nachfolger
                .Where(s => !Regex.IsMatch(s.Album[wanted.Length..], @"^ (\d+|ii|iii|iv|v|vi)\b"))
                .Where(s => Soundtrack().IsMatch(s.Album) && !NotTheGame().IsMatch(s.Album[wanted.Length..]))
                // Erst das Album des Spiels selbst, dann Erweiterungen wie "Titel: Untertitel"
                .OrderBy(s => Extras(s.Album[wanted.Length..], wanted)).ThenBy(s => Rank(Words(s.Name), wanted)).ThenBy(s => s.Number).FirstOrDefault();
            return best is null ? ((string, string, string)?)null : (best.Url!, best.Name, best.Link);
        });
    }

    private static string Words(string s) => Regex.Replace(s.ToLowerInvariant().Replace("'", "").Replace("’", ""), @"[^\p{L}\p{N}]+", " ").Trim();

    private static readonly HashSet<string> AlbumWords =
        ["original", "official", "game", "video", "videogame", "soundtrack", "ost", "score", "music", "from", "the", "deluxe", "edition", "complete", "single", "ep", "main", "theme"];

    private static int Extras(string rest, string title) =>
        rest.Split(' ', StringSplitOptions.RemoveEmptyEntries).Except(title.Split(' ')).Count(w => !AlbumWords.Contains(w));

    private static int Rank(string track, string title) =>
        track.Contains("main theme") || track.Contains("title theme") || track == "main title" ? 0
        : track.Contains("theme") || track.Contains("main menu") ? 1
        : track == title || track.Contains("title") || track.Contains("overture") || track.Contains("menu") ? 2 : 3;
}

/// <summary>Titelmusik, die das Spiel selbst als normale Audiodatei mitbringt.</summary>
public static class LocalMusic
{
    public static readonly string[] Types = [".mp3", ".ogg", ".m4a", ".flac", ".wav", ".wma"];
    private static readonly (string Word, int Rank)[] Words =
        [("maintheme", 0), ("titletheme", 0), ("mainmenu", 1), ("menumusic", 1), ("musicmenu", 1), ("titlescreen", 1), ("theme", 2), ("title", 3), ("menu", 4)];

    public static string? Find(Game g)
    {
        if (g.Folders.Count == 0 || !Directory.Exists(g.Folders[0])) return null;
        var options = new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 6, IgnoreInaccessible = true };
        return new DirectoryInfo(g.Folders[0]).EnumerateFiles("*", options)
            .Take(80_000) // riesige Spiele nicht minutenlang durchsuchen
            // Kurze Dateien sind Geräusche ("menu_click.wav") und keine Musik
            .Where(f => Types.Contains(f.Extension.ToLowerInvariant()) && f.Length > (f.Extension.Equals(".wav", StringComparison.OrdinalIgnoreCase) ? 4_000_000 : 400_000))
            .Select(f => (f.FullName, Rank: Rank(f.Name)))
            .Where(f => f.Rank >= 0).OrderBy(f => f.Rank).ThenBy(f => f.FullName.Length)
            .Select(f => f.FullName).FirstOrDefault();
    }

    private static int Rank(string name)
    {
        var plain = new string(name.ToLowerInvariant().Where(char.IsLetter).ToArray());
        foreach (var (word, rank) in Words) if (plain.Contains(word)) return rank;
        return -1;
    }

    /// <summary>Audiodateien des Nutzers zum Auswählen.</summary>
    public static List<string> Recent(string folder, int count) => !Directory.Exists(folder) ? []
        : new DirectoryInfo(folder).EnumerateFiles("*", new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 4, IgnoreInaccessible = true })
            .Where(f => Types.Contains(f.Extension.ToLowerInvariant())).OrderByDescending(f => f.LastWriteTimeUtc).Take(count).Select(f => f.FullName).ToList();
}
