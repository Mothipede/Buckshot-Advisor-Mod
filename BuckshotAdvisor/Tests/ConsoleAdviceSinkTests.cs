using BuckshotAdvisor.Cli;

namespace BuckshotAdvisor.Tests;

/// <summary>What the console prints.</summary>
public class ConsoleAdviceSinkTests
{
    // Escape codes in text that came over the bridge are shown as '?', not sent to the terminal.
    [Fact]
    public void ControlCharactersArePrintedAsQuestionMarks()
    {
        Assert.Equal("?]52;c;ZWNobyBoaQ==? missing", ConsoleAdviceSink.Printable("\u001b]52;c;ZWNobyBoaQ==\u0007 missing"));
        Assert.Equal("a?b", ConsoleAdviceSink.Printable("a\rb"));
    }

    // Ordinary text, line breaks included, is left exactly as it is.
    [Fact]
    public void OrdinaryTextIsUnchanged()
    {
        const string text = "Waiting for the game to start... 45.3% win\nnext line";
        Assert.Same(text, ConsoleAdviceSink.Printable(text));
    }
}
