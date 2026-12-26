using System.Text.Json;
using System.Text.Json.Serialization;
using Gameview.Core.Library;

namespace Gameview.Core.Online;

public sealed class OwnedGame
{
    public uint Id { get; set; }
    public string Title { get; set; } = "";
    public string? Cover { get; set; }
    public string? Hero { get; set; }
    public string? Description { get; set; }
}

public sealed class OwnedCache
{
    /// <summary>Schon abgefragte Nummern, auch wenn kein Spiel dahintersteckt.</summary>
    public HashSet<uint> Asked { get; set; } = [];
    public List<OwnedGame> Games { get; set; } = [];
    public DateTime Checked { get; set; }
}

[JsonSerializable(typeof(OwnedCache))]
internal partial class OwnedJson : JsonSerializerContext;

/// <summary>
/// Steam-Spiele, die nicht installiert sind. Welche es gibt, steht in den Steam-Dateien auf dem PC,
/// Namen und Bilder kommen aus dem Shop. Ohne Anmeldung geht es nicht genauer.
/// </summary>
public sealed class SteamLibrary(string? steamRoot, string? file, Fetch? fetch = null)
{
    private const int Batch = 80;
    private readonly Fetch _fetch = fetch ?? Web.Get;
    private OwnedCache? _cache;

    public async Task<IReadOnlyList<Game>> NotInstalled(IEnumerable<Game> installed, bool online)
    {
        if (steamRoot is null) return [];
        var known = SteamScanner.KnownApps(steamRoot);
        _cache ??= Read();
        if (online && DateTime.UtcNow - _cache.Checked > TimeSpan.FromDays(30)) _cache = new OwnedCache { Checked = DateTime.UtcNow };
        if (online)
        {
            var changed = false;
            foreach (var ids in known.Keys.Except(_cache.Asked).Order().Chunk(Batch))
            {
                var list = string.Join(",", ids.Select(i => $$"""{"appid":{{i}}}"""));
                var query = $$$"""{"ids":[{{{list}}}],"context":{"language":"{{{Lang.Steam}}}","country_code":"{{{Lang.Country}}}"},"data_request":{"include_assets":true,"include_basic_info":true}}""";
                if (GameInfoService.ReadItems(await _fetch("https://api.steampowered.com/IStoreBrowseService/GetItems/v1/?input_json=" + Uri.EscapeDataString(query))) is not { } games) break;
                _cache.Asked.UnionWith(ids);
                _cache.Games.AddRange(games);
                changed = true;
            }
            if (changed) Save(_cache);
        }
        var here = installed.Select(g => g.Id).ToHashSet();
        return _cache.Games.Where(g => known.ContainsKey(g.Id) && !here.Contains("steam:" + g.Id) && !SteamScanner.IsTool(g.Id.ToString(), g.Title)).Select(g => new Game
        {
            Id = "steam:" + g.Id, Store = "Steam", Title = g.Title, Launch = LaunchKind.Uri, LaunchTarget = "steam://install/" + g.Id, Installed = false,
            Cover = g.Cover, Hero = g.Hero, PlaySeconds = known[g.Id].Seconds, LastPlayed = known[g.Id].Last
        }).ToList();
    }

    private OwnedCache Read()
    {
        if (file is null || !File.Exists(file)) return new OwnedCache();
        try { return JsonSerializer.Deserialize(File.ReadAllText(file), OwnedJson.Default.OwnedCache) ?? new OwnedCache(); }
        catch (JsonException) { return new OwnedCache(); }
    }

    private void Save(OwnedCache cache)
    {
        if (file is null) return;
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file + ".tmp", JsonSerializer.Serialize(cache, OwnedJson.Default.OwnedCache));
        File.Move(file + ".tmp", file, true);
    }
}
