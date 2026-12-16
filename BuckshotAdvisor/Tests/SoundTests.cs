using BuckshotAdvisor.Core.Bridge;
using BuckshotAdvisor.Core.Overlay;

namespace BuckshotAdvisor.Tests;

public class SoundTests
{
    [Fact]
    public void EveryCueIsAShortWavThatStaysInRange()
    {
        foreach (var cue in Enum.GetValues<SoundCue>())
        {
            var samples = Sounds.Samples(cue);
            Assert.InRange(samples.Length, Sounds.SampleRate / 50, Sounds.SampleRate * 2);
            Assert.All(samples, x => Assert.InRange(x, -2f, 2f));
            Assert.Contains(samples, x => Math.Abs(x) > 0.05f); // not silent
            var wav = Sounds.Wav(cue, 1)!;
            Assert.Equal("RIFF", System.Text.Encoding.ASCII.GetString(wav, 0, 4));
            Assert.Equal(44 + samples.Length * 2, wav.Length);
        }
    }

    [Fact]
    public void AMutedGameMakesNoSound()
    {
        Assert.Null(Sounds.Wav(SoundCue.ScrewTurn, 0));
        Assert.NotNull(Sounds.Wav(SoundCue.ScrewTurn, 0.5));
    }

    [Fact]
    public void TheVolumeTravelsFromTheBridgeToTheOverlay()
    {
        var message = BridgeJson.Parse("""{"type":"volume","level":0.42}""");
        Assert.Equal(0.42, Assert.IsType<VolumeMessage>(message).Level);

        var line = OverlayMessage.ForVolume(0.42).ToLine();
        Assert.Equal(0.42, OverlayMessage.TryParse(line)!.Volume);
        Assert.Equal(SoundCue.Lucky, OverlayMessage.TryParse(OverlayMessage.ForCue(SoundCue.Lucky).ToLine())!.Cue);
    }
}
