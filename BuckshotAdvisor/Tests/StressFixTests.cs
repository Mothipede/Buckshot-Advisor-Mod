using BuckshotAdvisor.Core;

namespace BuckshotAdvisor.Tests;

/// <summary>Regression tests for the bugs found by the stress test of the solver and dealer model.</summary>
public class StressFixTests
{
    private static GameState State(int live, int blank, int php, int dhp, int max, string known = "")
    {
        var s = new GameState { Live = live, Blank = blank, PlayerHp = php, DealerHp = dhp, MaxHp = max };
        s.Normalize();
        for (int i = 0; i < known.Length; i++)
            s.Known[i] = known[i] switch { 'L' => ShellKnowledge.Live, 'B' => ShellKnowledge.Blank, _ => ShellKnowledge.Unknown };
        return s;
    }

    // In double or nothing the dealer shoots you with the shell it just inverted.
    [Fact]
    public void DoubleOrNothingDealerShootsYouWithTheShellItJustInverted()
    {
        // All blanks left: the double-or-nothing dealer knows it, inverts, and then knows the shell is live.
        var s = State(0, 2, 2, 1, 4);
        s.DoubleOrNothing = true;
        s.Turn = Side.Dealer;
        s.DealerItems[(int)Item.Inverter] = 1;
        s.Normalize();

        var first = Assert.Single(DealerPolicy.Choose(s));
        Assert.Equal(new Move(MoveKind.UseItem, Item.Inverter), first.M);
        var inverted = Assert.Single(Rules.Apply(s, first.M)).S;
        Assert.Equal(ShellKnowledge.Live, inverted.Known[0]);

        var shot = Assert.Single(DealerPolicy.Choose(inverted));
        Assert.Equal(1, shot.P);
        Assert.Equal(MoveKind.ShootOpponent, shot.M.Kind);
    }

    // A blank the player saw, inverted by the dealer, is known live afterwards.
    [Fact]
    public void DealerInvertingABlankThePlayerMarkedKnowsItIsLiveAfterwards()
    {
        var s = State(0, 3, 3, 3, 4, "B");
        s.DoubleOrNothing = true;
        s.Turn = Side.Dealer;
        s.DealerItems[(int)Item.Inverter] = 1;

        var inverted = Assert.Single(Rules.Apply(s, new Move(MoveKind.UseItem, Item.Inverter))).S;
        Assert.True(inverted.DealerKnowsCurrent);
        Assert.Equal(MoveKind.ShootOpponent, Assert.Single(DealerPolicy.Choose(inverted)).M.Kind);
    }

    // Smoking isn't forced when you could steal the dealer's cigarettes instead.
    [Fact]
    public void SmokingIsNotForcedWhenTheDealersCigarettesCanBeStolen()
    {
        var s = State(3, 1, 1, 2, 2);
        s.PlayerItems[(int)Item.Cigarettes] = 1;
        s.PlayerItems[(int)Item.Adrenaline] = 1;
        s.DealerItems[(int)Item.Cigarettes] = 1;

        Assert.Contains(new Move(MoveKind.UseItem, Item.Adrenaline, Item.Cigarettes), Solver.LegalMoves(s));
    }

    // Stealing the dealer's cigarettes at full HP is still searched.
    [Fact]
    public void StealingTheDealersCigarettesAtFullHealthIsSearched()
    {
        // You at full HP, the dealer on 1 with cigarettes: taking them keeps him from healing.
        var s = State(2, 3, 4, 1, 4);
        s.PlayerItems[(int)Item.Adrenaline] = 1;
        s.DealerItems[(int)Item.Cigarettes] = 1;
        Assert.Contains(new Move(MoveKind.UseItem, Item.Adrenaline, Item.Cigarettes), Solver.LegalMoves(s, forceObvious: false));
    }

