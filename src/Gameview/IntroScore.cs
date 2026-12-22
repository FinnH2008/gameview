using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace Gameview;

/// <summary>Filmmusik der Einführung, live berechnet: Flächen, Herzschlag, Anlauf, Einschlag und Glocken, alles mit Hall.</summary>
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
    private double _bright = 0.15;

    /// <summary>Neuer Akkord: Halbtöne über dem tiefen C, die Stimmen gleiten dorthin.</summary>
    public void Chord(params int[] semitones)
    {
        lock (_gate) for (var i = 0; i < 4; i++) _goal[i] = 65.406 * Math.Pow(2, semitones[i % semitones.Length] / 12.0);
    }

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
        if (!OperatingSystem.IsWindows()) return;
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

    public int Read(float[] buffer, int offset, int count)
    {
        lock (_gate)
        {
            for (var i = 0; i < count; i += 2) (buffer[offset + i], buffer[offset + i + 1]) = Next();
            _bells.RemoveAll(b => _n - b.From > Rate * 4);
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
                var saw = (phase * 2 - 1) * (v == 0 ? 0.32 : 0.2);
                if ((v + d) % 2 == 0) { left += saw; right += saw * 0.45; } else { right += saw; left += saw * 0.45; }
            }
        }
        var cut = Math.Clamp(0.012 + 0.10 * _bright * (0.8 + 0.2 * Math.Sin(t * 0.7)) + 0.05 * _riser, 0, 0.6);
        _low += (left - _low) * cut; _low2 += (_low - _low2) * cut;
        _band += (right - _band) * cut; _band2 += (_band - _band2) * cut;
        left = _low2 * _pad; right = _band2 * _pad;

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

    private bool _disposed;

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
