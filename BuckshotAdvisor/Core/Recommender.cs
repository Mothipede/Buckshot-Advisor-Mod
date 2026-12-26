using System.Text.RegularExpressions;

namespace BuckshotAdvisor.Core;

/// <summary>
/// Turns the solver's ranking into the advice a player would actually take. When moves are about
/// equal, looking first (magnifying glass, burner phone) is the better play: acting on what you saw
/// beats acting on odds. So a look within <see cref="LookMargin"/> of the best move is put first and
/// shown as "…, then decide". Without such a look, moves within <see cref="NearTie"/> of the best
/// give way to the one that presses: shooting a dealer on 1 HP, and cuffing the shot when you hold
/// spare cuffs. Before all of that go cigarettes that heal, and on the last point of health
/// medicine that is needed anyway. An item-use advice always keeps the best plain shot among the shown
/// alternatives. Win chances are never changed, only the order.
/// </summary>
public static partial class Recommender
{
    /// <summary>
    /// How close (as a win chance) smoking, a shot at a dealer on 1 HP or a cuffed shot has to be to the
    /// best move to be recommended first.
    /// </summary>
    public const double NearTie = 0.01;

    /// <summary>
    /// The same for a look. Tighter, because looks come up often: at <see cref="NearTie"/> they cost
    /// about half a point of win rate in round 3.
    /// </summary>
    public const double LookMargin = 0.001;

    /// <summary>
    /// How much using up an item only to make room for the next box has to gain. It looks like a waste, so it
    /// isn't advised for next to nothing.
    /// </summary>
    public const double RoomMargin = 0.003;

    /// <summary>
    /// Same moves, reordered for the player: a near-tied look goes first, everything else keeps the
    /// solver's order. The dealer's moves are left alone.
    /// </summary>
    public static List<MoveValue> Rank(GameState state, IReadOnlyList<MoveValue> moves)
    {
        if (!moves.Any(m => m.Worth != null)) return RankByChance(state, moves);
        // Items that carry over: the same rules, going by what a move is worth over both rounds.
        var given = moves.ToDictionary(m => m.Move);
        return [.. RankByChance(state, [.. moves.Select(m => new MoveValue(m.Move, m.Worth ?? m.WinChance))]).Select(m => given[m.Move])];
    }

