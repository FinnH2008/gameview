using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Gameview.Core;
using Gameview.Core.Host;
using Gameview.Core.Online;

namespace Gameview;

// Hintergrundarbeit, Steam-Installation, Updates und Trigger der DualSense.
public sealed partial class MainView
{
    private bool _checking;
    private int _round;

    /// <summary>Läuft alle fünf Sekunden, auch minimiert.</summary>
    private async void BackgroundWork()
    {
        if (_checking || Model.Demo) return;
        _checking = true;
        try
        {
            if (Model.Session.Phase == SessionPhase.Idle)
            {
                var games = Model.Games;
                if (await Task.Run(() => Model.Watcher.Check(games)) is { } game && Model.Session.Phase == SessionPhase.Idle) _ = Model.Session.Attach(game);
            }
            if (Model.Session.Phase == SessionPhase.Idle) await WatchRemovals();
            if (_round++ % (Model.Waiting ? 2 : 12) == 0 && Model.Session.Phase == SessionPhase.Idle)
                foreach (var title in await Model.CheckDownloads()) Toast(T($"{title} ist installiert"));
            if (DateTime.UtcNow >= _nextUpdate && Model.Config.CheckUpdates && Model.Session.Phase == SessionPhase.Idle && !HasOverlay && _boot is null && _intro is null && IsWindowActive)
            {
                _nextUpdate = DateTime.UtcNow.AddHours(12);
                CheckUpdate(false);
            }
        }
        finally { _checking = false; }
    }

    private bool IsWindowActive => TopLevel.GetTopLevel(this) is Window { IsActive: true };

    // ---------- Steam-Spiele installieren ----------

    public string InstallState(Game g)
    {
        if (Model.Installing.TryGetValue(g.Id, out var running)) return T($"Wird installiert, {running.Percent} %");
        if (uint.TryParse(g.Id[(g.Id.IndexOf(':') + 1)..], out var id) && Model.Downloads.TryGetValue(id, out var percent)) return T($"Steam lädt es gerade, {percent} %");
        return g.PlaySeconds >= 60 ? T($"Nicht installiert, {Ui.PlayTime(g.PlaySeconds)}") : T("Nicht installiert");
    }

    public void Install(Game g)
    {
        if (g.Id.StartsWith("epic:")) { InstallEpic(g); return; }
        if (Model.Unix is { } u && (u.WindowsSteam12 is not null || u.WindowsSteam is { Available: true })) { InstallOnMac(g); return; }
        Ask(T($"{g.Title} installieren?"), SteamInstallText, (T("Installieren"), () => InstallWithSteam(g)), (T("Abbrechen"), () => { }));
    }

    private void InstallWithSteam(Game g)
    {
        if (Model.Demo) { Toast(T("In der Demo passiert hier nichts")); return; }
        Model.WaitFor(g);
        Minimize?.Invoke();
        WindowsTools.OpenUrl(g.LaunchTarget);
    }

    // ---------- Updates ----------

    private DateTime _nextUpdate = DateTime.UtcNow.AddSeconds(20);
    private Version? _declined;

    public async void CheckUpdate(bool fromUser)
    {
        if (Model.Updater is not { } updater) { if (fromUser) Toast(T("In der Demo gibt es keine Updates")); return; }
        if (fromUser) Toast(T("Suche nach Updates …"));
        var (reached, update) = await updater.Check();
        if (update is null)
        {
            if (fromUser) Toast(reached ? T("Du hast die neueste Version") : T("Es ist kein öffentliches Release erreichbar"));
            return;
        }
        if (!fromUser && (HasOverlay || update.Version == _declined)) return;
        OfferUpdate(update, () => Install(updater, update));
    }

    internal void OfferUpdate(Update update, Action install) =>
        Ask(T($"Gameview {update.Version} ist da"), T("Der Download dauert meist unter einer Minute. Danach startet Gameview neu, deine Einstellungen bleiben."),
            (T("Jetzt aktualisieren"), install), (T("Später"), () => _declined = update.Version));

