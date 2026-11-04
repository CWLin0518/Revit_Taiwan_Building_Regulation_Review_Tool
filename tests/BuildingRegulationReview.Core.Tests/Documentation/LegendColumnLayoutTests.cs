using System;
using System.Collections.Generic;
using System.Linq;
using BuildingRegulationReview.Application.Documentation;
using BuildingRegulationReview.Domain.Regions;
using Xunit;
using ReviewTableSection = BuildingRegulationReview.Application.Documentation.ReviewTableSection;

namespace BuildingRegulationReview.Core.Tests.Documentation;

/// <summary>
/// 版面: the 防火區劃檢討表 printed in two columns — 一、二節 down the left and 三～七節 with the legend
/// blocks down the right — or in one, as <c>DocumentationSettings.ReviewTableColumns</c> says
/// (<c>rules/compartment-review-table.md</c> §6).
/// </summary>
public class LegendColumnLayoutTests
{
    private const double TextHeightMm = 2.5;

    /// <summary>The column an A1 title block leaves beside the plan, which is what the default is.</summary>
    private static readonly double SideColumnWidthMm = DocumentationSettings.Default.LegendWidthLimitMm;

    private static ReviewLegendModel Legend() => new ReviewLegendModel(new[]
    {
        new LegendBlock(LegendBlockKind.ColorKey, new[]
        {
            new LegendRow("未符合", "紅色", new ZoneColor(220, 38, 38))
        })
    });

    /// <summary>
    /// The placed lines grouped into the columns they were laid out in. Every line of one column
    /// starts at the same left edge, which is what makes a column a column.
    /// </summary>
    private static List<List<LegendLinePlacement>> Columns(LegendDrawing drawing) => drawing.Lines
        .GroupBy(line => Math.Round(line.TextRegion.LeftMm, 6))
        .OrderBy(group => group.Key)
        .Select(group => group.ToList())
        .ToList();

    private static string Heading(ReviewTableSectionKind kind) =>
        ReviewTableSections.Definition(kind).HeadingText;

    [Fact]
    public void TheTwoColumnTableIsTheSubmittedFormsOwnSplit()
    {
        var drawing = Legend().Draw(TextHeightMm, columns: ReviewLegendModel.TwoColumns);

        var columns = Columns(drawing);
        Assert.Equal(2, columns.Count);

        var left = columns[0].Where(line => line.IsTitle).Select(line => line.Text);
        var right = columns[1].Where(line => line.IsTitle).Select(line => line.Text);

        // 左欄一、二節，右欄三～七節 (table spec §6). The three legend blocks read after 七節, so they
        // follow it in the right-hand column.
        Assert.Equal(
            ReviewLegendModel.TwoColumnLeftSections.Select(Heading),
            left);
        Assert.Equal(
            ReviewTableSections.All
                .Where(definition => !ReviewLegendModel.TwoColumnLeftSections.Contains(definition.Kind))
                .Select(definition => definition.HeadingText)
                .Concat(new[]
                {
                    LegendBlockKindText.Title(LegendBlockKind.FireResistanceByType),
                    LegendBlockKindText.Title(LegendBlockKind.ColorKey),
                    LegendBlockKindText.Title(LegendBlockKind.RunStamp)
                }),
            right);
    }

    [Fact]
    public void TheLeftHandColumnIsTheLeadingSectionsSoTheSplitStaysAPrefix()
    {
        // The split is read off the sections in the order they are printed, so it has to be the
        // first of them: a 雙欄 layout whose left column were 一、三節 would print the table out of
        // order while every column assertion still passed.
        Assert.Equal(
            ReviewLegendModel.TwoColumnLeftSections,
            ReviewTableSections.All
                .Take(ReviewLegendModel.TwoColumnLeftSections.Count)
                .Select(definition => definition.Kind));
    }

    [Fact]
    public void ReadingTheColumnsLeftToRightGivesExactlyTheSingleColumnTable()
    {
        var legend = Legend();

        var single = legend.Draw(TextHeightMm, columns: ReviewLegendModel.SingleColumn);
        var two = legend.Draw(TextHeightMm, columns: ReviewLegendModel.TwoColumns);

        // Same words in the same order, so LegendContent — which knows nothing about columns — still
        // describes what was drawn, and a re-run of a sheet laid out either way comes out 不變.
        Assert.Equal(single.Lines.Select(line => line.Text), two.Lines.Select(line => line.Text));
        Assert.True(two.Content.SameAs(LegendContent.From(legend)), two.Content.ToString());
        Assert.True(two.Content.SameAs(single.Content));
    }

