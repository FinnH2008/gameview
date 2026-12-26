using System.Diagnostics;
using System.Numerics;
using Gameview.Core;
using SDL;
using static SDL.SDL3;

namespace Gameview;

/// <summary>Controller über SDL: Xbox, DualShock 4, DualSense, Switch Pro und die meisten anderen.</summary>
public sealed unsafe class Gamepads : IDisposable
{
    private sealed class Pad
    {
        public SDL_Gamepad* Handle;
        public string Name = "";
        public GlyphSet Kind;
        public bool DualSense;
        public (byte, byte, byte)? Light;
        public TriggerMode? Triggers;
        public long TriggersAt;
        public HashSet<PadAction> Held = [];
        public PadAction? Repeat;
        public long RepeatAt;
        public bool CanMove, Moving;
        public long MovedAt;
        public MotionTracker Motion = new();
        public long SharedAt; // 0 = nicht gedrückt, -1 = langer Druck schon gemeldet
    }

    private const int Deadzone = 16000, TriggerZone = 14000;
    private static readonly PadAction[] Directions = [PadAction.Up, PadAction.Down, PadAction.Left, PadAction.Right];

    private readonly Dictionary<SDL_JoystickID, Pad> _pads = [];
    private readonly bool _ready;
    private long _nextScan;
    private Pad? _recent;
    public bool Ready => _ready;
    /// <summary>Farbe der Lichtleiste und gewünschter Trigger-Effekt. Beide werden beim nächsten Abfragen übernommen.</summary>
    public (byte R, byte G, byte B) Light { get; set; }
    public TriggerMode Triggers { get; set; }
    /// <summary>Effekt auffrischen, weil Spiele ihn überschreiben können.</summary>
    public bool HoldTriggers { get; set; }

    /// <summary>Bewegungssensoren einschalten. Kostet Akku, deshalb nur bei Bedarf.</summary>
    public bool Motion { get; set; }

    public event Action<PadAction>? Pressed;
    /// <summary>Share- oder Aufnahmetaste (Xbox Series, Switch, Stummtaste der DualSense), true bei langem Druck. Geht auch im Spiel.</summary>
    public event Action<bool>? Shared;
    public event Action<string, bool>? Connection;
    /// <summary>Art des zuletzt benutzten Controllers, null ohne Controller.</summary>
    public GlyphSet? Active { get; private set; }

    public Gamepads()
    {
        // Ohne eigenes SDL-Fenster gilt die App für SDL immer als "im Hintergrund".
        SDL_SetHint(SDL_HINT_JOYSTICK_ALLOW_BACKGROUND_EVENTS, "1");
        SDL_SetHint(SDL_HINT_NO_SIGNAL_HANDLERS, "1");
        try { _ready = SDL_Init(SDL_InitFlags.SDL_INIT_GAMEPAD); }
        catch (DllNotFoundException) { _ready = false; }
    }

    /// <param name="accept">false, wenn Gameview nicht im Vordergrund ist: dann zählt nur die Home-Taste.</param>
    public void Poll(bool accept)
    {
        if (!_ready) return;
        SDL_UpdateGamepads();
        var now = Environment.TickCount64;
        if (now >= _nextScan) { _nextScan = now + 1000; Scan(); }
        foreach (var pad in _pads.Values.ToArray()) { Dress(pad, now); Move(pad); Share(pad, now); Read(pad, accept, now); }
    }

    /// <summary>Wird die Taste gerade auf irgendeinem Controller gehalten?</summary>
    public bool IsHeld(PadAction action) => _pads.Values.Any(p => p.Held.Contains(action));

    /// <summary>Alles, was auf dem zuletzt benutzten Controller gerade gedrückt ist.</summary>
    public IReadOnlySet<PadAction> Held => _recent is { } pad ? pad.Held : System.Collections.Immutable.ImmutableHashSet<PadAction>.Empty;

