using System;
using System.Collections.Generic;
using System.Linq;
using BuildingRegulationReview.Application.Documentation;
using Xunit;

namespace BuildingRegulationReview.Core.Tests.Documentation;

/// <summary>
/// Spec 12.3「建立前顯示視埠位置預覽與碰撞檢查」and spec 12.4「視圖不可放置、已在其他圖紙、超出邊界或
/// 互相重疊時顯示可操作的錯誤」. This is the P4-T01 exit criterion: the layout and its collision rule
/// hold up with no Revit open.
/// </summary>
public class SheetLayoutTests
{
    private static SheetSlotRequest Plan(double minWidth = 0, double minHeight = 0) =>
        new SheetSlotRequest("plan", SheetSlotKind.ReviewPlan, "檢討平面圖", minWidth, minHeight);

    private static SheetSlotRequest Legend(string key, double minWidth = 0, double minHeight = 0, bool optional = false) =>
        new SheetSlotRequest(key, SheetSlotKind.Legend, key, minWidth, minHeight, optional);

    [Fact]
    public void ThePlanTakesItsColumnAndTheLegendsStackBesideIt()
    {
        var layout = SheetLayout.Arrange(
            SheetLayoutTemplate.Default,
            new[] { Plan(), Legend("legend.summary"), Legend("legend.types") });

        var plan = layout.Slot("plan")!;
        var summary = layout.Slot("legend.summary")!;
        var types = layout.Slot("legend.types")!;

        Assert.True(plan.Region.RightMm < summary.Region.LeftMm, "平面圖應該在圖例左邊");
        Assert.Equal(summary.Region.LeftMm, types.Region.LeftMm, 6);
        Assert.True(summary.Region.BottomMm > types.Region.TopMm, "圖例應該由上往下依序排列");
        Assert.True(layout.CanBePlaced);
        Assert.Empty(layout.Issues);
    }

    [Fact]
    public void TheOrderOnTheSheetIsTheOrderItWasAskedFor()
    {
        var layout = SheetLayout.Arrange(
            SheetLayoutTemplate.Default,
            new[] { Legend("legend.summary"), Plan(), Legend("legend.types") });

        Assert.Equal(new[] { "legend.summary", "plan", "legend.types" }, layout.Slots.Select(slot => slot.Key));
    }

    [Fact]
    public void AnAutomaticLayoutNeverOverlapsAndNeverLeavesThePaper()
    {
        var template = SheetLayoutTemplate.Default;
        var requests = new List<SheetSlotRequest> { Plan() };
        for (var i = 0; i < 8; i++) requests.Add(Legend("legend." + i, 40, 30 + (i * 10)));

        var layout = SheetLayout.Arrange(template, requests);

        // The arranger shrinks a crowded column rather than letting it spill, which is what makes
        // an overlap or an off-paper viewport proof that somebody moved something.
        Assert.Empty(layout.IssuesOf(SheetLayoutIssueKind.Overlap));
        Assert.Empty(layout.IssuesOf(SheetLayoutIssueKind.OutsidePaper));
        Assert.All(layout.Slots, slot => Assert.True(template.Paper.Contains(slot.Region), slot.ToString()));
    }

    [Fact]
    public void TheAutomaticLayoutKeepsOffTheTitleBlock()
    {
        var template = SheetLayoutTemplate.Default;

        var layout = SheetLayout.Arrange(template, new[] { Plan(), Legend("legend.summary") });

        Assert.Empty(layout.IssuesOf(SheetLayoutIssueKind.TitleBlockReserved));
        Assert.All(
            layout.Slots,
            slot => Assert.All(template.ReservedRegions, reserved => Assert.False(slot.Region.Overlaps(reserved))));
    }

    [Fact]
    public void WithNothingBesideItThePlanTakesTheWholeContentRegion()
    {
        var template = SheetLayoutTemplate.Default;

        var layout = SheetLayout.Arrange(template, new[] { Plan() });

        Assert.Equal(template.ContentRegion, layout.Slot("plan")!.Region);
    }

    [Fact]
    public void AColumnSharesItsHeightInProportionToWhatTheContentAskedFor()
    {
        var template = new SheetLayoutTemplate(400, 300, marginMm: 0, gapMm: 0, planWidthFraction: 0.5);

        var layout = SheetLayout.Arrange(template, new[]
        {
            Plan(),
            Legend("legend.tall", 40, 200),
            Legend("legend.short", 40, 100)
        });

        var tall = layout.Slot("legend.tall")!.Region;
        var short_ = layout.Slot("legend.short")!.Region;

        Assert.Equal(200, tall.HeightMm, 6);
        Assert.Equal(100, short_.HeightMm, 6);
        Assert.Equal(300, tall.HeightMm + short_.HeightMm, 6);
        Assert.Equal(0, short_.BottomMm, 6);
    }

    [Fact]
    public void SlackInAColumnIsSharedOutRatherThanLeftBlank()
    {
        var template = new SheetLayoutTemplate(400, 300, marginMm: 0, gapMm: 0, planWidthFraction: 0.5);

        var layout = SheetLayout.Arrange(template, new[] { Plan(), Legend("a", 40, 50), Legend("b", 40, 50) });

        Assert.Equal(150, layout.Slot("a")!.Region.HeightMm, 6);
        Assert.Equal(150, layout.Slot("b")!.Region.HeightMm, 6);
    }

