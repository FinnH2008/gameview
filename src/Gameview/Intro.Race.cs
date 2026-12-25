using Avalonia.Media;

namespace Gameview;

// Das Lichtrennen: verbindet Regeln, Bild, Ton und Vibration.
public sealed partial class Intro
{
    private Race? _race;
    private double _bestRace = double.MaxValue;
    private int _side = 1;

    private Color RaceLight()
    {
        if (_race is not { } race) return Color.FromRgb(60, 60, 255);
        if (race.Now == Race.Leg.Lights) return race.Lit == 0 ? Color.FromRgb(30, 20, 60) : Color.FromRgb(255, 20, 10);
        if (race.Time < 0.6) return Color.FromRgb(40, 255, 90);
        if (_l > 0.2) return Color.FromRgb(255, 20, 20);
        var (r, g, b) = Track.Tone((float)(race.Speed / Race.Goal));
        return Color.FromRgb((byte)(r * 255), (byte)(g * 200), (byte)(b * 255));
    }

    private void PlayRace(double now, double dt)
    {
        if (_race is not { } race) return;
        var before = race.Now;
        // Neigen und Stick lenken, wie im Auto zählt nur links und rechts
        var steer = _feel is { } f ? Math.Clamp(f.LeftX + f.RightX + _pose.Aim.X * 1.2, -1, 1) : 0;
        var brake = race.Now == Race.Leg.Done ? 1 : _l;
        var news = race.Step(dt, race.Now == Race.Leg.Done ? 0 : _r, race.Now == Race.Leg.Done ? 0 : _l, steer);
        World.Track = new Track(race, brake, now);
        var fast = race.Speed / Race.Goal;
        (World.Speed, _speed) = (race.Pace, race.Speed);

        var stopped = race.Now == Race.Leg.Done;
        Score.Engine = stopped ? 0 : race.Now == Race.Leg.Lights ? 0.06 + 0.60 * race.Revs : 0.08 + 0.72 * race.Revs + 0.12 * Math.Min(1.3, fast);
        Score.Wind = stopped ? 0 : Math.Clamp(0.55 * fast + 0.3 * race.Warp, 0, 0.9);
        Score.Energy = race.Now switch { Race.Leg.Lights => 0.3, Race.Leg.Run => Math.Min(1, 0.55 + 0.5 * fast), _ => 0.35 };
        _meter.Show(race, now, dt);

        if (news.HasFlag(Race.News.Lamp)) { Score.Ring(1, 0.30); Score.Shot(); _view.Vibrate(0.55, 90); _glow = 1; }
        if (news.HasFlag(Race.News.Go))
        {
            Score.Ring(8, 0.30); Score.Ring(10, 0.25);
            Score.Impact();
            Score.Whoosh(0, 0.4, 0.8, true);
            _view.Vibrate(1, 320);
            _meter.Call("Los!");
            Say("Los, los, los!", Mood.Happy, 1.4);
            After(3.2, () => { if (!_won && _race == race && race.Now == Race.Leg.Run && race.Wall is null && race.Speed > 60) Title(""); });
        }
        if (news.HasFlag(Race.News.Perfect)) { _meter.Call("Perfekter Start!"); Score.Ring(11, 0.25); _view.Vibrate(1, 260); World.Funke.Spin(); }
        if (news.HasFlag(Race.News.Gear) && race.Now == Race.Leg.Run) _view.Vibrate(0.75, 55); // der Ruck beim Schalten
        if (news.HasFlag(Race.News.Gate) && fast > 0.12)
        {
            _side = -_side;
            Score.Whoosh(_side * 0.8, 0.05 + 0.13 * Math.Min(1.2, fast), 0.30);
        }
        if (news.HasFlag(Race.News.Ring))
        {
            _count = race.Rings;
            var pan = Math.Clamp(race.X, -1, 1);
            Score.Ring(3 + race.Rings % 9, 0.24, pan);
            Score.Ring(5 + race.Rings % 9, 0.14, -pan);
            Score.Whoosh(pan * 0.5, 0.34, 0.6, true);
            _view.Vibrate(0.95, 200);
            _glow = 1;
            _meter.Call(race.Rings % 4 == 0 ? $"{race.Rings} Ringe!" : "Turbo!");
            if (race.Rings % 4 == 2) Say("Jaaa!", Mood.Happy, 0.9);
        }
        if (news.HasFlag(Race.News.Edge) && now >= _nearAt) { _nearAt = now + 0.05; _view.Vibrate(0.35 + 0.4 * Math.Min(1, fast), 60); }
        if (news.HasFlag(Race.News.Wall))
        {
            Score.Ring(11, 0.25);
            Say("Festhalten!", Mood.Wow, 1.6);
            Title("Da vorn: die Lichtmauer!", "Bleib voll auf dem Gas.");
        }
        if (news.HasFlag(Race.News.TooSlow)) { _meter.Call("Schneller!"); _view.Vibrate(0.8, 200); }
        if (news.HasFlag(Race.News.Through))
        {
            World.Flash();
            World.Ripple(0, -0.1);
            Score.Impact();
            Score.Whoosh(0, 0.5, 1.6, true);
            for (var i = 0; i < 6; i++) Score.Ring(i + 6, 0.16, i * 0.3 - 0.75);
            _view.Vibrate(1, 900);
            World.Funke.Spin();
            Title("");
            var left = Trigger(PadAction.PrevFilter);
            After(0.75, () => Title("Und jetzt voll bremsen!", _feel?.Adaptive == true ? $"{left} durchtreten. Das Pedal wehrt sich." : $"{left} durchtreten, bevor die Wand kommt."));
        }
        if (news.HasFlag(Race.News.Crash))
        {
            World.Flash();
            World.Ripple(0, -0.1);
            _view.Vibrate(1, 1000);
            Win("Rums.", $"Einmal durch die Wand. {Result(race)}");
        }
        if (news.HasFlag(Race.News.Stopped)) Win("Steht.", $"{race.Left:0} Meter vor der Wand. {Result(race)}");

        if (race.Now is Race.Leg.Run or Race.Leg.Stop && now >= _nearAt && race.Speed > 5)
        {
            _nearAt = now + 0.09;
            // Bremsen aus hohem Tempo rüttelt wie ein ABS
            _view.Vibrate(_l > 0.3 ? 0.35 + 0.35 * Math.Min(1.2, fast) : 0.04 + 0.20 * Math.Min(1.2, fast), _l > 0.3 ? 50 : 95);
        }
        else if (race.Now == Race.Leg.Lights && _r > 0.1 && now >= _nearAt) { _nearAt = now + 0.09; _view.Vibrate(0.05 + 0.25 * race.Revs, 95); }
        if (before != race.Now && race.Now == Race.Leg.Done) _wonAt = now;
    }

