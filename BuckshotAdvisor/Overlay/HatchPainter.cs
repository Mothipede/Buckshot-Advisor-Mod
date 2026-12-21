using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using BuckshotAdvisor.Core.Overlay;

namespace BuckshotAdvisor.Overlay;

/// <summary>
/// Draws what is behind the panel once its screws are out (see <see cref="CheatHatch"/>): a green
/// circuit board with copper traces, chips and solder pads, and the cheat switch soldered onto it.
/// The switch's words sit on their own clean label, so the board never crowds the text: the terminal
/// look stops at the panel, and this is the machine underneath it.
///
/// Like <see cref="OverlayPainter"/>, it knows nothing about windows. All sizes are in 96-DPI pixels
/// times <c>scale</c>. The switch and its label go on the side away from the screw the panel hangs
/// on, so a hanging panel never covers them.
/// </summary>
internal static class HatchPainter
{
    // MinWidth is the panel's own width: the label, a gap and the chips' column (70) between the margins.
    private const float MinWidth = 320, Margin = 16, LabelWidth = 212, LabelPad = 8, SwitchWidth = 56, SwitchHeight = 22;

    // Board colours: the green solder mask, a gradient from top to bottom.
    private static readonly Color BoardGreen = Color.FromArgb(255, 14, 60, 34); // one flat colour, no bands
    private static readonly Color Trace = Color.FromArgb(255, 34, 104, 56);       // copper under the green solder mask
    private static readonly Color Copper = Color.FromArgb(255, 206, 160, 78);     // bare pads, the mounting rings
    private static readonly Color Silk = Color.FromArgb(255, 232, 232, 220);      // the white silkscreen print
    // The label's dark patch and the chips' black.
    private static readonly Color LabelFill = Color.FromArgb(255, 7, 30, 17);
    private static readonly Color Chip = Color.FromArgb(255, 22, 22, 24);

    /// <summary>
    /// The smallest panel the board fits behind: wide and tall enough for the label, the switch and
    /// the put-back button. When the plate starts to hang (see <c>OverlayForm.TurnScrew</c>) the
    /// panel grows to at least this (<c>OverlayForm.WindowSize</c>), so the board behind it is always
    /// exactly the panel's size.
    /// </summary>
    public static Size BoardNeeds(float scale)
    {
        // Height: margins, the label, the switch, the put-back button and the gaps between them.
        var label = MeasureLabel(scale);
        float needed = 2 * Margin * scale + label.Height + 14 * scale + SwitchHeight * scale + 22 * scale + PutBackSize * scale + 6 * scale;
        return new Size((int)Math.Ceiling(MinWidth * scale), (int)Math.Ceiling(needed));
    }

    /// <summary>Where the switch is on a board of <paramref name="size"/>, for clicks.</summary>
    public static RectangleF SwitchRect(Size size, bool right, float scale)
    {
        // The switch goes just under the label.
        var label = LabelRect(size, right, scale);
        // Room on its right for ON and the LED.
        return new RectangleF(label.Right - SwitchWidth * scale - 36 * scale, label.Bottom + 14 * scale, SwitchWidth * scale, SwitchHeight * scale);
    }

    private const float PutBackSize = 18;

    /// <summary>
    /// Where the put-back button is: a small push button under the switch, kept to the side away from
    /// the screw the panel hangs on, so the hanging panel never covers it. It closes the panel again
    /// without touching the mode.
    /// </summary>
    public static RectangleF PutBackRect(Size size, bool right, float scale)
    {
        // The button goes under the switch, on the far side from the pivot.
        var label = LabelRect(size, right, scale);
        var sw = SwitchRect(size, right, scale);
        float s = PutBackSize * scale;
        float x = right ? label.Right - 92 * scale : label.X + 8 * scale;
        return new RectangleF(x, sw.Bottom + 22 * scale, s, s);
    }

    /// <summary>The board behind the panel: the switch, its label and the put-back button.</summary>
    /// <param name="size">The board's size in pixels, the panel's own.</param>
    /// <param name="right">The switch sits on the right, away from the screw the panel hangs from.</param>
    /// <param name="on">Cheat mode as it is now; the title offers the other way.</param>
    /// <param name="lever">Runs 0 (off) to 1 (on) and moves the switch's knob.</param>
    /// <param name="scale">The display's scale (1 at 96 dpi).</param>
    /// <param name="t">The theme to paint in.</param>
    /// <param name="press">How far the put-back button's cap is pushed in, 0 (out) to 1 (all the way).</param>
    /// <param name="pulse">How bright the words on the parts you can click glow now, 0 to 1: they
    /// breathe like the charges, so they stand out from the rest of the board.</param>
    /// <param name="plain">Optimised mode: the same parts, without the LED glint (the form doesn't animate them).</param>
    public static Bitmap Paint(Size size, bool right, bool on, float lever, float scale, OverlayTheme t, float press = 0, float pulse = 0, bool plain = false)
    {
        // Start from the cached still part of the board.
        var bmp = new Bitmap(Math.Max(1, size.Width), Math.Max(1, size.Height), PixelFormat.Format32bppPArgb);
        using var g = Graphics.FromImage(bmp);
        g.Clear(Color.Transparent);
        g.DrawImageUnscaled(Still(size, right, on, scale, t), 0, 0);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        // Only the parts that move or pulse are drawn each frame.
        DrawSwitch(g, SwitchRect(size, right, scale), lever, scale, t, pulse, plain);
        DrawPutBack(g, PutBackRect(size, right, scale), press, scale, t, pulse);
        return bmp;
    }

    // The cached still board, and what it was drawn for.
    private static Bitmap? _still;
    private static (Size, bool, bool, float, OverlayTheme, bool)? _stillKey;

    /// <summary>
    /// The label as a hand-written sticky note taped to the board (the default), or off for the older
    /// printed patch.
    /// </summary>
    public static bool StickyNote { get; set; } = true;

