using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Transformation;
using Avalonia.Threading;
using Gameview.Core.Host;

namespace Gameview;

// Bluetooth und WLAN: Radar mit Kacheln, Lichtbahnen neben Glas, Wellen über die ganze Breite, hüpfende Funkbögen oder ein altes Radio.
public sealed partial class MainView
{
    /// <param name="Bars">Empfang von 1 bis 4, 0 ohne Anzeige.</param>
    private sealed record Spot(string Key, string Name, string Note, string Icon, Action Pick, bool On = false, int Bars = 0, bool Locked = false);
    private sealed record Air(string Status, AirState State, IReadOnlyList<Spot> Mine, IReadOnlyList<Spot> Near, IReadOnlyList<Spot> Extra);
    /// <summary>Der feste Teil der Seite. Die Liste füllt sich beim Suchen immer wieder neu.</summary>
    private sealed record Receiver(Control[] Layers, StackPanel List, TextBlock Status, Finder Finder, Func<string, Control> Head, Func<Spot, NavItem> Row, Func<IReadOnlyList<Control>, Control> Group);

    private Receiver NewReceiver(bool blue)
    {
        var (title, icon) = blue ? ("Bluetooth", "bluetooth") : ("WLAN", "wifi");
        return Skin.Id switch
        {
            "xbox" => RadioTiles(title, icon, blue), "ps5" => RadioGlass(title, icon, blue), "ps4" => RadioBand(title, icon, blue), "switch" => RadioSheet(title, icon, blue), _ => RadioCabinet(title, icon, blue)
        };
    }

    private static readonly (string Name, string How)[] PadHelp =
        [("Xbox-Controller", "Kopplungstaste oben 3 Sekunden halten"), ("DualSense, DualShock", "Create oder Share und PS-Taste halten"), ("Pro Controller", "Kleine Taste oben halten")];

    /// <summary>Hält eine Funkseite auf dem Laufenden, ohne sie neben jeder Kleinigkeit neu aufzubauen.</summary>
    private Overlay ShowAir(bool blue, Func<Air> look, Action closed, out Action refresh)
    {
        var parts = NewReceiver(blue);
        var page = new Panel { Background = Ui.Brush(Skin.BgBottom), Children = { new Panel().With(p => p.Children.AddRange(parts.Layers)), OverlayHints((PadAction.Confirm, "Auswählen"), (PadAction.Back, "Zurück")) } };
        Overlay? me = null;
        var shown = "";
        void Fill()
        {
            if (me is not null && !_overlays.Contains(me)) return;
            var air = look();
            parts.Status.Text = air.Status;
            parts.Finder.Quiet = air.State != AirState.Ready;
            var all = air.Mine.Concat(air.Near).ToList();
            var picture = string.Join('|', all.Concat(air.Extra).Select(s => $"{s.Key};{s.Name};{s.Note};{s.On};{s.Bars}")) + air.State;
            if (picture == shown) return;
            var first = shown.Length == 0;
            shown = picture;
            var key = Nav.Current?.Key;
            var onTop = me is not null && _overlays[^1] == me;
            parts.Finder.Spots = [.. (Skin.Id == "gameview" ? all : air.Near).Select(s => (s.Name, s.Bars > 0 ? s.Bars / 4.0 : 0.3 + (s.Name.Sum(c => c) % 7) / 10.0))];
            parts.List.Children.Clear();
            void Add(string head, IReadOnlyList<Spot> spots, string empty = "")
            {
                if (spots.Count == 0 && empty.Length == 0) return;
                if (head.Length > 0) parts.List.Children.Add(parts.Head(head));
                if (spots.Count == 0) { parts.List.Children.Add(Ui.Text(empty, 23, Skin.Muted).With(t => (t.HorizontalAlignment, t.Margin) = (HorizontalAlignment.Left, new Thickness(Skin.Id == "ps4" ? 100 : 14, 10, 0, 10)))); return; }
                var rows = spots.Select(s =>
                {
                    var row = parts.Row(s);
                    var place = all.IndexOf(s);
                    var before = row.OnFocus;
                    row.OnFocus = () => { before?.Invoke(); if (place >= 0) parts.Finder.Aim = Finder.Station(place, all.Count); };
                    return (Control)row;
                }).ToList();
                if (first) Style.Cascade(Skin, rows);
                parts.List.Children.Add(parts.Group(rows));
            }
            Add(blue ? "Gekoppelt" : "Bekannt", air.Mine);
            if (air.State == AirState.Ready) Add("In der Nähe", air.Near, "Gameview sucht …");
            Add("", air.Extra);
            if (!onTop) return;
            UpdateLayout();
            Nav.FocusKey(key);
        }
        Fill();
        me = Push(page, () => { closed(); Remove(me!); });
        refresh = Fill;
        return me;
    }

