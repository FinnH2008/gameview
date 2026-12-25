using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Transformation;
using Gameview.Core;
using Gameview.Core.Library;

namespace Gameview;

// Die Spielseite. Überall dieselben Möglichkeiten, aber in jedem Skin anders angeordnet.
public sealed partial class MainView
{
    /// <summary>Etwas, das man auf der Spielseite tun kann.</summary>
    private sealed record Deed(string Key, string Label, string Icon, Action Run, string Value = "");

    private sealed record Sheet(Game Game, Deed Play, List<Deed> Deeds, IReadOnlyList<Trophy> Trophies, List<(string Label, string Value, string Icon)> Facts, string About)
    {
        public int Done => Trophies.Count(t => t.Unlocked is not null);
        public double Share => Trophies.Count == 0 ? 0 : (double)Done / Trophies.Count;
        public Deed? Find(string key) => Deeds.FirstOrDefault(d => d.Key == key);
    }

    public async void ShowDetails(Game g, string? focus = null)
    {
        Overlay? me = null;
        void Reopen(string key) { Remove(me!); Rebuild(); ShowDetails(g, key); }
        var page = new Panel { Background = Ui.Brush(Skin.BgBottom) };

        void Fill(IReadOnlyList<Trophy> trophies)
        {
            var folders = Model.Config.Folders.Where(f => f.Games.Contains(g.Id)).Select(f => f.Name).ToList();
            var deeds = new List<Deed>
            {
                new("fav", g.Favorite ? "Kein Favorit mehr" : "Favorit", "heart", () => { Model.ToggleFavorite(g); Reopen("fav"); }),
                new("folder", "Ordner", "folder", () => ShowFolders(g, () => Reopen("folder")), string.Join(", ", folders)),
                new("gallery", "Galerie", "camera", () => ShowGallery(g)),
                new("cover", "Cover ändern", "image", () => ChangeArt(g, false, () => Reopen("cover")), g.CustomCover is null ? "" : "Eigenes"),
                new("hero", "Hintergrund ändern", "image", () => ChangeArt(g, true, () => Reopen("hero")), g.CustomHero is null ? "" : "Eigener"),
                new("music", "Musik", "music", () => ChooseMusic(g, () => Reopen("music")), Model.Config.GameMusic.GetValueOrDefault(g.Id) switch { null => "Automatisch", "-" => "Aus", _ => "Eigene" }),
                new("trigger", "Trigger", "pad", () => ChooseTriggers(g, () => Reopen("trigger")))
            };
            if (Model.TuneKindOf(g) != Core.Compat.TuneKind.None) deeds.Insert(3, new("tune", "Leistung", "bolt", () => ShowTuning(g, () => Reopen("tune"))));
            if (trophies.Count > 0) deeds.Insert(0, new("trophies", TrophyWord, "trophy", () => ShowTrophies(g, trophies), $"{trophies.Count(t => t.Unlocked is not null)} von {trophies.Count}"));
            List<(string, string, string)> facts =
            [
                ("Spielzeit", Ui.PlayTime(g.PlaySeconds), "gauge"), ("Zuletzt gespielt", g.LastPlayed is { } last ? Ui.Ago(last) : "noch nie", "play"),
                (g.Emulator is null ? "Launcher" : "Konsole", g.Emulator is null ? g.Store : $"{g.Store}, läuft mit {g.Emulator}", "grid")
            ];
            if (g.Folders.Count > 0) facts.Add(("Installiert in", Model.SizeOf(g) is > 0 and { } size ? $"{g.Folders[0]}   ·   {Ui.Size(size)}" : g.Folders[0], "folder"));
            var sheet = new Sheet(g, new("Spielen", "Spielen", "play", () => { Remove(me!); Launch(g); }), deeds, trophies, facts, Model.Info.Get(g)?.Description ?? "");
            page.Children.Clear();
            page.Children.AddRange(Skin.Id switch
            {
                "xbox" => DetailTiles(sheet),
                "ps5" => DetailStage(sheet),
                "ps4" => DetailList(sheet),
                "switch" => DetailCard(sheet),
                _ => DetailCase(sheet)
            });
            page.Children.Add(OverlayHints((PadAction.Confirm, "Auswählen"), (PadAction.Back, "Zurück")));
        }

        var loading = Model.Trophies(g);
        var instant = loading.IsCompletedSuccessfully;
        Fill(instant ? loading.Result : []);
        me = Push(page);
        Music?.Want(g);
        if (focus is not null) Nav.FocusKey(focus);
        void Late(IReadOnlyList<Trophy> list)
        {
            if (list.Count == 0 || _overlays.Count == 0 || _overlays[^1] != me) return;
            var key = Nav.Current?.Key;
            Fill(list);
            UpdateLayout();
            Nav.FocusKey(key);
        }
        var known = await loading;
        if (!instant) Late(known);
        if (!Model.TrophiesFromAfar(g)) return;
        var fresh = await Model.FreshTrophies(g, known);
        if (!fresh.SequenceEqual(known)) Late(fresh);
    }

