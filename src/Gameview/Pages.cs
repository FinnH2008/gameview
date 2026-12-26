using Avalonia;
using Avalonia.Animation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Gameview.Core;
using Gameview.Capture;
using Gameview.Core.Host;
using Gameview.Core.Library;
using Gameview.Core.Online;

namespace Gameview;

public abstract class Page(MainView view)
{
    protected MainView View { get; } = view;
    protected AppModel Model => View.Model;
    protected Skin Skin => View.Skin;
    public abstract Control Build();
    public abstract IEnumerable<(PadAction, string)> Hints();
    public virtual bool Handle(PadAction action) => false;
    /// <summary>Kommt vor der gewöhnlichen Navigation dran. true: Die Seite hat sich selbst bewegt.</summary>
    public virtual bool Step(PadAction action) => false;
    public virtual void Tick() { }
    public virtual string? FirstKey => null;
    /// <summary>Steht unten links neben der Tastenhilfe.</summary>
    public Control? Foot { get; protected set; }

    protected virtual Game? FocusedGame => (View.Nav.Current as GameTile)?.Game;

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
            Ui.Row(18, Ui.Button(Skin, T("Neu suchen"), View.Rescan, "search", true), Ui.Button(Skin, T("Spiel hinzufügen"), View.AddGame, "plus")))
            .At(HorizontalAlignment.Left, VerticalAlignment.Center, new Thickness(100, 0));
    }
}

public sealed class HomePage(MainView view) : Page(view)
{
    private const double Edge = 100;
    private TextBlock _title = new(), _meta = new(), _label = new(), _time = new(), _last = new();
    private Shelf? _main;
    private Game? _selected;
    // Was zum gewählten Spiel erst nachgeladen wird
    private Panel _cups = new(), _shots = new();
    private TextBlock _friends = new(), _friendsMore = new();
    private int _asked;

    public override Control Build()
    {
        var games = Model.Visible.OrderByDescending(g => g.LastPlayed ?? DateTime.MinValue).ToList();
        Foot = null;
        _selected = null;
        _main = null;
        if (games.Count == 0)
            return Model.Scanning ? new Panel() : Empty(T("Noch keine Spiele gefunden"),
                T("Gameview sucht in Steam, Epic Games, Xbox, GOG, Ubisoft Connect, EA App und Battle.net. Installiere dort ein Spiel oder füge eine .exe selbst hinzu."));

        _title = Ui.Text("", Skin.Layout switch { HomeLayout.Spotlight => 76, HomeLayout.Rows => 60, HomeLayout.Strip => 48, _ => 36 }, Skin.Text, Skin.TitleWeight, 1250);
        _title.HorizontalAlignment = HorizontalAlignment.Left;
        _meta = Ui.Text("", 24, Skin.Muted);
        _label = Ui.Text("", 26, Skin.Text, FontWeight.Medium, 900);
        (_time, _last) = (Ui.Text("", 26, Skin.Text, FontWeight.Medium), Ui.Text("", 26, Skin.Text, FontWeight.Medium));
        (_cups, _shots, _friends, _friendsMore) = (new(), new(), Ui.Text("", 38, Skin.Text, Skin.TitleWeight, 370), Ui.Text("", 21, Skin.Muted, maxWidth: 370));
        var page = Skin.Layout switch
        {
            HomeLayout.Rows => Slits(games),
            HomeLayout.Dashboard => Dashboard(games),
            HomeLayout.Spotlight => Spotlight(games),
            HomeLayout.Strip => Strip(games),
            _ => Center(games)
        };
        if (Skin.Layout != HomeLayout.Rows) Select(games[0]);
        return page;
    }

