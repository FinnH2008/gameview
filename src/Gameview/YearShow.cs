using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Gameview.Core;
using SkiaSharp;

namespace Gameview;

/// <summary>„Dein Jahr“: Zahlen aus Licht, die schönsten Momente nacheinander.</summary>
public sealed class YearShow : LightShow
{
    private readonly YearReview _year;
    private readonly string _name;
    private readonly Func<GlyphSet> _glyphs;
    private readonly List<Action> _slides = [];
    private readonly TextBlock _title = Line(58, 1), _sub = Line(28, 0.8, FontWeight.Normal);
    private readonly StackPanel _dots = Ui.Row(12).At(HorizontalAlignment.Center, VerticalAlignment.Bottom, new Thickness(0, 0, 0, 122));
    private readonly StackPanel _hints = Ui.Row(12).At(HorizontalAlignment.Center, VerticalAlignment.Bottom, new Thickness(0, 0, 0, 62));
    private readonly Panel _middle = new();
    private double _entered;
    public IntroScore Score { get; } = new();
    public int Slide { get; private set; } = -1;
    public int Slides => _slides.Count;
    internal string TitleText => _title.Text ?? "";
    internal string SubText => _sub.Text ?? "";
    /// <summary>Zusammenfassung als Bild speichern.</summary>
    public event Action<RenderTargetBitmap>? Save;

    private static readonly CultureInfo De = CultureInfo.GetCultureInfo("de-DE");
    private static SKColor C(uint rgb) => new(0xFF000000 | rgb);

