using Avalonia;
using Avalonia.Animation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Gameview.Core;
using Gameview.Core.Host;

namespace Gameview;

public sealed class SettingsPage(MainView view) : Page(view)
{
    private int _active;
    private readonly List<NavItem> _tabs = [];
    private ContentControl _content = new();
    private TextBlock _name = new();

    public override Control Build()
    {
        _active = Math.Min(View.SettingsCategory, Categories.Length - 1);
        _content = new ContentControl { HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch };
        _name = Ui.Text("", Skin.Id == "ps4" ? 46 : 40, Skin.Text, Skin.TitleWeight);
        _name.HorizontalAlignment = HorizontalAlignment.Left;
        _tabs.Clear();
        for (var i = 0; i < Categories.Length; i++) _tabs.Add(Tab(i));
        Fill();
        return Skin.Id switch { "xbox" => Rail(), "ps5" => Glass(), "ps4" => Slab(), "switch" => Split(), _ => Books() };
    }

    private void Show(int category)
    {
        if (_active == category) return;
        _active = View.SettingsCategory = category;
        foreach (var t in _tabs) t.Look!(t.Focused);
        Fill();
    }

    private void Fill()
    {
        _name.Text = Categories[_active].Name;
        if (_active == 6) View.CheckWifi();
        var all = Rows(_active);
        var cards = new WrapPanel { ItemSpacing = 14, LineSpacing = 14, Margin = new Thickness(0, 0, 0, 14) };
        cards.Children.AddRange(all.Where(IsCard));
        var rows = all.Where(r => !IsCard(r)).ToList();
        Panel list;
        switch (Skin.Id)
        {
            case "xbox":
                list = new WrapPanel { ItemSpacing = 14, LineSpacing = 14 };
                foreach (var r in rows) (r.Width, r.Height) = (650, 168);
                break;
            case "gameview":
                list = new WrapPanel { ItemSpacing = 16, LineSpacing = 14 };
                foreach (var r in rows) (r.Width, r.MinHeight) = (846, 96);
                break;
            default:
                list = Ui.Column(4);
                break;
        }
        list.Children.AddRange(rows);
        // Von den Einstellungen geht es seitlich zurück; bei Gameview stehen die Kategorien darüber
        if (Skin.Id != "gameview") foreach (var item in all.OfType<NavItem>()) item.LeftKey = "cat:" + _active;
        var column = cards.Children.Count > 0 ? Ui.Column(0, cards, list) : list;
        column.Margin = Skin.Id == "ps5" ? new Thickness(28, 24, 28, 40) : new Thickness(4, 6, 4, 50);
        _content.Content = Scroll(column);
    }

    private static bool IsCard(Control c) => c is NavItem item && item.Key.StartsWith("skin:");

    private static Grid Beside(string columns, double gap, Thickness margin, Control left, Control right)
    {
        Grid.SetColumn(right, 1);
        return new Grid { ColumnDefinitions = new ColumnDefinitions(columns), ColumnSpacing = gap, Margin = margin, ClipToBounds = true, Children = { left, right } };
    }

    private static Grid Over(Control top, Control below)
    {
        Grid.SetRow(below, 1);
        return new Grid { RowDefinitions = new RowDefinitions("Auto,*"), Children = { top, below } };
    }

    private StackPanel TabList(double gap)
    {
        var side = Ui.Column(gap);
        side.Children.AddRange(_tabs);
        return side;
    }

    /// <summary>Xbox: Kategorien links, rechts ein Raster aus Kacheln.</summary>
    private Control Rail()
    {
        _name.Margin = new Thickness(6, 0, 0, 12);
        return Beside("340,*", 42, new Thickness(96, 14, 96, 0), TabList(6), Over(_name, _content));
    }

