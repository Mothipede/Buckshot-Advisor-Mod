using BuckshotAdvisor.Core.Overlay;

namespace BuckshotAdvisor.Tests;

/// <summary>The panel's mute button is remembered between launches.</summary>
public class MuteMemoryTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "mute-memory-" + Guid.NewGuid().ToString("N"));
    private readonly string _saved = MuteMemory.FilePath;

    public MuteMemoryTests() => MuteMemory.FilePath = Path.Combine(_dir, "overlay-muted.txt");

    public void Dispose()
    {
        MuteMemory.FilePath = _saved;
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }

    // Nothing saved: the sound is on.
    [Fact]
    public void NothingSavedMeansTheSoundIsOn() => Assert.False(MuteMemory.Load());

    // The mute setting reads back as it was saved.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TheMuteButtonComesBackAsItWasLeft(bool muted)
    {
        MuteMemory.Save(muted);
        Assert.Equal(muted, MuteMemory.Load());
    }
}