    private static List<MoveValue> RankByChance(GameState state, IReadOnlyList<MoveValue> moves)
    {
        // Work on a copy of the list; the dealer's moves and single moves need no reordering.
        var ranked = moves.ToList();
        if (state.Turn != Side.Player || ranked.Count < 2) return ranked;

        // The best win chance on offer.
        double best = ranked.Max(m => m.WinChance);
        // A normalised copy, so the live chance is right.
        var normal = state.Normalized();
        double chance = normal.ChanceCurrentLive();

        // A certain win: take the line that ends it soonest. Every 100% line wins on paper, but the
        // shortest leaves the least to go wrong on the way (a miscount, a misclick).
        // A look that keeps the win certain goes first all the same: acting on a seen shell beats a
        // line that only wins on paper. On a known blank the sure line is to shoot yourself.
        if (Odds.IsSureWin(best))
        {
            // Sure wins that stay sure even if the dealer plays perfectly go ahead of ones that only
            // win against the dealer we expect; the rules below then choose among them.
            var sturdy = SturdySureWins(normal, ranked);
            if (sturdy != null)
                ranked = ranked.OrderBy(m => sturdy.Contains(m.Move) ? 0 : 1).ToList();
            bool Sturdy(Move m) => sturdy == null || sturdy.Contains(m);
            // Look for a magnifier or phone move that still wins for sure and would teach something.
            int look = ranked.FindIndex(m => Odds.IsSureWin(m.WinChance) && m.Move is { Kind: MoveKind.UseItem, Item: Item.MagnifyingGlass or Item.BurnerPhone }
                                             && Rules.IsUseful(normal, m.Move.Item.Value) && Sturdy(m.Move));
            if (look >= 0) MoveTo(ranked, look, 0);
            else if (FastestSureKill(normal, ranked) is int kill and >= 0) MoveTo(ranked, kill, 0);
            // Known blank: shoot yourself rather than the dealer.
            if (chance == 0 && ranked[0].Move.Kind == MoveKind.ShootOpponent)
            {
                int self = ranked.FindIndex(m => m.Move.Kind == MoveKind.ShootSelf && m.Move.IsPlain);
                if (self > 0 && Odds.IsSureWin(ranked[self].WinChance) && Sturdy(ranked[self].Move)) MoveTo(ranked, self, 0);
            }
            return WithBestShotShown(SmokeFirst(normal, ranked, best));
        }

        // Making room for the next box goes behind the best move that does something, unless it gains enough.
        if (Solver.OnlyMakesRoom(normal, ranked[0].Move))
        {
            int usual = ranked.FindIndex(m => !Solver.OnlyMakesRoom(normal, m.Move));
            if (usual > 0 && ranked[usual].WinChance > best - RoomMargin) MoveTo(ranked, usual, 0);
        }

        // Otherwise, a look within LookMargin of the best goes first.
        bool looked = false, cuffed = false;
        foreach (var item in new[] { Item.MagnifyingGlass, Item.BurnerPhone })
        {
            // Only recommend looking when there is something to learn.
            int i = ranked.FindIndex(m => m.Move.Kind == MoveKind.UseItem && m.Move.Item == item);
            if (i < 0 || ranked[i].WinChance < best - LookMargin || !Rules.IsUseful(normal, item)) continue;
            MoveTo(ranked, i, 0);
            looked = true;
            break;
        }

        if (!looked)
        {
            // Near ties the numbers can't separate (they lean on the rough item worths at the reload),
            // so take the move that cashes in now:
            // 1. A dealer on 1 HP dies to any live at him, ending the match before his items come out.
            //    (Not over an item use: that keeps the turn, so the shot is still there right after.)
            if (normal.DealerHp == 1 && chance > 0 && ranked[0].Move.Kind is not (MoveKind.ShootOpponent or MoveKind.UseItem))
                PromoteNearTie(ranked, best, m => m.Kind == MoveKind.ShootOpponent);
            // 2. With 2+ cuffs in hand one costs little, and skipping the dealer's turn denies him his
            //    items; so cuff the advised shot.
            //    Not on a known blank that is worth as much shot at yourself: that keeps the turn and the cuffs.
            var top = ranked[0].Move;
            bool blankAtSelf = chance == 0 && ranked.Any(m => m.Move == new Move(MoveKind.ShootSelf) && m.WinChance >= best - Odds.Sure);
            //    Nor on the last shell, where there is no turn left to skip.
            if (!blankAtSelf && normal.Remaining > 1 && normal.PlayerItems[(int)Item.Handcuffs] >= 2 && top.Kind != MoveKind.UseItem && !top.WithCuffs)
                cuffed = PromoteNearTie(ranked, best, m => m.Kind == top.Kind && m.WithSaw == top.WithSaw && m.WithSmoke == top.WithSmoke && m.WithCuffs);
        }

        // A shell you know the type of: when the solver scores shooting yourself and the dealer the
        // same (it happens when that shot ends the load), take the shot a player would: yourself on a
        // blank (you keep the turn), the dealer on a live round.
        // (Not when spare cuffs were just put on the shot: that is the same shot, cuffed.)
        if (!cuffed && chance is 0 or 1 && ranked[0].Move.Kind is MoveKind.ShootSelf or MoveKind.ShootOpponent)
        {
            // The shot a player would take on this known shell.
            var natural = chance == 0 ? MoveKind.ShootSelf : MoveKind.ShootOpponent;
            int j = ranked.FindIndex(m => m.Move.Kind == natural && m.Move.IsPlain);
            if (j > 0 && ranked[j].WinChance >= ranked[0].WinChance - Odds.Sure) MoveTo(ranked, j, 0);
        }

        return WithBestShotShown(SmokeFirst(normal, MedicineFirst(normal, ranked, best), best));
    }

