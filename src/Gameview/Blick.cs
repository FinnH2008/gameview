using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Gameview.Core;
using SkiaSharp;

namespace Gameview;

/// <summary>
/// Der eigene Look von Gameview. Jedes Spiel ist ein schmaler Spalt; was gewählt ist, öffnet sich, das Bild genauso wie die Schrift.
/// Die Oberfläche selbst ist nur Tinte und Papier, Farbe hat allein das Offene.
/// </summary>
internal static class Blick
{
    public static readonly Color Ink = Color.Parse("#0D0E10"), Bone = Color.Parse("#F2F1EE"), Ash = Color.Parse("#A9AAAE"), Coal = Color.Parse("#191A1E"), Line = Color.Parse("#33353B");

    /// <summary>Linke Kante, an der alles ausgerichtet ist.</summary>
    public const double Edge = 100;
    public const double Closed = 94, Gap = 6;

    // ---------- Schrift ----------

    /// <summary>Stufen von ganz schmal bis ganz breit.</summary>
    public const int Steps = 12;
    private static FontFamily Own(string name) => new("avares://Gameview/Assets/Schrift#" + name);
    public static readonly FontFamily Body = Own("Archivo"), Wide = Own("Archivo Breit"), Slim = Own("Archivo Schmal");
    private static readonly FontFamily[] Widths = [.. Enumerable.Range(0, Steps + 1).Select(i => Own($"Blick {i:00}"))];
    public static FontFamily Width(int step) => Widths[Math.Clamp(step, 0, Steps)];

    private static readonly Dictionary<(string, int, double), double> Measured = [];

    /// <summary>Wie breit ein Titel in einer Stufe wird.</summary>
    public static double Measure(string text, int step, double size)
    {
        if (Measured.TryGetValue((text, step, size), out var w)) return w;
        if (Measured.Count > 4000) Measured.Clear();
        return Measured[(text, step, size)] = Set(text, step, size, Brushes.White).WidthIncludingTrailingWhitespace;
    }

    public static FormattedText Set(string text, int step, double size, IBrush brush) =>
        new(text, System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface(Width(step)), size, brush);

    /// <summary>Die breiteste Stufe und Größe, in der ein Titel noch passt.</summary>
    public static (int Step, double Size) Fit(string text, double size, double room)
    {
        for (var step = Steps; step >= 0; step -= 3) if (Measure(text, step, size) <= room) return (step, size);
        return (0, Math.Max(size * 0.5, size * room / Measure(text, 0, size)));
    }

    /// <summary>Große Überschrift, so weit geöffnet, wie Platz ist.</summary>
    public static TextBlock Title(string text, double size, double room = 1720, double opacity = 1)
    {
        var (step, fit) = Fit(text, size, room);
        return new TextBlock
        {
            Text = text, FontFamily = Width(step), FontSize = fit, Foreground = Ui.Brush(Bone, opacity), MaxWidth = room, TextTrimming = TextTrimming.CharacterEllipsis,
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center
        };
    }

    /// <summary>Zeile, die beim Anwählen breit wird.</summary>
    public static TextBlock Word(string text, double size, bool open, Color color, double room = double.PositiveInfinity) =>
        Ui.Text(text, size, color, FontWeight.Normal, room).With(t => t.FontFamily = open ? Wide : Body);

    // ---------- Formen ----------

    /// <summary>Anteil als Reihe von Spalten: offen heißt geschafft.</summary>
    public static Control Ticks(int won, int all, double height = 26, double room = 420, Color? color = null)
    {
        var count = Math.Clamp(all, 1, 40);
        var lit = all <= count ? won : (int)Math.Round((double)won / all * count);
        if (won > 0) lit = Math.Max(1, lit);
        var pitch = Math.Min(12, room / count);
        var row = Ui.Row(pitch * 0.5);
        for (var i = 0; i < count; i++) row.Children.Add(new Border { Width = pitch * 0.5, Height = height, Background = Ui.Brush(color ?? Bone, i < lit ? 1 : 0.24) });
        row.VerticalAlignment = VerticalAlignment.Center;
        return row;
    }