    /// <summary>PS5: links nur Text, rechts eine große Scheibe aus Glas.</summary>
    private Control Glass()
    {
        var title = Ui.Text("Einstellungen", 50, Skin.Text, Skin.TitleWeight);
        title.Margin = new Thickness(18, 0, 0, 26);
        return Beside("400,*", 50, new Thickness(92, 10, 100, 16), Over(title, TabList(6)),
            new Border { CornerRadius = new CornerRadius(30), ClipToBounds = true, Background = Decor.Fade(Color.Parse("#D0262C3D"), Color.Parse("#D0141824"), 0.5), BorderBrush = Ui.Brush(Colors.White, 0.14), BorderThickness = new Thickness(1.5), Child = _content });
    }

    /// <summary>PS4: die Liste stößt an den linken Rand, rechts schiebt sich eine Tafel herein.</summary>
    private Control Slab()
    {
        _name.Margin = new Thickness(6, 22, 0, 16);
        return Beside("600,*", 0, new Thickness(0, 6, 0, 0), TabList(0),
            new Border { Background = Decor.Fade(Color.Parse("#B00A2F6B"), Color.Parse("#B0051C46")), BorderBrush = Ui.Brush(Colors.White, 0.5), BorderThickness = new Thickness(1.5, 1.5, 0, 1.5), Padding = new Thickness(50, 0, 96, 0), Child = Over(_name, _content) });
    }

    /// <summary>Switch: Kopfzeile mit Strich, zwei Spalten mit Trennlinie.</summary>
    private Control Split()
    {
        var head = new Border
        {
            BorderBrush = Ui.Brush(Skin.Text, 0.75), BorderThickness = new Thickness(0, 0, 0, 2), Margin = new Thickness(60, 14, 60, 0), Padding = new Thickness(44, 0, 0, 14),
            Child = Ui.Row(20, Ui.Icon("settings", 42, Skin.Text), Ui.Text("Systemeinstellungen", 36, Skin.Text, FontWeight.Medium))
        };
        var side = new Border { Background = Ui.Brush(Colors.Black, 0.035), BorderBrush = Ui.Brush(Colors.Black, 0.14), BorderThickness = new Thickness(0, 0, 2, 0), Padding = new Thickness(44, 20, 24, 0), Child = TabList(2) };
        _name.FontSize = 28;
        _name.Margin = new Thickness(8, 20, 0, 6);
        return Over(head, Beside("470,*", 54, new Thickness(60, 0, 120, 0), side, Over(_name, _content)));
    }

    /// <summary>Gameview: jede Kategorie ist ein Buch im Regal, das gewählte zeigt seinen Einband.</summary>
    private Control Books()
    {
        var row = Ui.Row(8);
        row.Children.AddRange(_tabs);
        row.Margin = new Thickness(26, 0, 0, 0);
        var words = Ui.Column(0, Ui.Text("Einstellungen", 44, Skin.Text, Skin.TitleWeight), Ui.Text("Zieh ein Buch heraus", 22, Skin.Muted)).At(HorizontalAlignment.Right, VerticalAlignment.Bottom, new Thickness(0, 0, 10, 24));
        foreach (var line in words.Children) line.HorizontalAlignment = HorizontalAlignment.Right;
        var shelf = Ui.Column(0, new Panel { Height = 222, Children = { row.At(HorizontalAlignment.Left, VerticalAlignment.Bottom, new Thickness(26, 0, 0, 0)), words } }, MainView.Plank(1720, 22));
        shelf.Margin = new Thickness(0, 0, 0, 24);
        var page = Over(shelf, _content);
        (page.Margin, page.ClipToBounds) = (new Thickness(98, 0, 98, 0), true);
        return page;
    }

