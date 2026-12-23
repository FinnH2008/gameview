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

    protected static ScrollViewer Scroll(Control content) => new()
    {
        Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        Transitions = [new VectorTransition { Property = ScrollViewer.OffsetProperty, Duration = TimeSpan.FromMilliseconds(200), Easing = new Avalonia.Animation.Easings.CubicEaseOut() }]
    };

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

public sealed class LibraryPage(MainView view) : Page(view)
{
    private const double TileW = 200, TileH = 300, Gap = 12;
    private const int Columns = 8;
    private const string Absent = "Nicht installiert";
    private const string FolderKey = "Ordner: "; // unterscheidet Ordner von Launchern mit demselben Namen
    private string _filter = "Alle";
    private bool _byTitle = true;
    private List<GameTile> _tiles = [];
    private TextBlock _info = new();

    private List<string> Filters()
    {
        var list = new List<string> { "Alle" };
        if (Model.Visible.Any(g => g.Favorite)) list.Add("Favoriten");
        list.AddRange(Model.Config.Folders.Select(f => FolderKey + f.Name));
        list.AddRange(Model.Visible.Select(g => g.Store).Distinct().Order());
        if (Model.NotInstalled.Count > 0) list.Add(Absent);
        if (Model.Games.Any(g => g.Hidden)) list.Add("Ausgeblendet");
        return list;
    }

    public override Control Build()
    {
        if (Model.Games.Count == 0 && Model.NotInstalled.Count == 0) return Empty("Deine Bibliothek ist leer", "Installiere ein Spiel in einem deiner Launcher oder füge eine .exe selbst hinzu.");
        var filters = Filters();
        if (!filters.Contains(_filter)) _filter = "Alle";

        var chips = new WrapPanel { ItemSpacing = 10, LineSpacing = 10 };
        foreach (var f in filters) chips.Children.Add(Chip(f.StartsWith(FolderKey) ? f[FolderKey.Length..] : f, f == _filter, () => { _filter = f; View.Rebuild("f:" + f); }, f, f.StartsWith(FolderKey) ? "folder" : f == Absent ? "download" : null));
        var folder = _filter.StartsWith(FolderKey) ? Model.Folder(_filter[FolderKey.Length..]) : null;
        var tools = Ui.Row(10,
            Chip(_byTitle ? "A bis Z" : "Zuletzt gespielt", false, () => { _byTitle = !_byTitle; View.Rebuild("f:sort"); }, "sort"));
        if (folder is not null)
            tools.Children.Insert(0, Chip("Ordner bearbeiten", false, () => View.EditFolder(folder, name => { _filter = name is null ? "Alle" : FolderKey + name; View.Rebuild(null); }), "folder-edit"));
        tools.VerticalAlignment = VerticalAlignment.Top;
        Grid.SetColumn(tools, 1);
        _info = Ui.Text(" ", 24, Skin.Muted);
        var head = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 30, Margin = new Thickness(108, 20, 100, 0), Children = { chips, tools } };
        _info.Margin = new Thickness(108, 16, 100, 8);
        Grid.SetRow(_info, 1);

        var games = _filter == Absent ? Model.NotInstalled : Model.Games
            .Where(g => _filter == "Ausgeblendet" ? g.Hidden : !g.Hidden)
            .Where(g => _filter is "Alle" or "Ausgeblendet" || (folder is not null ? folder.Games.Contains(g.Id) : _filter == "Favoriten" ? g.Favorite : g.Store == _filter));
        games = _byTitle ? games.OrderBy(g => g.Title, StringComparer.CurrentCultureIgnoreCase) : games.OrderByDescending(g => g.LastPlayed ?? DateTime.MinValue);

