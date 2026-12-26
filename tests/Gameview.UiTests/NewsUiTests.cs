using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Gameview.Capture;
using Gameview.Core;
using Gameview.Core.Host;
using Gameview.Core.Library;
using SkiaSharp;

namespace Gameview.UiTests;

// Trophäen, Galerie, Rückblick, Ruhemodus und Profile.
public sealed partial class UiTests
{
    private static List<string> Texts(MainView v) => v.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text ?? "").ToList();

    [Theory, MemberData(nameof(Skins))]
    public Task Neu_Trophaeen_auf_der_Spielseite(string skin) => Run(async (v, w) =>
    {
        v.ShowDetails(v.Model.Visible.First(g => g.Id == "demo:0"));
        await Settle();
        Assert.Contains("4 von 8", Texts(v));
        await Shot(w, skin + "-neu-spielseite");
        Choose(v, "trophies");
        await Settle();
        Assert.Equal("trophy:t3", v.Nav.Current!.Key); // die neueste
        Assert.Contains("Gipfelruhe", Texts(v));
        if (skin == "gameview")
        {
            // Hier steht immer nur die gewählte Trophäe da, ihre Spalte im Bild ist offen
            var names = new List<string>();
            foreach (var key in v.Nav.Items().Select(i => i.Key).ToList()) { v.Nav.FocusKey(key); await Settle(10); names.AddRange(Texts(v)); }
            Assert.Contains("Geheime Trophäe", names);
            Assert.DoesNotContain("Das Ende", names);
            v.Nav.FocusKey("trophy:t3");
        }
        else Assert.Contains("Geheime Trophäe", Texts(v));
        Assert.DoesNotContain("Das Ende", Texts(v));
        Press(v, PadAction.Right, PadAction.Right);
        Assert.StartsWith("trophy:", v.Nav.Current!.Key);
        await Shot(w, skin + "-neu-trophaeen");
        Press(v, PadAction.Back, PadAction.Back);
        Assert.False(v.HasOverlay);
    }, skin);

    [Theory, MemberData(nameof(Skins))]
    public Task Neu_Einstellungen_haben_Kategorien(string skin) => Run(async (v, w) =>
    {
        v.Open(3);
        await Settle();
        var (next, back, enter, leave) = (PadAction.Down, PadAction.Up, PadAction.Right, PadAction.Left);
        for (var i = 0; i < SettingsPage.Categories.Length; i++)
        {
            Assert.Equal("cat:" + i, v.Nav.Current!.Key);
            if (skin is "xbox" || i == 2) await Shot(w, $"{skin}-neu-einstellungen-{i}");
            Press(v, next);
            await Settle(10);
        }
        v.Nav.FocusKey("cat:7"); // im Switch-Stil liegt darunter noch die Navigation
        for (var i = 0; i < 5; i++) { Press(v, back); await Settle(10); }
        Assert.Equal("cat:2", v.Nav.Current!.Key);
        await Settle();
        Press(v, enter);
        Assert.Equal("Bluetooth", v.Nav.Current!.Key);
        Press(v, skin is "xbox" ? PadAction.Right : PadAction.Down); // dort liegen die Einstellungen in zwei Spalten
        Assert.Equal("Tastensymbole", v.Nav.Current!.Key);
        Press(v, skin is "xbox" ? [PadAction.Down, PadAction.Left] : [PadAction.Down]);
        Assert.Equal("Vibration", v.Nav.Current!.Key);
        var vibration = v.Model.Config.Vibration;
        Press(v, PadAction.Confirm);
        Assert.NotEqual(vibration, v.Model.Config.Vibration);
        await Shot(w, $"{skin}-neu-einstellungen-rechts");
        for (var i = 0; i < 9; i++) { Press(v, PadAction.Down); await Settle(10); } // rutscht nie in die Kategorien
        Assert.NotEqual("page", v.Nav.Current!.Group);
        if (v.Nav.Current!.Group == "nav") { Press(v, PadAction.Up); Assert.Equal("settings", v.Nav.Current!.Group); }
        for (var i = 0; i < 9 && v.Nav.Current!.Group == "settings"; i++) { Press(v, leave); await Settle(10); }
        Assert.Equal("cat:2", v.Nav.Current!.Key); // landet bei der offenen Kategorie, nicht bei der nächstgelegenen
        Press(v, enter, PadAction.Back);
        Assert.Equal("cat:2", v.Nav.Current!.Key);
        Press(v, PadAction.Back);
        Assert.IsType<HomePage>(v.Page);
    }, skin);

    [Theory, InlineData("Nur den Controller testen", Chapter.Device), InlineData("Die ganze Einführung", Chapter.Spark)]
    public Task Neu_Einfuehrung_ueber_das_Menue(string choice, Chapter chapter) => Run(async (v, w) =>
    {
        v.SetController(GlyphSet.PlayStation);
        v.Open(1);
        Press(v, PadAction.System);
        await Shot(w, "neu-menue");
        Choose(v, "Einführung und Controller-Test");
        await Shot(w, "neu-menue-wahl");
        Choose(v, choice);
        Assert.Equal(chapter, v.Introduction!.Chapter);
        Assert.False(v.HasOverlay);
    });

    [Fact]
    public void Neu_nur_neue_Trophaeen_werden_gemeldet()
    {
        Trophy T(string id, bool won) => new(id, "Name " + id, "", false, null, null) { Unlocked = won ? DateTime.UtcNow : null };
        Assert.Equal("", MainView.Fresh(new HashSet<string> { "a" }, [T("a", true), T("b", false)]));
        Assert.Contains("Name b", MainView.Fresh(new HashSet<string> { "a" }, [T("a", true), T("b", true)]));
        Assert.StartsWith("2 neue", MainView.Fresh(new HashSet<string>(), [T("a", true), T("b", true)]));
    }

    [Theory, MemberData(nameof(Skins))]
    public Task Neu_Profile_haben_eigene_Welten(string skin) => Run(async (v, w) =>
    {
        var favorite = v.Model.Config.Favorites.Count;
        v.ShowProfiles();
        Choose(v, "profile:new");
        await Settle();
        Assert.True(v.Typing);
        v.TypeText("Mia");
        Press(v, PadAction.Confirm);
        await Settle();
        Assert.Equal("Mia", v.Model.Config.ProfileName);
        Assert.Empty(v.Model.Config.Favorites);
        Assert.NotNull(v.Introduction); // sucht sich gleich einen Skin aus
        for (var i = 0; i < 40 && v.Introduction is not null; i++) { Press(v, PadAction.Back); await Settle(50); }
        Assert.Null(v.Introduction);
        v.ShowProfiles();
        await Settle();
        await Shot(w, skin + "-neu-profile");
        Press(v, PadAction.Menu); // das aktive bleibt
        Assert.Equal(2, Profiles.All(v.Model.Config).Count);
        Choose(v, "profile:1");
        await Settle();
        Assert.Equal(skin, v.Skin.Id);
        Assert.Equal(favorite, v.Model.Config.Favorites.Count);
        v.ShowProfiles();
        v.Nav.FocusKey("profile:2");
        Press(v, PadAction.Menu);
        Choose(v, "Löschen");
        Assert.Single(Profiles.All(v.Model.Config));
    }, skin);

    [Fact]
    public Task Neu_Ruhemodus_kommt_und_geht() => Run(async (v, w) =>
    {
        v.WatchIdle();
        Assert.Null(v.Show);
        v.Touched(DateTime.UtcNow.AddMinutes(-6));
        v.Model.Store.Update(c => c.IdleMinutes = 0);
        v.WatchIdle();
        Assert.Null(v.Show); // abgeschaltet
        v.Model.Store.Update(c => c.IdleMinutes = 5);
        v.WatchIdle();
        Assert.IsType<Dream>(v.Show);
        for (var i = 0; i < 160; i++) await Settle(40);
        await Shot(w, "neu-ruhemodus");
        var before = v.Nav.Current;
        Press(v, PadAction.Right);
        Assert.Same(before, v.Nav.Current); // die Taste weckt nur auf
        Assert.True(v.Show is null or { Leaving: true }); // auf einem langsamen Rechner schon ganz weg
        for (var i = 0; i < 40 && v.Show is not null; i++) await Settle(40);
        Assert.Null(v.Show);
        Press(v, PadAction.Right);
        Assert.NotSame(before, v.Nav.Current);
    });

    [Fact]
    public Task Neu_Dein_Jahr_vom_Titel_bis_zum_Finale() => Run(async (v, w) =>
    {
        var now = 0.0;
        v.ShowYear(() => now);
        for (var i = 0; i < 40 && v.Show is null; i++) await Settle(30);
        var show = Assert.IsType<YearShow>(v.Show);
        async Task Let(double seconds) { for (var t = 0.0; t < seconds; t += 0.05) { now += 0.05; await Settle(4); } }
        Assert.True(show.Slides >= 7, show.Slides.ToString());
        for (var i = 0; i < show.Slides; i++)
        {
            Assert.Equal(i, show.Slide);
            await Let(4.5);
            Assert.NotEmpty(show.TitleText);
            await Shot(w, "neu-jahr-" + i);
            if (i < show.Slides - 1) Press(v, PadAction.Confirm);
        }
        await Let(0.5);
        Press(v, PadAction.Left);
        Assert.Equal(show.Slides - 2, show.Slide);
        using (var image = show.Summary())
        {
            Assert.Equal(1080, image.PixelSize.Width);
            if (Shots is not null) image.Save(Path.Combine(Shots, "neu-jahr-bild.png"), new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
        }
        Press(v, PadAction.Back);
        for (var i = 0; i < 40 && v.Show is not null; i++) await Settle(40);
        Assert.Null(v.Show);
        Assert.NotNull(v.Nav.Current);
    });

    /// <summary>Knöpfe, zu denen vom ersten aus kein Weg mit dem Steuerkreuz führt.</summary>
    private static List<string> Unreached(MainView v)
    {
        var seen = new HashSet<string>();
        var open = new Queue<string>([v.Nav.Current!.Key]);
        string Id(NavItem i) => i.Key;
        while (open.TryDequeue(out var key))
        {
            if (!seen.Add(key)) continue;
            foreach (var dir in new[] { PadAction.Up, PadAction.Down, PadAction.Left, PadAction.Right })
            {
                if (v.Nav.Items().FirstOrDefault(i => Id(i) == key) is not { } item) break;
                v.Nav.Focus(item, false);
                v.UpdateLayout();
                v.Nav.Move(dir);
                v.UpdateLayout();
                if (!seen.Contains(Id(v.Nav.Current!))) open.Enqueue(Id(v.Nav.Current!));
            }
        }
        return v.Nav.Items().Select(Id).Where(k => k.Length > 0 && !seen.Contains(k)).Distinct().ToList();
    }

    [Theory, MemberData(nameof(Skins))]
    public Task Neu_in_jedem_Menue_ist_jeder_Knopf_erreichbar(string skin) => Run(async (v, w) =>
    {
        var game = v.Model.Games[0];
        var missed = new List<string>();
        var visited = 0;
        async Task Check(string name, Action show, bool close = true)
        {
            show();
            await Settle(150);
            Assert.NotNull(v.Nav.Current);
            visited++;
            missed.AddRange(Unreached(v).Select(k => $"{name}: {k}"));
            for (var i = 0; close && i < 4 && v.HasOverlay; i++) { Press(v, PadAction.Back); await Settle(30); }
            Assert.Equal(!close, v.HasOverlay);
        }
        await Check("Start", () => v.Open(0));
        await Check("Bibliothek", () => v.Open(1));
        await Check("Leistung", () => v.Open(2));
        await Check("Ausschalten", () => Press(v, PadAction.System));
        await Check("Spielmenü", () => v.ShowGameMenu(game));
        await Check("Spielseite", () => v.ShowDetails(game));
        await Check("Trophäen", () => { v.ShowDetails(game); Choose(v, "trophies"); });
        await Check("Ordner", () => v.ShowFolders(game));
        await Check("Freunde", () => v.ShowFriends());
        await Check("Profil", () => v.ShowProfile());
        await Check("Profile", () => { v.Model.Store.Update(c => Profiles.Add(c, "Mia")); v.ShowProfiles(); });
        await Check("Name", () => v.ShowKeyboard("Dein Name", "Mia", _ => { }));
        await Check("Suche", () => { v.ShowSearch(); v.TypeText("n"); });
        await Check("Galerie", () => v.ShowGallery());
        v.Launch(game);
        for (var i = 0; i < 100 && v.Model.Session.Phase != SessionPhase.Running; i++) await Settle(50);
        await Check("Schnellmenü", () => { }, false);
        v.Model.Session.StopWatching();
        await Settle(200);
        Assert.Equal(15, visited);
        Assert.True(missed.Count == 0, $"{skin}: {string.Join(", ", missed)}");
    }, skin);

    /// <summary>Rückblick und Ruhemodus sind in jedem Skin anders gebaut, also muss auch jeder einmal ganz durch.</summary>
    [Theory, InlineData("xbox"), InlineData("ps5"), InlineData("ps4"), InlineData("switch"), InlineData("gameview")]
    public Task Neu_Dein_Jahr_und_Ruhemodus_je_Skin(string skin) => Run(async (v, w) =>
    {
        // Auch Titel, die kein Mensch mehr lesen will, dürfen nichts sprengen
        typeof(Gameview.Core.Game).GetProperty("Title")!.SetValue(v.Model.Games[0], "Die Chroniken des ewigen Nordlichts IV: Königliche Sonderausgabe");
        var now = 0.0;
        async Task Let(double seconds) { for (var t = 0.0; t < seconds; t += 0.15) { now += 0.15; await Settle(4); } }
        v.ShowYear(() => now);
        for (var i = 0; i < 40 && v.Show is null; i++) await Settle(30);
        var show = Assert.IsType<YearShow>(v.Show);
        for (var i = 0; i < show.Slides; i++)
        {
            await Let(1.8);
            Assert.Equal(i, show.Slide);
            Assert.NotEmpty(show.TitleText);
            await Shot(w, $"neu-jahr-{skin}-{i}");
            // Alles, was Text trägt, liegt im Bild
            foreach (var text in show.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible && !string.IsNullOrEmpty(t.Text) && t.Bounds.Width > 1))
                if (text.TransformToVisual(show) is { } to)
                    Assert.True(new Rect(-2, -2, 1924, 1084).Contains(new Rect(text.Bounds.Size).TransformToAABB(to)), $"{skin} Seite {i}: {text.Text}");
            if (i < show.Slides - 1) Press(v, PadAction.Confirm);
        }
        using (var image = show.Summary()) Assert.Equal(1350, image.PixelSize.Height);
        Press(v, PadAction.Back);
        for (var i = 0; i < 40 && v.Show is not null; i++) await Settle(40);
        Assert.Null(v.Show);

        v.StartDream();
        Assert.IsType<Dream>(v.Show);
        await Settle(200);
        Assert.Contains(v.Show!.GetVisualDescendants().OfType<TextBlock>(), t => t.Text is { Length: > 0 } text && char.IsDigit(text[0]));
        await Shot(w, "neu-ruhe-" + skin);
        Press(v, PadAction.Confirm);
        for (var i = 0; i < 40 && v.Show is not null; i++) await Settle(40);
        Assert.Null(v.Show);
    }, skin);

    [Fact]
    public Task Neu_Galerie_zeigt_Aufnahmen() => Run(async (v, w) =>
    {
        v.ShowGallery();
        Assert.Contains(Texts(v), t => t.StartsWith("Noch keine Aufnahmen"));
        Press(v, PadAction.Back);
        var root = Directory.CreateTempSubdirectory("gameview-galerie").FullName;
        Captures.Root = root;
        try
        {
            var game = v.Model.Games[0];
            for (var i = 0; i < 7; i++)
            {
                using var image = new SKBitmap(1280, 720);
                image.Erase(SKColor.FromHsl(i * 50, 70, 45));
                var file = Captures.NewFile(i < 5 ? game.Title : "Etwas: Anderes?", false, new DateTime(2026, 5, 1 + i, 20, 0, 0));
                Captures.Save(image, file);
                File.SetLastWriteTime(file, new DateTime(2026, 5, 1 + i, 20, 0, 0));
            }
            Assert.Equal(5, Captures.List(game.Title).Count);
            Assert.Equal("Etwas Anderes", Captures.List()[0].Game);
            v.ShowGallery();
            await Shot(w, "neu-galerie");
            Press(v, PadAction.Right, PadAction.Right);
            var third = v.Nav.Current!.Key;
            Press(v, PadAction.Confirm);
            await Shot(w, "neu-ansicht");
            Assert.Equal("viewer", v.Nav.Current!.Key);
            Press(v, PadAction.NextFilter, PadAction.Back);
            Assert.NotEqual(third, v.Nav.Current!.Key); // die Galerie steht beim zuletzt gezeigten Bild
            Press(v, PadAction.Menu);
            await Shot(w, "neu-aufnahme-menue");
            if (!OperatingSystem.IsWindows()) // dort landete es wirklich im Papierkorb
            {
                Choose(v, "In den Papierkorb");
                for (var i = 0; i < 40 && Captures.List().Count == 7; i++) await Settle(50);
                await Settle();
                Assert.Equal(6, Captures.List().Count);
                Assert.True(v.HasOverlay);
            }
        }
        finally
        {
            Captures.Root = null;
            // Vorschaubilder werden im Hintergrund gelesen, Windows sperrt sie so lange
            for (var i = 0; ; i++)
                try { Directory.Delete(root, true); break; }
                catch (IOException) when (i < 50) { await Task.Delay(100); }
        }
    });

    [Fact]
    public Task Neu_Ton_und_Anzeige_im_Schnellmenue() => Run(async (v, w) =>
    {
        v.Launch(v.Model.Games[0]);
        for (var i = 0; i < 100 && v.Model.Session.Phase != Core.Host.SessionPhase.Running; i++) await Settle(50);
        await Settle();
        Choose(v, "hud");
        Assert.Equal(HudMode.Fps, v.Model.Config.Hud);
        Assert.Equal("hud", v.Nav.Current!.Key);
        Choose(v, "output");
        await Shot(w, "neu-ton");
        Choose(v, "Kopfhörer (DualSense)");
        Assert.Equal("output", v.Nav.Current!.Key);
        v.ShowProfiles(); // während eines Spiels gesperrt
        Assert.Equal("output", v.Nav.Current!.Key);
        v.Model.Session.StopWatching();
    });
}
