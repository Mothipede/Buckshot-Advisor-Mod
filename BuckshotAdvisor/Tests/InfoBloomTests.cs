using BuckshotAdvisor.Overlay;

namespace BuckshotAdvisor.Tests;

/// <summary>The info button blooms a few times when the best move changes, and no more.</summary>
public class InfoBloomTests
{
    private const long Peak = InfoBloom.DelayMs + InfoBloom.PulseMs / 2;
    private const long End = InfoBloom.DelayMs + InfoBloom.Pulses * InfoBloom.PulseMs;

    [Fact]
    public void ANewMoveBloomsInAndOutThenStops()
    {
        var bloom = new InfoBloom();
        bloom.OnAdvice("Shoot the dealer", now: 0);

        Assert.Equal(0, bloom.Amount(InfoBloom.DelayMs / 2)); // the advice prints in first
        Assert.Equal(1f, bloom.Amount(Peak), 3);
        Assert.Equal(0f, bloom.Amount(InfoBloom.DelayMs + InfoBloom.PulseMs), 3); // between pulses
        Assert.Equal(1f, bloom.Amount(Peak + 2 * InfoBloom.PulseMs), 3);         // the third pulse
        Assert.True(bloom.Active(End - 1));
        Assert.False(bloom.Active(End));
        Assert.Equal(0, bloom.Amount(End + InfoBloom.PulseMs / 2));
    }

    [Fact]
    public void TheSameMoveAgainDoesNotStartOver()
    {
        var bloom = new InfoBloom();
        bloom.OnAdvice("Shoot the dealer", now: 0);
        bloom.OnAdvice("Shoot the dealer", now: End);
        Assert.False(bloom.Active(End + Peak));

        bloom.OnAdvice("Use Beer", now: End);
        Assert.True(bloom.Active(End + Peak));
    }

    [Fact]
    public void ClickingTheButtonStopsIt()
    {
        var bloom = new InfoBloom();
        bloom.OnAdvice("Shoot yourself", now: 0);
        bloom.Stop();
        Assert.False(bloom.Active(Peak));
        Assert.Equal(0, bloom.Amount(Peak));
    }

    [Fact]
    public void WithTheInfoViewOpenItOnlyNotesTheMove()
    {
        var bloom = new InfoBloom();
        bloom.OnAdvice("Shoot yourself", now: 0, quiet: true);
        Assert.False(bloom.Active(Peak));

        bloom.OnAdvice("Shoot yourself", now: End); // back on the advice, same move: nothing new
        Assert.False(bloom.Active(End + Peak));
    }
}