    private List<Control> Rows(int category)
    {
        NavItem Row(string label, string text, Func<object> value, Action confirm) => Ui.Setting(Skin, label, text, value, confirm, "settings");

        Action Change(Action<Config> change, Action? after = null) => () => { Model.Store.Update(change); after?.Invoke(); };
        string[] glyphs = ["auto", "Xbox", "PlayStation", "PlayStation 4", "Switch", "Tastatur"];
        return category switch
        {
            0 => // Aussehen
            [
            .. Skin.All.Select(Card),
            Row("Skins erleben", "Jeder Skin als eigene Welt zum Anfassen. Geht auch jederzeit über die Menü-Taste.", () => "", View.ChooseSkin),
            Row("Größere Schrift", "Vergrößert vor allem die kleinen Texte. Gut vom Sofa aus.", () => Model.Config.LargeText, Change(c => c.LargeText ^= true, View.Restyle)),
            Row("Weniger Bewegung", "Ruhiger Hintergrund, keine Blitze, keine Startanimation und kein Ruhemodus.", () => Ui.Calm, Change(c => c.LessMotion = !Ui.Calm, View.Restyle)),
            Row("Startanimation", "", () => Model.Config.BootAnimation, Change(c => c.BootAnimation ^= true)),
            Row("Ruhemodus", "Nach einer Weile ohne Eingabe schweben deine Spiele durch die Lichtpunkt-Welt.", () => Model.Config.IdleMinutes == 0 ? "Aus" : $"Nach {Model.Config.IdleMinutes} Min.",
                Change(c => c.IdleMinutes = c.IdleMinutes switch { 0 => 2, 2 => 5, 5 => 10, 10 => 20, _ => 0 })),
            Row("Bildschirm", "Auf welchem Monitor oder Fernseher Gameview läuft.", () => View.ScreenSummary, View.ChooseScreen),
            Row("Vollbild", "", () => Model.Config.Fullscreen, Change(c => c.Fullscreen ^= true, View.ApplyFullscreen))
            ],
            1 => // Profile
            [
            Row("Profil wechseln", "Jedes Profil hat eigenen Skin, Favoriten, Ordner und Spielzeit.", () => "", View.ShowProfiles),
            Row("Name, Bild und Farbe", "", () => Model.Config.ProfileName, View.ShowProfile)
            ],
            2 => // Controller
            [
            Row("Bluetooth", "Controller, Kopfhörer oder Tastatur koppeln.", () => "Öffnen", View.ShowBluetooth),
            Row("Tastensymbole", "Automatisch zeigt die Tasten des Geräts, das du gerade benutzt.", () => Model.Config.Glyphs == "auto" ? "Automatisch" : Model.Config.Glyphs,
                Change(c => c.Glyphs = glyphs[(Array.IndexOf(glyphs, c.Glyphs) + 1) % glyphs.Length], View.RefreshHints)),
            Row("Vibration", "", () => Model.Config.Vibration, Change(c => c.Vibration ^= true, () => View.Vibrate(0.5, 200))),
            Row("Adaptive Trigger im Menü", "Nur DualSense. Für Spiele stellst du sie auf der Spielseite ein.", () => Model.Config.MenuTriggers, Change(c => c.MenuTriggers ^= true)),
            Row("Home-Taste öffnet Gameview", "Holt Gameview auch während eines Spiels nach vorne." + (Model.Unix is null ? " Mit der Tastatur geht das über Strg+Alt+G." : ""), () => Model.Config.HomeButton, Change(c => c.HomeButton ^= true)),
            .. Model.Unix is null ? new[] { Row("Share-Taste für Screenshots und Clips", "Kurz drücken: Screenshot. Lange drücken: Clip starten und beenden. Auf der DualSense ist es die Stummtaste. Tastatur: Strg+Alt+S und Strg+Alt+R.", () => Model.Config.ShareButton, Change(c => c.ShareButton ^= true)) } : [],
            .. Model.Unix is null ? new[] { Row("Controller als Maus", $"Außerhalb von Gameview, etwa zum Anmelden bei Steam: Linker Stick bewegt, {Ui.GlyphText(PadAction.Confirm, Pads)} klickt, {Ui.GlyphText(PadAction.Menu, Pads)} öffnet eine Tastatur. Bewegt Steam den Zeiger schon selbst, schalte es hier aus.",
                () => Model.Config.PadMouse, Change(c => c.PadMouse ^= true)) } : [],
            Row("Controller-Demo", "Bewegung, Vibration und Trigger ausprobieren.", () => "", () => View.PlayIntro(start: Chapter.Device))
            ],
            3 => // Ton
            [
            Row("Bedientöne", "Jeder Skin hat eigene Töne.", () => Model.Config.Sound, Change(c => c.Sound ^= true)),
            Row("Titelmusik", "Spielt die Musik des ausgewählten Spiels, aus dem Spielordner oder als Hörprobe von iTunes.", () => Model.Config.Music switch { 0 => "Aus", 1 => "Leise", 2 => "Mittel", _ => "Laut" },
                Change(c => c.Music = (c.Music + 1) % 4, () => View.Music?.Refresh()))
            ],
            4 => // Im Spiel
            Model.Unix is not null ?
            [
            Row("Anzeige im Spiel", "Bilder pro Sekunde, Screenshots und Clips gibt es bisher nur unter Windows.", () => "", () => { })
            ] :
            [
            Row("Anzeige im Spiel", "Bilder pro Sekunde und Temperatur in der Ecke. Bei Spielen im exklusiven Vollbild bleibt sie unsichtbar.", () => HudText(Model.Config.Hud),
                Change(c => c.Hud = (HudMode)(((int)c.Hud + 1) % 3))),
            Row("Clips mit Ton", "", () => Model.Config.ClipSound, Change(c => c.ClipSound ^= true))
            ],
            5 => // Spiele
            [
            Row("Neu suchen", Model.ScanErrors.Count > 0 ? "Letzte Suche mit Fehlern: " + string.Join("; ", Model.ScanErrors) : $"{Model.Games.Count} Spiele gefunden", () => "", View.Rescan),
            Row("Speicherplatz", "Wie viel jedes Spiel belegt. Von dort aus löschst du es auch.", () => View.FreeText, View.ShowStorage),
            Row("Alte Konsolen", "Findet installierte Emulatoren wie RetroArch, Dolphin oder PCSX2 und deine Spiele dazu.", () => Model.Config.Retro, Change(c => c.Retro ^= true, View.Rescan)),
            Row("Ordner mit alten Spielen", Model.Config.RomFolders.Count == 0 ? "Ordner namens „ROMs“ findet Gameview selbst. Andere fügst du hier mit Maus oder Tastatur hinzu." : string.Join(", ", Model.Config.RomFolders), () => "", View.EditRomFolders),
            Row("Spiel hinzufügen", "Für Spiele ohne Launcher. Zum Auswählen der .exe brauchst du Maus oder Tastatur.", () => "", View.AddGame)
            ],
            6 => // Internet
            [
            Row("WLAN", "Netz auswählen und Passwort mit dem Controller eintippen.", () => View.WifiName.Length > 0 ? View.WifiName : "Öffnen", View.ShowWifi),
            Row("Bilder, Infos und Musik laden", "Sucht deine Spiele im Steam-Shop und bei iTunes. Übertragen werden nur Namen und Nummern deiner Spiele.", () => Model.Config.OnlineInfo,
                Change(c => c.OnlineInfo ^= true, () => { Model.LoadInfos(); View.Music?.Refresh(); })),
            Row("Steam-Freunde", "Zeigt, wer online ist, und meldet, wenn jemand ein Spiel startet.", () => Model.Config.Friends, Change(c => c.Friends ^= true)),
            Row("Erfolge von Epic", "Epic zeigt sie nur nach einer eigenen Anmeldung. Bei Steam und GOG geht es von selbst.", () => View.EpicState, View.EpicAccount),
            .. Model.Unix is null ? new[] { Row("Erfolge von Xbox", "Für Spiele aus dem Microsoft Store und dem Game Pass. Du meldest dich mit einem Code bei Microsoft an.", () => View.XboxState, View.XboxAccount) } : [],
            Row("Spielstatus in Discord", "Deine Freunde sehen dort, was du spielst. Ausgeblendete Spiele bleiben geheim.",
                () => !Model.Config.Discord ? false : Model.DiscordApp is null ? "Einrichten" : Model.Discord.Refused ? "Nummer abgelehnt" : true, View.ToggleDiscord)
            ],
            _ => // System
            [
            Row(Model.Unix is null ? "Mit Windows starten" : "Beim Anmelden starten", "Im Vordergrund fährt der PC direkt in Gameview hoch, wie eine Konsole. Im Hintergrund wartet es minimiert auf Spiele.", () => WindowsTools.Autostart switch { null => "Aus", "" => "Im Vordergrund", _ => "Im Hintergrund" },
                () => { if (!Model.Demo) WindowsTools.Autostart = WindowsTools.Autostart switch { null => "", "" => "--background", _ => null }; }),
            Row("Automatisch nach Updates suchen", "Installiert wird erst, wenn du zustimmst.", () => Model.Config.CheckUpdates, Change(c => c.CheckUpdates ^= true)),
            Row("Jetzt nach Updates suchen", $"Installiert ist Version {typeof(AppModel).Assembly.GetName().Version!.ToString(3)}", () => "", () => View.CheckUpdate(true)),
            .. Model.Unix is null ? new[] { Row("Grafikkarte", Graphics.Cards.Count > 1 ? "Dein PC hat mehrere. Die starke zeichnet am flüssigsten, die sparsame schont den Akku." : "Damit zeichnet Gameview.",
                () => Graphics.Summary, View.ChooseCard) } : [],
            Row("Einführung ansehen", "Noch einmal vom ersten Funken an.", () => "", () => View.PlayIntro())
            ],
        };
    }