    private void Select(Game? game)
    {
        _selected = game;
        _title.Text = _label.Text = game?.Title ?? T("Alle Spiele");
        var played = game is null ? "" : Ui.PlayTime(game.PlaySeconds);
        var last = game?.LastPlayed is { } l ? T("Zuletzt ") + Ui.Ago(l) : null;
        var gap = Skin.Layout == HomeLayout.Rows ? "       " : "   ·   ";
        _meta.Text = game is null ? T($"{Model.Visible.Count()} Spiele in deiner Bibliothek")
            : Skin.Layout == HomeLayout.Spotlight ? string.Join("   ·   ", new[] { game.From, Playing(game) }.OfType<string>())
            : string.Join(gap, new[] { game.From, played, last, Skin.Layout == HomeLayout.Strip ? null : Playing(game) }.OfType<string>());
        _time.Text = game is null ? "–" : played;
        _last.Text = game?.LastPlayed is { } d ? (Skin.Layout == HomeLayout.Strip ? T("Zuletzt ") : "") + Ui.Ago(d) : Skin.Layout == HomeLayout.Strip ? T("Noch nicht gespielt") : "–";
        // Im Switch-Stil wandert der Name mit der Kachel mit
        if (Skin.Layout == HomeLayout.Center && _main is not null) _title.Margin = new Thickness(Edge + 10 + Math.Min(_main.SelectedX, 1000), 0, 0, 0);
        View.Backdrop.Show(game);
        View.Music?.Want(game);
        More(game);
    }

    /// <summary>Wer von den Freunden das Spiel gerade spielt.</summary>
    private string? Playing(Game game)
    {
        var who = View.Playing(game).Select(f => f.Name).ToList();
        return who.Count switch { 0 => null, 1 => who[0] + T(" spielt gerade"), 2 => T($"{who[0]} und {who[1]} spielen gerade"), _ => T($"{who[0]} und {who.Count - 1} weitere spielen gerade") };
    }

    /// <summary>Trophäen und Aufnahmen liegen auf der Platte. Beim schnellen Blättern wird nicht jedes Spiel gelesen.</summary>
    private async void More(Game? game)
    {
        var number = ++_asked;
        if (Skin.Layout is HomeLayout.Dashboard or HomeLayout.Center) return;
        var online = Model.Friends.Where(f => f.State is FriendState.Online or FriendState.InGame).ToList();
        _friends.Text = online.Count == 0 ? T("Niemand da") : $"{online.Count} online";
        _friendsMore.Text = (game is null ? null : Playing(game)) ?? (online.FirstOrDefault(f => f.Game is not null) is { } f ? T($"{f.Name} spielt {f.Game}") : online.Count == 0 ? T("Schau später wieder vorbei") : T("Gerade spielt niemand"));
        if (_cups.Children.Count == 0) { Cups([]); Shots([]); }
        await Task.Delay(220);
        if (number != _asked) return;
        var list = game is null ? [] : await Model.Trophies(game);
        if (number != _asked) return;
        Cups(list);
        if (Skin.Layout != HomeLayout.Strip) return;
        var shots = Model.Demo && Captures.Root is null ? [] : await Task.Run(() => Captures.List(game?.Title));
        if (number == _asked) Shots(shots);
    }

    private void Cups(IReadOnlyList<Trophy> list)
    {
        _cups.Children.Clear();
        var won = list.Count(t => t.Unlocked is not null);
        var share = list.Count == 0 ? 0 : (double)won / list.Count;
        var count = list.Count == 0 ? T("Keine") : T($"{won} von {list.Count}");
        Cup Sign(double size) => new(size, share >= 1 ? Metal.Platinum : Metal.Gold, won > 0, Skin.Muted);
        switch (Skin.Layout)
        {
            case HomeLayout.Spotlight:
                _cups.Children.Add(Ui.Text(T("Trophäen"), 20, Skin.Muted).At(HorizontalAlignment.Left, VerticalAlignment.Top));
                _cups.Children.Add(Ui.Text(count, 26, Skin.Text, FontWeight.Medium).At(HorizontalAlignment.Left, VerticalAlignment.Bottom));
                _cups.Children.Add(Decor.Ring(92, 7, share, Brushes.White, Ui.Brush(Colors.White, 0.18), Sign(42)).At(HorizontalAlignment.Right, VerticalAlignment.Center));
                break;
            case HomeLayout.Strip:
                _cups.Children.Add(Ui.Text(count, 38, Skin.Text, Skin.TitleWeight).At(HorizontalAlignment.Left, VerticalAlignment.Top));
                _cups.Children.Add(Decor.Bar(300, 6, share, Brushes.White, Ui.Brush(Colors.White, 0.25), 0).At(HorizontalAlignment.Left, VerticalAlignment.Bottom, new Thickness(0, 0, 0, 10)));
                break;
            case HomeLayout.Rows:
                if (list.Count > 0) _cups.Children.Add(Ui.Row(18, Ui.Text(T($"{won} von {list.Count} Trophäen"), 26, Decor.Alpha(Blick.Bone, 0.86)), Blick.Ticks(won, list.Count)));
                break;
            default:
                if (list.Count == 0) break;
                var words = Ui.Column(0, Ui.Text(count, 28, Skin.Text, FontWeight.Bold), Ui.Text(T("Trophäen"), 21, Skin.Muted));
                words.VerticalAlignment = VerticalAlignment.Center;
                foreach (var line in words.Children) line.HorizontalAlignment = HorizontalAlignment.Right;
                _cups.Children.Add(Ui.Row(22, words, Decor.Ring(104, 9, share, Decor.Fade(Color.Parse("#FFE2A8"), Color.Parse("#D08A30")), Ui.Brush(Colors.White, 0.14), Sign(50))));
                break;
        }
    }

