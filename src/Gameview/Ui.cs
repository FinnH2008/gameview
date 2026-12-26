using Path = Avalonia.Controls.Shapes.Path;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Transformation;

namespace Gameview;

/// <summary>Kleine Bausteine. Alle Maße beziehen sich auf eine 1920×1080-Fläche.</summary>
public static class Ui
{
    public static SolidColorBrush Brush(Color c, double opacity = 1) => new(c, opacity);

    /// <summary>Kaum Bewegung: Dinge sind sofort da, wo sie hingehören, und nichts blitzt.</summary>
    public static bool Calm { get; set; }
    /// <summary>Größere Schrift.</summary>
    public static bool Large { get; set; }

    /// <summary>Kleines wächst am meisten, Überschriften ab 36 bleiben. So passt alles in die gewohnten Flächen.</summary>
    public static double Size(double text) => Large ? text + Math.Clamp((36 - text) * 0.32, 0, 5) : text;

    /// <summary>Dauer einer Bewegung.</summary>
    public static TimeSpan Span(double ms) => TimeSpan.FromMilliseconds(Calm ? 1 : ms);

    /// <summary>Text, der wieder klein wird, wenn er vergrößert nicht mehr ganz zu sehen wäre.</summary>
    private sealed class Words(double normal) : TextBlock
    {
        private readonly double _large = Size(normal);
        protected override Type StyleKeyOverride => typeof(TextBlock);

        protected override Size MeasureOverride(Size available)
        {
            var size = base.MeasureOverride(available);
            if (_large == normal || FontSize != _large || !TextLayout.TextLines.Any(l => l.HasCollapsed)) return size;
            FontSize = normal;
            return base.MeasureOverride(available);
        }

        protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
        {
            if (change.Property == TextProperty && _large != normal && FontSize == normal) FontSize = _large; // neuer Text, neuer Versuch
            base.OnPropertyChanged(change);
        }
    }

    public static TextBlock Text(string text, double size, Color color, FontWeight weight = FontWeight.Normal, double maxWidth = double.PositiveInfinity) => new Words(size)
    {
        Text = text, FontSize = Size(size), Foreground = Brush(color), FontWeight = weight, MaxWidth = maxWidth,
        TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center
    };

    public static StackPanel Row(double spacing, params Control[] children) => Stack(Orientation.Horizontal, spacing, children);
    public static StackPanel Column(double spacing, params Control[] children) => Stack(Orientation.Vertical, spacing, children);

    private static StackPanel Stack(Orientation o, double spacing, Control[] children)
    {
        var p = new StackPanel { Orientation = o, Spacing = spacing };
        p.Children.AddRange(children);
        return p;
    }

    public static T At<T>(this T c, HorizontalAlignment h, VerticalAlignment v, Thickness margin = default) where T : Control
    {
        c.HorizontalAlignment = h; c.VerticalAlignment = v; c.Margin = margin;
        return c;
    }

    public static ITransition Move(double ms = 180) => new TransformOperationsTransition
    { Property = Visual.RenderTransformProperty, Duration = Span(ms), Easing = new CubicEaseOut() };

    public static ITransition Number(AvaloniaProperty<double> property, double ms = 180) => new DoubleTransition
    { Property = property, Duration = Calm && property == Visual.OpacityProperty ? TimeSpan.FromMilliseconds(Math.Min(ms, 120)) : Span(ms), Easing = new CubicEaseOut() };

    public static TransformOperations Scale(double s) => TransformOperations.Parse(FormattableString.Invariant($"scale({s})"));
    public static TransformOperations Translate(double x) => TransformOperations.Parse(FormattableString.Invariant($"translateX({x}px)"));

