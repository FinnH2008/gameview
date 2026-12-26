using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Gameview.Core.Library;

/// <summary>Eine alte Konsole. <paramref name="Art"/> ist der Name in der Coversammlung von libretro.</summary>
/// <param name="Unique">Dateiendungen, an denen man die Konsole sicher erkennt.</param>
/// <param name="Other">Endungen, die nur im passenden Ordner zählen.</param>
/// <param name="Cores">Kerne für RetroArch, der beste zuerst.</param>
public sealed record RetroSystem(string Key, string Name, string Art, string[] Folders, string[] Unique, string[] Other, string[] Cores)
{
    public static readonly RetroSystem[] All =
    [
        new("nes", "NES", "Nintendo_-_Nintendo_Entertainment_System", ["nes", "famicom", "fc"], ["nes"], ["zip", "7z"], ["mesen", "nestopia", "fceumm"]),
        new("snes", "Super Nintendo", "Nintendo_-_Super_Nintendo_Entertainment_System", ["snes", "sfc", "super nintendo", "supernintendo"], ["sfc", "smc"], ["zip", "7z"], ["snes9x", "bsnes", "mesen-s"]),
        new("n64", "Nintendo 64", "Nintendo_-_Nintendo_64", ["n64", "nintendo 64"], ["z64", "n64", "v64"], ["zip", "7z"], ["mupen64plus_next", "parallel_n64"]),
        new("gc", "GameCube", "Nintendo_-_GameCube", ["gc", "gamecube", "ngc"], ["gcm", "gcz"], ["iso", "rvz", "ciso", "wia"], ["dolphin"]),
        new("wii", "Wii", "Nintendo_-_Wii", ["wii"], ["wbfs"], ["iso", "rvz", "wia"], ["dolphin"]),
        new("wiiu", "Wii U", "Nintendo_-_Wii_U", ["wiiu", "wii u"], ["wua", "wux"], ["wud", "rpx"], []),
        new("gb", "Game Boy", "Nintendo_-_Game_Boy", ["gb", "gameboy", "game boy"], ["gb"], ["zip", "7z"], ["gambatte", "sameboy", "mgba"]),
        new("gbc", "Game Boy Color", "Nintendo_-_Game_Boy_Color", ["gbc", "gameboy color", "game boy color"], ["gbc"], ["zip", "7z"], ["gambatte", "sameboy", "mgba"]),
        new("gba", "Game Boy Advance", "Nintendo_-_Game_Boy_Advance", ["gba", "gameboy advance", "game boy advance"], ["gba"], ["zip", "7z"], ["mgba", "vba_next"]),
        new("nds", "Nintendo DS", "Nintendo_-_Nintendo_DS", ["nds", "ds", "nintendo ds"], ["nds"], ["zip", "7z"], ["melondsds", "melonds", "desmume"]),
        new("3ds", "Nintendo 3DS", "Nintendo_-_Nintendo_3DS", ["3ds", "n3ds", "nintendo 3ds"], ["3ds", "cci", "cxi"], [], ["citra"]),
        new("ps1", "PlayStation", "Sony_-_PlayStation", ["psx", "ps1", "playstation", "playstation 1"], ["pbp"], ["m3u", "cue", "chd", "iso", "img"], ["mednafen_psx_hw", "swanstation", "pcsx_rearmed"]),
        new("ps2", "PlayStation 2", "Sony_-_PlayStation_2", ["ps2", "playstation 2"], ["cso"], ["iso", "chd", "gz", "bin"], ["pcsx2"]),
        new("ps3", "PlayStation 3", "Sony_-_PlayStation_3", [], [], [], []),
        new("psp", "PSP", "Sony_-_PlayStation_Portable", ["psp"], [], ["iso", "cso", "chd", "pbp"], ["ppsspp"]),
        new("sms", "Master System", "Sega_-_Master_System_-_Mark_III", ["mastersystem", "sms", "master system"], ["sms"], ["zip", "7z"], ["genesis_plus_gx"]),
        new("md", "Mega Drive", "Sega_-_Mega_Drive_-_Genesis", ["megadrive", "genesis", "md", "mega drive"], ["gen", "smd"], ["md", "bin", "zip", "7z"], ["genesis_plus_gx", "picodrive"]),
        new("gg", "Game Gear", "Sega_-_Game_Gear", ["gamegear", "gg", "game gear"], ["gg"], ["zip", "7z"], ["genesis_plus_gx"]),
        new("saturn", "Saturn", "Sega_-_Saturn", ["saturn"], [], ["m3u", "cue", "chd"], ["mednafen_saturn", "kronos", "yabause"]),
        new("dc", "Dreamcast", "Sega_-_Dreamcast", ["dreamcast", "dc"], ["gdi", "cdi"], ["chd", "m3u", "cue"], ["flycast"]),
        new("xbox", "Xbox Classic", "Microsoft_-_Xbox", ["xbox"], ["xiso"], ["iso"], []),
        new("arcade", "Arcade", "MAME", ["arcade", "mame", "fbneo"], [], [], ["fbneo", "mame"]),
    ];

