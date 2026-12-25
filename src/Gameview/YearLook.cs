using System.Globalization;
using Avalonia;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using Gameview.Core;
using Path = Avalonia.Controls.Shapes.Path;

namespace Gameview;

/// <summary>Seiten des Rückblicks.</summary>
internal enum Part { Year, Hours, Games, Best, List, Months, Cups, Style }

/// <summary>
/// „Dein Jahr“ in fünf Fassungen: grüne Energie mit Kacheln (Xbox), Seide und schwebende Cover (PS5), Nachtmeer mit Bändern (PS4),
/// buntes Papier mit Stickern (Switch) und die Bibliothek mit Schildern, Polaroids und Büchern (Gameview).
/// </summary>
/// <param name="after">Etwas nach ein paar Sekunden tun, verfällt beim Umblättern.</param>
internal sealed class YearLook(Skin skin, Action<double, Action> after, Func<double> clock)
{
    private static readonly CultureInfo De = CultureInfo.GetCultureInfo("de-DE");
    private static readonly string[] Fun = ["#D7263D", "#0A7A94", "#2C53E8", "#B85600", "#7A3FD0", "#00805E"];
    private readonly string _id = skin.Id;
    private static Color C(string s) => Color.Parse(s);
    private static SolidColorBrush B(string s, double o = 1) => Ui.Brush(C(s), o);

    /// <summary>Zahlen entstehen aus Lichtpunkten statt aus Schildern oder Stickern.</summary>
    public bool Points => _id is "xbox" or "ps5" or "ps4";
    /// <summary>Welt hinter den Lichtpunkten, null für den Sternennebel.</summary>
    public string? Ground => _id switch { "ps5" => "silk", "ps4" => "sea", _ => null };
    /// <summary>Wie hell die Welt hinter dem Inhalt sein darf.</summary>
    public double Shade => _id switch { "ps5" => 0.5, "ps4" => 0.72, _ => 0.85 };
    /// <summary>Gameview braucht keine Lichtwelt, nur Bilder und Schrift.</summary>
    public bool Flat => _id == "gameview";
    public Paper? Paper { get; } = skin.Id == "switch" ? new Paper(clock) : null;

    public (Shape Shape, string A, string B) Scene(Part part) => _id switch
    {
        "xbox" => part switch
        {
            Part.Year => (Shape.Galaxy, "#1E7A1E", "#04140A"), Part.Hours => (Shape.Void, "#2FA82F", "#031008"), Part.Games => (Shape.Galaxy, "#2C7A14", "#04100A"), Part.Best => (Shape.Orb, "#1C9A2C", "#020A06"),
            Part.List => (Shape.Ribbons, "#125A26", "#020A05"), Part.Months => (Shape.Void, "#1C8A3C", "#020C06"), Part.Cups => (Shape.Void, "#8A7A12", "#0A1002"), _ => (Shape.Galaxy, "#4A8A10", "#061004")
        },
        "ps5" => (part == Part.Games ? Shape.Galaxy : Shape.Ribbons, part switch { Part.Year => "#24408F", Part.Hours => "#1C5A9C", Part.Games => "#2E3A8A", Part.Best => "#5A2E9C", Part.List => "#223A7C", Part.Months => "#1A4A7A", Part.Cups => "#7A5A20", _ => "#8C2A6A" }, part == Part.Cups ? "#0C0804" : "#04060F"),
        "ps4" => (part == Part.Games ? Shape.Galaxy : Shape.Waves, part switch { Part.Year => "#1A5AB8", Part.Hours => "#0E6A9C", Part.Games => "#1C4AA8", Part.Best => "#3A3AA8", Part.List => "#124A9C", Part.Months => "#0C5A8A", Part.Cups => "#9C6A20", _ => "#5A2A9C" }, part == Part.Cups ? "#140A1E" : "#03102E"),
        _ => (Shape.Void, "#202020", "#000000")
    };

    /// <summary>Farben einer Zahl aus Licht.</summary>
    public (uint From, uint To) Tones(Part part) => _id switch
    {
        _ when part == Part.Cups => (0xFFE9A8, 0xFFB040),
        "xbox" => (0xE4FFD8, 0x6CF060), "ps5" => (0xFFFFFF, part == Part.Style ? 0xFF9CD0u : 0xA8C4FF), _ => (0xF0FAFF, part == Part.Style ? 0xC8A0FFu : 0x7CD0FF)
    };

