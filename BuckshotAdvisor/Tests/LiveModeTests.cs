using BuckshotAdvisor.Cli;
using BuckshotAdvisor.Core;
using BuckshotAdvisor.Core.Bridge;
using BuckshotAdvisor.Core.Overlay;
using BuckshotAdvisor.Overlay;

namespace BuckshotAdvisor.Tests;

/// <summary>The live session: which status or advice shows for each bridge message (<see cref="Cli.LiveMode"/>).</summary>
public class LiveModeTests
{
    private sealed class RecordingSink : IAdviceSink
    {
        public List<Advice> Advice { get; } = [];
        public List<string> Status { get; } = [];
        public void ShowAdvice(Advice advice) => Advice.Add(advice);
        public void ShowStatus(string message) => Status.Add(message);
        public List<IReadOnlyList<MoveExplanation>> Explained { get; } = [];
        public void ShowExplanations(IReadOnlyList<MoveExplanation> e) => Explained.Add(e);
        /// <summary>The waiver's status and name, as "status|name"; also recorded as the status.</summary>
        public List<string> Waiver { get; } = [];
        public void ShowWaiver(string status, string name) { Status.Add(status); Waiver.Add(status + "|" + name); }
        public List<SoundCue> Cues { get; } = [];
        public void PlayCue(SoundCue cue) => Cues.Add(cue);
        public List<double> Volume { get; } = [];
        public void SetVolume(double volume) => Volume.Add(volume);
        public List<IReadOnlyList<string>> GameUpdated { get; } = [];
        public void ShowGameUpdated(IReadOnlyList<string> missing) => GameUpdated.Add(missing);
        public List<MatchStats> Stats { get; } = [];
        public void ShowMatchStats(MatchStats stats) => Stats.Add(stats);
    }

    // --- The game is newer than the mod --------------------------------------------------------

    // When the game lacks scripts or fields the bridge reads, the "game updated" pop-up shows.
    [Fact]
    public void AGameMissingWhatTheBridgeReadsGetsThePopUp()
    {
        // At the main menu: before any table, as the bridge checks the scripts at start-up.
        var (sink, _) = Play(new HelloMessage(6, "unsupported"), new CompatMessage(["BurnerPhone.gd"]));
        Assert.Equal([["BurnerPhone.gd"]], sink.GameUpdated);
    }

    // The pop-up shows once, however often the bridge repeats it.
    [Fact]
    public void ThePopUpComesOncePerSession()
    {
        // The bridge says it again with each new find and on every reconnect.
        var (sink, _) = Play(new CompatMessage(["BurnerPhone.gd"]), new HelloMessage(6, "singleplayer"),
            new CompatMessage(["BurnerPhone.gd", "RoundManager.endless"]), new CompatMessage(["BurnerPhone.gd", "RoundManager.endless"]));
        Assert.Single(sink.GameUpdated);
    }

    // An empty missing list shows no pop-up.
    [Fact]
    public void NothingMissingNoPopUp()
    {
        var (sink, _) = Play(new HelloMessage(6, "singleplayer"), new CompatMessage([]));
        Assert.Empty(sink.GameUpdated);
    }

    // The pop-up doesn't stop or replace the advice.
    [Fact]
    public void ThePopUpDoesNotTouchTheAdvice()
    {
        var (sink, _) = Play(new HelloMessage(6, "singleplayer"), Load(1, 2), new CompatMessage(["RoundManager.endless"]), PlayerTurn);
        Assert.Single(sink.GameUpdated);
        Assert.Single(sink.Advice);
    }

    // The panel shows the name on the waiver as the player types it.
    [Fact]
    public void TheWaiverShowsTheNameAsItIsTyped()
    {
        var sink = new RecordingSink();
        var live = NewLive(sink);
        live.OnMessage(new HelloMessage(3, "singleplayer"));
        live.OnMessage(new PhaseMessage("Seat"));
        live.OnMessage(new NameMessage("")); // the machine isn't up yet: nothing to fill
        live.OnMessage(new PhaseMessage("Waiver"));
        live.OnMessage(new NameMessage("a"));
        live.OnMessage(new NameMessage("ab"));
        live.OnMessage(new NameMessage("a")); // backspace
        Assert.Equal(["Sign the waiver.|", "Sign the waiver.|a", "Sign the waiver.|ab", "Sign the waiver.|a"], sink.Waiver);

        // GOD has its own moment; back on the waiver, the slots come back with what is typed.
        live.OnMessage(new NameMessage("god"));
        live.OnMessage(new PhaseMessage("God"));
        Assert.Equal("GOD", sink.Status[^1]);
        live.OnMessage(new NameMessage("go"));
        Assert.Equal("GOD", sink.Status[^1]); // no slots under GOD
        live.OnMessage(new PhaseMessage("Waiver"));
        Assert.Equal("Sign the waiver.|go", sink.Waiver[^1]);

        // Signed: the rounds take over and a late name doesn't bring the waiver back.
        live.OnMessage(new PhaseMessage("Rounds"));
        int shown = sink.Waiver.Count;
        live.OnMessage(new NameMessage(""));
        Assert.Equal(shown, sink.Waiver.Count);
        Assert.Equal(StatusText.PhaseStatus("Rounds"), sink.Status[^1]);
    }

    // The name message survives the trip from the bridge to the overlay.
    [Fact]
    public void TheNameSurvivesTheWire()
    {
        var message = Assert.IsType<NameMessage>(BridgeJson.Parse("""{"type":"name","name":"dealer"}"""));
        Assert.Equal("dealer", message.Name);
        var back = OverlayMessage.TryParse(OverlayMessage.ForStatus("Sign the waiver.", "ab").ToLine())!;
        Assert.Equal(("Sign the waiver.", "ab"), (back.Status, back.Name));
        Assert.Null(OverlayMessage.TryParse(OverlayMessage.ForStatus("Waiting...").ToLine())!.Name);
    }

    // The waiver line has room for six letters.
    [Theory]
    [InlineData("", "      ")]
    [InlineData("ab", "AB    ")]
    [InlineData("dealer", "DEALER")]
    [InlineData("toolongname", "TOOLON")]
    [InlineData(null, "      ")]
    public void TheWaiverHasSixSlots(string? name, string slots) => Assert.Equal(slots, AdviceText.WaiverSlots(name));

    /// <summary>A flash ends at once, unless the test keeps its end in <paramref name="flashEnds"/>.</summary>
    private static LiveMode NewLive(RecordingSink sink, List<Action>? later = null, List<Action>? flashEnds = null) =>
        new(sink)
        {
            RunInBackground = later != null ? later.Add : _ => { },
            Schedule = flashEnds != null ? (_, work) => flashEnds.Add(work) : (_, work) => work(),
        };

    // Playing the demo game gives advice on every player turn.
    [Fact]
    public void AdvisesOnEveryPlayerTurnOfTheDemoGame()
    {
        var sink = new RecordingSink();
        var live = NewLive(sink);
        string demo = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "Samples", "demo-game.jsonl");

        foreach (var step in SimulateCommand.Parse(File.ReadLines(demo)).OfType<SimulateCommand.SendStep>())
            live.OnMessage(BridgeJson.Parse(step.Line));