    private Spot SystemSettings(string name, string note, string page, string icon = "settings") => new("system", name, note, icon, () =>
    {
        if (Model.Demo) { Toast("In der Demo passiert hier nichts"); return; }
        Minimize?.Invoke();
        WindowsTools.OpenUrl(page);
    });

    private IReadOnlyList<Spot> Extras(AirState state, string what, Action on, string page) =>
    [
        .. state == AirState.Off ? [new Spot("on", $"{what} einschalten", "Gerade ist es aus", "power", on)] : Array.Empty<Spot>(),
        .. state == AirState.Locked ? [SystemSettings("Standort erlauben", "Windows zeigt Netze nur Apps, die den Standort sehen dürfen", "ms-settings:privacy-location", "globe") with { Key = "place" }] : Array.Empty<Spot>(),
        .. OperatingSystem.IsWindows() || Model.Demo ? [SystemSettings("Windows-Einstellungen", "Öffnet sich auf dem Desktop", page)] : Array.Empty<Spot>()
    ];

    // ---------- Bluetooth ----------

    public async void ShowBluetooth()
    {
        if (OpenMacSettings("x-apple.systempreferences:com.apple.BluetoothSettings")) return;
        if (Model.NewBluetooth() is not { } radio) { Toast("Dafür fehlt bluetoothctl. Es gehört zum Paket „bluez“."); return; }
        BlueDevice? busy = null;
        var (started, closed) = (false, false);
        Action refresh = () => { };
        Spot Of(BlueDevice d) => new("blue:" + d.Id, d.Name, d == busy || busy?.Id == d.Id ? "Einen Moment …" : d.Connected ? "Verbunden" : d.Paired ? "Gekoppelt" : KindName(d.Kind), IconOf(d.Kind), () => Pick(d), d.Connected);
        Air Look()
        {
            var (state, all) = (started ? radio.State : AirState.Ready, radio.Devices);
            var status = state switch { AirState.Missing => "Dieser PC hat kein Bluetooth. Ein kleiner USB-Stick rüstet es nach.", AirState.Off => "Bluetooth ist aus", _ => all.Count(d => d.Connected) switch { 0 => "Nichts verbunden", 1 => "1 Gerät verbunden", var n => $"{n} Geräte verbunden" } };
            return new(status, state, [.. all.Where(d => d.Paired).Select(Of)], [.. all.Where(d => !d.Paired).Take(24).Select(Of)], Extras(state, "Bluetooth", async () => { if (!await radio.TurnOn()) Toast("Bluetooth ließ sich nicht einschalten"); refresh(); }, "ms-settings:bluetooth"));
        }

        void Pick(BlueDevice d)
        {
            if (busy is not null) return;
            if (!d.Paired) { Work(d, () => Pair(d)); return; }
            var options = new List<(string, string?, Action)>();
            if (radio.CanConnect) options.Add(d.Connected ? ("Trennen", "close", () => Work(d, () => radio.Connect(d, false))) : ("Verbinden", "check", () => Work(d, () => radio.Connect(d, true))));
            options.Add(("Entkoppeln", "trash", () => Ask($"{d.Name} entkoppeln?", d.Kind == BlueKind.Pad ? "Danach kannst du ihn hier nicht mehr benutzen, bis du ihn neu koppelst." : "Danach musst du es neu koppeln, um es wieder zu benutzen.",
                ("Entkoppeln", () => Work(d, () => radio.Unpair(d))), ("Behalten", () => { }))));
            options.Add(("Schließen", null, () => { }));
            Menu(d.Name, d.Connected ? "Verbunden" : radio.CanConnect ? "Gekoppelt" : "Schalte das Gerät ein, dann verbindet es sich von selbst.", options);
        }

        async void Work(BlueDevice d, Func<Task<bool>> work)
        {
            busy = d;
            refresh();
            var ok = await work();
            busy = null;
            if (closed) return;
            if (!ok) Toast($"{d.Name}: Das hat nicht geklappt. Ist das Gerät noch bereit?");
            refresh();
        }

        async Task<bool> Pair(BlueDevice d)
        {
            Overlay? shown = null;
            var ok = await radio.Pair(d, (kind, code) => Dispatcher.UIThread.InvokeAsync(() =>
            {
                var answer = new TaskCompletionSource<bool>();
                if (kind == BlueAsk.Same) Ask($"Steht auf „{d.Name}“ auch {code}?", "Nur wenn beide Zahlen gleich sind, ist es wirklich dieses Gerät.", ("Ja, gleich", () => answer.TrySetResult(true)), ("Nein", () => answer.TrySetResult(false)));
                else
                {
                    shown = ShowCode("Jetzt tippen", $"Tippe auf „{d.Name}“ diese Zahl und drücke dort Enter.", code, () => Remove(shown!), true);
                    answer.TrySetResult(true);
                }
                return answer.Task;
            }));
            if (shown is not null) Remove(shown);
            if (ok && !closed) { Toast($"{d.Name} ist gekoppelt"); Sound(Sfx.Confirm); }
            return ok;
        }

        void Heard() => Dispatcher.UIThread.Post(() => refresh());
        ShowAir(true, Look, () => { closed = true; radio.Changed -= Heard; Task.Run(radio.Dispose); }, out refresh);
        radio.Changed += Heard;
        await radio.Start();
        started = true;
        refresh();
    }

