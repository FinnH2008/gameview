namespace Gameview;

/// <summary>
/// Das Lichtrennen der Controller-Demo: Startampel, Kurven, Turboringe, mit 300 durch die Lichtmauer und dann voll in die Bremse.
/// Nur die Regeln, gezeichnet wird in <see cref="IntroWorld"/>. Ein Streckenmaß sind sieben Meter.
/// </summary>
internal sealed class Race
{
    public enum Leg { Lights, Run, Stop, Done }

    [Flags]
    public enum News { None = 0, Lamp = 1, Go = 2, Perfect = 4, Gear = 8, Gate = 16, Ring = 32, Edge = 64, Wall = 128, Through = 256, TooSlow = 512, Crash = 1024, Stopped = 2048 }

    public const double Goal = 300, Top = 400, Metres = 7, Half = 1.15, View = 24, GateGap = 2.6, RingGap = 13, Lamps = 3;
    private const double FirstRing = 20, Catch = 0.42, LampAt = 0.9, LampGap = 0.75, GoAt = LampAt + Lamps * LampGap;
    private static readonly double[] Gears = [0, 62, 108, 160, 214, 266, 324, 400];

    public Leg Now { get; private set; }
    /// <summary>Seit Beginn der Probe und seit Grün, in Sekunden.</summary>
    public double Age { get; private set; }
    public double Time { get; private set; }
    /// <summary>So lange dauerte es von 0 auf 300, null solange nicht geschafft.</summary>
    public double? Took { get; private set; }
    public double Way { get; private set; }
    /// <summary>Platz quer zur Straße, der Rand liegt bei <see cref="Half"/>.</summary>
    public double X { get; private set; }
    public double Speed { get; private set; }
    public double Steer { get; private set; }
    public int Gear { get; private set; } = 1;
    /// <summary>Drehzahl im Gang, 0 bis 1.</summary>
    public double Revs { get; private set; }
    /// <summary>Frischer Schub durch einen Ring, klingt ab.</summary>
    public double Boost { get; private set; }
    /// <summary>Hinter der Lichtmauer zieht sich alles in die Länge, 1 klingt auf 0 ab.</summary>
    public double Warp { get; private set; }
    /// <summary>Wo die Lichtmauer oder die letzte Wand steht, null ohne.</summary>
    public double? Wall { get; private set; }
    public int Rings { get; private set; }
    public int Lit { get; private set; }
    public double Pace => Speed / 3.6 / Metres;
    /// <summary>Meter bis zur Wand.</summary>
    public double Left => Wall is { } w ? Math.Max(0, (w - Way) * Metres) : 0;
    private readonly HashSet<int> _taken = [];
    private bool _edge;
    private double _pending, _straight = 1e9, _wasGas, _gasAt = -10;

    // ---------- Strecke ----------

    private double Bends(double s) => Smooth((s - 8) / 26) * (1 - Smooth((s - _straight) / 14));
    private static double Smooth(double x) { x = Math.Clamp(x, 0, 1); return x * x * (3 - 2 * x); }
    /// <summary>Verlauf der Mittellinie nach rechts und nach oben.</summary>
    public double Side(double s) => Bends(s) * (5.2 * Math.Sin(s / 13) + 1.2 * Math.Sin(s / 7.3 + 1));
    public double Rise(double s) => Bends(s) * (1.10 * Math.Sin(s / 9.5 + 2) + 0.26 * Math.Sin(s / 5.2));
    public double Bend(double s) => (Side(s + 0.5) - 2 * Side(s) + Side(s - 0.5)) * 4;
    /// <summary>Ideallinie: in Kurven innen, dazwischen in Schwüngen. Dort fährt Funke, und dort hängen die Ringe.</summary>
    public double Line(double s)
    {
        var inside = Math.Clamp(Bend(s) / 0.042, -1, 1);
        return inside * 0.66 + (1 - Math.Abs(inside)) * 0.62 * Math.Sin(s / 6.2 - 1.6) * Smooth(s / 12);
    }
    public static double RingAt(int i) => FirstRing + i * RingGap;
    /// <summary>Die nächsten Ringe: Abstand, Platz quer, schon geholt.</summary>
    public IEnumerable<(double Z, double X, bool Taken)> Ahead()
    {
        for (var i = Math.Max(0, (int)Math.Floor((Way - 1.5 - FirstRing) / RingGap)); RingAt(i) < Way + View; i++)
        {
            var s = RingAt(i);
            if (s < Way - 1.5 || Wall is { } w && s > w - 4 || Now is Leg.Stop or Leg.Done) continue;
            yield return (s - Way, Line(s), _taken.Contains(i));
        }
    }

    // ---------- Fahren ----------

