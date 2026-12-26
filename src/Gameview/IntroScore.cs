using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace Gameview;

/// <summary>
/// Filmmusik der Einführung, live berechnet. Je mehr passiert, desto mehr spielt mit: Flächen, gezupfte Läufe, Bass, Schlagzeug
/// und schließlich das Thema von Gameview, das beim Knall als Spieluhr beginnt und beim Flug ausgespielt wird.
/// </summary>
public sealed class IntroScore : ISampleProvider, IDisposable
{
    private const int Rate = 44100;
    public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(Rate, 2);

    private struct Bell { public double Hz, Volume, Pan; public long From; }

    private readonly Lock _gate = new();
    private readonly List<Bell> _bells = [];
    private readonly double[] _hz = [65.4, 98, 130.8, 155.6], _goal = [65.4, 98, 130.8, 155.6];
    private readonly double[] _phase = new double[8];
    private readonly Random _random = new(5);
    private readonly float[][] _combs = [new float[1557], new float[1617], new float[1491], new float[1422], new float[1580], new float[1640], new float[1514], new float[1445]];
    private readonly float[] _damp = new float[8];
    private readonly float[][] _pass = [new float[556], new float[441], new float[579], new float[464]];
    private readonly int[] _at = new int[12];
    private long _n, _hit = long.MinValue / 2;
    private double _low, _low2, _band, _band2, _pad, _heart, _heartAt, _riser, _master, _sweep;
    private WasapiOut? _output;

    /// <summary>Aufladung des Funkens, 0 bis 1.</summary>
    public double Charge { get; set; }
    /// <summary>Lautstärke der Flächen und wie hell sie klingen.</summary>
    public double Pad { get; set; } = 0.35;
    public double Brightness { get; set; } = 0.15;
    public bool Heartbeat { get; set; } = true;
    public bool Pulse { get; set; }
    public bool Silent { get; set; }
    /// <summary>Motor der Fahrprobe, 0 ist aus, 1 volle Drehzahl.</summary>
    public double Engine { get; set; }
    private double _engine, _motor;
    private long _shot = long.MinValue / 2;

    // ---------- Takt, Bass und Thema ----------

    private const int Sixteenth = Rate * 15 / 100; // 100 Schläge pro Minute
    /// <summary>Wie viel von der Band mitspielt: ab 0,2 der Bass, ab 0,45 das Schlagzeug, ab 0,7 treibende Läufe.</summary>
    public double Energy { get; set; }
    /// <summary>Fahrtwind, 0 bis 1.</summary>
    public double Wind { get; set; }
    private double _energy, _wind, _theme, _duck, _bassHz = 65.4, _bassPhase, _bassLevel, _bassLow, _hat, _hatLow, _clapLow, _clapBand, _windLow, _windBand;
    private long _kick = long.MinValue / 2, _clap = long.MinValue / 2, _hatAt = long.MinValue / 2, _bar;
    private double _hatLoud;
    private Theme _playing;
    private int _measure = -1;

    public enum Theme { None, Box, Full }

    // Das Thema: Takte zu vier Schlägen, Töne in Halbtönen über dem tiefen C
    private static readonly int[][] Changes = [[-3, 4, 9, 12], [-7, 5, 9, 12], [0, 7, 12, 16], [-5, 2, 7, 14], [-3, 4, 9, 16], [-7, 5, 9, 14], [-5, 2, 11, 14], [0, 7, 12, 19]];
    private static readonly (double Beat, double Length, int Tone)[] Melody =
    [
        (0, 1.5, 28), (1.5, 0.5, 26), (2, 1, 24), (3, 1, 28), (4, 2, 33), (6, 1, 31), (7, 1, 28), (8, 1.5, 31), (9.5, 0.5, 28), (10, 1, 24), (11, 1, 26), (12, 3, 26), (15, 0.5, 23), (15.5, 0.5, 26),
        (16, 1.5, 28), (17.5, 0.5, 26), (18, 1, 24), (19, 1, 28), (20, 2, 33), (22, 1, 36), (23, 1, 33), (24, 1.5, 31), (25.5, 0.5, 33), (26, 1, 35), (27, 1, 31), (28, 4, 36)
    ];
    private struct Lead { public double Hz, Volume; public long From, To; }
    private readonly List<Lead> _leads = [];
    private readonly double[] _leadPhase = new double[3];
    private double _leadHz = 523, _leadLow, _leadLevel;