    public Color Sheet(Part part) => C(Fun[part switch { Part.Year => 0, Part.Hours => 1, Part.Games => 2, Part.Best => 3, Part.List => 5, Part.Months => 4, Part.Cups => 3, _ => 0 }]);

    // ---------- Schrift ----------

    /// <summary>Titel und Zeile darunter, jeder Skin an seinem Platz.</summary>
    public Control Words(TextBlock title, TextBlock sub)
    {
        title.TextWrapping = sub.TextWrapping = TextWrapping.Wrap;
        (title.MaxWidth, sub.MaxWidth) = (1640, 1500);
        var column = Ui.Column(8, title, sub);
        if (_id is "ps5" or "switch") (title.TextAlignment, sub.TextAlignment, title.HorizontalAlignment, sub.HorizontalAlignment) = (TextAlignment.Center, TextAlignment.Center, HorizontalAlignment.Center, HorizontalAlignment.Center);
        switch (_id)
        {
            case "xbox":
                (title.FontSize, title.FontWeight) = (62, FontWeight.SemiBold);
                return new Border { BorderBrush = B("#3ED13E"), BorderThickness = new Thickness(8, 0, 0, 0), Padding = new Thickness(30, 4, 0, 8), Child = column }.At(HorizontalAlignment.Left, VerticalAlignment.Bottom, new Thickness(110, 0, 0, 142));
            case "ps4":
                column.Children.Insert(1, new Border { Width = 760, Height = 2, HorizontalAlignment = HorizontalAlignment.Left, Background = new LinearGradientBrush { StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(1, 0, RelativeUnit.Relative), GradientStops = { new GradientStop(Colors.White, 0), new GradientStop(Color.FromArgb(0, 255, 255, 255), 1) } } });
                return column.At(HorizontalAlignment.Left, VerticalAlignment.Bottom, new Thickness(160, 0, 0, 150));
            case "switch":
                (title.FontSize, title.FontWeight, title.Foreground, sub.Foreground) = (50, FontWeight.Bold, B("#2B2B2B"), B("#55585B"));
                return new Border { Background = Brushes.White, CornerRadius = new CornerRadius(28), Padding = new Thickness(54, 20, 54, 24), Child = column, BoxShadow = BoxShadows.Parse("0 14 0 0 #28000000"), RenderTransform = new RotateTransform(-1) }.At(HorizontalAlignment.Center, VerticalAlignment.Bottom, new Thickness(0, 0, 0, 168));
            case "gameview":
                (title.FontSize, title.FontFamily, title.FontWeight, title.Foreground, sub.Foreground) = (60, Blick.Width(8), FontWeight.Normal, Ui.Brush(Blick.Bone), Ui.Brush(Blick.Bone, 0.84));
                (title.HorizontalAlignment, sub.HorizontalAlignment) = (HorizontalAlignment.Left, HorizontalAlignment.Left);
                return column.At(HorizontalAlignment.Left, VerticalAlignment.Top, new Thickness(Blick.Edge - 3, 800, 0, 0));
            default: return column.At(HorizontalAlignment.Center, VerticalAlignment.Bottom, new Thickness(0, 0, 0, 156));
        }
    }

    /// <summary>Wo man gerade ist.</summary>
    public void Dots(StackPanel row, int count, int current)
    {
        row.Children.Clear();
        (row.Spacing, row.HorizontalAlignment, row.VerticalAlignment, row.Margin) = _id switch
        {
            "xbox" => (10, HorizontalAlignment.Center, VerticalAlignment.Top, new Thickness(0, 46, 0, 0)), "ps4" => (4, HorizontalAlignment.Left, VerticalAlignment.Bottom, new Thickness(160, 0, 0, 122)),
            "gameview" => (8, HorizontalAlignment.Left, VerticalAlignment.Bottom, new Thickness(Blick.Edge, 0, 0, 48)),
            _ => (12, HorizontalAlignment.Center, VerticalAlignment.Bottom, new Thickness(0, 0, 0, 122))
        };
        for (var i = 0; i < count; i++)
        {
            var on = i == current;
            row.Children.Add(_id switch
            {
                "xbox" => new Border { Width = (1700.0 - 10 * (count - 1)) / count, Height = 8, CornerRadius = new CornerRadius(2), Background = i < current ? B("#3ED13E") : Ui.Brush(Colors.White, on ? 1 : 0.24) },
                "ps4" => new Border { Width = 64, Height = on ? 6 : 2, Background = Ui.Brush(Colors.White, on ? 1 : 0.4), VerticalAlignment = VerticalAlignment.Center },
                "switch" => new Border { Width = on ? 44 : 18, Height = 18, CornerRadius = new CornerRadius(9), Background = Ui.Brush(Colors.White, on ? 1 : 0.42) },
                "gameview" => new Border { Width = on ? 40 : 4, Height = 30, Background = Ui.Brush(Blick.Bone, on ? 1 : i < current ? 0.7 : 0.3) },
                _ => new Border { Width = on ? 34 : 9, Height = 9, CornerRadius = new CornerRadius(5), Background = Ui.Brush(Colors.White, on ? 1 : 0.35) }
            });
        }
    }

