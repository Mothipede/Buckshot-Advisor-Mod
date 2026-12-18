using BuckshotAdvisor.Overlay;

namespace BuckshotAdvisor.Tests;

/// <summary>The info button blooms, rests and blooms again once a new best move's reasons arrive, until clicked.</summary>
public class InfoBloomTests
{
    private const long Peak = InfoBloom.DelayMs + InfoBloom.PulseMs / 2;
    private const long Cycle = InfoBloom.PulseMs + InfoBloom.PauseMs;
    private const long End = InfoBloom.DelayMs + 3 * Cycle;

    // A new best move makes the info button glow, pause and glow again.
    [Fact]
    public void ANewMoveBloomsRestsAndBloomsAgain()
    {
        var bloom = new InfoBloom();
        bloom.OnReasons("Shoot the dealer", now: 0);

        Assert.Equal(0, bloom.Amount(InfoBloom.DelayMs / 2)); // the advice prints in first
        Assert.Equal(1f, bloom.Amount(Peak), 3);
        Assert.Equal(0, bloom.Amount(InfoBloom.DelayMs + InfoBloom.PulseMs + InfoBloom.PauseMs / 2)); // resting
        Assert.Equal(1f, bloom.Amount(Peak + 5 * Cycle), 3); // still going until clicked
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
