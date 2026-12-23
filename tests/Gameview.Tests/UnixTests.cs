using System.Diagnostics;
using System.Formats.Tar;
using System.Security.Cryptography;
using System.Text;
using Gameview.Core;
using Gameview.Core.Compat;
using Gameview.Core.Host;
using Gameview.Core.Library;

namespace Gameview.Tests;

public sealed class UnixTests : IDisposable
{
    private readonly TempDir _t = new();
    public void Dispose() => _t.Dispose();

    /// <summary>Nur dort prüfbar, wo es diese Pfade wirklich gibt.</summary>
    private static bool Windows => OperatingSystem.IsWindows();

    [Theory]
    [InlineData("Z:\\home\\a\\Spiele\\x.exe", "/home/a/Spiele/x.exe")]
    [InlineData("C:\\GOG Games\\x.exe", "/p/drive_c/GOG Games/x.exe")]
    [InlineData("/home/a/x.EXE", "/home/a/x.EXE")]
    public void Wine_Befehlszeile_zeigt_das_Spiel(string argument, string expected)
    {
        if (Windows) return;
        Assert.Equal(expected, WinePaths.Program(["wine64-preloader", "wine", argument, "-window"], "/p"));
    }

    [Fact]
    public void Wine_Laufwerk_aus_der_Umgebung()
    {
        if (Windows) return;
        var library = _t.Dir("Bibliothek");
        var prefix = _t.Dir("p");
        _t.Dir("p/dosdevices");
        Directory.CreateSymbolicLink(Path.Combine(prefix, "dosdevices", "s:"), library);
        Assert.Equal(Path.Combine(library, "common/Spiel/a.exe"), WinePaths.Program(["S:\\common\\Spiel\\a.exe"], prefix));
    }

    [Fact]
    public void Mac_Prozessdaten_werden_gelesen()
    {
        var data = new List<byte>(BitConverter.GetBytes(2));
        data.AddRange(Encoding.UTF8.GetBytes("/w/bin/wine64\0\0\0\0wine64\0C:\\a.exe\0WINEPREFIX=/p\0HOME=/h\0\0\0"));
        var (program, command, environment) = RealSystem.ParseProcArgs(data.ToArray());
        Assert.Equal("/w/bin/wine64", program);
        Assert.Equal(["wine64", "C:\\a.exe"], command);
        Assert.Equal(["WINEPREFIX=/p", "HOME=/h"], environment);
        Assert.Null(RealSystem.ParseProcArgs([1, 2]).Executable);
    }

    private static Tool Fake(string url, byte[] content, string file) => new("Probe", "1", url, Convert.ToHexString(SHA256.HashData(content)), file, content.Length);

    [Fact]
    public async Task Werkzeug_wird_geprueft_und_entpackt()
    {
        var tar = new MemoryStream();
        using (var writer = new TarWriter(tar, leaveOpen: true))
            writer.WriteEntry(new PaxTarEntry(TarEntryType.RegularFile, "umu/umu-run") { DataStream = new MemoryStream("#!/bin/sh\n"u8.ToArray()) });
        var bytes = tar.ToArray();
        var store = new ToolStore(_t.Dir("tools"), (_, _) => Task.FromResult<Stream>(new MemoryStream(bytes)));
        var tool = Fake("https://x/a.tar", bytes, "umu/umu-run");
        if (OperatingSystem.IsWindows()) return; // tar und Ausführrechte gibt es nur dort, wo das auch läuft
        var path = await store.Ensure(tool);
        Assert.True(File.Exists(path));
        Assert.True(File.GetUnixFileMode(path).HasFlag(UnixFileMode.UserExecute));
    }

    [Fact]
    public async Task Falsche_Pruefsumme_wird_nie_benutzt()
    {
        var store = new ToolStore(_t.Dir("tools"), (_, _) => Task.FromResult<Stream>(new MemoryStream("böse"u8.ToArray())));
        var tool = Fake("https://x/legendary", "gut"u8.ToArray(), "legendary");
        await Assert.ThrowsAsync<InvalidDataException>(() => store.Ensure(tool));
        Assert.False(store.Has(tool));
        Assert.Empty(Directory.EnumerateFileSystemEntries(Path.Combine(_t.Root, "tools")));
    }

