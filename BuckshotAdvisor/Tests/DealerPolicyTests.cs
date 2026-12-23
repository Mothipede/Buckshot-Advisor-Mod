using BuckshotAdvisor.Core;

namespace BuckshotAdvisor.Tests;

// The game's own dealer (normal mode), as read from its dealer script.
/// <summary>The dealer model: what <see cref="Core.DealerPolicy"/> expects the dealer to do in a position.</summary>
public class DealerPolicyTests
{
    private static GameState DealerTurn(int live, int blank) =>
        StateDto.Parse($$"""{ "live": {{live}}, "blank": {{blank}}, "playerHp": 3, "dealerHp": 3, "maxHp": 3, "turn": "Dealer" }""");

    // His choice, with the items the test has put on the table laid in order first.
    private static List<(double P, Move M)> Choose(GameState s)
    {
        s.LayTrays(null, null);
        return DealerPolicy.Choose(s);
    }

    // On a shell it doesn't know, the dealer flips a coin, whatever the counts.
    [Theory]
    [InlineData(3, 1)]
    [InlineData(1, 3)]
    [InlineData(2, 0)]
    public void FlipsACoinOnAnUnknownShellWhateverTheCounts(int live, int blank)
    {
        var choices = Choose(DealerTurn(live, blank));
        Assert.Equal(2, choices.Count);
        Assert.All(choices, c => Assert.Equal(0.5, c.P));
        Assert.Contains(choices, c => c.M.Kind == MoveKind.ShootSelf);
    }

    // Double or nothing: the game's CoinFlip compares the live and blank shells left.
    [Theory]
    [InlineData(3, 1, MoveKind.ShootOpponent)]
    [InlineData(1, 3, MoveKind.ShootSelf)]
    [InlineData(3, 2, MoveKind.ShootOpponent)]
    public void InDoubleOrNothingTheCountsDecide(int live, int blank, MoveKind expected)
    {
        var s = DealerTurn(live, blank);
        s.DoubleOrNothing = true;
        var (_, m) = Assert.Single(Choose(s));
        Assert.Equal(expected, m.Kind);
    }

    // In double or nothing, an even split is still a coin flip.
    [Fact]
    public void InDoubleOrNothingATieIsStillACoin()
    {
        var s = DealerTurn(2, 2);
        s.DoubleOrNothing = true;
        Assert.All(Choose(s), c => Assert.Equal(0.5, c.P));
    }

    // FigureOutShell: only blanks left means it knows a blank, and turns it with its inverter.
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public void InDoubleOrNothingItKnowsAShellTheCountsSettle(bool doubleOrNothing, bool inverts)
    {
        var s = DealerTurn(0, 3);
        s.DoubleOrNothing = doubleOrNothing;
        s.DealerItems[(int)Item.Inverter] = 1;
        var choices = Choose(s);
        Assert.Equal(inverts, choices.Any(c => c.M.Item == Item.Inverter));
    }

    // The game's dealer sets usingMedicine on its first pill and only clears it when a new turn begins.
    [Fact]
    public void TakesMedicineAtMostOncePerTurn()
    {
        var s = DealerTurn(2, 2);
        s.DealerHp = 2;
        s.DealerItems[(int)Item.ExpiredMedicine] = 1;
        s.DealerItems[(int)Item.Adrenaline] = 1;
        s.PlayerItems[(int)Item.ExpiredMedicine] = 1;

        var (_, pill) = Assert.Single(Choose(s));
        Assert.Equal(Item.ExpiredMedicine, pill.Item);
        foreach (var (_, after) in Rules.Apply(s, pill))
        {
            Assert.All(Choose(after), c => Assert.NotEqual(Item.ExpiredMedicine, c.M.Stolen));
            // Once it has shot, a new turn may take one again.
            var shot = Rules.Apply(after, new Move(MoveKind.ShootSelf)).First(o => o.S.Turn == Side.Dealer).S;
            Assert.False(shot.DealerTookMedicine);
        }
    }

    // With one shell left, the dealer knows what it is.
    [Fact]
    public void KnowsTheLastShell()
    {
        var (_, m) = Assert.Single(Choose(DealerTurn(1, 0)));
        Assert.Equal(MoveKind.ShootOpponent, m.Kind);
        (_, m) = Assert.Single(Choose(DealerTurn(0, 1)));
        Assert.Equal(MoveKind.ShootSelf, m.Kind);
    }

    // The dealer doesn't act on what only the player has seen.
    [Fact]
    public void IgnoresWhatOnlyThePlayerKnows()
    {
        var s = DealerTurn(1, 3);
        s.Known[0] = ShellKnowledge.Live; // the player's phone found it; the dealer can't know
        Assert.Equal(2, Choose(s).Count);
    }

    // The dealer cuffs the player and uses beer on unknown shells.
    [Fact]
    public void CuffsYouAndRacksBlindWithBeer()
    {
        var s = DealerTurn(3, 2);
        s.DealerItems[(int)Item.Beer] = 1;
        s.DealerItems[(int)Item.Handcuffs] = 1;
        var (_, first) = Assert.Single(Choose(s));
        Assert.Equal(Item.Beer, first.Item);
        s.DealerItems[(int)Item.Beer] = 0;
        var (_, cuffs) = Assert.Single(Choose(s));
        Assert.Equal(new Move(MoveKind.UseItem, Item.Handcuffs), cuffs);
    }

