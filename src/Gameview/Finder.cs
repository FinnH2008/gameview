using Avalonia;
using Avalonia.Media;

namespace Gameview;

/// <summary>Die Suche nach Funkgeräten: Radar, Lichtbahnen, Wellen, hüpfende Funkbögen oder die Skala eines alten Radios.</summary>
public sealed class Finder(Skin skin) : Animated
{
    protected override int Interval => 24;
    protected override double Rest => 2.2;
    protected override void Frame()
    {
        if (Ui.Calm && _needle == Aim) return;
        InvalidateVisual();
    }

    private IReadOnlyList<(string Name, double Strength)> _spots = [];
    /// <summary>Gefundenes mit Stärke von 0 bis 1.</summary>
    public IReadOnlyList<(string Name, double Strength)> Spots { get => _spots; set { _spots = value; InvalidateVisual(); } }
    /// <summary>Radio: Stelle auf der Skala, zu der der Zeiger wandert.</summary>
    public double Aim { get; set; } = 0.5;
    /// <summary>Nichts zu suchen, etwa weil Bluetooth aus ist.</summary>
    public bool Quiet { get; set; }
    private double _needle = 0.5, _last;

    /// <summary>Platz eines Senders auf der Skala. Hängt am Namen, damit er beim Weitersuchen stehen bleibt.</summary>
    public static double Station(int index, int count) => count <= 1 ? 0.5 : 0.07 + 0.86 * index / (count - 1);

    private static Color A(Color c, double a) => Decor.Alpha(c, a);
    private static IBrush B(Color c, double a = 1) => new SolidColorBrush(Decor.Alpha(c, a));
    private static double Part(double x) => x - Math.Floor(x);

    public override void Render(DrawingContext g)
    {
        var (w, h) = (Bounds.Width, Bounds.Height);
        if (w < 1 || h < 1) return;
        var t = Time;
        switch (skin.Id)
        {
            case "xbox": Radar(g, w, h, t); break;
            case "ps5": Orbits(g, w, h, t); break;
            case "ps4": Waves(g, w, h, t); break;
            case "switch": Arcs(g, w, h, t); break;
            default: Dial(g, w, h, t); break;
        }
    }

    private void Radar(DrawingContext g, double w, double h, double t)
    {
        var (c, r) = (new Point(w / 2, h / 2), Math.Min(w, h) / 2 - 4);
        var green = Color.Parse("#3DDC50");
        g.DrawEllipse(new RadialGradientBrush { GradientStops = { new GradientStop(A(green, 0.20), 0), new GradientStop(A(green, 0.03), 1) } }, new Pen(B(green, 0.55), 2), c, r, r);
        for (var i = 1; i < 4; i++) g.DrawEllipse(null, new Pen(B(green, 0.22), 1.5), c, r * i / 4, r * i / 4);
        g.DrawLine(new Pen(B(green, 0.16), 1.5), c - new Vector(r, 0), c + new Vector(r, 0));
        g.DrawLine(new Pen(B(green, 0.16), 1.5), c - new Vector(0, r), c + new Vector(0, r));
        if (Quiet) return;
        Point On(double angle, double far) => c + new Vector(Math.Cos(angle) * far, Math.Sin(angle) * far);
        var head = t * 1.7;
        for (var i = 0; i < 26; i++)
        {
            var (a, b) = (head - i * 0.045, head - (i + 1.15) * 0.045);
            var wedge = new StreamGeometry();
            using (var p = wedge.Open()) { p.BeginFigure(c, true); p.LineTo(On(a, r)); p.LineTo(On(b, r)); p.EndFigure(true); }
            g.DrawGeometry(B(green, 0.42 * Math.Pow(1 - i / 26.0, 1.6)), null, wedge);
        }
        g.DrawLine(new Pen(B(Colors.White, 0.85), 2.5), c, On(head, r));
        foreach (var (i, s) in Spots.Take(14).Index())
        {
            var angle = i * 2.399963 + 0.7;
            var at = On(angle, r * (0.94 - s.Strength * 0.62));
            var since = Part((head - angle) / Math.Tau); // so lange ist der Strahl vorbei
            var glow = Ui.Calm ? 0.8 : 0.35 + 0.65 * Math.Pow(1 - since, 3);
            g.DrawEllipse(B(green, glow * 0.35), null, at, 15 + glow * 7, 15 + glow * 7);
            g.DrawEllipse(B(Decor.Mix(green, Colors.White, glow), glow), null, at, 7, 7);
        }
    }

