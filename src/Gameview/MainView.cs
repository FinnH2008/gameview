using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Gameview.Core;
using Gameview.Core.Host;

namespace Gameview;

/// <summary>Die ganze Oberfläche: Hintergrund, Navigation, aktuelle Seite, Dialoge.</summary>
public sealed class MainView : Panel
{
    private sealed record Overlay(Control Root, Action? OnBack, NavItem? Previous, Func<PadAction, bool>? Handle, IReadOnlyList<(PadAction, string)> Hints);

    private static readonly (string Label, string Icon)[] Tabs = [("Start", "home"), ("Bibliothek", "library"), ("Leistung", "gauge"), ("Einstellungen", "settings")];

    public AppModel Model { get; }
    public Skin Skin { get; private set; }
    public Navigator Nav { get; }
    public Backdrop Backdrop { get; private set; } = null!;
    public Page Page => _pages[_tab];
    public GlyphSet? Controller { get; private set; }
    public bool HasOverlay => _overlays.Count > 0;

    private readonly Page[] _pages;
    private readonly List<Overlay> _overlays = [];
    private readonly Panel _surface = new();
    private readonly LayoutTransformControl _scaler;
    private readonly ScaleTransform _scale = new(1, 1);
    private Panel _base = new(), _layers = new();
    private ContentControl _content = new();
    private StackPanel _hints = new();
    private readonly StackPanel _toasts = Ui.Column(10);
    private TextBlock _clock = new();
    private Overlay? _sessionOverlay;
    private int _tab;

    public MainView(AppModel model)
    {
        Model = model;
        Skin = Skin.Get(model.Config.Skin);
        Nav = new Navigator(this);
        _pages = [new HomePage(this), new LibraryPage(this), new PerformancePage(this), new SettingsPage(this)];
        _scaler = new LayoutTransformControl { LayoutTransform = _scale, Child = _surface };
        Children.Add(_scaler);
        BuildAll();

        model.GamesChanged += () => Dispatcher.UIThread.Post(() => { if (_tab != 2) Rebuild(); });
        model.Optimizer.Changed += () => Dispatcher.UIThread.Post(() => RebuildIf(_pages[2]));
        model.Session.Changed += () => Dispatcher.UIThread.Post(ShowSession);
        model.Session.Ended += (g, end, error) => Dispatcher.UIThread.Post(() => OnEnded(g, end, error));

        AddHandler(PointerReleasedEvent, OnClick, handledEventsToo: true);
        var tick = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
        tick.Tick += (_, _) => { if (!IsEffectivelyVisible) return; UpdateClock(); if (!HasOverlay) Page.Tick(); };
        AttachedToVisualTree += (_, _) => tick.Start();
        DetachedFromVisualTree += (_, _) => tick.Stop();
    }

    protected override Size MeasureOverride(Size available)
    {
        // Immer auf 1080p-Höhe gestalten und skalieren, so ist auf dem Fernseher alles gleich groß.
        // Schmale Bildschirme (4:3, 16:10) richten sich nach der Breite.
        if (double.IsFinite(available.Width) && available is { Width: > 0, Height: > 0 })
            _scale.ScaleX = _scale.ScaleY = Math.Min(available.Width / 1920, available.Height / 1080);
        return base.MeasureOverride(available);
    }

    // ---------- Aufbau ----------

