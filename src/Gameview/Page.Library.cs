using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Gameview.Core;

namespace Gameview;

public sealed class LibraryPage(MainView view) : Page(view)
{
    private const string Absent = "Nicht installiert";
    private const string FolderKey = "Ordner: "; // unterscheidet Ordner von Launchern mit demselben Namen
    private string _filter = "Alle";
    private bool _byTitle = true;
    private List<GameTile> _tiles = [];
    private TextBlock _title = new(), _info = new();
    private int _columns = 6;
    private double _pitch = 1;

    private List<string> Filters()
    {
        var list = new List<string> { "Alle" };
        if (Model.Visible.Any(g => g.Favorite)) list.Add("Favoriten");
        list.AddRange(Model.Config.Folders.Select(f => FolderKey + f.Name));
        list.AddRange(Model.Visible.Select(g => g.Store).Distinct().Order());
        if (Model.NotInstalled.Count > 0) list.Add(Absent);
        if (Model.Games.Any(g => g.Hidden)) list.Add("Ausgeblendet");
        return list;
    }

    public override Control Build()
    {
        if (Model.Games.Count == 0 && Model.NotInstalled.Count == 0) return Empty(T("Deine Bibliothek ist leer"), T("Installiere ein Spiel in einem deiner Launcher oder füge eine .exe selbst hinzu."));
        var filters = Filters();
        if (!filters.Contains(_filter)) _filter = "Alle";

        var chips = filters.Select(f => Chip(Name(f), f == _filter, () => { _filter = f; View.Rebuild("f:" + f); }, f, f.StartsWith(FolderKey) ? "folder" : f == Absent ? "download" : null, Of(f).Count())).ToList();
        var folder = _filter.StartsWith(FolderKey) ? Model.Folder(_filter[FolderKey.Length..]) : null;
        var tools = Ui.Row(10, Chip(_byTitle ? T("A bis Z") : T("Zuletzt gespielt"), false, () => { _byTitle = !_byTitle; View.Rebuild("f:sort"); }, "sort", tool: true));
        if (folder is not null)
            tools.Children.Insert(0, Chip(T("Ordner bearbeiten"), false, () => View.EditFolder(folder, name => { _filter = name is null ? "Alle" : FolderKey + name; View.Rebuild(null); }), "folder-edit", tool: true));
        tools.VerticalAlignment = VerticalAlignment.Top;

        var games = _byTitle ? Of(_filter).OrderBy(g => g.Title, StringComparer.CurrentCultureIgnoreCase) : Of(_filter).OrderByDescending(g => g.LastPlayed ?? DateTime.MinValue);
        (_columns, var w, var h, var gap) = Skin.Id switch { "xbox" => (6, 214.0, 214.0, 12.0), "ps5" => (6, 270.0, 270.0, 18.0), "ps4" => (7, 240.0, 240.0, 6.0), "switch" => (5, 316.0, 316.0, 20.0), _ => (7, 212.0, 318.0, 36.0) };
        _pitch = h + gap;
        _title = Ui.Text(" ", 26, Skin.Text, FontWeight.SemiBold, 900);
        _info = Ui.Text(" ", 24, Skin.Muted);
        _wall = null;
        _tiles = Skin.Id == "gameview" ? [] : games.Select(g => new GameTile(Skin, g, w, h, true, later: true)
        {
            Key = g.Id, Confirm = () => View.Launch(g), LeftKey = Skin.Id == "xbox" ? "f:" + _filter : null,
            OnFocus = () => { (_title.Text, _info.Text) = (g.Title, $"{g.From}   ·   {(g.Installed ? Ui.PlayTime(g.PlaySeconds) : View.InstallState(g))}"); View.Music?.Want(g); }
        }).ToList();
        (_title.Text, _info.Text) = (Name(_filter), _tiles.Count == 0 ? T("Keine Treffer") : _tiles.Count == 1 ? T("1 Spiel") : T($"{_tiles.Count} Spiele"));

        if (Skin.Id == "gameview") return Slits(chips, tools, [.. games]);
        Control grid;
        {
            var wrap = new WrapPanel { ItemSpacing = gap, LineSpacing = gap, Width = _columns * (w + gap) - gap, HorizontalAlignment = HorizontalAlignment.Left };
            wrap.Children.AddRange(_tiles);
            grid = wrap;
        }
        var scroll = Scroll(grid);
        scroll.PropertyChanged += (_, e) => { if (e.Property == ScrollViewer.OffsetProperty || e.Property == ScrollViewer.ViewportProperty) LoadVisible(scroll); };
        return Skin.Id switch
        {
            "xbox" => Rail(chips, tools, grid, scroll),
            "ps5" => Tabs(chips, tools, grid, scroll),
            "ps4" => Ribbon(chips, tools, grid, scroll),
            _ => Pills(chips, tools, grid, scroll)
        };
    }

