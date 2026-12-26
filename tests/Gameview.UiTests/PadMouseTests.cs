using Avalonia.Media;
using Avalonia.VisualTree;
using System.Collections.Immutable;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using Gameview.Core.Host;

namespace Gameview.UiTests;

/// <summary>Der Controller als Maus und die Tastatur für fremde Fenster.</summary>
public sealed class PadMouseTests
{
    private sealed class FakePointer : IPointer
    {
        public int X, Y, Up, Side;
        public string Log = "", Text = "";
        public void Move(int x, int y) { X += x; Y += y; }
        public void Press(MouseKey key, bool down) => Log += $"{key}{(down ? "+" : "-")} ";
        public void Wheel(int vertical, int horizontal) { Up += vertical; Side += horizontal; }
        public void Tap(SysKey key) => Log += key + " ";
        public void Type(string text) => Text += text;
    }

    private static ImmutableHashSet<PadAction> Held(params PadAction[] a) => [.. a];

    private static (PadMouse, FakePointer) Ready()
    {
        var p = new FakePointer();
        var m = new PadMouse(p);
        m.Start(Held(), default);
        return (m, p);
    }

    /// <summary>Eine Sekunde lang in Schritten von 8 Millisekunden.</summary>
    private static void Second(PadMouse m, PadFeel feel, params PadAction[] held) { for (var i = 0; i < 125; i++) m.Step(feel, Held(held), 0.008, 1); }

    [Fact]
    public void Der_Stick_bewegt_den_Zeiger_fein_und_schnell()
    {
        var (m, p) = Ready();
        Second(m, new PadFeel { LeftX = 1 });
        Assert.InRange(p.X, 1450, 1510);
        Assert.Equal(0, p.Y);
        var fast = p.X;

        // Leichter Ausschlag: langsam genug für kleine Knöpfe, aber er bewegt sich
        p.X = 0;
        Second(m, new PadFeel { LeftX = 0.3 });
        Assert.InRange(p.X, 15, 90);

        // Der linke Trigger bremst
        p.X = 0;
        Second(m, new PadFeel { LeftX = 1, L = 1 });
        Assert.InRange(p.X, fast * 0.26, fast * 0.3);

        // Schräg ist nicht schneller als gerade
        (p.X, p.Y) = (0, 0);
        Second(m, new PadFeel { LeftX = 0.95, LeftY = 0.95 });
        Assert.InRange(Math.Sqrt(p.X * p.X + p.Y * p.Y), fast * 0.95, fast * 1.05);

        // In Ruhe wandert nichts, auch wenn der Stick leicht neben der Mitte steht
        (p.X, p.Y) = (0, 0);
        Second(m, new PadFeel { LeftX = 0.1 });
        Assert.Equal((0, 0), (p.X, p.Y));
    }

    [Fact]
    public void Auf_dem_grossen_Bildschirm_ist_der_Zeiger_im_Verhaeltnis_gleich_schnell()
    {
        var (m, p) = Ready();
        for (var i = 0; i < 125; i++) m.Step(new PadFeel { LeftX = 1 }, Held(), 0.008, 2);
        Assert.InRange(p.X, 2900, 3020);
    }

    [Fact]
    public void Tasten_klicken_ziehen_und_scrollen()
    {
        var (m, p) = Ready();
        m.Step(default, Held(PadAction.Confirm), 0.008, 1);
        m.Step(new PadFeel { LeftX = 1 }, Held(PadAction.Confirm), 0.008, 1); // gehalten: ziehen
        m.Step(default, Held(), 0.008, 1);
        m.Step(default, Held(PadAction.Favorite), 0.008, 1);
        m.Step(default, Held(), 0.008, 1);
        Assert.Equal("Left+ Left- Right+ Right- ", p.Log);
        p.Log = "";
        m.Step(default, Held(PadAction.Back), 0.008, 1);
        m.Step(default, Held(PadAction.Back), 0.008, 1);
        m.Step(default, Held(PadAction.System), 0.008, 1);
        m.Step(default, Held(PadAction.NextTab), 0.008, 1);
        Assert.Equal("Escape Enter Tab ", p.Log);

        Second(m, new PadFeel { RightY = 1 });
        Assert.InRange(p.Up, -1700, -1600);
        Assert.Equal(0, p.Side);
        Assert.Equal(0, p.Up % 30);
    }

    [Fact]
    public void Steuerkreuz_sind_Pfeiltasten_mit_Wiederholung()
    {
        var (m, p) = Ready();
        m.Step(new PadFeel { Cross = (0, 1) }, Held(PadAction.Down), 0.008, 1);
        Assert.Equal("Down ", p.Log);
        for (var i = 0; i < 90; i++) m.Step(new PadFeel { Cross = (0, 1) }, Held(PadAction.Down), 0.008, 1);
        Assert.InRange(p.Log.Split(' ').Length - 1, 3, 5);
    }

