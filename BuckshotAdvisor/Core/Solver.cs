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

// A move paired with the player's chance to win if it's played.
public readonly record struct MoveValue(Move Move, double WinChance);

/// <summary>How the solver expects the dealer to play.</summary>
public enum DealerModel
{
    /// <summary>Worst case: the dealer always picks the move that is worst for the player.</summary>
    Perfect,
    /// <summary>The dealer follows <see cref="DealerPolicy"/>, an approximation of the game's own dealer AI.</summary>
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
/// Known simplification (see README): the perfect dealer is assumed to know what the player knows.
/// </summary>
public sealed class Solver
{
    /// <summary>Cap on stored positions, so a long search can't eat all the memory (about 64 bytes each).</summary>
    private const int MaxEntries = 4_000_000;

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
    // Set from another thread by Stop().
    private volatile bool _stopped;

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

    /// <summary>
    /// Rates every legal move for the side whose turn it is, best first for that side. With
    /// <paramref name="depth"/> it searches exactly that many shots ahead, however long it takes, and
    /// ignores the budget: the same search, step for step, as an earlier one that reached that depth,
    /// so it gives the same numbers (see <see cref="Explainer"/>).
    /// </summary>
    public List<MoveValue> Analyze(GameState state, int timeBudgetMs = 1500, int depth = 0)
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
        // Start fresh: new clock, empty table, nothing found yet.
        _clock = System.Diagnostics.Stopwatch.StartNew();
        _budgetMs = timeBudgetMs;
        _table.Clear();
        NodesEvaluated = 0;
        List<MoveValue>? best = null;
        DepthReached = 0;
        Exact = false;

