using Avalonia;
using System.Diagnostics;
using Gameview.Capture;
using Gameview.Core;
using Gameview.Core.Host;
using Gameview.Core.Library;
using Gameview.Core.Online;

namespace Gameview;

/// <summary>
/// Prüft auf dem echten System die Teile, die sich nicht nachstellen lassen:
/// Gameview --selftest ergebnis.txt [spiel] [argumente]
/// </summary>
internal static class SelfTest
{
    /// <summary>Erzeugt einen Ton als WAV und M4A und liest ihn wie Titelmusik wieder ein.</summary>
    private static void CheckMusic(Action<string, bool, object?> check)
    {
        var dir = Directory.CreateTempSubdirectory("gameview").FullName;
        try
        {
            var wav = Path.Combine(dir, "ton.wav");
            File.WriteAllBytes(wav, Sounds.Get("ps5", Sfx.Boot));
            var m4a = Path.Combine(dir, "ton.m4a");
            try { using var source = new NAudio.Wave.WaveFileReader(wav); NAudio.Wave.MediaFoundationEncoder.EncodeToAac(source, m4a); }
            catch (Exception e) when (e is System.Runtime.InteropServices.ExternalException or InvalidOperationException) { m4a = wav; } // Wine kann kein AAC schreiben
            foreach (var file in new[] { wav, m4a }.Distinct())
            {
                using var reader = MusicPlayer.Open(file);
                var samples = new float[(int)(reader.WaveFormat.SampleRate * reader.WaveFormat.Channels * reader.TotalTime.TotalSeconds * 2.5)];
                var read = new MusicPlayer.Loop(reader).Read(samples, 0, samples.Length);
                check("Musik " + Path.GetExtension(file), read == samples.Length && samples.Skip(samples.Length * 3 / 5).Any(s => Math.Abs(s) > 0.02f), $"{read} Werte in Schleife");
            }
        }
        finally { try { Directory.Delete(dir, true); } catch (IOException) { } }
    }

    /// <summary>Schreibt Clips mit bekannten Farben, liest sie wieder und nimmt danach den echten Bildschirm auf.</summary>
    private static void CheckCapture(Action<string, bool, object?> check, List<string> log)
    {
        var dir = Directory.CreateTempSubdirectory("gameview").FullName;
        const int w = 640, h = 360;
        // Oben rot, unten blau: so fallen vertauschte Farben und ein Bild auf dem Kopf auf
        var pixels = new byte[w * h * 4];
        for (var i = 0; i < w * h; i++) { pixels[i * 4 + (i < w * h / 2 ? 2 : 0)] = 230; pixels[i * 4 + 3] = 255; }
        string Look(string file)
        {
            using var player = new ClipPlayer(file, false);
            var image = new byte[player.Width * player.Height * 4];
            var frames = 0;
            var good = true;
            while (player.Read(image) is not null)
            {
                frames++;
                int top = (player.Width * (player.Height / 4) + player.Width / 2) * 4, low = (player.Width * (player.Height * 3 / 4) + player.Width / 2) * 4;
                good &= image[top + 2] > 180 && image[top] < 60 && image[low] > 180 && image[low + 2] < 60;
            }
            return $"{player.Width}x{player.Height}, {frames} Bilder, {player.Length.TotalSeconds:N1}s, Farben {(good && frames > 0 ? "richtig" : "falsch")}";
        }
        try
        {
            var step = TimeSpan.FromSeconds(1 / 30.0);
            var file = Path.Combine(dir, "a.mp4");
            using (var writer = new ClipWriter(file, w, h, 30, true, null))
                for (var i = 0; i < 60; i++) { writer.Frame(pixels, w, step * i, step); writer.Sound(new short[ClipWriter.Rate / 30 * 2]); }
            var seen = Look(file);
            check("Clip über den Arbeitsspeicher", seen.Contains("richtig") && seen.Contains("2,0") | seen.Contains("2.0"), seen);

            try
            {
                using var device = ScreenGrab.NewDevice(null);
                file = Path.Combine(dir, "b.mp4");
                using (var writer = new ClipWriter(file, w, h, 30, false, device))
                    for (var i = 0; i < 30; i++)
                        unsafe
                        {
                            fixed (byte* p = pixels)
                            {
                                using var texture = device.CreateTexture2D(new Vortice.Direct3D11.Texture2DDescription
                                {
                                    Width = w, Height = h, MipLevels = 1, ArraySize = 1, Format = Vortice.DXGI.Format.B8G8R8A8_UNorm, SampleDescription = new(1, 0),
                                    BindFlags = Vortice.Direct3D11.BindFlags.RenderTarget | Vortice.Direct3D11.BindFlags.ShaderResource
                                }, new Vortice.Direct3D11.SubresourceData((nint)p, w * 4));
                                writer.Frame(texture, step * i, step);
                            }
                        }
                log.Add("INFO   Clip über die Grafikkarte: " + Look(file));
            }
            catch (Exception e) when (e is SharpGen.Runtime.SharpGenException or InvalidOperationException) { log.Add("INFO   Clip über die Grafikkarte geht hier nicht: " + e.Message); }

            using var recorder = new Recorder(() => 0);
            using (var direct = ScreenGrab.Open(0)) log.Add($"INFO   Bildschirm mitlesen: {(direct is null ? "nicht möglich" : $"{direct.Width}x{direct.Height}")}");
            var shot = recorder.Shot();
            check("Screenshot", shot.Wait(8000) && shot.Result is { Width: > 100 }, shot.IsCompletedSuccessfully ? $"{shot.Result?.Width}x{shot.Result?.Height}" : "keine Antwort");
            string? error = "keine Antwort";
            using var done = new ManualResetEventSlim();
            recorder.ClipDone += (_, e) => { error = e; done.Set(); };
            recorder.Measure = true;
            file = Path.Combine(dir, "c.mp4");
            recorder.Start(file, true);
            Thread.Sleep(2500);
            recorder.Stop();
            done.Wait(8000);
            log.Add($"INFO   Aufnahme (Farben des Bildschirms zählen nicht): {error ?? Look(file)}, {recorder.Fps:N0} FPS");
            log.Add($"INFO   Tonausgänge: {string.Join(", ", AudioOutputs.List().Select(o => o.Name))}; Grafikkarte: {(ScreenGrab.MainGpu() is { } gpu ? Hardware.GpuTemperature(gpu)?.ToString("N0") ?? "ohne Temperatur" : "keine")}");
            Hardware.GpuUsage();
            log.Add($"INFO   Auslastung der Grafikkarte: {Hardware.GpuUsage()?.ToString("N0") ?? "unbekannt"}");
        }
        finally { try { Directory.Delete(dir, true); } catch (IOException) { } }
    }