    public static RetroSystem Get(string key) => All.First(s => s.Key == key);
    private static readonly Dictionary<string, RetroSystem> ByFolder = All.SelectMany(s => s.Folders.Select(f => (f, s))).ToDictionary(x => x.f, x => x.s);
    public static RetroSystem? OfFolder(string name) => ByFolder.GetValueOrDefault(name.ToLowerInvariant().Replace('_', ' ')) ?? ByFolder.GetValueOrDefault(name.ToLowerInvariant());
    public static RetroSystem? OfExtension(string ext) => All.FirstOrDefault(s => s.Unique.Contains(ext));
    public bool Takes(string ext) => Unique.Contains(ext) || Other.Contains(ext);
}

/// <param name="Exe">Anfang des Programmnamens in Kleinbuchstaben.</param>
/// <param name="Args">Startoptionen, {0} ist die Spieldatei.</param>
public sealed record Emulator(string Name, string[] Exe, string Args, string[] Systems)
{
    // Eigenständige Emulatoren zuerst, RetroArch springt für den Rest ein
    public static readonly Emulator[] All =
    [
        new("Dolphin", ["dolphin.exe"], "-b -e \"{0}\"", ["gc", "wii"]),
        new("PCSX2", ["pcsx2-qt.exe", "pcsx2-qtx64", "pcsx2.exe"], "-batch -fullscreen -- \"{0}\"", ["ps2"]),
        new("DuckStation", ["duckstation-qt"], "-batch -fullscreen -- \"{0}\"", ["ps1"]),
        new("PPSSPP", ["ppssppwindows64.exe", "ppssppwindows.exe"], "--fullscreen \"{0}\"", ["psp"]),
        new("RPCS3", ["rpcs3.exe"], "--no-gui --fullscreen \"{0}\"", ["ps3"]),
        new("Cemu", ["cemu.exe"], "-f -g \"{0}\"", ["wiiu"]),
        new("xemu", ["xemu.exe"], "-full-screen -dvd_path \"{0}\"", ["xbox"]),
        new("Azahar", ["azahar.exe", "citra-qt.exe"], "\"{0}\"", ["3ds"]),
        new("melonDS", ["melonds.exe"], "-f \"{0}\"", ["nds"]),
        new("mGBA", ["mgba.exe"], "-f \"{0}\"", ["gba", "gbc", "gb"]),
        new("Snes9x", ["snes9x"], "-fullscreen \"{0}\"", ["snes"]),
        new("RetroArch", ["retroarch.exe"], "", [])
    ];

    public bool IsExe(string file) => file.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && Exe.Any(e => file.StartsWith(e, StringComparison.OrdinalIgnoreCase));
}

