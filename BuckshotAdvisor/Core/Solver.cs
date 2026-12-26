namespace BuckshotAdvisor.Core;

/// <summary>What a <see cref="Move"/> does: a shot at the shooter or the other side, or an item.</summary>
public enum MoveKind { ShootSelf, ShootOpponent, UseItem }

/// <summary>
/// A move by whoever's turn it is. For Adrenaline, Stolen is the item taken from the opponent.
/// Handsaw and Handcuffs only matter at the moment of the shot, so instead of being separate
/// moves they ride along with a shot (WithSaw / WithCuffs). So does a cigarette smoked only so it
/// can't be stolen (WithSmoke, when it can't heal). That gives the same answers with far fewer
/// orderings to search.
/// </summary>
public readonly record struct Move(MoveKind Kind, Item? Item = null, Item? Stolen = null, bool WithSaw = false, bool WithCuffs = false, bool WithSmoke = false)
{
    /// <summary>Nothing rides along with it: no saw, cuffs or spare cigarette.</summary>
    public bool IsPlain => !WithSaw && !WithCuffs && !WithSmoke;

    // Readable text for the move, e.g. "Use Handcuffs, then shoot the opponent".
    public override string ToString()
    {
        // Items that ride along with the shot come first in the text.
        string extras = (WithSmoke ? "Use Cigarettes, then " : "") + (WithCuffs ? "use Handcuffs, then " : "") + (WithSaw ? "use Handsaw, then " : "");
        string main = Kind switch
        {
            MoveKind.ShootSelf => "shoot yourself",
            MoveKind.ShootOpponent => "shoot the opponent",
            _ when Item == Core.Item.Adrenaline => $"Adrenaline: steal {Stolen}",
            _ => $"Use {Item}",
        };
        // Capitalise the first letter.
        string text = extras + main;
        return char.ToUpper(text[0]) + text[1..];
    }
}

/// <summary>
/// A move paired with the player's chance to win the round if it's played.
/// <paramref name="Worth"/> is what the moves are ranked by when that isn't the win chance: see
/// <see cref="GameState.ItemsCarryOver"/>.
/// </summary>
public readonly record struct MoveValue(Move Move, double WinChance, double? Worth = null);

/// <summary>How the solver expects the dealer to play.</summary>
public enum DealerModel
{
    /// <summary>Worst case: the dealer always picks the move that is worst for the player.</summary>
    Perfect,
    /// <summary>The dealer follows <see cref="DealerPolicy"/>: the rules of the game's own dealer, from its scripts.</summary>
    Realistic,
}

/// <summary>
/// Expectimax search over one load of shells.
///
/// Value = chance the PLAYER wins. The player maximises. With <see cref="DealerModel.Perfect"/> the dealer
/// minimises (worst case, playing perfectly on public info); with <see cref="DealerModel.Realistic"/> the
/// dealer's moves are a chance node drawn from <see cref="DealerPolicy"/>. Unknown shells, burner phone and
/// expired medicine are chance nodes.
///
/// Big positions (8 shells, full item trays) are too large to search to the end, so the search is
/// iterative deepening on "shots ahead" within a time budget: it searches 1 shot ahead, then 2, ...
/// and returns the deepest search that finished. A transposition table keyed on the whole state is kept
/// across iterations: results that never reached the horizon are exact and get reused at every depth,
/// so each new iteration mostly costs the newly reachable positions. When the search never hits the
/// horizon the answer is exact for this load. Positions past the horizon, or with an empty gun
/// (the next load isn't searched), are scored by <see cref="Heuristic"/>.
///
/// Known simplification: the perfect dealer is assumed to know what the player knows.
/// </summary>
public sealed class Solver
{
    /// <summary>Cap on stored positions, so a long search can't eat all the memory (about 64 bytes each).</summary>
    private const int MaxEntries = 4_000_000;

    /// <summary>
    /// Where <see cref="AnalyzeWholeLoad"/> gives up. Its table then stays at 128 MB next to the game, and more than nine in
    /// ten of the loads it is needed for fit.
    /// </summary>
    private const int MaxEntriesWholeLoad = 2_000_000;

    // Transposition table: state key -> stored result.
    private readonly PositionTable _table = new();
    // Positions and lists used over and over while searching.
    private readonly SearchPool _pool = new();
    // Time spent on the current Analyze call.
    private System.Diagnostics.Stopwatch _clock = new();
    // How long Analyze may run, in milliseconds.
    private long _budgetMs;
    // Set when some line of play reached the depth limit (so the result isn't exact).
    private bool _hitHorizon;
    // When true the time budget is ignored (the search must finish this depth).
    private bool _mustFinish;
    // For each move of the last finished Analyze: the values of its outcomes, in the order of Rules.Apply.
    private Dictionary<Move, double[]> _outcomes = [];
    // Whether the items left count too (see CountsItemsLeft and Outlook).
    private bool _countItemsLeft;
    // Set from another thread by Stop().
    private volatile bool _stopped;
    // The search stops at this many stored positions.
    private int _maxEntries = int.MaxValue;
    // A big table was let go, but its memory not handed back yet (see Release).
    private bool _toHandBack;

