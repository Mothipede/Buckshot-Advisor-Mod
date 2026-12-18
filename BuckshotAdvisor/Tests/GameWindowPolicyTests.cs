using BuckshotAdvisor.Core.Overlay;

namespace BuckshotAdvisor.Tests;

/// <summary>When the overlay shows or hides with the game window (<see cref="Core.Overlay.GameWindowPolicy"/>).</summary>
public class GameWindowPolicyTests
{
    // Present, hidden, what's in front, and whether the overlay should show.
    [Theory]
    // No game window yet: keep showing ("Waiting for the game to start...").
    [InlineData(false, false, ForegroundKind.None, true)]
    [InlineData(false, false, ForegroundKind.Other, true)]
    [InlineData(false, false, ForegroundKind.Desktop, true)]
    // Game in front, or the overlay itself (a click on its buttons).
    [InlineData(true, false, ForegroundKind.Game, true)]
    [InlineData(true, false, ForegroundKind.Overlay, true)]
    // Alt+Tab to another app, Win+D, clicking the desktop.
    [InlineData(true, false, ForegroundKind.Other, false)]
    [InlineData(true, false, ForegroundKind.Desktop, false)]
    // Game minimized / hidden / on another virtual desktop, whatever is in front.
    [InlineData(true, true, ForegroundKind.Game, false)]
    [InlineData(true, true, ForegroundKind.Overlay, false)]
    [InlineData(true, true, ForegroundKind.Other, false)]
    [InlineData(true, true, ForegroundKind.None, false)]
    public void ShowsOnlyWithTheGameInFront(bool present, bool hidden, ForegroundKind fg, bool expected)
    {
        Assert.Equal(expected, GameWindowPolicy.ShouldShow(new(present, hidden, fg)));
    }

    // With no foreground window for a moment, the overlay stays as it is.
    [Fact]
    public void NoForegroundWindowLeavesItAsItIs()
    {
        // Windows reports no foreground window for a moment while switching; don't flicker.
        Assert.Null(GameWindowPolicy.ShouldShow(new(GamePresent: true, GameHidden: false, ForegroundKind.None)));
    }
}