    [Fact]
    public void Touchfeld_bewegt_und_klickt()
    {
        var (m, p) = Ready();
        m.Step(new PadFeel { Touch = (0.2, 0.5) }, Held(), 0.008, 1);
        Assert.Equal(0, p.X); // Auflegen allein bewegt nichts
        m.Step(new PadFeel { Touch = (0.3, 0.5) }, Held(), 0.008, 1);
        Assert.InRange(p.X, 129, 130);
        var x = p.X;
        m.Step(default, Held(), 0.008, 1);
        m.Step(new PadFeel { Touch = (0.9, 0.5) }, Held(), 0.008, 1); // neu aufgesetzt: kein Sprung
        Assert.Equal(x, p.X);
        m.Step(new PadFeel { Touch = (0.9, 0.5), TouchClick = true }, Held(), 0.008, 1);
        m.Step(new PadFeel { Touch = (0.9, 0.5) }, Held(), 0.008, 1);
        Assert.Equal("Left+ Left- ", p.Log);
    }

    [Fact]
    public void Der_Druck_vom_Verlassen_klickt_nicht_und_nichts_bleibt_haengen()
    {
        var p = new FakePointer();
        var m = new PadMouse(p);
        m.Start(Held(PadAction.Confirm), default); // „Zum Desktop“ ist noch gedrückt
        m.Step(default, Held(PadAction.Confirm), 0.008, 1);
        Assert.Equal("", p.Log);
        m.Step(default, Held(), 0.008, 1);
        m.Step(default, Held(PadAction.Confirm), 0.008, 1);
        Assert.Equal("Left+ ", p.Log);
        m.Stop(); // mitten im Ziehen zurück zu Gameview
        Assert.Equal("Left+ Left- ", p.Log);
        Assert.False(m.Step(new PadFeel { LeftX = 1 }, Held(), 0.008, 1));
        Assert.Equal(0, p.X);
    }

    [Theory]
    [InlineData(true, false, true, SessionPhase.Idle, false, false, true)] // auf dem Desktop
    [InlineData(true, false, true, SessionPhase.Starting, false, false, true)] // der Launcher will etwas wissen
    [InlineData(true, false, true, SessionPhase.Running, false, false, false)] // im Spiel nie von selbst
    [InlineData(true, false, true, SessionPhase.Running, true, true, true)] // außer man will es so
    [InlineData(true, false, true, SessionPhase.Idle, false, true, false)] // etwas anderes füllt den Schirm
    [InlineData(true, true, true, SessionPhase.Idle, false, false, false)] // Gameview ist vorne
    [InlineData(true, false, false, SessionPhase.Idle, false, false, false)] // man sitzt an Maus und Tastatur
    [InlineData(false, false, true, SessionPhase.Idle, true, false, false)] // ausgeschaltet
    public void Maus_nur_ausserhalb_von_Spielen(bool enabled, bool front, bool sofa, SessionPhase phase, bool forced, bool fullscreen, bool wanted) =>
        Assert.Equal(wanted, Pilot.Wanted(enabled, front, sofa, phase, forced, fullscreen));

    [Theory, MemberData(nameof(UiTests.Skins), MemberType = typeof(UiTests))]
    public Task Tastatur_schreibt_in_fremde_Fenster(string skin) => UiTests.OnStage(async () =>
    {
        var p = new FakePointer();
        var board = new TypeBoard(Skin.Get(skin), GlyphSet.Xbox, p);
        var window = new Window { Width = 1920, Height = 1080, Content = board };
        window.Show();
        await Task.Delay(50);
        Dispatcher.UIThread.RunJobs();
        board.Begin();
        var closed = 0;
        board.Closed += () => closed++;
        void Press(params PadAction[] all) { foreach (var a in all) { board.Handle(a); Dispatcher.UIThread.RunJobs(); } }

        Assert.Equal("g", board.Current!.Key);
        Press(PadAction.Confirm, PadAction.PrevTab);
        Assert.Equal("G", board.Current!.Key); // Auswahl bleibt auf derselben Taste
        Press(PadAction.Confirm); // Großbuchstabe gilt einmal
        Assert.Equal("g", board.Current!.Key);
        Press(PadAction.Right, PadAction.Confirm, PadAction.Menu);
        Press(PadAction.NextTab);
        Assert.Equal("²", board.Current!.Key); // dieselbe Stelle auf der Zeichenseite
        Press(PadAction.Confirm, PadAction.NextTab, PadAction.Favorite, PadAction.NextFilter);
        Assert.Equal("gGh ", p.Text[..4]);
        Assert.Equal(5, p.Text.Length);
        Assert.Equal("Back Tab ", p.Log);

        // Jede Taste ist mit dem Steuerkreuz erreichbar
        Press(PadAction.Down, PadAction.Down);
        Assert.Contains(board.Current!.Key, new[] { "Leerzeichen", "Nächstes Feld" });
        Press(PadAction.System);
        Assert.Equal((1, "Back Tab Enter "), (closed, p.Log));
        window.Close();
    });

