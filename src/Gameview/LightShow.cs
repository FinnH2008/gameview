using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using SkiaSharp;

namespace Gameview;

/// <summary>Bühne aus Lichtpunkten, die über der Oberfläche liegt. Grundlage für Ruhemodus und Jahresrückblick.</summary>
public abstract class LightShow : Panel
{
    private sealed class Stage(IntroWorld world) : Control
    {
        public override void Render(DrawingContext context) => context.Custom(world.Frame(new Rect(Bounds.Size)));
    }

    private readonly Stage _stage;
    private readonly Func<double> _clock;
    private readonly List<(double At, Action Do)> _plan = [];
    private readonly double _step;
    private double _drawn = -1;
    private int _loop;
    private bool _closed;

    protected MainView View { get; }
    public IntroWorld World { get; }
    /// <summary>Schon übergeben: Eingaben gehören wieder der Oberfläche.</summary>
    public bool Leaving { get; private set; }
    public event Action? Closed;

    /// <param name="fps">Höchstens so viele Bilder pro Sekunde.</param>
    protected LightShow(MainView view, Func<double>? clock, double fps)
    {
        var watch = Stopwatch.StartNew();
        _clock = clock ?? (() => watch.Elapsed.TotalSeconds);
        _step = 1 / fps * 0.9;
        View = view;
        World = new IntroWorld(_clock) { Pace = 1 / fps };
        _stage = new Stage(World);
        TextElement.SetFontFamily(this, FontFamily.Default);
        Background = Brushes.Black;
        Children.Add(_stage);
        Opacity = 0;
        Transitions = [Ui.Number(OpacityProperty, 900)];
        AttachedToVisualTree += (_, _) => { Loop(++_loop); Dispatcher.UIThread.Post(() => { if (!Leaving) Opacity = 1; }, DispatcherPriority.Background); };
        DetachedFromVisualTree += (_, _) => _loop++;
    }

    protected double Now => _clock();
    protected void After(double seconds, Action action) => _plan.Add((Now + seconds, action));
    protected void Forget() => _plan.Clear();

    private void Loop(int number)
    {
        if (_closed || number != _loop || TopLevel.GetTopLevel(this) is not { } top) return;
        top.RequestAnimationFrame(_ =>
        {
            if (number != _loop || _closed) return;
            foreach (var due in _plan.Where(p => p.At <= Now).ToArray()) if (_plan.Remove(due)) due.Do();
            if (Now - _drawn >= _step) { _drawn = Now; if (!Leaving) Tick(); _stage.InvalidateVisual(); }
            Loop(number);
        });
    }

    protected virtual void Tick() { }
    public abstract void Handle(PadAction action);
    public virtual void DeviceChanged() { }

    public virtual void Close(int fade = 500)
    {
        if (Leaving) return;
        Leaving = true;
        Forget();
        IsHitTestVisible = false;
        Transitions = [Ui.Number(OpacityProperty, fade)];
        Opacity = 0;
        DispatcherTimer.RunOnce(() => { _closed = true; World.Dispose(); Closed?.Invoke(); }, TimeSpan.FromMilliseconds(fade + 50));
    }

    /// <summary>Legt Cover nach und nach auf die Bühne. Wird inzwischen weitergeblättert, verfallen sie.</summary>
    protected async void Fly(IReadOnlyList<Core.Game> games, Func<bool> wanted, double gap = 0.15)
    {
        List<SKImage> images;
        try { images = await CoverArt.Load(games); }
        catch (InvalidOperationException) { return; } // Fenster schon zu
        if (Leaving || !wanted()) { images.ForEach(i => i.Dispose()); return; }
        World.ClearCovers();
        foreach (var (i, image) in images.Index()) After(0.2 + i * gap, () => World.AddCover(image));
    }

    /// <summary>Text, der beim Wechsel weich überblendet.</summary>
    protected static TextBlock Line(double size, double opacity, FontWeight weight = FontWeight.Light) => Faded(Ui.Text("", size, Color.FromArgb((byte)(opacity * 255), 255, 255, 255), weight));

    protected static T Faded<T>(T control, int ms = 600) where T : Control
    {
        control.Opacity = 0;
        control.Transitions = [Ui.Number(OpacityProperty, ms)];
        return control;
    }
}

