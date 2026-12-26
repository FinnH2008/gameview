using System.Diagnostics;

namespace Gameview.Core.Compat;

/// <summary>
/// Windows-Steam auf dem Mac mit DirectX 12, für Apple-Chips. Wine und die Übersetzer (Apples D3DMetal und DXMT)
/// kommen fertig vom Projekt Sikarugir: eine leere App als Hülle und darin ein Wine, das mit Steam zurechtkommt.
/// Gesteuert wird sie wie vorgesehen über ihre Info.plist und ihr Startprogramm. Das Rezept samt festen
/// Prüfsummen stammt aus dem Projekt Vapor (github.com/rhas1/Vapor, MIT).
/// </summary>
public sealed class WindowsSteam12
{
    private const string Hub = "https://github.com/Sikarugir-App/";

    public static readonly Tool Template = new("Sikarugir-Hülle", "1.0.24", Hub + "Template/releases/download/v1.0/Template-1.0.24.tar.xz",
        "4b5f89eeb9ef139936bdfad33d9b420b05ea4597cb7d63376674f7a8e171321c", "Template-1.0.24.app/Contents/Info.plist", 60_000_000);

    public static readonly Tool Engine = new("Sikarugir-Wine", "11.0_1", Hub + "Engines/releases/download/v1.0/WS12WineSikarugir11.0_1.tar.xz",
        "67e29fb3d74f363af39c69ba11f9b13a79812c5db07cf4748672658e4a200a0e", "wswine.bundle/bin/wine", 200_000_000);

