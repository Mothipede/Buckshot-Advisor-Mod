using BuckshotAdvisor.Core;

namespace BuckshotAdvisor.Tests;

public class DealerPolicyTests
{
    private static GameState DealerTurn(int live, int blank) =>
        StateDto.Parse($$"""{ "live": {{live}}, "blank": {{blank}}, "playerHp": 3, "dealerHp": 3, "maxHp": 3, "turn": "Dealer" }""");

    [Fact]
    public void ShootsPlayerWhenLivesOutnumberBlanks()
    {
        var (p, m) = Assert.Single(DealerPolicy.Choose(DealerTurn(3, 1)));
        Assert.Equal(1, p);
        Assert.Equal(MoveKind.ShootOpponent, m.Kind);
    }

    [Fact]
    public void ShootsSelfWhenBlanksOutnumberLives()
    {
        var (_, m) = Assert.Single(DealerPolicy.Choose(DealerTurn(1, 3)));
        Assert.Equal(MoveKind.ShootSelf, m.Kind);
    }

    [Fact]
    public void FlipsACoinOnATie()
    {
        var choices = DealerPolicy.Choose(DealerTurn(2, 2));
        Assert.Equal(2, choices.Count);
        Assert.All(choices, c => Assert.Equal(0.5, c.P));
    }

    [Fact]
    public void IgnoresWhatOnlyThePlayerKnows()
    {
        var s = DealerTurn(1, 3);
        s.Known[0] = ShellKnowledge.Live; // the player's phone found it; the dealer can't know
        var (_, m) = Assert.Single(DealerPolicy.Choose(s));
        Assert.Equal(MoveKind.ShootSelf, m.Kind);
    }

    [Fact]
    public void LooksThenSawsAKnownLive()
    {
        var s = DealerTurn(2, 2);
        s.DealerItems[(int)Item.MagnifyingGlass] = 1;
        s.DealerItems[(int)Item.Handsaw] = 1;
        var (_, look) = Assert.Single(DealerPolicy.Choose(s));
        Assert.Equal(Item.MagnifyingGlass, look.Item);

        var afterLook = Rules.Apply(s, look).Single(o => o.S.Known[0] == ShellKnowledge.Live).S;
        Assert.True(afterLook.DealerKnowsCurrent);
        var (_, shot) = Assert.Single(DealerPolicy.Choose(afterLook));
        Assert.Equal(new Move(MoveKind.ShootOpponent, WithSaw: true), shot);
    }

    [Fact]
    public void RealisticDealerIsNoHarderThanPerfect()
    {
        var s = StateDto.Parse("""{ "live": 2, "blank": 2, "playerHp": 2, "dealerHp": 2, "maxHp": 2, "playerItems": { "MagnifyingGlass": 1 }, "dealerItems": { "Handsaw": 1 } }""");
        var perfect = new Solver().Analyze(s.Clone(), 5000)[0].WinChance;
        var realistic = new Solver { Dealer = DealerModel.Realistic }.Analyze(s.Clone(), 5000)[0].WinChance;
        Assert.True(realistic >= perfect - 1e-9, $"realistic {realistic} < perfect {perfect}");
    }
}
