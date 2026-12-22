using Avalonia.Threading;
using Gameview.Core;
using Gameview.Core.Host;
using NAudio.CoreAudioApi;
using NAudio.Vorbis;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace Gameview;

public interface IMusicPlayer
{
    /// <summary>Blendet zur neuen Musik über. Quelle ist eine Datei oder eine https-Adresse.</summary>
    void Play(string source, float volume);
    void Stop();
}

/// <summary>Entscheidet, wann welche Titelmusik läuft: kurz nach dem Anwählen, nie während eines Spiels.</summary>
public sealed class ThemeMusic
{
    private const string None = "-";
    private readonly AppModel _model;
    private readonly IMusicPlayer _player;
    private readonly DispatcherTimer _delay = new() { Interval = TimeSpan.FromMilliseconds(700) };
    private Game? _wanted;
    private string? _playing; // Spiel, Lautstärke und eigene Wahl der laufenden Musik
    private int _ticket;

    public bool WindowActive { get; set; } = true;
    /// <summary>Die Einführung bringt ihre eigene Musik mit.</summary>
    public bool Muted { get; set; }

    public ThemeMusic(AppModel model, IMusicPlayer player)
    {
        _model = model;
        _player = player;
        _delay.Tick += (_, _) => { _delay.Stop(); Apply(); };
    }

    public void Want(Game? game)
    {
        _wanted = game;
        _delay.Stop();
        _delay.Start();
    }

    /// <summary>Einstellungen haben sich geändert.</summary>
    public void Refresh() => Want(_wanted);

    /// <summary>Fenster oder Spielsitzung haben sich geändert: Verstummen muss sofort gehen.</summary>
    public void Update()
    {
        if (Allowed) Want(_wanted); else { _delay.Stop(); Apply(); }
    }

    private bool Allowed => WindowActive && !Muted && _model.Config.Music > 0 && _model.Session.Phase == SessionPhase.Idle;

    private async void Apply()
    {
        var game = Allowed ? _wanted : null;
        var key = game is null ? null : $"{game.Id}|{_model.Config.Music}|{_model.Config.OnlineInfo}|{_model.Config.GameMusic.GetValueOrDefault(game.Id)}";
        if (key == _playing) return;
        _playing = key;
        var ticket = ++_ticket;
        _player.Stop();
        if (game is null) return;
        string? source;
        try { source = await Source(game); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return; }
        if (ticket == _ticket && source is not null) _player.Play(source, _model.Config.Music * 0.17f);
    }

    private async Task<string?> Source(Game game)
    {
        var own = _model.Config.GameMusic.GetValueOrDefault(game.Id);
        if (own == None) return null;
        return own is not null && File.Exists(own) ? own : await _model.Info.LoadMusic(game, _model.Config.OnlineInfo);
    }

    /// <param name="choice">Dateipfad, "-" für keine Musik oder null für automatisch.</param>
    public static void Choose(AppModel model, Game game, string? choice) =>
        model.Store.Update(c => { if (choice is null) c.GameMusic.Remove(game.Id); else c.GameMusic[game.Id] = choice; });
}

/// <summary>Spielt MP3, M4A, WAV und Adressen über Windows, OGG über NVorbis. Ohne Lautsprecher bleibt es still.</summary>
public sealed class MusicPlayer : IMusicPlayer
{
    private const int FadeIn = 1500, FadeOut = 500;
    private readonly Lock _gate = new();
    private Track? _track;
    private int _ticket;

    private sealed record Track(WasapiOut Output, WaveStream Reader, FadeInOutSampleProvider Fade) : IDisposable
    {
        public void Dispose() { Output.Dispose(); Reader.Dispose(); }
    }

    public void Play(string source, float volume)
    {
        Stop();
        int ticket;
        lock (_gate) ticket = _ticket;
        Task.Run(() =>
        {
            WaveStream? reader = null;
            WasapiOut? output = null;
            try
            {
                reader = Open(source);
                var fade = new FadeInOutSampleProvider(new VolumeSampleProvider(new Loop(reader)) { Volume = volume }, true);
                output = new WasapiOut(AudioClientShareMode.Shared, 200);
                output.Init(fade);
                lock (_gate)
                {
                    if (ticket == _ticket)
                    {
                        fade.BeginFadeIn(FadeIn);
                        output.Play();
                        _track = new Track(output, reader, fade);
                        return;
                    }
                }
            }
            catch (Exception) { } // kein Audiogerät, kein Netz oder unbekanntes Format: dann eben keine Musik
            output?.Dispose();
            reader?.Dispose();
        });
    }

    public void Stop()
    {
        Track? old;
        lock (_gate) { _ticket++; (old, _track) = (_track, null); }
        if (old is null) return;
        old.Fade.BeginFadeOut(FadeOut);
        Task.Delay(FadeOut + 250).ContinueWith(_ => { try { old.Dispose(); } catch (Exception) { } }); // Gerät kann inzwischen abgezogen sein
    }

    internal static WaveStream Open(string source) =>
        source.EndsWith(".ogg", StringComparison.OrdinalIgnoreCase) ? new VorbisWaveReader(source) : new MediaFoundationReader(source);

    /// <summary>Fängt am Ende von vorne an.</summary>
    internal sealed class Loop(WaveStream reader) : ISampleProvider
    {
        private readonly ISampleProvider _samples = reader.ToSampleProvider();
        public WaveFormat WaveFormat => _samples.WaveFormat;

        public int Read(float[] buffer, int offset, int count)
        {
            var done = 0;
            var rewound = false;
            while (done < count)
            {
                var n = _samples.Read(buffer, offset + done, count - done);
                done += n;
                if (n > 0) { rewound = false; continue; }
                if (rewound) break; // leere Datei
                reader.Position = 0;
                rewound = true;
            }
            return done;
        }
    }
}
