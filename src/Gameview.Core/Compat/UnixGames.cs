using Gameview.Core.Library;

namespace Gameview.Core.Compat;

/// <summary>Alles rund um Spiele auf Linux und macOS an einem Ort.</summary>
public sealed class UnixGames
{
    public ToolStore Tools { get; }
    public WindowsRunner Runner { get; }
    public Legendary Epic { get; }
    public SteamAt Steam { get; }
    public string Prefixes { get; }
    /// <summary>Nur auf dem Mac: unter Linux macht das normale Steam alles selbst.</summary>
    public WindowsSteam? WindowsSteam { get; }
    private readonly bool _mac;

    public UnixGames(string data, string home, bool mac, Func<string, Stream?>? patched = null)
    {
        _mac = mac;
        Prefixes = Path.Combine(data, "prefixes");
        Tools = new ToolStore(Path.Combine(data, "tools"));
        if (mac) WindowsSteam = new WindowsSteam(Tools, Prefixes, patched ?? (_ => null));
        Runner = new WindowsRunner(Tools, Prefixes) { Steam = WindowsSteam };
        // Spiele sind groß und bleiben auch ohne Gameview nützlich, deshalb ein sichtbarer Ordner
        Epic = new Legendary(Tools, Runner, Legendary.DefaultConfig, Path.Combine(home, "Games"));
        Steam = SteamAt.Default(home, mac);
    }

    public static string DefaultData => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create), "Gameview");

    /// <summary>Die geänderten Dateien für Wine liegen in der App selbst.</summary>
    public static Func<string, Stream?> Patched { get; set; } = _ => null;

    public static UnixGames Default() => new(DefaultData, Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), OperatingSystem.IsMacOS(), Patched);

    public IEnumerable<IStoreScanner> Scanners() => _mac
        ? [new SteamScanner(Steam), new WineSteamScanner(Prefixes), Epic]
        : [new SteamScanner(Steam), Epic];
}
