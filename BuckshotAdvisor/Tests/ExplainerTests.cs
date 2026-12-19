using BuckshotAdvisor.Core;

namespace BuckshotAdvisor.Tests;

/// <summary>The "why" lines under each move (<see cref="Core.Explainer"/>).</summary>
public class ExplainerTests
{
    private const int Plenty = 60_000;

    public static TheoryData<string> SmallPositions() => new()
    {
        """{ "live": 1, "blank": 2, "playerHp": 2, "dealerHp": 2, "maxHp": 4, "playerItems": { "MagnifyingGlass": 1 } }""",
        """{ "live": 2, "blank": 1, "playerHp": 2, "dealerHp": 3, "maxHp": 4, "playerItems": { "Handsaw": 1 } }""",
        """{ "live": 1, "blank": 1, "known": ["Live"], "playerHp": 1, "dealerHp": 2, "maxHp": 4 }""",
        """{ "live": 1, "blank": 2, "playerHp": 2, "dealerHp": 2, "maxHp": 4, "playerItems": { "Beer": 1, "BurnerPhone": 1, "ExpiredMedicine": 1 }, "dealerItems": { "Handcuffs": 1 } }""",
        """{ "live": 2, "blank": 1, "playerHp": 2, "dealerHp": 2, "maxHp": 4, "turn": "Dealer", "dealerItems": { "Handsaw": 1 } }""",
    };

    // The explained outcomes add up to the move's win chance.
    [Theory]
    [MemberData(nameof(SmallPositions))]
    public void BranchesAddUpToTheMovesValue(string json)
    {
        var state = StateDto.Parse(json);
        var solver = new Solver();
        var moves = solver.Analyze(state.Clone(), Plenty);
        Assert.True(solver.Exact);

        foreach (var mv in moves)
        {
            var e = Explainer.Explain(state, solver, mv.Move, Plenty);
            Assert.Equal(mv.WinChance, e.WinChance, 6);
            Assert.Equal(mv.WinChance, e.Branches.Sum(b => b.Probability * b.WinChance), 6);
            Assert.Equal(1, e.Branches.Sum(b => b.Probability), 9);
            Assert.NotEmpty(e.Lines);
        }
    }

    // A shot is explained as its live and blank outcomes.
    [Fact]
    public void ShotSplitsIntoLiveAndBlank()
    {
        var state = StateDto.Parse("""{ "live": 3, "blank": 2, "playerHp": 3, "dealerHp": 3, "maxHp": 4 }""");
        var e = Explainer.Explain(state, new Solver(), new Move(MoveKind.ShootOpponent));

        Assert.Equal(2, e.Branches.Count);
        Assert.Equal("Live (60%): dealer loses 1 HP, dealer's turn", e.Branches[0].Description);
        Assert.Equal("Blank (40%): dealer's turn", e.Branches[1].Description);
        Assert.StartsWith("Shoot the dealer: 60% live → dealer loses 1 HP", e.Lines[0]);
        Assert.Single(e.Lines);
    }

    // The last shell reloads the gun and the player always starts the new load, whoever was shot or cuffed.
    [Fact]
    public void TheLastShellSaysTheGunIsReloaded()
    {
        var state = StateDto.Parse("""{ "live": 1, "blank": 0, "playerHp": 3, "dealerHp": 3, "maxHp": 4, "playerItems": { "Handcuffs": 1 } }""");
        var solver = new Solver();

        var shot = Explainer.Explain(state, solver, new Move(MoveKind.ShootOpponent));
        Assert.Equal("Live (100%): dealer loses 1 HP, the gun is reloaded, you go first", shot.Branches.Single().Description);

        var cuffed = Explainer.Explain(state, solver, new Move(MoveKind.ShootOpponent, WithCuffs: true));
        Assert.DoesNotContain("skips a turn", cuffed.Branches.Single().Description);
        Assert.Contains("the gun is reloaded, you go first", cuffed.Branches.Single().Description);
    }