    private static NavItem Thing(Deed d, double w, double h, double radius, double border = 4) => new()
    {
        Key = d.Key, Group = "overlay", Confirm = d.Run, Width = w, Height = h, CornerRadius = new CornerRadius(radius), BorderThickness = new Thickness(border)
    };

    // ---------- Xbox: Kacheln unter dem großen Bild ----------

    private Control[] DetailTiles(Sheet s)
    {
        const double big = 344, small = 165, wide = 240;
        var green = Color.Parse("#3DDC50");
        NavItem Tile(Deed d, double w, double h, Func<bool, Control> face, bool primary = false)
        {
            var item = Thing(d, w, h, 9);
            item.Padding = new Thickness(3);
            item.Look = on =>
            {
                item.BorderBrush = on ? Ui.Brush(Skin.Ring) : Brushes.Transparent;
                item.Child = new Border { CornerRadius = new CornerRadius(4), ClipToBounds = true, Background = primary || on ? Ui.Brush(Skin.Accent) : Ui.Brush(Color.Parse("#232A25"), 0.94), Child = face(on) };
            };
            item.Look(false);
            return item;
        }
        var cover = new GameArt(s.Game, big, big, 420);
        cover.Show(true);
        var play = Tile(s.Play, big, big, _ => new Panel
        {
            Children =
            {
                new Border { Height = big, Child = Detach(cover), VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 0, 0, 0) },
                new Border { Height = 84, Background = Ui.Brush(Skin.Accent), VerticalAlignment = VerticalAlignment.Bottom, Child = Ui.Row(16, Ui.Icon("play", 32, Colors.White, true), Ui.Text("Spielen", 32, Colors.White, FontWeight.SemiBold)).At(HorizontalAlignment.Left, VerticalAlignment.Center, new Thickness(24, 0, 0, 0)) }
            }
        }, true);
        var row = Ui.Row(14, play);
        if (s.Find("trophies") is { } trophies)
            row.Children.Add(Tile(trophies, big, big, _ => new Panel
            {
                Children =
                {
                    Ui.Text("Erfolge", 26, Skin.Text, FontWeight.SemiBold).At(HorizontalAlignment.Left, VerticalAlignment.Top, new Thickness(22, 18, 0, 0)),
                    Decor.Ring(168, 14, s.Share, Ui.Brush(green), Ui.Brush(Colors.White, 0.15), Ui.Text($"{Math.Floor(s.Share * 100)} %", 38, Skin.Text, FontWeight.SemiBold)).At(HorizontalAlignment.Center, VerticalAlignment.Center, new Thickness(0, 6, 0, 0)),
                    Ui.Text(trophies.Value, 23, Skin.Text).At(HorizontalAlignment.Left, VerticalAlignment.Bottom, new Thickness(22, 0, 0, 16)),
                    Decor.Gem(26, s.Trophies.Any(t => t.Rare && t.Unlocked is not null)).At(HorizontalAlignment.Right, VerticalAlignment.Bottom, new Thickness(0, 0, 22, 20))
                }
            }));
        var rest = s.Deeds.Where(d => d.Key != "trophies").ToList();
        var columns = (rest.Count + 1) / 2;
        var grid = new WrapPanel { ItemSpacing = 14, LineSpacing = 14, Width = columns * (wide + 14) - 14 };
        foreach (var d in rest)
            grid.Children.Add(Tile(d, wide, small, on =>
            {
                var words = Ui.Column(0, Wrapped(d.Label, 22, Skin.Text, 2, wide - 40, FontWeight.SemiBold));
                if (d.Value.Length > 0) words.Children.Add(Ui.Text(d.Value, 19, on ? Skin.Text : Skin.Muted, maxWidth: wide - 40));
                foreach (var line in words.Children) line.HorizontalAlignment = HorizontalAlignment.Left;
                return new Panel { Margin = new Thickness(18, 16), Children = { Ui.Icon(d.Icon, 36, d.Key == "fav" && s.Game.Favorite && !on ? green : Skin.Text, d.Key == "fav" && s.Game.Favorite).At(HorizontalAlignment.Left, VerticalAlignment.Top), words.At(HorizontalAlignment.Left, VerticalAlignment.Bottom) } };
            }));
        row.Children.Add(grid);
        Style.Cascade(Skin, row.Children);

