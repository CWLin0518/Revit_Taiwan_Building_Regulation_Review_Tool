using System;
using System.Linq;
using BuildingRegulationReview.Application.Documentation;
using BuildingRegulationReview.Domain.Regions;
using BuildingRegulationReview.Domain.Reviews;
using BuildingRegulationReview.Domain.Rules.Expressions;
using Xunit;

namespace BuildingRegulationReview.Core.Tests.Documentation;

/// <summary>
/// Spec 12.2: the legend says four things — the 區劃 area summary, the Type-to-防火時效 table, what the
/// colours mean, and which rule version at what time produced all of it.
/// </summary>
public class ReviewLegendModelTests
{
    private static ReviewLegendModel Legend(params LegendBlock[] blocks) => new ReviewLegendModel(blocks);

    [Fact]
    public void AllThreeBlocksArePresentInTheOrderTheClauseListsThem()
    {
        var legend = Legend(new LegendBlock(LegendBlockKind.RunStamp, new[] { new LegendRow("規則集版本", "1.3.0") }));

        Assert.Equal(
            new[]
            {
                LegendBlockKind.FireResistanceByType,
                LegendBlockKind.ColorKey,
                LegendBlockKind.RunStamp
            },
            legend.Blocks.Select(block => block.Kind));
    }

    [Fact]
    public void AllSevenSectionsArePresentInPrintingOrderEvenWhenNoneWasHandedIn()
    {
        var legend = Legend();

        // 節次永遠印七節 (table spec §3.3): a section that disappeared would read as a section nobody
        // looked at, and a legend built from blocks alone has to say so rather than show six.
        Assert.Equal(ReviewTableSections.Count, legend.Sections.Count);
        Assert.Equal(
            Enumerable.Range(1, ReviewTableSections.Count),
            legend.Sections.Select(section => section.Ordinal));
        Assert.All(legend.Sections, section => Assert.Equal(
            ReviewTableApplicabilityKind.Undetermined,
            section.Applicability.Kind));
        Assert.All(legend.Sections, section => Assert.Contains(
            ReviewTableSection.NotProducedReason,
            section.Applicability.Text));

        // 不適用／資料不足 的節不印結論行 (table spec §3.1): the statute is printed, the blank is not.
        Assert.All(legend.Sections, section => Assert.DoesNotContain(
            ReviewTableSections.ManualVerdictText,
            string.Join("\n", section.Lines)));
    }

    [Fact]
    public void TheSameSectionCannotBeHandedInTwice()
    {
        var applies = ReviewTableApplicability.Applicable();

        Assert.Throws<ArgumentException>(() => new ReviewLegendModel(
            new[]
            {
                ReviewTableSection.Manual(ReviewTableSectionKind.ElevatorShaft, applies),
                ReviewTableSection.Manual(ReviewTableSectionKind.ElevatorShaft, applies)
            },
            null));
    }

    [Fact]
    public void ABlockWithNothingInItSaysSoRatherThanBeingLeftBlank()
    {
        var legend = Legend();

        var block = legend.Block(LegendBlockKind.FireResistanceByType);

        // A sheet that simply does not mention 構件防火時效 reads as a sheet where it was fine — the
        // one thing spec 18 item 5 says a drawing must never do.
        Assert.True(block.IsEmpty);
        Assert.Equal(new[] { "本工作包沒有構件防火時效檢討結果。" }, block.Lines);
        Assert.True(legend.IsEmpty);
    }

    [Fact]
    public void TheAreaSummaryBlockPrintsTheClause121Line()
    {
        var row = LegendRow.FromSummary(new ReviewSummaryRow(
            "甲區",
            ReviewStatus.Pass,
            "第79條第1項",
            ReviewValue.Quantity(1480, ReviewUnit.SquareMeter),
            ReviewValue.Quantity(1500, ReviewUnit.SquareMeter),
            RuleComparator.LessOrEqual));

        Assert.Equal("甲區", row.Label);
        Assert.Equal("甲區：1,480.00 ㎡ ≦ 1,500.00 ㎡ — 符合（第79條第1項）", row.Text);
        Assert.Equal(ReviewStatus.Pass, row.Status);
    }

    [Fact]
    public void AFailingSummaryKeepsItsReasonInTheLegend()
    {
        var row = LegendRow.FromSummary(new ReviewSummaryRow(
            "乙區",
            ReviewStatus.Fail,
            "第83條",
            ReviewValue.Quantity(600, ReviewUnit.SquareMeter),
            ReviewValue.Quantity(500, ReviewUnit.SquareMeter),
            RuleComparator.LessOrEqual,
            "十一層以上部分區劃面積超出 100.00 ㎡"));

        Assert.Contains("未符合：十一層以上部分區劃面積超出 100.00 ㎡", row.Text);
    }

