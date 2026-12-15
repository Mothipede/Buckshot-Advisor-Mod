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
        public List<IReadOnlyList<MoveExplanation>> Explained { get; } = [];
        public void ShowExplanations(IReadOnlyList<MoveExplanation> e) => Explained.Add(e);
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
        Assert.DoesNotContain(sink.Status, s => s.StartsWith("Shells don't add up"));
    }

    private static LoadMessage Load(int live, int blank) => new(live, blank, 2, 2, 4,
        new() { [Item.MagnifyingGlass] = 1 }, new());

    [Fact]
    public void WaitsQuietlyWhenTheGameIsAlreadyMidLoad()
    {
        var sink = new RecordingSink();
        var live = new LiveMode(sink);
        live.OnMessage(new HelloMessage(1, "singleplayer"));
        live.OnMessage(new TurnMessage(Side.Player));

        Assert.Empty(sink.Advice);
        Assert.Empty(sink.Status);
    }

    [Fact]
    public void AdvisesTheFirstTurnAsSoonAsTheShotgunIsLoaded()
    {
        var sink = new RecordingSink();
        var live = new LiveMode(sink);
        live.OnMessage(new HelloMessage(1, "singleplayer"));
        live.OnMessage(Load(1, 2));

        var first = Assert.Single(sink.Advice);
        Assert.Equal((1, 2), (first.Live, first.Blank));

        // The turn signal for the same position doesn't repeat it...
        live.OnMessage(new TurnMessage(Side.Player));
        Assert.Single(sink.Advice);

        // ...but the next load advises again, even when it looks the same.
        live.OnMessage(Load(1, 2));
        Assert.Equal(2, sink.Advice.Count);
    }

    [Fact]
    public void AdvisesTheFirstTurnEvenWhenTheTurnSignalComesFirst()
    {
        var sink = new RecordingSink();
        var live = new LiveMode(sink);
        live.OnMessage(new TurnMessage(Side.Player));
        live.OnMessage(Load(1, 2));

        Assert.Single(sink.Advice);
    }

    [Fact]
    public void AdvisesAgainAfterYouActAndKeepTheTurn()
    {
        var sink = new RecordingSink();
        var live = new LiveMode(sink);
        live.OnMessage(Load(1, 2));
        live.OnMessage(new ShotMessage(Side.Player, Side.Player, Shell.Blank, 0));
        live.OnMessage(new TurnMessage(Side.Player));

        Assert.Equal(2, sink.Advice.Count);
        Assert.Equal((1, 1), (sink.Advice[1].Live, sink.Advice[1].Blank));
    }

    [Fact]
    public void BackAtTheMenuItWaitsAndIgnoresTheReplayedOldMatch()
    {
        var sink = new RecordingSink();
        var live = new LiveMode(sink);
        live.OnMessage(new HelloMessage(1, "singleplayer"));
        live.OnMessage(Load(1, 2));
        Assert.Single(sink.Advice);

        // Back at the main menu, the bridge says "unsupported" and then replays the old load.
        live.OnMessage(new HelloMessage(1, "unsupported"));
        live.OnMessage(Load(1, 2));
        live.OnMessage(new TurnMessage(Side.Player));

        Assert.Single(sink.Advice);
        Assert.Equal(LiveMode.WaitingForGame, sink.Status[^1]);

        // A new singleplayer game advises again.
        live.OnMessage(new HelloMessage(1, "singleplayer"));
        live.OnMessage(Load(2, 2));
        Assert.Equal(2, sink.Advice.Count);
        Assert.Equal((2, 2), (sink.Advice[1].Live, sink.Advice[1].Blank));
    }

    [Fact]
    public void WalksThePlayerThroughTheIntroUntilTheFirstLoad()
    {
        var sink = new RecordingSink();
        var live = new LiveMode(sink);

        // The main menu says hello "unsupported"; its phase must still get through.
        live.OnMessage(new HelloMessage(2, "unsupported"));
        live.OnMessage(new PhaseMessage("Menu"));
        Assert.Equal("Start a singleplayer game.", sink.Status[^1]);

        live.OnMessage(new HelloMessage(2, "singleplayer"));
        foreach (var (phase, status) in new[]
        {
            ("Door", "Go through the door."),
            ("Seat", "Walking to the table..."),
            ("Waiver", "Sign the waiver."),
            ("Loading", "The dealer is loading the shotgun..."),
            ("Items", "Take your items from the briefcase."),
            ("Loading", "The dealer is loading the shotgun..."),
        })
        {
            live.OnMessage(new PhaseMessage(phase));
            Assert.Equal(status, sink.Status[^1]);
        }

        live.OnMessage(Load(1, 2));
        int shown = sink.Status.Count;
        // Once the shells are out the advice takes over: "Table" adds nothing.
        live.OnMessage(new PhaseMessage("Table"));
        Assert.Equal(shown, sink.Status.Count);
        Assert.Single(sink.Advice);
    }

    [Theory]
    [InlineData("Table")]
    [InlineData("Bathtub")]
    [InlineData("door")]
    [InlineData("")]
    [InlineData(null)]
    public void PhasesWithNothingToSayAreIgnored(string? phase)
    {
        var sink = new RecordingSink();
        var live = new LiveMode(sink);
        live.OnMessage(new HelloMessage(2, "singleplayer"));
        live.OnMessage(new PhaseMessage(phase!));

        Assert.Empty(sink.Status);
        Assert.Null(LiveMode.PhaseStatus(phase));
    }

    [Fact]
    public void PhasesDoNotDisturbTheGame()
    {
        var sink = new RecordingSink();
        var live = new LiveMode(sink);
        live.OnMessage(new HelloMessage(2, "singleplayer"));
        live.OnMessage(Load(1, 2));
        live.OnMessage(new PhaseMessage("Table"));
        live.OnMessage(new ShotMessage(Side.Player, Side.Player, Shell.Blank, 0));
        live.OnMessage(new TurnMessage(Side.Player));

        Assert.Equal(2, sink.Advice.Count);
        Assert.DoesNotContain(sink.Status, s => s.StartsWith("Error") || s.StartsWith("Shells don't add up"));
    }

    [Fact]
    public void StatusLinesSoundLikeTheGameNotABot()
    {
        var sink = new RecordingSink();
        var live = new LiveMode(sink);
        live.OnMessage(new HelloMessage(1, "unsupported"));
        live.OnMessage(new PhaseMessage("Menu"));
        live.OnMessage(new HelloMessage(1, "singleplayer"));
        foreach (var phase in new[] { "Door", "Seat", "Waiver", "Items", "Loading" })
            live.OnMessage(new PhaseMessage(phase));
        live.OnMessage(new TurnMessage(Side.Player));
        live.OnMessage(Load(1, 1));
        live.OnMessage(new RevealMessage(0, Shell.Live, Item.MagnifyingGlass));
        live.OnMessage(new ShotMessage(Side.Player, Side.Dealer, Shell.Blank, 0)); // contradicts the reveal

        Assert.NotEmpty(sink.Status);
        Assert.All(sink.Status, s =>
        {
            Assert.DoesNotMatch(@"\b(I|I'm|I've|we|joined|connected)\b", s);
            Assert.Equal(s.Trim(), s);
        });
    }

    [Fact]
    public void ExplainsTheShownMovesAfterTheAdviceButOnlyWhileCurrent()
    {
        var sink = new RecordingSink();
        var later = new List<Action>();
        var live = new LiveMode(sink) { RunInBackground = later.Add };
        live.OnMessage(new HelloMessage(1, "singleplayer"));
        live.OnMessage(Load(1, 2));

        var advice = Assert.Single(sink.Advice);
        Assert.Empty(sink.Explained); // not before the advice is out
        later[0]();
        var why = Assert.Single(sink.Explained);
        Assert.Equal(advice.Options.Select(o => o.Move), why.Select(e => e.Move));

        // A new load before the reasons are ready: the old ones are dropped.
        live.OnMessage(Load(2, 2));
        live.OnMessage(Load(1, 3));
        later[1]();
        Assert.Single(sink.Explained);
    }
}