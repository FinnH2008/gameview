namespace Gameview.Core.Library;

/// <summary>Auf dem Mac: Spiele aus einem Windows-Steam, das du in eine Wine-Umgebung installiert hast.</summary>
public sealed class WineSteamScanner(string prefixes, params string[] more) : IStoreScanner
{
    public string Store => "Steam";

    public IEnumerable<Game> Scan()
    {
        foreach (var prefix in (Directory.Exists(prefixes) ? Directory.EnumerateDirectories(prefixes) : []).Concat(more))
        {
            var root = Path.Combine(prefix, "drive_c", "Program Files (x86)", "Steam");
            var exe = Path.Combine(root, "steam.exe");
            if (!File.Exists(exe)) continue;
            foreach (var g in new SteamScanner(new SteamAt(root)).Scan())
                yield return new Game
                {
                    Id = g.Id, Store = Store, Title = g.Title, Launch = LaunchKind.Exe, LaunchTarget = exe, LaunchArgs = "-applaunch " + g.Id["steam:".Length..],
                    WindowsProgram = true, Prefix = prefix, Folders = g.Folders, Cover = g.Cover, Hero = g.Hero, WeakArt = g.WeakArt,
                    PlaySeconds = g.PlaySeconds, LastPlayed = g.LastPlayed
                };
        }
    }
}
