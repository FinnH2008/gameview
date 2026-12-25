using System.Diagnostics;
using System.Numerics;
using Avalonia;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using SkiaSharp;

namespace Gameview;

public enum Shape { Frozen, Void, Galaxy, Figure, Orb, Ribbons, Waves, Halves, Shelf, Bow, Barrel, Road, Sky, Warp, Twins }

/// <summary>
/// Die Lichtpunkte der Einführung. Jede Form ist eine Rechenvorschrift "Punkt i zur Zeit t",
/// beim Wechsel wandert jeder Punkt von der alten zur neuen. Gezeichnet wird direkt mit Skia.
/// </summary>
public sealed class IntroWorld : IDisposable
{
    private const int Max = 15000, Min = 4000;
    private const float Camera = 3.2f;

    private struct P { public float X, Y, Z, R, G, B, Size; }

    private readonly Lock _gate = new();
    private readonly Func<double> _clock;
    private readonly float[] _a = new float[Max], _b = new float[Max], _c = new float[Max], _d = new float[Max];
    private readonly P[] _frozen = new P[Max], _now = new P[Max];
    private P[] _figure = new P[Max], _oldFigure = new P[Max];
    private Shape _from = Shape.Void, _to = Shape.Void;
    private float _morphStart = -100, _morphTime = 1, _swirl;
    private float _last, _spin, _warpAt = -1, _flashAt = -100, _shockAt = -100;
    private float _tiltX, _tiltY, _charge, _nebulaPower;
    private int _count = Max;
    private double _slow;
    private long _stamp = Stopwatch.GetTimestamp();
    private readonly List<(float X, float Y, float At)> _pulses = [];
    private readonly List<(SKImage Image, float At)> _covers = [];
    private float _coversOut = -1;
    private (SKColor A, SKColor B) _tint = (new(0x2A, 0x1C, 0x50), new(0x06, 0x10, 0x28));
    private readonly float[] _nebA = new float[3], _nebB = new float[3];

    // Zeichenflächen, nur beim Zeichnen benutzt
    private SKImage? _sprite;
    private SKImage? _nebula;
    private const int CloudW = 224, CloudH = 126, SoftH = 540, SoftMax = 810;
    private readonly byte[] _cloudPixels = new byte[CloudW * CloudH * 4];
    private readonly float[] _noise = new float[65536];
    private byte[]? _soft;
    private int _frame;
    private bool _gpu;
    private const int Every = 5;
    private SKRotationScaleMatrix[] _fine = [], _bloom = [];
    private SKRect[] _sharp = [], _bloomRects = [];
    private SKColor[] _bloomColors = [];
    private int _soften = SoftH;
    private float _smooth;
    /// <summary>Lichtpunkte, die sich im Fahrtwind zu Strichen ziehen: Länge als Stufe, Mitte, Richtung mal Größe.</summary>
    private (byte Kind, float X, float Y, float Cos, float Sin)[] _trails = [];
    private SKRect[] _rects = [];
    private SKRotationScaleMatrix[] _places = [];
    private SKColor[] _colors = [];
    private bool _disposed;

    /// <summary>Ob in der leeren Welt der Funke in der Mitte glimmt.</summary>
    public bool Spark { get; set; } = true;
    /// <summary>Höhe des Funkens in der leeren Welt.</summary>
    public double Middle { get; set; }
    private float _middle;
    /// <summary>Wie stark der Funke aufgeladen ist, 0 bis 1.</summary>
    public double Charge { get; set; }
    /// <summary>Stick des Controllers, kippt die Figur.</summary>
    public (double X, double Y) Stick { get; set; }
    internal int Particles => _count;
    /// <summary>Lage des Controllers im Raum, die Figur macht sie nach. Achsen wie bei SDL.</summary>
    public Quaternion Pose { get; set; } = Quaternion.Identity;
    /// <summary>Beide Trigger, 0 bis 1. Jede Welt reagiert anders darauf.</summary>
    public (double L, double R) Grip { get; set; }
    /// <summary>Lichtzeiger. Eine Einheit ist die halbe Bildhöhe, null ohne Zeiger.</summary>
    public (double X, double Y)? Aim { get; set; }
    /// <summary>Tempo der Fahrt und des Laufs.</summary>
    public double Speed { get; set; }
    /// <summary>Wie weit das Fenster zur echten Oberfläche offen ist, 0 bis 1.</summary>
    public double Portal { get; set; }
    /// <summary>Größe und Mitte des Fensters im Verhältnis zur Bildhöhe.</summary>
    public const double PortalScale = 0.60, PortalShift = -0.125;
    private Quaternion _pose = Quaternion.Identity;
    private float _l, _r, _aimX, _aimY, _aimOn, _wind, _run, _manual, _aspect = 1.78f, _burst, _slide;
    private float _burstAt = -100, _shotAt = -100, _burstX, _burstY;
    private (float X, float Y, float Power)[] _targets = [];
    private readonly List<(float X, float Y, float At)> _tracers = [];

    private (float X1, float Y1, float X2, float Y2, float Power, float Hue)[] _lines = [];
    private (float X, float Y, float Radius, float Power, float Hue, float Turn)[] _rings = [];

    /// <summary>Die beiden Galaxien der Stickprobe: Drehung und Neigung je Seite.</summary>
    public (double Turn, double X, double Y) LeftTwin { get; set; }
    public (double Turn, double X, double Y) RightTwin { get; set; }
    /// <summary>Wie hell sie brennen, 0 bis 1, und wie weit sie schon verschmolzen sind.</summary>
    public double TwinPower { get; set; }
    public double TwinMerge { get; set; }
    /// <summary>Striche als Kaleidoskop: Zahl der Spiegelungen, Drehung und Größe. 1 heißt einfach nur die Striche.</summary>
    public (int Count, double Turn, double Scale) Fold { get; set; } = (1, 0, 1);
    /// <summary>Mitte des Kaleidoskops.</summary>
    public const float FoldY = -0.24f;

    /// <summary>Der Begleiter. Zu sehen, sobald <see cref="Funke.Shown"/> gesetzt ist.</summary>
    public Funke Funke { get; } = new();
    /// <summary>Neigung und Höhe beim Flug über den Wolken.</summary>
    public (double X, double Y, double Height) Flight { get; set; }
    /// <summary>Üblicher Abstand zweier Bilder in Sekunden.</summary>
    public double Pace { get; set; } = 1 / 60.0;
    /// <summary>Alle Welten beim Start übersetzen lassen, damit es später nicht hakt.</summary>
    public bool Preload { get; set; }

    /// <summary>Andere Welt hinter Schrift und Galaxie als der Sternennebel.</summary>
    public string? Ground { get; set; }
    /// <summary>Helligkeit der Welt hinter den Lichtpunkten, 1 ist voll. Gedämpft bleibt Schrift davor gut lesbar.</summary>
    public double Shade { get; set; } = 1;

    private float Now => (float)_clock();

    /// <param name="clock">Sekunden seit dem Start. Alles folgt dieser Uhr.</param>
    public IntroWorld(Func<double> clock)
    {
        _clock = clock;
        var random = new Random(7);
        for (var i = 0; i < Max; i++)
            (_a[i], _b[i], _c[i], _d[i]) = (random.NextSingle(), random.NextSingle(), random.NextSingle(), random.NextSingle());
        for (var i = 0; i < _noise.Length; i++) _noise[i] = random.NextSingle();
    }

    // ---------- Regie ----------

    /// <param name="slide">Seite, auf der die alte Welt hinausfegt.</param>
    public void Morph(Shape to, double seconds = 1.8, double swirl = 0.5, double slide = 0)
    {
        lock (_gate) { Start(to, seconds, swirl); _slide = (float)slide; }
    }

    /// <summary>Entladung am Zeiger: jede Welt zerspringt auf ihre Art und fügt sich wieder zusammen.</summary>
    public void Burst(double x, double y) { lock (_gate) { (_burstAt, _burstX, _burstY) = (Now, (float)x, (float)y); Ring(x, y); } }
    /// <summary>Druckwelle an einer Stelle im Bild.</summary>
    public void Ripple(double x, double y) { lock (_gate) Ring(x, y); }
    private void Ring(double x, double y) { _pulses.RemoveAll(p => Now - p.At > 2.2f); if (_pulses.Count >= 5) _pulses.RemoveAt(0); _pulses.Add(((float)x, (float)y, Now)); }
    /// <summary>Pfeil loslassen.</summary>
    public void Loose() { lock (_gate) _shotAt = Now; }
    public void Tracer(double x, double y) { lock (_gate) { _tracers.RemoveAll(s => Now - s.At > 0.4f); _tracers.Add(((float)x, (float)y, Now)); } }
    /// <summary>Lichter zum Fangen oder Treffen.</summary>
    public void Targets(IEnumerable<(double X, double Y, double Power)> targets) { var list = targets.Select(p => ((float)p.X, (float)p.Y, (float)p.Power)).ToArray(); lock (_gate) _targets = list; }

    /// <summary>Leuchtende Striche, Koordinaten wie beim Zeiger.</summary>
    public void Lines(IEnumerable<(float X1, float Y1, float X2, float Y2, float Power, float Hue)> lines) { var list = lines.ToArray(); lock (_gate) _lines = list; }

    /// <summary>Ringe zum Hindurchfliegen, Koordinaten wie beim Zeiger.</summary>
    public void Rings(IEnumerable<(float X, float Y, float Radius, float Power, float Hue, float Turn)> rings) { var list = rings.ToArray(); lock (_gate) _rings = list; }

    private void Start(Shape to, double seconds, double swirl)
    {
        _now.CopyTo(_frozen, 0);
        (_from, _to, _morphStart, _morphTime, _swirl) = (Shape.Frozen, to, Now, (float)seconds, (float)swirl);
        _slide = 0;
    }

    /// <summary>Lichtpunkte bilden ein Bild nach: Controller oder Schrift.</summary>
    public void Form(IntroFigure figure, double seconds = 1.8, double swirl = 0.5)
    {
        var points = Sample(figure);
        lock (_gate)
        {
            (_oldFigure, _figure) = (_figure, points);
            Start(Shape.Figure, seconds, swirl);
        }
    }

    public void Tint(Color a, Color b) { lock (_gate) _tint = (new(a.R, a.G, a.B), new(b.R, b.G, b.B)); }
    public void Bang() { lock (_gate) { _flashAt = _shockAt = Now; Start(Shape.Galaxy, 2.4, 1.4); } }
    /// <summary>Welle auf der Figur, an einer Stelle der Vorlage.</summary>
    public void Pulse(double x, double y) => Ripple(x * 0.9, y * 0.9 - 0.24);
    /// <summary>Den Kreis der Spiele anschubsen.</summary>
    public void Whirl(double way) => _whirl = Math.Clamp(_whirl + (float)way * 2.6f, -6, 6);
    public void Warp() { lock (_gate) { Start(Shape.Warp, 1.1, 0.2); _warpAt = Now; if (_coversOut < 0) _coversOut = Now; } }
    public void Flash() { lock (_gate) _flashAt = Now; }

    public int AddCover(SKImage image) { lock (_gate) { _covers.Add((image, Now)); return _covers.Count; } }
    public void DropCovers() { lock (_gate) if (_coversOut < 0) _coversOut = Now; }
    public void ClearCovers()
    {
        lock (_gate) { foreach (var c in _covers) c.Image.Dispose(); _covers.Clear(); _coversOut = -1; }
    }

    // ---------- Formen ----------

    private P[] Sample(IntroFigure figure)
    {
        var random = new Random(3);
        var points = new P[Max];
        for (var i = 0; i < Max; i++)
        {
            // Drei von zehn schweben als Sterne weiter. Gleichmäßig verteilt, damit auch wenige Punkte gut aussehen
            if (i % 10 < 3 || figure.Points.Count == 0) { points[i] = new P { Size = -1 }; continue; }
            var edge = figure.Edges.Count > 0 && random.NextSingle() < 0.55f;
            var list = edge ? figure.Edges : figure.Points;
            var (x, y, color) = list[random.Next(list.Count)];
            var glow = edge ? 0.8f : 0.3f;
            points[i] = new P
            {
                X = x + (random.NextSingle() - 0.5f) * 0.006f, Y = y + (random.NextSingle() - 0.5f) * 0.006f, Z = (random.NextSingle() - 0.5f) * (edge ? 0.10f : 0.16f),
                R = color.Red / 255f * glow, G = color.Green / 255f * glow, B = color.Blue / 255f * glow, Size = edge ? 0.0085f : 0.0075f
            };
        }
        return points;
    }

