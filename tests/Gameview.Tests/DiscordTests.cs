using System.Buffers.Binary;
using System.IO.Pipes;
using System.Text;
using System.Text.Json.Nodes;
using Gameview.Core;
using Gameview.Core.Host;

namespace Gameview.Tests;

/// <summary>Spricht mit einem nachgestellten Discord über eine echte Leitung.</summary>
public sealed class DiscordTests
{
    private const string App = "123456789012345678";
    private static readonly DiscordActivity Playing = new("Nordlicht", "über Steam", DateTimeOffset.FromUnixTimeSeconds(1_800_000_000), "https://example.org/cover.jpg");

    private static async Task<(int Kind, JsonNode Data)> Read(Stream s)
    {
        var head = new byte[8];
        await s.ReadExactlyAsync(head).AsTask().WaitAsync(TimeSpan.FromSeconds(10));
        var body = new byte[BinaryPrimitives.ReadInt32LittleEndian(head.AsSpan(4))];
        await s.ReadExactlyAsync(body);
        return (BinaryPrimitives.ReadInt32LittleEndian(head), JsonNode.Parse(body)!);
    }

    private static async Task Write(Stream s, int kind, string text)
    {
        var body = Encoding.UTF8.GetBytes(text);
        var all = new byte[8 + body.Length];
        BinaryPrimitives.WriteInt32LittleEndian(all, kind);
        BinaryPrimitives.WriteInt32LittleEndian(all.AsSpan(4), body.Length);
        body.CopyTo(all, 8);
        await s.WriteAsync(all);
    }

    private static async Task Until(Func<bool> done)
    {
        for (var i = 0; i < 500 && !done(); i++) await Task.Delay(10);
        Assert.True(done());
    }

    /// <summary>Jeder Verbindungsaufbau liefert dem Test das andere Ende.</summary>
    private static (DiscordStatus Status, Queue<TaskCompletionSource<Stream>> Calls) Make(int calls)
    {
        var queue = new Queue<TaskCompletionSource<Stream>>(Enumerable.Range(0, calls).Select(_ => new TaskCompletionSource<Stream>()));
        var waiting = new Queue<TaskCompletionSource<Stream>>(queue);
        return (new DiscordStatus(async cancel =>
        {
            if (!waiting.TryDequeue(out var next)) return null;
            var name = "gv" + Guid.NewGuid().ToString("N")[..10];
            var server = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
            var client = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous);
            await Task.WhenAll(server.WaitForConnectionAsync(cancel), client.ConnectAsync(cancel));
            next.SetResult(server);
            return client;
        }) { Retry = TimeSpan.FromMilliseconds(20) }, queue);
    }

    [Fact]
    public async Task Status_erscheint_und_verschwindet_mit_dem_Spiel()
    {
        var (status, calls) = Make(2);
        status.Show(App, Playing);
        await using (var discord = await calls.Dequeue().Task.WaitAsync(TimeSpan.FromSeconds(10)))
        {
            var (kind, hello) = await Read(discord);
            Assert.Equal((0, App), (kind, (string)hello["client_id"]!));
            await Write(discord, 1, "{\"cmd\":\"DISPATCH\",\"evt\":\"READY\",\"data\":{}}");
            (kind, var set) = await Read(discord);
            Assert.Equal((1, "SET_ACTIVITY"), (kind, (string)set["cmd"]!));
            var shown = set["args"]!["activity"]!;
            Assert.Equal(("Nordlicht", "über Steam", 1_800_000_000L), ((string)shown["name"]!, (string)shown["details"]!, (long)shown["timestamps"]!["start"]!));
            Assert.Equal("https://example.org/cover.jpg", (string)shown["assets"]!["large_image"]!);
            await Write(discord, 1, "{\"cmd\":\"SET_ACTIVITY\",\"evt\":null,\"data\":{}}");
            await Until(() => status.Live);
            await Write(discord, 3, "{\"a\":1}");
            Assert.Equal(4, (await Read(discord)).Kind); // auf ein Klopfen antworten
        }
        // Discord wurde neu gestartet: der Status kommt von selbst wieder
        await using var again = await calls.Dequeue().Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(0, (await Read(again)).Kind);
        await Write(again, 1, "{\"evt\":\"READY\"}");
        await Read(again);
        status.Show(App, null);
        Assert.Equal(0, await again.ReadAsync(new byte[8]).AsTask().WaitAsync(TimeSpan.FromSeconds(10))); // Leitung ist zu
        await Until(() => !status.Live);
    }

    [Fact]
    public async Task Abgelehnte_Nummer_wird_gemeldet_und_nicht_wiederholt()
    {
        var (status, calls) = Make(2);
        status.Show(App, Playing);
        await using var discord = await calls.Dequeue().Task.WaitAsync(TimeSpan.FromSeconds(10));
        await Read(discord);
        await Write(discord, 2, "{\"code\":4000,\"message\":\"Invalid Client ID\"}");
        await Until(() => status.Refused);
        await Task.Delay(80);
        Assert.False(calls.Dequeue().Task.IsCompleted);
    }

    [Theory, InlineData(null, false), InlineData("", false), InlineData("12345", false), InlineData("12345678901234567x", false), InlineData(App, true)]
    public void Nummern_werden_geprueft(string? id, bool good) => Assert.Equal(good, DiscordStatus.IsApp(id));

    [Fact]
    public void Nachricht_haelt_die_Grenzen_ein_und_verraet_keine_Dateien()
    {
        var node = JsonNode.Parse(DiscordStatus.Message(new(new string('x', 300), "a", DateTimeOffset.UnixEpoch, @"C:\Users\ich\bild.png")))!["args"]!["activity"]!;
        Assert.Equal(128, ((string)node["name"]!).Length);
        Assert.Equal(2, ((string)node["details"]!).Length);
        Assert.Null(node["assets"]);
    }

    [Fact]
    public void Schrift_und_Bewegung_gehoeren_zum_Profil()
    {
        var c = new Config { LargeText = true, LessMotion = true };
        var second = Profiles.Add(c, "Mia")!;
        Assert.True(Profiles.Switch(c, second.Id));
        Assert.Equal((false, (bool?)null), (c.LargeText, c.LessMotion));
        Assert.True(Profiles.Switch(c, Profiles.All(c).First(p => p.Id != second.Id).Id));
        Assert.Equal((true, (bool?)true), (c.LargeText, c.LessMotion));
    }
}
