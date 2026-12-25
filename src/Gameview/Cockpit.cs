using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Gameview;

/// <summary>Anzeige des Lichtrennens: Startampel, das Tempo groß in der Mitte, Schaltblitz, Gang und Zeit.</summary>
internal sealed class Cockpit : Control
{
    private const int Lights = 21;
    private static readonly Typeface Thin = new(FontFamily.Default, FontStyle.Normal, FontWeight.Light), Bold = new(FontFamily.Default, FontStyle.Normal, FontWeight.SemiBold);
    private static readonly IBrush Off = Ui.Brush(Colors.White, 0.14), Quiet = Ui.Brush(Colors.White, 0.80);
    private static readonly Color Red = Color.Parse("#FF3B30"), Green = Color.Parse("#4CFF7A"), Gold = Color.Parse("#FFD36A");
    private Race? _race;
    private string _word = "";
    private double _wordAt = -10, _now, _kick;

    public Cockpit() => (Width, Height, IsHitTestVisible) = (1100, 340, false);

    public void Show(Race race, double now, double dt)
    {
        (_race, _now) = (race, now);
        _kick = Math.Max(race.Boost, _kick - dt * 3);
        InvalidateVisual();
    }

    /// <summary>Kurzer Zuruf unter dem Tempo.</summary>
    public void Call(string word) => (_word, _wordAt) = (word, _now);
    internal string Word => _word;

    public override void Render(DrawingContext g)
    {
        if (_race is not { } race) return;
        var middle = Width / 2;
        FormattedText Text(string text, Typeface face, double size, IBrush brush) => new(text, CultureInfo.GetCultureInfo("de-DE"), FlowDirection.LeftToRight, face, size, brush);
        void Centre(FormattedText t, double x, double y) => g.DrawText(t, new Point(x - t.Width / 2, y - t.Height / 2));

        // Ampel: füllt sich rot, springt auf Grün und fliegt nach oben weg
        var gone = race.Now == Race.Leg.Lights ? 0 : Math.Clamp((race.Time - 0.45) / 0.5, 0, 1);
        if (gone < 1)
        {
            var go = race.Now != Race.Leg.Lights;
            using var _ = g.PushOpacity(1 - gone);
            for (var i = 0; i < Race.Lamps; i++)
            {
                var c = new Point(middle + (i - (Race.Lamps - 1) / 2.0) * 150, 120 - 90 * gone * gone);
                var on = go || i < race.Lit;
                var tone = go ? Green : Red;
                if (on) for (var k = 3; k >= 1; k--) g.DrawEllipse(Ui.Brush(tone, 0.13), null, c, 46 + k * 13, 46 + k * 13);
                g.DrawEllipse(on ? Ui.Brush(tone) : Ui.Brush(Colors.Black, 0.45), new Pen(Ui.Brush(Colors.White, on ? 0.9 : 0.35), 3), c, 46, 46);
                if (on) g.DrawEllipse(Ui.Brush(Colors.White, 0.55), null, c + new Vector(0, -10), 24, 18);
            }
        }

        if (gone > 0)
        {
            using var _ = g.PushOpacity(gone);
            var fast = race.Speed / Race.Goal;
            // Bei hohem Tempo zittert die Zahl, ein Ring lässt sie springen
            var shake = Math.Min(2.6, fast * fast * 1.8);
            var at = new Point(middle + Math.Sin(_now * 71) * shake, 92 + Math.Cos(_now * 57) * shake);
            var grow = 1 + 0.10 * _kick * _kick + 0.05 * Math.Min(1, fast);
            var (r, gr, b) = Track.Tone((float)Math.Min(1, fast * 0.95));
            var tone = race.Now is Race.Leg.Stop ? Red : Color.FromRgb((byte)(r * 255), (byte)(gr * 255), (byte)(b * 255));
            using (g.PushTransform(Matrix.CreateScale(grow, grow) * Matrix.CreateTranslation(at.X, at.Y)))
            {
                var number = Text($"{race.Speed:0}", Thin, 150, Brushes.White);
                var unit = Text("km/h", Thin, 46, Quiet);
                // Die Zahl bleibt mittig stehen, egal wie viele Stellen sie hat
                foreach (var (dx, dy) in ((double, double)[])[(-3, 0), (3, 0), (0, -3), (0, 3)]) g.DrawText(Text($"{race.Speed:0}", Thin, 150, Ui.Brush(tone, 0.30)), new Point(-number.Width / 2 + dx, -number.Height / 2 + dy));
                g.DrawText(number, new Point(-number.Width / 2, -number.Height / 2));
                g.DrawText(unit, new Point(number.Width / 2 + 20, number.Height / 2 - unit.Height - 24));
                // Der Gang im Kästchen, spiegelbildlich zur Einheit
                var gear = Text($"{race.Gear}", Bold, 34, Brushes.White);
                var box = new Rect(-number.Width / 2 - 82, number.Height / 2 - 82, 52, 52);
                g.DrawRectangle(Ui.Brush(tone, 0.30), new Pen(Ui.Brush(Colors.White, 0.5), 2), new RoundedRect(box, 10));
                g.DrawText(gear, new Point(box.Center.X - gear.Width / 2, box.Center.Y - gear.Height / 2));
            }

            // Schaltblitz: füllt sich mit der Drehzahl von außen zur Mitte
            var full = race.Revs;
            var flash = full > 0.93 && Math.Sin(_now * 60) > 0;
            for (var i = 0; i < Lights; i++)
            {
                var share = Math.Abs(i - (Lights - 1) / 2.0) / ((Lights - 1) / 2.0);
                var on = 1 - share <= (full - 0.25) / 0.70;
                var colour = share > 0.62 ? Green : share > 0.28 ? Gold : Red;
                var c = new Point(middle + (i - (Lights - 1) / 2.0) * 25, 196);
                if (on) g.DrawEllipse(Ui.Brush(flash ? Colors.White : colour, 0.28), null, c, 14, 14);
                g.DrawEllipse(on ? Ui.Brush(flash ? Colors.White : colour) : Off, null, c, 7, 7);
            }
            if (race.Now == Race.Leg.Stop && race.Warp < 0.45) Centre(Text($"noch {race.Left:0} m", Bold, 40, Brushes.White), middle, 246);
            else if (race.Now == Race.Leg.Run) Centre(Text($"{race.Time:0.0} s", Bold, 26, Quiet), middle, 236);
        }

        var since = _now - _wordAt;
        if (since is >= 0 and < 1.3 && _word != "")
        {
            using var _ = g.PushOpacity(Math.Clamp((1.3 - since) * 3, 0, 1));
            var pop = 1 + 0.5 * Math.Exp(-since * 14);
            using (g.PushTransform(Matrix.CreateScale(pop, pop) * Matrix.CreateTranslation(middle, 296))) { var t = Text(_word, Bold, 40, Ui.Brush(Gold)); g.DrawText(t, new Point(-t.Width / 2, -t.Height / 2)); }
        }
    }
}