    private void BuildAll()
    {
        Backdrop = new Backdrop(Skin);
        _content = new ContentControl { HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch };
        _hints = Ui.Row(12).At(HorizontalAlignment.Right, VerticalAlignment.Center);
        _clock = Ui.Text("", 27, Skin.Text, FontWeight.Medium);
        UpdateClock();

        var nav = BuildNav();
        var grid = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto,76") };
        var head = new Panel { Margin = new Thickness(100, 34, 100, 0), MinHeight = 60 };
        head.Children.Add(Skin.BottomNav
            ? Ui.Text("Gameview", 28, Skin.Text, FontWeight.Bold).At(HorizontalAlignment.Left, VerticalAlignment.Center, new Thickness(10, 0, 0, 0))
            : nav.At(HorizontalAlignment.Left, VerticalAlignment.Center));
        head.Children.Add(_clock.At(HorizontalAlignment.Right, VerticalAlignment.Center));
        grid.Children.Add(head);
        Grid.SetRow(_content, 1);
        grid.Children.Add(_content);
        if (Skin.BottomNav)
        {
            nav.At(HorizontalAlignment.Center, VerticalAlignment.Center, new Thickness(0, 0, 0, 30));
            Grid.SetRow(nav, 2);
            grid.Children.Add(nav);
        }
        var foot = new Panel { Margin = new Thickness(Skin.Light ? 50 : 0, 0), Children = { _hints } };
        if (Skin.Light) foot.Children.Add(new Border { Height = 1.5, Background = Ui.Brush(Skin.Muted), VerticalAlignment = VerticalAlignment.Top });
        _hints.Margin = new Thickness(0, 0, Skin.Light ? 50 : 100, 0);
        Grid.SetRow(foot, 3);
        grid.Children.Add(foot);

        _base = new Panel { Children = { grid } };
        _layers = new Panel();
        _surface.Children.Clear();
        _surface.Children.AddRange([Backdrop, _base, _layers, _toasts.At(HorizontalAlignment.Center, VerticalAlignment.Top, new Thickness(0, 40, 0, 0))]);
        TextElement.SetForeground(_surface, Ui.Brush(Skin.Text));
        _overlays.Clear();
        _sessionOverlay = null;
        Nav.Reset();
        Nav.Scope = _base;
        Rebuild(null);
    }

    private StackPanel BuildNav()
    {
        var round = Skin.BottomNav || Skin.IconNav;
        var row = Ui.Row(round ? 14 : 8);
        for (var i = 0; i <= Tabs.Length; i++)
        {
            var index = i;
            var power = i == Tabs.Length;
            var (label, icon) = power ? ("Ausschalten", "power") : Tabs[i];
            var item = new NavItem
            {
                Key = "nav:" + i, Group = "nav", Confirm = power ? ShowPower : () => Open(index), BorderThickness = new Thickness(3),
                CornerRadius = new CornerRadius(round ? 34 : 24), MinWidth = round ? 64 : 0, Height = round ? 64 : 54,
                Padding = round ? new Thickness(16, 0) : new Thickness(18, 0)
            };
            item.Look = on =>
            {
                var active = !power && _tab == index;
                var fg = active && round ? Skin.OnAccent : active || on || round ? Skin.Text : Skin.Muted;
                item.Background = active && round ? Ui.Brush(Skin.Accent) : round ? Ui.Brush(Skin.Panel) : on ? Ui.Brush(Skin.Panel) : Brushes.Transparent;
                item.BorderBrush = on ? Ui.Brush(Skin.Ring) : Brushes.Transparent;
                if (round || power)
                {
                    var c = Ui.Row(12, Ui.Icon(icon, 28, fg));
                    // Beschriftung nur beim angewählten Symbol, sonst muss man raten
                    if (on || (active && !Skin.BottomNav)) c.Children.Add(Ui.Text(label, 22, fg, FontWeight.SemiBold));
                    item.Child = c;
                }
                else item.Child = Ui.Text(label, 27, fg, active ? FontWeight.Bold : FontWeight.Medium);
            };
            item.Look(false);
            row.Children.Add(item);
            if (index == _tab) Nav.Remember(item);
        }
        return row;
    }

    private void RefreshNav()
    {
        foreach (var item in _base.GetVisualDescendants().OfType<NavItem>().Where(i => i.Group == "nav"))
        {
            item.Look?.Invoke(item.Focused);
            if (item.Key == "nav:" + _tab) Nav.Remember(item);
        }
    }

    /// <summary>Seite neu zeichnen und den Fokus behalten.</summary>
    public void Rebuild() => Rebuild(HasOverlay ? _overlays[0].Previous?.Key : Nav.Current?.Key, false);

