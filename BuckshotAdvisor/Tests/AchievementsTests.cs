using BuckshotAdvisor.Core.Bridge;
using BuckshotAdvisor.Core.Overlay;
using Xunit;

namespace BuckshotAdvisor.Tests;

public class AchievementsTests
{
    private static Dictionary<string, bool> Has(params (string Id, bool Has)[] answers) =>
        answers.ToDictionary(a => a.Id, a => a.Has);

    /// <summary>Has 70K, which every cash out also earns, and the rest as given.</summary>
    private static Dictionary<string, bool> Has70K(params (string Id, bool Has)[] answers) =>
        Has([(Achievements.Cash70K, true), .. answers]);

    [Fact]
    public void UsesTheNamesSteamShows()
    {
        Assert.Equal(
            ["70K", "Chasing Losses", "Nope!", "140K", "1000K", "Know When To Quit", "Name Taken", "Soak It In"],
            Achievements.SteamNames.Values);
    }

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

    [Fact]
    public void CashingOutAtOnceIsNope()
    {
        Assert.Equal("Cash out now for \"Nope!\".\n(Steam achievement)",
            Achievements.Note(new PhaseMessage("DoubleOrNothing", Cash: 70_000, Doubled: false, Achieved: Has70K((Achievements.Nope, false)))));
        Assert.Equal("Cash out now for \"Nope!\", if you don't have it.\n(Steam achievement)",
            Achievements.Note(new PhaseMessage("DoubleOrNothing", Cash: 70_000, Doubled: false, Achieved: Has70K())));
        Assert.Null(Achievements.Note(new PhaseMessage("DoubleOrNothing", Cash: 70_000, Doubled: false, Achieved: Has70K((Achievements.Nope, true)))));
    }

    [Fact]
    public void CashingOutAfterDoublingIs140K()
    {
        Assert.Equal("Cash out now for \"140K\".\n(Steam achievement)",
            Achievements.Note(new PhaseMessage("DoubleOrNothing", Cash: 140_000, Doubled: true, Achieved: Has70K((Achievements.Doubled140K, false)))));
        Assert.Equal("Cash out now for \"140K\", if you don't have it.\n(Steam achievement)",
            Achievements.Note(new PhaseMessage("DoubleOrNothing", Cash: 140_000, Doubled: true, Achieved: Has70K())));
    }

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

    [Fact]
    public void ThoseItLacksAndThoseItCantTellShareOneTag() =>
        Assert.Equal("Cash out now for \"70K\".\nCash out now for \"140K\", if you don't have it.\n(Steam achievements)",
            Achievements.Note(new PhaseMessage("DoubleOrNothing", Cash: 140_000, Doubled: true, Achieved: Has((Achievements.Cash70K, false)))));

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