    /// <summary>Zeit von 0 auf 300 und ob es die beste war.</summary>
    private string Result(Race race)
    {
        if (race.Took is not { } took) return "";
        var text = FormattableString.CurrentCulture($"Von 0 auf 300 in {took:0.0} Sekunden");
        var first = _bestRace == double.MaxValue;
        var better = took < _bestRace - 0.05;
        if (better) _bestRace = took;
        return first ? $"{text}. Geht das schneller?" : better ? $"{text}. Neue Bestzeit!" : FormattableString.CurrentCulture($"{text}, deine Bestzeit ist {_bestRace:0.0}.");
    }

    /// <summary>Funke fährt voraus und zeigt die Ideallinie. Beim Bremsen fliegt er rückwärts an die Scheibe.</summary>
    private void LeadRace(double now)
    {
        if (_race is not { } race || World.Track is not { } track) return;
        var fast = Math.Min(1.2, race.Speed / Race.Goal);
        if (race.Now is Race.Leg.Stop or Race.Leg.Done && (_l > 0.3 || race.Now == Race.Leg.Done) && (race.Speed > 2 || now - _wonAt < 1.4))
        {
            (Funke.Tight, Funke.Goal, Funke.Size, Funke.Mood, Funke.Wind) = (false, (-0.66, -0.02), 2.9, Mood.Dizzy, (0, 0));
            return;
        }
        if (_won) { (Funke.Tight, Funke.Goal, Funke.Size, Funke.Wind) = (false, (0, -0.30), 1.6, (0, 0)); return; }
        // Er hält immer etwas Vorsprung, im Schub kommt man ihm näher
        var ahead = 2.4 + 1.5 * fast - 0.9 * race.Boost + 0.15 * Math.Sin(now * 2.3);
        var (x, y, size) = track.Seen(race.Line(race.Way + ahead), Track.Ground - 0.30 + 0.02 * Math.Sin(now * 9), ahead);
        (Funke.Tight, Funke.Goal) = (now - _trialAt > 1.2, (x, y));
        Funke.Size = Math.Clamp(size * 1.25, 0.5, 1.6);
        Funke.Wind = (-race.Steer * 0.4, 1.7 * fast);
        Funke.Mood = race.Warp > 0.05 || race.Wall is not null && race.Now == Race.Leg.Run ? Mood.Wow : race.Now == Race.Leg.Lights ? Mood.Focus : Mood.Happy;
    }
}