    /// <summary>Bewegt den echten Mauszeiger, klickt in ein eigenes Fenster und schreibt hinein, so wie der Controller in ein Anmeldefenster.</summary>
    private static void CheckPointer(Action<string, bool, object?> check, List<string> log)
    {
        // Ein eigener Durchlauf, damit auch Klicks und Tasten von Windows ankommen
        void Wait(int ms)
        {
            var frame = new Avalonia.Threading.DispatcherFrame();
            Avalonia.Threading.DispatcherTimer.RunOnce(() => frame.Continue = false, TimeSpan.FromMilliseconds(ms));
            Avalonia.Threading.Dispatcher.UIThread.PushFrame(frame);
        }
        var pointer = new WindowsPointer();
        WindowsPointer.Put(200, 200);
        pointer.Move(40, 25);
        check("Mauszeiger bewegt", WindowsPointer.Where == (240, 225), WindowsPointer.Where);
        var field = new Avalonia.Controls.TextBox { FontSize = 30 };
        var window = new Avalonia.Controls.Window { Width = 500, Height = 220, Position = new PixelPoint(100, 100), Content = field, Topmost = true };
        window.Show();
        window.Activate();
        var halo = new PointerHalo(Skin.All[0]);
        halo.Show();
        halo.Follow(false);
        Wait(500);
        pointer.Press(MouseKey.Left, true);
        pointer.Press(MouseKey.Left, false);
        Wait(200);
        pointer.Type("Größe@1");
        pointer.Tap(SysKey.Back);
        Wait(400);
        var there = halo.Position + new PixelVector((int)(60 * halo.RenderScaling), (int)(60 * halo.RenderScaling));
        check("Ring um den Zeiger", Math.Abs(there.X - 240) < 3 && Math.Abs(there.Y - 225) < 3, there);
        log.Add($"INFO   Geschrieben: „{field.Text}“, Zeiger sichtbar: {WindowsPointer.Visible}, Vollbild vorne: {WindowsTools.FullscreenApp()}, Bildschirme: {string.Join(", ", MainView.Places(window.Screens).Select(p => $"{p.Key} {p.Area.Size}"))}");
        halo.Close();
        window.Close();
    }