    /// <summary>
    /// The width that fails is one no column can give: the side column widens to the widest thing
    /// stacking down it (C-29), so「太寬」now means wider than what leaves the plan a legible slot.
    /// </summary>
    [Fact]
    public void ContentTooBigForItsColumnIsReportedWithSomethingToDoAboutIt()
    {
        var template = SheetLayoutTemplate.Default;

        var layout = SheetLayout.Arrange(template, new[]
        {
            Plan(),
            Legend("legend.summary", minWidth: 700),
            Legend("legend.single", minWidth: 40, minHeight: 30, optional: true)
        });

        var issue = Assert.Single(layout.IssuesOf(SheetLayoutIssueKind.DoesNotFit));
        Assert.Equal(new[] { "legend.summary" }, issue.SlotKeys);
        Assert.Equal(SheetLayoutIssueSeverity.Blocking, issue.Severity);
        Assert.False(layout.CanBePlaced);
        Assert.Contains("700", issue.Message);
        // Spec 12.3 makes the 單線圖 選填, so the cheapest remedy is to drop it — and the message says so.
        Assert.Contains("legend.single", issue.Remedy);
    }

    [Fact]
    public void WithNothingOptionalLeftTheRemedyIsMorePaper()
    {
        var layout = SheetLayout.Arrange(
            SheetLayoutTemplate.Default,
            new[] { Plan(), Legend("legend.summary", minWidth: 700) });

        var issue = Assert.Single(layout.IssuesOf(SheetLayoutIssueKind.DoesNotFit));
        Assert.Contains("更大的圖紙", issue.Remedy);
    }

    [Fact]
    public void ASlotTooSmallToReadIsReportedEvenWhenItAskedForNothing()
    {
        // A request with no minimum of its own still needs the template's legibility floor, or it
        // would be placed as a viewport nobody can see.
        var template = new SheetLayoutTemplate(200, 120, marginMm: 5, gapMm: 2, planWidthFraction: 0.5);

        var layout = SheetLayout.Arrange(template, new[]
        {
            Plan(), Legend("a"), Legend("b"), Legend("c"), Legend("d"), Legend("e")
        });

        Assert.NotEmpty(layout.IssuesOf(SheetLayoutIssueKind.DoesNotFit));
        Assert.All(layout.Slots, slot => Assert.True(slot.Region.HeightMm > 0, slot.ToString()));
        Assert.Empty(layout.IssuesOf(SheetLayoutIssueKind.OutsidePaper));
    }

    [Fact]
    public void APositionTheUserMovedIsKept()
    {
        var template = SheetLayoutTemplate.Default;
        var moved = new SheetRegion(20, 20, 200, 150);

        var layout = SheetLayout.Arrange(
            template,
            new[] { Plan(), Legend("legend.summary") },
            new Dictionary<string, SheetRegion> { ["legend.summary"] = moved });

        Assert.Equal(moved, layout.Slot("legend.summary")!.Region);
        Assert.Equal(SheetSlotPlacement.Manual, layout.Slot("legend.summary")!.Placement);
        Assert.Equal(SheetSlotPlacement.Automatic, layout.Slot("plan")!.Placement);
        Assert.True(layout.HasManualPositions);
    }

    [Fact]
    public void RelayoutThrowsAwayThePositionsTheUserMoved()
    {
        var template = SheetLayoutTemplate.Default;
        var manual = new Dictionary<string, SheetRegion> { ["legend.summary"] = new SheetRegion(20, 20, 200, 150) };

        var layout = SheetLayout.Arrange(
            template,
            new[] { Plan(), Legend("legend.summary") },
            manual,
            SheetLayoutMode.Relayout);

        Assert.False(layout.HasManualPositions);
        Assert.Empty(layout.Issues);
    }

    [Fact]
    public void AManualPositionOnTopOfThePlanIsAnOperableError()
    {
        var template = SheetLayoutTemplate.Default;
        var overTheplan = new SheetRegion(50, 50, 300, 300);

        var layout = SheetLayout.Arrange(
            template,
            new[] { Plan(), Legend("legend.summary") },
            new Dictionary<string, SheetRegion> { ["legend.summary"] = overTheplan });

        var issue = Assert.Single(layout.IssuesOf(SheetLayoutIssueKind.Overlap));
        Assert.Equal(new[] { "plan", "legend.summary" }, issue.SlotKeys.OrderBy(key => key == "plan" ? 0 : 1));
        Assert.True(issue.IsBlocking);
        Assert.False(layout.CanBePlaced);
        Assert.Contains("重新排版", issue.Remedy);
    }

    [Fact]
    public void AManualPositionOffThePaperIsReported()
    {
        var template = SheetLayoutTemplate.Default;

        var layout = SheetLayout.Arrange(
            template,
            new[] { Plan(), Legend("legend.summary") },
            new Dictionary<string, SheetRegion> { ["legend.summary"] = new SheetRegion(800, 500, 200, 150) });

        var issue = Assert.Single(layout.IssuesOf(SheetLayoutIssueKind.OutsidePaper));
        Assert.Equal(new[] { "legend.summary" }, issue.SlotKeys);
        Assert.True(issue.IsBlocking);
    }

    [Fact]
    public void AManualPositionOverTheTitleBlockIsAWarningNotABlock()
    {
        var template = SheetLayoutTemplate.Default;

        var layout = SheetLayout.Arrange(
            template,
            new[] { Plan(), Legend("legend.summary") },
            new Dictionary<string, SheetRegion> { ["legend.summary"] = new SheetRegion(700, 100, 100, 80) });

        var issue = Assert.Single(layout.IssuesOf(SheetLayoutIssueKind.TitleBlockReserved));
        Assert.Equal(SheetLayoutIssueSeverity.Warning, issue.Severity);
        // Revit places a viewport over a title block without complaining, and a blank panel kept
        // for exactly this is common; what is not allowed is doing it silently.
        Assert.True(layout.CanBePlaced);
    }

