using System.Collections.Concurrent;
using Gameview.Core.Host;

namespace Gameview;

public enum Sfx { Move, Confirm, Back, Launch, Boot, Edge, Tab, Open, Notify }

/// <summary>
/// Selbst berechnete Bedientöne in Stereo mit Raumklang. Jeder Skin hat eine eigene Klangwelt:
/// Energie (Xbox), Glas (PS5), warmes E-Piano (PS4), Holz (Switch) und gezupftes Metall (Gameview).
/// </summary>
public static class Sounds
{
    public const int Rate = 48000;
    private static readonly ConcurrentDictionary<(string, Sfx), byte[]> Cache = new();

    public static byte[] Get(string skin, Sfx sfx) => Cache.GetOrAdd((skin, sfx), static key => Render(key.Item1, key.Item2));

    public static void Play(string skin, Sfx sfx) => WindowsTools.Play(Get(skin, sfx));

    /// <summary>Alle Töne eines Skins vorab rechnen, damit der erste Druck nicht wartet.</summary>
    public static void Warm(string skin) => Task.Run(() => { foreach (var sfx in Enum.GetValues<Sfx>()) Get(skin, sfx); });

    private enum Voice { Energy, Glass, Keys, Wood, Felt }

    private static byte[] Render(string skin, Sfx sfx)
    {
        var (voice, root, wet, size) = skin switch
        {
            "ps5" => (Voice.Glass, 72, 0.42, 0.86),
            "ps4" => (Voice.Keys, 69, 0.34, 0.80),
            "switch" => (Voice.Wood, 76, 0.12, 0.55),
            "gameview" => (Voice.Felt, 62, 0.36, 0.84),
            _ => (Voice.Energy, 67, 0.22, 0.72)
        };
        var seconds = sfx switch { Sfx.Boot => 4.2, Sfx.Launch => 2.2, Sfx.Notify => 1.4, Sfx.Confirm => 0.9, Sfx.Open or Sfx.Back => 0.7, Sfx.Tab => 0.5, _ => 0.32 };
        var mix = new Mix(seconds, skin.Length * 977 + (int)sfx);

        void Note(double at, int step, double volume, double length = 0.5, double pan = 0)
        {
            var hz = 440 * Math.Pow(2, (root + step - 69) / 12.0);
            switch (voice)
            {
                case Voice.Glass:
                    mix.Partials(at, hz, volume, length * 1.5, pan, 0.002, (1, 1, 1), (2.76, 0.32, 0.55), (5.4, 0.14, 0.32), (8.93, 0.05, 0.2), (1.004, 0.5, 0.9));
                    break;
                case Voice.Keys:
                    mix.Fm(at, hz, 1, 1.6, volume, length, pan);
                    mix.Fm(at, hz * 1.003, 14, 0.5, volume * 0.18, length * 0.25, -pan);
                    break;
                case Voice.Wood:
                    mix.Partials(at, hz, volume, length * 0.45, pan, 0.001, (1, 1, 1), (3.9, 0.34, 0.22), (9.2, 0.10, 0.08));
                    mix.Noise(at, 0.006, 4200, 4200, 1.4, volume * 0.7, pan);
                    break;
                case Voice.Felt:
                    // Weicher Hammer auf Filz, dazu ein Hauch Luft wie von einer Schiebetür
                    mix.Partials(at, hz, volume, length * 1.15, pan, 0.006, (1, 1, 1), (2.0, 0.16, 0.5), (3.01, 0.06, 0.24), (0.5, 0.42, 1.1), (1.002, 0.45, 0.9));
                    mix.Noise(at, 0.045, 700, 2300, 1.1, volume * 0.22, pan);
                    break;
                default:
                    mix.Fm(at, hz, 2, 0.9, volume * 0.8, length * 0.7, pan);
                    mix.Partials(at, hz / 2, volume * 0.5, length * 0.8, -pan, 0.004, (1, 1, 1), (1.006, 0.7, 0.9), (3, 0.12, 0.3));
                    break;
            }
        }

        double level;
        switch (sfx)
        {
            case Sfx.Move:
                level = 0.20;
                mix.Noise(0, 0.018, voice == Voice.Wood ? 3000 : 5200, 2400, 2, 0.5, 0);
                Note(0.001, voice == Voice.Wood ? 0 : 12, 0.55, 0.11);
                if (voice == Voice.Energy) mix.Thump(0, 190, 90, 0.05, 0.5);
                break;
            case Sfx.Edge:
                level = 0.24;
                mix.Thump(0, 130, 55, 0.13, 1);
                mix.Noise(0, 0.05, 500, 220, 1, 0.5, 0);
                break;
            case Sfx.Tab:
                level = 0.24;
                mix.Noise(0, 0.20, 700, 5000, 1.6, 0.55, -0.5, 0.45);
                Note(0.03, 7, 0.4, 0.2, -0.2);
                Note(0.08, 14, 0.35, 0.22, 0.25);
                break;
            case Sfx.Confirm:
                level = 0.36;
                mix.Thump(0, 220, 80, 0.07, 0.6);
                mix.Noise(0, 0.025, 6500, 3000, 1.5, 0.45, 0);
                Note(0.004, 0, 0.6, 0.45, -0.15);
                Note(0.065, 7, 0.55, 0.55, 0.15);
                Note(0.11, 12, 0.3, 0.6);
                break;
            case Sfx.Back:
                level = 0.28;
                mix.Noise(0, 0.14, 3800, 500, 1.4, 0.45, 0.3);
                Note(0.004, 7, 0.45, 0.25, 0.15);
                Note(0.07, 0, 0.55, 0.32, -0.15);
                break;
            case Sfx.Open:
                level = 0.32;
                mix.Noise(0, 0.22, 400, 4200, 1.2, 0.55, -0.3, 0.6);
                mix.Thump(0.02, 160, 62, 0.12, 0.45);
                Note(0.05, 0, 0.35, 0.4, -0.3);
                Note(0.09, 4, 0.35, 0.4);
                Note(0.13, 9, 0.35, 0.45, 0.3);
                break;
            case Sfx.Notify:
                level = 0.34;
                Note(0, 12, 0.6, 0.6, -0.25);
                Note(0.13, 19, 0.55, 0.8, 0.25);
                mix.Noise(0.12, 0.3, 8000, 11000, 3, 0.08, 0, 0.3);
                break;
            case Sfx.Launch:
                level = 0.55;
                mix.Noise(0, 0.55, 250, 7000, 1.3, 0.8, 0, 0.92);
                mix.Thump(0.52, 120, 34, 0.6, 1);
                mix.Noise(0.52, 0.5, 5000, 900, 0.8, 0.3, 0);
                foreach (var (step, at, pan) in new[] { (-12, 0.52, 0.0), (0, 0.54, -0.4), (7, 0.58, 0.4), (12, 0.63, -0.2), (19, 0.70, 0.25) }) Note(at, step, 0.34, 1.2, pan);
                break;
            default:
                // Jeder Skin begrüßt mit eigener Tonfolge über einer weichen Fläche
                level = 0.55;
                var (melody, chord) = voice switch
                {
                    Voice.Glass => (new[] { 0, 7, 11, 14, 19 }, new[] { -24, -12, -5, 4 }),
                    Voice.Keys => (new[] { 0, 5, 9, 12, 17 }, new[] { -24, -12, -7, 2 }),
                    Voice.Wood => (new[] { 0, 4, 7, 12 }, new[] { -24, -12, -8, -5 }),
                    Voice.Felt => (new[] { 0, 3, 7, 10, 15 }, new[] { -24, -12, -5, 3 }),
                    _ => (new[] { 0, 7, 12, 19 }, new[] { -24, -12, -5, 0 })
                };
                for (var i = 0; i < chord.Length; i++)
                    mix.Pad(0, 440 * Math.Pow(2, (root + chord[i] - 69) / 12.0), 0.14, 3.2, i % 2 == 0 ? -0.6 : 0.6);
                mix.Noise(0, 1.1, 200, 4200, 1.2, 0.35, 0, 0.95);
                mix.Thump(1.08, 100, 36, 0.9, 0.7);
                var gap = voice == Voice.Wood ? 0.11 : 0.17;
                for (var i = 0; i < melody.Length; i++) Note(1.08 + i * gap, melody[i], 0.42 - 0.03 * i, 1.6, -0.5 + i * 0.25);
                break;
        }
        return mix.Wav(level, wet, size);
    }

