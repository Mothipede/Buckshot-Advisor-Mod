using BuckshotAdvisor.Cli;
using BuckshotAdvisor.Core;
using BuckshotAdvisor.Core.Bridge;
using BuckshotAdvisor.Core.Overlay;

namespace BuckshotAdvisor.Tests;

/// <summary>The end-of-match recap: advice followed and luck counts (<see cref="Cli.MatchRecap"/>).</summary>
public class MatchRecapTests
{
    [Fact]
    public void CountsFollowedAdviceAndLuckThenStartsOver()
    {
        var recap = new MatchRecap();
        recap.OnAdvice(new Move(MoveKind.ShootOpponent, WithSaw: true));
        recap.OnAction(new ItemMessage(Side.Player, Item.Handsaw));     // followed
        recap.OnAction(new ShotMessage(Side.Player, Side.Dealer, Shell.Live, 2)); // no advice in between
        recap.OnAdvice(new Move(MoveKind.ShootSelf));
        recap.OnAction(new ShotMessage(Side.Player, Side.Dealer, Shell.Blank, 0)); // not followed
        recap.OnLuck(LiveMode.UnluckyStatus);
        recap.OnLuck(LiveMode.DealerLuckyStatus);

        Assert.Equal("Recap: you followed the advice on 1 of 2 moves.\n\nYou\nLucky 0\nUnlucky 1\n\nDealer\nLucky 1\nUnlucky 0",
            recap.Take());
        Assert.Null(recap.Take());
    }

    [Fact]
    public void EitherShotAdviceIsFollowedByEitherShotOnly()
    {
        var recap = new MatchRecap();
        recap.OnAdvice(new Move(MoveKind.ShootSelf), eitherShot: true);
        recap.OnAction(new ShotMessage(Side.Player, Side.Dealer, Shell.Blank, 0)); // followed
        recap.OnAdvice(new Move(MoveKind.ShootSelf), eitherShot: true);
        recap.OnAction(new ShotMessage(Side.Player, Side.Player, Shell.Blank, 0)); // followed
        recap.OnAdvice(new Move(MoveKind.ShootSelf));
        recap.OnAction(new ShotMessage(Side.Player, Side.Dealer, Shell.Blank, 0)); // not followed

        Assert.StartsWith("Recap: you followed the advice on 2 of 3 moves.", recap.Take());
    }

    [Fact]
    public void AnAdrenalineStealIsFollowedOnlyByTakingTheAdvisedItem()
    {
        var recap = new MatchRecap();
        recap.OnAdvice(new Move(MoveKind.UseItem, Item.Adrenaline, Item.Handsaw));
        recap.OnAction(new ItemMessage(Side.Player, Item.Adrenaline, Item.Handsaw)); // followed
        recap.OnAdvice(new Move(MoveKind.UseItem, Item.Adrenaline, Item.Handsaw));
        recap.OnAction(new ItemMessage(Side.Player, Item.Adrenaline, Item.Beer));    // took the wrong item
        recap.OnAdvice(new Move(MoveKind.UseItem, Item.Adrenaline, Item.Handsaw));
        recap.OnAction(new ItemMessage(Side.Player, Item.Adrenaline));               // took nothing
        recap.OnAdvice(new Move(MoveKind.UseItem, Item.Beer));
        recap.OnAction(new ItemMessage(Side.Player, Item.Beer));                     // other items as before

        Assert.StartsWith("Recap: you followed the advice on 2 of 4 moves.", recap.Take());
    }

    [Fact]
    public void KeepsEachMoveForTheStatsWindowThenForgetsThem()
    {
        var recap = new MatchRecap();
        recap.OnAdvice(new Move(MoveKind.ShootOpponent), label: "Shoot the dealer", winChance: 0.6);
        recap.OnAction(new ShotMessage(Side.Player, Side.Dealer, Shell.Blank, 0)); // followed, unlucky
        recap.OnLuck(LiveMode.UnluckyStatus);
        recap.OnLuck(LiveMode.DealerLuckyStatus);                                 // the dealer's turn after it
        recap.OnAdvice(new Move(MoveKind.ShootSelf), label: "Shoot yourself", winChance: 0.4);
        recap.OnAction(new ShotMessage(Side.Player, Side.Dealer, Shell.Live, 1));  // ignored
        recap.OnRoundEnd(won: true);
        recap.OnAdvice(new Move(MoveKind.ShootOpponent), label: "Shoot the dealer", winChance: 0.5); // next round
        recap.OnAction(new ShotMessage(Side.Player, Side.Dealer, Shell.Blank, 0));
        recap.OnRoundEnd(won: false);

        Assert.NotNull(recap.Take(out var stats));
        Assert.Equal(
            [
                new MoveStat("Shoot the dealer", true, 0.6, 0.4, "Unlucky, Dealer lucky"),
                new MoveStat("Shoot yourself", false, 0.4, 1),
                new MoveStat("Shoot the dealer", true, 0.5, 0),
            ], stats!.Moves);
        Assert.Equal(-0.2, stats.Moves[0].Change, 9);

        Assert.Null(recap.Take(out var none)); // the next match starts empty: nothing carries over
        Assert.Null(none);
    }

