using Avalonia;
using Avalonia.Controls;
using Path = Avalonia.Controls.Shapes.Path;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Transformation;
using Avalonia.Threading;
using Gameview.Capture;
using Gameview.Core;

namespace Gameview;

// Die Galerie: Mosaik, Filmstreifen, Liste mit Vorschau, Fotoalbum oder Bilder an der Leine.
public sealed partial class MainView
{
    /// <param name="Pick">Baut den anwählbaren Rahmen um den Inhalt.</param>
    private sealed record Album(List<CaptureItem> Shown, string Title, string Count, bool OneGame, Func<CaptureItem, double, double, Control?, NavItem> Pick);

    public void ShowGallery(Game? only = null, string? focus = null)
    {
        const int most = 150;
        var all = Model.Demo && Captures.Root is null ? [] : Captures.List(only?.Title);
        Overlay? me = null;
        void Reopen(string? key) { Remove(me!); ShowGallery(only, key); }
        if (all.Count == 0)
        {
            Menu("Galerie", "Noch keine Aufnahmen" + (only is null ? "" : $" aus {only.Title}") + ".\n\nIm Spiel: Share-Taste kurz drücken für einen Screenshot, lange für einen Clip. Auf der Tastatur Strg+Alt+S und Strg+Alt+R, oder über das Schnellmenü.", [("OK", null, () => { })], 760);
            return;
        }
        var shown = all.Take(most).ToList();
        NavItem Pick(CaptureItem c, double w, double h, Control? content) => new()
        {
            Key = c.File, Group = "overlay", Width = w, Height = h, Confirm = () => View(shown, c, Reopen), Child = content
        };
        int clips = all.Count(c => c.Clip), shots = all.Count - clips;
        var parts = new[] { shots == 0 ? null : shots == 1 ? "1 Screenshot" : $"{shots} Screenshots", clips == 0 ? null : clips == 1 ? "1 Clip" : $"{clips} Clips" };
        var album = new Album(shown, only is null ? "Galerie" : $"Galerie: {only.Title}", string.Join(" und ", parts.OfType<string>()) + (all.Count > most ? $", die neuesten {most} sind zu sehen" : ""), only is not null, Pick);
        var page = new Panel { Background = Ui.Brush(Skin.BgBottom) };
        page.Children.AddRange(Skin.Id switch
        {
            "xbox" => GalleryMosaic(album),
            "ps5" => GalleryFilm(album),
            "ps4" => GalleryList(album),
            "switch" => GalleryAlbum(album),
            _ => GalleryLine(album)
        });
        page.Children.Add(OverlayHints((PadAction.Confirm, "Ansehen"), (PadAction.Menu, "Mehr"), (PadAction.Back, "Schließen")));
        me = Push(page, handle: a =>
        {
            if (a != PadAction.Menu || shown.FirstOrDefault(c => c.File == Nav.Current?.Key) is not { } c) return false;
            var next = shown.SkipWhile(x => x != c).Skip(1).FirstOrDefault() ?? shown.TakeWhile(x => x != c).LastOrDefault();
            CaptureMenu(c, () => Reopen(next?.File));
            return true;
        });
        if (focus is not null) Nav.FocusKey(focus);
    }

    private static string Taken(CaptureItem c) => c.Taken.ToString("d. MMM yyyy, HH:mm");

    private Panel Picture(CaptureItem c, int width)
    {
        var picture = new Panel { Background = Ui.Brush(Skin.Muted, 0.15), ClipToBounds = true };
        LoadInto(picture, c.Clip ? "clip:" + c.File : c.File, width);
        return picture;
    }

    /// <summary>Zeichen für einen Clip, bei Screenshots nichts.</summary>
    private static Control ClipMark(CaptureItem c, double size) => new Border
    {
        Width = size, Height = size, CornerRadius = new CornerRadius(size / 2), Background = Ui.Brush(Colors.Black, 0.6), IsVisible = c.Clip, Child = Ui.Icon("play", size * 0.5, Colors.White, true)
    }.At(HorizontalAlignment.Center, VerticalAlignment.Center);

