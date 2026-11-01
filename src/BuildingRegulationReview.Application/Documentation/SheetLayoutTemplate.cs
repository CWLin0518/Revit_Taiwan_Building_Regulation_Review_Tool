using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;

namespace BuildingRegulationReview.Application.Documentation;

/// <summary>
/// The paper a sheet is laid out on and the rules the automatic layout follows (spec 12.3「內容可由
/// 配置檔定義」).
/// </summary>
/// <remarks>
/// <para>
/// The template is settings, not geometry that was measured: the defaults describe an A1 sheet with
/// the title block strip down the right-hand edge, which is what a Taiwanese 建築 drawing set almost
/// always is. The adapter that opens the real title block replaces <see cref="ReservedRegions"/>
/// with the strip it measured (<see cref="WithPaper"/>, <see cref="WithReserved"/>) rather than
/// trusting the default — a project with its own title block is the normal case, not an exception.
/// </para>
/// <para>
/// Nothing here reads a document, so the whole layout rule — including what happens when the
/// content does not fit — is assertable with no Revit open (P4-T01 exit criterion).
/// </para>
/// </remarks>
public sealed class SheetLayoutTemplate
{
    /// <summary>
    /// The version of this settings shape. It travels with a stored layout, so a template written
    /// by an older build can be recognised instead of being read with today's meaning.
    /// </summary>
    public const string CurrentSchemaVersion = "1.0";

    /// <summary>A1 landscape, the default paper (spec 12.3).</summary>
    public const double A1WidthMm = 841;
    public const double A1HeightMm = 594;

    /// <summary>
    /// The usual width of an A1 title block strip. Only a starting point: a layout that matters is
    /// arranged against the strip the adapter measured on the project's own title block.
    /// </summary>
    public const double DefaultTitleBlockStripMm = 170;

    /// <summary>
    /// The smallest paper a user may ask to lay out on, in millimetres
    /// (<see cref="WithChosenPaper"/>). Below this it is not a sheet, and the margins alone would
    /// leave nothing to arrange.
    /// </summary>
    /// <remarks>
    /// A bound on what is <em>asked for</em>, not on what is measured: a title block family that
    /// measures something other than paper is handled where it is read, by falling back to the
    /// settings and saying so, not by refusing to build a template. So this is checked in
    /// <see cref="WithChosenPaper"/> rather than in the constructor.
    /// </remarks>
    public const double MinPaperMm = 50;

    /// <summary>The largest paper a user may ask for, in millimetres — past A0 and any roll a 建築 set uses.</summary>
    public const double MaxPaperMm = 2000;

    private const double DefaultMarginMm = 10;
    private const double DefaultGapMm = 8;
    private const double DefaultPlanWidthFraction = 0.62;
    private const double DefaultMinSlotWidthMm = 40;
    private const double DefaultMinSlotHeightMm = 25;

    public SheetLayoutTemplate(
        double paperWidthMm,
        double paperHeightMm,
        double marginMm = DefaultMarginMm,
        double gapMm = DefaultGapMm,
        double planWidthFraction = DefaultPlanWidthFraction,
        IEnumerable<SheetRegion>? reservedRegions = null,
        double minSlotWidthMm = DefaultMinSlotWidthMm,
        double minSlotHeightMm = DefaultMinSlotHeightMm)
    {
        if (paperWidthMm <= 0 || double.IsNaN(paperWidthMm) || double.IsInfinity(paperWidthMm))
            throw new ArgumentOutOfRangeException(nameof(paperWidthMm), "A paper width must be a positive, finite number.");
        if (paperHeightMm <= 0 || double.IsNaN(paperHeightMm) || double.IsInfinity(paperHeightMm))
            throw new ArgumentOutOfRangeException(nameof(paperHeightMm), "A paper height must be a positive, finite number.");
        if (marginMm < 0 || marginMm * 2 >= paperWidthMm || marginMm * 2 >= paperHeightMm)
            throw new ArgumentOutOfRangeException(nameof(marginMm), "A margin has to leave some paper to lay out on.");
        if (gapMm < 0 || gapMm >= paperWidthMm)
            throw new ArgumentOutOfRangeException(nameof(gapMm), "A gap between viewports cannot be negative or wider than the paper.");
        if (planWidthFraction <= 0 || planWidthFraction >= 1)
            throw new ArgumentOutOfRangeException(nameof(planWidthFraction), "The plan column takes a fraction of the content width, between 0 and 1 exclusive.");
        if (minSlotWidthMm <= 0) throw new ArgumentOutOfRangeException(nameof(minSlotWidthMm));
        if (minSlotHeightMm <= 0) throw new ArgumentOutOfRangeException(nameof(minSlotHeightMm));

        PaperWidthMm = paperWidthMm;
        PaperHeightMm = paperHeightMm;
        MarginMm = marginMm;
        GapMm = gapMm;
        PlanWidthFraction = planWidthFraction;
        MinSlotWidthMm = minSlotWidthMm;
        MinSlotHeightMm = minSlotHeightMm;
        ReservedRegions = new ReadOnlyCollection<SheetRegion>((reservedRegions ?? Array.Empty<SheetRegion>())
            .Where(region => !region.IsEmpty).ToList());
    }

