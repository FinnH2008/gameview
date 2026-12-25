using System.Security.Cryptography;
using System.Text;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Gameview.Core.Host;

namespace Gameview;

/// <summary>Lädt Spielebilder im Hintergrund. Bilder aus dem Netz landen in einem Ordner auf der Platte.</summary>
public static class Images
{
    private const int Limit = 90;
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(20) };
    private static readonly SemaphoreSlim Slots = new(4);
    private static readonly Dictionary<string, LinkedListNode<(string Key, Task<Bitmap?> Image)>> Cache = [];
    private static readonly LinkedList<(string Key, Task<Bitmap?> Image)> Order = [];

    private static string Folder => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Gameview", "Bilder");

    /// <summary>Nur vom UI-Thread aufrufen.</summary>
    public static Task<Bitmap?> Load(string source, int width)
    {
        var key = $"{width}|{source}";
        if (Cache.TryGetValue(key, out var node))
        {
            Order.Remove(node);
            Order.AddFirst(node);
            return node.Value.Image;
        }
        var task = Task.Run(() => Read(source, width));
        Cache[key] = Order.AddFirst((key, task));
        if (Order.Count > Limit)
        {
            Cache.Remove(Order.Last!.Value.Key);
            Order.RemoveLast();
        }
        return task;
    }

    private static async Task<Bitmap?> Read(string source, int width)
    {
        await Slots.WaitAsync();
        try
        {
            if (source.StartsWith("icon:")) return FromIcon(source[5..]);
            if (source.StartsWith("clip:")) return FromClip(source[5..]);
            if (source.StartsWith("avares:")) { await using var own = AssetLoader.Open(new Uri(source)); return Bitmap.DecodeToWidth(own, width); }
            var file = source.StartsWith("https://") ? await Download(source) : source;
            if (file is null) return null;
            await using var stream = File.OpenRead(file);
            return Bitmap.DecodeToWidth(stream, width);
        }
        catch (Exception) { return null; } // fehlendes oder kaputtes Bild: das gezeichnete Ersatzcover bleibt stehen
        finally { Slots.Release(); }
    }

    private static async Task<string?> Download(string url)
    {
        var file = Path.Combine(Folder, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(url)))[..32]);
        if (File.Exists(file)) return file;
        using var response = await Http.GetAsync(url);
        if (!response.IsSuccessStatusCode) return null;
        Directory.CreateDirectory(Folder);
        var tmp = file + "." + Guid.NewGuid().ToString("N");
        await File.WriteAllBytesAsync(tmp, await response.Content.ReadAsByteArrayAsync());
        File.Move(tmp, file, true);
        return file;
    }

    /// <summary>Ein Bild kurz nach dem Anfang, das allererste ist oft noch schwarz.</summary>
    private static unsafe Bitmap? FromClip(string file)
    {
        if (!OperatingSystem.IsWindows()) return null;
        using var clip = new Capture.ClipPlayer(file, false);
        var pixels = new byte[clip.Width * clip.Height * 4];
        for (var i = 0; i < 20 && clip.Read(pixels) is not null; i++) { }
        fixed (byte* p = pixels)
        {
            using var full = new Bitmap(PixelFormat.Bgra8888, AlphaFormat.Opaque, (nint)p, new PixelSize(clip.Width, clip.Height), new Vector(96, 96), clip.Width * 4);
            return full.CreateScaledBitmap(new PixelSize(480, 480 * clip.Height / clip.Width));
        }
    }

    private static unsafe Bitmap? FromIcon(string exe)
    {
        if (WindowsTools.ExtractIcon(exe) is not { } icon) return null;
        fixed (byte* p = icon.Pixels)
            return new Bitmap(PixelFormat.Bgra8888, AlphaFormat.Unpremul, (nint)p, new PixelSize(icon.Size, icon.Size), new Vector(96, 96), icon.Size * 4);
    }
}
