using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using BuckshotAdvisor.Core;
using BuckshotAdvisor.Core.Overlay;

namespace BuckshotAdvisor.Overlay;

/// <summary>
/// Draws the overlay panel into a premultiplied-ARGB bitmap. Pure layout and painting: knows nothing
/// about windows, so the result can be put on screen (or saved to a file) by whoever calls it.
/// Reads only an <see cref="AdviceCard"/> (the words and numbers) and an <see cref="OverlayTheme"/>
/// (the look). All sizes are in 96-DPI pixels and multiplied by <c>scale</c>.
///
/// Layout, top to bottom: charges (you / dealer), the move, the win chance with a meter, the shells,
/// the next-shell odds, then the runner-up moves.
/// </summary>
internal static class OverlayPainter
{
    private const float PanelWidth = 320, FrameInset = 12, Padding = 12;

    /// <summary>The theme used when none is passed. Set once at start-up.</summary>
    public static OverlayTheme Theme { get; set; } = OverlayTheme.Roulette;

    private static readonly StringFormat OneLine = new(StringFormatFlags.NoWrap) { Trimming = StringTrimming.EllipsisCharacter };
    private static readonly StringFormat Wrapped = new() { Trimming = StringTrimming.EllipsisWord };
    private static readonly StringFormat RightLine = new(StringFormatFlags.NoWrap) { Alignment = StringAlignment.Far, Trimming = StringTrimming.EllipsisCharacter };

    /// <summary>A horizontal strip of the screen: its height, and how to draw it into its rectangle.</summary>
    private readonly record struct Row(float Height, Action<Graphics, RectangleF> Draw);

    public static Bitmap PaintAdvice(Advice a, float scale) => PaintCard(AdviceCard.From(a), Theme, scale);

    public static Bitmap PaintStatus(string status, float scale) => PaintStatus(status, Theme, scale);

    public static Bitmap PaintCard(AdviceCard c, OverlayTheme t, float scale)
    {
        using var fonts = new Fonts(t, scale);
        float inner = InnerWidth(t, scale);
        var rows = new List<Row>();

        if (c.MaxHp > 0) { rows.Add(ChargeRow(c, t, fonts, scale)); rows.Add(Divider(t, scale)); }

        // On the dealer's turn the headline already says "Dealer's best: ..."; the colour marks it as theirs.
        rows.Add(HeadlineRow(Caps(t, c.Headline), fonts.Head, c.DealersTurn ? t.DealerAccent : t.Text, t, inner, scale));

        if (c.WinChance is { } win)
        {
            rows.Add(WinRow(c, t, fonts, scale));
            rows.Add(MeterRow(win, ColorOf(c.Outlook, t), t, scale));
        }

        if (c.Shells.Count > 0) rows.Add(ShellRow(c.Shells, t, fonts, scale));
        rows.Add(TextRow(c.ShellLine, fonts.Body, t.Text));
        rows.Add(TextRow(c.CountLine, fonts.Small, t.Dim));

        if (c.Alternatives.Count > 0) rows.Add(Spacer(4 * scale));
        rows.AddRange(c.Alternatives.Select(alt => TextRow("> " + alt, fonts.Small, t.Dim)));
        return Compose(rows, t, scale);
    }

    public static Bitmap PaintStatus(string status, OverlayTheme t, float scale)
    {
        using var fonts = new Fonts(t, scale);
        string text = t.Capitals ? "> " + status.ToUpperInvariant() + " _" : status;
        return Compose([TextRow(text, fonts.Body, t.Text)], t, scale);
    }

    // ---- rows ----

    private static Row Spacer(float height) => new(height, (_, _) => { });

    private static Row TextRow(string text, Font font, Color color) =>
        new(font.GetHeight(96f), (g, r) =>
        {
            using var brush = new SolidBrush(color);
            g.DrawString(text, font, brush, r, OneLine);
        });

    /// <summary>The move: big, up to two lines, with a phosphor glow if the theme has one.</summary>
    private static Row HeadlineRow(string text, Font font, Color color, OverlayTheme t, float width, float scale)
    {
        float line = font.GetHeight(96f);
        using var measure = Measurer();
        float h = Math.Min(2 * line, measure.MeasureString(text, font, (int)width, Wrapped).Height);
        return new(Math.Max(line, h) + 2 * scale, (g, r) => GlowText(g, text, font, color, r, Wrapped, t, scale));
    }

