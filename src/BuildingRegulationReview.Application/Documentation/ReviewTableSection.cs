using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using BuildingRegulationReview.Application.Reviews;
using BuildingRegulationReview.Domain.Regions;
using BuildingRegulationReview.Domain.Reviews;

namespace BuildingRegulationReview.Application.Documentation;

/// <summary>
/// Who decided a section's conclusion — the tool or the person
/// (<c>rules/compartment-review-table.md</c> §5).
/// </summary>
/// <remarks>
/// This travels all the way out to the panel and to <c>fire_review_document_get_output</c> for one
/// reason: a section the tool only printed the statute for must never read as a section the tool
/// checked. An agent that could not tell the two apart would report 七節全部檢討完畢 off a table
/// where five of the seven were left for a person.
/// </remarks>
public enum ReviewTableSectionSource
{
    /// <summary>The conclusion is summed up from this run's own results.</summary>
    Automatic,

    /// <summary>The section prints the statute and a blank for the person to confirm.</summary>
    Manual
}

public static class ReviewTableSectionSourceText
{
    public static string Label(ReviewTableSectionSource source) => source switch
    {
        ReviewTableSectionSource.Automatic => "工具判定",
        ReviewTableSectionSource.Manual => "人工確認",
        _ => throw new ArgumentOutOfRangeException(nameof(source))
    };
}

/// <summary>Whether this case has to satisfy a section at all (table spec §3.3).</summary>
public enum ReviewTableApplicabilityKind
{
    /// <summary>The section's conditions are met, so the case has to satisfy it.</summary>
    Applicable,

    /// <summary>The section's conditions are not met — with the reason, never on its own.</summary>
    NotApplicable,

    /// <summary>
    /// The model does not carry what the condition is decided on. Printed as its own state and
    /// never folded into 不適用: 「沒有這筆資料」 and 「這條不管本案」 are different findings
    /// (root SPEC §18 item 5).
    /// </summary>
    Undetermined
}

/// <summary>
/// What a section says about whether it applies to this case, in the words the sheet prints.
/// </summary>
/// <remarks>
/// A reason is required for every state but <see cref="ReviewTableApplicabilityKind.Applicable"/>.
/// 「本案不適用」 with nothing after it is the untraceable verdict spec §18 item 5 forbids: the reader
/// cannot tell whether the condition was tested or the section was skipped.
/// </remarks>
public sealed class ReviewTableApplicability
{
    private ReviewTableApplicability(ReviewTableApplicabilityKind kind, string reason)
    {
        Kind = kind;
        Reason = reason;
    }

    public ReviewTableApplicabilityKind Kind { get; }

    /// <summary>Why — empty only for a plain <see cref="ReviewTableApplicabilityKind.Applicable"/>.</summary>
    public string Reason { get; }

    public bool IsApplicable => Kind == ReviewTableApplicabilityKind.Applicable;

    /// <summary>The section applies; a reason may name the condition that brought it in.</summary>
    public static ReviewTableApplicability Applicable(string? reason = null) =>
        new ReviewTableApplicability(ReviewTableApplicabilityKind.Applicable, reason?.Trim() ?? string.Empty);

    public static ReviewTableApplicability NotApplicable(string reason) =>
        new ReviewTableApplicability(ReviewTableApplicabilityKind.NotApplicable, Required(reason, nameof(reason)));

    public static ReviewTableApplicability Undetermined(string reason) =>
        new ReviewTableApplicability(ReviewTableApplicabilityKind.Undetermined, Required(reason, nameof(reason)));

    public const string ApplicablePrefix = "本案適用";
    public const string NotApplicablePrefix = "本案不適用";
    public const string UndeterminedPrefix = "本案資料不足";

    public string Text
    {
        get
        {
            var prefix = Kind switch
            {
                ReviewTableApplicabilityKind.Applicable => ApplicablePrefix,
                ReviewTableApplicabilityKind.NotApplicable => NotApplicablePrefix,
                ReviewTableApplicabilityKind.Undetermined => UndeterminedPrefix,
                _ => throw new InvalidOperationException("An applicability has one of three states.")
            };

            return Reason.Length == 0 ? prefix : prefix + "：" + Reason;
        }
    }

