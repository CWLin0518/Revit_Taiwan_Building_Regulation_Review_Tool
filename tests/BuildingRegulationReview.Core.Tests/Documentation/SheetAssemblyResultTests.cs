using System;
using System.Collections.Generic;
using System.Linq;
using BuildingRegulationReview.Application.Documentation;
using BuildingRegulationReview.Application.WriteBack;
using BuildingRegulationReview.Domain.ReviewPackages;
using Xunit;

namespace BuildingRegulationReview.Core.Tests.Documentation;

/// <summary>
/// P4-T04「每個有效工作包可產生或更新一張 Sheet；重跑不新增重複 Sheet」(spec 12.3, spec 12.4) as the run
/// reports it. Four endings, and what each one is allowed to say: a finished run, a <c>dryRun</c>
/// that changed nothing, a run undone, and a run that never started.
/// </summary>
/// <remarks>
/// The distinction the tests spend most of their assertions on is <c>RolledBack</c> against
/// <c>Stopped</c>, because telling a user「已全部復原」about a run that never touched the model sends
/// them looking for changes that were never made. The adapter that does the touching is verified on a
/// real model (驗證清單 V-38); everything asserted here runs with no Revit open.
/// </remarks>
public sealed class SheetAssemblyResultTests
{
    private static readonly Guid PackageId = Guid.Parse("8f2e6d41-5a7c-4b19-9e03-2c6d8b1a4f55");

    private const string SheetId = "sheet-unique-id";
    private const string PlanViewId = "view-plan";
    private const string SummaryViewId = "view-legend-summary";

    private static readonly SheetSlotRequest PlanSlot =
        new SheetSlotRequest("plan", SheetSlotKind.ReviewPlan, "檢討平面圖");

    private static readonly SheetSlotRequest LegendSlot =
        new SheetSlotRequest("legend.summary", SheetSlotKind.Legend, "圖例");

    private static Dictionary<string, string?> Views() => new Dictionary<string, string?>(StringComparer.Ordinal)
    {
        ["plan"] = PlanViewId,
        ["legend.summary"] = SummaryViewId
    };

    /// <summary>A plan for a package with no sheet yet: create the sheet and both viewports.</summary>
    private static SheetAssemblyPlan Plan() => SheetAssemblyPlan.Build(
        SheetLayout.Arrange(SheetLayoutTemplate.Default, new[] { PlanSlot, LegendSlot }),
        "面積配置_1F_防火檢討圖說",
        "FR-1F",
        Views());

    /// <summary>
    /// A plan nothing can be done with: the plan view asks for more paper than an A1 sheet has, so
    /// the layout has a blocking issue and the plan has no steps at all.
    /// </summary>
    private static SheetAssemblyPlan BlockedPlan()
    {
        var layout = SheetLayout.Arrange(
            SheetLayoutTemplate.Default,
            new[] { new SheetSlotRequest("plan", SheetSlotKind.ReviewPlan, "檢討平面圖", 2000, 2000) });

        Assert.False(layout.CanBePlaced, "這個排版必須是放不下的，後面的斷言才有意義");

        return SheetAssemblyPlan.Build(
            layout,
            "面積配置_1F_防火檢討圖說",
            "FR-1F",
            new Dictionary<string, string?>(StringComparer.Ordinal) { ["plan"] = PlanViewId });
    }

    /// <summary>
    /// A plan carrying a 需人工處理 item of its own: the sheet the package remembers turned out not to
    /// be the tool's, so it is left alone and a new one is created.
    /// </summary>
    private static SheetAssemblyPlan PlanWithManualAction()
    {
        var plan = SheetAssemblyPlan.Build(
            SheetLayout.Arrange(SheetLayoutTemplate.Default, new[] { PlanSlot, LegendSlot }),
            "面積配置_1F_防火檢討圖說",
            "FR-1F",
            Views(),
            SheetId,
            new ExistingSheet(SheetId, "業主自己的一樓平面", "A-101", isManaged: false));

        Assert.NotEmpty(plan.ManualActions);
        return plan;
    }

    private static SheetAssemblyResult.Builder Builder(SheetAssemblyPlan? plan = null) =>
        new SheetAssemblyResult.Builder(PackageId, plan ?? Plan());

    private static ReviewPackage Package(string? sheetUniqueId = null)
    {
        var package = new ReviewPackage(PackageId, "floor-plan", "level-1", "area-scheme", "area-plan");
        return sheetUniqueId is null ? package : package.WithSheet(sheetUniqueId);
    }

