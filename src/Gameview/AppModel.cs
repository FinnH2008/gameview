using System.Diagnostics;
using Gameview.Core;
using Gameview.Core.Compat;
using Gameview.Core.Host;
using Gameview.Core.Library;
using Gameview.Core.Online;

namespace Gameview;

/// <summary>Zustand der App ohne Oberfläche.</summary>
public sealed partial class AppModel
{
    public bool Demo { get; }
    public ConfigStore Store { get; }
    public Config Config => Store.Data;
    public ISystem System { get; }
    public Optimizer Optimizer { get; }
    public GameSession Session { get; }
    public IReadOnlyList<Game> Games { get; private set; } = [];
    public IReadOnlyList<string> ScanErrors { get; private set; } = [];
    public GameInfoService Info { get; private set; }
    private readonly SteamFriends _steam;
    private readonly SteamLibrary _library;
    private readonly string? _steamRoot;
    private readonly IRegistry _registry;
    /// <summary>Proton, Wine und Epic unter Linux und macOS. Null unter Windows und in der Demo.</summary>
    public UnixGames? Unix { get; }
    private readonly SteamTrophies _trophies;
    private readonly TrophyCache _kept;
    private readonly IReadOnlyList<ITrophySource> _sources;
    private readonly ToolStore? _tools;
    /// <summary>Unter Linux und macOS auch für die Spiele, unter Windows nur für die Trophäen.</summary>
    public Legendary? Epic { get; }
    public XboxLive? Xbox { get; internal set; }
    public GameWatcher Watcher { get; }
    public Updater? Updater { get; }
    /// <summary>Gehört dir bei Steam, ist aber nicht installiert.</summary>
    public IReadOnlyList<Game> NotInstalled { get; private set; } = [];
    /// <summary>Laufende Steam-Downloads: Nummer und Prozent.</summary>
    public IReadOnlyDictionary<uint, int> Downloads { get; private set; } = new Dictionary<uint, int>();
    public bool Scanning { get; private set; }
    public event Action? GamesChanged;

    public AppModel(bool demo)
    {
        Demo = demo;
        Store = new ConfigStore(demo ? null : ConfigStore.DefaultPath);
        Unix = demo || OperatingSystem.IsWindows() ? null : UnixGames.Default();
        System = demo ? new DemoSystem() : new RealSystem { Runner = Unix?.Runner, Tuned = TuneEnvironment };
        Optimizer = new Optimizer(System, Store);
        Session = new GameSession(System, Optimizer, Store);
        Info = Infos();
        _registry = OperatingSystem.IsWindows() ? new WindowsRegistry() : Unix?.Steam ?? (IRegistry)new EmptyRegistry();
        // Mac ohne eigenes Steam: dann ist das Windows-Steam in Wine die Quelle
        if (Unix?.WindowsSteam is { Ready: true } windows && SteamScanner.FindRoot(_registry) is null) _registry = new SteamAt(windows.Root);
        _steamRoot = demo ? null : SteamScanner.FindRoot(_registry);
        _steam = new SteamFriends(_steamRoot);
        _trophies = new SteamTrophies(_steamRoot, _steam.OwnId);
        _kept = new TrophyCache(demo ? null : Path.Combine(Path.GetDirectoryName(ConfigStore.DefaultPath)!, "erfolge"));
        if (Unix is not null) Epic = Unix.Epic;
        else if (!demo && OperatingSystem.IsWindows())
        {
            _tools = new ToolStore(Path.Combine(UnixGames.DefaultData, "tools"));
            Epic = new Legendary(_tools, new WindowsRunner(_tools, ""), Legendary.DefaultConfig, "");
            Xbox = new XboxLive(Path.Combine(Path.GetDirectoryName(ConfigStore.DefaultPath)!, "xbox.bin"));
        }
        _sources = [_trophies, new GogTrophies(demo ? null : GogTrophies.DefaultRoot), .. Epic is null ? Array.Empty<ITrophySource>() : [new EpicTrophies(Epic, _kept)], .. Xbox is null ? Array.Empty<ITrophySource>() : [new XboxTrophies(Xbox, _kept)]];
        _library = new SteamLibrary(_steamRoot, Path.Combine(Path.GetDirectoryName(ConfigStore.DefaultPath)!, "steambibliothek.json"));
        Watcher = new GameWatcher(System, Store);
        Wifi = demo ? new DemoWifi() : OperatingSystem.IsWindows() ? new WindowsWifi() : OperatingSystem.IsLinux() && LinuxWifi.Available ? new LinuxWifi() : null;
        Session.Changed += TellDiscord;
        if (!demo && OperatingSystem.IsWindows() && Environment.ProcessPath is { } exe) Updater = new Updater(exe, typeof(AppModel).Assembly.GetName().Version!);
        if (demo) (Games, NotInstalled) = (DemoData.Games(Config), DemoData.NotInstalled);
    }