    public YearShow(MainView view, YearReview year, string name, Func<GlyphSet> glyphs, Func<double>? clock = null) : base(view, clock, 120)
    {
        (_year, _name, _glyphs) = (year, name, glyphs);
        _title.TextAlignment = _sub.TextAlignment = TextAlignment.Center;
        _title.At(HorizontalAlignment.Center, VerticalAlignment.Bottom, new Thickness(0, 0, 0, 212)).MaxWidth = 1700;
        _sub.At(HorizontalAlignment.Center, VerticalAlignment.Bottom, new Thickness(0, 0, 0, 160)).MaxWidth = 1700;
        var shade = new Border
        {
            Height = 460, VerticalAlignment = VerticalAlignment.Bottom, IsHitTestVisible = false,
            Background = new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
                GradientStops = { new GradientStop(Color.Parse("#00000004"), 0), new GradientStop(Color.Parse("#B0000004"), 1) }
            }
        };
        Children.AddRange([shade, _middle, _title, _sub, _dots, _hints]);
        Plan();
        PointerPressed += (_, e) => { e.Handled = true; Handle(e.GetCurrentPoint(this).Properties.IsRightButtonPressed ? PadAction.Left : PadAction.Confirm); };
        Score.Silent = !view.Model.Config.Sound;
        (Score.Heartbeat, Score.Pulse) = (false, true);
        Score.Start();
        Go(0);
    }

    internal static string Hours(long seconds) => seconds < 3600 ? $"{seconds / 60} Min." : $"{(seconds / 3600).ToString("N0", De)} Std.";

    private void Plan()
    {
        var y = _year;
        _slides.Add(() =>
        {
            Look(Shape.Galaxy, "#4A2A9C", "#0A1030", [0, 7, 12, 16]);
            Figure(y.Year.ToString(), C(0x96C8FF), C(0xFF96DC));
            Say($"Dein Jahr, {_name}.", y.Lifetime || y.Since is not { } since ? "" : $"Gameview zählt seit dem {since.ToString("d. MMMM", De)} mit.");
        });
        if (y.Seconds >= 60)
            _slides.Add(() =>
            {
                Look(Shape.Void, "#0E4FA8", "#020A22", [-5, 2, 10, 14]);
                Figure(Hours(y.Seconds).ToUpper(De), C(0x8CE0FF), C(0x4A7CFF));
                if (y.Lifetime) Say("So viel steckt in deinen Spielen.", $"Gesamte Spielzeit von {Count(y.GamesPlayed, "Spiel", "Spielen")}, die du {y.Year} gespielt hast. Ab jetzt zählt Gameview jeden Tag mit.");
                else Say("So lange hast du gespielt.", $"{Count(y.GamesPlayed, "Spiel", "Spiele")} an {Count(y.DaysPlayed, "Tag", "Tagen")}{(y.Seconds >= 48 * 3600 ? $". Zusammen {(y.Seconds / 86400).ToString("N0", De)} volle Tage" : "")}.");
            });
        if (y.Top.Count > 2)
            _slides.Add(() =>
            {
                Look(Shape.Galaxy, "#5A2390", "#08081E", [-7, 5, 9, 12]);
                var slide = Slide;
                var games = y.Top.Select(t => t.Game).ToList();
                Fly([.. games, .. games], () => Slide == slide); // zweimal, damit die Runde voll wird
                Say($"Diese {y.Top.Count} haben dein Jahr geprägt.", "");
            });
        if (y.Top.Count > 0)
            _slides.Add(() =>
            {
                Look(Shape.Shelf, "#8A5A10", "#140A02", [0, 7, 14, 16]);
                World.Burst(0, -0.2);
                World.Flash();
                Score.Impact();
                View.Vibrate(0.8, 400);
                var (game, seconds) = y.Top[0];
                var art = new GameArt(game, 340, 510, 480);
                art.Show(true);
                Middle(new Border { Width = 340, Height = 510, CornerRadius = new CornerRadius(18), ClipToBounds = true, Child = art, BoxShadow = BoxShadows.Parse("0 0 120 10 #A0FFC060") }.At(HorizontalAlignment.Center, VerticalAlignment.Top, new Thickness(0, 170, 0, 0)));
                Say(game.Title, y.Lifetime ? $"Dein meistgespieltes Spiel: insgesamt {Hours(seconds)}" : $"Dein Spiel des Jahres: {Hours(seconds)}");
            });
        if (y.Top.Count > 1)
            _slides.Add(() =>
            {
                Look(Shape.Ribbons, "#24408F", "#04060F", [-3, 4, 9, 12]);
                Middle(Glass(TopList()).At(HorizontalAlignment.Center, VerticalAlignment.Top, new Thickness(0, 90, 0, 0)));
                Say("Deine Rangliste", y.Lifetime ? "Gesamte Spielzeit" : $"Spielzeit {y.Year}");
            });
        if (!y.Lifetime && y.DaysPlayed > 0)
            _slides.Add(() =>
            {
                Look(Shape.Waves, "#0E6A5A", "#02100E", [5, 12, 16, 21]);
                Middle(Glass(Months()).At(HorizontalAlignment.Center, VerticalAlignment.Top, new Thickness(0, 170, 0, 0)));
                Say(y.Longest is { } l ? $"Dein längster Tag: {l.Day.ToString("d. MMMM", De)}" : "Dein Rhythmus",
                    $"{(y.Longest is { } d ? Hours(d.Seconds) + " an einem einzigen Tag. " : "")}{(y.Weekday is { } w ? $"Am liebsten spielst du {De.DateTimeFormat.GetDayName(w).ToLower(De)}s." : "")}");
            });
        if (y.Trophies.Count > 0)
            _slides.Add(() =>
            {
                Look(Shape.Void, "#7A5A12", "#100A02", [0, 4, 7, 12]);
                Figure(y.Trophies.Count.ToString("N0", De), C(0xFFE9A8), C(0xFFB040));
                for (var i = 0; i < 6; i++) Score.Ring(i + 3, 0.12, i * 0.3 - 0.75);
                Say(y.Trophies.Count == 1 ? "Trophäe freigeschaltet." : "Trophäen freigeschaltet.",
                    y.Rarest is { } r ? $"Deine seltenste: „{r.Trophy.Name}“ in {r.Game}. Die haben nur {r.Trophy.Percent!.Value.ToString("0.#", De)} % aller Spieler." : "");
            });
        _slides.Add(() =>
        {
            Look(Shape.Halves, "#8C1030", "#06202C", [-7, 5, 9, 16]);
            Figure(y.Style, C(0xFFFFFF), C(0xFF8CB4));
            Say($"Dein Stil {y.Year}", $"Auf ein gutes {y.Year + 1}!");
        });
    }

    private static string Count(int n, string one, string many) => $"{n.ToString("N0", De)} {(n == 1 ? one : many)}";

    private void Look(Shape shape, string a, string b, int[] chord)
    {
        World.Tint(Color.Parse(a), Color.Parse(b));
        World.Morph(shape, 1.6, 0.8);
        Score.Chord(chord);
        (Score.Pad, Score.Brightness) = (0.75, 0.6);
    }

    private void Figure(string text, SKColor from, SKColor to) { var slide = Slide; After(0.35, () => { if (Slide == slide) World.Form(IntroFigure.Text(text, from, to), 1.8, 0.9); }); }

    private void Middle(Control content)
    {
        content.RenderTransform = Ui.Scale(0.9);
        Faded(content);
        content.Transitions!.Add(Ui.Move(900));
        _middle.Children.Add(content);
        After(0.3, () => { content.Opacity = 1; content.RenderTransform = Ui.Scale(1); });
    }

    private void Say(string title, string sub)
    {
        (_title.Opacity, _sub.Opacity) = (0, 0);
        (_title.Text, _sub.Text) = (title, sub);
        After(0.5, () => _title.Opacity = 1);
        After(0.95, () => _sub.Opacity = 1);
    }

    /// <summary>Dunkle Scheibe, damit Lichtpunkte die Schrift nicht stören.</summary>
    private static Border Glass(Control content) => new() { Background = Ui.Brush(Color.Parse("#05070F"), 0.72), CornerRadius = new CornerRadius(28), Padding = new Thickness(44, 34), Child = content };

    private Control TopList()
    {
        var list = Ui.Column(12);
        var most = Math.Max(1, _year.Top[0].Seconds);
        foreach (var (i, (game, seconds)) in _year.Top.Index())
        {
            var art = new GameArt(game, 70, 105, 160);
            art.Show(true);
            var bar = new Border { Height = 10, CornerRadius = new CornerRadius(5), Background = Ui.Brush(Color.Parse(i == 0 ? "#FFC860" : "#8FB4FF")), Width = 0, HorizontalAlignment = HorizontalAlignment.Left, Transitions = [Ui.Number(WidthProperty, 1100)] };
            After(0.7 + i * 0.12, () => bar.Width = Math.Max(10, 700.0 * seconds / most));
            var text = Ui.Column(8, new Panel
            {
                Width = 700,
                Children = { Ui.Text(game.Title, 28, Colors.White, FontWeight.Medium, 520).At(HorizontalAlignment.Left, VerticalAlignment.Center), Ui.Text(Hours(seconds), 26, Color.Parse("#D0DAF0")).At(HorizontalAlignment.Right, VerticalAlignment.Center) }
            }, bar);
            text.VerticalAlignment = VerticalAlignment.Center;
            var place = Ui.Text((i + 1).ToString(), 54, Color.Parse(i == 0 ? "#FFC860" : "#B8C6E8"), FontWeight.Light);
            place.Width = 60;
            list.Children.Add(Ui.Row(24, place, new Border { Width = 70, Height = 105, CornerRadius = new CornerRadius(8), ClipToBounds = true, Child = art }, text));
        }
        return list;
    }

    private Control Months()
    {
        var row = Ui.Row(26);
        var most = Math.Max(1, _year.Months.Max());
        for (var m = 0; m < 12; m++)
        {
            var seconds = _year.Months[m];
            var best = seconds == most;
            var bar = new Border { Width = 64, Height = 0, CornerRadius = new CornerRadius(10), Background = Ui.Brush(Color.Parse(best ? "#7CFFD8" : "#4AA890")), VerticalAlignment = VerticalAlignment.Bottom, Transitions = [Ui.Number(HeightProperty, 1000)] };
            var share = (double)seconds / most;
            After(0.5 + m * 0.06, () => bar.Height = Math.Max(6, 330 * share));
            var value = Ui.Text(best ? Hours(seconds) : "", 20, Colors.White, FontWeight.Medium);
            value.TextTrimming = TextTrimming.None;
            value.HorizontalAlignment = HorizontalAlignment.Center;
            var label = Ui.Text(De.DateTimeFormat.GetAbbreviatedMonthName(m + 1).TrimEnd('.')[..3], 21, Color.Parse("#C0D8D0"));
            label.HorizontalAlignment = HorizontalAlignment.Center;
            row.Children.Add(new StackPanel { Width = 70, Spacing = 10, Children = { new Panel { Height = 380, Children = { Ui.Column(8, value, bar).At(HorizontalAlignment.Center, VerticalAlignment.Bottom) } }, label } });
        }
        return row;
    }

    private void Go(int slide)
    {
        if (slide < 0 || slide >= _slides.Count) return;
        Forget();
        World.DropCovers();
        _middle.Children.Clear();
        Slide = slide;
        _entered = Now;
        _dots.Children.Clear();
        for (var i = 0; i < _slides.Count; i++) _dots.Children.Add(new Border { Width = i == slide ? 34 : 9, Height = 9, CornerRadius = new CornerRadius(5), Background = Ui.Brush(Colors.White, i == slide ? 1 : 0.35) });
        _slides[slide]();
        Score.Ring(4, 0.14);
        Hints();
    }

    private bool Last => Slide == _slides.Count - 1;

    private void Hints()
    {
        _hints.Children.Clear();
        (PadAction Action, string Label)[] hints = Last ? [(PadAction.Confirm, "Fertig"), (PadAction.Menu, "Als Bild speichern"), (PadAction.Left, "Zurück")] : [(PadAction.Confirm, "Weiter"), (PadAction.Back, "Schließen")];
        foreach (var (action, label) in hints)
        {
            _hints.Children.Add(action == PadAction.Left ? Ui.Icon("left", 30, Colors.White) : Ui.Glyph(action, _glyphs(), Skin.Get("ps5")));
            var t = Ui.Text(label, 23, Colors.White);
            t.Margin = new Thickness(0, 0, 26, 0);
            _hints.Children.Add(t);
        }
    }

    public override void DeviceChanged() => Hints();

    public override void Handle(PadAction action)
    {
        if (Leaving) return;
        if (action == PadAction.Back) { Close(); return; }
        if (Now - _entered < 0.35) return; // ein Druck soll nicht zwei Seiten überspringen
        switch (action)
        {
            case PadAction.Confirm or PadAction.Right or PadAction.NextTab:
                View.Vibrate(0.3, 60);
                if (!Last) Go(Slide + 1); else if (action == PadAction.Confirm) Close();
                break;
            case PadAction.Left or PadAction.PrevTab: if (Slide > 0) { View.Vibrate(0.2, 50); Go(Slide - 1); } break;
            case PadAction.Menu when Last: World.Flash(); Save?.Invoke(Summary()); break;
        }
    }

    public override void Close(int fade = 500) { base.Close(fade); Score.Dispose(); }

    /// <summary>Eine Seite zum Teilen, 1080×1350 wie in sozialen Netzen üblich.</summary>
    internal RenderTargetBitmap Summary()
    {
        var y = _year;
        var facts = new WrapPanel { ItemSpacing = 60, LineSpacing = 26 };
        void Fact(string value, string label) => facts.Children.Add(Ui.Column(0, Ui.Text(value, 62, Colors.White, FontWeight.Bold), Ui.Text(label, 26, Color.Parse("#B8C0E8"))));
        if (y.Seconds >= 60) Fact(Hours(y.Seconds), y.Lifetime ? "insgesamt gespielt" : "gespielt");
        if (y.GamesPlayed > 0) Fact(y.GamesPlayed.ToString(De), y.GamesPlayed == 1 ? "Spiel" : "Spiele");
        if (y.DaysPlayed > 0) Fact(y.DaysPlayed.ToString(De), y.DaysPlayed == 1 ? "Tag" : "Tage");
        if (y.Trophies.Count > 0) Fact(y.Trophies.Count.ToString("N0", De), y.Trophies.Count == 1 ? "Trophäe" : "Trophäen");
        var top = Ui.Column(18);
        foreach (var (i, (game, seconds)) in y.Top.Index())
            top.Children.Add(new Panel { Children = { Ui.Text((i + 1).ToString(), 36, Color.Parse("#B8C0E8")).At(HorizontalAlignment.Left, VerticalAlignment.Center), Ui.Text(game.Title, 36, Colors.White, i == 0 ? FontWeight.Bold : FontWeight.Normal, 640).At(HorizontalAlignment.Left, VerticalAlignment.Center, new Thickness(54, 0, 0, 0)), Ui.Text(Hours(seconds), 32, Color.Parse("#B8C0E8")).At(HorizontalAlignment.Right, VerticalAlignment.Center) } });
        var style = Ui.Text(y.Style, 58, Color.Parse("#FF9CC8"), FontWeight.Bold);
        var card = new Border
        {
            Width = 1080, Height = 1350, Padding = new Thickness(90),
            Background = new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(1, 1, RelativeUnit.Relative),
                GradientStops = { new GradientStop(Color.Parse("#3A2288"), 0), new GradientStop(Color.Parse("#0B1030"), 0.55), new GradientStop(Color.Parse("#501038"), 1) }
            },
            Child = new Panel
            {
                Children =
                {
                    Ui.Column(44, Ui.Column(0, Ui.Text($"Das Jahr von {_name}", 40, Color.Parse("#B8C0E8")), Ui.Text(y.Year.ToString(), 150, Colors.White, FontWeight.Bold)), facts, top, style).At(HorizontalAlignment.Stretch, VerticalAlignment.Top),
                    Ui.Text("Gameview", 28, Color.Parse("#8890C0"), FontWeight.Medium).At(HorizontalAlignment.Left, VerticalAlignment.Bottom)
                }
            }
        };
        Avalonia.Controls.Documents.TextElement.SetFontFamily(card, FontFamily.Default);
        card.Measure(new Size(1080, 1350));
        card.Arrange(new Rect(0, 0, 1080, 1350));
        var image = new RenderTargetBitmap(new PixelSize(1080, 1350));
        image.Render(card);
        return image;
    }
}
