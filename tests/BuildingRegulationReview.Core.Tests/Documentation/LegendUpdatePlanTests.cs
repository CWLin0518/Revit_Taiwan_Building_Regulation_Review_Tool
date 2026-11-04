using System;
using System.Collections.Generic;
using System.Linq;
using BuildingRegulationReview.Application.Documentation;
using BuildingRegulationReview.Application.WriteBack;
using BuildingRegulationReview.Domain.Regions;
using Xunit;

namespace BuildingRegulationReview.Core.Tests.Documentation;

/// <summary>
/// P4-T03「重跑更新既有內容，不重複建立」: what a second run does to the legend it made the first
/// time. Found by UniqueId, never by name (spec 10.5 item 5 用唯一識別防止名稱變更造成失聯), and
/// nothing outside the package's own list is ever touched.
/// </summary>
public sealed class LegendUpdatePlanTests
{
    private const string DefaultName = "面積配置_1F_防火檢討圖例";
    private const string FirstId = "unique-id-1";
    private const string SecondId = "unique-id-2";

    private static readonly ZoneColor Red = ZoneColor.FromHex("#FF0000");
    private static readonly ZoneColor Blue = ZoneColor.FromHex("#0000FF");

    private static ReviewLegendModel Legend(ZoneColor? swatch = null) => new ReviewLegendModel(new[]
    {
        new LegendBlock(LegendBlockKind.FireResistanceByType, new[]
        {
            new LegendRow("甲區", "1,480.00 ㎡ ≦ 1,500.00 ㎡ — 符合（第 79 條）")
        }),
        new LegendBlock(LegendBlockKind.ColorKey, new[]
        {
            new LegendRow("未符合", "紅色填滿區域 2 處", swatch ?? Red)
        })
    });

    private static LegendContent ContentOf(ReviewLegendModel legend) => LegendContent.From(legend);

    private static ExistingLegendView Existing(
        string uniqueId,
        string name,
        LegendContent? content = null,
        LegendHostKind host = LegendHostKind.Legend,
        string? otherSheetName = null) =>
        new ExistingLegendView(uniqueId, name, content, host, otherSheetName);

    [Fact]
    public void A_package_with_no_legend_yet_creates_one_with_the_default_name()
    {
        var plan = LegendUpdatePlan.Build(Legend(), DefaultName);

        var step = Assert.Single(plan.Steps);
        Assert.Equal(LegendChange.Create, step.Change);
        Assert.Equal(DefaultName, step.Name);
        Assert.Equal(LegendHostKind.Legend, step.Host);
        Assert.Null(step.UniqueId);
        Assert.False(plan.IsEmpty);
        Assert.True(plan.RequiresPackageUpdate);
        Assert.Contains("建立圖例", plan.Summary);

        // 驗證清單 C-33: the legend is created and committed before the sheet can be placed on it,
        // and the outer group is what undoes it — so this sentence, which reaches the result's 註記,
        // has to read as a plan and not as a view that now exists.
        Assert.StartsWith("本次計畫：", plan.Summary, StringComparison.Ordinal);
    }

    [Fact]
    public void The_creation_name_steps_aside_for_a_name_the_project_already_uses()
    {
        var plan = LegendUpdatePlan.Build(
            Legend(),
            DefaultName,
            isNameTaken: name => string.Equals(name, DefaultName, StringComparison.Ordinal));

        Assert.Equal(DefaultName + " (2)", Assert.Single(plan.Steps).Name);
    }

    [Fact]
    public void A_legend_that_already_says_this_is_left_alone()
    {
        var legend = Legend();

        var plan = LegendUpdatePlan.Build(
            legend,
            DefaultName,
            new[] { FirstId },
            new[] { Existing(FirstId, "使用者改過的名字", ContentOf(legend)) });

        var step = Assert.Single(plan.Steps);
        Assert.Equal(LegendChange.Unchanged, step.Change);
        Assert.Equal(FirstId, step.UniqueId);
        Assert.True(plan.IsEmpty);
        Assert.False(plan.RequiresPackageUpdate);
        Assert.Empty(plan.ManualActions);
    }