    [Fact]
    public void A_builder_cannot_be_made_without_a_package_or_a_plan()
    {
        var plan = Plan();

        Assert.Throws<ArgumentException>(() => new SheetAssemblyResult.Builder(Guid.Empty, plan));
        Assert.Throws<ArgumentNullException>(() => new SheetAssemblyResult.Builder(PackageId, null!));
    }

    [Fact]
    public void A_builder_starts_from_the_plan_so_its_summary_and_manual_actions_cannot_be_dropped()
    {
        // ARCHITECTURE §6.2.4 wants the plan's 需人工處理 items and the layout's warnings shown
        // together. Seeding them here is what stops a caller showing one list and not the other.
        var plan = BlockedPlan();
        Assert.NotEmpty(plan.Layout.Issues);

        var result = Builder(plan).Stopped("排版有必須先處理的問題");

        Assert.Contains(plan.Summary, result.Notes);
        foreach (var issue in plan.Layout.Issues) Assert.Contains(issue.Text, result.Notes);

        // And a plan whose own 需人工處理 items are the ones that must not be lost.
        var withManual = PlanWithManualAction();
        var carried = Builder(withManual).Complete();

        Assert.Equal(
            withManual.ManualActions.Select(action => action.Text),
            carried.ManualActions.Select(action => action.Text));
    }

    [Fact]
    public void A_builder_carries_the_plans_answer_about_saving_the_package()
    {
        var plan = Plan();
        Assert.True(plan.RequiresPackageUpdate, "沒有圖紙的工作包做完一定要回寫");

        var result = Builder(plan).Complete();

        Assert.True(
            result.RequiresPackageUpdate,
            "呼叫端不該為了知道要不要存工作包而留著計畫");
    }

    [Fact]
    public void A_finished_run_reports_the_sheet_it_is_on_and_counts_what_it_did()
    {
        var builder = Builder();
        builder.Sheet(SheetId, created: true);
        builder.Did(SheetChange.Create, "圖紙「面積配置_1F_防火檢討圖說」");
        builder.Did(SheetChange.Create, "視埠「檢討平面圖」");
        builder.Did(SheetChange.Unchanged, "視埠「圖例」");
        builder.Did(SheetChange.Remove, "多餘的視埠「舊圖例」");

        var result = builder.Complete();

        Assert.True(result.IsComplete);
        Assert.False(result.IsPreview);
        Assert.False(result.IsRolledBack);
        Assert.False(result.IsStopped);
        Assert.Null(result.FatalError);
        Assert.Equal(PackageId, result.PackageId);
        Assert.Equal(SheetId, result.SheetUniqueId);
        Assert.True(result.SheetCreated);

        Assert.Equal(2, result.CountOf(SheetChange.Create));
        Assert.Equal(1, result.CountOf(SheetChange.Unchanged));
        Assert.Equal(1, result.CountOf(SheetChange.Remove));
        Assert.Equal(0, result.CountOf(SheetChange.Update));
        Assert.Equal(0, result.FailedCount);
        Assert.Empty(result.Problems);

        Assert.Contains("建立圖紙與視埠 2 項", result.Summary);
        Assert.Contains("刪除多餘的視埠 1 項", result.Summary);
        Assert.Contains("未變更 1 項", result.Summary);
        Assert.DoesNotContain("試算", result.Summary);
    }

    [Fact]
    public void A_step_Revit_refused_is_counted_as_failed_and_never_as_done()
    {
        var builder = Builder();
        builder.Sheet(SheetId, created: false);
        builder.Did(SheetChange.Update, "視埠「檢討平面圖」");
        builder.Failed(SheetChange.Create, "視埠「圖例」", "Revit 不接受把這個視圖放到圖紙上");

        Assert.Equal(1, builder.FailureCount);

        var result = builder.Complete();

        Assert.False(result.IsComplete, "有步驟失敗就不算做完");
        Assert.Equal(1, result.CountOf(SheetChange.Update));
        Assert.Equal(0, result.CountOf(SheetChange.Create));
        Assert.Equal(1, result.FailedCount);

        var problem = Assert.Single(result.Problems);
        Assert.False(problem.Succeeded);
        Assert.Equal("無法新增視埠「圖例」：Revit 不接受把這個視圖放到圖紙上", problem.Text);
        Assert.Contains("失敗 1 項", result.Summary);
    }

