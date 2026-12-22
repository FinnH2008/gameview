using System.Diagnostics;
using Gameview.Core;
using Gameview.Core.Host;

namespace Gameview.Tests;

public sealed class HostTests
{
    private readonly FakeSystem _s = new();
    private readonly ConfigStore _c = new(null);
    private static readonly Game G = new() { Id = "g", Store = "s", Title = "Spiel", Launch = LaunchKind.Exe, LaunchTarget = "", Folders = [@"C:\Spiele\Eins"] };

    [Fact]
    public void Optimierer_stellt_alles_wieder_her()
    {
        var plan = _s.Plan;
        _s.List[1] = new() { Name = "chrome" };
        _s.List[2] = new() { Name = "chrome", Priority = ProcessPriorityClass.Idle };
        _s.List[3] = new() { Name = "svchost" };
        var o = new Optimizer(_s, _c);
        o.Sync(true); o.Sync(true);
        Assert.Equal(Optimizer.HighPerformance, _s.Plan);
        Assert.Equal((ProcessPriorityClass.Idle, true), (_s.List[1].Priority, _s.List[1].Throttled));
        Assert.Equal(ProcessPriorityClass.Idle, _s.List[2].Priority);
        Assert.Equal(ProcessPriorityClass.Normal, _s.List[3].Priority);
        Assert.Equal(2, o.Actions.Count);
        o.Sync(false);
        Assert.Equal(plan, _s.Plan);
        Assert.Equal((ProcessPriorityClass.Normal, false), (_s.List[1].Priority, _s.List[1].Throttled));
        Assert.Null(_c.Data.Snapshot);
    }

    [Fact]
    public void Notebook_ohne_Hoechstleistungsplan_nutzt_den_Energiemodus()
    {
        var mode = Guid.Empty;
        (_s.HasHighPerformance, _s.Mode) = (false, mode);
        var o = new Optimizer(_s, _c);
        o.Sync(true);
        Assert.Equal(Optimizer.BestPerformance, _s.Mode);
        new Optimizer(_s, _c).Recover(); // auch nach einem Absturz
        Assert.Equal(mode, _s.Mode);
        Assert.Null(_c.Data.Snapshot);
    }

    [Fact]
    public void Immer_bremst_nur_im_Spiel_stark_und_erfasst_neue_Programme()
    {
        _c.Update(c => c.BoostMode = BoostMode.Always);
        _s.List[1] = new() { Name = "chrome" };
        var o = new Optimizer(_s, _c);
        o.Sync(false);
        Assert.Equal((ProcessPriorityClass.BelowNormal, false), (_s.List[1].Priority, _s.List[1].Throttled));
        o.Sync(true);
        Assert.Equal((ProcessPriorityClass.Idle, true), (_s.List[1].Priority, _s.List[1].Throttled));
        _s.List[2] = new() { Name = "chrome" };
        o.CatchUp();
        Assert.Equal((ProcessPriorityClass.Idle, true), (_s.List[2].Priority, _s.List[2].Throttled));
        Assert.Contains("2 Hintergrundprozesse gedrosselt", o.Actions);
        o.Sync(false);
        Assert.All([_s.List[1], _s.List[2]], p => Assert.Equal((ProcessPriorityClass.BelowNormal, false), (p.Priority, p.Throttled)));
        o.Stop();
        Assert.All([_s.List[1], _s.List[2]], p => Assert.Equal(ProcessPriorityClass.Normal, p.Priority));
    }

    [Fact]
    public async Task Aussen_gestartetes_Spiel_wird_begleitet_ohne_es_zu_starten()
    {
        Game[] games = [G];
        var watcher = new GameWatcher(_s, _c);
        _s.List[1] = new() { Name = "crash", Path = @"C:\Spiele\Eins\UnityCrashHandler64.exe" };
        _s.List[2] = new() { Name = "fremd", Path = @"C:\Spiele\Einsteiger\x.exe" };
        Assert.Null(watcher.Check(games));
        _s.List[7] = new() { Name = "spiel", Path = @"C:\Spiele\Eins\spiel.exe" };
        Assert.Same(G, watcher.Check(games));

        _s.OnLaunch = _ => Assert.Fail("darf nicht gestartet werden");
        var o = new Optimizer(_s, _c); var session = Session(o);
        SessionEnd? end = null; var boosted = false;
        session.Changed += () => boosted |= session.Phase == SessionPhase.Running && session.External && o.Active;
        session.Ended += (_, e, _) => end = e;
        _s.List.Remove(1);
        var run = session.Attach(G);
        await Task.Delay(60);
        lock (_s.List) _s.List.Remove(7);
        await run.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.True(boosted);
        Assert.Equal(SessionEnd.Finished, end);
        Assert.Equal(ProcessPriorityClass.Normal, _s.List[2].Priority);
    }

