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

    [Fact]
    public async Task SendsLinesBackToTheGame()
    {
        Assert.False(_listener.TrySend("nobody is connected"));

        using var client = await ConnectAsync();
        Assert.Equal("connected", Next());
        Assert.True(_listener.TrySend("{\"type\":\"status\",\"status\":\"one\"}"));
        Assert.True(_listener.TrySend("{\"type\":\"status\",\"status\":\"two\"}"));

        using var reader = new StreamReader(client.GetStream());
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        Assert.Equal("{\"type\":\"status\",\"status\":\"one\"}", await reader.ReadLineAsync(timeout.Token));
        Assert.Equal("{\"type\":\"status\",\"status\":\"two\"}", await reader.ReadLineAsync(timeout.Token));
    }

    [Fact]
    public async Task AGameThatNeverReadsCantBlockSending()
    {
        using var client = await ConnectAsync(); // never reads
        Assert.Equal("connected", Next());
        string big = new('x', 64 * 1024);

        var sw = System.Diagnostics.Stopwatch.StartNew();
        for (int i = 0; i < 200; i++) _listener.TrySend(big); // ~13 MB, far more than socket buffers
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(2), $"took {sw.Elapsed}");

        // And reading still works.
        await SendAsync(client, "{\"type\":\"turn\",\"side\":\"Player\"}\n");
        Assert.Contains("Player", Next());
    }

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
