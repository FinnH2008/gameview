using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using SkiaSharp;

namespace Gameview;

/// <summary>Funke außerhalb der Einführung: fliegt eine vorgegebene Bahn.</summary>
public sealed class FunkeSprite : Animated
{
    /// <summary>Ein Augenblick auf der Bahn. Die Mitte ist 0, die halbe Höhe ist 1.</summary>
    public readonly record struct Pose(double X, double Y, double Size = 1, Mood Mood = Mood.Calm, bool Shown = true);

    private readonly Funke _funke = new();
    private readonly Func<double, Pose> _path;
    private double _last = -1;

    protected override int Interval => 15;

    public FunkeSprite(Func<double, Pose> path, SKColor coat)
    {
        (_path, _funke.Coat) = (path, coat);
        var p = path(0);
        _funke.Place(p.X, p.Y);
    }

    protected override void Frame()
    {
        var now = Time;
        if (Ui.Calm && !Steady)
        {
            // Funke schwebt still an seinem Platz
            if (_last >= 0) return;
            var still = _path(now);
            lock (_funke)
            {
                _funke.Place(still.X, still.Y);
                (_funke.Goal, _funke.Size, _funke.Mood, _funke.Shown) = ((still.X, still.Y), still.Size, still.Mood, still.Shown);
                for (var i = 0; i < 60; i++) _funke.Step((float)now, 0.016f);
                _last = now;
            }
            InvalidateVisual();
            return;
        }
        var dt = _last < 0 ? 0.016 : Math.Clamp(now - _last, 0, 0.1);
        _last = now;
        var p = _path(now);
        lock (_funke)
        {
            (_funke.Goal, _funke.Size, _funke.Mood, _funke.Shown) = ((p.X, p.Y), p.Size, p.Mood, p.Shown);
            _funke.Step((float)now, (float)dt);
        }
        if (p.Shown || _funke.Presence > 0.01) InvalidateVisual();
    }

    public override void Render(DrawingContext context) => context.Custom(new Picture(this, new Rect(Bounds.Size)));

    private sealed class Picture(FunkeSprite owner, Rect bounds) : ICustomDrawOperation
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
            lock (owner._funke) owner._funke.Draw(canvas, (float)bounds.Height / 2, (float)Math.Max(0, owner._last));
            canvas.Restore();
        }
    }
}

/// <summary>Das Zeichnen für Startanimation und Spielstart.</summary>
internal static class Paint
{
    public static double Clamp(double v) => Math.Clamp(v, 0, 1);
    /// <summary>Weicher Verlauf von 0 nach 1 zwischen zwei Zeitpunkten.</summary>
    public static double Ease(double t, double from, double to) { var x = Clamp((t - from) / (to - from)); return x * x * (3 - 2 * x); }
    public static double Out(double t, double from, double to) => 1 - Math.Pow(1 - Clamp((t - from) / (to - from)), 3);
    /// <summary>Schwingt über das Ziel hinaus und federt zurück.</summary>
    public static double Spring(double t, double from, double speed = 9, double damp = 5) { var x = t - from; return x <= 0 ? 0 : 1 - Math.Exp(-damp * x) * Math.Cos(speed * x); }
    /// <summary>Fällt und hüpft aus. 1 heißt oben, 0 unten.</summary>
    public static double Bounce(double t, double from, double fall = 0.34)
    {
        var x = (t - from) / fall;
        if (x < 0) return 1;
        if (x < 1) return 1 - x * x;
        var (height, length) = (0.16, 0.8);
        x -= 1;
        for (var i = 0; i < 3; i++)
        {
            if (x < length) { var u = x / length * 2 - 1; return height * (1 - u * u); }
            x -= length;
            (height, length) = (height * 0.25, length * 0.5);
        }
        return 0;
    }

    public static void Glow(DrawingContext g, Color c, double x, double y, double rx, double ry, double strength = 1)
    {
        if (strength <= 0.004) return;
        var a = Decor.Alpha(c, c.A / 255.0 * Math.Min(1, strength));
        g.DrawEllipse(new RadialGradientBrush { GradientStops = { new GradientStop(a, 0), new GradientStop(Decor.Alpha(c, a.A / 255.0 * 0.35), 0.45), new GradientStop(Decor.Alpha(c, 0), 1) } }, null, new Point(x, y), rx, ry);
    }

    public static readonly Geometry Play = Geometry.Parse("M7 4 L20 12 L7 20 Z");

