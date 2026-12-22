using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Gameview.Core.Library;

public sealed class GogScanner(IRegistry registry) : IStoreScanner
{
    public string Store => "GOG";

    public IEnumerable<Game> Scan()
    {
        const string root = @"HKLM\SOFTWARE\WOW6432Node\GOG.com\Games";
        foreach (var id in registry.SubKeys(root))
        {
            var key = $@"{root}\{id}";
            var exe = registry.Read(key, "exe");
            if (!string.IsNullOrEmpty(registry.Read(key, "dependsOn")) || string.IsNullOrEmpty(exe) || !File.Exists(exe)) continue;
            yield return new Game
            {
                Id = "gog:" + id,
                Store = Store,
                Title = registry.Read(key, "gameName") ?? Path.GetFileNameWithoutExtension(exe),
                Launch = LaunchKind.Exe,
                LaunchTarget = exe,
                LaunchArgs = registry.Read(key, "launchParam") ?? "",
                Folders = [registry.Read(key, "path") is { Length: > 0 } p ? p : Path.GetDirectoryName(exe)!],
                IconExe = exe
            };
        }
    }
}

public sealed class UbisoftScanner(IRegistry registry) : IStoreScanner
{
    public string Store => "Ubisoft Connect";

    public IEnumerable<Game> Scan()
    {
        const string root = @"HKLM\SOFTWARE\WOW6432Node\Ubisoft\Launcher\Installs";
        foreach (var id in registry.SubKeys(root))
        {
            var dir = registry.Read($@"{root}\{id}", "InstallDir")?.TrimEnd('/', '\\');
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) continue;
            var uninstall = $@"HKLM\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\Uplay Install {id}";
            yield return new Game
            {
                Id = "ubisoft:" + id,
                Store = Store,
                Title = registry.Read(uninstall, "DisplayName") ?? new DirectoryInfo(dir).Name,
                Launch = LaunchKind.Uri,
                LaunchTarget = $"uplay://launch/{id}/0",
                Folders = [Path.GetFullPath(dir)],
                IconExe = ExeGuess.Largest(dir)
            };
        }
    }
}

public sealed partial class EaScanner(IRegistry registry) : IStoreScanner
{
    public string Store => "EA App";

    public IEnumerable<Game> Scan()
    {
        foreach (var root in new[] { @"HKLM\SOFTWARE\WOW6432Node\EA Games", @"HKLM\SOFTWARE\EA Games", @"HKLM\SOFTWARE\WOW6432Node\Origin Games" })
        foreach (var name in registry.SubKeys(root))
        {
            var key = $@"{root}\{name}";
            var dir = registry.Read(key, "Install Dir") ?? registry.Read(key, "InstallDir");
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) continue;
            var exe = Safe.Try(() => FromInstallerData(dir)) ?? ExeGuess.Largest(dir);
            if (exe is null) continue;
            yield return new Game
            {
                Id = "ea:" + name,
                Store = Store,
                Title = (registry.Read(key, "DisplayName") ?? name).Replace("™", "").Replace("®", "").Trim(),
                Launch = LaunchKind.Exe, // EA-Spiele starten die EA App bei Bedarf selbst
                LaunchTarget = exe,
                Folders = [Path.GetFullPath(dir)],
                IconExe = exe
            };
        }
    }

    private static string? FromInstallerData(string dir)
    {
        var file = Path.Combine(dir, "__Installer", "installerdata.xml");
        if (!File.Exists(file)) return null;
        return XDocument.Load(file).Descendants("launcher")
            .Where(l => l.Element("trial")?.Value is not "1")
            .Select(l => l.Element("filePath")?.Value ?? "")
            .Select(p => Path.Combine(dir, RegistryPrefix().Replace(p, "").TrimStart('\\')))
            .FirstOrDefault(File.Exists);
    }

    [GeneratedRegex(@"^\[[^\]]*\]")]
    private static partial Regex RegistryPrefix();
}

public sealed partial class BattleNetScanner(IRegistry registry) : IStoreScanner
{
    public string Store => "Battle.net";

    // Kennung aus dem Uninstall-Eintrag -> Startcode des Battle.net-Clients
    private static readonly Dictionary<string, string> Codes = new()
    {
        ["wow"] = "WoW", ["wow_classic"] = "WoWC", ["wow_classic_era"] = "WoWC", ["hs_beta"] = "WTCG", ["prometheus"] = "Pro",
        ["fenris"] = "Fen", ["osi"] = "OSI", ["diablo3"] = "D3", ["s1"] = "S1", ["s2"] = "S2", ["heroes"] = "Hero",
        ["w3"] = "W3", ["auks"] = "AUKS", ["anbs"] = "ANBS"
    };