    private static void Turn(ref P p, float yaw, float pitch)
    {
        var (s, c) = MathF.SinCos(yaw);
        (p.X, p.Z) = (p.X * c + p.Z * s, p.Z * c - p.X * s);
        (s, c) = MathF.SinCos(pitch);
        (p.Y, p.Z) = (p.Y * c - p.Z * s, p.Z * c + p.Y * s);
    }

    private static void Paint(ref P p, float r, float g, float b, float power) => (p.R, p.G, p.B) = (r * power, g * power, b * power);

    /// <summary>Ferne Sterne, die jede Figur umgeben.</summary>
    private P Star(int i, float t)
    {
        var angle = _a[i] * MathF.Tau + t * 0.02f;
        var r = 1.4f + _b[i] * 3.2f;
        var p = new P { X = MathF.Cos(angle) * r, Y = (_c[i] - 0.5f) * 4.4f, Z = MathF.Sin(angle) * r + 1.2f, Size = 0.006f + _d[i] * 0.008f };
        var twinkle = 0.25f + 0.35f * MathF.Pow(0.5f + 0.5f * MathF.Sin(t * (0.6f + _d[i] * 2) + _a[i] * 40), 3);
        Paint(ref p, 0.7f + 0.3f * _c[i], 0.8f, 1, twinkle);
        return p;
    }

    /// <summary>In den räumlichen Welten sind die Punkte nur noch das, was in der Luft liegt: Glut, Gischt, Konfetti, Staub.</summary>
    private P Dust(Shape shape, int i, float t)
    {
        float a = _a[i], b = _b[i], c = _c[i], d = _d[i];
        var (share, x, y, z, size) = shape switch
        {
            Shape.Orb => (0.10f, 0.02f, -0.16f, 0f, 0.008f), Shape.Ribbons => (0.09f, 0.07f, 0.02f, 0f, 0.006f), Shape.Waves => (0.05f, 0.05f, -0.03f, 0f, 0.007f), Shape.Halves => (0.03f, 0.03f, 0.22f, 0f, 0.016f),
            Shape.Shelf => (0.07f, 0.03f, -0.02f, -0.12f, 0.006f), _ => (0.06f, 0f, 0f, 0f, 0.006f)
        };
        if (i >= _count * share) return default;
        var p = new P { Size = size * (0.5f + d) };
        // Wer am Rand hinausweht, kommt auf der anderen Seite wieder herein
        static float Wrap(float v) => v - MathF.Floor(v);
        var run = shape is Shape.Sky ? _run * 0.12f : 0;
        (p.X, p.Y) = ((Wrap(a + x * t * (0.5f + c)) - 0.5f) * 6.4f, (Wrap(b + y * t * (0.5f + d)) - 0.5f) * 3.8f);
        p.Z = Wrap(c + z * t * 0.12f - run) * 7.2f - 2.4f;
        p.X += 0.10f * MathF.Sin(t * 0.7f + d * 40); p.Y += 0.08f * MathF.Sin(t * 0.9f + a * 40);
        if (_burst > 0.01f)
        {
            float bx = p.X - _burstX, by = p.Y - _burstY, far = MathF.Sqrt(bx * bx + by * by) + 0.2f;
            p.X += bx / far * _burst * 1.3f; p.Y += by / far * _burst * 1.3f;
        }
        var light = (0.35f + 0.65f * MathF.Pow(0.5f + 0.5f * MathF.Sin(t * (1 + 3 * d) + a * 60), 2)) * Math.Clamp((4.8f - p.Z) * 0.4f, 0, 1) * (1 + 2 * _burst);
        switch (shape)
        {
            case Shape.Orb: Paint(ref p, 0.45f, 1, 0.45f, light); break;
            case Shape.Ribbons: Paint(ref p, 0.8f, 0.88f, 1, light); break;
            case Shape.Waves: Paint(ref p, 0.45f, 0.85f, 1, light * (p.Y < 0.35f ? 1 : 0.2f)); break;
            case Shape.Halves: { var tone = i % 4; Paint(ref p, tone is 0 or 1 ? 1 : 0.1f, tone == 1 ? 0.75f : tone == 0 ? 0.25f : 0.8f, tone is 2 or 3 ? 1 : 0.2f, 0.55f * (0.4f + 0.6f * light)); break; }
            case Shape.Shelf: Paint(ref p, 1, 0.72f, 0.36f, light * 0.8f); break;
            default: Paint(ref p, 1, 0.85f, 0.7f, light * 0.6f); break;
        }
        return p;
    }

    /// <summary>Welche räumliche Welt zu einer Form gehört.</summary>
    private string? Place(Shape shape) => shape switch
    {
        Shape.Galaxy or Shape.Figure when Ground is not null => Ground,
        Shape.Void or Shape.Twins => "void", Shape.Galaxy or Shape.Figure => "nebula", Shape.Orb => "orb", Shape.Ribbons => "silk", Shape.Waves => "sea", Shape.Halves => "blocks", Shape.Shelf => "hall",
        Shape.Bow => "nebula", Shape.Barrel or Shape.Road => "road", Shape.Sky => "clouds", Shape.Warp => "warp", _ => null
    };

    /// <summary>Stand des Rennens, solange die Straße zu sehen ist.</summary>
    internal Track? Track { get; set; }

    /// <summary>Straße, Tore, Turboringe und Wände des Lichtrennens. Alles ist aus Lichtpunkten, die am Wagen vorbeischießen.</summary>
    private P Drive(int i, float t)
    {
        float a = _a[i], b = _b[i], c = _c[i], d = _d[i];
        var p = new P { Size = 0.008f + 0.004f * d };
        if (Track is not { } k) return Star(i, t);
        if (i % 11 == 0)
        {
            // Sterne über der Straße, in Kurven wandern sie mit
            var star = Star(i, t);
            star.X = (star.X - k.Heading * 3.6f + 40 * 9.2f) % 9.2f - 4.6f;
            if (star.Y > 0) star.Y = -star.Y;
            star.Z = 4;
            return star;
        }
        const float Length = Track.Far - Track.Near;
        // Feste Plätze entlang der Strecke: sie kommen näher und tauchen hinten wieder auf
        float Ahead(float place, float length) { var z = (place - k.Way) % length; return (z < 0 ? z + length : z) + Track.Near; }
        float x, y = Track.Ground, z, power;
        var zone = k.Zone;
        if (k.Wall < Track.Far + 2 && (c > 0.90f || i % 5 == 1))
        {
            // Die Wand: ein Gitter aus Licht quer über die Straße
            if (k.Wall < Track.Near) return default;
            z = k.Wall;
            var across = i % 2 == 0;
            x = ((across ? a : MathF.Round(a * 16) / 16) - 0.5f) * 5.2f;
            y = Track.Ground - (across ? MathF.Round(b * 8) / 8 : b) * 2.1f;
            var wave = 0.5f + 0.5f * MathF.Sin(t * 5 - x * 3 + y * 4);
            var close = Math.Clamp(1.25f - z / Track.Far, 0, 1);
            if (k.Final) Paint(ref p, 1, 0.16f + 0.15f * wave, 0.10f, (0.35f + 0.75f * wave) * close); else Paint(ref p, 1, 0.86f, 0.55f + 0.4f * wave, (0.35f + 0.65f * wave) * close);
            p.Size = 0.013f;
            (p.X, p.Y, p.Z) = k.Place(x, y, z);
            return p;
        }
        if (c < 0.30f)
        {
            // Landschaft: Wellen aus Licht links und rechts
            var side = i % 2 == 0 ? 1 : -1;
            float far;
            if (i % 3 != 0) { far = MathF.Floor(a * 11) * 0.52f; z = Ahead(b * Length, Length); }
            else { far = a * 5.6f; z = Ahead(MathF.Floor(b * 24), 24); }
            var s = k.Way + z;
            var hill = Ease(far / 3.4f) * (0.55f + 0.45f * MathF.Sin(s * 0.42f + far * 0.9f) * MathF.Cos(s * 0.17f + side * 2)) * 1.25f;
            (x, y, power) = (side * (Half + 0.42f + far), y - hill, 0.42f + 0.85f * hill * hill);
        }
        else if (c < 0.50f)
        {
            // Rand und gestrichelte Mitte
            var lane = i % 3 - 1;
            x = lane * Half + (a - 0.5f) * 0.035f;
            z = lane == 0 ? Ahead(MathF.Floor(b * 12) * 2 + d * 0.8f, 24) : Ahead(b * Length, Length);
            power = lane == 0 ? 0.75f * Math.Clamp(z * 0.8f, 0.12f, 1) : 1; // unten steht die Schrift
            // Wer den Rand streift, bringt ihn zum Glühen
            if (lane != 0 && k.X * lane > Half - 0.16f && z < 5) { zone = 0.85f; power = 1.8f; p.Size = 0.014f; }
        }
        else if (c < 0.80f || k.Rings.Length == 0)
        {
            // Tore, alle sechs in einer anderen Form
            const int Count = 9;
            z = Ahead(i % Count * (float)Race.GateGap, Count * (float)Race.GateGap);
            var gate = (int)MathF.Round((k.Way + z) / (float)Race.GateGap);
            var corners = (gate / 6 % 4) switch { 0 => 4, 1 => 6, 2 => 40, _ => 3 };
            var round = a * corners;
            var (s0, c0) = MathF.SinCos((MathF.Floor(round) + 0.5f) * MathF.Tau / corners);
            var (s1, c1) = MathF.SinCos((MathF.Floor(round) + 1.5f) * MathF.Tau / corners);
            var f = round % 1;
            var size = corners == 3 ? 2.5f : corners == 4 ? 2.35f : 1.85f;
            (x, y) = ((s0 + (s1 - s0) * f) * size * 1.12f, -0.22f + (c0 + (c1 - c0) * f) * size * (corners == 4 ? 0.62f : corners == 3 ? 0.72f : 0.78f));
            (x, y) = (x + (b - 0.5f) * 0.03f, y + (d - 0.5f) * 0.03f);
            zone += 0.16f * MathF.Sin(gate * 1.3f);
            power = 1.05f + 0.5f * k.Boost;
            p.Size = 0.011f;
        }
        else
        {
            // Turboringe mit Pfeilen auf der Straße davor
            var which = i % 3;
            if (which >= k.Rings.Length) return default;
            var (rz, rx, gone) = k.Rings[which];
            var beat = 0.75f + 0.25f * MathF.Sin(t * 9 - rz);
            if (d < 0.68f)
            {
                var (sin, cos) = MathF.SinCos(a * MathF.Tau + t * 1.5f);
                var size = 0.36f + 0.03f * (b < 0.5f ? 0 : 1) + gone * 0.5f;
                (x, y, z) = (rx + sin * size, Track.Ground - 0.40f + cos * size, rz);
                power = 1.5f * beat * (1 - 0.6f * gone);
            }
            else
            {
                var arrow = MathF.Floor(b * 3);
                z = rz - 1.1f - arrow * 0.7f + 0.34f * (1 - 2 * Math.Abs(a - 0.5f));
                x = rx + (a - 0.5f) * 0.62f;
                power = gone > 0 ? 0 : 0.5f + 0.9f * Math.Max(0, MathF.Sin(t * 10 + arrow * 1.4f));
            }
            var fade = Math.Clamp(1.2f - z * 0.045f, 0, 1);
            Paint(ref p, 1, 0.78f, 0.28f, power * fade);
            p.Size = 0.013f;
            (p.X, p.Y, p.Z) = k.Place(x, y, z);
            return p;
        }
        if (k.Warp > 0.01f) zone += k.Warp * 0.6f * MathF.Sin(z * 1.7f + t * 9 + i % 3 * 2);
        var (r, g, bl) = Track.Tone(zone);
        // In der Ferne leiser, ganz hinten blendet es ein statt aufzutauchen
        power *= Math.Clamp(1.10f - z * 0.044f, 0.04f, 1) * Math.Clamp((Track.Far - z) * 0.6f, 0, 1);
        Paint(ref p, r, g, bl, power);
        (p.X, p.Y, p.Z) = k.Place(x, y, z);
        return p;
    }

