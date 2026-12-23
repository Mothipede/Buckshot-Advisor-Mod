using BuckshotAdvisor.Cli;
using BuckshotAdvisor.Core;
using BuckshotAdvisor.Core.Bridge;
using BuckshotAdvisor.Core.Overlay;

namespace BuckshotAdvisor.Tests;

/// <summary>
/// A new connection re-sends the load so far, after a "replay" line that says how many lines it is
/// (<see cref="ReplayMessage"/>). Live mode takes them in without flashing or counting them again.
/// </summary>
public class ReplayTests
{
    private sealed class RecordingSink : IAdviceSink
    {
        public List<Advice> Advice { get; } = [];
        public List<string> Status { get; } = [];
        public void ShowAdvice(Advice advice) => Advice.Add(advice);
        public void ShowStatus(string message) => Status.Add(message);
    }

    private static (LiveMode Live, RecordingSink Sink) NewLive()
    {
        var sink = new RecordingSink();
        var live = new LiveMode(sink) { RunInBackground = _ => { }, Schedule = (_, work) => work() };
        return (live, sink);
    }

    // One live in four, fired at the dealer: lucky.
    private static readonly BridgeMessage[] LoadSoFar =
    [
        new LoadMessage(1, 3, 4, 4, 4, [], []),
        new TurnMessage(Side.Player),
        new ShotMessage(Side.Player, Side.Dealer, Shell.Live, 1),
    ];

    private static void Play(LiveMode live, IEnumerable<BridgeMessage> messages)
    {
        foreach (var m in messages) live.OnMessage(m);
    }

    // Lines replayed after a reconnect aren't counted or flashed again.
    [Fact]
    public void AReplayAfterADroppedConnectionIsNotCountedTwice()
    {
        var (live, sink) = NewLive();
        live.OnMessage(new HelloMessage(7, "singleplayer"));
        Play(live, LoadSoFar);
        Assert.Single(sink.Status, AdviceText.LuckyFlash);
        int advice = sink.Advice.Count, status = sink.Status.Count;

        // The connection drops and comes back: hello, then the load so far again.
        live.OnMessage(new HelloMessage(7, "singleplayer"));
        live.OnMessage(new ReplayMessage(LoadSoFar.Length));
        Play(live, LoadSoFar);
        Assert.Equal(status, sink.Status.Count); // no "New load", no second "Lucky."
        // The replayed turn isn't advised again; at most the dealer's card, where things stand.
        Assert.All(sink.Advice.Skip(advice), a => Assert.True(a.DealerPlaying));
        Assert.True(sink.Advice[^1].DealerPlaying);

        live.OnMessage(new PhaseMessage("Ending"));
        Assert.Contains("followed the advice on\u20281 of 1 moves", sink.Status[^1]);
        Assert.Contains("Lucky 1\n", sink.Status[^1]);
    }

    // A fresh advisor (started mid-load) has nothing to count twice: the moves go in its recap,
    // but the old shots still don't flash.
    [Fact]
    public void AReplayToAFreshAdvisorIsCountedButNotFlashed()
    {
        var (live, sink) = NewLive();
        live.OnMessage(new HelloMessage(7, "singleplayer"));
        live.OnMessage(new ReplayMessage(LoadSoFar.Length));
        Play(live, LoadSoFar);
        Assert.DoesNotContain(AdviceText.LuckyFlash, sink.Status);

        // What comes after the replay is shown as usual.
        live.OnMessage(new ShotMessage(Side.Dealer, Side.Dealer, Shell.Blank, 0));
        live.OnMessage(new TurnMessage(Side.Player));
        Assert.False(sink.Advice[^1].DealerPlaying);
    }

    // The replay message writes and reads back the same.
    [Fact]
    public void TheReplayLineSurvivesTheWire() =>
        Assert.Equal(new ReplayMessage(3), BridgeJson.Parse("""{"type":"replay","count":3}"""));
}