    /// <summary>Automatik: hoch am Ende des Gangs, runter mit etwas Abstand.</summary>
    /// <returns>true, wenn geschaltet wurde.</returns>
    private bool Shift(double dt, double gas)
    {
        var gear = Gear;
        while (Gear < Gears.Length - 1 && Speed > Gears[Gear]) Gear++;
        while (Gear > 1 && Speed < Gears[Gear - 1] - 8) Gear--;
        var revs = 0.30 + 0.70 * Math.Clamp((Speed - Gears[Gear - 1] * 0.62) / (Gears[Gear] - Gears[Gear - 1] * 0.62), 0, 1);
        if (Speed < 40) revs = Math.Max(revs, 0.75 * gas * (1 - Speed / 60));
        Revs += (revs - Revs) * Math.Min(1, dt * 14);
        return Gear != gear;
    }

    /// <param name="steer">-1 bis 1. Ohne Eingabe hält der Wagen von selbst die Spur.</param>
    public News Step(double dt, double gas, double brake, double steer)
    {
        var news = News.None;
        if (Now == Leg.Done) { Speed = Math.Max(0, Speed - dt * 260); Shift(dt, 0); return news; }
        Age += dt;
        if (gas > 0.6 && _wasGas <= 0.6) _gasAt = Age;
        _wasGas = gas;
        Boost = Math.Max(0, Boost - dt * 1.5);
        Warp = Math.Max(0, Warp - dt / 1.9);

        if (Now == Leg.Lights)
        {
            // Im Stand darf der Motor schon aufheulen
            Revs += (Math.Min(1, gas * 1.05) - Revs) * Math.Min(1, dt * 7);
            var lit = (int)Math.Clamp(Math.Floor((Age - LampAt) / LampGap) + 1, 0, Lamps);
            if (lit > Lit) { Lit = lit; news |= News.Lamp; }
            if (Age < GoAt) return news;
            Now = Leg.Run;
            return news | News.Go;
        }

        Time += dt;
        // Kaum vor oder gleich nach Grün aufs Gas: fliegender Start
        if (Now == Leg.Run && Speed < 25 && Time is > 0 and < 0.5 && gas > 0.6 && Math.Abs(_gasAt - GoAt) < 0.35 && _pending == 0 && Rings == 0 && !_taken.Contains(-1))
        {
            _taken.Add(-1);
            (_pending, Boost) = (45, 1);
            news |= News.Perfect;
        }

        var share = Speed / 352;
        Speed += dt * (gas * 30 * (1 - share * share) - (gas < 0.05 ? 7 : 0) - brake * 165);
        var gain = Math.Min(_pending, dt * 75);
        _pending -= gain;
        Speed = Math.Clamp(Speed + gain - (Speed > 352 && Now == Leg.Run ? dt * 12 : 0), 0, Top);

        var before = Way;
        Way += Pace * dt;
        var fast = Math.Min(1.3, Speed / 300);
        Steer += (steer - Steer) * Math.Min(1, dt * 7);
        // Der Wagen will zur Mitte zurück, so hält er auch mit schiefem Stick die Spur. In Kurven drückt es ihn nach außen
        var grip = Math.Min(1, fast * 4);
        X += dt * grip * (Steer * (1.0 + 1.6 * fast) - 1.5 * X - Bend(Way) * Pace * Pace * 0.10 * Math.Min(1, Math.Abs(Steer) * 3));
        var edge = Math.Abs(X) > Half - 0.08;
        if (edge)
        {
            // Einmal kräftig, danach nur noch zäh: niemand soll hier hängen bleiben
            X = Math.Clamp(X, -Half - 0.2, Half + 0.2);
            if (Speed > 60) Speed -= _edge ? dt * 5 : 16;
            if (Speed > 5) news |= News.Edge;
        }
        _edge = edge || _edge && Math.Abs(X) > Half - 0.25;

        if (Shift(dt, gas)) news |= News.Gear;
        if (Math.Floor(Way / GateGap) > Math.Floor(before / GateGap)) news |= News.Gate;
        for (var i = Math.Max(0, (int)((before - FirstRing) / RingGap)); RingAt(i) <= Way; i++)
        {
            if (RingAt(i) <= before || Now != Leg.Run || Wall is { } hidden && RingAt(i) > hidden - 4 || Math.Abs(X - Line(RingAt(i))) > Catch) continue;
            if (!_taken.Add(i)) continue;
            Rings++;
            Boost = 1;
            _pending += 26;
            news |= News.Ring;
        }

        if (Now == Leg.Run)
        {
            if (Speed >= Goal && Took is null) Took = Time;
            if (Speed >= Goal && Wall is null)
            {
                Wall = Way + View + 16;
                _straight = Way + View + 1; // ab dort geht es geradeaus, noch außer Sicht
                news |= News.Wall;
            }
            if (Wall is { } wall && Way >= wall)
            {
                if (Speed < Goal - 40) { Wall = Way + View + 10; return news | News.TooSlow; }
                Now = Leg.Stop;
                (Warp, Boost, _pending) = (1, 1, 0);
                Speed = Math.Min(Top, Speed + 45);
                Wall = Way + 62;
                news |= News.Through;
            }
        }
        else if (Way >= Wall)
        {
            Now = Leg.Done;
            news |= News.Crash;
        }
        else if (Speed < 1.5)
        {
            (Now, Speed) = (Leg.Done, 0);
            news |= News.Stopped;
        }
        return news;
    }
}