    /// <summary>
    /// What a position is worth to the player: the number that ranks the moves, and the chance to win this round.
    /// They are the same unless the items left count too: then Rank is the chance to win this round, weighed by what
    /// they are worth in the next one (<see cref="KeptItems.Weigh"/>). One search works out both, each with the moves that are best for it.
    /// </summary>
    internal readonly record struct Outlook(double Rank, double Chance)
    {
        /// <summary>As a floor: every position has to be worked out in full.</summary>
        public static readonly Outlook NoFloor = new(double.NegativeInfinity, double.NegativeInfinity);
        /// <summary>No position is worth more than a certain win.</summary>
        public static readonly Outlook SureWin = new(1, 1);
        public static Outlook operator *(double p, Outlook s) => new(p * s.Rank, p * s.Chance);
        public static Outlook operator +(Outlook a, Outlook b) => new(a.Rank + b.Rank, a.Chance + b.Chance);
        public static Outlook operator -(Outlook a, Outlook b) => new(a.Rank - b.Rank, a.Chance - b.Chance);
        public static Outlook Max(Outlook a, Outlook b) => new(Math.Max(a.Rank, b.Rank), Math.Max(a.Chance, b.Chance));
        public static Outlook Min(Outlook a, Outlook b) => new(Math.Min(a.Rank, b.Rank), Math.Min(a.Chance, b.Chance));
        public bool IsWithin(Outlook floor) => Rank <= floor.Rank && Chance <= floor.Chance;

        /// <summary>
        /// This sum with the numbers that rest on a part kept within what was needed of it: those may be too high, so
        /// they are held to the floor. Without that a rounding could pass one off as a real number above it.
        /// </summary>
        public Outlook Held(Outlook floor, Outlook part, Outlook needed) => new(
            part.Rank <= needed.Rank ? Math.Min(Rank, floor.Rank) : Rank,
            part.Chance <= needed.Chance ? Math.Min(Chance, floor.Chance) : Chance);
    }

    /// <summary>Defaults to the game's own dealer AI; <see cref="DealerModel.Perfect"/> is the worst case.</summary>
    public DealerModel Dealer { get; init; } = DealerModel.Realistic;

    // Positions searched so far (for stats and the clock check).
    public int NodesEvaluated { get; private set; }
    /// <summary>How many shots ahead the returned answer looked.</summary>
    public int DepthReached { get; private set; }
    /// <summary>True when the search covered every remaining shell, so the numbers are exact for this load.</summary>
    public bool Exact { get; private set; }

    /// <summary>
    /// Ends a search running on another thread as soon as it next checks the clock. Its answer is
    /// then unfinished (possibly empty), so a stopped search is only for throwing away.
    /// </summary>
    public void Stop() => _stopped = true;
    public bool Stopped => _stopped;

    /// <summary>
    /// Lets go of the stored results once nothing more is asked of this search. The runtime would hold on to a
    /// big search's memory, hundreds of megabytes next to the game, so it is told to hand that back now (about 10 ms).
    /// With <paramref name="handBack"/> off that waits for the next call.
    /// </summary>
    public void Release(bool handBack = true)
    {
        _toHandBack |= _table.IsBig;
        _table.Clear();
        if (!handBack || !_toHandBack) return;
        _toHandBack = false;
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
    }

    /// <summary>
    /// Rates every legal move for the side whose turn it is, best first for that side. With
    /// <paramref name="depth"/> it searches exactly that many shots ahead, however long it takes, and
    /// ignores the budget: the same search, step for step, as an earlier one that reached that depth,
    /// so it gives the same numbers.
    /// </summary>
    public List<MoveValue> Analyze(GameState state, int timeBudgetMs = 1500, int depth = 0) =>
        Rate(state, d => Deepen(state, timeBudgetMs, depth, d));

    /// <summary>
    /// Like <see cref="Analyze"/>, but only an answer for the whole load will do: <see cref="Exact"/> is false when it
    /// isn't found in time or the load is too big.
    /// </summary>
    public List<MoveValue> AnalyzeWholeLoad(GameState state, int timeBudgetMs) =>
        Rate(state, rate =>
        {
            Start(timeBudgetMs);
            _maxEntries = MaxEntriesWholeLoad;
            TryWholeLoad(state.Remaining, timeBudgetMs, rate);
            _maxEntries = int.MaxValue;
        });

    // Rates the moves for the depths that search asks for, and returns the last ones.
    private List<MoveValue> Rate(GameState state, Action<Action<int>> search)
    {
        // Fix up Known and final-round health before searching.
        state.Normalize();
        // Nothing to decide with an empty gun (the reload comes next) or once someone is dead.
        if (state.Remaining == 0 || state.PlayerHp <= 0 || state.DealerHp <= 0)
        {
            DepthReached = 0;
            Exact = true;
            return [];
        }
        _countItemsLeft = Dealer == DealerModel.Realistic && CountsItemsLeft(state);
        List<MoveValue> best = [];
        search(d =>
        {
            var outcomes = new Dictionary<Move, double[]>();
            best = RateMoves(state, d, outcomes);
            _outcomes = outcomes;
        });
        return best;
    }

    // Whether the player's moves are ranked by this round and the next one together.
    private static bool CountsItemsLeft(GameState s) =>
        s is { ItemsCarryOver: true, DoubleOrNothing: true, Turn: Side.Player };

