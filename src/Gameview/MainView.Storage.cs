using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Transformation;
using Gameview.Core;
using Gameview.Core.Library;

namespace Gameview;

// Speicherplatz: Kachelkarte, Ring im Glas, Balkenliste, Datenverwaltung oder Spalten, die so breit sind wie das Spiel groß.
public sealed partial class MainView
{
    /// <param name="Games">Spiele auf diesem Laufwerk, das größte zuerst.</param>
    /// <param name="Measuring">So viele werden noch gemessen.</param>
    private sealed record Hoard(IReadOnlyList<Disk> Disks, int Index, List<(Game Game, long Size)> Games, int Measuring)
    {
        public Disk Disk => Disks[Index];
        public long Used => Games.Sum(g => g.Size);
        /// <summary>Alles, was kein Spiel ist. Launcher schätzen manchmal zu hoch.</summary>
        public long Other => Math.Max(0, Disk.Used - Used);
        public double Share(long part) => Disk.Total == 0 ? 0 : Math.Clamp((double)part / Disk.Total, 0, 1);
        public string Status => Measuring > 0 ? T($"Noch {Measuring} zu messen …") : Games.Count == 1 ? T("1 Spiel") : T($"{Games.Count} Spiele");
    }

    private static string DiskName(Disk d) => d.Label.Length > 0 ? $"{d.Label} ({d.Root.TrimEnd('\\')})" : d.Root;

    /// <summary>Freier Platz über alle Laufwerke mit Spielen.</summary>
    internal string FreeText => Model.Disks() is { Count: > 0 } disks ? T($"{Ui.Size(disks.Sum(d => d.Free))} frei") : "";

    public void ShowStorage()
    {
        var disks = Model.Disks();
        if (disks.Count == 0) { Toast(T("Hier liegen noch keine Spiele")); return; }
        var index = 0;
        var page = new Panel { Background = Ui.Brush(Skin.BgBottom) };
        var stop = new CancellationTokenSource();
        Overlay? me = null;

        void Fill(string? key)
        {
            var here = Model.Games.Where(g => g.Folders.Count > 0 && g.Emulator is null && DiskSpaceRoot(g, disks) == disks[index].Root).ToList();
            var known = here.Select(g => (Game: g, Size: Model.SizeOf(g))).ToList();
            var all = new Hoard(disks, index, known.Where(g => g.Size > 0).Select(g => (g.Game, g.Size!.Value)).OrderByDescending(g => g.Value).ToList(), known.Count(g => g.Size is null));
            page.Children.Clear();
            page.Children.AddRange(Skin.Id switch
            {
                "xbox" => StorageTiles(all),
                "ps5" => StorageRing(all),
                "ps4" => StorageBars(all),
                "switch" => StorageSheet(all),
                _ => StorageSlats(all)
            });
            List<(PadAction, string)> hints = [(PadAction.Confirm, T("Auswählen")), (PadAction.Back, T("Zurück"))];
            if (disks.Count > 1) hints.InsertRange(0, [(PadAction.PrevTab, ""), (PadAction.NextTab, T("Laufwerk"))]);
            page.Children.Add(OverlayHints([.. hints]));
            if (me is null) return;
            UpdateLayout();
            Nav.FocusKey(key);
        }
        Fill(null);
        me = Push(page, () => { stop.Cancel(); Remove(me!); }, a =>
        {
            if (a is not (PadAction.PrevTab or PadAction.NextTab) || disks.Count < 2) return false;
            index = (index + (a == PadAction.NextTab ? 1 : disks.Count - 1)) % disks.Count;
            Sound(Sfx.Tab);
            Fill(null);
            return true;
        });
        me.Root.Tag = "storage";
        // Was die Launcher nicht verraten, wird nachgemessen und erscheint nach und nach
        _ = Model.Measure(Model.Games, stop.Token, () => { if (_overlays.Count > 0 && _overlays[^1] == me) Fill(Nav.Current?.Key); });
    }

    private static string? DiskSpaceRoot(Game g, IReadOnlyList<Disk> disks) => DiskSpace.RootOf(g.Folders[^1], disks.Select(d => d.Root));

