namespace Gameview.Core.Compat;

/// <summary>
/// Unter Wine ist das laufende Programm laut System immer Wine selbst. Welches Spiel dahintersteckt,
/// steht in der Befehlszeile, mit Windows-Pfaden.
/// </summary>
public static class WinePaths
{
    public static string? Program(IReadOnlyList<string> command, string? prefix)
    {
        foreach (var part in command)
        {
            if (!part.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) continue;
            if (part.StartsWith('/')) return part;
            if (part.Length < 3 || part[1] != ':') continue;
            var rest = part[3..].Replace('\\', '/');
            // Jeder Laufwerksbuchstabe ist eine Verknüpfung in der Umgebung. Proton legt dort zum Beispiel
            // die Steam-Bibliothek als eigenes Laufwerk ab.
            if (prefix is not null && Drive(prefix, char.ToLowerInvariant(part[0])) is { } target) return Path.Combine(target, rest);
            // Z: ist bei Wine das ganze Dateisystem, C: liegt in der Umgebung des Spiels
            if (char.ToUpperInvariant(part[0]) == 'Z') return "/" + rest;
            if (char.ToUpperInvariant(part[0]) == 'C' && prefix is not null) return Path.Combine(prefix, "drive_c", rest);
        }
        return null;
    }

    private static string? Drive(string prefix, char letter)
    {
        try { return new DirectoryInfo(Path.Combine(prefix, "dosdevices", letter + ":")).ResolveLinkTarget(true)?.FullName; }
        catch (IOException) { return null; }
    }

    public static bool IsWine(string executable)
    {
        var name = Path.GetFileName(executable);
        return name.StartsWith("wine", StringComparison.OrdinalIgnoreCase);
    }
}
