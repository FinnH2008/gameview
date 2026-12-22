namespace Gameview.Core.Library;

/// <summary>Bilder des Nutzers für Cover, Hintergründe und Profil.</summary>
public static class Pictures
{
    private static readonly HashSet<string> Types = new(StringComparer.OrdinalIgnoreCase) { ".png", ".jpg", ".jpeg", ".webp", ".bmp" };

    public static IEnumerable<string> DefaultFolders()
    {
        yield return Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
        yield return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
        yield return Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
    }

    /// <summary>Neueste Bilder zuerst.</summary>
    public static List<string> Recent(IEnumerable<string> folders, int count)
    {
        var options = new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 2, IgnoreInaccessible = true };
        return folders.Where(f => f.Length > 0 && Directory.Exists(f)).Distinct()
            .SelectMany(f => new DirectoryInfo(f).EnumerateFiles("*", options))
            .Where(f => Types.Contains(f.Extension))
            .DistinctBy(f => f.FullName)
            .OrderByDescending(f => f.LastWriteTimeUtc).Take(count).Select(f => f.FullName).ToList();
    }

    /// <summary>Legt eine Kopie an, damit das Bild bleibt, auch wenn das Original gelöscht wird.</summary>
    public static string Import(string source, string folder)
    {
        Directory.CreateDirectory(folder);
        var target = Path.Combine(folder, Guid.NewGuid().ToString("N") + Path.GetExtension(source).ToLowerInvariant());
        File.Copy(source, target);
        return target;
    }

    /// <summary>Löscht nur Kopien aus dem eigenen Ordner, niemals das Original des Nutzers.</summary>
    public static void DeleteCopy(string? file, string folder)
    {
        if (file is null || !string.Equals(Path.GetDirectoryName(Path.GetFullPath(file)), Path.GetFullPath(folder), StringComparison.OrdinalIgnoreCase)) return;
        try { File.Delete(file); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