    [Fact]
    public void Bildschirm_wird_wiedergefunden_oder_ersetzt()
    {
        MainView.Place Desk(int x, bool primary) => new("DELL", new PixelRect(x, 0, 2560, 1440), primary, 1);
        var tv = new MainView.Place("LG TV", new PixelRect(-3840, 0, 3840, 2160), false, 2);
        var (left, right) = (Desk(0, true), Desk(2560, false));
        Assert.Same(left, MainView.PickScreen([tv, left, right], null));
        Assert.Same(tv, MainView.PickScreen([left, tv, right], tv.Key));
        Assert.Same(right, MainView.PickScreen([left, tv, right], right.Key)); // zwei gleiche unterscheidet der Platz
        Assert.Same(tv, MainView.PickScreen([left, tv], "LG TV|2560,0")); // in Windows anders angeordnet
        Assert.Same(left, MainView.PickScreen([left, right], tv.Key)); // Fernseher ist aus
        Assert.Null(MainView.PickScreen([], tv.Key));
    }
}

/// <summary>Speicherplatz und Löschen in der Oberfläche.</summary>
public sealed partial class UiTests
{
    [Theory, MemberData(nameof(Skins))]
    public Task Speicherplatz_zeigt_Laufwerke_und_loescht_erst_nach_Rueckfrage(string skin) => Run(async (v, w) =>
    {
        v.ShowStorage();
        await Settle();
        Assert.Equal("demo:4", v.Nav.Current!.Key); // das größte auf C:
        Press(v, PadAction.NextTab);
        Assert.Equal("demo:2", v.Nav.Current!.Key); // das größte auf D:
        // Jedes Spiel ist mit dem Steuerkreuz erreichbar
        var all = v.Nav.Items().Select(i => i.Key).ToHashSet();
        Assert.Equal(11, all.Count);
        var seen = new HashSet<string> { v.Nav.Current!.Key };
        for (var queue = new Queue<string>(seen); queue.TryDequeue(out var key);)
            foreach (var dir in new[] { PadAction.Up, PadAction.Down, PadAction.Left, PadAction.Right })
            {
                v.Nav.FocusKey(key);
                Press(v, dir);
                if (seen.Add(v.Nav.Current!.Key)) queue.Enqueue(v.Nav.Current!.Key);
            }
        Assert.Equal(all, seen);
        v.Nav.FocusKey("demo:0");
        Press(v, PadAction.Confirm);
        Choose(v, "Deinstallieren");
        Assert.Contains(v.Nav.Items(), i => i.Key == "Behalten");
        Choose(v, "Behalten");
        Assert.Equal("demo:0", v.Nav.Current!.Key); // zurück in der Übersicht
        Press(v, PadAction.Back);
        Assert.False(v.HasOverlay);
    }, skin);

    [Theory, InlineData(1), InlineData(2), InlineData(7), InlineData(22)]
    public void Kachelkarte_ist_lueckenlos_und_lesbar(int count)
    {
        var sizes = Enumerable.Range(0, count).Select(i => Math.Max(1.0 / (i + 1), 0.09)).ToList();
        var area = new Rect(0, 0, 1720, 640);
        var spots = MainView.Treemap(sizes, area);
        Assert.Equal(count, spots.Count);
        Assert.Equal(area.Width * area.Height, spots.Sum(s => s.Width * s.Height), 1.0);
        Assert.All(spots, s => Assert.True(area.Inflate(0.01).Contains(s) && s.Width > 95 && s.Height > 80, $"{s}"));
        for (var i = 0; i < count; i++) Assert.Equal(sizes[i] / sizes.Sum(), spots[i].Width * spots[i].Height / area.Width / area.Height, 0.001);
        Assert.DoesNotContain(spots, a => spots.Any(b => a != b && a.Deflate(0.01).Intersects(b.Deflate(0.01))));
    }
}

