using System;
using System.Collections.Generic;
using System.Linq;
using BuildingRegulationReview.Application.Checks;
using BuildingRegulationReview.Application.Documentation;
using BuildingRegulationReview.Application.ReviewPackages;
using BuildingRegulationReview.Application.Reviews;
using BuildingRegulationReview.Domain.ReviewPackages;
using BuildingRegulationReview.Domain.Reviews;
using BuildingRegulationReview.Domain.Rules.Expressions;
using Xunit;

namespace BuildingRegulationReview.Core.Tests.Documentation;

/// <summary>
/// P4-T05 / spec 12.4「過期結果不得標示為正式完成圖說」: the gate the 圖說 use case asks before it
/// touches the model.
/// </summary>
public sealed class DocumentationEligibilityTests
{
    private static readonly Guid PackageId = Guid.Parse("11111111-2222-3333-4444-555555555555");
    private static readonly Guid RunId = Guid.Parse("88888888-0000-0000-0000-000000000011");
    private static readonly Guid ZoneA = Guid.Parse("aaaaaaaa-0000-0000-0000-00000000000a");
    private static readonly DateTime Started = new DateTime(2026, 10, 31, 1, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Ended = Started.AddMinutes(1);

    // --- 可以出圖 -----------------------------------------------------------------------------

    [Fact]
    public void A_completed_run_that_still_holds_may_be_issued_and_previewed()
    {
        var eligibility = DocumentationEligibility.Of(Table(), Fresh());

        Assert.True(eligibility.CanIssue);
        Assert.True(eligibility.CanPreview);
        Assert.Null(eligibility.Reason);
        Assert.NotNull(eligibility.Summary);
        Assert.False(eligibility.Summary!.IsStale);
    }

    // --- 過期：只能預覽 -----------------------------------------------------------------------

    [Fact]
    public void A_stale_package_may_be_previewed_but_not_issued()
    {
        var eligibility = DocumentationEligibility.Of(Table(), Stale());

        Assert.False(eligibility.CanIssue);
        Assert.True(eligibility.CanPreview);
        Assert.Null(eligibility.Blocked);
        Assert.NotNull(eligibility.StaleBlock);
        Assert.Contains("已過期", eligibility.StaleBlock!);
        Assert.Contains("不能產生正式的檢討圖說", eligibility.StaleBlock!);
        Assert.Contains("預覽", eligibility.StaleBlock!);
    }

    /// <summary>
    /// The refusal says what the summary says, word for word: a sheet and the dialog that refused to
    /// print it cannot give two accounts of why the results are out of date.
    /// </summary>
    [Fact]
    public void The_refusal_carries_the_summarys_own_reasons()
    {
        var eligibility = DocumentationEligibility.Of(Table(), Stale());

        Assert.NotEmpty(eligibility.Summary!.StaleReasons);
        Assert.All(eligibility.Summary!.StaleReasons, reason => Assert.Contains(reason, eligibility.StaleBlock!));
    }

    // --- 根本沒有結果 -------------------------------------------------------------------------

    [Fact]
    public void A_package_with_no_stored_run_cannot_even_be_previewed()
    {
        var eligibility = DocumentationEligibility.Of(null);

        Assert.False(eligibility.CanPreview);
        Assert.False(eligibility.CanIssue);
        Assert.Null(eligibility.Summary);
        Assert.Contains("還沒有檢討紀錄", eligibility.Blocked!);
        Assert.Equal(eligibility.Blocked, eligibility.Reason);
    }

    [Theory]
    [InlineData(ReviewRunState.Running, "執行中")]
    [InlineData(ReviewRunState.Cancelled, "已取消")]
    [InlineData(ReviewRunState.Failed, "執行失敗")]
    public void A_run_that_never_completed_cannot_be_documented(ReviewRunState state, string label)
    {
        var eligibility = DocumentationEligibility.Of(ReviewTable.Build(RunInState(state)));

        Assert.False(eligibility.CanPreview);
        Assert.Null(eligibility.Summary);
        Assert.Contains(label, eligibility.Blocked!);
    }

    // --- 精度設定一路傳到摘要 -----------------------------------------------------------------

    [Fact]
    public void The_settings_decide_the_precision_the_gate_builds_the_summary_with()
    {
        var eligibility = DocumentationEligibility.Of(
            Table(), Fresh(), DocumentationSettings.Default.WithAreaDecimals(1));

        Assert.Equal(1, eligibility.Summary!.Decimals);
    }

    // --- helpers ------------------------------------------------------------------------------

    private static ReviewTable Table() => ReviewTable.Build(Run());

    private static ReviewRun Run() => RunInState(ReviewRunState.Completed);

    private static ReviewRun RunInState(ReviewRunState state)
    {
        var run = new ReviewRun(RunId, PackageId, "tw-bcr-fire", "2026.1", 1, Started);

        return state == ReviewRunState.Running
            ? run
            : run.Complete(state == ReviewRunState.Completed ? new[] { Result() } : Array.Empty<ReviewResult>(), Ended, state);
    }

    private static ReviewResult Result() => new ReviewResult(
        Guid.Parse("99999999-0000-0000-0000-000000000001"),
        RunId,
        PackageId,
        ReviewCheckTypes.CompartmentArea,
        new[] { "area-a" },
        ZoneA.ToString("D"),
        ReviewStatus.Pass,
        ReviewValue.Quantity(1480, ReviewUnit.SquareMeter),
        ReviewValue.Quantity(1500, ReviewUnit.SquareMeter),
        "tw-bcr-79-area",
        "3",
        "建築技術規則建築設計施工編第79條第1項",
        null,
        new ReviewEvidence(new[] { new ReviewEvidenceItem("zone.name", ReviewValue.OfText("A 區")) }),
        comparator: RuleComparator.LessOrEqual);

    private static StalenessVerdict Stale() => ReviewStaleness.Evaluate(
        Package(), Observation(changedManagedElementCount: 3), Ended);

    private static StalenessVerdict Fresh() => ReviewStaleness.Evaluate(Package(), Observation(), Ended);

    private static ReviewPackage Package() => new ReviewPackage(
        PackageId, "floor-plan", "level-1", "area-scheme", "area-plan",
        boundaryRevision: 1, status: ReviewPackageStatus.Reviewed);

    private static ReviewModelObservation Observation(int changedManagedElementCount = 0) => new ReviewModelObservation(
        sourceFloorPlanFound: true,
        levelFound: true,
        areaSchemeFound: true,
        areaPlanFound: true,
        areaPlanLevelUniqueId: "level-1",
        managedElementCount: 3,
        changedManagedElementCount: changedManagedElementCount);
}