    private void Shots(IReadOnlyList<CaptureItem> list)
    {
        _shots.Children.Clear();
        _shots.Children.Add(Ui.Text(list.Count == 0 ? T("Keine") : list.Count == 1 ? T("1 Bild") : list.Count.ToString(), 38, Skin.Text, Skin.TitleWeight).At(HorizontalAlignment.Left, VerticalAlignment.Top));
        _shots.Children.Add(Ui.Text(list.Count == 0 ? T("Share-Taste im Spiel drücken") : T("Neueste: ") + Ui.Ago(list[0].Taken), 21, Skin.Muted, maxWidth: 370).At(HorizontalAlignment.Left, VerticalAlignment.Bottom));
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
        yield return (T("Favoriten"), games.Where(g => g.Favorite).ToList());
        foreach (var f in Model.Config.Folders) yield return (f.Name, games.Where(g => f.Games.Contains(g.Id)).ToList());
        foreach (var store in games.GroupBy(g => g.From).OrderByDescending(g => g.Count()))
            yield return (store.Key, store.OrderBy(g => g.Title, StringComparer.CurrentCultureIgnoreCase).ToList());
    }

    private Control Heading(string text)
    {
        var label = Ui.Text(text, 25, Skin.Text, FontWeight.SemiBold);
        label.Margin = new Thickness(Edge + 8, 0, 0, 0);
        return label;
    }

    // Gameview: ein Band aus Spalten, die Gruppen liegen übereinander wie Lamellen
    private List<(string Title, List<Game> Games)> _groups = [];
    private int _group;
    private readonly Dictionary<string, string> _places = []; // welches Spiel in einer Gruppe zuletzt offen war
    private ContentControl _stage = new();
    private StackPanel _names = Ui.Row(34);
    private const double Room = 980;
    private double _shift;

    private Control Slits(List<Game> games)
    {
        var before = _groups.Count > _group ? _groups[_group].Title : null;
        _groups = [.. Groups(games).Prepend((T("Zuletzt gespielt"), games.Where(g => g.LastPlayed is not null).ToList())).Where(g => g.Item2.Count > 0)];
        _group = Math.Max(0, _groups.FindIndex(g => g.Title == before));
        _stage = new ContentControl();
        (_names, _shift) = (Ui.Row(34), 0);
        foreach (var (i, (title, _)) in _groups.Index())
        {
            var item = new NavItem { Key = "group:" + title, Group = "groups", Framed = false, Padding = new Thickness(0, 6), Confirm = () => Turn(i) };
            item.Look = on => item.Child = Blick.Word(title, 23, i == _group, i == _group || on ? Blick.Bone : Blick.Ash);
            item.Look(false);
            _names.Children.Add(item);
        }
        Fill(View.Arriving);
        (_meta.FontSize, _meta.Foreground) = (26, Ui.Brush(Blick.Bone, 0.86));
        var facts = Ui.Row(44, _meta, _cups).At(HorizontalAlignment.Left, VerticalAlignment.Top, new Thickness(Edge, 806, 0, 0));
        var names = _names;
        // Was nicht ganz in die Zeile passt, bleibt weg, statt mitten im Wort zu enden
        names.LayoutUpdated += (_, _) => { foreach (var n in names.Children) n.Opacity = n.Bounds.Right - _shift > Room || n.Bounds.X < _shift ? 0 : 1; };
        Foot = new Border { Width = Room, ClipToBounds = true, Child = names };
        return new Panel { Children = { _stage.At(HorizontalAlignment.Stretch, VerticalAlignment.Top, new Thickness(0, 14, 0, 0)), facts } };
    }

