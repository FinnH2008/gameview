using Gameview.Core.Host;

namespace Gameview;

/// <summary>Kurze, selbst erzeugte Bedientöne.</summary>
public static class Sounds
{
    public static readonly byte[] Move = Tone(0.05, 0.10, 620);
    public static readonly byte[] Confirm = Tone(0.12, 0.16, 520, 780);
    public static readonly byte[] Back = Tone(0.10, 0.13, 520, 390);
    public static readonly byte[] Launch = Tone(0.45, 0.18, 392, 523, 784);

    private static byte[] Tone(double seconds, double volume, params double[] notes)
    {
        const int rate = 44100;
        var count = (int)(rate * seconds);
        using var stream = new MemoryStream();
        using var w = new BinaryWriter(stream);
        w.Write("RIFF"u8); w.Write(36 + count * 2); w.Write("WAVEfmt "u8);
        w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(rate); w.Write(rate * 2); w.Write((short)2); w.Write((short)16);
        w.Write("data"u8); w.Write(count * 2);
        double phase = 0;
        for (var i = 0; i < count; i++)
        {
            var t = (double)i / count;
            phase += 2 * Math.PI * notes[Math.Min(notes.Length - 1, (int)(t * notes.Length))] / rate;
            var envelope = Math.Min(1, i / 200.0) * Math.Pow(1 - t, 2);
            w.Write((short)(Math.Sin(phase) * envelope * volume * short.MaxValue));
        }
        return stream.ToArray();
    }
}
