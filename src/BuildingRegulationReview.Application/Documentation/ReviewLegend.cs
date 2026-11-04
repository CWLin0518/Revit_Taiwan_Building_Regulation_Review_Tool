using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using BuildingRegulationReview.Application.Checks;
using BuildingRegulationReview.Application.RegionEditing;
using BuildingRegulationReview.Application.Reviews;
using BuildingRegulationReview.Domain.Reviews;
using BuildingRegulationReview.Domain.Rules.Expressions;

namespace BuildingRegulationReview.Application.Documentation;

/// <summary>
/// Fills the 防火區劃檢討表 of one sheet from a run's summary: the seven sections of
/// <c>rules/compartment-review-table.md</c> — statute, symbol, conclusion and applicability — and
/// the three blocks that stay beside them (the 構件類型與防火時效 table, what the colours on the plan
/// mean, and the rule version, time and state the whole sheet rests on).
/// </summary>
/// <remarks>
/// <para>
/// Like <see cref="ReviewSummary"/>, nothing here judges and nothing here counts twice. Every status
/// and every statistic is the <see cref="ReviewTable"/>'s own, every number and every sign is the
/// summary row's — a legend that disagreed with the summary printed beside it on the same sheet
/// would be the worst of the three places this could go wrong (AGENT.md 原則 4).
/// </para>
/// <para>
/// Two of the seven sections carry the run's own verdict (<see cref="ReviewTableVerdict"/>); the
/// other five print the statute and a blank for a person, and say so through
/// <see cref="ReviewTableSectionSource"/>. This build adds no review rule — 「本次範圍：只做格式」
/// (table spec §1) — so the only new decision it takes is which sections reach this case, and where
/// the run's facts do not settle that it says 資料不足 with what is missing
/// (<see cref="ReviewTableApplicabilityRules"/>).
/// </para>
/// <para>
/// The 構件防火時效 block folds by Type and never by instance, which spec 11.5 item 7 asks for in so
/// many words: a model with 400 walls of six Types needs six lines, and a reader checking a Type's
/// rating against a certificate has one line to find.
/// </para>
/// </remarks>
public static class ReviewLegend
{
    /// <summary>How many distinct values one Type line spells out before it only says how many there are.</summary>
    public const int ValueLimit = 3;

    /// <summary>The 構件防火時效 line's two sides, in the words of the parameters they are read from (spec 11.5 items 3-4).</summary>
    public const string ProvidedLabel = "設計";

    /// <summary>法規要求防火時效 — the value the rules computed, never written over the designed one.</summary>
    public const string RequiredLabel = "法規要求";

    /// <summary>What a colour row says the 區劃 fill is, so the line is readable off a greyscale print.</summary>
    public const string ZoneFillLabel = "區劃底色";

    /// <summary>
    /// What stands between the two values when the sign is not one sign: the sides are named, so the
    /// line still says which value is which without claiming a direction nobody recorded.
    /// </summary>
    private const string MixedSign = "／";

    private const string ValueSeparator = "、";

    /// <summary>
    /// Builds the legend of one sheet.
    /// </summary>
    /// <param name="summary">The 區劃檢討摘要 the sheet prints; the legend adds no result of its own.</param>
    /// <param name="zones">
    /// The package's Areas as the adapter read them back, for the 區劃 colours the Area Plan is
    /// coloured by. Left out when the colours have not been read: the block then explains only what
    /// the review itself paints.
    /// </param>
    /// <param name="markup">
    /// What the review view actually draws (<see cref="ReviewMarkupPlan"/>). Given it, the colour
    /// block names the marks on this drawing and counts them; without it, it can only say what red
    /// means on a drawing that has any.
    /// </param>
    public static ReviewLegendModel Build(
        ReviewSummary summary,
        IEnumerable<WrittenZoneArea>? zones = null,
        ReviewMarkupPlan? markup = null)
    {
        if (summary is null) throw new ArgumentNullException(nameof(summary));
        if (markup is not null && markup.RunId != summary.RunId)
            throw new ArgumentException("The markup plan was built for another run.", nameof(markup));

        return new ReviewLegendModel(
            Sections(summary),
            new[]
            {
                new LegendBlock(LegendBlockKind.FireResistanceByType, TypeRows(summary)),
                new LegendBlock(LegendBlockKind.ColorKey, ColorRows(summary, zones, markup)),
                new LegendBlock(LegendBlockKind.RunStamp, StampRows(summary))
            });
    }

