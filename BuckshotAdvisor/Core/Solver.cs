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
    public override string ToString()
    {
        string extras = (WithSmoke ? "Use Cigarettes, then " : "") + (WithCuffs ? "use Handcuffs, then " : "") + (WithSaw ? "use Handsaw, then " : "");
        string main = Kind switch
        {
            MoveKind.ShootSelf => "shoot yourself",
            MoveKind.ShootOpponent => "shoot the opponent",
            _ when Item == Core.Item.Adrenaline => $"Adrenaline: steal {Stolen}",
            _ => $"Use {Item}",
        };
        string text = extras + main;
        return char.ToUpper(text[0]) + text[1..];
    }
}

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
/// horizon the answer is exact for this load. Positions past the horizon, or with an empty gun (the
/// reload with new items isn't modelled yet), are scored by <see cref="Heuristic"/>.
///
/// Known simplification (see README): the perfect dealer is assumed to know what the player knows.
/// </summary>
public sealed class Solver
{
    private readonly record struct Entry(double Value, int Depth, bool Exact);

    /// <summary>Cap on stored positions, so a long search can't eat all the memory (about 40 bytes each).</summary>
    private const int MaxEntries = 4_000_000;

    private readonly Dictionary<UInt128, Entry> _table = new();
    private System.Diagnostics.Stopwatch _clock = new();
    private long _budgetMs;
    private bool _hitHorizon;
    private bool _mustFinish;
    private volatile bool _stopped;

    /// <summary>Defaults to the game's own dealer AI; <see cref="DealerModel.Perfect"/> is the worst case.</summary>
    public DealerModel Dealer { get; init; } = DealerModel.Realistic;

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
        state.Normalize();
        // Nothing to decide with an empty gun (the reload comes next) or once someone is dead.
        if (state.Remaining == 0 || state.PlayerHp <= 0 || state.DealerHp <= 0)
        {
            DepthReached = 0;
            Exact = true;
            return [];
        }
        _clock = System.Diagnostics.Stopwatch.StartNew();
        _budgetMs = timeBudgetMs;
        _table.Clear();
        NodesEvaluated = 0;
        List<MoveValue>? best = null;
        DepthReached = 0;
        Exact = false;

