using System.Globalization;

namespace Gameview.Core.Compat;

/// <summary>Worauf ein Spiel läuft und was sich dabei einstellen lässt.</summary>
public enum TuneKind
{
    None,
    /// <summary>Von Gameview mit Proton gestartet.</summary>
    Proton,
    /// <summary>Von Gameview mit dem Wine eines Linux-Rechners gestartet.</summary>
    LinuxWine,
    /// <summary>Von Gameview direkt gestartet, ohne Wine.</summary>
    LinuxNative,
    /// <summary>Linux-Steam startet selbst: die Einstellungen gehen als Startoptionen dorthin.</summary>
    LinuxSteam,
    /// <summary>Game Porting Toolkit oder Wine auf dem Mac.</summary>
    MacWine
}

/// <summary>Eine Art, ein Spiel zu starten, wenn es sonst nicht läuft.</summary>
public sealed record Recipe(string Name, params (string Key, string Value)[] Variables);

/// <summary>Einstellungen für die Leistung eines Spiels.</summary>
public sealed class GameTuning
{
    public int FrameLimit { get; set; }
    public bool Upscaling { get; set; }
    public bool Overlay { get; set; }
    /// <summary>Stelle in <see cref="Tuning.Recipes"/>.</summary>
    public int Recipe { get; set; }
    /// <summary>Damit lief es schon einmal länger, dann wird nicht mehr gefragt.</summary>
    public bool Proven { get; set; }
    public List<Measurement> Measured { get; set; } = [];
}

/// <summary>Was eine Einstellung beim echten Spielen gebracht hat.</summary>
public sealed class Measurement
{
    /// <summary>Kurzform der Einstellungen, siehe <see cref="Tuning.Key"/>.</summary>
    public string Key { get; set; } = "";
    public double Fps { get; set; }
    /// <summary>Mittel der schwächsten fünf Prozent.</summary>
    public double Low { get; set; }
    public double Seconds { get; set; }
}

public static class Tuning
{
    public static readonly int[] Limits = [0, 30, 40, 60, 90, 120];

    public static IReadOnlyList<Recipe> Recipes(TuneKind kind) => kind switch
    {
        TuneKind.Proton =>
        [
            new(T("Standard")),
            new(T("Ohne schnelle Synchronisation"), ("PROTON_NO_NTSYNC", "1"), ("PROTON_NO_FSYNC", "1"), ("PROTON_NO_ESYNC", "1")),
            new(T("Ohne DirectX 12"), ("PROTON_NO_D3D12", "1")),
            new(T("OpenGL statt Vulkan"), ("PROTON_USE_WINED3D", "1"))
        ],
        TuneKind.LinuxWine => [new(T("Standard")), new(T("Ohne schnelle Synchronisation"), ("WINEFSYNC", "0"), ("WINEESYNC", "0"))],
        TuneKind.MacWine =>
        [
            new(T("Standard")),
            new(T("Ohne schnelle Synchronisation"), ("WINEMSYNC", "0"), ("WINEESYNC", "0")),
            new(T("Ohne AVX"), ("ROSETTA_ADVERTISE_AVX", "0"))
        ],
        _ => [new(T("Standard"))]
    };

    public static Recipe RecipeOf(TuneKind kind, GameTuning t)
    {
        var all = Recipes(kind);
        return all[t.Recipe >= 0 && t.Recipe < all.Count ? t.Recipe : 0];
    }

    public static bool CanMeasure(TuneKind kind) => kind is TuneKind.Proton or TuneKind.LinuxWine or TuneKind.LinuxNative or TuneKind.LinuxSteam;
    public static bool CanUpscale(TuneKind kind) => kind is TuneKind.Proton or TuneKind.LinuxSteam;
    /// <summary>Nur wo DXVK und vkd3d-proton sicher dabei sind.</summary>
    public static bool CanLimit(TuneKind kind) => kind is TuneKind.Proton or TuneKind.LinuxSteam;

    /// <summary>Unter diesem Namen werden Messungen einer Einstellung gesammelt.</summary>
    public static string Key(TuneKind kind, GameTuning t)
    {
        var parts = new List<string>();
        if (CanUpscale(kind) && t.Upscaling) parts.Add("fsr");
        if (CanLimit(kind) && t.FrameLimit > 0) parts.Add("limit" + t.FrameLimit);
        if (t.Recipe > 0 && t.Recipe < Recipes(kind).Count) parts.Add("start" + t.Recipe);
        return parts.Count == 0 ? "standard" : string.Join('-', parts);
    }

    public static string Label(TuneKind kind, string key) => string.Join(" + ", key.Split('-').Select(p =>
        p == "standard" ? T("Standard")
        : p == "fsr" ? "FSR"
        : p.StartsWith("limit") ? T($"{p[5..]}er-Limit")
        : p.StartsWith("start") && int.TryParse(p[5..], out var i) && i < Recipes(kind).Count ? Recipes(kind)[i].Name
        : p));

