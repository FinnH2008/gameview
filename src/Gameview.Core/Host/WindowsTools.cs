using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace Gameview.Core.Host;

/// <summary>Kleinere Windows-Funktionen. Auf anderen Systemen ohne Wirkung.</summary>
public static partial class WindowsTools
{
    // ---- Auslastung ----
    private static long _idle, _total;

    /// <summary>CPU-Auslastung in Prozent seit dem letzten Aufruf.</summary>
    public static double? CpuUsage()
    {
        if (!OperatingSystem.IsWindows()) return UnixTools.CpuUsage();
        if (!GetSystemTimes(out var idle, out var kernel, out var user)) return null;
        var total = kernel + user; // kernel enthält die Leerlaufzeit
        var (di, dt) = (idle - _idle, total - _total);
        (_idle, _total) = (idle, total);
        return dt <= 0 ? 0 : Math.Clamp(100.0 * (dt - di) / dt, 0, 100);
    }

    public static (double UsedGb, double TotalGb)? Memory()
    {
        if (!OperatingSystem.IsWindows()) return UnixTools.Memory();
        var m = new MemoryStatus { Length = (uint)Marshal.SizeOf<MemoryStatus>() };
        if (!GlobalMemoryStatusEx(ref m)) return null;
        const double gb = 1024 * 1024 * 1024;
        return ((m.TotalPhys - m.AvailPhys) / gb, m.TotalPhys / gb);
    }

    // ---- Autostart ----
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    /// <summary>Startoptionen beim Hochfahren, null = kein Autostart.</summary>
    public static string? Autostart
    {
        get
        {
            if (!OperatingSystem.IsWindows()) return UnixTools.Autostart;
            using var k = Registry.CurrentUser.OpenSubKey(RunKey);
            return k?.GetValue("Gameview") is string s ? s[(s.LastIndexOf('"') + 1)..].Trim() : null;
        }
        set
        {
            if (!OperatingSystem.IsWindows()) { UnixTools.Autostart = value; return; }
            using var k = Registry.CurrentUser.CreateSubKey(RunKey);
            if (value is not null) k.SetValue("Gameview", $"\"{Environment.ProcessPath}\" {value}".TrimEnd());
            else k.DeleteValue("Gameview", false);
        }
    }

    // ---- Energie ----
    public static void Sleep() { if (OperatingSystem.IsWindows()) SetSuspendState(false, false, false); else UnixTools.Sleep(); }
    public static void Shutdown() { if (OperatingSystem.IsWindows()) RunShutdown("/s /t 0"); else UnixTools.Shutdown(); }
    public static void Restart() { if (OperatingSystem.IsWindows()) RunShutdown("/r /t 0"); else UnixTools.Restart(); }
    private static void RunShutdown(string args) =>
        Process.Start(new ProcessStartInfo("shutdown.exe", args) { CreateNoWindow = true, UseShellExecute = false })?.Dispose();