    // ---------- Große Zahl ----------

    /// <summary>Zahl oder Wort als Gegenstand, für die Skins ohne Lichtschrift.</summary>
    public Control Number(string text)
    {
        var row = Ui.Row(16);
        foreach (var (i, letter) in text.Index())
        {
            if (letter == ' ') { row.Children.Add(new Border { Width = 40 }); continue; }
            var glyph = Ui.Text(letter.ToString(), 190, C(Fun[(i * 2 + 1) % Fun.Length]), FontWeight.Black).At(HorizontalAlignment.Center, VerticalAlignment.Center);
            row.Children.Add(Pop(new Border { MinWidth = 150, Height = 250, Padding = new Thickness(22, 0), Background = Brushes.White, CornerRadius = new CornerRadius(34), BoxShadow = BoxShadows.Parse("0 16 0 0 #28000000"), Child = glyph }, 0.25 + i * 0.09, i % 2 == 0 ? -4 : 4));
        }
        row.Margin = new Thickness(20, 40);
        return new Viewbox { Child = row, MaxWidth = 1640, Height = 330, StretchDirection = StretchDirection.DownOnly }.At(HorizontalAlignment.Center, VerticalAlignment.Top, new Thickness(0, 250, 0, 0));
    }

    /// <summary>Kommt federnd herein und bleibt leicht schief liegen.</summary>
    private T Pop<T>(T control, double at, double tilt) where T : Control
    {
        control.RenderTransform = Turned(0, tilt - 14);
        control.Transitions = [new Avalonia.Animation.TransformOperationsTransition { Property = Visual.RenderTransformProperty, Duration = Ui.Span(620), Easing = new BackEaseOut() }];
        after(at, () => control.RenderTransform = Turned(1, tilt));
        return control;
    }

    private static Avalonia.Media.Transformation.TransformOperations Turned(double scale, double angle) => Avalonia.Media.Transformation.TransformOperations.Parse(FormattableString.Invariant($"rotate({angle}deg) scale({scale})"));

    private static Border Art(Game game, double width, double height, double radius, int decode, bool named = true)
    {
        var art = new GameArt(game, width, height, decode) { Named = named };
        art.Show(true);
        return new Border { Width = width, Height = height, CornerRadius = new CornerRadius(radius), ClipToBounds = true, Child = art };
    }

    // ---------- Spiele ----------

    /// <summary>Die prägenden Spiele zum Anfassen, wenn sie nicht als Cover durch den Raum kreisen.</summary>
    public Control Cards(IReadOnlyList<Game> games)
    {
        games = games.Take(5).ToList();
        var fan = Ui.Row(-26);
        foreach (var (i, g) in games.Index())
        {
            var off = i - (games.Count - 1) / 2.0;
            var card = Pop(new Border { Background = Brushes.White, CornerRadius = new CornerRadius(26), Padding = new Thickness(13), BoxShadow = BoxShadows.Parse("0 18 30 0 #48000000"), Child = Art(g, 270, 405, 16, 400) }, 0.3 + i * 0.14, off * 6);
            card.Margin = new Thickness(0, 34 * off * off, 0, 0);
            card.VerticalAlignment = VerticalAlignment.Top;
            fan.Children.Add(card);
        }
        return fan.At(HorizontalAlignment.Center, VerticalAlignment.Top, new Thickness(0, 130, 0, 0));
    }