    [Fact]
    public void A_legend_that_says_something_else_is_updated_and_keeps_the_name_the_user_gave_it()
    {
        var plan = LegendUpdatePlan.Build(
            Legend(),
            DefaultName,
            new[] { FirstId },
            new[] { Existing(FirstId, "使用者改過的名字", LegendContent.Of(new[] { "上一次的圖例" })) });

        var step = Assert.Single(plan.Steps);
        Assert.Equal(LegendChange.Update, step.Change);
        Assert.Equal(FirstId, step.UniqueId);

        // The name is read from what is there. Renaming it back would undo the user's own edit.
        Assert.Equal("使用者改過的名字", step.Name);
        Assert.False(plan.IsEmpty);

        // Nothing is created or deleted, so the package's list of legends does not change.
        Assert.False(plan.RequiresPackageUpdate);
    }

    [Fact]
    public void A_recoloured_zone_is_an_update_even_when_every_line_is_identical()
    {
        var drawn = ContentOf(Legend(Blue));
        var plan = LegendUpdatePlan.Build(
            Legend(Red),
            DefaultName,
            new[] { FirstId },
            new[] { Existing(FirstId, DefaultName, drawn) });

        Assert.Equal(LegendChange.Update, Assert.Single(plan.Steps).Change);
    }

    [Fact]
    public void Trailing_whitespace_and_blank_lines_are_not_a_change_worth_rewriting_for()
    {
        var legend = Legend();
        var asRead = LegendContent.Of(
            ContentOf(legend).Lines.SelectMany(line => new[] { "  " + line + "\t", string.Empty }),
            ContentOf(legend).Swatches);

        var plan = LegendUpdatePlan.Build(legend, DefaultName, new[] { FirstId }, new[] { Existing(FirstId, DefaultName, asRead) });

        Assert.Equal(LegendChange.Unchanged, Assert.Single(plan.Steps).Change);
    }

    [Fact]
    public void A_row_holding_an_embedded_newline_still_matches_the_lines_the_adapter_reads_back()
    {
        // A manual override reason is typed into a multi-line box, so one row can carry a newline.
        // This side would count that as one line; an adapter reading the note back reports the two
        // lines it prints. Unless both sides break at line breaks, no re-run of such a package ever
        // comes out Unchanged — it rewrites the same legend for ever.
        var legend = new ReviewLegendModel(new[]
        {
            new LegendBlock(LegendBlockKind.FireResistanceByType, new[]
            {
                new LegendRow("甲區", "人工判定：\n現場已另設防火牆\r\n（附照片）")
            })
        });

        var asRead = LegendContent.Of(
            LegendContent.From(legend).Lines.SelectMany(line => line.Split('\n', '\r')),
            LegendContent.From(legend).Swatches);

        var plan = LegendUpdatePlan.Build(legend, DefaultName, new[] { FirstId }, new[] { Existing(FirstId, DefaultName, asRead) });

        Assert.Equal(LegendChange.Unchanged, Assert.Single(plan.Steps).Change);
        Assert.True(LegendContent.From(legend).SameAs(asRead));

        // CRLF leaves no empty line behind, so the two sides hold the very same lines. (The seven
        // sections of the 檢討表 are printed first, and the blocks this legend has no rows for
        // follow, each with its own empty-block notice.)
        Assert.Equal(
            new[]
            {
                LegendBlockKindText.Title(LegendBlockKind.FireResistanceByType),
                "甲區：人工判定：",
                "現場已另設防火牆",
                "（附照片）"
            },
            LegendContent.From(legend).Lines
                .SkipWhile(line => line != LegendBlockKindText.Title(LegendBlockKind.FireResistanceByType))
                .Take(4));
    }

    [Fact]
    public void A_legend_the_adapter_could_not_read_is_rewritten_rather_than_compared_against_nothing()
    {
        var plan = LegendUpdatePlan.Build(
            Legend(),
            DefaultName,
            new[] { FirstId },
            new[] { Existing(FirstId, DefaultName) });

        Assert.Equal(LegendChange.Update, Assert.Single(plan.Steps).Change);
    }

