using BuckshotAdvisor.Overlay;

namespace BuckshotAdvisor.Tests;

/// <summary>A panel taller than the screen is cut to fit and scrolls; one that fits never does.</summary>
public class PanelScrollTests
{
    [Fact]
    public void APanelThatFitsKeepsItsHeightAndDoesNotScroll()
    {
        int visible = PanelScroll.VisibleHeight(500, room: 1000, minimum: 100);
        Assert.Equal(500, visible);
        Assert.Equal(0, PanelScroll.Max(500, visible));
        Assert.Equal(0, PanelScroll.Wheel(0, -PanelScroll.WheelNotch, 48, 0));
    }

    [Fact]
    public void ATallPanelIsCutToTheRoomAndScrollsTheRest()
    {
        int visible = PanelScroll.VisibleHeight(1500, room: 1000, minimum: 100);
        Assert.Equal(1000, visible);
        Assert.Equal(500, PanelScroll.Max(1500, visible));
    }

    [Fact]
    public void NeverSmallerThanTheMinimum()
    {
        Assert.Equal(100, PanelScroll.VisibleHeight(1500, room: 20, minimum: 100));
        Assert.Equal(60, PanelScroll.VisibleHeight(60, room: 20, minimum: 100)); // but never taller than the panel
    }

    [Theory]
    [InlineData(0, -120, 48)]     // a notch towards the player scrolls down
    [InlineData(96, 120, 48)]     // a notch away scrolls back up
    [InlineData(0, 120, 0)]       // not above the top
    [InlineData(480, -240, 500)]  // not past the bottom
    [InlineData(0, -60, 24)]      // half notches (precision touchpads) move half as far
    public void TheWheelScrollsWithinTheContent(int scroll, int delta, int expected) =>
        Assert.Equal(expected, PanelScroll.Wheel(scroll, delta, 48, max: 500));

    [Fact]
    public void TheStepFollowsTheDpiScale() =>
        Assert.Equal(72, PanelScroll.Wheel(0, -PanelScroll.WheelNotch, 48 * 1.5f, max: 500));

    // Dragging the scroll thumb: caught where it was pressed, it follows the mouse; pressed beside
    // it, it jumps so its middle is under the mouse.
    [Fact]
    public void TheThumbFollowsTheMouseFromWhereItWasCaught()
    {
        var area = new System.Drawing.RectangleF(0, 0, 100, 204); // track 200 from y 2 at scale 1
        var thumb = ScrollThumb.Rect(area, 0, 0.25f, 0.5f, 1);
        Assert.Equal(52, thumb.Top, 3);
        Assert.Equal(50, thumb.Height, 3);

        float grab = ScrollThumb.Grab(60, thumb); // caught 8 px below its top
        Assert.Equal(8, grab, 3);
        Assert.Equal(0.25f, ScrollThumb.FromAt(60, grab, area, 0, 1), 3); // not moved yet
        Assert.Equal(0.5f, ScrollThumb.FromAt(110, grab, area, 0, 1), 3); // 50 px down: a quarter of the track

        float beside = ScrollThumb.Grab(180, thumb); // below the thumb: it jumps, held by its middle
        Assert.Equal(25, beside, 3);
        Assert.Equal((180 - 25 - 2) / 200f, ScrollThumb.FromAt(180, beside, area, 0, 1), 3);

        Assert.True(ScrollThumb.InStrip(new System.Drawing.PointF(90, 100), area, 0, 1));
        Assert.False(ScrollThumb.InStrip(new System.Drawing.PointF(50, 100), area, 0, 1));
    }
}
