using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Gameview.Core;
using Gameview.Core.Compat;
using Gameview.Core.Host;

namespace Gameview;

// Linux und macOS: Spiele installieren und Windows-Programme mit Proton oder Wine starten.
public sealed partial class MainView
{
    private static string RunnerName => OperatingSystem.IsMacOS() ? "Wine" : "Proton";

    private static string SteamInstallText => OperatingSystem.IsMacOS()
        ? "Steam öffnet sich. Das Mac-Steam installiert nur Spiele mit Mac-Version."
        : OperatingSystem.IsLinux()
            ? "Steam öffnet sich und fragt nach dem Speicherort. Für Windows-Spiele nimmt Steam selbst das passende Proton."
            : "Steam öffnet sich und fragt nach dem Speicherort. Sobald es fertig ist, erscheint das Spiel in deiner Bibliothek.";

    private void ShowInstallMenu()
    {
        if (Model.Unix is not { } unix) return;
        var options = new List<(string, string?, Action)> { ("Windows-Programm installieren", "download", InstallProgram) };
        if (unix.WindowsSteam is { Available: true } windows)
            options.Insert(0, windows.Ready ? ("Windows-Steam öffnen", "play", () => OpenWindowsSteam(windows)) : ("Steam für Windows einrichten", "download", () => SetUpSteam(windows)));
        if (unix.Epic.SignedIn) options.Add(($"Epic-Konto: {unix.Epic.Account}", "friends", () => Ask("Epic-Konto", "Deine Epic-Spiele stehen in der Bibliothek.",
            ("Liste neu laden", () => EpicWork(() => unix.Epic.Refresh(), "Epic-Spiele geladen")),
            ("Abmelden", () => EpicWork(unix.Epic.SignOut, "Abgemeldet")), ("Schließen", () => { }))));
        else if (ToolCatalog.LegendaryHere is not null) options.Add(("Bei Epic anmelden", "friends", EpicSignIn));
        options.Add(("Schließen", null, () => { }));
        Menu("Spiele installieren", "Steam-Spiele installierst du direkt aus der Bibliothek.", options);
    }

    // ---------- Windows-Steam auf dem Mac ----------

    private bool MacSteamInstalled => Model.Unix is { } u && u.Steam.Read(@"HKCU\Software\Valve\Steam", "SteamPath") is not null;

    private void InstallOnMac(Game g, WindowsSteam windows)
    {
        var options = new List<(string, Action)>();
        if (windows.Ready) options.Add(("Windows-Version installieren", () => { Model.WaitFor(g); OpenWindowsSteam(windows, "steam://install/" + g.Id["steam:".Length..]); }));
        else options.Add(("Windows-Steam einrichten", () => SetUpSteam(windows)));
        if (MacSteamInstalled) options.Add(("Mac-Version über Mac-Steam", () => InstallWithSteam(g)));
        options.Add(("Abbrechen", () => { }));
        Ask($"{g.Title} installieren?", windows.Ready
            ? "Windows-Steam öffnet sich und installiert das Spiel."
            : "Für die Windows-Version braucht es einmal Steam für Windows. Gameview richtet es ein.", options.ToArray());
    }

    private void OpenWindowsSteam(WindowsSteam windows, params string[] args)
    {
        try
        {
            windows.CopyIntoPrefix();
            System.Diagnostics.Process.Start(windows.Command([windows.Exe, .. args]))?.Dispose();
            Minimize?.Invoke();
        }
        catch (Exception e) when (e is IOException or System.ComponentModel.Win32Exception) { Toast("Steam ließ sich nicht starten: " + e.Message); }
    }

    private bool _settingUp;