    /// <summary>Das Spiel des Jahres.</summary>
    public Control Best(Game game)
    {
        Control Top(Control c, double y) => c.At(HorizontalAlignment.Center, VerticalAlignment.Top, new Thickness(0, y, 0, 0));
        switch (_id)
        {
            case "xbox":
            {
                Border Frame(double by, double o) => new Border { Width = 360 + by, Height = 540 + by, BorderBrush = B("#3ED13E", o), BorderThickness = new Thickness(3), CornerRadius = new CornerRadius(8) }.At(HorizontalAlignment.Center, VerticalAlignment.Center);
                var art = Art(game, 360, 540, 6, 500);
                art.BoxShadow = BoxShadows.Parse("0 0 130 20 #A03ED13E");
                var label = new Border { Background = B("#107C10"), Padding = new Thickness(22, 8), CornerRadius = new CornerRadius(4), Child = Ui.Text("Platz 1", 28, Colors.White, FontWeight.Bold) };
                return Top(new Panel { Children = { Frame(50, 0.75), Frame(104, 0.4), Frame(168, 0.18), art.At(HorizontalAlignment.Center, VerticalAlignment.Center), label.At(HorizontalAlignment.Center, VerticalAlignment.Top, new Thickness(0, 60, 0, 0)) } }, 78);
            }
            case "ps4":
            {
                // Das Bild des Spiels als Band über die ganze Breite
                var wide = new GameArt(game, 1920, 500, 1920, true) { Named = false };
                wide.Show(true);
                var art = Art(game, 330, 495, 2, 480);
                art.BoxShadow = BoxShadows.Parse("0 20 70 0 #C0000000");
                return new Panel
                {
                    Width = 1920, Height = 560,
                    Children = { new Border { Height = 420, VerticalAlignment = VerticalAlignment.Center, ClipToBounds = true, BorderBrush = Ui.Brush(Colors.White, 0.7), BorderThickness = new Thickness(0, 2), Child = wide, Opacity = 0.86 }, art.At(HorizontalAlignment.Left, VerticalAlignment.Center, new Thickness(160, 0, 0, 0)) }
                }.At(HorizontalAlignment.Left, VerticalAlignment.Top, new Thickness(0, 150, 0, 0));
            }
            case "switch":
            {
                var badge = Pop(new Border { Width = 128, Height = 128, CornerRadius = new CornerRadius(64), Background = B("#FFD23F"), BorderBrush = Brushes.White, BorderThickness = new Thickness(9), Child = Ui.Text("1", 70, C("#2B2B2B"), FontWeight.Black).At(HorizontalAlignment.Center, VerticalAlignment.Center) }, 0.9, 12);
                var card = Pop(new Border { Background = Brushes.White, CornerRadius = new CornerRadius(34), Padding = new Thickness(18), BoxShadow = BoxShadows.Parse("0 22 0 0 #28000000"), Child = Art(game, 350, 525, 20, 500) }, 0.25, -4);
                return Top(new Panel { Width = 480, Height = 580, Children = { card.At(HorizontalAlignment.Center, VerticalAlignment.Center), badge.At(HorizontalAlignment.Right, VerticalAlignment.Top) } }, 110);
            }
            default:
            {
                var art = Art(game, 360, 540, 26, 480);
                art.BoxShadow = BoxShadows.Parse("0 0 140 14 #90C8B0FF");
                return Top(art, 150);
            }
        }
    }

    // ---------- Rangliste ----------

