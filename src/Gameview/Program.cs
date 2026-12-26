using System.Globalization;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using Avalonia.Platform;
using Avalonia.Styling;
using Avalonia.Themes.Simple;
using Avalonia.Threading;

namespace Gameview;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        // Nach einem Update wartet die neue Version, bis die alte beendet ist
        if (Array.IndexOf(args, "--updated") is >= 0 and var u && u + 1 < args.Length && int.TryParse(args[u + 1], out var old))
        {
            try { using var p = System.Diagnostics.Process.GetProcessById(old); p.WaitForExit(20_000); }
            catch (Exception e) when (e is ArgumentException or InvalidOperationException) { } // schon weg
        }
        Core.Compat.UnixGames.Patched = arch => typeof(Program).Assembly.GetManifestResourceStream("wine." + arch);
        if (args.Contains("--selftest")) return SelfTest.Run(args);
        if (args.Contains("--steam12-test")) return SteamTest.Run12(args).GetAwaiter().GetResult();
        if (args.Contains("--steam-test")) return SteamTest.Run(args).GetAwaiter().GetResult();
        var demo = args.Contains("--demo");
        EventWaitHandle? show = null;
        if (OperatingSystem.IsWindows() && !demo)
        {
            show = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\Gameview.Show", out var first);
            if (!first) { show.Set(); return 0; } // läuft schon: das vorhandene Fenster nach vorne holen
        }
        App.ShowSignal = show;
        var builder = AppBuilder.Configure<App>().UsePlatformDetect().WithInterFont();
        builder = Graphics.Setup(builder, demo ? null : Core.ConfigStore.DefaultPath, args.Contains("--software"));
        var code = builder.StartWithClassicDesktopLifetime(args);
        Graphics.Worked();
        return code;
    }
}

public sealed class App : Application
{
    internal static EventWaitHandle? ShowSignal;

    public override void Initialize()
    {
        var args = Environment.GetCommandLineArgs();
        Core.Lang.Use(args.FirstOrDefault(a => a.StartsWith("--lang="))?[7..] ?? (args.Contains("--demo") ? "auto" : new Core.ConfigStore(Core.ConfigStore.DefaultPath).Data.Language));
        Styles.Add(new SimpleTheme());
        RequestedThemeVariant = ThemeVariant.Dark;
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var args = desktop.Args ?? [];
            var window = new MainWindow(new AppModel(args.Contains("--demo")), args.Contains("--windowed"), args.Contains("--background"), args.Contains("--intro"));
            desktop.MainWindow = window;
            // Auch beim Abmelden von Windows den Energieplan zurückstellen
            desktop.ShutdownRequested += (_, _) => window.Model.Optimizer.Stop();
            desktop.Exit += (_, _) => window.Model.Optimizer.Stop();
            if (ShowSignal is { } signal)
                new Thread(() => { while (signal.WaitOne()) Dispatcher.UIThread.Post(window.BringToFront); }) { IsBackground = true }.Start();
        }
        base.OnFrameworkInitializationCompleted();
    }
}

public sealed partial class MainWindow : Window
{
    private bool _enter, _introLater;
    private const int HotkeyId = 0x4756, ShotId = 0x4757, ClipId = 0x4758;
    private readonly Capture.Recorder? _recorder;
    private readonly Watchtower? _tower;
    private readonly Pilot? _pilot;
    /// <summary>Gameview wurde zuletzt mit dem Controller bedient. Erst dann übernimmt er außerhalb die Maus.</summary>
    private bool _sofa, _byHand;
    private readonly MainView _view;
    private readonly Gamepads _pads = new();
    private readonly DispatcherTimer _poll = new(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(8) };
    private readonly DispatcherTimer _cursor = new() { Interval = TimeSpan.FromSeconds(3) };
    private static readonly Cursor Hidden = new(StandardCursorType.None);
    public AppModel Model { get; }

