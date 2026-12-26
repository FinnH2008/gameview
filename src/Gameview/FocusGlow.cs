using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.VisualTree;

namespace Gameview;

/// <summary>Der Auswahlrahmen: ein einziges Licht, das von Element zu Element gleitet, in jedem Skin anders gezeichnet.</summary>
public sealed class FocusGlow(Func<Skin> skin, Func<NavItem?> current) : Animated
{
    private Rect? _rect;
    private double _radius, _moved, _pressed = -10, _before;
    private NavItem? _item;

    /// <summary>Wo der Rahmen gerade ist, null wenn er nicht zu sehen ist.</summary>
    internal Rect? Shown => _rect;

    /// <summary>Kurzer Ausschlag beim Bestätigen.</summary>
    public void Press() => _pressed = Ui.Calm ? -10 : Time;

    protected override void Frame()
    {
        var target = Target(out var radius);
        var before = _rect;
        var now = Time;
        var dt = Math.Clamp(now - _before, 0, 0.1);
        _before = now;
        if (current() != _item) (_item, _moved) = (current(), now);
        if (target is not { } to) _rect = null;
        else if (_rect is not { } from) (_rect, _radius) = (to, radius);
        else
        {
            var k = Ui.Calm ? 1 : 1 - Math.Exp(-dt * 20);
            double Lerp(double a, double b) => Math.Abs(b - a) < 0.4 ? b : a + (b - a) * k;
            _rect = new Rect(Lerp(from.X, to.X), Lerp(from.Y, to.Y), Lerp(from.Width, to.Width), Lerp(from.Height, to.Height));
            _radius = Lerp(_radius, radius);
        }
        // Beim Gleiten jedes Bild, im Stillstand reichen rund 30 für das Atmen
        var moving = _rect != before || now - _pressed < 0.4;
        if (!moving && (Ui.Calm || now - _drawn < 0.03)) return;
        _drawn = now;
        InvalidateVisual();
    }

    private double _drawn;

    private Rect? Target(out double radius)
    {
        radius = 0;
        if (current() is not { IsEffectivelyVisible: true } item || item.FindAncestorOfType<MainView>() is null) return null;
        if (item.TranslatePoint(default, this) is not { } a || item.TranslatePoint(new Point(item.Bounds.Width, item.Bounds.Height), this) is not { } b) return null;
        var rect = new Rect(a, b);
        // Was aus einer Liste hinausgerollt ist, bekommt auch keinen Rahmen
        foreach (var scroll in item.GetVisualAncestors().OfType<ScrollViewer>())
            if (scroll.TranslatePoint(default, this) is { } s) rect = rect.Intersect(new Rect(s, scroll.Bounds.Size).Inflate(6));
        radius = item.CornerRadius.TopLeft;
        return rect.Width < 8 || rect.Height < 8 ? null : rect;
    }

    public override void Render(DrawingContext g)
    {
        if (_rect is not { } r) return;
        var s = skin();
        var t = Time;
        var since = Ui.Calm ? 9 : t - _moved;
        var breathe = Ui.Calm ? 0.5 : 0.5 + 0.5 * Math.Sin(since * 3.4);

        void Line(double grow, double width, IBrush brush, IDashStyle? dash = null)
        {
            var box = r.Inflate(grow);
            var radius = _radius <= 0 ? 0 : Math.Max(0, Math.Min(_radius + grow, Math.Min(box.Width, box.Height) / 2));
            g.DrawRectangle(null, new Pen(brush, width, dash, PenLineCap.Round), new RoundedRect(box, radius));
        }

        switch (s.Id)
        {
            case "xbox":
                for (var i = 1; i <= 5; i++) Line(i * 2.5, 3, Ui.Brush(Color.Parse("#3DDC50"), (0.20 + 0.10 * breathe) * (1 - i / 6.0)));
                Line(-1.5, 3, Ui.Brush(s.Ring));
                break;
            case "ps5":
                Line(3, 2, Ui.Brush(Colors.White, 0.85));
                // Ein Lichtstreif läuft um den Rand
                var around = 2 * (r.Width + r.Height) / 4;
                for (var i = 0; i < 3 && !Ui.Calm; i++)
                    Line(3, 4, Ui.Brush(Colors.White, 0.9 - i * 0.28), new DashStyle([Math.Max(2, around * (0.05 + i * 0.05)), Math.Max(4, around * (0.95 - i * 0.05))], -t * around * 0.45));
                for (var i = 1; i <= 4; i++) Line(3 + i * 3, 3, Ui.Brush(Color.Parse("#9DB8FF"), 0.14 * (1 - i / 5.0)));
                break;
            case "ps4":
                for (var i = 1; i <= 7; i++) Line(i * 2.2, 2.5, Ui.Brush(Color.Parse("#BFE0FF"), (0.10 + 0.28 * breathe) * (1 - i / 8.0)));
                Line(-1, 2.5, Ui.Brush(s.Ring));
                break;
            case "switch":
                var angle = t * 2.6;
                var (cos, sin) = (Math.Cos(angle) * 0.5, Math.Sin(angle) * 0.5);
                Line(1, 5.5 + breathe, new LinearGradientBrush
                {
                    StartPoint = new RelativePoint(0.5 - cos, 0.5 - sin, RelativeUnit.Relative), EndPoint = new RelativePoint(0.5 + cos, 0.5 + sin, RelativeUnit.Relative),
                    GradientStops = { new GradientStop(Color.Parse("#12C4E8"), 0), new GradientStop(Color.Parse("#2C53E8"), 0.5), new GradientStop(Color.Parse("#7CF0D8"), 1) }
                });
                break;
            default:
                // Ein Rahmen, der sich aus der Mitte öffnet
                if (current() is { Framed: false }) break;
                var open = 1 - Math.Exp(-since * 11);
                var frame = r.Inflate(6);
                var half = frame.Width / 2 * open;
                var pen = new Pen(Ui.Brush(s.Ring), 3);
                var (left, right) = (frame.Center.X - half, frame.Center.X + half);
                g.DrawLine(pen, new Point(left, frame.Top), new Point(right, frame.Top));
                g.DrawLine(pen, new Point(left, frame.Bottom), new Point(right, frame.Bottom));
                g.DrawLine(pen, new Point(left, frame.Top - 1.5), new Point(left, frame.Bottom + 1.5));
                g.DrawLine(pen, new Point(right, frame.Top - 1.5), new Point(right, frame.Bottom + 1.5));
                break;
        }

        var pressed = t - _pressed;
        if (pressed is >= 0 and < 0.4 && s.Id != "gameview")
        {
            var e = 1 - Math.Pow(1 - pressed / 0.4, 3);
            Line(4 + 22 * e, 4 * (1 - e) + 0.5, Ui.Brush(s.Id == "switch" ? s.Accent : s.Ring, 0.8 * (1 - e)));
        }
    }
}
