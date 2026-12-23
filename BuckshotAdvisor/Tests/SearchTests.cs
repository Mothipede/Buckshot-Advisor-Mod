using BuckshotAdvisor.Core;

namespace BuckshotAdvisor.Tests;

/// <summary>The search leaves out what can't matter: it must give the numbers of one that works out everything.</summary>
public class SearchTests
{
    // No inverter or phone: what the dealer finds out by himself then never comes into it.
    private static readonly Item[] Items =
        [Item.MagnifyingGlass, Item.Cigarettes, Item.Beer, Item.Handsaw, Item.Handcuffs, Item.Adrenaline, Item.ExpiredMedicine];

    private static GameState Table(Random r, int shells, int most, bool carry)
    {
        int live = r.Next(1, shells), hp = r.Next(2, 5);
        Item[] Tray() => [.. Enumerable.Range(0, r.Next(most + 1)).Select(_ => Items[r.Next(Items.Length)])];
        Item[] mine = Tray(), his = Tray();
        var s = new GameState
        {
            Live = live, Blank = shells - live, Known = new ShellKnowledge[shells], PlayerHp = r.Next(1, hp + 1), DealerHp = r.Next(1, hp + 1),
            MaxHp = hp, DoubleOrNothing = true, ItemsPerBox = 3, ItemsCarryOver = carry,
        };
        foreach (var i in mine) s.PlayerItems[(int)i]++;
        foreach (var i in his) s.DealerItems[(int)i]++;
        s.LayTrays([.. mine], [.. his]);
        return s.Normalized();
    }

    // The chance to win this round (rank off), or that weighed by what the items left are worth (rank on), trying every move to the end of the load.
    private static double Everything(GameState s, bool rank)
    {
        if (s.PlayerHp <= 0) return 0;
        if (s.DealerHp <= 0) return rank ? KeptItems.Weigh(KeptItems.NextRound(s)) : 1;
        if (s.Remaining == 0) return Solver.Heuristic(s) * (rank ? KeptItems.Weigh(KeptItems.AtLoadEnd(s)) : 1);
        return s.Turn == Side.Player
            ? Solver.LegalMoves(s, forceObvious: !s.ItemsCarryOver).Max(m => Average(s, m, rank))
            : DealerPolicy.Choose(s).Sum(c => c.P * Average(s, c.M, rank));
    }

    private static double Average(GameState s, Move m, bool rank) => Rules.Apply(s, m).Where(o => o.P > 0).Sum(o => o.P * Everything(o.S, rank));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GivesTheSameNumbersAsTryingEverything(bool carry)
    {
        var r = new Random(5);
        for (int n = 0; n < 60; n++)
        {
            var s = Table(r, shells: 3, most: 2, carry);
            foreach (var m in new Solver().Analyze(s.Clone(), 10_000))
            {
                Assert.Equal(Average(s, m.Move, rank: false), m.WinChance, 1e-9);
                if (carry) Assert.Equal(Average(s, m.Move, rank: true), m.Worth!.Value, 1e-9);
            }
        }
    }

    [Fact]
    public void TheWholeLoadAtOnceGivesTheSameAnswer()
    {
        var s = Table(new Random(8), shells: 5, most: 3, carry: true);
        Solver steps = new(), whole = new();
        Assert.Equal(steps.Analyze(s.Clone(), 10_000), whole.AnalyzeWholeLoad(s.Clone(), 10_000));
        Assert.True(whole.Exact);
        whole.Stop();
        var big = Table(new Random(3), shells: 8, most: 8, carry: false);
        whole.AnalyzeWholeLoad(big, 0);
        Assert.False(whole.Exact);
    }
}
