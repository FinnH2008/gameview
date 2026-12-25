using System.IO.Enumeration;

namespace Gameview.Core.Library;

/// <summary>Ein Laufwerk mit Spielen.</summary>
public sealed record Disk(string Root, string Label, long Free, long Total)
{
    public long Used => Total - Free;
}

public static class DiskSpace
{
    /// <summary>Größe eines Ordners samt Unterordnern. Verknüpfungen zählen nicht, sonst drehte es sich im Kreis.</summary>
    public static long FolderSize(string folder, CancellationToken cancel = default)
    {
        if (!Directory.Exists(folder)) return 0;
        var files = new FileSystemEnumerable<long>(folder, (ref FileSystemEntry e) => e.Length,
            new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint }) { ShouldIncludePredicate = (ref FileSystemEntry e) => !e.IsDirectory };
        long total = 0;
        foreach (var size in files) { cancel.ThrowIfCancellationRequested(); total += size; }
        return total;
    }

    /// <summary>Alle Laufwerke, auf denen etwas aus der Bibliothek liegt.</summary>
    public static IReadOnlyList<Disk> Of(IEnumerable<Game> games)
    {
        var drives = Safe.Try(DriveInfo.GetDrives) ?? [];
        return games.Where(g => g.Folders.Count > 0).Select(g => RootOf(g.Folders[^1], drives.Select(d => d.Name))).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(root => Safe.Try(() => new DriveInfo(root) is { IsReady: true } d ? new Disk(root, Safe.Try(() => d.VolumeLabel) ?? "", d.AvailableFreeSpace, d.TotalSize) : null)).OfType<Disk>().ToList();
    }

    /// <summary>Das Laufwerk mit dem längsten passenden Anfang, unter Linux also der eingehängte Ordner und nicht nur „/“.</summary>
    public static string? RootOf(string path, IEnumerable<string> roots)
    {
        var compare = OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        return roots.Where(r => path.StartsWith(r, compare) && (r.EndsWith('/') || r.EndsWith('\\') || path.Length == r.Length || path[r.Length] is '/' or '\\')).MaxBy(r => r.Length);
    }

    /// <summary>Ist das Spiel weg? Leere Ordner lassen manche Launcher zurück.</summary>
    public static bool Gone(Game g)
    {
        if (g.Folders.Count == 0) return false;
        if (!Directory.Exists(g.Folders[0])) return true;
        // Bei Steam zählt die Liste der installierten Spiele, im Ordner bleiben oft eigene Dateien liegen
        if (g.Id.StartsWith("steam:") && Path.GetDirectoryName(Path.GetDirectoryName(g.Folders[0])) is { } apps) return !File.Exists(Path.Combine(apps, $"appmanifest_{g.Id[6..]}.acf"));
        if (g.IconExe is { } exe && exe.StartsWith(g.Folders[0], StringComparison.OrdinalIgnoreCase)) return !File.Exists(exe);
        return Safe.Try(() => Directory.EnumerateFileSystemEntries(g.Folders[0]).Any() ? "" : null) is null;
    }
}
