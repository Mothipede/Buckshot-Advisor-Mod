using BuckshotAdvisor.Overlay;

namespace BuckshotAdvisor.Tests;

/// <summary>The info button blooms, rests and blooms again after the best move changes, until clicked.</summary>
public class InfoBloomTests
{
    private const long Peak = InfoBloom.DelayMs + InfoBloom.PulseMs / 2;
    private const long Cycle = InfoBloom.PulseMs + InfoBloom.PauseMs;
    private const long End = InfoBloom.DelayMs + 3 * Cycle;

    [Fact]
    public void ANewMoveBloomsRestsAndBloomsAgain()
    {
        var bloom = new InfoBloom();
        bloom.OnAdvice("Shoot the dealer", now: 0);

        Assert.Equal(0, bloom.Amount(InfoBloom.DelayMs / 2)); // the advice prints in first
        Assert.Equal(1f, bloom.Amount(Peak), 3);
        Assert.Equal(0, bloom.Amount(InfoBloom.DelayMs + InfoBloom.PulseMs + InfoBloom.PauseMs / 2)); // resting
        Assert.Equal(1f, bloom.Amount(Peak + 5 * Cycle), 3); // still going until clicked
        Assert.True(bloom.Active(End));
    }

    [Fact]
    public void TheSameMoveAgainDoesNotStartOver()
    {
        var bloom = new InfoBloom();
        bloom.OnAdvice("Shoot the dealer", now: 0, quiet: true);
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
