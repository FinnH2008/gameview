using System.Numerics;
using Avalonia;
using Avalonia.Input;
using Avalonia.Media;
using Gameview.Core;

namespace Gameview;

public enum Trial { Meet, Motion, Bow, Fire, Drive }

// Der spielbare Teil: Controller-Demo und Skins zum Anfassen.
public sealed partial class Intro
{
    private sealed class Target { public double X, Y, Phase, Power = 1; public int Hits; public bool Done; }

    private const double Reach = 1.45; // so weit reicht der Zeiger zur Seite, in halben Bildhöhen

    /// <summary>Was der Trigger in welchem Skin tut.</summary>
    private static readonly Dictionary<string, (string Verb, TriggerMode Effect)> Grips = new()
    {
        ["xbox"] = ("Aufladen", TriggerMode.Bow), ["ps5"] = ("Verdrehen", TriggerMode.Pistol), ["ps4"] = ("Welle machen", TriggerMode.Pedals),
        ["switch"] = ("Zusammenstecken", TriggerMode.Click), ["gameview"] = ("Aufwirbeln", TriggerMode.MachineGun)
    };

    private readonly RelativePose _pose = new();
    private readonly List<Target> _targets = [];
    private PadFeel? _feel;
    private (double X, double Y)? _mouse;
    private double _l, _r, _peak, _tapUntil = -1, _pressedAt, _speed, _shotAt, _trialAt, _touchAt, _nearAt, _glow;
    private int _count;
    private bool _won, _topSpeed, _snapped;

    public Trial Trial { get; private set; }
    /// <summary>Gefangene Lichter oder Treffer in der laufenden Probe.</summary>
    public int Hits => _count;
    /// <summary>Effekt für die adaptiven Trigger, passend zu dem, was gerade passiert.</summary>
    public TriggerMode Triggers => Chapter switch
    {
        Chapter.Device => Trial switch { Trial.Bow => TriggerMode.Bow, Trial.Fire => TriggerMode.MachineGun, Trial.Drive => TriggerMode.Pedals, _ => TriggerMode.Click },
        Chapter.Skins => Grips[Chosen.Id].Effect,
        _ => TriggerMode.Off
    };

    /// <summary>Aktueller Zustand des Controllers, null bei Maus und Tastatur.</summary>
    public void Feel(PadFeel? feel) => _feel = feel;

    private string Trigger(PadAction action) => Ui.GlyphText(action, _glyphs());

    /// <summary>Eingaben in Bewegung der Welt übersetzen. Läuft vor jedem Bild.</summary>
    private void Play(double now, double dt)
    {
        _pose.Update(_feel?.Pose, dt);
        World.Pose = Chapter == Chapter.Device && Trial <= Trial.Motion ? Stronger(_pose.Turn) : Quaternion.Identity;
        if (_feel is { } f)
        {
            (_l, _r) = (f.L, f.R);
            // Figur und Welt kippen mit dem linken Stick, sonst mit der Bewegung
            var still = f.LeftX == 0 && f.LeftY == 0;
            var move = Chapter == Chapter.Device ? default : _pose.Aim;
            World.Stick = still ? move : (f.LeftX, f.LeftY);
        }
        else
        {
            _r = now < _tapUntil || _pointer && Chapter == Chapter.Skins && now - _pressedAt > 0.3 ? 1 : 0;
            _l = _r;
            World.Stick = _mouse is { } m && Chapter is Chapter.Games or Chapter.Skins ? (m.X * 0.6, m.Y * 0.6) : default;
        }
        World.Grip = Chapter is Chapter.Device or Chapter.Skins ? (_l, _r) : default;
        World.Aim = Chapter == Chapter.Skins || Chapter == Chapter.Device && Trial != Trial.Meet && Trial != Trial.Bow ? Pointer() : null;
        _glow = Math.Max(0, _glow - dt * 3);
        if (Chapter == Chapter.Device) PlayTrial(now, dt);
        else if (Chapter == Chapter.Skins) PlaySkin(now);
        UpdatePortal(now, dt);
    }

