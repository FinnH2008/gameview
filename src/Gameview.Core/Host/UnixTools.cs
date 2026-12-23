using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using Gameview.Core.Compat;

namespace Gameview.Core.Host;

/// <summary>Die Gegenstücke zu <see cref="WindowsTools"/> für Linux und macOS.</summary>
internal static class UnixTools
{
    private static bool Mac => OperatingSystem.IsMacOS();
    private static string Home => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    public static bool Start(string program, params string[] args)
    {
        if (WindowsRunner.Which(program) is not { } path) return false;
        var info = new ProcessStartInfo(path) { RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var a in args) info.ArgumentList.Add(a);
        try { Process.Start(info)?.Dispose(); return true; }
        catch (Win32Exception) { return false; }
    }

    public static bool Open(string target) => Start(Mac ? "open" : "xdg-open", target);

    private static long _idle, _total;

    private static string? Output(string program, params string[] args)
    {
        if (WindowsRunner.Which(program) is not { } path) return null;
        var info = new ProcessStartInfo(path) { RedirectStandardOutput = true };
        foreach (var a in args) info.ArgumentList.Add(a);
        info.Environment["LC_ALL"] = "C";
        try
        {
            using var p = Process.Start(info)!;
            var text = p.StandardOutput.ReadToEnd();
            p.WaitForExit();
            return text;
        }
        catch (Win32Exception) { return null; }
    }

    /// <summary>ps nennt je Prozess den Anteil an einem Kern, zusammen geteilt durch alle Kerne.</summary>
    public static double MacCpu(string ps, int cores) => Math.Clamp(ps.Split('\n', StringSplitOptions.RemoveEmptyEntries)
        .Sum(l => double.TryParse(l.Trim(), CultureInfo.InvariantCulture, out var v) ? v : 0) / cores, 0, 100);

    /// <summary>Frei ist, was vm_stat als frei, inaktiv oder auf Vorrat geladen führt.</summary>
    public static double MacUsedGb(string vmStat, double totalGb)
    {
        var lines = vmStat.Split('\n');
        var page = long.Parse(new string(lines[0].SkipWhile(c => !char.IsDigit(c)).TakeWhile(char.IsDigit).ToArray()));
        var free = lines.Where(l => l.StartsWith("Pages free:") || l.StartsWith("Pages inactive:") || l.StartsWith("Pages speculative:"))
            .Sum(l => long.Parse(l[(l.IndexOf(':') + 1)..].Trim().TrimEnd('.')));
        return totalGb - free * page / (1024.0 * 1024 * 1024);
    }

    public static double? CpuUsage()
    {
        if (Mac) return Output("ps", "-A", "-o", "%cpu=") is { } ps ? MacCpu(ps, Environment.ProcessorCount) : null;
        if (!File.Exists("/proc/stat")) return null;
        var parts = File.ReadLines("/proc/stat").First().Split(' ', StringSplitOptions.RemoveEmptyEntries).Skip(1).Take(8).Select(long.Parse).ToArray();
        var (idle, total) = (parts[3] + parts[4], parts.Sum());
        var (di, dt) = (idle - _idle, total - _total);
        (_idle, _total) = (idle, total);
        return dt <= 0 ? 0 : Math.Clamp(100.0 * (dt - di) / dt, 0, 100);
    }

    public static (double UsedGb, double TotalGb)? Memory()
    {
        if (Mac)
        {
            var all = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / (1024.0 * 1024 * 1024);
            return Output("vm_stat") is { Length: > 0 } stat ? (MacUsedGb(stat, all), all) : null;
        }
        if (!File.Exists("/proc/meminfo")) return null;
        double Gb(string key) => File.ReadLines("/proc/meminfo").Where(l => l.StartsWith(key + ":"))
            .Select(l => double.Parse(l.Split(' ', StringSplitOptions.RemoveEmptyEntries)[1], CultureInfo.InvariantCulture) / (1024 * 1024)).FirstOrDefault();
        var total = Gb("MemTotal");
        return total > 0 ? (total - Gb("MemAvailable"), total) : null;
    }

    private static string AutostartFile => Mac
        ? Path.Combine(Home, "Library/LaunchAgents/de.gameview.plist")
        : Path.Combine(Environment.GetEnvironmentVariable("XDG_CONFIG_HOME") ?? Path.Combine(Home, ".config"), "autostart/gameview.desktop");