    // Strichsymbole auf 24×24
    private static readonly Dictionary<string, string> Icons = new()
    {
        ["pointer"] = "M5 3 V18.5 L9.2 15 L12 21 L14.6 19.8 L11.9 14 L17.2 13.4 Z",
        ["wifi"] = "M2.5 9 A13.5 13.5 0 0 1 21.5 9 M5.6 12.4 A9 9 0 0 1 18.4 12.4 M8.7 15.7 A4.6 4.6 0 0 1 15.3 15.7 M12 19.4 H12.01",
        ["bluetooth"] = "M7 7.5 L17 16.5 L12 21 V3 L17 7.5 L7 16.5",
        ["keyboard"] = "M2.5 6.5 H21.5 V17.5 H2.5 Z M6 10 H6.01 M10 10 H10.01 M14 10 H14.01 M18 10 H18.01 M7.5 14 H16.5",
        ["phone"] = "M7 3 H17 V21 H7 Z M11 18 H13",
        ["screen"] = "M3 5 H21 V16.5 H3 Z M12 16.5 V20 M8 20 H16",
        ["home"] = "M3 11 L12 3 L21 11 M5.5 9.5 V20 H18.5 V9.5",
        ["library"] = "M4 4 H8.5 V20 H4 Z M10.5 4 H15 V20 H10.5 Z M17 5 L20.5 4.3 L22 19 L18.6 19.7 Z",
        ["gauge"] = "M4 18 A9 9 0 1 1 20 18 M12 14 L16 8.5",
        ["settings"] = "M4 7 H13 M17 7 H20 M15 4.8 A2.2 2.2 0 1 0 15 9.2 A2.2 2.2 0 1 0 15 4.8 M4 17 H7 M11 17 H20 M9 14.8 A2.2 2.2 0 1 0 9 19.2 A2.2 2.2 0 1 0 9 14.8",
        ["power"] = "M12 3 V11 M7 6.2 A8 8 0 1 0 17 6.2",
        ["search"] = "M10.5 4 A6.5 6.5 0 1 0 10.5 17 A6.5 6.5 0 1 0 10.5 4 M15.5 15.5 L20.5 20.5",
        ["more"] = "M5 12 H5.01 M12 12 H12.01 M19 12 H19.01",
        ["play"] = "M7 4 L20 12 L7 20 Z",
        ["heart"] = "M12 20 C2 13 3.5 5 8 5 C10.2 5 11.5 6.5 12 8 C12.5 6.5 13.8 5 16 5 C20.5 5 22 13 12 20 Z",
        ["check"] = "M5 12.5 L10 17.5 L19.5 7",
        ["plus"] = "M12 5 V19 M5 12 H19",
        ["volume"] = "M4 9.5 V14.5 H7.5 L12 18.5 V5.5 L7.5 9.5 Z M15 9 A4 4 0 0 1 15 15 M17.5 6.5 A8 8 0 0 1 17.5 17.5",
        ["quieter"] = "M4 9.5 V14.5 H7.5 L12 18.5 V5.5 L7.5 9.5 Z M15.5 12 H20.5",
        ["mute"] = "M4 9.5 V14.5 H7.5 L12 18.5 V5.5 L7.5 9.5 Z M15.5 9.5 L20.5 14.5 M20.5 9.5 L15.5 14.5",
        ["image"] = "M4 5 H20 V19 H4 Z M4 16 L9 11 L13 15 L15.5 12.5 L20 17 M15 8.6 A0.8 0.8 0 1 0 15.01 8.6",
        ["folder"] = "M3.5 6 H9.5 L11.5 8.5 H20.5 V18.5 H3.5 Z",
        ["friends"] = "M9 4.5 A3.5 3.5 0 1 0 9 11.5 A3.5 3.5 0 1 0 9 4.5 M2.5 19.5 C2.5 15.5 5.5 14 9 14 C12.5 14 15.5 15.5 15.5 19.5 M16 5 A3.2 3.2 0 0 1 16 11 M18 14.3 C20.3 15 21.5 16.7 21.5 19.5",
        ["music"] = "M9 17.5 V5 L19.5 3 V15.5 M6.5 15 A2.5 2.5 0 1 0 6.5 20 A2.5 2.5 0 1 0 6.5 15 M17 13 A2.5 2.5 0 1 0 17 18 A2.5 2.5 0 1 0 17 13",
        ["trophy"] = "M7 4 H17 V9.5 A5 5 0 0 1 7 9.5 Z M7 5.5 H3.5 C3.5 9 5 10.5 7.4 10.8 M17 5.5 H20.5 C20.5 9 19 10.5 16.6 10.8 M12 14.5 V18 M8 20 H16",
        ["camera"] = "M3.5 7.5 H7.5 L9.3 5 H14.7 L16.5 7.5 H20.5 V18.5 H3.5 Z M12 9.5 A3.4 3.4 0 1 0 12 16.3 A3.4 3.4 0 1 0 12 9.5",
        ["record"] = "M12 4 A8 8 0 1 0 12 20 A8 8 0 1 0 12 4 M12 10.5 A1.5 1.5 0 1 0 12 13.5 A1.5 1.5 0 1 0 12 10.5",
        ["stop"] = "M6.5 6.5 H17.5 V17.5 H6.5 Z",
        ["headphones"] = "M4 15 V12 A8 8 0 0 1 20 12 V15 M4 14 H7.5 V20 H4 Z M16.5 14 H20 V20 H16.5 Z",
        ["lock"] = "M6 11 H18 V20 H6 Z M8.5 11 V8 A3.5 3.5 0 0 1 15.5 8 V11",
        ["globe"] = "M12 3.5 A8.5 8.5 0 1 0 12 20.5 A8.5 8.5 0 1 0 12 3.5 M3.5 12 H20.5 M12 3.5 C8 8 8 16 12 20.5 M12 3.5 C16 8 16 16 12 20.5",
        ["star"] = "M12 3.5 L14.6 9.2 L20.8 9.9 L16.2 14.1 L17.5 20.2 L12 17.1 L6.5 20.2 L7.8 14.1 L3.2 9.9 L9.4 9.2 Z",
        ["sleep"] = "M4 6 H11 L4 14 H11 M13.5 11 H19.5 L13.5 18.5 H19.5",
        ["again"] = "M19 12 A7 7 0 1 1 16.6 6.7 M17 2.8 V7.2 H12.6",
        ["back"] = "M20 6 H9.5 L4 12 L9.5 18 H20 Z M12 9.5 L17 14.5 M17 9.5 L12 14.5",
        ["space"] = "M4 10 V15 H20 V10",
        ["close"] = "M6 6 L18 18 M18 6 L6 18",
        ["moon"] = "M19.5 14.5 A8 8 0 1 1 9.5 4.5 A6.5 6.5 0 0 0 19.5 14.5 Z",
        ["trash"] = "M5 7 H19 M9.5 7 V4.5 H14.5 V7 M7 7 L8 20 H16 L17 7",
        ["left"] = "M14.5 5.5 L8 12 L14.5 18.5",
        ["right"] = "M9.5 5.5 L16 12 L9.5 18.5",
        ["download"] = "M12 4 V14.5 M7.5 10.5 L12 15 L16.5 10.5 M5 19.5 H19",
        ["info"] = "M12 3.5 A8.5 8.5 0 1 0 12 20.5 A8.5 8.5 0 1 0 12 3.5 M12 11 V16 M12 7.8 V7.9",
        ["pad"] = "M7.5 7 H16.5 C20 7 21.5 12 21.5 15.5 C21.5 18.5 18.5 18.5 16.5 15 H7.5 C5.5 18.5 2.5 18.5 2.5 15.5 C2.5 12 4 7 7.5 7 Z M8 9.5 V12.5 M6.5 11 H9.5 M15.5 11 H15.6",
        ["bolt"] = "M13 3 L5 13.5 H11 L10 21 L19 10 H12.5 Z",
        ["copy"] = "M8.5 8.5 H19.5 V19.5 H8.5 Z M5 15.5 H4.5 V4.5 H15.5 V5",
        ["grid"] = "M4 4 H10 V10 H4 Z M14 4 H20 V10 H14 Z M4 14 H10 V20 H4 Z M14 14 H20 V20 H14 Z"
    };

