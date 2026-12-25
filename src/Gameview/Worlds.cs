using System.Collections.Concurrent;
using System.Diagnostics;
using Avalonia.Platform;
using SkiaSharp;

namespace Gameview;

/// <summary>
/// Räumliche Welten, die die Grafikkarte für jedes Bild neu berechnet (Assets/worlds/*.sksl).
/// Läuft nur im Zeichen-Thread. Ohne Grafikkarte bleibt es bei Nebel und Lichtpunkten.
/// </summary>
internal sealed class Worlds
{
    /// <summary>Was alle Welten wissen. Aufbau wie in _common.sksl.</summary>
    public struct Scene
    {
        public float Time;
        public SKColor A, B;
        public (float X, float Y, float Z, float W) P, Q, V, F;
    }

    private static readonly ConcurrentDictionary<string, SKRuntimeEffect?> Effects = new();
    private static readonly HashSet<string> Warm = [];
    private static SKImage? _noise;
    private static GRContext? _warmFor;

    public static readonly string[] All = ["void", "nebula", "dunes", "tunnel", "road", "clouds", "orb", "silk", "sea", "blocks", "hall", "warp"];

    private static string Read(string name)
    {
        using var stream = AssetLoader.Open(new Uri($"avares://Gameview/Assets/worlds/{name}.sksl"));
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    /// <summary>Kennt der Treiber eine Welt nicht, ist sie null und die Lichtpunkte übernehmen.</summary>
    private static SKRuntimeEffect? Effect(string name) => Effects.GetOrAdd(name, static n =>
    {
        try { return SKRuntimeEffect.CreateShader(n[0] == '_' ? Read(n) : Read("_common") + Read(n), out _); }
        catch (Exception e) when (e is FileNotFoundException or InvalidOperationException) { return null; }
    });

    /// <summary>Fehlermeldung des Übersetzers, null wenn alles stimmt. Für die Tests.</summary>
    internal static string? Check(string name)
    {
        using var effect = SKRuntimeEffect.CreateShader(name[0] == '_' ? Read(name) : Read("_common") + Read(name), out var error);
        return effect is null ? error ?? "unbekannt" : null;
    }

    private static SKShader Noise()
    {
        if (_noise is null)
        {
            // Grün ist Rot um (37, 239) versetzt: so wird aus der Fläche ein räumliches Rauschen
            var v = new byte[65536];
            new Random(7).NextBytes(v);
            var pixels = new byte[65536 * 4];
            for (var y = 0; y < 256; y++)
                for (var x = 0; x < 256; x++)
                {
                    var o = (y * 256 + x) * 4;
                    (pixels[o], pixels[o + 1], pixels[o + 2], pixels[o + 3]) = (v[y * 256 + x], v[(y + 239) % 256 * 256 + (x + 37) % 256], v[(y + 113) % 256 * 256 + (x + 71) % 256], 255);
                }
            _noise = SKImage.FromPixelCopy(new SKImageInfo(256, 256, SKColorType.Rgba8888, SKAlphaType.Opaque), pixels);
        }
        return _noise.ToShader(SKShaderTileMode.Repeat, SKShaderTileMode.Repeat, new SKSamplingOptions(SKFilterMode.Linear));
    }

    /// <summary>Farbtöne sind für den Bildschirm gemischt, gerechnet wird mit Lichtmengen.</summary>
    private static float[] Light(SKColor c) => [MathF.Pow(c.Red / 255f, 2.2f), MathF.Pow(c.Green / 255f, 2.2f), MathF.Pow(c.Blue / 255f, 2.2f)];
    private static float[] Four((float X, float Y, float Z, float W) v) => [v.X, v.Y, v.Z, v.W];

    /// <summary>Eine Welt auf die ganze Fläche malen.</summary>
    public static bool Paint(SKCanvas canvas, string name, in Scene s, float width, float height)
    {
        if (Effect(name) is not { } effect) return false;
        var u = new SKRuntimeEffectUniforms(effect);
        void Set(string key, float[] value) { if (effect.Uniforms.Contains(key)) u[key] = value; }
        Set("R", [width, height]);
        if (effect.Uniforms.Contains("T")) u["T"] = s.Time;
        Set("A", Light(s.A)); Set("B", Light(s.B));
        Set("P", Four(s.P)); Set("Q", Four(s.Q)); Set("V", Four(s.V)); Set("F", Four(s.F));
        using var noise = Noise();
        var children = new SKRuntimeEffectChildren(effect);
        if (effect.Children.Contains("N")) children["N"] = noise;
        using var shader = effect.ToShader(u, children);
        using var paint = new SKPaint();
        paint.Shader = shader;
        canvas.DrawRect(0, 0, width, height, paint);
        return true;
    }

    /// <summary>
    /// Der Treiber übersetzt jede Welt beim ersten Zeichnen, das kann spürbar dauern. Deshalb vorab je Bild eine, winzig klein.
    /// </summary>
    /// <returns>true, wenn alle bereit sind.</returns>
    public static bool Prepare(GRContext context, IReadOnlyList<string> names)
    {
        if (_warmFor != context) { Warm.Clear(); _warmFor = context; }
        if (names.FirstOrDefault(n => !Warm.Contains(n)) is not { } next) return true;
        Warm.Add(next);
        using var tiny = SKSurface.Create(context, true, new SKImageInfo(16, 16, SKColorType.Rgba8888, SKAlphaType.Premul));
        if (tiny is null) return true;
        var watch = Stopwatch.StartNew();
        using (var image = next[0] == '_' ? tiny.Snapshot() : null)
            switch (next)
            {
                case "_blend": Blend(tiny.Canvas, image!, image, 0.5f, default, 1, 16, 16); break;
                case "_lens": Show(tiny.Canvas, image!, image!, default, 1, 16, 16); break;
                default: Paint(tiny.Canvas, next, new Scene { Time = 1, V = (0, 0, 1, 1) }, 16, 16); break;
            }
        tiny.Flush(true, true);
        // Ein Treiber, der hieran sekundenlang rechnet, ist auch mit dem Bild überfordert
        _spent += watch.Elapsed.TotalSeconds;
        Took[next] = watch.Elapsed.TotalSeconds;
        if (_spent > 12) foreach (var n in All) if (Warm.Add(n)) Effects[n] = null;
        return names.All(Warm.Contains);
    }

    private static double _spent;
    /// <summary>Wie lange der Treiber für jede Welt gebraucht hat, in Sekunden.</summary>
    internal static readonly ConcurrentDictionary<string, double> Took = new();

    public static bool Tried(string name) => Warm.Contains(name);
    /// <summary>Übersetzt und bereit zum Zeichnen.</summary>
    public static bool Knows(string name) => Warm.Contains(name) && Effect(name) is not null;

    // ---------- Zeichenflächen ----------

    // Flächen auf der Grafikkarte dürfen nur im Zeichen-Thread frei werden. Wer aufhört, legt sie hier ab.
    private static readonly ConcurrentQueue<(GRContext Context, SKSurface Surface)> Attic = new();
    public static void Sweep(GRContext? context)
    {
        while (Attic.TryPeek(out var old))
        {
            if (context is null || old.Context != context) return;
            if (Attic.TryDequeue(out old)) old.Surface.Dispose();
        }
    }

    private readonly Dictionary<string, (SKSurface Surface, int Width, int Height)> _surfaces = [];
    private GRContext? _context;

    /// <summary>Fläche mit Namen und Größe, wird von Bild zu Bild wiederverwendet.</summary>
    public SKSurface? Surface(GRContext context, string name, int width, int height)
    {
        if (_context != context) { Release(); _context = context; }
        if (_surfaces.TryGetValue(name, out var old))
        {
            if ((old.Width, old.Height) == (width, height)) return old.Surface;
            old.Surface.Dispose();
            _surfaces.Remove(name);
        }
        var s = SKSurface.Create(context, true, new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Premul));
        if (s is not null) _surfaces[name] = (s, width, height);
        return s;
    }