    public IEnumerable<Game> Scan()
    {
        const string root = @"HKLM\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall";
        var client = registry.Read($@"{root}\Battle.net", "InstallLocation");
        foreach (var name in registry.SubKeys(root))
        {
            var key = $@"{root}\{name}";
            var match = Uid().Match(registry.Read(key, "UninstallString") ?? "");
            var dir = registry.Read(key, "InstallLocation");
            if (!match.Success || match.Groups[1].Value == "battle.net" || string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) continue;
            var exe = ExeGuess.Largest(dir);
            var clientExe = client is null ? null : Path.Combine(client, "Battle.net.exe");
            var viaClient = clientExe is not null && File.Exists(clientExe) && Codes.ContainsKey(match.Groups[1].Value);
            if (!viaClient && exe is null) continue;
            yield return new Game
            {
                Id = "battlenet:" + match.Groups[1].Value,
                Store = Store,
                Title = registry.Read(key, "DisplayName") ?? name,
                Launch = LaunchKind.Exe,
                LaunchTarget = viaClient ? clientExe! : exe!,
                LaunchArgs = viaClient ? $"--exec=\"launch {Codes[match.Groups[1].Value]}\"" : "",
                Folders = [Path.GetFullPath(dir)],
                IconExe = exe
            };
        }
    }

    [GeneratedRegex(@"Battle\.net.*--uid=([\w.]+)", RegexOptions.IgnoreCase)]
    private static partial Regex Uid();
}

/// <summary>Spiele aus dem Microsoft Store und dem Game Pass, erkennbar an der MicrosoftGame.config.</summary>
public sealed class XboxScanner(IRegistry registry) : IStoreScanner
{
    public string Store => "Xbox";

    public IEnumerable<Game> Scan()
    {
        const string root = @"HKCU\Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\Repository\Packages";
        foreach (var package in registry.SubKeys(root))
        {
            var dir = registry.Read($@"{root}\{package}", "PackageRootFolder");
            if (string.IsNullOrEmpty(dir) || !File.Exists(Path.Combine(dir, "MicrosoftGame.config"))) continue;
            if (Safe.Try(() => Read(package, dir)) is { } game) yield return game;
        }
    }

    private Game? Read(string package, string dir)
    {
        var parts = package.Split('_'); // Name_Version_Architektur_Ressource_Herausgeber
        if (parts.Length < 5) return null;
        var family = $"{parts[0]}_{parts[^1]}";
        var app = XDocument.Load(Path.Combine(dir, "AppxManifest.xml")).Descendants()
            .FirstOrDefault(e => e.Name.LocalName == "Application")?.Attribute("Id")?.Value;
        if (app is null) return null;

        var visuals = XDocument.Load(Path.Combine(dir, "MicrosoftGame.config")).Descendants()
            .FirstOrDefault(e => e.Name.LocalName == "ShellVisuals");
        var title = visuals?.Attribute("DefaultDisplayName")?.Value;
        if (string.IsNullOrEmpty(title) || title.StartsWith("ms-resource")) title = parts[0].Split('.')[^1];
        string? Art(string name) => visuals?.Attribute(name)?.Value is { } v && File.Exists(Path.Combine(dir, v)) ? Path.Combine(dir, v) : null;

        // Der Paketordner ist oft nur eine Verknüpfung auf X:\XboxGames\<Spiel>\Content.
        var folders = new List<string> { dir };
        if (Safe.Try(() => Directory.ResolveLinkTarget(dir, true)?.FullName) is { } target) folders.Add(target);
        return new Game
        {
            Id = "xbox:" + family,
            Store = Store,
            Title = title,
            WeakArt = true, // nur quadratische Logos
            Launch = LaunchKind.StoreApp,
            LaunchTarget = $"{family}!{app}",
            Folders = folders,
            Cover = Art("Square480x480Logo") ?? Art("Square150x150Logo"),
            Hero = Art("SplashScreenImage")
        };
    }
}

internal static class ExeGuess
{
    private static readonly string[] Ignore = ["unins", "crash", "setup", "install", "redist", "helper", "report", "easyanticheat", "battleye", "launcher"];

    /// <summary>Die größte .exe im Spielordner ist fast immer das Spiel selbst.</summary>
    public static string? Largest(string dir) => Safe.Try(() =>
        new DirectoryInfo(dir)
            .EnumerateFiles("*.exe", new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 3, IgnoreInaccessible = true })
            .Where(f => !Ignore.Any(i => f.Name.Contains(i, StringComparison.OrdinalIgnoreCase)))
            .MaxBy(f => f.Length)?.FullName);
}
