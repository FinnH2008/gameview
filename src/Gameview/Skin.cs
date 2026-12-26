using Avalonia.Media;

namespace Gameview;

public enum HomeLayout { Rows, Dashboard, Spotlight, Strip, Center }
public enum HeaderStyle { Slit, Xbox, Ps5, Ps4, Switch }
/// <summary>PlayStation = DualSense, Ps4 = DualShock 4 (dort heißt Create noch Share), Xbox360 mit Back und Start.</summary>
public enum GlyphSet { Xbox, Xbox360, PlayStation, Ps4, Switch, Keyboard }

/// <summary>Farben, Formen und Startseiten-Aufbau eines Looks. Eigene Gestaltung, keine Marken oder Logos der Hersteller.</summary>
public sealed record Skin
{
    public required string Id { get; init; }
    public required string Name { get => T(field); init; }
    public required string Blurb { get => T(field); init; }
    public required HomeLayout Layout { get; init; }
    public required GlyphSet Glyphs { get; init; }
    public required Color BgTop { get; init; }
    public required Color BgBottom { get; init; }
    public required Color Text { get; init; }
    public required Color Muted { get; init; }
    public required Color Panel { get; init; }
    public required Color Ring { get; init; }
    public required Color Accent { get; init; }
    public required Color OnAccent { get; init; }
    public required double Radius { get; init; }
    public bool Light { get; init; }
    public bool Waves { get; init; }
    public bool PortraitTiles { get; init; }
    public HeaderStyle Header { get; init; }
    public bool BottomNav => Header == HeaderStyle.Switch;
    /// <summary>Listen mit Trennlinien statt einzelner Karten.</summary>
    public bool Flat { get; init; }
    public FontWeight TitleWeight { get; init; } = FontWeight.Bold;
    /// <summary>Schnellmenü als Leiste unten statt als Seitenleiste links.</summary>
    public bool QuickBottom { get; init; }
    public required Color Boot { get; init; }

    private static Color C(string s) => Color.Parse(s);

    public static readonly IReadOnlyList<Skin> All =
    [
        new()
        {
            Id = "xbox", Name = "Xbox-Stil", Blurb = "Großes Hintergrundbild, Kacheln und Karten", Layout = HomeLayout.Dashboard, Glyphs = GlyphSet.Xbox,
            BgTop = C("#1B211D"), BgBottom = C("#0C0F0D"), Text = C("#F4F7F4"), Muted = C("#A9B3AB"), Panel = C("#CC232A25"),
            Ring = C("#FFFFFF"), Accent = C("#107C10"), OnAccent = Colors.White, Radius = 8, Header = HeaderStyle.Xbox, TitleWeight = FontWeight.SemiBold, Boot = C("#0B3D0B")
        },
        new()
        {
            Id = "ps5", Name = "PS5-Stil", Blurb = "Großes Spielbild, kleine Leiste oben", Layout = HomeLayout.Spotlight, Glyphs = GlyphSet.PlayStation,
            BgTop = C("#10141F"), BgBottom = C("#05060A"), Text = C("#FFFFFF"), Muted = C("#B4BAC8"), Panel = C("#B81C2130"),
            Ring = C("#FFFFFF"), Accent = C("#FFFFFF"), OnAccent = C("#0B0D14"), Radius = 20, Header = HeaderStyle.Ps5, Flat = true, TitleWeight = FontWeight.Medium, QuickBottom = true, Boot = C("#0A0F24")
        },
        new()
        {
            Id = "ps4", Name = "PS4-Stil", Blurb = "Blaue Wellen, eine große Reihe", Layout = HomeLayout.Strip, Glyphs = GlyphSet.PlayStation,
            BgTop = C("#0D4DA6"), BgBottom = C("#04204F"), Text = C("#FFFFFF"), Muted = C("#BBD2F2"), Panel = C("#8C0A2F6B"),
            Ring = C("#E8F3FF"), Accent = C("#1E88E5"), OnAccent = Colors.White, Radius = 2, Waves = true, Header = HeaderStyle.Ps4, Flat = true, TitleWeight = FontWeight.Light, Boot = C("#0B3F8E")
        },
        new()
        {
            Id = "switch", Name = "Switch-Stil", Blurb = "Hell, große Kacheln in der Mitte", Layout = HomeLayout.Center, Glyphs = GlyphSet.Switch,
            BgTop = C("#EDEDED"), BgBottom = C("#E4E4E4"), Text = C("#2B2B2B"), Muted = C("#5F6265"), Panel = C("#FFFFFF"),
            Ring = C("#12A5C4"), Accent = C("#2C53E8"), OnAccent = Colors.White, Radius = 4, Light = true, Header = HeaderStyle.Switch, Flat = true, TitleWeight = FontWeight.Medium, Boot = C("#D7263D")
        },
        new()
        {
            Id = "gameview", Name = "Gameview", Blurb = "Jedes Spiel ein Spalt, der sich öffnet", Layout = HomeLayout.Rows, Glyphs = GlyphSet.Xbox,
            BgTop = C("#0D0E10"), BgBottom = C("#0D0E10"), Text = C("#F2F1EE"), Muted = C("#A9AAAE"), Panel = C("#191A1E"),
            Ring = C("#F2F1EE"), Accent = C("#F2F1EE"), OnAccent = C("#0D0E10"), Radius = 0, PortraitTiles = true, Header = HeaderStyle.Slit, Flat = true, TitleWeight = FontWeight.Medium, Boot = C("#0D0E10")
        }
    ];

    public static Skin Get(string id) => All.FirstOrDefault(s => s.Id == id) ?? All[0];
}
