using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using BuildingRegulationReview.Domain.Regions;
using BuildingRegulationReview.Domain.Reviews;

namespace BuildingRegulationReview.Application.Documentation;

/// <summary>
/// What the legend still has to say beside the seven sections of the 檢討表
/// (<c>rules/compartment-review-table.md</c> §7), in the order it says them.
/// </summary>
/// <remarks>
/// 區劃面積檢討摘要 used to be a block of its own. It is now the first section's conclusion
/// (<see cref="ReviewTableSectionKind.CompartmentArea"/>, table spec §5.1): the submitted table
/// prints the 第79條 area verdict under the article it was judged by, and a sheet carrying both
/// would state the same verdict twice in two different shapes.
/// </remarks>
public enum LegendBlockKind
{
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

/// <summary>One of the three remaining legend blocks (table spec §7), with the lines it prints.</summary>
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
/// The whole 防火區劃檢討表 of one sheet — the seven sections of
/// <c>rules/compartment-review-table.md</c> followed by the three legend blocks — and how much paper
/// it needs (<see cref="SlotRequest"/>) so the layout can be arranged before anything is drawn.
/// </summary>
/// <remarks>
/// <para>
/// All seven sections and all three blocks are always present. A table that printed only the
/// sections with something in them would leave a reader to guess whether 豎道區劃 was fine or was
/// never looked at — the one thing spec 18 item 5 says a drawing must never do (table spec §3.3).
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
    private const double LineHeightFactor = 1.6;
    private const double PaddingFactor = 1.2;
    private const double BlockGapFactor = 1.6;

    /// <summary>
    /// The space between two columns, as a multiple of the text height: the same gap that separates
    /// one section from the next, doubled because this one is sideways (table spec §6「間距沿用
    /// BlockGapFactor」). A vertical gap only has to stop two lines reading as one paragraph; a
    /// horizontal one has to stop the end of a left-hand line and the start of a right-hand line
    /// reading as one sentence.
    /// </summary>
    private const double ColumnGapFactor = BlockGapFactor * 2;

    /// <summary>The colour swatch's side, as a multiple of the text height.</summary>
    private const double SwatchFactor = 2.2;

    /// <summary>單欄依序 — the whole table stacked in one column (table spec §6).</summary>
    public const int SingleColumn = 1;

    /// <summary>
    /// 雙欄 — the submitted form's own shape: 一、二節 in the left column, 三～七節 and the legend
    /// blocks in the right (table spec §6).
    /// </summary>
    public const int TwoColumns = 2;

    /// <summary>
    /// Which sections the left-hand column of the 雙欄 layout takes (table spec §6, 工作表
    /// 「防火區劃檢討表(原圖雙欄)」). Everything after them — 三～七節 and the three legend blocks —
    /// goes in the right-hand column.
    /// </summary>
    /// <remarks>
    /// Named rather than written as 「the first two」 because it is a decision about this form, not an
    /// arithmetic fact: the split comes from the draft the format was taken from, and a reader
    /// comparing the printed sheet against that draft is comparing against this list.
    /// </remarks>
    public static readonly IReadOnlyList<ReviewTableSectionKind> TwoColumnLeftSections =
        new ReadOnlyCollection<ReviewTableSectionKind>(new[]
        {
            ReviewTableSectionKind.CompartmentArea,
            ReviewTableSectionKind.VerticalShaft
        });

    /// <summary>A legend of blocks alone, with the seven sections left to say they were not produced.</summary>
    public ReviewLegendModel(IEnumerable<LegendBlock>? blocks)
        : this(null, blocks)
    {
    }

