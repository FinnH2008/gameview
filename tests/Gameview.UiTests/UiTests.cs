using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Gameview.Core;
using Gameview.Core.Host;
using Gameview.Core.Online;

namespace Gameview.UiTests;

public static class TestApp
{
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>().UseSkia().UseHarfBuzz()
        .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false }).WithInterFont();
}

/// <summary>Bedient die Oberfläche wie mit einem Controller. Mit GAMEVIEW_SHOTS=ordner werden Bilder abgelegt.</summary>
public sealed partial class UiTests
{
    private static readonly HeadlessUnitTestSession Session = HeadlessUnitTestSession.StartNew(typeof(TestApp));
    private static readonly string? Shots = Environment.GetEnvironmentVariable("GAMEVIEW_SHOTS");

    private static Task Run(Func<MainView, Window, Task> test, string skin = "xbox", int w = 1920, int h = 1080) => Session.Dispatch(async () =>
    {
        Core.Lang.Use("de"); // die Texte hier sind deutsch, egal wie der Rechner eingestellt ist
        var model = new AppModel(true);
        model.Store.Update(c => (c.Skin, c.LessMotion) = (skin, false)); // nicht von den Einstellungen des Rechners abhängig
        var view = new MainView(model);
        var window = new Window { Width = w, Height = h, Content = view };
        window.Show();
        await Settle();
        try { await test(view, window); }
        finally { window.Close(); }
        return true;
    }, CancellationToken.None);

    internal static Task OnStage(Func<Task> test) => Session.Dispatch(async () => { Core.Lang.Use("de"); await test(); return true; }, CancellationToken.None);

    private static async Task Settle(int ms = 60)
    {
        await Task.Delay(ms);
        Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
    }

