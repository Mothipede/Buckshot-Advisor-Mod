using BuckshotAdvisor.Core.Overlay;
using BuckshotAdvisor.Overlay;

namespace BuckshotAdvisor.Tests;

/// <summary>Performance mode (Ctrl+Alt+E): remembered between launches, and the blooms without their first quick pair.</summary>
public class PerformanceModeTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "performance-memory-" + Guid.NewGuid().ToString("N"));
    private readonly string _saved = PerformanceMemory.FilePath;

    public PerformanceModeTests() => PerformanceMemory.FilePath = Path.Combine(_dir, "overlay-performance.txt");

    public void Dispose()
    {
        PerformanceMemory.FilePath = _saved;
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }

    // Nothing saved: the full effects.
    [Fact]
    public void NothingSavedMeansFullEffects() => Assert.False(PerformanceMemory.Load());

    // The setting reads back as it was saved.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TheModeComesBackAsItWasLeft(bool on)
    {
        PerformanceMemory.Save(on);
        Assert.Equal(on, PerformanceMemory.Load());
    }

    // Without the first pair, a bloom goes straight into the slow swells, still after the delay.
    [Fact]
    public void SkippingTheFirstPairStartsOnTheSlowSwell()
    {
        var rhythm = new PulseRhythm { SkipFirstPair = true };
        rhythm.Restart(0);
        Assert.Equal(0, rhythm.Amount(PulseRhythm.DelayMs - 1));
        for (long t = 0; t < 3 * BloomPulse.LaterCycleMs; t += 40)
            Assert.Equal(BloomPulse.Amount(BloomPulse.FirstCycleMs + t), rhythm.Amount(PulseRhythm.DelayMs + t));
        Assert.True(rhythm.Amount(PulseRhythm.DelayMs + BloomPulse.LaterPulseMs / 2) <= BloomPulse.LaterStrength);
    }

    // Switching back puts the rhythm exactly where the full effects would have it: nothing is stored to restore.
    [Fact]
    public void SwitchingBackPicksUpTheFullRhythm()
    {
        var full = new PulseRhythm();
        var switched = new PulseRhythm();
        full.Restart(0);
        switched.Restart(0);
        switched.SkipFirstPair = true;
        _ = switched.Amount(5000);
        switched.SkipFirstPair = false;
        for (long t = 0; t < 12000; t += 25) Assert.Equal(full.Amount(t), switched.Amount(t));
    }
}