    private void StorageMenu(Game g) => Menu(g.Title, $"{Ui.Size(Model.SizeOf(g) ?? 0)}   ·   {(g.LastPlayed is { } last ? T($"Zuletzt gespielt {Ui.Ago(last)}") : T("Noch nie gespielt"))}",
        [(T("Deinstallieren"), "trash", () => AskRemove(g)), (T("Spielseite öffnen"), "info", () => ShowDetails(g)), (T("Abbrechen"), null, () => { })], about: g);

    // ---------- Löschen ----------

    /// <summary>Immer erst fragen. Danach fragt meist noch der Launcher oder Windows.</summary>
    internal void AskRemove(Game g)
    {
        var removal = Model.RemovalOf(g);
        if (removal.Kind == RemovalKind.None)
        {
            Ask(T($"{g.Title} löschen"), g.Emulator is not null || g.Store == "Eigene" ? T("Dieses Spiel hat kein Deinstallationsprogramm. Lösche seinen Ordner selbst, wenn du es nicht mehr brauchst.")
                : T($"Für dieses Spiel hat Gameview keinen Weg gefunden. In {g.Launcher} kannst du es löschen."), ("OK", () => { }));
            return;
        }
        var room = Model.SizeOf(g) is > 0 and { } size ? T($"Das macht {Ui.Size(size)} frei. ") : "";
        var how = removal.Kind switch
        {
            RemovalKind.Url => T($"{g.Store} öffnet sich und fragt noch einmal nach."),
            RemovalKind.Program => T("Das Deinstallationsprogramm des Spiels öffnet sich. Fragt Windows nach Erlaubnis, brauchst du dafür Maus oder Tastatur."),
            RemovalKind.StoreApp => T("Windows löscht es sofort."),
            _ when Model.Unix is not null => T("Gameview löscht es sofort."),
            _ => T("Epic erlaubt das nur in seinem eigenen Fenster. Gameview öffnet dort die Bibliothek: drei Punkte am Spiel, dann „Deinstallieren“.")
        };
        Ask(T($"{g.Title} deinstallieren?"), T($"{room}{how}\nSpielstände, die nicht in der Cloud liegen, können verloren gehen."), (T("Deinstallieren"), () => Remove(g, removal)), (T("Behalten"), () => { }));
    }

    private async void Remove(Game g, Removal removal)
    {
        if (Model.Demo) { Toast(T("In der Demo passiert hier nichts")); return; }
        if (removal.Kind is RemovalKind.Url or RemovalKind.Program || removal.Kind == RemovalKind.Launcher && Model.Unix is null) Minimize?.Invoke();
        else Toast(T($"{g.Title} wird gelöscht …"));
        if (await Model.Remove(g)) return;
        Restore?.Invoke();
        Ask(T("Das hat nicht geklappt"), T($"{g.Title} ließ sich von hier aus nicht löschen. Versuch es in {g.Launcher}."), ("OK", () => { }));
    }

    /// <summary>Ist etwas verschwunden, das hier gelöscht werden sollte?</summary>
    private async Task WatchRemovals()
    {
        foreach (var g in await Model.CheckRemovals())
        {
            Toast(Model.SizeOf(g) is > 0 and { } size ? T($"{g.Title} ist gelöscht, {Ui.Size(size)} sind wieder frei") : T($"{g.Title} ist gelöscht"));
            // Eine offene Übersicht zeigt sonst noch das alte Bild
            if (HasOverlay && _overlays[^1].Root.Tag is "storage") { Pop(); ShowStorage(); }
        }
    }

    // ---------- Bausteine ----------

    private NavItem Belongs(Game g, double w, double h) => new() { Key = g.Id, Group = "overlay", Width = w, Height = h, Confirm = () => StorageMenu(g) };

    private static Border Art(Game g, double w, double h, double radius, int pixels = 300)
    {
        var art = new GameArt(g, w, h, pixels) { Named = false };
        art.Show(true);
        return new Border { Width = w, Height = h, ClipToBounds = true, CornerRadius = new CornerRadius(radius), Child = art };
    }

    private Control Nothing(Hoard all) => Ui.Text(all.Measuring > 0 ? T("Gameview misst gerade nach …") : T("Auf diesem Laufwerk liegen keine Spiele."), 27, Skin.Muted);