    private Control GalleryHead(Album a, double size = 46)
    {
        var head = Ui.Column(4, Ui.Text(a.Title, size, Skin.Text, Skin.TitleWeight, 1500), Ui.Text(a.Count, 23, Skin.Muted));
        foreach (var line in head.Children) line.HorizontalAlignment = HorizontalAlignment.Left;
        return head;
    }

    /// <summary>Xbox: Mosaik, das Neueste ganz groß.</summary>
    private Control[] GalleryMosaic(Album a)
    {
        const double w = 420, h = 236, gap = 12;
        NavItem Tile(CaptureItem c, bool big)
        {
            var (tw, th) = big ? (2 * w + gap, 2 * h + gap) : (w, h);
            var band = new Border { VerticalAlignment = VerticalAlignment.Bottom, Height = big ? 84 : 0, ClipToBounds = true, Padding = new Thickness(18, 0), Transitions = [Ui.Number(HeightProperty, 200)], Child = Ui.Column(0, Ui.Text(c.Game, big ? 25 : 20, Colors.White, FontWeight.SemiBold, tw - 50), Ui.Text(Taken(c), big ? 20 : 17, Colors.White)).At(HorizontalAlignment.Left, VerticalAlignment.Center) };
            var item = a.Pick(c, tw, th, new Border { CornerRadius = new CornerRadius(4), ClipToBounds = true, Child = new Panel { Children = { Picture(c, big ? 960 : 480), ClipMark(c, big ? 110 : 64), band } } });
            (item.BorderThickness, item.Padding, item.CornerRadius) = (new Thickness(4), new Thickness(3), new CornerRadius(9));
            item.Look = on => { band.Height = on ? big ? 92 : 68 : big ? 84 : 0; band.Background = Ui.Brush(on ? Skin.Accent : Colors.Black, on ? 1 : 0.55); item.BorderBrush = on ? Ui.Brush(Skin.Ring) : Brushes.Transparent; };
            item.Look(false);
            return item;
        }
        var few = a.Shown.Count < 5;
        var rest = new WrapPanel { ItemSpacing = gap, LineSpacing = gap };
        rest.Children.AddRange(a.Shown.Skip(few ? 0 : 5).Select(c => Tile(c, false)));
        var column = Ui.Column(gap, GalleryHead(a));
        if (!few)
        {
            var beside = new WrapPanel { ItemSpacing = gap, LineSpacing = gap, Width = 2 * w + gap };
            beside.Children.AddRange(a.Shown.Skip(1).Take(4).Select(c => Tile(c, false)));
            var top = Ui.Row(gap, Tile(a.Shown[0], true), beside);
            Style.Cascade(Skin, [top.Children[0], .. beside.Children]);
            top.Margin = new Thickness(0, 16, 0, 0);
            column.Children.Add(top);
        }
        column.Children.Add(rest);
        column.Margin = new Thickness(100, 56, 80, 100);
        return [new Ambient(Skin), Rolling(column), Footer()];
    }

