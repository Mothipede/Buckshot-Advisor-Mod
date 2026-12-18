using BuckshotAdvisor.Core.Bridge;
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
            ["Chasing Losses", "Overdose", "Nope!", "140K", "1000K", "Know When To Quit", "Name Taken", "Soak It In", "High Rollers"],
            Achievements.SteamNames.Values);
    }

    [Fact]
    public void PillsPointOutChasingLossesThenOverdose()
    {
        var none = Has((Achievements.ChasingLosses, false), (Achievements.Overdose, false), (Achievements.HighRollers, true));
        Assert.Equal("Note: take the pills for the \"Chasing Losses\" achievement.",
            Achievements.Note(new PhaseMessage("Pills", Pills: 0, Achieved: none)));

        var some = Has((Achievements.ChasingLosses, true), (Achievements.Overdose, false), (Achievements.HighRollers, true));
        Assert.Equal("Note: take the pills for the \"Overdose\" achievement (4 of 10 so far).",
            Achievements.Note(new PhaseMessage("Pills", Pills: 4, Achieved: some)));

        var all = Has((Achievements.ChasingLosses, true), (Achievements.Overdose, true), (Achievements.HighRollers, true));
        Assert.Null(Achievements.Note(new PhaseMessage("Pills", Pills: 12, Achieved: all)));
    }

    [Fact]
    public void PillsPointOutTheLeaderboardOnlyWhenSteamSaysSo()
    {
        var answers = Has((Achievements.ChasingLosses, true), (Achievements.Overdose, true), (Achievements.HighRollers, false));
        Assert.Equal("Note: check the leaderboard on the screen for the \"High Rollers\" achievement.",
            Achievements.Note(new PhaseMessage("Pills", Pills: 10, Achieved: answers)));
    }

    [Fact]
    public void WithoutSteamThePillCountStandsIn()
    {
        // Taken before: Chasing Losses was unlocked then. No leaderboard note without Steam.
        Assert.Equal("Note: take the pills for the \"Overdose\" achievement (3 of 10 so far), if you don't have it yet.",
            Achievements.Note(new PhaseMessage("Pills", Pills: 3)));
        Assert.Null(Achievements.Note(new PhaseMessage("Pills", Pills: 10)));
        Assert.Equal("Note: take the pills for the \"Chasing Losses\" achievement, if you don't have it yet.",
            Achievements.Note(new PhaseMessage("Pills")));
    }

    [Theory]
    [InlineData("Hallway", "Note: stay here for a minute for the \"Soak It In\" achievement.", Achievements.SoakItIn)]
    [InlineData("Waiver", "Note: sign as GOD for the \"Name Taken\" achievement.", Achievements.NameTaken)]
    public void OneNoteUntilTheyHaveIt(string phase, string note, string id)
    {
        Assert.Equal(note, Achievements.Note(new PhaseMessage(phase, Achieved: Has((id, false)))));
        Assert.Null(Achievements.Note(new PhaseMessage(phase, Achieved: Has((id, true)))));
        Assert.Equal(note[..^1] + ", if you don't have it yet.", Achievements.Note(new PhaseMessage(phase)));
    }

    [Fact]
    public void CashingOutAtOnceIsNope()
    {
        Assert.Equal("Note: cash out now for the \"Nope!\" achievement.",
            Achievements.Note(new PhaseMessage("DoubleOrNothing", Cash: 70_000, Doubled: false, Achieved: Has((Achievements.Nope, false)))));
        Assert.Null(Achievements.Note(new PhaseMessage("DoubleOrNothing", Cash: 70_000, Doubled: false, Achieved: Has((Achievements.Nope, true)))));
    }

    [Fact]
    public void CashingOutAfterDoublingIs140KAndOverAMillion1000K()
    {
        var answers = Has((Achievements.Doubled140K, false), (Achievements.Million1000K, false), (Achievements.KnowWhenToQuit, false));
        Assert.Equal("Note: cash out now for the \"140K\" and \"1000K\" achievements.",
            Achievements.Note(new PhaseMessage("DoubleOrNothing", Cash: 1_120_000, Doubled: true, Achieved: answers)));
        Assert.Equal("Note: cash out now for the \"140K\" and \"1000K\" achievements, if you don't have them yet.",
            Achievements.Note(new PhaseMessage("DoubleOrNothing", Cash: 1_120_000, Doubled: true)));
    }

    [Fact]
    public void KnowWhenToQuitOnlyOnce1000KIsTheirs()
    {
        var answers = Has((Achievements.Doubled140K, true), (Achievements.Million1000K, true), (Achievements.KnowWhenToQuit, false));
        Assert.Equal("Note: going again and losing unlocks the \"Know When To Quit\" achievement.",
            Achievements.Note(new PhaseMessage("DoubleOrNothing", Cash: 1_120_000, Doubled: true, Achieved: answers)));
        // Not at 1,000,000 or under: the game wants more.
        Assert.Null(Achievements.Note(new PhaseMessage("DoubleOrNothing", Cash: 1_000_000, Doubled: true, Achieved: answers)));
    }

    [Fact]
    public void OtherPhasesHaveNoNote() =>
        Assert.Null(Achievements.Note(new PhaseMessage("Door")));
}
