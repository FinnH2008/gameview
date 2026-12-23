using Avalonia.Controls;
using Avalonia.Input.Platform;
using Gameview.Core;
using Gameview.Core.Compat;
using Gameview.Core.Host;

namespace Gameview;

public sealed partial class MainView
{
    /// <summary>Das Menü „Leistung“ eines Spiels.</summary>
    internal void ShowTuning(Game g, Action done, string? focus = null)
    {
        var kind = Model.TuneKindOf(g);
        Model.CollectMeasurements(g);
        var t = Model.TuningOf(g);
        Overlay? me = null;
        void Close() { Remove(me!); done(); }
        void Again(string key) { Remove(me!); ShowTuning(g, done, key); }
        Control Entry(string key, string label, Action<GameTuning> change) =>
            Option(label, null, () => { Model.ChangeTuning(g, change); Again(key); }, key);

        var options = new List<Control>();
        var recipes = Tuning.Recipes(kind);
        if (Tuning.CanLimit(kind))
            options.Add(Entry("limit", "Bildraten-Limit: " + (t.FrameLimit == 0 ? "aus" : t.FrameLimit.ToString()),
                x => x.FrameLimit = Tuning.Limits[(Array.IndexOf(Tuning.Limits, x.FrameLimit) + 1) % Tuning.Limits.Length]));
        if (Tuning.CanUpscale(kind))
            options.Add(Entry("fsr", "Hochskalieren (FSR): " + (t.Upscaling ? "an" : "aus"), x => x.Upscaling = !x.Upscaling));
        options.Add(Entry("hud", "Leistungsanzeige: " + (t.Overlay ? "an" : "aus"), x => x.Overlay = !x.Overlay));
        if (recipes.Count > 1)
            options.Add(Entry("recipe", "Start: " + Tuning.RecipeOf(kind, t).Name, x => { x.Recipe = (x.Recipe + 1) % recipes.Count; x.Proven = false; }));
        if (kind == TuneKind.LinuxSteam)
            options.Add(Option("Startoptionen für Steam kopieren", null, async () =>
            {
                var line = Tuning.LaunchOptions(Model.TuneEnvironment(g));
                if (TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard) await clipboard.SetTextAsync(line);
                Toast("Kopiert. In Steam: Spiel › Eigenschaften › Startoptionen einfügen.");
            }, "copy"));
        options.Add(Option("Fertig", "check", Close));

        me = Push(Card("Leistung", TuningText(kind, t), 820, options.ToArray()), Close);
        if (focus is not null) Nav.FocusKey(focus);
    }

    private string TuningText(TuneKind kind, GameTuning t)
    {
        var lines = new List<string>();
        if (t.Measured.Count > 0)
        {
            var best = t.Measured.MaxBy(m => m.Low)!;
            lines.Add("Beim Spielen gemessen:");
            lines.AddRange(t.Measured.OrderByDescending(m => m.Low).Take(4).Select(m =>
                $"{Tuning.Label(kind, m.Key)}: {m.Fps:N0} Bilder/s, in schwachen Momenten {m.Low:N0}{(m == best && t.Measured.Count > 1 ? "  ✓" : "")}"));
        }
        else if (Tuning.CanMeasure(kind))
            lines.Add(Model.HasMeter ? "Gameview misst beim Spielen mit. Ab etwa zwei Minuten steht hier das Ergebnis."
                : "Zum Messen das Paket „mangohud“ installieren.");
        if (kind == TuneKind.LinuxSteam) lines.Add("Steam startet selbst: Nach einer Änderung die Startoptionen neu kopieren.");
        if (Tuning.CanUpscale(kind) && t.Upscaling) lines.Add("FSR wirkt, wenn im Spiel eine kleinere Auflösung als die des Bildschirms eingestellt ist (GE-Proton).");
        return string.Join("\n", lines);
    }

    /// <summary>Nach dem Spielen: Messungen einsammeln, und wenn es gleich wieder zu war, anders probieren.</summary>
    internal void AfterPlaying(Game g, SessionEnd end)
    {
        Model.CollectMeasurements(g);
        var kind = Model.TuneKindOf(g);
        var recipes = Tuning.Recipes(kind);
        if (recipes.Count < 2 || end is not (SessionEnd.Finished or SessionEnd.NotDetected)) return;
        var t = Model.TuningOf(g);
        var seconds = Model.Session.LastRunSeconds;
        if (seconds >= Tuning.ProvenSeconds) { Model.ChangeTuning(g, x => x.Proven = true); return; }
        if (t.Proven || seconds >= Tuning.SuspectSeconds) return;

        var next = (t.Recipe + 1) % recipes.Count;
        var what = seconds > 0 ? $"war nach {seconds} Sekunden wieder zu" : "ist nicht aufgetaucht";
        Ask($"{g.Title} {what}", next == 0
                ? "Alle Start-Einstellungen sind durchprobiert. Ich kann wieder mit „Standard“ anfangen."
                : $"Lief es nicht richtig? Dann probiere ich beim nächsten Start: {recipes[next].Name}.",
            (next == 0 ? "Zurück auf Standard" : "Anders probieren", () => Model.ChangeTuning(g, x => x.Recipe = next)),
            ("War in Ordnung", () => Model.ChangeTuning(g, x => x.Proven = true)));
    }
}