    /// <summary>Das Thema beginnt immer vorn. Ein eigener <see cref="Chord"/> beendet es.</summary>
    public void Play(Theme theme) { lock (_gate) { if (_playing == theme) return; _playing = theme; _bar = _n; _measure = -1; } }

    // ---------- Stimme und Luft ----------

    private struct Syllable { public double From, To, Length, Volume, Pan, Wobble; public long At; }
    private struct Gust { public double Pan, Volume, Length, Low, Band; public bool Up; public long At; }
    private readonly List<Syllable> _voice = [];
    private readonly List<Gust> _gusts = [];

    /// <summary>Funke sagt etwas in seiner Sprache, passend zum Akkord.</summary>
    public void Chirp(Mood mood, double pan = 0, double volume = 0.13)
    {
        lock (_gate)
        {
            if (_voice.Count > 12) return;
            double Tone(int step) => _goal[step % 4] * Math.Pow(2, 3 + step / 4);
            (double At, double From, double To, double Length, double Wobble)[] line = mood switch
            {
                Mood.Happy => [(0, Tone(1), Tone(2), 0.09, 0), (0.11, Tone(2), Tone(3), 0.09, 0), (0.22, Tone(3), Tone(5), 0.20, 0.02)],
                Mood.Wow => [(0, Tone(1), Tone(5), 0.42, 0.03)],
                Mood.Dizzy => [(0, Tone(5), Tone(2), 0.30, 0.09), (0.32, Tone(3), Tone(0), 0.38, 0.12)],
                Mood.Focus => [(0, Tone(1), Tone(1) * 1.04, 0.07, 0), (0.10, Tone(2), Tone(2) * 1.04, 0.10, 0)],
                Mood.Sleepy => [(0, Tone(2), Tone(0), 0.55, 0.015)],
                _ => [(0, Tone(2), Tone(3), 0.12, 0), (0.15, Tone(1), Tone(2), 0.16, 0.01)]
            };
            foreach (var (at, from, to, length, wobble) in line) _voice.Add(new Syllable { From = from, To = to, Length = length, Volume = volume, Pan = pan, Wobble = wobble, At = _n + (long)(at * Rate) });
        }
    }

    /// <summary>Etwas saust vorbei.</summary>
    public void Whoosh(double pan = 0, double volume = 0.3, double seconds = 0.55, bool up = false)
    {
        lock (_gate) { if (_gusts.Count > 5) _gusts.RemoveAt(0); _gusts.Add(new Gust { Pan = pan, Volume = volume, Length = seconds, Up = up, At = _n }); }
    }
    private double _bright = 0.15;

    /// <summary>Neuer Akkord: Halbtöne über dem tiefen C, die Stimmen gleiten dorthin.</summary>
    public void Chord(params int[] semitones)
    {
        lock (_gate) { _playing = Theme.None; Tune(semitones); }
    }

    private void Tune(int[] semitones) { for (var i = 0; i < 4; i++) _goal[i] = 65.406 * Math.Pow(2, semitones[i % semitones.Length] / 12.0); }

    /// <summary>Kurzer, trockener Schlag für Schüsse und Treffer.</summary>
    public void Shot() { lock (_gate) _shot = _n; }
    public void Impact() { lock (_gate) _hit = _n; }

    /// <param name="step">Stufe im aktuellen Akkord, höher = heller.</param>
    public void Ring(int step, double volume = 0.16, double pan = 0)
    {
        lock (_gate)
        {
            if (_bells.Count > 24) _bells.RemoveAt(0);
            _bells.Add(new Bell { Hz = _goal[step % 4] * Math.Pow(2, 2 + step / 4 % 3), Volume = volume, Pan = pan, From = _n });
        }
    }

    public void Start()
    {
        if (!OperatingSystem.IsWindows()) { new Thread(Feed) { IsBackground = true, Name = T("Musik") }.Start(); return; }
        Task.Run(() =>
        {
            try
            {
                var output = new WasapiOut(AudioClientShareMode.Shared, 60);
                output.Init(this);
                output.Play();
                lock (_gate) { if (!_disposed) { _output = output; return; } }
                output.Dispose();
            }
            catch (Exception) { } // ohne Lautsprecher bleibt es still
        });
    }

