using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Transformation;
using Gameview.Core;
using Gameview.Core.Library;

namespace Gameview;

// Erfolge. Jeder Skin zeigt sie auf seine Art: Karten, Pokale im Rampenlicht, Liste, Sammelalbum oder Vitrine.
public sealed partial class MainView
{
    private static readonly Color Gold = Color.Parse("#E8B33C");
    private Color GoldText => Skin.Light ? Color.Parse("#96690A") : Gold;

    /// <summary>Wie Erfolge in diesem Skin heißen.</summary>
    internal string TrophyWord => Skin.Id switch { "xbox" => "Erfolge", "switch" => "Sammelalbum", "gameview" => "Vitrine", _ => "Trophäen" };

    /// <summary>Direkt von der Startseite. Ohne Trophäen geht es zur Seite des Spiels.</summary>
    internal async void OpenTrophies(Game g)
    {
        var list = await Model.Trophies(g);
        if (list.Count > 0) ShowTrophies(g, list); else ShowDetails(g);
    }

    private async void ShowTrophies(Game g, IReadOnlyList<Trophy> list)
    {
        const int most = 200;
        Panel page = new();
        void Fill()
        {
            // Das Neueste zuerst, beim Offenen das Leichteste
            var won = list.Where(t => t.Unlocked is not null).OrderByDescending(t => t.Unlocked).ToList();
            var open = list.Where(t => t.Unlocked is null).OrderByDescending(t => t.Percent ?? -1).Take(Math.Max(0, most - won.Count)).ToList();
            var all = new Cabinet(g, won.Take(most).ToList(), open, won.Count, list.Count);
            page.Children.Clear();
            page.Children.AddRange(Skin.Id switch
            {
                "xbox" => TrophyCards(all),
                "ps5" => TrophyStage(all),
                "ps4" => TrophyList(all),
                "switch" => TrophyAlbum(all),
                _ => TrophyShelves(all)
            });
        }
        page.Background = Ui.Brush(Skin.BgBottom);
        Fill();
        var me = Push(page);
        // Der neueste Stand und die Seltenheit kommen aus dem Netz nach
        var rated = await Model.FreshTrophies(g, list);
        if (ReferenceEquals(rated, list) || _overlays.Count == 0 || _overlays[^1] != me) return;
        list = rated;
        var key = Nav.Current?.Key;
        Fill();
        UpdateLayout();
        Nav.FocusKey(key);
    }

    /// <param name="Done">Alle geschafften, auch wenn nicht jede gezeigt wird.</param>
    private sealed record Cabinet(Game Game, List<Trophy> Won, List<Trophy> Open, int Done, int Total)
    {
        public double Share => (double)Done / Total;
        public string Percent => $"{Math.Floor(Share * 100)} %";
        public string Count => $"{Done} von {Total}";
        public Trophy? Rarest => Won.Where(t => t.Percent > 0).MinBy(t => t.Percent);
        public IEnumerable<Trophy> All => Won.Concat(Open);
        public int Metals(Metal m) => Won.Count(t => Decor.Of(t) == m);
    }

    private static bool Secret(Trophy t) => t.Hidden && t.Unlocked is null;
    private static string NameOf(Trophy t) => Secret(t) ? "Geheime Trophäe" : t.Name;
    private static string TextOf(Trophy t) => Secret(t) ? "Spiel weiter, um sie zu entdecken." : t.Text;
    private static string DateOf(Trophy t, string open = "Noch offen") => t.Unlocked is not { } at ? open : at > DateTime.UnixEpoch ? at.ToLocalTime().ToString("d. MMMM yyyy") : "Geschafft";
    private static string RateOf(Trophy t) => t.Percent is { } p ? $"{p:0.#} %" : "";

    /// <summary>Das Bild aus Steam, wenn es eines gibt.</summary>
    private Panel? TrophyPicture(Trophy t)
    {
        if ((t.Unlocked is not null ? t.Icon : t.IconGray) is not { } url || Secret(t) || !Model.Config.OnlineInfo) return null;
        var face = new Panel();
        LoadInto(face, url, 128);
        return face;
    }

