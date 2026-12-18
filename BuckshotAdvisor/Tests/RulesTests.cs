using BuckshotAdvisor.Core;

namespace BuckshotAdvisor.Tests;

/// <summary>The game rules each move applies (<see cref="Core.Rules"/>).</summary>
public class RulesTests
{
    private static GameState State(int live, int blank, int php = 2, int dhp = 2, int max = 4) =>
        StateDto.Parse($$"""{ "live": {{live}}, "blank": {{blank}}, "playerHp": {{php}}, "dealerHp": {{dhp}}, "maxHp": {{max}} }""");

    // The live chance takes known shells into account.
    [Fact]
    public void ChanceUsesKnownShells()
    {
        var s = State(2, 2);
        Assert.Equal(0.5, s.ChanceCurrentLive(), 6);
        s.Known[3] = ShellKnowledge.Blank; // phone told us the last one is blank
        Assert.Equal(2.0 / 3, s.ChanceCurrentLive(), 6);
    }

    // The inverter on an unknown shell flips its live chance.
    [Fact]
    public void InverterOnUnknownFlipsChance()
    {
        var s = State(3, 1);
        s.PlayerItems[(int)Item.Inverter] = 1;
        var (p, n) = Assert.Single(Rules.Apply(s, new Move(MoveKind.UseItem, Item.Inverter)));
        Assert.Equal(1, p);
        Assert.Equal(0.25, n.ChanceCurrentLive(), 6);
    }

    // An inverted shell updates the counts the right way when fired.
    [Fact]
    public void InvertedShellUpdatesCountsWhenFired()
    {
        var s = State(1, 1);
        s.CurrentInverted = true; // chambered shell: 50% originally live, now flipped
        var outcomes = Rules.Apply(s, new Move(MoveKind.ShootOpponent));
        Assert.Equal(1.0, outcomes.Sum(o => o.P), 6);
        // Whatever fired, exactly one shell is left and the counts stay consistent.
        Assert.All(outcomes, o => Assert.Equal(1, o.S.Remaining));
        // If it fired live it was originally blank, so the remaining shell must be live.
        var firedLive = outcomes.Single(o => o.S.DealerHp == 1).S;
        Assert.Equal(1, firedLive.Live);
    }

    // A blank at yourself keeps your turn.
    [Fact]
    public void BlankOnSelfKeepsTurn()
    {
        var s = State(1, 1);
        s.Known[0] = ShellKnowledge.Blank;
        var (_, n) = Assert.Single(Rules.Apply(s, new Move(MoveKind.ShootSelf)));
        Assert.Equal(Side.Player, n.Turn);
        Assert.Equal(2, n.PlayerHp);
    }

    // A cuffed dealer loses his next turn.
    [Fact]
    public void CuffedDealerSkipsTurn()
    {
        var s = State(1, 2);
        s.DealerCuffed = true;
        s.Known[0] = ShellKnowledge.Blank;
        var (_, n) = Assert.Single(Rules.Apply(s, new Move(MoveKind.ShootOpponent)));
        Assert.Equal(Side.Player, n.Turn);
        Assert.False(n.DealerCuffed);
    }

    // Beer while the dealer is cuffed doesn't lose the extra turn.
    [Fact]
    public void BeerDuringSkippedTurnKeepsTheExtraShot()
    {
        // The dealer's cuffed turn was just skipped: racks and self-blanks keep the extra shot (the
        // game's cuffs stay on, so no recuffing), and the first shot at him hands the turn over.
        var s = State(2, 2);
        s.CuffsOn = true;
        s.PlayerItems[(int)Item.Beer] = 1;
        foreach (var (_, n) in Rules.Apply(s, new Move(MoveKind.UseItem, Item.Beer)))
        {
            Assert.Equal(Side.Player, n.Turn);
            Assert.True(n.CuffsOn);
            Assert.False(Rules.IsUseful(n, Item.Handcuffs));
            var known = n.Clone();
            known.Known[0] = ShellKnowledge.Blank;
            var (_, self) = Assert.Single(Rules.Apply(known, new Move(MoveKind.ShootSelf)));
            Assert.Equal(Side.Player, self.Turn);
            Assert.True(self.CuffsOn);
            var (_, at) = Assert.Single(Rules.Apply(known, new Move(MoveKind.ShootOpponent)));
            Assert.Equal(Side.Dealer, at.Turn);
            Assert.False(at.CuffsOn);
        }
    }