    private const float Half = (float)Race.Half;

    private P At(Shape shape, int i, float t)
    {
        if (_film && shape is (>= Shape.Orb and <= Shape.Shelf) or Shape.Sky) return Dust(shape, i, t);
        float a = _a[i], b = _b[i], c = _c[i], d = _d[i];
        var p = new P { Size = 0.007f + d * d * 0.012f };
        switch (shape)
        {
            case Shape.Frozen: return _frozen[i];
            case Shape.Void:
            {
                // Beim Aufladen stürzt der Staub auf einer Spirale in den Funken
                var pull = _charge * _charge * (0.75f + 0.25f * c);
                var r = (0.35f + 2.6f * MathF.Sqrt(b)) * (1 - 0.93f * pull) + 0.02f;
                var angle = a * MathF.Tau + _spin * (0.5f + 1.2f / (0.4f + r)) + pull * 5;
                (p.X, p.Z) = (MathF.Cos(angle) * r, MathF.Sin(angle) * r);
                p.Y = (c - 0.5f) * 1.9f * (1 - 0.9f * pull) * (0.3f + b);
                Turn(ref p, 0, 0.45f);
                p.Y += _middle;
                var hot = Math.Clamp(_charge * 1.4f - b * 0.5f, 0, 1);
                Paint(ref p, 0.55f + 0.45f * hot, 0.5f + 0.25f * hot, 0.95f - 0.45f * hot, 0.16f + 0.75f * _charge);
                return p;
            }
            case Shape.Galaxy:
            {
                var r = 0.08f + 2.5f * MathF.Pow(b, 0.8f);
                var arm = MathF.Floor(a * 4) * MathF.PI / 2;
                var angle = arm + r * 2.1f + (a * 4 % 1 - 0.5f) * (1.0f - 0.25f * r) + t * 0.32f / (0.35f + r);
                (p.X, p.Z) = (MathF.Cos(angle) * r, MathF.Sin(angle) * r);
                p.Y = (c - 0.5f) * 0.42f * MathF.Exp(-r * 1.1f) + (d - 0.5f) * 0.06f;
                Turn(ref p, 0, 0.52f + 0.05f * MathF.Sin(t * 0.2f));
                p.Y += 0.12f;
                var core = MathF.Exp(-r * 1.6f);
                Paint(ref p, 0.45f + 0.55f * core + 0.4f * (c > 0.8f ? 1 : 0), 0.45f + 0.4f * core, 1 - 0.35f * core, 0.45f + 0.5f * core);
                return p;
            }
            case Shape.Twins:
            {
                var side = i % 2;
                var twin = side == 0 ? LeftTwin : RightTwin;
                var merge = (float)TwinMerge;
                var r = 0.02f + 0.50f * MathF.Pow(b, 0.75f) * (1 + 0.75f * merge);
                var arm = MathF.Floor(a * 2) * MathF.PI;
                var angle = arm - r * 7.5f + (a * 2 % 1 - 0.5f) * (0.5f + 1.1f * c * c) + (float)twin.Turn * (0.45f + 0.35f / (0.35f + r));
                (p.X, p.Y) = (MathF.Cos(angle) * r, MathF.Sin(angle) * r);
                p.Z = (d - 0.5f) * 0.14f * MathF.Exp(-r * 4);
                // Die Scheibe kippt dorthin, wohin der Stick zeigt
                Turn(ref p, (float)twin.X * 0.75f + (side == 0 ? 0.25f : -0.25f), -(float)twin.Y * 0.75f + 0.35f);
                // Beim Verschmelzen kreisen beide umeinander und fallen in die Mitte
                var (os, oc) = MathF.SinCos(side * MathF.PI + MathF.PI + merge * merge * 5.5f);
                var away = 0.72f * (1 - merge * merge);
                p.X += oc * away;
                p.Y += os * away * 0.6f + _middle;
                var core = MathF.Exp(-r * 9);
                var power = (0.32f + 0.68f * (float)TwinPower) * (0.55f + 0.9f * core);
                if (side == 0) Paint(ref p, 0.20f + 0.8f * core, 0.72f + 0.2f * core, 1, power); else Paint(ref p, 1, 0.26f + 0.6f * core, 0.78f + 0.1f * core, power);
                if (c > 0.93f) { p.Size *= 1.7f; p.R += 0.3f; p.G += 0.3f; p.B += 0.3f; }
                return p;
            }
            case Shape.Figure:
            {
                var f = _figure[i];
                if (f.Size < 0) return Star(i, t);
                f.Z += 0.012f * MathF.Sin(t * 1.7f + a * 30);
                (f.X, f.Y) = (f.X * 0.9f, f.Y * 0.9f);
                if (!_pose.IsIdentity)
                {
                    var v = Vector3.Transform(new Vector3(f.X, f.Y, f.Z), _pose);
                    (f.X, f.Y, f.Z) = (v.X, v.Y, v.Z);
                }
                Turn(ref f, _tiltX * 0.6f + 0.16f * MathF.Sin(t * 0.5f), -_tiltY * 0.5f + 0.07f * MathF.Sin(t * 0.37f));
                f.Y -= 0.24f;
                return f;
            }
            case Shape.Orb:
            {
                // Energiekugel aus Breitengraden, dazu aufsteigende Funken
                if (i % 5 == 0)
                {
                    var rise = (b + t * (0.08f + 0.1f * c)) % 1;
                    p = new P { X = (a - 0.5f) * 5, Y = 1.5f - rise * 3, Z = (c - 0.3f) * 3, Size = 0.012f };
                    Paint(ref p, 0.3f, 1, 0.35f, 0.7f * MathF.Sin(rise * MathF.PI));
                    return p;
                }
                var ring = MathF.Floor(b * 26) / 25f * MathF.PI + _burst * (c - 0.5f) * 0.9f;
                // Aufladen presst die Kugel zusammen, die Entladung sprengt ihre Schalen
                var radius = (0.60f + 0.03f * MathF.Sin(ring * 9 - t * 2.6f)) * (1 - 0.34f * _r + 0.05f * _r * MathF.Sin(t * 47 + ring * 8)) * (1 + 1.7f * _burst * (0.4f + d));
                var phi = a * MathF.Tau + t * (0.35f + 0.25f * MathF.Sin(ring * 3)) + _wind * (0.5f + 0.5f * MathF.Sin(ring * 5));
                p.X = radius * MathF.Sin(ring) * MathF.Cos(phi);
                p.Z = radius * MathF.Sin(ring) * MathF.Sin(phi);
                p.Y = radius * MathF.Cos(ring);
                Turn(ref p, 0, 0.35f);
                p.Y -= 0.24f;
                var wave = MathF.Pow(0.5f + 0.5f * MathF.Sin(ring * 6 - t * 3), 4);
                Paint(ref p, 0.12f + 0.6f * wave + 0.6f * _r, 0.75f + 0.25f * wave, 0.2f + 0.4f * wave + 0.3f * _r, 0.4f + 0.6f * wave + 0.3f * _r);
                return p;
            }
            case Shape.Ribbons:
            {
                // Seidenbänder, die sich umeinander drehen
                var band = i % 5;
                var x = (a - 0.5f) * 5.2f;
                var twist = x * 1.3f + t * 0.55f + band * 1.256f + _wind * 0.35f;
                var width = (b - 0.5f) * 0.62f;
                p.X = x;
                p.Y = 0.38f * MathF.Sin(x * 0.9f + t * 0.4f + band * 0.5f) + 0.3f * MathF.Sin(twist) + width * MathF.Cos(twist * 1.4f) - 0.12f;
                p.Z = 0.55f * MathF.Cos(twist) + width * MathF.Sin(twist * 1.4f);
                // Der Zeiger zieht die Seide zu sich, der Trigger dreht sie zu einem Strang
                var pull = _aimOn * MathF.Exp(-(x - _aimX) * (x - _aimX) * 2.2f);
                p.Y += (_aimY - p.Y) * 0.62f * pull;
                p.Y += (-0.2f - p.Y) * 0.7f * _r + _burst * (d - 0.5f) * 2.4f;
                p.Z *= 1 - 0.6f * _r;
                var shine = MathF.Pow(0.5f + 0.5f * MathF.Sin(twist * 1.4f + 1), 3);
                Paint(ref p, 0.3f + 0.7f * shine, 0.45f + 0.55f * shine, 1, 0.22f + 0.7f * shine);
                p.Size *= 0.85f;
                return p;
            }
            case Shape.Waves:
            {
                // Gitter aus Licht wie ein nächtliches Meer
                var x = (MathF.Floor(a * 150) / 149f - 0.5f) * 7;
                var z = MathF.Floor(b * 70) / 69f * 5 - 1.4f;
                p.X = x;
                p.Z = z;
                var h = 0.17f * MathF.Sin(x * 1.5f + t * 0.9f) + 0.14f * MathF.Sin(z * 2.2f - t * 1.2f + x * 0.6f) + 0.07f * MathF.Sin(x * 3.7f - t * 1.7f);
                float ax = x - _aimX * 1.5f, az = z - (0.9f - _aimY * 1.5f);
                h = h * (1 + 0.9f * _r) + _aimOn * (0.30f + 0.35f * _r) * MathF.Exp(-(ax * ax + az * az) * 1.9f);
                if (_burst > 0.01f)
                {
                    float bx = x - _burstX * 1.5f, bz = z - (0.9f - _burstY * 1.5f), age = t - _burstAt;
                    var front = (MathF.Sqrt(bx * bx + bz * bz) - age * 2.6f) * 2.4f;
                    h += 0.75f * _burst * MathF.Exp(-front * front);
                }
                p.Y = 0.5f - h;
                var crest = Math.Clamp(0.5f + h * 2, 0, 1);
                Paint(ref p, 0.1f + 0.7f * crest * crest, 0.4f + 0.5f * crest, 1, (0.18f + 0.75f * crest * crest) * Math.Clamp(1.5f - z * 0.3f, 0.2f, 1));
                p.Size = 0.010f;
                return p;
            }
            case Shape.Halves:
            {
                // Zwei Hälften, die immer wieder zusammenschnappen
                if (i % 6 == 0) return Star(i, t);
                var left = i % 2 == 0;
                var beat = t % 3.2f;
                var gap = beat < 0.35f ? 0.55f * (1 - MathF.Pow(beat / 0.35f, 3)) : beat > 2.5f ? 0.55f * MathF.Pow((beat - 2.5f) / 0.7f, 2) : 0;
                var bounce = beat is > 0.35f and < 0.9f ? 0.05f * MathF.Sin((beat - 0.35f) * 24) * MathF.Exp(-(beat - 0.35f) * 7) : 0;
                float x, y, power = 0.5f;
                if (c < 0.6f)
                {
                    // Umriss: außen rund, innen gerade
                    var s = a * 3.4f;
                    if (s < 1.3f) (x, y) = (0.02f, s - 0.65f);
                    else if (s < 2.55f) { var w = (s - 1.3f) / 1.25f * MathF.PI; (x, y) = (0.16f + 0.42f * MathF.Pow(MathF.Sin(w), 0.55f), 0.65f * MathF.Cos(w)); }
                    else (x, y) = (0.02f + (s - 2.55f) / 0.85f * 0.16f, d < 0.5f ? 0.65f : -0.65f);
                    power = 1;
                }
                else if (c < 0.7f)
                {
                    var w = a * MathF.Tau;
                    (x, y) = (0.3f + 0.12f * MathF.Cos(w), (left ? -0.28f : 0.2f) + 0.12f * MathF.Sin(w));
                    power = 1.1f;
                }
                else (x, y) = (0.05f + 0.45f * a, (b - 0.5f) * 1.1f);
                // Mit den Triggern schiebt jede Hand ihre Hälfte
                var hand = 0.6f * (1 - (left ? _l : _r));
                gap += (hand - gap) * _manual;
                bounce *= 1 - _manual;
                bounce -= 0.10f * _burst * MathF.Abs(MathF.Sin((t - _burstAt) * 13));
                p.X = (left ? -x - gap + bounce : x + gap - bounce) * 0.85f;
                p.Y = y * 0.85f;
                p.Z = (d - 0.5f) * 0.14f;
                Turn(ref p, 0.3f * MathF.Sin(t * 0.6f), 0.12f);
                p.Y -= 0.26f;
                if (left) Paint(ref p, 0.1f, 0.8f, 1, power * (0.8f + 1.5f * _burst)); else Paint(ref p, 1, 0.18f, 0.22f, power * (0.8f + 1.5f * _burst));
                return p;
            }
            case Shape.Shelf:
            {
                // Schwebende Spielehüllen auf drei Regalen
                if (i % 7 == 0) return Star(i, t);
                var col = (int)(a * 9);
                var row = (int)(b * 3);
                var seed = (col * 5 + row * 3) % 7;
                float w = 0.17f, h = 0.25f, x, y;
                var glow = 0.35f;
                if (c < 0.65f)
                {
                    var s = c / 0.65f * 4;
                    var f = s % 1 * 2 - 1;
                    (x, y) = (int)s switch { 0 => (f * w, -h), 1 => (w, f * h), 2 => (f * w, h), _ => (-w, f * h) };
                    glow = 1;
                }
                else (x, y) = ((d * 2 - 1) * w, (c - 0.825f) / 0.175f * h);
                var drift = (col * 0.46f + t * (row == 1 ? -0.1f : 0.1f) + 40 + (row == 1 ? 40 - _wind % 4.14f : _wind % 4.14f) * 0.5f) % 4.14f - 2.07f;
                // Hüllen unter dem Zeiger kommen nach vorn, die Entladung wirbelt alle durcheinander
                float cy = (row - 1) * 0.56f - 0.42f, hx = drift - _aimX, hy = cy - _aimY;
                var lift = _aimOn * MathF.Exp(-(hx * hx + hy * hy) * 7);
                var (sin, cos) = MathF.SinCos(_burst * (4 + seed) + 0.25f * _r * MathF.Sin(t * 3 + seed));
                (x, y) = ((x * cos - y * sin) * (1 + 0.3f * lift), (x * sin + y * cos) * (1 + 0.3f * lift));
                glow *= 1 + 1.2f * lift;
                p.X = drift + x + _burst * 0.9f * MathF.Sin(seed * 2.4f + col);
                p.Y = cy + y * 0.9f + 0.02f * MathF.Sin(t + seed) + _burst * 0.7f * MathF.Cos(seed * 1.7f + col);
                p.Z = 0.45f * MathF.Abs(drift) * 0.5f + 0.1f * MathF.Sin(t * 0.8f + seed * 2) - 0.55f * lift - _burst * 0.8f * (seed % 3 - 1);
                Turn(ref p, 0.12f * MathF.Sin(t * 0.3f), 0.05f);
                if (seed % 3 == 0) Paint(ref p, 1, 0.7f, 0.3f, glow); else if (seed % 3 == 1) Paint(ref p, 0.25f, 0.85f, 0.65f, glow * 0.8f); else Paint(ref p, 1, 0.42f, 0.3f, glow * 0.8f);
                return p;
            }
            case Shape.Bow:
            {
                // Bogen mit Sehne, Pfeil und Zielscheibe, gespannt mit dem rechten Trigger
                if (i % 5 == 0) return Star(i, t);
                var age = t - _shotAt;
                var pull = _r;
                var twang = age < 1 ? 0.09f * MathF.Sin(age * 55) * MathF.Exp(-age * 6) : 0;
                float tipX = -0.62f - 0.16f * pull, tipY = 0.66f - 0.07f * pull, nock = tipX - 0.02f - 0.62f * pull + twang;
                var shiver = pull * pull * 0.006f * MathF.Sin(t * 60 + a * 9);
                float x, y, heat = pull;
                p.Size = 0.0085f;
                if (c < 0.34f)
                {
                    var s = a * 2 - 1;
                    var belly = 1 - s * s;
                    x = tipX + (0.36f + 0.1f * pull) * MathF.Pow(belly, 0.8f) + 0.035f * (b - 0.5f) * (0.4f + belly);
                    y = tipY * s;
                    Paint(ref p, 0.45f + 0.55f * heat, 0.65f, 1 - 0.5f * heat, 0.8f);
                }
                else if (c < 0.48f)
                {
                    var s = a * 2 - 1;
                    x = nock + (tipX - nock) * MathF.Abs(s);
                    y = tipY * s;
                    Paint(ref p, 0.9f, 0.95f, 1, 0.45f + 0.5f * heat);
                }
                else if (c < 0.72f)
                {
                    // Fliegt nach rechts, danach liegt der nächste Pfeil auf
                    var gone = age is >= 0 and < 0.55f;
                    x = nock + a * 0.98f + (gone ? age * 7.5f : 0);
                    y = a > 0.9f ? (1 - a) * (b - 0.5f) * 1.1f : a < 0.12f ? (b - 0.5f) * 0.09f : (b - 0.5f) * 0.012f;
                    if (gone && x > 1.22f) return Star(i, t);
                    if (gone) x -= b * age * 1.5f; // Lichtschweif
                    Paint(ref p, 1, 0.75f + 0.2f * heat, 0.45f + 0.3f * heat, gone ? 1 : 0.6f + 0.4f * heat);
                }
                else
                {
                    var ring = MathF.Floor(b * 4) + 1;
                    var (sin, cos) = MathF.SinCos(a * MathF.Tau);
                    var hit = age is > 0.2f and < 1.4f ? MathF.Exp(-(age - 0.2f) * 3) : 0;
                    x = 1.28f + cos * ring * 0.035f + hit * 0.06f * MathF.Sin(age * 30);
                    y = sin * ring * 0.095f;
                    if (ring % 2 == 0) Paint(ref p, 1, 0.3f, 0.35f, 0.7f + hit * 2); else Paint(ref p, 0.9f, 0.95f, 1, 0.6f + hit * 2);
                }
                (p.X, p.Y, p.Z) = (x + shiver, y + shiver, (d - 0.5f) * 0.05f);
                Turn(ref p, 0.10f * MathF.Sin(t * 0.4f), 0);
                p.Y -= 0.22f;
                return p;
            }
            case Shape.Barrel:
            {
                // Tunnel aus sechs verdrehten Schienen, der Zeiger ist das Visier
                if (i % 6 == 0) return Star(i, t);
                const float Deep = 14;
                var ring = c < 0.45f;
                // Die Ringe haben feste Plätze und kommen als Ganzes näher
                var z = ((ring ? MathF.Floor(b * 16) / 16 : b) * Deep - _run * 0.6f - t * 0.35f) % Deep;
                if (z < 0) z += Deep;
                var angle = (ring ? a : MathF.Floor(a * 6) / 6 + 0.012f * (d - 0.5f)) * MathF.Tau + z * 0.16f + _wind * 0.35f;
                var r = 1.55f + 0.05f * MathF.Sin(z * 3 + t * 2);
                (p.X, p.Y, p.Z) = (MathF.Cos(angle) * r, MathF.Sin(angle) * r * 0.8f - 0.2f, z - 1.6f);
                p.X += _aimX * -0.03f * z; p.Y += _aimY * -0.03f * z;
                // Jeder Schuss läuft als helle Welle durch den Tunnel
                var shot = _r * MathF.Exp(-MathF.Pow((t * 9 % Deep - z) * 0.9f, 2));
                Paint(ref p, 0.45f + 0.55f * _r, 0.4f + 0.2f * _r, 1 - 0.7f * _r, ((ring ? 0.60f : 0.85f * Math.Clamp(z * 0.5f, 0.3f, 1)) + 1.1f * shot) * Math.Clamp(1.2f - z * 0.075f, 0.08f, 1) * Math.Clamp((Deep - z) * 0.7f, 0, 1));
                p.Size = 0.010f;
                return p;
            }
            case Shape.Road: return Drive(i, t);
            case Shape.Sky:
            {
                // Wolkenmeer aus Licht: weiche Hügel, die unter einem wegziehen
                if (i % 6 == 0) return Star(i, t);
                var z = (b * 10 - _run * 0.35f) % 10;
                if (z < 0) z += 10;
                var x = (a - 0.5f) * 12;
                var world = z + _run * 0.35f;
                var h = 0.22f * MathF.Sin(x * 1.1f + world * 0.7f) + 0.16f * MathF.Sin(x * 2.3f - world * 1.3f) + 0.10f * c;
                float tiltX = (float)Flight.X, lift = (float)Flight.Height;
                (p.X, p.Y, p.Z) = (x - tiltX * 0.9f, 0.62f + lift * 0.5f - h, z - 1.6f);
                var (rs, rc) = MathF.SinCos(-tiltX * 0.35f);
                (p.X, p.Y) = (p.X * rc - p.Y * rs, p.X * rs + p.Y * rc);
                var high = Math.Clamp(0.5f + h * 1.6f, 0, 1);
                Paint(ref p, 0.55f + 0.45f * high, 0.28f + 0.42f * high, 0.42f + 0.1f * high, (0.25f + 0.65f * high) * Math.Clamp(1.2f - z * 0.09f, 0.1f, 1));
                p.Size = 0.012f + 0.02f * d;
                return p;
            }
            default:
            {
                var speed = _warpAt < 0 ? 0 : MathF.Pow(Math.Min(t - _warpAt, 3), 2.2f) * 1.6f;
                var angle = a * MathF.Tau + speed * 0.05f;
                var r = 0.35f + 1.9f * MathF.Sqrt(b);
                (p.X, p.Y) = (MathF.Cos(angle) * r, MathF.Sin(angle) * r);
                p.Z = 9 - (c * 11.6f + speed) % 11.6f;
                Paint(ref p, 0.65f + 0.35f * d, 0.8f, 1, Math.Clamp(1.2f - p.Z * 0.12f, 0, 1));
                return p;
            }
        }
    }

