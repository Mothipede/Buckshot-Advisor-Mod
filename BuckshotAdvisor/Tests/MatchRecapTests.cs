using BuckshotAdvisor.Cli;
using BuckshotAdvisor.Core;
using BuckshotAdvisor.Core.Bridge;
using Xunit;

namespace BuckshotAdvisor.Tests;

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

        Assert.Equal("Recap: you followed the advice on 1 of 2 moves. Lucky 0, unlucky 1. Dealer lucky 1, unlucky 0.",
            recap.Take());
        Assert.Null(recap.Take());
    }
}
