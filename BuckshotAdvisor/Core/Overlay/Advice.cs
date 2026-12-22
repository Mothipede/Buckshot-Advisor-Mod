using System.Text.Json.Serialization;

namespace BuckshotAdvisor.Core.Overlay;

/// <summary>One rated move as the overlay shows it.</summary>
public sealed record AdviceOption(string Move, double WinChance);

/// <summary>
/// Everything the overlay draws for one position: the recommended move, its win chance, the next
/// best options and what is known about the shells. Built from the solver's output with
/// <see cref="From(GameState, IReadOnlyList{MoveValue}, int, bool)"/>; plain data so it can cross a process boundary as one JSON line.
/// </summary>
public sealed record Advice
{
    /// <summary>Whose turn the advice is for. On the dealer's turn the options are the dealer's, worst for you first.</summary>
    public Side Turn { get; init; }
    /// <summary>Best moves first, at most <see cref="MaxOptions"/>. Empty when there is nothing to do (gun empty, game over).</summary>
    public IReadOnlyList<AdviceOption> Options { get; init; } = [];

    /// <summary>Chance the chambered shell is live, from what you can see.</summary>
    public double ChanceLive { get; init; }
    // Live and blank shells still in the gun.
    public int Live { get; init; }
    public int Blank { get; init; }
    /// <summary>
    /// One entry per shell still in the gun, chambered shell first: Live or Blank when you know it,
    /// either because you saw it (magnifier, burner phone) or because the counts leave no doubt.
    /// The chambered shell is shown as it will fire, after any inverter.
    /// </summary>
    public IReadOnlyList<ShellKnowledge> Shells { get; init; } = [];
    // Whether an inverter flipped the chambered shell unseen, and whether a saw is primed.
    public bool CurrentInverted { get; init; }
    public bool SawActive { get; init; }

    // Health of each side and the round's max.
    public int PlayerHp { get; init; }
    public int DealerHp { get; init; }
    public int MaxHp { get; init; }
    /// <summary>The side's defibrillator wire is cut (final round, 2 HP or less): one life left, nothing heals it.</summary>
    public bool PlayerWireCut { get; init; }
    public bool DealerWireCut { get; init; }

    /// <summary>How many shots ahead the solver looked, and whether that covered the whole load.</summary>
    public int Depth { get; init; }
    public bool Exact { get; init; }

    /// <summary>
    /// The dealer is playing (see <see cref="ForDealerTurn"/>): the card says "Dealer's turn..." with
    /// your chance to win as things stand, instead of a move.
    /// </summary>
    public bool DealerPlaying { get; init; }

    /// <summary>The headline while the dealer plays; the dots hop on the overlay.</summary>
    public const string DealerPlayingHeadline = "Dealer's turn...";

    // How many moves the card lists: the best one, plus up to five alternatives for the expanded view.
    public const int MaxOptions = 6;

    /// <summary>The advice for a known blank where who you shoot makes no difference.</summary>
    public const string EitherShot = "Shoot yourself / the dealer";

    /// <summary>The advice for a known blank where beer and an inverter win just as quickly.</summary>
    public const string EitherEject = "Use Beer / Inverter";

    /// <summary>
    /// Achievement hints for this turn, one sentence a line with the Steam tag last (see
    /// <see cref="Bridge.Achievements.Compose"/>), or null. Only on the player's turn.
    /// </summary>
    public string? Note { get; init; }

    /// <summary>
    /// The whole position the advice is for, items included, as a state file: the bug report
    /// (Ctrl+Alt+I) puts it in the report, so the table can be rated again. Not shown on the panel.
    /// </summary>
    public StateDto? State { get; init; }

    // The top move, or null when there is none.
    [JsonIgnore] public AdviceOption? Best => Options.Count > 0 ? Options[0] : null;

    /// <summary>
    /// The words each shown move got on the panel, by move, so its reasons can carry the same words
    /// (see <see cref="MoveExplanation.From"/>). Not sent to the overlay.
    /// </summary>
    [JsonIgnore] public IReadOnlyDictionary<Move, string> Labels { get; init; } = new Dictionary<Move, string>();

    /// <summary>
    /// A known blank where who the player shoots makes no difference: the last shell, or a cuffed
    /// dealer (he skips the turn a blank at him hands over) when both shots score the same.
    /// An equal score alone isn't enough: a blank at an uncuffed dealer hands him a turn, and the
    /// score only says he is expected to play it badly. Shooting yourself keeps the turn and
    /// doesn't depend on that, so a tie there reads "Shoot yourself".
    /// </summary>
    private static bool IsEitherShot(GameState s, IReadOnlyList<MoveValue> ranked, Move m)
    {
        // Only a plain shot by the player on a known blank counts.
        if (s.Turn != Side.Player || s.ChanceCurrentLive() != 0
            || m is not { Kind: MoveKind.ShootSelf or MoveKind.ShootOpponent, IsPlain: true }) return false;
        // The last shell: nobody moves after it, so the target doesn't matter.
        if (s.Remaining == 1) return true;
        // Otherwise only a cuffed dealer makes the turn not matter.
        if (!s.DealerCuffed) return false;
        // Win chance of a plain shot of this kind, or null if it isn't in the list.
        double? Plain(MoveKind k) => ranked.Where(v => v.Move == new Move(k)).Select(v => (double?)v.WinChance).FirstOrDefault();
        return Plain(MoveKind.ShootSelf) is double self && Plain(MoveKind.ShootOpponent) is double dealer && Math.Abs(self - dealer) < Odds.Sure;
    }

