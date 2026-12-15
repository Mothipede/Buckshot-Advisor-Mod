namespace BuckshotAdvisor.Core;

public enum MoveKind { ShootSelf, ShootOpponent, UseItem }

/// <summary>
/// A move by whoever's turn it is. For Adrenaline, Stolen is the item taken from the opponent.
/// Handsaw and Handcuffs only matter at the moment of the shot, so instead of being separate
/// moves they ride along with a shot (WithSaw / WithCuffs). That gives the same answers with
/// far fewer orderings to search.
/// </summary>
public readonly record struct Move(MoveKind Kind, Item? Item = null, Item? Stolen = null, bool WithSaw = false, bool WithCuffs = false)
{
    public override string ToString()
    {
        string extras = (WithCuffs ? "Use Handcuffs, then " : "") + (WithSaw ? "use Handsaw, then " : "");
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

/// <summary>
/// Expectimax search over one load of shells.
///
/// Value = chance the PLAYER wins. The player maximises, the dealer minimises (a worst-case dealer
/// that plays perfectly on public info), and unknown shells / burner phone / expired medicine are
/// chance nodes.
///
/// Big positions (8 shells, full item trays) are too large to search to the end, so the search is
/// iterative deepening on "shots ahead" within a time budget: it searches 1 shot ahead, then 2, ...
/// and returns the deepest search that finished. When every remaining shell fits in the horizon the
/// answer is exact for this load. Positions past the horizon, or with an empty gun (the reload with
/// new items isn't modelled yet), are scored by <see cref="Heuristic"/>.
///
/// Known simplifications (see README): the dealer is assumed to know what the player knows; the
/// final-round "no healing" rule and the cuffs cooldown are not modelled.
/// </summary>
public sealed class Solver
{
    private readonly Dictionary<UInt128, double> _memo = new();
    private System.Diagnostics.Stopwatch _clock = new();
    private long _budgetMs;

    public int NodesEvaluated { get; private set; }
    /// <summary>How many shots ahead the returned answer looked.</summary>
    public int DepthReached { get; private set; }
    /// <summary>True when the search covered every remaining shell, so the numbers are exact for this load.</summary>
    public bool Exact { get; private set; }

    /// <summary>Rates every legal move for the side whose turn it is, best first for that side.</summary>
    public List<MoveValue> Analyze(GameState state, int timeBudgetMs = 1500)
    {
        state.Normalize();
        _clock = System.Diagnostics.Stopwatch.StartNew();
        _budgetMs = timeBudgetMs;
        NodesEvaluated = 0;
        List<MoveValue>? best = null;
        DepthReached = 0;
        Exact = false;

        for (int depth = 1; depth <= Math.Max(1, state.Remaining); depth++)
        {
            _memo.Clear();
            try
            {
                var result = new List<MoveValue>();
                foreach (var m in LegalMoves(state))
                    result.Add(new MoveValue(m, ExpectedValue(state, m, depth)));
                bool maximise = state.Turn == Side.Player;
                result.Sort((a, b) => maximise ? b.WinChance.CompareTo(a.WinChance) : a.WinChance.CompareTo(b.WinChance));
                best = result;
                DepthReached = depth;
                Exact = depth >= state.Remaining;
            }
            catch (OperationCanceledException)
            {
                break;
            }
            // Always finish depth 1 so there's an answer, then respect the budget.
            if (_clock.ElapsedMilliseconds > _budgetMs) break;
        }
        return best!;
    }

    private double Value(GameState s, int shotsLeft)
    {
        if (s.PlayerHp <= 0) return 0;
        if (s.DealerHp <= 0) return 1;
        if (s.Remaining == 0 || shotsLeft == 0) return Heuristic(s);

        UInt128 key = (s.Key() << 4) | (UInt128)(uint)shotsLeft;
        if (_memo.TryGetValue(key, out var cached)) return cached;
        if (DepthReached > 0 && (++NodesEvaluated & 1023) == 0 && _clock.ElapsedMilliseconds > _budgetMs)
            throw new OperationCanceledException();
        if (DepthReached == 0) NodesEvaluated++;

        bool maximise = s.Turn == Side.Player;
        double best = maximise ? double.NegativeInfinity : double.PositiveInfinity;
        foreach (var m in LegalMoves(s))
        {
            double v = ExpectedValue(s, m, shotsLeft);
            best = maximise ? Math.Max(best, v) : Math.Min(best, v);
        }
        _memo[key] = best;
        return best;
    }

    /// <summary>
    /// Rough win chance for a position we don't search further: mostly health, with a little
    /// credit for items still in hand. The magnifying glass and burner phone get no credit: their
    /// worth is what they show, and using one never moves the search closer to this cutoff (only
    /// shots do), so crediting them here made keeping one look better than using it when it matters.
    /// </summary>
    public static double Heuristic(GameState s)
    {
        double p = Strength(s.PlayerHp, s.PlayerItems);
        double d = Strength(s.DealerHp, s.DealerItems);
        return p / (p + d);

        static double Strength(int hp, int[] items)
        {
            const double itemWeight = 0.15;
            int carried = items.Sum() - items[(int)Item.MagnifyingGlass] - items[(int)Item.BurnerPhone];
            return hp + itemWeight * carried;
        }
    }

    private double ExpectedValue(GameState s, Move m, int shotsLeft)
    {
        int next = m.Kind == MoveKind.UseItem ? shotsLeft : shotsLeft - 1;
        double total = 0;
        foreach (var (p, n) in Rules.Apply(s, m))
            if (p > 0) total += p * Value(n, next);
        return total;
    }

    public static IEnumerable<Move> LegalMoves(GameState s)
    {
        var mine = s.ItemsOf(s.Turn);
        var theirs = s.ItemsOf(Rules.Other(s.Turn));

        // Cigarettes below max HP are never worse now than later (they could be stolen, and the HP
        // could save you), so just smoke. Exception: holding Expired Medicine, where the order matters.
        if (mine[(int)Item.Cigarettes] > 0 && s.HpOf(s.Turn) < s.MaxHp && mine[(int)Item.ExpiredMedicine] == 0)
        {
            yield return new Move(MoveKind.UseItem, Item.Cigarettes);
            yield break;
        }

        bool canSaw = mine[(int)Item.Handsaw] > 0 && !s.SawActive;
        bool canCuff = mine[(int)Item.Handcuffs] > 0 && !s.IsCuffed(Rules.Other(s.Turn));
        foreach (bool cuff in canCuff ? new[] { false, true } : [false])
        {
            yield return new Move(MoveKind.ShootOpponent, WithCuffs: cuff);
            if (canSaw) yield return new Move(MoveKind.ShootOpponent, WithSaw: true, WithCuffs: cuff);
            yield return new Move(MoveKind.ShootSelf, WithCuffs: cuff);
        }

        for (int i = 0; i < GameState.ItemKinds; i++)
        {
            var item = (Item)i;
            if (item is Item.Adrenaline or Item.Handsaw or Item.Handcuffs) continue;
            if (mine[i] > 0 && Rules.IsUseful(s, item))
                yield return new Move(MoveKind.UseItem, item);
        }
        if (mine[(int)Item.Adrenaline] > 0)
        {
            for (int i = 0; i < GameState.ItemKinds; i++)
            {
                var item = (Item)i;
                if (item == Item.Adrenaline || theirs[i] == 0) continue;
                if (Rules.IsUseful(s, item))
                    yield return new Move(MoveKind.UseItem, Item.Adrenaline, item);
            }
        }
    }
}
