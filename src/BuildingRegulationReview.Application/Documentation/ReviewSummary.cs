using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using BuildingRegulationReview.Application.Checks;
using BuildingRegulationReview.Application.ReviewPackages;
using BuildingRegulationReview.Application.Reviews;
using BuildingRegulationReview.Domain.Reviews;
using BuildingRegulationReview.Domain.Rules.Expressions;

namespace BuildingRegulationReview.Application.Documentation;

/// <summary>
/// One block of the 區劃檢討摘要: the lines of one 檢討項目, in the order the run produced them
/// (spec 12.1, P4-T02「六種檢討項目都要有對應的摘要寫法」).
/// </summary>
/// <remarks>
/// A block with no line is kept rather than dropped. A sheet that simply omits 垂直區劃 cannot be
/// told apart from one where 垂直區劃 passed, and the 檢討表 makes the same choice for the same
/// reason (<see cref="ReviewTable.CheckTypes"/>).
/// </remarks>
public sealed class ReviewSummarySection
{
    internal ReviewSummarySection(string checkType, string title, IEnumerable<ReviewSummaryRow> rows, bool runIsStale)
    {
        var list = rows.ToList();
        CheckType = checkType;
        Title = title;
        Rows = new ReadOnlyCollection<ReviewSummaryRow>(list);
        Status = ReviewStatusAggregation.Row(list.Select(r => r.Status));
        Counts = new ReviewStatusCounts(list.Select(r => r.Status));
        StaleCount = list.Count(r => r.IsStale);
        Verdict = runIsStale || StaleCount > 0
            ? ReviewVerdict.NeedsUpdate
            : ReviewStatusAggregation.Verdict(list.Select(r => r.Status));
    }

    public string CheckType { get; }

    /// <summary>防火區劃面積、構件防火時效… — the same title the 檢討表 gives the row.</summary>
    public string Title { get; }

    public IReadOnlyList<ReviewSummaryRow> Rows { get; }

    /// <summary>The six-state 狀態 of the block, folded the way the 檢討表 folds a row (spec 11.7).</summary>
    public ReviewStatus Status { get; }

    public ReviewVerdict Verdict { get; }
    public ReviewStatusCounts Counts { get; }

    /// <summary>How many lines can no longer be relied on (spec 13.1).</summary>
    public int StaleCount { get; }

    public bool IsEmpty => Rows.Count == 0;

    /// <summary>
    /// The block's own heading line: 「防火區劃面積：符合（符合 3／未符合 0／待確認 0／不適用 1）」. An
    /// empty block reads 未檢討, which <see cref="Status"/> already says it is.
    /// </summary>
    public string Heading => string.Format(
        CultureInfo.InvariantCulture,
        "{0}：{1}（{2}）",
        Title,
        ReviewStatusText.Label(Status),
        Counts.Text);

    public override string ToString() => Heading;
}

/// <summary>
/// The 區劃檢討摘要 of spec 12.1, built from a stored run: one line per result, grouped into the six
/// 檢討項目, with the units and the precision the sheet prints everything to.
/// </summary>
/// <remarks>
/// <para>
/// It is built from a <see cref="ReviewTable"/> rather than from the <see cref="ReviewRun"/>
/// directly, and that is the whole point: the table has already decided every question the summary
/// would otherwise have to decide again — the effective status of an overridden result
/// (<see cref="ReviewRun.EffectiveStatus"/>), which results went stale, the 區劃 names, the
/// categories, the Types, the 開口種類 and the 第79條之2 requirements. A second implementation of any
/// of those would be a second opinion, and a drawing that disagrees with the 檢討表 it was made from
/// is worse than no drawing (AGENT.md 原則 4).
/// </para>
/// <para>
/// Nothing here judges. Pass and fail arrive on the table's entries and are printed; the one thing
/// the summary adds is text (AGENT.md §3「判定（符合／未符合）只由規則與 use case 決定」).
/// </para>
/// </remarks>
public sealed class ReviewSummary
{
    private ReviewSummary(
        ReviewTable table,
        StalenessVerdict? packageStaleness,
        int decimals,
        IEnumerable<ReviewSummarySection> sections)
    {
        Table = table;
        PackageStaleness = packageStaleness;
        Decimals = decimals;
        Sections = new ReadOnlyCollection<ReviewSummarySection>(sections.ToList());

        var rows = Rows.ToList();
        IsStale = table.IsStale || rows.Any(r => r.IsStale) || packageStaleness?.IsStale == true;
        Verdict = table.Run.State != ReviewRunState.Completed
            ? ReviewVerdict.NotReviewed
            : IsStale
                ? ReviewVerdict.NeedsUpdate
                : ReviewStatusAggregation.Verdict(rows.Select(r => r.Status));
        Counts = new ReviewStatusCounts(rows.Select(r => r.Status));
        InferredComparatorCount = rows.Count(r => r.ComparatorIsInferred);
    }

