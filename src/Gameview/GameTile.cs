using Avalonia;
using Avalonia.Animation;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using Gameview.Core;

namespace Gameview;

/// <summary>Spielebild. Ohne Bild wird ein Cover aus dem Titel gezeichnet.</summary>
public sealed class GameArt : Panel
{
    private readonly Game _game;
    private readonly int _decode;
    private readonly Image _image = new() { Stretch = Stretch.UniformToFill, Opacity = 0, Transitions = [Ui.Number(OpacityProperty, 250)] };
    private readonly bool _wide;
    private readonly double _shape;
    private bool _wanted, _filled, _named = true;
    /// <summary>Steht der Titel ohnehin daneben, bleibt das gemalte Cover ohne Schrift.</summary>
    public bool Named { init { _named = value; if (_filled) _label!.IsVisible = value; } }
    private Control? _label;
    private Panel? _shade;

    /// <param name="wide">Querformat mit dem Hintergrundbild und dem Titel darüber.</param>
    /// <param name="later">Erst malen, wenn das Bild zum ersten Mal gebraucht wird. Hunderte Kacheln auf einmal halten sonst die Oberfläche an.</param>
    public GameArt(Game game, double width, double height, int decode, bool wide = false, bool later = false)
    {
        _game = game;
        _decode = decode;
        _wide = wide;
        _shape = height / width;
        ClipToBounds = true;
        if (!later) Fill();
    }

