using BuckshotAdvisor.Core;
using BuckshotAdvisor.Core.Bridge;
using BuckshotAdvisor.Core.Overlay;
using Xunit;

namespace BuckshotAdvisor.Tests;

// The Steam achievement notes shown at certain phases (Core.Bridge.Achievements).
public class AchievementsTests
{
    private static Dictionary<string, bool> Has(params (string Id, bool Has)[] answers) =>
        answers.ToDictionary(a => a.Id, a => a.Has);

    /// <summary>Has 70K, which every cash out also earns, and the rest as given.</summary>
    private static Dictionary<string, bool> Has70K(params (string Id, bool Has)[] answers) =>
        Has([(Achievements.Cash70K, true), .. answers]);

    // The notes use each achievement's name as Steam shows it.
    [Fact]
    public void UsesTheNamesSteamShows()
    {
        Assert.Equal(
            ["70K", "Bronze Gates", "Chasing Losses", "Nope!", "140K", "1000K", "Coin Flip", "Know When To Quit", "Name Taken", "Full House", "Why?", "Soak It In", "Going Out With Style!", "High Rollers"],
            Achievements.SteamNames.Values);
    }

    // A phase notes its achievement while the player lacks it ("if you don't have it" when Steam can't say), and not once they have it.
    [Theory]
    [InlineData("Door", "Look at the leaderboard for \"High Rollers\"", Achievements.HighRollers)]
    [InlineData("Hallway", "Stay a minute for \"Soak It In\"", Achievements.SoakItIn)]
    [InlineData("Waiver", "Enter GOD for \"Name Taken\"", Achievements.NameTaken)]
    public void OneNoteUntilTheyHaveIt(string phase, string note, string id)
    {
        Assert.Equal(note + ".\n(Steam achievement)", Achievements.Note(new PhaseMessage(phase, Achieved: Has((id, false)))));
        Assert.Null(Achievements.Note(new PhaseMessage(phase, Achieved: Has((id, true)))));
        Assert.Equal(note + ", if you don't have it.\n(Steam achievement)", Achievements.Note(new PhaseMessage(phase)));
    }

    // Cashing out without doubling is the "Nope" achievement.
    [Fact]
    public void CashingOutAtOnceIsNope()
    {
        Assert.Equal("Cash out now for \"Nope!\".\n(Steam achievement)",
            Achievements.Note(new PhaseMessage("DoubleOrNothing", Cash: 70_000, Doubled: false, Achieved: Has70K((Achievements.Nope, false)))));
        Assert.Equal("Cash out now for \"Nope!\", if you don't have it.\n(Steam achievement)",
            Achievements.Note(new PhaseMessage("DoubleOrNothing", Cash: 70_000, Doubled: false, Achieved: Has70K())));
        Assert.Null(Achievements.Note(new PhaseMessage("DoubleOrNothing", Cash: 70_000, Doubled: false, Achieved: Has70K((Achievements.Nope, true)))));
    }

    // Cashing out after doubling at least once is the 140K one.
    [Fact]
    public void CashingOutAfterDoublingIs140K()
    {
        Assert.Equal("Cash out now for \"140K\".\n(Steam achievement)",
            Achievements.Note(new PhaseMessage("DoubleOrNothing", Cash: 140_000, Doubled: true, Achieved: Has70K((Achievements.Doubled140K, false)))));
        Assert.Equal("Cash out now for \"140K\", if you don't have it.\n(Steam achievement)",
            Achievements.Note(new PhaseMessage("DoubleOrNothing", Cash: 140_000, Doubled: true, Achieved: Has70K())));
    }

    // Over a million, the two cash-out achievements share one line.
    [Fact]
    public void OverAMillionBothShareALine()
    {
        Assert.Equal("Cash out now for \"140K\" and \"1000K\".\n(Steam achievements)",
            Achievements.Note(new PhaseMessage("DoubleOrNothing", Cash: 1_120_000, Doubled: true,
                Achieved: Has70K((Achievements.Doubled140K, false), (Achievements.Million1000K, false)))));
        Assert.Equal("Cash out now for \"140K\" and \"1000K\", if you don't have them.\n(Steam achievements)",
            Achievements.Note(new PhaseMessage("DoubleOrNothing", Cash: 1_120_000, Doubled: true, Achieved: Has70K())));
        Assert.Equal("Cash out now for \"1000K\".\n(Steam achievement)",
            Achievements.Note(new PhaseMessage("DoubleOrNothing", Cash: 1_120_000, Doubled: true,
                Achieved: Has70K((Achievements.Doubled140K, true), (Achievements.Million1000K, false)))));
        // The game wants more than 1,000,000.
        Assert.Null(Achievements.Note(new PhaseMessage("DoubleOrNothing", Cash: 1_000_000, Doubled: true,
            Achieved: Has70K((Achievements.Doubled140K, true), (Achievements.Million1000K, false)))));
    }