/// <summary>Ruhemodus: Die eigenen Spiele schweben durch wechselnde Welten, bis jemand eine Taste drückt.</summary>
public sealed class Dream : LightShow
{
    private static readonly (Shape Shape, string A, string B)[] Scenes =
    [
        (Shape.Galaxy, "#3A1E78", "#05061A"), (Shape.Waves, "#0C4488", "#020814"), (Shape.Ribbons, "#1E5A6E", "#030A12"), (Shape.Orb, "#0E5A2C", "#020A06"), (Shape.Shelf, "#6E4212", "#0A0604")
    ];
    private const double SceneTime = 45, GameTime = 12;
    private readonly TextBlock _time = Line(150, 0.92, FontWeight.Thin), _date = Line(32, 0.7), _game = Line(34, 0.95, FontWeight.Medium), _fact = Line(24, 0.65);
    private readonly StackPanel _clockBox, _gameBox;
    private readonly List<Core.Game> _games;
    private int _scene, _shown;

    public Dream(MainView view, Func<double>? clock = null) : base(view, clock, 30)
    {
        Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.None);
        _games = view.Model.Visible.OrderByDescending(g => g.Favorite).ThenByDescending(g => g.LastPlayed ?? DateTime.MinValue).ThenByDescending(g => g.PlaySeconds).Take(12).ToList();
        _clockBox = Ui.Column(0, _time, _date).At(HorizontalAlignment.Left, VerticalAlignment.Bottom, new Thickness(90, 0, 0, 40));
        _gameBox = Ui.Column(4, _game, _fact).At(HorizontalAlignment.Right, VerticalAlignment.Bottom, new Thickness(0, 0, 90, 56));
        _game.HorizontalAlignment = _fact.HorizontalAlignment = HorizontalAlignment.Right;
        var shade = new Border
        {
            Height = 520, VerticalAlignment = VerticalAlignment.Bottom, IsHitTestVisible = false,
            Background = new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
                GradientStops = { new GradientStop(Color.Parse("#00000004"), 0), new GradientStop(Color.Parse("#D8000004"), 0.8) }
            }
        };
        Children.AddRange([shade, _clockBox, _gameBox]);
        _time.Opacity = _date.Opacity = 1;
        Tick();
        Scene();
        if (_games.Count > 0) { Fly(_games, () => true, 0.5); After(4, Next); }
        PointerPressed += (_, e) => { e.Handled = true; Close(); };
        // Ein Stoß am Tisch soll nicht wecken, eine echte Mausbewegung schon
        Point? rest = null;
        PointerMoved += (_, e) => { var at = e.GetPosition(this); rest ??= at; if (Math.Abs(at.X - rest.Value.X) + Math.Abs(at.Y - rest.Value.Y) > 24) Close(); };
    }

    protected override void Tick()
    {
        _time.Text = DateTime.Now.ToString("HH:mm");
        _date.Text = DateTime.Now.ToString("dddd, d. MMMM");
        // Langsam wandern, damit sich auf OLED-Fernsehern nichts einbrennt
        _clockBox.RenderTransform = new TranslateTransform(50 + 50 * Math.Sin(Now / 71), -25 + 25 * Math.Sin(Now / 53));
        _gameBox.RenderTransform = new TranslateTransform(-50 + 50 * Math.Sin(Now / 61), -30 + 30 * Math.Sin(Now / 47));
        World.Stick = (0.35 * Math.Sin(Now / 13), 0.25 * Math.Sin(Now / 17));
    }

    private void Scene()
    {
        var (shape, a, b) = Scenes[_scene++ % Scenes.Length];
        World.Tint(Color.Parse(a), Color.Parse(b));
        World.Morph(shape, 6, 0.8);
        After(SceneTime, Scene);
    }

    private void Next()
    {
        _game.Opacity = _fact.Opacity = 0;
        After(0.8, () =>
        {
            var g = _games[_shown++ % _games.Count];
            _game.Text = g.Title;
            _fact.Text = g.PlaySeconds < 60 ? "Wartet noch auf dich" : g.LastPlayed is { } last ? $"{Ui.PlayTime(g.PlaySeconds)}, zuletzt {Ui.Ago(last)}" : Ui.PlayTime(g.PlaySeconds);
            _game.Opacity = _fact.Opacity = 1;
        });
        After(GameTime, Next);
    }

    public override void Handle(PadAction action) => Close();
}