    private static string Name(string filter) => filter.StartsWith(FolderKey) ? filter[FolderKey.Length..] : T(filter);

    private IEnumerable<Game> Of(string filter)
    {
        if (filter == Absent) return Model.NotInstalled;
        var folder = filter.StartsWith(FolderKey) ? Model.Folder(filter[FolderKey.Length..]) : null;
        return Model.Games.Where(g => filter == "Ausgeblendet" ? g.Hidden : !g.Hidden)
            .Where(g => filter is "Alle" or "Ausgeblendet" || (folder is not null ? folder.Games.Contains(g.Id) : filter == "Favoriten" ? g.Favorite : g.Store == filter));
    }

    private static Grid Stack(string rows, params Control[] parts)
    {
        var grid = new Grid { RowDefinitions = new RowDefinitions(rows), ClipToBounds = true };
        foreach (var (i, part) in parts.Index()) { Grid.SetRow(part, i); grid.Children.Add(part); }
        return grid;
    }

    private static Panel Ends(Control left, Control right) => new() { Children = { left.At(HorizontalAlignment.Left, VerticalAlignment.Center), right.At(HorizontalAlignment.Right, VerticalAlignment.Center) } };

    /// <summary>Xbox: Filter als Spalte links, daneben quadratische Kacheln.</summary>
    private Control Rail(List<NavItem> chips, StackPanel tools, Control grid, ScrollViewer scroll)
    {
        var rail = Ui.Column(6);
        rail.Children.AddRange(chips);
        rail.Margin = new Thickness(4, 4, 4, 40);
        var left = Scroll(rail);
        grid.Margin = new Thickness(4, 10, 0, 60);
        var head = Ends(Ui.Row(20, _title, _info), tools);
        head.Margin = new Thickness(8, 0, 0, 12);
        _title.FontSize = 32;
        var right = Stack("Auto,*", head, scroll);
        Grid.SetColumn(right, 1);
        return new Grid { ColumnDefinitions = new ColumnDefinitions("330,*"), ColumnSpacing = 36, Margin = new Thickness(96, 14, 96, 0), ClipToBounds = true, Children = { left, right } };
    }

    /// <summary>PS5: Reiter aus Text über großen runden Kacheln.</summary>
    private Control Tabs(List<NavItem> chips, StackPanel tools, Control grid, ScrollViewer scroll)
    {
        var tabs = new WrapPanel { ItemSpacing = 2, LineSpacing = 4 };
        tabs.Children.AddRange(chips);
        tabs.Margin = new Thickness(90, 18, 90, 0);
        (_title.FontSize, _title.FontWeight) = (46, Skin.TitleWeight);
        var head = Ends(Ui.Row(26, _title, _info), tools);
        head.Margin = new Thickness(108, 6, 100, 0);
        grid.Margin = new Thickness(100, 26, 0, 60);
        return Stack("Auto,Auto,*", head, tabs, scroll);
    }