    [Fact]
    public void AManualPositionForAViewportNoLongerOnTheSheetIsIgnored()
    {
        var layout = SheetLayout.Arrange(
            SheetLayoutTemplate.Default,
            new[] { Plan() },
            new Dictionary<string, SheetRegion> { ["legend.gone"] = new SheetRegion(20, 20, 100, 100) });

        Assert.Single(layout.Slots);
        Assert.Null(layout.Slot("legend.gone"));
        Assert.Empty(layout.Issues);
    }

    [Fact]
    public void APaperWithNoRoomLeftSaysSoOnceRatherThanOncePerViewport()
    {
        var template = new SheetLayoutTemplate(200, 150, marginMm: 70)
            .WithReserved(new[] { SheetLayoutTemplate.RightEdgeStrip(200, 150, 200) });

        var layout = SheetLayout.Arrange(template, new[] { Plan(40, 40), Legend("legend.summary", 40, 40) });

        Assert.Single(layout.IssuesOf(SheetLayoutIssueKind.NoContentRegion));
        Assert.Empty(layout.IssuesOf(SheetLayoutIssueKind.DoesNotFit));
        Assert.False(layout.CanBePlaced);
    }

    [Fact]
    public void MovingAViewportInThePreviewRunsTheSameCollisionCheck()
    {
        var layout = SheetLayout.Arrange(SheetLayoutTemplate.Default, new[] { Plan(), Legend("legend.summary") });

        var moved = layout.WithSlotMovedTo("legend.summary", layout.Slot("plan")!.CenterXMm, layout.Slot("plan")!.CenterYMm);

        Assert.Empty(layout.Issues);
        Assert.Single(moved.IssuesOf(SheetLayoutIssueKind.Overlap));
        Assert.Equal(SheetSlotPlacement.Manual, moved.Slot("legend.summary")!.Placement);
    }

    [Fact]
    public void MovingAViewportThatIsNotOnTheSheetIsRejected()
    {
        var layout = SheetLayout.Arrange(SheetLayoutTemplate.Default, new[] { Plan() });

        Assert.Throws<ArgumentException>(() => layout.WithSlotMovedTo("legend.summary", 100, 100));
    }

    [Fact]
    public void WhatOnlyRevitKnowsCanBeAddedAndStillBlocks()
    {
        var layout = SheetLayout.Arrange(SheetLayoutTemplate.Default, new[] { Plan() });

        var withReported = layout.WithReportedIssues(new[]
        {
            new SheetLayoutIssue(
                SheetLayoutIssueKind.ViewAlreadyPlaced,
                SheetLayoutIssueSeverity.Blocking,
                new[] { "plan" },
                "檢討平面圖已經放在其他圖紙上。",
                "請先把它從那張圖紙移除，或改用這個工作包自己的檢討平面圖。")
        });

        Assert.True(layout.CanBePlaced);
        Assert.False(withReported.CanBePlaced);
        Assert.Single(withReported.IssuesOf(SheetLayoutIssueKind.ViewAlreadyPlaced));
    }

    [Fact]
    public void BlockingIssuesAreListedBeforeWarnings()
    {
        var template = SheetLayoutTemplate.Default;

        var layout = SheetLayout.Arrange(
            template,
            new[] { Plan(), Legend("legend.summary", minWidth: 700) },
            new Dictionary<string, SheetRegion> { ["legend.summary"] = new SheetRegion(700, 100, 100, 80) });

        Assert.True(layout.Issues.Count >= 2);
        Assert.True(layout.Issues[0].IsBlocking);
        Assert.False(layout.Issues[layout.Issues.Count - 1].IsBlocking);
    }

    [Fact]
    public void TwoViewportsCannotShareASlotKey()
    {
        Assert.Throws<ArgumentException>(() => SheetLayout.Arrange(
            SheetLayoutTemplate.Default,
            new[] { Legend("legend.summary"), Legend("legend.summary") }));
    }

    [Fact]
    public void ASheetWithNothingOnItSaysSo()
    {
        var layout = SheetLayout.Arrange(SheetLayoutTemplate.Default, Array.Empty<SheetSlotRequest>());

        Assert.Empty(layout.Slots);
        Assert.Empty(layout.Issues);
        Assert.True(layout.CanBePlaced);
        Assert.Contains("沒有要放上去", layout.Summary);
    }

    [Fact]
    public void ACleanSheetSaysItIsClean()
    {
        var layout = SheetLayout.Arrange(SheetLayoutTemplate.Default, new[] { Plan(), Legend("legend.summary") });

        Assert.Contains("2 個視埠", layout.Summary);
        Assert.Contains("沒有重疊或超出邊界", layout.Summary);
    }

    private static SheetLayoutIssue Reported(SheetLayoutIssueKind kind) => new SheetLayoutIssue(
        kind,
        SheetLayoutIssueSeverity.Blocking,
        new[] { "plan" },
        "只有 Revit 知道的事。",
        "請處理後再建立圖紙。");

    /// <summary>
    /// The adapter's issues are added to; the layout's own are not re-derived onto the pile. Before
    /// the fix every call to <see cref="SheetLayout.WithReportedIssues"/> copied every derived issue
    /// again, so a sheet with one real problem reported it twice, then three times.
    /// </summary>
    [Fact]
    public void ReportingWhatOnlyRevitKnowsDoesNotDuplicateWhatTheLayoutFoundItself()
    {
        var layout = SheetLayout.Arrange(
            SheetLayoutTemplate.Default,
            new[] { Plan(), Legend("legend.summary", minWidth: 700) });

        var derived = layout.IssuesOf(SheetLayoutIssueKind.DoesNotFit).Count();
        Assert.True(derived > 0, "這個版面本身就該有問題，否則測不到重複累加");

        var once = layout.WithReportedIssues(new[] { Reported(SheetLayoutIssueKind.ViewAlreadyPlaced) });
        var twice = once.WithReportedIssues(new[] { Reported(SheetLayoutIssueKind.ViewNotPlaceable) });

        Assert.Equal(derived, once.IssuesOf(SheetLayoutIssueKind.DoesNotFit).Count());
        Assert.Equal(derived, twice.IssuesOf(SheetLayoutIssueKind.DoesNotFit).Count());
        Assert.Equal(layout.Issues.Count + 1, once.Issues.Count);
        Assert.Equal(layout.Issues.Count + 2, twice.Issues.Count);
    }