    /// <summary>
    /// The player's win chance as things stand, for a position where the dealer is to move. Unlike
    /// <see cref="Analyze"/> it only follows the moves he would make, not every move he could.
    /// </summary>
    public double Estimate(GameState state, int timeBudgetMs)
    {
        state.Normalize();
        _countItemsLeft = false;
        double value = 0;
        Deepen(state, timeBudgetMs, 0, d => value = Value(state, d, Outlook.NoFloor).Chance);
        return value;
    }

    /// <summary>
    /// Rates the moves of a position that follows from the one <see cref="Analyze"/> just solved to the end
    /// of the load, from the results it still holds. Null when it didn't get that far, or this takes too long.
    /// </summary>
    public List<MoveValue>? AnalyzeNext(GameState next, int timeBudgetMs)
    {
        if (!Exact) return null;
        next.Normalize();
        _clock = System.Diagnostics.Stopwatch.StartNew();
        _budgetMs = timeBudgetMs;
        _mustFinish = false;
        try
        {
            _pool.Reset();
            return RateMoves(next, next.Remaining, []);
        }
        catch (OperationCanceledException)
        {
            return null;
        }
    }

    // Start fresh: new clock, empty table, nothing found yet.
    private void Start(int timeBudgetMs)
    {
        _clock = System.Diagnostics.Stopwatch.StartNew();
        _budgetMs = timeBudgetMs;
        _table.Clear();
        NodesEvaluated = 0;
        DepthReached = 0;
        Exact = false;
    }

    // Runs rate for the whole load. False when the time was too short.
    private bool TryWholeLoad(int shots, int timeBudgetMs, Action<int> rate)
    {
        _mustFinish = false;
        _budgetMs = timeBudgetMs;
        try
        {
            _pool.Reset();
            rate(shots);
        }
        catch (OperationCanceledException)
        {
            return false;
        }
        DepthReached = shots;
        return Exact = true;
    }

    // Runs rate for the whole load, or when that takes too long for 1 shot ahead, then 2, ... until the time
    // is up. With a depth it only does the steps up to that depth (see Analyze).
    private void Deepen(GameState state, int timeBudgetMs, int depth, Action<int> rate)
    {
        Start(timeBudgetMs);

        // Never look deeper than the number of shells left.
        int deepest = depth > 0 ? Math.Min(depth, state.Remaining) : state.Remaining;

        // Nearly every load can be searched to its end in time, and going there at once takes about half as
        // long as working up to it. The few that can't get an eighth of the time for it, no more: a longer try
        // leaves the steps below too little and loses rounds. They start from what it stored.
        if (depth == 0 && deepest > 1)
        {
            if (TryWholeLoad(deepest, timeBudgetMs / 8, rate) || _stopped) return;
            _budgetMs = timeBudgetMs;
        }
        for (int d = 1; d <= Math.Max(1, deepest); d++)
        {
            // Always finish depth 1 so there's an answer, then respect the budget (unless a depth was asked for).
            _mustFinish = d == 1 || depth > 0;
            _hitHorizon = false;
            try
            {
                _pool.Reset();
                rate(d);
                DepthReached = d;
                Exact = !_hitHorizon;
            }
            // Ran out of time mid-depth: keep the last finished answer.
            catch (OperationCanceledException)
            {
                break;
            }
            // Stop when exact, stopped, or out of time.
            if (Exact || _stopped || (depth == 0 && _clock.ElapsedMilliseconds > _budgetMs)) break;
        }
    }

    // Every legal move with its win chance, looking this many shots ahead, best first for the side to move.
    // Notes the value of each move's outcomes in outcomes.
    private List<MoveValue> RateMoves(GameState state, int shots, Dictionary<Move, double[]> outcomes)
    {
        var result = new List<MoveValue>();
        var chances = _countItemsLeft ? new Dictionary<Move, double>() : null;
        // At the root every move gets a number, forced ones too, so the player can see what
        // skipping the advised item would cost. Inside the tree the shortcut keeps search fast.
        foreach (var m in LegalMoves(state, forceObvious: false))
        {
            int next = m.Kind == MoveKind.UseItem ? shots : shots - 1;
            var mark = _pool.Used;
            Rules.Apply(state, m, _pool);
            var values = outcomes[m] = new double[_pool.Outcomes.Count - mark.Outcomes];
            var score = ValueOfOutcomes(mark, next, Outlook.NoFloor, values);
            result.Add(new MoveValue(m, score.Rank));
            chances?.Add(m, score.Chance);
        }
        // The player wants the highest win chance, the dealer the lowest.
        bool maximise = state.Turn == Side.Player;
        result.Sort((a, b) => maximise ? b.WinChance.CompareTo(a.WinChance) : a.WinChance.CompareTo(b.WinChance));
        var best = maximise ? SureWinsFirst(PreferPressOnNearTies(state, result)) : result;
        // Free cigarette goes to the top of the list. Not when items carry over: then the pack is worth keeping.
        if (!_countItemsLeft && SmokingIsFree(state)) SmokeFirst(best);
        // The order goes by both rounds, the win chances stay this round's.
        return chances == null ? best : [.. best.Select(m => new MoveValue(m.Move, chances[m.Move], m.WinChance))];
    }