    private static string IconOf(BlueKind kind) => kind switch { BlueKind.Pad => "pad", BlueKind.Audio => "headphones", BlueKind.Keyboard => "keyboard", BlueKind.Mouse => "pointer", BlueKind.Phone => "phone", _ => "bluetooth" };
    private static string KindName(BlueKind kind) => kind switch { BlueKind.Pad => "Controller", BlueKind.Audio => "Ton", BlueKind.Keyboard => "Tastatur", BlueKind.Mouse => "Maus", BlueKind.Phone => "Handy", _ => "Gerät" };

    private bool OpenMacSettings(string page)
    {
        if (!OperatingSystem.IsMacOS() || Model.Demo) return false;
        Toast("Auf dem Mac geht das nur in den Systemeinstellungen");
        Minimize?.Invoke();
        WindowsTools.OpenUrl(page);
        return true;
    }

    // ---------- WLAN ----------

    /// <summary>Name des Netzes für die Einstellungen, zuletzt gesehen.</summary>
    internal string WifiName { get; private set; } = "";

    internal async void CheckWifi()
    {
        if (Model.Wifi is not { } wifi) return;
        var view = await Task.Run(() => wifi.Look(false));
        var name = view.Nets.FirstOrDefault(n => n.Connected)?.Name ?? "";
        if (name == WifiName) return;
        WifiName = name;
        if (!HasOverlay) Rebuild();
    }

    public async void ShowWifi()
    {
        if (OpenMacSettings("x-apple.systempreferences:com.apple.wifi-settings-extension")) return;
        if (Model.Wifi is not { } wifi) { Toast("Dafür fehlt nmcli. Es gehört zum NetworkManager."); return; }
        var view = await Task.Run(() => wifi.Look(true));
        var (busy, closed) = ("", false);
        Action refresh = () => { };
        Spot Of(WifiNet n) => new("wifi:" + n.Name, n.Name, busy == n.Name ? "Verbinde …" : n.Connected ? "Verbunden" : n.Lock switch { WifiLock.Company => "Mit Benutzername", WifiLock.Open => "Offen", _ => n.Known ? "Gespeichert" : "Mit Passwort" }, "wifi", () => Pick(n), n.Connected, n.Bars, n.Lock != WifiLock.Open);
        Air Look() => new(view.State switch
        {
            AirState.Missing => "Dieser PC hat kein WLAN. Ist er mit einem Kabel verbunden, brauchst du es nicht.", AirState.Off => "WLAN ist aus", AirState.Locked => "Windows zeigt gerade keine Netze",
            _ => view.Nets.FirstOrDefault(n => n.Connected) is { } now ? $"Verbunden mit {now.Name}" : "Nicht verbunden"
        }, view.State, [.. view.Nets.Where(n => n.Known || n.Connected).Select(Of)], [.. view.Nets.Where(n => !n.Known && !n.Connected).Take(30).Select(Of)],
            Extras(view.State, "WLAN", () => Work("", () => wifi.TurnOn(), "WLAN ließ sich nicht einschalten"), "ms-settings:network-wifi"));

        async Task Update(bool search)
        {
            var next = await Task.Run(() => wifi.Look(search));
            if (closed) return;
            view = next;
            WifiName = view.Nets.FirstOrDefault(n => n.Connected)?.Name ?? "";
            refresh();
        }

        async void Work(string name, Func<bool> work, string failed)
        {
            busy = name.Length > 0 ? name : "…";
            refresh();
            var ok = await Task.Run(work);
            busy = "";
            if (closed) return;
            if (!ok) Toast(failed);
            else if (name.Length > 0) Sound(Sfx.Confirm);
            await Update(false);
        }

        void Join(WifiNet n, string? key) => Work(n.Name, () => wifi.Join(n, key), key is null ? $"„{n.Name}“ antwortet nicht" : $"Keine Verbindung mit „{n.Name}“. Stimmt das Passwort?");
        void AskKey(WifiNet n) => ShowKeyboard($"Passwort für „{n.Name}“", "", key =>
        {
            if (WifiNet.IsKey(key)) Join(n, key);
            else if (key.Length > 0) Toast("Ein WLAN-Passwort hat mindestens 8 Zeichen");
        });

        void Pick(WifiNet n)
        {
            if (busy.Length > 0) return;
            if (!n.Known && !n.Connected)
            {
                if (n.Lock == WifiLock.Company) Ask(n.Name, "Dieses Netz verlangt einen Benutzernamen, zum Beispiel von einer Firma oder Uni. Das richtest du einmal in den Einstellungen des Systems ein.", ("OK", () => { }));
                else if (n.Lock == WifiLock.Open) Ask($"Mit „{n.Name}“ verbinden?", "Das Netz ist offen. Andere können dort mitlesen, was nicht verschlüsselt ist.", ("Verbinden", () => Join(n, null)), ("Abbrechen", () => { }));
                else AskKey(n);
                return;
            }
            var options = new List<(string, string?, Action)> { n.Connected ? ("Trennen", "close", () => Work("", wifi.Leave, "Das hat nicht geklappt")) : ("Verbinden", "check", () => Join(n, null)) };
            if (n.Lock == WifiLock.Key && !n.Connected) options.Add(("Neues Passwort eingeben", "lock", () => AskKey(n)));
            if (n.Known) options.Add(("Netz vergessen", "trash", () => Work("", () => wifi.Forget(n), "Das hat nicht geklappt")));
            options.Add(("Schließen", null, () => { }));
            Menu(n.Name, n.Connected ? "Verbunden" : "Gespeichert", options);
        }

        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
        var (looking, round) = (false, 0);
        timer.Tick += async (_, _) =>
        {
            if (looking || busy.Length > 0) return;
            looking = true;
            await Update(++round % 3 == 0);
            looking = false;
        };
        ShowAir(false, Look, () => { closed = true; timer.Stop(); }, out refresh);
        timer.Start();
    }

