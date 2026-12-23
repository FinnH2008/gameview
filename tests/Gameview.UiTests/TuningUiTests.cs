using Gameview.Core.Compat;
using Gameview.Core.Host;

namespace Gameview.UiTests;

public sealed partial class UiTests
{
    [Theory, MemberData(nameof(Skins))]
    public Task Leistung_einstellen_und_Messungen_vergleichen(string skin) => Run(async (v, w) =>
    {
        var game = v.Model.Visible.First(g => g.Id == "demo:0");
        v.Model.TuneKindOverride = _ => TuneKind.Proton;
        v.Model.HasMeter = true;
        v.Model.ChangeTuning(game, t => t.Measured =
        [
            new() { Key = "standard", Fps = 48, Low = 34, Seconds = 900 },
            new() { Key = "fsr-limit60", Fps = 59, Low = 52, Seconds = 1200 }
        ]);
        v.ShowDetails(game);
        await Settle();
        Choose(v, "tune");
        await Settle();
        Assert.Contains(Texts(v), t => t.Contains("FSR + 60er-Limit: 59 Bilder/s") && t.Contains("✓"));
        await Shot(w, skin + "-leistung");
        Choose(v, "limit", "limit", "fsr");
        Assert.Equal(40, v.Model.TuningOf(game).FrameLimit);
        Assert.True(v.Model.TuningOf(game).Upscaling);
        Assert.Equal("fsr", v.Nav.Current!.Key);
        Press(v, PadAction.Back, PadAction.Back);
        Assert.False(v.HasOverlay);
    }, skin);

    [Fact]
    public Task Start_Doktor_probiert_nach_einem_Absturz_etwas_anderes() => Run(async (v, w) =>
    {
        var game = v.Model.Visible.First(g => g.Id == "demo:0");
        v.Model.TuneKindOverride = _ => TuneKind.Proton;
        v.AfterPlaying(game, SessionEnd.NotDetected);
        await Settle();
        Assert.Contains(Texts(v), t => t.Contains("Ohne schnelle Synchronisation"));
        await Shot(w, "start-doktor");
        Press(v, PadAction.Confirm);
        Assert.Equal(1, v.Model.TuningOf(game).Recipe);
        Assert.False(v.HasOverlay);
    });
}