    /// <summary>
    /// Everything on the board that doesn't change while it shows: the board, its traces and parts,
    /// the mounting holes and the label. Drawn once and kept until the size, side, mode, scale or
    /// theme changes, since the board repaints a dozen times a second for the pulse.
    /// </summary>
    private static Bitmap Still(Size size, bool right, bool on, float scale, OverlayTheme t)
    {
        // Reuse the cached board if nothing it depends on changed.
        var key = (size, right, on, scale, t, StickyNote);
        if (_still != null && _stillKey == key) return _still;
        _still?.Dispose();
        _still = OverlayPainter.Blank(Math.Max(1, size.Width), Math.Max(1, size.Height), out var graphics);
        _stillKey = key;
        using var g = graphics;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;

        // The board: a rounded green rectangle with traces and parts clipped inside it.
        var r = new RectangleF(0, 0, size.Width, size.Height);
        using (var path = OverlayPainter.Rounded(r, 9 * scale))
        {
            using (var fill = new SolidBrush(BoardGreen))
                g.FillPath(fill, path);
            var clip = g.Clip;
            g.SetClip(path);
            DrawTraces(g, size, scale);
            DrawParts(g, size, right, scale);
            g.Clip = clip;
            using var edge = new Pen(Color.FromArgb(255, 30, 90, 52), 1.2f * scale);
            g.DrawPath(edge, path);
        }

        // Plated mounting holes where the screws were.
        foreach (var c in OverlayPainter.ScrewCentres(size, scale)) MountingHole(g, c, scale);

        // The label with the switch's words.
        DrawLabel(g, LabelRect(size, right, scale), on, t, scale);
        return _still;
    }

    // ---- the label and the switch ----

    private static readonly Dictionary<(float, bool), SizeF> LabelSizes = [];

    /// <summary>
    /// The label's size at a scale. Its height doesn't depend on the mode (the title is one line
    /// either way). Measured once per scale (and look): the board asks for it several times a frame
    /// while it pulses.
    /// </summary>
    private static SizeF MeasureLabel(float scale)
    {
        lock (LabelSizes)
        {
            // Measure once per scale and keep it.
            var key = (scale, StickyNote);
            if (!LabelSizes.TryGetValue(key, out var size)) LabelSizes[key] = size = StickyNote ? LayOutNote(scale).Size : Measure(scale);
            return size;
        }
    }

    private static SizeF Measure(float scale)
    {
        using var fonts = new LabelFonts(scale);
        using var g = Graphics.FromHwnd(IntPtr.Zero);
        // The label's height: title, what it does, and the note.
        float w = (LabelWidth - 2 * LabelPad) * scale;
        float h = fonts.Title.GetHeight(96f) + 4 * scale
                  + g.MeasureString(Caps(AdviceText.CheatSwitchWhat), fonts.Body, (int)w).Height + 6 * scale
                  + g.MeasureString(Caps(AdviceText.CheatSwitchNote), fonts.Note, (int)w).Height;
        return new SizeF(LabelWidth * scale, h + 2 * LabelPad * scale);
    }

    private static RectangleF LabelRect(Size size, bool right, float scale)
    {
        var m = MeasureLabel(scale);
        // On the side away from the pivot screw.
        float x = right ? size.Width - Margin * scale - m.Width : Margin * scale;
        return new RectangleF(x, Margin * scale + 4 * scale, m.Width, m.Height);
    }

    /// <summary>A clean patch of solder mask framed in silkscreen, holding the switch's words.</summary>
    private static void DrawLabel(Graphics g, RectangleF r, bool on, OverlayTheme t, float scale)
    {
        if (StickyNote) { DrawStickyNote(g, r, on, scale); return; }
        // Dark patch with a thin silkscreen border.
        using var fill = new SolidBrush(LabelFill);
        g.FillRectangle(fill, r);
        using var silk = new Pen(Silk, 1 * scale);
        g.DrawRectangle(silk, r.X, r.Y, r.Width, r.Height);
        // Corner ticks, like a placement outline.
        float k = 5 * scale;
        using var tick = new Pen(Silk, 2 * scale);
        foreach (var (x, y, dx, dy) in new[] { (r.Left, r.Top, 1, 1), (r.Right, r.Top, -1, 1), (r.Left, r.Bottom, 1, -1), (r.Right, r.Bottom, -1, -1) })
        {
            g.DrawLine(tick, x, y, x + dx * k, y);
            g.DrawLine(tick, x, y, x, y + dy * k);
        }

        using var fonts = new LabelFonts(scale);
        // Title (red when it would turn cheat mode on), what it does, then the note.
        float pad = LabelPad * scale, w = r.Width - 2 * pad, y0 = r.Y + pad;
        using var white = new SolidBrush(Silk);
        using var red = new SolidBrush(t.Bad);
        using var dim = new SolidBrush(Color.FromArgb(200, Silk));
        g.DrawString(Caps(AdviceText.CheatSwitchTitle(on)), fonts.Title, on ? white : red, r.X + pad, y0);
        y0 += fonts.Title.GetHeight(96f) + 4 * scale;
        string what = Caps(AdviceText.CheatSwitchWhat);
        var whatSize = g.MeasureString(what, fonts.Body, (int)w);
        g.DrawString(what, fonts.Body, white, new RectangleF(r.X + pad, y0, w, whatSize.Height));
        y0 += whatSize.Height + 6 * scale;
        g.DrawString(Caps(AdviceText.CheatSwitchNote), fonts.Note, dim, new RectangleF(r.X + pad, y0, w, r.Bottom - y0));
    }

    // The sticky note's sizes, in 96-DPI pixels: the paper's width, its margins, and the scrawl's
    // sizes. Rock Salt reaches far above and below its line, so the lines are spaced wide apart.
    private const float NoteWidth = 168, NotePad = 9, NoteText = 9.5f, NoteLine = 2.05f, NoteGap = 7, TapeText = 12.5f;

    /// <summary>Where everything on the sticky note goes, worked out once per scale.</summary>
    private sealed record NoteLayout(SizeF Size, float TapeHeight, List<string> What, List<string> Note, float LineStep);

