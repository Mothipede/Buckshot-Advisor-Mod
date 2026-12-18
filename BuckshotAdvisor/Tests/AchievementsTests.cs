using BuckshotAdvisor.Core.Bridge;
using BuckshotAdvisor.Core.Overlay;
using Xunit;

namespace BuckshotAdvisor.Tests;

// The Steam achievement notes shown at certain phases (Core.Bridge.Achievements).
public class AchievementsTests
{
    private static Dictionary<string, bool> Has(params (string Id, bool Has)[] answers) =>
        answers.ToDictionary(a => a.Id, a => a.Has);

    // The notes use each achievement's name as Steam shows it.
    [Fact]
    public void UsesTheNamesSteamShows()
    {
        Assert.Equal(
            ["Chasing Losses", "Nope!", "140K", "1000K", "Know When To Quit", "Name Taken", "Soak It In"],
            Achievements.SteamNames.Values);
    }

    // A phase notes its achievement while the player lacks it ("if you don't have it" when Steam can't say), and not once they have it.
    [Theory]
    [InlineData("Pills", "Take the pills for \"Chasing Losses\"", Achievements.ChasingLosses)]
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
            Achievements.Note(new PhaseMessage("DoubleOrNothing", Cash: 70_000, Doubled: false, Achieved: Has((Achievements.Nope, false)))));
        Assert.Equal("Cash out now for \"Nope!\", if you don't have it.\n(Steam achievement)",
            Achievements.Note(new PhaseMessage("DoubleOrNothing", Cash: 70_000, Doubled: false)));
        Assert.Null(Achievements.Note(new PhaseMessage("DoubleOrNothing", Cash: 70_000, Doubled: false, Achieved: Has((Achievements.Nope, true)))));
    }

    // Cashing out after doubling at least once is the 140K one.
    [Fact]
    public void CashingOutAfterDoublingIs140K()
    {
        Assert.Equal("Cash out now for \"140K\".\n(Steam achievement)",
            Achievements.Note(new PhaseMessage("DoubleOrNothing", Cash: 140_000, Doubled: true, Achieved: Has((Achievements.Doubled140K, false)))));
        Assert.Equal("Cash out now for \"140K\", if you don't have it.\n(Steam achievement)",
            Achievements.Note(new PhaseMessage("DoubleOrNothing", Cash: 140_000, Doubled: true)));
    }

    // Over a million, the two cash-out achievements share one line.
    [Fact]
    public void OverAMillionBothShareALine()
    {
        Assert.Equal("Cash out now for \"140K\" and \"1000K\".\n(Steam achievements)",
            Achievements.Note(new PhaseMessage("DoubleOrNothing", Cash: 1_120_000, Doubled: true,
                Achieved: Has((Achievements.Doubled140K, false), (Achievements.Million1000K, false)))));
        Assert.Equal("Cash out now for \"140K\" and \"1000K\", if you don't have them.\n(Steam achievements)",
            Achievements.Note(new PhaseMessage("DoubleOrNothing", Cash: 1_120_000, Doubled: true)));
        Assert.Equal("Cash out now for \"1000K\".\n(Steam achievement)",
            Achievements.Note(new PhaseMessage("DoubleOrNothing", Cash: 1_120_000, Doubled: true,
                Achieved: Has((Achievements.Doubled140K, true), (Achievements.Million1000K, false)))));
        // The game wants more than 1,000,000.
        Assert.Null(Achievements.Note(new PhaseMessage("DoubleOrNothing", Cash: 1_000_000, Doubled: true,
            Achieved: Has((Achievements.Doubled140K, true), (Achievements.Million1000K, false)))));
    }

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
        Assert.Null(Achievements.Note(new PhaseMessage("Door")));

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
}
