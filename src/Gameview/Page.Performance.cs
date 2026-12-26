using Avalonia;
using Avalonia.Animation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Gameview.Core;
using Gameview.Core.Host;

namespace Gameview;

public sealed class PerformancePage(MainView view) : Page(view)
{
    private TextBlock _cpu = new(), _ram = new();
    private Gauge _cpuGauge = new(Skin.All[0]), _ramGauge = new(Skin.All[0]);
    private readonly List<double> _cpuPast = [], _ramPast = [];
    private TempInfo? _temp;
    private bool _busy;
    internal static string TempKey => T("Alte temporäre Dateien löschen");

    public override Control Build()
    {
        var optimizer = Model.Optimizer;
        var status = Ui.Text(optimizer.Active ? T("Optimierung läuft") : Model.Config.BoostMode == BoostMode.Off ? T("Optimierung ist aus") : T("Bereit für dein nächstes Spiel"), 34, Skin.Text, Skin.TitleWeight);
        var detail = Ui.Text(optimizer.Active
                ? optimizer.Actions.Count > 0 ? string.Join("\n", optimizer.Actions) : T("Dein PC ist schon passend eingestellt.")
                : T("Sobald ein Spiel startet, bekommt es Vorrang. Danach stellt Gameview alles wieder zurück."), 22, Skin.Muted);
        detail.TextWrapping = status.TextWrapping = TextWrapping.Wrap;
        (_cpu, _ram) = (Ui.Text("–", 26, Skin.Text, FontWeight.SemiBold), Ui.Text("–", 26, Skin.Text, FontWeight.SemiBold));
        (_cpuGauge, _ramGauge) = (new Gauge(Skin, _cpuPast), new Gauge(Skin, _ramPast));
        var clean = Ui.Setting(Skin, TempKey, TempText(), () => "", CleanTemp);

        Action Toggle(Action<Config> change) => () =>
        {
            Model.Store.Update(change);
            _ = Task.Run(() => Model.Optimizer.Refresh(Model.Session.Phase != SessionPhase.Idle));
        };
        List<Control> rows =
        [
            Ui.Setting(Skin, T("Wann optimieren"), "", () => Model.Config.BoostMode switch { BoostMode.Off => T("Nie"), BoostMode.Always => T("Immer, solange Gameview läuft"), _ => T("Beim Spielen") },
                Toggle(c => c.BoostMode = (BoostMode)(((int)c.BoostMode + 1) % 3))),
            Ui.Setting(Skin, T("Energieplan Höchstleistung"), T("Mehr Takt, höherer Stromverbrauch. Fehlt der Plan (viele Notebooks), nimmt Gameview den Energiemodus „Beste Leistung“."), () => Model.Config.BoostPowerPlan, Toggle(c => c.BoostPowerPlan ^= true)),
            Ui.Setting(Skin, T("Hintergrundprogramme drosseln"), T("Browser, Cloud-Speicher, Messenger und andere Launcher geben dem Spiel den Vortritt."), () => Model.Config.BoostBackground, Toggle(c => c.BoostBackground ^= true)),
            Ui.Setting(Skin, T("Stark drosseln"), T("Schickt sie auf sparsame Prozessorkerne und lagert ihren Speicher zuerst aus. Ausschalten, wenn nebenbei ein Video laufen soll."), () => Model.Config.BoostStrong, Toggle(c => c.BoostStrong ^= true)),
            Ui.Setting(Skin, T("Spielprozess bevorzugen"), T("Erhöht die Priorität des Spiels. Ausschalten, falls ein Anti-Cheat meckert."), () => Model.Config.BoostGameFirst, Toggle(c => c.BoostGameFirst ^= true)),
            Ui.Setting(Skin, T("Alle Spiele erkennen"), T("Hilft auch bei Spielen, die du direkt in Steam oder vom Desktop startest, solange Gameview läuft."), () => Model.Config.DetectGames, () => Model.Store.Update(c => c.DetectGames ^= true))
        ];
        var running = Model.System.Processes().Select(p => p.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var apps = Optimizer.ClosableApps.Where(a => running.Contains(a.Key) || Model.Config.CloseApps.Contains(a.Key)).OrderBy(a => T(a.Value))
            .Select(a => (Control)Ui.Setting(Skin, T(a.Value), "", () => Model.Config.CloseApps.Contains(a.Key), () => Model.Store.Update(c => { if (!c.CloseApps.Remove(a.Key)) c.CloseApps.Add(a.Key); }))).ToList();
        if (apps.Count == 0) apps.Add(Ui.Text(T("Gerade läuft kein Programm, das sich zu schließen lohnt."), 21, Skin.Muted));
        if (_temp is null) Measure();
        Tick();
        return Skin.Id switch
        {
            "xbox" => Tiles(status, detail, clean, rows, apps),
            "ps4" => Waves(status, detail, clean, rows, apps),
            _ => Columns(status, detail, clean, rows, apps)
        };
    }

    private static string Close => T("Beim Spielstart schließen");

    private Control Heading(string text)
    {
        if (Skin.Id == "gameview") return Ui.Text(text, 24, Blick.Ash).With(x => x.Margin = new Thickness(22, 26, 0, 10));
        var t = Ui.Text(text, Skin.Id == "ps4" ? 28 : 25, Skin.Text, Skin.Id == "ps4" ? FontWeight.Light : FontWeight.SemiBold);
        t.Margin = new Thickness(4, 18, 0, 8);
        return t;
    }

    /// <summary>Xbox: alles sind Kacheln.</summary>
    private Control Tiles(TextBlock status, TextBlock detail, NavItem clean, List<Control> rows, List<Control> apps)
    {
        const double w = 566, gap = 14;
        Border Tile(Control child, IBrush? back = null) => new() { Width = w, Height = 216, CornerRadius = new CornerRadius(7), ClipToBounds = true, Background = back ?? Ui.Brush(Color.Parse("#232A25"), 0.94), Child = child };
        Control Meter(string label, TextBlock value, Gauge gauge)
        {
            value.FontSize = 44;
            var words = Ui.Column(0, Ui.Text(label, 21, Skin.Muted), value);
            foreach (var line in words.Children) line.HorizontalAlignment = HorizontalAlignment.Left;
            return Tile(new Panel { Children = { gauge.At(HorizontalAlignment.Stretch, VerticalAlignment.Stretch, new Thickness(0, 96, 0, 0)), words.At(HorizontalAlignment.Left, VerticalAlignment.Top, new Thickness(24, 18, 0, 0)) } });
        }
        var words = Ui.Column(8, status, detail).At(HorizontalAlignment.Left, VerticalAlignment.Bottom, new Thickness(24, 0, 24, 20));
        status.FontSize = 30;
        detail.FontSize = 20;
        detail.Foreground = Ui.Brush(Skin.Text);
        var hello = Tile(new Panel { Children = { Ui.Icon("bolt", 190, Colors.White).With(c => c.Opacity = 0.14).At(HorizontalAlignment.Right, VerticalAlignment.Center, new Thickness(0, 0, -20, 0)), Ui.Icon("bolt", 44, Colors.White).At(HorizontalAlignment.Left, VerticalAlignment.Top, new Thickness(22, 20, 0, 0)), words } }, Decor.Fade(Color.Parse("#138A13"), Color.Parse("#0A4F0A"), 0.8));
        WrapPanel Grid(IEnumerable<Control> items)
        {
            var grid = new WrapPanel { ItemSpacing = gap, LineSpacing = gap };
            foreach (var i in items) { if (i is NavItem) { i.Width = w; i.Height = i.Tag is null ? 168 : 100; } grid.Children.Add(i); }
            return grid;
        }
        foreach (var app in apps.OfType<NavItem>()) app.Tag = "flach";
        var column = Ui.Column(4, Ui.Row(gap, hello, Meter(T("Prozessor"), _cpu, _cpuGauge), Meter(T("Arbeitsspeicher"), _ram, _ramGauge)), Heading(T("Optimierung")), Grid([.. rows, clean]), Heading(Close), Grid(apps));
        column.Margin = new Thickness(97, 14, 60, 70);
        return new Panel { ClipToBounds = true, Children = { Scroll(column) } };
    }

    /// <summary>PS4: oben zwei Wellen über die ganze Breite, darunter die Liste.</summary>
    private Control Waves(TextBlock status, TextBlock detail, NavItem clean, List<Control> rows, List<Control> apps)
    {
        Control Meter(string label, TextBlock value, Gauge gauge)
        {
            (value.FontSize, value.FontWeight) = (30, FontWeight.Light);
            return new Panel { Height = 150, Children = { gauge.At(HorizontalAlignment.Stretch, VerticalAlignment.Stretch, new Thickness(0, 46, 0, 0)), Ui.Text(label, 22, Skin.Muted).At(HorizontalAlignment.Left, VerticalAlignment.Top), value.At(HorizontalAlignment.Right, VerticalAlignment.Top) } };
        }
        (status.FontSize, detail.FontSize) = (42, 21);
        var (cpu, ram) = (Meter(T("Prozessor"), _cpu, _cpuGauge), Meter(T("Arbeitsspeicher"), _ram, _ramGauge));
        Grid.SetColumn(ram, 1);
        var top = new Border
        {
            Background = Ui.Brush(Color.Parse("#0A2F6B"), 0.5), BorderBrush = Ui.Brush(Colors.White, 0.35), BorderThickness = new Thickness(0, 1.5), Padding = new Thickness(100, 18, 100, 0),
            Child = Ui.Column(16, Ui.Column(4, status, detail), new Grid { ColumnDefinitions = new ColumnDefinitions("*,*"), ColumnSpacing = 60, Children = { cpu, ram } })
        };
        var list = Ui.Column(4);
        list.Children.AddRange([.. rows, clean, Heading(Close), .. apps]);
        list.Margin = new Thickness(100, 16, 100, 60);
        var scroll = Scroll(list);
        Grid.SetRow(scroll, 1);
        return new Grid { RowDefinitions = new RowDefinitions("Auto,*"), ClipToBounds = true, Children = { top, scroll } };
    }

    /// <summary>PS5, Switch und Gameview: links die Anzeigen, rechts die Liste.</summary>
    private Control Columns(TextBlock status, TextBlock detail, NavItem clean, List<Control> rows, List<Control> apps)
    {
        Control meters, card;
        Border Card(IBrush back, double radius, Control child) => new() { Background = back, CornerRadius = new CornerRadius(radius), Padding = new Thickness(34, 30), Child = child };
        switch (Skin.Id)
        {
            case "ps5":
                Panel Ring(Gauge g, string label, TextBlock value) => new() { Width = 252, Height = 252, Children = { g, Ui.Column(0, value.With(v => (v.FontSize, v.TextAlignment, v.TextWrapping, v.MaxWidth) = (24, TextAlignment.Center, TextWrapping.Wrap, 185)).At(HorizontalAlignment.Center, VerticalAlignment.Center), Ui.Text(label, 18, Skin.Muted).At(HorizontalAlignment.Center, VerticalAlignment.Center)).At(HorizontalAlignment.Center, VerticalAlignment.Center) } };
                meters = Ui.Row(36, Ring(_cpuGauge, T("Prozessor"), _cpu), Ring(_ramGauge, T("Speicher"), _ram)).At(HorizontalAlignment.Center, VerticalAlignment.Center);
                var glass = Card(Decor.Fade(Color.Parse("#38FFFFFF"), Color.Parse("#0FFFFFFF"), 0.6), 30, Ui.Column(30, Ui.Column(8, status, detail), meters));
                (glass.BorderBrush, glass.BorderThickness) = (Ui.Brush(Colors.White, 0.15), new Thickness(1.5));
                card = glass;
                break;
            case "switch":
                Control Blocks(string label, TextBlock value, Gauge g) { g.Height = 40; return Ui.Column(12, new Panel { Children = { Ui.Text(label, 23, Skin.Text, FontWeight.Medium).At(HorizontalAlignment.Left, VerticalAlignment.Center), value.At(HorizontalAlignment.Right, VerticalAlignment.Center) } }, g); }
                card = Card(Brushes.White, 14, Ui.Column(30, Ui.Row(20, new Border { Width = 76, Height = 76, CornerRadius = new CornerRadius(38), Background = Ui.Brush(Color.Parse("#3E9B4F")), Child = Ui.Icon("gauge", 42, Colors.White) }, status.With(x => (x.FontSize, x.MaxWidth) = (29, 460))), detail, Blocks(T("Prozessor"), _cpu, _cpuGauge), Blocks(T("Arbeitsspeicher"), _ram, _ramGauge)));
                ((Border)card).BoxShadow = BoxShadows.Parse("0 10 34 0 #22000000");
                break;
            default:
                Control Meter(string label, TextBlock value, Gauge g)
                {
                    (g.Height, value.FontSize, value.FontFamily, value.FontWeight) = (54, 62, Blick.Width(7), FontWeight.Normal);
                    return Ui.Column(12, new Panel { Children = { value.At(HorizontalAlignment.Left, VerticalAlignment.Bottom, new Thickness(-3, 0, 0, 0)), Ui.Text(label, 24, Skin.Muted).At(HorizontalAlignment.Right, VerticalAlignment.Bottom, new Thickness(0, 0, 0, 12)) } }, g);
                }
                (status.FontSize, status.FontFamily, status.FontWeight, detail.FontSize) = (56, Blick.Width(5), FontWeight.Normal, 24);
                card = Ui.Column(44, Ui.Column(14, status, detail), Meter(T("Prozessor"), _cpu, _cpuGauge), Meter(T("Arbeitsspeicher"), _ram, _ramGauge));
                clean.Margin = new Thickness(-22, 20, 0, 0);
                break;
        }
        var left = Ui.Column(20, card, clean);
        var list = Ui.Column(Skin.Flat ? 4 : 10);
        list.Children.AddRange([Heading(T("Optimierung")), .. rows, Heading(Close), .. apps]);
        // Die rechte Spalte scrollt, deshalb liegt die Karte links nicht immer auf gleicher Höhe
        foreach (var item in list.Children.OfType<NavItem>()) item.LeftKey = TempKey;
        list.Margin = Skin.Id == "ps5" ? new Thickness(26, 10, 26, 40) : new Thickness(4, Skin.Id == "gameview" ? -22 : 0, 4, 60);
        Control right = Scroll(list);
        if (Skin.Id == "ps5") right = new Border { CornerRadius = new CornerRadius(30), ClipToBounds = true, Background = Ui.Brush(Color.Parse("#1C2130"), 0.72), BorderBrush = Ui.Brush(Colors.White, 0.12), BorderThickness = new Thickness(1.5), Child = right, Margin = new Thickness(0, 0, 0, 14) };
        Grid.SetColumn(right, 1);
        left.Margin = new Thickness(0, Skin.Id == "ps5" ? 0 : 20, 0, 0);
        return new Grid { ColumnDefinitions = new ColumnDefinitions("2*,3*"), ColumnSpacing = 50, Margin = new Thickness(100, 14, 100, 0), ClipToBounds = true, Children = { left, right } };
    }

    public override void Tick()
    {
        if (WindowsTools.CpuUsage() is { } cpu) { _cpu.Text = Percent(cpu, "N0"); _cpuGauge.Push(Math.Clamp(cpu / 100, 0, 1)); }
        if (WindowsTools.Memory() is { } m) { _ram.Text = T($"{m.UsedGb:N1} von {m.TotalGb:N0} GB"); _ramGauge.Push(Math.Clamp(m.UsedGb / m.TotalGb, 0, 1)); }
    }

    private string TempText() => _temp switch
    {
        null => T("Wird gemessen …"),
        { Files: 0 } => T("Nichts zu löschen. Es gibt keine Dateien, die älter als 7 Tage sind."),
        { } t => T($"{Ui.Size(t.Bytes)} in {t.Files:N0} Dateien, älter als 7 Tage")
    };

    private async void Measure()
    {
        _temp = Model.Demo ? new TempInfo(1840, 2_600_000_000) : await Task.Run(() => new TempCleaner(TempCleaner.DefaultRoot).Measure());
        // Build() läuft gerade noch, deshalb erst danach neu zeichnen
        Dispatcher.UIThread.Post(() => View.RebuildIf(this));
    }

    private void CleanTemp()
    {
        if (_busy || _temp is not { Files: > 0 } t) return;
        View.Ask(T("Temporäre Dateien löschen?"), T($"{Ui.Size(t.Bytes)} werden endgültig gelöscht. Dateien, die gerade benutzt werden, bleiben erhalten."),
            (T("Löschen"), async () =>
            {
                _busy = true;
                var done = Model.Demo ? t : await Task.Run(() => new TempCleaner(TempCleaner.DefaultRoot).Clean());
                _busy = false;
                View.Toast(T($"{Ui.Size(done.Bytes)} freigegeben"));
                _temp = Model.Demo ? new TempInfo(0, 0) : await Task.Run(() => new TempCleaner(TempCleaner.DefaultRoot).Measure());
                View.RebuildIf(this);
            }), (T("Abbrechen"), () => { }));
    }

    public override string FirstKey => T("Wann optimieren");
    public override IEnumerable<(PadAction, string)> Hints() => [(PadAction.Confirm, T("Ändern")), (PadAction.Back, T("Zurück"))];
}