    // ---------- Bausteine ----------

    private static Control Bars(int bars, Color on, double size = 30)
    {
        var row = Ui.Row(size * 0.12);
        for (var i = 1; i <= 4; i++)
            row.Children.Add(new Border { Width = size * 0.17, Height = size * (0.25 + 0.25 * (i - 1)), CornerRadius = new CornerRadius(2), Background = Ui.Brush(on, i <= bars ? 1 : 0.25), VerticalAlignment = VerticalAlignment.Bottom });
        row.VerticalAlignment = VerticalAlignment.Center;
        return row;
    }

    /// <summary>Rechts in jeder Zeile: Schloss und Empfang, oder ein Haken für Verbundenes.</summary>
    private static StackPanel Signs(Spot s, Color color)
    {
        var row = Ui.Row(16).With(r => r.VerticalAlignment = VerticalAlignment.Center);
        if (s.Locked) row.Children.Add(Ui.Icon("lock", 24, color));
        if (s.Bars > 0) row.Children.Add(Bars(s.Bars, color));
        if (s.On) row.Children.Add(Ui.Icon("check", 28, color));
        return row;
    }

    private static NavItem Row(Spot s, double w, double h) => new() { Key = s.Key, Group = "overlay", Confirm = s.Pick, Width = w, Height = h };

    private static StackPanel Names(params Control[] lines)
    {
        var words = Ui.Column(1, lines);
        foreach (var line in lines) line.HorizontalAlignment = HorizontalAlignment.Left;
        words.VerticalAlignment = VerticalAlignment.Center;
        return words;
    }

    private static Control Straight(IReadOnlyList<Control> rows, double gap) => Ui.Column(gap).With(c => c.Children.AddRange(rows));

    /// <summary>So geht jeder Controller in den Kopplungsmodus.</summary>
    private static StackPanel PadHints(double gap, Func<string, string, Control> one) => Ui.Column(gap).With(c => { foreach (var (name, how) in PadHelp) c.Children.Add(one(name, how)); });

    // ---------- Xbox: Radar links, Kacheln rechts ----------

