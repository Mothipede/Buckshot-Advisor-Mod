using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using BuckshotAdvisor.Core;
using BuckshotAdvisor.Core.Bridge;

namespace BuckshotAdvisor.Tests;

/// <summary>Talks to a real listener over loopback, the way the game would.</summary>
public class BridgeListenerTests : IAsyncLifetime
{
    private readonly BridgeListener _listener = new(port: 0); // any free port
    private readonly BlockingCollection<string> _events = new();

    public Task InitializeAsync()
    {
        _listener.Connected += () => _events.Add("connected");
        _listener.Disconnected += () => _events.Add("disconnected");
        _listener.MessageReceived += m => _events.Add(BridgeJson.Serialize(m));
        _listener.BadLine += (line, _) => _events.Add("bad: " + line);
        _listener.Start();
        return Task.CompletedTask;
    }

    public async Task DisposeAsync() => await _listener.DisposeAsync();

    private string Next()
    {
        Assert.True(_events.TryTake(out var e, TimeSpan.FromSeconds(5)), "timed out waiting for the listener");
        return e!;
    }

    private async Task<TcpClient> ConnectAsync()
    {
        var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, _listener.Port);
        return client;
    }

    private static Task SendAsync(TcpClient client, string text) =>
        client.GetStream().WriteAsync(Encoding.UTF8.GetBytes(text)).AsTask();

    // Good lines arrive as messages; lines that don't parse are skipped.
    [Fact]
    public async Task ReceivesMessagesAndSkipsBadLines()
    {
        using var client = await ConnectAsync();
        Assert.Equal("connected", Next());

        await SendAsync(client, "{\"type\":\"turn\",\"side\":\"Player\"}\n");
        await SendAsync(client, "garbage\n\n");
        // A message split across two writes still arrives as one.
        await SendAsync(client, "{\"type\":\"invert\",");
        await SendAsync(client, "\"by\":\"Dealer\"}\r\n");

        Assert.Equal(BridgeJson.Serialize(new TurnMessage(Side.Player)), Next());
        Assert.Equal("bad: garbage", Next());
        Assert.Equal(BridgeJson.Serialize(new InvertMessage(Side.Dealer)), Next());
    }

    // Messages that arrive together are all handled at once, whatever their size in bytes, also when
    // they exactly fill a read buffer.
    [Theory]
    [InlineData(1023)]
    [InlineData(1024)]
    [InlineData(2048)]
    [InlineData(3072)]
    [InlineData(4096)]
    [InlineData(8192)]
    public async Task ABurstOfAnySizeIsHandledAtOnce(int size)
    {
        using var client = await ConnectAsync();
        Assert.Equal("connected", Next());

        const string first = "{\"type\":\"turn\",\"side\":\"Dealer\"}\n", last = "{\"type\":\"turn\",\"side\":\"Player\"}\n";
        await SendAsync(client, first + new string(' ', size - first.Length - last.Length) + last);

        Assert.Equal(BridgeJson.Serialize(new TurnMessage(Side.Dealer)), Next());
        Assert.Equal(BridgeJson.Serialize(new TurnMessage(Side.Player)), Next());
    }

    // What the game sends before the listener is started waits for it, instead of getting lost.
    [Fact]
    public async Task MessagesSentBeforeTheStartAreKept()
    {
        await using var listener = new BridgeListener(port: 0);
        listener.Listen();
        using var game = new TcpClient();
        await game.ConnectAsync(IPAddress.Loopback, listener.Port);
        await SendAsync(game, "{\"type\":\"phase\",\"phase\":\"Menu\"}\n");
        await Task.Delay(100);

        var heard = new TaskCompletionSource<BridgeMessage>();
        listener.MessageReceived += m => heard.TrySetResult(m);
        listener.Start();
        Assert.Equal(new PhaseMessage("Menu"), await heard.Task.WaitAsync(TimeSpan.FromSeconds(5)));
    }

    // A character split over two reads still arrives whole.
    [Fact]
    public async Task ASplitCharacterArrivesWhole()
    {
        using var client = await ConnectAsync();
        Assert.Equal("connected", Next());

        var bytes = Encoding.UTF8.GetBytes("caf\u00e9\n");
        await client.GetStream().WriteAsync(bytes.AsMemory(0, 4));
        await Task.Delay(100);
        await client.GetStream().WriteAsync(bytes.AsMemory(4));

        Assert.Equal("bad: caf\u00e9", Next());
    }

    // One endless line (not the game) ends the connection instead of filling memory; the next
    // connection works as usual.
    [Fact]
    public async Task AnEndlessLineEndsTheConnection()
    {
        using (var flood = await ConnectAsync())
        {
            Assert.Equal("connected", Next());
            var chunk = new string('x', 64 * 1024);
            for (int sent = 0; sent <= BridgeListener.MaxLineChars; sent += chunk.Length)
                await SendAsync(flood, chunk);
            Assert.Equal("disconnected", Next());
        }

        using var game = await ConnectAsync();
        Assert.Equal("connected", Next());
        await SendAsync(game, "{\"type\":\"turn\",\"side\":\"Dealer\"}\n");
        Assert.Contains("Dealer", Next());
    }

    // A last line without a newline still arrives when the game closes the connection.
    [Fact]
    public async Task LastLineWithoutNewlineArrives()
    {
        using (var client = await ConnectAsync())
        {
            Assert.Equal("connected", Next());
            await SendAsync(client, "{\"type\":\"turn\",\"side\":\"Player\"}");
        }
        Assert.Equal(BridgeJson.Serialize(new TurnMessage(Side.Player)), Next());
        Assert.Equal("disconnected", Next());
    }

    // After the game disconnects, a new connection is picked up.
    [Fact]
    public async Task SurvivesDisconnectAndReconnect()
    {
        using (var first = await ConnectAsync())
        {
            Assert.Equal("connected", Next());
            await SendAsync(first, "{\"type\":\"hello\",\"version\":1,\"mode\":\"singleplayer\"}\n");
            Assert.Contains("hello", Next());
        }
        Assert.Equal("disconnected", Next());

        using var second = await ConnectAsync();
        Assert.Equal("connected", Next());
        await SendAsync(second, "{\"type\":\"turn\",\"side\":\"Dealer\"}\n");
        Assert.Contains("Dealer", Next());
    }

    // A second connection takes over from the first.
    [Fact]
    public async Task NewConnectionReplacesTheOldOne()
    {
        using var first = await ConnectAsync();
        Assert.Equal("connected", Next());
        using var second = await ConnectAsync();
        Assert.Equal("connected", Next());

        await SendAsync(second, "{\"type\":\"turn\",\"side\":\"Player\"}\n");
        Assert.Contains("Player", Next());
        // The replaced connection's end is not reported as a disconnect.
        Assert.False(_events.TryTake(out _, TimeSpan.FromMilliseconds(200)));
    }

    // The listener can't be reached from other machines.
    [Fact]
    public void OnlyListensOnLoopback()
    {
        var other = Dns.GetHostAddresses(Dns.GetHostName())
            .FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(a));
        if (other == null) return; // no network adapter to try from

        using var client = new TcpClient();
        Assert.ThrowsAny<SocketException>(() => client.Connect(other, _listener.Port));
    }
}
