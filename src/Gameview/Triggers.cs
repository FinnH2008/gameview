using Gameview.Core;

namespace Gameview;

/// <summary>
/// Effekte für die adaptiven Trigger der DualSense. Der Controller teilt den Weg in zehn Zonen,
/// jede bekommt eine Stärke von 1 bis 8. Aufbau wie DS5EffectsState_t in SDL.
/// </summary>
public static class Triggers
{
    public static (TriggerMode Mode, string Name, string Text)[] Choices =>
    [
        (TriggerMode.Off, T("Spiel entscheidet"), T("Für Spiele mit eigener DualSense-Technik")),
        (TriggerMode.Pedals, T("Pedale"), T("L2 schwer wie eine Bremse, R2 leicht wie ein Gaspedal")),
        (TriggerMode.Pistol, T("Abzug"), T("L2 zum Zielen, R2 mit Druckpunkt")),
        (TriggerMode.MachineGun, T("Dauerfeuer"), T("R2 rattert beim Durchdrücken")),
        (TriggerMode.Bow, T("Bogen"), T("R2 wird immer schwerer"))
    ];

    public static string Name(TriggerMode mode) => Choices.FirstOrDefault(c => c.Mode == mode).Name ?? "";

    /// <summary>Kompletter Bericht für beide Trigger. Vibration und Licht bleiben unberührt.</summary>
    public static byte[] Report(TriggerMode mode)
    {
        var (left, right) = mode switch
        {
            TriggerMode.Click => (Click(3, 5, 3), Click(3, 5, 3)),
            TriggerMode.Pedals => (Resist(1, 6), Resist(1, 2)),
            TriggerMode.Pistol => (Resist(4, 3), Click(3, 6, 7)),
            TriggerMode.MachineGun => (Resist(4, 3), Rattle(4, 5, 12)),
            TriggerMode.Bow => (Resist(4, 3), Zones(0x21, [0, 1, 2, 3, 4, 5, 6, 7, 8, 8])),
            _ => (Off(), Off())
        };
        var report = new byte[47];
        report[0] = 0x04 | 0x08; // nur rechter und linker Trigger
        right.CopyTo(report, 10);
        left.CopyTo(report, 21);
        return report;
    }

    private static byte[] Off() => [0x05, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0];

    /// <summary>Gleichmäßiger Widerstand ab einer Zone.</summary>
    private static byte[] Resist(int from, int strength) => Zones(0x21, Enumerable.Range(0, 10).Select(i => i >= from ? strength : 0).ToArray());

    /// <summary>Vibration ab einer Zone.</summary>
    private static byte[] Rattle(int from, int strength, byte hertz)
    {
        var effect = Zones(0x26, Enumerable.Range(0, 10).Select(i => i >= from ? strength : 0).ToArray());
        effect[9] = hertz;
        return effect;
    }

    private static byte[] Zones(byte kind, int[] strengths)
    {
        uint force = 0, active = 0;
        for (var i = 0; i < 10; i++)
        {
            if (strengths[i] <= 0) continue;
            force |= (uint)(strengths[i] - 1 & 7) << (3 * i);
            active |= 1u << i;
        }
        return [kind, (byte)active, (byte)(active >> 8), (byte)force, (byte)(force >> 8), (byte)(force >> 16), (byte)(force >> 24), 0, 0, 0, 0];
    }

    /// <summary>Druckpunkt wie bei einem Abzug: Widerstand von einer Zone (2 bis 7) bis zur anderen (höchstens 8).</summary>
    private static byte[] Click(int start, int end, int strength)
    {
        var zones = 1 << start | 1 << end;
        return [0x25, (byte)zones, (byte)(zones >> 8), (byte)(strength - 1), 0, 0, 0, 0, 0, 0, 0];
    }
}