/// <summary>Wo nach Emulatoren und Spielen gesucht wird.</summary>
/// <param name="Bases">Ordner, in denen Emulatoren oder Spielesammlungen direkt liegen können.</param>
public sealed record RetroPlaces(IReadOnlyList<string> Bases, string Documents, string AppData, string LocalAppData)
{
    public static RetroPlaces Default(IRegistry registry)
    {
        string Special(Environment.SpecialFolder f) => Environment.GetFolderPath(f);
        var home = Special(Environment.SpecialFolder.UserProfile);
        var bases = new List<string>
        {
            Special(Environment.SpecialFolder.ProgramFiles), Special(Environment.SpecialFolder.ProgramFilesX86), Path.Combine(Special(Environment.SpecialFolder.LocalApplicationData), "Programs"),
            Special(Environment.SpecialFolder.ApplicationData), home, Special(Environment.SpecialFolder.MyDocuments), Special(Environment.SpecialFolder.DesktopDirectory), Path.Combine(home, "Downloads")
        };
        if (SteamScanner.FindRoot(registry) is { } steam) bases.Add(Path.Combine(steam, "steamapps", "common"));
        bases.AddRange(DriveInfo.GetDrives().Where(d => d is { IsReady: true, DriveType: DriveType.Fixed or DriveType.Removable }).Select(d => d.RootDirectory.FullName));
        return new RetroPlaces(bases.Where(b => b.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList(), Special(Environment.SpecialFolder.MyDocuments), Special(Environment.SpecialFolder.ApplicationData), Special(Environment.SpecialFolder.LocalApplicationData));
    }
}

/// <summary>Findet installierte Emulatoren und die Spiele dazu. Lädt selbst nichts herunter außer Covern.</summary>
public sealed partial class RetroScanner(RetroPlaces places, IReadOnlyList<string> extra, bool covers) : IStoreScanner
{
    internal const int Limit = 500;
    public string Store => "Retro";
    /// <summary>Hinweis, wenn nicht alles aufgenommen wurde.</summary>
    public string? Note { get; private set; }

    private static readonly EnumerationOptions Flat = new() { IgnoreInaccessible = true }, Deep = new() { IgnoreInaccessible = true, RecurseSubdirectories = true, MaxRecursionDepth = 3 };
    private static readonly string[] Shelves = ["emulator", "emulatoren", "emulators", "emulation", "emudeck", "emus", "retro", "launchbox", "programs"];

    private static IEnumerable<string> Dirs(string dir) => Directory.Exists(dir) ? Safe.Try(() => Directory.EnumerateDirectories(dir, "*", Flat).ToList()) ?? [] : [];
    private static IEnumerable<string> Files(string dir, EnumerationOptions? options = null) => Directory.Exists(dir) ? Safe.Try(() => Directory.EnumerateFiles(dir, "*", options ?? Flat).ToList()) ?? [] : [];
    private static string NameOf(string dir) => Path.GetFileName(dir.TrimEnd('\\', '/')).ToLowerInvariant();

    /// <summary>Gefundene Emulatoren mit dem Pfad ihrer .exe.</summary>
    public IReadOnlyDictionary<Emulator, string> FindEmulators()
    {
        var found = new Dictionary<Emulator, string>();
        void Look(string dir)
        {
            foreach (var file in Files(dir))
                foreach (var e in Emulator.All)
                    if (e.IsExe(Path.GetFileName(file))) found.TryAdd(e, file);
        }
        bool Known(string dir) => Emulator.All.Any(e => NameOf(dir).Contains(e.Name, StringComparison.OrdinalIgnoreCase)) || NameOf(dir).Contains("citra");
        void Try(string dir)
        {
            if (!Known(dir)) return;
            Look(dir);
            foreach (var sub in Dirs(dir)) Look(sub);
        }
        foreach (var dir in places.Bases.SelectMany(Dirs))
        {
            Try(dir);
            if (!Shelves.Contains(NameOf(dir))) continue;
            foreach (var sub in Dirs(dir)) { Try(sub); if (Shelves.Contains(NameOf(sub))) foreach (var third in Dirs(sub)) Try(third); }
        }
        return found;
    }