    // The score of a position that isn't searched any further, if it is one: someone is dead, the gun is empty or the
    // depth limit was reached.
    private bool IsSettled(GameState s, int shotsLeft, out Outlook score)
    {
        if (s.PlayerHp <= 0) score = default;
        else if (s.DealerHp <= 0) score = new Outlook(_countItemsLeft ? KeptItems.Weigh(KeptItems.NextRound(s)) : 1, 1);
        else if (s.Remaining == 0 || shotsLeft == 0)
        {
            if (s.Remaining > 0) _hitHorizon = true;
            double chance = Heuristic(s);
            // If the items carry over, a win still to come is worth what the items left after one usually are.
            score = new Outlook(_countItemsLeft ? chance * KeptItems.Weigh(KeptItems.AtLoadEnd(s)) : chance, chance);
        }
        else
        {
            score = default;
            return false;
        }
        return true;
    }

    /// <summary>
    /// What position s is worth, looking shotsLeft shots ahead. The caller already has <paramref name="floor"/>
    /// from another move, so lower numbers don't have to be worked out: for those anything from the real number up
    /// to the floor may come back.
    /// </summary>
    private Outlook Value(GameState s, int shotsLeft, Outlook floor) =>
        IsSettled(s, shotsLeft, out var score) ? score : Search(s, s.Key(), shotsLeft, floor);

    // Value for a position that isn't settled, with its key.
    private Outlook Search(GameState s, UInt128 key, int shotsLeft, Outlook floor)
    {
        // Reuse a stored result if it looked at least as deep (or was exact).
        if (_table.TryGet(key, out var e) && (e.Exact || e.Depth >= shotsLeft) && e.Serves(floor))
        {
            if (!e.Exact) _hitHorizon = true;
            return e.Score;
        }
        // Every 1024 positions, check whether to stop.
        if ((++NodesEvaluated & 1023) == 0 && (_stopped || _table.Count >= _maxEntries || (!_mustFinish && _clock.ElapsedMilliseconds > _budgetMs)))
            throw new OperationCanceledException();

        // Track horizon hits for this position on its own, then merge back.
        bool outerHit = _hitHorizon;
        _hitHorizon = false;
        Outlook value;
        if (s.Turn == Side.Dealer && Dealer == DealerModel.Realistic)
        {
            var mark = _pool.Used;
            if (FindsOut(s))
            {
                // Double or nothing: first settle what he finds out about the shell by himself.
                if (s.DoubleOrNothing && s.CurrentInverted) Rules.Settle(s, _pool); else Rules.Remember(s, _pool);
                value = ValueOfOutcomes(mark, shotsLeft, floor);
            }
            else value = DealerMove(s, shotsLeft, floor);
        }
        else
        {
            // Player (or perfect dealer): pick the best move for whoever is moving.
            bool maximise = s.Turn == Side.Player;
            value = maximise ? Outlook.NoFloor : new Outlook(double.PositiveInfinity, double.PositiveInfinity);
            // The moves go on top of the pool's list, and come off again once all are tried.
            var moves = _pool.Moves;
            int first = moves.Count;
            AddLegalMoves(s, moves, forceObvious: !_countItemsLeft);
            int end = moves.Count;
            for (int i = first; i < end; i++)
            {
                value = maximise
                    ? Outlook.Max(value, ExpectedValue(s, moves[i], shotsLeft, Outlook.Max(floor, value)))
                    : Outlook.Min(value, ExpectedValue(s, moves[i], shotsLeft, floor));
                // Win chances live in [0, 1]: nothing can beat a certain win (or a certain loss for the dealer).
                // When the items left count, a certain win can still be bettered, and its rank stays under 1.
                if (maximise ? value.Rank >= 1 : value.Rank <= 0) break;
            }
            moves.RemoveRange(first, end - first);
        }
        // This result is exact only if nothing below it hit the horizon.
        bool exact = !_hitHorizon;
        _hitHorizon |= outerHit;

        // Memory cap reached: start the table over.
        if (_table.Count >= MaxEntries) _table.Clear();
        _table.Store(key, value, floor, shotsLeft, exact);
        return value;
    }

    // Whether the game's dealer is about to learn something about the chambered shell that the player doesn't see: he goes
    // by the real shells, so what an inverted one became (he fires or racks it before the player moves, so the player
    // learns nothing early), or whether his phone call told him this one.
    private static bool FindsOut(GameState s) =>
        (s.DoubleOrNothing && s.CurrentInverted) || (s.DealerCall > 0 && !s.DealerThought && !DealerPolicy.KnowsShell(s));

    // The average over the moves the game's dealer would pick.
    private Outlook DealerMove(GameState s, int shotsLeft, Outlook floor)
    {
        var (p, m, other) = DealerPolicy.Next(s);
        if (p == 1) return ExpectedValue(s, m, shotsLeft, floor);
        // The first move doesn't matter if even a certain win after the other one can't lift the two above the floor.
        var rest = (1 - p) * Outlook.SureWin;
        var needed = 1 / p * (floor - rest);
        var first = ExpectedValue(s, m, shotsLeft, needed);
        if (first.IsWithin(needed)) return Outlook.Min(floor, p * first + rest);
        var neededNext = 1 / (1 - p) * (floor - p * first);
        var second = ExpectedValue(s, other, shotsLeft, neededNext);
        return (p * first + (1 - p) * second).Held(floor, first, needed).Held(floor, second, neededNext);
    }

