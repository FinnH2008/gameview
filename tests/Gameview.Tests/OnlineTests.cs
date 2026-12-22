using Gameview.Core;
using Gameview.Core.Online;

namespace Gameview.Tests;

public sealed class OnlineTests : IDisposable
{
    private readonly TempDir _t = new();
    public void Dispose() => _t.Dispose();

    private static Game G(string id, string title, string? folder = null) =>
        new() { Id = id, Store = "s", Title = title, Launch = LaunchKind.Uri, LaunchTarget = "", Folders = folder is null ? [] : [folder] };

    [Theory]
    [InlineData("The Witcher® 3: Wild Hunt", "the witcher 3 wild hunt")]
    [InlineData("Assassin's Creed™ Odyssey", "assassins creed odyssey")]
    [InlineData("Skyrim - Game of the Year Edition", "skyrim")]
    [InlineData("Gold", "gold")]
    [InlineData("Atm", "atm")]
    public void Titel_werden_vergleichbar(string title, string expected) => Assert.Equal(expected, GameInfoService.Normalize(title));

    private const string Search = """{"total":2,"items":[{"type":"app","name":"Hades II","id":2},{"type":"app","name":"Hades","id":1145360}]}""";
    [Fact]
    public void Umbenannte_Neuauflagen_zaehlen_Nachfolger_nicht()
    {
        const string json = """{"items":[{"name":"Hexer 3 — Remastered Soundtrack","id":1},{"name":"Hexer 3 — Remastered","id":2},{"name":"Auto V Enhanced","id":3}]}""";
        Assert.Equal(2u, GameInfoService.MatchSearch(json, "Hexer 3"));
        Assert.Equal(3u, GameInfoService.MatchSearch(json, "Auto V"));
        Assert.Null(GameInfoService.MatchSearch(json, "Auto"));
    }

    private const string Assets = """{"response":{"store_items":[{"assets":{"asset_url_format":"steam/apps/1145360/${FILENAME}?t=5","library_capsule":"abc/library_600x900.jpg","library_hero":"library_hero.jpg"}}]}}""";
    private const string Details = """{"1145360":{"success":true,"data":{"short_description":"Trotze dem Gott &amp; Co","screenshots":[{"path_full":"https://x/shot.jpg"}]}}}""";

    [Fact]
    public async Task Bilder_eines_fremden_Launchers_kommen_aus_dem_Steam_Shop()
    {
        var calls = new List<string>();
        Task<string?> Fetch(string url) { calls.Add(url); return Task.FromResult<string?>(url.Contains("storesearch") ? Search : url.Contains("GetItems") ? Assets : Details); }
        var file = Path.Combine(_t.Root, "i", "info.json");
        var service = new GameInfoService(file, Fetch);
        var g = G("epic:x", "Hades™");
        Assert.True(await service.LoadArt(g));
        Assert.Equal("https://shared.akamai.steamstatic.com/store_item_assets/steam/apps/1145360/abc/library_600x900.jpg?t=5", g.CoverImage);
        Assert.EndsWith("library_hero.jpg?t=5", g.HeroImage);
        Assert.Equal("Trotze dem Gott & Co", service.Get(g)!.Description);
        Assert.False(new GameInfoService(file, Fetch).NeedsArt(g));
        Assert.Equal(3, calls.Count);
    }

    [Fact]
    public async Task Kein_falsches_Cover_und_offline_wird_nicht_als_fehlend_gemerkt()
    {
        var g = G("epic:x", "Hades Classic");
        var service = new GameInfoService(null, _ => Task.FromResult<string?>(Search));
        Assert.False(await service.LoadArt(g));
        Assert.Null(g.CoverImage);
        Assert.False(service.NeedsArt(g));
        service = new GameInfoService(null, _ => Task.FromResult<string?>(null));
        Assert.False(await service.LoadArt(g));
        Assert.True(service.NeedsArt(g));
        service = new GameInfoService(null, _ => Task.FromResult<string?>("<html>Fehler</html>"));
        Assert.False(await service.LoadArt(g));
    }