    /// <summary>Sticks, Trigger, Lage und Touchfeld des zuletzt benutzten Controllers.</summary>
    public PadFeel? Feel()
    {
        if (_recent is not { } pad || !_pads.ContainsValue(pad)) return null;
        double Axis(SDL_GamepadAxis a) => SDL_GetGamepadAxis(pad.Handle, a) / 32767.0;
        (double, double) Stick(SDL_GamepadAxis h, SDL_GamepadAxis v)
        {
            double x = Axis(h), y = Axis(v);
            return Math.Sqrt(x * x + y * y) < 0.12 ? default : (Math.Clamp(x, -1, 1), Math.Clamp(y, -1, 1));
        }
        var (lx, ly) = Stick(SDL_GamepadAxis.SDL_GAMEPAD_AXIS_LEFTX, SDL_GamepadAxis.SDL_GAMEPAD_AXIS_LEFTY);
        var (rx, ry) = Stick(SDL_GamepadAxis.SDL_GAMEPAD_AXIS_RIGHTX, SDL_GamepadAxis.SDL_GAMEPAD_AXIS_RIGHTY);
        var touchpad = SDL_GetNumGamepadTouchpads(pad.Handle) > 0;
        SDLBool down = false;
        float tx = 0, ty = 0, pressure = 0;
        if (touchpad) SDL_GetGamepadTouchpadFinger(pad.Handle, 0, 0, &down, &tx, &ty, &pressure);
        int Key(SDL_GamepadButton b) => SDL_GetGamepadButton(pad.Handle, b) ? 1 : 0;
        return new PadFeel
        {
            TouchClick = Key(SDL_GamepadButton.SDL_GAMEPAD_BUTTON_TOUCHPAD) == 1,
            Cross = (Key(SDL_GamepadButton.SDL_GAMEPAD_BUTTON_DPAD_RIGHT) - Key(SDL_GamepadButton.SDL_GAMEPAD_BUTTON_DPAD_LEFT), Key(SDL_GamepadButton.SDL_GAMEPAD_BUTTON_DPAD_DOWN) - Key(SDL_GamepadButton.SDL_GAMEPAD_BUTTON_DPAD_UP)),
            LeftX = lx, LeftY = ly, RightX = rx, RightY = ry,
            LeftRaw = Math.Min(1, Math.Sqrt(Math.Pow(Axis(SDL_GamepadAxis.SDL_GAMEPAD_AXIS_LEFTX), 2) + Math.Pow(Axis(SDL_GamepadAxis.SDL_GAMEPAD_AXIS_LEFTY), 2))),
            RightRaw = Math.Min(1, Math.Sqrt(Math.Pow(Axis(SDL_GamepadAxis.SDL_GAMEPAD_AXIS_RIGHTX), 2) + Math.Pow(Axis(SDL_GamepadAxis.SDL_GAMEPAD_AXIS_RIGHTY), 2))),
            L = Math.Clamp(Axis(SDL_GamepadAxis.SDL_GAMEPAD_AXIS_LEFT_TRIGGER), 0, 1), R = Math.Clamp(Axis(SDL_GamepadAxis.SDL_GAMEPAD_AXIS_RIGHT_TRIGGER), 0, 1),
            Pose = pad.Moving ? pad.Motion.Pose : null, Touchpad = touchpad, Touch = down ? (tx, ty) : null, Adaptive = pad.DualSense
        };
    }

    private void Share(Pad pad, long now)
    {
        var down = SDL_GetGamepadButton(pad.Handle, SDL_GamepadButton.SDL_GAMEPAD_BUTTON_MISC1);
        if (down && pad.SharedAt == 0) pad.SharedAt = now;
        else if (down && pad.SharedAt > 0 && now - pad.SharedAt > 700) { pad.SharedAt = -1; _recent = pad; Shared?.Invoke(true); }
        else if (!down && pad.SharedAt != 0) { var brief = pad.SharedAt > 0; pad.SharedAt = 0; _recent = pad; if (brief) Shared?.Invoke(false); }
    }

    private void Move(Pad pad)
    {
        const SDL_SensorType gyro = SDL_SensorType.SDL_SENSOR_GYRO, accel = SDL_SensorType.SDL_SENSOR_ACCEL;
        var now = Stopwatch.GetTimestamp();
        if (pad.CanMove && pad.Moving != Motion)
        {
            var on = SDL_SetGamepadSensorEnabled(pad.Handle, gyro, Motion) && SDL_SetGamepadSensorEnabled(pad.Handle, accel, Motion);
            if (Motion && !on) pad.CanMove = false;
            (pad.Moving, pad.Motion, pad.MovedAt) = (Motion && on, new MotionTracker(), now);
        }
        if (!pad.Moving) return;
        Vector3 g, a;
        if (SDL_GetGamepadSensorData(pad.Handle, gyro, (float*)&g, 3) && SDL_GetGamepadSensorData(pad.Handle, accel, (float*)&a, 3))
            pad.Motion.Update(g, a, (float)Stopwatch.GetElapsedTime(pad.MovedAt, now).TotalSeconds);
        pad.MovedAt = now;
    }