    /// <summary>Etwas mehr als in echt, sonst wirkt die Drehung auf dem Fernseher zaghaft.</summary>
    private static Quaternion Stronger(Quaternion turn)
    {
        var axis = new Vector3(turn.X, turn.Y, turn.Z);
        var sin = axis.Length();
        return sin < 1e-4f ? Quaternion.Identity : Quaternion.CreateFromAxisAngle(axis / sin, Math.Min(2.6f, 2 * MathF.Atan2(sin, turn.W) * 1.7f));
    }

    /// <summary>Rechter Stick und Bewegung zusammen, im Demo-Teil auch der linke Stick. Ohne Controller die Maus.</summary>
    private (double X, double Y)? Pointer()
    {
        if (_feel is not { } f) return _mouse;
        double x = f.RightX + _pose.Aim.X, y = f.RightY + _pose.Aim.Y;
        if (Chapter == Chapter.Device) { x += f.LeftX; y += f.LeftY; }
        else if (f.Pose is null && x == 0 && y == 0) return null;
        return (Math.Clamp(x, -1, 1) * Reach, Math.Clamp(y, -1, 1) * 0.62 - 0.26);
    }

    /// <summary>War der Trigger durchgezogen und wurde gerade losgelassen?</summary>
    private bool Released(double from)
    {
        _peak = Math.Max(_peak, _r);
        if (_peak < from || _r > _peak - 0.45) { if (_r < 0.1) _peak = 0; return false; }
        _peak = 0;
        return true;
    }

    // ---------- Controller-Demo ----------

    private void StartTrial(Trial trial)
    {
        // Was der Controller nicht kann, wird übersprungen
        if (trial == Trial.Motion && _feel?.Pose is null) trial = Trial.Bow;
        if (trial > Trial.Meet && _feel is null || trial > Trial.Drive) { LeaveDevice(); return; }
        _plan.Clear();
        _targets.Clear();
        (Trial, _trialAt, _count, _won, _topSpeed, _peak, _speed) = (trial, Now, 0, false, false, 0, 0);
        World.Speed = Score.Engine = 0;
        _meter.Opacity = 0;
        _pose.Recenter();
        World.Targets([]);
        _dots.Children.Clear();
        if (trial != Trial.Meet) Hints((PadAction.Confirm, "Weiter"), (PadAction.Back, "Von vorn"), (PadAction.System, "Demo überspringen"));
        var adaptive = _feel?.Adaptive == true;
        var moves = _feel?.Pose is not null;
        string left = Trigger(PadAction.PrevFilter), right = Trigger(PadAction.NextFilter);
        switch (trial)
        {
            case Trial.Meet: ShowDevice(); return;
            case Trial.Motion:
                World.Tint(Color.Parse("#0E6A66"), Color.Parse("#04101E"));
                Score.Chord(0, 7, 14, 16);
                foreach (var (i, p) in new[] { (-1.2, -0.62), (1.2, -0.05), (0.0, -0.84), (-1.15, 0.12), (1.25, -0.72) }.Index()) _targets.Add(new Target { X = p.Item1, Y = p.Item2, Phase = i });
                Title("Jede Bewegung zählt.", "Neig und dreh den Controller und fang alle Lichter.");
                break;
            case Trial.Bow:
                World.Tint(Color.Parse("#7A3A12"), Color.Parse("#0A0818"));
                World.Morph(Shape.Bow, 1.4, 0.6);
                Score.Chord(-5, 2, 7, 14);
                Title("Spann den Bogen.", adaptive ? $"Zieh {right} langsam durch. Spürst du, wie die Sehne immer schwerer wird? Dann lass los." : $"Zieh {right} langsam durch und lass los.");
                break;
            case Trial.Fire:
                World.Tint(Color.Parse("#7A1B34"), Color.Parse("#0A0614"));
                World.Morph(Shape.Barrel, 1.4, 0.4);
                Score.Chord(-3, 4, 9, 16);
                foreach (var i in Enumerable.Range(0, 4)) _targets.Add(new Target { Phase = i * 1.7 });
                Title("Jetzt mit Druck.", $"Ziel {(moves ? "durch Bewegen oder mit dem Stick" : "mit dem Stick")} und halte {right}. {(adaptive ? "Der Trigger rattert bei jedem Schuss." : "Du spürst jeden Schuss.")}");
                break;
            case Trial.Drive:
                World.Tint(Color.Parse("#2A2A9C"), Color.Parse("#08041A"));
                World.Morph(Shape.Road, 1.4, 0.4);
                Score.Chord(-7, 0, 5, 12);
                _meter.Opacity = 1;
                Title("Gib Gas.", $"{right} beschleunigt, lenken kannst du {(moves ? "durch Neigen" : "mit dem Stick")}. Schaffst du 250?");
                break;
        }
    }

