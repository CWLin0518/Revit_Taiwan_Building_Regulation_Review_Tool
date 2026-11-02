using System;
using System.Collections.Generic;
using System.Linq;
using BuildingRegulationReview.Application.Documentation;
using BuildingRegulationReview.Application.WriteBack;
using Xunit;

namespace BuildingRegulationReview.Core.Tests.Documentation;

/// <summary>
/// P4-T04「重跑不新增重複 Sheet；碰撞／不可放置錯誤可操作」(spec 12.3, spec 12.4). What a second run
/// does to the sheet the first one made: the sheet is found by the package's record and only
/// rewritten when the managed mark says it is the tool's, a viewport is matched by the view it shows,
/// and only the tool's own viewports are ever deleted.
/// </summary>
public sealed class SheetAssemblyPlanTests
{
    private const string DefaultName = "面積配置_1F_防火檢討圖說";
    private const string DefaultNumber = "FR-1F";
    private const string SheetId = "sheet-unique-id";
    private const string PlanViewId = "view-plan";
    private const string SummaryViewId = "view-legend-summary";

    private static readonly SheetSlotRequest PlanSlot =
        new SheetSlotRequest("plan", SheetSlotKind.ReviewPlan, "檢討平面圖");

    private static readonly SheetSlotRequest LegendSlot =
        new SheetSlotRequest("legend.summary", SheetSlotKind.Legend, "圖例");

    private static SheetLayout Layout(params SheetSlotRequest[] requests) =>
        SheetLayout.Arrange(
            SheetLayoutTemplate.Default,
            requests.Length == 0 ? new[] { PlanSlot, LegendSlot } : requests);

    private static Dictionary<string, string?> Views(string? plan = PlanViewId, string? legend = SummaryViewId)
    {
        var views = new Dictionary<string, string?>(StringComparer.Ordinal);
        if (plan is not null) views["plan"] = plan;
        if (legend is not null) views["legend.summary"] = legend;
        return views;
    }

    private static ExistingSheet Sheet(
        IEnumerable<ExistingViewport>? viewports = null,
        bool isManaged = true,
        string name = DefaultName,
        string number = DefaultNumber,
        string? titleBlockName = null,
        string uniqueId = SheetId,
        int? titleBlockCount = null) =>
        new ExistingSheet(uniqueId, name, number, isManaged, titleBlockName, viewports, titleBlockCount);

    /// <summary>A viewport sitting exactly where the layout wants that slot — an idempotent re-run.</summary>
    private static ExistingViewport WhereTheLayoutWantsIt(
        SheetLayout layout,
        string slotKey,
        string viewUniqueId,
        string viewName,
        bool isManaged = true) =>
        new ExistingViewport(viewUniqueId, viewName, layout.Slot(slotKey)!.Region, isManaged);

    [Fact]
    public void A_package_with_no_sheet_yet_creates_one_with_the_default_name_and_number()
    {
        var layout = Layout();

        var plan = SheetAssemblyPlan.Build(layout, DefaultName, DefaultNumber, Views());

        Assert.NotNull(plan.Sheet);
        Assert.Equal(SheetChange.Create, plan.Sheet!.Change);
        Assert.Equal(DefaultName, plan.Sheet.Name);
        Assert.Equal(DefaultNumber, plan.Sheet.Number);
        Assert.Null(plan.Sheet.UniqueId);
        Assert.Equal(2, plan.CountOf(SheetChange.Create));
        Assert.All(plan.ViewportSteps, step => Assert.Equal(SheetChange.Create, step.Change));
        Assert.False(plan.IsEmpty);
        Assert.True(plan.RequiresPackageUpdate);
        Assert.Null(plan.ForgottenSheetUniqueId);
        Assert.Empty(plan.ManualActions);
        Assert.Contains("建立圖紙", plan.Summary);
        Assert.Contains("新增視埠 2 個", plan.Summary);

        // 驗證清單 C-33: this sentence is carried into the result's 註記, where it is read beside
        // steps that did happen — so it has to say that it is a plan. A run that was undone would
        // otherwise be describing a sheet and three viewports the user cannot find.
        Assert.StartsWith("本次計畫：", plan.Summary, StringComparison.Ordinal);
    }

