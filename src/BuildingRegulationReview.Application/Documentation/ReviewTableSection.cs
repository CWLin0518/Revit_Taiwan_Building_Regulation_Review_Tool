using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using BuildingRegulationReview.Domain.Regions;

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
/// <see cref="FillPatternName"/> is the Revit fill pattern the legend sample and the plan's regions
/// both have to be drawn with — otherwise the sample on the table and the hatch on the drawing are
/// different patterns. It is left unset here because which patterns to use is still open (table spec
/// §8 Q-5); unset means the adapter falls back to a solid fill and says so, the way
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

    /// <summary>The Revit fill pattern to draw it with; null leaves the choice to the adapter.</summary>
    public string? FillPatternName { get; }

    /// <summary>The colour the sample is drawn in; null draws it in the view's own colour.</summary>
    public ZoneColor? Color { get; }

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
/// kind of line travels the whole way to the paper: <see cref="ReviewLegendModel.Draw(double, double?, int)"/>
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
    /// symbol sample, then the conclusion and the applicability.
    /// </summary>
    /// <remarks>
    /// A section that does not apply, or whose condition could not be decided, prints no conclusion
    /// line: a 「◎本案人工確認：________」 under 「本案不適用」 asks the person to confirm something
    /// nobody has to. The statute and the symbol are still printed — that a section was considered
    /// and ruled out is exactly what a submitted table has to show.
    /// </remarks>
    public IEnumerable<string> Lines
    {
        get
        {
            yield return HeadingText;

            foreach (var clause in Clauses) yield return clause.Text;

            foreach (var note in Notes) yield return NotePrefix + note;

            yield return Symbol.Text;

            if (Applicability.IsApplicable)
            {
                foreach (var row in Verdict) yield return row.Text;
            }

            if (!Applicability.IsApplicable || Applicability.Reason.Length > 0)
                yield return Applicability.Text;
        }
    }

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