    private void Win(string title)
    {
        if (_won) return;
        _won = true;
        Title(title);
        Score.Impact();
        for (var i = 0; i < 5; i++) Score.Ring(i + 4, 0.14, i * 0.4 - 0.8);
        _view.Vibrate(0.8, 350);
        _glow = 1;
        var next = Trial + 1;
        After(2.1, () => StartTrial(next));
    }

    private void LeaveDevice()
    {
        World.Speed = Score.Engine = 0;
        World.Targets([]);
        _meter.Opacity = 0;
        if (_solo) { _plan.Clear(); Close(600); } else Enter(Chapter.Games);
    }

    private void PlayTrial(double now, double dt)
    {
        var age = now - _trialAt;
        switch (Trial)
        {
            case Trial.Meet:
                // Finger auf dem Touchfeld ziehen Licht hinter sich her
                if (_feel?.Touch is { } touch && now >= _touchAt)
                {
                    _touchAt = now + 0.16;
                    World.Pulse((touch.X - 0.5) * 0.6, -0.25 + (touch.Y - 0.5) * 0.27);
                    Score.Ring((int)(touch.X * 9), 0.1, touch.X * 2 - 1);
                    _view.Vibrate(0.12, 40);
                }
                return;

            case Trial.Motion:
            {
                var aim = Pointer() ?? default;
                var nearest = 9.0;
                foreach (var t in _targets.Where(t => !t.Done))
                {
                    var (dx, dy) = (t.X - aim.X, t.Y - aim.Y);
                    var d = Math.Sqrt(dx * dx + dy * dy);
                    nearest = Math.Min(nearest, d);
                    if (d > 0.17 || age < 1.2) continue;
                    t.Done = true;
                    Caught(t, ++_count + 2);
                }
                // Je näher am Licht, desto stärker kribbelt es
                if (nearest < 0.6 && now >= _nearAt) { _nearAt = now + 0.1; _view.Vibrate(0.05 + 0.25 * (0.6 - nearest), 100); }
                ShowTargets(age, 0);
                if (_count == _targets.Count) Win("Genau so.");
                return;
            }

            case Trial.Bow:
                Dots(3, _count);
                Score.Charge = _won ? 0 : _r * 0.8;
                if (_r > 0.15 && now >= _nearAt && !_won) { _nearAt = now + 0.07; _view.Vibrate(0.03 + 0.22 * _r * _r, 80); }
                if (_won || age < 0.8 || !Released(0.7)) return;
                World.Loose();
                Score.Shot();
                _view.Vibrate(0.9, 90);
                After(0.2, () =>
                {
                    World.Ripple(1.28, -0.22);
                    Score.Shot();
                    Score.Ring(_count + 5, 0.18, 0.8);
                    _view.Vibrate(0.6, 160);
                    _glow = 1;
                    if (++_count >= 3) Win("Volltreffer.");
                });
                return;

            case Trial.Fire:
            {
                foreach (var t in _targets) (t.X, t.Y) = (1.15 * Math.Sin(now * 0.55 + t.Phase), -0.26 + 0.42 * Math.Sin(now * 0.83 + t.Phase * 2.1));
                if (!_won && age > 0.8 && _r > 0.45 && now >= _shotAt)
                {
                    _shotAt = now + 1 / 12.0; // im Takt des Triggers
                    var aim = Pointer() ?? (0, -0.26);
                    World.Tracer(aim.Item1, aim.Item2);
                    Score.Shot();
                    _view.Vibrate(0.55, 55);
                    _glow = 0.8;
                    foreach (var t in _targets.Where(t => !t.Done && Math.Abs(t.X - aim.Item1) < 0.24 && Math.Abs(t.Y - aim.Item2) < 0.24))
                    {
                        if (++t.Hits < 4) { t.Power = 1.4; continue; }
                        t.Done = true;
                        Caught(t, ++_count + 3);
                    }
                }
                World.Speed = 2 + 6 * _r;
                ShowTargets(age, dt);
                if (_count == _targets.Count) Win("Sauber getroffen.");
                return;
            }

            case Trial.Drive:
            {
                var (gas, brake) = _won ? (0, 1) : (_r, _l);
                _speed = Math.Clamp(_speed + dt * (gas * 95 * (1.08 - _speed / 330) - brake * 190 - (gas < 0.05 ? 9 : 0)), 0, 320);
                World.Speed = _speed / 36;
                Score.Engine = _speed < 1 && gas < 0.05 ? 0 : 0.10 + 0.75 * _speed / 320 + 0.15 * gas;
                _meter.Text = $"{_speed:0} km/h";
                if (_speed > 5 && now >= _nearAt)
                {
                    _nearAt = now + 0.09;
                    // Bremsen aus hohem Tempo rüttelt wie ein ABS
                    _view.Vibrate(brake > 0.3 ? 0.35 + 0.35 * _speed / 320 : 0.04 + 0.22 * _speed / 320, brake > 0.3 ? 50 : 95);
                }
                if (!_topSpeed && _speed >= 250)
                {
                    _topSpeed = true;
                    World.Ripple(0, -0.1);
                    Score.Impact();
                    Title("Und jetzt voll bremsen!", _feel?.Adaptive == true ? $"{Trigger(PadAction.PrevFilter)} durchtreten. Das Pedal wehrt sich." : $"{Trigger(PadAction.PrevFilter)} durchtreten.");
                }
                else if (_topSpeed && _speed < 2) Win("Steht.");
                return;
            }
        }
    }

