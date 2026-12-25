using System.Diagnostics;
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
            if (_round++ % (Model.Waiting ? 2 : 12) == 0 && Model.Session.Phase == SessionPhase.Idle)
                foreach (var title in await Model.CheckDownloads()) Toast($"{title} ist installiert");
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
        if (Model.Installing.TryGetValue(g.Id, out var running)) return $"Wird installiert, {running.Percent} %";
        if (uint.TryParse(g.Id[(g.Id.IndexOf(':') + 1)..], out var id) && Model.Downloads.TryGetValue(id, out var percent)) return $"Steam lädt es gerade, {percent} %";
        return g.PlaySeconds >= 60 ? $"Nicht installiert, {Ui.PlayTime(g.PlaySeconds)}" : "Nicht installiert";
    }

    public void Install(Game g)
    {
        if (g.Id.StartsWith("epic:")) { InstallEpic(g); return; }
        if (Model.Unix is { } u && (u.WindowsSteam12 is not null || u.WindowsSteam is { Available: true })) { InstallOnMac(g); return; }
        Ask($"{g.Title} installieren?", SteamInstallText, ("Installieren", () => InstallWithSteam(g)), ("Abbrechen", () => { }));
    }

    private void InstallWithSteam(Game g)
    {
        if (Model.Demo) { Toast("In der Demo passiert hier nichts"); return; }
        Model.WaitFor(g);
        Minimize?.Invoke();
        WindowsTools.OpenUrl(g.LaunchTarget);
    }

    // ---------- Updates ----------

    private DateTime _nextUpdate = DateTime.UtcNow.AddSeconds(20);
    private Version? _declined;

    public async void CheckUpdate(bool fromUser)
    {
        if (Model.Updater is not { } updater) { if (fromUser) Toast("In der Demo gibt es keine Updates"); return; }
        if (fromUser) Toast("Suche nach Updates …");
        var (reached, update) = await updater.Check();
        if (update is null)
        {
            if (fromUser) Toast(reached ? "Du hast die neueste Version" : "Es ist kein öffentliches Release erreichbar");
            return;
        }
        if (!fromUser && (HasOverlay || update.Version == _declined)) return;
        OfferUpdate(update, () => Install(updater, update));
    }

    internal void OfferUpdate(Update update, Action install) =>
        Ask($"Gameview {update.Version} ist da", "Der Download dauert meist unter einer Minute. Danach startet Gameview neu, deine Einstellungen bleiben.",
            ("Jetzt aktualisieren", install), ("Später", () => _declined = update.Version));

    private async void Install(Updater updater, Update update)
    {
        Toast("Update wird geladen …");
        try { await Task.Run(() => updater.Install(update)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or HttpRequestException or TaskCanceledException)
        {
            Ask("Update fehlgeschlagen", e.Message + "\n\nDeine bisherige Version bleibt unverändert.", ("OK", () => { }));
            return;
        }
        if (Model.Session.Phase != SessionPhase.Idle) { Toast("Das Update ist beim nächsten Start aktiv"); return; }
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
        if (cards.Count < 2) { Toast(Graphics.Used == false ? "Windows meldet keine Grafikkarte" : "Dein PC hat nur diese Grafikkarte"); return; }
        void Take(bool sparing)
        {
            Model.Store.Update(c => c.SparingGpu = sparing);
            if (sparing == Graphics.Sparing) { Toast("Diese Karte ist schon in Gebrauch"); return; }
            Ask("Gameview neu starten?", "Die andere Grafikkarte zeichnet ab dem nächsten Start.", ("Jetzt neu starten", StartAgain), ("Später", () => { }));
        }
        Menu("Womit soll Gameview zeichnen?", "", [
            ($"Stark: {cards[0].Name}", Model.Config.SparingGpu ? null : "check", () => Take(false)), ($"Sparsam: {cards[^1].Name}", Model.Config.SparingGpu ? "check" : null, () => Take(true)), ("Abbrechen", null, () => { })], 860);
    }

    // ---------- Controller ----------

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
        Menu("Adaptive Trigger", "Nur mit DualSense, am besten per USB. Der Effekt gilt während des ganzen Spiels.", Triggers.Choices.Select(c => ($"{c.Name}: {c.Text}", (string?)(c.Mode == now ? "check" : null), (Action)(() =>
        {
            Model.Store.Update(x => { if (c.Mode == TriggerMode.Off) x.GameTriggers.Remove(g.Id); else x.GameTriggers[g.Id] = c.Mode; });
            done();
            _preview = c.Mode == TriggerMode.Off ? null : c.Mode;
            if (_preview is not null) Toast($"{c.Name}: Drück L2 und R2 zum Ausprobieren");
        }))).Append(("Abbrechen", null, () => { })), 940);
    }
}