    public static Control Icon(string name, double size, Color color, bool filled = false) => new Viewbox
    {
        Width = size, Height = size, VerticalAlignment = VerticalAlignment.Center,
        Child = new Canvas
        {
            Width = 24, Height = 24,
            Children =
            {
                new Path
                {
                    Data = Geometry.Parse(Icons[name]), Stroke = Brush(color), StrokeThickness = name == "more" ? 3.4 : 2,
                    StrokeLineCap = PenLineCap.Round, StrokeJoin = PenLineJoin.Round, Fill = filled ? Brush(color) : null
                }
            }
        }
    };

    public static NavItem Button(Skin skin, string label, Action confirm, string? icon = null, bool primary = false, string key = "", string group = "page")
    {
        var item = new NavItem
        {
            Key = key.Length > 0 ? key : label, Group = group, Confirm = confirm, CornerRadius = new CornerRadius(Math.Min(skin.Radius + 4, 30)),
            BorderThickness = new Thickness(3), Padding = new Thickness(30, 13), HorizontalAlignment = HorizontalAlignment.Left
        };
        item.Look = on =>
        {
            var solid = primary || on;
            var fg = solid ? skin.OnAccent : skin.Text;
            item.Background = solid ? Brush(skin.Accent) : Brush(skin.Panel);
            item.BorderBrush = on ? Brush(skin.Ring) : Brushes.Transparent;
            item.BoxShadow = on ? BoxShadows.Parse("0 6 24 0 #50000000") : default;
            var text = Text(label, 25, fg, FontWeight.SemiBold);
            item.Child = icon is null ? text : Row(14, Icon(icon, 24, fg, icon == "play"), text);
        };
        item.Look(false);
        return item;
    }

