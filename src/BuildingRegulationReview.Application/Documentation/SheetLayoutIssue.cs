using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;

namespace BuildingRegulationReview.Application.Documentation;

/// <summary>
/// The four things spec 12.4 wants an operable error for — 視圖不可放置、已在其他圖紙、超出邊界、
/// 互相重疊 — plus the two the layout itself can hit before any of those: content that will not fit,
/// and a sheet with nowhere to put content at all.
/// </summary>
public enum SheetLayoutIssueKind
{
    /// <summary>Two viewports cover the same paper (spec 12.4「互相重疊」).</summary>
    Overlap,

    /// <summary>A viewport is not wholly on the sheet (spec 12.4「超出邊界」).</summary>
    OutsidePaper,

    /// <summary>A viewport covers paper the title block keeps for itself (spec 12.3).</summary>
    TitleBlockReserved,

    /// <summary>The paper cannot give the content the size it needs to be readable.</summary>
    DoesNotFit,

    /// <summary>Margins and reserved regions leave no paper to lay anything out on.</summary>
    NoContentRegion,

    /// <summary>
    /// Revit refuses to put this view on a sheet — a view template, a non-placeable view kind
    /// (spec 12.4「視圖不可放置」). Only the adapter can know this, so it is reported, not derived.
    /// </summary>
    ViewNotPlaceable,

    /// <summary>
    /// The view is already on another sheet; Revit allows a view on one sheet only
    /// (spec 12.4「已在其他圖紙」). Reported by the adapter.
    /// </summary>
    ViewAlreadyPlaced
}

/// <summary>Whether the sheet can still be built.</summary>
public enum SheetLayoutIssueSeverity
{
    /// <summary>The sheet is not built until this is dealt with.</summary>
    Blocking,

    /// <summary>Worth saying, but the user may well have meant it.</summary>
    Warning
}

/// <summary>
/// One thing wrong with a layout, said the way spec 14 asks: what it is, which viewports it is
/// about, what a reader should understand, and what they can do about it.
/// </summary>
public sealed class SheetLayoutIssue
{
    public SheetLayoutIssue(
        SheetLayoutIssueKind kind,
        SheetLayoutIssueSeverity severity,
        IEnumerable<string>? slotKeys,
        string message,
        string remedy)
    {
        if (!Enum.IsDefined(typeof(SheetLayoutIssueKind), kind)) throw new ArgumentOutOfRangeException(nameof(kind));
        if (!Enum.IsDefined(typeof(SheetLayoutIssueSeverity), severity)) throw new ArgumentOutOfRangeException(nameof(severity));
        if (string.IsNullOrWhiteSpace(message)) throw new ArgumentException("An issue has to say what is wrong.", nameof(message));
        if (string.IsNullOrWhiteSpace(remedy)) throw new ArgumentException("An operable error has to say what to do about it.", nameof(remedy));

        Kind = kind;
        Severity = severity;
        SlotKeys = new ReadOnlyCollection<string>((slotKeys ?? Array.Empty<string>())
            .Where(key => !string.IsNullOrWhiteSpace(key)).Select(key => key.Trim())
            .Distinct(StringComparer.Ordinal).ToList());
        Message = message.Trim();
        Remedy = remedy.Trim();
    }

    public SheetLayoutIssueKind Kind { get; }
    public SheetLayoutIssueSeverity Severity { get; }

    /// <summary>The slots involved, in layout order; two of them for an overlap, one for the rest.</summary>
    public IReadOnlyList<string> SlotKeys { get; }

    /// <summary>What went wrong, in the words of the sheet rather than of the code.</summary>
    public string Message { get; }

    /// <summary>處理建議 (spec 14): what the user can do next.</summary>
    public string Remedy { get; }

    public bool IsBlocking => Severity == SheetLayoutIssueSeverity.Blocking;

    public string Text => Message + " " + Remedy;

    public override string ToString() => Text;

    internal static SheetLayoutIssue Overlap(ViewportSlot first, ViewportSlot second)
    {
        var shared = first.Region.Intersection(second.Region);
        return new SheetLayoutIssue(
            SheetLayoutIssueKind.Overlap,
            SheetLayoutIssueSeverity.Blocking,
            new[] { first.Key, second.Key },
            string.Format(
                CultureInfo.InvariantCulture,
                "「{0}」與「{1}」互相重疊（重疊範圍 {2}）。",
                first.Label,
                second.Label,
                shared.Describe()),
            "請在排版預覽中移動其中一個視埠，或選「重新排版」讓工具重新安排位置。");
    }

