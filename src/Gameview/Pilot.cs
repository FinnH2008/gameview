using System.Diagnostics;
using Path = Avalonia.Controls.Shapes.Path;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Gameview.Core.Host;

namespace Gameview;

/// <summary>
/// Der Controller außerhalb von Gameview: Maus, eigener Zeiger und Bildschirmtastatur, solange ein Launcher oder der Desktop vorne ist.
/// In einem Spiel hält er sich heraus, dort gehört der Controller dem Spiel.
/// </summary>
internal sealed class Pilot : IDisposable
{
    private readonly PadMouse _mouse;
    private readonly IPointer _pointer;
    private readonly Func<Skin> _skin;
    private readonly Func<GlyphSet> _glyphs;
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private double _last, _looked = -1, _legendUntil;
    private bool _elsewhere;
    private PointerHalo? _halo;
    private Floating? _legend, _board;
    private TypeBoard? _keys;

    public Pilot(IPointer pointer, Func<Skin> skin, Func<GlyphSet> glyphs) => (_pointer, _mouse, _skin, _glyphs) = (pointer, new PadMouse(pointer), skin, glyphs);

    public bool On => _mouse.On;
    public bool Typing => _keys is not null;
    /// <summary>Vom Schnellmenü aus auch im laufenden Spiel, etwa für ein Startfenster des Spiels.</summary>
    public bool Forced { get; set; }

    /// <summary>Wann der Controller die Maus sein soll.</summary>
    /// <param name="sofa">Gameview wurde zuletzt mit dem Controller bedient. Wer an Maus und Tastatur sitzt, braucht das nicht.</param>
    /// <param name="fullscreen">Ein fremdes Programm füllt den Schirm.</param>
    internal static bool Wanted(bool enabled, bool gameviewInFront, bool sofa, SessionPhase phase, bool forced, bool fullscreen) =>
        enabled && !gameviewInFront && (forced || sofa && phase != SessionPhase.Running && !fullscreen);

    /// <summary>Bei jedem Abfragen des Controllers.</summary>
    public void Tick(bool enabled, bool gameviewInFront, bool sofa, SessionPhase phase, PadFeel? feel, IReadOnlySet<PadAction> held)
    {
        var now = _clock.Elapsed.TotalSeconds;
        var dt = now - _last;
        _last = now;
        // Nach dem Fenster vorne muss man nicht bei jedem Bild sehen
        if (!gameviewInFront && sofa && now > _looked + 0.4) (_looked, _elsewhere) = (now, WindowsTools.FullscreenApp());
        if (feel is not { } f || !Wanted(enabled, gameviewInFront, sofa, phase, Forced, _elsewhere)) { Stop(); return; }
        if (!_mouse.On) Start(held, f);
        if (_keys is not null) return;
        var area = _halo?.Screen ?? new PixelRect(0, 0, 1920, 1080);
        _mouse.Step(f, held, dt, area.Height / 1080.0);
        _halo?.Follow(held.Contains(PadAction.Confirm) || held.Contains(PadAction.NextFilter) || f.TouchClick);
        if (_legend is not null && now > _legendUntil) { _legend.Close(); _legend = null; }
    }

    private void Start(IReadOnlySet<PadAction> held, PadFeel feel)
    {
        _mouse.Start(held, feel);
        if (!WindowsPointer.Available) return;
        // Der Zeiger soll da sein, wo es etwas anzuklicken gibt
        if (WindowsTools.FrontArea is { W: > 0, H: > 0 } r)
        {
            var (x, y) = WindowsPointer.Where;
            if (x < r.X || y < r.Y || x >= r.X + r.W || y >= r.Y + r.H) WindowsPointer.Put(r.X + r.W / 2, r.Y + r.H / 2);
        }
        _halo = new PointerHalo(_skin());
        _halo.Show();
        _halo.Follow(false);
        Explain();
    }

    /// <summary>Welche Taste was macht. Steht ein paar Sekunden unten im Bild.</summary>
    private void Explain()
    {
        _legend?.Close();
        _legend = new Floating(Legend(_skin(), _glyphs()), _halo!.Screen, 0.075, false);
        _legend.Show();
        _legendUntil = _clock.Elapsed.TotalSeconds + 7;
    }

