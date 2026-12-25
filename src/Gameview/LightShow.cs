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
    /// <summary>Ohne Lichtwelt, wenn der Skin seine Bühne selbst malt.</summary>
    protected bool Bare { set => _stage.IsVisible = !value; }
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

/// <summary>Ruhemodus: Die eigenen Spiele schweben durch die Welten des Skins, bis jemand eine Taste drückt.</summary>
public sealed class Dream : LightShow
{
    private static (Shape Shape, string A, string B)[] Scenes(string skin) => skin switch
    {
        "xbox" => [(Shape.Orb, "#0E5A2C", "#020A06"), (Shape.Galaxy, "#1C6A1C", "#030E06"), (Shape.Ribbons, "#0E4A22", "#020A05")],
        "ps5" => [(Shape.Ribbons, "#22408A", "#030712"), (Shape.Galaxy, "#2E3A8A", "#04061A"), (Shape.Ribbons, "#4A2A7A", "#07040F")],
        "ps4" => [(Shape.Waves, "#0C4488", "#020814"), (Shape.Galaxy, "#1A4AA0", "#030A20"), (Shape.Waves, "#0A5A7A", "#020C14")],
        "switch" => [(Shape.Galaxy, "#A01A38", "#061826"), (Shape.Galaxy, "#0A6A88", "#200610"), (Shape.Galaxy, "#5A3AA8", "#0A0A20")],
        _ => [(Shape.Shelf, "#6E4212", "#0A0604"), (Shape.Galaxy, "#7A4A14", "#0C0804"), (Shape.Shelf, "#5A3A1A", "#0A0806")]
    };
    private const double SceneTime = 45, GameTime = 12;
    private readonly TextBlock _date = Line(32, 0.85), _game = Line(34, 0.95, FontWeight.Medium), _fact = Line(24, 0.8);
    private readonly Control _clockBox, _gameBox;
    private readonly Action<DateTime> _show;
    private readonly List<Core.Game> _games;
    private readonly string _id;
    private int _scene, _shown;