    /// <summary>Kacheln, deren Fläche der Größe entspricht. Teilt immer die kürzere Seite, damit keine schmalen Streifen entstehen.</summary>
    internal static List<Rect> Treemap(IReadOnlyList<double> sizes, Rect area)
    {
        var result = new List<Rect>();
        void Split(int from, int to, Rect r)
        {
            if (to - from == 1) { result.Add(r); return; }
            var total = 0.0;
            for (var i = from; i < to; i++) total += sizes[i];
            var (half, cut) = (sizes[from], from + 1);
            while (cut < to - 1 && half + sizes[cut] / 2 < total / 2) half += sizes[cut++];
            var share = half / total;
            var (a, b) = r.Width >= r.Height
                ? (new Rect(r.X, r.Y, r.Width * share, r.Height), new Rect(r.X + r.Width * share, r.Y, r.Width * (1 - share), r.Height))
                : (new Rect(r.X, r.Y, r.Width, r.Height * share), new Rect(r.X, r.Y + r.Height * share, r.Width, r.Height * (1 - share)));
            Split(from, cut, a);
            Split(cut, to, b);
        }
        if (sizes.Count > 0) Split(0, sizes.Count, area);
        return result;
    }

    // ---------- Xbox: eine Karte aus Kacheln, große Spiele sind große Flächen ----------

    private Control[] StorageTiles(Hoard all)
    {
        const double w = 1720, h = 640, gap = 10;
        var green = Color.Parse("#3DDC50");
        var disks = Ui.Row(14);
        foreach (var (i, d) in all.Disks.Index())
        {
            var on = i == all.Index;
            var words = Ui.Column(2, Ui.Text(DiskName(d), 24, Skin.Text, FontWeight.SemiBold, 380), Ui.Text(T($"{Ui.Size(d.Free)} frei von {Ui.Size(d.Total)}"), 20, on ? Skin.Text : Skin.Muted)).At(HorizontalAlignment.Left, VerticalAlignment.Top);
            foreach (var line in words.Children) line.HorizontalAlignment = HorizontalAlignment.Left;
            disks.Children.Add(new Border
            {
                Width = 440, Height = 122, CornerRadius = new CornerRadius(8), Background = Ui.Brush(on ? Color.Parse("#1D4A20") : Color.Parse("#232A25"), 0.95), Padding = new Thickness(22, 16, 22, 18),
                Child = new Panel { Children = { words, Decor.Bar(396, 12, d.Total == 0 ? 0 : (double)d.Used / d.Total, Ui.Brush(green), Ui.Brush(Colors.Black, 0.5), 3).At(HorizontalAlignment.Left, VerticalAlignment.Bottom) } }
            });
        }
        var map = new Canvas { Width = w, Height = h };
        // Winzige Spiele bekommen mehr Fläche, als ihnen zusteht, sonst könnte man sie nicht lesen
        var most = all.Games.Count > 0 ? all.Games[0].Size : 1;
        var shown = all.Games.Take(22).ToList();
        var floor = shown.Count > 14 ? 0.09 : 0.12;
        var spots = Treemap(shown.Select(g => Math.Max((double)g.Size / most, floor)).ToList(), new Rect(0, 0, w + gap, h + gap));
        foreach (var ((g, size), spot) in shown.Zip(spots))
        {
            var (tw, th) = (spot.Width - gap, spot.Height - gap);
            var item = Belongs(g, tw, th);
            (item.BorderThickness, item.Padding, item.CornerRadius) = (new Thickness(4), new Thickness(3), new CornerRadius(9));
            var big = Math.Min(tw, th);
            var (title, number) = (big > 260 ? 32 : big > 150 ? 24 : 19, big > 260 ? 52 : big > 150 ? 34 : 22);
            var words = Ui.Column(0, Ui.Text(Ui.Size(size), tw < 140 ? 20 : number, Colors.White, FontWeight.Bold, tw - 28), Ui.Text(g.Title, tw < 140 ? 17 : title, Colors.White, FontWeight.SemiBold, tw - 28).With(t => (t.TextWrapping, t.MaxLines) = (TextWrapping.Wrap, 2)))
                .At(HorizontalAlignment.Left, VerticalAlignment.Bottom, new Thickness(12, 0, 0, 10));
            foreach (var line in words.Children) line.HorizontalAlignment = HorizontalAlignment.Left;
            var art = new GameArt(g, tw - 14, th - 14, 640, tw > th * 1.2) { Named = false };
            art.Show(true);
            var shade = new Border { Background = Decor.Fade(Color.Parse("#30000000"), Color.Parse("#E0000000")) };
            item.Child = new Border { CornerRadius = new CornerRadius(4), ClipToBounds = true, Child = new Panel { Children = { art, shade, words } } };
            item.Look = on => { item.BorderBrush = on ? Ui.Brush(Skin.Ring) : Brushes.Transparent; shade.Background = on ? Decor.Fade(Color.Parse("#60107C10"), Color.Parse("#F0107C10")) : Decor.Fade(Color.Parse("#30000000"), Color.Parse("#E0000000")); };
            item.Look(false);
            Canvas.SetLeft(item, spot.X);
            Canvas.SetTop(item, spot.Y);
            map.Children.Add(item);
        }
        Style.Cascade(Skin, map.Children);
        var column = Ui.Column(18, new Panel { Width = w, Children = { Ui.Text(T("Speicherplatz"), 46, Skin.Text, Skin.TitleWeight).At(HorizontalAlignment.Left, VerticalAlignment.Center), Ui.Text(all.Status, 24, Skin.Muted).At(HorizontalAlignment.Right, VerticalAlignment.Bottom) } }, disks, shown.Count == 0 ? Nothing(all) : map);
        foreach (var c in column.Children) c.HorizontalAlignment = HorizontalAlignment.Left;
        if (all.Games.Count > shown.Count)
        {
            var rest = new WrapPanel { ItemSpacing = 14, LineSpacing = 14, Width = w };
            foreach (var (g, size) in all.Games.Skip(shown.Count)) rest.Children.Add(LineOf(g, size, 420, 84));
            column.Children.Add(rest);
        }
        column.Margin = new Thickness(100, 40, 80, 100);
        return [new Ambient(Skin), Rolling(column), Footer(90)];
    }