    [Fact]
    public void TwoColumnsAreWiderAndShorterThanOne()
    {
        var legend = Legend();

        var single = legend.Draw(TextHeightMm, columns: ReviewLegendModel.SingleColumn);
        var two = legend.Draw(TextHeightMm, columns: ReviewLegendModel.TwoColumns);

        Assert.True(two.WidthMm > single.WidthMm, $"{two.WidthMm} vs {single.WidthMm}");
        Assert.True(two.HeightMm < single.HeightMm, $"{two.HeightMm} vs {single.HeightMm}");
    }

    [Fact]
    public void ASingleColumnTableHasOneColumnAndNoColumnGap()
    {
        var drawing = Legend().Draw(TextHeightMm, columns: ReviewLegendModel.SingleColumn);

        Assert.Single(Columns(drawing));
    }

    [Theory]
    [InlineData(ReviewLegendModel.SingleColumn)]
    [InlineData(ReviewLegendModel.TwoColumns)]
    public void TheWholeTableStaysInsideTheWidthItWasGiven(int columns)
    {
        var drawing = Legend().Draw(TextHeightMm, SideColumnWidthMm, columns: columns);

        // The limit is on the whole legend, not on one column: a two-column table drawn to one
        // column's width would be twice the paper the layout reserved for it.
        Assert.True(
            drawing.WidthMm <= SideColumnWidthMm + 1e-9,
            $"{columns} 欄的檢討表寬 {drawing.WidthMm:0.##} mm，超過 {SideColumnWidthMm:0.##} mm");
    }

    [Theory]
    [InlineData(ReviewLegendModel.SingleColumn)]
    [InlineData(ReviewLegendModel.TwoColumns)]
    public void EveryLineStaysInsideTheLegendsOwnRectangle(int columns)
    {
        var drawing = Legend().Draw(TextHeightMm, SideColumnWidthMm, columns: columns);

        foreach (var line in drawing.Lines)
        {
            Assert.True(line.TextRegion.LeftMm >= 0, line.Text);
            Assert.True(line.TextRegion.RightMm <= drawing.WidthMm + 1e-9, line.Text);
            Assert.True(line.TextRegion.BottomMm >= 0, line.Text);
            Assert.True(line.TextRegion.TopMm <= drawing.HeightMm + 1e-9, line.Text);
        }
    }

    [Fact]
    public void EachColumnStacksDownwardsAndTheColumnsNeverCoverEachOther()
    {
        var drawing = Legend().Draw(TextHeightMm, SideColumnWidthMm, columns: ReviewLegendModel.TwoColumns);

        var columns = Columns(drawing);

        foreach (var column in columns)
        {
            for (var index = 1; index < column.Count; index++)
            {
                Assert.True(
                    column[index].TextRegion.TopMm <= column[index - 1].TextRegion.BottomMm + 1e-9,
                    $"「{column[index].Text}」疊到上一行");
            }
        }

        // Side by side, not on top of each other: the right-hand column starts past the widest line
        // of the left-hand one.
        var leftEdge = columns[0].Max(line => line.TextRegion.RightMm);
        Assert.True(columns[1].All(line => line.TextRegion.LeftMm >= leftEdge - 1e-9));

        // Both columns start at the same top edge, so the table reads as two columns of one table
        // rather than as a second table hanging below the first.
        Assert.Equal(columns[0][0].TextRegion.TopMm, columns[1][0].TextRegion.TopMm, 9);
    }

    [Fact]
    public void ASectionThatNoLongerFitsItsColumnFlowsIntoTheNextOne()
    {
        var legend = Legend();
        var full = legend.Draw(TextHeightMm, columns: ReviewLegendModel.TwoColumns);

        var padding = full.HeightMm - full.Lines[0].TextRegion.TopMm;
        var left = Columns(full)[0];
        var secondHeading = Heading(ReviewTableSectionKind.VerticalShaft);
        var lastOfFirstSection = left.TakeWhile(line => line.Text != secondHeading).Last();

        // Room for 一節 and a millimetre more — not for 二節 under it.
        var budget = (padding * 2)
                     + (full.Lines[0].TextRegion.TopMm - lastOfFirstSection.TextRegion.BottomMm)
                     + 1;

        var flowed = legend.Draw(
            TextHeightMm,
            columns: ReviewLegendModel.TwoColumns,
            maxColumnHeightMm: budget);

        var columns = Columns(flowed);

        // 一欄放不下時往下一欄流 (table spec §6): 二節 moves whole, and in front of 三節 — the table is
        // still read in its own order.
        Assert.Equal(new[] { Heading(ReviewTableSectionKind.CompartmentArea) },
            columns[0].Where(line => line.IsTitle).Select(line => line.Text));
        Assert.Equal(secondHeading, columns[1].First(line => line.IsTitle).Text);
        Assert.Equal(full.Lines.Select(line => line.Text), flowed.Lines.Select(line => line.Text));
    }