    [Fact]
    public void One_package_prints_one_legend_so_a_spare_one_of_its_own_is_removed()
    {
        var legend = Legend();

        var plan = LegendUpdatePlan.Build(
            legend,
            DefaultName,
            new[] { FirstId, SecondId },
            new[] { Existing(FirstId, "圖例", ContentOf(legend)), Existing(SecondId, "圖例 (2)", ContentOf(legend)) });

        Assert.Equal(LegendChange.Unchanged, plan.Target!.Change);

        var removal = Assert.Single(plan.Removals);
        Assert.Equal(SecondId, removal.UniqueId);
        Assert.Equal("圖例 (2)", removal.Name);
        Assert.True(plan.RequiresPackageUpdate);
        Assert.Contains("刪除多餘的圖例 1 個", plan.Summary);
    }

    [Fact]
    public void A_spare_legend_already_on_another_sheet_is_reported_instead_of_deleted()
    {
        var legend = Legend();

        var plan = LegendUpdatePlan.Build(
            legend,
            DefaultName,
            new[] { FirstId, SecondId },
            new[]
            {
                Existing(FirstId, "圖例", ContentOf(legend)),
                Existing(SecondId, "圖例 (2)", ContentOf(legend), otherSheetName: "A-101 一樓平面")
            });

        Assert.Empty(plan.Removals);

        var manual = Assert.Single(plan.ManualActions);
        Assert.Equal(LegendTemplateChoice.Subject, manual.Subject);
        Assert.Contains("圖例 (2)", manual.Reason);
        Assert.Contains("A-101 一樓平面", manual.Reason);
        Assert.Contains("視埠", manual.Reason);
        Assert.Contains("需人工處理 1 項", plan.Summary);
    }

    [Fact]
    public void A_view_the_package_does_not_remember_is_never_touched()
    {
        var legend = Legend();

        var plan = LegendUpdatePlan.Build(
            legend,
            DefaultName,
            Array.Empty<string>(),
            new[] { Existing("somebody-elses-legend", "全棟材料圖例", ContentOf(legend)) });

        var step = Assert.Single(plan.Steps);
        Assert.Equal(LegendChange.Create, step.Change);
        Assert.DoesNotContain(plan.Steps, s => string.Equals(s.UniqueId, "somebody-elses-legend", StringComparison.Ordinal));
        Assert.Empty(plan.ForgottenUniqueIds);
    }

    [Fact]
    public void A_remembered_legend_the_user_deleted_is_forgotten_and_made_again()
    {
        var plan = LegendUpdatePlan.Build(Legend(), DefaultName, new[] { FirstId });

        Assert.Equal(LegendChange.Create, Assert.Single(plan.Steps).Change);
        Assert.Equal(new[] { FirstId }, plan.ForgottenUniqueIds);
        Assert.True(plan.RequiresPackageUpdate);
        Assert.Empty(plan.ManualActions);
        Assert.Contains("已不存在的圖例 1 個", plan.Summary);
    }

    [Fact]
    public void The_order_the_package_remembers_decides_which_legend_is_the_one()
    {
        var legend = Legend();

        var plan = LegendUpdatePlan.Build(
            legend,
            DefaultName,
            new[] { FirstId, SecondId },
            // The adapter happened to find them the other way round; the package's order decides.
            new[] { Existing(SecondId, "後來的", ContentOf(legend)), Existing(FirstId, "本來的", ContentOf(legend)) });

        Assert.Equal(FirstId, plan.Target!.UniqueId);
        Assert.Equal(SecondId, Assert.Single(plan.Removals).UniqueId);
    }