    private void Caught(Target t, int note)
    {
        World.Ripple(t.X, t.Y);
        Score.Shot();
        Score.Ring(note, 0.2, t.X / 1.5);
        _view.Vibrate(0.7, 120);
        _glow = 1;
    }

    private void ShowTargets(double age, double dt)
    {
        var shown = Math.Clamp((age - 0.7) / 0.6, 0, 1);
        foreach (var t in _targets) t.Power = Math.Max(1, t.Power - dt * 2);
        World.Targets(_targets.Where(t => !t.Done).Select(t => (t.X, t.Y, t.Power * shown * 0.7)));
        Dots(_targets.Count, _count);
    }

    private int _dotState = -1;

    private void Dots(int all, int done)
    {
        if (_dots.Children.Count == all && _dotState == done) return;
        _dotState = done;
        _dots.Children.Clear();
        for (var i = 0; i < all; i++) _dots.Children.Add(new Avalonia.Controls.Border { Width = 12, Height = 12, CornerRadius = new CornerRadius(6), Background = Ui.Brush(i < done ? Color.Parse("#FFC868") : Colors.White, i < done ? 1 : 0.3) });
    }

    private void HandleTrial(PadAction action)
    {
        if (action == PadAction.System) { LeaveDevice(); return; }
        if (Now - _trialAt < 0.6) return;
        if (action == PadAction.Confirm) { Click(); StartTrial(Trial + 1); }
        else if (action == PadAction.Back) StartTrial(Trial.Meet);
    }

    // ---------- Skins zum Anfassen ----------

    private void PlaySkin(double now)
    {
        var both = Chosen.Id == "switch";
        Score.Charge = both ? 0 : _r * 0.55;
        if (Math.Max(_l, _r) > 0.1 && now >= _nearAt) { _nearAt = now + 0.09; _view.Vibrate(0.04 + 0.3 * _r * _r, 100); }
        if (both)
        {
            // Erst wenn beide Hälften zusammen sind, macht es Klick
            var closed = _l > 0.85 && _r > 0.85;
            if (closed && !_snapped) Burst(0, -0.26);
            _snapped = closed || _snapped && Math.Min(_l, _r) > 0.5;
            return;
        }
        if (!Released(0.55)) return;
        var at = Chosen.Id == "xbox" ? (0, -0.24) : Pointer() ?? (0, -0.2);
        Burst(at.Item1, at.Item2);
    }

