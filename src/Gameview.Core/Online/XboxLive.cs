using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Gameview.Core.Host;
using Gameview.Core.Library;

namespace Gameview.Core.Online;

/// <summary>Was der Spieler auf dem Handy oder PC eintippt.</summary>
public sealed record XboxCode(string Code, string Page, string Device, TimeSpan Every, DateTime Until);

/// <summary>
/// Xbox-Erfolge des eigenen Kontos. Angemeldet wird direkt bei Microsoft, mit einem kurzen Code. Gameview sieht nie ein Passwort
/// und fragt nur nach dem Recht, sich bei Xbox auszuweisen.
/// </summary>
/// <param name="file">Verschlüsselte Ablage der Anmeldung.</param>
public sealed class XboxLive(string? file, HttpMessageHandler? net = null)
{
    /// <summary>Nummer der App bei Microsoft. Sie ist öffentlich und kein Geheimnis. Leer: noch nicht angemeldet.</summary>
    public const string OwnApp = "";
    private const string Login = "https://login.microsoftonline.com/consumers/oauth2/v2.0/", Scope = "XboxLive.signin offline_access";

    private readonly HttpClient _http = new(net ?? new HttpClientHandler { AutomaticDecompression = DecompressionMethods.All }) { Timeout = TimeSpan.FromSeconds(20) };
    private readonly SemaphoreSlim _one = new(1);

    private sealed record Account(string App, string Refresh, string? Name);
    private sealed record Pass(string Header, string User, DateTime Until);
    private Account? _account = file is not { } kept ? null : Safe.Try(() => Vault.Load(kept) is { } raw ? JsonSerializer.Deserialize<Account>(raw) : null);
    private Pass? _pass;

    public bool SignedIn => _account is not null;
    public string? Name => _account?.Name;
    public static bool IsApp(string? id) => Guid.TryParseExact(id, "D", out _);

    // ---------- Anmelden ----------

    public async Task<XboxCode?> Begin(string app)
    {
        var (ok, answer) = await Form("devicecode", ("client_id", app), ("scope", Scope));
        if (!ok || answer is null) return null;
        var page = Text(answer, "verification_uri");
        return Text(answer, "user_code") is { Length: > 0 } code && Text(answer, "device_code") is { Length: > 0 } device && page?.StartsWith("https://") == true
            ? new XboxCode(code, page, device, TimeSpan.FromSeconds(Math.Clamp(Number(answer, "interval", 5), 1, 60)), DateTime.UtcNow.AddSeconds(Number(answer, "expires_in", 900))) : null;
    }

    /// <summary>Wartet, bis der Code eingetippt ist.</summary>
    public async Task<bool> Finish(string app, XboxCode code, CancellationToken cancel)
    {
        var pause = code.Every;
        while (DateTime.UtcNow < code.Until)
        {
            await Task.Delay(pause, cancel);
            var (ok, answer) = await Form("token", ("grant_type", "urn:ietf:params:oauth:grant-type:device_code"), ("client_id", app), ("device_code", code.Device));
            if (answer is null) continue; // kurz kein Netz
            if (ok)
            {
                if (Text(answer, "refresh_token") is not { } refresh || Text(answer, "access_token") is not { } access) return false;
                _account = new(app, refresh, null);
                if (await Exchange(access) is null) { _account = null; return false; }
                Keep();
                return true;
            }
            switch (Text(answer, "error"))
            {
                case "authorization_pending": break;
                case "slow_down": pause += TimeSpan.FromSeconds(5); break;
                default: return false; // abgelehnt oder abgelaufen
            }
        }
        return false;
    }

    public void SignOut()
    {
        (_account, _pass) = (null, null);
        if (file is not null) Safe.Try(() => { File.Delete(file); return ""; });
    }

    private void Keep() { if (file is not null && _account is { } a) Safe.Try(() => { Vault.Save(file, JsonSerializer.SerializeToUtf8Bytes(a)); return ""; }); }

    /// <summary>Aus der Anmeldung bei Microsoft wird in zwei Schritten ein Ausweis für Xbox.</summary>
    private async Task<Pass?> Exchange(string access)
    {
        var user = await Post("https://user.auth.xboxlive.com/user/authenticate", new JsonObject
        {
            ["RelyingParty"] = "http://auth.xboxlive.com", ["TokenType"] = "JWT",
            ["Properties"] = new JsonObject { ["AuthMethod"] = "RPS", ["SiteName"] = "user.auth.xboxlive.com", ["RpsTicket"] = "d=" + access }
        });
        if (user is null || Text(user, "Token") is not { } token) return null;
        var xsts = await Post("https://xsts.auth.xboxlive.com/xsts/authorize", new JsonObject
        {
            ["RelyingParty"] = "http://xboxlive.com", ["TokenType"] = "JWT", ["Properties"] = new JsonObject { ["UserTokens"] = new JsonArray(token), ["SandboxId"] = "RETAIL" }
        });
        if (xsts?["DisplayClaims"]?["xui"]?[0] is not { } me || Text(xsts, "Token") is not { } final || Text(me, "uhs") is not { } hash || Text(me, "xid") is not { } id) return null;
        if (Text(me, "gtg") is { } name && _account is { } a) _account = a with { Name = name };
        var until = DateTime.TryParse(Text(xsts, "NotAfter"), null, System.Globalization.DateTimeStyles.AdjustToUniversal, out var end) ? end : DateTime.UtcNow.AddHours(1);
        return _pass = new Pass($"XBL3.0 x={hash};{final}", id, until.AddMinutes(-5));
    }

