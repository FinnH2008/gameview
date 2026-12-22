using System.Diagnostics;
using Gameview.Core;
using Gameview.Core.Host;
using Gameview.Core.Library;

namespace Gameview;

/// <summary>
/// Prüft auf einem echten Windows die Teile, die sich nicht nachstellen lassen:
/// Gameview.exe --selftest ergebnis.txt [spiel.exe]
/// </summary>
internal static class SelfTest
{
    public static int Run(string[] args)
    {
        var files = args.Where(a => !a.StartsWith("--")).ToArray();
        var log = new List<string>();
        var failed = false;
        void Check(string name, bool ok, object? detail = null) { failed |= !ok; log.Add($"{(ok ? "OK    " : "FEHLER")} {name}  {detail}"); }

        try
        {
            var system = new RealSystem();
            var store = new ConfigStore(null);
            var scan = GameLibrary.Scan(GameLibrary.DefaultScanners(), store.Data);
            Check("Suche ohne Fehler", scan.Errors.Count == 0, string.Join("; ", scan.Errors));
            foreach (var g in scan.Games) log.Add($"SPIEL  {g.Id} | {g.Title} | {g.LaunchTarget} {g.LaunchArgs}");

            WindowsTools.CpuUsage();
            Thread.Sleep(300);
            Check("CPU", WindowsTools.CpuUsage() is >= 0 and <= 100, WindowsTools.CpuUsage());
            Check("RAM", WindowsTools.Memory() is { TotalGb: > 0.5 }, WindowsTools.Memory());
            Check("Eigener Pfad", string.Equals(system.PathOf(Environment.ProcessId), Environment.ProcessPath, StringComparison.OrdinalIgnoreCase), system.PathOf(Environment.ProcessId));
            Check("Symbol", WindowsTools.ExtractIcon(Environment.ProcessPath!) is { Pixels: var px } && px.Any(b => b != 0));

            var plan = system.GetPowerPlan();
            log.Add($"INFO   Energieplan {plan}");
            var optimizer = new Optimizer(system, store);
            optimizer.Sync(true);
            log.Add("INFO   " + string.Join(", ", optimizer.Actions));
            optimizer.Sync(false);
            Check("Energieplan wiederhergestellt", system.GetPowerPlan() == plan, system.GetPowerPlan());

            using (var pads = new Gamepads()) { pads.Poll(true); Check("SDL geladen", pads.Ready); }

            if (files.Length > 1)
            {
                var game = new Game { Id = "test", Store = "Eigene", Title = "Test", Launch = LaunchKind.Exe, LaunchTarget = files[1], Folders = [Path.GetDirectoryName(files[1])!] };
                var session = new GameSession(system, optimizer, store) { Interval = TimeSpan.FromMilliseconds(300), DetectTimeout = TimeSpan.FromSeconds(15) };
                SessionEnd? end = null;
                var ran = false;
                session.Changed += () => ran |= session.Phase == SessionPhase.Running;
                session.Ended += (_, e, m) => { end = e; if (m is not null) log.Add(m); };
                var clock = Stopwatch.StartNew();
                session.Start(game).Wait(TimeSpan.FromSeconds(40));
                Check("Spiel gestartet, erkannt und Ende bemerkt", ran && end == SessionEnd.Finished, $"{end} nach {clock.Elapsed.TotalSeconds:N1}s");
            }
        }
        catch (Exception e) { Check("Unerwarteter Fehler", false, e); }

        File.WriteAllLines(files.Length > 0 ? files[0] : "selftest.txt", log);
        return failed ? 1 : 0;
    }
}
