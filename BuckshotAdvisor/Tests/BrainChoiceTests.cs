using BuckshotAdvisor.Cli;
using BuckshotAdvisor.Core.Bridge;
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
