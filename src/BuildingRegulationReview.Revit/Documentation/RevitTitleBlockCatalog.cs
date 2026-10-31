using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Autodesk.Revit.DB;
using BuildingRegulationReview.Application.Documentation;
using BuildingRegulationReview.Domain.Geometry;

namespace BuildingRegulationReview.Revit.Documentation;

/// <summary>
/// The project's Title Blocks: what there is to choose from, which one a choice resolved to, and how
/// big the paper actually is (spec 12.3「Title Block 與自訂圖紙參數」).
/// </summary>
/// <remarks>
/// <para>
/// A Title Block is a <c>FamilySymbol</c>, so it has a family name and a type name, while
/// <c>DocumentationSettings.TitleBlockTypeName</c> is one string. This class is the one place that
/// decides how the two are spelled against each other: <c>「家族名 : 類型名」</c>, which is what Revit's
/// own 新增圖紙 dialog shows, so a user reading the dialog can copy what they see into the setting.
/// The same spelling comes back out in <see cref="SheetTitleBlockOption.Name"/> and therefore in
/// every warning <see cref="SheetTitleBlockChoice"/> writes (ARCHITECTURE §6.2.3).
/// </para>
/// <para>
/// Measuring is the other half. <see cref="SheetTitleBlockChoice"/> carries no paper size on purpose:
/// the size comes off the real family, and it has to be handed to the layout together with the
/// reserved regions — which is why nothing here calls <see cref="SheetLayoutTemplate.WithPaper"/>
/// alone (that drops the reserved regions and lays the content over the title block).
/// </para>
/// </remarks>
internal sealed class RevitTitleBlockCatalog
{
    private readonly Document _document;

    public RevitTitleBlockCatalog(Document document) =>
        _document = document ?? throw new ArgumentNullException(nameof(document));

    /// <summary>
    /// Every Title Block type the project holds, in a fixed order so the same project always offers
    /// the same list and the same 由專案決定 pick.
    /// </summary>
    public IReadOnlyList<SheetTitleBlockOption> Options() => Symbols()
        .Select(symbol => new SheetTitleBlockOption(DisplayName(symbol)))
        .ToList();

    /// <summary>
    /// The decision this project's Title Blocks support, with the setting's own name quoted back in
    /// the warnings when it does not match (<see cref="SheetTitleBlockChoice.Decide"/>).
    /// </summary>
    public SheetTitleBlockChoice Decide(string? requestedTypeName) =>
        SheetTitleBlockChoice.Decide(requestedTypeName, Options());

    /// <summary>
    /// Which symbol a choice comes down to, without touching the document or saying anything: the
    /// one the choice named, or — when the choice left it to the adapter — the first of the
    /// project's own, in <see cref="Symbols"/>'s fixed order.
    /// </summary>
    /// <remarks>
    /// Separate from <see cref="Resolve"/> because the answer is needed <em>before</em> the sheet is
    /// created: with <see cref="SheetTitleBlockResolution.ProjectDefault"/> the choice carries no
    /// type name, so without this the caller could only lay the content out against the paper size
    /// in the settings and then put it on whatever paper the picked title block turned out to be.
    /// A0 content on an A3 sheet, and <see cref="SheetLayout"/> would report nothing, because it was
    /// asked about the wrong paper (spec 12.4「視圖…超出邊界…時顯示可操作的錯誤」).
    /// </remarks>
    public FamilySymbol? Pick(SheetTitleBlockChoice choice)
    {
        if (choice is null) throw new ArgumentNullException(nameof(choice));
        if (!choice.HasTitleBlock) return null;

        var symbols = Symbols();
        return choice.TypeName is null
            ? symbols.FirstOrDefault()
            : symbols.FirstOrDefault(symbol => string.Equals(DisplayName(symbol), choice.TypeName, StringComparison.Ordinal));
    }

