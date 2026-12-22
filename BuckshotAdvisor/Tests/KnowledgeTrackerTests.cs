using BuckshotAdvisor.Core;
using BuckshotAdvisor.Core.Bridge;

namespace BuckshotAdvisor.Tests;

/// <summary>Turning the bridge's event stream into the solver's <see cref="Core.GameState"/> (<see cref="Core.Bridge.KnowledgeTracker"/>).</summary>
public class KnowledgeTrackerTests
{
    private static LoadMessage Load(int live, int blank, int hp = 4) =>
        new(live, blank, hp, hp, hp,
            new() { [Item.MagnifyingGlass] = 1, [Item.Beer] = 1 },
            new() { [Item.Inverter] = 1 });

    private static KnowledgeTracker Replay(params BridgeMessage[] messages)
    {
        var t = new KnowledgeTracker();
        foreach (var m in messages) t.Apply(m);
        return t;
    }

    // A load starts a fresh state, with the player to act.
    [Fact]
    public void LoadGivesAFreshStateWithThePlayerToAct()
    {
        var t = Replay(Load(3, 2));

        Assert.True(t.IsReady);
        Assert.Equal((3, 2, 5), (t.State.Live, t.State.Blank, t.State.Known.Length));
        Assert.Equal(Side.Player, t.State.Turn);
        Assert.Equal(1, t.State.PlayerItems[(int)Item.MagnifyingGlass]);
        Assert.Equal(0.6, t.State.ChanceCurrentLive(), 6);
    }

    // Double or nothing is read from the state snapshot and stays on across loads.
    [Fact]
    public void DoubleOrNothingComesFromTheSnapshotAndLastsAcrossLoads()
    {
        var t = Replay(Load(3, 2), new StateMessage(4, 4, 4, new(), new(), false, false, false, DoubleOrNothing: true));
        Assert.True(t.State.DoubleOrNothing);

        t.Apply(Load(2, 2));
        Assert.True(t.State.DoubleOrNothing);

        var parsed = BridgeJson.Parse("""{"type":"state","playerHp":4,"dealerHp":4,"maxHp":4,"playerItems":{},"dealerItems":{},"playerCuffed":false,"dealerCuffed":false,"sawActive":false,"doubleOrNothing":true}""");
        Assert.True(Assert.IsType<StateMessage>(parsed).DoubleOrNothing);
    }

    // From a real game: 1 live, 4 blank; you hold an inverter and a handsaw, the dealer adrenaline.
    // You shoot him (blank), he shoots himself (the live). The counts now say all blanks, and the
    // advice must be to invert and saw for the kill, not to shoot yourself.
    [Fact]
    public void AfterTheOnlyLiveIsGoneTheAdviceInvertsAndSawsForTheKill()
    {
        var items = new Dictionary<Item, int> { [Item.Inverter] = 1, [Item.Handsaw] = 1 };
        var adrenaline = new Dictionary<Item, int> { [Item.Adrenaline] = 1 };
        var t = Replay(
            new LoadMessage(1, 4, 3, 3, 4, items, adrenaline),
            new ShotMessage(Side.Player, Side.Dealer, Shell.Blank, 0),
            new TurnMessage(Side.Dealer),
            new ShotMessage(Side.Dealer, Side.Dealer, Shell.Live, 1),
            new StateMessage(3, 2, 4, items, adrenaline, false, false, false),
            new TurnMessage(Side.Player));

        Assert.True(t.IsReady);
        Assert.Equal((0, 3), (t.State.Live, t.State.Blank));
        Assert.Equal(1, t.State.PlayerItems[(int)Item.Inverter]);
        Assert.Equal(1, t.State.PlayerItems[(int)Item.Handsaw]);
        var ranked = Recommender.Rank(t.State, new Solver().Analyze(t.State.Clone(), 2000));
        Assert.Equal(new Move(MoveKind.UseItem, Item.Inverter), ranked[0].Move);
        Assert.Equal(1, ranked[0].WinChance, 9);
    }

    // Shell events before any load are ignored.
    [Fact]
    public void ShellEventsBeforeTheFirstLoadAreIgnored()
    {
        var t = Replay(new ShotMessage(Side.Player, Side.Dealer, Shell.Live, 1));
        Assert.False(t.HasLoad);
        Assert.False(t.IsReady);
    }