    /// <summary>Fläche, falls es sie schon gibt.</summary>
    public SKSurface? Peek(string name) => _surfaces.TryGetValue(name, out var s) ? s.Surface : null;

    public void Release()
    {
        if (_context is { } context) foreach (var s in _surfaces.Values) Attic.Enqueue((context, s.Surface));
        _surfaces.Clear();
        _context = null;
    }

    private static readonly SKSamplingOptions Smooth = new(SKCubicResampler.Mitchell), Linear = new(SKFilterMode.Linear);

    /// <summary>Die Welt ins Bild legen. Beim Wechsel bricht die neue als Lichtring aus der alten hervor.</summary>
    public static void Blend(SKCanvas canvas, SKImage world, SKImage? before, float progress, (float X, float Y) from, float time, float width, float height)
    {
        if (before is null || progress >= 1 || Effect("_blend") is not { } effect)
        {
            canvas.DrawImage(world, new SKRect(0, 0, width, height), Smooth);
            return;
        }
        // Beide Bilder auf dieselbe Größe bringen, gerechnet wird in Punkten der Fläche
        using var x = before.ToShader(SKShaderTileMode.Clamp, SKShaderTileMode.Clamp, Linear, SKMatrix.CreateScale((float)world.Width / before.Width, (float)world.Height / before.Height));
        using var y = world.ToShader(SKShaderTileMode.Clamp, SKShaderTileMode.Clamp, Linear);
        using var n = Noise();
        var u = new SKRuntimeEffectUniforms(effect) { ["R"] = new[] { width, height }, ["S"] = new[] { world.Width / width, world.Height / height }, ["C"] = new[] { from.X, from.Y }, ["K"] = progress, ["T"] = time };
        using var shader = effect.ToShader(u, new SKRuntimeEffectChildren(effect) { ["X"] = x, ["Y"] = y, ["N"] = n });
        using var paint = new SKPaint();
        paint.Shader = shader;
        canvas.DrawRect(0, 0, width, height, paint);
    }

