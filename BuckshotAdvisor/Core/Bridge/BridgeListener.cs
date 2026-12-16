using System.Net;
using System.Net.Sockets;

namespace BuckshotAdvisor.Core.Bridge;

/// <summary>
/// Waits for the in-game bridge to connect on 127.0.0.1 and reads its newline-delimited JSON.
///
/// - Listens on the loopback address only, so nothing outside this PC can connect.
/// - One game at a time: if a new connection arrives (say the game was restarted) it replaces
///   the old one.
/// - A bad line is reported through <see cref="BadLine"/> and skipped; it never stops the listener.
/// - Nothing is sent back: the advice shows in the overlay window, not in the game.
///
/// Events are raised on a background thread.
/// </summary>
public sealed class BridgeListener : IAsyncDisposable
{
    public const int DefaultPort = 47615;

    private readonly TcpListener _listener;
    private readonly CancellationTokenSource _stop = new();
    private volatile CancellationTokenSource? _current;
    private Task? _acceptLoop;

    public event Action? Connected;
    public event Action? Disconnected;
    public event Action<BridgeMessage>? MessageReceived;
    /// <summary>A line that wasn't a valid message: the line and the reason.</summary>
    public event Action<string, string>? BadLine;

    /// <param name="port">Port to listen on; 0 picks a free one (see <see cref="Port"/>).</param>
    public BridgeListener(int port = DefaultPort) =>
        _listener = new TcpListener(IPAddress.Loopback, port);

    /// <summary>The port actually in use (useful after asking for port 0).</summary>
    public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

    /// <summary>Starts listening. Throws <see cref="SocketException"/> if the port is taken.</summary>
    public void Start()
    {
        _listener.Start();
        _acceptLoop = AcceptLoopAsync(_stop.Token);
    }

    private async Task AcceptLoopAsync(CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            TcpClient client;
            try { client = await _listener.AcceptTcpClientAsync(stop); }
            catch (OperationCanceledException) { break; }
            catch (SocketException) { continue; } // a client gave up mid-handshake; keep listening
            catch (ObjectDisposedException) { break; }

            // Newest connection wins: drop the previous one, if any. Switch first, then cancel, so
            // the old reader never sees itself as current and reports a disconnect.
            var previous = _current;
            var current = CancellationTokenSource.CreateLinkedTokenSource(stop);
            _current = current;
            previous?.Cancel();
            _ = ReadClientAsync(client, current);
        }
    }

    private async Task ReadClientAsync(TcpClient client, CancellationTokenSource current)
    {
        var stop = current.Token;
        using (client)
        {
            Connected?.Invoke();
            try
            {
                using var reader = new StreamReader(client.GetStream());
                while (await reader.ReadLineAsync(stop) is { } line)
                {
                    if (string.IsNullOrWhiteSpace(line)) continue;
                    if (BridgeJson.TryParse(line, out var message, out var error))
                        MessageReceived?.Invoke(message!);
                    else
                        BadLine?.Invoke(line, error!);
                }
            }
            catch (Exception e) when (e is IOException or SocketException or OperationCanceledException or ObjectDisposedException)
            {
                // The game closed, crashed or was replaced: all the same to us.
            }
            // A connection that was replaced by a newer one isn't a disconnect from our point of view.
            if (ReferenceEquals(_current, current)) Disconnected?.Invoke();
        }
    }

    public async ValueTask DisposeAsync()
    {
        _stop.Cancel();
        _listener.Stop();
        if (_acceptLoop != null) await _acceptLoop;
        _stop.Dispose();
    }
}
