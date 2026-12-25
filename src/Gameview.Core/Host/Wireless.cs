namespace Gameview.Core.Host;

public enum AirState
{
    /// <summary>Kein Funkgerät im PC.</summary>
    Missing,
    Off,
    /// <summary>Windows verbietet das Suchen, solange der Standort abgeschaltet ist.</summary>
    Locked,
    Ready
}

// ---------- WLAN ----------

public enum WifiLock { Open, Key, /* Firmen- und Uninetze mit Benutzernamen */ Company }

/// <param name="Signal">0 bis 100.</param>
/// <param name="Profile">Unter diesem Namen kennt der PC das Netz schon.</param>
/// <param name="Kind">Verschlüsselung in der Schreibweise des Systems.</param>
public sealed record WifiNet(string Name, int Signal, WifiLock Lock, bool Connected, string? Profile = null, string Kind = "")
{
    public bool Known => Profile is not null;
    public int Bars => Signal switch { >= 70 => 4, >= 50 => 3, >= 30 => 2, _ => 1 };

    /// <summary>Ein Haus hat oft mehrere Sender mit demselben Namen. Gezeigt wird jeder Name einmal.</summary>
    public static List<WifiNet> Tidy(IEnumerable<WifiNet> all) => all.Where(n => n.Name.Trim().Length > 0).GroupBy(n => n.Name)
        .Select(g => (g.FirstOrDefault(n => n.Connected) ?? g.MaxBy(n => n.Signal)!) with { Signal = g.Max(n => n.Signal), Profile = g.Select(n => n.Profile).FirstOrDefault(p => p is not null) })
        .OrderByDescending(n => n.Connected).ThenByDescending(n => n.Known).ThenByDescending(n => n.Signal).ToList();

    /// <summary>So lang ist ein WLAN-Passwort immer. Spart einen vergeblichen Versuch.</summary>
    public static bool IsKey(string key) => key.Length is >= 8 and <= 63 || key.Length == 64 && key.All(char.IsAsciiHexDigit);
}

public sealed record WifiView(AirState State, IReadOnlyList<WifiNet> Nets);

/// <summary>Alle Aufrufe warten auf das System und gehören deshalb nicht auf den Oberflächen-Thread.</summary>
public interface IWifi
{
    /// <param name="search">Stößt eine neue Suche an. Ihr Ergebnis steht erst beim nächsten Blick in der Liste.</param>
    WifiView Look(bool search);
    /// <summary>Wartet, bis die Verbindung steht oder gescheitert ist.</summary>
    bool Join(WifiNet net, string? key);
    bool Leave();
    bool Forget(WifiNet net);
    bool TurnOn();
}

// ---------- Bluetooth ----------

public enum BlueKind { Pad, Audio, Keyboard, Mouse, Phone, Other }

public sealed record BlueDevice(string Id, string Name, BlueKind Kind, bool Paired, bool Connected)
{
    private static readonly string[] Pads = ["controller", "gamepad", "dualsense", "dualshock", "xbox", "joy-con", "8bitdo", "gamesir", "joystick"];
    private static readonly string[] Audio = ["kopfhörer", "headphone", "headset", "buds", "speaker", "soundbar", "airpods", "lautsprecher"];

    /// <summary>Geräteklasse wie im Funkstandard: Hauptklasse, Unterklasse und bei sparsamen Geräten das „Aussehen“.</summary>
    public static BlueKind KindOf(int major, int minor, int appearance, string name)
    {
        bool Named(string[] words) => words.Any(w => name.Contains(w, StringComparison.OrdinalIgnoreCase));
        if (appearance is 0x3C3 or 0x3C4 || major == 5 && (minor & 15) is 1 or 2 || Named(Pads)) return BlueKind.Pad;
        if (major == 4 || appearance >> 6 is 0x21 or 0x25 || Named(Audio)) return BlueKind.Audio;
        if (appearance == 0x3C1 || major == 5 && (minor & 0x30) is 0x10 or 0x30) return BlueKind.Keyboard;
        if (appearance == 0x3C2 || major == 5 && (minor & 0x30) == 0x20) return BlueKind.Mouse;
        return major == 2 || appearance >> 6 == 1 ? BlueKind.Phone : BlueKind.Other;
    }

    /// <summary>Verbundene zuerst, dann gekoppelte, und in der Nähe immer Controller vor allem anderen.</summary>
    public static List<BlueDevice> Tidy(IEnumerable<BlueDevice> all) => all.Where(d => d.Name.Trim().Length > 0)
        // Manche Kopfhörer melden sich auf zwei Wegen
        .GroupBy(d => d.Name).SelectMany(g => g.Any(d => d.Paired) ? g.Where(d => d.Paired) : g.OrderBy(d => d.Kind).Take(1))
        .OrderByDescending(d => d.Connected).ThenByDescending(d => d.Paired).ThenBy(d => d.Kind).ThenBy(d => d.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
}

public enum BlueAsk { /* Steht dieselbe Zahl auf dem Gerät? */ Same, /* Diese Zahl auf dem Gerät eintippen */ Type }

public interface IBluetooth : IDisposable
{
    AirState State { get; }
    IReadOnlyList<BlueDevice> Devices { get; }
    /// <summary>Kommt von irgendeinem Thread.</summary>
    event Action? Changed;
    /// <summary>Beginnt zu lauschen und sucht nach Geräten in der Nähe.</summary>
    Task Start();
    Task<bool> TurnOn();
    /// <param name="ask">Zeigt eine Zahl. Bei <see cref="BlueAsk.Same"/> zählt die Antwort.</param>
    Task<bool> Pair(BlueDevice device, Func<BlueAsk, string, Task<bool>> ask);
    Task<bool> Unpair(BlueDevice device);
    /// <summary>Unter Windows verbinden sich Geräte nur von sich aus.</summary>
    bool CanConnect { get; }
    Task<bool> Connect(BlueDevice device, bool on);
}