    private Receiver RadioTiles(string title, string icon, bool blue)
    {
        var green = Color.Parse("#3DDC50");
        var finder = new Finder(Skin) { Width = 380, Height = 380 };
        var status = Ui.Text("", 25, Skin.Text, FontWeight.SemiBold, 460).With(t => (t.TextWrapping, t.MaxLines, t.TextAlignment, t.HorizontalAlignment) = (TextWrapping.Wrap, 3, TextAlignment.Center, HorizontalAlignment.Center));
        var left = Ui.Column(26, new Panel { Children = { finder, new Border { Width = 74, Height = 74, CornerRadius = new CornerRadius(37), Background = Ui.Brush(Color.Parse("#107C10")), Child = Ui.Icon(icon, 40, Colors.White) }.At(HorizontalAlignment.Center, VerticalAlignment.Center) } }, status);
        if (blue) left.Children.Add(new Border { Height = 1.5, Background = Ui.Brush(green, 0.35) });
        if (blue) left.Children.Add(PadHints(14, (name, how) => Names(Ui.Text(name, 21, Skin.Text, FontWeight.SemiBold), Ui.Text(how, 20, Skin.Muted, maxWidth: 460))));
        var card = new Border { Width = 540, CornerRadius = new CornerRadius(10), Background = Decor.Fade(Color.Parse("#F01D2A20"), Color.Parse("#F0141A16")), BorderBrush = Ui.Brush(green), BorderThickness = new Thickness(0, 5, 0, 0), Padding = new Thickness(40, 34), Child = left };
        var list = Ui.Column(14).With(l => l.Margin = new Thickness(6, 6, 6, 60));
        NavItem Tile(Spot s)
        {
            var item = Row(s, 520, 118);
            (item.BorderThickness, item.CornerRadius, item.Padding) = (new Thickness(4), new CornerRadius(8), new Thickness(14, 0, 22, 0));
            var wide = s.Bars > 0 ? 270 : s.On ? 330 : 370;
            var note = Ui.Text(s.Note, 20, Skin.Muted, maxWidth: wide);
            var box = new Border { Width = 78, Height = 78, CornerRadius = new CornerRadius(6), Background = Ui.Brush(s.On ? Skin.Accent : Color.Parse("#36413A")), Child = Ui.Icon(s.Icon, 42, Colors.White) };
            item.Child = new Panel { Children = { Ui.Row(18, box, Names(Ui.Text(s.Name, 24, Skin.Text, FontWeight.SemiBold, wide), note)).At(HorizontalAlignment.Left, VerticalAlignment.Center), Signs(s, Skin.Text).At(HorizontalAlignment.Right, VerticalAlignment.Center) } };
            item.Look = on => { item.Background = Ui.Brush(on ? Skin.Accent : Color.Parse("#232A25"), 0.96); item.BorderBrush = on ? Ui.Brush(Skin.Ring) : Brushes.Transparent; note.Foreground = Ui.Brush(on ? Colors.White : Skin.Muted); };
            item.Look(false);
            return item;
        }
        var right = Rolling(list);
        right.Margin = new Thickness(700, 116, 80, 90);
        return new([new Ambient(Skin), Ui.Text(title, 46, Skin.Text, Skin.TitleWeight).At(HorizontalAlignment.Left, VerticalAlignment.Top, new Thickness(100, 44, 0, 0)), card.At(HorizontalAlignment.Left, VerticalAlignment.Top, new Thickness(100, 128, 0, 0)), right], list, status, finder,
            head => Ui.Text(head, 26, Skin.Text, FontWeight.SemiBold).With(t => (t.HorizontalAlignment, t.Margin) = (HorizontalAlignment.Left, new Thickness(2, 10, 0, 0))), Tile,
            rows => new WrapPanel { ItemSpacing = 14, LineSpacing = 14 }.With(w => w.Children.AddRange(rows)));
    }

    // ---------- PS5: Lichtbahnen links, Glas rechts ----------

    private Receiver RadioGlass(string title, string icon, bool blue)
    {
        var finder = new Finder(Skin) { Width = 620, Height = 620 };
        var status = Ui.Text("", 28, Skin.Text, FontWeight.Medium, 640).With(t => (t.TextWrapping, t.MaxLines, t.TextAlignment, t.HorizontalAlignment) = (TextWrapping.Wrap, 3, TextAlignment.Center, HorizontalAlignment.Center));
        var orb = new Border { Width = 128, Height = 128, CornerRadius = new CornerRadius(64), Background = Decor.Fade(Color.Parse("#E07FB2FF"), Color.Parse("#E02A4FC8"), 0.6), BorderBrush = Ui.Brush(Colors.White, 0.5), BorderThickness = new Thickness(1.5), BoxShadow = BoxShadows.Parse("0 0 70 0 #903D6BFF"), Child = Ui.Icon(icon, 62, Colors.White) };
        var left = Ui.Column(4, new Panel { Children = { finder, orb.At(HorizontalAlignment.Center, VerticalAlignment.Center) } }, status);
        left.Width = 700;
        var list = Ui.Column(8).With(l => l.Margin = new Thickness(26, 20, 26, 40));
        if (blue) list.Tag = "pads";
        NavItem Pill(Spot s)
        {
            var item = Row(s, double.NaN, 92);
            (item.CornerRadius, item.Padding) = (new CornerRadius(24), new Thickness(18, 0, 30, 0));
            void Look(bool on)
            {
                var (strong, soft) = (on ? Skin.OnAccent : Skin.Text, on ? Color.Parse("#4A5164") : Skin.Muted);
                item.Background = on ? Brushes.White : Brushes.Transparent;
                item.Child = new Panel { Children = { Ui.Row(22, new Border { Width = 60, Height = 60, CornerRadius = new CornerRadius(30), Background = Ui.Brush(on ? Color.Parse("#2A4FC8") : Colors.White, on ? 1 : 0.12), Child = Ui.Icon(s.Icon, 32, Colors.White) }, Names(Ui.Text(s.Name, 27, strong, FontWeight.Medium, 520), Ui.Text(s.Note, 20, soft))).At(HorizontalAlignment.Left, VerticalAlignment.Center), Signs(s, strong).At(HorizontalAlignment.Right, VerticalAlignment.Center) } };
            }
            item.Look = Look;
            Look(false);
            return item;
        }
        var glass = new Border { Width = 900, CornerRadius = new CornerRadius(34), ClipToBounds = true, Background = Decor.Fade(Color.Parse("#D0262C3D"), Color.Parse("#D0141824"), 0.5), BorderBrush = Ui.Brush(Colors.White, 0.14), BorderThickness = new Thickness(1.5), Child = Rolling(list) };
        var layers = new List<Control> { new Ambient(Skin), Ui.Text(title, 50, Skin.Text, Skin.TitleWeight).At(HorizontalAlignment.Left, VerticalAlignment.Top, new Thickness(110, 60, 0, 0)), left.At(HorizontalAlignment.Left, VerticalAlignment.Top, new Thickness(130, 96, 0, 0)), glass.At(HorizontalAlignment.Right, VerticalAlignment.Stretch, new Thickness(0, 70, 100, 96)) };
        if (blue)
        {
            var hints = Ui.Row(44);
            foreach (var (name, how) in PadHelp) hints.Children.Add(Names(Ui.Text(name, 20, Skin.Text, FontWeight.Medium), Ui.Text(how, 18, Skin.Muted, maxWidth: 230).With(t => (t.TextWrapping, t.MaxLines) = (TextWrapping.Wrap, 2))).With(n => n.VerticalAlignment = VerticalAlignment.Top));
            layers.Add(hints.At(HorizontalAlignment.Left, VerticalAlignment.Bottom, new Thickness(110, 0, 0, 104)));
        }
        return new([.. layers], list, status, finder, head => Ui.Text(head, 23, Skin.Muted, FontWeight.Medium).With(t => (t.HorizontalAlignment, t.Margin) = (HorizontalAlignment.Left, new Thickness(18, 12, 0, 2))), Pill, rows => Straight(rows, 8));
    }

