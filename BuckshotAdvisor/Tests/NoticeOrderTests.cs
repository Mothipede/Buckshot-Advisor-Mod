using BuckshotAdvisor.Core.Overlay;

namespace BuckshotAdvisor.Tests;

/// <summary>The order of the overlay's pop-ups (<see cref="NoticeOrder{T}"/>): never two at once, the mod update first.</summary>
public class NoticeOrderTests
{
    // No pop-up shows until the release check has finished.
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

    // The mod update pop-up shows before a game warning, even one that arrived first.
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

    // The crash pop-up goes up after the mod update (which may already fix it) and before a game warning.
    [Fact]
    public void TheCrashPopupGoesBetweenTheModUpdateAndAGameWarning()
    {
        var order = new NoticeOrder<string>();
        order.Add(NoticeKind.GameUpdated, "game");
        order.Add(NoticeKind.Crash, "crash");
        order.Add(NoticeKind.ModUpdate, "mod");
        order.CheckDone = true;
        var shown = new List<string>();
        while (order.TryNext(out var next)) shown.Add(next);
        Assert.Equal(["mod", "crash", "game"], shown);
    }

    // If the release check fails, the game warning still shows.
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
