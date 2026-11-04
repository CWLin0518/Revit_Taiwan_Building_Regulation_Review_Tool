using System;
using System.Globalization;
using BuildingRegulationReview.Application.Reviews;

namespace BuildingRegulationReview.Application.Documentation;

/// <summary>
/// 樣板設定: everything about producing the 圖說 that is a choice rather than a measurement
/// (spec 12.3「內容可由配置檔定義」).
/// </summary>
/// <remarks>
/// <para>
/// What is deliberately not here: whether a stale result may be documented. Spec 12.4 says
/// 「過期結果不得標示為正式完成圖說」 and that is a rule, not a preference — making it a setting would
/// make it switchable off, and a sheet that quietly documents a superseded run is the one failure
/// this phase exists to prevent.
/// </para>
/// <para>
/// Both names are optional and both mean the same thing when left out: the adapter picks and says
/// what it picked. A template named here but missing from the project is a warning, not a silent
/// substitution (P4-T03「fallback 有明確警告」).
/// </para>
/// </remarks>
public sealed class DocumentationSettings
{
    /// <summary>
    /// The version of this settings shape, stored with the package. The sheet records what it was
    /// built from, so a build from an older shape is recognised rather than read with today's
    /// meaning.
    /// </summary>
    public const string CurrentSchemaVersion = "1.0";

    /// <summary>The printed text height of the legend, in millimetres on the paper.</summary>
    public const double DefaultTextHeightMm = 2.5;

    /// <summary>The smallest printed text height a user may ask for, in millimetres on the paper.</summary>
    public const double MinTextHeightMm = 0.5;

    /// <summary>The largest printed text height a user may ask for, in millimetres on the paper.</summary>
    public const double MaxTextHeightMm = 20;

    /// <summary>
    /// The fewest decimals an area may be printed to: none at all. Named rather than written as a
    /// literal wherever the range is checked, for the same reason as every other bound here — the
    /// panel's field, the MCP schema and the constructor have to agree, and
    /// <c>DocumentationSettingsTests.TheRangesItDeclaresAreTheRangesItAccepts</c> can only guard a
    /// bound that has a name. The upper bound is <see cref="ReviewValueText.MaxFixedDecimals"/>,
    /// which already has one.
    /// </summary>
    public const int MinAreaDecimals = 0;

    /// <summary>The prefix of the sheet number, before the storey: <c>FR-3F</c>.</summary>
    public const string DefaultSheetNumberPrefix = "FR";

    /// <summary>
    /// How many lines one legend row prints by default: all of them. A long reason is broken onto as
    /// many lines as it needs and none of it is left off (<see cref="LegendTextMetrics"/>).
    /// </summary>
    public const int DefaultMaxRowLines = 0;

    /// <summary>The narrowest legend worth printing, and the floor on <see cref="LegendMaxWidthMm"/>.</summary>
    public const double MinLegendWidthMm = 40;

    /// <summary>The widest a legend may be asked for; past this it is no longer a column on a sheet.</summary>
    public const double MaxLegendWidthMm = 2000;

    /// <summary>
    /// The most lines one row may be held to. Past this the setting is no longer a 版面 choice — a
    /// row that prints twenty lines has already decided the sheet.
    /// </summary>
    public const int MaxRowLineLimit = 20;

    /// <summary>
    /// How many columns the 防火區劃檢討表 is printed in by default: two — the shape of the submitted
    /// form itself (<c>rules/compartment-review-table.md</c> §6, 工作表「防火區劃檢討表(原圖雙欄)」),
    /// with 一、二節 down the left column and 三～七節 down the right.
    /// </summary>
    public const int DefaultReviewTableColumns = 2;

    /// <summary>單欄依序 — the draft's other worksheet, 一到七節 stacked in one column.</summary>
    public const int MinReviewTableColumns = 1;

    /// <summary>
    /// The most columns the table may be split into. Two, because two is what the submitted form
    /// has: a third column is not a 版面 choice, it is a different document.
    /// </summary>
    public const int MaxReviewTableColumns = 2;

