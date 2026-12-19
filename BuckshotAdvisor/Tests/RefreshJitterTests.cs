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

    // Each dull line stays dull until its own section is in place, then fades: top lines first, gone at the end.
    [Fact]
    public void TheDullLinesFadeAsTheirSectionsLand()
    {
        var jitter = RefreshJitter.Plan(Height, Line, 1, new Random(1));
        var first = jitter.Sections[0];
        var last = jitter.Sections[^1];

        Assert.Equal(RefreshJitter.LinesDim, jitter.LinesDimAt(0, first.StartMs + RefreshJitter.ShiftMs - 1), 3);
        Assert.True(jitter.LinesDimAt(0, jitter.SettledMs) < jitter.LinesDimAt(Height - 1, jitter.SettledMs));
        Assert.Equal(0, jitter.LinesDimAt(Height - 1, jitter.EndMs), 3);
        Assert.True(jitter.Done(jitter.EndMs));
        Assert.False(jitter.Done(jitter.EndMs - 1));
    }

    // The lines stay longer on a tall box than on a small one.
    [Fact]
    public void TheLinesLastLongerOnATallBox()
    {
        var usual = RefreshJitter.Plan(RefreshJitter.RefHeight96, Line, 1, new Random(1));
        Assert.Equal(RefreshJitter.RefLinesFadeMs + 50, usual.LinesFadeMs); // plus 300 / 6 ms
        var info = RefreshJitter.Plan(2 * RefreshJitter.RefHeight96, Line, 1, new Random(1));
        Assert.True(info.LinesFadeMs > 2.5 * usual.LinesFadeMs); // twice as tall: almost three times as long
        Assert.Equal(RefreshJitter.RefLinesFadeMs * RefreshJitter.MaxLinesScale + RefreshJitter.MaxLinesExtraMs, RefreshJitter.Plan(3000, Line, 1, new Random(1)).LinesFadeMs, 1);
    }

    // A dull line fades through its steps: 90% as it starts, lower at each step, gone at the end.
    [Fact]
    public void ALineFadesThroughItsSteps()
    {
        var jitter = RefreshJitter.Plan(Height, Line, 1, new Random(1));
        int fade = jitter.LinesFadeMs, steps = RefreshJitter.LinesFadeSteps.Length - 1;
        float At(long t) => jitter.LinesDimAt(0, jitter.Sections[0].StartMs + RefreshJitter.ShiftMs + t) / RefreshJitter.LinesDim;

        Assert.Equal(0.9f, At(0), 2);
        for (int i = 1; i < steps; i++)
            Assert.InRange(At(fade * i / steps), RefreshJitter.LinesFadeSteps[i] - 0.05f, RefreshJitter.LinesFadeSteps[i] + 0.05f);
        Assert.Equal(0f, At(fade), 3);
    }

    // On a small box the lines still take a few frames to fade, so the fade isn't cut off.
    [Fact]
    public void ASmallBoxStillFadesForAFewFrames()
    {
        var small = RefreshJitter.Plan(60, Line, 1, new Random(1));
        Assert.Equal(RefreshJitter.MinLinesFadeMs + RefreshJitter.MinLinesExtraMs, small.LinesFadeMs);
    }

    // The glow swells smoothly to its peak halfway and is gone before and after.
    [Fact]
    public void TheGlowSwellsOnceSmoothly()
    {
        Assert.Equal(0, RefreshJitter.Glow(-1));
        Assert.Equal(RefreshJitter.GlowPeak, RefreshJitter.Glow(RefreshJitter.GlowMs / 2), 3);
        Assert.Equal(0, RefreshJitter.Glow(RefreshJitter.GlowMs));
    }
}
