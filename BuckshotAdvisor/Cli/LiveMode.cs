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
    private const int ExplainBudgetMs = 150; // per outcome; small loads are exact well within it

    /// <summary>
    /// Runs the "why" for each advice off the listener's thread, so the next game message isn't
    /// held up. Tests swap in a synchronous runner.
    /// </summary>
    public Action<Action> RunInBackground { get; init; } = work => Task.Run(work);

    private readonly object _gate = new();
    private KnowledgeTracker _tracker = new();
    private string? _lastProblem;
    private UInt128? _lastAdvised;
    private bool _atTable = true; // until the bridge says otherwise

    public const string WaitingForGame = "Waiting for the game to start...";

    /// <summary>
    /// What to show for each step of the game's intro (see <see cref="PhaseMessage"/>), or null
    /// when there is nothing to say: at "Table" the advice takes over, and unknown names are skipped.
    /// </summary>
    public static string? PhaseStatus(string? phase) => phase switch
    {
        "Menu" => "Start a singleplayer game.",
        "Door" => "Go through the door.",
        "Seat" => "Walking to the table...",
        "Waiver" => "Sign the waiver.",
        "Items" => "Take your items from the briefcase.",
        "Loading" => "The dealer is loading the shotgun...",
        _ => null,
    };

    /// <param name="overlay">Show advice in the separate overlay window.</param>
    /// <param name="inGame">Send advice back to the bridge, which draws it inside the game.</param>
    public static async Task<int> RunAsync(int port, bool overlay, bool inGame = true)
    {
        var console = new ConsoleAdviceSink();
        using var window = overlay ? OverlayProcessSink.Start() : null;
        if (window?.Problem is { } problem)
            console.ShowStatus($"No overlay window ({problem}).");
        await using var listener = new BridgeListener(port);
        var game = inGame ? new InGameAdviceSink(listener.TrySend) : null;

        var sinks = new List<IAdviceSink> { console };
        if (window != null) sinks.Add(window);
        if (game != null) sinks.Add(game);
        IAdviceSink sink = sinks.Count == 1 ? console : new MultiAdviceSink([.. sinks]);

        var live = new LiveMode(sink);
        listener.Disconnected += () =>
        {
            game?.Reset();
            sink.ShowStatus(WaitingForGame);
        };
        listener.BadLine += (_, error) => console.ShowStatus($"Skipped an unreadable game message ({error}).");
        // The in-game sink must see the bridge's hello before live mode answers it.
        if (game != null) listener.MessageReceived += game.Observe;
        listener.MessageReceived += live.OnMessage;

        try { listener.Start(); }
        catch (SocketException e)
        {
            Console.Error.WriteLine($"Port {port} is busy ({e.Message}). Is Buckshot Advisor already open?");
            return 1;
        }

        console.ShowStatus(window is { Problem: null }
            ? "Buckshot Advisor is running. Ctrl+Alt+Q (or Ctrl+C here) to quit."
            : "Buckshot Advisor is running. Ctrl+C to quit.");
        sink.ShowStatus(WaitingForGame);

        var quit = new TaskCompletionSource();
        Console.CancelKeyPress += (_, e) => { e.Cancel = true; quit.TrySetResult(); };
        // Ctrl+Alt+Q on the overlay quits everything, not just the window.
        if (window != null)
        {
            window.QuitByUser += () => quit.TrySetResult();
            if (window.WasQuitByUser) quit.TrySetResult();
        }
        await quit.Task;
        Console.WriteLine("Buckshot Advisor closed.");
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
                sink.ShowStatus($"Error reading the game ({message.GetType().Name}: {e.Message}).");
            }
        }
    }

    private void Handle(BridgeMessage message)
    {
        if (message is HelloMessage hello)
        {
            // "unsupported" means no singleplayer table: the main menu, or multiplayer. Forget the
            // last match and ignore what follows (the bridge replays that old match after it) until
            // a singleplayer table appears.
            bool atTable = hello.Mode == "singleplayer";
            if (!atTable && _atTable)
            {
                _tracker = new KnowledgeTracker();
                _lastAdvised = null;
                _lastProblem = null;
                sink.ShowStatus(WaitingForGame);
            }
            _atTable = atTable;
            return;
        }
        if (message is PhaseMessage phase)
        {
            // Checked before the "unsupported" gate: the first step happens on the main menu.
            if (PhaseStatus(phase.Phase) is { } status) sink.ShowStatus(status);
            return;
        }
        if (!_atTable) return;

        _tracker.Apply(message);

        switch (message)
        {
            case LoadMessage load:
                sink.ShowStatus($"New load: {load.Live} live, {load.Blank} blank.");
                // The player always acts first after a load, so advise now rather than relying on
                // the turn signal alone; the turn signal that follows won't repeat the same advice.
                _lastAdvised = null;
                ShowAdvice();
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
                sink.ShowStatus($"Shells don't add up ({_lastProblem}). Advice is back at the next load.");
        }
    }

    private void ShowAdvice()
    {
        // Before the first load (the game is starting, or it was already mid-load) there are no
        // shell counts to work from: keep waiting quietly for the next load.
        if (!_tracker.IsReady || _tracker.State.Remaining == 0 || _tracker.State.Turn != Side.Player) return;

        var state = _tracker.State.Clone();
        state.Normalize();
        var key = state.Key();
        if (key == _lastAdvised) return; // same position as the advice already on screen

        var solver = new Solver();
        var moves = solver.Analyze(state, SolveBudgetMs);
        sink.ShowAdvice(Advice.From(state, moves, solver));
        _lastAdvised = key; // only once it's really on screen, so a failure is retried
        ExplainLater(state, Recommender.Rank(state, moves).Take(Advice.MaxOptions).ToArray(), key);
    }

    /// <summary>Works out why each shown move scores what it does, and shows it if still current.</summary>
    private void ExplainLater(GameState state, IReadOnlyList<MoveValue> shown, UInt128 key) => RunInBackground(() =>
    {
        try
        {
            // Its own solver: the advice's one isn't safe to share across threads.
            var why = MoveExplanation.From(
                Explainer.ExplainTop(state, new Solver(), shown, shown.Count, ExplainBudgetMs), state.Turn);
            lock (_gate)
            {
                if (_lastAdvised == key) sink.ShowExplanations(why); // otherwise the game has moved on
            }
        }
        catch (Exception)
        {
            // The reasons are extra: never let them replace the advice already on screen.
        }
    });
}
