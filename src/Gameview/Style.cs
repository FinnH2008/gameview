using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Transformation;
using Avalonia.Threading;

namespace Gameview;

/// <summary>Wie sich Dialoge, Menüzeilen, Meldungen und Übergänge in jedem Skin anfühlen.</summary>
public static class Style
{
    private static Color C(string s) => Color.Parse(s);

    /// <summary>Der Rahmen eines Dialogs samt Titel. Jeder Skin hat eine eigene Form und einen eigenen Platz.</summary>
    public static Control Dialog(Skin skin, string title, string text, double width, Control[] children, Control? picture = null)
    {
        var wood = skin.Id == "gameview";
        var column = Ui.Column(skin.Id is "ps4" or "switch" ? 0 : skin.Id == "ps5" ? 10 : 8);
        var centered = skin.Id is "switch";
        if (title.Length > 0)
        {
            var t = Ui.Text(title, skin.Id == "ps4" ? 40 : 36, wood ? C("#FFF1D6") : skin.Text, skin.TitleWeight);
            t.TextWrapping = TextWrapping.Wrap;
            if (centered) (t.HorizontalAlignment, t.TextAlignment) = (HorizontalAlignment.Center, TextAlignment.Center);
            t.Margin = new Thickness(0, 0, 0, 6);
            column.Children.Add(t);
        }
        if (text.Length > 0)
        {
            var t = Ui.Text(text, 23, wood ? C("#EBD3A8") : skin.Muted);
            t.TextWrapping = TextWrapping.Wrap;
            if (centered) (t.HorizontalAlignment, t.TextAlignment) = (HorizontalAlignment.Center, TextAlignment.Center);
            t.Margin = new Thickness(0, 0, 0, 14);
            column.Children.Add(t);
        }
        if (picture is not null)
        {
            // Bild neben dem Titel, im Switch-Stil darüber
            var words = column.Children.ToList();
            column.Children.Clear();
            var beside = Ui.Column(0);
            beside.Children.AddRange(words);
            beside.VerticalAlignment = VerticalAlignment.Center;
            picture.VerticalAlignment = VerticalAlignment.Center;
            if (centered) { picture.HorizontalAlignment = HorizontalAlignment.Center; picture.Margin = new Thickness(0, 0, 0, 16); column.Children.AddRange([picture, beside]); }
            else
            {
                Grid.SetColumn(beside, 1);
                column.Children.Add(new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 26, Margin = new Thickness(0, 0, 0, 14), Children = { picture, beside } });
            }
        }
        column.Children.AddRange(children);