    internal static Control Legend(Skin skin, GlyphSet set)
    {
        Control Word(string text) => Ui.Text(text, 23, skin.Text, FontWeight.Medium);
        var row = Ui.Row(12, Ui.Icon("pad", 32, skin.Text), Word(T("Linker Stick: Maus")).With(c => c.Margin = new Thickness(4, 0, 22, 0)));
        foreach (var (action, text) in new[] { (PadAction.Confirm, T("Klicken")), (PadAction.Favorite, T("Rechtsklick")), (PadAction.Menu, T("Schreiben")), (PadAction.Home, T("Zurück zu Gameview")) })
        {
            row.Children.Add(action == PadAction.Home ? Ui.Icon("home", 30, skin.Text) : Ui.Glyph(action, set == GlyphSet.Keyboard ? skin.Glyphs : set, skin));
            row.Children.Add(Word(text).With(c => c.Margin = new Thickness(0, 0, 22, 0)));
        }
        return Plate(skin, row, new Thickness(34, 0, 14, 0)).With(p => p.Height = 78);
    }

    /// <summary>Fläche im Stil des Skins, deckend genug für jeden Hintergrund.</summary>
    internal static Border Plate(Skin skin, Control child, Thickness padding)
    {
        var plate = new Border { Child = child, Padding = padding, HorizontalAlignment = HorizontalAlignment.Center, BoxShadow = BoxShadows.Parse("0 10 40 0 #90000000") };
        switch (skin.Id)
        {
            case "xbox":
                (plate.Background, plate.CornerRadius, plate.BorderBrush, plate.BorderThickness) = (Ui.Brush(Color.Parse("#1D231F"), 0.97), new CornerRadius(8), Ui.Brush(skin.Accent), new Thickness(0, 0, 0, 5));
                break;
            case "ps5":
                (plate.Background, plate.CornerRadius, plate.BorderBrush, plate.BorderThickness) = (Decor.Fade(Color.Parse("#F82E3548"), Color.Parse("#F8171B28"), 0.5), new CornerRadius(39), Ui.Brush(Colors.White, 0.2), new Thickness(1.5));
                break;
            case "ps4":
                (plate.Background, plate.BorderBrush, plate.BorderThickness) = (Decor.Fade(Color.Parse("#F80A2F6B"), Color.Parse("#F8051C46")), Ui.Brush(Colors.White, 0.6), new Thickness(0, 1.5, 0, 1.5));
                break;
            case "switch":
                (plate.Background, plate.CornerRadius, plate.BorderBrush, plate.BorderThickness) = (Ui.Brush(Color.Parse("#EBEBEB")), new CornerRadius(8), Ui.Brush(Colors.Black, 0.14), new Thickness(1.5));
                break;
            default:
                (plate.Background, plate.CornerRadius, plate.BorderBrush, plate.BorderThickness) = (Decor.Fade(Color.Parse("#F84E8A78"), Color.Parse("#F8173A31")), new CornerRadius(22), Ui.Brush(Color.Parse("#E0AC66")), new Thickness(3));
                break;
        }
        return plate;
    }

    /// <returns>true, wenn die Taste hier verbraucht wurde.</returns>
    public bool Handle(PadAction action)
    {
        if (!_mouse.On) return false;
        if (_keys is not null) { _keys.Handle(action); return true; }
        if (action != PadAction.Menu || !WindowsPointer.Available) return false;
        OpenKeys();
        return true;
    }

    private void OpenKeys()
    {
        _legend?.Close();
        _legend = null;
        var screen = _halo?.Screen ?? new PixelRect(0, 0, 1920, 1080);
        // Das Feld, in das man schreiben will, hat man gerade angeklickt. Die Tastatur nimmt die andere Hälfte
        var top = WindowsPointer.Where.Y > screen.Y + screen.Height * 0.52;
        _keys = new TypeBoard(_skin(), _glyphs(), _pointer);
        _keys.Closed += CloseKeys;
        _board = new Floating(_keys, screen, 0.02, top);
        _board.Show();
        _keys.Begin();
    }

    private void CloseKeys()
    {
        _board?.Close();
        (_board, _keys) = (null, null);
    }

    public void Stop()
    {
        if (!_mouse.On) return;
        _mouse.Stop();
        CloseKeys();
        _halo?.Close();
        _legend?.Close();
        (_halo, _legend) = (null, null);
    }

    public void Dispose() => Stop();
}

