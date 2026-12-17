using BuckshotAdvisor.Cli;

namespace BuckshotAdvisor.Tests;

public class BrainWarmUpTests
{
    [Fact]
    public void RunsTheAdviceCodeForBothSides()
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        Assert.True(BrainWarmUp.Run());
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(10), $"took {clock.Elapsed}"); // about a second
    }

    [Fact]
    public void TheGamesFirstLineIsTheSplash()
    {
        // GameSession and the overlay's --splash both open on it.
        Assert.Equal("Buckshot Advisor by Møth. Loading...", LiveMode.PhaseStatus("Splash"));
    }
}
