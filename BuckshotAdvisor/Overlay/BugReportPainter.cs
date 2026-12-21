using System.Drawing.Drawing2D;
using BuckshotAdvisor.Core.Overlay;

namespace BuckshotAdvisor.Overlay;

/// <summary>What the bug report pop-up shows, kept by the overlay while it is open (see OverlayForm.OpenBugReport).</summary>
internal sealed class BugReportView
{
    /// <summary>What the player typed, as typed (at most <see cref="BugReport.MaxNoteLength"/>).</summary>
    public string Text { get; set; } = "";
    /// <summary>The session log and the mods list go into the report (both start unticked).</summary>
    public bool Log { get; set; }
    public bool Mods { get; set; }
    /// <summary>The pop-up has the keyboard: what is typed goes into the box, and its cursor shows.</summary>
    public bool Typing { get; set; }
    /// <summary>The cursor's blink: on or off at this moment.</summary>
    public bool Caret { get; set; } = true;
    /// <summary>Whether the advice on the panel has a table to send, and what was found to tick.</summary>
    public bool HasTable { get; init; }
    public bool LogFound { get; init; }
    public int ModsFound { get; init; }
}

internal static partial class OverlayPainter
{
    /// <summary>The bug report pop-up's zones, in the order its painter gives them.</summary>
    public const int BugTextZone = 0, BugLogZone = 1, BugModsZone = 2, BugReportZone = 3, BugCancelZone = 4;

    // The box's height in lines of its font: longer text shows its last lines.
    private const int BugBoxLines = 5;

    /// <summary>
    /// The bug report pop-up (Ctrl+Alt+I), in the pop-ups' look: an amber "REPORT A BUG", a note on
    /// what belongs here, what Report does, a box to type in, a tick box each for the session log and
    /// the mods list (the stats table's tick boxes), and Report on GitHub / Cancel. Its zones are
    /// <see cref="BugTextZone"/> to <see cref="BugCancelZone"/>; a tick box's zone is its whole line and the
    /// hint under it. <paramref name="hover"/> lights the button under the mouse (-1: none).
    /// </summary>
    public static PanelImage PaintBugReport(BugReportView view, int hover, float scale, out RectangleF[] zones, float zoom = 1)
    {
        var t = Theme;
        using var fonts = new Fonts(t, scale);
        float inner = InnerWidth(PopupWidth, t, scale);
        var hits = new RectangleF[5];
        float smallLine = fonts.Small.GetHeight(96f);
        var rows = new List<Row>
        {
            TextRow(Caps(t, AdviceText.BugReportTitle), fonts.Head, t.Even),
            Spacer(4 * scale),
            NoteRow(Caps(t, AdviceText.BugReportNote), fonts.Small, t, inner, scale),
            Spacer(8 * scale),
            PromptParagraph(Shout(t, view.HasTable ? AdviceText.BugReportWithTable : AdviceText.BugReportNoTable), fonts.Body, t.Text, inner),
            Spacer(8 * scale),
            TextRow(Caps(t, AdviceText.BugReportBoxLabel), fonts.Small, t.Dim),
            Spacer(2 * scale),
            TypingBoxRow(view, fonts.Small, t, inner, scale, hits),
            new(smallLine, (g, r) =>
            {
                using var dim = new SolidBrush(t.Dim);
                Text(g, $"{view.Text.Length} / {BugReport.MaxNoteLength}", fonts.Small, dim, r, RightLine);
            }),
            Spacer(4 * scale),
        };
        // The two tick boxes, each with the line under it.
        rows.Add(TickRow(view.LogFound ? (view.Log ? AdviceText.LogIncluded : AdviceText.LogNotIncluded) : AdviceText.NoLog,
            view.LogFound ? (view.Log ? AdviceText.RemoveLog : AdviceText.AddLog) : AdviceText.NoLogWhy,
            null, view.Log && view.LogFound, view.LogFound, fonts, t, inner, scale, hits, BugLogZone));
        rows.Add(Spacer(6 * scale));
        rows.Add(TickRow(view.ModsFound > 0 ? (view.Mods ? AdviceText.ModsIncluded : AdviceText.ModsNotIncluded) : AdviceText.NoMods,
            view.ModsFound > 0 ? AdviceText.ModsHint(view.Mods, view.ModsFound) : null,
            AdviceText.ModsMaySkip, view.Mods && view.ModsFound > 0, view.ModsFound > 0, fonts, t, inner, scale, hits, BugModsZone));
        rows.Add(Spacer(12 * scale));
        // Report and Cancel, like every pop-up's buttons: lit under the mouse.
        string[] labels = [Caps(t, AdviceText.ReportLabel), Caps(t, AdviceText.CancelLabel)];
        rows.Add(new(PopupButtonHeight * scale, (g, r) =>
        {
            var widths = labels.Select(l => g.MeasureString(l, fonts.Body).Width + 24 * scale).ToArray();
            float x = r.X + (r.Width - widths.Sum() - PopupButtonGap * scale) / 2;
            for (int i = 0; i < labels.Length; i++)
            {
                hits[BugReportZone + i] = new RectangleF(x, r.Y, widths[i], r.Height);
                x += widths[i] + PopupButtonGap * scale;
                DrawButton(g, hits[BugReportZone + i], labels[i], fonts.Body, hover == BugReportZone + i, t, scale, down: 1 * scale);
            }
        }));
        var image = Compose(rows, new PanelView(Locked: true), PopupWidth, t, scale, titleScale: scale / zoom);
        zones = hits;
        return image;
    }