    /// <summary>Zwei Kanäle, in die Stimmen addiert werden.</summary>
    private sealed class Mix(double seconds, int seed)
    {
        private readonly double[] _l = new double[(int)(seconds * Rate)], _r = new double[(int)(seconds * Rate)];
        private readonly Random _random = new(seed);

        private void Add(int i, double v, double pan)
        {
            var a = (pan + 1) * Math.PI / 4;
            _l[i] += v * Math.Cos(a);
            _r[i] += v * Math.Sin(a);
        }

        /// <summary>Einzelne Teiltöne, jeder mit eigener Lautstärke und eigenem Ausklang: so klingen Glas, Holz und Metall.</summary>
        public void Partials(double at, double hz, double volume, double length, double pan, double attack, params (double Ratio, double Volume, double Length)[] partials)
        {
            var from = (int)(at * Rate);
            foreach (var p in partials)
            {
                var f = hz * p.Ratio;
                if (f > Rate / 2.2) continue;
                var tau = length * p.Length / 5;
                for (var i = from; i < _l.Length; i++)
                {
                    var t = (double)(i - from) / Rate;
                    if (t > tau * 8) break;
                    Add(i, Math.Sin(2 * Math.PI * f * t) * volume * p.Volume * Math.Exp(-t / tau) * Math.Min(1, t / attack), pan);
                }
            }
        }

