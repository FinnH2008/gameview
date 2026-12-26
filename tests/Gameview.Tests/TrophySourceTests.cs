using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Gameview.Core;
using Gameview.Core.Host;
using Gameview.Core.Library;
using Gameview.Core.Online;

namespace Gameview.Tests;

/// <summary>Trophäen von GOG, Epic und Xbox.</summary>
public sealed class TrophySourceTests : IDisposable
{
    private readonly TempDir _t = new();
    public void Dispose() => _t.Dispose();

    private static Game Make(string id, string folder) => new() { Id = id, Store = "x", Title = "Test", Launch = LaunchKind.Uri, LaunchTarget = "", Folders = [folder] };

    [Fact]
    public void Gog_wird_aus_der_Datenbank_von_Galaxy_gelesen()
    {
        Assert.True(Sqlite.Available);
        var folder = _t.Dir("Spiel");
        _t.File("Spiel/goggame-77.info", "{ \"clientId\": \"5022\", \"gameId\": \"77\", }");
        string Fill(string player, string name)
        {
            var file = Path.Combine(_t.Dir($"Galaxy/5022/Gameplay/{player}"), "gameplay.db");
            Sqlite.Write(file, "CREATE TABLE achievement (id INTEGER, key TEXT, name TEXT, description TEXT, visible_while_locked INTEGER, unlock_time TEXT, image_url_locked TEXT, image_url_unlocked TEXT, rarity REAL)");
            Sqlite.Write(file, $"INSERT INTO achievement VALUES (1,'eins','{name}','Größe zählt',1,'2026-05-14T10:00:00+0000','https://g/zu.jpg','https://g/auf.jpg',7.5), (2,'zwei','Zwei','',0,NULL,'file:///c:/x.jpg','',55), (3,'drei','Drei','',1,'0','','',0)");
            return file;
        }
        File.SetLastWriteTimeUtc(Fill("111", "Altes Konto"), DateTime.UtcNow.AddDays(-9));
        Fill("222", "Erster Schritt");

        var list = new GogTrophies(Path.Combine(_t.Root, "Galaxy")).Known(Make("gog:77", folder));

        Assert.Equal(["Erster Schritt", "Zwei", "Drei"], list.Select(t => t.Name));
        Assert.Equal((new DateTime(2026, 5, 14, 10, 0, 0, DateTimeKind.Utc), 7.5, "https://g/auf.jpg", "Größe zählt", true), (list[0].Unlocked, list[0].Percent, list[0].Icon, list[0].Text, list[0].Rare));
        Assert.True(list[1] is { Hidden: true, Unlocked: null, Icon: null, IconGray: null });
        Assert.True(list[2] is { Hidden: false, Unlocked: null, Percent: null });
    }

    [Fact]
    public void Gog_ohne_oder_mit_kaputter_Datenbank_bleibt_leer()
    {
        var gog = new GogTrophies(_t.Dir("Galaxy"));
        var folder = _t.Dir("Spiel");
        Assert.Empty(gog.Known(Make("gog:77", folder)));
        _t.File("Spiel/goggame-77.info", "{ \"clientId\": \"..\\\\..\" }"); // führt aus dem Ordner heraus
        Assert.Empty(gog.Known(Make("gog:77", folder)));
        _t.File("Spiel/goggame-77.info", "{ \"clientId\": 5022 }");
        _t.File("Galaxy/5022/Gameplay/1/gameplay.db", "keine Datenbank");
        Assert.Empty(gog.Known(Make("gog:77", folder)));
        Assert.False(new GogTrophies(null).Covers(Make("gog:77", folder)));
    }