    /// <summary>"YOU ϟϟϟ" on the left, "DEALER ϟϟ" on the right: charges as lightning bolts, lit up to HP.</summary>
    private static Row ChargeRow(AdviceCard c, OverlayTheme t, Fonts f, float scale)
    {
        float boltW = 9 * scale, boltH = 15 * scale, gap = 3 * scale;
        float h = Math.Max(boltH, f.Small.GetHeight(96f)) + 4 * scale;
        return new(h, (g, r) =>
        {
            float boltsW = c.MaxHp * (boltW + gap);
            using var label = new SolidBrush(t.Dim);
            float y = r.Y + (h - boltH) / 2;

            string you = Caps(t, "You"), dealer = Caps(t, "Dealer");
            float youW = g.MeasureString(you, f.Small).Width;
            g.DrawString(you, f.Small, label, r.X, r.Y + 2 * scale);
            Bolts(g, r.X + youW + 5 * scale, y, c.PlayerHp, c.MaxHp, boltW, boltH, gap, t, scale);

            float right = r.Right - boltsW;
            Bolts(g, right, y, c.DealerHp, c.MaxHp, boltW, boltH, gap, t, scale);
            g.DrawString(dealer, f.Small, label, new RectangleF(r.X, r.Y + 2 * scale, right - r.X - 5 * scale, h), RightLine);
        });
    }

    private static void Bolts(Graphics g, float x, float y, int lit, int max, float w, float h, float gap, OverlayTheme t, float scale)
    {
        using var on = new SolidBrush(t.Charge);
        using var off = new SolidBrush(t.ChargeOff);
        using var glow = new Pen(Color.FromArgb(t.GlowAlpha, t.Charge), 3 * scale) { LineJoin = LineJoin.Round };
        for (int i = 0; i < max; i++)
        {
            using var bolt = Bolt(new RectangleF(x + i * (w + gap), y, w, h));
            if (i < lit && t.GlowAlpha > 0) g.DrawPath(glow, bolt);
            g.FillPath(i < lit ? on : off, bolt);
        }
    }

    /// <summary>A lightning bolt filling the box.</summary>
    private static GraphicsPath Bolt(RectangleF b)
    {
        PointF P(float x, float y) => new(b.X + x * b.Width, b.Y + y * b.Height);
        var path = new GraphicsPath();
        path.AddPolygon([P(0.62f, 0), P(0.02f, 0.58f), P(0.44f, 0.58f), P(0.28f, 1), P(0.98f, 0.40f), P(0.56f, 0.40f), P(0.80f, 0)]);
        return path;
    }

    private static Row Divider(OverlayTheme t, float scale) => new(8 * scale, (g, r) =>
    {
        using var pen = new Pen(t.Dim, 1 * scale) { DashPattern = [3, 2] };
        float y = r.Y + r.Height / 2;
        g.DrawLine(pen, r.X, y, r.Right, y);
    });

    /// <summary>"73%" big in the outlook colour, with "WIN" and how sure the number is beside it.</summary>
    private static Row WinRow(AdviceCard c, OverlayTheme t, Fonts f, float scale)
    {
        float h = f.Big.GetHeight(96f);
        return new(h, (g, r) =>
        {
            var color = ColorOf(c.Outlook, t);
            float numW = g.MeasureString(c.WinPercent, f.Big).Width;
            GlowText(g, c.WinPercent, f.Big, color, new RectangleF(r.X - 2 * scale, r.Y, numW + 4 * scale, h), OneLine, t, scale);

            float x = r.X + numW + 4 * scale;
            float small = f.Small.GetHeight(96f);
            float top = r.Y + (h - 2 * small) / 2;
            using var label = new SolidBrush(color);
            using var dim = new SolidBrush(t.Dim);
            g.DrawString(Caps(t, "Chance to win"), f.Small, label, new RectangleF(x, top, r.Right - x, small), OneLine);
            g.DrawString(c.Certainty, f.Small, dim, new RectangleF(x, top + small, r.Right - x, small), OneLine);
        });
    }

    /// <summary>An LCD-style meter: 20 segments, lit up to the win chance.</summary>
    private static Row MeterRow(double chance, Color color, OverlayTheme t, float scale)
    {
        const int segments = 20;
        return new(12 * scale, (g, r) =>
        {
            float gap = 2 * scale, segW = (r.Width - (segments - 1) * gap) / segments, segH = 6 * scale;
            int lit = (int)Math.Round(chance * segments);
            using var on = new SolidBrush(color);
            using var off = new SolidBrush(t.ChargeOff);
            for (int i = 0; i < segments; i++)
                g.FillRectangle(i < lit ? on : off, r.X + i * (segW + gap), r.Y + 2 * scale, segW, segH);
        });
    }