    private static NoteLayout LayOutNote(float scale)
    {
        using var g = Graphics.FromHwnd(IntPtr.Zero);
        using var body = new Font(HandFamily(), NoteText * scale, FontStyle.Regular, GraphicsUnit.Pixel);
        float width = (NoteWidth - 2 * NotePad) * scale;
        var what = WrapScrawl(g, AdviceText.CheatSwitchWhat, body, width);
        var note = WrapScrawl(g, AdviceText.CheatSwitchNote, body, width);
        float step = NoteText * NoteLine * scale, tape = TapeText * 2.3f * scale;
        // The tape's height, the lines with a gap between the two paragraphs, and a margin at the
        // bottom; the tape's ends stick out past the paper's sides.
        float height = tape + 4 * scale + (what.Count + note.Count) * step + NoteGap * scale + 10 * scale;
        return new NoteLayout(new SizeF((NoteWidth + 12) * scale, height), tape, what, note, step);
    }

    private static readonly Dictionary<float, NoteLayout> NoteLayouts = [];

    /// <summary>
    /// The label as a sticky note, pale yellow and a little crooked, held on by a strip of masking
    /// tape across its top that is a little wider than it. The title is scrawled on the tape in
    /// marker (red when it would turn cheat mode on, black when it would turn it off); what it does
    /// and the note are scrawled on the paper in black.
    /// </summary>
    private static void DrawStickyNote(Graphics g, RectangleF r, bool on, float scale)
    {
        NoteLayout lay;
        lock (NoteLayouts) if (!NoteLayouts.TryGetValue(scale, out lay!)) NoteLayouts[scale] = lay = LayOutNote(scale);
        var state = g.Save();
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.AntiAlias;
        var family = HandFamily();

        // The paper, under the tape: as wide as NoteWidth, a little crooked.
        var note = new RectangleF(r.X + (r.Width - NoteWidth * scale) / 2 + 3 * scale, r.Y + lay.TapeHeight * 0.45f, NoteWidth * scale, r.Height - lay.TapeHeight * 0.45f);
        Tilt(g, note, -1.2f);
        // A soft shadow that spreads towards the bottom right, where the paper lifts off the board.
        PointF[] shade = [new(note.X + 2 * scale, note.Y + 3 * scale), new(note.Right + 2 * scale, note.Y + 3 * scale),
                          new(note.Right + 4 * scale, note.Bottom + 5 * scale), new(note.X + 3 * scale, note.Bottom + 3 * scale)];
        using (var shadow = new SolidBrush(Color.FromArgb(90, 0, 0, 0))) g.FillPolygon(shadow, shade);
        using (var paper = new LinearGradientBrush(note, Color.FromArgb(255, 255, 244, 160), Color.FromArgb(255, 248, 228, 124), LinearGradientMode.Vertical))
            g.FillRectangle(paper, note);
        Grain(g, note, new Random(13), scale, 0.12f, 22); // a faint paper grain

        // The writing, in black, line by line under the tape.
        using (var body = new Font(family, NoteText * scale, FontStyle.Regular, GraphicsUnit.Pixel))
        using (var pen = new SolidBrush(Color.FromArgb(235, 24, 24, 28)))
        {
            float x = note.X + NotePad * scale, y = r.Y + lay.TapeHeight + 4 * scale;
            var rng = new Random(77);
            foreach (var line in lay.What) { Scrawl(g, line, body, pen, x, y, rng, scale, marker: false); y += lay.LineStep; }
            y += NoteGap * scale;
            foreach (var line in lay.Note) { Scrawl(g, line, body, pen, x, y, rng, scale, marker: false); y += lay.LineStep; }
        }
        g.Restore(state);
        state = g.Save();
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.AntiAlias;

        // The tape across the top, wider than the paper, at its own angle, always reading ENABLE
        // CHEAT MODE in red; with cheat mode on, a second, shorter strip is stuck crooked over
        // ENABLE with DISABLE written on it in black.
        string title = Caps(AdviceText.CheatSwitchTitle(false));
        var tape = new RectangleF(r.X, r.Y, r.Width, lay.TapeHeight);
        using var titleFont = FitFont(g, family, title, TapeText * scale, tape.Width - 16 * scale, FontStyle.Regular);
        float textW = ScrawlWidth(g, title, titleFont);
        // Rock Salt sits low in its line box: lift it so the writing is centred on the tape.
        float textY = tape.Y + (tape.Height - titleFont.Size * 1.5f) / 2 - titleFont.Size * 0.42f, textX = tape.X + (tape.Width - textW) / 2;
        Tilt(g, tape, 1.2f);
        MaskingTape(g, tape, scale, new Random(31));
        using (var red = new SolidBrush(Color.FromArgb(240, 196, 22, 22)))
            Scrawl(g, title, titleFont, red, textX, textY, new Random(9), scale, marker: true);
        if (on)
        {
            // The patch: over the first word, a little crooked, its own torn ends.
            string first = title.Split(' ')[0], over = Caps(AdviceText.CheatSwitchTitle(true)).Split(' ')[0];
            float firstW = ScrawlWidth(g, first, titleFont), overW = ScrawlWidth(g, over, titleFont);
            float patchW = Math.Max(firstW, overW) + 12 * scale;
            var patch = new RectangleF(textX + firstW / 2 - patchW / 2 - 1 * scale, tape.Y - tape.Height * 0.06f, patchW, tape.Height * 1.08f);
            Tilt(g, patch, -3.5f);
            MaskingTape(g, patch, scale, new Random(57));
            using var black = new SolidBrush(Color.FromArgb(240, 26, 26, 30));
            Scrawl(g, over, titleFont, black, patch.X + (patch.Width - overW) / 2, textY - tape.Y + patch.Y, new Random(5), scale, marker: true);
        }        g.Restore(state);
    }

    // Fine specks, some light and some dark, about <density> of them per square pixel.
    private static void Grain(Graphics g, RectangleF r, Random rng, float scale, float density, int alpha)
    {
        using var light = new SolidBrush(Color.FromArgb(alpha, 255, 248, 222));
        using var dark = new SolidBrush(Color.FromArgb(alpha, 120, 94, 50));
        int count = (int)(r.Width * r.Height / (scale * scale) * density);
        float dot = 0.8f * scale;
        for (int i = 0; i < count; i++)
            g.FillRectangle(rng.Next(2) == 0 ? light : dark, r.X + rng.NextSingle() * r.Width, r.Y + rng.NextSingle() * r.Height, dot, dot);
    }

