using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Gameview.Core;

namespace Gameview;

/// <summary>Der Jahresrückblick in Gameview: Spalten, die sich auf die Spiele des Jahres öffnen.</summary>
internal static class YearSlits
{
    private const double Height = 760;
    private static readonly CultureInfo De = CultureInfo.GetCultureInfo("de-DE");

    private static T Top<T>(T c, double y, double x = 0) where T : Control => c.At(HorizontalAlignment.Left, VerticalAlignment.Top, new Thickness(x, y, 0, 0));

    public static Control Number(string text, Part part, YearReview year) => part switch
    {
        Part.Year => Digits(text, year),
        Part.Hours when !year.Lifetime && year.DaysPlayed > 0 => Big(text, Days(year)),
        Part.Cups => Big(text, Blick.Ticks(Math.Min(40, year.Trophies.Count), Math.Min(40, year.Trophies.Count), 120, 480)),
        _ => Big(text, null)
    };

    /// <summary>Jede Ziffer steht in einer Spalte, dahinter die Spiele, die das Jahr geprägt haben.</summary>
    private static Control Digits(string text, YearReview year)
    {
        var games = year.Top.Select(t => t.Game).ToList();
        var w = (1920 - (text.Length - 1) * Blick.Gap) / text.Length;
        var view = new Louver { Width = 1920, Height = Height, Dim = 0.34 };
        var stage = new Canvas { Width = 1920, Height = Height, Children = { view } };
        foreach (var (i, digit) in text.Index())
        {
            var cell = new Rect(i * (w + Blick.Gap), 0, w, Height);
            view.Add(games.Count == 0 ? null : new Pane(games[i % games.Count]), cell, cell, 0.35 + 0.16 * i);
            var sign = Blick.Title(digit.ToString(), 560, w).With(t => (t.FontFamily, t.FontSize, t.TextTrimming) = (Blick.Width(Blick.Steps), 560, TextTrimming.None));
            stage.Children.Add(new Panel { Width = w, Height = Height, Children = { sign.At(HorizontalAlignment.Center, VerticalAlignment.Center) } }.With(p => Canvas.SetLeft(p, cell.X)));
        }
        return Top(stage, 0);
    }

    private static Control Big(string text, Control? below)
    {
        var column = Ui.Column(30, Blick.Title(text, 330, 1720).With(t => t.Margin = new Thickness(-14, 0, 0, 0)));
        if (below is not null) column.Children.Add(below.At(HorizontalAlignment.Left, VerticalAlignment.Top));
        return column.At(HorizontalAlignment.Left, VerticalAlignment.Center, new Thickness(Blick.Edge, 0, 0, 230));
    }

    /// <summary>Ein Strich je Tag des Jahres, die gespielten sind hell.</summary>
    private static Control Days(YearReview year)
    {
        var all = DateTime.IsLeapYear(year.Year) ? 366 : 365;
        var strip = new Canvas { Width = 1720, Height = 120 };
        for (var i = 0; i < all; i++)
        {
            var lit = i < year.DaysPlayed;
            strip.Children.Add(new Border { Width = lit ? 3 : 1.5, Height = 120, Background = Ui.Brush(lit ? Blick.Bone : Blick.Line) }.With(b => Canvas.SetLeft(b, i * 1720.0 / all)));
        }
        return Ui.Column(14, strip, Ui.Text($"{year.DaysPlayed} von {all} Tagen", 26, Blick.Ash));
    }

    /// <summary>Alle Spiele des Jahres nebeneinander, eins nach dem anderen geht ganz auf.</summary>
    public static Control Cards(IReadOnlyList<Game> games, Action<double, Action> after)
    {
        var row = new Slats(1920, Height, 1040);
        var items = games.Select(g => new NavItem { Key = "jahr:" + g.Id }).ToList();
        foreach (var (g, item) in games.Zip(items)) row.Add(item, new Panel(), _ => new Panel(), pane: new Pane(g));
        void Turn(int i) { row.Select(items[i % items.Count]); after(1.7, () => Turn(i + 1)); }
        after(1.8, () => Turn(1));
        return Top(row.Begin(), 0);
    }

    public static Control Best(Game game)
    {
        var view = new Shutter { Width = 1920, Height = Height, Pace = 4 };
        view.Show(new Pane(game));
        return Top(view, 0);
    }

    /// <summary>Je länger gespielt, desto breiter die Spalte.</summary>
    public static Control Ranking(IReadOnlyList<(Game Game, long Seconds)> top)
    {
        const double least = 190, height = 600;
        var room = 1920 - (top.Count - 1) * Blick.Gap - top.Count * least;
        var sum = Math.Max(1.0, top.Sum(t => t.Seconds));
        var view = new Louver { Width = 1920, Height = height };
        var stage = new Canvas { Width = 1920, Height = Height, Children = { view } };
        var x = 0.0;
        foreach (var (i, (game, seconds)) in top.Index())
        {
            var w = least + room * seconds / sum;
            var cell = new Rect(x, 0, w, height);
            view.Add(new Pane(game), cell, cell, 0.3 + 0.14 * i);
            var left = i == 0 ? Blick.Edge : 14;
            var text = Ui.Column(4, Blick.Title(game.Title, i == 0 ? 54 : 38, w - left - 10), Ui.Text(YearShow.Hours(seconds), 26, Blick.Ash));
            foreach (var line in text.Children) line.HorizontalAlignment = HorizontalAlignment.Left;
            stage.Children.Add(text.With(t => { t.Height = 110; Canvas.SetLeft(t, x + left); Canvas.SetTop(t, height + 18); }));
            x += w + Blick.Gap;
        }
        return Top(stage, 0);
    }

    /// <summary>Zwölf Spalten vor dem Spiel des Jahres. Je mehr gespielt, desto weiter steht der Monat offen.</summary>
    public static Control Months(IReadOnlyList<long> months, Game? best)
    {
        const double height = 620, cell = 1920 / 12.0;
        var most = Math.Max(1, months.Max());
        var view = new Louver { Width = 1920, Height = height };
        var stage = new Canvas { Width = 1920, Height = Height, Children = { view } };
        var pane = best is null ? null : new Pane(best);
        for (var m = 0; m < 12; m++)
        {
            var (share, peak) = ((double)months[m] / most, months[m] == most && months[m] > 0);
            var w = months[m] == 0 ? 0 : 6 + (cell - 6 - Blick.Gap) * share;
            view.Add(pane, new Rect(0, 0, 1920, height), new Rect(m * cell + (cell - w) / 2, 0, w, height), 0.3 + 0.07 * m);
            var name = De.DateTimeFormat.GetAbbreviatedMonthName(m + 1).TrimEnd('.');
            var text = Ui.Column(2, Blick.Word(name, 28, peak, peak ? Blick.Bone : Blick.Ash), Ui.Text(peak ? YearShow.Hours(months[m]) : "", 24, Blick.Ash));
            foreach (var line in text.Children) line.HorizontalAlignment = HorizontalAlignment.Center;
            stage.Children.Add(new Panel { Width = cell, Children = { text.At(HorizontalAlignment.Center, VerticalAlignment.Top) } }.With(p => { Canvas.SetLeft(p, m * cell); Canvas.SetTop(p, height + 18); }));
        }
        return Top(stage, 0);
    }
}