    /// <summary>
    /// One shotgun shell per round left, chambered first: red = live, blue = blank, dark with "?" =
    /// unknown. The chambered shell has a marker under it.
    /// </summary>
    private static Row ShellRow(IReadOnlyList<ShellKnowledge> shells, OverlayTheme t, Fonts f, float scale)
    {
        float w = 13 * scale, h = 30 * scale, gap = 7 * scale, marker = 7 * scale;
        return new(h + marker + 6 * scale, (g, r) =>
        {
            using var brass = new SolidBrush(t.Brass);
            using var brassDark = new SolidBrush(Darker(t.Brass, 0.6f));
            using var shine = new SolidBrush(Color.FromArgb(70, 255, 255, 255));
            using var outline = new Pen(t.Dim, 1 * scale);
            using var question = new SolidBrush(t.Dim);
            using var center = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            float baseH = 8 * scale;

            for (int i = 0; i < shells.Count; i++)
            {
                float x = r.X + 1 * scale + i * (w + gap), y = r.Y + 2 * scale;
                var hull = new RectangleF(x, y, w, h - baseH);
                var head = new RectangleF(x - 1 * scale, y + h - baseH, w + 2 * scale, baseH);
                var kind = shells[i];

                using (var hullPath = Rounded(hull, 3 * scale, topOnly: true))
                {
                    var body = kind switch { ShellKnowledge.Live => t.LiveShell, ShellKnowledge.Blank => t.BlankShell, _ => t.UnknownShell };
                    using var fill = new SolidBrush(body);
                    g.FillPath(fill, hullPath);
                    if (kind == ShellKnowledge.Unknown) g.DrawPath(outline, hullPath);
                    else g.FillRectangle(shine, x + 2.5f * scale, y + 2 * scale, 2 * scale, hull.Height - 4 * scale);
                }
                g.FillRectangle(brass, head);
                g.FillRectangle(brassDark, head.X, head.Bottom - 2 * scale, head.Width, 2 * scale);
                if (kind == ShellKnowledge.Unknown) g.DrawString("?", f.Small, question, hull, center);

                if (i == 0)
                {
                    float mx = x + w / 2, my = y + h + 3 * scale;
                    using var mark = new SolidBrush(t.Text);
                    g.FillPolygon(mark, [new PointF(mx, my), new PointF(mx - 4 * scale, my + marker - 2 * scale), new PointF(mx + 4 * scale, my + marker - 2 * scale)]);
                }
            }
        });
    }

    // ---- panel ----

    /// <summary>Puts the rows on the screen, inside the frame if the theme has one. The bitmap is exactly the panel's size.</summary>
    private static Bitmap Compose(IReadOnlyList<Row> rows, OverlayTheme t, float scale)
    {
        float inset = t.HasFrame ? FrameInset * scale : 0, pad = Padding * scale;
        int width = (int)Math.Ceiling(PanelWidth * scale);
        int height = (int)Math.Ceiling(2 * (inset + pad) + rows.Sum(r => r.Height));

        var bmp = new Bitmap(width, height, PixelFormat.Format32bppPArgb);
        using var g = Graphics.FromImage(bmp);
        g.Clear(Color.Transparent);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit; // ClearType needs an opaque background

        var screen = new RectangleF(inset, inset, width - 2 * inset, height - 2 * inset);
        if (t.HasFrame) DrawFrame(g, new RectangleF(0, 0, width, height), t, scale);
        DrawScreen(g, screen, t, scale);

        float y = screen.Y + pad;
        foreach (var row in rows)
        {
            row.Draw(g, new RectangleF(screen.X + pad, y, screen.Width - 2 * pad, row.Height));
            y += row.Height;
        }
        return bmp;
    }