    [Fact]
    public void Erkennung_laesst_sich_abschalten_und_uebergehen()
    {
        Game[] games = [G];
        _s.List[7] = new() { Name = "spiel", Path = @"C:\Spiele\Eins\spiel.exe" };
        _c.Update(c => c.DetectGames = false);
        Assert.Null(new GameWatcher(_s, _c).Check(games));
        _c.Update(c => { c.DetectGames = true; c.NoDetect.Add("g"); });
        Assert.Null(new GameWatcher(_s, _c).Check(games));
        _c.Update(c => c.NoDetect.Clear());
        var watcher = new GameWatcher(_s, _c);
        watcher.Skip();
        Assert.Null(watcher.Check(games));
        Assert.Null(watcher.Check([G])); // auch nach einem neuen Suchlauf
        _s.List[8] = new() { Name = "spiel", Path = @"C:\Spiele\Eins\spiel.exe" };
        Assert.Same(G, watcher.Check(games));
        var shared = new Game { Id = "m", Store = "Eigene", Title = "M", Launch = LaunchKind.Exe, LaunchTarget = "", Folders = [@"C:\Users\a\Downloads"] };
        _s.List[9] = new() { Name = "x", Path = @"C:\Users\a\Downloads\x.exe" };
        Assert.Null(new GameWatcher(_s, _c).Check([shared]));
    }

    [Fact]
    public void Nach_Absturz_wird_aufgeraeumt_aber_nur_beim_selben_Prozess()
    {
        var plan = _s.Plan;
        _s.List[1] = new() { Name = "chrome" };
        _s.List[2] = new() { Name = "firefox" };
        new Optimizer(_s, _c).Sync(true);
        _s.List[2] = new() { Name = "firefox", Started = DateTime.UnixEpoch.AddDays(1), Priority = ProcessPriorityClass.Idle };
        new Optimizer(_s, _c).Recover();
        Assert.Equal(plan, _s.Plan);
        Assert.Equal(ProcessPriorityClass.Normal, _s.List[1].Priority);
        Assert.Equal(ProcessPriorityClass.Idle, _s.List[2].Priority);
    }

    [Fact]
    public void Eigene_Planwahl_waehrend_des_Spiels_bleibt()
    {
        var o = new Optimizer(_s, _c);
        o.Sync(true);
        var mine = _s.Plan = Guid.NewGuid();
        o.Sync(false);
        Assert.Equal(mine, _s.Plan);
    }

    [Fact]
    public void Ohne_Hoechstleistungsplan_und_bei_Aus()
    {
        _s.HasHighPerformance = false;
        var o = new Optimizer(_s, _c);
        o.Sync(true);
        Assert.Empty(o.Actions);
        Assert.Null(_c.Data.Snapshot);
        _s.HasHighPerformance = true;
        _c.Update(c => c.BoostMode = BoostMode.Off);
        o.Refresh(true);
        Assert.False(o.Active);
        Assert.NotEqual(Optimizer.HighPerformance, _s.Plan);
    }

    [Fact]
    public void Schliesst_nur_ausgewaehlte_bekannte_Programme()
    {
        _s.List[1] = new() { Name = "Discord" }; _s.List[2] = new() { Name = "chrome" }; _s.List[3] = new() { Name = "lsass" };
        _c.Update(c => c.CloseApps = ["discord", "lsass"]);
        Assert.Equal(1, new Optimizer(_s, _c).CloseSelectedApps());
        Assert.True(_s.List[1].Closed);
        Assert.False(_s.List[2].Closed || _s.List[3].Closed);
    }