    public Dream(MainView view, Func<double>? clock = null) : base(view, clock, 30)
    {
        _id = view.Skin.Id;
        World.Shade = _id == "ps5" ? 0.55 : 0.85;
        Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.None);
        _games = view.Model.Visible.OrderByDescending(g => g.Favorite).ThenByDescending(g => g.LastPlayed ?? DateTime.MinValue).ThenByDescending(g => g.PlaySeconds).Take(12).ToList();
        (_clockBox, _show) = Clock();
        _gameBox = Playing();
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
        _date.Opacity = 1;
        Tick();
        Scene();
        if (_games.Count > 0) { Fly(_games, () => true, 0.5); After(4, Next); }
        PointerPressed += (_, e) => { e.Handled = true; Close(); };
        // Ein Stoß am Tisch soll nicht wecken, eine echte Mausbewegung schon
        Point? rest = null;
        PointerMoved += (_, e) => { var at = e.GetPosition(this); rest ??= at; if (Math.Abs(at.X - rest.Value.X) + Math.Abs(at.Y - rest.Value.Y) > 24) Close(); };
    }

    /// <summary>Die Uhr des Skins: fette Ziffern, dünne Ziffern, Klappkarten oder ein Messingzifferblatt.</summary>
    private (Control Box, Action<DateTime> Show) Clock()
    {
        TextBlock Digits(double size, FontWeight weight) => Ui.Text("", size, Colors.White, weight);
        (Control, Action<DateTime>) Plain(TextBlock time, Control box) => (box, now => time.Text = now.ToString("HH:mm"));
        switch (_id)
        {
            case "xbox":
            {
                var time = Digits(150, FontWeight.Bold);
                _date.FontWeight = FontWeight.SemiBold;
                return Plain(time, new Border { BorderBrush = Ui.Brush(Color.Parse("#3ED13E")), BorderThickness = new Thickness(10, 0, 0, 0), Padding = new Thickness(32, 0, 0, 12), Child = Ui.Column(-12, time, _date) }.At(HorizontalAlignment.Left, VerticalAlignment.Bottom, new Thickness(90, 0, 0, 56)));
            }
            case "ps5":
            {
                var time = Digits(190, FontWeight.Thin);
                time.HorizontalAlignment = _date.HorizontalAlignment = HorizontalAlignment.Center;
                return Plain(time, Ui.Column(-14, time, _date).At(HorizontalAlignment.Center, VerticalAlignment.Bottom, new Thickness(0, 0, 0, 130)));
            }
            case "ps4":
            {
                var time = Digits(130, FontWeight.Light);
                _date.VerticalAlignment = time.VerticalAlignment = VerticalAlignment.Center;
                return Plain(time, Ui.Row(34, time, new Border { Width = 2, Height = 96, Background = Ui.Brush(Colors.White, 0.7), VerticalAlignment = VerticalAlignment.Center }, _date).At(HorizontalAlignment.Left, VerticalAlignment.Bottom, new Thickness(110, 0, 0, 60)));
            }
            case "switch":
            {
                // Vier Karten, die beim Wechsel umklappen
                var cards = new Border[4];
                var texts = new TextBlock[4];
                var row = Ui.Row(12);
                for (var i = 0; i < 4; i++)
                {
                    texts[i] = Ui.Text("", 118, Colors.White, FontWeight.Black).At(HorizontalAlignment.Center, VerticalAlignment.Center);
                    cards[i] = new Border { Width = 118, Height = 158, CornerRadius = new CornerRadius(24), Background = Ui.Brush(Color.Parse(i < 2 ? "#C21F35" : "#0A7A94")), Child = new Panel { Children = { texts[i], new Border { Height = 3, Background = Ui.Brush(Colors.Black, 0.22), VerticalAlignment = VerticalAlignment.Center } } }, Transitions = [Ui.Move(260)] };
                    if (i == 2) row.Children.Add(new Border { Width = 14 });
                    row.Children.Add(cards[i]);
                }
                _date.FontWeight = FontWeight.Bold;
                void Show(DateTime now)
                {
                    var digits = now.ToString("HHmm");
                    for (var i = 0; i < 4; i++)
                    {
                        var (k, digit) = (i, digits[i].ToString());
                        if (texts[k].Text == digit) continue;
                        if (string.IsNullOrEmpty(texts[k].Text)) { texts[k].Text = digit; continue; }
                        if (cards[k].Tag as string == digit) continue;
                        cards[k].Tag = digit;
                        cards[k].RenderTransform = Avalonia.Media.Transformation.TransformOperations.Parse("scaleY(0)");
                        After(0.28, () => { texts[k].Text = digit; cards[k].RenderTransform = Avalonia.Media.Transformation.TransformOperations.Parse("scaleY(1)"); });
                    }
                }
                return (Ui.Column(18, row, _date).At(HorizontalAlignment.Left, VerticalAlignment.Bottom, new Thickness(90, 0, 0, 60)), Show);
            }
            default:
            {
                var dial = new WallClock { Width = 250, Height = 250 };
                var time = Digits(64, FontWeight.Bold);
                (time.Foreground, _date.Foreground) = (Ui.Brush(Color.Parse("#FFE2AC")), Ui.Brush(Color.Parse("#F0DDB8")));
                var text = Ui.Column(0, time, _date);
                text.VerticalAlignment = VerticalAlignment.Center;
                return (Ui.Row(36, dial, text).At(HorizontalAlignment.Left, VerticalAlignment.Bottom, new Thickness(90, 0, 0, 56)), now => { time.Text = now.ToString("HH:mm"); dial.Show(now); });
            }
        }
    }

    private Control Playing()
    {
        var side = _id == "ps5" ? HorizontalAlignment.Center : HorizontalAlignment.Right;
        _game.HorizontalAlignment = _fact.HorizontalAlignment = side;
        if (_id is "xbox" or "switch") _game.FontWeight = FontWeight.Bold;
        if (_id == "ps4") _game.FontWeight = FontWeight.Light;
        if (_id == "gameview") _game.Foreground = Ui.Brush(Color.Parse("#FFE2AC"));
        return Ui.Column(4, _game, _fact).At(side, VerticalAlignment.Bottom, _id == "ps5" ? new Thickness(0, 0, 0, 44) : new Thickness(0, 0, 90, 64));
    }

    protected override void Tick()
    {
        _show(DateTime.Now);
        _date.Text = DateTime.Now.ToString("dddd, d. MMMM");
        // Langsam wandern, damit sich auf OLED-Fernsehern nichts einbrennt
        _clockBox.RenderTransform = new TranslateTransform(_id == "ps5" ? 60 * Math.Sin(Now / 71) : 50 + 50 * Math.Sin(Now / 71), -25 + 25 * Math.Sin(Now / 53));
        _gameBox.RenderTransform = new TranslateTransform(_id == "ps5" ? 60 * Math.Sin(Now / 71) : -50 + 50 * Math.Sin(Now / 61), _id == "ps5" ? -25 + 25 * Math.Sin(Now / 53) : -30 + 30 * Math.Sin(Now / 47));
        World.Stick = (0.35 * Math.Sin(Now / 13), 0.25 * Math.Sin(Now / 17));
    }

    private void Scene()
    {
        var scenes = Scenes(_id);
        var (shape, a, b) = scenes[_scene++ % scenes.Length];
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

/// <summary>Messinguhr mit Zeigern. Der Sekundenzeiger federt bei jedem Schlag kurz nach.</summary>
internal sealed class WallClock : Control
{
    private static readonly IBrush Rim = Decor.Fade(Color.Parse("#F6D592"), Color.Parse("#7A5020")), Face = Decor.Fade(Color.Parse("#2A1A0C"), Color.Parse("#160C05")), Gold = Ui.Brush(Color.Parse("#FFE2AC")), Red = Ui.Brush(Color.Parse("#FF8A4A"));
    private DateTime _now;

    public void Show(DateTime now) { _now = now; InvalidateVisual(); }

    public override void Render(DrawingContext g)
    {
        var r = Math.Min(Bounds.Width, Bounds.Height) / 2;
        var c = new Point(Bounds.Width / 2, Bounds.Height / 2);
        g.DrawEllipse(Rim, null, c, r, r);
        g.DrawEllipse(Face, null, c, r * 0.90, r * 0.90);
        Point At(double turn, double far) => c + new Vector(Math.Sin(turn * Math.Tau), -Math.Cos(turn * Math.Tau)) * far * r;
        for (var i = 0; i < 60; i++) g.DrawLine(new Pen(Gold, i % 5 == 0 ? r * 0.035 : r * 0.012, lineCap: PenLineCap.Round), At(i / 60.0, i % 5 == 0 ? 0.68 : 0.77), At(i / 60.0, 0.80));
        var beat = _now.Millisecond / 1000.0;
        var minute = _now.Minute + _now.Second / 60.0;
        g.DrawLine(new Pen(Gold, r * 0.065, lineCap: PenLineCap.Round), At((_now.Hour % 12 + minute / 60) / 12 + 0.5, 0.08), At((_now.Hour % 12 + minute / 60) / 12, 0.42));
        g.DrawLine(new Pen(Gold, r * 0.042, lineCap: PenLineCap.Round), At(minute / 60 + 0.5, 0.10), At(minute / 60, 0.64));
        var tick = (_now.Second + 0.35 * Math.Sin(beat * 60) * Math.Exp(-beat * 14)) / 60;
        g.DrawLine(new Pen(Red, r * 0.016, lineCap: PenLineCap.Round), At(tick + 0.5, 0.16), At(tick, 0.72));
        g.DrawEllipse(Rim, null, c, r * 0.06, r * 0.06);
    }
}
