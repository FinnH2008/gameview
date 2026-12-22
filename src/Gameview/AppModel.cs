using System.Diagnostics;
using Gameview.Core;
using Gameview.Core.Host;
using Gameview.Core.Library;

namespace Gameview;

/// <summary>Zustand der App ohne Oberfläche.</summary>
public sealed class AppModel
{
    public bool Demo { get; }
    public ConfigStore Store { get; }
    public Config Config => Store.Data;
    public ISystem System { get; }
    public Optimizer Optimizer { get; }
    public GameSession Session { get; }
    public IReadOnlyList<Game> Games { get; private set; } = [];
    public IReadOnlyList<string> ScanErrors { get; private set; } = [];
    public bool Scanning { get; private set; }
    public event Action? GamesChanged;

    public AppModel(bool demo)
    {
        Demo = demo;
        Store = new ConfigStore(demo ? null : ConfigStore.DefaultPath);
        System = demo ? new DemoSystem() : new RealSystem();
        Optimizer = new Optimizer(System, Store);
        Session = new GameSession(System, Optimizer, Store);
        if (demo) Games = DemoData.Games(Config);
    }

    public IEnumerable<Game> Visible => Games.Where(g => !g.Hidden);

    public async Task Scan()
    {
        if (Scanning || Demo) return;
        Scanning = true;
        try
        {
            var result = await Task.Run(() => GameLibrary.Scan(GameLibrary.DefaultScanners(), Config));
            Games = result.Games;
            ScanErrors = result.Errors;
        }
        finally { Scanning = false; }
        GamesChanged?.Invoke();
    }

    public void ToggleFavorite(Game g)
    {
        Store.Update(c => { if (!c.Favorites.Remove(g.Id)) c.Favorites.Add(g.Id); });
        GameLibrary.Apply(g, Config);
    }

    public void ToggleHidden(Game g)
    {
        Store.Update(c => { if (!c.Hidden.Remove(g.Id)) c.Hidden.Add(g.Id); });
        GameLibrary.Apply(g, Config);
    }

    // ---- Eigene Bilder ----

    private static string ArtFolder => Path.Combine(Path.GetDirectoryName(ConfigStore.DefaultPath)!, "Eigene Bilder");

    /// <param name="file">null stellt das Originalbild wieder her.</param>
    public void SetArt(Game g, bool hero, string? file)
    {
        var path = Import(file);
        string? old = null;
        Store.Update(c =>
        {
            if (!c.Art.TryGetValue(g.Id, out var art)) c.Art[g.Id] = art = new CustomArt();
            if (hero) (old, art.Hero) = (art.Hero, path); else (old, art.Cover) = (art.Cover, path);
            if (art is { Cover: null, Hero: null }) c.Art.Remove(g.Id);
        });
        Pictures.DeleteCopy(old, ArtFolder);
        GameLibrary.Apply(g, Config);
    }

    public void SetProfilePicture(string? file)
    {
        var path = Import(file);
        var old = Config.ProfilePicture;
        Store.Update(c => c.ProfilePicture = path);
        Pictures.DeleteCopy(old, ArtFolder);
    }

    private string? Import(string? file) => file is null || Demo ? file : Pictures.Import(file, ArtFolder);

    // ---- Ordner ----

    public GameFolder? Folder(string name) => Config.Folders.FirstOrDefault(f => f.Name.Equals(name, StringComparison.CurrentCultureIgnoreCase));

    public void ToggleInFolder(string name, Game g) => Store.Update(c =>
    {
        var folder = c.Folders.FirstOrDefault(f => f.Name.Equals(name, StringComparison.CurrentCultureIgnoreCase));
        if (folder is null) c.Folders.Add(folder = new GameFolder { Name = name });
        if (!folder.Games.Remove(g.Id)) folder.Games.Add(g.Id);
    });

    public Task AddManual(string exe)
    {
        var info = FileVersionInfo.GetVersionInfo(exe);
        var title = !string.IsNullOrWhiteSpace(info.ProductName) ? info.ProductName.Trim() : Path.GetFileNameWithoutExtension(exe);
        Store.Update(c =>
        {
            if (c.ManualGames.All(m => !m.Exe.Equals(exe, StringComparison.OrdinalIgnoreCase)))
                c.ManualGames.Add(new ManualGame { Id = "manual:" + Guid.NewGuid().ToString("N"), Title = title, Exe = exe });
        });
        return Scan();
    }

    public Task RemoveManual(Game g)
    {
        Store.Update(c => c.ManualGames.RemoveAll(m => m.Id == g.Id));
        return Scan();
    }
}

/// <summary>Für --demo: tut so, als liefe ein Spiel ein paar Sekunden lang, und ändert am PC nichts.</summary>
internal sealed class DemoSystem : ISystem
{
    private readonly Stopwatch _clock = new();
    private Guid _plan = Guid.Empty;
    private bool Running => _clock.IsRunning && _clock.Elapsed.TotalSeconds is > 2 and < 20;
    public IReadOnlyList<ProcessInfo> Processes() => [new(1, "chrome", DateTime.UnixEpoch), new(2, "OneDrive", DateTime.UnixEpoch), new(3, "Discord", DateTime.UnixEpoch)];
    public IReadOnlyList<int> Pids() => Running ? [99] : [];
    public string? PathOf(int pid) => pid == 99 ? @"C:\Demo\spiel.exe" : null;
    public ProcessPriorityClass? GetPriority(int pid) => ProcessPriorityClass.Normal;
    public bool SetPriority(int pid, ProcessPriorityClass priority) => true;
    public Guid? GetPowerPlan() => _plan;
    public bool SetPowerPlan(Guid plan) { _plan = plan; return true; }
    public bool RequestClose(int pid) { _clock.Reset(); return true; }
    public void Kill(int pid) => _clock.Reset();
    public void Launch(Game game) => _clock.Restart();
}

internal static class DemoData
{
    public static IReadOnlyList<Game> Games(Config config)
    {
        (string Title, string Store, int Hours, int DaysAgo)[] list =
        [
            ("Nordlicht", "Steam", 84, 0), ("Kupferstadt", "Epic Games", 31, 1), ("Sternenfracht", "Steam", 212, 3),
            ("Moor & Magie", "GOG", 17, 6), ("Asphalt Null", "Xbox", 9, 9), ("Die letzte Mühle", "Steam", 5, 14),
            ("Tiefenrausch", "Ubisoft Connect", 44, 20), ("Papierkrieger", "Epic Games", 2, 33), ("Hexenkessel", "Steam", 0, -1),
            ("Inselreich", "GOG", 0, -1), ("Funkstille", "Steam", 0, -1), ("Orbit Rallye", "Xbox", 0, -1),
            ("Wolfsspur", "EA App", 0, -1), ("Zahnrad", "Steam", 0, -1), ("Glashaus", "Battle.net", 0, -1), ("Quellcode", "Steam", 0, -1)
        ];
        config.Folders = [new GameFolder { Name = "Mit Freunden", Games = ["demo:1", "demo:4", "demo:11"] }];
        config.Favorites = ["demo:0", "demo:2", "demo:3", "demo:6"];
        return list.Select((d, i) =>
        {
            var g = new Game
            {
                Id = "demo:" + i, Store = d.Store, Title = d.Title, Launch = LaunchKind.Uri, LaunchTarget = "", Folders = [@"C:\Demo"],
                PlaySeconds = d.Hours * 3600L, LastPlayed = d.DaysAgo < 0 ? null : DateTime.UtcNow.AddDays(-d.DaysAgo)
            };
            GameLibrary.Apply(g, config);
            return g;
        }).ToList();
    }
}
