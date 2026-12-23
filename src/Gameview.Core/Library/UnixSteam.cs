namespace Gameview.Core.Library;

/// <summary>Sagt dem Steam-Scanner, wo Steam ohne Registry liegt.</summary>
public sealed class SteamAt(string? root) : IRegistry
{
    public static SteamAt Default(string home, bool mac)
    {
        string[] places = mac
            ? ["Library/Application Support/Steam"]
            : [".steam/steam", ".local/share/Steam", ".var/app/com.valvesoftware.Steam/.local/share/Steam", "snap/steam/common/.local/share/Steam"];
        return new SteamAt(places.Select(p => Path.Combine(home, p)).FirstOrDefault(p => Directory.Exists(Path.Combine(p, "steamapps"))));
    }

    public string? Read(string key, string name) => key == @"HKCU\Software\Valve\Steam" && name == "SteamPath" ? root : null;
    public IReadOnlyList<string> SubKeys(string key) => [];
}
