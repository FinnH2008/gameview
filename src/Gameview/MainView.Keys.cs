using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Transformation;
using Gameview.Core;

namespace Gameview;

// Bildschirmtastatur und Suche: Kacheln, Glasknöpfe, ein Raster aus Linien, eine weiße Tastatur oder flache Felder unter riesiger Schrift.
public sealed partial class MainView
{
    public void ShowSearch()
    {
        if (!Model.Games.Any() || Typing) return;
        Overlay? me = null;
        var hits = new Hits(Skin, this, g => { CloseKeyboard(); Remove(me!); Launch(g); });
        me = Keyboard(T("Spiel suchen"), "", hits, query => hits.Show(query), _ => { }, () =>
        {
            _typedLast = false;
            if (hits.First is { } first) Nav.Focus(first);
        });
    }

    /// <summary>Text eingeben. Leere Eingaben zählen als Abbruch.</summary>
    public void ShowKeyboard(string title, string initial, Action<string> done)
    {
        if (!Typing) Keyboard(title, initial, null, _ => { }, done, null);
    }

    private Overlay Keyboard(string title, string initial, Hits? hits, Action<string> changed, Action<string> done, Action? submit)
    {
        const int most = 24;
        var query = initial;
        var field = Ui.Text("", 38, Skin.Text, FontWeight.Medium);
        var count = Ui.Text("", 20, Skin.Muted);
        Overlay? me = null;
        void Close() { CloseKeyboard(); Remove(me!); }
        void Finish() { Close(); if (query.Trim().Length > 0) done(query.Trim()); }
        void Update()
        {
            field.Text = query + "|";
            count.Text = T($"{query.Length} von {most}");
            changed(query);
        }
        void Type(string s) { if (query.Length < most) query = (query + s).TrimStart(); Update(); }
        // Namen beginnen mit einem Großbuchstaben, bei der Suche ist es egal
        void Letter(char c) => Type(hits is null && (query.Length == 0 || query[^1] == ' ') ? char.ToUpper(c).ToString() : c.ToString());
        void Delete() { if (query.Length > 0) query = query[..^1]; Update(); }

        var (w, h, gap) = Skin.Id switch { "xbox" => (78.0, 82.0, 8.0), "ps5" => (82.0, 74.0, 12.0), "ps4" => (92.0, 80.0, 0.0), "switch" => (124.0, 74.0, 10.0), _ => hits is null ? (112.0, 84.0, 6.0) : (112.0, 62.0, 6.0) };
        var keys = Ui.Column(gap);
        foreach (var line in English ? new[] { "1234567890", "qwertyuiop", "asdfghjkl'", "zxcvbnm-&:" } : ["1234567890", "qwertzuiop", "asdfghjklö", "yxcvbnmäüß"])
        {
            var row = Ui.Row(gap);
            foreach (var c in line) row.Children.Add(KeyCap(c.ToString().ToUpper(), null, w, h, () => Letter(c)));
            keys.Children.Add(row);
        }
        keys.Children.Add(Ui.Row(gap, KeyCap(T("Leerzeichen"), "space", 4 * w + 3 * gap, h, () => Type(" ")), KeyCap(T("Löschen"), "back", 3 * w + 2 * gap, h, Delete), KeyCap(T("Fertig"), "check", 3 * w + 2 * gap, h, submit ?? Finish, true)));
        var wide = 10 * w + 9 * gap;
        Update();
        _typed = s => { if (s == "\b") Delete(); else Type(s); };
        _submit = submit ?? Finish;
        me = Push(Skin.Id switch
        {
            "xbox" => TypeTiles(title, field, count, keys, wide, hits),
            "ps5" => TypeGlass(title, field, keys, wide, hits),
            "ps4" => TypeLines(title, field, count, keys, wide, hits),
            "switch" => TypeSheet(title, field, count, keys, wide, hits),
            _ => TypeWide(title, field, count, keys, wide, hits)
        }, Close, a =>
        {
            if (a != PadAction.Favorite) return false;
            Delete();
            return true;
        }, 0.62, (PadAction.Confirm, T("Eingeben")), (PadAction.Favorite, T("Löschen")), (PadAction.Back, T("Schließen")));
        return me;
    }

    private Control TypeHints() => OverlayHints((PadAction.Confirm, T("Eingeben")), (PadAction.Favorite, T("Löschen")), (PadAction.Back, T("Schließen")));

