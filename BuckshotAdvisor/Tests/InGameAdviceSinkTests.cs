using BuckshotAdvisor.Core;
using BuckshotAdvisor.Core.Bridge;
using BuckshotAdvisor.Core.Overlay;

namespace BuckshotAdvisor.Tests;

public class InGameAdviceSinkTests
{
    private readonly List<string> _sent = [];
    private InGameAdviceSink Sink() => new(line => { _sent.Add(line); return true; });

    private static Advice SomeAdvice()
    {
        var state = StateDto.Parse("""{ "live": 1, "blank": 2, "playerHp": 2, "dealerHp": 1, "maxHp": 4, "playerItems": { "MagnifyingGlass": 1 } }""");
        var solver = new Solver();
        return Advice.From(state, solver.Analyze(state, 1000), solver);
    }

    [Fact]
    public void SendsNothingToAnOldBridge()
    {
        var sink = Sink();
        sink.ShowStatus("before any hello");
        sink.Observe(new HelloMessage(1, "singleplayer"));
        sink.ShowAdvice(SomeAdvice());

        Assert.Empty(_sent);
    }

    [Fact]
    public void SendsTheOverlaysOwnMessagesToANewBridge()
    {
        var sink = Sink();
        sink.Observe(new HelloMessage(InGameAdviceSink.MinBridgeVersion, "singleplayer"));
        var advice = SomeAdvice();
        sink.ShowAdvice(advice);
        sink.ShowStatus("Dealer's turn...");

        Assert.Equal(2, _sent.Count);
        var first = OverlayMessage.TryParse(_sent[0])!;
        Assert.Equal(OverlayMessage.AdviceType, first.Type);
        Assert.Equal(advice.Options, first.Advice!.Options);
        Assert.Equal(advice.Shells, first.Advice.Shells);
        Assert.Equal("Dealer's turn...", OverlayMessage.TryParse(_sent[1])!.Status);
        Assert.DoesNotContain('\n', _sent[0]); // one line each
    }

    [Fact]
    public void StopsAfterADisconnectUntilTheNextHello()
    {
        var sink = Sink();
        sink.Observe(new HelloMessage(2, "singleplayer"));
        sink.Reset();
        sink.ShowStatus("Waiting for the game to start...");
        Assert.Empty(_sent);

        sink.Observe(new HelloMessage(2, "unsupported")); // the main menu still gets the waiting text
        sink.ShowStatus("Waiting for the game to start...");
        Assert.Single(_sent);
    }

    [Fact]
    public void TheWireFormatIsWhatTheBridgeScriptReads()
    {
        // advisor_bridge.gd reads these exact field names; keep them in step.
        var sink = Sink();
        sink.Observe(new HelloMessage(2, "singleplayer"));
        sink.ShowAdvice(SomeAdvice());

        var line = _sent.Single();
        foreach (var field in new[] { "\"type\":\"advice\"", "\"advice\":", "\"options\":", "\"move\":", "\"winChance\":",
                     "\"chanceLive\":", "\"live\":", "\"blank\":", "\"shells\":", "\"currentInverted\":", "\"exact\":", "\"depth\":" })
            Assert.Contains(field, line);
        Assert.Matches("\"shells\":\\[\"(Unknown|Live|Blank)\"", line);
    }
}