    /// <summary>
    /// Cigarettes go first whenever they heal and cost at most a near tie: the point of health is
    /// banked before anything can go wrong, and smoking never gives anything away.
    /// </summary>
    private static List<MoveValue> SmokeFirst(GameState s, List<MoveValue> ranked, double best)
    {
        // Full health (or a cut wire): smoking can't heal, so leave the order alone.
        if (!Rules.IsUseful(s, Item.Cigarettes)) return ranked;
        int cig = ranked.FindIndex(m => m.Move.Kind == MoveKind.UseItem && m.Move.Item == Item.Cigarettes);
        if (cig > 0 && ranked[cig].WinChance >= best - NearTie) MoveTo(ranked, cig, 0);
        return ranked;
    }

    /// <summary>
    /// On the last point of health, expired medicine goes before anything but cigarettes when no move is worth
    /// more: the plan then comes to it anyway, and if the gamble kills, no time went into the moves before it.
    /// When a look or a racked shell can still save the player the gamble, that is worth more and stays first.
    /// With more health it can't kill, and an equal score doesn't mean it is needed, so the order is left alone.
    /// </summary>
    private static List<MoveValue> MedicineFirst(GameState s, List<MoveValue> ranked, double best)
    {
        // Can't kill, can't heal, or lost whatever the player does.
        if (s.PlayerHp != 1 || !Rules.IsUseful(s, Item.ExpiredMedicine) || Odds.IsSureLoss(best)) return ranked;
        // The player's own, or the dealer's through adrenaline.
        int medicine = ranked.FindIndex(m => m.WinChance >= best - Odds.Sure
            && m.Move.Kind == MoveKind.UseItem && (m.Move.Stolen ?? m.Move.Item) == Item.ExpiredMedicine);
        if (medicine > 0) MoveTo(ranked, medicine, 0);
        return ranked;
    }

    /// <summary>
    /// When the advice is to use an item, also show what simply shooting would give, so the player
    /// sees what skipping the item costs: the best shot moves up into the shown alternatives.
    /// </summary>
    private static List<MoveValue> WithBestShotShown(List<MoveValue> ranked)
    {
        if (ranked[0].Move.Kind == MoveKind.UseItem)
        {
            // Find the best plain shot and pull it up into the shown rows.
            int shot = ranked.FindIndex(m => m.Move.Kind != MoveKind.UseItem);
            if (shot > BestShotSlot) MoveTo(ranked, shot, BestShotSlot);
        }
        return ranked;
    }

    /// <summary>
    /// Of the moves that win for sure against the expected dealer (<see cref="DealerModel.Realistic"/>), the
    /// ones that still win for sure against a dealer who plays perfectly (<see cref="DealerModel.Perfect"/>).
    /// "Shoot him and let him play" can be 100% because the game's dealer wouldn't find his best combo,
    /// while "take his cuffs, then shoot" wins whatever he does. Null when fewer than two moves are sure,
    /// when every sure move is sturdy or none is (nothing to choose), or when the worst-case search is
    /// too big to finish.
    /// </summary>
    private static HashSet<Move>? SturdySureWins(GameState s, List<MoveValue> ranked)
    {
        var sure = ranked.Where(m => Odds.IsSureWin(m.WinChance)).Select(m => m.Move).ToHashSet();
        if (sure.Count < 2) return null;
        // Only trust a worst case searched to the end of the load.
        if (new SureWins().Among(s, sure) is not { } sturdy) return null;
        return sturdy.Count > 0 && sturdy.Count < sure.Count ? sturdy : null;
    }

    /// <summary>Most of the player's own moves in a row searched for a sure kill.</summary>
    private const int MaxKillSteps = 4;

    /// <summary>
    /// Index of the certain-win move that kills the dealer in the fewest of the player's own moves,
    /// without handing over the turn, whatever the shells turn out to be; -1 if none does. Among kills
    /// of that length, the one with the fewest slow moves goes first: a shot means picking the gun up
    /// and setting it down, so "invert, shoot him" beats "shoot yourself on the blank, shoot him". An
    /// adrenaline steal (two items in a row) counts as slow too. Further ties keep the ranked order.
    /// </summary>
    private static int FastestSureKill(GameState s, List<MoveValue> ranked)
    {
        int budget = 20_000; // positions; the search is a tie-break, never worth a slow answer
        // Try 1 move, then 2, ... so the shortest kill wins.
        for (int steps = 1; steps <= MaxKillSteps; steps++)
            for (int i = 0; i < ranked.Count && Odds.IsSureWin(ranked[i].WinChance); i++)
                if (KillsWithin(s, ranked[i].Move, steps, steps, ref budget))
                    return FewestSlowMoves(s, ranked, steps, i);
        return -1;
    }

