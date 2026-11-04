using System;
using System.Linq;
using BuildingRegulationReview.Application.Documentation;
using BuildingRegulationReview.Domain.Regions;
using Xunit;

namespace BuildingRegulationReview.Core.Tests.Documentation;

/// <summary>
/// <see cref="ReviewLegendModel.Draw"/>: the one calculation behind both the paper the layout
/// reserves for the legend and the geometry the adapter draws (spec 12.2, 12.3).
/// </summary>
public class LegendDrawingTests
{
    private const double TextHeightMm = 2.5;

    private static readonly ZoneColor Red = new ZoneColor(220, 38, 38);
    private static readonly ZoneColor Blue = new ZoneColor(37, 99, 235);

    private static ReviewLegendModel Legend(params LegendBlock[] blocks) => new ReviewLegendModel(blocks);

    /// <summary>
    /// One block's placed lines — everything after its title up to the next one. All four blocks are
    /// always drawn, so a test about one of them has to say which.
    /// </summary>
    private static LegendLinePlacement[] LinesOf(LegendDrawing drawing, LegendBlockKind kind) => drawing.Lines
        .SkipWhile(line => !(line.IsTitle && line.Text == LegendBlockKindText.Title(kind)))
        .Skip(1)
        .TakeWhile(line => !line.IsTitle)
        .ToArray();

    private static ReviewLegendModel Typical() => Legend(
        new LegendBlock(LegendBlockKind.FireResistanceByType, new[]
        {
            new LegendRow("甲區", "1,480.00 ㎡ ≦ 1,500.00 ㎡"),
            new LegendRow("乙區", "1,620.00 ㎡ > 1,500.00 ㎡")
        }),
        new LegendBlock(LegendBlockKind.ColorKey, new[]
        {
            new LegendRow("未符合", "紅色", Red),
            new LegendRow("區劃底色", "#2563EB", Blue)
        }));

    [Fact]
    public void TheSlotTheLayoutReservesIsTheDrawingsOwnSize()
    {
        var legend = Typical();

        var drawing = legend.Draw(TextHeightMm);
        var slot = legend.SlotRequest("legend", TextHeightMm);

        // The reason this calculation exists in one place: a slot sized by one formula and filled by
        // another overflows its viewport, and nothing reports it because the layout checked the
        // number it invented rather than the drawing.
        Assert.Equal(drawing.WidthMm, slot.MinWidthMm);
        Assert.Equal(drawing.HeightMm, slot.MinHeightMm);
    }

    [Fact]
    public void WhatIsDrawnIsExactlyWhatTheUpdatePlanComparesAgainst()
    {
        var legend = Typical();

        var drawn = legend.Draw(TextHeightMm).Content;

        // LegendUpdatePlan.Build compares LegendContent.From(legend) against what the adapter read
        // back. If the drawing said anything else, a re-run could never come out 不變.
        Assert.True(drawn.SameAs(LegendContent.From(legend)), drawn.ToString());
    }

    [Fact]
    public void EveryBlockPrintsItsTitleAndAnEmptyBlockPrintsItsNotice()
    {
        var drawing = Legend().Draw(TextHeightMm);

        // The seven sections of the 檢討表 are printed first; the blocks follow them.
        var blocks = drawing.Lines
            .SkipWhile(line => line.Text != LegendBlockKindText.Title(LegendBlockKind.FireResistanceByType))
            .ToList();

        Assert.Equal(
            new[]
            {
                "構件類型與防火時效對照",
                "本工作包沒有構件防火時效檢討結果。",
                "圖面顏色與狀態說明",
                "本圖沒有以顏色標示的項目。",
                "檢討依據與執行紀錄",
                "沒有檢討紀錄。"
            },
            blocks.Select(line => line.Text));

        Assert.Equal(
            new[] { true, false, true, false, true, false },
            blocks.Select(line => line.IsTitle));
    }

    [Fact]
    public void TheSevenSectionsAreDrawnBeforeTheBlocksEachUnderItsOwnHeading()
    {
        var drawing = Legend().Draw(TextHeightMm);

        var headings = drawing.Lines.Where(line => line.IsTitle).Select(line => line.Text).ToList();

        // 一、面積區劃［…］ … 七、免設排煙設備規定［…］, then the three block titles. A section that
        // slipped below a block, or a heading drawn as a body line, would leave the statute reading
        // as part of whatever came before it.
        Assert.Equal(
            ReviewTableSections.All.Select(definition => definition.HeadingText)
                .Concat(new[]
                {
                    LegendBlockKindText.Title(LegendBlockKind.FireResistanceByType),
                    LegendBlockKindText.Title(LegendBlockKind.ColorKey),
                    LegendBlockKindText.Title(LegendBlockKind.RunStamp)
                }),
            headings);
    }