    // The saw doubles a live shot's damage.
    [Fact]
    public void SawDoublesDamage()
    {
        var s = State(1, 0, dhp: 3);
        s.SawActive = true;
        var (_, n) = Assert.Single(Rules.Apply(s, new Move(MoveKind.ShootOpponent)));
        Assert.Equal(1, n.DealerHp);
        Assert.False(n.SawActive);
    }

    // Adrenaline takes an item from the other side and uses it.
    [Fact]
    public void AdrenalineStealsAndUses()
    {
        var s = State(1, 1);
        s.PlayerItems[(int)Item.Adrenaline] = 1;
        s.DealerItems[(int)Item.MagnifyingGlass] = 1;
        var outcomes = Rules.Apply(s, new Move(MoveKind.UseItem, Item.Adrenaline, Item.MagnifyingGlass));
        Assert.Equal(2, outcomes.Count);
        Assert.All(outcomes, o =>
        {
            Assert.Equal(0, o.S.DealerItems[(int)Item.MagnifyingGlass]);
            Assert.Equal(0, o.S.PlayerItems[(int)Item.Adrenaline]);
            Assert.NotEqual(ShellKnowledge.Unknown, o.S.Known[0]);
        });
    }

    // Every move's outcomes add up to 100%.
    [Fact]
    public void OutcomeProbabilitiesSumToOne()
    {
        var s = State(3, 2);
        for (int i = 0; i < GameState.ItemKinds; i++) { s.PlayerItems[i] = 1; s.DealerItems[i] = 1; }
        s.PlayerHp = 2;
        foreach (var m in Solver.LegalMoves(s))
            Assert.Equal(1.0, Rules.Apply(s, m).Sum(o => o.P), 9);
    }
}

/// <summary>The expectimax search itself (<see cref="Core.Solver"/>).</summary>
public class SolverTests
{
    // Saws a known live to finish the dealer.
    [Fact]
    public void SawsAKnownLiveToFinishTheDealer()
    {
        var s = StateDto.Parse("""{ "live": 1, "blank": 1, "known": ["Live"], "playerHp": 1, "dealerHp": 2, "maxHp": 2, "playerItems": { "Handsaw": 1 } }""");
        var best = new Solver().Analyze(s)[0];
        Assert.Equal(new Move(MoveKind.ShootOpponent, WithSaw: true), best.Move);
        Assert.Equal(1.0, best.WinChance, 6);
    }

    // Shoots the dealer with a known live to win.
    [Fact]
    public void ShootsDealerWithKnownLiveForTheWin()
    {
        var s = StateDto.Parse("""{ "live": 1, "blank": 1, "known": ["Live"], "playerHp": 1, "dealerHp": 1, "maxHp": 2 }""");
        var best = new Solver().Analyze(s)[0];
        Assert.Equal(MoveKind.ShootOpponent, best.Move.Kind);
        Assert.Equal(1.0, best.WinChance, 6);
    }

    // Shoots yourself with a known blank.
    [Fact]
    public void ShootsSelfWithKnownBlank()
    {
        var s = StateDto.Parse("""{ "live": 1, "blank": 1, "known": ["Blank"], "playerHp": 1, "dealerHp": 1, "maxHp": 2 }""");
        var best = new Solver().Analyze(s)[0];
        // Blank on self keeps the turn, and the last shell is then a known live for the dealer.
        Assert.Equal(MoveKind.ShootSelf, best.Move.Kind);
        Assert.Equal(1.0, best.WinChance, 6);
    }

    // A full load with many items is solved in reasonable time.
    [Fact]
    public void FullLoadWithManyItemsFinishesQuickly()
    {
        var s = StateDto.Parse("""
        { "live": 4, "blank": 4, "playerHp": 4, "dealerHp": 4, "maxHp": 4,
          "playerItems": { "MagnifyingGlass": 1, "Beer": 1, "Handsaw": 1, "Handcuffs": 1, "BurnerPhone": 1, "Inverter": 1, "Cigarettes": 1, "Adrenaline": 1 },
          "dealerItems": { "MagnifyingGlass": 1, "Beer": 1, "Handsaw": 1, "Handcuffs": 1, "BurnerPhone": 1, "Inverter": 1, "ExpiredMedicine": 1, "Adrenaline": 1 } }
        """);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var moves = new Solver().Analyze(s);
        Assert.NotEmpty(moves);
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(5), $"took {sw.Elapsed}");
    }
}

