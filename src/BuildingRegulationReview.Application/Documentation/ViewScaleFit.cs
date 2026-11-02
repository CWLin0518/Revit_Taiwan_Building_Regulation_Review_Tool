using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using BuildingRegulationReview.Application.WriteBack;

namespace BuildingRegulationReview.Application.Documentation;

/// <summary>
/// Which 視圖比例 a drawing has to be at for its content to fit the paper the layout gave it
/// (spec 12.3「建立前顯示視埠位置預覽與碰撞檢查」).
/// </summary>
/// <remarks>
/// <para>
/// A viewport's size on the sheet is not something Revit lets anybody set: it is the view's own
/// extent divided by the view's scale. So reserving a slot and placing a viewport at its centre
/// decides where the drawing sits and nothing about how big it comes out — which is how a layout
/// comes to report「沒有重疊或超出邊界的問題」about a sheet whose three viewports cover each other
/// (驗證清單 C-26). The scale is the one handle there is, and this is what a draughtsman reaches for
/// in the same situation: pick the largest standard scale whose drawing still fits the space.
/// </para>
/// <para>
/// Only the plan and the 區劃單線圖 are fitted this way. The 圖例 is drawn at 1:1 on purpose, a
/// millimetre of <see cref="LegendDrawing"/> being a millimetre of paper, and rescaling it would
/// shrink its geometry while leaving its text the size it was (<c>RevitLegendWriter</c>).
/// </para>
/// <para>
/// Nothing here opens a document: the adapter measures the view and hands over two sizes, so the
/// choice of scale — including the one case where no scale is small enough — is assertable with no
/// Revit running.
/// </para>
/// </remarks>
public sealed class ViewScaleFit
{
    /// <summary>What a 需人工處理 line about a view's scale is about.</summary>
    public const string Subject = "視圖比例";

    /// <summary>
    /// The scales a fitted view is allowed to land on. Revit accepts any positive integer, but a
    /// drawing issued at 1:187 is not a drawing anybody checks against a scale rule, so the fit
    /// lands on the denominators a 建築 drawing set actually uses.
    /// </summary>
    /// <remarks>
    /// Ascending, and every value positive: <see cref="Of"/> takes the first rung at or past what
    /// the content needs, so the order is the rule rather than an accident of how it was typed.
    /// </remarks>
    public static IReadOnlyList<int> Ladder { get; } = new ReadOnlyCollection<int>(new[]
    {
        1, 2, 5, 10, 20, 25, 30, 40, 50, 60, 75,
        100, 125, 150, 200, 250, 300, 400, 500, 600, 750,
        1000, 1250, 1500, 2000, 2500, 3000, 4000, 5000, 10000
    });

    private ViewScaleFit(
        int currentScale,
        int scale,
        double exactScale,
        double contentWidthMm,
        double contentHeightMm,
        SheetRegion slot)
    {
        CurrentScale = currentScale;
        Scale = scale;
        ExactScale = exactScale;
        ContentWidthMm = contentWidthMm;
        ContentHeightMm = contentHeightMm;
        Slot = slot;
    }

    /// <summary>The scale the view is at now, as 1:<see cref="CurrentScale"/>.</summary>
    public int CurrentScale { get; }

    /// <summary>The scale the view should be at, as 1:<see cref="Scale"/>; a rung of <see cref="Ladder"/>.</summary>
    public int Scale { get; }

    /// <summary>
    /// The scale at which the content would exactly fill the slot in its tighter direction. Not a
    /// rung and not what gets written: it is what <see cref="Scale"/> is rounded up from, and what
    /// says how far past the paper the content is when even the coarsest rung will not do.
    /// </summary>
    public double ExactScale { get; }

    /// <summary>How wide the content is when printed at 1:1, in millimetres.</summary>
    public double ContentWidthMm { get; }

    /// <summary>How tall the content is when printed at 1:1, in millimetres.</summary>
    public double ContentHeightMm { get; }

    /// <summary>The paper the layout gave this viewport.</summary>
    public SheetRegion Slot { get; }

    /// <summary>True when the view has to be rescaled; false when it is already at the right scale.</summary>
    public bool IsChange => Scale != CurrentScale;

    public double PredictedWidthMm => ContentWidthMm / Scale;
    public double PredictedHeightMm => ContentHeightMm / Scale;

    /// <summary>
    /// Whether the content fits the slot at <see cref="Scale"/>. False only when the content needs a
    /// coarser scale than the last rung of <see cref="Ladder"/>, which is a drawing nobody would
    /// issue rather than a layout problem — so it is said out loud (<see cref="TooLargeFor"/>)
    /// instead of being rounded away.
    /// </summary>
    public bool Fits =>
        PredictedWidthMm <= Slot.WidthMm + SheetRegion.TouchToleranceMm &&
        PredictedHeightMm <= Slot.HeightMm + SheetRegion.TouchToleranceMm;

    /// <summary>
    /// The scale to put the view at so its content fits <paramref name="slot"/>, or null when there
    /// is nothing to decide: no paper to fit into, no content to fit, or a scale Revit would not
    /// report. Null means「leave the view alone」, not「something went wrong」— an empty slot has
    /// already been reported by the layout itself, and a view with no extent has nothing to shrink.
    /// </summary>
    /// <param name="currentScale">The view's <c>Scale</c>, as 1:<paramref name="currentScale"/>.</param>
    /// <param name="printedWidthMm">
    /// How wide the view's own extent comes out on paper <em>at</em> <paramref name="currentScale"/>,
    /// which is what the adapter can measure. The content's 1:1 size is derived from it, so the
    /// answer does not depend on the scale the view happens to be at when it is asked.
    /// </param>
    /// <param name="printedHeightMm">The same, measured up the sheet.</param>
    public static ViewScaleFit? Of(int currentScale, double printedWidthMm, double printedHeightMm, SheetRegion slot)
    {
        if (currentScale < 1) return null;
        if (slot.IsEmpty) return null;
        if (!IsPositive(printedWidthMm) || !IsPositive(printedHeightMm)) return null;

        var contentWidthMm = printedWidthMm * currentScale;
        var contentHeightMm = printedHeightMm * currentScale;

        // The tighter of the two directions decides: a drawing is fitted to the space it has, and
        // the space it has is whichever edge runs out first.
        var exact = Math.Max(contentWidthMm / slot.WidthMm, contentHeightMm / slot.HeightMm);
        if (!IsPositive(exact)) return null;

        return new ViewScaleFit(currentScale, Rung(exact), exact, contentWidthMm, contentHeightMm, slot);
    }