    /// <summary>Kleine Kachel mit Bild, Name und Größe.</summary>
    private NavItem LineOf(Game g, long size, double w, double h)
    {
        var item = Belongs(g, w, h);
        (item.BorderThickness, item.CornerRadius, item.Padding) = (new Thickness(4), new CornerRadius(8), new Thickness(8, 0));
        var words = Ui.Column(0, Ui.Text(g.Title, 21, Skin.Text, FontWeight.SemiBold, w - h - 40), Ui.Text(Ui.Size(size), 19, Skin.Text));
        foreach (var line in words.Children) line.HorizontalAlignment = HorizontalAlignment.Left;
        words.VerticalAlignment = VerticalAlignment.Center;
        item.Child = Ui.Row(14, Art(g, h - 26, h - 26, 5), words);
        item.Look = on => { item.Background = Ui.Brush(on ? Skin.Accent : Color.Parse("#232A25")); item.BorderBrush = on ? Ui.Brush(Skin.Ring) : Brushes.Transparent; };
        item.Look(false);
        return item;
    }

    // ---------- PS5: großer Ring links, Glas rechts ----------

    private Control[] StorageRing(Hoard all)
    {
        const double size = 470;
        var name = Ui.Text("", 24, Skin.Muted, maxWidth: 320);
        var number = Ui.Text("", 54, Skin.Text, FontWeight.Medium);
        (name.HorizontalAlignment, number.HorizontalAlignment) = (HorizontalAlignment.Center, HorizontalAlignment.Center);
        var games = Decor.Ring(size, 26, all.Share(all.Other + all.Used), Decor.Fade(Color.Parse("#7FB2FF"), Color.Parse("#3D6BFF")), Ui.Brush(Colors.White, 0.12));
        var other = Decor.Ring(size, 26, all.Share(all.Other), Ui.Brush(Color.Parse("#8891A8")), Brushes.Transparent);
        // Das gewählte Spiel leuchtet am Ende des Bogens
        var one = new ContentControl();
        void Tell(Game? g, long bytes)
        {
            (name.Text, number.Text) = g is null ? (T("frei"), Ui.Size(all.Disk.Free)) : (g.Title, Ui.Size(bytes));
            one.Content = g is null ? null : Decor.Ring(size + 44, 8, all.Share(bytes), Brushes.White, Brushes.Transparent);
        }
        Tell(null, 0);
        Control Key(IBrush brush, string label, long bytes) => Ui.Row(14, new Border { Width = 18, Height = 18, CornerRadius = new CornerRadius(9), Background = brush, VerticalAlignment = VerticalAlignment.Center }, Ui.Text(label, 23, Skin.Muted), Ui.Text(Ui.Size(bytes), 23, Skin.Text, FontWeight.Medium));
        var keys = Ui.Column(12, Key(Ui.Brush(Color.Parse("#5E93FF")), T("Spiele"), all.Used), Key(Ui.Brush(Color.Parse("#8891A8")), T("Anderes"), all.Other), Key(Ui.Brush(Colors.White, 0.25), T("Frei"), all.Disk.Free));
        var left = Ui.Column(34, new Panel { Width = size + 60, Height = size + 60, Children = { games.At(HorizontalAlignment.Center, VerticalAlignment.Center), other.At(HorizontalAlignment.Center, VerticalAlignment.Center), one.At(HorizontalAlignment.Center, VerticalAlignment.Center), Ui.Column(2, number, name).At(HorizontalAlignment.Center, VerticalAlignment.Center) } }, keys);
        keys.HorizontalAlignment = HorizontalAlignment.Center;

        var list = Ui.Column(8);
        foreach (var (g, bytes) in all.Games)
        {
            var item = Belongs(g, double.NaN, 96);
            (item.CornerRadius, item.Padding) = (new CornerRadius(24), new Thickness(16, 0, 30, 0));
            item.OnFocus = () => Tell(g, bytes);
            var (title, value) = (Ui.Text(g.Title, 27, Skin.Text, FontWeight.Medium, 520), Ui.Text(Ui.Size(bytes), 25, Skin.Text, FontWeight.Medium));
            var store = Ui.Text(g.From, 20, Skin.Muted);
            var words = Ui.Column(2, title, store);
            foreach (var line in words.Children) line.HorizontalAlignment = HorizontalAlignment.Left;
            words.VerticalAlignment = VerticalAlignment.Center;
            item.Child = new Panel { Children = { Ui.Row(22, Art(g, 68, 68, 16), words).At(HorizontalAlignment.Left, VerticalAlignment.Center), value.At(HorizontalAlignment.Right, VerticalAlignment.Center) } };
            item.Look = on =>
            {
                item.Background = on ? Brushes.White : Brushes.Transparent;
                title.Foreground = value.Foreground = Ui.Brush(on ? Skin.OnAccent : Skin.Text);
                store.Foreground = Ui.Brush(on ? Color.Parse("#4A5164") : Skin.Muted);
            };
            item.Look(false);
            list.Children.Add(item);
        }
        Style.Cascade(Skin, list.Children);
        list.Margin = new Thickness(26, 24, 26, 40);
        Control inside = all.Games.Count == 0 ? Nothing(all).At(HorizontalAlignment.Center, VerticalAlignment.Center) : Rolling(list);
        var glass = new Border { Width = 940, CornerRadius = new CornerRadius(34), ClipToBounds = true, Background = Decor.Fade(Color.Parse("#D0262C3D"), Color.Parse("#D0141824"), 0.5), BorderBrush = Ui.Brush(Colors.White, 0.14), BorderThickness = new Thickness(1.5), Child = inside };
        var tabs = Ui.Row(12);
        foreach (var (i, d) in all.Disks.Index())
            tabs.Children.Add(new Border { CornerRadius = new CornerRadius(26), Padding = new Thickness(26, 11), Background = i == all.Index ? Brushes.White : Ui.Brush(Colors.White, 0.12), Child = Ui.Text(DiskName(d), 23, i == all.Index ? Skin.OnAccent : Skin.Text, FontWeight.Medium, 330) });
        return
        [
            new Ambient(Skin), Ui.Text(T("Speicherplatz"), 50, Skin.Text, Skin.TitleWeight).At(HorizontalAlignment.Left, VerticalAlignment.Top, new Thickness(110, 70, 0, 0)),
            tabs.At(HorizontalAlignment.Left, VerticalAlignment.Top, new Thickness(110, 158, 0, 0)), left.At(HorizontalAlignment.Left, VerticalAlignment.Bottom, new Thickness(170, 0, 0, 80)),
            Ui.Text(all.Status, 23, Skin.Muted).At(HorizontalAlignment.Right, VerticalAlignment.Top, new Thickness(0, 86, 120, 0)),
            glass.At(HorizontalAlignment.Right, VerticalAlignment.Stretch, new Thickness(0, 136, 100, 96))
        ];
    }

