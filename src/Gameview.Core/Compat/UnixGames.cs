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
    private readonly bool _mac;

    public UnixGames(string data, string home, bool mac)
    {
        _mac = mac;
        Prefixes = Path.Combine(data, "prefixes");
        Tools = new ToolStore(Path.Combine(data, "tools"));
        Runner = new WindowsRunner(Tools, Prefixes);
        // Spiele sind groß und bleiben auch ohne Gameview nützlich, deshalb ein sichtbarer Ordner
        Epic = new Legendary(Tools, Runner, Legendary.DefaultConfig, Path.Combine(home, "Games"));
        Steam = SteamAt.Default(home, mac);
    }

    public static string DefaultData => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create), "Gameview");

    public static UnixGames Default() => new(DefaultData, Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), OperatingSystem.IsMacOS());

    public IEnumerable<IStoreScanner> Scanners() => _mac
        ? [new SteamScanner(Steam), new WineSteamScanner(Prefixes), Epic]
        : [new SteamScanner(Steam), Epic];
}