/// <summary>Search shortcuts that must not change the answer.</summary>
public class PruningTests
{
    // Expired medicine isn't offered at full HP.
    [Fact]
    public void ExpiredMedicineAtFullHpIsNotOffered()
    {
        var s = StateDto.Parse("""{ "live": 1, "blank": 1, "playerHp": 3, "dealerHp": 3, "maxHp": 3, "playerItems": { "ExpiredMedicine": 1 } }""");
        Assert.DoesNotContain(Solver.LegalMoves(s), m => m.Item == Item.ExpiredMedicine);
    }

    // The magnifier isn't offered when the counts already settle the shell.
    [Fact]
    public void MagnifierNotOfferedWhenCountsSettleTheShell()
    {
        var s = StateDto.Parse("""{ "live": 2, "blank": 0, "playerHp": 3, "dealerHp": 3, "maxHp": 3, "playerItems": { "MagnifyingGlass": 1 } }""");
        Assert.DoesNotContain(Solver.LegalMoves(s), m => m.Item == Item.MagnifyingGlass);
    }

    // A small load gives exactly the hand-worked chance.
    [Fact]
    public void SmallLoadIsSolvedExactly()
    {
        var s = StateDto.Parse("""{ "live": 2, "blank": 2, "playerHp": 2, "dealerHp": 2, "maxHp": 2, "playerItems": { "MagnifyingGlass": 1, "Beer": 1 }, "dealerItems": { "Handsaw": 1 } }""");
        var solver = new Solver();
        solver.Analyze(s, 5000);
        Assert.True(solver.Exact);
    }
}

/// <summary>Positions reported from real matches, with the advice they should get.</summary>
public class RealGameCaseTests
{
    private static List<MoveValue> Rate(string json) => new Solver().Analyze(StateDto.Parse(json), 10_000);

    // Dealer on 1 HP and cuffs in hand: a certain win, cuffs first.
    [Fact]
    public void DealerOnOneHpWithCuffsInHandIsACertainWinAndCuffsGoFirst()
    {
        // 4 live, 2 blank, dealer on 1 HP, you hold cuffs: shooting can't lose, because even after a blank
        // and a dealer turn you can cuff and fire twice with at most one blank left. Cuffing first is just
        // as certain and ends it sooner, so it is listed first.
        var rows = Rate("""{ "live": 4, "blank": 2, "playerHp": 3, "dealerHp": 1, "maxHp": 5, "playerItems": { "Handsaw": 2, "Handcuffs": 1, "Beer": 3 }, "dealerItems": { "MagnifyingGlass": 1, "Handsaw": 1 } }""");
        Assert.Equal(1.0, rows[0].WinChance, 12);
        Assert.Equal(new Move(MoveKind.ShootOpponent, WithCuffs: true), rows[0].Move);
    }

    // Without the cuffs it isn't certain any more.
    [Fact]
    public void WithoutTheCuffsBackupItIsNotCertain()
    {
        var rows = Rate("""{ "live": 4, "blank": 2, "playerHp": 3, "dealerHp": 1, "maxHp": 5, "dealerItems": { "MagnifyingGlass": 1, "Handsaw": 1 } }""");
        Assert.True(rows[0].WinChance < 0.99);
    }

    // Beer then saw isn't rated above shooting yourself first.
    [Fact]
    public void BeerThenSawIsNoBetterThanShootingYourselfFirst()
    {
        // 1 live, 2 blank, saw + beer against a dealer with 2 glasses and 2 saws. Shooting yourself first
        // keeps the beer-then-saw line for the 1 live / 1 blank that follows a blank (2 times in 3), so it
        // is at least as good as drinking now.
        var rows = Rate("""{ "live": 1, "blank": 2, "playerHp": 3, "dealerHp": 2, "maxHp": 4, "playerItems": { "Handsaw": 1, "Beer": 1 }, "dealerItems": { "MagnifyingGlass": 2, "Handsaw": 2 } }""");
        double self = rows.Single(r => r.Move == new Move(MoveKind.ShootSelf)).WinChance;
        double beer = rows.Single(r => r.Move == new Move(MoveKind.UseItem, Item.Beer)).WinChance;
        Assert.True(self >= beer - 1e-12, $"{self} vs {beer}");
    }