        var facts = Ui.Row(34);
        foreach (var (label, value, icon) in s.Facts.Take(3)) facts.Children.Add(Ui.Row(12, Ui.Icon(icon, 24, green), Ui.Text(value, 24, Skin.Text, maxWidth: 520)));
        var head = Ui.Column(16, Wrapped(s.Game.Title, 72, Skin.Text, 2, 1500, Skin.TitleWeight), facts);
        if (s.About.Length > 0) head.Children.Add(Wrapped(s.About, 23, Skin.Text, 3, 1150));
        foreach (var line in head.Children) line.HorizontalAlignment = HorizontalAlignment.Left;
        return [HeroLayer(s.Game, 1, 0.72, 0.05), new Ambient(Skin), Ui.Column(44, head, row).At(HorizontalAlignment.Left, VerticalAlignment.Bottom, new Thickness(100, 0, 0, 104))];
    }

    /// <summary>Aus dem alten Rahmen lösen, damit ein neuer es aufnehmen kann.</summary>
    private static T Detach<T>(T c) where T : Control { if (c.Parent is Decorator d) d.Child = null; else if (c.Parent is Panel p) p.Children.Remove(c); return c; }

    // ---------- PS5: Bild über alles, runde Knöpfe, darunter Karten aus Glas ----------

    private Control[] DetailStage(Sheet s)
    {
        var play = Thing(s.Play, 330, 80, 40, 3);
        play.Look = on =>
        {
            play.Background = Ui.Brush(Colors.White, on ? 1 : 0.88);
            play.Child = Ui.Row(16, Ui.Icon("play", 28, Skin.OnAccent, true), Ui.Text("Spielen", 28, Skin.OnAccent, FontWeight.SemiBold)).At(HorizontalAlignment.Center, VerticalAlignment.Center);
        };
        play.Look(false);
        var buttons = Ui.Row(16, play);
        string[] cards = ["trophies", "gallery", "tune"];
        foreach (var d in s.Deeds.Where(d => !cards.Contains(d.Key)))
        {
            var item = Thing(d, double.NaN, 80, 40, 3);
            item.MinWidth = 80;
            item.Look = on =>
            {
                item.Background = Ui.Brush(Colors.White, on ? 0.92 : 0.14);
                var fg = on ? Skin.OnAccent : Skin.Text;
                var icon = Ui.Icon(d.Icon, 30, fg, d.Key == "fav" && s.Game.Favorite);
                item.Padding = new Thickness(22, 0);
                item.Child = on ? Ui.Row(14, icon, Ui.Text(d.Label, 23, fg, FontWeight.SemiBold)) : icon;
            };
            item.Look(false);
            buttons.Children.Add(item);
        }
        Border Glass(Control content, double width) => new() { Width = width, Height = 186, CornerRadius = new CornerRadius(26), Background = Decor.Fade(Color.Parse("#40FFFFFF"), Color.Parse("#12FFFFFF"), 0.6), BorderBrush = Ui.Brush(Colors.White, 0.16), BorderThickness = new Thickness(1.5), Padding = new Thickness(26, 22), Child = content };
        Control Words(string label, string value, string? more = null)
        {
            var soft = Decor.Mix(Skin.Muted, Skin.Text, 0.5);
            var c = Ui.Column(4, Ui.Text(label, 20, soft), Ui.Text(value, 28, Skin.Text, FontWeight.Medium, 330));
            if (more is not null) c.Children.Add(Ui.Text(more, 20, soft, maxWidth: 330));
            foreach (var line in c.Children) line.HorizontalAlignment = HorizontalAlignment.Left;
            return c.At(HorizontalAlignment.Left, VerticalAlignment.Bottom);
        }
        NavItem Pick(Deed d, double width, Control content)
        {
            var item = Thing(d, width, 186, 26, 0);
            var glass = Glass(content, width);
            item.Child = glass;
            item.Look = on => (glass.Background, glass.BorderBrush) = on ? (Decor.Fade(Color.Parse("#F0384158"), Color.Parse("#F01D2230"), 0.6), Brushes.White) : (Decor.Fade(Color.Parse("#40FFFFFF"), Color.Parse("#12FFFFFF"), 0.6), (IBrush)Ui.Brush(Colors.White, 0.12));
            item.Look(false);
            return item;
        }
        var row = Ui.Row(18);
        if (s.Find("trophies") is { } t)
            row.Children.Add(Pick(t, 470, new Panel
            {
                Children =
                {
                    Words("Fortschritt", t.Value, "Trophäen"),
                    Decor.Ring(132, 9, s.Share, Brushes.White, Ui.Brush(Colors.White, 0.18), new Cup(58, s.Share >= 1 ? Metal.Platinum : Metal.Gold, true, Skin.Muted)).At(HorizontalAlignment.Right, VerticalAlignment.Center)
                }
            }));
        foreach (var d in s.Deeds.Where(d => d.Key is "gallery" or "tune"))
            row.Children.Add(Pick(d, 270, new Panel { Children = { Ui.Icon(d.Icon, 42, Skin.Text).At(HorizontalAlignment.Left, VerticalAlignment.Top), Ui.Text(d.Label, 28, Skin.Text, FontWeight.Medium).At(HorizontalAlignment.Left, VerticalAlignment.Bottom) } }));
        foreach (var (label, value, _) in s.Facts.Take(3).Skip(s.Find("tune") is null ? 0 : 1)) row.Children.Add(Glass(Words(label, value), 296));
        Style.Cascade(Skin, row.Children);

        var words = Ui.Column(18, Wrapped(s.Game.Title, 86, Skin.Text, 2, 1400, Skin.TitleWeight));
        if (s.About.Length > 0) words.Children.Add(Wrapped(s.About, 25, Skin.Text, 3, 980));
        foreach (var line in words.Children) line.HorizontalAlignment = HorizontalAlignment.Left;
        var dark = new Panel { Background = new LinearGradientBrush { StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(1, 0, RelativeUnit.Relative), GradientStops = { new GradientStop(Decor.Alpha(Skin.BgBottom, 0.75), 0), new GradientStop(Decor.Alpha(Skin.BgBottom, 0), 0.7) } } };
        return [HeroLayer(s.Game, 1, 1.25, 0), dark, new Ambient(Skin), Ui.Column(34, words, buttons, row).At(HorizontalAlignment.Left, VerticalAlignment.Bottom, new Thickness(100, 0, 0, 96))];
    }

    // ---------- PS4: Cover mit Startbalken, daneben die Liste ----------

    private Control[] DetailList(Sheet s)
    {
        const double side = 440;
        var cover = new GameArt(s.Game, side, side, 480);
        cover.Show(true);
        var play = Thing(s.Play, side, 76, 0, 3);
        play.Look = on =>
        {
            play.Background = on ? Brushes.White : Ui.Brush(Colors.White, 0.8);
            play.Child = Ui.Text("Spielen", 30, Color.Parse("#0A3C8C"), FontWeight.Medium).At(HorizontalAlignment.Center, VerticalAlignment.Center);
        };
        play.Look(false);
        var facts = Ui.Column(10);
        foreach (var (label, value, _) in s.Facts)
            facts.Children.Add(new Panel { Width = side, Children = { Ui.Text(label, 20, Skin.Muted).At(HorizontalAlignment.Left, VerticalAlignment.Center), Ui.Text(value, 20, Skin.Text, maxWidth: side - 180).At(HorizontalAlignment.Right, VerticalAlignment.Center) } });
        facts.Margin = new Thickness(0, 24, 0, 0);
        var left = Ui.Column(0, new Border { Width = side, Height = side, ClipToBounds = true, Child = cover, BoxShadow = BoxShadows.Parse("0 0 60 0 #70000000") }, play, facts);

        const double line = 72, width = 1160;
        var list = Ui.Column(0);
        foreach (var deed in s.Deeds)
        {
            var d = deed.Key == "fav" ? deed with { Label = "Favorit", Value = s.Game.Favorite ? "Ja" : "Nein" } : deed;
            var item = Thing(d, width, line, 0, 0);
            item.Padding = new Thickness(18, 0);
            item.BorderThickness = new Thickness(0, 0, 0, 1.5);
            item.Look = on =>
            {
                item.Background = on ? new LinearGradientBrush { StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(1, 0, RelativeUnit.Relative), GradientStops = { new GradientStop(Color.Parse("#C01E88E5"), 0), new GradientStop(Color.Parse("#301E88E5"), 1) } } : Brushes.Transparent;
                item.BorderBrush = Ui.Brush(Colors.White, on ? 0.9 : 0.2);
                item.Child = new Panel
                {
                    Children =
                    {
                        Ui.Row(24, Ui.Icon(d.Icon, 32, Skin.Text), Ui.Text(d.Label, 27, Skin.Text, on ? FontWeight.Medium : FontWeight.Light)).At(HorizontalAlignment.Left, VerticalAlignment.Center),
                        Ui.Row(16, Ui.Text(d.Value, 23, Skin.Muted, maxWidth: 400), Ui.Icon("right", 24, on ? Skin.Text : Skin.Muted)).At(HorizontalAlignment.Right, VerticalAlignment.Center)
                    }
                };
            };
            item.Look(false);
            list.Children.Add(item);
        }
        Style.Cascade(Skin, list.Children);
        var right = Ui.Column(18, Wrapped(s.Game.Title, 60, Skin.Text, 1, width, Skin.TitleWeight));
        if (s.About.Length > 0) right.Children.Add(Wrapped(s.About, 22, Skin.Muted, 2, width));
        foreach (var c in right.Children) c.HorizontalAlignment = HorizontalAlignment.Left;
        list.Margin = new Thickness(0, 14, 0, 0);
        right.Children.Add(list);
        return [new Panel { Background = Decor.Fade(Skin.BgTop, Skin.BgBottom) }, HeroLayer(s.Game, 0.4, 0.7, 0.2), new Ambient(Skin), Ui.Row(80, left, right.At(HorizontalAlignment.Left, VerticalAlignment.Top)).At(HorizontalAlignment.Left, VerticalAlignment.Top, new Thickness(100, 130, 0, 0))];
    }

    // ---------- Switch: helle Karte, bunte runde Knöpfe ----------

    private Control[] DetailCard(Sheet s)
    {
        string[] tones = ["#E08A00", "#E0332C", "#8A4FC4", "#12A5C4", "#3E9B4F", "#2C53E8", "#C2438A", "#5A6470", "#2C78C8"];
        var cover = new GameArt(s.Game, 430, 430, 480);
        cover.Show(true);
        var play = Thing(s.Play, 430, 88, 8, 5);
        play.Look = _ => { play.Background = Ui.Brush(Skin.Accent); play.Child = Ui.Row(16, Ui.Icon("play", 30, Colors.White, true), Ui.Text("Spielen", 32, Colors.White, FontWeight.SemiBold)).At(HorizontalAlignment.Center, VerticalAlignment.Center); };
        play.Look(false);
        var facts = new WrapPanel { ItemSpacing = 14, LineSpacing = 14, MaxWidth = 900 };
        foreach (var (i, (label, value, icon)) in s.Facts.Take(3).Index())
            facts.Children.Add(new Border
            {
                CornerRadius = new CornerRadius(34), Background = Ui.Brush(Color.Parse("#F1F2F3")), Padding = new Thickness(10, 9, 30, 9),
                Child = Ui.Row(16, new Border { Width = 50, Height = 50, CornerRadius = new CornerRadius(25), Background = Ui.Brush(Color.Parse(tones[i + 3])), Child = Ui.Icon(icon, 26, Colors.White) }, Ui.Column(0, Ui.Text(label, 17, Skin.Muted), Ui.Text(value, 22, Skin.Text, FontWeight.SemiBold, 560)))
            });
        var words = Ui.Column(24, Wrapped(s.Game.Title, 56, Skin.Text, 2, 900, Skin.TitleWeight), facts);
        if (s.About.Length > 0) words.Children.Insert(1, Wrapped(s.About, 22, Skin.Muted, 3, 880));
        words.Children.Add(play);
        foreach (var line in words.Children) line.HorizontalAlignment = HorizontalAlignment.Left;
        var card = new Border
        {
            Width = 1520, Height = 540, CornerRadius = new CornerRadius(18), Background = Brushes.White, BoxShadow = BoxShadows.Parse("0 14 46 0 #30000000"), Padding = new Thickness(55, 0),
            Child = Ui.Row(60, new Border { Width = 430, Height = 430, ClipToBounds = true, CornerRadius = new CornerRadius(6), Child = cover, VerticalAlignment = VerticalAlignment.Center }, words.At(HorizontalAlignment.Left, VerticalAlignment.Center))
        };
        var label2 = Ui.Text(" ", 25, Skin.Accent, FontWeight.Medium);
        label2.HorizontalAlignment = HorizontalAlignment.Center;
        var dock = Ui.Row(24);
        foreach (var (i, d) in s.Deeds.Index())
        {
            var color = Color.Parse(tones[i % tones.Length]);
            var item = Thing(d, 112, 112, 56, 6);
            item.RenderTransform = Ui.Scale(1);
            item.Transitions = [Ui.Move(220)];
            item.Look = on =>
            {
                item.Background = on ? Ui.Brush(color) : Brushes.White;
                item.RenderTransform = Ui.Scale(on ? 1.12 : 1);
                item.Child = Ui.Icon(d.Icon, 46, on ? Colors.White : color, d.Key == "fav" && s.Game.Favorite).At(HorizontalAlignment.Center, VerticalAlignment.Center);
                var text = d.Label + (d.Value.Length > 0 && d.Key != "fav" ? $":  {d.Value}" : "");
                if (on) label2.Text = text; else if (label2.Text == text) label2.Text = " ";
            };
            item.Look(false);
            dock.Children.Add(item);
        }
        Style.Cascade(Skin, dock.Children);
        dock.HorizontalAlignment = HorizontalAlignment.Center;
        var small = s.Find("trophies") is { } t ? new Border
        {
            CornerRadius = new CornerRadius(26), Background = Ui.Brush(Color.Parse("#E08A00")), Padding = new Thickness(20, 9), RenderTransform = TransformOperations.Parse("rotate(5deg)"), BoxShadow = BoxShadows.Parse("0 6 14 0 #40000000"),
            Child = Ui.Row(10, Ui.Icon("trophy", 26, Colors.White), Ui.Text(t.Value, 24, Colors.White, FontWeight.Bold))
        }.At(HorizontalAlignment.Right, VerticalAlignment.Top, new Thickness(0, -20, -22, 0)) : null;
        var stack = new Panel { Children = { card } };
        if (small is not null) stack.Children.Add(small);
        return [new Panel { Background = Decor.Fade(Skin.BgTop, Skin.BgBottom) }, new Ambient(Skin), Ui.Column(42, stack, Ui.Column(18, dock, label2)).At(HorizontalAlignment.Center, VerticalAlignment.Center, new Thickness(0, 0, 0, 20))];
    }

    // ---------- Gameview: die Hülle in der Hand, das Zubehör im Regal ----------

    private Control[] DetailCase(Sheet s)
    {
        var (a, b, _) = GameArt.Colors(s.Game);
        var cover = new GameArt(s.Game, 440, 660, 560);
        cover.Show(true);
        var spine = Ui.Text(s.Game.Title, 24, Colors.White, FontWeight.SemiBold, 560);
        var turn = new Rotate3DTransform { Depth = 1400, AngleY = 16 };
        var hull = new Border
        {
            CornerRadius = new CornerRadius(8, 14, 14, 8), Background = Decor.Fade(Color.Parse("#3B4744"), Color.Parse("#111816")), BorderBrush = Ui.Brush(Colors.White, 0.22), BorderThickness = new Thickness(1.5), Padding = new Thickness(6, 10, 10, 10), BoxShadow = BoxShadows.Parse("-30 40 90 0 #C0000000"),
            RenderTransform = turn, RenderTransformOrigin = new RelativePoint(0.5, 0.5, RelativeUnit.Relative),
            Child = Ui.Row(5,
                new Border { Width = 50, Height = 660, CornerRadius = new CornerRadius(4), Background = Decor.Fade(Decor.Mix(a, Colors.Black, 0.35), Decor.Mix(b, Colors.Black, 0.3)), Child = new LayoutTransformControl { LayoutTransform = new RotateTransform(-90), Child = spine }.At(HorizontalAlignment.Center, VerticalAlignment.Center) },
                new Border
                {
                    Width = 440, Height = 660, CornerRadius = new CornerRadius(4), ClipToBounds = true,
                    Child = new Panel
                    {
                        Children =
                        {
                            cover,
                            // Lichtkante der Folie
                            new Panel { Background = new LinearGradientBrush { StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(1, 0.6, RelativeUnit.Relative), GradientStops = { new GradientStop(Decor.Alpha(Colors.White, 0.22), 0), new GradientStop(Decor.Alpha(Colors.White, 0.03), 0.3), new GradientStop(Decor.Alpha(Colors.White, 0.16), 0.46), new GradientStop(Decor.Alpha(Colors.White, 0), 0.5) } } }
                        }
                    }
                })
        };
        Decor.Tween(hull, 1100, t => turn.AngleY = 74 - 58 * t);

        var play = Thing(s.Play, 420, 92, 18, 3);
        play.Look = on =>
        {
            play.Background = Decor.Fade(Color.Parse("#FFC878"), Color.Parse("#F29A2E"));
            play.BorderBrush = on ? Ui.Brush(Colors.White, 0.8) : Brushes.Transparent;
            play.Child = Ui.Row(18, Ui.Icon("play", 32, Skin.OnAccent, true), Ui.Text("Spielen", 34, Skin.OnAccent, FontWeight.Bold)).At(HorizontalAlignment.Center, VerticalAlignment.Center);
        };
        play.Look(false);
        var facts = Ui.Row(44);
        foreach (var (label, value, _) in s.Facts.Take(3))
        {
            var c = Ui.Column(2, Ui.Text(label, 19, Skin.Muted), Ui.Text(value, 25, Skin.Text, FontWeight.SemiBold, 420));
            foreach (var line in c.Children) line.HorizontalAlignment = HorizontalAlignment.Left;
            facts.Children.Add(c);
        }
        var shelves = Ui.Column(20);
        foreach (var part in s.Deeds.Chunk(Math.Max(4, (s.Deeds.Count + 1) / 2)))
        {
            var row = Ui.Row(12);
            row.Margin = new Thickness(16, 0);
            var room = (1070.0 - 32 - 12 * (part.Length - 1)) / part.Length;
            foreach (var d in part)
            {
                var item = Thing(d, room, 128, 12, 0);
                item.Look = on =>
                {
                    var tone = on ? Skin.Accent : Skin.Text;
                    var words = Ui.Column(1, Ui.Text(d.Label, 19, tone, FontWeight.SemiBold, 188));
                    if (d.Value.Length > 0 && d.Key != "fav") words.Children.Add(Ui.Text(d.Value, 17, Skin.Muted, maxWidth: 188));
                    foreach (var line in words.Children) line.HorizontalAlignment = HorizontalAlignment.Center;
                    item.Child = new Panel
                    {
                        Children =
                        {
                            new Border { Width = 190, Height = 128, Background = Decor.Glow(Skin.Accent, on ? 0.34 : 0) },
                            (d.Key == "trophies" ? new Cup(62, s.Share >= 1 ? Metal.Platinum : Metal.Gold, true, Skin.Muted) : Ui.Icon(d.Icon, 50, tone, d.Key == "fav" && s.Game.Favorite)).At(HorizontalAlignment.Center, VerticalAlignment.Top, new Thickness(0, 10, 0, 0)),
                            words.At(HorizontalAlignment.Center, VerticalAlignment.Bottom, new Thickness(0, 0, 0, 6))
                        }
                    };
                };
                item.Look(false);
                row.Children.Add(item);
            }
            shelves.Children.Add(Ui.Column(0, row, Plank(1070)));
        }
        Style.Cascade(Skin, shelves.Children);
        var right = Ui.Column(24, Wrapped(s.Game.Title, 70, Skin.Text, 2, 1080, Skin.TitleWeight));
        if (s.About.Length > 0) right.Children.Add(Wrapped(s.About, 23, Skin.Text, 3, 1060));
        right.Children.AddRange([facts, play, shelves]);
        foreach (var line in right.Children) line.HorizontalAlignment = HorizontalAlignment.Left;
        var glow = new Border { Width = 1000, Height = 1100, Background = Decor.Glow(a, 0.75), IsHitTestVisible = false };
        return
        [
            HeroLayer(s.Game, 0.28, 0.9, 0.35), glow.At(HorizontalAlignment.Left, VerticalAlignment.Center, new Thickness(-140, 0, 0, 0)), new Ambient(Skin),
            hull.At(HorizontalAlignment.Left, VerticalAlignment.Center, new Thickness(110, 0, 0, 20)), right.At(HorizontalAlignment.Left, VerticalAlignment.Center, new Thickness(740, 0, 0, 20))
        ];
    }

    /// <summary>Regalbrett mit beleuchteter Kante.</summary>
    internal static Border Plank(double width, double height = 16) => new()
    {
        Width = width, Height = height, CornerRadius = new CornerRadius(4), BoxShadow = BoxShadows.Parse("0 14 26 0 #90000000"), BorderBrush = Ui.Brush(Color.Parse("#D9A35C"), 0.8), BorderThickness = new Thickness(0, 2, 0, 0),
        Background = Decor.Fade(Color.Parse("#6B4320"), Color.Parse("#38200E")), HorizontalAlignment = HorizontalAlignment.Left
    };
}
