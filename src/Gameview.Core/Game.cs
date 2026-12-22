namespace Gameview.Core;

public enum LaunchKind { Uri, Exe, StoreApp }

/// <summary>Ein installiertes Spiel, unabhängig davon aus welchem Launcher es kommt.</summary>
public sealed class Game
{
    public required string Id { get; init; }
    public required string Store { get; init; }
    public required string Title { get; init; }
    public required LaunchKind Launch { get; init; }
    public required string LaunchTarget { get; init; }
    public string LaunchArgs { get; init; } = "";
    /// <summary>Ordner, in denen die Prozesse des Spiels liegen. Leer = Laufzeit nicht überwachbar.</summary>
    public IReadOnlyList<string> Folders { get; init; } = [];
    /// <summary>Lokaler Pfad oder https-Adresse.</summary>
    public string? Cover { get; init; }
    public string? Hero { get; init; }
    public string? IconExe { get; init; }

    /// <summary>Vom Nutzer gewählte Bilder gehen vor.</summary>
    public string? CustomCover { get; set; }
    public string? CustomHero { get; set; }
    public string? CoverImage => CustomCover ?? Cover;
    public string? HeroImage => CustomHero ?? Hero;

    public DateTime? LastPlayed { get; set; }
    public long PlaySeconds { get; set; }
    public bool Favorite { get; set; }
    public bool Hidden { get; set; }
}
