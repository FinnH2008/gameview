using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;

namespace Gameview;

/// <summary>Läuft mit jedem Bild, solange das Element zu sehen ist.</summary>
public abstract class Animated : Control
{
    /// <summary>Eigene Uhr in Millisekunden, nur für Tests.</summary>
    internal static Func<long>? Clock { get; set; }
    private static long Now => Clock?.Invoke() ?? Environment.TickCount64;
    private long _start = Now, _last;
    private int _run;
    /// <summary>Kürzester Abstand zwischen zwei Bildern in Millisekunden.</summary>
    protected virtual int Interval => 0;
    protected double Time => Steady ? _steady : Ui.Calm ? Rest : (Now - _start) / 1000.0;
    /// <summary>Dieser Augenblick steht als Bild, wenn sich nichts bewegen soll.</summary>
    protected virtual double Rest => 7;
    /// <summary>Hakt der Rechner, wartet die Bewegung, statt Teile auszulassen. Für Auftritte, die man ganz sehen soll.</summary>
    public bool Steady { get; init; }
    private double _steady;

    protected Animated() => IsHitTestVisible = false;

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Loop(++_run);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _run++;
        base.OnDetachedFromVisualTree(e);
    }

    private void Loop(int number)
    {
        if (TopLevel.GetTopLevel(this) is not { } top) return;
        top.RequestAnimationFrame(_ =>
        {
            if (number != _run) return;
            var now = Now;
            // Verdeckt, minimiert oder hinter einem Spiel kostet die Bewegung nichts
            var unseen = !IsEffectivelyVisible || top is Window w && (w.WindowState == WindowState.Minimized || !w.IsActive && !w.Topmost);
            if (!unseen && now - _last >= Interval) { if (_last > 0) _steady += Math.Min(0.05, (now - _last) / 1000.0); _last = now; Frame(); }
            Loop(number);
        });
    }

    protected virtual void Frame() => InvalidateVisual();
}

/// <summary>Der lebendige Hintergrund eines Skins. Leise genug, um nicht abzulenken.</summary>
public sealed class Ambient : Animated
{
    private readonly Skin _skin;
    private readonly (double X, double Y, double Speed, double Size, double Phase)[] _dots;
    private readonly Dictionary<Color, IBrush> _glows = [];

    // Ein Spiel soll nebenher alle Leistung bekommen: rund 30 Bilder reichen für sanfte Bewegung
    protected override int Interval => 30;

    // Ohne Grafikkarte wäre Bewegung teuer: dann wird ein Standbild einmal gezeichnet und nur noch kopiert
    private bool? _gpu;
    private RenderTargetBitmap? _still;

    protected override void Frame() { if (_gpu != false && !Ui.Calm) InvalidateVisual(); }

    private sealed class Probe(Rect bounds, Action<bool> found) : ICustomDrawOperation
    {
        public Rect Bounds => bounds;
        public bool HitTest(Point p) => false;
        public bool Equals(ICustomDrawOperation? other) => false;
        public void Dispose() { }
        public void Render(ImmediateDrawingContext context)
        {
            if (context.TryGetFeature<ISkiaSharpApiLeaseFeature>() is not { } feature) return;
            using var lease = feature.Lease();
            found(lease.GrContext is not null);
        }
    }

    public override void Render(DrawingContext g)
    {
        var (w, h) = (Bounds.Width, Bounds.Height);
        if (w < 2 || h < 2) return;
        if (_gpu is null) g.Custom(new Probe(new Rect(0, 0, 1, 1), gpu => _gpu ??= gpu));
        if (_gpu == true) { Paint(g, w, h, Time); return; }
        var size = new PixelSize((int)w / 2, (int)h / 2);
        if (_still?.PixelSize != size)
        {
            _still?.Dispose();
            _still = new RenderTargetBitmap(size);
            using var to = _still.CreateDrawingContext();
            using (to.PushTransform(Matrix.CreateScale(0.5, 0.5))) Paint(to, w, h, 7);
        }
        g.DrawImage(_still, new Rect(0, 0, w, h));
    }

    public Ambient(Skin skin)
    {
        _skin = skin;
        var random = new Random(skin.Id.Length * 31 + 5);
        _dots = Enumerable.Range(0, 70).Select(_ => (random.NextDouble(), random.NextDouble(), 0.3 + random.NextDouble(), random.NextDouble(), random.NextDouble() * Math.Tau)).ToArray();
    }

    private IBrush Glow(Color c)
    {
        if (_glows.TryGetValue(c, out var brush)) return brush;
        return _glows[c] = new RadialGradientBrush
        {
            GradientStops = { new GradientStop(c, 0), new GradientStop(Color.FromArgb((byte)(c.A * 0.35), c.R, c.G, c.B), 0.45), new GradientStop(Color.FromArgb(0, c.R, c.G, c.B), 1) }
        };
    }

    private void Blob(DrawingContext g, Color c, double x, double y, double rx, double ry) => g.DrawEllipse(Glow(c), null, new Point(x, y), rx, ry);

    private static double Wrap(double v) => v - Math.Floor(v);