    // Follows the items the game's dealer is sure to use next, as long as each has one possible result. The positions
    // on the way then needn't be stored.
    private GameState AfterSureItems(GameState s, int shotsLeft)
    {
        if (shotsLeft == 0 || Dealer != DealerModel.Realistic) return s;
        while (s.Turn == Side.Dealer && s.PlayerHp > 0 && s.DealerHp > 0 && s.Remaining > 0 && !FindsOut(s))
        {
            var (p, m, _) = DealerPolicy.Next(s);
            if (p < 1 || m.Kind != MoveKind.UseItem) break;
            var outcomes = _pool.Outcomes;
            int at = outcomes.Count;
            Rules.Apply(s, m, _pool);
            bool sure = outcomes.Count == at + 1;
            var next = outcomes[at].S;
            outcomes.RemoveRange(at, outcomes.Count - at);
            if (!sure) break;
            s = next;
        }
        return s;
    }

    /// <summary>
    /// How close two win chances must be to count as a tie when ordering the player's moves. Differences
    /// this small usually come from the rough worth given to items kept past the end of the load
    /// (<see cref="Heuristic"/>), not from anything the search worked out.
    /// </summary>
    public const double TieMargin = 0.003;

    /// <summary>
    /// Among moves within <see cref="TieMargin"/> of the best, puts the ones that press a likely-live
    /// shot first: cuffing first (a blank then doesn't hand the dealer a turn) and sawing (a live then
    /// hits twice). Values are unchanged; only the order is. This follows the usual advice to cash in an
    /// edge now rather than give the dealer turns to use its own items.
    /// </summary>
    public static List<MoveValue> PreferPressOnNearTies(GameState s, List<MoveValue> ranked)
    {
        // Nothing to reorder with fewer than two moves, or on the dealer's turn.
        if (ranked.Count < 2 || s.Turn != Side.Player) return ranked;
        double top = ranked[0].WinChance;
        int n = 0;
        // Count the moves that tie with the best one.
        while (n < ranked.Count && ranked[n].WinChance >= top - TieMargin) n++;
        if (n < 2) return ranked;

        // Pressing only makes sense if the shell is probably live.
        bool likelyLive = s.ChanceCurrentLive() >= 0.5;
        // Higher score = presses harder (cuffs count most, then the saw).
        int Press(Move m) => m.Kind == MoveKind.ShootOpponent && likelyLive
            ? 1 + (m.WithCuffs ? 2 : 0) + (m.WithSaw ? 1 : 0)
            : 0;
        // OrderBy is stable, so equally pressing moves keep their win-chance order.
        var head = ranked.Take(n).OrderByDescending(mv => Press(mv.Move));
        return head.Concat(ranked.Skip(n)).ToList();
    }

    /// <summary>
    /// With a certain win on offer, only certain wins compete for the top: a near tie must not put a
    /// 99.8% cuffed shot above a sawed one that ends it now. Both groups keep their order.
    /// </summary>
    private static List<MoveValue> SureWinsFirst(List<MoveValue> ranked) =>
        ranked.OrderByDescending(m => Odds.IsSureWin(m.WinChance)).ToList();

    /// <summary>
    /// Win chance for a position we don't search further: the end of the load, or past the horizon.
    /// It is the chance to win the following loads, moving first after the reload: a learned score
    /// (<see cref="ReloadNormal"/>, <see cref="ReloadDon"/>). That score knows nothing of the shells still in the gun, so in double or nothing it is
    /// lowered when the dealer is about to use them (<see cref="DealerToMove"/>).
    /// </summary>
    public static double Heuristic(GameState s)
    {
        double score = HeuristicWithRoom(s);
        // The gun is empty, so the box comes next: a tray too full for it loses items.
        return s.DoubleOrNothing && s.Remaining == 0 && s.PlayerHp > 0 && s.DealerHp > 0 ? ReloadDon.WithoutLostItems(s, score) : score;
    }

    // The same as if the next box always fits, for double or nothing. (Round 3's score knows what a full tray costs.)
    private static double HeuristicWithRoom(GameState s)
    {
        double score = Score(s);
        if (s.DoubleOrNothing && s.Remaining > 0 && s.Turn == Side.Dealer)
            return score / (score + (1 - score) * DealerToMove);
        // A saw on the gun survives only when beer racks the last shell: it then doubles the player's
        // first shot of the next load.
        if (!s.SawActive || s.Remaining > 0) return score;
        var spare = s.Clone();
        spare.PlayerItems[(int)Item.Handsaw]++;
        return score + SawOnGun * Math.Max(0, Score(spare) - score);
    }

    /// <summary>
    /// Double or nothing: how many times worse the player's odds are than the end-of-load score says when the
    /// search stops in the middle of a load with the dealer to move. He still has shells to fire and items to
    /// use, which that score leaves out. Chosen by comparing searches cut short with the same ones finished.
    /// </summary>
    private const double DealerToMove = 7.5;