    private void Orbits(DrawingContext g, double w, double h, double t)
    {
        var (c, r) = (new Point(w / 2, h / 2), Math.Min(w, h) / 2 - 10);
        var blue = Color.Parse("#7FB2FF");
        g.DrawEllipse(new RadialGradientBrush { GradientStops = { new GradientStop(A(blue, 0.30), 0), new GradientStop(A(blue, 0.06), 0.55), new GradientStop(A(blue, 0), 1) } }, null, c, r, r);
        for (var i = 0; i < 4; i++)
        {
            var (big, small, tilt) = (r * (0.55 + i * 0.145), r * (0.55 + i * 0.145) * (0.42 + 0.10 * i), i * 0.8 + (Quiet ? 0 : t * (i % 2 == 0 ? 0.10 : -0.08)));
            using (g.PushTransform(Matrix.CreateRotation(tilt) * Matrix.CreateTranslation(c.X, c.Y)))
            {
                g.DrawEllipse(null, new Pen(new LinearGradientBrush { GradientStops = { new GradientStop(A(blue, 0.05), 0), new GradientStop(A(Colors.White, 0.55), 0.5), new GradientStop(A(blue, 0.05), 1) } }, 2), default, big, small);
                if (Quiet) continue;
                // Ein Lichtpunkt mit Schweif auf jeder Bahn
                for (var k = 0; k < 16; k++)
                {
                    var a = t * (0.9 - i * 0.13) + i * 1.9 - k * 0.045;
                    g.DrawEllipse(B(Colors.White, 0.9 * Math.Pow(1 - k / 16.0, 2)), null, new Point(Math.Cos(a) * big, Math.Sin(a) * small), 5.5 - k * 0.25, 5.5 - k * 0.25);
                }
            }
        }
        foreach (var (i, s) in Spots.Take(12).Index())
        {
            var a = i * 2.399963 + t * 0.12;
            var far = r * (0.95 - s.Strength * 0.35);
            var at = c + new Vector(Math.Cos(a) * far, Math.Sin(a) * far * 0.8 + Math.Sin(t * 1.1 + i) * 6);
            g.DrawEllipse(new RadialGradientBrush { GradientStops = { new GradientStop(A(blue, 0.75), 0), new GradientStop(A(blue, 0), 1) } }, null, at, 24, 24);
            g.DrawEllipse(Brushes.White, null, at, 5, 5);
        }
    }

    private void Waves(DrawingContext g, double w, double h, double t)
    {
        for (var i = 0; i < 9; i++)
        {
            var line = new StreamGeometry();
            using (var p = line.Open())
            {
                var first = true;
                for (var x = -10.0; x <= w + 10; x += 14)
                {
                    var far = Math.Abs(x - w / 2) / (w / 2);
                    // Vom Symbol in der Mitte laufen die Wellen nach außen
                    var push = Quiet ? 0.12 : 0.35 + 0.65 * Math.Pow(Math.Max(0, Math.Cos((far * 2.2 - t * 0.9) * Math.PI)), 2);
                    var y = h / 2 + Math.Sin(x * (0.0052 + i * 0.0004) + t * (0.9 + i * 0.06) * Math.Sign(w / 2 - x + 0.1) * -1 + i * 0.55) * h * 0.36 * push * (1 - i * 0.07);
                    if (first) p.BeginFigure(new Point(x, y), false); else p.LineTo(new Point(x, y));
                    first = false;
                }
                p.EndFigure(false);
            }
            g.DrawGeometry(null, new Pen(new LinearGradientBrush { GradientStops = { new GradientStop(A(Colors.White, 0), 0), new GradientStop(A(i % 3 == 0 ? Colors.White : Color.Parse("#7CC4FF"), 0.62 - i * 0.05), 0.5), new GradientStop(A(Colors.White, 0), 1) } }, i % 3 == 0 ? 2.5 : 1.5), line);
        }
        foreach (var (i, s) in Spots.Take(12).Index())
        {
            var side = i % 2 == 0 ? 1 : -1;
            var at = new Point(w / 2 + side * w * (0.07 + 0.15 * (1 - s.Strength) + 0.012 * (i / 2)), h / 2 + Math.Sin(t * 1.3 + i * 1.7) * h * 0.2);
            g.DrawEllipse(new RadialGradientBrush { GradientStops = { new GradientStop(A(Colors.White, 0.7), 0), new GradientStop(A(Colors.White, 0), 1) } }, null, at, 22, 22);
            g.DrawEllipse(Brushes.White, null, at, 4.5, 4.5);
        }
    }