    /// <summary>Fragt die echten Dienste. Nur zur Ansicht, weil sie auch mal ausfallen dürfen.</summary>
    private static async Task CheckOnline(List<string> log)
    {
        var info = new GameInfoService(null);
        using var http = new HttpClient();
        foreach (var title in new[] { "Hades", "Celeste", "The Witcher 3: Wild Hunt", "Stardew Valley", "Fortnite" })
        {
            var g = new Game { Id = "epic:" + title, Store = "Epic Games", Title = title, Launch = LaunchKind.Uri, LaunchTarget = "" };
            await info.LoadArt(g);
            var music = await info.LoadMusic(g, true);
            log.Add($"NETZ   {title} | {g.CoverImage} | {g.HeroImage} | {info.Get(g)?.Description?.Length} Zeichen | {info.Get(g)?.MusicTitle} {music}");
            foreach (var url in new[] { g.CoverImage, g.HeroImage }.OfType<string>()) log.Add($"NETZ   Bild {(int)(await http.GetAsync(url)).StatusCode}");
            if (music is null) continue;
            try
            {
                using var reader = MusicPlayer.Open(music);
                log.Add($"NETZ   Musik lesbar: {reader.TotalTime.TotalSeconds:N0}s, {new MusicPlayer.Loop(reader).Read(new float[88200], 0, 88200)} Werte");
            }
            catch (Exception e) { log.Add("NETZ   Musik nicht lesbar: " + e.Message); }
        }
        var profile = await Web.Get("https://steamcommunity.com/profiles/76561197960287930/?xml=1");
        log.Add($"NETZ   Steam-Profil: {(profile is null ? "keine Antwort" : SteamFriends.ReadProfile(profile, new Friend(1, "?")))}");
        var friends = await Web.Get("https://steamcommunity.com/profiles/76561197960435530/friends/");
        log.Add($"NETZ   Steam-Freundesliste: {SteamFriends.ReadFriendsPage(friends).Count}");
    }

    public static int Run(string[] args)
    {
        var files = args.Where(a => !a.StartsWith("--")).ToArray();
        var log = new List<string>();
        var failed = false;
        void Check(string name, bool ok, object? detail = null)
        { failed |= !ok; log.Add($"{(ok ? "OK    " : "FEHLER")} {name}  {detail}"); }

        try
        {
            var system = new RealSystem();
            var store = new ConfigStore(null);
            var scan = GameLibrary.Scan(GameLibrary.DefaultScanners(store.Data), store.Data);
            Check("Suche ohne Fehler", scan.Errors.Count == 0, string.Join("; ", scan.Errors));
            foreach (var g in scan.Games) log.Add($"SPIEL  {g.Id} | {g.Title} | {g.LaunchTarget} {g.LaunchArgs}");

            WindowsTools.CpuUsage();
            Thread.Sleep(300);
            Check("CPU", WindowsTools.CpuUsage() is >= 0 and <= 100, WindowsTools.CpuUsage());
            Check("RAM", WindowsTools.Memory() is { TotalGb: > 0.5 }, WindowsTools.Memory());
            Check("Eigener Pfad", string.Equals(system.PathOf(Environment.ProcessId), Environment.ProcessPath, StringComparison.OrdinalIgnoreCase), system.PathOf(Environment.ProcessId));
            if (OperatingSystem.IsWindows()) Check("Symbol", WindowsTools.ExtractIcon(Environment.ProcessPath!) is { Pixels: var px } && px.Any(b => b != 0));

            var plan = system.GetPowerPlan();
            log.Add($"INFO   Energieplan {plan}");
            var optimizer = new Optimizer(system, store);
            optimizer.Sync(true);
            log.Add("INFO   " + string.Join(", ", optimizer.Actions));
            optimizer.Sync(false);
            Check("Energieplan wiederhergestellt", system.GetPowerPlan() == plan, system.GetPowerPlan());

            if (OperatingSystem.IsWindows())
            {
                // Eigener Energiemodus und Effizienzmodus eines Testprozesses: setzen und zurücknehmen
                var mode = system.GetPowerMode();
                log.Add($"INFO   Energiemodus {mode}, umschaltbar: {mode is { } m && system.SetPowerMode(Optimizer.BestPerformance) && system.SetPowerMode(m)}");
                using var helper = Process.Start(new ProcessStartInfo("cmd.exe", "/c pause") { CreateNoWindow = true, UseShellExecute = false, RedirectStandardInput = true })!;
                log.Add($"INFO   Effizienzmodus an {system.Throttle(helper.Id, true)}, aus {system.Throttle(helper.Id, false)}");
                Check("Priorität", system.SetPriority(helper.Id, ProcessPriorityClass.Idle) && system.GetPriority(helper.Id) == ProcessPriorityClass.Idle);
                system.StayAwake();
                helper.Kill();
            }
            if (OperatingSystem.IsWindows())
            {
                // Beide Schnittstellen müssen antworten, auch wenn der PC gar kein Funkgerät hat
                var wifi = new WindowsWifi().Look(true);
                Check("WLAN antwortet", true, $"{wifi.State}, {wifi.Nets.Count} Netze");
                if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041))
                    using (var blue = new WindowsBluetooth())
                    {
                        var ready = Task.Run(blue.Start);
                        Check("Bluetooth antwortet", Task.WhenAny(ready, Task.Delay(15000)).Result == ready && ready.IsCompletedSuccessfully, $"{blue.State}, {blue.Devices.Count} Geräte{(blue.Trouble is { } t ? ", " + t : "")}");
                    }
            }
            using (var pads = new Gamepads()) { pads.Poll(true); Check("SDL geladen", pads.Ready); }