        var panel = new Border { Width = width, Padding = new Thickness(40, 34), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        switch (skin.Id)
        {
            case "xbox":
                panel.Child = column;
                panel.Background = Vertical(C("#FF242B26"), C("#FF191E1B"));
                panel.CornerRadius = new CornerRadius(6);
                panel.BorderBrush = Ui.Brush(skin.Accent);
                panel.BorderThickness = new Thickness(0, 7, 0, 0);
                panel.BoxShadow = BoxShadows.Parse("0 30 90 0 #B0000000");
                return panel;
            case "ps5":
                // Schwebende Glaskarte rechts
                panel.Child = column;
                panel.Background = Vertical(C("#F0262C3D"), C("#F0161A27"));
                panel.CornerRadius = new CornerRadius(30);
                panel.BorderBrush = Ui.Brush(Colors.White, 0.14);
                panel.BorderThickness = new Thickness(1.5);
                panel.BoxShadow = BoxShadows.Parse("-20 30 120 0 #C0000000");
                panel.HorizontalAlignment = HorizontalAlignment.Right;
                panel.Margin = new Thickness(0, 0, 90, 0);
                return panel;
            case "ps4":
                // Band über die ganze Breite
                column.Width = width - 80;
                column.HorizontalAlignment = HorizontalAlignment.Center;
                return new Border
                {
                    Child = column, Padding = new Thickness(0, 34), VerticalAlignment = VerticalAlignment.Center,
                    Background = Vertical(C("#F40E458F"), C("#F4072A63")), BorderBrush = Ui.Brush(Colors.White, 0.55), BorderThickness = new Thickness(0, 2),
                    BoxShadow = BoxShadows.Parse("0 0 90 0 #90000000")
                };
            case "switch":
                panel.Child = column;
                panel.Background = Ui.Brush(C("#FCFCFC"));
                panel.CornerRadius = new CornerRadius(10);
                panel.BoxShadow = BoxShadows.Parse("0 18 70 0 #60000000");
                return panel;
            default:
                // Ein Holzschild, das an zwei Ketten von oben hereinschwingt
                panel.Child = column;
                panel.Padding = new Thickness(46, 40);
                panel.Background = Vertical(C("#FF7A4C26"), C("#FF452810"));
                panel.CornerRadius = new CornerRadius(16);
                panel.BorderBrush = Vertical(C("#F0C486"), C("#6E4520"));
                panel.BorderThickness = new Thickness(4);
                panel.BoxShadow = BoxShadows.Parse("0 34 90 0 #C0000000, inset 0 0 60 0 #60200E02");
                Panel Hang(HorizontalAlignment side)
                {
                    var chain = new Avalonia.Controls.Shapes.Path { Data = Geometry.Parse("M9 0 V1100"), Width = 18, Height = 1100, Stroke = Decor.Fade(C("#A87830"), C("#F3D08A")), StrokeThickness = 9, StrokeDashArray = [1.7, 0.55], StrokeLineCap = PenLineCap.Round };
                    var screw = new Border { Width = 30, Height = 30, CornerRadius = new CornerRadius(15), Background = Decor.Fade(C("#FBE3AE"), C("#8A5C20")), BoxShadow = BoxShadows.Parse("0 4 6 0 #80000000") };
                    return new Panel { Width = 30, HorizontalAlignment = side, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(46, -1100, 46, 0), Height = 1118, Children = { chain.At(HorizontalAlignment.Center, VerticalAlignment.Top), screw.At(HorizontalAlignment.Center, VerticalAlignment.Bottom) } };
                }
                var swing = new RotateTransform();
                var sign = new Panel { Width = width, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Children = { panel, Hang(HorizontalAlignment.Left), Hang(HorizontalAlignment.Right) }, RenderTransform = swing, RenderTransformOrigin = new RelativePoint(0.5, -1.2, RelativeUnit.Relative) };
                Decor.Tween(sign, 1500, p => swing.Angle = 2.4 * Math.Sin(p * 15) * Math.Pow(1 - p, 2.2));
                return sign;
        }
    }

    private static LinearGradientBrush Vertical(Color top, Color bottom) => new()
    {
        StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
        GradientStops = { new GradientStop(top, 0), new GradientStop(bottom, 1) }
    };

    /// <summary>Eine Zeile in einem Menü.</summary>
    public static void Option(Skin skin, NavItem item, string label, string? icon, bool on)
    {
        var fg = skin.Text;
        item.Padding = new Thickness(22, 13);
        item.BorderBrush = Brushes.Transparent;
        item.Background = Brushes.Transparent;
        item.BoxShadow = default;
        switch (skin.Id)
        {
            case "xbox":
                item.CornerRadius = new CornerRadius(4);
                item.Background = on ? Ui.Brush(skin.Accent) : Ui.Brush(Colors.White, 0.06);
                if (on) (fg, item.BorderBrush) = (skin.OnAccent, Ui.Brush(skin.Ring));
                break;
            case "ps5":
                item.CornerRadius = new CornerRadius(30);
                item.Padding = new Thickness(28, 13);
                item.Background = on ? Ui.Brush(skin.Accent) : Ui.Brush(Colors.White, 0.07);
                if (on) (fg, item.BorderBrush) = (skin.OnAccent, Ui.Brush(skin.Ring));
                break;
            case "ps4":
                item.CornerRadius = new CornerRadius(0);
                item.Padding = new Thickness(22, 14);
                item.Background = on ? Ui.Brush(C("#1E88E5"), 0.55) : Brushes.Transparent;
                if (on) item.BorderBrush = Ui.Brush(skin.Ring);
                else item.BoxShadow = new BoxShadows(new BoxShadow { OffsetY = 1.5, Color = Color.FromArgb(60, 255, 255, 255) });
                break;
            case "switch":
                item.CornerRadius = new CornerRadius(4);
                item.Background = on ? Brushes.White : Brushes.Transparent;
                if (on) (fg, item.BorderBrush) = (skin.Accent, Ui.Brush(skin.Ring));
                else item.BoxShadow = new BoxShadows(new BoxShadow { OffsetY = 1.5, Color = C("#FFD2D2D2") });
                break;
            default:
                item.CornerRadius = new CornerRadius(12);
                item.Background = on ? Decor.Fade(C("#FFC978"), C("#F2A03C")) : Decor.Fade(C("#2B5146"), C("#1B362E"));
                item.BoxShadow = BoxShadows.Parse("0 4 0 0 #60000000");
                if (on) (fg, item.BorderBrush) = (skin.OnAccent, Ui.Brush(skin.Ring));
                break;
        }
        var text = Ui.Text(label, 24, fg, FontWeight.Medium);
        var row = icon is null ? (Control)text : Ui.Row(16, Ui.Icon(icon, 24, fg), text);
        if (skin.Id == "switch") row.HorizontalAlignment = HorizontalAlignment.Center;
        item.Child = row;
    }