    [Fact]
    public void A_preview_says_the_model_did_not_change_and_hands_out_no_sheet_id()
    {
        var builder = Builder();
        builder.Sheet(SheetId, created: true);
        builder.Did(SheetChange.Create, "視埠「檢討平面圖」");

        var result = builder.Preview();

        Assert.True(result.IsPreview);
        Assert.False(result.IsComplete, "試算沒有交出圖紙，不算做完");
        Assert.False(result.IsRolledBack);
        Assert.False(result.IsStopped);

        // The sheet it would have been on was rolled back, so its UniqueId resolves to nothing.
        Assert.Null(result.SheetUniqueId);
        Assert.StartsWith("試算結果（模型未變更）：", result.Summary, StringComparison.Ordinal);
        Assert.Contains("建立圖紙與視埠 1 項", result.Summary);

        // Nor did it make a sheet: SheetCreated is about what this run did to the model, and a
        // preview did nothing to it. That a sheet *would* be created is in the 新增 step above,
        // which is where the user reads what a preview would do.
        Assert.False(result.SheetCreated, "試算沒有建立任何圖紙");
        Assert.Contains(result.Items, item => item.Change == SheetChange.Create);
    }

    [Fact]
    public void A_rolled_back_run_says_the_model_holds_nothing_of_it()
    {
        var builder = Builder();
        builder.Sheet(SheetId, created: true);
        builder.Did(SheetChange.Create, "圖紙「面積配置_1F_防火檢討圖說」");

        var result = builder.RolledBack("Revit 在排列視埠時發生錯誤");

        Assert.True(result.IsRolledBack);
        Assert.True(result.IsStopped, "復原的執行也沒有交出圖紙");
        Assert.False(result.IsComplete);
        Assert.False(result.SheetCreated, "復原之後那張圖紙不存在，不能說建立過");
        Assert.Null(result.SheetUniqueId);
        Assert.Equal("Revit 在排列視埠時發生錯誤", result.FatalError);
        Assert.Equal(
            "圖說圖紙組裝失敗，已全部復原，模型沒有任何變更：Revit 在排列視埠時發生錯誤",
            result.Summary);
    }

    [Fact]
    public void A_run_that_never_started_is_not_reported_as_having_been_undone()
    {
        var result = Builder(BlockedPlan()).Stopped("圖紙排版有必須先處理的問題");

        Assert.True(result.IsStopped);
        Assert.False(
            result.IsRolledBack,
            "從未動過模型的執行不得說「已全部復原」：使用者會去找根本不存在的變更");
        Assert.False(result.IsComplete);
        Assert.Null(result.SheetUniqueId);
        Assert.Equal("沒有建立也沒有更新圖說圖紙：圖紙排版有必須先處理的問題", result.Summary);
        Assert.DoesNotContain("復原", result.Summary);
    }

    /// <summary>
    /// 驗證清單 C-36: a <c>dryRun</c> that was stopped is still a <c>dryRun</c>. Nothing was touched
    /// either way, so the flag changes no behaviour — <c>IsPreview</c> is how the caller tells「問了
    /// 一下，會被擋下」from「真的跑了，失敗了」, and a preview reporting itself as a real run has the
    /// user looking for damage that was never possible.
    /// </summary>
    [Fact]
    public void A_preview_that_was_stopped_is_still_reported_as_a_preview()
    {
        var asked = Builder(BlockedPlan()).Stopped("圖紙排版有必須先處理的問題", isPreview: true);
        var ran = Builder(BlockedPlan()).Stopped("圖紙排版有必須先處理的問題");

        Assert.True(asked.IsPreview);
        Assert.False(ran.IsPreview);

        // Everything else about the two is the same: a stop is a stop.
        Assert.True(asked.IsStopped);
        Assert.False(asked.IsRolledBack);
        Assert.False(asked.IsComplete);
        Assert.Null(asked.SheetUniqueId);
        Assert.Equal(ran.Summary, asked.Summary);
    }

    [Fact]
    public void A_stop_with_no_reason_given_still_says_something_the_user_can_read()
    {
        var result = Builder().Stopped("   ");

        Assert.Equal("原因不明", result.FatalError);
        Assert.True(result.IsStopped);
    }

    [Fact]
    public void A_run_that_did_nothing_at_all_says_so_rather_than_listing_nothing()
    {
        var result = Builder().Complete();

        Assert.Contains("沒有對圖紙做任何變更", result.Summary);
    }