    public DocumentationSettings(
        SheetLayoutTemplate? layout = null,
        double textHeightMm = DefaultTextHeightMm,
        int areaDecimals = ReviewSummaryRow.DefaultDecimals,
        string? titleBlockTypeName = null,
        string? legendTemplateName = null,
        bool includeSingleLineDiagram = true,
        string? sheetNumberPrefix = null,
        double? legendMaxWidthMm = null,
        int maxRowLines = DefaultMaxRowLines,
        int reviewTableColumns = DefaultReviewTableColumns)
    {
        if (textHeightMm < MinTextHeightMm || textHeightMm > MaxTextHeightMm || double.IsNaN(textHeightMm))
            throw new ArgumentOutOfRangeException(
                nameof(textHeightMm),
                $"A printed text height is between {MinTextHeightMm} and {MaxTextHeightMm} mm.");
        if (areaDecimals < MinAreaDecimals || areaDecimals > ReviewValueText.MaxFixedDecimals)
            throw new ArgumentOutOfRangeException(
                nameof(areaDecimals),
                $"A drawing prints {MinAreaDecimals} to {ReviewValueText.MaxFixedDecimals} decimals.");

        var prefix = sheetNumberPrefix?.Trim();
        if (prefix is not null && prefix.Length == 0)
            throw new ArgumentException("A sheet number prefix cannot be blank; leave it out to use the default.", nameof(sheetNumberPrefix));

        if (legendMaxWidthMm is double width &&
            (double.IsNaN(width) || width < MinLegendWidthMm || width > MaxLegendWidthMm))
            throw new ArgumentOutOfRangeException(
                nameof(legendMaxWidthMm),
                $"A legend is between {MinLegendWidthMm} and {MaxLegendWidthMm} mm wide; leave it out to take the column the title block template leaves for it.");
        if (maxRowLines < 0 || maxRowLines > MaxRowLineLimit)
            throw new ArgumentOutOfRangeException(
                nameof(maxRowLines),
                $"A row prints 1 to {MaxRowLineLimit} lines; 0 prints every line it has.");
        if (reviewTableColumns < MinReviewTableColumns || reviewTableColumns > MaxReviewTableColumns)
            throw new ArgumentOutOfRangeException(
                nameof(reviewTableColumns),
                $"檢討表印成 {MinReviewTableColumns} 到 {MaxReviewTableColumns} 欄（table spec §6）。");

        Layout = layout ?? SheetLayoutTemplate.Default;
        TextHeightMm = textHeightMm;
        AreaDecimals = areaDecimals;
        TitleBlockTypeName = Normalize(titleBlockTypeName);
        LegendTemplateName = Normalize(legendTemplateName);
        IncludeSingleLineDiagram = includeSingleLineDiagram;
        SheetNumberPrefix = prefix ?? DefaultSheetNumberPrefix;
        LegendMaxWidthMm = legendMaxWidthMm;
        MaxRowLines = maxRowLines;
        ReviewTableColumns = reviewTableColumns;
    }

    /// <summary>The defaults: A1 landscape, 2.5 mm text, areas to two decimals, 單線圖 included.</summary>
    public static DocumentationSettings Default => new DocumentationSettings();

    public string SchemaVersion => CurrentSchemaVersion;

    /// <summary>The paper and the arrangement rules (spec 12.3).</summary>
    public SheetLayoutTemplate Layout { get; }

    public double TextHeightMm { get; }

    /// <summary>The decimals every area on the sheet is printed to (spec 12.1 統一精度).</summary>
    public int AreaDecimals { get; }

    /// <summary>
    /// The Title Block type to create the sheet with; null lets the adapter choose and report which
    /// one it used.
    /// </summary>
    public string? TitleBlockTypeName { get; }

    /// <summary>
    /// The view template the legend views are created from; null means the project has none for
    /// this and the legend is created with the defaults (P4-T03 fallback).
    /// </summary>
    public string? LegendTemplateName { get; }

    /// <summary>Whether the 區劃單線圖 goes on the sheet (spec 12.3「選填」).</summary>
    public bool IncludeSingleLineDiagram { get; }

    public string SheetNumberPrefix { get; }

    /// <summary>
    /// The widest the legend may be printed, in millimetres on the paper; null takes the column
    /// <see cref="Layout"/> leaves beside the plan (<see cref="LegendWidthLimitMm"/>).
    /// </summary>
    public double? LegendMaxWidthMm { get; }