    // A realistic sequence of shots moves known positions forward and passes the turn.
    [Fact]
    public void ARealisticLoadShiftsPositionsAndPassesTheTurn()
    {
        var t = Replay(
            Load(2, 2),
            // Player: magnifier shows a blank, shoots self (keeps the turn).
            new ItemMessage(Side.Player, Item.MagnifyingGlass),
            new RevealMessage(0, Shell.Blank, Item.MagnifyingGlass),
            new ShotMessage(Side.Player, Side.Player, Shell.Blank, 0));

        Assert.Equal((2, 1), (t.State.Live, t.State.Blank));
        Assert.Equal(Side.Player, t.State.Turn);
        Assert.All(t.State.Known, k => Assert.Equal(ShellKnowledge.Unknown, k));
        Assert.Equal(2.0 / 3, t.State.ChanceCurrentLive(), 6);

        // Player drinks a beer: a live comes out. Then shoots the dealer with a blank.
        t.Apply(new EjectMessage(Side.Player, Shell.Live));
        t.Apply(new ShotMessage(Side.Player, Side.Dealer, Shell.Blank, 0));

        Assert.Equal((1, 0), (t.State.Live, t.State.Blank));
        Assert.Equal(Side.Dealer, t.State.Turn);
        Assert.Equal(1.0, t.State.ChanceCurrentLive(), 6);
        Assert.True(t.IsReady);
    }

    // A shell the phone revealed moves one place forward each time a shell leaves.
    [Fact]
    public void BurnerPhoneRevealMovesForwardAsShellsLeave()
    {
        var t = Replay(
            Load(2, 2),
            new RevealMessage(2, Shell.Live, Item.BurnerPhone),  // third shell is live
            new ShotMessage(Side.Player, Side.Dealer, Shell.Blank, 0));

        // The revealed shell is now second from the front.
        Assert.Equal(ShellKnowledge.Live, t.State.Known[1]);
        Assert.Equal(ShellKnowledge.Unknown, t.State.Known[0]);
        // Front shell: 1 unknown live among 2 unknown shells.
        Assert.Equal(0.5, t.State.ChanceCurrentLive(), 6);
    }

    // An inverter on an unknown shell is remembered until that shell fires.
    [Fact]
    public void InverterOnAnUnknownShellIsTrackedUntilItFires()
    {
        var t = Replay(Load(3, 1), new InvertMessage(Side.Dealer));

        Assert.True(t.State.CurrentInverted);
        Assert.Equal(0.25, t.State.ChanceCurrentLive(), 6);

        // It fires live, so it was originally the one blank: three originals-live remain.
        t.Apply(new ShotMessage(Side.Dealer, Side.Player, Shell.Live, 1));

        Assert.False(t.State.CurrentInverted);
        Assert.Equal((3, 0), (t.State.Live, t.State.Blank));
        Assert.True(t.IsReady);
    }

    // Looking after an inverter corrects the counts for the flipped shell.
    [Fact]
    public void MagnifierAfterAnInverterRecountsTheShell()
    {
        var t = Replay(Load(1, 2), new InvertMessage(Side.Player),
            new RevealMessage(0, Shell.Live, Item.MagnifyingGlass));

        // It shows live now, so it was a blank: 2 live (incl. this one) and 1 blank are left.
        Assert.False(t.State.CurrentInverted);
        Assert.Equal((2, 1), (t.State.Live, t.State.Blank));
        Assert.Equal(ShellKnowledge.Live, t.State.Known[0]);
        Assert.True(t.IsReady);
    }

    // An inverter on a known shell flips what we know about it.
    [Fact]
    public void InverterOnAKnownShellFlipsWhatWeKnow()
    {
        var t = Replay(Load(1, 1),
            new RevealMessage(0, Shell.Blank, Item.MagnifyingGlass),
            new InvertMessage(Side.Player));

        Assert.Equal(ShellKnowledge.Live, t.State.Known[0]);
        Assert.Equal((2, 0), (t.State.Live, t.State.Blank));
        Assert.Equal(1.0, t.State.ChanceCurrentLive(), 6);
    }

    // A cuffed dealer's turn is skipped.
    [Fact]
    public void HandcuffedDealerSkipsTheirTurn()
    {
        var t = Replay(Load(1, 2),
            new ItemMessage(Side.Player, Item.Handcuffs),
            new ShotMessage(Side.Player, Side.Dealer, Shell.Blank, 0));

        Assert.Equal(Side.Player, t.State.Turn);
        Assert.False(t.State.DealerCuffed);
    }

