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
        return Skin.Id switch { "xbox" => Rail(), "ps5" => Glass(), "ps4" => Slab(), "switch" => Split(), _ => Words() };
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
        if (Skin.Id == "gameview" && all.Any(IsCard)) cards.Children.Add(Worlds());
        else cards.Children.AddRange(all.Where(IsCard));
        var rows = all.Where(r => !IsCard(r)).ToList();
        Panel list;
        switch (Skin.Id)
        {
            case "xbox":
                list = new WrapPanel { ItemSpacing = 14, LineSpacing = 14 };
                foreach (var r in rows) (r.Width, r.Height) = (650, 168);
                break;
            default:
                list = Ui.Column(4);
                break;
        }
        list.Children.AddRange(rows);
        // Von den Einstellungen geht es seitlich zurück
        foreach (var item in all.OfType<NavItem>()) item.LeftKey = "cat:" + _active;
        var column = cards.Children.Count > 0 ? Ui.Column(0, cards, list) : list;
        column.Margin = Skin.Id == "gameview" ? new Thickness(0, 0, 0, 60) : Skin.Id == "ps5" ? new Thickness(28, 24, 28, 40) : new Thickness(4, 6, 4, 50);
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
        var title = Ui.Text(T("Einstellungen"), 50, Skin.Text, Skin.TitleWeight);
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
            Child = Ui.Row(20, Ui.Icon("settings", 42, Skin.Text), Ui.Text(T("Systemeinstellungen"), 36, Skin.Text, FontWeight.Medium))
        };
        var side = new Border { Background = Ui.Brush(Colors.Black, 0.035), BorderBrush = Ui.Brush(Colors.Black, 0.14), BorderThickness = new Thickness(0, 0, 2, 0), Padding = new Thickness(44, 20, 24, 0), Child = TabList(2) };
        _name.FontSize = 28;
        _name.Margin = new Thickness(8, 20, 0, 6);
        return Over(head, Beside("470,*", 54, new Thickness(60, 0, 120, 0), side, Over(_name, _content)));
    }

    /// <summary>Gameview: links große Wörter, rechts steht, was dazugehört. Am Rand bleibt das letzte Spiel einen Spalt weit offen.</summary>
    private Control Words()
    {
        var side = new Shutter { Width = Blick.Closed, Hinge = 1 };
        side.Show(Model.Visible.OrderByDescending(g => g.LastPlayed ?? DateTime.MinValue).FirstOrDefault() is { } last ? new Pane(last) : null);
        var page = Beside("500,1130", 60, new Thickness(Blick.Edge - 20, 14, 0, 0), TabList(0), _content);
        page.HorizontalAlignment = HorizontalAlignment.Left;
        return new Panel { Children = { page, side.At(HorizontalAlignment.Right, VerticalAlignment.Stretch, new Thickness(0, 14, 0, 0)) } };
    }

    /// <summary>Gameview: Jeder Skin ist ein Spalt, das Öffnen zeigt seine Startseite.</summary>
    private Slats Worlds()
    {
        const double open = 470;
        var row = new Slats(1130, 336, open);
        foreach (var s in Skin.All)
        {
            var item = new NavItem { Key = "skin:" + s.Id, Group = "settings", LeftKey = "cat:" + _active, Confirm = () => View.SetSkin(s) };
            var short_ = Ui.Text(s.Name, 27, s.Text).With(t => t.FontFamily = Blick.Width(1));
            row.Add(item, new Border { Background = Decor.Fade(s.BgTop, s.BgBottom), Child = short_.At(HorizontalAlignment.Left, VerticalAlignment.Bottom, new Thickness(18, 0, 0, 14)) }, on => new Panel
            {
                Children =
                {
                    new Viewbox { Child = Preview(s).With(p => p.CornerRadius = default), Width = open, Height = open * 160 / 298, Stretch = Stretch.UniformToFill }.At(HorizontalAlignment.Left, VerticalAlignment.Top),
                    new Border
                    {
                        Height = 84, VerticalAlignment = VerticalAlignment.Bottom, Background = Ui.Brush(on ? Blick.Bone : Blick.Coal), Padding = new Thickness(20, 0),
                        Child = Ui.Column(1, Ui.Row(12, Blick.Word(s.Name, 27, true, on ? Blick.Ink : Blick.Bone), s.Id == Skin.Id ? Ui.Icon("check", 24, on ? Blick.Ink : Blick.Bone) : new Panel()), Ui.Text(s.Blurb, 20, on ? Color.Parse("#4A4B50") : Blick.Ash, maxWidth: open - 40)).With(c => { c.VerticalAlignment = VerticalAlignment.Center; foreach (var l in c.Children) l.HorizontalAlignment = HorizontalAlignment.Left; })
                    }
                }
            });
        }
        return row.Begin(Skin.All.ToList().FindIndex(s => s.Id == Skin.Id));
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
            Row(T("Skins erleben"), T("Jeder Skin als eigene Welt zum Anfassen. Geht auch jederzeit über die Menü-Taste."), () => "", View.ChooseSkin),
            Row("Sprache · Language", T("Deutsch oder Englisch. Automatisch nimmt die Sprache deines Systems."), () => Model.Config.Language switch { "de" => "Deutsch", "en" => "English", _ => T("Automatisch") }, () =>
            {
                Model.Speak(After(Model.Config.Language));
                View.Restyle();
            }),
            Row(T("Größere Schrift"), T("Vergrößert vor allem die kleinen Texte. Gut vom Sofa aus."), () => Model.Config.LargeText, Change(c => c.LargeText ^= true, View.Restyle)),
            Row(T("Weniger Bewegung"), T("Ruhiger Hintergrund, keine Blitze, keine Startanimation und kein Ruhemodus."), () => Ui.Calm, Change(c => c.LessMotion = !Ui.Calm, View.Restyle)),
            Row(T("Startanimation"), "", () => Model.Config.BootAnimation, Change(c => c.BootAnimation ^= true)),
            Row(T("Ruhemodus"), T("Nach einer Weile ohne Eingabe schweben deine Spiele durch die Welt deines Skins."), () => Model.Config.IdleMinutes == 0 ? T("Aus") : T($"Nach {Model.Config.IdleMinutes} Min."),
                Change(c => c.IdleMinutes = c.IdleMinutes switch { 0 => 2, 2 => 5, 5 => 10, 10 => 20, _ => 0 })),
            Row(T("Bildschirm"), T("Auf welchem Monitor oder Fernseher Gameview läuft."), () => View.ScreenSummary, View.ChooseScreen),
            Row(T("Vollbild"), "", () => Model.Config.Fullscreen, Change(c => c.Fullscreen ^= true, View.ApplyFullscreen))
            ],
            1 => // Profile
            [
            Row(T("Profil wechseln"), T("Jedes Profil hat eigenen Skin, Favoriten, Ordner und Spielzeit."), () => "", View.ShowProfiles),
            Row(T("Name, Bild und Farbe"), "", () => Model.Config.ProfileName, View.ShowProfile)
            ],
            2 => // Controller
            [
            Row("Bluetooth", T("Controller, Kopfhörer oder Tastatur koppeln."), () => T("Öffnen"), View.ShowBluetooth),
            Row(T("Tastensymbole"), T("Automatisch zeigt die Tasten des Geräts, das du gerade benutzt."), () => Model.Config.Glyphs == "auto" ? T("Automatisch") : T(Model.Config.Glyphs),
                Change(c => c.Glyphs = glyphs[(Array.IndexOf(glyphs, c.Glyphs) + 1) % glyphs.Length], View.RefreshHints)),
            Row(T("Vibration"), "", () => Model.Config.Vibration, Change(c => c.Vibration ^= true, () => View.Vibrate(0.5, 200))),
            Row(T("Adaptive Trigger im Menü"), T("Nur DualSense. Für Spiele stellst du sie auf der Spielseite ein."), () => Model.Config.MenuTriggers, Change(c => c.MenuTriggers ^= true)),
            Row(T("Home-Taste öffnet Gameview"), T("Holt Gameview auch während eines Spiels nach vorne.") + (Model.Unix is null ? T(" Mit der Tastatur geht das über Strg+Alt+G.") : ""), () => Model.Config.HomeButton, Change(c => c.HomeButton ^= true)),
            .. Model.Unix is null ? new[] { Row(T("Share-Taste für Screenshots und Clips"), T("Kurz drücken: Screenshot. Lange drücken: Clip starten und beenden. Auf der DualSense ist es die Stummtaste. Tastatur: Strg+Alt+S und Strg+Alt+R."), () => Model.Config.ShareButton, Change(c => c.ShareButton ^= true)) } : [],
            .. Model.Unix is null ? new[] { Row(T("Controller als Maus"), T($"Außerhalb von Gameview, etwa zum Anmelden bei Steam: Linker Stick bewegt, {Ui.GlyphText(PadAction.Confirm, Pads)} klickt, {Ui.GlyphText(PadAction.Menu, Pads)} öffnet eine Tastatur. Bewegt Steam den Zeiger schon selbst, schalte es hier aus."),
                () => Model.Config.PadMouse, Change(c => c.PadMouse ^= true)) } : [],
            Row(T("Controller-Demo"), T("Bewegung, Vibration und Trigger ausprobieren."), () => "", () => View.PlayIntro(start: Chapter.Device))
            ],
            3 => // Ton
            [
            Row(T("Bedientöne"), T("Jeder Skin hat eigene Töne."), () => Model.Config.Sound, Change(c => c.Sound ^= true)),
            Row(T("Titelmusik"), T("Spielt die Musik des ausgewählten Spiels, aus dem Spielordner oder als Hörprobe von iTunes."), () => Model.Config.Music switch { 0 => T("Aus"), 1 => T("Leise"), 2 => T("Mittel"), _ => T("Laut") },
                Change(c => c.Music = (c.Music + 1) % 4, () => View.Music?.Refresh()))
            ],
            4 => // Im Spiel
            Model.Unix is not null ?
            [
            Row(T("Anzeige im Spiel"), T("Bilder pro Sekunde, Screenshots und Clips gibt es bisher nur unter Windows."), () => "", () => { })
            ] :
            [
            Row(T("Anzeige im Spiel"), T("Bilder pro Sekunde und Temperatur in der Ecke. Bei Spielen im exklusiven Vollbild bleibt sie unsichtbar."), () => HudText(Model.Config.Hud),
                Change(c => c.Hud = (HudMode)(((int)c.Hud + 1) % 3))),
            Row(T("Clips mit Ton"), "", () => Model.Config.ClipSound, Change(c => c.ClipSound ^= true))
            ],
            5 => // Spiele
            [
            Row(T("Neu suchen"), Model.ScanErrors.Count > 0 ? T("Letzte Suche mit Fehlern: ") + string.Join("; ", Model.ScanErrors) : T($"{Model.Games.Count} Spiele gefunden"), () => "", View.Rescan),
            Row(T("Speicherplatz"), T("Wie viel jedes Spiel belegt. Von dort aus löschst du es auch."), () => View.FreeText, View.ShowStorage),
            Row(T("Alte Konsolen"), T("Findet installierte Emulatoren wie RetroArch, Dolphin oder PCSX2 und deine Spiele dazu."), () => Model.Config.Retro, Change(c => c.Retro ^= true, View.Rescan)),
            Row(T("Ordner mit alten Spielen"), Model.Config.RomFolders.Count == 0 ? T("Ordner namens „ROMs“ findet Gameview selbst. Andere fügst du hier mit Maus oder Tastatur hinzu.") : string.Join(", ", Model.Config.RomFolders), () => "", View.EditRomFolders),
            Row(T("Spiel hinzufügen"), T("Für Spiele ohne Launcher. Zum Auswählen der .exe brauchst du Maus oder Tastatur."), () => "", View.AddGame)
            ],
            6 => // Internet
            [
            Row(T("WLAN"), T("Netz auswählen und Passwort mit dem Controller eintippen."), () => View.WifiName.Length > 0 ? View.WifiName : T("Öffnen"), View.ShowWifi),
            Row(T("Bilder, Infos und Musik laden"), T("Sucht deine Spiele im Steam-Shop und bei iTunes. Übertragen werden nur Namen und Nummern deiner Spiele."), () => Model.Config.OnlineInfo,
                Change(c => c.OnlineInfo ^= true, () => { Model.LoadInfos(); View.Music?.Refresh(); })),
            Row(T("Steam-Freunde"), T("Zeigt, wer online ist, und meldet, wenn jemand ein Spiel startet."), () => Model.Config.Friends, Change(c => c.Friends ^= true)),
            Row(T("Erfolge von Epic"), T("Epic zeigt sie nur nach einer eigenen Anmeldung. Bei Steam und GOG geht es von selbst."), () => View.EpicState, View.EpicAccount),
            .. Model.Unix is null ? new[] { Row(T("Erfolge von Xbox"), T("Für Spiele aus dem Microsoft Store und dem Game Pass. Du meldest dich mit einem Code bei Microsoft an."), () => View.XboxState, View.XboxAccount) } : [],
            Row(T("Spielstatus in Discord"), T("Deine Freunde sehen dort, was du spielst. Ausgeblendete Spiele bleiben geheim."),
                () => !Model.Config.Discord ? false : Model.DiscordApp is null ? T("Einrichten") : Model.Discord.Refused ? T("Nummer abgelehnt") : true, View.ToggleDiscord)
            ],
            _ => // System
            [
            Row(Model.Unix is null ? T("Mit Windows starten") : T("Beim Anmelden starten"), T("Im Vordergrund fährt der PC direkt in Gameview hoch, wie eine Konsole. Im Hintergrund wartet es minimiert auf Spiele."), () => WindowsTools.Autostart switch { null => T("Aus"), "" => T("Im Vordergrund"), _ => T("Im Hintergrund") },
                () => { if (!Model.Demo) WindowsTools.Autostart = WindowsTools.Autostart switch { null => "", "" => "--background", _ => null }; }),
            Row(T("Automatisch nach Updates suchen"), T("Installiert wird erst, wenn du zustimmst."), () => Model.Config.CheckUpdates, Change(c => c.CheckUpdates ^= true)),
            Row(T("Jetzt nach Updates suchen"), T($"Installiert ist Version {typeof(AppModel).Assembly.GetName().Version!.ToString(3)}"), () => "", () => View.CheckUpdate(true)),
            .. Model.Unix is null ? new[] { Row(T("Grafikkarte"), Graphics.Cards.Count > 1 ? T("Dein PC hat mehrere. Die starke zeichnet am flüssigsten, die sparsame schont den Akku.") : T("Damit zeichnet Gameview."),
                () => Graphics.Summary, View.ChooseCard) } : [],
            Row(T("Einführung ansehen"), T("Noch einmal vom ersten Funken an."), () => "", () => View.PlayIntro())
            ],
        };
    }

    internal static (string Name, string Icon)[] Categories => [(T("Aussehen"), "image"), (T("Profile"), "friends"), ("Controller", "pad"), (T("Ton"), "volume"), (T("Im Spiel"), "gauge"), (T("Spiele"), "grid"), (T("Internet"), "globe"), (T("System"), "settings")];

    private NavItem Tab(int index)
    {
        var (name, icon) = Categories[index];
        var item = new NavItem { Key = "cat:" + index, RightGroup = "settings", OnFocus = () => Show(index), Confirm = () => View.Handle(PadAction.Right) };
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
                    (item.Height, item.Padding, item.BorderThickness, item.Framed) = (84, new Thickness(20, 0), default, false);
                    item.Background = on ? Ui.Brush(Blick.Bone) : Brushes.Transparent;
                    item.Child = Blick.Word(name, 42, open || on, on ? Blick.Ink : open ? Blick.Bone : Blick.Ash).At(HorizontalAlignment.Left, VerticalAlignment.Center);
                    break;
            }
        };
        item.Look(false);
        return item;
    }

    /// <summary>Tasten des benutzten Controllers, ohne Controller die des Skins.</summary>
    private GlyphSet Pads => View.Controller ?? Skin.Glyphs;

    internal static string HudText(HudMode mode) => mode switch { HudMode.Fps => T("Nur FPS"), HudMode.Full => T("FPS, Temperatur, Auslastung"), _ => T("Aus") };

    private NavItem Card(Skin s)
    {
        var active = s.Id == Skin.Id;
        var name = Ui.Row(10, Ui.Text(s.Name, 22, Skin.Text, FontWeight.SemiBold));
        if (active) name.Children.Add(Ui.Icon("check", 22, Skin.Text));
        var blurb = Ui.Text(s.Blurb, 17, Skin.Muted);
        (blurb.TextWrapping, blurb.MinHeight) = (TextWrapping.Wrap, 0);
        var item = new NavItem
        {
            Key = "skin:" + s.Id, Group = "settings", Width = Skin.Id switch { "xbox" => 430, "ps4" => 378, _ => 391 }, BorderThickness = new Thickness(4), Padding = new Thickness(12), CornerRadius = new CornerRadius(Math.Min(Skin.Radius + 6, 20)),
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
                // Ein offenes Bild, daneben die Spalten, darunter der Titel
                Box(16, 10, 26, 4, s.Text, 0); Box(48, 10, 26, 4, s.Muted, 0); Box(80, 10, 26, 4, s.Muted, 0);
                Box(16, 22, 158, 92, new HslColor(1, 24, 0.62, 0.52).ToRgb(), 0); Box(16, 76, 158, 38, new HslColor(1, 340, 0.42, 0.30).ToRgb(), 0);
                for (var i = 0; i < 8; i++) Box(177 + i * 17, 22, 14, 92, new HslColor(1, 230, 0.03, 0.34 - i * 0.025).ToRgb(), 0);
                Box(16, 122, 96, 13, s.Text, 0); Box(122, 122, 50, 13, s.Panel, 0); Box(180, 122, 74, 13, s.Panel, 0);
                Box(16, 144, 60, 4, s.Muted, 0);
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

    public override IEnumerable<(PadAction, string)> Hints() => [(PadAction.Confirm, T("Ändern")), (PadAction.Back, T("Zurück"))];
}