    /// <summary>Das Zeichen: ein großes Cover, dahinter zwei Karten.</summary>
    /// <param name="main">Versatz, Drehung und Deckkraft je Karte, von vorn nach hinten.</param>
    public static void Logo(DrawingContext g, double cx, double cy, double unit, (double X, double Y, double Turn, double Seen) main, (double X, double Y, double Turn, double Seen) middle, (double X, double Y, double Turn, double Seen) last, Color front, Color play, double radius = 0.16)
    {
        void Slab(double w, double h, (double X, double Y, double Turn, double Seen) at, double opacity, bool sign)
        {
            if (at.Seen <= 0.004) return;
            using var move = g.PushTransform(Matrix.CreateRotation(at.Turn) * Matrix.CreateTranslation(cx + at.X * unit, cy + at.Y * unit));
            g.DrawRectangle(Ui.Brush(front, opacity * Clamp(at.Seen)), null, new RoundedRect(new Rect(-w * unit / 2, -h * unit / 2, w * unit, h * unit), w * unit * radius));
            if (!sign) return;
            var s = unit * 74 / 24;
            using var inner = g.PushTransform(Matrix.CreateScale(s, s) * Matrix.CreateTranslation(-12 * s, -12 * s));
            g.DrawGeometry(Ui.Brush(play, Clamp(at.Seen)), null, Play);
        }
        Slab(30, 104, last, 0.4, false);
        Slab(42, 144, middle, 0.7, false);
        Slab(150, 190, main, 1, true);
    }

    private static readonly Dictionary<string, FormattedText> Texts = [];
    public static void Name(DrawingContext g, string text, double cx, double y, double size, Color color, double seen, FontWeight weight)
    {
        if (seen <= 0.004) return;
        var t = new FormattedText(text, System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface(FontFamily.Default, FontStyle.Normal, weight), size, Ui.Brush(color, Clamp(seen)));
        g.DrawText(t, new Point(cx - t.Width / 2, y));
    }
}

/// <summary>Die Startanimation. Jeder Skin setzt das Zeichen auf seine Weise zusammen.</summary>
public sealed class BootFx(Skin skin) : Animated
{
    public const double Length = 2.9;
    /// <summary>Alles gezeigt.</summary>
    public event Action? Done;
    private bool _done;

    protected override void Frame()
    {
        InvalidateVisual();
        if (_done || Time < Length) return;
        _done = true;
        Done?.Invoke();
    }

    private const double Hit = 0.95;
    private readonly (double A, double B, double C)[] _dots = Dots(skin.Id.Length * 17 + 3);
    private static (double, double, double)[] Dots(int seed) { var r = new Random(seed); return Enumerable.Range(0, 130).Select(_ => (r.NextDouble(), r.NextDouble(), r.NextDouble())).ToArray(); }

    public static SKColor Coat(Skin skin) => skin.Id switch { "xbox" => new(120, 230, 90), "ps5" => new(130, 170, 255), "ps4" => new(90, 190, 255), "switch" => new(255, 200, 60), _ => Funke.Warm };

    /// <summary>Funke schießt herein, entzündet das Zeichen und setzt sich obendrauf.</summary>
    public static FunkeSprite.Pose Flight(double t)
    {
        if (t < Hit) { var e = Paint.Ease(t, 0.05, Hit); return new(-1.5 + 1.5 * e, 0.55 - 0.55 * e - 0.5 * Math.Sin(e * Math.PI), 1.5 - 0.6 * e, Mood.Focus); }
        if (t < Hit + 0.35) return new(0, -0.55, 0.75, Mood.Wow);
        return new(-0.11, -0.316, 0.8, Mood.Happy);
    }