    [Fact]
    public void A_new_legend_goes_in_the_view_the_choice_picked()
    {
        var choice = LegendTemplateChoice.Decide(null, LegendHostAvailability.DraftingOnly);

        var plan = LegendUpdatePlan.Build(Legend(), DefaultName, host: choice);

        var step = Assert.Single(plan.Steps);
        Assert.Equal(LegendChange.Create, step.Change);
        Assert.Equal(LegendHostKind.DraftingView, step.Host);
        Assert.Contains("繪圖視圖", step.Text);
        Assert.False(plan.BlockedByHost);
    }

    [Fact]
    public void With_nowhere_to_put_a_legend_nothing_is_planned_and_the_reason_is_not_said_twice()
    {
        var choice = LegendTemplateChoice.Decide(null, LegendHostAvailability.None);

        var plan = LegendUpdatePlan.Build(Legend(), DefaultName, host: choice);

        Assert.True(plan.BlockedByHost);
        Assert.Empty(plan.Steps);
        Assert.Null(plan.Target);

        // The choice already carries the warning the user can act on; repeating it here would put
        // the same sentence on the screen twice.
        Assert.Empty(plan.ManualActions);
        Assert.Single(choice.Warnings);
        Assert.Contains("這次不建立圖例", plan.Summary);

        // 驗證清單 C-33: this wording already says what will not happen, so it is left in its own
        // voice rather than being prefixed into「本次計畫：…這次不建立圖例。」
        Assert.Equal("沒有可用的圖例視圖或繪圖視圖類型，這次不建立圖例。", plan.Summary);
    }

    [Fact]
    public void A_plan_with_nowhere_to_put_a_legend_is_not_an_empty_plan()
    {
        // IsEmpty is the one case a caller may report nothing at all. A blocked plan has no steps
        // either, so reading "no steps" as "nothing to do" would print a sheet with no legend and
        // no word about why — exactly what the fallback exists to prevent.
        var blocked = LegendUpdatePlan.Build(
            Legend(),
            DefaultName,
            host: LegendTemplateChoice.Decide(null, LegendHostAvailability.None));

        Assert.True(blocked.BlockedByHost);
        Assert.Empty(blocked.Steps);
        Assert.False(blocked.IsEmpty);

        // The genuinely-nothing-to-do plan still reports empty.
        var legend = Legend();
        var unchanged = LegendUpdatePlan.Build(
            legend,
            DefaultName,
            new[] { FirstId },
            new[] { Existing(FirstId, DefaultName, ContentOf(legend)) });

        Assert.True(unchanged.IsEmpty);
        Assert.False(unchanged.BlockedByHost);
    }

    [Fact]
    public void An_existing_drafting_view_legend_is_kept_and_flagged_once_a_legend_view_becomes_possible()
    {
        var legend = Legend();
        var choice = LegendTemplateChoice.Decide(null, LegendHostAvailability.WithLegend());

        var plan = LegendUpdatePlan.Build(
            legend,
            DefaultName,
            new[] { FirstId },
            new[] { Existing(FirstId, "圖例（繪圖視圖）", ContentOf(legend), LegendHostKind.DraftingView) },
            host: choice);

        var step = Assert.Single(plan.Steps);
        Assert.Equal(LegendChange.Unchanged, step.Change);
        Assert.Equal(LegendHostKind.DraftingView, step.Host);

        var manual = Assert.Single(plan.ManualActions);
        Assert.Contains("是繪圖視圖", manual.Reason);
        Assert.Contains("沿用", manual.Reason);
        Assert.Contains("刪除", manual.Suggestion);
    }

    [Fact]
    public void An_existing_legend_view_is_not_flagged_when_it_is_already_the_right_kind()
    {
        var legend = Legend();
        var choice = LegendTemplateChoice.Decide(null, LegendHostAvailability.WithLegend());

        var plan = LegendUpdatePlan.Build(
            legend,
            DefaultName,
            new[] { FirstId },
            new[] { Existing(FirstId, "圖例", ContentOf(legend)) },
            host: choice);

        Assert.Empty(plan.ManualActions);
    }

