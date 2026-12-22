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
    private TextBlock _title = new(), _meta = new();
    private Game? _selected;

    public override Control Build()
    {
        var games = Model.Visible.OrderByDescending(g => g.LastPlayed ?? DateTime.MinValue).ToList();
        _selected = null;
        if (games.Count == 0)
            return Model.Scanning ? new Panel() : Empty("Noch keine Spiele gefunden",
                "Gameview sucht in Steam, Epic Games, Xbox, GOG, Ubisoft Connect, EA App und Battle.net. Installiere dort ein Spiel oder füge eine .exe selbst hinzu.");

        _title = Ui.Text("", Skin.Layout switch { HomeLayout.Spotlight => 72, HomeLayout.Rows => 60, HomeLayout.Strip => 50, _ => 34 }, Skin.Text, FontWeight.Bold, 1300);
        _meta = Ui.Text("", 24, Skin.Muted);
        var page = Skin.Layout switch
        {
            HomeLayout.Rows => Rows(games),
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
        _title.Text = game?.Title ?? "Alle Spiele";
        _meta.Text = game is null ? $"{Model.Visible.Count()} Spiele in deiner Bibliothek"
            : string.Join("   ·   ", new[] { game.Store, Ui.PlayTime(game.PlaySeconds), game.LastPlayed is { } l ? "Zuletzt " + Ui.Ago(l) : null }.OfType<string>());
        View.Backdrop.Show(game);
    }

    private GameTile Tile(Game game, string row, double w, double h, bool grow) =>
        new(Skin, game, w, h, grow) { Key = row + game.Id, Confirm = () => View.Launch(game), OnFocus = () => Select(game) };

    private Shelf Single(List<Game> games, double small, double big, double gap, VerticalAlignment align, bool center = false)
    {
        var shelf = new Shelf(small, big, 1, gap, align, center) { Margin = new Thickness(Edge, 0, 0, 0) };
        shelf.Scrolled += i => View.Nav.Focus(i);
        foreach (var g in games.Take(14)) shelf.Add(Tile(g, "", big, big, false));
        var all = new Border { Background = Ui.Brush(Skin.Panel), Child = Ui.Icon("grid", small * 0.36, Skin.Text).At(HorizontalAlignment.Center, VerticalAlignment.Center) };
        shelf.Add(new GameTile(Skin, null, small, small, false, all) { Key = "all", Confirm = () => View.Open(1), OnFocus = () => Select(null) });
        return shelf;
    }

    private Control Rows(List<Game> games)
    {
        double w = Skin.PortraitTiles ? 210 : 236, h = Skin.PortraitTiles ? 315 : 236;
        var rows = new StackPanel { Spacing = 34, Margin = new Thickness(0, 14, 0, 60) };
        void Row(string title, IEnumerable<Game> list)
        {
            var some = list.Take(20).ToList();
            if (some.Count == 0) return;
            var shelf = new Shelf(w, w, h / w, 14, VerticalAlignment.Top) { Margin = new Thickness(Edge, 0, 0, 0) };
            shelf.Scrolled += i => View.Nav.Focus(i);
            foreach (var g in some) shelf.Add(Tile(g, title, w, h, true));
            var label = Ui.Text(title, 25, Skin.Text, FontWeight.SemiBold);
            label.Margin = new Thickness(Edge + 8, 0, 0, 0);
            rows.Children.Add(Ui.Column(12, label, shelf));
        }
        var played = games.Where(g => g.LastPlayed is not null).ToList();
        Row("Zuletzt gespielt", played);
        Row("Favoriten", games.Where(g => g.Favorite));
        foreach (var store in games.GroupBy(g => g.Store).OrderByDescending(g => g.Count()))
            Row(store.Key, store.OrderBy(g => g.Title, StringComparer.CurrentCultureIgnoreCase));

        var info = Ui.Column(8, _title, _meta).At(HorizontalAlignment.Left, VerticalAlignment.Bottom, new Thickness(Edge + 8, 0, 0, 26));
        var scroll = Scroll(rows);
        Grid.SetRow(scroll, 1);
        return new Grid { RowDefinitions = new RowDefinitions($"{(Skin.PortraitTiles ? 230 : 300)},*"), ClipToBounds = true, Children = { info, scroll } };
    }

    private Control Spotlight(List<Game> games)
    {
        var buttons = Ui.Row(18,
            Ui.Button(Skin, "Spielen", () => { if (_selected is { } g) View.Launch(g); else View.Open(1); }, "play", true, "play"),
            Ui.Button(Skin, "Mehr", () => { if (_selected is { } g) View.ShowGameMenu(g); }, "more", key: "more"));
        buttons.Margin = new Thickness(0, 26, 0, 0);
        return new Panel
        {
            Children =
            {
                Single(games, 112, 168, 14, VerticalAlignment.Top).At(HorizontalAlignment.Stretch, VerticalAlignment.Top, new Thickness(Edge, 22, 0, 0)),
                Ui.Column(10, _title, _meta, buttons).At(HorizontalAlignment.Left, VerticalAlignment.Bottom, new Thickness(Edge, 0, 0, 70))
            }
        };
    }

    private Control Strip(List<Game> games) => new Panel
    {
        Children =
        {
            Single(games, 200, 330, 12, VerticalAlignment.Top).At(HorizontalAlignment.Stretch, VerticalAlignment.Top, new Thickness(Edge, 150, 0, 0)),
            Ui.Column(8, _title, _meta).At(HorizontalAlignment.Left, VerticalAlignment.Top, new Thickness(Edge + 8, 510, 0, 0))
        }
    };

    private Control Center(List<Game> games)
    {
        _title.Foreground = Ui.Brush(Skin.Accent);
        return new Panel
        {
            Children =
            {
                Ui.Column(16, Ui.Row(22, _title, _meta).At(HorizontalAlignment.Left, VerticalAlignment.Top, new Thickness(Edge + 10, 0, 0, 0)),
                    Single(games, 330, 330, 14, VerticalAlignment.Top, true)).At(HorizontalAlignment.Stretch, VerticalAlignment.Center, new Thickness(0, 0, 0, 30))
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
    private string _filter = "Alle";
    private bool _byTitle = true;
    public string Query { get; private set; } = "";
    private List<GameTile> _tiles = [];
    private TextBlock _info = new();

    private List<string> Filters()
    {
        var list = new List<string> { "Alle" };
        if (Model.Visible.Any(g => g.Favorite)) list.Add("Favoriten");
        list.AddRange(Model.Visible.Select(g => g.Store).Distinct().Order());
        if (Model.Games.Any(g => g.Hidden)) list.Add("Ausgeblendet");
        return list;
    }

    public void SetQuery(string query) { Query = query; View.Rebuild(null); }

    public override Control Build()
    {
        if (Model.Games.Count == 0) return Empty("Deine Bibliothek ist leer", "Installiere ein Spiel in einem deiner Launcher oder füge eine .exe selbst hinzu.");
        var filters = Filters();
        if (!filters.Contains(_filter)) _filter = "Alle";

        var chips = new WrapPanel { ItemSpacing = 10, LineSpacing = 10 };
        foreach (var f in filters) chips.Children.Add(Chip(f, f == _filter, () => { _filter = f; View.Rebuild("f:" + f); }));
        var tools = Ui.Row(10,
            Chip(Query.Length > 0 ? $"„{Query}“ löschen" : "Suche", Query.Length > 0, () => { if (Query.Length > 0) SetQuery(""); else View.ShowSearch(); }, "search"),
            Chip(_byTitle ? "A bis Z" : "Zuletzt gespielt", false, () => { _byTitle = !_byTitle; View.Rebuild("f:sort"); }, "sort"));
        tools.VerticalAlignment = VerticalAlignment.Top;
        Grid.SetColumn(tools, 1);
        _info = Ui.Text(" ", 24, Skin.Muted);
        var head = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 30, Margin = new Thickness(108, 20, 100, 0), Children = { chips, tools } };
        _info.Margin = new Thickness(108, 16, 100, 8);
        Grid.SetRow(_info, 1);

        var games = Model.Games
            .Where(g => _filter == "Ausgeblendet" ? g.Hidden : !g.Hidden)
            .Where(g => _filter is "Alle" or "Ausgeblendet" || (_filter == "Favoriten" ? g.Favorite : g.Store == _filter))
            .Where(g => g.Title.Contains(Query, StringComparison.CurrentCultureIgnoreCase));
        games = _byTitle ? games.OrderBy(g => g.Title, StringComparer.CurrentCultureIgnoreCase) : games.OrderByDescending(g => g.LastPlayed ?? DateTime.MinValue);

        _tiles = games.Select(g => new GameTile(Skin, g, TileW, TileH, true)
        {
            Key = g.Id, Confirm = () => View.Launch(g),
            OnFocus = () => _info.Text = $"{g.Title}   ·   {g.Store}   ·   {Ui.PlayTime(g.PlaySeconds)}"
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

    private NavItem Chip(string label, bool active, Action confirm, string? key = null)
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
            item.Child = Ui.Text(label, 21, active ? Skin.OnAccent : Skin.Text, FontWeight.Medium);
        };
        item.Look(false);
        return item;
    }

    public override string? FirstKey => _tiles.FirstOrDefault()?.Key ?? "f:search";

    public override bool Handle(PadAction action)
    {
        if (action is PadAction.PrevFilter or PadAction.NextFilter && Model.Games.Count > 0)
        {
            var filters = Filters();
            _filter = filters[(filters.IndexOf(_filter) + (action == PadAction.NextFilter ? 1 : filters.Count - 1)) % filters.Count];
            View.Rebuild(null);
            return true;
        }
        if (action == PadAction.Back && Query.Length > 0) { SetQuery(""); return true; }
        return HandleGame(action, FocusedGame);
    }

    public override IEnumerable<(PadAction, string)> Hints() =>
        [(PadAction.Confirm, "Starten"), (PadAction.Favorite, "Favorit"), (PadAction.Menu, "Mehr"), (PadAction.PrevFilter, ""), (PadAction.NextFilter, "Filter"), (PadAction.Search, "Suche")];
}

public sealed class PerformancePage(MainView view) : Page(view)
{
    private TextBlock _cpu = new(), _ram = new();
    private Border _cpuBar = new(), _ramBar = new();
    private TempInfo? _temp;
    private bool _busy;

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
            Ui.Setting(Skin, "Alte temporäre Dateien löschen", TempText(), () => "", CleanTemp));

        Action Toggle(Action<Config> change) => () =>
        {
            Model.Store.Update(change);
            _ = Task.Run(() => Model.Optimizer.Refresh(Model.Session.Phase != SessionPhase.Idle));
        };
        var right = Ui.Column(10,
            Heading("Optimierung"),
            Ui.Setting(Skin, "Wann optimieren", "", () => Model.Config.BoostMode switch { BoostMode.Off => "Nie", BoostMode.Always => "Immer, solange Gameview läuft", _ => "Beim Spielen" },
                Toggle(c => c.BoostMode = (BoostMode)(((int)c.BoostMode + 1) % 3))),
            Ui.Setting(Skin, "Energieplan Höchstleistung", "Mehr Takt, höherer Stromverbrauch. Nicht jedes Notebook bietet diesen Plan an.", () => Model.Config.BoostPowerPlan, Toggle(c => c.BoostPowerPlan ^= true)),
            Ui.Setting(Skin, "Hintergrundprogramme drosseln", "Browser, Cloud-Speicher und Messenger geben dem Spiel den Vortritt.", () => Model.Config.BoostBackground, Toggle(c => c.BoostBackground ^= true)),
            Ui.Setting(Skin, "Spielprozess bevorzugen", "Erhöht die Priorität des Spiels. Ausschalten, falls ein Anti-Cheat meckert.", () => Model.Config.BoostGamePriority, Toggle(c => c.BoostGamePriority ^= true)),
            Heading("Beim Spielstart schließen"));

        var running = Model.System.Processes().Select(p => p.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var apps = Optimizer.ClosableApps.Where(a => running.Contains(a.Key) || Model.Config.CloseApps.Contains(a.Key)).OrderBy(a => a.Value).ToList();
        foreach (var (exe, name) in apps)
            right.Children.Add(Ui.Setting(Skin, name, "", () => Model.Config.CloseApps.Contains(exe),
                () => Model.Store.Update(c => { if (!c.CloseApps.Remove(exe)) c.CloseApps.Add(exe); })));
        if (apps.Count == 0) right.Children.Add(Ui.Text("Gerade läuft kein Programm, das sich zu schließen lohnt.", 21, Skin.Muted));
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
        var cards = new WrapPanel { ItemSpacing = 16, LineSpacing = 16 };
        foreach (var s in Skin.All) cards.Children.Add(Card(s));

        Action Change(Action<Config> change, Action? after = null) => () => { Model.Store.Update(change); after?.Invoke(); };
        string[] glyphs = ["auto", "Xbox", "PlayStation", "Switch"];
        var list = Ui.Column(10,
            Heading("Aussehen"), cards,
            Heading("Bedienung"),
            Ui.Setting(Skin, "Tastensymbole", "Automatisch richtet sich nach dem angeschlossenen Controller.", () => Model.Config.Glyphs == "auto" ? "Automatisch" : Model.Config.Glyphs,
                Change(c => c.Glyphs = glyphs[(Array.IndexOf(glyphs, c.Glyphs) + 1) % glyphs.Length], View.RefreshHints)),
            Ui.Setting(Skin, "Bedientöne", "", () => Model.Config.Sound, Change(c => c.Sound ^= true)),
            Ui.Setting(Skin, "Home-Taste öffnet Gameview", "Holt Gameview auch während eines Spiels nach vorne. Mit der Tastatur geht das über Strg+Alt+G.", () => Model.Config.HomeButton, Change(c => c.HomeButton ^= true)),
            Heading("Start"),
            Ui.Setting(Skin, "Mit Windows starten", "Der PC fährt direkt in Gameview hoch, wie eine Konsole.", () => WindowsTools.Autostart, () => { if (!Model.Demo) WindowsTools.Autostart ^= true; }),
            Ui.Setting(Skin, "Vollbild", "", () => Model.Config.Fullscreen, Change(c => c.Fullscreen ^= true, View.ApplyFullscreen)),
            Heading("Spiele"),
            Ui.Setting(Skin, "Neu suchen", Model.ScanErrors.Count > 0 ? "Letzte Suche mit Fehlern: " + string.Join("; ", Model.ScanErrors) : $"{Model.Games.Count} Spiele gefunden", () => "", View.Rescan),
            Ui.Setting(Skin, "Spiel hinzufügen", "Für Spiele ohne Launcher. Zum Auswählen der .exe brauchst du Maus oder Tastatur.", () => "", View.AddGame));
        list.Margin = new Thickness(100, 10, 100, 60);
        return new Panel { ClipToBounds = true, Children = { Scroll(list) } };
    }

    private Control Heading(string text)
    {
        var t = Ui.Text(text, 27, Skin.Text, FontWeight.SemiBold);
        t.Margin = new Thickness(4, 18, 0, 6);
        return t;
    }

    private NavItem Card(Skin s)
    {
        var active = s.Id == Skin.Id;
        var name = Ui.Row(10, Ui.Text(s.Name, 22, Skin.Text, FontWeight.SemiBold));
        if (active) name.Children.Add(Ui.Icon("check", 22, Skin.Text));
        var blurb = Ui.Text(s.Blurb, 17, Skin.Muted);
        blurb.TextWrapping = TextWrapping.Wrap;
        blurb.Height = 46;
        var item = new NavItem
        {
            Key = "skin:" + s.Id, Width = 330, BorderThickness = new Thickness(4), Padding = new Thickness(12), CornerRadius = new CornerRadius(Math.Min(Skin.Radius + 6, 20)),
            Confirm = () => View.SetSkin(s), Child = Ui.Column(8, Preview(s), name, blurb)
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

    public override string FirstKey => "skin:" + Skin.Id;
    public override IEnumerable<(PadAction, string)> Hints() => [(PadAction.Confirm, "Ändern"), (PadAction.Back, "Zurück")];
}
