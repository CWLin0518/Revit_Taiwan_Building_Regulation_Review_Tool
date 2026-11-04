using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using BuildingRegulationReview.Application.Reviews;
using BuildingRegulationReview.Domain.Reviews;

namespace BuildingRegulationReview.Application.Documentation;

/// <summary>
/// The conclusion lines of an automatic section (<c>rules/compartment-review-table.md</c> §5.1): one
/// 「◎…→…」 line summing up the run's own results, followed by the lines a reader has to see to act
/// on it.
/// </summary>
/// <remarks>
/// <para>
/// This is a layer of text on top of <see cref="ReviewSummarySection"/>, nothing more. Every status
/// counted here is the summary's, which is the 檢討表's
/// (<see cref="ReviewTableEntry.EffectiveStatus"/>); every number printed is the summary row's own,
/// to the sheet's own precision. Nothing is judged and nothing is counted twice — a conclusion line
/// that disagreed with the rows printed under it would be the worst of the three places this could
/// go wrong (AGENT.md §3「判定只由規則與 use case 決定」).
/// </para>
/// <para>
/// The 待確認 band is never folded into the pass. 資料不足、人工覆核 and 未檢討 are all 「nobody has
/// decided this yet」, and a sheet that printed 「→OK」 over them would be the one thing root SPEC §18
/// item 5 is written to prevent (table spec §5.1「不得把資料不足印成 OK」).
/// </para>
/// </remarks>
public static class ReviewTableVerdict
{
    /// <summary>What marks a conclusion line, so a reader tells it from the statute above it.</summary>
    public const string Mark = "◎";

    /// <summary>What stands between the finding and the verdict on a conclusion line.</summary>
    public const string Arrow = "→";

    /// <summary>What a conclusion says when everything it covers passed.</summary>
    public const string PassVerdict = "OK";

    /// <summary>
    /// The conclusion of one or more summary blocks, as the lines the section prints. The first line
    /// is the 「◎…→…」 summary; after it come the lines that are not a plain pass — a reader who has
    /// to fix something needs to know which 區劃, and a reader of a 待確認 needs to know why.
    /// </summary>
    /// <param name="subject">
    /// What the sections' results are about, e.g. 「區劃面積」. It names the thing counted, so a
    /// conclusion that says 「3 處未符合」 cannot be read as 3 of something else.
    /// </param>
    /// <param name="sections">
    /// The summary blocks this section's conclusion is summed up from — the 區劃面積 section sums up
    /// <see cref="ReviewCheckTypes.CompartmentArea"/> and
    /// <see cref="ReviewCheckTypes.AreaExemption"/> together (table spec §3.2), because 第79條之1 is
    /// the exception to the very limit the first one measured.
    /// </param>
    public static IReadOnlyList<LegendRow> Of(string subject, params ReviewSummarySection[] sections)
    {
        if (string.IsNullOrWhiteSpace(subject)) throw new ArgumentException("結論行要說出它在數什麼。", nameof(subject));
        if (sections is null) throw new ArgumentNullException(nameof(sections));
        if (sections.Any(section => section is null)) throw new ArgumentException("摘要區塊不能是空的。", nameof(sections));

        var rows = sections.SelectMany(section => section.Rows).ToList();
        var lines = new List<LegendRow>();

        // A section the run produced nothing for says so, and says it as 待確認 rather than as a
        // pass: there is nothing on the drawing to show it was ever looked at.
        if (rows.Count == 0)
        {
            lines.Add(Conclusion(
                string.Format(CultureInfo.InvariantCulture, "本次檢討未產生{0}結果", subject),
                ReviewStatusText.Label(ReviewStatus.NotRun),
                ReviewStatus.NotRun));
            return lines;
        }

        var failed = rows.Where(row => row.Status == ReviewStatus.Fail).ToList();
        var pending = rows.Where(row => ReviewStatusBands.Of(row.Status) == ReviewStatusBand.Pending).ToList();
        var passed = rows.Count(row => row.Status == ReviewStatus.Pass);
        var notApplicable = rows.Count(row => row.Status == ReviewStatus.NotApplicable);

        if (failed.Count > 0)
        {
            lines.Add(Conclusion(
                string.Format(CultureInfo.InvariantCulture, "{0} 共 {1} 處，其中 {2} 處未符合", subject, rows.Count, failed.Count),
                ReviewStatusText.Label(ReviewStatus.Fail),
                ReviewStatus.Fail));
        }
        else if (pending.Count > 0)
        {
            // 待確認 outranks a pass but not a failure: with nothing failing, what the sheet owes the
            // reader is the count of what nobody has decided — never a 「→OK」 over it.
            lines.Add(Conclusion(
                string.Format(CultureInfo.InvariantCulture, "{0} 共 {1} 處，其中 {2} 處待確認", subject, rows.Count, pending.Count),
                ReviewStatusText.Label(pending[0].Status),
                pending[0].Status));
        }
        else if (passed > 0)
        {
            lines.Add(Conclusion(
                notApplicable > 0
                    ? string.Format(
                        CultureInfo.InvariantCulture,
                        "{0} 共 {1} 處，{2} 處皆符合規定，{3} 處不適用",
                        subject, rows.Count, passed, notApplicable)
                    : string.Format(CultureInfo.InvariantCulture, "{0} 共 {1} 處，皆符合規定", subject, rows.Count),
                PassVerdict,
                ReviewStatus.Pass));
        }
        else
        {
            // Every result is 不適用: the section was reviewed and nothing in it had to meet the
            // requirement. That is a finding, and it is not a pass.
            lines.Add(Conclusion(
                string.Format(CultureInfo.InvariantCulture, "{0} 共 {1} 處，皆不適用本節規定", subject, rows.Count),
                ReviewStatusText.Label(ReviewStatus.NotApplicable),
                ReviewStatus.NotApplicable));
        }

        // The detail, in the run's own order: a conclusion that says 「3 處未符合」 and leaves the
        // reader to find them on the plan is not something a 送審 table can be checked against. The
        // lines are the summary's own, so each carries its 區劃, its numbers, its clause and the
        // result ID the 檢討表 is traced by (table spec §5.1「逐列列出未符合的區劃」).
        foreach (var row in failed) lines.Add(LegendRow.FromSummary(row));
        foreach (var row in pending) lines.Add(LegendRow.FromSummary(row));

        return lines;
    }

    /// <summary>
    /// 「◎⟨finding⟩→⟨verdict⟩」. The status travels with the line so the mark-up and the sheet read
    /// the same state off it, exactly as a summary row does.
    /// </summary>
    private static LegendRow Conclusion(string finding, string verdict, ReviewStatus status) =>
        new LegendRow(Mark + finding + Arrow + verdict, status: status);
}