    /// <param name="logs">Ordner für Messungen dieses Spiels. Null, wenn nicht gemessen werden kann.</param>
    public static Dictionary<string, string> Environment(TuneKind kind, GameTuning t, string? logs)
    {
        var env = new Dictionary<string, string>();
        if (kind == TuneKind.None) return env;
        foreach (var (key, value) in RecipeOf(kind, t).Variables) env[key] = value;
        if (kind == TuneKind.MacWine)
        {
            if (t.Overlay) env["MTL_HUD_ENABLED"] = "1";
            return env;
        }
        if (CanUpscale(kind) && t.Upscaling) env["WINE_FULLSCREEN_FSR"] = "1";
        if (CanLimit(kind) && t.FrameLimit > 0)
        {
            var limit = t.FrameLimit.ToString(CultureInfo.InvariantCulture);
            env["DXVK_CONFIG"] = $"dxgi.maxFrameRate = {limit}; d3d9.maxFrameRate = {limit}";
            env["VKD3D_FRAME_RATE"] = limit;
        }
        if (logs is not null)
        {
            // Jede Einstellung schreibt in ihren eigenen Ordner, damit auch spät gelesene Messungen richtig zugeordnet werden
            env["MANGOHUD"] = "1";
            env["MANGOHUD_CONFIG"] = $"output_folder={Path.Combine(logs, Key(kind, t))},autostart_log=45,log_interval=500"
                + (CanLimit(kind) && t.FrameLimit > 0 ? $",fps_limit={t.FrameLimit}" : "") + (t.Overlay ? "" : ",no_display");
        }
        else if (t.Overlay) env["DXVK_HUD"] = "fps,frametimes";
        return env;
    }

    /// <summary>Zeile für Steam: Eigenschaften › Startoptionen.</summary>
    public static string LaunchOptions(IReadOnlyDictionary<string, string> env) =>
        string.Join(' ', env.Select(p => $"{p.Key}=\"{p.Value}\"").Append("%command%"));

    /// <summary>Liest eine Messdatei von MangoHud. Null, wenn zu kurz gespielt wurde.</summary>
    public static Measurement? ReadLog(IEnumerable<string> lines)
    {
        var fps = new List<double>();
        int column = -1, elapsed = -1;
        double nanoseconds = 0;
        foreach (var line in lines)
        {
            var cells = line.Split(',');
            if (column < 0)
            {
                if (cells[0] == "fps") (column, elapsed) = (0, Array.IndexOf(cells, "elapsed"));
                continue;
            }
            if (!double.TryParse(cells[column], NumberStyles.Float, CultureInfo.InvariantCulture, out var value) || value <= 0) continue;
            fps.Add(value);
            if (elapsed >= 0 && elapsed < cells.Length && double.TryParse(cells[elapsed], NumberStyles.Float, CultureInfo.InvariantCulture, out var at)) nanoseconds = at;
        }
        // Unter einer Minute sagt die Zahl nichts
        if (fps.Count < 120) return null;
        fps.Sort();
        return new Measurement { Fps = fps.Average(), Low = fps.Take(Math.Max(1, fps.Count / 20)).Average(), Seconds = nanoseconds / 1e9 };
    }

    /// <summary>Neue Messdateien eines Spiels einsammeln und wegräumen. Gleiche Einstellungen werden nach Dauer gewichtet.</summary>
    public static int Collect(string logs, GameTuning t)
    {
        if (!Directory.Exists(logs)) return 0;
        var found = 0;
        foreach (var folder in Directory.EnumerateDirectories(logs))
        {
            foreach (var file in Directory.EnumerateFiles(folder, "*.csv").Where(f => !f.EndsWith("_summary.csv")).ToList())
            {
                if (ReadLog(File.ReadLines(file)) is { Seconds: > 0 } m)
                {
                    m.Key = Path.GetFileName(folder);
                    if (t.Measured.FirstOrDefault(x => x.Key == m.Key) is { } old)
                    {
                        var total = old.Seconds + m.Seconds;
                        old.Fps = (old.Fps * old.Seconds + m.Fps * m.Seconds) / total;
                        old.Low = (old.Low * old.Seconds + m.Low * m.Seconds) / total;
                        old.Seconds = total;
                    }
                    else t.Measured.Add(m);
                    found++;
                }
                File.Delete(file);
            }
        }
        return found;
    }

    /// <summary>Ab hier gilt ein Start als gelungen.</summary>
    public const long ProvenSeconds = 300;
    /// <summary>Kürzer heißt: vielleicht abgestürzt, nachfragen.</summary>
    public const long SuspectSeconds = 90;
}
