using BuckshotAdvisor.Core;

namespace BuckshotAdvisor.Tests;

/// <summary>
/// Checks the solver against a deliberately naive search on small positions: every item is its own
/// move (no handsaw/handcuff bundling, no "just smoke" shortcut, no usefulness filter, no memo, no
/// time budget), with the same rules and the same end-of-load score. If the two agree, the solver's
/// shortcuts don't change any answer.
/// </summary>
public class BruteForceTests
{
    private static double Naive(GameState s)
    {
        if (s.PlayerHp <= 0) return 0;
        if (s.DealerHp <= 0) return 1;
        if (s.Remaining == 0) return Solver.Heuristic(s);

        bool maximise = s.Turn == Side.Player;
        double best = maximise ? double.NegativeInfinity : double.PositiveInfinity;
        foreach (var m in AllMoves(s))
        {
            double v = Rules.Apply(s, m).Sum(o => o.P * Naive(o.S));
            best = maximise ? Math.Max(best, v) : Math.Min(best, v);
        }
        return best;
    }

    private static IEnumerable<Move> AllMoves(GameState s)
    {
        yield return new Move(MoveKind.ShootOpponent);
        yield return new Move(MoveKind.ShootSelf);
        var mine = s.ItemsOf(s.Turn);
        var theirs = s.ItemsOf(Rules.Other(s.Turn));
        for (int i = 0; i < GameState.ItemKinds; i++)
        {
            var item = (Item)i;
            if (item == Item.Adrenaline || !CanUse(s, item)) continue;
            if (mine[i] > 0) yield return new Move(MoveKind.UseItem, item);
            if (mine[(int)Item.Adrenaline] > 0 && theirs[i] > 0) yield return new Move(MoveKind.UseItem, Item.Adrenaline, item);
        }
    }

    // Only what the game itself forbids.
    private static bool CanUse(GameState s, Item item) => item switch
    {
        Item.Handsaw => !s.SawActive,
        Item.Handcuffs => !s.IsCuffed(Rules.Other(s.Turn)),
        _ => true,
    };

    public static TheoryData<string> Positions() => new()
    {
        // The first three come from the demo game, where the advisor prefers shooting the dealer
        // with a known blank (56.6%) over shooting yourself (54.6%). The naive search agrees, so it
        // is not a search bug: passing the turn makes the dealer fire into a 2-in-3 live chamber
        // first, and whatever comes out leaves you more certain for your beer and handsaw.
        """{ "live": 2, "blank": 1, "playerHp": 3, "dealerHp": 3, "maxHp": 3, "turn": "Player", "playerItems": { "Beer": 1, "Handsaw": 1 }, "dealerItems": { "Cigarettes": 1, "Inverter": 1 } }""",
        """{ "live": 2, "blank": 1, "playerHp": 3, "dealerHp": 3, "maxHp": 3, "turn": "Dealer", "playerItems": { "Beer": 1, "Handsaw": 1 }, "dealerItems": { "Cigarettes": 1, "Inverter": 1 } }""",
        """{ "live": 2, "blank": 2, "known": ["Blank"], "playerHp": 3, "dealerHp": 3, "maxHp": 3, "playerItems": { "Beer": 1, "Handsaw": 1 }, "dealerItems": { "Cigarettes": 1, "Inverter": 1 } }""",
        """{ "live": 1, "blank": 2, "playerHp": 2, "dealerHp": 2, "maxHp": 4, "playerItems": { "Cigarettes": 1, "Handcuffs": 1, "MagnifyingGlass": 1 }, "dealerItems": { "ExpiredMedicine": 1, "Beer": 1 } }""",
        """{ "live": 2, "blank": 1, "playerHp": 1, "dealerHp": 2, "maxHp": 3, "playerItems": { "Adrenaline": 1, "BurnerPhone": 1 }, "dealerItems": { "Handsaw": 1, "Inverter": 1, "Cigarettes": 1 } }""",
    };

    // The optimised solver gives the same values as a plain, slow search.
    [Theory]
    [MemberData(nameof(Positions))]
    public void SolverMatchesNaiveSearch(string json)
    {
        var s = StateDto.Parse(json);
        var moves = new Solver { Dealer = DealerModel.Perfect }.Analyze(s, timeBudgetMs: 60_000);
        Assert.Equal(Naive(s), moves[0].WinChance, 9);
    }
}