        /// <summary>Frequenzmodulation: am Anfang hell, dann rund.</summary>
        public void Fm(double at, double hz, double ratio, double index, double volume, double length, double pan)
        {
            var from = (int)(at * Rate);
            var tau = length / 4.5;
            for (var i = from; i < _l.Length; i++)
            {
                var t = (double)(i - from) / Rate;
                if (t > tau * 8) break;
                var bright = index * Math.Exp(-t / (tau * 0.35));
                Add(i, Math.Sin(2 * Math.PI * hz * t + bright * Math.Sin(2 * Math.PI * hz * ratio * t)) * volume * Math.Exp(-t / tau) * Math.Min(1, t / 0.003), pan);
            }
        }

        /// <summary>Weiche Fläche aus leicht verstimmten Sinustönen.</summary>
        public void Pad(double at, double hz, double volume, double length, double pan)
        {
            var from = (int)(at * Rate);
            var to = Math.Min(_l.Length, from + (int)(length * Rate));
            for (var i = from; i < to; i++)
            {
                var t = (double)(i - from) / Rate;
                var envelope = Math.Pow(Math.Sin(Math.PI * Math.Pow((double)(i - from) / (to - from), 0.6)), 2) * volume;
                for (var d = -1; d <= 1; d++)
                {
                    var f = hz * (1 + d * 0.0035);
                    var v = Math.Sin(2 * Math.PI * f * t) + 0.25 * Math.Sin(4 * Math.PI * f * t + d) + 0.08 * Math.Sin(6 * Math.PI * f * t);
                    Add(i, v * envelope / 2.2, Math.Clamp(pan + d * 0.4, -1, 1));
                }
            }
        }

        /// <summary>Tiefer Schlag, dessen Tonhöhe schnell fällt.</summary>
        public void Thump(double at, double from, double to, double length, double volume)
        {
            var start = (int)(at * Rate);
            double phase = 0, tau = length / 4;
            for (var i = start; i < _l.Length; i++)
            {
                var t = (double)(i - start) / Rate;
                if (t > tau * 8) break;
                phase += (to + (from - to) * Math.Exp(-t / (tau * 0.5))) / Rate;
                Add(i, Math.Sin(2 * Math.PI * phase) * volume * Math.Exp(-t / tau) * Math.Min(1, t / 0.002), 0);
            }
        }

