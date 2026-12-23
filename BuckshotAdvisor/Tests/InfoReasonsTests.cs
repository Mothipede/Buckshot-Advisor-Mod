using BuckshotAdvisor.Core.Overlay;
using BuckshotAdvisor.Overlay;

namespace BuckshotAdvisor.Tests;

/// <summary>The info view keeps the reasons it opened with until it closes.</summary>
public class InfoReasonsTests
{
    private static readonly IReadOnlyList<MoveExplanation> First = [new("Shoot the dealer", "73%", ["one"])];
    private static readonly IReadOnlyList<MoveExplanation> Second = [new("Use Beer", "61%", ["two"])];
    private static readonly PanelView Info = new(Info: true);

    // New advice clears the reasons, then sends its own: neither shows until the info view is opened again.
    [Fact]
    public void AnOpenInfoViewKeepsItsReasonsUntilItCloses()
    {
        var reasons = new InfoReasons();
        Assert.Same(First, reasons.For(Info, First));
        Assert.Same(First, reasons.For(Info, []));
        Assert.Same(First, reasons.For(Info, Second));

        Assert.Same(Second, reasons.For(new PanelView(), Second)); // back on the advice
        Assert.False(reasons.Held);
        Assert.Same(Second, reasons.For(Info, Second));
    }

    // Opened before there were any reasons: they don't push the text down when they arrive.
    [Fact]
    public void ReasonsThatArriveLateStayOut()
    {
        var reasons = new InfoReasons();
        Assert.Empty(reasons.For(Info, []));
        Assert.True(reasons.Held);
        Assert.Empty(reasons.For(Info, First));
    }

    // The tab and the GOD moment cover the info view, so it opens afresh after them.
    [Fact]
    public void CoveredItLetsGoOfThem()
    {
        foreach (var covered in new[] { Info with { Minimized = true }, Info with { Locked = true } })
        {
            var reasons = new InfoReasons();
            reasons.For(Info, First);
            reasons.For(covered, Second);
            Assert.False(reasons.Held);
            Assert.Same(Second, reasons.For(Info, Second));
        }
    }
}