    private void Fill()
    {
        if (_filled) return;
        _filled = true;
        var (game, wide) = (_game, _wide);
        var (a, b, c) = Colors(game);
        Background = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(1, 1, RelativeUnit.Relative),
            GradientStops = { new GradientStop(a, 0), new GradientStop(b, 1) }
        };
        // Spalten, die sich in Wellen öffnen. Jedes Spiel hat sein eigenes Muster.
        var random = new Random(Hash(game.Title));
        var shapes = new Canvas { Width = 100, Height = 100 };
        var (bars, wave, phase) = (8 + random.Next(6), 0.6 + random.NextDouble() * 1.2, random.NextDouble() * Math.Tau);
        for (var i = 0; i < bars * 2; i++)
        {
            var open = 0.5 + 0.44 * Math.Sin(i % bars / (double)bars * Math.Tau * wave + phase + (i < bars ? 0 : 1.9));
            var bar = new Rectangle { Width = 100.0 / bars * open, Height = 50, Fill = Ui.Brush(c, 0.10 + 0.30 * open) };
            Canvas.SetLeft(bar, (i % bars + (1 - open) / 2) * 100 / bars);
            Canvas.SetTop(bar, i < bars ? 0 : 50);
            shapes.Children.Add(bar);
        }
        Children.Add(new Viewbox { Stretch = Stretch.UniformToFill, Child = shapes });
        // Titel in fester Größe setzen und dann skalieren, damit er beim Wachsen der Kachel nicht neu umbricht
        var title = Ui.Text(game.Title, 23, Avalonia.Media.Colors.White, FontWeight.Bold);
        title.FontSize = 23; // gehört zum Bild und wächst mit der Kachel, nicht mit der Schrift
        title.TextWrapping = TextWrapping.Wrap;
        title.LineHeight = 26;
        title.MaxLines = 4;
        title.VerticalAlignment = VerticalAlignment.Bottom;
        title.Margin = new Thickness(13, 10);
        var label = _label = new Viewbox { Stretch = Stretch.Uniform, Child = new Border { Width = wide ? 330 : 190, Height = (wide ? 330 : 190) * _shape, Child = title }, IsVisible = _named };
        if (!wide)
        {
            // Etwas Schatten unter die Schrift, sonst verschwindet sie auf hellen Farben
            Children.Add(_shade = new Panel { Background = new LinearGradientBrush { StartPoint = new RelativePoint(0, 0.55, RelativeUnit.Relative), EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative), GradientStops = { new GradientStop(Avalonia.Media.Colors.Transparent, 0), new GradientStop(Color.Parse("#66000000"), 1) } } });
            Children.Add(label);
            Children.Add(_image);
            return;
        }
        Children.Add(_image);
        Children.Add(new Panel
        {
            Background = new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, 0.45, RelativeUnit.Relative), EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
                GradientStops = { new GradientStop(Avalonia.Media.Colors.Transparent, 0), new GradientStop(Color.Parse("#C0000000"), 1) }
            }
        });
        Children.Add(label);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e) { base.OnAttachedToVisualTree(e); _game.ArtChanged += Reload; }
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e) { base.OnDetachedFromVisualTree(e); _game.ArtChanged -= Reload; }
    private void Reload() { if (_wanted) { _wanted = false; Show(true); } }

    private static readonly LinearGradientBrush Dusk = new()
    {
        StartPoint = new RelativePoint(0, 0.3, RelativeUnit.Relative), EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
        GradientStops = { new GradientStop(Avalonia.Media.Colors.Transparent, 0), new GradientStop(Color.Parse("#A8000000"), 0.5), new GradientStop(Color.Parse("#D8000000"), 1) }
    };

    public static (Color, Color, Color) Colors(Game game)
    {
        var hue = Hash(game.Title) % 360;
        Color C(double h, double s, double l) => new HslColor(1, (h + 360) % 360, s, l).ToRgb();
        return (C(hue, 0.52, 0.42), C(hue + 38, 0.60, 0.20), C(hue - 30, 0.70, 0.68));
    }

    private static int Hash(string s) => (int)(s.Aggregate(2166136261u, (h, c) => (h ^ c) * 16777619u) & 0x7FFFFFFF);

    /// <summary>Lädt das Bild oder gibt es wieder frei. So bleiben auch große Bibliotheken sparsam.</summary>
    public async void Show(bool on)
    {
        if (_wanted == on) return;
        _wanted = on;
        if (!on) { _image.Source = null; _image.Opacity = 0; return; }
        Fill();
        // Fehlt das Cover, wird aus dem Hintergrundbild eins: Der Titel bleibt dann darüber stehen
        var borrowed = !_wide && _game.CoverImage is null && _game.HeroImage is not null;
        var bitmap = (_wide ? _game.HeroImage ?? _game.CoverImage : _game.CoverImage ?? _game.HeroImage) is { } cover ? await Images.Load(cover, borrowed ? _decode * 2 : _decode) : null;
        var icon = bitmap is null && _game.IconExe is { } exe ? await Images.Load("icon:" + exe, 256) : null;
        if (!_wanted || (bitmap ?? icon) is not { } image) return;
        if (!_wide && Children.IndexOf(_image) is var place && place != (borrowed && icon is null ? 1 : Children.Count - 1))
        {
            Children.Remove(_image);
            Children.Insert(borrowed && icon is null ? 1 : Children.Count, _image);
        }
        // Auf einem fremden Bild braucht die Schrift mehr Schatten als auf dem gemalten Cover
        if (borrowed && icon is null) _shade!.Background = Dusk;
        _image.Source = image;
        _image.Opacity = 1;
        if (icon is null)
        {
            _image.Stretch = Stretch.UniformToFill;
            _image.Width = _image.Height = double.NaN;
            _image.VerticalAlignment = VerticalAlignment.Stretch;
            _image.Margin = default;
            return;
        }
        _image.Stretch = Stretch.Uniform;
        _image.Width = _image.Height = 0.42 * Math.Min(Bounds.Width, Bounds.Height);
        _image.VerticalAlignment = VerticalAlignment.Top;
        _image.Margin = new Thickness(0, Bounds.Height * 0.14, 0, 0);
    }
}

public sealed class GameTile : NavItem
{
    public Game? Game { get; }
    public GameArt? Art { get; }
    private readonly Skin _skin;
    private readonly bool _grow;

    /// <param name="grow">Kachel zoomt beim Anwählen. Reihen mit wachsenden Kacheln (Shelf) regeln die Größe selbst.</param>
    public GameTile(Skin skin, Game? game, double width, double height, bool grow, Control? content = null, bool wide = false, double? radius = null, bool later = false)
    {
        _skin = skin;
        _grow = grow;
        Game = game;
        Width = width;
        Height = height;
        var ring = skin.Layout == HomeLayout.Center ? 5 : 4;
        BorderThickness = new Thickness(ring);
        Padding = new Thickness(ring);
        var r = radius ?? skin.Radius;
        CornerRadius = new CornerRadius(r + ring * 2);
        Art = game is null ? null : new GameArt(game, width, height, wide ? 480 : height > width ? 300 : 420, wide, later);
        var inner = new Panel { Children = { (Control?)Art ?? content! } };
        if (game?.Favorite == true)
            inner.Children.Add(new Border
            {
                Width = 34, Height = 34, CornerRadius = new CornerRadius(17), Background = Ui.Brush(Avalonia.Media.Colors.Black, 0.6), Margin = new Thickness(10),
                Child = Ui.Icon("heart", 18, Avalonia.Media.Colors.White, true)
            }.At(HorizontalAlignment.Right, VerticalAlignment.Top, new Thickness(9)));
        Child = new Border { CornerRadius = new CornerRadius(r), ClipToBounds = true, Background = Ui.Brush(skin.Panel), Child = inner };
        Transitions = [Ui.Move(), Ui.Number(WidthProperty), Ui.Number(HeightProperty)];
        RenderTransform = Ui.Scale(1);
        Look = OnLook;
    }

