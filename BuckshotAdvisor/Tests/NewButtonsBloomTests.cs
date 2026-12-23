using BuckshotAdvisor.Core.Overlay;
using BuckshotAdvisor.Overlay;

namespace BuckshotAdvisor.Tests;

/// <summary>Blind and expand bloom from the app's first advice until each is clicked once, resting while dulled.</summary>
public class NewButtonsBloomTests
{
    private const long Start = InfoBloom.DelayMs;
    private const long Peak = Start + BloomPulse.PulseMs / 2;

    // Nothing blooms before the first advice.
    [Fact]
    public void NothingBloomsBeforeTheFirstAdvice()
    {
        var bloom = new NewButtonsBloom();
        Assert.False(bloom.Active);
        bloom.Amount(PanelButton.Blind, 0, off: false);
        Assert.Equal(0, bloom.Amount(PanelButton.Blind, Peak, off: false));
    }

    // The first advice starts both, pulse, pulse at full strength, then gentler and slower.
    [Fact]
    public void TheFirstAdviceStartsBothInStep()
    {
        var bloom = new NewButtonsBloom();
        bloom.OnAdvice();
        foreach (var button in NewButtonsBloom.Buttons)
        {
            Assert.Equal(0, bloom.Amount(button, 0, off: false)); // the advice prints in first
            Assert.Equal(BloomPulse.FirstStrength, bloom.Amount(button, Peak, off: false), 3);
            Assert.Equal(BloomPulse.FirstStrength, bloom.Amount(button, Peak + BloomPulse.PulseMs, off: false), 3);
            Assert.Equal(0, bloom.Amount(button, Start + 2 * BloomPulse.PulseMs + BloomPulse.PauseMs / 2, off: false));
            Assert.Equal(BloomPulse.LaterStrength, bloom.Amount(button, Start + BloomPulse.FirstCycleMs + BloomPulse.LaterPulseMs / 2, off: false), 3);
        }
        // Only blind and expand.
        Assert.Equal(0, bloom.Amount(PanelButton.Info, Peak, off: false));
    }

    // A dulled button rests and, lit again, starts over with the full pair, until it is clicked.
    [Fact]
    public void ADulledButtonRestsThenStartsOver()
    {
        var bloom = new NewButtonsBloom();
        bloom.OnAdvice();
        bloom.Amount(PanelButton.Expand, 0, off: false);
        bloom.Amount(PanelButton.Expand, 10_000, off: false);                    // gentler by now
        Assert.Equal(0, bloom.Amount(PanelButton.Expand, 10_100, off: true));    // blind mode on
        Assert.True(bloom.Waiting(PanelButton.Expand));
        Assert.Equal(0, bloom.Amount(PanelButton.Expand, 20_000, off: false));   // blind off: starts over
        Assert.Equal(BloomPulse.FirstStrength, bloom.Amount(PanelButton.Expand, 20_000 + Peak, off: false), 3);
    }

    // A click stops that button for good; the other keeps going.
    [Fact]
    public void AClickStopsOnlyThatButtonForGood()
    {
        var bloom = new NewButtonsBloom();
        bloom.OnAdvice();
        bloom.Amount(PanelButton.Blind, 0, off: false);
        bloom.Amount(PanelButton.Expand, 0, off: false);
        bloom.OnClick(PanelButton.Blind);
        Assert.Equal(0, bloom.Amount(PanelButton.Blind, Peak, off: false));
        Assert.Equal(BloomPulse.FirstStrength, bloom.Amount(PanelButton.Expand, Peak, off: false), 3);
        Assert.True(bloom.Active);

        bloom.OnClick(PanelButton.Expand);
        Assert.False(bloom.Active);
        bloom.OnAdvice(); // a new match doesn't bring it back
        Assert.False(bloom.Active);
    }

    // The menu and "waiting for the game" mean no match is on; the match's own statuses don't.
    [Fact]
    public void TheMenuAndWaitingStatusesMeanNoMatch()
    {
        Assert.True(StatusText.IsOutOfMatch(StatusText.MenuStatus));
        Assert.True(StatusText.IsOutOfMatch(StatusText.MenuStatus + "\n- an achievement note"));
        Assert.True(StatusText.IsOutOfMatch(StatusText.WaitingForGame));
        Assert.False(StatusText.IsOutOfMatch("The dealer is loading the shotgun..."));
        Assert.False(StatusText.IsOutOfMatch("Sign the waiver."));
    }

    // The stats stay on offer in the restroom after a death and in the menu, notes or not, and go once the next match is on its way.
    [Fact]
    public void TheStatsStayInTheRestroomAndTheMenu()
    {
        foreach (string phase in new[] { "Door", "Pills", "Revived", "Menu" })
        {
            Assert.True(StatusText.KeepsStats(StatusText.PhaseStatus(phase)!, StatusText.LostStatus));
            Assert.True(StatusText.KeepsStats(AdviceText.WithNote(StatusText.PhaseStatus(phase)!, "A note."), StatusText.LostStatus));
        }
        Assert.True(StatusText.KeepsStats(StatusText.AfterLoss(StatusText.PillsStatus), StatusText.LostStatus));
        Assert.True(StatusText.KeepsStats(StatusText.WaitingForGame, StatusText.PillsStatus)); // shown for a moment on the way to the menu
        foreach (string phase in new[] { "Splash", "Died", "Hallway", "Seat", "Waiver", "Items", "Loading", "Lost", "Won", "Ending" })
            Assert.False(StatusText.KeepsStats(StatusText.PhaseStatus(phase)!, StatusText.LostStatus));
    }

    // A new game started from the menu has nothing played yet: its restroom doesn't show the last match's stats.
    [Fact]
    public void ANewGameFromTheMenuDropsTheStats()
    {
        foreach (string phase in new[] { "Door", "Pills", "Revived" })
            Assert.False(StatusText.KeepsStats(StatusText.PhaseStatus(phase)!, StatusText.MenuStatus));
    }

    // Shot down and brought back, the match goes on; lost or over, it doesn't.
    [Fact]
    public void AMatchGoesOnAfterTheDefibrillator()
    {
        Assert.True(StatusText.MatchGoesOn(StatusText.PhaseStatus("Died", 1)!));
        Assert.True(StatusText.MatchGoesOn(StatusText.PhaseStatus("Revived", 1)!));
        Assert.True(StatusText.MatchGoesOn(StatusText.PhaseStatus("Revived")!));
        foreach (string phase in new[] { "Lost", "Ending", "Pills", "Door", "Menu" })
            Assert.False(StatusText.MatchGoesOn(StatusText.PhaseStatus(phase)!));
    }

    // Shot down, the match lost and the dealer beaten end the play: blind mode dulls with them.
    [Fact]
    public void TheEndOfPlayStatusesAreKnown()
    {
        Assert.True(StatusText.EndsPlay(StatusText.PhaseStatus("Won")!));
        Assert.True(StatusText.EndsPlay(StatusText.PhaseStatus("Lost")! + " Your recap..."));
        Assert.True(StatusText.EndsPlay(StatusText.PhaseStatus("Died", 2)!));
        Assert.True(StatusText.EndsPlay(StatusText.PhaseStatus("Died")!));
        Assert.False(StatusText.EndsPlay(StatusText.PhaseStatus("RoundWon", 1)!));
        Assert.False(StatusText.EndsPlay(StatusText.PhaseStatus("Revived", 2)!));
        Assert.False(StatusText.EndsPlay(StatusText.PhaseStatus("DoubleOrNothing")!));
    }
}
