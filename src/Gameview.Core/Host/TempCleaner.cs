namespace Gameview.Core.Host;

public readonly record struct TempInfo(int Files, long Bytes);

/// <summary>Alte Dateien aus dem Temp-Ordner des Nutzers. Neuere bleiben, weil sie noch gebraucht werden könnten.</summary>
public sealed class TempCleaner(string root, Func<DateTime>? now = null)
{
    public static readonly TimeSpan MinAge = TimeSpan.FromDays(7);

    // Nicht Path.GetTempPath(): das fällt ohne TEMP-Variable auf den Windows-Ordner zurück.
    public static string DefaultRoot => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Temp");

    private IEnumerable<FileInfo> OldFiles()
    {
        if (!Directory.Exists(root)) return [];
        var limit = (now?.Invoke() ?? DateTime.UtcNow) - MinAge;
        // Verknüpfungen überspringen, sonst würde außerhalb von Temp gelöscht.
        var options = new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.System };
        return new DirectoryInfo(root).EnumerateDirectories("*", options)
            .Where(d => d.Name != ".net") // hier liegen entpackte Teile von .NET-Programmen, auch von Gameview
            .SelectMany(d => d.EnumerateFiles("*", new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = options.AttributesToSkip, RecurseSubdirectories = true }))
            .Concat(new DirectoryInfo(root).EnumerateFiles("*", options))
            .Where(f => f.LastWriteTimeUtc < limit && f.CreationTimeUtc < limit);
    }

    public TempInfo Measure()
    {
        var files = 0; long bytes = 0;
        foreach (var f in OldFiles()) { files++; bytes += f.Length; }
        return new TempInfo(files, bytes);
    }

    public TempInfo Clean()
    {
        var files = 0; long bytes = 0;
        foreach (var f in OldFiles().ToList())
        {
            try { var size = f.Length; f.Delete(); files++; bytes += size; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // in Benutzung
        }
        return new TempInfo(files, bytes);
    }
}
