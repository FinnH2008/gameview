using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Gameview.Core.Library;

namespace Gameview.Core.Compat;

/// <summary>Epic-Spiele ohne den Epic-Launcher, über das freie Programm legendary.</summary>
/// <param name="config">Ablage von legendary, normalerweise ~/.config/legendary.</param>
public sealed partial class Legendary(ToolStore tools, WindowsRunner runner, string config, string games, Tool? tool = null) : IStoreScanner
{
    private readonly Tool? _tool = tool ?? ToolCatalog.LegendaryHere;

    public string Store => "Epic Games";
    public string Games => games;
    public static string DefaultConfig => Environment.GetEnvironmentVariable("LEGENDARY_CONFIG_PATH")
        ?? Path.Combine(Environment.GetEnvironmentVariable("XDG_CONFIG_HOME") ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config"), "legendary");

    public bool Ready => _tool is not null && tools.Has(_tool);
    public bool SignedIn => Read("user.json") is { } u && u.TryGetProperty("displayName", out _);
    public string? Account => Read("user.json") is { } u && u.TryGetProperty("displayName", out var n) ? n.GetString() : null;

    private JsonElement? Read(params string[] parts) => Json(Path.Combine([config, .. parts]));

    private static JsonElement? Json(string file)
    {
        try { return File.Exists(file) ? JsonDocument.Parse(File.ReadAllText(file)).RootElement.Clone() : null; }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { return null; }
    }

    private static string Text(JsonElement e, string name) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : "";

    public IEnumerable<Game> Scan() => Ready ? All().Where(g => g.Installed) : [];
    public IEnumerable<Game> NotInstalled() => Ready && SignedIn ? All().Where(g => !g.Installed) : [];

    private IEnumerable<Game> All()
    {
        var installed = Read("installed.json") is { ValueKind: JsonValueKind.Object } i ? i.EnumerateObject().ToDictionary(p => p.Name, p => p.Value) : [];
        var seen = new HashSet<string>();
        var metadata = Path.Combine(config, "metadata");
        foreach (var file in Directory.Exists(metadata) ? Directory.EnumerateFiles(metadata, "*.json") : [])
        {
            if (Json(file) is not { } m || Text(m, "app_name") is not { Length: > 0 } app) continue;
            var meta = m.TryGetProperty("metadata", out var x) ? x : default;
            if (meta.ValueKind == JsonValueKind.Object && meta.TryGetProperty("mainGameItem", out _)) continue; // Zusatzinhalt
            seen.Add(app);
            yield return Make(app, Text(m, "app_title"), installed.TryGetValue(app, out var entry) ? entry : null, meta);
        }
        foreach (var (app, entry) in installed)
            if (!seen.Contains(app) && !(entry.TryGetProperty("is_dlc", out var dlc) && dlc.ValueKind == JsonValueKind.True))
                yield return Make(app, Text(entry, "title"), entry, default);
    }

    private Game Make(string app, string title, JsonElement? entry, JsonElement meta)
    {
        string? Image(string type) => meta.ValueKind == JsonValueKind.Object && meta.TryGetProperty("keyImages", out var images) && images.ValueKind == JsonValueKind.Array
            ? images.EnumerateArray().Where(i => Text(i, "type") == type).Select(i => Text(i, "url")).FirstOrDefault(u => u.StartsWith("https://")) : null;
        var dir = entry is { } e ? Text(e, "install_path") : "";
        var here = dir.Length > 0 && Directory.Exists(dir);
        var windows = entry is not { } w || !Text(w, "platform").Equals("Mac", StringComparison.OrdinalIgnoreCase);
        var args = new List<string> { "launch", app };
        var prefix = runner.Prefix("epic:" + app);
        // Legendary startet Wine normalerweise selbst. Wir setzen lieber unser Werkzeug davor.
        if (windows && runner.Wrapper is { } wrapper) args.AddRange(["--no-wine", "--wrapper", wrapper]);
        return new Game
        {
            Id = "epic:" + app,
            Store = Store,
            Title = title.Length > 0 ? title : app,
            Launch = LaunchKind.Exe,
            LaunchTarget = tools.PathOf(_tool!),
            Arguments = args,
            Environment = windows ? runner.Environment_(prefix, "umu-default") : null,
            WindowsProgram = windows,
            Folders = here ? [Path.GetFullPath(dir)] : [],
            Installed = here,
            Cover = Image("DieselGameBoxTall"),
            Hero = Image("DieselGameBox")
        };
    }

    private ProcessStartInfo Command(params string[] args)
    {
        var info = new ProcessStartInfo(tools.PathOf(_tool!)) { RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = System.Text.Encoding.UTF8, UseShellExecute = false, CreateNoWindow = true };
        foreach (var a in args) info.ArgumentList.Add(a);
        info.Environment["LEGENDARY_CONFIG_PATH"] = config;
        return info;
    }

    /// <summary>Anmeldung mit dem einmaligen Code von der Epic-Seite.</summary>
    public async Task<bool> SignIn(string code)
    {
        if (CleanCode(code) is not { } clean) return false;
        await Run(Command("auth", "--code", clean), null, default);
        if (!SignedIn) return false;
        await Refresh();
        return true;
    }

    /// <summary>Auch die ganze Antwort der Epic-Seite wird angenommen.</summary>
    public static string? CleanCode(string text)
    {
        var match = Code().Match(text ?? "");
        return match.Success ? match.Value : null;
    }

    public Task SignOut() => Run(Command("auth", "--delete"), null, default);
    /// <summary>Holt die Liste aller Spiele des Kontos.</summary>
    public Task Refresh(CancellationToken cancel = default) => Run(Command("list"), null, cancel);

    public async Task<bool> Install(string app, IProgress<int> progress, CancellationToken cancel)
    {
        Directory.CreateDirectory(games);
        return await Run(Command("-y", "install", app, "--base-path", games, "--skip-sdl"), line =>
        {
            if (Percent(line) is { } p) progress.Report(p);
        }, cancel) == 0;
    }

    /// <summary>Löscht das Spiel samt Dateien.</summary>
    public async Task<bool> Uninstall(string app) => await Run(Command("-y", "uninstall", app), null, default) == 0;

    /// <summary>Trophäen eines Spiels, so wie legendary sie ausgibt. null, wenn Epic nicht antwortet.</summary>
    public async Task<string?> Achievements(string app)
    {
        try
        {
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            var info = Command("achievements", app, "--json", "--hidden");
            using var p = Process.Start(info)!;
            var (text, log) = (p.StandardOutput.ReadToEndAsync(limit.Token), p.StandardError.ReadToEndAsync(limit.Token));
            try { await p.WaitForExitAsync(limit.Token); }
            catch (OperationCanceledException) { p.Kill(true); return null; }
            await log;
            return p.ExitCode == 0 ? await text : null;
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or OperationCanceledException or IOException) { return null; }
    }

    public static int? Percent(string line) =>
        Progress().Match(line) is { Success: true } m && double.TryParse(m.Groups[1].Value, CultureInfo.InvariantCulture, out var p) ? (int)Math.Clamp(p, 0, 100) : null;

    private static async Task<int> Run(ProcessStartInfo info, Action<string>? line, CancellationToken cancel)
    {
        using var p = Process.Start(info)!;
        async Task Drain(StreamReader reader)
        {
            while (await reader.ReadLineAsync() is { } text) line?.Invoke(text);
        }
        var drained = Task.WhenAll(Drain(p.StandardOutput), Drain(p.StandardError));
        try { await p.WaitForExitAsync(cancel); }
        catch (OperationCanceledException) { p.Kill(true); throw; }
        await drained;
        return p.ExitCode;
    }

    [GeneratedRegex("(?<![0-9a-fA-F])[0-9a-f]{32}(?![0-9a-fA-F])")]
    private static partial Regex Code();
    [GeneratedRegex(@"Progress:\s*([0-9]+(?:\.[0-9]+)?)%")]
    private static partial Regex Progress();
}
