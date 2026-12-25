using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using SkiaSharp;

namespace Gameview;

public enum Mood { Calm, Happy, Wow, Focus, Dizzy, Sleepy }

/// <summary>
/// Funke: das kleine Wesen aus Licht, das man am Anfang weckt und das einen durch die Einführung begleitet.
/// Hängt an einer Feder, dadurch wirkt jede Bewegung lebendig. Eine Einheit ist die halbe Bildhöhe, die Mitte ist der Nullpunkt.
/// </summary>
public sealed class Funke
{
    private struct Ember { public float X, Y, Vx, Vy, At, Life; }

    /// <summary>Wohin Funke will. Dort kommt er federnd an.</summary>
    public (double X, double Y) Goal { get; set; }
    public bool Shown { get; set; }
    /// <summary>1 ist normal groß.</summary>
    public double Size { get; set; } = 1;
    public Mood Mood { get; set; }
    /// <summary>Wohin er schaut, null folgt der Bewegung.</summary>
    public (double X, double Y)? Look { get; set; }
    public SKColor Coat { get; set; } = Warm;
    /// <summary>Folgt ohne Federn, etwa auf dem Pfeil oder unter dem Finger.</summary>
    public bool Tight { get; set; }
    /// <summary>Fahrtwind von vorn, zieht Flamme und Schweif lang.</summary>
    public (double X, double Y) Wind { get; set; }

    public static readonly SKColor Warm = new(255, 158, 58);

    public double X => _x;
    public double Y => _y;
    /// <summary>Wie weit er zu sehen ist, 0 bis 1.</summary>
    public double Presence => _show;

    private float _x, _y, _vx, _vy, _show, _size = 1, _squash, _squashV, _tipX, _tipY = -1, _lookX, _lookY, _open = 1, _blinkAt = 2, _emitted, _turn;
    private float _r = Warm.Red, _g = Warm.Green, _b = Warm.Blue;
    private readonly (float X, float Y, float At)[] _path = new (float, float, float)[48];
    private int _next;
    private readonly List<Ember> _embers = [];
    private readonly Random _random = new(11);

    /// <summary>Sofort an eine Stelle setzen.</summary>
    public void Place(double x, double y)
    {
        Goal = (x, y);
        (_x, _y, _vx, _vy) = ((float)x, (float)y, 0, 0);
        for (var i = 0; i < _path.Length; i++) _path[i] = (_x, _y, -10);
    }

    /// <summary>Anstoß, danach federt er zurück.</summary>
    public void Push(double x, double y) { _vx += (float)x; _vy += (float)y; }
    /// <summary>Zusammendrücken wie Knete, positiv macht breit.</summary>
    public void Squash(double power) => _squashV += (float)power * 14;
    /// <summary>Einmal um sich selbst.</summary>
    public void Spin() => _turn = MathF.Tau;

