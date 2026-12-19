namespace BuckshotAdvisor.Overlay;

/// <summary>
/// The timing of one jittery refresh: how a screen (the panel, the stats window or a pop-up) switches
/// back on when it shows something new. Instead of one clean sweep, it comes on in uneven sections, top
/// to bottom and a little apart, like an old monitor catching the picture. Each section lands shoved a
/// few pixels sideways and glides back into place while it fades up; some dim softly once after landing.
/// Over it all, every other scanline starts dull (bright line, dull line), and once the sections have
/// settled the dull lines brighten back, top to bottom. A soft glow swells and fades over the whole
/// refresh. <see cref="RefreshEffect"/> draws it; this only says how far along each part is, in ms
/// from the start of the refresh.
/// </summary>
internal sealed class RefreshJitter
{
    // A section is this many scanlines tall, and starts this many ms after the one above it.
    public const int MinLines = 11, MaxLines = 22, MinGapMs = 35, MaxGapMs = 55;
    // How far it lands off to the side, in pixels at 96 dpi either way, and how long it takes to glide back.
    public const int MinShift96 = 3, MaxShift96 = 7, ShiftMs = 90;
    // It lands at this brightness and fades up to full in this long.
    public const float LandLight = 0.35f;
    public const int FadeUpMs = 60;
    // About half of the sections dip: from this long after landing, they dim by up to DipDepth and recover.
    public const double DipChance = 0.5;
    public const int DipFromMs = 50, DipMs = 60;
    public const float DipDepth = 0.3f;
    // The dull lines start this much darker; once the sections settle, they brighten back from the
    // top to the bottom over LinesSweepMs, each taking LinesFadeMs.
    public const float LinesDim = 0.21f;
    // On a box RefHeight96 pixels tall (at 96 dpi, about the usual advice panel) the sweep takes
    // LinesSweepMs and each line's fade LinesFadeMs. Other heights scale both by (height / RefHeight96)
    // to the power LinesGrowth, so the difference is plain to see: on the tall info view or the expanded
    // card they stay well after the sections land, on a small box they go almost as soon as they land.
    public const float RefHeight96 = 300, LinesGrowth = 1.5f, MaxLinesScale = 4;
    public const int RefLinesSweepMs = 50, RefLinesFadeMs = 80;
    // How a line clears through its fade: the share of its darkness it keeps at the start, a quarter, half
    // and three quarters of the way in, and at the end, straight between them.
    public static readonly float[] LinesFadeSteps = [0.9f, 0.65f, 0.35f, 0.05f, 0f];
    // However small the box, the sweep and each line's fade take at least this long (a few frames), so
    // the fade is seen through to the end rather than cut off.
    public const int MinLinesSweepMs = 30, MinLinesFadeMs = 60;
    // The glow: up to this strength, swelling and fading over GlowMs on the usual panel and taller boxes.
    // A box smaller than the usual panel glows for less, by the square root of its share of RefHeight96,
    // down to MinGlowShare of it, so a small box isn't left glowing after it has settled.
    public const float GlowPeak = 0.5f, MinGlowShare = 0.5f;
    public const int GlowMs = 700;

    /// <summary>One band of the screen, in pixels from its top, the ms it lands at, how far off to the side it lands, and whether it dips.</summary>
    public readonly record struct Section(float Top, float Bottom, int StartMs, float Shift, bool Dips);

    /// <summary>The sections, top to bottom, together covering the screen's height they were planned for.</summary>
    public IReadOnlyList<Section> Sections { get; }

    // The box's height in pixels at 96 dpi, which the lines' timing follows.
    private readonly float _height96;

    private RefreshJitter(IReadOnlyList<Section> sections, float height96)
    {
        Sections = sections;
        _height96 = height96;
    }

    /// <summary>
    /// Plans a refresh for a screen <paramref name="height"/> pixels tall with scanlines every
    /// <paramref name="line"/> pixels (sections start and end on them), at a display scale of
    /// <paramref name="scale"/>; each refresh picks its own sections, sideways shoves and dips. Plan it for
    /// the size the box is becoming: after the info button, the lines stay as long as the tall info view needs.
    /// </summary>
    public static RefreshJitter Plan(float height, float line, float scale, Random random)
    {
        var sections = new List<Section>();
        float top = 0;
        int start = 0;
        // Uneven bands down the screen, each a little after the one above, until it is covered.
        while (top < height)
        {
            float bottom = Math.Min(height, top + line * random.Next(MinLines, MaxLines + 1));
            start += random.Next(MinGapMs, MaxGapMs + 1);
            float shift = (random.Next(2) == 0 ? -1 : 1) * random.Next(MinShift96, MaxShift96 + 1) * scale;
            sections.Add(new Section(top, bottom, start, shift, random.NextDouble() < DipChance));
            top = bottom;
        }
        return new RefreshJitter(sections, height / Math.Max(1, scale));
    }

