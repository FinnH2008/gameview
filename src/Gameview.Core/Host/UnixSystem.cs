using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Gameview.Core.Compat;

namespace Gameview.Core.Host;

/// <summary>Was Linux und macOS anders machen.</summary>
public sealed partial class RealSystem
{
    // Die Energieprofile von Linux werden wie Windows-Energiepläne behandelt, dann gilt dasselbe Merken und Zurückstellen.
    private static readonly (string Profile, Guid Plan)[] Profiles =
    [
        ("performance", Optimizer.HighPerformance),
        ("balanced", new("381b4222-f694-41f0-9685-ff5bb260df2e")),
        ("power-saver", new("a1841308-3541-4fab-bc81-f71556f20b4a"))
    ];

    /// <summary>Startet Windows-Programme. Null unter Windows.</summary>
    public WindowsRunner? Runner { get; init; }

    private static Guid? LinuxPlan()
    {
        var now = Output("powerprofilesctl", "get")?.Trim();
        var hit = Profiles.FirstOrDefault(p => p.Profile == now);
        return hit.Profile is null ? null : hit.Plan;
    }

    private static bool LinuxPlan(Guid plan) =>
        Profiles.FirstOrDefault(p => p.Plan == plan).Profile is { } name && Output("powerprofilesctl", "set", name) is not null;

    private static string? Output(string program, params string[] args)
    {
        if (WindowsRunner.Which(program) is not { } path) return null;
        var info = new ProcessStartInfo(path) { RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var a in args) info.ArgumentList.Add(a);
        try
        {
            using var p = Process.Start(info)!;
            var text = p.StandardOutput.ReadToEndAsync();
            if (!p.WaitForExit(3000)) { p.Kill(true); return null; }
            return p.ExitCode == 0 ? text.Result : null;
        }
        catch (Win32Exception) { return null; }
    }

    private Process? _awake;

    private void StayAwakeUnix()
    {
        if (_awake is { HasExited: false }) return;
        _awake?.Dispose();
        _awake = null;
        var (program, args) = OperatingSystem.IsMacOS()
            ? ("caffeinate", new[] { "-u", "-d", "-i", "-t", "30" })
            : ("systemd-inhibit", new[] { "--what=idle:sleep", "--who=Gameview", "--why=Spiel läuft", "sleep", "30" });
        if (WindowsRunner.Which(program) is not { } path) return;
        var info = new ProcessStartInfo(path) { RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var a in args) info.ArgumentList.Add(a);
        try { _awake = Process.Start(info); }
        catch (Win32Exception) { }
    }

    private static string? UnixPathOf(int pid)
    {
        var (executable, command, environment) = OperatingSystem.IsMacOS() ? MacProcess(pid) : LinuxProcess(pid);
        if (executable is null) return null;
        if (!WinePaths.IsWine(executable)) return executable;
        // Hinter Wine steckt das eigentliche Spiel in der Befehlszeile
        var prefix = environment.FirstOrDefault(v => v.StartsWith("WINEPREFIX=", StringComparison.Ordinal))?[11..];
        return WinePaths.Program(command, prefix) ?? executable;
    }