    /// <summary>
    /// Dragging a box in the preview rebuilds the layout, and what only Revit knew has to survive
    /// that: a view already on another sheet does not become placeable because the user moved it.
    /// </summary>
    [Fact]
    public void DraggingAViewportKeepsWhatOnlyRevitKnew()
    {
        var layout = SheetLayout
            .Arrange(SheetLayoutTemplate.Default, new[] { Plan(), Legend("legend.summary") })
            .WithReportedIssues(new[] { Reported(SheetLayoutIssueKind.ViewAlreadyPlaced) });

        Assert.False(layout.CanBePlaced);

        var moved = layout.WithSlotMovedTo("legend.summary", 700, 300);

        Assert.Single(moved.IssuesOf(SheetLayoutIssueKind.ViewAlreadyPlaced));
        Assert.False(moved.CanBePlaced);
    }

    /// <summary>
    /// Spec 12.3「更新時應保留位置」has to leave the sheet updatable. A legend the user nudged still
    /// holds its column, so the plan is not handed the whole content region and laid on top of it —
    /// which would block every later update of a sheet whose position was faithfully kept.
    /// </summary>
    [Fact]
    public void NudgingTheLegendDoesNotLetThePlanGrowOverIt()
    {
        var template = SheetLayoutTemplate.Default;
        var requests = new[] { Plan(), Legend("legend.summary") };
        var where = SheetLayout.Arrange(template, requests).Slot("legend.summary")!.Region;

        var nudged = SheetLayout.Arrange(
            template,
            requests,
            new Dictionary<string, SheetRegion>
            {
                ["legend.summary"] = where.CenteredAt(where.CenterXMm, where.CenterYMm - 5)
            });

        Assert.Equal(SheetSlotPlacement.Manual, nudged.Slot("legend.summary")!.Placement);
        Assert.Empty(nudged.IssuesOf(SheetLayoutIssueKind.Overlap));
        Assert.True(nudged.CanBePlaced, nudged.Summary);
    }

    /// <summary>The same the other way round: a manually placed plan still keeps the plan column.</summary>
    [Fact]
    public void AManuallyPlacedPlanStillKeepsItsColumn()
    {
        var template = SheetLayoutTemplate.Default;
        var requests = new[] { Plan(), Legend("legend.summary") };
        var where = SheetLayout.Arrange(template, requests).Slot("plan")!.Region;

        var kept = SheetLayout.Arrange(
            template,
            requests,
            new Dictionary<string, SheetRegion> { ["plan"] = where });

        Assert.Equal(SheetSlotPlacement.Manual, kept.Slot("plan")!.Placement);
        Assert.Empty(kept.IssuesOf(SheetLayoutIssueKind.Overlap));
        Assert.True(kept.CanBePlaced, kept.Summary);
    }

    private static SheetLayoutTemplate Extreme(string key) => key switch
    {
        "預設 A1" => SheetLayoutTemplate.Default,
        "無留白" => new SheetLayoutTemplate(SheetLayoutTemplate.A1WidthMm, SheetLayoutTemplate.A1HeightMm, marginMm: 0),
        "間距大於欄高" => new SheetLayoutTemplate(400, 300, marginMm: 0, gapMm: 280),
        "間距幾乎等於紙寬" => new SheetLayoutTemplate(400, 300, marginMm: 0, gapMm: 399),
        "平面幾乎佔滿寬度" => new SheetLayoutTemplate(841, 594, planWidthFraction: 0.9999),
        "最小尺寸大於紙張" => new SheetLayoutTemplate(841, 594, minSlotWidthMm: 5000, minSlotHeightMm: 5000),
        "保留區蓋滿整張紙" => new SheetLayoutTemplate(
            841, 594, reservedRegions: new[] { new SheetRegion(0, 0, 841, 594) }),
        "小到不能排版的紙" => new SheetLayoutTemplate(60, 40, marginMm: 1),
        _ => throw new ArgumentOutOfRangeException(nameof(key), key)
    };

    /// <summary>
    /// ARCHITECTURE §6.2 決策 2 as an invariant rather than one sampled sheet: whatever the template
    /// and however many viewports are asked for, the automatic layout shrinks and reports
    /// <see cref="SheetLayoutIssueKind.DoesNotFit"/> instead of overlapping or running off the paper.
    /// That is what makes an Overlap or an OutsidePaper proof that somebody moved something.
    /// </summary>
    [Theory]
    [InlineData("預設 A1")]
    [InlineData("無留白")]
    [InlineData("間距大於欄高")]
    [InlineData("間距幾乎等於紙寬")]
    [InlineData("平面幾乎佔滿寬度")]
    [InlineData("最小尺寸大於紙張")]
    [InlineData("保留區蓋滿整張紙")]
    [InlineData("小到不能排版的紙")]
    public void AnAutomaticLayoutNeverOverlapsAndNeverLeavesThePaperOnAnyTemplate(string templateKey)
    {
        var template = Extreme(templateKey);

        foreach (var legendCount in new[] { 0, 1, 2, 3, 7, 20, 60 })
        {
            var requests = new List<SheetSlotRequest> { Plan() };
            for (var i = 0; i < legendCount; i++) requests.Add(Legend("legend." + i, 40, 30 + (i * 10)));

            var layout = SheetLayout.Arrange(template, requests);
            var where = templateKey + "，" + legendCount + " 個圖例";

            Assert.Empty(layout.IssuesOf(SheetLayoutIssueKind.Overlap));
            Assert.Empty(layout.IssuesOf(SheetLayoutIssueKind.OutsidePaper));
            Assert.All(layout.Slots, slot => Assert.True(template.Paper.Contains(slot.Region), where + "：" + slot));
        }
    }

