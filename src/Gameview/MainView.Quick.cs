using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Transformation;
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

        // Zurück ins Spiel und kurz warten, sonst wäre dieses Menü auf dem Bild
        void Resume() { if (!BackToGame()) { Minimize?.Invoke(); WindowsTools.FocusGame(session.Pids); } }
        Action InGame(Action action) => () => { Resume(); DispatcherTimer.RunOnce(action, TimeSpan.FromSeconds(1.5)); };
        var recording = Recorder?.Recording is not null;
        Deed Sound(string label, string icon, WindowsTools.Volume key) => new(label, label, icon, () => { if (!Model.Demo) WindowsTools.PressVolume(key); });
        var resume = new Deed("Zurück zum Spiel", "Zurück zum Spiel", "play", Resume);
        List<Deed> deeds =
        [
            Sound("Leiser", "quieter", WindowsTools.Volume.Down), Sound("Lauter", "volume", WindowsTools.Volume.Up), Sound("Ton aus", "mute", WindowsTools.Volume.Mute),
            new("Freunde", "Freunde", "friends", ShowFriends), new("Gameview benutzen", "Gameview benutzen", "home", CloseSession),
            new("Spiel beenden", "Spiel beenden", "power", () => Ask($"{g.Title} beenden?", "Speichere vorher deinen Spielstand.",
                ("Beenden", () => session.CloseGame(false)), ("Sofort beenden, falls es hängt", () => session.CloseGame(true)), ("Abbrechen", () => { })))
        ];
        // Aufnahme, Tonausgabe und Anzeige im Spiel gibt es nur unter Windows
        if (Model.Unix is null)
        {
            deeds.InsertRange(0, [
                new("Screenshot", "Screenshot", "camera", InGame(TakeShot)),
                new(recording ? "Clip beenden" : "Clip aufnehmen", recording ? "Clip beenden" : "Clip aufnehmen", recording ? "stop" : "record", recording ? ToggleClip : InGame(ToggleClip)),
                new("output", "Tonausgabe", "headphones", ChooseOutput, OutputName())
            ]);
            deeds.Insert(6, new("hud", "Anzeige im Spiel", "gauge", () => { Model.Store.Update(c => c.Hud = (HudMode)(((int)c.Hud + 1) % 3)); Requick("hud"); }, SettingsPage.HudText(Model.Config.Hud)));
            deeds.Insert(7, new("mouse", "Controller als Maus", "pointer", () => { Resume(); TakeMouse?.Invoke(); }));
        }

        var board = new Board(g, resume, deeds, Ui.Text(Status(), 21, Skin.Muted), [new("FPS", 144), new("Grafik", 100), new("CPU", 100)]);
        board.Info.TextWrapping = TextWrapping.Wrap;
        void Stats()
        {
            board.Info.Text = Status();
            var v = Vitals?.Invoke() ?? (Model.Demo ? new Vitals(117, 64, 82, 31) : new Vitals(null, null, null, null));
            board.Dials[0].Set(v.Fps, v.Fps is { } f ? f.ToString("N0") : "–");
            board.Dials[1].Set(v.GpuTemperature ?? v.Gpu, v.GpuTemperature is { } t ? $"{t:N0} °C" : Gameview.Vitals.Show(v.Gpu, "%"));
            board.Dials[2].Set(v.Cpu, Gameview.Vitals.Show(v.Cpu, "%"));
            board.Battery.Text = Battery?.Invoke() is { } percent ? $"Controller {percent} %" : "";
        }
        Stats();
        board.Art.Show(true);
        var overlay = Push(Skin.Id switch
        {
            "xbox" => QuickGuide(board),
            "ps5" => QuickCenter(board),
            "ps4" => QuickList(board),
            "switch" => QuickCircles(board),
            _ => QuickDesk(board)
        }, CloseSession, dim: 0.55);
        _quickTick = () => { if (_sessionOverlay == overlay) Stats(); else _quickTick = null; };
        return overlay;
    }

    /// <summary>Ein Messwert im Schnellmenü.</summary>
    private sealed class Dial(string label, double most)
    {
        public string Label => label;
        public TextBlock Value { get; } = Ui.Text("–", 26, Colors.White, FontWeight.SemiBold);
        public Gauge? Gauge { get; set; }
        private double _share;
        public Gauge Watch(Gauge gauge) { Gauge = gauge; gauge.Value = _share; return gauge; }
        public void Set(double? value, string text) { Value.Text = text; _share = Math.Clamp((value ?? 0) / most, 0, 1); Gauge?.Push(_share); }
    }

    private sealed record Board(Game Game, Deed Resume, List<Deed> Deeds, TextBlock Info, Dial[] Dials)
    {
        public GameArt Art { get; } = new(Game, 300, 300, 420);
        public TextBlock Battery { get; } = Ui.Text("", 20, Colors.White);
    }

    private TextBlock Value(Dial d, double size, Color? color = null) { (d.Value.FontSize, d.Value.Foreground) = (size, Ui.Brush(color ?? Skin.Text)); return d.Value; }

    // ---------- Bausteine, auch für das Ein/Aus-Menü ----------

    private static readonly string[] Tones = ["#D32F28", "#0E8FAA", "#8A4FC4", "#B86E00", "#33833F", "#2C53E8", "#C2438A", "#2C78C8", "#5A6470", "#D32F28"];

    /// <summary>Xbox: Kachel mit Zeichen oben und Namen unten.</summary>
    private NavItem GuideTile(Deed d, double w, double h, bool primary = false)
    {
        var item = Thing(d, w, h, 7, 3);
        item.Look = on =>
        {
            item.Background = on || primary ? Ui.Brush(Skin.Accent) : Ui.Brush(Color.Parse("#2B332D"));
            item.BorderBrush = on ? Ui.Brush(Skin.Ring) : Brushes.Transparent;
            if (primary) { item.Child = Ui.Row(18, Ui.Icon(d.Icon, 32, Colors.White, true), Ui.Text(d.Label, 28, Colors.White, FontWeight.SemiBold)).At(HorizontalAlignment.Left, VerticalAlignment.Center, new Thickness(24, 0, 0, 0)); return; }
            var words = Ui.Column(0, Wrapped(d.Label, 19, Skin.Text, 2, w - 34, FontWeight.SemiBold));
            if (d.Value.Length > 0) words.Children.Add(Ui.Text(d.Value.Replace("Ton: ", ""), 16, on ? Skin.Text : Skin.Muted, maxWidth: w - 34));
            foreach (var line in words.Children) line.HorizontalAlignment = HorizontalAlignment.Left;
            item.Child = new Panel { Margin = new Thickness(14, 12), Children = { Ui.Icon(d.Icon, 32, Skin.Text).At(HorizontalAlignment.Left, VerticalAlignment.Top), words.At(HorizontalAlignment.Left, VerticalAlignment.Bottom) } };
        };
        item.Look(false);
        return item;
    }

    /// <summary>PS5: runder Knopf, der Name steht in <paramref name="label"/>.</summary>
    private NavItem RoundKey(Deed d, TextBlock label)
    {
        var item = Thing(d, 88, 88, 44, 3);
        var text = d.Value.Length > 0 ? $"{d.Label}: {d.Value.Replace("Ton: ", "")}" : d.Label;
        item.Look = on =>
        {
            item.Background = Ui.Brush(Colors.White, on ? 1 : 0.13);
            item.Child = Ui.Icon(d.Icon, 36, on ? Skin.OnAccent : Skin.Text, d.Icon == "play").At(HorizontalAlignment.Center, VerticalAlignment.Center);
            if (on) label.Text = text;
        };
        item.Look(false);
        return item;
    }

    /// <summary>PS4: Zeile über die ganze Breite.</summary>
    private NavItem SideLine(Deed d, double width)
    {
        var item = Thing(d, width, 66, 0, 0);
        item.BorderThickness = new Thickness(0, 0, 0, 1.5);
        item.Padding = new Thickness(46, 0, 30, 0);
        item.Look = on =>
        {
            item.Background = on ? Decor.Fade(Color.Parse("#D01E88E5"), Color.Parse("#401E88E5"), 1, 0) : Brushes.Transparent;
            item.BorderBrush = Ui.Brush(Colors.White, on ? 0.9 : 0.16);
            item.Child = new Panel
            {
                Children =
                {
                    Ui.Row(22, Ui.Icon(d.Icon, 30, Skin.Text), Ui.Text(d.Label, 25, Skin.Text, on ? FontWeight.Medium : FontWeight.Light)).At(HorizontalAlignment.Left, VerticalAlignment.Center),
                    Ui.Text(d.Value.Replace("Ton: ", ""), 20, Skin.Muted, maxWidth: 230).At(HorizontalAlignment.Right, VerticalAlignment.Center)
                }
            };
        };
        item.Look(false);
        return item;
    }

    /// <summary>Switch: runder Knopf, der beim Anwählen Farbe bekommt.</summary>
    private NavItem CircleKey(Deed d, Color color)
    {
        var circle = new Border { Width = 104, Height = 104, CornerRadius = new CornerRadius(52), HorizontalAlignment = HorizontalAlignment.Center, RenderTransform = Ui.Scale(1), Transitions = [Ui.Move(200)] };
        var words = Ui.Column(0, Ui.Text(d.Label, d.Label.Length > 15 ? 17.5 : 19, Skin.Text, FontWeight.Medium, 174));
        words.Children.Add(Ui.Text(d.Value.Length > 0 ? d.Value.Replace("Ton: ", "") : " ", 16, Skin.Muted, maxWidth: 160));
        foreach (var line in words.Children) line.HorizontalAlignment = HorizontalAlignment.Center;
        var item = Thing(d, 176, 186, 14, 0);
        item.Child = Ui.Column(10, circle, words).At(HorizontalAlignment.Center, VerticalAlignment.Center);
        item.Look = on =>
        {
            circle.Background = Ui.Brush(on ? color : Color.Parse("#EEF0F1"));
            circle.Child = Ui.Icon(d.Icon, 44, on ? Colors.White : color).At(HorizontalAlignment.Center, VerticalAlignment.Center);
            circle.RenderTransform = Ui.Scale(on ? 1.06 : 1);
        };
        item.Look(false);
        return item;
    }

    /// <summary>Gameview: eine dicke Taste, die sich eindrücken lässt.</summary>
    private NavItem DeskKey(Deed d, double w, bool primary = false)
    {
        var item = Thing(d, w, 100, 16, 0);
        item.Look = on =>
        {
            var lit = on || primary;
            var fg = lit ? Skin.OnAccent : Skin.Text;
            item.Background = lit ? Decor.Fade(Color.Parse("#FFD08A"), Color.Parse("#F0982C")) : Decor.Fade(Color.Parse("#35584E"), Color.Parse("#1D3A32"));
            item.BoxShadow = BoxShadows.Parse(on ? "0 4 0 0 #7A4A10, 0 0 34 4 #80FFB454" : primary ? "0 9 0 0 #7A4A10" : "0 9 0 0 #0C1C18");
            item.RenderTransform = TransformOperations.Parse(on ? "translate(0px,5px)" : "translate(0px,0px)");
            var text = Ui.Column(0, Ui.Text(d.Label, d.Label.Length > 16 ? 19 : 21, fg, FontWeight.SemiBold, w - 58));
            if (d.Value.Length > 0) text.Children.Add(Ui.Text(d.Value.Replace("Ton: ", ""), 16, on ? fg : Skin.Muted, maxWidth: w - 90));
            foreach (var line in text.Children) line.HorizontalAlignment = HorizontalAlignment.Left;
            text.VerticalAlignment = VerticalAlignment.Center;
            item.Child = Ui.Row(16, Ui.Icon(d.Icon, 32, fg, d.Icon == "play"), text).At(HorizontalAlignment.Center, VerticalAlignment.Center);
        };
        item.Look(false);
        return item;
    }

    /// <summary>Xbox: Leiste links mit Kacheln.</summary>
    private Control QuickGuide(Board b)
    {
        const double width = 660, tile = 186;
        var stats = Ui.Row(12);
        foreach (var d in b.Dials)
            stats.Children.Add(new Border { Width = tile, Height = 96, CornerRadius = new CornerRadius(6), Background = Ui.Brush(Colors.Black, 0.35), ClipToBounds = true, Child = new Panel { Children = { d.Watch(new Gauge(Skin) { Opacity = 0.5 }), Ui.Column(0, Ui.Text(d.Label, 17, Skin.Muted), Value(d, 27)).At(HorizontalAlignment.Left, VerticalAlignment.Center, new Thickness(16, 0, 0, 0)) } } });
        var grid = new WrapPanel { ItemSpacing = 12, LineSpacing = 12, Width = 3 * tile + 24, HorizontalAlignment = HorizontalAlignment.Left };
        foreach (var d in b.Deeds) grid.Children.Add(GuideTile(d, tile, 134));
        Style.Cascade(Skin, grid.Children);
        var head = Ui.Column(4, Wrapped(b.Game.Title, 32, Skin.Text, 2, 400, Skin.TitleWeight), b.Info);
        foreach (var word in head.Children) word.HorizontalAlignment = HorizontalAlignment.Left;
        head.VerticalAlignment = VerticalAlignment.Center;
        return new Border
        {
            HorizontalAlignment = HorizontalAlignment.Left, Width = width, Background = Decor.Fade(Color.Parse("#FF1D231F"), Color.Parse("#FF121613")), BorderBrush = Ui.Brush(Skin.Accent), BorderThickness = new Thickness(0, 0, 5, 0),
            BoxShadow = BoxShadows.Parse("0 0 80 0 #A0000000"), Padding = new Thickness(38, 46, 0, 30),
            Child = Ui.Column(18, Ui.Row(24, new Border { Width = 128, Height = 128, CornerRadius = new CornerRadius(6), ClipToBounds = true, Child = b.Art }, head), stats, GuideTile(b.Resume, 3 * tile + 24, 88, true).With(i => i.HorizontalAlignment = HorizontalAlignment.Left), grid, b.Battery)
        };
    }

    /// <summary>PS5: Karten aus Glas, darunter eine Reihe runder Knöpfe.</summary>
    private Control QuickCenter(Board b)
    {
        Border Glass(double w, Control content, Thickness padding) => new()
        {
            Width = w, Height = 250, CornerRadius = new CornerRadius(28), ClipToBounds = true, Padding = padding, Background = Decor.Fade(Color.Parse("#E02E3548"), Color.Parse("#E01A1F2D"), 0.5), BorderBrush = Ui.Brush(Colors.White, 0.16), BorderThickness = new Thickness(1.5), Child = content
        };
        var words = Ui.Column(8, Wrapped(b.Game.Title, 34, Skin.Text, 2, 380, Skin.TitleWeight), b.Info, b.Battery);
        foreach (var line in words.Children) line.HorizontalAlignment = HorizontalAlignment.Left;
        words.VerticalAlignment = VerticalAlignment.Center;
        var cards = Ui.Row(20, Glass(690, Ui.Row(30, new Border { Width = 250, ClipToBounds = true, Child = b.Art }, words), default));
        foreach (var d in b.Dials)
        {
            var inside = Ui.Column(0, Value(d, 30).At(HorizontalAlignment.Center, VerticalAlignment.Center), Ui.Text(d.Label, 19, Skin.Muted).At(HorizontalAlignment.Center, VerticalAlignment.Center));
            cards.Children.Add(Glass(250, new Panel { Width = 176, Height = 176, Children = { d.Watch(new Gauge(Skin)), inside.At(HorizontalAlignment.Center, VerticalAlignment.Center) } }.At(HorizontalAlignment.Center, VerticalAlignment.Center), default));
        }
        cards.HorizontalAlignment = HorizontalAlignment.Center;
        Style.Cascade(Skin, cards.Children);
        var label = Ui.Text(" ", 26, Skin.Text, FontWeight.Medium);
        label.HorizontalAlignment = HorizontalAlignment.Center;
        var row = Ui.Row(20);
        row.HorizontalAlignment = HorizontalAlignment.Center;
        foreach (var d in b.Deeds.Prepend(b.Resume))
        {
            row.Children.Add(RoundKey(d, label));
        }
        return new Panel
        {
            VerticalAlignment = VerticalAlignment.Bottom, Height = 820, Background = Decor.Fade(Color.Parse("#0005060A"), Color.Parse("#FF05060A"), 0, 0.62),
            Children = { Ui.Column(30, cards, label, row).At(HorizontalAlignment.Center, VerticalAlignment.Bottom, new Thickness(0, 0, 0, 110)), OverlayHints((PadAction.Confirm, "Auswählen"), (PadAction.Back, "Schließen")) }
        };
    }

    /// <summary>PS4: schmale Liste am linken Rand.</summary>
    private Control QuickList(Board b)
    {
        const double width = 620;
        var list = Ui.Column(0);
        foreach (var d in b.Deeds.Prepend(b.Resume))
        {
            var line = SideLine(d, width);
            line.Height = Math.Min(line.Height, 720.0 / (b.Deeds.Count + 1)); // auch der letzte Eintrag muss noch auf den Schirm
            list.Children.Add(line);
        }
        Style.Cascade(Skin, list.Children);
        var head = Ui.Column(4, Wrapped(b.Game.Title, 32, Skin.Text, 2, 360, Skin.TitleWeight), b.Info);
        foreach (var word in head.Children) word.HorizontalAlignment = HorizontalAlignment.Left;
        head.VerticalAlignment = VerticalAlignment.Center;
        var stats = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*,*"), ColumnSpacing = 18, Margin = new Thickness(46, 0, 46, 0) };
        foreach (var (i, d) in b.Dials.Index())
        {
            var c = new Panel { Height = 88, ClipToBounds = true, Children = { d.Watch(new Gauge(Skin) { Margin = new Thickness(0, 32, 0, 0) }), Ui.Row(10, Ui.Text(d.Label, 18, Skin.Muted), Value(d, 22)).At(HorizontalAlignment.Left, VerticalAlignment.Top) } };
            Grid.SetColumn(c, i);
            stats.Children.Add(c);
        }
        b.Battery.Margin = new Thickness(46, 0, 0, 0);
        return new Border
        {
            HorizontalAlignment = HorizontalAlignment.Left, Width = width + 2, Background = Decor.Fade(Color.Parse("#FF0E4C9C"), Color.Parse("#FF05265A")), BorderBrush = Ui.Brush(Colors.White, 0.4), BorderThickness = new Thickness(0, 0, 1.5, 0), BoxShadow = BoxShadows.Parse("0 0 90 0 #A0000000"),
            Child = Ui.Column(26, new Border { Padding = new Thickness(46, 44, 0, 0), Child = Ui.Row(26, new Border { Width = 130, Height = 130, ClipToBounds = true, Child = b.Art }, head) }, stats, list, b.Battery)
        };
    }

    /// <summary>Switch: weißes Fenster mit bunten runden Knöpfen.</summary>
    private Control QuickCircles(Board b)
    {
        var grid = new WrapPanel { ItemSpacing = 6, LineSpacing = 12, Width = 5 * 176 + 24 };
        foreach (var (i, d) in b.Deeds.Index())
        {
            grid.Children.Add(CircleKey(d, Color.Parse(Tones[i % Tones.Length])));
        }
        Style.Cascade(Skin, grid.Children);
        var resume = Thing(b.Resume, 380, 92, 8, 5);
        resume.Look = _ => { resume.Background = Ui.Brush(Skin.Accent); resume.Child = Ui.Row(14, Ui.Icon("play", 28, Colors.White, true), Ui.Text(b.Resume.Label, 26, Colors.White, FontWeight.SemiBold)).At(HorizontalAlignment.Center, VerticalAlignment.Center); };
        resume.Look(false);
        var title = Wrapped(b.Game.Title, 32, Skin.Text, 2, 380, FontWeight.SemiBold);
        (title.TextAlignment, b.Info.TextAlignment) = (TextAlignment.Center, TextAlignment.Center);
        title.HorizontalAlignment = b.Info.HorizontalAlignment = HorizontalAlignment.Center;
        var stats = Ui.Column(12);
        foreach (var d in b.Dials)
            stats.Children.Add(new Grid { Width = 380, Height = 34, ColumnDefinitions = new ColumnDefinitions("90,*,80"), Children = { Ui.Text(d.Label, 20, Skin.Muted), Column(d.Watch(new Gauge(Skin) { Height = 18, VerticalAlignment = VerticalAlignment.Center }), 1), Column(Value(d, 20).At(HorizontalAlignment.Right, VerticalAlignment.Center), 2) } });
        b.Battery.Foreground = Ui.Brush(Skin.Muted);
        var left = Ui.Column(18, new Border { Width = 250, Height = 250, CornerRadius = new CornerRadius(6), ClipToBounds = true, Child = b.Art, HorizontalAlignment = HorizontalAlignment.Center }, title, b.Info, stats, b.Battery, resume);
        return new Border
        {
            Background = Brushes.White, CornerRadius = new CornerRadius(20), BoxShadow = BoxShadows.Parse("0 24 90 0 #70000000"), Padding = new Thickness(50, 46), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            Child = Ui.Row(46, left, new Border { Width = 2, Background = Ui.Brush(Colors.Black, 0.1) }, grid.At(HorizontalAlignment.Left, VerticalAlignment.Center))
        };
    }

    private static T Column<T>(T c, int column) where T : Control { Grid.SetColumn(c, column); return c; }

    /// <summary>Gameview: ein Pult mit Zeigerinstrumenten und richtigen Tasten.</summary>
    private Control QuickDesk(Board b)
    {
        var words = Ui.Column(4, Ui.Text(b.Game.Title, 44, Skin.Text, Skin.TitleWeight, 640), b.Info, b.Battery);
        foreach (var line in words.Children) line.HorizontalAlignment = HorizontalAlignment.Left;
        words.VerticalAlignment = VerticalAlignment.Center;
        var dials = Ui.Row(26);
        foreach (var d in b.Dials)
            dials.Children.Add(new Panel { Width = 190, Height = 190, Children = { d.Watch(new Gauge(Skin)), Ui.Column(0, Value(d, 25, Color.Parse("#3A2610")).At(HorizontalAlignment.Center, VerticalAlignment.Center), Ui.Text(d.Label, 16, Color.Parse("#5A3E18"), FontWeight.SemiBold).At(HorizontalAlignment.Center, VerticalAlignment.Center)).At(HorizontalAlignment.Center, VerticalAlignment.Bottom, new Thickness(0, 0, 0, 24)) } });
        var top = new Panel
        {
            Margin = new Thickness(40, 0), Height = 204, Children =
            {
                Ui.Row(30, new Border { Width = 190, Height = 190, CornerRadius = new CornerRadius(10), ClipToBounds = true, Child = b.Art, VerticalAlignment = VerticalAlignment.Bottom, BorderBrush = Ui.Brush(Skin.Accent, 0.8), BorderThickness = new Thickness(3) }, words).At(HorizontalAlignment.Left, VerticalAlignment.Bottom),
                dials.At(HorizontalAlignment.Right, VerticalAlignment.Bottom)
            }
        };
        var all = b.Deeds.Select(d => DeskKey(d, 258)).Prepend(DeskKey(b.Resume, 322, true)).ToList();
        var half = (all.Count + 1) / 2;
        var rows = Ui.Column(24, Ui.Row(20, [.. all.Take(half)]), Ui.Row(20, [.. all.Skip(half)]));
        foreach (var row in rows.Children) row.HorizontalAlignment = HorizontalAlignment.Center;
        return new Panel
        {
            VerticalAlignment = VerticalAlignment.Bottom, Children =
            {
                new Panel { Height = 860, VerticalAlignment = VerticalAlignment.Bottom, Background = Decor.Fade(Color.Parse("#0006100E"), Color.Parse("#FF06100E"), 0, 0.5) },
                new Border { Height = 380, VerticalAlignment = VerticalAlignment.Bottom, Background = Decor.Fade(Color.Parse("#5A371A"), Color.Parse("#27160A")), BorderBrush = Ui.Brush(Color.Parse("#E0AC66")), BorderThickness = new Thickness(0, 3, 0, 0), BoxShadow = BoxShadows.Parse("0 -20 80 0 #B0000000") },
                Ui.Column(38, top, rows).At(HorizontalAlignment.Stretch, VerticalAlignment.Bottom, new Thickness(80, 0, 80, 104)), OverlayHints((PadAction.Confirm, "Auswählen"), (PadAction.Back, "Schließen"))
            }
        };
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