    public void RebuildIf(Page page) { if (Page == page) Rebuild(); }

    public void Rebuild(string? key, bool resetScroll = true)
    {
        var scroll = _content.GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault()?.Offset ?? default;
        if (Page is not HomePage) Backdrop.Clear();
        _content.Content = Page.Build();
        RefreshHints();
        // Erst nach dem Layout stehen die Positionen fest
        if (!this.IsAttachedToVisualTree()) return;
        UpdateLayout();
        if (HasOverlay)
        {
            var item = Find(key);
            _overlays[0] = _overlays[0] with { Previous = item };
            return;
        }
        Nav.Scope = _base;
        if (!resetScroll && _content.GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault() is { } s) s.Offset = scroll;
        if (Find(key ?? Page.FirstKey) is { } found) Nav.Focus(found); else Nav.FocusKey(null);
        RefreshHints();
    }

    private NavItem? Find(string? key) => key is null ? null : _base.GetVisualDescendants().OfType<NavItem>().FirstOrDefault(i => i.Key == key);

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Dispatcher.UIThread.Post(() => { Rebuild(null); }, DispatcherPriority.Loaded);
    }

    public void Open(int tab)
    {
        if (_tab == tab) { Nav.FocusKey(Page.FirstKey); return; }
        _tab = tab;
        RefreshNav();
        Nav.Reset();
        Rebuild(null);
    }

    public void SetSkin(Skin skin)
    {
        if (skin == Skin) return;
        Model.Store.Update(c => c.Skin = skin.Id);
        Skin = skin;
        _typed = null;
        BuildAll();
    }

    private void UpdateClock() => _clock.Text = DateTime.Now.ToString("HH:mm");

    private GlyphSet Glyphs => Model.Config.Glyphs switch
    {
        "Xbox" => GlyphSet.Xbox, "PlayStation" => GlyphSet.PlayStation, "Switch" => GlyphSet.Switch,
        _ => Controller ?? GlyphSet.Keyboard
    };

    public void SetController(GlyphSet? kind)
    {
        if (Controller == kind) return;
        Controller = kind;
        RefreshHints();
    }

    public void RefreshHints()
    {
        _hints.Children.Clear();
        foreach (var (action, label) in HasOverlay ? _overlays[^1].Hints : Page.Hints())
        {
            _hints.Children.Add(Ui.Glyph(action, Glyphs, Skin));
            if (label.Length == 0) continue;
            var t = Ui.Text(label, 21, Skin.Text);
            t.Margin = new Thickness(0, 0, 20, 0);
            _hints.Children.Add(t);
        }
    }

    // ---------- Eingabe ----------

    private void Sound(byte[] wav) { if (Model.Config.Sound) WindowsTools.Play(wav); }

    public void Handle(PadAction action)
    {
        switch (action)
        {
            case PadAction.Up or PadAction.Down or PadAction.Left or PadAction.Right:
                if (Nav.Move(action)) Sound(Sounds.Move);
                return;
            case PadAction.Confirm:
                if (Nav.Current is not { Confirm: { } confirm } item || !Nav.Items().Contains(item)) { Nav.FocusKey(null); return; }
                Sound(Sounds.Confirm);
                confirm();
                return;
        }
        if (HasOverlay)
        {
            var top = _overlays[^1];
            if (top.Handle?.Invoke(action) == true) return;
            if (action == PadAction.Back) { Sound(Sounds.Back); if (top.OnBack is { } back) back(); else Pop(); }
            return;
        }
        if (Page.Handle(action)) return;
        switch (action)
        {
            case PadAction.Back:
                Sound(Sounds.Back);
                if (_tab != 0) Open(0); else Nav.FocusKey(null);
                break;
            case PadAction.PrevTab: Open((_tab + Tabs.Length - 1) % Tabs.Length); Sound(Sounds.Move); break;
            case PadAction.NextTab: Open((_tab + 1) % Tabs.Length); Sound(Sounds.Move); break;
            case PadAction.Search: ShowSearch(); break;
            case PadAction.System: ShowPower(); break;
        }
    }

    public static PadAction? FromKey(KeyEventArgs e) => (e.Key, e.KeyModifiers) switch
    {
        (Key.F, KeyModifiers.Control) => PadAction.Search,
        (_, not (KeyModifiers.None or KeyModifiers.Shift)) => null,
        (Key.Up, _) => PadAction.Up, (Key.Down, _) => PadAction.Down, (Key.Left, _) => PadAction.Left, (Key.Right, _) => PadAction.Right,
        (Key.Enter or Key.Space, _) => PadAction.Confirm, (Key.Escape or Key.Back, _) => PadAction.Back,
        (Key.F, _) => PadAction.Favorite, (Key.M, _) => PadAction.Menu, (Key.P, _) => PadAction.System,
        (Key.Q, _) => PadAction.PrevTab, (Key.E, _) => PadAction.NextTab,
        (Key.D1, _) => PadAction.PrevFilter, (Key.D2, _) => PadAction.NextFilter,
        _ => null
    };

    private void OnClick(object? sender, PointerReleasedEventArgs e)
    {
        if (e.InitialPressMouseButton is not (MouseButton.Left or MouseButton.Right) || e.Source is not Visual v) return;
        if ((v as NavItem ?? v.FindAncestorOfType<NavItem>()) is not { } item || !Nav.Items().Contains(item)) return;
        Nav.Focus(item);
        Handle(e.InitialPressMouseButton == MouseButton.Left ? PadAction.Confirm : PadAction.Menu);
    }

    // ---------- Dialoge ----------

    private Overlay Push(Control content, Action? onBack = null, Func<PadAction, bool>? handle = null, double dim = 0.62, params (PadAction, string)[] hints)
    {
        var root = new Panel { Children = { new Border { Background = Ui.Brush(Colors.Black, dim) }, content } };
        var overlay = new Overlay(root, onBack, Nav.Current, handle, hints.Length > 0 ? hints : [(PadAction.Confirm, "Auswählen"), (PadAction.Back, "Schließen")]);
        _overlays.Add(overlay);
        _layers.Children.Add(root);
        Nav.Reset();
        Nav.Scope = root;
        UpdateLayout();
        Nav.FocusKey(null);
        RefreshHints();
        return overlay;
    }

    public void Pop() { if (HasOverlay) Remove(_overlays[^1]); }

    private void Remove(Overlay overlay)
    {
        var index = _overlays.IndexOf(overlay);
        if (index < 0) return;
        var top = index == _overlays.Count - 1;
        _overlays.RemoveAt(index);
        _layers.Children.Remove(overlay.Root);
        if (!top)
        {
            // Der Dialog darüber muss beim Schließen dorthin zurück, wo dieser hier herkam.
            _overlays[index] = _overlays[index] with { Previous = overlay.Previous };
            return;
        }
        Nav.Reset();
        Nav.Scope = HasOverlay ? _overlays[^1].Root : _base;
        if (overlay.Previous is { } p && Nav.Items().Contains(p)) Nav.Focus(p); else Nav.FocusKey(HasOverlay ? null : Page.FirstKey);
        RefreshHints();
    }

    private Border Card(string title, string text, double width, params Control[] children)
    {
        var column = Ui.Column(12);
        if (title.Length > 0)
        {
            var t = Ui.Text(title, 36, Skin.Text, FontWeight.Bold);
            t.TextWrapping = TextWrapping.Wrap;
            column.Children.Add(t);
        }
        if (text.Length > 0)
        {
            var t = Ui.Text(text, 23, Skin.Muted);
            t.TextWrapping = TextWrapping.Wrap;
            t.Margin = new Thickness(0, 0, 0, 14);
            column.Children.Add(t);
        }
        column.Children.AddRange(children);
        return new Border
        {
            Width = width, Background = Ui.Brush(Skin.Light ? Color.Parse("#F7F7F7") : Color.FromRgb(Skin.Panel.R, Skin.Panel.G, Skin.Panel.B)),
            CornerRadius = new CornerRadius(Math.Min(Skin.Radius + 4, 26)), Padding = new Thickness(40, 36), Child = column,
            BoxShadow = BoxShadows.Parse("0 20 80 0 #90000000"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
        };
    }

    private NavItem Option(string label, string? icon, Action action)
    {
        var item = new NavItem
        {
            Key = label, Group = "overlay", Confirm = action, CornerRadius = new CornerRadius(Math.Min(Skin.Radius, 16)), BorderThickness = new Thickness(3), Padding = new Thickness(20, 13)
        };
        item.Look = on =>
        {
            var fg = on ? Skin.OnAccent : Skin.Text;
            item.Background = on ? Ui.Brush(Skin.Accent) : Ui.Brush(Skin.Muted, 0.14);
            item.BorderBrush = on ? Ui.Brush(Skin.Ring) : Brushes.Transparent;
            var text = Ui.Text(label, 24, fg, FontWeight.Medium);
            item.Child = icon is null ? text : Ui.Row(16, Ui.Icon(icon, 24, fg), text);
        };
        item.Look(false);
        return item;
    }

    /// <summary>Auswahl anzeigen. Der Dialog schließt sich vor der Aktion.</summary>
    public void Ask(string title, string text, params (string Label, Action Action)[] options) => Menu(title, text, options.Select(o => (o.Label, (string?)null, o.Action)));

    private void Menu(string title, string text, IEnumerable<(string Label, string? Icon, Action Action)> options)
    {
        Overlay? me = null;
        me = Push(Card(title, text, 680, options.Select(o => (Control)Option(o.Label, o.Icon, () => { Remove(me!); o.Action(); })).ToArray()));
    }

    public void ShowGameMenu(Game g)
    {
        var options = new List<(string, string?, Action)>
        {
            ("Spielen", "play", () => Launch(g)),
            (g.Favorite ? "Aus Favoriten entfernen" : "Zu Favoriten", "heart", () => ToggleFavorite(g)),
            (g.Hidden ? "Wieder anzeigen" : "Ausblenden", "grid", () =>
            {
                Model.ToggleHidden(g);
                Toast(g.Hidden ? $"{g.Title} ist ausgeblendet. In der Bibliothek unter „Ausgeblendet“ holst du es zurück." : $"{g.Title} wird wieder angezeigt");
                Rebuild();
            })
        };
        if (g.Store == "Eigene") options.Add(("Aus Gameview entfernen", null, () => _ = Model.RemoveManual(g)));
        options.Add(("Schließen", null, () => { }));
        Menu(g.Title, $"{g.Store}   ·   {Ui.PlayTime(g.PlaySeconds)}", options);
    }

    public void ToggleFavorite(Game g)
    {
        Model.ToggleFavorite(g);
        Toast(g.Favorite ? $"{g.Title} ist jetzt ein Favorit" : $"{g.Title} ist kein Favorit mehr");
        Rebuild();
    }

    private void ShowPower()
    {
        Action Pc(Action action) => async () =>
        {
            if (Model.Demo) { Toast("In der Demo passiert hier nichts"); return; }
            await Task.Run(Model.Optimizer.Stop); // erst den Energieplan zurückstellen
            action();
        };
        Menu("Ausschalten", "", [
            ("Gameview beenden", "home", () => Quit?.Invoke()),
            ("Zum Desktop", "grid", () => Minimize?.Invoke()),
            ("Energie sparen", "power", Pc(WindowsTools.Sleep)),
            ("PC neu starten", "power", () => Ask("PC neu starten?", "Nicht gespeicherte Arbeit in anderen Programmen geht verloren.", ("Neu starten", Pc(WindowsTools.Restart)), ("Abbrechen", () => { }))),
            ("PC herunterfahren", "power", () => Ask("PC herunterfahren?", "Nicht gespeicherte Arbeit in anderen Programmen geht verloren.", ("Herunterfahren", Pc(WindowsTools.Shutdown)), ("Abbrechen", () => { }))),
            ("Schließen", null, () => { })
        ]);
    }

    // ---------- Suche ----------

    private Action<string>? _typed;
    public bool Typing => _typed is not null;

    /// <summary>Tippen auf der echten Tastatur, solange die Suche offen ist.</summary>
    public bool TypeText(string text)
    {
        if (_typed is null) return false;
        _typed(text);
        return true;
    }

    public void ShowSearch()
    {
        if (!Model.Games.Any() || _typed is not null) return;
        var query = "";
        var field = Ui.Text("", 34, Skin.Text, FontWeight.Medium);
        var results = Ui.Column(8);
        results.Height = 330;
        Overlay? me = null;
        void Close() { _typed = null; Remove(me!); }
        void Update()
        {
            field.Text = query.Length == 0 ? "Spiel suchen" : query + "|";
            field.Foreground = Ui.Brush(query.Length == 0 ? Skin.Muted : Skin.Text);
            results.Children.Clear();
            if (query.Length == 0) return;
            var hits = Model.Visible.Where(g => g.Title.Contains(query, StringComparison.CurrentCultureIgnoreCase))
                .OrderBy(g => !g.Title.StartsWith(query, StringComparison.CurrentCultureIgnoreCase)).ThenBy(g => g.Title).Take(5).ToList();
            foreach (var g in hits) results.Children.Add(Option(g.Title, "play", () => { Close(); Launch(g); }));
            if (hits.Count == 0) results.Children.Add(Ui.Text("Keine Treffer", 23, Skin.Muted));
        }
        void Type(string s) { if (query.Length < 30) query = (query + s).TrimStart(); Update(); }
        void Delete() { if (query.Length > 0) query = query[..^1]; Update(); }

        var keys = Ui.Column(8);
        foreach (var line in new[] { "1234567890", "qwertzuiop", "asdfghjklö", "yxcvbnmäüß" })
        {
            var row = Ui.Row(8);
            foreach (var c in line) row.Children.Add(KeyCap(c.ToString().ToUpper(), 72, () => Type(c.ToString())));
            keys.Children.Add(row);
        }
        keys.Children.Add(Ui.Row(8, KeyCap("Leerzeichen", 312, () => Type(" ")), KeyCap("Löschen", 232, Delete), KeyCap("Fertig", 232, Close)));
        var box = new Border { Background = Ui.Brush(Skin.Muted, 0.14), CornerRadius = new CornerRadius(10), Padding = new Thickness(20, 12), Child = field };
        var body = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 34, Children = { keys, results } };
        Grid.SetColumn(results, 1);
        Update();
        _typed = s => { if (s == "\b") Delete(); else Type(s); };
        me = Push(Card("", "", 1480, box, body), Close, a =>
        {
            if (a == PadAction.Favorite) { Delete(); return true; }
            return false;
        }, 0.62, (PadAction.Confirm, "Eingeben"), (PadAction.Favorite, "Löschen"), (PadAction.Back, "Schließen"));
    }

    private NavItem KeyCap(string label, double width, Action action)
    {
        var item = Option(label, null, action);
        item.Width = width;
        item.Height = 62;
        item.Padding = default;
        var look = item.Look!;
        item.Look = on => { look(on); item.Child!.HorizontalAlignment = HorizontalAlignment.Center; };
        item.Look(false);
        return item;
    }

    // ---------- Spielsitzung ----------

    public event Action? Quit, Minimize, Restore;

    public void Launch(Game g)
    {
        if (Model.Session.Phase != SessionPhase.Idle)
        {
            ShowSession(true);
            Toast($"{Model.Session.Game?.Title} läuft noch");
            return;
        }
        Sound(Sounds.Launch);
        _ = Model.Session.Start(g);
    }

    /// <summary>Während ein Spiel startet oder läuft, liegt dieser Schirm über allem.</summary>
    public void ShowSession() => ShowSession(false);

    private void ShowSession(bool fromUser)
    {
        if (_sessionOverlay is { } old) { _sessionOverlay = null; Remove(old); }
        var session = Model.Session;
        if (session.Game is not { } g) return;
        var running = session.Phase == SessionPhase.Running;
        var options = running
            ? new[]
            {
                Option("Zurück zum Spiel", "play", () => { Minimize?.Invoke(); WindowsTools.FocusGame(session.Pids); }),
                Option("Spiel beenden", "power", () => Ask($"{g.Title} beenden?", "Speichere vorher deinen Spielstand.",
                    ("Beenden", () => session.CloseGame(false)), ("Sofort beenden, falls es hängt", () => session.CloseGame(true)), ("Abbrechen", () => { }))),
                Option("Gameview weiter benutzen", "home", CloseSession)
            }
            : [Option("Nicht mehr warten", null, session.StopWatching)];
        var boost = Model.Optimizer is { Active: true, Actions.Count: > 0 } o ? "\n" + string.Join(", ", o.Actions) : "";
        _sessionOverlay = Push(Card(g.Title, (running ? "Das Spiel läuft." : $"Wird über {g.Store} gestartet …") + boost, 720, options), CloseSession, dim: 0.75);
        if (running && !fromUser) Minimize?.Invoke();
    }

    public void ShowSessionIfHidden() { if (_sessionOverlay is null) ShowSession(fromUser: true); }

    private void CloseSession() { if (_sessionOverlay is { } s) { _sessionOverlay = null; Remove(s); } }

    private void OnEnded(Game g, SessionEnd end, string? error)
    {
        CloseSession();
        foreach (var game in Model.Games) Core.Library.GameLibrary.Apply(game, Model.Config);
        if (end is SessionEnd.Finished) Restore?.Invoke();
        Rebuild();
        switch (end)
        {
            case SessionEnd.Failed: Ask($"{g.Title} ließ sich nicht starten", $"{error}\n\nPrüfe, ob {g.Store} noch installiert ist, und suche in den Einstellungen neu.", ("OK", () => { })); break;
            case SessionEnd.NotDetected: Toast($"{g.Title} wurde nicht erkannt. Die Optimierung ist wieder aus."); break;
        }
    }

    // ---------- Sonstiges ----------

    public void Toast(string text)
    {
        var label = Ui.Text(text, 22, Skin.Light ? Colors.White : Skin.Text, FontWeight.Medium, 1100);
        label.TextWrapping = TextWrapping.Wrap;
        var toast = new Border
        {
            Background = Ui.Brush(Color.Parse("#F01C1F1E")), CornerRadius = new CornerRadius(26), Padding = new Thickness(28, 14), Child = label,
            HorizontalAlignment = HorizontalAlignment.Center, BoxShadow = BoxShadows.Parse("0 8 30 0 #70000000")
        };
        _toasts.Children.Add(toast);
        while (_toasts.Children.Count > 2) _toasts.Children.RemoveAt(0);
        DispatcherTimer.RunOnce(() => _toasts.Children.Remove(toast), TimeSpan.FromSeconds(4));
    }

    public async void Rescan()
    {
        if (Model.Demo) { Toast("In der Demo wird nicht gesucht"); return; }
        if (Model.Scanning) return;
        Toast("Suche nach Spielen …");
        await Model.Scan();
        Toast(Model.Games.Count == 1 ? "1 Spiel gefunden" : $"{Model.Games.Count} Spiele gefunden");
    }

    public async void AddGame()
    {
        if (Model.Demo || TopLevel.GetTopLevel(this) is not { } top) return;
        var files = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Spiel auswählen", FileTypeFilter = [new FilePickerFileType("Programme") { Patterns = ["*.exe"] }]
        });
        if (files.FirstOrDefault()?.TryGetLocalPath() is not { } exe) return;
        await Model.AddManual(exe);
        Toast("Spiel hinzugefügt");
    }

    public void ApplyFullscreen()
    {
        if (TopLevel.GetTopLevel(this) is Window w) w.WindowState = Model.Config.Fullscreen ? WindowState.FullScreen : WindowState.Normal;
    }
}