    // ---------- PS4: Balken über die ganze Breite ----------

    private Control[] StorageBars(Hoard all)
    {
        var list = Ui.Column(0);
        var most = all.Games.Count > 0 ? all.Games[0].Size : 1;
        foreach (var (g, bytes) in all.Games)
        {
            var item = Belongs(g, double.NaN, 100);
            (item.BorderThickness, item.Padding) = (new Thickness(0, 1.5), new Thickness(100, 0));
            var bar = new Border { Height = 100, Width = Math.Max(6, 1720.0 * bytes / most), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(-100, 0, 0, 0), Background = Decor.Fade(Color.Parse("#201E88E5"), Color.Parse("#901E88E5"), 1, 0) };
            item.Child = new Panel
            {
                Children =
                {
                    bar, Ui.Row(28, Art(g, 72, 72, 0), Ui.Text(g.Title, 29, Skin.Text, FontWeight.Light, 900)).At(HorizontalAlignment.Left, VerticalAlignment.Center),
                    Ui.Row(40, Ui.Text(g.LastPlayed is { } last ? T($"Zuletzt {Ui.Ago(last)}") : T("Noch nie gespielt"), 21, Color.Parse("#DCE9FB")), Ui.Text(Ui.Size(bytes), 29, Skin.Text)).At(HorizontalAlignment.Right, VerticalAlignment.Center)
                }
            };
            item.Look = on => { item.Background = on ? Ui.Brush(Color.Parse("#1565C0"), 0.75) : Brushes.Transparent; item.BorderBrush = Ui.Brush(Colors.White, on ? 0.9 : 0.13); };
            item.Look(false);
            list.Children.Add(item);
        }
        Style.Cascade(Skin, list.Children);
        list.Margin = new Thickness(0, 14, 0, 80);
        var words = Ui.Column(8, Ui.Text(DiskName(all.Disk), 44, Skin.Text, Skin.TitleWeight, 900), Ui.Text(T($"{Ui.Size(all.Disk.Free)} frei von {Ui.Size(all.Disk.Total)}   ·   {all.Status}"), 24, Skin.Muted)).At(HorizontalAlignment.Left, VerticalAlignment.Center);
        foreach (var line in words.Children) line.HorizontalAlignment = HorizontalAlignment.Left;
        var meter = Ui.Row(0);
        const double wide = 640;
        foreach (var (bytes, brush) in new[] { (all.Used, Brushes.White), (all.Other, Ui.Brush(Color.Parse("#4FB3FF"))), (all.Disk.Free, (IBrush)Ui.Brush(Colors.White, 0.18)) })
            meter.Children.Add(new Border { Width = wide * all.Share(bytes), Height = 14, Background = brush });
        Control Key(string label, IBrush brush) => Ui.Row(10, new Border { Width = 14, Height = 14, Background = brush, VerticalAlignment = VerticalAlignment.Center }, Ui.Text(label, 20, Skin.Text));
        var legend = Ui.Row(28, Key(T("Spiele"), Brushes.White), Key(T("Anderes"), Ui.Brush(Color.Parse("#4FB3FF"))), Key(T("Frei"), Ui.Brush(Colors.White, 0.3)));
        legend.HorizontalAlignment = HorizontalAlignment.Right;
        var head = new Border
        {
            Height = 190, Background = Ui.Brush(Color.Parse("#0A2F6B"), 0.55), BorderBrush = Ui.Brush(Colors.White, 0.35), BorderThickness = new Thickness(0, 0, 0, 1.5), Padding = new Thickness(100, 0),
            Child = new Panel { Children = { Ui.Row(30, Ui.Icon("folder", 76, Skin.Text), words).At(HorizontalAlignment.Left, VerticalAlignment.Center), Ui.Column(16, meter, legend).At(HorizontalAlignment.Right, VerticalAlignment.Center) } }
        };
        Control below = all.Games.Count == 0 ? Nothing(all).At(HorizontalAlignment.Center, VerticalAlignment.Center) : Rolling(list);
        Grid.SetRow(below, 1);
        return [new Panel { Background = Decor.Fade(Skin.BgTop, Skin.BgBottom) }, new Ambient(Skin), new Grid { RowDefinitions = new RowDefinitions("Auto,*"), Margin = new Thickness(0, 0, 0, 70), ClipToBounds = true, Children = { head, below } }];
    }