    private void Dress(Pad pad, long now)
    {
        if (pad.Light != Light && !HoldTriggers) { pad.Light = Light; SDL_SetGamepadLED(pad.Handle, Light.R, Light.G, Light.B); }
        if (!pad.DualSense || pad.Triggers == Triggers && !(HoldTriggers && Triggers != TriggerMode.Off && now - pad.TriggersAt > 3000)) return;
        (pad.Triggers, pad.TriggersAt) = (Triggers, now);
        var report = Gameview.Triggers.Report(Triggers);
        fixed (byte* data = report) SDL_SendGamepadEffect(pad.Handle, (nint)data, report.Length);
    }

    private void Scan()
    {
        var ids = new HashSet<SDL_JoystickID>();
        using (var list = SDL_GetGamepads())
        {
            if (list is not null) for (var i = 0; i < list.Count; i++) ids.Add(list[i]);
        }
        foreach (var (id, pad) in _pads.Where(p => !ids.Contains(p.Key)).ToArray())
        {
            SDL_CloseGamepad(pad.Handle);
            _pads.Remove(id);
            if (_recent == pad) _recent = _pads.Values.FirstOrDefault();
            if (_pads.Count == 0) Active = null;
            Connection?.Invoke(pad.Name, false);
        }
        foreach (var id in ids.Where(i => !_pads.ContainsKey(i)))
        {
            var handle = SDL_OpenGamepad(id);
            if (handle is null) continue;
            var type = SDL_GetGamepadType(handle);
            var pad = new Pad { DualSense = type == SDL_GamepadType.SDL_GAMEPAD_TYPE_PS5, Handle = handle, Name = SDL_GetGamepadName(handle) ?? "Controller", Kind = KindOf(type) };
            pad.CanMove = SDL_GamepadHasSensor(handle, SDL_SensorType.SDL_SENSOR_GYRO) && SDL_GamepadHasSensor(handle, SDL_SensorType.SDL_SENSOR_ACCEL);
            pad.Held = State(pad); // schon gedrückte Tasten nicht als neuen Druck werten
            _pads[id] = pad;
            Active ??= pad.Kind;
            _recent ??= pad;
            Connection?.Invoke(pad.Name, true);
        }
    }

    /// <summary>Vibration auf dem zuletzt benutzten Controller, Stärke 0 bis 1.</summary>
    public void Rumble(double strength, int ms)
    {
        if (_recent is not { } pad || !_pads.ContainsValue(pad)) return;
        var s = (ushort)(Math.Clamp(strength, 0, 1) * ushort.MaxValue);
        SDL_RumbleGamepad(pad.Handle, s, s, (uint)ms);
        if (strength >= 0.5) SDL_RumbleGamepadTriggers(pad.Handle, s, s, (uint)ms); // Impulstrigger der Xbox-Controller
    }

    /// <summary>Akkustand in Prozent, null bei Kabel oder ohne Angabe.</summary>
    public int? Battery()
    {
        if (_recent is not { } pad || !_pads.ContainsValue(pad)) return null;
        int percent;
        var state = SDL_GetGamepadPowerInfo(pad.Handle, &percent);
        return state == SDL_PowerState.SDL_POWERSTATE_ON_BATTERY && percent >= 0 ? percent : null;
    }

    private static GlyphSet KindOf(SDL_GamepadType type) => type switch
    {
        SDL_GamepadType.SDL_GAMEPAD_TYPE_PS5 => GlyphSet.PlayStation,
        SDL_GamepadType.SDL_GAMEPAD_TYPE_PS3 or SDL_GamepadType.SDL_GAMEPAD_TYPE_PS4 => GlyphSet.Ps4,
        SDL_GamepadType.SDL_GAMEPAD_TYPE_XBOX360 => GlyphSet.Xbox360,
        SDL_GamepadType.SDL_GAMEPAD_TYPE_NINTENDO_SWITCH_PRO or SDL_GamepadType.SDL_GAMEPAD_TYPE_NINTENDO_SWITCH_JOYCON_PAIR
            or SDL_GamepadType.SDL_GAMEPAD_TYPE_NINTENDO_SWITCH_JOYCON_LEFT or SDL_GamepadType.SDL_GAMEPAD_TYPE_NINTENDO_SWITCH_JOYCON_RIGHT => GlyphSet.Switch,
        _ => GlyphSet.Xbox
    };

