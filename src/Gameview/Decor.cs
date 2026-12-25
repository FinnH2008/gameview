using Avalonia;
using Avalonia.Controls.Primitives;
using Avalonia.Animation.Easings;
using Avalonia.Animation;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using Gameview.Core.Library;
using Path = Avalonia.Controls.Shapes.Path;

namespace Gameview;

/// <summary>Je seltener, desto edler. Platin gibt es nur, wenn alles geschafft ist.</summary>
public enum Metal { Bronze, Silver, Gold, Platinum }

/// <summary>Gezeichnete Dinge, aus denen die Menüs der Skins gebaut sind.</summary>
public static class Decor
{
    private static Color C(string s) => Color.Parse(s);

    public static Metal Of(Trophy t) => t.Percent switch { > 0 and < 10 => Metal.Gold, > 0 and < 35 => Metal.Silver, _ => Metal.Bronze };
    public static string Rarity(double percent) => percent switch { < 5 => "Extrem selten", < 10 => "Sehr selten", < 35 => "Selten", < 60 => "Ungewöhnlich", _ => "Häufig" };

    public static Color Tint(Metal m) => m switch { Metal.Gold => C("#F2BE45"), Metal.Silver => C("#C9D3DF"), Metal.Platinum => C("#A9DBFF"), _ => C("#D08A55") };

    public static LinearGradientBrush Fade(Color a, Color b, double x = 0, double y = 1) => new()
    {
        StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(x, y, RelativeUnit.Relative), GradientStops = { new GradientStop(a, 0), new GradientStop(b, 1) }
    };

    public static RadialGradientBrush Glow(Color c, double strength = 1) => new()
    {
        GradientStops = { new GradientStop(Alpha(c, strength), 0), new GradientStop(Alpha(c, strength * 0.35), 0.45), new GradientStop(Alpha(c, 0), 1) }
    };

