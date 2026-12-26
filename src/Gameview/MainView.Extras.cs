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

    // ---------- Eigene Bilder ----------

    private void ChangeArt(Game g, bool hero, Action done)
    {
        void Pick() => PickImage(hero ? T("Hintergrund wählen") : T("Cover wählen"), !hero, file => { Model.SetArt(g, hero, file); done(); });
        if ((hero ? g.CustomHero : g.CustomCover) is null) { Pick(); return; }
        Menu(hero ? T("Hintergrund") : T("Cover"), "", [(T("Anderes Bild wählen"), "image", Pick), (T("Original wiederherstellen"), null, () => { Model.SetArt(g, hero, null); done(); }), (T("Abbrechen"), null, () => { })]);
    }

    // ---------- Ordner ----------

    public void ShowFolders(Game g, Action? done = null)
    {
        void Toggle(string name)
        {
            Model.ToggleInFolder(name, g);
            Toast(Model.Folder(name)!.Games.Contains(g.Id) ? T($"{g.Title} liegt jetzt in „{name}“") : T($"{g.Title} ist nicht mehr in „{name}“"));
            if (done is null) Rebuild(); else done();
        }
        var options = Model.Config.Folders.Take(7).Select(f => (f.Name, (string?)(f.Games.Contains(g.Id) ? "check" : "folder"), (Action)(() => Toggle(f.Name)))).ToList();
        options.Add((T("Neuer Ordner"), "plus", () => ShowKeyboard(T("Name des Ordners"), "", name =>
        {
            if (Model.Folder(name) is { } existing && existing.Games.Contains(g.Id)) Toast(T($"{g.Title} liegt schon in „{existing.Name}“"));
            else Toggle(name);
        })));
        options.Add((T("Abbrechen"), null, () => { }));
        Menu(T("In Ordner legen"), g.Title, options, about: g);
    }

    /// <param name="done">Bekommt den neuen Namen oder null, wenn der Ordner gelöscht wurde.</param>
    public void EditFolder(GameFolder folder, Action<string?> done) => Menu(folder.Name, "", [
        (T("Umbenennen"), null, () => ShowKeyboard(T("Name des Ordners"), folder.Name, name =>
        {
            if (Model.Folder(name) is { } other && other != folder) { Toast(T($"Den Ordner „{other.Name}“ gibt es schon")); return; }
            Model.Store.Update(_ => folder.Name = name);
            done(name);
        })),
        (T("Ordner löschen"), null, () => Ask(T($"„{folder.Name}“ löschen?"), T("Die Spiele bleiben installiert und in deiner Bibliothek."),
            (T("Löschen"), () => { Model.Store.Update(c => c.Folders.Remove(folder)); done(null); }), (T("Abbrechen"), () => { }))),
        (T("Schließen"), null, () => { })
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
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Toast(T("Das Bild ließ sich nicht kopieren: ") + e.Message); }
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
        var browse = Option(T("Andere Datei suchen (Maus nötig)"), "folder", async () =>
        {
            if (TopLevel.GetTopLevel(this) is not { } top) return;
            var chosen = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = title, FileTypeFilter = [FilePickerFileTypes.ImageAll] });
            if (chosen.FirstOrDefault()?.TryGetLocalPath() is { } file) Choose(file);
        });
        var text = files.Count == 0 ? T("In Bilder, Downloads und auf dem Desktop liegen keine Bilder.") : T("Neueste Bilder aus Bilder, Downloads und Desktop");
        me = Push(files.Count == 0 ? Card(title, text, 900, browse) : Card(title, text, 1590, scroll, browse));
    }

    /// <summary>Nur für Tests: andere Ordner durchsuchen.</summary>
    internal string[]? PictureFolders { get; set; }

    public void OnHome()
    {
        Touched();
        if (SkipBoot() || _intro is not null) return;
        if (_show is { Leaving: false } show) { show.Close(); if (Model.Session.Game is null) return; }
        if (Model.Session.Game is not null) ShowSessionIfHidden();
        else if (!HasOverlay) Open(0);
    }

    // ---------- Startanimation ----------

    private Panel? _boot;

    public void PlayBoot()
    {
        if (_boot is not null || Ui.Calm) return;
        Sound(Sfx.Boot);
        var funke = new FunkeSprite(BootFx.Flight, BootFx.Coat(Skin)) { Steady = true };
        var logo = new BootFx(Skin) { Steady = true };
        var boot = _boot = new Panel { Children = { logo }, Transitions = [Ui.Number(OpacityProperty, 450)] };
        if (Skin.Id != "gameview") boot.Children.Add(funke);
        _surface.Children.Add(boot);
        void End() { if (_boot == boot) SkipBoot(); }
        logo.Done += End;
        DispatcherTimer.RunOnce(End, TimeSpan.FromSeconds(3 * BootFx.Length)); // falls gar keine Bilder kommen, etwa im Hintergrund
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
    private FunkeArrival? _arrival;
    internal FunkeArrival? Arrival => _arrival;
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
            if (start != Chapter.Spark) return;
            // Funke kommt mit und wird zum Licht der Auswahl
            var funke = new FunkeArrival(() => Nav.Current is { } item && item.TranslatePoint(default, _surface) is { } at ? new Rect(at, item.Bounds.Size) : null, intro.World.Funke.Coat, intro.World.Funke.StarColors, clock);
            _arrival = funke;
            funke.Landed += () => { Glow.Press(); Sound(Sfx.Open); };
            funke.Lit += i => { Sound(Sfx.Move); if (i % 2 == 0) Vibrate(0.18, 40); };
            funke.Gone += () => { _surface.Children.Remove(funke); if (_arrival == funke) _arrival = null; };
            _surface.Children.Add(funke);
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