    public override void Render(DrawingContext g)
    {
        double w = Bounds.Width, h = Bounds.Height, t = Time, cx = w / 2, cy = h / 2 - 20, u = h / 1080, big = u * 1.35;
        if (w < 2) return;
        var deep = Decor.Mix(skin.Boot, Colors.Black, 0.72);
        g.FillRectangle(new RadialGradientBrush { RadiusX = new RelativeScalar(0.8, RelativeUnit.Relative), RadiusY = new RelativeScalar(0.9, RelativeUnit.Relative), GradientStops = { new GradientStop(Decor.Mix(deep, skin.Boot, Paint.Ease(t, 0, Hit + 0.3)), 0), new GradientStop(deep, 1) } }, new Rect(0, 0, w, h));
        // Wo die Karten am Ende stehen
        const double xm = -44, xi = 66, xl = 114;
        var name = Paint.Ease(t, Hit + 0.45, Hit + 0.9);
        var flash = t < Hit ? 0 : Math.Exp(-(t - Hit) * 5);
        switch (skin.Id)
        {
            case "xbox":
            {
                // Lichtlinien laufen zusammen, dann ein Schlag nach außen
                foreach (var (a, b, c) in _dots.Take(70))
                {
                    var angle = a * Math.Tau;
                    var p = Paint.Clamp((t - b * 0.35) / (Hit - b * 0.35));
                    if (p is <= 0 or >= 1) continue;
                    var (from, to) = (1100 * u * (1 - p * p), 1100 * u * (1 - Math.Pow(Math.Max(0, p - 0.10 - 0.1 * c), 2)));
                    var dir = new Point(Math.Cos(angle), Math.Sin(angle));
                    g.DrawLine(new Pen(Ui.Brush(Color.Parse(c > 0.7 ? "#E8FFE8" : "#4CE05A"), 0.15 + 0.6 * p), (1.5 + 3 * c) * u, null, PenLineCap.Round), new Point(cx, cy) + dir * from, new Point(cx, cy) + dir * to);
                }
                for (var i = 0; i < 3; i++)
                {
                    var r = Paint.Out(t, Hit + i * 0.09, Hit + 1.2 + i * 0.1);
                    if (r is > 0 and < 1) g.DrawRectangle(null, new Pen(Ui.Brush(Color.Parse("#6BF07A"), 0.7 * (1 - r)), (10 - 8 * r) * u), new RoundedRect(new Rect(cx - 900 * r * u, cy - 900 * r * u, 1800 * r * u, 1800 * r * u), 220 * r * u + 40));
                }
                Paint.Glow(g, Color.Parse("#5CF06A"), cx, cy, 620 * u, 520 * u, 0.45 * Paint.Ease(t, 0.3, Hit) + 0.5 * flash);
                var s = Paint.Spring(t, Hit, 10, 6);
                Paint.Logo(g, cx, cy, big * (0.55 + 0.45 * s), (xm * s, 0, 0, t > Hit ? 1 : 0), (xi * Paint.Spring(t, Hit + 0.10, 10, 6), 0, 0, Paint.Clamp((t - Hit - 0.1) * 8)), (xl * Paint.Spring(t, Hit + 0.18, 10, 6), 0, 0, Paint.Clamp((t - Hit - 0.18) * 8)), Colors.White, skin.Boot, 0.10);
                break;
            }
            case "ps5":
            {
                // Sternenstaub sammelt sich zu einem Ring und wird zum Zeichen
                Paint.Glow(g, Color.Parse("#4A6CFF"), cx - 260 * u, cy + 120 * u, 700 * u, 460 * u, 0.5 * Paint.Ease(t, 0, 1));
                Paint.Glow(g, Color.Parse("#B45CFF"), cx + 300 * u, cy - 140 * u, 620 * u, 420 * u, 0.4 * Paint.Ease(t, 0.2, 1.2));
                foreach (var (a, b, c) in _dots)
                {
                    var p = Paint.Ease(t, b * 0.25, Hit + 0.15 * b);
                    var away = Paint.Ease(t, Hit + 0.15 * b, Hit + 1.3);
                    var angle = a * Math.Tau + 2.6 * p + 0.5 * away;
                    var r = ((1 - p) * (500 + 700 * c) + p * (300 + 20 * c) + away * (160 + 520 * b)) * u;
                    var seen = p * (1 - 0.85 * away);
                    g.DrawEllipse(Ui.Brush(Colors.White, seen * (0.35 + 0.65 * c)), null, new Point(cx + Math.Cos(angle) * r, cy + Math.Sin(angle) * r * 0.92), (1.2 + 2.6 * c) * u, (1.2 + 2.6 * c) * u);
                }
                Paint.Glow(g, Colors.White, cx, cy, 420 * u, 420 * u, 0.55 * flash);
                double M(double at) => Paint.Ease(t, Hit + at, Hit + at + 0.6);
                Paint.Logo(g, cx, cy, big * (1.12 - 0.12 * M(0)), (xm * M(0), 0, 0, M(-0.05)), (xi * M(0.12), 0, 0, M(0.12)), (xl * M(0.22), 0, 0, M(0.22)), Colors.White, skin.Boot, 0.22);
                break;
            }
            case "ps4":
            {
                // Bänder aus Licht rollen herein und tragen das Zeichen
                for (var i = 0; i < 7; i++)
                {
                    var shape = new StreamGeometry();
                    var into = Paint.Out(t, 0.04 * i, 0.9 + 0.05 * i);
                    using (var s = shape.Open())
                    {
                        for (var x = 0.0; x <= w * into + 40; x += 40)
                        {
                            var y = cy + (170 + 26 * i) * u + Math.Sin(x / w * (4.2 + 0.5 * i) + t * 1.5 + i * 0.8) * (120 - 10 * i) * u * (1.4 - 0.4 * into);
                            if (x == 0) s.BeginFigure(new Point(0, y), false); else s.LineTo(new Point(x, y));
                        }
                    }
                    g.DrawGeometry(null, new Pen(Ui.Brush(Color.Parse("#BFE0FF"), 0.10), 22 * u), shape);
                    g.DrawGeometry(null, new Pen(Ui.Brush(Colors.White, 0.28 + 0.07 * i), 1.8 * u), shape);
                }
                Paint.Glow(g, Color.Parse("#8CCBFF"), cx, cy, 560 * u, 420 * u, 0.35 * Paint.Ease(t, 0.5, Hit) + 0.4 * flash);
                double L(double at) => Paint.Out(t, Hit + at, Hit + at + 0.55);
                Paint.Logo(g, cx, cy, big, (xm + 260 * (1 - L(-0.1)), 0, 0, L(-0.1)), (xi + 320 * (1 - L(0.05)), 0, 0, L(0.05)), (xl + 380 * (1 - L(0.15)), 0, 0, L(0.15)), Colors.White, skin.Boot, 0.03);
                break;
            }
            case "switch":
            {
                // Zwei Hälften rasten ein, dann hüpft alles
                var clack = Paint.Clamp(t / Hit);
                var gap = Math.Pow(1 - clack, 2.2) * 1100;
                var jolt = t < Hit ? 0 : Math.Exp(-(t - Hit) * 9) * Math.Sin((t - Hit) * 46) * 14;
                foreach (var (i, (a, b, c)) in _dots.Take(46).Index())
                {
                    if (t < Hit) break;
                    var age = t - Hit;
                    var angle = a * Math.Tau;
                    var r = (1 - Math.Exp(-age * 3.4)) * (260 + 620 * b);
                    var at = new Point(cx + Math.Cos(angle) * r * u, cy + (Math.Sin(angle) * r * 0.8 + 260 * age * age) * u);
                    var size = (14 + 22 * c) * u;
                    var brush = Ui.Brush(Color.Parse(new[] { "#FFFFFF", "#FFD23F", "#35C9E8", "#FF8A5C" }[i % 4]), Math.Max(0, 1 - age * 0.55));
                    using (g.PushTransform(Matrix.CreateRotation(angle + age * (3 - 6 * c)) * Matrix.CreateTranslation(at.X, at.Y)))
                        if (i % 2 == 0) g.DrawEllipse(brush, null, default, size / 2, size / 2); else g.DrawRectangle(brush, null, new RoundedRect(new Rect(-size / 2, -size / 2, size, size), size * 0.2));
                }
                var jump = t < Hit ? 0 : -46 * Math.Abs(Math.Sin((t - Hit) * 7.5)) * Math.Exp(-(t - Hit) * 3.2);
                Paint.Logo(g, cx, cy, big, (xm - gap, jolt + jump, 0, 1), (xi + gap, jolt + jump, 0, 1), (xl + gap * 1.15, jolt + jump * 0.8, 0, 1), Colors.White, skin.Boot, 0.2);
                break;
            }
            default:
            {
                // Ein Strich wird zu dreien, der erste geht auf. Dann öffnet sich der Name.
                g.FillRectangle(Ui.Brush(Blick.Ink), new Rect(0, 0, w, h));
                var (grow, part, wide) = (Paint.Out(t, 0.05, 0.5), Paint.Ease(t, 0.42, Hit), Paint.Out(t, Hit, Hit + 0.75));
                void Slit(double x, double width, double height, double seen)
                {
                    var (sw, sh) = (3 + (width * big - 3) * wide, h * grow + (height * big - h * grow) * part);
                    g.FillRectangle(Ui.Brush(Blick.Bone, seen), new Rect(cx + x * big * part - sw / 2, cy - sh / 2, sw, sh));
                }
                Slit(xl, 30, 104, part > 0 ? 0.4 : 0);
                Slit(xi, 42, 144, part > 0 ? 0.7 : 0);
                Slit(xm, 150, 190, 1);
                var s = big * 74 / 24;
                using (g.PushClip(new Rect(cx + xm * big - 75 * big * wide, 0, 150 * big * wide, h)))
                using (g.PushTransform(Matrix.CreateScale(s, s) * Matrix.CreateTranslation(cx + xm * big - 12 * s, cy - 12 * s)))
                    g.DrawGeometry(Ui.Brush(Blick.Ink), null, Paint.Play);
                var open = Paint.Out(t, Hit + 0.25, Hit + 1.15);
                var word = Blick.Set("Gameview", (int)Math.Round(open * Blick.Steps), 92 * u, Ui.Brush(Blick.Bone, Paint.Ease(t, Hit + 0.2, Hit + 0.5)));
                g.DrawText(word, new Point(cx - word.Width / 2, cy + 205 * u));
                return;
            }
        }
        Paint.Name(g, "Gameview", cx, cy + 215 * u + 18 * u * (1 - name), 64 * u, Colors.White, name, skin.TitleWeight);
    }
}