    /// <summary>
    /// The seven sections. The first two carry the run's conclusion; the rest print the statute and
    /// 「◎本案人工確認：________」 (table spec §5.2), and all seven print whether they reach this case.
    /// </summary>
    /// <remarks>
    /// The first section sums up 區劃面積 and the 第79條之1 exemptions together. The exemption is the
    /// one exception to the very limit the first check measured and carries the same Areas
    /// (第79條之1文件 §7.1), so a section that printed the limit but not the exemption would show a
    /// 不適用 區劃 with nothing to say why.
    /// </remarks>
    private static IEnumerable<ReviewTableSection> Sections(ReviewSummary summary)
    {
        var applicability = ReviewTableApplicabilityRules.Derive(summary);

        foreach (var definition in ReviewTableSections.All)
        {
            var applies = applicability[definition.Kind];

            yield return definition.Source == ReviewTableSectionSource.Manual
                ? ReviewTableSection.Manual(definition.Kind, applies)
                : new ReviewTableSection(definition.Kind, applies, Verdict(summary, definition.Kind));
        }
    }

    /// <summary>
    /// What an automatic section concludes, summed up from the summary blocks that article decided
    /// (<see cref="ReviewTableVerdict"/>). Nothing is re-judged: the blocks are the run's.
    /// </summary>
    private static IReadOnlyList<LegendRow> Verdict(ReviewSummary summary, ReviewTableSectionKind kind) => kind switch
    {
        ReviewTableSectionKind.CompartmentArea => ReviewTableVerdict.Of(
            AreaSubject,
            summary.Section(ReviewCheckTypes.CompartmentArea),
            summary.Section(ReviewCheckTypes.AreaExemption)),
        ReviewTableSectionKind.VerticalShaft => ReviewTableVerdict.Of(
            ShaftSubject,
            summary.Section(ReviewCheckTypes.VerticalCompartment)),
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "只有前兩節由本工具判定（檢討表規格 §3.2）。")
    };

    /// <summary>What the first section's conclusion says it counted.</summary>
    public const string AreaSubject = "區劃面積";

    /// <summary>What the second section's conclusion says it counted.</summary>
    public const string ShaftSubject = "垂直區劃之防火設備";

    /// <summary>
    /// One line per 類別 and Type of the 構件防火時效 row, taken from the table's own Type grouping
    /// (<see cref="ReviewTableGrouping.Type"/>) so the legend and the 檢討表 fold the same way.
    /// </summary>
    /// <remarks>
    /// The lines are sorted by the group's label — 類別 first, then Type name — rather than left in
    /// the order the run met the elements. Ordering is not a judgement, and a legend a user compares
    /// against last week's print has to be in the same order both times (P4-T03「重跑更新既有內容」).
    /// </remarks>
    private static IEnumerable<LegendRow> TypeRows(ReviewSummary summary)
    {
        var rows = RowsByResult(summary);

        foreach (var group in summary.Table.Section(ReviewCheckTypes.FireResistance)
                     .GroupsBy(ReviewTableGrouping.Type)
                     .OrderBy(group => group.Label, StringComparer.Ordinal))
        {
            var lines = group.ResultIds
                .Select(id => rows.TryGetValue(id, out var row) ? row : null)
                .Where(row => row is not null)
                .Select(row => row!)
                .ToList();

            yield return new LegendRow(group.Label, TypeValue(group, lines), status: group.Status);
        }
    }

    /// <summary>
    /// What a Type line says: the designed rating against the required one, then the state and the
    /// statistics of the Type as a whole. The numbers come from the summary rows and so are printed
    /// to the sheet's own precision; the state and the statistics come from the table.
    /// </summary>
    private static string TypeValue(ReviewTableGroup group, IReadOnlyList<ReviewSummaryRow> lines)
    {
        var decimals = lines.Count > 0 ? lines[0].Decimals : ReviewSummaryRow.DefaultDecimals;
        var signs = lines.Select(line => line.Comparator).Distinct().ToList();
        var sign = signs.Count == 1 && signs[0] is RuleComparator only
            ? " " + RuleComparatorText.Sign(only) + " "
            : MixedSign;

        var text = string.Format(
            CultureInfo.InvariantCulture,
            "{0} {1}{2}{3} {4}；{5}（{6}）",
            ProvidedLabel,
            Values(lines.Select(line => line.ActualValue), decimals),
            sign,
            RequiredLabel,
            Values(lines.Select(line => line.RequiredValue), decimals),
            StatusLabel(group),
            group.Counts.Text);

        // A sign the summary worked out from the check type is flagged on its own line, and has to be
        // flagged here too: the Type line is the one a reader checks a certificate against, and the
        // direction is the whole of what it claims.
        return lines.Any(line => line.ComparatorIsInferred)
            ? text + "；" + ReviewSummaryRow.InferredComparatorNote
            : text;
    }

    /// <summary>
    /// The distinct values of a Type's lines, smallest first, with the absent ones last. One Type can
    /// owe different ratings in different 區劃, so the line shows what they are rather than picking
    /// one; past <see cref="ValueLimit"/> of them it says how many there are, because a legend line
    /// that wraps six times is no longer a legend line.
    /// </summary>
    private static string Values(IEnumerable<ReviewValue?> values, int decimals)
    {
        var texts = values
            .GroupBy(value => ReviewValueText.Format(value, decimals), StringComparer.Ordinal)
            .OrderBy(group => string.Equals(group.Key, ReviewValueText.None, StringComparison.Ordinal) ? 1 : 0)
            .ThenBy(group => group.First() is { Kind: ReviewValueKind.Quantity } quantity ? quantity.Number : double.MaxValue)
            .ThenBy(group => group.Key, StringComparer.Ordinal)
            .Select(group => group.Key)
            .ToList();

        if (texts.Count == 0) return ReviewValueText.None;
        if (texts.Count <= ValueLimit) return string.Join(ValueSeparator, texts);

        return string.Format(
            CultureInfo.InvariantCulture,
            "{0} 等 {1} 種",
            string.Join(ValueSeparator, texts.Take(ValueLimit)),
            texts.Count);
    }

    /// <summary>
    /// 圖面顏色與狀態說明: the marks the review itself paints, then the 區劃 colours the Area Plan is
    /// coloured by.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Only colours that are on this drawing are explained, because a legend entry for a colour
    /// nobody can find on the sheet sends a reader looking for a mark that was never made. With a
    /// <see cref="ReviewMarkupPlan"/> in hand that is exact — it is the very plan the adapter drew
    /// from, so each row names a kind of mark that exists and counts it.
    /// </para>
    /// <para>
    /// Without one the rows are derived from the table the plan would have been built from, by the
    /// same decisions <see cref="ReviewMarkupPlan.Build"/> makes in the same order: a stale failure
    /// is never painted (spec 13.1); a 區劃面積 failure becomes a filled region; a failure on an
    /// element of a linked model is skipped, because the host model cannot override an element it
    /// does not own; everything else paints the element itself. So a package whose failures all sit
    /// in a linked model gets no red row — which is the case the old blanket row got wrong, naming
    /// both kinds of mark whenever anything failed at all.
    /// </para>
    /// <para>
    /// It stays an approximation in one direction: <c>Build</c> also skips a 區劃 whose boundary the
    /// adapter could not read, which nothing in the Application layer can know. That is why the
    /// derived rows carry no counts — a count that is off is worse than no count — and why a caller
    /// holding the plan passes it.
    /// </para>
    /// <para>
    /// Nothing is said about the other five states, for the same reason: they are not drawn in
    /// colour. What they are is on the summary block above, line by line.
    /// </para>
    /// </remarks>
    private static IEnumerable<LegendRow> ColorRows(
        ReviewSummary summary,
        IEnumerable<WrittenZoneArea>? zones,
        ReviewMarkupPlan? markup)
    {
        var red = ReviewMarkupColors.Fail;

        if (markup is not null)
        {
            if (markup.Regions.Count > 0)
                yield return RedRow("未符合區劃", "紅色填滿區域（{0} 處）", markup.Regions.Count);
            if (markup.Overrides.Count > 0)
                yield return RedRow("未符合構件與開口", "紅色元素顯示覆寫（{0} 個元素）", markup.Overrides.Count);
            if (markup.Bands.Count > 0)
                yield return RedRow("未符合層間帶", "立面紅色填滿區域（{0} 處）", markup.Bands.Count);
        }
        else
        {
            var painted = summary.Table.Entries
                .Where(entry => entry.EffectiveStatus == ReviewStatus.Fail && !entry.IsStale)
                .ToList();

            // 區劃面積 is decided before the linked-model test in Build, so it is not filtered here
            // either: a 區劃 is a place in the plan, not an element the host model has to own.
            var hasRegion = painted.Any(IsArea);

            // Everything else is painted on the element, which the host model can only override
            // when the element is its own.
            var onElements = painted.Where(entry => !IsArea(entry) && !entry.IsLinked).ToList();

            if (hasRegion)
                yield return new LegendRow("未符合區劃", "紅色填滿區域", red, ReviewStatus.Fail);
            if (onElements.Count > 0)
                yield return new LegendRow("未符合構件與開口", "紅色元素顯示覆寫", red, ReviewStatus.Fail);
            if (onElements.Any(entry => entry.JunctionKind is not null))
                yield return new LegendRow("未符合層間帶", "立面紅色填滿區域", red, ReviewStatus.Fail);
        }

        var reviewed = new HashSet<string>(
            summary.Table.Entries.Select(entry => entry.ZoneId).Where(id => id is not null).Select(id => id!),
            StringComparer.Ordinal);

        foreach (var zone in (zones ?? Array.Empty<WrittenZoneArea>())
                     .Where(zone => zone is not null)
                     .GroupBy(zone => zone.ZoneId)
                     .Where(group => reviewed.Contains(group.Key.ToString("D")))
                     .Select(group => group.First())
                     .OrderBy(ZoneLabel, StringComparer.Ordinal))
        {
            // One 區劃 in several pieces has one Area per piece, all the same name and colour
            // (ColorSchemeEntries makes the same fold), so the legend names the 區劃 once.
            yield return new LegendRow(
                ZoneLabel(zone),
                ZoneFillLabel + " " + zone.Color.ToHex(),
                zone.Color);
        }

        LegendRow RedRow(string label, string format, int count) => new LegendRow(
            label,
            string.Format(CultureInfo.InvariantCulture, format, count),
            red,
            ReviewStatus.Fail);

        static bool IsArea(ReviewTableEntry entry) =>
            string.Equals(entry.CheckType, ReviewCheckTypes.CompartmentArea, StringComparison.Ordinal);
    }

    /// <summary>
    /// 法規版本、檢討時間及執行狀態 (spec 12.2), and what the sheet has to be traceable by: the package
    /// and the run it was printed from (spec 18 item 4). The two caveats are the summary's own words,
    /// so the legend and the note under the table cannot drift apart.
    /// </summary>
    private static IEnumerable<LegendRow> StampRows(ReviewSummary summary)
    {
        yield return new LegendRow("規則集", summary.RuleSetId);
        yield return new LegendRow("規則版本", summary.RuleSetVersion);
        yield return new LegendRow("檢討時間", summary.ReviewedAtText);
        yield return new LegendRow("執行狀態", ReviewRunStateText.Label(summary.Table.Run.State));
        yield return new LegendRow(
            "檢討結果",
            string.Format(
                CultureInfo.InvariantCulture,
                "{0}（{1}）",
                ReviewVerdictText.Label(summary.Verdict),
                summary.Counts.Text));
        yield return new LegendRow("工作包", summary.PackageId.ToString("D"));
        yield return new LegendRow("檢討紀錄", summary.RunId.ToString("D"));

        if (summary.StalenessNote is string stale) yield return new LegendRow("過期提醒", stale);
        if (summary.InferredComparatorsNote is string inferred) yield return new LegendRow("比較符號", inferred);
    }

    private static string StatusLabel(ReviewTableGroup group) => group.StaleCount > 0
        ? ReviewStatusText.Label(group.Status) + ReviewStaleMark.Text
        : ReviewStatusText.Label(group.Status);

    private static string ZoneLabel(WrittenZoneArea zone) =>
        string.IsNullOrWhiteSpace(zone.ZoneName) ? zone.ZoneId.ToString("D") : zone.ZoneName.Trim();

    /// <summary>
    /// The summary's lines by the result they came from. Matching on the result ID rather than on
    /// position is what lets the Type block read the very line the summary printed — the sign it
    /// decided on, and the precision it printed to — instead of formatting the values a second time.
    /// </summary>
    private static IReadOnlyDictionary<Guid, ReviewSummaryRow> RowsByResult(ReviewSummary summary)
    {
        var rows = new Dictionary<Guid, ReviewSummaryRow>();
        foreach (var row in summary.Rows)
        {
            if (row.ResultId is Guid id && !rows.ContainsKey(id)) rows[id] = row;
        }
        return rows;
    }
}
