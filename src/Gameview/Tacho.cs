using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Gameview;

/// <summary>Leuchtender Tacho der Nachtfahrt: Bogen aus Segmenten, Nadel, Marke bei 250, daneben Bremse und Gas.</summary>
internal sealed class Tacho : Control
{
    private const double Top = 320, Goal = 250, Open = 0.36;
    private const int Marks = 48;
    private static readonly Color Slow = Color.Parse("#4FE3FF"), Fast = Color.Parse("#FF5AD0"), Hot = Color.Parse("#FF4A3C"), Gold = Color.Parse("#FFD36A");
    private static readonly IBrush Plate = new RadialGradientBrush
    {
        GradientStops = { new GradientStop(Color.Parse("#D0080312"), 0), new GradientStop(Color.Parse("#B80C0418"), 0.72), new GradientStop(Color.Parse("#000C0418"), 1) }
    };
    private static readonly IBrush Off = Ui.Brush(Colors.White, 0.16);
    private static readonly IBrush[] Lit = Enumerable.Range(0, Marks + 1).Select(i => (IBrush)Ui.Brush(Shade(Top * i / Marks))).ToArray();
    private static readonly IBrush[] Halo = Enumerable.Range(0, Marks + 1).Select(i => (IBrush)Ui.Brush(Shade(Top * i / Marks), 0.28)).ToArray();
    private static readonly Typeface Thin = new(FontFamily.Default, FontStyle.Normal, FontWeight.Light), Bold = new(FontFamily.Default, FontStyle.Normal, FontWeight.SemiBold);
    private double _speed, _gas, _brake;
    private bool _reached;

    public Tacho() => (Width, Height, IsHitTestVisible) = (400, 400, false);

    private static Color Shade(double speed) => speed < Goal ? Decor.Mix(Slow, Fast, speed / Goal) : Decor.Mix(Fast, Hot, Math.Min(1, (speed - Goal) / 30));

    public void Show(double speed, double gas, double brake, bool reached)
    {
        // Pedale gleiten, die Nadel hat ohnehin die Trägheit des Wagens
        (_speed, _gas, _brake, _reached) = (speed, _gas + (gas - _gas) * 0.3, _brake + (brake - _brake) * 0.3, reached);
        InvalidateVisual();
    }

    public override void Render(DrawingContext g)
    {
        var c = new Point(200, 200);
        // Bei hohem Tempo zittert das Instrument
        var shake = _speed / Top * 1.6;
        c += new Vector(Math.Sin(_speed * 7.3) * shake, Math.Cos(_speed * 9.1) * shake);
        Point At(double share, double far) { var a = (share * 2 - 1) * Open * Math.Tau; return c + new Vector(Math.Sin(a), -Math.Cos(a)) * far; }

        g.DrawEllipse(Plate, null, c, 200, 200);
        for (var i = 0; i <= Marks; i++)
        {
            var share = (double)i / Marks;
            var on = _speed > 1 && share * Top <= _speed;
            var big = i % 6 == 0;
            if (on) g.DrawLine(new Pen(Halo[i], 15, lineCap: PenLineCap.Round), At(share, 146), At(share, 170));
            g.DrawLine(new Pen(on ? Lit[i] : Off, big ? 6 : 4, lineCap: PenLineCap.Round), At(share, big ? 140 : 148), At(share, 172));
        }

        // Ziel: erst 250, danach die Null
        var goal = At((_reached ? 0 : Goal) / Top, 190);
        g.DrawEllipse(Ui.Brush(Gold, 0.3), null, goal, 13, 13);
        g.DrawEllipse(Ui.Brush(Gold), null, goal, 7, 7);

        var now = _speed / Top;
        var tone = Shade(_speed);
        g.DrawLine(new Pen(Ui.Brush(tone, 0.35), 16, lineCap: PenLineCap.Round), At(now, 92), At(now, 134));
        g.DrawLine(new Pen(Brushes.White, 5, lineCap: PenLineCap.Round), At(now, 88), At(now, 134));

        void Word(string text, Typeface face, double size, IBrush brush, double y)
        {
            var t = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, face, size, brush);
            g.DrawText(t, new Point(c.X - t.Width / 2, y - t.Height / 2));
        }
        Word($"{_speed:0}", Thin, 88, Brushes.White, c.Y - 4);
        Word("km/h", Bold, 22, Ui.Brush(Colors.White, 0.82), c.Y + 54);

        void Pedal(double x, double pressed, Color color, string name)
        {
            g.DrawRectangle(Off, null, new RoundedRect(new Rect(x, c.Y + 94, 70, 10), 5));
            if (pressed > 0.02) g.DrawRectangle(Ui.Brush(color), null, new RoundedRect(new Rect(x, c.Y + 94, Math.Max(10, 70 * pressed), 10), 5));
            var t = new FormattedText(name, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Bold, 17, Ui.Brush(Colors.White, pressed > 0.05 ? 1 : 0.72));
            g.DrawText(t, new Point(x + 35 - t.Width / 2, c.Y + 110));
        }
        Pedal(c.X - 82, _brake, Hot, "Bremse");
        Pedal(c.X + 12, _gas, Slow, "Gas");
    }
}
