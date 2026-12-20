namespace BuckshotAdvisor.Overlay;

/// <summary>
/// The timing of one jittery refresh: how a screen (the panel, the stats window or a pop-up) switches
/// back on when it shows something new. Instead of one clean sweep, it comes on in uneven sections, top
/// to bottom and a little apart, like an old monitor catching the picture. Each section lands shoved a
/// few pixels sideways and glides back into place while it fades up; some dim softly once after landing.
/// Over it all, every other scanline starts dull (bright line, dull line), and each dull line brightens
/// back once its own section is in place, so they clear top to bottom along with the sections, slower
/// on a taller box. A soft glow swells and fades over the whole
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
    // The dull lines start this much darker; each brightens back over LinesFadeMs once its section has
    // landed and glided into place (so it is seen on the settled picture), so they clear top to bottom
    // along with the jitter rather than after all of it.
    public const float LinesDim = 0.21f;
    // On a box RefHeight96 pixels tall (at 96 dpi, about the usual advice panel) a line's fade takes
    // RefLinesFadeMs. Other heights scale it by (height / RefHeight96) to the power LinesGrowth, so on the
    // tall info view or the expanded card the lines stay a while, and on a small box they go quickly.
    public const float RefHeight96 = 300, LinesGrowth = 1.5f, MaxLinesScale = 4;
    public const int RefLinesFadeMs = 200;
    // How a line clears through its fade: the share of its darkness it keeps at evenly spaced points from
    // the start to the end, straight between them.
    public static readonly float[] LinesFadeSteps = [0.9f, 0.8f, 0.65f, 0.45f, 0.25f, 0.05f, 0f];
    // However small the box, a line's fade takes at least this long (a few frames), so it is seen
    // through to the end rather than cut off.
    public const int MinLinesFadeMs = 120;
    // On top of that, every fade gets a little longer, by one ms per LinesExtraPer96 pixels of the box's
    // height, between MinLinesExtraMs (the small boxes) and MaxLinesExtraMs (the info view and taller).
    public const float LinesExtraPer96 = 6;
    public const int MinLinesExtraMs = 20, MaxLinesExtraMs = 100;
    // The glow: up to this strength, swelling and fading over this long.
    public const float GlowPeak = 0.5f;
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
    public int EndMs => Math.Max(SettledMs + LinesFadeMs, GlowMs);

    /// <summary>How long each dull line takes to brighten back.</summary>
    public int LinesFadeMs => Math.Max(MinLinesFadeMs, (int)MathF.Round(RefLinesFadeMs * LinesScale))
        + Math.Clamp((int)MathF.Round(_height96 / LinesExtraPer96), MinLinesExtraMs, MaxLinesExtraMs);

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
    /// How much darker a dull scanline <paramref name="y"/> pixels down the screen is at <paramref name="t"/>:
    /// <see cref="LinesDim"/> until its section is back in place, then it fades through <see cref="LinesFadeSteps"/>
    /// over <see cref="LinesFadeMs"/>.
    /// </summary>
    public float LinesDimAt(float y, long t)
    {
        // When the line's section (below them all: the last one) is back in place.
        int start = (Sections.Count == 0 ? 0 : Sections[^1].StartMs) + ShiftMs;
        foreach (var section in Sections)
            if (y < section.Bottom) { start = section.StartMs + ShiftMs; break; }
        if (t < start) return LinesDim; // full until its section is in place
        float k = Math.Clamp((t - start) / (float)LinesFadeMs, 0, 1);
        // Between the two steps either side of k.
        float at = k * (LinesFadeSteps.Length - 1);
        int step = Math.Min((int)at, LinesFadeSteps.Length - 2);
        float share = LinesFadeSteps[step] + (LinesFadeSteps[step + 1] - LinesFadeSteps[step]) * (at - step);
        return LinesDim * share;
    }

    /// <summary>The glow's strength at <paramref name="t"/>: a smooth swell up to <see cref="GlowPeak"/> and back to 0.</summary>
    public static float Glow(long t) => t >= 0 && t < GlowMs ? GlowPeak * MathF.Sin(MathF.PI * t / GlowMs) : 0;

    // Fast at first, gentle at the end (0 to 1). The panel's glide and fades ease the same way.
    internal static float Ease(float p) { p = Math.Clamp(p, 0, 1); return 1 - (1 - p) * (1 - p) * (1 - p); }
}
