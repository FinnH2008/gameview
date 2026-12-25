using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Gameview.Core.Host;

public sealed partial class RealSystem : ISystem
{
    public IReadOnlyList<ProcessInfo> Processes()
    {
        var list = new List<ProcessInfo>();
        foreach (var p in Process.GetProcesses())
        {
            using (p)
            {
                // StartTime ist bei geschützten Prozessen gesperrt; sie bleiben trotzdem in der Liste.
                var started = DateTime.MinValue;
                try { started = p.StartTime.ToUniversalTime(); }
                catch (Exception e) when (e is Win32Exception or InvalidOperationException or NotSupportedException) { }
                try { list.Add(new ProcessInfo(p.Id, p.ProcessName, started)); }
                catch (InvalidOperationException) { }
            }
        }
        return list;
    }

    public IReadOnlyList<int> Pids()
    {
        var processes = Process.GetProcesses();
        var ids = Array.ConvertAll(processes, p => p.Id);
        foreach (var p in processes) p.Dispose();
        return ids;
    }

    public string? PathOf(int pid)
    {
        if (!OperatingSystem.IsWindows()) return UnixPathOf(pid);
        // Mit "limited information" klappt das auch bei Spielen mit Anti-Cheat oder Adminrechten,
        // bei denen Process.MainModule den Zugriff verweigert.
        var handle = OpenProcess(0x1000, false, pid);
        if (handle == 0) return null;
        try
        {
            unsafe
            {
                var size = 1024;
                var buffer = stackalloc char[size];
                return QueryFullProcessImageName(handle, 0, buffer, ref size) ? new string(buffer, 0, size) : null;
            }
        }
        finally { CloseHandle(handle); }
    }

    private static T? With<T>(int pid, Func<Process, T> use)
    {
        try
        {
            using var p = Process.GetProcessById(pid);
            return use(p);
        }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException or ArgumentException or NotSupportedException) { return default; }
    }

    // Unter Linux und macOS darf man eine gesenkte Priorität ohne Adminrechte nicht wieder anheben.
    // Was sich nicht zurücknehmen lässt, wird gar nicht erst geändert.
    public ProcessPriorityClass? GetPriority(int pid) => OperatingSystem.IsWindows() ? With<ProcessPriorityClass?>(pid, p => p.PriorityClass) : null;
    public bool SetPriority(int pid, ProcessPriorityClass priority) => OperatingSystem.IsWindows() && With(pid, p => { p.PriorityClass = priority; return true; });
    public bool RequestClose(int pid) => OperatingSystem.IsWindows() ? With(pid, p => p.CloseMainWindow()) : SysKill(pid, 15) == 0;
    public void Kill(int pid) => With(pid, p => { p.Kill(); return true; });

    public Guid? GetPowerPlan()
    {
        if (OperatingSystem.IsLinux()) return LinuxPlan();
        if (!OperatingSystem.IsWindows() || PowerGetActiveScheme(0, out var ptr) != 0) return null;
        try { return Marshal.PtrToStructure<Guid>(ptr); }
        finally { Marshal.FreeHGlobal(ptr); }
    }

    public bool SetPowerPlan(Guid plan) => OperatingSystem.IsLinux() ? LinuxPlan(plan) : OperatingSystem.IsWindows() && PowerSetActiveScheme(0, in plan) == 0;

    // Beide Funktionen sind nicht offiziell dokumentiert. Fehlen sie, bleibt der Energiemodus, wie er ist.
    public Guid? GetPowerMode()
    {
        if (!OperatingSystem.IsWindows()) return null;
        try { return PowerGetActualOverlayScheme(out var mode) == 0 ? mode : null; }
        catch (EntryPointNotFoundException) { return null; }
    }

    public bool SetPowerMode(Guid mode)
    {
        if (!OperatingSystem.IsWindows()) return false;
        try { return PowerSetActiveOverlayScheme(mode) == 0; }
        catch (EntryPointNotFoundException) { return false; }
    }

    public bool Throttle(int pid, bool on)
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 16299)) return false;
        var handle = OpenProcess(0x0200, false, pid);
        if (handle == 0) return false;
        try
        {
            unsafe
            {
                // Version, betroffene Schalter, Zustand. Ohne Schalter entscheidet wieder Windows.
                var power = stackalloc uint[3] { 1, on ? 1u : 0, on ? 1u : 0 };
                var memory = on ? 2u : 5u; // niedrig oder normal
                var ok = SetProcessInformation(handle, 4, power, 12);
                SetProcessInformation(handle, 0, &memory, 4);
                return ok;
            }
        }
        finally { CloseHandle(handle); }
    }

    public void StayAwake()
    {
        if (OperatingSystem.IsWindows()) SetThreadExecutionState(1 | 2);
        else StayAwakeUnix();
    }

    public bool? ShowsWindow(IReadOnlyList<int> pids) => OperatingSystem.IsWindows() ? WindowsTools.GameWindow(pids) != 0 : null;

    public void Launch(Game game)
    {
        if (!OperatingSystem.IsWindows()) { LaunchUnix(game); return; }
        var info = game.Launch == LaunchKind.StoreApp
            ? new ProcessStartInfo("explorer.exe", $@"shell:AppsFolder\{game.LaunchTarget}")
            : new ProcessStartInfo(game.LaunchTarget, game.LaunchArgs);
        info.UseShellExecute = true; // nötig für steam:// und für Spiele, die Adminrechte anfordern
        if (game.Launch == LaunchKind.Exe) info.WorkingDirectory = Path.GetDirectoryName(game.LaunchTarget)!;
        Process.Start(info)?.Dispose();
    }

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial nint OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, int pid);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseHandle(nint handle);

    [LibraryImport("kernel32.dll", EntryPoint = "QueryFullProcessImageNameW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool QueryFullProcessImageName(nint process, uint flags, char* name, ref int size);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool SetProcessInformation(nint process, int kind, void* data, uint size);

    [LibraryImport("kernel32.dll")]
    private static partial uint SetThreadExecutionState(uint flags);

    [LibraryImport("libc", EntryPoint = "kill")]
    private static partial int SysKill(int pid, int signal);

    [LibraryImport("powrprof.dll")]
    private static partial uint PowerGetActualOverlayScheme(out Guid mode);

    [LibraryImport("powrprof.dll")]
    private static partial uint PowerSetActiveOverlayScheme(Guid mode);

    [LibraryImport("powrprof.dll")]
    private static partial uint PowerGetActiveScheme(nint root, out nint plan);

    [LibraryImport("powrprof.dll")]
    private static partial uint PowerSetActiveScheme(nint root, in Guid plan);
}