    [Fact]
    public void The_same_view_read_twice_is_one_view()
    {
        var legend = Legend();

        var plan = LegendUpdatePlan.Build(
            legend,
            DefaultName,
            new[] { FirstId, FirstId },
            new[] { Existing(FirstId, "圖例", ContentOf(legend)), Existing(FirstId, "圖例", ContentOf(legend)) });

        Assert.Single(plan.Steps);
        Assert.Empty(plan.Removals);
    }

    [Fact]
    public void A_legend_needs_a_name_to_be_created_with()
    {
        Assert.Throws<ArgumentException>(() => LegendUpdatePlan.Build(Legend(), "   "));
        Assert.Throws<ArgumentNullException>(() => LegendUpdatePlan.Build(null!, DefaultName));
    }

    [Fact]
    public void A_step_about_an_existing_view_has_to_say_which_one()
    {
        Assert.Throws<ArgumentException>(() =>
            new LegendUpdateStep(LegendChange.Update, DefaultName, LegendHostKind.Legend));
        Assert.Throws<ArgumentException>(() =>
            new LegendUpdateStep(LegendChange.Remove, DefaultName, LegendHostKind.Legend, "  "));
        Assert.Throws<ArgumentException>(() =>
            new LegendUpdateStep(LegendChange.Create, DefaultName, LegendHostKind.Legend, FirstId));
    }

    [Fact]
    public void An_existing_legend_is_identified_by_a_unique_id_and_a_name()
    {
        Assert.Throws<ArgumentException>(() => new ExistingLegendView(" ", DefaultName));
        Assert.Throws<ArgumentException>(() => new ExistingLegendView(FirstId, " "));
        Assert.Equal(LegendContent.Empty, new ExistingLegendView(FirstId, DefaultName).Content);
    }

    [Fact]
    public void The_content_compared_is_everything_the_legend_prints_including_the_empty_notices()
    {
        var content = ContentOf(Legend());

        // All seven sections and all three blocks are always printed (table spec §3.3); a block with
        // no rows prints its notice, and a legend that lost it would read as a block nobody looked at.
        Assert.Contains("構件類型與防火時效對照", content.Lines);
        Assert.Contains("沒有檢討紀錄。", content.Lines);
        Assert.Equal(Red, Assert.Single(content.Swatches));

        // The statute is content too: a table whose clause was edited by hand has to come out as a
        // change rather than as 「已經是這樣了」.
        Assert.Equal(
            ReviewTableSections.All.First().HeadingText,
            content.Lines[0]);
        Assert.Contains(
            ReviewTableSections.Definition(ReviewTableSectionKind.VerticalShaft).Clauses[0].Text,
            content.Lines);
    }

    [Fact]
    public void An_unreadable_legend_is_never_mistaken_for_one_that_says_the_right_thing()
    {
        Assert.False(LegendContent.Empty.SameAs(ContentOf(Legend())));
        Assert.False(ContentOf(Legend()).SameAs(null));
        Assert.True(LegendContent.Empty.SameAs(LegendContent.Of(new[] { "  ", string.Empty })));
        Assert.True(LegendContent.Empty.IsEmpty);
    }

    [Fact]
    public void A_legend_is_one_of_the_outputs_the_tool_owns()
    {
        var key = new ManagedOutputKey(Guid.Parse("11111111-2222-3333-4444-555555555555"), ManagedOutputKind.Legend);

        Assert.True(ManagedOutputKey.TryParse(key.ToToken(), out var parsed));
        Assert.Equal(ManagedOutputKind.Legend, parsed.Kind);
        Assert.Equal("防火檢討圖例", ManagedOutputKey.Describe(ManagedOutputKind.Legend));

        // One legend per package, so the key carries no subject.
        Assert.False(ManagedOutputKey.HasSubject(ManagedOutputKind.Legend));
    }

    // ---- what the package remembers afterwards (P4-T05) ----------------------------------------

