using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using BuildingRegulationReview.Application.Documentation;
using BuildingRegulationReview.Domain.Geometry;
using BuildingRegulationReview.Domain.Regions;
using RevitApplicationException = Autodesk.Revit.Exceptions.ApplicationException;

namespace BuildingRegulationReview.Revit.Documentation;

/// <summary>
/// How a 區劃 kind is drawn — the 圖式 of the 送審檢討表 (table spec §4): one
/// <see cref="FilledRegionType"/> per symbol, under a stable name, created by this tool and
/// overwritten on every run rather than accumulated.
/// </summary>
/// <remarks>
/// <para>
/// This is the one place that decides what a symbol looks like, because the table's sample and the
/// hatch on the plan have to be the same thing: 「圖例畫樣本、平面圖畫區劃，兩邊取同一個
/// FilledRegionType」 (table spec §4). The plan's own per-kind shading is not built yet — the plan
/// today carries only the red 未符合 mark (<c>ReviewMarkKind.Zone</c>) — so for now only
/// <see cref="RevitLegendWriter"/> asks for these; when the plan side is built it asks
/// <em>here</em>, by the same key, instead of inventing a second set of types.
/// </para>
/// <para>
/// Which kind of thing a symbol is, is part of the symbol: 斜線網／交叉網／實心 are area hatches and
/// become a fill pattern, while 單線框／雙線框／粗虛線 are boundary representations and become a
/// region with no fill at all whose edge carries the weight and the dashes (settled with the user
/// 2026-11-04, table spec §8 Q-5). A key this does not know is looked for among the project's own
/// fill patterns, so a settings file may still name one; a key that is nowhere falls back to a solid
/// fill and says so in <see cref="DocumentationNotes"/> — never silently another pattern
/// (table spec §4).
/// </para>
/// <para>
/// Needs an open transaction: it creates types, fill patterns and a line style. Lives for one
/// <see cref="RevitLegendWriter.Draw"/> so each style is resolved once per run.
/// </para>
/// </remarks>
internal sealed class ReviewSymbolStyles
{
    /// <summary>
    /// The prefix of every <see cref="FilledRegionType"/> this creates. Stable, so a re-run finds and
    /// rewrites the type it made last time instead of adding another one (AGENT.md §3
    /// 「自動建立的視圖、類型、圖紙用穩定名稱，重跑時覆蓋不累積」).
    /// </summary>
    public const string TypePrefix = "防火檢討圖式 ";

    /// <summary>The prefix of the fill patterns and the line style this creates, in the same spirit.</summary>
    public const string PatternPrefix = "BCR_防火檢討_";

    /// <summary>The dashed boundary 粗虛線 is drawn with, as a line style under 線 (OST_Lines).</summary>
    public const string DashedLineStyleName = PatternPrefix + "粗虛線";

    /// <summary>The hatch spacing, in millimetres of paper: the same 2 mm the 未符合 hatch uses.</summary>
    private const double HatchSpacingMm = 2.0;

    /// <summary>Half a millimetre of paper between the two frames of 雙線框.</summary>
    private const double FrameInsetMm = 0.5;

    /// <summary>The length of one dash, and of one gap, of <see cref="DashedLineStyleName"/>.</summary>
    private const double DashLengthMm = 2.0;

    /// <summary>A boundary drawn thin — Revit line weight 1.</summary>
    private const int ThinLineWeight = 1;

    /// <summary>A boundary drawn 粗 — Revit line weight 5, the weight 粗虛線 asks for.</summary>
    private const int HeavyLineWeight = 5;

    /// <summary>
    /// What each symbol is. Keyed by <see cref="ReviewTableSymbol.StyleKey"/>, which for the seven
    /// sections is the symbol's own name.
    /// </summary>
    private static readonly IReadOnlyDictionary<string, ReviewSymbolRecipe> Recipes =
        new Dictionary<string, ReviewSymbolRecipe>(StringComparer.Ordinal)
        {
            ["單線框"] = ReviewSymbolRecipe.Frame(rings: 1, lineWeight: ThinLineWeight, dashed: false),
            ["雙線框"] = ReviewSymbolRecipe.Frame(rings: 2, lineWeight: ThinLineWeight, dashed: false),
            ["粗虛線"] = ReviewSymbolRecipe.Frame(rings: 1, lineWeight: HeavyLineWeight, dashed: true),
            ["斜線網"] = ReviewSymbolRecipe.Hatch(crossed: false),
            ["交叉網"] = ReviewSymbolRecipe.Hatch(crossed: true),
            ["實心"] = ReviewSymbolRecipe.Solid()
        };