    /// <summary>PS5: das gewählte Bild füllt den Schirm, unten läuft der Filmstreifen.</summary>
    private Control[] GalleryFilm(Album a)
    {
        const double small = 230, big = 330;
        var stage = new Panel { ClipToBounds = true };
        var name = Ui.Text("", 48, Skin.Text, Skin.TitleWeight, 1200);
        var fact = Ui.Text("", 24, Skin.Muted);
        CaptureItem? now = null;
        void Tell(CaptureItem c)
        {
            now = c;
            name.Text = c.Game;
            fact.Text = $"{(c.Clip ? "Clip" : "Screenshot")}   ·   {Taken(c)}   ·   {a.Shown.IndexOf(c) + 1} von {a.Shown.Count}";
            // Wer schnell blättert, lädt nicht jedes Bild in groß
            DispatcherTimer.RunOnce(async () =>
            {
                if (now != c || await Images.Load(c.Clip ? "clip:" + c.File : c.File, 1600) is not { } bitmap || now != c) return;
                var picture = new Image { Source = bitmap, Stretch = Stretch.UniformToFill, Opacity = 0, Transitions = [Ui.Number(OpacityProperty, 380)] };
                stage.Children.Add(picture);
                Dispatcher.UIThread.Post(() => picture.Opacity = 1, DispatcherPriority.Background);
                DispatcherTimer.RunOnce(() => { while (stage.Children.Count > 1 && stage.Children[0] != picture) stage.Children.RemoveAt(0); }, TimeSpan.FromMilliseconds(420));
            }, TimeSpan.FromMilliseconds(140));
        }
        var strip = new Shelf(small, big, 0.5625, 14, VerticalAlignment.Bottom);
        strip.Scrolled += i => Nav.Focus(i);
        foreach (var c in a.Shown)
        {
            var item = a.Pick(c, small, small * 0.5625, new Border { CornerRadius = new CornerRadius(13), ClipToBounds = true, Child = new Panel { Children = { Picture(c, 480), ClipMark(c, 48) } } });
            (item.CornerRadius, item.OnFocus, item.Transitions) = (new CornerRadius(14), () => Tell(c), [Ui.Number(WidthProperty, 220), Ui.Number(HeightProperty, 220)]);
            strip.Add(item);
        }
        var words = Ui.Column(4, Ui.Text(a.Title, 24, Skin.Text, FontWeight.Medium), name, fact);
        foreach (var line in words.Children) line.HorizontalAlignment = HorizontalAlignment.Left;
        return
        [
            stage, new Panel { VerticalAlignment = VerticalAlignment.Bottom, Height = 760, Background = Decor.Fade(Color.Parse("#0005060A"), Color.Parse("#F005060A")) },
            words.At(HorizontalAlignment.Left, VerticalAlignment.Bottom, new Thickness(104, 0, 0, 318)), strip.At(HorizontalAlignment.Stretch, VerticalAlignment.Bottom, new Thickness(100, 0, 0, 100))
        ];
    }

    /// <summary>PS4: links die Vorschau, rechts die Liste nach Spielen.</summary>
    private Control[] GalleryList(Album a)
    {
        const double width = 760;
        var preview = new Panel { Width = 880, Height = 495, ClipToBounds = true, Background = Ui.Brush(Colors.Black, 0.3) };
        var name = Ui.Text("", 34, Skin.Text, Skin.TitleWeight, 880);
        var fact = Ui.Text("", 22, Skin.Muted);
        CaptureItem? now = null;
        void Tell(CaptureItem c)
        {
            now = c;
            (name.Text, fact.Text) = (c.Game, $"{(c.Clip ? "Clip" : "Screenshot")}, {Taken(c)}");
            DispatcherTimer.RunOnce(() => { if (now != c) return; preview.Children.Clear(); preview.Children.AddRange([Picture(c, 960), ClipMark(c, 110)]); }, TimeSpan.FromMilliseconds(110));
        }
        var list = Ui.Column(0);
        foreach (var group in a.Shown.GroupBy(c => c.Game))
        {
            var head = Ui.Row(14, Ui.Icon("folder", 26, Skin.Text), Ui.Text(group.Key, 26, Skin.Text, FontWeight.Light, 560), Ui.Text(group.Count().ToString(), 24, Skin.Muted));
            head.Margin = new Thickness(6, list.Children.Count == 0 ? 0 : 30, 0, 12);
            list.Children.Add(head);
            foreach (var c in group)
            {
                var item = a.Pick(c, width, 104, new Panel
                {
                    Children =
                    {
                        Ui.Row(26, new Border { Width = 153, Height = 86, ClipToBounds = true, Child = Picture(c, 320) }, Ui.Text(c.Taken.ToString("d. MMMM yyyy"), 25, Skin.Text, FontWeight.Light)).At(HorizontalAlignment.Left, VerticalAlignment.Center),
                        Ui.Row(18, Ui.Text(c.Taken.ToString("HH:mm"), 22, Skin.Muted), Ui.Icon(c.Clip ? "play" : "camera", 26, Skin.Muted)).At(HorizontalAlignment.Right, VerticalAlignment.Center)
                    }
                });
                (item.BorderThickness, item.Padding, item.OnFocus) = (new Thickness(0, 0, 0, 1.5), new Thickness(8, 0, 22, 0), () => Tell(c));
                item.Look = on => { item.Background = on ? Decor.Fade(Color.Parse("#C01E88E5"), Color.Parse("#301E88E5"), 1, 0) : Brushes.Transparent; item.BorderBrush = Ui.Brush(Colors.White, on ? 0.9 : 0.18); };
                item.Look(false);
                list.Children.Add(item);
            }
        }
        list.Margin = new Thickness(0, 0, 0, 40);
        var roll = Rolling(list);
        roll.Width = width;
        var left = Ui.Column(18, GalleryHead(a, 50), new Border { Child = preview, BorderBrush = Ui.Brush(Colors.White, 0.7), BorderThickness = new Thickness(2), BoxShadow = BoxShadows.Parse("0 0 60 0 #70000000") }, name, fact);
        foreach (var line in left.Children) line.HorizontalAlignment = HorizontalAlignment.Left;
        return [new Panel { Background = Decor.Fade(Skin.BgTop, Skin.BgBottom) }, new Ambient(Skin), left.At(HorizontalAlignment.Left, VerticalAlignment.Top, new Thickness(100, 110, 0, 0)), roll.At(HorizontalAlignment.Right, VerticalAlignment.Stretch, new Thickness(0, 110, 90, 84))];
    }