        /// <summary>Gefiltertes Rauschen mit wandernder Tonhöhe: Luft, Wischen, Anschlag.</summary>
        /// <param name="peak">Stelle der größten Lautstärke, 0 bis 1.</param>
        public void Noise(double at, double length, double from, double to, double q, double volume, double pan, double peak = 0.08)
        {
            var start = (int)(at * Rate);
            var count = (int)(length * Rate);
            Span<double> low = stackalloc double[2];
            Span<double> band = stackalloc double[2];
            Span<double> soft = stackalloc double[2];
            Span<double> softer = stackalloc double[2];
            for (var i = 0; i < count && start + i < _l.Length; i++)
            {
                var x = (double)i / count;
                var cut = 2 * Math.Sin(Math.PI * Math.Min(from * Math.Pow(to / from, x), Rate / 6.5) / Rate);
                var envelope = x < peak ? Math.Pow(x / peak, 1.5) : Math.Pow(1 - (x - peak) / (1 - peak), 2.2);
                // Links und rechts eigenes Rauschen: klingt weit statt wie ein Punkt
                for (var c = 0; c < 2; c++)
                {
                    low[c] += cut * band[c];
                    band[c] += cut * (_random.NextDouble() * 2 - 1 - low[c] - band[c] / q);
                    // Zweimal nachgeglättet, sonst zischt es
                    var smooth = Math.Min(1, cut * 0.9);
                    soft[c] += smooth * (band[c] - soft[c]);
                    softer[c] += smooth * (soft[c] - softer[c]);
                    var v = softer[c] * 1.6 * envelope * volume * 0.5 * (c == 0 ? Math.Min(1, 1 - pan) : Math.Min(1, 1 + pan));
                    (c == 0 ? _l : _r)[start + i] += v;
                }
            }
        }

        /// <summary>Hall aus Kammfiltern und Allpässen, links und rechts verschieden lang.</summary>
        private static double[] Reverb(double[] dry, double size, int spread)
        {
            var wet = new double[dry.Length];
            foreach (var length in (int[])[1215, 1293, 1390, 1476, 1548, 1623, 1695, 1760])
            {
                var line = new double[length + spread];
                double damped = 0;
                for (int i = 0, at = 0; i < dry.Length; i++, at = (at + 1) % line.Length)
                {
                    var echo = line[at];
                    damped = echo * 0.72 + damped * 0.28;
                    line[at] = dry[i] + damped * size;
                    wet[i] += echo / 8;
                }
            }
            foreach (var length in (int[])[605, 480, 371, 245])
            {
                var line = new double[length + spread];
                for (int i = 0, at = 0; i < wet.Length; i++, at = (at + 1) % line.Length)
                {
                    var held = line[at];
                    line[at] = wet[i] + held * 0.5;
                    wet[i] = held - wet[i];
                }
            }
            return wet;
        }

        public byte[] Wav(double level, double wet, double size)
        {
            double[] hallL = Reverb(_l, size, 0), hallR = Reverb(_r, size, 25);
            for (var i = 0; i < _l.Length; i++)
            {
                _l[i] += hallL[i] * wet;
                _r[i] += hallR[i] * wet;
            }
            var peak = 1e-9;
            for (var i = 0; i < _l.Length; i++) peak = Math.Max(peak, Math.Max(Math.Abs(_l[i]), Math.Abs(_r[i])));
            var count = _l.Length;
            var fade = Math.Min(count, (int)(Rate * (count > Rate ? 0.3 : 0.05)));
            var data = new byte[44 + count * 4];
            using var w = new BinaryWriter(new MemoryStream(data));
            w.Write("RIFF"u8); w.Write(36 + count * 4); w.Write("WAVEfmt "u8);
            w.Write(16); w.Write((short)1); w.Write((short)2); w.Write(Rate); w.Write(Rate * 4); w.Write((short)4); w.Write((short)16);
            w.Write("data"u8); w.Write(count * 4);
            for (var i = 0; i < count; i++)
            {
                var gain = level * Math.Min(1.0, (double)(count - 1 - i) / fade) / peak * short.MaxValue;
                w.Write((short)(_l[i] * gain));
                w.Write((short)(_r[i] * gain));
            }
            return data;
        }
    }
}
