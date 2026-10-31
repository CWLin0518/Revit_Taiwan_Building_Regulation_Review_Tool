using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using BuildingRegulationReview.Domain.Regions;
using BuildingRegulationReview.Domain.Reviews;

namespace BuildingRegulationReview.Application.Documentation;

/// <summary>The four things the legend has to say (spec 12.2), in the order it says them.</summary>
public enum LegendBlockKind
{
    /// <summary>區劃面積檢討摘要 — the <see cref="ReviewSummaryRow"/> lines of spec 12.1.</summary>
    ZoneAreaSummary,

    /// <summary>牆／樓板／柱／梁 Type 與防火時效對照.</summary>
    FireResistanceByType,

    /// <summary>圖面顏色與狀態說明 — what the colours on the plan mean.</summary>
    ColorKey,

    /// <summary>法規版本、檢討時間及執行狀態 (spec 12.4「圖紙標示的規則版本與 ReviewRun 完全一致」).</summary>
    RunStamp
}

public static class LegendBlockKindText
{
    public static string Title(LegendBlockKind kind) => kind switch
    {
        LegendBlockKind.ZoneAreaSummary => "防火區劃面積檢討摘要",
        LegendBlockKind.FireResistanceByType => "構件類型與防火時效對照",
        LegendBlockKind.ColorKey => "圖面顏色與狀態說明",
        LegendBlockKind.RunStamp => "檢討依據與執行紀錄",
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };

    /// <summary>
    /// What a block with no rows prints. A legend never drops a block silently: a sheet that simply
    /// does not mention 構件防火時效 reads as a sheet where it was fine.
    /// </summary>
    public static string EmptyText(LegendBlockKind kind) => kind switch
    {
        LegendBlockKind.ZoneAreaSummary => "本工作包沒有區劃面積檢討結果。",
        LegendBlockKind.FireResistanceByType => "本工作包沒有構件防火時效檢討結果。",
        LegendBlockKind.ColorKey => "本圖沒有以顏色標示的項目。",
        LegendBlockKind.RunStamp => "沒有檢討紀錄。",
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };
}

/// <summary>
/// One line of a legend block: what it is, what it says, and — where the plan draws it in colour —
/// the swatch that ties the line to the drawing.
/// </summary>
public sealed class LegendRow
{
    public LegendRow(
        string label,
        string? value = null,
        ZoneColor? color = null,
        ReviewStatus? status = null,
        Guid? resultId = null)
    {
        if (string.IsNullOrWhiteSpace(label)) throw new ArgumentException("A legend row needs a label.", nameof(label));
        if (status is not null && !Enum.IsDefined(typeof(ReviewStatus), status.Value))
            throw new ArgumentOutOfRangeException(nameof(status));
        if (resultId is not null && resultId.Value == Guid.Empty)
            throw new ArgumentException("A result ID cannot be empty; leave it out when the row has no result.", nameof(resultId));

        Label = label.Trim();
        Value = value?.Trim() ?? string.Empty;
        Color = color;
        Status = status;
        ResultId = resultId;
    }

    /// <summary>The left-hand column: a 區劃 name, a Type name, a colour's meaning, a field name.</summary>
    public string Label { get; }

    /// <summary>The right-hand column; empty when the label is the whole of the line.</summary>
    public string Value { get; }

    /// <summary>The colour the plan draws this with, when it draws it in colour.</summary>
    public ZoneColor? Color { get; }

    /// <summary>The state this line reports, for a row the reviewer can trace to a result.</summary>
    public ReviewStatus? Status { get; }

    public Guid? ResultId { get; }

    public string Text => Value.Length == 0 ? Label : Label + "：" + Value;

    public override string ToString() => Text;

    /// <summary>The 區劃面積檢討摘要 line of spec 12.1, printed as one legend row.</summary>
    public static LegendRow FromSummary(ReviewSummaryRow row)
    {
        if (row is null) throw new ArgumentNullException(nameof(row));

        var verdict = row.Reason.Length == 0 ? row.StatusLabel : row.StatusLabel + "：" + row.Reason;
        return new LegendRow(
            row.Subject,
            string.Format(CultureInfo.InvariantCulture, "{0} — {1}（{2}）", row.ComparisonText, verdict, row.LegalReference),
            status: row.Status,
            resultId: row.ResultId);
    }
}

/// <summary>One of the four parts of the legend (spec 12.2), with the lines it prints.</summary>
public sealed class LegendBlock
{
    public LegendBlock(LegendBlockKind kind, IEnumerable<LegendRow>? rows = null, string? title = null)
    {
        if (!Enum.IsDefined(typeof(LegendBlockKind), kind)) throw new ArgumentOutOfRangeException(nameof(kind));

        Kind = kind;
        Title = string.IsNullOrWhiteSpace(title) ? LegendBlockKindText.Title(kind) : title!.Trim();
        Rows = new ReadOnlyCollection<LegendRow>((rows ?? Array.Empty<LegendRow>())
            .Where(row => row is not null).ToList());
    }

    public LegendBlockKind Kind { get; }
    public string Title { get; }
    public IReadOnlyList<LegendRow> Rows { get; }