    /// <summary>
    /// How many lines one legend row prints, the rest replaced by
    /// <see cref="LegendTextMetrics.Continuation"/>; 0 — the default — prints every line.
    /// </summary>
    /// <remarks>
    /// Off by default because a drawing read years later by somebody who cannot re-run the review
    /// has only what is printed on it (<see cref="ReviewSummaryRow"/>), and the 第79條之4 reasons
    /// this would cut are the very sentences that explain a 未符合 verdict. It is here for a user who
    /// would rather have a short sheet, and the marker says where the rest went.
    /// </remarks>
    public int MaxRowLines { get; }

    /// <summary>
    /// How many columns the 防火區劃檢討表 is printed in — two (the default) puts 一、二節 in the left
    /// column and 三～七節 in the right, one stacks 一到七節 in order (table spec §6).
    /// </summary>
    /// <remarks>
    /// A setting rather than two code paths, which is the whole point of putting it here: the draft
    /// the format came from has both worksheets, and a reviewer who wants the other one should be
    /// changing a number rather than getting a different program.
    /// </remarks>
    public int ReviewTableColumns { get; }

    /// <summary>
    /// The tallest one column of the table can ever be on this paper: the content region's own
    /// height. A column taller than this cannot be placed whatever the arrangement turns out to be,
    /// so it is what <see cref="ReviewLegendModel.Draw(double, double?, int, int, double?)"/> flows a
    /// column into the next one at (table spec §6「一欄放不下時往下一欄流」).
    /// </summary>
    /// <remarks>
    /// Deliberately an upper bound rather than the room the legend will actually get. The real figure
    /// is only known once <see cref="SheetLayout.Arrange"/> has placed the plan and everything else,
    /// and the legend has to be drawn before that to ask for its slot at all. Flowing at a bound that
    /// is certainly too generous means the table never reflows for a column that would have fitted;
    /// a column that then does not fit its slot is reported by
    /// <see cref="SheetLayoutIssueKind.DoesNotFit"/> and the whole run is rolled back, which is what
    /// 「兩欄都放不下時…整趟不留」 asks for. Flowing at a guessed, tighter figure would move 條文 into
    /// the next column on sheets where it was never necessary.
    /// <para>
    /// Null when the template leaves no content region at all — paper so small the title block's
    /// reserved strip covers the whole sheet. There is no height to flow at then, and inventing one
    /// (0, or any positive guess) would make the legend the thing that fails: zero is not a height
    /// <see cref="ReviewLegendModel.Draw(double, double?, int, int, double?)"/> accepts, so it threw
    /// an internal English <see cref="ArgumentOutOfRangeException"/> through the use case's catch-all
    /// and buried the real finding. The real finding is the sheet's, and
    /// <see cref="SheetLayout.Arrange"/> already reports it as
    /// <see cref="SheetLayoutIssueKind.NoContentRegion"/> in words the user can act on, so the legend
    /// draws unflowed and lets that report stand.
    /// </para>
    /// </remarks>
    public double? LegendHeightLimitMm =>
        Layout.ContentRegion.IsEmpty ? (double?)null : Layout.ContentRegion.HeightMm;

    /// <summary>
    /// The width the legend is actually laid out to: <see cref="LegendMaxWidthMm"/> when one was
    /// given, otherwise the column <see cref="Layout"/> leaves for everything that is not the plan.
    /// </summary>
    /// <remarks>
    /// Taking the template's own column is what keeps the legend's width a layout decision rather
    /// than a number in two places: a user who moves to A3 gets a narrower legend from the same
    /// setting (<see cref="SheetLayoutTemplate.SideColumnWidthMm"/>). It is the declared paper, not
    /// the measured one — the legend is drawn before the title block is measured — so a project whose
    /// real title block is a different size gets a legend sized for the setting and a
    /// <c>SheetLayoutIssue</c> if it then does not fit.
    /// </remarks>
    public double LegendWidthLimitMm =>
        LegendMaxWidthMm ?? Math.Max(MinLegendWidthMm, Layout.SideColumnWidthMm);

    public DocumentationSettings WithLayout(SheetLayoutTemplate layout) => new DocumentationSettings(
        layout ?? throw new ArgumentNullException(nameof(layout)),
        TextHeightMm, AreaDecimals, TitleBlockTypeName, LegendTemplateName, IncludeSingleLineDiagram,
        SheetNumberPrefix, LegendMaxWidthMm, MaxRowLines, ReviewTableColumns);

