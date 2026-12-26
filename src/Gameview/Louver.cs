using Avalonia;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using SkiaSharp;

namespace Gameview;

/// <summary>Mehrere Spalten, die auf Bilder aufgehen. Zwei Spalten können auch zwei Stellen desselben Bilds zeigen.</summary>
internal sealed class Louver : Animated
{
    private sealed class Leaf
    {
        public Pane? Pane;
        public Rect Picture, Slit;
        public Glide Open = new(0);
        public double Wait;
    }

    private readonly List<Leaf> _leaves = [];
    private double _before;
    private bool _moving = true;

    /// <summary>So stark ist das Bild abgedunkelt, damit Schrift darauf lesbar bleibt.</summary>
    public double Dim { get; init; }

    /// <param name="picture">Wo das ganze Bild läge.</param>
    /// <param name="slit">Der Teil davon, der zu sehen ist.</param>
    /// <param name="wait">Sekunden, bis die Spalte aufgeht.</param>
    public void Add(Pane? pane, Rect picture, Rect slit, double wait)
    {
        var leaf = new Leaf { Pane = pane, Picture = picture, Slit = slit, Wait = Ui.Calm ? 0 : wait };
        leaf.Open.To = 1;
        if (pane is not null && _leaves.All(l => l.Pane != pane)) { pane.Changed += () => _moving = true; pane.Want(true, picture.Width > 700); }
        _leaves.Add(leaf);
    }

    protected override void Frame()
    {
        var now = Time;
        var dt = Math.Clamp(now - _before, 0, 0.05);
        _before = now;
        if (!_moving) return;
        _moving = false;
        foreach (var l in _leaves)
        {
            if ((l.Wait -= dt) > 0 || l.Pane is { Small: null }) { _moving = true; continue; }
            _moving |= l.Open.Step(dt, 7);
            if (l.Pane is { Large: not null, Sharp: < 1 } p) { p.Sharp = Ui.Calm ? 1 : Math.Min(1, p.Sharp + dt * 4); _moving = true; }
        }
        InvalidateVisual();
    }

    public override void Render(DrawingContext g)
    {
        var line = Ui.Brush(Blick.Line);
        foreach (var l in _leaves) g.FillRectangle(l.Pane is null ? Ui.Brush(Blick.Coal) : line, l.Pane is null ? l.Slit : new Rect(l.Slit.Center.X - 1, l.Slit.Y, 2, l.Slit.Height));
        var list = new List<(Pane, SKRect, SKRect)>();
        foreach (var l in _leaves)
        {
            var w = l.Slit.Width * Math.Clamp(l.Open.At, 0, 1);
            if (l.Pane is { } pane && w > 0.5) list.Add((pane, Of(l.Picture), Of(new Rect(l.Slit.Center.X - w / 2, l.Slit.Y, w, l.Slit.Height))));
        }
        if (list.Count > 0) g.Custom(new Draw(new Rect(Bounds.Size), list, (float)(1 - Dim)));
    }

    private static SKRect Of(Rect r) => new((float)r.X, (float)r.Y, (float)r.Right, (float)r.Bottom);

    private sealed class Draw(Rect bounds, List<(Pane Pane, SKRect Picture, SKRect Slit)> list, float light) : ICustomDrawOperation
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
            using var shade = new SKPaint { Color = SKColors.Black.WithAlpha((byte)(255 * (1 - light))) };
            foreach (var (pane, picture, slit) in list)
            {
                canvas.Save();
                canvas.ClipRect(slit, SKClipOperation.Intersect, true);
                pane.Draw(canvas, picture, picture.Size, 1, 1);
                if (light < 1) canvas.DrawRect(slit, shade);
                canvas.Restore();
            }
        }
    }
}