    /// <summary>Scrollt weich und blendet oben und unten aus, solange dort noch etwas kommt.</summary>
    public static ScrollViewer Rolling(Control content)
    {
        const double edge = 54;
        var scroll = new ScrollViewer
        {
            Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Transitions = [new VectorTransition { Property = ScrollViewer.OffsetProperty, Duration = Ui.Span(220), Easing = new CubicEaseOut() }]
        };
        var (shownTop, shownBottom, shownHeight) = (0.0, 0.0, 0.0);
        scroll.PropertyChanged += (_, e) =>
        {
            if (e.Property != ScrollViewer.OffsetProperty && e.Property != ScrollViewer.ViewportProperty && e.Property != ScrollViewer.ExtentProperty) return;
            var h = scroll.Viewport.Height;
            var top = Math.Clamp(scroll.Offset.Y / edge, 0, 1);
            var bottom = h > 3 * edge ? Math.Clamp((scroll.Extent.Height - h - scroll.Offset.Y) / edge, 0, 1) : 0;
            if (top == shownTop && bottom == shownBottom && h == shownHeight) return;
            (shownTop, shownBottom, shownHeight) = (top, bottom, h);
            if (top + bottom < 0.01) { scroll.OpacityMask = null; return; }
            Color Seen(double hidden) => Alpha(Colors.Black, 1 - hidden);
            scroll.OpacityMask = new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
                GradientStops = { new GradientStop(Seen(top), 0), new GradientStop(Colors.Black, edge / h), new GradientStop(Colors.Black, 1 - edge / h), new GradientStop(Seen(bottom), 1) }
            };
        };
        return scroll;
    }

    /// <summary>Etwas einstellen und weiterreichen.</summary>
    public static T With<T>(this T c, Action<T> change) where T : Control { change(c); return c; }

    public static Color Alpha(Color c, double a) => Color.FromArgb((byte)(255 * Math.Clamp(a, 0, 1)), c.R, c.G, c.B);
    public static Color Mix(Color a, Color b, double t) => Color.FromArgb(255, (byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));

    /// <summary>Fortschritt als Ring, der sich beim Erscheinen füllt.</summary>
    public static Panel Ring(double size, double thick, double share, IBrush brush, IBrush track, Control? inside = null)
    {
        Arc One(IBrush b, double sweep) => new() { Width = size, Height = size, Stroke = b, StrokeThickness = thick, StrokeLineCap = PenLineCap.Round, StartAngle = -90, SweepAngle = sweep };
        var panel = new Panel { Width = size, Height = size, Children = { One(track, 360) } };
        if (share > 0)
        {
            var arc = One(brush, 0);
            panel.Children.Add(arc);
            Later(arc, () => { arc.Transitions = [Ui.Number(Arc.SweepAngleProperty, 900)]; arc.SweepAngle = 360 * Math.Min(1, share); });
        }
        if (inside is not null) panel.Children.Add(inside.At(HorizontalAlignment.Center, VerticalAlignment.Center));
        return panel;
    }

    /// <summary>Balken, der beim Erscheinen bis zu seinem Wert läuft.</summary>
    public static Border Bar(double width, double height, double share, IBrush brush, IBrush track, double? radius = null)
    {
        var r = new CornerRadius(radius ?? height / 2);
        var fill = new Border { Width = 0, Height = height, CornerRadius = r, Background = brush, HorizontalAlignment = HorizontalAlignment.Left };
        Later(fill, () => { fill.Transitions = [Ui.Number(Layoutable.WidthProperty, 900)]; fill.Width = width * Math.Clamp(share, 0, 1); });
        return new Border { Width = width, Height = height, CornerRadius = r, Background = track, Child = fill, HorizontalAlignment = HorizontalAlignment.Left };
    }

    /// <summary>Sobald das Element zu sehen ist, kurz danach etwas tun.</summary>
    private static void Later(Control c, Action action) => c.AttachedToVisualTree += (_, _) => Avalonia.Threading.DispatcherTimer.RunOnce(action, TimeSpan.FromMilliseconds(160));

    /// <summary>Etwas über eine kurze Zeit laufen lassen, von 0 bis 1 und sanft auslaufend.</summary>
    public static void Tween(Control c, double ms, Action<double> step)
    {
        if (Ui.Calm) { step(1); return; }
        step(0);
        var started = false;
        c.AttachedToVisualTree += (_, _) =>
        {
            if (started) return;
            started = true;
            var from = Environment.TickCount64;
            void Next()
            {
                if (TopLevel.GetTopLevel(c) is not { } top) return;
                top.RequestAnimationFrame(_ =>
                {
                    var t = Math.Min(1, (Environment.TickCount64 - from) / ms);
                    step(1 - Math.Pow(1 - t, 3));
                    if (t < 1) Next();
                });
            }
            Next();
        };
    }

    /// <summary>Lichtkegel einer Lampe von oben.</summary>
    public static Control Spot(double width, double height, Color color, double strength) => new Path
    {
        Width = width, Height = height, IsHitTestVisible = false, Stretch = Stretch.Fill, Data = Geometry.Parse("M38 0 H62 L100 100 H0 Z"), Fill = Fade(Alpha(color, strength), Alpha(color, 0))
    };

    private static readonly string[] StickerShapes =
    [
        "M50 2 A48 48 0 1 1 49.9 2 Z", // rund
        "M20 4 H80 A16 16 0 0 1 96 20 V80 A16 16 0 0 1 80 96 H20 A16 16 0 0 1 4 80 V20 A16 16 0 0 1 20 4 Z",
        "M50 1 L61 12 L76 7 L81 21 L96 25 L91 40 L99 52 L88 62 L90 78 L75 80 L67 94 L52 88 L38 96 L29 83 L13 83 L13 68 L1 57 L10 44 L4 29 L18 23 L23 8 L38 12 Z",
        "M50 2 L92 26 V74 L50 98 L8 74 V26 Z",
        "M50 2 C64 12 80 14 94 14 C96 50 84 82 50 98 C16 82 4 50 6 14 C20 14 36 12 50 2 Z"
    ];
    private static readonly string[] StickerColors = ["#E8354B", "#12A5C4", "#F29A1F", "#3E9B4F", "#8A4FC4", "#2C6BE8", "#E0559A"];
    private static readonly string[] Motifs = ["star", "heart", "bolt", "moon", "globe", "trophy", "camera", "music", "home", "search"];

    /// <summary>Aufkleber mit weißem Rand. Ohne Bild bekommt er ein Motiv.</summary>
    public static Panel Sticker(double size, int number, bool won, Control? picture, bool secret)
    {
        var shape = Geometry.Parse(StickerShapes[picture is null ? number % StickerShapes.Length : 1]);
        Path Cut(double s, IBrush? fill, IBrush? line, double width) => new()
        {
            Width = s, Height = s, Stretch = Stretch.Fill, Data = shape, Fill = fill, Stroke = line, StrokeThickness = width, StrokeJoin = PenLineJoin.Round,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
        };
        if (!won)
        {
            var empty = Cut(size * 0.86, Ui.Brush(C("#000000"), 0.045), Ui.Brush(C("#9AA0A6")), 3);
            empty.StrokeDashArray = [3, 3];
            return new Panel { Width = size, Height = size, Children = { empty, secret ? Ui.Icon("lock", size * 0.3, C("#9AA0A6")).At(HorizontalAlignment.Center, VerticalAlignment.Center) : Ui.Text((number + 1).ToString(), size * 0.3, C("#777D84"), FontWeight.SemiBold).At(HorizontalAlignment.Center, VerticalAlignment.Center) } };
        }
        var color = C(StickerColors[number % StickerColors.Length]);
        var shadow = Cut(size * 0.98, Ui.Brush(Colors.Black, 0.22), null, 0);
        shadow.Margin = new Thickness(0, size * 0.05, 0, 0);
        var gloss = Cut(size * 0.80, new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0.1, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(0.7, 1, RelativeUnit.Relative),
            GradientStops = { new GradientStop(Alpha(Colors.White, 0.42), 0), new GradientStop(Alpha(Colors.White, 0.10), 0.44), new GradientStop(Alpha(Colors.White, 0), 0.45) }
        }, null, 0);
        var body = Cut(size * 0.80, Fade(Mix(color, Colors.White, 0.12), Mix(color, Colors.Black, 0.16)), null, 0);
        Control inside = picture is null
            ? Ui.Icon(Motifs[number * 7 % Motifs.Length], size * 0.42, Colors.White).At(HorizontalAlignment.Center, VerticalAlignment.Center)
            : new Border { Width = size * 0.80, Height = size * 0.80, CornerRadius = new CornerRadius(size * 0.13), ClipToBounds = true, Child = picture }.At(HorizontalAlignment.Center, VerticalAlignment.Center);
        return new Panel { Width = size, Height = size, Children = { shadow, Cut(size * 0.96, Brushes.White, null, 0), body, inside, gloss } };
    }

    /// <summary>Kleiner geschliffener Stein, das Zeichen für Seltenes im Xbox-Stil.</summary>
    public static Control Gem(double size, bool rare) => new Viewbox
    {
        Width = size, Height = size, VerticalAlignment = VerticalAlignment.Center,
        Child = new Canvas
        {
            Width = 24, Height = 24, Children =
            {
                new Path { Data = Geometry.Parse("M6 4 H18 L23 10 L12 22 L1 10 Z"), Fill = rare ? Fade(C("#9BF6A6"), C("#1FA83A")) : Fade(C("#C9D2CB"), C("#7C877F")) },
                new Path { Data = Geometry.Parse("M1 10 H23 M6 4 L8.5 10 L12 22 L15.5 10 L18 4 M8.5 10 L12 4 L15.5 10"), Stroke = Ui.Brush(Colors.White, 0.55), StrokeThickness = 0.9 }
            }
        }
    };
}