    internal void Step(float t, float dt)
    {
        var (gx, gy) = ((float)Goal.X, (float)Goal.Y);
        if (!Tight) { gx += 0.014f * MathF.Sin(t * 1.3f); gy += 0.018f * MathF.Sin(t * 2.1f); }
        if (Mood == Mood.Dizzy) gx += 0.03f * MathF.Sin(t * 7);
        var (stiff, drag) = Tight ? (900f, 52f) : (62f, 10.5f);
        // Kleine Schritte, sonst schaukelt sich die Feder bei Rucklern auf
        var steps = Math.Max(1, (int)MathF.Ceiling(dt / 0.008f));
        for (var i = 0; i < steps; i++)
        {
            var h = dt / steps;
            _vx += ((gx - _x) * stiff - _vx * drag) * h;
            _vy += ((gy - _y) * stiff - _vy * drag) * h;
            _x += _vx * h; _y += _vy * h;
            _squashV += (-_squash * 260 - _squashV * 13) * h;
            _squash += _squashV * h;
        }
        _squash = Math.Clamp(_squash, -0.45f, 0.45f);
        _show += ((Shown ? 1 : 0) - _show) * Math.Min(1, dt * 7);
        _size += ((float)Size - _size) * Math.Min(1, dt * 6);
        _turn = Math.Max(0, _turn - dt * 9);
        var c = Coat;
        var follow = Math.Min(1, dt * 4);
        _r += (c.Red - _r) * follow; _g += (c.Green - _g) * follow; _b += (c.Blue - _b) * follow;

        // Die Flamme weht gegen die Bewegung, in Ruhe steht sie nach oben
        float wx = _vx + (float)Wind.X, wy = _vy + (float)Wind.Y, speed = MathF.Sqrt(wx * wx + wy * wy);
        var blown = Math.Clamp(speed / 1.4f, 0, 1);
        float tx = -wx / Math.Max(speed, 0.001f) * blown + 0.12f * MathF.Sin(t * 5.3f), ty = -(1 - blown) - wy / Math.Max(speed, 0.001f) * blown;
        _tipX += (tx - _tipX) * Math.Min(1, dt * 11); _tipY += (ty - _tipY) * Math.Min(1, dt * 11);

        var look = Look is { } l ? ((float)l.X - _x, (float)l.Y - _y) : (_vx * 0.7f, _vy * 0.7f);
        var far = Math.Max(1, MathF.Sqrt(look.Item1 * look.Item1 + look.Item2 * look.Item2) / 0.8f);
        _lookX += (look.Item1 / 0.8f / far - _lookX) * Math.Min(1, dt * 10);
        _lookY += (look.Item2 / 0.8f / far - _lookY) * Math.Min(1, dt * 10);

        if (t > _blinkAt + 0.16f) _blinkAt = t + 1.4f + 3.6f * _random.NextSingle();
        var shut = Mood == Mood.Sleepy || t > _blinkAt;
        _open += ((shut ? 0 : 1) - _open) * Math.Min(1, dt * 30);

        _path[_next] = (_x, _y, t);
        _next = (_next + 1) % _path.Length;
        _embers.RemoveAll(e => t - e.At > e.Life);
        _emitted += dt * (2.5f + 26 * Math.Min(1.6f, speed)) * _show;
        for (; _emitted >= 1; _emitted--)
        {
            if (_embers.Count >= 90) continue;
            float a = _random.NextSingle() * MathF.Tau, r = 0.05f * _size * _random.NextSingle();
            _embers.Add(new Ember
            {
                X = _x + MathF.Cos(a) * r, Y = _y + MathF.Sin(a) * r, At = t, Life = 0.5f + 0.9f * _random.NextSingle(),
                Vx = -(float)Wind.X * 0.5f + _vx * 0.18f + (_random.NextSingle() - 0.5f) * 0.16f, Vy = -(float)Wind.Y * 0.5f + _vy * 0.18f + (_random.NextSingle() - 0.7f) * 0.14f
            });
        }
    }

    private static byte Byte(float v) => (byte)Math.Clamp(v * 255, 0, 255);
    private static SKColor Mix(SKColor a, SKColor b, float k) => new((byte)(a.Red + (b.Red - a.Red) * k), (byte)(a.Green + (b.Green - a.Green) * k), (byte)(a.Blue + (b.Blue - a.Blue) * k));

