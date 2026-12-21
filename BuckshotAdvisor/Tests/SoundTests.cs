using BuckshotAdvisor.Core.Bridge;
using BuckshotAdvisor.Core.Overlay;
using BuckshotAdvisor.Overlay;

namespace BuckshotAdvisor.Tests;

// The overlay's built-in sounds and how the game's volume scales them.
public class SoundTests
{
    // Every sound is in the app and short.
    [Fact]
    public void EveryCueIsBuiltInAndShort()
    {
        foreach (var cue in Enum.GetValues<SoundCue>())
            for (int take = 0; take < Sounds.Variants(cue); take++)
            {
                var wav = Sounds.Original(cue, take);
                Assert.Equal("RIFF", System.Text.Encoding.ASCII.GetString(wav, 0, 4));
                Assert.Equal(1, BitConverter.ToInt16(wav, 22));                 // mono
                Assert.Equal(Sounds.SampleRate, BitConverter.ToInt32(wav, 24));
                Assert.Equal(16, BitConverter.ToInt16(wav, 34));
                var samples = Sounds.Samples(cue, take, 1);
                Assert.InRange(samples.Length, Sounds.SampleRate / 100, Sounds.SampleRate * 3);
                Assert.Contains(samples, x => Math.Abs(x) > 300); // not silent
            }
    }

    // The switch's crackle fades in, so after the snap only one click is heard; the rest is as recorded.
    [Fact]
    public void TheCrackleFadesInSoTheSnapIsTheOnlyClick()
    {
        var wav = Sounds.Original(SoundCue.Switch, 0);
        var crackle = Sounds.Samples(SoundCue.Switch, 0, 1);
        int fade = Sounds.CrackleFadeMs * Sounds.SampleRate / 1000;
        int data = System.Text.Encoding.ASCII.GetString(wav).IndexOf("data", 12) + 8;
        int raw(int i) => (short)(wav[data + 2 * i] | wav[data + 1 + 2 * i] << 8);
        int loudestRaw = Enumerable.Range(0, fade).Max(i => Math.Abs(raw(i)));
        int loudestNow = crackle.Take(fade / 4).Max(x => Math.Abs((int)x));
        Assert.True(loudestNow < loudestRaw / 3, $"{loudestNow} vs {loudestRaw}");
        Assert.Equal(raw(fade + 10), crackle[fade + 10]);
    }

    // The game's volume scales the samples.
    [Fact]
    public void TheGamesVolumeScalesTheSamples()
    {
        var full = Sounds.Samples(SoundCue.God, 0, 1);
        var half = Sounds.Samples(SoundCue.God, 0, 0.5);
        int loud = Array.IndexOf(full, full.MaxBy(x => Math.Abs((int)x)));
        Assert.True(full.Min() > short.MinValue); // not clipped at full volume, so halving it is exact
        Assert.Equal(Math.Round(full[loud] * 0.5), half[loud], 1.0);
        Assert.All(Sounds.Samples(SoundCue.God, 0, 0), x => Assert.Equal(0, x));
    }

    // A sound after a long quiet spell (13.5 h and more) starts clean instead of overflowing the count.
    [Fact]
    public void ALongQuietSpellDoesNotWrapTheSampleCount()
    {
        Assert.Equal(Sounds.SampleRate, Sounds.SamplesPlayed(1000));
        long overnight = 14L * 60 * 60 * 1000;
        Assert.Equal(int.MaxValue, Sounds.SamplesPlayed(overnight));
        Assert.Equal(int.MaxValue, Sounds.SamplesPlayed(40L * 60 * 60 * 1000));
        short[] playing = [100, 200], next = [10, 20];
        Assert.Equal(next, Sounds.Mix(playing, Sounds.SamplesPlayed(overnight), next));
        Assert.Equal(new short[] { 110, 220 }, Sounds.Mix(playing, -5, next)); // a negative count can't index out of range
    }

    // A new sound plays over what's left of the last one.
    [Fact]
    public void ANewSoundIsMixedOverTheRestOfTheLast()
    {
        short[] playing = [100, 200, 300, 400], next = [10, 20];
        Assert.Equal(new short[] { 310, 420 }, Sounds.Mix(playing, 2, next));
        Assert.Equal(new short[] { 10, 20 }, Sounds.Mix(playing, 9, next));
        Assert.Equal(short.MaxValue, Sounds.Mix([short.MaxValue], 0, [1000])[0]);
        var wav = Sounds.ToWav(next);
        Assert.Equal(48, wav.Length);
    }

    // A sound that follows another waits for what's left of it, then the gap.
    [Fact]
    public void AFollowingSoundWaitsForTheRestOfTheLast()
    {
        short[] playing = [100, 200, 300, 400], next = [10, 20];
        Assert.Equal(new short[] { 300, 400, 10, 20 }, Sounds.Append(playing, 2, next));
        Assert.Equal(new short[] { 300, 400, 0, 0, 0, 10, 20 }, Sounds.Append(playing, 2, next, 3));
        Assert.Equal(new short[] { 0, 10, 20 }, Sounds.Append(playing, 9, next, 1)); // already over: only the gap is left
        Assert.Equal(new short[] { 100, 200, 300, 400, 10, 20 }, Sounds.Append(playing, -5, next, -2));
    }

    // A sound can start a little later, over the last one or after silence once it ends.
    [Fact]
    public void ALaterSoundStartsAtItsOffset()
    {
        short[] playing = [100, 200, 300, 400], next = [10, 20];
        Assert.Equal(new short[] { 300, 410, 20 }, Sounds.Mix(playing, 2, next, 1));
        Assert.Equal(new short[] { 300, 400, 0, 10, 20 }, Sounds.Mix(playing, 2, next, 3));
        Assert.Equal(new short[] { 0, 0, 10, 20 }, Sounds.Mix(playing, 9, next, 2)); // already over: silence, then it
    }

    // The game's volume reaches the overlay.
    [Fact]
    public void TheVolumeTravelsFromTheBridgeToTheOverlay()
    {
        var message = BridgeJson.Parse("""{"type":"volume","level":0.42}""");
        Assert.Equal(0.42, Assert.IsType<VolumeMessage>(message).Level);

        var line = OverlayMessage.ForVolume(0.42).ToLine();
        Assert.Equal(0.42, OverlayMessage.TryParse(line)!.Volume);
        Assert.Equal(SoundCue.Lucky, OverlayMessage.TryParse(OverlayMessage.ForCue(SoundCue.Lucky).ToLine())!.Cue);
    }

    // The mod-update pop-up can come up before the game's volume arrives: its blip waits for it, but
    // not for ever.
    [Fact]
    public void APopupBlipBeforeTheVolumeWaitsForIt()
    {
        var held = new EarlyCue();
        Assert.False(held.Release(100)); // nothing held: nothing to play

        held.Hold(1_000);
        Assert.True(held.Release(1_000 + EarlyCue.KeepMs)); // still in time
        Assert.False(held.Release(1_000 + EarlyCue.KeepMs)); // once only

        held.Hold(1_000);
        Assert.False(held.Release(1_001 + EarlyCue.KeepMs)); // too late: the pop-up has been up a while
    }
}
