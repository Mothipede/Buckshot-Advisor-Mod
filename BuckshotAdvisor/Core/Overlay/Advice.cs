using System.Text.Json.Serialization;

namespace BuckshotAdvisor.Core.Overlay;

/// <summary>One rated move as the overlay shows it.</summary>
public sealed record AdviceOption(string Move, double WinChance);

/// <summary>
/// Everything the overlay draws for one position: the recommended move, its win chance, the next
/// best options and what is known about the shells. Built from the solver's output with
/// <see cref="From"/>; plain data so it can cross a process boundary as one JSON line.
/// </summary>
public sealed record Advice
{
    /// <summary>Whose turn the advice is for. On the dealer's turn the options are the dealer's, worst for you first.</summary>
    public Side Turn { get; init; }
    /// <summary>Best moves first, at most <see cref="MaxOptions"/>. Empty when there is nothing to do (gun empty, game over).</summary>
    public IReadOnlyList<AdviceOption> Options { get; init; } = [];

    /// <summary>Chance the chambered shell is live, from what you can see.</summary>
    public double ChanceLive { get; init; }
    public int Live { get; init; }
    public int Blank { get; init; }
    /// <summary>One entry per shell still in the gun, chambered shell first.</summary>
    public IReadOnlyList<ShellKnowledge> Shells { get; init; } = [];
    public bool CurrentInverted { get; init; }
    public bool SawActive { get; init; }

    public int PlayerHp { get; init; }
    public int DealerHp { get; init; }
    public int MaxHp { get; init; }

    /// <summary>How many shots ahead the solver looked, and whether that covered the whole load.</summary>
    public int Depth { get; init; }
    public bool Exact { get; init; }

    public const int MaxOptions = 3;

    [JsonIgnore] public AdviceOption? Best => Options.Count > 0 ? Options[0] : null;

    /// <summary>Builds the overlay's view of a solved position, in the order <see cref="Recommender"/> advises.</summary>
    public static Advice From(GameState state, IReadOnlyList<MoveValue> moves, int depth, bool exact)
    {
        state.Normalize();
        return new Advice
        {
            Turn = state.Turn,
            Options = Recommender.Rank(state, moves).Take(MaxOptions)
                .Select(m => new AdviceOption(Recommender.Describe(m.Move, state.Turn), m.WinChance)).ToArray(),
            ChanceLive = state.ChanceCurrentLive(),
            Live = state.Live,
            Blank = state.Blank,
            Shells = state.Known.ToArray(),
            CurrentInverted = state.CurrentInverted,
            SawActive = state.SawActive,
            PlayerHp = state.PlayerHp,
            DealerHp = state.DealerHp,
            MaxHp = state.MaxHp,
            Depth = depth,
            Exact = exact,
        };
    }

    /// <summary>Same as the other overload, taking depth and exactness from the solver that produced <paramref name="moves"/>.</summary>
    public static Advice From(GameState state, IReadOnlyList<MoveValue> moves, Solver solver) =>
        From(state, moves, solver.DepthReached, solver.Exact);

    /// <summary>Runs the solver on <paramref name="state"/> and builds the advice in one go.</summary>
    public static Advice Solve(GameState state, int timeBudgetMs = 1500)
    {
        var solver = new Solver();
        var moves = solver.Analyze(state, timeBudgetMs) ?? [];
        return From(state, moves, solver);
    }
}
