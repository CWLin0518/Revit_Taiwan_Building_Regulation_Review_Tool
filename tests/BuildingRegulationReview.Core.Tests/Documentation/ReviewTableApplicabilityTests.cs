using System;
using System.Collections.Generic;
using System.Linq;
using BuildingRegulationReview.Application.Checks;
using BuildingRegulationReview.Application.Documentation;
using BuildingRegulationReview.Application.Parameters;
using BuildingRegulationReview.Application.Reviews;
using BuildingRegulationReview.Domain.Reviews;
using BuildingRegulationReview.Domain.Rules.Expressions;
using Xunit;

// 送審檢討表的「節」, not BuildingRegulationReview.Application.Reviews.ReviewTableSection (the
// 檢討表's per-檢討項目 block). The two names collide in any file that imports both namespaces, so
// the one this file means is spelled out rather than left to the compiler.
using ReviewTableSection = BuildingRegulationReview.Application.Documentation.ReviewTableSection;

namespace BuildingRegulationReview.Core.Tests.Documentation;

/// <summary>
/// 檢討表規格 §3.3「哪幾節出現」: which of the seven sections reach this case, decided from the facts
/// the stored run itself recorded. The point of every test here is the third answer — where the facts
/// do not settle it, the section says 資料不足 with what is missing, never 不適用
/// （根 SPEC §18 第 5 項：「沒有這筆資料」與「這條不管本案」是兩個不同的發現）.
/// </summary>
public sealed class ReviewTableApplicabilityTests
{
    private static readonly Guid PackageId = Guid.Parse("31111111-2222-3333-4444-555555555555");
    private static readonly Guid RunId = Guid.Parse("37777777-0000-0000-0000-000000000001");
    private static readonly Guid ZoneA = Guid.Parse("3aaaaaaa-0000-0000-0000-00000000000a");
    private static readonly DateTime Started = new DateTime(2026, 11, 4, 2, 0, 0, DateTimeKind.Utc);

    private static int _next;

    private static ReviewEvidenceItem Flag(string field, bool value) =>
        new ReviewEvidenceItem(field, ReviewValue.OfBoolean(value));

    private static ReviewEvidenceItem Count(string field, double value) =>
        new ReviewEvidenceItem(field, ReviewValue.Quantity(value, ReviewUnit.Count));

    private static ReviewEvidenceItem Text(string field, string value) =>
        new ReviewEvidenceItem(field, ReviewValue.OfText(value));

    private static ReviewResult Result(
        string checkType,
        ReviewStatus status = ReviewStatus.Pass,
        params ReviewEvidenceItem[] evidence) =>
        new ReviewResult(
            Guid.Parse($"66666666-3333-0000-0000-{++_next:D12}"),
            RunId,
            PackageId,
            checkType,
            new[] { "subject-" + _next },
            ZoneA.ToString("D"),
            status,
            status == ReviewStatus.Pass ? ReviewValue.Quantity(1480, ReviewUnit.SquareMeter) : null,
            status == ReviewStatus.Pass ? ReviewValue.Quantity(1500, ReviewUnit.SquareMeter) : null,
            "tw-bcr-test",
            "1",
            "建築技術規則建築設計施工編第79條第1項",
            ReviewSummaryRow.RequiresReason(status) ? "原因說明" : null,
            new ReviewEvidence(evidence),
            comparator: status == ReviewStatus.Pass ? RuleComparator.LessOrEqual : (RuleComparator?)null);

    private static ReviewSummary Summary(params ReviewResult[] results) =>
        ReviewSummary.Build(ReviewTable.Build(
            new ReviewRun(RunId, PackageId, "tw-bcr-fire", "2026.1", 1, Started)
                .Complete(results, Started.AddMinutes(1))));

    private static ReviewTableApplicability Of(ReviewTableSectionKind kind, params ReviewResult[] results) =>
        ReviewTableApplicabilityRules.Derive(Summary(results))[kind];

    // --- 一、二（自動節）-------------------------------------------------------------------------

    [Fact]
    public void A_building_that_is_not_fire_resistive_is_outside_the_first_two_sections()
    {
        var results = new[] { Result(ReviewCheckTypes.CompartmentArea, ReviewStatus.NotApplicable, Flag("building.fireResistiveConstruction", false)) };

        var area = Of(ReviewTableSectionKind.CompartmentArea, results);
        var shaft = Of(ReviewTableSectionKind.VerticalShaft, results);

        // 第79條第1項、第83條、第79條之2第1項 all open with 防火構造建築物, so this is one of the few
        // 不適用 the facts can actually establish — and it still has to say why.
        Assert.Equal(ReviewTableApplicabilityKind.NotApplicable, area.Kind);
        Assert.Equal(ReviewTableApplicabilityKind.NotApplicable, shaft.Kind);
        Assert.Contains("非防火構造建築物", area.Reason);
        Assert.Contains("非防火構造建築物", shaft.Reason);
    }