    /// <summary>
    /// 驗證清單 C-33: the blocked wording is already in the right voice — it says what will not
    /// happen — so it keeps it rather than being prefixed into「本次計畫：…這次不建立也不更新圖紙。」
    /// </summary>
    [Fact]
    public void A_plan_that_cannot_run_says_so_without_calling_itself_a_plan()
    {
        var layout = SheetLayout.Arrange(
            SheetLayoutTemplate.Default,
            new[] { new SheetSlotRequest("plan", SheetSlotKind.ReviewPlan, "檢討平面圖", 2000, 2000) });
        Assert.False(layout.CanBePlaced, "這個排版必須是放不下的，後面的斷言才有意義");

        var plan = SheetAssemblyPlan.Build(layout, DefaultName, DefaultNumber, Views());

        Assert.True(plan.BlockedByLayout);
        Assert.Equal("圖紙排版有必須先處理的問題，這次不建立也不更新圖紙。", plan.Summary);
    }

    [Fact]
    public void A_new_sheet_steps_aside_names_and_numbers_the_project_already_uses()
    {
        var plan = SheetAssemblyPlan.Build(
            Layout(),
            DefaultName,
            DefaultNumber,
            Views(),
            isNameTaken: name => string.Equals(name, DefaultName, StringComparison.Ordinal),
            isNumberTaken: number => string.Equals(number, DefaultNumber, StringComparison.Ordinal));

        // Two predicates because Revit treats the two differently: a duplicate name is allowed and a
        // duplicate number is refused outright.
        Assert.Equal(DefaultName + " (2)", plan.Sheet!.Name);
        Assert.Equal(DefaultNumber + " (2)", plan.Sheet.Number);
    }

    [Fact]
    public void A_new_sheet_is_created_with_the_title_block_the_choice_decided_on()
    {
        var choice = SheetTitleBlockChoice.Decide("A1 圖框", new[] { new SheetTitleBlockOption("A1 圖框") });

        var plan = SheetAssemblyPlan.Build(Layout(), DefaultName, DefaultNumber, Views(), titleBlock: choice);

        Assert.Equal("A1 圖框", plan.Sheet!.TitleBlockTypeName);
        Assert.Empty(plan.ManualActions);
    }

    [Fact]
    public void A_new_sheet_leaves_the_title_block_to_the_adapter_when_the_choice_did_not_pick_one()
    {
        var choice = SheetTitleBlockChoice.Decide(null, new[] { new SheetTitleBlockOption("A1 圖框") });

        var plan = SheetAssemblyPlan.Build(Layout(), DefaultName, DefaultNumber, Views(), titleBlock: choice);

        Assert.True(choice.AdapterPicks);
        Assert.Null(plan.Sheet!.TitleBlockTypeName);
    }

    [Fact]
    public void A_view_this_run_creates_has_no_unique_id_yet()
    {
        var layout = Layout();

        // The legend is created by the same run that places it, so at planning time it has no
        // UniqueId — the adapter fills it in after creating the view, as it does for the legend's own
        // Create step.
        var plan = SheetAssemblyPlan.Build(layout, DefaultName, DefaultNumber, Views(legend: null));

        var legend = plan.ViewportSteps.Single(step => string.Equals(step.SlotKey, "legend.summary", StringComparison.Ordinal));
        Assert.Equal(SheetChange.Create, legend.Change);
        Assert.Null(legend.ViewUniqueId);

        var planStep = plan.ViewportSteps.Single(step => string.Equals(step.SlotKey, "plan", StringComparison.Ordinal));
        Assert.Equal(PlanViewId, planStep.ViewUniqueId);
    }

    [Fact]
    public void A_second_run_with_everything_in_place_changes_nothing()
    {
        var layout = Layout();
        var existing = Sheet(new[]
        {
            WhereTheLayoutWantsIt(layout, "plan", PlanViewId, "1F 防火區劃檢討"),
            WhereTheLayoutWantsIt(layout, "legend.summary", SummaryViewId, DefaultName + "圖例")
        });

        var plan = SheetAssemblyPlan.Build(layout, DefaultName, DefaultNumber, Views(), SheetId, existing);

        Assert.Equal(SheetChange.Unchanged, plan.Sheet!.Change);
        Assert.Equal(SheetId, plan.Sheet.UniqueId);
        Assert.All(plan.ViewportSteps, step => Assert.Equal(SheetChange.Unchanged, step.Change));
        Assert.True(plan.IsEmpty);
        Assert.False(plan.RequiresPackageUpdate);
        Assert.Contains("內容未變更", plan.Summary);
    }