    private static (string?, string[], string[]) LinuxProcess(int pid)
    {
        static string[] Parts(string file)
        {
            try { return File.ReadAllText(file).Split('\0', StringSplitOptions.RemoveEmptyEntries); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
        }
        try
        {
            var executable = File.ResolveLinkTarget($"/proc/{pid}/exe", false)?.FullName;
            if (executable is null || !WinePaths.IsWine(executable)) return (executable, [], []);
            return (executable, Parts($"/proc/{pid}/cmdline"), Parts($"/proc/{pid}/environ"));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return (null, [], []); }
    }

    private static unsafe (string?, string[], string[]) MacProcess(int pid)
    {
        var name = stackalloc int[3] { 1 /* CTL_KERN */, 49 /* KERN_PROCARGS2 */, pid };
        var buffer = new byte[1 << 18];
        nint size = buffer.Length;
        fixed (byte* data = buffer)
            if (sysctl(name, 3, data, &size, 0, 0) != 0) return (null, [], []);
        var (executable, command, environment) = ParseProcArgs(buffer.AsSpan(0, (int)size));
        // Der Pfad in den Argumenten ist der, mit dem gestartet wurde, also vielleicht relativ
        var path = stackalloc byte[4096];
        var length = proc_pidpath(pid, path, 4096);
        return (length > 0 ? Encoding.UTF8.GetString(path, length) : executable, command, environment);
    }

    /// <summary>Aufbau bei macOS: Anzahl der Argumente, Programmpfad, Füllnullen, Argumente, Umgebung.</summary>
    public static (string? Executable, string[] Command, string[] Environment) ParseProcArgs(ReadOnlySpan<byte> data)
    {
        if (data.Length < 5) return (null, [], []);
        var count = BitConverter.ToInt32(data);
        data = data[4..];
        var end = data.IndexOf((byte)0);
        if (end <= 0) return (null, [], []);
        var executable = Encoding.UTF8.GetString(data[..end]);
        data = data[end..].TrimStart((byte)0);
        var parts = new List<string>();
        while (data.Length > 0)
        {
            end = data.IndexOf((byte)0);
            if (end == 0) break;
            parts.Add(Encoding.UTF8.GetString(end < 0 ? data : data[..end]));
            data = end < 0 ? default : data[(end + 1)..];
        }
        var args = Math.Clamp(count, 0, parts.Count);
        return (executable, parts.Take(args).ToArray(), parts.Skip(args).ToArray());
    }

    private void LaunchUnix(Game game)
    {
        ProcessStartInfo info;
        if (game.WindowsProgram && game.Arguments is null)
        {
            var args = game.LaunchArgs.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            info = Runner?.Command(game.LaunchTarget, args, game.Prefix ?? Runner.Prefix(game.Id))
                   ?? throw new InvalidOperationException(T("Zum Starten von Windows-Spielen fehlt Proton oder Wine."));
        }
        else if (game.Launch == LaunchKind.Uri) info = new ProcessStartInfo(game.LaunchTarget) { UseShellExecute = true };
        else if (OperatingSystem.IsMacOS() && game.LaunchTarget.EndsWith(".app", StringComparison.OrdinalIgnoreCase))
        {
            info = new ProcessStartInfo("open");
            info.ArgumentList.Add(game.LaunchTarget);
        }
        else
        {
            info = game.Arguments is null ? new ProcessStartInfo(game.LaunchTarget, game.LaunchArgs) : new ProcessStartInfo(game.LaunchTarget);
            foreach (var a in game.Arguments ?? []) info.ArgumentList.Add(a);
            foreach (var (key, value) in game.Environment ?? new Dictionary<string, string>()) info.Environment[key] = value;
            if (info.Environment.TryGetValue("WINEPREFIX", out var prefix) && prefix is not null) Directory.CreateDirectory(prefix);
            if (Path.GetDirectoryName(game.LaunchTarget) is { Length: > 0 } dir && Directory.Exists(dir)) info.WorkingDirectory = dir;
        }
        // Adressen wie steam:// öffnet ein schon laufendes Programm, dort kämen Variablen nie an
        if (!info.UseShellExecute)
            foreach (var (key, value) in Tuned?.Invoke(game) ?? new Dictionary<string, string>()) info.Environment[key] = value;
        Process.Start(info)?.Dispose();
    }

    /// <summary>Leistungseinstellungen des Spiels als Umgebungsvariablen.</summary>
    public Func<Game, IReadOnlyDictionary<string, string>>? Tuned { get; init; }

    [LibraryImport("libproc")]
    private static unsafe partial int proc_pidpath(int pid, byte* buffer, uint size);

    [LibraryImport("libc", SetLastError = true)]
    private static unsafe partial int sysctl(int* name, uint count, byte* old, nint* oldSize, nint @new, nint newSize);
}
