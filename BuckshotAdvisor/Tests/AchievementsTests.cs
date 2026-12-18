using BuckshotAdvisor.Core.Bridge;
using BuckshotAdvisor.Core.Overlay;
using Xunit;

namespace BuckshotAdvisor.Tests;

public class AchievementsTests
{
    private static Dictionary<string, bool> Has(params (string Id, bool Has)[] answers) =>
        answers.ToDictionary(a => a.Id, a => a.Has);

    [Fact]
    public void UsesTheNamesSteamShows()
    {
        Assert.Equal(
            ["Chasing Losses", "Nope!", "140K", "1000K", "Know When To Quit", "Name Taken", "Soak It In"],
            Achievements.SteamNames.Values);
    }

    [Theory]
    [InlineData("Pills", "Take the pills for \"Chasing Losses\" (Steam achievement)", Achievements.ChasingLosses)]
    [InlineData("Hallway", "Stay a minute for \"Soak It In\" (Steam achievement)", Achievements.SoakItIn)]
    [InlineData("Waiver", "Enter GOD for \"Name Taken\" (Steam achievement)", Achievements.NameTaken)]
    public void OneNoteUntilTheyHaveIt(string phase, string note, string id)
    {
        Assert.Equal(note + ".", Achievements.Note(new PhaseMessage(phase, Achieved: Has((id, false)))));
        Assert.Null(Achievements.Note(new PhaseMessage(phase, Achieved: Has((id, true)))));
        Assert.Equal(note + ", if you don't have it yet.", Achievements.Note(new PhaseMessage(phase)));
    }

    [Fact]
    public void CashingOutAtOnceIsNope()
    {
        Assert.Equal("Cash out now for \"Nope!\" (Steam achievement).",
            Achievements.Note(new PhaseMessage("DoubleOrNothing", Cash: 70_000, Doubled: false, Achieved: Has((Achievements.Nope, false)))));
        Assert.Equal("Cash out now for \"Nope!\" (Steam achievement), if you don't have it yet.",
            Achievements.Note(new PhaseMessage("DoubleOrNothing", Cash: 70_000, Doubled: false)));
        Assert.Null(Achievements.Note(new PhaseMessage("DoubleOrNothing", Cash: 70_000, Doubled: false, Achieved: Has((Achievements.Nope, true)))));
    }

    [Fact]
    public void CashingOutAfterDoublingIs140K()
    {
        Assert.Equal("Cash out now for \"140K\" (Steam achievement).",
            Achievements.Note(new PhaseMessage("DoubleOrNothing", Cash: 140_000, Doubled: true, Achieved: Has((Achievements.Doubled140K, false)))));
        Assert.Equal("Cash out now for \"140K\" (Steam achievement), if you don't have it yet.",
            Achievements.Note(new PhaseMessage("DoubleOrNothing", Cash: 140_000, Doubled: true)));
    }

    [Fact]
    public void OverAMillionBothShareALine()
    {
        Assert.Equal("Cash out now for \"140K\" and \"1000K\" (Steam achievements).",
            Achievements.Note(new PhaseMessage("DoubleOrNothing", Cash: 1_120_000, Doubled: true,
                Achieved: Has((Achievements.Doubled140K, false), (Achievements.Million1000K, false)))));
        Assert.Equal("Cash out now for \"140K\" and \"1000K\" (Steam achievements), if you don't have them yet.",
            Achievements.Note(new PhaseMessage("DoubleOrNothing", Cash: 1_120_000, Doubled: true)));
        Assert.Equal("Cash out now for \"1000K\" (Steam achievement).",
            Achievements.Note(new PhaseMessage("DoubleOrNothing", Cash: 1_120_000, Doubled: true,
                Achieved: Has((Achievements.Doubled140K, true), (Achievements.Million1000K, false)))));
        // The game wants more than 1,000,000.
        Assert.Null(Achievements.Note(new PhaseMessage("DoubleOrNothing", Cash: 1_000_000, Doubled: true,
            Achieved: Has((Achievements.Doubled140K, true), (Achievements.Million1000K, false)))));
    }

    [Fact]
    public void KnowWhenToQuitIsOnTheLineAfterGoingAgainOverAMillion()
    {
        Assert.True(Achievements.KnowWhenToQuitAtStake(new PhaseMessage("DoubleOrNothing", Cash: 1_120_000, Achieved: Has((Achievements.KnowWhenToQuit, false)))));
        Assert.True(Achievements.KnowWhenToQuitAtStake(new PhaseMessage("DoubleOrNothing", Cash: 1_120_000)));
        Assert.False(Achievements.KnowWhenToQuitAtStake(new PhaseMessage("DoubleOrNothing", Cash: 1_120_000, Achieved: Has((Achievements.KnowWhenToQuit, true)))));
        Assert.False(Achievements.KnowWhenToQuitAtStake(new PhaseMessage("DoubleOrNothing", Cash: 560_000)));

        Assert.Equal("Lose a round for \"Know When To Quit\" (Steam achievement).", Achievements.KnowWhenToQuitNote(false));
        Assert.Equal("Lose round 2 for \"Know When To Quit\" (Steam achievement), if you don't have it yet.", Achievements.KnowWhenToQuitNote(null, 1));
        Assert.Equal("Lose round 3 for \"Know When To Quit\" (Steam achievement).", Achievements.KnowWhenToQuitNote(false, 2));
        Assert.Null(Achievements.KnowWhenToQuitNote(false, 3));
    }

    [Fact]
    public void OtherPhasesHaveNoNote() =>
        Assert.Null(Achievements.Note(new PhaseMessage("Door")));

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
