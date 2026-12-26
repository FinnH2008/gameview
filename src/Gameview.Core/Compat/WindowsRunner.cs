using System.Diagnostics;

namespace Gameview.Core.Compat;

/// <summary>Startet Windows-Programme auf Linux (Proton über umu, sonst Wine) und macOS (Game Porting Toolkit oder Wine).</summary>
public sealed class WindowsRunner(ToolStore tools, string prefixes, Func<string, string?>? find = null)
{
    private readonly Func<string, string?> _find = find ?? Which;

    public ToolStore Tools => tools;
    public Tool? Wanted { get; init; } = ToolCatalog.RunnerHere;
    /// <summary>Das Windows-Steam läuft mit seinem eigenen Wine, egal was sonst benutzt wird.</summary>
    public WindowsSteam? Steam { get; init; }
    public WindowsSteam12? Steam12 { get; init; }

    public static string? Which(string name) => (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
        .Select(d => Path.Combine(d, name)).FirstOrDefault(File.Exists);

    /// <summary>Jedes Programm bekommt seine eigene kleine Windows-Umgebung, damit sich nichts in die Quere kommt.</summary>
    public string Prefix(string id) => Path.Combine(prefixes, string.Concat(id.Select(c => char.IsAsciiLetterOrDigit(c) || c is '-' ? c : '_')));

    private bool Umu => Wanted == ToolCatalog.Umu && tools.Has(ToolCatalog.Umu) && _find("python3") is not null;

    /// <summary>Was gerade benutzt würde, für die Anzeige. Null = nichts da, erst laden.</summary>
    public string? Current => Umu ? "Proton (GE)" : Wanted is { } t && t != ToolCatalog.Umu && tools.Has(t) ? $"{t.Title} {t.Version}" : _find("wine") is not null ? T("Wine des Systems") : null;

    /// <summary>Befehl samt Umgebung. Null, wenn noch kein Laufzeitwerkzeug da ist.</summary>
    public ProcessStartInfo? Command(string exe, IEnumerable<string> args, string prefix, string gameId = "umu-default")
    {
        // Alles in der Umgebung von Steam muss genau wie Steam selbst laufen, sonst verweigert Wine den Start
        if (Steam is { Ready: true } s && prefix == s.Prefix) return s.Command([exe, .. args]);
        // Hier startet die App selbst ihr Steam, ihr reichen die Argumente für steam.exe
        if (Steam12 is { Ready: true } t && prefix == t.Prefix) return t.Command(args).GetAwaiter().GetResult();
        var command = Base();
        if (command is null) return null;
        var info = new ProcessStartInfo(command.Value.File) { UseShellExecute = false };
        foreach (var a in command.Value.Args) info.ArgumentList.Add(a);
        if (exe.EndsWith(".msi", StringComparison.OrdinalIgnoreCase)) { info.ArgumentList.Add("msiexec"); info.ArgumentList.Add("/i"); }
        info.ArgumentList.Add(exe);
        foreach (var a in args) info.ArgumentList.Add(a);
        foreach (var (key, value) in Environment_(prefix, gameId)) info.Environment[key] = value;
        if (Path.GetDirectoryName(exe) is { Length: > 0 } dir && Directory.Exists(dir)) info.WorkingDirectory = dir;
        Directory.CreateDirectory(prefix);
        return info;
    }

    private (string File, string[] Args)? Base()
    {
        string? program = Umu ? tools.PathOf(ToolCatalog.Umu)
            : Wanted is { } t && t != ToolCatalog.Umu && tools.Has(t) ? tools.PathOf(t)
            : _find("wine");
        if (program is null) return null;
        // GameMode hebt Takt und Priorität an, solange das Spiel läuft
        return _find("gamemoderun") is { } boost ? (boost, [program]) : (program, []);
    }

    public Dictionary<string, string> Environment_(string prefix, string gameId)
    {
        var env = new Dictionary<string, string> { ["WINEPREFIX"] = prefix, ["WINEDEBUG"] = "-all" };
        if (Umu) { env["PROTONPATH"] = "GE-Proton"; env["GAMEID"] = gameId; }
        else if (Wanted == ToolCatalog.Gptk || Wanted == ToolCatalog.WineMac) { env["WINEMSYNC"] = "1"; env["WINEESYNC"] = "1"; env["ROSETTA_ADVERTISE_AVX"] = "1"; }
        return env;
    }

    /// <summary>Befehlszeile für Programme, die Wine selbst davorsetzen sollen (legendary).</summary>
    public string? Wrapper => Base() is { } b ? string.Join(' ', b.Args.Prepend(b.File).Select(p => "'" + p.Replace("'", "'\\''") + "'")) : null;

    /// <summary>Nach einer Installation: die Programme, die als Spiel in Frage kommen, das größte zuerst.</summary>
    public static List<string> Programs(string prefix)
    {
        var drive = Path.Combine(prefix, "drive_c");
        if (!Directory.Exists(drive)) drive = Path.Combine(prefix, "pfx", "drive_c");
        if (!Directory.Exists(drive)) return [];
        var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, MaxRecursionDepth = 4, AttributesToSkip = FileAttributes.ReparsePoint };
        string[] skip = ["unins", "setup", "redist", "vcredist", "dxsetup", "crashhandler", "crashreport", "dotnet", "installer", "unitycrash"];
        return Directory.EnumerateDirectories(drive)
            .Where(d => !Path.GetFileName(d).Equals("windows", StringComparison.OrdinalIgnoreCase) && !Path.GetFileName(d).Equals("users", StringComparison.OrdinalIgnoreCase))
            .SelectMany(d => Directory.EnumerateFiles(d, "*.exe", options))
            .Where(f => !skip.Any(s => Path.GetFileName(f).Contains(s, StringComparison.OrdinalIgnoreCase))
                        && !f.Contains("Internet Explorer") && !f.Contains("Windows Media Player") && !f.Contains("Windows NT"))
            .OrderByDescending(f => new FileInfo(f).Length).Take(8).ToList();
    }
}
