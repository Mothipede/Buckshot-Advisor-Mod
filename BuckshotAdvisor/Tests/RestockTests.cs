using BuckshotAdvisor.Core;
using BuckshotAdvisor.Core.Bridge;

namespace BuckshotAdvisor.Tests;

/// <summary>The next box's items, counted against the 8 item slots (<see cref="ReloadModel.RestockHealth"/>).</summary>
public class RestockTests
{
    private static int[] Tray(params (Item Item, int Count)[] items)
    {
        var tray = new int[GameState.ItemKinds];
        foreach (var (item, n) in items) tray[(int)item] = n;
        return tray;
    }

    // New items only go into free slots.
    [Fact]
    public void OnlyFreeSlotsTakeNewItems()
    {
        Assert.Equal(4, ReloadModel.Fits(Tray(), 4));
        Assert.Equal(2, ReloadModel.Fits(Tray((Item.Beer, 6)), 4));
        Assert.Equal(0, ReloadModel.Fits(Tray((Item.Beer, 8)), 4));
        Assert.Equal(0, ReloadModel.Fits(Tray(), 0)); // no box (round 1), or an older bridge
    }

    // With all 8 slots taken, the box gives nothing.
    [Fact]
    public void AFullTrayGetsNothingFromTheBox()
    {
        Assert.Equal(0, ReloadModel.RestockHealth(Tray((Item.Beer, 8)), 3, 5, 4));
        Assert.True(ReloadModel.RestockHealth(Tray((Item.Beer, 7)), 3, 5, 4) > 0);
    }

    // The point of it: with a full tray before a restock, spending a beer is worth something,
    // because it makes room for an item from the box.
    [Fact]
    public void MakingRoomBeforeARestockScoresBetter()
    {
        var full = new GameState
        {
            Live = 0, Blank = 0, PlayerHp = 3, DealerHp = 3, MaxHp = 5, ItemsPerBox = 4,
            PlayerItems = Tray((Item.Beer, 4), (Item.MagnifyingGlass, 4)),
        };
        var roomMade = full.Clone();
        roomMade.PlayerItems[(int)Item.Beer] = 3;
        Assert.True(ReloadModel.Evaluate(roomMade) > ReloadModel.Evaluate(full));

        // Without a box coming, the beer is simply worth keeping.
        full.ItemsPerBox = roomMade.ItemsPerBox = 0;
        Assert.True(ReloadModel.Evaluate(roomMade) < ReloadModel.Evaluate(full));
    }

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
