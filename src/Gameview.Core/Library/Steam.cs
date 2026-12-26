namespace Gameview.Core.Library;

public sealed class SteamScanner(IRegistry registry) : IStoreScanner
{
    public string Store => "Steam";

    public static string? FindRoot(IRegistry registry)
    {
        var root = registry.Read(@"HKCU\Software\Valve\Steam", "SteamPath")
                   ?? registry.Read(@"HKLM\SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath");
        return root is null ? null : Path.GetFullPath(root);
    }

    public IEnumerable<Game> Scan()
    {
        if (FindRoot(registry) is not { } root) yield break;

        var played = ReadPlaytime(root);
        foreach (var library in Libraries(root))
        {
            var apps = Path.Combine(library, "steamapps");
            if (!Directory.Exists(apps)) continue;
            foreach (var file in Directory.EnumerateFiles(apps, "appmanifest_*.acf"))
            {
                if (Safe.Try(() => ReadManifest(root, apps, file, played)) is { } game) yield return game;
            }
        }
    }

    private static IEnumerable<string> Libraries(string root)
    {
        var found = new List<string> { root };
        var file = Path.Combine(root, "steamapps", "libraryfolders.vdf");
        if (File.Exists(file) && Vdf.Parse(File.ReadAllText(file))["libraryfolders"] is { } folders)
        {
            foreach (var (key, entry) in folders.Children)
            {
                if (!int.TryParse(key, out _)) continue;
                var path = entry.Value ?? entry.Text("path"); // altes Format: direkter Pfad
                if (path.Length > 0) found.Add(Path.GetFullPath(path));
            }
        }
        return found.Distinct(StringComparer.OrdinalIgnoreCase);
    }

    private static Game? ReadManifest(string root, string apps, string file, Dictionary<string, (long Minutes, long Last)> played)
    {
        var app = Vdf.Parse(File.ReadAllText(file))["AppState"];
        if (app is null) return null;
        var id = app.Text("appid");
        var name = app.Text("name");
        if (!uint.TryParse(id, out _) || name.Length == 0 || IsTool(id, name)) return null;
        if (!int.TryParse(app.Text("StateFlags"), out var flags) || (flags & 4) == 0) return null; // 4 = vollständig installiert

        played.TryGetValue(id, out var p);
        string? cover = LocalArt(root, id, "library_600x900.jpg"), hero = LocalArt(root, id, "library_hero.jpg");
        return new Game
        {
            WeakArt = cover is null || hero is null, // neuere Spiele liegen unter anderen Adressen als den geratenen
            Id = "steam:" + id,
            Store = "Steam",
            Title = name,
            Launch = LaunchKind.Uri,
            LaunchTarget = "steam://rungameid/" + id,
            Folders = [Path.Combine(apps, "common", app.Text("installdir"))],
            Size = long.TryParse(app.Text("SizeOnDisk"), out var size) && size > 0 ? size : null,
            Cover = cover ?? $"https://cdn.cloudflare.steamstatic.com/steam/apps/{id}/library_600x900.jpg",
            Hero = hero ?? $"https://cdn.cloudflare.steamstatic.com/steam/apps/{id}/library_hero.jpg",
            PlaySeconds = p.Minutes * 60,
            LastPlayed = p.Last > 0 ? DateTimeOffset.FromUnixTimeSeconds(p.Last).UtcDateTime : null
        };
    }

    /// <summary>Alle Spiele, die Steam auf diesem PC kennt, mit Spielzeit. Auch nicht installierte.</summary>
    public static Dictionary<uint, (long Seconds, DateTime? Last)> KnownApps(string root)
    {
        var result = new Dictionary<uint, (long, DateTime?)>();
        // Für jedes Spiel in der Bibliothek liegen hier Bilder
        var cache = Path.Combine(root, "appcache", "librarycache");
        if (Directory.Exists(cache))
            foreach (var entry in Directory.EnumerateFileSystemEntries(cache))
                if (uint.TryParse(Path.GetFileName(entry).Split('_', '.')[0], out var id)) result[id] = default;
        foreach (var (key, p) in ReadPlaytime(root))
            if (uint.TryParse(key, out var id)) result[id] = (p.Item1 * 60, p.Item2 > 0 ? DateTimeOffset.FromUnixTimeSeconds(p.Item2).UtcDateTime : null);
        return result;
    }

    /// <summary>Laufende Downloads in Prozent.</summary>
    public static Dictionary<uint, int> Downloads(string root)
    {
        var result = new Dictionary<uint, int>();
        foreach (var apps in Libraries(root).Select(l => Path.Combine(l, "steamapps")).Where(Directory.Exists))
            foreach (var file in Directory.EnumerateFiles(apps, "appmanifest_*.acf"))
            {
                if (Safe.Try(() => Vdf.Parse(File.ReadAllText(file)))?["AppState"] is not { } app || !uint.TryParse(app.Text("appid"), out var id)) continue;
                if (!int.TryParse(app.Text("StateFlags"), out var flags) || (flags & 4) != 0) continue;
                long.TryParse(app.Text("BytesToDownload"), out var total);
                long.TryParse(app.Text("BytesDownloaded"), out var done);
                result[id] = total > 0 ? (int)Math.Clamp(100 * done / total, 0, 100) : 0;
            }
        return result;
    }

    internal static bool IsTool(string id, string name) =>
        id == "228980" || name.StartsWith("Proton ") || name.StartsWith("Steam Linux Runtime") || name == "Steamworks Common Redistributables";

    // Steam hat die Ablage mehrfach geändert: <id>_datei, <id>/datei und <id>/<hash>/datei.
    private static string? LocalArt(string root, string id, string name)
    {
        var cache = Path.Combine(root, "appcache", "librarycache");
        var flat = Path.Combine(cache, $"{id}_{name}");
        if (File.Exists(flat)) return flat;
        var dir = Path.Combine(cache, id);
        return Directory.Exists(dir)
            ? Directory.EnumerateFiles(dir, name, SearchOption.AllDirectories).FirstOrDefault()
            : null;
    }

    private static Dictionary<string, (long, long)> ReadPlaytime(string root)
    {
        var result = new Dictionary<string, (long, long)>();
        var users = Path.Combine(root, "userdata");
        if (!Directory.Exists(users)) return result;
        foreach (var user in Directory.EnumerateDirectories(users))
        {
            var file = Path.Combine(user, "config", "localconfig.vdf");
            if (!File.Exists(file)) continue;
            var apps = Safe.Try(() => Vdf.Parse(File.ReadAllText(file)))
                ?["UserLocalConfigStore"]?["Software"]?["Valve"]?["Steam"]?["apps"];
            if (apps is null) continue;
            foreach (var (id, app) in apps.Children)
            {
                long.TryParse(app.Text("Playtime"), out var minutes);
                long.TryParse(app.Text("LastPlayed"), out var last);
                var old = result.GetValueOrDefault(id);
                result[id] = (Math.Max(old.Item1, minutes), Math.Max(old.Item2, last));
            }
        }
        return result;
    }
}