    [Fact]
    public void Notes_and_manual_actions_the_adapter_adds_join_the_ones_from_the_plan()
    {
        var builder = Builder();
        builder.Note("專案有多個圖框，使用了「A1 圖框 : A1」");
        builder.Note("   ");
        builder.Note(null);
        builder.Manual("視埠「檢討平面圖」", "使用者移動過，位置予以保留", "若要回到自動位置請選「重新排版」");
        builder.Manual(null);

        var result = builder.Complete();

        Assert.Contains("專案有多個圖框，使用了「A1 圖框 : A1」", result.Notes);
        Assert.All(result.Notes, note => Assert.False(string.IsNullOrWhiteSpace(note), "空白的說明不該進到記錄裡"));
        var action = Assert.Single(result.ManualActions);
        Assert.Equal("視埠「檢討平面圖」", action.Subject);
        Assert.Contains("需人工處理 1 項", result.Summary);
    }

    [Fact]
    public void The_log_is_the_summary_then_the_notes_then_what_needs_a_person_then_the_steps()
    {
        var builder = Builder();
        builder.Sheet(SheetId, created: true);
        builder.Note("圖框由專案決定");
        builder.Manual("視埠「圖例」", "別人的視埠擋住這個位置", "請移開或選「重新排版」");
        builder.Did(SheetChange.Create, "視埠「檢討平面圖」");

        var result = builder.Complete();

        Assert.Equal(result.Summary, result.Log[0]);
        Assert.Equal(result.ToString(), result.Log[0]);
        Assert.True(
            result.Log.ToList().IndexOf("圖框由專案決定") <
            result.Log.ToList().FindIndex(line => line.StartsWith("需人工處理", StringComparison.Ordinal)),
            "說明要排在需人工處理之前");
        Assert.Contains("已新增視埠「檢討平面圖」", result.Log);
    }

    [Fact]
    public void A_finished_run_is_what_makes_the_package_remember_its_sheet()
    {
        var builder = Builder();
        builder.Sheet(SheetId, created: true);
        builder.Did(SheetChange.Create, "圖紙「面積配置_1F_防火檢討圖說」");

        var remembered = builder.Complete().Remember(Package());

        Assert.Equal(SheetId, remembered.SheetUniqueId);
    }

    [Fact]
    public void A_preview_leaves_the_package_pointing_where_it_pointed_before()
    {
        var builder = Builder();
        builder.Sheet("rolled-back-sheet", created: true);
        builder.Did(SheetChange.Create, "圖紙「面積配置_1F_防火檢討圖說」");
        var package = Package("sheet-from-the-last-real-run");

        var afterPreview = builder.Preview().Remember(package);

        Assert.Same(package, afterPreview);
        Assert.Equal("sheet-from-the-last-real-run", afterPreview.SheetUniqueId);
    }

    [Fact]
    public void A_stopped_or_rolled_back_run_leaves_the_package_pointing_where_it_pointed_before()
    {
        var package = Package("sheet-from-the-last-real-run");

        var afterStop = Builder(BlockedPlan()).Stopped("排版有必須先處理的問題").Remember(package);
        var afterRollback = Builder().RolledBack("Revit 發生錯誤").Remember(package);

        Assert.Same(package, afterStop);
        Assert.Same(package, afterRollback);
    }

    [Fact]
    public void A_run_that_never_got_as_far_as_a_sheet_changes_nothing_about_the_package()
    {
        var package = Package("sheet-from-the-last-real-run");

        // No Sheet(...) call: the run failed before it had a sheet in hand.
        var afterwards = Builder().Complete().Remember(package);

        Assert.Same(package, afterwards);
    }

    [Fact]
    public void Remembering_needs_a_package_to_remember_it()
    {
        Assert.Throws<ArgumentNullException>(() => Builder().Complete().Remember(null!));
    }

    [Fact]
    public void The_run_that_never_started_has_nothing_to_report_and_no_sheet()
    {
        var result = SheetAssemblyResult.Nothing(PackageId);

        Assert.Equal(PackageId, result.PackageId);
        Assert.Empty(result.Items);
        Assert.Empty(result.Notes);
        Assert.Empty(result.ManualActions);
        Assert.Null(result.SheetUniqueId);
        Assert.False(result.IsStopped);
        Assert.False(result.IsPreview);
        Assert.False(result.IsRolledBack);
        Assert.False(result.RequiresPackageUpdate);
        Assert.Contains("沒有對圖紙做任何變更", result.Summary);
    }