    [Fact]
    public void A_section_the_run_produced_results_for_applies()
    {
        var area = Of(
            ReviewTableSectionKind.CompartmentArea,
            Result(ReviewCheckTypes.CompartmentArea, ReviewStatus.Pass, Flag("building.fireResistiveConstruction", true)));

        Assert.True(area.IsApplicable);
        Assert.Contains(ReviewTableApplicabilityRules.ReviewedReason, area.Reason);
    }

    [Fact]
    public void A_run_with_no_area_results_leaves_the_first_section_undecided()
    {
        var area = Of(ReviewTableSectionKind.CompartmentArea);

        // Not 不適用: nothing was measured, which is a different finding from 「這條不管本案」.
        Assert.Equal(ReviewTableApplicabilityKind.Undetermined, area.Kind);
        Assert.Contains("未產生區劃面積結果", area.Reason);
    }

    [Fact]
    public void A_vertical_compartment_use_brings_the_second_section_in_even_with_no_shaft_results()
    {
        var shaft = Of(
            ReviewTableSectionKind.VerticalShaft,
            Result(ReviewCheckTypes.CompartmentArea, ReviewStatus.NotApplicable, Text("zone.use", ZoneUses.Shaft)));

        Assert.True(shaft.IsApplicable);
        Assert.Contains(ZoneUses.Shaft, shaft.Reason);
        Assert.Contains("第七十九條之二第一項", shaft.Reason);
    }

    [Fact]
    public void Without_any_of_the_five_agreed_uses_the_second_section_stays_undecided()
    {
        var shaft = Of(
            ReviewTableSectionKind.VerticalShaft,
            Result(ReviewCheckTypes.CompartmentArea, ReviewStatus.Pass, Text("zone.use", "辦公")));

        // 「防火檢討_區劃用途」 is free text, so its silence is not evidence of absence
        // (rules/zone-use-vocabulary.md §2.1「其他任何文字…只當證據使用」).
        Assert.Equal(ReviewTableApplicabilityKind.Undetermined, shaft.Kind);
        Assert.Contains("未填不等於", shaft.Reason);
        Assert.All(ZoneUses.VerticalCompartments, use => Assert.Contains(use, shaft.Reason));
    }

    // --- 五、昇降機道 ----------------------------------------------------------------------------

    [Fact]
    public void A_zone_marked_as_a_hoistway_brings_the_fifth_section_in()
    {
        var elevator = Of(
            ReviewTableSectionKind.ElevatorShaft,
            Result(ReviewCheckTypes.CompartmentArea, ReviewStatus.NotApplicable, Text("zone.use", ZoneUses.ElevatorShaft)));

        Assert.True(elevator.IsApplicable);
        Assert.Contains(ZoneUses.ElevatorShaft, elevator.Reason);
    }

    [Fact]
    public void No_zone_marked_as_a_hoistway_leaves_the_fifth_section_undecided()
    {
        var elevator = Of(ReviewTableSectionKind.ElevatorShaft, Result(ReviewCheckTypes.CompartmentArea));

        Assert.Equal(ReviewTableApplicabilityKind.Undetermined, elevator.Kind);
        Assert.Contains("未填不等於本案沒有昇降機道", elevator.Reason);
    }

    // --- 六、緊急用昇降機（第55條第1款、第106條）---------------------------------------------------

    [Fact]
    public void Ten_storeys_or_fewer_puts_the_sixth_section_out_of_reach()
    {
        var emergency = Of(
            ReviewTableSectionKind.EmergencyElevatorShaft,
            Result(ReviewCheckTypes.FireResistance, ReviewStatus.Pass, Count("building.floorsAboveGround", 8)));

        // 第五十五條第一款 ties 緊急用昇降機 to 建築物高度超過十層樓, so this one is settled.
        Assert.Equal(ReviewTableApplicabilityKind.NotApplicable, emergency.Kind);
        Assert.Contains("地上 8 層", emergency.Reason);
        Assert.Contains("第五十五條第一款", emergency.Reason);
    }