    public ReviewLegendModel(IEnumerable<ReviewTableSection>? sections, IEnumerable<LegendBlock>? blocks)
    {
        var givenSections = (sections ?? Array.Empty<ReviewTableSection>())
            .Where(section => section is not null).ToList();
        if (givenSections.Select(section => section.Kind).Distinct().Count() != givenSections.Count)
            throw new ArgumentException("檢討表的每一節只能有一份。", nameof(sections));

        // A section that was not handed in is printed as 「未產生」 rather than left out: the seven
        // 節次 are fixed, and a missing one reads as a section nobody looked at (table spec §3.3).
        Sections = new ReadOnlyCollection<ReviewTableSection>(ReviewTableSections.All
            .Select(definition => givenSections.FirstOrDefault(section => section.Kind == definition.Kind)
                                 ?? ReviewTableSection.NotProduced(definition.Kind))
            .ToList());

        var given = (blocks ?? Array.Empty<LegendBlock>()).Where(block => block is not null).ToList();
        if (given.Select(block => block.Kind).Distinct().Count() != given.Count)
            throw new ArgumentException("A legend holds one block of each kind.", nameof(blocks));

        var ordered = Enum.GetValues(typeof(LegendBlockKind)).Cast<LegendBlockKind>()
            .Select(kind => given.FirstOrDefault(block => block.Kind == kind) ?? new LegendBlock(kind))
            .ToList();

        Blocks = new ReadOnlyCollection<LegendBlock>(ordered);
    }

    /// <summary>
    /// The seven sections of the 檢討表, always all seven, in the order the submitted table prints
    /// them (<see cref="ReviewTableSections.All"/>).
    /// </summary>
    public IReadOnlyList<ReviewTableSection> Sections { get; }

    public ReviewTableSection Section(ReviewTableSectionKind kind) =>
        Sections.First(section => section.Kind == kind);

    /// <summary>The three blocks, always all three, in the order <see cref="LegendBlockKind"/> lists them.</summary>
    public IReadOnlyList<LegendBlock> Blocks { get; }

    public LegendBlock Block(LegendBlockKind kind) => Blocks.First(block => block.Kind == kind);

    /// <summary>
    /// True when nothing of this run reached the table: no block has a row and no section has a
    /// conclusion. The statutes are still printed — they are the same on every sheet — so they are
    /// not what tells a reviewed package from an unreviewed one.
    /// </summary>
    public bool IsEmpty => Blocks.All(block => block.IsEmpty) && Sections.All(section => section.Verdict.Count == 0);

    /// <summary>Every row the table carries: the sections' conclusions and the blocks' lines.</summary>
    public int RowCount => Sections.Sum(section => section.Verdict.Count) + Blocks.Sum(block => block.Rows.Count);

    /// <summary>
    /// How much paper the legend needs at the given text height, as a slot the layout can arrange.
    /// </summary>
    /// <param name="key">The slot's stable key, so a later run updates this legend's viewport.</param>
    /// <param name="textHeightMm">The printed text height — <c>DocumentationSettings.TextHeightMm</c>.</param>
    /// <param name="isOptional">Whether the sheet is still worth issuing without it.</param>
    /// <param name="maxWidthMm">The widest the legend may be; see <see cref="Draw(double, double?, int, int, double?)"/>.</param>
    /// <param name="maxRowLines">How many lines one row may print; see <see cref="Draw(double, double?, int, int, double?)"/>.</param>
    /// <param name="columns">How many columns the table is printed in; see <see cref="Draw(double, double?, int, int, double?)"/>.</param>
    /// <param name="maxColumnHeightMm">Where a column flows into the next; see <see cref="Draw(double, double?, int, int, double?)"/>.</param>
    public SheetSlotRequest SlotRequest(
        string key,
        double textHeightMm,
        bool isOptional = false,
        double? maxWidthMm = null,
        int maxRowLines = 0,
        int columns = SingleColumn,
        double? maxColumnHeightMm = null)
    {
        var drawing = Draw(textHeightMm, maxWidthMm, maxRowLines, columns, maxColumnHeightMm);
        return new SheetSlotRequest(key, SheetSlotKind.Legend, LegendLabel, drawing.WidthMm, drawing.HeightMm, isOptional);
    }

