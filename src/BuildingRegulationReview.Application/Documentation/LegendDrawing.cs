using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using BuildingRegulationReview.Domain.Regions;

namespace BuildingRegulationReview.Application.Documentation;

/// <summary>
/// One line of a legend, placed on paper: what it says, where it goes and the colour swatch beside
/// it when it has one (spec 12.2).
/// </summary>
/// <remarks>
/// A line is the unit on purpose. It is the unit <see cref="LegendContent"/> compares, so an adapter
/// that draws one of these per line reads back exactly what it drew; and it is the only unit a
/// swatch can be aligned against without the Application layer knowing how Revit lays out glyphs.
/// </remarks>
public sealed class LegendLinePlacement
{
    internal LegendLinePlacement(string text, bool isTitle, SheetRegion textRegion, SheetRegion? swatch, ZoneColor? color)
    {
        Text = text;
        IsTitle = isTitle;
        TextRegion = textRegion;
        Swatch = swatch;
        Color = color;
    }

    /// <summary>The text as it is printed — a block's title, a row's <see cref="LegendRow.Text"/>, or an empty block's notice.</summary>
    public string Text { get; }

    /// <summary>
    /// True for a block's title. The adapter may draw it differently (bold, a rule under it); it must
    /// not leave it out, because a block's title is part of its content
    /// (<see cref="LegendContent.From"/>).
    /// </summary>
    public bool IsTitle { get; }

    /// <summary>
    /// Where the text goes, in millimetres from the legend's own bottom-left corner with Y pointing
    /// up — the same convention as every other <see cref="SheetRegion"/> in this layer, so the
    /// adapter converts to feet once and never flips an axis.
    /// </summary>
    public SheetRegion TextRegion { get; }

    /// <summary>The colour swatch's rectangle, in the same coordinates; null when the line has no colour.</summary>
    public SheetRegion? Swatch { get; }

    /// <summary>The colour to fill <see cref="Swatch"/> with; null exactly when <see cref="Swatch"/> is null.</summary>
    public ZoneColor? Color { get; }

    public override string ToString() => string.Format(
        CultureInfo.InvariantCulture,
        "{0}（{1:0.#}, {2:0.#}）",
        Text,
        TextRegion.LeftMm,
        TextRegion.BottomMm);
}

/// <summary>
/// A legend laid out on paper, line by line: the one source of both the size the layout reserves for
/// it and the geometry the adapter draws (<see cref="ReviewLegendModel.Draw"/>).
/// </summary>
/// <remarks>
/// <para>
/// The two have to come from the same calculation. A slot sized by one formula and filled by another
/// produces a legend that overflows its viewport — reported by nothing, because the layout checked
/// the number it invented rather than the drawing — which is the failure
/// <see cref="SheetLayoutIssue"/> exists to prevent. So <see cref="ReviewLegendModel.SlotRequest"/>
/// takes its width and height from here rather than working them out again.
/// </para>
/// <para>
/// The estimate is still an estimate: the real width of a text note is only known once Revit has
/// laid the glyphs out, and the layout has to be previewed before a single view is created
/// (spec 12.3). What this removes is the second, avoidable kind of error — the two sides disagreeing
/// with each other.
/// </para>
/// </remarks>
public sealed class LegendDrawing
{
    internal LegendDrawing(double widthMm, double heightMm, double textHeightMm, IEnumerable<LegendLinePlacement> lines)
    {
        WidthMm = widthMm;
        HeightMm = heightMm;
        TextHeightMm = textHeightMm;
        Lines = new ReadOnlyCollection<LegendLinePlacement>(lines.ToList());
    }

    /// <summary>The paper the whole legend needs, including its padding.</summary>
    public double WidthMm { get; }

    public double HeightMm { get; }

    /// <summary>The printed text height the drawing was laid out at — what the adapter sets its text type to.</summary>
    public double TextHeightMm { get; }

    /// <summary>Every line, in reading order: each block's title followed by its lines.</summary>
    public IReadOnlyList<LegendLinePlacement> Lines { get; }

    /// <summary>The whole legend's rectangle, for an adapter that draws a border round it.</summary>
    public SheetRegion Region => new SheetRegion(0, 0, WidthMm, HeightMm);

    /// <summary>
    /// What this drawing says, in the form <see cref="LegendUpdatePlan"/> compares. Built from the
    /// placed lines rather than from the model again, so「what was drawn」and「what was wanted」
    /// cannot drift apart.
    /// </summary>
    public LegendContent Content => LegendContent.Of(
        Lines.Select(line => line.Text),
        Lines.Where(line => line.Color.HasValue).Select(line => line.Color!.Value));

    public override string ToString() => string.Format(
        CultureInfo.InvariantCulture,
        "圖例版面 {0:0.#} × {1:0.#} mm、{2} 行",
        WidthMm,
        HeightMm,
        Lines.Count);
}