    [Fact]
    public void An_existing_sheet_keeps_the_name_and_number_it_has_now()
    {
        var layout = Layout();
        var existing = Sheet(
            new[] { WhereTheLayoutWantsIt(layout, "plan", PlanViewId, "1F 防火區劃檢討") },
            name: "一樓防火檢討（業主改過的名字）",
            number: "A-101");

        var plan = SheetAssemblyPlan.Build(layout, DefaultName, DefaultNumber, Views(legend: null), SheetId, existing);

        // Spec 10.5 item 5: found by UniqueId, so a sheet the user renamed is still this package's
        // sheet and keeps its name. The default name only ever applies at creation.
        Assert.Equal("一樓防火檢討（業主改過的名字）", plan.Sheet!.Name);
        Assert.Equal("A-101", plan.Sheet.Number);
    }

    [Fact]
    public void A_viewport_that_is_not_where_the_layout_wants_it_is_moved()
    {
        var layout = Layout();
        var wanted = layout.Slot("plan")!.Region;
        var existing = Sheet(new[]
        {
            new ExistingViewport(PlanViewId, "1F 防火區劃檢討", wanted.CenteredAt(wanted.CenterXMm + 40, wanted.CenterYMm), true),
            WhereTheLayoutWantsIt(layout, "legend.summary", SummaryViewId, "圖例")
        });

        var plan = SheetAssemblyPlan.Build(layout, DefaultName, DefaultNumber, Views(), SheetId, existing);

        var step = plan.ViewportSteps.Single(candidate => string.Equals(candidate.SlotKey, "plan", StringComparison.Ordinal));
        Assert.Equal(SheetChange.Update, step.Change);
        Assert.Equal(wanted.CenterXMm, step.CenterXMm, 6);
        Assert.Equal(wanted.CenterYMm, step.CenterYMm, 6);

        // The sheet itself is never rewritten, so what Update means on the sheet row is spec 12.3's
        // 更新受管理內容: something on it changes.
        Assert.Equal(SheetChange.Update, plan.Sheet!.Change);
        Assert.False(plan.IsEmpty);
        Assert.False(plan.RequiresPackageUpdate);
        Assert.Contains("移動視埠 1 個", plan.Summary);
    }

    [Fact]
    public void A_position_the_user_moved_and_the_layout_kept_is_left_alone()
    {
        // The box the user dragged the legend to, read back off the sheet: inside the paper, clear
        // of the plan column and clear of the title block strip, so the layout keeps it with
        // nothing to report.
        var moved = new SheetRegion(423, 60, 240, 120);

        // Where a kept manual position comes from (spec 12.3「若人工移動過 Viewport，更新時應保留
        // 位置」): Arrange has already decided it, so the plan never asks who moved anything.
        var layout = SheetLayout.Arrange(
            SheetLayoutTemplate.Default,
            new[] { PlanSlot, LegendSlot },
            new Dictionary<string, SheetRegion> { ["legend.summary"] = moved });

        var existing = Sheet(new[]
        {
            WhereTheLayoutWantsIt(layout, "plan", PlanViewId, "1F 防火區劃檢討"),
            new ExistingViewport(SummaryViewId, "圖例", moved, true)
        });

        var plan = SheetAssemblyPlan.Build(layout, DefaultName, DefaultNumber, Views(), SheetId, existing);

        Assert.Equal(SheetSlotPlacement.Manual, layout.Slot("legend.summary")!.Placement);
        Assert.All(plan.ViewportSteps, step => Assert.Equal(SheetChange.Unchanged, step.Change));
        Assert.True(plan.IsEmpty);
    }