    internal static readonly (string Name, string Icon)[] Categories = [("Aussehen", "image"), ("Profile", "friends"), ("Controller", "pad"), ("Ton", "volume"), ("Im Spiel", "gauge"), ("Spiele", "grid"), ("Internet", "globe"), ("System", "settings")];
    private static readonly string[] BookColors = ["#A33B2E", "#2F6B8F", "#3E7D4A", "#8A5A9C", "#B9761E", "#2E5E57", "#8C3A5C", "#4B5560"];

    private NavItem Tab(int index)
    {
        var (name, icon) = Categories[index];
        var item = new NavItem { Key = "cat:" + index, RightGroup = Skin.Id == "gameview" ? null : "settings", OnFocus = () => Show(index), Confirm = () => View.Handle(Skin.Id == "gameview" ? PadAction.Down : PadAction.Right) };
        item.Look = on =>
        {
            var open = _active == index;
            var fg = Skin.Text;
            Control Line(double gap, double size, double text) => Ui.Row(gap, Ui.Icon(icon, size, fg), Ui.Text(name, text, fg, open && Skin.Id != "ps4" ? FontWeight.SemiBold : Skin.Id == "ps4" ? FontWeight.Light : FontWeight.Normal)).At(HorizontalAlignment.Left, VerticalAlignment.Center);
            item.BorderThickness = new Thickness(3);
            item.BorderBrush = on ? Ui.Brush(Skin.Ring) : Brushes.Transparent;
            switch (Skin.Id)
            {
                case "xbox":
                    (item.Height, item.CornerRadius, item.Padding) = (66, new CornerRadius(5), new Thickness(0));
                    item.Background = on ? Ui.Brush(Skin.Accent) : open ? Ui.Brush(Colors.White, 0.10) : Brushes.Transparent;
                    item.Child = Ui.Row(16, new Border { Width = 5, Height = 36, Background = Ui.Brush(open ? Color.Parse("#3DDC50") : Colors.Transparent), VerticalAlignment = VerticalAlignment.Center }, Line(18, 28, 25));
                    break;
                case "ps5":
                    fg = on ? Skin.OnAccent : open ? Skin.Text : Skin.Muted;
                    (item.Height, item.CornerRadius, item.Padding) = (74, new CornerRadius(37), new Thickness(24, 0));
                    item.Background = on ? Brushes.White : open ? Ui.Brush(Colors.White, 0.12) : Brushes.Transparent;
                    item.Child = Line(22, 30, 26);
                    break;
                case "ps4":
                    (item.Height, item.Padding, item.BorderThickness) = (88, new Thickness(100, 0, 0, 0), new Thickness(0, 0, 0, 1.5));
                    item.Background = on ? Decor.Fade(Color.Parse("#D01E88E5"), Color.Parse("#601E88E5"), 1, 0) : open ? Ui.Brush(Colors.White, 0.08) : Brushes.Transparent;
                    item.BorderBrush = Ui.Brush(Colors.White, on ? 0.9 : 0.16);
                    item.Child = Line(30, 42, 29);
                    break;
                case "switch":
                    fg = open ? Skin.Accent : Skin.Text;
                    (item.Height, item.CornerRadius, item.Padding) = (64, new CornerRadius(4), new Thickness(8, 0));
                    item.Background = on ? Brushes.White : Brushes.Transparent;
                    item.Child = Ui.Row(18, new Border { Width = 5, Height = 38, Background = Ui.Brush(open ? Skin.Accent : Colors.Transparent), VerticalAlignment = VerticalAlignment.Center }, Ui.Text(name, 25, fg, open ? FontWeight.SemiBold : FontWeight.Normal));
                    break;
                default:
                    var color = Color.Parse(BookColors[index]);
                    (item.Width, item.Height, item.CornerRadius, item.BorderThickness, item.VerticalAlignment) = (open ? 200 : 84, open ? 214 : 186, new CornerRadius(5, 5, 2, 2), default, VerticalAlignment.Bottom);
                    item.Background = open
                        ? Decor.Fade(Decor.Mix(color, Colors.White, 0.14), Decor.Mix(color, Colors.Black, 0.3), 0.5)
                        : new LinearGradientBrush { StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(1, 0, RelativeUnit.Relative), GradientStops = { new GradientStop(Decor.Mix(color, Colors.Black, 0.45), 0), new GradientStop(Decor.Mix(color, Colors.White, 0.12), 0.35), new GradientStop(Decor.Mix(color, Colors.Black, 0.4), 1) } };
                    item.BoxShadow = BoxShadows.Parse("4 0 12 0 #70000000");
                    var gold = Color.Parse("#F6DC9C");
                    Border Stripe(VerticalAlignment v) => new() { Height = 3, Background = Ui.Brush(gold, 0.7), VerticalAlignment = v, Margin = new Thickness(0, 14) };
                    item.Child = open
                        ? new Border { Margin = new Thickness(12), BorderBrush = Ui.Brush(gold, 0.75), BorderThickness = new Thickness(2), CornerRadius = new CornerRadius(3), Child = Ui.Column(14, Ui.Icon(icon, 70, gold), Ui.Text(name, 26, gold, FontWeight.Bold).At(HorizontalAlignment.Center, VerticalAlignment.Center)).At(HorizontalAlignment.Center, VerticalAlignment.Center) }
                        : new Panel { Children = { Stripe(VerticalAlignment.Top), Stripe(VerticalAlignment.Bottom), new LayoutTransformControl { LayoutTransform = new RotateTransform(-90), Child = Ui.Text(name, 22, gold, FontWeight.SemiBold) }.At(HorizontalAlignment.Center, VerticalAlignment.Center) } };
                    break;
            }
        };
        item.Look(false);
        return item;
    }