    [Fact]
    public void AStatuteIsWrappedAsFarAsItNeedsAndNeverShortened()
    {
        // 「不縮字、不截斷條文」 (table spec §6): MaxRowLines caps a conclusion, never the statute.
        var drawing = Legend().Draw(TextHeightMm, maxWidthMm: 120, maxRowLines: 1);

        var statute = ReviewTableSections.Definition(ReviewTableSectionKind.CompartmentArea).Clauses[0];
        var printed = string.Concat(drawing.Lines.Select(line => line.Text));

        Assert.DoesNotContain(LegendTextMetrics.Continuation, printed);
        Assert.Contains(statute.Text, printed);
    }

    [Fact]
    public void LinesAreStackedDownwardsAndNeverOverlap()
    {
        var drawing = Typical().Draw(TextHeightMm);

        var regions = drawing.Lines.Select(line => line.TextRegion).ToList();
        for (var index = 1; index < regions.Count; index++)
        {
            // Reading order is top to bottom, so each line's top is at or below the one before's
            // bottom — the gap between blocks is the only slack.
            Assert.True(
                regions[index].TopMm <= regions[index - 1].BottomMm + 1e-9,
                $"第 {index} 行（{drawing.Lines[index].Text}）疊到上一行");
        }
    }

    [Fact]
    public void EveryLineStaysInsideTheLegendsOwnRectangle()
    {
        var drawing = Typical().Draw(TextHeightMm);

        foreach (var line in drawing.Lines)
        {
            Assert.True(line.TextRegion.LeftMm >= 0);
            Assert.True(line.TextRegion.RightMm <= drawing.WidthMm + 1e-9, line.Text);
            Assert.True(line.TextRegion.BottomMm >= 0, line.Text);
            Assert.True(line.TextRegion.TopMm <= drawing.HeightMm + 1e-9, line.Text);
        }
    }

    [Fact]
    public void TheHeightIsExactlyTheLinesAndGapsItPlaced()
    {
        var drawing = Typical().Draw(TextHeightMm);

        // The height is worked out by a formula and the lines are placed by a loop; if the two ever
        // disagree about how many gaps there are, the legend comes out with slack at one end and its
        // content pressed against the other, and every assertion about fitting still passes. Pinning
        // both edges is what makes that disagreement a failing test.
        var padding = drawing.HeightMm - drawing.Lines[0].TextRegion.TopMm;
        Assert.Equal(padding, drawing.Lines[drawing.Lines.Count - 1].TextRegion.BottomMm, 9);
        Assert.True(padding > 0);
    }

    [Fact]
    public void ASwatchSitsLeftOfItsOwnLineAndWithinIt()
    {
        var drawing = Typical().Draw(TextHeightMm);

        var coloured = drawing.Lines.Where(line => line.Color.HasValue).ToList();
        Assert.Equal(new[] { Red, Blue }, coloured.Select(line => line.Color!.Value));

        foreach (var line in coloured)
        {
            var swatch = line.Swatch!.Value;
            Assert.True(swatch.RightMm <= line.TextRegion.LeftMm + 1e-9, line.Text);
            Assert.True(swatch.BottomMm >= line.TextRegion.BottomMm - 1e-9, line.Text);
            Assert.True(swatch.TopMm <= line.TextRegion.TopMm + 1e-9, line.Text);

            // As tall as the text, not as tall as the width it reserves: a square of the reserved
            // width would stand taller than the line and cover its neighbours.
            Assert.Equal(TextHeightMm, swatch.HeightMm, 9);
        }
    }

    [Fact]
    public void ALineWithNeitherAColourNorAStyleHasNoSample()
    {
        var drawing = Typical().Draw(TextHeightMm);

        // A sample is drawn for a colour or for a 圖式 — the six 圖式 carry no colour of their own
        // but are samples all the same (table spec §4, ReviewTableSymbol.StyleKey).
        foreach (var line in drawing.Lines)
            Assert.Equal(line.Color.HasValue || line.FillPatternName is not null, line.Swatch.HasValue);
    }