    // No cuffing again while the cuffs from the skipped turn are still on.
    [Fact]
    public void NoCuffingAgainWhileTheSkippedSideStillWearsTheCuffs()
    {
        // You cuff the dealer and hit: he skips his turn, but the cuffs stay on through your next one.
        var t = Replay(Load(3, 1),
            new ItemMessage(Side.Player, Item.Handcuffs),
            new ShotMessage(Side.Player, Side.Dealer, Shell.Live, 0),
            new StateMessage(4, 3, 4, new() { [Item.Handcuffs] = 1 }, new(), false, false, false,
                DealerCuffsOn: true));

        Assert.Equal(Side.Player, t.State.Turn);
        Assert.True(t.State.CuffsOn);
        Assert.DoesNotContain(Solver.LegalMoves(t.State), m => m.WithCuffs || m.Item == Item.Handcuffs);

        // He takes his turn with the cuffs off: they can be used again after that.
        t.Apply(new ShotMessage(Side.Player, Side.Dealer, Shell.Live, 1));
        t.Apply(new StateMessage(4, 2, 4, new() { [Item.Handcuffs] = 1 }, new(), false, false, false));
        Assert.False(t.State.CuffsOn);
    }
    // A state message sets HP, items, cuffs and saw.
    [Fact]
    public void SnapshotsOwnHpItemsCuffsAndSaw()
    {
        var t = Replay(Load(2, 2),
            new ItemMessage(Side.Dealer, Item.Adrenaline, Stolen: Item.Handsaw),
            new StateMessage(3, 4, 4, new() { [Item.Beer] = 1 }, new(), false, true, true));

        Assert.Equal((3, 4), (t.State.PlayerHp, t.State.DealerHp));
        Assert.Equal(0, t.State.PlayerItems[(int)Item.MagnifyingGlass]);
        Assert.True(t.State.DealerCuffed);
        Assert.True(t.State.SawActive);

        t.Apply(new ShotMessage(Side.Dealer, Side.Player, Shell.Live, 2));
        Assert.False(t.State.SawActive);
    }

    // A turn message overrides whose turn the tracker thought it was.
    [Fact]
    public void TurnMessageWins()
    {
        var t = Replay(Load(1, 1), new TurnMessage(Side.Dealer));
        Assert.Equal(Side.Dealer, t.State.Turn);
    }

    // A shell that contradicts what we know marks the tracker out of sync until the next load.
    [Fact]
    public void ContradictionMarksOutOfSyncUntilTheNextLoad()
    {
        var t = Replay(Load(1, 1),
            new RevealMessage(0, Shell.Live, Item.MagnifyingGlass),
            new ShotMessage(Side.Player, Side.Dealer, Shell.Blank, 0));

        Assert.False(t.IsReady);
        Assert.Contains("already known to be Live", t.OutOfSyncReason);

        t.Apply(Load(2, 1));
        Assert.True(t.IsReady);
        Assert.Null(t.OutOfSyncReason);
    }

    // A beer-racked shell whose colour wasn't seen marks the tracker out of sync.
    [Fact]
    public void UnseenEjectMarksOutOfSync()
    {
        var t = Replay(Load(2, 2), new EjectMessage(Side.Dealer, null));
        Assert.False(t.IsReady);
    }

    // More shells of one type than the load had marks it out of sync.
    [Fact]
    public void TooManyOfOneTypeMarksOutOfSync()
    {
        var t = Replay(Load(1, 2),
            new ShotMessage(Side.Player, Side.Dealer, Shell.Live, 1),
            new ShotMessage(Side.Dealer, Side.Player, Shell.Live, 1));

        Assert.False(t.IsReady);
    }

    // The tracked state can be handed to the solver.
    [Fact]
    public void TrackedStateCanBeSolved()
    {
        var t = Replay(Load(2, 1, hp: 2),
            new RevealMessage(0, Shell.Live, Item.MagnifyingGlass),
            new StateMessage(2, 1, 2, new() { [Item.Beer] = 1 }, new(), false, false, false),
            new TurnMessage(Side.Player));

        var best = new Solver().Analyze(t.State)[0];
        Assert.Equal(MoveKind.ShootOpponent, best.Move.Kind);
        Assert.Equal(1.0, best.WinChance, 6);
    }

    // The dealer remembers the cigarettes he last saw, but the game empties his list when it clears the table for a
    // new round. Between loads, and after doubling (where the items stay), he still remembers them.
    [Theory]
    [InlineData(0, 2, 2, false)]  // a new round: only the box just dealt
    [InlineData(1, 2, 2, true)]   // the round's next load
    [InlineData(0, 3, 2, true)]   // doubled, with an item of the player's still there
    [InlineData(0, 2, 3, true)]   // doubled, with one of the dealer's
    [InlineData(null, 2, 2, true)] // a bridge that doesn't say which load it is
    public void ANewRoundMakesTheDealerForgetCigarettes(int? loadIndex, int playerBeers, int dealerBeers, bool remembers)
    {
        Dictionary<Item, int> cigarettes = new() { [Item.Cigarettes] = 1 };
        var t = Replay(
            new LoadMessage(1, 2, 2, 2, 4, new(), cigarettes),
            new StateMessage(2, 2, 4, new(), cigarettes, false, false, false, DoubleOrNothing: true),
            new ShotMessage(Side.Dealer, Side.Player, Shell.Blank, 0));
        Assert.True(t.State.DealerSawCigs);

        t.Apply(new LoadMessage(1, 1, 4, 4, 4, new() { [Item.Beer] = playerBeers }, new() { [Item.Beer] = dealerBeers },
            ItemsPerBox: 2, LoadIndex: loadIndex));

        Assert.Equal(remembers, t.State.DealerSawCigs);
    }
}