/// <summary>Ein Pokal aus Metall. Beim Anwählen läuft einmal ein Glanz darüber.</summary>
public sealed class Cup : Control
{
    private static readonly Geometry
        Bowl = Geometry.Parse("M22 10 H78 C78 40 70 58 54 64 H46 C30 58 22 40 22 10 Z"),
        Handles = Geometry.Parse("M23 17 H13 C9 17 7.5 20 8 24 C9.5 37 19 45 31 46 M77 17 H87 C91 17 92.5 20 92 24 C90.5 37 81 45 69 46"),
        Stem = Geometry.Parse("M45 63 H55 L57 80 C58 84 62 86 65 88 H35 C38 86 42 84 43 80 Z"),
        Light = Geometry.Parse("M28 15 C28 34 33 47 40 55 C36 44 35 30 35 15 Z"),
        Star = Geometry.Parse("M50 21 L53.7 29.2 L62.6 30.2 L56 36.2 L57.8 45 L50 40.6 L42.2 45 L44 36.2 L37.4 30.2 L46.3 29.2 Z");
    private readonly IBrush _body, _dark, _plinth;
    private readonly Metal _metal;
    private readonly bool _won, _secret;
    private readonly Color _quiet;
    private double _shine = -1;
    private long _from;

    public Cup(double height, Metal metal, bool won, Color quiet, bool secret = false)
    {
        (Height, Width, _metal, _won, _quiet, _secret) = (height, height * 100 / 114, metal, won, quiet, secret);
        IsHitTestVisible = false;
        var tones = metal switch
        {
            Metal.Gold => ["#7A4A08", "#F7D774", "#FFF8DA", "#E3A827", "#A86A10", "#F2C757", "#7A4A08"],
            Metal.Silver => ["#4C5560", "#D9E1EA", "#FFFFFF", "#A5B0BC", "#6C7785", "#D4DCE4", "#4C5560"],
            Metal.Platinum => ["#3E5A78", "#CFE8FF", "#FFFFFF", "#9CC4E6", "#6D93B8", "#D8F0FF", "#3E5A78"],
            _ => new[] { "#4F2510", "#D98F58", "#FFDCBB", "#B8683A", "#7A3D1C", "#D08A55", "#4F2510" }
        };
        double[] at = [0, 0.16, 0.28, 0.5, 0.72, 0.88, 1];
        var body = new LinearGradientBrush { StartPoint = new RelativePoint(0, 0.4, RelativeUnit.Relative), EndPoint = new RelativePoint(1, 0.6, RelativeUnit.Relative) };
        for (var i = 0; i < 7; i++) body.GradientStops.Add(new GradientStop(Color.Parse(tones[i]), at[i]));
        (_body, _dark, _plinth) = (body, Ui.Brush(Color.Parse(tones[0])), Decor.Fade(Color.Parse("#3A3F47"), Color.Parse("#15181C")));
    }

