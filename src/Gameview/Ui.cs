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

    public static TextBlock Text(string text, double size, Color color, FontWeight weight = FontWeight.Normal, double maxWidth = double.PositiveInfinity) => new()
    {
        Text = text, FontSize = size, Foreground = Brush(color), FontWeight = weight, MaxWidth = maxWidth,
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
    { Property = Visual.RenderTransformProperty, Duration = TimeSpan.FromMilliseconds(ms), Easing = new CubicEaseOut() };

    public static ITransition Number(AvaloniaProperty<double> property, double ms = 180) => new DoubleTransition
    { Property = property, Duration = TimeSpan.FromMilliseconds(ms), Easing = new CubicEaseOut() };

    public static TransformOperations Scale(double s) => TransformOperations.Parse(FormattableString.Invariant($"scale({s})"));
    public static TransformOperations Translate(double x) => TransformOperations.Parse(FormattableString.Invariant($"translateX({x}px)"));

    // Strichsymbole auf 24×24
    private static readonly Dictionary<string, string> Icons = new()
    {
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
        ["info"] = "M12 3.5 A8.5 8.5 0 1 0 12 20.5 A8.5 8.5 0 1 0 12 3.5 M12 11 V16 M12 7.8 V7.9",
        ["pad"] = "M7.5 7 H16.5 C20 7 21.5 12 21.5 15.5 C21.5 18.5 18.5 18.5 16.5 15 H7.5 C5.5 18.5 2.5 18.5 2.5 15.5 C2.5 12 4 7 7.5 7 Z M8 9.5 V12.5 M6.5 11 H9.5 M15.5 11 H15.6",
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

    /// <summary>Zeile mit Beschreibung links und Wert oder Schalter rechts.</summary>
    public static NavItem Setting(Skin skin, string label, string description, Func<object> value, Action confirm, string group = "page")
    {
        var item = new NavItem
        {
            Key = label, Group = group, CornerRadius = new CornerRadius(Math.Min(skin.Radius, 16)), BorderThickness = new Thickness(3), Padding = new Thickness(24, 14)
        };
        item.Look = on =>
        {
            item.Background = skin.Flat ? on ? Brush(skin.Light ? Colors.White : skin.Text, skin.Light ? 1 : 0.10) : Brushes.Transparent : Brush(skin.Panel);
            item.BorderBrush = on ? Brush(skin.Ring) : Brushes.Transparent;
            // Trennlinie nach unten, wie in den Listen der Vorbilder
            item.BoxShadow = skin.Flat && !on ? new BoxShadows(new BoxShadow { OffsetY = 1.5, Color = Color.FromArgb(70, skin.Muted.R, skin.Muted.G, skin.Muted.B) }) : default;
            var left = Column(3, Text(label, 24, skin.Text, FontWeight.Medium));
            if (description.Length > 0)
            {
                var d = Text(description, 18.5, skin.Muted);
                d.TextWrapping = TextWrapping.Wrap;
                left.Children.Add(d);
            }
            left.VerticalAlignment = VerticalAlignment.Center;
            Control right = value() is bool b ? Switch(skin, b) : Text(value().ToString()!, 22, skin.Text, FontWeight.SemiBold);
            var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 24, Children = { left, right } };
            Grid.SetColumn(right, 1);
            item.Child = grid;
        };
        item.Confirm = () => { confirm(); item.Look(item.Focused); };
        item.Look(false);
        return item;
    }

    private static Border Switch(Skin skin, bool on)
    {
        // Im PS5-Stil ist die Akzentfarbe weiß, der Knopf muss sich davon abheben.
        var knob = on ? skin.OnAccent : skin.Light ? Colors.White : skin.Text;
        return new Border
        {
            Width = 66, Height = 36, CornerRadius = new CornerRadius(18), VerticalAlignment = VerticalAlignment.Center,
            Background = on ? Brush(skin.Accent) : Brush(skin.Muted, 0.45),
            Child = new Ellipse { Width = 26, Height = 26, Fill = Brush(knob), Margin = new Thickness(5), HorizontalAlignment = on ? HorizontalAlignment.Right : HorizontalAlignment.Left }
        };
    }

    /// <summary>Taste als Zeichen, passend zum benutzten Controller.</summary>
    public static Control Glyph(PadAction action, GlyphSet set, Skin skin)
    {
        var fg = skin.Text;
        if (set == GlyphSet.PlayStation && action is (PadAction.Confirm or PadAction.Back or PadAction.Favorite or PadAction.Menu))
        {
            var (data, color) = action switch
            {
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
                        new Path { Data = Geometry.Parse(data), Stroke = Brush(Color.Parse(color)), StrokeThickness = 1.8, StrokeLineCap = PenLineCap.Round }
                    }
                }
            };
        }
        var text = (set, action) switch
        {
            (GlyphSet.Keyboard, PadAction.Confirm) => "Enter", (GlyphSet.Keyboard, PadAction.Back) => "Esc",
            (GlyphSet.Keyboard, PadAction.Favorite) => "F", (GlyphSet.Keyboard, PadAction.Menu) => "M",
            (GlyphSet.Keyboard, PadAction.PrevTab) => "Q", (GlyphSet.Keyboard, PadAction.NextTab) => "E",
            (GlyphSet.Keyboard, PadAction.PrevFilter) => "1", (GlyphSet.Keyboard, PadAction.NextFilter) => "2",
            (GlyphSet.Keyboard, PadAction.Search) => "Strg+F", (GlyphSet.Keyboard, _) => "P",
            (GlyphSet.PlayStation, PadAction.PrevTab) => "L1", (GlyphSet.PlayStation, PadAction.NextTab) => "R1",
            (GlyphSet.PlayStation, PadAction.PrevFilter) => "L2", (GlyphSet.PlayStation, PadAction.NextFilter) => "R2",
            (GlyphSet.PlayStation, PadAction.Search) => "Share", (GlyphSet.PlayStation, _) => "Options",
            (_, PadAction.Confirm) => "A", (_, PadAction.Back) => "B",
            (GlyphSet.Switch, PadAction.Favorite) => "Y", (GlyphSet.Switch, PadAction.Menu) => "X",
            (_, PadAction.Favorite) => "X", (_, PadAction.Menu) => "Y",
            (GlyphSet.Switch, PadAction.PrevTab) => "L", (GlyphSet.Switch, PadAction.NextTab) => "R",
            (GlyphSet.Switch, PadAction.PrevFilter) => "ZL", (GlyphSet.Switch, PadAction.NextFilter) => "ZR",
            (GlyphSet.Switch, PadAction.Search) => "−", (GlyphSet.Switch, _) => "+",
            (_, PadAction.PrevTab) => "LB", (_, PadAction.NextTab) => "RB",
            (_, PadAction.PrevFilter) => "LT", (_, PadAction.NextFilter) => "RT",
            (_, PadAction.Search) => "View", _ => "Menü"
        };
        var round = text.Length == 1 && set != GlyphSet.Keyboard;
        var fill = (set, action) switch
        {
            (GlyphSet.Xbox, PadAction.Confirm) => Color.Parse("#2E8B2E"), (GlyphSet.Xbox, PadAction.Back) => Color.Parse("#C23B34"),
            (GlyphSet.Xbox, PadAction.Favorite) => Color.Parse("#2F6FC4"), (GlyphSet.Xbox, PadAction.Menu) => Color.Parse("#B98900"),
            _ => skin.Light ? Color.Parse("#3A3A3A") : Color.Parse("#3B403D")
        };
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
        < 60 => "Noch nicht gespielt",
        < 3600 => $"{seconds / 60} Min. gespielt",
        _ => $"{seconds / 3600:N0} Std. gespielt"
    };

    public static string Ago(DateTime utc)
    {
        var days = (DateTime.Now.Date - utc.ToLocalTime().Date).Days;
        return days switch
        {
            <= 0 => "heute", 1 => "gestern", < 7 => $"vor {days} Tagen", < 14 => "letzte Woche",
            < 60 => $"vor {days / 7} Wochen", < 365 => $"vor {days / 30} Monaten", _ => "vor über einem Jahr"
        };
    }

    public static string Size(long bytes) => bytes switch
    {
        < 1024 * 1024 => $"{bytes / 1024.0:N0} KB",
        < 1024L * 1024 * 1024 => $"{bytes / 1024.0 / 1024:N0} MB",
        _ => $"{bytes / 1024.0 / 1024 / 1024:N1} GB"
    };
}