    public override string ToString() => Text;

    private static string Required(string reason, string parameterName)
    {
        if (string.IsNullOrWhiteSpace(reason))
            throw new ArgumentException("不適用與資料不足都要寫理由，否則讀者分不出「測過了」與「沒看」。", parameterName);

        return reason.Trim();
    }
}

/// <summary>
/// One paragraph of statute, printed verbatim, with the clause it is
/// (<c>rules/compartment-review-table.md</c> §2.1).
/// </summary>
/// <remarks>
/// The citation is a field rather than part of the text because the text is quoted and the citation
/// is ours: the statute does not say 「第一項」 inside itself. Keeping them apart is what lets the
/// body be compared, character for character, against what the 法規 MCP returns.
/// </remarks>
public sealed class ReviewTableClause
{
    public ReviewTableClause(string citation, string body)
    {
        if (string.IsNullOrWhiteSpace(citation)) throw new ArgumentException("A clause names which clause it is.", nameof(citation));
        if (string.IsNullOrWhiteSpace(body)) throw new ArgumentException("A clause carries the statute's own words.", nameof(body));

        Citation = citation.Trim();
        Body = body.Trim();
    }

    /// <summary>Which clause this is — 「第一項」、「第一款」、「第三款第一目」.</summary>
    public string Citation { get; }

    /// <summary>The statute's own words, verbatim and unrewritten.</summary>
    public string Body { get; }

    public string Text => Citation + "：" + Body;

    public override string ToString() => Text;
}

/// <summary>
/// The sample of how a kind of 區劃 is drawn on the plan (table spec §4) — the 圖式 column of the
/// submitted table.
/// </summary>
/// <remarks>
/// <para>
/// This is not the red 未符合 mark (<c>ReviewMarkKind.Zone</c>). The two live side by side on the
/// sheet and answer different questions: the symbol says which hatch on the plan belongs to which
/// section, the red mark says which 區劃 failed.
/// </para>
/// <para>
/// <see cref="StyleKey"/> is what the legend sample and the plan's regions are both drawn from —
/// otherwise the sample on the table and the hatch on the drawing are two different patterns. The
/// styles are the tool's own, created in the project under a stable name derived from the symbol
/// (table spec §8 Q-5, decided 2026-11-04), so the key is the symbol's name unless
/// <see cref="FillPatternName"/> names a pattern already in the project to use instead. A key the
/// adapter can resolve neither way falls back to a solid fill and says so, the way
/// <see cref="LegendTemplateChoice"/> already handles a missing template.
/// </para>
/// </remarks>
public sealed class ReviewTableSymbol
{
    private ReviewTableSymbol(string name, string? fillPatternName, ZoneColor? color)
    {
        Name = name;
        FillPatternName = fillPatternName;
        Color = color;
    }

    /// <summary>What the table calls the symbol — 「單線框」、「斜線網」. Empty when there is none.</summary>
    public string Name { get; }

    /// <summary>
    /// A pattern already in the project to draw it with instead of the tool's own style; null — the
    /// normal case — leaves <see cref="StyleKey"/> naming the tool's own style for this symbol.
    /// </summary>
    public string? FillPatternName { get; }

    /// <summary>The colour the sample is drawn in; null draws it in the view's own colour.</summary>
    public ZoneColor? Color { get; }

    /// <summary>
    /// What the adapter resolves the sample's style from: the pattern the settings named, or else the
    /// symbol's own name, because the tool owns the styles and names them after the symbol (§8 Q-5).
    /// Null only for <see cref="None"/>, which has no counterpart on the plan to show.
    /// </summary>
    /// <remarks>
    /// This is why every named symbol is drawn with a sample even though none of the seven carries a
    /// colour of its own: a 「斜線網」 with nothing drawn beside it tells a reader nothing about which
    /// hatch on the plan the section is about (<see cref="ReviewTableLine.HasSample"/>).
    /// </remarks>
    public string? StyleKey => IsNone ? null : (FillPatternName ?? Name);

    public bool IsNone => Name.Length == 0;

    public const string Label = "圖式";