    /// <summary>When the last section has glided into place (the hover boxes can show from here).</summary>
    public int SettledMs => (Sections.Count == 0 ? 0 : Sections[^1].StartMs) + ShiftMs;

    /// <summary>When all of it is over: the dull lines are bright again and the glow is gone.</summary>
    public int EndMs => Math.Max(SettledMs + LinesSweepMs + LinesFadeMs, GlowLengthMs);

    /// <summary>How long the glow lasts on this box.</summary>
    public int GlowLengthMs => (int)MathF.Round(GlowMs * Math.Clamp(MathF.Sqrt(_height96 / RefHeight96), MinGlowShare, 1));

    /// <summary>How long the dull lines take to start brightening from the top to the bottom.</summary>
    public int LinesSweepMs => Math.Max(MinLinesSweepMs, (int)MathF.Round(RefLinesSweepMs * LinesScale));

    /// <summary>How long each dull line takes to brighten back.</summary>
    public int LinesFadeMs => Math.Max(MinLinesFadeMs, (int)MathF.Round(RefLinesFadeMs * LinesScale));

    /// <summary>How much longer (above 1) or shorter (below 1) than on the usual panel the lines last, by the box's height.</summary>
    public float LinesScale => Math.Min(MaxLinesScale, MathF.Pow(_height96 / RefHeight96, LinesGrowth));

    /// <summary>Whether the sections have all settled at <paramref name="t"/>.</summary>
    public bool Settled(long t) => t >= SettledMs;

    /// <summary>Whether the whole refresh is over at <paramref name="t"/>: nothing left to draw.</summary>
    public bool Done(long t) => t >= EndMs;

    /// <summary>How bright <paramref name="section"/> is at <paramref name="t"/>, 0 (not on yet) to 1.</summary>
    public static float Light(Section section, long t)
    {
        long dt = t - section.StartMs;
        if (dt < 0) return 0;
        // Fades up from where it lands, then dips once if it does.
        float light = LandLight + (1 - LandLight) * Ease(dt / (float)FadeUpMs);
        if (section.Dips && dt >= DipFromMs && dt < DipFromMs + DipMs)
            light *= 1 - DipDepth * MathF.Sin(MathF.PI * (dt - DipFromMs) / DipMs);
        return light;
    }

    /// <summary>How far to the side <paramref name="section"/> sits at <paramref name="t"/>, in pixels (0 once it is back in place).</summary>
    public static float Offset(Section section, long t) =>
        t < section.StartMs ? section.Shift : section.Shift * (1 - Ease((t - section.StartMs) / (float)ShiftMs));

    /// <summary>
    /// How much darker a dull scanline <paramref name="y"/> pixels down a screen <paramref name="height"/>
    /// tall is at <paramref name="t"/>: <see cref="LinesDim"/> until the sections settle, then from the top
    /// down each fades through <see cref="LinesFadeSteps"/>.
    /// </summary>
    public float LinesDimAt(float y, float height, long t)
    {
        float k = Math.Clamp((t - SettledMs - y / Math.Max(1, height) * LinesSweepMs) / (float)LinesFadeMs, 0, 1);
        if (t < SettledMs) return LinesDim; // full until the sections settle
        // Between the two steps either side of k.
        float at = k * (LinesFadeSteps.Length - 1);
        int step = Math.Min((int)at, LinesFadeSteps.Length - 2);
        float share = LinesFadeSteps[step] + (LinesFadeSteps[step + 1] - LinesFadeSteps[step]) * (at - step);
        return LinesDim * share;
    }

    /// <summary>The glow's strength at <paramref name="t"/>: a smooth swell up to <see cref="GlowPeak"/> and back to 0.</summary>
    public float Glow(long t) => t >= 0 && t < GlowLengthMs ? GlowPeak * MathF.Sin(MathF.PI * t / GlowLengthMs) : 0;

    // Fast at first, gentle at the end (0 to 1).
    private static float Ease(float p) { p = Math.Clamp(p, 0, 1); return 1 - (1 - p) * (1 - p) * (1 - p); }
}
