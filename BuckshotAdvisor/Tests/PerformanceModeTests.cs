using BuckshotAdvisor.Overlay;

namespace BuckshotAdvisor.Tests;

/// <summary>Performance mode (Ctrl+Alt+E): the blooms lit steadily instead of pulsing, and back to the full rhythm when it is switched off.</summary>
public class PerformanceModeTests
{
    // Steady: no pulses, just lit for as long as the bloom is on, still after the delay.
    [Fact]
    public void ASteadyBloomStaysLit()
    {
        var rhythm = new PulseRhythm { Steady = true };
        rhythm.Restart(0);
        Assert.Equal(0, rhythm.Amount(PulseRhythm.DelayMs - 1));
        for (long t = 0; t < 3 * BloomPulse.LaterCycleMs; t += 40)
            Assert.Equal(PulseRhythm.SteadyStrength, rhythm.Amount(PulseRhythm.DelayMs + t));
    }

    // Switching back puts the rhythm exactly where the full effects would have it: nothing is stored to restore.
    [Fact]
    public void SwitchingBackPicksUpTheFullRhythm()
    {
        var full = new PulseRhythm();
        var switched = new PulseRhythm();
        full.Restart(0);
        switched.Restart(0);
        switched.Steady = true;
        _ = switched.Amount(5000);
        switched.Steady = false;
        for (long t = 0; t < 12000; t += 25) Assert.Equal(full.Amount(t), switched.Amount(t));
    }
}
