using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace Gameview.Core.Compat;

/// <summary>Ein fremdes Programm in fester Version, geprüft per Prüfsumme.</summary>
/// <param name="File">Ausführbare Datei, relativ zum Ordner des Werkzeugs.</param>
public sealed record Tool(string Name, string Version, string Url, string Sha256, string File, long Bytes)
{
    public string Title => T(Name);
}

public static class ToolCatalog
{
    private const string Hub = "https://github.com/";

    /// <summary>Startet Proton ohne Steam. GE-Proton selbst lädt umu beim ersten Spielstart.</summary>
    public static readonly Tool Umu = new("umu-launcher", "1.4.4", Hub + "Open-Wine-Components/umu-launcher/releases/download/1.4.4/umu-launcher-1.4.4-zipapp.tar",
        "eb590691841f7fad3fc3ad8fd5db4ccb87849fe7948e62b28ece7a4ee48cc851", "umu/umu-run", 430080);

    private static Tool Legendary(string asset, string sha, long bytes) =>
        new("legendary", "0.21.1", Hub + "legendary-gl/legendary/releases/download/0.21.1/" + asset, sha, "legendary", bytes);

    public static readonly Tool LegendaryLinux = Legendary("legendary_linux_x64", "dbed33bbe96031e65858233e4badf0a1d401bb6cb0cc995d1237cf3a0c826a45", 3093622);
    public static readonly Tool LegendaryMacArm = Legendary("legendary_macOS_arm64", "d87978321dba9cb731fab40c72f0a30bed55baca8b5341ab21024c5733cd837e", 15275984);
    public static readonly Tool LegendaryMacIntel = Legendary("legendary_macOS_x64", "3dfab50277284b5bb0104f8710e4ff1d9ff00c992e44f5843fd0c977c5cc99c4", 15566864);

    public static readonly Tool LegendaryWindows = Legendary("legendary_windows_x64.exe", "6be77857dc0a6dd33ea7442ce8b5291944ec6da53757f81ca95b57ce794baf5b", 17654404) with { File = "legendary.exe" };

    /// <summary>Apples Game Porting Toolkit (DirectX 11 und 12), nur Apple-Chips. Es gilt Apples Lizenz.</summary>
    public static readonly Tool Gptk = new("Game Porting Toolkit", "3.0-3", Hub + "Gcenx/game-porting-toolkit/releases/download/Game-Porting-Toolkit-3.0-3/game-porting-toolkit-3.0-3.tar.xz",
        "d377683937340f914823dbb2e1252b329cbf834ff58907d0293db8cebf0e392e", "Game Porting Toolkit.app/Contents/Resources/wine/bin/wine64", 239200808);

    public static readonly Tool WineMac = new("Wine", "11.23", Hub + "Gcenx/macOS_Wine_builds/releases/download/11.23/wine-staging-11.23-macos-x64.tar.xz",
        "a0ed1eb91bdb90e255c62c4ad60521ac4b7b88bbb8759775c61d8921ef5eed63", "Wine Staging.app/Contents/Resources/wine/bin/wine", 228346412);

    public static Tool? LegendaryHere => OperatingSystem.IsLinux() ? RuntimeInformation.OSArchitecture == Architecture.X64 ? LegendaryLinux : null
        : OperatingSystem.IsMacOS() ? RuntimeInformation.OSArchitecture == Architecture.Arm64 ? LegendaryMacArm : LegendaryMacIntel
        : OperatingSystem.IsWindows() ? LegendaryWindows : null;

    /// <summary>Womit Windows-Programme hier laufen.</summary>
    public static Tool? RunnerHere => OperatingSystem.IsLinux() ? Umu
        : OperatingSystem.IsMacOS() ? RuntimeInformation.OSArchitecture == Architecture.Arm64 ? Gptk : WineMac : null;
}

/// <summary>Legt Werkzeuge im eigenen Datenordner ab. Nichts davon braucht Administratorrechte.</summary>
public sealed class ToolStore(string root, Func<string, CancellationToken, Task<Stream>>? fetch = null)
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(30) };
    private readonly Func<string, CancellationToken, Task<Stream>> _fetch = fetch ?? ((url, ct) => Http.GetStreamAsync(url, ct));

    private string Folder(Tool t) => Path.Combine(root, t.Name.Replace(' ', '-').ToLowerInvariant() + "-" + t.Version);
    public string PathOf(Tool t) => Path.Combine(Folder(t), t.File);
    public bool Has(Tool t) => File.Exists(PathOf(t));

    /// <summary>Lädt, prüft und entpackt. Erst ganz am Ende liegt etwas am richtigen Ort.</summary>
    public async Task<string> Ensure(Tool t, IProgress<int>? progress = null, CancellationToken cancel = default)
    {
        if (Has(t)) return PathOf(t);
        var work = Folder(t) + ".neu";
        if (Directory.Exists(work)) Directory.Delete(work, true);
        Directory.CreateDirectory(work);
        var archive = t.Url.EndsWith(".tar") || t.Url.EndsWith(".tar.xz") || t.Url.EndsWith(".tar.gz");
        var download = Path.Combine(work, archive ? "download.tar" : t.File);
        try
        {
            using (var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
            {
                await using var from = await _fetch(t.Url, cancel);
                await using var to = File.Create(download);
                var buffer = new byte[1 << 16];
                long done = 0;
                var shown = -1;
                int n;
                while ((n = await from.ReadAsync(buffer, cancel)) > 0)
                {
                    hash.AppendData(buffer, 0, n);
                    await to.WriteAsync(buffer.AsMemory(0, n), cancel);
                    done += n;
                    var percent = (int)Math.Min(99, 100 * done / Math.Max(1, t.Bytes));
                    if (percent != shown) progress?.Report(shown = percent);
                }
                if (!Convert.ToHexString(hash.GetHashAndReset()).Equals(t.Sha256, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException(T($"{t.Title}: Die Prüfsumme des Downloads stimmt nicht."));
            }
            if (archive)
            {
                // tar gibt es auf Linux und macOS immer, und es erhält Rechte und Verknüpfungen
                using var tar = Process.Start(new ProcessStartInfo("tar") { ArgumentList = { "-xf", download, "-C", work }, RedirectStandardError = true })!;
                var error = await tar.StandardError.ReadToEndAsync(cancel);
                await tar.WaitForExitAsync(cancel);
                if (tar.ExitCode != 0) throw new IOException(T($"{t.Title} ließ sich nicht entpacken: {error.Trim()}"));
                File.Delete(download);
            }
            var program = Path.Combine(work, t.File);
            if (!File.Exists(program)) throw new InvalidDataException(T($"{t.Title}: {t.File} fehlt im Download."));
            if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(program, File.GetUnixFileMode(program) | UnixFileMode.UserExecute);
            if (Directory.Exists(Folder(t))) Directory.Delete(Folder(t), true);
            Directory.Move(work, Folder(t));
            progress?.Report(100);
            return PathOf(t);
        }
        finally { if (Directory.Exists(work)) Directory.Delete(work, true); }
    }
}
