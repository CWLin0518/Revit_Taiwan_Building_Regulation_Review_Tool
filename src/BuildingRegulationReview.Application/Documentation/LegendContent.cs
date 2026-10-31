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
/// Both sides are normalised the same way: lines trimmed, blank lines dropped. A text note that
/// came back with a trailing newline is not a change to report, and reporting it would make every
/// re-run rewrite a legend that already says the right thing.
/// </para>
/// </remarks>
public sealed class LegendContent
{
    private LegendContent(IEnumerable<string> lines, IEnumerable<ZoneColor> swatches)
    {
        Lines = new ReadOnlyCollection<string>(lines.ToList());
        Swatches = new ReadOnlyCollection<ZoneColor>(swatches.ToList());
    }

    /// <summary>A legend with nothing in it — what the adapter reports for a view it could not read.</summary>
    public static readonly LegendContent Empty =
        new LegendContent(Array.Empty<string>(), Array.Empty<ZoneColor>());

    /// <summary>The printed lines, in reading order: each block's title followed by its lines.</summary>
    public IReadOnlyList<string> Lines { get; }

    /// <summary>The colour swatches, in the same reading order as the lines that carry them.</summary>
    public IReadOnlyList<ZoneColor> Swatches { get; }

    public bool IsEmpty => Lines.Count == 0 && Swatches.Count == 0;

    /// <summary>
    /// What this run's legend says. A block with no rows contributes its title and its
    /// <see cref="LegendBlock.EmptyText"/>, exactly as <see cref="LegendBlock.Lines"/> prints it:
    /// the notice is part of the content, and a legend that lost it would read as a block nobody
    /// looked at.
    /// </summary>
    public static LegendContent From(ReviewLegendModel legend)
    {
        if (legend is null) throw new ArgumentNullException(nameof(legend));

        var lines = legend.Blocks.SelectMany(block => new[] { block.Title }.Concat(block.Lines));
        var swatches = legend.Blocks
            .SelectMany(block => block.Rows)
            .Where(row => row.Color.HasValue)
            .Select(row => row.Color!.Value);

        return Of(lines, swatches);
    }

    /// <summary>What the adapter read back out of a legend that is already in the project.</summary>
    /// <param name="lines">The lines the view prints, in reading order.</param>
    /// <param name="swatches">The colours it draws, in the same order.</param>
    public static LegendContent Of(IEnumerable<string>? lines, IEnumerable<ZoneColor>? swatches = null) =>
        new LegendContent(
            (lines ?? Array.Empty<string>())
                .Select(line => (line ?? string.Empty).Trim())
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