    [Fact]
    public void TheTablesSymbolsReserveTheSwatchColumnEvenWithNoColouredRow()
    {
        var text = Legend(new LegendBlock(LegendBlockKind.FireResistanceByType, new[] { new LegendRow("甲區", "1,480.00 ㎡") }));
        var coloured = Legend(new LegendBlock(LegendBlockKind.FireResistanceByType, new[] { new LegendRow("甲區", "1,480.00 ㎡", Red) }));

        var withoutColours = text.Draw(TextHeightMm);
        var withColours = coloured.Draw(TextHeightMm);

        // The 檢討表 is always printed and six of its seven sections have a 圖式, so the column is
        // there whether or not a row is coloured — and both drawings reserve the same gutter, which
        // is what stops a colourless run from coming out a different width than a coloured one.
        Assert.Equal(withColours.Lines[0].TextRegion.LeftMm, withoutColours.Lines[0].TextRegion.LeftMm, 9);
        Assert.Contains(withoutColours.Lines, line => line.Swatch.HasValue && !line.Color.HasValue);
    }

    [Fact]
    public void ARowThatPrintsSeveralLinesIsGivenPaperForAllOfThem()
    {
        var oneLine = Legend(new LegendBlock(LegendBlockKind.ColorKey, new[] { new LegendRow("人工覆寫", "甲區改判符合") }));
        var threeLines = Legend(new LegendBlock(LegendBlockKind.ColorKey, new[]
        {
            new LegendRow("人工覆寫", "甲區改判符合\r\n理由：已另設自動撒水設備\n核准文號：北市都建字第1120001號")
        }));

        var narrow = oneLine.Draw(TextHeightMm);
        var tall = threeLines.Draw(TextHeightMm);

        // The reason the rows are broken at their own newlines: an override reason is typed into a
        // multi-line box, and a legend sized for one line would print three and overflow its
        // viewport with nothing to report it.
        Assert.Equal(narrow.Lines.Count + 2, tall.Lines.Count);
        Assert.True(tall.HeightMm > narrow.HeightMm);
        Assert.Equal(
            new[] { "人工覆寫：甲區改判符合", "理由：已另設自動撒水設備", "核准文號：北市都建字第1120001號" },
            LinesOf(tall, LegendBlockKind.ColorKey).Select(line => line.Text));
    }

    [Fact]
    public void AWrappedRowCarriesItsColourOnlyOnItsFirstLine()
    {
        var legend = Legend(new LegendBlock(LegendBlockKind.ColorKey, new[]
        {
            new LegendRow("未符合", "紅色\n（含人工覆寫為未符合者）", Red)
        }));

        var lines = LinesOf(legend.Draw(TextHeightMm), LegendBlockKind.ColorKey);

        // One row, one result, one swatch: repeating it down a wrapped reason would claim two.
        Assert.Equal(new[] { "未符合：紅色", "（含人工覆寫為未符合者）" }, lines.Select(line => line.Text));
        Assert.Equal(Red, lines[0].Color);
        Assert.Null(lines[1].Color);
        Assert.True(legend.Draw(TextHeightMm).Content.SameAs(LegendContent.From(legend)));
    }

    [Fact]
    public void TheTextHeightTheDrawingWasLaidOutAtIsReportedBack()
    {
        // What the adapter sets its text type to; a drawing laid out at one height and printed at
        // another is the overflow this calculation exists to prevent.
        Assert.Equal(1.8, Typical().Draw(1.8).TextHeightMm);
    }

    [Fact]
    public void ABiggerTextHeightNeedsMorePaper()
    {
        var legend = Typical();

        Assert.True(legend.Draw(5.0).WidthMm > legend.Draw(2.0).WidthMm);
        Assert.True(legend.Draw(5.0).HeightMm > legend.Draw(2.0).HeightMm);
    }

    [Fact]
    public void ATextHeightThatIsNotAHeightIsRefused()
    {
        var legend = Typical();

        Assert.Throws<ArgumentOutOfRangeException>(() => legend.Draw(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => legend.Draw(-2.5));
        Assert.Throws<ArgumentOutOfRangeException>(() => legend.Draw(double.NaN));
        Assert.Throws<ArgumentOutOfRangeException>(() => legend.Draw(double.PositiveInfinity));
    }

    [Fact]
    public void TheDrawingsRectangleIsItsOwnSizeAtItsOwnOrigin()
    {
        var drawing = Typical().Draw(TextHeightMm);

        // Every placement is measured from the legend's bottom-left corner, Y up, exactly as every
        // other SheetRegion in this layer — so the adapter converts to feet once and flips nothing.
        Assert.Equal(0, drawing.Region.LeftMm);
        Assert.Equal(0, drawing.Region.BottomMm);
        Assert.Equal(drawing.WidthMm, drawing.Region.WidthMm);
        Assert.Equal(drawing.HeightMm, drawing.Region.HeightMm);
    }
}