    private void Paint(DrawingContext g, double w, double h, double t)
    {
        switch (_skin.Id)
        {
            case "xbox":
                // Schräge Lichtbahnen, die langsam wandern
                for (var i = 0; i < 3; i++)
                {
                    var x = w * (0.15 + 0.35 * i + 0.12 * Math.Sin(t * 0.13 + i * 2.1));
                    using (g.PushTransform(Matrix.CreateRotation(-0.5) * Matrix.CreateTranslation(x, h * 0.45)))
                        Blob(g, Color.FromArgb(38, 70, 220, 90), 0, 0, 190 + 40 * i, h * 0.9);
                }
                foreach (var (x, y, speed, size, phase) in _dots.Take(36))
                    g.DrawEllipse(Ui.Brush(Color.Parse("#8CF09A"), 0.07 + 0.10 * (0.5 + 0.5 * Math.Sin(t + phase))), null,
                        new Point(Wrap(x + t * 0.004 * speed) * w, Wrap(y - t * 0.012 * speed) * h), 1.5 + 2 * size, 1.5 + 2 * size);
                break;
            case "ps5":
                Blob(g, Color.FromArgb(46, 90, 130, 255), w * (0.72 + 0.08 * Math.Sin(t * 0.11)), h * 0.2, 640, 420);
                Blob(g, Color.FromArgb(34, 190, 100, 255), w * (0.22 + 0.07 * Math.Cos(t * 0.09)), h * 0.85, 560, 360);
                // Funkelnder Staub, der aufsteigt
                foreach (var (x, y, speed, size, phase) in _dots)
                {
                    var twinkle = Math.Pow(0.5 + 0.5 * Math.Sin(t * speed * 1.4 + phase), 3);
                    var p = new Point((x + 0.012 * Math.Sin(t * 0.3 * speed + phase)) * w, Wrap(y - t * 0.009 * speed) * h);
                    if (size > 0.82) Blob(g, Color.FromArgb((byte)(20 + 90 * twinkle), 200, 220, 255), p.X, p.Y, 14, 14);
                    g.DrawEllipse(Ui.Brush(Colors.White, 0.10 + 0.55 * twinkle), null, p, 0.8 + 1.6 * size, 0.8 + 1.6 * size);
                }
                break;
            case "ps4":
                Waves(g, w, h, t);
                break;
            case "switch":
                // Helle Formen, die sich gemächlich drehen
                var colors = new[] { "#D7263D", "#12A5C4", "#2C53E8", "#E08A00" };
                for (var i = 0; i < 14; i++)
                {
                    var (x, y, speed, size, phase) = _dots[i];
                    var side = 40 + 90 * size;
                    var at = new Point(x * w + 40 * Math.Sin(t * 0.14 * speed + phase), Wrap(y - t * 0.006 * speed) * (h + 200) - 100);
                    var pen = new Pen(Ui.Brush(Color.Parse(colors[i % 4]), 0.13), 7);
                    using (g.PushTransform(Matrix.CreateRotation(t * 0.08 * speed + phase) * Matrix.CreateTranslation(at.X, at.Y)))
                        if (i % 2 == 0) g.DrawEllipse(null, pen, default, side / 2, side / 2);
                        else g.DrawRectangle(null, pen, new RoundedRect(new Rect(-side / 2, -side / 2, side, side), 14));
                }
                break;
            default:
                // Polarlicht und Glühwürmchen
                Blob(g, Color.FromArgb(50, 40, 200, 160), w * (0.3 + 0.15 * Math.Sin(t * 0.12)), h * (0.15 + 0.05 * Math.Cos(t * 0.2)), 700, 260);
                Blob(g, Color.FromArgb(34, 255, 170, 60), w * (0.75 + 0.12 * Math.Cos(t * 0.1)), h * 0.75, 560, 300);
                foreach (var (x, y, speed, size, phase) in _dots.Take(40))
                {
                    var p = new Point(x * w + 60 * Math.Sin(t * 0.21 * speed + phase), y * h + 36 * Math.Sin(t * 0.33 * speed + phase * 2));
                    var lit = Math.Pow(0.5 + 0.5 * Math.Sin(t * speed + phase), 4);
                    if (lit < 0.05) continue;
                    Blob(g, Color.FromArgb((byte)(110 * lit), 255, 190, 90), p.X, p.Y, 16 + 10 * size, 16 + 10 * size);
                    g.DrawEllipse(Ui.Brush(Color.Parse("#FFE0AE"), 0.8 * lit), null, p, 2, 2);
                }
                break;
        }
    }

    private void Waves(DrawingContext g, double w, double h, double t)
    {
        for (var i = 0; i < 4; i++)
        {
            var shape = new StreamGeometry();
            double Height(double x) => h * (0.66 + 0.05 * i) + Math.Sin(x / w * (5 + i) + t * (0.34 + 0.08 * i) + i * 1.9) * (58 - i * 8) + Math.Sin(x / w * 11 - t * 0.5 + i) * 14;
            using (var s = shape.Open())
            {
                s.BeginFigure(new Point(0, h), true);
                for (var x = 0.0; x <= w + 32; x += 32) s.LineTo(new Point(x, Height(x)));
                s.LineTo(new Point(w, h));
                s.EndFigure(true);
            }
            g.DrawGeometry(Ui.Brush(Colors.White, 0.028), new Pen(Ui.Brush(Colors.White, 0.14), 1.6), shape);
        }
        foreach (var (x, y, speed, size, phase) in _dots)
        {
            var px = Wrap(x + t * 0.012 * speed) * w;
            var lit = Math.Pow(0.5 + 0.5 * Math.Sin(t * 2 * speed + phase), 5);
            g.DrawEllipse(Ui.Brush(Colors.White, 0.08 + 0.6 * lit), null, new Point(px, h * (0.62 + 0.3 * y) + Math.Sin(px / w * 6 + t * 0.4) * 30), 1 + 1.6 * size, 1 + 1.6 * size);
        }
    }
}
