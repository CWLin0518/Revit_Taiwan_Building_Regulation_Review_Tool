using System;
using System.Globalization;
using System.Linq;
using BuildingRegulationReview.Application.ReviewPackages;
using BuildingRegulationReview.Application.Reviews;
using BuildingRegulationReview.Domain.Reviews;

namespace BuildingRegulationReview.Application.Documentation;

/// <summary>
/// Whether a stored run may be made into a 圖說, and what to say when it may not (spec 12.4).
/// </summary>
/// <remarks>
/// <para>
/// Three answers, not two. A run that was never completed cannot be documented at all — there is
/// nothing to print. A 過期 run can be <em>previewed</em> but not issued: spec 12.4 says
/// 「過期結果不得標示為正式完成圖說」, and a preview writes nothing to the model, so refusing it as
/// well would only stop the user from seeing which lines carry 〔需更新〕 before they re-run the
/// review. And a current run may do both.
/// </para>
/// <para>
/// This is not a <see cref="DocumentationSettings"/> field, and must not become one: 「不得」 is a
/// rule, and a rule with a switch is a preference (ARCHITECTURE §6.2). It lives in this layer rather
/// than in the use case so that the one thing this phase exists to prevent is decided where it can
/// be tested without Revit.
/// </para>
/// </remarks>
public sealed class DocumentationEligibility
{
    private DocumentationEligibility(ReviewSummary? summary, string? blocked, string? staleBlock)
    {
        Summary = summary;
        Blocked = blocked;
        StaleBlock = staleBlock;
    }

    /// <summary>The summary the sheet would print; null when there is no completed run to print.</summary>
    public ReviewSummary? Summary { get; }

    /// <summary>Why no 圖說 can be produced at all, not even a preview; null when one can.</summary>
    public string? Blocked { get; }

    /// <summary>
    /// Why the 圖說 may only be previewed — the results are 過期. Null when they still hold.
    /// </summary>
    public string? StaleBlock { get; }

    /// <summary>Whether a sheet may be written to the model.</summary>
    public bool CanIssue => Blocked is null && StaleBlock is null;

    /// <summary>Whether a preview, which changes nothing, may be produced.</summary>
    public bool CanPreview => Blocked is null;

    /// <summary>The reason the caller has to show, whichever of the two applies; null when neither does.</summary>
    public string? Reason => Blocked ?? StaleBlock;

    /// <summary>
    /// Judges a package's latest stored run.
    /// </summary>
    /// <param name="table">
    /// The run as the review table reads it, with its 過期 judgement already made
    /// (<c>StoredRunInspection</c>). Null means the package has no stored run.
    /// </param>
    /// <param name="packageStaleness">
    /// What the Area／Boundary probe said about the package itself, so a package gone 過期 under a
    /// run that still looks current is caught too.
    /// </param>
    public static DocumentationEligibility Of(
        ReviewTable? table,
        StalenessVerdict? packageStaleness = null,
        DocumentationSettings? settings = null)
    {
        if (table is null)
            return Stopped("這個工作包還沒有檢討紀錄，沒有可以製作圖說的結果；請先執行「開始檢討」。");

        if (table.Run.State != ReviewRunState.Completed)
            return Stopped(string.Format(
                CultureInfo.InvariantCulture,
                "這個工作包最後一次檢討的狀態是「{0}」，只有已完成的檢討可以製作圖說；請重新執行「開始檢討」。",
                ReviewRunStateText.Label(table.Run.State)));

        var summary = ReviewSummary.Build(table, packageStaleness, settings ?? DocumentationSettings.Default);
        if (!summary.IsStale) return new DocumentationEligibility(summary, null, null);

        // The reasons are the summary's own words, as the printed note uses them: one sheet cannot
        // carry two spellings of why it is out of date (ARCHITECTURE §6.2.1).
        var why = summary.StaleReasons.Count == 0
            ? "請重新執行「開始檢討」。"
            : string.Join("；", summary.StaleReasons) + "。請重新執行「開始檢討」後再產生圖說。";

        return new DocumentationEligibility(
            summary,
            null,
            "這個工作包的檢討結果已過期，不能產生正式的檢討圖說：" + why +
            "若只是要先看版面，可以用「預覽」，預覽不會改動模型。");
    }

    public override string ToString() => Reason ?? "可以產生圖說";

    private static DocumentationEligibility Stopped(string blocked) =>
        new DocumentationEligibility(null, blocked, null);
}
