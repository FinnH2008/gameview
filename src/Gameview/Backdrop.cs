using Avalonia;
using Avalonia.Animation;
using Avalonia.Controls;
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
        if (skin.Layout == HomeLayout.Rows)
        {
            // Nur Tinte, die einen Hauch von der Farbe des gewählten Spiels annimmt
            Background = _ink = new SolidColorBrush(Blick.Ink) { Transitions = [new ColorTransition { Property = SolidColorBrush.ColorProperty, Duration = Ui.Span(700) }] };
            _delay = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
            _delay.Tick += (_, _) => { _delay.Stop(); Tint(); };
            return;
        }
        Background = Vertical((skin.BgTop, 0), (skin.BgBottom, 1));
        // PS4- und Switch-Stil bleiben bewusst ruhig
        if (skin.Layout is HomeLayout.Dashboard or HomeLayout.Spotlight)
        {
            Children.Add(_art);
            Children.Add(skin.Layout == HomeLayout.Spotlight
                ? new Panel { Background = Vertical((Fade(skin.BgBottom, 0.65), 0), (Fade(skin.BgBottom, 0.10), 0.35), (Fade(skin.BgBottom, 0.92), 1)) }
                : new Panel { Background = Vertical((Fade(skin.BgBottom, 0.60), 0), (Fade(skin.BgBottom, 0.15), 0.25), (Fade(skin.BgBottom, 0.88), 0.8), (skin.BgBottom, 1)) });
        }
        Children.Add(new Ambient(skin));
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

    public void Clear() { if (_ink is not null) return; Show(null); _delay.Stop(); Update(); }

    private readonly SolidColorBrush? _ink;

    private async void Tint()
    {
        if (_game is not { } game) return;
        var shot = (game.HeroImage ?? game.CoverImage) is { } source ? await Blick.Load(source, 640) : null;
        if (_game == game) _ink!.Color = Blick.Tinted((shot ?? Blick.Poster(game, 192, 124)).Tint);
    }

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
}