    /// <summary>
    /// What the preview window hands back to the run: the regions it ends with, fed to
    /// <see cref="SheetLayout.Arrange"/> as manual positions, have to come out as the same sheet —
    /// otherwise the user confirms one arrangement and gets another (spec 12.3).
    /// </summary>
    [Fact]
    public void TheRegionsOfALayoutArrangeIntoTheSameLayout()
    {
        var template = SheetLayoutTemplate.Default;
        var requests = new[] { Plan(), Legend("legend.summary", 60, 90), Legend("legend.types", 60, 120) };

        var arranged = SheetLayout.Arrange(template, requests);
        var moved = arranged.WithSlotMovedTo("legend.types", 300, 120);

        var rebuilt = SheetLayout.Arrange(template, requests, moved.Regions);

        Assert.Equal(moved.Slots.Count, rebuilt.Slots.Count);
        foreach (var slot in moved.Slots)
        {
            var same = rebuilt.Slot(slot.Key)!;
            Assert.Equal(slot.Region.LeftMm, same.Region.LeftMm, 6);
            Assert.Equal(slot.Region.BottomMm, same.Region.BottomMm, 6);
            Assert.Equal(slot.Region.WidthMm, same.Region.WidthMm, 6);
            Assert.Equal(slot.Region.HeightMm, same.Region.HeightMm, 6);
            Assert.Equal(SheetSlotPlacement.Manual, same.Placement);
        }
    }

    /// <summary>
    /// 「重新排版」 in the preview: every manual position is dropped and the template decides again
    /// (spec 12.3).
    /// </summary>
    [Fact]
    public void RearrangedPutsEveryManuallyMovedSlotBackWhereTheTemplateWouldHaveIt()
    {
        var template = SheetLayoutTemplate.Default;
        var requests = new[] { Plan(), Legend("legend.summary", 60, 90) };

        var automatic = SheetLayout.Arrange(template, requests);
        var moved = automatic.WithSlotMovedTo("legend.summary", 120, 120);
        Assert.True(moved.HasManualPositions);

        var again = moved.Rearranged();

        Assert.False(again.HasManualPositions);
        Assert.Equal(automatic.Slot("legend.summary")!.Region, again.Slot("legend.summary")!.Region);
        Assert.Equal(automatic.Slot("plan")!.Region, again.Slot("plan")!.Region);
        Assert.True(again.CanBePlaced, again.Summary);
    }

    /// <summary>
    /// A view Revit will not place does not become placeable because somebody pressed 「重新排版」:
    /// what the adapter reported survives the rearrangement (spec 12.4).
    /// </summary>
    [Fact]
    public void RearrangedKeepsWhatTheAdapterReported()
    {
        var reported = new SheetLayoutIssue(
            SheetLayoutIssueKind.ViewNotPlaceable,
            SheetLayoutIssueSeverity.Blocking,
            new[] { "legend.summary" },
            "「圖例」這個視圖無法放上圖紙。",
            "請改用另一個視圖。");

        var layout = SheetLayout
            .Arrange(SheetLayoutTemplate.Default, new[] { Plan(), Legend("legend.summary") })
            .WithReportedIssues(new[] { reported });

        Assert.Same(reported, Assert.Single(layout.ReportedIssues));

        var again = layout.Rearranged();

        Assert.Same(reported, Assert.Single(again.ReportedIssues));
        Assert.Same(reported, Assert.Single(again.IssuesOf(SheetLayoutIssueKind.ViewNotPlaceable)));
        Assert.False(again.CanBePlaced);
    }

    /// <summary>
    /// Rearranging twice does not stack the reported issues up: the preview's 「重新排版」 can be
    /// pressed as often as the user likes.
    /// </summary>
    [Fact]
    public void RearrangingTwiceDoesNotRepeatTheReportedIssues()
    {
        var reported = new SheetLayoutIssue(
            SheetLayoutIssueKind.ViewAlreadyPlaced,
            SheetLayoutIssueSeverity.Blocking,
            new[] { "plan" },
            "「檢討平面圖」已經在其他圖紙上。",
            "請先把它從那張圖紙移除。");

        var layout = SheetLayout
            .Arrange(SheetLayoutTemplate.Default, new[] { Plan(), Legend("legend.summary") })
            .WithReportedIssues(new[] { reported })
            .Rearranged()
            .Rearranged();

        Assert.Single(layout.ReportedIssues);
        Assert.Single(layout.IssuesOf(SheetLayoutIssueKind.ViewAlreadyPlaced));
    }

    // ---- 驗證清單 C-26: the sizes the sheet came out at, not the ones that were reserved --------