    /// <summary>
    /// The first rung at or past <paramref name="exact"/> — the finest standard scale whose drawing
    /// still fits — and the last rung when the content needs more than the ladder offers.
    /// </summary>
    /// <remarks>
    /// Rounding up rather than to the nearest rung is what makes the fit stable across runs: the
    /// answer is a function of the content's 1:1 size and the slot, neither of which the rescaling
    /// changes, so a second run on an unchanged sheet picks the same rung and rewrites nothing
    /// (AGENT.md §3「重跑時覆蓋不累積」).
    /// </remarks>
    private static int Rung(double exact)
    {
        foreach (var rung in Ladder)
            if (rung >= exact) return rung;

        return Ladder[Ladder.Count - 1];
    }

    /// <summary>What the report says when a view was rescaled to fit its slot.</summary>
    /// <remarks>
    /// A note rather than a 需人工處理 item: the tool did the thing, and it worked. It is said at all
    /// because <c>Scale</c> belongs to the view and not to this sheet — the same view on another
    /// sheet, or open in another window, is now at this scale too, which is a consequence the user
    /// has to be able to see without going looking for it.
    /// </remarks>
    public string NoteFor(string? viewName) => string.Format(
        CultureInfo.InvariantCulture,
        "視圖「{0}」的比例由 1:{1} 改為 1:{2}，內容才放得進排版給它的 {3:0.#} × {4:0.#} mm（印出來約 {5:0.#} × {6:0.#} mm）。" +
        "比例是視圖本身的屬性，其他用到同一個視圖的圖紙也會跟著改變。",
        Name(viewName),
        CurrentScale,
        Scale,
        Slot.WidthMm,
        Slot.HeightMm,
        PredictedWidthMm,
        PredictedHeightMm);

    /// <summary>
    /// The same change as one line of the ledger: what <see cref="SheetAssemblyResultItem"/> is given
    /// so a rescale is counted among the run's changes and not only explained in the notes
    /// (驗證清單 C-30 的 (a)).
    /// </summary>
    /// <remarks>
    /// Short on purpose, and a noun phrase, because the item puts 已更新 in front of it. Why it was
    /// done and what else it affects stay in <see cref="NoteFor"/>: the ledger says what changed, the
    /// notes say what it means.
    /// </remarks>
    public string StepFor(string? viewName) => string.Format(
        CultureInfo.InvariantCulture,
        "視圖「{0}」的比例（1:{1} → 1:{2}）",
        Name(viewName),
        CurrentScale,
        Scale);

    /// <summary>
    /// What the report says when Revit would not take the scale — a view template holding it, most
    /// often (<c>RevitLegendWriter.SetOneToOne</c> says the same thing about the legend).
    /// </summary>
    public ManualAction LockedFor(string? viewName, int reportedScale) => new ManualAction(
        Subject,
        string.Format(
            CultureInfo.InvariantCulture,
            "視圖「{0}」的比例改不動（通常是套用的視圖樣板鎖住了比例），現在仍是 1:{1}，而排版給它的 {2:0.#} × {3:0.#} mm 需要 1:{4}",
            Name(viewName),
            reportedScale,
            Slot.WidthMm,
            Slot.HeightMm,
            Scale),
        string.Format(
            CultureInfo.InvariantCulture,
            "請把這個視圖的比例改成 1:{0}，或改用不鎖住比例的視圖樣板，再重新產生圖說",
            Scale));

    /// <summary>
    /// What the report says when no scale on the ladder is coarse enough. The content itself is the
    /// problem then, not the arrangement, so the remedy is about the drawing and the paper rather
    /// than about moving a box.
    /// </summary>
    public ManualAction TooLargeFor(string? viewName) => new ManualAction(
        Subject,
        string.Format(
            CultureInfo.InvariantCulture,
            "視圖「{0}」的內容印出來是 {1:0.#} × {2:0.#} mm（1:1），即使用本工具最小的比例 1:{3} 也放不進排版給它的 {4:0.#} × {5:0.#} mm，需要約 1:{6:0}",
            Name(viewName),
            ContentWidthMm,
            ContentHeightMm,
            Scale,
            Slot.WidthMm,
            Slot.HeightMm,
            Math.Ceiling(ExactScale)),
        "請改用更大的圖紙、縮小這個視圖的裁剪範圍，或不要把這個視圖放上圖說，再重新產生圖說");

    public override string ToString() => string.Format(
        CultureInfo.InvariantCulture,
        "1:{0} → 1:{1}（內容 {2:0.#} × {3:0.#} mm，版面 {4}）",
        CurrentScale,
        Scale,
        ContentWidthMm,
        ContentHeightMm,
        Slot.Describe());

    private static string Name(string? viewName) => string.IsNullOrWhiteSpace(viewName) ? "（未命名）" : viewName!.Trim();

    private static bool IsPositive(double value) =>
        !double.IsNaN(value) && !double.IsInfinity(value) && value > 0;
}