    private NavItem KeyCap(string label, string? icon, double w, double h, Action action, bool primary = false) => KeyCap(Skin, label, icon, w, h, action, primary);

    internal static NavItem KeyCap(Skin Skin, string label, string? icon, double w, double h, Action action, bool primary = false)
    {
        var item = new NavItem { Key = label, Group = "overlay", Confirm = action, Width = w, Height = h, BorderThickness = new Thickness(3) };
        item.Look = on =>
        {
            var fg = Skin.Text;
            item.BorderBrush = on ? Ui.Brush(Skin.Ring) : Brushes.Transparent;
            switch (Skin.Id)
            {
                case "xbox":
                    item.CornerRadius = new CornerRadius(5);
                    item.Background = on ? Ui.Brush(Skin.Accent) : Ui.Brush(Color.Parse(primary ? "#1D4A20" : icon is null ? "#2F3832" : "#232A25"));
                    break;
                case "ps5":
                    item.CornerRadius = new CornerRadius(h / 2);
                    item.Background = Ui.Brush(Colors.White, on ? 1 : primary ? 0.26 : 0.11);
                    if (on) fg = Skin.OnAccent;
                    break;
                case "ps4":
                    item.BorderThickness = new Thickness(on ? 2.5 : 0.75);
                    item.BorderBrush = Ui.Brush(Colors.White, on ? 1 : 0.28);
                    item.Background = on ? Ui.Brush(Color.Parse("#1565C0")) : Ui.Brush(Color.Parse("#0A2F6B"), primary ? 0.9 : 0.45);
                    break;
                case "switch":
                    item.CornerRadius = new CornerRadius(8);
                    item.Background = primary ? Ui.Brush(Skin.Accent) : Ui.Brush(icon is null || on ? Colors.White : Color.Parse("#D3D7DA"));
                    item.BoxShadow = BoxShadows.Parse("0 3 0 0 #A9AFB4");
                    fg = primary ? Colors.White : on ? Skin.Accent : Skin.Text;
                    break;
                default:
                    item.Framed = false;
                    item.Background = Ui.Brush(on ? Blick.Bone : Blick.Coal);
                    fg = on ? Blick.Ink : Blick.Bone;
                    break;
            }
            var size = icon is null ? 29 : 22;
            var text = Ui.Text(label, size, fg, Skin.Id is "ps4" ? FontWeight.Light : Skin.Id == "gameview" ? FontWeight.Normal : FontWeight.Medium);
            if (Skin.Id == "gameview") text.FontFamily = on ? Blick.Wide : Blick.Body;
            item.Child = (icon is null ? (Control)text : Ui.Row(14, Ui.Icon(icon, 26, fg), text)).At(HorizontalAlignment.Center, VerticalAlignment.Center);
        };
        item.Look(false);
        return item;
    }

    /// <summary>Xbox: Tafel links, die Treffer als große Kacheln daneben.</summary>
    private Control TypeTiles(string title, TextBlock field, TextBlock count, StackPanel keys, double wide, Hits? hits)
    {
        var box = new Border
        {
            Width = wide, Height = 92, Background = Ui.Brush(Colors.Black, 0.45), BorderBrush = Ui.Brush(Color.Parse("#3DDC50")), BorderThickness = new Thickness(0, 0, 0, 4), CornerRadius = new CornerRadius(6, 6, 0, 0), Padding = new Thickness(26, 0),
            Child = new Panel { Children = { field.At(HorizontalAlignment.Left, VerticalAlignment.Center), count.At(HorizontalAlignment.Right, VerticalAlignment.Center) } }
        };
        var left = new Border
        {
            HorizontalAlignment = HorizontalAlignment.Left, Width = wide + 100, Background = Decor.Fade(Color.Parse("#FF1D231F"), Color.Parse("#FF121613")), BorderBrush = Ui.Brush(Skin.Accent), BorderThickness = new Thickness(0, 0, 5, 0), BoxShadow = BoxShadows.Parse("0 0 80 0 #A0000000"),
            Child = Ui.Column(26, Ui.Row(18, Ui.Icon(hits is null ? "check" : "search", 42, Skin.Text), Ui.Text(title, 42, Skin.Text, Skin.TitleWeight)), box, keys).At(HorizontalAlignment.Center, VerticalAlignment.Center)
        };
        var root = new Panel { Children = { left } };
        if (hits is null) return root;
        root.Children.Add(TypeHints());
        root.Background = Ui.Brush(Color.Parse("#0C0F0D"), 0.94);
        root.Children.Insert(0, new Ambient(Skin));
        root.Children.Insert(2, hits.At(HorizontalAlignment.Left, VerticalAlignment.Center, new Thickness(wide + 160, 0, 0, 40)));
        return root;
    }