    // ---------- Zeichnen ----------

    public ICustomDrawOperation Frame(Rect bounds) => new Operation(this, bounds);

    private sealed class Operation(IntroWorld world, Rect bounds) : ICustomDrawOperation
    {
        public Rect Bounds => bounds;
        public bool HitTest(Point p) => false;
        public bool Equals(ICustomDrawOperation? other) => false;
        public void Dispose() { }
        public void Render(ImmediateDrawingContext context)
        {
            if (context.TryGetFeature<ISkiaSharpApiLeaseFeature>() is not { } feature) return;
            using var lease = feature.Lease();
            world.Draw(lease.SkCanvas, (float)bounds.Width, (float)bounds.Height, lease.GrContext is not null, lease.GrContext);
        }
    }

    internal void Draw(SKCanvas canvas, float width, float height, bool gpu, GRContext? context = null)
    {
        lock (_gate)
        {
            _gpu = gpu;
            if (_disposed) return;
            var t = Now;
            var dt = Math.Clamp(t - _last, 0, 0.1f);
            _last = t;
            Worlds.Sweep(context);
            Adapt(dt);
            _charge += ((float)Charge - _charge) * Math.Min(1, dt * 12);
            _spin += dt * (0.12f + 3.5f * _charge * _charge);
            var ease = Math.Min(1, dt * 7);
            _tiltX += ((float)Stick.X - _tiltX) * ease;
            _tiltY += ((float)Stick.Y - _tiltY) * ease;
            _aspect = width / height;
            _pose = Quaternion.Slerp(_pose, new Quaternion(Pose.X, Pose.Z, -Pose.Y, Pose.W), Math.Min(1, dt * 22)); // von oben auf den Controller gesehen
            if (Pose.IsIdentity && Math.Abs(_pose.W) > 0.99999f) _pose = Quaternion.Identity;
            _l += ((float)Grip.L - _l) * Math.Min(1, dt * 24);
            _r += ((float)Grip.R - _r) * Math.Min(1, dt * 24);
            _wind += dt * _r * 9;
            _run += dt * (float)Speed;
            _manual = Math.Max(_l, _r) > 0.04f ? Math.Min(1, _manual + dt * 6) : Math.Max(0, _manual - dt * 0.8f);
            var since = t - _burstAt;
            _burst = since is >= 0 and < 5 ? MathF.Exp(-since * 1.7f) * (1 - MathF.Exp(-since * 16)) : 0;
            _aimOn += ((Aim is null ? 0 : 1) - _aimOn) * Math.Min(1, dt * 5);
            if (Aim is { } aim) { _aimX += ((float)aim.X - _aimX) * Math.Min(1, dt * 14); _aimY += ((float)aim.Y - _aimY) * Math.Min(1, dt * 14); }
            _middle += ((float)Middle - _middle) * Math.Min(1, dt * 3);
            _whirl *= 1 - Math.Min(1, dt * 1.8f);
            _orbit += dt * (0.16f + _tiltX * 2.4f + _whirl);
            Funke.Step(t, dt);
            Tones(dt);
            var portal = Window(width, height);
            // Kurz vor dem Knall bebt das Bild, danach klingt der Stoß nach
            var shake = _charge * _charge * _charge * 7 + 26 * MathF.Exp(-(t - _shockAt) * 3.2f);
            var flash = Math.Min(1, MathF.Exp(-(t - _flashAt) * 2.6f));
            if (Ui.Calm) (shake, flash) = (0, flash * 0.2f);
            _film = context is not null && Ready(context);
            if (context is null || _warm > 0 || _progress >= 1) _warm = Math.Min(9, _warm + 1);

            canvas.Save();
            canvas.ClipRect(new SKRect(0, 0, width, height));
            if (portal is not null) canvas.ClipRoundRect(portal, SKClipOperation.Difference, true); // dahinter liegt die echte Oberfläche
            if (!_film || !Film(canvas, context!, width, height, t, shake, flash))
            {
                Nebula(canvas, width, height, t);
                canvas.Translate(width / 2 + shake * MathF.Sin(t * 71), height / 2 + shake * MathF.Sin(t * 83 + 1));
                var unit = height / 2 * Camera;
                Move(t, unit);
                if (!gpu) Splat(canvas, width, height);
                Core(canvas, height, t);
                if (_warpAt >= 0) Streaks(canvas, t, unit);
                if (gpu) Sprites(canvas);
                Covers(canvas, t, unit);
                Play(canvas, height, t);
                Funke.Draw(canvas, height / 2, t);
                Shock(canvas, height, t);
            }
            else flash = 0; // die Kamera blendet selbst
            canvas.Restore();
            if (portal is not null) Rim(canvas, portal, t);
            GpuTest.Note(_place);

            if (flash > 0.01f)
            {
                using var white = new SKPaint { Color = SKColors.White.WithAlpha((byte)(255 * flash)) };
                canvas.DrawRect(0, 0, width, height, white);
            }
        }
    }