    /// <param name="unit">Bildpunkte je Einheit, der Nullpunkt der Fläche ist die Bildmitte.</param>
    internal void Draw(SKCanvas canvas, float unit, float t)
    {
        if (_show < 0.01f) return;
        var coat = new SKColor((byte)_r, (byte)_g, (byte)_b);
        var radius = 0.066f * _size * unit * (_show + 0.35f * MathF.Sin(_show * MathF.PI));
        if (radius < 0.5f) return;
        var (x, y) = (_x * unit, _y * unit);

        // Schweif: wird nach hinten schmaler und kühler
        using (var line = new SKPaint())
        {
            line.IsAntialias = true;
            line.Style = SKPaintStyle.Stroke;
            line.StrokeCap = SKStrokeCap.Round;
            line.BlendMode = SKBlendMode.Plus;
            var cold = Mix(coat, new SKColor(150, 70, 255), 0.65f);
            for (var i = 1; i < _path.Length; i++)
            {
                var (a, b) = (_path[(_next + i - 1) % _path.Length], _path[(_next + i) % _path.Length]);
                var age = (t - a.At) / 0.6f;
                if (age is >= 1 or < 0) continue;
                line.StrokeWidth = radius * 1.7f * (1 - age);
                line.Color = Mix(coat, cold, age).WithAlpha(Byte(0.22f * (1 - age) * _show));
                canvas.DrawLine(a.X * unit, a.Y * unit, b.X * unit, b.Y * unit, line);
                line.StrokeWidth *= 0.35f;
                line.Color = Mix(new SKColor(255, 244, 220), coat, age).WithAlpha(Byte(0.5f * (1 - age) * _show));
                canvas.DrawLine(a.X * unit, a.Y * unit, b.X * unit, b.Y * unit, line);
            }
        }
        using (var aura = new SKPaint())
        {
            aura.BlendMode = SKBlendMode.Plus;
            var glow = radius * (3.7f + 0.25f * MathF.Sin(t * 3.1f));
            aura.Shader = SKShader.CreateRadialGradient(new SKPoint(x, y), glow, [coat.WithAlpha(Byte(0.55f * _show)), coat.WithAlpha(Byte(0.16f * _show)), coat.WithAlpha(0)], [0.1f, 0.42f, 1], SKShaderTileMode.Clamp);
            canvas.DrawCircle(x, y, glow, aura);
        }
        using (var dot = new SKPaint())
        {
            dot.IsAntialias = true;
            dot.BlendMode = SKBlendMode.Plus;
            foreach (var e in _embers)
            {
                var age = t - e.At;
                var left = 1 - age / e.Life;
                if (left is <= 0 or > 1) continue;
                dot.Color = Mix(coat, SKColors.White, 0.5f * left).WithAlpha(Byte(0.85f * left * _show));
                canvas.DrawCircle((e.X + e.Vx * age) * unit, (e.Y + e.Vy * age - 0.02f * age * age) * unit, radius * 0.10f * (0.4f + left), dot);
            }
        }

        canvas.Save();
        canvas.Translate(x, y);
        canvas.Scale(radius);
        var fast = Math.Min(0.30f, MathF.Sqrt(_vx * _vx + _vy * _vy) * 0.10f);
        // Körper mit Flammenspitze, dreht sich mit der Bewegung
        canvas.Save();
        canvas.RotateRadians(MathF.Atan2(_tipX, -_tipY) + _turn);
        canvas.Scale((1 + _squash) * (1 - fast * 0.55f), (1 - _squash) * (1 + fast));
        var tall = 1.62f + 0.10f * MathF.Sin(t * 8.7f) + fast * 1.6f;
        var sway = 0.16f * MathF.Sin(t * 5.1f);
        using (var body = new SKPath())
        {
            body.MoveTo(sway, -tall);
            body.CubicTo(0.16f + sway * 0.5f, -1.12f, 1, -0.78f, 1, 0.04f);
            body.CubicTo(1, 0.60f, 0.56f, 1, 0, 1);
            body.CubicTo(-0.56f, 1, -1, 0.60f, -1, 0.04f);
            body.CubicTo(-1, -0.62f, -0.36f + sway * 0.5f, -0.86f, sway, -tall);
            body.Close();
            using var skin = new SKPaint();
            skin.IsAntialias = true;
            var deep = Mix(coat, new SKColor(120, 10, 60), 0.30f);
            skin.Shader = SKShader.CreateRadialGradient(new SKPoint(0, 0.18f), 1.75f, [new SKColor(255, 252, 238), Mix(coat, new SKColor(255, 240, 190), 0.72f), coat, deep], [0, 0.42f, 0.70f, 1], SKShaderTileMode.Clamp);
            canvas.DrawPath(body, skin);
            // Heller Saum, damit er sich von jeder Welt abhebt
            using var rim = new SKPaint();
            rim.IsAntialias = true;
            rim.Style = SKPaintStyle.Stroke;
            rim.StrokeWidth = 0.07f;
            rim.Color = new SKColor(255, 250, 235, 150);
            canvas.DrawPath(body, rim);
        }
        canvas.Restore();
        if (_turn < 0.4f || _turn > MathF.Tau - 0.4f) Face(canvas, t);
        canvas.Restore();

        // Zwei Fünkchen, die ihn umkreisen
        using var spark = new SKPaint();
        spark.IsAntialias = true;
        spark.BlendMode = SKBlendMode.Plus;
        for (var i = 0; i < 2; i++)
            for (var k = 0; k < 5; k++)
            {
                var angle = (t - k * 0.035f) * (2.3f + i * 0.7f) + i * 2.6f;
                var (s, c) = MathF.SinCos(angle);
                var tilt = i == 0 ? 0.5f : -0.6f;
                float ox = c * 1.75f, oy = s * 0.55f;
                spark.Color = Mix(coat, SKColors.White, 0.6f).WithAlpha(Byte(_show * (0.9f - k * 0.18f) * (0.65f + 0.35f * s)));
                canvas.DrawCircle(x + (ox * MathF.Cos(tilt) - oy * MathF.Sin(tilt)) * radius, y + (ox * MathF.Sin(tilt) + oy * MathF.Cos(tilt)) * radius, radius * (0.11f - k * 0.015f), spark);
            }
    }

