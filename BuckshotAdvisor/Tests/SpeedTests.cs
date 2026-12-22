using BuckshotAdvisor.Core;
using BuckshotAdvisor.Core.Overlay;

namespace BuckshotAdvisor.Tests;

/// <summary>The short cuts that make the advice quick must not change it.</summary>
public class SpeedTests
{
    private const int Plenty = 60_000;

    // Random tables small enough to search to the end in every way compared here.
    private static IEnumerable<GameState> Tables(int count, int seed, bool weakDealer = false)
    {
        var rng = new Random(seed);
        for (int i = 0; i < count; i++)
        {
            bool don = rng.Next(2) == 0;
            int max = don ? rng.Next(2, 5) : 4, kinds = don ? GameState.ItemKinds : 5;
            var s = new GameState
            {
                Live = rng.Next(1, 4), Blank = rng.Next(0, 3), MaxHp = max, DoubleOrNothing = don,
                PlayerHp = rng.Next(1, max + 1), DealerHp = weakDealer ? 1 : rng.Next(1, max + 1), ItemsPerBox = 2, LoadIndex = 1,
            };
            List<Item> mine = [], his = [];
            for (int k = rng.Next(5); k > 0; k--) mine.Add((Item)rng.Next(kinds));
            for (int k = rng.Next(4); k > 0; k--) his.Add((Item)rng.Next(kinds));
            foreach (var item in mine) s.PlayerItems[(int)item]++;
            foreach (var item in his) s.DealerItems[(int)item]++;
            s.LayTrays(mine, his);
            s.Normalize();
            yield return s;
        }
    }

    // Going straight to the last shell gives the numbers and order of going one shot deeper at a time.
    [Fact]
    public void GoingStraightToTheLastShellChangesNothing()
    {
        foreach (var s in Tables(300, seed: 1))
            Assert.Equal(new Solver().Analyze(s, depth: s.Remaining), new Solver().Analyze(s, Plenty));
    }

    // "Sure or not" agrees with the worst-case search that works out every chance.
    [Fact]
    public void SureWinsAreTheWorstCaseSearchsCertainWins()
    {
        int sure = 0, unsure = 0;
        foreach (var s in Tables(300, seed: 2, weakDealer: true))
        {
            var worst = new Solver { Dealer = DealerModel.Perfect }.Analyze(s, Plenty);
            var expected = worst.Where(m => Odds.IsSureWin(m.WinChance)).Select(m => m.Move).ToHashSet();
            var found = new SureWins().Among(s, worst.Select(m => m.Move).ToHashSet());
            Assert.NotNull(found);
            Assert.True(expected.SetEquals(found));
            sure += expected.Count;
            unsure += worst.Count - expected.Count;
        }
        Assert.True(sure > 100 && unsure > 100);
    }

    // What follows a steal reads the same from the finished search as from a search of its own.
    [Fact]
    public void AStealsFollowUpIsTheSameFromTheFinishedSearch()
    {
        int steals = 0;
        foreach (var s in Tables(400, seed: 3))
        {
            var solver = new Solver();
            foreach (var m in solver.Analyze(s, Plenty).Where(m => m.Move.Stolen != null))
            {
                Assert.Equal(Recommender.FollowUp(s, m.Move), Recommender.FollowUp(s, m.Move, solver));
                steals++;
            }
        }
        Assert.True(steals > 20);
    }

    // The dealer's card shows the value of his turn, as the search inside a load sees it.
    [Fact]
    public void TheDealersCardShowsTheSearchsValue()
    {
        foreach (var s in Tables(300, seed: 4))
        {
            s.Turn = Side.Dealer;
            var solver = new Solver();
            solver.Analyze(s, Plenty);
            Assert.Equal(solver.ValueOf(s), new Solver().Estimate(s, Plenty));
        }
    }

    // Letting go of a search's memory leaves its answers alone.
    [Fact]
    public void ReleasingASearchKeepsItsReasons()
    {
        var s = Tables(1, seed: 5).Single();
        var solver = new Solver();
        var ranked = solver.Analyze(s, Plenty);
        solver.Release();
        Assert.Equal(ranked[0].WinChance, Explainer.ExplainTop(s, ranked, 1, solver)[0].WinChance, 12);
    }
}