    private async Task<Pass?> Ready()
    {
        await _one.WaitAsync();
        try
        {
            if (_pass is { } p && p.Until > DateTime.UtcNow) return p;
            if (_account is not { } account) return null;
            var (ok, answer) = await Form("token", ("grant_type", "refresh_token"), ("client_id", account.App), ("refresh_token", account.Refresh), ("scope", Scope));
            if (!ok)
            {
                if (answer is not null && Text(answer, "error") == "invalid_grant") SignOut(); // die Erlaubnis wurde zurückgenommen
                return null;
            }
            if (answer is null || Text(answer, "access_token") is not { } access) return null;
            if (Text(answer, "refresh_token") is { } next) { _account = account with { Refresh = next }; Keep(); }
            return await Exchange(access);
        }
        finally { _one.Release(); }
    }

    // ---------- Erfolge ----------

    /// <returns>null, wenn Xbox gerade nicht antwortet.</returns>
    public async Task<IReadOnlyList<Trophy>?> Achievements(uint title)
    {
        var list = new List<Trophy>();
        string? next = null;
        for (var page = 0; page < 20; page++)
        {
            if (await Ready() is not { } pass) return null;
            using var ask = new HttpRequestMessage(HttpMethod.Get, $"https://achievements.xboxlive.com/users/xuid({pass.User})/achievements?titleId={title}&maxItems=1000{(next is null ? "" : "&continuationToken=" + Uri.EscapeDataString(next))}");
            ask.Headers.TryAddWithoutValidation("Authorization", pass.Header);
            ask.Headers.Add("x-xbl-contract-version", "2");
            ask.Headers.AcceptLanguage.Add(new StringWithQualityHeaderValue(System.Globalization.CultureInfo.CurrentUICulture.Name is { Length: > 0 } n ? n : "de-DE"));
            var (ok, answer) = await Send(ask);
            if (!ok || answer is null) { if (!ok) _pass = null; return null; }
            foreach (var a in answer["achievements"]?.AsArray() ?? []) if (a is not null && Read(a) is { } t) list.Add(t);
            next = answer["pagingInfo"] is { } paging ? Text(paging, "continuationToken") : null;
            if (string.IsNullOrEmpty(next)) break;
        }
        return list;
    }

    private static Trophy? Read(JsonNode a)
    {
        if (Text(a, "id") is not { } id) return null;
        var done = Text(a, "progressState") == "Achieved";
        var icon = (a["mediaAssets"]?.AsArray() ?? []).Where(m => m is not null && Text(m, "type") == "Icon").Select(m => Text(m!, "url")).FirstOrDefault(u => u?.StartsWith("https://") == true);
        double? percent = a["rarity"]?["currentPercentage"] is { } p && double.TryParse(p.ToString(), System.Globalization.CultureInfo.InvariantCulture, out var value) && value > 0 ? value : null;
        return new Trophy(id, Text(a, "name") ?? id, (done ? Text(a, "description") : Text(a, "lockedDescription") ?? Text(a, "description")) ?? "", !done && a["isSecret"]?.GetValueKind() == JsonValueKind.True, icon, icon)
        {
            Unlocked = done ? GogTrophies.Moment(a["progression"] is { } g ? Text(g, "timeUnlocked") : null) ?? DateTime.UnixEpoch : null, Percent = percent
        };
    }

    // ---------- Netz ----------

    private static string? Text(JsonNode node, string name) => node is JsonObject o && o[name] is JsonValue v && v.TryGetValue<string>(out var text) ? text : null;
    private static double Number(JsonNode node, string name, double other) => node is JsonObject o && o[name] is JsonValue v && v.TryGetValue<double>(out var n) ? n : other;

    private async Task<(bool Ok, JsonNode? Answer)> Form(string what, params (string Key, string Value)[] fields)
    {
        using var ask = new HttpRequestMessage(HttpMethod.Post, Login + what) { Content = new FormUrlEncodedContent(fields.Select(f => KeyValuePair.Create(f.Key, f.Value))) };
        return await Send(ask);
    }

    private async Task<JsonNode?> Post(string url, JsonObject body)
    {
        using var ask = new HttpRequestMessage(HttpMethod.Post, url) { Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json"), Headers = { { "x-xbl-contract-version", "1" } } };
        return await Send(ask) is (true, var answer) ? answer : null;
    }

    private async Task<(bool, JsonNode?)> Send(HttpRequestMessage ask)
    {
        try
        {
            using var response = await _http.SendAsync(ask);
            var text = await response.Content.ReadAsStringAsync();
            return (response.IsSuccessStatusCode, text.Length == 0 ? new JsonObject() : JsonNode.Parse(text));
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException) { return (false, null); }
    }
}
