using BuckshotAdvisor.Cli;
using BuckshotAdvisor.Core;
using BuckshotAdvisor.Core.Overlay;

namespace BuckshotAdvisor.Tests;

// The start-up warm-up that runs the advice code once so the first real advice is quick.
public class BrainWarmUpTests
{
    // The warm-up runs the advice code for both the player and the dealer.
    [Fact]
    public void RunsTheAdviceCodeForBothSides()
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        Assert.True(BrainWarmUp.Run());
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(10), $"took {clock.Elapsed}"); // about a second
    }

    // Trays that don't fit the counts would quietly warm up the older dealer model instead.
    [Fact]
    public void WarmsUpTheBrainARealTurnUses() => Assert.True(StateDto.Parse(BrainWarmUp.Position).RealDealer);

    // The first thing the game says is the splash phase.
    [Fact]
    public void TheGamesFirstLineIsTheSplash()
    {
        // GameSession and the overlay's --splash both open on it.
        Assert.Equal(("Buckshot Advisor by Møth.\nLoading...", "Thanks for using Buckshot Advisor."), BuckshotAdvisor.Core.Overlay.AdviceText.SplitThanks(StatusText.PhaseStatus("Splash")!));
    }
}