    /// <summary>A1 landscape with the title block strip down the right-hand edge.</summary>
    public static SheetLayoutTemplate Default => new SheetLayoutTemplate(
        A1WidthMm,
        A1HeightMm,
        reservedRegions: new[] { RightEdgeStrip(A1WidthMm, A1HeightMm, DefaultTitleBlockStripMm) });

    public string SchemaVersion => CurrentSchemaVersion;

    public double PaperWidthMm { get; }
    public double PaperHeightMm { get; }

    /// <summary>How much of every edge the content keeps clear of.</summary>
    public double MarginMm { get; }

    /// <summary>The space the automatic layout leaves between two viewports.</summary>
    public double GapMm { get; }

    /// <summary>
    /// How much of the content width the plan column takes when there is something beside it. The
    /// plan is what the reviewer reads; the legends beside it are read once each.
    /// </summary>
    public double PlanWidthFraction { get; }

    /// <summary>
    /// The paper the content must stay off: the title block, and anything else the project keeps
    /// for itself (spec 12.3 Title Block 與自訂圖紙參數).
    /// </summary>
    public IReadOnlyList<SheetRegion> ReservedRegions { get; }

    /// <summary>Below this a viewport is too small to read, and the layout says so instead of shrinking it.</summary>
    public double MinSlotWidthMm { get; }
    public double MinSlotHeightMm { get; }

    /// <summary>The whole sheet. A viewport outside this is off the paper (spec 12.4「超出邊界」).</summary>
    public SheetRegion Paper => new SheetRegion(0, 0, PaperWidthMm, PaperHeightMm);

    /// <summary>The paper inside the margins, before the reserved regions are taken off.</summary>
    public SheetRegion UsableRegion => new SheetRegion(
        MarginMm,
        MarginMm,
        Math.Max(0, PaperWidthMm - (MarginMm * 2)),
        Math.Max(0, PaperHeightMm - (MarginMm * 2)));

    /// <summary>
    /// Where the automatic layout may put content: the usable paper with every reserved edge strip
    /// taken off. A reserved region in the middle of the paper cannot be subtracted from a
    /// rectangle, so it stays out of this and the collision check reports it instead
    /// (<see cref="SheetLayoutIssueKind.TitleBlockReserved"/>).
    /// </summary>
    public SheetRegion ContentRegion
    {
        get
        {
            var region = UsableRegion;
            foreach (var reserved in ReservedRegions) region = region.WithoutEdgeStrip(reserved);
            return region;
        }
    }

