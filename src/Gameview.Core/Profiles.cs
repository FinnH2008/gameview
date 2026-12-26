namespace Gameview.Core;

/// <summary>Mehrere Spieler an einem PC. Das aktive Profil liegt offen in der Konfiguration, die anderen warten in <see cref="Config.Profiles"/>.</summary>
public static class Profiles
{
    /// <summary>Alle Profile in fester Reihenfolge, das aktive eingeschlossen.</summary>
    public static IReadOnlyList<ProfileData> All(Config c) => c.Profiles.Append(Pack(c)).OrderBy(p => int.TryParse(p.Id, out var n) ? n : int.MaxValue).ToList();

    private static ProfileData Pack(Config c) => new()
    {
        Id = c.ProfileId, Name = c.ProfileName, Picture = c.ProfilePicture, Color = c.ProfileColor, Skin = c.Skin, OwnTimesOnly = c.OwnTimesOnly, LargeText = c.LargeText, LessMotion = c.LessMotion,
        Favorites = c.Favorites, Hidden = c.Hidden, Folders = c.Folders, Stats = c.Stats, Days = c.Days
    };

    public static bool Switch(Config c, string id)
    {
        if (id == c.ProfileId || c.Profiles.FirstOrDefault(p => p.Id == id) is not { } next) return false;
        c.Profiles[c.Profiles.IndexOf(next)] = Pack(c);
        (c.ProfileId, c.ProfileName, c.ProfilePicture, c.ProfileColor, c.Skin, c.OwnTimesOnly) = (next.Id, next.Name, next.Picture, next.Color, next.Skin, next.OwnTimesOnly);
        (c.LargeText, c.LessMotion) = (next.LargeText, next.LessMotion);
        (c.Favorites, c.Hidden, c.Folders, c.Stats, c.Days) = (next.Favorites, next.Hidden, next.Folders, next.Stats, next.Days);
        return true;
    }

    /// <summary>Legt ein leeres Profil an, ohne dorthin zu wechseln.</summary>
    public static ProfileData? Add(Config c, string name)
    {
        var all = All(c);
        if (all.Count >= Config.MaxProfiles) return null;
        var id = all.Max(p => int.TryParse(p.Id, out var n) ? n : 0) + 1;
        var color = Enumerable.Range(0, Config.MaxProfiles).First(i => all.All(p => p.Color != i));
        var profile = new ProfileData { Id = id.ToString(), Name = name, Color = color, Skin = c.Skin, OwnTimesOnly = true };
        c.Profiles.Add(profile);
        return profile;
    }

    /// <summary>Löscht ein Profil, das gerade nicht aktiv ist.</summary>
    public static ProfileData? Remove(Config c, string id)
    {
        if (c.Profiles.FirstOrDefault(p => p.Id == id) is not { } gone) return null;
        c.Profiles.Remove(gone);
        return gone;
    }
}