    // The explanation names the saw, the cuffs and keeping the turn where they matter.
    [Fact]
    public void MentionsSawCuffsAndKeepingTheTurn()
    {
        var state = StateDto.Parse("""{ "live": 3, "blank": 2, "playerHp": 3, "dealerHp": 3, "maxHp": 4, "playerItems": { "Handsaw": 1, "Handcuffs": 1 } }""");
        var solver = new Solver();

        var sawCuffs = Explainer.Explain(state, solver, new Move(MoveKind.ShootOpponent, WithSaw: true, WithCuffs: true));
        Assert.Contains("loses 2 HP (the saw doubles it)", sawCuffs.Branches[0].Description);
        Assert.Contains("dealer is cuffed and skips a turn, you go again", sawCuffs.Branches[0].Description);

        var self = Explainer.Explain(state, solver, new Move(MoveKind.ShootSelf));
        Assert.Contains("you keep the turn", self.Branches.Single(b => b.Description.StartsWith("Blank")).Description);
    }

    // The burner phone's outcomes are grouped by what it shows.
    [Fact]
    public void BurnerPhoneGroupsByWhatItShows()
    {
        var state = StateDto.Parse("""{ "live": 2, "blank": 2, "playerHp": 2, "dealerHp": 2, "maxHp": 4, "playerItems": { "BurnerPhone": 1 } }""");
        var e = Explainer.Explain(state, new Solver(), new Move(MoveKind.UseItem, Item.BurnerPhone));

        Assert.Equal(2, e.Branches.Count);
        Assert.Equal(0.5, e.Branches[0].Probability, 9);
        Assert.StartsWith("Use Burner Phone, then decide:", e.Lines[0]);
    }

    // A shot that wins the round says so.
    [Fact]
    public void WinningShotSaysSo()
    {
        var state = StateDto.Parse("""{ "live": 1, "blank": 1, "known": ["Live"], "playerHp": 1, "dealerHp": 1, "maxHp": 4 }""");
        var e = Explainer.Explain(state, new Solver(), new Move(MoveKind.ShootOpponent));

        var b = Assert.Single(e.Branches);
        Assert.Equal(1, b.WinChance);
        Assert.Contains("you win", b.Description);
    }

    // Items taken from the opponent are named.
    [Fact]
    public void NamesTheOpponentsItems()
    {
        var state = StateDto.Parse("""{ "live": 3, "blank": 2, "playerHp": 3, "dealerHp": 3, "maxHp": 4, "dealerItems": { "Handcuffs": 1, "Handsaw": 1 } }""");
        var e = Explainer.Explain(state, new Solver(), new Move(MoveKind.ShootOpponent));

        Assert.Equal("Dealer holds Handsaw, Handcuffs: the odds assume he uses them at his best.", e.Lines[1]);
    }

    // The explained moves come in the same order as the ranking.
    [Fact]
    public void ExplainTopFollowsTheRanking()
    {
        var state = StateDto.Parse("""{ "live": 3, "blank": 2, "playerHp": 3, "dealerHp": 3, "maxHp": 4, "playerItems": { "Handsaw": 1, "Handcuffs": 1 }, "dealerItems": { "Handcuffs": 1 } }""");
        var solver = new Solver();
        var ranked = Recommender.Rank(state, solver.Analyze(state.Clone(), 300));

        var top = Explainer.ExplainTop(state, solver, ranked);

        Assert.Equal(3, top.Count);
        Assert.Equal(ranked.Take(3).Select(m => m.Move), top.Select(e => e.Move));
        Assert.All(top, e => Assert.Equal("Dealer holds Handcuffs: the odds assume he uses them at his best.", e.Lines[^1]));
    }