    public void Shine()
    {
        if (!_won || Ui.Calm) return;
        _from = Environment.TickCount64;
        if (_shine < 0) { _shine = 0; Step(); }
    }

    private void Step()
    {
        if (TopLevel.GetTopLevel(this) is not { } top) { _shine = -1; return; }
        top.RequestAnimationFrame(_ =>
        {
            _shine = (Environment.TickCount64 - _from) / 900.0;
            if (_shine >= 1) _shine = -1;
            InvalidateVisual();
            if (_shine >= 0) Step();
        });
    }

    public override void Render(DrawingContext g)
    {
        var s = Bounds.Height / 114;
        using var scale = g.PushTransform(Matrix.CreateScale(s, s));
        if (!_won)
        {
            var fill = Ui.Brush(_quiet, 0.16);
            var line = new Pen(Ui.Brush(_quiet, 0.45), 1.6);
            g.DrawGeometry(null, new Pen(Ui.Brush(_quiet, 0.22), 5, null, PenLineCap.Round), Handles);
            foreach (var part in new[] { Bowl, Stem }) g.DrawGeometry(fill, line, part);
            g.DrawRectangle(fill, line, new RoundedRect(new Rect(27, 89, 46, 20), 3));
            if (_secret)
            {
                g.DrawRectangle(Ui.Brush(_quiet, 0.7), null, new RoundedRect(new Rect(42, 32, 16, 12), 2));
                g.DrawGeometry(null, new Pen(Ui.Brush(_quiet, 0.7), 2.6), Geometry.Parse("M45 32 V28 A5 5 0 0 1 55 28 V32"));
            }
            return;
        }
        g.DrawGeometry(null, new Pen(_dark, 8, null, PenLineCap.Round), Handles);
        g.DrawGeometry(null, new Pen(_body, 5.4, null, PenLineCap.Round), Handles);
        g.DrawGeometry(_body, null, Stem);
        g.DrawRectangle(_body, null, new RoundedRect(new Rect(32, 86, 36, 6), 2));
        g.DrawRectangle(_plinth, null, new RoundedRect(new Rect(26, 92, 48, 18), 3));
        g.DrawRectangle(_body, null, new RoundedRect(new Rect(37, 97, 26, 8), 1.5));
        g.DrawGeometry(_body, null, Bowl);
        g.DrawGeometry(Ui.Brush(Colors.White, 0.34), null, Light);
        g.DrawGeometry(Ui.Brush(Colors.Black, 0.18), null, Star.Clone());
        using (g.PushTransform(Matrix.CreateTranslation(-0.8, -0.9))) g.DrawGeometry(Ui.Brush(_metal == Metal.Bronze ? Color.Parse("#FFE3CB") : Colors.White, 0.72), null, Star);
        g.DrawEllipse(_body, null, new Point(50, 10), 28.4, 5);
        g.DrawEllipse(Ui.Brush(Colors.Black, 0.42), null, new Point(50, 10.4), 24.6, 3.5);
        if (_shine < 0) return;
        using var clip = g.PushGeometryClip(Bowl);
        var x = -30 + 160 * _shine;
        using var slant = g.PushTransform(Matrix.CreateSkew(-0.35, 0) * Matrix.CreateTranslation(x + 14, 0));
        g.DrawRectangle(new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(1, 0, RelativeUnit.Relative),
            GradientStops = { new GradientStop(Decor.Alpha(Colors.White, 0), 0), new GradientStop(Decor.Alpha(Colors.White, 0.9), 0.5), new GradientStop(Decor.Alpha(Colors.White, 0), 1) }
        }, null, new Rect(0, 0, 24, 70));
    }
}