    /// <summary>A scuffed gun-metal box with a screw in each corner.</summary>
    private static void DrawFrame(Graphics g, RectangleF r, OverlayTheme t, float scale)
    {
        using var path = Rounded(r, 10 * scale);
        using var fill = new LinearGradientBrush(r, Lighter(t.Frame, 0.25f), t.Frame, LinearGradientMode.Vertical);
        g.FillPath(fill, path);
        using var edge = new Pen(t.FrameEdge, 1.5f * scale);
        using var edgePath = Rounded(RectangleF.Inflate(r, -0.75f * scale, -0.75f * scale), 10 * scale);
        g.DrawPath(edge, edgePath);

        float s = 6 * scale, o = 3 * scale;
        using var screw = new SolidBrush(Lighter(t.Frame, 0.6f));
        using var slot = new Pen(Darker(t.Frame, 0.5f), 1.2f * scale);
        foreach (var (cx, cy) in new[] { (r.Left + o, r.Top + o), (r.Right - o - s, r.Top + o), (r.Left + o, r.Bottom - o - s), (r.Right - o - s, r.Bottom - o - s) })
        {
            g.FillEllipse(screw, cx, cy, s, s);
            g.DrawLine(slot, cx + 1.5f * scale, cy + s - 1.5f * scale, cx + s - 1.5f * scale, cy + 1.5f * scale);
        }
    }

    /// <summary>The dark screen, a little brighter at the top, with scanlines.</summary>
    private static void DrawScreen(Graphics g, RectangleF r, OverlayTheme t, float scale)
    {
        using var path = Rounded(r, (t.HasFrame ? 5 : 10) * scale);
        using (var fill = new LinearGradientBrush(r, t.ScreenTop, t.Screen, LinearGradientMode.Vertical))
            g.FillPath(fill, path);
        if (t.ScanlineAlpha <= 0) return;

        var clip = g.Clip;
        g.SetClip(path);
        using var line = new Pen(Color.FromArgb(t.ScanlineAlpha, 0, 0, 0), 1 * scale);
        for (float y = r.Top + 1; y < r.Bottom; y += 3 * scale) g.DrawLine(line, r.Left, y, r.Right, y);
        g.Clip = clip;
    }

    // ---- helpers ----

    /// <summary>Text with a soft halo around it, like phosphor bleeding on an old screen.</summary>
    private static void GlowText(Graphics g, string text, Font font, Color color, RectangleF r, StringFormat format, OverlayTheme t, float scale)
    {
        if (t.GlowAlpha <= 0)
        {
            using var brush = new SolidBrush(color);
            g.DrawString(text, font, brush, r, format);
            return;
        }
        using var path = new GraphicsPath();
        path.AddString(text, font.FontFamily, (int)font.Style, font.Size, r, format);
        foreach (float width in new[] { 6f, 3f })
        {
            using var halo = new Pen(Color.FromArgb(t.GlowAlpha / 2, color), width * scale) { LineJoin = LineJoin.Round };
            g.DrawPath(halo, path);
        }
        using var fill = new SolidBrush(color);
        g.FillPath(fill, path);
    }

    private static Color ColorOf(Outlook o, OverlayTheme t) => o switch { Outlook.Good => t.Good, Outlook.Bad => t.Bad, _ => t.Even };

    private static string Caps(OverlayTheme t, string s) => t.Capitals ? s.ToUpperInvariant() : s;

    private static float InnerWidth(OverlayTheme t, float scale) =>
        (PanelWidth - 2 * (t.HasFrame ? FrameInset : 0) - 2 * Padding) * scale;

    private static Graphics Measurer()
    {
        var g = Graphics.FromHwnd(IntPtr.Zero);
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        return g;
    }

    private static Color Lighter(Color c, float by) =>
        Color.FromArgb(c.A, c.R + (int)((255 - c.R) * by), c.G + (int)((255 - c.G) * by), c.B + (int)((255 - c.B) * by));

    private static Color Darker(Color c, float keep) =>
        Color.FromArgb(c.A, (int)(c.R * keep), (int)(c.G * keep), (int)(c.B * keep));

    private static GraphicsPath Rounded(RectangleF r, float radius, bool topOnly = false)
    {
        var path = new GraphicsPath();
        float d = 2 * radius;
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        if (topOnly)
        {
            path.AddLine(r.Right, r.Bottom, r.X, r.Bottom);
        }
        else
        {
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        }
        path.CloseFigure();
        return path;
    }

    /// <summary>The three text sizes for one paint, in the theme's font.</summary>
    private sealed class Fonts : IDisposable
    {
        public Font Head { get; }
        public Font Big { get; }
        public Font Body { get; }
        public Font Small { get; }

        public Fonts(OverlayTheme t, float scale)
        {
            Font Make(float px) => new(t.Font, px * t.FontScale * scale, FontStyle.Regular, GraphicsUnit.Pixel);
            Head = Make(20);
            Big = Make(30);
            Body = Make(14);
            Small = Make(12);
        }

        public void Dispose() { Head.Dispose(); Big.Dispose(); Body.Dispose(); Small.Dispose(); }
    }
}