    [Fact]
    public void A_sheet_is_identified_by_a_UniqueId_and_a_step_says_what_it_was_about()
    {
        var builder = Builder();

        Assert.Throws<ArgumentException>(() => builder.Sheet("   ", created: true));
        Assert.Throws<ArgumentException>(() => builder.Did(SheetChange.Create, "   "));
        Assert.Throws<ArgumentOutOfRangeException>(
            () => new SheetAssemblyResultItem((SheetChange)99, "視埠「檢討平面圖」"));
    }

    [Fact]
    public void A_step_reads_as_one_sentence_in_the_same_four_words_the_plan_used()
    {
        Assert.Equal(
            "已更新視埠「檢討平面圖」",
            new SheetAssemblyResultItem(SheetChange.Update, "視埠「檢討平面圖」").Text);
        Assert.Equal(
            "無法刪除視埠「舊圖例」：標記已經不在了",
            new SheetAssemblyResultItem(SheetChange.Remove, "視埠「舊圖例」", "標記已經不在了").Text);

        // 不變 is the one of the four that is not something done to the viewport, so it gets its own
        // sentence rather than reading「已不變視埠…」.
        Assert.Equal(
            "視埠「圖例」未變更",
            new SheetAssemblyResultItem(SheetChange.Unchanged, "視埠「圖例」").Text);
        Assert.DoesNotContain("已不變", new SheetAssemblyResultItem(SheetChange.Unchanged, "視埠「圖例」").Text);

        // A blank problem is no problem: whitespace must not make a succeeded step read as failed.
        Assert.True(new SheetAssemblyResultItem(SheetChange.Update, "視埠「圖例」", "   ").Succeeded);
    }

    // ---- 驗證清單 C-33 -------------------------------------------------------------------------

    [Fact]
    public void An_undone_step_says_the_rollback_before_the_thing_it_undid()
    {
        Assert.Equal(
            "已復原：原訂新增圖紙「面積配置_1F_防火檢討圖說」",
            new SheetAssemblyResultItem(SheetChange.Create, "圖紙「面積配置_1F_防火檢討圖說」").UndoneText);
        Assert.Equal(
            "已復原：原訂更新視埠「檢討平面圖」",
            new SheetAssemblyResultItem(SheetChange.Update, "視埠「檢討平面圖」").UndoneText);
        Assert.Equal(
            "已復原：原訂刪除視埠「舊圖例」",
            new SheetAssemblyResultItem(SheetChange.Remove, "視埠「舊圖例」").UndoneText);

        // Nothing in an undone run may read as an output the user could go and find.
        Assert.DoesNotContain("已新增", new SheetAssemblyResultItem(SheetChange.Create, "圖紙「X」").UndoneText);
    }

    [Fact]
    public void A_rollback_takes_nothing_away_from_a_step_that_was_never_a_change_or_never_happened()
    {
        // 不變 was not a change, so there was nothing to undo; a step Revit refused did not happen
        // in the first place, and that is information the rollback does not cancel.
        var unchanged = new SheetAssemblyResultItem(SheetChange.Unchanged, "視埠「圖例」");
        var failed = new SheetAssemblyResultItem(SheetChange.Remove, "視埠「舊圖例」", "標記已經不在了");

        Assert.Equal(unchanged.Text, unchanged.UndoneText);
        Assert.Equal(failed.Text, failed.UndoneText);
    }

    [Fact]
    public void Only_a_run_that_was_undone_reads_its_steps_as_undone()
    {
        var done = Builder();
        done.Did(SheetChange.Create, "圖紙「面積配置_1F_防火檢討圖說」");
        var complete = done.Complete();

        var undone = Builder();
        undone.Did(SheetChange.Create, "圖紙「面積配置_1F_防火檢討圖說」");
        var rolledBack = undone.RolledBack("Revit 無法提交視埠的排列。");

        var previewed = Builder();
        previewed.Did(SheetChange.Create, "圖紙「面積配置_1F_防火檢討圖說」");
        var preview = previewed.Preview();

        Assert.Equal(new[] { "已新增圖紙「面積配置_1F_防火檢討圖說」" }, complete.StepTexts);
        Assert.Equal(new[] { "已復原：原訂新增圖紙「面積配置_1F_防火檢討圖說」" }, rolledBack.StepTexts);

        // A preview was asked what it would do, and said so in its headline and in 模型變更; its
        // steps are the answer to that question, not a claim about the model.
        Assert.Equal(new[] { "已新增圖紙「面積配置_1F_防火檢討圖說」" }, preview.StepTexts);
    }