    private void OnLook(bool on)
    {
        BorderBrush = on ? Ui.Brush(_skin.Ring) : Brushes.Transparent;
        ZIndex = on ? 1 : 0;
        if (_grow) RenderTransform = Ui.Scale(on ? 1.06 : 1);
    }
}

/// <summary>Waagerechte Reihe. Die gewählte Kachel steht immer links, die Reihe gleitet darunter hinweg.</summary>
public sealed class Shelf : Panel, IShelf
{
    private readonly StackPanel _strip;
    private readonly List<NavItem> _items = [];
    private readonly double _small, _big, _aspect, _gap;
    private readonly bool _center;
    public NavItem? Selected { get; private set; }
    /// <summary>Linke Kante der gewählten Kachel, gemessen ab dem Anfang der Reihe.</summary>
    public double SelectedX { get; private set; }

    /// <param name="center">Ganze Reihe einrücken statt anschlagen lassen, wenn sie auf den Schirm passt.</param>
    public Shelf(double small, double big, double aspect, double gap, VerticalAlignment align, bool center = false)
    {
        (_small, _big, _aspect, _gap, _center) = (small, big, aspect, gap, center);
        Height = big * aspect;
        _strip = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = gap, HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = align, RenderTransform = Ui.Translate(0), Transitions = [Ui.Move(240)]
        };
        Children.Add(_strip);
        Background = Brushes.Transparent;
        PointerWheelChanged += (_, e) =>
        {
            if (Selected is null || Neighbor(Selected, e.Delta.Y < 0 ? 1 : -1) is not { } next) return;
            Scrolled?.Invoke(next);
            e.Handled = true;
        };
    }

    public event Action<NavItem>? Scrolled;

    protected override Size MeasureOverride(Size available)
    {
        _strip.Measure(new Size(double.PositiveInfinity, available.Height));
        return new Size(0, Height);
    }

    protected override Size ArrangeOverride(Size final)
    {
        _strip.Arrange(new Rect(0, 0, Math.Max(final.Width, _strip.DesiredSize.Width), final.Height));
        return final;
    }

    public void Add(NavItem item)
    {
        item.Shelf = this;
        item.VerticalAlignment = _strip.VerticalAlignment;
        _items.Add(item);
        _strip.Children.Add(item);
        Resize(item, Selected is null);
        Selected ??= item;
        Activate();
    }

    public NavItem? Neighbor(NavItem item, int step)
    {
        var i = _items.IndexOf(item) + step;
        return i >= 0 && i < _items.Count ? _items[i] : null;
    }

    private void Resize(NavItem item, bool big)
    {
        // Nicht item.Width zurücklesen: während der Animation steht dort noch ein Zwischenwert
        var width = big ? _big : _small;
        item.Width = width;
        item.Height = width * _aspect;
    }

    public void Select(NavItem item)
    {
        if (Selected != item)
        {
            if (Selected is not null) Resize(Selected, false);
            Selected = item;
            Resize(item, true);
        }
        var index = _items.IndexOf(item);
        var pitch = _small + _gap;
        var total = _items.Count * pitch + _big - _small;
        // Mittige Reihen (Switch) erst verschieben, wenn die Kachel sonst aus dem Bild liefe
        var offset = !_center ? index * pitch : Math.Max(0, Math.Min((index - 2) * pitch, total - Bounds.Width));
        SelectedX = index * pitch - offset;
        _strip.RenderTransform = Ui.Translate(-offset);
        item.SetFocused(true); // erst jetzt, weil Beschriftungen SelectedX brauchen
        Activate();
    }

    private void Activate()
    {
        var at = Selected is null ? 0 : _items.IndexOf(Selected);
        for (var i = 0; i < _items.Count; i++) (_items[i] as GameTile)?.Art?.Show(i >= at - 4 && i <= at + 14);
    }
}
