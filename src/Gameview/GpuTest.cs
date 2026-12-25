using System.Diagnostics;
using System.Text;
using Avalonia.Controls;
using Avalonia.Threading;

namespace Gameview;

/// <summary>
/// Misst auf dem echten Rechner, was das Zeichnen kostet: Gameview --demo --intro --gputest ergebnis.txt [sekunden]
/// Nennt die Grafikkarte, die Übersetzungszeit jeder Welt und die längsten Hänger.
/// </summary>
internal static class GpuTest
{
    private static readonly List<(double At, string Place)> Frames = [];
    private static readonly Stopwatch Watch = Stopwatch.StartNew();
    private static bool _on;

    /// <summary>Vom Zeichen-Thread nach jedem Bild der Einführung.</summary>
    public static void Note(string place)
    {
        if (!_on) return;
        lock (Frames) Frames.Add((Watch.Elapsed.TotalSeconds, place));
    }

    public static void Start(Window window, MainView view, string[] args)
    {
        var at = Array.IndexOf(args, "--gputest");
        if (at < 0 || at + 1 >= args.Length) return;
        _on = true;
        var file = args[at + 1];
        var seconds = at + 2 < args.Length && double.TryParse(args[at + 2], out var s) ? s : 40;
        var began = Watch.Elapsed.TotalSeconds;
        DispatcherTimer.RunOnce(() =>
        {
            File.WriteAllText(file, Report(began));
            window.Close();
        }, TimeSpan.FromSeconds(seconds));
    }

    private static string Report(double began)
    {
        var text = new StringBuilder();
        text.AppendLine($"Karten: {string.Join(" | ", Graphics.Cards.Select(c => $"{c.Name} ({c.Memory >> 20} MB)"))}");
        text.AppendLine($"Gezeichnet mit: {Graphics.Summary}, Grafikkarte benutzt: {Graphics.Used}, Speichergrenze {Graphics.Limit >> 20} MB");
        text.AppendLine($"Welten übersetzt: {string.Join(", ", Worlds.Took.OrderByDescending(t => t.Value).Select(t => $"{t.Key} {t.Value:0.00}s"))}");
        text.AppendLine($"Zusammen {Worlds.Took.Values.Sum():0.0}s, nutzbar {Worlds.All.Count(Worlds.Knows)} von {Worlds.All.Length}");
        lock (Frames)
        {
            if (Frames.Count == 0) return text.AppendLine("Kein einziges Bild").ToString();
            text.AppendLine($"Fenster offen nach {began:0.0}s, erstes Bild nach {Frames[0].At:0.0}s, {Frames.Count} Bilder");
            var gaps = Frames.Zip(Frames.Skip(1), (a, b) => (a.At, Gap: b.At - a.At, b.Place)).ToList();
            text.AppendLine($"Längste Pausen: {string.Join(", ", gaps.OrderByDescending(g => g.Gap).Take(12).Select(g => $"{g.Gap * 1000:0}ms bei {g.At - Frames[0].At:0.0}s ({g.Place})"))}");
            foreach (var second in gaps.GroupBy(g => (int)(g.At - Frames[0].At) / 5))
            {
                var sorted = second.Select(g => g.Gap).Order().ToArray();
                text.AppendLine($"  {second.Key * 5,3}s: {sorted.Length / 5.0,5:0.0} Bilder/s, Mitte {sorted[sorted.Length / 2] * 1000:0}ms, schlechtestes {sorted[^1] * 1000:0}ms");
            }
        }
        return text.ToString();
    }
}
