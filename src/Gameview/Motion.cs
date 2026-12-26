using System.Numerics;

namespace Gameview;

/// <summary>Alles, was man an einem Controller fühlen und bewegen kann. Sticks -1 bis 1, Trigger 0 bis 1.</summary>
public readonly record struct PadFeel
{
    public double LeftX { get; init; }
    public double LeftY { get; init; }
    public double RightX { get; init; }
    public double RightY { get; init; }
    public double L { get; init; }
    /// <summary>Ausschlag ohne Totzone, 0 bis 1. Zeigt, ob ein Stick in Ruhe wandert.</summary>
    public double LeftRaw { get; init; }
    public double RightRaw { get; init; }
    public double R { get; init; }
    /// <summary>Lage im Raum, null ohne Bewegungssensor.</summary>
    public Quaternion? Pose { get; init; }
    public bool Touchpad { get; init; }
    /// <summary>Finger auf dem Touchfeld, je Achse 0 bis 1.</summary>
    public (double X, double Y)? Touch { get; init; }
    /// <summary>Touchfeld eingedrückt.</summary>
    public bool TouchClick { get; init; }
    /// <summary>Steuerkreuz, je Achse -1, 0 oder 1.</summary>
    public (int X, int Y) Cross { get; init; }
    public bool Adaptive { get; init; }
}

/// <summary>
/// Lage des Controllers aus Drehrate und Schwerkraft. Achsen wie bei SDL: x nach rechts, y aus der
/// Oberseite heraus, z zum Spieler. Die Drehrate ist schnell, aber driftet; die Schwerkraft hält sie gerade.
/// </summary>
public sealed class MotionTracker
{
    private bool _started;
    public Quaternion Pose { get; private set; } = Quaternion.Identity;

    /// <param name="gyro">Drehrate in rad/s.</param>
    /// <param name="accel">Beschleunigung in m/s², in Ruhe zeigt sie nach oben.</param>
    public void Update(Vector3 gyro, Vector3 accel, float dt)
    {
        dt = Math.Clamp(dt, 0, 0.1f);
        var rate = gyro.Length();
        if (rate > 0.015f) Pose = Quaternion.Normalize(Pose * Quaternion.CreateFromAxisAngle(gyro / rate, rate * dt));
        // Beim Schütteln misst der Sensor mehr als nur die Schwerkraft
        var force = accel.Length();
        if (force is < 7.5f or > 12) return;
        var up = Vector3.Transform(accel / force, Pose);
        var axis = Vector3.Cross(up, Vector3.UnitY);
        var sin = axis.Length();
        var angle = MathF.Atan2(sin, up.Y);
        if (sin < 1e-4f) { if (up.Y > 0) { _started = true; return; } axis = Vector3.UnitX; sin = 1; }
        Pose = Quaternion.Normalize(Quaternion.CreateFromAxisAngle(axis / sin, angle * (_started ? Math.Min(1, dt * 1.5f) : 1)) * Pose);
        _started = true;
    }
}

/// <summary>Lage bezogen auf die Haltung, in der man angefangen hat.</summary>
public sealed class RelativePose
{
    private Quaternion? _neutral;
    public Quaternion Turn { get; private set; } = Quaternion.Identity;
    /// <summary>Zeigerrichtung: rechts und unten sind positiv, etwa 25 Grad ergeben 1.</summary>
    public (double X, double Y) Aim { get; private set; }

    public void Recenter() => _neutral = null;

    public void Update(Quaternion? pose, double dt)
    {
        if (pose is not { } q) { (_neutral, Turn, Aim) = (null, Quaternion.Identity, default); return; }
        var neutral = _neutral ?? q;
        var turn = Quaternion.Conjugate(neutral) * q;
        if (turn.W < 0) turn = -turn;
        // Seitliche Drehung kennt keine Schwerkraft: langsam zur Mitte zurück, sonst wandert sie weg
        var yaw = 2 * MathF.Atan2(turn.Y, turn.W);
        neutral = Quaternion.Normalize(neutral * Quaternion.CreateFromAxisAngle(Vector3.UnitY, yaw * (float)dt * 0.12f));
        (_neutral, Turn) = (neutral, turn);
        Vector3 up = Vector3.Transform(Vector3.UnitY, turn), front = Vector3.Transform(-Vector3.UnitZ, turn);
        Aim = (Math.Clamp((up.X + front.X) * 2.3, -1, 1), Math.Clamp(up.Z * 2.3, -1, 1));
    }
}