    private readonly Document _document;
    private readonly Dictionary<string, ReviewSymbolStyle> _resolved = new Dictionary<string, ReviewSymbolStyle>(StringComparer.Ordinal);

    /// <summary>
    /// The project's filled region types, collected once per run rather than once per 圖式: six
    /// symbols meant six whole-document collections of the same elements. Types this run creates are
    /// appended, so the list stays the truth about the document for the rest of the run.
    /// </summary>
    private List<FilledRegionType>? _filledRegionTypes;

    private ElementId _dashedLineStyleId = ElementId.InvalidElementId;
    private bool _dashedLineStyleResolved;

    public ReviewSymbolStyles(Document document) =>
        _document = document ?? throw new ArgumentNullException(nameof(document));

    /// <summary>The symbols this tool knows how to draw without looking anything up in the project.</summary>
    public static IEnumerable<string> KnownKeys => Recipes.Keys;

    /// <summary>
    /// The style for one 圖式: the type to draw its sample with, how many frames it is, and the line
    /// style its boundary takes. <see cref="ReviewSymbolStyle.IsNone"/> when nothing could be made,
    /// which is reported in <paramref name="notes"/> once per key rather than once per line.
    /// </summary>
    /// <param name="styleKey"><see cref="ReviewTableSymbol.StyleKey"/> — the symbol's name, or a pattern the settings named.</param>
    /// <param name="color">The symbol's own colour; null draws it in black, so a re-run draws the same thing.</param>
    public ReviewSymbolStyle Resolve(string styleKey, ZoneColor? color, DocumentationNotes notes)
    {
        if (string.IsNullOrWhiteSpace(styleKey)) return ReviewSymbolStyle.None;

        var key = styleKey.Trim();
        var cacheKey = key + "/" + (color.HasValue ? color.Value.ToHex() : "-");
        if (_resolved.TryGetValue(cacheKey, out var cached)) return cached;

        var style = Build(key, color, notes);
        _resolved[cacheKey] = style;
        return style;
    }

    private ReviewSymbolStyle Build(string key, ZoneColor? color, DocumentationNotes notes)
    {
        var types = FilledRegionTypes();

        if (types.Count == 0)
        {
            notes.Manual(
                LegendTemplateChoice.Subject,
                "這個專案沒有任何填滿區域類型（Filled Region Type），檢討表的圖式「" + key + "」無法建立",
                "請先在專案中建立或載入一個填滿區域類型，再重新產生圖說");
            return ReviewSymbolStyle.None;
        }

        var recipe = RecipeFor(key);
        var name = TypePrefix + key + (color.HasValue ? " " + color.Value.ToHex() : string.Empty);

        try
        {
            var type = types.FirstOrDefault(candidate => string.Equals(candidate.Name, name, StringComparison.Ordinal));
            if (type is null)
            {
                type = (FilledRegionType)types[0].Duplicate(name);

                // Into the cached list as well, so a later symbol in the same run looks the type up
                // instead of duplicating a second one under the same name.
                types.Add(type);
            }

            // Every property is written on every run, so a type somebody edited by hand comes back to
            // what the table says it is, and a symbol whose recipe changed is not left on the old one.
            var pattern = PatternFor(recipe, key, notes);

            if (pattern != ElementId.InvalidElementId)
            {
                type.ForegroundPatternId = pattern;
            }
            else if (type.IsValidForegroundPatternId(ElementId.InvalidElementId))
            {
                // A frame: no fill at all, so what the reader sees is the boundary (table spec §4).
                type.ForegroundPatternId = ElementId.InvalidElementId;
            }
            else
            {
                var solid = SolidFillPatternId();
                if (solid != ElementId.InvalidElementId) type.ForegroundPatternId = solid;
                notes.Manual(
                    LegendTemplateChoice.Subject,
                    "這個專案不接受沒有填滿樣式的填滿區域類型，檢討表的圖式「" + key + "」已改用實心填滿，與平面圖的框線表示不一致",
                    "請自行把「" + name + "」類型的前景填滿樣式改為「無」，或改用網格類圖式，再重新產生圖說");
            }

            type.ForegroundPatternColor = RevitColorOf(color);
            type.BackgroundPatternId = ElementId.InvalidElementId;
            type.IsMasking = false;
            if (FilledRegionType.IsValidLineWeight(recipe.LineWeight)) type.LineWeight = recipe.LineWeight;

            return new ReviewSymbolStyle(
                type.Id,
                recipe.Rings,
                recipe.Dashed ? DashedLineStyleId(notes) : ElementId.InvalidElementId,
                FrameInsetMm);
        }
        catch (RevitApplicationException exception)
        {
            notes.Manual(
                LegendTemplateChoice.Subject,
                "Revit 拒絕建立檢討表圖式「" + key + "」的填滿區域類型：" + exception.Message,
                "請確認專案可以新增填滿區域類型，再重新產生圖說");
            return ReviewSymbolStyle.None;
        }
    }