    /// <summary>Tasten des benutzten Controllers, ohne Controller die des Skins.</summary>
    private GlyphSet Pads => View.Controller ?? Skin.Glyphs;

    internal static string HudText(HudMode mode) => mode switch { HudMode.Fps => "Nur FPS", HudMode.Full => "FPS, Temperatur, Auslastung", _ => "Aus" };

    private NavItem Card(Skin s)
    {
        var active = s.Id == Skin.Id;
        var name = Ui.Row(10, Ui.Text(s.Name, 22, Skin.Text, FontWeight.SemiBold));
        if (active) name.Children.Add(Ui.Icon("check", 22, Skin.Text));
        var blurb = Ui.Text(s.Blurb, 17, Skin.Muted);
        (blurb.TextWrapping, blurb.MinHeight) = (TextWrapping.Wrap, Skin.Id == "gameview" ? 44 : 0);
        var item = new NavItem
        {
            Key = "skin:" + s.Id, Group = "settings", Width = Skin.Id switch { "xbox" => 430, "ps4" => 378, "gameview" => 330, _ => 391 }, BorderThickness = new Thickness(4), Padding = new Thickness(12), CornerRadius = new CornerRadius(Math.Min(Skin.Radius + 6, 20)),
            Confirm = () => View.SetSkin(s), Child = Ui.Column(8, new Viewbox { Child = Preview(s) }, name, blurb)
        };
        item.Look = on =>
        {
            item.Background = Ui.Brush(Skin.Panel);
            item.BorderBrush = on ? Ui.Brush(Skin.Ring) : Brushes.Transparent;
        };
        item.Look(false);
        return item;
    }

