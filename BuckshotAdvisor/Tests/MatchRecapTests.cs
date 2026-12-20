using BuckshotAdvisor.Cli;
using BuckshotAdvisor.Core;
using BuckshotAdvisor.Core.Bridge;
using BuckshotAdvisor.Core.Overlay;

namespace BuckshotAdvisor.Tests;

/// <summary>The end-of-match recap: advice followed and luck counts (<see cref="Cli.MatchRecap"/>).</summary>
public class MatchRecapTests
{
    // The recap counts advice followed and luck, then resets for the next match.
    [Fact]
    public void CountsFollowedAdviceAndLuckThenStartsOver()
    {
        var recap = new MatchRecap();
        recap.OnAdvice(new Move(MoveKind.ShootOpponent, WithSaw: true));
        recap.OnAction(new ItemMessage(Side.Player, Item.Handsaw));     // followed
        recap.OnAction(new ShotMessage(Side.Player, Side.Dealer, Shell.Live, 2)); // no advice in between
        recap.OnAdvice(new Move(MoveKind.ShootSelf));
        recap.OnAction(new ShotMessage(Side.Player, Side.Dealer, Shell.Blank, 0)); // not followed
        recap.OnLuck(AdviceText.UnluckyFlash);
        recap.OnLuck(AdviceText.DealerLuckyFlash);

        Assert.Equal("Recap: you followed the advice on\u20281 of 2 moves.\n\nYou\nLucky 0\nUnlucky 1\n\nDealer\nLucky 1\nUnlucky 0",
            recap.Take());
        Assert.Null(recap.Take());
    }

    // "Either shot" advice counts as followed by a shot at either side.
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