    public IEnumerable<Game> Scan()
    {
        Note = null;
        var emulators = FindEmulators();
        if (emulators.Count == 0) return [];
        var roms = new Dictionary<string, (RetroSystem System, string? Title)>(StringComparer.OrdinalIgnoreCase);

        // 1. Was die Emulatoren selbst schon kennen
        var retroArch = emulators.FirstOrDefault(e => e.Key.Name == "RetroArch").Value;
        if (retroArch is not null)
            foreach (var home in new[] { Path.GetDirectoryName(retroArch)!, Path.Combine(places.AppData, "RetroArch") })
                foreach (var list in Files(Path.Combine(home, "playlists")).Where(f => f.EndsWith(".lpl")))
                    foreach (var (path, title, system) in Safe.Try(() => Playlist(list)) ?? []) roms.TryAdd(path, (system, title));
        foreach (var (e, exe) in emulators)
            foreach (var (dir, deep) in ConfiguredFolders(e, exe)) Collect(dir, deep, e.Systems.Select(RetroSystem.Get).ToArray(), roms);

        // 2. Übliche Sammelordner und die des Nutzers
        var roots = places.Bases.SelectMany(Dirs).Where(d => NameOf(d) is "roms" or "rom")
            .Concat(places.Bases.SelectMany(Dirs).Where(d => Shelves.Contains(NameOf(d))).SelectMany(Dirs).Where(d => NameOf(d) is "roms" or "rom"))
            .Concat(emulators.Values.Select(e => Path.Combine(Path.GetDirectoryName(e)!, "roms"))).Concat(extra);
        foreach (var root in roots.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (RetroSystem.OfFolder(NameOf(root)) is { } only) Collect(root, true, [only], roms);
            else
            {
                Collect(root, false, [], roms);
                foreach (var dir in Dirs(root)) Collect(dir, true, RetroSystem.OfFolder(NameOf(dir)) is { } s ? [s] : [], roms);
            }
        }

        var games = new List<Game>();
        foreach (var group in roms.GroupBy(r => r.Value.System))
        {
            var starter = Starter(group.Key, emulators);
            if (starter is not { } start) continue; // ohne passenden Emulator nicht startbar
            var list = group.Select(r => (Path: r.Key, Title: r.Value.Title is { Length: > 0 } t ? Clean(t) : Clean(Path.GetFileNameWithoutExtension(r.Key)), Raw: r.Value.Title ?? Path.GetFileNameWithoutExtension(r.Key)))
                .Where(r => r.Title.Length > 0 && !Extra().IsMatch(r.Raw)).OrderBy(r => r.Title, StringComparer.OrdinalIgnoreCase).DistinctBy(r => r.Title, StringComparer.OrdinalIgnoreCase).ToList();
            if (list.Count > Limit) Note = T($"Bei {group.Key.Name} zeigt Gameview nur die ersten {Limit} von {list.Count} Spielen");
            games.AddRange(list.Take(Limit).Select(r => Make(group.Key, r.Title, r.Raw, r.Path, start.Emulator, start.Exe, start.Args)));
        }
        if (emulators.FirstOrDefault(e => e.Key.Name == "RPCS3") is { Key: { } rpcs3 } p3)
            games.AddRange((Safe.Try(() => PlayStation3(Path.GetDirectoryName(p3.Value)!).ToList()) ?? []).Select(g => Make(RetroSystem.Get("ps3"), g.Title, g.Title, g.Boot, rpcs3, p3.Value, rpcs3.Args)));
        return games;
    }

    private Game Make(RetroSystem system, string title, string raw, string path, Emulator emulator, string exe, string args) => new()
    {
        Id = $"retro:{system.Key}:{Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(path.ToLowerInvariant())))[..16]}",
        Store = system.Name, Title = title, Emulator = emulator.Name, Launch = LaunchKind.Exe, LaunchTarget = exe, LaunchArgs = string.Format(args, path), Folders = [Path.GetDirectoryName(exe)!],
        Cover = covers ? CoverUrl(system, raw) : null
    };

    /// <summary>Die Sammlung benennt Bilder nach dem vollen Namen der Datei, verbotene Zeichen werden zu Unterstrichen.</summary>
    internal static string CoverUrl(RetroSystem system, string raw) =>
        $"https://raw.githubusercontent.com/libretro-thumbnails/{system.Art}/master/Named_Boxarts/{Uri.EscapeDataString(Forbidden().Replace(raw, "_"))}.png";

    private (Emulator Emulator, string Exe, string Args)? Starter(RetroSystem system, IReadOnlyDictionary<Emulator, string> found)
    {
        foreach (var e in Emulator.All.Where(e => e.Systems.Contains(system.Key)))
            if (found.TryGetValue(e, out var exe)) return (e, exe, e.Args);
        if (found.FirstOrDefault(e => e.Key.Name == "RetroArch") is not { Key: { } ra } arch) return null;
        foreach (var home in new[] { Path.GetDirectoryName(arch.Value)!, Path.Combine(places.AppData, "RetroArch") })
            foreach (var core in system.Cores)
            {
                var dll = Path.Combine(home, "cores", core + "_libretro.dll");
                if (File.Exists(dll)) return (ra, arch.Value, $"-f -L \"{dll}\" \"{{0}}\"");
            }
        return null;
    }

