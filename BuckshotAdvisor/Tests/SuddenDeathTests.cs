using BuckshotAdvisor.Core;
using BuckshotAdvisor.Core.Overlay;

namespace BuckshotAdvisor.Tests;

/// <summary>The final round of a normal match: at 2 HP or less a side's wire is cut, it drops to 1 and can't heal.</summary>
public class SuddenDeathTests
{
    // A hit to 2 HP or less cuts the wire: one HP left that nothing heals.
    [Fact]
    public void AHitToTwoOrLessLeavesOnePointThatNothingHeals()
    {
        var s = new GameState { PlayerHp = 4, DealerHp = 3, MaxHp = 4, SuddenDeath = true };
        s.AddHp(Side.Dealer, -1);
        Assert.Equal(1, s.DealerHp);
        Assert.True(s.CannotHeal(Side.Dealer));
        s.AddHp(Side.Dealer, 1);
        Assert.Equal(1, s.DealerHp);

        s.AddHp(Side.Player, -2); // a sawed hit from 4
        Assert.Equal(1, s.PlayerHp);
        s.PlayerItems[(int)Item.Cigarettes] = 1;
        Assert.False(Rules.IsUseful(s, Item.Cigarettes));
    }

    // Outside the final round, HP works as usual.
    [Fact]
    public void OutsideTheFinalRoundHealthCountsAsUsual()
    {
        var s = new GameState { PlayerHp = 4, DealerHp = 3, MaxHp = 4 };
        s.AddHp(Side.Dealer, -1);
        Assert.Equal(2, s.DealerHp);
        s.AddHp(Side.Dealer, 1);
        Assert.Equal(3, s.DealerHp);
    }

    // With a known live, cuffs go on before the shot.
    [Fact]
    public void AKnownLiveIsCuffedBeforeItIsShot()
    {
        // You on your last point, the dealer on 3 with saws and smokes; the chambered shell is live.
        var s = new GameState { Live = 4, Blank = 2, PlayerHp = 1, DealerHp = 3, MaxHp = 4, SuddenDeath = true };
        s.Normalize();
        s.Known[0] = ShellKnowledge.Live;
        s.PlayerItems[(int)Item.Handcuffs] = 3;
        s.PlayerItems[(int)Item.Handsaw] = 2;
        s.DealerItems[(int)Item.Cigarettes] = 2;
        s.DealerItems[(int)Item.Handsaw] = 3;
        s.DealerItems[(int)Item.Handcuffs] = 1;
        s.DealerItems[(int)Item.MagnifyingGlass] = 1;
        s.DealerItems[(int)Item.Beer] = 1;

        var ranked = Recommender.Rank(s, new Solver().Analyze(s, 4000));
        Assert.True(ranked[0].Move.WithCuffs || ranked[0].Move.Item == Item.Handcuffs, ranked[0].Move.ToString());
    }

    // The advice tells the panel whose wire is cut.
    [Fact]
    public void TheAdviceTellsThePanelWhoseWireIsCut()
    {
        var s = new GameState { Live = 2, Blank = 1, PlayerHp = 2, DealerHp = 3, MaxHp = 4, SuddenDeath = true };
        var card = AdviceCard.From(Advice.ForDealerTurn(s, 0.5, 1, true));
        Assert.True(card.PlayerWireCut);
        Assert.False(card.DealerWireCut);
    }

    // Without cigarettes the final round's table is the plain one in hits left: nothing heals either way.
    [Fact]
    public void WithoutCigarettesTheFinalRoundTableIsThePlainOne()
    {
        for (int p = 1; p <= 8; p++)
        for (int d = 1; d <= 8; d++)
            Assert.Equal(ReloadModel.FreshLoadWinChance(p, d), ReloadModel.SuddenDeathWinChance(p, d, 0, 0, 9), 12);
    }

    // A dealer one hit from its wire cut often never gets to smoke: you move first after the reload.
    [Fact]
    public void CigarettesHelpTheDealerLessWhenOneHitCutsItsWire()
    {
        double atRisk = ReloadModel.SuddenDeathWinChance(4, 2, 0, 0, 5) - ReloadModel.SuddenDeathWinChance(4, 2, 0, 2, 5);
        double safe = ReloadModel.SuddenDeathWinChance(4, 3, 0, 0, 5) - ReloadModel.SuddenDeathWinChance(4, 3, 0, 1, 5);
        Assert.True(atRisk > 0);
        Assert.True(ReloadModel.SuddenDeathWinChance(4, 2, 0, 2, 5) > ReloadModel.SuddenDeathWinChance(4, 4, 0, 0, 5));
        Assert.True(safe > 0);
    }

    // The last shell is a known live and the dealer holds two cigarettes at full health. Sawing puts it
    // on 3, one hit from its wire cut with you to move first after the reload, so sawing is worth about
    // as much as keeping the saw (it used to trail by over a point).
    [Fact]
    public void SawingTheLastKnownLiveIsANearTieAgainstSpareCigarettes()
    {
        var rows = new Solver().Analyze(StateDto.Parse("""
            { "live": 1, "blank": 0, "known": ["Live"], "playerHp": 5, "dealerHp": 5, "maxHp": 5,
              "suddenDeath": true, "itemsPerBox": 4,
              "playerItems": { "Cigarettes": 1, "Beer": 1, "Handcuffs": 1, "Handsaw": 1 },
              "dealerItems": { "MagnifyingGlass": 2, "Cigarettes": 2 } }
            """), 10_000);
        var sawn = rows.Single(r => r.Move is { Kind: MoveKind.ShootOpponent, WithSaw: true, WithCuffs: false });
        Assert.True(sawn.WinChance >= rows.Max(r => r.WinChance) - Solver.TieMargin, sawn.ToString());
    }
}