    /// <summary>
    /// How much paper the legend needs under these settings — the overload every caller that has a
    /// <see cref="DocumentationSettings"/> uses, so the width the slot reserves and the width the
    /// legend is drawn to come from one reading of them.
    /// </summary>
    public SheetSlotRequest SlotRequest(string key, DocumentationSettings settings, bool isOptional = false)
    {
        if (settings is null) throw new ArgumentNullException(nameof(settings));

        return SlotRequest(
            key,
            settings.TextHeightMm,
            isOptional,
            settings.LegendWidthLimitMm,
            settings.MaxRowLines,
            settings.ReviewTableColumns,
            settings.LegendHeightLimitMm);
    }

    /// <summary>
    /// The legend laid out under these settings — the overload every caller that has a
    /// <see cref="DocumentationSettings"/> uses.
    /// </summary>
    public LegendDrawing Draw(DocumentationSettings settings)
    {
        if (settings is null) throw new ArgumentNullException(nameof(settings));

        return Draw(
            settings.TextHeightMm,
            settings.LegendWidthLimitMm,
            settings.MaxRowLines,
            settings.ReviewTableColumns,
            settings.LegendHeightLimitMm);
    }

    /// <summary>
    /// The legend laid out on paper, line by line, at the given text height — both the size
    /// <see cref="SlotRequest"/> reserves and the geometry the adapter draws
    /// (<see cref="LegendDrawing"/>).
    /// </summary>
    /// <param name="textHeightMm">The printed text height — <c>DocumentationSettings.TextHeightMm</c>.</param>
    /// <param name="maxWidthMm">
    /// The widest the whole legend may be on the paper, padding, swatch columns and the gap between
    /// columns included — <c>DocumentationSettings.LegendWidthLimitMm</c>. Lines wider than what is
    /// left for text are broken onto as many lines as they need
    /// (<see cref="LegendTextMetrics.Wrap"/>), so the legend grows taller instead of wider. Null
    /// means no limit, which is what a caller that only wants to read the lines gets.
    /// <para>
    /// It is the limit on the <em>whole</em> table, not on one column: a two-column table drawn to
    /// one column's width would be twice the paper the layout reserved for it, which is exactly the
    /// overflow <see cref="LegendDrawing"/> exists to prevent. So each column gets its share of what
    /// is left once the padding, the swatch columns and the column gap have had theirs.
    /// </para>
    /// </param>
    /// <param name="maxRowLines">
    /// How many lines one row may print, with the rest replaced by
    /// <see cref="LegendTextMetrics.Continuation"/> — <c>DocumentationSettings.MaxRowLines</c>. Zero,
    /// the default, prints every line: nothing is left off a drawing unless the user asked for a
    /// short one. A block's title and an empty block's notice are never capped.
    /// </param>
    /// <param name="columns">
    /// How many columns the table is printed in — <c>DocumentationSettings.ReviewTableColumns</c>.
    /// <see cref="TwoColumns"/> puts <see cref="TwoColumnLeftSections"/> in the left column and
    /// everything after them in the right, which is the submitted form's own shape (table spec §6);
    /// <see cref="SingleColumn"/>, the default here, stacks the whole table in one column.
    /// </param>
    /// <param name="maxColumnHeightMm">
    /// How tall one column may be before the rest of its sections flow into the next one —
    /// <c>DocumentationSettings.LegendHeightLimitMm</c>. Null, the default, flows nothing: the
    /// columns are exactly the preferred split. A section is never split between two columns, and
    /// the last column takes whatever is left however tall that makes it: a table that does not fit
    /// is reported by <see cref="SheetLayoutIssueKind.DoesNotFit"/> and the run rolled back, never
    /// shortened (「兩欄都放不下時…整趟不留，不縮字、不截斷條文」, table spec §6).
    /// </param>
    /// <remarks>
    /// A line here is one <em>printed</em> line, so a row whose text carries an embedded newline
    /// becomes as many lines as it prints. That is the unit <see cref="LegendContent"/> compares
    /// (ARCHITECTURE §6.2.2), and it is also the unit the paper has to be reserved in: a manual
    /// override reason is typed into a multi-line box (<c>FireReviewOverrideDialog</c>), and a legend
    /// sized for one line would print three and overflow its viewport with nothing to report it.
    /// <para>
    /// Wrapping is part of the content for the same reason. The lines this returns are the lines the
    /// adapter draws and therefore the lines it reads back, so what a re-run compares against has to
    /// be <see cref="LegendDrawing.Content"/> rather than the unwrapped rows
    /// (<see cref="LegendUpdatePlan.Build"/>'s <c>drawing</c>) — otherwise every re-run would rewrite
    /// a legend that already said the right thing.
    /// </para>
    /// </remarks>
    public LegendDrawing Draw(
        double textHeightMm,
        double? maxWidthMm = null,
        int maxRowLines = 0,
        int columns = SingleColumn,
        double? maxColumnHeightMm = null)
    {
        if (textHeightMm <= 0 || double.IsNaN(textHeightMm) || double.IsInfinity(textHeightMm))
            throw new ArgumentOutOfRangeException(nameof(textHeightMm), "A text height must be a positive, finite number.");
        if (maxWidthMm is double limit && (limit <= 0 || double.IsNaN(limit) || double.IsInfinity(limit)))
            throw new ArgumentOutOfRangeException(nameof(maxWidthMm), "A width limit must be a positive, finite number; leave it out for none.");
        if (maxRowLines < 0)
            throw new ArgumentOutOfRangeException(nameof(maxRowLines), "A row prints at least one line; zero means no limit.");
        if (columns < SingleColumn || columns > TwoColumns)
            throw new ArgumentOutOfRangeException(
                nameof(columns),
                $"檢討表印成 {SingleColumn} 到 {TwoColumns} 欄（table spec §6）。");
        if (maxColumnHeightMm is double heightLimit &&
            (heightLimit <= 0 || double.IsNaN(heightLimit) || double.IsInfinity(heightLimit)))
            throw new ArgumentOutOfRangeException(
                nameof(maxColumnHeightMm),
                "A column height limit must be a positive, finite number; leave it out for none.");

        var padding = textHeightMm * PaddingFactor;
        var lineHeight = textHeightMm * LineHeightFactor;
        var swatchWidth = textHeightMm * SwatchFactor;
        var blockGap = textHeightMm * BlockGapFactor;
        var columnGap = textHeightMm * ColumnGapFactor;

        // The column is only reserved when something in the legend has a sample: a legend of nothing
        // but text starts its lines at the padding, not at an empty gutter. A section's 圖式 sample is
        // drawn in the same column (table spec §4), so a symbol with a colour or a fill pattern
        // reserves it too. Reserved in every column rather than only in the ones that turn out to
        // need it, so the width each column is wrapped to is the width it is then drawn at.
        var swatchColumn = Blocks.Any(block => block.HasSwatches) || Sections.Any(section => section.HasSwatches)
            ? swatchWidth + padding
            : 0;

        // What is left for one column's text once the padding, the swatch columns and the gaps
        // between the columns have had their share. A limit that leaves nothing at all is held to
        // LegendTextMetrics.MinLineEms, so the legend comes out wider than asked for and says so
        // through its slot rather than printing one glyph a line. The floor has to be applied here
        // rather than left to LegendTextMetrics.Limit: that reads "nothing at all" as "no limit",
        // which would turn a narrow sheet into an unwrapped legend — the one thing a width limit
        // exists to prevent. Zero still means no limit, so a caller that gave no width keeps passing
        // zero through.
        var maxEms = maxWidthMm.HasValue
            ? Math.Max(
                LegendTextMetrics.MinLineEms,
                (maxWidthMm.Value - (padding * 2) - ((columns - 1) * columnGap) - (swatchColumn * columns))
                / columns
                / textHeightMm)
            : 0;

        // Laid out once, then measured and placed from the same list, so the size and the geometry
        // cannot be derived from two different readings of the same sections and blocks. The seven
        // sections come first and the three blocks after them, which is the order the submitted table
        // is read in (table spec §3.1、§7).
        var units = Sections.Select(section => Lay(section, maxEms, maxRowLines))
            .Concat(Blocks.Select(block => Lay(block, maxEms, maxRowLines)))
            .ToList();

        // Wrapped to a column's width, so the columns are decided from the lines that will be
        // printed rather than from the unwrapped ones: a section is as tall as it prints.
        var laidColumns = Distribute(
            units,
            columns,
            Sections.TakeWhile(section => TwoColumnLeftSections.Contains(section.Kind)).Count(),
            maxColumnHeightMm is double columnLimit ? columnLimit - (padding * 2) : (double?)null,
            lineHeight,
            blockGap);

        var columnTextWidths = laidColumns
            .Select(column => column
                .SelectMany(lines => lines)
                .Select(line => LegendTextMetrics.EmWidth(line.Text))
                .DefaultIfEmpty(0)
                .Max() * textHeightMm)
            .ToList();

        var columnHeights = laidColumns
            .Select(column => (column.Sum(lines => lines.Count) * lineHeight) + ((column.Count - 1) * blockGap))
            .ToList();

        var width = (padding * 2)
                    + columnTextWidths.Sum()
                    + (swatchColumn * laidColumns.Count)
                    + ((laidColumns.Count - 1) * columnGap);

        // As tall as its tallest column: the columns stand side by side, so the shorter one leaves
        // paper under it rather than making the legend any shorter.
        var height = (padding * 2) + columnHeights.DefaultIfEmpty(0).Max();

        var placed = new List<LegendLinePlacement>();
        var columnLeft = padding;

        for (var column = 0; column < laidColumns.Count; column++)
        {
            var textLeft = columnLeft + swatchColumn;
            var textWidth = columnTextWidths[column];

            // Y points up (SheetRegion), so every column starts at the same top edge and is laid out
            // downwards, and every placement is measured from the legend's own bottom-left corner.
            var top = height - padding;
            var contents = laidColumns[column];

            for (var index = 0; index < contents.Count; index++)
            {
                foreach (var line in contents[index])
                {
                    var bottom = top - lineHeight;

                    // A bar as tall as the text, not a square of side SwatchFactor × text height:
                    // that factor is the width the column reserves, and a square that wide (2.2×)
                    // would stand taller than the line it belongs to (1.6×) and cover the rows above
                    // and below it.
                    var swatch = line.Color.HasValue || line.FillPattern is not null
                        ? new SheetRegion(columnLeft, bottom + ((lineHeight - textHeightMm) / 2), swatchWidth, textHeightMm)
                        : (SheetRegion?)null;

                    placed.Add(new LegendLinePlacement(
                        line.Text,
                        line.IsTitle,
                        new SheetRegion(textLeft, bottom, textWidth, lineHeight),
                        swatch,
                        line.Color,
                        line.FillPattern));

                    top = bottom;
                }

                if (index < contents.Count - 1) top -= blockGap;
            }

            columnLeft = textLeft + textWidth + columnGap;
        }

        return new LegendDrawing(width, height, textHeightMm, placed);
    }

