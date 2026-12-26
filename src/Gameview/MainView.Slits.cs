using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Gameview.Core;
using Gameview.Core.Library;
using Gameview.Core.Online;

namespace Gameview;

// Die Menüs im eigenen Skin. Überall gilt dasselbe: Was man anwählt, öffnet sich, und nur das hat Farbe.
public sealed partial class MainView
{
    private static readonly Color Soft = Decor.Alpha(Blick.Bone, 0.84), Faint = Color.Parse("#4A4B50");

    /// <summary>Zeile aus einem Wort und einem Wert. Angewählt füllt sie sich und das Wort wird breit.</summary>
    private static NavItem Phrase(string key, string label, string value, string? icon, Action run, double w, double h = 54, double size = 25, bool filled = false)
    {
        var item = new NavItem { Key = key, Group = "overlay", Confirm = run, Width = w, Height = h, Framed = false };
        item.Look = on =>
        {
            var (fg, soft) = on ? (Blick.Ink, Faint) : (Blick.Bone, Blick.Ash);
            item.Background = on ? Ui.Brush(Blick.Bone) : Brushes.Transparent;
            var right = Ui.Text(value, size - 3, soft, maxWidth: w * 0.46);
            Grid.SetColumn(right, 1);
            Control word = Blick.Word(label, size, on, fg);
            if (icon is not null)
            {
                var sign = Ui.Icon(icon, size, on ? fg : soft, filled);
                Grid.SetColumn(word, 1);
                word = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 18, Children = { sign, word } };
            }
            item.Child = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 18, Margin = new Thickness(18, 0), Children = { word, right } };
        };
        item.Look(false);
        return item;
    }

    /// <summary>Kopf einer Seite: groß, was sie ist, rechts, was es dazu zu wissen gibt.</summary>
    private static Panel Headline(string text, string info, double size = 76, double room = 1200) => new()
    {
        Height = 112, Children =
        {
            Blick.Title(text, size, room).With(t => t.Margin = new Thickness(-size * 0.04, 0, 0, 0)),
            Ui.Text(info, 26, Soft, maxWidth: 1700 - room).At(HorizontalAlignment.Right, VerticalAlignment.Bottom, new Thickness(0, 0, 0, 24))
        }
    };

    private static T Low<T>(T c) where T : Control { c.HorizontalAlignment = HorizontalAlignment.Left; return c; }

    /// <summary>Hintergrund mit einem Hauch der Farbe des Spiels.</summary>
    private static Panel Tinted(Game? g)
    {
        var ground = new SolidColorBrush(Blick.Ink) { Transitions = [new Avalonia.Animation.ColorTransition { Property = SolidColorBrush.ColorProperty, Duration = Ui.Span(600) }] };
        async void Load()
        {
            if (g is null) return;
            var shot = (g.HeroImage ?? g.CoverImage) is { } source ? await Blick.Load(source, 640) : null;
            ground.Color = Blick.Tinted((shot ?? Blick.Poster(g)).Tint);
        }
        Load();
        return new Panel { Background = ground };
    }

    // ---------- Spielseite: der Spalt der Startseite geht ganz auf ----------

    private Control[] DetailOpen(Sheet s)
    {
        var art = new Shutter(new Rect(Blick.Edge, 112, 1010, 640)) { Width = 1920, Height = 556, VerticalAlignment = VerticalAlignment.Top };
        art.Show(new Pane(s.Game));
        var facts = Ui.Row(44);
        foreach (var (label, value, _) in s.Facts) facts.Children.Add(Ui.Row(12, Ui.Text(label, 23, Blick.Ash), Ui.Text(value, 23, Blick.Bone, maxWidth: 640)));

        var play = new NavItem { Key = s.Play.Key, Group = "overlay", Confirm = s.Play.Run, Width = 400, Height = 84, Framed = false, BorderThickness = new Thickness(2) };
        play.Look = on =>
        {
            (play.Background, play.BorderBrush) = (on ? Ui.Brush(Blick.Bone) : Brushes.Transparent, Ui.Brush(Blick.Bone));
            var fg = on ? Blick.Ink : Blick.Bone;
            play.Child = Ui.Row(20, Ui.Icon("play", 30, fg, true), Blick.Word(s.Play.Label, 34, true, fg)).At(HorizontalAlignment.Left, VerticalAlignment.Center, new Thickness(28, 0, 0, 0));
        };
        play.Look(false);
        var left = Ui.Column(20, Low(play));
        if (s.About.Length > 0) left.Children.Add(Low(Wrapped(s.About, 22, Soft, s.Deeds.Count > 8 ? 4 : 3, 560)));

        const double w = 540;
        var deeds = new UniformColumns(2, 5) { ColumnGap = 24, RowHeight = 50 };
        foreach (var d in s.Deeds) deeds.Children.Add(Phrase(d.Key, d.Label, d.Value, d.Icon, d.Run, w, 48, 24, d.Key == "fav" && s.Game.Favorite));
        return
        [
            Tinted(s.Game), art,
            Blick.Title(s.Game.Title, 104).At(HorizontalAlignment.Left, VerticalAlignment.Top, new Thickness(Blick.Edge - 5, 564, 0, 0)),
            facts.At(HorizontalAlignment.Left, VerticalAlignment.Top, new Thickness(Blick.Edge, 694, 0, 0)),
            left.At(HorizontalAlignment.Left, VerticalAlignment.Top, new Thickness(Blick.Edge, 756, 0, 0)),
            deeds.At(HorizontalAlignment.Right, VerticalAlignment.Top, new Thickness(0, 750, Blick.Edge - 18, 0))
        ];
    }

    /// <summary>Füllt erst eine Spalte, dann die nächste.</summary>
    private sealed class UniformColumns(int columns, int rows) : Panel
    {
        public double ColumnGap { get; init; }
        public double RowHeight { get; init; }
        private int Rows => Math.Max(rows, (Children.Count + columns - 1) / columns);

        protected override Size MeasureOverride(Size available)
        {
            var w = 0.0;
            foreach (var c in Children) { c.Measure(Size.Infinity); w = Math.Max(w, c.DesiredSize.Width); }
            var used = (Children.Count + Rows - 1) / Rows;
            return new Size(used * w + (used - 1) * ColumnGap, Math.Min(Rows, Children.Count) * RowHeight);
        }

        protected override Size ArrangeOverride(Size final)
        {
            for (var i = 0; i < Children.Count; i++) Children[i].Arrange(new Rect(new Point(i / Rows * (Children[i].DesiredSize.Width + ColumnGap), i % Rows * RowHeight), Children[i].DesiredSize));
            return final;
        }
    }

    // ---------- Trophäen: jede öffnet ein Stück vom Bild ----------

    private Control[] TrophyMosaic(Cabinet all)
    {
        var title = new ContentControl();
        var text = Low(Wrapped("", 27, Soft, 2, 1180));
        var (date, rate) = (Ui.Text("", 27, Blick.Bone).With(t => t.HorizontalAlignment = HorizontalAlignment.Right), Ui.Text("", 23, Blick.Ash).With(t => t.HorizontalAlignment = HorizontalAlignment.Right));
        var icon = new ContentControl { Width = 128, Height = 128, IsVisible = false };
        void Tell(Trophy t)
        {
            var face = TrophyPicture(t);
            (icon.Content, icon.IsVisible) = (face, face is not null);
            title.Content = Blick.Title(NameOf(t), 84, face is null ? 1280 : 1130);
            text.Text = TextOf(t);
            (date.Text, rate.Text) = (DateOf(t), t.Percent is { } p ? T($"{Decor.Rarity(p)}, {RateOf(t)} haben sie") : "");
        }
        var mosaic = new Mosaic(all.Game, 1920, 600);
        foreach (var t in all.All)
            mosaic.Add(new NavItem { Key = "trophy:" + t.Id, Group = "overlay", Confirm = () => { }, OnFocus = () => Tell(t) }, t.Unlocked is not null);
        mosaic.Begin();
        var head = new Panel
        {
            Height = 54, Children =
            {
                Ui.Row(26, Blick.Word(all.Game.Title, 27, true, Blick.Bone, 900), Ui.Text(TrophyWord, 27, Blick.Ash)).At(HorizontalAlignment.Left, VerticalAlignment.Center),
                Ui.Row(22, Ui.Text(all.Done == all.Total ? T("Das Bild ist komplett") : T($"{all.Count} geöffnet"), 27, Blick.Bone), Blick.Ticks(all.Done, all.Total)).At(HorizontalAlignment.Right, VerticalAlignment.Center)
            }
        };
        return
        [
            Tinted(all.Game), head.At(HorizontalAlignment.Stretch, VerticalAlignment.Top, new Thickness(Blick.Edge, 39, Blick.Edge, 0)),
            mosaic.At(HorizontalAlignment.Left, VerticalAlignment.Top, new Thickness(0, 112, 0, 0)),
            Ui.Row(34, icon, Ui.Column(2, title.With(t => t.Height = 112), text)).At(HorizontalAlignment.Left, VerticalAlignment.Top, new Thickness(Blick.Edge, 740, 0, 0)),
            Ui.Column(6, date, rate).At(HorizontalAlignment.Right, VerticalAlignment.Top, new Thickness(0, 780, Blick.Edge, 0)),
            OverlayHints((PadAction.Back, T("Zurück")))
        ];
    }

    // ---------- Im Spiel: ein Streifen unten, das Spiel bleibt der Blick ----------

    /// <summary>Feld mit einem Zeichen, das beim Öffnen sagt, was es tut.</summary>
    private void Say(Slats row, Deed d, double open, double size, Control? above = null)
    {
        var item = new NavItem { Key = d.Key, Group = "overlay", Confirm = d.Run };
        row.Add(item, Ui.Icon(d.Icon, 34, Blick.Bone, d.Icon == "play").At(HorizontalAlignment.Center, VerticalAlignment.Bottom, new Thickness(0, 0, 0, 34)), on =>
        {
            var (fg, soft) = on ? (Blick.Ink, Faint) : (Blick.Bone, Blick.Ash);
            var words = Ui.Column(0, Low(Blick.Title(d.Label, size, open - 60).With(t => t.Foreground = Ui.Brush(fg))));
            if (d.Value.Length > 0) words.Children.Add(Low(Ui.Text(d.Value.Replace(T("Ton: "), ""), 23, soft, maxWidth: open - 60)));
            var face = new Panel { Children = { Ui.Icon(d.Icon, size * 0.8, fg, d.Icon == "play").At(HorizontalAlignment.Left, VerticalAlignment.Top, new Thickness(30, 30, 0, 0)), words.At(HorizontalAlignment.Left, VerticalAlignment.Bottom, new Thickness(30, 0, 0, 24)) } };
            return face;
        });
    }

    private Control QuickSlats(Board b)
    {
        const double open = 460;
        var row = new Slats(1920, 236, open);
        Say(row, b.Resume, open, 44);
        foreach (var d in b.Deeds) Say(row, d, open, 44);
        row.Begin();
        var words = Ui.Column(4, Low(Blick.Title(b.Game.Title, 70, 900)), Low(b.Info.With(t => (t.FontSize, t.Foreground, t.TextWrapping) = (24, Ui.Brush(Soft), TextWrapping.NoWrap))), Low(b.Battery.With(t => t.Foreground = Ui.Brush(Soft))));
        b.Info.Text = b.Info.Text?.Replace("\n", "       ");
        var dials = Ui.Row(64);
        foreach (var d in b.Dials)
            dials.Children.Add(Ui.Column(10, Low(Ui.Row(14, Value(d, 46).With(v => v.FontFamily = Blick.Width(4)), Ui.Text(d.Label, 22, Blick.Ash).With(t => (t.VerticalAlignment, t.Margin) = (VerticalAlignment.Bottom, new Thickness(0, 0, 0, 8))))), d.Watch(new Gauge(Skin) { Width = 230, Height = 26 })));
        return new Border
        {
            Background = Ui.Brush(Blick.Ink), VerticalAlignment = VerticalAlignment.Bottom, Height = 520, Child = new Panel
            {
                Children =
                {
                    words.At(HorizontalAlignment.Left, VerticalAlignment.Top, new Thickness(Blick.Edge, 22, 0, 0)), dials.At(HorizontalAlignment.Right, VerticalAlignment.Top, new Thickness(0, 44, Blick.Edge, 0)),
                    row.At(HorizontalAlignment.Left, VerticalAlignment.Bottom, new Thickness(0, 0, 0, 84)), OverlayHints((PadAction.Confirm, T("Auswählen")), (PadAction.Back, T("Schließen")))
                }
            }
        };
    }

    // ---------- Menü-Taste: oben die Zeit, unten die Türen ----------

    private Control PowerSlats(List<Deed> play, List<Deed> pc)
    {
        const double open = 640;
        var row = new Slats(1920, 460, open);
        var group = Ui.Text("", 27, Blick.Ash);
        foreach (var (name, d) in play.Select(d => (PowerPlay, d)).Concat(pc.Select(d => (PowerPc, d))))
        {
            Say(row, d, open, 76);
            var item = (NavItem)row.Children[^1];
            item.OnFocus = () => group.Text = name;
        }
        var now = DateTime.Now;
        var who = Ui.Row(24, Avatar(72), Ui.Column(0, Low(Blick.Word(Model.Config.ProfileName, 34, true, Blick.Bone, 700)), Low(Ui.Text(now.ToString(T("dddd, d. MMMM")), 26, Soft))));
        return new Panel
        {
            Background = Ui.Brush(Blick.Ink), Children =
            {
                Blick.Title(now.ToString("HH:mm"), 330).At(HorizontalAlignment.Left, VerticalAlignment.Top, new Thickness(Blick.Edge - 16, 30, 0, 0)),
                who.At(HorizontalAlignment.Left, VerticalAlignment.Top, new Thickness(Blick.Edge, 404, 0, 0)), group.At(HorizontalAlignment.Right, VerticalAlignment.Top, new Thickness(0, 440, Blick.Edge, 0)),
                row.Begin().At(HorizontalAlignment.Left, VerticalAlignment.Bottom, new Thickness(0, 0, 0, 84)), OverlayHints((PadAction.Confirm, T("Auswählen")), (PadAction.Back, T("Schließen")))
            }
        };
    }

    // ---------- Profile ----------

    private Control[] ProfileSlats(List<Seat> seats)
    {
        const double open = 700;
        var row = new Slats(1920, 640, open, 420);
        foreach (var s in seats)
        {
            var fill = s.Data is null ? Blick.Bone : Decor.Mix(ColorOf(s), Colors.Black, 0.12);
            row.Add(SeatItem(s, 0, 0, 0), new Panel { Children = { Blick.Title(s.Name, 40, 380).With(t => { t.FontFamily = Blick.Width(1); t.FontSize = 40; }).At(HorizontalAlignment.Center, VerticalAlignment.Bottom, new Thickness(0, 0, 0, 34)), SeatFace(s, 92, true).At(HorizontalAlignment.Center, VerticalAlignment.Top, new Thickness(0, 34, 0, 0)) } }, on =>
            {
                var (fg, soft) = s.Data is null && on ? (Blick.Ink, Faint) : (Colors.White, Decor.Alpha(Colors.White, 0.86));
                return new Panel
                {
                    Children =
                    {
                        (s.Data?.Picture is null && s.Data is not null ? new Panel() : SeatFace(s, 250, true)).At(HorizontalAlignment.Left, VerticalAlignment.Top, new Thickness(44, 44, 0, 0)),
                        Ui.Column(2, Low(Blick.Title(s.Name, 110, open - 88).With(t => t.Foreground = Ui.Brush(fg))), Low(Ui.Text(Details(s), 27, soft, maxWidth: open - 88))).At(HorizontalAlignment.Left, VerticalAlignment.Bottom, new Thickness(40, 0, 0, 36))
                    }
                };
            }, fill);
        }
        row.Begin(Math.Max(0, seats.FindIndex(s => s.Data?.Id == Model.Config.ProfileId)));
        var words = Ui.Column(0, Low(Blick.Title(Who, 112)), Low(Ui.Text(WhyProfiles, 26, Soft)));
        return [new Panel { Background = Ui.Brush(Blick.Ink) }, words.At(HorizontalAlignment.Left, VerticalAlignment.Top, new Thickness(Blick.Edge - 4, 60, 0, 0)), row.At(HorizontalAlignment.Left, VerticalAlignment.Top, new Thickness(0, 304, 0, 0))];
    }

    // ---------- Freunde: links die Namen, rechts geht auf, was sie spielen ----------

    private Control FriendNames(IReadOnlyList<Friend> friends, string? note, NavItem? close)
    {
        const double w = 900;
        var art = new Shutter { Width = 900, Hinge = 1 };
        var game = new ContentControl();
        var where = Ui.Text("", 26, Soft, maxWidth: 760);
        var list = Ui.Column(0, Note(note, w - 60, Soft).With(n => n.Margin = new Thickness(18, 0, 0, 24)));
        var many = 0;
        foreach (var group in friends.GroupBy(f => f.State))
        {
            list.Children.Add(Low(Ui.Text($"{GroupName(group.Key)}   {group.Count()}", 23, Blick.Ash).With(t => t.Margin = new Thickness(18, list.Children.Count > 1 ? 30 : 0, 0, 8))));
            foreach (var f in group)
            {
                var item = FriendItem(f, w, 82, 0);
                item.Framed = false;
                var face = Face(f, 82, 0, many++ < 80);
                item.OnFocus = () =>
                {
                    var known = SameGame(f);
                    art.Show(f.Game is null ? null : new Pane(known ?? new Game { Id = "friend", Title = f.Game, Store = "", Launch = default, LaunchTarget = "" }));
                    game.Content = f.Game is null ? null : Blick.Title(f.Game, 84, 760);
                    where.Text = f.Game is null ? "" : known is null ? T($"{f.Name} spielt gerade") : T($"{f.Name} spielt gerade, du hast es auch");
                };
                item.Look = on =>
                {
                    var (fg, soft) = on ? (Blick.Ink, Faint) : (Away(f) ? Blick.Ash : Blick.Bone, Blick.Ash);
                    item.Background = on ? Ui.Brush(Blick.Bone) : Brushes.Transparent;
                    Detach(face);
                    var state = Ui.Text(StateText(f), 23, soft, maxWidth: 300);
                    var name = Blick.Word(f.Name, 34, on, fg);
                    Grid.SetColumn(name, 1);
                    Grid.SetColumn(state, 2);
                    item.Child = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), ColumnSpacing = 24, Margin = new Thickness(0, 0, 24, 0), Children = { face, name, state } };
                };
                item.Look(false);
                list.Children.Add(item);
                list.Children.Add(new Border { Height = Blick.Gap });
            }
        }
        if (close is not null) { (close.Width, close.HorizontalAlignment) = (420, HorizontalAlignment.Left); list.Children.Add(close); }
        list.Margin = new Thickness(0, 0, 0, 60);
        return new Panel
        {
            Background = Ui.Brush(Blick.Ink), Children =
            {
                new Border { Width = 900, Height = 700, Child = art }.At(HorizontalAlignment.Right, VerticalAlignment.Top),
                Ui.Column(0, Low(game), Low(where)).At(HorizontalAlignment.Left, VerticalAlignment.Top, new Thickness(1056, 726, 0, 0)),
                Headline(T("Freunde"), "", room: 860).At(HorizontalAlignment.Left, VerticalAlignment.Top, new Thickness(Blick.Edge, 30, 0, 0)),
                Ui.Text(friends.Count == 0 ? "" : Summary(friends), 26, Soft).At(HorizontalAlignment.Left, VerticalAlignment.Top, new Thickness(Blick.Edge, 142, 0, 0)),
                Rolling(list).With(r => r.Width = w).At(HorizontalAlignment.Left, VerticalAlignment.Stretch, new Thickness(Blick.Edge - 18, 206, 0, 84)),
                OverlayHints((PadAction.Confirm, T("Auswählen")), (PadAction.Back, T("Schließen")))
            }
        };
    }

    // ---------- Galerie ----------

    private Control[] GalleryWall(Album a)
    {
        var line = Ui.Text("", 26, Soft);
        var title = new ContentControl();
        var few = a.Shown.Count <= 12;
        var wall = few ? new Wall(4, 372, 690) : new Wall(6, 262, 480);
        foreach (var c in a.Shown)
        {
            var mark = Ui.Icon("play", 44, Colors.White, true).At(HorizontalAlignment.Left, VerticalAlignment.Bottom, new Thickness(22, 0, 0, 20));
            mark.IsVisible = c.Clip;
            var item = a.Pick(c, double.NaN, double.NaN, mark);
            item.OnFocus = () => (title.Content, line.Text) = (Blick.Title(c.Game, 76, 1100), Taken(c));
            wall.Add(c.Clip ? "clip:" + c.File : c.File, item);
        }
        var head = new Panel
        {
            Height = 150, Margin = new Thickness(Blick.Edge, 0), Children =
            {
                Ui.Row(26, Blick.Word(a.Title, 27, true, Blick.Bone, 900), Ui.Text(a.Count, 27, Blick.Ash, maxWidth: 800)).At(HorizontalAlignment.Left, VerticalAlignment.Top, new Thickness(0, 4, 0, 0)),
                title.At(HorizontalAlignment.Left, VerticalAlignment.Bottom), line.At(HorizontalAlignment.Right, VerticalAlignment.Bottom, new Thickness(0, 0, 0, 16))
            }
        };
        var roll = wall.In(Plain(wall), true);
        Grid.SetRow(roll, 1);
        return [new Panel { Background = Ui.Brush(Blick.Ink) }, new Grid { RowDefinitions = new RowDefinitions("Auto,*"), RowSpacing = 14, Margin = new Thickness(0, 34, 0, 84), Children = { head, roll } }];
    }

    /// <summary>Scrollt weich, aber ohne an den Rändern auszublenden: Bilder werden sauber abgeschnitten.</summary>
    private static ScrollViewer Plain(Control content) => new()
    {
        Content = content, VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Hidden, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
        Transitions = [new Avalonia.Animation.VectorTransition { Property = ScrollViewer.OffsetProperty, Duration = Ui.Span(240), Easing = new Avalonia.Animation.Easings.CubicEaseOut() }]
    };

    // ---------- Speicherplatz: so breit wie sein Anteil ----------

    private Control[] StorageSlats(Hoard all)
    {
        const double open = 760;
        var row = new Slats(1920, 556, open);
        foreach (var (g, bytes) in all.Games)
            row.Add(Belongs(g, 0, 0), new Panel(), _ => new Panel
            {
                Background = Decor.Fade(Color.Parse("#00000000"), Color.Parse("#C8000000")),
                Children =
                {
                    Ui.Column(0, Low(Blick.Title(g.Title, 70, open - 70)), Low(Ui.Text($"{g.From}       {(g.LastPlayed is { } last ? T($"Zuletzt gespielt {Ui.Ago(last)}") : T("Noch nie gespielt"))}", 24, Blick.Bone, maxWidth: open - 70))).At(HorizontalAlignment.Left, VerticalAlignment.Bottom, new Thickness(32, 0, 0, 26)),
                    new Border { Background = Ui.Brush(Blick.Bone), Padding = new Thickness(18, 6), Child = Blick.Word(Ui.Size(bytes), 30, true, Blick.Ink) }.At(HorizontalAlignment.Left, VerticalAlignment.Top)
                }
            }, pane: new Pane(g), weight: bytes);
        row.Begin();

        // Die ganze Platte als eine Leiste: Spiele, anderes, frei
        const double wide = 1720;
        var bar = Ui.Row(Blick.Gap);
        void Part(long bytes, IBrush brush) => bar.Children.Add(new Border { Width = Math.Max(3, (wide - 2 * Blick.Gap) * all.Share(bytes)), Height = 40, Background = brush });
        Part(all.Used, Ui.Brush(Blick.Bone));
        Part(all.Other, Ui.Brush(Color.Parse("#6C6D72")));
        Part(all.Disk.Free, Ui.Brush(Blick.Coal));
        Control Key(string label, long bytes, Color c) => Ui.Row(12, new Border { Width = 8, Height = 24, Background = Ui.Brush(c), VerticalAlignment = VerticalAlignment.Center }, Ui.Text(label, 23, Blick.Ash), Ui.Text(Ui.Size(bytes), 23, Blick.Bone));
        var legend = Ui.Row(48, Key(T("Spiele"), all.Used, Blick.Bone), Key(T("Anderes"), all.Other, Color.Parse("#6C6D72")), Key(T("Frei"), all.Disk.Free, Blick.Line));
        var disks = Ui.Row(34);
        foreach (var (i, d) in all.Disks.Index()) disks.Children.Add(Blick.Word(DiskName(d), 27, i == all.Index, i == all.Index ? Blick.Bone : Blick.Ash, 420));
        return
        [
            new Panel { Background = Ui.Brush(Blick.Ink) },
            disks.At(HorizontalAlignment.Left, VerticalAlignment.Top, new Thickness(Blick.Edge, 44, 0, 0)),
            Ui.Text(T($"Speicherplatz       {all.Status}"), 27, Blick.Ash).At(HorizontalAlignment.Right, VerticalAlignment.Top, new Thickness(0, 44, Blick.Edge, 0)),
            Blick.Title(T($"{Ui.Size(all.Disk.Free)} frei"), 128, 1300).At(HorizontalAlignment.Left, VerticalAlignment.Top, new Thickness(Blick.Edge - 5, 92, 0, 0)),
            Ui.Text(T($"von {Ui.Size(all.Disk.Total)}"), 32, Soft).At(HorizontalAlignment.Right, VerticalAlignment.Top, new Thickness(0, 186, Blick.Edge, 0)),
            Ui.Column(18, bar, legend).At(HorizontalAlignment.Left, VerticalAlignment.Top, new Thickness(Blick.Edge, 268, 0, 0)),
            (all.Games.Count == 0 ? Nothing(all).At(HorizontalAlignment.Left, VerticalAlignment.Top, new Thickness(Blick.Edge, 480, 0, 0)) : row.At(HorizontalAlignment.Left, VerticalAlignment.Top, new Thickness(0, 420, 0, 0)))
        ];
    }

    // ---------- Bluetooth und WLAN: ein Spektrum aus Spalten ----------

    private Receiver RadioSlits(string title, bool blue)
    {
        var finder = new Finder(Skin) { Width = 800, Height = 420 };
        var status = Ui.Text("", 27, Blick.Bone, maxWidth: 780).With(t => (t.TextWrapping, t.MaxLines, t.HorizontalAlignment) = (TextWrapping.Wrap, 3, HorizontalAlignment.Left));
        var list = Ui.Column(0).With(l => l.Margin = new Thickness(0, 0, 0, 60));
        NavItem Line(Spot s)
        {
            var item = Row(s, 820, 84);
            item.Framed = false;
            item.Look = on =>
            {
                var (fg, soft) = on ? (Blick.Ink, Faint) : (Blick.Bone, Blick.Ash);
                item.Background = on ? Ui.Brush(Blick.Bone) : Brushes.Transparent;
                var words = Names(Blick.Word(s.Name, 29, on || s.On, fg, 540), Ui.Text(s.Note, 21, soft, maxWidth: 540));
                item.Child = new Panel { Margin = new Thickness(18, 0), Children = { Ui.Row(24, Ui.Icon(s.Icon, 34, on || s.On ? fg : soft), words).At(HorizontalAlignment.Left, VerticalAlignment.Center), Signs(s, fg).At(HorizontalAlignment.Right, VerticalAlignment.Center) } };
            };
            item.Look(false);
            return item;
        }
        var right = Ui.Column(30, finder, status);
        if (blue) right.Children.Add(PadHints(12, (name, how) => Ui.Row(18, Ui.Text(name, 23, Blick.Bone).With(t => t.Width = 260), Ui.Text(how, 23, Blick.Ash, maxWidth: 520))));
        return new([new Panel { Background = Ui.Brush(Blick.Ink) }, Headline(title, "", 112).At(HorizontalAlignment.Left, VerticalAlignment.Top, new Thickness(Blick.Edge, 36, 0, 0)),
            Rolling(list).With(r => r.Width = 820).At(HorizontalAlignment.Left, VerticalAlignment.Stretch, new Thickness(Blick.Edge - 18, 178, 0, 84)), right.At(HorizontalAlignment.Right, VerticalAlignment.Top, new Thickness(0, 196, Blick.Edge, 0))], list, status, finder,
            text => Low(Ui.Text(text, 23, Blick.Ash).With(t => t.Margin = new Thickness(18, list.Children.Count > 0 ? 28 : 0, 0, 8))), Line, rows => Straight(rows, Blick.Gap));
    }

    // ---------- Tastatur und Suche: was man tippt, steht riesig da ----------

    private Control TypeWide(string title, TextBlock field, TextBlock count, StackPanel keys, double wide, Hits? hits)
    {
        var line = new ContentControl();
        void Grow() => line.Content = Blick.Title(field.Text ?? "", hits is null ? 168 : 104, 1680);
        field.PropertyChanged += (_, e) => { if (e.Property == TextBlock.TextProperty) Grow(); };
        Grow();
        var root = new Panel
        {
            Background = Ui.Brush(Blick.Ink), Children =
            {
                Ui.Row(26, Blick.Word(title, 27, true, Blick.Bone), hits is null ? count.With(c => c.FontSize = 25) : hits.Head).At(HorizontalAlignment.Left, VerticalAlignment.Top, new Thickness(Blick.Edge, 44, 0, 0)),
                line.At(HorizontalAlignment.Left, VerticalAlignment.Top, new Thickness(Blick.Edge - 5, hits is null ? 210 : 88, 0, 0)),
                keys.At(HorizontalAlignment.Center, VerticalAlignment.Bottom, new Thickness(0, 0, 0, 96)), TypeHints()
            }
        };
        if (hits is not null) root.Children.Add(hits.At(HorizontalAlignment.Left, VerticalAlignment.Top, new Thickness(0, 236, 0, 0)));
        return root;
    }
}