        // Six player turns; the dealer's turns get their own card ("Dealer's turn..." and your chance), not advice.
        var advice = sink.Advice.Where(a => !a.DealerPlaying).ToList();
        Assert.Equal(6, advice.Count);
        Assert.All(advice, a => Assert.Equal(Side.Player, a.Turn));
        Assert.All(sink.Advice.Where(a => a.DealerPlaying), a => Assert.Equal(Side.Dealer, a.Turn));
        // After the magnifier showed a blank, the chambered shell is known.
        Assert.Equal(0.0, advice[1].ChanceLive, 6);
        Assert.Contains(sink.Status, s => s.StartsWith("New load: 3 live"));
        Assert.DoesNotContain(sink.Status, s => s.StartsWith("Shells don't add up"));
    }

    private static LoadMessage Load(int live, int blank) => new(live, blank, 2, 2, 4,
        new() { [Item.MagnifyingGlass] = 1 }, new());

    private static readonly TurnMessage PlayerTurn = new(Side.Player);

    // Joining mid-load (no load seen yet), it waits instead of advising.
    [Fact]
    public void WaitsQuietlyWhenTheGameIsAlreadyMidLoad()
    {
        var sink = new RecordingSink();
        var live = NewLive(sink);
        live.OnMessage(new HelloMessage(1, "singleplayer"));
        live.OnMessage(PlayerTurn);

        Assert.Empty(sink.Advice);
        Assert.Empty(sink.Status);
    }

    // Blind mode keeps the shell counts on the "New load" line: the game shows them too.
    [Fact]
    public void BlindModeKeepsTheCountsOfANewLoad()
    {
        var sink = new RecordingSink();
        var live = NewLive(sink);
        live.OnMessage(new HelloMessage(1, "singleplayer"));
        live.SetBlind(true);
        live.OnMessage(Load(1, 2));
        Assert.Equal("New load: 1 live, 2 blank.", sink.Status[^1]);
    }

    // The first advice of a load comes once the shotgun is back on the table.
    [Fact]
    public void AdvisesTheFirstTurnOnceTheShotgunIsBackOnTheTable()
    {
        var sink = new RecordingSink();
        var live = NewLive(sink);
        live.OnMessage(new HelloMessage(1, "singleplayer"));
        live.OnMessage(Load(1, 2));
        live.OnMessage(new PhaseMessage("Loading"));
        Assert.Empty(sink.Advice); // the dealer is still loading the shells just counted
        Assert.Equal(["New load: 1 live, 2 blank.", "The dealer is loading the shotgun..."], sink.Status);

        live.OnMessage(PlayerTurn);
        var first = Assert.Single(sink.Advice);
        Assert.Equal((1, 2), (first.Live, first.Blank));

        // The turn signal for the same position doesn't repeat it...
        live.OnMessage(PlayerTurn);
        Assert.Single(sink.Advice);

        // ...but the next load's turn advises again, even when it looks the same.
        live.OnMessage(Load(1, 2));
        live.OnMessage(PlayerTurn);
        Assert.Equal(2, sink.Advice.Count);
    }

    /// <summary>A load the search can't finish in its time: 8 shells, full trays on both sides.</summary>
    private static LoadMessage HardLoad() => new(4, 4, 4, 4, 4,
        new() { [Item.MagnifyingGlass] = 2, [Item.Handsaw] = 2, [Item.Beer] = 2, [Item.Handcuffs] = 1, [Item.Cigarettes] = 1 },
        new() { [Item.MagnifyingGlass] = 2, [Item.Handsaw] = 2, [Item.Beer] = 2, [Item.Handcuffs] = 1, [Item.Cigarettes] = 1 });

    // The search starts at the load, so the advice is ready when the turn comes.
    [Fact]
    public void TheSearchStartsBeforeTheShotgunIsBackSoTheAdviceIsNotLate()
    {
        var sink = new RecordingSink();
        var live = NewLive(sink);
        live.OnMessage(HardLoad());
        // The dealer loads, the camera moves: the game takes longer than the search over this.
        Thread.Sleep(LiveMode.SolveBudgetMs + 300);

        var clock = System.Diagnostics.Stopwatch.StartNew();
        live.OnMessage(PlayerTurn);
        clock.Stop();

        var advice = Assert.Single(sink.Advice);
        Assert.NotNull(advice.Best);
        Assert.True(clock.ElapsedMilliseconds < LiveMode.SolveBudgetMs / 2,
            $"the advice took {clock.ElapsedMilliseconds} ms after the turn began");
    }

    // An early search for a position that has since changed is thrown away.
    [Fact]
    public void AnEarlySearchForAnOlderPositionIsNotUsed()
    {
        var sink = new RecordingSink();
        var live = NewLive(sink);
        live.OnMessage(Load(1, 2));
        // The position changes before the turn comes (a shell racked out): the advice is for the new one.
        live.OnMessage(new ShotMessage(Side.Player, Side.Player, Shell.Blank, 0));
        live.OnMessage(PlayerTurn);

        Assert.Equal((1, 1), (Assert.Single(sink.Advice).Live, sink.Advice[0].Blank));
    }

    // After you act and keep the turn, new advice follows.
    [Fact]
    public void AdvisesAgainAfterYouActAndKeepTheTurn()
    {
        var sink = new RecordingSink();
        var live = NewLive(sink);
        live.OnMessage(Load(1, 2));
        live.OnMessage(PlayerTurn);
        live.OnMessage(new ShotMessage(Side.Player, Side.Player, Shell.Blank, 0));
        live.OnMessage(PlayerTurn);

        Assert.Equal(2, sink.Advice.Count);
        Assert.Equal((1, 1), (sink.Advice[1].Live, sink.Advice[1].Blank));
    }

    // Back at the menu, the old match replayed on reconnect is ignored.
    [Fact]
    public void BackAtTheMenuItWaitsAndIgnoresTheReplayedOldMatch()
    {
        var sink = new RecordingSink();
        var live = NewLive(sink);
        live.OnMessage(new HelloMessage(1, "singleplayer"));
        live.OnMessage(Load(1, 2));
        live.OnMessage(PlayerTurn);
        Assert.Single(sink.Advice);

        // Back at the main menu, the bridge says "unsupported" and then replays the old load.
        live.OnMessage(new HelloMessage(1, "unsupported"));
        live.OnMessage(Load(1, 2));
        live.OnMessage(PlayerTurn);

        Assert.Single(sink.Advice);
        Assert.Equal(StatusText.WaitingForGame, sink.Status[^1]);

        // A new singleplayer game advises again.
        live.OnMessage(new HelloMessage(1, "singleplayer"));
        live.OnMessage(Load(2, 2));
        live.OnMessage(PlayerTurn);
        Assert.Equal(2, sink.Advice.Count);
        Assert.Equal((2, 2), (sink.Advice[1].Live, sink.Advice[1].Blank));
    }

    // The splash: the maker's name and "Loading..." on their own lines, the thanks line under them.
    [Fact]
    public void TheSplashThanksThePlayerUnderTheMakersName()
    {
        var sink = new RecordingSink();
        var live = NewLive(sink);
        live.OnMessage(new HelloMessage(2, "unsupported"));
        live.OnMessage(new PhaseMessage("Splash"));
        Assert.Equal(StatusText.SplashStatus, sink.Status[^1]);
        Assert.Equal(("Buckshot Advisor by Møth.\nLoading...", StatusText.ThanksLine), AdviceText.SplitThanks(sink.Status[^1]));
        live.OnMessage(new PhaseMessage("Menu"));
        Assert.Equal(StatusText.MenuStatus, sink.Status[^1]);
    }

    // Each intro phase shows its status line, up to the first turn.
    [Fact]
    public void WalksThePlayerThroughTheIntroUntilTheFirstTurn()
    {
        var sink = new RecordingSink();
        var live = NewLive(sink);

        // The main menu says hello "unsupported"; its phase must still get through.
        live.OnMessage(new HelloMessage(2, "unsupported"));
        live.OnMessage(new PhaseMessage("Splash"));
        Assert.Equal(StatusText.SplashStatus, sink.Status[^1]);
        live.OnMessage(new PhaseMessage("Menu"));
        Assert.Equal("Waiting for a singleplayer game...", sink.Status[^1]);

        live.OnMessage(new HelloMessage(2, "singleplayer"));
        foreach (var (phase, status) in new[]
        {
            ("Pills", "Take the pills (or not), get yourself ready, then go through the door."),
            ("PillsTaken", "LET IT RIDE!!!"),
            ("Door", "Get yourself ready, then go through the door."),
            ("Hallway", "Build up some courage, then go through the next door."),
            ("Seat", "Steady your nerves."), // the walking line goes after a moment (here at once)
            ("WaiverOffered", "Pick up the waiver."),
            ("Waiver", "Sign the waiver."),
            ("God", "GOD"),
            ("Rounds", "Looking at the rounds and health..."),
            ("Items", "New items. Take your items from the box."),
            ("Rounds", "Looking at the rounds and health..."),
        })
        {
            live.OnMessage(new PhaseMessage(phase));
            Assert.Equal(status, sink.Status[^1]);
        }
        Assert.Equal([SoundCue.God], sink.Cues); // the hum, once

        live.OnMessage(new VolumeMessage(0.6)); // the game's volume, for the sounds
        Assert.Equal([0.6], sink.Volume);

        live.OnMessage(Load(1, 2));
        Assert.Equal("New load: 1 live, 2 blank.", sink.Status[^1]);
        live.OnMessage(new PhaseMessage("Loading"));
        Assert.Equal("The dealer is loading the shotgun...", sink.Status[^1]);
        Assert.Empty(sink.Advice);

        // Once the shotgun is back the advice takes over: "Table" adds nothing.
        int shown = sink.Status.Count;
        live.OnMessage(new PhaseMessage("Table"));
        live.OnMessage(PlayerTurn);
        Assert.Equal(shown, sink.Status.Count);
        Assert.Single(sink.Advice);
    }

    // Phases with no status line leave the panel as it is.
    [Theory]
    [InlineData("Table")]
    [InlineData("Bathtub")]
    [InlineData("door")]
    [InlineData("")]
    [InlineData(null)]
    public void PhasesWithNothingToSayAreIgnored(string? phase)
    {
        var sink = new RecordingSink();
        var live = NewLive(sink);
        live.OnMessage(new HelloMessage(2, "singleplayer"));
        live.OnMessage(new PhaseMessage(phase!));

        Assert.Empty(sink.Status);
        Assert.Null(StatusText.PhaseStatus(phase));
    }

    // Phase messages don't change the tracked game.
    [Fact]
    public void PhasesDoNotDisturbTheGame()
    {
        var sink = new RecordingSink();
        var live = NewLive(sink);
        live.OnMessage(new HelloMessage(2, "singleplayer"));
        live.OnMessage(Load(1, 2));
        live.OnMessage(new PhaseMessage("Loading"));
        live.OnMessage(new PhaseMessage("Table"));
        live.OnMessage(PlayerTurn);
        live.OnMessage(new ShotMessage(Side.Player, Side.Player, Shell.Blank, 0));
        live.OnMessage(PlayerTurn);

        Assert.Equal(2, sink.Advice.Count);
        Assert.DoesNotContain(sink.Status, s => s.StartsWith("Error") || s.StartsWith("Shells don't add up"));
    }

    // Status lines are worded like the game talks, not like a program.
    [Fact]
    public void StatusLinesSoundLikeTheGameNotABot()
    {
        var sink = new RecordingSink();
        var live = NewLive(sink);
        live.OnMessage(new HelloMessage(1, "unsupported"));
        live.OnMessage(new PhaseMessage("Menu"));
        live.OnMessage(new HelloMessage(1, "singleplayer"));
        foreach (var phase in new[] { "Door", "Seat", "Waiver", "Rounds", "Items" })
            live.OnMessage(new PhaseMessage(phase));
        live.OnMessage(PlayerTurn);
        live.OnMessage(Load(1, 1));
        live.OnMessage(new PhaseMessage("Loading"));
        live.OnMessage(PlayerTurn);
        live.OnMessage(new RevealMessage(0, Shell.Live, Item.MagnifyingGlass));
        live.OnMessage(new ShotMessage(Side.Player, Side.Dealer, Shell.Blank, 0)); // contradicts the reveal

        Assert.NotEmpty(sink.Status);
        Assert.All(sink.Status, s =>
        {
            Assert.DoesNotMatch(@"\b(I|I'm|I've|we|joined|connected)\b", s);
            Assert.Equal(s.Trim(), s);
        });
    }

    private static LoadMessage Load(int live, int blank, int playerHp, int dealerHp) =>
        new(live, blank, playerHp, dealerHp, 4, new(), new());

    // The bridge sends the new health before the shot that changed it.
    private static StateMessage Health(int playerHp, int dealerHp) =>
        new(playerHp, dealerHp, 4, new(), new(), false, false, false);

    // On the way to the table, "Walking to the table..." goes after a moment; "Steady your nerves." stays.
    [Fact]
    public void TheWalkingLineGoesAfterAMoment()
    {
        var sink = new RecordingSink();
        var later = new List<Action>();
        var live = NewLive(sink, flashEnds: later);
        live.OnMessage(new HelloMessage(2, "singleplayer"));
        live.OnMessage(new PhaseMessage("Seat"));
        Assert.Equal(StatusText.SeatStatus, sink.Status[^1]);
        later.ForEach(work => work()); // SeatWalkTime later
        Assert.Equal(StatusText.SeatSettledStatus, sink.Status[^1]);

        // The waiver came first: the walking line doesn't come back over it.
        later.Clear();
        live.OnMessage(new PhaseMessage("Seat"));
        live.OnMessage(new PhaseMessage("WaiverOffered"));
        later.ForEach(work => work());
        Assert.Equal("Pick up the waiver.", sink.Status[^1]);
    }

    private static (RecordingSink Sink, LiveMode Live) Play(params BridgeMessage[] script)
    {
        var sink = new RecordingSink();
        var live = NewLive(sink);
        foreach (var message in script) live.OnMessage(message);
        return (sink, live);
    }

    // Winning a round never shows "dealer's turn".
    [Fact]
    public void WinningARoundNeverSaysItIsTheDealersTurn()
    {
        var (sink, _) = Play(
            new HelloMessage(2, "singleplayer"),
            Load(3, 0, 2, 2),
            new PhaseMessage("Loading"),
            new PhaseMessage("Table"),
            PlayerTurn,
            Health(2, 1), new ShotMessage(Side.Player, Side.Dealer, Shell.Live, 1),
            Health(1, 1), new ShotMessage(Side.Dealer, Side.Player, Shell.Live, 1),
            PlayerTurn,
            Health(1, 0), new ShotMessage(Side.Player, Side.Dealer, Shell.Live, 1), // the dealer is dead
            new PhaseMessage("RoundWon", 1),
            PlayerTurn, // stale: nothing to advise
            new PhaseMessage("Rounds"),
            new PhaseMessage("Items"),
            Load(1, 2, 4, 4),
            new PhaseMessage("Loading"),
            new PhaseMessage("Table"),
            PlayerTurn);

        Assert.Equal(
        new string[]
        {
            "New load: 3 live, 0 blank.",
            "The dealer is loading the shotgun...",
            "Round 1 won. On to round 2.",
            "Looking at the rounds and health...",
            StatusText.FirstBoxStatus,
            "New load: 1 live, 2 blank.",
            "The dealer is loading the shotgun...",
        }, sink.Status);
        // First turn, the dealer's turn card (2 live left), the turn after his shot, round 2.
        Assert.Equal([false, true, false, false], sink.Advice.Select(a => a.DealerPlaying));
        Assert.Equal((2, 0), (sink.Advice[1].Live, sink.Advice[1].Blank));
        Assert.Equal((1, 2), (sink.Advice[^1].Live, sink.Advice[^1].Blank));
    }

    // After the dealer uses an item, his card is worked out again once his new tray and health come in.
    [Fact]
    public void TheDealersCardCatchesUpWithHisTrayAfterAnItem()
    {
        var cigarettes = new Dictionary<Item, int> { [Item.Cigarettes] = 1 };
        var (sink, _) = Play(
            new HelloMessage(2, "singleplayer"),
            new LoadMessage(2, 2, 3, 2, 4, new(), cigarettes),
            new PhaseMessage("Loading"),
            new PhaseMessage("Table"),
            PlayerTurn,
            Health(3, 2) with { DealerItems = cigarettes },
            new ShotMessage(Side.Player, Side.Dealer, Shell.Blank, 1),   // his turn: his card
            new ItemMessage(Side.Dealer, Item.Cigarettes),               // sent before his tray changes
            Health(3, 2),                                                // the cigarettes are gone
            Health(3, 3));                                               // and he healed

        var cards = sink.Advice.Where(a => a.DealerPlaying).ToList();
        // His shot's card (the item line changes nothing yet), then the tray without cigarettes, then healed.
        Assert.Equal(3, cards.Count);
        Assert.Equal([2, 2, 3], cards.Select(c => c.DealerHp));
        Assert.True(cards[1].Options[0].WinChance > cards[0].Options[0].WinChance); // he spent a cigarette
        Assert.True(cards[2].Options[0].WinChance < cards[1].Options[0].WinChance); // and healed with it
    }

    // The dealer's phone in double or nothing changes what he knows and his tray: one new card for
    // both, from the state line, also when he steals the phone.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheDealersPhoneRedrawsHisCardOnce(bool stolen)
    {
        var phone = new Dictionary<Item, int> { [Item.BurnerPhone] = 1 };
        var adrenaline = new Dictionary<Item, int> { [Item.Adrenaline] = 1 };
        var before = Health(3, 3) with
        {
            DoubleOrNothing = true,
            PlayerItems = stolen ? phone : new(),
            DealerItems = stolen ? adrenaline : phone,
            // Only with the trays does the advice count what his phone told him.
            PlayerTray = stolen ? [Item.BurnerPhone] : [],
            DealerTray = [stolen ? Item.Adrenaline : Item.BurnerPhone],
        };
        var after = Health(3, 3) with { DoubleOrNothing = true, PlayerTray = [], DealerTray = [] };
        BridgeMessage[] script =
        [
            new HelloMessage(2, "singleplayer"),
            new LoadMessage(2, 3, 3, 3, 4, before.PlayerItems, before.DealerItems),
            new PhaseMessage("Loading"),
            new PhaseMessage("Table"),
            before,
            PlayerTurn,
            new ShotMessage(Side.Player, Side.Dealer, Shell.Blank, 1),
            stolen ? new ItemMessage(Side.Dealer, Item.Adrenaline, Item.BurnerPhone) : new ItemMessage(Side.Dealer, Item.BurnerPhone),
        ];
        int Cards(params BridgeMessage[] messages) => Play(messages).Sink.Advice.Count(a => a.DealerPlaying);

        Assert.Equal(1, Cards(script));             // only the card from the player's shot
        Assert.Equal(2, Cards([.. script, after])); // one more once his tray is in
    }

    // A health drop before a dealer's shot doesn't redraw his card for a half-told shot. (The shot that
    // follows hands the turn back, so his first card is the only one.)
    [Fact]
    public void ADealersShotRedrawsHisCardOnceNotOnItsHealthLine()
    {
        var (sink, _) = Play(
            new HelloMessage(2, "singleplayer"),
            Load(3, 2, 3, 3),
            new PhaseMessage("Loading"),
            new PhaseMessage("Table"),
            PlayerTurn,
            new ShotMessage(Side.Player, Side.Dealer, Shell.Blank, 1),
            Health(2, 3), new ShotMessage(Side.Dealer, Side.Player, Shell.Live, 1));

        Assert.Equal(1, sink.Advice.Count(a => a.DealerPlaying));
    }

    // With a side at 0 HP, no advice or "dealer's turn" shows, even from a bridge without phases.
    [Fact]
    public void NoAdviceOrDealersTurnOnceSomeoneIsAtZeroEvenWithoutAPhase()
    {
        // An older bridge that sends no match phases.
        var (sink, _) = Play(
            Load(2, 1, 1, 2),
            PlayerTurn,
            Health(0, 2), new ShotMessage(Side.Player, Side.Player, Shell.Live, 1),
            PlayerTurn);

        Assert.Single(sink.Advice);
        Assert.DoesNotContain(sink.Status, s => s.StartsWith("Dealer's turn"));
    }

    // Dying in round 1 or 2 and being revived shows the right lines.
    [Fact]
    public void DyingInARoundAndComingBack()
    {
        var (sink, _) = Play(
            new HelloMessage(2, "singleplayer"),
            Load(1, 1, 1, 2),
            new PhaseMessage("Table"),
            PlayerTurn,
            Health(1, 2), new ShotMessage(Side.Player, Side.Player, Shell.Blank, 0),
            PlayerTurn,
            Health(0, 2), new ShotMessage(Side.Player, Side.Player, Shell.Live, 1),
            new PhaseMessage("Died", 2),
            new HelloMessage(2, "unsupported"), // the death scene: no table for a moment
            new HelloMessage(2, "singleplayer"),
            new PhaseMessage("Revived", 2),
            new PhaseMessage("Hallway"),
            new PhaseMessage("Seat"),
            new PhaseMessage("Rounds"),
            Load(2, 2, 4, 4),
            PlayerTurn);

        Assert.Equal(
        new string[]
        {
            "New load: 1 live, 1 blank.",
            "You died.",
            "The defibrillator brought you back. Move through the door for another go at round 2.",
            "Build up some courage, then go through the next door.",
            "Steady your nerves.\nWalking to the table...",
            "Steady your nerves.",
            "Looking at the rounds and health...",
            "New load: 2 live, 2 blank.",
        }, sink.Status);
        Assert.Equal(3, sink.Advice.Count);
    }

    // A lost match stays on screen until the menu.
    [Fact]
    public void LosingTheMatchStaysOnScreenUntilTheMenu()
    {
        var (sink, _) = Play(
            new HelloMessage(2, "singleplayer"),
            Load(1, 0, 1, 1),
            Health(0, 1), new ShotMessage(Side.Player, Side.Player, Shell.Live, 1),
            new PhaseMessage("Lost"),
            new HelloMessage(2, "unsupported")); // the game moves on to its last scene

        Assert.Equal("You died.", sink.Status[^1]);
        Assert.DoesNotContain(StatusText.WaitingForGame, sink.Status);
    }

    // The first item box of a round says to take your items.
    [Fact]
    public void TheFirstBoxOfARoundIsTakeYourItems()
    {
        var (sink, _) = Play(
            new HelloMessage(2, "singleplayer"),
            new PhaseMessage("RoundWon", 1),
            new PhaseMessage("Rounds"),
            new PhaseMessage("Items"),
            new PhaseMessage("God"),
            new PhaseMessage("Items"),
            new PhaseMessage("Reload"),
            new PhaseMessage("Items"));

        Assert.Equal(
        new string[]
        {
            "Round 1 won. On to round 2.",
            "Looking at the rounds and health...",
            StatusText.FirstBoxStatus,
            "GOD",
            StatusText.FirstBoxStatus,
            "Out of shells. A new load is coming...",
            "New items. Take your items from the box.",
        }, sink.Status);
    }

    // With every slot full, the panel says so until the box is done.
    [Fact]
    public void AFullTableSaysOutOfSpaceUntilTheBoxIsDone()
    {
        var (sink, _) = Play(
            new HelloMessage(2, "singleplayer"),
            new PhaseMessage("Items"),
            new PhaseMessage("ItemsFull"),
            new PhaseMessage("Charges"),
            new PhaseMessage("RoundWon", 1),
            new PhaseMessage("Items"),
            new PhaseMessage("ItemsFull"),
            new PhaseMessage("Items"));

        Assert.Equal(
        new string[]
        {
            "New items. Take your items from the box.",
            "Out of space. The rest stays in the box.",
            "Checking the health...",
            "Round 1 won. On to round 2.",
            StatusText.FirstBoxStatus,
            "Out of space. The rest stays in the box.",
            StatusText.FirstBoxStatus, // still the first box of the round
        }, sink.Status);
    }

    // Out of space with an item still in the box: the count gives way to the out-of-space line and
    // doesn't come back, not even for the refused grab, and there's no "Hold on..." after it.
    [Fact]
    public void OutOfSpaceReplacesTheCountUntilTheHealthCounter()
    {
        var (sink, _) = Play(
            new HelloMessage(2, "singleplayer"),
            new PhaseMessage("Items"), new PicksMessage("0/3"), new PicksMessage("1/3"), new PicksMessage("2/3"),
            new PhaseMessage("ItemsFull"),
            new PicksMessage("3/3"), // the refused grab
            new PicksMessage(""),    // the box is put away
            new PhaseMessage("Charges"));

        Assert.Equal(
        new string[]
        {
            "New items. Take your items from the box.",
            "New items. Take your items from the box.\n0 of 3 picked.",
            "New items. Take your items from the box.\n1 of 3 picked.",
            "New items. Take your items from the box.\n2 of 3 picked.",
            "Out of space. The rest stays in the box.",
            "Checking the health...",
        }, sink.Status);
    }

    // What the bridge sends across round wins: the win holds until the next round's health
    // counter, the sweep of the last round's items off the table, or its box (the shells left in
    // the gun don't count as a "Table"), the gun running dry
    // mid-round is a "Reload", and the last round warns before its box.
    [Fact]
    public void EachRoundWonIsFollowedByTakeYourItems()
    {
        var (sink, _) = Play(
            new HelloMessage(2, "singleplayer"),
            Load(2, 1, 3, 1),
            new PhaseMessage("Table"),
            PlayerTurn,
            Health(3, 0), new ShotMessage(Side.Player, Side.Dealer, Shell.Live, 1),
            new PhaseMessage("RoundWon", 1),
            new PhaseMessage("ClearingTable"),
            new PhaseMessage("Items"),
            Load(1, 1, 4, 4),
            new PhaseMessage("Loading"),
            new PhaseMessage("Table"),
            PlayerTurn,
            new ShotMessage(Side.Player, Side.Player, Shell.Blank, 0),
            PlayerTurn,
            Health(4, 3), new ShotMessage(Side.Player, Side.Dealer, Shell.Live, 1),
            new PhaseMessage("Reload"),
            new PhaseMessage("Items"),
            Load(1, 0, 4, 1),
            new PhaseMessage("Loading"),
            new PhaseMessage("Table"),
            PlayerTurn,
            Health(4, 0), new ShotMessage(Side.Player, Side.Dealer, Shell.Live, 1),
            new PhaseMessage("RoundWon", 2),
            new PhaseMessage("FinalRound"),
            new PhaseMessage("Items"));

        Assert.Equal(
        new string[]
        {
            "New load: 2 live, 1 blank.",
            "Round 1 won. On to round 2.",
            "Clearing the table...",
            StatusText.FirstBoxStatus,
            "New load: 1 live, 1 blank.",
            "The dealer is loading the shotgun...",
            "Out of shells. A new load is coming...",
            "New items. Take your items from the box.",
            "New load: 1 live, 0 blank.",
            "The dealer is loading the shotgun...",
            "Round 2 won. On to round 3.",
            "Final round. At 2 health or less the defibrillator is cut: no more healing.",
            StatusText.FirstBoxStatus,
        }, sink.Status);
    }

    // The lines from the final round through the cash and back to the menu.
    [Fact]
    public void FromTheFinalRoundToTheCashAndBackToTheMenu()
    {
        var (sink, _) = Play(
            new HelloMessage(2, "singleplayer"),
            new PhaseMessage("FinalRound"),
            new PhaseMessage("Items"),
            Load(1, 0, 4, 1),
            new PhaseMessage("Table"),
            PlayerTurn,
            Health(4, 0), new ShotMessage(Side.Player, Side.Dealer, Shell.Live, 1),
            new PhaseMessage("Won"),
            PlayerTurn,
            new PhaseMessage("DoubleOrNothing"),
            new PhaseMessage("CashOut"),
            new PhaseMessage("Savor"),
            new PhaseMessage("Ending"),
            new HelloMessage(2, "unsupported"),
            new PhaseMessage("Menu"));

        Assert.Equal(
        new string[]
        {
            "Final round. At 2 health or less the defibrillator is cut: no more healing.",
            "New items. Take your items from the box.",
            "New load: 1 live, 0 blank.",
            "You beat the dealer. Nice.",
            "Double or nothing? Your call.",
            "Open the briefcase to take the cash.",
            "Savor it.",
            "You made it out with the cash. Well played. Recap: you followed the advice on\u20281 of 1 moves."
                + "\n\nYou\nLucky 0\nUnlucky 0\n\nDealer\nLucky 0\nUnlucky 0",
            StatusText.MenuStatus,
        }, sink.Status);
        Assert.Single(sink.Advice);
    }

    // Over a million, cashing out points out the 1000K achievement unless the player has it.
    [Theory]
    [InlineData(560_000L, null, null)]
    [InlineData(1_000_000L, null, null)] // the game wants more than 1,000,000
    [InlineData(1_120_000L, true, null)] // Steam says they have it
    [InlineData(1_120_000L, false, "Cash out now for \"1000K\".\n(Steam achievement)")]
    [InlineData(1_120_000L, null, "Cash out now for \"1000K\", if you don't have it.\n(Steam achievement)")]
    public void PointsOutTheMillionCashOutAchievement(long cash, bool? has, string? note)
    {
        var achieved = new Dictionary<string, bool> { [Achievements.Cash70K] = true };
        if (has is { } h) achieved[Achievements.Million1000K] = h;
        var (sink, _) = Play(
            new HelloMessage(9, "singleplayer"),
            new PhaseMessage("DoubleOrNothing", Cash: cash, Achieved: achieved),
            new PhaseMessage("CashOut"));

        string ask = StatusText.PhaseStatus("DoubleOrNothing")!;
        Assert.Equal(AdviceText.WithNote(ask, note), sink.Status[^2]);
        Assert.Equal(StatusText.PhaseStatus("CashOut"), sink.Status[^1]); // gone with the next step
    }

    // Going again over a million warns that "Know When To Quit" is at stake.
    [Fact]
    public void GoingAgainOverAMillionPutsKnowWhenToQuitOnTheLine()
    {
        var answers = new Dictionary<string, bool> { [Achievements.Million1000K] = true, [Achievements.KnowWhenToQuit] = false };
        var (sink, _) = Play(
            new HelloMessage(9, "singleplayer"),
            new PhaseMessage("DoubleOrNothing", Cash: 1_120_000, Doubled: true, Achieved: answers),
            new PhaseMessage("Rounds"),
            new PhaseMessage("Items"),
            new PhaseMessage("RoundWon", 1),
            new PhaseMessage("RoundWon", 2),
            new PhaseMessage("Won"));

        string quit = "\"Know When To Quit\".\n(Steam achievement)";
        Assert.Equal(AdviceText.WithNote(StatusText.PhaseStatus("Rounds")!, "Lose a round for " + quit), sink.Status[^5]);
        Assert.Equal(StatusText.PhaseStatus("Items"), sink.Status[^4]);
        Assert.Equal(AdviceText.WithNote(StatusText.PhaseStatus("RoundWon", 1)!, "Lose round 2 for " + quit), sink.Status[^3]);
        Assert.Equal(AdviceText.WithNote(StatusText.PhaseStatus("RoundWon", 2)!, "Lose round 3 for " + quit), sink.Status[^2]);
        Assert.Equal(StatusText.PhaseStatus("Won"), sink.Status[^1]);
    }

    // Cashing out over a million puts no achievement at risk.
    [Fact]
    public void CashingOutOverAMillionPutsNothingOnTheLine()
    {
        var answers = new Dictionary<string, bool> { [Achievements.Million1000K] = false, [Achievements.KnowWhenToQuit] = false };
        var (sink, _) = Play(
            new HelloMessage(9, "singleplayer"),
            new PhaseMessage("DoubleOrNothing", Cash: 1_120_000, Doubled: true, Achieved: answers),
            new PhaseMessage("CashOut"),
            new PhaseMessage("RoundWon", 1));
        Assert.Equal(StatusText.PhaseStatus("RoundWon", 1), sink.Status[^1]);
    }

    // A bridge too old to read achievements gives no notes.
    [Fact]
    public void PointsOutWhatTheShotgunCanEarnOnThePlayersTurn()
    {
        var answers = new Dictionary<string, bool>
        {
            [Achievements.BronzeGates] = true, [Achievements.CoinFlip] = true, [Achievements.FullHouse] = true,
            [Achievements.Why] = false, [Achievements.GoingOutWithStyle] = true,
        };
        var (sink, _) = Play(
            new HelloMessage(10, "singleplayer"),
            new PhaseMessage("Table", Achieved: answers),
            Load(1, 2),
            PlayerTurn,
            new ItemMessage(Side.Player, Item.MagnifyingGlass),
            new RevealMessage(0, Shell.Live, Item.MagnifyingGlass),
            PlayerTurn);

        var mine = sink.Advice.Where(a => a.Turn == Side.Player).ToList();
        Assert.Equal("Use the magnifying glass, then shoot yourself with a live round for \"Why?\".\n(Steam achievement)", mine[0].Note);
        Assert.Equal("Shoot yourself now for \"Why?\".\n(Steam achievement)", mine[^1].Note);
    }

    // Items used count toward the hints until the turn is over.
    [Fact]
    public void ItemsUsedCountUntilTheTurnIsOver()
    {
        var answers = new Dictionary<string, bool> { [Achievements.GoingOutWithStyle] = false };
        var (sink, _) = Play(
            new HelloMessage(10, "singleplayer"),
            new PhaseMessage("Table", Achieved: answers),
            new LoadMessage(3, 3, 3, 3, 4, new(), new()),
            PlayerTurn,
            new ItemMessage(Side.Player, Item.Handsaw),
            PlayerTurn,
            new ShotMessage(Side.Player, Side.Dealer, Shell.Blank, 0),
            new ShotMessage(Side.Dealer, Side.Player, Shell.Blank, 0),
            new ShotMessage(Side.Dealer, Side.Dealer, Shell.Blank, 0),
            new ShotMessage(Side.Dealer, Side.Player, Shell.Live, 1),
            PlayerTurn);

        var mine = sink.Advice.Where(a => a.Turn == Side.Player && !a.DealerPlaying).ToList();
        Assert.Contains("Shoot yourself with a live round for \"Going Out With Style!\"", mine[1].Note);
        Assert.DoesNotContain("Going Out With Style!", mine[^1].Note ?? ""); // a new turn, no saw
    }

    // From a bridge that sends the game's count, the items used last only as long as the game says:
    // a turn kept after shooting a cuffed dealer keeps them, a count of 0 starts over.
    [Fact]
    public void TheGamesOwnCountSaysWhenTheTurnStartsOver()
    {
        var answers = new Dictionary<string, bool> { [Achievements.GoingOutWithStyle] = false };
        var (sink, live) = Play(
            new HelloMessage(LiveMode.UsedCountBridgeVersion, "singleplayer"),
            new PhaseMessage("Table", Achieved: answers),
            new LoadMessage(3, 3, 3, 3, 4, new() { [Item.Handcuffs] = 1, [Item.Handsaw] = 1 }, new()),
            new TurnMessage(Side.Player, UsedThisTurn: 0),
            new ItemMessage(Side.Player, Item.Handcuffs),
            new ItemMessage(Side.Player, Item.Handsaw),
            new StateMessage(3, 3, 4, new(), new(), false, true, true),
            new TurnMessage(Side.Player, UsedThisTurn: 2),
            new ShotMessage(Side.Player, Side.Dealer, Shell.Blank, 0), // the dealer is cuffed: the player goes again
            new StateMessage(3, 3, 4, new(), new(), false, false, false),
            new TurnMessage(Side.Player, UsedThisTurn: 2));
        var mine = sink.Advice.Where(a => a.Turn == Side.Player && !a.DealerPlaying).ToList();
        Assert.Contains("Going Out With Style!", mine[^1].Note ?? ""); // the game still counts the saw

        live.OnMessage(new ShotMessage(Side.Player, Side.Dealer, Shell.Blank, 0));
        live.OnMessage(new ShotMessage(Side.Dealer, Side.Player, Shell.Blank, 0));
        live.OnMessage(new ShotMessage(Side.Dealer, Side.Dealer, Shell.Blank, 0));
        live.OnMessage(new TurnMessage(Side.Player, UsedThisTurn: 0));
        Assert.DoesNotContain("Going Out With Style!", sink.Advice[^1].Note ?? ""); // the game started over
    }

    // The game's count travels in the turn message, and an older bridge's turn has none.
    [Fact]
    public void TheTurnCarriesTheGamesCountOfItemsUsed()
    {
        Assert.Equal(new TurnMessage(Side.Player, 2), BridgeJson.Parse("""{"type":"turn","side":"Player","usedThisTurn":2}"""));
        Assert.Equal(new TurnMessage(Side.Player), BridgeJson.Parse("""{"type":"turn","side":"Player"}"""));
        Assert.Equal("""{"type":"turn","side":"Player"}""", BridgeJson.Serialize(new TurnMessage(Side.Player)));
    }

    // The turn brings Steam's answers itself, so its advice has them without waiting for the phase
    // line; once Steam says the player has one, nothing later takes that back.
    [Theory]
    [InlineData(false, null, true)]   // the turn alone: they lack it, the hint shows
    [InlineData(true, null, false)]   // the turn alone: they have it, no hint
    [InlineData(false, true, false)]  // the phase said they have it: a turn saying otherwise is older
    public void TheTurnBringsSteamsAnswers(bool turnSays, bool? phaseSaid, bool hint)
    {
        var messages = new List<BridgeMessage> { new HelloMessage(LiveMode.UsedCountBridgeVersion, "singleplayer") };
        if (phaseSaid is { } said)
            messages.Add(new PhaseMessage("Table", Achieved: new Dictionary<string, bool> { [Achievements.GoingOutWithStyle] = said }));
        messages.AddRange([
            new LoadMessage(3, 3, 3, 3, 4, new() { [Item.Handsaw] = 1 }, new()),
            new ItemMessage(Side.Player, Item.Handsaw),
            new StateMessage(3, 3, 4, new(), new(), false, true, false),
            new TurnMessage(Side.Player, UsedThisTurn: 1,
                Achieved: new Dictionary<string, bool> { [Achievements.GoingOutWithStyle] = turnSays }),
        ]);
        var (sink, _) = Play([.. messages]);
        var mine = sink.Advice.Where(a => a.Turn == Side.Player && !a.DealerPlaying).ToList();
        Assert.Equal(hint, (mine[^1].Note ?? "").Contains("Going Out With Style!"));
    }

    // Steam's answers travel in the turn message too.
    [Fact]
    public void TheTurnCarriesSteamsAnswers()
    {
        var turn = Assert.IsType<TurnMessage>(BridgeJson.Parse("""{"type":"turn","side":"Player","usedThisTurn":0,"achieved":{"ach15":true}}"""));
        Assert.True(turn.Achieved![Achievements.GoingOutWithStyle]);
    }

    // A bridge too old for the shotgun's achievements gives no turn hints.
    [Fact]
    public void NoTurnNotesFromABridgeThatDoesntSendThem()
    {
        var (sink, _) = Play(
            new HelloMessage(9, "singleplayer"),
            new PhaseMessage("Table", Achieved: new Dictionary<string, bool> { [Achievements.Why] = false }),
            Load(1, 2),
            PlayerTurn);
        Assert.Null(sink.Advice[^1].Note);
    }

    // A bridge too old to read achievements gives no notes.
    [Fact]
    public void NoAchievementNotesFromABridgeThatCantTell()
    {
        var (sink, _) = Play(new HelloMessage(8, "singleplayer"), new PhaseMessage("Hallway"));
        Assert.Equal(StatusText.PhaseStatus("Hallway"), sink.Status[^1]);
    }

    // An achievement unlocked during the phase removes its note.
    [Fact]
    public void AnUnlockWhileThereTakesTheNoteAway()
    {
        var (sink, _) = Play(
            new HelloMessage(9, "singleplayer"),
            new PhaseMessage("Hallway", Achieved: new Dictionary<string, bool> { [Achievements.SoakItIn] = false }),
            new PhaseMessage("Hallway", Achieved: new Dictionary<string, bool> { [Achievements.SoakItIn] = true }));

        string hallway = StatusText.PhaseStatus("Hallway")!;
        Assert.Equal(AdviceText.WithNote(hallway, "Stay a minute for \"Soak It In\".\n(Steam achievement)"), sink.Status[^2]);
        Assert.Equal(hallway, sink.Status[^1]);
    }

    // Reasons that arrive after a phase replaced their advice are dropped.
    [Fact]
    public void ReasonsForAdviceThatAPhaseReplacedAreDropped()
    {
        var sink = new RecordingSink();
        var later = new List<Action>();
        var live = NewLive(sink, later);
        live.OnMessage(Load(1, 2));
        live.OnMessage(PlayerTurn);
        live.OnMessage(new PhaseMessage("Won"));
        later[0]();

        Assert.Single(sink.Advice);
        Assert.Empty(sink.Explained);
    }

    // Phase statuses with and without a round number.
    [Theory]
    [InlineData("RoundWon", null, "Round won. On to the next one.")]
    [InlineData("RoundWon", 2, "Round 2 won. On to round 3.")]
    [InlineData("Died", null, "You died.")]
    [InlineData("Revived", null, "The defibrillator brought you back. Go through the door.")]
    [InlineData("Door", 1, "Get yourself ready, then go through the door.")]
    public void RoundNumbersAreOptional(string phase, int? round, string status) =>
        Assert.Equal(status, StatusText.PhaseStatus(phase, round));

    // Every phase's line reads like a friend talking, not a program.
    [Fact]
    public void EveryPhaseSoundsLikeAFriendNotABot()
    {
        string[] phases = ["Splash", "Menu", "Door", "Pills", "Revived", "Hallway", "Seat", "WaiverOffered", "Waiver", "Rounds", "Items", "ItemsFull",
            "Loading", "Reload", "FinalRound", "RoundWon", "Died", "Lost", "Won", "DoubleOrNothing", "CashOut", "Savor", "Ending"];
        foreach (var phase in phases)
        foreach (int? round in new int?[] { null, 1 })
        {
            var status = StatusText.PhaseStatus(phase, round);
            Assert.NotNull(status);
            Assert.DoesNotMatch(@"\b(I|I'm|I've|we|AI|bot|advisor)\b|!", status);
            Assert.Equal(status.Trim(), status);
        }
    }

    // The reasons follow the advice, but only while that advice is still current.
    [Fact]
    public void ExplainsTheShownMovesAfterTheAdviceButOnlyWhileCurrent()
    {
        var sink = new RecordingSink();
        var later = new List<Action>();
        var live = NewLive(sink, later);
        live.OnMessage(new HelloMessage(1, "singleplayer"));
        live.OnMessage(Load(1, 2));
        live.OnMessage(PlayerTurn);

        var advice = Assert.Single(sink.Advice);
        Assert.Empty(sink.Explained); // not before the advice is out
        later[0]();
        var why = Assert.Single(sink.Explained);
        Assert.Equal(advice.Options.Select(o => o.Move), why.Select(e => e.Move));

        // A new load before the reasons are ready: the old ones are dropped.
        live.OnMessage(Load(2, 2));
        live.OnMessage(PlayerTurn);
        live.OnMessage(Load(1, 3));
        later[1]();
        Assert.Single(sink.Explained);
    }

    // A newer position's advice drops the older position's reasons; its own reasons still show.
    [Fact]
    public void ANewPositionDropsTheOlderReasons()
    {
        var sink = new RecordingSink();
        var later = new List<Action>();
        var live = NewLive(sink, later);
        live.OnMessage(new HelloMessage(1, "singleplayer"));
        live.OnMessage(Load(2, 2));
        live.OnMessage(PlayerTurn);
        live.OnMessage(Load(1, 3));
        live.OnMessage(PlayerTurn);

        Assert.Equal(2, sink.Advice.Count);
        later[0](); // too late: shows nothing
        Assert.Empty(sink.Explained);
        later[1]();
        var why = Assert.Single(sink.Explained);
        Assert.Equal(sink.Advice[^1].Options.Select(o => o.Move), why.Select(e => e.Move));
    }

    // --- Lucky / Unlucky ---------------------------------------------------------------------

    // A player's shot is lucky or unlucky only when its result was unlikely.
    [Theory]
    [InlineData(Side.Player, Shell.Live, 0.3, "Unlucky.")]  // shot themselves at 30% live: live
    [InlineData(Side.Player, Shell.Blank, 0.8, "Lucky.")]   // at 80% live: blank
    [InlineData(Side.Dealer, Shell.Live, 0.2, "Lucky.")]    // the dealer at 20% live: live
    [InlineData(Side.Dealer, Shell.Blank, 0.75, "Unlucky.")]
    [InlineData(Side.Player, Shell.Live, 0.5, null)]        // a coin flip is neither
    [InlineData(Side.Dealer, Shell.Live, 0.34, null)]
    [InlineData(Side.Dealer, Shell.Blank, 0.2, null)]       // the likely result
    [InlineData(Side.Dealer, Shell.Live, 0.0, null)]        // impossible: the shells don't add up
    public void LuckIsAnUnlikelyResultOfThePlayersShot(Side target, Shell result, double chanceLive, string? word) =>
        Assert.Equal(word, StatusText.LuckFor(new ShotMessage(Side.Player, target, result, 0), chanceLive));

    // The dealer's unlikely shots flash too.
    [Fact]
    public void TheDealersUnlikelyShotsFlashToo()
    {
        Assert.Equal(AdviceText.DealerLuckyFlash, StatusText.LuckFor(new ShotMessage(Side.Dealer, Side.Player, Shell.Live, 1), 0.1));
        Assert.Equal(AdviceText.DealerUnluckyFlash, StatusText.LuckFor(new ShotMessage(Side.Dealer, Side.Dealer, Shell.Live, 1), 0.2));
        Assert.Null(StatusText.LuckFor(new ShotMessage(Side.Dealer, Side.Player, Shell.Live, 1), 0.5));
    }

    // Luck flashes don't lock the panel; only GOD does.
    [Fact]
    public void OnlyGodLocksThePanel()
    {
        Assert.DoesNotContain(AdviceText.LuckyFlash, PanelViewLock.FlashStatuses);
        Assert.DoesNotContain(AdviceText.DealerUnluckyFlash, PanelViewLock.FlashStatuses);
    }

    // An unlucky shot flashes, then the next advice shows.
    [Fact]
    public void AnUnluckyShotFlashesThenTheNextAdviceShows()
    {
        var sink = new RecordingSink();
        var flashEnds = new List<Action>();
        var live = NewLive(sink, flashEnds: flashEnds);
        live.OnMessage(new HelloMessage(2, "singleplayer"));
        live.OnMessage(Load(1, 4, 4, 4)); // 20% live
        live.OnMessage(PlayerTurn);
        Assert.Single(sink.Advice);

        live.OnMessage(Health(3, 4));
        live.OnMessage(new ShotMessage(Side.Player, Side.Player, Shell.Live, 1));
        Assert.Equal("Unlucky.", sink.Status[^1]);

        // The dealer's turn waits for the flash to end, then shows.
        Assert.Single(sink.Advice);
        Assert.Single(flashEnds)();
        var dealer = sink.Advice[^1];
        Assert.True(dealer.DealerPlaying);
        Assert.Equal(Advice.DealerPlayingHeadline, AdviceText.Headline(dealer));
        Assert.Equal((0, 4), (dealer.Live, dealer.Blank));
    }

    // Advice ready during a flash waits until the flash ends.
    [Fact]
    public void AdviceDuringAFlashWaitsForIt()
    {
        var sink = new RecordingSink();
        var flashEnds = new List<Action>();
        var later = new List<Action>();
        var live = NewLive(sink, later, flashEnds);
        live.OnMessage(new HelloMessage(2, "singleplayer"));
        live.OnMessage(Load(4, 1, 4, 4)); // 80% live
        live.OnMessage(PlayerTurn);
        live.OnMessage(new ShotMessage(Side.Player, Side.Player, Shell.Blank, 0)); // 20%: lucky
        Assert.Equal("Lucky.", sink.Status[^1]);
        Assert.Equal([SoundCue.Lucky], sink.Cues);

        live.OnMessage(PlayerTurn); // the next advice comes during the flash: it waits
        Assert.Single(sink.Advice);
        later[^1](); // so do its reasons
        Assert.Empty(sink.Explained);

        flashEnds[0]();
        Assert.Equal(2, sink.Advice.Count);
        Assert.Equal((4, 0), (sink.Advice[1].Live, sink.Advice[1].Blank));
        Assert.Single(sink.Explained);
    }

    // Shots that went the likely way don't flash.
    [Fact]
    public void LikelyShotsDoNotFlash()
    {
        var (sink, _) = Play(
            new HelloMessage(2, "singleplayer"),
            Load(1, 1, 4, 4),
            PlayerTurn,
            new ShotMessage(Side.Player, Side.Player, Shell.Blank, 0),
            PlayerTurn,
            Health(4, 3), new ShotMessage(Side.Player, Side.Dealer, Shell.Live, 1)); // known live

        Assert.DoesNotContain(sink.Status, s => s is "Lucky." or "Unlucky.");
    }

    // --- No luck for a dealer that knew the shell ---------------------------------------------

    // 1 live in 5 (20%): the dealer shooting the player with the live one would be "Dealer got lucky.".
    private static readonly ShotMessage DealerHitsPlayer = new(Side.Dealer, Side.Player, Shell.Live, 1);
    private static bool DealerGotLucky(params BridgeMessage[] beforeTheShot) => DealerGotLucky(false, beforeTheShot);

    private static bool DealerGotLucky(bool doubleOrNothing, params BridgeMessage[] beforeTheShot)
    {
        // The new health comes before the shot, and with it whether this is double or nothing.
        var health = new StateMessage(3, 4, 4, new(), new(), false, false, false, DoubleOrNothing: doubleOrNothing);
        var (sink, _) = Play([new HelloMessage(2, "singleplayer"), .. beforeTheShot, health, DealerHitsPlayer]);
        return sink.Status.Contains(AdviceText.DealerLuckyFlash);
    }

    // A dealer who hits on long odds without looking got lucky.
    [Fact]
    public void ADealerShootingBlindAtLowOddsGotLucky() =>
        Assert.True(DealerGotLucky(Load(1, 4, 4, 4)));

    // A dealer who looked first wasn't lucky.
    [Fact]
    public void ADealerThatLookedWithHisMagnifierDidNotGetLucky() =>
        Assert.False(DealerGotLucky(Load(1, 4, 4, 4), new ItemMessage(Side.Dealer, Item.MagnifyingGlass)));

    // Nor was one who stole a magnifier and looked.
    [Fact]
    public void ADealerThatStoleAMagnifierAndLookedDidNotGetLuckyEither() =>
        Assert.False(DealerGotLucky(Load(1, 4, 4, 4),
            new ItemMessage(Side.Dealer, Item.Adrenaline, Stolen: Item.MagnifyingGlass)));

    // A dealer who inverted the shell knew what he was doing.
    [Fact]
    public void ADealerThatInvertedTheShellDidNotGetLucky() =>
        // The game's dealer only inverts a blank he knows. Counts: 1 live 4 blank, inverted unknown.
        Assert.False(DealerGotLucky(Load(1, 4, 4, 4), new ItemMessage(Side.Dealer, Item.Inverter), new InvertMessage(Side.Dealer)));

    // What the dealer saw only covers that shell, not the next one.
    [Fact]
    public void WhatTheDealerSawLeavesWithTheShell() =>
        // He looked at the first shell and racked it (a blank); the next one he didn't see: 1 live in 4.
        Assert.True(DealerGotLucky(Load(1, 5, 4, 4), new ItemMessage(Side.Dealer, Item.MagnifyingGlass),
            new ItemMessage(Side.Dealer, Item.Beer), new EjectMessage(Side.Dealer, Shell.Blank)));

    // A new load forgets what the dealer saw.
    [Fact]
    public void ANewLoadForgetsWhatTheDealerSaw() =>
        Assert.True(DealerGotLucky(Load(1, 4, 4, 4), new ItemMessage(Side.Dealer, Item.MagnifyingGlass), Load(1, 4, 4, 4)));

    // In a normal match the dealer's phone doesn't count as knowing.
    [Fact]
    public void ADealersPhoneDoesNotCountInANormalMatch() =>
        // The normal dealer never uses what his phone told him (DealerIntelligence.FigureOutShell is
        // double or nothing only), so his shot was still a gamble.
        Assert.True(DealerGotLucky(Load(1, 4, 4, 4), new ItemMessage(Side.Dealer, Item.BurnerPhone)));

    // In double or nothing it does.
    [Fact]
    public void ADealersPhoneCountsInDoubleOrNothing()
    {
        Assert.True(DealerGotLucky(doubleOrNothing: true, Load(1, 4, 4, 4)));
        Assert.False(DealerGotLucky(doubleOrNothing: true, Load(1, 4, 4, 4), new ItemMessage(Side.Dealer, Item.BurnerPhone)));
    }

    // The dealer looking doesn't change the luck of the player's own shot.
    [Fact]
    public void ThePlayersOwnLuckIsUnchangedByTheDealersMagnifier()
    {
        var (sink, _) = Play(new HelloMessage(2, "singleplayer"), Load(1, 4, 4, 4),
            new ItemMessage(Side.Dealer, Item.MagnifyingGlass), PlayerTurn,
            Health(3, 4), new ShotMessage(Side.Player, Side.Player, Shell.Live, 1));
        Assert.Contains(AdviceText.UnluckyFlash, sink.Status);
    }

    // The recap doesn't count dealer luck that wasn't luck.
    [Fact]
    public void TheRecapSkipsTheLuckTheDealerDidNotHave()
    {
        var (sink, live) = Play(new HelloMessage(2, "singleplayer"), Load(1, 4, 4, 4),
            new ItemMessage(Side.Dealer, Item.MagnifyingGlass), Health(3, 4), DealerHitsPlayer,
            new PhaseMessage("Ending"));
        Assert.DoesNotContain(sink.Status, s => s.Contains("Dealer\nLucky 1"));
    }

    // The box line counts the items taken ("1 of 4").
    [Fact]
    public void TheBoxCountsTheItemsTaken()
    {
        var (sink, _) = Play(new HelloMessage(2, "singleplayer"), new PhaseMessage("Items"), new PicksMessage("0/4"), new PicksMessage("1/4"));
        Assert.Equal("New items. Take your items from the box.\n1 of 4 picked.", sink.Status[^1]);
    }

    // Once the box is put away, it says to hold on.
    [Fact]
    public void OnceTheBoxIsPutAwayItSaysHoldOn()
    {
        var (sink, live) = Play(new HelloMessage(2, "singleplayer"), new PhaseMessage("Items"), new PicksMessage("1/2"), new PicksMessage("2/2"));
        Assert.Equal("New items. Take your items from the box.\n2 of 2 picked.", sink.Status[^1]); // the last one still in hand
        live.OnMessage(new PicksMessage("")); // put down, the box goes away
        Assert.Equal(StatusText.HoldOnStatus, sink.Status[^1]);
    }

    // Quitting to the menu mid-match shows no recap.
    [Fact]
    public void QuittingToTheMenuMidMatchDropsItsRecap()
    {
        var (sink, _) = Play(
            new HelloMessage(3, "singleplayer"),
            Load(1, 1, 2, 2), PlayerTurn,
            new ShotMessage(Side.Player, Side.Player, Shell.Blank, 0), // counted as an advised move
            new HelloMessage(3, "unsupported"),                         // quit to the menu
            new HelloMessage(3, "singleplayer"),                        // a new match
            new PhaseMessage("Ending"));

        Assert.Equal(StatusText.PhaseStatus("Ending"), sink.Status[^1]); // nothing from the old match
    }

    // A match the player was revived in keeps its recap.
    [Fact]
    public void ARevivedMatchKeepsItsRecap()
    {
        var (sink, _) = Play(
            new HelloMessage(3, "singleplayer"),
            Load(1, 1, 2, 2), PlayerTurn,
            new ShotMessage(Side.Player, Side.Player, Shell.Blank, 0),
            new PhaseMessage("Died", 1),
            new HelloMessage(3, "unsupported"),  // the death scene
            new HelloMessage(3, "singleplayer"), // back at the table
            new PhaseMessage("Ending"));

        Assert.StartsWith(StatusText.PhaseStatus("Ending") + " Recap: you followed the advice on", sink.Status[^1]);
    }

    // Every death offers the stats once the player is back in the restroom, never on "You died.": the match
    // so far after the defibrillator, and all of it after a lost run. No recap: that is for a win.
    [Fact]
    public void EveryDeathOffersTheMatchStats()
    {
        var (sink, live) = Play(
            new HelloMessage(3, "singleplayer"),
            Load(1, 1, 2, 2), PlayerTurn,
            new ShotMessage(Side.Player, Side.Player, Shell.Blank, 0),
            new PhaseMessage("Died", 1));
        Assert.Equal("You died.", sink.Status[^1]);
        Assert.Empty(sink.Stats);
        live.OnMessage(new HelloMessage(3, "unsupported"));
        live.OnMessage(new HelloMessage(3, "singleplayer"));
        live.OnMessage(new PhaseMessage("Revived", 1));
        Assert.Equal("The defibrillator brought you back. Move through the door for another go at round 1.", sink.Status[^1]);
        var move = Assert.Single(Assert.Single(sink.Stats).Moves);
        Assert.Equal(sink.Advice[0].Best!.Move, move.Advice);
        Assert.Equal(sink.Advice[0].Best!.WinChance, move.Before, 9);
        Assert.Equal(0, move.After); // the round ended with the player down

        // The match goes on and adds to the same stats.
        live.OnMessage(new PhaseMessage("Hallway"));
        live.OnMessage(Load(1, 1, 2, 2));
        live.OnMessage(PlayerTurn);
        live.OnMessage(new ShotMessage(Side.Player, Side.Player, Shell.Blank, 0));
        live.OnMessage(new PhaseMessage("Lost"));
        Assert.Equal("You died.", sink.Status[^1]);
        Assert.Single(sink.Stats);
        live.OnMessage(new PhaseMessage("Pills"));
        live.OnMessage(new PhaseMessage("Pills")); // sent again: the stats are already there
        Assert.Equal(StatusText.AfterLoss(StatusText.PillsStatus), sink.Status[^1]); // no shot of theirs was live
        Assert.Equal(2, sink.Stats.Count);
        Assert.Equal(2, sink.Stats[^1].Moves.Count);
    }

    // Brought back in a match with no advised move played (the game reopened after a death): nothing to offer.
    [Fact]
    public void ARevivalWithNoMovesOffersNoStats()
    {
        var (sink, _) = Play(new HelloMessage(3, "singleplayer"), new PhaseMessage("Revived", 2));
        Assert.Empty(sink.Stats);
    }

    // Dying from expired medicine in double or nothing ends the run, like being shot: the stats come
    // with the medicine as its last move, and nothing of it is left for the next run.
    [Fact]
    public void DyingFromMedicineInDoubleOrNothingEndsTheRun()
    {
        var medicine = new Dictionary<Item, int> { [Item.ExpiredMedicine] = 1 };
        var nothing = new Dictionary<Item, int>();
        var (sink, _) = Play(
            new HelloMessage(3, "singleplayer"),
            Health(1, 4) with { DoubleOrNothing = true, PlayerItems = medicine },
            Load(1, 1, 1, 4) with { PlayerItems = medicine }, PlayerTurn,
            new ItemMessage(Side.Player, Item.ExpiredMedicine, Medicine: MedicineResult.Hurt),
            Health(0, 4) with { DoubleOrNothing = true, PlayerItems = nothing },
            new PhaseMessage("Lost"),
            new HelloMessage(3, "unsupported"),  // the death scene
            new HelloMessage(3, "singleplayer"), // a new run, back in the restroom
            new PhaseMessage("Pills"),
            new PhaseMessage("Lost"));

        Assert.Equal("You died.", sink.Status[^3]);
        Assert.StartsWith("You killed yourself. Take the pills (or not), get yourself ready, then go through the door.", sink.Status[^2]);
        Assert.Equal("You died.", sink.Status[^1]);
        Assert.Equal(0, Assert.Single(Assert.Single(sink.Stats).Moves).After);
    }

    // The restroom says the run was lost right after it, also when the phase is sent again; not in a new game from the menu.
    [Fact]
    public void TheRestroomSaysTheRunWasLostOnlyRightAfterIt()
    {
        var (sink, live) = Play(new HelloMessage(3, "singleplayer"), new PhaseMessage("Pills"));
        Assert.Equal(StatusText.PillsStatus, sink.Status[^1]); // the first game of the session
        live.OnMessage(new PhaseMessage("Lost"));
        live.OnMessage(new PhaseMessage("Pills"));
        live.OnMessage(new PhaseMessage("Pills"));
        Assert.Equal(StatusText.AfterLoss(StatusText.PillsStatus), sink.Status[^1]);
        live.OnMessage(new PhaseMessage("Menu"));
        live.OnMessage(new PhaseMessage("Pills"));
        Assert.Equal(StatusText.PillsStatus, sink.Status[^1]);
    }

    // The yes to the pills shows for the two seconds of the fade; then the restroom's usual line is back, with
    // the loss before it and the stats still on offer if the last run was lost.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TakingThePillsSaysLetItRideUntilTheScreenIsBack(bool afterLoss)
    {
        var (sink, live) = Play(new HelloMessage(3, "singleplayer"));
        if (afterLoss) live.OnMessage(new PhaseMessage("Lost"));
        foreach (string phase in new[] { "Pills", "PillsTaken", "Door" }) live.OnMessage(new PhaseMessage(phase));
        string Line(string status) => afterLoss ? StatusText.AfterLoss(status) : status;
        Assert.Equal([Line(StatusText.PillsStatus), "LET IT RIDE!!!", Line(StatusText.DoorStatus)], sink.Status[^3..]);
        Assert.True(StatusText.KeepsStats(sink.Status[^2], sink.Status[^3]));
        Assert.True(StatusText.KeepsStats(sink.Status[^1], sink.Status[^2]));
    }

    // Back in the restroom after a lost run, the panel says who ended it: the last live shot, not an earlier one.
    [Theory]
    [InlineData(Side.Player, "You killed yourself.")]
    [InlineData(Side.Dealer, "The dealer got you this time.")]
    public void TheRestroomSaysWhoEndedTheRun(Side last, string who)
    {
        var first = last == Side.Player ? Side.Dealer : Side.Player;
        var (sink, live) = Play(new HelloMessage(3, "singleplayer"), Load(2, 1, 2, 2), PlayerTurn,
            Health(1, 2), new ShotMessage(first, Side.Player, Shell.Live, 1),
            Health(0, 2), new ShotMessage(last, Side.Player, Shell.Live, 1),
            new PhaseMessage("Lost"));
        Assert.Equal("You died.", sink.Status[^1]);
        foreach (string phase in new[] { "Pills", "Door" })
        {
            live.OnMessage(new PhaseMessage(phase));
            Assert.Equal($"{who} {StatusText.PhaseStatus(phase)}", sink.Status[^1]);
            Assert.True(StatusText.KeepsStats(sink.Status[^1], sink.Status[^2]));
            Assert.True(StatusText.EndsPlay(sink.Status[^1]));
        }
        // A new game from the menu has no loss to tell.
        live.OnMessage(new PhaseMessage("Menu"));
        live.OnMessage(new PhaseMessage("Door"));
        Assert.Equal(StatusText.DoorStatus, sink.Status[^1]);
    }

    // At the gates, after a death in the last round: who ended it, with the recap and the stats, also after a reconnect.
    [Theory]
    [InlineData(Side.Player, "You killed yourself.")]
    [InlineData(Side.Dealer, "The dealer got you this time.")]
    public void TheGatesSayWhoEndedItWithTheRecap(Side shooter, string who)
    {
        var (sink, live) = Play(new HelloMessage(14, "singleplayer"), Load(2, 1, 1, 2), PlayerTurn,
            new ShotMessage(Side.Player, Side.Dealer, Shell.Blank, 0),
            Health(0, 2), new ShotMessage(shooter, Side.Player, Shell.Live, 1),
            new PhaseMessage("Lost"));
        Assert.Equal("You died.", sink.Status[^1]);
        Assert.Empty(sink.Stats);
        live.OnMessage(new HelloMessage(14, "unsupported"));
        live.OnMessage(new PhaseMessage("Heaven"));
        string gates = sink.Status[^1];
        Assert.StartsWith(who + " Recap: ", gates);
        Assert.Single(sink.Stats);
        live.OnMessage(new HelloMessage(14, "unsupported"));
        live.OnMessage(new PhaseMessage("Heaven"));
        Assert.Equal(gates, sink.Status[^1]);
        Assert.Equal(2, sink.Stats.Count);
        // The menu after it keeps the stats on offer; the next match's death has nothing of this one.
        live.OnMessage(new PhaseMessage("Menu"));
        Assert.Equal(StatusText.MenuStatus, sink.Status[^1]);
        Assert.True(StatusText.KeepsStats(sink.Status[^1], gates));
        live.OnMessage(new PhaseMessage("Lost"));
        live.OnMessage(new PhaseMessage("Heaven"));
        Assert.DoesNotContain("Recap", sink.Status[^1]);
        Assert.Equal(2, sink.Stats.Count);
    }

    private static readonly AimMessage AimAtSelf = new(Side.Player);

    // A shot at yourself that is likely live and would kill you, against the advice: "Why?", then the death as always.
    [Fact]
    public void ADeadlyShotAtYourselfAgainstTheAdviceGetsAWhy()
    {
        var (sink, live) = Play(new HelloMessage(14, "singleplayer"), Load(2, 1, 1, 2), PlayerTurn);
        int statuses = sink.Status.Count;
        live.OnMessage(AimAtSelf);
        Assert.Equal("Why?", sink.Status[^1]);
        live.OnMessage(Health(0, 2));
        live.OnMessage(new ShotMessage(Side.Player, Side.Player, Shell.Live, 1));
        live.OnMessage(new PhaseMessage("Died", 1));
        Assert.Equal(["Why?", "You died (suicide)."], sink.Status[statuses..]);
        Assert.Single(sink.Advice);
    }

    // Only the shot that got the "Why?" counts as on purpose: not a gamble, not one after surviving it, not the dealer's.
    [Theory]
    [InlineData("Died")]
    [InlineData("Lost")]
    public void OnlyTheShotThatGotTheWhyIsASuicide(string end)
    {
        // A gamble that went wrong: more likely blank.
        var (sink, live) = Play(new HelloMessage(14, "singleplayer"), Load(1, 2, 1, 2), PlayerTurn, AimAtSelf);
        live.OnMessage(Health(0, 2));
        live.OnMessage(new ShotMessage(Side.Player, Side.Player, Shell.Live, 1));
        live.OnMessage(new PhaseMessage(end));
        Assert.Equal("You died.", sink.Status[^1]);

        // Survived the "Why?", then the dealer shoots.
        (sink, live) = Play(new HelloMessage(14, "singleplayer"), Load(3, 1, 1, 2), PlayerTurn, AimAtSelf,
            new ShotMessage(Side.Player, Side.Player, Shell.Blank, 0), PlayerTurn,
            Health(1, 1), new ShotMessage(Side.Player, Side.Dealer, Shell.Live, 1),
            Health(0, 1), new ShotMessage(Side.Dealer, Side.Player, Shell.Live, 1), new PhaseMessage(end));
        Assert.Contains("Why?", sink.Status);
        Assert.Equal("You died.", sink.Status[^1]);

        // On purpose: also when a reconnect sends the phase again.
        (sink, live) = Play(new HelloMessage(14, "singleplayer"), Load(3, 1, 1, 2), PlayerTurn, AimAtSelf,
            Health(0, 2), new ShotMessage(Side.Player, Side.Player, Shell.Live, 1),
            new PhaseMessage(end), new HelloMessage(14, "singleplayer"), new PhaseMessage(end));
        Assert.Equal("You died (suicide).", sink.Status[^1]);
        Assert.True(StatusText.EndsPlay(sink.Status[^1]));
    }

    // A blank after all: the next turn's advice comes as usual.
    [Fact]
    public void SurvivingAWhyGoesOnWithTheAdvice()
    {
        var (sink, live) = Play(new HelloMessage(14, "singleplayer"), Load(2, 1, 1, 2), PlayerTurn, AimAtSelf);
        live.OnMessage(new ShotMessage(Side.Player, Side.Player, Shell.Blank, 0));
        live.OnMessage(PlayerTurn);
        Assert.Equal(2, sink.Advice.Count);
        Assert.Equal(1, sink.Advice[^1].ChanceLive, 6);
    }

    // A shell seen live counts whatever the counts say; one seen blank, or likely blank, never does.
    [Theory]
    [InlineData(1, 7, Shell.Live, true)]
    [InlineData(7, 1, Shell.Blank, false)]
    [InlineData(1, 7, null, false)]
    [InlineData(2, 2, null, false)]
    public void TheWhyGoesByWhatThePlayerCanKnow(int live, int blank, Shell? seen, bool why)
    {
        var (sink, session) = Play(new HelloMessage(14, "singleplayer"), Load(live, blank, 1, 2), PlayerTurn);
        if (seen is { } shell)
        {
            session.OnMessage(new RevealMessage(0, shell, Item.MagnifyingGlass));
            session.OnMessage(PlayerTurn);
        }
        session.OnMessage(AimAtSelf);
        Assert.Equal(why, sink.Status[^1] == "Why?");
    }

    // Only a shot that would kill: 1 health, 2 with the saw on, or 2 in the final round.
    [Theory]
    [InlineData(1, false, false, true)]
    [InlineData(2, false, false, false)]
    [InlineData(2, true, false, true)]
    [InlineData(3, true, false, false)]
    [InlineData(2, false, true, true)]
    public void TheWhyIsOnlyForAShotThatKills(int hp, bool saw, bool finalRound, bool why)
    {
        var (sink, live) = Play(new HelloMessage(14, "singleplayer"), Load(2, 1, hp, 4),
            new StateMessage(hp, 4, 4, new(), new(), false, false, saw, SuddenDeath: finalRound), PlayerTurn, AimAtSelf);
        Assert.Equal(why, sink.Status[^1] == "Why?");
    }

    // The dealer's shots, and dying to the medicine, never get one.
    [Fact]
    public void NoWhyForTheDealerOrTheMedicine()
    {
        var (sink, live) = Play(new HelloMessage(14, "singleplayer"), Load(2, 1, 1, 2), PlayerTurn);
        live.OnMessage(new ItemMessage(Side.Player, Item.ExpiredMedicine, Medicine: MedicineResult.Hurt));
        live.OnMessage(Health(0, 2));
        live.OnMessage(new PhaseMessage("Died", 1));
        Assert.DoesNotContain("Why?", sink.Status);

        (sink, live) = Play(new HelloMessage(14, "singleplayer"), Load(2, 2, 1, 2), PlayerTurn,
            new ShotMessage(Side.Player, Side.Dealer, Shell.Blank, 0));
        live.OnMessage(AimAtSelf); // stray: it is his turn
        live.OnMessage(Health(0, 2));
        live.OnMessage(new ShotMessage(Side.Dealer, Side.Player, Shell.Live, 1));
        live.OnMessage(new PhaseMessage("Died", 1));
        Assert.DoesNotContain("Why?", sink.Status);
    }

    // The aim survives the trip from the bridge.
    [Fact]
    public void TheAimSurvivesTheWire() =>
        Assert.Equal(AimAtSelf, BridgeJson.Parse("""{"target":"Player","type":"aim"}"""));

    // Quitting during the death scene drops the recap.
    [Fact]
    public void QuittingToTheMenuDuringTheDeathSceneDropsItsRecap()
    {
        var (sink, _) = Play(
            new HelloMessage(3, "singleplayer"),
            Load(1, 1, 2, 2), PlayerTurn,
            new ShotMessage(Side.Player, Side.Player, Shell.Blank, 0),
            new PhaseMessage("Died", 1),
            new HelloMessage(3, "unsupported"), // the death scene
            new PhaseMessage("Menu"),           // quit instead of reviving
            new HelloMessage(3, "singleplayer"),
            new PhaseMessage("Door"),
            new PhaseMessage("Lost"),
            new PhaseMessage("Door"),
            new PhaseMessage("Ending"));

        Assert.Equal(StatusText.PhaseStatus("Ending"), sink.Status[^1]); // nothing from the old match
        Assert.Single(sink.Stats); // the death's own, at the menu, and none with the new match's end
    }

    // A reconnect at the end screen keeps the recap showing.
    [Fact]
    public void AReconnectAtTheEndScreenKeepsTheRecap()
    {
        var (sink, live) = Play(
            new HelloMessage(3, "singleplayer"),
            Load(1, 1, 2, 2), PlayerTurn,
            new ShotMessage(Side.Player, Side.Player, Shell.Blank, 0),
            new PhaseMessage("Ending"));
        string recap = sink.Status[^1];
        Assert.StartsWith(StatusText.PhaseStatus("Ending") + " Recap:", recap);

        // The bridge reconnects and sends the phase on screen again.
        live.OnMessage(new HelloMessage(3, "singleplayer"));
        live.OnMessage(new PhaseMessage("Ending"));

        Assert.Equal(recap, sink.Status[^1]);
        Assert.Equal(2, sink.Stats.Count);
        Assert.Same(sink.Stats[0], sink.Stats[1]);
    }

    // A reconnect on "You died." doesn't lose the stats still to come.
    [Fact]
    public void AReconnectAfterADeathKeepsTheStatsForTheRestroom()
    {
        var (sink, live) = Play(
            new HelloMessage(3, "singleplayer"),
            Load(1, 1, 2, 2), PlayerTurn,
            new ShotMessage(Side.Player, Side.Player, Shell.Blank, 0),
            new PhaseMessage("Lost"),
            new HelloMessage(3, "singleplayer"),
            new PhaseMessage("Lost"));
        Assert.Equal("You died.", sink.Status[^1]);
        Assert.Empty(sink.Stats);
        live.OnMessage(new PhaseMessage("Door"));
        Assert.Single(sink.Stats);
    }

    // A shell event arriving after the end doesn't replace the recap.
    [Fact]
    public void ALateShellEventDoesNotReplaceTheRecap()
    {
        var (sink, _) = Play(
            new HelloMessage(3, "singleplayer"),
            Load(1, 1, 2, 2), PlayerTurn,
            new ShotMessage(Side.Player, Side.Player, Shell.Blank, 0),
            new PhaseMessage("Ending"),
            new ShotMessage(Side.Dealer, Side.Player, Shell.Blank, 1)); // a blank, with only a live left

        Assert.StartsWith(StatusText.PhaseStatus("Ending") + " Recap:", sink.Status[^1]);
    }

    // Shells that don't add up mid-round say so instead of advising.
    [Fact]
    public void ShellsThatDoNotAddUpMidRoundSaySo()
    {
        var (sink, _) = Play(
            new HelloMessage(3, "singleplayer"),
            Load(1, 2, 4, 4), PlayerTurn,
            new ShotMessage(Side.Player, Side.Dealer, Shell.Live, 1),
            new ShotMessage(Side.Dealer, Side.Player, Shell.Live, 1)); // a second live, of one

        Assert.StartsWith("Shells don't add up", sink.Status[^1]);
    }

    // A picks message with no value shows no count.
    [Fact]
    public void MissingPicksAreNoPicks()
    {
        var (sink, _) = Play(
            new HelloMessage(3, "singleplayer"),
            BridgeJson.Parse("""{"type":"picks","picks":null}"""),
            new PhaseMessage("Items"));

        Assert.Equal("New items. Take your items from the box.", sink.Status[^1]);
    }

    // The reasons use the same move words as the advice, so the overlay can match them.
    [Fact]
    public void TheReasonsCarryTheSameWordsAsTheAdvice()
    {
        // A known blank, the last shell: "Shoot yourself / the dealer". Its reasons must match it, or
        // the overlay drops them.
        var sink = new RecordingSink();
        var later = new List<Action>();
        var live = NewLive(sink, later);
        live.OnMessage(new HelloMessage(3, "singleplayer"));
        live.OnMessage(new LoadMessage(0, 1, 2, 2, 4, new(), new()));
        live.OnMessage(PlayerTurn);
        foreach (var work in later) work();

        Assert.Equal(Advice.EitherShot, sink.Advice[^1].Best!.Move);
        Assert.Equal(Advice.EitherShot, sink.Explained[^1][0].Move);
        Assert.Single(sink.Explained[^1]); // both shots read the same: shown once
    }

    // An adrenaline steal's reasons include what comes after it.
    [Fact]
    public void AnAdrenalineStealsReasonsCarryItsFollowUp()
    {
        // A known live, the dealer has a saw to steal: the advice reads "Adrenaline: steal Handsaw, then ...".
        var sink = new RecordingSink();
        var later = new List<Action>();
        var live = NewLive(sink, later);
        live.OnMessage(new HelloMessage(3, "singleplayer"));
        live.OnMessage(new LoadMessage(2, 0, 2, 2, 4, new() { [Item.Adrenaline] = 1 }, new() { [Item.Handsaw] = 1 }));
        live.OnMessage(PlayerTurn);
        foreach (var work in later) work();

        string best = sink.Advice[^1].Best!.Move;
        Assert.StartsWith("Adrenaline: steal Handsaw, then", best);
        Assert.Equal(best, sink.Explained[^1][0].Move);
    }

    // GOD typed on the waiver hums once; the one from the item box hums every time.
    [Fact]
    public void TypedGodHumsOnceButTheFormFromTheBoxAlwaysDoes()
    {
        var (sink, live) = Play(new PhaseMessage("Menu"), new HelloMessage(2, "singleplayer"));
        foreach (var p in new[] { "Waiver", "God", "Waiver", "God", "Waiver", "God" }) live.OnMessage(new PhaseMessage(p));
        Assert.Equal([SoundCue.God], sink.Cues); // typed three times: one hum

        foreach (var p in new[] { "Rounds", "Items", "God", "Items" }) live.OnMessage(new PhaseMessage(p));
        Assert.Equal([SoundCue.God, SoundCue.God], sink.Cues); // pulled from the box: hums anyway
    }

    // A bridge that can send the game's count but whose turn came without it (the game's field is
    // missing) goes back to guessing from the shot, so the items don't stay "used" for good.
    [Fact]
    public void WithoutTheGamesCountTheShotStartsTheTurnOver()
    {
        var answers = new Dictionary<string, bool> { [Achievements.GoingOutWithStyle] = false };
        var (sink, live) = Play(
            new HelloMessage(LiveMode.UsedCountBridgeVersion, "singleplayer"),
            new PhaseMessage("Table", Achieved: answers),
            new LoadMessage(3, 3, 3, 3, 4, new() { [Item.Handsaw] = 1 }, new()),
            new TurnMessage(Side.Player),
            new ItemMessage(Side.Player, Item.Handsaw),
            new StateMessage(3, 3, 4, new(), new(), false, true, false),
            new TurnMessage(Side.Player));
        var mine = sink.Advice.Where(a => a.Turn == Side.Player && !a.DealerPlaying).ToList();
        Assert.Contains("Going Out With Style!", mine[^1].Note ?? "");

        live.OnMessage(new ShotMessage(Side.Player, Side.Dealer, Shell.Blank, 0));
        live.OnMessage(new ShotMessage(Side.Dealer, Side.Player, Shell.Blank, 0));
        live.OnMessage(new ShotMessage(Side.Dealer, Side.Dealer, Shell.Blank, 0));
        live.OnMessage(new TurnMessage(Side.Player));
        Assert.DoesNotContain("Going Out With Style!", sink.Advice[^1].Note ?? "");
    }
}