    /// <summary>
    /// What to draw a key as. A key the tool owns is drawn from its recipe; any other key is taken as
    /// the name of a pattern already in the project, which <see cref="PatternFor"/> looks up.
    /// </summary>
    private static ReviewSymbolRecipe RecipeFor(string key) =>
        Recipes.TryGetValue(key, out var recipe) ? recipe : ReviewSymbolRecipe.Named(key);

    /// <summary>
    /// The fill pattern a recipe needs, creating the tool's own when it is not in the project yet.
    /// <see cref="ElementId.InvalidElementId"/> for a frame, which is drawn with no fill at all.
    /// </summary>
    private ElementId PatternFor(ReviewSymbolRecipe recipe, string key, DocumentationNotes notes)
    {
        switch (recipe.Kind)
        {
            case ReviewSymbolKind.Frame:
                return ElementId.InvalidElementId;

            case ReviewSymbolKind.Solid:
                var solid = SolidFillPatternId();
                if (solid == ElementId.InvalidElementId)
                    notes.Manual(
                        LegendTemplateChoice.Subject,
                        "這個專案找不到實心填滿樣式，檢討表的圖式「" + key + "」只畫出外框",
                        "請在專案中載入實心（Solid fill）填滿樣式，再重新產生圖說");
                return solid;

            case ReviewSymbolKind.Hatch:
                return HatchPatternId(PatternPrefix + key, recipe.Crossed, key, notes);

            default:
                // A key the settings named: a pattern that has to be in the project already.
                var named = FillPatternByName(recipe.PatternName!);
                if (named != ElementId.InvalidElementId) return named;

                var fallback = SolidFillPatternId();

                // What the sample will actually look like, not what the fallback intends: with no
                // solid fill in the project either, Build draws the region with no fill at all, so a
                // note promising 實心填滿 would describe a sample the reader is not looking at.
                notes.Manual(
                    LegendTemplateChoice.Subject,
                    "檢討表的圖式指定了填滿樣式「" + recipe.PatternName + "」，但這個專案裡找不到它，"
                        + (fallback == ElementId.InvalidElementId
                            ? "而專案也沒有實心填滿樣式，樣本只畫出外框"
                            : "樣本已改用實心填滿"),
                    "請在專案中建立或載入同名的填滿樣式，或改用本工具自有的圖式（"
                        + string.Join("、", KnownKeys) + "），再重新產生圖說");
                return fallback;
        }
    }

    /// <summary>
    /// The tool's own hatch, created under <see cref="PatternPrefix"/> when it is not there yet: one
    /// grid at 45° for 斜線網, two for 交叉網.
    /// </summary>
    private ElementId HatchPatternId(string name, bool crossed, string key, DocumentationNotes notes)
    {
        var existing = FillPatternByName(name);
        if (existing != ElementId.InvalidElementId) return existing;

        var spacing = PlanUnits.MillimetersToFeet(HatchSpacingMm);

        try
        {
            // Drafting, not Model, because the spacing above is millimetres of paper: that is what a
            // sample in the 圖例 wants, since it reads the same at every scale.
            //
            // Unsettled, and to be settled before the plan side is built: a hatch covering a 區劃 on
            // the plan is usually wanted as a Model target, so that it scales with the model rather
            // than staying a fixed 2 mm on paper. But a FilledRegionType carries exactly one
            // foreground pattern, so 「兩邊取同一個 FilledRegionType」 (table spec §4.1、§6.2.24)
            // and 「平面圖要 Model target」 cannot both hold. Whoever builds the plan shading has to
            // pick one — share the type and accept a paper-fixed hatch on the plan, or give the plan
            // its own Model-target patterns and share only the naming — not quietly reuse this call.
            var pattern = new FillPattern(
                name,
                FillPatternTarget.Drafting,
                FillPatternHostOrientation.ToView,
                Math.PI / 4,
                spacing);

            if (crossed)
                pattern.SetFillGrids(new List<FillGrid>
                {
                    new FillGrid(Math.PI / 4, spacing),
                    new FillGrid(Math.PI * 3 / 4, spacing)
                });

            return FillPatternElement.Create(_document, pattern).Id;
        }
        catch (RevitApplicationException exception)
        {
            var solid = SolidFillPatternId();
            notes.Manual(
                LegendTemplateChoice.Subject,
                "Revit 拒絕建立檢討表圖式「" + key + "」的填滿樣式（" + exception.Message + "），"
                    + (solid == ElementId.InvalidElementId
                        ? "而專案也沒有實心填滿樣式，樣本只畫出外框"
                        : "樣本已改用實心填滿"),
                "請確認專案可以新增填滿樣式，再重新產生圖說");
            return solid;
        }
    }