    // ---------- Räumliche Welten ----------

    /// <summary>Feste Höhe der Welten, für Bilder in bester Güte.</summary>
    internal static int? Quality;
    private readonly Worlds _worlds = new();
    private readonly Pacer _pacer = new();
    private string _place = "";
    private bool _film;
    private volatile int _warm; // fertig vorbereitete Bilder
    private volatile float _progress;
    /// <summary>Wie weit die Grafikkarte vorbereitet ist, 0 bis 1. Erst danach läuft alles ohne Haken.</summary>
    public double Progress => _progress;
    /// <summary>Alles übersetzt und ein paar Bilder zur Probe gezeichnet. Ohne Grafikkarte sofort.</summary>
    public bool Prepared => _warm >= 3;
    private float _floor, _groundAt;
    private float _placeAt = -100, _orbit, _whirl;
    private (float X, float Y) _birth;

    /// <summary>Wartet, bis der Treiber die nächste Welt kennt. Bis dahin malen die Lichtpunkte allein.</summary>
    private bool Ready(GRContext context)
    {
        var need = Place(_to) ?? Place(_from) ?? "nebula";
        var names = (string[])(Preload ? [need, "_blend", "_lens", .. Worlds.All] : [need, "_blend", "_lens"]);
        _progress = Worlds.Prepare(context, names) ? 1 : (float)names.Distinct().Count(Worlds.Tried) / names.Distinct().Count();
        return Worlds.Knows(need);
    }

    /// <summary>Ein Bild wie im Kino: Welt, Übergang, Lichtpunkte, Funke, dann alles durch die Kamera.</summary>
    private bool Film(SKCanvas canvas, GRContext context, float width, float height, float t, float shake, float flash)
    {
        var place = Place(_to)!;
        var step = Pacer.Steps[_pacer.Level(place)];
        var fine = Math.Clamp((int)(height * canvas.TotalMatrix.ScaleY), 180, Quality is null ? step.Film : 1440);
        var wide = (int)(fine * width / height);
        var rough = Math.Min(fine, Quality ?? step.World);
        if (_worlds.Surface(context, "film", wide, fine) is not { } film || _worlds.Surface(context, "world", (int)(rough * width / height), rough) is not { } world) return false;
        var (w, h) = ((int)(rough * width / height), rough);

        if (_place != place)
        {
            // Das letzte Bild der alten Welt aufheben
            if (_place != "" && _worlds.Surface(context, "old", 960, (int)(960 * height / width)) is { } old && _worlds.Peek("mix") is { } mixed)
            {
                using var was = mixed.Snapshot();
                old.Canvas.DrawImage(was, new SKRect(0, 0, 960, (int)(960 * height / width)), new SKSamplingOptions(SKFilterMode.Linear));
                _placeAt = t;
                _birth = Funke.Shown ? ((float)Funke.X, (float)Funke.Y) : (0, 0);
            }
            _place = place;
        }
        var scene = new Worlds.Scene
        {
            Time = t % 3600, A = new SKColor(Byte(_nebA[0]), Byte(_nebA[1]), Byte(_nebA[2])), B = new SKColor(Byte(_nebB[0]), Byte(_nebB[1]), Byte(_nebB[2])),
            Q = (_aimX, _aimY, _aimOn, _burst), V = (_tiltX, _tiltY, _warpAt < 0 ? 0 : t - _warpAt, _nebulaPower),
            F = ((float)Funke.X, (float)Funke.Y, (float)Funke.Presence * (float)Funke.Size, Math.Min(99, t - _burstAt)),
            P = place switch
            {
                "void" => (0, _middle, 0, Spark ? 0.10f + 0.90f * _charge : -1),
                "clouds" => (_run * 0.5f, (float)Flight.Height, 0, 0.15f),
                "road" when _to == Shape.Road && Track is { } k => (k.Way % 1000, k.Boost, k.Brake, k.Fast),
                "road" => (_run * 0.6f % 1000, 0.5f * _r * MathF.Pow(0.5f + 0.5f * MathF.Sin(t * 75), 2), 0, 0.30f + 0.45f * _r), // im Takt der Schüsse
                _ => (_wind, _r, _l, Ground is null ? 0 : 1)
            }
        };
        if (place == "road")
        {
            // Im Schießtunnel gibt es keinen Boden, erst zum Rennen zieht er ein
            _floor += ((_to == Shape.Road ? 1 : 0) - _floor) * Math.Min(1, (t - _groundAt) * 2.5f);
            _groundAt = t;
            if (_to == Shape.Road && Track is { } road)
            {
                scene.Q = (road.End.X, -road.End.Y, road.Lean, road.Zone);
                scene.F = (road.Warp, road.Heading, _floor, 0);
            }
            else (scene.Q, scene.F) = ((-_aimX * 0.12f, 0.24f - _aimY * 0.12f, 0, 0.62f + 0.38f * _r), (0, _aimX * 0.15f, _floor, 0));
        }
        if (place == "clouds") scene.Q = ((float)Flight.X, (float)Flight.Y, 0, 0);
        if (!Worlds.Paint(world.Canvas, place, scene, w, h)) return false;
        if (_worlds.Surface(context, "mix", w, h) is not { } mix) return false;
        using (var fresh = world.Snapshot())
        {
            var turn = (t - _placeAt) / 1.25f;
            using var gone = turn < 1 ? _worlds.Peek("old")?.Snapshot() : null;
            Worlds.Blend(mix.Canvas, fresh, gone, turn, _birth, t % 100, w, h);
        }

        var c = film.Canvas;
        c.Save();
        c.Scale(fine / height);
        using (var ground = mix.Snapshot())
        using (var tone = new SKPaint())
        {
            var gray = Byte((float)Shade);
            if (gray < 255) tone.ColorFilter = SKColorFilter.CreateBlendMode(new SKColor(gray, gray, gray), SKBlendMode.Modulate);
            c.DrawImage(ground, new SKRect(-width * 0.012f, -height * 0.012f, width * 1.012f, height * 1.012f), new SKSamplingOptions(SKCubicResampler.Mitchell), tone);
        }
        c.Translate(width / 2 + shake * MathF.Sin(t * 71), height / 2 + shake * MathF.Sin(t * 83 + 1));
        var unit = height / 2 * Camera;
        Move(t, unit);
        if (_warpAt >= 0) Streaks(c, t, unit);
        Sprites(c);
        Covers(c, t, unit);
        Play(c, height, t);
        c.Restore();

        if (_worlds.Surface(context, "glow", wide / 4, fine / 4) is not { } glow) return false;
        using var picture = film.Snapshot();
        Worlds.Soften(glow, picture, fine / 150f);
        using var halo = glow.Snapshot();
        var age = t - _shockAt;
        var ring = _pulses.Where(p => t - p.At < 1.1f).Select(p => (p.X, p.Y, (t - p.At) * 1.7f, 0.55f * MathF.Exp(-(t - p.At) * 3.4f))).LastOrDefault();
        var lens = new Worlds.Lens
        {
            Shock = age < 2.2f ? (0, 0, age * 1.9f, 3.2f * MathF.Exp(-age * 1.7f)) : ring,
            Fringe = 0.55f + 5 * MathF.Exp(-Math.Max(0, age) * 3) + 1.6f * _burst + (_warpAt < 0 ? 0 : 3.5f * Math.Clamp((t - _warpAt) / 2, 0, 1)) + (_to == Shape.Road && Track is { } fast ? 0.7f * fast.Fast * fast.Fast + 1.6f * fast.Boost * fast.Boost + 3.5f * fast.Warp : 0),
            Glow = place == "blocks" ? 0.10f : place == "clouds" ? 0.42f : 0.55f, Vignette = place == "blocks" ? 0.22f : 0.42f, Flash = flash
        };
        Worlds.Show(canvas, picture, halo, lens, t % 100, width, height);
        // Funke steht vor der Kamera, damit sein Gesicht nie im Leuchten verschwindet
        if (flash > 0.6f) return true;
        canvas.Save();
        canvas.Translate(width / 2 + shake * MathF.Sin(t * 71), height / 2 + shake * MathF.Sin(t * 83 + 1));
        Funke.Draw(canvas, height / 2, t);
        canvas.Restore();
        return true;
    }

    /// <summary>Auf langsamen PCs lieber weniger Punkte als Ruckeln.</summary>
    private void Adapt(float dt)
    {
        var least = _gpu ? Min : 9000; // ohne Grafikkarte kosten die Punkte kaum etwas
        _slow = _slow * 0.95 + dt * 0.05;
        // Läuft es lange flüssig, wird ohne Grafikkarte feiner gerechnet, sonst wieder gröber
        _smooth = _slow is > 0.001 and < 0.019 ? _smooth + dt : 0;
        var stamp = Stopwatch.GetTimestamp();
        var real = Stopwatch.GetElapsedTime(_stamp, stamp).TotalSeconds;
        _stamp = stamp;
        // Reicht auch die gröbste Welt nicht, müssen Lichtpunkte weichen
        if (_film && Quality is null && Prepared && _pacer.Note(_place, real) && _pacer.Usual > 0.024 && _pacer.Level(_place) == 0) _count = Math.Max(least, _count * 3 / 4);
        if (_smooth > 3) _soften = SoftMax;
        else if (_slow > 0.024) _soften = SoftH;
        var tolerance = Math.Max(0.026, Pace * 1.5);
        if (!_film && _slow > tolerance && _count > least) { _count = Math.Max(least, _count * 9 / 10); _slow = tolerance * 0.7; }
        if (_rects.Length == _count) return;
        _rects = new SKRect[_count];
        _places = new SKRotationScaleMatrix[_count];
        _colors = new SKColor[_count];
        _trails = new (byte, float, float, float, float)[_count];
        Array.Fill(_rects, new SKRect(0, 0, 32, 32));
    }

