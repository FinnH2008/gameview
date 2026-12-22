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
public sealed class UiTests
{
    private static readonly HeadlessUnitTestSession Session = HeadlessUnitTestSession.StartNew(typeof(TestApp));
    private static readonly string? Shots = Environment.GetEnvironmentVariable("GAMEVIEW_SHOTS");

    private static Task Run(Func<MainView, Window, Task> test, string skin = "xbox", int w = 1920, int h = 1080) => Session.Dispatch(async () =>
    {
        var model = new AppModel(true);
        model.Store.Update(c => c.Skin = skin);
        var view = new MainView(model);
        var window = new Window { Width = w, Height = h, Content = view };
        window.Show();
        await Settle();
        try { await test(view, window); }
        finally { window.Close(); }
        return true;
    }, CancellationToken.None);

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
        Assert.Equal("demo:0", (v.Nav.Current as GameTile)?.Game?.Id);
        await Shot(w, skin + "-1-start");
        Press(v, PadAction.Right, PadAction.Right);
        Assert.Equal("demo:2", (v.Nav.Current as GameTile)?.Game?.Id);
        await Shot(w, skin + "-2-rechts");
        for (var i = 0; i < 40; i++) await Settle(15); // Animation abwarten
        var tiles = v.GetVisualDescendants().OfType<GameTile>().ToList();
        var size = v.Nav.Current!.Bounds.Size;
        Assert.Equal(v.Skin.PortraitTiles ? 1.5 : 1, size.Height / size.Width, 2);
        Assert.True(size.Height >= tiles.Max(t => t.Bounds.Height) - 0.5);

        // Von überall kommt man zur Navigation und zurück zur selben Kachel
        for (var i = 0; i < 4 && v.Nav.Current!.Group != "nav"; i++) Press(v, v.Skin.BottomNav ? PadAction.Down : PadAction.Up);
        Assert.Equal("nav:0", v.Nav.Current!.Key);
        Press(v, v.Skin.BottomNav ? PadAction.Up : PadAction.Down);
        Assert.Equal("demo:2", (v.Nav.Current as GameTile)?.Game?.Id);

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
    public Task Kein_Element_ist_unerreichbar() => Run(async (v, w) =>
    {
        foreach (var tab in Enumerable.Range(0, 4))
        {
            v.Open(tab);
            await Settle();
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
                    if (!seen.Contains(v.Nav.Current!)) open.Enqueue(v.Nav.Current!);
                }
            }
            var missed = v.Nav.Items().Except(seen).Select(i => i.Key).ToList();
            Assert.True(missed.Count == 0, $"Seite {tab}: {string.Join(", ", missed)}");
        }
    });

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
        Press(v, PadAction.Confirm);
        await Settle();
        await Shot(w, "sitzung-start");
        Assert.Equal(SessionPhase.Starting, v.Model.Session.Phase);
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
        Press(v, PadAction.Down, PadAction.Confirm);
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
            bool HasImage() => tile.GetVisualDescendants().OfType<Image>().Any(i => i.Source is not null);
            Assert.False(HasImage());
            v.Model.Games[0].FoundCover = v.Model.Games[0].FoundHero = file;
            v.Model.Games[0].NotifyArt();
            for (var i = 0; i < 60 && !HasImage(); i++) await Settle(50);
            Assert.True(HasImage());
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
    });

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
}
