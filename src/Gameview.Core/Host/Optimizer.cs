using System.Diagnostics;

namespace Gameview.Core.Host;

/// <summary>
/// Gibt dem Spiel Vorrang und nimmt danach jede Änderung wieder zurück.
/// Der Ausgangszustand wird vor dem ersten Eingriff gespeichert (siehe <see cref="Recover"/>).
/// </summary>
public sealed class Optimizer(ISystem system, ConfigStore store)
{
    public static readonly Guid HighPerformance = new("8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c");

    /// <summary>Bekannte Hintergrundfresser. Bewusst eine feste Liste, damit nie ein Systemdienst getroffen wird.</summary>
    public static readonly IReadOnlyDictionary<string, string> BackgroundApps = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["chrome"] = "Google Chrome", ["msedge"] = "Microsoft Edge", ["firefox"] = "Firefox", ["opera"] = "Opera",
        ["brave"] = "Brave", ["vivaldi"] = "Vivaldi", ["OneDrive"] = "OneDrive", ["Dropbox"] = "Dropbox",
        ["GoogleDriveFS"] = "Google Drive", ["ms-teams"] = "Microsoft Teams", ["Teams"] = "Microsoft Teams (alt)",
        ["slack"] = "Slack", ["WhatsApp"] = "WhatsApp", ["Telegram"] = "Telegram", ["Creative Cloud"] = "Adobe Creative Cloud"
    };

    /// <summary>Diese werden nicht gebremst (Ton würde stocken), dürfen aber zum Schließen gewählt werden.</summary>
    public static readonly IReadOnlyDictionary<string, string> ClosableApps = new Dictionary<string, string>(BackgroundApps, StringComparer.OrdinalIgnoreCase)
    {
        ["Discord"] = "Discord", ["Spotify"] = "Spotify"
    };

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
            if (wanted == Active) return;
            if (wanted) Apply(); else Restore();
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

        if (config.BoostPowerPlan && system.GetPowerPlan() is { } current && current != HighPerformance)
        {
            snapshot.PowerPlan = current;
            store.Update(c => c.Snapshot = snapshot);
            if (system.SetPowerPlan(HighPerformance)) done.Add("Energieplan auf Höchstleistung");
            else snapshot.PowerPlan = null; // z. B. Notebooks ohne diesen Plan
        }

        if (config.BoostBackground)
        {
            var targets = new List<ChangedProcess>();
            foreach (var p in system.Processes().Where(p => BackgroundApps.ContainsKey(p.Name)))
            {
                if (system.GetPriority(p.Pid) is { } prio and (ProcessPriorityClass.Normal or ProcessPriorityClass.AboveNormal or ProcessPriorityClass.High))
                    targets.Add(new ChangedProcess { Pid = p.Pid, Name = p.Name, Started = p.Started, Original = prio });
            }
            snapshot.Processes = targets;
            store.Update(c => c.Snapshot = snapshot);
            var changed = targets.Count(t => system.SetPriority(t.Pid, ProcessPriorityClass.BelowNormal));
            if (changed > 0) done.Add(changed == 1 ? "1 Hintergrundprozess gedrosselt" : $"{changed} Hintergrundprozesse gedrosselt");
        }

        if (snapshot.PowerPlan is null && snapshot.Processes.Count == 0) store.Update(c => c.Snapshot = null);
        _actions = done;
    }

    private void Restore()
    {
        _actions = [];
        if (store.Data.Snapshot is not { } snapshot) return;
        // Hat der Nutzer den Plan inzwischen selbst umgestellt, bleibt seine Wahl bestehen.
        if (snapshot.PowerPlan is { } plan && system.GetPowerPlan() == HighPerformance) system.SetPowerPlan(plan);
        if (snapshot.Processes.Count > 0)
        {
            var alive = system.Processes().ToDictionary(p => p.Pid);
            foreach (var c in snapshot.Processes)
            {
                // Windows vergibt Prozessnummern neu, deshalb Name und Startzeit prüfen.
                if (alive.TryGetValue(c.Pid, out var p) && p.Name == c.Name && p.Started == c.Started)
                    system.SetPriority(c.Pid, c.Original);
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