    private void SetUpSteam(WindowsSteam windows) => Ask("Steam für Windows einrichten",
        "Gameview lädt Wine und DXMT (rund 260 MB) und installiert dann Steam von Valve. Danach meldest du dich im Steam-Fenster an, dafür brauchst du Maus und Tastatur.\nDamit das Fenster auf dem Mac etwas zeigt, läuft Steams eingebauter Browser ohne seine Sandbox.",
        ("Einrichten", async () =>
        {
            if (_settingUp) { Toast("Steam wird schon eingerichtet"); return; }
            _settingUp = true;
            var shown = "";
            var progress = new Progress<(string Step, int Percent)>(p =>
            {
                var text = p.Percent / 25 > 0 ? $"{p.Step}, {p.Percent} %" : p.Step;
                if (p.Step + p.Percent / 25 == shown) return;
                shown = p.Step + p.Percent / 25;
                Toast(text);
            });
            try
            {
                await windows.Install(progress);
                Toast("Steam ist eingerichtet. Beim ersten Start aktualisiert es sich, das dauert etwas.");
                OpenWindowsSteam(windows);
                await Model.Scan();
            }
            catch (Exception e) when (e is IOException or HttpRequestException or InvalidDataException or InvalidOperationException or System.ComponentModel.Win32Exception or UnauthorizedAccessException or OperationCanceledException)
            {
                Toast("Einrichten fehlgeschlagen: " + e.Message);
            }
            finally { _settingUp = false; }
        }), ("Abbrechen", () => { }));

    private async void EpicWork(Func<Task> work, string done)
    {
        try { await work(); Toast(done); await Model.Scan(); }
        catch (Exception e) when (e is IOException or System.ComponentModel.Win32Exception) { Toast("Das hat nicht geklappt: " + e.Message); }
    }

    /// <summary>Lädt Werkzeuge und zeigt, wie weit es ist. false = abgebrochen oder fehlgeschlagen.</summary>
    private async Task<bool> Prepare(bool windows)
    {
        var shown = -1;
        var progress = new Progress<(string Name, int Percent)>(p =>
        {
            if (p.Percent / 25 == shown) return;
            shown = p.Percent / 25;
            Toast($"{p.Name} wird geladen, {p.Percent} %");
        });
        try
        {
            await Model.Prepare(windows, progress);
            return true;
        }
        catch (Exception e) when (e is IOException or HttpRequestException or InvalidDataException or UnauthorizedAccessException or OperationCanceledException)
        {
            Toast("Laden fehlgeschlagen: " + e.Message);
            return false;
        }
    }

    private static string RunnerText => OperatingSystem.IsLinux()
        ? "Gameview lädt einmal den Starter für Proton. Beim ersten Spielstart holt der noch GE-Proton und die Laufzeit (rund 1 GB), das dauert."
        : ToolCatalog.RunnerHere == ToolCatalog.Gptk
            ? "Gameview lädt einmal Apples Game Porting Toolkit (rund 230 MB). Es gilt Apples Lizenz dafür, und Rosetta muss installiert sein."
            : "Gameview lädt einmal Wine (rund 220 MB).";

    private void OfferRunner(Game g) => Ask($"{g.Title} braucht {RunnerName}", RunnerText, ("Laden und spielen", async () =>
    {
        if (!await Prepare(true)) return;
        await Model.Scan(); // Startbefehle kennen jetzt das neue Werkzeug
        if (Model.Games.FirstOrDefault(x => x.Id == g.Id) is { } fresh) Launch(fresh);
    }), ("Abbrechen", () => { }));

    private void InstallEpic(Game g)
    {
        if (Model.Unix is not { } unix || Model.Installing.ContainsKey(g.Id)) { Toast(InstallState(g)); return; }
        Ask($"{g.Title} installieren?", $"Das Spiel kommt nach {unix.Epic.Games}. Läuft es nur unter Windows, richtet Gameview gleich {RunnerName} dafür ein.",
            ("Installieren", async () =>
            {
                using var cancel = new CancellationTokenSource();
                Model.Installing[g.Id] = (0, cancel);
                try
                {
                    if (!await Prepare(true)) return;
                    var progress = new Progress<int>(p => { if (Model.Installing.ContainsKey(g.Id)) Model.Installing[g.Id] = (p, cancel); });
                    Toast($"{g.Title} wird installiert. Du kannst solange weitermachen.");
                    var ok = await unix.Epic.Install(g.Id["epic:".Length..], progress, cancel.Token);
                    Toast(ok ? $"{g.Title} ist installiert" : $"{g.Title} ließ sich nicht installieren");
                }
                catch (OperationCanceledException) { Toast("Installation abgebrochen. Beim nächsten Mal geht sie dort weiter."); }
                catch (Exception e) when (e is IOException or System.ComponentModel.Win32Exception) { Toast("Installation fehlgeschlagen: " + e.Message); }
                finally
                {
                    Model.Installing.Remove(g.Id);
                    await Model.Scan();
                }
            }), ("Abbrechen", () => { }));
    }