    /// <summary>PS5: Glastasten, darüber schweben die Treffer.</summary>
    private Control TypeGlass(string title, TextBlock field, StackPanel keys, double wide, Hits? hits)
    {
        field.HorizontalAlignment = HorizontalAlignment.Center;
        var name = Ui.Text(title, 26, Skin.Muted);
        name.HorizontalAlignment = HorizontalAlignment.Center;
        var pill = new Border { Height = 84, CornerRadius = new CornerRadius(42), Background = Ui.Brush(Colors.White, 0.10), BorderBrush = Ui.Brush(Colors.White, 0.35), BorderThickness = new Thickness(1.5), Child = field };
        field.VerticalAlignment = VerticalAlignment.Center;
        var glass = new Border
        {
            Width = wide + 84, CornerRadius = new CornerRadius(46), Padding = new Thickness(42, 34), Background = Decor.Fade(Color.Parse("#F02E3548"), Color.Parse("#F0171B28"), 0.5), BorderBrush = Ui.Brush(Colors.White, 0.16), BorderThickness = new Thickness(1.5), BoxShadow = BoxShadows.Parse("0 30 120 0 #C0000000"),
            Child = Ui.Column(22, name, pill, keys)
        };
        // Die Tasten stehen im Baum vorn, damit die Auswahl dort beginnt
        var column = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto"), RowSpacing = 34, Children = { glass } };
        if (hits is not null)
        {
            Grid.SetRow(glass, 1);
            column.Children.Add(new Panel { Children = { hits.At(HorizontalAlignment.Center, VerticalAlignment.Bottom) }, Height = 290 });
        }
        glass.HorizontalAlignment = HorizontalAlignment.Center;
        var root = new Panel { Background = hits is null ? null : Decor.Fade(Color.Parse("#B005060A"), Color.Parse("#FF05060A")), Children = { column.At(HorizontalAlignment.Center, hits is null ? VerticalAlignment.Center : VerticalAlignment.Bottom, new Thickness(0, 0, 0, hits is null ? 0 : 84)) } };
        // Ist die Seite dahinter noch zu sehen, stehen ihre Hinweise schon da
        if (hits is not null) root.Children.Add(TypeHints());
        return root;
    }

    /// <summary>PS4: Linien und Flächen auf den Wellen.</summary>
    private Control TypeLines(string title, TextBlock field, TextBlock count, StackPanel keys, double wide, Hits? hits)
    {
        (field.FontSize, field.FontWeight) = (52, FontWeight.Light);
        var line = new Border { Width = wide, Height = 90, BorderBrush = Ui.Brush(Colors.White, 0.85), BorderThickness = new Thickness(0, 0, 0, 2), Child = new Panel { Children = { field.At(HorizontalAlignment.Left, VerticalAlignment.Center), count.At(HorizontalAlignment.Right, VerticalAlignment.Bottom, new Thickness(0, 0, 0, 14)) } } };
        var left = Ui.Column(30, Ui.Row(22, Ui.Icon(hits is null ? "check" : "search", 44, Skin.Text), Ui.Text(title, 44, Skin.Text, Skin.TitleWeight)), line, keys);
        var root = new Panel { Background = Decor.Fade(Skin.BgTop, Skin.BgBottom), Children = { new Ambient(Skin), left.At(hits is null ? HorizontalAlignment.Center : HorizontalAlignment.Left, VerticalAlignment.Center, new Thickness(hits is null ? 0 : 100, 0, 0, 30)), TypeHints() } };
        if (hits is not null)
            root.Children.Insert(2, new Border { Width = 760, HorizontalAlignment = HorizontalAlignment.Right, Background = Ui.Brush(Color.Parse("#062554"), 0.72), BorderBrush = Ui.Brush(Colors.White, 0.5), BorderThickness = new Thickness(1.5, 0, 0, 0), Child = hits.At(HorizontalAlignment.Stretch, VerticalAlignment.Center) });
        return root;
    }