    // ---------- Switch: aufgeräumte Datenverwaltung mit Kästchen ----------

    private Control[] StorageSheet(Hoard all)
    {
        const int blocks = 40;
        var red = Color.Parse("#E60012");
        var list = Ui.Column(0);
        foreach (var (g, bytes) in all.Games)
        {
            var item = Belongs(g, double.NaN, 102);
            (item.BorderThickness, item.Padding, item.CornerRadius) = (new Thickness(4), new Thickness(22, 0, 34, 0), new CornerRadius(8));
            var title = Ui.Text(g.Title, 27, Skin.Text, FontWeight.Medium, 900);
            var value = Ui.Text(Ui.Size(bytes), 26, Skin.Accent, FontWeight.SemiBold);
            item.Child = new Panel { Children = { Ui.Row(26, Art(g, 74, 74, 4), title).At(HorizontalAlignment.Left, VerticalAlignment.Center), value.At(HorizontalAlignment.Right, VerticalAlignment.Center) } };
            item.Look = on => { item.Background = on ? Brushes.White : Brushes.Transparent; item.BorderBrush = on ? Ui.Brush(Skin.Ring) : Brushes.Transparent; title.Foreground = Ui.Brush(on ? Skin.Accent : Skin.Text); };
            item.Look(false);
            list.Children.Add(item);
            list.Children.Add(new Border { Height = 1.5, Background = Ui.Brush(Colors.Black, 0.10), Margin = new Thickness(18, 3) });
        }
        Style.Cascade(Skin, list.Children.OfType<NavItem>().ToList<Control>());
        list.Margin = new Thickness(0, 8, 14, 40);
        var meter = Ui.Row(5);
        var (used, filled) = (all.Share(all.Used), all.Share(all.Used + all.Other));
        for (var i = 0; i < blocks; i++)
            meter.Children.Add(new Border { Width = 34, Height = 30, CornerRadius = new CornerRadius(4), Background = Ui.Brush(i < used * blocks ? red : i < filled * blocks ? Color.Parse("#7D858C") : Color.Parse("#D3D7DA")) });
        Control Key(string label, Color c) => Ui.Row(10, new Border { Width = 20, Height = 20, CornerRadius = new CornerRadius(4), Background = Ui.Brush(c), VerticalAlignment = VerticalAlignment.Center }, Ui.Text(label, 21, Skin.Text));
        var legend = Ui.Row(34, Key(T($"Spiele {Ui.Size(all.Used)}"), red), Key(T($"Anderes {Ui.Size(all.Other)}"), Color.Parse("#7D858C")), Key(T($"Frei {Ui.Size(all.Disk.Free)}"), Color.Parse("#D3D7DA")));
        var head = new Border
        {
            BorderBrush = Ui.Brush(Skin.Text, 0.75), BorderThickness = new Thickness(0, 0, 0, 2), Padding = new Thickness(44, 0, 44, 18),
            Child = new Panel { Children = { Ui.Row(20, Ui.Icon("folder", 44, Skin.Text), Ui.Text(T("Datenverwaltung"), 36, Skin.Text, FontWeight.Medium)).At(HorizontalAlignment.Left, VerticalAlignment.Center), Ui.Text($"{DiskName(all.Disk)}   ·   {all.Status}", 24, Skin.Muted, maxWidth: 800).At(HorizontalAlignment.Right, VerticalAlignment.Bottom) } }
        };
        var top = Ui.Column(16, meter, legend).At(HorizontalAlignment.Center, VerticalAlignment.Top, new Thickness(0, 28, 0, 22));
        Control below = all.Games.Count == 0 ? Nothing(all).At(HorizontalAlignment.Center, VerticalAlignment.Center) : Rolling(list);
        below.Margin = new Thickness(150, 0);
        Grid.SetRow(top, 1);
        Grid.SetRow(below, 2);
        return [new Panel { Background = Decor.Fade(Skin.BgTop, Skin.BgBottom) }, new Ambient(Skin), new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,*"), Margin = new Thickness(60, 44, 60, 84), ClipToBounds = true, Children = { head, top, below } }];
    }
}