    /// <summary>Switch: weißes Album, nach Monaten geordnet.</summary>
    private Control[] GalleryAlbum(Album a)
    {
        const double w = 370, h = 208;
        var column = Ui.Column(16);
        foreach (var month in a.Shown.GroupBy(c => c.Taken.ToString("MMMM yyyy")))
        {
            var head = Ui.Row(14, new Border { Width = 8, Height = 28, Background = Ui.Brush(Skin.Accent), CornerRadius = new CornerRadius(2) }, Ui.Text(month.Key, 27, Skin.Text, FontWeight.SemiBold));
            head.Margin = new Thickness(6, column.Children.Count == 0 ? 0 : 20, 0, 0);
            var grid = new WrapPanel { ItemSpacing = 10, LineSpacing = 10 };
            foreach (var c in month)
            {
                var item = a.Pick(c, w, h, new Border { ClipToBounds = true, CornerRadius = new CornerRadius(3), Child = new Panel { Children = { Picture(c, 480), ClipMark(c, 58) } } });
                (item.Padding, item.CornerRadius, item.RenderTransform, item.Transitions) = (new Thickness(6), new CornerRadius(8), Ui.Scale(1), [Ui.Move(200)]);
                item.Look = on => { item.RenderTransform = Ui.Scale(on ? 1.04 : 1); item.ZIndex = on ? 1 : 0; item.Background = on ? Brushes.White : Brushes.Transparent; };
                item.Look(false);
                grid.Children.Add(item);
            }
            Style.Cascade(Skin, grid.Children);
            column.Children.AddRange([head, grid]);
        }
        column.Margin = new Thickness(56, 34, 40, 50);
        var red = new Border { Width = 72, Height = 72, CornerRadius = new CornerRadius(36), Background = Ui.Brush(Color.Parse("#12A5C4")), Child = Ui.Icon("camera", 38, Colors.White) };
        return
        [
            new Panel { Background = Decor.Fade(Skin.BgTop, Skin.BgBottom) }, new Ambient(Skin),
            Ui.Row(22, red, GalleryHead(a, 40)).At(HorizontalAlignment.Left, VerticalAlignment.Top, new Thickness(120, 34, 0, 0)),
            new Border { Width = 1680, CornerRadius = new CornerRadius(18), Background = Brushes.White, BoxShadow = BoxShadows.Parse("0 12 46 0 #30000000"), ClipToBounds = true, Child = Rolling(column) }.At(HorizontalAlignment.Center, VerticalAlignment.Stretch, new Thickness(0, 136, 0, 84))
        ];
    }