    [Fact]
    public void TheLastColumnTakesWhatIsLeftHoweverTallThatMakesIt()
    {
        var legend = Legend();
        var full = legend.Draw(TextHeightMm, columns: ReviewLegendModel.TwoColumns);
        var padding = full.HeightMm - full.Lines[0].TextRegion.TopMm;

        // A budget that holds almost nothing. 兩欄都放不下時…整趟不留，不縮字、不截斷條文: the table
        // comes out taller than the paper and says so through its slot, and every word is still on it.
        var flowed = legend.Draw(
            TextHeightMm,
            columns: ReviewLegendModel.TwoColumns,
            maxColumnHeightMm: (padding * 2) + 1);

        Assert.True(flowed.HeightMm > (padding * 2) + 1);
        Assert.Equal(full.Lines.Select(line => line.Text), flowed.Lines.Select(line => line.Text));
        Assert.DoesNotContain(
            LegendTextMetrics.Continuation,
            string.Concat(flowed.Lines.Select(line => line.Text)));

        // The first column still keeps a section: a limit shorter than one section would otherwise
        // leave an empty gutter and flow the whole table into the second column.
        var columns = Columns(flowed);
        Assert.Equal(2, columns.Count);
        Assert.Equal(Heading(ReviewTableSectionKind.CompartmentArea), columns[0][0].Text);
    }

    [Fact]
    public void AColumnCountTheFormDoesNotHaveIsRefused()
    {
        var legend = Legend();

        Assert.Throws<ArgumentOutOfRangeException>(() => legend.Draw(TextHeightMm, columns: 0));
        Assert.Throws<ArgumentOutOfRangeException>(
            () => legend.Draw(TextHeightMm, columns: ReviewLegendModel.TwoColumns + 1));
    }