    /// <summary>Switch: weiße Tasten auf einem Blatt, das von unten hereinfährt.</summary>
    private Control TypeSheet(string title, TextBlock field, TextBlock count, StackPanel keys, double wide, Hits? hits)
    {
        var bar = new Border { Width = wide, Height = 84, Background = Brushes.White, CornerRadius = new CornerRadius(8), BorderBrush = Ui.Brush(Skin.Accent), BorderThickness = new Thickness(3), Padding = new Thickness(26, 0), Child = new Panel { Children = { field.At(HorizontalAlignment.Left, VerticalAlignment.Center), count.At(HorizontalAlignment.Right, VerticalAlignment.Center) } } };
        var sheet = new Border { VerticalAlignment = VerticalAlignment.Bottom, Height = 640, Background = Ui.Brush(Color.Parse("#E3E6E8")), BorderBrush = Ui.Brush(Colors.Black, 0.12), BorderThickness = new Thickness(0, 2, 0, 0), Child = Ui.Column(24, bar, keys).At(HorizontalAlignment.Center, VerticalAlignment.Top, new Thickness(0, 34, 0, 0)) };
        var name = Ui.Row(18, new Border { Width = 64, Height = 64, CornerRadius = new CornerRadius(32), Background = Ui.Brush(Color.Parse("#2C53E8")), Child = Ui.Icon(hits is null ? "check" : "search", 34, Colors.White) }, Ui.Text(title, 36, Skin.Text, FontWeight.SemiBold));
        var root = new Panel { Background = Ui.Brush(Color.Parse("#F7F7F7")), Children = { new Ambient(Skin), sheet, TypeHints() } };
        if (hits is null) { root.Children.Insert(1, Ui.Column(26, Avatar(170).With(c => c.HorizontalAlignment = HorizontalAlignment.Center), name).At(HorizontalAlignment.Center, VerticalAlignment.Top, new Thickness(0, 70, 0, 0))); return root; }
        root.Children.Insert(1, name.At(HorizontalAlignment.Left, VerticalAlignment.Top, new Thickness((1920 - wide) / 2, 40, 0, 0)));
        root.Children.Insert(3, hits.At(HorizontalAlignment.Center, VerticalAlignment.Top, new Thickness(0, 130, 0, 0)));
        return root;
    }

    /// <summary>Die Treffer der Suche. Ohne Eingabe stehen dort die zuletzt gespielten Spiele.</summary>
    private sealed class Hits : StackPanel
    {
        private readonly Skin _skin;
        private readonly MainView _view;
        private readonly Action<Game> _go;
        private readonly TextBlock _head;
        private Panel _list;
        public NavItem? First => _list.Children.OfType<NavItem>().FirstOrDefault();
        /// <summary>Wie viele Treffer es gibt. Steht im Gameview-Skin oben neben dem Titel.</summary>
        public TextBlock Head => _head;

        public Hits(Skin skin, MainView view, Action<Game> go)
        {
            (_skin, _view, _go) = (skin, view, go);
            _head = Ui.Text("", skin.Id == "ps4" ? 27 : 25, skin.Id == "xbox" ? skin.Text : skin.Muted, skin.Id == "ps4" ? FontWeight.Light : FontWeight.SemiBold);
            _list = skin.Id switch
            {
                "xbox" => new WrapPanel { ItemSpacing = 14, LineSpacing = 14, Width = 3 * 252 + 28 },
                "ps5" => Ui.Row(18),
                "ps4" => Ui.Column(0),
                "switch" => Ui.Row(16),
                _ => Ui.Column(14)
            };
            Spacing = skin.Id == "ps4" ? 14 : 18;
            if (skin.Id == "ps4") _head.Margin = new Thickness(40, 0, 0, 0);
            if (skin.Id == "ps5") _head.HorizontalAlignment = HorizontalAlignment.Center;
            // Die Zeile ist für die Hinweise bei Switch schon belegt
            _head.IsVisible = skin.Id != "switch";
            if (skin.Id != "gameview") Children.Add(_head);
            Children.Add(_list);
        }

