using System.Text.RegularExpressions;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Gameview.Core;

namespace Gameview.UiTests;

/// <summary>Auf Englisch darf nirgends ein deutsches Wort stehen bleiben.</summary>
public sealed partial class UiTests
{
    [GeneratedRegex(@"[äöüÄÖÜß„]|\b(der|die|das|und|nicht|ist|kein|keine|ein|eine|mit|für|auf|von|zu|dein|deine|Spiel|Spiele|Uhr|noch|wird|oder|Std|Min|Tage|aus|bis|vor|nach|bei|neu|gerade)\b")]
    private static partial Regex German();

    private static List<string> StillGerman(MainView v) => v.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text ?? "")
        .Where(t => Lang.All.TryGetValue(t, out var en) && en != t || German().IsMatch(t)).Distinct().ToList();

    [Theory, MemberData(nameof(Skins))]
    public Task Auf_Englisch_steht_nirgends_Deutsch(string skin) => Run(async (v, w) =>
    {
        try
        {
            Lang.Use("en");
            v.Restyle();
            async Task Look(string where)
            {
                await Settle(40);
                Assert.True(StillGerman(v) is { Count: 0 }, $"{where}: {string.Join(" | ", StillGerman(v))}");
            }
            // Beispielspiele und Name stammen noch vom Start auf Deutsch
            var fresh = new AppModel(true);
            fresh.Store.Update(c => (c.Skin, c.LessMotion) = (skin, true));
            v = new MainView(fresh);
            w.Content = v;
            await Look("Start");
            Assert.Equal("Player 1", fresh.Config.ProfileName);
            v.Open(1);
            await Look("Bibliothek");
            v.Open(2);
            await Look("Leistung");
            v.Open(3);
            for (var i = 0; i < SettingsPage.Categories.Length; i++)
            {
                v.Nav.FocusKey("cat:" + i);
                await Look("Einstellungen " + i);
            }
            foreach (var (where, open) in new (string, Action)[]
            {
                ("Spielseite", () => v.ShowDetails(v.Model.Games[0])), ("Spielmenü", () => v.ShowGameMenu(v.Model.Games[0])), ("Löschen", () => v.AskRemove(v.Model.Games[0])),
                ("Freunde", v.ShowFriends), ("Suche", v.ShowSearch), ("Profil", v.ShowProfile), ("Profile", v.ShowProfiles), ("Speicherplatz", v.ShowStorage), ("Ordner", () => v.ShowFolders(v.Model.Games[0])),
                ("Bluetooth", v.ShowBluetooth), ("WLAN", v.ShowWifi), ("Menü", () => Press(v, PadAction.System)), ("Schnellmenü", v.ShowSession)
            })
            {
                open();
                await Look(where);
                for (var i = 0; i < 6 && v.HasOverlay; i++) { Press(v, PadAction.Back); await Settle(20); }
            }
        }
        finally { Lang.Use("de"); }
    }, skin);

    [Fact]
    public Task Sprache_wechselt_sofort_und_die_Auswahl_bleibt() => Run(async (v, w) =>
    {
        try
        {
            v.Open(3);
            await Settle();
            v.Nav.FocusKey("Sprache · Language");
            var seen = new List<bool>();
            for (var i = 0; i < 3; i++)
            {
                Press(v, PadAction.Confirm);
                await Settle();
                Assert.Equal("Sprache · Language", v.Nav.Current!.Key);
                Assert.Contains(Lang.English ? "Larger text" : "Größere Schrift", Texts(v));
                Assert.Equal(Lang.English ? "Player 1" : "Spieler 1", v.Model.Config.ProfileName);
                seen.Add(Lang.English);
            }
            Assert.Equal("auto", v.Model.Config.Language);
            Assert.NotEqual(seen[0], seen[1]);
        }
        finally { Lang.Use("de"); }
    });
}
