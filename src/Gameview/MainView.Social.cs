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

    public async void ShowFriends()
    {
        if (_friendsOverlay is not null) return;
        var list = new ContentControl { HorizontalContentAlignment = HorizontalAlignment.Stretch };
        void Close() { if (_friendsOverlay is { } o) { _friendsOverlay = null; Remove(o); } }

        void Fill(string? note)
        {
            var friends = Model.Friends;
            var column = Ui.Column(6);
            void Text(string s) { var t = Ui.Text(s, 23, Skin.Muted); t.TextWrapping = TextWrapping.Wrap; t.Margin = new Thickness(6, 10); column.Children.Add(t); }
            if (note is not null) Text(note);
            foreach (var group in friends.GroupBy(f => f.State))
            {
                var name = group.Key switch { FriendState.InGame => "Im Spiel", FriendState.Online => "Online", FriendState.Offline => "Offline", _ => "Status verborgen" };
                var heading = Ui.Text($"{name}   {group.Count()}", 21, Skin.Muted, FontWeight.SemiBold);
                heading.Margin = new Thickness(6, 18, 0, 4);
                column.Children.Add(heading);
                foreach (var f in group) column.Children.Add(FriendRow(f, column.Children.Count < 80)); // bei Hunderten Freunden nicht alle Bilder laden
            }
            // Ohne Freunde braucht der Controller trotzdem etwas zum Anwählen
            if (friends.Count == 0) column.Children.Add(Option("Schließen", null, Close));
            list.Content = new ScrollViewer { Content = column, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden };
        }

        var enabled = Model.Config.Friends;
        Fill(!enabled ? "Steam-Freunde sind in den Einstellungen ausgeschaltet." : Model.Friends.Count == 0 ? "Freunde werden geladen …" : null);
        var title = Ui.Text("Freunde", 40, Skin.Text, Skin.TitleWeight);
        title.Margin = new Thickness(6, 0, 0, 10);
        var grid = new Grid { RowDefinitions = new RowDefinitions("Auto,*"), Children = { title, list } };
        Grid.SetRow(list, 1);
        var panel = new Border
        {
            HorizontalAlignment = HorizontalAlignment.Right, Width = 620, Padding = new Thickness(40, 50, 40, 90), Child = grid,
            Background = Ui.Brush(Skin.Light ? Color.Parse("#F7F7F7") : Color.FromRgb(Skin.Panel.R, Skin.Panel.G, Skin.Panel.B)), BoxShadow = BoxShadows.Parse("0 0 80 0 #A0000000")
        };
        var me = _friendsOverlay = Push(panel, Close, dim: 0.55);
        if (!enabled) return;
        var result = await Model.RefreshFriends();
        if (_friendsOverlay != me) return;
        var key = Nav.Current?.Key;
        Fill(result switch
        {
            FriendsResult.NoSteam => "Auf diesem PC ist niemand bei Steam angemeldet. Melde dich einmal in Steam an, dann erscheinen deine Freunde hier.",
            FriendsResult.Offline => "Steam antwortet gerade nicht. Der Status ist vielleicht veraltet.",
            _ when Model.Friends.Count == 0 => "Keine Freunde gefunden. Stelle in Steam deine Freundesliste auf öffentlich, falls hier jemand fehlt.",
            _ => null
        });
        if (_overlays.Count == 0 || _overlays[^1] != me) return;
        UpdateLayout();
        Nav.FocusKey(key);
    }

    private NavItem FriendRow(Friend f, bool withPicture)
    {
        var item = new NavItem
        {
            Key = "friend:" + f.Id, Group = "overlay", CornerRadius = new CornerRadius(Math.Min(Skin.Radius, 16)), BorderThickness = new Thickness(3), Padding = new Thickness(14, 10),
            Confirm = () => ShowFriend(f)
        };
        var dim = f.State is FriendState.Offline or FriendState.Unknown;
        var face = new Panel { Children = { Ui.Text(f.Name[..1].ToUpper(), 27, Colors.White, FontWeight.SemiBold).At(HorizontalAlignment.Center, VerticalAlignment.Center) } };
        if (f.Avatar is { } url && withPicture) LoadInto(face, url, 128);
        var avatar = new Border
        {
            Width = 60, Height = 60, CornerRadius = new CornerRadius(30), ClipToBounds = true, Child = face, Opacity = dim ? 0.55 : 1,
            Background = Ui.Brush(Color.Parse(ProfileColors[f.Id % (ulong)ProfileColors.Length]))
        };
        var name = Ui.Text(f.Name, 25, dim ? Skin.Muted : Skin.Text, FontWeight.Medium, 400);
        var text = Ui.Column(1, name);
        text.VerticalAlignment = VerticalAlignment.Center;
        if (!dim) text.Children.Add(Ui.Text(f.State == FriendState.InGame ? f.Game ?? "Im Spiel" : "Online", 20, Skin.Light ? Skin.Text : f.State == FriendState.InGame ? InGame : Online, maxWidth: 400));
        item.Child = Ui.Row(18, avatar, text);
        item.Look = on =>
        {
            item.Background = on ? Ui.Brush(Skin.Muted, 0.2) : Brushes.Transparent;
            item.BorderBrush = on ? Ui.Brush(Skin.Ring) : Brushes.Transparent;
        };
        item.Look(false);
        return item;
    }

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