    [Fact]
    public void A_leftover_viewport_of_the_tools_own_is_removed()
    {
        var layout = Layout();
        var existing = Sheet(new[]
        {
            WhereTheLayoutWantsIt(layout, "plan", PlanViewId, "1F 防火區劃檢討"),
            new ExistingViewport("view-stale-legend", "上一次的圖例", new SheetRegion(300, 300, 100, 60), true)
        });

        var plan = SheetAssemblyPlan.Build(layout, DefaultName, DefaultNumber, Views(legend: null), SheetId, existing);

        var removal = plan.ViewportSteps.Single(step => step.Change == SheetChange.Remove);
        Assert.Equal("上一次的圖例", removal.Label);
        Assert.Equal("view-stale-legend", removal.ViewUniqueId);
        Assert.Null(removal.SlotKey);
        Assert.Equal(SheetChange.Update, plan.Sheet!.Change);
        Assert.Contains("刪除多餘的視埠 1 個", plan.Summary);
    }

    [Fact]
    public void Somebody_elses_viewport_is_never_removed_and_is_reported_when_it_is_in_the_way()
    {
        var layout = Layout();
        var covered = layout.Slot("plan")!.Region;
        var existing = Sheet(new[] { new ExistingViewport("view-theirs", "結構平面圖", covered, isManaged: false) });

        var plan = SheetAssemblyPlan.Build(layout, DefaultName, DefaultNumber, Views(), SheetId, existing);

        Assert.Equal(0, plan.CountOf(SheetChange.Remove));

        var issue = Assert.Single(plan.Layout.IssuesOf(SheetLayoutIssueKind.Overlap));
        Assert.Contains("結構平面圖", issue.Message);
        Assert.Contains("不是本工具放的", issue.Message);
        Assert.Equal(new[] { "plan" }, issue.SlotKeys);

        // A warning, not a block: the tool will not move or delete it, so blocking would leave the
        // only way forward running through somebody else's drawing.
        Assert.False(issue.IsBlocking);
        Assert.True(plan.Layout.CanBePlaced);
        Assert.False(plan.BlockedByLayout);
    }

    [Fact]
    public void Somebody_elses_viewport_out_of_the_way_is_not_mentioned_at_all()
    {
        var layout = Layout();
        var existing = Sheet(new[]
        {
            WhereTheLayoutWantsIt(layout, "plan", PlanViewId, "1F 防火區劃檢討"),
            WhereTheLayoutWantsIt(layout, "legend.summary", SummaryViewId, "圖例"),
            new ExistingViewport("view-theirs", "結構平面圖", new SheetRegion(0, 0, 6, 6), isManaged: false)
        });

        var plan = SheetAssemblyPlan.Build(layout, DefaultName, DefaultNumber, Views(), SheetId, existing);

        Assert.Empty(plan.Layout.Issues);
        Assert.True(plan.IsEmpty);
    }

    [Fact]
    public void A_viewport_somebody_else_placed_of_this_runs_own_view_is_used_rather_than_duplicated()
    {
        var layout = Layout();
        var existing = Sheet(new[]
        {
            // Revit places a view on a sheet once, so a viewport of the package's own legend is the
            // viewport this run has to use, whoever placed it. The mark governs deletion only.
            WhereTheLayoutWantsIt(layout, "plan", PlanViewId, "1F 防火區劃檢討", isManaged: false),
            WhereTheLayoutWantsIt(layout, "legend.summary", SummaryViewId, "圖例")
        });

        var plan = SheetAssemblyPlan.Build(layout, DefaultName, DefaultNumber, Views(), SheetId, existing);

        Assert.Equal(0, plan.CountOf(SheetChange.Create));
        Assert.Equal(0, plan.CountOf(SheetChange.Remove));
        Assert.All(plan.ViewportSteps, step => Assert.Equal(SheetChange.Unchanged, step.Change));
        Assert.Empty(plan.ManualActions);
    }