/// <summary>Größere Schrift und weniger Bewegung.</summary>
public sealed partial class UiTests
{
    [Theory, MemberData(nameof(Skins))]
    public Task Groessere_Schrift_waechst_sofort_und_laesst_nichts_verschwinden(string skin) => Run(async (v, w) =>
    {
        v.Open(3);
        await Settle();
        double SizeOf(string text) => v.GetVisualDescendants().OfType<TextBlock>().First(t => t.Text == text && t.IsEffectivelyVisible).FontSize;
        var before = SizeOf("Jedes Spiel ein Spalt, der sich öffnet");
        v.Nav.FocusKey("Größere Schrift");
        Press(v, PadAction.Confirm);
        await Settle();
        Assert.True(v.Model.Config.LargeText);
        Assert.Equal("Größere Schrift", v.Nav.Current!.Key); // der Fokus bleibt
        Assert.True(SizeOf("Jedes Spiel ein Spalt, der sich öffnet") >= before * 1.2);
        // Was vergrößert nicht passt, bleibt lieber klein als abgeschnitten
        w.Content = new StackPanel { Children = { Ui.Text("Ein ziemlich langer Name", 20, Colors.White, maxWidth: 235), Ui.Text("Kurz", 20, Colors.White, maxWidth: 235) } };
        w.UpdateLayout();
        Assert.Equal([20.0, 25.0], ((StackPanel)w.Content).Children.OfType<TextBlock>().Select(t => Math.Round(t.FontSize)));
    }, skin);

    [Theory, MemberData(nameof(Skins))]
    public Task Weniger_Bewegung_haelt_alles_still(string skin) => Run(async (v, w) =>
    {
        v.Open(3);
        await Settle();
        v.Nav.FocusKey("Weniger Bewegung");
        Press(v, PadAction.Confirm);
        await Settle();
        Assert.True(Ui.Calm);
        // Der Rahmen springt sofort ans Ziel und atmet nicht
        Press(v, PadAction.Down);
        await Settle(80);
        await Settle(80);
        var item = v.Nav.Current!;
        var at = item.TranslatePoint(default, v.Glow)!.Value;
        Assert.InRange(v.Glow.Shown!.Value.X, at.X - 1, at.X + 1);
        // Keine Startanimation und kein Ruhemodus
        v.PlayBoot();
        v.Touched(DateTime.UtcNow.AddHours(-3));
        v.WatchIdle();
        await Settle();
        Assert.Empty(v.GetVisualDescendants().OfType<BootFx>());
        Assert.Empty(v.GetVisualDescendants().OfType<LightShow>());
        // Zwei Bilder kurz nacheinander sind gleich. Umspringen darf etwas, etwa die Uhr, aber es muss zur Ruhe kommen
        v.Open(0);
        for (var i = 0; i < 6; i++) await Settle(60);
        byte[] Picture() { using var f = w.CaptureRenderedFrame()!; using var m = new MemoryStream(); f.Save(m, new Avalonia.Media.Imaging.PngBitmapEncoderOptions()); return m.ToArray(); }
        var still = false;
        for (var i = 0; i < 12 && !still; i++)
        {
            var one = Picture();
            await Settle(400);
            still = one.AsSpan().SequenceEqual(Picture());
        }
        Assert.True(still);
        v.Launch(v.Model.Games[0]); // auch die Startbühne kommt ohne Bewegung aus
        await Settle();
        v.Model.Session.StopWatching();
    }, skin);
}

public sealed partial class UiTests
{
    /// <summary>Spielt Microsoft und Xbox nach: Der Code gilt nach der ersten Nachfrage als eingetippt.</summary>
    private sealed class XboxNet : HttpMessageHandler
    {
        public bool Typed { get; set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken cancel)
        {
            await Task.Yield();
            var url = r.RequestUri!.ToString();
            var (code, text) = url switch
            {
                _ when url.EndsWith("/devicecode") => (200, "{\"user_code\":\"H7KQ2MXT\",\"device_code\":\"D\",\"verification_uri\":\"https://www.microsoft.com/link\",\"interval\":1}"),
                _ when url.EndsWith("/token") => Typed ? (200, "{\"access_token\":\"a\",\"refresh_token\":\"r\"}") : (400, "{\"error\":\"authorization_pending\"}"),
                _ when url.Contains("user.auth") => (200, "{\"Token\":\"u\"}"),
                _ => (200, "{\"Token\":\"x\",\"DisplayClaims\":{\"xui\":[{\"gtg\":\"Spielerin\",\"xid\":\"9\",\"uhs\":\"h\"}]}}")
            };
            return new HttpResponseMessage((System.Net.HttpStatusCode)code) { Content = new StringContent(text) };
        }
    }