    public bool IsEmpty => Rows.Count == 0;

    /// <summary>What the block prints when it has no rows — said out loud, never left blank.</summary>
    public string EmptyText => LegendBlockKindText.EmptyText(Kind);

    /// <summary>True when any row carries a swatch, so the block needs a colour column.</summary>
    public bool HasSwatches => Rows.Any(row => row.Color.HasValue);

    /// <summary>The lines as printed: the empty notice stands in for the rows when there are none.</summary>
    public IEnumerable<string> Lines => IsEmpty ? new[] { EmptyText } : Rows.Select(row => row.Text);

    public override string ToString() => string.Format(
        CultureInfo.InvariantCulture,
        "{0}（{1} 列）",
        Title,
        Rows.Count);
}

/// <summary>
/// The whole legend of one sheet (spec 12.2), and how much paper it needs
/// (<see cref="SlotRequest"/>) so the layout can be arranged before anything is drawn.
/// </summary>
/// <remarks>
/// <para>
/// All four blocks are always present. A legend that printed only the blocks with something in them
/// would leave a reader to guess whether 構件防火時效 was fine or was never looked at — the one thing
/// spec 18 item 5 says a drawing must never do.
/// </para>
/// <para>
/// The size estimate is deliberately crude and deliberately here: crude because the real width of a
/// text note is only known once Revit has laid the glyphs out, and here because the layout has to be
/// previewed and checked for collisions before a single view is created (spec 12.3). The adapter
/// measures the legend it actually drew and reports the difference, the way P4-T04 asks.
/// </para>
/// </remarks>
public sealed class ReviewLegendModel
{
    /// <summary>
    /// How wide one full-width character is, as a multiple of the text height. A 全形 Chinese glyph
    /// is very nearly square, which is what makes this estimate usable at all.
    /// </summary>
    private const double FullWidthFactor = 1.0;

    /// <summary>A half-width character — digits, Latin letters, the ASCII punctuation in a UniqueId.</summary>
    private const double HalfWidthFactor = 0.55;

    private const double LineHeightFactor = 1.6;
    private const double PaddingFactor = 1.2;
    private const double BlockGapFactor = 1.6;

    /// <summary>The colour swatch's side, as a multiple of the text height.</summary>
    private const double SwatchFactor = 2.2;

    /// <summary>The first 全形 code point: everything at or above this is counted full width.</summary>
    private const char FullWidthStart = '⺀';

    public ReviewLegendModel(IEnumerable<LegendBlock>? blocks)
    {
        var given = (blocks ?? Array.Empty<LegendBlock>()).Where(block => block is not null).ToList();
        if (given.Select(block => block.Kind).Distinct().Count() != given.Count)
            throw new ArgumentException("A legend holds one block of each kind.", nameof(blocks));

        var ordered = Enum.GetValues(typeof(LegendBlockKind)).Cast<LegendBlockKind>()
            .Select(kind => given.FirstOrDefault(block => block.Kind == kind) ?? new LegendBlock(kind))
            .ToList();

        Blocks = new ReadOnlyCollection<LegendBlock>(ordered);
    }

    /// <summary>The four blocks, always all four, in the order spec 12.2 lists them.</summary>
    public IReadOnlyList<LegendBlock> Blocks { get; }

    public LegendBlock Block(LegendBlockKind kind) => Blocks.First(block => block.Kind == kind);

    /// <summary>True when every block is empty — a legend for a package that was never reviewed.</summary>
    public bool IsEmpty => Blocks.All(block => block.IsEmpty);

    public int RowCount => Blocks.Sum(block => block.Rows.Count);

    /// <summary>
    /// How much paper the legend needs at the given text height, as a slot the layout can arrange.
    /// </summary>
    /// <param name="key">The slot's stable key, so a later run updates this legend's viewport.</param>
    /// <param name="textHeightMm">The printed text height — <c>DocumentationSettings.TextHeightMm</c>.</param>
    /// <param name="isOptional">Whether the sheet is still worth issuing without it.</param>
    public SheetSlotRequest SlotRequest(string key, double textHeightMm, bool isOptional = false)
    {
        var drawing = Draw(textHeightMm);
        return new SheetSlotRequest(key, SheetSlotKind.Legend, LegendLabel, drawing.WidthMm, drawing.HeightMm, isOptional);
    }

