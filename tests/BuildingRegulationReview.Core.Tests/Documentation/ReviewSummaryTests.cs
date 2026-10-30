using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using BuildingRegulationReview.Application.Checks;
using BuildingRegulationReview.Application.Documentation;
using BuildingRegulationReview.Application.ReviewPackages;
using BuildingRegulationReview.Application.Reviews;
using BuildingRegulationReview.Application.Rules;
using BuildingRegulationReview.Domain.ReviewPackages;
using BuildingRegulationReview.Domain.Reviews;
using BuildingRegulationReview.Domain.Rules;
using BuildingRegulationReview.Domain.Rules.Expressions;
using Xunit;

namespace BuildingRegulationReview.Core.Tests.Documentation;

/// <summary>
/// P4-T02 / spec 12.1: 區劃檢討摘要 — 名稱、實際值、規定值、狀態、條文、單位與精度, all six states, and
/// never a line whose reason reduces to 「ok」.
/// </summary>
public sealed class ReviewSummaryTests
{
    private static readonly Guid PackageId = Guid.Parse("11111111-2222-3333-4444-555555555555");
    private static readonly Guid RunId = Guid.Parse("88888888-0000-0000-0000-000000000001");
    private static readonly Guid ZoneA = Guid.Parse("aaaaaaaa-0000-0000-0000-00000000000a");
    private static readonly DateTime Started = new DateTime(2026, 10, 31, 1, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Ended = Started.AddMinutes(1);

    private static ReviewValue Area(double squareMeters) => ReviewValue.Quantity(squareMeters, ReviewUnit.SquareMeter);
    private static ReviewValue Minutes(double minutes) => ReviewValue.Quantity(minutes, ReviewUnit.Minute);

    private static int _next;

    private static ReviewResult Result(
        string checkType,
        ReviewStatus status,
        ReviewValue? actual = null,
        ReviewValue? required = null,
        RuleComparator? comparator = null,
        string? message = null,
        string legalReference = "建築技術規則建築設計施工編第79條第1項",
        IEnumerable<ReviewEvidenceItem>? evidence = null,
        string? subject = null,
        Guid? resultId = null) =>
        new ReviewResult(
            resultId ?? Guid.Parse($"99999999-0000-0000-0000-{++_next:D12}"),
            RunId,
            PackageId,
            checkType,
            new[] { subject ?? "area-a" },
            ZoneA.ToString("D"),
            status,
            actual,
            required,
            "tw-bcr-79-area",
            "3",
            legalReference,
            message ?? (ReviewSummaryRow.RequiresReason(status) ? "原因說明" : null),
            new ReviewEvidence((evidence ?? Enumerable.Empty<ReviewEvidenceItem>())
                .Concat(new[] { new ReviewEvidenceItem("zone.name", ReviewValue.OfText("A 區")) })),
            comparator: comparator);

    private static ReviewRun Run(params ReviewResult[] results) =>
        new ReviewRun(RunId, PackageId, "tw-bcr-fire", "2026.1", 1, Started)
            .Complete(results, Ended);

    private static ReviewSummary Summary(params ReviewResult[] results) =>
        ReviewSummary.Build(ReviewTable.Build(Run(results)));

    /// <summary>
    /// The same results as they come back out of storage 1.1, the shape that stored no 比較符號. It
    /// round-trips through the mapper rather than setting a flag, so the test sees what a model saved
    /// by that build actually produces — including the run remembering which shape it was read from.
    /// </summary>
    private static ReviewRun LegacyRun(params ReviewResult[] results)
    {
        var record = ReviewRunStorageMapper.ToRecord(Run(results));
        record.SchemaVersion = ReviewRunStorageMapper.ComparatorlessSchemaVersion;
        foreach (var result in record.Results) result.Comparator = string.Empty;
        return ReviewRunStorageMapper.FromRecord(record);
    }

    private static ReviewSummary LegacySummary(params ReviewResult[] results) =>
        ReviewSummary.Build(ReviewTable.Build(LegacyRun(results)));

    private static ReviewSummaryRow Only(ReviewSummary summary, string checkType) =>
        Assert.Single(summary.Section(checkType).Rows);

    // --- spec 12.1 的那一行 ---------------------------------------------------------------------

    [Fact]
    public void An_area_line_reads_exactly_the_way_clause_12_1_writes_it()
    {
        var summary = Summary(Result(
            ReviewCheckTypes.CompartmentArea, ReviewStatus.Pass, Area(1480), Area(1500), RuleComparator.LessOrEqual));

        Assert.Equal(
            "A 區：1,480.00 ㎡ ≦ 1,500.00 ㎡ — 符合（建築技術規則建築設計施工編第79條第1項）",
            Only(summary, ReviewCheckTypes.CompartmentArea).Text);
    }

    [Fact]
    public void A_fail_carries_the_results_own_reason_onto_the_paper()
    {
        var summary = Summary(Result(
            ReviewCheckTypes.CompartmentArea, ReviewStatus.Fail, Area(1680.5), Area(1500), RuleComparator.LessOrEqual,
            message: "區劃面積 1680.5 m2 超過規定 1500 m2"));

        var row = Only(summary, ReviewCheckTypes.CompartmentArea);
        Assert.Equal(ReviewStatus.Fail, row.Status);
        Assert.Contains("未符合：區劃面積 1680.5 m2 超過規定 1500 m2", row.Text);
    }

    /// <summary>
    /// Exit criterion「六態輸出完整」: every one of the six states produces a line, and the three that
    /// owe an explanation carry one.
    /// </summary>
    [Fact]
    public void All_six_states_produce_a_line()
    {
        var states = Enum.GetValues(typeof(ReviewStatus)).Cast<ReviewStatus>().ToList();
        var results = states.Select(status => Result(
            ReviewCheckTypes.CompartmentArea,
            status,
            ReviewStatusText.IsComparison(status) ? Area(1480) : null,
            ReviewStatusText.IsComparison(status) ? Area(1500) : null,
            ReviewStatusText.IsComparison(status) ? RuleComparator.LessOrEqual : null,
            message: ReviewSummaryRow.RequiresReason(status) ? $"{ReviewStatusText.Label(status)} 的具體原因" : null));

        var rows = Summary(results.ToArray()).Section(ReviewCheckTypes.CompartmentArea).Rows;

        Assert.Equal(6, rows.Count);
        Assert.Equal(states, rows.Select(r => r.Status));
        Assert.All(rows, row =>
        {
            Assert.NotEmpty(row.Subject);
            Assert.NotEmpty(row.LegalReference);
            Assert.Contains(ReviewStatusText.Label(row.Status), row.Text);
            if (ReviewSummaryRow.RequiresReason(row.Status)) Assert.NotEmpty(row.Reason);
        });
    }

    /// <summary>
    /// The one thing clause 12.1 forbids by name. A stored 說明 is text this layer did not write, so a
    /// sheet must neither print it bare nor fail to build over it: the line keeps it and says what
    /// decided the verdict.
    /// </summary>
    [Fact]
    public void A_stored_reason_that_only_restates_the_verdict_is_qualified_rather_than_printed_bare()
    {
        var summary = Summary(Result(
            ReviewCheckTypes.CompartmentArea, ReviewStatus.Fail, Area(1680), Area(1500), RuleComparator.LessOrEqual,
            message: "ＯＫ"));

        var row = Only(summary, ReviewCheckTypes.CompartmentArea);
        Assert.False(ReviewSummaryRow.IsReasonUntraceable(row.Reason));
        Assert.Contains("tw-bcr-79-area", row.Reason);
        Assert.Contains("版本 3", row.Reason);
        Assert.Contains(row.ResultId!.Value.ToString("D"), row.Reason);
    }

    [Fact]
    public void Every_quantity_on_the_sheet_uses_the_precision_the_settings_ask_for()
    {
        var table = ReviewTable.Build(Run(Result(
            ReviewCheckTypes.CompartmentArea, ReviewStatus.Pass, Area(1480.456), Area(1500), RuleComparator.LessOrEqual)));

        var coarse = ReviewSummary.Build(table, settings: DocumentationSettings.Default.WithAreaDecimals(0));
        var fine = ReviewSummary.Build(table, settings: DocumentationSettings.Default.WithAreaDecimals(3));

        Assert.Equal("1,480 ㎡ ≦ 1,500 ㎡", Only(coarse, ReviewCheckTypes.CompartmentArea).ComparisonText);
        Assert.Equal("1,480.456 ㎡ ≦ 1,500.000 ㎡", Only(fine, ReviewCheckTypes.CompartmentArea).ComparisonText);
        Assert.Equal(0, coarse.Decimals);
    }

    // --- 六種檢討項目 -------------------------------------------------------------------------

    [Fact]
    public void Every_check_type_has_its_own_block_even_when_the_run_produced_none()
    {
        var summary = Summary(Result(
            ReviewCheckTypes.CompartmentArea, ReviewStatus.Pass, Area(1480), Area(1500), RuleComparator.LessOrEqual));

        Assert.Equal(ReviewTable.CheckTypes, summary.Sections.Select(s => s.CheckType));
        Assert.All(ReviewTable.CheckTypes, type => Assert.Equal(ReviewTable.Title(type), summary.Section(type).Title));

        // An empty block is kept and reads 未檢討: a sheet that silently omitted 垂直區劃 could not be
        // told apart from one where 垂直區劃 passed.
        var empty = summary.Section(ReviewCheckTypes.VerticalCompartment);
        Assert.True(empty.IsEmpty);
        Assert.Equal(ReviewStatus.NotRun, empty.Status);
        Assert.Contains("未檢討", empty.Heading);
        Assert.Throws<ArgumentException>(() => summary.Section("NoSuchCheck"));
    }

    [Fact]
    public void A_check_type_this_build_does_not_know_still_gets_onto_the_sheet()
    {
        var summary = Summary(Result("SomeFutureCheck", ReviewStatus.InsufficientData,
            message: "尚未支援的檢討項目也要印出來"));

        var section = summary.Section("SomeFutureCheck");
        Assert.Equal("SomeFutureCheck", section.Title);
        var row = Assert.Single(section.Rows);
        Assert.Equal(ReviewStatus.InsufficientData, row.Status);
        Assert.Contains("尚未支援的檢討項目也要印出來", row.Text);
        Assert.Equal(ReviewVerdict.Pending, summary.Verdict);
    }

    /// <summary>
    /// 垂直區劃規格 §7: 第79條之2第1項 asks two different things of one 管道間維修門, so two lines that
    /// only named the door would be indistinguishable on a sheet.
    /// </summary>
    [Fact]
    public void A_vertical_compartment_line_names_the_requirement_it_answers()
    {
        var rating = new[]
        {
            new ReviewEvidenceItem("source.category", ReviewValue.OfText("Doors")),
            new ReviewEvidenceItem("shaft.requirementLabel", ReviewValue.OfText("管道間維修門之防火時效"))
        };
        var smoke = new[]
        {
            new ReviewEvidenceItem("source.category", ReviewValue.OfText("Doors")),
            new ReviewEvidenceItem("shaft.requirementLabel", ReviewValue.OfText("管道間維修門之遮煙性能"))
        };

        var summary = Summary(
            Result(ReviewCheckTypes.VerticalCompartment, ReviewStatus.Pass, Minutes(60), Minutes(60),
                RuleComparator.GreaterOrEqual, evidence: rating, subject: "door-1",
                legalReference: "建築技術規則建築設計施工編第79條之2第1項"),
            Result(ReviewCheckTypes.VerticalCompartment, ReviewStatus.Fail, ReviewValue.OfText("否"), ReviewValue.OfText("是"),
                RuleComparator.Equal, message: "維修門未標示遮煙性能", evidence: smoke, subject: "door-1",
                legalReference: "建築技術規則建築設計施工編第79條之2第1項"));

        var rows = summary.Section(ReviewCheckTypes.VerticalCompartment).Rows;
        Assert.StartsWith("管道間維修門之防火時效：", rows[0].Subject);
        Assert.StartsWith("管道間維修門之遮煙性能：", rows[1].Subject);
        Assert.NotEqual(rows[0].Subject, rows[1].Subject);
    }

    [Fact]
    public void A_member_line_names_its_category_its_type_and_the_element()
    {
        var evidence = new[]
        {
            new ReviewEvidenceItem("source.category", ReviewValue.OfText("Walls")),
            new ReviewEvidenceItem("source.typeName", ReviewValue.OfText("RC 15cm"))
        };

        var row = Only(
            Summary(Result(ReviewCheckTypes.FireResistance, ReviewStatus.Pass, Minutes(120), Minutes(60),
                RuleComparator.GreaterOrEqual, evidence: evidence, subject: "wall-1")),
            ReviewCheckTypes.FireResistance);

        Assert.Contains("牆", row.Subject);
        Assert.Contains("RC 15cm", row.Subject);
        Assert.Contains("A 區", row.Subject);
        Assert.Equal("120.00 分鐘 ≧ 60.00 分鐘", row.ComparisonText);
    }

    // --- 比較符號：記錄的、推定的、以及不推定的 ----------------------------------------------

    [Fact]
    public void A_recorded_sign_is_printed_and_never_called_inferred()
    {
        var row = Only(
            Summary(Result(ReviewCheckTypes.CompartmentArea, ReviewStatus.Pass, Area(1480), Area(1500), RuleComparator.LessOrEqual)),
            ReviewCheckTypes.CompartmentArea);

        Assert.False(row.ComparatorIsInferred);
        Assert.DoesNotContain(ReviewSummaryRow.InferredComparatorNote, row.Text);
    }

    /// <summary>
    /// A run stored under schema 1.1 has no sign. The three check types whose every rule compares the
    /// same way may be inferred — and the line says it was.
    /// </summary>
    [Theory]
    [InlineData(ReviewCheckTypes.CompartmentArea, "≦")]
    [InlineData(ReviewCheckTypes.FireResistance, "≧")]
    [InlineData(ReviewCheckTypes.OpeningProtection, "＝")]
    public void A_sign_that_was_never_recorded_is_inferred_only_where_every_rule_agrees(string checkType, string sign)
    {
        var summary = LegacySummary(Result(checkType, ReviewStatus.Pass, Area(1480), Area(1500)));
        var row = Only(summary, checkType);

        Assert.True(row.ComparatorIsInferred);
        Assert.Contains(sign, row.ComparisonText);
        Assert.Contains(ReviewSummaryRow.InferredComparatorNote, row.Text);
        Assert.Equal(1, summary.InferredComparatorCount);
        Assert.Contains(summary.Notes, note => note.Contains("1 列的比較符號未隨結果保存"));
    }

    /// <summary>
    /// 帷幕牆區劃交接 mixes <c>&gt;=</c> (投射深度、時效) with <c>==</c> (遮煙性能), and 區劃面積免除
    /// compares nothing at all. Guessing a direction there would print a statement the sheet cannot
    /// take back, so those lines say which value is which and claim no direction.
    /// </summary>
    [Theory]
    [InlineData(ReviewCheckTypes.CompartmentContinuity)]
    [InlineData(ReviewCheckTypes.VerticalCompartment)]
    [InlineData(ReviewCheckTypes.AreaExemption)]
    public void A_check_type_whose_rules_disagree_gets_no_guessed_sign(string checkType)
    {
        var summary = LegacySummary(Result(checkType, ReviewStatus.Pass, Minutes(60), Minutes(30)));
        var row = Only(summary, checkType);

        Assert.Null(row.Comparator);
        Assert.False(row.ComparatorIsInferred);
        Assert.Equal("60.00 分鐘" + ReviewSummaryRow.UnknownComparison + "30.00 分鐘", row.ComparisonText);
        Assert.Equal(0, summary.InferredComparatorCount);
        Assert.DoesNotContain(summary.Notes, note => note.Contains("比較符號未隨結果保存"));
    }

    /// <summary>
    /// The sign is only ever inferred onto a line of a run that could not have stored one. A 1.2 run
    /// stores the sign with every result that compared something, so a result without one — 保留判斷,
    /// 不適用, 歧義 — compared nothing, and a sheet that printed 「≦」 there would state a comparison
    /// nobody made, under a note telling the user to re-run a review that would not change it.
    /// </summary>
    [Theory]
    [InlineData(ReviewCheckTypes.CompartmentArea)]
    [InlineData(ReviewCheckTypes.FireResistance)]
    [InlineData(ReviewCheckTypes.OpeningProtection)]
    public void A_current_run_never_has_a_sign_inferred_onto_a_result_that_compared_nothing(string checkType)
    {
        var summary = Summary(Result(checkType, ReviewStatus.ManualReview,
            message: "區劃範圍有疑義，保留判斷"));
        var row = Only(summary, checkType);

        Assert.Null(row.Comparator);
        Assert.False(row.ComparatorIsInferred);
        Assert.Equal(0, summary.InferredComparatorCount);
        Assert.DoesNotContain(ReviewSummaryRow.InferredComparatorNote, row.Text);
        Assert.DoesNotContain(summary.Notes, note => note.Contains("比較符號未隨結果保存"));
    }

    /// <summary>
    /// A current run that did compare two values and still recorded no sign: the comparison it made
    /// was not one of the six (第79條之2第3項's 挑空免除 asks whether 第一款 is among 第一款或第二款,
    /// which is membership, not 「＝」). The shape it was read from is what settles it — a 1.2 run
    /// stored every sign it had, so an absent one here is a fact about the result, not about the file,
    /// and a sheet must not supply the check type's usual sign to a comparison of a different kind.
    /// </summary>
    [Fact]
    public void A_current_run_that_recorded_no_sign_beside_two_values_is_left_without_one()
    {
        var summary = Summary(Result(ReviewCheckTypes.CompartmentArea, ReviewStatus.Pass, Area(1480), Area(1500)));
        var row = Only(summary, ReviewCheckTypes.CompartmentArea);

        Assert.Null(row.Comparator);
        Assert.False(row.ComparatorIsInferred);
        Assert.Equal("1,480.00 ㎡" + ReviewSummaryRow.UnknownComparison + "1,500.00 ㎡", row.ComparisonText);
        Assert.Equal(0, summary.InferredComparatorCount);
        Assert.DoesNotContain(summary.Notes, note => note.Contains("比較符號未隨結果保存"));
    }

    /// <summary>
    /// The same 保留判斷 line in a 1.1 run: there is no sign to infer there either, because there was
    /// nothing to compare. The run's shape is not on its own a licence to put a sign on a line.
    /// </summary>
    [Fact]
    public void An_old_run_has_no_sign_inferred_onto_a_line_with_nothing_to_compare()
    {
        var summary = LegacySummary(Result(ReviewCheckTypes.CompartmentArea, ReviewStatus.ManualReview,
            message: "區劃範圍有疑義，保留判斷"));
        var row = Only(summary, ReviewCheckTypes.CompartmentArea);

        Assert.Null(row.Comparator);
        Assert.False(row.ComparatorIsInferred);
        Assert.Equal(0, summary.InferredComparatorCount);
        Assert.Equal(ReviewSummaryRow.NoComparison, row.ComparisonText);
    }

    /// <summary>
    /// A result read back from storage keeps the shape it was read under, through the override trail
    /// a reader then applies to it: 加一筆覆寫 must not turn an old run into a current one, or the
    /// signs on the rest of its lines would silently disappear.
    /// </summary>
    [Fact]
    public void An_old_run_keeps_its_shape_through_an_override()
    {
        var result = Result(ReviewCheckTypes.CompartmentArea, ReviewStatus.Fail, Area(1680), Area(1500),
            message: "區劃面積超過規定");
        var legacy = LegacyRun(result);
        Assert.Equal(ReviewRunStorageMapper.ComparatorlessSchemaVersion, legacy.SchemaVersion);

        var overridden = ReviewOverrides.Apply(legacy, result.ResultId, ReviewStatus.Pass,
            "另案核准，檢附核准函 1060814830", "王技師", Ended.AddHours(2));
        Assert.True(overridden.IsSuccess, overridden.Error.ToString());
        Assert.Equal(ReviewRunStorageMapper.ComparatorlessSchemaVersion, overridden.Value.SchemaVersion);

        var row = Only(ReviewSummary.Build(ReviewTable.Build(overridden.Value)), ReviewCheckTypes.CompartmentArea);
        Assert.True(row.ComparatorIsInferred);
        Assert.Contains("≦", row.ComparisonText);
    }

    /// <summary>
    /// The inference policy, checked against the rules it was derived from rather than against a list
    /// written down beside it. A check type may only have its sign inferred while every shipped rule
    /// of that category compares the same way; the day one adds a rule that compares differently —
    /// an 阻熱性 時效 under 防火門窗, say — the 「＝」 on an old run's lines becomes a wrong direction
    /// printed on a drawing, and this is what says so.
    /// </summary>
    [Fact]
    public void The_inference_policy_matches_the_shipped_rules_it_was_derived_from()
    {
        var shipped = ShippedRules();
        var inferredSomewhere = new List<string>();

        foreach (var checkType in ReviewTable.CheckTypes)
        {
            var signs = Enum.TryParse<RuleCategory>(checkType, out var category)
                ? shipped.OfCategory(category).Select(r => r.Requirement.Comparator).Distinct().ToList()
                : new List<RuleComparator>();

            // 區劃面積免除 has no category at all: 第79條之1 does not go through the engine.
            var mayBeInferred = signs.Count == 1;
            var row = Only(
                LegacySummary(Result(checkType, ReviewStatus.Pass, Minutes(60), Minutes(60))),
                checkType);

            Assert.Equal(mayBeInferred, row.ComparatorIsInferred);
            if (mayBeInferred)
            {
                Assert.Equal(signs[0], row.Comparator);
                inferredSomewhere.Add(checkType);
            }
            else
            {
                Assert.Null(row.Comparator);
            }
        }

        // The three the policy names, and only those: a rules file that drifted into agreeing — or out
        // of it — fails above rather than silently changing what a sheet claims.
        Assert.Equal(
            new[] { ReviewCheckTypes.CompartmentArea, ReviewCheckTypes.FireResistance, ReviewCheckTypes.OpeningProtection },
            inferredSomewhere);
    }

    private static CompiledRuleSet ShippedRules()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Rules", "BuiltIn", "fire-review-rules.json");
        var loaded = RuleSetCompiler.Load(JsonSerializer.Deserialize<RuleSetDocument>(File.ReadAllText(path), Json));
        Assert.True(loaded.IsSuccess, loaded.IsSuccess ? string.Empty : loaded.Error.ToString());
        return loaded.Value;
    }

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow
    };

    // --- 人工覆寫（spec 11.8） -----------------------------------------------------------------

    /// <summary>
    /// An override can turn a result that measured nothing into 符合. The line then has no numbers to
    /// print, which is exactly why a reader needs who decided and why — and why the row's
    ///「a verdict prints its numbers」 guard has to make room for a verdict a person made.
    /// </summary>
    [Fact]
    public void An_overridden_line_prints_the_persons_verdict_with_who_decided_and_why()
    {
        var result = Result(ReviewCheckTypes.CompartmentArea, ReviewStatus.InsufficientData,
            message: "區劃未填用途類組，無法決定規定面積");
        var run = Run(result);
        var overridden = ReviewOverrides.Apply(run, result.ResultId, ReviewStatus.Pass,
            "現場已確認為一小時防火構造，檢附試驗報告 TR-118", "王技師", Ended.AddHours(2));
        Assert.True(overridden.IsSuccess, overridden.Error.ToString());

        var row = Only(ReviewSummary.Build(ReviewTable.Build(overridden.Value)), ReviewCheckTypes.CompartmentArea);

        Assert.Equal(ReviewStatus.Pass, row.Status);
        Assert.True(row.VerdictIsManual);
        Assert.Equal(ReviewSummaryRow.NoComparison, row.ComparisonText);
        Assert.Contains("人工覆寫（原為資料不足；王技師", row.Reason);
        Assert.Contains("TR-118", row.Reason);
    }

    /// <summary>
    /// An override awaiting reconfirmation decides nothing (spec 11.8), so the line keeps the computed
    /// verdict — and says one is waiting, which is a reason the sheet is not finished.
    /// </summary>
    [Fact]
    public void An_override_awaiting_reconfirmation_leaves_the_computed_verdict_and_says_so()
    {
        var result = Result(ReviewCheckTypes.CompartmentArea, ReviewStatus.Fail, Area(1680), Area(1500),
            RuleComparator.LessOrEqual, message: "區劃面積超過規定");
        var run = Run(result);
        var overridden = ReviewOverrides.Apply(run, result.ResultId, ReviewStatus.Pass, "另案核准", "王技師", Ended.AddHours(2)).Value;
        var suspended = overridden.WithOverrides(overridden.Overrides.Select(o =>
            o.WithStanding(ReviewOverrideStanding.NeedsReconfirmation, "模型在覆寫後已變更")));

        var row = Only(ReviewSummary.Build(ReviewTable.Build(suspended)), ReviewCheckTypes.CompartmentArea);

        Assert.Equal(ReviewStatus.Fail, row.Status);
        Assert.False(row.VerdictIsManual);
        Assert.Contains("區劃面積超過規定", row.Reason);
        Assert.Contains("待重新確認之人工覆寫（擬改為符合", row.Reason);
    }

    /// <summary>
    /// The one case clause 12.1's reason guard exists for, through the path a sheet actually takes. A
    /// 覆寫原因 of 「ok」 is the whole justification on the line — the rules said 資料不足 — and
    /// wrapping it in 人工覆寫（原為…） is enough to make it look like a sentence to a guard that reads
    /// the whole string. The text a person wrote is kept, and the line says it explains nothing.
    /// </summary>
    [Fact]
    public void An_override_whose_reason_only_restates_the_verdict_is_qualified_on_the_sheet()
    {
        var result = Result(ReviewCheckTypes.CompartmentArea, ReviewStatus.InsufficientData,
            message: "區劃未填用途類組，無法決定規定面積");
        var run = Run(result);
        var overridden = ReviewOverrides.Apply(run, result.ResultId, ReviewStatus.Pass, "ＯＫ", "王技師", Ended.AddHours(2));
        Assert.True(overridden.IsSuccess, overridden.Error.ToString());

        var row = Only(ReviewSummary.Build(ReviewTable.Build(overridden.Value)), ReviewCheckTypes.CompartmentArea);

        Assert.Equal(ReviewStatus.Pass, row.Status);
        Assert.True(row.VerdictIsManual);
        Assert.Contains("人工覆寫（原為資料不足；王技師", row.Reason);
        Assert.Contains("ＯＫ", row.Reason);
        Assert.Contains("未留下可追溯理由", row.Reason);
        Assert.Contains(row.ResultId!.Value.ToString("D"), row.Reason);
    }

    /// <summary>
    /// The same qualification on an override that is only waiting: it decides nothing yet, and a
    /// reader still needs to know that the one waiting says nothing.
    /// </summary>
    [Fact]
    public void An_override_awaiting_reconfirmation_is_qualified_the_same_way()
    {
        var result = Result(ReviewCheckTypes.CompartmentArea, ReviewStatus.Fail, Area(1680), Area(1500),
            RuleComparator.LessOrEqual, message: "區劃面積超過規定");
        var run = Run(result);
        var overridden = ReviewOverrides.Apply(run, result.ResultId, ReviewStatus.Pass, "pass", "王技師", Ended.AddHours(2)).Value;
        var suspended = overridden.WithOverrides(overridden.Overrides.Select(o =>
            o.WithStanding(ReviewOverrideStanding.NeedsReconfirmation, "模型在覆寫後已變更")));

        var row = Only(ReviewSummary.Build(ReviewTable.Build(suspended)), ReviewCheckTypes.CompartmentArea);

        Assert.Equal(ReviewStatus.Fail, row.Status);
        Assert.Contains("待重新確認之人工覆寫（擬改為符合", row.Reason);
        Assert.Contains("未留下可追溯理由", row.Reason);
    }

    // --- 過期（spec 13.1、12.4） ---------------------------------------------------------------

    [Fact]
    public void A_package_that_went_stale_marks_every_line_and_says_the_sheet_is_not_final()
    {
        var summary = ReviewSummary.Build(
            ReviewTable.Build(Run(Result(
                ReviewCheckTypes.CompartmentArea, ReviewStatus.Pass, Area(1480), Area(1500), RuleComparator.LessOrEqual))),
            Stale());

        Assert.True(summary.IsStale);
        Assert.Equal(ReviewVerdict.NeedsUpdate, summary.Verdict);
        Assert.Equal(ReviewVerdict.NeedsUpdate, summary.Section(ReviewCheckTypes.CompartmentArea).Verdict);
        Assert.Contains("已被修改", string.Join("；", summary.StaleReasons));
        Assert.Contains(summary.Notes, note => note.Contains("不得作為正式完成圖說"));

        var row = Only(summary, ReviewCheckTypes.CompartmentArea);
        Assert.True(row.IsStale);
        Assert.Equal("符合" + ReviewStaleMark.Text, row.StatusLabel);
        Assert.Contains(ReviewStaleMark.Text, row.Text);
    }

    [Fact]
    public void A_fresh_package_leaves_the_lines_alone()
    {
        var summary = ReviewSummary.Build(
            ReviewTable.Build(Run(Result(
                ReviewCheckTypes.CompartmentArea, ReviewStatus.Pass, Area(1480), Area(1500), RuleComparator.LessOrEqual))),
            Fresh());

        Assert.False(summary.IsStale);
        Assert.Equal(ReviewVerdict.Pass, summary.Verdict);
        Assert.Empty(summary.StaleReasons);
        Assert.False(Only(summary, ReviewCheckTypes.CompartmentArea).IsStale);
        Assert.DoesNotContain(summary.Notes, note => note.Contains("不得作為正式完成圖說"));
    }

    [Fact]
    public void A_staleness_verdict_for_another_package_is_refused()
    {
        var table = ReviewTable.Build(Run(Result(
            ReviewCheckTypes.CompartmentArea, ReviewStatus.Pass, Area(1480), Area(1500), RuleComparator.LessOrEqual)));

        Assert.Throws<ArgumentException>(() => ReviewSummary.Build(table, Stale(Guid.NewGuid())));
        Assert.Throws<ArgumentNullException>(() => ReviewSummary.Build(null!));
    }

    // --- 圖紙要標示的版本與時間（spec 12.2、12.4） -------------------------------------------

    [Fact]
    public void The_summary_states_the_rule_version_the_run_used_and_when_it_ran()
    {
        var run = Run(Result(ReviewCheckTypes.CompartmentArea, ReviewStatus.Pass, Area(1480), Area(1500), RuleComparator.LessOrEqual));
        var summary = ReviewSummary.Build(ReviewTable.Build(run));

        Assert.Equal(run.RuleSetVersion, summary.RuleSetVersion);
        Assert.Equal(run.RuleSetId, summary.RuleSetId);
        Assert.Equal(run.RunId, summary.RunId);
        Assert.Equal(run.PackageId, summary.PackageId);
        Assert.Equal(Ended, summary.ReviewedAtUtc);
        Assert.Contains("規則集 tw-bcr-fire 版本 2026.1", summary.Notes[0]);
    }

    [Fact]
    public void A_run_that_never_completed_is_not_reviewed_at_all()
    {
        var running = new ReviewRun(RunId, PackageId, "tw-bcr-fire", "2026.1", 1, Started);
        var summary = ReviewSummary.Build(ReviewTable.Build(running));

        Assert.Equal(ReviewVerdict.NotReviewed, summary.Verdict);
        Assert.Null(summary.ReviewedAtUtc);
        Assert.Contains("尚未完成", summary.Notes[0]);
        Assert.Empty(summary.Rows);
    }

    [Fact]
    public void The_block_and_the_summary_fold_statuses_the_way_the_review_table_does()
    {
        var summary = Summary(
            Result(ReviewCheckTypes.CompartmentArea, ReviewStatus.Pass, Area(100), Area(1500), RuleComparator.LessOrEqual),
            Result(ReviewCheckTypes.CompartmentArea, ReviewStatus.Fail, Area(1680), Area(1500), RuleComparator.LessOrEqual,
                message: "超過規定面積"),
            Result(ReviewCheckTypes.FireResistance, ReviewStatus.NotApplicable));

        var area = summary.Section(ReviewCheckTypes.CompartmentArea);
        Assert.Equal(ReviewStatus.Fail, area.Status);
        Assert.Equal(ReviewVerdict.Fail, area.Verdict);
        Assert.Equal(1, area.Counts.Pass);
        Assert.Equal(1, area.Counts.Fail);
        Assert.Equal(ReviewVerdict.Pass, summary.Section(ReviewCheckTypes.FireResistance).Verdict);
        Assert.Equal(ReviewVerdict.Fail, summary.Verdict);
        Assert.Equal(3, summary.Counts.Total);
        Assert.Equal(3, summary.Rows.Count());
    }

    /// <summary>
    /// Every line is traceable back to the result it was printed from, which is what lets a reader of
    /// the sheet find the 檢討表 row years later (spec 18 item 4).
    /// </summary>
    [Fact]
    public void Every_line_names_the_result_it_came_from()
    {
        var summary = Summary(
            Result(ReviewCheckTypes.CompartmentArea, ReviewStatus.Pass, Area(100), Area(1500), RuleComparator.LessOrEqual),
            Result(ReviewCheckTypes.FireResistance, ReviewStatus.NotRun));

        Assert.All(summary.Rows, row =>
        {
            Assert.NotNull(row.ResultId);
            Assert.NotNull(summary.Table.Entry(row.ResultId!.Value));
        });
    }

    private static StalenessVerdict Stale(Guid? packageId = null) => ReviewStaleness.Evaluate(
        Package(packageId), Observation(changedManagedElementCount: 3), Ended);

    private static StalenessVerdict Fresh() => ReviewStaleness.Evaluate(Package(), Observation(), Ended);

    private static ReviewPackage Package(Guid? packageId = null) => new ReviewPackage(
        packageId ?? PackageId, "floor-plan", "level-1", "area-scheme", "area-plan",
        boundaryRevision: 1, status: ReviewPackageStatus.Reviewed);

    private static ReviewModelObservation Observation(int changedManagedElementCount = 0) => new ReviewModelObservation(
        sourceFloorPlanFound: true,
        levelFound: true,
        areaSchemeFound: true,
        areaPlanFound: true,
        areaPlanLevelUniqueId: "level-1",
        areaPlanAreaSchemeUniqueId: "area-scheme",
        managedElementCount: 8,
        changedManagedElementCount: changedManagedElementCount);
}
