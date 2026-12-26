using System.Runtime.InteropServices;

namespace Gameview.Core.Host;

public enum MouseKey { Left, Right }
/// <summary>Tasten, die ein Anmeldefenster braucht. Die Werte sind die von Windows.</summary>
public enum SysKey : ushort { Back = 0x08, Tab = 0x09, Enter = 0x0D, Escape = 0x1B, Left = 0x25, Up = 0x26, Right = 0x27, Down = 0x28 }

/// <summary>Mauszeiger und Tastatur des Systems. In Tests durch eine Attrappe ersetzt.</summary>
public interface IPointer
{
    /// <summary>Verschieben um ganze Bildpunkte.</summary>
    void Move(int x, int y);
    void Press(MouseKey key, bool down);
    /// <summary>Mausrad, 120 = eine Raste. Positiv ist nach oben und nach rechts.</summary>
    void Wheel(int vertical, int horizontal);
    void Tap(SysKey key);
    /// <summary>Text in das Feld schreiben, das gerade den Eingabefokus hat.</summary>
    void Type(string text);
}

/// <summary>Eingaben über Windows, für alles, was nicht zu Gameview gehört.</summary>
public sealed partial class WindowsPointer : IPointer
{
    public static bool Available => OperatingSystem.IsWindows();

    public static (int X, int Y) Where => GetCursorPos(out var p) ? (p.X, p.Y) : default;
    /// <summary>Ohne angeschlossene Maus blendet Windows den Zeiger aus, bewegen lässt er sich trotzdem.</summary>
    public static bool Visible { get { var c = new CursorInfo { Size = Marshal.SizeOf<CursorInfo>() }; return GetCursorInfo(ref c) && c.Flags == 1; } }

    public static void Put(int x, int y) => SetCursorPos(x, y);

    // Direkt setzen statt „relativ bewegen“: sonst käme die Zeigerbeschleunigung von Windows noch obendrauf
    public void Move(int x, int y) { var (a, b) = Where; SetCursorPos(a + x, b + y); }

    public void Press(MouseKey key, bool down) => Mouse(key == MouseKey.Left ? down ? 0x2u : 0x4 : down ? 0x8u : 0x10, 0);

    public void Wheel(int vertical, int horizontal)
    {
        if (vertical != 0) Mouse(0x800, vertical);
        if (horizontal != 0) Mouse(0x1000, horizontal);
    }

    public void Tap(SysKey key) => Keys([Key((ushort)key, 0, 0), Key((ushort)key, 0, 2)]);

    // Als Zeichen statt als Tasten: so ist egal, welche Tastatur in Windows eingestellt ist
    public void Type(string text) => Keys([.. text.SelectMany(c => new[] { Key(0, c, 4), Key(0, c, 4 | 2) })]);

    private static void Mouse(uint flags, int data) => Keys([new Input { Kind = 0, Mouse = new MouseInput { Flags = flags, Data = data } }]);
    private static Input Key(ushort key, ushort scan, uint flags) => new() { Kind = 1, Keyboard = new KeyInput { Key = key, Scan = scan, Flags = flags } };
    private static void Keys(Input[] inputs) => SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<Input>());

    [StructLayout(LayoutKind.Sequential)] private struct Spot { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct CursorInfo { public int Size, Flags; public nint Cursor; public Spot At; }
    [StructLayout(LayoutKind.Sequential)] private struct MouseInput { public int X, Y, Data; public uint Flags, Time; public nint Extra; }
    [StructLayout(LayoutKind.Sequential)] private struct KeyInput { public ushort Key, Scan; public uint Flags, Time; public nint Extra; }

    // Beide Arten liegen übereinander; vor dem Zeiger am Ende richtet Windows auf 8 Byte aus
    [StructLayout(LayoutKind.Explicit)]
    private struct Input
    {
        [FieldOffset(0)] public uint Kind;
        [FieldOffset(8)] public MouseInput Mouse;
        [FieldOffset(8)] public KeyInput Keyboard;
    }

    [LibraryImport("user32.dll")] private static partial uint SendInput(uint count, [In] Input[] inputs, int size);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool GetCursorPos(out Spot at);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool SetCursorPos(int x, int y);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool GetCursorInfo(ref CursorInfo info);
}
