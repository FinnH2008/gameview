using Avalonia;
using Avalonia.Animation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Gameview.Core;
using Gameview.Core.Host;

namespace Gameview;

public abstract class Page(MainView view)
{
    protected MainView View { get; } = view;
    protected AppModel Model => View.Model;
    protected Skin Skin => View.Skin;
    public abstract Control Build();
    public abstract IEnumerable<(PadAction, string)> Hints();
    public virtual bool Handle(PadAction action) => false;
    public virtual void Tick() { }
    public virtual string? FirstKey => null;

    protected Game? FocusedGame => (View.Nav.Current as GameTile)?.Game;

    protected bool HandleGame(PadAction action, Game? game)
    {
        if (game is null) return false;
        if (action == PadAction.Favorite && !game.Installed) return true;
        if (action == PadAction.Favorite) { View.ToggleFavorite(game); return true; }
        if (action == PadAction.Menu) { View.ShowGameMenu(game); return true; }
        return false;
    }

    protected static ScrollViewer Scroll(Control content) => Decor.Rolling(content);

    protected Control Empty(string title, string text)
    {
        var t = Ui.Text(text, 25, Skin.Muted, maxWidth: 820);
        t.TextWrapping = TextWrapping.Wrap;
        return Ui.Column(22, Ui.Text(title, 46, Skin.Text, FontWeight.Bold), t,
            Ui.Row(18, Ui.Button(Skin, "Neu suchen", View.Rescan, "search", true), Ui.Button(Skin, "Spiel hinzufügen", View.AddGame, "plus")))
            .At(HorizontalAlignment.Left, VerticalAlignment.Center, new Thickness(100, 0));
    }
}

public sealed class HomePage(MainView view) : Page(view)
{
    private const double Edge = 100;
    private TextBlock _title = new(), _meta = new(), _label = new(), _time = new(), _last = new();
    private Shelf? _main;
    private Game? _selected;

    public override Control Build()
    {
        var games = Model.Visible.OrderByDescending(g => g.LastPlayed ?? DateTime.MinValue).ToList();
        _selected = null;
        _main = null;
        if (games.Count == 0)
            return Model.Scanning ? new Panel() : Empty("Noch keine Spiele gefunden",
                "Gameview sucht in Steam, Epic Games, Xbox, GOG, Ubisoft Connect, EA App und Battle.net. Installiere dort ein Spiel oder füge eine .exe selbst hinzu.");

        _title = Ui.Text("", Skin.Layout switch { HomeLayout.Spotlight => 76, HomeLayout.Rows => 60, HomeLayout.Strip => 48, _ => 36 }, Skin.Text, Skin.TitleWeight, 1250);
        _title.HorizontalAlignment = HorizontalAlignment.Left;
        _meta = Ui.Text("", 24, Skin.Muted);
        _label = Ui.Text("", 26, Skin.Text, FontWeight.Medium, 900);
        (_time, _last) = (Ui.Text("", 26, Skin.Text, FontWeight.Medium), Ui.Text("", 26, Skin.Text, FontWeight.Medium));
        var page = Skin.Layout switch
        {
            HomeLayout.Rows => Rows(games),
            HomeLayout.Dashboard => Dashboard(games),
            HomeLayout.Spotlight => Spotlight(games),
            HomeLayout.Strip => Strip(games),
            _ => Center(games)
        };
        Select(games[0]);
        return page;
    }

    private void Select(Game? game)
    {
        _selected = game;
        _title.Text = _label.Text = game?.Title ?? "Alle Spiele";
        var played = game is null ? "" : Ui.PlayTime(game.PlaySeconds);
        var last = game?.LastPlayed is { } l ? "Zuletzt " + Ui.Ago(l) : null;
        _meta.Text = game is null ? $"{Model.Visible.Count()} Spiele in deiner Bibliothek"
            : Skin.Layout == HomeLayout.Spotlight ? game.Store
            : string.Join("   ·   ", new[] { game.Store, played, last }.OfType<string>());
        _time.Text = game is null ? "–" : played;
        _last.Text = game?.LastPlayed is { } d ? Ui.Ago(d) : "–";
        // Im Switch-Stil wandert der Name mit der Kachel mit
        if (Skin.Layout == HomeLayout.Center && _main is not null) _title.Margin = new Thickness(Edge + 10 + Math.Min(_main.SelectedX, 1000), 0, 0, 0);
        View.Backdrop.Show(game);
        View.Music?.Want(game);
    }

