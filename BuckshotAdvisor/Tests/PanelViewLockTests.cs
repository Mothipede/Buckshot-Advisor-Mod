using BuckshotAdvisor.Overlay;

namespace BuckshotAdvisor.Tests;

/// <summary>The GOD moment forces the plain compact panel, then gives the player's view back.</summary>
public class PanelViewLockTests
{
    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(false, false, true)]
    public void GodLocksTheCompactViewAndTheNextMessageRestoresIt(bool expanded, bool info, bool minimized)
    {
        var chosen = new PanelView(expanded, info, minimized);
        var viewLock = new PanelViewLock();

        var god = viewLock.OnMessage(chosen, PanelViewLock.GodStatus);
        Assert.Equal(new PanelView(Locked: true), god);
        Assert.Equal(god, viewLock.OnMessage(god, PanelViewLock.GodStatus)); // GOD again: still locked

        Assert.Equal(chosen, viewLock.OnMessage(god, null)); // advice
        Assert.Equal(chosen, viewLock.OnMessage(chosen, "Waiting...")); // and nothing to restore any more
    }

    [Fact]
    public void OnlyTheExactStatusLocks()
    {
        var view = new PanelView(Expanded: true);
        var viewLock = new PanelViewLock();
        Assert.Equal(view, viewLock.OnMessage(view, "God"));
        Assert.Equal(view, viewLock.OnMessage(view, "GOD typed"));
        Assert.Equal(view, viewLock.OnMessage(view, "Lucky"));
    }

    [Theory]
    [InlineData("Lucky.")]
    [InlineData("Unlucky.")]
    public void LuckFlashesLockLikeGod(string word)
    {
        var chosen = new PanelView(Expanded: true);
        var viewLock = new PanelViewLock();
        Assert.Equal(new PanelView(Locked: true), viewLock.OnMessage(chosen, word));
        Assert.Equal(chosen, viewLock.OnMessage(new PanelView(Locked: true), "Dealer's turn..."));
    }
}