    // More HP never lowers the chance, even when items can be used to deny a steal.
    [Fact]
    public void MoreHealthNeverLowersTheWinChanceWhenDenialIsPossible()
    {
        // Found by the stress test: at full HP the denial steal used to be skipped, so 4 HP scored below 3 HP.
        double Win(int hp)
        {
            var s = State(2, 3, hp, 1, 4);
            s.PlayerItems[(int)Item.BurnerPhone] = 1;
            s.PlayerItems[(int)Item.Inverter] = 1;
            s.PlayerItems[(int)Item.Adrenaline] = 1;
            s.PlayerItems[(int)Item.ExpiredMedicine] = 1;
            s.DealerItems[(int)Item.Cigarettes] = 1;
            var solver = new Solver();
            var best = solver.Analyze(s, 10_000).Max(m => m.WinChance);
            Assert.True(solver.Exact);
            return best;
        }
        Assert.True(Win(4) >= Win(3) - 1e-9);
    }

    // Spare cigarettes and saws may be used up so the dealer can't steal them.
    [Fact]
    public void SpareCigarettesAndSawsCanBeSpentSoTheDealerCantStealThem()
    {
        var s = State(2, 2, 4, 4, 4);
        s.PlayerItems[(int)Item.Cigarettes] = 1;
        s.PlayerItems[(int)Item.Handsaw] = 1;
        s.DealerItems[(int)Item.Adrenaline] = 1;
        var moves = Solver.LegalMoves(s).ToList();
        Assert.Contains(new Move(MoveKind.ShootOpponent, WithSmoke: true), moves);
        Assert.Contains(new Move(MoveKind.ShootSelf, WithSaw: true), moves);
        Assert.Equal("Use Cigarettes, then shoot the opponent", new Move(MoveKind.ShootOpponent, WithSmoke: true).ToString());

        foreach (var (_, n) in Rules.Apply(s, new Move(MoveKind.ShootOpponent, WithSmoke: true)))
        {
            Assert.Equal(0, n.PlayerItems[(int)Item.Cigarettes]);
            Assert.Equal(1, s.PlayerItems[(int)Item.Cigarettes]); // the input is untouched
        }

        // Without adrenaline on the other side there is nothing to deny.
        s.DealerItems[(int)Item.Adrenaline] = 0;
        Assert.DoesNotContain(Solver.LegalMoves(s), m => m.WithSmoke || m is { Kind: MoveKind.ShootSelf, WithSaw: true });
    }

    // In the final round, 2 HP is cut to 1 and plays exactly like 1 HP.
    [Fact]
    public void FinalRoundTwoHealthCountsAsCut()
    {
        var flicker = State(2, 2, 2, 3, 4);
        flicker.SuddenDeath = true;
        var cut = State(2, 2, 1, 3, 4);
        cut.SuddenDeath = true;

        var a = new Solver().Analyze(flicker, 10_000);
        var b = new Solver().Analyze(cut, 10_000);
        Assert.Equal(1, flicker.PlayerHp);
        Assert.Equal(b.Select(m => (m.Move, Math.Round(m.WinChance, 12))), a.Select(m => (m.Move, Math.Round(m.WinChance, 12))));
    }

    // An empty gun or a finished round gives no moves instead of crashing.
    [Fact]
    public void AnEmptyGunOrAFinishedRoundHasNoMovesInsteadOfCrashing()
    {
        Assert.Empty(new Solver().Analyze(State(0, 0, 3, 3, 4)));
        Assert.Empty(new Solver().Analyze(State(2, 2, 0, 3, 4)));
    }

    // An impossible state is refused.
    [Theory]
    [InlineData("""{"live":2,"blank":2,"playerHp":3,"dealerHp":3,"playerItems":{"99":1}}""")]
    [InlineData("""{"live":2,"blank":2,"playerHp":5,"dealerHp":3,"maxHp":4}""")]
    [InlineData("""{"live":2,"blank":2,"playerHp":3,"dealerHp":3,"known":[7]}""")]
    [InlineData("""{"live":2,"blank":2,"playerHp":-1,"dealerHp":3}""")]
    [InlineData("""{"live":6,"blank":6,"playerHp":3,"dealerHp":3}""")]
    [InlineData("""{"live":2,"blank":2,"playerHp":3,"dealerHp":3,"turn":5}""")]
    public void ImpossibleInputIsRejected(string json) =>
        Assert.Throws<ArgumentException>(() => StateDto.Parse(json));
}