    [Fact]
    public void Epic_Ausgabe_wird_gelesen()
    {
        const string text = """
            {"total_achievements": 3, "completed": [{"name": "A", "hidden": false, "xp": 50, "unlocked": true, "progress": 1.0, "unlock_date": "2026-01-02 03:04:05+00:00", "display_name": "Sieger", "description": "Gewinne", "icon_link": "https://e/a.png", "tier": {"name": "gold"}, "rarity": {"percent": 4.2}}],
             "in_progress": [{"name": "B", "unlocked": false, "display_name": "Halb", "description": "", "icon_link": null, "rarity": null}], "uninitiated": [], "hidden": [{"name": "C", "unlocked": false, "unlock_date": null, "display_name": "Geheim", "description": "…"}]}
            """;
        var list = EpicTrophies.Parse(text);
        Assert.Equal(["Sieger", "Halb", "Geheim"], list.Select(t => t.Name));
        Assert.Equal((new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc), 4.2, "https://e/a.png"), (list[0].Unlocked, list[0].Percent, list[0].Icon));
        Assert.Equal([false, false, true], list.Select(t => t.Hidden));
        Assert.Empty(EpicTrophies.Parse("[cli] INFO: No achievements found"));
    }

    [Fact]
    public void Letzter_Stand_bleibt_bis_zum_Abmelden()
    {
        var folder = Path.Combine(_t.Root, "erfolge");
        new TrophyCache(folder).Put("epic:A/../B", [new("a", "Sieger", "", false, null, null) { Unlocked = DateTime.UnixEpoch, Percent = 3 }]);
        Assert.Single(Directory.GetFiles(folder)); // bleibt im Ordner
        var later = new TrophyCache(folder);
        Assert.True(later.Fresher("epic:A/../B", TimeSpan.FromMinutes(1)));
        Assert.Equal(("Sieger", 3.0), (later.Of("epic:A/../B")[0].Name, later.Of("epic:A/../B")[0].Percent));
        later.Clear("epic:");
        Assert.Empty(later.Of("epic:A/../B"));
        Assert.Empty(Directory.GetFiles(folder));
    }

    /// <summary>Stellt Microsoft und Xbox nach.</summary>
    private sealed class Net(Func<string, string, HttpRequestMessage, (int, string)> answer) : HttpMessageHandler
    {
        public List<string> Asked { get; } = [];
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken cancel)
        {
            var body = r.Content is null ? "" : await r.Content.ReadAsStringAsync(cancel);
            Asked.Add(r.RequestUri!.Host + r.RequestUri.AbsolutePath);
            var (code, text) = answer(r.RequestUri.ToString(), body, r);
            return new HttpResponseMessage((HttpStatusCode)code) { Content = new StringContent(text, Encoding.UTF8, "application/json") };
        }
    }

    private const string App = "1234abcd-12ab-34cd-56ef-1234567890ab";

    [Fact]
    public async Task Xbox_Anmeldung_mit_Code_und_Erfolge()
    {
        var (waited, refresh, header) = (0, "", "");
        var net = new Net((url, body, r) =>
        {
            if (url.EndsWith("/devicecode")) return (200, "{\"user_code\":\"AB12CD\",\"device_code\":\"D\",\"verification_uri\":\"https://www.microsoft.com/link\",\"expires_in\":900,\"interval\":1}");
            if (url.EndsWith("/token") && body.Contains("device_code")) return waited++ == 0 ? (400, "{\"error\":\"authorization_pending\"}") : (200, "{\"access_token\":\"zugang\",\"refresh_token\":\"r1\",\"expires_in\":3600}");
            if (url.EndsWith("/token")) { refresh = body; return (200, "{\"access_token\":\"zugang2\",\"refresh_token\":\"r2\"}"); }
            if (url.Contains("user.auth")) { Assert.StartsWith("d=zugang", (string)JsonNode.Parse(body)!["Properties"]!["RpsTicket"]!); return (200, "{\"Token\":\"nutzer\"}"); }
            if (url.Contains("xsts.auth")) return (200, "{\"Token\":\"ausweis\",\"NotAfter\":\"2099-01-01T00:00:00Z\",\"DisplayClaims\":{\"xui\":[{\"gtg\":\"Spielerin\",\"xid\":\"99\",\"uhs\":\"h\"}]}}");
            header = r.Headers.GetValues("Authorization").Single();
            return url.Contains("continuationToken")
                ? (200, "{\"achievements\":[{\"id\":\"2\",\"name\":\"Zwei\",\"progressState\":\"NotStarted\",\"isSecret\":true,\"description\":\"verraten\",\"lockedDescription\":\"Geheim\",\"progression\":{\"timeUnlocked\":\"0001-01-01T00:00:00Z\"}}],\"pagingInfo\":{\"continuationToken\":null}}")
                : (200, "{\"achievements\":[{\"id\":\"1\",\"name\":\"Eins\",\"progressState\":\"Achieved\",\"isSecret\":false,\"description\":\"Geschafft\",\"progression\":{\"timeUnlocked\":\"2026-02-03T04:05:06Z\"},\"mediaAssets\":[{\"name\":\"a\",\"type\":\"Icon\",\"url\":\"https://x/1.png\"}],\"rarity\":{\"currentPercentage\":12.5}}],\"pagingInfo\":{\"continuationToken\":\"weiter\"}}");
        });
        var file = Path.Combine(_t.Root, "xbox.bin");
        var live = new XboxLive(file, net);
        var code = (await live.Begin(App))!;
        Assert.Equal(("AB12CD", "https://www.microsoft.com/link"), (code.Code, code.Page));
        Assert.False(live.SignedIn);
        Assert.True(await live.Finish(App, code with { Every = TimeSpan.FromMilliseconds(5) }, default));
        Assert.Equal("Spielerin", live.Name);

        var folder = _t.Dir("Spiel");
        _t.File("Spiel/MicrosoftGame.config", "<Game configVersion=\"1\"><TitleId>7B</TitleId></Game>");
        var game = Make("xbox:A_8wekyb3d8bbwe", folder);
        var source = new XboxTrophies(live, new TrophyCache(null));
        Assert.True(source.Covers(game));
        var list = await source.Fetch(game);
        Assert.Equal(("Eins", "Geschafft", 12.5, new DateTime(2026, 2, 3, 4, 5, 6, DateTimeKind.Utc)), (list[0].Name, list[0].Text, list[0].Percent, list[0].Unlocked));
        Assert.True(list[1] is { Text: "Geheim", Hidden: true, Unlocked: null });
        Assert.Equal("XBL3.0 x=h;ausweis", header);
        var asked = net.Asked.Count;
        Assert.Equal(2, (await source.Fetch(game)).Count);
        Assert.Equal(asked, net.Asked.Count); // nicht gleich noch einmal fragen

        // Beim nächsten Start reicht die abgelegte Anmeldung
        if (OperatingSystem.IsWindows()) Assert.DoesNotContain("r1", Encoding.UTF8.GetString(File.ReadAllBytes(file)));
        else Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(file));
        var next = new XboxLive(file, net);
        Assert.Equal("Spielerin", next.Name);
        Assert.Equal(2, (await next.Achievements(0x7B))!.Count);
        Assert.Contains("refresh_token=r1", refresh);
        next.SignOut();
        Assert.False(File.Exists(file));
        Assert.False(new XboxLive(file, net).SignedIn);
    }

    [Fact]
    public async Task Xbox_ohne_Netz_oder_abgelehnt()
    {
        Assert.Null(await new XboxLive(null, new Net((_, _, _) => (400, "{\"error\":\"unauthorized_client\"}"))).Begin(App));
        Assert.Null(await new XboxLive(null, new Net((_, _, _) => (502, "<html>"))).Begin(App));
        var live = new XboxLive(null, new Net((_, _, _) => (400, "{\"error\":\"expired_token\"}")));
        Assert.False(await live.Finish(App, new("A", "https://x", "D", TimeSpan.Zero, DateTime.UtcNow.AddMinutes(1)), default));
        Assert.Null(await live.Achievements(1));
        Assert.True(XboxLive.IsApp(App));
        Assert.False(XboxLive.IsApp("123"));
    }

    [Fact]
    public void Verschluesselte_Ablage_kommt_unveraendert_zurueck()
    {
        var file = Path.Combine(_t.Root, "neu", "geheim.bin");
        Vault.Save(file, [1, 2, 3, 250]);
        Assert.Equal([1, 2, 3, 250], Vault.Load(file)!);
        Assert.Null(Vault.Load(file + "x"));
    }
}
