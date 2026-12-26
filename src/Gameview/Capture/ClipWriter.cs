using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using SharpGen.Runtime;
using Vortice.Direct3D11;
using Vortice.MediaFoundation;

namespace Gameview.Capture;

/// <summary>Schreibt eine MP4-Datei mit H.264 und AAC. Nutzt den Videokodierer der Grafikkarte, wenn es einen gibt.</summary>
internal sealed class ClipWriter : IDisposable
{
    public const int Rate = 48000;
    private readonly IMFSinkWriter _writer;
    private readonly IMFDXGIDeviceManager? _manager;
    private readonly int _video, _audio = -1, _width, _height;
    private long _samples;
    private bool _done;
    public bool OnGpu => _manager is not null;

    static ClipWriter() => MediaFactory.MFStartup(false);

    /// <param name="device">null übergibt die Bilder über den Arbeitsspeicher.</param>
    public ClipWriter(string file, int width, int height, int fps, bool sound, ID3D11Device? device)
    {
        (_width, _height) = (width & ~1, height & ~1); // H.264 kann nur gerade Maße
        using var options = MediaFactory.MFCreateAttributes(4);
        options.Set(SinkWriterAttributeKeys.ReadwriteEnableHardwareTransforms, 1u);
        if (device is not null)
        {
            _manager = MediaFactory.MFCreateDXGIDeviceManager();
            _manager.ResetDevice(device).CheckError();
            options.Set(SinkWriterAttributeKeys.D3DManager, _manager);
        }
        try
        {
            _writer = MediaFactory.MFCreateSinkWriterFromURL(file, null, options);
            using (var h264 = Video(VideoFormatGuids.H264, fps))
            {
                h264.Set(MediaTypeAttributeKeys.AvgBitrate, (uint)Math.Clamp((long)_width * _height * fps * 12 / 100, 6_000_000, 50_000_000));
                h264.Set(MediaTypeAttributeKeys.Mpeg2Profile, 100u); // High
                _video = _writer.AddStream(h264);
            }
            using (var raw = Video(VideoFormatGuids.Rgb32, fps))
            {
                raw.Set(MediaTypeAttributeKeys.DefaultStride, (uint)(_width * 4)); // von oben nach unten
                _writer.SetInputMediaType(_video, raw, null);
            }
            if (sound)
            {
                using var aac = Audio(AudioFormatGuids.Aac);
                aac.Set(MediaTypeAttributeKeys.AudioAvgBytesPerSecond, 24000u);
                _audio = _writer.AddStream(aac);
                using var pcm = Audio(AudioFormatGuids.Pcm);
                pcm.Set(MediaTypeAttributeKeys.AudioBlockAlignment, 4u);
                pcm.Set(MediaTypeAttributeKeys.AudioAvgBytesPerSecond, Rate * 4u);
                _writer.SetInputMediaType(_audio, pcm, null);
            }
            _writer.BeginWriting();
        }
        catch { _done = true; Dispose(); throw; }
    }

    private static ulong Pair(int high, int low) => (ulong)(uint)high << 32 | (uint)low;

    private IMFMediaType Video(Guid format, int fps)
    {
        var type = MediaFactory.MFCreateMediaType();
        type.Set(MediaTypeAttributeKeys.MajorType, MediaTypeGuids.Video);
        type.Set(MediaTypeAttributeKeys.Subtype, format);
        type.Set(MediaTypeAttributeKeys.FrameSize, Pair(_width, _height));
        type.Set(MediaTypeAttributeKeys.FrameRate, Pair(fps, 1));
        type.Set(MediaTypeAttributeKeys.PixelAspectRatio, Pair(1, 1));
        type.Set(MediaTypeAttributeKeys.InterlaceMode, 2u); // Vollbilder
        return type;
    }

    private static IMFMediaType Audio(Guid format)
    {
        var type = MediaFactory.MFCreateMediaType();
        type.Set(MediaTypeAttributeKeys.MajorType, MediaTypeGuids.Audio);
        type.Set(MediaTypeAttributeKeys.Subtype, format);
        type.Set(MediaTypeAttributeKeys.AudioBitsPerSample, 16u);
        type.Set(MediaTypeAttributeKeys.AudioSamplesPerSecond, (uint)Rate);
        type.Set(MediaTypeAttributeKeys.AudioNumChannels, 2u);
        return type;
    }

    private void Write(int stream, IMFMediaBuffer buffer, TimeSpan at, TimeSpan length)
    {
        using var sample = MediaFactory.MFCreateSample();
        sample.AddBuffer(buffer);
        sample.SampleTime = at.Ticks;
        sample.SampleDuration = length.Ticks;
        _writer.WriteSample(stream, sample);
    }