    /// <summary>
    /// The sheet C-26 was reported from: the arrangement said「沒有重疊或超出邊界的問題」while the
    /// three viewports Revit built covered each other and ran off the paper. Measuring is what turns
    /// that report back into a true one.
    /// </summary>
    [Fact]
    public void MeasuredRegionsReplaceWhatWasReservedAndTheIssuesAreWorkedOutAgain()
    {
        var layout = SheetLayout.Arrange(
            SheetLayoutTemplate.Default,
            new[] { Plan(), Legend("legend.summary") });

        Assert.True(layout.CanBePlaced);
        Assert.Empty(layout.Issues);
        Assert.False(layout.IsMeasured);

        var measured = layout.WithMeasuredRegions(new Dictionary<string, SheetRegion>
        {
            // The plan as it actually came out: wider than its column and hanging off the left edge.
            ["plan"] = new SheetRegion(-108.67, 79.75, 642.2, 434.49)
        });

        Assert.True(measured.IsMeasured);
        Assert.Equal(642.2, measured.Slot("plan")!.Region.WidthMm, 6);
        Assert.False(measured.CanBePlaced);
        Assert.NotEmpty(measured.IssuesOf(SheetLayoutIssueKind.OutsidePaper));
        Assert.NotEmpty(measured.IssuesOf(SheetLayoutIssueKind.Overlap));

        // And the arrangement it was measured against is untouched, because that is what the
        // assembly was carried out from.
        Assert.True(layout.CanBePlaced);
        Assert.False(layout.IsMeasured);
    }

    [Fact]
    public void ASlotNobodyMeasuredKeepsThePaperItWasGiven()
    {
        var layout = SheetLayout.Arrange(
            SheetLayoutTemplate.Default,
            new[] { Plan(), Legend("legend.summary") });

        var reserved = layout.Slot("legend.summary")!.Region;
        var measured = layout.WithMeasuredRegions(new Dictionary<string, SheetRegion>
        {
            ["plan"] = new SheetRegion(20, 20, 100, 100)
        });

        Assert.Equal(reserved, measured.Slot("legend.summary")!.Region);
    }

    [Fact]
    public void MeasuringNothingLeavesTheArrangementExactlyAsItWas()
    {
        var layout = SheetLayout.Arrange(SheetLayoutTemplate.Default, new[] { Plan() });

        Assert.Same(layout, layout.WithMeasuredRegions(null));
        Assert.Same(layout, layout.WithMeasuredRegions(new Dictionary<string, SheetRegion>()));
    }

    /// <summary>
    /// What the adapter found out survives measuring, and so does the manual flag: a measured layout
    /// is the one the preview shows, and dragging a box in it has to keep both.
    /// </summary>
    [Fact]
    public void MeasuringKeepsTheReportedIssuesAndWhoPlacedEachViewport()
    {
        var reported = new SheetLayoutIssue(
            SheetLayoutIssueKind.ViewNotPlaceable,
            SheetLayoutIssueSeverity.Blocking,
            new[] { "legend.summary" },
            "「圖例」這個視圖無法放上圖紙。",
            "請改用另一個視圖。");

        var layout = SheetLayout
            .Arrange(
                SheetLayoutTemplate.Default,
                new[] { Plan(), Legend("legend.summary") },
                new Dictionary<string, SheetRegion> { ["plan"] = new SheetRegion(30, 30, 200, 200) })
            .WithReportedIssues(new[] { reported });

        var measured = layout.WithMeasuredRegions(new Dictionary<string, SheetRegion>
        {
            ["plan"] = new SheetRegion(30, 30, 180, 190)
        });

        Assert.Same(reported, Assert.Single(measured.ReportedIssues));
        Assert.Equal(SheetSlotPlacement.Manual, measured.Slot("plan")!.Placement);
        Assert.True(measured.HasManualPositions);

        var moved = measured.WithSlotMovedTo("plan", 400, 300);

        Assert.True(moved.IsMeasured);
        Assert.Equal(180, moved.Slot("plan")!.Region.WidthMm, 6);
    }

    /// <summary>「重新排版」 goes back to the paper the template reserves, so it is no longer measured.</summary>
    [Fact]
    public void RearrangingAMeasuredLayoutGoesBackToWhatTheTemplateReserves()
    {
        var measured = SheetLayout
            .Arrange(SheetLayoutTemplate.Default, new[] { Plan(), Legend("legend.summary") })
            .WithMeasuredRegions(new Dictionary<string, SheetRegion>
            {
                ["plan"] = new SheetRegion(-108.67, 79.75, 642.2, 434.49)
            });

        var again = measured.Rearranged();

        Assert.False(again.IsMeasured);
        Assert.True(again.CanBePlaced);
    }

    // ---- 量回尺寸回饋排版 (C-29) ----------------------------------------------------------------
    //
    // C-26 made the report true by measuring the viewports Revit built. C-29 is what was left: the
    // measurement had nowhere to go. A 圖例 is drawn at 1:1 and never rescaled, so when it comes out
    // wider than the column the template reserved it lies across the plan on every run, and
    //「重新排版」cannot help — there is no manual position to clear. The column has to widen.

    private static SheetSlotRequest Diagram(double minWidth = 0, double minHeight = 0) =>
        new SheetSlotRequest("diagram", SheetSlotKind.SingleLineDiagram, "區劃單線圖", minWidth, minHeight, true);

