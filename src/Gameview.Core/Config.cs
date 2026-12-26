using System.Text.Json;
using System.Text.Json.Serialization;

namespace Gameview.Core;

[JsonConverter(typeof(JsonStringEnumConverter<BoostMode>))]
public enum BoostMode { Off, WhilePlaying, Always }

/// <summary>Fester Effekt für die adaptiven Trigger der DualSense.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<TriggerMode>))]
public enum TriggerMode { Off, Click, Pedals, Pistol, MachineGun, Bow }

public sealed class GameStats
{
    public DateTime? LastPlayed { get; set; }
    public long Seconds { get; set; }
}

public sealed class ManualGame
{
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public string Exe { get; set; } = "";
    /// <summary>Unter Linux und macOS: Windows-Umgebung, in die das Spiel installiert wurde.</summary>
    public string? Prefix { get; set; }
}

public sealed class CustomArt
{
    public string? Cover { get; set; }
    public string? Hero { get; set; }
}

public sealed class GameFolder
{
    public string Name { get; set; } = "";
    public HashSet<string> Games { get; set; } = [];
}

/// <summary>Was der Optimierer verändert hat. Liegt auf der Platte, damit ein Absturz nichts verstellt zurücklässt.</summary>
public sealed class BoostSnapshot
{
    public Guid? PowerPlan { get; set; }
    /// <summary>Energiemodus (Regler in den Windows-Einstellungen).</summary>
    public Guid? PowerMode { get; set; }
    public List<ChangedProcess> Processes { get; set; } = [];
}

public sealed class ChangedProcess
{
    public int Pid { get; set; }
    public string Name { get; set; } = "";
    public DateTime Started { get; set; }
    public System.Diagnostics.ProcessPriorityClass Original { get; set; }
    /// <summary>Zusätzlich in den Effizienzmodus versetzt.</summary>
    public bool Throttled { get; set; }
}

/// <summary>Alles, was jeder Spieler für sich hat. Beim aktiven Profil stehen die Werte direkt in <see cref="Config"/>.</summary>
public sealed class ProfileData
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string? Picture { get; set; }
    public int Color { get; set; }
    public string Skin { get; set; } = "xbox";
    public bool OwnTimesOnly { get; set; }
    public bool LargeText { get; set; }
    public bool? LessMotion { get; set; }
    public HashSet<string> Favorites { get; set; } = [];
    public HashSet<string> Hidden { get; set; } = [];
    public List<GameFolder> Folders { get; set; } = [];
    public Dictionary<string, GameStats> Stats { get; set; } = [];
    public Dictionary<string, Dictionary<string, long>> Days { get; set; } = [];
}

/// <summary>Leistungswerte über dem laufenden Spiel.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<HudMode>))]
public enum HudMode { Off, Fps, Full }

public sealed class Config
{
    public const int MaxProfiles = 6;
    /// <summary>Kennung des aktiven Profils.</summary>
    public string ProfileId { get; set; } = "1";
    /// <summary>Die gerade nicht aktiven Profile.</summary>
    public List<ProfileData> Profiles { get; set; } = [];
    /// <summary>Weitere Profile zählen nur, was sie selbst in Gameview gespielt haben, nicht die Stunden aus dem Steam-Konto.</summary>
    public bool OwnTimesOnly { get; set; }
    /// <summary>Gespielte Sekunden je Tag (2026-12-31) und Spiel. Grundlage für den Jahresrückblick.</summary>
    public Dictionary<string, Dictionary<string, long>> Days { get; set; } = [];
    /// <summary>Jahr, zu dem der Rückblick schon angekündigt wurde.</summary>
    public int ReviewShown { get; set; }

    /// <summary>Ruhemodus nach so vielen Minuten ohne Eingabe, 0 = aus.</summary>
    public int IdleMinutes { get; set; } = 5;
    public HudMode Hud { get; set; }
    /// <summary>Share-Taste des Controllers macht Screenshots und Clips.</summary>
    public bool ShareButton { get; set; } = true;
    /// <summary>Clips mit Ton des PCs.</summary>
    public bool ClipSound { get; set; } = true;
    public bool Retro { get; set; } = true;
    public List<string> RomFolders { get; set; } = [];

