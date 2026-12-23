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
public sealed partial class MainView : Panel
{
    private sealed record Overlay(Control Root, Action? OnBack, NavItem? Previous, Func<PadAction, bool>? Handle, IReadOnlyList<(PadAction, string)> Hints);

    private static readonly (string Label, string Icon)[] Tabs = [("Start", "home"), ("Bibliothek", "library"), ("Leistung", "gauge"), ("Einstellungen", "settings")];

    public AppModel Model { get; }
    public Skin Skin { get; private set; }
    public Navigator Nav { get; }
    public Backdrop Backdrop { get; private set; } = null!;
    public Page Page => _pages[_tab];
    public GlyphSet? Controller { get; private set; }
    /// <summary>Titelmusik, vom Fenster gesetzt.</summary>
    public ThemeMusic? Music { get; set; }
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
    private bool _wasOpen = true;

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
        tick.Tick += (_, _) => { if (!IsEffectivelyVisible) return; UpdateClock(); if (!HasOverlay) Page.Tick(); WatchFriends(); WatchIdle(); _quickTick?.Invoke(); };
        var background = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        background.Tick += (_, _) => BackgroundWork();
        AttachedToVisualTree += (_, _) => { tick.Start(); background.Start(); };
        DetachedFromVisualTree += (_, _) => { tick.Stop(); background.Stop(); };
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
        var grid = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto,76") };
        BuildHeader(grid);
        UpdateClock();
        Grid.SetRow(_content, 1);
        grid.Children.Add(_content);
        var foot = new Panel { Margin = new Thickness(Skin.Light ? 50 : 0, 0), Children = { _hints } };
        if (Skin.Light) foot.Children.Add(new Border { Height = 1.5, Background = Ui.Brush(Skin.Muted), VerticalAlignment = VerticalAlignment.Top });
        _hints.Margin = new Thickness(0, 0, Skin.Light ? 50 : 100, 0);
        Grid.SetRow(foot, 3);
        grid.Children.Add(foot);

