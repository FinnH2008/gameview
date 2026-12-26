using System.Text;
using System.Text.Json;

namespace Gameview.Core.Library;

/// <param name="data">Normalerweise C:\ProgramData\Epic.</param>
public sealed class EpicScanner(string data) : IStoreScanner
{
    public string Store => "Epic Games";

    public IEnumerable<Game> Scan()
    {
        var manifests = Path.Combine(data, "EpicGamesLauncher", "Data", "Manifests");
        if (!Directory.Exists(manifests)) yield break;
        var art = Safe.Try(ReadCatalog) ?? [];
        foreach (var file in Directory.EnumerateFiles(manifests, "*.item"))
        {
            if (Safe.Try(() => ReadManifest(file, art)) is { } game) yield return game;
        }
    }

    private static string Text(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : "";

    private static Game? ReadManifest(string file, Dictionary<string, (string? Tall, string? Wide)> art)
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(file));
        var m = doc.RootElement;
        string app = Text(m, "AppName"), main = Text(m, "MainGameAppName"), dir = Text(m, "InstallLocation");
        if (app.Length == 0 || dir.Length == 0 || !Directory.Exists(dir)) return null;
        if (main.Length > 0 && main != app) return null; // Zusatzinhalt
        if (m.TryGetProperty("AppCategories", out var cats) && cats.ValueKind == JsonValueKind.Array
            && cats.GetArrayLength() > 0 && !cats.EnumerateArray().Any(c => c.GetString() == "games")) return null;

        string ns = Text(m, "CatalogNamespace"), item = Text(m, "CatalogItemId"), exe = Text(m, "LaunchExecutable");
        var key = ns.Length > 0 && item.Length > 0
            ? string.Join("%3A", new[] { ns, item, app }.Select(Uri.EscapeDataString))
            : Uri.EscapeDataString(app);
        art.TryGetValue(item, out var images);
        return new Game
        {
            Id = "epic:" + app,
            Store = "Epic Games",
            Title = Text(m, "DisplayName") is { Length: > 0 } n ? n : app,
            Launch = LaunchKind.Uri,
            LaunchTarget = $"com.epicgames.launcher://apps/{key}?action=launch&silent=true",
            Folders = [Path.GetFullPath(dir)],
            Size = m.TryGetProperty("InstallSize", out var bytes) && bytes.ValueKind == JsonValueKind.Number && bytes.TryGetInt64(out var size) && size > 0 ? size : null,
            Cover = images.Tall,
            Hero = images.Wide,
            IconExe = exe.Length > 0 ? Path.Combine(dir, exe) : null
        };
    }

    // catcache.bin ist Base64-kodiertes JSON mit den Bildadressen aus dem Store.
    private Dictionary<string, (string?, string?)> ReadCatalog()
    {
        var result = new Dictionary<string, (string?, string?)>();
        var file = Path.Combine(data, "EpicGamesLauncher", "Data", "Catalog", "catcache.bin");
        if (!File.Exists(file)) return result;
        using var doc = JsonDocument.Parse(Encoding.UTF8.GetString(Convert.FromBase64String(File.ReadAllText(file).Trim())));
        foreach (var entry in doc.RootElement.EnumerateArray())
        {
            if (!entry.TryGetProperty("keyImages", out var images) || images.ValueKind != JsonValueKind.Array) continue;
            string? Pick(string type) => images.EnumerateArray()
                .Where(i => Text(i, "type") == type).Select(i => Text(i, "url"))
                .FirstOrDefault(u => u.StartsWith("https://"));
            result[Text(entry, "id")] = (Pick("DieselGameBoxTall"), Pick("DieselGameBox"));
        }
        return result;
    }
}