    /// <summary>A magnifier used on a shell already known, only so the dealer can't steal it: nothing to "then decide" on.</summary>
    private static bool NothingToSee(GameState s, Move m) =>
        s.Turn == Side.Player && m is { Kind: MoveKind.UseItem, Item: Item.MagnifyingGlass } && !Rules.IsUseful(s, Item.MagnifyingGlass);

    /// <summary>Builds the overlay's view of a solved position, in the order <see cref="Recommender"/> advises.</summary>
    public static Advice From(GameState state, IReadOnlyList<MoveValue> moves, int depth, bool exact)
    {
        // Order the moves the way the player should see them.
        state.Normalize();
        var ranked = Recommender.Rank(state, moves);
        // Word each shown move once, so the panel and its reasons match.
        var labels = new Dictionary<Move, string>();
        foreach (var m in ranked.Take(MaxOptions))
            labels[m.Move] = IsEitherShot(state, ranked, m.Move) ? EitherShot
                : NothingToSee(state, m.Move) ? $"Use {Recommender.Name(m.Move.Item!.Value)}"
                : Recommender.Describe(m.Move, state.Turn) + Recommender.FollowUp(state, m.Move);
        if (Recommender.BeerOrInverterTie(state, ranked)) labels[ranked[0].Move] = EitherEject;
        return Table(state, depth, exact) with
        {
            Options = ranked.Take(MaxOptions)
                .Select(m => new AdviceOption(labels[m.Move], m.WinChance)).DistinctBy(o => o.Move).ToArray(),
            Labels = labels,
        };
    }

    /// <summary>What every card shows of a normalised position: whose turn, the shells, the health and the search.</summary>
    private static Advice Table(GameState state, int depth, bool exact) => new()
    {
        Turn = state.Turn,
        ChanceLive = state.ChanceCurrentLive(),
        Live = state.Live,
        Blank = state.Blank,
        Shells = ShellsAsShown(state),
        CurrentInverted = state.CurrentInverted,
        SawActive = state.SawActive,
        PlayerHp = state.PlayerHp,
        DealerHp = state.DealerHp,
        MaxHp = state.MaxHp,
        PlayerWireCut = state.CannotHeal(Side.Player),
        DealerWireCut = state.CannotHeal(Side.Dealer),
        Depth = depth,
        Exact = exact,
        State = StateDto.From(state),
    };

    /// <summary>What each shell is as far as you can tell. See <see cref="Shells"/>.</summary>
    public static ShellKnowledge[] ShellsAsShown(GameState state)
    {
        // Start from what the player has seen.
        var shells = state.Known.ToArray();
        // How many shells are unknown, and how many of those are live.
        int unknown = shells.Count(k => k == ShellKnowledge.Unknown);
        int unknownLive = state.Live - state.KnownLiveCount();
        // Counts are of the shells' original types, so this holds for an inverted chambered shell too;
        // that one is fixed up just below.
        // All unknown shells are the same type: fill them in.
        if (unknown > 0 && (unknownLive == 0 || unknownLive == unknown))
        {
            var all = unknownLive == 0 ? ShellKnowledge.Blank : ShellKnowledge.Live;
            for (int i = 0; i < shells.Length; i++)
                if (shells[i] == ShellKnowledge.Unknown) shells[i] = all;
        }
        // The chambered shell, as it will fire (after any inverter).
        if (shells.Length > 0 && state.Known[0] == ShellKnowledge.Unknown)
        {
            double p = state.ChanceCurrentLive();
            shells[0] = p >= 1 ? ShellKnowledge.Live : p <= 0 ? ShellKnowledge.Blank : ShellKnowledge.Unknown;
        }
        return shells;
    }

    /// <summary>
    /// The card for the dealer's turn: no move to make, just your chance to win as things stand (from
    /// how the game's dealer plays, see <see cref="DealerPolicy"/>), the shells and the health.
    /// </summary>
    public static Advice ForDealerTurn(GameState state, double winChance, int depth, bool exact)
    {
        state.Normalize();
        return Table(state, depth, exact) with
        {
            Turn = Side.Dealer,
            DealerPlaying = true,
            Options = [new AdviceOption(DealerPlayingHeadline, winChance)],
        };
    }

    /// <summary>Same as the other overload, taking depth and exactness from the solver that produced <paramref name="moves"/>.</summary>
    public static Advice From(GameState state, IReadOnlyList<MoveValue> moves, Solver solver) =>
        From(state, moves, solver.DepthReached, solver.Exact);

    /// <summary>Runs the solver on <paramref name="state"/> and builds the advice in one go.</summary>
    public static Advice Solve(GameState state, int timeBudgetMs = 1500)
    {
        var solver = new Solver();
        // Search the position, then word the result.
        var moves = solver.Analyze(state, timeBudgetMs);
        return From(state, moves, solver);
    }
}