    private GameSession Session(Optimizer o) => new(_s, o, _c) { Interval = TimeSpan.FromMilliseconds(10), DetectTimeout = TimeSpan.FromMilliseconds(150) };

    [Fact]
    public async Task Sitzung_erkennt_Start_Prozesswechsel_und_Ende()
    {
        var o = new Optimizer(_s, _c);
        var session = Session(o);
        _s.List[5] = new() { Name = "falsch", Path = @"C:\Spiele\Eins2\x.exe" };
        _s.OnLaunch = _ => Task.Run(async () =>
        {
            await Task.Delay(30);
            lock (_s.List) _s.List[7] = new() { Name = "start", Path = @"c:\spiele\eins\start.exe" };
            await Task.Delay(50);
            lock (_s.List) { _s.List.Remove(7); _s.List[8] = new() { Name = "spiel", Path = @"C:\Spiele\Eins\bin\spiel.exe" }; }
            await Task.Delay(100);
            lock (_s.List) _s.List.Remove(8);
        });
        var phases = new List<SessionPhase>(); SessionEnd? end = null; var boosted = false;
        session.Changed += () => { phases.Add(session.Phase); boosted |= session.Phase == SessionPhase.Running && o.Active; };
        session.Ended += (_, e, _) => end = e;
        await session.Start(G).WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal([SessionPhase.Starting, SessionPhase.Running, SessionPhase.Idle], phases);
        Assert.Equal(SessionEnd.Finished, end);
        Assert.True(boosted);
        Assert.False(o.Active);
        Assert.NotNull(_c.Data.Stats["g"].LastPlayed);
    }

    [Fact]
    public async Task Sitzung_ohne_Prozess_mit_Fehler_und_Abbruch()
    {
        var o = new Optimizer(_s, _c); var session = Session(o);
        (SessionEnd, string?)? end = null;
        session.Ended += (_, e, m) => end = (e, m);
        await session.Start(G);
        Assert.Equal(SessionEnd.NotDetected, end!.Value.Item1);
        _s.OnLaunch = _ => throw new InvalidOperationException("geht nicht");
        await session.Start(G);
        Assert.Equal((SessionEnd.Failed, "geht nicht"), end);
        _s.OnLaunch = null;
        var run = session.Start(G); session.StopWatching(); await run;
        Assert.Equal(SessionEnd.Cancelled, end!.Value.Item1);
        Assert.False(o.Active);
    }

    [Fact]
    public void Config_ueberlebt_defekte_Datei_und_Neustart()
    {
        using var t = new TempDir();
        var file = Path.Combine(t.Root, "a", "config.json");
        new ConfigStore(file).Update(c => { c.Skin = "ps5"; c.BoostMode = BoostMode.Always; c.Favorites.Add("x"); });
        var again = new ConfigStore(file).Data;
        Assert.Equal(("ps5", BoostMode.Always), (again.Skin, again.BoostMode));
        Assert.Contains("x", again.Favorites);
        File.WriteAllText(file, "{kaputt");
        Assert.Equal("xbox", new ConfigStore(file).Data.Skin);
        Assert.True(File.Exists(file + ".defekt"));
    }

    [Fact]
    public void Temp_loescht_nur_Altes_und_folgt_keinen_Verknuepfungen()
    {
        using var t = new TempDir(); using var outside = new TempDir();
        var now = DateTime.UtcNow.AddDays(30);
        var a = t.File("alt.tmp", "12345"); var b = t.File("sub/alt.tmp", "123");
        var fresh = t.File("neu.tmp"); File.SetLastWriteTimeUtc(fresh, now.AddDays(-1));
        var net = t.File(".net/Gameview/x.dll"); var foreign = outside.File("wichtig.txt");
        try { Directory.CreateSymbolicLink(Path.Combine(t.Root, "link"), outside.Root); } catch (IOException) { } // Windows ohne Entwicklermodus
        var cleaner = new TempCleaner(t.Root, () => now);
        Assert.Equal(new TempInfo(2, 8), cleaner.Measure());
        Assert.Equal(new TempInfo(2, 8), cleaner.Clean());
        Assert.False(File.Exists(a) || File.Exists(b));
        Assert.True(File.Exists(fresh) && File.Exists(net) && File.Exists(foreign));
    }
}