    private void EpicSignIn() => Ask("Bei Epic anmelden",
        "1. Die Epic-Seite öffnen und anmelden.\n2. Dort steht ein Text mit „authorizationCode“. Kopiere ihn.\n3. Hier „Einfügen“ wählen.\nDein Passwort sieht Gameview dabei nie.",
        ("Epic-Seite öffnen", () => { Minimize?.Invoke(); WindowsTools.OpenUrl("https://legendary.gl/epiclogin"); Dispatcher.UIThread.Post(EpicSignIn); }),
        ("Einfügen", async () =>
        {
            var text = TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard ? await clipboard.TryGetTextAsync() : null;
            if (Legendary.CleanCode(text ?? "") is null) { Toast("In der Zwischenablage ist kein Code von Epic"); return; }
            if (!await Prepare(false)) return;
            Toast("Anmeldung läuft …");
            var ok = await Model.Unix!.Epic.SignIn(text!);
            Toast(ok ? $"Angemeldet als {Model.Unix.Epic.Account}" : "Epic hat den Code nicht angenommen. Er gilt nur kurz, hol einen neuen.");
            if (ok) await Model.Scan();
        }),
        ("Abbrechen", () => { }));

    private void InstallProgram() => Ask("Windows-Programm installieren",
        $"Wähle eine Setup-Datei, zum Beispiel von GOG oder Battle.net. Sie läuft mit {RunnerName} in einer eigenen Umgebung. Dafür brauchst du Maus und Tastatur.",
        ("Datei wählen", PickSetup), ("Abbrechen", () => { }));

    private async void PickSetup()
    {
        if (Model.Unix is not { } unix || TopLevel.GetTopLevel(this) is not { } top) return;
        var files = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Setup-Datei wählen", FileTypeFilter = [new FilePickerFileType("Setup-Programme") { Patterns = ["*.exe", "*.msi"] }]
        });
        if (files.FirstOrDefault()?.TryGetLocalPath() is not { } setup || !await Prepare(true)) return;
        var prefix = unix.Runner.Prefix("app-" + Guid.NewGuid().ToString("N")[..12]);
        if (unix.Runner.Command(setup, [], prefix) is not { } command) { Toast($"{RunnerName} ist nicht bereit. Unter Linux braucht Proton auch Python 3."); return; }
        Toast("Das Setup läuft. Danach geht es hier weiter.");
        try
        {
            using var process = System.Diagnostics.Process.Start(command)!;
            await process.WaitForExitAsync();
        }
        catch (System.ComponentModel.Win32Exception e) { Toast("Das Setup ließ sich nicht starten: " + e.Message); return; }
        var programs = WindowsRunner.Programs(prefix);
        if (programs.Count == 0) { Toast("Danach wurde kein neues Programm gefunden"); return; }
        Menu("Welches Programm ist das Spiel?", "Es erscheint danach in deiner Bibliothek.", programs.Select(exe => (Path.GetFileName(exe), (string?)"play", (Action)(async () =>
        {
            var folder = Path.GetFileName(Path.GetDirectoryName(exe)!);
            Model.AddProgram(folder is "" or "bin" or "Binaries" ? Path.GetFileNameWithoutExtension(exe) : folder, exe, prefix);
            await Model.Scan();
            Toast("Spiel hinzugefügt");
        }))).Append(("Keins davon", null, () => { })));
    }
}