    [Fact]
    public void A_sheet_the_record_points_at_that_is_not_the_tools_is_left_alone()
    {
        var layout = Layout();
        var existing = Sheet(isManaged: false, name: "業主自己的一樓平面", number: "A-101");

        var plan = SheetAssemblyPlan.Build(layout, DefaultName, DefaultNumber, Views(), SheetId, existing);

        // ARCHITECTURE §6.2.3: the record says which sheet, the mark says whether it is the tool's.
        // A stale record must not turn into a rewrite of somebody else's drawing.
        Assert.Equal(SheetChange.Create, plan.Sheet!.Change);
        Assert.Equal(DefaultName, plan.Sheet.Name);
        Assert.Equal(SheetId, plan.ForgottenSheetUniqueId);
        Assert.True(plan.RequiresPackageUpdate);

        var manual = Assert.Single(plan.ManualActions);
        Assert.Contains("業主自己的一樓平面", manual.Reason);
        Assert.Contains("沒有本工具的標記", manual.Reason);
        Assert.Equal(SheetTitleBlockChoice.Subject, manual.Subject);
    }

    [Fact]
    public void A_sheet_the_user_deleted_is_created_again_and_forgotten_without_a_warning()
    {
        var plan = SheetAssemblyPlan.Build(Layout(), DefaultName, DefaultNumber, Views(), SheetId);

        Assert.Equal(SheetChange.Create, plan.Sheet!.Change);
        Assert.Equal(SheetId, plan.ForgottenSheetUniqueId);
        Assert.Empty(plan.ManualActions);
        Assert.True(plan.RequiresPackageUpdate);
        Assert.Contains("工作包記得的圖紙已不存在", plan.Summary);
    }

    [Fact]
    public void A_sheet_found_by_its_mark_while_the_record_pointed_elsewhere_replaces_the_record()
    {
        var layout = Layout();
        var existing = Sheet(
            new[]
            {
                WhereTheLayoutWantsIt(layout, "plan", PlanViewId, "1F 防火區劃檢討"),
                WhereTheLayoutWantsIt(layout, "legend.summary", SummaryViewId, "圖例")
            },
            uniqueId: "sheet-found-by-mark");

        var plan = SheetAssemblyPlan.Build(layout, DefaultName, DefaultNumber, Views(), SheetId, existing);

        Assert.Equal(SheetChange.Unchanged, plan.Sheet!.Change);
        Assert.Equal("sheet-found-by-mark", plan.Sheet.UniqueId);
        Assert.Equal(SheetId, plan.ForgottenSheetUniqueId);
        Assert.True(plan.RequiresPackageUpdate);
        Assert.False(plan.IsEmpty);
    }

    [Fact]
    public void A_sheet_found_by_its_mark_with_no_record_at_all_is_adopted_and_recorded()
    {
        var layout = Layout();
        var existing = Sheet(new[]
        {
            WhereTheLayoutWantsIt(layout, "plan", PlanViewId, "1F 防火區劃檢討"),
            WhereTheLayoutWantsIt(layout, "legend.summary", SummaryViewId, "圖例")
        });

        var plan = SheetAssemblyPlan.Build(layout, DefaultName, DefaultNumber, Views(), existing: existing);

        Assert.Equal(SheetChange.Unchanged, plan.Sheet!.Change);
        Assert.Null(plan.ForgottenSheetUniqueId);
        Assert.True(plan.RequiresPackageUpdate);
    }

    [Fact]
    public void A_layout_that_cannot_be_placed_plans_nothing_and_does_not_report_itself_as_empty()
    {
        var layout = Layout(new SheetSlotRequest("plan", SheetSlotKind.ReviewPlan, "檢討平面圖", 2000, 2000));
        Assert.False(layout.CanBePlaced);

        var plan = SheetAssemblyPlan.Build(layout, DefaultName, DefaultNumber, Views(legend: null), SheetId);

        Assert.True(plan.BlockedByLayout);
        Assert.Null(plan.Sheet);
        Assert.Empty(plan.ViewportSteps);

        // The A-3 lesson: "no steps" must not read as "the project already says the right thing".
        Assert.False(plan.IsEmpty);
        Assert.Contains("不建立也不更新圖紙", plan.Summary);

        // A sheet the user deleted is gone whether or not the layout works out, so the package still
        // stops pointing at it.
        Assert.Equal(SheetId, plan.ForgottenSheetUniqueId);
        Assert.True(plan.RequiresPackageUpdate);
    }