        _tiles = games.Select(g => new GameTile(Skin, g, TileW, TileH, true)
        {
            Key = g.Id, Confirm = () => View.Launch(g),
            OnFocus = () => { _info.Text = $"{g.Title}   ·   {g.Store}   ·   {(g.Installed ? Ui.PlayTime(g.PlaySeconds) : View.InstallState(g))}"; View.Music?.Want(g); }
        }).ToList();
        var grid = new WrapPanel { ItemSpacing = Gap, LineSpacing = Gap, Width = Columns * (TileW + Gap) - Gap, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(100, 14, 0, 60) };
        grid.Children.AddRange(_tiles);
        _info.Text = _tiles.Count == 0 ? "Keine Treffer" : _tiles.Count == 1 ? "1 Spiel" : $"{_tiles.Count} Spiele";

        var scroll = Scroll(grid);
        Grid.SetRow(scroll, 2);
        void Update() => LoadVisible(scroll);
        scroll.PropertyChanged += (_, e) => { if (e.Property == ScrollViewer.OffsetProperty || e.Property == ScrollViewer.ViewportProperty) Update(); };
        return new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,*"), ClipToBounds = true, Children = { head, _info, scroll } };
    }

    private void LoadVisible(ScrollViewer scroll)
    {
        for (var i = 0; i < _tiles.Count; i++)
        {
            var y = i / Columns * (TileH + Gap);
            _tiles[i].Art!.Show(y > scroll.Offset.Y - 700 && y < scroll.Offset.Y + scroll.Viewport.Height + 700);
        }
    }

    private NavItem Chip(string label, bool active, Action confirm, string? key = null, string? icon = null)
    {
        var item = new NavItem
        {
            Key = "f:" + (key ?? label), Group = "filter", Confirm = confirm, CornerRadius = new CornerRadius(Math.Min(Skin.Radius, 22)),
            Padding = new Thickness(20, 9), BorderThickness = new Thickness(3)
        };
        item.Look = on =>
        {
            item.Background = active ? Ui.Brush(Skin.Accent) : Ui.Brush(Skin.Panel);
            item.BorderBrush = on ? Ui.Brush(Skin.Ring) : Brushes.Transparent;
            var fg = active ? Skin.OnAccent : Skin.Text;
            var text = Ui.Text(label, 21, fg, FontWeight.Medium);
            item.Child = icon is null ? text : Ui.Row(10, Ui.Icon(icon, 20, fg), text);
        };
        item.Look(false);
        return item;
    }

    public override string? FirstKey => _tiles.FirstOrDefault()?.Key ?? "f:Alle";

    public override bool Handle(PadAction action)
    {
        if (action is PadAction.PrevFilter or PadAction.NextFilter && Model.Games.Count > 0)
        {
            var filters = Filters();
            _filter = filters[(filters.IndexOf(_filter) + (action == PadAction.NextFilter ? 1 : filters.Count - 1)) % filters.Count];
            View.Rebuild(null);
            return true;
        }
        return HandleGame(action, FocusedGame);
    }

    public override IEnumerable<(PadAction, string)> Hints() =>
        _filter == Absent
            ? [(PadAction.Confirm, "Installieren"), (PadAction.Menu, "Mehr"), (PadAction.PrevFilter, ""), (PadAction.NextFilter, "Filter"), (PadAction.Search, "Suche")]
            : [(PadAction.Confirm, "Starten"), (PadAction.Favorite, "Favorit"), (PadAction.Menu, "Mehr"), (PadAction.PrevFilter, ""), (PadAction.NextFilter, "Filter"), (PadAction.Search, "Suche")];
}

public sealed class PerformancePage(MainView view) : Page(view)
{
    private TextBlock _cpu = new(), _ram = new();
    private Border _cpuBar = new(), _ramBar = new();
    private TempInfo? _temp;
    private bool _busy;
    internal const string TempKey = "Alte temporäre Dateien löschen";

