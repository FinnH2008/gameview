using System.Diagnostics;

namespace Gameview.Core.Compat;

/// <summary>
/// Das Windows-Steam auf dem Mac. Dafür braucht es drei Dinge: ein aktuelles Wine, DXMT, das DirectX 11
/// auf Apples Metal übersetzt, und eine kleine Änderung an Wine, ohne die Steams Fenster schwarz bleibt
/// (packaging/wine/steam-browser.patch, beim Bauen der App aus dem Quelltext von Wine übersetzt).
/// </summary>
/// <param name="patched">Liefert die geänderte kernelbase.dll je Bauart, null wenn die App ohne sie gebaut wurde.</param>
public sealed class WindowsSteam(ToolStore tools, string prefixes, Func<string, Stream?> patched, Func<string, CancellationToken, Task<Stream>>? fetch = null)
{
    private const string Hub = "https://github.com/";
    public const string Installer = "https://cdn.akamai.steamstatic.com/client/installer/SteamSetup.exe";
    private static readonly string[] Archs = ["x86_64-windows", "i386-windows"];

    public static readonly Tool Wine = new("Wine für Steam", "11.23", Hub + "Gcenx/macOS_Wine_builds/releases/download/11.23/wine-devel-11.23-macos-x64.tar.xz",
        "65b8b5c9a3efce2c9048e3f1210d2e16800266fd641b4ed608a74332fad23a40", "Wine Devel.app/Contents/Resources/wine/bin/wine", 225000000);

    public static readonly Tool Dxmt = new("DXMT", "0.81", Hub + "3Shain/dxmt/releases/download/v0.81/dxmt-v0.81.tar.gz",
        "476e59eccd974c3dc74510ea8a9d8d923684414ff1a67c3c76d919cc05eccbe3", "v0.81/x86_64-windows/d3d11.dll", 35100000);

    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(10) };
    private readonly Func<string, CancellationToken, Task<Stream>> _fetch = fetch ?? ((url, ct) => Http.GetStreamAsync(url, ct));

    public string Prefix => Path.Combine(prefixes, "steam");
    public string Root => Path.Combine(Prefix, "drive_c", "Program Files (x86)", "Steam");
    public string Exe => Path.Combine(Root, "steam.exe");
    public string Program => tools.PathOf(Wine);
    private string Lib => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Program)!, "..", "lib", "wine"));
    private string Marker => Path.Combine(Lib, "gameview-steam");

    /// <summary>false, wenn diese Fassung der App die Änderung an Wine nicht mitbringt.</summary>
    public bool Available => Archs.All(a => { using var s = patched(a); return s is not null; });
    public bool Ready => File.Exists(Exe) && File.Exists(Marker);

    public ProcessStartInfo Command(params string[] args)
    {
        var info = new ProcessStartInfo(Program) { UseShellExecute = false };
        foreach (var a in args) info.ArgumentList.Add(a);
        info.Environment["WINEPREFIX"] = Prefix;
        info.Environment["WINEDEBUG"] = "-all";
        info.Environment["WINEMSYNC"] = "1";
        info.Environment["ROSETTA_ADVERTISE_AVX"] = "1";
        return info;
    }

    /// <summary>Legt DXMT und die geänderte Datei in das geladene Wine.</summary>
    public void Combine()
    {
        var dxmt = Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(tools.PathOf(Dxmt)))!);
        foreach (var folder in Archs.Append("x86_64-unix"))
            foreach (var file in Directory.EnumerateFiles(Path.Combine(dxmt, folder)))
                File.Copy(file, Path.Combine(Lib, folder, Path.GetFileName(file)), true);
        foreach (var arch in Archs)
        {
            using var from = patched(arch) ?? throw new InvalidOperationException(T("Diese Fassung von Gameview bringt die Anpassung für Steam nicht mit."));
            using var to = File.Create(Path.Combine(Lib, arch, "kernelbase.dll"));
            from.CopyTo(to);
        }
        File.WriteAllText(Marker, "DXMT " + Dxmt.Version);
    }

    /// <summary>DXMT braucht eine seiner Dateien auch in der Windows-Umgebung selbst.</summary>
    public void CopyIntoPrefix()
    {
        foreach (var (arch, system) in new[] { ("x86_64-windows", "system32"), ("i386-windows", "syswow64") })
        {
            var target = Path.Combine(Prefix, "drive_c", "windows", system);
            if (Directory.Exists(target)) File.Copy(Path.Combine(Lib, arch, "winemetal.dll"), Path.Combine(target, "winemetal.dll"), true);
        }
    }

    public async Task Install(IProgress<(string Step, int Percent)>? progress = null, CancellationToken cancel = default)
    {
        if (!Available) throw new InvalidOperationException(T("Diese Fassung von Gameview bringt die Anpassung für Steam nicht mit."));
        foreach (var tool in new[] { Wine, Dxmt })
            await tools.Ensure(tool, progress is null ? null : new Progress<int>(p => progress.Report((tool.Title + T(" wird geladen"), p))), cancel);
        Combine();

        progress?.Report((T("Die Windows-Umgebung wird angelegt"), 0));
        Directory.CreateDirectory(Prefix);
        await Run(Command("wineboot", "--init"), cancel);
        CopyIntoPrefix();
        // Stürzt ein Teil von Steams Browser ab, startet Steam ihn neu. Wines Absturzfenster läge nur davor.
        await Run(Command("reg", "add", @"HKCU\Software\Wine\WineDbg", "/v", "ShowCrashDialog", "/t", "REG_DWORD", "/d", "0", "/f"), cancel);
        if (File.Exists(Exe)) return;

        progress?.Report((T("Steam wird installiert"), 0));
        var setup = Path.Combine(Prefix, "SteamSetup.exe");
        await using (var from = await _fetch(Installer, cancel))
        await using (var to = File.Create(setup))
            await from.CopyToAsync(to, cancel);
        // Valve ändert das Setup ohne Ankündigung, eine feste Prüfsumme gibt es deshalb nicht. Es kommt per HTTPS von Valve.
        using (var check = File.OpenRead(setup))
            if (check.ReadByte() != 'M' || check.ReadByte() != 'Z') throw new InvalidDataException(T("Der Download von Steam ist kein Programm."));
        await Run(Command(setup, "/S"), cancel);
        File.Delete(setup);
        if (!File.Exists(Exe)) throw new IOException(T("Steam wurde nicht installiert."));
    }

    private static async Task Run(ProcessStartInfo info, CancellationToken cancel)
    {
        using var p = Process.Start(info)!;
        await p.WaitForExitAsync(cancel);
    }
}