    /// <summary>
    /// Worth of a saw left on the gun, compared with one more saw in hand. Less, because it has to go on the
    /// first shot of the next load. Measured with rounds played to their end.
    /// </summary>
    private const double SawOnGun = 0.7;

    private static double Score(GameState s) =>
        s.DoubleOrNothing ? ReloadDon.Evaluate(s) : ReloadNormal.Evaluate(s);

    /// <summary>
    /// The win chance after each outcome of a move, in the order of <see cref="Rules.Apply(GameState, Move)"/>, as
    /// the last <see cref="Analyze"/> valued them. Null for a move it didn't rate.
    /// </summary>
    public IReadOnlyList<double>? OutcomeValues(Move m) => _outcomes.GetValueOrDefault(m);

    /// <summary>
    /// Values a position with the dealer model, depth and stored results of the last <see cref="Analyze"/>
    /// call, e.g. to explain a move by valuing each of its outcomes. Call it with states reached from the
    /// analysed one; the value is exact when <see cref="Exact"/> was.
    /// </summary>
    public double ValueOf(GameState s) => ValueOf(s, Math.Max(1, DepthReached));

    /// <summary>
    /// Like <see cref="ValueOf(GameState)"/>, <paramref name="shotsLeft"/> shots ahead: one less than
    /// the analysed position's depth for the outcome of a shot, the same for the outcome of an item,
    /// as the search itself valued it.
    /// </summary>
    public double ValueOf(GameState s, int shotsLeft)
    {
        s.Normalize();
        // Save the search flags so valuing doesn't disturb a running search.
        bool saveFinish = _mustFinish, saveHit = _hitHorizon;
        _mustFinish = true;
        try { return Value(s, shotsLeft, Outlook.NoFloor).Chance; }
        finally { _mustFinish = saveFinish; _hitHorizon = saveHit; }
    }

    private Outlook ExpectedValue(GameState s, Move m, int shotsLeft, Outlook floor)
    {
        // Items don't use up a shot; shots move one step closer to the horizon.
        int next = m.Kind == MoveKind.UseItem ? shotsLeft : shotsLeft - 1;
        var mark = _pool.Used;
        Rules.Apply(s, m, _pool);
        return ValueOfOutcomes(mark, next, floor);
    }

    // The value of the outcomes added to the pool since mark, weighted by their chances. Hands them back. Like Value it can
    // stop at the floor. With each, also notes every outcome's own win chance there.
    private Outlook ValueOfOutcomes(SearchPool.Mark mark, int shotsLeft, Outlook floor, double[]? each = null)
    {
        var outcomes = _pool.Outcomes;
        int from = mark.Outcomes, n = outcomes.Count - from;
        if (n == 1 && each == null)
        {
            var only = Value(AfterSureItems(outcomes[from].S, shotsLeft), shotsLeft, floor);
            _pool.Release(mark);
            return only;
        }
        // For each outcome the most it can be worth, and how much it is expected to take off that: -1 once it is known.
        Span<Outlook> top = stackalloc Outlook[n];
        Span<double> loss = stackalloc double[n];
        Span<UInt128> keys = stackalloc UInt128[n];
        Outlook most = default;
        // What is settled or stored already costs nothing, so count that first.
        for (int i = 0; i < n; i++)
        {
            var (p, s) = outcomes[from + i];
            loss[i] = -1;
            if (p <= 0) continue;
            outcomes[from + i] = (p, s = AfterSureItems(s, shotsLeft));
            if (!IsSettled(s, shotsLeft, out top[i]))
            {
                keys[i] = s.Key();
                // Without a stored result the dealer's turn is the likeliest to be bad news.
                double guess = s.Turn == Side.Player ? 0.9 : 0.5;
                top[i] = Outlook.SureWin;
                bool known = false;
                if (_table.TryGet(keys[i], out var e))
                {
                    guess = e.Score.Chance;
                    if (e.Exact || e.Depth >= shotsLeft)
                    {
                        // (Leaning on a number from the horizon makes this result one too.)
                        if (!e.Exact) _hitHorizon = true;
                        top[i] = e.Score;
                        known = e.Serves(Outlook.NoFloor);
                    }
                }
                if (!known) loss[i] = p * Math.Max(0, 1 - guess);
            }
            most += p * top[i];
        }
        bool rankHeld = false, chanceHeld = false;
        Outlook total;
        while (true)
        {
            if (most.IsWithin(floor)) { total = Outlook.Min(floor, most); break; }
            // The outcome that looks worst goes first: it is the quickest to show that the move can't matter.
            int next = 0;
            for (int i = 1; i < n; i++) if (loss[i] > loss[next]) next = i;
            if (n == 0 || loss[next] < 0)
            {
                total = default;
                for (int i = 0; i < n; i++) total += outcomes[from + i].P * top[i];
                // A number that rests on one that may be too high mustn't pass for a real one above the floor by a rounding.
                total = new Outlook(rankHeld ? Math.Min(floor.Rank, total.Rank) : total.Rank,
                    chanceHeld ? Math.Min(floor.Chance, total.Chance) : total.Chance);
                break;
            }
            var (p, s) = outcomes[from + next];
            var needed = 1 / p * (floor - most) + top[next];
            var value = Search(s, keys[next], shotsLeft, needed);
            loss[next] = -1;
            most += p * (value - top[next]);
            top[next] = value;
            rankHeld |= value.Rank <= needed.Rank;
            chanceHeld |= value.Chance <= needed.Chance;
        }
        if (each != null) for (int i = 0; i < n; i++) each[i] = top[i].Chance;
        _pool.Release(mark);
        return total;
    }

