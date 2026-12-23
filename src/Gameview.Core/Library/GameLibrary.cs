namespace Gameview.Core.Library;

public interface IStoreScanner
{
    string Store { get; }
    IEnumerable<Game> Scan();
}

internal static class Safe
{
    /// <summary>Eine einzelne kaputte Datei eines Launchers darf nicht die ganze Suche abbrechen.</summary>
    public static T? Try<T>(Func<T?> read) where T : class
    {
        try { return read(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Text.Json.JsonException
                                      or System.Xml.XmlException or FormatException or ArgumentException or InvalidOperationException) { return null; }
    }
}

public sealed record ScanResult(IReadOnlyList<Game> Games, IReadOnlyList<string> Errors);

public static class GameLibrary
{
    public static IStoreScanner[] DefaultScanners(Config? config = null, Compat.UnixGames? unix = null)
    {
        if (!OperatingSystem.IsWindows()) return [.. (unix ?? Compat.UnixGames.Default()).Scanners()];
        IRegistry registry = new WindowsRegistry();
        var programData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
        var retro = config is { Retro: true } ? new IStoreScanner[] { new RetroScanner(RetroPlaces.Default(registry), config.RomFolders, config.OnlineInfo) } : [];
        return
        [
            new SteamScanner(registry), new EpicScanner(Path.Combine(programData, "Epic")), new XboxScanner(registry),
            new GogScanner(registry), new UbisoftScanner(registry), new EaScanner(registry), new BattleNetScanner(registry), .. retro
        ];
    }

    public static ScanResult Scan(IEnumerable<IStoreScanner> scanners, Config config)
    {
        var games = new List<Game>();
        var errors = new List<string>();
        foreach (var scanner in scanners)
        {
            try
            {
                games.AddRange(scanner.Scan());
                if (scanner is RetroScanner { Note: { } note }) errors.Add(note);
            }
            catch (Exception e) { errors.Add($"{scanner.Store}: {e.Message}"); }
        }
        games.AddRange(config.ManualGames.Where(m => File.Exists(m.Exe) || Directory.Exists(m.Exe)).Select(m => new Game
        {
            Id = m.Id, Store = "Eigene", Title = m.Title, Launch = LaunchKind.Exe, LaunchTarget = m.Exe,
            Prefix = m.Prefix, WindowsProgram = IsWindowsProgram(m.Exe),
            Folders = [Path.GetDirectoryName(m.Exe)!], IconExe = m.Exe
        }));

        // Ubisoft- und EA-Spiele aus Steam/Epic tauchen in beiden Launchern auf. Der erste Fund gewinnt.
        var ids = new HashSet<string>();
        var folders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var unique = games.Where(g => ids.Add(g.Id)
            && (g.Store == "Eigene" || g.Emulator is not null || g.Folders.Count == 0 || folders.Add(Normalize(g.Folders[0])))).ToList();
        foreach (var g in unique) Apply(g, config);
        return new ScanResult(unique.OrderBy(g => g.Title, StringComparer.CurrentCultureIgnoreCase).ToList(), errors);
    }

    public static bool IsWindowsProgram(string file) => !OperatingSystem.IsWindows()
        && new[] { ".exe", ".msi", ".bat" }.Any(e => file.EndsWith(e, StringComparison.OrdinalIgnoreCase));

    public static void Apply(Game g, Config config)
    {
        g.Favorite = config.Favorites.Contains(g.Id);
        g.Hidden = config.Hidden.Contains(g.Id);
        var art = config.Art.GetValueOrDefault(g.Id);
        g.CustomCover = art?.Cover is { } c && File.Exists(c) ? c : null;
        g.CustomHero = art?.Hero is { } h && File.Exists(h) ? h : null;
        // Immer von den Werten des Launchers ausgehen, sonst bliebe nach einem Profilwechsel die Zeit des vorigen stehen
        var (last, seconds) = g.Recorded ??= (g.LastPlayed, g.PlaySeconds);
        (g.LastPlayed, g.PlaySeconds) = config.OwnTimesOnly ? (null, 0) : (last, seconds);
        if (!config.Stats.TryGetValue(g.Id, out var s)) return;
        if (s.LastPlayed > (g.LastPlayed ?? DateTime.MinValue)) g.LastPlayed = s.LastPlayed;
        g.PlaySeconds = Math.Max(g.PlaySeconds, s.Seconds);
    }

    private static string Normalize(string path) => path.Replace('/', '\\').TrimEnd('\\');
}
