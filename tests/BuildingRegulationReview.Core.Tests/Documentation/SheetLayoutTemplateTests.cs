using System;
using System.Linq;
using BuildingRegulationReview.Application.Documentation;
using Xunit;

namespace BuildingRegulationReview.Core.Tests.Documentation;

/// <summary>
/// P4-T04: putting the layout settings onto the paper the adapter measured off the project's own
/// title block (spec 12.3「內容可由配置檔定義」, spec 12.3 Title Block). The settings' defaults describe
/// an A1 sheet; the project's title block is whatever it is, and the reserved strip has to come along
/// when the paper changes.
/// </summary>
/// <remarks>
/// <c>WithPaper</c> alone drops the reserved regions, which lays the content over the title block —
/// so the two steps are one method, and these tests are what hold them together. The strip keeps its
/// millimetres rather than scaling with the sheet because the text in a title block is the same size
/// on A1 and on A0, and because the Revit API cannot say which part of a title block family is the
/// text block at all (ARCHITECTURE §6.2.5).
/// </remarks>
public sealed class SheetLayoutTemplateTests
{
    /// <summary>A0 landscape — the paper an adapter measuring a larger title block would report.</summary>
    private const double A0WidthMm = 1189;
    private const double A0HeightMm = 841;

    [Fact]
    public void The_default_title_block_strip_follows_the_right_hand_edge_onto_larger_paper()
    {
        var a0 = SheetLayoutTemplate.Default.WithMeasuredPaper(A0WidthMm, A0HeightMm);

        Assert.Equal(A0WidthMm, a0.PaperWidthMm);
        Assert.Equal(A0HeightMm, a0.PaperHeightMm);

        var strip = Assert.Single(a0.ReservedRegions);
        Assert.Equal(SheetLayoutTemplate.DefaultTitleBlockStripMm, strip.WidthMm);
        Assert.Equal(A0WidthMm, strip.RightMm);
        Assert.Equal(A0WidthMm - SheetLayoutTemplate.DefaultTitleBlockStripMm, strip.LeftMm);
        Assert.Equal(0, strip.BottomMm);
        Assert.Equal(A0HeightMm, strip.HeightMm);
    }

    [Fact]
    public void The_default_title_block_strip_follows_the_right_hand_edge_onto_smaller_paper()
    {
        // A2 landscape, which is what a project using a small title block measures.
        var a2 = SheetLayoutTemplate.Default.WithMeasuredPaper(594, 420);

        var strip = Assert.Single(a2.ReservedRegions);
        Assert.Equal(SheetLayoutTemplate.DefaultTitleBlockStripMm, strip.WidthMm);
        Assert.Equal(594, strip.RightMm);
        Assert.Equal(420, strip.HeightMm);
    }

    [Fact]
    public void Content_is_laid_out_clear_of_the_strip_that_came_along()
    {
        // The whole point of doing the two steps as one: WithPaper alone would leave no reserved
        // region and the content region would run under the title block.
        var a0 = SheetLayoutTemplate.Default.WithMeasuredPaper(A0WidthMm, A0HeightMm);

        var strip = a0.ReservedRegions.Single();
        Assert.False(a0.ContentRegion.Overlaps(strip), "排版區不得壓到圖框保留區");
        Assert.True(
            a0.ContentRegion.RightMm <= strip.LeftMm + 0.001,
            "排版區的右緣應該停在保留區左緣");

        var layout = SheetLayout.Arrange(
            a0,
            new[]
            {
                new SheetSlotRequest("plan", SheetSlotKind.ReviewPlan, "檢討平面圖"),
                new SheetSlotRequest("legend.summary", SheetSlotKind.Legend, "圖例")
            });

        Assert.True(layout.CanBePlaced);
        Assert.All(layout.Slots, slot => Assert.False(slot.Region.Overlaps(strip), slot.ToString()));
    }

    [Fact]
    public void A_strip_along_the_bottom_edge_still_hugs_the_bottom_and_still_spans_the_width()
    {
        // A title block along the bottom edge: spans X, touches the start of Y.
        var template = SheetLayoutTemplate.Default
            .WithReserved(new[] { new SheetRegion(0, 0, SheetLayoutTemplate.A1WidthMm, 60) });

        var moved = template.WithMeasuredPaper(A0WidthMm, A0HeightMm).ReservedRegions.Single();

        Assert.Equal(0, moved.LeftMm);
        Assert.Equal(A0WidthMm, moved.WidthMm);
        Assert.Equal(0, moved.BottomMm);
        Assert.Equal(60, moved.HeightMm);
    }