    /// <summary>
    /// The symbol to create the sheet with — <see cref="Pick"/>'s answer, activated, with a note
    /// saying which one when the choice left it to the adapter, because that is what
    /// <see cref="SheetTitleBlockResolution.ProjectDefault"/> promises the user.
    /// </summary>
    /// <remarks>
    /// Null means the sheet is created with no title block. That happens when the project holds none
    /// (<see cref="SheetTitleBlockResolution.None"/>, already warned about by the choice) and in the
    /// one case the choice cannot foresee: the named type was there when the options were listed and
    /// is gone now. Revit creates a sheet without a title block quite happily, so the run carries on
    /// and says so rather than stopping (ARCHITECTURE §6.2.3).
    /// </remarks>
    public FamilySymbol? Resolve(SheetTitleBlockChoice choice, DocumentationNotes notes)
    {
        if (choice is null) throw new ArgumentNullException(nameof(choice));
        if (notes is null) throw new ArgumentNullException(nameof(notes));

        if (!choice.HasTitleBlock) return null;

        var picked = Pick(choice);
        if (choice.TypeName is not null)
        {
            if (picked is not null) return Activated(picked, notes);

            notes.Manual(
                SheetTitleBlockChoice.Subject,
                string.Format(
                    CultureInfo.InvariantCulture,
                    "要用的圖框「{0}」在建立圖紙時已經不在專案裡了，本次建立的圖紙沒有圖框",
                    choice.TypeName),
                "請確認圖框族群還在專案中，再重新產生圖說；或自行為這張圖紙指定圖框");
            return null;
        }

        if (picked is null) return null;

        notes.Note("圖框由專案決定，本次使用「" + DisplayName(picked) + "」。");
        return Activated(picked, notes);
    }

    /// <summary>
    /// The Title Blocks on a sheet: how many there are, and what the one of them is called when
    /// there is one name to give. <see cref="ExistingSheet"/> needs both, because「沒有圖框」and
    /// 「有好幾個，叫不出是哪一個」are different things to tell a user and only the count tells them
    /// apart.
    /// </summary>
    public (string? Name, int Count) OnSheet(ViewSheet sheet)
    {
        if (sheet is null) throw new ArgumentNullException(nameof(sheet));

        var instances = Instances(sheet).ToList();
        var names = instances
            .Select(instance => DisplayName(instance.Symbol))
            .Distinct(StringComparer.Ordinal)
            .ToList();

        return (names.Count == 1 ? names[0] : null, instances.Count);
    }

    /// <summary>
    /// The layout template on the paper the sheet's own Title Block measures, or the template
    /// unchanged when there is nothing to measure. Measured off the instance already on the sheet
    /// when there is one, because that is the paper the user is looking at.
    /// </summary>
    public SheetLayoutTemplate Measure(SheetLayoutTemplate template, ViewSheet sheet, DocumentationNotes notes)
    {
        if (sheet is null) throw new ArgumentNullException(nameof(sheet));

        var instance = Instances(sheet).FirstOrDefault();
        return instance is null
            ? Unmeasured(template, "這張圖紙上沒有圖框，無法讀出紙張尺寸", notes)
            : Measure(template, instance.Symbol, notes);
    }

    /// <summary>
    /// The layout template on the paper a Title Block type measures (<c>圖紙寬度</c>／<c>圖紙高度</c>),
    /// with the reserved regions re-anchored to the measured paper
    /// (<see cref="SheetLayoutTemplate.WithMeasuredPaper"/>).
    /// </summary>
    /// <remarks>
    /// The settings' own paper is kept whenever the measurement cannot be trusted — no title block,
    /// a family without the two parameters, or paper so small the margins would leave nothing to lay
    /// out on. Laying out against a size the project does not have would put the content off the
    /// paper; laying out against the settings and saying so leaves the user something they can act on.
    /// </remarks>
    public SheetLayoutTemplate Measure(SheetLayoutTemplate template, FamilySymbol? symbol, DocumentationNotes notes)
    {
        if (template is null) throw new ArgumentNullException(nameof(template));
        if (notes is null) throw new ArgumentNullException(nameof(notes));

        if (symbol is null) return template;

        var widthMm = LengthMm(symbol, BuiltInParameter.SHEET_WIDTH);
        var heightMm = LengthMm(symbol, BuiltInParameter.SHEET_HEIGHT);

        if (widthMm is null || heightMm is null)
        {
            return Unmeasured(
                template,
                string.Format(
                    CultureInfo.InvariantCulture,
                    "圖框「{0}」沒有可讀的圖紙寬度與高度參數，無法量出紙張尺寸",
                    DisplayName(symbol)),
                notes);
        }

        // The constructor's own rule, asked before it throws: a title block this small is a family
        // that measures something other than paper, and the settings are the better guess.
        if (widthMm.Value <= template.MarginMm * 2 || heightMm.Value <= template.MarginMm * 2)
        {
            return Unmeasured(
                template,
                string.Format(
                    CultureInfo.InvariantCulture,
                    "圖框「{0}」量出的紙張只有 {1:0.#} × {2:0.#} mm，扣掉 {3:0.#} mm 留白之後沒有空間可以排版",
                    DisplayName(symbol),
                    widthMm.Value,
                    heightMm.Value,
                    template.MarginMm),
                notes);
        }

        var measured = template.WithMeasuredPaper(widthMm.Value, heightMm.Value);

        // Asked after the reserved regions have been re-anchored, not just of the margins: a strip
        // keeps its millimetres on smaller paper (WithMeasuredPaper), so a 170 mm title block strip
        // takes the whole of a 150 mm sheet and leaves nowhere to lay out. Caught here the run falls
        // back to the settings and says why; left to SheetLayout it becomes a blocking 無可用版面
        // region on a paper size the user never chose.
        if (measured.ContentRegion.IsEmpty)
        {
            return Unmeasured(
                template,
                string.Format(
                    CultureInfo.InvariantCulture,
                    "圖框「{0}」量出的紙張是 {1:0.#} × {2:0.#} mm，扣掉留白與 {3} 處圖框保留區之後沒有空間可以排版",
                    DisplayName(symbol),
                    widthMm.Value,
                    heightMm.Value,
                    measured.ReservedRegions.Count),
                notes);
        }

        notes.Note(string.Format(
            CultureInfo.InvariantCulture,
            "圖紙尺寸取自圖框「{0}」：{1:0.#} × {2:0.#} mm。圖框保留區沿用設定的 {3} 處（Revit 讀不出圖框內哪一塊是標題欄），必要時請在圖說設定中調整。",
            DisplayName(symbol),
            measured.PaperWidthMm,
            measured.PaperHeightMm,
            measured.ReservedRegions.Count));

        return measured;
    }

