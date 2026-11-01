using System;
using System.Globalization;

namespace BuildingRegulationReview.Application.Documentation;

/// <summary>What one viewport on the sheet shows (spec 12.3).</summary>
public enum SheetSlotKind
{
    /// <summary>The Area Plan or the dedicated review plan — the drawing the sheet is about.</summary>
    ReviewPlan,

    /// <summary>The Drafting View holding the 區劃單線圖. Optional (spec 12.3「選填」).</summary>
    SingleLineDiagram,

    /// <summary>A Legend view: the summary, the Type table, the colour key or the version stamp (spec 12.2).</summary>
    Legend,

    /// <summary>A Schedule placed on the sheet beside the legends (spec 12.3「一個或多個 Legend／Schedule」).</summary>
    Schedule
}

public static class SheetSlotKindText
{
    public static string Label(SheetSlotKind kind) => kind switch
    {
        SheetSlotKind.ReviewPlan => "檢討平面圖",
        SheetSlotKind.SingleLineDiagram => "區劃單線圖",
        SheetSlotKind.Legend => "圖例",
        SheetSlotKind.Schedule => "明細表",
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };
}

/// <summary>
/// Which kinds of slot have their view's scale fitted to the paper they were given, and which are
/// printed at whatever size they come out (<see cref="ViewScaleFit"/>).
/// </summary>
/// <remarks>
/// The single source for that question: the adapter rescales by it and
/// <see cref="SheetLayout.RearrangedToFitMeasured"/> decides by it which way round the slot and its
/// content constrain each other (AGENT.md 原則 4).
/// </remarks>
public static class SheetSlotKinds
{
    /// <summary>
    /// True when the room decides the size — the view's scale is fitted to the slot, so measuring a
    /// viewport that overflowed says the scale was not coarse enough, not that the slot must grow.
    /// False when the size decides the room: a 圖例 is drawn at 1:1, where a millimetre of
    /// <see cref="LegendDrawing"/> is a millimetre of paper, and rescaling it would shrink its
    /// geometry while leaving its text the size it was.
    /// </summary>
    public static bool IsRescaled(SheetSlotKind kind) => kind switch
    {
        SheetSlotKind.ReviewPlan => true,
        SheetSlotKind.SingleLineDiagram => true,
        SheetSlotKind.Legend => false,
        SheetSlotKind.Schedule => false,
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };
}

/// <summary>Who decided where a viewport sits.</summary>
public enum SheetSlotPlacement
{
    /// <summary>The template worked it out.</summary>
    Automatic,

    /// <summary>
    /// The user moved it in Revit and the position was read back. An update keeps it
    /// (spec 12.3「若人工移動過 Viewport，更新時應保留位置，除非選擇「重新排版」」).
    /// </summary>
    Manual
}

/// <summary>
/// One viewport the sheet should hold, before anywhere has been found for it: what it is, how small
/// it may be drawn and whether the sheet still makes sense without it.
/// </summary>
/// <remarks>
/// The minimum size is what the content needs, measured by whoever builds the content — a legend
/// knows how many rows it has (<c>ReviewLegendModel.EstimateSizeMm</c>), a plan knows its extent and
/// its scale. The layout does not guess it, and when the paper cannot give a slot its minimum it
/// says so rather than drawing something nobody can read (spec 12.4「顯示可操作的錯誤」).
/// </remarks>
public sealed class SheetSlotRequest
{
    public SheetSlotRequest(
        string key,
        SheetSlotKind kind,
        string? label = null,
        double minWidthMm = 0,
        double minHeightMm = 0,
        bool isOptional = false)
    {
        if (string.IsNullOrWhiteSpace(key)) throw new ArgumentException("A slot needs a key.", nameof(key));

        // Refused here rather than by ViewportPlacementSignature.Format, which is reached inside the
        // assembly transaction: a key that cannot be recorded would lay out and preview perfectly and
        // then roll the whole run back, with Format's developer message shown to the user as the
        // reason. The key is made long before any of that, so this is where it can be rejected.
        if (key.IndexOf(ViewportPlacementSignature.Separator) >= 0)
            throw new ArgumentException(
                $"A slot key cannot contain '{ViewportPlacementSignature.Separator}', which divides the fields of a placement record.",
                nameof(key));

        if (!Enum.IsDefined(typeof(SheetSlotKind), kind)) throw new ArgumentOutOfRangeException(nameof(kind));
        if (minWidthMm < 0 || double.IsNaN(minWidthMm) || double.IsInfinity(minWidthMm))
            throw new ArgumentOutOfRangeException(nameof(minWidthMm), "A minimum width cannot be negative.");
        if (minHeightMm < 0 || double.IsNaN(minHeightMm) || double.IsInfinity(minHeightMm))
            throw new ArgumentOutOfRangeException(nameof(minHeightMm), "A minimum height cannot be negative.");

        Key = key.Trim();
        Kind = kind;
        Label = string.IsNullOrWhiteSpace(label) ? SheetSlotKindText.Label(kind) : label!.Trim();
        MinWidthMm = minWidthMm;
        MinHeightMm = minHeightMm;
        IsOptional = isOptional;
    }