        public void Show(string query)
        {
            var hits = (query.Length == 0
                ? _view.Model.Visible.OrderByDescending(g => g.LastPlayed ?? DateTime.MinValue)
                : _view.Model.Visible.Concat(_view.Model.NotInstalled).Where(g => g.Title.Contains(query, StringComparison.CurrentCultureIgnoreCase))
                    .OrderBy(g => !g.Installed).ThenBy(g => !g.Title.StartsWith(query, StringComparison.CurrentCultureIgnoreCase)).ThenBy(g => g.Title)).Take(_skin.Id switch { "xbox" => 9, "gameview" => 11, _ => 6 }).ToList();
            _head.Text = query.Length == 0 ? T("Zuletzt gespielt") : hits.Count == 0 ? T("Keine Treffer") : hits.Count == 1 ? T("1 Treffer") : T($"{hits.Count} Treffer");
            if (_skin.Id == "gameview") { Children[0] = _list = Row(hits); return; }
            _list.Children.Clear();
            _list.Children.AddRange(hits.Select(One));
        }

        /// <summary>Gameview: Die Treffer sind Spalten, der erste steht schon offen.</summary>
        private Slats Row(List<Game> games)
        {
            const double open = 700, height = 330;
            var row = new Slats(1920, height, open, 230);
            foreach (var g in games)
                row.Add(new NavItem { Key = g.Title, Group = "overlay", Confirm = () => _go(g) },
                    new Border { Background = Decor.Fade(Color.Parse("#00000000"), Color.Parse("#B0000000")), Child = Ui.Text(g.Title, 23, Blick.Bone).With(t => (t.FontFamily, t.TextWrapping, t.MaxLines) = (Blick.Width(1), TextWrapping.Wrap, 3)).At(HorizontalAlignment.Left, VerticalAlignment.Bottom, new Thickness(14, 0, 10, 14)) },
                    _ => new Panel { Background = Decor.Fade(Color.Parse("#00000000"), Color.Parse("#C8000000")), Children = { Ui.Column(0, Low(Blick.Title(g.Title, 58, open - 60)), Low(Ui.Text(g.Installed ? $"{g.From}       {Ui.PlayTime(g.PlaySeconds)}" : T($"{g.From}       Nicht installiert"), 23, Blick.Bone))).At(HorizontalAlignment.Left, VerticalAlignment.Bottom, new Thickness(28, 0, 0, 20)) } }, pane: new Pane(g));
            return row.Begin();
        }

        private NavItem One(Game g, int index)
        {
            switch (_skin.Id)
            {
                case "xbox": return Tile(g, 252);
                case "ps5": return Tile(g, 226);
                case "switch": return Tile(g, 250);
                case "ps4":
                {
                    var item = Row(g, 760, 118, 84, _skin.Text, _skin.Text);
                    (item.BorderThickness, item.Padding) = (new Thickness(0, 0, 0, 1.5), new Thickness(40, 0));
                    item.Look = on => { item.Background = on ? Decor.Fade(Color.Parse("#D0156FC4"), Color.Parse("#40156FC4"), 1, 0) : Brushes.Transparent; item.BorderBrush = Ui.Brush(Colors.White, on ? 0.9 : 0.16); };
                    item.Look(false);
                    return item;
                }
                default: return Tile(g, 226);
            }
        }

        private NavItem Tile(Game g, double size)
        {
            var tile = new GameTile(_skin, g, size, size, true) { Key = g.Title, Group = "overlay", Confirm = () => _go(g) };
            tile.Art!.Show(true);
            return tile;
        }

        private NavItem Row(Game g, double w, double h, double art, Color text, Color muted)
        {
            var picture = new GameArt(g, art, art, 200) { Named = false };
            picture.Show(true);
            var words = Ui.Column(2, Ui.Text(g.Title, 26, text, _skin.Id == "ps4" ? FontWeight.Light : FontWeight.Bold, w - art - 110), Ui.Text(g.Installed ? $"{g.From}   ·   {Ui.PlayTime(g.PlaySeconds)}" : T($"{g.From}   ·   Nicht installiert"), 20, muted, maxWidth: w - art - 110));
            foreach (var line in words.Children) line.HorizontalAlignment = HorizontalAlignment.Left;
            words.VerticalAlignment = VerticalAlignment.Center;
            return new NavItem { Key = g.Title, Group = "overlay", Confirm = () => _go(g), Width = w, Height = h, Child = Ui.Row(24, new Border { Width = art, Height = art, ClipToBounds = true, CornerRadius = new CornerRadius(_skin.Id == "ps4" ? 0 : 4), Child = picture, VerticalAlignment = VerticalAlignment.Center }, words) };
        }
    }
}
