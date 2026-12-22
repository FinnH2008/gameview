using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Gameview.Core;
using Gameview.Core.Host;
using Gameview.Core.Library;

namespace Gameview;

// Tastatur, Spielseite, Ordner, Bildauswahl, Schnellmenü und Startanimation.
public sealed partial class MainView
{
    // ---------- Bildschirmtastatur ----------

    private Action<string>? _typed;
    private Action? _submit;
    private bool _typedLast; // zuletzt auf der echten Tastatur getippt: dann schließt Enter ab
    public bool Typing => _typed is not null;

    public bool TypeText(string text)
    {
        if (_typed is null) return false;
        _typedLast = true;
        _typed(text);
        return true;
    }

    private void CloseKeyboard() { _typed = null; _submit = null; _typedLast = false; }

    public void ShowSearch()
    {
        if (!Model.Games.Any() || Typing) return;
        var results = Ui.Column(8);
        Overlay? me = null;
        me = Keyboard("Spiel suchen", "", results, query =>
        {
            results.Children.Clear();
            if (query.Length == 0) return;
            var hits = Model.Visible.Concat(Model.NotInstalled).Where(g => g.Title.Contains(query, StringComparison.CurrentCultureIgnoreCase))
                .OrderBy(g => !g.Installed).ThenBy(g => !g.Title.StartsWith(query, StringComparison.CurrentCultureIgnoreCase)).ThenBy(g => g.Title).Take(5).ToList();
            foreach (var g in hits) results.Children.Add(Option(g.Title, g.Installed ? "play" : "download", () => { CloseKeyboard(); Remove(me!); Launch(g); }));
            if (hits.Count == 0) results.Children.Add(Ui.Text("Keine Treffer", 23, Skin.Muted));
        }, _ => { }, () =>
        {
            _typedLast = false;
            if (results.Children.OfType<NavItem>().FirstOrDefault() is { } first) Nav.Focus(first);
        });
    }

    /// <summary>Text eingeben. Leere Eingaben zählen als Abbruch.</summary>
    public void ShowKeyboard(string title, string initial, Action<string> done)
    {
        if (!Typing) Keyboard(title, initial, null, _ => { }, done, null);
    }

