using Avalonia.Platform;
using SkiaSharp;

namespace Gameview;

/// <summary>Vorlage, die die Lichtpunkte nachbilden. Wird klein gezeichnet und dann Punkt für Punkt abgelesen.</summary>
public sealed class IntroFigure
{
    private const int W = 640, H = 360;
    private const float Unit = 235; // Bildpunkte je Einheit der 3D-Welt
    public List<(float X, float Y, SKColor Color)> Points { get; } = [];
    public List<(float X, float Y, SKColor Color)> Edges { get; } = [];
    /// <summary>Wo auf dem Bild welche Taste sitzt.</summary>
    public Dictionary<PadAction, (float X, float Y)> Buttons { get; } = [];

    private static readonly SKColor Shell = new(150, 170, 215), Soft = new(95, 115, 160), Bright = new(235, 242, 255);

    private IntroFigure(Action<SKCanvas, SKPaint, IntroFigure> draw)
    {
        using var bitmap = new SKBitmap(new SKImageInfo(W, H, SKColorType.Rgba8888, SKAlphaType.Premul));
        using (var canvas = new SKCanvas(bitmap))
        using (var paint = new SKPaint { IsAntialias = false })
        {
            canvas.Clear();
            canvas.Translate(W / 2f, H / 2f);
            canvas.Scale(Unit);
            draw(canvas, paint, this);
        }
        var pixels = bitmap.Pixels;
        for (var y = 1; y < H - 1; y++)
            for (var x = 1; x < W - 1; x++)
            {
                var c = pixels[y * W + x];
                if (c.Alpha < 100) continue;
                var point = ((x - W / 2f) / Unit, (y - H / 2f) / Unit, c);
                Points.Add(point);
                if (c != pixels[y * W + x + 1] || c != pixels[y * W + x - 1] || c != pixels[(y + 1) * W + x] || c != pixels[(y - 1) * W + x]) Edges.Add(point);
            }
    }

    public static IntroFigure Text(string text, SKColor from, SKColor to) => new((canvas, paint, _) =>
    {
        var face = Face(text);
        // Groß setzen und verkleinern: Windows rundet Buchstabenabstände auf ganze Punkte
        const float zoom = 200;
        using var font = new SKFont(face, 0.62f * zoom) { Edging = SKFontEdging.Alias, Hinting = SKFontHinting.None, Subpixel = true, LinearMetrics = true };
        var width = font.MeasureText(text);
        var fit = Math.Min(1, 2.35f * zoom / width) / zoom;
        canvas.Scale(fit);
        paint.Shader = SKShader.CreateLinearGradient(new SKPoint(-width / 2, 0), new SKPoint(width / 2, 0), [from, to], SKShaderTileMode.Clamp);
        canvas.DrawText(text, -width / 2, font.Size * 0.36f, font, paint);
    });

    private static SKTypeface Face(string text)
    {
        SKTypeface? inter = null;
        try { using var s = AssetLoader.Open(new Uri("avares://Avalonia.Fonts.Inter/Assets/Inter-Bold.ttf")); inter = SKTypeface.FromStream(s); }
        catch (Exception e) when (e is FileNotFoundException or InvalidOperationException) { }
        if (inter is not null && inter.ContainsGlyphs(text)) return inter;
        // Namen in anderen Schriften, etwa Japanisch
        var odd = text.EnumerateRunes().FirstOrDefault(r => inter is null || !inter.ContainsGlyph(r.Value));
        return SKFontManager.Default.MatchCharacter(null, SKFontStyle.Bold, null, odd.Value) ?? inter ?? SKTypeface.Default;
    }

