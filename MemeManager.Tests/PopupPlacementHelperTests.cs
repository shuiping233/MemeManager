using MemeManager.Views;
using Windows.Foundation;
using Xunit;

namespace MemeManager.Tests;

public class PopupPlacementHelperTests
{
    private static readonly Rect Screen = new(0, 0, 1000, 800);

    [Fact]
    public void PlacePopup_UsesPreferredDirection_WhenItFits()
    {
        var anchor = new Rect(400, 300, 100, 100);

        var (x, y, actual) = PopupPlacementHelper.PlacePopup(anchor, 200, 150, Screen, Placement.Above);

        Assert.Equal(Placement.Above, actual);
        Assert.Equal(350, x);
        Assert.Equal(142, y);
    }

    [Fact]
    public void PlacePopup_FlipsAboveToBelow_WhenTopClipped()
    {
        var anchor = new Rect(400, 20, 100, 80);

        var (x, y, actual) = PopupPlacementHelper.PlacePopup(anchor, 200, 150, Screen, Placement.Above);

        Assert.Equal(Placement.Below, actual);
        Assert.Equal(350, x);
        Assert.Equal(108, y);
    }

    [Fact]
    public void PlacePopup_FlipsRightToLeft_WhenRightEdgeOverflow()
    {
        var anchor = new Rect(850, 200, 100, 100);

        var (x, y, actual) = PopupPlacementHelper.PlacePopup(anchor, 200, 150, Screen, Placement.Right);

        Assert.Equal(Placement.Left, actual);
        Assert.Equal(642, x);
        Assert.Equal(200, y);
    }

    [Fact]
    public void PlacePopup_FlipsLeftToRight_WhenLeftEdgeOverflow()
    {
        var anchor = new Rect(20, 200, 100, 100);

        var (x, y, actual) = PopupPlacementHelper.PlacePopup(anchor, 200, 150, Screen, Placement.Left);

        Assert.Equal(Placement.Right, actual);
        Assert.Equal(128, x);
        Assert.Equal(200, y);
    }

    [Fact]
    public void PlacePopup_ClampsToWorkArea_WhenNeitherSideFitsCompletely()
    {
        var anchor = new Rect(0, 0, 1000, 750);

        var (x, y, _) = PopupPlacementHelper.PlacePopup(anchor, 300, 200, Screen, Placement.Below);

        Assert.InRange(x, Screen.X, Screen.Right - 300);
        Assert.InRange(y, Screen.Y, Screen.Bottom - 200);
    }

    [Fact]
    public void PlacePopup_UsesPerpendicularDirection_WhenVerticalCandidatesOverflowLess()
    {
        var area = new Rect(0, 0, 1000, 200);
        var anchor = new Rect(400, 80, 100, 40);

        var (x, y, actual) = PopupPlacementHelper.PlacePopup(anchor, 200, 150, area, Placement.Above);

        Assert.Equal(Placement.Right, actual);
        Assert.Equal(508, x);
        Assert.Equal(50, y);
    }

    [Fact]
    public void PlacePopup_ChoosesLeastOverflow_WhenNoDirectionFitsCompletely()
    {
        var area = new Rect(0, 0, 1000, 400);
        var anchor = new Rect(400, 150, 100, 100);

        var (x, y, actual) = PopupPlacementHelper.PlacePopup(anchor, 200, 300, area, Placement.Above);

        Assert.Equal(Placement.Right, actual);
        Assert.Equal(508, x);
        Assert.Equal(100, y);
    }

    [Fact]
    public void PlacePopup_ClampsOversizedPopupToWorkAreaOrigin()
    {
        var anchor = new Rect(400, 300, 100, 100);

        var (x, y, _) = PopupPlacementHelper.PlacePopup(anchor, 1200, 900, Screen, Placement.Above);

        Assert.Equal(0, x);
        Assert.Equal(0, y);
    }
}