    /// <summary>
    /// How wide the column everything other than the plan stacks down is — what the legend has to
    /// fit into when the sheet carries a plan as well (<see cref="SheetLayout.Arrange"/>).
    /// </summary>
    /// <remarks>
    /// Here rather than worked out again by the caller, because <see cref="SheetLayout"/> splits the
    /// content region by this very number: a legend sized against a column of its own invention is
    /// the mismatch <see cref="LegendDrawing"/> exists to prevent (AGENT.md 原則 4). It is the
    /// narrowest the legend's column ever gets — a sheet with no plan on it gives the legend the
    /// whole content region instead — and that is exactly why it is the width to hold a legend to: a
    /// legend that fits this fits the column it is actually given, whichever case the sheet turns
    /// out to be.
    /// </remarks>
    public double SideColumnWidthMm
    {
        get
        {
            var content = ContentRegion;
            if (content.IsEmpty) return 0;

            var gap = Math.Min(GapMm, content.WidthMm);
            return Math.Max(0, (content.WidthMm - gap) * (1 - PlanWidthFraction));
        }
    }

    /// <summary>
    /// The request with the legibility floor applied: a slot asking for less than
    /// <see cref="MinSlotWidthMm"/> × <see cref="MinSlotHeightMm"/> still needs that much, and a
    /// slot asking for nothing at all needs it most of all.
    /// </summary>
    /// <remarks>
    /// The floor is applied once, here, before anything is laid out. That keeps every minimum
    /// positive, which is what stops a slot that declared no size of its own from being handed a
    /// zero-height strip and placed on the sheet as an invisible viewport; and it means a
    /// <see cref="SheetLayoutIssueKind.DoesNotFit"/> message quotes the size that actually failed.
    /// </remarks>
    public SheetSlotRequest Resolve(SheetSlotRequest request)
    {
        if (request is null) throw new ArgumentNullException(nameof(request));

        var width = Math.Max(request.MinWidthMm, MinSlotWidthMm);
        var height = Math.Max(request.MinHeightMm, MinSlotHeightMm);
        return width.Equals(request.MinWidthMm) && height.Equals(request.MinHeightMm)
            ? request
            : new SheetSlotRequest(request.Key, request.Kind, request.Label, width, height, request.IsOptional);
    }

    /// <summary>A strip down the right-hand edge, the shape of an ordinary title block.</summary>
    public static SheetRegion RightEdgeStrip(double paperWidthMm, double paperHeightMm, double stripWidthMm) =>
        new SheetRegion(Math.Max(0, paperWidthMm - stripWidthMm), 0, Math.Min(stripWidthMm, paperWidthMm), paperHeightMm);

    /// <summary>
    /// The same settings on a different sheet size, which is what reading a title block gives. The
    /// reserved regions do not come along: they were measured off the old title block, and on larger
    /// paper the strip that hugged the right edge would float in the middle of the sheet and warn
    /// about a title block that is not there. Follow this with <see cref="WithReserved"/>.
    /// </summary>
    public SheetLayoutTemplate WithPaper(double paperWidthMm, double paperHeightMm) => new SheetLayoutTemplate(
        paperWidthMm, paperHeightMm, MarginMm, GapMm, PlanWidthFraction, null, MinSlotWidthMm, MinSlotHeightMm);

    /// <summary>The same settings keeping different paper clear — the strip the adapter measured.</summary>
    public SheetLayoutTemplate WithReserved(IEnumerable<SheetRegion>? reservedRegions) => new SheetLayoutTemplate(
        PaperWidthMm, PaperHeightMm, MarginMm, GapMm, PlanWidthFraction, reservedRegions, MinSlotWidthMm, MinSlotHeightMm);

    /// <summary>
    /// The same settings on the paper the adapter measured off the project's own title block, with
    /// the reserved regions brought along re-anchored to the edges they were on. This is
    /// <see cref="WithPaper"/> and <see cref="WithReserved"/> done as one step, which is how they
    /// have to be done: <see cref="WithPaper"/> alone drops the reserved regions and lays the
    /// content over the title block.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Where the title block keeps paper for itself is not something the API can measure — a title
    /// block family is lines and labels, with nothing saying「this strip is the text block」— so the
    /// strip stays what the settings say it is (<see cref="DefaultTitleBlockStripMm"/> by default)
    /// and only its position follows the paper. A strip is a physical width on the page: the text in
    /// a title block is the same size on A1 and on A0, so keeping its millimetres and re-hugging the
    /// edge it was on is nearer the truth than scaling it with the sheet.
    /// </para>
    /// <para>
    /// The rule, per axis: a region that spanned the paper still spans it, one that touched the far
    /// edge still touches it, and anything else stays where it was. So the default right-hand strip
    /// stays a 170 mm strip down the right-hand edge of whatever paper was measured, while a region
    /// somebody placed in the middle of an A1 sheet is not moved to somewhere nobody chose.
    /// </para>
    /// </remarks>
    public SheetLayoutTemplate WithMeasuredPaper(double paperWidthMm, double paperHeightMm)
    {
        if (ReservedRegions.Count == 0) return WithPaper(paperWidthMm, paperHeightMm);

        var moved = ReservedRegions.Select(region => Reanchor(region, paperWidthMm, paperHeightMm)).ToList();
        return new SheetLayoutTemplate(
            paperWidthMm, paperHeightMm, MarginMm, GapMm, PlanWidthFraction, moved, MinSlotWidthMm, MinSlotHeightMm);
    }