/// <summary>Zeigt einen Messwert, je Skin als Balkenverlauf, Ring, Welle, Blöcke oder Zeigerinstrument.</summary>
public sealed class Gauge : Control
{
    public static readonly StyledProperty<double> ValueProperty = AvaloniaProperty.Register<Gauge, double>(nameof(Value));
    static Gauge() => AffectsRender<Gauge>(ValueProperty);
    /// <summary>0 bis 1.</summary>
    public double Value { get => GetValue(ValueProperty); set => SetValue(ValueProperty, value); }

    private const int Most = 40;
    private readonly Skin _skin;
    private readonly List<double> _past;

    /// <param name="past">Verlauf, wenn er länger leben soll als die Anzeige.</param>
    public Gauge(Skin skin, List<double>? past = null)
    {
        (_skin, _past) = (skin, past ?? []);
        IsHitTestVisible = false;
        if (_past.Count > 0) Value = _past[^1];
        Transitions = [Ui.Number(ValueProperty, 600)];
    }

    public void Push(double value)
    {
        _past.Add(value);
        if (_past.Count > Most) _past.RemoveAt(0);
        Value = value;
        InvalidateVisual();
    }

    private static Color Heat(double v) => v < 0.6 ? Color.Parse("#3E9B4F") : v < 0.85 ? Color.Parse("#E08A00") : Color.Parse("#E0332C");

    public override void Render(DrawingContext g)
    {
        var (w, h) = (Bounds.Width, Bounds.Height);
        if (w < 4 || h < 4) return;
        switch (_skin.Id)
        {
            case "xbox":
            {
                var step = w / Most;
                for (var i = 0; i < Most; i++)
                {
                    var at = _past.Count - Most + i;
                    var v = at < 0 ? 0 : i == Most - 1 ? Value : _past[at];
                    var bar = Math.Max(3, v * h * 0.94);
                    g.DrawRectangle(Ui.Brush(Color.Parse("#3DDC50"), i == Most - 1 ? 1 : 0.18 + 0.5 * i / Most), null, new Rect(i * step, h - bar, Math.Max(1, step - 3), bar));
                }
                break;
            }
            case "ps5":
            {
                var thick = Math.Min(w, h) * 0.075;
                var r = Math.Min(w, h) / 2 - thick;
                var middle = new Point(w / 2, h / 2);
                void Arc(IBrush b, double share, double width)
                {
                    if (share <= 0.002) return;
                    var end = -Math.PI / 2 + Math.Tau * Math.Min(share, 0.9999);
                    var shape = new StreamGeometry();
                    using (var s = shape.Open())
                    {
                        s.BeginFigure(middle + new Point(0, -r), false);
                        s.ArcTo(middle + new Point(Math.Cos(end) * r, Math.Sin(end) * r), new Size(r, r), 0, share > 0.5, SweepDirection.Clockwise);
                    }
                    g.DrawGeometry(null, new Pen(b, width, null, PenLineCap.Round), shape);
                }
                Arc(Ui.Brush(Colors.White, 0.13), 1, thick);
                for (var i = 3; i > 0; i--) Arc(Ui.Brush(Color.Parse("#7FA8FF"), 0.10), Value, thick + i * 7);
                Arc(Brushes.White, Value, thick);
                break;
            }
            case "ps4":
            {
                var line = new StreamGeometry();
                var area = new StreamGeometry();
                Point At(int i)
                {
                    var at = _past.Count - Most + i;
                    var v = at < 0 ? _past.Count > 0 ? _past[0] : 0 : at == _past.Count - 1 ? Value : _past[at];
                    return new Point(w * i / (Most - 1), h - 3 - v * (h - 8));
                }
                using (var s = line.Open())
                using (var a = area.Open())
                {
                    a.BeginFigure(new Point(0, h), true);
                    a.LineTo(At(0));
                    s.BeginFigure(At(0), false);
                    for (var i = 1; i < Most; i++)
                    {
                        var (from, to) = (At(i - 1), At(i));
                        var half = (to.X - from.X) / 2;
                        s.CubicBezierTo(from + new Point(half, 0), to - new Point(half, 0), to);
                        a.CubicBezierTo(from + new Point(half, 0), to - new Point(half, 0), to);
                    }
                    a.LineTo(new Point(w, h));
                    a.EndFigure(true);
                }
                g.DrawGeometry(Decor.Fade(Color.Parse("#60BFE0FF"), Color.Parse("#00BFE0FF")), null, area);
                g.DrawGeometry(null, new Pen(Ui.Brush(Color.Parse("#E8F3FF")), 2.4), line);
                g.DrawEllipse(Brushes.White, null, At(Most - 1) - new Point(5, 0), 5, 5);
                break;
            }
            case "switch":
            {
                const int blocks = 10;
                var gap = Math.Min(8, w * 0.02);
                var one = (w - gap * (blocks - 1)) / blocks;
                for (var i = 0; i < blocks; i++)
                    g.DrawRectangle(i < Math.Ceiling(Value * blocks - 0.05) ? Ui.Brush(Heat(Value)) : Ui.Brush(Colors.Black, 0.09), null, new RoundedRect(new Rect(i * (one + gap), 0, one, h), Math.Min(5, h / 3)));
                break;
            }
            default:
                Dial(g, w, h);
                break;
        }
    }