    /// <summary>The table the summary was printed from, so a reader can get back to the result.</summary>
    public ReviewTable Table { get; }

    /// <summary>
    /// What the package's own staleness check said, when one was run. Package-level and result-level
    /// staleness are different questions (<see cref="ReviewStaleness"/> looks at the model a package
    /// points at, <see cref="ReviewRunValidity"/> at the results), so the verdict is handed in rather
    /// than guessed at here; either one makes the summary 需更新.
    /// </summary>
    public StalenessVerdict? PackageStaleness { get; }

    public int Decimals { get; }

    /// <summary>The six blocks, in the order spec 11.7 lists them.</summary>
    public IReadOnlyList<ReviewSummarySection> Sections { get; }

    public IEnumerable<ReviewSummaryRow> Rows => Sections.SelectMany(s => s.Rows);

    public Guid RunId => Table.RunId;
    public Guid PackageId => Table.PackageId;
    public string RuleSetId => Table.RuleSetId;

    /// <summary>規則版本 — spec 12.4「圖紙標示的規則版本與 ReviewRun 完全一致」.</summary>
    public string RuleSetVersion => Table.RuleSetVersion;

    /// <summary>檢討時間 (spec 12.2); null while the run has not closed.</summary>
    public DateTime? ReviewedAtUtc => Table.Run.CompletedAtUtc;

    public ReviewVerdict Verdict { get; }
    public ReviewStatusCounts Counts { get; }

    /// <summary>
    /// The run, one of its results, or the package moved since the review (spec 13.1). Spec 12.4 is
    /// what this exists for: 「過期結果不得標示為正式完成圖說」. The blocking itself is P4-T05's; the
    /// summary only states the fact, and states it on every line that is affected.
    /// </summary>
    public bool IsStale { get; }

    /// <summary>Why, for the banner and for the log: the run's reasons and the package's.</summary>
    public IReadOnlyList<string> StaleReasons => Table.StaleReasons
        .Concat(PackageStaleness?.Reasons ?? Enumerable.Empty<string>())
        .Distinct(StringComparer.Ordinal)
        .ToList();

    /// <summary>How many lines print a sign that was inferred rather than recorded (schema 1.1 runs).</summary>
    public int InferredComparatorCount { get; }

    /// <summary>
    /// The 區劃面積 block, the one spec 12.1 writes out in full. Always present, empty or not.
    /// </summary>
    public ReviewSummarySection Section(string checkType) =>
        Sections.FirstOrDefault(s => string.Equals(s.CheckType, checkType, StringComparison.Ordinal))
        ?? throw new ArgumentException($"The summary has no block for '{checkType}'.", nameof(checkType));

    /// <summary>What a run that has not closed prints where its 檢討時間 would be.</summary>
    public const string NotCompletedText = "尚未完成";