    /// <summary>What a section with no counterpart on the plan prints — the seventh section (§4).</summary>
    public const string NoneText = "無圖式";

    public static readonly ReviewTableSymbol None = new ReviewTableSymbol(string.Empty, null, null);

    public static ReviewTableSymbol Named(string name, string? fillPatternName = null, ZoneColor? color = null)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("A symbol has a name; use None when there is none.", nameof(name));

        return new ReviewTableSymbol(
            name.Trim(),
            string.IsNullOrWhiteSpace(fillPatternName) ? null : fillPatternName!.Trim(),
            color);
    }

    /// <summary>The same symbol drawn with a named fill pattern, as the settings resolved it.</summary>
    public ReviewTableSymbol WithFillPattern(string? fillPatternName, ZoneColor? color = null)
    {
        if (IsNone) throw new InvalidOperationException("第七節沒有對應的平面表示，不能給它填滿樣式。");

        return new ReviewTableSymbol(
            Name,
            string.IsNullOrWhiteSpace(fillPatternName) ? null : fillPatternName!.Trim(),
            color ?? Color);
    }

    public string Text => IsNone
        ? Label + "：" + NoneText
        : Label + "：" + Name;

    public override string ToString() => Text;
}

/// <summary>
/// One printed line of a section, with what the paper has to know about it: whether it is the
/// section's heading, whether it may be shortened when the sheet is short of room, and the sample —
/// a colour, a fill pattern, or both — that ties the line to the hatch on the plan.
/// </summary>
/// <remarks>
/// Only a conclusion may be capped. The statute, the remarks about it and the applicability are
/// wrapped as far as they need and never cut: 「不縮字、不截斷條文」 (table spec §6) — a 送審 table
/// whose statute is cut off is wrong on its face, and a 本案不適用 whose reason is cut off is the
/// untraceable verdict root SPEC §18 item 5 forbids.
/// </remarks>
public sealed class ReviewTableLine
{
    private ReviewTableLine(
        string text,
        bool isHeading,
        bool mayBeShortened,
        ZoneColor? color,
        string? fillPatternName = null)
    {
        Text = text;
        IsHeading = isHeading;
        MayBeShortened = mayBeShortened;
        Color = color;
        FillPatternName = fillPatternName;
    }

    public string Text { get; }

    /// <summary>The section's own heading, printed the way a block's title is.</summary>
    public bool IsHeading { get; }

    /// <summary>Whether a width-constrained sheet may print only the first lines of this.</summary>
    public bool MayBeShortened { get; }

    /// <summary>The colour the line's sample is drawn in, or null to leave the colour to the view.</summary>
    public ZoneColor? Color { get; }

    /// <summary>
    /// The style the sample is drawn with — <see cref="ReviewTableSymbol.StyleKey"/>: the tool's own
    /// style for that symbol, or the pattern the settings named instead. Null on every line that is
    /// not a 圖式; a key the adapter cannot resolve falls back to a solid fill and says so
    /// (table spec §4).
    /// </summary>
    public string? FillPatternName { get; }

    /// <summary>
    /// True when this line is drawn with a sample beside it, so the legend reserves its colour
    /// column. A named pattern needs one as much as a colour does: 「斜線網」 with nothing drawn
    /// beside it tells a reader nothing about which hatch on the plan belongs to this section.
    /// </summary>
    public bool HasSample => Color.HasValue || FillPatternName is not null;

    internal static ReviewTableLine Heading(string text) => new ReviewTableLine(text, true, false, null);

    /// <summary>A line of statute, a remark, a symbol sample or an applicability — never shortened.</summary>
    internal static ReviewTableLine Statute(string text, ZoneColor? color = null, string? fillPatternName = null) =>
        new ReviewTableLine(text, false, false, color, fillPatternName);

    internal static ReviewTableLine Conclusion(string text, ZoneColor? color = null) =>
        new ReviewTableLine(text, false, true, color);

    public override string ToString() => Text;
}

