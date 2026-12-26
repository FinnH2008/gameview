using System.Diagnostics;
using SharpGen.Runtime;
using SkiaSharp;

namespace Gameview.Capture;

/// <summary>Screenshots, Clips und FPS. Ein einziger Thread liest den Bildschirm, und nur solange etwas davon gebraucht wird.</summary>
public sealed class Recorder(Func<nint> window) : IDisposable
{
    private static readonly TimeSpan Longest = TimeSpan.FromMinutes(30);
    private readonly Lock _gate = new();
    private readonly List<TaskCompletionSource<SKBitmap?>> _shots = [];
    private Thread? _thread;
    private volatile bool _measure, _closed;
    private (string File, bool Sound)? _wanted;
    private volatile bool _stop;

    /// <summary>Bilder pro Sekunde, null solange nicht gemessen wird.</summary>
    public double? Fps { get; private set; }
    /// <summary>Beginn der laufenden Aufnahme.</summary>
    public DateTime? Recording { get; private set; }
    /// <summary>Datei und Fehler. Kommt auf dem Aufnahme-Thread.</summary>
    public event Action<string, string?>? ClipDone;

    public bool Measure { get => _measure; set { if (_measure == value) return; _measure = value; if (value) Wake(); else Fps = null; } }

    private void Wake()
    {
        lock (_gate)
        {
            if (_thread is not null || _closed || !OperatingSystem.IsWindows()) return;
            _thread = new Thread(Run) { IsBackground = true, Name = T("Bildschirm"), Priority = ThreadPriority.AboveNormal };
            _thread.Start();
        }
    }