    [Theory, MemberData(nameof(Skins))]
    public Task Bei_Xbox_anmelden_mit_Code(string skin) => Run(async (v, w) =>
    {
        async Task Until(Func<bool> ok) { for (var i = 0; i < 200 && !ok(); i++) await Settle(50); Assert.True(ok()); }
        bool Shown(string text) => v.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == text);
        var net = new XboxNet();
        v.Model.Xbox = new Core.Online.XboxLive(null, net);
        Assert.Equal("Anmelden", v.XboxState); // in der Demo ohne Umweg über die eigene Nummer
        v.Model.Store.Update(c => c.XboxApp = "1234abcd-12ab-34cd-56ef-1234567890ab");

        // Abbrechen räumt auf
        v.XboxAccount();
        await Until(() => Shown("H7KQ2MXT"));
        Press(v, PadAction.Back);
        Assert.False(v.HasOverlay);

        v.XboxAccount();
        await Until(() => Shown("H7KQ2MXT"));
        net.Typed = true;
        await Until(() => !v.HasOverlay);
        Assert.Equal("Spielerin", v.XboxState);
        Choose2(v, "Abmelden");
        Assert.Equal("Anmelden", v.XboxState);

        void Choose2(MainView view, string key) { view.XboxAccount(); Choose(view, key); }
    }, skin);
}

public sealed partial class UiTests
{
    /// <summary>In echter Zeit warten, bis etwas eingetreten ist.</summary>
    private static async Task Soon(Func<bool> ok) { for (var i = 0; i < 200 && !ok(); i++) await Settle(50); Assert.True(ok()); }
    private static bool Reads(MainView v, string text) => v.GetVisualDescendants().OfType<TextBlock>().Any(t => t.IsEffectivelyVisible && t.Text == text);

    [Theory, MemberData(nameof(Skins))]
    public Task Bluetooth_koppeln_und_entkoppeln(string skin) => Run(async (v, w) =>
    {
        v.ShowBluetooth();
        await Soon(() => Reads(v, "Tastatur K380"));
        Assert.True(Reads(v, "1 Gerät verbunden"));
        Choose(v, "blue:3");
        await Soon(() => Reads(v, "2 Geräte verbunden"));
        Assert.Equal("blue:3", v.Nav.Current!.Key); // der Fokus wandert mit in die andere Gruppe
        // Bei der Tastatur muss die Zahl stimmen
        Choose(v, "blue:5");
        await Soon(() => Reads(v, "Steht auf „Tastatur K380“ auch 482913?"));
        Choose(v, "Nein");
        await Soon(() => Reads(v, "Tastatur K380: Das hat nicht geklappt. Ist das Gerät noch bereit?"));
        Choose(v, "blue:3", "Entkoppeln", "Entkoppeln");
        await Soon(() => Reads(v, "1 Gerät verbunden"));
        Press(v, PadAction.Back);
        Assert.False(v.HasOverlay);

        ((DemoBluetooth)v.Model.NewBluetooth()!).State = AirState.Off;
        v.ShowBluetooth();
        await Soon(() => Reads(v, "Bluetooth ist aus"));
        Choose(v, "on");
        await Soon(() => Reads(v, "1 Gerät verbunden"));
        Press(v, PadAction.Back);
    }, skin);

    [Theory, MemberData(nameof(Skins))]
    public Task WLAN_verbinden_mit_Passwort(string skin) => Run(async (v, w) =>
    {
        v.ShowWifi();
        await Soon(() => Reads(v, "Verbunden mit Wohnzimmer"));
        Choose(v, "wifi:Nachbarn oben");
        v.TypeText("kurz");
        Press(v, PadAction.Confirm);
        await Soon(() => Reads(v, "Ein WLAN-Passwort hat mindestens 8 Zeichen"));
        Choose(v, "wifi:Nachbarn oben");
        v.TypeText("falsches-wort");
        Press(v, PadAction.Confirm);
        await Soon(() => Reads(v, "Keine Verbindung mit „Nachbarn oben“. Stimmt das Passwort?"));
        Choose(v, "wifi:Nachbarn oben");
        v.TypeText("gameview");
        Press(v, PadAction.Confirm);
        await Soon(() => Reads(v, "Verbunden mit Nachbarn oben"));
        Assert.Equal("Nachbarn oben", v.WifiName);
        Choose(v, "wifi:Nachbarn oben", "Netz vergessen");
        await Soon(() => Reads(v, "Nicht verbunden"));
        Choose(v, "wifi:Café am Eck", "Verbinden");
        await Soon(() => Reads(v, "Verbunden mit Café am Eck"));
        Press(v, PadAction.Back);
        Assert.False(v.HasOverlay);
    }, skin);
}