    private GameTile Tile(Game game, string row, double w, double h, bool grow, bool wide = false) =>
        new(Skin, game, w, h, grow, wide: wide) { Key = row + game.Id, Confirm = () => View.Launch(game), OnFocus = () => Select(game) };

    private Shelf NewShelf(double small, double big, double aspect, double gap, VerticalAlignment align, bool center = false)
    {
        var shelf = new Shelf(small, big, aspect, gap, align, center) { Margin = new Thickness(Edge, 0, 0, 0) };
        shelf.Scrolled += i => View.Nav.Focus(i);
        return shelf;
    }

    private Shelf Single(List<Game> games, double small, double big, double gap, VerticalAlignment align, bool center = false)
    {
        var shelf = _main = NewShelf(small, big, 1, gap, align, center);
        foreach (var g in games.Take(14)) shelf.Add(Tile(g, "", big, big, false));
        var all = new Border { Background = Ui.Brush(Skin.Panel), Child = Ui.Icon("grid", small * 0.34, Skin.Text).At(HorizontalAlignment.Center, VerticalAlignment.Center) };
        // Rund wie "Alle Programme" im Vorbild
        shelf.Add(new GameTile(Skin, null, small, small, false, all, radius: Skin.Layout == HomeLayout.Center ? big / 2 : null)
            { Key = "all", Confirm = () => View.Open(1), OnFocus = () => Select(null) });
        return shelf;
    }

    /// <summary>Überschriften und Spiele aller weiteren Reihen.</summary>
    private IEnumerable<(string Title, List<Game> Games)> Groups(List<Game> games)
    {
        yield return ("Favoriten", games.Where(g => g.Favorite).ToList());
        foreach (var f in Model.Config.Folders) yield return (f.Name, games.Where(g => f.Games.Contains(g.Id)).ToList());
        foreach (var store in games.GroupBy(g => g.Store).OrderByDescending(g => g.Count()))
            yield return (store.Key, store.OrderBy(g => g.Title, StringComparer.CurrentCultureIgnoreCase).ToList());
    }

    private Control Heading(string text)
    {
        var label = Ui.Text(text, 25, Skin.Text, FontWeight.SemiBold);
        label.Margin = new Thickness(Edge + 8, 0, 0, 0);
        return label;
    }

    private Control Rows(List<Game> games)
    {
        const double w = 210, h = 315;
        var rows = new StackPanel { Spacing = 34, Margin = new Thickness(0, 14, 0, 60) };
        foreach (var (title, list) in Groups(games).Prepend(("Zuletzt gespielt", games.Where(g => g.LastPlayed is not null).ToList())))
        {
            if (list.Count == 0) continue;
            var shelf = NewShelf(w, w, h / w, 14, VerticalAlignment.Top);
            foreach (var g in list.Take(20)) shelf.Add(Tile(g, title, w, h, true));
            rows.Children.Add(Ui.Column(12, Heading(title), shelf));
        }
        var info = Ui.Column(8, _title, _meta).At(HorizontalAlignment.Left, VerticalAlignment.Bottom, new Thickness(Edge + 8, 0, 0, 26));
        var scroll = Scroll(rows);
        Grid.SetRow(scroll, 1);
        return new Grid { RowDefinitions = new RowDefinitions("230,*"), ClipToBounds = true, Children = { info, scroll } };
    }

    /// <summary>Quadratische Kacheln über dem Hintergrundbild, darunter breite Karten.</summary>
    private Control Dashboard(List<Game> games)
    {
        var head = Ui.Column(4, _title, _meta);
        head.Margin = new Thickness(Edge + 8, 0, 0, 0);
        var rows = new StackPanel { Spacing = 34, Margin = new Thickness(0, 190, 0, 60) };
        rows.Children.Add(Ui.Column(18, head, Single(games, 180, 268, 12, VerticalAlignment.Bottom)));
        foreach (var (title, list) in Groups(games))
        {
            if (list.Count == 0) continue;
            var shelf = NewShelf(384, 384, 0.56, 12, VerticalAlignment.Top);
            foreach (var g in list.Take(20)) shelf.Add(Tile(g, title, 384, 384 * 0.56, false, true));
            rows.Children.Add(Ui.Column(12, Heading(title), shelf));
        }
        return new Panel { ClipToBounds = true, Children = { Scroll(rows) } };
    }

