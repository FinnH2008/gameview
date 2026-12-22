namespace Gameview.Core.Host;

/// <summary>Merkt, wenn ein Spiel außerhalb von Gameview startet. Sieht sich jeden Prozess nur einmal an.</summary>
public sealed class GameWatcher(ISystem system, ConfigStore store)
{
    /// <summary>Programme aus Steam, die ständig nebenbei laufen und keine Spiele sind.</summary>
    private static readonly HashSet<string> NotGames =
        ["steam:431960" /* Wallpaper Engine */, "steam:250820" /* SteamVR */, "steam:365670" /* Blender */, "steam:1905180" /* OBS */, "steam:993090" /* Lossless Scaling */, "steam:388080" /* Borderless Gaming */];
    private static readonly string[] Helpers = ["unins", "setup", "redist", "dxwebsetup", "crash", "easyanticheat"];
    private readonly HashSet<int> _seen = [];
    private IReadOnlyList<Game>? _games;

    /// <summary>Ein gerade gestartetes Spiel oder null. Nicht aufrufen, während eine Sitzung läuft.</summary>
    public Game? Check(IReadOnlyList<Game> games)
    {
        if (!store.Data.DetectGames) return null;
        if (!ReferenceEquals(_games, games)) { _games = games; _seen.Clear(); }
        var pids = system.Pids();
        _seen.IntersectWith(pids);
        _skip?.IntersectWith(pids);
        foreach (var pid in pids)
        {
            if (_skip?.Contains(pid) == true || !_seen.Add(pid) || system.PathOf(pid) is not { } path) continue;
            var name = path[(path.LastIndexOfAny(['\\', '/']) + 1)..];
            if (Helpers.Any(h => name.Contains(h, StringComparison.OrdinalIgnoreCase))) continue;
            // Bei verschachtelten Ordnern zählt der genauere
            var hit = games.Where(g => g is { Installed: true, Emulator: null } && !NotGames.Contains(g.Id) && !store.Data.NoDetect.Contains(g.Id))
                .SelectMany(g => g.Folders.Select(f => (Game: g, Folder: f))).Where(x => !IsShared(x.Folder) && GameSession.IsInside(path, x.Folder))
                .OrderByDescending(x => x.Folder.Length).Select(x => x.Game).FirstOrDefault();
            if (hit is not null) return hit;
        }
        return null;
    }

    private HashSet<int>? _skip;

    /// <summary>Alles, was jetzt läuft, künftig übergehen: Der Nutzer will hier nicht begleitet werden.</summary>
    public void Skip() => _skip = system.Pids().ToHashSet();

    /// <summary>Sammelordner wie Downloads oder der Desktop enthalten auch anderes als das Spiel.</summary>
    private static bool IsShared(string folder)
    {
        var parts = folder.Split(['\\', '/'], StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2) return true;
        var users = Array.FindIndex(parts, p => p.Equals("Users", StringComparison.OrdinalIgnoreCase));
        return users >= 0 && parts.Length < users + 4;
    }
}
