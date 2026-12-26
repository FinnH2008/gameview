using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Gameview.Core;
using Gameview.Core.Host;

namespace Gameview;

/// <summary>Kleine Anzeige über dem Spiel. Nimmt keine Klicks an und erscheint nicht auf Aufnahmen.</summary>
internal sealed partial class Hud : Window
{
    private readonly TextBlock _values = Ui.Text("", 17, Colors.White, FontWeight.SemiBold), _message = Ui.Text("", 19, Colors.White, FontWeight.Medium);
    private readonly Border _valueBox, _messageBox;
    private DateTime _until;

    public Hud()
    {
        (Title, ShowInTaskbar, ShowActivated, Topmost, CanResize) = (T("Gameview Anzeige"), false, false, true, false);
        WindowDecorations = WindowDecorations.None;
        SizeToContent = SizeToContent.WidthAndHeight;
        TransparencyLevelHint = [WindowTransparencyLevel.Transparent];
        Background = Brushes.Transparent;
        Focusable = IsHitTestVisible = false;
        static Border Box(Control c) => new() { Background = Ui.Brush(Colors.Black, 0.62), CornerRadius = new CornerRadius(8), Padding = new Thickness(12, 6), Child = c, HorizontalAlignment = HorizontalAlignment.Left, IsVisible = false };
        (_valueBox, _messageBox) = (Box(_values), Box(_message));
        Content = Ui.Column(6, _valueBox, _messageBox);
        Opened += (_, _) => Dress();
    }

    internal bool ClickThrough { get; private set; }
    internal bool Hidden { get; private set; }

    private void Dress()
    {
        (ClickThrough, Hidden) = Float(this);
    }

    /// <summary>Fenster, das nur zu sehen ist: durchklickbar, nie aktiv, nicht in Alt+Tab, auf Screenshots und Clips unsichtbar (ab Windows 10 2004).</summary>
    internal static (bool ClickThrough, bool Hidden) Float(Window window)
    {
        if (!OperatingSystem.IsWindows() || window.TryGetPlatformHandle()?.Handle is not { } handle) return default;
        SetWindowLongPtr(handle, -20, GetWindowLongPtr(handle, -20) | 0x20 | 0x80000 | 0x08000000 | 0x80);
        return ((GetWindowLongPtr(handle, -20) & 0x08000020) == 0x08000020, SetWindowDisplayAffinity(handle, 0x11));
    }

    public void Say(string text) { _message.Text = text; _until = DateTime.UtcNow.AddSeconds(2.5); Refresh(HudMode.Off, null, null); }

    /// <param name="recording">Beginn einer laufenden Aufnahme.</param>
    public void Refresh(HudMode mode, Vitals? v, DateTime? recording)
    {
        if (v is not null)
        {
            var parts = new List<string>();
            if (mode != HudMode.Off) parts.Add(v.Fps is { } f ? $"{f:N0} FPS" : "– FPS");
            if (mode == HudMode.Full)
            {
                if (v.GpuTemperature is { } t) parts.Add(T($"Grafik {t:N0} °C"));
                if (v.Gpu is { } g) parts.Add(Percent(g, "N0"));
                if (v.Cpu is { } c) parts.Add("CPU " + Percent(c));
            }
            if (recording is { } since) parts.Add($@"● {DateTime.UtcNow - since:m\:ss}");
            _values.Text = string.Join("   ", parts);
            _valueBox.IsVisible = parts.Count > 0;
        }
        _messageBox.IsVisible = DateTime.UtcNow < _until;
        var wanted = _valueBox.IsVisible || _messageBox.IsVisible;
        if (!wanted) { if (IsVisible) Hide(); return; }
        if (!IsVisible) Show();
        if (Screens.ScreenFromPoint(Corner()) is { } screen) Position = screen.Bounds.TopLeft + new PixelVector(18, 14);
    }

    /// <summary>Ecke des Fensters, das gerade vorne ist, damit die Anzeige auf dem richtigen Monitor liegt.</summary>
    private static PixelPoint Corner()
    {
        if (!OperatingSystem.IsWindows() || !GetWindowRect(WindowsTools.FrontWindow, out var r)) return default;
        return new PixelPoint((r.Left + r.Right) / 2, (r.Top + r.Bottom) / 2);
    }

    [StructLayout(LayoutKind.Sequential)] private struct Area { public int Left, Top, Right, Bottom; }
    [LibraryImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static partial nint GetWindowLongPtr(nint window, int index);
    [LibraryImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] private static partial nint SetWindowLongPtr(nint window, int index, nint value);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool SetWindowDisplayAffinity(nint window, uint affinity);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool GetWindowRect(nint window, out Area area);
}

/// <summary>Misst während des Spiels und versorgt Anzeige und Schnellmenü.</summary>
internal sealed class Watchtower : IDisposable
{
    private readonly AppModel _model;
    private readonly Capture.Recorder _recorder;
    private readonly Func<bool> _gameviewInFront;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private Hud? _hud;
    private long? _gpu;
    private bool _asked, _busy;
    public Vitals Now { get; private set; } = new(null, null, null, null);

    public Watchtower(AppModel model, Capture.Recorder recorder, Func<bool> gameviewInFront)
    {
        (_model, _recorder, _gameviewInFront) = (model, recorder, gameviewInFront);
        _timer.Tick += (_, _) => Tick();
        _timer.Start();
    }

    public void Say(string text) => (_hud ??= new Hud()).Say(text);

    private async void Tick()
    {
        var playing = _model.Session.Phase == SessionPhase.Running;
        var front = _gameviewInFront();
        var mode = _model.Config.Hud;
        _recorder.Measure = playing && !front && (mode != HudMode.Off || _recorder.Recording is not null);
        if (!playing) Now = new(null, null, null, null);
        if (playing && !_busy)
        {
            _busy = true;
            try
            {
                var (temperature, gpu, cpu) = await Task.Run(() =>
                {
                    if (!_asked) (_asked, _gpu) = (true, Capture.ScreenGrab.MainGpu());
                    return (_gpu is { } id ? Hardware.GpuTemperature(id) : null, Hardware.GpuUsage(), WindowsTools.CpuUsage());
                });
                // Vor dem Schnellmenü gemessene FPS behalten, dort steht das Spiel ja still
                Now = new(front ? Now.Fps : _recorder.Fps, temperature, gpu, cpu);
            }
            finally { _busy = false; }
        }
        if (front) { if (_hud is { IsVisible: true }) _hud.Hide(); return; }
        if (_hud is null && (!playing || mode == HudMode.Off) && _recorder.Recording is null) return;
        (_hud ??= new Hud()).Refresh(playing ? mode : HudMode.Off, Now, _recorder.Recording);
    }

    public void Dispose() { _timer.Stop(); _hud?.Close(); }
}
