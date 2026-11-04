using System;
using System.Collections.Generic;
using System.Linq;
using BuildingRegulationReview.Application.Candidates;
using BuildingRegulationReview.Application.Checks;
using BuildingRegulationReview.Application.Documentation;
using BuildingRegulationReview.Application.RegionEditing;
using BuildingRegulationReview.Application.Reviews;
using BuildingRegulationReview.Domain.Regions;
using BuildingRegulationReview.Domain.Reviews;
using BuildingRegulationReview.Domain.Rules.Expressions;
using Xunit;
using Model = BuildingRegulationReview.Core.Tests.Reviews.ReviewRunValidityTests.Model;

namespace BuildingRegulationReview.Core.Tests.Documentation;

/// <summary>
/// P4-T03 / P4-T3R / spec 12.2: what <see cref="ReviewLegend.Build"/> puts on the sheet — the seven
/// sections of the 送審檢討表 (their conclusions summed up from the run, 檢討表規格 §5.1) and the
/// three blocks beside them: the Type-to-防火時效 table (spec 11.5 item 7「按 Type 彙總，不為每個
/// Instance 重複列出」), what the colours on the plan mean, and the rule version, time and state the
/// sheet rests on (spec 12.4).
/// </summary>
public sealed class ReviewLegendTests
{
    private static readonly Guid PackageId = Guid.Parse("11111111-2222-3333-4444-555555555555");
    private static readonly Guid RunId = Guid.Parse("77777777-0000-0000-0000-000000000001");
    private static readonly Guid ZoneA = Guid.Parse("aaaaaaaa-0000-0000-0000-00000000000a");
    private static readonly Guid ZoneB = Guid.Parse("aaaaaaaa-0000-0000-0000-00000000000b");
    private static readonly DateTime Started = new DateTime(2026, 10, 31, 2, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Ended = Started.AddMinutes(2);

    private static int _next;

    private static ReviewValue Area(double squareMeters) => ReviewValue.Quantity(squareMeters, ReviewUnit.SquareMeter);
    private static ReviewValue Minutes(double minutes) => ReviewValue.Quantity(minutes, ReviewUnit.Minute);

    private static ReviewResult Result(
        string checkType,
        ReviewStatus status,
        ReviewValue? actual,
        ReviewValue? required,
        RuleComparator? comparator,
        string legalReference,
        string? message = null,
        string? subject = null,
        Guid? zoneId = null,
        IEnumerable<ReviewEvidenceItem>? evidence = null) =>
        new ReviewResult(
            Guid.Parse($"66666666-0000-0000-0000-{++_next:D12}"),
            RunId,
            PackageId,
            checkType,
            new[] { subject ?? "subject-" + _next },
            (zoneId ?? ZoneA).ToString("D"),
            status,
            actual,
            required,
            "tw-bcr-test",
            "3",
            legalReference,
            message ?? (ReviewSummaryRow.RequiresReason(status) ? "原因說明" : null),
            new ReviewEvidence((evidence ?? Enumerable.Empty<ReviewEvidenceItem>())
                .Concat(new[] { new ReviewEvidenceItem("zone.name", ReviewValue.OfText(zoneId == ZoneB ? "B 區" : "A 區")) })),
            comparator: comparator);

    private static ReviewResult AreaResult(
        ReviewStatus status = ReviewStatus.Pass,
        double actual = 1480,
        double required = 1500,
        Guid? zoneId = null) =>
        Result(ReviewCheckTypes.CompartmentArea, status, Area(actual), Area(required), RuleComparator.LessOrEqual,
            "建築技術規則建築設計施工編第79條第1項", zoneId: zoneId);

    private static ReviewResult ExemptionResult() =>
        Result(ReviewCheckTypes.AreaExemption, ReviewStatus.NotApplicable, null, null, null,
            "建築技術規則建築設計施工編第79條之1第1項");

    /// <summary>One 構件防火時效 result, with the evidence the 檢討表 folds a Type by.</summary>
    private static ReviewResult Rating(
        string typeName,
        ReviewStatus status = ReviewStatus.Pass,
        double? provided = 60,
        double? required = 60,
        RuleComparator? comparator = RuleComparator.GreaterOrEqual,
        CandidateCategory category = CandidateCategory.Wall,
        string? subject = null,
        Guid? zoneId = null) =>
        Result(
            ReviewCheckTypes.FireResistance,
            status,
            provided is double p ? Minutes(p) : null,
            required is double r ? Minutes(r) : null,
            comparator,
            "建築技術規則建築設計施工編第79條第1項",
            subject: subject,
            zoneId: zoneId,
            evidence: TypeEvidence(typeName, category));

    /// <summary>The evidence the 檢討表 reads a 類別 and a Type off (<c>source.*</c>).</summary>
    private static IEnumerable<ReviewEvidenceItem> TypeEvidence(
        string typeName,
        CandidateCategory category = CandidateCategory.Wall) =>
        new[]
        {
            new ReviewEvidenceItem("source.category", ReviewValue.OfText(CandidateCategories.RuleText(category))),
            new ReviewEvidenceItem("source.typeUniqueId", ReviewValue.OfText(typeName)),
            new ReviewEvidenceItem("source.typeName", ReviewValue.OfText(typeName))
        };

    private static ReviewRun Run(params ReviewResult[] results) =>
        new ReviewRun(RunId, PackageId, "tw-bcr-fire", "2026.1", 1, Started).Complete(results, Ended);

    private static ReviewSummary Summary(params ReviewResult[] results) =>
        ReviewSummary.Build(ReviewTable.Build(Run(results)));

    private static ReviewLegendModel Legend(params ReviewResult[] results) => ReviewLegend.Build(Summary(results));

    /// <summary>The same results as storage 1.1 hands them back: no 比較符號 saved with any of them.</summary>
    private static ReviewSummary LegacySummary(params ReviewResult[] results)
    {
        var record = ReviewRunStorageMapper.ToRecord(Run(results));
        record.SchemaVersion = ReviewRunStorageMapper.ComparatorlessSchemaVersion;
        foreach (var result in record.Results) result.Comparator = string.Empty;
        return ReviewSummary.Build(ReviewTable.Build(ReviewRunStorageMapper.FromRecord(record)));
    }

    private static IReadOnlyList<LegendRow> Rows(ReviewLegendModel legend, LegendBlockKind kind) =>
        legend.Block(kind).Rows;

    private static string Value(ReviewLegendModel legend, LegendBlockKind kind, string label) =>
        Rows(legend, kind).Single(row => row.Label == label).Value;

    private static WrittenZoneArea Zone(Guid zoneId, string name, string hex) =>
        new WrittenZoneArea(zoneId, name, ZoneColor.FromHex(hex), null, null);

    private static IReadOnlyList<LegendRow> Verdict(ReviewLegendModel legend, ReviewTableSectionKind kind) =>
        legend.Section(kind).Verdict;

    // --- 一、面積區劃（檢討表規格 §5.1）-------------------------------------------------------------

    [Fact]
    public void The_first_section_sums_up_the_area_results_and_lists_nothing_when_they_all_pass()
    {
        var legend = Legend(AreaResult());

        // 全數符合: one 「◎…→OK」 line and no detail under it — a 送審 table does not list 區劃 a
        // reader has nothing to do about (table spec §5.1).
        var row = Assert.Single(Verdict(legend, ReviewTableSectionKind.CompartmentArea));
        Assert.Equal(ReviewStatus.Pass, row.Status);
        Assert.StartsWith(ReviewTableVerdict.Mark, row.Text);
        Assert.EndsWith(ReviewTableVerdict.Arrow + ReviewTableVerdict.PassVerdict, row.Text);
        Assert.Contains(ReviewLegend.AreaSubject, row.Text);
    }

    [Fact]
    public void A_failing_area_is_counted_in_the_conclusion_and_listed_under_it()
    {
        var legend = Legend(
            AreaResult(),
            AreaResult(ReviewStatus.Fail, 1620, 1500, ZoneB));

        var rows = Verdict(legend, ReviewTableSectionKind.CompartmentArea);
        Assert.Equal(2, rows.Count);
        Assert.Equal(ReviewStatus.Fail, rows[0].Status);
        Assert.Contains("共 2 處，其中 1 處未符合", rows[0].Text);
        Assert.EndsWith(ReviewTableVerdict.Arrow + "未符合", rows[0].Text);

        // 「逐列列出未符合的區劃」: the failing line is the summary's own, so it carries the 區劃, the
        // numbers, the clause and the result the 檢討表 is traced by.
        Assert.Contains("B 區", rows[1].Text);
        Assert.Equal(ReviewStatus.Fail, rows[1].Status);
        Assert.NotNull(rows[1].ResultId);
    }

    [Fact]
    public void Insufficient_data_is_never_printed_as_a_pass()
    {
        var legend = Legend(
            AreaResult(),
            Result(ReviewCheckTypes.CompartmentArea, ReviewStatus.InsufficientData, null, null, null,
                "建築技術規則建築設計施工編第79條第1項", "區劃用途未填", zoneId: ZoneB));

        var rows = Verdict(legend, ReviewTableSectionKind.CompartmentArea);
        Assert.Contains("1 處待確認", rows[0].Text);
        Assert.Equal(ReviewStatus.InsufficientData, rows[0].Status);
        Assert.DoesNotContain(ReviewTableVerdict.PassVerdict, rows[0].Text);
        Assert.Contains("區劃用途未填", string.Join("\n", rows.Select(row => row.Text)));
    }

    /// <summary>
    /// 第79條之1 is the one exception to the number above it, so it is summed up with it: a 區劃 whose
    /// area row reads 不適用 with no exemption line beside it says nothing about why.
    /// </summary>
    [Fact]
    public void The_exemption_of_article_79_1_is_summed_up_with_the_area_it_excepts()
    {
        var legend = Legend(AreaResult(ReviewStatus.NotApplicable), ExemptionResult());

        var rows = Verdict(legend, ReviewTableSectionKind.CompartmentArea);
        var conclusion = rows[0].Text;

        // Two results, both 不適用: the section was reviewed and nothing in it had to meet the limit.
        // That is a finding of its own and it is not a pass.
        Assert.Contains("共 2 處", conclusion);
        Assert.Equal(ReviewStatus.NotApplicable, rows[0].Status);
        Assert.DoesNotContain(ReviewTableVerdict.PassVerdict, conclusion);
    }

    [Fact]
    public void A_run_with_no_results_still_prints_every_block_and_says_which_are_empty()
    {
        var legend = Legend();

        Assert.True(legend.Block(LegendBlockKind.FireResistanceByType).IsEmpty);
        Assert.True(legend.Block(LegendBlockKind.ColorKey).IsEmpty);
        Assert.Equal(new[] { "本工作包沒有構件防火時效檢討結果。" }, legend.Block(LegendBlockKind.FireResistanceByType).Lines);

        // The stamp is never empty: a sheet always says what rules at what time produced it.
        Assert.False(legend.Block(LegendBlockKind.RunStamp).IsEmpty);
    }

    // --- 構件類型與防火時效對照（spec 11.5 item 7）----------------------------------------------------

    [Fact]
    public void A_type_is_one_line_however_many_elements_carry_it()
    {
        var legend = Legend(
            Rating("RC15", subject: "wall-1"),
            Rating("RC15", subject: "wall-2"),
            Rating("RC15", subject: "wall-3", zoneId: ZoneB),
            Rating("RC24", subject: "wall-4"));

        var rows = Rows(legend, LegendBlockKind.FireResistanceByType);

        Assert.Equal(new[] { "牆：RC15", "牆：RC24" }, rows.Select(row => row.Label));
        Assert.DoesNotContain(rows, row => row.Text.Contains("wall-"));
    }

    [Fact]
    public void A_type_line_prints_the_designed_rating_against_the_required_one()
    {
        var legend = Legend(Rating("RC15", provided: 90, required: 60));

        Assert.Equal(
            "設計 90.00 分鐘 ≧ 法規要求 60.00 分鐘；符合（符合 1／未符合 0／待確認 0／不適用 0）",
            Value(legend, LegendBlockKind.FireResistanceByType, "牆：RC15"));
    }

    /// <summary>
    /// One Type can owe different ratings in different 區劃, and the line that said only one of them
    /// would be read as the requirement for all of them.
    /// </summary>
    [Fact]
    public void A_type_that_owes_two_different_ratings_shows_both_smallest_first()
    {
        var legend = Legend(
            Rating("RC15", required: 120, subject: "wall-1"),
            Rating("RC15", required: 60, subject: "wall-2", zoneId: ZoneB));

        Assert.Contains(
            "法規要求 60.00 分鐘、120.00 分鐘",
            Value(legend, LegendBlockKind.FireResistanceByType, "牆：RC15"));
    }

    [Fact]
    public void Past_three_distinct_values_the_line_says_how_many_there_are()
    {
        var legend = Legend(Enumerable.Range(1, 4)
            .Select(i => Rating("RC15", required: 30 * i, provided: 240, subject: "wall-" + i))
            .ToArray());

        Assert.Contains(
            "法規要求 30.00 分鐘、60.00 分鐘、90.00 分鐘 等 4 種",
            Value(legend, LegendBlockKind.FireResistanceByType, "牆：RC15"));
    }

    [Fact]
    public void A_rating_nobody_could_read_is_printed_as_missing_and_printed_last()
    {
        var legend = Legend(
            Rating("RC15", subject: "wall-1"),
            Rating("RC15", ReviewStatus.InsufficientData, provided: null, required: 60, comparator: null, subject: "wall-2"));

        var value = Value(legend, LegendBlockKind.FireResistanceByType, "牆：RC15");
        Assert.Contains("設計 60.00 分鐘、—", value);
        Assert.Contains("資料不足（符合 1／未符合 0／待確認 1／不適用 0）", value);
    }

    /// <summary>
    /// Absent last holds whatever the values are, including the 設計值 a check could not read as a
    /// time: 「—」 sorts before 「一小時」 by code point, so without the rule the missing value would
    /// lead the line it belongs at the end of.
    /// </summary>
    [Fact]
    public void A_missing_value_is_printed_last_even_beside_one_that_is_not_a_number()
    {
        var legend = Legend(
            Result(ReviewCheckTypes.FireResistance, ReviewStatus.ManualReview, ReviewValue.OfText("一小時"), Minutes(60),
                null, "建築技術規則建築設計施工編第79條第1項",
                message: "設計防火時效不是時間，請人工判斷", subject: "wall-1", evidence: TypeEvidence("RC15")),
            Rating("RC15", ReviewStatus.InsufficientData, provided: null, required: 60, comparator: null, subject: "wall-2"));

        Assert.Contains("設計 一小時、—", Value(legend, LegendBlockKind.FireResistanceByType, "牆：RC15"));
    }

    /// <summary>
    /// Half the lines comparing one way and half another is exactly the case a single sign would
    /// misstate, so the aggregate names the two sides instead of claiming a direction.
    /// </summary>
    [Fact]
    public void A_type_whose_lines_do_not_share_one_sign_claims_no_direction()
    {
        var legend = Legend(
            Rating("RC15", subject: "wall-1", comparator: RuleComparator.GreaterOrEqual),
            Rating("RC15", subject: "wall-2", comparator: RuleComparator.Equal));

        var value = Value(legend, LegendBlockKind.FireResistanceByType, "牆：RC15");
        Assert.Contains("設計 60.00 分鐘／法規要求 60.00 分鐘", value);
        Assert.DoesNotContain("≧", value);
    }

    /// <summary>
    /// The sign of a 1.1 run was worked out from the check type, and the Type line is the one a
    /// reader checks a certificate against — so it carries the same caveat the summary line does.
    /// </summary>
    [Fact]
    public void An_inferred_sign_is_flagged_on_the_type_line_too()
    {
        var legend = ReviewLegend.Build(LegacySummary(Rating("RC15")));

        var value = Value(legend, LegendBlockKind.FireResistanceByType, "牆：RC15");
        Assert.Contains("≧", value);
        Assert.Contains(ReviewSummaryRow.InferredComparatorNote, value);
    }

    [Fact]
    public void A_type_line_with_no_name_to_show_is_still_a_line()
    {
        var legend = Legend(Result(
            ReviewCheckTypes.FireResistance, ReviewStatus.Pass, Minutes(60), Minutes(60),
            RuleComparator.GreaterOrEqual, "第79條第1項",
            evidence: new[] { new ReviewEvidenceItem("source.category", ReviewValue.OfText("Walls")) }));

        Assert.Equal("牆：未知類型", Assert.Single(Rows(legend, LegendBlockKind.FireResistanceByType)).Label);
    }

    // --- 圖面顏色與狀態說明 -------------------------------------------------------------------------

    [Fact]
    public void Red_is_explained_when_the_drawing_has_any()
    {
        var legend = Legend(AreaResult(ReviewStatus.Fail, actual: 1680, required: 1500));

        // A 區劃面積 failure is painted as a filled region and nothing else, so that is all the
        // block says: naming the element override too would describe a mark this sheet has not got.
        var row = Assert.Single(Rows(legend, LegendBlockKind.ColorKey));
        Assert.Equal("未符合區劃", row.Label);
        Assert.Equal("紅色填滿區域", row.Value);
        Assert.Equal(ReviewMarkupColors.Fail, row.Color);
        Assert.Equal(ZoneColor.FromHex("#FF0000"), row.Color);
        Assert.Equal(ReviewStatus.Fail, row.Status);
    }

    [Fact]
    public void A_failure_on_an_element_is_explained_as_an_override_and_not_as_a_region()
    {
        var legend = Legend(AreaResult(), Rating("RC15", ReviewStatus.Fail, provided: 30, required: 60));

        var row = Assert.Single(Rows(legend, LegendBlockKind.ColorKey));
        Assert.Equal("未符合構件與開口", row.Label);
        Assert.Equal("紅色元素顯示覆寫", row.Value);
    }

    /// <summary>
    /// The host view cannot override an element of a linked model, so <see cref="ReviewMarkupPlan"/>
    /// skips it and nothing on the sheet is red. Explaining red here would be the legend's one
    /// unforgivable error: naming a colour the reader cannot find.
    /// </summary>
    [Fact]
    public void A_package_whose_only_failure_sits_in_a_linked_model_explains_no_red()
    {
        var linked = Result(
            ReviewCheckTypes.FireResistance,
            ReviewStatus.Fail,
            Minutes(30),
            Minutes(60),
            RuleComparator.GreaterOrEqual,
            "建築技術規則建築設計施工編第79條第1項",
            evidence: TypeEvidence("RC15").Concat(new[]
            {
                new ReviewEvidenceItem("source.linkInstanceUniqueId", ReviewValue.OfText("link-instance-1"))
            }));

        var table = ReviewTable.Build(Run(AreaResult(), linked));
        Assert.True(Assert.Single(table.Entries, entry => entry.EffectiveStatus == ReviewStatus.Fail).IsLinked);

        var legend = ReviewLegend.Build(ReviewSummary.Build(table));

        Assert.True(legend.Block(LegendBlockKind.ColorKey).IsEmpty);

        // And the plan agrees: it paints nothing and says why.
        var markup = ReviewMarkupPlan.Build(table, Array.Empty<CandidateZone>());
        Assert.True(markup.IsSuccess, markup.Error.ToString());
        Assert.Empty(markup.Value.Overrides);
        Assert.Empty(markup.Value.Regions);
    }

    [Fact]
    public void A_package_with_nothing_failing_explains_no_red()
    {
        var legend = Legend(AreaResult(), Rating("RC15"));

        Assert.True(legend.Block(LegendBlockKind.ColorKey).IsEmpty);
        Assert.Equal(new[] { "本圖沒有以顏色標示的項目。" }, legend.Block(LegendBlockKind.ColorKey).Lines);
    }

    /// <summary>
    /// A stale failure is never painted (<see cref="ReviewMarkupPlan"/>, spec 13.1), so a legend that
    /// explained red would send a reader looking for a mark that was never made.
    /// </summary>
    [Fact]
    public void A_stale_failure_is_not_explained_as_red_because_it_is_never_painted()
    {
        var model = new Model();
        var run = Reviews.ReviewTableTests.ReviewAll(model, areaLimitM2: 50);
        var stale = ReviewRunValidity.Evaluate(
            run, model.Baseline(), Reviews.ReviewRunValidityTests.RuleSetId, "9.9", 1);
        var summary = ReviewSummary.Build(ReviewTable.Build(run, stale));

        Assert.True(summary.IsStale);
        Assert.Contains(summary.Rows, row => row.Status == ReviewStatus.Fail);
        Assert.True(ReviewLegend.Build(summary).Block(LegendBlockKind.ColorKey).IsEmpty);
    }

    /// <summary>
    /// Given the very plan the adapter draws from, the block names the marks that exist and counts
    /// them, rather than describing a convention.
    /// </summary>
    [Fact]
    public void The_colour_block_names_the_marks_the_review_view_actually_draws()
    {
        var model = new Model();
        model.Ratings["type-a"] = 30;
        var run = Reviews.ReviewTableTests.ReviewAll(model, areaLimitM2: 50);
        var table = ReviewTable.Build(run);
        var markup = ReviewMarkupPlan.Build(table, model.Set().Zones);
        Assert.True(markup.IsSuccess, markup.Error.ToString());

        var legend = ReviewLegend.Build(ReviewSummary.Build(table), markup: markup.Value);

        var rows = Rows(legend, LegendBlockKind.ColorKey);
        Assert.Equal(
            $"紅色填滿區域（{markup.Value.Regions.Count} 處）",
            rows.Single(row => row.Label == "未符合區劃").Value);
        Assert.Equal(
            $"紅色元素顯示覆寫（{markup.Value.Overrides.Count} 個元素）",
            rows.Single(row => row.Label == "未符合構件與開口").Value);
        Assert.All(rows, row => Assert.Equal(ReviewMarkupColors.Fail, row.Color));
        Assert.True(markup.Value.Overrides.Count > 0);
    }

    [Fact]
    public void A_markup_plan_built_for_another_run_is_refused()
    {
        var model = new Model();
        var other = Guid.Parse("55555555-0000-0000-0000-000000000009");
        var run = Reviews.ReviewTableTests.ReviewAll(model, areaLimitM2: 50);
        var elsewhere = Reviews.ReviewTableTests.ReviewAll(model, areaLimitM2: 50, runId: other);
        var markup = ReviewMarkupPlan.Build(ReviewTable.Build(elsewhere), model.Set().Zones);
        Assert.True(markup.IsSuccess, markup.Error.ToString());

        Assert.Throws<ArgumentException>(() => ReviewLegend.Build(
            ReviewSummary.Build(ReviewTable.Build(run)), markup: markup.Value));
    }

    [Fact]
    public void A_zone_is_listed_once_whatever_it_is_cut_into_and_only_if_this_package_reviewed_it()
    {
        var foreign = Guid.Parse("bbbbbbbb-0000-0000-0000-00000000000f");
        var legend = ReviewLegend.Build(
            Summary(AreaResult(), AreaResult(zoneId: ZoneB)),
            new[]
            {
                Zone(ZoneA, "A 區", "#4E79A7"),
                Zone(ZoneA, "A 區", "#4E79A7"),
                Zone(ZoneB, "B 區", "#F28E2B"),
                Zone(foreign, "別的套件", "#E15759")
            });

        var rows = Rows(legend, LegendBlockKind.ColorKey);
        Assert.Equal(new[] { "A 區", "B 區" }, rows.Select(row => row.Label));
        Assert.Equal("區劃底色 #4E79A7", rows[0].Value);
        Assert.Equal(ZoneColor.FromHex("#F28E2B"), rows[1].Color);
    }

    [Fact]
    public void A_zone_with_no_name_is_listed_by_its_id_rather_than_dropped()
    {
        var legend = ReviewLegend.Build(Summary(AreaResult()), new[] { Zone(ZoneA, "  ", "#4E79A7") });

        Assert.Equal(ZoneA.ToString("D"), Assert.Single(Rows(legend, LegendBlockKind.ColorKey)).Label);
    }

    // --- 法規版本、檢討時間及執行狀態（spec 12.2、12.4）----------------------------------------------

    [Fact]
    public void The_stamp_prints_the_rule_version_the_time_the_state_and_what_to_trace_it_by()
    {
        var summary = Summary(AreaResult());
        var legend = ReviewLegend.Build(summary);

        // Spec 12.4: 圖紙標示的規則版本與 ReviewRun 完全一致.
        Assert.Equal(summary.Table.Run.RuleSetVersion, Value(legend, LegendBlockKind.RunStamp, "規則版本"));
        Assert.Equal("tw-bcr-fire", Value(legend, LegendBlockKind.RunStamp, "規則集"));
        Assert.Equal(summary.ReviewedAtText, Value(legend, LegendBlockKind.RunStamp, "檢討時間"));
        Assert.Equal("已完成", Value(legend, LegendBlockKind.RunStamp, "執行狀態"));
        Assert.Equal("符合（符合 1／未符合 0／待確認 0／不適用 0）", Value(legend, LegendBlockKind.RunStamp, "檢討結果"));
        Assert.Equal(PackageId.ToString("D"), Value(legend, LegendBlockKind.RunStamp, "工作包"));
        Assert.Equal(RunId.ToString("D"), Value(legend, LegendBlockKind.RunStamp, "檢討紀錄"));
        Assert.DoesNotContain(Rows(legend, LegendBlockKind.RunStamp), row => row.Label == "過期提醒");
    }

    [Fact]
    public void A_run_that_never_closed_says_so_where_its_time_would_be()
    {
        var run = new ReviewRun(RunId, PackageId, "tw-bcr-fire", "2026.1", 1, Started);
        var legend = ReviewLegend.Build(ReviewSummary.Build(ReviewTable.Build(run)));

        Assert.Equal(ReviewSummary.NotCompletedText, Value(legend, LegendBlockKind.RunStamp, "檢討時間"));
        Assert.Equal("執行中", Value(legend, LegendBlockKind.RunStamp, "執行狀態"));
        Assert.Equal("未檢討（符合 0／未符合 0／待確認 0／不適用 0）", Value(legend, LegendBlockKind.RunStamp, "檢討結果"));
    }

    /// <summary>
    /// Spec 12.4「過期結果不得標示為正式完成圖說」 — in the summary's own words, so the legend and the
    /// note under the table cannot drift apart.
    /// </summary>
    [Fact]
    public void A_stale_run_carries_the_summarys_own_warning_into_the_stamp()
    {
        var model = new Model();
        var run = Reviews.ReviewTableTests.ReviewAll(model);
        var summary = ReviewSummary.Build(ReviewTable.Build(
            run,
            ReviewRunValidity.Evaluate(run, model.Baseline(), Reviews.ReviewRunValidityTests.RuleSetId, "9.9", 1)));

        var value = Value(ReviewLegend.Build(summary), LegendBlockKind.RunStamp, "過期提醒");

        Assert.Equal(summary.StalenessNote, value);
        Assert.Contains("不得作為正式完成圖說", value);
        Assert.Equal("需更新", ReviewVerdictText.Label(summary.Verdict));

        // This line sits on the same sheet as real citations of 建築技術規則 (第79條, 第79條之1 …).
        // 「規則第12.4節」 was this tool's own spec section, and 建築技術規則's 防火區劃 has no
        // 第12.4節 at all (it is 第四節／第79～86條), so a reader could not have looked it up.
        Assert.DoesNotContain("12.4", value);
        Assert.DoesNotContain("規則第", value);
    }

    [Fact]
    public void The_inferred_sign_caveat_reaches_the_stamp()
    {
        var summary = LegacySummary(AreaResult());
        var legend = ReviewLegend.Build(summary);

        Assert.Equal(summary.InferredComparatorsNote, Value(legend, LegendBlockKind.RunStamp, "比較符號"));
        Assert.Equal(1, summary.InferredComparatorCount);
    }

    [Fact]
    public void Every_state_of_a_run_has_a_word_for_the_sheet()
    {
        foreach (ReviewRunState state in Enum.GetValues(typeof(ReviewRunState)))
            Assert.False(string.IsNullOrWhiteSpace(ReviewRunStateText.Label(state)));
    }

    // --- 排版 ---------------------------------------------------------------------------------------

    /// <summary>
    /// The legend the sheet asks room for is the legend it prints: the slot grows with the blocks the
    /// builder filled, so P4-T04 arranges the real thing rather than an estimate of an empty one.
    /// </summary>
    [Fact]
    public void The_filled_legend_asks_for_more_paper_than_an_empty_one()
    {
        var empty = Legend().SlotRequest("legend", DocumentationSettings.DefaultTextHeightMm);
        var filled = Legend(
                AreaResult(),
                AreaResult(zoneId: ZoneB),
                Rating("RC15"),
                Rating("RC24", subject: "wall-2"))
            .SlotRequest("legend", DocumentationSettings.DefaultTextHeightMm);

        Assert.True(filled.MinHeightMm > empty.MinHeightMm);

        // The width does not grow with the results, and that is the submitted table's own shape: the
        // seven sections quote the statute verbatim on every sheet, and no conclusion line is longer
        // than the longest of those clauses, so the statute is what the column is sized to.
        Assert.Equal(empty.MinWidthMm, filled.MinWidthMm, 9);
        Assert.Equal(SheetSlotKind.Legend, filled.Kind);
    }
}