    /// <summary>Zeile mit Beschreibung und Wert oder Schalter. Im Xbox-Stil eine Kachel.</summary>
    public static NavItem Setting(Skin skin, string label, string description, Func<object> value, Action confirm, string group = "page")
    {
        var item = new NavItem { Key = label, Group = group };
        item.Look = on => Style.Setting(skin, item, label, description, value(), on);
        item.Confirm = () => { confirm(); item.Look(item.Focused); };
        item.Look(false);
        return item;
    }

    /// <summary>Aufdruck der kleinen Tasten in der Mitte: Create und Options, Ansicht und Menü.</summary>
    private static string? Symbol(PadAction action, GlyphSet set) => (set, action) switch
    {
        (GlyphSet.PlayStation, PadAction.Search) => "M12 17 V7 M6 16 L3.5 8 M18 16 L20.5 8",
        (GlyphSet.PlayStation, PadAction.System) => "M5 7 H19 M5 12 H19 M5 17 H19",
        (GlyphSet.Xbox, PadAction.Search) => "M4 5 H15 V14 H4 Z M9 14 V19 H20 V10 H15",
        (GlyphSet.Xbox, PadAction.System) => "M5 7 H19 M5 12 H19 M5 17 H19",
        _ => null
    };

    /// <summary>Name der Taste auf dem jeweiligen Gerät.</summary>
    internal static string GlyphText(PadAction action, GlyphSet set) => set switch
    {
        GlyphSet.Keyboard => action switch
        {
            PadAction.Confirm => "Enter", PadAction.Back => "Esc", PadAction.Favorite => "F", PadAction.Menu => "M", PadAction.PrevTab => "Q", PadAction.NextTab => "E",
            PadAction.PrevFilter => "1", PadAction.NextFilter => "2", PadAction.Search => T("Strg+F"), _ => "P"
        },
        GlyphSet.PlayStation or GlyphSet.Ps4 => action switch
        {
            PadAction.Confirm => "✕", PadAction.Back => "○", PadAction.Favorite => "□", PadAction.Menu => "△", PadAction.PrevTab => "L1", PadAction.NextTab => "R1",
            PadAction.PrevFilter => "L2", PadAction.NextFilter => "R2", PadAction.Search => set == GlyphSet.Ps4 ? "SHARE" : "Create", _ => set == GlyphSet.Ps4 ? "OPTIONS" : "Options"
        },
        GlyphSet.Switch => action switch
        {
            PadAction.Confirm => "A", PadAction.Back => "B", PadAction.Favorite => "Y", PadAction.Menu => "X", PadAction.PrevTab => "L", PadAction.NextTab => "R",
            PadAction.PrevFilter => "ZL", PadAction.NextFilter => "ZR", PadAction.Search => "−", _ => "+"
        },
        _ => action switch
        {
            PadAction.Confirm => "A", PadAction.Back => "B", PadAction.Favorite => "X", PadAction.Menu => "Y", PadAction.PrevTab => "LB", PadAction.NextTab => "RB",
            PadAction.PrevFilter => "LT", PadAction.NextFilter => "RT", PadAction.Search => set == GlyphSet.Xbox360 ? "BACK" : T("Ansicht"), _ => set == GlyphSet.Xbox360 ? "START" : T("Menü")
        }
    };

