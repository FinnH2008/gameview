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
            options.Add(Entry("limit", T("Bildraten-Limit: ") + (t.FrameLimit == 0 ? T("aus") : t.FrameLimit.ToString()),
                x => x.FrameLimit = Tuning.Limits[(Array.IndexOf(Tuning.Limits, x.FrameLimit) + 1) % Tuning.Limits.Length]));
        if (Tuning.CanUpscale(kind))
            options.Add(Entry("fsr", T("Hochskalieren (FSR): ") + (t.Upscaling ? T("an") : T("aus")), x => x.Upscaling = !x.Upscaling));
        options.Add(Entry("hud", T("Leistungsanzeige: ") + (t.Overlay ? T("an") : T("aus")), x => x.Overlay = !x.Overlay));
        if (recipes.Count > 1)
            options.Add(Entry("recipe", T("Start: ") + Tuning.RecipeOf(kind, t).Name, x => { x.Recipe = (x.Recipe + 1) % recipes.Count; x.Proven = false; }));
        if (kind == TuneKind.LinuxSteam)
            options.Add(Option(T("Startoptionen für Steam kopieren"), null, async () =>
            {
                var line = Tuning.LaunchOptions(Model.TuneEnvironment(g));
                if (TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard) await clipboard.SetTextAsync(line);
                Toast(T("Kopiert. In Steam: Spiel › Eigenschaften › Startoptionen einfügen."));
            }, "copy"));
        options.Add(Option(T("Fertig"), "check", Close));

        me = Push(Card(T("Leistung"), TuningText(kind, t), 820, options.ToArray()), Close);
        if (focus is not null) Nav.FocusKey(focus);
    }

    private string TuningText(TuneKind kind, GameTuning t)
    {
        var lines = new List<string>();
        if (t.Measured.Count > 0)
        {
            var best = t.Measured.MaxBy(m => m.Low)!;
            lines.Add(T("Beim Spielen gemessen:"));
            lines.AddRange(t.Measured.OrderByDescending(m => m.Low).Take(4).Select(m =>
                T($"{Tuning.Label(kind, m.Key)}: {m.Fps:N0} Bilder/s, in schwachen Momenten {m.Low:N0}{(m == best && t.Measured.Count > 1 ? "  ✓" : "")}")));
        }
        else if (Tuning.CanMeasure(kind))
            lines.Add(Model.HasMeter ? T("Gameview misst beim Spielen mit. Ab etwa zwei Minuten steht hier das Ergebnis.")
                : T("Zum Messen das Paket „mangohud“ installieren."));
        if (kind == TuneKind.LinuxSteam) lines.Add(T("Steam startet selbst: Nach einer Änderung die Startoptionen neu kopieren."));
        if (Tuning.CanUpscale(kind) && t.Upscaling) lines.Add(T("FSR wirkt, wenn im Spiel eine kleinere Auflösung als die des Bildschirms eingestellt ist (GE-Proton)."));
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
        var what = seconds > 0 ? T($"war nach {seconds} Sekunden wieder zu") : T("ist nicht aufgetaucht");
        Ask($"{g.Title} {what}", next == 0
                ? T("Alle Start-Einstellungen sind durchprobiert. Ich kann wieder mit „Standard“ anfangen.")
                : T($"Lief es nicht richtig? Dann probiere ich beim nächsten Start: {recipes[next].Name}."),
            (next == 0 ? T("Zurück auf Standard") : T("Anders probieren"), () => Model.ChangeTuning(g, x => x.Recipe = next)),
            (T("War in Ordnung"), () => Model.ChangeTuning(g, x => x.Proven = true)));
    }
}