            if (OperatingSystem.IsWindows()) CheckMusic(Check);
            else log.Add($"INFO   Musik über {ProcessMusic.Player("x.m4a", 1, OperatingSystem.IsMacOS(), Core.Compat.WindowsRunner.Which)?.FileName ?? "nichts (ffplay oder mpv fehlt)"}");
            if (OperatingSystem.IsWindows() && !args.Contains("--ohne-aufnahme")) CheckCapture(Check, log);
            if (args.Contains("--online")) CheckOnline(log).Wait(TimeSpan.FromSeconds(60));

            if (files.Length > 1)
            {
                var game = new Game { Id = "test", Store = "Eigene", Title = "Test", Launch = LaunchKind.Exe, LaunchTarget = files[1], LaunchArgs = files.Length > 2 ? files[2] : "", Folders = [Path.GetDirectoryName(files[1])!] };
                var session = new GameSession(system, optimizer, store) { Interval = TimeSpan.FromMilliseconds(300), DetectTimeout = TimeSpan.FromSeconds(15) };
                SessionEnd? end = null;
                var ran = false;
                session.Changed += () => ran |= session.Phase == SessionPhase.Running;
                session.Ended += (_, e, m) => { end = e; if (m is not null) log.Add(m); };
                var clock = Stopwatch.StartNew();
                session.Start(game).Wait(TimeSpan.FromSeconds(40));
                Check("Spiel gestartet, erkannt und Ende bemerkt", ran && end == SessionEnd.Finished, $"{end} nach {clock.Elapsed.TotalSeconds:N1}s");
            }

            if (OperatingSystem.IsWindows() && !args.Contains("--ohne-anzeige"))
            {
                // Fenster eines fremden Programms finden und nach vorne holen, so wie nach dem Start eines Spiels
                using var other = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, ["--demo", "--windowed"]) { UseShellExecute = false })!;
                var clock = Stopwatch.StartNew();
                var early = WindowsTools.GameWindow([other.Id]);
                while (WindowsTools.GameWindow([other.Id]) == 0 && clock.Elapsed.TotalSeconds < 30) Thread.Sleep(100);
                var shown = clock.Elapsed.TotalSeconds;
                Thread.Sleep(500);
                Check("Fenster des Spiels erkannt", early == 0 && WindowsTools.GameWindow([other.Id]) != 0, $"nach {shown:N1}s");
                var front = WindowsTools.FocusGame([other.Id]);
                log.Add($"INFO   Nach vorne geholt: {front}, liegt vorne: {WindowsTools.InFront([other.Id])}");
                other.Kill();
            }

            // Zuletzt, weil ab hier das Oberflächensystem läuft
            if (OperatingSystem.IsWindows() && !args.Contains("--ohne-anzeige"))
            {
                AppBuilder.Configure<App>().UsePlatformDetect().WithInterFont().SetupWithoutStarting();
                var before = WindowsTools.FrontWindow;
                var hud = new Hud();
                hud.Refresh(HudMode.Full, new Vitals(60, 55, 80, 30), DateTime.UtcNow);
                hud.Say("Test");
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                Check("Anzeige im Spiel", hud is { IsVisible: true, ClickThrough: true } && WindowsTools.FrontWindow == before, $"{hud.Bounds.Size}, durchklickbar {hud.ClickThrough}, Vordergrund unverändert {WindowsTools.FrontWindow == before}, auf Aufnahmen unsichtbar {hud.Hidden}");
                hud.Refresh(HudMode.Off, new Vitals(null, null, null, null), null);
                hud.Close();
                CheckPointer(Check, log);
            }
        }
        catch (Exception e) { Check("Unerwarteter Fehler", false, e); }

        File.WriteAllLines(files.Length > 0 ? files[0] : "selftest.txt", log);
        return failed ? 1 : 0;
    }
}