    /// <summary>PS4: Filter als Band in der Mitte, dichte Kacheln, unten die Zeile zum Spiel.</summary>
    private Control Ribbon(List<NavItem> chips, StackPanel tools, Control grid, ScrollViewer scroll)
    {
        var row = new WrapPanel { ItemSpacing = 4, HorizontalAlignment = HorizontalAlignment.Left };
        row.Children.AddRange(chips);
        Grid.SetColumn(tools, 1);
        var band = new Border { BorderBrush = Ui.Brush(Colors.White, 0.35), BorderThickness = new Thickness(0, 0, 0, 1.5), Padding = new Thickness(88, 4, 100, 10), Child = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Children = { row, tools } } };
        grid.Margin = new Thickness(100, 20, 0, 40);
        (_title.FontSize, _title.FontWeight) = (32, FontWeight.Light);
        var foot = new Border { Height = 78, Margin = new Thickness(0, 4, 0, 0), Background = Ui.Brush(Color.Parse("#0A2F6B"), 0.7), BorderBrush = Ui.Brush(Colors.White, 0.35), BorderThickness = new Thickness(0, 1.5), Child = Ends(_title, _info), Padding = new Thickness(104, 0) };
        return Stack("Auto,*,Auto", band, scroll, foot);
    }

    /// <summary>Switch: weiße Knöpfe, große Kacheln, der Name steht in Blau darüber.</summary>
    private Control Pills(List<NavItem> chips, StackPanel tools, Control grid, ScrollViewer scroll)
    {
        var row = new WrapPanel { ItemSpacing = 12, LineSpacing = 10 };
        row.Children.AddRange(chips);
        Grid.SetColumn(tools, 1);
        var head = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 30, Margin = new Thickness(120, 16, 120, 0), Children = { row, tools } };
        (_title.FontSize, _title.Foreground) = (30, Ui.Brush(Skin.Accent));
        var line = Ui.Row(22, _title, _info);
        line.Margin = new Thickness(126, 14, 0, 6);
        grid.Margin = new Thickness(120, 10, 0, 40);
        return Stack("Auto,Auto,*", head, line, scroll);
    }

    private Wall? _wall;

    /// <summary>Gameview: Die Filter sind eine Zeile aus Wörtern, darunter steht groß das gewählte Spiel über einer Wand aus Bildern.</summary>
    private Control Slits(List<NavItem> chips, StackPanel tools, List<Game> games)
    {
        var words = Ui.Row(0);
        words.Children.AddRange(chips);
        foreach (var c in chips.Concat(tools.Children.OfType<NavItem>())) c.Framed = false;
        tools.VerticalAlignment = VerticalAlignment.Center;
        // Passen nicht alle Filter in eine Zeile, rückt die Zeile zum gewählten
        var line = new Border { ClipToBounds = true, Child = words, Margin = new Thickness(-16, 0, 30, 0) };
        line.LayoutUpdated += (_, _) =>
        {
            var chosen = chips.FirstOrDefault(c => c.Focused) ?? chips.First(c => c.Key == "f:" + _filter);
            var room = line.Bounds.Width;
            var shift = Math.Clamp(chosen.Bounds.Center.X - room / 2, 0, Math.Max(0, chips[^1].Bounds.Right - room));
            if (words.RenderTransform is not TranslateTransform t) words.RenderTransform = new TranslateTransform(-shift, 0);
            else if (Math.Abs(t.X + shift) > 0.5) t.X = -shift;
            // Angeschnittene Wörter bleiben weg
            foreach (var c in chips) c.Opacity = c.Bounds.X < shift - 1 || c.Bounds.Right > shift + room + 1 ? 0 : 1;
        };
        Grid.SetColumn(tools, 1);
        var head = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(Blick.Edge, 10, Blick.Edge - 16, 0), Children = { line, tools } };
        var title = new ContentControl();
        _info = Ui.Text(" ", 26, Decor.Alpha(Blick.Bone, 0.86));
        void Name(string text, string info) => (title.Content, _info.Text) = (Blick.Title(text, 76, 1250), info);
        var name = new Panel { Height = 104, Margin = new Thickness(Blick.Edge - 4, 0, Blick.Edge, 6), Children = { title.At(HorizontalAlignment.Left, VerticalAlignment.Center), _info.At(HorizontalAlignment.Right, VerticalAlignment.Bottom, new Thickness(0, 0, 0, 22)) } };
        Name(LibraryPage.Name(_filter), games.Count == 0 ? T("Keine Treffer") : games.Count == 1 ? T("1 Spiel") : T($"{games.Count} Spiele"));
        var wall = _wall = new Wall(games.Count);
        foreach (var g in games)
            wall.Add(g, new NavItem { Key = g.Id, Tag = g, Confirm = () => View.Launch(g), OnFocus = () => { Name(g.Title, string.Join("      ", g.From, g.Installed ? Ui.PlayTime(g.PlaySeconds) : View.InstallState(g))); View.Music?.Want(g); View.Backdrop.Show(g); } });
        var scroll = wall.In(Scroll(wall), View.Arriving);
        return Stack("Auto,Auto,*", head, name, scroll);
    }

    protected override Game? FocusedGame => View.Nav.Current?.Tag as Game ?? base.FocusedGame;

    private void LoadVisible(ScrollViewer scroll)
    {
        for (var i = 0; i < _tiles.Count; i++)
        {
            var y = i / _columns * _pitch;
            _tiles[i].Art!.Show(y > scroll.Offset.Y - 700 && y < scroll.Offset.Y + scroll.Viewport.Height + 700);
        }
    }

    private NavItem Chip(string label, bool active, Action confirm, string? key = null, string? icon = null, int count = 0, bool tool = false)
    {
        var item = new NavItem { Key = "f:" + (key ?? label), Group = tool ? "tools" : "filter", RightGroup = Skin.Id == "xbox" && !tool ? "page" : null, Confirm = confirm, Padding = new Thickness(20, 9), BorderThickness = new Thickness(3) };
        item.Look = on =>
        {
            var fg = Skin.Text;
            item.BorderBrush = on ? Ui.Brush(Skin.Ring) : Brushes.Transparent;
            TextBlock Words(double size, FontWeight weight) => Ui.Text(label, size, fg, weight, 260);
            Control With(TextBlock text) => icon is null ? text : Ui.Row(10, Ui.Icon(icon, 20, fg), text);
            switch (Skin.Id)
            {
                case "xbox" when !tool:
                    (item.CornerRadius, item.Height, item.Padding) = (new CornerRadius(5), 60, new Thickness(0, 0, 18, 0));
                    item.Background = on ? Ui.Brush(Skin.Accent) : active ? Ui.Brush(Colors.White, 0.10) : Brushes.Transparent;
                    item.Child = new Panel
                    {
                        Children =
                        {
                            Ui.Row(15, new Border { Width = 5, Height = 32, Background = Ui.Brush(active ? Color.Parse("#3DDC50") : Colors.Transparent) }, With(Words(24, active ? FontWeight.SemiBold : FontWeight.Normal))).At(HorizontalAlignment.Left, VerticalAlignment.Center),
                            Ui.Text(count.ToString(), 21, on ? Skin.Text : Skin.Muted).At(HorizontalAlignment.Right, VerticalAlignment.Center)
                        }
                    };
                    break;
                case "ps5" when !tool:
                    if (!active && !on) fg = Skin.Muted;
                    (item.CornerRadius, item.Padding) = (new CornerRadius(26), new Thickness(15, 8));
                    item.Background = on ? Ui.Brush(Colors.White, 0.14) : Brushes.Transparent;
                    item.Child = Ui.Column(5, With(Words(23, active ? FontWeight.SemiBold : FontWeight.Normal)), new Border { Height = 3, CornerRadius = new CornerRadius(2), Background = active ? Brushes.White : Brushes.Transparent });
                    break;
                case "ps4" when !tool:
                    item.Padding = new Thickness(11, 4);
                    item.Background = on ? Decor.Fade(Color.Parse("#001E88E5"), Color.Parse("#C01E88E5")) : Brushes.Transparent;
                    item.Child = With(Words(active ? 30 : 22, FontWeight.Light));
                    item.Child.Opacity = active || on ? 1 : 0.65;
                    item.Child.VerticalAlignment = VerticalAlignment.Center;
                    item.Height = 58;
                    break;
                case "switch":
                    fg = active ? Colors.White : on ? Skin.Accent : Skin.Text;
                    (item.CornerRadius, item.Padding) = (new CornerRadius(26), new Thickness(24, 9));
                    item.Background = active ? Ui.Brush(Skin.Accent) : Brushes.White;
                    item.BoxShadow = BoxShadows.Parse("0 3 8 0 #20000000");
                    item.Child = With(Words(22, FontWeight.Medium));
                    break;
                case "gameview":
                    fg = on ? Blick.Ink : active ? Blick.Bone : Blick.Ash;
                    (item.CornerRadius, item.BorderThickness, item.Height, item.Padding) = (default, default, 50, new Thickness(16, 0));
                    item.Background = on ? Ui.Brush(Blick.Bone) : Brushes.Transparent;
                    var words = Ui.Row(9, Blick.Word(label, 23, active || on, fg, 260));
                    if (icon is not null) words.Children.Insert(0, Ui.Icon(icon, 20, fg));
                    if (count > 0) words.Children.Add(Ui.Text(count.ToString(), 17, fg).With(t => t.Margin = new Thickness(0, 0, 0, 9)));
                    item.Child = words;
                    break;
                default:
                    item.CornerRadius = new CornerRadius(Math.Min(Skin.Radius, 22));
                    item.Background = on && Skin.Id == "xbox" ? Ui.Brush(Skin.Accent) : Ui.Brush(Skin.Panel);
                    item.Child = With(Words(21, FontWeight.Medium));
                    break;
            }
        };
        item.Look(false);
        return item;
    }

    public override string? FirstKey => _wall?.Children.OfType<NavItem>().FirstOrDefault()?.Key ?? _tiles.FirstOrDefault()?.Key ?? "f:Alle";

    public override bool Handle(PadAction action)
    {
        if (action is PadAction.PrevFilter or PadAction.NextFilter && Model.Games.Count > 0)
        {
            var filters = Filters();
            _filter = filters[(filters.IndexOf(_filter) + (action == PadAction.NextFilter ? 1 : filters.Count - 1)) % filters.Count];
            View.Rebuild(null);
            return true;
        }
        return HandleGame(action, FocusedGame);
    }

    public override IEnumerable<(PadAction, string)> Hints() =>
        _filter == Absent
            ? [(PadAction.Confirm, T("Installieren")), (PadAction.Menu, T("Mehr")), (PadAction.PrevFilter, ""), (PadAction.NextFilter, T("Filter")), (PadAction.Search, T("Suche"))]
            : [(PadAction.Confirm, T("Starten")), (PadAction.Favorite, T("Favorit")), (PadAction.Menu, T("Mehr")), (PadAction.PrevFilter, ""), (PadAction.NextFilter, T("Filter")), (PadAction.Search, T("Suche"))];
}
