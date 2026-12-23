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
            var info = steam.Command(steam.Exe);
            info.Environment["WINEDEBUG"] = "err+all";
            info.RedirectStandardError = info.RedirectStandardOutput = true;
            using var process = Process.Start(info)!;
            var gate = new Lock();
            void Keep(object _, DataReceivedEventArgs e) { if (e.Data is { } line) lock (gate) File.AppendAllText(output, line + "\n"); }
            process.ErrorDataReceived += Keep;
            process.OutputDataReceived += Keep;
            process.BeginErrorReadLine();
            process.BeginOutputReadLine();

            var system = new RealSystem();
            var patched = false;
            // Steam aktualisiert sich beim ersten Start selbst, erst danach kommt sein Browser
            for (var minute = 1; minute <= 8; minute++)
            {
                await Task.Delay(TimeSpan.FromSeconds(60));
                var programs = system.Pids().Select(system.PathOf).OfType<string>().Where(p => p.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                    .Select(Path.GetFileName).Distinct().ToList();
                using (var ps = Process.Start(new ProcessStartInfo("ps", "-axww -o command=") { RedirectStandardOutput = true })!)
                    patched |= (await ps.StandardOutput.ReadToEndAsync()).Split('\n').Any(l => l.Contains("steamwebhelper") && l.Contains("--in-process-gpu"));
                Process.Start("screencapture", ["-x", Path.Combine(folder, $"bild{minute}.png")]).WaitForExit();
                Say($"INFO   Minute {minute}: {string.Join(", ", programs)}; Browser angepasst: {patched}");
                if (patched && minute >= 5) break;
            }
            Say($"{(patched ? "OK    " : "FEHLER")} Steams Browser läuft mit der Anpassung");
            return patched ? 0 : 1;
        }
        catch (Exception e) { Say("FEHLER " + e); return 1; }
    }
}
