using BuckshotAdvisor.Core.Overlay;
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

    [Fact]
    public void TheInfoNoteSaysWhatPressingTheEyeDoesNow()
    {
        Assert.EndsWith("Press it to turn it on.", AdviceText.BlindMode(on: false)[0]);
        Assert.EndsWith("Press it again to turn it off.", AdviceText.BlindMode(on: true)[0]);
        Assert.Equal(AdviceText.BlindMode(false).Skip(1), AdviceText.BlindMode(true).Skip(1));
    }
}