/// <summary>
/// One of the seven sections of the 防火區劃檢討表 (SPEC §12.2, <c>rules/compartment-review-table.md</c>):
/// its number, its title, the statute it rests on, that statute's own words, the symbol the plan
/// draws it with, the conclusion, and whether it applies to this case at all.
/// </summary>
/// <remarks>
/// <para>
/// All seven are always printed, and a section that does not apply prints why rather than
/// disappearing (table spec §3.3). A section that vanished would read as a section nobody ever
/// looked at, which root SPEC §18 item 5 is written to prevent.
/// </para>
/// <para>
/// The conclusion is a list of <see cref="LegendRow"/> rather than a type of its own so that one
/// kind of line travels the whole way to the paper: <see cref="ReviewLegendModel.Draw(double, double?, int, int, double?)"/>
/// lays rows out, <see cref="LegendContent"/> compares rows, and a row already carries the status
/// and the result ID a reader traces a 未符合 back by.
/// </para>
/// </remarks>
public sealed class ReviewTableSection
{
    public ReviewTableSection(
        ReviewTableSectionKind kind,
        ReviewTableApplicability applicability,
        IEnumerable<LegendRow>? verdict = null,
        ReviewTableSymbol? symbol = null)
    {
        if (!Enum.IsDefined(typeof(ReviewTableSectionKind), kind)) throw new ArgumentOutOfRangeException(nameof(kind));

        Kind = kind;
        Definition = ReviewTableSections.Definition(kind);
        Applicability = applicability ?? throw new ArgumentNullException(nameof(applicability));
        Symbol = symbol ?? Definition.Symbol;
        Verdict = new ReadOnlyCollection<LegendRow>((verdict ?? Array.Empty<LegendRow>())
            .Where(row => row is not null).ToList());

        if (Symbol.IsNone != Definition.Symbol.IsNone)
        {
            throw new ArgumentException(
                "圖式的有無是這一節的性質，不能由呼叫端改：第七節沒有平面表示，其餘六節都有。",
                nameof(symbol));
        }
    }

    public ReviewTableSectionKind Kind { get; }

    /// <summary>The fixed part of this section: its title, its statute and that statute's words.</summary>
    public ReviewTableSectionDefinition Definition { get; }

    /// <summary>The section number, 1 to 7, in the order the submitted table prints them.</summary>
    public int Ordinal => Definition.Ordinal;

    /// <summary>「一、」…「七、」 — the number as the table prints it.</summary>
    public string OrdinalText => Definition.OrdinalText;

    public string Title => Definition.Title;

    /// <summary>The statute, as 「建築設計施工編第七十九條」.</summary>
    public string LegalReference => Definition.LegalReference;

    /// <summary>The statute's own words, verbatim, clause by clause.</summary>
    public IReadOnlyList<ReviewTableClause> Clauses => Definition.Clauses;

    /// <summary>
    /// What has to be said about the statute itself — a dangling cross-reference, or a statute this
    /// tool cannot quote. Printed with the section, because a section that quoted nothing and said
    /// nothing about why would read as a section nobody looked at.
    /// </summary>
    public IReadOnlyList<string> Notes => Definition.Notes;

    /// <summary>Whether the tool decided this section or a person has to (table spec §5).</summary>
    public ReviewTableSectionSource Source => Definition.Source;

    public ReviewTableSymbol Symbol { get; }

    /// <summary>
    /// The conclusion lines. Summed up from this run for an automatic section; the blank
    /// <see cref="ReviewTableSections.ManualVerdictText"/> for a manual one.
    /// </summary>
    public IReadOnlyList<LegendRow> Verdict { get; }

    public ReviewTableApplicability Applicability { get; }

    /// <summary>「一、面積區劃［建築設計施工編第七十九條］」 — the section's own heading line.</summary>
    public string HeadingText => Definition.HeadingText;

    /// <summary>What marks a <see cref="Notes"/> line as a remark rather than as statute.</summary>
    public const string NotePrefix = "※";

