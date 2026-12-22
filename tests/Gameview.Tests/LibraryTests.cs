using System.Text;
using System.Text.Json;
using Gameview.Core;
using Gameview.Core.Library;

namespace Gameview.Tests;

public sealed class LibraryTests : IDisposable
{
    private readonly TempDir _t = new();
    private readonly FakeRegistry _r = new();
    public void Dispose() => _t.Dispose();

    private static string Q(string path) => path.Replace("\\", "\\\\");
    private static string Manifest(int id, string name, int flags = 4) =>
        $"\"AppState\"\n{{\n\t\"appid\"\t\t\"{id}\"\n\t\"name\"\t\t\"{name}\"\n\t\"StateFlags\"\t\t\"{flags}\"\n\t\"installdir\"\t\t\"{name}\"\n}}\n";

    [Fact]
    public void Vdf_liest_Verschachtelung_Escapes_und_Kommentare()
    {
        var v = Vdf.Parse("// Kommentar\n\"a\" { \"b\" \"C:\\\\Spiele \\\"x\\\"\" \"k\" \"{\" c { d 1 } }");
        Assert.Equal("C:\\Spiele \"x\"", v["a"]!.Text("b"));
        Assert.Equal("{", v["a"]!.Text("k"));
        Assert.Equal("1", v["A"]!["c"]!.Text("d"));
    }

    [Theory]
    [InlineData("\"a\" {")]
    [InlineData("\"a\"")]
    [InlineData("\"a\" \"abc")]
    [InlineData("}}}{{{\"")]
    public void Vdf_uebersteht_kaputte_Dateien(string text) => Vdf.Parse(text);

    [Fact]
    public void Steam_findet_alle_Bibliotheken_und_ueberspringt_Werkzeuge()
    {
        var steam = _t.Dir("Steam");
        var second = _t.Dir("D");
        _r.Set(@"HKCU\Software\Valve\Steam", "SteamPath", steam);
        _t.File("Steam/steamapps/libraryfolders.vdf", $"\"libraryfolders\" {{ \"0\" {{ \"path\" \"{Q(steam)}\" }} \"1\" {{ \"path\" \"{Q(second)}\" }} }}");
        _t.File("Steam/steamapps/appmanifest_10.acf", Manifest(10, "Käfer & Co"));
        _t.File("Steam/steamapps/appmanifest_228980.acf", Manifest(228980, "Steamworks Common Redistributables"));
        _t.File("Steam/steamapps/appmanifest_11.acf", Manifest(11, "Lädt noch", 1026));
        _t.File("Steam/steamapps/appmanifest_12.acf", "Müll");
        _t.File("D/steamapps/appmanifest_20.acf", Manifest(20, "Zwei"));
        var cover = _t.File("Steam/appcache/librarycache/10/abc123/library_600x900.jpg");
        _t.File("Steam/userdata/1/config/localconfig.vdf",
            "\"UserLocalConfigStore\" { \"Software\" { \"Valve\" { \"Steam\" { \"apps\" { \"10\" { \"LastPlayed\" \"1700000000\" \"Playtime\" \"90\" } } } } } }");

        var games = new SteamScanner(_r).Scan().ToList();

        Assert.Equal(["steam:10", "steam:20"], games.Select(g => g.Id).Order());
        var g = games.Single(x => x.Id == "steam:10");
        Assert.Equal("Käfer & Co", g.Title);
        Assert.Equal(cover, g.Cover);
        Assert.StartsWith("https://", g.Hero);
        Assert.Equal(5400, g.PlaySeconds);
        Assert.Equal(2023, g.LastPlayed!.Value.Year);
        Assert.Equal(Path.Combine(second, "steamapps", "common", "Zwei"), games.Single(x => x.Id == "steam:20").Folders[0]);
    }

    [Fact]
    public void Epic_liest_Spiele_mit_Bildern_ohne_Zusatzinhalte()
    {
        var dir = _t.Dir("spiel");
        void Item(string name, object o) => _t.File($"Epic/EpicGamesLauncher/Data/Manifests/{name}.item", JsonSerializer.Serialize(o));
        Item("a", new { AppName = "App", MainGameAppName = "App", DisplayName = "Mein Spiel", CatalogNamespace = "ns", CatalogItemId = "it", InstallLocation = dir, LaunchExecutable = "g.exe", AppCategories = new[] { "public", "games" } });
        Item("dlc", new { AppName = "Dlc", MainGameAppName = "App", DisplayName = "DLC", InstallLocation = dir });
        Item("ue", new { AppName = "UE", DisplayName = "Engine", InstallLocation = dir, AppCategories = new[] { "engines" } });
        Item("weg", new { AppName = "Weg", DisplayName = "Gelöscht", InstallLocation = Path.Combine(dir, "nix") });
        var cat = JsonSerializer.Serialize(new[] { new { id = "it", keyImages = new[] { new { type = "DieselGameBoxTall", url = "https://x/tall.jpg" } } } });
        _t.File("Epic/EpicGamesLauncher/Data/Catalog/catcache.bin", Convert.ToBase64String(Encoding.UTF8.GetBytes(cat)));

        var g = Assert.Single(new EpicScanner(Path.Combine(_t.Root, "Epic")).Scan());
        Assert.Equal("Mein Spiel", g.Title);
        Assert.Equal("com.epicgames.launcher://apps/ns%3Ait%3AApp?action=launch&silent=true", g.LaunchTarget);
        Assert.Equal("https://x/tall.jpg", g.Cover);
        Assert.Null(g.Hero);
    }

