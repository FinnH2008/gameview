using System.Net;

namespace Gameview.Core.Online;

/// <summary>Holt Text aus dem Netz. null = gerade nicht erreichbar, später erneut versuchen.</summary>
public delegate Task<string?> Fetch(string url);

public static class Web
{
    private static readonly HttpClient Http = new(new HttpClientHandler { AutomaticDecompression = DecompressionMethods.All })
    {
        Timeout = TimeSpan.FromSeconds(15), DefaultRequestHeaders = { { "User-Agent", "Gameview" } } // GitHub verlangt einen Namen
    };

    public static async Task<string?> Get(string url)
    {
        try
        {
            using var response = await Http.GetAsync(url);
            return response.IsSuccessStatusCode ? await response.Content.ReadAsStringAsync() : null;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException) { return null; }
    }
}
