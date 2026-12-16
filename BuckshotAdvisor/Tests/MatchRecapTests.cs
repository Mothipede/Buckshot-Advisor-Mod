using BuckshotAdvisor.Cli;
using BuckshotAdvisor.Core;
using BuckshotAdvisor.Core.Bridge;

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
}