    private static async Task Shot(Window w, string name)
    {
        if (Shots is null) return;
        for (var i = 0; i < 12; i++) await Settle(50);
        Directory.CreateDirectory(Shots);
        w.CaptureRenderedFrame()!.Save(Path.Combine(Shots, name + ".png"), new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
    }

    private static void Press(MainView v, params PadAction[] actions)
    {
        foreach (var a in actions) { v.Handle(a); Dispatcher.UIThread.RunJobs(); }
    }

    /// <summary>Einträge in Menüs der Reihe nach auswählen.</summary>
    private static void Choose(MainView v, params string[] keys)
    {
        foreach (var key in keys)
        {
            Assert.Contains(v.Nav.Items(), i => i.Key == key);
            v.Nav.FocusKey(key);
            Press(v, PadAction.Confirm);
        }
    }

    public static TheoryData<string> Skins => new(Skin.All.Select(s => s.Id));

    [Theory, MemberData(nameof(Skins))]
    public Task Jeder_Skin_ist_vollstaendig_bedienbar(string skin) => Run(async (v, w) =>
    {
        string? Chosen() => (v.Nav.Current as GameTile)?.Game?.Id ?? (v.Nav.Current?.Tag as Game)?.Id;
        Assert.Equal("demo:0", Chosen());
        await Shot(w, skin + "-1-start");
        Press(v, PadAction.Right, PadAction.Right);
        Assert.Equal("demo:2", Chosen());
        await Shot(w, skin + "-2-rechts");
        for (var i = 0; i < 40; i++) await Settle(15); // Animation abwarten
        var tiles = v.GetVisualDescendants().OfType<GameTile>().ToList();
        var size = v.Nav.Current!.Bounds.Size;
        if (skin == "gameview")
        {
            // Das gewählte Spiel steht weit offen, alle anderen sind schmale Spalten
            var slits = v.Nav.Items().Where(i => i.Group == "page" && i.Tag is Game && i != v.Nav.Current).ToList();
            Assert.NotEmpty(slits);
            Assert.All(slits, s => Assert.True(s.Bounds.Width * 4 < size.Width, $"{s.Key}: {s.Bounds.Width}"));
        }
        else
        {
            Assert.Equal(v.Skin.PortraitTiles ? 1.5 : 1, size.Height / size.Width, 2);
            Assert.True(size.Height >= tiles.Max(t => t.Bounds.Height) - 0.5);
        }

        // Von überall kommt man zur Navigation und zurück zur selben Kachel
        for (var i = 0; i < 4 && v.Nav.Current!.Group != "nav"; i++) Press(v, v.Skin.BottomNav ? PadAction.Down : PadAction.Up);
        Assert.Equal("nav:0", v.Nav.Current!.Key);
        Press(v, v.Skin.BottomNav ? PadAction.Up : PadAction.Down);
        Assert.Equal("demo:2", Chosen());

        foreach (var (tab, name) in new[] { "bibliothek", "leistung", "einstellungen" }.Index())
        {
            Press(v, PadAction.NextTab);
            Assert.Equal("page", v.Nav.Current!.Group);
            await Shot(w, $"{skin}-{tab + 3}-{name}");
        }
        Press(v, PadAction.NextTab);
        Assert.IsType<HomePage>(v.Page);
    }, skin);

    [Fact]
    public Task Weggescrolltes_faengt_den_Fokus_nicht_ab() => Run(async (v, w) =>
    {
        var checkedPages = 0;
        foreach (var tab in new[] { 1, 2, 3 })
        {
            v.Open(tab);
            await Settle();
            foreach (var scroll in v.GetVisualDescendants().OfType<ScrollViewer>().Where(s => s.Extent.Height > s.Viewport.Height + 50).ToList())
            {
                checkedPages++;
                scroll.Transitions = null; // sonst ist die Seite beim Prüfen noch unterwegs
                for (var y = 0; y < scroll.Extent.Height - scroll.Viewport.Height; y += 20)
                {
                    v.Nav.FocusKey("nav:0");
                    scroll.Offset = new Vector(0, y);
                    v.UpdateLayout();
                    v.Nav.Move(PadAction.Left);
                    Assert.True(v.Nav.Current!.Key == "nav:profile", $"Seite {tab} bei {y}: {v.Nav.Current.Key}");
                }
            }
        }
        Assert.True(checkedPages > 0);
    });

    [Theory, InlineData(1920), InlineData(1280), InlineData(3840)]
    public Task Kein_Element_ist_unerreichbar(int width) => Run(async (v, w) =>
    {
        // In den Einstellungen zählt jede Kategorie für sich
        foreach (var (tab, category) in Enumerable.Range(0, 3).Select(t => (t, -1)).Concat(SettingsPage.Categories.Select((_, i) => (3, i))))
        {
            v.SettingsCategory = Math.Max(0, category);
            if (category > 0) v.Rebuild("cat:" + category); else v.Open(tab);
            await Settle();
            bool Foreign(NavItem i) => i.Key.StartsWith("cat:") && i.Key != "cat:" + category;
            var seen = new HashSet<NavItem>();
            var open = new Queue<NavItem>([v.Nav.Current!]);
            while (open.TryDequeue(out var item))
            {
                if (!seen.Add(item)) continue;
                foreach (var dir in new[] { PadAction.Up, PadAction.Down, PadAction.Left, PadAction.Right })
                {
                    v.Nav.Focus(item);
                    v.UpdateLayout();
                    v.Nav.Move(dir);
                    v.UpdateLayout();
                    if (!seen.Contains(v.Nav.Current!) && !Foreign(v.Nav.Current!)) open.Enqueue(v.Nav.Current!);
                }
            }
            var missed = v.Nav.Items().Except(seen).Where(i => !Foreign(i)).Select(i => i.Key).ToList();
            Assert.True(missed.Count == 0, $"Seite {tab}/{category}: {string.Join(", ", missed)}");
        }
    }, w: width, h: width * 9 / 16);

    [Fact]
    public Task Spielmenue_Favorit_und_Ausblenden() => Run(async (v, w) =>
    {
        var g = v.Model.Games[1];
        Press(v, PadAction.Right, PadAction.Favorite);
        Assert.True(g.Favorite);
        Assert.Equal(g, (v.Nav.Current as GameTile)?.Game);
        Press(v, PadAction.Menu);
        await Shot(w, "dialog-spielmenue");
        Choose(v, "Ausblenden");
        Assert.True(g.Hidden);
        Assert.False(v.HasOverlay);
        Assert.NotNull(v.Nav.Current);
        Press(v, PadAction.System);
        await Shot(w, "dialog-ausschalten");
        Press(v, PadAction.Back);
        Assert.False(v.HasOverlay);
    });

    [Fact]
    public Task Suche_mit_Bildschirmtastatur_und_echter_Tastatur() => Run(async (v, w) =>
    {
        Press(v, PadAction.Search);
        Press(v, PadAction.Down, PadAction.Confirm); // Q
        Assert.True(v.TypeText("u"));
        await Shot(w, "dialog-suche");
        Assert.Contains(v.Nav.Items(), i => i.Key == "Quellcode");
        Press(v, PadAction.Confirm); // Enter nach echtem Tippen springt zum ersten Treffer
        Assert.Equal("Quellcode", v.Nav.Current!.Key);
        Press(v, PadAction.Favorite, PadAction.Back);
        Assert.False(v.HasOverlay);
        Assert.False(v.Typing);
    }, "ps5");

    [Fact]
    public Task Skinwechsel_behaelt_den_Fokus() => Run(async (v, w) =>
    {
        v.Open(3);
        await Settle();
        v.Nav.FocusKey("skin:xbox");
        Press(v, PadAction.Right, PadAction.Confirm);
        Assert.Equal("ps5", v.Model.Config.Skin);
        Assert.Equal("skin:ps5", v.Nav.Current!.Key);
    });

    [Fact]
    public Task Bibliothek_filtert() => Run(async (v, w) =>
    {
        v.Open(1);
        await Settle();
        int Tiles() => v.GetVisualDescendants().OfType<GameTile>().Count();
        Assert.Equal(16, Tiles());
        Press(v, PadAction.NextFilter);
        await Settle();
        Assert.Equal(4, Tiles());
        Press(v, PadAction.PrevFilter);
        await Settle();
        Assert.Equal(16, Tiles());
    });

    [Fact]
    public Task Spiel_starten_minimiert_und_kommt_zurueck() => Run(async (v, w) =>
    {
        int minimized = 0, restored = 0;
        v.Minimize += () => minimized++;
        v.Restore += () => restored++;
        DemoSystem.Delay = 1e9;
        try
        {
            Press(v, PadAction.Confirm);
            await Settle();
            Assert.Equal(SessionPhase.Starting, v.Model.Session.Phase);
            await Shot(w, "sitzung-start");
        }
        finally { DemoSystem.Delay = 2; }
        async Task Until(Func<bool> ok) { for (var i = 0; i < 200 && !ok(); i++) await Settle(50); Assert.True(ok()); }
        await Until(() => minimized == 1);
        Assert.True(v.Model.Optimizer.Active);
        await Shot(w, "sitzung-laeuft");
        Choose(v, "Spiel beenden", "Beenden");
        await Until(() => restored == 1);
        Assert.False(v.HasOverlay);
        Assert.False(v.Model.Optimizer.Active);
    });

    [Theory]
    [InlineData(1280, 720), InlineData(1280, 800), InlineData(1024, 768), InlineData(3440, 1440)]
    public Task Andere_Bildschirmformate(int width, int height) => Run(async (v, w) =>
    {
        await Shot(w, $"format-{width}x{height}");
        Assert.All(v.GetVisualDescendants().OfType<NavItem>().Where(i => i.Group == "nav"), i =>
        {
            var p = i.TranslatePoint(default, w)!.Value;
            Assert.InRange(p.X, 0, width);
            Assert.InRange(p.Y, 0, height);
        });
    }, "ps5", width, height);

    [Theory, MemberData(nameof(Skins))]
    public Task Spielseite_und_Schnellmenue(string skin) => Run(async (v, w) =>
    {
        Press(v, PadAction.Menu);
        Choose(v, "Spielseite öffnen");
        await Shot(w, skin + "-6-spielseite");
        var g = v.Model.Games[0];
        Assert.True(g.Favorite);
        Choose(v, "fav");
        Assert.False(g.Favorite);
        Assert.Equal("fav", v.Nav.Current!.Key); // Seite bleibt offen
        Choose(v, "Spielen");
        for (var i = 0; i < 100 && v.Model.Session.Phase != SessionPhase.Running; i++) await Settle(50);
        await Settle();
        Assert.Equal("Zurück zum Spiel", v.Nav.Current!.Key);
        await Shot(w, skin + "-7-schnellmenue");
        Choose(v, "Gameview benutzen");
        Assert.False(v.HasOverlay);
        v.OnHome();
        Assert.Equal("Zurück zum Spiel", v.Nav.Current!.Key);
        v.Model.Session.StopWatching();
        await Settle(200);
    }, skin);

    [Fact]
    public Task Ordner_anlegen_filtern_umbenennen_loeschen() => Run(async (v, w) =>
    {
        Press(v, PadAction.Menu);
        Choose(v, "In Ordner legen", "Neuer Ordner");
        foreach (var c in "Steam") v.TypeText(c.ToString()); // heißt absichtlich wie ein Launcher
        Press(v, PadAction.Confirm);
        Assert.False(v.HasOverlay);
        Assert.Contains("demo:0", v.Model.Folder("steam")!.Games);

        v.Open(1);
        await Settle();
        Choose(v, "f:Ordner: Steam");
        await Settle();
        Assert.Single(v.GetVisualDescendants().OfType<GameTile>());
        await Shot(w, "ordner");
        Choose(v, "f:folder-edit", "Umbenennen");
        v.TypeText("2");
        Press(v, PadAction.Confirm);
        await Settle();
        Assert.NotNull(v.Model.Folder("Steam2"));
        Assert.Single(v.GetVisualDescendants().OfType<GameTile>());
        Choose(v, "f:folder-edit", "Ordner löschen", "Löschen");
        await Settle();
        Assert.Null(v.Model.Folder("Steam2"));
        Assert.Equal(16, v.GetVisualDescendants().OfType<GameTile>().Count());
    });

    [Fact]
    public Task Profil_und_eigene_Bilder() => Run(async (v, w) =>
    {
        var dir = Directory.CreateTempSubdirectory("gvbild").FullName;
        try
        {
            var file = Path.Combine(dir, "bild.png");
            var plain = new Window { Width = 160, Height = 90, Background = Avalonia.Media.Brushes.OrangeRed };
            plain.Show();
            await Settle();
            plain.CaptureRenderedFrame()!.Save(file, new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
            plain.Close();
            v.PictureFolders = [dir];
            async Task Pick() { for (var i = 0; i < 40 && v.Nav.Items().All(x => x.Key != file); i++) await Settle(50); Choose(v, file); await Settle(200); }

            v.ShowProfile();
            Choose(v, "Name ändern");
            for (var i = 0; i < 12; i++) v.TypeText("\b");
            v.TypeText("Alex");
            Press(v, PadAction.Confirm);
            Assert.Equal("Alex", v.Model.Config.ProfileName);
            v.ShowProfile();
            Choose(v, "Bild auswählen");
            await Pick();
            Assert.Equal(file, v.Model.Config.ProfilePicture);

            var g = v.Model.Games[0];
            v.ShowDetails(g);
            Choose(v, "cover");
            await Pick();
            Assert.Equal(file, g.CoverImage);
            Choose(v, "hero");
            await Pick();
            await Shot(w, "eigene-bilder");
            Assert.Equal(file, g.HeroImage);
            Choose(v, "cover", "Original wiederherstellen");
            Assert.Null(g.CoverImage);
            Assert.True(File.Exists(file)); // Original des Nutzers bleibt
        }
        finally { Directory.Delete(dir, true); }
    });

    [Theory, MemberData(nameof(Skins))]
    public Task Startanimation_laesst_sich_ueberspringen(string skin) => Run(async (v, w) =>
    {
        v.PlayBoot();
        var before = v.Nav.Current;
        await Shot(w, skin + "-0-boot");
        v.PlayBoot(); // falls sie während der Aufnahme schon zu Ende war
        Press(v, PadAction.Right);
        Assert.Equal(before, v.Nav.Current); // die erste Taste beendet nur die Animation
        Press(v, PadAction.Right);
        Assert.NotEqual(before, v.Nav.Current);
    }, skin);

    [Fact]
    public void Jeder_Skin_klingt_anders()
    {
        var all = Skin.All.Select(s => Convert.ToBase64String(Sounds.Get(s.Id, Sfx.Confirm))).ToList();
        Assert.Equal(all.Count, all.Distinct().Count());
        foreach (var sfx in Enum.GetValues<Sfx>()) Assert.True(Sounds.Get("ps5", sfx).Length > 1000);
    }

    private sealed class FakePlayer : IMusicPlayer
    {
        public string? Now;
        public void Play(string source, float volume) => Now = source;
        public void Stop() => Now = null;
    }

    [Fact]
    public Task Titelmusik_folgt_der_Auswahl_und_schweigt_im_Spiel() => Run(async (v, w) =>
    {
        var file = Path.GetTempFileName();
        try
        {
            var player = new FakePlayer();
            v.Music = new ThemeMusic(v.Model, player);
            async Task Until(Func<bool> ok) { for (var i = 0; i < 120 && !ok(); i++) await Settle(50); Assert.True(ok()); }
            ThemeMusic.Choose(v.Model, v.Model.Games[1], file);
            Press(v, PadAction.Right);
            await Until(() => player.Now == file);
            v.Music.WindowActive = false; v.Music.Update();
            Assert.Null(player.Now); // sofort still
            v.Music.WindowActive = true; v.Music.Update();
            await Until(() => player.Now == file);
            Press(v, PadAction.Confirm);
            await Until(() => player.Now is null);
            v.Model.Session.StopWatching();
            await Until(() => player.Now == file);

            v.ShowDetails(v.Model.Games[1]);
            Choose(v, "music");
            await Shot(w, "dialog-musik");
            Choose(v, "Keine Musik für dieses Spiel");
            await Until(() => player.Now is null);
            Choose(v, "music", "Automatisch suchen");
            Assert.Empty(v.Model.Config.GameMusic);
            Press(v, PadAction.Back);
            ThemeMusic.Choose(v.Model, v.Model.Games[1], file);
            v.Music.Refresh();
            await Until(() => player.Now == file);
            v.Open(3);
            await Until(() => player.Now is null);
        }
        finally { File.Delete(file); }
    });

    [Theory, MemberData(nameof(Skins))]
    public Task Freunde(string skin) => Run(async (v, w) =>
    {
        Assert.Contains(v.Nav.Items(), i => i.Key == "nav:friends");
        v.ShowFriends();
        await Settle();
        Assert.Equal("friend:2", v.Nav.Current!.Key); // Jonas spielt, alphabetisch vorne
        await Shot(w, skin + "-8-freunde");
        // Je nach Skin liegt der nächste Freund darunter oder daneben
        Press(v, skin is "xbox" or "ps4" or "gameview" ? PadAction.Down : PadAction.Right);
        Assert.Equal("friend:1", v.Nav.Current!.Key);
        Press(v, PadAction.Confirm);
        await Shot(w, skin + "-9-freund");
        Choose(v, "Sternenfracht auch spielen");
        Assert.Equal("Sternenfracht", v.Model.Session.Game?.Title);
        v.Model.Session.StopWatching();
        for (var i = 0; i < 40 && v.HasOverlay; i++) await Settle(50);
        Assert.False(v.HasOverlay);
        v.ShowFriends();
        Press(v, PadAction.Back);
        Assert.False(v.HasOverlay);
        Assert.NotNull(v.Nav.Current);
    }, skin);

    [Fact]
    public void Meldung_nur_bei_neu_gestarteten_Spielen()
    {
        Friend F(ulong id, FriendState s, string? game = null) => new(id, "F" + id) { State = s, Game = game };
        Assert.Equal("", MainView.Started([], [F(1, FriendState.InGame, "A")]));
        Assert.Equal("", MainView.Started([F(1, FriendState.InGame, "A")], [F(1, FriendState.InGame, "A")]));
        Assert.Equal("F1 spielt jetzt A", MainView.Started([F(1, FriendState.Online)], [F(1, FriendState.InGame, "A")]));
        Assert.Equal("F1 und 1 weitere spielen jetzt", MainView.Started([F(1, FriendState.Online), F(2, FriendState.Offline)], [F(1, FriendState.InGame, "A"), F(2, FriendState.InGame, "B")]));
    }

    [Fact]
    public Task Gefundene_Bilder_erscheinen_ohne_Neuaufbau() => Run(async (v, w) =>
    {
        var file = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".png");
        try
        {
            w.CaptureRenderedFrame()!.Save(file, new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
            var tile = (GameTile)v.Nav.Current!;
            object? Picture() => tile.GetVisualDescendants().OfType<Image>().Select(i => i.Source).FirstOrDefault(s => s is not null);
            for (var i = 0; i < 60 && Picture() is null; i++) await Settle(50);
            var before = Picture(); // das Gemälde der Demo
            v.Model.Games[0].FoundCover = v.Model.Games[0].FoundHero = file;
            v.Model.Games[0].NotifyArt();
            for (var i = 0; i < 60 && (Picture() is null || Picture() == before); i++) await Settle(50);
            Assert.NotNull(Picture());
            Assert.NotSame(before, Picture());
            Assert.Same(tile, v.Nav.Current);
        }
        finally { File.Delete(file); }
    });

    [Fact]
    public Task Nicht_installierte_Spiele_nur_in_eigenem_Filter() => Run(async (v, w) =>
    {
        Assert.DoesNotContain(v.GetVisualDescendants().OfType<GameTile>(), t => t.Game is { Installed: false });
        v.Open(1);
        await Settle();
        var filter = v.Nav.Items().Single(i => i.Key?.Contains("Nicht installiert") == true);
        v.Nav.Focus(filter);
        Press(v, PadAction.Confirm);
        await Settle();
        var tiles = v.GetVisualDescendants().OfType<GameTile>().Where(t => t.Game is not null).ToList();
        Assert.Equal(5, tiles.Count);
        Assert.All(tiles, t => Assert.False(t.Game!.Installed));
        v.Nav.Focus(tiles[0]);
        await Shot(w, "nicht-installiert");
        Press(v, PadAction.Confirm); // fragt nach, statt zu starten
        Assert.True(v.HasOverlay);
        Assert.Equal(SessionPhase.Idle, v.Model.Session.Phase);
        await Shot(w, "dialog-installieren");
        Press(v, PadAction.Back);
        Press(v, PadAction.Menu);
        Assert.True(v.HasOverlay);
    });

    [Fact]
    public Task Leistung_links_fuehrt_aus_jeder_Zeile_zur_Karte() => Run(async (v, w) =>
    {
        v.Open(2);
        await Settle();
        var rows = v.Nav.Items().Where(i => i.LeftKey is not null).ToList();
        Assert.True(rows.Count >= 7);
        foreach (var row in rows)
        {
            v.Nav.Focus(row);
            await Settle(30);
            Press(v, PadAction.Left);
            Assert.Equal(PerformancePage.TempKey, v.Nav.Current!.Key);
            Press(v, PadAction.Right);
            Assert.NotEqual(PerformancePage.TempKey, v.Nav.Current!.Key);
        }
    }, "ps5");

    [Fact]
    public Task Update_fragt_erst_und_startet_nur_auf_Wunsch() => Run(async (v, w) =>
    {
        var installed = 0;
        v.OfferUpdate(new Update(new Version(0, 3, 0), "", "", ""), () => installed++);
        await Shot(w, "dialog-update");
        Press(v, PadAction.Back);
        Assert.Equal(0, installed);
        v.OfferUpdate(new Update(new Version(0, 3, 0), "", "", ""), () => installed++);
        Press(v, PadAction.Confirm);
        Assert.Equal(1, installed);
        Assert.False(v.HasOverlay);
    });

    [Fact]
    public Task Trigger_je_Spiel_mit_Vorschau() => Run(async (v, w) =>
    {
        var game = v.Model.Games[0];
        v.ShowDetails(game);
        Choose(v, "trigger");
        await Shot(w, "dialog-trigger");
        Press(v, PadAction.Down, PadAction.Down, PadAction.Confirm);
        Assert.Equal(TriggerMode.Pistol, v.Model.Config.GameTriggers[game.Id]);
        Assert.Equal((TriggerMode.Pistol, false), v.WantedTriggers); // gleich ausprobieren
        Press(v, PadAction.Back);
        Assert.False(v.HasOverlay);
        Assert.NotEqual(TriggerMode.Pistol, v.WantedTriggers.Mode);
    });

    [Fact]
    public Task Zeichen_folgen_dem_Geraet() => Run(async (v, w) =>
    {
        Assert.Equal("SHARE", Ui.GlyphText(PadAction.Search, GlyphSet.Ps4));
        Assert.Equal("BACK", Ui.GlyphText(PadAction.Search, GlyphSet.Xbox360));
        Assert.Equal("ZL", Ui.GlyphText(PadAction.PrevFilter, GlyphSet.Switch));
        v.Open(1);
        foreach (var set in Enum.GetValues<GlyphSet>())
        {
            v.SetController(set);
            await Shot(w, "zeichen-" + set);
        }
        v.SetController(null);
        Assert.Contains(v.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "Enter");
    });

    // Die Einführung läuft in den Tests nach dieser Uhr, damit sie auf langsamen Rechnern gleich abläuft
    private static double _time;

    private static async Task Step() { _time += 0.1; await Settle(1); }
    private static async Task Until(Func<bool> done, int ms = 9000)
    {
        for (var i = 0; i < ms / 100 && !done(); i++) await Step();
        Assert.True(done());
    }

    private static async Task Wait(int ms) { for (var i = 0; i < ms / 100; i++) await Step(); }

    /// <summary>Das Ausblenden am Ende ist eine normale Animation in echter Zeit.</summary>
    private static async Task Gone(MainView v)
    {
        for (var i = 0; i < 300 && v.Introduction is not null; i++) { _time += 0.02; await Settle(20); }
        Assert.Null(v.Introduction);
    }

    private static async Task Snap(Window w, string name)
    {
        if (Shots is null) return;
        for (var i = 0; i < 4; i++) await Settle(350); // Schrift zu Ende einblenden, die Welt steht solange
        Directory.CreateDirectory(Shots);
        w.CaptureRenderedFrame()!.Save(Path.Combine(Shots, name + ".png"), new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
    }

    [Theory, InlineData(GlyphSet.PlayStation, 1), InlineData(GlyphSet.Xbox, 4)]
    public Task Einfuehrung_vom_Funken_bis_zur_Startseite(GlyphSet pad, int moves) => Run(async (v, w) =>
    {
        double strongest = 0;
        v.Rumble += (s, _) => strongest = Math.Max(strongest, s);
        v.SetController(pad);
        v.PlayIntro(() => _time);
        var intro = v.Introduction!;
        await Wait(1000);
        await Snap(w, $"intro-{pad}-1-funke");
        intro.Hold(true);
        await Wait(500);
        intro.Hold(false);
        await Wait(600);
        Assert.Equal(Chapter.Spark, intro.Chapter); // losgelassen: nichts passiert
        intro.Hold(true);
        await Wait(2100);
        await Snap(w, $"intro-{pad}-2-laden");
        await Until(() => intro.Chapter == Chapter.Bang);
        Assert.Equal(1, strongest);
        intro.Hold(false);
        await Wait(300);
        await Snap(w, $"intro-{pad}-3-knall");
        await Wait(1300);
        await Snap(w, $"intro-{pad}-4-galaxie");
        Press(v, PadAction.Confirm);
        Assert.Equal(Chapter.Bang, intro.Chapter); // zu früh
        await Wait(2700);
        await Snap(w, $"intro-{pad}-5-name");
        Press(v, PadAction.Confirm);
        Assert.Equal(Chapter.Device, intro.Chapter);
        intro.Feel(new PadFeel { LeftX = 0.8, LeftY = 0.3 });
        await Wait(2600);
        Press(v, PadAction.Menu);
        await Wait(250);
        await Snap(w, $"intro-{pad}-6-controller");
        Assert.Equal(Chapter.Device, intro.Chapter);
        intro.Feel(null); // ohne Fühler gibt es keine Proben
        Press(v, PadAction.Confirm);
        await Until(() => intro.Chapter == Chapter.Games);
        await Wait(4200);
        Assert.Contains("Spiele", intro.TitleText);
        await Snap(w, $"intro-{pad}-7-spiele");
        Press(v, PadAction.Confirm);
        Assert.Equal(Chapter.Skins, intro.Chapter);
        for (var i = 0; i < moves; i++)
        {
            await Wait(2300);
            await Snap(w, $"intro-{pad}-8-{intro.Chosen.Id}");
            Press(v, PadAction.Right);
        }
        await Wait(2300);
        await Snap(w, $"intro-{pad}-8-{intro.Chosen.Id}");
        Press(v, PadAction.Confirm);
        Assert.Equal(Chapter.Name, intro.Chapter);
        await Wait(600);
        Press(v, PadAction.Menu);
        Assert.True(v.HasOverlay);
        foreach (var c in "Mia") v.TypeText(c.ToString());
        Press(v, PadAction.Confirm);
        Assert.False(v.HasOverlay);
        Assert.Equal("Mia", intro.PlayerName);
        await Wait(2600);
        await Snap(w, $"intro-{pad}-9-du");
        Press(v, PadAction.Confirm);
        await Wait(1500);
        await Snap(w, $"intro-{pad}-10-sprung");
        await Gone(v);
        Assert.Equal(Skin.All[moves], v.Skin);
        Assert.Equal("Mia", v.Model.Config.ProfileName);
        Assert.True(v.Model.Config.Introduced);
        Assert.IsType<HomePage>(v.Page);
        Assert.NotNull(v.Nav.Current);
        Assert.Equal(1, v.Backdrop.Opacity);
        await Snap(w, $"intro-{pad}-11-start");
        // Funke macht das Licht an, hält aber niemanden auf
        Assert.NotNull(v.Arrival);
        var first = v.Nav.Current;
        Press(v, PadAction.Right);
        Assert.NotSame(first, v.Nav.Current);
        await Until(() => v.Arrival is null);
    }, w: Shots is null ? 640 : 1280, h: Shots is null ? 360 : 720);

    [Fact]
    public Task Einfuehrung_ueberspringen_aendert_nichts() => Run(async (v, w) =>
    {
        v.PlayIntro(() => _time);
        await Settle();
        // Ohne Zeichnen dazwischen, sonst ist auf langsamen Rechnern schon alles ausgeblendet
        v.Handle(PadAction.System);
        v.Handle(PadAction.Confirm);
        await Gone(v);
        Assert.True(v.Model.Config.Introduced);
        Assert.Equal("ps4", v.Skin.Id);
        Assert.Equal(new Config().ProfileName, v.Model.Config.ProfileName);
        Assert.False(v.HasOverlay); // der zweite Druck hat kein Spiel gestartet
        Press(v, PadAction.NextTab);
        Assert.IsType<LibraryPage>(v.Page);
    }, "ps4");

    [Fact]
    public Task Einfuehrung_wechselt_die_Figur_mit_dem_Geraet() => Run(async (v, w) =>
    {
        v.PlayIntro(() => _time);
        for (var i = 0; i < 12; i++) Press(v, PadAction.Confirm); // antippen statt halten
        await Until(() => v.Introduction!.Chapter == Chapter.Bang);
        await Wait(3700);
        Press(v, PadAction.Confirm);
        Assert.Contains("Tastatur", v.Introduction!.TitleText);
        await Wait(2200);
        await Snap(w, "intro-tastatur");
        v.SetController(GlyphSet.Switch);
        Assert.Contains("Switch", v.Introduction!.TitleText);
        await Wait(2200);
        await Snap(w, "intro-switch");
    }, w: Shots is null ? 640 : 1280, h: Shots is null ? 360 : 720);

    [Theory, InlineData(true), InlineData(false)]
    public Task Controller_Demo_mit_Bewegung_und_Triggern(bool dualSense) => Run(async (v, w) =>
    {
        v.SetController(dualSense ? GlyphSet.PlayStation : GlyphSet.Xbox);
        v.PlayIntro(() => _time, Chapter.Device);
        var intro = v.Introduction!;
        // Hält den Controller schräg, bis der Zeiger an der gewünschten Stelle steht
        double x = 0, y = 0;
        void Feel(double l = 0, double r = 0) => intro.Feel(dualSense
            ? new PadFeel { L = l, R = r, Adaptive = true, Touchpad = true, Pose = System.Numerics.Quaternion.CreateFromAxisAngle(System.Numerics.Vector3.Normalize(new((float)y + 1e-4f, 0, -(float)x)), (float)Math.Sqrt(x * x + y * y)) }
            : new PadFeel { L = l, R = r, LeftX = x * 2, LeftY = y * 2 });
        async Task Pull() { for (var r = 0.0; r <= 1; r += 0.25) { Feel(0, r); await Step(); } }
        Feel();
        await Wait(1500);
        Assert.Equal(Trial.Meet, intro.Trial);
        Press(v, PadAction.Confirm);
        await Wait(700);

        Assert.Equal(Trial.Sticks, intro.Trial);
        intro.Feel(new PadFeel { LeftRaw = 0.02, RightRaw = 0.11 });
        await Wait(1500);
        for (var i = 0; i < 200 && intro.TitleText != "Rundum gesund."; i++)
        {
            var (c, d) = (Math.Cos(i * 0.17), Math.Sin(i * 0.17));
            intro.Feel(new PadFeel { LeftX = c, LeftY = d, RightX = d, RightY = c, Touchpad = dualSense });
            await Step();
            if (i == 22) await Snap(w, $"intro-demo-sticks-{dualSense}");
        }
        Assert.Equal("Rundum gesund.", intro.TitleText);
        Feel();
        await Until(() => intro.Trial != Trial.Sticks);

        if (dualSense)
        {
            Assert.Equal(Trial.Motion, intro.Trial);
            await Wait(1500);
            (x, y) = (0.25, -0.1);
            Feel();
            await Wait(500);
            await Snap(w, "intro-demo-bewegung");
            for (var i = 0; i < 400 && intro.Trial == Trial.Motion; i++)
            {
                (x, y) = (0.45 * Math.Sin(i * 0.23), 0.45 * Math.Sin(i * 0.31)); // kreuz und quer
                Feel();
                await Step();
            }
            (x, y) = (0, 0);
            Feel();
        }
        if (dualSense)
        {
            await Until(() => intro.Trial == Trial.Paint);
            await Wait(900);
            for (var i = 0; i < 300 && intro.TitleText != "Ein Kunstwerk."; i++)
            {
                intro.Feel(new PadFeel { Touchpad = true, Touch = (0.5 + 0.4 * Math.Sin(i * 0.19), 0.5 + 0.4 * Math.Sin(i * 0.29)) });
                await Step();
                if (i == 14) await Snap(w, "intro-demo-malen");
            }
            Feel();
            await Until(() => intro.Trial == Trial.Bow);
        }
        Assert.Equal(Trial.Bow, intro.Trial); // ohne Sensor gleich zum Bogen
        Assert.Equal(TriggerMode.Bow, intro.Triggers);
        Feel();
        await Wait(1800);
        for (var i = 0; i < 3; i++)
        {
            await Pull();
            if (i == 0) { await Wait(300); await Snap(w, $"intro-demo-bogen-{dualSense}"); }
            Feel();
            await Wait(200);
            if (i == 0) await Snap(w, $"intro-demo-schuss-{dualSense}");
            await Wait(600);
        }
        Assert.Equal(3, intro.Hits);
        await Until(() => intro.Trial == Trial.Fire);
        Assert.Equal(TriggerMode.MachineGun, intro.Triggers);
        await Wait(1500);
        for (var i = 0; i < 600 && intro.Trial == Trial.Fire; i++)
        {
            (x, y) = (0.45 * Math.Sin(i * 0.11), 0.3 * Math.Sin(i * 0.17));
            Feel(0, 1);
            await Step();
            if (i == 12) await Snap(w, $"intro-demo-feuer-{dualSense}");
        }
        Assert.Equal(Trial.Drive, intro.Trial);
        Assert.Equal(TriggerMode.Pedals, intro.Triggers);
        (x, y) = (0.15, 0);
        Feel(0, 1);
        await Until(() => intro.TitleText.Contains("bremsen"), 30000);
        await Snap(w, $"intro-demo-fahrt-{dualSense}");
        Feel(1);
        await Wait(500);
        await Snap(w, $"intro-demo-bremse-{dualSense}");
        await Until(() => intro.TitleText == "Steht.");
        Feel();
        await Until(() => intro.Trial == Trial.Fly);
        Assert.True(intro.World.Funke.Shown);
        for (var i = 0; i < 700 && !intro.TitleText.StartsWith("Zwölf"); i++)
        {
            // Immer auf den nächsten Ring zu
            var (gx, gy) = intro.NextGate;
            intro.Feel(new PadFeel { LeftX = Math.Clamp(gx * 3, -1, 1), LeftY = Math.Clamp(gy * 4, -1, 1), R = 0.4 });
            await Step();
            if (i == 45) await Snap(w, $"intro-demo-flug-{dualSense}");
        }
        Assert.Equal(12, intro.Hits);
        await Until(() => intro.Leaving);
        Assert.Equal(dualSense ? 7 : 5, intro.World.Funke.Stars); // je geschaffter Probe einer
        await Gone(v);
        Assert.Equal("ps5", v.Skin.Id); // die Demo allein ändert nichts
    }, "ps5", w: Shots is null ? 640 : 1280, h: Shots is null ? 360 : 720);

    /// <summary>Kacheln malen sich erst, wenn sie gleich zu sehen sind. Sonst steht eine große Bibliothek beim Öffnen still.</summary>
    [Theory, MemberData(nameof(Skins))]
    public Task Grosse_Bibliothek_malt_nur_was_man_sieht(string skin) => Run(async (v, w) =>
    {
        var games = v.Model.Games.Concat(Enumerable.Range(0, 300).Select(i => new Game
        {
            Id = "viel:" + i, Store = "Steam", Title = $"Spiel Nummer {i}", Launch = LaunchKind.Uri, LaunchTarget = "", Folders = [@"C:\Demo"]
        })).ToList();
        typeof(AppModel).GetProperty(nameof(AppModel.Games))!.GetSetMethod(true)!.Invoke(v.Model, [games]);
        v.Open(1);
        await Settle(200);
        if (skin == "gameview")
        {
            var wall = v.GetVisualDescendants().OfType<Wall>().Single();
            var slits = wall.Children.OfType<NavItem>().ToList();
            Assert.Equal(316, slits.Count);
            void Fits() => Assert.All(slits.Where(i => i.TranslatePoint(default, w) is { } p && p.Y > 300 && p.Y < 1000), i => Assert.True(wall.Shows((Game)i.Tag!), i.Key));
            await Settle(100);
            Fits();
            Assert.True(slits.Count(i => wall.Shows((Game)i.Tag!)) < 90);
            v.Nav.FocusKey(slits[^1].Key);
            for (var i = 0; i < 12; i++) await Settle(50);
            Fits();
            Assert.True(wall.Shows((Game)slits[^1].Tag!));
            Assert.True(slits.Count(i => wall.Shows((Game)i.Tag!)) < 90);
            await Shot(w, skin + "-bibliothek-gross");
            return;
        }
        GameTile[] Tiles() => v.GetVisualDescendants().OfType<GameTile>().ToArray();
        bool Seen(GameTile t) => t.TranslatePoint(default, w) is { } p && p.Y > -t.Height && p.Y < 1080;
        void Check() => Assert.All(Tiles().Where(Seen), t => Assert.NotEmpty(t.Art!.Children));
        Assert.Equal(316, Tiles().Length);
        Check();
        Assert.True(Tiles().Count(t => t.Art!.Children.Count > 0) < 90);
        // Ganz nach unten springen und Zeile für Zeile zurück
        v.Nav.FocusKey(Tiles()[^1].Key);
        for (var i = 0; i < 12; i++) await Settle(50);
        Check();
        Assert.True(Seen(Tiles()[^1]));
        for (var i = 0; i < 12; i++) { Press(v, PadAction.Up); await Settle(30); Check(); }
        await Shot(w, skin + "-bibliothek-gross");
    }, skin);

    [Fact]
    public Task Lichtrennen_beginnt_auf_Wunsch_neu_und_geht_nach_einem_Crash_weiter() => Run(async (v, w) =>
    {
        v.SetController(GlyphSet.Xbox);
        v.PlayIntro(() => _time, Chapter.Device);
        var intro = v.Introduction!;
        intro.Feel(new PadFeel());
        await Wait(1500);
        for (var i = 0; i < 9 && intro.Trial != Trial.Drive; i++) { Press(v, PadAction.Confirm); await Wait(700); }
        Assert.Equal(Trial.Drive, intro.Trial);
        intro.Feel(new PadFeel { R = 1 });
        // Gleich nach dem Durchbruch neu starten: vom alten Lauf darf kein Text mehr kommen
        await Until(() => intro.TitleText.StartsWith("Da vorn"), 30000);
        await Until(() => intro.TitleText == "", 15000);
        Press(v, PadAction.Back);
        await Wait(1500);
        Assert.Equal(Trial.Drive, intro.Trial);
        Assert.Equal("Lichtrennen.", intro.TitleText);
        // Ungebremst durch die Wand
        await Until(() => intro.TitleText == "Rums.", 45000);
        await Wait(900);
        await Snap(w, "intro-demo-crash");
        await Until(() => intro.Trial == Trial.Fly);
    }, "xbox", w: Shots is null ? 640 : 1280, h: Shots is null ? 360 : 720);

    [Fact]
    public Task Controller_Demo_laesst_sich_ueberspringen_und_neu_beginnen() => Run(async (v, w) =>
    {
        v.SetController(GlyphSet.Xbox);
        v.PlayIntro(() => _time, Chapter.Device);
        var intro = v.Introduction!;
        intro.Feel(new PadFeel());
        await Wait(1500);
        Press(v, PadAction.Confirm);
        await Wait(1400);
        Assert.Equal(Trial.Sticks, intro.Trial);
        Press(v, PadAction.Confirm);
        Assert.Equal(Trial.Bow, intro.Trial); // ohne Sensor und Touchfeld gleich zum Bogen
        await Wait(800);
        Press(v, PadAction.Back);
        Assert.Equal(Trial.Meet, intro.Trial);
        Press(v, PadAction.System);
        await Gone(v);
        Assert.IsType<HomePage>(v.Page);
    }, w: 640, h: 360);

    [Fact]
    public Task Skins_zum_Anfassen_von_ueberall() => Run(async (v, w) =>
    {
        v.SetController(GlyphSet.Xbox);
        v.Open(3);
        Press(v, PadAction.System, PadAction.Confirm); // Menü-Taste, erster Eintrag
        var intro = v.Introduction!;
        Assert.Equal(Chapter.Skins, intro.Chapter);
        intro.Feel(new PadFeel());
        await Settle(500); // läuft hier nach der echten Uhr
        Press(v, PadAction.Back); // Abbrechen: alles wie vorher
        await Gone(v);
        Assert.Equal("ps4", v.Skin.Id);
        Assert.IsType<SettingsPage>(v.Page);

        v.PlayIntro(() => _time, Chapter.Skins);
        await Wait(1000);
        Press(v, PadAction.Left);
        await Wait(1000);
        var wanted = v.Introduction!.Chosen;
        Press(v, PadAction.Confirm);
        await Gone(v);
        Assert.Equal((wanted, wanted.Id), (v.Skin, v.Model.Config.Skin));
        Assert.Equal(new Config().ProfileName, v.Model.Config.ProfileName);
        Assert.Equal(1, v.Backdrop.Opacity);
        Assert.Null(v.Backdrop.RenderTransform);
    }, "ps4", w: 640, h: 360);

    [Fact]
    public Task Skins_zum_Anfassen_reagieren_auf_Stick_und_Trigger() => Run(async (v, w) =>
    {
        v.SetController(GlyphSet.Xbox);
        v.PlayIntro(() => _time, Chapter.Skins);
        var intro = v.Introduction!;
        for (var i = 0; i < Skin.All.Count; i++)
        {
            var id = intro.Chosen.Id;
            intro.Feel(new PadFeel());
            await Wait(2000);
            var both = id == "switch" ? 1 : 0;
            var before = intro.Bursts;
            intro.Feel(new PadFeel { RightX = 0.4, RightY = 0.2, R = 1, L = both });
            await Wait(700);
            await Snap(w, $"intro-griff-{id}-1");
            intro.Feel(new PadFeel { RightX = 0.4, RightY = 0.2 });
            await Wait(300);
            await Snap(w, $"intro-griff-{id}-2");
            Assert.Equal(before + 1, intro.Bursts);
            Press(v, PadAction.Right);
        }
    }, "ps4", w: Shots is null ? 640 : 1280, h: Shots is null ? 360 : 720);

    [Fact]
    public Task Skins_zum_Anfassen_mit_Fenster_zur_echten_Oberflaeche() => Run(async (v, w) =>
    {
        v.SetController(GlyphSet.Xbox);
        v.Open(3);
        v.PlayIntro(() => _time, Chapter.Skins);
        var intro = v.Introduction!;
        intro.Feel(new PadFeel());
        await Wait(1000);
        Press(v, PadAction.Menu);
        await Until(() => intro.Peeking);
        Assert.Equal(intro.Chosen, v.Skin);
        Assert.Equal("ps4", v.Model.Config.Skin); // nur zur Probe
        Assert.IsType<HomePage>(v.Page);
        await Wait(500);
        await Snap(w, $"intro-fenster-{v.Skin.Id}");
        var first = v.Skin;
        Press(v, PadAction.Right);
        await Until(() => v.Skin != first && intro.Peeking);
        Assert.Equal(intro.Chosen, v.Skin);
        await Snap(w, $"intro-fenster-{v.Skin.Id}");
        Press(v, PadAction.Back); // schließt nur das Fenster
        await Wait(800);
        Assert.False(intro.Leaving || intro.Peeking);
        Press(v, PadAction.Back);
        await Gone(v);
        Assert.IsType<SettingsPage>(v.Page);
        Assert.Equal(("ps4", "ps4"), (v.Skin.Id, v.Model.Config.Skin));
        await Snap(w, "intro-fenster-abbruch");
    }, "ps4", w: Shots is null ? 640 : 1280, h: Shots is null ? 360 : 720);

    [Fact]
    public void Einfuehrungsmusik_klingt_sauber_und_ist_schnell()
    {
        var score = new IntroScore();
        var buffer = new float[44100 * 2];
        double Loud(int seconds)
        {
            double sum = 0;
            for (var s = 0; s < seconds; s++)
            {
                score.Read(buffer, 0, buffer.Length);
                Assert.All(buffer, x => Assert.True(float.IsFinite(x) && Math.Abs(x) <= 0.71f));
                sum += buffer.Sum(x => (double)x * x);
            }
            return Math.Sqrt(sum / (seconds * buffer.Length));
        }
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var quiet = Loud(3);
        score.Charge = 1;
        var charging = Loud(2);
        (score.Charge, score.Heartbeat, score.Pad, score.Brightness, score.Pulse) = (0, false, 0.8, 0.8, true);
        score.Impact();
        for (var i = 0; i < 30; i++) score.Ring(i);
        var bang = Loud(1);
        var after = Loud(4);
        score.Silent = true;
        Loud(2);
        Assert.True(quiet > 0.005 && charging > quiet && bang > charging && after > 0.02, $"{quiet} {charging} {bang} {after}");
        Assert.True(Loud(1) < 0.001);
        Assert.True(watch.Elapsed.TotalSeconds < 8, $"{watch.Elapsed}");
        if (Shots is not null) File.WriteAllText(Path.Combine(Directory.CreateDirectory(Shots).FullName, "musik.txt"), $"{quiet:0.000} {charging:0.000} {bang:0.000} {after:0.000} in {watch.Elapsed.TotalSeconds:0.0}s für 13s");
    }

    [Fact]
    public void Einfuehrung_sieht_mit_und_ohne_Grafikkarte_gleich_aus()
    {
        using var world = new IntroWorld(() => _time);
        world.Tint(Avalonia.Media.Colors.Blue, Avalonia.Media.Colors.Black);
        double Light(bool gpu, SkiaSharp.SKRectI area)
        {
            using var bitmap = new SkiaSharp.SKBitmap(960, 540);
            using var canvas = new SkiaSharp.SKCanvas(bitmap);
            for (var i = 0; i < 12; i++) { _time += 0.1; world.Draw(canvas, 960, 540, gpu); }
            double sum = 0;
            for (var y = area.Top; y < area.Bottom; y += 2) for (var x = area.Left; x < area.Right; x += 2) sum += bitmap.GetPixel(x, y).Green;
            return sum;
        }
        world.Form(IntroFigure.Text("MMMM", SkiaSharp.SKColors.White, SkiaSharp.SKColors.White), 0.1);
        SkiaSharp.SKRectI middle = new(250, 150, 710, 300), corner = new(0, 390, 460, 540);
        foreach (var gpu in new[] { true, false }) Light(gpu, middle);
        double a = Light(true, middle), b = Light(false, middle);
        Assert.InRange(a / b, 0.5, 2);
        Assert.True(a > 3 * Light(true, corner) && b > 3 * Light(false, corner));
    }

    [Fact]
    public Task Einfuehrung_kennt_alle_Welten() => Run((v, w) =>
    {
        // Ein Tippfehler in einer Welt fiele sonst erst mit echter Grafikkarte auf
        Assert.All([.. Worlds.All, "_blend", "_lens"], name => Assert.Null(Worlds.Check(name)));
        // Jede malt etwas, und zwar jede etwas anderes
        var seen = new HashSet<long>();
        foreach (var name in Worlds.All)
        {
            using var bitmap = new SkiaSharp.SKBitmap(64, 36);
            using var canvas = new SkiaSharp.SKCanvas(bitmap);
            Assert.True(Worlds.Paint(canvas, name, new Worlds.Scene { Time = 3, A = new SkiaSharp.SKColor(0x40, 0x50, 0x90), P = (1, 0, 0, 0.5f), V = (0, 0, 1, 1) }, 64, 36));
            var light = bitmap.Pixels.Sum(c => (long)c.Red + c.Green * 3 + c.Blue * 7);
            Assert.True(light > 64 * 36 * 20, $"{name}: {light}");
            Assert.True(seen.Add(light), name);
        }
        return Task.CompletedTask;
    }, w: 640, h: 360);

    [Fact]
    public void Einfuehrung_Funke_kommt_an_und_ueberlebt_Ruckler()
    {
        var funke = new Funke { Shown = true };
        funke.Place(0, 0);
        funke.Goal = (1, -0.5);
        foreach (var tight in new[] { false, true })
        {
            (funke.Tight, funke.Goal) = (tight, (-funke.Goal.X, funke.Goal.Y));
            for (var i = 0; i < 60; i++) funke.Step(i * 0.1f, 0.1f); // zehn Bilder pro Sekunde
            Assert.InRange(Math.Abs(funke.X - funke.Goal.X), 0, 0.1);
            Assert.InRange(Math.Abs(funke.Y - funke.Goal.Y), 0, 0.1);
        }
        using var bitmap = new SkiaSharp.SKBitmap(400, 400);
        using var canvas = new SkiaSharp.SKCanvas(bitmap);
        canvas.Translate(200, 200);
        foreach (var mood in Enum.GetValues<Mood>()) { funke.Mood = mood; funke.Draw(canvas, 200, 6); }
        Assert.Contains(bitmap.Pixels, c => c.Alpha > 0);
    }

    [Fact]
    public void Einfuehrung_Kaleidoskop_spiegelt_und_Sterne_kommen_dazu()
    {
        using var world = new IntroWorld(() => _time);
        world.Spark = false;
        world.Morph(Shape.Void, 0.1);
        int Lit(int count)
        {
            world.Fold = (count, 0, 1);
            world.Lines([(0.2f, -0.2f, 0.4f, -0.1f, 1, 200), (0.4f, -0.1f, 0.5f, 0.1f, 1, 200)]);
            using var bitmap = new SkiaSharp.SKBitmap(640, 360);
            using var canvas = new SkiaSharp.SKCanvas(bitmap);
            for (var i = 0; i < 8; i++) { _time += 0.1; canvas.Clear(); world.Draw(canvas, 640, 360, false); }
            return bitmap.Pixels.Count(c => c.Blue > 170);
        }
        Lit(1);
        int one = Lit(1), many = Lit(6);
        Assert.True(one > 50 && many > one * 5, $"{one} {many}");

        var funke = new Funke();
        Assert.Equal(0, funke.Stars);
        foreach (var color in new[] { SkiaSharp.SKColors.Red, SkiaSharp.SKColors.Lime }) funke.Award(color, 1);
        Assert.Equal([SkiaSharp.SKColors.Red, SkiaSharp.SKColors.Lime], funke.StarColors);
    }

    [Fact]
    public void Einfuehrungsmusik_waechst_mit_dem_Geschehen()
    {
        double Loud(Action<IntroScore> set)
        {
            var score = new IntroScore { Heartbeat = false };
            set(score);
            var buffer = new float[44100 * 2 * 4];
            score.Read(buffer, 0, buffer.Length);
            Assert.All(buffer, x => Assert.True(float.IsFinite(x) && Math.Abs(x) <= 0.71f));
            return Math.Sqrt(buffer.Skip(buffer.Length / 2).Average(x => (double)x * x));
        }
        var calm = Loud(_ => { });
        Assert.True(Loud(s => s.Energy = 1) > calm * 1.2); // Bass und Schlagzeug
        Assert.True(Loud(s => s.Play(IntroScore.Theme.Full)) > calm * 1.2); // das Thema
    }

    [Fact]
    public void Schrift_aus_Lichtpunkten_ist_vollstaendig()
    {
        // Jeder Buchstabe ergibt eine Spalte, dazwischen liegen Lücken
        var columns = IntroFigure.Text("HHHHHHHH", SkiaSharp.SKColors.White, SkiaSharp.SKColors.White).Points.Select(p => (int)MathF.Round(p.X * 235)).Distinct().Order().ToList();
        var gaps = columns.Zip(columns.Skip(1)).Where(c => c.Second - c.First > 1).Select(c => c.Second - c.First).ToList();
        Assert.Equal(7, gaps.Count);
        Assert.True(gaps.Max() < 20);
        Assert.InRange(columns[^1] - columns[0], 300, 600);
    }
}
