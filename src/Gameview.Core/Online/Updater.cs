using System.Security.Cryptography;
using System.Text.Json;

namespace Gameview.Core.Online;

public sealed record Update(Version Version, string Url, string Sha256, string Notes);

/// <summary>Neue Versionen aus den GitHub-Releases. Klappt nur, wenn das Repository öffentlich ist.</summary>
public sealed class Updater(string exe, Version current, Fetch? fetch = null)
{
    public const string Latest = "https://api.github.com/repos/FinnH2008/gameview/releases/latest";
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(15) };
    private readonly Fetch _fetch = fetch ?? Web.Get;
    private string Old => exe + ".alt";
    private string New => exe + ".neu";
    public Version Current => current;

    /// <summary>false in Reached heißt: keine Antwort oder noch kein öffentliches Release.</summary>
    public async Task<(bool Reached, Update? Update)> Check() =>
        await _fetch(Latest) is { } json ? (true, Read(json, current)) : (false, null);

    internal static Update? Read(string json, Version current)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var r = doc.RootElement;
            if (!Version.TryParse(r.GetProperty("tag_name").GetString()!.TrimStart('v'), out var version) || Three(version) <= Three(current)) return null;
            foreach (var a in r.GetProperty("assets").EnumerateArray())
            {
                if (a.GetProperty("name").GetString() != "Gameview.exe") continue;
                var url = a.GetProperty("browser_download_url").GetString()!;
                // Ohne Prüfsumme wird nichts eingespielt
                if (!url.StartsWith("https://github.com/FinnH2008/gameview/", StringComparison.OrdinalIgnoreCase) || !a.TryGetProperty("digest", out var d) || d.GetString() is not { } digest || !digest.StartsWith("sha256:")) return null;
                return new Update(Three(version), url, digest[7..], r.TryGetProperty("body", out var b) ? b.GetString() ?? "" : "");
            }
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException) { }
        return null;
    }

    private static Version Three(Version v) => new(v.Major, v.Minor, Math.Max(v.Build, 0));

    /// <summary>Lädt, prüft und tauscht die .exe aus. Danach muss Gameview neu starten.</summary>
    public async Task Install(Update update, Func<string, Task<Stream>>? open = null)
    {
        try
        {
            await using (var source = await (open ?? Http.GetStreamAsync)(update.Url))
            await using (var target = File.Create(New)) await source.CopyToAsync(target);
            string hash;
            await using (var check = File.OpenRead(New)) hash = Convert.ToHexString(await SHA256.HashDataAsync(check));
            if (!hash.Equals(update.Sha256, StringComparison.OrdinalIgnoreCase)) throw new IOException(T("Die geladene Datei ist beschädigt."));
        }
        catch { File.Delete(New); throw; }
        // Eine laufende .exe lässt sich unter Windows nicht überschreiben, aber umbenennen.
        File.Move(exe, Old, true);
        try { File.Move(New, exe); }
        catch { File.Move(Old, exe); throw; }
    }

    /// <summary>Nach dem Neustart die alte Version löschen.</summary>
    public void CleanUp()
    {
        foreach (var f in new[] { Old, New })
        {
            try { File.Delete(f); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }
}