    private static HashSet<PadAction> State(Pad pad)
    {
        var s = new HashSet<PadAction>();
        void B(SDL_GamepadButton b, PadAction a) { if (SDL_GetGamepadButton(pad.Handle, b)) s.Add(a); }
        int Axis(SDL_GamepadAxis a) => SDL_GetGamepadAxis(pad.Handle, a);

        // Bei Nintendo liegt A (Bestätigen) rechts statt unten.
        var nintendo = pad.Kind == GlyphSet.Switch;
        B(SDL_GamepadButton.SDL_GAMEPAD_BUTTON_SOUTH, nintendo ? PadAction.Back : PadAction.Confirm);
        B(SDL_GamepadButton.SDL_GAMEPAD_BUTTON_EAST, nintendo ? PadAction.Confirm : PadAction.Back);
        B(SDL_GamepadButton.SDL_GAMEPAD_BUTTON_WEST, PadAction.Favorite);
        B(SDL_GamepadButton.SDL_GAMEPAD_BUTTON_NORTH, PadAction.Menu);
        B(SDL_GamepadButton.SDL_GAMEPAD_BUTTON_LEFT_SHOULDER, PadAction.PrevTab);
        B(SDL_GamepadButton.SDL_GAMEPAD_BUTTON_RIGHT_SHOULDER, PadAction.NextTab);
        B(SDL_GamepadButton.SDL_GAMEPAD_BUTTON_BACK, PadAction.Search);
        B(SDL_GamepadButton.SDL_GAMEPAD_BUTTON_START, PadAction.System);
        B(SDL_GamepadButton.SDL_GAMEPAD_BUTTON_GUIDE, PadAction.Home);
        B(SDL_GamepadButton.SDL_GAMEPAD_BUTTON_DPAD_UP, PadAction.Up);
        B(SDL_GamepadButton.SDL_GAMEPAD_BUTTON_DPAD_DOWN, PadAction.Down);
        B(SDL_GamepadButton.SDL_GAMEPAD_BUTTON_DPAD_LEFT, PadAction.Left);
        B(SDL_GamepadButton.SDL_GAMEPAD_BUTTON_DPAD_RIGHT, PadAction.Right);
        if (Axis(SDL_GamepadAxis.SDL_GAMEPAD_AXIS_LEFT_TRIGGER) > TriggerZone) s.Add(PadAction.PrevFilter);
        if (Axis(SDL_GamepadAxis.SDL_GAMEPAD_AXIS_RIGHT_TRIGGER) > TriggerZone) s.Add(PadAction.NextFilter);

        int x = Axis(SDL_GamepadAxis.SDL_GAMEPAD_AXIS_LEFTX), y = Axis(SDL_GamepadAxis.SDL_GAMEPAD_AXIS_LEFTY);
        if (Math.Max(Math.Abs(x), Math.Abs(y)) > Deadzone)
            s.Add(Math.Abs(x) > Math.Abs(y) ? (x > 0 ? PadAction.Right : PadAction.Left) : (y > 0 ? PadAction.Down : PadAction.Up));
        return s;
    }

    private void Read(Pad pad, bool accept, long now)
    {
        var state = State(pad);
        var fresh = state.Except(pad.Held).ToList();
        pad.Held = state;
        if (fresh.Count > 0) (Active, _recent) = (pad.Kind, pad);
        foreach (var action in fresh)
        {
            if (!accept && action != PadAction.Home) continue;
            Pressed?.Invoke(action);
            if (Directions.Contains(action)) { pad.Repeat = action; pad.RepeatAt = now + 380; }
        }
        if (pad.Repeat is not { } r) return;
        if (!accept || !state.Contains(r)) pad.Repeat = null;
        else if (now >= pad.RepeatAt) { pad.RepeatAt = now + 95; Pressed?.Invoke(r); }
    }

    public void Dispose()
    {
        if (!_ready) return;
        (Triggers, HoldTriggers) = (TriggerMode.Off, false); // Trigger nicht schwergängig zurücklassen
        foreach (var pad in _pads.Values) { Dress(pad, 0); SDL_CloseGamepad(pad.Handle); }
        _pads.Clear();
        SDL_Quit();
    }
}