    public static string? Autostart
    {
        get => File.Exists(AutostartFile) ? File.ReadAllText(AutostartFile).Contains("--background") ? "--background" : "" : null;
        set
        {
            if (value is null) { File.Delete(AutostartFile); return; }
            if (Environment.ProcessPath is not { } exe) return;
            Directory.CreateDirectory(Path.GetDirectoryName(AutostartFile)!);
            File.WriteAllText(AutostartFile, Mac ? LaunchAgent(exe, value) : DesktopEntry(exe, value));
        }
    }

    public static string DesktopEntry(string exe, string args) =>
        $"[Desktop Entry]\nType=Application\nName=Gameview\nExec=\"{exe.Replace("\"", "\\\"")}\" {args}\nX-GNOME-Autostart-enabled=true\n";

    private static string LaunchAgent(string exe, string args)
    {
        var list = string.Concat(new[] { exe, args }.Where(a => a.Length > 0).Select(a => $"<string>{System.Security.SecurityElement.Escape(a)}</string>"));
        return $"""
            <?xml version="1.0" encoding="UTF-8"?>
            <plist version="1.0"><dict><key>Label</key><string>de.gameview</string><key>ProgramArguments</key><array>{list}</array><key>RunAtLoad</key><true/></dict></plist>
            """;
    }

    public static void Sleep() { if (Mac) Start("pmset", "sleepnow"); else Start("systemctl", "suspend"); }
    public static void Shutdown() { if (Mac) Start("osascript", "-e", "tell application \"System Events\" to shut down"); else Start("systemctl", "poweroff"); }
    public static void Restart() { if (Mac) Start("osascript", "-e", "tell application \"System Events\" to restart"); else Start("systemctl", "reboot"); }

    public static void Volume(WindowsTools.Volume key)
    {
        if (Mac)
            Start("osascript", "-e", key == WindowsTools.Volume.Mute ? "set volume output muted not (output muted of (get volume settings))"
                : $"set volume output volume ((output volume of (get volume settings)) {(key == WindowsTools.Volume.Up ? "+" : "-")} 6)");
        else if (key == WindowsTools.Volume.Mute) Start("wpctl", "set-mute", "@DEFAULT_AUDIO_SINK@", "toggle");
        else Start("wpctl", "set-volume", "-l", "1.0", "@DEFAULT_AUDIO_SINK@", key == WindowsTools.Volume.Up ? "5%+" : "5%-");
    }

    private static readonly Dictionary<string, string> Files = [];
    private static int _number;

    /// <summary>Die Bedientöne liegen als kleine Dateien bereit, das Abspielen übernimmt das System.</summary>
    public static void Play(byte[] wav)
    {
        var player = Mac ? "afplay" : new[] { "pw-play", "paplay", "aplay" }.FirstOrDefault(p => WindowsRunner.Which(p) is not null);
        if (player is null) return;
        var key = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(wav))[..16];
        lock (Files)
        {
            if (!Files.TryGetValue(key, out var file))
            {
                var folder = Path.Combine(Path.GetTempPath(), "gameview-" + Environment.ProcessId);
                Directory.CreateDirectory(folder);
                File.WriteAllBytes(file = Path.Combine(folder, $"ton{++_number}.wav"), wav);
                Files[key] = file;
            }
            Start(player, file);
        }
    }

    /// <summary>In den Papierkorb, nie endgültig löschen.</summary>
    public static bool Trash(string file)
    {
        var trash = Mac ? Path.Combine(Home, ".Trash")
            : Path.Combine(Environment.GetEnvironmentVariable("XDG_DATA_HOME") ?? Path.Combine(Home, ".local/share"), "Trash/files");
        var name = Path.GetFileName(file);
        var target = Path.Combine(trash, name);
        for (var n = 2; File.Exists(target); n++) target = Path.Combine(trash, $"{Path.GetFileNameWithoutExtension(name)} {n}{Path.GetExtension(name)}");
        try
        {
            Directory.CreateDirectory(trash);
            if (!Mac)
            {
                var info = Path.Combine(Path.GetDirectoryName(trash)!, "info");
                Directory.CreateDirectory(info);
                File.WriteAllText(Path.Combine(info, Path.GetFileName(target) + ".trashinfo"),
                    $"[Trash Info]\nPath={Uri.EscapeDataString(Path.GetFullPath(file)).Replace("%2F", "/")}\nDeletionDate={DateTime.Now:yyyy-MM-ddTHH:mm:ss}\n");
            }
            File.Move(file, target);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }
}
