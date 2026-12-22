using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Gameview.Core.Host;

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
        Press(v, PadAction.Up, PadAction.Down, PadAction.Down, PadAction.Confirm);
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
        Press(v, PadAction.Favorite, PadAction.Favorite, PadAction.Favorite, PadAction.Back);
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
        Press(v, PadAction.Down, PadAction.Confirm, PadAction.Confirm); // Spiel beenden > Beenden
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
}