    /// <summary>
    /// True when the top move is beer or an inverter on a known blank and the other of the two is a sure
    /// kill just as quick (same number of moves, same number of shots): racking the blank out and turning
    /// it live then come to the same, so the advice names both.
    /// </summary>
    public static bool BeerOrInverterTie(GameState state, IReadOnlyList<MoveValue> ranked)
    {
        var s = state.Normalized();
        if (s.Turn != Side.Player || s.ChanceCurrentLive() != 0 || ranked.Count < 2 || !Odds.IsSureWin(ranked[0].WinChance)) return false;
        var beer = new Move(MoveKind.UseItem, Item.Beer);
        var inverter = new Move(MoveKind.UseItem, Item.Inverter);
        var top = ranked[0].Move;
        if (top != beer && top != inverter) return false;
        // The solver leaves beer out on a known blank (shooting yourself does the same), so check the
        // player holds the other item and can use it rather than looking for it in the list.
        var other = top == beer ? inverter : beer;
        if (s.PlayerItems[(int)other.Item!.Value] == 0 || !Rules.CanUse(s, other.Item.Value)) return false;
        int budget = 20_000;
        // The quickest kill the top move starts, then whether the other one matches it.
        for (int steps = 1; steps <= MaxKillSteps; steps++)
            for (int slow = 0; slow <= steps; slow++)
                if (KillsWithin(s, top, steps, slow, ref budget))
                    return KillsWithin(s, other, steps, slow, ref budget);
        return false;
    }

    /// <summary>
    /// Among the sure kills in <paramref name="steps"/> moves, the first (in ranked order) that needs the
    /// fewest slow moves (see <see cref="IsSlow"/>). <paramref name="found"/> is a kill already known to
    /// take that many moves; it stands when nothing needs fewer slow ones (or the search runs out of budget).
    /// </summary>
    private static int FewestSlowMoves(GameState s, List<MoveValue> ranked, int steps, int found)
    {
        int budget = 20_000;
        // The kill already found has at most `steps` slow moves; try every lower count first.
        for (int slow = 1; slow < steps; slow++)
            for (int i = 0; i < ranked.Count && Odds.IsSureWin(ranked[i].WinChance); i++)
                if (KillsWithin(s, ranked[i].Move, steps, slow, ref budget)) return i;
        return found;
    }

    /// <summary>A move that takes long to play: any shot (the gun is picked up and set down), or an adrenaline steal.</summary>
    private static bool IsSlow(Move m) => m.Kind != MoveKind.UseItem || m.Item == Item.Adrenaline;

    /// <summary>
    /// True when <paramref name="move"/> and at most steps - 1 more of the player's moves surely kill the
    /// dealer, with at most <paramref name="slow"/> slow moves (see <see cref="IsSlow"/>) on the way.
    /// </summary>
    private static bool KillsWithin(GameState s, Move move, int steps, int slow, ref int budget)
    {
        // Stop searching once the budget is spent.
        if (--budget < 0) return false;
        // Out of slow moves for this line.
        if (IsSlow(move) && --slow < 0) return false;
        foreach (var (p, n) in Rules.Apply(s, move))
        {
            // Outcomes where the dealer is already dead are fine.
            if (p <= 0 || n.DealerHp <= 0) continue;
            // Out of steps, or the turn/load/player ended: not a sure kill.
            if (steps <= 1 || n.PlayerHp <= 0 || n.Turn != Side.Player || n.Remaining == 0) return false;
            // Every outcome needs some follow-up move that still kills.
            bool found = false;
            foreach (var next in Solver.LegalMoves(n))
                if (KillsWithin(n, next, steps - 1, slow, ref budget)) { found = true; break; }
            if (!found) return false;
        }
        return true;
    }

    /// <summary>The lowest runner-up slot the best plain shot is pulled up to, so it is among the first alternatives listed.</summary>
    public const int BestShotSlot = 2;