    // Any cash-out earns "70K", listed first with whatever else it unlocks.
    [Fact]
    public void EveryCashOutIs70KAlongsideTheOthers()
    {
        Assert.Equal("Cash out now for \"70K\".\n(Steam achievement)",
            Achievements.Note(new PhaseMessage("DoubleOrNothing", Cash: 70_000, Doubled: false,
                Achieved: Has((Achievements.Cash70K, false), (Achievements.Nope, true)))));
        Assert.Equal("Cash out now for \"70K\" and \"Nope!\".\n(Steam achievements)",
            Achievements.Note(new PhaseMessage("DoubleOrNothing", Cash: 70_000, Doubled: false,
                Achieved: Has((Achievements.Cash70K, false), (Achievements.Nope, false)))));
        Assert.Equal("Cash out now for \"70K\" and \"140K\".\n(Steam achievements)",
            Achievements.Note(new PhaseMessage("DoubleOrNothing", Cash: 140_000, Doubled: true,
                Achieved: Has((Achievements.Cash70K, false), (Achievements.Doubled140K, false)))));
        Assert.Equal("Cash out now for \"70K\" and \"1000K\".\n(Steam achievements)",
            Achievements.Note(new PhaseMessage("DoubleOrNothing", Cash: 1_120_000, Doubled: true,
                Achieved: Has((Achievements.Cash70K, false), (Achievements.Doubled140K, true), (Achievements.Million1000K, false)))));
        Assert.Equal("Cash out now for \"70K\", \"140K\" and \"1000K\".\n(Steam achievements)",
            Achievements.Note(new PhaseMessage("DoubleOrNothing", Cash: 1_120_000, Doubled: true,
                Achieved: Has((Achievements.Cash70K, false), (Achievements.Doubled140K, false), (Achievements.Million1000K, false)))));
        Assert.Equal("Cash out now for \"70K\", \"140K\" and \"1000K\", if you don't have them.\n(Steam achievements)",
            Achievements.Note(new PhaseMessage("DoubleOrNothing", Cash: 1_120_000, Doubled: true)));
    }

    // Ones Steam says are missing and ones it didn't answer for share one sentence, with "if you don't have them".
    [Fact]
    public void ThoseItLacksAndThoseItCantTellShareOneSentence() =>
        Assert.Equal("Cash out now for \"70K\" and \"140K\", if you don't have them.\n(Steam achievements)",
            Achievements.Note(new PhaseMessage("DoubleOrNothing", Cash: 140_000, Doubled: true, Achieved: Has((Achievements.Cash70K, false)))));

    // Going again with over a million risks the "know when to quit" achievement.
    [Fact]
    public void KnowWhenToQuitIsOnTheLineAfterGoingAgainOverAMillion()
    {
        Assert.True(Achievements.KnowWhenToQuitAtStake(new PhaseMessage("DoubleOrNothing", Cash: 1_120_000, Achieved: Has((Achievements.KnowWhenToQuit, false)))));
        Assert.True(Achievements.KnowWhenToQuitAtStake(new PhaseMessage("DoubleOrNothing", Cash: 1_120_000)));
        Assert.False(Achievements.KnowWhenToQuitAtStake(new PhaseMessage("DoubleOrNothing", Cash: 1_120_000, Achieved: Has((Achievements.KnowWhenToQuit, true)))));
        Assert.False(Achievements.KnowWhenToQuitAtStake(new PhaseMessage("DoubleOrNothing", Cash: 560_000)));

        Assert.Equal("Lose a round for \"Know When To Quit\".\n(Steam achievement)", Achievements.KnowWhenToQuitNote(false));
        Assert.Equal("Lose round 2 for \"Know When To Quit\", if you don't have it.\n(Steam achievement)", Achievements.KnowWhenToQuitNote(null, 1));
        Assert.Equal("Lose round 3 for \"Know When To Quit\".\n(Steam achievement)", Achievements.KnowWhenToQuitNote(false, 2));
        Assert.Null(Achievements.KnowWhenToQuitNote(false, 3));
    }