        _base = new Panel { Children = { grid } };
        _layers = new Panel();
        _surface.Children.Clear();
        _surface.Children.AddRange([Backdrop, _base]);
        if (_intro is not null) _surface.Children.Add(_intro);
        if (_show is not null) _surface.Children.Add(_show);
        _surface.Children.AddRange([_layers, _toasts.At(HorizontalAlignment.Center, VerticalAlignment.Top, new Thickness(0, 40, 0, 0))]);
        TextElement.SetForeground(_surface, Ui.Brush(Skin.Text));
        // Die Xbox nutzt Segoe UI, das auf jedem Windows vorhanden ist
        if (OperatingSystem.IsWindows() && Skin.Header == HeaderStyle.Xbox) TextElement.SetFontFamily(_surface, new FontFamily("Segoe UI"));
        else _surface.ClearValue(TextElement.FontFamilyProperty);
        _overlays.Clear();
        _sessionOverlay = _friendsOverlay = null;
        Nav.Reset();
        Nav.Scope = _base;
        Rebuild(null);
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
        if (Page is not (HomePage or LibraryPage)) Music?.Want(null);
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
        Appear(_content);
    }

    /// <summary>Kurz von unten einblenden.</summary>
    private static void Appear(Control c)
    {
        c.Transitions = null;
        c.Opacity = 0;
        c.RenderTransform = Avalonia.Media.Transformation.TransformOperations.Parse("translateY(26px)");
        Dispatcher.UIThread.Post(() =>
        {
            c.Transitions = [Ui.Number(OpacityProperty, 220), Ui.Move(260)];
            c.Opacity = 1;
            c.RenderTransform = Avalonia.Media.Transformation.TransformOperations.Parse("translateY(0px)");
        }, DispatcherPriority.Background);
    }

    /// <param name="keep">false zeigt den Skin nur zur Probe.</param>
    /// <summary>Zuletzt geöffnete Kategorie der Einstellungen.</summary>
    public int SettingsCategory { get; set; }

    public void SetSkin(Skin skin, bool keep = true)
    {
        if (skin == Skin) return;
        if (keep) Model.Store.Update(c => c.Skin = skin.Id);
        Skin = skin;
        CloseKeyboard();
        var card = Nav.Current?.Key;
        BuildAll();
        if (card?.StartsWith("skin:") == true && !HasOverlay) Nav.FocusKey(card);
    }

    private GlyphSet Glyphs => Model.Config.Glyphs switch
    {
        "Xbox" => GlyphSet.Xbox, "PlayStation" => GlyphSet.PlayStation, "PlayStation 4" => GlyphSet.Ps4, "Switch" => GlyphSet.Switch, "Tastatur" => GlyphSet.Keyboard,
        _ => Controller ?? GlyphSet.Keyboard
    };

    public void SetController(GlyphSet? kind)
    {
        if (Controller == kind) return;
        Controller = kind;
        RefreshHints();
        _intro?.DeviceChanged();
        _show?.DeviceChanged();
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

    private void Sound(Sfx sfx) { if (Model.Config.Sound) Sounds.Play(Skin.Id, sfx); }

    public event Action<double, int>? Rumble;
    public void Vibrate(double strength, int ms) { if (Model.Config.Vibration) Rumble?.Invoke(strength, ms); }

    public void Handle(PadAction action)
    {
        Touched();
        if (SkipBoot()) return;
        if (_show is { Leaving: false } show && !HasOverlay) { show.Handle(action); return; }
        // Auch beim Ausblenden noch schlucken, sonst startet ein Druck zu viel gleich ein Spiel
        if (_intro is { } intro && !HasOverlay) { intro.Handle(action); return; }
        switch (action)
        {
            case PadAction.Up or PadAction.Down or PadAction.Left or PadAction.Right:
                _typedLast = false;
                if (Nav.Move(action)) Sound(Sfx.Move);
                else { Sound(Sfx.Edge); Vibrate(0.15, 40); }
                return;
            case PadAction.Confirm when _typedLast && _submit is { } submit:
                submit();
                return;
            case PadAction.Confirm:
                if (Nav.Current is not { Confirm: { } confirm } item || !Nav.Items().Contains(item)) { Nav.FocusKey(null); return; }
                Sound(Sfx.Confirm);
                confirm();
                return;
        }
        if (HasOverlay)
        {
            var top = _overlays[^1];
            if (top.Handle?.Invoke(action) == true) return;
            if (action == PadAction.Back) { Sound(Sfx.Back); if (top.OnBack is { } back) back(); else Pop(); }
            return;
        }
        if (Page.Handle(action)) return;
        switch (action)
        {
            case PadAction.Back:
                Sound(Sfx.Back);
                if (_tab != 0) Open(0); else Nav.FocusKey(null);
                break;
            case PadAction.PrevTab: Open((_tab + Tabs.Length - 1) % Tabs.Length); Sound(Sfx.Move); break;
            case PadAction.NextTab: Open((_tab + 1) % Tabs.Length); Sound(Sfx.Move); break;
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
        if ((_intro is not null || _show is { Leaving: false }) && !HasOverlay) return;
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
        Appear(content);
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
        if (!HasOverlay) _preview = null;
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

    private NavItem Option(string label, string? icon, Action action, string? key = null)
    {
        var item = new NavItem
        {
            Key = key ?? label, Group = "overlay", Confirm = action, CornerRadius = new CornerRadius(Math.Min(Skin.Radius, 16)), BorderThickness = new Thickness(3), Padding = new Thickness(20, 13)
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

    private void Menu(string title, string text, IEnumerable<(string Label, string? Icon, Action Action)> options, double width = 680)
    {
        Overlay? me = null;
        me = Push(Card(title, text, width, options.Select(o => (Control)Option(o.Label, o.Icon, () => { Remove(me!); o.Action(); })).ToArray()));
    }

    public void ShowGameMenu(Game g)
    {
        if (!g.Installed)
        {
            (string, string?, Action) shop = g.Id.StartsWith("steam:")
                ? ("Im Steam-Shop ansehen", "info", () => { Minimize?.Invoke(); WindowsTools.OpenUrl("steam://store/" + g.Id[6..]); })
                : ("Zum Epic Games Store", "info", () => { Minimize?.Invoke(); WindowsTools.OpenUrl("https://store.epicgames.com/de/"); });
            (string, string?, Action) install = Model.Installing.TryGetValue(g.Id, out var running)
                ? ("Installation abbrechen", "stop", running.Cancel.Cancel)
                : ("Installieren", "download", () => Install(g));
            Menu(g.Title, InstallState(g), [install, shop, ("Schließen", null, () => { })]);
            return;
        }
        var watched = !Model.Config.NoDetect.Contains(g.Id);
        var options = new List<(string, string?, Action)>
        {
            ("Spielen", "play", () => Launch(g)),
            ("Spielseite öffnen", "info", () => ShowDetails(g)),
            (g.Favorite ? "Aus Favoriten entfernen" : "Zu Favoriten", "heart", () => ToggleFavorite(g)),
            ("In Ordner legen", "folder", () => ShowFolders(g)),
            (g.Hidden ? "Wieder anzeigen" : "Ausblenden", "grid", () =>
            {
                Model.ToggleHidden(g);
                Toast(g.Hidden ? $"{g.Title} ist ausgeblendet. In der Bibliothek unter „Ausgeblendet“ holst du es zurück." : $"{g.Title} wird wieder angezeigt");
                Rebuild();
            })
        };
        options.Add((watched ? "Nicht mehr automatisch erkennen" : "Wieder automatisch erkennen", "gauge", () =>
        {
            Model.Store.Update(c => { if (!c.NoDetect.Remove(g.Id)) c.NoDetect.Add(g.Id); });
            Toast(watched ? $"{g.Title} wird nur noch begleitet, wenn du es hier startest" : $"{g.Title} wird wieder überall erkannt");
        }));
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

    /// <summary>Zurück in die Skin-Welten, von überall aus.</summary>
    public void ChooseSkin() => PlayIntro(start: Chapter.Skins);

    /// <summary>Die Einführung noch einmal, etwa für einen neuen Controller.</summary>
    private void ShowWizard() => Ask("Noch einmal ansehen", "Mit einem anderen Controller zeigt Gameview dessen Bild und Tasten.",
        ("Nur den Controller testen", () => PlayIntro(start: Chapter.Device)), ("Die ganze Einführung", () => PlayIntro()), ("Abbrechen", () => { }));

    private void ShowPower()
    {
        Action Pc(Action action) => async () =>
        {
            if (Model.Demo) { Toast("In der Demo passiert hier nichts"); return; }
            await Task.Run(Model.Optimizer.Stop); // erst den Energieplan zurückstellen
            action();
        };
        Menu("Menü", "", [
            ("Skin wechseln", "image", ChooseSkin),
            ("Einführung und Controller-Test", "pad", ShowWizard),
            ("Profil wechseln", "friends", ShowProfiles),
            // Aufnahmen gibt es nur unter Windows, dort steht stattdessen das Installieren
            Model.Unix is null ? ("Galerie", "camera", () => ShowGallery()) : ("Spiele installieren", "download", ShowInstallMenu),
            ($"Dein Jahr {YearReview.Current(DateTime.Now)}", "star", ShowYear),
            ("Ruhemodus", "moon", StartDream),
            ("Gameview beenden", "home", () => Quit?.Invoke()),
            ("Zum Desktop", "grid", () => Minimize?.Invoke()),
            ("Energie sparen", "power", Pc(WindowsTools.Sleep)),
            ("PC neu starten", "power", () => Ask("PC neu starten?", "Nicht gespeicherte Arbeit in anderen Programmen geht verloren.", ("Neu starten", Pc(WindowsTools.Restart)), ("Abbrechen", () => { }))),
            ("PC herunterfahren", "power", () => Ask("PC herunterfahren?", "Nicht gespeicherte Arbeit in anderen Programmen geht verloren.", ("Herunterfahren", Pc(WindowsTools.Shutdown)), ("Abbrechen", () => { }))),
            ("Schließen", null, () => { })
        ]);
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
        if (!g.Installed) { Install(g); return; }
        if (Model.Session.Phase != SessionPhase.Idle)
        {
            ShowSession(true);
            Toast($"{Model.Session.Game?.Title} läuft noch");
            return;
        }
        if (Model.NeedsRunner(g)) { OfferRunner(g); return; }
        Sound(Sfx.Launch);
        Vibrate(0.6, 250);
        _ = Model.Session.Start(g);
    }

    /// <summary>Während ein Spiel startet oder läuft, liegt dieser Schirm über allem.</summary>
    public void ShowSession() => ShowSession(false);

    private void ShowSession(bool fromUser)
    {
        Music?.Update();
        if (_sessionOverlay is { } old) { _sessionOverlay = null; Remove(old); }
        var session = Model.Session;
        if (session.Game is not { } g) return;
        var running = session.Phase == SessionPhase.Running;
        if (running) CountTrophies(g);
        _sessionOverlay = running ? QuickMenu(g)
            : Push(Card(g.Title, $"Wird über {g.Launcher} gestartet …", 720, Option("Nicht mehr warten", null, session.StopWatching)), CloseSession, dim: 0.75);
        if (!running || fromUser) return;
        _wasOpen = TopLevel.GetTopLevel(this) is not Window { WindowState: WindowState.Minimized };
        Minimize?.Invoke();
    }

    public void ShowSessionIfHidden() { if (_sessionOverlay is null) ShowSession(fromUser: true); }

    private void CloseSession() { if (_sessionOverlay is { } s) { _sessionOverlay = null; Remove(s); } }

    private void OnEnded(Game g, SessionEnd end, string? error)
    {
        CloseSession();
        Music?.Update();
        NewTrophies(g);
        Recorder?.Stop();
        foreach (var game in Model.Games) Core.Library.GameLibrary.Apply(game, Model.Config);
        if (end is SessionEnd.Cancelled) Model.Watcher.Skip();
        // Wer sein Spiel vom Desktop aus gestartet hat, will danach auch wieder dorthin
        if (end is SessionEnd.Finished && (!Model.Session.External || _wasOpen)) Restore?.Invoke();
        Rebuild();
        switch (end)
        {
            case SessionEnd.Failed: Ask($"{g.Title} ließ sich nicht starten", $"{error}\n\nPrüfe, ob {g.Launcher} noch installiert ist, und suche in den Einstellungen neu.", ("OK", () => { })); break;
            case SessionEnd.NotDetected when !Model.Session.External: Toast($"{g.Title} wurde nicht erkannt. Die Optimierung ist wieder aus."); break;
        }
        if (!Model.Session.External) AfterPlaying(g, end);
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
            Title = "Spiel auswählen", FileTypeFilter = [new FilePickerFileType("Programme") { Patterns = OperatingSystem.IsWindows() ? ["*.exe"] : ["*.exe", "*.sh", "*.AppImage", "*.x86_64", "*.app"] }]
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