    /// <summary>Taste als Zeichen, passend zum benutzten Controller.</summary>
    public static Control Glyph(PadAction action, GlyphSet set, Skin skin)
    {
        var fg = skin.Text;
        if ((set is GlyphSet.PlayStation or GlyphSet.Ps4) && action is (PadAction.Confirm or PadAction.Back or PadAction.Favorite or PadAction.Menu))
        {
            var (data, color) = action switch
            {
                // Auf der DualSense sind die Zeichen einfarbig
                PadAction.Confirm => ("M8 8 L16 16 M16 8 L8 16", "#7FA8F0"),
                PadAction.Back => ("M12 7 A5 5 0 1 0 12 17 A5 5 0 1 0 12 7", "#F0716F"),
                PadAction.Favorite => ("M7.5 7.5 H16.5 V16.5 H7.5 Z", "#E58CC4"),
                _ => ("M12 6.8 L17 15.6 H7 Z", "#5CCBA8")
            };
            return new Viewbox
            {
                Width = 36, Height = 36, Child = new Canvas
                {
                    Width = 24, Height = 24, Children =
                    {
                        new Ellipse { Width = 24, Height = 24, Fill = Brush(Color.Parse("#1A1D26")) },
                        new Path { Data = Geometry.Parse(data), Stroke = Brush(set == GlyphSet.PlayStation ? Color.Parse("#E8EAF2") : Color.Parse(color)), StrokeThickness = 1.8, StrokeLineCap = PenLineCap.Round }
                    }
                }
            };
        }
        if (Symbol(action, set) is { } symbol)
            return new Border
            {
                Height = 36, Width = 44, CornerRadius = new CornerRadius(set is GlyphSet.PlayStation or GlyphSet.Ps4 ? 8 : 18), Background = Brush(skin.Light ? Color.Parse("#3A3A3A") : Color.Parse("#3B403D")),
                VerticalAlignment = VerticalAlignment.Center, Child = new Viewbox
                {
                    Width = 24, Height = 24, Child = new Canvas
                    {
                        Width = 24, Height = 24, Children = { new Path { Data = Geometry.Parse(symbol), Stroke = Brushes.White, StrokeThickness = 2.2, StrokeLineCap = PenLineCap.Round, StrokeJoin = PenLineJoin.Round } }
                    }
                }
            };
        var text = GlyphText(action, set);
        var round = text.Length == 1 && set != GlyphSet.Keyboard;
        var fill = (set, action) switch
        {
            (GlyphSet.Xbox or GlyphSet.Xbox360, PadAction.Confirm) => Color.Parse("#2E8B2E"), (GlyphSet.Xbox or GlyphSet.Xbox360, PadAction.Back) => Color.Parse("#C23B34"),
            (GlyphSet.Xbox or GlyphSet.Xbox360, PadAction.Favorite) => Color.Parse("#2F6FC4"), (GlyphSet.Xbox or GlyphSet.Xbox360, PadAction.Menu) => Color.Parse("#B98900"),
            _ => skin.Light ? Color.Parse("#3A3A3A") : Color.Parse("#3B403D")
        };
        if (skin.Id == "gameview" && set == GlyphSet.Keyboard)
            return new Border { Height = 34, MinWidth = 34, BorderBrush = Brush(Blick.Ash), BorderThickness = new Thickness(1.5), Padding = new Thickness(9, 0), VerticalAlignment = VerticalAlignment.Center, Child = Text(text, 17, Blick.Bone, FontWeight.Medium).At(HorizontalAlignment.Center, VerticalAlignment.Center) };
        var label = Text(text, 18, Colors.White, FontWeight.Bold);
        label.HorizontalAlignment = HorizontalAlignment.Center;
        return new Border
        {
            Height = 36, MinWidth = 36, CornerRadius = new CornerRadius(round ? 18 : 8), Background = Brush(fill),
            Padding = round ? default : new Thickness(10, 0), Child = label, VerticalAlignment = VerticalAlignment.Center
        };
    }

    public static string PlayTime(long seconds) => seconds switch
    {
        < 60 => T("Noch nicht gespielt"),
        < 3600 => T($"{seconds / 60} Min. gespielt"),
        _ => T($"{seconds / 3600:N0} Std. gespielt")
    };

    public static string Ago(DateTime utc)
    {
        var days = (DateTime.Now.Date - utc.ToLocalTime().Date).Days;
        return days switch
        {
            <= 0 => T("heute"), 1 => T("gestern"), < 7 => T($"vor {days} Tagen"), < 14 => T("letzte Woche"),
            < 60 => T($"vor {days / 7} Wochen"), < 365 => T($"vor {days / 30} Monaten"), _ => T("vor über einem Jahr")
        };
    }

    public static string Size(long bytes) => bytes switch
    {
        < 1024 * 1024 => $"{bytes / 1024.0:N0} KB",
        < 1024L * 1024 * 1024 => $"{bytes / 1024.0 / 1024:N0} MB",
        < 100L << 30 => $"{bytes / 1024.0 / 1024 / 1024:N1} GB",
        < 1000L << 30 => $"{bytes / 1024.0 / 1024 / 1024:N0} GB",
        _ => $"{bytes / 1024.0 / 1024 / 1024 / 1024:N1} TB"
    };
}