    // Phases without an achievement get no note.
    [Fact]
    public void OtherPhasesHaveNoNote() =>
        Assert.Null(Achievements.Note(new PhaseMessage("Seat")));

    // In the restroom the pills and the leaderboard each get a line, under one tag.
    [Fact]
    public void ThePillsAndTheLeaderboardShareTheRestroom()
    {
        Assert.Equal("Take the pills for \"Chasing Losses\".\nLook at the leaderboard for \"High Rollers\".\n(Steam achievements)",
            Achievements.Note(new PhaseMessage("Pills", Achieved: Has((Achievements.ChasingLosses, false), (Achievements.HighRollers, false)))));
        Assert.Equal("Take the pills for \"Chasing Losses\".\n(Steam achievement)",
            Achievements.Note(new PhaseMessage("Pills", Achieved: Has((Achievements.ChasingLosses, false), (Achievements.HighRollers, true)))));
        Assert.Equal("Take the pills for \"Chasing Losses\", if you don't have it.\nLook at the leaderboard for \"High Rollers\", if you don't have it.\n(Steam achievements)",
            Achievements.Note(new PhaseMessage("Pills")));
    }

    // --- the player's turn ---

    // A player's turn with these counts and items, both sides on 3 HP.
    private static GameState Turn(int live, int blank, params Item[] holding)
    {
        var state = new GameState { Live = live, Blank = blank, PlayerHp = 3, DealerHp = 3, MaxHp = 4 };
        foreach (var item in holding) state.PlayerItems[(int)item]++;
        state.Normalize();
        return state;
    }

    // Steam says the player has none of them.
    private static Achievements.Answers None => _ => false;
    // The turn's hint, with these items used this turn.
    private static string? TurnNote(GameState state, params Item[] used) =>
        Achievements.TurnNote(state, used.ToHashSet(), None);

    // An ordinary turn has no hint.
    [Fact]
    public void NothingToPointOutOnAPlainTurn() =>
        Assert.Null(TurnNote(Turn(2, 1)));

    // "Bronze Gates" all through the last round of a normal match, never in double or nothing.
    [Fact]
    public void BronzeGatesForTheWholeLastRoundOfANormalMatch()
    {
        var last = Turn(2, 1);
        last.SuddenDeath = true;
        Assert.Equal("Die this round for \"Bronze Gates\".\n(Steam achievement)", TurnNote(last));
        last.DoubleOrNothing = true; // no heaven in double or nothing
        Assert.Null(TurnNote(last));
    }

    // "Coin Flip" with as many live as blank, unless the glass or phone was used this turn.
    [Fact]
    public void CoinFlipWhenTheCountsAreEvenAndNothingWasPeekedAt()
    {
        Assert.Equal("Shoot yourself and get a blank for \"Coin Flip\".\n(Steam achievement)", TurnNote(Turn(2, 2)));
        Assert.DoesNotContain("Coin Flip", TurnNote(Turn(2, 2), Item.MagnifyingGlass)); // only "Why?" is left
        Assert.Null(TurnNote(Turn(2, 2), Item.BurnerPhone));
        Assert.Equal("Shoot yourself and get a blank for \"Coin Flip\".\n(Steam achievement)", TurnNote(Turn(2, 2), Item.Beer));
        Assert.Null(TurnNote(Turn(0, 0)));
    }

    // "Why?" and "Going Out With Style!" while holding the glass or saw, or after using it this turn.
    [Fact]
    public void WhyAndStyleWhileHoldingTheItemOrAfterUsingIt()
    {
        Assert.Equal("Use the magnifying glass, then shoot yourself with a live round for \"Why?\".\n(Steam achievement)",
            TurnNote(Turn(2, 1, Item.MagnifyingGlass)));
        Assert.Equal("Saw off the barrel, then shoot yourself with a live round for \"Going Out With Style!\".\n(Steam achievement)",
            TurnNote(Turn(2, 1, Item.Handsaw)));
        Assert.Equal("Shoot yourself with a live round for \"Going Out With Style!\".\n(Steam achievement)",
            TurnNote(Turn(2, 1), Item.Handsaw));

        var live = Turn(2, 1);
        live.Known[0] = ShellKnowledge.Live;
        Assert.Equal("Shoot yourself now for \"Why?\".\n(Steam achievement)", TurnNote(live, Item.MagnifyingGlass));
        var blank = Turn(2, 1, Item.Handsaw);
        blank.Known[0] = ShellKnowledge.Blank;
        Assert.Null(TurnNote(blank, Item.MagnifyingGlass)); // seen it's a blank: nothing to do for either now
    }

