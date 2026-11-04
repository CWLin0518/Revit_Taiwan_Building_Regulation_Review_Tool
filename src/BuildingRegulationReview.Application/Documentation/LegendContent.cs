using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using BuildingRegulationReview.Domain.Regions;

namespace BuildingRegulationReview.Application.Documentation;

/// <summary>
/// What a legend says, in the only two forms both sides of the comparison can hold: the lines it
/// prints, and the colour swatches it draws, in order (P4-T03「重跑更新既有內容，不重複建立」).
/// </summary>
/// <remarks>
/// <para>
/// This is the unit <see cref="LegendUpdatePlan"/> compares: one of these built from the
/// <see cref="ReviewLegendModel"/> this run wants, against one the adapter read back out of the
/// legend that is already there. Keeping it to lines and swatches is what lets the comparison live
/// in the Application layer — the adapter can report both without the Application layer knowing
/// anything about text notes or filled regions.
/// </para>
/// <para>
/// The swatches are compared as well as the lines because a colour is content. A 區劃 recoloured in
/// the Editor changes the legend's meaning while every line stays identical (the hex is printed in
/// the 區劃底色 line's value, but the red rows carry their colour only in the swatch), and a legend
/// still explaining last week's colours is worse than no legend.
/// </para>
/// <para>
/// Both sides are normalised the same way: broken at line breaks, trimmed, blank lines dropped. A
/// text note that came back with a trailing newline is not a change to report, and reporting it
/// would make every re-run rewrite a legend that already says the right thing. Splitting matters
/// for the same reason: a manual override reason is typed into a multi-line box
/// (<c>FireReviewOverrideDialog</c>), so one <see cref="LegendRow"/> can carry an embedded newline
/// that this side would count as one line while an adapter reading the note back reports two. Then
/// no re-run would ever come out <see cref="LegendChange.Unchanged"/>. Normalising to the smaller
/// unit on both sides makes the comparison independent of how either side packs its lines.
/// </para>
/// </remarks>
public sealed class LegendContent
{
    /// <summary>
    /// Both line breaks, each taken on its own: splitting on either character turns CRLF into one
    /// break and an empty piece, and the empty piece is dropped with the blank lines.
    /// </summary>
    private static readonly char[] LineBreaks = { '\r', '\n' };

    private LegendContent(IEnumerable<string> lines, IEnumerable<ZoneColor> swatches)
    {
        Lines = new ReadOnlyCollection<string>(lines.ToList());
        Swatches = new ReadOnlyCollection<ZoneColor>(swatches.ToList());
    }

    /// <summary>A legend with nothing in it — what the adapter reports for a view it could not read.</summary>
    public static readonly LegendContent Empty =
        new LegendContent(Array.Empty<string>(), Array.Empty<ZoneColor>());

    /// <summary>
    /// The printed lines, in reading order: the seven sections of the 檢討表, then each block's title
    /// followed by its lines.
    /// </summary>
    public IReadOnlyList<string> Lines { get; }

    /// <summary>
    /// The colour swatches, in reading order. This is not a per-line list and is not aligned to
    /// <see cref="Lines"/>: the nth swatch is the nth <em>coloured row</em>, with the titles, the
    /// uncoloured rows and the empty-block notices contributing no entry. An adapter reporting what
    /// it read back lists the swatches it found in reading order and nothing for the lines without
    /// one; padding the list to match the lines would compare unequal against every run.
    /// </summary>
    public IReadOnlyList<ZoneColor> Swatches { get; }

    public bool IsEmpty => Lines.Count == 0 && Swatches.Count == 0;

    /// <summary>
    /// What this run's table and legend say, in the order they are printed: the seven sections
    /// (<see cref="ReviewTableSection.Lines"/>) and then the blocks. A block with no rows contributes
    /// its title and its <see cref="LegendBlock.EmptyText"/>, exactly as
    /// <see cref="LegendBlock.Lines"/> prints it: the notice is part of the content, and a legend
    /// that lost it would read as a block nobody looked at.
    /// </summary>
    /// <remarks>
    /// The statute the sections quote is part of the content too, even though it is the same on every
    /// sheet. The comparison exists to tell a legend that already says the right thing from one that
    /// has to be rewritten, and a table whose statute was edited or replaced by hand has to come out
    /// as a change.
    /// </remarks>
    public static LegendContent From(ReviewLegendModel legend)
    {
        if (legend is null) throw new ArgumentNullException(nameof(legend));

        var lines = legend.Sections.SelectMany(section => section.Lines)
            .Concat(legend.Blocks.SelectMany(block => new[] { block.Title }.Concat(block.Lines)));

        // In the order they are drawn: each section's symbol sample and conclusion swatches first,
        // then the blocks' rows (ReviewLegendModel.Draw lays the sections out before the blocks).
        var swatches = legend.Sections
            .SelectMany(section => section.PrintedLines)
            .Where(line => line.Color.HasValue)
            .Select(line => line.Color!.Value)
            .Concat(legend.Blocks
                .SelectMany(block => block.Rows)
                .Where(row => row.Color.HasValue)
                .Select(row => row.Color!.Value));

        return Of(lines, swatches);
    }

    /// <summary>
    /// What the adapter read back out of a legend that is already in the project. A line holding
    /// several lines' worth of text is broken up, so it does not matter whether a side reports one
    /// text note as one string or as the lines it prints.
    /// </summary>
    /// <param name="lines">The lines the view prints, in reading order.</param>
    /// <param name="swatches">The colours it draws, in the same order.</param>
    public static LegendContent Of(IEnumerable<string>? lines, IEnumerable<ZoneColor>? swatches = null) =>
        new LegendContent(
            (lines ?? Array.Empty<string>())
                .SelectMany(line => (line ?? string.Empty).Split(LineBreaks))
                .Select(line => line.Trim())
                .Where(line => line.Length > 0),
            swatches ?? Array.Empty<ZoneColor>());

    /// <summary>Whether the legend already says this, swatches included. A missing legend never does.</summary>
    public bool SameAs(LegendContent? other) =>
        other is not null &&
        Lines.SequenceEqual(other.Lines, StringComparer.Ordinal) &&
        Swatches.SequenceEqual(other.Swatches);

    public override string ToString() => string.Format(
        CultureInfo.InvariantCulture,
        "圖例內容 {0} 行、{1} 個色塊",
        Lines.Count,
        Swatches.Count);
}
