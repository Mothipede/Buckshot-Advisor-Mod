using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using BuckshotAdvisor.Core;
using BuckshotAdvisor.Core.Overlay;

namespace BuckshotAdvisor.Overlay;

/// <summary>
/// Draws the overlay panel into a premultiplied-ARGB bitmap. Pure layout and painting: knows nothing
/// about windows, so the result can be put on screen (or saved to a file) by whoever calls it.
/// All sizes are in 96-DPI pixels and multiplied by <c>scale</c>.
/// </summary>
internal static class OverlayPainter
{
    private const float PanelWidth = 300, Padding = 12, CornerRadius = 10;
    private const string FontName = "Segoe UI";

    private static readonly Color Panel = Color.FromArgb(200, 14, 14, 16);
    private static readonly Color Text = Color.FromArgb(240, 240, 240);
    private static readonly Color Dim = Color.FromArgb(160, 160, 165);
    private static readonly Color Good = Color.FromArgb(110, 220, 120);
    private static readonly Color Even = Color.FromArgb(240, 190, 70);
    private static readonly Color Bad = Color.FromArgb(240, 90, 80);
    private static readonly Color LiveShell = Color.FromArgb(215, 55, 50);
    private static readonly Color BlankShell = Color.FromArgb(80, 120, 190);
    private static readonly Color UnknownShell = Color.FromArgb(150, 150, 155);

    /// <summary>One line, single line, cut with "..." if it doesn't fit.</summary>
    private static readonly StringFormat LineFormat = new(StringFormatFlags.NoWrap)
    {
        Trimming = StringTrimming.EllipsisCharacter,
    };

    /// <summary>A horizontal strip of the panel: its height, and how to draw it into its rectangle.</summary>
    private readonly record struct Row(float Height, Action<Graphics, RectangleF> Draw);

    public static Bitmap PaintAdvice(Advice a, float scale)
    {
        using var headFont = new Font(FontName, 20 * scale, FontStyle.Bold, GraphicsUnit.Pixel);
        using var bodyFont = new Font(FontName, 14 * scale, FontStyle.Regular, GraphicsUnit.Pixel);
        using var smallFont = new Font(FontName, 12 * scale, FontStyle.Regular, GraphicsUnit.Pixel);
        bool dealer = a.Turn == Side.Dealer;

        var rows = new List<Row> { TextRow(AdviceText.Headline(a), headFont, dealer ? Dim : Text) };
        if (a.Best is { } best)
            rows.Add(TextRow(AdviceText.WinLine(a), bodyFont, ColorOf(AdviceText.OutlookOf(best.WinChance))));
        rows.Add(TextRow(AdviceText.ShellLine(a), bodyFont, Text));
        rows.Add(TextRow(AdviceText.CountLine(a), bodyFont, Dim));
        if (a.Shells.Count > 0) rows.Add(ShellRow(a.Shells, smallFont, scale));
        var alternatives = AdviceText.Alternatives(a).Take(2).ToList();
        if (alternatives.Count > 0) rows.Add(Spacer(4 * scale));
        rows.AddRange(alternatives.Select(t => TextRow(t, smallFont, Dim)));
        return Compose(rows, scale);
    }

    public static Bitmap PaintStatus(string status, float scale)
    {
        using var font = new Font(FontName, 14 * scale, FontStyle.Regular, GraphicsUnit.Pixel);
        return Compose([TextRow(status, font, Text)], scale);
    }

    private static Color ColorOf(Outlook o) => o switch { Outlook.Good => Good, Outlook.Bad => Bad, _ => Even };

    private static Row Spacer(float height) => new(height, (_, _) => { });

    private static Row TextRow(string text, Font font, Color color) =>
        // Font.GetHeight(dpi) on a pixel-unit font is its line spacing in pixels.
        new(font.GetHeight(96f), (g, r) =>
        {
            using var brush = new SolidBrush(color);
            g.DrawString(text, font, brush, r, LineFormat);
        });

    /// <summary>One small upright pill per shell, chambered first and outlined in white.</summary>
    private static Row ShellRow(IReadOnlyList<ShellKnowledge> shells, Font font, float scale)
    {
        float w = 11 * scale, h = 22 * scale, gap = 6 * scale, top = 5 * scale;
        return new(h + 2 * top, (g, r) =>
        {
            using var center = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            using var unknownPen = new Pen(UnknownShell, 1.5f * scale);
            using var chamberPen = new Pen(Text, 1.5f * scale);
            using var dimBrush = new SolidBrush(UnknownShell);
            for (int i = 0; i < shells.Count; i++)
            {
                var pill = new RectangleF(r.X + 2 * scale + i * (w + gap), r.Y + top, w, h);
                using var path = Rounded(pill, w / 2);
                if (shells[i] == ShellKnowledge.Unknown)
                {
                    g.DrawPath(unknownPen, path);
                    g.DrawString("?", font, dimBrush, pill, center);
                }
                else
                {
                    using var fill = new SolidBrush(shells[i] == ShellKnowledge.Live ? LiveShell : BlankShell);
                    g.FillPath(fill, path);
                }
                if (i == 0)
                {
                    var ring = RectangleF.Inflate(pill, 3 * scale, 3 * scale);
                    using var ringPath = Rounded(ring, ring.Width / 2);
                    g.DrawPath(chamberPen, ringPath);
                }
            }
        });
    }

    /// <summary>Lays the rows out top to bottom on the rounded panel; the bitmap is exactly the panel's size.</summary>
    private static Bitmap Compose(IReadOnlyList<Row> rows, float scale)
    {
        float pad = Padding * scale;
        int width = (int)Math.Ceiling(PanelWidth * scale);
        int height = (int)Math.Ceiling(2 * pad + rows.Sum(r => r.Height));

        var bmp = new Bitmap(width, height, PixelFormat.Format32bppPArgb);
        using var g = Graphics.FromImage(bmp);
        g.Clear(Color.Transparent);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit; // ClearType needs an opaque background

        using (var panel = Rounded(new RectangleF(0, 0, width, height), CornerRadius * scale))
        using (var brush = new SolidBrush(Panel))
            g.FillPath(brush, panel);

        float y = pad;
        foreach (var row in rows)
        {
            row.Draw(g, new RectangleF(pad, y, width - 2 * pad, row.Height));
            y += row.Height;
        }
        return bmp;
    }

    private static GraphicsPath Rounded(RectangleF r, float radius)
    {
        var path = new GraphicsPath();
        path.AddRoundedRectangle(r, new SizeF(2 * radius, 2 * radius));
        return path;
    }
}