    /// <summary>„de“, „en“ oder „auto“ für die Sprache des Systems.</summary>
    public string Language { get; set; } = "auto";
    public string Skin { get; set; } = "xbox";
    public string Glyphs { get; set; } = "auto";
    public bool Sound { get; set; } = true;
    public bool Fullscreen { get; set; } = true;
    /// <summary>Bildschirm für Gameview als „Name|x,y“, null = der Hauptbildschirm.</summary>
    public string? Screen { get; set; }
    /// <summary>In PCs mit zwei Grafikkarten die sparsame nehmen. Gilt ab dem nächsten Start.</summary>
    public bool SparingGpu { get; set; }
    public bool HomeButton { get; set; } = true;
    /// <summary>Außerhalb von Gameview bewegt der Controller den Mauszeiger.</summary>
    public bool PadMouse { get; set; } = true;
    public bool Vibration { get; set; } = true;
    public bool BootAnimation { get; set; } = true;
    /// <summary>Kleine Schriften größer zeigen.</summary>
    public bool LargeText { get; set; }
    /// <summary>Kaum Bewegung und keine Blitze. Leer heißt: so, wie es in Windows eingestellt ist.</summary>
    public bool? LessMotion { get; set; }
    /// <summary>Einführung schon gesehen.</summary>
    public bool Introduced { get; set; }

    /// <summary>Bilder und Beschreibungen im Steam-Shop suchen.</summary>
    public bool OnlineInfo { get; set; } = true;
    /// <summary>Steam-Freunde zeigen und melden, wenn jemand ein Spiel startet.</summary>
    public bool Friends { get; set; } = true;
    /// <summary>Freunden in Discord zeigen, was gerade läuft. Aus, bis es jemand einschaltet.</summary>
    public bool Discord { get; set; }
    /// <summary>Eigene Nummer der App bei Discord.</summary>
    public string? DiscordApp { get; set; }
    /// <summary>Eigene Nummer der App bei Microsoft, für Xbox-Erfolge.</summary>
    public string? XboxApp { get; set; }
    /// <summary>Titelmusik: 0 = aus bis 3 = laut.</summary>
    public int Music { get; set; } = 2;
    /// <summary>Eigene Musik je Spiel: Dateipfad oder "-" für keine.</summary>
    public Dictionary<string, string> GameMusic { get; set; } = [];

    public string ProfileName { get; set; } = T("Spieler 1");
    /// <summary>Noch hat niemand einen Namen eingetragen.</summary>
    public static bool Unnamed(string name) => name is "Spieler 1" or "Player 1";
    public string? ProfilePicture { get; set; }
    public int ProfileColor { get; set; }

    public BoostMode BoostMode { get; set; } = BoostMode.WhilePlaying;
    public bool BoostPowerPlan { get; set; } = true;
    public bool BoostBackground { get; set; } = true;
    /// <summary>Hintergrundprogramme in den Effizienzmodus statt nur auf niedrigere Priorität.</summary>
    public bool BoostStrong { get; set; } = true;
    public bool BoostGameFirst { get; set; } = true;
    public List<string> CloseApps { get; set; } = [];

    public HashSet<string> Favorites { get; set; } = [];
    public HashSet<string> Hidden { get; set; } = [];
    /// <summary>Spiele erkennen, die außerhalb von Gameview gestartet wurden.</summary>
    public bool DetectGames { get; set; } = true;
    /// <summary>Ausnahmen davon.</summary>
    public HashSet<string> NoDetect { get; set; } = [];
    public bool CheckUpdates { get; set; } = true;
    /// <summary>Adaptive Trigger der DualSense in den Menüs.</summary>
    public bool MenuTriggers { get; set; } = true;
    public Dictionary<string, TriggerMode> GameTriggers { get; set; } = [];
    /// <summary>Leistungseinstellungen und Messungen je Spiel (Linux und macOS).</summary>
    public Dictionary<string, Compat.GameTuning> Tuning { get; set; } = [];
    public Dictionary<string, GameStats> Stats { get; set; } = [];
    public List<ManualGame> ManualGames { get; set; } = [];
    public Dictionary<string, CustomArt> Art { get; set; } = [];
    public List<GameFolder> Folders { get; set; } = [];
    public BoostSnapshot? Snapshot { get; set; }
}

[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(Config))]
internal partial class ConfigJson : JsonSerializerContext;

public sealed class ConfigStore
{
    private readonly string? _file;
    private readonly Lock _gate = new();
    public Config Data { get; }

    /// <param name="file">null = nur im Speicher (Demo, Tests).</param>
    public ConfigStore(string? file)
    {
        _file = file;
        Data = Load(file);
    }

    public static string DefaultPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Gameview", "config.json");

    private static Config Load(string? file)
    {
        if (file is null || !File.Exists(file)) return new Config();
        try
        {
            return JsonSerializer.Deserialize(File.ReadAllText(file), ConfigJson.Default.Config) ?? new Config();
        }
        catch (JsonException)
        {
            File.Copy(file, file + ".defekt", true);
            return new Config();
        }
    }

    /// <summary>Ändert und speichert unter einer Sperre, weil Oberfläche und Spielsitzung beide schreiben.</summary>
    public void Update(Action<Config> change)
    {
        lock (_gate)
        {
            change(Data);
            if (_file is null) return;
            Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
            var tmp = _file + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(Data, ConfigJson.Default.Config));
            File.Move(tmp, _file, true);
        }
    }
}
