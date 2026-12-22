using BuckshotAdvisor.Core;
using BuckshotAdvisor.Core.Bridge;
using BuckshotAdvisor.Core.Overlay;

namespace BuckshotAdvisor.Tests;

/// <summary>Advice that read oddly in simulated rounds: a certain win passed over, a misjudged steal, words that didn't fit.</summary>
public class OddAdviceTests
{
    private static GameState Table(int live, int blank, Item[] player, Item[] dealer, int you, int him, bool don)
    {
        var s = new GameState
        {
            Live = live, Blank = blank, Known = new ShellKnowledge[live + blank],
            PlayerHp = you, DealerHp = him, MaxHp = 4, DoubleOrNothing = don, ItemsPerBox = 2, LoadIndex = 3,
        };
        foreach (var i in player) s.PlayerItems[(int)i]++;
        foreach (var i in dealer) s.DealerItems[(int)i]++;
        s.LayTrays([.. player], [.. dealer]);
        Assert.True(s.RealDealer);
        return s;
    }

    // With a full gun the game never names the eighth shell: it names the seventh instead.
    [Theory]
    [InlineData(4, 4, 6, 7)]
    [InlineData(4, 3, 6, 6)]
    public void ThePhoneNeverNamesTheEighthShell(int live, int blank, int positions, int calls)
    {
        var s = Table(live, blank, [Item.BurnerPhone], [], 4, 4, don: true);
        var chance = new double[8];
        foreach (var (p, n) in Rules.Apply(s, new Move(MoveKind.UseItem, Item.BurnerPhone)))
            chance[Array.FindIndex(n.Known, k => k != ShellKnowledge.Unknown)] += p;
        Assert.Equal(1, chance.Sum(), 9);
        Assert.Equal(positions, chance.Count(p => p > 0));
        Assert.Equal((calls - positions + 1.0) / calls, chance[6], 9);
    }

    // A live in the chamber, a saw, and a dealer on 2: the cuffed shot is a near tie, the sawed one ends it.
    [Fact]
    public void ACertainWinGoesBeforeANearTie()
    {
        var s = Table(3, 3, [Item.Handcuffs, Item.Cigarettes, Item.Handsaw], [Item.Cigarettes, Item.MagnifyingGlass, Item.Beer], 4, 2, don: false);
        s.Known[0] = ShellKnowledge.Live;
        var advice = Advice.Solve(s, 20_000);
        Assert.Equal("Use Handsaw, then shoot the dealer", advice.Best!.Move);
        Assert.True(Odds.IsSureWin(advice.Best.WinChance));
    }

    [Theory]
    [InlineData(new[] { Item.ExpiredMedicine, Item.Cigarettes }, new[] { Item.Adrenaline }, false)]
    // Another pack of his.
    [InlineData(new[] { Item.Cigarettes, Item.Cigarettes }, new[] { Item.Adrenaline }, true)]
    [InlineData(new[] { Item.Adrenaline, Item.Cigarettes }, new[] { Item.Adrenaline, Item.Cigarettes }, false)]
    public void StealingHisCigarettesTakesThemOffHisMind(Item[] dealer, Item[] player, bool still)
    {
        var s = Table(2, 2, player, dealer, 4, 3, don: true);
        s.DealerSawCigs = true;
        var (_, after) = Assert.Single(Rules.Apply(s, new Move(MoveKind.UseItem, Item.Adrenaline, Item.Cigarettes)));
        Assert.Equal(still, after.DealerSawCigs);
        // The player smoking his own pack doesn't change what the dealer remembers.
        if (player.Contains(Item.Cigarettes))
            Assert.True(Assert.Single(Rules.Apply(s, new Move(MoveKind.UseItem, Item.Cigarettes))).S.DealerSawCigs);
    }

    // The live app keeps the same memory from the game's messages.
    [Fact]
    public void TheTrackerForgetsAStolenPackToo()
    {
        var t = new KnowledgeTracker();
        t.Apply(new LoadMessage(2, 3, 4, 4, 4, new() { [Item.Adrenaline] = 1 }, new() { [Item.Cigarettes] = 1, [Item.ExpiredMedicine] = 1 }));
        t.Apply(new ShotMessage(Side.Player, Side.Dealer, Shell.Blank, 0));
        t.Apply(new ShotMessage(Side.Dealer, Side.Player, Shell.Blank, 1));
        Assert.True(t.State.DealerSawCigs);
        t.Apply(new ItemMessage(Side.Player, Item.Adrenaline, Item.Cigarettes));
        Assert.False(t.State.DealerSawCigs);
    }

    // A reported table must be rated as it was: he can't be cuffed again while the cuffs are on.
    [Fact]
    public void AStateFileKeepsTheCuffsThatAreStillOn()
    {
        var s = Table(2, 2, [Item.Handcuffs], [], 4, 4, don: false);
        s.CuffsOn = true;
        var back = StateDto.From(s).ToState();
        Assert.True(back.CuffsOn);
        Assert.DoesNotContain(Solver.LegalMoves(back), m => m.WithCuffs);
    }

    // The glass is only used up here so the dealer can't steal it.
    [Fact]
    public void AGlassOnAKnownShellHasNothingToDecideOn()
    {
        var s = Table(3, 3, [Item.MagnifyingGlass], [Item.Adrenaline], 4, 4, don: true);
        s.Known[0] = ShellKnowledge.Live;
        var glass = new Move(MoveKind.UseItem, Item.MagnifyingGlass);
        Assert.Equal("Use Magnifying Glass", Advice.From(s, [new MoveValue(glass, 0.6)], 1, true).Best!.Move);
        s.Known[0] = ShellKnowledge.Unknown;
        Assert.Equal("Use Magnifying Glass, then decide", Advice.From(s, [new MoveValue(glass, 0.6)], 1, true).Best!.Move);
    }

    // Same for a phone that can only name shells already known.
    [Fact]
    public void APhoneWithEveryShellKnownHasNothingToDecideOn()
    {
        var s = Table(1, 2, [Item.BurnerPhone], [Item.Adrenaline], 4, 4, don: true);
        var phone = new Move(MoveKind.UseItem, Item.BurnerPhone);
        Assert.Equal("Use Burner Phone, then decide", Advice.From(s, [new MoveValue(phone, 0.6)], 1, true).Best!.Move);
        s.Known = [ShellKnowledge.Live, ShellKnowledge.Blank, ShellKnowledge.Blank];
        Assert.Equal("Use Burner Phone", Advice.From(s, [new MoveValue(phone, 0.6)], 1, true).Best!.Move);
        // The counts alone can settle them too.
        s.Known = [ShellKnowledge.Live, ShellKnowledge.Unknown, ShellKnowledge.Unknown];
        Assert.Equal("Use Burner Phone", Advice.From(s, [new MoveValue(phone, 0.6)], 1, true).Best!.Move);
    }

    // A stolen phone is used at once, so with nothing to learn from it the steal says what follows.
    [Fact]
    public void StealingAPhoneWithEveryShellKnownSaysWhatFollows()
    {
        var s = Table(1, 2, [Item.Adrenaline], [Item.BurnerPhone], 4, 1, don: true);
        var steal = new Move(MoveKind.UseItem, Item.Adrenaline, Item.BurnerPhone);
        Assert.Equal(", then decide", Recommender.FollowUp(s, steal));
        s.Known = [ShellKnowledge.Live, ShellKnowledge.Blank, ShellKnowledge.Blank];
        Assert.Equal(", then shoot the dealer", Recommender.FollowUp(s, steal));
    }
}