    /// <summary>Gameview: Sofortbilder an der Leine.</summary>
    private Control[] GalleryLine(Album a)
    {
        const int per = 5;
        var lines = Ui.Column(34);
        foreach (var (n, part) in a.Shown.Chunk(per).Index())
        {
            var row = Ui.Row(22);
            row.Margin = new Thickness(20, 30, 0, 0);
            foreach (var (i, c) in part.Index())
            {
                var tilt = ((n * 5 + i) * 37 % 9 - 4) * 0.8;
                var sheet = new Border
                {
                    Background = Ui.Brush(Color.Parse("#FBF6EA")), Padding = new Thickness(12, 12, 12, 0), BoxShadow = BoxShadows.Parse("0 14 30 0 #90000000"), RenderTransformOrigin = new RelativePoint(0.5, 0, RelativeUnit.Relative), Transitions = [Ui.Move(320)],
                    Child = Ui.Column(8, new Border { Width = 292, Height = 200, ClipToBounds = true, Child = new Panel { Children = { Picture(c, 480), ClipMark(c, 58) } } },
                        Ui.Text(a.OneGame ? c.Taken.ToString("d. MMMM yyyy") : c.Game, 20, Color.Parse("#3A2A16"), FontWeight.SemiBold, 288).At(HorizontalAlignment.Center, VerticalAlignment.Center), Ui.Text(a.OneGame ? c.Taken.ToString("HH:mm") : c.Taken.ToString("d. MMM yyyy"), 16, Color.Parse("#8A6B40")).At(HorizontalAlignment.Center, VerticalAlignment.Center, new Thickness(0, -6, 0, 10)))
                };
                var peg = new Border { Width = 16, Height = 46, CornerRadius = new CornerRadius(4), Background = Decor.Fade(Color.Parse("#E8B878"), Color.Parse("#8A5626")), BoxShadow = BoxShadows.Parse("0 3 6 0 #60000000") };
                var sag = 26 * Math.Sin(Math.PI * (i + 0.5) / per);
                var item = a.Pick(c, 322, 326, new Panel { Margin = new Thickness(0, sag, 0, 0), Children = { sheet.At(HorizontalAlignment.Center, VerticalAlignment.Top, new Thickness(0, 14, 0, 0)), peg.At(HorizontalAlignment.Center, VerticalAlignment.Top, new Thickness(0, -6, 0, 0)) } });
                item.CornerRadius = new CornerRadius(10);
                item.Look = on => { sheet.RenderTransform = TransformOperations.Parse(FormattableString.Invariant($"rotate({(on ? 0 : tilt)}deg) scale({(on ? 1.05 : 1)})")); item.ZIndex = on ? 1 : 0; };
                item.Look(false);
                row.Children.Add(item);
            }
            var rope = new Path { Data = Geometry.Parse("M0 34 Q 880 86 1760 34"), Stroke = Ui.Brush(Color.Parse("#D9B98A"), 0.9), StrokeThickness = 4, IsHitTestVisible = false };
            lines.Children.Add(new Panel { Children = { rope, row } });
        }
        lines.Margin = new Thickness(0, 0, 0, 70);
        Style.Cascade(Skin, lines.Children);
        var roll = Rolling(lines);
        return [new Panel { Background = Decor.Fade(Color.Parse("#173630"), Color.Parse("#081210")) }, new Ambient(Skin), GalleryHead(a).At(HorizontalAlignment.Left, VerticalAlignment.Top, new Thickness(104, 44, 0, 0)), roll.At(HorizontalAlignment.Stretch, VerticalAlignment.Stretch, new Thickness(80, 146, 60, 70))];
    }
}