    private WindowsRunner Runner(bool umu, string[] programs)
    {
        var store = new ToolStore(_t.Dir("tools"));
        if (umu)
        {
            _t.Dir("tools/umu-launcher-1.4.4/umu");
            _t.File("tools/umu-launcher-1.4.4/umu/umu-run", "");
        }
        return new WindowsRunner(store, _t.Dir("prefixes"), name => programs.Contains(name) ? "/usr/bin/" + name : null) { Wanted = ToolCatalog.Umu };
    }

    [Fact]
    public void Proton_ueber_umu_mit_GameMode()
    {
        var runner = Runner(true, ["python3", "gamemoderun", "wine"]);
        var info = runner.Command("/g/a.exe", ["-x"], runner.Prefix("epic:abc/1"))!;
        Assert.Equal("/usr/bin/gamemoderun", info.FileName);
        Assert.Equal([runner.Tools.PathOf(ToolCatalog.Umu), "/g/a.exe", "-x"], info.ArgumentList);
        Assert.Equal("GE-Proton", info.Environment["PROTONPATH"]);
        Assert.EndsWith("epic_abc_1", info.Environment["WINEPREFIX"]);
    }

    [Fact]
    public void Ohne_umu_das_Wine_des_Systems_und_ohne_alles_nichts()
    {
        var info = Runner(false, ["wine"]).Command("/g/setup.msi", [], _t.Dir("x"))!;
        Assert.Equal("/usr/bin/wine", info.FileName);
        Assert.Equal(["msiexec", "/i", "/g/setup.msi"], info.ArgumentList);
        Assert.False(info.Environment.ContainsKey("PROTONPATH"));
        Assert.Null(Runner(false, []).Command("/g/a.exe", [], _t.Dir("y")));
    }

    [Fact]
    public void Nach_dem_Setup_wird_das_Spiel_vorgeschlagen()
    {
        var prefix = _t.Dir("p");
        _t.Dir("p/drive_c/Games/Spiel");
        _t.Dir("p/drive_c/windows");
        _t.File("p/drive_c/Games/Spiel/Spiel.exe", new string('x', 100));
        _t.File("p/drive_c/Games/Spiel/unins000.exe", new string('x', 500));
        _t.File("p/drive_c/windows/notepad.exe", "x");
        Assert.Equal(["Spiel.exe"], WindowsRunner.Programs(prefix).Select(Path.GetFileName));
    }

    [Fact]
    public void Epic_Bibliothek_aus_den_Dateien_von_legendary()
    {
        var store = new ToolStore(_t.Dir("tools"));
        _t.Dir("tools/legendary-0.21.1");
        _t.File("tools/legendary-0.21.1/legendary", "");
        var config = _t.Dir("legendary");
        _t.Dir("legendary/metadata");
        var installed = _t.Dir("Games/Eins");
        _t.File("legendary/user.json", """{"displayName":"Kim"}""");
        _t.File("legendary/metadata/a.json", """{"app_name":"a","app_title":"Eins","metadata":{"keyImages":[{"type":"DieselGameBoxTall","url":"https://x/hoch.jpg"}]}}""");
        _t.File("legendary/metadata/b.json", """{"app_name":"b","app_title":"Zwei","metadata":{}}""");
        _t.File("legendary/metadata/c.json", """{"app_name":"c","app_title":"Zusatz","metadata":{"mainGameItem":{}}}""");
        _t.File("legendary/installed.json", $$$"""{"a":{"title":"Eins","install_path":"{{{installed.Replace("\\", "\\\\")}}}","platform":"Windows"}}""");
        var runner = Runner(true, ["python3"]);
        var epic = new Legendary(store, runner, config, _t.Dir("Games"), ToolCatalog.LegendaryLinux);

        Assert.Equal("Kim", epic.Account);
        var one = Assert.Single(epic.Scan());
        Assert.Equal(("epic:a", "Eins", "https://x/hoch.jpg"), (one.Id, one.Title, one.Cover));
        Assert.Equal(["launch", "a", "--no-wine", "--wrapper"], one.Arguments!.Take(4));
        Assert.Contains("umu-run", one.Arguments![4]);
        Assert.Equal("Zwei", Assert.Single(epic.NotInstalled()).Title);
    }