    [Fact]
    public void AColourRowCarriesItsSwatchSoTheLineTiesToTheDrawing()
    {
        var legend = Legend(new LegendBlock(LegendBlockKind.ColorKey, new[]
        {
            new LegendRow("未符合區劃", "紅色填滿", ZoneColor.FromHex("#FF0000"), ReviewStatus.Fail),
            new LegendRow("甲區", color: ZoneColorPalette.At(0))
        }));

        var block = legend.Block(LegendBlockKind.ColorKey);

        Assert.True(block.HasSwatches);
        Assert.Equal(ZoneColor.FromHex("#FF0000"), block.Rows[0].Color);
        Assert.Equal("甲區", block.Rows[1].Text);
    }

    [Fact]
    public void OneBlockOfEachKindOnly()
    {
        Assert.Throws<ArgumentException>(() => Legend(
            new LegendBlock(LegendBlockKind.ColorKey),
            new LegendBlock(LegendBlockKind.ColorKey)));
    }

    [Fact]
    public void ALegendRowAlwaysHasALabel()
    {
        Assert.Throws<ArgumentException>(() => new LegendRow(" "));
        Assert.Throws<ArgumentException>(() => new LegendRow("甲區", resultId: Guid.Empty));
    }

    [Fact]
    public void TheSlotTheLegendAsksForGrowsWithItsContent()
    {
        var small = Legend(new LegendBlock(LegendBlockKind.FireResistanceByType, new[] { new LegendRow("甲區", "符合") }));

        // Wider than the widest statute the seven sections quote, because with no width limit the
        // statute is what sets the legend's width on every sheet — only a row longer than it can
        // make the width grow at all.
        var wide = string.Concat(Enumerable.Repeat("1,480.00 ㎡ ≦ 1,500.00 ㎡ — 符合（第79條第1項）", 20));
        var big = Legend(new LegendBlock(
            LegendBlockKind.FireResistanceByType,
            Enumerable.Range(1, 20).Select(i => new LegendRow("區劃 " + i, wide))));

        var smallSlot = small.SlotRequest("legend", 2.5);
        var bigSlot = big.SlotRequest("legend", 2.5);

        Assert.True(bigSlot.MinHeightMm > smallSlot.MinHeightMm);
        Assert.True(bigSlot.MinWidthMm > smallSlot.MinWidthMm);
        Assert.Equal(SheetSlotKind.Legend, bigSlot.Kind);
        Assert.Equal("legend", bigSlot.Key);
    }

    [Fact]
    public void TallerTextNeedsMorePaper()
    {
        var legend = Legend(new LegendBlock(LegendBlockKind.FireResistanceByType, new[] { new LegendRow("甲區", "符合") }));

        var small = legend.SlotRequest("legend", 2.0);
        var large = legend.SlotRequest("legend", 5.0);

        Assert.True(large.MinHeightMm > small.MinHeightMm);
        Assert.True(large.MinWidthMm > small.MinWidthMm);
    }

    [Fact]
    public void AnEmptyLegendStillAsksForEnoughPaperToPrintItsNotices()
    {
        var slot = Legend().SlotRequest("legend", 2.5);

        // One title and one notice per block, and the seven sections' statutes above them — never
        // nothing.
        Assert.True(slot.MinHeightMm > 6 * 2.5);
        Assert.True(slot.MinWidthMm > 0);
    }

    [Fact]
    public void TheSlotAsksForTheSameColourColumnWithOrWithoutColouredRows()
    {
        var withSwatch = Legend(new LegendBlock(
            LegendBlockKind.ColorKey,
            new[] { new LegendRow("未符合區劃", "紅色填滿", ZoneColor.FromHex("#FF0000")) }));
        var withoutSwatch = Legend(new LegendBlock(
            LegendBlockKind.ColorKey,
            new[] { new LegendRow("未符合區劃", "紅色填滿") }));

        // The 檢討表's six 圖式 are samples in their own right (table spec §4), so the column the
        // slot asks for does not come and go with the rows' colours. The slot still has to match the
        // drawing exactly — that is what TheSlotTheLayoutReservesIsTheDrawingsOwnSize pins down.
        Assert.Equal(
            withSwatch.SlotRequest("legend", 2.5).MinWidthMm,
            withoutSwatch.SlotRequest("legend", 2.5).MinWidthMm,
            9);
        Assert.Equal(withSwatch.Draw(2.5).WidthMm, withSwatch.SlotRequest("legend", 2.5).MinWidthMm, 9);
    }