    // Turns the drawing about the middle of a rectangle.
    private static void Tilt(Graphics g, RectangleF r, float degrees)
    {
        g.TranslateTransform(r.X + r.Width / 2, r.Y + r.Height / 2);
        g.RotateTransform(degrees);
        g.TranslateTransform(-(r.X + r.Width / 2), -(r.Y + r.Height / 2));
    }

    // The biggest size, up to max, at which the text's scrawl fits the width.
    private static Font FitFont(Graphics g, FontFamily family, string text, float max, float width, FontStyle style)
    {
        for (float size = max; ; size -= 0.5f)
        {
            var font = new Font(family, size, style, GraphicsUnit.Pixel);
            if (ScrawlWidth(g, text, font) <= width || size <= 8) return font;
            font.Dispose();
        }
    }

    private static readonly StringFormat Typographic = new(StringFormat.GenericTypographic) { FormatFlags = StringFormatFlags.MeasureTrailingSpaces };

    // How far one letter moves the pen on, a little tighter than typeset: hands crowd their letters.
    private static float Advance(Graphics g, char c, Font font) =>
        c == ' ' ? font.Size * 0.55f : g.MeasureString(c.ToString(), font, PointF.Empty, Typographic).Width * 0.94f;

    private static float ScrawlWidth(Graphics g, string text, Font font) => text.Sum(c => Advance(g, c, font));

    // Words into lines that fit the width.
    private static List<string> WrapScrawl(Graphics g, string text, Font font, float width)
    {
        var lines = new List<string>();
        string line = "";
        foreach (var word in text.Split(' '))
        {
            string tried = line.Length == 0 ? word : line + " " + word;
            if (line.Length > 0 && ScrawlWidth(g, tried, font) > width) { lines.Add(line); line = word; }
            else line = tried;
        }
        if (line.Length > 0) lines.Add(line);
        return lines;
    }

    /// <summary>
    /// Text in a careless hand: each letter a little tilted, off the line and a different size, the
    /// line itself drifting. A marker goes over each letter twice, a hair apart, for its thick wet stroke.
    /// </summary>
    private static void Scrawl(Graphics g, string text, Font font, Brush ink, float x, float y, Random rng, float scale, bool marker)
    {
        float drift = 0, slope = (rng.NextSingle() - 0.5f) * 0.05f;
        char prev = ' ';
        foreach (char c in text)
        {
            float step = Advance(g, c, font);
            // Rock Salt's 6 curls over a decimal point after it: draw the point a little to the
            // right, without moving anything else.
            float nudge = c == '.' && prev == '6' ? font.Size * 0.2f : 0;
            if (c != ' ')
            {
                float size = font.Size * (0.94f + rng.NextSingle() * 0.12f); // Rock Salt is rough already: a light touch
                using var letter = new Font(font.FontFamily, size, font.Style, GraphicsUnit.Pixel);
                var state = g.Save();
                g.TranslateTransform(x + nudge + step / 2, y + drift + (rng.NextSingle() - 0.5f) * 1.4f * scale + font.Size / 2);
                g.RotateTransform((rng.NextSingle() - 0.5f) * 8);
                g.DrawString(c.ToString(), letter, ink, -step / 2, -size / 2, Typographic);
                if (marker) g.DrawString(c.ToString(), letter, ink, -step / 2 + 0.6f * scale, -size / 2 + 0.3f * scale, Typographic);
                g.Restore(state);
            }
            x += step + (rng.NextSingle() - 0.4f) * 0.8f * scale;
            drift += slope * step;
            prev = c;
        }
    }

    /// <summary>The scrawl's font: Rock Salt, built into the exe, or a plain one if it won't load.</summary>
    private static FontFamily HandFamily() => EmbeddedFonts.RockSalt ?? FontFamily.GenericSansSerif;

    /// <summary>
    /// The cheat switch soldered to the board on three gold legs, with a red LED that lights when it
    /// is on: a toggle whose lever tips from OFF to ON, or in optimised mode a flat slide switch.
    /// </summary>
    private static void DrawSwitch(Graphics g, RectangleF r, float lever, float scale, OverlayTheme t, float pulse, bool plain)
    {
        using var small = OverlayTheme.Roulette.FontAt(10, scale);
        using var silk = new SolidBrush(Silk);

        // Legs and their pads first, so the body sits on them.
        using var pad = new SolidBrush(Copper);
        // An on/off toggle has two terminals: one gold leg out of each end of its frame.
        // Level with the middle of the body as it shows, its dark front strip included.
        float k = (r.Width - 8 * scale) / 52f, bodyMid = r.Y + r.Height / 2 - 1 * scale + 1.25f * k;
        float leg = 4 * scale, legY = bodyMid - 1.5f * scale;
        g.FillRectangle(pad, r.X + 4 * scale - leg, legY, leg, 3 * scale);
        g.FillRectangle(pad, r.Right - 4 * scale, legY, leg, 3 * scale);

        // The same toggle in both modes; optimised, the form just doesn't animate it.
        LightSwitch(g, r, Math.Clamp(lever, 0, 1) * 2 - 1, scale); // -1 off (leaning left) to 1 on (leaning right)

        // Silkscreen around it: OFF on its left and ON on its right, level with it and glowing; the
        // part number under it; the LED after ON.
        float textY = r.Y + (r.Height - small.GetHeight(96f)) / 2;
        var offAt = new PointF(r.X - g.MeasureString("OFF", small).Width - 3 * scale, textY - 2 * scale);
        var onAt = new PointF(r.Right + 5 * scale, textY - 1 * scale);
        GlowingText(g, "OFF", small, offAt, t, pulse, scale);
        GlowingText(g, "ON", small, onAt, t, pulse, scale);
        g.DrawString("SW1", small, silk, r.X, r.Bottom + 6 * scale);
        float led = 6 * scale, lx = onAt.X + g.MeasureString("ON", small).Width + 4 * scale, ly = r.Y + (r.Height - led) / 2 + 1 * scale;
        // The LED glows red when the switch is on.
        bool lit = lever > 0.5f;
        if (lit)
        {
            using var glow = new SolidBrush(Color.FromArgb(70, 255, 40, 30));
            g.FillEllipse(glow, lx - led * 0.6f, ly - led * 0.6f, led * 2.2f, led * 2.2f);
        }
        using (var ledFill = new SolidBrush(lit ? Color.FromArgb(255, 255, 60, 45) : Color.FromArgb(255, 70, 20, 18)))
            g.FillEllipse(ledFill, lx, ly, led, led);
        if (!plain)
        {
            // A glint on the LED's dome.
            using var glint = new SolidBrush(Color.FromArgb(lit ? 200 : 90, 255, 255, 255));
            g.FillEllipse(glint, lx + led * 0.22f, ly + led * 0.18f, led * 0.32f, led * 0.28f);
        }
    }

