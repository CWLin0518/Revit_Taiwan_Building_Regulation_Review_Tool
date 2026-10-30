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

    private const double MinTextHeightMm = 0.5;
    private const double MaxTextHeightMm = 20;

    /// <summary>The prefix of the sheet number, before the storey: <c>FR-3F</c>.</summary>
    public const string DefaultSheetNumberPrefix = "FR";

    public DocumentationSettings(
        SheetLayoutTemplate? layout = null,
        double textHeightMm = DefaultTextHeightMm,
        int areaDecimals = ReviewSummaryRow.DefaultDecimals,
        string? titleBlockTypeName = null,
        string? legendTemplateName = null,
        bool includeSingleLineDiagram = true,
        string? sheetNumberPrefix = null)
    {
        if (textHeightMm < MinTextHeightMm || textHeightMm > MaxTextHeightMm || double.IsNaN(textHeightMm))
            throw new ArgumentOutOfRangeException(
                nameof(textHeightMm),
                $"A printed text height is between {MinTextHeightMm} and {MaxTextHeightMm} mm.");
        if (areaDecimals < 0 || areaDecimals > ReviewValueText.MaxFixedDecimals)
            throw new ArgumentOutOfRangeException(
                nameof(areaDecimals),
                $"A drawing prints 0 to {ReviewValueText.MaxFixedDecimals} decimals.");

        var prefix = sheetNumberPrefix?.Trim();
        if (prefix is not null && prefix.Length == 0)
            throw new ArgumentException("A sheet number prefix cannot be blank; leave it out to use the default.", nameof(sheetNumberPrefix));

        Layout = layout ?? SheetLayoutTemplate.Default;
        TextHeightMm = textHeightMm;
        AreaDecimals = areaDecimals;
        TitleBlockTypeName = Normalize(titleBlockTypeName);
        LegendTemplateName = Normalize(legendTemplateName);
        IncludeSingleLineDiagram = includeSingleLineDiagram;
        SheetNumberPrefix = prefix ?? DefaultSheetNumberPrefix;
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

    public DocumentationSettings WithLayout(SheetLayoutTemplate layout) => new DocumentationSettings(
        layout ?? throw new ArgumentNullException(nameof(layout)),
        TextHeightMm, AreaDecimals, TitleBlockTypeName, LegendTemplateName, IncludeSingleLineDiagram, SheetNumberPrefix);

    public DocumentationSettings WithTextHeight(double textHeightMm) => new DocumentationSettings(
        Layout, textHeightMm, AreaDecimals, TitleBlockTypeName, LegendTemplateName, IncludeSingleLineDiagram, SheetNumberPrefix);

    public DocumentationSettings WithAreaDecimals(int areaDecimals) => new DocumentationSettings(
        Layout, TextHeightMm, areaDecimals, TitleBlockTypeName, LegendTemplateName, IncludeSingleLineDiagram, SheetNumberPrefix);

    public DocumentationSettings WithTitleBlock(string? titleBlockTypeName) => new DocumentationSettings(
        Layout, TextHeightMm, AreaDecimals, titleBlockTypeName, LegendTemplateName, IncludeSingleLineDiagram, SheetNumberPrefix);

    public DocumentationSettings WithLegendTemplate(string? legendTemplateName) => new DocumentationSettings(
        Layout, TextHeightMm, AreaDecimals, TitleBlockTypeName, legendTemplateName, IncludeSingleLineDiagram, SheetNumberPrefix);

    public DocumentationSettings WithSingleLineDiagram(bool include) => new DocumentationSettings(
        Layout, TextHeightMm, AreaDecimals, TitleBlockTypeName, LegendTemplateName, include, SheetNumberPrefix);

    public DocumentationSettings WithSheetNumberPrefix(string? sheetNumberPrefix) => new DocumentationSettings(
        Layout, TextHeightMm, AreaDecimals, TitleBlockTypeName, LegendTemplateName, IncludeSingleLineDiagram, sheetNumberPrefix);

    public override string ToString() => string.Format(
        CultureInfo.InvariantCulture,
        "{0}；文字 {1:0.##} mm；面積 {2} 位小數；單線圖{3}；圖號前綴 {4}；圖框 {5}",
        Layout,
        TextHeightMm,
        AreaDecimals,
        IncludeSingleLineDiagram ? "放上圖紙" : "不放上圖紙",
        SheetNumberPrefix,
        TitleBlockTypeName ?? "由專案決定");

    private static string? Normalize(string? value) => string.IsNullOrWhiteSpace(value) ? null : value!.Trim();
}
