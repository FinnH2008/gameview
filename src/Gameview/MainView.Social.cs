using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Gameview.Core;
using Gameview.Core.Host;
using Gameview.Core.Online;

namespace Gameview;

// Steam-Freunde und Auswahl der Titelmusik.
public sealed partial class MainView
{
    private static readonly Color InGame = Color.Parse("#6CC04A"), Online = Color.Parse("#4AA8E0");
    private Overlay? _friendsOverlay;

    private void ShowFriend(Friend f)
    {
        // Steam öffnet eigene Fenster, die hinter dem Vollbild verschwinden würden
        Action Steam(string url) => () =>
        {
            if (Model.Demo) { Toast("In der Demo passiert hier nichts"); return; }
            Minimize?.Invoke();
            WindowsTools.OpenUrl(url);
        };
        var options = new List<(string, string?, Action)>
        {
            ("Nachricht schreiben", null, Steam($"steam://friends/message/{f.Id}")),
            ("Steam-Profil ansehen", "info", Steam($"steam://url/SteamIDPage/{f.Id}"))
        };
        var same = f.Game is null || Model.Session.Phase != SessionPhase.Idle ? null
            : Model.Visible.FirstOrDefault(g => GameInfoService.Normalize(g.Title) == GameInfoService.Normalize(f.Game));
        if (same is not null) options.Insert(0, ($"{same.Title} auch spielen", "play", () => { if (_friendsOverlay is { } o) { _friendsOverlay = null; Remove(o); } Launch(same); }));
        options.Add(("Schließen", null, () => { }));
        Menu(f.Name, f.State switch { FriendState.InGame => $"Spielt {f.Game}", FriendState.Online => "Online", FriendState.Offline => "Offline", _ => "Zeigt den Status nicht öffentlich" }, options);
    }

    // ---------- Meldungen ----------

    private DateTime _nextFriends = DateTime.UtcNow.AddSeconds(10);

    /// <summary>Alle fünf Minuten nachsehen, solange Gameview vorne ist.</summary>
    private async void WatchFriends()
    {
        if (Model.Demo || !Model.Config.Friends || DateTime.UtcNow < _nextFriends || TopLevel.GetTopLevel(this) is not Window { IsActive: true }) return;
        _nextFriends = DateTime.UtcNow.AddMinutes(5);
        var before = Model.Friends;
        await Model.RefreshFriends();
        if (Started(before, Model.Friends) is { Length: > 0 } text) Toast(text);
    }

    /// <summary>Text für alle, die seit dem letzten Mal ein Spiel gestartet haben.</summary>
    internal static string Started(IReadOnlyList<Friend> before, IReadOnlyList<Friend> now)
    {
        if (before.Count == 0) return ""; // beim ersten Laden ist nichts davon eine Neuigkeit
        var old = before.ToDictionary(f => f.Id);
        var started = now.Where(f => f is { State: FriendState.InGame, Game: not null } && old.TryGetValue(f.Id, out var o) && o.State != FriendState.Unknown && o.Game != f.Game).ToList();
        return started.Count switch { 0 => "", 1 => $"{started[0].Name} spielt jetzt {started[0].Game}", _ => $"{started[0].Name} und {started.Count - 1} weitere spielen jetzt" };
    }

    // ---------- Titelmusik ----------

    private void ChooseMusic(Game g, Action done)
    {
        void Set(string? choice) { ThemeMusic.Choose(Model, g, choice); Music?.Refresh(); done(); }
        var own = Model.Config.GameMusic.GetValueOrDefault(g.Id);
        var info = Model.Info.Get(g);
        var found = info?.MusicFile is not null || info?.MusicUrl is not null;
        var now = own == "-" ? "Für dieses Spiel ausgeschaltet"
            : own is not null ? Path.GetFileNameWithoutExtension(own)
            : !found ? "Keine passende Musik gefunden"
            : info!.MusicFile is not null ? $"„{info.MusicTitle}“ aus dem Spielordner"
            : $"„{info.MusicTitle}“, Hörprobe von iTunes";
        var options = new List<(string, string?, Action)> { ("Eigene Musik wählen", "music", () => PickMusic(file => Set(file))) };
        if (own is not null) options.Add(("Automatisch suchen", "search", () => Set(null)));
        if (own != "-") options.Add(("Keine Musik für dieses Spiel", "mute", () => Set("-")));
        if (own is null && info is { MusicFile: null, MusicLink: { Length: > 0 } link }) options.Add(("Bei Apple Music ansehen", "info", () => { Minimize?.Invoke(); WindowsTools.OpenUrl(link); }));
        options.Add(("Abbrechen", null, () => { }));
        Menu("Titelmusik", now, options);
    }

    private async void PickMusic(Action<string> done)
    {
        var files = await Task.Run(() => new[] { Environment.GetFolderPath(Environment.SpecialFolder.MyMusic), Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads") }
            .Where(f => f.Length > 0).SelectMany(f => LocalMusic.Recent(f, 5)).ToList());
        var options = files.Select(f => (Path.GetFileNameWithoutExtension(f), (string?)"music", (Action)(() => done(f)))).ToList();
        options.Add(("Andere Datei suchen (Maus nötig)", "folder", async () =>
        {
            if (TopLevel.GetTopLevel(this) is not { } top) return;
            var chosen = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
                { Title = "Musik wählen", FileTypeFilter = [new FilePickerFileType("Musik") { Patterns = LocalMusic.Types.Select(t => "*" + t).ToList() }] });
            if (chosen.FirstOrDefault()?.TryGetLocalPath() is { } file) done(file);
        }));
        options.Add(("Abbrechen", null, () => { }));
        Menu("Musik wählen", files.Count == 0 ? "In Musik und Downloads liegen keine Musikdateien." : "Neueste Dateien aus Musik und Downloads", options);
    }
}