    /// <summary>Linux und macOS: SDL ist für die Controller ohnehin dabei und kann auch Ton.</summary>
    private unsafe void Feed()
    {
        SDL.SDL_AudioStream* stream = null;
        try
        {
            if (!SDL.SDL3.SDL_InitSubSystem(SDL.SDL_InitFlags.SDL_INIT_AUDIO)) return;
            var spec = new SDL.SDL_AudioSpec { format = SDL.SDL3.SDL_AUDIO_F32, channels = 2, freq = Rate };
            stream = SDL.SDL3.SDL_OpenAudioDeviceStream(SDL.SDL3.SDL_AUDIO_DEVICE_DEFAULT_PLAYBACK, &spec, null, 0);
            if (stream is null || !SDL.SDL3.SDL_ResumeAudioStreamDevice(stream)) return;
            var block = new float[Rate / 50 * 2];
            while (!_disposed)
            {
                // Immer rund 80 Millisekunden Vorrat
                if (SDL.SDL3.SDL_GetAudioStreamQueued(stream) > block.Length * 4 * 4) { Thread.Sleep(8); continue; }
                Read(block, 0, block.Length);
                Fed += block.Length;
                fixed (float* data = block) if (!SDL.SDL3.SDL_PutAudioStreamData(stream, (nint)data, block.Length * 4)) return;
            }
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { } // ohne Ton geht es auch
        finally { if (stream is not null) SDL.SDL3.SDL_DestroyAudioStream(stream); }
    }

    /// <summary>Wie viele Werte schon ans Gerät gingen, für die Tests.</summary>
    internal long Fed { get; private set; }

    public int Read(float[] buffer, int offset, int count)
    {
        lock (_gate)
        {
            for (var i = 0; i < count; i += 2) (buffer[offset + i], buffer[offset + i + 1]) = Next();
            _bells.RemoveAll(b => _n - b.From > Rate * 4);
            _voice.RemoveAll(v => (_n - v.At) / (double)Rate > v.Length + 0.05);
            _gusts.RemoveAll(g => (_n - g.At) / (double)Rate > g.Length);
            _leads.RemoveAll(l => _n > l.To);
        }
        return count;
    }

    private (float, float) Next()
    {
        const double dt = 1.0 / Rate;
        var t = _n * dt;
        _pad += (Pad - _pad) * dt * 1.5;
        _bright += (Brightness - _bright) * dt * 1.5;
        _riser += (Charge - _riser) * dt * 14;
        _master += ((Silent ? 0 : 1) - _master) * dt * (Silent ? 5 : 1.2);

        // Fläche: vier Stimmen, je zwei leicht verstimmte Sägezähne
        double left = 0, right = 0;
        for (var v = 0; v < 4; v++)
        {
            _hz[v] += (_goal[v] - _hz[v]) * dt * 5;
            for (var d = 0; d < 2; d++)
            {
                ref var phase = ref _phase[v * 2 + d];
                phase += _hz[v] * (d == 0 ? 0.9975 : 1.0025) * dt;
                phase -= Math.Floor(phase);
                var saw = (phase * 2 - 1) * (v == 0 ? 0.24 : 0.2);
                if ((v + d) % 2 == 0) { left += saw; right += saw * 0.45; } else { right += saw; left += saw * 0.45; }
            }
        }
        var cut = Math.Clamp(0.012 + 0.10 * _bright * (0.8 + 0.2 * Math.Sin(t * 0.7)) + 0.05 * _riser, 0, 0.6);
        _low += (left - _low) * cut; _low2 += (_low - _low2) * cut;
        _band += (right - _band) * cut; _band2 += (_band - _band2) * cut;
        _duck *= 1 - dt * 7;
        left = _low2 * _pad * (1 - 0.45 * _duck); right = _band2 * _pad * (1 - 0.45 * _duck);

        // Herzschlag, wird beim Aufladen schneller
        if (Heartbeat)
        {
            _heart += dt * (0.9 + 2.6 * _riser);
            if (_heart >= 1) { _heart -= 1; _heartAt = t; }
            foreach (var (delay, volume) in ((double, double)[])[(0, 0.5), (0.22, 0.32)])
            {
                var age = t - _heartAt - delay;
                if (age is < 0 or > 0.4) continue;
                var thump = Math.Sin(2 * Math.PI * (46 * age + 2.2 * (1 - Math.Exp(-age * 30)))) * Math.Exp(-age * 13) * volume;
                left += thump; right += thump;
            }
        }
        // Anlauf: steigender Ton und Rauschen
        var noise = _random.NextDouble() * 2 - 1;
        if (_riser > 0.004)
        {
            _sweep += (70 + 720 * _riser * _riser) * dt;
            _sweep -= Math.Floor(_sweep);
            var tremolo = 0.6 + 0.4 * Math.Sin(2 * Math.PI * (5 + 16 * _riser) * t);
            var rise = (Math.Sin(2 * Math.PI * _sweep) * 0.12 + noise * 0.05 * _riser) * _riser * _riser * tremolo;
            left += rise; right += rise;
        }
        // Motor
        _engine += (Engine - _engine) * dt * 6;
        if (_engine > 0.003)
        {
            _motor += (38 + 150 * _engine) * dt;
            if (_motor > 1000) _motor -= 1000;
            var w = 2 * Math.PI * _motor;
            var hum = Math.Tanh(1.8 * (Math.Sin(w) + 0.6 * Math.Sin(2 * w + 0.4) + 0.35 * Math.Sin(3 * w) + 0.3 * Math.Sin(w / 2))) * 0.15 * Math.Min(1, _engine * 5) + noise * 0.03 * _engine;
            left += hum; right += hum;
        }
        var shot = (_n - _shot) * dt;
        if (shot is >= 0 and < 0.6)
        {
            var knock = noise * Math.Exp(-shot * 30) * 0.3 + Math.Sin(2 * Math.PI * (55 * shot + 5 * (1 - Math.Exp(-shot * 22)))) * Math.Exp(-shot * 13) * 0.5;
            left += knock; right += knock;
        }
        // Einschlag
        var since = (_n - _hit) * dt;
        if (since is >= 0 and < 5)
        {
            var boom = Math.Sin(2 * Math.PI * (34 * since + 9 * (1 - Math.Exp(-since * 9)))) * Math.Exp(-since * 1.3) * 0.9;
            var crash = noise * Math.Exp(-since * 5) * 0.34;
            left += boom + crash; right += boom - crash;
        }
        if (_n % Sixteenth == 0) Beat();
        var (bandL, bandR) = Band(noise, dt);
        left += bandL; right += bandR;
        // Ruhige Glockenfolge
        if (Pulse && _n % (Rate * 3 / 10) == 0)
        {
            var step = (int)(_n / (Rate * 3 / 10));
            if (_bells.Count < 20) _bells.Add(new Bell { Hz = _goal[new[] { 0, 2, 1, 3, 2, 1, 3, 2 }[step % 8]] * (step % 3 == 0 ? 8 : 4), Volume = 0.045, Pan = Math.Sin(step * 1.3) * 0.7, From = _n });
        }
        foreach (var b in _bells)
        {
            var age = (_n - b.From) * dt;
            var tone = Math.Sin(2 * Math.PI * b.Hz * age + 1.4 * Math.Exp(-age * 6) * Math.Sin(2 * Math.PI * b.Hz * 3.01 * age)) * Math.Exp(-age * 2.6) * Math.Min(1, age * 400) * b.Volume;
            left += tone * (1 - b.Pan * 0.7); right += tone * (1 + b.Pan * 0.7);
        }
        var (wetL, wetR) = Reverb((float)(left + right) * 0.5f);
        _n++;
        return ((float)(Math.Tanh(left + wetL) * 0.7 * _master), (float)(Math.Tanh(right + wetR) * 0.7 * _master));
    }

    /// <summary>Jedes Sechzehntel: wer jetzt einsetzt.</summary>
    private void Beat()
    {
        var at = _n - _bar;
        var step = (int)(at / Sixteenth); // seit Beginn des Themas
        if (_playing != Theme.None && at >= 0)
        {
            if (step / 16 != _measure) { _measure = step / 16; Tune(Changes[_measure % Changes.Length]); }
            var beat = step % 128 / 4.0;
            foreach (var (when, length, tone) in Melody)
            {
                if (Math.Abs(when - beat) > 0.01) continue;
                var hz = 65.406 * Math.Pow(2, tone / 12.0);
                if (_playing == Theme.Full) _leads.Add(new Lead { Hz = hz, Volume = 1, From = _n, To = _n + (long)(length * 4 * Sixteenth * 0.94) });
                _bells.Add(new Bell { Hz = hz * 2, Volume = _playing == Theme.Full ? 0.06 : 0.16, Pan = Math.Sin(when * 1.7) * 0.4, From = _n });
            }
        }
        var bar = (_playing == Theme.None ? (int)(_n / Sixteenth) : step) % 16;
        if (_energy > 0.2 && bar is 0 or 6 or 10 or 14) { _bassHz = _goal[0] * (bar == 14 ? 1.5 : 1); _bassLevel = 1; }
        if (_energy > 0.45 && bar % 4 == 0) { _kick = _n; _duck = 1; }
        if (_energy > 0.6 && bar % 8 == 4) _clap = _n;
        if (_energy > 0.5) { _hatAt = _n; _hatLoud = bar % 4 == 2 ? 1 : bar % 2 == 0 ? 0.35 : _energy > 0.75 ? 0.22 : 0; }
        if (_energy > 0.7 && _bells.Count < 22)
            _bells.Add(new Bell { Hz = _goal[new[] { 0, 2, 3, 1, 2, 3, 0, 3 }[bar % 8]] * (bar % 3 == 0 ? 8 : 4), Volume = 0.05 * (_energy - 0.5) * 2, Pan = bar % 2 == 0 ? -0.8 : 0.8, From = _n });
    }

    /// <summary>Bass, Schlagzeug, Leitstimme, Funkes Stimme und alles, was rauscht.</summary>
    private (double, double) Band(double noise, double dt)
    {
        _energy += (Energy - _energy) * dt * 2.5;
        _wind += (Wind - _wind) * dt * 4;
        double left = 0, right = 0;

        // Bass: runder Sägezahn mit Biss am Anfang
        _bassLevel *= 1 - dt * 3.2;
        _bassPhase += _bassHz * dt;
        _bassPhase -= Math.Floor(_bassPhase);
        var raw = Math.Sin(2 * Math.PI * _bassPhase) + 0.35 * (_bassPhase * 2 - 1);
        _bassLow += (raw - _bassLow) * (0.03 + 0.12 * _bassLevel);
        var bass = _bassLow * _bassLevel * 0.30 * Math.Clamp((_energy - 0.15) * 4, 0, 1) * (1 - 0.6 * _duck);
        left += bass; right += bass;

        var drums = Math.Clamp((_energy - 0.4) * 2.5, 0, 1);
        if (drums > 0)
        {
            var age = (_n - _kick) * dt;
            if (age < 0.5)
            {
                var kick = Math.Sin(2 * Math.PI * (48 * age + 5.5 * (1 - Math.Exp(-age * 38)))) * Math.Exp(-age * 9) * 0.62 * drums;
                left += kick; right += kick;
            }
            age = (_n - _clap) * dt;
            if (age < 0.4)
            {
                // Mehrere Hände, deshalb kurz hintereinander
                var hands = age < 0.03 ? Math.Exp(-age % 0.011 * 260) : Math.Exp(-(age - 0.03) * 17);
                _clapBand += 0.24 * (noise - _clapLow - 0.55 * _clapBand); _clapLow += 0.24 * _clapBand;
                var clap = _clapBand * hands * 0.34 * drums;
                left += clap * 0.9; right += clap;
            }
            age = (_n - _hatAt) * dt;
            _hat += (noise - _hat) * 0.45; // nur das ganz Hohe bleibt übrig, und davon wird es wieder weich
            _hatLow += (noise - _hat - _hatLow) * 0.6;
            var hat = _hatLow * Math.Exp(-age * 55) * 0.10 * _hatLoud * drums;
            left += hat * 0.8; right += hat * 1.2;
        }

        // Leitstimme: drei verstimmte Sägezähne hinter einem weichen Filter
        var level = 0.0;
        foreach (var l in _leads)
        {
            if (_n < l.From || _n > l.To) continue;
            _leadHz += (l.Hz - _leadHz) * dt * 45;
            level = l.Volume;
        }
        _leadLevel += (level - _leadLevel) * dt * (level > _leadLevel ? 28 : 7);
        _theme += ((_playing == Theme.Full ? 1 : 0) - _theme) * dt * 1.5;
        if (_leadLevel > 0.002)
        {
            double sum = 0, vibrato = 1 + 0.004 * Math.Sin(2 * Math.PI * 5.2 * _n * dt);
            for (var i = 0; i < 3; i++)
            {
                _leadPhase[i] += _leadHz * vibrato * (1 + (i - 1) * 0.0045) * dt;
                _leadPhase[i] -= Math.Floor(_leadPhase[i]);
                sum += _leadPhase[i] * 2 - 1;
            }
            _leadLow += (sum / 3 - _leadLow) * 0.16;
            var lead = _leadLow * _leadLevel * 0.37 * _theme;
            left += lead; right += lead;
        }

        foreach (var v in _voice)
        {
            var age = (_n - v.At) * dt;
            if (age < 0 || age > v.Length + 0.04) continue;
            var bend = Math.Min(1, age / v.Length);
            // Phase eines gleitenden Tons
            var turns = v.From * age + (v.To - v.From) * (age < v.Length ? age * age / (2 * v.Length) : age - v.Length / 2);
            turns += v.Wobble * v.From / 60 * Math.Sin(2 * Math.PI * 11 * age);
            var w = 2 * Math.PI * turns;
            var open = Math.Sin(Math.PI * Math.Min(1, age / v.Length));
            var tone = (Math.Sin(w) + 0.35 * open * Math.Sin(2 * w) + 0.18 * open * Math.Sin(3 * w)) * Math.Min(1, age * 120) * Math.Clamp((v.Length + 0.04 - age) * 26, 0, 1) * v.Volume * (0.8 + 0.2 * bend);
            left += tone * (1 - v.Pan * 0.6); right += tone * (1 + v.Pan * 0.6);
        }
        for (var i = 0; i < _gusts.Count; i++)
        {
            var g = _gusts[i];
            var e = (_n - g.At) * dt / g.Length;
            if (e is < 0 or >= 1) continue;
            var hz = 260 + 1900 * (g.Up ? e * e : Math.Sin(Math.PI * Math.Pow(e, 0.7)));
            var f = 2 * Math.Sin(Math.PI * hz / Rate);
            g.Band += f * (noise - g.Low - 0.7 * g.Band); g.Low += f * g.Band;
            _gusts[i] = g;
            var air = g.Band * Math.Pow(Math.Sin(Math.PI * e), 1.5) * g.Volume;
            var pan = Math.Clamp(g.Pan * (2 * e - 0.4), -1, 1);
            left += air * (1 - pan * 0.8); right += air * (1 + pan * 0.8);
        }
        if (_wind > 0.004)
        {
            var f = 2 * Math.Sin(Math.PI * (180 + 620 * _wind + 90 * Math.Sin(_n * dt * 1.7)) / Rate);
            _windBand += f * (noise - _windLow - 0.9 * _windBand); _windLow += f * _windBand;
            var air = _windBand * _wind * 0.30;
            left += air * (0.8 + 0.2 * Math.Sin(_n * dt * 0.9)); right += air * (0.8 - 0.2 * Math.Sin(_n * dt * 0.9));
        }
        return (left, right);
    }

    private (float, float) Reverb(float input)
    {
        float l = 0, r = 0;
        for (var i = 0; i < 8; i++)
        {
            var line = _combs[i];
            ref var at = ref _at[i];
            var y = line[at];
            _damp[i] = y * 0.7f + _damp[i] * 0.3f;
            line[at] = input * 0.10f + _damp[i] * 0.90f;
            at = (at + 1) % line.Length;
            if (i < 4) l += y; else r += y;
        }
        for (var i = 0; i < 4; i++)
        {
            var line = _pass[i];
            ref var at = ref _at[8 + i];
            ref var x = ref i < 2 ? ref l : ref r;
            var y = line[at];
            line[at] = x + y * 0.5f;
            x = y - x * 0.5f;
            at = (at + 1) % line.Length;
        }
        return (l * 0.8f, r * 0.8f);
    }

    private volatile bool _disposed;

    public void Dispose()
    {
        Silent = true; // ausklingen lassen, dann Gerät freigeben
        Task.Delay(1500).ContinueWith(_ =>
        {
            WasapiOut? output;
            lock (_gate) { _disposed = true; (output, _output) = (_output, null); }
            try { output?.Dispose(); } catch (Exception) { }
        });
    }
}