    [Fact]
    public void The_log_of_an_undone_run_reads_as_undone_too()
    {
        var builder = Builder();
        builder.Did(SheetChange.Create, "圖紙「面積配置_1F_防火檢討圖說」");
        var result = builder.RolledBack("Revit 無法提交視埠的排列。");

        Assert.Contains("已復原：原訂新增圖紙「面積配置_1F_防火檢討圖說」", result.Log);
        Assert.DoesNotContain("已新增圖紙「面積配置_1F_防火檢討圖說」", result.Log);
    }

    [Fact]
    public void The_rollback_that_kept_its_measurement_reads_its_steps_as_undone_as_well()
    {
        var builder = Builder(MeasuredIntoTrouble(out var measured));
        builder.Did(SheetChange.Create, "圖紙「面積配置_1F_防火檢討圖說」");
        builder.Measured(measured);
        var result = builder.BlockedByMeasured("圖紙排版有必須先處理的問題，詳見下面的排版問題清單");

        Assert.True(result.BlockedByMeasuredLayout);
        Assert.All(result.StepTexts, line => Assert.StartsWith("已復原：", line, StringComparison.Ordinal));
    }

    // ---- 驗證清單 C-26 -------------------------------------------------------------------------

    /// <summary>
    /// A finished run and a <c>dryRun</c> both carry the sizes the viewports came out at: a preview
    /// that reported only the paper it reserved would be the 排版預覽 looking at a sheet nobody built.
    /// </summary>
    [Fact]
    public void The_measured_arrangement_travels_out_of_a_finished_run_and_out_of_a_preview()
    {
        var plan = Plan();
        var measured = plan.Layout.WithMeasuredRegions(new Dictionary<string, SheetRegion>
        {
            ["plan"] = new SheetRegion(-108.67, 79.75, 642.2, 434.49)
        });

        var finished = Builder(plan);
        finished.Sheet(SheetId, created: true);
        finished.Measured(measured);
        var complete = finished.Complete();

        Assert.Same(measured, complete.MeasuredLayout);
        Assert.True(complete.MeasuredLayout!.IsMeasured);
        Assert.False(complete.MeasuredLayout.CanBePlaced);

        var previewed = Builder(plan);
        previewed.Measured(measured);

        Assert.Same(measured, previewed.Preview().MeasuredLayout);
    }

    /// <summary>
    /// Nothing was built, so there is nothing to have measured. A size read off a sheet that was
    /// undone would describe paper that is not in the model.
    /// </summary>
    [Fact]
    public void A_run_that_was_undone_or_never_started_measured_nothing()
    {
        Assert.Null(Builder(Plan()).RolledBack("Revit 無法提交視埠的排列。").MeasuredLayout);
        Assert.Null(Builder(BlockedPlan()).Stopped("圖紙排版有必須先處理的問題").MeasuredLayout);
        Assert.Null(SheetAssemblyResult.Nothing(PackageId).MeasuredLayout);
    }

    // ---- 驗證清單 C-32 -------------------------------------------------------------------------

    /// <summary>
    /// A viewport that came out bigger than the paper reserved for it is found out by measuring, and
    /// the run it belongs to has to be undone rather than reported as done: the plan passed, so
    /// nothing before the sheet was built could have said no.
    /// </summary>
    [Fact]
    public void A_sheet_that_measures_out_blocked_is_undone_and_keeps_the_measurement_that_said_so()
    {
        var builder = Builder(MeasuredIntoTrouble(out var measured));
        builder.Sheet(SheetId, created: true);
        builder.Did(SheetChange.Create, "圖紙「面積配置_1F_防火檢討圖說」");
        builder.Did(SheetChange.Create, "視埠「檢討平面圖」");
        builder.Measured(measured);

        var result = builder.BlockedByMeasured("視埠實際做出來的尺寸造成圖紙排版有必須先處理的問題");

        Assert.True(result.BlockedByMeasuredLayout);
        Assert.True(result.IsRolledBack, "圖紙已經做出來才被否決，所以是復原，不是「從未動過模型」");
        Assert.True(result.IsStopped);
        Assert.False(result.IsComplete);
        Assert.False(result.IsPreview);
        Assert.Null(result.SheetUniqueId);
        Assert.False(result.RequiresPackageUpdate);

        // The numbers the user has to act on are the measured ones, so this is the one rollback that
        // does not throw its measurement away.
        Assert.Same(measured, result.MeasuredLayout);
        Assert.Equal(
            "圖說圖紙組裝失敗，已全部復原，模型沒有任何變更：視埠實際做出來的尺寸造成圖紙排版有必須先處理的問題",
            result.Summary);
    }