    private static void Collect(string dir, bool deep, RetroSystem[] systems, Dictionary<string, (RetroSystem, string?)> into)
    {
        foreach (var file in Files(dir, deep ? Deep : Flat))
        {
            var ext = Path.GetExtension(file).TrimStart('.').ToLowerInvariant();
            if (ext.Length == 0) continue;
            var system = systems.Length switch
            {
                0 => RetroSystem.OfExtension(ext),
                1 => systems[0].Takes(ext) ? systems[0] : null,
                _ => systems.FirstOrDefault(s => s.Unique.Contains(ext)) ?? (systems.Any(s => s.Key == "wii") && systems.Any(s => s.Takes(ext)) ? DiscType(file) : systems.FirstOrDefault(s => s.Takes(ext)))
            };
            // Zu einer .cue gehören .bin-Dateien, zu einer .m3u die einzelnen CDs
            if (system is null || ext is "bin" or "img" && File.Exists(Path.ChangeExtension(file, ".cue"))) continue;
            into.TryAdd(file, (system, null));
        }
    }

    /// <summary>GameCube und Wii teilen sich Endungen, die Kennung steht im Kopf der Datei.</summary>
    private static RetroSystem? DiscType(string file) => Safe.Try(() =>
    {
        using var s = File.OpenRead(file);
        var head = new byte[0x60];
        if (s.ReadAtLeast(head, head.Length, false) < head.Length) return null;
        uint Big(int at) => System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(head.AsSpan(at));
        var rvz = Big(0) is 0x52565A01 or 0x57494101; // "RVZ\1" und "WIA\1"
        return rvz ? RetroSystem.Get(Big(0x48) == 2 ? "wii" : "gc") : RetroSystem.Get(Big(0x18) == 0x5D1C9EA3 ? "wii" : "gc");
    });

    // ---- Einstellungen der Emulatoren ----

    private IEnumerable<(string Dir, bool Deep)> ConfiguredFolders(Emulator e, string exe)
    {
        var home = Path.GetDirectoryName(exe)!;
        string[] files = e.Name switch
        {
            "Dolphin" => [Path.Combine(home, "User", "Config", "Dolphin.ini"), Path.Combine(places.Documents, "Dolphin Emulator", "Config", "Dolphin.ini"), Path.Combine(places.AppData, "Dolphin Emulator", "Config", "Dolphin.ini")],
            "PCSX2" => [Path.Combine(home, "inis", "PCSX2.ini"), Path.Combine(places.Documents, "PCSX2", "inis", "PCSX2.ini")],
            "DuckStation" => [Path.Combine(home, "settings.ini"), Path.Combine(places.Documents, "DuckStation", "settings.ini"), Path.Combine(places.LocalAppData, "DuckStation", "settings.ini")],
            _ => []
        };
        foreach (var file in files.Where(File.Exists))
        {
            var lines = Safe.Try(() => File.ReadAllLines(file)) ?? [];
            var deepDolphin = lines.Any(l => l.Replace(" ", "").Equals("RecursiveISOPaths=True", StringComparison.OrdinalIgnoreCase));
            var section = "";
            foreach (var line in lines)
            {
                if (line.StartsWith('[')) { section = line.Trim('[', ']', ' '); continue; }
                var at = line.IndexOf('=');
                if (at < 0) continue;
                string key = line[..at].Trim(), value = line[(at + 1)..].Trim();
                if (value.Length == 0) continue;
                if (key.StartsWith("ISOPath") && key != "ISOPaths" && section == "General") yield return (value, deepDolphin);
                if (section == "GameList" && key is "Paths" or "RecursivePaths" && section == "GameList") yield return (Path.IsPathFullyQualified(value) ? value : Path.Combine(home, value), key == "RecursivePaths");
            }
        }
    }