    private Overlay Keyboard(string placeholder, string initial, StackPanel? side, Action<string> changed, Action<string> done, Action? submit)
    {
        var query = initial;
        var field = Ui.Text("", 34, Skin.Text, FontWeight.Medium);
        Overlay? me = null;
        void Close() { CloseKeyboard(); Remove(me!); }
        void Finish() { Close(); if (query.Trim().Length > 0) done(query.Trim()); }
        void Update()
        {
            field.Text = query.Length == 0 ? placeholder : query + "|";
            field.Foreground = Ui.Brush(query.Length == 0 ? Skin.Muted : Skin.Text);
            changed(query);
        }
        void Type(string s) { if (query.Length < 24) query = (query + s).TrimStart(); Update(); }
        // Namen beginnen mit einem Großbuchstaben, bei der Suche ist es egal
        void Key(char c) => Type(side is null && (query.Length == 0 || query[^1] == ' ') ? char.ToUpper(c).ToString() : c.ToString());
        void Delete() { if (query.Length > 0) query = query[..^1]; Update(); }

        var keys = Ui.Column(8);
        foreach (var line in new[] { "1234567890", "qwertzuiop", "asdfghjklö", "yxcvbnmäüß" })
        {
            var row = Ui.Row(8);
            foreach (var c in line) row.Children.Add(KeyCap(c.ToString().ToUpper(), 72, () => Key(c)));
            keys.Children.Add(row);
        }
        keys.Children.Add(Ui.Row(8, KeyCap("Leerzeichen", 312, () => Type(" ")), KeyCap("Löschen", 232, Delete), KeyCap("Fertig", 232, Finish)));
        var box = new Border { Background = Ui.Brush(Skin.Muted, 0.14), CornerRadius = new CornerRadius(10), Padding = new Thickness(20, 12), Child = field };
        var body = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 34, Children = { keys } };
        if (side is not null)
        {
            side.Height = 330;
            Grid.SetColumn(side, 1);
            body.Children.Add(side);
        }
        Update();
        _typed = s => { if (s == "\b") Delete(); else Type(s); };
        _submit = submit ?? Finish;
        me = Push(Card("", "", side is null ? 872 : 1480, box, body), Close, a =>
        {
            if (a != PadAction.Favorite) return false;
            Delete();
            return true;
        }, 0.62, (PadAction.Confirm, "Eingeben"), (PadAction.Favorite, "Löschen"), (PadAction.Back, "Schließen"));
        return me;
    }

    // ---------- Spielseite ----------

    public void ShowDetails(Game g, string? focus = null)
    {
        Overlay? me = null;
        void Reopen(string key) { Remove(me!); Rebuild(); ShowDetails(g, key); }

        var cover = new GameArt(g, 300, 450, 420);
        var hero = new Panel { VerticalAlignment = VerticalAlignment.Stretch, Opacity = 0.85 };
        var (a, b, _) = GameArt.Colors(g);
        hero.Background = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(1, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
            GradientStops = { new GradientStop(a, 0), new GradientStop(b, 0.7) }
        };
        if (g.HeroImage is { } image) LoadInto(hero, image, 1920);
        var bg = Skin.BgBottom;
        var shade = new Panel
        {
            Background = new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
                GradientStops = { new GradientStop(Color.FromArgb(40, bg.R, bg.G, bg.B), 0), new GradientStop(Color.FromArgb(225, bg.R, bg.G, bg.B), 0.5), new GradientStop(bg, 0.75) }
            }
        };

        var first = Ui.Row(14,
            Ui.Button(Skin, "Spielen", () => { Remove(me!); Launch(g); }, "play", true, group: "overlay"),
            Ui.Button(Skin, g.Favorite ? "Kein Favorit mehr" : "Favorit", () => { Model.ToggleFavorite(g); Reopen("fav"); }, "heart", key: "fav", group: "overlay"),
            Ui.Button(Skin, "Ordner", () => ShowFolders(g, () => Reopen("folder")), "folder", key: "folder", group: "overlay"));
        var second = Ui.Row(14,
            Ui.Button(Skin, "Cover ändern", () => ChangeArt(g, false, () => Reopen("cover")), "image", key: "cover", group: "overlay"),
            Ui.Button(Skin, "Hintergrund ändern", () => ChangeArt(g, true, () => Reopen("hero")), "image", key: "hero", group: "overlay"),
            Ui.Button(Skin, "Musik", () => ChooseMusic(g, () => Reopen("music")), "music", key: "music", group: "overlay"),
            Ui.Button(Skin, "Trigger", () => ChooseTriggers(g, () => Reopen("trigger")), "pad", key: "trigger", group: "overlay"));

        var facts = new WrapPanel { ItemSpacing = 50, LineSpacing = 18 };
        void Fact(string label, string value) => facts.Children.Add(Ui.Column(2, Ui.Text(label, 19, Skin.Muted), Ui.Text(value, 24, Skin.Text, FontWeight.Medium, 620)));
        Fact("Spielzeit", Ui.PlayTime(g.PlaySeconds));
        Fact("Zuletzt gespielt", g.LastPlayed is { } last ? Ui.Ago(last) : "noch nie");
        Fact("Launcher", g.Store);
        var folders = Model.Config.Folders.Where(f => f.Games.Contains(g.Id)).Select(f => f.Name).ToList();
        if (folders.Count > 0) Fact("Ordner", string.Join(", ", folders));
        if (g.Folders.Count > 0) Fact("Installiert in", g.Folders[0]);

        var title = Ui.Text(g.Title, 68, Skin.Text, Skin.TitleWeight, 1300);
        title.TextWrapping = TextWrapping.Wrap;
        title.MaxLines = 2;
        var about = Ui.Text(Model.Info.Get(g)?.Description ?? "", 23, Skin.Text, maxWidth: 1150);
        about.TextWrapping = TextWrapping.Wrap;
        about.LineHeight = 32;
        about.MaxLines = 4;
        about.IsVisible = about.Text!.Length > 0;
        var right = Ui.Column(26, title, about, facts, Ui.Column(14, first, second)).At(HorizontalAlignment.Left, VerticalAlignment.Bottom);
        Grid.SetColumn(right, 1);
        var layout = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 60, Margin = new Thickness(100, 0, 100, 130), VerticalAlignment = VerticalAlignment.Bottom,
            Children = { new Border { Width = 300, Height = 450, CornerRadius = new CornerRadius(Skin.Radius), ClipToBounds = true, Child = cover, VerticalAlignment = VerticalAlignment.Bottom, BoxShadow = BoxShadows.Parse("0 20 60 0 #80000000") }, right }
        };
        var hints = Ui.Row(12, Ui.Glyph(PadAction.Confirm, Glyphs, Skin), Ui.Text("Auswählen", 21, Skin.Text), Ui.Glyph(PadAction.Back, Glyphs, Skin), Ui.Text("Zurück", 21, Skin.Text))
            .At(HorizontalAlignment.Right, VerticalAlignment.Bottom, new Thickness(0, 0, 100, 20));
        me = Push(new Panel { Background = Ui.Brush(bg), Children = { hero, shade, layout, hints } });
        cover.Show(true);
        Music?.Want(g);
        if (focus is not null) Nav.FocusKey(focus);
    }

    private void ChangeArt(Game g, bool hero, Action done)
    {
        void Pick() => PickImage(hero ? "Hintergrund wählen" : "Cover wählen", !hero, file => { Model.SetArt(g, hero, file); done(); });
        if ((hero ? g.CustomHero : g.CustomCover) is null) { Pick(); return; }
        Menu(hero ? "Hintergrund" : "Cover", "", [("Anderes Bild wählen", "image", Pick), ("Original wiederherstellen", null, () => { Model.SetArt(g, hero, null); done(); }), ("Abbrechen", null, () => { })]);
    }

    // ---------- Ordner ----------

    public void ShowFolders(Game g, Action? done = null)
    {
        void Toggle(string name)
        {
            Model.ToggleInFolder(name, g);
            Toast(Model.Folder(name)!.Games.Contains(g.Id) ? $"{g.Title} liegt jetzt in „{name}“" : $"{g.Title} ist nicht mehr in „{name}“");
            if (done is null) Rebuild(); else done();
        }
        var options = Model.Config.Folders.Take(7).Select(f => (f.Name, (string?)(f.Games.Contains(g.Id) ? "check" : "folder"), (Action)(() => Toggle(f.Name)))).ToList();
        options.Add(("Neuer Ordner", "plus", () => ShowKeyboard("Name des Ordners", "", name =>
        {
            if (Model.Folder(name) is { } existing && existing.Games.Contains(g.Id)) Toast($"{g.Title} liegt schon in „{existing.Name}“");
            else Toggle(name);
        })));
        options.Add(("Abbrechen", null, () => { }));
        Menu("In Ordner legen", g.Title, options);
    }

    /// <param name="done">Bekommt den neuen Namen oder null, wenn der Ordner gelöscht wurde.</param>
    public void EditFolder(GameFolder folder, Action<string?> done) => Menu(folder.Name, "", [
        ("Umbenennen", null, () => ShowKeyboard("Name des Ordners", folder.Name, name =>
        {
            if (Model.Folder(name) is { } other && other != folder) { Toast($"Den Ordner „{other.Name}“ gibt es schon"); return; }
            Model.Store.Update(_ => folder.Name = name);
            done(name);
        })),
        ("Ordner löschen", null, () => Ask($"„{folder.Name}“ löschen?", "Die Spiele bleiben installiert und in deiner Bibliothek.",
            ("Löschen", () => { Model.Store.Update(c => c.Folders.Remove(folder)); done(null); }), ("Abbrechen", () => { }))),
        ("Schließen", null, () => { })
    ]);

    // ---------- Bildauswahl ----------

    /// <summary>Bilder aus Bilder, Downloads und Desktop, damit es ohne Maus geht.</summary>
    public async void PickImage(string title, bool portrait, Action<string> done)
    {
        var files = await Task.Run(() => Pictures.Recent(PictureFolders ?? Pictures.DefaultFolders(), 48));
        Overlay? me = null;
        void Choose(string file)
        {
            Remove(me!);
            try { done(file); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Toast("Das Bild ließ sich nicht kopieren: " + e.Message); }
        }
        double w = portrait ? 180 : 288, h = portrait ? 270 : 162;
        var grid = new WrapPanel { ItemSpacing = 12, LineSpacing = 12 };
        foreach (var file in files)
        {
            var picture = new Panel { Background = Ui.Brush(Skin.Muted, 0.15) };
            LoadInto(picture, file, 320);
            var item = new NavItem
            {
                Key = file, Group = "overlay", Width = w, Height = h, BorderThickness = new Thickness(5), CornerRadius = new CornerRadius(12), Confirm = () => Choose(file),
                Child = new Border { CornerRadius = new CornerRadius(8), ClipToBounds = true, Child = picture }
            };
            item.Look = on => item.BorderBrush = on ? Ui.Brush(Skin.Ring) : Brushes.Transparent;
            item.Look(false);
            grid.Children.Add(item);
        }
        var scroll = new ScrollViewer { Content = grid, Height = 580, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden };
        var browse = Option("Andere Datei suchen (Maus nötig)", "folder", async () =>
        {
            if (TopLevel.GetTopLevel(this) is not { } top) return;
            var chosen = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = title, FileTypeFilter = [FilePickerFileTypes.ImageAll] });
            if (chosen.FirstOrDefault()?.TryGetLocalPath() is { } file) Choose(file);
        });
        var text = files.Count == 0 ? "In Bilder, Downloads und auf dem Desktop liegen keine Bilder." : "Neueste Bilder aus Bilder, Downloads und Desktop";
        me = Push(files.Count == 0 ? Card(title, text, 900, browse) : Card(title, text, 1590, scroll, browse));
    }

    /// <summary>Nur für Tests: andere Ordner durchsuchen.</summary>
    internal string[]? PictureFolders { get; set; }

    // ---------- Schnellmenü während des Spiels ----------

    private Overlay QuickMenu(Game g)
    {
        var session = Model.Session;
        var minutes = (int)(DateTime.UtcNow - (session.RunningSince ?? DateTime.UtcNow)).TotalMinutes;
        var status = $"Läuft seit {(minutes < 60 ? $"{minutes} Min." : $"{minutes / 60} Std. {minutes % 60} Min.")}";
        if (Battery?.Invoke() is { } percent) status += $"\nController {percent} %";
        if (Model.Optimizer is { Active: true, Actions.Count: > 0 } o) status += "\n" + string.Join("\n", o.Actions);

        var resume = Option("Zurück zum Spiel", "play", () => { Minimize?.Invoke(); WindowsTools.FocusGame(session.Pids); });
        var friends = Option("Freunde", "friends", ShowFriends);
        var stay = Option("Gameview benutzen", "home", CloseSession);
        var quit = Option("Spiel beenden", "power", () => Ask($"{g.Title} beenden?", "Speichere vorher deinen Spielstand.",
            ("Beenden", () => session.CloseGame(false)), ("Sofort beenden, falls es hängt", () => session.CloseGame(true)), ("Abbrechen", () => { })));
        NavItem Sound(string label, string icon, WindowsTools.Volume key)
        {
            var item = Option(label, icon, () => { if (!Model.Demo) WindowsTools.PressVolume(key); });
            return item;
        }
        NavItem[] volume = [Sound("Leiser", "quieter", WindowsTools.Volume.Down), Sound("Lauter", "volume", WindowsTools.Volume.Up), Sound("Ton aus", "mute", WindowsTools.Volume.Mute)];
        var title = Ui.Text(g.Title, 38, Skin.Text, Skin.TitleWeight, 800);
        var info = Ui.Text(status, 21, Skin.Muted);
        info.TextWrapping = TextWrapping.Wrap;
        var art = new GameArt(g, 150, 150, 300);
        var cover = new Border { Width = 150, Height = 150, CornerRadius = new CornerRadius(Skin.Radius), ClipToBounds = true, Child = art, HorizontalAlignment = HorizontalAlignment.Left };
        var solid = Skin.Light ? Color.Parse("#F7F7F7") : Color.FromRgb(Skin.Panel.R, Skin.Panel.G, Skin.Panel.B);

        Border panel;
        if (Skin.QuickBottom)
        {
            var head = Ui.Column(6, title, info);
            head.VerticalAlignment = VerticalAlignment.Center;
            panel = new Border
            {
                VerticalAlignment = VerticalAlignment.Bottom, Padding = new Thickness(100, 44, 100, 60),
                Child = Ui.Column(34, Ui.Row(34, cover, head), Ui.Row(14, [resume, stay, friends, .. volume, quit]))
            };
        }
        else
        {
            panel = new Border
            {
                HorizontalAlignment = HorizontalAlignment.Left, Width = 560, Padding = new Thickness(46, 60, 46, 46),
                Child = Ui.Column(12, [cover, title, info, new Border { Height = 14 }, resume, stay, friends, .. volume, quit])
            };
        }
        panel.Background = Ui.Brush(solid);
        panel.BoxShadow = BoxShadows.Parse("0 0 80 0 #A0000000");
        var overlay = Push(panel, CloseSession, dim: 0.55);
        art.Show(true);
        return overlay;
    }

    public void OnHome()
    {
        if (SkipBoot() || _intro is not null) return;
        if (Model.Session.Game is not null) ShowSessionIfHidden();
        else if (!HasOverlay) Open(0);
    }

    // ---------- Startanimation ----------

    private Panel? _boot;

    public void PlayBoot()
    {
        if (_boot is not null) return;
        Sound(Sfx.Boot);
        var front = Colors.White;
        // Das Gameview-Zeichen: ein großes Cover, dahinter zwei Karten, die ausfächern
        Border Slab(double w, double h, double opacity) => new()
        {
            Width = w, Height = h, CornerRadius = new CornerRadius(w * 0.16), Background = Ui.Brush(front, opacity), Opacity = 0,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, RenderTransform = Ui.Translate(0),
            Transitions = [Ui.Number(OpacityProperty, 500), Ui.Move(700)]
        };
        Border main = Slab(150, 190, 1), middle = Slab(42, 144, 0.7), last = Slab(30, 104, 0.4);
        main.Child = new Viewbox { Width = 74, Height = 74, Child = new Canvas { Width = 24, Height = 24, Children = { new Avalonia.Controls.Shapes.Path { Data = Geometry.Parse("M7 4 L20 12 L7 20 Z"), Fill = Ui.Brush(Skin.Boot) } } } };
        var ring = new Ellipse
        {
            Width = 420, Height = 420, Stroke = Ui.Brush(front, 0.5), StrokeThickness = 2, Opacity = 0, RenderTransform = Ui.Scale(0.4),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Transitions = [Ui.Number(OpacityProperty, 900), Ui.Move(1300)]
        };
        var name = Ui.Text("Gameview", 52, front, Skin.TitleWeight).At(HorizontalAlignment.Center, VerticalAlignment.Center, new Thickness(0, 360, 0, 0));
        name.Opacity = 0;
        name.Transitions = [Ui.Number(OpacityProperty, 500)];
        var dark = Color.FromRgb((byte)(Skin.Boot.R / 4), (byte)(Skin.Boot.G / 4), (byte)(Skin.Boot.B / 4));
        var boot = _boot = new Panel
        {
            Children = { ring, last, middle, main, name }, Transitions = [Ui.Number(OpacityProperty, 450)],
            Background = new RadialGradientBrush
            {
                RadiusX = new RelativeScalar(0.8, RelativeUnit.Relative), RadiusY = new RelativeScalar(0.9, RelativeUnit.Relative),
                GradientStops = { new GradientStop(Skin.Boot, 0), new GradientStop(dark, 1) }
            }
        };
        _surface.Children.Add(boot);
        void At(int ms, Action action) => DispatcherTimer.RunOnce(() => { if (_boot == boot) action(); }, TimeSpan.FromMilliseconds(ms));
        At(60, () => { main.Opacity = 1; main.RenderTransform = Ui.Translate(-44); ring.Opacity = 1; ring.RenderTransform = Ui.Scale(1.5); });
        At(300, () => { middle.Opacity = 1; middle.RenderTransform = Ui.Translate(66); });
        At(420, () => { last.Opacity = 1; last.RenderTransform = Ui.Translate(114); });
        At(700, () => { name.Opacity = 1; ring.Opacity = 0; });
        At(2000, () => SkipBoot());
    }

    /// <summary>Jede Taste überspringt die Animation.</summary>
    private bool SkipBoot()
    {
        if (_boot is not { } boot) return false;
        _boot = null;
        boot.Opacity = 0;
        boot.IsHitTestVisible = false;
        DispatcherTimer.RunOnce(() => _surface.Children.Remove(boot), TimeSpan.FromMilliseconds(500));
        return true;
    }

    // ---------- Einführung ----------

    private Intro? _intro;
    public Intro? Introduction => _intro;

    /// <param name="clock">Eigene Uhr für Tests.</param>
    /// <param name="start">Nur diesen Teil zeigen, etwa die Skin-Auswahl.</param>
    public void PlayIntro(Func<double>? clock = null, Chapter start = Chapter.Spark)
    {
        if (_intro is not null) return;
        var tab = _tab;
        var intro = _intro = new Intro(this, () => Glyphs, clock, start);
        if (Music is { } music) { music.Muted = true; music.Update(); }
        intro.Score.Silent = !Model.Config.Sound;
        intro.Score.Start();
        intro.Apply += () =>
        {
            Model.Store.Update(c => { c.Skin = intro.Chosen.Id; if (start == Chapter.Spark) c.ProfileName = intro.PlayerName; });
            _tab = 0;
            if (Skin == intro.Chosen) BuildAll(); else SetSkin(intro.Chosen);
            Curtain(false);
        };
        intro.Peek += skin =>
        {
            if (skin is null) { Curtain(true); return; }
            // Im Fenster sollen die eigenen Spiele zu sehen sein, nicht die Einstellungen
            var home = _tab == 0;
            _tab = 0;
            if (Skin == skin && !home) BuildAll(); else SetSkin(skin, false);
            Curtain(false);
            // Die echte Oberfläche verkleinert in das Fenster der Einführung legen
            foreach (var layer in new Control[] { Backdrop, _base })
            {
                layer.RenderTransformOrigin = RelativePoint.Center;
                layer.RenderTransform = new MatrixTransform(Matrix.CreateScale(IntroWorld.PortalScale, IntroWorld.PortalScale) * Matrix.CreateTranslation(0, _surface.Bounds.Height * IntroWorld.PortalShift));
            }
        };
        intro.Cancelled += () =>
        {
            var (moved, before) = (_tab != tab, Skin.Get(Model.Config.Skin));
            _tab = tab;
            if (Skin != before) SetSkin(before, false); else if (moved) BuildAll();
            Backdrop.RenderTransform = _base.RenderTransform = null;
        };
        intro.Closed += () =>
        {
            _intro = null;
            _surface.Children.Remove(intro);
            Model.Store.Update(c => c.Introduced = true);
            if (Music is { } m) { m.Muted = false; m.Update(); }
        };
        intro.PropertyChanged += (_, e) => { if (e.Property == OpacityProperty && intro.Leaving) Curtain(false); };
        _surface.Children.Insert(_surface.Children.IndexOf(_layers), intro);
        Curtain(true);
    }

    /// <summary>Die Oberfläche dahinter nicht mitzeichnen, solange die Einführung alles verdeckt.</summary>
    private void Curtain(bool down) => _base.Opacity = Backdrop.Opacity = down ? 0 : 1;
}
