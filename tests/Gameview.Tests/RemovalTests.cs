using Gameview.Core;
using Gameview.Core.Library;

namespace Gameview.Tests;

/// <summary>Deinstallieren und Speicherplatz.</summary>
public sealed class RemovalTests : IDisposable
{
    private readonly TempDir _t = new();
    private readonly FakeRegistry _r = new();
    public void Dispose() => _t.Dispose();

    private static Game Make(string id, string store, string? folder = null) =>
        new() { Id = id, Store = store, Title = "Test", Launch = LaunchKind.Uri, LaunchTarget = "", Folders = folder is null ? [] : [folder] };

    [Fact]
    public void Jeder_Launcher_loescht_auf_seine_Art()
    {
        const string list = @"HKLM\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall";
        _r.Set($@"{list}\77_is1", "UninstallString", "\"C:\\Gog\\Zwei\\unins000.exe\"");
        _r.Set($@"{list}\Diablo IV", "InstallLocation", @"D:\Spiele\Diablo IV\");
        _r.Set($@"{list}\Diablo IV", "UninstallString", "\"C:\\ProgramData\\Battle.net\\Agent\\Blizzard Uninstaller.exe\" --lang=deDE --uid=fenris --displayname=\"Diablo IV\"");

        Assert.Equal(new Removal(RemovalKind.Url, "steam://uninstall/42"), Removal.For(Make("steam:42", "Steam"), _r));
        Assert.Equal(new Removal(RemovalKind.Url, "uplay://uninstall/720"), Removal.For(Make("ubisoft:720", "Ubisoft Connect"), _r));
        Assert.Equal(new Removal(RemovalKind.StoreApp, "Microsoft.Forza_8wekyb3d8bbwe"), Removal.For(Make("xbox:Microsoft.Forza_8wekyb3d8bbwe", "Xbox"), _r));
        Assert.Equal(RemovalKind.Launcher, Removal.For(Make("epic:Fortnite", "Epic Games"), _r).Kind);
        Assert.Equal(new Removal(RemovalKind.Program, @"C:\Gog\Zwei\unins000.exe"), Removal.For(Make("gog:77", "GOG"), _r));
        var blizzard = Removal.For(Make("battlenet:fenris", "Battle.net", @"d:\spiele\Diablo IV"), _r);
        Assert.Equal(@"C:\ProgramData\Battle.net\Agent\Blizzard Uninstaller.exe", blizzard.Target);
        Assert.Equal("--lang=deDE --uid=fenris --displayname=\"Diablo IV\"", blizzard.Arguments);
    }

    [Theory]
    [InlineData("ea:FIFA", "EA App")] // kein Eintrag in Windows
    [InlineData("manual:1", "Eigene")]
    [InlineData("steam:1; format c:", "Steam")] // keine Nummer
    [InlineData("xbox:Forza_8wekyb3d8bbwe'; Remove-Item", "Xbox")] // landet sonst in einem Befehl
    [InlineData("demo:1", "Steam")]
    public void Ohne_sicheren_Weg_wird_nichts_angeboten(string id, string store) =>
        Assert.Equal(Removal.None, Removal.For(Make(id, store, @"C:\Spiele\X"), _r));

    [Theory]
    [InlineData("\"C:\\A B\\u.exe\" /S x", "C:\\A B\\u.exe", "/S x")]
    [InlineData("C:\\Program Files (x86)\\EA\\Cleanup.exe uninstall_game -autologging", "C:\\Program Files (x86)\\EA\\Cleanup.exe", "uninstall_game -autologging")]
    [InlineData("MsiExec.exe /I{1234-5}", "MsiExec.exe", "/X{1234-5}")] // „/I“ würde neu einrichten
    [InlineData("C:\\a.exe", "C:\\a.exe", "")]
    public void Befehle_aus_der_Registry_werden_zerlegt(string command, string file, string args) =>
        Assert.Equal(new Removal(RemovalKind.Program, file, args), Removal.Parse(command));

    [Theory, InlineData(null), InlineData(""), InlineData("\"C:\\offen.exe"), InlineData("rundll32 irgendwas"), InlineData("\"C:\\skript.bat\" x")]
    public void Unklare_Befehle_werden_nicht_ausgefuehrt(string? command) => Assert.Null(Removal.Parse(command));

    [Fact]
    public void Groesse_kommt_vom_Launcher_oder_wird_gemessen()
    {
        var steam = _t.Dir("Steam");
        _r.Set(@"HKCU\Software\Valve\Steam", "SteamPath", steam);
        _t.File("Steam/steamapps/appmanifest_10.acf", "\"AppState\" { \"appid\" \"10\" \"name\" \"Eins\" \"StateFlags\" \"4\" \"installdir\" \"Eins\" \"SizeOnDisk\" \"73400320000\" }");
        _t.File("Epic/EpicGamesLauncher/Data/Manifests/a.item", "{\"AppName\":\"Drei\",\"DisplayName\":\"Drei\",\"InstallSize\":5368709120,\"InstallLocation\":\"" + _t.Dir("Drei").Replace("\\", "\\\\") + "\"}");
        Assert.Equal(73400320000, new SteamScanner(_r).Scan().Single().Size);
        Assert.Equal(5368709120, new EpicScanner(_t.Dir("Epic")).Scan().Single().Size);

        _t.File("Gog/a.bin", new string('x', 3000));
        _t.File("Gog/tief/unten/b.bin", new string('x', 500));
        var folder = _t.Dir("Gog");
        Assert.Equal(3500, DiskSpace.FolderSize(folder));
        if (!OperatingSystem.IsWindows())
        {
            Directory.CreateSymbolicLink(Path.Combine(folder, "tief", "kreis"), folder); // zeigt auf sich selbst
            Assert.Equal(3500, DiskSpace.FolderSize(folder));
        }
        Assert.Equal(0, DiskSpace.FolderSize(Path.Combine(folder, "gibt es nicht")));
    }

    [Fact]
    public void Laufwerke_werden_erkannt()
    {
        Assert.Equal("/mnt/spiele", DiskSpace.RootOf("/mnt/spiele/steam/x", ["/", "/mnt/spiele", "/mnt/sp"]));
        Assert.Equal("/", DiskSpace.RootOf("/mnt/spiele2/x", ["/", "/mnt/spiele"]));
        Assert.Equal(@"D:\", DiskSpace.RootOf(@"D:\Spiele\x", [@"C:\", @"D:\"]));
        Assert.Null(DiskSpace.RootOf(@"Z:\x", [@"C:\"]));
        var disk = Assert.Single(DiskSpace.Of([Make("gog:1", "GOG", _t.Dir("a")), Make("gog:2", "GOG", _t.Dir("b"))]));
        Assert.True(disk.Free > 0 && disk.Total >= disk.Free);
    }

    [Fact]
    public void Geloeschte_Spiele_werden_bemerkt()
    {
        var steam = Make("steam:10", "Steam", Path.Combine(_t.Dir("steamapps/common/Eins")));
        var manifest = _t.File("steamapps/appmanifest_10.acf", "x");
        _t.File("steamapps/common/Eins/mod.txt", "bleibt liegen");
        Assert.False(DiskSpace.Gone(steam));
        File.Delete(manifest);
        Assert.True(DiskSpace.Gone(steam));

        var gog = new Game { Id = "gog:1", Store = "GOG", Title = "Zwei", Launch = LaunchKind.Exe, LaunchTarget = "", Folders = [_t.Dir("Zwei")], IconExe = _t.File("Zwei/spiel.exe", "x") };
        _t.File("Zwei/spielstand.sav", "x");
        Assert.False(DiskSpace.Gone(gog));
        File.Delete(gog.IconExe);
        Assert.True(DiskSpace.Gone(gog));
        Assert.True(DiskSpace.Gone(Make("ubisoft:1", "Ubisoft Connect", Path.Combine(_t.Dir("x"), "weg"))));
        Assert.False(DiskSpace.Gone(Make("xbox:x", "Xbox"))); // ohne Ordner keine Aussage
    }
}