    [Theory]
    [InlineData("[DLManager] INFO: = Progress: 42.57% (10/20), Running for 00:00:10", 42)]
    [InlineData("irgendwas", null)]
    public void Fortschritt_von_legendary(string line, int? expected) => Assert.Equal(expected, Legendary.Percent(line));

    [Fact]
    public void Epic_Code_auch_aus_der_ganzen_Antwort()
    {
        const string code = "0123456789abcdef0123456789abcdef";
        Assert.Equal(code, Legendary.CleanCode("{\"redirectUrl\":\"x\",\"authorizationCode\":\"" + code + "\"}"));
        Assert.Null(Legendary.CleanCode("kein Code"));
    }

    [Fact]
    public void Steam_ohne_Registry_und_Windows_Steam_in_Wine()
    {
        _t.Dir("home/.local/share/Steam/steamapps/common/Spiel");
        _t.File("home/.local/share/Steam/steamapps/appmanifest_10.acf", "\"AppState\" { \"appid\" \"10\" \"name\" \"Spiel\" \"StateFlags\" \"4\" \"installdir\" \"Spiel\" }");
        var native = Assert.Single(new SteamScanner(SteamAt.Default(Path.Combine(_t.Root, "home"), false)).Scan());
        Assert.Equal("steam://rungameid/10", native.LaunchTarget);

        const string steam = "prefixes/s/drive_c/Program Files (x86)/Steam";
        _t.Dir(steam + "/steamapps");
        _t.File(steam + "/steam.exe", "");
        _t.File(steam + "/steamapps/appmanifest_20.acf", "\"AppState\" { \"appid\" \"20\" \"name\" \"Nur Windows\" \"StateFlags\" \"4\" \"installdir\" \"W\" }");
        var wine = Assert.Single(new WineSteamScanner(Path.Combine(_t.Root, "prefixes")).Scan());
        Assert.True(wine.WindowsProgram);
        Assert.Equal("-applaunch 20", wine.LaunchArgs);
        Assert.EndsWith("s", wine.Prefix);
    }

    [Fact]
    public void Autostart_Eintrag_setzt_den_Pfad_in_Anfuehrungszeichen() =>
        Assert.Contains("Exec=\"/a b/Gameview\" --background", UnixTools.DesktopEntry("/a b/Gameview", "--background"));

    [Fact]
    public void Mac_Auslastung_und_Speicher()
    {
        Assert.Equal(30, UnixTools.MacCpu("  100.0\n 20.0\n", 4));
        const string stat = "Mach Virtual Memory Statistics: (page size of 16384 bytes)\nPages free: 65536.\nPages active: 5.\nPages inactive: 65536.\n";
        Assert.Equal(14, UnixTools.MacUsedGb(stat, 16));
    }

    [Fact]
    public void Windows_Steam_wird_zusammengesetzt_und_hat_sein_eigenes_Wine()
    {
        var tools = new ToolStore(_t.Dir("tools"));
        var prefixes = _t.Dir("prefixes");
        var steam = new WindowsSteam(tools, prefixes, arch => new MemoryStream(Encoding.UTF8.GetBytes("geändert " + arch)));
        const string wine = "tools/wine-für-steam-11.23/Wine Devel.app/Contents/Resources/wine";
        _t.File(wine + "/bin/wine", "");
        foreach (var arch in new[] { "x86_64-windows", "i386-windows", "x86_64-unix" })
        {
            _t.Dir(wine + "/lib/wine/" + arch);
            _t.File($"tools/dxmt-0.81/v0.81/{arch}/{(arch.EndsWith("unix") ? "winemetal.so" : "winemetal.dll")}", "dxmt");
        }
        Assert.True(steam.Available);
        Assert.False(steam.Ready);
        steam.Combine();
        _t.Dir("prefixes/steam/drive_c/Program Files (x86)/Steam");
        _t.File("prefixes/steam/drive_c/Program Files (x86)/Steam/steam.exe", "");
        _t.Dir("prefixes/steam/drive_c/windows/system32");
        steam.CopyIntoPrefix();

        Assert.True(steam.Ready);
        Assert.Equal("geändert i386-windows", File.ReadAllText(Path.Combine(_t.Root, wine, "lib/wine/i386-windows/kernelbase.dll")));
        Assert.True(File.Exists(Path.Combine(steam.Prefix, "drive_c/windows/system32/winemetal.dll")));
        var runner = new WindowsRunner(tools, prefixes, _ => null) { Wanted = ToolCatalog.Gptk, Steam = steam };
        var info = runner.Command(steam.Exe, ["-applaunch", "10"], steam.Prefix)!;
        Assert.Equal(steam.Program, info.FileName);
        Assert.Equal([steam.Exe, "-applaunch", "10"], info.ArgumentList);
        Assert.Null(runner.Command("/g/a.exe", [], Path.Combine(prefixes, "anderes")));
    }

