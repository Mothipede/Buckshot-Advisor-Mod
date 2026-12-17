using BuckshotAdvisor.Core.Overlay;

namespace BuckshotAdvisor.Tests;

/// <summary>The order of the overlay's pop-ups (<see cref="NoticeOrder{T}"/>): never two at once, the mod update first.</summary>
public class NoticeOrderTests
{
    [Fact]
    public void NothingGoesUpBeforeTheReleaseCheckIsDone()
    {
        var order = new NoticeOrder<string>();
        order.Add(NoticeKind.GameUpdated, "game");
        Assert.False(order.TryNext(out _));
        order.CheckDone = true;
        Assert.True(order.TryNext(out var next));
        Assert.Equal("game", next);
    }

    [Fact]
    public void TheModUpdateGoesUpBeforeAGameWarningThatCameFirst()
    {
        var order = new NoticeOrder<string>();
        order.Add(NoticeKind.GameUpdated, "game"); // the bridge said so at the menu, before GitHub answered
        order.Add(NoticeKind.ModUpdate, "mod");
        order.CheckDone = true;
        Assert.True(order.TryNext(out var first));
        Assert.Equal("mod", first);
        Assert.True(order.TryNext(out var second)); // asked again only once the first is closed
        Assert.Equal("game", second);
        Assert.False(order.TryNext(out _));
    }

    [Fact]
    public void AFailedCheckStillLetsTheGameWarningGoUp()
    {
        var order = new NoticeOrder<string> { CheckDone = true }; // offline: nothing about the mod
        order.Add(NoticeKind.GameUpdated, "game");
        Assert.True(order.TryNext(out var next));
        Assert.Equal("game", next);
        Assert.Equal(0, order.Count);
    }
}
