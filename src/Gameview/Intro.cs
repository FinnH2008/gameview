using System.Diagnostics;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Media.Transformation;
using Avalonia.Platform;
using Avalonia.Threading;
using Gameview.Core;
using SkiaSharp;

namespace Gameview;

public enum Chapter { Spark, Bang, Device, Games, Skins, Name, Leaving }

/// <summary>
/// Einführung beim ersten Start. Man weckt einen Funken, mit einem Knall wird daraus ein kleines Wesen, und das begleitet einen durch alles:
/// zeigt den Controller, spielt jede Probe mit, holt die Spiele herbei und fliegt am Ende in die Oberfläche.
/// </summary>
public sealed partial class Intro : Panel
{
    private sealed class Stage(IntroWorld world) : Control
    {
        public override void Render(DrawingContext context) => context.Custom(world.Frame(new Rect(Bounds.Size)));
    }

    /// <summary>Jeder Skin ist eine eigene Welt: Form, Nebelfarben, Akkord.</summary>
    private static readonly Dictionary<string, (Shape Shape, string A, string B, int[] Chord, double Bright)> Worlds = new()
    {
        ["xbox"] = (Shape.Orb, "#0F6A24", "#020B05", [0, 7, 14, 16], 0.5),
        ["ps5"] = (Shape.Ribbons, "#24408F", "#04060F", [-3, 4, 9, 12], 0.7),
        ["ps4"] = (Shape.Waves, "#0E4FA8", "#020A22", [-5, 2, 10, 14], 0.4),
        ["switch"] = (Shape.Halves, "#8C1030", "#06202C", [5, 12, 16, 21], 0.8),
        ["gameview"] = (Shape.Slits, "#A8401C", "#0D0E14", [-7, 5, 9, 16], 0.6)
    };