    /// <summary>
    /// The legend laid out on paper, line by line, at the given text height — both the size
    /// <see cref="SlotRequest"/> reserves and the geometry the adapter draws
    /// (<see cref="LegendDrawing"/>).
    /// </summary>
    /// <param name="textHeightMm">The printed text height — <c>DocumentationSettings.TextHeightMm</c>.</param>
    /// <remarks>
    /// A line here is one <em>printed</em> line, so a row whose text carries an embedded newline
    /// becomes as many lines as it prints. That is the unit <see cref="LegendContent"/> compares
    /// (ARCHITECTURE §6.2.2), and it is also the unit the paper has to be reserved in: a manual
    /// override reason is typed into a multi-line box (<c>FireReviewOverrideDialog</c>), and a legend
    /// sized for one line would print three and overflow its viewport with nothing to report it.
    /// </remarks>
    public LegendDrawing Draw(double textHeightMm)
    {
        if (textHeightMm <= 0 || double.IsNaN(textHeightMm) || double.IsInfinity(textHeightMm))
            throw new ArgumentOutOfRangeException(nameof(textHeightMm), "A text height must be a positive, finite number.");

        var padding = textHeightMm * PaddingFactor;
        var lineHeight = textHeightMm * LineHeightFactor;
        var swatchWidth = textHeightMm * SwatchFactor;

        // The column is only reserved when something in the legend has a colour: a legend of nothing
        // but text starts its lines at the padding, not at an empty gutter.
        var swatchColumn = Blocks.Any(block => block.HasSwatches) ? swatchWidth + padding : 0;

        // Laid out once, then measured and placed from the same list, so the size and the geometry
        // cannot be derived from two different readings of the same blocks.
        var blockLines = Blocks.Select(Lay).ToList();

        var widest = blockLines
            .SelectMany(lines => lines)
            .Select(line => EmWidth(line.Text))
            .DefaultIfEmpty(0)
            .Max();

        var lineCount = blockLines.Sum(lines => lines.Count);
        var gaps = (Blocks.Count - 1) * textHeightMm * BlockGapFactor;

        var textWidth = widest * textHeightMm;
        var width = (padding * 2) + swatchColumn + textWidth;
        var height = (padding * 2) + (lineCount * lineHeight) + gaps;

        var textLeft = padding + swatchColumn;

        // Y points up (SheetRegion), so the first line is laid out from the top down and every
        // placement is measured from the legend's own bottom-left corner.
        var top = height - padding;
        var placed = new List<LegendLinePlacement>();

        for (var index = 0; index < blockLines.Count; index++)
        {
            foreach (var line in blockLines[index])
            {
                var bottom = top - lineHeight;

                // A bar as tall as the text, not a square of side SwatchFactor × text height: that
                // factor is the width the column reserves, and a square that wide (2.2×) would stand
                // taller than the line it belongs to (1.6×) and cover the rows above and below it.
                var swatch = line.Color.HasValue
                    ? new SheetRegion(padding, bottom + ((lineHeight - textHeightMm) / 2), swatchWidth, textHeightMm)
                    : (SheetRegion?)null;

                placed.Add(new LegendLinePlacement(
                    line.Text,
                    line.IsTitle,
                    new SheetRegion(textLeft, bottom, textWidth, lineHeight),
                    swatch,
                    line.Color));

                top = bottom;
            }

            if (index < blockLines.Count - 1) top -= textHeightMm * BlockGapFactor;
        }

        return new LegendDrawing(width, height, textHeightMm, placed);
    }

    /// <summary>
    /// One block's printed lines: its title, then its rows broken at their own newlines — or its
    /// <see cref="LegendBlock.EmptyText"/> when it has no rows, because the notice is content and a
    /// block that lost it would read as a block nobody looked at.
    /// </summary>
    /// <remarks>
    /// A row's colour goes on the first of its lines: the swatch belongs to the row, and repeating it
    /// down a wrapped reason would claim several results where there is one. A row that prints
    /// nothing at all still contributes one (empty) line, so its swatch is not silently dropped —
    /// <see cref="LegendContent"/> drops the blank line from both sides and keeps the swatch on both.
    /// </remarks>
    private static List<(string Text, bool IsTitle, ZoneColor? Color)> Lay(LegendBlock block)
    {
        var lines = new List<(string Text, bool IsTitle, ZoneColor? Color)> { (block.Title, true, null) };

        if (block.IsEmpty)
        {
            lines.Add((block.EmptyText, false, null));
            return lines;
        }

        foreach (var row in block.Rows)
        {
            var printed = Break(row.Text);
            if (printed.Count == 0) printed.Add(string.Empty);

            for (var index = 0; index < printed.Count; index++)
                lines.Add((printed[index], false, index == 0 ? row.Color : null));
        }

        return lines;
    }

    /// <summary>
    /// A row's text as the lines it prints, normalised exactly as <see cref="LegendContent.Of"/>
    /// normalises both sides of the comparison — broken at either line-break character, trimmed,
    /// blank pieces dropped.
    /// </summary>
    private static List<string> Break(string? text) => (text ?? string.Empty)
        .Split('\r', '\n')
        .Select(line => line.Trim())
        .Where(line => line.Length > 0)
        .ToList();

    /// <summary>What the layout preview calls the legend.</summary>
    public const string LegendLabel = "防火檢討圖例";

    /// <summary>
    /// The width of a line in ems, counting a 全形 glyph as one and a half-width one as rather less.
    /// Mixing the two is the normal case here: 「甲區：1,480.00 ㎡ ≦ 1,500.00 ㎡」.
    /// </summary>
    private static double EmWidth(string text) => (text ?? string.Empty)
        .Sum(c => c >= FullWidthStart ? FullWidthFactor : HalfWidthFactor);

    public override string ToString() => string.Format(
        CultureInfo.InvariantCulture,
        "圖例 {0} 區、{1} 列",
        Blocks.Count,
        RowCount);
}