    /// <summary>
    /// Moves the best move matching <paramref name="wanted"/> to the front if it is within
    /// <see cref="NearTie"/> of <paramref name="best"/>.
    /// </summary>
    private static bool PromoteNearTie(List<MoveValue> ranked, double best, Func<Move, bool> wanted)
    {
        // Find the first move that matches.
        int i = ranked.FindIndex(m => wanted(m.Move));
        // Not found, already first, or too far behind: leave it.
        if (i <= 0 || ranked[i].WinChance < best - NearTie) return false;
        MoveTo(ranked, i, 0);
        return true;
    }

    // Moves one entry from one position to another.
    internal static void MoveTo(List<MoveValue> ranked, int from, int to)
    {
        var m = ranked[from];
        ranked.RemoveAt(from);
        ranked.Insert(to, m);
    }

    /// <summary>
    /// The move as the player reads it, e.g. "Use Magnifying Glass, then decide". For the dealer's
    /// moves (<paramref name="turn"/> = Dealer) the "then decide" is left off.
    /// </summary>
    public static string Describe(Move move, Side turn = Side.Player)
    {
        // Looks read "then decide", since the next move depends on what's seen.
        if (turn == Side.Player && move.Kind == MoveKind.UseItem && move.Item is Item.MagnifyingGlass or Item.BurnerPhone)
            return $"Use {Name(move.Item.Value)}, then decide";
        // Put spaces into CamelCase names and say who "the opponent" is.
        var text = CamelGap().Replace(move.ToString(), " ");
        return text.Replace("the opponent", turn == Side.Player ? "the dealer" : "you");
    }

    /// <summary>
    /// The move as the player reads it in this position: as <see cref="Describe(Move, Side)"/>, but
    /// without "then decide" on a look that has nothing to show.
    /// </summary>
    public static string Describe(GameState s, Move move) =>
        s.Turn == Side.Player && move is { Kind: MoveKind.UseItem, Item: { } item } && NothingToSee(s, item)
            ? $"Use {Name(item)}"
            : Describe(move, s.Turn);

    /// <summary>
    /// A magnifying glass or burner phone when the shells it could show are already known: only used
    /// so the dealer can't have it.
    /// </summary>
    private static bool NothingToSee(GameState s, Item item) =>
        item is Item.MagnifyingGlass or Item.BurnerPhone && !Rules.IsUseful(s, item);

    /// <summary>
    /// What follows an adrenaline steal, since the stolen item is used at once: ", then shoot the
    /// dealer" when the steal's result is certain (the best move after it), ", then decide" when it
    /// depends on what is seen or racked. Empty for every other move. <paramref name="solver"/> is the one
    /// that just analysed <paramref name="s"/>, if there is one: it usually knows the answer already.
    /// </summary>
    public static string FollowUp(GameState s, Move move, Solver? solver = null)
    {
        // Only for the player's adrenaline steals.
        if (s.Turn != Side.Player || move is not { Kind: MoveKind.UseItem, Item: Item.Adrenaline, Stolen: not null }) return "";
        var outcomes = Rules.Apply(s, move);
        // More than one outcome: the next move depends on what happens. A stolen phone lists one for each
        // shell it could name, which are all the same when those are already known.
        if (outcomes.Count != 1 && !NothingToSee(s, move.Stolen.Value)) return ", then decide";
        var next = outcomes[0].S;
        if (next.Turn != Side.Player || next.Remaining == 0 || next.PlayerHp <= 0 || next.DealerHp <= 0) return "";
        // Quick search for the best move after the steal.
        const int BudgetMs = 200;
        var ranked = Rank(next, solver?.AnalyzeNext(next, BudgetMs) ?? new Solver().Analyze(next, BudgetMs));
        if (ranked.Count == 0) return "";
        string then = Describe(next, ranked[0].Move);
        // Lowercase the first letter so it reads as one sentence.
        return ", then " + char.ToLowerInvariant(then[0]) + then[1..];
    }

    /// <summary>An item's name with spaces: "Magnifying Glass", "Expired Medicine".</summary>
    public static string Name(Item item) => CamelGap().Replace(item.ToString(), " ");

    // Matches the point between a lowercase and an uppercase letter.
    [GeneratedRegex("(?<=[a-z])(?=[A-Z])")]
    private static partial Regex CamelGap();
}
