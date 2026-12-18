using BuckshotAdvisor.Cli;
using BuckshotAdvisor.Overlay;

namespace BuckshotAdvisor.Tests;

/// <summary>Blind and expand bloom from the app's first advice until each is clicked once, resting while dulled.</summary>
public class NewButtonsBloomTests
{
    private const long Start = InfoBloom.DelayMs;
    private const long Peak = Start + BloomPulse.PulseMs / 2;

    // Nothing blooms before the first advice.
    [Fact]
    public void NothingBloomsBeforeTheFirstAdvice()
    {
        var bloom = new NewButtonsBloom();
        Assert.False(bloom.Active);
        Assert.Equal(0, bloom.Amount(PanelButton.Blind, Peak, off: false));
    }

    // The first advice starts both, pulse, pulse, pause, in step.
    [Fact]
    public void TheFirstAdviceStartsBothInStep()
    {
        var bloom = new NewButtonsBloom();
        bloom.OnAdvice(now: 0);
        Assert.Equal(0, bloom.Amount(PanelButton.Blind, Start / 2, off: false)); // the advice prints in first
        foreach (var button in NewButtonsBloom.Buttons)
        {
            Assert.Equal(1f, bloom.Amount(button, Peak, off: false), 3);
            Assert.Equal(1f, bloom.Amount(button, Peak + BloomPulse.PulseMs, off: false), 3);
            Assert.Equal(0, bloom.Amount(button, Start + 2 * BloomPulse.PulseMs + BloomPulse.PauseMs / 2, off: false));
        }
        // Later advice doesn't restart it.
        bloom.OnAdvice(now: Peak);
        Assert.Equal(1f, bloom.Amount(PanelButton.Blind, Peak, off: false), 3);
        // Only blind and expand.
        Assert.Equal(0, bloom.Amount(PanelButton.Info, Peak, off: false));
    }

    // A dulled button rests and picks up again once it lights up, until it is clicked.
    [Fact]
    public void ADulledButtonRestsThenPicksUpAgain()
    {
        var bloom = new NewButtonsBloom();
        bloom.OnAdvice(now: 0);
        Assert.Equal(0, bloom.Amount(PanelButton.Expand, Peak, off: true)); // blind mode on
        Assert.True(bloom.Waiting(PanelButton.Expand));
        Assert.Equal(1f, bloom.Amount(PanelButton.Expand, Peak + 10 * BloomPulse.CycleMs, off: false), 3);
    }

    // A click stops that button for good; the other keeps going.
    [Fact]
    public void AClickStopsOnlyThatButtonForGood()
    {
        var bloom = new NewButtonsBloom();
        bloom.OnAdvice(now: 0);
        bloom.OnClick(PanelButton.Blind);
        Assert.Equal(0, bloom.Amount(PanelButton.Blind, Peak, off: false));
        Assert.Equal(1f, bloom.Amount(PanelButton.Expand, Peak, off: false), 3);
        Assert.True(bloom.Active);

        bloom.OnClick(PanelButton.Expand);
        Assert.False(bloom.Active);
        bloom.OnAdvice(now: 100_000); // a new match doesn't bring it back
        Assert.False(bloom.Active);
    }

    // The menu and "waiting for the game" mean no match is on; the match's own statuses don't.
    [Fact]
    public void TheMenuAndWaitingStatusesMeanNoMatch()
    {
        Assert.True(LiveMode.IsOutOfMatch(LiveMode.MenuStatus));
        Assert.True(LiveMode.IsOutOfMatch(LiveMode.MenuStatus + "\n- an achievement note"));
        Assert.True(LiveMode.IsOutOfMatch(LiveMode.WaitingForGame));
        Assert.False(LiveMode.IsOutOfMatch("The dealer is loading the shotgun..."));
        Assert.False(LiveMode.IsOutOfMatch("Sign the waiver."));
    }
}