    // "Full House" once the player is two kinds of item short or closer, counting used and held.
    [Fact]
    public void FullHouseTwoKindsShortOrCloser()
    {
        var kinds = Enum.GetValues<Item>().Where(k => k is not (Item.MagnifyingGlass or Item.Handsaw)).ToArray();
        Assert.Equal("Get 2 more kinds of item, then use all 9 in one turn, for \"Full House\".\n(Steam achievement)", TurnNote(Turn(2, 1, kinds)));
        Assert.Null(TurnNote(Turn(2, 1, kinds[1..])));
        // Used this turn counts as much as held.
        Assert.Contains("Get 1 more kind of item, then use all 9 in one turn, for \"Full House\".\n",
            TurnNote(Turn(2, 1, kinds[1..]), kinds[0], Item.BurnerPhone, Item.MagnifyingGlass));
        var all = Turn(2, 1, Enum.GetValues<Item>().Where(k => k is not (Item.MagnifyingGlass or Item.Handsaw)).ToArray());
        Assert.Contains("Use all 9 kinds of item this turn for \"Full House\".", TurnNote(all, Item.MagnifyingGlass, Item.Handsaw));
    }

    // Several hints share one tag line, and ones the player has are left out.
    [Fact]
    public void SeveralShareOneTagAndTheOnesTheyHaveDrop()
    {
        var state = Turn(2, 2, Item.MagnifyingGlass, Item.Handsaw);
        state.SuddenDeath = true;
        Assert.Equal(
            "Die this round for \"Bronze Gates\".\nShoot yourself and get a blank for \"Coin Flip\".\n"
            + "Use the magnifying glass, then shoot yourself with a live round for \"Why?\".\n"
            + "Saw off the barrel, then shoot yourself with a live round for \"Going Out With Style!\".\n(Steam achievements)",
            TurnNote(state));
        Assert.Equal(
            "Die this round for \"Bronze Gates\", if you don't have it.\nShoot yourself and get a blank for \"Coin Flip\".\n(Steam achievements)",
            Achievements.TurnNote(state, new HashSet<Item>(), id => id switch
            {
                Achievements.BronzeGates => null,
                Achievements.CoinFlip => false,
                _ => true,
            }));
    }

    // The note survives being sent to the overlay and read back.
    [Fact]
    public void NotesTravelInTheStatusAndComeOutAgain()
    {
        string status = AdviceText.WithNote("Double or nothing? Your call.", "One.\nTwo.");
        var (main, notes) = AdviceText.SplitNotes(status);
        Assert.Equal("Double or nothing? Your call.", main);
        Assert.Equal(["One.", "Two."], notes);
        Assert.Equal("Sign the waiver.", AdviceText.WithNote("Sign the waiver.", null));
    }

    // After an inverter on an unknown shell the counts still count it as it was, but the game counts
    // the shells as they are: at 2 live and 2 blank the real counts are 3/1 or 1/3, so no Coin Flip.
    // At 3 live and 1 blank they are even when the flipped shell was live, and then it's the blank.
    [Fact]
    public void CoinFlipGoesByTheRealCountsAfterAnInverter()
    {
        var even = Turn(2, 2);
        even.CurrentInverted = true;
        Assert.Null(TurnNote(even, Item.Inverter));

        var oneMoreLive = Turn(3, 1);
        oneMoreLive.CurrentInverted = true;
        Assert.Equal("Shoot yourself and get a blank for \"Coin Flip\".\n(Steam achievement)", TurnNote(oneMoreLive, Item.Inverter));

        var allLive = Turn(2, 0); // inverted, the chambered one is surely the blank of a real 1 and 1
        allLive.CurrentInverted = true;
        Assert.Equal("Shoot yourself now for \"Coin Flip\".\n(Steam achievement)", TurnNote(allLive, Item.Inverter));

        var known = Turn(2, 2); // flipped once seen: the counts are already the real ones
        known.Known[0] = ShellKnowledge.Blank;
        known.CurrentInverted = true;
        Assert.Equal("Shoot yourself now for \"Coin Flip\".\n(Steam achievement)", TurnNote(known, Item.Inverter));
    }
}