    // ---------- PS4: Wellen über die ganze Breite ----------

    private Receiver RadioBand(string title, string icon, bool blue)
    {
        var finder = new Finder(Skin) { Height = 300 };
        var status = Ui.Text("", 25, Skin.Text, FontWeight.Light, 760);
        var words = Names(Ui.Text(title, 50, Skin.Text, Skin.TitleWeight), status);
        words.Spacing = 8;
        var head = new Panel { Height = 300, Children = { finder, words.At(HorizontalAlignment.Left, VerticalAlignment.Top, new Thickness(100, 40, 0, 0)), Ui.Icon(icon, 110, Colors.White).At(HorizontalAlignment.Center, VerticalAlignment.Center) } };
        if (blue) head.Children.Add(PadHints(10, (name, how) => Names(Ui.Text(name, 21, Skin.Text), Ui.Text(how, 19, Color.Parse("#DCE9FB")))).At(HorizontalAlignment.Right, VerticalAlignment.Center, new Thickness(0, 0, 100, 0)));
        var list = Ui.Column(0).With(l => l.Margin = new Thickness(0, 0, 0, 80));
        NavItem Line(Spot s)
        {
            var item = Row(s, double.NaN, 88);
            (item.BorderThickness, item.Padding) = (new Thickness(0, 1.5), new Thickness(100, 0));
            item.Child = new Panel { Children = { Ui.Row(30, Ui.Icon(s.Icon, 44, Skin.Text), Ui.Text(s.Name, 29, Skin.Text, FontWeight.Light, 900)).At(HorizontalAlignment.Left, VerticalAlignment.Center), Ui.Row(34, Ui.Text(s.Note, 22, Color.Parse("#DCE9FB")), Signs(s, Skin.Text)).At(HorizontalAlignment.Right, VerticalAlignment.Center) } };
            item.Look = on => { item.Background = on ? Ui.Brush(Color.Parse("#1565C0"), 0.8) : Brushes.Transparent; item.BorderBrush = Ui.Brush(Colors.White, on ? 0.9 : 0.13); };
            item.Look(false);
            return item;
        }
        Control below = new Border { BorderBrush = Ui.Brush(Colors.White, 0.35), BorderThickness = new Thickness(0, 1.5, 0, 0), Background = Ui.Brush(Color.Parse("#0A2F6B"), 0.4), Child = Rolling(list) };
        Grid.SetRow(below, 1);
        return new([new Panel { Background = Decor.Fade(Skin.BgTop, Skin.BgBottom) }, new Grid { RowDefinitions = new RowDefinitions("Auto,*"), Margin = new Thickness(0, 0, 0, 70), ClipToBounds = true, Children = { head, below } }], list, status, finder,
            text => Ui.Text(text, 23, Color.Parse("#DCE9FB")).With(t => (t.HorizontalAlignment, t.Margin) = (HorizontalAlignment.Left, new Thickness(100, 18, 0, 10))), Line, rows => Straight(rows, 0));
    }

    // ---------- Switch: helles Blatt mit hüpfenden Funkbögen ----------

