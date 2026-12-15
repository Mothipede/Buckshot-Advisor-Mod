using System.Net.Sockets;
using BuckshotAdvisor.Core;
using BuckshotAdvisor.Core.Bridge;
using BuckshotAdvisor.Core.Overlay;

namespace BuckshotAdvisor.Cli;

/// <summary>
/// `BuckshotAdvisor live`: waits for the game, tracks what the player can see, and shows the best
/// moves (in the console and the overlay) every time it is the player's turn to act.
/// </summary>
public sealed class LiveMode(IAdviceSink sink)
{
    private const int SolveBudgetMs = 1000;

    private readonly object _gate = new();
    private readonly KnowledgeTracker _tracker = new();
    private string? _lastProblem;

    public static async Task<int> RunAsync(int port, bool overlay)
    {
        var console = new ConsoleAdviceSink();
        using var window = overlay ? OverlayProcessSink.Start() : null;
        if (window?.Problem is { } problem)
            console.ShowStatus($"No overlay: {problem} Advice is printed here only.");
        IAdviceSink sink = window != null ? new MultiAdviceSink(console, window) : console;

        var live = new LiveMode(sink);
        await using var listener = new BridgeListener(port);
        listener.Connected += () => sink.ShowStatus("Game connected.");
        listener.Disconnected += () => sink.ShowStatus("Game disconnected. Waiting for it...");
        listener.BadLine += (_, error) => console.ShowStatus($"Skipped a message I couldn't read ({error}).");
        listener.MessageReceived += live.OnMessage;

        try { listener.Start(); }
        catch (SocketException e)
        {
            Console.Error.WriteLine($"Can't listen on 127.0.0.1:{port} ({e.Message}). Is another advisor already running?");
            return 1;
        }

        console.ShowStatus($"Live mode: listening on 127.0.0.1:{listener.Port}. Ctrl+C to quit.");
        sink.ShowStatus("Waiting for the game...");

        var quit = new TaskCompletionSource();
        Console.CancelKeyPress += (_, e) => { e.Cancel = true; quit.TrySetResult(); };
        await quit.Task;
        Console.WriteLine("Bye.");
        return 0;
    }

    /// <summary>Called on the listener's thread, one message at a time.</summary>
    public void OnMessage(BridgeMessage message)
    {
        lock (_gate)
        {
            try
            {
                Handle(message);
            }
            catch (Exception e)
            {
                // A bug in here must not take the listener down with it.
                sink.ShowStatus($"Something went wrong handling {message.GetType().Name}: {e.Message}");
            }
        }
    }

    private void Handle(BridgeMessage message)
    {
        _tracker.Apply(message);

        switch (message)
        {
            case HelloMessage { Mode: "singleplayer" }:
                sink.ShowStatus("Singleplayer match. Waiting for the shotgun to be loaded...");
                break;
            case HelloMessage:
                sink.ShowStatus("Connected. Advice starts in a singleplayer match.");
                break;
            case LoadMessage load:
                sink.ShowStatus($"New load: {load.Live} live, {load.Blank} blank.");
                break;
            case TurnMessage { Side: Side.Player }:
                ShowAdvice();
                break;
            case ShotMessage when _tracker.IsReady && _tracker.State.Turn == Side.Dealer && _tracker.State.Remaining > 0:
                sink.ShowStatus("Dealer's turn...");
                break;
        }

        if (_tracker.OutOfSyncReason != _lastProblem)
        {
            _lastProblem = _tracker.OutOfSyncReason;
            if (_lastProblem != null)
                sink.ShowStatus($"Lost track of the shells ({_lastProblem}). Advice resumes at the next load.");
        }
    }

    private void ShowAdvice()
    {
        if (!_tracker.HasLoad)
        {
            sink.ShowStatus("Your turn, but I joined mid-load. Advice starts at the next load.");
            return;
        }
        if (!_tracker.IsReady || _tracker.State.Remaining == 0) return;

        var state = _tracker.State.Clone();
        var solver = new Solver();
        var moves = solver.Analyze(state, SolveBudgetMs);
        sink.ShowAdvice(Advice.From(state, moves, solver));
    }
}
