using BuckshotAdvisor.Overlay;

namespace BuckshotAdvisor.Tests;

/// <summary>A refresh switches the screen on in uneven sections that land shoved sideways, then the dull lines fade out.</summary>
public class RefreshJitterTests
{
    private const float Line = 3, Height = 600;

    // The sections cover the screen top to bottom with no gaps, on scanlines, each landing after the one above.
    [Fact]
    public void SectionsCoverTheScreenInOrder()
    {
        for (int seed = 0; seed < 50; seed++)
        {
            var jitter = RefreshJitter.Plan(Height, Line, 1, new Random(seed));
            Assert.Equal(0, jitter.Sections[0].Top);
            Assert.Equal(Height, jitter.Sections[^1].Bottom);
            for (int i = 0; i < jitter.Sections.Count; i++)
            {
                var section = jitter.Sections[i];
                Assert.Equal(0, section.Top % Line);
                Assert.InRange(section.Bottom - section.Top, Line, RefreshJitter.MaxLines * Line);
                Assert.InRange(Math.Abs(section.Shift), RefreshJitter.MinShift96, RefreshJitter.MaxShift96);
                if (i == 0) continue;
                Assert.Equal(jitter.Sections[i - 1].Bottom, section.Top);
                Assert.InRange(section.StartMs - jitter.Sections[i - 1].StartMs, RefreshJitter.MinGapMs, RefreshJitter.MaxGapMs);
            }
        }
    }

    // A section is dark until it lands, lands dim and off to the side, and is fully on and in place once settled.
    [Fact]
    public void ASectionLandsThenSettles()
    {
        var section = new RefreshJitter.Section(0, 60, StartMs: 100, Shift: 5, Dips: false);

        Assert.Equal(0, RefreshJitter.Light(section, 99));
        Assert.Equal(RefreshJitter.LandLight, RefreshJitter.Light(section, 100), 3);
        Assert.Equal(5, RefreshJitter.Offset(section, 100), 3);
        Assert.Equal(1, RefreshJitter.Light(section, 100 + RefreshJitter.ShiftMs), 3);
        Assert.Equal(0, RefreshJitter.Offset(section, 100 + RefreshJitter.ShiftMs), 3);
    }

    // A section that dips dims softly once after landing, then comes back to full.
    [Fact]
    public void ADipDimsOnceAndRecovers()
    {
        var section = new RefreshJitter.Section(0, 60, StartMs: 0, Shift: 5, Dips: true);
        float middle = RefreshJitter.Light(section, RefreshJitter.DipFromMs + RefreshJitter.DipMs / 2);

        Assert.Equal(1 - RefreshJitter.DipDepth, middle, 2);
        Assert.Equal(1, RefreshJitter.Light(section, RefreshJitter.DipFromMs + RefreshJitter.DipMs), 3);
    }

    // The dull lines stay dull until the sections settle, brighten back top first, and are gone at the end.
    [Fact]
    public void TheDullLinesFadeTopToBottomAfterSettling()
    {
        var jitter = RefreshJitter.Plan(Height, Line, 1, new Random(1));
        int settled = jitter.SettledMs;

        Assert.Equal(RefreshJitter.LinesDim, jitter.LinesDimAt(0, Height, settled - 1), 3);
        Assert.True(jitter.LinesDimAt(0, Height, settled + 100) < jitter.LinesDimAt(Height, Height, settled + 100));
        Assert.Equal(0, jitter.LinesDimAt(Height, Height, jitter.EndMs), 3);
        Assert.True(jitter.Done(jitter.EndMs));
        Assert.False(jitter.Done(jitter.EndMs - 1));
    }

    // The lines stay longer on a tall box than on a small one.
    [Fact]
    public void TheLinesLastAsLongAsTheJitter()
    {
        var small = RefreshJitter.Plan(100, Line, 1, new Random(1));
        var tall = RefreshJitter.Plan(3000, Line, 1, new Random(1));

        Assert.True(tall.SettledMs > small.SettledMs);
        Assert.Equal(RefreshJitter.RefLinesFadeMs * RefreshJitter.MaxLinesScale, tall.LinesFadeMs, 1);
        var usual = RefreshJitter.Plan(RefreshJitter.RefHeight96, Line, 1, new Random(1));
        Assert.Equal(RefreshJitter.RefLinesFadeMs, usual.LinesFadeMs);
        var info = RefreshJitter.Plan(2 * RefreshJitter.RefHeight96, Line, 1, new Random(1));
        Assert.True(info.LinesFadeMs > 2.5 * usual.LinesFadeMs); // twice as tall: the lines stay almost three times as long
        Assert.True(tall.LinesSweepMs + tall.LinesFadeMs > small.LinesSweepMs + small.LinesFadeMs);
        Assert.Equal(0, small.LinesDimAt(100, 100, small.SettledMs + small.LinesSweepMs + small.LinesFadeMs), 3);
    }

    // A dull line fades through its steps: 90% as it starts, then 65, 35 and 5% at each quarter, then gone.
    [Fact]
    public void ALineFadesThroughItsSteps()
    {
        var jitter = RefreshJitter.Plan(Height, Line, 1, new Random(1));
        int fade = jitter.LinesFadeMs;
        float At(long t) => jitter.LinesDimAt(0, Height, jitter.SettledMs + t) / RefreshJitter.LinesDim;

        Assert.Equal(0.9f, At(0), 2);
        Assert.InRange(At(fade / 4), 0.6f, 0.7f);
        Assert.InRange(At(fade / 2), 0.3f, 0.4f);
        Assert.InRange(At(3 * fade / 4), 0f, 0.1f);
        Assert.Equal(0f, At(fade), 3);
    }

    // On a small box the lines still take a few frames to fade, so the fade isn't cut off.
    [Fact]
    public void ASmallBoxStillFadesForAFewFrames()
    {
        var small = RefreshJitter.Plan(60, Line, 1, new Random(1));
        Assert.Equal(RefreshJitter.MinLinesFadeMs, small.LinesFadeMs);
        Assert.Equal(RefreshJitter.MinLinesSweepMs, small.LinesSweepMs);
    }

    // The glow swells smoothly to its peak halfway and is gone before and after; a small box glows for less.
    [Fact]
    public void TheGlowSwellsOnceSmoothly()
    {
        var usual = RefreshJitter.Plan(RefreshJitter.RefHeight96, Line, 1, new Random(1));
        Assert.Equal(RefreshJitter.GlowMs, usual.GlowLengthMs);
        Assert.Equal(0, usual.Glow(-1));
        Assert.Equal(RefreshJitter.GlowPeak, usual.Glow(RefreshJitter.GlowMs / 2), 3);
        Assert.Equal(0, usual.Glow(RefreshJitter.GlowMs));

        var small = RefreshJitter.Plan(60, Line, 1, new Random(1));
        Assert.Equal((int)(RefreshJitter.GlowMs * RefreshJitter.MinGlowShare), small.GlowLengthMs);
        Assert.Equal(RefreshJitter.GlowMs, RefreshJitter.Plan(3000, Line, 1, new Random(1)).GlowLengthMs);
    }
}
