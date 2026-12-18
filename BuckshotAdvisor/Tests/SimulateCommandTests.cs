using System.Collections.Concurrent;
using BuckshotAdvisor.Cli;
using BuckshotAdvisor.Core.Bridge;

namespace BuckshotAdvisor.Tests;

/// <summary>Reading simulation scripts (<see cref="Cli.SimulateCommand"/>).</summary>
public class SimulateCommandTests
{
    private static readonly string DemoScript =
        Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "Samples", "demo-game.jsonl");

    // A script's message, wait and comment lines are all read.
    [Fact]
    public void ParsesMessagesWaitsAndComments()
    {
        var steps = SimulateCommand.Parse(["# hi", "", "wait 250", """{"type":"turn","side":"Player"}"""]);
        Assert.Equal(2, steps.Count);
        Assert.Equal(new SimulateCommand.WaitStep(250), steps[0]);
        Assert.IsType<SimulateCommand.SendStep>(steps[1]);
    }

    // A bad line's error names its line number.
    [Theory]
    [InlineData("wait soon")]
    [InlineData("""{"type":"nope"}""")]
    public void BadLinesNameTheLineNumber(string bad)
    {
        var e = Assert.Throws<FormatException>(() => SimulateCommand.Parse(["# ok", bad]));
        Assert.StartsWith("Line 2:", e.Message);
    }

    // The demo script plays through without the tracker going out of sync.
    [Fact]
    public void DemoScriptKeepsTheTrackerInSync()
    {
        var tracker = new KnowledgeTracker();
        foreach (var step in SimulateCommand.Parse(File.ReadLines(DemoScript)).OfType<SimulateCommand.SendStep>())
        {
            tracker.Apply(BridgeJson.Parse(step.Line));
            Assert.Null(tracker.OutOfSyncReason);
        }
        Assert.True(tracker.IsReady);
        Assert.Equal(5, tracker.State.Remaining);
    }

    // The script's lines reach a listener over TCP.
    [Fact]
    public async Task SendsTheScriptToAListener()
    {
        await using var listener = new BridgeListener(port: 0);
        var received = new BlockingCollection<BridgeMessage>();
        listener.MessageReceived += received.Add;
        listener.Start();

        var steps = SimulateCommand.Parse(["""{"type":"turn","side":"Dealer"}""", "wait 10", """{"type":"invert","by":"Player"}"""]);
        await SimulateCommand.SendAsync(steps, listener.Port, delayMs: 0);

        Assert.True(received.TryTake(out var first, TimeSpan.FromSeconds(5)));
        Assert.True(received.TryTake(out var second, TimeSpan.FromSeconds(5)));
        Assert.IsType<TurnMessage>(first);
        Assert.IsType<InvertMessage>(second);
    }
}
