using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Gameview.Capture;
using Gameview.Core;
using Gameview.Core.Host;

namespace Gameview;

/// <summary>Messwerte für Schnellmenü und Anzeige im Spiel. Null heißt unbekannt.</summary>
public sealed record Vitals(double? Fps, double? GpuTemperature, double? Gpu, double? Cpu)
{
    public static string Show(double? value, string unit) => value is { } v ? $"{v:N0} {unit}" : "–";
}

// Schnellmenü im Spiel, Tonausgabe, Screenshots und Clips.
public sealed partial class MainView
{
    /// <summary>Bildschirmaufnahme, vom Fenster gesetzt.</summary>
    public Recorder? Recorder { get; set; }
    /// <summary>Zuletzt im Spiel gemessene Werte, vom Fenster gesetzt.</summary>
    public Func<Vitals>? Vitals { get; set; }
    /// <summary>Kurze Meldung, die auch über dem Spiel erscheint.</summary>
    public event Action<string>? Notice;
    private Action? _quickTick;

    private Overlay QuickMenu(Game g)
    {
        var session = Model.Session;
        string Status()
        {
            var minutes = (int)(DateTime.UtcNow - (session.RunningSince ?? DateTime.UtcNow)).TotalMinutes;
            return $"Läuft seit {(minutes < 60 ? $"{minutes} Min." : $"{minutes / 60} Std. {minutes % 60} Min.")}" + (Model.Optimizer.Active ? "\nOptimierung läuft" : "");
        }

        var info = Ui.Text(Status(), 21, Skin.Muted);
        info.TextWrapping = TextWrapping.Wrap;
        var stats = new WrapPanel { ItemSpacing = 10, LineSpacing = 10 };
        void Stats()
        {
            info.Text = Status();
            var v = Vitals?.Invoke() ?? (Model.Demo ? new Vitals(117, 64, 82, 31) : new Vitals(null, null, null, null));
            stats.Children.Clear();
            void Tile(string label, string value) => stats.Children.Add(new Border
            {
                Background = Ui.Brush(Skin.Muted, 0.14), CornerRadius = new CornerRadius(Math.Min(Skin.Radius, 14)), Padding = new Thickness(16, 9), MinWidth = 94,
                Child = Ui.Column(0, Ui.Text(label, 17, Skin.Muted), Ui.Text(value, 26, Skin.Text, FontWeight.SemiBold))
            });
            Tile("FPS", v.Fps is { } f ? f.ToString("N0") : "–");
            Tile("Grafik", v.GpuTemperature is { } t ? $"{t:N0} °C" : Gameview.Vitals.Show(v.Gpu, "%"));
            Tile("CPU", Gameview.Vitals.Show(v.Cpu, "%"));
            if (Battery?.Invoke() is { } percent) Tile("Controller", $"{percent} %");
        }
        Stats();

        // Zurück ins Spiel und kurz warten, sonst wäre dieses Menü auf dem Bild
        Action InGame(Action action) => () => { Minimize?.Invoke(); WindowsTools.FocusGame(session.Pids); DispatcherTimer.RunOnce(action, TimeSpan.FromSeconds(1.5)); };
        var recording = Recorder?.Recording is not null;
        var resume = Option("Zurück zum Spiel", "play", () => { Minimize?.Invoke(); WindowsTools.FocusGame(session.Pids); });
        var shot = Option("Screenshot", "camera", InGame(TakeShot));
        var clip = Option(recording ? "Clip beenden" : "Clip aufnehmen", recording ? "stop" : "record", recording ? ToggleClip : InGame(ToggleClip));
        var output = Option(OutputName(), "headphones", ChooseOutput, "output");
        var hud = Option("Anzeige im Spiel: " + SettingsPage.HudText(Model.Config.Hud), "gauge", () => { Model.Store.Update(c => c.Hud = (HudMode)(((int)c.Hud + 1) % 3)); Requick("hud"); }, "hud");
        var friends = Option("Freunde", "friends", ShowFriends);
        var stay = Option("Gameview benutzen", "home", CloseSession);
        var quit = Option("Spiel beenden", "power", () => Ask($"{g.Title} beenden?", "Speichere vorher deinen Spielstand.",
            ("Beenden", () => session.CloseGame(false)), ("Sofort beenden, falls es hängt", () => session.CloseGame(true)), ("Abbrechen", () => { })));
        NavItem Sound(string label, string icon, WindowsTools.Volume key) => Option(label, icon, () => { if (!Model.Demo) WindowsTools.PressVolume(key); });
        NavItem[] volume = [Sound("Leiser", "quieter", WindowsTools.Volume.Down), Sound("Lauter", "volume", WindowsTools.Volume.Up), Sound("Ton aus", "mute", WindowsTools.Volume.Mute)];

        // Aufnahme, Tonausgabe und Anzeige im Spiel gibt es nur unter Windows
        var full = Model.Unix is null;
        NavItem[] capture = full ? [shot, clip] : [];
        NavItem[] devices = full ? [output] : [];
        NavItem[] overlayInfo = full ? [hud] : [];

        var art = new GameArt(g, 120, 120, 300);
        var cover = new Border { Width = 120, Height = 120, CornerRadius = new CornerRadius(Math.Min(Skin.Radius, 20)), ClipToBounds = true, Child = art };
        var solid = Skin.Light ? Color.Parse("#F7F7F7") : Color.FromRgb(Skin.Panel.R, Skin.Panel.G, Skin.Panel.B);
        Border panel;
        if (Skin.QuickBottom)
        {
            var head = Ui.Column(4, Ui.Text(g.Title, 38, Skin.Text, Skin.TitleWeight, 800), info);
            head.VerticalAlignment = stats.VerticalAlignment = VerticalAlignment.Center;
            panel = new Border
            {
                VerticalAlignment = VerticalAlignment.Bottom, Padding = new Thickness(100, 40, 100, 50),
                Child = Ui.Column(14, new Panel { Margin = new Thickness(0, 0, 0, 14), Children = { Ui.Row(30, cover, head).At(HorizontalAlignment.Left, VerticalAlignment.Center), stats.At(HorizontalAlignment.Right, VerticalAlignment.Center) } },
                    Ui.Row(14, [resume, .. capture, .. devices, .. overlayInfo]), Ui.Row(14, [stay, friends, .. volume, quit]))
            };
        }
        else
        {
            var title = Ui.Text(g.Title, 32, Skin.Text, Skin.TitleWeight, 360);
            title.TextWrapping = TextWrapping.Wrap;
            title.MaxLines = 2;
            var head = Ui.Column(4, title, info);
            head.VerticalAlignment = VerticalAlignment.Center;
            static Grid Line(params NavItem[] items)
            {
                var grid = new Grid { ColumnDefinitions = new ColumnDefinitions(string.Join(",", items.Select(_ => "*"))), ColumnSpacing = 10 };
                foreach (var (i, item) in items.Index()) { Grid.SetColumn(item, i); item.Padding = new Thickness(14, 13); grid.Children.Add(item); }
                return grid;
            }
            stats.Margin = new Thickness(0, 6, 0, 10);
            panel = new Border
            {
                HorizontalAlignment = HorizontalAlignment.Left, Width = 640, Padding = new Thickness(46, 56, 46, 40),
                Child = Ui.Column(12, [Ui.Row(24, cover, head), stats, resume, .. capture.Length > 0 ? new Control[] { Line(capture) } : [], .. devices, Line(volume), .. overlayInfo, friends, stay, quit])
            };
        }
        panel.Background = Ui.Brush(solid);
        panel.BoxShadow = BoxShadows.Parse("0 0 80 0 #A0000000");
        var overlay = Push(panel, CloseSession, dim: 0.55);
        _quickTick = () => { if (_sessionOverlay == overlay) Stats(); else _quickTick = null; };
        art.Show(true);
        return overlay;
    }

