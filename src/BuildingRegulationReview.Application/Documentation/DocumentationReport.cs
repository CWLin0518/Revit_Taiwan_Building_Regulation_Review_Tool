using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using BuildingRegulationReview.Application.WriteBack;

namespace BuildingRegulationReview.Application.Documentation;

/// <summary>One titled block of the 圖說 report, with its lines in the order they were produced.</summary>
public sealed class DocumentationReportSection
{
    public DocumentationReportSection(string title, IEnumerable<string>? lines)
    {
        if (string.IsNullOrWhiteSpace(title)) throw new ArgumentException("A section needs a title.", nameof(title));

        Title = title.Trim();
        Lines = new ReadOnlyCollection<string>(Distinct(lines).ToList());
    }

    public string Title { get; }

    /// <summary>The block's lines: never blank, never the same line twice.</summary>
    public IReadOnlyList<string> Lines { get; }

    public bool IsEmpty => Lines.Count == 0;

    /// <summary>The block as text, one line per entry, ready to show or put on the clipboard.</summary>
    public string Text => Title + Environment.NewLine +
        string.Join(Environment.NewLine, Lines.Select(line => "・" + line));

    public override string ToString() => Text;

    /// <summary>
    /// Drops blanks and repeats, keeping the first of each. The stages of one run say overlapping
    /// things on purpose — what the paper measured reaches both <see cref="DocumentationNotes"/> and
    /// the result it was carried into — and a user reading the same sentence twice reads it as two
    /// findings.
    /// </summary>
    private static IEnumerable<string> Distinct(IEnumerable<string>? lines)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);

        foreach (var line in lines ?? Array.Empty<string>())
        {
            if (string.IsNullOrWhiteSpace(line)) continue;

            var trimmed = line.Trim();
            if (seen.Add(trimmed)) yield return trimmed;
        }
    }
}

/// <summary>
/// 製作圖說 as the user reads it: one headline and the blocks under it (spec 12.4「產出紀錄」).
/// </summary>
/// <remarks>
/// <para>
/// The panel item and the MCP tool report the same run, so the wording is worked out once, here,
/// rather than twice in two adapters that would drift (AGENT.md 原則 1). Nothing in this class
/// touches Revit or WPF, which is also what makes the one thing that is easy to get wrong testable:
/// a line that only one stage of the run knows about must still appear, and a line two stages both
/// know about must appear once.
/// </para>
/// <para>
/// It judges nothing. 符合／未符合 is the stored run's, and whether a 圖說 may be issued is
/// <see cref="DocumentationEligibility"/>'s; this only arranges what they said.
/// </para>
/// </remarks>
public sealed class DocumentationReport
{
    public const string ChangesTitle = "模型變更";
    public const string SummaryTitle = "檢討摘要";
    public const string LayoutTitle = "圖紙排版";
    public const string NotesTitle = "註記";
    public const string ManualTitle = "需人工處理";
    public const string StepsTitle = "逐項結果";

    private DocumentationReport(string headline, bool isBlocked, bool isPreview, IEnumerable<DocumentationReportSection> sections)
    {
        Headline = headline;
        IsBlocked = isBlocked;
        IsPreview = isPreview;
        Sections = new ReadOnlyCollection<DocumentationReportSection>(
            sections.Where(section => !section.IsEmpty).ToList());
    }

    /// <summary>The one line that says what happened, shown above everything else.</summary>
    public string Headline { get; }

    /// <summary>True when no 圖說 was produced and the headline is the reason.</summary>
    public bool IsBlocked { get; }

    /// <summary>True when the model was deliberately left as it was.</summary>
    public bool IsPreview { get; }

    /// <summary>The blocks that have something in them, in reading order.</summary>
    public IReadOnlyList<DocumentationReportSection> Sections { get; }

    public DocumentationReportSection? Section(string title) =>
        Sections.FirstOrDefault(section => string.Equals(section.Title, title, StringComparison.Ordinal));

    /// <summary>The whole report as text: the headline, then each block with a blank line before it.</summary>
    public string Text => string.Join(
        Environment.NewLine + Environment.NewLine,
        new[] { Headline }.Concat(Sections.Select(section => section.Text)));

    public override string ToString() => Headline;