    public override Control Build()
    {
        var optimizer = Model.Optimizer;
        var status = Ui.Text(optimizer.Active ? "Optimierung läuft" : Model.Config.BoostMode == BoostMode.Off ? "Optimierung ist aus" : "Bereit für dein nächstes Spiel", 34, Skin.Text, FontWeight.Bold);
        var detail = Ui.Text(optimizer.Active
                ? optimizer.Actions.Count > 0 ? string.Join("\n", optimizer.Actions) : "Dein PC ist schon passend eingestellt."
                : "Sobald ein Spiel startet, bekommt es Vorrang. Danach stellt Gameview alles wieder zurück.", 22, Skin.Muted);
        detail.TextWrapping = TextWrapping.Wrap;
        (_cpu, _cpuBar, var cpu) = Meter("Prozessor");
        (_ram, _ramBar, var ram) = Meter("Arbeitsspeicher");
        var card = new Border
        {
            Background = Ui.Brush(Skin.Panel), CornerRadius = new CornerRadius(Math.Min(Skin.Radius, 20)), Padding = new Thickness(34, 30),
            Child = Ui.Column(26, Ui.Column(8, status, detail), cpu, ram)
        };
        var left = Ui.Column(16, card,
            Ui.Setting(Skin, TempKey, TempText(), () => "", CleanTemp));

        Action Toggle(Action<Config> change) => () =>
        {
            Model.Store.Update(change);
            _ = Task.Run(() => Model.Optimizer.Refresh(Model.Session.Phase != SessionPhase.Idle));
        };
        var right = Ui.Column(10,
            Heading("Optimierung"),
            Ui.Setting(Skin, "Wann optimieren", "", () => Model.Config.BoostMode switch { BoostMode.Off => "Nie", BoostMode.Always => "Immer, solange Gameview läuft", _ => "Beim Spielen" },
                Toggle(c => c.BoostMode = (BoostMode)(((int)c.BoostMode + 1) % 3))),
            Ui.Setting(Skin, "Energieplan Höchstleistung", "Mehr Takt, höherer Stromverbrauch. Fehlt der Plan (viele Notebooks), nimmt Gameview den Energiemodus „Beste Leistung“.", () => Model.Config.BoostPowerPlan, Toggle(c => c.BoostPowerPlan ^= true)),
            Ui.Setting(Skin, "Hintergrundprogramme drosseln", "Browser, Cloud-Speicher, Messenger und andere Launcher geben dem Spiel den Vortritt.", () => Model.Config.BoostBackground, Toggle(c => c.BoostBackground ^= true)),
            Ui.Setting(Skin, "Stark drosseln", "Schickt sie auf sparsame Prozessorkerne und lagert ihren Speicher zuerst aus. Ausschalten, wenn nebenbei ein Video laufen soll.", () => Model.Config.BoostStrong, Toggle(c => c.BoostStrong ^= true)),
            Ui.Setting(Skin, "Spielprozess bevorzugen", "Erhöht die Priorität des Spiels. Ausschalten, falls ein Anti-Cheat meckert.", () => Model.Config.BoostGameFirst, Toggle(c => c.BoostGameFirst ^= true)),
            Ui.Setting(Skin, "Alle Spiele erkennen", "Hilft auch bei Spielen, die du direkt in Steam oder vom Desktop startest, solange Gameview läuft.", () => Model.Config.DetectGames, () => Model.Store.Update(c => c.DetectGames ^= true)),
            Heading("Beim Spielstart schließen"));

        var running = Model.System.Processes().Select(p => p.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var apps = Optimizer.ClosableApps.Where(a => running.Contains(a.Key) || Model.Config.CloseApps.Contains(a.Key)).OrderBy(a => a.Value).ToList();
        foreach (var (exe, name) in apps)
            right.Children.Add(Ui.Setting(Skin, name, "", () => Model.Config.CloseApps.Contains(exe),
                () => Model.Store.Update(c => { if (!c.CloseApps.Remove(exe)) c.CloseApps.Add(exe); })));
        if (apps.Count == 0) right.Children.Add(Ui.Text("Gerade läuft kein Programm, das sich zu schließen lohnt.", 21, Skin.Muted));
        // Die rechte Spalte scrollt, deshalb liegt die Karte links nicht immer auf gleicher Höhe
        foreach (var item in right.Children.OfType<NavItem>()) item.LeftKey = TempKey;
        right.Margin = new Thickness(0, 20, 0, 60);

        var scroll = Scroll(right);
        Grid.SetColumn(scroll, 1);
        left.Margin = new Thickness(0, 74, 0, 0);
        if (_temp is null) Measure();
        Tick();
        return new Grid { ColumnDefinitions = new ColumnDefinitions("2*,3*"), ColumnSpacing = 50, Margin = new Thickness(100, 0), ClipToBounds = true, Children = { left, scroll } };
    }

    private Control Heading(string text)
    {
        var t = Ui.Text(text, 25, Skin.Text, FontWeight.SemiBold);
        t.Margin = new Thickness(4, 14, 0, 4);
        return t;
    }

    private (TextBlock, Border, Control) Meter(string label)
    {
        var value = Ui.Text("–", 24, Skin.Text, FontWeight.SemiBold);
        var bar = new Border { Background = Ui.Brush(Skin.Accent), CornerRadius = new CornerRadius(5), HorizontalAlignment = HorizontalAlignment.Left, Width = 0, Transitions = [Ui.Number(Layoutable.WidthProperty, 500)] };
        var track = new Border { Height = 10, CornerRadius = new CornerRadius(5), Background = Ui.Brush(Skin.Muted, 0.25), Child = bar };
        var head = new Panel { Children = { Ui.Text(label, 22, Skin.Muted).At(HorizontalAlignment.Left, VerticalAlignment.Center), value.At(HorizontalAlignment.Right, VerticalAlignment.Center) } };
        return (value, bar, Ui.Column(10, head, track));
    }

    public override void Tick()
    {
        void Set(Border bar, double share) => bar.Width = ((bar.Parent as Border)?.Bounds.Width ?? 0) * Math.Clamp(share, 0, 1);
        if (WindowsTools.CpuUsage() is { } cpu) { _cpu.Text = $"{cpu:N0} %"; Set(_cpuBar, cpu / 100); }
        if (WindowsTools.Memory() is { } m) { _ram.Text = $"{m.UsedGb:N1} von {m.TotalGb:N0} GB"; Set(_ramBar, m.UsedGb / m.TotalGb); }
    }

    private string TempText() => _temp switch
    {
        null => "Wird gemessen …",
        { Files: 0 } => "Nichts zu löschen. Es gibt keine Dateien, die älter als 7 Tage sind.",
        { } t => $"{Ui.Size(t.Bytes)} in {t.Files:N0} Dateien, älter als 7 Tage"
    };

    private async void Measure()
    {
        _temp = Model.Demo ? new TempInfo(1840, 2_600_000_000) : await Task.Run(() => new TempCleaner(TempCleaner.DefaultRoot).Measure());
        // Build() läuft gerade noch, deshalb erst danach neu zeichnen
        Dispatcher.UIThread.Post(() => View.RebuildIf(this));
    }

    private void CleanTemp()
    {
        if (_busy || _temp is not { Files: > 0 } t) return;
        View.Ask("Temporäre Dateien löschen?", $"{Ui.Size(t.Bytes)} werden endgültig gelöscht. Dateien, die gerade benutzt werden, bleiben erhalten.",
            ("Löschen", async () =>
            {
                _busy = true;
                var done = Model.Demo ? t : await Task.Run(() => new TempCleaner(TempCleaner.DefaultRoot).Clean());
                _busy = false;
                View.Toast($"{Ui.Size(done.Bytes)} freigegeben");
                _temp = Model.Demo ? new TempInfo(0, 0) : await Task.Run(() => new TempCleaner(TempCleaner.DefaultRoot).Measure());
                View.RebuildIf(this);
            }), ("Abbrechen", () => { }));
    }

    public override string FirstKey => "Wann optimieren";
    public override IEnumerable<(PadAction, string)> Hints() => [(PadAction.Confirm, "Ändern"), (PadAction.Back, "Zurück")];
}

public sealed class SettingsPage(MainView view) : Page(view)
{
    public override Control Build()
    {
        WrapPanel Cards()
        {
            var cards = new WrapPanel { ItemSpacing = 16, LineSpacing = 16, Margin = new Thickness(0, 0, 0, 12) };
            foreach (var s in Skin.All) cards.Children.Add(Card(s));
            return cards;
        }
        NavItem Row(string label, string text, Func<object> value, Action confirm) => Ui.Setting(Skin, label, text, value, confirm, "settings");

        Action Change(Action<Config> change, Action? after = null) => () => { Model.Store.Update(change); after?.Invoke(); };
        string[] glyphs = ["auto", "Xbox", "PlayStation", "PlayStation 4", "Switch", "Tastatur"];
        List<Control> Rows(int category) => category switch
        {
            0 => // Aussehen
            [
            Cards(),
            Row("Skins erleben", "Jeder Skin als eigene Welt zum Anfassen. Geht auch jederzeit über die Menü-Taste.", () => "", View.ChooseSkin),
            Row("Startanimation", "", () => Model.Config.BootAnimation, Change(c => c.BootAnimation ^= true)),
            Row("Ruhemodus", "Nach einer Weile ohne Eingabe schweben deine Spiele durch die Lichtpunkt-Welt.", () => Model.Config.IdleMinutes == 0 ? "Aus" : $"Nach {Model.Config.IdleMinutes} Min.",
                Change(c => c.IdleMinutes = c.IdleMinutes switch { 0 => 2, 2 => 5, 5 => 10, 10 => 20, _ => 0 })),
            Row("Vollbild", "", () => Model.Config.Fullscreen, Change(c => c.Fullscreen ^= true, View.ApplyFullscreen))
            ],
            1 => // Profile
            [
            Row("Profil wechseln", "Jedes Profil hat eigenen Skin, Favoriten, Ordner und Spielzeit.", () => "", View.ShowProfiles),
            Row("Name, Bild und Farbe", "", () => Model.Config.ProfileName, View.ShowProfile)
            ],
            2 => // Controller
            [
            Row("Tastensymbole", "Automatisch zeigt die Tasten des Geräts, das du gerade benutzt.", () => Model.Config.Glyphs == "auto" ? "Automatisch" : Model.Config.Glyphs,
                Change(c => c.Glyphs = glyphs[(Array.IndexOf(glyphs, c.Glyphs) + 1) % glyphs.Length], View.RefreshHints)),
            Row("Vibration", "", () => Model.Config.Vibration, Change(c => c.Vibration ^= true, () => View.Vibrate(0.5, 200))),
            Row("Adaptive Trigger im Menü", "Nur DualSense. Für Spiele stellst du sie auf der Spielseite ein.", () => Model.Config.MenuTriggers, Change(c => c.MenuTriggers ^= true)),
            Row("Home-Taste öffnet Gameview", "Holt Gameview auch während eines Spiels nach vorne." + (Model.Unix is null ? " Mit der Tastatur geht das über Strg+Alt+G." : ""), () => Model.Config.HomeButton, Change(c => c.HomeButton ^= true)),
            .. Model.Unix is null ? new[] { Row("Share-Taste für Screenshots und Clips", "Kurz drücken: Screenshot. Lange drücken: Clip starten und beenden. Auf der DualSense ist es die Stummtaste. Tastatur: Strg+Alt+S und Strg+Alt+R.", () => Model.Config.ShareButton, Change(c => c.ShareButton ^= true)) } : [],
            Row("Controller-Demo", "Bewegung, Vibration und Trigger ausprobieren.", () => "", () => View.PlayIntro(start: Chapter.Device))
            ],
            3 => // Ton
            [
            Row("Bedientöne", "Jeder Skin hat eigene Töne.", () => Model.Config.Sound, Change(c => c.Sound ^= true)),
            Row("Titelmusik", "Spielt die Musik des ausgewählten Spiels, aus dem Spielordner oder als Hörprobe von iTunes.", () => Model.Config.Music switch { 0 => "Aus", 1 => "Leise", 2 => "Mittel", _ => "Laut" },
                Change(c => c.Music = (c.Music + 1) % 4, () => View.Music?.Refresh()))
            ],
            4 => // Im Spiel
            Model.Unix is not null ?
            [
            Row("Anzeige im Spiel", "Bilder pro Sekunde, Screenshots und Clips gibt es bisher nur unter Windows.", () => "", () => { })
            ] :
            [
            Row("Anzeige im Spiel", "Bilder pro Sekunde und Temperatur in der Ecke. Bei Spielen im exklusiven Vollbild bleibt sie unsichtbar.", () => HudText(Model.Config.Hud),
                Change(c => c.Hud = (HudMode)(((int)c.Hud + 1) % 3))),
            Row("Clips mit Ton", "", () => Model.Config.ClipSound, Change(c => c.ClipSound ^= true))
            ],
            5 => // Spiele
            [
            Row("Neu suchen", Model.ScanErrors.Count > 0 ? "Letzte Suche mit Fehlern: " + string.Join("; ", Model.ScanErrors) : $"{Model.Games.Count} Spiele gefunden", () => "", View.Rescan),
            Row("Alte Konsolen", "Findet installierte Emulatoren wie RetroArch, Dolphin oder PCSX2 und deine Spiele dazu.", () => Model.Config.Retro, Change(c => c.Retro ^= true, View.Rescan)),
            Row("Ordner mit alten Spielen", Model.Config.RomFolders.Count == 0 ? "Ordner namens „ROMs“ findet Gameview selbst. Andere fügst du hier mit Maus oder Tastatur hinzu." : string.Join(", ", Model.Config.RomFolders), () => "", View.EditRomFolders),
            Row("Spiel hinzufügen", "Für Spiele ohne Launcher. Zum Auswählen der .exe brauchst du Maus oder Tastatur.", () => "", View.AddGame)
            ],
            6 => // Internet
            [
            Row("Bilder, Infos und Musik laden", "Sucht deine Spiele im Steam-Shop und bei iTunes. Übertragen werden nur Namen und Nummern deiner Spiele.", () => Model.Config.OnlineInfo,
                Change(c => c.OnlineInfo ^= true, () => { Model.LoadInfos(); View.Music?.Refresh(); })),
            Row("Steam-Freunde", "Zeigt, wer online ist, und meldet, wenn jemand ein Spiel startet.", () => Model.Config.Friends, Change(c => c.Friends ^= true))
            ],
            _ => // System
            [
            Row(Model.Unix is null ? "Mit Windows starten" : "Beim Anmelden starten", "Im Vordergrund fährt der PC direkt in Gameview hoch, wie eine Konsole. Im Hintergrund wartet es minimiert auf Spiele.", () => WindowsTools.Autostart switch { null => "Aus", "" => "Im Vordergrund", _ => "Im Hintergrund" },
                () => { if (!Model.Demo) WindowsTools.Autostart = WindowsTools.Autostart switch { null => "", "" => "--background", _ => null }; }),
            Row("Automatisch nach Updates suchen", "Installiert wird erst, wenn du zustimmst.", () => Model.Config.CheckUpdates, Change(c => c.CheckUpdates ^= true)),
            Row("Jetzt nach Updates suchen", $"Installiert ist Version {typeof(AppModel).Assembly.GetName().Version!.ToString(3)}", () => "", () => View.CheckUpdate(true)),
            Row("Einführung ansehen", "Noch einmal vom ersten Funken an.", () => "", () => View.PlayIntro())
            ],
        };

        var active = Math.Min(View.SettingsCategory, Categories.Length - 1);
        var tabs = new List<NavItem>();
        var content = new ContentControl { HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch };
        void Fill()
        {
            var list = Ui.Column(Skin.Flat ? 4 : 12);
            list.Margin = new Thickness(4, 4, 4, 40);
            list.Children.AddRange(Rows(active));
            foreach (var item in list.Children.Concat(list.Children.OfType<WrapPanel>().SelectMany(w => w.Children)).OfType<NavItem>()) item.LeftKey = "cat:" + active;
            content.Content = Scroll(list);
        }
        void Open(int category)
        {
            if (active == category) return;
            active = View.SettingsCategory = category;
            foreach (var t in tabs) t.Look!(t.Focused);
            Fill();
        }
        foreach (var (i, (name, icon)) in Categories.Index()) tabs.Add(Tab(i, name, icon, () => active == i, () => Open(i)));
        Fill();

        var side = Ui.Column(Skin.Flat ? 4 : 8);
        side.Children.AddRange(tabs);
        Grid.SetColumn(content, 1);
        // Die Liste endet am unteren Rand der Seite, nicht mitten in einer Zeile dahinter
        return new Grid { ColumnDefinitions = new ColumnDefinitions("400,*"), ColumnSpacing = 44, Margin = new Thickness(96, 14, 96, 0), ClipToBounds = true, Children = { side, content } };
    }