    public Control Ranking(IReadOnlyList<(Game Game, long Seconds)> top)
    {
        var most = Math.Max(1, top[0].Seconds);
        static string Hours(long s) => YearShow.Hours(s);
        double Share(int i) => (double)top[i].Seconds / most;
        switch (_id)
        {
            case "xbox":
            {
                var first = new Border
                {
                    Width = 440, Height = 620, Background = B("#F01A221C"), CornerRadius = new CornerRadius(8), ClipToBounds = true, BorderBrush = B("#3ED13E"), BorderThickness = new Thickness(0, 6, 0, 0),
                    Child = Ui.Column(0, Art(top[0].Game, 440, 440, 0, 500, false), new Border { Padding = new Thickness(26, 18), Child = Ui.Column(8, Ui.Text("1  " + top[0].Game.Title, 34, Colors.White, FontWeight.Bold, 388), Ui.Text(Hours(top[0].Seconds), 28, C("#A8F0A0"), FontWeight.SemiBold), Decor.Bar(388, 10, 1, B("#3ED13E"), Ui.Brush(Colors.White, 0.12), 2)) })
                };
                var others = new WrapPanel { Width = 1240, ItemSpacing = 20, LineSpacing = 20, Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                for (var i = 1; i < top.Count; i++)
                    others.Children.Add(new Border
                    {
                        Width = 600, Height = 300, Background = B("#F01A221C"), CornerRadius = new CornerRadius(8), ClipToBounds = true,
                        Child = Ui.Row(28, Art(top[i].Game, 200, 300, 0, 320, false), Ui.Column(10, Ui.Text((i + 1).ToString(), 54, C("#3ED13E"), FontWeight.Bold), Ui.Text(top[i].Game.Title, 30, Colors.White, FontWeight.SemiBold, 340), Ui.Text(Hours(top[i].Seconds), 25, C("#C4D2C6")), Decor.Bar(330, 8, Share(i), B("#3ED13E"), Ui.Brush(Colors.White, 0.12), 2)).At(HorizontalAlignment.Left, VerticalAlignment.Center))
                    });
                return Ui.Row(20, first, others).At(HorizontalAlignment.Center, VerticalAlignment.Top, new Thickness(0, 100, 0, 0));
            }
            case "ps5":
            {
                var row = Ui.Row(38);
                foreach (var (i, (g, s)) in top.Index())
                {
                    var w = i switch { 0 => 300.0, 1 => 236, 2 => 206, 3 => 186, _ => 170 };
                    var art = Art(g, w, w * 1.5, 22, 420, false);
                    art.BoxShadow = BoxShadows.Parse(i == 0 ? "0 0 90 6 #80A8C4FF" : "0 20 50 0 #90000000");
                    var text = Ui.Column(2, Ui.Text($"{i + 1}  {g.Title}", i == 0 ? 29 : 24, Colors.White, FontWeight.Medium, w + 26), Ui.Text(Hours(s), i == 0 ? 25 : 22, C("#D0DAF4")));
                    text.Margin = new Thickness(4, 16, 0, 0);
                    row.Children.Add(Rise(new StackPanel { Width = w + 30, VerticalAlignment = VerticalAlignment.Bottom, Children = { art.At(HorizontalAlignment.Left, VerticalAlignment.Bottom), text } }, 0.25 + i * 0.1));
                }
                return row.At(HorizontalAlignment.Center, VerticalAlignment.Top, new Thickness(0, 170, 0, 0));
            }
            case "ps4":
            {
                var rows = Ui.Column(0);
                foreach (var (i, (g, s)) in top.Index())
                {
                    var bar = Decor.Bar(1480, 3, Share(i), Ui.Brush(Colors.White), Ui.Brush(Colors.White, 0.18), 0);
                    rows.Children.Add(Rise(new Panel
                    {
                        Width = 1600, Height = 118,
                        Children =
                        {
                            Ui.Text((i + 1).ToString(), 56, Colors.White, FontWeight.Thin).At(HorizontalAlignment.Left, VerticalAlignment.Center), Art(g, 66, 99, 2, 160, false).At(HorizontalAlignment.Left, VerticalAlignment.Center, new Thickness(76, 0, 0, 0)),
                            Ui.Text(g.Title, 34, Colors.White, FontWeight.Light, 1050).At(HorizontalAlignment.Left, VerticalAlignment.Center, new Thickness(176, 0, 0, 0)), Ui.Text(Hours(s), 32, Colors.White, FontWeight.Light).At(HorizontalAlignment.Right, VerticalAlignment.Center),
                            bar.At(HorizontalAlignment.Right, VerticalAlignment.Bottom)
                        }
                    }, 0.2 + i * 0.09));
                }
                return Band(rows, 110);
            }
            default:
            {
                var rows = Ui.Column(18);
                foreach (var (i, (g, s)) in top.Index())
                {
                    var color = C(Fun[i % Fun.Length]);
                    var number = new Border { Width = 68, Height = 68, CornerRadius = new CornerRadius(34), Background = Ui.Brush(color), Child = Ui.Text((i + 1).ToString(), 38, Colors.White, FontWeight.Black).At(HorizontalAlignment.Center, VerticalAlignment.Center), VerticalAlignment = VerticalAlignment.Center };
                    var text = Ui.Column(8, new Panel { Width = 900, Children = { Ui.Text(g.Title, 30, C("#2B2B2B"), FontWeight.Bold, 680).At(HorizontalAlignment.Left, VerticalAlignment.Center), Ui.Text(Hours(s), 28, C("#4A4D50"), FontWeight.SemiBold).At(HorizontalAlignment.Right, VerticalAlignment.Center) } }, Decor.Bar(900, 28, Share(i), Ui.Brush(color), B("#E9E9EC")));
                    text.VerticalAlignment = VerticalAlignment.Center;
                    rows.Children.Add(Ui.Row(26, number, Art(g, 68, 102, 14, 160, false), text));
                }
                return new Border { Background = Brushes.White, CornerRadius = new CornerRadius(40), Padding = new Thickness(46, 34), Child = rows, BoxShadow = BoxShadows.Parse("0 20 0 0 #28000000") }.At(HorizontalAlignment.Center, VerticalAlignment.Top, new Thickness(0, 84, 0, 0));
            }
        }
    }

    /// <summary>Steigt weich an seinen Platz.</summary>
    private T Rise<T>(T control, double at) where T : Control
    {
        control.Opacity = 0;
        control.RenderTransform = Avalonia.Media.Transformation.TransformOperations.Parse("translateY(46px)");
        control.Transitions = [Ui.Number(Visual.OpacityProperty, 600), Ui.Move(700)];
        after(at, () => { control.Opacity = 1; control.RenderTransform = Avalonia.Media.Transformation.TransformOperations.Parse("translateY(0px)"); });
        return control;
    }

    /// <summary>Blaues Band über die ganze Breite.</summary>
    private static Border Band(Control content, double top) => new()
    {
        Width = 1920, Height = double.NaN, Padding = new Thickness(0, 22), Margin = new Thickness(0, top, 0, 0), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
        Background = Decor.Fade(C("#D00A3C80"), C("#D0052050")), BorderBrush = Ui.Brush(Colors.White, 0.5), BorderThickness = new Thickness(0, 2), Child = content.At(HorizontalAlignment.Center, VerticalAlignment.Center)
    };

    // ---------- Monate ----------

    public Control Months(IReadOnlyList<long> months)
    {
        var most = Math.Max(1, months.Max());
        static string Name(int m) => De.DateTimeFormat.GetAbbreviatedMonthName(m + 1).TrimEnd('.')[..3];
        string Value(int m) => YearShow.Hours(months[m]);
        double Share(int m) => (double)months[m] / most;
        bool Peak(int m) => months[m] == most;
        TextBlock Label(string text, double size, Color color, FontWeight weight = FontWeight.Medium) => Ui.Text(text, size, color, weight).With(t => (t.HorizontalAlignment, t.TextTrimming) = (HorizontalAlignment.Center, TextTrimming.None));
        switch (_id)
        {
            case "xbox":
            {
                // Zwölf Säulen aus Energiezellen
                var row = Ui.Row(22);
                for (var m = 0; m < 12; m++)
                {
                    var cells = Ui.Column(7);
                    var lit = months[m] == 0 ? 0 : Math.Max(1, (int)Math.Round(Share(m) * 12));
                    for (var k = 11; k >= 0; k--)
                    {
                        var cell = new Border { Width = 104, Height = 30, CornerRadius = new CornerRadius(4), Background = Ui.Brush(Colors.White, 0.08) };
                        if (k < lit)
                        {
                            var tone = Decor.Mix(C("#0E6A0E"), C("#8CFF6C"), k / 11.0);
                            after(0.35 + m * 0.04 + k * 0.035, () => { cell.Background = Ui.Brush(tone); if (k == lit - 1) cell.BoxShadow = new BoxShadows(new BoxShadow { Blur = 26, Spread = 2, Color = Decor.Alpha(tone, 0.7) }); });
                        }
                        cells.Children.Add(cell);
                    }
                    row.Children.Add(new StackPanel { Width = 116, Spacing = 12, Children = { Label(Peak(m) ? Value(m) : "", 24, C("#B8FFA8"), FontWeight.Bold).With(t => t.Height = 32), cells, Label(Name(m), 24, Colors.White, FontWeight.SemiBold) } });
                }
                return row.At(HorizontalAlignment.Center, VerticalAlignment.Top, new Thickness(0, 120, 0, 0));
            }
            case "ps5":
            {
                // Ein Lichtband, das durch das Jahr läuft
                const double w = 1500, h = 400;
                Point At(int m) => new((m + 0.5) * w / 12, h - 24 - (h - 90) * Share(m));
                var shape = new System.Text.StringBuilder();
                void Add(FormattableString s) => shape.Append(FormattableString.Invariant(s));
                Add($"M{At(0).X:0} {At(0).Y:0}");
                for (var m = 1; m < 12; m++) { var (a, b) = (At(m - 1), At(m)); var mid = (a.X + b.X) / 2; Add($" C{mid:0} {a.Y:0} {mid:0} {b.Y:0} {b.X:0} {b.Y:0}"); }
                var line = shape.ToString();
                Add($" L{At(11).X:0} {h} L{At(0).X:0} {h} Z");
                Path Curve(string data, double thick, double o) => new() { Data = Geometry.Parse(data), StrokeThickness = thick, StrokeLineCap = PenLineCap.Round, Stroke = Ui.Brush(C("#CFE0FF"), o) };
                var canvas = new Canvas { Width = w, Height = h + 60 };
                canvas.Children.Add(new Path { Data = Geometry.Parse(shape.ToString()), Fill = Decor.Fade(C("#B06C96FF"), C("#006C96FF")) });
                canvas.Children.AddRange([Curve(line, 16, 0.14), Curve(line, 5, 1)]);
                for (var m = 0; m < 12; m++)
                {
                    var dot = new Ellipse { Width = Peak(m) ? 26 : 13, Height = Peak(m) ? 26 : 13, Fill = Brushes.White };
                    Canvas.SetLeft(dot, At(m).X - dot.Width / 2);
                    Canvas.SetTop(dot, At(m).Y - dot.Height / 2);
                    var name = new Panel { Width = 120, Children = { Label(Name(m), 23, Colors.White) } };
                    Canvas.SetLeft(name, At(m).X - 60);
                    Canvas.SetTop(name, h + 20);
                    canvas.Children.AddRange([dot, name]);
                    if (!Peak(m)) continue;
                    var value = new Panel { Width = 200, Children = { Label(Value(m), 28, Colors.White, FontWeight.SemiBold) } };
                    Canvas.SetLeft(value, At(m).X - 100);
                    Canvas.SetTop(value, At(m).Y - 58);
                    canvas.Children.Add(value);
                }
                var window = new Border { Width = 0, Height = h + 60, ClipToBounds = true, HorizontalAlignment = HorizontalAlignment.Left, Child = canvas.At(HorizontalAlignment.Left, VerticalAlignment.Top), Transitions = [Ui.Number(Layoutable.WidthProperty, 1800)] };
                after(0.4, () => window.Width = w);
                return new Border { Background = B("#05070F", 0.62), BorderBrush = Ui.Brush(Colors.White, 0.12), BorderThickness = new Thickness(1.5), CornerRadius = new CornerRadius(36), Padding = new Thickness(40, 44, 40, 24), Child = new Panel { Width = w, Children = { window } } }.At(HorizontalAlignment.Center, VerticalAlignment.Top, new Thickness(0, 180, 0, 0));
            }
            case "switch":
            {
                // Je mehr gespielt, desto größer der Ballon
                var grid = new WrapPanel { Width = 1320 };
                for (var m = 0; m < 12; m++)
                {
                    var size = months[m] == 0 ? 26 : 46 + 140 * Math.Sqrt(Share(m));
                    var ball = Pop(new Border { Width = size, Height = size, CornerRadius = new CornerRadius(size / 2), Background = B(Fun[m % Fun.Length], months[m] == 0 ? 0.3 : 1), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Child = size > 120 ? Label(Value(m), size / 6.6, Colors.White, FontWeight.Bold).At(HorizontalAlignment.Center, VerticalAlignment.Center) : null }, 0.3 + m * 0.05, 0);
                    grid.Children.Add(new StackPanel { Width = 220, Height = 262, Children = { new Panel { Height = 200, Children = { ball } }, Label(Name(m), 27, C("#2B2B2B"), FontWeight.Bold) } });
                }
                return new Border { Background = Brushes.White, CornerRadius = new CornerRadius(40), Padding = new Thickness(40, 26, 40, 8), Child = grid, BoxShadow = BoxShadows.Parse("0 20 0 0 #28000000") }.At(HorizontalAlignment.Center, VerticalAlignment.Top, new Thickness(0, 110, 0, 0));
            }
            default:
            {
                var row = Ui.Row(0);
                for (var m = 0; m < 12; m++)
                {
                    var bar = new Border { Width = 46, Height = 2, Background = Peak(m) ? Brushes.White : B("#7CC4FF"), VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Center, Transitions = [Ui.Number(Layoutable.HeightProperty, 1000)] };
                    var height = Math.Max(2, 330 * Share(m));
                    after(0.5 + m * 0.06, () => bar.Height = height);
                    row.Children.Add(new StackPanel { Width = 132, Spacing = 12, Children = { new Panel { Height = 380, Children = { Ui.Column(10, Label(Peak(m) ? Value(m) : "", 24, Colors.White, FontWeight.Light), bar).At(HorizontalAlignment.Center, VerticalAlignment.Bottom) } }, new Border { Height = 1, Background = Ui.Brush(Colors.White, 0.5) }, Label(Name(m), 25, Colors.White, FontWeight.Light) } });
                }
                return Band(row, 200);
            }
        }
    }

    // ---------- Bild zum Teilen ----------

    /// <summary>Verlauf, leise Schrift und Akzent der Zusammenfassung.</summary>
    public (Color[] Back, Color Soft, Color Accent) Card => _id switch
    {
        "xbox" => ([C("#1C6A22"), C("#0B140D"), C("#0F3A16")], C("#BFD6C2"), C("#8CF07C")),
        "ps4" => ([C("#1262BE"), C("#04204F"), C("#0A3A80")], C("#BBD2F2"), C("#9CDCFF")),
        "switch" => ([C("#D7263D"), C("#C81E36"), C("#A8142A")], C("#FFE1E5"), C("#FFE27A")),
        "gameview" => ([Blick.Ink, Blick.Ink, Blick.Ink], Blick.Ash, Blick.Bone),
        _ => ([C("#24408F"), C("#0B1030"), C("#3A2288")], C("#C2CCF0"), C("#B8C8FF"))
    };
}

/// <summary>Farbiges Papier mit großen Formen. Eine neue Farbe breitet sich als Kreis von unten aus.</summary>
internal sealed class Paper : Control
{
    private static readonly IBrush[] Bits = [Brushes.White, Ui.Brush(Color.Parse("#FFD23F")), Ui.Brush(Color.Parse("#7CE0F4")), Ui.Brush(Color.Parse("#FF9CB0")), Ui.Brush(Color.Parse("#9CF0B4"))];
    private readonly (double X, double Y, double Speed, double Size, double Phase)[] _bits;
    private Color _old = Color.Parse("#D7263D"), _now = Color.Parse("#D7263D");
    private double _since = -10, _party = -100;
    private readonly Func<double> _clock;
    private double Time => _clock();