    public MainWindow(AppModel model, bool windowed, bool background, bool intro)
    {
        Model = model;
        Title = "Gameview";
        Width = 1280;
        Height = 720;
        MinWidth = 800;
        MinHeight = 450;
        Icon = new WindowIcon(AssetLoader.Open(new Uri("avares://Gameview/Assets/gameview.ico")));
        WindowStartupLocation = WindowStartupLocation.Manual;
        PlaceOnScreen();
        if (!windowed && model.Config.Fullscreen) WindowState = WindowState.FullScreen;
        if (background) { WindowState = WindowState.Minimized; ShowActivated = false; }
        Content = _view = new MainView(model);

        if (!model.Demo)
        {
            _view.Music = new ThemeMusic(model, OperatingSystem.IsWindows() ? new MusicPlayer() : new ProcessMusic()) { WindowActive = false };
            Activated += (_, _) => { _view.Music.WindowActive = true; _view.Music.Update(); };
            Deactivated += (_, _) => { _view.Music.WindowActive = false; _view.Music.Update(); };
        }
        if (OperatingSystem.IsWindows() && !model.Demo)
        {
            // Aufgenommen wird der Monitor, auf dem gerade gespielt wird
            _view.Recorder = _recorder = new Capture.Recorder(() => Core.Host.WindowsTools.FrontWindow);
            _recorder.ClipDone += _view.OnClipDone;
            _tower = new Watchtower(model, _recorder, () => IsActive || Topmost);
            _view.Vitals = () => _tower.Now;
            _view.Notice += _tower.Say;
            _pilot = new Pilot(new Core.Host.WindowsPointer(), () => _view.Skin, () => _pads.Active ?? _view.Skin.Glyphs);
            _view.TakeMouse = () => _pilot.Forced = true;
            model.Session.Ended += (_, _, _) => _pilot.Forced = false;
            Activated += (_, _) => _pilot.Stop();
            _pads.Shared += hold => { if (!model.Config.ShareButton) return; if (hold) _view.ToggleClip(); else _view.TakeShot(); };
        }
        Deactivated += (_, _) => { if (_view.Show is Dream dream) dream.Close(); _sofa = _view.Controller is not null && !_byHand; };
        AddHandler(PointerPressedEvent, (_, _) => _byHand = true, Avalonia.Interactivity.RoutingStrategies.Tunnel, true);
        Activated += (_, _) =>
        {
            _view.Touched();
            if (_introLater && Model.Session.Phase == Core.Host.SessionPhase.Idle) { _introLater = false; _view.PlayIntro(); }
            else if (_view.Introduction is { } i) i.Score.Silent = !Model.Config.Sound;
        };
        Deactivated += (_, _) => { _enter = false; if (_view.Introduction is { } i) i.Score.Silent = true; };
        _view.Quit += Close;
        _view.Minimize += () => WindowState = WindowState.Minimized;
        _view.Restore += BringToFront;
        // Nur im Vollbild: ein Fenster soll sich nicht vor andere drängeln
        _view.Front += on => { Topmost = on && WindowState == WindowState.FullScreen; if (Topmost) Activate(); };
        _view.Rumble += _pads.Rumble;
        _view.Battery = _pads.Battery;

        _pads.Pressed += a =>
        {
            _view.SetController(_pads.Active);
            _byHand = false;
            if (IsActive) Model.System.StayAwake();
            var away = _pilot is { On: true };
            if (a != PadAction.Home) { if (away) _pilot!.Handle(a); else _view.Handle(a); }
            else if (IsActive || Topmost) _view.OnHome();
            else if (away || Model.Config.HomeButton) { if (_pilot is not null) _pilot.Forced = false; BringToFront(); }
        };
        _pads.Connection += (name, on) =>
        {
            _view.SetController(_pads.Active);
            _view.Toast(on ? T($"{name} verbunden") : T($"{name} getrennt"));
        };
        _poll.Tick += (_, _) =>
        {
            // Im Hintergrund nur noch gemächlich nach der Home-Taste sehen
            var wanted = TimeSpan.FromMilliseconds(IsActive ? _view.Show is null ? 8 : 30 : _pilot is { On: true } ? 8 : 40);
            if (_poll.Interval != wanted) _poll.Interval = wanted;
            (_pads.Triggers, _pads.HoldTriggers) = _view.WantedTriggers;
            var light = _view.Light;
            _pads.Light = (light.R, light.G, light.B);
            _pads.Motion = IsActive && _view.Introduction is { Leaving: false };
            _pads.Poll(IsActive || Topmost || _pilot is { On: true });
            _pilot?.Tick(Model.Config.PadMouse, IsActive || Topmost, _sofa, Model.Session.Phase, IsActive ? null : _pads.Feel(), _pads.Held);
            if (_view.Introduction is { } i)
            {
                i.Hold(IsActive && (_enter || _pads.IsHeld(PadAction.Confirm)));
                i.Feel(IsActive && _view.Controller is not null ? _pads.Feel() : null);
            }
        };

        AddHandler(KeyDownEvent, OnKey, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        AddHandler(KeyUpEvent, (_, e) => { if (e.Key is Key.Enter or Key.Space) _enter = false; }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        TextInput += (_, e) => { if (e.Text is { Length: > 0 } t && !char.IsControl(t[0]) && _view.TypeText(t)) e.Handled = true; };
        PointerMoved += (_, _) => { _view.Touched(); Cursor = Cursor.Default; _cursor.Stop(); _cursor.Start(); };
        _cursor.Tick += (_, _) => { _cursor.Stop(); Cursor = Hidden; };

        Opened += async (_, _) =>
        {
            _poll.Start();
            if (background) _introLater = !Model.Config.Introduced;
            else if (intro || !Model.Config.Introduced && !Model.Demo) _view.PlayIntro();
            else
            {
                if (Model.Config.BootAnimation) _view.PlayBoot();
                if (Model.Config.Profiles.Count > 0) DispatcherTimer.RunOnce(() => { if (!_view.HasOverlay && _view.Introduction is null && Model.Session.Phase == Core.Host.SessionPhase.Idle) _view.ShowProfiles(); }, TimeSpan.FromSeconds(Model.Config.BootAnimation ? 2.4 : 0.1));
            }
            RegisterHotkey();
            // Wird der Fernseher erst später eingeschaltet, zieht Gameview dann dorthin um
            Screens.Changed += (_, _) => { if (Model.Config.Screen is not null && Model.Session.Phase == Core.Host.SessionPhase.Idle) PlaceOnScreen(); };
            // Erst der Auftritt, dann die Arbeit: die Suche nach Spielen soll dem Anfang nicht den Prozessor wegnehmen
            for (var i = 0; i < 40 && _view.Introduction is { Started: false }; i++) await Task.Delay(100);
            if (_view.Introduction is not null) await Task.Delay(1500);
            DispatcherTimer.RunOnce(Graphics.Worked, TimeSpan.FromSeconds(4));
            await Task.Run(Model.Optimizer.Recover);
            await Model.Scan();
            await Task.Run(() => Model.Optimizer.Sync(false));
            Model.Updater?.CleanUp();
            _view.HintYear();
        };
        Opened += (_, _) => GpuTest.Start(this, _view, Environment.GetCommandLineArgs());
        Closed += (_, _) => { _poll.Stop(); _pilot?.Dispose(); _tower?.Dispose(); _recorder?.Dispose(); _pads.Dispose(); if (_view.Music is { } m) { m.WindowActive = false; m.Update(); } };
    }

    private void OnKey(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.F11) { Model.Store.Update(c => c.Fullscreen ^= true); _view.ApplyFullscreen(); e.Handled = true; return; }
        if (_view.Typing)
        {
            // In der Suche gehören Buchstaben und Leertaste dem Suchfeld
            if (e.Key == Key.Back) { _view.TypeText("\b"); e.Handled = true; return; }
            if (e.Key is not (Key.Up or Key.Down or Key.Left or Key.Right or Key.Enter or Key.Escape)) return;
        }
        if (MainView.FromKey(e) is not { } action) return;
        if (action == PadAction.Confirm)
        {
            var repeat = _enter;
            _enter = true;
            if (repeat && _view.Introduction is not null) { e.Handled = true; return; } // gehaltene Taste
        }
        _view.SetController(null); // ab jetzt Tastaturzeichen, bis wieder ein Controller benutzt wird
        _view.Handle(action);
        e.Handled = true;
    }

    /// <summary>Auf den gewählten Bildschirm. Ist er nicht angeschlossen, auf den Hauptbildschirm.</summary>
    public void PlaceOnScreen()
    {
        if (MainView.PickScreen(MainView.Places(Screens), Model.Config.Screen) is not { } target) return;
        if (IsVisible && Screens.ScreenFromWindow(this)?.Bounds == target.Area) return;
        var state = WindowState;
        if (state == WindowState.FullScreen) WindowState = WindowState.Normal; // im Vollbild lässt sich ein Fenster nicht verschieben
        var size = PixelSize.FromSize(new Size(Width, Height), target.Scaling);
        Position = target.Area.TopLeft + new PixelVector(Math.Max(0, (target.Area.Width - size.Width) / 2), Math.Max(0, (target.Area.Height - size.Height) / 2));
        WindowState = state;
    }

    public void BringToFront()
    {
        if (WindowState == WindowState.Minimized) WindowState = Model.Config.Fullscreen ? WindowState.FullScreen : WindowState.Normal;
        Show();
        // Windows lässt Programme sich nicht einfach vordrängeln; kurz "immer oben" umgeht das.
        Topmost = true;
        Activate();
        Topmost = _view.Waiting && WindowState == WindowState.FullScreen;
        if (Model.Session.Game is not null) _view.ShowSessionIfHidden();
    }

    private void RegisterHotkey()
    {
        if (!OperatingSystem.IsWindows() || TryGetPlatformHandle() is not { } handle) return;
        const uint keys = 0x0001 | 0x0002 | 0x4000; // Strg+Alt, ohne Wiederholung beim Halten
        RegisterHotKey(handle.Handle, HotkeyId, keys, 0x47); // G
        RegisterHotKey(handle.Handle, ShotId, keys, 0x53); // S
        RegisterHotKey(handle.Handle, ClipId, keys, 0x52); // R
        Win32Properties.AddWndProcHookCallback(this, (nint _, uint message, nint w, nint _, ref bool handled) =>
        {
            if (message != 0x0312) return 0;
            handled = true;
            if (w == HotkeyId) BringToFront(); else if (w == ShotId) _view.TakeShot(); else if (w == ClipId) _view.ToggleClip();
            return 0;
        });
    }

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool RegisterHotKey(nint window, int id, uint modifiers, uint key);
}