    public Task<SKBitmap?> Shot()
    {
        if (!OperatingSystem.IsWindows()) return Task.FromResult<SKBitmap?>(null);
        var done = new TaskCompletionSource<SKBitmap?>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_gate) _shots.Add(done);
        Wake();
        return done.Task;
    }

    public void Start(string file, bool sound)
    {
        if (Recording is not null) return;
        _stop = false;
        lock (_gate) _wanted = (file, sound);
        Recording = DateTime.UtcNow;
        Wake();
    }

    public void Stop() => _stop = true;

    private bool Needed { get { lock (_gate) return !_closed && (_measure || _shots.Count > 0 || _wanted is not null); } }

    private void Run()
    {
        try
        {
            while (true)
            {
                while (Needed) Session();
                lock (_gate)
                {
                    if (_closed || !_measure && _shots.Count == 0 && _wanted is null) { _thread = null; break; }
                }
            }
        }
        finally { lock (_gate) { foreach (var s in _shots) s.TrySetResult(null); _shots.Clear(); } }
    }

    /// <summary>Eine Verbindung zum Monitor. Bricht ab, wenn das Spiel in den Vollbildmodus wechselt, und wird dann neu aufgebaut.</summary>
    private void Session()
    {
        using var grab = ScreenGrab.Open(window());
        if (grab is null) { WithoutGrab(); return; }
        var clock = Stopwatch.StartNew();
        var (since, frames) = (0.0, 0);
        while (Needed)
        {
            bool shot;
            (string File, bool Sound)? clip;
            lock (_gate) (shot, clip) = (_shots.Count > 0, _wanted);
            if (clip is { } c) { if (!Film(grab, c.File, c.Sound)) return; clock.Restart(); (since, frames) = (0, 0); continue; }
            var n = grab.Next(100, shot);
            if (n < 0) { Thread.Sleep(150); return; }
            frames += n;
            var now = clock.Elapsed.TotalSeconds;
            if (now - since >= 1) { if (_measure) Fps = frames / (now - since); (since, frames) = (now, 0); }
            if (shot && grab.HasImage) Deliver(Image(grab));
            else if (shot && now > 1.5) Deliver(ScreenGrab.Plain(window()));
        }
    }

    private void WithoutGrab()
    {
        Fps = null;
        string? file;
        bool shot;
        lock (_gate) { file = _wanted?.File; shot = _shots.Count > 0; _wanted = null; }
        if (shot) Deliver(ScreenGrab.Plain(window()));
        if (file is not null) End(file, T("Windows erlaubt die Aufnahme hier gerade nicht"));
        if (!shot) Thread.Sleep(1000);
    }

    private void End(string file, string? error) { Recording = null; ClipDone?.Invoke(file, error); }

    private void Deliver(SKBitmap? image)
    {
        TaskCompletionSource<SKBitmap?>[] all;
        lock (_gate) { all = [.. _shots]; _shots.Clear(); }
        for (var i = 0; i < all.Length; i++) all[i].TrySetResult(i == 0 ? image : image?.Copy());
    }

    private static SKBitmap Image(ScreenGrab grab)
    {
        var pixels = new byte[grab.Width * grab.Height * 4];
        grab.Read(pixels);
        var image = new SKBitmap(new SKImageInfo(grab.Width, grab.Height, SKColorType.Bgra8888, SKAlphaType.Opaque));
        System.Runtime.InteropServices.Marshal.Copy(pixels, 0, image.GetPixels(), pixels.Length);
        return image;
    }

    private static ClipWriter Open(ScreenGrab grab, string file, bool sound)
    {
        try { return new ClipWriter(file, grab.Width, grab.Height, 60, sound, grab.Device); }
        catch (SharpGenException) { return new ClipWriter(file, grab.Width, grab.Height, 30, sound, null); }
    }

    /// <returns>false, wenn die Verbindung zum Monitor verloren ist.</returns>
    private bool Film(ScreenGrab grab, string file, bool sound)
    {
        string? error = null;
        var alive = true;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            using var tap = sound ? SoundTap.Open() : null;
            using var writer = Open(grab, file, tap is not null);
            var gap = TimeSpan.FromSeconds(writer.OnGpu ? 1 / 60.0 : 1 / 30.0);
            var pixels = writer.OnGpu ? [] : new byte[grab.Width * grab.Height * 4];
            while (!grab.HasImage && alive) alive = grab.Next(200, true) >= 0;
            tap?.Take();
            var clock = Stopwatch.StartNew();
            var (last, fresh) = (-gap, true);
            var (since, frames) = (TimeSpan.Zero, 0);
            while (alive && !_stop && !_closed && clock.Elapsed < Longest)
            {
                var n = grab.Next(8, true);
                alive = n >= 0;
                (fresh, frames) = (fresh || n > 0, frames + Math.Max(0, n));
                var now = clock.Elapsed;
                // Etwas Spielraum, sonst fällt bei 60 Bildern jedes zweite durch
                if (alive && (fresh && now - last >= gap * 0.85 || now - last > TimeSpan.FromSeconds(0.25)))
                {
                    if (writer.OnGpu) { using var copy = grab.Copy(); writer.Frame(copy, now, gap); }
                    else { grab.Read(pixels); writer.Frame(pixels, grab.Width, now, gap); }
                    (last, fresh) = (now, false);
                }
                if (tap is not null) Sound(tap, writer, now);
                if (now - since >= TimeSpan.FromSeconds(1)) { if (_measure) Fps = frames / (now - since).TotalSeconds; (since, frames) = (now, 0); }
                bool shot;
                lock (_gate) shot = _shots.Count > 0;
                if (shot) Deliver(Image(grab));
            }
            writer.Finish();
            if (!alive) error = T("Die Aufnahme endete, weil sich die Anzeige geändert hat");
        }
        catch (Exception e) when (e is SharpGenException or IOException or UnauthorizedAccessException or InvalidOperationException) { error = T("Die Aufnahme ist abgebrochen: ") + e.Message; }
        lock (_gate) _wanted = null;
        End(file, error);
        return alive;
    }

    /// <summary>Ist es still, liefert Windows gar keinen Ton. Dann Stille schreiben, damit alles synchron bleibt.</summary>
    private static void Sound(SoundTap tap, ClipWriter writer, TimeSpan now)
    {
        if (tap.Take() is { Length: > 0 } pcm) writer.Sound(pcm);
        var missing = now - writer.SoundWritten - TimeSpan.FromSeconds(0.3);
        if (missing > TimeSpan.Zero) writer.Sound(new short[(int)(missing.TotalSeconds * ClipWriter.Rate) * 2]);
    }

    public void Dispose()
    {
        _closed = true;
        _thread?.Join(5000); // laufende Aufnahme noch sauber abschließen
    }
}