    /// <summary>Schnellmenü mit neuem Stand zeigen.</summary>
    private void Requick(string key)
    {
        if (_sessionOverlay is not { } old || Model.Session is not { Phase: SessionPhase.Running, Game: { } g }) return;
        _sessionOverlay = null;
        Remove(old);
        _sessionOverlay = QuickMenu(g);
        Nav.FocusKey(key);
    }

    // ---------- Tonausgabe ----------

    private static readonly AudioOutput[] DemoOutputs = [new("a", "Fernseher (HDMI)", true), new("b", "Kopfhörer (DualSense)", false)];
    private IReadOnlyList<AudioOutput> Outputs() => Model.Demo ? DemoOutputs : AudioOutputs.List();

    private string OutputName() => Outputs().FirstOrDefault(o => o.Active) is { } o ? "Ton: " + (o.Name.Length > 28 ? o.Name[..27] + "…" : o.Name) : "Kein Tonausgang";

    private void ChooseOutput()
    {
        var outputs = Outputs();
        Menu("Ton ausgeben über", outputs.Count == 0 ? "Windows meldet keinen Lautsprecher oder Kopfhörer." : "", outputs.Take(9).Select(o => (o.Name, (string?)(o.Active ? "check" : "headphones"), (Action)(() =>
        {
            Toast(Model.Demo || AudioOutputs.Use(o.Id) ? $"Ton kommt jetzt aus: {o.Name}" : "Windows hat den Wechsel nicht zugelassen");
            Requick("output");
        }))).Append(("Abbrechen", null, () => { })), 760);
    }

    // ---------- Screenshots und Clips ----------

    /// <summary>Meldung in Gameview oder über dem Spiel, je nachdem was vorne ist.</summary>
    private void Say(string text) { if (IsWindowActive || Notice is null) Toast(text); else Notice(text); }

    private string CaptureTitle => Model.Session.Game?.Title ?? "Gameview";

    public async void TakeShot()
    {
        if (Recorder is not { } recorder) { Toast(Model.Demo ? "In der Demo gibt es keine Aufnahmen" : "Aufnahmen gehen nur unter Windows"); return; }
        var file = Captures.NewFile(CaptureTitle, false, DateTime.Now);
        using var image = await recorder.Shot();
        if (image is null) { Say("Der Bildschirm ließ sich nicht aufnehmen"); return; }
        try { await Task.Run(() => Captures.Save(image, file)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Say("Speichern ging nicht: " + e.Message); return; }
        Vibrate(0.5, 90);
        Say("Screenshot gespeichert");
    }

    public void ToggleClip()
    {
        if (Recorder is not { } recorder) { Toast(Model.Demo ? "In der Demo gibt es keine Aufnahmen" : "Aufnahmen gehen nur unter Windows"); return; }
        if (recorder.Recording is not null) { recorder.Stop(); return; }
        recorder.Start(Captures.NewFile(CaptureTitle, true, DateTime.Now), Model.Config.ClipSound);
        Vibrate(0.6, 160);
        Say("Aufnahme läuft");
    }

    /// <summary>Vom Aufnahme-Thread.</summary>
    public void OnClipDone(string file, string? error) => Dispatcher.UIThread.Post(() =>
    {
        Vibrate(0.4, 90);
        var kept = File.Exists(file) && new FileInfo(file).Length > 10_000;
        if (!kept && File.Exists(file)) try { File.Delete(file); } catch (IOException) { } // leere Hülle einer missglückten Aufnahme
        Say(error is null ? "Clip gespeichert" : kept ? error + ". Der Anfang ist gespeichert." : error);
    });
}