    /// <summary>
    /// Below max HP with cigarettes (and no medicine to save them for), smoking first is never worse:
    /// it keeps the turn and the shot is still there after it. Not when either side holds adrenaline:
    /// stealing the other side's cigarettes first (and keeping your own for later) can be better, and
    /// what the other side may steal depends on what you still hold. The search weighs those cases.
    /// </summary>
    private static bool SmokingIsFree(GameState s)
    {
        // The mover's tray and the other side's tray.
        var mine = s.ItemsOf(s.Turn);
        var theirs = s.ItemsOf(Rules.Other(s.Turn));
        return mine[(int)Item.Cigarettes] > 0 && Rules.IsUseful(s, Item.Cigarettes)
               && mine[(int)Item.ExpiredMedicine] == 0
               && mine[(int)Item.Adrenaline] == 0 && theirs[(int)Item.Adrenaline] == 0;
    }

    /// <summary>Puts "use Cigarettes" first when smoking is free; the numbers can only tie it, never beat it.</summary>
    private static void SmokeFirst(List<MoveValue> ranked)
    {
        // Find the cigarette move; nothing to do if it's missing or already first.
        int i = ranked.FindIndex(m => m.Move.Kind == MoveKind.UseItem && m.Move.Item == Item.Cigarettes);
        if (i > 0) Recommender.MoveTo(ranked, i, 0);
    }

    // Whether an item rides along with a shot: both ways, or only without it.
    private static readonly bool[] WithOrWithout = [false, true], WithoutOnly = [false];

    // The shots LegalMoves lists for each choice of riding items, in this order.
    private static readonly Move[] Shots =
    [
        new(MoveKind.ShootOpponent),
        new(MoveKind.ShootOpponent, WithSaw: true),
        new(MoveKind.ShootSelf),
        // Sawing a shot at yourself only spends the saw, which is worth it when the other side
        // could otherwise steal it with adrenaline (denial).
        new(MoveKind.ShootSelf, WithSaw: true),
    ];

    /// <summary>Whether using an item to no effect can pay off because the other side would steal it.</summary>
    private static bool WorthDenying(GameState s, Item item) => item switch
    {
        Item.MagnifyingGlass or Item.Beer => Rules.CanUse(s, item),
        // The dealer only calls with more than two shells left, and one is fired before his turn.
        Item.BurnerPhone => s.Remaining > 3,
        // He leaves medicine alone on his last point, but his cigarettes only hold him off until they are smoked, and
        // smoking lifts him off that point. He has no turn after the last shell.
        Item.ExpiredMedicine => s.Remaining > 1 && (s.DealerHp > 1 || s.DealerItems[(int)Item.Cigarettes] > 0),
        _ => false,
    };

    /// <summary>
    /// The moves worth searching for the side to play. With <paramref name="forceObvious"/> a move that
    /// is never worse than any other (smoking below max HP) is returned alone; without it every move is
    /// listed, for rating the alternatives at the root.
    /// </summary>
    public static List<Move> LegalMoves(GameState s, bool forceObvious = true)
    {
        var moves = new List<Move>();
        AddLegalMoves(s, moves, forceObvious);
        return moves;
    }