    public DocumentationSettings WithTextHeight(double textHeightMm) => new DocumentationSettings(
        Layout, textHeightMm, AreaDecimals, TitleBlockTypeName, LegendTemplateName, IncludeSingleLineDiagram,
        SheetNumberPrefix, LegendMaxWidthMm, MaxRowLines, ReviewTableColumns);

    public DocumentationSettings WithAreaDecimals(int areaDecimals) => new DocumentationSettings(
        Layout, TextHeightMm, areaDecimals, TitleBlockTypeName, LegendTemplateName, IncludeSingleLineDiagram,
        SheetNumberPrefix, LegendMaxWidthMm, MaxRowLines, ReviewTableColumns);

    public DocumentationSettings WithTitleBlock(string? titleBlockTypeName) => new DocumentationSettings(
        Layout, TextHeightMm, AreaDecimals, titleBlockTypeName, LegendTemplateName, IncludeSingleLineDiagram,
        SheetNumberPrefix, LegendMaxWidthMm, MaxRowLines, ReviewTableColumns);

    public DocumentationSettings WithLegendTemplate(string? legendTemplateName) => new DocumentationSettings(
        Layout, TextHeightMm, AreaDecimals, TitleBlockTypeName, legendTemplateName, IncludeSingleLineDiagram,
        SheetNumberPrefix, LegendMaxWidthMm, MaxRowLines, ReviewTableColumns);

    public DocumentationSettings WithSingleLineDiagram(bool include) => new DocumentationSettings(
        Layout, TextHeightMm, AreaDecimals, TitleBlockTypeName, LegendTemplateName, include,
        SheetNumberPrefix, LegendMaxWidthMm, MaxRowLines, ReviewTableColumns);

    public DocumentationSettings WithSheetNumberPrefix(string? sheetNumberPrefix) => new DocumentationSettings(
        Layout, TextHeightMm, AreaDecimals, TitleBlockTypeName, LegendTemplateName, IncludeSingleLineDiagram,
        sheetNumberPrefix, LegendMaxWidthMm, MaxRowLines, ReviewTableColumns);

    public DocumentationSettings WithLegendMaxWidth(double? legendMaxWidthMm) => new DocumentationSettings(
        Layout, TextHeightMm, AreaDecimals, TitleBlockTypeName, LegendTemplateName, IncludeSingleLineDiagram,
        SheetNumberPrefix, legendMaxWidthMm, MaxRowLines, ReviewTableColumns);

    public DocumentationSettings WithMaxRowLines(int maxRowLines) => new DocumentationSettings(
        Layout, TextHeightMm, AreaDecimals, TitleBlockTypeName, LegendTemplateName, IncludeSingleLineDiagram,
        SheetNumberPrefix, LegendMaxWidthMm, maxRowLines, ReviewTableColumns);

    public DocumentationSettings WithReviewTableColumns(int reviewTableColumns) => new DocumentationSettings(
        Layout, TextHeightMm, AreaDecimals, TitleBlockTypeName, LegendTemplateName, IncludeSingleLineDiagram,
        SheetNumberPrefix, LegendMaxWidthMm, MaxRowLines, reviewTableColumns);

    public override string ToString() => string.Format(
        CultureInfo.InvariantCulture,
        "{0}；文字 {1:0.##} mm；面積 {2} 位小數；單線圖{3}；圖號前綴 {4}；圖框 {5}；圖例寬 {6}；每列 {7}；檢討表 {8}",
        Layout,
        TextHeightMm,
        AreaDecimals,
        IncludeSingleLineDiagram ? "放上圖紙" : "不放上圖紙",
        SheetNumberPrefix,
        TitleBlockTypeName ?? "由專案決定",
        LegendMaxWidthMm is double width
            ? width.ToString("0.##", CultureInfo.InvariantCulture) + " mm"
            : "依圖框樣板（" + LegendWidthLimitMm.ToString("0.##", CultureInfo.InvariantCulture) + " mm）",
        MaxRowLines == 0 ? "不限行數" : MaxRowLines.ToString(CultureInfo.InvariantCulture) + " 行",
        ReviewTableColumns == 1 ? "單欄依序" : "雙欄");

    private static string? Normalize(string? value) => string.IsNullOrWhiteSpace(value) ? null : value!.Trim();
}
