using System.Diagnostics;

namespace Gameview.Core.Host;

public enum SessionPhase { Idle, Starting, Running }
public enum SessionEnd { Finished, NotDetected, Cancelled, Failed }

/// <summary>Startet ein Spiel und beobachtet dessen Prozesse, bis es beendet ist.</summary>
public sealed class GameSession(ISystem system, Optimizer optimizer, ConfigStore store)
{
    public TimeSpan Interval { get; init; } = TimeSpan.FromSeconds(2);
    /// <summary>Großzügig, weil Launcher vor dem Spielstart oft erst noch Updates laden.</summary>
    public TimeSpan DetectTimeout { get; init; } = TimeSpan.FromMinutes(4);
    /// <summary>So viele leere Prüfungen, bis das Spiel als beendet gilt (Startprogramme wechseln den Prozess).</summary>
    public int EmptyChecks { get; init; } = 3;

    /// <summary>Solange auf das Spiel gewartet wird, öfter nachsehen.</summary>
    private static readonly TimeSpan Quick = TimeSpan.FromMilliseconds(700);

    public TimeSpan CatchUpInterval { get; init; } = TimeSpan.FromSeconds(20);

    private CancellationTokenSource? _cancel;
    private volatile IReadOnlyList<int> _pids = [];

    /// <summary>Beginn der laufenden Runde.</summary>
    public DateTime? RunningSince { get; private set; }
    public Game? Game { get; private set; }
    /// <summary>So lange lief das zuletzt beendete Spiel, 0 wenn es nie auftauchte.</summary>
    public long LastRunSeconds { get; private set; }
    public SessionPhase Phase { get; private set; }
    public IReadOnlyList<int> Pids => _pids;

    public event Action? Changed;
    public event Action<Game, SessionEnd, string?>? Ended;

    /// <summary>true, wenn das Spiel nicht über Gameview gestartet wurde.</summary>
    public bool External { get; private set; }

    public Task Start(Game game) => Run(game, false);

    /// <summary>Begleitet ein Spiel, das schon läuft.</summary>
    public Task Attach(Game game) => Run(game, true);

    private async Task Run(Game game, bool external)
    {
        if (Phase != SessionPhase.Idle) return;
        Game = game;
        External = external;
        Phase = SessionPhase.Starting;
        _pids = [];
        LastRunSeconds = 0;
        using var cancel = _cancel = new CancellationTokenSource();
        if (!external) Changed?.Invoke();

        var end = SessionEnd.Failed;
        string? error = null;
        try
        {
            end = await Task.Run(() => Watch(game, external, cancel.Token));
        }
        catch (OperationCanceledException) { end = SessionEnd.Cancelled; }
        catch (Exception e) { error = e.Message; }
        finally
        {
            _cancel = null;
            _pids = [];
            RunningSince = null;
            Phase = SessionPhase.Idle;
            Game = null;
            await Task.Run(() => optimizer.Sync(false));
        }
        Changed?.Invoke();
        Ended?.Invoke(game, end, error);
    }

    /// <summary>Beendet nur die Überwachung, nicht das Spiel.</summary>
    public void StopWatching() => _cancel?.Cancel();

    public void CloseGame(bool force)
    {
        foreach (var pid in _pids)
        {
            if (force) system.Kill(pid); else system.RequestClose(pid);
        }
    }

    private async Task<SessionEnd> Watch(Game game, bool external, CancellationToken cancel)
    {
        optimizer.CloseSelectedApps();
        optimizer.Sync(true);
        if (!external) system.Launch(game);
        store.Update(c => Stats(c, game).LastPlayed = DateTime.UtcNow);
        if (game.Folders.Count == 0) return SessionEnd.NotDetected;

        var clock = Stopwatch.StartNew();
        while ((_pids = Find(game)).Count == 0)
        {
            if (external || clock.Elapsed > DetectTimeout) return SessionEnd.NotDetected;
            await Task.Delay(Interval < Quick ? Interval : Quick, cancel);
        }

        RunningSince = DateTime.UtcNow;
        Phase = SessionPhase.Running;
        Changed?.Invoke();
        var boosted = new HashSet<int>();
        var empty = 0;
        var caughtUp = 0L;
        clock.Restart();
        try
        {
            while (empty < EmptyChecks)
            {
                if (store.Data is { BoostGameFirst: true, BoostMode: not BoostMode.Off })
                {
                    foreach (var pid in _pids.Where(boosted.Add)) system.SetPriority(pid, ProcessPriorityClass.AboveNormal);
                }
                system.StayAwake();
                if (clock.ElapsedMilliseconds - caughtUp > CatchUpInterval.TotalMilliseconds) { caughtUp = clock.ElapsedMilliseconds; optimizer.CatchUp(); }
                await Task.Delay(Interval, cancel);
                _pids = Find(game);
                empty = _pids.Count == 0 ? empty + 1 : 0;
            }
            return SessionEnd.Finished;
        }
        finally
        {
            var seconds = (long)(clock.Elapsed - Interval * empty).TotalSeconds;
            LastRunSeconds = Math.Max(0, seconds);
            store.Update(c =>
            {
                var s = Stats(c, game);
                s.Seconds = Math.Max(s.Seconds, game.PlaySeconds) + Math.Max(0, seconds);
                s.LastPlayed = DateTime.UtcNow;
                PlayDiary.Add(c, game.Id, DateTime.Now, seconds);
            });
        }
    }

    private static GameStats Stats(Config c, Game g) =>
        c.Stats.TryGetValue(g.Id, out var s) ? s : c.Stats[g.Id] = new GameStats();

    private List<int> Find(Game game) => system.Pids()
        .Where(pid => system.PathOf(pid) is { } path && game.Folders.Any(f => IsInside(path, f)))
        .ToList();

    public static bool IsInside(string path, string folder)
    {
        static string N(string s) => s.Replace('/', '\\');
        return N(path).StartsWith(N(folder).TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase);
    }
}