    private void Fill(bool enter)
    {
        var (title, games) = _groups[_group];
        var band = new Band(640, 140);
        foreach (var g in games.Take(40))
            band.Add(g, new NavItem { Key = title + g.Id, Tag = g, Confirm = () => View.Launch(g), OnFocus = () => { _places[title] = g.Id; Select(g); } });
        band.Scrolled += i => View.Nav.Focus(i);
        band.Begin(_places.TryGetValue(title, out var id) ? Math.Max(0, games.FindIndex(g => g.Id == id)) : 0, enter);
        _stage.Content = band;
        
    }

    /// <summary>Zu einer anderen Gruppe umblättern.</summary>
    private void Turn(int group)
    {
        _group = group;
        Fill(true);
        foreach (var n in _names.Children.OfType<NavItem>()) n.Look!(false);
        View.UpdateLayout();
        View.Nav.Focus(((Band)_stage.Content!).Selected);
        // Der gewählte Name bleibt immer im Blick
        var item = _names.Children[group];
        _shift = Math.Max(0, item.Bounds.Right - Room);
        _names.RenderTransform = Ui.Translate(-_shift);
        View.RefreshHints();
    }

    public override bool Step(PadAction action)
    {
        if (Skin.Layout != HomeLayout.Rows || View.Nav.Current?.Shelf is not Band) return false;
        var next = _group + (action == PadAction.Down ? 1 : action == PadAction.Up ? -1 : 0);
        if (next == _group || next < 0 || next >= _groups.Count) return false;
        Turn(next);
        return true;
    }

