using Gameview.Core.Host;

namespace Gameview;

/// <summary>
/// Macht aus dem Controller eine Maus: linker Stick oder Touchfeld bewegen den Zeiger, rechter Stick scrollt.
/// Bestätigen klickt, Quadrat/X klickt rechts, das Steuerkreuz sind die Pfeiltasten.
/// </summary>
public sealed class PadMouse(IPointer pointer)
{
    /// <summary>Bei vollem Ausschlag in etwa einer Sekunde über den halben Schirm.</summary>
    private const double Speed = 1500, Finger = 1300, Notches = 14;
    private static readonly PadAction[] Keys = [PadAction.Confirm, PadAction.NextFilter, PadAction.Favorite, PadAction.Back, PadAction.System, PadAction.NextTab];

    private readonly HashSet<PadAction> _down = [];
    /// <summary>Beim Übernehmen schon gedrückt: zählt erst nach dem Loslassen. Sonst klickt der Druck auf „Zum Desktop“ gleich etwas an.</summary>
    private readonly HashSet<PadAction> _stale = [];
    private bool _left, _right, _staleClick;
    private (double X, double Y) _rest, _wheel;
    private (double X, double Y)? _finger;
    private (int X, int Y) _cross;
    private double _again;

    public bool On { get; private set; }

    public void Start(IReadOnlySet<PadAction> held, PadFeel feel)
    {
        if (On) return;
        On = true;
        _stale.UnionWith(held);
        (_staleClick, _cross) = (feel.TouchClick, feel.Cross);
        (_rest, _wheel, _finger, _again) = (default, default, null, 0.45);
    }

    /// <summary>Alles loslassen, damit in Windows keine Taste hängen bleibt.</summary>
    public void Stop()
    {
        if (!On) return;
        On = false;
        Hold(MouseKey.Left, ref _left, false);
        Hold(MouseKey.Right, ref _right, false);
        _down.Clear();
        _stale.Clear();
    }

    /// <param name="scale">Höhe des Bildschirms im Verhältnis zu 1080 Zeilen.</param>
    /// <returns>true, wenn sich der Zeiger bewegt hat oder etwas gedrückt wurde.</returns>
    public bool Step(PadFeel feel, IReadOnlySet<PadAction> held, double dt, double scale)
    {
        if (!On) return false;
        dt = Math.Clamp(dt, 0, 0.05);
        _stale.IntersectWith(held);
        if (!feel.TouchClick) _staleClick = false;
        var fresh = Keys.Where(k => held.Contains(k) && !_stale.Contains(k) && !_down.Contains(k)).ToList();
        foreach (var k in Keys) if (held.Contains(k) && !_stale.Contains(k)) _down.Add(k); else _down.Remove(k);

        // Feine Bewegungen in der Mitte, schnelle am Rand. Der linke Trigger bremst zum genauen Zielen
        var slow = feel.L > 0.3 ? 0.28 : 1;
        var length = Math.Sqrt(feel.LeftX * feel.LeftX + feel.LeftY * feel.LeftY); // schräg mehr als 1
        var reach = Math.Min(1, length);
        var (dx, dy) = (0.0, 0.0);
        if (reach > 0.12)
        {
            var push = (reach - 0.12) / 0.88;
            var pace = Speed * (0.12 * push + 0.88 * Math.Pow(push, 2.4)) * slow * scale * dt / length;
            (dx, dy) = (feel.LeftX * pace, feel.LeftY * pace);
        }
        if (feel.Touch is { } now)
        {
            if (_finger is { } last && !feel.TouchClick) { dx += (now.X - last.X) * Finger * slow * scale; dy += (now.Y - last.Y) * Finger * 0.5 * slow * scale; }
            _finger = now;
        }
        else _finger = null;
        _rest = (_rest.X + dx, _rest.Y + dy);
        var (x, y) = ((int)Math.Truncate(_rest.X), (int)Math.Truncate(_rest.Y));
        if (x != 0 || y != 0) { _rest = (_rest.X - x, _rest.Y - y); pointer.Move(x, y); }

        Hold(MouseKey.Left, ref _left, _down.Contains(PadAction.Confirm) || _down.Contains(PadAction.NextFilter) || feel.TouchClick && !_staleClick);
        Hold(MouseKey.Right, ref _right, _down.Contains(PadAction.Favorite));

        // Das Rad in kleinen Schritten drehen, dann gleiten Seiten statt zu springen
        static double Turn(double v) => Math.Sign(v) * v * v;
        _wheel = (_wheel.X + Turn(feel.RightX) * Notches * 120 * dt, _wheel.Y - Turn(feel.RightY) * Notches * 120 * dt);
        var (sideways, up) = ((int)(_wheel.X / 30) * 30, (int)(_wheel.Y / 30) * 30);
        if (sideways != 0 || up != 0) { _wheel = (_wheel.X - sideways, _wheel.Y - up); pointer.Wheel(up, sideways); }

        foreach (var k in fresh)
            if (k switch { PadAction.Back => SysKey.Escape, PadAction.System => SysKey.Enter, PadAction.NextTab => SysKey.Tab, _ => (SysKey?)null } is { } key) pointer.Tap(key);
        Arrows(feel.Cross, dt);
        return x != 0 || y != 0 || fresh.Count > 0 || feel.Cross != default || up != 0 || sideways != 0;
    }

    private void Arrows((int X, int Y) cross, double dt)
    {
        _again -= dt;
        if (cross == default) { _cross = default; return; }
        var press = cross != _cross;
        if (!press && _again > 0) return;
        if (press) _again = 0.45; else _again = 0.09;
        _cross = cross;
        pointer.Tap(cross switch { { X: > 0 } => SysKey.Right, { X: < 0 } => SysKey.Left, { Y: > 0 } => SysKey.Down, _ => SysKey.Up });
    }

    private void Hold(MouseKey key, ref bool state, bool down)
    {
        if (state == down) return;
        state = down;
        pointer.Press(key, down);
    }
}