    [Fact]
    public void More_than_ten_storeys_still_leaves_the_exemption_of_article_106_item_2_to_a_person()
    {
        var emergency = Of(
            ReviewTableSectionKind.EmergencyElevatorShaft,
            Result(ReviewCheckTypes.FireResistance, ReviewStatus.Pass, Count("building.floorsAboveGround", 12)));

        // 第一百零六條第二款 exempts a building whose part above ten storeys is only 樓梯間、昇降機間…
        // or whose storeys above ten total under 五○○平方公尺. This tool checks neither, so it names
        // the 款 rather than printing 本案適用.
        Assert.Equal(ReviewTableApplicabilityKind.Undetermined, emergency.Kind);
        Assert.Contains("地上 12 層", emergency.Reason);
        Assert.Contains("第一百零六條第二款", emergency.Reason);
    }

    [Fact]
    public void Without_a_storey_count_the_sixth_section_says_what_is_missing()
    {
        var emergency = Of(ReviewTableSectionKind.EmergencyElevatorShaft, Result(ReviewCheckTypes.CompartmentArea));

        Assert.Equal(ReviewTableApplicabilityKind.Undetermined, emergency.Kind);
        Assert.Contains("地上層數", emergency.Reason);
    }

    [Fact]
    public void Two_results_disagreeing_about_a_building_fact_leave_it_unknown()
    {
        var facts = ReviewTableCaseFacts.Of(Summary(
            Result(ReviewCheckTypes.FireResistance, ReviewStatus.Pass, Count("building.floorsAboveGround", 8)),
            Result(ReviewCheckTypes.FireResistance, ReviewStatus.Pass, Count("building.floorsAboveGround", 12))));

        // Picking the first would hide the disagreement, and 「地上 8 層」 off a run that also recorded
        // 12 would turn into 「本案不適用緊急用昇降機」.
        Assert.Null(facts.FloorsAboveGround);
    }

    // --- 三、特別安全梯（第96條第2款）-------------------------------------------------------------

    [Theory]
    [InlineData(15, 0)]
    [InlineData(20, 0)]
    [InlineData(6, -3)]
    [InlineData(6, -4)]
    public void A_case_in_the_bracket_of_article_96_item_2_still_cannot_be_told_which_stair_it_has(
        int floorsAboveGround,
        int lowestZoneFloor)
    {
        var stair = Of(
            ReviewTableSectionKind.SpecialStairSmokeRoom,
            Result(ReviewCheckTypes.FireResistance, ReviewStatus.Pass,
                Count("building.floorsAboveGround", floorsAboveGround),
                Count("zone.floorNumber", lowestZoneFloor)));

        // 第九十六條第二款 requires 「戶外安全梯或特別安全梯」 and its proviso lets even those be a
        // 一般安全梯 under 一百平方公尺, so the storey count can place the case in the bracket but never
        // say which stair was chosen (規格 §8 Q-2).
        Assert.Equal(ReviewTableApplicabilityKind.Undetermined, stair.Kind);
        Assert.Contains("第九十六條第二款", stair.Reason);
        Assert.Contains("擇一", stair.Reason);
    }

    [Fact]
    public void Below_the_bracket_the_third_section_says_a_special_stair_may_still_be_provided()
    {
        var stair = Of(
            ReviewTableSectionKind.SpecialStairSmokeRoom,
            Result(ReviewCheckTypes.FireResistance, ReviewStatus.Pass,
                Count("building.floorsAboveGround", 6),
                Count("zone.floorNumber", 1)));

        Assert.Equal(ReviewTableApplicabilityKind.Undetermined, stair.Kind);
        Assert.Contains("未達第九十六條第二款", stair.Reason);
        Assert.Contains("仍得自行設置", stair.Reason);
    }

    // --- 四、七（條文本身就擋住自動化）-----------------------------------------------------------

    [Fact]
    public void The_fourth_section_states_the_dangling_reference_of_article_100_rather_than_reading_it()
    {
        var smoke = Of(
            ReviewTableSectionKind.SmokeExhaust,
            Result(ReviewCheckTypes.CompartmentArea, ReviewStatus.Pass, Text("zone.useGroup", "A-1")));

        // 規格 §8 Q-1: 第一百條第一項第一款 cites 第六十九條第一類至第四類, which the current 第六十九條
        // no longer has. Choosing a reading would be the tool deciding a fact for the designer.
        Assert.Equal(ReviewTableApplicabilityKind.Undetermined, smoke.Kind);
        Assert.Contains("第六十九條", smoke.Reason);
    }

    [Fact]
    public void The_seventh_section_says_its_statute_is_outside_what_this_tool_checks()
    {
        var exemption = Of(ReviewTableSectionKind.SmokeExhaustExemption, Result(ReviewCheckTypes.CompartmentArea));

        Assert.Equal(ReviewTableApplicabilityKind.Undetermined, exemption.Kind);
        Assert.Contains("各類場所消防安全設備設置標準", exemption.Reason);
    }

