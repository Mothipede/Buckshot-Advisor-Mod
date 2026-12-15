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
/// Layout, top to bottom: a title bar with the info and expand buttons, then the move, the win
/// chance with a meter, the shells and the next-shell odds. Expanded, it adds the charges (you /
/// dealer), the shell counts and the runner-up moves. The info view shows what the numbers mean.
/// </summary>
/// <summary>What the panel is showing: compact or expanded advice, or the info text.</summary>
internal readonly record struct PanelView(bool Expanded = false, bool Info = false, bool Minimized = false);

/// <summary>The panel's clickable buttons.</summary>
internal enum PanelButton { Info, Expand, Minimize }

internal static class OverlayPainter
{
    private const float PanelWidth = 320, InfoWidth = 400, FrameInset = 12, Padding = 12, TitleHeight = 20, ButtonSize = 16;

    /// <summary>The theme used when none is passed. Set once at start-up.</summary>
    public static OverlayTheme Theme { get; set; } = OverlayTheme.Roulette;

    private static readonly StringFormat OneLine = new(StringFormatFlags.NoWrap) { Trimming = StringTrimming.EllipsisCharacter };
    private static readonly StringFormat Wrapped = new() { Trimming = StringTrimming.EllipsisWord };
    private static readonly StringFormat RightLine = new(StringFormatFlags.NoWrap) { Alignment = StringAlignment.Far, Trimming = StringTrimming.EllipsisCharacter };

    /// <summary>A horizontal strip of the screen: its height, and how to draw it into its rectangle.</summary>
    private readonly record struct Row(float Height, Action<Graphics, RectangleF> Draw);

    public static Bitmap PaintAdvice(Advice a, IReadOnlyList<MoveExplanation> why, PanelView view, float scale) =>
        view.Info && !view.Minimized ? PaintInfo(view, Theme, scale, why) : PaintCard(AdviceCard.From(a), view, Theme, scale);

    public static Bitmap PaintStatus(string status, PanelView view, float scale) => PaintStatus(status, view, Theme, scale);

    public static Bitmap PaintCard(AdviceCard c, PanelView view, OverlayTheme t, float scale)
    {
        if (view.Minimized) return PaintTab(t, scale);
        if (view.Info) return PaintInfo(view, t, scale);
        using var fonts = new Fonts(t, scale);
        float inner = InnerWidth(PanelWidth, t, scale);
        var rows = new List<Row>();

        if (view.Expanded && c.MaxHp > 0) { rows.Add(ChargeRow(c, t, fonts, scale)); rows.Add(Divider(t, scale)); }

        // The move is the one bold thing on the panel. On the dealer's turn the colour marks it as theirs.
        rows.Add(TextRow(Caps(t, c.HeadlineLabel), fonts.Small, c.DealersTurn ? t.DealerAccent : t.Dim));
        rows.Add(HeadlineRow(Caps(t, c.Headline), fonts.Head, c.DealersTurn ? t.DealerAccent : t.Text, t, inner, scale));

        if (c.WinChance is { } win)
        {
            rows.Add(WinRow(c, t, fonts, scale));
            rows.Add(MeterRow(win, ColorOf(c.Outlook, t), t, scale));
        }

        if (c.Shells.Count > 0) rows.Add(ShellRow(c.Shells, t, fonts, scale));
        rows.Add(TextRow(c.ShellLine, fonts.Body, t.Text));
        if (!view.Expanded) return Compose(rows, view, PanelWidth, t, scale);

        rows.Add(TextRow(c.CountLine, fonts.Small, t.Dim));
        if (c.Alternatives.Count > 0)
        {
            rows.Add(Divider(t, scale));
            rows.Add(TextRow(Caps(t, c.AlternativesHeading) + ":", fonts.Small, t.Dim));
            rows.AddRange(c.Alternatives.Select(alt => SplitRow(alt.Move, alt.WinPercent + " win", fonts.Body, t.Dim, t.Text)));
        }
        return Compose(rows, view, PanelWidth, t, scale);
    }

    public static Bitmap PaintStatus(string status, PanelView view, OverlayTheme t, float scale)
    {
        if (view.Minimized) return PaintTab(t, scale);
        if (view.Info) return PaintInfo(view, t, scale);
        using var fonts = new Fonts(t, scale);
        string text = t.Capitals ? "> " + status.ToUpperInvariant() + " _" : status;
        return Compose([TextRow(text, fonts.Body, t.Text)], view, PanelWidth, t, scale);
    }