    /// <summary>Quadratische Kacheln über dem Hintergrundbild, darunter breite Karten.</summary>
    private Control Dashboard(List<Game> games)
    {
        var head = Ui.Column(4, _title, _meta);
        head.Margin = new Thickness(Edge + 8, 0, 0, 0);
        _meta.Foreground = Ui.Brush(Decor.Mix(Skin.Muted, Skin.Text, 0.75));
        // Weicher Schatten hinter dem Titel, falls das Bild des Spiels dort hell ist
        var shade = new Border { Width = 1700, Height = 420, Background = Decor.Glow(Colors.Black, 0.62), IsHitTestVisible = false };
        Canvas.SetLeft(shade, -420);
        Canvas.SetTop(shade, -160);
        var rows = new StackPanel { Spacing = 34, Margin = new Thickness(0, 190, 0, 60) };
        rows.Children.Add(Ui.Column(18, new Panel { Children = { new Canvas { Children = { shade } }, head } }, Single(games, 180, 268, 12, VerticalAlignment.Bottom)));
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
            Ui.Button(Skin, T("Spielen"), () => { if (_selected is { } g) View.Launch(g); else View.Open(1); }, "play", true, "play"),
            Ui.Button(Skin, T("Mehr"), () => { if (_selected is { } g) View.ShowGameMenu(g); }, "more", key: "more"));
        buttons.Margin = new Thickness(0, 26, 0, 0);
        Border Glass(double w, Control inside) => new() { Width = w, Height = 130, CornerRadius = new CornerRadius(16), Background = Ui.Brush(Skin.Panel), Padding = new Thickness(24, 20), Child = inside };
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
                Ui.Row(16, Glass(330, _cups), Fact(T("Spielzeit"), _time), Fact(T("Zuletzt gespielt"), _last)).At(HorizontalAlignment.Right, VerticalAlignment.Bottom, new Thickness(0, 0, Edge, 60))
            }
        };
    }

    private Control Strip(List<Game> games)
    {
        // Balken "Start" hängt an der gewählten Kachel, die immer links steht
        var start = new Border
        {
            Width = 330, Height = 58, Background = Ui.Brush(Skin.Ring, 0.92),
            Child = Ui.Text(T("Start", "Play"), 26, Color.Parse("#0A3C8C"), FontWeight.Medium).At(HorizontalAlignment.Center, VerticalAlignment.Center)
        };
        // Darunter vier Felder zum gewählten Spiel
        const double cell = 430;
        var row = Ui.Row(0);
        NavItem Field(string key, string icon, string label, Control value, Action run)
        {
            var item = new NavItem
            {
                Key = key, Width = cell, Height = 214, BorderThickness = new Thickness(0, 2, 0, 0), Padding = new Thickness(28, 24, 20, 24), Confirm = run,
                Child = new Panel { Children = { Ui.Row(14, Ui.Icon(icon, 27, Skin.Text), Ui.Text(label, 23, Skin.Text)).At(HorizontalAlignment.Left, VerticalAlignment.Top), value.At(HorizontalAlignment.Stretch, VerticalAlignment.Bottom) } }
            };
            var first = row.Children.Count == 0;
            item.Look = on =>
            {
                item.Background = on ? Decor.Fade(Color.Parse("#F01976D2"), Color.Parse("#D00D4DA6")) : Decor.Fade(Color.Parse("#70082B63"), Color.Parse("#30082B63"));
                item.BorderBrush = Ui.Brush(Colors.White, on ? 1 : 0.45);
            };
            item.Look(false);
            item.Margin = new Thickness(first ? 0 : 4, 0, 0, 0);
            return item;
        }
        Panel Two(TextBlock big, TextBlock small) => new() { Height = 92, Children = { big.At(HorizontalAlignment.Left, VerticalAlignment.Top), small.At(HorizontalAlignment.Left, VerticalAlignment.Bottom) } };
        (_cups.Height, _shots.Height) = (92, 92);
        (_time.FontSize, _time.FontWeight, _last.FontSize, _last.Foreground) = (38, Skin.TitleWeight, 21, Ui.Brush(Skin.Muted));
        void With(Action<Game> run) { if (_selected is { } g) run(g); else View.Open(1); }
        row.Children.Add(Field("home:trophies", "trophy", T("Trophäen"), _cups, () => With(View.OpenTrophies)));
        row.Children.Add(Field("home:time", "gauge", T("Spielzeit"), Two(_time, _last), () => With(g => View.ShowDetails(g))));
        row.Children.Add(Field("home:friends", "friends", T("Freunde"), Two(_friends, _friendsMore), View.ShowFriends));
        row.Children.Add(Field("home:gallery", "camera", T("Aufnahmen"), _shots, () => View.ShowGallery(_selected)));
        return new Panel
        {
            Children =
            {
                Single(games, 200, 330, 12, VerticalAlignment.Top).At(HorizontalAlignment.Stretch, VerticalAlignment.Top, new Thickness(Edge, 60, 0, 0)),
                start.At(HorizontalAlignment.Left, VerticalAlignment.Top, new Thickness(Edge, 390, 0, 0)),
                Ui.Column(6, _title, _meta).At(HorizontalAlignment.Left, VerticalAlignment.Top, new Thickness(Edge + 362, 290, 0, 0)),
                row.At(HorizontalAlignment.Left, VerticalAlignment.Bottom, new Thickness(Edge, 0, 0, 56))
            }
        };
    }

    private Control Center(List<Game> games)
    {
        _title.Foreground = Ui.Brush(Skin.Accent);
        _title.Transitions = [new ThicknessTransition { Property = Layoutable.MarginProperty, Duration = Ui.Span(180), Easing = new Avalonia.Animation.Easings.CubicEaseOut() }];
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

    protected override Game? FocusedGame => View.Nav.Current?.Shelf is Band ? _selected : base.FocusedGame;

    public override bool Handle(PadAction action)
    {
        if (Skin.Layout == HomeLayout.Rows && _groups.Count > 1 && action is PadAction.PrevFilter or PadAction.NextFilter)
        {
            Turn((_group + (action == PadAction.NextFilter ? 1 : _groups.Count - 1)) % _groups.Count);
            return true;
        }
        return HandleGame(action, FocusedGame ?? (View.Nav.Current?.Key is "play" or "more" ? _selected : null));
    }

    public override IEnumerable<(PadAction, string)> Hints() =>
        View.Nav.Current?.Key.StartsWith("home:") == true ? [(PadAction.Confirm, T("Öffnen")), (PadAction.Search, T("Suche"))] :
        Model.Visible.Any() ? [(PadAction.Confirm, T("Starten")), (PadAction.Favorite, T("Favorit")), (PadAction.Menu, T("Mehr")), (PadAction.Search, T("Suche"))] : [(PadAction.Confirm, T("Auswählen"))];
}