    /// <summary>
    /// The lines this section prints, in order: the heading, the statute clause by clause, the
    /// remarks, the symbol sample, then the conclusion and the applicability — each with what the
    /// paper has to know about it (<see cref="ReviewTableLine"/>).
    /// </summary>
    /// <remarks>
    /// <para>
    /// This is the one place that decides what a section prints. <see cref="Lines"/> reads it, and so
    /// does the layout (<see cref="ReviewLegendModel.Draw(double, double?, int, int, double?)"/>): a second list
    /// kept beside it would be the drawing and the content disagreeing about the same section.
    /// </para>
    /// <para>
    /// A section that does not apply, or whose condition could not be decided, prints no conclusion
    /// line: a 「◎本案人工確認：________」 under 「本案不適用」 asks the person to confirm something
    /// nobody has to. The statute and the symbol are still printed — that a section was considered
    /// and ruled out is exactly what a submitted table has to show.
    /// </para>
    /// <para>
    /// With one exception, and it is not a small one: a <see cref="Findings"/> row survives whatever
    /// the applicability says. 不適用 is derived from the model's own facts, while a result's
    /// <see cref="ReviewTableEntry.EffectiveStatus"/> can have been overridden by hand to 未符合 or
    /// 待確認 — so the two really can disagree, and the sheet that drops the 未符合 is the sheet that
    /// hides it from 送審 (root SPEC §18 item 5). Findings print after the applicability, under
    /// <see cref="NotApplicableFindingsNote"/>, so the reader is told both things in the order that
    /// makes sense: this section was ruled out, and here is what still needs answering.
    /// </para>
    /// </remarks>
    public IEnumerable<ReviewTableLine> PrintedLines
    {
        get
        {
            yield return ReviewTableLine.Heading(HeadingText);

            foreach (var clause in Clauses) yield return ReviewTableLine.Statute(clause.Text);

            foreach (var note in Notes) yield return ReviewTableLine.Statute(NotePrefix + note);

            yield return ReviewTableLine.Statute(Symbol.Text, Symbol.Color, Symbol.StyleKey);

            if (Applicability.IsApplicable)
            {
                foreach (var row in Verdict) yield return ReviewTableLine.Conclusion(row.Text, row.Color);
            }

            if (!Applicability.IsApplicable || Applicability.Reason.Length > 0)
                yield return ReviewTableLine.Statute(Applicability.Text);

            if (!Applicability.IsApplicable && Findings.Count > 0)
            {
                yield return ReviewTableLine.Statute(NotePrefix + NotApplicableFindingsNote);
                foreach (var row in Findings) yield return ReviewTableLine.Conclusion(row.Text, row.Color);
            }
        }
    }

    /// <summary>
    /// What stands above the findings of a section that does not apply, so the two statements are
    /// not read as a contradiction — see <see cref="PrintedLines"/>.
    /// </summary>
    public const string NotApplicableFindingsNote =
        "本節判定為不適用，但檢討結果仍有下列未符合或待確認項目，請一併確認。";

    /// <summary>
    /// The conclusion rows that are a finding rather than a pass: 未符合, and anything in the 待確認
    /// band (資料不足、人工覆核、未檢討). These are the rows a 送審 sheet may never drop, whatever the
    /// section's applicability turned out to be.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A pass is not listed: 「皆符合規定」 under 「本案不適用」 is the contradiction with nothing at
    /// stake, and printing it would make every ruled-out section carry a conclusion again, which is
    /// what §3.1 asks it not to do. The band is read from <see cref="LegendRow.Status"/> rather than
    /// off the text, so a reworded conclusion line cannot quietly stop counting as a finding.
    /// </para>
    /// <para>
    /// A 待確認 row counts only when this section has a result to point at — some row carrying a
    /// <see cref="LegendRow.ResultId"/>. The one 待確認 row that fails that test is the 「本次檢討未
    /// 產生⟨subject⟩結果」 placeholder <see cref="ReviewTableVerdict.Of"/> emits for a section with no
    /// results at all, and it says exactly what the applicability line above it already says. Were
    /// it a finding, a section nothing ran for would print more than one that ran and passed.
    /// </para>
    /// </remarks>
    public IReadOnlyList<LegendRow> Findings
    {
        get
        {
            var pointsAtResults = Verdict.Any(row => row.ResultId.HasValue);

            return new ReadOnlyCollection<LegendRow>(Verdict
                .Where(row => row.Status is ReviewStatus status && IsFinding(status, pointsAtResults))
                .ToList());
        }
    }

