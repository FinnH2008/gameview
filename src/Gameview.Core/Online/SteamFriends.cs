using System.Net;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Gameview.Core.Library;

namespace Gameview.Core.Online;

public enum FriendState { Offline, Online, InGame, Unknown }

public sealed record Friend(ulong Id, string Name)
{
    public FriendState State { get; init; } = FriendState.Unknown;
    public string? Game { get; init; }
    public string? Avatar { get; init; }
}

public enum FriendsResult { Ok, NoSteam, Offline }

/// <summary>
/// Steam-Freunde ohne API-Schlüssel: die Liste kommt vom öffentlichen Profil oder aus den lokalen Steam-Dateien,
/// der Status von den öffentlichen Profilseiten. Private Profile bleiben "unbekannt".
/// </summary>
public sealed partial class SteamFriends(string? steamRoot, Fetch? fetch = null)
{
    private const ulong IdBase = 76561197960265728;
    private const int Limit = 150;
    private readonly Fetch _fetch = fetch ?? Web.Get;

    public IReadOnlyList<Friend> List { get; private set; } = [];
    public DateTime Updated { get; private set; }

    /// <summary>Konto, das zuletzt in Steam angemeldet war.</summary>
    public ulong? OwnId()
    {
        if (steamRoot is null) return null;
        var file = Path.Combine(steamRoot, "config", "loginusers.vdf");
        if (!File.Exists(file)) return null;
        var users = Safe.Try(() => Vdf.Parse(File.ReadAllText(file)))?["users"]?.Children;
        var key = users?.OrderByDescending(u => u.Value.Text("MostRecent") == "1").ThenByDescending(u => u.Value.Text("Timestamp")).Select(u => u.Key).FirstOrDefault();
        return ulong.TryParse(key, out var id) && id > IdBase ? id : null;
    }

    public async Task<FriendsResult> Refresh()
    {
        if (OwnId() is not { } own) return FriendsResult.NoSteam;
        var known = Local(own);
        var ids = ReadFriendIds(await _fetch($"https://steamcommunity.com/profiles/{own}/friends/?xml=1"));
        // Auf dem eigenen Profil verborgen: dann die Liste nehmen, die Steam auf diesem PC gespeichert hat
        if (ids.Count == 0) ids = known.Keys.ToList();

        using var slots = new SemaphoreSlim(4);
        var reached = 0;
        var refused = 0;
        var friends = await Task.WhenAll(ids.Take(Limit).Select(async id =>
        {
            var basic = new Friend(id, known.GetValueOrDefault(id) ?? "Steam-Nutzer");
            await slots.WaitAsync();
            try
            {
                if (Volatile.Read(ref refused) >= 5) return basic; // Steam bremst gerade: nicht weiter anklopfen
                if (await _fetch($"https://steamcommunity.com/profiles/{id}/?xml=1") is not { } xml) { Interlocked.Increment(ref refused); return basic; }
                Interlocked.Increment(ref reached);
                return ReadProfile(xml, basic);
            }
            finally { slots.Release(); }
        }));
        if (reached == 0 && ids.Count > 0 && List.Any(f => f.State != FriendState.Unknown)) return FriendsResult.Offline; // alten Stand behalten
        List = Sort(friends);
        Updated = DateTime.UtcNow;
        return reached == 0 && ids.Count > 0 ? FriendsResult.Offline : FriendsResult.Ok;
    }

    public static List<Friend> Sort(IEnumerable<Friend> friends) => friends
        .OrderBy(f => f.State switch { FriendState.InGame => 0, FriendState.Online => 1, FriendState.Offline => 2, _ => 3 })
        .ThenBy(f => f.Name, StringComparer.CurrentCultureIgnoreCase).ToList();

    private Dictionary<ulong, string> Local(ulong own)
    {
        var file = Path.Combine(steamRoot!, "userdata", (own - IdBase).ToString(), "config", "localconfig.vdf");
        var result = new Dictionary<ulong, string>();
        if (!File.Exists(file) || Safe.Try(() => Vdf.Parse(File.ReadAllText(file)))?["UserLocalConfigStore"]?["friends"] is not { } friends) return result;
        foreach (var (key, entry) in friends.Children)
        {
            // Gruppen stehen in derselben Liste und haben ein Kürzel ("tag")
            if (!uint.TryParse(key, out var account) || account == 0 || account + IdBase == own || entry["tag"] is not null || entry.Text("name").Length == 0) continue;
            result[account + IdBase] = entry.Text("name");
        }
        return result;
    }

    private static XElement? Parse(string? xml)
    {
        if (xml is null) return null;
        try { return XDocument.Parse(xml).Root; }
        catch (System.Xml.XmlException) { return null; }
    }

    public static List<ulong> ReadFriendIds(string? xml) =>
        Parse(xml)?.Descendants("friend").Select(f => ulong.TryParse(f.Value, out var id) ? id : 0).Where(id => id > IdBase).Distinct().ToList() ?? [];

    public static Friend ReadProfile(string xml, Friend basic)
    {
        if (Parse(xml) is not { Name.LocalName: "profile" } p) return basic;
        string? Value(string name) => p.Element(name)?.Value.Trim() is { Length: > 0 } v ? v : null;
        var state = Value("onlineState") switch { "in-game" => FriendState.InGame, "online" => FriendState.Online, "offline" => FriendState.Offline, _ => FriendState.Unknown };
        var game = state != FriendState.InGame ? null
            : p.Element("inGameInfo")?.Element("gameName")?.Value.Trim() is { Length: > 0 } n ? n
            : Value("stateMessage") is { } m ? WebUtility.HtmlDecode(Tag().Split(m)[^1]).Trim() : null;
        if (Value("privacyState") is not (null or "public") && state == FriendState.Offline) state = FriendState.Unknown; // private Profile melden immer "offline"
        return basic with { Name = Value("steamID") ?? basic.Name, State = state, Game = game, Avatar = Value("avatarFull") is { } a && a.StartsWith("https://") ? a : null };
    }

    [GeneratedRegex("<br ?/?>")]
    private static partial Regex Tag();
}
