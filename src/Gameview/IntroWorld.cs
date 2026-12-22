using Avalonia;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using SkiaSharp;

namespace Gameview;

public enum Shape { Frozen, Void, Galaxy, Figure, Orb, Ribbons, Waves, Halves, Shelf, Warp }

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
    private readonly List<(float X, float Y, float At)> _pulses = [];
    private readonly List<(SKImage Image, float At)> _covers = [];
    private float _coversOut = -1;
    private (SKColor A, SKColor B) _tint = (new(0x2A, 0x1C, 0x50), new(0x06, 0x10, 0x28));
    private readonly float[] _nebA = new float[3], _nebB = new float[3];

    // Zeichenflächen, nur beim Zeichnen benutzt
    private SKImage? _sprite;
    private SKImage? _nebula;
    private const int CloudW = 160, CloudH = 90, SoftH = 540;
    private readonly byte[] _cloudPixels = new byte[CloudW * CloudH * 4];
    private readonly float[] _noise = new float[65536];
    private byte[]? _soft;
    private int _frame;
    private bool _gpu;
    private SKRect[] _rects = [];
    private SKRotationScaleMatrix[] _places = [];
    private SKColor[] _colors = [];
    private bool _disposed;

    /// <summary>Wie stark der Funke aufgeladen ist, 0 bis 1.</summary>
    public double Charge { get; set; }
    /// <summary>Stick des Controllers, kippt die Figur.</summary>
    public (double X, double Y) Stick { get; set; }
    internal int Particles => _count;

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

    public void Morph(Shape to, double seconds = 1.8, double swirl = 0.5)
    {
        lock (_gate) Start(to, seconds, swirl);
    }

    private void Start(Shape to, double seconds, double swirl)
    {
        _now.CopyTo(_frozen, 0);
        (_from, _to, _morphStart, _morphTime, _swirl) = (Shape.Frozen, to, Now, (float)seconds, (float)swirl);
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
    public void Pulse(double x, double y) { lock (_gate) { _pulses.RemoveAll(p => Now - p.At > 2.5f); if (_pulses.Count < 5) _pulses.Add(((float)x, (float)y, Now)); } }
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

    private P At(Shape shape, int i, float t)
    {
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
            case Shape.Figure:
            {
                var f = _figure[i];
                if (f.Size < 0) return Star(i, t);
                f.Z += 0.012f * MathF.Sin(t * 1.7f + a * 30);
                (f.X, f.Y) = (f.X * 0.9f, f.Y * 0.9f);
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
                var ring = MathF.Floor(b * 26) / 25f * MathF.PI;
                var radius = 0.60f + 0.03f * MathF.Sin(ring * 9 - t * 2.6f);
                var phi = a * MathF.Tau + t * (0.35f + 0.25f * MathF.Sin(ring * 3));
                p.X = radius * MathF.Sin(ring) * MathF.Cos(phi);
                p.Z = radius * MathF.Sin(ring) * MathF.Sin(phi);
                p.Y = radius * MathF.Cos(ring);
                Turn(ref p, 0, 0.35f);
                p.Y -= 0.24f;
                var wave = MathF.Pow(0.5f + 0.5f * MathF.Sin(ring * 6 - t * 3), 4);
                Paint(ref p, 0.12f + 0.6f * wave, 0.75f + 0.25f * wave, 0.2f + 0.4f * wave, 0.4f + 0.6f * wave);
                return p;
            }
            case Shape.Ribbons:
            {
                // Seidenbänder, die sich umeinander drehen
                var band = i % 5;
                var x = (a - 0.5f) * 5.2f;
                var twist = x * 1.3f + t * 0.55f + band * 1.256f;
                var width = (b - 0.5f) * 0.62f;
                p.X = x;
                p.Y = 0.38f * MathF.Sin(x * 0.9f + t * 0.4f + band * 0.5f) + 0.3f * MathF.Sin(twist) + width * MathF.Cos(twist * 1.4f) - 0.12f;
                p.Z = 0.55f * MathF.Cos(twist) + width * MathF.Sin(twist * 1.4f);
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
                p.X = (left ? -x - gap + bounce : x + gap - bounce) * 0.85f;
                p.Y = y * 0.85f;
                p.Z = (d - 0.5f) * 0.14f;
                Turn(ref p, 0.3f * MathF.Sin(t * 0.6f), 0.12f);
                p.Y -= 0.26f;
                if (left) Paint(ref p, 0.1f, 0.8f, 1, power * 0.8f); else Paint(ref p, 1, 0.18f, 0.22f, power * 0.8f);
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
                var drift = (col * 0.46f + t * (row == 1 ? -0.1f : 0.1f) + 40) % 4.14f - 2.07f;
                p.X = drift + x;
                p.Y = (row - 1) * 0.56f + y * 0.9f - 0.42f + 0.02f * MathF.Sin(t + seed);
                p.Z = 0.45f * MathF.Abs(drift) * 0.5f + 0.1f * MathF.Sin(t * 0.8f + seed * 2);
                Turn(ref p, 0.12f * MathF.Sin(t * 0.3f), 0.05f);
                if (seed % 3 == 0) Paint(ref p, 1, 0.7f, 0.3f, glow); else if (seed % 3 == 1) Paint(ref p, 0.25f, 0.85f, 0.65f, glow * 0.8f); else Paint(ref p, 1, 0.42f, 0.3f, glow * 0.8f);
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
            world.Draw(lease.SkCanvas, (float)bounds.Width, (float)bounds.Height, lease.GrContext is not null);
        }
    }

    internal void Draw(SKCanvas canvas, float width, float height, bool gpu)
    {
        lock (_gate)
        {
            _gpu = gpu;
            if (_disposed) return;
            var t = Now;
            var dt = Math.Clamp(t - _last, 0, 0.1f);
            _last = t;
            Adapt(dt);
            _charge += ((float)Charge - _charge) * Math.Min(1, dt * 12);
            _spin += dt * (0.12f + 3.5f * _charge * _charge);
            var ease = Math.Min(1, dt * 7);
            _tiltX += ((float)Stick.X - _tiltX) * ease;
            _tiltY += ((float)Stick.Y - _tiltY) * ease;

            canvas.Save();
            canvas.ClipRect(new SKRect(0, 0, width, height));
            Nebula(canvas, width, height, t, dt);
            // Kurz vor dem Knall bebt das Bild, danach klingt der Stoß nach
            var shake = _charge * _charge * _charge * 7 + 26 * MathF.Exp(-(t - _shockAt) * 3.2f);
            canvas.Translate(width / 2 + shake * MathF.Sin(t * 71), height / 2 + shake * MathF.Sin(t * 83 + 1));
            var unit = height / 2 * Camera;
            Move(t, unit);
            if (!gpu) Splat(canvas, width, height);
            Core(canvas, height, t);
            if (_warpAt >= 0) Streaks(canvas, t, unit);
            if (gpu) Sprites(canvas);
            Covers(canvas, t, unit);
            Shock(canvas, height, t);
            canvas.Restore();

            var flash = MathF.Exp(-(t - _flashAt) * 2.6f);
            if (flash > 0.01f)
            {
                using var white = new SKPaint { Color = SKColors.White.WithAlpha((byte)(255 * Math.Min(1, flash))) };
                canvas.DrawRect(0, 0, width, height, white);
            }
        }
    }

    /// <summary>Auf langsamen PCs lieber weniger Punkte als Ruckeln.</summary>
    private void Adapt(float dt)
    {
        var least = _gpu ? Min : 9000; // ohne Grafikkarte kosten die Punkte kaum etwas
        _slow = _slow * 0.95 + dt * 0.05;
        if (_slow > 0.026 && _count > least) { _count = Math.Max(least, _count * 9 / 10); _slow = 0.018; }
        if (_rects.Length == _count) return;
        _rects = new SKRect[_count];
        _places = new SKRotationScaleMatrix[_count];
        _colors = new SKColor[_count];
        Array.Fill(_rects, new SKRect(0, 0, 32, 32));
    }

    private void Move(float t, float unit)
    {
        var travel = (t - _morphStart) / _morphTime;
        var moving = travel < 1.6f;
        Span<(float X, float Y, float Radius, float Power)> waves = stackalloc (float, float, float, float)[5];
        var n = 0;
        if (_to == Shape.Figure)
            foreach (var (x, y, at) in _pulses)
                if (t - at < 2.2f && n < 5) waves[n++] = (x * 0.9f, y * 0.9f - 0.24f, (t - at) * 1.5f, MathF.Exp(-(t - at) * 2.1f));
        for (var i = 0; i < _count; i++)
        {
            var p = At(_to, i, t);
            if (moving)
            {
                var e = Math.Clamp(travel * 1.6f - _d[i] * 0.6f, 0, 1);
                e = 1 - MathF.Pow(1 - e, 4);
                var from = At(_from, i, t);
                var bend = MathF.Sin(e * MathF.PI) * _swirl;
                p.X = from.X + (p.X - from.X) * e + bend * MathF.Sin(_a[i] * 37 + e * 4);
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
            _colors[i] = new SKColor(Byte(p.R * dim), Byte(p.G * dim), Byte(p.B * dim));
        }
    }

    private static byte Byte(float v) => (byte)Math.Clamp(v * 255, 0, 255);

    /// <summary>Ohne Grafikkarte: Punkte selbst in ein Bild addieren. Viel schneller, als Skia tausende Bildchen zeichnen zu lassen.</summary>
    private void Splat(SKCanvas canvas, float width, float height)
    {
        var softW = Math.Max(16, (int)(SoftH * width / height));
        if (_soft is null || _soft.Length != softW * SoftH * 4) _soft = new byte[softW * SoftH * 4];
        // Nebel als Grundlage weich vergrößern
        for (var y = 0; y < SoftH; y++)
        {
            var v = Math.Clamp((y + 0.5f) * CloudH / SoftH - 0.5f, 0, CloudH - 1.001f);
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
        var zoom = SoftH / height;
        for (var i = 0; i < _count; i++)
        {
            var color = _colors[i];
            if (color == default) continue;
            var place = _places[i];
            var radius = Math.Clamp(place.SCos * 16 * zoom, 1.3f, 26);
            float cx = (place.TX + 16 * place.SCos) * zoom + softW / 2f, cy = (place.TY + 16 * place.SCos) * zoom + SoftH / 2f;
            int x0 = Math.Max(0, (int)(cx - radius)), x1 = Math.Min(softW - 1, (int)(cx + radius) + 1), y0 = Math.Max(0, (int)(cy - radius)), y1 = Math.Min(SoftH - 1, (int)(cy + radius) + 1);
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
                using var image = SKImage.FromPixels(new SKPixmap(new SKImageInfo(softW, SoftH, SKColorType.Rgba8888, SKAlphaType.Opaque), (nint)data));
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
            using var surface = SKSurface.Create(new SKImageInfo(32, 32, SKColorType.Rgba8888, SKAlphaType.Premul));
            using var glow = new SKPaint();
            glow.Shader = SKShader.CreateRadialGradient(new SKPoint(16, 16), 16,
                [SKColors.White, new SKColor(255, 255, 255, 210), new SKColor(255, 255, 255, 46), new SKColor(255, 255, 255, 0)], [0, 0.18f, 0.42f, 1], SKShaderTileMode.Clamp);
            surface.Canvas.DrawRect(0, 0, 32, 32, glow);
            _sprite = surface.Snapshot();
        }
        using var paint = new SKPaint { BlendMode = SKBlendMode.Plus };
        canvas.DrawAtlas(_sprite, _rects, _places, _colors, SKBlendMode.Modulate, new SKSamplingOptions(SKFilterMode.Linear), paint);
    }

    /// <summary>Farbnebel. Klein gerechnet und vergrößert, das geht auch ohne schnelle Grafikkarte.</summary>
    private void Nebula(SKCanvas canvas, float width, float height, float t, float dt)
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
        if (_nebula is null || _frame++ % 2 == 0) Clouds(t);
        if (!_gpu) return; // steckt dann schon im Bild von Splat
        using var paint = new SKPaint();
        canvas.DrawImage(_nebula, new SKRect(0, 0, width, height), new SKSamplingOptions(SKCubicResampler.Mitchell), paint);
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
        if (fade <= 0) return;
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
            var angle = i * MathF.Tau / slots + t * 0.16f + (1 - e) * 4;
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
            foreach (var c in _covers) c.Image.Dispose();
            _covers.Clear();
        }
    }
}
