using System.Numerics;
using Avalonia;
using Avalonia.Input;
using Avalonia.Media;
using Gameview.Core;
using SkiaSharp;

namespace Gameview;

public enum Trial { Meet, Sticks, Motion, Paint, Bow, Fire, Drive, Fly }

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
    private double _wonAt;

    public Trial Trial { get; private set; }
    /// <summary>Gefangene Lichter oder Treffer in der laufenden Probe.</summary>
    public int Hits => _count;
    /// <summary>Effekt für die adaptiven Trigger, passend zu dem, was gerade passiert.</summary>
    public TriggerMode Triggers => Chapter switch
    {
        Chapter.Device => Trial switch { Trial.Bow => TriggerMode.Bow, Trial.Fire => TriggerMode.MachineGun, Trial.Drive or Trial.Fly => TriggerMode.Pedals, _ => TriggerMode.Click },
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
        World.Pose = Chapter == Chapter.Device && Trial is Trial.Meet or Trial.Motion ? Stronger(_pose.Turn) : Quaternion.Identity;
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
        World.Aim = Chapter == Chapter.Skins || Chapter == Chapter.Device && Trial is Trial.Motion or Trial.Fire or Trial.Drive ? Pointer() : null;
        World.Middle = Chapter == Chapter.Device && Trial == Trial.Sticks ? -0.26 : 0;
        World.Spark = !(Chapter == Chapter.Device && Trial == Trial.Paint);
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
        if (trial == Trial.Motion && _feel?.Pose is null) trial++;
        if (trial == Trial.Paint && _feel?.Touchpad != true) trial++;
        if (trial > Trial.Meet && _feel is null || trial > Trial.Fly) { LeaveDevice(); return; }
        _plan.Clear();
        _targets.Clear();
        _strokes.Clear();
        Array.Clear(_round);
        (_painted, _finger) = (0, null);
        World.Lines([]);
        World.Rings([]);
        World.Fold = (1, 0, 1);
        (_twist, _merge) = ([(0, 0, 0), (0, 0, 0)], 0);
        _act = null;
        (Funke.Shown, Funke.Coat) = (true, Funke.Warm);
        if (trial != Trial.Meet) Score.Whoosh(1, 0.3);
        (Score.Energy, Score.Wind, Score.Pulse) = (trial switch { Trial.Meet => 0.25, Trial.Sticks => 0.45, Trial.Motion => 0.5, Trial.Paint => 0.35, Trial.Bow => 0.3, Trial.Fire => 0.85, Trial.Drive => 0.7, _ => 1 }, 0, trial < Trial.Fire);
        (Trial, _trialAt, _count, _won, _topSpeed, _peak, _speed) = (trial, Now, 0, false, false, 0, 0);
        World.Speed = Score.Engine = 0;
        (_shots, _shotAt) = (0, -10);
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
            case Trial.Sticks:
                World.Tint(Color.Parse("#1C4A8A"), Color.Parse("#0C0618"));
                World.Morph(Shape.Twins, 1.6, 0.7);
                Score.Chord(-4, 3, 8, 15);
                Title("Dreh zwei Galaxien.", "Zieh mit beiden Sticks große Kreise. So siehst du auch, ob sie überall hinkommen.");
                break;
            case Trial.Motion:
                World.Tint(Color.Parse("#0E6A66"), Color.Parse("#04101E"));
                World.Form(IntroFigure.Device(_glyphs()), 1.4, 0.5);
                Score.Chord(0, 7, 14, 16);
                foreach (var (i, p) in new[] { (-1.2, -0.62), (1.2, -0.05), (0.0, -0.84), (-1.15, 0.12), (1.25, -0.72) }.Index()) _targets.Add(new Target { X = p.Item1, Y = p.Item2, Phase = i });
                Title("Jetzt lenkst du ihn.", "Neig und dreh den Controller. Hol mit Funke alle Lichter.");
                break;
            case Trial.Paint:
                World.Tint(Color.Parse("#5A1E8C"), Color.Parse("#070518"));
                World.Morph(Shape.Void, 1.2, 0.4);
                Score.Chord(-2, 5, 10, 17);
                Title("Malt zusammen.", "Streich mit dem Finger über das Touchfeld. Es kann gar nicht schiefgehen.");
                break;
            case Trial.Bow:
                World.Tint(Color.Parse("#7A3A12"), Color.Parse("#0A0818"));
                World.Morph(Shape.Bow, 1.4, 0.6);
                Score.Chord(-5, 2, 7, 14);
                After(0.7, () => Say("Ich bin der Pfeil!", Mood.Focus));
                Title("Spann den Bogen.", adaptive ? $"Zieh {right} langsam durch. Spürst du, wie die Sehne immer schwerer wird? Dann lass los." : $"Zieh {right} langsam durch und lass los.");
                break;
            case Trial.Fire:
                World.Tint(Color.Parse("#7A1B34"), Color.Parse("#0A0614"));
                World.Morph(Shape.Barrel, 1.4, 0.4);
                Score.Chord(-3, 4, 9, 16);
                foreach (var i in Enumerable.Range(0, 4)) _targets.Add(new Target { Phase = i * 1.7 });
                After(0.7, () => Say("Feuer frei!", Mood.Focus));
                Title("Jetzt mit Druck.", $"Ziel {(moves ? "durch Bewegen oder mit dem Stick" : "mit dem Stick")} und halte {right}. {(adaptive ? "Der Trigger rattert bei jedem Schuss." : "Du spürst jeden Schuss.")}");
                break;
            case Trial.Drive:
                World.Tint(Color.Parse("#2A2A9C"), Color.Parse("#08041A"));
                World.Morph(Shape.Road, 1.4, 0.4);
                Score.Chord(-7, 0, 5, 12);
                _meter.Opacity = 1;
                After(0.7, () => Say("Wer zuerst da ist!", Mood.Happy));
                Title("Gib Gas.", $"{right} beschleunigt, lenken kannst du {(moves ? "durch Neigen" : "mit dem Stick")}. Schaffst du 250?");
                break;
            case Trial.Fly:
                World.Tint(Color.Parse("#B0502A"), Color.Parse("#1A1038"));
                World.Morph(Shape.Sky, 1.6, 0.5);
                Score.Play(IntroScore.Theme.Full);
                Score.Brightness = 0.9;
                (_x, _y, _vx, _vy, _way, _pass) = (0, 0, 0, 0, 0, 0);
                After(0.8, () => Say("Halt dich fest!", Mood.Happy));
                Title("Und jetzt: flieg.", $"Lenk {(moves ? "durch Neigen oder mit dem Stick" : "mit dem Stick")} durch die Ringe. {right} gibt Schub.");
                break;
        }
    }

    private void Win(string title)
    {
        if (_won) return;
        (_won, _wonAt) = (true, Now);
        Title(title);
        Score.Impact();
        for (var i = 0; i < 5; i++) Score.Ring(i + 4, 0.14, i * 0.4 - 0.8);
        _view.Vibrate(0.8, 350);
        _glow = 1;
        Say(Trial switch { Trial.Sticks => "Huiiii!", Trial.Paint => "Schön!", Trial.Bow => "Nochmal!", Trial.Drive => "Uff …", Trial.Fly => "Wir fliegen!", _ => "Ja!" }, Trial is Trial.Sticks or Trial.Drive ? Mood.Dizzy : Mood.Happy);
        if (Trial != Trial.Drive) Funke.Spin();
        // Für jede geschaffte Probe ein Stern, aber nur einmal
        if (_earned.Add(Trial))
        {
            Funke.Award(StarColor(Trial), Now + 0.35); // gleich vergeben, auch wer sofort weiterdrückt behält ihn
            After(0.35, () => { Score.Ring(9 + Funke.Stars, 0.2, 0); _view.Vibrate(0.35, 60); });
        }
        var next = Trial + 1;
        After(Trial is Trial.Sticks or Trial.Paint ? 3 : 2.3, () => StartTrial(next));
    }

    private readonly HashSet<Trial> _earned = [];
    private static SKColor StarColor(Trial trial) => trial switch
    {
        Trial.Sticks => new(90, 200, 255), Trial.Motion => new(70, 240, 200), Trial.Paint => new(200, 110, 255), Trial.Bow => new(255, 170, 60),
        Trial.Fire => new(255, 90, 90), Trial.Drive => new(255, 90, 210), _ => new(255, 225, 90)
    };

    private void LeaveDevice()
    {
        World.Fold = (1, 0, 1);
        World.Speed = Score.Engine = Score.Wind = 0;
        World.Targets([]);
        World.Lines([]);
        World.Rings([]);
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
                if (_r > 0.5 && !_won && _shots == _count) Feel(Mood.Focus, 0.2);
                if (_r > 0.15 && now >= _nearAt && !_won) { _nearAt = now + 0.07; _view.Vibrate(0.03 + 0.22 * _r * _r, 80); }
                if (_won || age < 0.8 || !Released(0.7)) return;
                World.Loose();
                Score.Shot();
                Score.Whoosh(1, 0.4, 0.3);
                (_shots, _shotAt) = (_count + 1, now);
                _view.Vibrate(0.9, 90);
                After(0.2, () =>
                {
                    World.Ripple(1.28, -0.22);
                    Score.Shot();
                    Score.Ring(_count + 5, 0.18, 0.8);
                    _view.Vibrate(0.6, 160);
                    _glow = 1;
                    Funke.Squash(-0.9);
                    Feel(Mood.Dizzy, 0.5);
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
                    Funke.Squash(0.12);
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
                Score.Wind = Math.Clamp(_speed / 420, 0, 0.8);
                Score.Energy = 0.5 + 0.5 * _speed / 320;
                Score.Engine = _speed < 1 && gas < 0.05 ? 0 : 0.10 + 0.75 * _speed / 320 + 0.15 * gas;
                _meter.Show(_speed, gas, brake, _topSpeed);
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

            case Trial.Paint: PlayPaint(now, age); return;
            case Trial.Sticks: PlaySticks(now, age, dt); return;
            case Trial.Fly: PlayFlight(now, dt, age); return;
        }
    }

    // ---------- Malen und Sticks ----------

    private const double InkNeeded = 2.6;
    private const int Sectors = 32;
    private readonly List<(float X1, float Y1, float X2, float Y2, double At, float Hue)> _strokes = [];
    private readonly bool[] _round = new bool[Sectors * 2];
    private double _painted;
    private (double X, double Y)? _finger;

    /// <summary>Die Farbe wandert mit dem Strich durch den Regenbogen.</summary>
    private float InkHue => (float)((190 + _painted * 130) % 360);

    /// <summary>Wie viel vom Kreis beide Sticks schon abgefahren sind, 0 bis 1.</summary>
    internal double Circled => _round.Count(x => x) / (double)_round.Length;

    private void PlayPaint(double now, double age)
    {
        if (_feel?.Touch is { } touch && age > 0.5)
        {
            (double X, double Y) at = ((touch.X - 0.5) * 1.5, IntroWorld.FoldY + (touch.Y - 0.5) * 1.0);
            if (_finger is { } from)
            {
                var length = Math.Sqrt(Math.Pow(at.X - from.X, 2) + Math.Pow(at.Y - from.Y, 2));
                if (length > 0.012)
                {
                    _strokes.Add(((float)from.X, (float)from.Y, (float)at.X, (float)at.Y, now, InkHue));
                    _painted += length;
                    _finger = at;
                    if (now >= _nearAt)
                    {
                        _nearAt = now + 0.09;
                        Score.Ring((int)(touch.X * 9), 0.08, touch.X * 2 - 1);
                        _view.Vibrate(Math.Min(0.4, 0.05 + length * 2), 60);
                    }
                }
            }
            else
            {
                _finger = at;
                World.Ripple(at.X, at.Y);
            }
        }
        else _finger = null;
        // Fertige Bilder bleiben stehen
        if (!_won) _strokes.RemoveAll(s => now - s.At > 9);
        if (_strokes.Count > 260) _strokes.RemoveRange(0, _strokes.Count - 260);
        // Die Farbe wandert beim Malen durch den Regenbogen
        World.Lines(_strokes.Select((s, i) => (s.X1, s.Y1, s.X2, s.Y2, (float)(_won ? 1 : Math.Min(1, (9 - (now - s.At)) / 2)), s.Hue)));
        // Sechsfach gespiegelt. Zum Schluss dreht sich das Bild und wächst auf den Betrachter zu
        var done = _won ? now - _wonAt : 0;
        World.Fold = (6, age * 0.05 + 0.55 * done * done, 1 + 0.10 * done * done);
        Dots(5, (int)Math.Min(5, _painted / InkNeeded * 5));
        if (_painted >= InkNeeded) Win("Ein Kunstwerk.");
    }

    /// <summary>Je Galaxie: Drehung, Schwung und letzter Winkel des Sticks.</summary>
    private (double Turn, double Speed, double Angle)[] _twist = [(0, 0, 0), (0, 0, 0)];
    private double _merge;

    /// <summary>Die Sticks schubsen zwei Galaxien an. Der Schwung bleibt eine Weile.</summary>
    private void Spin(PadFeel f, double now, double dt)
    {
        for (var side = 0; side < 2; side++)
        {
            var (x, y) = side == 0 ? (f.LeftX, f.LeftY) : (f.RightX, f.RightY);
            var (turn, speed, angle) = _twist[side];
            var push = Math.Min(1, Math.Sqrt(x * x + y * y));
            if (push > 0.4 && dt > 0)
            {
                var at = Math.Atan2(y, x);
                var way = Math.IEEERemainder(at - angle, Math.Tau);
                if (Math.Abs(way) < 1.6) speed += (Math.Clamp(way / dt, -14, 14) - speed) * Math.Min(1, dt * 5);
                angle = at;
            }
            speed += ((side == 0 ? 0.35 : -0.35) - speed) * Math.Min(1, dt * 0.55);
            _twist[side] = (turn + speed * dt, speed, angle);
        }
        _merge = _won ? Math.Clamp((now - _wonAt - 0.2) / 1.9, 0, 1) : 0;
        World.TwinMerge = _merge;
        World.LeftTwin = (_twist[0].Turn, f.LeftX * (1 - _merge), f.LeftY * (1 - _merge));
        World.RightTwin = (_twist[1].Turn, f.RightX * (1 - _merge), f.RightY * (1 - _merge));
        World.TwinPower = _won ? 1 : Circled;
    }

    private void PlaySticks(double now, double age, double dt)
    {
        if (_feel is not { } f) return;
        Spin(f, now, dt);
        var lines = new List<(float, float, float, float, float, float)>();
        const float radius = 0.4f, middle = -0.26f;
        var fresh = false;
        for (var side = 0; side < 2; side++)
        {
            var (x, y) = side == 0 ? (f.LeftX, f.LeftY) : (f.RightX, f.RightY);
            var cx = side == 0 ? -0.72f : 0.72f;
            var push = Math.Sqrt(x * x + y * y);
            if (push > 0.85 && age > 0.4)
            {
                var sector = (int)Math.Floor((Math.Atan2(y, x) + Math.PI) / (2 * Math.PI) * Sectors) % Sectors;
                if (!_round[side * Sectors + sector]) { _round[side * Sectors + sector] = true; fresh = true; }
            }
            var hue = side == 0 ? 190f : 320f;
            for (var i = 0; i < Sectors; i++)
            {
                var (a, b) = (i * Math.Tau / Sectors - Math.PI, (i + 0.72) * Math.Tau / Sectors - Math.PI);
                lines.Add((cx + radius * (float)Math.Cos(a), middle + radius * (float)Math.Sin(a), cx + radius * (float)Math.Cos(b), middle + radius * (float)Math.Sin(b),
                    (_round[side * Sectors + i] ? 0.8f : 0.13f) * (float)Math.Max(0, 1 - 3 * _merge), hue));
            }
            var length = Math.Max(1, push);
            var (tx, ty) = (cx + radius * (float)(x / length), middle + radius * (float)(y / length));
            if (_won) continue;
            lines.Add((tx, ty, tx + 0.001f, ty, 1.6f, hue));
        }
        World.Lines(lines);
        // Je mehr geschafft ist, desto heller glüht die Mitte
        World.Charge = _won ? 0.45 * _merge : 0;
        Score.Charge = _won ? 0 : 0.5 * Circled;
        if (fresh)
        {
            Score.Ring((int)(Circled * 14), 0.09, 0);
            _view.Vibrate(0.08 + 0.3 * Circled, 40);
        }
        // Losgelassen: wandert ein Stick von selbst?
        if (f.LeftX == 0 && f.LeftY == 0 && f.RightX == 0 && f.RightY == 0 && age > 1)
        {
            var (l, r) = (f.LeftRaw * 100, f.RightRaw * 100);
            var drift = l > 8 || r > 8 ? " · Drift spürbar, die Totzone fängt ihn ab" : "";
            _sub.Text = $"Ruhelage: links {l:0} %, rechts {r:0} %{drift}. Jetzt große Kreise ziehen.";
        }
        Dots(8, (int)(Circled * 8));
        if (_round.Count(x => x) >= Sectors * 2 - 4) Win("Rundum gesund.");
    }

    // ---------- Flug ----------

    private const int Gates = 12;
    private double _x, _y, _vx, _vy, _way;
    private int _pass, _shots;

    private static (double X, double Y, double At) Gate(int i) => (1.05 * Math.Sin(i * 0.92 + 0.4), 0.46 * Math.Sin(i * 1.7 + 0.6), 9 + i * 5.2);
    /// <summary>Wo der nächste Ring liegt, für die Tests.</summary>
    internal (double X, double Y) NextGate => _pass < Gates ? (Gate(_pass).X - _x, Gate(_pass).Y - _y) : default;

    /// <summary>Gleiten über den Wolken. Funke fliegt voraus, die Kamera hängt an einem Gummiband.</summary>
    private void PlayFlight(double now, double dt, double age)
    {
        var f = _feel ?? new PadFeel();
        var (sx, sy) = (Math.Clamp(f.LeftX + f.RightX + _pose.Aim.X, -1, 1), Math.Clamp(f.LeftY + f.RightY + _pose.Aim.Y, -1, 1));
        if (_won) (sx, sy) = (0, -0.25);
        var ease = Math.Min(1, dt * 6);
        _vx += (sx * 1.9 - _vx) * ease; _vy += (sy * 1.35 - _vy) * ease;
        _x = Math.Clamp(_x + _vx * dt, -1.6, 1.6); _y = Math.Clamp(_y + _vy * dt, -0.75, 0.75);
        var boost = _won ? 1 : _r;
        _speed += ((age < 0.8 ? 2 : 4.2 + 5.2 * boost) - _speed) * Math.Min(1, dt * 2.5);
        _way += _speed * dt;
        World.Speed = _speed;
        World.Flight = (_vx * 0.42, -_vy * 0.35, -_y * 0.55);
        Score.Wind = 0.25 + 0.6 * boost;
        if (now >= _nearAt) { _nearAt = now + 0.1; _view.Vibrate(0.03 + 0.16 * boost, 110); }

        // Bild: erst zur Kamera rücken, dann mit ihr in die Kurve legen
        double camX = _x * 0.8, camY = _y * 0.8, bank = _vx * 0.42 * 0.45;
        (double X, double Y, double Scale) View(double x, double y, double ahead)
        {
            var scale = 1.7 / (ahead + 1.6);
            var (px, py) = ((x - camX) * scale, (y - camY) * scale);
            return (px * Math.Cos(bank) + py * Math.Sin(bank), -px * Math.Sin(bank) + py * Math.Cos(bank) - 0.12, scale);
        }
        var me = View(_x, _y, 0);
        _seat = (me.X, me.Y);

        var rings = new List<(float, float, float, float, float, float)>();
        for (var i = Gates - 1; i >= 0; i--)
        {
            var gate = Gate(i);
            var ahead = gate.At - _way;
            if (i == _pass && ahead <= 0)
            {
                _pass++;
                var (dx, dy) = (gate.X - _x, gate.Y - _y);
                var at = View(gate.X, gate.Y, 0);
                Score.Whoosh(Math.Clamp(at.X, -1, 1), 0.45, 0.4);
                if (dx * dx + dy * dy < 0.46 * 0.46)
                {
                    _count++;
                    World.Ripple(at.X, at.Y);
                    Score.Ring(_count + 3, 0.2, at.X * 0.6);
                    _view.Vibrate(0.75, 110);
                    _glow = 1;
                    Funke.Squash(-0.5);
                    Feel(Mood.Happy, 0.7);
                    if (_count % 4 == 0) { Funke.Spin(); Say(_count switch { 4 => "Juhuu!", 8 => "Schneller!", _ => "Alle!" }, Mood.Happy, 1.1); }
                }
                else Feel(Mood.Wow, 0.6);
            }
            if (ahead is < -1.2 or > 34) continue;
            var v = View(gate.X, gate.Y, ahead);
            var power = Math.Clamp((34 - ahead) / 14, 0, 1) * (ahead < 0 ? Math.Max(0, 1 + ahead / 1.2) : 1);
            rings.Add(((float)v.X, (float)v.Y, (float)(0.42 * v.Scale), (float)power, i == _pass ? 48 : 190, (float)(now * 1.4 + i)));
        }
        World.Rings(rings);
        Dots(Gates, _count);
        if (_pass < Gates || _won) return;
        Win(_count == Gates ? "Zwölf von zwölf. Wahnsinn." : _count >= 6 ? "Du fliegst wie ein Profi." : "Und schon kannst du fliegen.");
        After(1.5, () => { World.Flash(); Score.Impact(); });
    }

    /// <summary>Funkes Platz im Flug.</summary>
    private (double X, double Y) _seat;

    // ---------- Funke spielt mit ----------

    private void PlayRole(double now)
    {
        var aim = Pointer() ?? (0, -0.26);
        switch (Trial)
        {
            case Trial.Sticks when _feel is { } f:
            {
                // Er hängt am Stick, der weiter ausschlägt
                double l = f.LeftX * f.LeftX + f.LeftY * f.LeftY, r = f.RightX * f.RightX + f.RightY * f.RightY;
                if (_won || Math.Max(l, r) < 0.05) { Funke.Goal = (0, -0.26); Funke.Size = _won ? 1.6 : 1.2; if (_won) Funke.Mood = Mood.Wow; return; }
                var left = l >= r - 0.1 && (l > r + 0.1 || Math.Sin(now * 1.1) > 0);
                var (x, y) = left ? (f.LeftX, f.LeftY) : (f.RightX, f.RightY);
                var length = Math.Max(1, Math.Sqrt(Math.Max(l, r)));
                Funke.Goal = ((left ? -0.72 : 0.72) + 0.4 * x / length, -0.26 + 0.4 * y / length);
                Funke.Mood = Circled > 0.6 ? Mood.Wow : Mood.Happy;
                return;
            }
            case Trial.Motion:
                Funke.Goal = aim;
                Funke.Mood = _count > 2 ? Mood.Happy : Mood.Calm;
                return;
            case Trial.Paint:
                if (_finger is not { } at) { Funke.Goal = (0.9 * Math.Sin(now * 0.7), -0.72); Funke.Look = (0, -0.2); return; }
                (Funke.Tight, Funke.Goal, Funke.Mood) = (true, at, Mood.Happy);
                Funke.Coat = SKColor(InkHue);
                return;
            case Trial.Bow:
            {
                // Sitzt auf der Pfeilspitze, fliegt mit und kommt für den nächsten Schuss zurück
                var since = now - _shotAt;
                var tip = (-0.64 - 0.78 * _r + 0.98, -0.22);
                Funke.Look = (1.28, -0.22);
                if (_shots > 0 && since < 0.75) { Funke.Tight = since < 0.4; Funke.Goal = (1.22, -0.22); return; }
                (Funke.Tight, Funke.Goal) = (since > 1.1 && _trialAt < now - 1, tip);
                Funke.Mood = _r > 0.2 ? Mood.Focus : Mood.Calm;
                return;
            }
            case Trial.Fire:
                Funke.Goal = aim;
                Funke.Mood = _r > 0.3 ? Mood.Focus : Mood.Calm;
                return;
            case Trial.Drive:
            {
                var fast = _speed / 320;
                // Beim Bremsen klebt er an der Scheibe
                if (_topSpeed && _speed > 2 && _l > 0.3) { Funke.Goal = (0, -0.18); Funke.Size = 3.4; Funke.Mood = Mood.Dizzy; return; }
                Funke.Goal = (aim.Item1 / Reach * 0.55 + 0.02 * fast * Math.Sin(now * 31), -0.02 - 0.10 * fast);
                Funke.Size = _won ? 1.6 : 1.15 - 0.3 * fast;
                Funke.Wind = (0, 1.6 * fast);
                Funke.Mood = fast > 0.62 ? Mood.Wow : fast > 0.1 ? Mood.Happy : Mood.Calm;
                return;
            }
            case Trial.Fly:
                Funke.Goal = _seat;
                Funke.Size = 1.25;
                Funke.Wind = (_vx * 0.5, 0.5 + 1.2 * _r);
                Funke.Mood = _r > 0.6 ? Mood.Wow : Mood.Happy;
                return;
        }
    }

    private static SkiaSharp.SKColor SKColor(double hue) => SkiaSharp.SKColor.FromHsv((float)hue, 72, 100);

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