    /// <summary>
    /// The info view: why each move of the current advice gets its win chance (when the explanations
    /// have arrived), then what the numbers mean in general (<see cref="AdviceText.HowItWorks"/>).
    /// </summary>
    public static Bitmap PaintInfo(PanelView view, OverlayTheme t, float scale, IReadOnlyList<MoveExplanation>? why = null)
    {
        using var fonts = new Fonts(t, scale);
        float inner = InnerWidth(InfoWidth, t, scale);
        var rows = new List<Row>();
        if (why is { Count: > 0 })
        {
            rows.Add(TextRow(Caps(t, "Why these numbers"), fonts.Body, t.Text));
            rows.Add(Spacer(2 * scale));
            foreach (var e in why)
            {
                rows.Add(SplitRow(Caps(t, e.Move), e.WinPercent + " win", fonts.Small, t.Text, t.Text));
                foreach (var line in e.Lines) rows.Add(Paragraph(line, fonts.Small, t.Dim, inner));
                rows.Add(Spacer(5 * scale));
            }
            rows.Add(Divider(t, scale));
        }
        rows.Add(TextRow(Caps(t, "How the numbers work"), fonts.Body, t.Text));
        rows.Add(Spacer(2 * scale));
        foreach (var paragraph in AdviceText.HowItWorks)
        {
            rows.Add(Paragraph(paragraph, fonts.Small, t.Dim, inner));
            rows.Add(Spacer(5 * scale));
        }
        rows.Add(TextRow(Caps(t, "Press i again to go back"), fonts.Small, t.Text));
        return Compose(rows, view, InfoWidth, t, scale);
    }

    /// <summary>The minimized panel: a small tab that opens it again when clicked (all of it is the button).</summary>
    public static Bitmap PaintTab(OverlayTheme t, float scale)
    {
        float inset = t.HasFrame ? FrameInset * scale * 0.5f : 0, pad = 6 * scale;
        using var font = new Font(t.Font, 12 * t.FontScale * scale, FontStyle.Regular, GraphicsUnit.Pixel);
        string text = Caps(t, "Advisor: click to open");
        using var measure = Measurer();
        var size = measure.MeasureString(text, font);
        int width = (int)Math.Ceiling(size.Width + 2 * (inset + pad));
        int height = (int)Math.Ceiling(size.Height + 2 * (inset + pad));

        var bmp = new Bitmap(width, height, PixelFormat.Format32bppPArgb);
        using var g = Graphics.FromImage(bmp);
        g.Clear(Color.Transparent);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        if (t.HasFrame) DrawFrame(g, new RectangleF(0, 0, width, height), t, scale, screws: false);
        DrawScreen(g, new RectangleF(inset, inset, width - 2 * inset, height - 2 * inset), t, scale);
        using var brush = new SolidBrush(t.Text);
        g.DrawString(text, font, brush, inset + pad, inset + pad);
        return bmp;
    }

    /// <summary>
    /// Where a button sits on a bitmap of <paramref name="bitmapWidth"/> pixels, so the window can
    /// tell what was clicked. Same numbers <see cref="Compose"/> draws with.
    /// </summary>
    public static RectangleF ButtonRect(PanelButton button, int bitmapWidth, OverlayTheme t, float scale)
    {
        float inset = t.HasFrame ? FrameInset * scale : 0, pad = Padding * scale, size = ButtonSize * scale;
        float right = bitmapWidth - inset - pad, top = inset + pad;
        int fromRight = button switch { PanelButton.Minimize => 0, PanelButton.Expand => 1, _ => 2 };
        return new RectangleF(right - size - fromRight * (size + 6 * scale), top, size, size);
    }

    // ---- rows ----

    private static Row Spacer(float height) => new(height, (_, _) => { });

    /// <summary>Text on the left and on the right of one line, e.g. a move and its win chance.</summary>
    private static Row SplitRow(string left, string right, Font font, Color leftColor, Color rightColor) =>
        new(font.GetHeight(96f), (g, r) =>
        {
            using var lb = new SolidBrush(leftColor);
            using var rb = new SolidBrush(rightColor);
            float rw = g.MeasureString(right, font).Width;
            g.DrawString(right, font, rb, r, RightLine);
            g.DrawString(left, font, lb, new RectangleF(r.X, r.Y, r.Width - rw - 4, r.Height), OneLine);
        });

    /// <summary>A wrapped paragraph, as tall as it needs.</summary>
    private static Row Paragraph(string text, Font font, Color color, float width)
    {
        using var measure = Measurer();
        float h = measure.MeasureString(text, font, (int)width, Wrapped).Height;
        return new(h, (g, r) =>
        {
            using var brush = new SolidBrush(color);
            g.DrawString(text, font, brush, r, Wrapped);
        });
    }

    private static Row TextRow(string text, Font font, Color color) =>
        new(font.GetHeight(96f), (g, r) =>
        {
            using var brush = new SolidBrush(color);
            g.DrawString(text, font, brush, r, OneLine);
        });

