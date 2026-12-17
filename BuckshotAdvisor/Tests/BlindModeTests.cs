using BuckshotAdvisor.Overlay;

namespace BuckshotAdvisor.Tests;

/// <summary>The eye button: blind mode folds the panel back to compact and survives the GOD lock.</summary>
public class BlindModeTests
{
    [Fact]
    public void TurningBlindOnFoldsAnExpandedPanel()
    {
        var blind = new PanelView(Expanded: true).ToggleBlind();
        Assert.True(blind.Blind);
        Assert.False(blind.Expanded);
    }

    [Fact]
    public void TurningBlindOffLeavesTheCompactPanelAndKeepsTheRest()
    {
        var view = new PanelView(Info: true, Blind: true).ToggleBlind();
        Assert.Equal(new PanelView(Info: true), view);
    }

    [Fact]
    public void GodKeepsBlindModeAndGivesTheViewBack()
    {
        var chosen = new PanelView(Blind: true);
        var viewLock = new PanelViewLock();

        var god = viewLock.OnMessage(chosen, PanelViewLock.GodStatus);
        Assert.Equal(new PanelView(Locked: true, Blind: true), god);
        Assert.Equal(chosen, viewLock.OnMessage(god, null));
    }
}