    private readonly MainView _view;
    private readonly Func<GlyphSet> _glyphs;
    private readonly Stage _stage;
    private readonly StackPanel _title = Ui.Row(0).At(HorizontalAlignment.Center, VerticalAlignment.Bottom, new Thickness(0, 0, 0, 212));
    private readonly TextBlock _sub = Ui.Text("", 28, Color.Parse("#C9D2E8")).At(HorizontalAlignment.Center, VerticalAlignment.Bottom, new Thickness(0, 0, 0, 152));
    private readonly StackPanel _hints = Ui.Row(12).At(HorizontalAlignment.Center, VerticalAlignment.Bottom, new Thickness(0, 0, 0, 62));
    private readonly StackPanel _dots = Ui.Row(12).At(HorizontalAlignment.Center, VerticalAlignment.Bottom, new Thickness(0, 0, 0, 122));
    /// <summary>Anzeige des Lichtrennens.</summary>
    private readonly Cockpit _meter = new() { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 26, 0, 0) };
    private readonly Control _arrows;
    private readonly bool _solo;
    private int _loop;
    private readonly Func<double> _clock;
    private readonly Stopwatch _watch;
    private volatile bool _ready;
    private double _waited;
    private Control? _wait;
    private Border? _waitBar;
    private readonly List<(double At, Action Do)> _plan = [];
    private double _last, _rumbleAt, _entered;
    private double _charge;
    private bool _held, _pointer;
    private int _skin;
    private string _name;
    private Task<List<SKImage>>? _covers;
    private int _shownGames;
    private bool _closed;

    public IntroWorld World { get; }
    public IntroScore Score { get; } = new();
    public Chapter Chapter { get; private set; } = Chapter.Spark;
    public Skin Chosen => Skin.All[_skin];
    public string PlayerName => _name;
    /// <summary>Farbe für die Lichtleiste des Controllers.</summary>
    public Color Light { get; private set; } = Color.FromRgb(16, 8, 0);

    /// <summary>Skin und Name übernehmen, genau im weißen Blitz.</summary>
    public event Action? Apply;
    public event Action? Closed;

    public Intro(MainView view, Func<GlyphSet> glyphs, Func<double>? clock = null, Chapter start = Chapter.Spark)
    {
        var watch = Stopwatch.StartNew();
        // Die Uhr steht, bis die Grafikkarte alle Welten kennt. Sonst hakt es mitten im Auftritt
        _ready = clock is not null;
        _clock = clock ?? (() => _ready ? watch.Elapsed.TotalSeconds - _waited : 0);
        _watch = watch;
        World = new IntroWorld(_clock) { Preload = true };
        _view = view;
        _glyphs = glyphs;
        _skin = Math.Max(0, Skin.All.ToList().FindIndex(s => s.Id == view.Model.Config.Skin));
        _name = view.Model.SuggestedName;
        _stage = new Stage(World);
        _solo = start != Chapter.Spark;
        Background = Brushes.Transparent; // die Bühne deckt alles ab, nur das Fenster zur Oberfläche bleibt frei
        TextElement.SetFontFamily(this, FontFamily.Default); // unabhängig vom Skin dahinter
        _meter.Opacity = 0;
        _meter.Transitions = [Ui.Number(OpacityProperty, 500)];
        Cursor = new Cursor(StandardCursorType.Arrow);
        _sub.Transitions = [Ui.Number(OpacityProperty, 500)];
        _hints.Transitions = [Ui.Number(OpacityProperty, 500)];
        Control Arrow(string path, HorizontalAlignment side) => new Viewbox
        {
            Width = 72, Height = 72, Child = new Canvas { Width = 24, Height = 24, Children = { new Avalonia.Controls.Shapes.Path { Data = Geometry.Parse(path), Stroke = Brushes.White, StrokeThickness = 1.4, StrokeLineCap = PenLineCap.Round, StrokeJoin = PenLineJoin.Round, Opacity = 0.75 } } }
        }.At(side, VerticalAlignment.Center, new Thickness(90, 0));
        _arrows = new Panel { Opacity = 0, IsHitTestVisible = false, Transitions = [Ui.Number(OpacityProperty, 400)], Children = { Arrow("M15 5 L8 12 L15 19", HorizontalAlignment.Left), Arrow("M9 5 L16 12 L9 19", HorizontalAlignment.Right) } };
        // Schrift bleibt auch auf hellen Welten lesbar
        var shade = new Border
        {
            Height = 460, VerticalAlignment = VerticalAlignment.Bottom, IsHitTestVisible = false,
            Background = new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
                GradientStops = { new GradientStop(Color.Parse("#00000004"), 0), new GradientStop(Color.Parse("#B0000004"), 1) }
            }
        };
        Children.AddRange([_stage, shade, _arrows, _meter, _title, _sub, _dots, _hints, _bubble]);
        // Beim Skinwechsel wird die Einführung kurz aus- und wieder eingehängt: alte Schleife beenden
        AttachedToVisualTree += (_, _) => Loop(++_loop);
        PointerPressed += OnPress;
        PointerReleased += OnRelease;
        PointerMoved += (_, e) => _mouse = At(e);
        view.Model.GamesChanged += OnGames;
        if (_solo)
        {
            (Score.Heartbeat, Score.Pulse) = (false, true);
            World.Funke.Place(-1.9, -0.9);
            World.Funke.Shown = true;
        }
        Enter(start);
    }

    // ---------- Ablauf ----------

    private void Loop(int number)
    {
        if (_closed || number != _loop || TopLevel.GetTopLevel(this) is not { } top) return;
        top.RequestAnimationFrame(_ => { if (number != _loop) return; Tick(); Loop(number); });
    }

    private double Now => _clock();

    /// <summary>Die Vorbereitung ist vorbei, der Auftritt läuft.</summary>
    public bool Started => _ready;

    /// <summary>Vor dem ersten Auftritt lernt die Grafikkarte alle Welten. Meist dauert das unter zwei Sekunden, erst danach läuft die Uhr.</summary>
    private bool Ready()
    {
        if (_ready) return true;
        var spent = _watch.Elapsed.TotalSeconds;
        if (World.Prepared || spent > 20)
        {
            _waited = spent;
            _ready = true;
            if (_wait is not null) _wait.Opacity = 0;
            return true;
        }
        if (_wait is null && spent > 0.35)
        {
            _waitBar = new Border { Height = 3, Width = 0, CornerRadius = new CornerRadius(1.5), Background = Ui.Brush(Color.Parse("#FFD9A0"), 0.9), HorizontalAlignment = HorizontalAlignment.Left, Transitions = [Ui.Number(WidthProperty, 220)] };
            var line = new Panel { Width = 300, Height = 3, Children = { new Border { CornerRadius = new CornerRadius(1.5), Background = Ui.Brush(Colors.White, 0.12) }, _waitBar } };
            _wait = Ui.Column(24, Ui.Text(T("Gleich geht das Licht an."), 28, Color.Parse("#A8B0C4")).At(HorizontalAlignment.Center, VerticalAlignment.Center), line).At(HorizontalAlignment.Center, VerticalAlignment.Bottom, new Thickness(0, 0, 0, 150));
            _wait.Transitions = [Ui.Number(OpacityProperty, 500)];
            Children.Add(_wait);
        }
        if (_waitBar is not null) _waitBar.Width = 300 * World.Progress;
        _stage.InvalidateVisual();
        return false;
    }
    private void After(double seconds, Action action) => _plan.Add((Now + seconds, action));

    private void Tick()
    {
        if (_closed || !Ready()) return;
        var now = Now;
        var dt = Math.Min(0.1, now - _last);
        _last = now;
        foreach (var due in _plan.Where(p => p.At <= now).ToArray()) if (_plan.Remove(due)) due.Do();

        if (Chapter == Chapter.Spark)
        {
            _charge = Math.Clamp(_charge + (_held || _pointer ? dt / 2.6 : -dt / 1.6), 0, 1);
            if (_charge > 0.02 && now >= _rumbleAt)
            {
                _rumbleAt = now + 0.09;
                _view.Vibrate(0.08 + 0.75 * _charge * _charge, 130);
            }
            if (_charge >= 1) Enter(Chapter.Bang);
        }
        else if (Chapter == Chapter.Leaving) _charge = Math.Min(1, (now - _entered) / 1.9);
        else _charge = Math.Max(0, _charge - dt * 3);
        World.Charge = Chapter == Chapter.Spark ? _charge : 0;
        Score.Charge = _charge;
        if (!Leaving) Play(now, dt);
        Lead(now, dt);
        UpdateLight(now);
        _stage.InvalidateVisual();
    }

    private void UpdateLight(double now)
    {
        var glow = Chapter == Chapter.Spark ? 0.10 + 0.05 * Math.Sin(now * 2.6) + 0.85 * _charge : 1;
        var c = Chapter switch
        {
            Chapter.Spark => Color.FromRgb(255, 150, 60),
            Chapter.Bang => Color.FromRgb(170, 120, 255),
            Chapter.Skins or Chapter.Name => Bright(Color.Parse(Worlds[Chosen.Id].A)),
            Chapter.Leaving => Colors.White,
            Chapter.Device => Trial switch
            {
                Trial.Motion => Color.FromRgb(40, 230, 200), Trial.Paint => Color.FromRgb(180, 80, 255), Trial.Sticks => Color.FromRgb(40, 170, 255), Trial.Bow => Color.FromRgb(255, 150, 50), Trial.Fire => Color.FromRgb(255, 60, 70),
                Trial.Fly => Color.FromRgb(255, 140, 70), Trial.Drive => RaceLight(), _ => Color.FromRgb(70, 130, 255)
            },
            _ => Color.FromRgb(70, 130, 255)
        };
        // Triggerdruck und Treffer sieht man auch am Controller
        if (Chapter is Chapter.Device or Chapter.Skins) glow = Math.Min(1, 0.45 + 0.4 * _r + _glow);
        // In Stufen, damit der Controller nicht mit Befehlen überschüttet wird
        byte Step(byte v) => (byte)((int)(v * glow) / 16 * 16);
        Light = Color.FromRgb(Step(c.R), Step(c.G), Step(c.B));
    }

    private static Color Bright(Color c)
    {
        var f = 255.0 / Math.Max((int)c.R, Math.Max((int)c.G, Math.Max((int)c.B, 1)));
        return Color.FromRgb((byte)(c.R * f), (byte)(c.G * f), (byte)(c.B * f));
    }

    private void Enter(Chapter chapter)
    {
        var before = Chapter;
        Chapter = chapter;
        _entered = Now;
        _plan.Clear();
        _arrows.Opacity = chapter == Chapter.Skins ? 1 : 0;
        _dots.Children.Clear();
        _meter.Opacity = 0;
        _peak = 0;
        if (chapter != Chapter.Skins) _peek = false;
        _act = null;
        if (before == Chapter.Games && chapter != Chapter.Games) World.DropCovers();
        switch (chapter)
        {
            case Chapter.Spark:
                Title("");
                Hints();
                _woke = false;
                After(1.6, () => Title(T("Da ist etwas.")));
                After(3.4, () => Hints((PadAction.Confirm, T("gedrückt halten"))));
                break;

            case Chapter.Bang:
                World.Tint(Color.Parse("#4A2A9C"), Color.Parse("#0A1030"));
                World.Bang();
                Score.Heartbeat = false;
                Score.Impact();
                Score.Play(IntroScore.Theme.Box);
                (Score.Pad, Score.Brightness, Score.Pulse, Score.Energy) = (0.8, 0.8, false, 0.3);
                _view.Vibrate(1, 900);
                Title("");
                Hints();
                _covers ??= LoadCovers();
                Birth();
                After(3.5, () =>
                {
                    World.Form(IntroFigure.Text("GAMEVIEW", new SKColor(150, 200, 255), new SKColor(255, 150, 220)), 1.9, 0.9);
                    WriteName();
                    Title(T("Und er macht aus deinem PC eine Konsole."));
                    Hints((PadAction.Confirm, T("Weiter")), (PadAction.System, T("Überspringen")));
                });
                break;

            case Chapter.Device:
                World.Tint(Color.Parse("#173A8A"), Color.Parse("#050A1E"));
                Score.Chord(-3, 4, 9, 12);
                (Score.Pad, Score.Brightness, Score.Energy, Score.Pulse) = (0.7, 0.45, 0.25, true);
                StartTrial(Trial.Meet);
                break;

            case Chapter.Games:
                World.Tint(Color.Parse("#5A2390"), Color.Parse("#08081E"));
                World.Morph(Shape.Galaxy, 2, 0.8);
                Score.Chord(-7, 5, 9, 12);
                (Score.Pad, Score.Brightness, Score.Energy, Score.Pulse) = (0.75, 0.6, 0.45, true);
                World.Funke.Coat = Funke.Warm;
                After(0.3, () => Say(Funke.Stars > 1 ? T($"{Funke.Stars} Sterne! Kommt alle her!") : T("Kommt alle her!"), Mood.Happy, 2.4));
                Hints((PadAction.Confirm, T("Weiter")), (PadAction.Back, T("Zurück")), (PadAction.System, T("Überspringen")));
                ShowGames();
                break;

            case Chapter.Skins:
                _pose.Recenter();
                ShowSkin();
                break;

            case Chapter.Name:
                ShowName();
                break;

            case Chapter.Leaving:
                Title("");
                Hints();
                World.Tint(Color.Parse("#3C6BE0"), Color.Parse("#0A0F2C"));
                World.Warp();
                (Score.Pulse, Score.Energy) = (false, 0);
                Say(T("Mir nach!"), Mood.Happy, 1.2);
                Score.Whoosh(0, 0.5, 2.1, true);
                Score.Chord(0, 7, 12, 19);
                for (var i = 0; i < 6; i++)
                {
                    var strength = 0.15 + i * 0.13;
                    After(i * 0.32, () => _view.Vibrate(strength, 340));
                }
                After(2.0, () =>
                {
                    World.Flash();
                    Score.Impact();
                    _view.Vibrate(1, 500);
                });
                After(2.08, () => { Apply?.Invoke(); Close(1100, true); });
                break;
        }
    }

    private void Close(int fade, bool applied = false)
    {
        if (!applied) Cancelled?.Invoke();
        // Der Rest läuft über einen Timer, weil Tick nach dem Ende nichts mehr plant
        Leaving = true;
        IsHitTestVisible = false;
        Transitions = [Ui.Number(OpacityProperty, fade)];
        Opacity = 0;
        _view.Model.GamesChanged -= OnGames;
        Score.Dispose();
        DispatcherTimer.RunOnce(() => { _closed = true; World.Dispose(); Closed?.Invoke(); }, TimeSpan.FromMilliseconds(fade + 50));
    }

    /// <summary>Schon übergeben: Eingaben gehören wieder der Oberfläche.</summary>
    public bool Leaving { get; private set; }

    private void Skip()
    {
        if (Leaving) return;
        _plan.Clear();
        Close(450);
    }

    // ---------- Kapitel ----------

    private void ShowDevice()
    {
        var set = _glyphs();
        World.Tint(Color.Parse("#173A8A"), Color.Parse("#050A1E"));
        World.Form(IntroFigure.Device(set), 1.7, 0.6);
        var her = set == GlyphSet.PlayStation ? "sie" : "ihn";
        var how = _feel?.Pose is null ? T($"Kipp {her} mit dem linken Stick.") : T($"Beweg {her}, {(her == "sie" ? "sie" : "er")} macht alles mit.");
        Title(set switch
        {
            GlyphSet.PlayStation => T("Das ist deine DualSense."), GlyphSet.Ps4 => T("Das ist dein DualShock 4."), GlyphSet.Switch => T("Das ist dein Switch-Controller."),
            GlyphSet.Keyboard => T("Das ist deine Tastatur."), GlyphSet.Xbox360 => T("Das ist dein Xbox-360-Controller."), _ => T("Das ist dein Xbox-Controller.")
        }, set == GlyphSet.Keyboard ? T("Drück ein paar Tasten. Oder schließ einen Controller an und sieh zu, was passiert.") : T($"{how} Drück ein paar Tasten{(_feel?.Touchpad == true ? T(" und streich über das Touchfeld") : "")}."));
        if (_feel is null) Hints((PadAction.Confirm, T("Weiter"))); else Hints((PadAction.Confirm, T("Demo starten")), (PadAction.System, T("Demo überspringen")));
    }

    private void ShowGames()
    {
        World.ClearCovers();
        _plan.Clear();
        _shownGames = _view.Model.Scanning ? -1 : _view.Model.Visible.Count();
        var chapter = _entered;
        async void Fly()
        {
            var images = await (_covers ??= LoadCovers());
            _covers = null; // die Bilder gehören jetzt der Bühne
            if (Chapter != Chapter.Games || _entered != chapter) { images.ForEach(i => i.Dispose()); return; }
            for (var i = 0; i < images.Count; i++)
            {
                var (n, image) = (i, images[i]);
                After(0.4 + i * 0.13, () =>
                {
                    World.AddCover(image);
                    Score.Ring(n, 0.12, Math.Sin(n * 0.9) * 0.8);
                    _view.Vibrate(0.22, 45);
                });
            }
        }
        CountGames(true);
        Fly();
    }

    private void CountGames(bool animate)
    {
        var games = _view.Model.Visible.ToList();
        if (_view.Model.Scanning) { Title(T("Ich suche deine Spiele …"), "", animate); return; }
        if (games.Count == 0) { Title(T("Noch ist hier Platz."), T("Sobald du ein Spiel installierst, erscheint es von selbst."), animate); return; }
        var stores = games.GroupBy(g => g.From).OrderByDescending(g => g.Count()).Take(4).Select(g => $"{g.Key} {g.Count()}");
        Title(games.Count == 1 ? T("Ein Spiel gehört dir schon.") : T($"{games.Count} Spiele warten auf dich."), string.Join("   ·   ", stores), animate);
    }

    private void OnGames() => Dispatcher.UIThread.Post(() =>
    {
        if (_closed || Leaving) return;
        if (Chapter < Chapter.Games && _covers is not null) { Drop(_covers); _covers = LoadCovers(); }
        // Auch neue Bilder melden sich hier, dafür soll nicht alles von vorn beginnen
        if (Chapter == Chapter.Games && _shownGames != _view.Model.Visible.Count()) ShowGames();
    });

    private static void Drop(Task<List<SKImage>>? covers) => covers?.ContinueWith(t => { if (t.IsCompletedSuccessfully) t.Result.ForEach(i => i.Dispose()); });

    // Zuletzt gespielte zuerst, die erkennt man wieder
    private Task<List<SKImage>> LoadCovers() => CoverArt.Load(
        _view.Model.Visible.OrderByDescending(g => g.Favorite).ThenByDescending(g => g.LastPlayed ?? DateTime.MinValue).ThenByDescending(g => g.PlaySeconds).Take(12).ToList());

    /// <param name="side">Richtung, in die geblättert wurde.</param>
    private void ShowSkin(int side = 0)
    {
        SkinHints();
        (_peak, _snapped) = (0, true);
        var world = Worlds[Chosen.Id];
        World.Tint(Color.Parse(world.A), Color.Parse(world.B));
        World.Morph(world.Shape, 1.5, 0.7, -side);
        Score.Chord(world.Chord);
        (Score.Pad, Score.Brightness) = (0.8, world.Bright);
        for (var i = 0; i < 4; i++) Score.Ring(i + 2, 0.12, i * 0.5 - 0.75);
        Score.Energy = 0.55;
        Score.Whoosh(side, 0.35);
        Title(Chosen.Name, Chosen.Blurb);
        Greet(side);
        _dots.Children.Clear();
        for (var i = 0; i < Skin.All.Count; i++)
            _dots.Children.Add(new Border { Width = i == _skin ? 34 : 9, Height = 9, CornerRadius = new CornerRadius(5), Background = Ui.Brush(Colors.White, i == _skin ? 1 : 0.35) });
    }

    private void ShowName()
    {
        var c = Bright(Color.Parse(Worlds[Chosen.Id].A));
        World.Tint(Color.Parse(Worlds[Chosen.Id].A), Color.Parse(Worlds[Chosen.Id].B));
        World.Form(IntroFigure.Text(_name.ToUpperInvariant(), SKColors.White, new SKColor(c.R, c.G, c.B)), 2, 0.9);
        Score.Play(IntroScore.Theme.Box);
        (Score.Energy, Score.Pulse) = (0.35, false);
        for (var i = 0; i < 5; i++) Score.Ring(i + 4, 0.12, i * 0.4 - 0.8);
        WriteName();
        After(2.3, () => Say(Config.Unnamed(_name) ? T("Wie heißt du?") : T($"Hallo {_name}!"), Mood.Happy));
        Title(T("Das hier ist jetzt deins."));
        Hints((PadAction.Confirm, T("Los geht’s")), (PadAction.Menu, T("Name ändern")), (PadAction.Back, T("Zurück")));
    }

    // ---------- Eingabe ----------

    public void Hold(bool down) => _held = down;

    public void Handle(PadAction action)
    {
        if (Leaving || !_ready && action != PadAction.System) return;
        var ready = Now - _entered > 0.35; // ein Druck soll nicht zwei Kapitel überspringen
        switch (Chapter)
        {
            case Chapter.Spark:
                // Wer lieber tippt als hält, kommt auch ans Ziel
                if (action == PadAction.Confirm) { if ((_charge += 0.12) >= 1) Enter(Chapter.Bang); }
                else if (action == PadAction.System) Skip();
                return;
            case Chapter.Bang:
                if (action == PadAction.Confirm && Now - _entered > 3.4) { Click(); Enter(Chapter.Device); }
                else if (action == PadAction.System) Skip();
                return;
            case Chapter.Device:
                if (Trial != Trial.Meet) { HandleTrial(action); return; }
                if (action == PadAction.System && _feel is not null) { LeaveDevice(); return; }
                if (IntroFigure.Device(_glyphs()).Buttons.TryGetValue(action, out var at)) { World.Pulse(at.X, at.Y); Hop(at.X * 0.9, at.Y * 0.9 - 0.24); }
                Score.Ring((int)action, 0.15, at.X);
                _view.Vibrate(0.35, 70);
                if (action == PadAction.Confirm && Now - _entered > 1.2 && _plan.Count == 0) After(0.55, () => StartTrial(Trial.Meet + 1));
                return;
            case Chapter.Games:
                if (!ready) return;
                if (action == PadAction.Confirm) { Click(); Enter(Chapter.Skins); }
                else if (action is PadAction.Left or PadAction.Right or PadAction.PrevTab or PadAction.NextTab)
                {
                    var way = action is PadAction.Right or PadAction.NextTab ? 1 : -1;
                    World.Whirl(way);
                    World.Funke.Push(way * 1.6, 0);
                    Score.Whoosh(way, 0.2, 0.4);
                    _view.Vibrate(0.2, 50);
                }
                else if (action == PadAction.Back) Enter(Chapter.Device);
                else if (action == PadAction.System) Skip();
                return;
            case Chapter.Skins:
                if (action is PadAction.Left or PadAction.Right or PadAction.PrevTab or PadAction.NextTab)
                {
                    var step = action is PadAction.Right or PadAction.NextTab ? 1 : Skin.All.Count - 1;
                    _skin = (_skin + step) % Skin.All.Count;
                    _view.Vibrate(0.3, 60);
                    _peekAt = Now + 0.8; // erst die neue Welt, dann öffnet sich das Fenster wieder
                    ShowSkin(step == 1 ? 1 : -1);
                }
                else if (action == PadAction.Menu) TogglePeek();
                else if (action is PadAction.NextFilter or PadAction.PrevFilter or PadAction.Up) { if (_feel is null) _tapUntil = Now + 0.6; }
                else if (!ready) return;
                else if (action == PadAction.Confirm) { Click(); if (_solo) Choose(); else Enter(Chapter.Name); }
                else if (action == PadAction.Back) { if (_peek) TogglePeek(); else if (_solo) { _plan.Clear(); Close(450); } else Enter(Chapter.Games); }
                return;
            case Chapter.Name:
                if (!ready) return;
                if (action == PadAction.Confirm) Enter(Chapter.Leaving);
                else if (action == PadAction.Menu) _view.ShowKeyboard(T("Dein Name"), Config.Unnamed(_name) ? "" : _name, name => { if (name.Trim() is { Length: > 0 } n) { _name = n; ShowName(); } });
                else if (action == PadAction.Back) Enter(Chapter.Skins);
                return;
        }
    }

    /// <summary>Nur der Skin wurde gewechselt: Entladung, Blitz, fertig.</summary>
    private void Choose()
    {
        Burst(0, -0.2);
        World.Funke.Spin();
        World.Flash();
        Score.Impact();
        After(0.12, () => { Apply?.Invoke(); Close(900, true); });
    }

    private void Click() { Score.Ring(6, 0.16); _view.Vibrate(0.4, 70); }

    /// <summary>Anderer Controller: Zeichen und Figur wechseln mit.</summary>
    public void DeviceChanged()
    {
        if (Leaving) return;
        if (Chapter == Chapter.Device) StartTrial(Trial.Meet); else if (Chapter == Chapter.Skins) SkinHints(); else Hints(_hinted);
    }

    // ---------- Schrift ----------

    private string _text = "";

    /// <summary>Buchstabe für Buchstabe einblenden.</summary>
    private void Title(string text, string sub = "", bool animate = true)
    {
        _sub.Opacity = 0;
        if (sub.Length > 0) DispatcherTimer.RunOnce(() => { if (_text == text) { _sub.Text = sub; _sub.Opacity = 1; } }, TimeSpan.FromMilliseconds(animate ? 550 : 0));
        if (_text == text && _title.Children.Count > 0) return;
        _text = text;
        _title.Children.Clear();
        var letters = new List<TextBlock>();
        foreach (var (i, ch) in text.Index())
        {
            var t = Ui.Text(ch == ' ' ? "\u00A0" : ch.ToString(), 58, Colors.White, FontWeight.Light);
            t.Opacity = 0;
            t.TextTrimming = TextTrimming.None;
            t.Margin = new Thickness(0, 0, 1.5, 0);
            t.RenderTransform = TransformOperations.Parse("translateY(34px) scale(1.25)");
            var delay = TimeSpan.FromMilliseconds(animate ? i * 26 : 0);
            var (fade, move) = ((Avalonia.Animation.DoubleTransition)Ui.Number(OpacityProperty, 520), (Avalonia.Animation.TransformOperationsTransition)Ui.Move(720));
            (fade.Delay, move.Delay) = (delay, delay);
            t.Transitions = [fade, move];
            letters.Add(t);
        }
        _title.Children.AddRange(letters);
        Dispatcher.UIThread.Post(() =>
        {
            foreach (var t in letters) { t.Opacity = 1; t.RenderTransform = TransformOperations.Parse("translateY(0px) scale(1)"); }
        }, DispatcherPriority.Background);
    }

    internal string TitleText => _text;
    private (PadAction, string)[] _hinted = [];

    private void Hints(params (PadAction Action, string Label)[] hints)
    {
        _hinted = hints;
        _hints.Children.Clear();
        var dark = Skin.Get("ps5");
        foreach (var (action, label) in hints)
        {
            _hints.Children.Add(action is PadAction.Left or PadAction.Right
                ? Ui.Icon(action == PadAction.Left ? "left" : "right", 30, Colors.White)
                : Ui.Glyph(action, _glyphs(), dark));
            if (label.Length == 0) continue;
            var t = Ui.Text(label, 23, Colors.White);
            t.Margin = new Thickness(0, 0, 26, 0);
            _hints.Children.Add(t);
        }
    }
}
