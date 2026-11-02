using System;
using System.Collections.Generic;
using System.Linq;
using BuildingRegulationReview.Application.Documentation;
using BuildingRegulationReview.Application.WriteBack;
using Xunit;

namespace BuildingRegulationReview.Core.Tests.Documentation;

/// <summary>
/// P4-T05 面板項目 / MCP 工具: what the user is shown after 製作圖說. The two failures this guards are
/// a line that only one stage of the run knows about going missing, and a line two stages both know
/// about being shown twice as if it were two findings.
/// </summary>
public sealed class DocumentationReportTests
{
    private static readonly Guid PackageId = Guid.Parse("4a1d0f93-6b2e-4c57-8d10-7e3f5b9a2c64");

    private static readonly SheetSlotRequest PlanSlot =
        new SheetSlotRequest("plan", SheetSlotKind.ReviewPlan, "檢討平面圖");

    private static readonly SheetSlotRequest LegendSlot =
        new SheetSlotRequest("legend", SheetSlotKind.Legend, "圖例");

    private static SheetLayout Layout() => SheetLayout.Arrange(
        SheetLayoutTemplate.Default, new[] { PlanSlot, LegendSlot });

    /// <summary>A layout nothing can be placed by: the plan asks for more paper than an A1 sheet has.</summary>
    private static SheetLayout BlockedLayout()
    {
        var layout = SheetLayout.Arrange(
            SheetLayoutTemplate.Default,
            new[] { new SheetSlotRequest("plan", SheetSlotKind.ReviewPlan, "檢討平面圖", 2000, 2000) });

        Assert.NotEmpty(layout.Issues);
        return layout;
    }

    private static SheetAssemblyPlan Plan(SheetLayout? layout = null) => SheetAssemblyPlan.Build(
        layout ?? Layout(),
        "面積配置_1F_防火檢討圖說",
        "FR-1F",
        new Dictionary<string, string?>(StringComparer.Ordinal) { ["plan"] = "view-plan", ["legend"] = "view-legend" });

    private static SheetAssemblyResult.Builder Builder(DocumentationNotes? carried = null, SheetLayout? layout = null) =>
        new SheetAssemblyResult.Builder(PackageId, Plan(layout), carried);

    // --- 標題 ---------------------------------------------------------------------------------

    [Fact]
    public void A_blocked_run_puts_the_reason_in_the_headline_and_says_the_model_is_unchanged()
    {
        var report = DocumentationReport.Of("這個工作包還沒有檢討紀錄。", isPreview: false);

        Assert.True(report.IsBlocked);
        Assert.Equal("這個工作包還沒有檢討紀錄。", report.Headline);
        Assert.Contains("沒有產生圖說", report.Section(DocumentationReport.ChangesTitle)!.Lines.Single());
    }

    [Fact]
    public void The_sheets_own_summary_is_the_headline_when_the_run_reached_it()
    {
        var sheet = Builder().Complete();
        var report = DocumentationReport.Of(null, isPreview: false, sheet: sheet);

        Assert.False(report.IsBlocked);
        Assert.Equal(sheet.Summary, report.Headline);
    }

    [Fact]
    public void A_reason_wins_the_headline_even_when_a_sheet_was_already_built()
    {
        // The use case's catch block is exactly this shape: Assemble has returned its result, then
        // saving the package threw and the whole group was rolled back. Showing the sheet's
        // 「建立圖紙與視埠 3 項」 here would tell the user a sheet exists that no longer does.
        var sheet = Builder().Complete();
        var report = DocumentationReport.Of(
            "製作圖說時發生錯誤，已整批復原，模型沒有變更。", isPreview: false, sheet: sheet);

        Assert.True(report.IsBlocked);
        Assert.Equal("製作圖說時發生錯誤，已整批復原，模型沒有變更。", report.Headline);
        Assert.NotEqual(sheet.Summary, report.Headline);

        // And the steps it got through are still listed, under their own heading.
        Assert.Contains(
            "沒有產生圖說，模型沒有留下這次的變更。",
            report.Section(DocumentationReport.ChangesTitle)!.Lines);
    }

    [Fact]
    public void A_result_with_neither_a_reason_nor_a_sheet_still_says_something()
    {
        // The caller handed over a result it never filled in; a blank headline would read as success.
        Assert.Equal("這次沒有組裝圖紙。", DocumentationReport.Of(null, isPreview: false).Headline);
        Assert.Contains("模型未變更", DocumentationReport.Of(null, isPreview: true).Headline);
    }

    // --- 模型變更 -----------------------------------------------------------------------------

