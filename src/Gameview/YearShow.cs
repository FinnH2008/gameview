using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Gameview.Core;
using SkiaSharp;

namespace Gameview;

/// <summary>„Dein Jahr“: die schönsten Momente nacheinander. Wie sie aussehen, bestimmt <see cref="YearLook"/>.</summary>
public sealed class YearShow : LightShow
{
    private readonly YearReview _year;
    private readonly string _name;
    private readonly Func<GlyphSet> _glyphs;
    private readonly List<Action> _slides = [];
    private readonly TextBlock _title = Line(58, 1), _sub = Line(28, 0.8, FontWeight.Normal);
    private readonly StackPanel _dots = Ui.Row(12);
    private readonly YearLook _look;
    private readonly Control _words;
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

    private static CultureInfo Culture => Lang.Culture;
    private static SKColor C(uint rgb) => new(0xFF000000 | rgb);

    public YearShow(MainView view, YearReview year, string name, Func<GlyphSet> glyphs, Func<double>? clock = null) : base(view, clock, 120)
    {
        (_year, _name, _glyphs) = (year, name, glyphs);
        _look = new YearLook(view.Skin, After, () => Now);
        World.Spark = false;
        (World.Ground, World.Shade) = (_look.Ground, _look.Shade);
        _words = _look.Words(_title, _sub);
        if (view.Skin.Id is "xbox" or "ps4") _hints.At(HorizontalAlignment.Left, VerticalAlignment.Bottom, new Thickness(view.Skin.Id == "xbox" ? 110 : 160, 0, 0, 62));
        var shade = new Border
        {
            Height = 460, VerticalAlignment = VerticalAlignment.Bottom, IsHitTestVisible = false,
            Background = new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
                GradientStops = { new GradientStop(Color.Parse("#00000004"), 0), new GradientStop(Color.Parse("#D0000004"), 1) }
            }
        };
        if (_look.Paper is { } paper) { Bare = true; Children.Add(paper); }
        else if (_look.Flat)
        {
            (Bare, Background) = (true, Ui.Brush(Blick.Ink));
            Avalonia.Controls.Documents.TextElement.SetFontFamily(this, Blick.Body);
            _hints.At(HorizontalAlignment.Right, VerticalAlignment.Bottom, new Thickness(0, 0, Blick.Edge - 26, 42));
        }
        else Children.Add(shade);
        Children.AddRange([_middle, _words, _dots, _hints]);
        Plan();
        PointerPressed += (_, e) => { e.Handled = true; Handle(e.GetCurrentPoint(this).Properties.IsRightButtonPressed ? PadAction.Left : PadAction.Confirm); };
        Score.Silent = !view.Model.Config.Sound;
        (Score.Heartbeat, Score.Pulse) = (false, true);
        Score.Start();
        Go(0);
    }

    internal static string Hours(long seconds) => seconds < 3600 ? T($"{seconds / 60} Min.") : T($"{(seconds / 3600).ToString("N0", Culture)} Std.");

    private void Plan()
    {
        var y = _year;
        _slides.Add(() =>
        {
            Look(Part.Year, [0, 7, 12, 16]);
            Figure(y.Year.ToString(), Part.Year);
            Say(T($"Dein Jahr, {_name}."), y.Lifetime || y.Since is not { } since ? "" : T($"Gameview zählt seit dem {since.ToString(T("d. MMMM"), Culture)} mit."));
        });
        if (y.Seconds >= 60)
            _slides.Add(() =>
            {
                Look(Part.Hours, [-5, 2, 10, 14]);
                Figure(English && y.Seconds >= 7200 ? (y.Seconds / 3600).ToString("N0", Culture) + " HOURS" : Hours(y.Seconds).ToUpper(Culture), Part.Hours);
                if (y.Lifetime) Say(T("So viel steckt in deinen Spielen."), T($"Gesamte Spielzeit von {Count(y.GamesPlayed, T("Spiel"), T("Spielen"))}, die du {y.Year} gespielt hast. Ab jetzt zählt Gameview jeden Tag mit."));
                else Say(T("So lange hast du gespielt."), T($"{Count(y.GamesPlayed, T("Spiel", "game"), T("Spiele", "games"))} an {Count(y.DaysPlayed, T("Tag"), T("Tagen"))}{(y.Seconds >= 48 * 3600 ? T($". Zusammen {(y.Seconds / 86400).ToString("N0", Culture)} volle Tage") : "")}."));
            });
        if (y.Top.Count > 2)
            _slides.Add(() =>
            {
                Look(Part.Games, [-7, 5, 9, 12]);
                var slide = Slide;
                var games = y.Top.Select(t => t.Game).ToList();
                if (_look.Points) Fly([.. games, .. games], () => Slide == slide); // zweimal, damit die Runde voll wird
                else Middle(_look.Flat ? YearSlits.Cards(games, (s, act) => After(s, () => { if (Slide == slide) act(); })) : _look.Cards(games));
                Say(T($"Diese {y.Top.Count} haben dein Jahr geprägt."), "");
            });
        if (y.Top.Count > 0)
            _slides.Add(() =>
            {
                Look(Part.Best, [0, 7, 14, 16]);
                World.Burst(0, -0.2);
                World.Flash();
                Score.Impact();
                View.Vibrate(0.8, 400);
                var (game, seconds) = y.Top[0];
                Middle(_look.Flat ? YearSlits.Best(game) : _look.Best(game));
                Say(game.Title, y.Lifetime ? T($"Dein meistgespieltes Spiel: insgesamt {Hours(seconds)}") : T($"Dein Spiel des Jahres: {Hours(seconds)}"));
            });
        if (y.Top.Count > 1)
            _slides.Add(() =>
            {
                Look(Part.List, [-3, 4, 9, 12]);
                Middle(_look.Flat ? YearSlits.Ranking(y.Top) : _look.Ranking(y.Top));
                Say(T("Deine Rangliste"), y.Lifetime ? T("Gesamte Spielzeit") : T($"Spielzeit {y.Year}"));
            });
        if (!y.Lifetime && y.DaysPlayed > 0)
            _slides.Add(() =>
            {
                Look(Part.Months, [5, 12, 16, 21]);
                Middle(_look.Flat ? YearSlits.Months(y.Months, y.Top.Count > 0 ? y.Top[0].Game : null) : _look.Months(y.Months));
                Say(y.Longest is { } l ? T($"Dein längster Tag: {l.Day.ToString(T("d. MMMM"), Culture)}") : T("Dein Rhythmus"),
                    $"{(y.Longest is { } d ? Hours(d.Seconds) + T(" an einem einzigen Tag. ") : "")}{(y.Weekday is { } w ? T($"Am liebsten spielst du {Weekday(w)}s.") : "")}");
            });
        if (y.Trophies.Count > 0)
            _slides.Add(() =>
            {
                Look(Part.Cups, [0, 4, 7, 12]);
                Figure(y.Trophies.Count.ToString("N0", Culture), Part.Cups);
                for (var i = 0; i < 6; i++) Score.Ring(i + 3, 0.12, i * 0.3 - 0.75);
                Say(y.Trophies.Count == 1 ? T("Trophäe freigeschaltet.") : T("Trophäen freigeschaltet."),
                    y.Rarest is { } r ? T($"Deine seltenste: „{r.Trophy.Name}“ in {r.Game}. Die haben nur {r.Trophy.Percent!.Value.ToString("0.#", Culture)} % aller Spieler.") : "");
            });
        _slides.Add(() =>
        {
            Look(Part.Style, [-7, 5, 9, 16]);
            Figure(y.Style, Part.Style);
            Say(T($"Dein Stil {y.Year}"), T($"Auf ein gutes {y.Year + 1}!"));
        });
    }

    /// <summary>Im Deutschen folgt „samstags“ klein, im Englischen „Saturdays“ groß.</summary>
    private static string Weekday(DayOfWeek day) => Culture.DateTimeFormat.GetDayName(day) is var name && English ? name : name.ToLower(Culture);
    private static string Count(int n, string one, string many) => $"{n.ToString("N0", Culture)} {(n == 1 ? one : many)}";

    private void Look(Part part, int[] chord)
    {
        var (shape, a, b) = _look.Scene(part);
        World.Tint(Color.Parse(a), Color.Parse(b));
        World.Morph(shape, 1.6, 0.8);
        _look.Paper?.Turn(_look.Sheet(part), part is Part.Year or Part.Best or Part.Cups or Part.Style);
        Score.Chord(chord);
        (Score.Pad, Score.Brightness) = (0.75, 0.6);
    }

    private void Figure(string text, Part part)
    {
        if (_look.Flat) { Middle(YearSlits.Number(text, part, _year)); return; }
        if (!_look.Points) { Middle(_look.Number(text)); return; }
        var (slide, (from, to)) = (Slide, _look.Tones(part));
        After(0.35, () => { if (Slide == slide) World.Form(IntroFigure.Text(text, C(from), C(to)), 1.8, 0.9); });
    }

    private void Middle(Control content)
    {
        if (_look.Flat) { _middle.Children.Add(Faded(content, 400)); After(0.1, () => content.Opacity = 1); return; }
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
        _sub.IsVisible = sub.Length > 0;
        After(0.5, () => _title.Opacity = 1);
        After(0.95, () => _sub.Opacity = 1);
    }

    private void Go(int slide)
    {
        if (slide < 0 || slide >= _slides.Count) return;
        Forget();
        World.DropCovers();
        _middle.Children.Clear();
        Slide = slide;
        _entered = Now;
        _look.Dots(_dots, _slides.Count, slide);
        _slides[slide]();
        Score.Ring(4, 0.14);
        Hints();
    }

    protected override void Tick() => _look.Paper?.InvalidateVisual();

    private bool Last => Slide == _slides.Count - 1;

    private void Hints()
    {
        _hints.Children.Clear();
        (PadAction Action, string Label)[] hints = Last ? [(PadAction.Confirm, T("Fertig")), (PadAction.Menu, T("Als Bild speichern")), (PadAction.Left, T("Zurück"))] : [(PadAction.Confirm, T("Weiter")), (PadAction.Back, T("Schließen"))];
        foreach (var (action, label) in hints)
        {
            _hints.Children.Add(action == PadAction.Left ? Ui.Icon("left", 30, Colors.White) : Ui.Glyph(action, _glyphs(), _look.Flat ? View.Skin : Skin.Get("ps5")));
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
        var (back, soft, accent) = _look.Card;
        var facts = new WrapPanel { ItemSpacing = 60, LineSpacing = 26 };
        void Fact(string value, string label) => facts.Children.Add(Ui.Column(0, Ui.Text(value, 62, Colors.White, FontWeight.Bold), Ui.Text(label, 26, soft)));
        if (y.Seconds >= 60) Fact(Hours(y.Seconds), y.Lifetime ? T("insgesamt gespielt") : T("gespielt"));
        if (y.GamesPlayed > 0) Fact(y.GamesPlayed.ToString(Culture), y.GamesPlayed == 1 ? T("Spiel", "game") : T("Spiele", "games"));
        if (y.DaysPlayed > 0) Fact(y.DaysPlayed.ToString(Culture), y.DaysPlayed == 1 ? T("Tag") : T("Tage"));
        if (y.Trophies.Count > 0) Fact(y.Trophies.Count.ToString("N0", Culture), y.Trophies.Count == 1 ? T("Trophäe") : T("Trophäen", "trophies"));
        var top = Ui.Column(18);
        foreach (var (i, (game, seconds)) in y.Top.Index())
            top.Children.Add(new Panel { Children = { Ui.Text((i + 1).ToString(), 36, soft).At(HorizontalAlignment.Left, VerticalAlignment.Center), Ui.Text(game.Title, 36, Colors.White, i == 0 ? FontWeight.Bold : FontWeight.Normal, 640).At(HorizontalAlignment.Left, VerticalAlignment.Center, new Thickness(54, 0, 0, 0)), Ui.Text(Hours(seconds), 32, soft).At(HorizontalAlignment.Right, VerticalAlignment.Center) } });
        var style = Ui.Text(y.Style, 58, accent, FontWeight.Bold);
        var card = new Border
        {
            Width = 1080, Height = 1350, Padding = new Thickness(90),
            Background = new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(1, 1, RelativeUnit.Relative),
                GradientStops = { new GradientStop(back[0], 0), new GradientStop(back[1], 0.55), new GradientStop(back[2], 1) }
            },
            Child = new Panel
            {
                Children =
                {
                    Ui.Column(44, Ui.Column(0, Ui.Text(T($"Das Jahr von {_name}"), 40, soft), Ui.Text(y.Year.ToString(), 150, Colors.White, FontWeight.Bold)), facts, top, style).At(HorizontalAlignment.Stretch, VerticalAlignment.Top),
                    Ui.Text("Gameview", 28, soft, FontWeight.Medium).At(HorizontalAlignment.Left, VerticalAlignment.Bottom)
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