    /// <summary>
    /// One of this run's viewports covers a viewport somebody else put on the same sheet
    /// (spec 12.4「互相重疊」). Only <see cref="SheetAssemblyPlan"/> can see this: the layout knows
    /// its own slots and nothing about what is already on the paper.
    /// </summary>
    internal static SheetLayoutIssue ForeignViewportOverlap(ViewportSlot slot, string viewName, SheetRegion shared) => new SheetLayoutIssue(
        SheetLayoutIssueKind.Overlap,
        // A warning, where the tool's own overlap blocks: this viewport is not the tool's to move
        // or delete (spec 12.3「既有 Sheet 預設更新受管理內容」), so blocking would leave the only
        // way forward running through somebody else's drawing — and 「重新排版」 would not clear it
        // either, because the automatic layout never sees it. What the user can do is in the remedy.
        SheetLayoutIssueSeverity.Warning,
        new[] { slot.Key },
        string.Format(
            CultureInfo.InvariantCulture,
            "「{0}」與圖紙上既有的視埠「{1}」重疊（重疊範圍 {2}）；那個視埠不是本工具放的，不會被移動或刪除。",
            slot.Label,
            viewName,
            shared.Describe()),
        "請在排版預覽中移動本工具的視埠，或自行在 Revit 中處理圖紙上既有的那個視埠。");

    internal static SheetLayoutIssue OutsidePaper(ViewportSlot slot, SheetLayoutTemplate template) => new SheetLayoutIssue(
        SheetLayoutIssueKind.OutsidePaper,
        SheetLayoutIssueSeverity.Blocking,
        new[] { slot.Key },
        string.Format(
            CultureInfo.InvariantCulture,
            "「{0}」超出圖紙邊界（{1}；圖紙 {2:0.#} × {3:0.#} mm）。",
            slot.Label,
            slot.Region.Describe(),
            template.PaperWidthMm,
            template.PaperHeightMm),
        "請在排版預覽中把它移回圖紙範圍內，或選「重新排版」讓工具重新安排位置。");

    internal static SheetLayoutIssue TitleBlockReserved(ViewportSlot slot, SheetRegion reserved) => new SheetLayoutIssue(
        SheetLayoutIssueKind.TitleBlockReserved,
        // A warning, not a block: Revit places a viewport over a title block without complaining,
        // and a title block with a blank panel kept for exactly this is common. What is not allowed
        // is doing it silently.
        SheetLayoutIssueSeverity.Warning,
        new[] { slot.Key },
        string.Format(
            CultureInfo.InvariantCulture,
            "「{0}」壓到圖框保留區（保留區 {1}）。",
            slot.Label,
            reserved.Describe()),
        "若圖框該處本來就是空白可以不處理；否則請移動視埠，或選「重新排版」。");

    internal static SheetLayoutIssue DoesNotFit(ViewportSlot slot, IEnumerable<ViewportSlot> optional) => new SheetLayoutIssue(
        SheetLayoutIssueKind.DoesNotFit,
        SheetLayoutIssueSeverity.Blocking,
        new[] { slot.Key },
        string.Format(
            CultureInfo.InvariantCulture,
            "「{0}」只分到 {1:0.#} × {2:0.#} mm，內容需要 {3:0.#} × {4:0.#} mm。",
            slot.Label,
            slot.Region.WidthMm,
            slot.Region.HeightMm,
            slot.Request.MinWidthMm,
            slot.Request.MinHeightMm),
        Shed(slot, optional));

    internal static SheetLayoutIssue NoContentRegion(SheetLayoutTemplate template) => new SheetLayoutIssue(
        SheetLayoutIssueKind.NoContentRegion,
        SheetLayoutIssueSeverity.Blocking,
        null,
        string.Format(
            CultureInfo.InvariantCulture,
            "圖紙 {0:0.#} × {1:0.#} mm 扣掉 {2:0.#} mm 留白與圖框保留區之後，沒有可以排版的空間。",
            template.PaperWidthMm,
            template.PaperHeightMm,
            template.MarginMm),
        "請改用更大的圖紙、縮小邊界留白，或確認圖框保留區的範圍是否正確。");

    /// <summary>
    /// What to drop to make room. An optional slot is named because that is the cheapest thing the
    /// user can give up (spec 12.3「選填」); with nothing optional on the sheet the only answers left
    /// are more paper or less content.
    /// </summary>
    private static string Shed(ViewportSlot slot, IEnumerable<ViewportSlot> optional)
    {
        var droppable = optional
            .Where(candidate => !string.Equals(candidate.Key, slot.Key, StringComparison.Ordinal))
            .Select(candidate => "「" + candidate.Label + "」")
            .ToList();

        return droppable.Count == 0
            ? "請改用更大的圖紙，或減少要放上這張圖紙的圖例與明細表。"
            : "可以不放選填的" + string.Join("、", droppable) + "來騰出空間，或改用更大的圖紙。";
    }
}
