using Avalonia.Controls;
using Avalonia.VisualTree;
using Gameview.Core;
using Gameview.Core.Host;
using Xunit;

namespace Gameview.UiTests;

public sealed partial class UiTests
{
    /// <summary>Wie unter Windows: Der Prozess läuft schon, sein Fenster kommt erst später.</summary>
    [Theory, MemberData(nameof(Skins))]
    public Task Start_bleibt_vorne_bis_das_Spiel_zu_sehen_ist(string skin) => Run(async (v, w) =>
    {
        async Task Until(Func<bool> ok, string what) { for (var i = 0; i < 200 && !ok(); i++) await Settle(50); Assert.True(ok(), what); }
        string[] Texts() => v.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text ?? "").ToArray();
        var front = new List<bool>();
        var minimized = 0;
        v.Front += front.Add;
        v.Minimize += () => minimized++;
        (DemoSystem.Window, DemoSystem.Delay, MainView.Doubt) = (false, 1e9, 0.8);
        try
        {
            v.Launch(v.Model.Games.First(g => g.Store == "Steam"));
            await Settle();
            Assert.Equal([true], front);
            Assert.True(v.Waiting);
            Assert.Contains(v.GetVisualDescendants().OfType<NavItem>(), i => i.Key == "Steam zeigen");
            await Until(() => Texts().Any(t => t.StartsWith("Das dauert.")), "Hinweis auf den Launcher");
            await Shot(w, skin + "-start-wartet");
            Assert.Equal(SessionPhase.Starting, v.Model.Session.Phase);
            DemoSystem.Delay = 0;
            await Until(() => v.Model.Session.Phase == SessionPhase.Running, "Prozess läuft");
            await Settle(700);
            // Ohne Fenster kein Schnellmenü und kein Desktop
            Assert.True(v.Waiting);
            Assert.Equal(0, minimized);
            Assert.DoesNotContain("Zurück zum Spiel", Texts());
            DemoSystem.Window = true;
            await Until(() => !v.Waiting, "Übergabe");
            Assert.Equal([true, false], front);
            await Until(() => v.Nav.Current?.Key == "Zurück zum Spiel", "Schnellmenü hinter dem Spiel");
            Assert.Equal(0, minimized);
            Press(v, PadAction.Confirm); // zurück zum Spiel, ohne zu verkleinern
            await Settle();
            Assert.Equal(0, minimized);
        }
        finally
        {
            (DemoSystem.Window, DemoSystem.Delay, MainView.Doubt) = (null, 2, 18);
            v.Model.Session.StopWatching();
            await Settle(200);
        }
        Assert.False(v.Waiting);
    }, skin);

    [Fact]
    public Task Start_zeigt_auf_Wunsch_den_Launcher() => Run(async (v, _) =>
    {
        var minimized = 0;
        v.Minimize += () => minimized++;
        DemoSystem.Window = false;
        try
        {
            v.Launch(v.Model.Games.First(g => g.Store == "Steam"));
            await Settle();
            Choose(v, "Steam zeigen");
            Assert.False(v.Waiting);
            Assert.Equal(1, minimized);
            // Ungeduldiges Drücken bricht nichts ab, erst die Antwort auf die Rückfrage
            Choose(v, "Nicht mehr warten");
            Press(v, PadAction.Confirm);
            await Settle(300);
            Assert.NotEqual(SessionPhase.Idle, v.Model.Session.Phase);
            Choose(v, "Nicht mehr warten", "Nicht mehr warten");
            await Settle(300);
            Assert.Equal(SessionPhase.Idle, v.Model.Session.Phase);
            Assert.False(v.HasOverlay);
        }
        finally { DemoSystem.Window = null; }
    });
}
