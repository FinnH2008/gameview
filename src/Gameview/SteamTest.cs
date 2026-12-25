using System.Diagnostics;
using Gameview.Core.Compat;
using Gameview.Core.Host;

namespace Gameview;

/// <summary>
/// Prüft auf einem echten Mac, ob sich Windows-Steam einrichten lässt und sein Fenster erscheint:
/// Gameview --steam-test ordner
/// </summary>
internal static class SteamTest
{
    public static async Task<int> Run(string[] args)
    {
        var folder = Directory.CreateDirectory(args.FirstOrDefault(a => !a.StartsWith("--")) ?? "steamtest").FullName;
        var log = Path.Combine(folder, "ergebnis.txt");
        void Say(string line)
        {
            Console.WriteLine(line);
            File.AppendAllText(log, line + "\n");
        }
        try
        {
            if (UnixGames.Default().WindowsSteam is not { Available: true } steam) { Say("FEHLER Diese Fassung bringt die Anpassung für Steam nicht mit"); return 1; }
            var last = "";
            await steam.Install(new Progress<(string Step, int Percent)>(p => { if (p.Step != last) Say("INFO   " + (last = p.Step)); }));
            Say("OK     Steam ist installiert");
            var output = Path.Combine(folder, "steam.log");
            var gate = new Lock();
            void Keep(object _, DataReceivedEventArgs e) { if (e.Data is { } line) lock (gate) File.AppendAllText(output, line + "\n"); }
            Process Start()
            {
                var info = steam.Command(steam.Exe);
                info.Environment["WINEDEBUG"] = "err+all";
                info.RedirectStandardError = info.RedirectStandardOutput = true;
                var started = Process.Start(info)!;
                started.ErrorDataReceived += Keep;
                started.OutputDataReceived += Keep;
                started.BeginErrorReadLine();
                started.BeginOutputReadLine();
                return started;
            }
            var process = Start();
            var restarts = 0;

            var system = new RealSystem();
            var patched = false;
            // Steam aktualisiert sich beim ersten Start selbst, erst danach kommt sein Browser
            for (var minute = 1; minute <= 10; minute++)
            {
                await Task.Delay(TimeSpan.FromSeconds(60));
                var programs = system.Pids().Select(system.PathOf).OfType<string>().Where(p => p.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                    .Select(Path.GetFileName).Distinct().ToList();
                using (var ps = Process.Start(new ProcessStartInfo("ps", "-axww -o command=") { RedirectStandardOutput = true })!)
                    patched |= (await ps.StandardOutput.ReadToEndAsync()).Split('\n').Any(l => l.Contains("steamwebhelper") && l.Contains("--in-process-gpu"));
                Process.Start("screencapture", ["-x", Path.Combine(folder, $"bild{minute}.png")]).WaitForExit();
                Say($"INFO   Minute {minute}: {string.Join(", ", programs)}; Browser angepasst: {patched}");
                if (patched && minute >= 5) break;
                // Ende 42 heißt: Steam startet sich nach einem Update selbst neu, da darf kein zweites dazukommen
                if (process.HasExited && process.ExitCode != 42 && !programs.Contains("steam.exe") && restarts < 3)
                {
                    Say($"INFO   Steam hat sich beendet (Ende {process.ExitCode}), neuer Start {++restarts}");
                    process.Dispose();
                    process = Start();
                }
            }
            // Zum Nachsehen: was läuft, was Wine gemeldet hat, was Steam selbst aufschreibt, und wie der Schirm aussieht
            Say($"INFO   steam.exe beendet: {(process.HasExited ? "ja, Ende " + process.ExitCode : "nein")}");
            using (var ps = Process.Start(new ProcessStartInfo("ps", "-axww -o pid=,command=") { RedirectStandardOutput = true })!)
                foreach (var line in (await ps.StandardOutput.ReadToEndAsync()).Split('\n'))
                    if (line.Contains("wine", StringComparison.OrdinalIgnoreCase) || line.Contains(".exe", StringComparison.OrdinalIgnoreCase))
                        Say($"PS     {line.Trim()} => {(int.TryParse(line.Trim().Split(' ')[0], out var pid) ? system.PathOf(pid) : null)}");
            void Tail(string label, string file, int count)
            {
                if (!File.Exists(file)) { Say($"{label} fehlt: {file}"); return; }
                lock (gate) foreach (var line in File.ReadLines(file).TakeLast(count)) Say($"{label} {line}");
            }
            if (File.Exists(output))
                lock (gate)
                {
                    var all = File.ReadAllLines(output);
                    foreach (var line in all.Where(l => !l.Contains("fixme:") && !l.Contains("[mvk")).TakeLast(20)) Say("CRASH  zuletzt: " + line);
                    var crashes = all.Count(l => l.Contains("Unhandled "));
                    Say($"INFO   Abstürze laut Wine: {crashes}");
                    var first = Array.FindIndex(all, l => l.Contains("Unhandled "));
                    if (first >= 0) foreach (var line in all.Skip(first).Where(l => !l.Contains("fixme:")).Take(45)) Say("CRASH  " + line);
                }
            foreach (var name in new[] { "bootstrap_log.txt", "webhelper.txt", "cef_log.txt" })
                Tail("STEAM ", Path.Combine(steam.Root, "logs", name), 30);
            Say($"{(patched ? "OK    " : "FEHLER")} Steams Browser läuft mit der Anpassung");
            return patched ? 0 : 1;
        }
        catch (Exception e) { Say("FEHLER " + e); return 1; }
    }
}