    [Fact]
    public void ATextHeightThatIsNotAHeightIsRefused()
    {
        var legend = Legend();

        Assert.Throws<ArgumentOutOfRangeException>(() => legend.SlotRequest("legend", 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => legend.SlotRequest("legend", -2.5));
    }

    [Fact]
    public void TheLegendCanBeArrangedOnASheetWithThePlan()
    {
        var legend = Legend(new LegendBlock(
            LegendBlockKind.FireResistanceByType,
            Enumerable.Range(1, 6).Select(i => new LegendRow("區劃 " + i, "1,480.00 ㎡ ≦ 1,500.00 ㎡ — 符合（第79條）"))));
        var settings = DocumentationSettings.Default;

        var layout = SheetLayout.Arrange(settings.Layout, new[]
        {
            new SheetSlotRequest("plan", SheetSlotKind.ReviewPlan),
            legend.SlotRequest("legend", settings.TextHeightMm)
        });

        // The whole point of estimating the size here: a legend of this shape fits an A1 sheet, and
        // the layout can say so before a single view has been created (spec 12.3).
        Assert.True(layout.CanBePlaced, layout.Summary);
        Assert.Empty(layout.Issues);
    }

    // ---- 行寬與理由長度 (ARCHITECTURE §6.2.12) --------------------------------------------------

    /// <summary>A legend holding one 第79條之4-shaped reason: one sentence of several hundred 全形 characters.</summary>
    private static ReviewLegendModel WithLongReason() => Legend(new LegendBlock(
        LegendBlockKind.FireResistanceByType,
        new[]
        {
            new LegendRow(
                "甲區",
                string.Concat(Enumerable.Range(0, 50).Select(index => "外牆開口未符合防火時效要求" + (index % 10))))
        }));

    [Fact]
    public void OneVeryLongReasonNoLongerDecidesHowWideTheWholeLegendIs()
    {
        var legend = WithLongReason();

        var unlimited = legend.Draw(2.5);
        var limited = legend.Draw(2.5, maxWidthMm: 200);

        // Before the limit, the widest reason was the width of the sheet's whole legend column —
        // here several times an A1 sheet.
        Assert.True(unlimited.WidthMm > 800, unlimited.ToString());
        Assert.True(limited.WidthMm <= 200, limited.ToString());

        // Taller instead of wider, and nothing left off: the reason is still all there, line by line.
        Assert.True(limited.Lines.Count > unlimited.Lines.Count);
        Assert.Equal(
            string.Concat(unlimited.Lines.Select(line => line.Text)),
            string.Concat(limited.Lines.Select(line => line.Text)));
    }

    [Theory]
    // Width limits the settings allow, against text heights that leave the padding and the swatch
    // column more than the whole width: with swatches the two take 5.8 × textHeight, so 40 mm (the
    // floor on 圖例寬度上限) is already too narrow at any text height from 6.9 mm up.
    [InlineData(40, 10)]
    [InlineData(40, 7)]
    [InlineData(100, 20)]
    public void AWidthLimitTooNarrowToLeaveAnyRoomStillWrapsRatherThanGivingUpOnTheLimit(
        double maxWidthMm, double textHeightMm)
    {
        // A coloured row, because the swatch column is only reserved when something has a colour and
        // it is what takes the width past the limit.
        var legend = Legend(new LegendBlock(
            LegendBlockKind.FireResistanceByType,
            new[]
            {
                new LegendRow(
                    "甲區",
                    string.Concat(Enumerable.Range(0, 50).Select(index => "外牆開口未符合防火時效要求" + (index % 10))),
                    ZoneColor.FromHex("#FF0000"))
            }));

        var unlimited = legend.Draw(textHeightMm);
        var limited = legend.Draw(textHeightMm, maxWidthMm);

        // The floor LegendTextMetrics.MinLineEms sets, not the width that was asked for: a legend
        // this narrow comes out wider than requested and reports itself through its slot. What must
        // not happen is the limit being read as「no limit」and the legend printing one enormous line
        // — the whole reason the width limit exists.
        Assert.True(
            limited.WidthMm < unlimited.WidthMm / 2,
            $"limited={limited.WidthMm} unlimited={unlimited.WidthMm}");
        Assert.True(limited.Lines.Count > unlimited.Lines.Count, limited.ToString());

        // Still nothing left off.
        Assert.Equal(
            string.Concat(unlimited.Lines.Select(line => line.Text)),
            string.Concat(limited.Lines.Select(line => line.Text)));

        // Every line is held to the floor rather than to one or two characters.
        var widest = limited.Lines.Max(line => LegendTextMetrics.EmWidth(line.Text));
        Assert.True(widest >= LegendTextMetrics.MinLineEms / 2, widest.ToString());
    }

    [Fact]
    public void ACappedRowPrintsTheLinesItWasAllowedAndSaysWhereTheRestWent()
    {
        var legend = WithLongReason();

        var drawing = legend.Draw(2.5, maxWidthMm: 200, maxRowLines: 3);

        var summary = drawing.Lines
            .SkipWhile(line => line.Text != LegendBlockKindText.Title(LegendBlockKind.FireResistanceByType))
            .Skip(1)
            .TakeWhile(line => !line.IsTitle)
            .ToList();

        Assert.Equal(3, summary.Count);
        Assert.EndsWith(LegendTextMetrics.Continuation, summary[2].Text, StringComparison.Ordinal);
    }

    [Fact]
    public void ABlockTitleIsNeverCapped()
    {
        var legend = WithLongReason();

        var drawing = legend.Draw(2.5, maxWidthMm: 200, maxRowLines: 1);

        // Every one of the seven sections and the three blocks still names itself, whatever the cap
        // on its rows.
        Assert.Equal(ReviewTableSections.Count + 3, drawing.Lines.Count(line => line.IsTitle));
        Assert.DoesNotContain(
            drawing.Lines.Where(line => line.IsTitle),
            line => line.Text.EndsWith(LegendTextMetrics.Continuation, StringComparison.Ordinal));
    }

    [Fact]
    public void TheSwatchStaysOnTheFirstLineOfAWrappedRow()
    {
        var legend = Legend(new LegendBlock(
            LegendBlockKind.ColorKey,
            new[]
            {
                new LegendRow(
                    "未符合區劃",
                    string.Concat(Enumerable.Range(0, 20).Select(index => "紅色填滿區域" + (index % 10))),
                    ZoneColor.FromHex("#FF0000"))
            }));

        var lines = legend.Draw(2.5, maxWidthMm: 120).Lines;
        var wrapped = lines
            .SkipWhile(line => !string.Equals(line.Text, LegendBlockKindText.Title(LegendBlockKind.ColorKey), StringComparison.Ordinal))
            .Skip(1)
            .TakeWhile(line => !line.IsTitle)
            .ToList();

        // The swatch belongs to the row, so it goes on the first of the row's lines and nowhere else:
        // repeating it down a wrapped reason would claim several results where there is one.
        Assert.True(wrapped.Count > 1);
        Assert.Single(lines, line => line.Color.HasValue);
        Assert.True(wrapped[0].Color.HasValue);
    }

    [Fact]
    public void TheSettingsOverloadDrawsWhatTheSettingsAskFor()
    {
        var legend = WithLongReason();
        var settings = DocumentationSettings.Default.WithLegendMaxWidth(200).WithMaxRowLines(2);

        var drawing = legend.Draw(settings);

        Assert.Equal(settings.TextHeightMm, drawing.TextHeightMm);
        Assert.True(drawing.WidthMm <= 200, drawing.ToString());
        Assert.Equal(drawing.WidthMm, legend.SlotRequest("legend", settings).MinWidthMm, 6);
        Assert.Equal(drawing.HeightMm, legend.SlotRequest("legend", settings).MinHeightMm, 6);
    }

    [Fact]
    public void AWidthLimitThatIsNotAWidthIsRefused()
    {
        var legend = Legend();

        Assert.Throws<ArgumentOutOfRangeException>(() => legend.Draw(2.5, maxWidthMm: 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => legend.Draw(2.5, maxWidthMm: double.NaN));
        Assert.Throws<ArgumentOutOfRangeException>(() => legend.Draw(2.5, maxRowLines: -1));
    }

    [Fact]
    public void TheDrawnLinesAreWhatARerunComparesAgainst()
    {
        var legend = WithLongReason();
        var drawing = legend.Draw(2.5, maxWidthMm: 200);

        // What the adapter draws it also reads back, so the comparison has to be made against the
        // wrapped lines; against the rows as they stand, every re-run would rewrite the same legend.
        var plan = LegendUpdatePlan.Build(
            legend,
            "防火檢討圖例",
            new[] { "legend-1" },
            new[] { new ExistingLegendView("legend-1", "防火檢討圖例", drawing.Content) },
            drawing: drawing);

        Assert.Single(plan.Steps);
        Assert.Equal(LegendChange.Unchanged, plan.Steps[0].Change);
    }
}
