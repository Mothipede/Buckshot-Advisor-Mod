using System.Net.Sockets;
using BuckshotAdvisor.Core;
using BuckshotAdvisor.Core.Bridge;

namespace BuckshotAdvisor.Cli;

/// <summary>
/// `BuckshotAdvisor live`: waits for the game, tracks what the player can see, and prints the best
/// moves every time it is the player's turn to act.
/// </summary>
public sealed class LiveMode
{
    private const int SolveBudgetMs = 1000;

    private readonly object _gate = new();
    private readonly KnowledgeTracker _tracker = new();
    private string? _lastProblem;

    public static async Task<int> RunAsync(int port)
    {
        var live = new LiveMode();
        await using var listener = new BridgeListener(port);
        listener.Connected += () => live.Status("Game connected.");
        listener.Disconnected += () => live.Status("Game disconnected. Waiting for it to come back...");
        listener.BadLine += (line, error) => live.Status($"Skipped a message I couldn't read ({error}).");
        listener.MessageReceived += live.OnMessage;

        try { listener.Start(); }
        catch (SocketException e)
        {
            Console.Error.WriteLine($"Can't listen on 127.0.0.1:{port} ({e.Message}). Is another advisor already running?");
            return 1;
        }

        Console.WriteLine($"Live mode: listening on 127.0.0.1:{listener.Port}. Start Buckshot Roulette (with the bridge installed).");
        Console.WriteLine("Waiting for the game... (Ctrl+C to quit)");

        var quit = new TaskCompletionSource();
        Console.CancelKeyPress += (_, e) => { e.Cancel = true; quit.TrySetResult(); };
        await quit.Task;
        Console.WriteLine("Bye.");
        return 0;
    }

    private void Status(string message)
    {
        lock (_gate) Console.WriteLine($"[{DateTime.Now:HH:mm:ss}] {message}");
    }

    /// <summary>Called on the listener's thread, one message at a time.</summary>
    private void OnMessage(BridgeMessage message)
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
                Console.WriteLine($"Something went wrong handling {message.GetType().Name}: {e.Message}");
            }
        }
    }

    private void Handle(BridgeMessage message)
    {
        _tracker.Apply(message);

        switch (message)
        {
            case HelloMessage { Mode: "singleplayer" }:
                Console.WriteLine("Bridge says: singleplayer match. Waiting for the dealer to load the shotgun...");
                break;
            case HelloMessage hello:
                Console.WriteLine($"Bridge says: {hello.Mode} (menus or multiplayer). Advice starts in a singleplayer match.");
                break;
            case LoadMessage load:
                Console.WriteLine($"\nNew load: {load.Live} live, {load.Blank} blank.");
                break;
            case TurnMessage { Side: Side.Player }:
                ShowAdvice();
                break;
        }

        if (_tracker.OutOfSyncReason != _lastProblem)
        {
            _lastProblem = _tracker.OutOfSyncReason;
            if (_lastProblem != null)
                Console.WriteLine($"Lost track of the shells ({_lastProblem}). Advice resumes at the next load.");
        }
    }

    private void ShowAdvice()
    {
        if (!_tracker.HasLoad) { Console.WriteLine("Your turn, but I joined mid-load. Advice starts at the next load."); return; }
        if (!_tracker.IsReady || _tracker.State.Remaining == 0) return;

        var state = _tracker.State.Clone();
        var solver = new Solver();
        var moves = solver.Analyze(state, SolveBudgetMs);

        Console.WriteLine();
        Console.WriteLine($"Your turn. Shells: {state.Live} live, {state.Blank} blank. " +
                          $"Chambered shell is live: {state.ChanceCurrentLive():P0}");
        Console.WriteLine($"HP: you {state.PlayerHp}, dealer {state.DealerHp} (max {state.MaxHp}).");
        foreach (var (move, i) in moves.Take(3).Select((m, i) => (m, i)))
            Console.WriteLine($"  {i + 1}. {move.WinChance,6:P1} win  {move.Move}");
        Console.WriteLine($"  (looked {solver.DepthReached} shot(s) ahead{(solver.Exact ? ", exact" : "")})");
    }
}