    [Fact]
    public void A_preview_says_it_changed_nothing_and_a_saved_run_says_what_it_recorded()
    {
        var preview = DocumentationReport.Of(null, isPreview: true, sheet: Builder().Preview());
        var changes = preview.Section(DocumentationReport.ChangesTitle)!;

        Assert.True(preview.IsPreview);
        Assert.Contains("模型沒有任何變更", changes.Lines[0]);

        var issued = DocumentationReport.Of(null, isPreview: false, sheet: Builder().Complete(), saved: true);

        Assert.Contains(
            "已更新這個工作包記住的圖例視圖與圖紙。",
            issued.Section(DocumentationReport.ChangesTitle)!.Lines);
    }

    [Fact]
    public void A_finished_run_that_recorded_nothing_has_no_changes_block_at_all()
    {
        var report = DocumentationReport.Of(null, isPreview: false, sheet: Builder().Complete());

        Assert.Null(report.Section(DocumentationReport.ChangesTitle));
    }

    // --- 不得漏掉：只有一個階段知道的話 --------------------------------------------------------

    [Fact]
    public void Notes_said_before_the_sheet_existed_reach_the_report()
    {
        // Measuring the paper runs before a plan can be built, so the result is the only way in.
        var carried = new DocumentationNotes();
        carried.Note("量不到圖框的尺寸，改用 A1 橫式的預設值。");
        carried.Manual("圖紙視埠", "圖紙上有不是本工具放上去的視埠", "請確認是否要保留");

        var report = DocumentationReport.Of(
            null, isPreview: false, sheet: Builder(carried).Complete(), notes: carried);

        Assert.Contains("量不到圖框的尺寸，改用 A1 橫式的預設值。", report.Section(DocumentationReport.NotesTitle)!.Lines);
        Assert.Contains(
            report.Section(DocumentationReport.ManualTitle)!.Lines,
            line => line.Contains("不是本工具放上去的視埠"));
    }

    [Fact]
    public void Notes_said_after_the_sheet_was_built_reach_the_report_too()
    {
        // The use case's catch block writes here once Assemble has already returned its result, so
        // the result cannot carry this line and the notes are the only place it exists.
        var sheet = Builder().Complete();
        var notes = new DocumentationNotes();
        notes.Manual("防火檢討圖說", "Revit 回報：元素被其他使用者借用", "請先歸還工作集再重新產生圖說");

        var report = DocumentationReport.Of(null, isPreview: false, sheet: sheet, notes: notes);

        Assert.Contains(
            report.Section(DocumentationReport.ManualTitle)!.Lines,
            line => line.Contains("元素被其他使用者借用"));
    }

    [Fact]
    public void A_run_stopped_before_the_sheet_still_shows_what_the_earlier_stages_said()
    {
        var notes = new DocumentationNotes();
        notes.Note("這個工作包還沒有區劃單線圖視圖，本次圖紙只放平面圖與圖例。");
        notes.Manual("檢討平面圖", "找不到這個工作包的檢討視圖", "請先執行「開始檢討」");

        var report = DocumentationReport.Of(
            "這次沒有任何可以放上圖紙的視圖。", isPreview: false, notes: notes);

        Assert.Contains("這個工作包還沒有區劃單線圖視圖，本次圖紙只放平面圖與圖例。",
            report.Section(DocumentationReport.NotesTitle)!.Lines);
        Assert.Contains(
            report.Section(DocumentationReport.ManualTitle)!.Lines,
            line => line.Contains("找不到這個工作包的檢討視圖"));
    }

    // --- 不得重複：兩個階段都知道的話 ----------------------------------------------------------

    [Fact]
    public void A_line_both_the_result_and_the_notes_carry_is_shown_once()
    {
        var carried = new DocumentationNotes();
        carried.Note("保留了 1 個先前手動移動過的視埠位置。");

        // The builder copies the carried notes, so this line is now in both lists.
        var sheet = Builder(carried).Complete();
        Assert.Contains("保留了 1 個先前手動移動過的視埠位置。", sheet.Notes);

        var lines = DocumentationReport
            .Of(null, isPreview: false, sheet: sheet, notes: carried)
            .Section(DocumentationReport.NotesTitle)!.Lines;

        Assert.Single(lines, line => line == "保留了 1 個先前手動移動過的視埠位置。");
    }

    [Fact]
    public void A_manual_action_both_lists_carry_is_shown_once()
    {
        var carried = new DocumentationNotes();
        carried.Manual("圖紙視埠", "圖紙上有不是本工具放上去的視埠", "請確認是否要保留");

        var sheet = Builder(carried).Complete();
        var lines = DocumentationReport
            .Of(null, isPreview: false, sheet: sheet, notes: carried)
            .Section(DocumentationReport.ManualTitle)!.Lines;

        Assert.Single(lines);
    }