    // ---------- Bilder ----------

    /// <summary>Ein Bild samt der Stelle, die in einem schmalen Spalt am meisten zeigt.</summary>
    public sealed record Shot(SKImage Image, float Focus, SKColor Tint);

    private static readonly Dictionary<string, Task<Shot?>> Shots = [];
    private static readonly LinkedList<string> Order = [];

    /// <summary>Lädt ein Bild fertig für Skia. Nur vom UI-Thread aufrufen.</summary>
    public static Task<Shot?> Load(string source, int width)
    {
        var key = $"{width}|{source}";
        if (Shots.TryGetValue(key, out var known)) { Order.Remove(key); Order.AddFirst(key); return known; }
        Order.AddFirst(key);
        var task = Shots[key] = Make(source, width);
        // Große Bilder sind schnell mehrere Megabyte schwer
        while (Order.Count > 70 || Order.Count(k => k.StartsWith("1")) > 8)
        {
            var old = Order.Count > 70 ? Order.Last!.Value : Order.Last(k => k.StartsWith("1"));
            if (old == key) break;
            Order.Remove(old);
            Shots.Remove(old);
        }
        return task;
    }

    private static async Task<Shot?> Make(string source, int width)
    {
        if (await Images.Load(source, width) is not { } bitmap) return null;
        return await Task.Run(() => CoverArt.ToSkia(bitmap, false) is { } image ? Look(image) : null);
    }

