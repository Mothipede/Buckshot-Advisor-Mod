using BuckshotAdvisor.Core.Overlay;
using BuckshotAdvisor.Overlay;

namespace BuckshotAdvisor.Tests;

/// <summary>The eye button: blind mode folds the panel back to compact and survives the GOD lock.</summary>
public class BlindModeTests
{
    // At the recap the eye and expand buttons can't be pressed and keep their last state.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheRecapFreezesTheEyeAndExpandInTheStateTheyWereLeftIn(bool blind)
    {
        var chosen = new PanelView(Blind: blind);
        var atRecap = chosen with { NoMoves = true, AtRecap = true };
        Assert.True(atRecap.IsOff(PanelButton.Blind));
        Assert.True(atRecap.IsOff(PanelButton.Expand));
        Assert.Equal(blind, atRecap.Blind);
        Assert.False(atRecap.IsOff(PanelButton.Info));
        Assert.False(atRecap.IsOff(PanelButton.Minimize));

        // The recap goes (menu, a new game): the eye stays dulled, as it was left, until a match is on.
        var menu = chosen with { NoMoves = true, OutOfMatch = true };
        Assert.True(menu.IsOff(PanelButton.Blind));
        Assert.Equal(blind, menu.Blind);
        // The next match's first advice: both work again, as they were.
        var firstMove = chosen with { NoMoves = false };
        Assert.False(firstMove.IsOff(PanelButton.Blind));
        Assert.Equal(blind, firstMove.IsOff(PanelButton.Expand)); // blind still keeps expand off
        Assert.Equal(blind, firstMove.Blind);
    }

    // Out of a match (the app just started, or the match ended) the eye is dulled; on the first
    // advice it lights up with expand. Between advice in a match (a status line) it stays lit.
    [Fact]
    public void TheEyeLightsUpOnlyOnceAMatchIsOn()
    {
        var start = new PanelView() with { NoMoves = true, OutOfMatch = true };
        Assert.True(start.IsOff(PanelButton.Blind));
        Assert.True(start.IsOff(PanelButton.Expand));

        var firstAdvice = new PanelView();
        Assert.False(firstAdvice.IsOff(PanelButton.Blind));
        Assert.False(firstAdvice.IsOff(PanelButton.Expand));

        var dealerLoading = new PanelView(Blind: true) with { NoMoves = true };
        Assert.False(dealerLoading.IsOff(PanelButton.Blind));
    }

    // Blind mode folds an expanded panel back to compact.
    [Fact]
    public void TurningBlindOnFoldsAnExpandedPanel()
    {
        var blind = new PanelView(Expanded: true).ToggleBlind();
        Assert.True(blind.Blind);
        Assert.False(blind.Expanded);
    }

    // Leaving blind mode doesn't re-expand the panel, and keeps the other settings.
    [Fact]
    public void TurningBlindOffLeavesTheCompactPanelAndKeepsTheRest()
    {
        var view = new PanelView(Info: true, Blind: true).ToggleBlind();
        Assert.Equal(new PanelView(Info: true), view);
    }

    // The GOD lock doesn't turn blind mode off, and the view returns afterwards.
    [Fact]
    public void GodKeepsBlindModeAndGivesTheViewBack()
    {
        var chosen = new PanelView(Blind: true);
        var viewLock = new PanelViewLock();

        var god = viewLock.OnMessage(chosen, PanelViewLock.GodStatus);
        Assert.Equal(new PanelView(Locked: true, Blind: true), god);
        Assert.Equal(chosen, viewLock.OnMessage(god, null));
    }

    // The info view describes what the eye button would do right now.
    [Fact]
    public void TheInfoNoteSaysWhatPressingTheEyeDoesNow()
    {
        Assert.EndsWith("Press it to turn it on.", AdviceText.BlindMode(on: false)[0].Text);
        Assert.EndsWith("Press it again to turn it off.", AdviceText.BlindMode(on: true)[0].Text);
        Assert.Equal(AdviceText.BlindMode(false).Skip(1), AdviceText.BlindMode(true).Skip(1));
    }
}