    private void Move(float t, float unit)
    {
        var travel = (t - _morphStart) / _morphTime;
        var moving = travel < 1.6f;
        Span<(float X, float Y, float Radius, float Power)> waves = stackalloc (float, float, float, float)[5];
        var n = 0;
        if (_to is not (Shape.Void or Shape.Galaxy or Shape.Warp))
            foreach (var (x, y, at) in _pulses)
                if (t - at < 2.2f && n < 5) waves[n++] = (x, y, (t - at) * 1.5f, MathF.Exp(-(t - at) * 2.1f));
        var skin = _to is >= Shape.Orb and <= Shape.Shelf;
        var frame = Ease((float)Portal);
        float frameX = _aspect * (float)PortalScale * Ease((float)Portal * 1.6f), frameY = (float)PortalScale * Ease((float)Portal * 1.6f - 0.6f);
        // Belichtungszeit der Fahrt: je schneller, desto länger die Striche
        var blur = _to == Shape.Road && !moving && Track is { } track ? track.Pace * (0.020f + 0.05f * track.Warp + 0.012f * track.Boost)
            : _to == Shape.Barrel && !moving ? ((float)Speed * 0.6f + 0.35f) * 0.045f : 0;
        for (var i = 0; i < _count; i++)
        {
            var p = At(_to, i, t);
            if (skin)
            {
                // Die ganze Welt neigt sich mit, unter dem Zeiger leuchtet sie auf
                Turn(ref p, _tiltX * 0.22f, -_tiltY * 0.14f);
                float ax = p.X - _aimX, ay = p.Y - _aimY;
                var lit = _aimOn * MathF.Exp(-(ax * ax + ay * ay) * 11);
                if (lit > 0.02f) { p.Z -= 0.16f * lit; p.R += 0.45f * lit * p.G; p.G += 0.45f * lit * p.G; p.B += 0.45f * lit; }
            }
            if (frame > 0.01f && i % 8 == 0)
            {
                // Ein Teil des Lichts läuft um das Fenster
                var round = (_a[i] + t * 0.035f) % 1 * 4;
                var f = round % 1 * 2 - 1;
                var (rx, ry) = (int)round switch { 0 => (f, -1f), 1 => (1f, f), 2 => (-f, 1f), _ => (-1f, -f) };
                var off = 0.012f + 0.05f * _b[i] * _b[i];
                p.X += (rx * (frameX + off) - p.X) * frame;
                p.Y += (ry * (frameY + off) + (float)PortalShift * 2 - p.Y) * frame;
                p.Z *= 1 - frame;
                p.Size = 0.010f;
                p.R += 0.5f * frame; p.G += 0.55f * frame; p.B += 0.6f * frame;
            }
            if (moving)
            {
                var e = Math.Clamp(travel * 1.6f - _d[i] * 0.6f, 0, 1);
                e = 1 - MathF.Pow(1 - e, 4);
                var from = At(_from, i, t);
                var bend = MathF.Sin(e * MathF.PI) * _swirl;
                p.X = from.X + (p.X - from.X) * e + bend * MathF.Sin(_a[i] * 37 + e * 4) + MathF.Sin(e * MathF.PI) * _slide * (1.2f + 2 * _b[i]);
                p.Y = from.Y + (p.Y - from.Y) * e + bend * MathF.Cos(_b[i] * 41 + e * 4) * 0.7f;
                p.Z = from.Z + (p.Z - from.Z) * e + bend * MathF.Sin(_c[i] * 43);
                p.R = from.R + (p.R - from.R) * e + bend * 0.25f;
                p.G = from.G + (p.G - from.G) * e + bend * 0.2f;
                p.B = from.B + (p.B - from.B) * e + bend * 0.35f;
                p.Size = from.Size + (p.Size - from.Size) * e;
            }
            for (var w = 0; w < n; w++)
            {
                var (dx, dy) = (p.X - waves[w].X, p.Y - waves[w].Y);
                var d = (MathF.Sqrt(dx * dx + dy * dy) - waves[w].Radius) * 8;
                if (d is < -2.5f or > 2.5f) continue;
                var hit = MathF.Exp(-d * d) * waves[w].Power;
                p.Z -= hit * 0.4f;
                p.R += hit * 1.2f; p.G += hit * 1.2f; p.B += hit * 1.4f;
            }
            _now[i] = p;
            var depth = p.Z + Camera;
            if (depth < 0.15f) { _colors[i] = default; _places[i] = default; continue; }
            var s = unit / depth;
            // Unscharf, was sehr nah an der Kamera ist
            var near = Math.Clamp((1.6f - depth) * 0.9f, 0, 1);
            var size = p.Size * s * (1 + near * 5);
            var dim = 1 - near * 0.85f;
            var scale = Math.Max(size, 1.1f) / 9f; // im Bildchen ist der helle Kern etwa 9 Punkte breit
            _places[i] = new SKRotationScaleMatrix(scale, 0, p.X * s - 16 * scale, p.Y * s - 16 * scale);
            _trails[i].Kind = 0;
            if (blur > 0 && _gpu)
            {
                // Wo der Punkt beim letzten Bild war, dorthin zieht er sich lang
                var back = unit / (depth + blur);
                float x0 = p.X * back, y0 = p.Y * back, dx = p.X * s - x0, dy = p.Y * s - y0;
                var length = MathF.Sqrt(dx * dx + dy * dy);
                var ratio = length / (scale * 17);
                if (ratio > 1.3f)
                {
                    var kind = ratio < 2.8f ? 1 : ratio < 5.6f ? 2 : ratio < 11 ? 3 : 4;
                    _trails[i] = ((byte)kind, x0 + dx / 2, y0 + dy / 2, dx / length * scale, dy / length * scale);
                    dim *= 1 / MathF.Pow(ratio, 0.30f);
                }
            }
            if (_film)
            {
                // Die Welt leuchtet selbst, die Punkte setzen nur noch Glanzlichter. Wo sie dicht liegen, werden sie zarter
                var middle = MathF.Exp(-(p.X * p.X + p.Y * p.Y) * 3.5f);
                dim *= _to switch { Shape.Void => 0.50f * (1 - 0.88f * _charge * middle) * (1 - 0.45f * _charge), Shape.Galaxy => 0.42f * (1 - 0.72f * middle), Shape.Figure => 0.46f, Shape.Warp => 0.5f, Shape.Bow => 0.46f, Shape.Twins => 0.55f, _ => 0.85f };
            }
            _colors[i] = new SKColor(Byte(p.R * dim), Byte(p.G * dim), Byte(p.B * dim));
        }
    }

    private static float Ease(float x) { x = Math.Clamp(x, 0, 1); return x * x * (3 - 2 * x); }

    /// <summary>Öffnet sich wie ein alter Fernseher: erst ein Strich, dann das Bild.</summary>
    private SKRoundRect? Window(float width, float height)
    {
        if (Portal <= 0.001) return null;
        var (w, h) = (width * (float)PortalScale / 2 * Ease((float)Portal * 1.6f), Math.Max(2, height * (float)PortalScale / 2 * Ease((float)Portal * 1.6f - 0.6f)));
        float x = width / 2, y = height * (0.5f + (float)PortalShift);
        return new SKRoundRect(new SKRect(x - w, y - h, x + w, y + h), Math.Min(18, h), Math.Min(18, h));
    }

