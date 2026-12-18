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
/// - Almost nothing is sent back: the advice shows in the overlay window, not in the game. The one
///   exception is the cheat switch (<see cref="Send"/>, a <see cref="CheatMessage"/>).
///
/// Events are raised on a background thread.
/// </summary>
public sealed class BridgeListener : IAsyncDisposable
{
    // Port the bridge mod connects to.
    public const int DefaultPort = 47615;

    // _listener accepts connections; _stop ends everything; _current is the live connection's token.
    private readonly TcpListener _listener;
    private readonly CancellationTokenSource _stop = new();
    private volatile CancellationTokenSource? _current;
    // Guards _currentStream, which Send and the readers both touch.
    private readonly object _writeGate = new();
    private Stream? _currentStream; // the newest game's connection, for Send
    private Task? _acceptLoop;

    // Raised when a game connects, disconnects, or sends a message.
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
        // Accept connections in the background.
        _listener.Start();
        _acceptLoop = AcceptLoopAsync(_stop.Token);
    }

    private async Task AcceptLoopAsync(CancellationToken stop)
    {
        // Accept clients until stopped.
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
        // Cancelled when a newer connection replaces this one.
        var stop = current.Token;
        using (client)
        {
            try
            {
                var stream = client.GetStream();
                // Remember this stream for Send, if it's still the newest connection.
                lock (_writeGate) if (ReferenceEquals(_current, current)) _currentStream = stream;
                Connected?.Invoke();
                using var reader = new StreamReader(stream);
                // Read one JSON message per line.
                while (await reader.ReadLineAsync(stop) is { } line)
                {
                    // Ignore blank lines.
                    if (string.IsNullOrWhiteSpace(line)) continue;
                    // Valid message -> MessageReceived, anything else -> BadLine.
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
            lock (_writeGate) if (ReferenceEquals(_current, current)) _currentStream = null;
            if (ReferenceEquals(_current, current)) Disconnected?.Invoke();
        }
    }

    /// <summary>
    /// Sends one message to the game connected now (only <see cref="CheatMessage"/> is used). Returns
    /// false, without throwing, when no game is connected or the write fails: the advisor sends the
    /// switch again after the next hello anyway.
    /// </summary>
    public bool Send(BridgeMessage message)
    {
        // One JSON line, as the bridge expects.
        var bytes = System.Text.Encoding.UTF8.GetBytes(BridgeJson.Serialize(message) + "\n");
        lock (_writeGate)
        {
            // No game connected right now.
            if (_currentStream == null) return false;
            try { _currentStream.Write(bytes); return true; }
            catch (Exception e) when (e is IOException or ObjectDisposedException or InvalidOperationException) { return false; }
        }
    }

    public async ValueTask DisposeAsync()
    {
        // Stop accepting, close the socket, and wait for the loop to end.
        _stop.Cancel();
        _listener.Stop();
        if (_acceptLoop != null) await _acceptLoop;
        _stop.Dispose();
    }
}