    [Fact]
    public void AColumnHeightThatIsNotAHeightIsRefused()
    {
        var legend = Legend();

        Assert.Throws<ArgumentOutOfRangeException>(() => legend.Draw(TextHeightMm, maxColumnHeightMm: 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => legend.Draw(TextHeightMm, maxColumnHeightMm: -5));
        Assert.Throws<ArgumentOutOfRangeException>(() => legend.Draw(TextHeightMm, maxColumnHeightMm: double.NaN));
        Assert.Throws<ArgumentOutOfRangeException>(
            () => legend.Draw(TextHeightMm, maxColumnHeightMm: double.PositiveInfinity));
    }

    [Fact]
    public void TheSettingsDecideTheColumnsAndTheSlotIsSizedForTheSameTable()
    {
        var settings = DocumentationSettings.Default;
        var legend = Legend();

        var fromSettings = legend.Draw(settings);
        var byHand = legend.Draw(
            settings.TextHeightMm,
            settings.LegendWidthLimitMm,
            settings.MaxRowLines,
            settings.ReviewTableColumns,
            settings.LegendHeightLimitMm);

        // 欄數是設定，不是兩段程式 (table spec §6): the settings overload is the production path, and
        // the slot the layout reserves is sized from the very same drawing.
        Assert.Equal(DocumentationSettings.DefaultReviewTableColumns, settings.ReviewTableColumns);
        Assert.Equal(byHand.WidthMm, fromSettings.WidthMm, 9);
        Assert.Equal(byHand.HeightMm, fromSettings.HeightMm, 9);
        Assert.Equal(2, Columns(fromSettings).Count);

        var slot = legend.SlotRequest("legend", settings);
        Assert.Equal(fromSettings.WidthMm, slot.MinWidthMm, 9);
        Assert.Equal(fromSettings.HeightMm, slot.MinHeightMm, 9);
    }

    [Fact]
    public void OneColumnInTheSettingsPrintsOneColumn()
    {
        var settings = DocumentationSettings.Default.WithReviewTableColumns(ReviewLegendModel.SingleColumn);

        Assert.Single(Columns(Legend().Draw(settings)));
    }

    [Fact]
    public void ASymbolsFillPatternReachesThePlacementWithASampleToDrawItIn()
    {
        const ReviewTableSectionKind kind = ReviewTableSectionKind.VerticalShaft;
        var symbol = ReviewTableSections.Definition(kind).Symbol.WithFillPattern("斜線網 45 度");

        var legend = new ReviewLegendModel(
            new[] { new ReviewTableSection(kind, ReviewTableApplicability.Applicable(), null, symbol) },
            null);

        var drawing = legend.Draw(TextHeightMm);
        var sample = drawing.Lines.Single(line => line.Text == symbol.Text);

        // The sample stops being 「a solid bar」 by construction: which pattern it is travels to the
        // adapter, so the sample on the table and the hatch on the plan cannot be two different
        // patterns (table spec §4).
        Assert.Equal("斜線網 45 度", sample.FillPatternName);
        Assert.True(sample.Swatch.HasValue);
        Assert.Null(sample.Color);
        Assert.True(sample.Swatch!.Value.RightMm <= sample.TextRegion.LeftMm + 1e-9);

        // A legend nobody handed a section to draws the same samples: the 圖式 are the definitions',
        // not the run's, so the column is reserved either way.
        var plain = new ReviewLegendModel(null, null).Draw(TextHeightMm);
        Assert.Equal(plain.Lines[0].TextRegion.LeftMm, drawing.Lines[0].TextRegion.LeftMm, 9);
    }

    [Fact]
    public void EverySymbolButTheSeventhSectionsIsDrawnWithASample()
    {
        var drawing = new ReviewLegendModel(null, null).Draw(TextHeightMm);

        var symbols = drawing.Lines
            .Where(line => line.Text.StartsWith(ReviewTableSymbol.Label, StringComparison.Ordinal))
            .ToList();

        Assert.Equal(ReviewTableSections.Count, symbols.Count);

        // Six sections name a 圖式 and are drawn with a sample of it, keyed by the symbol's own name
        // because the tool owns the styles (table spec §8 Q-5, decided 2026-11-04).
        foreach (var definition in ReviewTableSections.All.Where(d => !d.Symbol.IsNone))
        {
            var sample = symbols.Single(line => line.Text == definition.Symbol.Text);
            Assert.Equal(definition.Symbol.Name, sample.FillPatternName);
            Assert.True(sample.Swatch.HasValue, definition.Symbol.Text);
            Assert.Null(sample.Color);
        }

        // The seventh has no counterpart on the plan: 「無圖式」 is printed and nothing is drawn
        // beside it, which is not the same as a sample nobody can read (table spec §4).
        var none = symbols.Single(line => line.Text == ReviewTableSymbol.None.Text);
        Assert.Null(none.FillPatternName);
        Assert.False(none.Swatch.HasValue);
    }

    [Fact]
    public void AnEmptyColumnIsNeverLaidOut()
    {
        // Why Distribute's drop of empty columns cannot fire, stated as the premise it rests on
        // rather than left as a comment about an impossible case: a model carries all seven sections
        // and all three blocks however little was handed in, and the left column of the 雙欄 layout
        // is a non-empty prefix of them, so neither column can come out empty. A change that let a
        // model hold fewer units than it has columns would break here first.
        Assert.True(
            ReviewTableSections.Count + Enum.GetValues(typeof(LegendBlockKind)).Length
                > ReviewLegendModel.TwoColumns,
            "一個圖例帶的節與區塊必須多於欄數，否則會排出空欄。");
        Assert.NotEmpty(ReviewLegendModel.TwoColumnLeftSections);

        // Both the emptiest model there is and a height limit tight enough to push everything it can
        // rightwards still fill every column they draw.
        foreach (var columnLimit in new double?[] { null, SideColumnWidthMm, 1d })
        {
            var drawing = new ReviewLegendModel(null, null).Draw(
                TextHeightMm,
                maxWidthMm: SideColumnWidthMm,
                maxRowLines: 0,
                columns: ReviewLegendModel.TwoColumns,
                maxColumnHeightMm: columnLimit);

            Assert.Equal(2, Columns(drawing).Count);
            Assert.All(Columns(drawing), column => Assert.NotEmpty(column));
        }
    }
}
