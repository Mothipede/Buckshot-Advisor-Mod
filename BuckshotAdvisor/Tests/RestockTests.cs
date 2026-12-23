using BuckshotAdvisor.Core;
using BuckshotAdvisor.Core.Bridge;

namespace BuckshotAdvisor.Tests;

/// <summary>How many items the next box gives.</summary>
public class RestockTests
{
    // The load message carries the box's item count.
    [Fact]
    public void TheLoadSaysHowManyItemsTheBoxGives()
    {
        var load = Assert.IsType<LoadMessage>(BridgeJson.Parse("""{"type":"load","live":1,"blank":1,"playerHp":4,"dealerHp":4,"maxHp":4,"playerItems":{},"dealerItems":{},"itemsPerBox":2}"""));
        var t = new KnowledgeTracker();
        t.Apply(load);
        Assert.Equal(2, t.State.ItemsPerBox);

        t.Apply(new LoadMessage(1, 1, 4, 4, 4, new(), new())); // an older bridge: unknown, so nothing counted
        Assert.Equal(0, t.State.ItemsPerBox);
    }
}