    /// <summary>
    /// The FL2 sheet as the model actually had it (驗證清單 C-29, 第 23 輪): a legend measured at
    /// 338.03 mm in the 248.14 mm column the A1 template reserves, overlapping the plan by 30.3 mm.
    /// </summary>
    [Fact]
    public void AMeasuredLegendWiderThanItsColumnIsRearrangedOutOfThePlan()
    {
        var template = SheetLayoutTemplate.Default;
        var layout = SheetLayout
            .Arrange(template, new[] { Plan(0, 233.294), Legend("legend", 248.14, 155.98), Diagram(0, 75.547) })
            .WithMeasuredRegions(new Dictionary<string, SheetRegion>
            {
                ["plan"] = new SheetRegion(16.634, 180.353, 391.592, 233.294),
                ["legend"] = new SheetRegion(377.916, 263.439, 338.028, 155.98),
                ["diagram"] = new SheetRegion(494.861, 12.655, 104.138, 75.547)
            });

        // The state the bug was reported from: measuring tells the truth and nothing can act on it.
        Assert.False(layout.CanBePlaced);
        Assert.False(layout.HasManualPositions);
        Assert.Single(layout.IssuesOf(SheetLayoutIssueKind.Overlap));

        var again = layout.RearrangedToFitMeasured();

        Assert.True(again.CanBePlaced);
        Assert.Empty(again.IssuesOf(SheetLayoutIssueKind.Overlap));
        Assert.Empty(again.IssuesOf(SheetLayoutIssueKind.TitleBlockReserved));

        // The column is now the legend's own width, and the paper it took came off the plan.
        Assert.Equal(338.028, again.Slot("legend")!.Region.WidthMm, 3);
        Assert.Equal(
            template.ContentRegion.WidthMm - template.GapMm - 338.028,
            again.Slot("plan")!.Region.WidthMm,
            3);
    }

    /// <summary>A layout nobody measured has nothing to feed back, so it is handed straight back.</summary>
    [Fact]
    public void AnUnmeasuredLayoutIsNotRearrangedToFitAnything()
    {
        var layout = SheetLayout.Arrange(SheetLayoutTemplate.Default, new[] { Plan(), Legend("legend") });

        Assert.False(layout.IsMeasured);
        Assert.Same(layout, layout.RearrangedToFitMeasured());
    }

    /// <summary>
    /// A legend that came out inside the column it was given needs no second pass, and the layout
    /// says so by handing itself back: that is how the run tells「量過了，排版不必改」from「排版改
    /// 了」without comparing reservations against measurements, which never agree.
    /// </summary>
    [Fact]
    public void AMeasuredLayoutThatNeedsNoMoreRoomIsHandedStraightBack()
    {
        var layout = SheetLayout
            .Arrange(SheetLayoutTemplate.Default, new[] { Plan(), Legend("legend", 248.14, 155.98) })
            .WithMeasuredRegions(new Dictionary<string, SheetRegion>
            {
                // Narrower and shorter than the column: the drawing simply did not need it all.
                ["legend"] = new SheetRegion(380, 300, 200.5, 120.25)
            });

        Assert.True(layout.IsMeasured);
        Assert.Same(layout, layout.RearrangedToFitMeasured());
    }

    /// <summary>
    /// Whether measuring could change anything is answerable before anything is built — which is
    /// what lets the run skip the trial pass altogether on a sheet the user arranged themselves
    /// (驗證清單 C-29).
    /// </summary>
    [Fact]
    public void OnlyASheetWithAutomaticallyPlacedUnscaledContentCanGainFromBeingMeasured()
    {
        var requests = new[] { Plan(), Legend("legend", 248.14), Diagram() };

        Assert.True(SheetLayout.Arrange(SheetLayoutTemplate.Default, requests).CouldRearrangeToFitMeasured);

        // Every slot the user positioned: the plan and the diagram are rescaled to fit whatever
        // room they get, and the legend is where it was put, so there is nothing to feed back.
        var arranged = SheetLayout.Arrange(
            SheetLayoutTemplate.Default,
            requests,
            new Dictionary<string, SheetRegion>
            {
                ["plan"] = new SheetRegion(10, 10, 300, 200),
                ["legend"] = new SheetRegion(400, 300, 248.14, 150),
                ["diagram"] = new SheetRegion(400, 50, 100, 80)
            });

        Assert.False(arranged.CouldRearrangeToFitMeasured);

        // And a sheet with no legend on it at all: both of its slots are rescaled to fit.
        Assert.False(
            SheetLayout.Arrange(SheetLayoutTemplate.Default, new[] { Plan(), Diagram() })
                .CouldRearrangeToFitMeasured);
    }

    /// <summary>
    /// A second pass may not undo a move: the position is the user's and the template does not get
    /// a vote on it (spec 12.3「更新時應保留位置」).
    /// </summary>
    [Fact]
    public void RearrangingToFitMeasuredKeepsThePositionsTheUserMoved()
    {
        var layout = SheetLayout
            .Arrange(
                SheetLayoutTemplate.Default,
                new[] { Plan(), Legend("legend", 248.14) },
                new Dictionary<string, SheetRegion> { ["legend"] = new SheetRegion(400, 300, 248.14, 150) })
            .WithMeasuredRegions(new Dictionary<string, SheetRegion>
            {
                ["legend"] = new SheetRegion(400, 300, 338.028, 150)
            });

        var again = layout.RearrangedToFitMeasured();

        Assert.Equal(SheetSlotPlacement.Manual, again.Slot("legend")!.Placement);
        Assert.Equal(400, again.Slot("legend")!.Region.LeftMm, 3);
        Assert.Equal(300, again.Slot("legend")!.Region.BottomMm, 3);

        // The plan keeps the whole content region: the legend is not stacking down the side column,
        // but it does keep the column back, which is what the overlap it now reports is about.
        Assert.Equal(SheetSlotPlacement.Automatic, again.Slot("plan")!.Placement);
    }

    /// <summary>
    /// Widening stops where the plan would stop being a drawing: the legend that still does not fit
    /// is reported, not given the sheet.
    /// </summary>
    [Fact]
    public void TheSideColumnNeverWidensPastWhatLeavesThePlanALegibleSlot()
    {
        var template = SheetLayoutTemplate.Default;
        var layout = SheetLayout.Arrange(template, new[] { Plan(), Legend("legend", 5000) });

        Assert.True(layout.Slot("plan")!.Region.WidthMm >= template.MinSlotWidthMm);
        Assert.True(layout.Slot("legend")!.Region.WidthMm < 5000);
        Assert.Single(layout.IssuesOf(SheetLayoutIssueKind.DoesNotFit));
    }

