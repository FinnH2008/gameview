namespace Gameview.Core;

public enum LaunchKind { Uri, Exe, StoreApp }

/// <summary>Ein installiertes Spiel, unabhängig davon aus welchem Launcher es kommt.</summary>
public sealed class Game
{
    public required string Id { get; init; }
    public required string Store { get; init; }
    /// <summary>Der Launcher, wie er angezeigt wird.</summary>
    public string From => T(Store);
    public required string Title { get; init; }
    public required LaunchKind Launch { get; init; }
    public required string LaunchTarget { get; init; }
    public string LaunchArgs { get; init; } = "";
    /// <summary>Fertige Argumentliste, wenn eine Zeichenkette zum Zerlegen zu heikel wäre.</summary>
    public IReadOnlyList<string>? Arguments { get; init; }
    /// <summary>Zusätzliche Umgebungsvariablen beim Start.</summary>
    public IReadOnlyDictionary<string, string>? Environment { get; init; }
    /// <summary>Braucht unter Linux und macOS Proton oder Wine.</summary>
    public bool WindowsProgram { get; init; }
    /// <summary>Windows-Umgebung von Wine oder Proton. Null = eine eigene je Spiel.</summary>
    public string? Prefix { get; init; }
    /// <summary>Ordner, in denen die Prozesse des Spiels liegen. Leer = Laufzeit nicht überwachbar.</summary>
    public IReadOnlyList<string> Folders { get; init; } = [];
    /// <summary>Lokaler Pfad oder https-Adresse.</summary>
    public string? Cover { get; init; }
    public string? Hero { get; init; }
    public string? IconExe { get; init; }
    /// <summary>Name des Emulators bei alten Konsolenspielen. <see cref="Store"/> ist dann die Konsole.</summary>
    public string? Emulator { get; init; }
    /// <summary>Womit das Spiel startet, für Texte.</summary>
    public string Launcher => Emulator ?? Store;
    /// <summary>false = gehört dir bei Steam, liegt aber nicht auf der Platte.</summary>
    public bool Installed { get; init; } = true;
    /// <summary>Platz auf der Festplatte, wenn der Launcher ihn nennt. Sonst misst Gameview nach.</summary>
    public long? Size { get; init; }

    /// <summary>Vom Nutzer gewählte Bilder gehen vor.</summary>
    public string? CustomCover { get; set; }
    public string? CustomHero { get; set; }
    /// <summary>Im Netz gefundene Bilder.</summary>
    public string? FoundCover { get; set; }
    public string? FoundHero { get; set; }
    /// <summary>Die Bilder des Launchers sind nur geraten oder unpassend geschnitten, gefundene sind besser.</summary>
    public bool WeakArt { get; init; }
    public string? CoverImage => CustomCover ?? (WeakArt ? FoundCover ?? Cover : Cover ?? FoundCover);
    public string? HeroImage => CustomHero ?? (WeakArt ? FoundHero ?? Hero : Hero ?? FoundHero);

    /// <summary>Neue Bilder sind da. Kommt auf dem UI-Thread.</summary>
    public event Action? ArtChanged;
    public void NotifyArt() => ArtChanged?.Invoke();

    /// <summary>Was der Launcher selbst gezählt hat, bevor die eigenen Zeiten dazukommen.</summary>
    internal (DateTime? Last, long Seconds)? Recorded { get; set; }

    public DateTime? LastPlayed { get; set; }
    public long PlaySeconds { get; set; }
    public bool Favorite { get; set; }
    public bool Hidden { get; set; }
}
