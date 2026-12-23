using System.Text.Json;
using BuckshotAdvisor.Core;
using BuckshotAdvisor.Core.Bridge;

namespace BuckshotAdvisor.Tests;

/// <summary>
/// The third round of a double or nothing run: the items left on the table are still there when the player
/// doubles again, so the advice counts them (<see cref="GameState.ItemsCarryOver"/>).
/// </summary>
public class ItemsCarryOverTests
{
    private static GameState Table(Item[] mine, Item[] his, int live, int blank, params ShellKnowledge[] known)
    {
        var s = new GameState
        {
            Live = live, Blank = blank, Known = [.. known, .. new ShellKnowledge[live + blank - known.Length]],
            PlayerHp = 3, DealerHp = 1, MaxHp = 4, DoubleOrNothing = true, ItemsPerBox = 3, ItemsCarryOver = true,
        };
        foreach (var i in mine) s.PlayerItems[(int)i]++;
        foreach (var i in his) s.DealerItems[(int)i]++;
        s.LayTrays([.. mine], [.. his]);
        return s;
    }

    private static Move Advised(GameState s) => Recommender.Rank(s, new Solver().Analyze(s.Clone(), 5000))[0].Move;

    // A known blank, then a known live, against a dealer on his last point: two ways to win for sure.
    [Fact]
    public void ACertainWinKeepsItsItems()
    {
        var s = Table([Item.Inverter], [], 1, 1, ShellKnowledge.Blank, ShellKnowledge.Live);
        Assert.Equal(new Move(MoveKind.ShootSelf), Advised(s));
        // Nothing carries over: the quickest kill.
        s.ItemsCarryOver = false;
        Assert.Equal(new Move(MoveKind.UseItem, Item.Inverter), Advised(s));
    }

    [Fact]
    public void WinChancesStayThisRounds()
    {
        var s = Table([Item.Beer, Item.Handsaw, Item.Adrenaline], [Item.MagnifyingGlass, Item.Handcuffs], 2, 2);
        s.DealerHp = 3;
        var carry = new Solver().Analyze(s.Clone(), 10_000);
        s.ItemsCarryOver = false;
        var plain = new Solver().Analyze(s.Clone(), 10_000);
        Assert.All(carry, m => Assert.NotNull(m.Worth));
        Assert.All(plain, m => Assert.Null(m.Worth));
        Assert.Equal(plain.OrderBy(m => m.Move.ToString()), carry.Select(m => m with { Worth = null }).OrderBy(m => m.Move.ToString()));
    }

    [Fact]
    public void TheNextRoundIsWorthMoreWithMoreItems()
    {
        double none = KeptItems.NextRound(Table([], [], 1, 1));
        Assert.True(KeptItems.NextRound(Table([Item.Handsaw], [], 1, 1)) > none);
        Assert.True(KeptItems.NextRound(Table([], [Item.Handsaw], 1, 1)) < none);
    }

    [Fact]
    public void RisksLittleOfThisRoundForTheNext()
    {
        // Losing this round costs far more than any items left can be worth.
        var empty = Table([], [Item.Handsaw, Item.Handcuffs, Item.Adrenaline], 1, 1);
        Assert.InRange(KeptItems.Weigh(KeptItems.NextRound(empty)), 0.75, 1);
        Assert.InRange(KeptItems.AtLoadEnd(empty), 0.75, 1);
    }

    [Fact]
    public void ComesFromTheBridgeAndSurvivesANewLoad()
    {
        var tracker = new KnowledgeTracker();
        var none = new Dictionary<Item, int>();
        tracker.Apply(new StateMessage(4, 4, 4, none, none, false, false, false, DoubleOrNothing: true, ItemsCarryOver: true));
        tracker.Apply(new LoadMessage(1, 2, 4, 4, 4, none, none));
        Assert.True(tracker.State.ItemsCarryOver);
        Assert.True(StateDto.Parse(JsonSerializer.Serialize(StateDto.From(tracker.State), StateDto.Options)).ItemsCarryOver);
        // The next run's first round, or an older bridge that doesn't say.
        tracker.Apply(new StateMessage(4, 4, 4, none, none, false, false, false, DoubleOrNothing: true));
        Assert.False(tracker.State.ItemsCarryOver);
    }

    // Live mode starts searching before the state line that may say so: that search must not be kept then.
    [Fact]
    public void IsAnotherPositionThanTheSameTableWithoutIt()
    {
        var s = Table([Item.Beer], [Item.Handcuffs], 1, 2);
        var key = s.Key();
        s.ItemsCarryOver = false;
        Assert.NotEqual(key, s.Key());
    }

    // What follows a steal is worded from the finished search, so that has to count the items as well.
    [Fact]
    public void TheMoveAfterAStealCountsTheItemsToo()
    {
        var s = Table([Item.Adrenaline, Item.Beer, Item.Handsaw, Item.Inverter], [Item.Handcuffs, Item.MagnifyingGlass, Item.Cigarettes], 2, 2);
        s.DealerHp = 2;
        var solver = new Solver();
        solver.Analyze(s.Clone(), 10_000);
        int checkedSteals = 0;
        foreach (var steal in Solver.LegalMoves(s.Normalized(), forceObvious: false).Where(m => m.Stolen != null))
            foreach (var (_, next) in Rules.Apply(s.Normalized(), steal))
            {
                if (next.Turn != Side.Player || next.Remaining == 0) continue;
                var fromSearch = solver.AnalyzeNext(next.Clone(), 5000)!;
                var fresh = new Solver().Analyze(next.Clone(), 10_000);
                Assert.All(fromSearch, m => Assert.NotNull(m.Worth));
                Assert.Equal(Recommender.Rank(next, fresh)[0].Move, Recommender.Rank(next, fromSearch)[0].Move);
                checkedSteals++;
            }
        Assert.True(checkedSteals > 0);
    }
}
