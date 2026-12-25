using System.Buffers.Binary;
using System.IO.Pipes;
using System.Net.Sockets;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Gameview.Core.Host;

/// <summary>Was Freunde in Discord sehen.</summary>
/// <param name="Image">Öffentliche Bildadresse. Eigene Bilder werden nie übertragen.</param>
public sealed record DiscordActivity(string Title, string State, DateTimeOffset Since, string? Image = null);

/// <summary>
/// Spielstatus in Discord. Spricht nur mit dem Discord-Programm auf diesem PC, über dieselbe Leitung wie Spiele auch.
/// Reißt die Leitung ab oder startet Discord erst später, versucht es Gameview wieder.
/// </summary>
/// <param name="open">Ersatz für die echte Leitung, nur für Tests.</param>
public sealed class DiscordStatus(Func<CancellationToken, Task<Stream?>>? open = null)
{
    /// <summary>Nummer der App bei Discord. Sie ist öffentlich und kein Geheimnis. Leer: noch nicht angemeldet.</summary>
    public const string OwnApp = "";

    private readonly Func<CancellationToken, Task<Stream?>> _open = open ?? Connect;
    private readonly object _gate = new();
    private CancellationTokenSource? _stop;
    private DiscordActivity? _shown;
    private string? _app;
    private Task _work = Task.CompletedTask;

    internal TimeSpan Retry { get; init; } = TimeSpan.FromSeconds(20);
    /// <summary>Discord hat die Nummer abgelehnt.</summary>
    public bool Refused { get; private set; }
    /// <summary>Der Status steht gerade in Discord.</summary>
    public bool Live { get; private set; }

    public static bool IsApp(string? id) => id is { Length: >= 17 and <= 20 } && id.All(char.IsAsciiDigit);

    /// <summary>Zeigt den Status oder nimmt ihn mit null zurück.</summary>
    public void Show(string? app, DiscordActivity? activity)
    {
        lock (_gate)
        {
            if (!IsApp(app)) activity = null;
            if (activity == _shown && app == _app) return;
            (_shown, _app) = (activity, app);
            _stop?.Cancel();
            _stop = null;
            if (activity is null) return;
            var (before, stop) = (_work, _stop = new CancellationTokenSource());
            Refused = false;
            _work = Task.Run(() => Run(before, app!, activity, stop.Token));
        }
    }

    private async Task Run(Task before, string app, DiscordActivity activity, CancellationToken cancel)
    {
        await before; // erst muss die alte Leitung zu sein
        try
        {
            while (!cancel.IsCancellationRequested && !Refused)
            {
                try
                {
                    await using var pipe = await _open(cancel);
                    if (pipe is not null) await Talk(pipe, app, activity, cancel);
                }
                catch (Exception e) when (e is IOException or SocketException or TimeoutException or UnauthorizedAccessException or JsonException or InvalidDataException) { }
                Live = false;
                if (!Refused) await Task.Delay(Retry, cancel);
            }
        }
        catch (OperationCanceledException) { }
        finally { Live = false; }
    }

    // Aufbau jeder Nachricht: Art und Länge als 32-Bit-Zahlen, dann JSON
    private const int Hello = 0, Frame = 1, Bye = 2, Ping = 3, Pong = 4;

    private async Task Talk(Stream pipe, string app, DiscordActivity activity, CancellationToken cancel)
    {
        await Send(pipe, Hello, new JsonObject { ["v"] = 1, ["client_id"] = app }.ToJsonString(), cancel);
        if (await Receive(pipe, cancel) is not (Frame, _)) { Refused = true; return; }
        await Send(pipe, Frame, Message(activity), cancel);
        // Offen halten, solange gespielt wird: mit der Leitung verschwindet auch der Status
        while (await Receive(pipe, cancel) is var (kind, text) && kind != Bye)
        {
            if (kind == Ping) await Send(pipe, Pong, text, cancel);
            else if (kind == Frame) Live = JsonNode.Parse(text)?["evt"]?.GetValue<string>() != "ERROR";
        }
    }

    internal static string Message(DiscordActivity a)
    {
        // Discord verlangt 2 bis 128 Zeichen
        static string Fit(string text) => text.Length > 128 ? text[..127] + "…" : text.PadRight(2, '\u200B');
        var shown = new JsonObject
        {
            ["type"] = 0, ["name"] = Fit(a.Title), ["details"] = Fit(a.State), ["timestamps"] = new JsonObject { ["start"] = a.Since.ToUnixTimeSeconds() }, ["instance"] = false
        };
        if (a.Image is { Length: < 256 } image && image.StartsWith("https://", StringComparison.Ordinal)) shown["assets"] = new JsonObject { ["large_image"] = image, ["large_text"] = Fit(a.Title) };
        return new JsonObject { ["cmd"] = "SET_ACTIVITY", ["args"] = new JsonObject { ["pid"] = Environment.ProcessId, ["activity"] = shown }, ["nonce"] = Guid.NewGuid().ToString() }.ToJsonString();
    }

    private static async Task Send(Stream pipe, int kind, string text, CancellationToken cancel)
    {
        var length = System.Text.Encoding.UTF8.GetByteCount(text);
        var all = new byte[8 + length];
        BinaryPrimitives.WriteInt32LittleEndian(all, kind);
        BinaryPrimitives.WriteInt32LittleEndian(all.AsSpan(4), length);
        System.Text.Encoding.UTF8.GetBytes(text, all.AsSpan(8));
        await pipe.WriteAsync(all, cancel);
        await pipe.FlushAsync(cancel);
    }

    private static async Task<(int Kind, string Text)> Receive(Stream pipe, CancellationToken cancel)
    {
        var head = new byte[8];
        await pipe.ReadExactlyAsync(head, cancel);
        var length = BinaryPrimitives.ReadInt32LittleEndian(head.AsSpan(4));
        if (length is < 0 or > 1 << 20) throw new InvalidDataException();
        var body = new byte[length];
        await pipe.ReadExactlyAsync(body, cancel);
        return (BinaryPrimitives.ReadInt32LittleEndian(head), System.Text.Encoding.UTF8.GetString(body));
    }

    private static async Task<Stream?> Connect(CancellationToken cancel)
    {
        if (OperatingSystem.IsWindows())
        {
            for (var i = 0; i < 10; i++)
            {
                if (!File.Exists($@"\\.\pipe\discord-ipc-{i}")) continue;
                var pipe = new NamedPipeClientStream(".", $"discord-ipc-{i}", PipeDirection.InOut, PipeOptions.Asynchronous);
                try { await pipe.ConnectAsync(1000, cancel); return pipe; }
                catch { await pipe.DisposeAsync(); throw; }
            }
            return null;
        }
        var root = new[] { "XDG_RUNTIME_DIR", "TMPDIR", "TMP", "TEMP" }.Select(Environment.GetEnvironmentVariable).FirstOrDefault(d => !string.IsNullOrEmpty(d)) ?? "/tmp";
        // Als Flatpak oder Snap liegt die Leitung in einem Unterordner
        foreach (var place in new[] { "", "app/com.discordapp.Discord", "snap.discord", "app/dev.vencord.Vesktop" })
            for (var i = 0; i < 10; i++)
            {
                var path = Path.Combine(root, place, $"discord-ipc-{i}");
                if (!File.Exists(path)) continue;
                var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
                try { await socket.ConnectAsync(new UnixDomainSocketEndPoint(path), cancel); return new NetworkStream(socket, true); }
                catch (SocketException) { socket.Dispose(); } // Reste einer alten Sitzung
            }
        return null;
    }
}