    internal static readonly (string Name, string Icon)[] Categories = [("Aussehen", "image"), ("Profile", "friends"), ("Controller", "pad"), ("Ton", "volume"), ("Im Spiel", "gauge"), ("Spiele", "grid"), ("Internet", "globe"), ("System", "settings")];

    private NavItem Tab(int index, string name, string icon, Func<bool> open, Action show)
    {
        var item = new NavItem
        {
            Key = "cat:" + index, RightGroup = "settings", Height = 72, BorderThickness = new Thickness(3), Padding = new Thickness(5, 0), CornerRadius = new CornerRadius(Math.Min(Skin.Radius, 16)),
            OnFocus = show, Confirm = () => View.Handle(PadAction.Right)
        };
        item.Look = on =>
        {
            var color = on && !Skin.Light ? Skin.OnAccent : on ? Colors.White : open() ? Skin.Text : Skin.Muted;
            item.Background = on ? Ui.Brush(Skin.Accent) : open() ? Ui.Brush(Skin.Muted, 0.18) : Brushes.Transparent;
            item.BorderBrush = on ? Ui.Brush(Skin.Ring) : Brushes.Transparent;
            item.Child = new Panel
            {
                Children =
                {
                    Ui.Row(20, Ui.Icon(icon, 28, color), Ui.Text(name, 26, color, open() ? FontWeight.SemiBold : FontWeight.Normal)).At(HorizontalAlignment.Left, VerticalAlignment.Center, new Thickness(18, 0, 0, 0)),
                    new Border { Width = 5, Height = 34, CornerRadius = new CornerRadius(3), Background = Ui.Brush(Skin.Light ? Skin.Accent : Skin.Ring), IsVisible = open() && !on }.At(HorizontalAlignment.Left, VerticalAlignment.Center)
                }
            };
        };
        item.Look(false);
        return item;
    }

