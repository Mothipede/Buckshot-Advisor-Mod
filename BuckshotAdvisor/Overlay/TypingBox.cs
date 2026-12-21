using BuckshotAdvisor.Core.Overlay;

namespace BuckshotAdvisor.Overlay;

/// <summary>One line of the typing box: where it starts in the text, and how many characters it shows.</summary>
internal readonly record struct BoxLine(int Start, int Length)
{
    public int End => Start + Length;
}

/// <summary>
/// The bug report's typing box, as text: wrapping it into lines of a fixed number of columns (its
/// font, VT323, is monospaced), and moving and editing at the caret. An index is a gap between
/// characters, 0 to the text's length. No WinForms here, so the tests can use it.
/// </summary>
internal static class TypingBox
{
    /// <summary>
    /// The text in lines of at most <paramref name="columns"/>: at a line break, at the last space
    /// that fits (the space stays at the end of its line, so a line that breaks at the space just past
    /// it is one longer; the space isn't drawn), or, in a word too long for a line, right where the
    /// line is full. Always at least one line.
    /// </summary>
    public static List<BoxLine> Wrap(string text, int columns)
    {
        columns = Math.Max(1, columns);
        var lines = new List<BoxLine>();
        int from = 0;
        while (true)
        {
            int br = text.IndexOf('\n', from), end = br < 0 ? text.Length : br;
            int s = from;
            while (end - s > columns)
            {
                int cut = s + columns;
                int space = text.LastIndexOf(' ', cut, cut - s); // from the first that doesn't fit, back to just after the line's start
                if (space > s) { lines.Add(new BoxLine(s, space + 1 - s)); s = space + 1; }
                else { lines.Add(new BoxLine(s, columns)); s = cut; }
            }
            lines.Add(new BoxLine(s, end - s));
            if (br < 0) return lines;
            from = br + 1;
        }
    }

    /// <summary>
    /// The line and column of <paramref name="at"/>. Where a wrapped line ends and the next goes on,
    /// it is at the start of the next.
    /// </summary>
    public static (int Line, int Column) Locate(IReadOnlyList<BoxLine> lines, int at)
    {
        for (int i = lines.Count - 1; i > 0; i--)
            if (lines[i].Start <= at) return (i, Math.Min(at - lines[i].Start, lines[i].Length));
        return (0, Math.Clamp(at, 0, lines[0].Length));
    }

    /// <summary>
    /// The index at <paramref name="column"/> on <paramref name="line"/>, kept on that line: on a
    /// line that wraps onto the next, before its last character (after it is the next line's start).
    /// </summary>
    public static int IndexAt(IReadOnlyList<BoxLine> lines, int line, int column)
    {
        line = Math.Clamp(line, 0, lines.Count - 1);
        var l = lines[line];
        bool wraps = line + 1 < lines.Count && lines[line + 1].Start == l.End;
        int last = wraps ? Math.Max(0, l.Length - 1) : l.Length;
        return l.Start + Math.Clamp(column, 0, last);
    }

    /// <summary>Up (-1) or down (+1) a line, in the same column as far as the line goes; past the top or bottom, to its start or end.</summary>
    public static int Vertical(IReadOnlyList<BoxLine> lines, int at, int by)
    {
        var (line, column) = Locate(lines, at);
        int to = line + by;
        if (to < 0) return lines[0].Start;
        if (to >= lines.Count) return lines[^1].End;
        return IndexAt(lines, to, column);
    }

    /// <summary>The start of the caret's line (Home).</summary>
    public static int LineStart(IReadOnlyList<BoxLine> lines, int at) => lines[Locate(lines, at).Line].Start;

    /// <summary>The end of the caret's line (End).</summary>
    public static int LineEnd(IReadOnlyList<BoxLine> lines, int at)
    {
        int line = Locate(lines, at).Line;
        return IndexAt(lines, line, lines[line].Length);
    }

    /// <summary>Back to the start of the word before the caret (Ctrl+Left).</summary>
    public static int WordLeft(string text, int at)
    {
        at = Math.Clamp(at, 0, text.Length);
        while (at > 0 && char.IsWhiteSpace(text[at - 1])) at--;
        while (at > 0 && !char.IsWhiteSpace(text[at - 1])) at--;
        return at;
    }

    /// <summary>On past the end of the word after the caret (Ctrl+Right).</summary>
    public static int WordRight(string text, int at)
    {
        at = Math.Clamp(at, 0, text.Length);
        while (at < text.Length && char.IsWhiteSpace(text[at])) at++;
        while (at < text.Length && !char.IsWhiteSpace(text[at])) at++;
        return at;
    }

    /// <summary>
    /// <paramref name="typed"/> put in at the caret, without control characters (a line break stays
    /// one), and only as much as fits in <paramref name="max"/>: the new text and caret.
    /// </summary>
    public static (string Text, int At) Insert(string text, int at, string typed, int max)
    {
        at = Math.Clamp(at, 0, text.Length);
        string kept = BugReport.Printable(typed);
        int room = Math.Max(0, max - text.Length);
        if (kept.Length > room) kept = kept[..room];
        return (text[..at] + kept + text[at..], at + kept.Length);
    }

    /// <summary>The character before the caret taken out (Backspace).</summary>
    public static (string Text, int At) Backspace(string text, int at)
    {
        at = Math.Clamp(at, 0, text.Length);
        return at == 0 ? (text, 0) : (text.Remove(at - 1, 1), at - 1);
    }

    /// <summary>The word before the caret taken out (Ctrl+Backspace).</summary>
    public static (string Text, int At) BackspaceWord(string text, int at)
    {
        at = Math.Clamp(at, 0, text.Length);
        int from = WordLeft(text, at);
        return (text[..from] + text[at..], from);
    }

    /// <summary>The character after the caret taken out (Delete).</summary>
    public static (string Text, int At) Delete(string text, int at)
    {
        at = Math.Clamp(at, 0, text.Length);
        return at == text.Length ? (text, at) : (text.Remove(at, 1), at);
    }

    /// <summary>
    /// The first line shown, so the caret's line is in sight in a box of <paramref name="shown"/>
    /// lines, moving as little as it can from <paramref name="top"/>.
    /// </summary>
    public static int Follow(int top, int caretLine, int shown, int lineCount)
    {
        if (caretLine < top) top = caretLine;
        else if (caretLine >= top + shown) top = caretLine - shown + 1;
        return Math.Clamp(top, 0, Math.Max(0, lineCount - shown));
    }
}