    /// <summary>Eigener Name oder, solange keiner vergeben ist, der von Steam.</summary>
    public string SuggestedName => !Core.Config.Unnamed(Config.ProfileName) ? Config.ProfileName : _steam.OwnName() ?? Config.ProfileName;

    public IEnumerable<Game> Visible => Games.Where(g => !g.Hidden);

    public async Task Scan()
    {
        if (Scanning || Demo) return;
        Scanning = true;
        try
        {
            var result = await Task.Run(() => GameLibrary.Scan(GameLibrary.DefaultScanners(Config, Unix), Config));
            Games = result.Games;
            ScanErrors = result.Errors;
            foreach (var g in Games) Info.Apply(g);
        }
        finally { Scanning = false; }
        GamesChanged?.Invoke();
        LoadInfos();
        LoadNotInstalled();
    }

    // ---- Nicht installierte Steam-Spiele ----

    public async void LoadNotInstalled()
    {
        if (Demo) return;
        var games = Games;
        try
        {
            var list = await Task.Run(async () => (await _library.NotInstalled(games, Config.OnlineInfo)).Concat(Unix?.Epic.NotInstalled() ?? []).ToList());
            if (games != Games || list.Count == 0 && NotInstalled.Count == 0) return;
            NotInstalled = list.OrderBy(g => g.Title, StringComparer.CurrentCultureIgnoreCase).ToList();
            GamesChanged?.Invoke();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // Steam schreibt gerade, beim nächsten Suchlauf wieder
    }

    /// <summary>Erwartete Spiele und wann zuletzt etwas davon zu sehen war. Nach zehn Minuten gilt es als abgebrochen.</summary>
    private readonly Dictionary<uint, DateTime> _waiting = [];
    private static uint AppId(Game g) => uint.Parse(g.Id["steam:".Length..]);
    public void WaitFor(Game g) => _waiting[AppId(g)] = DateTime.UtcNow;
    public bool Waiting => _waiting.Count > 0;

    /// <summary>Fortschritt der Downloads nachsehen. Liefert die Namen frisch installierter Spiele.</summary>
    public async Task<IReadOnlyList<string>> CheckDownloads()
    {
        // Auf dem Mac kann auch das Windows-Steam gerade laden
        var roots = new[] { _steamRoot, Unix?.WindowsSteam is { Ready: true } w ? w.Root : null }.OfType<string>().Distinct().ToList();
        if (roots.Count == 0) return [];
        try { Downloads = await Task.Run(() => roots.SelectMany(SteamScanner.Downloads).GroupBy(d => d.Key).ToDictionary(d => d.Key, d => d.Max(x => x.Value))); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
        var now = DateTime.UtcNow;
        foreach (var id in Downloads.Keys) _waiting[id] = now;
        if (_waiting.Keys.All(Downloads.ContainsKey)) return []; // nichts fertig geworden
        var before = Games.Select(g => g.Id).ToHashSet();
        IStoreScanner[] scanners = Unix is { WindowsSteam: not null } u ? [new SteamScanner(_registry), new WineSteamScanner(u.Prefixes)] : [new SteamScanner(_registry)];
        var here = (await Task.Run(() => GameLibrary.Scan(scanners, new Config()))).Games;
        var done = here.Where(g => _waiting.Remove(AppId(g)) && !before.Contains(g.Id)).Select(g => g.Title).ToList();
        foreach (var (id, _) in _waiting.Where(w => now - w.Value > TimeSpan.FromMinutes(10)).ToArray()) _waiting.Remove(id);
        if (done.Count > 0) await Scan();
        return done;
    }

    // ---- Linux und macOS: Proton, Wine und Epic ----

    /// <summary>Laufende Installationen über Gameview: Spiel und Prozent.</summary>
    public Dictionary<string, (int Percent, CancellationTokenSource Cancel)> Installing { get; } = [];

    /// <summary>Lädt fehlende Werkzeuge. Braucht Windows-Programme eins, das noch fehlt, ist es das Laufzeitwerkzeug.</summary>
    public async Task Prepare(bool windows, IProgress<(string Name, int Percent)>? progress = null, CancellationToken cancel = default)
    {
        if (Unix is not { } unix) return;
        var wanted = new[] { ToolCatalog.LegendaryHere, windows ? unix.Runner.Wanted : null };
        foreach (var tool in wanted.OfType<Tool>())
            await unix.Tools.Ensure(tool, progress is null ? null : new Progress<int>(p => progress.Report((tool.Name, p))), cancel);
    }

    /// <summary>Fehlt für dieses Spiel noch Proton oder Wine? Das Windows-Steam bringt sein eigenes mit.</summary>
    public bool NeedsRunner(Game g) => Unix is { } u && g.WindowsProgram && !(u.WindowsSteam is { Ready: true } s && g.Prefix == s.Prefix)
        && u.Runner.Wanted is { } t && !u.Tools.Has(t);

    public void AddProgram(string title, string exe, string prefix) => Store.Update(c =>
        c.ManualGames.Add(new ManualGame { Id = "manual:" + Guid.NewGuid().ToString("N"), Title = title, Exe = exe, Prefix = prefix }));

    // ---- Bilder und Beschreibungen aus dem Netz ----

    private int _infoRun;

    /// <summary>Holt fehlende Bilder nach und nach, damit der Shop uns nicht aussperrt. Vom UI-Thread aufrufen.</summary>
    public async void LoadInfos()
    {
        var run = ++_infoRun;
        var games = Games;
        var failures = 0;
        // Was man sieht, zuerst: Spiele ohne Cover, dann die zuletzt gespielten
        foreach (var g in games.OrderBy(g => g.CoverImage is not null).ThenByDescending(g => g.LastPlayed ?? DateTime.MinValue).ToList())
        {
            if (run != _infoRun || !Config.OnlineInfo || Demo || failures == 3) return;
            if (!Info.NeedsArt(g)) continue;
            try
            {
                if (await Task.Run(() => Info.LoadArt(g))) { failures = 0; g.NotifyArt(); }
                else if (Info.NeedsArt(g)) failures++; // nicht erreichbar, beim nächsten Suchlauf wieder
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return; }
            await Task.Delay(1500);
        }
    }

    // ---- Funk ----

    /// <summary>null: Dieses System lässt sich von hier aus nicht steuern.</summary>
    public IWifi? Wifi { get; internal set; }
    private DemoBluetooth? _demoBlue;
    /// <summary>Lauscht nur, solange die Seite offen ist. Danach freigeben.</summary>
    public IBluetooth? NewBluetooth() => Demo ? _demoBlue ??= new DemoBluetooth()
        : OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041) ? new WindowsBluetooth()
        : LinuxBluetooth.Available && OperatingSystem.IsLinux() ? new LinuxBluetooth() : null;

    // ---- Discord ----

    public DiscordStatus Discord { get; } = new();
    public string? DiscordApp => DiscordStatus.IsApp(Config.DiscordApp) ? Config.DiscordApp : DiscordStatus.IsApp(DiscordStatus.OwnApp) ? DiscordStatus.OwnApp : null;

    /// <summary>Was Discord gerade zeigen darf. Ausgeblendete Spiele bleiben geheim.</summary>
    internal DiscordActivity? DiscordNow => Config.Discord && Session is { Phase: SessionPhase.Running, Game: { } g } && !Config.Hidden.Contains(g.Id)
        ? new(g.Title, g.Emulator is null ? T($"über {g.Store}") : g.Store, Session.RunningSince ?? DateTime.UtcNow, PublicCover(g)) : null;

    private static string? PublicCover(Game g) => g.Id.StartsWith("steam:") && uint.TryParse(g.Id[6..], out var id) ? $"https://cdn.cloudflare.steamstatic.com/steam/apps/{id}/library_600x900.jpg"
        : new[] { g.Cover, g.FoundCover }.FirstOrDefault(c => c?.StartsWith("https://") == true);

    public void TellDiscord() { if (!Demo) Discord.Show(DiscordApp, DiscordNow); }

    // ---- Speicherplatz und Löschen ----

    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, long> _sizes = [];
    /// <summary>Spiele, die gerade gelöscht werden, und seit wann.</summary>
    private readonly Dictionary<string, (Game Game, DateTime Since)> _leaving = [];

    /// <summary>Platz auf der Festplatte, null solange noch nicht gemessen.</summary>
    public long? SizeOf(Game g) => Demo ? DemoData.Size(g) : g.Size ?? (_sizes.TryGetValue(g.Id, out var s) ? s : null);

    /// <summary>Misst nach, was die Launcher nicht verraten.</summary>
    public async Task Measure(IEnumerable<Game> games, CancellationToken cancel, Action? each = null)
    {
        foreach (var g in games.Where(g => SizeOf(g) is null && g.Folders.Count > 0 && g.Emulator is null).ToList())
        {
            if (cancel.IsCancellationRequested) return;
            try { _sizes[g.Id] = await Task.Run(() => DiskSpace.FolderSize(g.Folders[^1], cancel)); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { _sizes[g.Id] = 0; }
            catch (OperationCanceledException) { return; }
            each?.Invoke();
        }
    }

    public IReadOnlyList<Disk> Disks() => Demo ? DemoData.Disks : DiskSpace.Of(Games);

    public Removal RemovalOf(Game g)
    {
        if (Demo) return g.Installed ? new Removal(RemovalKind.Url) : Removal.None;
        if (Unix is not { } u) return Removal.For(g, _registry);
        // Unter Linux und macOS: Steam selbst oder legendary. Alles andere hat keinen einheitlichen Weg
        if (g.Id.StartsWith("epic:") && u.Epic.Ready) return new Removal(RemovalKind.Launcher, g.Id["epic:".Length..]);
        return g.Id.StartsWith("steam:") && !(u.WindowsSteam is { Ready: true } s && g.Prefix == s.Prefix) ? Removal.For(g, _registry) : Removal.None;
    }

    /// <returns>false, wenn sich das Löschen nicht anstoßen ließ.</returns>
    public async Task<bool> Remove(Game g)
    {
        if (Demo) return true;
        var removal = RemovalOf(g);
        _leaving[g.Id] = (g, DateTime.UtcNow);
        var ok = Unix is { } u && g.Id.StartsWith("epic:") ? await u.Epic.Uninstall(removal.Target) : await Task.Run(() => WindowsTools.Remove(removal));
        if (!ok) _leaving.Remove(g.Id);
        return ok;
    }

    /// <summary>Welche Spiele inzwischen wirklich weg sind. Wer es sich im Launcher anders überlegt, fällt nach einer halben Stunde heraus.</summary>
    public async Task<IReadOnlyList<Game>> CheckRemovals()
    {
        if (_leaving.Count == 0) return [];
        var waiting = _leaving.Values.Select(v => v.Game).ToList();
        var gone = await Task.Run(() => waiting.Where(DiskSpace.Gone).ToList());
        foreach (var g in gone) _leaving.Remove(g.Id);
        foreach (var (id, v) in _leaving.ToArray()) if (DateTime.UtcNow - v.Since > TimeSpan.FromMinutes(30)) _leaving.Remove(id);
        if (gone.Count > 0) await Scan();
        return gone;
    }

    // ---- Freunde ----

    public IReadOnlyList<Friend> Friends => Demo ? DemoData.Friends : _steam.List;

    /// <summary>Holt den Status neu, wenn er älter als eine Minute ist.</summary>
    public async Task<FriendsResult> RefreshFriends()
    {
        if (Demo || _friendsTask is null && DateTime.UtcNow - _steam.Updated < TimeSpan.FromMinutes(1)) return FriendsResult.Ok;
        _friendsTask ??= Task.Run(_steam.Refresh);
        try { return await _friendsTask; }
        finally { _friendsTask = null; }
    }

    private Task<FriendsResult>? _friendsTask;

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

    // ---- Trophäen ----

    private ITrophySource? SourceOf(Game g) => Demo ? null : _sources.FirstOrDefault(s => s.Covers(g));
    /// <summary>Epic und Xbox verraten Trophäen nur übers Netz.</summary>
    public bool TrophiesFromAfar(Game g) => SourceOf(g) is { Remote: true };

    /// <summary>Trophäen eines Spiels, sofort und ohne Netz.</summary>
    public Task<IReadOnlyList<Trophy>> Trophies(Game g) =>
        Demo ? Task.FromResult(DemoData.Trophies(g)) : SourceOf(g) is { } source ? Task.Run(() => source.Known(g)) : Task.FromResult<IReadOnlyList<Trophy>>([]);

    /// <summary>Der neueste Stand mit Seltenheit. Ohne Antwort bleibt es bei der alten Liste.</summary>
    public async Task<IReadOnlyList<Trophy>> FreshTrophies(Game g, IReadOnlyList<Trophy> list) =>
        SourceOf(g) is { } source && (source.Remote || Config.OnlineInfo) && await source.Fetch(g) is { Count: > 0 } fresh ? fresh : list;

    /// <summary>Lädt das Hilfsprogramm für Epic. Unter Linux und macOS ist es dasselbe wie für die Spiele.</summary>
    public async Task PrepareEpic(IProgress<(string, int)> progress)
    {
        if (Unix is not null) await Prepare(false, progress);
        else if (_tools is not null) await _tools.Ensure(ToolCatalog.LegendaryWindows, new Progress<int>(p => progress.Report((T("Hilfsprogramm für Epic"), p))));
    }

    public async Task LeaveEpic() { if (Epic is not null) await Epic.SignOut(); _kept.Clear("epic:"); }
    public void LeaveXbox() { Xbox?.SignOut(); _kept.Clear("xbox:"); }

    public string? XboxApp => XboxLive.IsApp(Config.XboxApp) ? Config.XboxApp : XboxLive.IsApp(XboxLive.OwnApp) ? XboxLive.OwnApp : null;

    // ---- Jahresrückblick ----

    public async Task<YearReview> Year(int year)
    {
        if (Demo) return DemoData.Year(year, Games);
        // Die Trophäen gehören zum Steam-Konto, also zum ersten Profil
        var trophies = Config.OwnTimesOnly ? [] : await Task.Run(() => _trophies.InYear(year, Config.OnlineInfo));
        // Von den anderen Launchern zählt, was schon einmal geladen wurde
        var others = Config.OwnTimesOnly ? [] : await Task.Run(() => Games.Where(g => SourceOf(g) is { } s and not SteamTrophies).SelectMany(g => SourceOf(g)!.Known(g)
            .Where(t => t.Unlocked is { } at && at.ToLocalTime().Year == year).Select(t => new UnlockedTrophy(0, g.Title, t, t.Unlocked!.Value.ToLocalTime()))).ToList());
        return YearReview.Build(year, Config, [.. Games, .. NotInstalled], [.. trophies, .. others]);
    }

    // ---- Profile ----

    /// <summary>false, solange ein Spiel läuft: Die Spielzeit soll beim richtigen Profil landen.</summary>
    public bool SwitchProfile(string id)
    {
        if (Session.Phase != SessionPhase.Idle) return false;
        var done = false;
        Store.Update(c => done = Profiles.Switch(c, id));
        if (done) foreach (var g in Games) GameLibrary.Apply(g, Config);
        return done;
    }

    public void RemoveProfile(string id)
    {
        ProfileData? gone = null;
        Store.Update(c => gone = Profiles.Remove(c, id));
        Pictures.DeleteCopy(gone?.Picture, ArtFolder);
    }

    // ---- Eigene Bilder ----

    /// <summary>Beschreibungen gibt es je Sprache, also auch je eine Datei dafür.</summary>
    private GameInfoService Infos() => Demo ? new(null, _ => Task.FromResult<string?>(null))
        : new(Path.Combine(Path.GetDirectoryName(ConfigStore.DefaultPath)!, English ? "spieleinfos-en.json" : "spieleinfos.json"));

    /// <summary>„de“, „en“ oder „auto“.</summary>
    public void Speak(string language)
    {
        Store.Update(c => c.Language = language);
        Lang.Use(language);
        if (Core.Config.Unnamed(Config.ProfileName)) Store.Update(c => c.ProfileName = new Config().ProfileName);
        Info = Infos();
        foreach (var g in Games) Info.Apply(g);
        LoadInfos();
    }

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
    private bool Running => _clock.IsRunning && _clock.Elapsed.TotalSeconds > Delay && _clock.Elapsed.TotalSeconds < 90;
    public IReadOnlyList<ProcessInfo> Processes() => [new(1, "chrome", DateTime.UnixEpoch), new(2, "OneDrive", DateTime.UnixEpoch), new(3, "Discord", DateTime.UnixEpoch)];
    public IReadOnlyList<int> Pids() => Running ? [99] : [];
    private string _folder = @"C:\Demo";
    public string? PathOf(int pid) => pid == 99 ? _folder + @"\spiel.exe" : null;
    public ProcessPriorityClass? GetPriority(int pid) => ProcessPriorityClass.Normal;
    public bool SetPriority(int pid, ProcessPriorityClass priority) => true;
    public Guid? GetPowerPlan() => _plan;
    public bool SetPowerPlan(Guid plan) { _plan = plan; return true; }
    public bool RequestClose(int pid) { _clock.Reset(); return true; }
    public void Kill(int pid) => _clock.Reset();
    public Guid? GetPowerMode() => null;
    public bool SetPowerMode(Guid mode) => false;
    public bool Throttle(int pid, bool on) => true;
    public void StayAwake() { }
    public void Launch(Game game) { _folder = game.Folders[0]; _clock.Restart(); }
    /// <summary>So viele Sekunden braucht das Beispielspiel zum Starten. Tests halten es damit an, statt gegen die Uhr zu laufen.</summary>
    internal static double Delay { get; set; } = 2;
    /// <summary>Für Tests: ab wann das Spiel ein Fenster zeigt. null heißt wie unter Linux nicht feststellbar.</summary>
    internal static bool? Window { get; set; }
    public bool? ShowsWindow(IReadOnlyList<int> pids) => Window;
}

internal static class DemoData
{
    public static IReadOnlyList<Friend> Friends => SteamFriends.Sort(
    [
        new(1, "Mira") { State = FriendState.InGame, Game = T("Sternenfracht") }, new(2, "Jonas") { State = FriendState.InGame, Game = T("Waldhüter") },
        new(3, "Kante_88") { State = FriendState.Online }, new(4, "Pixelpaula") { State = FriendState.Online },
        new(5, "Emre") { State = FriendState.Offline }, new(6, "Nachtfalke") { State = FriendState.Offline }, new(7, "Lotte") { State = FriendState.Unknown }
    ]);

    public static long Size(Game g) => (long)((new[] { 68.4, 24.1, 112.7, 8.3, 96.5, 3.2, 71.9, 0.9, 14.6, 5.4, 2.1, 51.3, 33.8, 1.7, 45.2, 0.4 })[int.Parse(g.Id[(g.Id.IndexOf(':') + 1)..]) % 16] * (1L << 30));
    public static IReadOnlyList<Disk> Disks => [new(@"C:\", T("System"), 118L << 30, 953L << 30), new(@"D:\", T("Spiele"), 642L << 30, 1862L << 30)];

    public static IReadOnlyList<Trophy> Trophies(Game g)
    {
        if (g.Store != "Steam" || g.PlaySeconds == 0) return [];
        (string Name, string Text, double Percent, int DaysAgo, bool Hidden)[] list =
        [
            (T("Erster Schritt"), T("Verlasse das Startdorf."), 91.2, 80, false), (T("Lichtfänger"), T("Sammle 100 Polarlichter."), 48.5, 41, false), (T("Kalte Füße"), T("Überstehe eine Nacht ohne Feuer."), 22.7, 12, false),
            (T("Gipfelruhe"), T("Erreiche den höchsten Punkt der Karte."), 3.4, 2, false), (T("Alle Wege"), T("Entdecke jeden Ort."), 6.1, -1, false), (T("Wolfsfreund"), T("Gewinne das Vertrauen des Rudels."), 31, -1, false),
            (T("Das Ende"), T("Ein Geheimnis."), 17.8, -1, true), (T("Ohne Kratzer"), T("Beende das Spiel ohne eine Niederlage."), 0.9, -1, false)
        ];
        return list.Select((t, i) => new Trophy("t" + i, t.Name, t.Text, t.Hidden, null, null) { Percent = t.Percent, Unlocked = t.DaysAgo < 0 ? null : DateTime.UtcNow.AddDays(-t.DaysAgo) }).ToList();
    }

    public static YearReview Year(int year, IReadOnlyList<Game> games)
    {
        var config = new Config();
        var random = new Random(7);
        for (var day = new DateTime(year, 1, 3); day.Year == year; day = day.AddDays(random.Next(1, 5)))
            config.Days[PlayDiary.Key(day)] = new() { [games[random.Next(random.Next(1, 7))].Id] = random.Next(1, day.DayOfWeek is DayOfWeek.Saturday ? 9 : 4) * 3000 };
        var trophies = Enumerable.Range(0, 37).Select(i => new UnlockedTrophy(1, T("Nordlicht"), Trophies(games[0])[i % 4] with { Id = "t" + i }, new DateTime(year, 1 + i % 12, 5))).ToList();
        return YearReview.Build(year, config, games, trophies);
    }

    private static readonly Dictionary<bool, IReadOnlyList<Game>> Absent = [];
    public static IReadOnlyList<Game> NotInstalled => Absent.TryGetValue(Lang.English, out var known) ? known : Absent[Lang.English] = new[] { (T("Eisfeld"), 12), (T("Kartenkönig"), 0), (T("Sandsturm"), 63), (T("Waldhüter"), 0), (T("Zeitriss"), 4) }.Select((d, i) => new Game
    {
        Id = "steam:" + (900 + i), Store = "Steam", Title = d.Item1, Launch = LaunchKind.Uri, LaunchTarget = "", Installed = false, PlaySeconds = d.Item2 * 3600L, Hero = i == 0 ? Painting("eisfeld") : null
    }).ToList();

    /// <summary>Gemeinfreie Gemälde statt echter Spielebilder, siehe Assets/Demo/QUELLEN.md.</summary>
    private static readonly string[] Art = ["nordlicht", "kupferstadt", "sternenfracht", "moor", "asphalt", "muehle", "tiefenrausch", "papierkrieger", "hexenkessel", "inselreich", "funkstille", "orbit", "wolfsspur", "zahnrad", "glashaus", "quellcode"];

    private static string? Painting(string name) => $"avares://Gameview/Assets/Demo/{name}.jpg" is var art && Avalonia.Platform.AssetLoader.Exists(new Uri(art)) ? art : null;

    public static IReadOnlyList<Game> Games(Config config)
    {
        (string Title, string Store, int Hours, int DaysAgo)[] list =
        [
            (T("Nordlicht"), "Steam", 84, 0), (T("Kupferstadt"), "Epic Games", 31, 1), (T("Sternenfracht"), "Steam", 212, 3),
            (T("Moor & Magie"), "GOG", 17, 6), (T("Asphalt Null"), "Xbox", 9, 9), (T("Die letzte Mühle"), "Steam", 5, 14),
            (T("Tiefenrausch"), "Ubisoft Connect", 44, 20), (T("Papierkrieger"), "Epic Games", 2, 33), (T("Hexenkessel"), "Steam", 0, -1),
            (T("Inselreich"), "GOG", 0, -1), (T("Funkstille"), "Steam", 0, -1), (T("Orbit Rallye"), "Xbox", 0, -1),
            (T("Wolfsspur"), "EA App", 0, -1), (T("Zahnrad"), "Steam", 0, -1), (T("Glashaus"), "Battle.net", 0, -1), (T("Quellcode"), "Steam", 0, -1)
        ];
        config.Folders = [new GameFolder { Name = T("Mit Freunden"), Games = ["demo:1", "demo:4", "demo:11"] }];
        config.Favorites = ["demo:0", "demo:2", "demo:3", "demo:6"];
        return list.Select((d, i) =>
        {
            var g = new Game
            {
                Hero = Painting(Art[i]),
                Id = "demo:" + i, Store = d.Store, Title = d.Title, Launch = LaunchKind.Uri, LaunchTarget = "", Folders = [i % 3 == 1 ? @"C:\Demo" : @"D:\Demo"],
                PlaySeconds = d.Hours * 3600L, LastPlayed = d.DaysAgo < 0 ? null : DateTime.UtcNow.AddDays(-d.DaysAgo)
            };
            GameLibrary.Apply(g, config);
            return g;
        }).ToList();
    }
}