    /// <summary>
    /// 計畫階段擋下來和做出來才知道不合是兩件事, and a caller reading one flag must not be told the
    /// other: a plan that passed every check still produces a sheet that cannot stand, and a plan
    /// blocked before anything was built never got as far as measuring.
    /// </summary>
    [Fact]
    public void Being_blocked_by_the_plan_and_being_blocked_by_what_was_measured_are_told_apart()
    {
        var blockedPlan = Builder(BlockedPlan()).Stopped("圖紙排版有必須先處理的問題");

        Assert.True(blockedPlan.IsStopped);
        Assert.False(blockedPlan.BlockedByMeasuredLayout, "計畫就擋下來的執行沒有量到任何東西");

        // Nothing measured, or measured and clean: neither is this kind of failure.
        Assert.False(Builder(Plan()).Complete().BlockedByMeasuredLayout);
        Assert.False(Builder(Plan()).RolledBack("Revit 無法提交視埠的排列。").BlockedByMeasuredLayout);
        Assert.False(SheetAssemblyResult.Nothing(PackageId).BlockedByMeasuredLayout);

        var clean = Builder(Plan());
        clean.Measured(Plan().Layout.WithMeasuredRegions(new Dictionary<string, SheetRegion>
        {
            ["plan"] = Plan().Layout.Slot("plan")!.Region
        }));

        Assert.False(clean.Complete().BlockedByMeasuredLayout, "量過而且量得下的排版不是這種失敗");
    }

    /// <summary>
    /// A finished assembly whose transaction group could not be committed: the sheet was built, the
    /// result was handed back, and then the model kept none of it (驗證清單 C-33). It may not go on
    /// reporting the sheet — a reader sent to that id finds nothing there.
    /// </summary>
    [Fact]
    public void A_finished_run_undone_above_it_stops_naming_the_sheet_the_model_did_not_keep()
    {
        var builder = Builder();
        builder.Sheet(SheetId, created: true);
        builder.Did(SheetChange.Create, "圖紙「面積配置_1F_防火檢討圖說」");
        builder.Did(SheetChange.Create, "視埠「檢討平面圖」");
        var finished = builder.Complete();

        Assert.Equal(SheetId, finished.SheetUniqueId);
        Assert.False(finished.IsRolledBack);

        var undone = finished.AsRolledBack("Revit 未能提交防火檢討圖說，模型沒有變更。");

        Assert.Null(undone.SheetUniqueId);
        Assert.False(undone.SheetCreated);
        Assert.True(undone.IsRolledBack);
        Assert.True(undone.IsStopped);
        Assert.False(undone.IsComplete);
        Assert.False(undone.IsPreview);
        Assert.False(undone.RequiresPackageUpdate, "沒有留下圖紙，工作包就沒有要記的東西");
        Assert.Equal("Revit 未能提交防火檢討圖說，模型沒有變更。", undone.FatalError);

        // The steps are still listed — they are what was attempted — but every one of them now says
        // it was undone, and 已新增 about this sheet is exactly the sentence that must not survive.
        Assert.Equal(
            new[] { "已復原：原訂新增圖紙「面積配置_1F_防火檢討圖說」", "已復原：原訂新增視埠「檢討平面圖」" },
            undone.StepTexts);
        Assert.DoesNotContain("已新增圖紙「面積配置_1F_防火檢討圖說」", undone.StepTexts);
        Assert.DoesNotContain("已新增視埠「檢討平面圖」", undone.StepTexts);

        var package = Package("sheet-from-the-last-real-run");
        Assert.Same(package, undone.Remember(package));
    }