    /// <summary>The move: big, up to three lines, with a phosphor glow if the theme has one.</summary>
    private static Row HeadlineRow(string text, Font font, Color color, OverlayTheme t, float width, float scale)
    {
        float line = font.GetHeight(96f);
        using var measure = Measurer();
        float h = Math.Min(3 * line, measure.MeasureString(text, font, (int)width, Wrapped).Height);
        return new(Math.Max(line, h) + 2 * scale, (g, r) => GlowText(g, text, font, color, r, Wrapped, t, scale, bold: true));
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
    private static Bitmap Compose(IReadOnlyList<Row> rows, PanelView view, float panelWidth, OverlayTheme t, float scale)
    {
        float inset = t.HasFrame ? FrameInset * scale : 0, pad = Padding * scale, title = TitleHeight * scale;
        int width = (int)Math.Ceiling(panelWidth * scale);
        int height = (int)Math.Ceiling(2 * (inset + pad) + title + rows.Sum(r => r.Height));

        var bmp = new Bitmap(width, height, PixelFormat.Format32bppPArgb);
        using var g = Graphics.FromImage(bmp);
        g.Clear(Color.Transparent);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit; // ClearType needs an opaque background

        var screen = new RectangleF(inset, inset, width - 2 * inset, height - 2 * inset);
        if (t.HasFrame) DrawFrame(g, new RectangleF(0, 0, width, height), t, scale);
        DrawScreen(g, screen, t, scale);

        DrawTitleBar(g, view, width, screen.X + pad, screen.Y + pad, t, scale);
        float y = screen.Y + pad + title;
        foreach (var row in rows)
        {
            row.Draw(g, new RectangleF(screen.X + pad, y, screen.Width - 2 * pad, row.Height));
            y += row.Height;
        }
        return bmp;
    }

    /// <summary>"BUCKSHOT ADVISOR" on the left, the [i], [v]/[^] (expand) and [_] (minimize) buttons on the right.</summary>
    private static void DrawTitleBar(Graphics g, PanelView view, int width, float x, float y, OverlayTheme t, float scale)
    {
        using var font = new Font(t.Font, 12 * t.FontScale * scale, FontStyle.Regular, GraphicsUnit.Pixel);
        using var dim = new SolidBrush(t.Dim);
        g.DrawString(Caps(t, "Buckshot advisor"), font, dim, x, y);

        using var center = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        foreach (var (button, label, on) in new[] { (PanelButton.Info, "i", view.Info), (PanelButton.Expand, view.Expanded ? "^" : "v", view.Expanded), (PanelButton.Minimize, "_", false) })
        {
            var r = ButtonRect(button, width, t, scale);
            using var path = Rounded(r, 3 * scale);
            using var fill = new SolidBrush(on ? t.Text : t.ChargeOff);
            using var edge = new Pen(t.Dim, 1 * scale);
            using var text = new SolidBrush(on ? t.Screen : t.Text);
            g.FillPath(fill, path);
            g.DrawPath(edge, path);
            g.DrawString(label, font, text, r, center);
        }
    }

    /// <summary>A scuffed gun-metal box with a screw in each corner.</summary>
    private static void DrawFrame(Graphics g, RectangleF r, OverlayTheme t, float scale, bool screws = true)
    {
        using var path = Rounded(r, 10 * scale);
        using var fill = new LinearGradientBrush(r, Lighter(t.Frame, 0.25f), t.Frame, LinearGradientMode.Vertical);
        g.FillPath(fill, path);
        using var edge = new Pen(t.FrameEdge, 1.5f * scale);
        using var edgePath = Rounded(RectangleF.Inflate(r, -0.75f * scale, -0.75f * scale), 10 * scale);
        g.DrawPath(edge, edgePath);
        if (!screws) return;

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
    /// <summary>
    /// Text with a soft halo around it, like phosphor bleeding on an old screen. <paramref name="bold"/>
    /// thickens the letters with an outline in the same colour (VT323 has no bold face).
    /// </summary>
    private static void GlowText(Graphics g, string text, Font font, Color color, RectangleF r, StringFormat format, OverlayTheme t, float scale, bool bold = false)
    {
        using var path = new GraphicsPath();
        path.AddString(text, font.FontFamily, (int)font.Style, font.Size, r, format);
        if (t.GlowAlpha > 0)
        {
            foreach (float width in new[] { 6f, 3f })
            {
                using var halo = new Pen(Color.FromArgb(t.GlowAlpha / 2, color), width * scale) { LineJoin = LineJoin.Round };
                g.DrawPath(halo, path);
            }
        }
        using var fill = new SolidBrush(color);
        g.FillPath(fill, path);
        if (bold)
        {
            using var thick = new Pen(color, 1.2f * scale) { LineJoin = LineJoin.Round };
            g.DrawPath(thick, path);
        }
    }

    private static Color ColorOf(Outlook o, OverlayTheme t) => o switch { Outlook.Good => t.Good, Outlook.Bad => t.Bad, _ => t.Even };

    private static string Caps(OverlayTheme t, string s) => t.Capitals ? s.ToUpperInvariant() : s;

    private static float InnerWidth(float panelWidth, OverlayTheme t, float scale) =>
        (panelWidth - 2 * (t.HasFrame ? FrameInset : 0) - 2 * Padding) * scale;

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