    /// <summary>
    /// 檢討時間 as the drawing prints it, in the reader's own time zone. The legend of spec 12.2 and
    /// the note under the summary print the one string, so a sheet cannot carry two spellings of the
    /// same moment.
    /// </summary>
    public string ReviewedAtText => ReviewedAtUtc is DateTime at
        ? at.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)
        : NotCompletedText;

    /// <summary>規則集、版本與檢討時間 in one line — spec 12.4's 「圖紙標示的規則版本與 ReviewRun 完全一致」.</summary>
    public string RuleSetNote => string.Format(
        CultureInfo.InvariantCulture,
        "規則集 {0} 版本 {1}；檢討時間 {2}",
        RuleSetId,
        RuleSetVersion,
        ReviewedAtText);

    /// <summary>
    /// Spec 12.4「過期結果不得標示為正式完成圖說」, said out loud; null when the results still hold.
    /// </summary>
    /// <remarks>
    /// The spec reference stays in this comment and out of the printed line. On a sheet this note
    /// sits next to real citations of 建築技術規則建築設計施工編 (第79條, 第79條之1 …), and a reader
    /// cannot tell a 「規則第12.4節」 that means this tool's own spec from an article of the code —
    /// there is no 第12.4節 in 建築技術規則's 防火區劃, which is 第四節／第79～86條. A drawing that
    /// gets read as a legal document does not print a section number nobody can look up.
    /// </remarks>
    public string? StalenessNote => IsStale
        ? "本摘要之結果已過期，不得作為正式完成圖說：" +
          (StaleReasons.Count == 0 ? "請重新執行「開始檢討」。" : string.Join("；", StaleReasons))
        : null;

    /// <summary>
    /// What the inferred signs of a schema 1.1 run oblige the sheet to say; null when every sign on
    /// it was read off a result.
    /// </summary>
    public string? InferredComparatorsNote => InferredComparatorCount > 0
        ? string.Format(
            CultureInfo.InvariantCulture,
            "有 {0} 列的比較符號未隨結果保存，係依檢討項目推定（標示「{1}」），請以所引條文為準；重新執行檢討即會保存實際符號。",
            InferredComparatorCount,
            ReviewSummaryRow.InferredComparatorNote)
        : null;

    /// <summary>
    /// The notes the sheet prints under the summary: the version it was judged against, when, and
    /// the two caveats that must not be left to a reader to notice.
    /// </summary>
    public IReadOnlyList<string> Notes => new[] { RuleSetNote, StalenessNote, InferredComparatorsNote }
        .Where(note => note is not null)
        .Select(note => note!)
        .ToList();

    public override string ToString() => string.Format(
        CultureInfo.InvariantCulture,
        "區劃檢討摘要：{0}（{1}）；{2} 列",
        ReviewVerdictText.Label(Verdict),
        Counts.Text,
        Rows.Count());

    /// <summary>
    /// Builds the summary. <paramref name="packageStaleness"/> is the package's own verdict when one
    /// has been evaluated; <paramref name="settings"/> supplies the precision every quantity is
    /// printed to (spec 12.1 統一精度).
    /// </summary>
    public static ReviewSummary Build(
        ReviewTable table,
        StalenessVerdict? packageStaleness = null,
        DocumentationSettings? settings = null)
    {
        if (table is null) throw new ArgumentNullException(nameof(table));
        if (packageStaleness is not null && packageStaleness.Package.PackageId != table.PackageId)
            throw new ArgumentException("The staleness verdict belongs to another package.", nameof(packageStaleness));

        var decimals = (settings ?? DocumentationSettings.Default).AreaDecimals;
        var runIsStale = table.IsStale || packageStaleness?.IsStale == true;

        // Only a run saved before the sign was stored has one to infer. In a 1.2 run a missing sign
        // means the result compared nothing — 保留判斷, 不適用, 歧義 — and inferring one there would
        // print a comparison nobody made, under a note telling the user to re-run a review that
        // would not change it (spec 12.1).
        var signsMayBeInferred = !ReviewRunStorageMapper.RecordsComparators(table.Run.SchemaVersion);

        var sections = table.Sections.Select(section => new ReviewSummarySection(
            section.CheckType,
            section.Title,
            section.Entries.Select(entry => Row(entry, decimals, runIsStale, signsMayBeInferred)),
            runIsStale));

        // A result of a check type the table has no row for is still a result, and the table keeps it
        // rather than dropping it. The sheet does the same: a 檢討項目 this build does not know about
        // gets its own block, named after itself, instead of quietly not being on the drawing.
        var extra = table.OtherEntries
            .GroupBy(e => e.CheckType, StringComparer.Ordinal)
            .Select(g => new ReviewSummarySection(
                g.Key,
                ReviewTable.Title(g.Key),
                g.Select(entry => Row(entry, decimals, runIsStale, signsMayBeInferred)),
                runIsStale));

        return new ReviewSummary(table, packageStaleness, decimals, sections.Concat(extra));
    }

    /// <summary>
    /// One line. Everything on it comes from the entry; the only decisions taken here are how to
    /// word the 主體 of a 垂直區劃 line, which of the two reasons applies, and whether a sign may be
    /// inferred when none was recorded.
    /// </summary>
    private static ReviewSummaryRow Row(ReviewTableEntry entry, int decimals, bool runIsStale, bool signsMayBeInferred)
    {
        // A sign is only ever inferred onto a line that prints both values: without them there was
        // no comparison to put a sign on, whatever the check type usually does.
        var inferred = signsMayBeInferred && entry.ActualValue is not null && entry.RequiredValue is not null
            ? InferredComparator(entry.CheckType)
            : null;
        var comparator = entry.Comparator ?? inferred;
        var manual = entry.IsOverridden;

        return new ReviewSummaryRow(
            Subject(entry),
            entry.EffectiveStatus,
            entry.LegalReference,
            entry.ActualValue,
            entry.RequiredValue,
            comparator,
            Reason(entry, manual),
            entry.ResultId,
            decimals,
            isStale: runIsStale || entry.IsStale,
            comparatorIsInferred: entry.Comparator is null && comparator is not null,
            verdictIsManual: manual);
    }

    /// <summary>
    /// What the line is about. The 主體 is the 檢討表's own
    /// (<see cref="ReviewEntryReport.Subject"/>), with one addition: a 垂直區劃 line names the
    /// requirement it answers, because 第79條之2第1項 asks two different things of the same 管道間
    /// 維修門 and two lines that only said 「門（元素 282773）＠甲區」 would be indistinguishable
    /// （垂直區劃規格 §7）.
    /// </summary>
    private static string Subject(ReviewTableEntry entry)
    {
        var subject = ReviewEntryReport.Subject(entry);
        return string.Equals(entry.CheckType, ReviewCheckTypes.VerticalCompartment, StringComparison.Ordinal) &&
               entry.ShaftRequirementLabel is string label
            ? label + "：" + subject
            : subject;
    }

    /// <summary>
    /// Why the line says what it says. For a computed verdict that is the result's own 說明, with its
    /// UniqueIds and rule field names turned into words the sheet can print
    /// (<see cref="ReviewFieldText.Humanize"/>). For a verdict a person made it is the override's
    /// 原因, with who made it and what the rules had said — spec 11.8 keeps all three, and a sheet
    /// that printed only 「符合」 would hide the one fact a later reader most needs.
    /// </summary>
    private static string Reason(ReviewTableEntry entry, bool manual)
    {
        var text = ReviewFieldText.Humanize(entry.Message);

        if (entry.CurrentOverride is ReviewOverride decision)
        {
            var who = string.Format(
                CultureInfo.InvariantCulture,
                "{0}，{1}",
                decision.OverriddenBy,
                decision.OverriddenAtUtc.ToLocalTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));

            // The row's guard looks at the whole sentence, and a 覆寫原因 of 「ok」 wrapped in 人工覆寫（…）
            // is no longer a bare 「ok」 to it — so the one case the guard exists for would walk
            // straight onto the sheet. The text a person wrote is kept either way (deleting it would
            // hide that the override has no basis); what is added is that it explains nothing and
            // where to look instead.
            var why = ReviewSummaryRow.IsReasonUntraceable(decision.Reason)
                ? string.Format(
                    CultureInfo.InvariantCulture,
                    "{0}（未留下可追溯理由，詳見檢討表結果 {1}）",
                    decision.Reason.Trim(),
                    entry.ResultId.ToString("D"))
                : decision.Reason;

            if (manual)
            {
                return string.Format(
                    CultureInfo.InvariantCulture,
                    "人工覆寫（原為{0}；{1}）：{2}",
                    ReviewStatusText.Label(entry.ComputedStatus),
                    who,
                    why);
            }

            // An override that awaits reconfirmation decides nothing (spec 11.8), so the line keeps the
            // computed verdict — and says that somebody's override is waiting, which is the reason the
            // sheet is not finished.
            var pending = string.Format(
                CultureInfo.InvariantCulture,
                "另有待重新確認之人工覆寫（擬改為{0}；{1}）：{2}",
                ReviewStatusText.Label(decision.OverriddenStatus),
                who,
                why);
            return text.Length == 0 ? pending : text + "。" + pending;
        }

        // Two things this layer did not write can still reach a drawing through a stored 說明, and the
        // row would refuse both: text that reduces to a bare 「符合」, and — for a state that owes an
        // explanation — no text at all. Neither is worth failing the sheet over, so the line is
        // qualified with what did decide it: the rule, its version and the result to look up.
        if (!ReviewSummaryRow.IsReasonUntraceable(text) &&
            !(text.Length == 0 && ReviewSummaryRow.RequiresReason(entry.EffectiveStatus)))
        {
            return text;
        }

        return string.Format(
            CultureInfo.InvariantCulture,
            "{0}（依規則 {1} 版本 {2} 判定，詳見檢討表結果 {3}）",
            text.Length == 0 ? "結果未留下說明" : text,
            entry.RuleId,
            entry.RuleVersion,
            entry.ResultId.ToString("D"));
    }

    /// <summary>
    /// The sign a check type implies, for a run stored before the sign was recorded with the result
    /// (<see cref="ReviewRunStorageMapper.ComparatorlessSchemaVersion"/>; the caller checks that, and
    /// that the line has two values to compare, before asking). Only the three check types whose
    /// every rule compares the same way are inferred: 區劃面積 is <c>zone.area &lt;= …</c> throughout,
    /// 構件防火時效 is <c>element.providedFireRating &gt;= …</c> throughout, and 防火門窗 is
    /// <c>== "是"</c> throughout — both of its rules, <c>opening.providedFireProtection</c>
    /// (第79條第1項防火設備) and <c>opening.providedInsulation</c> (同項阻熱性).
    /// </summary>
    /// <remarks>
    /// 帷幕牆區劃交接 and 垂直區劃 are deliberately not inferred: their rules mix <c>&gt;=</c>
    /// (投射深度、時效) with <c>==</c> (遮煙性能), so a sign guessed from the check type would be
    /// wrong for half the lines — and a wrong 「≧」 printed beside 「是」 is exactly the kind of
    /// statement a sheet cannot take back. 區劃面積免除 compares nothing at all. Those lines print
    /// <see cref="ReviewSummaryRow.UnknownComparison"/> instead, which names which value is which
    /// without claiming a direction.
    /// </remarks>
    private static RuleComparator? InferredComparator(string checkType) => checkType switch
    {
        ReviewCheckTypes.CompartmentArea => RuleComparator.LessOrEqual,
        ReviewCheckTypes.FireResistance => RuleComparator.GreaterOrEqual,
        ReviewCheckTypes.OpeningProtection => RuleComparator.Equal,
        _ => null
    };
}