    private static SheetLayoutTemplate Unmeasured(SheetLayoutTemplate template, string reason, DocumentationNotes notes)
    {
        notes.Manual(
            SheetTitleBlockChoice.Subject,
            reason + string.Format(
                CultureInfo.InvariantCulture,
                "，本次改用圖說設定的 {0:0.#} × {1:0.#} mm 排版",
                template.PaperWidthMm,
                template.PaperHeightMm),
            "若實際圖紙不是這個尺寸，請在圖說設定中改成正確的紙張尺寸，或改用帶有圖紙尺寸參數的圖框");

        return template;
    }

    /// <summary>
    /// Revit will not place a type that has never been used, so the symbol is activated before the
    /// sheet is created with it. Needs an open transaction, which the caller already has.
    /// </summary>
    private static FamilySymbol Activated(FamilySymbol symbol, DocumentationNotes notes)
    {
        try
        {
            if (!symbol.IsActive) symbol.Activate();
        }
        catch (Autodesk.Revit.Exceptions.ApplicationException exception)
        {
            notes.Note("圖框「" + DisplayName(symbol) + "」無法啟用：" + exception.Message);
        }

        return symbol;
    }

    private static double? LengthMm(FamilySymbol symbol, BuiltInParameter parameter)
    {
        var found = symbol.get_Parameter(parameter);
        if (found is null || !found.HasValue || found.StorageType != StorageType.Double) return null;

        var feet = found.AsDouble();
        if (double.IsNaN(feet) || double.IsInfinity(feet) || feet <= 0) return null;

        return PlanUnits.FeetToMillimeters(feet);
    }

    /// <summary>
    /// How a Title Block type is named wherever this tool prints or matches one: 「家族名 : 類型名」,
    /// Revit's own spelling.
    /// </summary>
    private static string DisplayName(FamilySymbol symbol) => symbol.FamilyName + " : " + symbol.Name;

    private IEnumerable<FamilySymbol> Symbols() => new FilteredElementCollector(_document)
        .OfCategory(BuiltInCategory.OST_TitleBlocks)
        .WhereElementIsElementType()
        .OfClass(typeof(FamilySymbol))
        .Cast<FamilySymbol>()
        .OrderBy(DisplayName, StringComparer.Ordinal);

    private IEnumerable<FamilyInstance> Instances(ViewSheet sheet) => new FilteredElementCollector(_document, sheet.Id)
        .OfCategory(BuiltInCategory.OST_TitleBlocks)
        .WhereElementIsNotElementType()
        .OfClass(typeof(FamilyInstance))
        .Cast<FamilyInstance>()
        .OrderBy(instance => instance.Id.Value);
}