    /// <summary>
    /// A big position the search can't finish in its time: the reasons, worked out from one search
    /// to the advice's own depth, add up to the win chance each move shows, short searches or not.
    /// (Each outcome searched on its own used to read 82% under a move the panel rated 59%.)
    /// </summary>
    // A cancelled explanation stops instead of returning reasons for a position that has gone.
    [Fact]
    public void ACancelledExplanationStops()
    {
        var state = new GameState { Live = 2, Blank = 2, PlayerHp = 2, DealerHp = 2, MaxHp = 4 };
        var solver = new Solver();
        var ranked = Recommender.Rank(state, solver.Analyze(state.Clone(), 300));
        Assert.Throws<OperationCanceledException>(() => Explainer.ExplainTop(state, ranked, 3, solver.DepthReached, new CancellationToken(true)));
        Assert.Equal(Math.Min(3, ranked.Count), Explainer.ExplainTop(state, ranked, 3, solver.DepthReached, CancellationToken.None).Count);
    }

    [Theory]
    [InlineData(50)]
    [InlineData(300)]
    public void ReasonsFromTheAdvicesDepthAddUpToTheAdvice(int budgetMs)
    {
        var state = new GameState
        {
            Live = 4, Blank = 3, Known = [0, 0, ShellKnowledge.Live, 0, 0, 0, 0], PlayerHp = 2, DealerHp = 5, MaxHp = 5,
            PlayerItems = [1, 1, 1, 0, 2, 1, 0, 1, 1], DealerItems = [1, 2, 1, 2, 1, 1, 0, 0, 0], ItemsPerBox = 3,
        };
        var solver = new Solver();
        var ranked = Recommender.Rank(state, solver.Analyze(state.Clone(), budgetMs));
        Assert.False(solver.Exact);

        var why = Explainer.ExplainTop(state, ranked, 3, solver.DepthReached);
        Assert.Equal(3, why.Count);
        for (int i = 0; i < why.Count; i++)
        {
            Assert.Equal(ranked[i].Move, why[i].Move);
            Assert.Equal(ranked[i].WinChance, why[i].WinChance, 6);
            Assert.Equal(1, why[i].Branches.Sum(b => b.Probability), 9);
        }
    }

    // A heal that can't heal says so: medicine stolen at full HP (to keep it from the dealer) is a
    // 50% chance of nothing and a 50% chance of losing 1, not a sure loss.
    [Fact]
    public void MedicineThatCantHealSaysSo()
    {
        var full = StateDto.Parse("""{ "live": 1, "blank": 1, "playerHp": 3, "dealerHp": 3, "maxHp": 3, "playerItems": { "Adrenaline": 1 }, "dealerItems": { "ExpiredMedicine": 1 } }""");
        var e = Explainer.Explain(full, new Solver(), new Move(MoveKind.UseItem, Item.Adrenaline, Item.ExpiredMedicine));
        Assert.Equal(2, e.Branches.Count);
        Assert.Equal("Healed (50%): steal Expired Medicine: you gain nothing (already at full HP)", e.Branches[0].Description);
        Assert.Equal("Hurt (50%): steal Expired Medicine: you lose 1 HP", e.Branches[1].Description);

        // One short of full: the heal is only 1.
        var nearlyFull = StateDto.Parse("""{ "live": 1, "blank": 1, "playerHp": 3, "dealerHp": 3, "maxHp": 4, "playerItems": { "ExpiredMedicine": 1 } }""");
        var heal = Explainer.Explain(nearlyFull, new Solver(), new Move(MoveKind.UseItem, Item.ExpiredMedicine));
        Assert.Equal("Healed (50%): you heal 1 HP", heal.Branches[0].Description);

        // Cigarettes at full HP (used so the dealer can't steal them) gain nothing either.
        var cigs = StateDto.Parse("""{ "live": 1, "blank": 1, "playerHp": 4, "dealerHp": 3, "maxHp": 4, "playerItems": { "Cigarettes": 1 } }""");
        var smoke = Explainer.Explain(cigs, new Solver(), new Move(MoveKind.UseItem, Item.Cigarettes));
        Assert.Equal("You gain nothing (already at full HP)", smoke.Branches[0].Description);
    }
}
