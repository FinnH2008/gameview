using Gameview.Core.Host;

namespace Gameview;

public enum Sfx { Move, Confirm, Back, Launch, Boot, Edge }

/// <summary>Selbst erzeugte Bedientöne. Jeder Skin hat seinen eigenen Klang.</summary>
public static class Sounds
{
    /// <param name="Root">Grundton in Hertz.</param>
    /// <param name="Partials">Lautstärke der Obertöne, bestimmt die Klangfarbe.</param>
    /// <param name="Decay">Höher = trockener.</param>
    private sealed record Voice(double Root, double[] Partials, double Decay, double Length, int[] Boot);

    private static readonly Dictionary<string, Voice> Voices = new()
    {
        ["xbox"] = new(392, [1, 0.25, 0.1], 3, 1, [0, 7, 12]),
        ["ps5"] = new(523, [1, 0, 0.08], 2, 1.8, [0, 4, 11, 14]),
        ["ps4"] = new(440, [1, 0.5, 0, 0.12], 2.4, 1.4, [0, 5, 9]),
        ["switch"] = new(880, [1, 0.1, 0.35], 6, 0.7, [0, 12]),
        ["gameview"] = new(330, [1, 0.6, 0.3, 0.15], 4, 1, [0, 3, 7, 12])
    };

    private static readonly Dictionary<(string, Sfx), byte[]> Cache = [];

    public static byte[] Get(string skin, Sfx sfx)
    {
        if (Cache.TryGetValue((skin, sfx), out var wav)) return wav;
        var v = Voices.GetValueOrDefault(skin) ?? Voices["xbox"];
        return Cache[(skin, sfx)] = sfx switch
        {
            Sfx.Move => Render(v, 0.05, 0.09, 7),
            Sfx.Edge => Render(v, 0.06, 0.09, -12),
            Sfx.Confirm => Render(v, 0.14, 0.14, 5, 12),
            Sfx.Back => Render(v, 0.12, 0.12, 5, 0),
            Sfx.Launch => Render(v, 0.5, 0.17, 0, 7, 12),
            _ => Render(v, 1.5, 0.17, v.Boot)
        };
    }

    public static void Play(string skin, Sfx sfx) => WindowsTools.Play(Get(skin, sfx));

    // Die Töne setzen nacheinander ein und klingen gemeinsam aus.
    private static byte[] Render(Voice v, double seconds, double volume, params int[] semitones)
    {
        const int rate = 44100;
        var count = (int)(rate * seconds * v.Length);
        var step = count / (semitones.Length + 1);
        var mix = new double[count];
        for (var n = 0; n < semitones.Length; n++)
        {
            var hz = v.Root * Math.Pow(2, semitones[n] / 12.0);
            var start = n * step;
            for (var i = start; i < count; i++)
            {
                var t = (double)(i - start) / (count - start);
                var envelope = Math.Min(1, (i - start) / 200.0) * Math.Pow(1 - t, v.Decay);
                for (var p = 0; p < v.Partials.Length; p++)
                    mix[i] += Math.Sin(2 * Math.PI * hz * (p + 1) * (i - start) / rate) * v.Partials[p] * envelope;
            }
        }
        var peak = mix.Max(Math.Abs);
        using var stream = new MemoryStream();
        using var w = new BinaryWriter(stream);
        w.Write("RIFF"u8); w.Write(36 + count * 2); w.Write("WAVEfmt "u8);
        w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(rate); w.Write(rate * 2); w.Write((short)2); w.Write((short)16);
        w.Write("data"u8); w.Write(count * 2);
        foreach (var x in mix) w.Write((short)(x / Math.Max(peak, 1e-9) * volume * short.MaxValue));
        return stream.ToArray();
    }
}