    private Receiver RadioSheet(string title, string icon, bool blue)
    {
        var finder = new Finder(Skin) { Width = 560, Height = 420 };
        var status = Ui.Text("", 26, Skin.Text, FontWeight.Medium, 560).With(t => (t.TextWrapping, t.MaxLines, t.TextAlignment, t.HorizontalAlignment) = (TextWrapping.Wrap, 3, TextAlignment.Center, HorizontalAlignment.Center));
        var badge = new Border { Width = 190, Height = 190, CornerRadius = new CornerRadius(95), Background = Brushes.White, BoxShadow = BoxShadows.Parse("0 8 26 0 #30000000"), Child = Ui.Icon(blue ? "pad" : icon, 104, Skin.Text) };
        var left = Ui.Column(14, new Panel { Children = { finder, badge.At(HorizontalAlignment.Center, VerticalAlignment.Center) } }, status);
        if (blue) left.Children.Add(PadHints(8, (name, how) => Ui.Column(0, Ui.Text(name, 20, Skin.Text, FontWeight.SemiBold).With(t => t.HorizontalAlignment = HorizontalAlignment.Center), Ui.Text(how, 19, Skin.Muted).With(t => t.HorizontalAlignment = HorizontalAlignment.Center))));
        var list = Ui.Column(0).With(l => l.Margin = new Thickness(8, 6, 22, 40));
        NavItem Line(Spot s)
        {
            var item = Row(s, double.NaN, 90);
            (item.BorderThickness, item.Padding, item.CornerRadius) = (new Thickness(4), new Thickness(20, 0, 26, 0), new CornerRadius(8));
            var name = Ui.Text(s.Name, 26, Skin.Text, FontWeight.Medium, 560);
            item.Child = new Panel { Children = { Ui.Row(22, Ui.Icon(s.Icon, 42, s.On ? Skin.Accent : Skin.Text), Names(name, Ui.Text(s.Note, 19, s.On ? Skin.Accent : Skin.Muted))).At(HorizontalAlignment.Left, VerticalAlignment.Center), Signs(s, s.On ? Skin.Accent : Skin.Text).At(HorizontalAlignment.Right, VerticalAlignment.Center) } };
            item.Look = on => { item.Background = on ? Brushes.White : Brushes.Transparent; item.BorderBrush = on ? Ui.Brush(Skin.Ring) : Brushes.Transparent; name.Foreground = Ui.Brush(on ? Skin.Accent : Skin.Text); };
            item.Look(false);
            return item;
        }
        var head = new Border { BorderBrush = Ui.Brush(Skin.Text, 0.75), BorderThickness = new Thickness(0, 0, 0, 2), Padding = new Thickness(44, 0, 44, 18), Child = Ui.Row(20, Ui.Icon(icon, 44, Skin.Text), Ui.Text(title, 36, Skin.Text, FontWeight.Medium)) };
        var body = new Grid { ColumnDefinitions = new ColumnDefinitions("660,*"), Children = { left.With(l => l.Margin = new Thickness(0, 20, 0, 0)), Rolling(list).With(r => { Grid.SetColumn(r, 1); r.Margin = new Thickness(20, 14, 60, 0); }) } };
        Grid.SetRow(body, 1);
        return new([new Panel { Background = Decor.Fade(Skin.BgTop, Skin.BgBottom) }, new Ambient(Skin), new Grid { RowDefinitions = new RowDefinitions("Auto,*"), Margin = new Thickness(60, 44, 60, 84), ClipToBounds = true, Children = { head, body } }], list, status, finder,
            text => Ui.Text(text, 22, Skin.Muted, FontWeight.Medium).With(t => (t.HorizontalAlignment, t.Margin) = (HorizontalAlignment.Left, new Thickness(24, 16, 0, 6))), Line,
            rows => Ui.Column(0).With(c => { foreach (var r in rows) { c.Children.Add(r); c.Children.Add(new Border { Height = 1.5, Background = Ui.Brush(Colors.Black, 0.10), Margin = new Thickness(18, 2) }); } }));
    }

    // ---------- Gameview: ein altes Radio, jedes Gerät ist ein Sender ----------