    [Fact]
    public void The_legend_this_run_printed_is_the_first_the_package_remembers()
    {
        var plan = LegendUpdatePlan.Build(Legend(), DefaultName);

        // The created view's id exists only in the adapter, so it arrives as the target rather than
        // being read out of the list.
        Assert.Equal(new[] { "new-id" }, plan.Remember(Array.Empty<string>(), "new-id"));

        // And when the target was already remembered, it is moved to the front: Build takes the
        // first id that is still there as the legend to update, so a spare left in front of it
        // would be updated next run while the legend on the sheet was planned for deletion.
        Assert.Equal(
            new[] { SecondId, FirstId },
            LegendUpdatePlan.Build(Legend(), DefaultName).Remember(new[] { FirstId, SecondId }, SecondId));
    }

    [Fact]
    public void A_legend_the_user_deleted_stops_being_remembered()
    {
        var plan = LegendUpdatePlan.Build(
            Legend(),
            DefaultName,
            new[] { FirstId, SecondId },
            new[] { Existing(SecondId, "圖例") });

        Assert.Equal(new[] { FirstId }, plan.ForgottenUniqueIds);
        Assert.Equal(new[] { SecondId }, plan.Remember(new[] { FirstId, SecondId }, SecondId));
    }

    [Fact]
    public void A_removal_that_did_not_happen_keeps_the_legend_in_the_record()
    {
        var plan = LegendUpdatePlan.Build(
            Legend(),
            DefaultName,
            new[] { FirstId, SecondId },
            new[] { Existing(FirstId, "圖例"), Existing(SecondId, "多餘的圖例") });

        Assert.Equal(LegendChange.Remove, Assert.Single(plan.Removals).Change);

        // Carried out: forgotten. Refused by Revit, or blocked because the mark had gone: the view
        // is still in the project, and forgetting it would leave it orphaned with nothing left that
        // knows it was ever the tool's.
        Assert.Equal(new[] { FirstId }, plan.Remember(new[] { FirstId, SecondId }, FirstId, new[] { SecondId }));
        Assert.Equal(new[] { FirstId, SecondId }, plan.Remember(new[] { FirstId, SecondId }, FirstId));
    }

    [Fact]
    public void A_spare_legend_on_somebody_elses_sheet_stays_in_the_record()
    {
        var plan = LegendUpdatePlan.Build(
            Legend(),
            DefaultName,
            new[] { FirstId, SecondId },
            new[] { Existing(FirstId, "圖例"), Existing(SecondId, "多餘的圖例", otherSheetName: "A-02 其他圖紙") });

        // Reported rather than deleted, so it is still there and still the package's.
        Assert.Empty(plan.Removals);
        Assert.Single(plan.ManualActions);
        Assert.Equal(new[] { FirstId, SecondId }, plan.Remember(new[] { FirstId, SecondId }, FirstId));
    }

    [Fact]
    public void A_run_that_printed_no_legend_still_prunes_the_record()
    {
        var plan = LegendUpdatePlan.Build(
            Legend(),
            DefaultName,
            new[] { FirstId },
            Array.Empty<ExistingLegendView>(),
            null,
            LegendTemplateChoice.Decide(null, LegendHostAvailability.None));

        Assert.True(plan.BlockedByHost);

        // No target, so nothing is put in front; the id of the view the user deleted is dropped all
        // the same, or the package would carry a dead id for ever.
        Assert.Empty(plan.Remember(new[] { FirstId }));
    }

    [Fact]
    public void The_remembered_ids_are_stored_the_way_the_package_stores_them()
    {
        var plan = LegendUpdatePlan.Build(Legend(), DefaultName);

        // Trimmed, blanks dropped, duplicates dropped — ReviewPackage normalises its own list the
        // same way, so a record written from this comes back unchanged and a re-run does not report
        // a difference that is only spelling.
        Assert.Equal(
            new[] { FirstId, SecondId },
            plan.Remember(new[] { " " + FirstId + " ", SecondId, FirstId, string.Empty, "   " }));

        Assert.Equal(new[] { FirstId }, plan.Remember(new[] { FirstId }, "  "));
        Assert.Equal(new[] { FirstId }, plan.Remember(null, " " + FirstId + " "));
    }
}