        Assert.StartsWith("Recap: you followed the advice on\u20282 of 3 moves.", recap.Take());
    }

    // "Beer / Inverter" advice counts as followed by either item.
    [Fact]
    public void BeerOrInverterAdviceIsFollowedByEitherItem()
    {
        var recap = new MatchRecap();
        recap.OnAdvice(new Move(MoveKind.UseItem, Item.Inverter), eitherEject: true);
        recap.OnAction(new ItemMessage(Side.Player, Item.Beer));     // followed
        recap.OnAdvice(new Move(MoveKind.UseItem, Item.Inverter), eitherEject: true);
        recap.OnAction(new ItemMessage(Side.Player, Item.Inverter)); // followed
        recap.OnAdvice(new Move(MoveKind.UseItem, Item.Inverter));
        recap.OnAction(new ItemMessage(Side.Player, Item.Beer));     // not followed

        Assert.StartsWith("Recap: you followed the advice on\u20282 of 3 moves.", recap.Take());
    }

    // Advice to steal an item counts as followed only if that item was taken.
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

        Assert.StartsWith("Recap: you followed the advice on\u20282 of 4 moves.", recap.Take());
    }

    // Each move is kept for the stats window, then cleared with the match.
    [Fact]
    public void KeepsEachMoveForTheStatsWindowThenForgetsThem()
    {
        var recap = new MatchRecap();
        recap.OnAdvice(new Move(MoveKind.ShootOpponent), label: "Shoot the dealer", winChance: 0.6);
        recap.OnAction(new ShotMessage(Side.Player, Side.Dealer, Shell.Blank, 0)); // followed, unlucky
        recap.OnLuck(AdviceText.UnluckyFlash);
        recap.OnLuck(AdviceText.DealerLuckyFlash);                                 // the dealer's turn after it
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

    // A double or nothing run keeps each game's moves apart, so the stats window can show them one by one.
    [Fact]
    public void SplitsADoubleOrNothingRunIntoItsGames()
    {
        var recap = new MatchRecap();
        void Play(string label)
        {
            recap.OnAdvice(new Move(MoveKind.ShootOpponent), label: label, winChance: 0.5);
            recap.OnAction(new ShotMessage(Side.Player, Side.Dealer, Shell.Live, 1));
        }
        Play("a"); Play("b");
        recap.OnRoundEnd(won: true);
        recap.OnGameWon();
        recap.OnGameWon(); // said again for the same win: still one split
        Play("c");
        recap.OnGameWon();
        Play("d"); Play("e");
        recap.OnRoundEnd(won: false);

        recap.Take(out var stats);
        Assert.Equal(3, stats!.Games);
        Assert.Equal(["a", "b"], stats.Game(0).Moves.Select(m => m.Advice));
        Assert.Equal(["c"], stats.Game(1).Moves.Select(m => m.Advice));
        Assert.Equal(["d", "e"], stats.Game(2).Moves.Select(m => m.Advice));
        Assert.Equal(1, stats.Game(2).Games);
    }

    // Cashing out right after a win leaves no empty game behind; a single game has no split at all.
    [Fact]
    public void AWinWithNoMovesAfterItAddsNoGame()
    {
        var recap = new MatchRecap();
        recap.OnAdvice(new Move(MoveKind.ShootOpponent), label: "a", winChance: 0.5);
        recap.OnAction(new ShotMessage(Side.Player, Side.Dealer, Shell.Live, 1));
        recap.OnGameWon();

        recap.Take(out var stats);
        Assert.Equal(1, stats!.Games);
        Assert.Null(stats.GameStarts);
        Assert.Same(stats, stats.Game(0));
    }

    // The games survive the trip to the overlay process.
    [Fact]
    public void GamesSurviveTheOverlayMessage()
    {
        var stats = new MatchStats([new MoveStat("a", true, 0.5, 1), new MoveStat("b", true, 0.5, 1)], [1]);
        var back = OverlayMessage.TryParse(OverlayMessage.ForStats(stats).ToLine())!.Stats!;
        Assert.Equal(2, back.Games);
        Assert.Equal("b", back.Game(1).Moves.Single().Advice);
    }

    // Moves played in blind mode are marked.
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

    // Blind mode still on at the next match marks its moves from the first.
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

    // The same luck twice on one move is counted, not listed twice.
    [Fact]
    public void CountsRepeatedLuckOnAMoveInsteadOfRepeatingIt()
    {
        var recap = new MatchRecap();
        recap.OnAdvice(new Move(MoveKind.ShootOpponent), label: "Shoot the dealer", winChance: 0.6);
        recap.OnAction(new ShotMessage(Side.Player, Side.Dealer, Shell.Blank, 0));
        recap.OnLuck(AdviceText.UnluckyFlash);
        recap.OnLuck(AdviceText.DealerLuckyFlash);
        recap.OnLuck(AdviceText.DealerUnluckyFlash);
        recap.OnLuck(AdviceText.DealerLuckyFlash);
        recap.OnLuck(AdviceText.DealerLuckyFlash);
        recap.OnRoundEnd(won: false);

        recap.Take(out var stats);
        Assert.Equal("Unlucky, Dealer lucky x3, Dealer unlucky", stats!.Moves[0].Luck);
    }

    // The win-chance trace connects moves and drops straight where a round ended.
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

    // Changes in win chance show their sign; a tiny change reads as 0%.
    [Theory]
    [InlineData(0.08, "+8%")]
    [InlineData(-0.124, "-12%")]
    [InlineData(0.001, "0%")]
    [InlineData(-1, "-100%")]
    public void ChangesAreSigned(double change, string shown) => Assert.Equal(shown, AdviceText.Change(change));

    // The match stats survive being sent to the overlay.
    [Fact]
    public void TheStatsTravelToTheOverlay()
    {
        var stats = new MatchStats([new MoveStat("Shoot the dealer", true, 0.6, 0.4, "Unlucky")]);
        var back = OverlayMessage.TryParse(OverlayMessage.ForStats(stats).ToLine());
        Assert.Equal(OverlayMessage.StatsType, back!.Type);
        Assert.Equal(stats.Moves, back.Stats!.Moves);
    }
}