    /// <summary>
    /// The line style 粗虛線 draws its boundary with: a subcategory of 線 carrying the tool's own
    /// dashed line pattern, created once and reused. <see cref="ElementId.InvalidElementId"/> leaves
    /// the region on the view's own line style, which is a solid edge — reported, not silent.
    /// </summary>
    private ElementId DashedLineStyleId(DocumentationNotes notes)
    {
        if (_dashedLineStyleResolved) return _dashedLineStyleId;

        var id = ElementId.InvalidElementId;
        var reported = false;

        try
        {
            var lines = Category.GetCategory(_document, BuiltInCategory.OST_Lines);
            if (lines is null) throw new InvalidOperationException("找不到「線」類別。");

            var subCategory = lines.SubCategories.Contains(DashedLineStyleName)
                ? lines.SubCategories.get_Item(DashedLineStyleName)
                : _document.Settings.Categories.NewSubcategory(lines, DashedLineStyleName);

            var patternId = DashedLinePatternId();
            if (patternId != ElementId.InvalidElementId)
                subCategory.SetLinePatternId(patternId, GraphicsStyleType.Projection);
            subCategory.SetLineWeight(HeavyLineWeight, GraphicsStyleType.Projection);

            var style = subCategory.GetGraphicsStyle(GraphicsStyleType.Projection);
            if (style is not null && FilledRegion.IsValidLineStyleIdForFilledRegion(_document, style.Id))
                id = style.Id;
        }
        catch (Exception exception) when (exception is RevitApplicationException || exception is InvalidOperationException)
        {
            notes.Manual(
                LegendTemplateChoice.Subject,
                "無法建立檢討表圖式「粗虛線」的線樣式（" + exception.Message + "），樣本的外框會畫成實線",
                "請在專案中自行建立名為「" + DashedLineStyleName + "」的線樣式，再重新產生圖說");
            reported = true;
        }

        // Nothing threw but the style is still not usable for a filled region — said once, here,
        // rather than left to the reader to notice that 粗虛線 came out solid (table spec §4).
        if (id == ElementId.InvalidElementId && !reported)
            notes.Manual(
                LegendTemplateChoice.Subject,
                "檢討表圖式「粗虛線」的虛線線樣式無法套用在填滿區域上，樣本的外框以實線呈現",
                "請確認線樣式「" + DashedLineStyleName + "」可用於填滿區域，再重新產生圖說");

        _dashedLineStyleId = id;
        _dashedLineStyleResolved = true;
        return id;
    }

    /// <summary>The dashes themselves — equal dash and gap, so the sample reads as 虛線 at any scale.</summary>
    private ElementId DashedLinePatternId()
    {
        var existing = LinePatternElement.GetLinePatternElementByName(_document, DashedLineStyleName);
        if (existing is not null) return existing.Id;

        var length = PlanUnits.MillimetersToFeet(DashLengthMm);
        var pattern = new LinePattern(DashedLineStyleName);
        pattern.SetSegments(new List<LinePatternSegment>
        {
            new LinePatternSegment(LinePatternSegmentType.Dash, length),
            new LinePatternSegment(LinePatternSegmentType.Space, length)
        });

        return LinePatternElement.Create(_document, pattern).Id;
    }

    /// <summary>
    /// The project's filled region types, ordered by id so <c>types[0]</c> — the type a new 圖式 is
    /// duplicated from — is the same one on every run of the same model. Collected on first use and
    /// kept for the life of this instance, which is one <see cref="RevitLegendWriter.Draw"/>.
    /// </summary>
    private List<FilledRegionType> FilledRegionTypes() => _filledRegionTypes ??= new FilteredElementCollector(_document)
        .OfClass(typeof(FilledRegionType))
        .Cast<FilledRegionType>()
        .OrderBy(type => type.Id.Value)
        .ToList();