    private void Face(SKCanvas canvas, float t)
    {
        var ink = new SKColor(58, 24, 50);
        using var fill = new SKPaint();
        fill.IsAntialias = true;
        using var line = new SKPaint();
        line.IsAntialias = true;
        line.Style = SKPaintStyle.Stroke;
        line.StrokeCap = SKStrokeCap.Round;
        line.StrokeWidth = 0.10f;
        line.Color = ink;
        float cx = _lookX * 0.24f, cy = 0.10f + _lookY * 0.20f + _squash * 0.15f;
        foreach (var side in (ReadOnlySpan<int>)[-1, 1])
        {
            // Was zur Seite schaut, wird perspektivisch schmaler
            var narrow = 1 - 0.22f * Math.Max(0, side * _lookX);
            var ex = cx + side * 0.34f * (1 - 0.08f * Math.Abs(_lookX));
            var (w, h) = Mood switch { Mood.Wow => (0.185f, 0.30f), Mood.Focus => (0.15f, 0.19f), _ => (0.15f, 0.255f) };
            if (Mood == Mood.Happy)
            {
                using var arc = new SKPath();
                arc.AddArc(new SKRect(ex - 0.17f, cy - 0.13f, ex + 0.17f, cy + 0.21f), 195, 150);
                line.StrokeWidth = 0.115f;
                canvas.DrawPath(arc, line);
                fill.Color = new SKColor(255, 96, 96, 95);
                canvas.DrawOval(ex + side * 0.20f, cy + 0.30f, 0.15f, 0.09f, fill);
                continue;
            }
            if (Mood == Mood.Dizzy)
            {
                line.StrokeWidth = 0.065f;
                using var swirl = new SKPath();
                for (var i = 0; i <= 22; i++)
                {
                    var (s, c) = MathF.SinCos(i * 0.52f + t * 7 * side);
                    var r = 0.018f + i * 0.0095f;
                    if (i == 0) swirl.MoveTo(ex + c * r, cy + s * r); else swirl.LineTo(ex + c * r, cy + s * r);
                }
                canvas.DrawPath(swirl, line);
                continue;
            }
            h *= Math.Max(0.12f, _open);
            fill.Color = ink;
            canvas.Save();
            canvas.Translate(ex, cy);
            if (Mood == Mood.Focus) canvas.RotateDegrees(side * 14);
            canvas.DrawRoundRect(new SKRect(-w * narrow, -h, w * narrow, h), w * narrow, Math.Min(w, h), fill);
            if (_open > 0.5f)
            {
                fill.Color = SKColors.White;
                canvas.DrawCircle(-0.045f, -h * 0.42f, 0.058f, fill);
                fill.Color = SKColors.White.WithAlpha(150);
                canvas.DrawCircle(0.05f, h * 0.38f, 0.03f, fill);
            }
            if (Mood == Mood.Focus)
            {
                line.StrokeWidth = 0.08f;
                canvas.DrawLine(-0.17f, -h - 0.10f, 0.17f, -h - 0.10f, line);
            }
            canvas.Restore();
        }
        var my = cy + 0.40f;
        switch (Mood)
        {
            case Mood.Happy:
            {
                using var mouth = new SKPath();
                mouth.AddArc(new SKRect(cx - 0.19f, my - 0.20f, cx + 0.19f, my + 0.20f), 0, 180);
                mouth.Close();
                fill.Color = ink;
                canvas.DrawPath(mouth, fill);
                fill.Color = new SKColor(255, 110, 110);
                canvas.Save();
                canvas.ClipPath(mouth, SKClipOperation.Intersect, true);
                canvas.DrawCircle(cx, my + 0.19f, 0.12f, fill);
                canvas.Restore();
                break;
            }
            case Mood.Wow:
                fill.Color = ink;
                canvas.DrawOval(cx, my + 0.05f, 0.085f, 0.115f, fill);
                break;
            case Mood.Dizzy:
            {
                using var wave = new SKPath();
                wave.MoveTo(cx - 0.18f, my + 0.02f);
                wave.CubicTo(cx - 0.08f, my - 0.12f, cx - 0.02f, my + 0.14f, cx + 0.18f, my);
                line.StrokeWidth = 0.065f;
                canvas.DrawPath(wave, line);
                break;
            }
            default:
            {
                using var smile = new SKPath();
                var wide = Mood == Mood.Focus ? 0.08f : 0.13f;
                smile.AddArc(new SKRect(cx - wide, my - 0.12f, cx + wide, my + 0.07f), 25, 130);
                line.StrokeWidth = 0.065f;
                canvas.DrawPath(smile, line);
                break;
            }
        }
    }
}