    /// <summary>
    /// A board toggle switch seen like the push button, from the front and a little below: a black
    /// body with a raised grey rim round a dark hole, a ridged barrel in the hole, and a short, thick
    /// paddle coming out of the barrel. Barrel and paddle are one piece: as the paddle tips from left
    /// (off) to right (on), the barrel turns with it, its ridges sliding past and its brightest band
    /// following the paddle's base. Drawn in a 52-unit-wide space scaled to the body.
    /// </summary>
    private static void LightSwitch(Graphics g, RectangleF r, float s, float scale)
    {
        float k = (r.Width - 8 * scale) / 52f;
        float cx = r.X + r.Width / 2, cy = r.Y + r.Height / 2 - 1 * scale;
        // Its own rounded rectangle, so it borrows nothing from the rest of the overlay.
        static GraphicsPath Round(RectangleF b, float radius)
        {
            var path = new GraphicsPath();
            float d = 2 * radius;
            path.AddArc(b.X, b.Y, d, d, 180, 90);
            path.AddArc(b.Right - d, b.Y, d, d, 270, 90);
            path.AddArc(b.Right - d, b.Bottom - d, d, d, 0, 90);
            path.AddArc(b.X, b.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }
        RectangleF Box(float w, float h, float dx = 0, float dy = 0) => new(cx - w * k / 2 + dx * k, cy - h * k / 2 + dy * k, w * k, h * k);

        // The body: a drop shadow, a dark front strip under it, then its face.
        using (var path = Round(new RectangleF(cx - 26 * k + 1.5f * k, cy - 10 * k + 3 * k, 52 * k, 22 * k), 2.5f * k))
        using (var shadow = new SolidBrush(Color.FromArgb(102, 0, 0, 0))) g.FillPath(shadow, path);
        using (var path = Round(Box(52, 20, 0, 2.5f), 2.5f * k))
        using (var front = new SolidBrush(Color.FromArgb(255, 12, 12, 13))) g.FillPath(front, path);
        var face = Box(52, 20);
        using (var path = Round(face, 2.5f * k))
        using (var fill = new LinearGradientBrush(RectangleF.Inflate(face, 0, 0.5f), Color.Black, Color.Black, LinearGradientMode.Vertical))
        {
            fill.InterpolationColors = new ColorBlend
            {
                Colors = [Color.FromArgb(255, 46, 46, 50), Color.FromArgb(255, 24, 24, 27), Color.FromArgb(255, 24, 24, 27)],
                Positions = [0f, 0.3f, 1f],
            };
            g.FillPath(fill, path);
        }
        // The raised rim, and the hole in it.
        using (var path = Round(Box(30, 16), 2 * k))
        using (var rim = new SolidBrush(Color.FromArgb(255, 60, 60, 64))) g.FillPath(rim, path);
        var hole = Box(24, 10);
        float hw = 24, hh = 10, R = hw / 2;
        using (var path = Round(hole, 1.2f * k))
        using (var dark = new SolidBrush(Color.FromArgb(255, 4, 4, 5))) g.FillPath(dark, path);

        // The barrel, inside the hole: brightest at the paddle's base, which turns with it.
        float a = s * 1.0f;
        float bx0 = cx + (float)Math.Sin(a) * hw * 0.5f * k;
        float bp = Math.Clamp((bx0 - hole.X) / hole.Width, 0.08f, 0.92f);
        var clip = g.Clip;
        g.SetClip(hole, CombineMode.Intersect);
        using (var barrel = new LinearGradientBrush(RectangleF.Inflate(hole, 0.5f, 0), Color.Black, Color.Black, LinearGradientMode.Horizontal))
        {
            barrel.InterpolationColors = new ColorBlend
            {
                Colors = [Color.FromArgb(255, 44, 43, 40), Color.FromArgb(255, 132, 129, 119), Color.FromArgb(255, 235, 231, 216), Color.FromArgb(255, 132, 129, 119), Color.FromArgb(255, 40, 38, 36)],
                Positions = [0f, Math.Max(0.001f, bp - 0.34f), bp, Math.Min(0.999f, bp + 0.34f), 1f],
            };
            g.FillRectangle(barrel, hole);
        }
        using (var round = new LinearGradientBrush(RectangleF.Inflate(hole, 0, 0.5f), Color.Black, Color.Black, LinearGradientMode.Vertical))
        {
            round.InterpolationColors = new ColorBlend
            {
                Colors = [Color.FromArgb(26, 255, 255, 255), Color.FromArgb(0, 128, 128, 128), Color.FromArgb(102, 0, 0, 0)],
                Positions = [0f, 0.5f, 1f],
            };
            g.FillRectangle(round, hole);
        }
        // Its ridges, spaced out from the paddle's base as they are from each other.
        float hb = (hh * 0.72f / 2 * 0.85f) / R;
        for (int sd = -1; sd <= 1; sd += 2)
            for (int i = 1; i <= 14; i++)
            {
                double ang = a + sd * (hb + i * hb);
                float fade = (float)Math.Cos(ang);
                if (fade <= 0.08f) continue;
                float x = cx + (float)Math.Sin(ang) * R * k;
                using var darkLine = new Pen(Color.FromArgb((int)(255 * 0.32f * fade), 0, 0, 0), 0.55f * k);
                using var lightLine = new Pen(Color.FromArgb((int)(255 * 0.10f * fade), 255, 255, 255), 0.4f * k);
                g.DrawLine(darkLine, x, hole.Y, x, hole.Bottom);
                g.DrawLine(lightLine, x + 0.6f * k, hole.Y, x + 0.6f * k, hole.Bottom);
            }
        g.Clip = clip;
        using (var path = Round(hole, 1.2f * k))
        using (var holeEdge = new Pen(Color.FromArgb(153, 0, 0, 0), 0.8f * k)) g.DrawPath(holeEdge, path);

        // The paddle: a short, thick block out of the barrel, in an oblique view from a little below.
        const float K = 0.075f, L = 19;
        float Rb = R, Lp = L * 0.62f * 1.16f - R * 0.33f, h = hh * 0.72f / 2 * 0.85f, w0 = (hh - 1) / 2, w1 = hh * 0.72f / 2;
        float sinA = (float)Math.Sin(a), cosA = (float)Math.Cos(a);
        float tvx = cosA, tvz = -sinA;
        int sg = a < 0 ? 1 : -1;
        PointF P(float rr, float ss, float yy) => new(cx + (rr * sinA + ss * h * tvx) * k, cy + (-yy - K * (rr - Rb) * Math.Max(0, cosA)) * k);
        float W(float rr) => w0 + (w1 - w0) * (rr - Rb) / Lp;
        PointF V(float rr, float ss, float ys) => P(rr, ss, ys * W(rr));
        float r0 = Rb, r1 = Rb + Lp;
        Color Shade(float nx, float ny, float nz)
        {
            float d = Math.Max(0, nx * -0.35f + ny * 0.55f + nz * 0.76f), f = 0.62f + 0.4f * d;
            return Color.FromArgb(255, Math.Min(255, (int)(252 * f)), Math.Min(255, (int)(248 * f)), Math.Min(255, (int)(236 * f)));
        }
        void Face(PointF[] pts, Color fill, int outlineAlpha)
        {
            using (var b = new SolidBrush(fill)) g.FillPolygon(b, pts);
            using var outline = new Pen(Color.FromArgb(outlineAlpha, 70, 66, 58), 0.5f * k) { LineJoin = LineJoin.Round };
            g.DrawPolygon(outline, pts);
        }
        PointF[] side = [V(r0, sg, 1), V(r1, sg, 1), V(r1, sg, -1), V(r0, sg, -1)];
        using (var shadow = new SolidBrush(Color.FromArgb(46, 0, 0, 0)))
            g.FillPolygon(shadow, side.Select(p => new PointF(p.X, p.Y + 0.7f * k)).ToArray());
        Face([V(r0, -1, -1), V(r1, -1, -1), V(r1, 1, -1), V(r0, 1, -1)], Shade(0, -1, 0), 115);
        Face(side, Shade(sg * tvx, 0, sg * tvz), 128);
        using (var hi = new Pen(Color.FromArgb(140, 255, 255, 255), 0.5f * k))
            g.DrawLine(hi, side[0].X, side[0].Y + 0.35f * k, side[1].X, side[1].Y + 0.35f * k);
        if (cosA > 0.02f)
            Face([V(r1, -1, 1), V(r1, 1, 1), V(r1, 1, -1), V(r1, -1, -1)], Shade(sinA, 0, cosA), 128);
    }
    /// <summary>
    /// Silkscreen words on a part you can click: white, with a halo in the panel's charge colour
    /// that breathes with <paramref name="pulse"/> like the charges do.
    /// </summary>
    private static void GlowingText(Graphics g, string text, Font font, PointF at, OverlayTheme t, float pulse, float scale)
    {
        // The text as an outline we can stroke.
        using var path = new GraphicsPath();
        using (var format = StringFormat.GenericTypographic)
            path.AddString(text, font.FontFamily, (int)font.Style, font.Size, new PointF(at.X + 1 * scale, at.Y + 1 * scale), format);
        // Brighter glow as the pulse rises.
        int alpha = Math.Clamp(60 + (int)(170 * pulse), 0, 255);
        // A wide faint halo, then a tighter brighter one, then the fill.
        using (var wide = new Pen(Color.FromArgb(alpha / 3, t.Charge), (3 + 4 * pulse) * scale) { LineJoin = LineJoin.Round })
            g.DrawPath(wide, path);
        using (var near = new Pen(Color.FromArgb(alpha, t.Charge), (1.2f + 1.2f * pulse) * scale) { LineJoin = LineJoin.Round })
            g.DrawPath(near, path);
        using var fill = new SolidBrush(OverlayPainter.Blend(Silk, t.Charge, 0.35f * pulse)); // both opaque: so is the blend
        g.FillPath(fill, path);
    }

    /// <summary>
    /// A tactile push button: a square black body on four gold legs with a round grey cap, "PUT PANEL
    /// BACK" printed beside it. <paramref name="press"/> runs 0 (out) to 1 (pushed all the way in).
    /// </summary>
    private static void DrawPutBack(Graphics g, RectangleF r, float press, float scale, OverlayTheme t, float pulse)
    {
        using var pad = new SolidBrush(Copper);
        // Four gold legs, then the body.
        float leg = 3 * scale;
        foreach (var (x, y) in new[] { (r.Left - leg, r.Top + 2 * scale), (r.Right, r.Top + 2 * scale), (r.Left - leg, r.Bottom - 5 * scale), (r.Right, r.Bottom - 5 * scale) })
            g.FillRectangle(pad, x, y, leg, 3 * scale);
        RaisedPutBack(g, r, Math.Clamp(press, 0, 1), scale); // optimised, the form keeps it out

        using var small = OverlayTheme.Roulette.FontAt(10, scale);
        float h = small.GetHeight(96f);
        GlowingText(g, "PUT PANEL BACK", small, new PointF(r.Right + 7 * scale, r.Y + (r.Height - h) / 2 - 1 * scale), t, pulse, scale);
    }

    /// <summary>
    /// A strip of masking tape over rect, in whatever transform is set: ripped ends with uneven
    /// bites, slightly wavy long edges, a faint shadow, the beige crepe and
    /// its grit. Seeded by rng, so it looks the same every time.
    /// </summary>
    private static void MaskingTape(Graphics g, RectangleF tape, float scale, Random rng)
    {
        var outline = new List<PointF>();
        // A ripped end from top to bottom (dir = +1, the right end) or bottom to top (dir = -1, the left end).
        void RippedEnd(float x, int dir)
        {
            float y = dir > 0 ? tape.Y : tape.Bottom, end = dir > 0 ? tape.Bottom : tape.Y;
            while (dir > 0 ? y < end : y > end)
            {
                bool big = rng.Next(5) == 0;
                float bite = (big ? 2.2f + rng.NextSingle() * 2.6f : rng.NextSingle() * 1.6f) * scale;
                outline.Add(new PointF(x - dir * bite, y));
                if (rng.Next(6) == 0) rng.NextSingle(); // keeps the same tear as before
                y += dir * (0.5f + rng.NextSingle() * (big ? 2.4f : 1.4f)) * scale;
            }
            outline.Add(new PointF(x - dir * rng.NextSingle() * 1.2f * scale, end));
        }
        // A long edge, slightly wavy.
        void LongEdge(float y, float from, float to)
        {
            int steps = Math.Max(4, (int)(Math.Abs(to - from) / (6 * scale)));
            for (int i = 1; i < steps; i++)
                outline.Add(new PointF(from + (to - from) * i / steps, y + (rng.NextSingle() - 0.5f) * 0.7f * scale));
        }
        LongEdge(tape.Y, tape.X, tape.Right);
        RippedEnd(tape.Right, 1);
        LongEdge(tape.Bottom, tape.Right, tape.X);
        RippedEnd(tape.X, -1);
        var pts = outline.ToArray();

        using (var shadow = new SolidBrush(Color.FromArgb(60, 0, 0, 0)))
            g.FillPolygon(shadow, pts.Select(p => new PointF(p.X + 0.8f * scale, p.Y + 1.2f * scale)).ToArray());
        using (var crepe = new LinearGradientBrush(RectangleF.Inflate(tape, 0, 1), Color.FromArgb(236, 238, 228, 196), Color.FromArgb(236, 216, 204, 164), LinearGradientMode.Vertical))
            g.FillPolygon(crepe, pts);
       // Grit: uneven translucency, a crease or two, crepe wrinkles and fine grain, inside the tape.
        using var tapePath = new GraphicsPath();
        tapePath.AddPolygon(pts);
        var clip = g.Clip;
        g.SetClip(tapePath, CombineMode.Intersect);
        for (int i = 0; i < 5; i++)
        {
            float bw = tape.Width * (0.15f + rng.NextSingle() * 0.25f);
            using var blotch = new SolidBrush(Color.FromArgb(28 + rng.Next(30), rng.Next(2) == 0 ? Color.White : Color.FromArgb(255, 120, 100, 60)));
            g.FillEllipse(blotch, tape.X + rng.NextSingle() * tape.Width - bw / 2, tape.Y + (rng.NextSingle() - 0.3f) * tape.Height, bw, tape.Height * 0.8f);
        }
        using (var crease = new Pen(Color.FromArgb(50, 90, 76, 40), 0.6f * scale))
            for (int i = 0; i < 3; i++)
            {
                float x0 = tape.X + rng.NextSingle() * tape.Width;
                g.DrawLine(crease, x0, tape.Y, x0 + (rng.NextSingle() - 0.5f) * 10 * scale, tape.Bottom);
            }
        // Masking tape's crepe: fine wrinkles running across the strip, close together and uneven.
        using (var wrinkle = new Pen(Color.FromArgb(34, 110, 92, 52), 0.5f * scale))
        using (var ridge = new Pen(Color.FromArgb(40, 255, 252, 236), 0.5f * scale))
            for (float x = tape.X; x < tape.Right; x += (0.9f + rng.NextSingle() * 1.6f) * scale)
            {
                float lean = (rng.NextSingle() - 0.5f) * 1.5f * scale;
                g.DrawLine(rng.Next(3) == 0 ? ridge : wrinkle, x, tape.Y, x + lean, tape.Bottom);
            }
        // Darker grime along the ripped ends, where fingers held it.
        using (var grime = new Pen(Color.FromArgb(40, 90, 70, 36), 2.5f * scale))
        {
            g.DrawLine(grime, tape.X + 1 * scale, tape.Y, tape.X + 1 * scale, tape.Bottom);
            g.DrawLine(grime, tape.Right - 1 * scale, tape.Y, tape.Right - 1 * scale, tape.Bottom);
        }
        Grain(g, tape, rng, scale, 0.9f, 36);
        g.Clip = clip;
    }
    /// <summary>
    /// The button with a little depth: a near-black square body and a light grey round cap on a
    /// dark ring. Out, the cap's top stands a little above its grey side; pressed, it sinks onto it
    /// and dims.
    /// </summary>
    private static void RaisedPutBack(Graphics g, RectangleF r, float press, float scale)
    {
        // A soft shadow on the board.
        using (var shadow = new SolidBrush(Color.FromArgb(90, 0, 0, 0)))
            g.FillRectangle(shadow, r.X + 1 * scale, r.Y + 2 * scale, r.Width, r.Height);
        // The near-black body.
        using (var body = new LinearGradientBrush(r, Color.FromArgb(255, 36, 36, 39), Color.FromArgb(255, 18, 18, 20), LinearGradientMode.Vertical))
            g.FillRectangle(body, r);
        using (var rim = new Pen(Color.FromArgb(255, 72, 72, 76), 1 * scale)) g.DrawRectangle(rim, r.X, r.Y, r.Width, r.Height);

        // The cap: a dark ring, its grey side, then its top, raised 1.3 pixels when out.
        float cap = r.Width * 0.62f, cx = r.X + r.Width / 2, cy = r.Y + r.Height / 2;
        float ring = cap / 2 + 0.7f * scale;
        using (var dark = new SolidBrush(Color.FromArgb(255, 10, 10, 11)))
            g.FillEllipse(dark, cx - ring, cy - ring + 0.4f * scale, ring * 2, ring * 2);
        var sideCircle = new RectangleF(cx - cap / 2, cy - cap / 2, cap, cap);
        using (var side = new SolidBrush(Color.FromArgb(255, 70, 70, 70))) g.FillEllipse(side, sideCircle);
        float lift = 1.3f * (1 - press) * scale, k = 1 - 0.3f * press;
        var top = new RectangleF(sideCircle.X, sideCircle.Y - lift, cap, cap);
        Color Dim(int r0, int g0, int b0) => Color.FromArgb(255, (int)(r0 * k), (int)(g0 * k), (int)(b0 * k));
        using var topFill = new LinearGradientBrush(RectangleF.Inflate(top, 0, 0.5f), Dim(215, 215, 210), Dim(120, 120, 118), LinearGradientMode.Vertical);
        g.FillEllipse(topFill, top);
    }
    // ---- the board itself ----

    /// <summary>
    /// Copper traces under the mask: runs of straight and 45-degree segments from the edges, each
    /// ending in a via. Seeded, so the board looks the same every time.
    /// </summary>
    private static void DrawTraces(Graphics g, Size size, float scale)
    {
        // Fixed seed: the same traces every time.
        var rng = new Random(1107);
        using var trace = new Pen(Trace, 2 * scale) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round };
        using var thin = new Pen(Trace, 1.2f * scale) { LineJoin = LineJoin.Round };
        float step = 14 * scale;
        // More traces on a bigger board.
        int count = 10 + size.Width * size.Height / (int)(9000 * scale * scale);
        for (int n = 0; n < count; n++)
        {
            // Each trace starts at a random point and runs a few straight segments.
            var pts = new List<PointF>();
            var p = new PointF(rng.NextSingle() * size.Width, rng.NextSingle() * size.Height);
            pts.Add(p);
            int dir = rng.Next(8);
            for (int s = 0; s < 3 + rng.Next(4); s++)
            {
                float len = step * (1 + rng.Next(5));
                double a = dir * Math.PI / 4;
                p = new PointF(p.X + (float)Math.Cos(a) * len, p.Y + (float)Math.Sin(a) * len);
                pts.Add(p);
                dir = (dir + (rng.Next(2) == 0 ? 1 : 7)) % 8; // bend 45 degrees either way
            }
            g.DrawLines(n % 3 == 0 ? thin : trace, pts.ToArray());
            Via(g, pts[0], scale);
            Via(g, pts[^1], scale);
        }
    }