    private void Burst(double x, double y)
    {
        Bursts++;
        World.Burst(x, y);
        Score.Shot();
        for (var i = 0; i < 6; i++) Score.Ring(i + 3, 0.12, i * 0.3 - 0.8);
        _view.Vibrate(0.9, 220);
        _glow = 1;
    }

    /// <summary>Wie oft sich eine Welt entladen hat.</summary>
    public int Bursts { get; private set; }

    // ---------- Fenster zur echten Oberfläche ----------

    /// <summary>Die Oberfläche in diesem Skin hinter der Einführung zeigen, null blendet sie wieder aus.</summary>
    public event Action<Skin?>? Peek;
    /// <summary>Ohne Auswahl verlassen.</summary>
    public event Action? Cancelled;
    private bool _peek;
    private double _portal, _peekAt, _menuAt = -10;
    private Skin? _shown;
    public bool Peeking => _portal > 0.99;

    private void TogglePeek()
    {
        // Eine gehaltene Taste auf der Tastatur meldet sich immer wieder
        var repeat = Now - _menuAt < 0.3 && _feel is null;
        _menuAt = Now;
        if (repeat) return;
        _peek = !_peek;
        _peekAt = Now;
        Score.Ring(_peek ? 7 : 3, 0.16);
        _view.Vibrate(0.35, 80);
        SkinHints();
    }

    private void UpdatePortal(double now, double dt)
    {
        var open = _peek && Chapter == Chapter.Skins && now >= _peekAt;
        if (open && _shown != Chosen && _portal <= 0) { _shown = Chosen; Peek?.Invoke(_shown); }
        open &= _shown == Chosen;
        _portal = Math.Clamp(_portal + (open ? dt / 0.75 : -dt / 0.3), 0, 1);
        World.Portal = _portal;
        if (_portal <= 0 && _shown is not null && !open) { _shown = null; Peek?.Invoke(null); }
    }

    private void SkinHints()
    {
        var hints = new List<(PadAction, string)> { (PadAction.Left, ""), (PadAction.Right, "Skin wechseln"), (PadAction.Confirm, "Den nehme ich"), (PadAction.Menu, _peek ? "Fenster schließen" : "Hineinsehen") };
        if (!_peek)
        {
            if (Chosen.Id == "switch" && _glyphs() != GlyphSet.Keyboard) hints.Add((PadAction.PrevFilter, ""));
            hints.Add((PadAction.NextFilter, Grips[Chosen.Id].Verb));
        }
        hints.Add((PadAction.Back, _solo ? "Abbrechen" : "Zurück"));
        Hints([.. hints]);
    }

    // ---------- Maus ----------

    private (double, double) At(PointerEventArgs e)
    {
        var p = e.GetPosition(this);
        var half = Math.Max(1, Bounds.Height / 2);
        return ((p.X - Bounds.Width / 2) / half, p.Y / half - 1);
    }

    private void OnPress(object? sender, PointerPressedEventArgs e)
    {
        (_pointer, _pressedAt) = (true, Now);
        if (Chapter is Chapter.Spark or Chapter.Skins) return;
        Handle(PadAction.Confirm);
    }

    private void OnRelease(object? sender, PointerReleasedEventArgs e)
    {
        var shortly = _pointer && Now - _pressedAt <= 0.3;
        _pointer = false;
        if (Chapter != Chapter.Skins || !shortly) return;
        // Kurz klicken wählt, halten lädt die Welt auf
        var x = e.GetPosition(this).X / Math.Max(1, Bounds.Width);
        Handle(x < 0.15 ? PadAction.Left : x > 0.85 ? PadAction.Right : PadAction.Confirm);
    }
}
