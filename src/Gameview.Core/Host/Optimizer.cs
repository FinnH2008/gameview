using System.Diagnostics;

namespace Gameview.Core.Host;

/// <summary>
/// Gibt dem Spiel Vorrang und nimmt danach jede Änderung wieder zurück.
/// Der Ausgangszustand wird vor dem ersten Eingriff gespeichert (siehe <see cref="Recover"/>).
/// </summary>
public sealed class Optimizer(ISystem system, ConfigStore store)
{
    public static readonly Guid HighPerformance = new("8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c");
    public static readonly Guid BestPerformance = new("ded574b5-45a0-4f42-8737-46345c09c238");

    /// <summary>Bekannte Hintergrundfresser. Bewusst eine feste Liste, damit nie ein Systemdienst getroffen wird.</summary>
    public static readonly IReadOnlyDictionary<string, string> BackgroundApps = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["chrome"] = "Google Chrome", ["msedge"] = "Microsoft Edge", ["firefox"] = "Firefox", ["opera"] = "Opera",
        ["brave"] = "Brave", ["vivaldi"] = "Vivaldi", ["OneDrive"] = "OneDrive", ["Dropbox"] = "Dropbox",
        ["GoogleDriveFS"] = "Google Drive", ["ms-teams"] = "Microsoft Teams", ["Teams"] = "Microsoft Teams (alt)",
        ["slack"] = "Slack", ["WhatsApp"] = "WhatsApp", ["Telegram"] = "Telegram", ["Creative Cloud"] = "Adobe Creative Cloud",
        ["CCXProcess"] = "Adobe-Hilfsprogramm", ["AdobeIPCBroker"] = "Adobe-Hilfsprogramm", ["AdobeCollabSync"] = "Adobe-Hilfsprogramm",
        ["msedgewebview2"] = "Edge WebView", ["Widgets"] = "Windows-Widgets", ["PhoneExperienceHost"] = "Smartphone-Link", ["olk"] = "Outlook", ["OUTLOOK"] = "Outlook (klassisch)",
        ["iCloudDrive"] = "iCloud", ["iCloudServices"] = "iCloud", ["iCloudPhotos"] = "iCloud Fotos", ["Notion"] = "Notion", ["Signal"] = "Signal", ["Code"] = "Visual Studio Code",
        ["EpicGamesLauncher"] = "Epic Games Launcher", ["EpicWebHelper"] = "Epic Games Launcher", ["GalaxyClient Helper"] = "GOG Galaxy", ["UbisoftConnectWebCore"] = "Ubisoft Connect"
    };

    /// <summary>Diese werden nicht gebremst (Ton würde stocken), dürfen aber zum Schließen gewählt werden.</summary>
    public static readonly IReadOnlyDictionary<string, string> ClosableApps = new[]
    {
        "chrome", "msedge", "firefox", "opera", "brave", "vivaldi", "OneDrive", "Dropbox", "GoogleDriveFS", "ms-teams", "Teams",
        "slack", "WhatsApp", "Telegram", "Creative Cloud", "olk", "OUTLOOK", "Notion", "Signal", "Code"
    }.Select(n => KeyValuePair.Create(n, BackgroundApps[n])).Append(KeyValuePair.Create("Discord", "Discord")).Append(KeyValuePair.Create("Spotify", "Spotify"))
        .ToDictionary(StringComparer.OrdinalIgnoreCase);

    private readonly Lock _gate = new();
    private List<string> _actions = [];
    public bool Active { get; private set; }
    public IReadOnlyList<string> Actions { get { lock (_gate) return _actions; } }
    public event Action? Changed;

    /// <summary>Beim Programmstart: Reste einer abgestürzten Sitzung zurücksetzen.</summary>
    public void Recover()
    {
        lock (_gate) Restore();
    }

    /// <summary>Gleicht den Zustand mit den Einstellungen ab.</summary>
    public void Sync(bool gameRunning)
    {
        var mode = store.Data.BoostMode;
        var wanted = mode == BoostMode.Always || (mode == BoostMode.WhilePlaying && gameRunning);
        lock (_gate)
        {
            // Bei "Immer" ohne Spiel nur sanft bremsen: Dann benutzt vielleicht gerade jemand den Browser.
            var strong = gameRunning && store.Data.BoostStrong;
            if (wanted == Active && (!wanted || strong == _strong)) return;
            if (Active) Restore();
            _strong = strong;
            if (wanted) Apply();
            Active = wanted;
        }
        Changed?.Invoke();
    }

    /// <summary>Nach geänderten Einstellungen neu anwenden.</summary>
    public void Refresh(bool gameRunning)
    {
        lock (_gate)
        {
            if (Active) { Restore(); Active = false; }
        }
        Sync(gameRunning);
        Changed?.Invoke();
    }

    public void Stop()
    {
        lock (_gate)
        {
            if (Active) Restore();
            Active = false;
        }
    }

    private void Apply()
    {
        var config = store.Data;
        var done = new List<string>();
        var snapshot = new BoostSnapshot();

        if (config.BoostPowerPlan)
        {
            if (system.GetPowerPlan() is { } plan && plan != HighPerformance)
            {
                snapshot.PowerPlan = plan;
                store.Update(c => c.Snapshot = snapshot);
                if (system.SetPowerPlan(HighPerformance)) done.Add(T("Energieplan auf Höchstleistung"));
                else snapshot.PowerPlan = null;
            }
            // Viele Notebooks haben nur den Plan "Ausbalanciert". Dort zählt der Energiemodus.
            if (snapshot.PowerPlan is null && system.GetPowerPlan() != HighPerformance && system.GetPowerMode() is { } mode && mode != BestPerformance)
            {
                snapshot.PowerMode = mode;
                store.Update(c => c.Snapshot = snapshot);
                if (system.SetPowerMode(BestPerformance)) done.Add(T("Energiemodus auf beste Leistung"));
                else snapshot.PowerMode = null;
            }
        }
        if (config.BoostBackground) Slow(snapshot);
        store.Update(c => c.Snapshot = snapshot is { PowerPlan: null, PowerMode: null, Processes.Count: 0 } ? null : snapshot);
        _base = done;
        Describe(snapshot);
    }

    private List<string> _base = [];
    private bool _strong;

    private void Describe(BoostSnapshot? snapshot)
    {
        var n = snapshot?.Processes.Count ?? 0;
        _actions = n == 0 ? _base : [.. _base, n == 1 ? T("1 Hintergrundprozess gedrosselt") : T($"{n} Hintergrundprozesse gedrosselt")];
    }

    /// <summary>Bremst alle bekannten Hintergrundprogramme, die noch nicht gebremst sind. Merkt sie sich, bevor etwas passiert.</summary>
    private int Slow(BoostSnapshot snapshot)
    {
        var strong = _strong;
        var known = snapshot.Processes.Select(p => (p.Pid, p.Started)).ToHashSet();
        var targets = new List<ChangedProcess>();
        foreach (var p in system.Processes().Where(p => BackgroundApps.ContainsKey(p.Name) && !known.Contains((p.Pid, p.Started))))
        {
            if (system.GetPriority(p.Pid) is { } prio and (ProcessPriorityClass.Normal or ProcessPriorityClass.AboveNormal or ProcessPriorityClass.High))
                targets.Add(new ChangedProcess { Pid = p.Pid, Name = p.Name, Started = p.Started, Original = prio, Throttled = strong });
        }
        if (targets.Count == 0) return 0;
        store.Update(c => { snapshot.Processes = [.. snapshot.Processes, .. targets]; c.Snapshot = snapshot; });
        var failed = new List<ChangedProcess>();
        foreach (var t in targets)
        {
            var slowed = system.SetPriority(t.Pid, strong ? ProcessPriorityClass.Idle : ProcessPriorityClass.BelowNormal);
            if (strong) slowed |= system.Throttle(t.Pid, true);
            if (!slowed) failed.Add(t);
        }
        if (failed.Count > 0) store.Update(_ => snapshot.Processes = snapshot.Processes.Except(failed).ToList());
        return targets.Count - failed.Count;
    }

    /// <summary>Während des Spiels: neu gestartete Hintergrundprogramme und Browser-Tabs ebenfalls bremsen.</summary>
    public void CatchUp()
    {
        lock (_gate)
        {
            if (!Active || !store.Data.BoostBackground) return;
            var snapshot = store.Data.Snapshot ?? new BoostSnapshot();
            if (Slow(snapshot) == 0) return;
            Describe(snapshot);
        }
        Changed?.Invoke();
    }

    private void Restore()
    {
        _actions = [];
        if (store.Data.Snapshot is not { } snapshot) return;
        // Hat der Nutzer den Plan inzwischen selbst umgestellt, bleibt seine Wahl bestehen.
        if (snapshot.PowerPlan is { } plan && system.GetPowerPlan() == HighPerformance) system.SetPowerPlan(plan);
        if (snapshot.PowerMode is { } mode && system.GetPowerMode() == BestPerformance) system.SetPowerMode(mode);
        if (snapshot.Processes.Count > 0)
        {
            var alive = system.Processes().ToDictionary(p => p.Pid);
            foreach (var c in snapshot.Processes)
            {
                // Windows vergibt Prozessnummern neu, deshalb Name und Startzeit prüfen.
                if (!alive.TryGetValue(c.Pid, out var p) || p.Name != c.Name || p.Started != c.Started) continue;
                system.SetPriority(c.Pid, c.Original);
                if (c.Throttled) system.Throttle(c.Pid, false);
            }
        }
        store.Update(c => c.Snapshot = null);
    }

    /// <summary>Schließt nur, was der Nutzer ausdrücklich ausgewählt hat.</summary>
    public int CloseSelectedApps()
    {
        if (store.Data.BoostMode == BoostMode.Off) return 0;
        var names = store.Data.CloseApps.Where(ClosableApps.ContainsKey).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return names.Count == 0 ? 0 : system.Processes().Count(p => names.Contains(p.Name) && system.RequestClose(p.Pid));
    }
}
