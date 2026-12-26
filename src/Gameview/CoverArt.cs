using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Gameview.Core;
using SkiaSharp;

namespace Gameview;

/// <summary>Spielecover als Karten für die Lichtpunkt-Bühne.</summary>
internal static class CoverArt
{
    /// <summary>Ohne Cover gibt es das gezeichnete Ersatzbild mit dem Titel.</summary>
    public static async Task<List<SKImage>> Load(IReadOnlyList<Game> games)
    {
        var loads = games.Select(async g =>
        {
            if (g.CoverImage is not { } source) return null;
            var load = Images.Load(source, 400);
            return await Task.WhenAny(load, Task.Delay(3000)) == load ? load.Result : null;
        }).ToList();
        var list = new List<SKImage>();
        for (var i = 0; i < games.Count; i++)
        {
            var bitmap = await loads[i];
            if (bitmap is not null && ToSkia(bitmap) is { } image) { list.Add(image); continue; }
            // Ohne Cover das gezeichnete Ersatzbild mit dem Titel
            var art = new GameArt(games[i], 240, 360, 240) { Width = 240, Height = 360 };
            art.Measure(new Size(240, 360));
            art.Arrange(new Rect(0, 0, 240, 360));
            using var target = new RenderTargetBitmap(new PixelSize(480, 720), new Vector(192, 192));
            target.Render(art);
            if (ToSkia(target) is { } drawn) list.Add(drawn);
        }
        return list;
    }

    /// <param name="portrait">Querformat auf Hochformat zuschneiden.</param>
    public static SKImage? ToSkia(Bitmap bitmap, bool portrait = true)
    {
        var type = bitmap.Format == PixelFormat.Rgba8888 ? SKColorType.Rgba8888 : bitmap.Format == PixelFormat.Bgra8888 ? SKColorType.Bgra8888 : SKColorType.Unknown;
        if (type == SKColorType.Unknown) return null;
        var (w, h) = (bitmap.PixelSize.Width, bitmap.PixelSize.Height);
        // Programmsymbole und andere Querformate
        var cut = portrait ? Math.Min(w, h * 2 / 3) : w;
        var info = new SKImageInfo(w, h, type, SKAlphaType.Premul);
        var buffer = Marshal.AllocHGlobal(info.BytesSize);
        try
        {
            bitmap.CopyPixels(new PixelRect(0, 0, w, h), buffer, info.BytesSize, info.RowBytes);
            using var whole = SKImage.FromPixelCopy(info, buffer);
            return cut == w ? SKImage.FromPixelCopy(info, buffer) : whole.Subset(SKRectI.Create((w - cut) / 2, 0, cut, h));
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }
}
