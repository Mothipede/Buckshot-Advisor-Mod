using BuckshotAdvisor.Overlay;

namespace BuckshotAdvisor.Tests;

/// <summary>The info button blooms twice, rests and blooms again once a new best move's reasons arrive, until clicked.</summary>
public class InfoBloomTests
{
    private const long Peak = InfoBloom.DelayMs + BloomPulse.PulseMs / 2;
    private const long End = InfoBloom.DelayMs + 3 * BloomPulse.FirstCycleMs;

    // A new best move makes the info button glow twice at full strength, pause, then keep going gentler and slower.
    [Fact]
    public void ANewMovePulsesTwiceThenEases()
    {
        var bloom = new InfoBloom();
        bloom.OnReasons("Shoot the dealer", now: 0);

        Assert.Equal(0, bloom.Amount(0));                         // the advice prints in first
        Assert.Equal(BloomPulse.FirstStrength, bloom.Amount(Peak), 3);                  // first pulse
        Assert.Equal(BloomPulse.FirstStrength, bloom.Amount(Peak + BloomPulse.PulseMs), 3); // second pulse
        Assert.True(bloom.Active);
        long later = InfoBloom.DelayMs + BloomPulse.FirstCycleMs;
        Assert.Equal(BloomPulse.LaterStrength, bloom.Amount(later + BloomPulse.LaterPulseMs / 2), 3); // fainter after
        Assert.Equal(0, bloom.Amount(later + BloomPulse.LaterPulseMs + 500));                         // then gone: one swell, not a pair
        Assert.Equal(BloomPulse.LaterStrength, bloom.Amount(later + BloomPulse.LaterCycleMs + BloomPulse.LaterPulseMs / 2), 3); // and again
    }

    // The first pair blooms harder than the later swells, and the later swells are slower.
    [Fact]
    public void TheFirstPairIsStrongerAndQuickerThanTheLaterSwells()
    {
        Assert.True(BloomPulse.FirstStrength > 1f);
        Assert.True(BloomPulse.LaterStrength < 0.65f);
        Assert.True(BloomPulse.LaterPulseMs > BloomPulse.PulseMs);
    }

    // Hidden (blind mode) and back: it starts over with the full pair.
    [Fact]
    public void BackInSightItStartsOverWithTheFullPair()
    {
        var bloom = new InfoBloom();
        bloom.OnReasons("Shoot the dealer", now: 0);
        bloom.Amount(0);
        bloom.Amount(10_000);                     // well into the gentler pulses
        Assert.Equal(0, bloom.Amount(10_100, shown: false)); // blind mode on
        bloom.Amount(20_000);                     // blind mode off: starts over
        Assert.Equal(BloomPulse.FirstStrength, bloom.Amount(20_000 + Peak), 3);
        Assert.True(bloom.Active);
    }

    // The same advice again doesn't restart the glow.
    [Fact]
    public void TheSameMoveAgainDoesNotStartOver()
    {
        var bloom = new InfoBloom();
        bloom.OnReasons("Shoot the dealer", now: 0, quiet: true);
        bloom.OnReasons("Shoot the dealer", now: End);
        Assert.False(bloom.Active);

        bloom.OnReasons("Use Beer", now: End);
        Assert.True(bloom.Active);
    }

    // Opening the info view stops the glow.
    [Fact]
    public void ClickingTheButtonStopsIt()
    {
        var bloom = new InfoBloom();
        bloom.OnReasons("Shoot yourself", now: 0);
        bloom.Stop();
        Assert.False(bloom.Active);
        Assert.Equal(0, bloom.Amount(Peak));
    }

    // With the info view already open, a new move is noted without glowing.
    [Fact]
    public void WithTheInfoViewOpenItOnlyNotesTheMove()
    {
        var bloom = new InfoBloom();
        bloom.OnReasons("Shoot yourself", now: 0, quiet: true);
        Assert.False(bloom.Active);

        bloom.OnReasons("Shoot yourself", now: End); // back on the advice, same move: nothing new
        Assert.False(bloom.Active);
    }

    // The glow starts when the reasons arrive, not with the advice alone.
    [Fact]
    public void ANewAdviceAloneDoesNotBloomOnlyItsReasonsDo()
    {
        var bloom = new InfoBloom();
        bloom.OnNewAdvice("Shoot yourself");
        Assert.False(bloom.Active);          // the info view still holds only its usual help
        bloom.OnReasons("Shoot yourself", now: 0); // the reasons arrived
        Assert.True(bloom.Active);

        bloom.OnNewAdvice("Shoot yourself");  // the same move again: still pointing at its reasons
        Assert.True(bloom.Active);
        bloom.OnNewAdvice("Use Beer");        // another move: those reasons are gone
        Assert.False(bloom.Active);
    }
}