        int deepest = depth > 0 ? Math.Min(depth, state.Remaining) : state.Remaining;
        for (int d = 1; d <= Math.Max(1, deepest); d++)
        {
            // Always finish depth 1 so there's an answer, then respect the budget (unless a depth was asked for).
            _mustFinish = d == 1 || depth > 0;
            _hitHorizon = false;
            try
            {
                var result = new List<MoveValue>();
                // At the root every move gets a number, forced ones too, so the player can see what
                // skipping the advised item would cost. Inside the tree the shortcut keeps search fast.
                foreach (var m in LegalMoves(state, forceObvious: false))
                    result.Add(new MoveValue(m, ExpectedValue(state, m, d)));
                bool maximise = state.Turn == Side.Player;
                result.Sort((a, b) => maximise ? b.WinChance.CompareTo(a.WinChance) : a.WinChance.CompareTo(b.WinChance));
                best = maximise ? PreferPressOnNearTies(state, result) : result;
                if (SmokingIsFree(state)) SmokeFirst(best);
                DepthReached = d;
                Exact = !_hitHorizon;
            }
            catch (OperationCanceledException)
            {
                break;
            }
            if (Exact || _stopped || (depth == 0 && _clock.ElapsedMilliseconds > _budgetMs)) break;
        }
        return best ?? [];
    }

    private double Value(GameState s, int shotsLeft)
    {
        if (s.PlayerHp <= 0) return 0;
        if (s.DealerHp <= 0) return 1;
        if (s.Remaining == 0) return Heuristic(s);
        if (shotsLeft == 0) { _hitHorizon = true; return Heuristic(s); }

        UInt128 key = s.Key();
        if (_table.TryGetValue(key, out var e) && (e.Exact || e.Depth >= shotsLeft))
        {
            if (!e.Exact) _hitHorizon = true;
            return e.Value;
        }
        if ((++NodesEvaluated & 1023) == 0 && (_stopped || (!_mustFinish && _clock.ElapsedMilliseconds > _budgetMs)))
            throw new OperationCanceledException();

        bool outerHit = _hitHorizon;
        _hitHorizon = false;
        double value;
        if (s.Turn == Side.Dealer && Dealer == DealerModel.Realistic)
        {
            value = 0;
            foreach (var (p, m) in DealerPolicy.Choose(s))
                value += p * ExpectedValue(s, m, shotsLeft);
        }
        else
        {
            bool maximise = s.Turn == Side.Player;
            value = maximise ? double.NegativeInfinity : double.PositiveInfinity;
            foreach (var m in LegalMoves(s))
            {
                double v = ExpectedValue(s, m, shotsLeft);
                value = maximise ? Math.Max(value, v) : Math.Min(value, v);
                // Win chances live in [0, 1]: nothing can beat a certain win (or a certain loss for the dealer).
                if (maximise ? value >= 1 : value <= 0) break;
            }
        }
        bool exact = !_hitHorizon;
        _hitHorizon |= outerHit;

        if (_table.Count >= MaxEntries) _table.Clear();
        _table[key] = new Entry(value, shotsLeft, exact);
        return value;
    }

    /// <summary>
    /// How close two win chances must be to count as a tie when ordering the player's moves. Differences
    /// this small usually come from the rough worth given to items kept past the end of the load
    /// (<see cref="ReloadModel"/>), not from anything the search worked out.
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
        if (ranked.Count < 2 || s.Turn != Side.Player) return ranked;
        double top = ranked[0].WinChance;
        int n = 0;
        while (n < ranked.Count && ranked[n].WinChance >= top - TieMargin) n++;
        if (n < 2) return ranked;

        bool likelyLive = s.ChanceCurrentLive() >= 0.5;
        int Press(Move m) => m.Kind == MoveKind.ShootOpponent && likelyLive
            ? 1 + (m.WithCuffs ? 2 : 0) + (m.WithSaw ? 1 : 0)
            : 0;
        // OrderBy is stable, so equally pressing moves keep their win-chance order.
        var head = ranked.Take(n).OrderByDescending(mv => Press(mv.Move));
        return head.Concat(ranked.Skip(n)).ToList();
    }

    /// <summary>
    /// Win chance for a position we don't search further: the end of the load, or past the horizon.
    /// See <see cref="ReloadModel"/>: it scores health as "chance to win the following loads, moving
    /// first after the reload", with held items counted as extra health.
    /// </summary>
    public static double Heuristic(GameState s) => ReloadModel.Evaluate(s);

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
        bool saveFinish = _mustFinish, saveHit = _hitHorizon;
        _mustFinish = true;
        try { return Value(s, shotsLeft); }
        finally { _mustFinish = saveFinish; _hitHorizon = saveHit; }
    }

    private double ExpectedValue(GameState s, Move m, int shotsLeft)
    {
        int next = m.Kind == MoveKind.UseItem ? shotsLeft : shotsLeft - 1;
        double total = 0;
        foreach (var (p, n) in Rules.Apply(s, m))
            if (p > 0) total += p * Value(n, next);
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
        var mine = s.ItemsOf(s.Turn);
        var theirs = s.ItemsOf(Rules.Other(s.Turn));
        return mine[(int)Item.Cigarettes] > 0 && s.HpOf(s.Turn) < s.MaxHp && !s.CannotHeal(s.Turn)
               && mine[(int)Item.ExpiredMedicine] == 0
               && mine[(int)Item.Adrenaline] == 0 && theirs[(int)Item.Adrenaline] == 0;
    }

    /// <summary>Puts "use Cigarettes" first when smoking is free; the numbers can only tie it, never beat it.</summary>
    private static void SmokeFirst(List<MoveValue> ranked)
    {
        int i = ranked.FindIndex(m => m.Move.Kind == MoveKind.UseItem && m.Move.Item == Item.Cigarettes);
        if (i <= 0) return;
        var smoke = ranked[i];
        ranked.RemoveAt(i);
        ranked.Insert(0, smoke);
    }

    /// <summary>
    /// The moves worth searching for the side to play. With <paramref name="forceObvious"/> a move that
    /// is never worse than any other (smoking below max HP) is returned alone; without it every move is
    /// listed, for rating the alternatives at the root.
    /// </summary>
    public static IEnumerable<Move> LegalMoves(GameState s, bool forceObvious = true)
    {
        var mine = s.ItemsOf(s.Turn);
        var theirs = s.ItemsOf(Rules.Other(s.Turn));

        // Cigarettes below max HP are never worse now than later (they could be stolen, and the HP
        // could save you), so just smoke. Exception: holding Expired Medicine, where the order matters.
        if (forceObvious && SmokingIsFree(s))
        {
            yield return new Move(MoveKind.UseItem, Item.Cigarettes);
            yield break;
        }

        bool canSaw = mine[(int)Item.Handsaw] > 0 && !s.SawActive;
        bool canCuff = mine[(int)Item.Handcuffs] > 0 && !s.IsCuffed(Rules.Other(s.Turn)) && !s.CuffsOn;
        // MoveFilter drops shots and item uses that some kept move always matches or beats.
        // A cigarette that can't heal (full HP, or the wire is cut) is still worth smoking with the shot
        // when the other side could steal it with adrenaline.
        bool canSmokeSpare = mine[(int)Item.Cigarettes] > 0 && theirs[(int)Item.Adrenaline] > 0 && !Rules.IsUseful(s, Item.Cigarettes);
        foreach (bool smoke in canSmokeSpare ? new[] { false, true } : [false])
        foreach (bool cuff in canCuff ? new[] { false, true } : [false])
        {
            foreach (var shot in new[]
            {
                new Move(MoveKind.ShootOpponent, WithCuffs: cuff, WithSmoke: smoke),
                new Move(MoveKind.ShootOpponent, WithSaw: true, WithCuffs: cuff, WithSmoke: smoke),
                new Move(MoveKind.ShootSelf, WithCuffs: cuff, WithSmoke: smoke),
                // Sawing a shot at yourself only spends the saw, which is worth it when the other side
                // could otherwise steal it with adrenaline (denial).
                new Move(MoveKind.ShootSelf, WithSaw: true, WithCuffs: cuff, WithSmoke: smoke),
            })
            {
                if (shot.WithSaw && !canSaw) continue;
                if (shot is { Kind: MoveKind.ShootSelf, WithSaw: true } && theirs[(int)Item.Adrenaline] == 0) continue;
                if (!MoveFilter.IsDominated(s, shot)) yield return shot;
            }
        }

        // An item whose effect does nothing now can still be worth using up when the other side holds
        // adrenaline: then it can't be stolen (denial). The search decides whether that beats keeping it.
        // Spare cigarettes (no healing possible) ride along with a shot instead (WithSmoke): smoking
        // them changes nothing until the turn passes, so that gives the same answers with fewer orderings.
        bool theyCanSteal = theirs[(int)Item.Adrenaline] > 0;
        for (int i = 0; i < GameState.ItemKinds; i++)
        {
            var item = (Item)i;
            if (item is Item.Adrenaline or Item.Handsaw or Item.Handcuffs) continue;
            if (mine[i] > 0 && (Rules.IsUseful(s, item) || (theyCanSteal && item is Item.MagnifyingGlass or Item.Beer && Rules.CanUse(s, item)))
                && !MoveFilter.IsDominated(s, new Move(MoveKind.UseItem, item)))
                yield return new Move(MoveKind.UseItem, item);
        }
        if (mine[(int)Item.Adrenaline] > 0)
        {
            // Every steal at least takes the item off the other side, so any steal the game allows is
            // searched, not only ones whose effect helps right now (e.g. their cigarettes at full HP).
            for (int i = 0; i < GameState.ItemKinds; i++)
            {
                var item = (Item)i;
                if (item == Item.Adrenaline || theirs[i] == 0) continue;
                if (Rules.CanUse(s, item))
                    yield return new Move(MoveKind.UseItem, Item.Adrenaline, item);
            }
        }
    }
}