    // --- 全體 -----------------------------------------------------------------------------------

    [Fact]
    public void Every_section_gets_an_answer_and_anything_but_applicable_carries_a_reason()
    {
        var applicability = ReviewTableApplicabilityRules.Derive(Summary(
            Result(ReviewCheckTypes.CompartmentArea, ReviewStatus.Pass, Flag("building.fireResistiveConstruction", true))));

        Assert.Equal(ReviewTableSections.Count, applicability.Count);
        foreach (var definition in ReviewTableSections.All)
        {
            var applies = applicability[definition.Kind];
            Assert.NotNull(applies);
            if (!applies.IsApplicable)
                Assert.NotEqual(string.Empty, applies.Reason);
        }
    }

    [Fact]
    public void A_manual_section_prints_the_blank_only_where_it_applies()
    {
        var applies = ReviewTableSection.Manual(
            ReviewTableSectionKind.ElevatorShaft,
            ReviewTableApplicability.Applicable("本案區劃用途有「昇降機道」"));
        var doesNot = ReviewTableSection.Manual(
            ReviewTableSectionKind.ElevatorShaft,
            ReviewTableApplicability.Undetermined("本案區劃用途未出現「昇降機道」"));

        Assert.Equal(ReviewTableSections.ManualVerdictText, Assert.Single(applies.Verdict).Text);
        Assert.Contains(ReviewTableSections.ManualVerdictText, applies.Lines);

        // 「◎本案人工確認：________」 under 本案不適用／資料不足 would ask a person to sign for something
        // nobody has to confirm (table spec §3.1).
        Assert.Empty(doesNot.Verdict);
        Assert.DoesNotContain(ReviewTableSections.ManualVerdictText, doesNot.Lines);
        Assert.Contains(ReviewTableSections.Definition(ReviewTableSectionKind.ElevatorShaft).Clauses[0].Text, doesNot.Lines);
    }

    [Fact]
    public void The_facts_are_read_off_the_run_and_never_defaulted()
    {
        var facts = ReviewTableCaseFacts.Of(Summary(Result(ReviewCheckTypes.CompartmentArea)));

        // A missing parameter stays missing: 「地上 0 層」 off a blank field would read as 本案不適用
        // 緊急用昇降機 (spec 11.3).
        Assert.Null(facts.FloorsAboveGround);
        Assert.Null(facts.IsFireResistiveConstruction);
        Assert.Null(facts.LowestZoneFloor);
        Assert.Empty(facts.ZoneUses);
        Assert.Empty(ReviewTableCaseFacts.None.ZoneUses);
    }

    [Fact]
    public void The_uses_a_run_recorded_are_kept_as_typed_and_listed_in_the_articles_order()
    {
        var facts = ReviewTableCaseFacts.Of(Summary(
            Result(ReviewCheckTypes.CompartmentArea, ReviewStatus.NotApplicable, Text("zone.use", ZoneUses.Shaft)),
            Result(ReviewCheckTypes.CompartmentArea, ReviewStatus.NotApplicable, Text("zone.use", ZoneUses.Atrium)),
            Result(ReviewCheckTypes.CompartmentArea, ReviewStatus.Pass, Text("zone.use", "電梯井"))));

        // 「電梯井」 is not folded into 「昇降機道」: they are two different words, and treating them as
        // equal would be the tool deciding a fact for the designer (zone-use-vocabulary.md §2.1).
        Assert.Contains("電梯井", facts.ZoneUses);
        Assert.False(facts.HasZoneUse(ZoneUses.ElevatorShaft));
        Assert.Equal(new[] { ZoneUses.Atrium, ZoneUses.Shaft }, facts.VerticalCompartmentUses);
    }

    [Fact]
    public void The_derivation_can_be_given_facts_from_elsewhere_rather_than_reading_the_run()
    {
        var facts = new ReviewTableCaseFacts(
            isFireResistiveConstruction: true,
            floorsAboveGround: 12,
            zoneUses: new[] { ZoneUses.ElevatorShaft });

        var applicability = ReviewTableApplicabilityRules.Derive(Summary(Result(ReviewCheckTypes.CompartmentArea)), facts);

        Assert.True(applicability[ReviewTableSectionKind.ElevatorShaft].IsApplicable);
        Assert.Contains("地上 12 層", applicability[ReviewTableSectionKind.EmergencyElevatorShaft].Reason);
    }
}
