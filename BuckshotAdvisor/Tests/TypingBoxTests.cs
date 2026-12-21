using BuckshotAdvisor.Overlay;

namespace BuckshotAdvisor.Tests;

public class TypingBoxTests
{
    private static string[] Shown(string text, int columns) =>
        TypingBox.Wrap(text, columns).Select(l => text.Substring(l.Start, l.Length)).ToArray();

    [Fact]
    public void Wrap_BreaksAtTheLastSpaceThatFits()
    {
        Assert.Equal(["it said ", "shoot me"], Shown("it said shoot me", 10));
    }

    [Fact]
    public void Wrap_BreaksAWordTooLongForALine()
    {
        Assert.Equal(["aaaaa", "aaaaa", "aa"], Shown("aaaaaaaaaaaa", 5));
        Assert.Equal(["ab ", "cdefg", "hij"], Shown("ab cdefghij", 5));
    }

    [Fact]
    public void Wrap_KeepsLineBreaksAndEmptyLines()
    {
        Assert.Equal(["one", "", "two"], Shown("one\n\ntwo", 10));
        Assert.Equal([""], Shown("", 10));
        Assert.Equal(["end", ""], Shown("end\n", 10));
    }

    [Fact]
    public void Wrap_NeverLosesOrRepeatsACharacter()
    {
        var random = new Random(7);
        for (int n = 0; n < 200; n++)
        {
            string text = new(Enumerable.Range(0, random.Next(0, 120)).Select(_ => " ab\nxyz"[random.Next(7)]).ToArray());
            int columns = random.Next(1, 15);
            var lines = TypingBox.Wrap(text, columns);
            Assert.All(lines, l => Assert.InRange(l.Length, 0, columns + 1)); // a space that wraps can stay one past
            Assert.All(lines, l => Assert.DoesNotContain('\n', text.Substring(l.Start, l.Length)));
            Assert.Equal(text.Replace("\n", ""), string.Concat(lines.Select(l => text.Substring(l.Start, l.Length))));
        }
    }

    [Fact]
    public void Locate_PutsAWrapAtTheNextLinesStart()
    {
        var lines = TypingBox.Wrap("it said shoot me", 10); // "it said " | "shoot me"
        Assert.Equal((0, 0), TypingBox.Locate(lines, 0));
        Assert.Equal((0, 7), TypingBox.Locate(lines, 7));
        Assert.Equal((1, 0), TypingBox.Locate(lines, 8));
        Assert.Equal((1, 8), TypingBox.Locate(lines, 16));
    }

    [Fact]
    public void Locate_AtALineBreakStaysOnItsLine()
    {
        var lines = TypingBox.Wrap("ab\ncd", 10);
        Assert.Equal((0, 2), TypingBox.Locate(lines, 2));
        Assert.Equal((1, 0), TypingBox.Locate(lines, 3));
    }

    [Fact]
    public void Vertical_KeepsTheColumnAsFarAsTheLineGoes()
    {
        var lines = TypingBox.Wrap("abcdef\nab\nabcdef", 10);
        Assert.Equal(9, TypingBox.Vertical(lines, 4, +1));  // from column 4 to the end of "ab"
        Assert.Equal(12, TypingBox.Vertical(lines, 9, +1)); // column 2 of the last line
        Assert.Equal(0, TypingBox.Vertical(lines, 4, -1));  // past the top: the start
        Assert.Equal(16, TypingBox.Vertical(lines, 12, +1)); // past the bottom: the end
    }

    [Fact]
    public void Vertical_StaysOnAWrappedLine()
    {
        var lines = TypingBox.Wrap("it said shoot me", 10); // "it said " | "shoot me"
        Assert.Equal(7, TypingBox.Vertical(lines, 16, -1)); // before the space that wraps, not onto the next line
    }

    [Fact]
    public void HomeAndEnd_GoToTheCaretsLine()
    {
        var lines = TypingBox.Wrap("it said shoot me", 10);
        Assert.Equal(8, TypingBox.LineStart(lines, 11));
        Assert.Equal(16, TypingBox.LineEnd(lines, 11));
        Assert.Equal(0, TypingBox.LineStart(lines, 3));
        Assert.Equal(7, TypingBox.LineEnd(lines, 3));
    }

    [Fact]
    public void Words_SkipSpacesThenTheWord()
    {
        Assert.Equal(3, TypingBox.WordLeft("ab cd  ", 7));
        Assert.Equal(0, TypingBox.WordLeft("ab cd", 2));
        Assert.Equal(5, TypingBox.WordRight("ab cd ef", 2));
        Assert.Equal(8, TypingBox.WordRight("ab cd ef", 6));
    }

    [Fact]
    public void Insert_GoesInAtTheCaretAndStopsAtTheMost()
    {
        Assert.Equal(("abXc", 3), TypingBox.Insert("abc", 2, "X", 10));
        Assert.Equal(("abcde", 5), TypingBox.Insert("abc", 3, "dexyz", 5));
        Assert.Equal(("a\nb", 2), TypingBox.Insert("ab", 1, "\r\n", 10));
        Assert.Equal(("ab", 1), TypingBox.Insert("ab", 1, "\t\u0001", 10));
    }

    [Fact]
    public void BackspaceAndDelete_TakeOutAroundTheCaret()
    {
        Assert.Equal(("ac", 1), TypingBox.Backspace("abc", 2));
        Assert.Equal(("abc", 0), TypingBox.Backspace("abc", 0));
        Assert.Equal(("ab", 2), TypingBox.Delete("abc", 2));
        Assert.Equal(("abc", 3), TypingBox.Delete("abc", 3));
        Assert.Equal(("ab  ef", 3), TypingBox.BackspaceWord("ab cd ef", 5));
        Assert.Equal(("ef", 0), TypingBox.BackspaceWord("ab  ef", 4));
    }

    [Fact]
    public void Follow_ScrollsJustEnoughToShowTheCaretsLine()
    {
        Assert.Equal(0, TypingBox.Follow(0, 3, 5, 10));
        Assert.Equal(2, TypingBox.Follow(0, 6, 5, 10));
        Assert.Equal(1, TypingBox.Follow(4, 1, 5, 10));
        Assert.Equal(0, TypingBox.Follow(3, 2, 5, 3)); // everything fits
    }
}