    internal static void AddLegalMoves(GameState s, List<Move> moves, bool forceObvious)
    {
        int first = moves.Count;
        // The mover's tray and the other side's tray.
        var mine = s.ItemsOf(s.Turn);
        var theirs = s.ItemsOf(Rules.Other(s.Turn));

        // Cigarettes below max HP are never worse now than later, so just smoke (see SmokingIsFree for the exceptions).
        if (forceObvious && SmokingIsFree(s))
        {
            moves.Add(new Move(MoveKind.UseItem, Item.Cigarettes));
            return;
        }

        // Whether a saw or cuffs could ride along with a shot right now.
        bool canSaw = mine[(int)Item.Handsaw] > 0 && Rules.CanUse(s, Item.Handsaw);
        bool canCuff = mine[(int)Item.Handcuffs] > 0 && Rules.CanUse(s, Item.Handcuffs);
        // A cigarette that can't heal (full HP, or the wire is cut) is still worth smoking with the shot
        // when the other side could steal it with adrenaline, or when it takes the place of an item from the next box.
        bool canSmokeSpare = mine[(int)Item.Cigarettes] > 0 && !Rules.IsUseful(s, Item.Cigarettes)
                             && (theirs[(int)Item.Adrenaline] > 0 || (s.Turn == Side.Player && ReloadNormal.PacksInTheWay(s) > 0));
        // Try every combination of riding items: with/without the spare smoke and the cuffs.
        foreach (bool smoke in canSmokeSpare ? WithOrWithout : WithoutOnly)
        foreach (bool cuff in canCuff ? WithOrWithout : WithoutOnly)
        foreach (var plain in Shots)
        {
            var shot = plain with { WithCuffs = cuff, WithSmoke = smoke };
            // No saw to use: skip the sawed versions.
            if (shot.WithSaw && !canSaw) continue;
            // Sawing yourself only makes sense to keep the saw from being stolen.
            if (shot is { Kind: MoveKind.ShootSelf, WithSaw: true } && theirs[(int)Item.Adrenaline] == 0) continue;
            // MoveFilter drops shots and item uses that some kept move always matches or beats.
            if (!MoveFilter.IsDominated(s, shot)) moves.Add(shot);
        }

        // An item whose effect does nothing now can still be worth using up when the other side holds
        // adrenaline: then it can't be stolen (denial). The search decides whether that beats keeping it.
        // Spare cigarettes (no healing possible) ride along with a shot instead (WithSmoke): smoking
        // them changes nothing until the turn passes, so that gives the same answers with fewer orderings.
        bool theyCanSteal = theirs[(int)Item.Adrenaline] > 0;
        // Go through every item the mover holds.
        for (int i = 0; i < GameState.ItemKinds; i++)
        {
            var item = (Item)i;
            // Adrenaline is handled below; saw and cuffs ride along with shots.
            if (item is Item.Adrenaline or Item.Handsaw or Item.Handcuffs) continue;
            // Rules.IsUseful = the item actually does something now. The second part covers using it up so it can't be stolen.
            if (mine[i] > 0 && (Rules.IsUseful(s, item) || (theyCanSteal && WorthDenying(s, item)))
                && !MoveFilter.IsDominated(s, new Move(MoveKind.UseItem, item)))
                moves.Add(new Move(MoveKind.UseItem, item));
        }
        // With adrenaline, offer stealing each item the other side holds.
        if (mine[(int)Item.Adrenaline] > 0)
        {
            // Every steal at least takes the item off the other side, so any steal the game allows is
            // searched, not only ones whose effect helps right now (e.g. their cigarettes at full HP).
            for (int i = 0; i < GameState.ItemKinds; i++)
            {
                var item = (Item)i;
                // Can't steal adrenaline, and can't steal what they don't have.
                if (item == Item.Adrenaline || theirs[i] == 0) continue;
                // Rules.CanUse = the game allows using it right now, even to no effect.
                if (Rules.CanUse(s, item))
                    moves.Add(new Move(MoveKind.UseItem, Item.Adrenaline, item));
            }
        }
        AddRoomMakers(s, moves, first);
    }

    /// <summary>
    /// Whether the player's tray is too full for the next box. In double or nothing its size is mostly unknown, so
    /// there it takes one item lost on average: 6 on the tray.
    /// </summary>
    private static bool NeedsRoom(GameState s) =>
        s.DoubleOrNothing ? ReloadDon.ItemsInTheWay(s) >= 1 : ReloadNormal.ItemsInTheWay(s) > 0;

    /// <summary>
    /// On the last shell with a tray too full for the next box: the moves that use up an item for nothing but its
    /// place. The new item is often worth more, up to 10 points of win chance on the last health point. Earlier in the
    /// load the item can still do something, so there these moves wait.
    /// </summary>
    private static void AddRoomMakers(GameState s, List<Move> moves, int first)
    {
        if (s.Remaining != 1 || s.Turn != Side.Player || !NeedsRoom(s)) return;
        bool live = s.ChanceCurrentLive() == 1;
        bool saw = s.PlayerItems[(int)Item.Handsaw] > 0 && Rules.CanUse(s, Item.Handsaw);
        if (live && s.DealerHp <= (saw || s.SawActive ? 2 : 1)) return; // this shot wins: there is no next box
        // With the shot, which stays the one a player takes on this shell. A sawn-off blank goes at the dealer, though:
        // nobody points that at himself. On a live the saw is no waste, so it is only listed next to the cuffs.
        if (s.PlayerItems[(int)Item.Handcuffs] > 0 && Rules.CanUse(s, Item.Handcuffs))
        {
            Add(new Move(live ? MoveKind.ShootOpponent : MoveKind.ShootSelf, WithCuffs: true));
            if (saw) Add(new Move(MoveKind.ShootOpponent, WithSaw: true, WithCuffs: true));
        }
        if (saw && !live) Add(new Move(MoveKind.ShootOpponent, WithSaw: true));
        // By themselves. Beer racks the shell, so only a blank, and under a sawn-off barrel it is on the list already.
        foreach (var item in (ReadOnlySpan<Item>)[Item.MagnifyingGlass, Item.Cigarettes, Item.Beer, Item.BurnerPhone])
            if (s.PlayerItems[(int)item] > 0 && (item == Item.Beer ? !live && !s.SawActive : !Rules.IsUseful(s, item)))
                Add(new Move(MoveKind.UseItem, item));

        // Against a dealer with adrenaline some of these are on the list already, so he can't steal the item.
        void Add(Move m)
        {
            if (moves.IndexOf(m, first) < 0) moves.Add(m);
        }
    }

    /// <summary>Whether a move only makes room for the next box (see <see cref="AddRoomMakers"/>).</summary>
    public static bool OnlyMakesRoom(GameState s, Move m)
    {
        var makers = new List<Move>();
        AddRoomMakers(s, makers, 0);
        return makers.Contains(m);
    }
}
