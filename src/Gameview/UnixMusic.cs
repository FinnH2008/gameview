using System.ComponentModel;
using System.Diagnostics;
using Gameview.Core.Compat;

namespace Gameview;

/// <summary>Titelmusik unter Linux und macOS: Das Abspielen übernimmt ein Programm des Systems.</summary>
public sealed class ProcessMusic : IMusicPlayer
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(30) };
    private readonly Lock _gate = new();
    private CancellationTokenSource? _cancel;

    /// <summary>Programm samt Argumenten für eine Datei. Null, wenn keins da ist.</summary>
    public static ProcessStartInfo? Player(string source, float volume, bool mac, Func<string, string?> find)
    {
        (string Name, string[] Args)[] players = mac
            ? [("afplay", ["-v", volume.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture), source])]
            : [("ffplay", ["-nodisp", "-autoexit", "-loglevel", "quiet", "-volume", ((int)(volume * 100)).ToString(), source]),
               ("mpv", ["--no-video", "--really-quiet", $"--volume={(int)(volume * 100)}", source])];
        foreach (var (name, args) in players)
        {
            if (find(name) is not { } path) continue;
            var info = new ProcessStartInfo(path) { RedirectStandardOutput = true, RedirectStandardError = true };
            foreach (var a in args) info.ArgumentList.Add(a);
            return info;
        }
        return null;
    }

    public void Play(string source, float volume)
    {
        Stop();
        var cancel = new CancellationTokenSource();
        lock (_gate) _cancel = cancel;
        _ = Task.Run(() => Loop(source, volume, cancel.Token));
    }

    private static async Task Loop(string source, float volume, CancellationToken cancel)
    {
        string? temp = null;
        try
        {
            // afplay kann keine Adressen, deshalb erst herunterladen
            if (source.StartsWith("https://"))
            {
                var bytes = await Http.GetByteArrayAsync(source, cancel);
                temp = Path.Combine(Path.GetTempPath(), $"gameview-musik-{Guid.NewGuid():N}{Path.GetExtension(new Uri(source).AbsolutePath)}");
                await File.WriteAllBytesAsync(temp, bytes, cancel);
                source = temp;
            }
            while (!cancel.IsCancellationRequested)
            {
                if (Player(source, volume, OperatingSystem.IsMacOS(), WindowsRunner.Which) is not { } info) return;
                using var player = Process.Start(info)!;
                var started = Stopwatch.StartNew();
                try { await player.WaitForExitAsync(cancel); }
                catch (OperationCanceledException) { player.Kill(); throw; }
                if (player.ExitCode != 0 || started.Elapsed < TimeSpan.FromSeconds(1)) return; // Format unbekannt oder kein Ton
            }
        }
        catch (Exception e) when (e is OperationCanceledException or IOException or HttpRequestException or Win32Exception or InvalidOperationException) { }
        finally { if (temp is not null) File.Delete(temp); }
    }

    public void Stop()
    {
        lock (_gate) { _cancel?.Cancel(); _cancel = null; }
    }
}