    // Holding a saw, the coin decides between saw-and-shoot-you and shooting itself.
    [Fact]
    public void WithASawTheFlipIsSawAndShootYouOrShootItself()
    {
        var s = DealerTurn(2, 2);
        s.DealerItems[(int)Item.Handsaw] = 1;
        var choices = Choose(s);
        Assert.Contains(choices, c => c.P == 0.5 && c.M == new Move(MoveKind.UseItem, Item.Handsaw));
        Assert.Contains(choices, c => c.P == 0.5 && c.M == new Move(MoveKind.ShootSelf));
    }

    // The dealer looks first, then saws a shell it knows is live.
    [Fact]
    public void LooksThenSawsAKnownLive()
    {
        var s = DealerTurn(2, 2);
        s.DealerItems[(int)Item.MagnifyingGlass] = 1;
        s.DealerItems[(int)Item.Handsaw] = 1;
        var (_, look) = Assert.Single(Choose(s));
        Assert.Equal(Item.MagnifyingGlass, look.Item);

        var afterLook = Rules.Apply(s, look).Single(o => o.S.Known[0] == ShellKnowledge.Live).S;
        Assert.True(afterLook.DealerKnowsCurrent);
        var (_, saw) = Assert.Single(Choose(afterLook));
        Assert.Equal(new Move(MoveKind.UseItem, Item.Handsaw), saw);
        var (_, shot) = Assert.Single(Choose(Assert.Single(Rules.Apply(afterLook, saw)).S));
        Assert.Equal(new Move(MoveKind.ShootOpponent), shot);
    }

    // With adrenaline, the dealer steals the player's items after using its own.
    [Fact]
    public void WithAdrenalineItUsesYourItemsAfterItsOwn()
    {
        var s = DealerTurn(2, 2);
        s.DealerItems[(int)Item.Adrenaline] = 1;
        s.PlayerItems[(int)Item.MagnifyingGlass] = 1;
        s.DealerItems[(int)Item.Beer] = 1;
        var (_, own) = Assert.Single(Choose(s));
        Assert.Equal(new Move(MoveKind.UseItem, Item.Beer), own);

        s.DealerItems[(int)Item.Beer] = 0;
        var (_, steal) = Assert.Single(Choose(s));
        Assert.Equal(new Move(MoveKind.UseItem, Item.Adrenaline, Item.MagnifyingGlass), steal);
        var after = Rules.Apply(s, steal)[0].S;
        Assert.Equal(0, after.PlayerItems[(int)Item.MagnifyingGlass]);
        Assert.True(after.DealerKnowsCurrent);
    }

    // A stolen handsaw counts for its saw-or-not coin flip.
    [Fact]
    public void YourHandsawCountsForItsCoinFlip()
    {
        var s = DealerTurn(2, 2);
        s.DealerItems[(int)Item.Adrenaline] = 1;
        s.PlayerItems[(int)Item.Handsaw] = 1;
        var choices = Choose(s);
        Assert.Contains(choices, c => c.P == 0.5 && c.M == new Move(MoveKind.UseItem, Item.Adrenaline, Item.Handsaw));
        Assert.Contains(choices, c => c.P == 0.5 && c.M == new Move(MoveKind.ShootSelf));

        // Having sawn the barrel off, it shoots you.
        var sawn = Rules.Apply(s, new Move(MoveKind.UseItem, Item.Adrenaline, Item.Handsaw))[0].S;
        var (_, shot) = Assert.Single(Choose(sawn));
        Assert.Equal(MoveKind.ShootOpponent, shot.Kind);
    }

    // The dealer's burner phone result isn't known to the player.
    [Fact]
    public void ItsBurnerPhoneTeachesThePlayerNothing()
    {
        var s = DealerTurn(2, 2);
        s.DealerItems[(int)Item.BurnerPhone] = 1;
        var (_, call) = Assert.Single(Choose(s));
        Assert.Equal(Item.BurnerPhone, call.Item);
        var (_, after) = Assert.Single(Rules.Apply(s, call));
        Assert.All(after.Known, k => Assert.Equal(ShellKnowledge.Unknown, k));
    }

    // The game's own dealer is never harder to beat than one that plays perfectly.
    [Fact]
    public void RealisticDealerIsNoHarderThanPerfect()
    {
        var s = StateDto.Parse("""{ "live": 2, "blank": 2, "playerHp": 2, "dealerHp": 2, "maxHp": 2, "playerItems": { "MagnifyingGlass": 1 }, "dealerItems": { "Handsaw": 1 } }""");
        var perfect = new Solver { Dealer = DealerModel.Perfect }.Analyze(s.Clone(), 5000)[0].WinChance;
        var realistic = new Solver { Dealer = DealerModel.Realistic }.Analyze(s.Clone(), 5000)[0].WinChance;
        Assert.True(realistic >= perfect - 1e-9, $"realistic {realistic} < perfect {perfect}");
    }
}