    private readonly ToolStore _tools;
    private readonly Func<ProcessStartInfo, CancellationToken, Task> _run;
    private readonly Func<string, CancellationToken, Task<Stream>> _fetch;
    private readonly Func<bool> _busy;
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(10) };

    public WindowsSteam12(ToolStore tools, string folder, Func<ProcessStartInfo, CancellationToken, Task>? run = null,
        Func<string, CancellationToken, Task<Stream>>? fetch = null, Func<bool>? busy = null)
    {
        _tools = tools;
        App = Path.Combine(folder, "Gameview Steam.app");
        _run = run ?? RunProcess;
        _fetch = fetch ?? ((url, ct) => Http.GetStreamAsync(url, ct));
        _busy = busy ?? (() => Process.GetProcessesByName("wineserver").Length > 0);
    }

    public string App { get; }
    private string Plist => Path.Combine(App, "Contents", "Info.plist");
    public string Launcher => Path.Combine(App, "Contents", "MacOS", "wineskinlauncher");
    /// <summary>Die Windows-Umgebung liegt in der App selbst, dort erwartet sie das Startprogramm.</summary>
    public string Prefix => Path.Combine(App, "Contents", "SharedSupport", "prefix");
    public string Root => Path.Combine(Prefix, "drive_c", "Program Files (x86)", "Steam");
    public string Exe => Path.Combine(Root, "steam.exe");
    private string Marker => Path.Combine(App, "gameview-fertig");
    private string DxmtChosen => Path.Combine(App, "gameview-dxmt");
    public bool Ready => File.Exists(Exe) && File.Exists(Marker);

    /// <summary>D3DMetal kann DirectX 11 und 12, aber nur 64 Bit. DXMT braucht es für ältere 32-Bit-Spiele.</summary>
    public bool UsesD3DMetal => !File.Exists(DxmtChosen);

    /// <summary>Gilt erst, wenn Steam neu startet.</summary>
    public async Task UseD3DMetal(bool on, CancellationToken cancel = default)
    {
        await Set("D3DMETAL", "-integer", on ? "1" : "0", cancel);
        if (on) File.Delete(DxmtChosen); else File.WriteAllText(DxmtChosen, "");
    }

    private Task Set(string key, string type, string value, CancellationToken cancel) =>
        _run(new ProcessStartInfo("plutil") { ArgumentList = { "-replace", key, type, value, Plist } }, cancel);

    private ProcessStartInfo Launch(params string[] args)
    {
        var info = new ProcessStartInfo(Launcher) { UseShellExecute = false };
        foreach (var a in args) info.ArgumentList.Add(a);
        return info;
    }

    /// <summary>Steam starten oder, wenn es schon läuft, ihm etwas auftragen. Die Argumente reicht die App an steam.exe weiter.</summary>
    public async Task<ProcessStartInfo> Command(IEnumerable<string> args, CancellationToken cancel = default)
    {
        await Set("Program Flags", "-string", string.Join(' ', args), cancel);
        return Launch();
    }

    /// <summary>Beendet Steam und alles, was in seinem Wine läuft.</summary>
    public Task Stop(CancellationToken cancel = default) => _run(Launch("WSS-wineserverkill"), cancel);

    public async Task Install(IProgress<(string Step, int Percent)>? progress = null, CancellationToken cancel = default)
    {
        foreach (var tool in new[] { Template, Engine })
            await _tools.Ensure(tool, progress is null ? null : new Progress<int>(p => progress.Report((tool.Title + T(" wird geladen"), p))), cancel);

        var wine = Path.Combine(App, "Contents", "SharedSupport", "wine", "bin", "wine");
        if (!File.Exists(wine))
        {
            progress?.Report((T("Die App für Steam wird zusammengesetzt"), 0));
            Directory.CreateDirectory(Path.GetDirectoryName(App)!);
            // cp behält Verknüpfungen und Rechte
            var template = Path.GetDirectoryName(Path.GetDirectoryName(_tools.PathOf(Template)))!;
            if (!Directory.Exists(App)) await _run(new ProcessStartInfo("cp") { ArgumentList = { "-R", template, App } }, cancel);
            var engine = Path.GetDirectoryName(Path.GetDirectoryName(_tools.PathOf(Engine)))!;
            await _run(new ProcessStartInfo("mkdir") { ArgumentList = { "-p", Path.Combine(App, "Contents", "SharedSupport") } }, cancel);
            await _run(new ProcessStartInfo("cp") { ArgumentList = { "-R", engine, Path.Combine(App, "Contents", "SharedSupport", "wine") } }, cancel);
        }
        // Darin liegt später die Anmeldung bei Steam, andere Benutzer des Macs geht das nichts an
        await _run(new ProcessStartInfo("chmod") { ArgumentList = { "700", App } }, cancel);
        await UseD3DMetal(UsesD3DMetal, cancel);

        // Beim ersten Start prüft macOS die neue App, das dauert ein paar Minuten
        progress?.Report((T("macOS prüft die neue App, das dauert ein paar Minuten"), 0));
        await Stop(cancel);
        if (!File.Exists(Path.Combine(Prefix, "system.reg")))
        {
            progress?.Report((T("Die Windows-Umgebung wird angelegt"), 0));
            var create = Launch("WSS-wineprefixcreate");
            create.Environment["WINEDLLOVERRIDES"] = "winemenubuilder.exe=d";
            await _run(create, cancel);
            await Settle(60, cancel);
        }

        if (!File.Exists(Exe))
        {
            progress?.Report((T("Steam wird installiert"), 0));
            var setup = Path.Combine(Prefix, "drive_c", "SteamSetup.exe");
            Directory.CreateDirectory(Path.GetDirectoryName(setup)!);
            await using (var from = await _fetch(WindowsSteam.Installer, cancel))
            await using (var to = File.Create(setup))
                await from.CopyToAsync(to, cancel);
            using (var check = File.OpenRead(setup))
                if (check.ReadByte() != 'M' || check.ReadByte() != 'Z') throw new InvalidDataException(T("Der Download von Steam ist kein Programm."));
            await Set("Program Name and Path", "-string", "/SteamSetup.exe", cancel);
            await Set("Program Flags", "-string", "/S", cancel);
            await _run(Launch(), cancel);
            await Settle(120, cancel);
            File.Delete(setup);
            if (!File.Exists(Exe)) throw new IOException(T("Steam wurde nicht installiert."));
        }
        await Set("Program Name and Path", "-string", "/Program Files (x86)/Steam/steam.exe", cancel);
        await Set("Program Flags", "-string", "", cancel);
        File.WriteAllText(Marker, Engine.Version);
    }

    /// <summary>Wine läuft noch kurz nach und speichert dabei. Vorher darf nichts Neues starten.</summary>
    private async Task Settle(int seconds, CancellationToken cancel)
    {
        for (var i = 0; i < seconds && _busy(); i++) await Task.Delay(1000, cancel);
        if (_busy()) await Stop(cancel);
    }

    private static async Task RunProcess(ProcessStartInfo info, CancellationToken cancel)
    {
        using var p = Process.Start(info)!;
        await p.WaitForExitAsync(cancel);
    }
}
