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
    private static readonly Color BoardTop = Color.FromArgb(255, 16, 66, 38), BoardBottom = Color.FromArgb(255, 9, 44, 25);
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
    /// <param name="pressed">The put-back button is held down (its cap drawn sunk in).</param>
    /// <param name="pulse">How bright the words on the parts you can click glow now, 0 to 1: they
    /// breathe like the charges, so they stand out from the rest of the board.</param>
    public static Bitmap Paint(Size size, bool right, bool on, float lever, float scale, OverlayTheme t, bool pressed = false, float pulse = 0)
    {
        // Start from the cached still part of the board.
        var bmp = new Bitmap(Math.Max(1, size.Width), Math.Max(1, size.Height), PixelFormat.Format32bppPArgb);
        using var g = Graphics.FromImage(bmp);
        g.Clear(Color.Transparent);
        g.DrawImageUnscaled(Still(size, right, on, scale, t), 0, 0);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        // Only the parts that move or pulse are drawn each frame.
        DrawSwitch(g, SwitchRect(size, right, scale), lever, scale, t, pulse);
        DrawPutBack(g, PutBackRect(size, right, scale), pressed, scale, t, pulse);
        return bmp;
    }

    // The cached still board, and what it was drawn for.
    private static Bitmap? _still;
    private static (Size, bool, bool, float, OverlayTheme)? _stillKey;

    /// <summary>
    /// Everything on the board that doesn't change while it shows: the board, its traces and parts,
    /// the mounting holes and the label. Drawn once and kept until the size, side, mode, scale or
    /// theme changes, since the board repaints a dozen times a second for the pulse.
    /// </summary>
    private static Bitmap Still(Size size, bool right, bool on, float scale, OverlayTheme t)
    {
        // Reuse the cached board if nothing it depends on changed.
        var key = (size, right, on, scale, t);
        if (_still != null && _stillKey == key) return _still;
        _still?.Dispose();
        _still = new Bitmap(Math.Max(1, size.Width), Math.Max(1, size.Height), PixelFormat.Format32bppPArgb);
        _stillKey = key;
        using var g = Graphics.FromImage(_still);
        g.Clear(Color.Transparent);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;

        // The board: a rounded green rectangle with traces and parts clipped inside it.
        var r = new RectangleF(0, 0, size.Width, size.Height);
        using (var path = Rounded(r, 9 * scale))
        {
            using (var fill = new LinearGradientBrush(r, BoardTop, BoardBottom, LinearGradientMode.Vertical))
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

    private static readonly Dictionary<float, SizeF> LabelSizes = [];

    /// <summary>
    /// The label's size at a scale. Its height doesn't depend on the mode (the title is one line
    /// either way). Measured once per scale: the board asks for it several times a frame while it
    /// pulses.
    /// </summary>
    private static SizeF MeasureLabel(float scale)
    {
        lock (LabelSizes)
        {
            // Measure once per scale and keep it.
            if (!LabelSizes.TryGetValue(scale, out var size)) LabelSizes[scale] = size = Measure(scale);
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

    /// <summary>
    /// A slide switch soldered to the board: black body, a pale knob that rides from OFF to ON, three
    /// gold legs and a red LED that lights when it is on.
    /// </summary>
    private static void DrawSwitch(Graphics g, RectangleF r, float lever, float scale, OverlayTheme t, float pulse)
    {
        using var small = new Font(OverlayTheme.Roulette.Font, 10 * OverlayTheme.Roulette.FontScale * scale, FontStyle.Regular, GraphicsUnit.Pixel);
        using var silk = new SolidBrush(Silk);

        // Legs and their pads first, so the body sits on them.
        using var pad = new SolidBrush(Copper);
        for (int i = 0; i < 3; i++)
        {
            float x = r.X + r.Width * (0.25f + 0.25f * i) - 2.5f * scale;
            g.FillRectangle(pad, x, r.Bottom - 1 * scale, 5 * scale, 6 * scale);
        }

        using (var body = Rounded(r, 3 * scale))
        using (var black = new SolidBrush(Chip))
        using (var rim = new Pen(Color.FromArgb(255, 70, 70, 74), 1 * scale))
        {
            g.FillPath(black, body);
            g.DrawPath(rim, body);
        }
        // The dark slot the knob slides in.
        var slot = RectangleF.Inflate(r, -5 * scale, -6 * scale);
        using (var slotBrush = new SolidBrush(Color.FromArgb(255, 8, 8, 9))) g.FillRectangle(slotBrush, slot);
        // The knob slides from left (off) to right (on) with the lever.
        float knobW = slot.Width * 0.45f;
        var knob = new RectangleF(slot.X + (slot.Width - knobW) * Math.Clamp(lever, 0, 1), r.Y + 3 * scale, knobW, r.Height - 6 * scale);
        using (var knobPath = Rounded(knob, 2 * scale))
        using (var knobFill = new LinearGradientBrush(knob, Color.FromArgb(255, 225, 225, 220), Color.FromArgb(255, 150, 150, 148), LinearGradientMode.Vertical))
            g.FillPath(knobFill, knobPath);

        // Silkscreen around it: OFF on its left and ON on its right, level with it and glowing; the
        // part number under it; the LED after ON.
        float textY = r.Y + (r.Height - small.GetHeight(96f)) / 2;
        var offAt = new PointF(r.X - g.MeasureString("OFF", small).Width - 3 * scale, textY);
        var onAt = new PointF(r.Right + 3 * scale, textY);
        GlowingText(g, "OFF", small, offAt, t, pulse, scale);
        GlowingText(g, "ON", small, onAt, t, pulse, scale);
        g.DrawString("SW1", small, silk, r.X, r.Bottom + 6 * scale);
        float led = 6 * scale, lx = onAt.X + g.MeasureString("ON", small).Width + 2 * scale, ly = r.Y + (r.Height - led) / 2;
        // The LED glows red when the switch is on.
        bool lit = lever > 0.5f;
        if (lit)
        {
            using var glow = new SolidBrush(Color.FromArgb(70, 255, 40, 30));
            g.FillEllipse(glow, lx - led * 0.6f, ly - led * 0.6f, led * 2.2f, led * 2.2f);
        }
        using (var ledFill = new SolidBrush(lit ? Color.FromArgb(255, 255, 60, 45) : Color.FromArgb(255, 70, 20, 18)))
            g.FillEllipse(ledFill, lx, ly, led, led);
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
        using var fill = new SolidBrush(Blend(Silk, t.Charge, 0.35f * pulse));
        g.FillPath(fill, path);
    }

    private static Color Blend(Color a, Color b, float by) => Color.FromArgb(255,
        (int)(a.R + (b.R - a.R) * by), (int)(a.G + (b.G - a.G) * by), (int)(a.B + (b.B - a.B) * by));

    /// <summary>
    /// A tactile push button: a square black body on four gold legs with a round grey cap, "PUT IT
    /// BACK" printed beside it. Pressed, the cap sits lower and darker.
    /// </summary>
    private static void DrawPutBack(Graphics g, RectangleF r, bool pressed, float scale, OverlayTheme t, float pulse)
    {
        using var pad = new SolidBrush(Copper);
        // Four gold legs, then the black body.
        float leg = 3 * scale;
        foreach (var (x, y) in new[] { (r.Left - leg, r.Top + 2 * scale), (r.Right, r.Top + 2 * scale), (r.Left - leg, r.Bottom - 5 * scale), (r.Right, r.Bottom - 5 * scale) })
            g.FillRectangle(pad, x, y, leg, 3 * scale);
        using (var body = new SolidBrush(Chip)) g.FillRectangle(body, r);
        using (var rim = new Pen(Color.FromArgb(255, 70, 70, 74), 1 * scale)) g.DrawRectangle(rim, r.X, r.Y, r.Width, r.Height);

        // The round cap, lower and darker while pressed.
        float cap = r.Width * 0.62f, sink = pressed ? 1.2f * scale : 0;
        var c = new RectangleF(r.X + (r.Width - cap) / 2, r.Y + (r.Height - cap) / 2 + sink, cap, cap);
        using (var capFill = new LinearGradientBrush(c, pressed ? Color.FromArgb(255, 120, 120, 118) : Color.FromArgb(255, 205, 205, 200),
                   Color.FromArgb(255, 95, 95, 94), LinearGradientMode.Vertical))
            g.FillEllipse(capFill, c);

        using var small = new Font(OverlayTheme.Roulette.Font, 10 * OverlayTheme.Roulette.FontScale * scale, FontStyle.Regular, GraphicsUnit.Pixel);
        float h = small.GetHeight(96f);
        GlowingText(g, "PUT IT BACK", small, new PointF(r.Right + 6 * scale, r.Y + (r.Height - h) / 2), t, pulse, scale);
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
        using var font = new Font(OverlayTheme.Roulette.Font, 10 * OverlayTheme.Roulette.FontScale * scale, FontStyle.Regular, GraphicsUnit.Pixel);
        using var silk = new SolidBrush(Silk);
        float side = right ? Margin * scale : size.Width - Margin * scale - 70 * scale; // the chips' column
        float y = size.Height * 0.42f;

        Ic(g, new RectangleF(side + 6 * scale, y, 58 * scale, 32 * scale), 7, scale);
        g.DrawString("U1", font, silk, side + 6 * scale, y - font.GetHeight(96f));
        Ic(g, new RectangleF(side + 14 * scale, y + 58 * scale, 34 * scale, 20 * scale), 4, scale);
        g.DrawString("U2", font, silk, side + 52 * scale, y + 60 * scale);

        // Resistors and capacitors along the bottom.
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

    private static GraphicsPath Rounded(RectangleF r, float radius)
    {
        var path = new GraphicsPath();
        // A rectangle with rounded corners.
        float d = 2 * radius;
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    /// <summary>The label's three text sizes, in the panel's pixel font.</summary>
    private sealed class LabelFonts : IDisposable
    {
        public Font Title { get; }
        public Font Body { get; }
        public Font Note { get; }

        public LabelFonts(float scale)
        {
            var t = OverlayTheme.Roulette;
            Font Make(float px) => new(t.Font, px * t.FontScale * scale, FontStyle.Regular, GraphicsUnit.Pixel);
            Title = Make(17);
            Body = Make(12);
            Note = Make(11);
        }

        public void Dispose() { Title.Dispose(); Body.Dispose(); Note.Dispose(); }
    }
}