    /// <summary>
    /// The four outcomes that already know they kept nothing need no undoing, and must come back
    /// untouched: a preview was asked what <em>would</em> happen, so rewriting its steps into
    /// 已復原 would answer a question nobody asked (驗證清單 C-36), and the rollback that kept its
    /// measurement keeps the numbers the user has to act on (驗證清單 C-32).
    /// </summary>
    [Fact]
    public void An_outcome_that_already_named_no_sheet_is_handed_back_exactly_as_it_was()
    {
        var builder = Builder();
        builder.Sheet(SheetId, created: true);
        builder.Did(SheetChange.Create, "圖紙「面積配置_1F_防火檢討圖說」");

        var preview = builder.Preview();
        Assert.Same(preview, preview.AsRolledBack("Revit 未能提交防火檢討圖說，模型沒有變更。"));
        Assert.True(preview.IsPreview);
        Assert.False(preview.IsRolledBack, "試跑沒有動過模型，不得被改寫成「已全部復原」");
        Assert.Equal(new[] { "已新增圖紙「面積配置_1F_防火檢討圖說」" }, preview.StepTexts);

        var rolledBack = builder.RolledBack("Revit 無法提交視埠的排列。");
        Assert.Same(rolledBack, rolledBack.AsRolledBack("別的原因"));
        Assert.Equal("Revit 無法提交視埠的排列。", rolledBack.FatalError);

        var measuredBuilder = Builder(MeasuredIntoTrouble(out var measured));
        measuredBuilder.Sheet(SheetId, created: true);
        measuredBuilder.Measured(measured);
        var blockedByMeasured = measuredBuilder.BlockedByMeasured("量回來的排版放不下");
        Assert.Same(blockedByMeasured, blockedByMeasured.AsRolledBack("別的原因"));
        Assert.True(blockedByMeasured.BlockedByMeasuredLayout, "量回阻斷的那一份不能因此變成別的失敗");

        var stopped = Builder(BlockedPlan()).Stopped("圖紙排版有必須先處理的問題");
        Assert.Same(stopped, stopped.AsRolledBack("別的原因"));
        Assert.False(stopped.IsRolledBack, "從未動過模型的執行不得被說成已復原");

        var nothing = SheetAssemblyResult.Nothing(PackageId);
        Assert.Same(nothing, nothing.AsRolledBack("別的原因"));
    }

    /// <summary>
    /// What was measured off the sheet is sizes, not an id anyone can go looking for, so it survives
    /// the rollback — and a run undone with nothing said about why still has to say something.
    /// </summary>
    [Fact]
    public void A_run_undone_above_it_keeps_its_measurement_and_always_gives_a_reason()
    {
        var builder = Builder(MeasuredIntoTrouble(out var measured));
        builder.Sheet(SheetId, created: true);
        builder.Did(SheetChange.Create, "圖紙「面積配置_1F_防火檢討圖說」");
        builder.Measured(measured);

        var undone = builder.Complete().AsRolledBack(null);

        Assert.Same(measured, undone.MeasuredLayout);
        Assert.Equal("原因不明", undone.FatalError);
        Assert.Equal("圖說圖紙組裝失敗，已全部復原，模型沒有任何變更：原因不明", undone.Summary);
        Assert.Equal("原因不明", builder.Complete().AsRolledBack("   ").FatalError);
    }

    /// <summary>
    /// A <c>dryRun</c> that measured a blocked arrangement is still a preview — it changed nothing —
    /// but it has to carry the finding, because「正式產生會停下來」is the answer the user asked for.
    /// </summary>
    [Fact]
    public void A_preview_that_measured_a_blocked_arrangement_says_so_without_claiming_to_have_failed()
    {
        var builder = Builder(MeasuredIntoTrouble(out var measured));
        builder.Did(SheetChange.Create, "視埠「檢討平面圖」");
        builder.Measured(measured);

        var preview = builder.Preview();

        Assert.True(preview.IsPreview);
        Assert.False(preview.IsRolledBack, "試跑沒有動過模型，不得說「已全部復原」");
        Assert.False(preview.IsStopped);
        Assert.True(preview.BlockedByMeasuredLayout);
        Assert.Same(measured, preview.MeasuredLayout);
    }

    /// <summary>
    /// The plan both tests build on, with a measurement that overflows the paper: the plan's own
    /// layout has nothing wrong with it, and the arrangement read back off the sheet does.
    /// </summary>
    private static SheetAssemblyPlan MeasuredIntoTrouble(out SheetLayout measured)
    {
        var plan = Plan();
        Assert.True(plan.Layout.CanBePlaced, "計畫的排版必須是過得了的，這幾個斷言才是在測量回來的那一份");
        Assert.False(plan.BlockedByLayout);

        measured = plan.Layout.WithMeasuredRegions(new Dictionary<string, SheetRegion>
        {
            // Wider than any sheet this template describes: the viewport Revit built ran off the
            // paper, which is the shape 驗證清單 C-32 was found in (配給 315、量回 341.47).
            ["plan"] = new SheetRegion(-108.67, 79.75, 642.2, 434.49)
        });

        Assert.True(measured.IsMeasured);
        Assert.False(measured.CanBePlaced, "量回來的這一份必須是放不下的");

        return plan;
    }
}