    [Fact]
    public void Ohne_die_Anpassung_wird_Windows_Steam_nicht_angeboten() =>
        Assert.False(new WindowsSteam(new ToolStore(_t.Dir("tools")), _t.Dir("p"), _ => null).Available);
}

public sealed class WindowsSteam12Tests : IDisposable
{
    private readonly TempDir _t = new();
    public void Dispose() => _t.Dispose();

    [Fact]
    public async Task Die_DirectX12_App_wird_eingerichtet_und_bekommt_Spiele_uebergeben()
    {
        var tools = new ToolStore(_t.Dir("tools"));
        _t.File("tools/sikarugir-hülle-1.0.24/Template-1.0.24.app/Contents/Info.plist", "plist");
        _t.File("tools/sikarugir-hülle-1.0.24/Template-1.0.24.app/Contents/MacOS/wineskinlauncher", "");
        _t.File("tools/sikarugir-wine-11.0_1/wswine.bundle/bin/wine", "");
        var ran = new List<string>();
        WindowsSteam12 steam = null!;
        async Task Fake(ProcessStartInfo info, CancellationToken cancel)
        {
            var args = string.Join(' ', info.ArgumentList);
            ran.Add(Path.GetFileName(info.FileName) + " " + args);
            if (info.FileName is "cp" or "mkdir" or "chmod")
            {
                using var p = Process.Start(info)!;
                await p.WaitForExitAsync(cancel);
            }
            else if (args == "WSS-wineprefixcreate") { Directory.CreateDirectory(steam.Prefix); File.WriteAllText(Path.Combine(steam.Prefix, "system.reg"), ""); }
            else if (args == "" && File.Exists(Path.Combine(steam.Prefix, "drive_c", "SteamSetup.exe"))) { Directory.CreateDirectory(steam.Root); File.WriteAllText(steam.Exe, ""); }
        }
        steam = new WindowsSteam12(tools, _t.Dir("dx12"), Fake, (_, _) => Task.FromResult<Stream>(new MemoryStream("MZ-Setup"u8.ToArray())), () => false);

        Assert.False(steam.Ready);
        await steam.Install();
        Assert.True(steam.Ready);
        Assert.True(File.Exists(Path.Combine(steam.App, "Contents/SharedSupport/wine/bin/wine")));
        Assert.Contains(ran, r => r.StartsWith("plutil -replace D3DMETAL -integer 1 "));
        Assert.Contains(ran, r => r.StartsWith("plutil -replace Program Name and Path -string /Program Files (x86)/Steam/steam.exe "));

        await steam.UseD3DMetal(false);
        Assert.False(steam.UsesD3DMetal);
        var runner = new WindowsRunner(tools, _t.Dir("prefixes"), _ => null) { Wanted = ToolCatalog.Gptk, Steam12 = steam };
        ran.Clear();
        var info = runner.Command(steam.Exe, ["-applaunch", "10"], steam.Prefix)!;
        Assert.Equal(steam.Launcher, info.FileName);
        Assert.StartsWith("plutil -replace Program Flags -string -applaunch 10 ", Assert.Single(ran));
    }
}