    private void Arcs(DrawingContext g, double w, double h, double t)
    {
        var c = new Point(w / 2, h / 2);
        var beat = Part(t * 0.62) * 4.6;
        for (var side = -1; side <= 1; side += 2)
            for (var i = 0; i < 3; i++)
            {
                var pop = Quiet ? 0 : Math.Clamp((beat - i) * 3, 0, 1) * Math.Clamp((4.3 - beat) * 2.5, 0, 1);
                var over = pop * (1 + 0.16 * Math.Sin(pop * Math.PI)); // leicht über das Ziel hinaus und zurück
                var r = 128 + i * 42 + over * 10;
                var arc = new StreamGeometry();
                using (var p = arc.Open())
                {
                    p.BeginFigure(c + new Vector(side * r * Math.Cos(-0.62), r * Math.Sin(-0.62)), false);
                    p.ArcTo(c + new Vector(side * r * Math.Cos(0.62), r * Math.Sin(0.62)), new Size(r, r), 0, false, side > 0 ? SweepDirection.Clockwise : SweepDirection.CounterClockwise);
                    p.EndFigure(false);
                }
                g.DrawGeometry(null, new Pen(B(side < 0 ? Color.Parse("#19AFCB") : Color.Parse("#FF4554"), 0.16 + 0.84 * pop), 13, lineCap: PenLineCap.Round), arc);
            }
    }

    private void Dial(DrawingContext g, double w, double h, double t)
    {
        var dt = Math.Clamp(t - _last, 0, 0.1);
        _last = t;
        _needle = Ui.Calm ? Aim : _needle + (Aim - _needle) * (1 - Math.Exp(-dt * 7));
        var ink = Color.Parse("#3A1E05");
        var light = Quiet ? 0.18 : Ui.Calm ? 1 : 0.94 + 0.06 * Math.Sin(t * 9) * Math.Sin(t * 3.1);
        g.DrawRectangle(new LinearGradientBrush { StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative), GradientStops =
            { new GradientStop(Decor.Mix(Color.Parse("#2A1608"), Color.Parse("#FFE2A0"), light), 0), new GradientStop(Decor.Mix(Color.Parse("#1C0E05"), Color.Parse("#F2A94A"), light), 1) } }, null, new RoundedRect(new Rect(0, 0, w, h), 14));
        double X(double share) => 40 + share * (w - 80);
        for (var i = 0; i <= 80; i++)
        {
            var tall = i % 10 == 0 ? 30 : i % 5 == 0 ? 21 : 12;
            g.DrawLine(new Pen(B(ink, i % 10 == 0 ? 0.9 : 0.55), i % 10 == 0 ? 3 : 1.6), new Point(X(i / 80.0), h - 16), new Point(X(i / 80.0), h - 16 - tall));
        }
        var shake = Quiet || Ui.Calm ? 0 : Math.Sin(t * 23) * Math.Sin(t * 5.3) * 1.6;
        var at = X(_needle) + shake;
        g.DrawRectangle(new LinearGradientBrush { StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(1, 0, RelativeUnit.Relative), GradientStops =
            { new GradientStop(A(Colors.White, 0), 0), new GradientStop(A(Colors.White, 0.5 * light), 0.5), new GradientStop(A(Colors.White, 0), 1) } }, null, new Rect(at - 46, 4, 92, h - 8));
        g.DrawRectangle(new SolidColorBrush(Color.Parse("#D3271C")), null, new RoundedRect(new Rect(at - 2.5, 6, 5, h - 12), 2.5));
        // Namen über dem Zeiger, damit er keinen Buchstaben verdeckt
        foreach (var (i, s) in Spots.Index())
        {
            var share = Station(i, Spots.Count);
            var near = Math.Clamp(1 - Math.Abs(share - _needle) * Math.Max(4, Spots.Count), 0, 1);
            var text = new FormattedText(s.Name.Length > 16 ? s.Name[..15] + "…" : s.Name, System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface(FontFamily.Default, weight: near > 0.5 ? FontWeight.Bold : FontWeight.Medium), 19 + near * 5, B(ink, 0.72 + near * 0.28));
            // Abwechselnd in zwei Zeilen, damit sich Nachbarn nicht berühren
            var x = Math.Clamp(X(share) - text.Width / 2, 14, w - text.Width - 14);
            g.DrawText(text, new Point(x, (i % 2 == 0 ? h * 0.16 : h * 0.40) - near * 2));
            g.DrawEllipse(B(ink, 0.8), null, new Point(X(share), h - 56), 4, 4);
        }
    }
}