    /// <summary>
    /// What identifies this slot across runs, so the next run updates the viewport the last one
    /// placed instead of adding a second (spec 13.2). It is the slot's identity, not the view's:
    /// the view is found by UniqueId, the position by this key.
    /// </summary>
    public string Key { get; }

    public SheetSlotKind Kind { get; }

    /// <summary>What the layout preview calls it.</summary>
    public string Label { get; }

    public double MinWidthMm { get; }
    public double MinHeightMm { get; }

    /// <summary>The sheet is still worth issuing without it, so dropping it is a remedy worth offering.</summary>
    public bool IsOptional { get; }

    /// <summary>
    /// The same request asking for at least this much room — what a slot needs once the viewport
    /// Revit built has been measured and came out bigger than the content estimated
    /// (<see cref="SheetLayout.RearrangedToFitMeasured"/>, 驗證清單 C-29).
    /// </summary>
    /// <remarks>
    /// Raises, never lowers: measuring a viewport that came out smaller than its content asked for
    /// says the drawing is small, not that the slot may be. Lowering it would let a second pass talk
    /// the sheet into a layout the first pass had already reported as too tight.
    /// </remarks>
    public SheetSlotRequest AtLeast(double minWidthMm, double minHeightMm)
    {
        var width = Math.Max(MinWidthMm, Finite(minWidthMm, nameof(minWidthMm)));
        var height = Math.Max(MinHeightMm, Finite(minHeightMm, nameof(minHeightMm)));

        return width <= MinWidthMm && height <= MinHeightMm
            ? this
            : new SheetSlotRequest(Key, Kind, Label, width, height, IsOptional);
    }

    private static double Finite(double value, string name) =>
        value < 0 || double.IsNaN(value) || double.IsInfinity(value)
            ? throw new ArgumentOutOfRangeException(name, "A minimum size must be a non-negative, finite number.")
            : value;

    public override string ToString() => string.Format(
        CultureInfo.InvariantCulture,
        "{0}（{1}，至少 {2:0.#} × {3:0.#} mm）",
        Label,
        Key,
        MinWidthMm,
        MinHeightMm);
}

/// <summary>One viewport with somewhere to go: the request, and the paper it was given.</summary>
public sealed class ViewportSlot
{
    public ViewportSlot(SheetSlotRequest request, SheetRegion region, SheetSlotPlacement placement = SheetSlotPlacement.Automatic)
    {
        if (request is null) throw new ArgumentNullException(nameof(request));
        if (!Enum.IsDefined(typeof(SheetSlotPlacement), placement)) throw new ArgumentOutOfRangeException(nameof(placement));

        Request = request;
        Region = region;
        Placement = placement;
    }

    public SheetSlotRequest Request { get; }
    public string Key => Request.Key;
    public SheetSlotKind Kind => Request.Kind;
    public string Label => Request.Label;
    public bool IsOptional => Request.IsOptional;

    /// <summary>Where it sits on the paper, in millimetres from the sheet origin.</summary>
    public SheetRegion Region { get; }

    public SheetSlotPlacement Placement { get; }

    /// <summary>The point Revit places a viewport at: a viewport is positioned by its centre.</summary>
    public double CenterXMm => Region.CenterXMm;
    public double CenterYMm => Region.CenterYMm;

    /// <summary>
    /// True when the paper could not give the content the size it asked for. The slot still has a
    /// region — the preview has to show where it would go — but the layout reports it
    /// (<see cref="SheetLayoutIssueKind.DoesNotFit"/>).
    /// </summary>
    public bool IsBelowMinimum =>
        Region.WidthMm < Request.MinWidthMm - SheetRegion.TouchToleranceMm ||
        Region.HeightMm < Request.MinHeightMm - SheetRegion.TouchToleranceMm;

    /// <summary>The same slot somewhere else, which is what moving one in the preview produces.</summary>
    public ViewportSlot MovedTo(double centerXMm, double centerYMm, SheetSlotPlacement placement = SheetSlotPlacement.Manual) =>
        new ViewportSlot(Request, Region.CenteredAt(centerXMm, centerYMm), placement);

    public override string ToString() => string.Format(
        CultureInfo.InvariantCulture,
        "{0}：{1}{2}",
        Label,
        Region.Describe(),
        Placement == SheetSlotPlacement.Manual ? "（人工位置）" : string.Empty);
}
