using Path = Avalonia.Controls.Shapes.Path;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Gameview.Core;

namespace Gameview;

/// <summary>Hintergrund mit dem Bild des gewählten Spiels.</summary>
public sealed class Backdrop : Panel
{
    private readonly Skin _skin;
    private readonly Panel _art = new();
    private readonly DispatcherTimer _delay;
    private Game? _game, _shown;
    private string? _shownImage;

    public Backdrop(Skin skin)
    {
        _skin = skin;
        Background = Vertical((skin.BgTop, 0), (skin.BgBottom, 1));
        if (skin.Waves) Children.Add(Waves());
        // PS4- und Switch-Stil bleiben bewusst ruhig
        if (skin.Layout is HomeLayout.Rows or HomeLayout.Dashboard or HomeLayout.Spotlight)
        {
            _art.Opacity = skin.Layout == HomeLayout.Rows ? 0.6 : 1;
            Children.Add(_art);
            Children.Add(skin.Layout == HomeLayout.Spotlight
                ? new Panel { Background = Vertical((Fade(skin.BgBottom, 0.65), 0), (Fade(skin.BgBottom, 0.10), 0.35), (Fade(skin.BgBottom, 0.92), 1)) }
                : skin.Layout == HomeLayout.Dashboard
                ? new Panel { Background = Vertical((Fade(skin.BgBottom, 0.60), 0), (Fade(skin.BgBottom, 0.15), 0.25), (Fade(skin.BgBottom, 0.88), 0.8), (skin.BgBottom, 1)) }
                : new Panel { Background = Vertical((Fade(skin.BgBottom, 0.35), 0), (Fade(skin.BgBottom, 0.75), 0.35), (skin.BgBottom, 0.62)) });
        }
        // Beim schnellen Durchblättern nicht jedes Bild laden
        _delay = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(170) };
        _delay.Tick += (_, _) => { _delay.Stop(); Update(); };
    }

    private static Color Fade(Color c, double alpha) => new((byte)(alpha * 255), c.R, c.G, c.B);

    private static LinearGradientBrush Vertical(params (Color, double)[] stops)
    {
        var b = new LinearGradientBrush { StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative) };
        foreach (var (c, o) in stops) b.GradientStops.Add(new GradientStop(c, o));
        return b;
    }

    public void Show(Game? game)
    {
        if (_game != game)
        {
            if (_game is not null) _game.ArtChanged -= Reload;
            if (game is not null) game.ArtChanged += Reload;
            _game = game;
        }
        _delay.Stop();
        _delay.Start();
    }

    private void Reload() { _delay.Stop(); _delay.Start(); }

    public void Clear() { Show(null); _delay.Stop(); Update(); }

    private async void Update()
    {
        var game = _game;
        if (game == _shown && game?.HeroImage == _shownImage && _art.Children.Count > 0) return;
        (_shown, _shownImage) = (game, game?.HeroImage);
        Control? layer = null;
        if (game is not null)
        {
            var bitmap = game.HeroImage is { } hero ? await Images.Load(hero, 1920) : null;
            if (_game != game) return;
            if (bitmap is not null) layer = new Image { Source = bitmap, Stretch = Stretch.UniformToFill };
            else
            {
                var (a, b, _) = GameArt.Colors(game);
                layer = new Panel
                {
                    Background = new RadialGradientBrush
                    {
                        Center = new RelativePoint(0.75, 0.3, RelativeUnit.Relative), GradientOrigin = new RelativePoint(0.75, 0.3, RelativeUnit.Relative),
                        RadiusX = new RelativeScalar(0.9, RelativeUnit.Relative), RadiusY = new RelativeScalar(0.9, RelativeUnit.Relative),
                        GradientStops = { new GradientStop(a, 0), new GradientStop(b, 0.6), new GradientStop(_skin.BgBottom, 1) }
                    }
                };
            }
        }
        var old = _art.Children.ToList();
        if (layer is not null)
        {
            layer.Opacity = 0;
            layer.Transitions = [Ui.Number(OpacityProperty, 350)];
            _art.Children.Add(layer);
            Dispatcher.UIThread.Post(() => layer.Opacity = 1, DispatcherPriority.Background);
        }
        DispatcherTimer.RunOnce(() => _art.Children.RemoveAll(old), TimeSpan.FromMilliseconds(layer is null ? 0 : 400));
    }

    private static Control Waves()
    {
        var canvas = new Canvas { Width = 1920, Height = 1080 };
        for (var i = 0; i < 4; i++)
        {
            var y = 700 + i * 55;
            canvas.Children.Add(new Path
            {
                Data = Geometry.Parse(FormattableString.Invariant($"M0 {y} C480 {y - 190 + i * 35} 760 {y + 150} 1180 {y + 20} S1700 {y - 170 + i * 20} 1920 {y - 60} V1080 H0 Z")),
                Fill = Ui.Brush(Colors.White, 0.035), Stroke = Ui.Brush(Colors.White, 0.13), StrokeThickness = 1.5
            });
        }
        return new Viewbox { Stretch = Stretch.Fill, Child = canvas };
    }
}