    [Fact]
    public void An_existing_sheet_keeps_a_title_block_that_is_not_the_one_the_settings_ask_for_and_says_so()
    {
        var layout = Layout();
        var choice = SheetTitleBlockChoice.Decide(
            "A1 圖框",
            new[] { new SheetTitleBlockOption("A1 圖框"), new SheetTitleBlockOption("A3 圖框") });
        var existing = Sheet(
            new[]
            {
                WhereTheLayoutWantsIt(layout, "plan", PlanViewId, "1F 防火區劃檢討"),
                WhereTheLayoutWantsIt(layout, "legend.summary", SummaryViewId, "圖例")
            },
            titleBlockName: "A3 圖框");

        var plan = SheetAssemblyPlan.Build(layout, DefaultName, DefaultNumber, Views(), SheetId, existing, choice);

        Assert.Null(plan.Sheet!.TitleBlockTypeName);
        var manual = Assert.Single(plan.ManualActions);
        Assert.Contains("A3 圖框", manual.Reason);
        Assert.Contains("A1 圖框", manual.Reason);

        // And a plan that has something to say is not an empty one, even with no step to carry out.
        Assert.False(plan.IsEmpty);
    }

    [Fact]
    public void An_existing_sheet_with_no_title_block_at_all_says_that_instead()
    {
        var layout = Layout();
        var choice = SheetTitleBlockChoice.Decide("A1 圖框", new[] { new SheetTitleBlockOption("A1 圖框") });
        var existing = Sheet(new[] { WhereTheLayoutWantsIt(layout, "plan", PlanViewId, "1F 防火區劃檢討") });

        var plan = SheetAssemblyPlan.Build(layout, DefaultName, DefaultNumber, Views(legend: null), SheetId, existing, choice);

        var manual = Assert.Single(plan.ManualActions);
        Assert.Contains("沒有圖框", manual.Reason);
        Assert.Contains("A1 圖框", manual.Reason);

        Assert.Equal(0, existing.TitleBlockCount);
    }

    [Fact]
    public void A_sheet_the_adapter_could_not_name_a_title_block_for_is_not_called_one_without_a_title_block()
    {
        var layout = Layout();
        var choice = SheetTitleBlockChoice.Decide("A1 圖框", new[] { new SheetTitleBlockOption("A1 圖框") });

        // Two different title blocks on one sheet: RevitTitleBlockCatalog.OnSheet gives no name,
        // because any single one would be a guess — but it does say there are two.
        var existing = Sheet(
            new[] { WhereTheLayoutWantsIt(layout, "plan", PlanViewId, "1F 防火區劃檢討") },
            titleBlockName: null,
            titleBlockCount: 2);

        var plan = SheetAssemblyPlan.Build(layout, DefaultName, DefaultNumber, Views(legend: null), SheetId, existing, choice);

        var manual = Assert.Single(plan.ManualActions);

        // Telling somebody a sheet has no title block when it has two is advice to add a third.
        Assert.DoesNotContain("沒有圖框", manual.Reason);
        Assert.Contains("2 個不同的圖框", manual.Reason);
        Assert.Contains("無法判斷", manual.Reason);
        Assert.Contains("沿用既有的圖框", manual.Reason);
    }

    [Fact]
    public void A_title_block_count_follows_the_name_when_the_caller_does_not_give_one()
    {
        // The count is only interesting when it disagrees with the name, so a caller that knows a
        // name need not also count: one name means one title block.
        Assert.Equal(1, Sheet(titleBlockName: "A1 圖框").TitleBlockCount);
        Assert.Equal(0, Sheet(titleBlockName: null).TitleBlockCount);
        Assert.Equal(3, Sheet(titleBlockName: null, titleBlockCount: 3).TitleBlockCount);
        Assert.Throws<ArgumentOutOfRangeException>(() => Sheet(titleBlockCount: -1));
    }

