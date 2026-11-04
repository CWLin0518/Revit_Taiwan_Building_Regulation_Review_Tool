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
    internal LegendLinePlacement(
        string text,
        bool isTitle,
        SheetRegion textRegion,
        SheetRegion? swatch,
        ZoneColor? color,
        string? fillPatternName = null)
    {
        Text = text;
        IsTitle = isTitle;
        TextRegion = textRegion;
        Swatch = swatch;
        Color = color;
        FillPatternName = fillPatternName;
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

    /// <summary>
    /// The sample's rectangle, in the same coordinates; null when the line has nothing to show
    /// beside it — neither a colour nor a fill pattern.
    /// </summary>
    public SheetRegion? Swatch { get; }

    /// <summary>
    /// The colour to fill <see cref="Swatch"/> with; null means the sample is drawn in the view's own
    /// colour, which is what a 圖式 with a pattern but no colour of its own asks for. Null therefore
    /// no longer implies that <see cref="Swatch"/> is null — a sample is drawn whenever there is
    /// either a colour or a <see cref="FillPatternName"/>.
    /// </summary>
    public ZoneColor? Color { get; }

    /// <summary>
    /// The Revit fill pattern to draw <see cref="Swatch"/> with — a section's 圖式 sample (table
    /// spec §4). Null everywhere else, and null for a 圖式 whose pattern the settings did not name,
    /// which leaves the adapter to fall back to a solid fill and say so
    /// (<see cref="LegendTemplateChoice"/>).
    /// </summary>
    /// <remarks>
    /// Carried here rather than resolved here: the Application layer has no fill patterns to look up,
    /// and which patterns the table uses is still open (table spec §8 Q-5). What this adds is the
    /// channel — the sample stops being 「a solid bar」 by construction, so the adapter can draw the
    /// hatch the plan draws without the two sides inventing it separately.
    /// <para>
    /// It is deliberately not part of <see cref="LegendDrawing.Content"/> yet. Content is what a
    /// re-run reads back out of the model and compares; the pattern is only read back once the
    /// adapter draws it (P4-T3R step 4), and a field in the comparison that nothing can report would
    /// make every re-run rewrite a legend that already said the right thing.
    /// </para>
    /// </remarks>
    public string? FillPatternName { get; }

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
