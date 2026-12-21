using BuckshotAdvisor.Overlay;

namespace BuckshotAdvisor.Tests;

/// <summary>A button under the mouse lights at once, breathes while it stays, and fades once the mouse leaves.</summary>
public class HoverGlowTests
{
    private const int Swell = BloomPulse.LaterCycleMs / HoverGlow<int>.Speed; // one breath, swell and rest

    // Nothing glows until the mouse is on a button.
    [Fact]
    public void NothingGlowsAtFirst()
    {
        var glow = new HoverGlow<int>();
        glow.Advance(100);
        Assert.False(glow.Active);
        Assert.Equal(0, glow.Amount(0));
    }

    // Under the mouse: fully lit at once, then it breathes between Low and full, never out.
    [Fact]
    public void LightsAtOnceThenBreathes()
    {
        var glow = new HoverGlow<int>();
        glow.Hover(2, 1000);
        glow.Advance(1000);
        Assert.Equal(1, glow.Amount(2), 3);
        float least = 1, most = 0;
        for (long t = 1000; t <= 1000 + 2 * Swell; t += 15)
        {
            glow.Advance(t);
            least = Math.Min(least, glow.Amount(2));
            most = Math.Max(most, glow.Amount(2));
        }
        Assert.Equal(HoverGlow<int>.Low, least, 2);
        Assert.Equal(1, most, 2);
        Assert.True(glow.Active);
    }

    // Left: it fades from where it was to nothing at the dimming speed, then nothing is active.
    [Fact]
    public void FadesOnceTheMouseLeaves()
    {
        var glow = new HoverGlow<int>();
        glow.Hover(0, 0);
        glow.Advance(0);
        glow.Leave();
        glow.Advance(100);
        Assert.Equal(1 - 100 * HoverGlow<int>.FadePerMs, glow.Amount(0), 3);
        Assert.True(glow.Active);
        glow.Advance(100 + (long)(1 / HoverGlow<int>.FadePerMs) + 1);
        Assert.Equal(0, glow.Amount(0));
        Assert.False(glow.Active);
    }

    // From full, the fade out takes 30% less time than it would at the swell's dimming speed.
    [Fact]
    public void FadesThirtyPercentQuickerThanItDims()
    {
        float atDimmingSpeed = BloomPulse.LaterPulseMs / 2f / HoverGlow<int>.Speed / (1 - HoverGlow<int>.Low);
        Assert.Equal(0.7f * atDimmingSpeed, 1 / HoverGlow<int>.FadePerMs, 1);
    }

    // Onto another button: the new one lights at once while the old one fades.
    [Fact]
    public void MovingOverHandsTheGlowOn()
    {
        var glow = new HoverGlow<int>();
        glow.Hover(0, 0);
        glow.Advance(0);
        glow.Hover(1, 50);
        glow.Advance(100);
        Assert.True(glow.Amount(1) > 0.99f);
        Assert.Equal(1 - 100 * HoverGlow<int>.FadePerMs, glow.Amount(0), 3);
    }

    // Hovering the same button again doesn't restart its breath.
    [Fact]
    public void StayingOnTheSameButtonKeepsItsBreath()
    {
        var glow = new HoverGlow<int>();
        glow.Hover(0, 0);
        glow.Advance(Swell / 4);
        float before = glow.Amount(0);
        glow.Hover(0, Swell / 4);
        glow.Advance(Swell / 4);
        Assert.Equal(before, glow.Amount(0));
        Assert.True(before < 1);
    }

    // Cleared (performance mode, hidden): nothing glows at once.
    [Fact]
    public void ClearPutsEverythingOut()
    {
        var glow = new HoverGlow<int>();
        glow.Hover(0, 0);
        glow.Hover(1, 10);
        glow.Clear();
        glow.Advance(20);
        Assert.False(glow.Active);
        Assert.Equal(0, glow.Amount(0));
        Assert.Equal(0, glow.Amount(1));
    }
}
