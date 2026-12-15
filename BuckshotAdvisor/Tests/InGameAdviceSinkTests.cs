using System.Text.Json;
using BuckshotAdvisor.Core;
using BuckshotAdvisor.Core.Bridge;
using BuckshotAdvisor.Core.Overlay;

namespace BuckshotAdvisor.Tests;

public class InGameAdviceSinkTests
{
    private readonly List<string> _sent = [];
    private InGameAdviceSink Sink() => new(line => { _sent.Add(line); return true; });

    // 0 live, 1 blank: the one shell left is a blank, though nobody looked at it.
    private static Advice SomeAdvice(string json = """{ "live": 1, "blank": 2, "playerHp": 2, "dealerHp": 1, "maxHp": 4, "playerItems": { "MagnifyingGlass": 1 } }""")
    {
        var state = StateDto.Parse(json);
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
    public void SendsTheOverlaysCardAndStatusToANewBridge()
    {
        var sink = Sink();
        sink.Observe(new HelloMessage(InGameAdviceSink.MinBridgeVersion, "singleplayer"));
        var advice = SomeAdvice();
        sink.ShowAdvice(advice);
        sink.ShowStatus("Dealer's turn...");

        Assert.Equal(2, _sent.Count);
        Assert.DoesNotContain('\n', _sent[0]); // one line each
        using var doc = JsonDocument.Parse(_sent[0]);
        var root = doc.RootElement;
        Assert.Equal("card", root.GetProperty("type").GetString());
        var card = AdviceCard.From(advice);
        Assert.Equal(card.Headline, root.GetProperty("card").GetProperty("headline").GetString());
        Assert.Equal(AdviceText.HowItWorks.Count, root.GetProperty("howItWorks").GetArrayLength());
        Assert.Equal("Dealer's turn...", OverlayMessage.TryParse(_sent[1])!.Status);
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
        // advisor_bridge.gd reads these exact names; keep them in step with it.
        // Two blanks, so there is still a second move to list (on the last shell the solver drops the
        // moves that can't matter).
        string line = InGameAdviceSink.CardLine(SomeAdvice("""{ "live": 0, "blank": 2, "playerHp": 2, "dealerHp": 1, "maxHp": 4 }"""));

        using var doc = JsonDocument.Parse(line);
        var card = doc.RootElement.GetProperty("card");
        foreach (var name in new[] { "headlineLabel", "headline", "winPercent", "certainty", "shellLine", "countLine", "alternativesHeading" })
            Assert.Equal(JsonValueKind.String, card.GetProperty(name).ValueKind);
        var alternative = card.GetProperty("alternatives")[0];
        Assert.Equal(JsonValueKind.String, alternative.GetProperty("move").ValueKind);
        Assert.Equal(JsonValueKind.String, alternative.GetProperty("winPercent").ValueKind);
        // Shells come already inferred: the counts say both shells are blanks.
        Assert.Equal("Blank", card.GetProperty("shells")[0].GetString());
        Assert.Equal(JsonValueKind.String, doc.RootElement.GetProperty("howItWorks")[0].ValueKind);
    }

    [Fact]
    public void SendsWhyEachMoveScoresWhatItDoesUnderItsCard()
    {
        var sink = Sink();
        sink.Observe(new HelloMessage(2, "singleplayer"));
        var state = StateDto.Parse("""{ "live": 1, "blank": 2, "playerHp": 2, "dealerHp": 1, "maxHp": 4, "dealerItems": { "Handcuffs": 1 } }""");
        var solver = new Solver();
        var moves = solver.Analyze(state.Clone(), 1000);
        sink.ShowAdvice(Advice.From(state.Clone(), moves, solver));
        sink.ShowExplanations(MoveExplanation.From(Explainer.ExplainTop(state, solver, moves), state.Turn));

        Assert.Equal(2, _sent.Count);
        using var doc = JsonDocument.Parse(_sent[1]);
        Assert.Equal("why", doc.RootElement.GetProperty("type").GetString());
        var why = doc.RootElement.GetProperty("why").EnumerateArray().Select(e => e.GetString()!).ToList();
        Assert.Contains(why, line => line.Contains("Overall you win"));
        Assert.Single(why, line => line.Contains("Handcuffs")); // the dealer's items once, not per move

        sink.ShowStatus("Dealer's turn...");
        sink.ShowExplanations([new MoveExplanation("Shoot yourself", "60%", ["late"])]); // too late: dropped
        Assert.Equal(3, _sent.Count);
    }
}