/// <summary>Schwebende Fläche über allen Fenstern, so groß wie auf Gameviews 1080p-Bühne. Nimmt keinen Fokus weg, sonst käme der Text im falschen Fenster an.</summary>
internal class Floating : Window
{
    /// <param name="gap">Abstand zum Rand als Anteil der Bildhöhe.</param>
    public Floating(Control content, PixelRect screen, double gap, bool top)
    {
        (Title, ShowInTaskbar, ShowActivated, Topmost, CanResize) = ("Gameview Controller", false, false, true, false);
        WindowDecorations = WindowDecorations.None;
        SizeToContent = SizeToContent.WidthAndHeight;
        TransparencyLevelHint = [WindowTransparencyLevel.Transparent];
        Background = Brushes.Transparent;
        Focusable = false;
        var scale = new ScaleTransform(1, 1);
        Content = new LayoutTransformControl { LayoutTransform = scale, Child = new Border { Padding = new Thickness(40), Child = content } };
        void Place()
        {
            scale.ScaleX = scale.ScaleY = Math.Min(screen.Width / 1920.0, screen.Height / 1080.0) / RenderScaling;
            UpdateLayout();
            var size = PixelSize.FromSize(Bounds.Size, RenderScaling);
            var edge = (int)(screen.Height * gap);
            Position = new PixelPoint(screen.X + (screen.Width - size.Width) / 2, top ? screen.Y + edge : screen.Bottom - size.Height - edge);
        }
        Position = screen.TopLeft;
        Opened += (_, _) => { Hud.Float(this); Place(); };
        SizeChanged += (_, _) => Place();
    }
}

/// <summary>Leuchtender Ring um den Mauszeiger. Ohne angeschlossene Maus zeigt Windows keinen Zeiger, dann ist er der Zeiger.</summary>
internal sealed class PointerHalo : Window
{
    private const double Side = 120;
    private readonly Ellipse _ring;
    private readonly Path _arrow;
    private bool _pressed;
    private int _checked;

    public PointerHalo(Skin skin)
    {
        (Title, ShowInTaskbar, ShowActivated, Topmost, CanResize) = (T("Gameview Zeiger"), false, false, true, false);
        WindowDecorations = WindowDecorations.None;
        (Width, Height) = (Side, Side);
        TransparencyLevelHint = [WindowTransparencyLevel.Transparent];
        Background = Brushes.Transparent;
        Focusable = false;
        var color = Tint(skin);
        _ring = new Ellipse
        {
            Width = 58, Height = 58, Stroke = Ui.Brush(color), StrokeThickness = 5, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            Fill = Ui.Brush(color, 0.14), RenderTransform = Ui.Scale(1), Transitions = [Ui.Move(120)]
        };
        // Dunkler Rand darunter, damit der Ring auch auf Weiß zu sehen ist
        var shade = new Ellipse { Width = 64, Height = 64, Stroke = Ui.Brush(Colors.Black, 0.55), StrokeThickness = 9, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        _arrow = new Path
        {
            Data = Geometry.Parse("M0 0 L0 27 L7 21 L11.5 31.5 L16 29.5 L11.5 19.5 L20 19 Z"), Fill = Brushes.White, Stroke = Brushes.Black, StrokeThickness = 2, StrokeJoin = PenLineJoin.Round,
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(Side / 2, Side / 2, 0, 0), IsVisible = false
        };
        Content = new Panel { Children = { shade, _ring, _arrow } };
        Opened += (_, _) => Hud.Float(this);
    }

    internal static Color Tint(Skin skin) => skin.Id switch { "xbox" => Color.Parse("#3DDC50"), "ps5" => Colors.White, "ps4" => Color.Parse("#4FB3FF"), "switch" => Color.Parse("#E60012"), _ => Color.Parse("#FFB454") };

    /// <summary>Bildschirm, auf dem der Zeiger gerade ist.</summary>
    public PixelRect Screen { get; private set; } = new(0, 0, 1920, 1080);

    public void Follow(bool pressed)
    {
        var (x, y) = WindowsPointer.Where;
        var at = new PixelPoint(x, y);
        if (!Screen.Contains(at) || _checked == 0) Screen = (Screens.ScreenFromPoint(at) ?? Screens.Primary)?.Bounds ?? Screen;
        if (_checked++ % 60 == 0) _arrow.IsVisible = !WindowsPointer.Visible;
        var half = (int)(Side / 2 * RenderScaling);
        Position = new PixelPoint(x - half, y - half);
        if (_pressed == pressed) return;
        _pressed = pressed;
        _ring.RenderTransform = Ui.Scale(pressed ? 0.7 : 1);
    }
}
