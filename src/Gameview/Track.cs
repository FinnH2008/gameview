namespace Gameview;

/// <summary>Ein Augenblick des Rennens, fertig zum Zeichnen. Entsteht im Takt der Eingabe und ändert sich danach nicht mehr.</summary>
internal sealed class Track
{
    public const float Near = -1f, Far = 23f, Ground = 0.52f;
    private const int Steps = 48;
    private readonly float[] _side = new float[Steps + 2], _rise = new float[Steps + 2];
    private readonly float _sin, _cos, _shakeX, _shakeY;

    public float Way { get; }
    public float X { get; }
    /// <summary>1 heißt 300 km/h.</summary>
    public float Fast { get; }
    public float Pace { get; }
    public float Boost { get; }
    public float Brake { get; }
    public float Warp { get; }
    /// <summary>Abstand der Lichtmauer oder der letzten Wand, weit weg ohne.</summary>
    public float Wall { get; }
    public bool Final { get; }
    public float Lean { get; }
    public float Wide { get; }
    /// <summary>Blickrichtung über die Strecke, dreht den Himmel mit.</summary>
    public float Heading { get; }
    public float Pitch { get; }
    /// <summary>Farbe der Nacht: 0 blau, 0,5 violett, 1 gold.</summary>
    public float Zone { get; }
    /// <summary>Wo die Straße verschwindet, in halben Bildhöhen.</summary>
    public (float X, float Y) End { get; }
    public (float Z, float X, float Gone)[] Rings { get; }

    public Track(Race race, double brake, double now)
    {
        (Way, X, Pace) = ((float)race.Way, (float)race.X, (float)race.Pace);
        Fast = (float)(race.Speed / Race.Goal);
        (Boost, Warp, Brake) = ((float)race.Boost, (float)race.Warp, (float)brake * Math.Min(1, Fast * 2.5f));
        Final = race.Now is Race.Leg.Stop or Race.Leg.Done;
        Wall = race.Wall is { } w ? (float)(w - race.Way) : 1e6f;
        double s0 = race.Way, side = race.Side(s0), rise = race.Rise(s0), turn = race.Side(s0 + 0.25) - race.Side(s0 - 0.25), climb = race.Rise(s0 + 0.25) - race.Rise(s0 - 0.25);
        (turn, climb) = (turn * 2, climb * 2);
        for (var i = 0; i < _side.Length; i++)
        {
            var z = Near + (Far - Near) * i / Steps;
            _side[i] = (float)(race.Side(s0 + z) - side - turn * z);
            _rise[i] = (float)(race.Rise(s0 + z) - rise - climb * z);
        }
        (Heading, Pitch) = ((float)turn, (float)climb);
        // Der Wagen legt sich in die Kurve
        Lean = (float)(race.Steer * 0.10 * Math.Min(1, Fast * 2) + Math.Clamp(race.Bend(s0) * race.Pace * 0.12, -0.09, 0.09));
        (_sin, _cos) = MathF.SinCos(Lean);
        Wide = 1 - 0.13f * Math.Min(1.3f, Fast) - 0.10f * Boost * Boost - 0.12f * Warp;
        var rough = 0.0035f * Fast * Fast + 0.010f * Brake + (Math.Abs(X) > Race.Half - 0.1 && Fast > 0.05f ? 0.018f : 0);
        (_shakeX, _shakeY) = (rough * MathF.Sin((float)(now % 100) * 67), rough * MathF.Sin((float)(now % 100) * 83 + 1));
        Zone = Final ? 0.12f : Math.Clamp(Fast * 0.95f, 0, 1);
        var rings = race.Ahead().Take(3).Select(r => ((float)r.Z, (float)r.X, r.Taken ? 1f : 0f)).ToArray();
        Rings = rings;
        var (ex, ey, ez) = Place(0, 0.1f, Far - 1);
        End = (ex * 3.2f / (ez + 3.2f), ey * 3.2f / (ez + 3.2f));
    }

    /// <summary>Punkt neben der Straßenmitte in den Raum der Lichtpunkte legen: Kurve, Hügel, Schräglage.</summary>
    public (float X, float Y, float Z) Place(float x, float y, float z)
    {
        var at = Math.Clamp((z - Near) / (Far - Near) * Steps, 0, Steps);
        var (i, f) = ((int)at, at - (int)at);
        x += _side[i] + (_side[i + 1] - _side[i]) * f - X;
        y -= _rise[i] + (_rise[i + 1] - _rise[i]) * f;
        (x, y) = (x * Wide, y * Wide - 0.02f - 0.10f * Brake);
        return (x * _cos - y * _sin + _shakeX, x * _sin + y * _cos + _shakeY, z - 1.9f);
    }

    /// <summary>Dasselbe als Ort im Bild, in halben Bildhöhen.</summary>
    public (double X, double Y, double Size) Seen(double x, double y, double z)
    {
        var p = Place((float)x, (float)y, (float)z);
        var k = 3.2 / Math.Max(0.2, p.Z + 3.2);
        return (p.X * k, p.Y * k, k);
    }

    /// <summary>Farbton zu einer Stelle des Rennens.</summary>
    public static (float R, float G, float B) Tone(float zone)
    {
        zone = Math.Clamp(zone, 0, 1);
        static float Mix(float a, float b, float f) => a + (b - a) * f;
        return zone < 0.55f
            ? (Mix(0.22f, 0.72f, zone / 0.55f), Mix(0.70f, 0.32f, zone / 0.55f), 1)
            : (Mix(0.72f, 1, (zone - 0.55f) / 0.45f), Mix(0.32f, 0.66f, (zone - 0.55f) / 0.45f), Mix(1, 0.30f, (zone - 0.55f) / 0.45f));
    }
}