    /// <summary>
    /// Content that asks for less than the template reserves does not narrow the column: the legend
    /// is sized against <see cref="SheetLayoutTemplate.SideColumnWidthMm"/> before anything is laid
    /// out, and a column that shrank to the first legend would make that number a lie.
    /// </summary>
    [Fact]
    public void TheSideColumnIsNeverNarrowerThanTheTemplateReserves()
    {
        var template = SheetLayoutTemplate.Default;
        var layout = SheetLayout.Arrange(template, new[] { Plan(), Legend("legend", 40, 40) });

        Assert.Equal(template.SideColumnWidthMm, layout.Slot("legend")!.Region.WidthMm, 6);
    }

    /// <summary>
    /// 驗證清單 C-35: the run announces that the plan lost room and had its scale worked out again,
    /// and it may only say so when that happened. Here it did — the FL2 sheet of 驗證清單 C-29, where
    /// the column really did widen onto the plan's paper.
    /// </summary>
    [Fact]
    public void RearrangingThatTookPaperOffThePlanSaysTheRoomChanged()
    {
        var template = SheetLayoutTemplate.Default;
        var planned = SheetLayout.Arrange(
            template, new[] { Plan(0, 233.294), Legend("legend", 248.14, 155.98), Diagram(0, 75.547) });

        var again = planned
            .WithMeasuredRegions(new Dictionary<string, SheetRegion>
            {
                ["legend"] = new SheetRegion(377.916, 263.439, 338.028, 155.98)
            })
            .RearrangedToFitMeasured();

        Assert.True(again.GivesRescaledContentDifferentRoomThan(planned));
    }

    /// <summary>
    /// 驗證清單 C-35: the same announcement, in the case it would be a lie. The column was already as
    /// wide as leaves the plan one legible slot before anything was measured, so measuring an even
    /// wider legend raises a minimum — a second arrangement really is handed back — and still takes
    /// nothing from the plan. The oversized legend is reported instead
    /// (<see cref="TheSideColumnNeverWidensPastWhatLeavesThePlanALegibleSlot"/>).
    /// </summary>
    [Fact]
    public void RearrangingAgainstAColumnAlreadyAtItsCeilingSaysTheRoomDidNotChange()
    {
        var template = SheetLayoutTemplate.Default;
        var planned = SheetLayout.Arrange(template, new[] { Plan(), Legend("legend", 5000) });
        var column = planned.Slot("legend")!.Region;

        var again = planned
            .WithMeasuredRegions(new Dictionary<string, SheetRegion>
            {
                // Wider than the column it was given, and no taller: the stack cannot shift either.
                ["legend"] = new SheetRegion(column.LeftMm, column.BottomMm, 6000, column.HeightMm)
            })
            .RearrangedToFitMeasured();

        // A minimum was raised, so this is a second arrangement and not the layout handed back.
        Assert.NotSame(planned, again);
        Assert.False(again.GivesRescaledContentDifferentRoomThan(planned));
        Assert.Equal(
            planned.Slot("plan")!.Region.WidthMm,
            again.Slot("plan")!.Region.WidthMm,
            6);
    }

    /// <summary>
    /// An arrangement gives its own rescaled slots exactly the room it gave them, and nothing at all
    /// is not an arrangement to be compared with (驗證清單 C-35).
    /// </summary>
    [Fact]
    public void AnArrangementGivesRescaledContentTheSameRoomAsItself()
    {
        var layout = SheetLayout.Arrange(
            SheetLayoutTemplate.Default, new[] { Plan(), Legend("legend", 248.14), Diagram() });

        Assert.False(layout.GivesRescaledContentDifferentRoomThan(layout));
        Assert.True(layout.GivesRescaledContentDifferentRoomThan(null));
    }

    /// <summary>
    /// Only the slots whose content is scaled to fit are compared: a legend column that widened is
    /// the cause of the question, never the answer to it (<see cref="SheetSlotKinds.IsRescaled"/>,
    /// 驗證清單 C-35).
    /// </summary>
    [Fact]
    public void ALegendColumnThatChangedIsNotRoomTheRescaledContentLost()
    {
        var template = SheetLayoutTemplate.Default.WithPaper(420, 594);
        var narrow = SheetLayout.Arrange(template, new[] { Legend("legend", 100) });
        var wide = SheetLayout.Arrange(template, new[] { Legend("legend", 300) });

        // No plan on this sheet, so the legend takes the whole content region either way — and
        // whatever it did with it, no rescaled slot lost anything.
        Assert.NotEqual(narrow.Slot("legend")!.Request.MinWidthMm, wide.Slot("legend")!.Request.MinWidthMm);
        Assert.False(wide.GivesRescaledContentDifferentRoomThan(narrow));
    }

    [Fact]
    public void AMinimumSizeOnlyEverRises()
    {
        var request = new SheetSlotRequest("legend", SheetSlotKind.Legend, "圖例", 248.14, 155.98);

        Assert.Same(request, request.AtLeast(100, 100));
        Assert.Same(request, request.AtLeast(248.14, 155.98));

        var raised = request.AtLeast(338.028, 100);

        Assert.Equal(338.028, raised.MinWidthMm, 6);
        Assert.Equal(155.98, raised.MinHeightMm, 6);
        Assert.Equal("legend", raised.Key);
        Assert.Equal("圖例", raised.Label);
    }
}