    internal static List<(string Path, string Title, RetroSystem System)> Playlist(string file)
    {
        var system = RetroSystem.All.FirstOrDefault(s => s.Art.Replace('_', ' ').Equals(Path.GetFileNameWithoutExtension(file).Replace('_', ' '), StringComparison.OrdinalIgnoreCase));
        if (system is null && Path.GetFileNameWithoutExtension(file).StartsWith("FBNeo", StringComparison.OrdinalIgnoreCase)) system = RetroSystem.Get("arcade");
        var result = new List<(string, string, RetroSystem)>();
        if (system is null) return result;
        using var doc = JsonDocument.Parse(File.ReadAllText(file));
        foreach (var item in doc.RootElement.GetProperty("items").EnumerateArray())
        {
            var path = item.GetProperty("path").GetString() ?? "";
            var real = path.Split('#')[0]; // Spiel innerhalb eines Archivs
            if (path.Length > 0 && File.Exists(real)) result.Add((path, item.GetProperty("label").GetString() ?? "", system));
        }
        return result;
    }

    // ---- PlayStation 3 ----

    private static IEnumerable<(string Title, string Boot)> PlayStation3(string home)
    {
        var folders = Dirs(Path.Combine(home, "dev_hdd0", "game")).ToList();
        var list = new[] { Path.Combine(home, "config", "games.yml"), Path.Combine(home, "games.yml") }.FirstOrDefault(File.Exists);
        if (list is not null)
            foreach (var line in File.ReadAllLines(list))
                if (line.IndexOf(": ", StringComparison.Ordinal) is > 0 and var at) folders.Add(Path.Combine(line[(at + 2)..].Trim().Trim('"'), "PS3_GAME"));
        var seen = new HashSet<string>();
        foreach (var dir in folders)
        {
            string boot = Path.Combine(dir, "USRDIR", "EBOOT.BIN"), info = Path.Combine(dir, "PARAM.SFO");
            if (!File.Exists(boot) || !File.Exists(info)) continue;
            if (Safe.Try(() => Sfo(File.ReadAllBytes(info))) is not { } sfo || sfo.GetValueOrDefault("CATEGORY") is "GD" or null) continue; // GD = nur ein Update
            if (sfo.GetValueOrDefault("TITLE") is { Length: > 0 } title && seen.Add(title)) yield return (title.ReplaceLineEndings(" "), boot);
        }
    }

    /// <summary>Kennblatt eines PlayStation-Spiels.</summary>
    internal static Dictionary<string, string> Sfo(byte[] d)
    {
        int Int(int at) => BitConverter.ToInt32(d, at);
        int Short(int at) => BitConverter.ToUInt16(d, at);
        var result = new Dictionary<string, string>();
        if (Int(0) != 0x46535000) return result;
        int keys = Int(8), data = Int(12), count = Int(16);
        for (var i = 0; i < count; i++)
        {
            var at = 20 + i * 16;
            if (Short(at + 2) != 0x0204) continue; // nur Text
            var key = keys + Short(at);
            var end = Array.IndexOf(d, (byte)0, key);
            result[Encoding.UTF8.GetString(d, key, end - key)] = Encoding.UTF8.GetString(d, data + Int(at + 12), Int(at + 4)).TrimEnd('\0');
        }
        return result;
    }

    // ---- Namen ----

    [GeneratedRegex(@"[&*/:`<>?\\|""]")]
    private static partial Regex Forbidden();
    [GeneratedRegex(@"\s*[\(\[][^\)\]]*[\)\]]")]
    private static partial Regex Tags();
    [GeneratedRegex(@"\((Disc|Disk|CD|Side) ?([2-9]|B)|\(Track|\[BIOS\]|\(Demo|\(Beta|^scph|^bios", RegexOptions.IgnoreCase)]
    private static partial Regex Extra();
    [GeneratedRegex(@"^(.*?), (The|A|An|Der|Die|Das|Le|La|Les)\b(.*)$")]
    private static partial Regex Article();

    /// <summary>„Legend of Zelda, The - A Link to the Past (USA)“ wird „The Legend of Zelda: A Link to the Past“.</summary>
    public static string Clean(string name)
    {
        var s = Tags().Replace(name, "").Replace('_', ' ').Trim();
        if (Article().Match(s) is { Success: true } m) s = $"{m.Groups[2].Value} {m.Groups[1].Value}{m.Groups[3].Value}";
        return Regex.Replace(s.Replace(" - ", ": "), @"\s+", " ").Trim();
    }
}