/// <summary>Funkes letzter Auftritt: aus dem Lichttunnel in die echte Oberfläche, wo er zum Auswahlrahmen wird.</summary>
public sealed class FunkeArrival : Control
{
    private const double Flight = 1.7;
    private readonly Funke _funke = new() { Shown = true, Mood = Mood.Happy };
    private readonly Func<Rect?> _target;
    private readonly Func<double> _clock;
    private double _start = -1, _last;
    private bool _landed;

    /// <summary>Angekommen, der Rahmen leuchtet auf.</summary>
    public event Action? Landed;
    public event Action? Gone;

    /// <param name="target">Rahmen der Auswahl, in Bildpunkten dieser Fläche.</param>
    public FunkeArrival(Func<Rect?> target, SKColor coat, Func<double>? clock = null)
    {
        var watch = Stopwatch.StartNew();
        (_target, _clock, IsHitTestVisible) = (target, clock ?? (() => watch.Elapsed.TotalSeconds), false);
        _funke.Coat = coat;
        _funke.Place(0, 0);
        AttachedToVisualTree += (_, _) => Loop();
    }

    private void Loop() => TopLevel.GetTopLevel(this)?.RequestAnimationFrame(_ =>
    {
        var now = _clock();
        if (_start < 0) _start = _last = now;
        var (age, dt) = (now - _start, (float)Math.Clamp(now - _last, 0, 0.1));
        _last = now;
        var half = Math.Max(1, Bounds.Height / 2);
        var to = _target() is { } r ? ((r.Center.X - Bounds.Width / 2) / half, (r.Top - half) / half) : (0, 0);
        // Erst groß vor der Kamera, dann im Bogen zur ersten Kachel
        var e = Math.Clamp((age - 0.55) / (Flight - 0.55), 0, 1);
        e = e * e * (3 - 2 * e);
        lock (_funke)
        {
            _funke.Goal = (to.Item1 * e + 0.35 * Math.Sin(e * Math.PI), to.Item2 * e - 0.45 * Math.Sin(e * Math.PI));
            _funke.Size = age < 0.55 ? 2 : 2 - 1.1 * e;
            if (age >= Flight + 0.25) _funke.Shown = false;
            _funke.Step((float)now, dt);
        }
        if (!_landed && age >= Flight + 0.2) { _landed = true; Landed?.Invoke(); }
        if (age > Flight + 1) { Gone?.Invoke(); return; }
        InvalidateVisual();
        Loop();
    });

    public override void Render(DrawingContext context) => context.Custom(new Picture(this, new Rect(Bounds.Size)));

    private sealed class Picture(FunkeArrival owner, Rect bounds) : ICustomDrawOperation
    {
        public Rect Bounds => bounds;
        public bool HitTest(Point p) => false;
        public bool Equals(ICustomDrawOperation? other) => false;
        public void Dispose() { }
        public void Render(ImmediateDrawingContext context)
        {
            if (context.TryGetFeature<ISkiaSharpApiLeaseFeature>() is not { } feature) return;
            using var lease = feature.Lease();
            var canvas = lease.SkCanvas;
            canvas.Save();
            canvas.Translate((float)bounds.Width / 2, (float)bounds.Height / 2);
            lock (owner._funke) owner._funke.Draw(canvas, (float)bounds.Height / 2, (float)owner._last);
            canvas.Restore();
        }
    }
}