    /// <summary>A couple of chips, some passives and the board's name, on the side away from the switch.</summary>
    private static void DrawParts(Graphics g, Size size, bool right, float scale)
    {
        using var font = OverlayTheme.Roulette.FontAt(10, scale);
        using var silk = new SolidBrush(Silk);
        float side = right ? Margin * scale : size.Width - Margin * scale - 70 * scale; // the chips' column
        float y = size.Height * 0.42f;

        Ic(g, new RectangleF(side + 6 * scale, y, 58 * scale, 32 * scale), 7, scale);
        g.DrawString("U1", font, silk, side + 6 * scale, y - font.GetHeight(96f));
        Ic(g, new RectangleF(side + 14 * scale, y + 58 * scale, 34 * scale, 20 * scale), 4, scale);
        g.DrawString("U2", font, silk, side + 52 * scale, y + 60 * scale);

        // Resistors and capacitors along the bottom.
        using var tan = new SolidBrush(Color.FromArgb(255, 150, 120, 80));
        using var pad = new SolidBrush(Copper);
        for (int i = 0; i < 5; i++)
        {
            float x = size.Width * 0.3f + i * 18 * scale, py = size.Height - 22 * scale;
            g.FillRectangle(pad, x - 2 * scale, py, 3 * scale, 6 * scale);
            g.FillRectangle(pad, x + 9 * scale, py, 3 * scale, 6 * scale);
            g.FillRectangle(tan, x, py + 0.5f * scale, 9 * scale, 5 * scale);
        }
        g.DrawString("BSA-01  REV 1.1", font, silk, right ? Margin * scale + 2 * scale : size.Width * 0.52f, size.Height - Margin * scale - font.GetHeight(96f) - 10 * scale);
    }