    private Control Spotlight(List<Game> games)
    {
        var buttons = Ui.Row(18,
            Ui.Button(Skin, "Spielen", () => { if (_selected is { } g) View.Launch(g); else View.Open(1); }, "play", true, "play"),
            Ui.Button(Skin, "Mehr", () => { if (_selected is { } g) View.ShowGameMenu(g); }, "more", key: "more"));
        buttons.Margin = new Thickness(0, 26, 0, 0);
        Control Fact(string label, TextBlock value) => new Border
        {
            Width = 300, Height = 130, CornerRadius = new CornerRadius(16), Background = Ui.Brush(Skin.Panel), Padding = new Thickness(24, 20),
            Child = new Panel { Children = { Ui.Text(label, 20, Skin.Muted).At(HorizontalAlignment.Left, VerticalAlignment.Top), value.At(HorizontalAlignment.Left, VerticalAlignment.Bottom) } }
        };
        // Der Name steht neben der gewählten Kachel, unter den kleinen
        _label.At(HorizontalAlignment.Left, VerticalAlignment.Top, new Thickness(Edge + 186, 146, 0, 0));
        return new Panel
        {
            Children =
            {
                Single(games, 112, 168, 14, VerticalAlignment.Top).At(HorizontalAlignment.Stretch, VerticalAlignment.Top, new Thickness(Edge, 22, 0, 0)),
                _label,
                Ui.Column(10, _title, _meta, buttons).At(HorizontalAlignment.Left, VerticalAlignment.Bottom, new Thickness(Edge, 0, 0, 60)),
                Ui.Row(16, Fact("Spielzeit", _time), Fact("Zuletzt gespielt", _last)).At(HorizontalAlignment.Right, VerticalAlignment.Bottom, new Thickness(0, 0, Edge, 60))
            }
        };
    }

    private Control Strip(List<Game> games)
    {
        // Balken "Start" hängt an der gewählten Kachel, die immer links steht
        var start = new Border
        {
            Width = 330, Height = 58, Background = Ui.Brush(Skin.Ring, 0.92),
            Child = Ui.Text("Start", 26, Color.Parse("#0A3C8C"), FontWeight.Medium).At(HorizontalAlignment.Center, VerticalAlignment.Center)
        };
        return new Panel
        {
            Children =
            {
                Single(games, 200, 330, 12, VerticalAlignment.Top).At(HorizontalAlignment.Stretch, VerticalAlignment.Top, new Thickness(Edge, 60, 0, 0)),
                start.At(HorizontalAlignment.Left, VerticalAlignment.Top, new Thickness(Edge, 390, 0, 0)),
                Ui.Column(6, _title, _meta).At(HorizontalAlignment.Left, VerticalAlignment.Top, new Thickness(Edge + 362, 290, 0, 0))
            }
        };
    }

    private Control Center(List<Game> games)
    {
        _title.Foreground = Ui.Brush(Skin.Accent);
        _title.Transitions = [new ThicknessTransition { Property = Layoutable.MarginProperty, Duration = TimeSpan.FromMilliseconds(180), Easing = new Avalonia.Animation.Easings.CubicEaseOut() }];
        _meta.Margin = new Thickness(Edge + 10, 8, 0, 0);
        return new Panel
        {
            Children =
            {
                Ui.Column(14, _title, Single(games, 340, 340, 12, VerticalAlignment.Top, true), _meta)
                    .At(HorizontalAlignment.Stretch, VerticalAlignment.Center, new Thickness(0, 0, 0, 10))
            }
        };
    }

    public override bool Handle(PadAction action) => HandleGame(action, FocusedGame ?? (View.Nav.Current?.Key is "play" or "more" ? _selected : null));

    public override IEnumerable<(PadAction, string)> Hints() =>
        Model.Visible.Any() ? [(PadAction.Confirm, "Starten"), (PadAction.Favorite, "Favorit"), (PadAction.Menu, "Mehr"), (PadAction.Search, "Suche")] : [(PadAction.Confirm, "Auswählen")];
}