    [Theory]
    [InlineData(@"C:\Users\Max", null), InlineData(@"C:\Users\Max\Downloads", null), InlineData(@"C:\", null)]
    [InlineData(@"C:\Users\Max\Games\Hades", "Hades"), InlineData(@"D:\Spiele\Hades\", "Hades")]
    public void Persoenliche_Ordnernamen_bleiben_auf_dem_PC(string path, string? expected) => Assert.Equal(expected, GameInfoService.FolderTitle(path));

    private static string Song(string album, string track, int number = 1) =>
        $$"""{"previewUrl":"https://a/{{number}}-{{track.Replace(' ', '_')}}.m4a","trackName":"{{track}}","collectionName":"{{album}}","trackNumber":{{number}},"trackViewUrl":"https://music.apple.com/x"}""";
    private static string Songs(params string[] s) => $$"""{"results":[{{string.Join(",", s)}}]}""";

    [Fact]
    public void Musik_nimmt_das_Titelthema_des_richtigen_Spiels()
    {
        var json = Songs(Song("Hades II (Original Soundtrack)", "Main Theme"), Song("Hades (Original Motion Picture Soundtrack)", "Main Theme", 2),
            Song("Piano Covers: Hades Soundtrack", "Main Theme", 3), Song("Hades: Original Soundtrack", "No Escape", 4), Song("Hades: Original Soundtrack", "Hades Theme", 9));
        Assert.Equal("Hades Theme", GameInfoService.MatchMusic(json, "Hades")!.Value.Title);
        // Das Hauptspiel geht vor, auch wenn der Nachfolger genauso anfängt und ein "Theme" hat
        Assert.Equal("Dirtmouth", GameInfoService.MatchMusic(Songs(Song("Hollow Knight: Silksong (Original Soundtrack)", "Silksong Theme"), Song("Hollow Knight (Original Soundtrack)", "Dirtmouth", 2)), "Hollow Knight")!.Value.Title);
        Assert.Null(GameInfoService.MatchMusic(json, "Hade"));
        Assert.Null(GameInfoService.MatchMusic(Songs(), "Hades"));
    }

    [Fact]
    public async Task Musik_aus_dem_Spielordner_geht_vor()
    {
        var big = new string('x', 500_000);
        _t.File("g/sound/menu_click.ogg"); _t.File("g/music/battle.ogg", big); _t.File("g/music/menu.ogg", big);
        var theme = _t.File("g/music/Main_Theme.ogg", big);
        var service = new GameInfoService(null, _ => throw new InvalidOperationException("darf nicht ins Netz"));
        var g = G("x", "Spiel", Path.Combine(_t.Root, "g"));
        Assert.Equal(theme, await service.LoadMusic(g, true));
        Assert.Equal(theme, await service.LoadMusic(g, false));
        var asked = 0;
        service = new GameInfoService(null, _ => { asked++; return Task.FromResult<string?>(Songs(Song("Spiel (OST)", "Intro"))); });
        Assert.Null(await service.LoadMusic(G("y", "Spiel"), false));
        Assert.StartsWith("https://", await service.LoadMusic(G("y", "Spiel"), true));
        await service.LoadMusic(G("y", "Spiel"), true);
        Assert.Equal(1, asked);
    }

    private const ulong Base = 76561197960265728;
    private static string Profile(string name, string state, string extra = "", string privacy = "public") =>
        $"<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><profile><steamID><![CDATA[{name}]]></steamID><onlineState>{state}</onlineState><privacyState>{privacy}</privacyState><avatarFull><![CDATA[https://a/b.jpg]]></avatarFull>{extra}</profile>";

    private static readonly string Page = $"""
        <div class="selectable friend_block_v2 persona in-game  "
            data-steamid="{Base + 77}" data-search="tom">
            <div class="player_avatar in-game"><img src="https://a/b_medium.jpg"></div>
            <div class="friend_block_content">Tom &amp; Co<br><span class="friend_small_text"><span class="friend_game_link">Path of Exile 2</span> </span></div>
        </div><div class="selectable friend_block_v2 persona online  "
            data-steamid="{Base + 78}"><div class="friend_block_content"><span class="nickname">Caro</span><br></div></div>
        """;

    private string Steam()
    {
        _t.File("s/config/loginusers.vdf", $"\"users\" {{ \"{Base + 1}\" {{ \"MostRecent\" \"0\" }} \"{Base + 5}\" {{ \"MostRecent\" \"1\" }} }}");
        _t.File("s/userdata/5/config/localconfig.vdf", "\"UserLocalConfigStore\" { \"friends\" { \"PersonaName\" \"ich\" \"5\" { \"name\" \"ich\" } \"10\" { \"name\" \"Berta\" } \"11\" { \"name\" \"Anton\" } \"12\" { \"name\" \"Gruppe\" \"tag\" \"GRP\" } } }");
        return Path.Combine(_t.Root, "s");
    }

    [Fact]
    public async Task Freunde_mit_Status_auch_bei_verborgener_Liste()
    {
        var f = new SteamFriends(Steam(), url => Task.FromResult<string?>(
            url.Contains("/friends/") ? "<html>privat</html>"
            : url.Contains($"{Base + 10}") ? Profile("Berta neu", "in-game", "<stateMessage><![CDATA[In-Game<br/>Tom &amp; Co]]></stateMessage>")
            : Profile("Anton", "offline", privacy: "private")));
        Assert.Equal(FriendsResult.Ok, await f.Refresh());
        Assert.Equal(["Berta neu", "Anton"], f.List.Select(x => x.Name));
        Assert.Equal((FriendState.InGame, "Tom & Co"), (f.List[0].State, f.List[0].Game));
        Assert.Equal(FriendState.Unknown, f.List[1].State);
    }

    [Fact]
    public async Task Freunde_oeffentliche_Liste_offline_und_ohne_Steam()
    {
        var online = true;
        var f = new SteamFriends(Steam(), url => Task.FromResult<string?>(!online ? null
            : url.Contains("/friends/") ? Page : null));
        await f.Refresh();
        Assert.Equal(["Tom & Co", "Caro"], f.List.Select(x => x.Name));
        Assert.Equal(new Friend(Base + 77, "Tom & Co") { State = FriendState.InGame, Game = "Path of Exile 2", Avatar = "https://a/b_full.jpg" }, f.List[0]);
        online = false;
        Assert.Equal(FriendsResult.Offline, await f.Refresh());
        Assert.Equal(FriendState.Online, f.List[1].State); // alter Stand bleibt
        Assert.Equal(FriendsResult.NoSteam, await new SteamFriends(null).Refresh());
    }

    // ---- Nicht installierte Steam-Spiele ----

    [Fact]
    public async Task Steam_Bibliothek_zeigt_nur_echte_nicht_installierte_Spiele()
    {
        _t.File("steam/userdata/1/config/localconfig.vdf", """" "UserLocalConfigStore" { "Software" { "Valve" { "Steam" { "apps" { "10" { "Playtime" "120" "LastPlayed" "1700000000" } "20" { "Playtime" "5" } } } } } }"""");
        _t.File("steam/appcache/librarycache/30/abc/library_600x900.jpg");
        _t.File("steam/appcache/librarycache/40_library_hero.jpg");
        var calls = 0; var online = false;
        Task<string?> Fetch(string url)
        {
            calls++;
            return Task.FromResult<string?>(!online ? null : """{"response":{"store_items":[{"id":10,"success":1,"type":0,"name":"Zehn"},{"id":20,"success":1,"type":0,"name":"Zwanzig"},{"id":30,"success":1,"type":11,"name":"Dreißig Soundtrack"},{"id":40,"success":15,"name":""}]}}""");
        }
        var file = Path.Combine(_t.Root, "bib.json");
        var root = Path.Combine(_t.Root, "steam");
        Assert.Empty(await new SteamLibrary(root, file, Fetch).NotInstalled([], true)); // offline: nichts merken
        online = true;
        var game = Assert.Single(await new SteamLibrary(root, file, Fetch).NotInstalled([G("steam:20", "Zwanzig")], true));
        Assert.Equal(("steam:10", "Zehn", "steam://install/10", 7200L, false), (game.Id, game.Title, game.LaunchTarget, game.PlaySeconds, game.Installed));
        var before = calls;
        Assert.Equal(2, (await new SteamLibrary(root, file, Fetch).NotInstalled([], true)).Count);
        Assert.Equal(before, calls); // gemerkt
        Assert.Empty(await new SteamLibrary(null, null, Fetch).NotInstalled([], true));
    }

    [Fact]
    public void Steam_Downloads_mit_Fortschritt()
    {
        _t.File("steam/steamapps/appmanifest_10.acf", """" "AppState" { "appid" "10" "StateFlags" "1026" "BytesToDownload" "200" "BytesDownloaded" "50" }"""");
        _t.File("steam/steamapps/appmanifest_20.acf", """" "AppState" { "appid" "20" "StateFlags" "4" }"""");
        Assert.Equal([KeyValuePair.Create(10u, 25)], Gameview.Core.Library.SteamScanner.Downloads(Path.Combine(_t.Root, "steam")));
    }

    // ---- Updates ----

    private static string Release(string tag, string hash, string name = "Gameview.exe", string host = "https://github.com/FinnH2008/gameview/releases/download/x/Gameview.exe") =>
        $$$"""{"tag_name":"{{{tag}}}","body":"Neu","assets":[{"name":"{{{name}}}","browser_download_url":"{{{host}}}","digest":"sha256:{{{hash}}}"}]}""";

    [Fact]
    public void Update_nur_bei_neuerer_Version_mit_Pruefsumme_aus_dem_eigenen_Repository()
    {
        var now = new Version(0, 2, 0, 0);
        Assert.Equal(new Version(0, 3, 0), Updater.Read(Release("v0.3.0", "aa"), now)!.Version);
        Assert.Null(Updater.Read(Release("v0.2.0", "aa"), now));
        Assert.Null(Updater.Read(Release("v0.1.9", "aa"), now));
        Assert.Null(Updater.Read(Release("v0.3.0", "aa", "anderes.exe"), now));
        Assert.Null(Updater.Read(Release("v0.3.0", "aa", host: "https://boese.example/Gameview.exe"), now));
        Assert.Null(Updater.Read("""{"tag_name":"v0.3.0","assets":[{"name":"Gameview.exe","browser_download_url":"https://github.com/FinnH2008/gameview/x"}]}""", now));
        Assert.Null(Updater.Read("kaputt", now));
    }

    [Fact]
    public async Task Update_tauscht_die_Datei_und_laesst_sie_bei_falscher_Pruefsumme_in_Ruhe()
    {
        var exe = _t.File("app/Gameview.exe", "alt");
        var bytes = "neu"u8.ToArray();
        var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes)).ToLowerInvariant();
        var updater = new Updater(exe, new Version(0, 2, 0), _ => Task.FromResult<string?>(Release("v0.3.0", hash)));
        var (reached, update) = await updater.Check();
        Assert.True(reached);
        Task<Stream> Open(string _) => Task.FromResult<Stream>(new MemoryStream(bytes));
        await Assert.ThrowsAsync<IOException>(() => updater.Install(update! with { Sha256 = "00" }, Open));
        Assert.Equal("alt", File.ReadAllText(exe));
        await updater.Install(update!, Open);
        Assert.Equal("neu", File.ReadAllText(exe));
        updater.CleanUp();
        Assert.Equal([exe], Directory.GetFiles(Path.GetDirectoryName(exe)!));
        Assert.Equal((false, null), await new Updater(exe, new Version(0, 2), _ => Task.FromResult<string?>(null)).Check());
    }
}