    public Paper(Func<double> clock)
    {
        (_clock, IsHitTestVisible) = (clock, false);
        var r = new Random(5);
        _bits = Enumerable.Range(0, 80).Select(_ => (r.NextDouble(), r.NextDouble(), 0.5 + r.NextDouble(), r.NextDouble(), r.NextDouble() * Math.Tau)).ToArray();
    }

    /// <param name="party">Mit Konfetti.</param>
    public void Turn(Color to, bool party) { (_old, _now, _since) = (_now, to, Time); _party = party ? Time : -100; }

    public override void Render(DrawingContext g)
    {
        var (w, h, t) = (Bounds.Width, Bounds.Height, Time);
        var age = Math.Clamp((t - _since) / 0.75, 0, 1);
        g.FillRectangle(Ui.Brush(age < 1 ? _old : _now), new Rect(0, 0, w, h));
        if (age < 1) { var r = Math.Sqrt(w * w / 4 + h * h) * 1.02 * (1 - Math.Pow(1 - age, 3)); g.DrawEllipse(Ui.Brush(_now), null, new Point(w / 2, h), r, r); }
        // Große helle Formen, die langsam ziehen
        var pen = new Pen(Ui.Brush(Colors.White, 0.13), 26);
        for (var i = 0; i < 9; i++)
        {
            var (x, y, speed, size, phase) = _bits[i];
            var side = 170 + 230 * size;
            var at = new Point(x * w + 60 * Math.Sin(t * 0.2 * speed + phase), (y + t * -0.012 * speed) is var v ? (v - Math.Floor(v)) * (h + 500) - 250 : 0);
            using (g.PushTransform(Matrix.CreateRotation(t * 0.10 * speed + phase) * Matrix.CreateTranslation(at.X, at.Y)))
                if (i % 3 == 0) g.DrawEllipse(null, pen, default, side / 2, side / 2);
                else if (i % 3 == 1) g.DrawRectangle(null, pen, new RoundedRect(new Rect(-side / 2, -side / 2, side, side), 46));
                else { g.DrawLine(pen, new Point(-side / 2, 0), new Point(side / 2, 0)); g.DrawLine(pen, new Point(0, -side / 2), new Point(0, side / 2)); }
        }
        var fall = t - _party;
        if (fall > 60) return;
        for (var i = 9; i < _bits.Length; i++)
        {
            var (x, y, speed, size, phase) = _bits[i];
            var way = fall * 0.16 * speed - y;
            if (way < 0) continue;
            var (px, py) = (x * w + 50 * Math.Sin(t * speed + phase), (way - Math.Floor(way)) * (h + 80) - 40);
            using (g.PushTransform(Matrix.CreateScale(1, Math.Cos(t * 3 * speed + phase)) * Matrix.CreateRotation(t * speed + phase) * Matrix.CreateTranslation(px, py)))
                g.DrawRectangle(Bits[i % Bits.Length], null, new RoundedRect(new Rect(-8 - 5 * size, -13 - 5 * size, 16 + 10 * size, 26 + 10 * size), 5));
        }
    }
}
