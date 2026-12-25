using Gameview.Core;
using Gameview.Core.Compat;

namespace Gameview;

/// <summary>Leistung je Spiel: Einstellungen, Messungen und der Start-Doktor.</summary>
public sealed partial class AppModel
{
    /// <summary>Für Tests und Bildschirmfotos, sonst bestimmt das System die Art.</summary>
    internal Func<Game, TuneKind>? TuneKindOverride { get; set; }
    /// <summary>MangoHud misst die Bildraten.</summary>
    internal bool HasMeter { get; set; } = OperatingSystem.IsLinux() && WindowsRunner.Which("mangohud") is not null;

    public TuneKind TuneKindOf(Game g)
    {
        if (TuneKindOverride is { } forced) return forced(g);
        if (Unix is not { } unix || !g.Installed || g.Emulator is not null) return TuneKind.None;
        if (g.Id.StartsWith("steam:"))
            // Auf dem Mac läuft Steam weiter und reicht nichts an das Spiel durch
            return OperatingSystem.IsLinux() ? TuneKind.LinuxSteam : TuneKind.None;
        if (unix.WindowsSteam is { } steam && g.Prefix == steam.Prefix) return TuneKind.None;
        if (!g.WindowsProgram) return OperatingSystem.IsLinux() && g.Launch == LaunchKind.Exe ? TuneKind.LinuxNative : TuneKind.None;
        if (OperatingSystem.IsMacOS()) return TuneKind.MacWine;
        return unix.Runner.Current?.StartsWith("Proton") == true ? TuneKind.Proton : TuneKind.LinuxWine;
    }

    private static string LogsOf(Game g) => Path.Combine(UnixGames.DefaultData, "perf", string.Concat(g.Id.Select(c => char.IsAsciiLetterOrDigit(c) || c == '-' ? c : '_')));

    public GameTuning TuningOf(Game g) => Config.Tuning.TryGetValue(g.Id, out var t) ? t : new GameTuning();

    public void ChangeTuning(Game g, Action<GameTuning> change) => Store.Update(c =>
    {
        if (!c.Tuning.TryGetValue(g.Id, out var t)) c.Tuning[g.Id] = t = new GameTuning();
        change(t);
    });

    public IReadOnlyDictionary<string, string> TuneEnvironment(Game g)
    {
        var kind = TuneKindOf(g);
        var t = TuningOf(g);
        string? logs = null;
        if (HasMeter && Tuning.CanMeasure(kind))
        {
            logs = LogsOf(g);
            // MangoHud legt den Ordner nicht selbst an
            Directory.CreateDirectory(Path.Combine(logs, Tuning.Key(kind, t)));
        }
        return Tuning.Environment(kind, t, logs);
    }

    public void CollectMeasurements(Game g)
    {
        if (Demo || !Tuning.CanMeasure(TuneKindOf(g)) || !Directory.Exists(LogsOf(g))) return;
        ChangeTuning(g, t => Tuning.Collect(LogsOf(g), t));
    }
}