    private ElementId FillPatternByName(string name) => new FilteredElementCollector(_document)
        .OfClass(typeof(FillPatternElement))
        .Cast<FillPatternElement>()
        .FirstOrDefault(pattern => string.Equals(pattern.Name, name, StringComparison.Ordinal))?.Id
        ?? ElementId.InvalidElementId;

    private ElementId SolidFillPatternId() => new FilteredElementCollector(_document)
        .OfClass(typeof(FillPatternElement))
        .Cast<FillPatternElement>()
        .FirstOrDefault(pattern => pattern.GetFillPattern().IsSolidFill)?.Id ?? ElementId.InvalidElementId;

    /// <summary>
    /// Black for a symbol with no colour of its own. Explicit rather than left as the duplicated
    /// type's colour, so two runs of the same table draw the same sample.
    /// </summary>
    private static Color RevitColorOf(ZoneColor? color) => color.HasValue
        ? new Color(color.Value.Red, color.Value.Green, color.Value.Blue)
        : new Color(0, 0, 0);
}

/// <summary>What kind of thing a 圖式 is, which decides how it is built.</summary>
internal enum ReviewSymbolKind
{
    /// <summary>A boundary representation: no fill, the edge carries the weight and the dashes.</summary>
    Frame,

    /// <summary>An area hatch the tool creates itself.</summary>
    Hatch,

    /// <summary>A solid fill.</summary>
    Solid,

    /// <summary>A fill pattern the settings named, which has to be in the project already.</summary>
    Named
}

/// <summary>How one 圖式 is built — the fixed part of <see cref="ReviewSymbolStyles"/>'s table.</summary>
internal readonly struct ReviewSymbolRecipe
{
    private ReviewSymbolRecipe(ReviewSymbolKind kind, int rings, int lineWeight, bool dashed, bool crossed, string? patternName)
    {
        Kind = kind;
        Rings = rings;
        LineWeight = lineWeight;
        Dashed = dashed;
        Crossed = crossed;
        PatternName = patternName;
    }

    public ReviewSymbolKind Kind { get; }

    /// <summary>How many nested rectangles the sample is — 2 for 雙線框, 1 for everything else.</summary>
    public int Rings { get; }

    public int LineWeight { get; }

    public bool Dashed { get; }

    /// <summary>Whether the hatch is crossed — 交叉網 rather than 斜線網.</summary>
    public bool Crossed { get; }

    /// <summary>The pattern the settings named, for <see cref="ReviewSymbolKind.Named"/> only.</summary>
    public string? PatternName { get; }

    public static ReviewSymbolRecipe Frame(int rings, int lineWeight, bool dashed) =>
        new ReviewSymbolRecipe(ReviewSymbolKind.Frame, rings, lineWeight, dashed, false, null);

    public static ReviewSymbolRecipe Hatch(bool crossed) =>
        new ReviewSymbolRecipe(ReviewSymbolKind.Hatch, 1, 1, false, crossed, null);

    public static ReviewSymbolRecipe Solid() =>
        new ReviewSymbolRecipe(ReviewSymbolKind.Solid, 1, 1, false, false, null);

    public static ReviewSymbolRecipe Named(string patternName) =>
        new ReviewSymbolRecipe(ReviewSymbolKind.Named, 1, 1, false, false, patternName);
}

/// <summary>A 圖式 resolved against the project: what to draw its sample with.</summary>
internal readonly struct ReviewSymbolStyle
{
    public ReviewSymbolStyle(ElementId typeId, int rings, ElementId lineStyleId, double ringInsetMm)
    {
        TypeId = typeId;
        Rings = rings;
        LineStyleId = lineStyleId;
        RingInsetMm = ringInsetMm;
    }

    /// <summary>Nothing could be made; the caller draws no sample and the reason is already in the notes.</summary>
    public static readonly ReviewSymbolStyle None =
        new ReviewSymbolStyle(ElementId.InvalidElementId, 0, ElementId.InvalidElementId, 0);

    public ElementId TypeId { get; }

    /// <summary>How many nested rectangles to draw, outermost first.</summary>
    public int Rings { get; }

    /// <summary>The boundary's line style, or <see cref="ElementId.InvalidElementId"/> to leave it alone.</summary>
    public ElementId LineStyleId { get; }

    /// <summary>How far in, in millimetres of paper, each ring after the first sits.</summary>
    public double RingInsetMm { get; }

    public bool IsNone => TypeId == ElementId.InvalidElementId || Rings <= 0;
}