    /// <summary>
    /// Which column each section and block goes in: the preferred split of table spec §6, with
    /// whatever no longer fits a column flowing into the next one.
    /// </summary>
    /// <param name="units">The sections and blocks, already wrapped, in the order they are read.</param>
    /// <param name="columns">How many columns to fill.</param>
    /// <param name="firstColumnUnits">
    /// How many of the leading units the first column takes when everything fits —
    /// <see cref="TwoColumnLeftSections"/>.
    /// </param>
    /// <param name="maxColumnLinesHeightMm">
    /// How tall a column's lines and gaps may be, the legend's own padding already taken off; null
    /// flows nothing.
    /// </param>
    /// <remarks>
    /// <para>
    /// A unit is never split: 「一欄放不下時往下一欄流」 moves a whole section, because half a 條文 at
    /// the foot of one column and the rest at the head of the next is the 送審 table being wrong on
    /// its face. For the same reason the last column takes everything that is left however tall that
    /// makes it — the legend then reports its own size through its slot and
    /// <c>FireReviewDocumentModel</c> rolls the whole run back, which is what 「兩欄都放不下時…整趟
    /// 不留」 asks for; shortening a column to fit is the one answer the spec rules out.
    /// </para>
    /// <para>
    /// Units are consumed in order, so reading the columns left to right and each column top to
    /// bottom gives the same sequence as the single-column table. That is what lets
    /// <see cref="LegendContent.From"/> — which knows nothing about columns — still describe what was
    /// drawn, in any column count.
    /// </para>
    /// </remarks>
    private static List<List<List<LaidLine>>> Distribute(
        List<List<LaidLine>> units,
        int columns,
        int firstColumnUnits,
        double? maxColumnLinesHeightMm,
        double lineHeight,
        double blockGap)
    {
        if (columns <= SingleColumn) return new List<List<List<LaidLine>>> { units };

        var quota = new int[columns];
        quota[0] = Math.Min(Math.Max(0, firstColumnUnits), units.Count);
        quota[columns - 1] += units.Count - quota[0];

        var laid = new List<List<List<LaidLine>>>();
        var next = 0;

        for (var column = 0; column < columns; column++)
        {
            var contents = new List<List<LaidLine>>();
            var used = 0d;

            // The last column is not held to its quota: whatever the columns before it could not
            // take belongs to it.
            var end = column == columns - 1 ? units.Count : Math.Min(units.Count, next + quota[column]);

            while (next < end)
            {
                var unit = units[next];
                var needed = (unit.Count * lineHeight) + (contents.Count > 0 ? blockGap : 0);

                // Always at least one unit a column, or a limit shorter than a single section would
                // leave an empty column and flow the whole table into the next one.
                if (contents.Count > 0 &&
                    column < columns - 1 &&
                    maxColumnLinesHeightMm is double limit &&
                    used + needed > limit)
                {
                    break;
                }

                contents.Add(unit);
                used += needed;
                next++;
            }

            laid.Add(contents);
        }

        // A column nothing landed in would be drawn as an empty gutter, and would make the height
        // below negative ((0 - 1) * blockGap), so it is dropped. No input reaching here can produce
        // one: a model always carries all seven sections and all three blocks (see the constructor,
        // which fills in what was not handed in), so units.Count is at least ten against at most
        // TwoColumns columns, and the first unit of a column is taken unconditionally. Kept as the
        // guard for that arithmetic rather than removed, because it is the premise — not the loop —
        // that would have to change for an empty column to appear; AnEmptyColumnIsNeverLaidOut
        // holds the premise.
        laid.RemoveAll(column => column.Count == 0);
        return laid;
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
    /// <para>
    /// The cap is applied to the row, not to each of its own lines: a reason typed into a multi-line
    /// box is one reason however the person broke it, so three lines means three lines of it and one
    /// marker, not three lines of each paragraph.
    /// </para>
    /// </remarks>
    private static List<LaidLine> Lay(LegendBlock block, double maxEms, int maxRowLines)
    {
        var lines = new List<LaidLine>();

        // A title and an empty block's notice are wrapped but never capped: they are what names the
        // block, and a block that could not say what it is would read as a block nobody looked at.
        foreach (var piece in Wrap(block.Title, maxEms)) lines.Add(new LaidLine(piece, true, null, null));

        if (block.IsEmpty)
        {
            foreach (var piece in Wrap(block.EmptyText, maxEms)) lines.Add(new LaidLine(piece, false, null, null));
            return lines;
        }

        foreach (var row in block.Rows)
        {
            var printed = LegendTextMetrics.Cap(Wrap(row.Text, maxEms), maxEms, maxRowLines);
            if (printed.Count == 0) printed = new[] { string.Empty };

            for (var index = 0; index < printed.Count; index++)
                lines.Add(new LaidLine(printed[index], false, index == 0 ? row.Color : null, null));
        }

        return lines;
    }

    /// <summary>
    /// One section's printed lines: its heading, the statute clause by clause, the remarks about the
    /// statute, the symbol sample, then — only where the section applies — the conclusion, and the
    /// applicability (<see cref="ReviewTableSection.Lines"/> decides which of those appear).
    /// </summary>
    /// <remarks>
    /// <para>
    /// Only the conclusion rows are capped. The statute, the remarks and the applicability are
    /// wrapped as far as they need and never shortened: 「放不下時整趟不留，不縮字、不截斷條文」
    /// (table spec §6) — a 送審 table whose statute is cut off is wrong on its face, and a 不適用
    /// whose reason is cut off is the untraceable verdict spec §18 item 5 forbids.
    /// </para>
    /// <para>
    /// The symbol's colour and its fill pattern go on the symbol's own line, so the sample sits in
    /// the same column as the legend's swatches and a reader matches the hatch on the plan against
    /// the line that names it. Drawing the pattern is the adapter's (table spec §4); what travels
    /// from here is which pattern it is — <see cref="LegendLinePlacement.FillPatternName"/> — so the
    /// sample on the table and the hatch on the plan cannot be two different patterns.
    /// </para>
    /// </remarks>
    private static List<LaidLine> Lay(
        ReviewTableSection section,
        double maxEms,
        int maxRowLines)
    {
        var lines = new List<LaidLine>();

        foreach (var line in section.PrintedLines)
        {
            var printed = line.MayBeShortened
                ? LegendTextMetrics.Cap(Wrap(line.Text, maxEms), maxEms, maxRowLines)
                : Wrap(line.Text, maxEms);
            if (printed.Count == 0) printed = new[] { string.Empty };

            // The sample goes on the first of the line's own printed lines, for the same reason a
            // row's swatch does: one 圖式, one sample, however far the text had to wrap.
            for (var index = 0; index < printed.Count; index++)
            {
                lines.Add(new LaidLine(
                    printed[index],
                    line.IsHeading,
                    index == 0 ? line.Color : null,
                    index == 0 ? line.FillPatternName : null));
            }
        }

        return lines;
    }

    /// <summary>
    /// One printed line on its way to the paper: what it says, whether it is a heading, and the
    /// sample drawn beside it. Not <see cref="LegendLinePlacement"/> yet — where it goes is only
    /// known once the columns are decided (<see cref="Distribute"/>).
    /// </summary>
    private readonly struct LaidLine
    {
        public LaidLine(string text, bool isTitle, ZoneColor? color, string? fillPattern)
        {
            Text = text;
            IsTitle = isTitle;
            Color = color;
            FillPattern = fillPattern;
        }

        public string Text { get; }
        public bool IsTitle { get; }
        public ZoneColor? Color { get; }
        public string? FillPattern { get; }
    }

    /// <summary>
    /// One row's or title's text as the lines it prints: broken at either line-break character,
    /// trimmed and with blank pieces dropped exactly as <see cref="LegendContent.Of"/> normalises
    /// both sides of the comparison, then each piece broken again to the width the paper allows.
    /// </summary>
    private static List<string> Wrap(string? text, double maxEms) => (text ?? string.Empty)
        .Split('\r', '\n')
        .SelectMany(line => LegendTextMetrics.Wrap(line, maxEms))
        .ToList();

    /// <summary>
    /// What the layout preview calls this slot. It holds the 檢討表 and the legend blocks together —
    /// they are one text note on one sheet — so it is named after what a reviewer looks for.
    /// </summary>
    public const string LegendLabel = "防火區劃檢討表";

    public override string ToString() => string.Format(
        CultureInfo.InvariantCulture,
        "檢討表 {0} 節、圖例 {1} 區、{2} 列",
        Sections.Count,
        Blocks.Count,
        RowCount);
}