    [Fact]
    public void A_region_touching_neither_edge_of_an_axis_is_left_where_somebody_put_it()
    {
        // Nothing says this is a title block, so moving it would put it somewhere nobody chose.
        var template = SheetLayoutTemplate.Default.WithReserved(new[] { new SheetRegion(300, 200, 80, 60) });

        var kept = template.WithMeasuredPaper(A0WidthMm, A0HeightMm).ReservedRegions.Single();

        Assert.Equal(300, kept.LeftMm);
        Assert.Equal(200, kept.BottomMm);
        Assert.Equal(80, kept.WidthMm);
        Assert.Equal(60, kept.HeightMm);
    }

    [Fact]
    public void A_region_spanning_an_axis_goes_on_spanning_it()
    {
        var template = SheetLayoutTemplate.Default.WithReserved(new[]
        {
            new SheetRegion(0, 0, SheetLayoutTemplate.A1WidthMm, SheetLayoutTemplate.A1HeightMm)
        });

        var spanning = template.WithMeasuredPaper(A0WidthMm, A0HeightMm).ReservedRegions.Single();

        Assert.Equal(0, spanning.LeftMm);
        Assert.Equal(0, spanning.BottomMm);
        Assert.Equal(A0WidthMm, spanning.WidthMm);
        Assert.Equal(A0HeightMm, spanning.HeightMm);
    }

    [Fact]
    public void A_strip_wider_than_the_paper_it_is_moving_onto_is_kept_inside_the_paper()
    {
        var template = SheetLayoutTemplate.Default;

        var narrow = template.WithMeasuredPaper(100, 80).ReservedRegions.Single();

        Assert.Equal(0, narrow.LeftMm);
        Assert.Equal(100, narrow.WidthMm);
        Assert.True(template.Paper.WidthMm > narrow.WidthMm, "這張紙比原本的窄，條帶只能縮到紙寬");
    }

    [Fact]
    public void A_template_with_nothing_reserved_is_simply_put_on_the_new_paper()
    {
        var plain = new SheetLayoutTemplate(SheetLayoutTemplate.A1WidthMm, SheetLayoutTemplate.A1HeightMm);
        Assert.Empty(plain.ReservedRegions);

        var measured = plain.WithMeasuredPaper(A0WidthMm, A0HeightMm);
        var viaWithPaper = plain.WithPaper(A0WidthMm, A0HeightMm);

        Assert.Empty(measured.ReservedRegions);
        Assert.Equal(viaWithPaper.PaperWidthMm, measured.PaperWidthMm);
        Assert.Equal(viaWithPaper.PaperHeightMm, measured.PaperHeightMm);
        Assert.Equal(viaWithPaper.ContentRegion, measured.ContentRegion);
    }

    [Fact]
    public void The_rest_of_the_settings_are_carried_across_unchanged()
    {
        var template = new SheetLayoutTemplate(
            SheetLayoutTemplate.A1WidthMm,
            SheetLayoutTemplate.A1HeightMm,
            marginMm: 15,
            gapMm: 12,
            planWidthFraction: 0.7,
            reservedRegions: new[] { SheetLayoutTemplate.RightEdgeStrip(SheetLayoutTemplate.A1WidthMm, SheetLayoutTemplate.A1HeightMm, 200) },
            minSlotWidthMm: 50,
            minSlotHeightMm: 30);

        var moved = template.WithMeasuredPaper(A0WidthMm, A0HeightMm);

        Assert.Equal(15, moved.MarginMm);
        Assert.Equal(12, moved.GapMm);
        Assert.Equal(0.7, moved.PlanWidthFraction);
        Assert.Equal(50, moved.MinSlotWidthMm);
        Assert.Equal(30, moved.MinSlotHeightMm);
        Assert.Equal(SheetLayoutTemplate.CurrentSchemaVersion, moved.SchemaVersion);
        Assert.Equal(200, moved.ReservedRegions.Single().WidthMm);
    }

    [Fact]
    public void Measuring_new_paper_leaves_the_template_it_came_from_alone()
    {
        var a1 = SheetLayoutTemplate.Default;

        a1.WithMeasuredPaper(A0WidthMm, A0HeightMm);

        Assert.Equal(SheetLayoutTemplate.A1WidthMm, a1.PaperWidthMm);
        Assert.Equal(SheetLayoutTemplate.A1WidthMm, a1.ReservedRegions.Single().RightMm);
    }

    /// <summary>
    /// The number the legend is sized against has to be the one the layout actually splits the
    /// content region by, or the legend is sized for a column it is never given
    /// (ARCHITECTURE §6.2.12).
    /// </summary>
    [Fact]
    public void The_side_column_width_is_the_one_the_layout_lays_out_with()
    {
        var template = SheetLayoutTemplate.Default;

        var layout = SheetLayout.Arrange(template, new[]
        {
            new SheetSlotRequest("plan", SheetSlotKind.ReviewPlan),
            new SheetSlotRequest("legend", SheetSlotKind.Legend, "圖例", 40, 40)
        });

        Assert.Equal(template.SideColumnWidthMm, layout.Slot("legend")!.Region.WidthMm, 6);
        Assert.True(template.SideColumnWidthMm < template.ContentRegion.WidthMm);
    }

