using Avalonia.Controls;
using Avalonia.Threading;
using Gameview.Core;
using Gameview.Core.Host;

namespace Gameview;

// Vom Knopfdruck bis zum Spiel: Gameview bleibt vorne, bis das Fenster des Spiels wirklich da ist.
// Launcher, Ladebilder und der Desktop bleiben so unsichtbar wie bei einer Konsole.
public sealed partial class MainView
{
    /// <summary>So lange darf ein laufendes Spiel ohne Fenster sein, bevor Gameview aus dem Weg geht.</summary>
    private const double Patience = 75;
    /// <summary>Ab dann wartet vermutlich der Launcher auf eine Antwort.</summary>
    internal static double Doubt { get; set; } = 18;

    private DispatcherTimer? _handover;
    private DateTime _since;
    private TextBlock? _launchStatus;
    private bool _looking, _handed;

    /// <summary>true: Gameview soll über allen Fenstern liegen.</summary>
    public event Action<bool>? Front;
    /// <summary>Gameview liegt vorne und wartet auf das Spiel, auch wenn ein Launcher sich den Fokus geschnappt hat.</summary>
    public bool Waiting { get; private set; }

    /// <summary>Gameview liegt hinter dem laufenden Spiel und soll keine Leistung kosten.</summary>
    private bool Behind => !Model.Demo && Model.Session.Phase == SessionPhase.Running && !Waiting && !IsWindowActive;

    private void StayInFront(bool on)
    {
        if (Waiting == on) return;
        Waiting = on;
        Front?.Invoke(on);
    }

    private void Await(Game g)
    {
        _handover?.Stop();
        (_since, _handed) = (DateTime.UtcNow, false);
        // Wo sich Fenster nicht sehen lassen, bleibt es beim Verkleinern, sobald das Spiel läuft
        if (Model.System.ShowsWindow([]) is null) return;
        StayInFront(true);
        var hinted = false;
        var timer = _handover = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        timer.Tick += async (_, _) =>
        {
            if (_looking || timer != _handover) return;
            var session = Model.Session;
            var waited = (DateTime.UtcNow - _since).TotalSeconds;
            if (session.Phase != SessionPhase.Running)
            {
                if (hinted || waited < Doubt || _launchStatus is null || LauncherOf(g) is not { } launcher) return;
                hinted = true;
                _launchStatus.Text = T($"Das dauert. Vielleicht möchte {launcher} etwas von dir wissen?");
                return;
            }
            _looking = true;
            var pids = session.Pids;
            var there = await Task.Run(() => Model.System.ShowsWindow(pids)) == true;
            _looking = false;
            if (timer != _handover || Model.Session.Phase != SessionPhase.Running) return;
            if (there || waited > Patience) HandOver(there);
        };
        timer.Start();
    }

    /// <summary>Das Spiel ist da: Vordergrund abgeben und dahinter liegen bleiben. So blitzt auch am Ende kein Desktop auf.</summary>
    private void HandOver(bool there)
    {
        EndHandover();
        _handed = true;
        BringGameHere();
        // Viele Spiele öffnen ihr Fenster nach dem Ladebild noch einmal neu
        DispatcherTimer.RunOnce(() => { if (Model.Session.Phase == SessionPhase.Running && !IsWindowActive) BringGameHere(); }, TimeSpan.FromSeconds(6));
        if (!there || !BackToGame()) Minimize?.Invoke();
        // Erst wenn das Spiel alles verdeckt, wird dahinter umgeräumt
        DispatcherTimer.RunOnce(() => { if (_handed && !Waiting && Model.Session is { Phase: SessionPhase.Running, Game: { } g }) SwapToQuick(g); }, TimeSpan.FromSeconds(there ? 2.5 : 0.1));
    }

    private void EndHandover()
    {
        _handover?.Stop();
        _handover = null;
        _launchStatus = null;
        if (_question is { } q) { _question = null; Remove(q); }
        StayInFront(false);
    }

    private void SwapToQuick(Game g)
    {
        var old = _sessionOverlay;
        _sessionOverlay = null;
        if (old is not null) Remove(old);
        _sessionOverlay = QuickMenu(g);
    }

    /// <summary>Das Spiel nach vorne holen. Lässt Windows das nicht zu, verkleinert sich Gameview.</summary>
    /// <returns>false, wenn das Spiel kein Fenster hat.</returns>
    private bool BackToGame()
    {
        var pids = Model.Session.Pids;
        if (Model.Demo) return Model.System.ShowsWindow(pids) == true;
        if (!WindowsTools.FocusGame(pids)) return false;
        DispatcherTimer.RunOnce(() =>
        {
            if (Model.Session.Phase != SessionPhase.Running || Waiting || !IsWindowActive || HasOtherOverlay) return;
            Minimize?.Invoke();
            WindowsTools.FocusGame(Model.Session.Pids);
        }, TimeSpan.FromSeconds(1));
        return true;
    }

    /// <summary>Etwas anderes als Startbühne oder Schnellmenü ist offen, der Spieler benutzt Gameview also gerade.</summary>
    private bool HasOtherOverlay => _overlays.Count > 0 && _overlays[^1] != _sessionOverlay || _overlays.Count == 0;

    private Overlay? _question;

    /// <summary>Wer ungeduldig auf die Taste drückt, soll den Start nicht aus Versehen abbrechen.</summary>
    private void AskCancel(Game g, Action cancel)
    {
        Ask(T($"Nicht mehr auf {g.Title} warten?"), T("Das Spiel startet trotzdem weiter. Gameview optimiert dann nur nicht und zählt keine Spielzeit."), (T("Weiter warten"), () => { }), (T("Nicht mehr warten"), cancel));
        _question = _overlays[^1];
    }

    private static string? LauncherOf(Game g) => g.Emulator is null && g.Store is not ("Eigene" or "Retro") ? g.Store : null;

    private void ShowLauncher(Game g)
    {
        StayInFront(false);
        if (_launchStatus is not null) _launchStatus.Text = T("Gameview wartet hier auf das Spiel.");
        if (Model.Demo || LauncherOf(g) is not { } launcher || !WindowsTools.FocusLauncher(launcher)) Minimize?.Invoke();
    }
}
