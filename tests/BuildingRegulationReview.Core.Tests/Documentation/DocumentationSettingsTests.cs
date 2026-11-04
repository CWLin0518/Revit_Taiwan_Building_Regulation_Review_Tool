using System;
using System.Linq;
using BuildingRegulationReview.Application.Documentation;
using BuildingRegulationReview.Application.Reviews;
using BuildingRegulationReview.Domain.Regions;
using Xunit;

namespace BuildingRegulationReview.Core.Tests.Documentation;

/// <summary>
/// Spec 12.3「內容可由配置檔定義」: the settings schema of P4-T01, and the rule that a template which
/// cannot produce a readable sheet is refused when it is built rather than when it is drawn.
/// </summary>
public class DocumentationSettingsTests
{
    [Fact]
    public void TheDefaultsAreAnA1SheetWithTheTitleBlockDownTheRightHandEdge()
    {
        var settings = DocumentationSettings.Default;

        Assert.Equal(SheetLayoutTemplate.A1WidthMm, settings.Layout.PaperWidthMm);
        Assert.Equal(SheetLayoutTemplate.A1HeightMm, settings.Layout.PaperHeightMm);
        Assert.Equal(DocumentationSettings.DefaultTextHeightMm, settings.TextHeightMm);
        Assert.Equal(2, settings.AreaDecimals);
        Assert.True(settings.IncludeSingleLineDiagram);
        Assert.Equal("FR", settings.SheetNumberPrefix);

        var strip = Assert.Single(settings.Layout.ReservedRegions);
        Assert.Equal(SheetLayoutTemplate.A1WidthMm, strip.RightMm);
        Assert.Equal(SheetLayoutTemplate.DefaultTitleBlockStripMm, strip.WidthMm);
    }

    [Fact]
    public void NothingIsPickedForTheUserWithoutSayingSo()
    {
        var settings = DocumentationSettings.Default;

        // Both names mean the same thing when left out: the adapter chooses and reports what it
        // chose, so P4-T03's fallback can carry the warning spec asks for.
        Assert.Null(settings.TitleBlockTypeName);
        Assert.Null(settings.LegendTemplateName);
    }

    [Fact]
    public void TheSchemaVersionTravelsWithTheSettingsAndTheTemplate()
    {
        Assert.Equal("1.0", DocumentationSettings.Default.SchemaVersion);
        Assert.Equal("1.0", SheetLayoutTemplate.Default.SchemaVersion);
    }

    [Fact]
    public void ChangingOneSettingKeepsTheRest()
    {
        var settings = DocumentationSettings.Default
            .WithTextHeight(3.5)
            .WithAreaDecimals(1)
            .WithTitleBlock("A1 公制")
            .WithLegendTemplate("防火檢討圖例樣板")
            .WithSingleLineDiagram(false);

        Assert.Equal(3.5, settings.TextHeightMm);
        Assert.Equal(1, settings.AreaDecimals);
        Assert.Equal("A1 公制", settings.TitleBlockTypeName);
        Assert.Equal("防火檢討圖例樣板", settings.LegendTemplateName);
        Assert.False(settings.IncludeSingleLineDiagram);
        Assert.Equal(SheetLayoutTemplate.A1WidthMm, settings.Layout.PaperWidthMm);
        Assert.Equal("FR", settings.SheetNumberPrefix);
    }

    [Fact]
    public void ABlankNameIsTheSameAsNoName()
    {
        var settings = DocumentationSettings.Default.WithTitleBlock("   ").WithLegendTemplate(string.Empty);

        Assert.Null(settings.TitleBlockTypeName);
        Assert.Null(settings.LegendTemplateName);
    }