    [Fact]
    public void NotesBlindModeOnEachMovePlayedWithIt()
    {
        var recap = new MatchRecap();
        recap.OnAdvice(new Move(MoveKind.ShootOpponent), label: "Shoot the dealer", winChance: 0.6);
        recap.OnAction(new ShotMessage(Side.Player, Side.Dealer, Shell.Live, 1));
        recap.OnBlind(true);
        recap.OnAdvice(new Move(MoveKind.ShootSelf), label: "Shoot yourself", winChance: 0.7);
        recap.OnAction(new ShotMessage(Side.Player, Side.Player, Shell.Blank, 0));
        recap.OnBlind(false);
        recap.OnAdvice(new Move(MoveKind.ShootOpponent), label: "Shoot the dealer", winChance: 0.8);
        recap.OnAction(new ShotMessage(Side.Player, Side.Dealer, Shell.Live, 1));
        recap.OnRoundEnd(won: true);

        recap.Take(out var stats);
        Assert.Equal([false, true, false], stats!.Moves.Select(m => m.Blind));
    }

    [Fact]
    public void BlindModeLeftOnCarriesIntoTheNextMatchFromItsFirstMove()
    {
        var recap = new MatchRecap();
        recap.OnBlind(true);
        recap.OnAdvice(new Move(MoveKind.ShootOpponent), label: "Shoot the dealer", winChance: 0.6);
        recap.OnAction(new ShotMessage(Side.Player, Side.Dealer, Shell.Live, 1));
        recap.OnRoundEnd(won: false);
        recap.Take(out _); // the match ends; blind mode stays on

        recap.OnAdvice(new Move(MoveKind.ShootSelf), label: "Shoot yourself", winChance: 0.5);
        recap.OnAction(new ShotMessage(Side.Player, Side.Player, Shell.Blank, 0));
        recap.OnAdvice(new Move(MoveKind.ShootOpponent), label: "Shoot the dealer", winChance: 0.7);
        recap.OnAction(new ShotMessage(Side.Player, Side.Dealer, Shell.Live, 1));
        recap.OnRoundEnd(won: true);

        recap.Take(out var stats);
        Assert.Equal([true, true], stats!.Moves.Select(m => m.Blind));
    }

    [Fact]
    public void CountsRepeatedLuckOnAMoveInsteadOfRepeatingIt()
    {
        var recap = new MatchRecap();
        recap.OnAdvice(new Move(MoveKind.ShootOpponent), label: "Shoot the dealer", winChance: 0.6);
        recap.OnAction(new ShotMessage(Side.Player, Side.Dealer, Shell.Blank, 0));
        recap.OnLuck(LiveMode.UnluckyStatus);
        recap.OnLuck(LiveMode.DealerLuckyStatus);
        recap.OnLuck(LiveMode.DealerUnluckyStatus);
        recap.OnLuck(LiveMode.DealerLuckyStatus);
        recap.OnLuck(LiveMode.DealerLuckyStatus);
        recap.OnRoundEnd(won: false);

        recap.Take(out var stats);
        Assert.Equal("Unlucky, Dealer lucky x3, Dealer unlucky", stats!.Moves[0].Luck);
    }

    [Fact]
    public void TheTraceJoinsMovesAndDropsWhereARoundEnds()
    {
        var stats = new MatchStats([
            new MoveStat("a", true, 0.6, 0.4),
            new MoveStat("b", false, 0.4, 1),
            new MoveStat("c", true, 0.5, 0),
        ]);
        Assert.Equal([(0, 0.6), (1, 0.4), (2, 1.0), (2, 0.5), (3, 0.0)], stats.Trace());
    }

    [Theory]
    [InlineData(0.08, "+8%")]
    [InlineData(-0.124, "-12%")]
    [InlineData(0.001, "0%")]
    [InlineData(-1, "-100%")]
    public void ChangesAreSigned(double change, string shown) => Assert.Equal(shown, AdviceText.Change(change));

    [Fact]
    public void TheStatsTravelToTheOverlay()
    {
        var stats = new MatchStats([new MoveStat("Shoot the dealer", true, 0.6, 0.4, "Unlucky")]);
        var back = OverlayMessage.TryParse(OverlayMessage.ForStats(stats).ToLine());
        Assert.Equal(OverlayMessage.StatsType, back!.Type);
        Assert.Equal(stats.Moves, back.Stats!.Moves);
    }
}
