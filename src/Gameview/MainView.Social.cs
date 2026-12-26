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
    // ---------- Erfolge von Epic und Xbox ----------

    internal string EpicState => Model.Epic is { SignedIn: true } epic ? epic.Account ?? T("An") : T("Anmelden");
    internal string XboxState => Model.Xbox is { SignedIn: true } xbox ? xbox.Name ?? T("An") : Model.XboxApp is null && !Model.Demo ? T("Einrichten") : T("Anmelden");

    internal void EpicAccount()
    {
        if (Model.Epic is not { } epic) { Toast(T("In der Demo passiert hier nichts")); return; }
        if (!epic.SignedIn) { EpicSignIn(); return; }
        Ask(T($"Epic-Konto: {epic.Account}"), T("Erfolge deiner Epic-Spiele stehen auf der Spielseite."), (T("Abmelden"), async () => { await Model.LeaveEpic(); Toast(T("Abgemeldet")); Rebuild(); }), (T("Schließen"), () => { }));
    }

    internal void XboxAccount()
    {
        if (Model.Xbox is not { } xbox) { Toast(T("In der Demo passiert hier nichts")); return; }
        if (xbox.SignedIn) Ask(T($"Xbox-Konto: {xbox.Name}"), T("Erfolge deiner Xbox-Spiele stehen auf der Spielseite."), (T("Abmelden"), () => { Model.LeaveXbox(); Toast(T("Abgemeldet")); Rebuild(); }), (T("Schließen"), () => { }));
        else if (Model.XboxApp is { } app) XboxSignIn(xbox, app);
        else Ask(T("Xbox-Erfolge"), T("Microsoft verrät sie nur angemeldeten Apps. Dafür braucht Gameview einmal eine kostenlose Nummer von Microsoft: portal.azure.com, „App-Registrierungen“, „Persönliche Microsoft-Konten“, dann „Öffentliche Clientflows zulassen“. Hier trägst du die „Anwendungs-ID“ ein."),
            (T("Nummer eintragen"), () => ShowKeyboard(T("Anwendungs-ID von Microsoft"), "", text =>
            {
                if (Core.Online.XboxLive.IsApp(text.Trim())) { Model.Store.Update(c => c.XboxApp = text.Trim()); Rebuild(); XboxSignIn(xbox, text.Trim()); }
                else if (text.Length > 0) Toast(T("Das ist keine Anwendungs-ID. Sie sieht so aus: 1234abcd-12ab-34cd-56ef-1234567890ab"));
            })),
            (T("Seite von Microsoft öffnen"), () => { Minimize?.Invoke(); WindowsTools.OpenUrl("https://portal.azure.com/#view/Microsoft_AAD_RegisteredApps/ApplicationsListBlade"); }), (T("Abbrechen"), () => { }));
    }

    /// <summary>Anmelden wie auf dem Fernseher: Code hier ablesen, auf dem Handy eintippen.</summary>
    private async void XboxSignIn(Core.Online.XboxLive xbox, string app)
    {
        if (await xbox.Begin(app) is not { } code) { Toast(T("Microsoft antwortet gerade nicht oder kennt die Nummer nicht")); return; }
        using var stop = new CancellationTokenSource();
        Overlay? me = null;
        me = ShowCode(T("Bei Xbox anmelden"), code.Page, code.Code, () => { stop.Cancel(); Remove(me!); });
        try
        {
            var ok = await xbox.Finish(app, code, stop.Token);
            Remove(me);
            Toast(ok ? T($"Angemeldet als {xbox.Name ?? T("Spieler")}") : T("Das hat nicht geklappt. Braucht dein Konto vielleicht noch ein Xbox-Profil?"));
            Rebuild();
        }
        catch (OperationCanceledException) { }
    }

    private Overlay ShowCode(string title, string page, string code, Action close, bool whole = false)
    {
        var big = Ui.Text(code, 72, Skin.Text, FontWeight.Bold);
        big.LetterSpacing = 8;
        big.HorizontalAlignment = HorizontalAlignment.Center;
        big.Margin = new Thickness(0, 18, 0, 26);
        return Push(Style.Dialog(Skin, title, whole ? page : T($"Öffne auf dem Handy oder PC die Seite {page.Replace("https://", "").Replace("www.", "")} und gib diesen Code ein. Danach geht es hier von selbst weiter."), 760,
            [big, Option(T("Abbrechen"), "close", close)]), close);
    }

    // ---------- Discord ----------

    internal void ToggleDiscord()
    {
        if (Model.Config.Discord && Model.DiscordApp is not null && !Model.Discord.Refused) Set(c => c.Discord = false);
        else if (Model.DiscordApp is not null && !Model.Discord.Refused) Set(c => c.Discord = true);
        else SetUpDiscord();
    }

    private void Set(Action<Config> change)
    {
        Model.Store.Update(change);
        Model.TellDiscord();
        Rebuild();
    }

    /// <summary>Discord zeigt nur den Status von Apps, die dort angemeldet sind.</summary>
    private void SetUpDiscord()
    {
        const string page = "https://discord.com/developers/applications";
        var options = new List<(string, Action)>
        {
            (T("Nummer eintragen"), () => ShowKeyboard(T("Application ID von Discord"), Model.Config.DiscordApp ?? "", text =>
            {
                var id = new string(text.Where(char.IsAsciiDigit).ToArray());
                if (Core.Host.DiscordStatus.IsApp(id)) { Set(c => (c.DiscordApp, c.Discord) = (id, true)); Toast(T("Discord zeigt jetzt, was du spielst")); }
                else if (text.Length > 0) Toast(T("Das ist keine Nummer von Discord. Sie hat 17 bis 20 Ziffern."));
            })),
            (T("Seite von Discord öffnen"), () => { Minimize?.Invoke(); WindowsTools.OpenUrl(page); })
        };
        if (Model.Config.Discord) options.Add((T("Wieder ausschalten"), () => Set(c => c.Discord = false)));
        options.Add((T("Abbrechen"), () => { }));
        Ask(T("Spielstatus in Discord"), T($"Discord möchte für jede App eine Nummer. Sie ist kostenlos und in einer Minute angelegt: Auf {page["https://".Length..]} meldest du dich an, wählst „New Application“, nennst sie „Gameview“ und trägst hier die „Application ID“ ein."), [.. options]);
    }

    private static readonly Color InGame = Color.Parse("#6CC04A"), Online = Color.Parse("#4AA8E0");
    private Overlay? _friendsOverlay;

    private void ShowFriend(Friend f)
    {
        // Steam öffnet eigene Fenster, die hinter dem Vollbild verschwinden würden
        Action Steam(string url) => () =>
        {
            if (Model.Demo) { Toast(T("In der Demo passiert hier nichts")); return; }
            Minimize?.Invoke();
            WindowsTools.OpenUrl(url);
        };
        var options = new List<(string, string?, Action)>
        {
            (T("Nachricht schreiben"), null, Steam($"steam://friends/message/{f.Id}")),
            (T("Steam-Profil ansehen"), "info", Steam($"steam://url/SteamIDPage/{f.Id}"))
        };
        var same = f.Game is null || Model.Session.Phase != SessionPhase.Idle ? null
            : Model.Visible.FirstOrDefault(g => GameInfoService.Normalize(g.Title) == GameInfoService.Normalize(f.Game));
        if (same is not null) options.Insert(0, (T($"{same.Title} auch spielen"), "play", () => { if (_friendsOverlay is { } o) { _friendsOverlay = null; Remove(o); } Launch(same); }));
        options.Add((T("Schließen"), null, () => { }));
        Menu(f.Name, f.State switch { FriendState.InGame => T($"Spielt {f.Game}"), FriendState.Online => T("Online"), FriendState.Offline => T("Offline"), _ => T("Zeigt den Status nicht öffentlich") }, options);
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
        return started.Count switch { 0 => "", 1 => T($"{started[0].Name} spielt jetzt {started[0].Game}"), _ => T($"{started[0].Name} und {started.Count - 1} weitere spielen jetzt") };
    }

    // ---------- Titelmusik ----------

    private void ChooseMusic(Game g, Action done)
    {
        void Set(string? choice) { ThemeMusic.Choose(Model, g, choice); Music?.Refresh(); done(); }
        var own = Model.Config.GameMusic.GetValueOrDefault(g.Id);
        var info = Model.Info.Get(g);
        var found = info?.MusicFile is not null || info?.MusicUrl is not null;
        var now = own == "-" ? T("Für dieses Spiel ausgeschaltet")
            : own is not null ? Path.GetFileNameWithoutExtension(own)
            : !found ? T("Keine passende Musik gefunden")
            : info!.MusicFile is not null ? T($"„{info.MusicTitle}“ aus dem Spielordner")
            : T($"„{info.MusicTitle}“, Hörprobe von iTunes");
        var options = new List<(string, string?, Action)> { (T("Eigene Musik wählen"), "music", () => PickMusic(file => Set(file))) };
        if (own is not null) options.Add((T("Automatisch suchen"), "search", () => Set(null)));
        if (own != "-") options.Add((T("Keine Musik für dieses Spiel"), "mute", () => Set("-")));
        if (own is null && info is { MusicFile: null, MusicLink: { Length: > 0 } link }) options.Add((T("Bei Apple Music ansehen"), "info", () => { Minimize?.Invoke(); WindowsTools.OpenUrl(link); }));
        options.Add((T("Abbrechen"), null, () => { }));
        Menu(T("Titelmusik"), now, options);
    }

    private async void PickMusic(Action<string> done)
    {
        var files = await Task.Run(() => new[] { Environment.GetFolderPath(Environment.SpecialFolder.MyMusic), Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads") }
            .Where(f => f.Length > 0).SelectMany(f => LocalMusic.Recent(f, 5)).ToList());
        var options = files.Select(f => (Path.GetFileNameWithoutExtension(f), (string?)"music", (Action)(() => done(f)))).ToList();
        options.Add((T("Andere Datei suchen (Maus nötig)"), "folder", async () =>
        {
            if (TopLevel.GetTopLevel(this) is not { } top) return;
            var chosen = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
                { Title = T("Musik wählen"), FileTypeFilter = [new FilePickerFileType(T("Musik")) { Patterns = LocalMusic.Types.Select(t => "*" + t).ToList() }] });
            if (chosen.FirstOrDefault()?.TryGetLocalPath() is { } file) done(file);
        }));
        options.Add((T("Abbrechen"), null, () => { }));
        Menu(T("Musik wählen"), files.Count == 0 ? T("In Musik und Downloads liegen keine Musikdateien.") : T("Neueste Dateien aus Musik und Downloads"), options);
    }
}