    /// <summary>Hintergrundbild des Spiels, das nach unten in der Farbe des Skins verschwindet.</summary>
    private Panel HeroLayer(Game g, double opacity, double solidFrom, double top = 0.35)
    {
        var (a, b, _) = GameArt.Colors(g);
        var bg = Skin.BgBottom;
        var hero = new Panel { Opacity = opacity, Background = Decor.Fade(a, b, -0.6) };
        if (g.HeroImage is { } image) LoadInto(hero, image, 1920);
        var shade = new Panel
        {
            Background = new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
                GradientStops = { new GradientStop(Decor.Alpha(bg, top), 0), new GradientStop(Decor.Alpha(bg, 0.8), solidFrom * 0.7), new GradientStop(bg, solidFrom) }
            }
        };
        return new Panel { Children = { hero, shade }, ClipToBounds = true };
    }

    /// <summary>Lässt Listen unten auslaufen, damit die Tastenhinweise lesbar bleiben.</summary>
    private Control Footer(double height = 150) => new Panel { Height = height, VerticalAlignment = VerticalAlignment.Bottom, IsHitTestVisible = false, Background = Decor.Fade(Decor.Alpha(Skin.BgBottom, 0), Decor.Alpha(Skin.BgBottom, 0.96)) };

    private static TextBlock Wrapped(string text, double size, Color color, int lines, double width, FontWeight weight = FontWeight.Normal)
    {
        var t = Ui.Text(text, size, color, weight, width);
        (t.TextWrapping, t.MaxLines, t.LineHeight) = (TextWrapping.Wrap, lines, size * 1.32);
        return t;
    }

    private static ScrollViewer Rolling(Control content) => Decor.Rolling(content);

    // ---------- Xbox: Karten, die ihre Aufgabe beim Anwählen ausklappen ----------

    private Control[] TrophyCards(Cabinet all)
    {
        const double w = 416, h = 262;
        NavItem Card(Trophy t)
        {
            var won = t.Unlocked is not null;
            var metal = Decor.Of(t);
            var tone = won ? new HslColor(1, (120 + t.Name.Sum(c => c) * 37) % 360, 0.42, 0.34).ToRgb() : Color.Parse("#2A302C");
            var face = new Panel { Background = Decor.Fade(tone, Decor.Mix(tone, Colors.Black, 0.6), 0.7) };
            if (TrophyPicture(t) is { } picture) { picture.Opacity = won ? 1 : 0.4; face.Children.Add(picture); }
            else
            {
                var big = Ui.Icon(Secret(t) ? "lock" : "trophy", 230, Colors.White);
                big.Opacity = won ? 0.13 : 0.07;
                face.Children.Add(big.At(HorizontalAlignment.Right, VerticalAlignment.Top, new Thickness(0, -20, -30, 0)));
                face.Children.Add(Ui.Icon(Secret(t) ? "lock" : "trophy", 62, won ? Colors.White : Skin.Muted).At(HorizontalAlignment.Left, VerticalAlignment.Top, new Thickness(24, 24, 0, 0)));
            }
            var text = Wrapped(TextOf(t), 20, Skin.Text, 2, w - 48);
            text.VerticalAlignment = VerticalAlignment.Top;
            text.Transitions = [Ui.Number(OpacityProperty, 220)];
            var share = Ui.Text(t.Percent is null ? DateOf(t, "Offen") : RateOf(t), 19, Skin.Muted, FontWeight.SemiBold);
            var rate = Ui.Row(9, Decor.Gem(22, t.Rare), share);
            var title = Ui.Text(NameOf(t), 24, Skin.Text, FontWeight.SemiBold, w - 48);
            var date = Ui.Text(DateOf(t), 19, Skin.Muted);
            var band = new Border
            {
                VerticalAlignment = VerticalAlignment.Bottom, Height = 88, Padding = new Thickness(20, 12), ClipToBounds = true, Background = Ui.Brush(Color.Parse("#171C19"), 0.94), Transitions = [Ui.Number(HeightProperty, 220)],
                Child = new StackPanel { Spacing = 6, VerticalAlignment = VerticalAlignment.Top, Children = { title, new Panel { Children = { rate.At(HorizontalAlignment.Left, VerticalAlignment.Center), date.At(HorizontalAlignment.Right, VerticalAlignment.Center) } }, text } }
            };
            var item = new NavItem { Key = "trophy:" + t.Id, Group = "overlay", Width = w, Height = h, BorderThickness = new Thickness(4), Padding = new Thickness(3), CornerRadius = new CornerRadius(10), Confirm = () => { } };
            item.Child = new Border { CornerRadius = new CornerRadius(5), ClipToBounds = true, Child = new Panel { Children = { face, band } } };
            item.Look = on => { text.Opacity = on ? 1 : 0; band.Height = on ? 158 : 88; band.Background = on ? Ui.Brush(Skin.Accent) : Ui.Brush(Color.Parse("#171C19"), 0.94); item.BorderBrush = on ? Ui.Brush(Skin.Ring) : Brushes.Transparent; Ink(on); };
            // Auf Grün braucht alles volles Weiß
            void Ink(bool on)
            {
                title.Foreground = Ui.Brush(won || on ? Skin.Text : Skin.Muted);
                date.Foreground = Ui.Brush(on ? Skin.Text : Skin.Muted);
                share.Foreground = Ui.Brush(on ? Skin.Text : t.Rare ? Color.Parse("#8CF09A") : Skin.Muted);
            }
            item.Look(false);
            return item;
        }
        Border Tile(string label, string value, Control? icon = null, double width = 236)
        {
            var words = Ui.Column(0, Ui.Text(value, 44, Skin.Text, FontWeight.SemiBold, width - 40), Ui.Text(label, 20, Skin.Muted, maxWidth: width - 40)).At(HorizontalAlignment.Left, VerticalAlignment.Bottom);
            foreach (var line in words.Children) line.HorizontalAlignment = HorizontalAlignment.Left;
            var inside = new Panel { Children = { words } };
            if (icon is not null) inside.Children.Add(icon.At(HorizontalAlignment.Left, VerticalAlignment.Top));
            return new Border { Width = width, Height = 236, CornerRadius = new CornerRadius(8), Background = Ui.Brush(Solid, 0.92), Padding = new Thickness(20, 18), Child = inside };
        }
        var art = new GameArt(all.Game, 962, 236, 960, true);
        art.Show(true);
        var bar = Decor.Bar(1000, 12, all.Share, Ui.Brush(Color.Parse("#3DDC50")), Ui.Brush(Colors.Black, 0.55), 0);
        var banner = new Border { Width = 962, Height = 236, CornerRadius = new CornerRadius(8), ClipToBounds = true, Child = new Panel { Children = { art, bar.At(HorizontalAlignment.Left, VerticalAlignment.Bottom) } } };
        var tiles = Ui.Row(14, banner, Tile("Fortschritt", all.Percent, Ui.Icon("trophy", 44, Color.Parse("#3DDC50"))), Tile("freigeschaltet", all.Count, Ui.Icon("check", 44, Skin.Text)),
            all.Rarest is { } best ? Tile(best.Name, RateOf(best), Decor.Gem(44, true)) : Tile("noch offen", (all.Total - all.Done).ToString(), Ui.Icon("lock", 44, Skin.Text)));

        var column = Ui.Column(18, Ui.Text("Erfolge", 46, Skin.Text, Skin.TitleWeight), tiles);
        column.Margin = new Thickness(100, 60, 80, 100);
        foreach (var (name, items) in new[] { ("Freigeschaltet", all.Won), ("Noch offen", all.Open) })
        {
            if (items.Count == 0) continue;
            var head = Ui.Row(12, Ui.Text(name, 28, Skin.Text, FontWeight.SemiBold), Ui.Text(items.Count.ToString(), 28, Skin.Muted));
            head.Margin = new Thickness(4, 18, 0, 0);
            var grid = new WrapPanel { ItemSpacing = 14, LineSpacing = 14 };
            grid.Children.AddRange(items.Select(Card));
            Style.Cascade(Skin, grid.Children);
            column.Children.AddRange([head, grid]);
        }
        return [HeroLayer(all.Game, 0.35, 0.8), new Ambient(Skin), Rolling(column), Footer(), OverlayHints((PadAction.Back, "Zurück"))];
    }

    // ---------- PS5: Pokale im Rampenlicht ----------

    private Control[] TrophyStage(Cabinet all)
    {
        const double small = 236, big = 330;
        var name = Ui.Text("", 52, Skin.Text, Skin.TitleWeight, 1500);
        var text = Ui.Text("", 26, Skin.Muted, maxWidth: 1500);
        var fact = Ui.Row(16);
        var glow = new Border { Width = 900, Height = 700, IsHitTestVisible = false, Transitions = [Ui.Number(OpacityProperty, 400)] };
        void Tell(Trophy t)
        {
            var metal = Decor.Of(t);
            var won = t.Unlocked is not null;
            (name.Text, text.Text) = (NameOf(t), TextOf(t));
            fact.Children.Clear();
            Border Pill(string s, Color c, bool solid = false) => new()
            {
                CornerRadius = new CornerRadius(20), Padding = new Thickness(18, 7), Background = solid ? Ui.Brush(c) : Ui.Brush(Colors.White, 0.12), Child = Ui.Text(s, 20, solid ? Color.Parse("#14161F") : c, FontWeight.SemiBold)
            };
            fact.Children.Add(Pill(DateOf(t), won ? Decor.Tint(metal) : Skin.Text, won));
            if (t.Percent is { } p) fact.Children.Add(Pill($"{Decor.Rarity(p)}, {RateOf(t)}", Skin.Text));
            glow.Background = Decor.Glow(won ? Decor.Tint(metal) : Color.Parse("#5A6A90"), won ? 0.42 : 0.16);
        }
        var shelf = new Shelf(small, big, 1.32, 18, VerticalAlignment.Bottom);
        shelf.Scrolled += i => Nav.Focus(i);
        foreach (var t in all.All)
        {
            var won = t.Unlocked is not null;
            var cup = new Cup(150, Decor.Of(t), won, Skin.Muted, Secret(t)) { RenderTransform = Ui.Scale(1), Transitions = [Ui.Move(320)] };
            var label = Ui.Text(NameOf(t), 20, won ? Skin.Text : Skin.Muted, FontWeight.Medium, small - 40);
            var stage = new Panel { Children = { cup.At(HorizontalAlignment.Center, VerticalAlignment.Center, new Thickness(0, 0, 0, 34)), label.At(HorizontalAlignment.Center, VerticalAlignment.Bottom, new Thickness(0, 0, 0, 20)) } };
            if (TrophyPicture(t) is { } picture)
                stage.Children.Add(new Border { Width = 58, Height = 58, CornerRadius = new CornerRadius(14), ClipToBounds = true, Child = picture }.At(HorizontalAlignment.Left, VerticalAlignment.Top, new Thickness(18, 18, 0, 0)));
            var item = new NavItem { Key = "trophy:" + t.Id, Group = "overlay", BorderThickness = new Thickness(1.5), CornerRadius = new CornerRadius(26), Confirm = cup.Shine, Child = stage, Transitions = [Ui.Number(WidthProperty, 240), Ui.Number(HeightProperty, 240)] };
            item.OnFocus = () => Tell(t);
            item.Look = on =>
            {
                item.Background = on ? Decor.Fade(Color.Parse("#70FFFFFF"), Color.Parse("#18FFFFFF"), 0.4) : Decor.Fade(Color.Parse("#26FFFFFF"), Color.Parse("#0AFFFFFF"), 0.4);
                item.BorderBrush = Ui.Brush(Colors.White, on ? 0.5 : 0.10);
                cup.RenderTransform = Ui.Scale(on ? 1.45 : 1);
                label.Opacity = on ? 0 : 1;
                if (on) cup.Shine();
            };
            item.Look(false);
            shelf.Add(item);
        }
        Control Count(Metal m, int n) => Ui.Row(10, new Cup(44, m, n > 0, Skin.Muted), Ui.Text(n.ToString(), 27, n > 0 ? Skin.Text : Skin.Muted, FontWeight.Medium));
        var ring = Decor.Ring(148, 9, all.Share, Brushes.White, Ui.Brush(Colors.White, 0.16), Ui.Text(all.Percent, 34, Skin.Text, FontWeight.Medium));
        var head = Ui.Row(36, ring, Ui.Column(6, Ui.Text("Trophäen", 23, Skin.Muted), Ui.Text(all.Game.Title, 46, Skin.Text, Skin.TitleWeight, 900), Ui.Text(all.Count, 24, Skin.Muted)));
        foreach (var line in ((StackPanel)head.Children[1]).Children) line.HorizontalAlignment = HorizontalAlignment.Left;
        head.Children[1].VerticalAlignment = VerticalAlignment.Center;
        var metals = Ui.Row(34, Count(Metal.Platinum, all.Done == all.Total ? 1 : 0), Count(Metal.Gold, all.Metals(Metal.Gold)), Count(Metal.Silver, all.Metals(Metal.Silver)), Count(Metal.Bronze, all.Metals(Metal.Bronze)));
        var words = Ui.Column(12, name, text, fact);
        foreach (var line in words.Children) line.HorizontalAlignment = HorizontalAlignment.Left;
        fact.Margin = new Thickness(0, 8, 0, 0);
        Style.Enter(Skin, words, Style.Entry.Page);
        return
        [
            HeroLayer(all.Game, 0.55, 0.95, 0.5), new Ambient(Skin), glow.At(HorizontalAlignment.Left, VerticalAlignment.Bottom, new Thickness(-180, 0, 0, -70)),
            head.At(HorizontalAlignment.Left, VerticalAlignment.Top, new Thickness(100, 70, 0, 0)),
            metals.At(HorizontalAlignment.Right, VerticalAlignment.Top, new Thickness(0, 122, 100, 0)),
            words.At(HorizontalAlignment.Left, VerticalAlignment.Bottom, new Thickness(106, 0, 0, 610)),
            shelf.At(HorizontalAlignment.Stretch, VerticalAlignment.Bottom, new Thickness(100, 0, 0, 120)),
            OverlayHints((PadAction.Back, "Zurück"))
        ];
    }

    // ---------- PS4: ruhige Liste über die ganze Breite ----------

    private Control[] TrophyList(Cabinet all)
    {
        var list = Ui.Column(0);
        var soft = Color.Parse("#DCE9FB");
        foreach (var t in all.All)
        {
            var won = t.Unlocked is not null;
            var metal = Decor.Of(t);
            Panel face = TrophyPicture(t) ?? new Panel { Children = { Ui.Icon(Secret(t) ? "lock" : "trophy", 44, won ? Decor.Tint(metal) : Skin.Muted).At(HorizontalAlignment.Center, VerticalAlignment.Center) } };
            var words = Ui.Column(4, Ui.Text(NameOf(t), 28, Skin.Text, FontWeight.Normal, 900), Ui.Text(TextOf(t), 21, soft, maxWidth: 900)).At(HorizontalAlignment.Left, VerticalAlignment.Center);
            foreach (var line in words.Children) line.HorizontalAlignment = HorizontalAlignment.Left;
            var rate = Ui.Column(2, Ui.Text(t.Percent is { } p ? Decor.Rarity(p) : "", 21, Skin.Text), Ui.Text(RateOf(t), 21, soft)).At(HorizontalAlignment.Left, VerticalAlignment.Center);
            foreach (var line in rate.Children) line.HorizontalAlignment = HorizontalAlignment.Left;
            var cup = new Cup(62, metal, won, Colors.White, Secret(t));
            var row = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("84,*,70,200,250"), ColumnSpacing = 28, Opacity = won ? 1 : 0.8,
                Children = { new Border { Width = 84, Height = 84, Background = Ui.Brush(Colors.White, 0.08), Child = face, ClipToBounds = true }, words, cup, rate, Ui.Text(DateOf(t), 21, soft).At(HorizontalAlignment.Right, VerticalAlignment.Center) }
            };
            for (var i = 0; i < 5; i++) Grid.SetColumn(row.Children[i], i);
            var item = new NavItem { Key = "trophy:" + t.Id, Group = "overlay", Height = 116, Padding = new Thickness(100, 0), BorderThickness = new Thickness(0, 1.5), Confirm = cup.Shine, Child = row };
            item.Look = on =>
            {
                item.Background = on ? new LinearGradientBrush
                {
                    StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(1, 0, RelativeUnit.Relative),
                    GradientStops = { new GradientStop(Color.Parse("#D01565C0"), 0), new GradientStop(Color.Parse("#801565C0"), 0.7), new GradientStop(Color.Parse("#001565C0"), 1) }
                } : Brushes.Transparent;
                item.BorderBrush = Ui.Brush(Colors.White, on ? 0.9 : 0.13);
                row.Opacity = won || on ? 1 : 0.8;
                if (on) cup.Shine();
            };
            item.Look(false);
            list.Children.Add(item);
        }
        list.Margin = new Thickness(0, 20, 0, 80);
        Style.Cascade(Skin, list.Children);

        var cover = new GameArt(all.Game, 150, 150, 300);
        cover.Show(true);
        Control Count(Metal m) => Ui.Column(6, new Cup(66, m, all.Metals(m) > 0, Colors.White).At(HorizontalAlignment.Center, VerticalAlignment.Center), Ui.Text(all.Metals(m).ToString(), 26, Skin.Text).At(HorizontalAlignment.Center, VerticalAlignment.Center));
        var info = Ui.Column(12, Ui.Text(all.Game.Title, 48, Skin.Text, Skin.TitleWeight, 900), Ui.Row(22, Decor.Bar(620, 8, all.Share, Brushes.White, Ui.Brush(Colors.White, 0.22), 0), Ui.Text(all.Percent, 26, Skin.Text)), Ui.Text($"{all.Count} Trophäen", 22, Skin.Muted));
        foreach (var line in info.Children) line.HorizontalAlignment = HorizontalAlignment.Left;
        var head = new Border
        {
            Height = 238, Background = Ui.Brush(Color.Parse("#0A2F6B"), 0.55), BorderBrush = Ui.Brush(Colors.White, 0.35), BorderThickness = new Thickness(0, 0, 0, 1.5), Padding = new Thickness(100, 0),
            Child = new Panel { Children = { Ui.Row(34, new Border { Width = 150, Height = 150, ClipToBounds = true, Child = cover }, info).At(HorizontalAlignment.Left, VerticalAlignment.Center), Ui.Row(46, Count(Metal.Gold), Count(Metal.Silver), Count(Metal.Bronze)).At(HorizontalAlignment.Right, VerticalAlignment.Center) } }
        };
        info.VerticalAlignment = VerticalAlignment.Center;
        var roll = Rolling(list);
        Grid.SetRow(roll, 1);
        return [new Panel { Background = Decor.Fade(Skin.BgTop, Skin.BgBottom) }, new Ambient(Skin), new Grid { RowDefinitions = new RowDefinitions("Auto,*"), Margin = new Thickness(0, 0, 0, 70), ClipToBounds = true, Children = { head, roll } }, OverlayHints((PadAction.Back, "Zurück"))];
    }

    // ---------- Switch: Sammelalbum mit Aufklebern ----------

    private Control[] TrophyAlbum(Cabinet all)
    {
        var ink = Skin.Text;
        // Links: Foto vom Spiel und die Notiz zum gewählten Aufkleber
        var cover = new GameArt(all.Game, 300, 300, 420);
        cover.Show(true);
        var photo = new Border { Background = Brushes.White, Padding = new Thickness(16, 16, 16, 58), BoxShadow = BoxShadows.Parse("0 8 26 0 #40000000"), Child = new Border { Width = 300, Height = 300, ClipToBounds = true, Child = cover }, RenderTransform = TransformOperations.Parse("rotate(-4deg)") };
        var tape = new Border { Width = 150, Height = 40, Background = Ui.Brush(Color.Parse("#12A5C4"), 0.55), RenderTransform = TransformOperations.Parse("rotate(3deg)") };
        var name = Wrapped("", 32, Skin.Accent, 2, 480, FontWeight.SemiBold);
        var text = Wrapped("", 23, ink, 3, 480);
        var date = Ui.Text("", 21, Skin.Muted, maxWidth: 480);
        foreach (var line in new[] { name, text, date }) (line.TextAlignment, line.HorizontalAlignment) = (TextAlignment.Center, HorizontalAlignment.Center);
        void Tell(Trophy t) => (name.Text, text.Text, date.Text) = (NameOf(t), TextOf(t), DateOf(t, "Dieser Platz ist noch frei") + (t.Percent is null ? "" : $"   ·   {RateOf(t)} haben ihn"));
        var title = Ui.Text(all.Game.Title, 34, ink, FontWeight.SemiBold, 480);
        var score = Ui.Row(14, Decor.Bar(260, 18, all.Share, Ui.Brush(Color.Parse("#3E9B4F")), Ui.Brush(Colors.Black, 0.10)), Ui.Text(all.Count, 24, ink, FontWeight.SemiBold));
        title.HorizontalAlignment = score.HorizontalAlignment = HorizontalAlignment.Center;
        var left = new Panel
        {
            Children =
            {
                Ui.Column(12, photo.At(HorizontalAlignment.Center, VerticalAlignment.Top), title, score).At(HorizontalAlignment.Center, VerticalAlignment.Top, new Thickness(0, 62, 0, 0)),
                tape.At(HorizontalAlignment.Center, VerticalAlignment.Top, new Thickness(0, 46, 0, 0)),
                Ui.Column(8, name, text, date).At(HorizontalAlignment.Center, VerticalAlignment.Top, new Thickness(0, 650, 0, 0)),
                new Border { Height = 2, Width = 420, Background = Ui.Brush(Colors.Black, 0.12) }.At(HorizontalAlignment.Center, VerticalAlignment.Top, new Thickness(0, 620, 0, 0))
            }
        };

        var number = all.Won.Concat(all.Open).Select((t, i) => (t, i)).ToDictionary(x => x.t, x => x.i);
        // Wenige Aufkleber dürfen groß sein
        var (cell, size) = all.Total <= 12 ? (240, 186) : (190, 146);
        var grid = new WrapPanel { ItemSpacing = 10, LineSpacing = 12, Margin = new Thickness(50, 40, 20, 40) };
        foreach (var t in all.All)
        {
            var i = number[t];
            var won = t.Unlocked is not null;
            var tilt = won ? (i * 53 % 13 - 6) : 0;
            var sticker = Decor.Sticker(size, i, won, TrophyPicture(t), Secret(t));
            sticker.Transitions = [Ui.Move(260)];
            var label = Ui.Text(NameOf(t), 19, won ? ink : Skin.Muted, FontWeight.Medium, cell - 14);
            label.HorizontalAlignment = HorizontalAlignment.Center;
            var item = new NavItem { Key = "trophy:" + t.Id, Group = "overlay", Width = cell, Height = size + 58, BorderThickness = new Thickness(4), CornerRadius = new CornerRadius(12), Confirm = () => { }, OnFocus = () => Tell(t), Child = Ui.Column(8, sticker, label).At(HorizontalAlignment.Center, VerticalAlignment.Center) };
            item.Look = on =>
            {
                item.Background = on ? Ui.Brush(Color.Parse("#EAF7FB")) : Brushes.Transparent;
                sticker.RenderTransform = TransformOperations.Parse(FormattableString.Invariant($"rotate({(on ? 0 : tilt)}deg) scale({(on ? 1.1 : 1)})"));
            };
            item.Look(false);
            grid.Children.Add(item);
        }
        Style.Cascade(Skin, grid.Children);
        Border Page(Control content, CornerRadius r) => new() { Background = Ui.Brush(Color.Parse("#FFFDF8")), CornerRadius = r, Child = content, ClipToBounds = true };
        Border Book(Control content, CornerRadius r) => new() { CornerRadius = r, BoxShadow = BoxShadows.Parse("0 14 50 0 #38000000"), Child = Page(content, r) };
        var rolling = Rolling(grid);
        var right = Book(rolling, new CornerRadius(4, 26, 26, 4));
        Grid.SetColumn(right, 1);
        // Ringbindung
        var rings = new StackPanel { Spacing = 44, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(566, 0, 0, 0), IsHitTestVisible = false };
        for (var i = 0; i < 9; i++)
            rings.Children.Add(new Border { Width = 68, Height = 20, CornerRadius = new CornerRadius(10), Background = Decor.Fade(Color.Parse("#F4F6F8"), Color.Parse("#8E979F")), BoxShadow = BoxShadows.Parse("0 4 8 0 #40000000") });
        var album = new Panel { Width = 1680, Height = 890, Children = { new Grid { ColumnDefinitions = new ColumnDefinitions("600,*"), Children = { Book(left, new CornerRadius(26, 4, 4, 26)), right } }, rings } };
        return [new Panel { Background = Decor.Fade(Skin.BgTop, Skin.BgBottom) }, new Ambient(Skin), album.At(HorizontalAlignment.Center, VerticalAlignment.Center, new Thickness(0, 0, 0, 30)), OverlayHints((PadAction.Back, "Zurück"))];
    }

    // ---------- Gameview: beleuchtete Vitrine ----------

    private Control[] TrophyShelves(Cabinet all)
    {
        const int per = 6;
        const double w = 272, h = 268;
        var name = Ui.Text("", 32, Color.Parse("#2A1A04"), FontWeight.Bold, 900);
        var text = Ui.Text("", 22, Color.Parse("#4A3310"), FontWeight.Medium, 900);
        var side = Ui.Text("", 21, Color.Parse("#4A3310"), FontWeight.SemiBold, 420);
        void Tell(Trophy t) => (name.Text, text.Text, side.Text) = (NameOf(t), TextOf(t), DateOf(t) + (t.Percent is null ? "" : $"\n{RateOf(t)} haben sie"));
        side.TextAlignment = TextAlignment.Right;
        var shelves = Ui.Column(26);
        foreach (var part in all.All.Chunk(per))
        {
            var row = Ui.Row(14);
            row.HorizontalAlignment = HorizontalAlignment.Center;
            foreach (var t in part)
            {
                var won = t.Unlocked is not null;
                var metal = Decor.Of(t);
                var light = Decor.Spot(250, h - 14, won ? Color.Parse("#FFE0A0") : Color.Parse("#7FB8A8"), won ? 0.34 : 0.07);
                light.Transitions = [Ui.Number(OpacityProperty, 260)];
                var cup = new Cup(won && t.Rare ? 176 : 156, metal, won, Color.Parse("#9FC4B8"), Secret(t)) { RenderTransform = Ui.Scale(1), RenderTransformOrigin = new RelativePoint(0.5, 1, RelativeUnit.Relative), Transitions = [Ui.Move(260)] };
                var stand = new Panel { Children = { light.At(HorizontalAlignment.Center, VerticalAlignment.Bottom) } };
                if (won) stand.Children.Add(new Border { Width = 230, Height = 60, Background = Decor.Glow(Decor.Tint(metal), 0.55) }.At(HorizontalAlignment.Center, VerticalAlignment.Bottom, new Thickness(0, 0, 0, -24)));
                stand.Children.Add(cup.At(HorizontalAlignment.Center, VerticalAlignment.Bottom));
                if (TrophyPicture(t) is { } picture)
                    stand.Children.Add(new Border { Width = 58, Height = 58, CornerRadius = new CornerRadius(29), BorderThickness = new Thickness(3), BorderBrush = Ui.Brush(Decor.Tint(metal)), Child = new Border { CornerRadius = new CornerRadius(27), ClipToBounds = true, Child = picture } }.At(HorizontalAlignment.Center, VerticalAlignment.Bottom, new Thickness(0, 0, 0, 74)));
                var item = new NavItem { Key = "trophy:" + t.Id, Group = "overlay", Width = w, Height = h, CornerRadius = new CornerRadius(14), Confirm = cup.Shine, OnFocus = () => Tell(t), Child = stand };
                item.Look = on =>
                {
                    light.Opacity = on ? 1.8 : 1;
                    cup.RenderTransform = Ui.Scale(on ? 1.1 : 1);
                    if (on) cup.Shine();
                };
                item.Look(false);
                row.Children.Add(item);
            }
            // Namensschilder an der Kante des Bretts
            var labels = Ui.Row(14);
            labels.HorizontalAlignment = HorizontalAlignment.Center;
            foreach (var t in part)
            {
                var label = Ui.Text(NameOf(t), 18, t.Unlocked is null ? Color.Parse("#D3C3A6") : Color.Parse("#FFE9C4"), FontWeight.SemiBold, w - 30);
                label.HorizontalAlignment = HorizontalAlignment.Center;
                labels.Children.Add(new Panel { Width = w, Children = { label } });
            }
            if (part.Length < per) row.HorizontalAlignment = labels.HorizontalAlignment = HorizontalAlignment.Left;
            var board = new Border
            {
                Height = 44, CornerRadius = new CornerRadius(4), BoxShadow = BoxShadows.Parse("0 16 30 0 #90000000"), BorderBrush = Ui.Brush(Color.Parse("#D9A35C"), 0.8), BorderThickness = new Thickness(0, 2, 0, 0),
                Background = Decor.Fade(Color.Parse("#6B4320"), Color.Parse("#38200E")), Child = labels, Padding = new Thickness(14, 0)
            };
            labels.VerticalAlignment = VerticalAlignment.Center;
            row.Margin = new Thickness(14, 0);
            shelves.Children.Add(Ui.Column(0, row, board));
        }
        shelves.Margin = new Thickness(0, 10, 0, 40);
        Style.Cascade(Skin, shelves.Children);

        var head = new Panel
        {
            Height = 150, Children =
            {
                Ui.Column(2, Ui.Text("Deine Vitrine", 24, Skin.Accent, FontWeight.SemiBold), Ui.Text(all.Game.Title, 52, Skin.Text, Skin.TitleWeight, 1100)).At(HorizontalAlignment.Left, VerticalAlignment.Center),
                Ui.Row(26, Ui.Column(2, Ui.Text(all.Count, 34, Skin.Text, FontWeight.Bold).At(HorizontalAlignment.Right, VerticalAlignment.Center), Ui.Text(all.Rarest is { } best ? $"Seltenstes Stück: {best.Name}" : "Noch ist Platz im Regal", 21, Skin.Muted)),
                    Decor.Ring(104, 10, all.Share, Ui.Brush(Skin.Accent), Ui.Brush(Skin.Muted, 0.22), Ui.Text(all.Percent, 24, Skin.Text, FontWeight.Bold))).At(HorizontalAlignment.Right, VerticalAlignment.Center)
            }
        };
        foreach (var line in ((StackPanel)head.Children[0]).Children) line.HorizontalAlignment = HorizontalAlignment.Left;
        var words = Ui.Column(2, name, text).At(HorizontalAlignment.Left, VerticalAlignment.Center);
        foreach (var line in words.Children) line.HorizontalAlignment = HorizontalAlignment.Left;
        // Messingschild mit der Gravur
        var plate = new Border
        {
            Height = 112, CornerRadius = new CornerRadius(10), Padding = new Thickness(40, 0), Margin = new Thickness(0, 8, 0, 0), BoxShadow = BoxShadows.Parse("0 14 40 0 #A0000000"), BorderBrush = Ui.Brush(Color.Parse("#FFF0C8"), 0.8), BorderThickness = new Thickness(2),
            Background = new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(1, 1, RelativeUnit.Relative),
                GradientStops = { new GradientStop(Color.Parse("#C08A3A"), 0), new GradientStop(Color.Parse("#F6DC9C"), 0.35), new GradientStop(Color.Parse("#D9A650"), 0.6), new GradientStop(Color.Parse("#B27C2E"), 1) }
            },
            Child = new Panel { Children = { words, side.At(HorizontalAlignment.Right, VerticalAlignment.Center) } }
        };
        var roll = Rolling(shelves);
        Grid.SetRow(roll, 1);
        Grid.SetRow(plate, 2);
        return
        [
            new Panel { Background = Decor.Fade(Color.Parse("#14302A"), Color.Parse("#070F0D")) }, new Ambient(Skin),
            new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto"), Margin = new Thickness(100, 30, 100, 84), ClipToBounds = false, Children = { head, roll, plate } }, OverlayHints((PadAction.Back, "Zurück"))
        ];
    }
}