    private void Rim(SKCanvas canvas, SKRoundRect window, float t)
    {
        var c = new SKColor(Byte(0.35f + _nebA[0]), Byte(0.35f + _nebA[1]), Byte(0.35f + _nebA[2]));
        using var line = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, BlendMode = SKBlendMode.Plus };
        foreach (var (width, alpha) in ((float, float)[])[(26, 0.10f), (12, 0.20f), (3, 0.95f)])
        {
            line.StrokeWidth = width;
            line.Color = c.WithAlpha(Byte(alpha * (0.85f + 0.15f * MathF.Sin(t * 2.4f))));
            canvas.DrawRoundRect(window, line);
        }
    }

    /// <summary>Zeiger, Ziele und Schüsse.</summary>
    private void Play(SKCanvas canvas, float height, float t)
    {
        var unit = height / 2;
        void Glow(float x, float y, float radius, SKColor color, float power)
        {
            if (power <= 0.01f) return;
            using var paint = new SKPaint { BlendMode = SKBlendMode.Plus };
            paint.Shader = SKShader.CreateRadialGradient(new SKPoint(x, y), radius, [SKColors.White.WithAlpha(Byte(power)), color.WithAlpha(Byte(0.6f * power)), color.WithAlpha(0)], [0, 0.22f, 1], SKShaderTileMode.Clamp);
            canvas.DrawCircle(x, y, radius, paint);
        }
        using var line = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeCap = SKStrokeCap.Round, BlendMode = SKBlendMode.Plus };
        // Zusammenhängende Striche als ein Zug, sonst leuchten die Nahtstellen auf
        var runs = new List<(SKPath Path, float Power, float Hue)>();
        bool Joined(int i) => i > 0 && i < _lines.Length && (_lines[i - 1].X2, _lines[i - 1].Y2) == (_lines[i].X1, _lines[i].Y1);
        SKPoint Half(int i) => new((_lines[i].X1 + _lines[i].X2) / 2 * unit, (_lines[i].Y1 + _lines[i].Y2) / 2 * unit);
        for (var i = 0; i < _lines.Length;)
        {
            // Von Mitte zu Mitte gerundet, die Stützpunkte ziehen nur daran
            var (first, path) = (_lines[i], new SKPath());
            if (Joined(i)) path.MoveTo(Half(i));
            else { path.MoveTo(first.X1 * unit, first.Y1 * unit); path.LineTo(Half(i)); }
            for (var k = 0; ; k++)
            {
                var l = _lines[i++];
                if (!Joined(i)) { path.LineTo(l.X2 * unit, l.Y2 * unit); break; }
                path.QuadTo(new SKPoint(l.X2 * unit, l.Y2 * unit), Half(i));
                if (k == 9 || Math.Abs(_lines[i].Hue - first.Hue) > 12 || Math.Abs(_lines[i].Power - first.Power) > 0.2f) break;
            }
            runs.Add((path, first.Power, first.Hue));
        }
        void Strokes(float strength, bool rich)
        {
            line.StrokeJoin = SKStrokeJoin.Round;
            line.StrokeCap = Fold.Count > 1 ? SKStrokeCap.Butt : SKStrokeCap.Round;
            foreach (var (path, power, hue) in runs)
            {
                var color = SKColor.FromHsv(hue, 75, 100);
                foreach (var (stroke, alpha, tone, always) in ((float, float, SKColor, bool)[])[(34, 0.10f, color, false), (16, 0.28f, color, true), (6, 0.95f, color, true), (2.2f, 0.85f, SKColors.White, false)])
                {
                    if (!rich && !always) continue;
                    line.StrokeWidth = stroke * height / 1080 * Math.Max(1, power);
                    line.Color = tone.WithAlpha(Byte(alpha * Math.Min(1, power) * strength));
                    canvas.DrawPath(path, line);
                }
            }
            line.StrokeCap = SKStrokeCap.Round;
        }
        if (Fold.Count <= 1) Strokes(1, true);
        else
            for (var k = 0; k < Fold.Count * 2; k++)
            {
                // Jede zweite Kopie ist gespiegelt, so wird aus jedem Gekritzel ein Muster
                canvas.Save();
                canvas.Translate(0, FoldY * unit);
                canvas.RotateRadians((float)Fold.Turn + k / 2 * MathF.Tau / Fold.Count);
                canvas.Scale((float)Fold.Scale, (float)(k % 2 == 0 ? Fold.Scale : -Fold.Scale));
                canvas.Translate(0, -FoldY * unit);
                Strokes(k == 0 ? 1 : 0.8f, k == 0);
                canvas.Restore();
            }
        foreach (var run in runs) run.Path.Dispose();
        for (var i = 0; i < _targets.Length; i++)
        {
            var (x, y, power) = _targets[i];
            var beat = 0.5f + 0.5f * MathF.Sin(t * 4 + i * 1.7f);
            var gold = new SKColor(255, 190, 90);
            Glow(x * unit, y * unit, unit * (0.12f + 0.02f * beat), gold, power);
            line.StrokeWidth = 2.5f;
            line.Color = gold.WithAlpha(Byte(power * (0.75f - 0.5f * beat)));
            canvas.DrawCircle(x * unit, y * unit, unit * (0.07f + 0.06f * beat), line);
        }
        foreach (var (x, y, r, power, hue, turn) in _rings)
        {
            // Tor aus Licht: weicher Schein, heller Kern, umlaufende Perlen
            var tone = SKColor.FromHsv(hue, 60, 100);
            var (rx, ry) = (r * unit, r * unit);
            // Dunkler Grund, damit das Tor auch vor der Sonne steht
            line.BlendMode = SKBlendMode.SrcOver;
            line.StrokeWidth = 0.34f * rx;
            line.Color = SKColor.FromHsv(hue, 90, 35).WithAlpha(Byte(0.42f * power));
            canvas.DrawOval(x * unit, y * unit, rx, ry, line);
            line.BlendMode = SKBlendMode.Plus;
            foreach (var (stroke, alpha, paintTone) in ((float, float, SKColor)[])[(0.42f, 0.10f, tone), (0.20f, 0.26f, tone), (0.085f, 0.95f, tone), (0.03f, 0.95f, SKColors.White)])
            {
                line.StrokeWidth = Math.Max(1, stroke * rx);
                line.Color = paintTone.WithAlpha(Byte(alpha * power));
                canvas.DrawOval(x * unit, y * unit, rx, ry, line);
            }
            for (var i = 0; i < 6; i++)
            {
                var (s, c) = MathF.SinCos(turn + i * MathF.Tau / 6);
                Glow(x * unit + c * rx, y * unit + s * ry, rx * 0.22f, tone, power);
            }
        }
        foreach (var (x, y, at) in _tracers)
        {
            var e = (t - at) / 0.2f;
            if (e is < 0 or > 1.3f) continue;
            foreach (var side in (float[])[-1, 1])
            {
                SKPoint On(float f) { f = Math.Clamp(f, 0, 1); f = 1 - (1 - f) * (1 - f); return new SKPoint((side * 1.1f + (x - side * 1.1f) * f) * unit, (1.05f + (y - 1.05f) * f) * unit); }
                line.StrokeWidth = 9 - 5 * Math.Min(1, e);
                line.Color = new SKColor(255, 190, 110, Byte(1.3f - e));
                canvas.DrawLine(On(e - 0.35f), On(e), line);
            }
            Glow(x * unit, y * unit, unit * 0.2f, new SKColor(255, 170, 80), 0.7f * (1 - Math.Abs(e - 0.8f) * 2));
        }
        if (_to is Shape.Road or Shape.Bow or Shape.Sky || _aimOn < 0.02f) return;
        // Der Zeiger zieht einen kleinen Lichthof hinter sich her und wird mit dem Trigger dichter
        var cool = new SKColor(150, 205, 255);
        if (!Funke.Shown) Glow(_aimX * unit, _aimY * unit, unit * (0.13f - 0.04f * _r), cool, 0.85f * _aimOn);
        line.StrokeWidth = 2.5f;
        line.Color = cool.WithAlpha(Byte(0.7f * _aimOn));
        canvas.DrawCircle(_aimX * unit, _aimY * unit, unit * (Funke.Shown ? 0.20f - 0.07f * _r : 0.085f - 0.04f * _r), line);
    }

    private static byte Byte(float v) => (byte)Math.Clamp(v * 255, 0, 255);

    /// <summary>Ohne Grafikkarte: Punkte selbst in ein Bild addieren. Viel schneller, als Skia tausende Bildchen zeichnen zu lassen.</summary>
    private void Splat(SKCanvas canvas, float width, float height)
    {
        // Nie feiner rechnen, als das Fenster Bildpunkte hat
        var high = Math.Clamp((int)(height * canvas.TotalMatrix.ScaleY), 270, _soften);
        var softW = Math.Max(16, (int)(high * width / height));
        if (_soft is null || _soft.Length != softW * high * 4) _soft = new byte[softW * high * 4];
        // Nebel als Grundlage weich vergrößern
        for (var y = 0; y < high; y++)
        {
            var v = Math.Clamp((y + 0.5f) * CloudH / high - 0.5f, 0, CloudH - 1.001f);
            var (row, fy) = ((int)v * CloudW, (int)(v % 1 * 256));
            for (var x = 0; x < softW; x++)
            {
                var u = Math.Clamp((x + 0.5f) * CloudW / softW - 0.5f, 0, CloudW - 1.001f);
                var (at, fx, o) = ((row + (int)u) * 4, (int)(u % 1 * 256), (y * softW + x) * 4);
                for (var k = 0; k < 3; k++)
                {
                    int top = _cloudPixels[at + k] * (256 - fx) + _cloudPixels[at + 4 + k] * fx;
                    int low = _cloudPixels[at + CloudW * 4 + k] * (256 - fx) + _cloudPixels[at + CloudW * 4 + 4 + k] * fx;
                    _soft[o + k] = (byte)(top * (256 - fy) + low * fy >> 16);
                }
                _soft[o + 3] = 255;
            }
        }
        var zoom = high / height;
        for (var i = 0; i < _count; i++)
        {
            var color = _colors[i];
            if (color == default) continue;
            var place = _places[i];
            var radius = Math.Clamp(place.SCos * 16 * zoom, 1.3f, 26);
            float cx = (place.TX + 16 * place.SCos) * zoom + softW / 2f, cy = (place.TY + 16 * place.SCos) * zoom + high / 2f;
            int x0 = Math.Max(0, (int)(cx - radius)), x1 = Math.Min(softW - 1, (int)(cx + radius) + 1), y0 = Math.Max(0, (int)(cy - radius)), y1 = Math.Min(high - 1, (int)(cy + radius) + 1);
            var inverse = 1 / (radius * radius);
            for (var y = y0; y <= y1; y++)
                for (var x = x0; x <= x1; x++)
                {
                    var d = ((x - cx) * (x - cx) + (y - cy) * (y - cy)) * inverse;
                    if (d >= 1) continue;
                    // Heller Kern mit weichem Schein
                    var power = (1 - d) * (1 - d);
                    var k = (int)(256 * (0.22f * power + 0.78f * power * power * power * power * power));
                    var o = (y * softW + x) * 4;
                    _soft[o] = (byte)Math.Min(255, _soft[o] + (color.Red * k >> 8));
                    _soft[o + 1] = (byte)Math.Min(255, _soft[o + 1] + (color.Green * k >> 8));
                    _soft[o + 2] = (byte)Math.Min(255, _soft[o + 2] + (color.Blue * k >> 8));
                }
        }
        unsafe
        {
            fixed (byte* data = _soft)
            {
                using var image = SKImage.FromPixels(new SKPixmap(new SKImageInfo(softW, high, SKColorType.Rgba8888, SKAlphaType.Opaque), (nint)data));
                using var paint = new SKPaint();
                const float rim = 1.03f; // etwas größer, damit beim Beben kein Rand aufblitzt
                canvas.DrawImage(image, new SKRect(-width / 2 * rim, -height / 2 * rim, width / 2 * rim, height / 2 * rim), new SKSamplingOptions(SKFilterMode.Linear), paint);
            }
        }
    }

    private void Sprites(SKCanvas canvas)
    {
        if (_sprite is null)
        {
            using var surface = SKSurface.Create(new SKImageInfo(512, 192, SKColorType.Rgba8888, SKAlphaType.Premul));
            using var glow = new SKPaint();
            glow.IsAntialias = true;
            glow.Shader = SKShader.CreateRadialGradient(new SKPoint(32, 32), 32,
                [SKColors.White, new SKColor(255, 255, 255, 210), new SKColor(255, 255, 255, 46), new SKColor(255, 255, 255, 0)], [0, 0.18f, 0.42f, 1], SKShaderTileMode.Clamp);
            surface.Canvas.DrawRect(0, 0, 64, 64, glow);
            // Darunter derselbe Punkt als Strich: zwei, vier, acht und sechzehn Mal so lang wie hoch
            for (var k = 1; k <= 4; k++)
            {
                surface.Canvas.Save();
                surface.Canvas.Translate(0, 32 + 32 * k);
                surface.Canvas.Scale((1 << k) * 0.5f, 0.5f);
                surface.Canvas.DrawRect(0, 0, 64, 64, glow);
                surface.Canvas.Restore();
            }
            _sprite = surface.Snapshot();
        }
        using var paint = new SKPaint { BlendMode = SKBlendMode.Plus };
        // Das Bildchen ist doppelt so fein wie die Plätze gerechnet sind, also halb so stark vergrößern
        if (_fine.Length != _places.Length)
        {
            _fine = new SKRotationScaleMatrix[_places.Length];
            _sharp = new SKRect[_places.Length];
            Array.Fill(_sharp, new SKRect(0, 0, 64, 64));
            var few = (_places.Length + Every - 1) / Every;
            (_bloom, _bloomColors, _bloomRects) = (new SKRotationScaleMatrix[few], new SKColor[few], new SKRect[few]);
            Array.Fill(_bloomRects, new SKRect(0, 0, 64, 64));
        }
        for (var i = 0; i < _places.Length; i++)
        {
            var p = _places[i];
            var trail = _trails[i];
            if (trail.Kind == 0) { _fine[i] = new SKRotationScaleMatrix(p.SCos / 2, 0, p.TX, p.TY); if (_sharp[i].Right != 64 || _sharp[i].Top != 0) _sharp[i] = new SKRect(0, 0, 64, 64); }
            else
            {
                var half = 16 << trail.Kind;
                _sharp[i] = new SKRect(0, 32 + 32 * trail.Kind, half * 2, 64 + 32 * trail.Kind);
                _fine[i] = new SKRotationScaleMatrix(trail.Cos, trail.Sin, trail.X - trail.Cos * half + trail.Sin * 16, trail.Y - trail.Sin * half - trail.Cos * 16);
            }
            if (i % Every != 0) continue;
            // Derselbe Punkt, vier Mal so groß und ganz zart: das gibt das Leuchten
            var grow = p.SCos * 2;
            var (cx, cy) = (p.TX + 16 * p.SCos, p.TY + 16 * p.SCos);
            _bloom[i / Every] = new SKRotationScaleMatrix(grow, 0, cx - 32 * grow, cy - 32 * grow);
            var c = _colors[i];
            _bloomColors[i / Every] = c == default ? default : c.WithAlpha(30);
        }
        var sampling = new SKSamplingOptions(SKFilterMode.Linear);
        if (!_film) canvas.DrawAtlas(_sprite, _bloomRects, _bloom, _bloomColors, SKBlendMode.Modulate, sampling, paint); // sonst macht das die Kamera
        canvas.DrawAtlas(_sprite, _sharp, _fine, _colors, SKBlendMode.Modulate, sampling, paint);
    }

    /// <summary>Farbnebel. Klein gerechnet und vergrößert, das geht auch ohne schnelle Grafikkarte.</summary>
    private void Nebula(SKCanvas canvas, float width, float height, float t)
    {
        if (_nebula is null || _frame++ % 2 == 0) Clouds(t);
        if (!_gpu) return; // steckt dann schon im Bild von Splat
        using var paint = new SKPaint();
        canvas.DrawImage(_nebula, new SKRect(0, 0, width, height), new SKSamplingOptions(SKCubicResampler.Mitchell), paint);
    }

    /// <summary>Farben und Helligkeit gleiten.</summary>
    private void Tones(float dt)
    {
        var target = _to == Shape.Void ? 0.10f + 0.5f * _charge : _to == Shape.Warp ? 1.5f : 1;
        _nebulaPower += (target - _nebulaPower) * Math.Min(1, dt * 2);
        var follow = Math.Min(1, dt * 2.5f);
        for (var k = 0; k < 3; k++)
        {
            var (a, b) = k switch { 0 => (_tint.A.Red, _tint.B.Red), 1 => (_tint.A.Green, _tint.B.Green), _ => (_tint.A.Blue, _tint.B.Blue) };
            _nebA[k] += (a / 255f - _nebA[k]) * follow;
            _nebB[k] += (b / 255f - _nebB[k]) * follow;
        }
    }

    private void Clouds(float t)
    {
        for (var y = 0; y < CloudH; y++)
            for (var x = 0; x < CloudW; x++)
            {
                // Rauschen, das von Rauschen verbogen wird, sieht aus wie Rauch
                float px = (x - CloudW / 2f) / CloudH * 2.4f, py = (y - CloudH / 2f) / CloudH * 2.4f;
                var qx = Noise(px + t * 0.05f, py + t * 0.05f);
                var qy = Noise(px + 5.2f - t * 0.04f, py + 1.3f - t * 0.04f);
                var n = Noise(px + 2.4f * qx + 1.7f, py + 2.4f * qy + 9.2f);
                var mix = Math.Clamp((n - 0.25f) / 0.55f, 0, 1);
                mix = mix * mix * (3 - 2 * mix);
                var edge = Math.Clamp((MathF.Sqrt(px * px + py * py) - 0.5f) / 1.4f, 0, 1);
                var light = (0.35f + 1.5f * n * n) * _nebulaPower * (1 - 0.55f * edge * edge * (3 - 2 * edge));
                var glow = qy * qy * qy * qy * 1.2f * _nebulaPower;
                // Feines Korn gegen sichtbare Farbstufen
                var grain = (_noise[(x * 57 + y * 131 + _frame * 17) & 0xFFFF] - 0.5f) * 0.02f;
                var o = (y * CloudW + x) * 4;
                for (var k = 0; k < 3; k++) _cloudPixels[o + k] = Byte((_nebB[k] + (_nebA[k] - _nebB[k]) * mix) * light + _nebA[k] * glow + grain);
                _cloudPixels[o + 3] = 255;
            }
        _nebula?.Dispose();
        _nebula = SKImage.FromPixelCopy(new SKImageInfo(CloudW, CloudH, SKColorType.Rgba8888, SKAlphaType.Opaque), _cloudPixels);
    }

    /// <summary>Weiches Rauschen aus drei Größen, 0 bis 1.</summary>
    private float Noise(float x, float y) => 0.55f * Smooth(x, y) + 0.29f * Smooth(x * 2.1f + 3.1f, y * 2.1f + 3.1f) + 0.16f * Smooth(x * 4.3f + 7.7f, y * 4.3f + 7.7f);

    private float Smooth(float x, float y)
    {
        float fx = MathF.Floor(x), fy = MathF.Floor(y);
        int ix = (int)fx & 255, iy = (int)fy & 255;
        x -= fx; y -= fy;
        x = x * x * (3 - 2 * x); y = y * y * (3 - 2 * y);
        int right = ix + 1 & 255, down = (iy + 1 & 255) << 8;
        iy <<= 8;
        float a = _noise[iy | ix], b = _noise[iy | right], c = _noise[down | ix], d = _noise[down | right];
        return a + (b - a) * x + (c - a) * y + (a - b - c + d) * x * y;
    }

    /// <summary>Der Funke in der Mitte.</summary>
    private void Core(SKCanvas canvas, float height, float t)
    {
        var fade = _to is Shape.Void ? 1 : Math.Max(0, 1 - (t - _morphStart) * 1.2f);
        if (_to == Shape.Galaxy) fade = Math.Max(fade, 0.5f);
        if (fade <= 0 || !Spark) return;
        var beat = MathF.Pow(0.5f + 0.5f * MathF.Sin(t * (2.6f + 9 * _charge)), 6);
        var radius = height * (0.045f + 0.03f * beat + 0.36f * _charge * _charge) * (_to == Shape.Galaxy ? 2.2f : 1);
        var y = _to == Shape.Galaxy ? height * 0.06f : 0;
        using var paint = new SKPaint { BlendMode = SKBlendMode.Plus };
        paint.Shader = SKShader.CreateRadialGradient(new SKPoint(0, y), radius,
            [new SKColor(255, 250, 235, Byte(fade)), new SKColor(255, 190, 110, Byte(0.55f * fade)), new SKColor(150, 90, 255, Byte(0.16f * fade)), new SKColor(0, 0, 0, 0)], [0, 0.16f, 0.5f, 1], SKShaderTileMode.Clamp);
        canvas.DrawCircle(0, y, radius, paint);
        if (_to != Shape.Void || _charge < 0.01f) return;
        // Ladering und Strahlen
        using var ring = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 5, StrokeCap = SKStrokeCap.Round, Color = new SKColor(255, 226, 170), BlendMode = SKBlendMode.Plus };
        var r = height * 0.2f;
        using (var path = new SKPath())
        {
            path.AddArc(new SKRect(-r, -r, r, r), -90, 359.9f * _charge);
            canvas.DrawPath(path, ring);
        }
        ring.StrokeWidth = 1.5f;
        for (var i = 0; i < 40; i++)
        {
            var angle = _a[i] * MathF.Tau + _spin * 0.6f;
            var from = r * (1.15f + _b[i]);
            var length = r * _charge * (0.3f + _c[i]);
            var (s, c) = MathF.SinCos(angle);
            ring.Color = new SKColor(255, 200, 150, Byte(0.6f * _charge * (0.5f + 0.5f * MathF.Sin(t * 9 + i))));
            canvas.DrawLine(c * from, s * from, c * (from + length), s * (from + length), ring);
        }
    }

    private void Shock(SKCanvas canvas, float height, float t)
    {
        var age = t - _shockAt;
        if (age > 2) return;
        using var ring = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, BlendMode = SKBlendMode.Plus };
        for (var i = 0; i < 3; i++)
        {
            var r = height * (1 - MathF.Exp(-Math.Max(0, age - i * 0.09f) * 2.4f)) * 1.5f;
            ring.StrokeWidth = 40 * MathF.Exp(-age * 2) + 1;
            ring.Color = (i switch { 0 => new SKColor(255, 240, 220), 1 => new SKColor(120, 170, 255), _ => new SKColor(255, 110, 190) }).WithAlpha(Byte(0.6f * MathF.Exp(-age * 2.2f)));
            canvas.DrawOval(0, 0, r, r * (i == 1 ? 0.35f : 1), ring);
        }
    }

    private void Streaks(SKCanvas canvas, float t, float unit)
    {
        var age = Math.Clamp((t - _warpAt - 0.5f) / 1.5f, 0, 1);
        if (age <= 0) return;
        using var line = new SKPaint { IsAntialias = true, BlendMode = SKBlendMode.Plus, StrokeCap = SKStrokeCap.Round };
        for (var i = 0; i < 1100; i++)
        {
            var p = _now[i];
            float z1 = p.Z + Camera, z2 = z1 + age * age * 3.4f;
            if (z1 < 0.25f) continue;
            line.StrokeWidth = Math.Min(7, 0.012f * unit / z1);
            line.Color = new SKColor(Byte(0.55f + 0.45f * _d[i]), Byte(0.75f + 0.2f * _c[i]), 255, Byte(0.55f * age * Math.Clamp(1.3f - z1 * 0.1f, 0, 1)));
            canvas.DrawLine(p.X * unit / z1, p.Y * unit / z1, p.X * unit / z2, p.Y * unit / z2, line);
        }
    }

    /// <summary>Spielecover, die aus der Mitte fliegen und im Kreis schweben.</summary>
    private void Covers(SKCanvas canvas, float t, float unit)
    {
        if (_covers.Count == 0) return;
        var leave = _coversOut < 0 ? 0 : (t - _coversOut) / 0.9f;
        if (leave > 1) return;
        const float w = 0.36f, h = 0.54f;
        var slots = Math.Max(_covers.Count, 9);
        var order = new List<(float Z, SKPoint[] Quad, SKPoint[] Mirror, SKImage Image, float Power)>();
        for (var i = 0; i < _covers.Count; i++)
        {
            var (image, at) = _covers[i];
            var e = Math.Clamp((t - at) / 1.5f, 0, 1);
            e = 1 - MathF.Pow(1 - e, 4);
            var angle = i * MathF.Tau / slots + _orbit + (1 - e) * 4;
            var radius = 1.5f * e * (1 + leave * leave * 2.5f);
            var (s, c) = MathF.SinCos(angle);
            var size = e * (1 + 0.25f * MathF.Sin(e * MathF.PI));
            var spin = angle + (1 - e) * 7;
            SKPoint At3(float x, float y)
            {
                // Karte zeigt nach außen, die ganze Runde ist leicht zur Kamera gekippt
                var p = new P { X = s * radius + x * size * MathF.Cos(spin), Y = y * size, Z = -c * radius + x * size * MathF.Sin(spin) };
                Turn(ref p, _tiltX * 0.4f, 0.17f - _tiltY * 0.2f);
                var depth = Math.Max(0.4f, p.Z + Camera + 0.55f);
                return new SKPoint(p.X * unit / depth, (p.Y - 0.36f + 0.02f * MathF.Sin(t * 1.3f + i)) * unit / depth);
            }
            var z = -c * radius;
            order.Add((z, [At3(-w / 2, -h / 2), At3(w / 2, -h / 2), At3(w / 2, h / 2), At3(-w / 2, h / 2)],
                [At3(-w / 2, h * 1.53f), At3(w / 2, h * 1.53f), At3(w / 2, h * 0.53f), At3(-w / 2, h * 0.53f)], image, e * (1 - leave) * Math.Clamp(0.72f - z * 0.32f, 0.22f, 1)));
        }
        foreach (var (_, quad, mirror, image, power) in order.OrderByDescending(o => o.Z))
        {
            Card(canvas, image, mirror, power * 0.16f, true);
            Card(canvas, image, quad, power, false);
        }
    }

    private static void Card(SKCanvas canvas, SKImage image, SKPoint[] q, float power, bool mirror)
    {
        float w = image.Width, h = image.Height;
        // Von hinten gesehen seitenrichtig zeigen
        if (q[0].X > q[1].X) q = [q[1], q[0], q[3], q[2]];
        if (Math.Abs(q[1].X - q[0].X) < 1) return;
        canvas.Save();
        canvas.Concat(Quad(w, h, q));
        using var paint = new SKPaint { IsAntialias = true };
        using var shader = image.ToShader(SKShaderTileMode.Clamp, SKShaderTileMode.Clamp, new SKSamplingOptions(SKFilterMode.Linear));
        paint.Shader = shader;
        if (mirror) paint.Color = SKColors.White.WithAlpha(Byte(power));
        // Nach hinten dunkler statt durchsichtig
        else paint.ColorFilter = SKColorFilter.CreateBlendMode(new SKColor(Byte(power), Byte(power), Byte(power)), SKBlendMode.Modulate);
        canvas.DrawRoundRect(0, 0, w, h, w * 0.05f, w * 0.05f, paint);
        if (!mirror)
        {
            using var edge = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = w * 0.008f, Color = SKColors.White.WithAlpha(Byte(power * 0.45f)) };
            canvas.DrawRoundRect(0, 0, w, h, w * 0.05f, w * 0.05f, edge);
        }
        canvas.Restore();
    }

    /// <summary>Verzerrung, die ein Rechteck auf vier Punkte abbildet.</summary>
    internal static SKMatrix Quad(float w, float h, SKPoint[] q)
    {
        float dx1 = q[1].X - q[2].X, dx2 = q[3].X - q[2].X, dx3 = q[0].X - q[1].X + q[2].X - q[3].X;
        float dy1 = q[1].Y - q[2].Y, dy2 = q[3].Y - q[2].Y, dy3 = q[0].Y - q[1].Y + q[2].Y - q[3].Y;
        var det = dx1 * dy2 - dx2 * dy1;
        float g = (dx3 * dy2 - dx2 * dy3) / det, k = (dx1 * dy3 - dx3 * dy1) / det;
        return new SKMatrix(
            (q[1].X - q[0].X + g * q[1].X) / w, (q[3].X - q[0].X + k * q[3].X) / h, q[0].X,
            (q[1].Y - q[0].Y + g * q[1].Y) / w, (q[3].Y - q[0].Y + k * q[3].Y) / h, q[0].Y,
            g / w, k / h, 1);
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            _sprite?.Dispose();
            _nebula?.Dispose();
            _worlds.Release();
            foreach (var c in _covers) c.Image.Dispose();
            _covers.Clear();
        }
    }
}
