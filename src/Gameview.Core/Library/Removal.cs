using System.Text.RegularExpressions;

namespace Gameview.Core.Library;

/// <summary>Womit ein Spiel gelöscht wird. Gameview löscht nie selbst Dateien, das macht immer der Launcher oder Windows.</summary>
public enum RemovalKind
{
    /// <summary>Geht nicht von hier aus.</summary>
    None,
    /// <summary>Adresse, die den Launcher zum Löschen auffordert.</summary>
    Url,
    /// <summary>Deinstallationsprogramm des Spiels.</summary>
    Program,
    /// <summary>App aus dem Microsoft Store.</summary>
    StoreApp,
    /// <summary>Der Launcher kann es nur in seiner eigenen Bibliothek.</summary>
    Launcher
}

public sealed record Removal(RemovalKind Kind, string Target = "", string Arguments = "")
{
    public static readonly Removal None = new(RemovalKind.None);

    private static readonly string[] Lists =
    [
        @"HKLM\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall", @"HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall", @"HKCU\Software\Microsoft\Windows\CurrentVersion\Uninstall"
    ];

    /// <summary>Der beste Weg für dieses Spiel.</summary>
    public static Removal For(Game g, IRegistry registry)
    {
        if (!g.Installed || g.Emulator is not null || g.Store == "Eigene") return None;
        var id = g.Id[(g.Id.IndexOf(':') + 1)..];
        return g.Id[..Math.Max(0, g.Id.IndexOf(':'))] switch
        {
            "steam" when uint.TryParse(id, out _) => new(RemovalKind.Url, "steam://uninstall/" + id),
            "ubisoft" when uint.TryParse(id, out _) => new(RemovalKind.Url, "uplay://uninstall/" + id),
            "xbox" when PackageFamily.IsMatch(id) => new(RemovalKind.StoreApp, id),
            "epic" => new(RemovalKind.Launcher, "com.epicgames.launcher://store/library"),
            "gog" => Entry(registry, id + "_is1") ?? ByFolder(g, registry) ?? None,
            _ => ByFolder(g, registry) ?? None
        };
    }

    /// <summary>Kennung einer Store-App: Name, Unterstrich, 13 Zeichen Herausgeber.</summary>
    public static readonly Regex PackageFamily = new(@"^[A-Za-z0-9.\-]+_[a-z0-9]{13}$", RegexOptions.CultureInvariant);

    private static Removal? Entry(IRegistry registry, string key) =>
        Lists.Select(l => Parse(registry.Read($@"{l}\{key}", "UninstallString"))).FirstOrDefault(r => r is not null);

    private static Removal? ByFolder(Game g, IRegistry registry)
    {
        if (g.Folders.Count == 0) return null;
        static string Clean(string path) => path.Trim().Trim('"').Replace('/', '\\').TrimEnd('\\');
        var folder = Clean(g.Folders[0]);
        foreach (var list in Lists)
            foreach (var name in registry.SubKeys(list))
                if (registry.Read($@"{list}\{name}", "InstallLocation") is { Length: > 3 } place && Clean(place).Equals(folder, StringComparison.OrdinalIgnoreCase)
                    && Parse(registry.Read($@"{list}\{name}", "UninstallString")) is { } found) return found;
        return null;
    }

    /// <summary>Zerlegt den Befehl aus der Registry. Pfade mit Leerzeichen stehen dort oft ohne Anführungszeichen.</summary>
    public static Removal? Parse(string? command)
    {
        command = command?.Trim();
        if (string.IsNullOrEmpty(command)) return null;
        string file, args;
        if (command[0] == '"')
        {
            var end = command.IndexOf('"', 1);
            if (end < 0) return null;
            (file, args) = (command[1..end], command[(end + 1)..].Trim());
        }
        else
        {
            var end = command.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
            if (end < 0) return null;
            (file, args) = (command[..(end + 4)], command[(end + 4)..].Trim());
        }
        if (!file.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return null;
        // „/I“ würde die Einrichtung öffnen statt zu löschen
        if (file.EndsWith("msiexec.exe", StringComparison.OrdinalIgnoreCase)) args = Regex.Replace(args, @"^/I(?=\s*\{)", "/X", RegexOptions.IgnoreCase);
        return new Removal(RemovalKind.Program, file, args);
    }
}