    [Fact]
    public void An_existing_sheet_with_the_title_block_the_settings_ask_for_says_nothing()
    {
        var layout = Layout(PlanSlot);
        var choice = SheetTitleBlockChoice.Decide("A1 圖框", new[] { new SheetTitleBlockOption("A1 圖框") });
        var existing = Sheet(
            new[] { WhereTheLayoutWantsIt(layout, "plan", PlanViewId, "1F 防火區劃檢討") },
            titleBlockName: "A1 圖框");

        var plan = SheetAssemblyPlan.Build(layout, DefaultName, DefaultNumber, Views(legend: null), SheetId, existing, choice);

        Assert.Empty(plan.ManualActions);
        Assert.True(plan.IsEmpty);
    }

    [Fact]
    public void An_existing_sheet_is_not_asked_about_a_title_block_the_adapter_picks()
    {
        var layout = Layout();
        var choice = SheetTitleBlockChoice.Decide(null, new[] { new SheetTitleBlockOption("A1 圖框") });
        var existing = Sheet(
            new[] { WhereTheLayoutWantsIt(layout, "plan", PlanViewId, "1F 防火區劃檢討") },
            titleBlockName: "A3 圖框");

        var plan = SheetAssemblyPlan.Build(layout, DefaultName, DefaultNumber, Views(legend: null), SheetId, existing, choice);

        // With the adapter picking there is nothing for the sheet's title block to disagree with.
        Assert.Empty(plan.ManualActions);
    }

    [Fact]
    public void A_project_with_no_title_block_leaves_an_existing_sheet_unquestioned()
    {
        var layout = Layout();
        var choice = SheetTitleBlockChoice.Decide("A1 圖框");
        var existing = Sheet(new[] { WhereTheLayoutWantsIt(layout, "plan", PlanViewId, "1F 防火區劃檢討") });

        var plan = SheetAssemblyPlan.Build(layout, DefaultName, DefaultNumber, Views(legend: null), SheetId, existing, choice);

        Assert.Equal(SheetTitleBlockResolution.None, choice.Resolution);
        Assert.True(choice.HasWarnings);

        // The choice's own warning is the one that gets shown (a caller shows both lists together);
        // the plan does not add a second sentence about the same thing.
        Assert.Empty(plan.ManualActions);
    }

    [Fact]
    public void The_leftovers_are_removed_in_the_order_the_adapter_read_them()
    {
        var layout = Layout();
        var existing = Sheet(new[]
        {
            new ExistingViewport("view-stale-a", "舊圖例 A", new SheetRegion(300, 300, 80, 40), true),
            WhereTheLayoutWantsIt(layout, "plan", PlanViewId, "1F 防火區劃檢討"),
            new ExistingViewport("view-stale-b", "舊圖例 B", new SheetRegion(300, 200, 80, 40), true)
        });

        var plan = SheetAssemblyPlan.Build(layout, DefaultName, DefaultNumber, Views(legend: null), SheetId, existing);

        Assert.Equal(
            new[] { "舊圖例 A", "舊圖例 B" },
            plan.ViewportSteps.Where(step => step.Change == SheetChange.Remove).Select(step => step.Label));
    }

    [Fact]
    public void The_same_view_in_two_slots_is_refused_rather_than_planned()
    {
        var views = new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["plan"] = PlanViewId,
            ["legend.summary"] = PlanViewId
        };