    // --- 排版問題有自己的標題，不混在註記裡 ----------------------------------------------------

    [Fact]
    public void Layout_issues_get_their_own_block_and_are_not_repeated_under_the_notes()
    {
        var layout = BlockedLayout();
        var sheet = Builder(layout: layout).Stopped("圖紙排版有必須先處理的問題");

        var report = DocumentationReport.Of(null, isPreview: false, sheet: sheet, layout: layout);
        var layoutLines = report.Section(DocumentationReport.LayoutTitle)!.Lines;
        var noteLines = report.Section(DocumentationReport.NotesTitle)?.Lines ?? Array.Empty<string>();

        Assert.Equal(layout.Summary, layoutLines[0]);
        foreach (var issue in layout.Issues)
        {
            Assert.Contains(issue.Text, layoutLines);
            Assert.DoesNotContain(issue.Text, noteLines);
        }
    }

    [Fact]
    public void Without_a_layout_there_is_no_layout_block()
    {
        var report = DocumentationReport.Of(null, isPreview: false, sheet: Builder().Complete());

        Assert.Null(report.Section(DocumentationReport.LayoutTitle));
    }

    // --- 逐項結果 -----------------------------------------------------------------------------

    [Fact]
    public void Every_step_the_run_took_is_listed()
    {
        var builder = Builder();
        builder.Did(SheetChange.Create, "建立圖紙 FR-1F：面積配置_1F_防火檢討圖說");
        builder.Did(SheetChange.Create, "放上檢討平面圖的視埠");

        var report = DocumentationReport.Of(null, isPreview: false, sheet: builder.Complete());

        Assert.Equal(2, report.Section(DocumentationReport.StepsTitle)!.Lines.Count);
    }

    /// <summary>
    /// 驗證清單 C-33: a run whose work was undone lists its steps as undone. The same report says in
    /// 模型變更 that the model kept nothing, and 逐項結果 claiming 已新增 about a sheet that is not
    /// there is the one line of it the user could act on and be wrong.
    /// </summary>
    [Fact]
    public void The_steps_of_a_run_that_was_undone_do_not_claim_the_outputs_exist()
    {
        var builder = Builder();
        builder.Did(SheetChange.Create, "圖紙 FR-1F：面積配置_1F_防火檢討圖說");
        builder.Did(SheetChange.Create, "視埠「檢討平面圖」");

        var sheet = builder.RolledBack("圖紙排版有必須先處理的問題，詳見下面的排版問題清單");
        var report = DocumentationReport.Of(
            "沒有寫入這次的圖說，模型沒有變更：圖紙排版有必須先處理的問題",
            isPreview: false,
            sheet: sheet);

        var steps = report.Section(DocumentationReport.StepsTitle)!;

        Assert.Equal(2, steps.Lines.Count);
        Assert.All(steps.Lines, line => Assert.StartsWith("已復原：", line, StringComparison.Ordinal));
        Assert.DoesNotContain("已新增圖紙 FR-1F：面積配置_1F_防火檢討圖說", steps.Lines);

        // 模型變更 still has to say it, because that is the block a reader checks first.
        Assert.Contains(
            "沒有產生圖說，模型沒有留下這次的變更。",
            report.Section(DocumentationReport.ChangesTitle)!.Lines);
    }

    // --- 文字輸出 -----------------------------------------------------------------------------

    [Fact]
    public void The_text_starts_with_the_headline_and_then_every_block_in_order()
    {
        var carried = new DocumentationNotes();
        carried.Note("量不到圖框的尺寸，改用 A1 橫式的預設值。");

        var sheet = Builder(carried).Complete();
        var report = DocumentationReport.Of(
            null, isPreview: false, sheet: sheet, notes: carried, layout: Layout(), saved: true);

        var text = report.Text;

        Assert.StartsWith(report.Headline, text, StringComparison.Ordinal);
        var positions = report.Sections.Select(section => text.IndexOf(section.Title, StringComparison.Ordinal)).ToList();
        Assert.DoesNotContain(-1, positions);
        Assert.Equal(positions.OrderBy(position => position), positions);
        Assert.Contains("・量不到圖框的尺寸，改用 A1 橫式的預設值。", text);
    }

    [Fact]
    public void A_section_needs_a_title_and_drops_blank_lines()
    {
        Assert.Throws<ArgumentException>(() => new DocumentationReportSection(" ", new[] { "一行" }));

        var section = new DocumentationReportSection("註記", new[] { "一行", "  ", null!, "一行" });

        Assert.Single(section.Lines);
        Assert.False(section.IsEmpty);
        Assert.True(new DocumentationReportSection("註記", null).IsEmpty);
    }
}