    public static IntroFigure Device(GlyphSet set) => set == GlyphSet.Keyboard ? Keys() : new((canvas, paint, f) =>
    {
        var sony = set is GlyphSet.PlayStation or GlyphSet.Ps4;
        var nintendo = set == GlyphSet.Switch;
        void Dot(float x, float y, float r, SKColor c) { paint.Color = c; canvas.DrawCircle(x, y, r, paint); }
        void Box(float x, float y, float w, float h, float r, SKColor c) { paint.Color = c; canvas.DrawRoundRect(x - w / 2, y - h / 2, w, h, r, r, paint); }

        // Schultertasten hinter dem Gehäuse
        Box(-0.62f, -0.43f, 0.36f, 0.14f, 0.05f, Soft);
        Box(0.62f, -0.43f, 0.36f, 0.14f, 0.05f, Soft);
        f.Buttons[PadAction.PrevTab] = f.Buttons[PadAction.PrevFilter] = (-0.62f, -0.45f);
        f.Buttons[PadAction.NextTab] = f.Buttons[PadAction.NextFilter] = (0.62f, -0.45f);

        using (var body = new SKPath())
        {
            var grip = sony ? 0.70f : 0.62f;
            body.MoveTo(-0.55f, -0.42f);
            body.CubicTo(-0.2f, sony ? -0.45f : -0.36f, 0.2f, sony ? -0.45f : -0.36f, 0.55f, -0.42f);
            body.CubicTo(0.82f, -0.43f, 0.90f, -0.22f, 0.97f, 0.12f);
            body.CubicTo(1.04f, 0.44f, 1.00f, grip, 0.84f, grip);
            body.CubicTo(0.68f, grip, 0.60f, 0.30f, 0.42f, 0.25f);
            body.CubicTo(0.2f, 0.22f, -0.2f, 0.22f, -0.42f, 0.25f);
            body.CubicTo(-0.60f, 0.30f, -0.68f, grip, -0.84f, grip);
            body.CubicTo(-1.00f, grip, -1.04f, 0.44f, -0.97f, 0.12f);
            body.CubicTo(-0.90f, -0.22f, -0.82f, -0.43f, -0.55f, -0.42f);
            paint.Color = Shell;
            canvas.DrawPath(body, paint);
        }

        void Pad(float x, float y)
        {
            Box(x, y, 0.27f, 0.09f, 0.02f, Bright);
            Box(x, y, 0.09f, 0.27f, 0.02f, Bright);
            f.Buttons[PadAction.Up] = (x, y - 0.1f); f.Buttons[PadAction.Down] = (x, y + 0.1f);
            f.Buttons[PadAction.Left] = (x - 0.1f, y); f.Buttons[PadAction.Right] = (x + 0.1f, y);
        }
        void Stick(float x, float y) { Dot(x, y, 0.145f, Soft); Dot(x, y, 0.1f, Bright); }

        if (sony)
        {
            // Touchfeld mit Lichtstreifen
            Box(0, -0.24f, 0.66f, 0.31f, 0.05f, new SKColor(70, 140, 255));
            Box(0, -0.25f, 0.60f, 0.27f, 0.04f, Soft);
            Pad(-0.63f, -0.13f);
            Stick(-0.32f, 0.12f); Stick(0.32f, 0.12f);
        }
        else
        {
            Stick(-0.63f, -0.15f); Stick(0.31f, 0.11f);
            Pad(-0.31f, 0.11f);
            Dot(0, -0.25f, 0.07f, Bright);
        }
        f.Buttons[PadAction.Home] = (0, sony ? 0.1f : -0.25f);

        const float cx = 0.63f, cy = -0.14f, gap = 0.125f;
        SKColor S(uint ps4, uint xbox) => new(set == GlyphSet.Ps4 ? ps4 : set is GlyphSet.Xbox or GlyphSet.Xbox360 ? xbox : 0xFFEBF2FF);
        Dot(cx, cy + gap, 0.06f, S(0xFF7FA8F0, 0xFF54D95A));
        Dot(cx + gap, cy, 0.06f, S(0xFFF0707A, 0xFFFF5B4F));
        Dot(cx - gap, cy, 0.06f, S(0xFFE58AC8, 0xFF4C9BFF));
        Dot(cx, cy - gap, 0.06f, S(0xFF5FD3B0, 0xFFFFCB3D));
        f.Buttons[PadAction.Confirm] = nintendo ? (cx + gap, cy) : (cx, cy + gap);
        f.Buttons[PadAction.Back] = nintendo ? (cx, cy + gap) : (cx + gap, cy);
        f.Buttons[PadAction.Favorite] = (cx - gap, cy);
        f.Buttons[PadAction.Menu] = (cx, cy - gap);

        var mid = sony ? 0.40f : 0.17f;
        var top = sony ? -0.33f : -0.13f;
        Box(-mid, top, sony ? 0.035f : 0.09f, sony ? 0.08f : 0.045f, 0.015f, Bright);
        Box(mid, top, sony ? 0.035f : 0.09f, sony ? 0.08f : 0.045f, 0.015f, Bright);
        f.Buttons[PadAction.Search] = (-mid, top);
        f.Buttons[PadAction.System] = (mid, top);
    });

    private static IntroFigure Keys() => new((canvas, paint, f) =>
    {
        const float key = 0.135f, step = 0.155f;
        void Key(float x, float y, float w, SKColor c) { paint.Color = c; canvas.DrawRoundRect(x, y, w, key, 0.025f, 0.025f, paint); }
        for (var row = 0; row < 4; row++)
            for (var col = 0; col < 13; col++)
            {
                if (row == 2 && col == 12) continue;
                var c = (row, col) is (1, 2) or (2, 1) or (2, 2) or (2, 3) ? new SKColor(120, 190, 255) : Shell;
                Key(-1.03f + col * step + (row == 1 ? 0.03f : row == 2 ? 0.05f : 0), -0.4f + row * step, key, c);
            }
        Key(-1.03f + 12 * step - 0.02f, -0.4f + 2 * step, 0.2f, new SKColor(255, 200, 120));
        Key(-0.55f, -0.4f + 4 * step, 0.95f, Bright);
        foreach (var x in new[] { -1.03f, -0.79f, 0.45f, 0.62f, 0.79f }) Key(x, -0.4f + 4 * step, 0.14f, Soft);
        (float, float) At(int row, int col) => (-1.03f + (col + 0.45f) * step, -0.33f + row * step);
        foreach (var (a, p) in new[]
                 {
                     (PadAction.Confirm, At(2, 12)), (PadAction.Back, At(0, 0)), (PadAction.Up, At(1, 2)), (PadAction.Left, At(2, 1)), (PadAction.Down, At(2, 2)), (PadAction.Right, At(2, 3)),
                     (PadAction.PrevTab, At(1, 1)), (PadAction.NextTab, At(1, 3)), (PadAction.PrevFilter, At(0, 1)), (PadAction.NextFilter, At(0, 2)), (PadAction.Favorite, At(2, 4)), (PadAction.Menu, At(3, 7)), (PadAction.Search, At(2, 4)), (PadAction.System, At(1, 10))
                 }) f.Buttons[a] = p;
    });
}