    /// <summary>The note under the title: its lines in a softer amber, a thin amber bar down their left.</summary>
    private static Row NoteRow(string text, Font font, OverlayTheme t, float width, float scale)
    {
        float gap = 8 * scale;
        var lines = WrapLines(text, font, width - gap);
        float line = font.GetHeight(96f);
        return new(line * lines.Count, (g, r) =>
        {
            using var bar = new SolidBrush(Color.FromArgb(170, t.Even));
            g.FillRectangle(bar, r.X, r.Y + 1 * scale, MathF.Max(1, MathF.Round(2 * scale)), r.Height - 2 * scale);
            using var ink = new SolidBrush(Color.FromArgb(205, t.Even));
            for (int i = 0; i < lines.Count; i++)
                Text(g, lines[i], font, ink, new RectangleF(r.X + gap, r.Y + MathF.Round(i * line), r.Width - gap, line), OneLine);
        });
    }

    /// <summary>
    /// The box to type in: a dark well with a faint edge (brighter while it has the keyboard), the
    /// text wrapped in it and the block cursor after it; its last lines once it is longer than the box.
    /// Empty and without the keyboard, a dim hint says to click it.
    /// </summary>
    private static Row TypingBoxRow(BugReportView view, Font font, OverlayTheme t, float width, float scale, RectangleF[] hits)
    {
        float pad = 5 * scale, line = font.GetHeight(96f);
        float height = BugBoxLines * line + 2 * pad;
        return new(height, (g, r) =>
        {
            var box = new RectangleF(r.X, r.Y, r.Width - 1, height);
            hits[BugTextZone] = box;
            using (var path = Rounded(box, 3 * scale))
            {
                using var well = new SolidBrush(Color.FromArgb(200, 0, 0, 0));
                using var edge = new Pen(view.Typing ? t.Text : t.Dim, 1 * scale);
                g.FillPath(well, path);
                g.DrawPath(edge, path);
            }
            float textWidth = box.Width - 2 * pad;
            // Empty, waiting for a click: the hint.
            if (view.Text.Length == 0 && !view.Typing)
            {
                using var hint = new SolidBrush(Color.FromArgb(150, t.Dim));
                Text(g, Caps(t, AdviceText.BugReportBoxHint), font, hint, new RectangleF(box.X + pad, box.Y + pad, textWidth, line), OneLine);
                return;
            }
            // The text, its last lines if it runs past the box, then the cursor after it.
            var lines = WrapLines(Caps(t, view.Text), font, textWidth);
            int first = Math.Max(0, lines.Count - BugBoxLines);
            using var ink = new SolidBrush(t.Text);
            var saved = g.Clip;
            g.SetClip(box);
            for (int i = first; i < lines.Count; i++)
                Text(g, lines[i], font, ink, new RectangleF(box.X + pad, box.Y + pad + MathF.Round((i - first) * line), textWidth, line), OneLine);
            if (view.Typing && view.Caret)
            {
                string last = lines[^1];
                float x = box.X + pad + (last.Length > 0 ? MeasureWidth(last, font) : 0);
                float cw = MeasureWidth("X", font);
                if (x + cw > box.Right - pad) x = box.Right - pad - cw;
                float y = box.Y + pad + MathF.Round((lines.Count - 1 - first) * line);
                g.FillRectangle(ink, x, y + line * 0.15f, cw, line * 0.72f);
            }
            g.Clip = saved;
        });
    }

    /// <summary>
    /// A tick box with its label beside it (bright when ticked, dim when not), then a dim line under
    /// the label (what a click does) and a dim bracketed line under that, if any. A box with nothing to
    /// tick (<paramref name="enabled"/> false) is drawn faded. Its zone is the whole of it.
    /// </summary>
    private static Row TickRow(string label, string? hint, string? aside, bool on, bool enabled, Fonts fonts, OverlayTheme t, float width, float scale, RectangleF[] hits, int zone)
    {
        float line = fonts.Body.GetHeight(96f), small = fonts.Small.GetHeight(96f);
        float box = MathF.Round(line - 6 * scale), gap = 8 * scale, indent = box + gap;
        var hintLines = hint != null ? WrapLines(Caps(t, hint), fonts.Small, width - indent) : [];
        var asideLines = aside != null ? WrapLines(Caps(t, aside), fonts.Small, width - indent) : [];
        float height = line + small * (hintLines.Count + asideLines.Count);
        return new(height, (g, r) =>
        {
            hits[zone] = enabled ? new RectangleF(r.X, r.Y, r.Width, height) : RectangleF.Empty;
            DrawTickSquare(g, r.X + 1 * scale, r.Y + MathF.Round((line - box) / 2), box, on, t.Text, t.Text, enabled ? 1 : UnusedBoxFade);
            using var ink = new SolidBrush(on ? t.Text : t.Dim);
            Text(g, Caps(t, label), fonts.Body, ink, new RectangleF(r.X + indent, r.Y, r.Width - indent, line), OneLine);
            using var dim = new SolidBrush(t.Dim);
            float y = r.Y + line;
            foreach (string l in hintLines.Concat(asideLines))
            {
                Text(g, l, fonts.Small, dim, new RectangleF(r.X + indent, y, r.Width - indent, small), OneLine);
                y += small;
            }
        });
    }
}