        // Revit places a view on a sheet once; planning two viewports of it would fail halfway
        // through, having already created one of them.
        Assert.Throws<ArgumentException>(() => SheetAssemblyPlan.Build(Layout(), DefaultName, DefaultNumber, views));
    }

    [Fact]
    public void The_same_viewport_read_twice_is_one_viewport()
    {
        var layout = Layout(PlanSlot);
        var existing = Sheet(new[]
        {
            WhereTheLayoutWantsIt(layout, "plan", PlanViewId, "1F 防火區劃檢討"),
            WhereTheLayoutWantsIt(layout, "plan", PlanViewId, "1F 防火區劃檢討")
        });

        Assert.Single(existing.Viewports);

        var plan = SheetAssemblyPlan.Build(layout, DefaultName, DefaultNumber, Views(legend: null), SheetId, existing);

        Assert.Single(plan.ViewportSteps);
    }

    [Fact]
    public void A_sheet_step_needs_what_it_is_about()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new SheetStep(SheetChange.Remove, DefaultName, DefaultNumber, SheetId));
        Assert.Throws<ArgumentException>(() => new SheetStep(SheetChange.Create, DefaultName, DefaultNumber, SheetId));
        Assert.Throws<ArgumentException>(() => new SheetStep(SheetChange.Update, DefaultName, DefaultNumber));
        Assert.Throws<ArgumentException>(() => new SheetStep(SheetChange.Create, " ", DefaultNumber));
        Assert.Throws<ArgumentException>(() => new SheetStep(SheetChange.Create, DefaultName, " "));

        // A title block is chosen when the sheet is created and never afterwards.
        Assert.Throws<ArgumentException>(() => new SheetStep(SheetChange.Update, DefaultName, DefaultNumber, SheetId, "A1 圖框"));
    }

    [Fact]
    public void A_viewport_step_needs_what_it_is_about()
    {
        Assert.Throws<ArgumentException>(() => new ViewportStep(SheetChange.Remove, "圖例", SheetRegion.Empty, "legend.summary", SummaryViewId));
        Assert.Throws<ArgumentException>(() => new ViewportStep(SheetChange.Remove, "圖例", SheetRegion.Empty));
        Assert.Throws<ArgumentException>(() => new ViewportStep(SheetChange.Update, "圖例", SheetRegion.Empty, "legend.summary"));
        Assert.Throws<ArgumentException>(() => new ViewportStep(SheetChange.Unchanged, "圖例", SheetRegion.Empty, viewUniqueId: SummaryViewId));
        Assert.Throws<ArgumentException>(() => new ViewportStep(SheetChange.Create, " ", SheetRegion.Empty, "legend.summary"));

        // Create is the one step that may not know its view yet.
        var created = new ViewportStep(SheetChange.Create, "圖例", SheetRegion.Empty, "legend.summary");
        Assert.Null(created.ViewUniqueId);
    }

    [Fact]
    public void An_existing_sheet_and_viewport_are_identified_by_something()
    {
        Assert.Throws<ArgumentException>(() => new ExistingSheet(" ", DefaultName, DefaultNumber, true));
        Assert.Throws<ArgumentException>(() => new ExistingSheet(SheetId, " ", DefaultNumber, true));
        Assert.Throws<ArgumentException>(() => new ExistingSheet(SheetId, DefaultName, " ", true));
        Assert.Throws<ArgumentException>(() => new ExistingViewport(" ", "圖例", SheetRegion.Empty, true));
        Assert.Throws<ArgumentException>(() => new ExistingViewport(SummaryViewId, " ", SheetRegion.Empty, true));
    }

    [Fact]
    public void The_plan_insists_on_a_layout_and_on_something_to_call_a_new_sheet()
    {
        Assert.Throws<ArgumentNullException>(() => SheetAssemblyPlan.Build(null!, DefaultName, DefaultNumber));
        Assert.Throws<ArgumentException>(() => SheetAssemblyPlan.Build(Layout(), " ", DefaultNumber));
        Assert.Throws<ArgumentException>(() => SheetAssemblyPlan.Build(Layout(), DefaultName, " "));
    }

    [Theory]
    [InlineData(SheetChange.Create, "新增")]
    [InlineData(SheetChange.Update, "更新")]
    [InlineData(SheetChange.Unchanged, "不變")]
    [InlineData(SheetChange.Remove, "刪除")]
    public void Every_change_has_a_word_of_its_own(SheetChange change, string expected)
    {
        Assert.Equal(expected, SheetChangeText.Describe(change));
    }

    [Fact]
    public void An_unknown_change_is_refused_rather_than_printed_blank()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => SheetChangeText.Describe((SheetChange)99));
    }

    [Fact]
    public void The_steps_say_what_they_are_in_the_words_the_preview_uses()
    {
        var sheet = new SheetStep(SheetChange.Create, DefaultName, DefaultNumber);
        Assert.Equal("新增 圖紙「" + DefaultName + "」（圖號 " + DefaultNumber + "）", sheet.Text);

        var viewport = new ViewportStep(SheetChange.Remove, "舊圖例", SheetRegion.Empty, viewUniqueId: SummaryViewId);
        Assert.Equal("刪除 視埠「舊圖例」", viewport.Text);
    }
}
