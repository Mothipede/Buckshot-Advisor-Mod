using System.Drawing;
using BuckshotAdvisor.Overlay;

namespace BuckshotAdvisor.Tests;

/// <summary>The screws behind the cheat switch, and the panel swinging on the last one (<see cref="CheatHatch"/>).</summary>
public class CheatHatchTests
{
    private static CheatHatch NewHatch() => new([0, 0, 0, 0]);

    private static ScrewTurn Unscrew(CheatHatch h, int screw)
    {
        var last = ScrewTurn.None;
        for (int i = 0; i < CheatHatch.TurnsToRemove; i++) last = h.Turn(screw);
        return last;
    }

    // Each click turns a screw a bit more until it comes out.
    [Fact]
    public void EachClickTurnsTheScrewUntilItComesOut()
    {
        var h = NewHatch();
        Assert.Equal(ScrewTurn.Turned, h.Turn(0));
        Assert.Equal(CheatHatch.TurnDegrees, h.Angle(0));
        Assert.Equal(ScrewTurn.Turned, h.Turn(0));
        Assert.Equal(ScrewTurn.Out, h.Turn(0));
        Assert.True(h.IsOut(0));
        Assert.Equal(ScrewTurn.None, h.Turn(0)); // gone: nothing left to turn
        Assert.Equal(HatchPhase.Closed, h.Phase);
    }

    // With three screws out the plate hangs on the last one; the fourth drops it.
    [Fact]
    public void ThreeOutLeavesThePanelHangingOnTheLastAndFourDropsIt()
    {
        var h = NewHatch();
        Unscrew(h, 0);
        Unscrew(h, 3);
        Assert.Equal(ScrewTurn.PlateHangs, Unscrew(h, 1));
        Assert.Equal(HatchPhase.Hanging, h.Phase);
        Assert.Equal(2, h.Pivot);
        Assert.True(h.BoardShown);
        Assert.True(h.SwitchOnRight); // it hangs on the left: the switch is on the right

        Assert.Equal(ScrewTurn.PlateFalls, Unscrew(h, 2));
        Assert.Equal(HatchPhase.Open, h.Phase);
    }

    // Flipping the switch puts the screws and plate back after the fade.
    [Fact]
    public void TheSwitchPutsItAllBackAfterTheFade()
    {
        var h = NewHatch();
        Assert.False(h.Flip()); // the panel is still on
        foreach (int s in new[] { 0, 1, 2 }) Unscrew(h, s);
        Assert.True(h.Flip());
        Assert.Equal(ScrewTurn.None, h.Turn(3)); // nothing to turn while it goes dark

        h.Reassemble();
        Assert.Equal(HatchPhase.FadingIn, h.Phase);
        Assert.Equal(4, h.ScrewsIn);
        h.Settle();
        Assert.Equal(HatchPhase.Closed, h.Phase);
        Assert.False(h.Touched);
    }

    // A hanging plate swings and comes to rest under its screw.
    [Fact]
    public void ThePanelSwingsDownAndSettlesUnderItsScrew()
    {
        // Hanging from its top left corner, the panel's centre ends up straight under the screw.
        var plate = new SwingingPlate(new SizeF(320, 200), new PointF(1000, 50), new PointF(8, 8), 1);
        Assert.False(plate.AtRest);
        for (int i = 0; i < 1200 && !plate.AtRest; i++) plate.Step(1 / 60f);

        Assert.True(plate.AtRest);
        Assert.InRange(plate.Centre.X, plate.Pivot.X - 1, plate.Pivot.X + 1);
        Assert.True(plate.Centre.Y > plate.Pivot.Y);
    }

    // With no screws left the plate falls out of view.
    [Fact]
    public void WithTheLastScrewOutItFallsOffTheScreen()
    {
        var plate = new SwingingPlate(new SizeF(320, 200), new PointF(1000, 50), new PointF(312, 8), 1);
        plate.Step(0.2f);
        plate.Drop();
        Assert.True(plate.Falling);
        for (int i = 0; i < 300 && !plate.Gone(1080); i++) plate.Step(1 / 60f);
        Assert.True(plate.Gone(1080));
    }

    // Dragging the panel carries the hanging plate along, still swinging.
    [Fact]
    public void AHangingPlateMovesWithThePanelAndKeepsSwinging()
    {
        var plate = new SwingingPlate(new SizeF(320, 200), new PointF(1000, 50), new PointF(8, 8), 1);
        for (int i = 0; i < 10; i++) plate.Step(1 / 60f);
        var (angle, spin, centre) = (plate.Angle, plate.Spin, plate.Centre);

        plate.MoveBy(-900, 700);

        Assert.Equal(new PointF(108, 758), plate.Pivot);
        Assert.Equal((angle, spin), (plate.Angle, plate.Spin));
        Assert.Equal(centre.X - 900, plate.Centre.X, 3);
        Assert.Equal(centre.Y + 700, plate.Centre.Y, 3);
    }
}
