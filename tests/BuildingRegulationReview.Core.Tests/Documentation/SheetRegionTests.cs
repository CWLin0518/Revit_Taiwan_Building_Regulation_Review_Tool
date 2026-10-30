using System;
using BuildingRegulationReview.Application.Documentation;
using Xunit;

namespace BuildingRegulationReview.Core.Tests.Documentation;

/// <summary>
/// Spec 12.3「建立前顯示視埠位置預覽與碰撞檢查」: the rectangle the whole layout is built out of, and
/// the rule that decides whether two viewports cover the same paper (spec 12.4「互相重疊」).
/// </summary>
public class SheetRegionTests
{
    [Fact]
    public void TwoViewportsSharingAnEdgeDoNotOverlap()
    {
        var left = new SheetRegion(0, 0, 100, 50);
        var right = new SheetRegion(100, 0, 100, 50);

        // The automatic layout butts columns up against each other on purpose; calling that a
        // collision would make every clean sheet report one.
        Assert.False(left.Overlaps(right));
        Assert.False(right.Overlaps(left));
    }

    [Fact]
    public void AnOverlapWithinTheEdgeToleranceIsStillNotOne()
    {
        var left = new SheetRegion(0, 0, 100, 50);
        var right = new SheetRegion(100 - (SheetRegion.TouchToleranceMm / 2), 0, 100, 50);

        Assert.False(left.Overlaps(right));
    }

    [Fact]
    public void RealOverlapIsReportedBothWays()
    {
        var plan = new SheetRegion(0, 0, 100, 50);
        var legend = new SheetRegion(90, 10, 100, 50);

        Assert.True(plan.Overlaps(legend));
        Assert.True(legend.Overlaps(plan));
        Assert.Equal(new SheetRegion(90, 10, 10, 40), plan.Intersection(legend));
    }

    [Fact]
    public void AnEmptyRegionCollidesWithNothing()
    {
        var paper = new SheetRegion(0, 0, 841, 594);

        Assert.False(paper.Overlaps(SheetRegion.Empty));
        Assert.False(SheetRegion.Empty.Overlaps(paper));
    }

    [Fact]
    public void ARegionExactlyFillingThePaperIsInsideIt()
    {
        var paper = new SheetRegion(0, 0, 841, 594);

        Assert.True(paper.Contains(new SheetRegion(0, 0, 841, 594)));
        Assert.False(paper.Contains(new SheetRegion(0, 0, 841, 600)));
        Assert.False(paper.Contains(new SheetRegion(-10, 0, 100, 100)));
    }

    [Fact]
    public void DisjointRegionsShareNothing()
    {
        var a = new SheetRegion(0, 0, 10, 10);
        var b = new SheetRegion(50, 50, 10, 10);

        Assert.Equal(SheetRegion.Empty, a.Intersection(b));
    }

    [Fact]
    public void MovingAViewportKeepsItsSizeAndCentresItWhereAsked()
    {
        var moved = new SheetRegion(0, 0, 100, 50).CenteredAt(400, 300);

        Assert.Equal(350, moved.LeftMm);
        Assert.Equal(275, moved.BottomMm);
        Assert.Equal(100, moved.WidthMm);
        Assert.Equal(50, moved.HeightMm);
        Assert.Equal(400, moved.CenterXMm);
        Assert.Equal(300, moved.CenterYMm);
    }

    [Fact]
    public void ARightHandTitleBlockStripIsSubtractedExactly()
    {
        var usable = new SheetRegion(10, 10, 821, 574);
        var strip = SheetLayoutTemplate.RightEdgeStrip(841, 594, 170);

        var content = usable.WithoutEdgeStrip(strip);

        Assert.Equal(new SheetRegion(10, 10, 661, 574), content);
        Assert.False(content.Overlaps(strip));
    }

    [Fact]
    public void ABottomStripLeavesThePaperAboveIt()
    {
        var usable = new SheetRegion(10, 10, 821, 574);

        var content = usable.WithoutEdgeStrip(new SheetRegion(0, 0, 841, 60));

        Assert.Equal(new SheetRegion(10, 60, 821, 524), content);
    }

    [Fact]
    public void AReservedBlockInTheMiddleIsLeftForTheCollisionCheck()
    {
        var usable = new SheetRegion(10, 10, 821, 574);

        // Subtracting it would need two rectangles, and guessing which half to keep would quietly
        // throw away paper the user can see is free. The layout reports a slot that lands on it
        // instead (SheetLayoutIssueKind.TitleBlockReserved).
        var content = usable.WithoutEdgeStrip(new SheetRegion(300, 200, 100, 100));

        Assert.Equal(usable, content);
    }

    [Fact]
    public void AStripCoveringEverythingLeavesNothing()
    {
        var usable = new SheetRegion(10, 10, 100, 100);

        Assert.True(usable.WithoutEdgeStrip(new SheetRegion(0, 0, 200, 200)).IsEmpty);
    }

    [Fact]
    public void ANegativeSizeIsNotARegion()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new SheetRegion(0, 0, -1, 10));
        Assert.Throws<ArgumentOutOfRangeException>(() => new SheetRegion(0, 0, 10, -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => new SheetRegion(double.NaN, 0, 10, 10));
    }

    [Fact]
    public void ShrinkingPastNothingStopsAtNothing()
    {
        var shrunk = new SheetRegion(0, 0, 10, 10).Inflate(-20);

        Assert.True(shrunk.IsEmpty);
        Assert.Equal(0, shrunk.WidthMm);
    }
}
