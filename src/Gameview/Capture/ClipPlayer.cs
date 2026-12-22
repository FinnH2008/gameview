using System.Diagnostics;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using SharpGen.Runtime;
using Vortice.MediaFoundation;

namespace Gameview.Capture;

/// <summary>Spielt einen Clip ab: Bilder kommen einzeln heraus, der Ton läuft nebenher.</summary>
public sealed class ClipPlayer : IDisposable
{
    private const int Video = -4, First = -4, AnyStream = -2; // Nummern von Media Foundation für "erste Videospur" und "alle Spuren"
    private readonly IMFSourceReader _reader;
    private readonly Stopwatch _clock = new();
    private readonly Lock _gate = new();
    private WaveStream? _sound;
    private WasapiOut? _speaker;
    private TimeSpan _start;
    private TimeSpan? _seek;
    private volatile bool _closed;
    private Thread? _thread;

    public int Width { get; }
    public int Height { get; }
    public TimeSpan Length { get; }
    public bool Paused { get; private set; }
    public TimeSpan Position => _start + _clock.Elapsed is var p && p < Length ? p : Length;

    /// <summary>Neues Bild als BGRA. Kommt auf einem eigenen Thread, der Puffer gilt nur während des Aufrufs.</summary>
    public event Action<byte[]>? Frame;
    public event Action? Ended;

    public ClipPlayer(string file, bool sound = true)
    {
        MediaFactory.MFStartup(false);
        using var options = MediaFactory.MFCreateAttributes(2);
        options.Set(SourceReaderAttributeKeys.EnableAdvancedVideoProcessing, 1u);
        _reader = MediaFactory.MFCreateSourceReaderFromURL(file, options);
        try
        {
            _reader.SetStreamSelection(AnyStream, false);
            _reader.SetStreamSelection(First, true);
            using (var native = _reader.GetNativeMediaType(Video, 0))
            {
                var size = native.GetUInt64(MediaTypeAttributeKeys.FrameSize);
                int w = (int)(size >> 32), h = (int)(uint)size;
                // Mehr als Full HD bringt in der Vorschau nichts und kostet nur
                var fit = Math.Min(1, Math.Min(1920.0 / w, 1080.0 / h));
                (Width, Height) = ((int)(w * fit) & ~1, (int)(h * fit) & ~1);
            }
            using (var wanted = MediaFactory.MFCreateMediaType())
            {
                wanted.Set(MediaTypeAttributeKeys.MajorType, MediaTypeGuids.Video);
                wanted.Set(MediaTypeAttributeKeys.Subtype, VideoFormatGuids.Rgb32);
                wanted.Set(MediaTypeAttributeKeys.FrameSize, (ulong)(uint)Width << 32 | (uint)Height);
                _reader.SetCurrentMediaType(Video, wanted);
            }
            var length = _reader.GetPresentationAttribute(-1, PresentationDescriptionAttributeKeys.Duration);
            Length = TimeSpan.FromTicks(System.Convert.ToInt64(length.Value));
        }
        catch { _reader.Dispose(); throw; }
        if (!sound) return;
        try
        {
            _sound = new MediaFoundationReader(file);
            _speaker = new WasapiOut(AudioClientShareMode.Shared, 80);
            _speaker.Init(_sound);
        }
        catch (Exception e) when (e is System.Runtime.InteropServices.COMException or InvalidOperationException or ArgumentException) { Silence(); } // Clip ohne Ton oder kein Lautsprecher
    }

    private void Silence() { _speaker?.Dispose(); _sound?.Dispose(); (_speaker, _sound) = (null, null); }

    public void Play()
    {
        _thread = new Thread(Run) { IsBackground = true, Name = "Clip" };
        _thread.Start();
    }