    /// <summary>Mini-Startseite im jeweiligen Look.</summary>
    private static Border Preview(Skin s)
    {
        var canvas = new Canvas { Width = 298, Height = 160, ClipToBounds = true };
        void Box(double x, double y, double w, double h, Color c, double r = 2, bool ring = false)
        {
            var b = new Border { Width = w, Height = h, Background = Ui.Brush(c), CornerRadius = new CornerRadius(r) };
            if (ring) { b.BorderBrush = Ui.Brush(s.Ring); b.BorderThickness = new Thickness(2); }
            Canvas.SetLeft(b, x); Canvas.SetTop(b, y);
            canvas.Children.Add(b);
        }
        Color T(int i) => new HslColor(1, i * 67 % 360, 0.45, 0.42).ToRgb();
        switch (s.Layout)
        {
            case HomeLayout.Rows:
                Box(18, 28, 90, 9, s.Text);
                double h = s.PortraitTiles ? 57 : 38;
                for (var i = 0; i < 7; i++) { Box(18 + i * 43, 48, 38, h, T(i), 3, i == 0); Box(18 + i * 43, 60 + h, 38, h, T(i + 3), 3); }
                break;
            case HomeLayout.Dashboard:
                Box(0, 0, 298, 100, new HslColor(1, 150, 0.35, 0.22).ToRgb(), 0);
                Box(18, 40, 80, 8, s.Text);
                for (var i = 0; i < 9; i++) Box(18 + i * 31 + (i > 0 ? 14 : 0), i == 0 ? 56 : 70, i == 0 ? 42 : 28, i == 0 ? 42 : 28, T(i), 3, i == 0);
                for (var i = 0; i < 5; i++) Box(18 + i * 64, 110, 60, 34, T(i + 4), 3);
                break;
            case HomeLayout.Spotlight:
                Box(0, 0, 298, 160, new HslColor(1, 225, 0.45, 0.22).ToRgb(), 0);
                for (var i = 0; i < 9; i++) Box(18 + i * 25 + (i > 0 ? 11 : 0), 16, i == 0 ? 32 : 21, i == 0 ? 32 : 21, T(i), 5, i == 0);
                Box(18, 100, 110, 11, s.Text); Box(18, 122, 56, 18, s.Accent, 9);
                break;
            case HomeLayout.Strip:
                Box(0, 112, 298, 1.5, Color.Parse("#66FFFFFF"), 0); Box(0, 124, 298, 1.5, Color.Parse("#33FFFFFF"), 0);
                for (var i = 0; i < 7; i++) Box(18 + i * 41 + (i > 0 ? 24 : 0), 38, i == 0 ? 61 : 38, i == 0 ? 61 : 38, T(i), 0, i == 0);
                break;
            default:
                for (var i = 0; i < 4; i++) Box(18 + i * 73, 38, 68, 68, T(i), 2, i == 0);
                for (var i = 0; i < 4; i++) Box(96 + i * 28, 122, 18, 18, s.Panel, 9);
                break;
        }
        return new Border
        {
            CornerRadius = new CornerRadius(6), ClipToBounds = true, Child = canvas,
            Background = new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
                GradientStops = { new GradientStop(s.BgTop, 0), new GradientStop(s.BgBottom, 1) }
            }
        };
    }

    public override string FirstKey => "cat:" + View.SettingsCategory;
    /// <summary>Erst zurück in die Kategorien, dann zur Startseite.</summary>
    public override bool Handle(PadAction action)
    {
        if (action != PadAction.Back || View.Nav.Current is not { Group: "settings" }) return false;
        View.Nav.FocusKey("cat:" + _active);
        return true;
    }

    public override IEnumerable<(PadAction, string)> Hints() => [(PadAction.Confirm, "Ändern"), (PadAction.Back, "Zurück")];
}