/// <summary>Bewegtes Licht um das Cover, während ein Spiel startet.</summary>
public sealed class LaunchFx(Skin skin, Color color) : Animated
{
    protected override int Interval => 24;
    protected override double Rest => 1.3;
    protected override void Frame() { if (!Ui.Calm) InvalidateVisual(); }

    public override void Render(DrawingContext g)
    {
        double w = Bounds.Width, h = Bounds.Height, t = Time, cx = w / 2, cy = h / 2;
        if (w < 2) return;
        switch (skin.Id)
        {
            case "xbox":
                for (var i = 0; i < 4; i++)
                {
                    var p = (t * 0.45 + i / 4.0) % 1;
                    var half = 215 + 330 * p;
                    g.DrawRectangle(null, new Pen(Ui.Brush(Color.Parse("#3DDC50"), 0.75 * (1 - p) * Math.Min(1, p * 6)), 7 - 5 * p), new RoundedRect(new Rect(cx - half, cy - half, 2 * half, 2 * half), 14 + 40 * p));
                }
                break;
            case "ps5":
                for (var k = 0; k < 3; k++)
                    for (var i = 0; i < 34; i++)
                    {
                        var a = t * (1.5 - 0.25 * k) + k * 2.1 - i * 0.045;
                        var (rx, ry) = (330 + 34 * k, 330 + 34 * k);
                        var fade = Math.Pow(1 - i / 34.0, 2);
                        g.DrawEllipse(Ui.Brush(i == 0 ? Colors.White : Color.Parse("#A9C2FF"), 0.9 * fade), null, new Point(cx + Math.Cos(a) * rx, cy + Math.Sin(a) * ry), 1 + 5 * fade, 1 + 5 * fade);
                    }
                break;
            case "ps4":
            {
                // Eine Linie über den ganzen Schirm, auf der Licht läuft
                g.DrawLine(new Pen(Ui.Brush(Colors.White, 0.35), 2), new Point(0, cy), new Point(w, cy));
                for (var i = 0; i < 2; i++)
                {
                    var x = ((t * 0.42 + i * 0.5) % 1) * (w + 700) - 350;
                    g.DrawRectangle(new LinearGradientBrush { StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(1, 0, RelativeUnit.Relative), GradientStops = { new GradientStop(Color.Parse("#00FFFFFF"), 0), new GradientStop(Colors.White, 0.85), new GradientStop(Color.Parse("#00FFFFFF"), 1) } }, null, new Rect(x - 260, cy - 2, 300, 4));
                    Paint.Glow(g, Color.Parse("#BFE0FF"), x, cy, 90, 40, 0.9);
                }
                break;
            }
            case "switch":
            {
                string[] tones = ["#E0332C", "#12A5C4", "#8A4FC4", "#E08A00", "#3E9B4F"];
                for (var i = 0; i < 5; i++)
                {
                    var jump = Math.Pow(Math.Max(0, Math.Sin(t * 4.4 - i * 0.55)), 1.4) * 38;
                    g.DrawEllipse(Ui.Brush(Colors.Black, 0.10), null, new Point(cx + (i - 2) * 62, cy + 22), 15 - jump * 0.12, 4);
                    g.DrawEllipse(Ui.Brush(Color.Parse(tones[i])), null, new Point(cx + (i - 2) * 62, cy - jump), 16, 16 + (jump < 2 ? -3 : 0));
                }
                break;
            }
            default:
                // Eine Reihe Spalten, durch die eine Welle läuft
                var pitch = w / 48;
                for (var i = 0; i < 48; i++)
                {
                    var open = Math.Pow(0.5 + 0.5 * Math.Sin(i * 0.26 - t * 3.4), 4);
                    var width = 2 + (pitch - 4) * open;
                    g.FillRectangle(Ui.Brush(Blick.Bone, 0.4 + 0.6 * open), new Rect(i * pitch + (pitch - width) / 2, 0, width, h));
                }
                break;
        }
    }
}