    private static bool IsFinding(ReviewStatus status, bool pointsAtResults) =>
        status == ReviewStatus.Fail ||
        (pointsAtResults && ReviewStatusBands.Of(status) == ReviewStatusBand.Pending);

    /// <summary>The lines this section prints, as text — <see cref="PrintedLines"/> without the layout's share.</summary>
    public IEnumerable<string> Lines => PrintedLines.Select(line => line.Text);

    /// <summary>
    /// What marks the 未符合／待確認 rows a conclusion lists under its headline, so a one-line summary
    /// can say they are there without repeating them (table spec §5.1).
    /// </summary>
    public const string VerdictDetailSuffixFormat = "（另 {0} 列明細）";

    /// <summary>
    /// This section in one line: 節次、標題、誰判定的、適用性，and the conclusion's headline —
    /// 「一、面積區劃（工具判定）：本案適用；◎區劃面積 共 3 處，皆符合規定→OK」.
    /// </summary>
    /// <remarks>
    /// Here rather than in the adapters because it is the sentence that stops the misreading
    /// <c>Source</c> exists to prevent: <c>fire_review_document_get_output</c> and
    /// <c>fire_review_document_run</c> hand it to an agent beside the structured fields, and a second
    /// spelling of it in the MCP layer would be a second answer to 「這一節是誰判定的」.
    /// Unlike <see cref="PrintedLines"/> it always states the applicability — a summary that omitted
    /// 「本案適用」 would read as a section whose condition was never tested — and it prints the
    /// conclusion of a section that does not apply only when that conclusion is a
    /// <see cref="Findings"/> row, for the reason <see cref="PrintedLines"/> prints it.
    /// </remarks>
    public string SummaryText
    {
        get
        {
            var text = string.Format(
                CultureInfo.InvariantCulture,
                "{0}{1}（{2}）：{3}",
                OrdinalText,
                Title,
                ReviewTableSectionSourceText.Label(Source),
                Applicability.Text);

            // 不適用 reports only what still needs answering; 適用 reports the conclusion as it is.
            var reported = Applicability.IsApplicable ? Verdict : Findings;
            if (reported.Count == 0) return text;

            text += "；" + reported[0].Text;
            if (reported.Count > 1)
            {
                text += string.Format(
                    CultureInfo.InvariantCulture, VerdictDetailSuffixFormat, reported.Count - 1);
            }

            return text;
        }
    }

    /// <summary>True when something this section prints needs the legend's colour column.</summary>
    public bool HasSwatches => PrintedLines.Any(line => line.HasSample);

    /// <summary>
    /// What a section says when this run produced nothing for it. The statute is still printed, so
    /// the table has its seven sections; the applicability says the content is missing rather than
    /// letting a blank read as 「檢討過，沒事」 (table spec §3.3).
    /// </summary>
    public const string NotProducedReason =
        "本次執行未產生這一節的內容，請確認檢討已完成並重新產生圖說。";

    /// <summary>A section of any kind with nothing from this run — see <see cref="NotProducedReason"/>.</summary>
    public static ReviewTableSection NotProduced(ReviewTableSectionKind kind) =>
        new ReviewTableSection(kind, ReviewTableApplicability.Undetermined(NotProducedReason));

    /// <summary>A manual section: the statute, the blank, and why it applies or does not.</summary>
    public static ReviewTableSection Manual(ReviewTableSectionKind kind, ReviewTableApplicability applicability)
    {
        var definition = ReviewTableSections.Definition(kind);
        if (definition.Source != ReviewTableSectionSource.Manual)
            throw new ArgumentException("這一節是工具判定的，不能印成人工確認。", nameof(kind));

        return new ReviewTableSection(
            kind,
            applicability,
            applicability.IsApplicable ? new[] { new LegendRow(ReviewTableSections.ManualVerdictText) } : null);
    }

    public override string ToString() => string.Format(
        CultureInfo.InvariantCulture,
        "{0}{1}（{2}）",
        OrdinalText,
        Title,
        ReviewTableSectionSourceText.Label(Source));
}
