using System.Runtime.InteropServices;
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
    /// <summary>Die Variante mit DirectX 12, nur auf Macs mit Apple-Chip.</summary>
    public WindowsSteam12? WindowsSteam12 { get; }
    private readonly bool _mac;

    public UnixGames(string data, string home, bool mac, Func<string, Stream?>? patched = null)
    {
        _mac = mac;
        Prefixes = Path.Combine(data, "prefixes");
        Tools = new ToolStore(Path.Combine(data, "tools"));
        if (mac) WindowsSteam = new WindowsSteam(Tools, Prefixes, patched ?? (_ => null));
        if (mac && RuntimeInformation.OSArchitecture == Architecture.Arm64) WindowsSteam12 = new WindowsSteam12(Tools, Path.Combine(data, "steam-dx12"));
        Runner = new WindowsRunner(Tools, Prefixes) { Steam = WindowsSteam, Steam12 = WindowsSteam12 };
        // Spiele sind groß und bleiben auch ohne Gameview nützlich, deshalb ein sichtbarer Ordner
        Epic = new Legendary(Tools, Runner, Legendary.DefaultConfig, Path.Combine(home, "Games"));
        Steam = SteamAt.Default(home, mac);
    }

    public static string DefaultData => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create), "Gameview");

    /// <summary>Die geänderten Dateien für Wine liegen in der App selbst.</summary>
    public static Func<string, Stream?> Patched { get; set; } = _ => null;

    public static UnixGames Default() => new(DefaultData, Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), OperatingSystem.IsMacOS(), Patched);

    /// <summary>Die fertig eingerichteten Windows-Steams.</summary>
    public IEnumerable<(string Prefix, string Root)> WindowsSteams()
    {
        if (WindowsSteam12 is { Ready: true } twelve) yield return (twelve.Prefix, twelve.Root);
        if (WindowsSteam is { Ready: true } eleven) yield return (eleven.Prefix, eleven.Root);
    }

    public bool IsWindowsSteam(string? prefix) => WindowsSteams().Any(s => s.Prefix == prefix);

    /// <summary>Liest die Spiele aller Windows-Steams.</summary>
    public WineSteamScanner WineScanner() => new(Prefixes, WindowsSteam12 is { } s ? [s.Prefix] : []);

    public IEnumerable<IStoreScanner> Scanners() => _mac
        ? [new SteamScanner(Steam), WineScanner(), Epic]
        : [new SteamScanner(Steam), Epic];
}