    [Fact]
    public void ATextHeightNobodyCouldReadIsRefused()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => DocumentationSettings.Default.WithTextHeight(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => DocumentationSettings.Default.WithTextHeight(0.1));
        Assert.Throws<ArgumentOutOfRangeException>(() => DocumentationSettings.Default.WithTextHeight(50));
    }

    [Fact]
    public void MoreDecimalsThanADrawingCanMeanAreRefused()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => DocumentationSettings.Default.WithAreaDecimals(5));
        Assert.Throws<ArgumentOutOfRangeException>(() => DocumentationSettings.Default.WithAreaDecimals(-1));
    }

    [Fact]
    public void ABlankSheetNumberPrefixIsRefusedRatherThanProducingASheetNumberedNothing()
    {
        Assert.Throws<ArgumentException>(() => new DocumentationSettings(sheetNumberPrefix: "  "));
    }

    [Fact]
    public void AMarginThatLeavesNoPaperIsRefused()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new SheetLayoutTemplate(841, 594, marginMm: 300));
        Assert.Throws<ArgumentOutOfRangeException>(() => new SheetLayoutTemplate(841, 594, marginMm: -1));
    }

    [Fact]
    public void APlanColumnThatIsNotAFractionIsRefused()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new SheetLayoutTemplate(841, 594, planWidthFraction: 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new SheetLayoutTemplate(841, 594, planWidthFraction: 1));
    }

    [Fact]
    public void PaperThatIsNotPaperIsRefused()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new SheetLayoutTemplate(0, 594));
        Assert.Throws<ArgumentOutOfRangeException>(() => new SheetLayoutTemplate(841, double.PositiveInfinity));
    }

    [Fact]
    public void ReadingTheRealTitleBlockReplacesThePaperAndTheReservedStrip()
    {
        // What the adapter does: the project's own title block, not the default guess.
        var measured = SheetLayoutTemplate.Default
            .WithPaper(594, 420)
            .WithReserved(new[] { new SheetRegion(0, 0, 594, 60) });

        Assert.Equal(594, measured.PaperWidthMm);
        Assert.Equal(new SheetRegion(0, 0, 594, 60), Assert.Single(measured.ReservedRegions));
        Assert.Equal(60, measured.ContentRegion.BottomMm);
        Assert.Equal(DocumentationSettings.Default.Layout.MarginMm, measured.MarginMm);
    }

    [Fact]
    public void AnEmptyReservedRegionIsNotKept()
    {
        var template = SheetLayoutTemplate.Default.WithReserved(new[] { SheetRegion.Empty });

        Assert.Empty(template.ReservedRegions);
        Assert.Equal(template.UsableRegion, template.ContentRegion);
    }

    [Fact]
    public void TheLegibilityFloorIsAppliedToEverySlotBeforeAnythingIsLaidOut()
    {
        var template = SheetLayoutTemplate.Default;

        var resolved = template.Resolve(new SheetSlotRequest("legend", SheetSlotKind.Legend));

        Assert.Equal(template.MinSlotWidthMm, resolved.MinWidthMm);
        Assert.Equal(template.MinSlotHeightMm, resolved.MinHeightMm);
        Assert.Equal("legend", resolved.Key);
        Assert.Equal(SheetSlotKind.Legend, resolved.Kind);
    }

    [Fact]
    public void ASlotThatAlreadyAsksForMoreThanTheFloorIsLeftAlone()
    {
        var template = SheetLayoutTemplate.Default;
        var request = new SheetSlotRequest("legend", SheetSlotKind.Legend, "圖例", 200, 300, isOptional: true);

        var resolved = template.Resolve(request);

        Assert.Same(request, resolved);
        Assert.True(resolved.IsOptional);
    }

    [Fact]
    public void ASlotRequestNeedsAKeyAndASizeThatMakesSense()
    {
        Assert.Throws<ArgumentException>(() => new SheetSlotRequest(" ", SheetSlotKind.Legend));
        Assert.Throws<ArgumentOutOfRangeException>(() => new SheetSlotRequest("legend", SheetSlotKind.Legend, minWidthMm: -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => new SheetSlotRequest("legend", SheetSlotKind.Legend, minHeightMm: double.NaN));
    }

    [Fact]
    public void EverySlotKindAndIssueKindHasSomethingToCallItself()
    {
        foreach (var kind in Enum.GetValues(typeof(SheetSlotKind)).Cast<SheetSlotKind>())
            Assert.False(string.IsNullOrWhiteSpace(SheetSlotKindText.Label(kind)));

        foreach (var kind in Enum.GetValues(typeof(LegendBlockKind)).Cast<LegendBlockKind>())
        {
            Assert.False(string.IsNullOrWhiteSpace(LegendBlockKindText.Title(kind)));
            Assert.False(string.IsNullOrWhiteSpace(LegendBlockKindText.EmptyText(kind)));
        }
    }

    /// <summary>
    /// New paper means a new title block, so the strip measured off the old one cannot come along:
    /// on larger paper it would float in the middle of the sheet and warn about a title block that
    /// is not there.
    /// </summary>
    [Fact]
    public void ChangingThePaperDropsTheStripMeasuredOffTheOldTitleBlock()
    {
        var a1 = SheetLayoutTemplate.Default;
        Assert.NotEmpty(a1.ReservedRegions);

        var a0 = a1.WithPaper(1189, 841);

        Assert.Empty(a0.ReservedRegions);
        Assert.Equal(1189, a0.PaperWidthMm);
        Assert.Equal(a1.MarginMm, a0.MarginMm);
    }

    [Fact]
    public void TheSheetNumberPrefixCanBeChangedLikeEveryOtherSetting()
    {
        var settings = DocumentationSettings.Default.WithSheetNumberPrefix("A-FR");

        Assert.Equal("A-FR", settings.SheetNumberPrefix);
        Assert.Equal(DocumentationSettings.Default.TextHeightMm, settings.TextHeightMm);
        Assert.Contains("A-FR", settings.ToString());
    }

    // ---- 圖例寬度與每列行數 (ARCHITECTURE §6.2.12) ---------------------------------------------

    [Fact]
    public void TheLegendTakesTheColumnTheTemplateLeavesForItUntilAWidthIsAskedFor()
    {
        var settings = DocumentationSettings.Default;

        Assert.Null(settings.LegendMaxWidthMm);

        // Not a number of its own: the column the plan does not use, so A3 narrows the legend from
        // the same setting.
        Assert.Equal(settings.Layout.SideColumnWidthMm, settings.LegendWidthLimitMm, 6);
        Assert.True(settings.LegendWidthLimitMm > 0);

        var narrow = settings.WithLayout(settings.Layout.WithPaper(420, 297));
        Assert.True(narrow.LegendWidthLimitMm < settings.LegendWidthLimitMm);
    }

    [Fact]
    public void AWidthThatWasAskedForIsTheWidthUsed()
    {
        var settings = DocumentationSettings.Default.WithLegendMaxWidth(150);

        Assert.Equal(150, settings.LegendMaxWidthMm);
        Assert.Equal(150, settings.LegendWidthLimitMm);
        Assert.Contains("150", settings.ToString());

        Assert.Null(settings.WithLegendMaxWidth(null).LegendMaxWidthMm);
    }

    [Fact]
    public void AWidthNoLegendCouldBeReadAtIsRefused()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => DocumentationSettings.Default.WithLegendMaxWidth(10));
        Assert.Throws<ArgumentOutOfRangeException>(() => DocumentationSettings.Default.WithLegendMaxWidth(5000));
        Assert.Throws<ArgumentOutOfRangeException>(() => DocumentationSettings.Default.WithLegendMaxWidth(double.NaN));
    }

    [Fact]
    public void EveryLineOfEveryReasonIsPrintedUntilTheUserAsksForAShortSheet()
    {
        // A drawing read years later by somebody who cannot re-run the review has only what is
        // printed on it, so nothing is cut by default (spec 12.1).
        Assert.Equal(0, DocumentationSettings.Default.MaxRowLines);
        Assert.Contains("不限行數", DocumentationSettings.Default.ToString());

        var capped = DocumentationSettings.Default.WithMaxRowLines(3);
        Assert.Equal(3, capped.MaxRowLines);
        Assert.Contains("3 行", capped.ToString());
    }

    [Fact]
    public void ARowLimitThatIsNoLimitAtAllIsRefused()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => DocumentationSettings.Default.WithMaxRowLines(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => DocumentationSettings.Default.WithMaxRowLines(21));
    }

    [Fact]
    public void TheReviewTableIsPrintedInTwoColumnsUntilSomebodyAsksForOne()
    {
        // The submitted form's own shape (table spec §6, 工作表「防火區劃檢討表(原圖雙欄)」).
        var settings = DocumentationSettings.Default;

        Assert.Equal(2, settings.ReviewTableColumns);
        Assert.Contains("雙欄", settings.ToString());

        var single = settings.WithReviewTableColumns(1);
        Assert.Equal(1, single.ReviewTableColumns);
        Assert.Contains("單欄依序", single.ToString());
    }

    [Fact]
    public void AColumnCountTheFormDoesNotHaveIsRefused()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => DocumentationSettings.Default.WithReviewTableColumns(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => DocumentationSettings.Default.WithReviewTableColumns(3));
    }

    [Fact]
    public void AColumnIsHeldToWhatThePaperCouldEverFitRatherThanToAGuess()
    {
        var settings = DocumentationSettings.Default;

        // Where a column flows into the next (table spec §6). The content region's own height: the
        // room the legend will actually get is only known once the plan has been placed, and the
        // legend has to be drawn before that to ask for its slot at all — so the bound is one no
        // arrangement could beat, and a column that then does not fit is reported, not shortened.
        Assert.Equal(settings.Layout.ContentRegion.HeightMm, settings.LegendHeightLimitMm!.Value, 6);
        Assert.True(settings.LegendHeightLimitMm > 0);

        var shorter = settings.WithLayout(settings.Layout.WithPaper(420, 297));
        Assert.True(shorter.LegendHeightLimitMm < settings.LegendHeightLimitMm);
    }

    [Fact]
    public void PaperWithNoRoomLeftAtAllLeavesTheLegendUnflowedRatherThanBrokenHeighted()
    {
        // A5 asked for in the panel's 紙張寬／紙張高 fields or the paperWidthMm tool parameter — 148 is
        // inside the 50–2000 both of them accept. Paper narrower than the 170 mm title block strip:
        // WithChosenPaper brings the strip along, re-anchored, and it now covers the whole sheet, so
        // nothing is left over and there is no height to flow a column at.
        var settings = DocumentationSettings.Default;
        var noRoom = settings.WithLayout(settings.Layout.WithChosenPaper(148, 210));

        Assert.True(noRoom.Layout.ContentRegion.IsEmpty);

        // Null, not 0. Zero is not a height Draw accepts, so handing it one turned a sheet that is
        // too small into an internal ArgumentOutOfRangeException surfaced in English through the use
        // case's catch-all; the sheet being too small is what SheetLayout.Arrange reports.
        Assert.Null(noRoom.LegendHeightLimitMm);

        var legend = new ReviewLegendModel(new[]
        {
            new LegendBlock(LegendBlockKind.ColorKey, new[]
            {
                new LegendRow("未符合", "紅色", new ZoneColor(220, 38, 38))
            })
        });

        var drawing = legend.Draw(noRoom);
        Assert.NotEmpty(drawing.Lines);

        var slot = legend.SlotRequest("legend", noRoom);
        Assert.Equal(drawing.HeightMm, slot.MinHeightMm, 9);
    }

    [Fact]
    public void ChangingOneOfTheTwoNewSettingsKeepsEveryOtherOne()
    {
        var settings = DocumentationSettings.Default
            .WithLegendMaxWidth(180)
            .WithMaxRowLines(4)
            .WithSheetNumberPrefix("A-FR")
            .WithTextHeight(3)
            .WithTitleBlock("A1 公制")
            .WithLegendTemplate("圖例樣板")
            .WithAreaDecimals(1)
            .WithSingleLineDiagram(false)
            .WithReviewTableColumns(1);

        Assert.Equal(180, settings.LegendMaxWidthMm);
        Assert.Equal(4, settings.MaxRowLines);
        Assert.Equal(1, settings.ReviewTableColumns);
        Assert.Equal("A-FR", settings.SheetNumberPrefix);
        Assert.Equal(3, settings.TextHeightMm);
        Assert.Equal("A1 公制", settings.TitleBlockTypeName);
        Assert.Equal("圖例樣板", settings.LegendTemplateName);
        Assert.Equal(1, settings.AreaDecimals);
        Assert.False(settings.IncludeSingleLineDiagram);
    }

    /// <summary>
    /// The published bounds are the bounds. Both the panel's 圖說設定 fields and the MCP tools' schema
    /// state these numbers to the user, so a range that drifted from what the constructor accepts
    /// would have a field refusing a value its own label calls valid.
    /// </summary>
    [Fact]
    public void TheRangesItDeclaresAreTheRangesItAccepts()
    {
        var settings = DocumentationSettings.Default;

        settings.WithTextHeight(DocumentationSettings.MinTextHeightMm);
        settings.WithTextHeight(DocumentationSettings.MaxTextHeightMm);
        Assert.Throws<ArgumentOutOfRangeException>(
            () => settings.WithTextHeight(DocumentationSettings.MinTextHeightMm / 2));
        Assert.Throws<ArgumentOutOfRangeException>(
            () => settings.WithTextHeight(DocumentationSettings.MaxTextHeightMm * 2));

        settings.WithLegendMaxWidth(DocumentationSettings.MinLegendWidthMm);
        settings.WithLegendMaxWidth(DocumentationSettings.MaxLegendWidthMm);
        Assert.Throws<ArgumentOutOfRangeException>(
            () => settings.WithLegendMaxWidth(DocumentationSettings.MinLegendWidthMm - 1));
        Assert.Throws<ArgumentOutOfRangeException>(
            () => settings.WithLegendMaxWidth(DocumentationSettings.MaxLegendWidthMm + 1));

        settings.WithMaxRowLines(DocumentationSettings.MaxRowLineLimit);
        Assert.Throws<ArgumentOutOfRangeException>(
            () => settings.WithMaxRowLines(DocumentationSettings.MaxRowLineLimit + 1));

        settings.WithReviewTableColumns(DocumentationSettings.MinReviewTableColumns);
        settings.WithReviewTableColumns(DocumentationSettings.MaxReviewTableColumns);
        Assert.Throws<ArgumentOutOfRangeException>(
            () => settings.WithReviewTableColumns(DocumentationSettings.MinReviewTableColumns - 1));
        Assert.Throws<ArgumentOutOfRangeException>(
            () => settings.WithReviewTableColumns(DocumentationSettings.MaxReviewTableColumns + 1));

        settings.WithAreaDecimals(DocumentationSettings.MinAreaDecimals);
        settings.WithAreaDecimals(ReviewValueText.MaxFixedDecimals);
        Assert.Throws<ArgumentOutOfRangeException>(
            () => settings.WithAreaDecimals(DocumentationSettings.MinAreaDecimals - 1));
        Assert.Throws<ArgumentOutOfRangeException>(
            () => settings.WithAreaDecimals(ReviewValueText.MaxFixedDecimals + 1));
    }
}