    public struct Lens
    {
        /// <summary>Druckwelle: Mitte, Radius, Stärke.</summary>
        public (float X, float Y, float Z, float W) Shock;
        public float Fringe, Glow, Vignette, Flash;
    }

    /// <summary>Das fertige Bild durch die Kamera auf den Bildschirm.</summary>
    public static void Show(SKCanvas canvas, SKImage scene, SKImage glow, in Lens lens, float time, float width, float height)
    {
        if (Effect("_lens") is not { } effect)
        {
            canvas.DrawImage(scene, new SKRect(0, 0, width, height), Linear);
            return;
        }
        using var i = scene.ToShader(SKShaderTileMode.Clamp, SKShaderTileMode.Clamp, Linear);
        using var h = glow.ToShader(SKShaderTileMode.Clamp, SKShaderTileMode.Clamp, Linear);
        var u = new SKRuntimeEffectUniforms(effect)
        {
            ["R"] = new[] { width, height }, ["S"] = new[] { scene.Width / width, scene.Height / height }, ["G"] = new[] { (float)glow.Width / scene.Width, (float)glow.Height / scene.Height },
            ["T"] = time, ["W"] = Four(lens.Shock), ["X"] = new[] { lens.Fringe, lens.Glow, lens.Vignette, lens.Flash }
        };
        using var shader = effect.ToShader(u, new SKRuntimeEffectChildren(effect) { ["I"] = i, ["H"] = h });
        using var paint = new SKPaint();
        paint.Shader = shader;
        canvas.DrawRect(0, 0, width, height, paint);
    }

    /// <summary>Weichgezeichnetes, verkleinertes Bild für das Leuchten.</summary>
    public static void Soften(SKSurface target, SKImage scene, float sigma)
    {
        var size = target.Canvas.DeviceClipBounds; // die ganze Fläche
        target.Canvas.Clear(SKColors.Black);
        using var paint = new SKPaint();
        paint.ImageFilter = SKImageFilter.CreateBlur(sigma, sigma, SKShaderTileMode.Clamp);
        target.Canvas.DrawImage(scene, new SKRect(0, 0, size.Width, size.Height), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None), paint);
    }
}
