using BuckshotAdvisor.Cli;
using BuckshotAdvisor.Core;
using BuckshotAdvisor.Core.Bridge;
using BuckshotAdvisor.Core.Overlay;

namespace BuckshotAdvisor.Tests;

public class LiveModeTests
{
    private sealed class RecordingSink : IAdviceSink
    {
        public List<Advice> Advice { get; } = [];
        public List<string> Status { get; } = [];
        public void ShowAdvice(Advice advice) => Advice.Add(advice);
        public void ShowStatus(string message) => Status.Add(message);
    }

    [Fact]
    public void AdvisesOnEveryPlayerTurnOfTheDemoGame()
    {
        var sink = new RecordingSink();
        var live = new LiveMode(sink);
        string demo = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "Samples", "demo-game.jsonl");

        foreach (var step in SimulateCommand.Parse(File.ReadLines(demo)).OfType<SimulateCommand.SendStep>())
            live.OnMessage(BridgeJson.Parse(step.Line));

        Assert.Equal(6, sink.Advice.Count);
        Assert.All(sink.Advice, a => Assert.Equal(Side.Player, a.Turn));
        // After the magnifier showed a blank, the chambered shell is known.
        Assert.Equal(0.0, sink.Advice[1].ChanceLive, 6);
        Assert.Contains(sink.Status, s => s.StartsWith("New load: 3 live"));
        Assert.DoesNotContain(sink.Status, s => s.StartsWith("Lost track"));
    }

    [Fact]
    public void SaysSoWhenItJoinedMidLoad()
    {
        var sink = new RecordingSink();
        new LiveMode(sink).OnMessage(new TurnMessage(Side.Player));

        Assert.Empty(sink.Advice);
        Assert.Contains(sink.Status, s => s.Contains("next load"));
    }
}