    /// <summary>Bild auf der Grafikkarte. Die Textur darf danach nicht mehr verändert werden.</summary>
    public void Frame(ID3D11Texture2D texture, TimeSpan at, TimeSpan length)
    {
        using var buffer = MediaFactory.MFCreateDXGISurfaceBuffer(typeof(ID3D11Texture2D).GUID, texture, 0, false);
        using var flat = buffer.QueryInterfaceOrNull<IMF2DBuffer>();
        buffer.CurrentLength = flat?.ContiguousLength ?? buffer.MaxLength;
        Write(_video, buffer, at, length);
    }

    /// <summary>Bild als BGRA im Arbeitsspeicher.</summary>
    public unsafe void Frame(byte[] pixels, int width, TimeSpan at, TimeSpan length)
    {
        using var buffer = MediaFactory.MFCreateMemoryBuffer(_width * _height * 4);
        buffer.Lock(out var to, out _, out _);
        for (var y = 0; y < _height; y++) pixels.AsSpan(y * width * 4, _width * 4).CopyTo(new Span<byte>((byte*)to + y * _width * 4, _width * 4));
        buffer.Unlock();
        buffer.CurrentLength = _width * _height * 4;
        Write(_video, buffer, at, length);
    }

    public TimeSpan SoundWritten => TimeSpan.FromSeconds((double)_samples / Rate);

    /// <param name="pcm">16 Bit, Stereo, 48 kHz.</param>
    public unsafe void Sound(ReadOnlySpan<short> pcm)
    {
        if (_audio < 0 || pcm.Length < 2) return;
        var bytes = MemoryMarshal.AsBytes(pcm);
        using var buffer = MediaFactory.MFCreateMemoryBuffer(bytes.Length);
        buffer.Lock(out var to, out _, out _);
        bytes.CopyTo(new Span<byte>((void*)to, bytes.Length));
        buffer.Unlock();
        buffer.CurrentLength = bytes.Length;
        Write(_audio, buffer, SoundWritten, TimeSpan.FromSeconds(pcm.Length / 2.0 / Rate));
        _samples += pcm.Length / 2;
    }

    /// <summary>Datei abschließen. Ohne das ist sie nicht abspielbar.</summary>
    public void Finish()
    {
        if (_done) return;
        _done = true;
        _writer.Finalize();
    }

    public void Dispose()
    {
        try { Finish(); }
        catch (SharpGenException) { } // nichts aufgenommen
        _writer?.Dispose();
        _manager?.Dispose();
    }
}

/// <summary>Nimmt mit, was gerade aus den Lautsprechern kommt.</summary>
internal sealed class SoundTap : IDisposable
{
    private readonly WasapiLoopbackCapture _capture;
    private readonly List<short> _ready = [];
    private readonly Lock _gate = new();
    private double _position;
    private (float L, float R) _before;

    private SoundTap()
    {
        _capture = new WasapiLoopbackCapture();
        var format = _capture.WaveFormat;
        if (format.BitsPerSample != 32) { _capture.Dispose(); throw new InvalidOperationException(T("Unbekanntes Tonformat")); }
        var step = (double)format.SampleRate / ClipWriter.Rate;
        _capture.DataAvailable += (_, e) =>
        {
            var data = MemoryMarshal.Cast<byte, float>(e.Buffer.AsSpan(0, e.BytesRecorded));
            lock (_gate) Convert(data, format.Channels, step);
        };
        _capture.StartRecording();
    }

    public static SoundTap? Open()
    {
        try { return new SoundTap(); }
        catch (Exception e) when (e is COMException or InvalidOperationException or ArgumentException) { return null; } // kein Tonausgang
    }

    /// <summary>Auf Stereo und 48 kHz bringen.</summary>
    private void Convert(ReadOnlySpan<float> data, int channels, double step)
    {
        var frames = data.Length / channels;
        static short S(float v) => (short)(Math.Clamp(v, -1, 1) * 32767);
        (float L, float R) At(ReadOnlySpan<float> d, int i) => i < 0 ? _before : (d[i * channels], d[i * channels + Math.Min(1, channels - 1)]);
        for (; _position < frames; _position += step)
        {
            // _position zählt ab dem letzten Wert des vorigen Pakets
            var i = (int)_position - 1;
            var part = (float)(_position - Math.Floor(_position));
            var (a, b) = (At(data, i), At(data, i + 1));
            _ready.Add(S(a.L + (b.L - a.L) * part));
            _ready.Add(S(a.R + (b.R - a.R) * part));
        }
        if (frames == 0) return;
        _position -= frames;
        _before = At(data, frames - 1);
    }

    public short[] Take() { lock (_gate) { var all = _ready.ToArray(); _ready.Clear(); return all; } }

    public void Dispose() { try { _capture.StopRecording(); } catch (COMException) { } _capture.Dispose(); }
}