    /// <summary>Sucht den Streifen mit den meisten Einzelheiten und die Grundfarbe.</summary>
    public static Shot Look(SKImage image)
    {
        const int w = 96, h = 54;
        using var small = new SKBitmap(new SKImageInfo(w, h, SKColorType.Rgba8888, SKAlphaType.Premul));
        using (var canvas = new SKCanvas(small)) canvas.DrawImage(image, new SKRect(0, 0, w, h), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
        var light = new float[w, h];
        double r = 0, g = 0, b = 0, sum = 0.001;
        for (var x = 0; x < w; x++)
            for (var y = 0; y < h; y++)
            {
                var c = small.GetPixel(x, y);
                light[x, y] = 0.3f * c.Red + 0.59f * c.Green + 0.11f * c.Blue;
                double weight = 1 + Math.Max(c.Red, Math.Max(c.Green, c.Blue)) - Math.Min(c.Red, Math.Min(c.Green, c.Blue)); // Buntes zählt mehr
                (r, g, b, sum) = (r + c.Red * weight, g + c.Green * weight, b + c.Blue * weight, sum + weight);
            }
        var column = new float[w];
        for (var x = 1; x < w - 1; x++)
            for (var y = 1; y < h - 1; y++)
                column[x] += Math.Abs(light[x + 1, y] - light[x - 1, y]) + Math.Abs(light[x, y + 1] - light[x, y - 1]) + light[x, y] * 0.12f;
        var (best, at) = (-1f, w / 2);
        const int strip = 9;
        for (var x = w / 8; x < w * 7 / 8 - strip; x++)
        {
            var value = 0f;
            for (var i = 0; i < strip; i++) value += column[x + i];
            value *= 1 - 0.35f * Math.Abs((x + strip / 2f) / w - 0.5f); // im Zweifel nahe der Mitte
            if (value > best) (best, at) = (value, x + strip / 2);
        }
        return new Shot(image, (float)at / w, new SKColor((byte)(r / sum), (byte)(g / sum), (byte)(b / sum)));
    }

    /// <summary>Für Spiele ganz ohne Bild: Spalten, die sich in Wellen öffnen. Jedes Spiel hat sein eigenes Muster.</summary>
    public static Shot Poster(Game game, int w = 960, int h = 620)
    {
        var seed = game.Title.Aggregate(2166136261u, (s, c) => (s ^ c) * 16777619u);
        var random = new Random((int)(seed & 0x7FFFFFFF));
        float hue = random.Next(360), second = (hue + random.Next(2) * 150 + 25) % 360;
        using var surface = SKSurface.Create(new SKImageInfo(w, h));
        var canvas = surface.Canvas;
        canvas.Clear(SKColor.FromHsl(hue, 45, 14));
        var bars = 15 + random.Next(10);
        var (wave, phase, tilt) = (0.8 + random.NextDouble() * 1.6, random.NextDouble() * Math.Tau, random.NextDouble() * 0.9);
        var pitch = (float)w / bars;
        using var paint = new SKPaint { IsAntialias = true };
        for (var i = 0; i < bars; i++)
            for (var part = 0; part < 2; part++)
            {
                // Oben und unten öffnen sich die Spalten gegenläufig
                var open = 0.5 + 0.46 * Math.Sin(i / (double)bars * Math.Tau * wave + phase + part * Math.PI * tilt);
                var (top, bottom) = part == 0 ? (0f, h * 0.5f) : (h * 0.5f, h);
                var width = (float)(pitch * open);
                paint.Color = SKColor.FromHsl(part == 0 ? hue : second, 58, (float)(30 + 38 * open));
                canvas.DrawRect(i * pitch + (pitch - width) / 2, top, width, bottom - top, paint);
            }
        return Look(surface.Snapshot());
    }

    /// <summary>Fehlt ein Cover, wird eins gesetzt: ein Ausschnitt des Bildes und der Titel so groß, wie er passt.</summary>
    public static Shot Cover(Game game, Shot from, int w = 400, int h = 604)
    {
        using var surface = SKSurface.Create(new SKImageInfo(w, h));
        var (canvas, image) = (surface.Canvas, from.Image);
        var scale = Math.Max((float)w / image.Width, (float)h / image.Height);
        var x = Math.Clamp(w / 2f - from.Focus * image.Width * scale, w - image.Width * scale, 0);
        using var paint = new SKPaint { IsAntialias = true };
        canvas.DrawImage(image, new SKRect(0, 0, image.Width, image.Height), SKRect.Create(x, (h - image.Height * scale) * 0.4f, image.Width * scale, image.Height * scale), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear), paint);
        // Jedes Wort bekommt eine Zeile, kurze Anhängsel wie „&“ rutschen zum Nachbarn
        var lines = new List<string>();
        foreach (var word in game.Title.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            if (lines.Count > 0 && (word.Length < 4 || lines[^1].Length < 4 || lines.Count >= 5)) lines[^1] += " " + word;
            else lines.Add(word);
        var face = Face();
        using var measure = new SKFont(face, 100);
        var widest = lines.Max(l => measure.MeasureText(l));
        var size = Math.Min(132, 100 * (w - 92) / widest);
        var height = size * 0.92f * lines.Count;
        using (var shade = SKShader.CreateLinearGradient(new SKPoint(0, h), new SKPoint(0, Math.Max(0, h - height * 1.9f - 60)), [new SKColor(0, 0, 0, 190), SKColors.Transparent], SKShaderTileMode.Clamp))
        {
            paint.Shader = shade;
            canvas.DrawRect(0, 0, w, h, paint);
            paint.Shader = null;
        }
        using var font = new SKFont(face, size) { Edging = SKFontEdging.Antialias, Subpixel = true };
        paint.Color = new SKColor(242, 241, 238);
        for (var i = 0; i < lines.Count; i++) canvas.DrawText(lines[i], 46 - size * 0.05f, h - 26 - size * 0.12f - (lines.Count - 1 - i) * size * 0.92f, font, paint);
        return new Shot(surface.Snapshot(), 0.5f, from.Tint);
    }

    private static SKTypeface? _face;
    private static SKTypeface Face()
    {
        if (_face is not null) return _face;
        using var file = Avalonia.Platform.AssetLoader.Open(new Uri("avares://Gameview/Assets/Schrift/Blick02.ttf"));
        return _face = SKTypeface.FromStream(file) ?? SKTypeface.Default;
    }

    /// <summary>Tinte mit einem Hauch der Farbe des gewählten Spiels.</summary>
    public static Color Tinted(SKColor c)
    {
        var hsl = Color.FromRgb(c.Red, c.Green, c.Blue).ToHsl();
        return new HslColor(1, hsl.H, Math.Min(0.27, hsl.S), 0.062).ToRgb();
    }
}