    private async void Install(Updater updater, Update update)
    {
        Toast(T("Update wird geladen …"));
        try { await Task.Run(() => updater.Install(update)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or HttpRequestException or TaskCanceledException)
        {
            Ask(T("Update fehlgeschlagen"), e.Message + T("\n\nDeine bisherige Version bleibt unverändert."), ("OK", () => { }));
            return;
        }
        if (Model.Session.Phase != SessionPhase.Idle) { Toast(T("Das Update ist beim nächsten Start aktiv")); return; }
        StartAgain();
    }

    private void StartAgain()
    {
        Process.Start(new ProcessStartInfo(Environment.ProcessPath!, ["--updated", Environment.ProcessId.ToString()]))?.Dispose();
        Quit?.Invoke();
    }

    /// <summary>Starke oder sparsame Grafikkarte. Umziehen kann das Bild erst beim nächsten Start.</summary>
    public void ChooseCard()
    {
        var cards = Graphics.Cards;
        if (cards.Count < 2) { Toast(Graphics.Used == false ? T("Windows meldet keine Grafikkarte") : T("Dein PC hat nur diese Grafikkarte")); return; }
        void Take(bool sparing)
        {
            Model.Store.Update(c => c.SparingGpu = sparing);
            if (sparing == Graphics.Sparing) { Toast(T("Diese Karte ist schon in Gebrauch")); return; }
            Ask(T("Gameview neu starten?"), T("Die andere Grafikkarte zeichnet ab dem nächsten Start."), (T("Jetzt neu starten"), StartAgain), (T("Später"), () => { }));
        }
        Menu(T("Womit soll Gameview zeichnen?"), "", [
            (T($"Stark: {cards[0].Name}"), Model.Config.SparingGpu ? null : "check", () => Take(false)), (T($"Sparsam: {cards[^1].Name}"), Model.Config.SparingGpu ? "check" : null, () => Take(true)), (T("Abbrechen"), null, () => { })], 860);
    }

    // ---------- Bildschirm ----------

    internal sealed record Place(string Name, PixelRect Area, bool Primary, double Scaling)
    {
        /// <summary>So steht der Bildschirm in den Einstellungen. Der Platz unterscheidet zwei gleiche Geräte.</summary>
        public string Key => $"{Name}|{Area.X},{Area.Y}";
        public string Title => Name.Length > 0 ? Name : T("Bildschirm");
    }

    internal static List<Place> Places(Screens screens) => [.. screens.All.Select(s => new Place(s.DisplayName ?? "", s.Bounds, s.IsPrimary, s.Scaling))];

    /// <summary>Der gewünschte Bildschirm. Fehlt er, zählt ein gleichnamiger an anderer Stelle, sonst der Hauptbildschirm.</summary>
    internal static Place? PickScreen(IReadOnlyList<Place> all, string? wish) =>
        (wish is null ? null : all.FirstOrDefault(s => s.Key == wish) ?? all.FirstOrDefault(s => s.Name.Length > 0 && s.Name == wish.Split('|')[0]))
        ?? all.FirstOrDefault(s => s.Primary) ?? all.FirstOrDefault();

    /// <summary>Kurzform für die Einstellungen.</summary>
    public string ScreenSummary
    {
        get
        {
            if (Model.Config.Screen is not { } wish) return T("Hauptbildschirm");
            var name = wish.Split('|')[0] is { Length: > 0 } n ? n : T("Bildschirm");
            return TopLevel.GetTopLevel(this)?.Screens is { } screens && PickScreen(Places(screens), wish) is { } now && now.Name != wish.Split('|')[0] ? T($"{name}, gerade aus") : name;
        }
    }

    public void ChooseScreen()
    {
        if (TopLevel.GetTopLevel(this) is not Window { Screens: { } screens } window) return;
        var all = Places(screens);
        if (all.Count < 2 && Model.Config.Screen is null) { Toast(T("Es ist nur ein Bildschirm an")); return; }
        void Take(string? key) { Model.Store.Update(c => c.Screen = key); (window as MainWindow)?.PlaceOnScreen(); if (_tab == 3) Rebuild(); }
        string? Mark(string? key) => Model.Config.Screen == key ? "check" : null;
        Menu(T("Auf welchem Bildschirm läuft Gameview?"), T("Die Nummern stehen gerade auf deinen Bildschirmen. Spiele holt Gameview beim Start auf denselben, außer sie laufen im exklusiven Vollbild."),
            [(T("Immer auf dem Hauptbildschirm"), Mark(null), () => Take(null)),
             .. all.Select((s, i) => ($"{i + 1}: {s.Title}, {s.Area.Width} × {s.Area.Height}", Mark(s.Key), (Action)(() => Take(s.Key)))), (T("Abbrechen"), null, () => { })], 940);
        if (window is not MainWindow) return;
        // Auf jedem Bildschirm steht seine Nummer, solange die Auswahl offen ist
        var numbers = all.Select((s, i) => new Floating(Pilot.Plate(Skin, Ui.Text($"{i + 1}", 110, Skin.Text, Avalonia.Media.FontWeight.Bold), new Avalonia.Thickness(60, 10)), s.Area, 0.03, true)).ToList();
        numbers.ForEach(n => n.Show());
        _overlays[^1].Root.DetachedFromVisualTree += (_, _) => numbers.ForEach(n => n.Close());
    }

    /// <summary>Ist ein Bildschirm fest gewählt, soll auch das Spiel dort laufen.</summary>
    private void BringGameHere()
    {
        if (Model.Demo || Model.Config.Screen is null || TopLevel.GetTopLevel(this) is not Window window || window.Screens.ScreenFromWindow(window)?.Bounds is not { } b) return;
        WindowsTools.MoveToMonitor(WindowsTools.GameWindow(Model.Session.Pids), b.X, b.Y, b.Width, b.Height);
    }

    // ---------- Controller ----------

    /// <summary>Den Controller auch im laufenden Spiel zur Maus machen, vom Fenster gesetzt.</summary>
    public Action? TakeMouse { get; set; }

    private TriggerMode? _preview;

    /// <summary>Gewünschter Trigger-Effekt und ob er gegen das Spiel gehalten werden soll.</summary>
    public (TriggerMode Mode, bool Hold) WantedTriggers
    {
        get
        {
            var session = Model.Session;
            if (session.Phase == SessionPhase.Running && session.Game is { } g && !IsWindowActive) return (Model.Config.GameTriggers.GetValueOrDefault(g.Id), true);
            if (_intro is { Leaving: false } intro) return (intro.Triggers, false);
            if (_preview is { } p && HasOverlay) return (p, false);
            return (Model.Config.MenuTriggers && IsWindowActive ? TriggerMode.Click : TriggerMode.Off, false);
        }
    }

    /// <summary>Farbe der Lichtleiste, passend zum Skin.</summary>
    public Color Light => _intro is { Leaving: false } intro ? intro.Light : Skin.Boot is { R: < 60, G: < 60, B: < 60 } ? Skin.Accent : Skin.Boot;

    private void ChooseTriggers(Game g, Action done)
    {
        var now = Model.Config.GameTriggers.GetValueOrDefault(g.Id);
        Menu(T("Adaptive Trigger"), T("Nur mit DualSense, am besten per USB. Der Effekt gilt während des ganzen Spiels."), Triggers.Choices.Select(c => ($"{c.Name}: {c.Text}", (string?)(c.Mode == now ? "check" : null), (Action)(() =>
        {
            Model.Store.Update(x => { if (c.Mode == TriggerMode.Off) x.GameTriggers.Remove(g.Id); else x.GameTriggers[g.Id] = c.Mode; });
            done();
            _preview = c.Mode == TriggerMode.Off ? null : c.Mode;
            if (_preview is not null) Toast(T($"{c.Name}: Drück L2 und R2 zum Ausprobieren"));
        }))).Append((T("Abbrechen"), null, () => { })), 940);
    }
}