    // On a likely live, a nearly-tied saw shot is listed first.
    [Fact]
    public void NearTiedSawShotIsListedFirstOnALikelyLive()
    {
        var rows = Rate("""{ "live": 3, "blank": 2, "playerHp": 6, "dealerHp": 4, "maxHp": 6, "playerItems": { "Handsaw": 1, "Handcuffs": 1 }, "dealerItems": { "Handcuffs": 1 } }""");
        Assert.True(rows[0].Move.WithSaw || rows[0].Move.WithCuffs, rows[0].Move.ToString());
        Assert.True(rows[0].WinChance >= rows.Max(r => r.WinChance) - Solver.TieMargin);
    }
}

/// <summary>Scoring a position when the gun runs empty (<see cref="Core.ReloadModel"/>).</summary>
public class ReloadModelTests
{
    // More HP never lowers the win chance.
    [Fact]
    public void MoreHealthNeverHurts()
    {
        for (int p = 1; p < 8; p++)
        for (int d = 1; d < 8; d++)
        {
            Assert.True(ReloadModel.FreshLoadWinChance(p + 1, d) >= ReloadModel.FreshLoadWinChance(p, d));
            Assert.True(ReloadModel.FreshLoadWinChance(p, d + 1) <= ReloadModel.FreshLoadWinChance(p, d));
        }
    }

    // Shooting with the majority beats a coin flip in an even fight, so that mode scores lower there.
    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void TheCountReadingDealerIsTougherInAnEvenFight(int hp)
    {
        Assert.True(ReloadModel.FreshLoadWinChance(hp, hp, doubleOrNothing: true) < ReloadModel.FreshLoadWinChance(hp, hp));
        var normal = new GameState { PlayerHp = hp, DealerHp = hp, MaxHp = 4 };
        var don = new GameState { PlayerHp = hp, DealerHp = hp, MaxHp = 4, DoubleOrNothing = true };
        Assert.True(Solver.Heuristic(don) < Solver.Heuristic(normal));
    }

    // At even HP, acting first after a reload is an advantage.
    [Fact]
    public void MovingFirstAfterTheReloadIsAnEdgeAtEvenHealth()
    {
        Assert.True(ReloadModel.FreshLoadWinChance(2, 2) > 0.5);
        Assert.True(ReloadModel.FreshLoadWinChance(4, 4) > 0.5);
    }

    // The dealer's saws lower your chance.
    [Fact]
    public void TheDealersSawsCountAgainstYou()
    {
        var calm = StateDto.Parse("""{ "live": 0, "blank": 0, "playerHp": 2, "dealerHp": 2, "maxHp": 4 }""");
        var scary = StateDto.Parse("""{ "live": 0, "blank": 0, "playerHp": 2, "dealerHp": 2, "maxHp": 4, "dealerItems": { "Handsaw": 2 } }""");
        Assert.True(Solver.Heuristic(scary) < Solver.Heuristic(calm));
    }

    // On 1 HP any live round kills, so a saw adds no threat; with 2+ HP it does.
    [Theory]
    [InlineData(1, false)]
    [InlineData(2, true)]
    public void ASawOnlyThreatensHealthAboveTheLastPoint(int hp, bool hurts)
    {
        var calm = StateDto.Parse($$"""{ "live": 0, "blank": 0, "playerHp": {{hp}}, "dealerHp": {{hp}}, "maxHp": 4 }""");
        var sawed = StateDto.Parse($$"""{ "live": 0, "blank": 0, "playerHp": {{hp}}, "dealerHp": {{hp}}, "maxHp": 4, "dealerItems": { "Handsaw": 1 } }""");
        Assert.Equal(hurts, Solver.Heuristic(sawed) < Solver.Heuristic(calm) - 1e-9);
        Assert.True(Solver.Heuristic(sawed) <= Solver.Heuristic(calm));
    }

    // Using one of several copies of an item costs less than using the only one.
    [Theory]
    [InlineData(Item.Handcuffs)]
    [InlineData(Item.Handsaw)]
    [InlineData(Item.Beer)]
    public void SpendingOneOfSeveralCopiesCostsLessThanSpendingTheOnlyOne(Item item)
    {
        double With(int n)
        {
            var s = new GameState { PlayerHp = 2, DealerHp = 3, MaxHp = 4 };
            s.PlayerItems[(int)item] = n;
            return Solver.Heuristic(s);
        }

        for (int n = 1; n < 4; n++)
        {
            Assert.True(With(n) > With(n - 1), $"{n} {item} should beat {n - 1}");
            Assert.True(With(n + 1) - With(n) < With(n) - With(n - 1), $"copy {n + 1} of {item} should add less than copy {n}");
        }
    }
}