    /// <summary>Instrument mit Messingrand und Zeiger.</summary>
    private void Dial(DrawingContext g, double w, double h)
    {
        var r = Math.Min(w, h) / 2 - 2;
        var c = new Point(w / 2, h / 2);
        LinearGradientBrush Brass(bool turned) => new()
        {
            StartPoint = new RelativePoint(turned ? 1 : 0, turned ? 1 : 0, RelativeUnit.Relative), EndPoint = new RelativePoint(turned ? 0 : 1, turned ? 0 : 1, RelativeUnit.Relative),
            GradientStops = { new GradientStop(Color.Parse("#FFF0C8"), 0), new GradientStop(Color.Parse("#C58C3C"), 0.45), new GradientStop(Color.Parse("#6A4314"), 1) }
        };
        g.DrawEllipse(Ui.Brush(Colors.Black, 0.35), null, c + new Point(0, r * 0.05), r, r);
        g.DrawEllipse(Brass(false), null, c, r, r);
        g.DrawEllipse(Brass(true), null, c, r * 0.92, r * 0.92);
        g.DrawEllipse(new RadialGradientBrush { GradientStops = { new GradientStop(Color.Parse("#FFF8E8"), 0), new GradientStop(Color.Parse("#F3E3C2"), 0.8), new GradientStop(Color.Parse("#D8BE8E"), 1) } }, null, c, r * 0.86, r * 0.86);
        const double from = Math.PI * 0.75, sweep = Math.PI * 1.5;
        Point On(double angle, double radius) => c + new Point(Math.Cos(angle) * radius * r, Math.Sin(angle) * radius * r);
        for (var i = 0; i <= 30; i++)
        {
            var a = from + sweep * i / 30;
            var strong = i % 5 == 0;
            g.DrawLine(new Pen(Ui.Brush(i > 25 ? Color.Parse("#C23B22") : Color.Parse("#3A2610")), strong ? r * 0.03 : r * 0.013, null, PenLineCap.Round), On(a, strong ? 0.66 : 0.72), On(a, 0.79));
        }
        var needle = from + sweep * Math.Clamp(Value, 0, 1);
        var side = new Point(Math.Cos(needle + Math.PI / 2), Math.Sin(needle + Math.PI / 2)) * r * 0.035;
        var shape = new StreamGeometry();
        using (var s = shape.Open())
        {
            s.BeginFigure(On(needle, 0.72), true);
            s.LineTo(c + side);
            s.LineTo(On(needle + Math.PI, 0.16));
            s.LineTo(c - side);
            s.EndFigure(true);
        }
        using (g.PushTransform(Matrix.CreateTranslation(0, r * 0.03))) g.DrawGeometry(Ui.Brush(Colors.Black, 0.22), null, shape);
        g.DrawGeometry(Ui.Brush(Color.Parse("#D0481E")), null, shape);
        g.DrawEllipse(Brass(false), null, c, r * 0.10, r * 0.10);
        // Glas
        g.DrawEllipse(Decor.Fade(Color.Parse("#50FFFFFF"), Color.Parse("#00FFFFFF")), null, c - new Point(0, r * 0.36), r * 0.62, r * 0.40);
    }
}