    /// <summary>Öffnet steam://- und https://-Adressen im zuständigen Programm.</summary>
    public static void OpenUrl(string url)
    {
        if (!(url.StartsWith("steam://") || url.StartsWith("https://"))) return;
        if (!OperatingSystem.IsWindows()) { UnixTools.Open(url); return; }
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true })?.Dispose(); }
        catch (System.ComponentModel.Win32Exception) { } // kein passendes Programm installiert
    }

    // ---- Fenster ----
    public static void FocusGame(IEnumerable<int> pids)
    {
        if (!OperatingSystem.IsWindows()) return;
        foreach (var pid in pids)
        {
            try
            {
                using var p = Process.GetProcessById(pid);
                if (p.MainWindowHandle == 0) continue;
                if (IsIconic(p.MainWindowHandle)) ShowWindow(p.MainWindowHandle, 9);
                SetForegroundWindow(p.MainWindowHandle);
                return;
            }
            catch (Exception e) when (e is ArgumentException or InvalidOperationException) { }
        }
    }

    /// <summary>Gehört das Fenster im Vordergrund zu einem dieser Programme?</summary>
    public static bool InFront(IReadOnlyList<int> pids)
    {
        if (!OperatingSystem.IsWindows()) return false;
        GetWindowThreadProcessId(GetForegroundWindow(), out var pid);
        return pids.Contains((int)pid);
    }

    public static nint FrontWindow => OperatingSystem.IsWindows() ? GetForegroundWindow() : 0;

    // ---- Dateien ----
    [StructLayout(LayoutKind.Sequential)]
    private struct FileOperation { public nint Window; public uint Kind; public nint From, To; public ushort Flags; public int Aborted; public nint Names, Title; }

    /// <summary>In den Papierkorb legen, damit sich ein Versehen rückgängig machen lässt.</summary>
    public static bool Recycle(string file)
    {
        if (!OperatingSystem.IsWindows()) return UnixTools.Trash(file);
        var from = Marshal.StringToHGlobalUni(Path.GetFullPath(file) + "\0"); // die Liste endet mit zwei Nullen
        try
        {
            var operation = new FileOperation { Kind = 3, From = from, Flags = 0x40 | 0x10 | 0x4 | 0x400 }; // Papierkorb, ohne Nachfragen und Fenster
            return SHFileOperation(ref operation) == 0 && operation.Aborted == 0;
        }
        finally { Marshal.FreeHGlobal(from); }
    }

    /// <summary>Datei im Explorer zeigen.</summary>
    public static void Reveal(string file)
    {
        if (OperatingSystem.IsWindows()) Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{file}\"") { UseShellExecute = true })?.Dispose();
        else UnixTools.Open(Path.GetDirectoryName(Path.GetFullPath(file))!);
    }

    // ---- Lautstärke ----
    public enum Volume : byte { Mute = 0xAD, Down = 0xAE, Up = 0xAF }

    /// <summary>Wie ein Druck auf die Lautstärketaste der Tastatur, samt Anzeige von Windows.</summary>
    public static void PressVolume(Volume key)
    {
        if (!OperatingSystem.IsWindows()) { UnixTools.Volume(key); return; }
        KeybdEvent((byte)key, 0, 1, 0);
        KeybdEvent((byte)key, 0, 1 | 2, 0);
    }

    // ---- Töne ----
    private static nint _sound;

    /// <summary>Spielt eine WAV aus dem Speicher ab, ohne zu warten.</summary>
    public static void Play(byte[] wav)
    {
        if (!OperatingSystem.IsWindows()) { UnixTools.Play(wav); return; }
        PlaySound(0, 0, 0); // stoppt den vorigen Ton, erst dann darf sein Speicher weg
        if (_sound != 0) Marshal.FreeHGlobal(_sound);
        _sound = Marshal.AllocHGlobal(wav.Length);
        Marshal.Copy(wav, 0, _sound, wav.Length);
        PlaySound(_sound, 0, 0x0004 | 0x0001 | 0x0002); // MEMORY | ASYNC | NODEFAULT
    }

    // ---- Programmsymbole ----
    /// <summary>Symbol einer .exe als BGRA-Pixel (nicht vormultipliziert).</summary>
    public static (int Size, byte[] Pixels)? ExtractIcon(string exe, int size = 256)
    {
        if (!OperatingSystem.IsWindows() || !File.Exists(exe)) return null;
        var icons = new nint[1];
        if (PrivateExtractIcons(exe, 0, size, size, icons, 0, 1, 0) is 0 or uint.MaxValue || icons[0] == 0) return null;
        try
        {
            if (!GetIconInfo(icons[0], out var info)) return null;
            var dc = GetDC(0);
            try
            {
                var header = new BitmapHeader { Size = 40, Width = size, Height = -size, Planes = 1, BitCount = 32 };
                var pixels = new byte[size * size * 4];
                if (GetDIBits(dc, info.Color, 0, (uint)size, pixels, ref header, 0) == 0) return null;
                // Sehr alte Symbole haben keinen Alphakanal: dann deckend zeichnen.
                if (Enumerable.Range(0, size * size).All(i => pixels[i * 4 + 3] == 0))
                    for (var i = 3; i < pixels.Length; i += 4) pixels[i] = 255;
                return (size, pixels);
            }
            finally
            {
                ReleaseDC(0, dc);
                DeleteObject(info.Color);
                DeleteObject(info.Mask);
            }
        }
        finally { DestroyIcon(icons[0]); }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatus
    {
        public uint Length, Load;
        public ulong TotalPhys, AvailPhys, TotalPage, AvailPage, TotalVirtual, AvailVirtual, AvailExtended;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct IconInfo { public int IsIcon, X, Y; public nint Mask, Color; }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapHeader
    {
        public uint Size; public int Width, Height; public ushort Planes, BitCount;
        public uint Compression, SizeImage; public int XPels, YPels; public uint ClrUsed, ClrImportant;
        public uint Reserve0, Reserve1, Reserve2; // Platz für Farbmasken
    }

    [LibraryImport("kernel32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetSystemTimes(out long idle, out long kernel, out long user);
    [LibraryImport("kernel32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GlobalMemoryStatusEx(ref MemoryStatus status);
    [LibraryImport("powrprof.dll")] [return: MarshalAs(UnmanagedType.U1)]
    private static partial bool SetSuspendState([MarshalAs(UnmanagedType.U1)] bool hibernate, [MarshalAs(UnmanagedType.U1)] bool force, [MarshalAs(UnmanagedType.U1)] bool noWake);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetForegroundWindow(nint window);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool ShowWindow(nint window, int command);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsIconic(nint window);
    [LibraryImport("user32.dll", EntryPoint = "keybd_event")]
    private static partial void KeybdEvent(byte key, byte scan, uint flags, nuint extra);
    [LibraryImport("user32.dll")]
    private static partial nint GetForegroundWindow();
    [LibraryImport("user32.dll")]
    private static partial uint GetWindowThreadProcessId(nint window, out uint pid);
    [LibraryImport("shell32.dll", EntryPoint = "SHFileOperationW")]
    private static partial int SHFileOperation(ref FileOperation operation);
    [LibraryImport("winmm.dll", EntryPoint = "PlaySoundW")] [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool PlaySound(nint sound, nint module, uint flags);
    [LibraryImport("user32.dll", EntryPoint = "PrivateExtractIconsW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial uint PrivateExtractIcons(string file, int index, int cx, int cy, [Out] nint[] icons, nint ids, uint count, uint flags);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetIconInfo(nint icon, out IconInfo info);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DestroyIcon(nint icon);
    [LibraryImport("user32.dll")]
    private static partial nint GetDC(nint window);
    [LibraryImport("user32.dll")]
    private static partial int ReleaseDC(nint window, nint dc);
    [LibraryImport("gdi32.dll")]
    private static partial int GetDIBits(nint dc, nint bitmap, uint start, uint lines, [Out] byte[] bits, ref BitmapHeader header, uint usage);
    [LibraryImport("gdi32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DeleteObject(nint handle);
}