    /// <summary>Nächstes Bild, null am Ende.</summary>
    internal (byte[] Pixels, TimeSpan At)? Read(byte[] pixels)
    {
        while (true)
        {
            using var sample = _reader.ReadSample(Video, SourceReaderControlFlag.None, out _, out var flags, out var at);
            if ((flags & (SourceReaderFlag.EndOfStream | SourceReaderFlag.Error)) != 0) return null;
            if (sample is null) continue;
            using var buffer = sample.ConvertToContiguousBuffer();
            Copy(buffer, pixels);
            return (pixels, TimeSpan.FromTicks(at));
        }
    }

    private unsafe void Copy(IMFMediaBuffer buffer, byte[] pixels)
    {
        using var flat = buffer.QueryInterfaceOrNull<IMF2DBuffer>();
        if (flat is not null)
        {
            // Der Abstand kann negativ sein, dann liegt das Bild auf dem Kopf im Speicher
            flat.Lock2D(out var top, out var pitch);
            try { Rows((byte*)top, pitch, pixels); }
            finally { flat.Unlock2D(); }
            return;
        }
        using var type = _reader.GetCurrentMediaType(Video);
        var stride = type.GetUInt32(MediaTypeAttributeKeys.DefaultStride, out var s).Success ? (int)s : Width * 4;
        buffer.Lock(out var data, out _, out _);
        try { Rows((byte*)data + (stride < 0 ? -stride * (Height - 1) : 0), stride, pixels); }
        finally { buffer.Unlock(); }
    }

    private unsafe void Rows(byte* top, int pitch, byte[] pixels)
    {
        for (var y = 0; y < Height; y++) new ReadOnlySpan<byte>(top + (long)y * pitch, Width * 4).CopyTo(pixels.AsSpan(y * Width * 4));
        for (var i = 3; i < pixels.Length; i += 4) pixels[i] = 255;
    }

    private void Run()
    {
        var pixels = new byte[Width * Height * 4];
        var ended = false;
        try
        {
            _speaker?.Play();
            _clock.Start();
            while (!_closed)
            {
                TimeSpan? seek;
                lock (_gate) (seek, _seek) = (_seek, null);
                if (seek is { } to)
                {
                    _reader.SetCurrentPosition(to.Ticks);
                    if (_sound is not null) _sound.CurrentTime = to;
                    _start = to;
                    if (Paused) _clock.Reset(); else _clock.Restart();
                    if (ended && !Paused) _speaker?.Play();
                    ended = false;
                    // Beim Springen landet Media Foundation vor der Stelle, bis dahin still vorspulen
                    while (!_closed && Read(pixels) is { } skip) if (skip.At >= to - TimeSpan.FromSeconds(0.02)) { Frame?.Invoke(pixels); break; }
                    continue;
                }
                if (Paused || ended) { Thread.Sleep(15); continue; }
                if (Read(pixels) is not { } frame) { ended = true; _clock.Stop(); Ended?.Invoke(); continue; }
                while (!_closed && !Paused && _seek is null && _start + _clock.Elapsed < frame.At) Thread.Sleep(1);
                if (_start + _clock.Elapsed - frame.At < TimeSpan.FromSeconds(0.25)) Frame?.Invoke(pixels); // hinkt der PC hinterher, lieber Bilder auslassen
            }
        }
        catch (SharpGenException) { Ended?.Invoke(); }
    }

    public void Toggle()
    {
        Paused ^= true;
        if (Paused) { _clock.Stop(); _speaker?.Pause(); } else { _clock.Start(); _speaker?.Play(); }
    }

    public void Jump(double seconds)
    {
        var to = Position + TimeSpan.FromSeconds(seconds);
        lock (_gate) _seek = to < TimeSpan.Zero ? TimeSpan.Zero : to > Length - TimeSpan.FromSeconds(0.5) ? TimeSpan.FromTicks(Math.Max(0, (Length - TimeSpan.FromSeconds(0.5)).Ticks)) : to;
    }

    public void Dispose()
    {
        _closed = true;
        _thread?.Join(2000);
        Silence();
        _reader.Dispose();
    }
}