    internal static string HudText(HudMode mode) => mode switch { HudMode.Fps => "Nur FPS", HudMode.Full => "FPS, Temperatur, Auslastung", _ => "Aus" };

    private NavItem Card(Skin s)
    {
        var active = s.Id == Skin.Id;
        var name = Ui.Row(10, Ui.Text(s.Name, 22, Skin.Text, FontWeight.SemiBold));
        if (active) name.Children.Add(Ui.Icon("check", 22, Skin.Text));
        var blurb = Ui.Text(s.Blurb, 17, Skin.Muted);
        var item = new NavItem
        {
            Key = "skin:" + s.Id, Group = "settings", Width = 397, BorderThickness = new Thickness(4), Padding = new Thickness(12), CornerRadius = new CornerRadius(Math.Min(Skin.Radius + 6, 20)),
            Confirm = () => View.SetSkin(s), Child = Ui.Column(8, new Viewbox { Child = Preview(s) }, name, blurb)
        };
        item.Look = on =>
        {
            item.Background = Ui.Brush(Skin.Panel);
            item.BorderBrush = on ? Ui.Brush(Skin.Ring) : Brushes.Transparent;
        };
        item.Look(false);
        return item;
    }

    /// <summary>Mini-Startseite im jeweiligen Look.</summary>
    private static Border Preview(Skin s)
    {
        var canvas = new Canvas { Width = 298, Height = 160, ClipToBounds = true };
        void Box(double x, double y, double w, double h, Color c, double r = 2, bool ring = false)
        {
            var b = new Border { Width = w, Height = h, Background = Ui.Brush(c), CornerRadius = new CornerRadius(r) };
            if (ring) { b.BorderBrush = Ui.Brush(s.Ring); b.BorderThickness = new Thickness(2); }
            Canvas.SetLeft(b, x); Canvas.SetTop(b, y);
            canvas.Children.Add(b);
        }
        Color T(int i) => new HslColor(1, i * 67 % 360, 0.45, 0.42).ToRgb();
        switch (s.Layout)
        {
            case HomeLayout.Rows:
                Box(18, 28, 90, 9, s.Text);
                double h = s.PortraitTiles ? 57 : 38;
                for (var i = 0; i < 7; i++) { Box(18 + i * 43, 48, 38, h, T(i), 3, i == 0); Box(18 + i * 43, 60 + h, 38, h, T(i + 3), 3); }
                break;
            case HomeLayout.Dashboard:
                Box(0, 0, 298, 100, new HslColor(1, 150, 0.35, 0.22).ToRgb(), 0);
                Box(18, 40, 80, 8, s.Text);
                for (var i = 0; i < 9; i++) Box(18 + i * 31 + (i > 0 ? 14 : 0), i == 0 ? 56 : 70, i == 0 ? 42 : 28, i == 0 ? 42 : 28, T(i), 3, i == 0);
                for (var i = 0; i < 5; i++) Box(18 + i * 64, 110, 60, 34, T(i + 4), 3);
                break;
            case HomeLayout.Spotlight:
                Box(0, 0, 298, 160, new HslColor(1, 225, 0.45, 0.22).ToRgb(), 0);
                for (var i = 0; i < 9; i++) Box(18 + i * 25 + (i > 0 ? 11 : 0), 16, i == 0 ? 32 : 21, i == 0 ? 32 : 21, T(i), 5, i == 0);
                Box(18, 100, 110, 11, s.Text); Box(18, 122, 56, 18, s.Accent, 9);
                break;
            case HomeLayout.Strip:
                Box(0, 112, 298, 1.5, Color.Parse("#66FFFFFF"), 0); Box(0, 124, 298, 1.5, Color.Parse("#33FFFFFF"), 0);
                for (var i = 0; i < 7; i++) Box(18 + i * 41 + (i > 0 ? 24 : 0), 38, i == 0 ? 61 : 38, i == 0 ? 61 : 38, T(i), 0, i == 0);
                break;
            default:
                for (var i = 0; i < 4; i++) Box(18 + i * 73, 38, 68, 68, T(i), 2, i == 0);
                for (var i = 0; i < 4; i++) Box(96 + i * 28, 122, 18, 18, s.Panel, 9);
                break;
        }
        return new Border
        {
            CornerRadius = new CornerRadius(6), ClipToBounds = true, Child = canvas,
            Background = new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
                GradientStops = { new GradientStop(s.BgTop, 0), new GradientStop(s.BgBottom, 1) }
            }
        };
    }

    public override string FirstKey => "cat:" + View.SettingsCategory;
    /// <summary>Erst zurück in die Kategorien, dann zur Startseite.</summary>
    public override bool Handle(PadAction action)
    {
        if (action != PadAction.Back || View.Nav.Current is not { Group: "settings", LeftKey: { } key }) return false;
        View.Nav.FocusKey(key);
        return true;
    }

    public override IEnumerable<(PadAction, string)> Hints() => [(PadAction.Confirm, "Ändern"), (PadAction.Back, "Zurück")];
}