    /// <summary>Eine Einstellung: Kachel mit Häkchen (Xbox), Zeile mit Schieber (PS5), mit Kästchen (PS4), mit Wort (Switch) oder mit Lampe (Gameview).</summary>
    public static void Setting(Skin skin, NavItem item, string label, string description, object value, bool on)
    {
        var tile = skin.Id == "xbox";
        var state = value as bool?;
        var fg = skin.Text;
        item.BorderThickness = new Thickness(3);
        item.BorderBrush = on ? Ui.Brush(skin.Ring) : Brushes.Transparent;
        item.Padding = new Thickness(24, 14);
        item.BoxShadow = default;
        var line = new BoxShadows(new BoxShadow { OffsetY = 1.5, Color = Color.FromArgb(70, skin.Muted.R, skin.Muted.G, skin.Muted.B) });
        switch (skin.Id)
        {
            case "xbox":
                item.CornerRadius = new CornerRadius(7);
                item.Padding = new Thickness(20, 16);
                item.Background = Ui.Brush(on ? skin.Accent : C("#232A25"), on ? 1 : 0.94);
                break;
            case "ps5":
                item.CornerRadius = new CornerRadius(18);
                item.Background = on ? Ui.Brush(Colors.White, 0.14) : Brushes.Transparent;
                if (!on) item.BoxShadow = line;
                break;
            case "ps4":
                item.CornerRadius = default;
                item.Background = on ? Decor.Fade(C("#D01565C0"), C("#501565C0"), 1, 0) : Brushes.Transparent;
                if (!on) item.BoxShadow = line;
                break;
            case "switch":
                item.CornerRadius = new CornerRadius(4);
                item.Background = on ? Brushes.White : Brushes.Transparent;
                if (!on) item.BoxShadow = line;
                break;
            default:
                item.CornerRadius = new CornerRadius(12);
                item.Background = on ? Decor.Fade(C("#3A6256"), C("#27483F")) : Decor.Fade(C("#D0234038"), C("#D01A322B"));
                break;
        }
        var words = Ui.Column(3, Ui.Text(label, tile ? 23 : 24, fg, tile ? FontWeight.SemiBold : skin.Id == "ps4" ? FontWeight.Light : FontWeight.Medium));
        if (description.Length > 0)
        {
            var d = Ui.Text(description, tile ? 17.5 : 18.5, !on ? skin.Muted : tile || skin.Id == "ps4" ? skin.Text : Decor.Mix(skin.Muted, skin.Text, 0.55));
            d.TextWrapping = TextWrapping.Wrap;
            if (tile) d.MaxLines = 3;
            words.Children.Add(d);
        }
        Control right = state is { } b ? Toggle(skin, b, on) : Ui.Text(value.ToString()!, tile ? 20 : 22, skin.Id switch { "switch" => skin.Accent, "xbox" => on ? skin.Text : C("#8CF09A"), _ => fg }, FontWeight.SemiBold);
        if (tile)
        {
            item.Child = new Panel { Children = { words.At(HorizontalAlignment.Left, VerticalAlignment.Top, new Thickness(0, 0, state is null ? 0 : 56, state is null && value.ToString()!.Length > 0 ? 30 : 0)), right.At(state is null ? HorizontalAlignment.Left : HorizontalAlignment.Right, state is null ? VerticalAlignment.Bottom : VerticalAlignment.Top) } };
            return;
        }
        words.VerticalAlignment = VerticalAlignment.Center;
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 24, Children = { words, right } };
        Grid.SetColumn(right, 1);
        item.Child = grid;
    }

    private static Control Toggle(Skin skin, bool on, bool focused)
    {
        switch (skin.Id)
        {
            case "xbox":
                return new Border
                {
                    Width = 38, Height = 38, CornerRadius = new CornerRadius(4), BorderThickness = new Thickness(2.5), BorderBrush = Ui.Brush(on ? Colors.White : skin.Muted), Background = on ? Ui.Brush(focused ? Colors.White : skin.Accent) : Brushes.Transparent,
                    Child = on ? Ui.Icon("check", 26, focused ? skin.Accent : Colors.White) : null
                };
            case "ps4":
                return new Border { Width = 34, Height = 34, BorderThickness = new Thickness(2), BorderBrush = Ui.Brush(Colors.White, 0.85), Background = Ui.Brush(Colors.White, on ? 0.16 : 0.03), VerticalAlignment = VerticalAlignment.Center, Child = on ? Ui.Icon("check", 26, Colors.White) : null };
            case "switch":
                return Ui.Text(on ? "Ein" : "Aus", 24, on ? skin.Accent : skin.Muted, FontWeight.SemiBold);
            case "gameview":
                // Kontrolllampe in einer Messingfassung
                return new Border
                {
                    Width = 44, Height = 44, CornerRadius = new CornerRadius(22), VerticalAlignment = VerticalAlignment.Center, Background = Decor.Fade(C("#F0CE8C"), C("#7A5220")), Padding = new Thickness(5),
                    BoxShadow = on ? BoxShadows.Parse("0 0 26 5 #B0FFB454") : default,
                    Child = new Border
                    {
                        CornerRadius = new CornerRadius(17), Background = new RadialGradientBrush
                        {
                            GradientOrigin = new RelativePoint(0.4, 0.3, RelativeUnit.Relative),
                            GradientStops = on ? [new GradientStop(C("#FFFDF0"), 0), new GradientStop(C("#FFC860"), 0.45), new GradientStop(C("#E07A10"), 1)] : [new GradientStop(C("#6B7F78"), 0), new GradientStop(C("#2C3B36"), 0.5), new GradientStop(C("#16211E"), 1)]
                        }
                    }
                };
            default:
                return new Border
                {
                    Width = 66, Height = 36, CornerRadius = new CornerRadius(18), VerticalAlignment = VerticalAlignment.Center, Background = on ? Ui.Brush(skin.Accent) : Ui.Brush(skin.Muted, 0.45),
                    // Die Akzentfarbe ist weiß, der Knopf muss sich davon abheben
                    Child = new Avalonia.Controls.Shapes.Ellipse { Width = 26, Height = 26, Fill = Ui.Brush(on ? skin.OnAccent : skin.Text), Margin = new Thickness(5), HorizontalAlignment = on ? HorizontalAlignment.Right : HorizontalAlignment.Left }
                };
        }
    }

    /// <summary>Kurze Meldung. Liefert auch, wo sie erscheint.</summary>
    public static (Control Toast, HorizontalAlignment X, VerticalAlignment Y, Thickness Margin) Toast(Skin skin, string message)
    {
        var fg = skin.Id == "switch" ? skin.Text : Colors.White;
        var label = Ui.Text(message, 22, fg, FontWeight.Medium, 900);
        label.TextWrapping = TextWrapping.Wrap;
        Control dot(Color c, string icon) => new Border { Width = 40, Height = 40, CornerRadius = new CornerRadius(20), Background = Ui.Brush(c), Child = Ui.Icon(icon, 22, c == Colors.White ? Colors.Black : Colors.White) };
        var box = new Border { BoxShadow = BoxShadows.Parse("0 10 40 0 #80000000"), Padding = new Thickness(18, 14, 28, 14) };
        box.HorizontalAlignment = HorizontalAlignment.Center;
        switch (skin.Id)
        {
            case "xbox":
                (box.Background, box.CornerRadius, box.Child) = (Ui.Brush(C("#F5202622")), new CornerRadius(40), Ui.Row(18, dot(skin.Accent, "check"), label));
                return (box, HorizontalAlignment.Center, VerticalAlignment.Bottom, new Thickness(0, 0, 0, 100));
            case "ps5":
                (box.Background, box.CornerRadius, box.Child) = (Ui.Brush(C("#F0222838")), new CornerRadius(18), Ui.Row(18, dot(Colors.White, "info"), label));
                (box.BorderBrush, box.BorderThickness, box.HorizontalAlignment) = (Ui.Brush(Colors.White, 0.14), new Thickness(1.5), HorizontalAlignment.Right);
                return (box, HorizontalAlignment.Right, VerticalAlignment.Top, new Thickness(0, 110, 60, 0));
            case "ps4":
                (box.Background, box.CornerRadius, box.Child) = (Ui.Brush(C("#F50E4A9C")), new CornerRadius(2), Ui.Row(18, dot(C("#1E88E5"), "info"), label));
                (box.BorderBrush, box.BorderThickness, box.HorizontalAlignment) = (Ui.Brush(Colors.White, 0.5), new Thickness(0, 0, 0, 2), HorizontalAlignment.Left);
                return (box, HorizontalAlignment.Left, VerticalAlignment.Top, new Thickness(60, 40, 0, 0));
            case "switch":
                (box.Background, box.CornerRadius, box.Child) = (Ui.Brush(Colors.White), new CornerRadius(30), Ui.Row(18, dot(C("#D7263D"), "info"), label));
                box.HorizontalAlignment = HorizontalAlignment.Left;
                return (box, HorizontalAlignment.Left, VerticalAlignment.Bottom, new Thickness(60, 0, 0, 100));
            default:
                (box.Background, box.CornerRadius, box.Child) = (Ui.Brush(C("#F5173029")), new CornerRadius(14), Ui.Row(18, dot(C("#B9761E"), "star"), label));
                (box.BorderBrush, box.BorderThickness, box.HorizontalAlignment) = (Ui.Brush(skin.Accent), new Thickness(6, 0, 0, 0), HorizontalAlignment.Right);
                return (box, HorizontalAlignment.Right, VerticalAlignment.Bottom, new Thickness(0, 0, 60, 100));
        }
    }

    public enum Entry { Page, Dialog, Toast }

    /// <summary>Lässt Elemente nacheinander erscheinen.</summary>
    public static void Cascade(Skin skin, IReadOnlyList<Control> items)
    {
        if (Ui.Calm) return; // alles steht sofort da
        for (var i = 0; i < items.Count && i < 24; i++)
        {
            var (item, wait) = (items[i], TimeSpan.FromMilliseconds(70 + 55 * i));
            item.Opacity = 0;
            DispatcherTimer.RunOnce(() => Enter(skin, item, Entry.Page), wait);
        }
    }

    /// <summary>Womit etwas erscheint: Xbox steigt auf, PS5 schwebt heran, PS4 gleitet seitlich, Switch hüpft, Gameview rollt auf.</summary>
    public static void Enter(Skin skin, Control c, Entry kind)
    {
        var (from, ms, ease) = (skin.Id, kind) switch
        {
            ("ps5", Entry.Dialog) => ("translate(90px,0px) scale(0.98)", 340, (Easing)new QuinticEaseOut()),
            ("ps5", Entry.Toast) => ("translate(80px,0px) scale(1)", 340, new QuinticEaseOut()),
            ("ps5", _) => ("translate(0px,0px) scale(0.955)", 380, new QuinticEaseOut()),
            ("ps4", Entry.Dialog) => ("translate(0px,0px) scale(1,0.05)", 230, new CubicEaseOut()),
            ("ps4", Entry.Toast) => ("translate(-80px,0px) scale(1)", 260, new CubicEaseOut()),
            ("ps4", _) => ("translate(70px,0px) scale(1)", 280, new CubicEaseOut()),
            ("switch", Entry.Toast) => ("translate(0px,40px) scale(0.8)", 320, new BackEaseOut()),
            ("switch", _) => ("translate(0px,0px) scale(0.9)", 300, new BackEaseOut()),
            ("gameview", Entry.Dialog) => ("translate(0px,50px) scale(0.96)", 300, new QuarticEaseOut()),
            ("gameview", _) => ("translate(0px,46px) scale(1)", 340, new QuarticEaseOut()),
            _ => ("translate(0px,28px) scale(1)", 260, new CubicEaseOut())
        };
        if (Ui.Calm) from = "translate(0px,0px) scale(1)";
        c.Transitions = null;
        c.Opacity = 0;
        c.RenderTransform = TransformOperations.Parse(from);
        Dispatcher.UIThread.Post(() =>
        {
            c.Transitions =
            [
                Ui.Number(Visual.OpacityProperty, ms * 0.7),
                new TransformOperationsTransition { Property = Visual.RenderTransformProperty, Duration = TimeSpan.FromMilliseconds(ms), Easing = ease }
            ];
            c.Opacity = 1;
            c.RenderTransform = TransformOperations.Parse("translate(0px,0px) scale(1)");
        }, DispatcherPriority.Background);
    }
}