    /// <summary>
    /// The same settings on the paper a user asked for — the panel's 紙張寬／紙張高 fields and the
    /// <c>paperWidthMm</c>／<c>paperHeightMm</c> tool parameters (C-27). Nothing but
    /// <see cref="WithMeasuredPaper"/> with <see cref="MinPaperMm"/>–<see cref="MaxPaperMm"/>
    /// checked first, and that is the point: a paper size typed into a field has to bring the
    /// reserved regions along the same way a measured one does, or the content lands on the title
    /// block.
    /// </summary>
    /// <remarks>
    /// Separate from <see cref="WithMeasuredPaper"/> because the two are different kinds of number.
    /// A measurement is a fact about the project's own title block and is taken as it comes; a
    /// request is a field somebody typed into, and 5 mm paper is a typing mistake rather than a
    /// layout to attempt. Both adapters check the range themselves so the user is told in Chinese
    /// which field is wrong; this is the one bound they both read, and the backstop for a third
    /// caller that forgets to ask.
    /// </remarks>
    public SheetLayoutTemplate WithChosenPaper(double paperWidthMm, double paperHeightMm)
    {
        Chosen(paperWidthMm, nameof(paperWidthMm));
        Chosen(paperHeightMm, nameof(paperHeightMm));

        return paperWidthMm.Equals(PaperWidthMm) && paperHeightMm.Equals(PaperHeightMm)
            ? this
            : WithMeasuredPaper(paperWidthMm, paperHeightMm);
    }

    private static void Chosen(double paperMm, string parameterName)
    {
        if (double.IsNaN(paperMm) || paperMm < MinPaperMm || paperMm > MaxPaperMm)
            throw new ArgumentOutOfRangeException(
                parameterName,
                $"A paper size a user asks for is between {MinPaperMm} and {MaxPaperMm} mm.");
    }

    private SheetRegion Reanchor(SheetRegion region, double paperWidthMm, double paperHeightMm)
    {
        var (left, width) = ReanchorAxis(region.LeftMm, region.WidthMm, PaperWidthMm, paperWidthMm);
        var (bottom, height) = ReanchorAxis(region.BottomMm, region.HeightMm, PaperHeightMm, paperHeightMm);
        return new SheetRegion(left, bottom, width, height);
    }

    private static (double Start, double Length) ReanchorAxis(
        double start,
        double length,
        double oldPaperMm,
        double newPaperMm)
    {
        var touchesStart = start <= SheetRegion.TouchToleranceMm;
        var touchesEnd = start + length >= oldPaperMm - SheetRegion.TouchToleranceMm;

        if (touchesStart && touchesEnd) return (0, Math.Max(0, newPaperMm));
        if (touchesEnd)
        {
            var kept = Math.Min(length, Math.Max(0, newPaperMm));
            return (Math.Max(0, newPaperMm - kept), kept);
        }

        return (start, length);
    }

    public override string ToString() => string.Format(
        CultureInfo.InvariantCulture,
        "圖紙 {0:0.#} × {1:0.#} mm，留白 {2:0.#} mm，保留區 {3} 處",
        PaperWidthMm,
        PaperHeightMm,
        MarginMm,
        ReservedRegions.Count);
}
