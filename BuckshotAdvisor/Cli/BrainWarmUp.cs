using BuckshotAdvisor.Core;
using BuckshotAdvisor.Core.Overlay;
using BuckshotAdvisor.Installer;

namespace BuckshotAdvisor.Cli;

/// <summary>
/// Runs the advice code once on a made-up position while the game is still on its intro and menu,
/// so the first real turn doesn't pay for it. .NET compiles code the first time it runs and only
/// fully optimises it after it has run a while: a cold first search does about half the work of a
/// warm one in the same time, so without this the first advice of a session looks less far ahead
/// than every later one.
///
/// It starts a moment after the panel is up, on one background thread at low priority, and takes
/// about a second. It touches nothing the real advice uses: every solver is its own object and
/// the only shared tables (<see cref="ReloadModel"/>, <see cref="ReloadNormal"/>, <see cref="ReloadDon"/>) are
/// fixed once built. Never throws.
/// </summary>
public static class BrainWarmUp
{
    /// <summary>Wait this long first: the panel's own first frames come before the brain.</summary>
    public const int DelayMs = 1000;

    // Time limits for the warm-up searches.
    private const int SolveBudgetMs = 300, DealerBudgetMs = 60;

    // The final round's starting health, for the table ReloadModel builds for it.
    private const int FinalRoundMaxHp = 6;

    // A mid-sized load with most items on both sides, so every kind of move is searched. The trays are in
    // it because without them the search takes the older dealer model, not the one a real turn uses.
    public const string Position = """
        { "live": 4, "blank": 4, "playerHp": 4, "dealerHp": 4, "maxHp": 4,
          "playerItems": { "MagnifyingGlass": 1, "Handsaw": 1, "Beer": 1, "Cigarettes": 1, "Handcuffs": 1, "BurnerPhone": 1, "Inverter": 1, "Adrenaline": 1 },
          "dealerItems": { "Cigarettes": 1, "Handcuffs": 1, "Beer": 1, "Handsaw": 1, "MagnifyingGlass": 1, "ExpiredMedicine": 1 },
          "playerTray": ["MagnifyingGlass", "Handsaw", "Beer", "Cigarettes", "Handcuffs", "BurnerPhone", "Inverter", "Adrenaline"],
          "dealerTray": ["Cigarettes", "Handcuffs", "Beer", "Handsaw", "MagnifyingGlass", "ExpiredMedicine"],
          "loadIndex": 1,
          "turn": "Player" }
        """;

    /// <summary>Starts the warm-up on its own low-priority background thread, after <see cref="DelayMs"/>.</summary>
    public static void Start()
    {
        var thread = new Thread(() =>
        {
            Thread.Sleep(DelayMs);
            _ = Run();
        })
        {
            IsBackground = true, // never keeps the advisor open
            Priority = ThreadPriority.BelowNormal,
            Name = "brain warm-up",
        };
        thread.Start();
    }

    /// <summary>
    /// The warm-up itself, on the calling thread: what a player's turn and the dealer's turn run.
    /// False if something in it failed (it is skipped then; nothing else depends on it).
    /// </summary>
    public static bool Run()
    {
        try
        {
            // Run the same steps a player's turn does: solve, word the advice, explain it.
            // The end-of-load tables are built the first time they are needed; build them now instead.
            // Only the old brain reads ReloadModel's.
            if (BrainChoice.Old) _ = ReloadModel.SuddenDeathWinChance(1, 1, 0, 0, FinalRoundMaxHp);
            ReloadNormal.WarmUp();
            var state = StateDto.Parse(Position);
            state.Normalize();
            var solver = new Solver();
            var moves = solver.Analyze(state, SolveBudgetMs);
            var advice = Advice.From(state, moves, solver);
            _ = OverlayMessage.ForAdvice(advice).ToLine();
            var shown = advice.Ranked.Take(Advice.MaxOptions).ToArray();
            var why = MoveExplanation.From(Explainer.ExplainTop(state, shown, shown.Length, solver), state.Turn, advice.Labels);
            _ = OverlayMessage.ForExplanations(why).ToLine();

            // The dealer's turn card, in double or nothing, which has its own dealer rules and scores.
            var dealer = state.Clone();
            dealer.Turn = Side.Dealer;
            dealer.DoubleOrNothing = true;
            var dealerSolver = new Solver();
            double chance = dealerSolver.Estimate(dealer, DealerBudgetMs);
            _ = OverlayMessage.ForAdvice(Advice.ForDealerTurn(dealer, chance, dealerSolver.DepthReached, dealerSolver.Exact)).ToLine();
            // Building the tables and compiling leave some 60 MB behind that nothing needs any more.
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
            return moves.Count > 0 && dealerSolver.DepthReached > 0;
        }
        catch (Exception)
        {
            return false; // only ever a head start: the real advice works the same without it
        }
    }
}
