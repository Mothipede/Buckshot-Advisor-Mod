using BuckshotAdvisor.Cli;
using BuckshotAdvisor.Core;
using BuckshotAdvisor.Core.Bridge;
using BuckshotAdvisor.Core.Overlay;
using BuckshotAdvisor.Installer;

namespace BuckshotAdvisor.Tests;

[Collection("AdvisorData")] // it moves AdvisorData.Folder, like CrashLogTests
public class BrainChoiceTests
{
    [Fact]
    public void TheNewBrainUnlessTheOldOneIsChosen()
    {
        string saved = AdvisorData.Folder;
        AdvisorData.Folder = Directory.CreateTempSubdirectory("brain").FullName;
        try
        {
            Assert.False(BrainChoice.Old);
            Assert.Equal(0, SetupCommand.Brain("old"));
            Assert.True(BrainChoice.Old);
            Assert.Equal(1, SetupCommand.Brain("older"));
            Assert.True(BrainChoice.Old);
            Assert.Equal(0, SetupCommand.Brain("NEW"));
            Assert.False(BrainChoice.Old);
        }
        finally
        {
            Directory.Delete(AdvisorData.Folder, recursive: true);
            AdvisorData.Folder = saved;
        }
    }

    // The choice counts from the next time the game starts, not from the next visit to the main menu.
    [Fact]
    public void AMatchAfterTheMenuKeepsTheBrainTheSessionStartedWith()
    {
        string saved = AdvisorData.Folder;
        AdvisorData.Folder = Directory.CreateTempSubdirectory("brain").FullName;
        try
        {
            var sink = new LastAdvice();
            var live = new LiveMode(sink);
            Assert.True(BrainChoice.Choose(old: true));
            live.OnMessage(new HelloMessage(12, "unsupported"));
            live.OnMessage(new HelloMessage(12, "singleplayer"));
            live.OnMessage(new LoadMessage(1, 2, 4, 4, 4, new() { [Item.Beer] = 1 }, [], 2, 0, [Item.Beer], []));
            live.OnMessage(new TurnMessage(Side.Player));
            // Only the new brain's table has the trays in it.
            Assert.Equal([Item.Beer], sink.Advice!.State!.PlayerTray);
        }
        finally
        {
            Directory.Delete(AdvisorData.Folder, recursive: true);
            AdvisorData.Folder = saved;
        }
    }

    private sealed class LastAdvice : IAdviceSink
    {
        public Advice? Advice { get; private set; }
        public void ShowAdvice(Advice advice) => Advice = advice;
        public void ShowStatus(string message) { }
    }

    [Fact]
    public void TheOldBrainNeverSeesTheTrays()
    {
        const string load = """{"type":"load","live":2,"blank":2,"playerHp":4,"dealerHp":4,"maxHp":4,"playerItems":{"Beer":1},"dealerItems":{"Beer":1},"itemsPerBox":2,"loadIndex":3,"playerTray":["Beer"],"dealerTray":["Beer"]}""";
        foreach (bool old in new[] { false, true })
        {
            var tracker = new KnowledgeTracker(oldBrain: old);
            tracker.Apply(BridgeJson.Parse(load));
            Assert.Equal(!old, tracker.State.RealDealer);
        }
    }
}