    // ---- 使用者自己填的紙張 (C-27) -------------------------------------------------------------
    //
    // The paper a user types into the panel's 紙張寬度／紙張高度 fields, or passes as paperWidthMm／
    // paperHeightMm. It is the paper the layout falls back to when the project's title block has no
    // readable 圖紙寬度／圖紙高度 — which is this project's normal case, not an exception — so it has to
    // reach the layout the same way a measured one does.

    [Fact]
    public void Paper_a_user_asks_for_brings_the_title_block_strip_along()
    {
        // The whole reason WithPaper is not called directly: on A3 the strip still has to hug the
        // right-hand edge, or the content is laid out over the title block.
        var a3 = SheetLayoutTemplate.Default.WithChosenPaper(420, 297);

        Assert.Equal(420, a3.PaperWidthMm);
        Assert.Equal(297, a3.PaperHeightMm);

        var strip = Assert.Single(a3.ReservedRegions);
        Assert.Equal(SheetLayoutTemplate.DefaultTitleBlockStripMm, strip.WidthMm);
        Assert.Equal(420, strip.RightMm);
        Assert.Equal(297, strip.HeightMm);

        // And the content region is the A3 one, not A1's: this is what C-28 was about — a plan slot
        // 574 mm tall on paper only 297 mm tall, reported as fitting.
        Assert.True(a3.ContentRegion.HeightMm < 297);
        Assert.True(a3.ContentRegion.HeightMm > 0);
    }

    [Fact]
    public void Asking_for_the_paper_it_is_already_on_changes_nothing()
    {
        var a1 = SheetLayoutTemplate.Default;

        Assert.Same(a1, a1.WithChosenPaper(SheetLayoutTemplate.A1WidthMm, SheetLayoutTemplate.A1HeightMm));
    }

    [Theory]
    [InlineData(49.9, 297)]
    [InlineData(420, 49.9)]
    [InlineData(2000.1, 297)]
    [InlineData(420, 2000.1)]
    [InlineData(0, 297)]
    [InlineData(-420, 297)]
    [InlineData(double.NaN, 297)]
    [InlineData(420, double.NaN)]
    public void A_paper_size_outside_the_range_it_declares_is_refused(double widthMm, double heightMm)
    {
        Assert.Throws<ArgumentOutOfRangeException>(
            () => SheetLayoutTemplate.Default.WithChosenPaper(widthMm, heightMm));
    }

    [Fact]
    public void The_paper_range_it_declares_is_the_range_it_accepts()
    {
        // The panel's field and the MCP schema both state these two numbers. A bound that is
        // declared and not honoured is worse than no bound: the user is told 50 and refused at 50.
        var smallest = SheetLayoutTemplate.Default.WithChosenPaper(
            SheetLayoutTemplate.MinPaperMm, SheetLayoutTemplate.MinPaperMm);
        var largest = SheetLayoutTemplate.Default.WithChosenPaper(
            SheetLayoutTemplate.MaxPaperMm, SheetLayoutTemplate.MaxPaperMm);

        Assert.Equal(SheetLayoutTemplate.MinPaperMm, smallest.PaperWidthMm);
        Assert.Equal(SheetLayoutTemplate.MaxPaperMm, largest.PaperHeightMm);
    }

    [Fact]
    public void The_rest_of_the_settings_survive_a_paper_a_user_asked_for()
    {
        var template = new SheetLayoutTemplate(
            SheetLayoutTemplate.A1WidthMm,
            SheetLayoutTemplate.A1HeightMm,
            marginMm: 15,
            gapMm: 12,
            planWidthFraction: 0.7,
            reservedRegions: new[] { SheetLayoutTemplate.RightEdgeStrip(SheetLayoutTemplate.A1WidthMm, SheetLayoutTemplate.A1HeightMm, 200) },
            minSlotWidthMm: 50,
            minSlotHeightMm: 30);

        var chosen = template.WithChosenPaper(A0WidthMm, A0HeightMm);

        Assert.Equal(15, chosen.MarginMm);
        Assert.Equal(12, chosen.GapMm);
        Assert.Equal(0.7, chosen.PlanWidthFraction);
        Assert.Equal(50, chosen.MinSlotWidthMm);
        Assert.Equal(30, chosen.MinSlotHeightMm);
        Assert.Equal(200, chosen.ReservedRegions.Single().WidthMm);
    }
}
