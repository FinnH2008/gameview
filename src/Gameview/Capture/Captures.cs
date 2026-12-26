using SkiaSharp;

namespace Gameview.Capture;

public sealed record CaptureItem(string File, bool Clip, string Game, DateTime Taken);

/// <summary>Ablage der Aufnahmen: Bilder\Gameview und Videos\Gameview, je Spiel ein Ordner.</summary>
public static class Captures
{
    /// <summary>Nur für Tests: anderer Ort.</summary>
    internal static string? Root { get; set; }

    private static string Folder(bool clip) => Path.Combine(Root is { } r ? Path.Combine(r, clip ? "Videos" : "Bilder")
        : Environment.GetFolderPath(clip ? Environment.SpecialFolder.MyVideos : Environment.SpecialFolder.MyPictures), "Gameview");

    public static string FolderName(string title)
    {
        var bad = "<>:\"/\\|?*".ToHashSet();
        var name = new string(title.Select(c => bad.Contains(c) || char.IsControl(c) ? ' ' : c).ToArray());
        name = string.Join(' ', name.Split(' ', StringSplitOptions.RemoveEmptyEntries)).TrimEnd('.', ' ');
        return name.Length == 0 ? T("Spiel") : name.Length > 80 ? name[..80].TrimEnd() : name;
    }

    public static string NewFile(string title, bool clip, DateTime now)
    {
        var name = Path.Combine(Folder(clip), FolderName(title), now.ToString("yyyy-MM-dd HH-mm-ss"));
        var ext = clip ? ".mp4" : ".png";
        var file = name + ext;
        for (var i = 2; File.Exists(file); i++) file = $"{name} ({i}){ext}";
        return file;
    }

    public static void Save(SKBitmap image, string file)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        using var data = image.Encode(SKEncodedImageFormat.Png, 90);
        using var stream = File.Create(file);
        data.SaveTo(stream);
    }

    /// <summary>Neueste zuerst.</summary>
    public static List<CaptureItem> List(string? title = null)
    {
        var options = new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 1, IgnoreInaccessible = true };
        var only = title is null ? null : FolderName(title);
        return new[] { false, true }.Where(c => Directory.Exists(Folder(c)))
            .SelectMany(c => new DirectoryInfo(Folder(c)).EnumerateFiles(c ? "*.mp4" : "*.png", options).Select(f => new CaptureItem(f.FullName, c, f.Directory!.Name, f.LastWriteTime)))
            .Where(i => only is null || i.Game == only).OrderByDescending(i => i.Taken).ToList();
    }
}