    private Receiver RadioCabinet(string title, string icon, bool blue)
    {
        var (dark, brass) = (Color.Parse("#2A1608"), Color.Parse("#E8B95A"));
        var finder = new Finder(Skin) { Width = 1010, Height = 190 };
        var status = Ui.Text("", 25, Color.Parse("#FFE9BE"), FontWeight.SemiBold, 1000).With(t => t.HorizontalAlignment = HorizontalAlignment.Center);
        // Lautsprecher aus Stoff mit Messingstreben
        var cloth = new Border { Width = 270, Height = 250, CornerRadius = new CornerRadius(18), Background = Decor.Fade(Color.Parse("#8A6A3C"), Color.Parse("#5B4322")), BorderBrush = Ui.Brush(dark), BorderThickness = new Thickness(5), ClipToBounds = true };
        cloth.Child = Ui.Row(28).With(r => { for (var i = 0; i < 7; i++) r.Children.Add(new Border { Width = 8, Background = Decor.Fade(brass, Color.Parse("#8C6420")) }); r.HorizontalAlignment = HorizontalAlignment.Center; });
        Control Knob(Control inside) => new Border { Width = 104, Height = 104, CornerRadius = new CornerRadius(52), Background = Decor.Fade(Color.Parse("#FFF0C8"), Color.Parse("#A06E22"), 0.7), BorderBrush = Ui.Brush(dark), BorderThickness = new Thickness(5), BoxShadow = BoxShadows.Parse("0 8 14 0 #A0000000"), Child = inside };
        var knobs = Ui.Column(26, Knob(Ui.Icon(icon, 52, dark)), Knob(new Border { Width = 7, Height = 44, CornerRadius = new CornerRadius(3), Background = Ui.Brush(dark), VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 6, 0, 0) }));
        var body = new Border
        {
            Width = 1660, Height = 330, CornerRadius = new CornerRadius(46, 46, 14, 14), Background = Decor.Fade(Color.Parse("#8A5426"), Color.Parse("#4A2A10")), BorderBrush = Ui.Brush(Color.Parse("#B77A3C")), BorderThickness = new Thickness(3), BoxShadow = BoxShadows.Parse("0 26 50 0 #B0000000"),
            Child = new Panel { Children = { cloth.At(HorizontalAlignment.Left, VerticalAlignment.Center, new Thickness(46, 0, 0, 0)), Ui.Column(20, new Border { CornerRadius = new CornerRadius(18), BorderBrush = Decor.Fade(Color.Parse("#FFF0C8"), Color.Parse("#8C6420")), BorderThickness = new Thickness(5), Child = finder }, status).At(HorizontalAlignment.Center, VerticalAlignment.Center, new Thickness(100, 0, 0, 0)), knobs.At(HorizontalAlignment.Right, VerticalAlignment.Center, new Thickness(0, 0, 60, 0)) } }
        };
        var shelf = Ui.Column(0, body.With(b => b.HorizontalAlignment = HorizontalAlignment.Center), Plank(1720, 24));
        var list = Ui.Column(10).With(l => l.Margin = new Thickness(8, 6, 8, 50));
        NavItem Card(Spot s)
        {
            var item = Row(s, 552, 100);
            (item.BorderThickness, item.CornerRadius, item.Padding) = (new Thickness(3), new CornerRadius(12), new Thickness(16, 0, 22, 0));
            void Look(bool on)
            {
                var (strong, soft) = (on ? Skin.OnAccent : Skin.Text, on ? Color.Parse("#4A3310") : Skin.Muted);
                item.Background = on ? Decor.Fade(Color.Parse("#FFD58A"), Color.Parse("#F0A03C")) : Ui.Brush(Skin.Panel);
                item.BorderBrush = on ? Ui.Brush(Color.Parse("#FFF0C8")) : Ui.Brush(Colors.White, 0.08);
                item.Child = new Panel { Children = { Ui.Row(18, Ui.Icon(s.Icon, 44, s.On && !on ? Skin.Accent : strong), Names(Ui.Text(s.Name, 25, strong, FontWeight.SemiBold, 330), Ui.Text(s.Note, 20, soft, maxWidth: 330))).At(HorizontalAlignment.Left, VerticalAlignment.Center), Signs(s, s.On && !on ? Skin.Accent : strong).At(HorizontalAlignment.Right, VerticalAlignment.Center) } };
            }
            item.Look = Look;
            Look(false);
            return item;
        }
        var heading = new Panel { Height = 96, Children = { Names(Ui.Text(blue ? "Dreh am Knopf, bis dein Controller zu hören ist" : "Such dir einen Sender", 23, Skin.Accent, FontWeight.SemiBold), Ui.Text(title, 46, Skin.Text, Skin.TitleWeight)).At(HorizontalAlignment.Left, VerticalAlignment.Center) } };
        if (blue)
        {
            var hints = Ui.Row(40);
            foreach (var (name, how) in PadHelp) hints.Children.Add(Names(Ui.Text(name, 20, Skin.Text, FontWeight.SemiBold), Ui.Text(how, 18, Skin.Muted)));
            heading.Children.Add(hints.At(HorizontalAlignment.Right, VerticalAlignment.Center));
        }
        Control below = Rolling(list);
        below.Margin = new Thickness(0, 22, 0, 0);
        Grid.SetRow(shelf, 1);
        Grid.SetRow(below, 2);
        return new([new Panel { Background = Decor.Fade(Color.Parse("#14302A"), Color.Parse("#070F0D")) }, new Ambient(Skin), new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,*"), RowSpacing = 14, Margin = new Thickness(100, 26, 100, 84), Children = { heading, shelf, below } }], list, status, finder,
            text => Ui.Text(text, 24, Skin.Accent, FontWeight.SemiBold).With(t => (t.HorizontalAlignment, t.Margin) = (HorizontalAlignment.Left, new Thickness(6, 6, 0, 0))), Card, rows => new WrapPanel { ItemSpacing = 14, LineSpacing = 14 }.With(w => w.Children.AddRange(rows)));
    }
}