    /// <summary>
    /// Arranges one run's output.
    /// </summary>
    /// <param name="blocked">
    /// Why nothing was produced; null when the run reached the sheet. It wins the headline: a run
    /// that was stopped has no sheet summary, and the stages that did run said why in the notes.
    /// </param>
    /// <param name="sheet">
    /// What the assembly did, when it got that far. Its <see cref="SheetAssemblyResult.Notes"/> and
    /// <see cref="SheetAssemblyResult.ManualActions"/> already carry what the earlier stages said,
    /// which is why <paramref name="notes"/> is merged into them rather than shown separately.
    /// </param>
    /// <param name="notes">
    /// The run's own collector. The only place anything said <em>after</em> the assembly returned can
    /// appear — and the only place at all when the run stopped before there was a sheet.
    /// </param>
    /// <param name="layout">
    /// The arrangement the viewports were placed by, with every issue reported against it. Its
    /// issues get their own block, and are left out of <see cref="NotesTitle"/>, where the result
    /// also carries them: a 必須處理 overlap belongs under a heading the user can find.
    /// </param>
    /// <param name="saved">Whether the package's record of its legend views and sheet reached the model.</param>
    public static DocumentationReport Of(
        string? blocked,
        bool isPreview,
        ReviewSummary? summary = null,
        SheetAssemblyResult? sheet = null,
        DocumentationNotes? notes = null,
        SheetLayout? layout = null,
        bool saved = false)
    {
        blocked = string.IsNullOrWhiteSpace(blocked) ? null : blocked!.Trim();

        var layoutLines = layout is null
            ? Array.Empty<string>()
            : new[] { layout.Summary }.Concat(layout.Issues.Select(issue => issue.Text)).ToArray();

        return new DocumentationReport(
            Headlined(blocked, isPreview, sheet),
            blocked is not null,
            isPreview,
            new[]
            {
                new DocumentationReportSection(ChangesTitle, Changes(blocked, isPreview, saved)),
                new DocumentationReportSection(SummaryTitle, Summarised(summary)),
                new DocumentationReportSection(LayoutTitle, layoutLines),
                new DocumentationReportSection(NotesTitle, Noted(sheet, notes, layoutLines)),
                new DocumentationReportSection(ManualTitle, Manual(sheet, notes)),
                // The steps as the result itself allows them to be read: a run that was undone says
                // so on every line, rather than listing 已新增 about outputs the user would not find
                // (驗證清單 C-33). The rule is SheetAssemblyResult.StepTexts' and only its.
                new DocumentationReportSection(StepsTitle, sheet is null
                    ? Array.Empty<string>()
                    : sheet.StepTexts),
            });
    }

    private static string Headlined(string? blocked, bool isPreview, SheetAssemblyResult? sheet)
    {
        if (blocked is not null) return blocked;
        if (sheet is not null) return sheet.Summary;

        // No sheet and no reason: the caller handed over a result it never filled in. Saying so beats
        // an empty line that reads like success.
        return isPreview
            ? "試算結果（模型未變更）：這次沒有組裝圖紙。"
            : "這次沒有組裝圖紙。";
    }

    private static IEnumerable<string> Changes(string? blocked, bool isPreview, bool saved)
    {
        if (isPreview) yield return "這是預覽：模型沒有任何變更，上面寫的是正式產生時會做的事。";
        else if (blocked is not null) yield return "沒有產生圖說，模型沒有留下這次的變更。";

        if (saved) yield return "已更新這個工作包記住的圖例視圖與圖紙。";
    }

    private static IEnumerable<string> Summarised(ReviewSummary? summary)
    {
        if (summary is null) yield break;

        yield return summary.ToString();
        foreach (var section in summary.Sections) yield return section.Heading;
        foreach (var note in summary.Notes) yield return note;
    }

    /// <summary>
    /// What both collectors said, the result's first, minus the layout's issues, which have their
    /// own block. The result is seeded from the plan and carries the notes it was given, so it is
    /// the fuller of the two; anything said after it was built is only in <paramref name="notes"/>.
    /// </summary>
    private static IEnumerable<string> Noted(
        SheetAssemblyResult? sheet,
        DocumentationNotes? notes,
        IReadOnlyCollection<string> layoutLines)
    {
        var shown = new HashSet<string>(layoutLines, StringComparer.Ordinal);

        return (sheet?.Notes ?? Array.Empty<string>())
            .Concat(notes?.Notes ?? Array.Empty<string>())
            .Where(line => !string.IsNullOrWhiteSpace(line) && !shown.Contains(line.Trim()));
    }

    private static IEnumerable<string> Manual(SheetAssemblyResult? sheet, DocumentationNotes? notes) =>
        (sheet?.ManualActions ?? Array.Empty<ManualAction>())
        .Concat(notes?.ManualActions ?? Array.Empty<ManualAction>())
        .Select(action => action.Text);
}