        // Never look deeper than the number of shells left.
        int deepest = depth > 0 ? Math.Min(depth, state.Remaining) : state.Remaining;
        for (int d = 1; d <= Math.Max(1, deepest); d++)
        {
            // Always finish depth 1 so there's an answer, then respect the budget (unless a depth was asked for).
            _mustFinish = d == 1 || depth > 0;
            _hitHorizon = false;
            try
            {
                _pool.Reset();
                var result = new List<MoveValue>();
                // At the root every move gets a number, forced ones too, so the player can see what
                // skipping the advised item would cost. Inside the tree the shortcut keeps search fast.
                foreach (var m in LegalMoves(state, forceObvious: false))
                    result.Add(new MoveValue(m, ExpectedValue(state, m, d)));
                // The player wants the highest win chance, the dealer the lowest.
                bool maximise = state.Turn == Side.Player;
                result.Sort((a, b) => maximise ? b.WinChance.CompareTo(a.WinChance) : a.WinChance.CompareTo(b.WinChance));
                best = maximise ? SureWinsFirst(PreferPressOnNearTies(state, result)) : result;
                // Free cigarette goes to the top of the list.
                if (SmokingIsFree(state)) SmokeFirst(best);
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
        return best ?? [];
    }

    // Win chance for the player from position s, looking shotsLeft shots ahead.
    private double Value(GameState s, int shotsLeft)
    {
        // Someone is dead: certain loss or certain win.
        if (s.PlayerHp <= 0) return 0;
        if (s.DealerHp <= 0) return 1;
        // Gun is empty or the depth limit was reached: estimate instead of searching.
        if (s.Remaining == 0) return Heuristic(s);
        if (shotsLeft == 0) { _hitHorizon = true; return Heuristic(s); }

        // Reuse a stored result if it looked at least as deep (or was exact).
        UInt128 key = s.Key();
        if (_table.TryGet(key, out var e) && (e.Exact || e.Depth >= shotsLeft))
        {
            if (!e.Exact) _hitHorizon = true;
            return e.Value;
        }
        // Every 1024 positions, check whether to stop.
        if ((++NodesEvaluated & 1023) == 0 && (_stopped || (!_mustFinish && _clock.ElapsedMilliseconds > _budgetMs)))
            throw new OperationCanceledException();

        // Track horizon hits for this position on its own, then merge back.
        bool outerHit = _hitHorizon;
        _hitHorizon = false;
        double value;
        // Double or nothing: the dealer goes by the real shells, so first settle what an inverted one became.
        // He fires or racks it before the player moves, so the player learns nothing early.
        if (s.RealDealer && s.DoubleOrNothing && s.Turn == Side.Dealer && s.CurrentInverted && Dealer == DealerModel.Realistic)
        {
            var mark = _pool.Used;
            Rules.Settle(s, _pool);
            value = ValueOfOutcomes(mark, shotsLeft);
        }
        else
        // Double or nothing: first settle whether his phone call tells him this shell.
        if (s.RealDealer && s.Turn == Side.Dealer && s.DealerCall > 0 && !s.DealerThought && Dealer == DealerModel.Realistic && !DealerPolicy.KnowsShell(s))
        {
            var mark = _pool.Used;
            Rules.Remember(s, _pool);
            value = ValueOfOutcomes(mark, shotsLeft);
        }
        else
        // Realistic dealer: average over the moves the dealer AI would pick.
        if (s.Turn == Side.Dealer && Dealer == DealerModel.Realistic)
        {
            var (p, m, other) = DealerPolicy.Next(s);
            value = p * ExpectedValue(s, m, shotsLeft);
            if (p < 1) value += (1 - p) * ExpectedValue(s, other, shotsLeft);
        }
        else
        {
            // Player (or perfect dealer): pick the best move for whoever is moving.
            bool maximise = s.Turn == Side.Player;
            value = maximise ? double.NegativeInfinity : double.PositiveInfinity;
            // The moves go on top of the pool's list, and come off again once all are tried.
            var moves = _pool.Moves;
            int first = moves.Count;
            AddLegalMoves(s, moves, forceObvious: true);
            int end = moves.Count;
            for (int i = first; i < end; i++)
            {
                double v = ExpectedValue(s, moves[i], shotsLeft);
                value = maximise ? Math.Max(value, v) : Math.Min(value, v);
                // Win chances live in [0, 1]: nothing can beat a certain win (or a certain loss for the dealer).
                if (maximise ? value >= 1 : value <= 0) break;
            }
            moves.RemoveRange(first, end - first);
        }
        // This result is exact only if nothing below it hit the horizon.
        bool exact = !_hitHorizon;
        _hitHorizon |= outerHit;

        // Memory cap reached: start the table over.
        if (_table.Count >= MaxEntries) _table.Clear();
        _table.Store(key, value, shotsLeft, exact);
        return value;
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
    /// It is the chance to win the following loads, moving first after the reload: a learned score with
    /// <see cref="GameState.RealDealer"/>, else <see cref="ReloadModel"/>, which counts held items as
    /// extra health.
    /// </summary>
    public static double Heuristic(GameState s)
    {
        double score = Score(s);
        // A saw on the gun survives only when beer racks the last shell: it then doubles the player's
        // first shot of the next load.
        if (!s.SawActive || !s.RealDealer || s.Remaining > 0) return score;
        var spare = s.Clone();
        spare.PlayerItems[(int)Item.Handsaw]++;
        return score + SawOnGun * Math.Max(0, Score(spare) - score);
    }

    /// <summary>
    /// Worth of a saw left on the gun, compared with one more saw in hand. Less, because it has to go on the
    /// first shot of the next load. Measured with rounds played to their end.
    /// </summary>
    private const double SawOnGun = 0.7;

    private static double Score(GameState s) =>
        !s.RealDealer ? ReloadModel.Evaluate(s) : s.DoubleOrNothing ? ReloadDon.Evaluate(s) : ReloadNormal.Evaluate(s);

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
        try { return Value(s, shotsLeft); }
        finally { _mustFinish = saveFinish; _hitHorizon = saveHit; }
    }

    private double ExpectedValue(GameState s, Move m, int shotsLeft)
    {
        // Items don't use up a shot; shots move one step closer to the horizon.
        int next = m.Kind == MoveKind.UseItem ? shotsLeft : shotsLeft - 1;
        var mark = _pool.Used;
        Rules.Apply(s, m, _pool);
        return ValueOfOutcomes(mark, next);
    }

    // The value of the outcomes added to the pool since mark, weighted by their chances. Hands them back.
    private double ValueOfOutcomes(SearchPool.Mark mark, int shotsLeft)
    {
        double total = 0;
        for (int i = mark.Outcomes, end = _pool.Outcomes.Count; i < end; i++)
        {
            var (p, n) = _pool.Outcomes[i];
            if (p > 0) total += p * Value(n, shotsLeft);
        }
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
        Item.BurnerPhone => s.RealDealer && s.Remaining > 3,
        // He leaves medicine alone on his last point, but his cigarettes only hold him off until they are smoked, and
        // smoking lifts him off that point. He has no turn after the last shell.
        Item.ExpiredMedicine => s.RealDealer && s.Remaining > 1 && (s.DealerHp > 1 || s.DealerItems[(int)Item.Cigarettes] > 0),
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

    private static void AddLegalMoves(GameState s, List<Move> moves, bool forceObvious)
    {
        // The mover's tray and the other side's tray.
        var mine = s.ItemsOf(s.Turn);
        var theirs = s.ItemsOf(Rules.Other(s.Turn));

        // Cigarettes below max HP are never worse now than later (they could be stolen, and the HP
        // could save you), so just smoke. Exception: holding Expired Medicine, where the order matters.
        if (forceObvious && SmokingIsFree(s))
        {
            moves.Add(new Move(MoveKind.UseItem, Item.Cigarettes));
            return;
        }

        // Whether a saw or cuffs could ride along with a shot right now.
        bool canSaw = mine[(int)Item.Handsaw] > 0 && !s.SawActive;
        bool canCuff = mine[(int)Item.Handcuffs] > 0 && !s.IsCuffed(Rules.Other(s.Turn)) && !s.CuffsOn;
        // MoveFilter drops shots and item uses that some kept move always matches or beats.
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
            // Skip shots that another shot always matches or beats.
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
    }
}