    [Fact]
    public void Gog_Ubisoft_EA_BattleNet()
    {
        var exe = _t.File("gog/game.exe");
        const string gog = @"HKLM\SOFTWARE\WOW6432Node\GOG.com\Games";
        _r.Set($@"{gog}\1", "exe", exe); _r.Set($@"{gog}\1", "gameName", "Gog Spiel");
        _r.Set($@"{gog}\2", "exe", exe); _r.Set($@"{gog}\2", "dependsOn", "1");
        Assert.Equal("Gog Spiel", Assert.Single(new GogScanner(_r).Scan()).Title);

        _r.Set(@"HKLM\SOFTWARE\WOW6432Node\Ubisoft\Launcher\Installs\720", "InstallDir", _t.Dir("Anno") + "/");
        var ubi = Assert.Single(new UbisoftScanner(_r).Scan());
        Assert.Equal(("Anno", "uplay://launch/720/0"), (ubi.Title, ubi.LaunchTarget));

        var ea = _t.File("ea/bin.exe"); _t.File("ea/groesser.exe", "xxxxxxxxxxxxxx");
        _t.File("ea/__Installer/installerdata.xml", "<DiPManifest><runtime><launcher><filePath>[HKEY_LOCAL_MACHINE\\SOFTWARE\\EA\\Install Dir]bin.exe</filePath></launcher></runtime></DiPManifest>");
        _r.Set(@"HKLM\SOFTWARE\WOW6432Node\EA Games\Rennen", "Install Dir", Path.Combine(_t.Root, "ea"));
        Assert.Equal(ea, Assert.Single(new EaScanner(_r).Scan()).LaunchTarget);

        const string un = @"HKLM\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall";
        _t.File("bnet/Battle.net.exe"); _t.File("ow/Overwatch.exe");
        _r.Set($@"{un}\Battle.net", "InstallLocation", Path.Combine(_t.Root, "bnet"));
        _r.Set($@"{un}\Overwatch", "InstallLocation", Path.Combine(_t.Root, "ow"));
        _r.Set($@"{un}\Overwatch", "UninstallString", "\"C:\\ProgramData\\Battle.net\\Agent\\Blizzard Uninstaller.exe\" --lang=deDE --uid=prometheus --displayname=\"Overwatch\"");
        Assert.Equal("--exec=\"launch Pro\"", Assert.Single(new BattleNetScanner(_r).Scan()).LaunchArgs);
    }

    [Fact]
    public void Xbox_nur_Pakete_mit_Spielkonfiguration()
    {
        const string root = @"HKCU\Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\Repository\Packages";
        _t.File("x/MicrosoftGame.config", "<Game><ShellVisuals DefaultDisplayName=\"Blockwelt\" Square480x480Logo=\"l.png\"/></Game>");
        _t.File("x/AppxManifest.xml", "<Package xmlns=\"http://schemas.microsoft.com/appx/manifest/foundation/windows10\"><Applications><Application Id=\"Game\"/></Applications></Package>");
        var logo = _t.File("x/l.png");
        _r.Set($@"{root}\Firma.Block_1.0.0.0_x64__abc123", "PackageRootFolder", Path.Combine(_t.Root, "x"));
        _r.Set($@"{root}\Firma.Rechner_1.0.0.0_x64__abc123", "PackageRootFolder", _t.Dir("y"));
        var g = Assert.Single(new XboxScanner(_r).Scan());
        Assert.Equal(("Blockwelt", "Firma.Block_abc123!Game", logo), (g.Title, g.LaunchTarget, g.Cover));
    }

    private sealed class Broken : IStoreScanner { public string Store => "Kaputt"; public IEnumerable<Game> Scan() => throw new IOException("weg"); }
    private sealed class Fixed(params Game[] g) : IStoreScanner { public string Store => "Fest"; public IEnumerable<Game> Scan() => g; }

    [Fact]
    public void Bibliothek_entfernt_Doppelte_und_ueberlebt_Fehler()
    {
        Game G(string id, string folder) => new() { Id = id, Store = "s", Title = id, Launch = LaunchKind.Uri, LaunchTarget = "", Folders = [folder] };
        var c = new Config { Favorites = ["a"], Stats = { ["a"] = new GameStats { Seconds = 5 } } };
        var r = GameLibrary.Scan([new Broken(), new Fixed(G("a", @"C:\S\A"), G("b", "c:/s/a/"), G("c", @"C:\S\C"))], c);
        Assert.Equal(["a", "c"], r.Games.Select(g => g.Id));
        Assert.True(r.Games[0].Favorite);
        Assert.Equal(5, r.Games[0].PlaySeconds);
        Assert.Contains("Kaputt", Assert.Single(r.Errors));
    }

    [Fact]
    public void Bilder_werden_kopiert_und_nur_die_Kopie_geloescht()
    {
        var own = _t.Dir("eigene");
        var a = _t.File("bilder/a.JPG"); _t.File("bilder/text.txt"); var b = _t.File("bilder/unter/b.png");
        File.SetLastWriteTimeUtc(a, DateTime.UtcNow.AddDays(-1));
        Assert.Equal([b, a], Pictures.Recent([Path.Combine(_t.Root, "bilder"), Path.Combine(_t.Root, "fehlt")], 10));
        var copy = Pictures.Import(a, own);
        Assert.EndsWith(".jpg", copy);
        Pictures.DeleteCopy(a, own);
        Pictures.DeleteCopy(copy, own);
        Assert.True(File.Exists(a));
        Assert.False(File.Exists(copy));
    }
}
