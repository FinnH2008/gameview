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

    private static (string Label, string Icon)[] Tabs => [(T("Start"), "home"), (T("Bibliothek"), "library"), (T("Leistung"), "gauge"), (T("Einstellungen"), "settings")];

    public AppModel Model { get; }
    public Skin Skin { get; private set; }
    public Navigator Nav { get; }
    public Backdrop Backdrop { get; private set; } = null!;
    internal FocusGlow Glow { get; private set; } = null!;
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
    private ContentControl _content = new(), _left = new();
    private StackPanel _hints = new();
    private readonly StackPanel _toasts = Ui.Column(10);
    private TextBlock _clock = new();
    private Overlay? _sessionOverlay;
    private int _tab;
    private bool _wasOpen = true;
    private Graphics.Watch? _watch;

    /// <summary>Während eines Spiels gibt Gameview den Speicher der Grafikkarte frei.</summary>
    private void Quieten(bool on) { Graphics.Modest = on; _watch?.InvalidateVisual(); }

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
        tick.Tick += (_, _) => { if (!IsEffectivelyVisible || Behind) return; UpdateClock(); if (!HasOverlay) Page.Tick(); WatchFriends(); WatchIdle(); _quickTick?.Invoke(); };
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
        (Ui.Large, Ui.Calm) = (Model.Config.LargeText, Model.Config.LessMotion ?? Core.Host.WindowsTools.PrefersCalm);
        if (Model.Config.Sound) Sounds.Warm(Skin.Id);
        Backdrop = new Backdrop(Skin);
        _content = new ContentControl { HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch };
        _hints = Ui.Row(12).At(HorizontalAlignment.Right, VerticalAlignment.Center);
        var grid = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto,76") };
        BuildHeader(grid);
        UpdateClock();
        Grid.SetRow(_content, 1);
        grid.Children.Add(_content);
        _left = new ContentControl().At(HorizontalAlignment.Left, VerticalAlignment.Center, new Thickness(100, 0, 0, 0));
        var foot = new Panel { Margin = new Thickness(Skin.Light ? 50 : 0, 0), Children = { _left, _hints } };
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
        Glow = new FocusGlow(() => Skin, () => _intro is null && _show is null || HasOverlay ? Nav.Current : null);
        _surface.Children.AddRange([_layers, Glow, _toasts, _watch = new Graphics.Watch()]);
        TextElement.SetForeground(_surface, Ui.Brush(Skin.Text));
        // Die Xbox nutzt Segoe UI, das auf jedem Windows vorhanden ist
        if (OperatingSystem.IsWindows() && Skin.Header == HeaderStyle.Xbox) TextElement.SetFontFamily(_surface, new FontFamily("Segoe UI"));
        else if (Skin.Id == "gameview") TextElement.SetFontFamily(_surface, Blick.Body);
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

    /// <summary>Die Seite wird frisch geöffnet und nicht nur aufgefrischt.</summary>
    internal bool Arriving { get; private set; }

    public void RebuildIf(Page page) { if (Page == page) Rebuild(); }

    public void Rebuild(string? key, bool resetScroll = true)
    {
        var scroll = _content.GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault()?.Offset ?? default;
        Arriving = resetScroll;
        if (Page is not HomePage) Backdrop.Clear();
        if (Page is not (HomePage or LibraryPage)) Music?.Want(null);
        _content.Content = Page.Build();
        _left.Content = Page.Foot;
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
        Style.Enter(Skin, _content, Style.Entry.Page);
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

    /// <summary>Schriftgröße oder Bewegung geändert: alles neu aufbauen.</summary>
    internal void Restyle()
    {
        var here = Nav.Current?.Key;
        BuildAll();
        Nav.FocusKey(here);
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

    private Sfx? _next;

    /// <summary>Es klingt immer nur ein Ton. Löst ein Druck mehrere aus, gewinnt der bedeutsamste.</summary>
    private void Sound(Sfx sfx)
    {
        if (!Model.Config.Sound) return;
        static int Weight(Sfx s) => s switch { Sfx.Boot => 6, Sfx.Launch => 5, Sfx.Notify => 4, Sfx.Open => 3, Sfx.Tab => 2, Sfx.Confirm or Sfx.Back => 1, _ => 0 };
        if (_next is { } waiting) { if (Weight(sfx) > Weight(waiting)) _next = sfx; return; }
        _next = sfx;
        Dispatcher.UIThread.Post(() => { if (_next is { } now) Sounds.Play(Skin.Id, now); _next = null; });
    }

    public event Action<double, int>? Rumble;
    public void Vibrate(double strength, int ms) { if (Model.Config.Vibration) Rumble?.Invoke(strength, ms); }

    public void Handle(PadAction action)
    {
        Touched();
        if (SkipBoot()) return;
        _arrival?.Hurry();
        if (_show is { Leaving: false } show && !HasOverlay) { show.Handle(action); return; }
        // Auch beim Ausblenden noch schlucken, sonst startet ein Druck zu viel gleich ein Spiel
        if (_intro is { } intro && !HasOverlay) { intro.Handle(action); return; }
        switch (action)
        {
            case PadAction.Up or PadAction.Down or PadAction.Left or PadAction.Right:
                _typedLast = false;
                if (!HasOverlay && Page.Step(action) || Nav.Move(action)) Sound(Sfx.Move);
                else { Sound(Sfx.Edge); Vibrate(0.15, 40); }
                return;
            case PadAction.Confirm when _typedLast && _submit is { } submit:
                submit();
                return;
            case PadAction.Confirm:
                if (Nav.Current is not { Confirm: { } confirm } item || !Nav.Items().Contains(item)) { Nav.FocusKey(null); return; }
                Sound(Sfx.Confirm);
                Glow.Press();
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
            case PadAction.PrevTab: Open((_tab + Tabs.Length - 1) % Tabs.Length); Sound(Sfx.Tab); break;
            case PadAction.NextTab: Open((_tab + 1) % Tabs.Length); Sound(Sfx.Tab); break;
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
        var overlay = new Overlay(root, onBack, Nav.Current, handle, hints.Length > 0 ? hints : [(PadAction.Confirm, T("Auswählen")), (PadAction.Back, T("Schließen"))]);
        _overlays.Add(overlay);
        Sound(Sfx.Open);
        _layers.Children.Add(root);
        Style.Enter(Skin, content, Style.Entry.Dialog);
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

    private Control Card(string title, string text, double width, params Control[] children) => Style.Dialog(Skin, title, text, width, children);

    private NavItem Option(string label, string? icon, Action action, string? key = null)
    {
        var item = new NavItem { Key = key ?? label, Group = "overlay", Confirm = action, BorderThickness = new Thickness(3) };
        item.Look = on => Style.Option(Skin, item, label, icon, on);
        item.Look(false);
        return item;
    }

    /// <summary>Auswahl anzeigen. Der Dialog schließt sich vor der Aktion.</summary>
    public void Ask(string title, string text, params (string Label, Action Action)[] options) => Menu(title, text, options.Select(o => (o.Label, (string?)null, o.Action)));

    private void Menu(string title, string text, IEnumerable<(string Label, string? Icon, Action Action)> options, double width = 680, Game? about = null)
    {
        Overlay? me = null;
        me = Push(Style.Dialog(Skin, title, text, width, options.Select(o => (Control)Option(o.Label, o.Icon ?? Sign(o.Label), () => { Remove(me!); o.Action(); })).ToArray(), about is null ? null : Thumb(about)));
    }

    /// <summary>Das übliche Zeichen zu einer Antwort, damit jede Zeile eines hat.</summary>
    private static string Sign(string label) =>
        Has(label, "löschen", "entfernen", "deinstall", "delete", "remove", "uninstall") ? "trash"
        : label is "Schließen" or "Abbrechen" or "Später" or "Close" or "Cancel" or "Later" || label.StartsWith("Nicht") || label.StartsWith("Stop") ? "close"
        : Has(label, "beenden", "herunterfahren", "quit", "shut down") ? "power"
        : Has(label, "neu starten", "restart") ? "again"
        : Has(label, "Controller") ? "pad"
        : Has(label, "installieren", "laden", "einrichten", "install", "download", "set up") ? "download"
        : label is "OK" or "Ja" or "Yes" || label.StartsWith("Fertig") || label.StartsWith("Done") ? "check" : "right";

    private static bool Has(string label, params string[] words) => words.Any(w => label.Contains(w, StringComparison.CurrentCultureIgnoreCase));

    /// <summary>Kleines Cover für den Kopf eines Dialogs.</summary>
    private Control Thumb(Game g)
    {
        if (Skin.Id == "gameview") return new Shutter { Height = 236, Hinge = 0 }.With(s => s.Show(new Pane(g)));
        var size = Skin.Id == "switch" ? 150 : 118;
        var art = new GameArt(g, size, size, 240) { Named = false };
        art.Show(true);
        return new Border { Width = size, Height = size, ClipToBounds = true, CornerRadius = new CornerRadius(Skin.Id switch { "ps5" => 22, "ps4" => 0, _ => 6 }), Child = art };
    }

    public void ShowGameMenu(Game g)
    {
        if (!g.Installed)
        {
            (string, string?, Action) shop = g.Id.StartsWith("steam:")
                ? (T("Im Steam-Shop ansehen"), "info", () => { Minimize?.Invoke(); WindowsTools.OpenUrl("steam://store/" + g.Id[6..]); })
                : (T("Zum Epic Games Store"), "info", () => { Minimize?.Invoke(); WindowsTools.OpenUrl("https://store.epicgames.com/" + (English ? "en-US/" : "de/")); });
            (string, string?, Action) install = Model.Installing.TryGetValue(g.Id, out var running)
                ? (T("Installation abbrechen"), "stop", running.Cancel.Cancel)
                : (T("Installieren"), "download", () => Install(g));
            Menu(g.Title, InstallState(g), [install, shop, (T("Schließen"), null, () => { })], about: g);
            return;
        }
        var watched = !Model.Config.NoDetect.Contains(g.Id);
        var options = new List<(string, string?, Action)>
        {
            (T("Spielen"), "play", () => Launch(g)),
            (T("Spielseite öffnen"), "info", () => ShowDetails(g)),
            (g.Favorite ? T("Aus Favoriten entfernen") : T("Zu Favoriten"), "heart", () => ToggleFavorite(g)),
            (T("In Ordner legen"), "folder", () => ShowFolders(g)),
            (g.Hidden ? T("Wieder anzeigen") : T("Ausblenden"), "grid", () =>
            {
                Model.ToggleHidden(g);
                Toast(g.Hidden ? T($"{g.Title} ist ausgeblendet. In der Bibliothek unter „Ausgeblendet“ holst du es zurück.") : T($"{g.Title} wird wieder angezeigt"));
                Rebuild();
            })
        };
        options.Add((watched ? T("Nicht mehr automatisch erkennen") : T("Wieder automatisch erkennen"), "gauge", () =>
        {
            Model.Store.Update(c => { if (!c.NoDetect.Remove(g.Id)) c.NoDetect.Add(g.Id); });
            Toast(watched ? T($"{g.Title} wird nur noch begleitet, wenn du es hier startest") : T($"{g.Title} wird wieder überall erkannt"));
        }));
        if (Model.RemovalOf(g).Kind != Core.Library.RemovalKind.None) options.Add((T("Deinstallieren"), "trash", () => AskRemove(g)));
        if (g.Store == "Eigene") options.Add((T("Aus Gameview entfernen"), null, () => _ = Model.RemoveManual(g)));
        options.Add((T("Schließen"), null, () => { }));
        Menu(g.Title, $"{g.From}   ·   {Ui.PlayTime(g.PlaySeconds)}{(Model.SizeOf(g) is > 0 and { } size ? $"   ·   {Ui.Size(size)}" : "")}", options, about: g);
    }

    public void ToggleFavorite(Game g)
    {
        Model.ToggleFavorite(g);
        Toast(g.Favorite ? T($"{g.Title} ist jetzt ein Favorit") : T($"{g.Title} ist kein Favorit mehr"));
        Rebuild();
    }

    /// <summary>Zurück in die Skin-Welten, von überall aus.</summary>
    public void ChooseSkin() => PlayIntro(start: Chapter.Skins);

    /// <summary>Die Einführung noch einmal, etwa für einen neuen Controller.</summary>
    private void ShowWizard() => Ask(T("Noch einmal ansehen"), T("Mit einem anderen Controller zeigt Gameview dessen Bild und Tasten."),
        (T("Nur den Controller testen"), () => PlayIntro(start: Chapter.Device)), (T("Die ganze Einführung"), () => PlayIntro()), (T("Abbrechen"), () => { }));

    private void ShowPower()
    {
        Action Pc(Action action) => async () =>
        {
            if (Model.Demo) { Toast(T("In der Demo passiert hier nichts")); return; }
            await Task.Run(Model.Optimizer.Stop); // erst den Energieplan zurückstellen
            action();
        };
        List<Deed> play =
        [
            new(T("Skin wechseln"), T("Skin wechseln"), "image", ChooseSkin),
            new(T("Einführung und Controller-Test"), T("Einführung und Test"), "pad", ShowWizard),
            new(T("Profil wechseln"), T("Profil wechseln"), "friends", ShowProfiles),
            // Aufnahmen gibt es nur unter Windows, dort steht stattdessen das Installieren
            Model.Unix is null ? new(T("Galerie"), T("Galerie"), "camera", () => ShowGallery()) : new(T("Spiele installieren"), T("Spiele installieren"), "download", ShowInstallMenu),
            new(T($"Dein Jahr {YearReview.Current(DateTime.Now)}"), T($"Dein Jahr {YearReview.Current(DateTime.Now)}"), "star", ShowYear),
            new(T("Ruhemodus"), T("Ruhemodus"), "moon", StartDream)
        ];
        List<Deed> pc =
        [
            new(T("Gameview beenden"), T("Gameview beenden"), "home", () => Quit?.Invoke()),
            new(T("Zum Desktop"), T("Zum Desktop"), "grid", () => Minimize?.Invoke()),
            new(T("Energie sparen"), T("Energie sparen"), "sleep", Pc(WindowsTools.Sleep)),
            new(T("PC neu starten"), T("PC neu starten"), "again", () => Ask(T("PC neu starten?"), T("Nicht gespeicherte Arbeit in anderen Programmen geht verloren."), (T("Neu starten"), Pc(WindowsTools.Restart)), (T("Abbrechen"), () => { }))),
            new(T("PC herunterfahren"), T("PC herunterfahren"), "power", () => Ask(T("PC herunterfahren?"), T("Nicht gespeicherte Arbeit in anderen Programmen geht verloren."), (T("Herunterfahren"), Pc(WindowsTools.Shutdown)), (T("Abbrechen"), () => { })))
        ];
        PowerMenu(play, pc);
    }

    // ---------- Spielsitzung ----------

    public event Action? Quit, Minimize, Restore;

    public void Launch(Game g)
    {
        if (!g.Installed) { Install(g); return; }
        if (Model.Session.Phase != SessionPhase.Idle)
        {
            ShowSession(true);
            Toast(T($"{Model.Session.Game?.Title} läuft noch"));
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
        var kept = _sessionOverlay;
        var session = Model.Session;
        if (session.Game is not { } g) { CloseSession(); return; }
        var running = session.Phase == SessionPhase.Running;
        Quieten(running);
        if (running) CountTrophies(g);
        if (running && _handover is not null)
        {
            // Der Prozess läuft, zu sehen ist noch nichts. Die Bühne bleibt stehen, bis das Fenster da ist
            if (kept is null && fromUser) _sessionOverlay = Push(LaunchStage(g, session.StopWatching), CloseSession, dim: 0.75);
            if (_launchStatus is not null) _launchStatus.Text = T("Gleich geht’s los …");
            return;
        }
        if (kept is not null) { _sessionOverlay = null; Remove(kept); }
        _sessionOverlay = running ? QuickMenu(g)
            : Push(LaunchStage(g, session.StopWatching), CloseSession, dim: 0.75);
        if (!running && !fromUser) Await(g);
        if (!running || fromUser) return;
        _wasOpen = TopLevel.GetTopLevel(this) is not Window { WindowState: WindowState.Minimized };
        Minimize?.Invoke();
    }

    public void ShowSessionIfHidden() { if (_sessionOverlay is null) ShowSession(fromUser: true); }

    private void CloseSession() { if (_sessionOverlay is { } s) { _sessionOverlay = null; Remove(s); } }

    private void OnEnded(Game g, SessionEnd end, string? error)
    {
        EndHandover();
        _handed = false;
        Quieten(false);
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
            case SessionEnd.Failed: Ask(T($"{g.Title} ließ sich nicht starten"), T($"{error}\n\nPrüfe, ob {g.Launcher} noch installiert ist, und suche in den Einstellungen neu."), ("OK", () => { })); break;
            case SessionEnd.NotDetected when !Model.Session.External: Toast(T($"{g.Title} wurde nicht erkannt. Die Optimierung ist wieder aus.")); break;
        }
        if (!Model.Session.External) AfterPlaying(g, end);
    }

    // ---------- Sonstiges ----------

    public void Toast(string text)
    {
        var (toast, x, y, margin) = Style.Toast(Skin, text);
        (_toasts.HorizontalAlignment, _toasts.VerticalAlignment, _toasts.Margin) = (x, y, margin);
        _toasts.Children.Add(toast);
        Sound(Sfx.Notify);
        Style.Enter(Skin, toast, Style.Entry.Toast);
        while (_toasts.Children.Count > 2) _toasts.Children.RemoveAt(0);
        DispatcherTimer.RunOnce(() => _toasts.Children.Remove(toast), TimeSpan.FromSeconds(4));
    }

    public async void Rescan()
    {
        if (Model.Demo) { Toast(T("In der Demo wird nicht gesucht")); return; }
        if (Model.Scanning) return;
        Toast(T("Suche nach Spielen …"));
        await Model.Scan();
        Toast(Model.Games.Count == 1 ? T("1 Spiel gefunden") : T($"{Model.Games.Count} Spiele gefunden"));
    }

    public async void AddGame()
    {
        if (Model.Demo || TopLevel.GetTopLevel(this) is not { } top) return;
        var files = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = T("Spiel auswählen"), FileTypeFilter = [new FilePickerFileType(T("Programme")) { Patterns = OperatingSystem.IsWindows() ? ["*.exe"] : ["*.exe", "*.sh", "*.AppImage", "*.x86_64", "*.app"] }]
        });
        if (files.FirstOrDefault()?.TryGetLocalPath() is not { } exe) return;
        await Model.AddManual(exe);
        Toast(T("Spiel hinzugefügt"));
    }

    public void ApplyFullscreen()
    {
        if (TopLevel.GetTopLevel(this) is Window w) w.WindowState = Model.Config.Fullscreen ? WindowState.FullScreen : WindowState.Normal;
    }
}