    private static void Ic(Graphics g, RectangleF r, int pinsPerSide, float scale)
    {
        // Pins along the top and bottom edges.
        using var pin = new SolidBrush(Color.FromArgb(255, 190, 190, 185));
        float gap = r.Width / pinsPerSide;
        for (int i = 0; i < pinsPerSide; i++)
        {
            float x = r.X + gap * (i + 0.5f) - 1.5f * scale;
            g.FillRectangle(pin, x, r.Y - 3 * scale, 3 * scale, 3 * scale);
            g.FillRectangle(pin, x, r.Bottom, 3 * scale, 3 * scale);
        }
        // The black body with a pin-1 dot.
        using var body = new SolidBrush(Chip);
        g.FillRectangle(body, r);
        using var dot = new SolidBrush(Color.FromArgb(255, 60, 60, 62));
        g.FillEllipse(dot, r.X + 3 * scale, r.Y + 3 * scale, 4 * scale, 4 * scale);
    }

    private static void Via(Graphics g, PointF c, float scale)
    {
        // A copper ring with a dark hole in the middle.
        float s = 5 * scale;
        using var ring = new SolidBrush(Copper);
        using var hole = new SolidBrush(Color.FromArgb(255, 5, 20, 10));
        g.FillEllipse(ring, c.X - s / 2, c.Y - s / 2, s, s);
        g.FillEllipse(hole, c.X - s / 5, c.Y - s / 5, s / 2.5f, s / 2.5f);
    }

    private static void MountingHole(Graphics g, PointF c, float scale)
    {
        float s = 9 * scale;
        using var ring = new SolidBrush(Copper);
        using var hole = new SolidBrush(Color.FromArgb(255, 4, 6, 5));
        g.FillEllipse(ring, c.X - s / 2, c.Y - s / 2, s, s);
        g.FillEllipse(hole, c.X - s / 3.2f, c.Y - s / 3.2f, s / 1.6f, s / 1.6f);
    }

    private static string Caps(string s) => s.ToUpperInvariant();

    /// <summary>The label's three text sizes, in the panel's pixel font.</summary>
    private sealed class LabelFonts : IDisposable
    {
        public Font Title { get; }
        public Font Body { get; }
        public Font Note { get; }

        public LabelFonts(float scale)
        {
            var t = OverlayTheme.Roulette;
            Title = t.FontAt(17, scale);
            Body = t.FontAt(12, scale);
            Note = t.FontAt(11, scale);
        }

        public void Dispose() { Title.Dispose(); Body.Dispose(); Note.Dispose(); }
    }
}
