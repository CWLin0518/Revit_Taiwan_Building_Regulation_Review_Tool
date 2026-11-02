using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using BuildingRegulationReview.Application.WriteBack;

namespace BuildingRegulationReview.Application.Documentation;

/// <summary>
/// What a re-run does to the sheet and to one viewport on it (spec 12.3「既有 Sheet 預設更新受管理
/// 內容，而非重新建立」, spec 12.4「每個有效工作包可產生或更新一張 Sheet」).
/// </summary>
/// <remarks>
/// A plan of its own with a change enum of its own, as <see cref="LegendChange"/> and
/// <c>ColorSchemeChange</c> already are. The three say the same four words for different things, and
/// folding them into one enum would tie three plans' vocabularies together for nothing.
/// </remarks>
public enum SheetChange
{
    /// <summary>The package has no sheet yet, or the one it had is gone or is not the tool's.</summary>
    Create,

    /// <summary>The sheet is there and something on it changes.</summary>
    Update,

    /// <summary>Already exactly this — what a second run with no new results reports.</summary>
    Unchanged,

    /// <summary>
    /// A viewport of the tool's own that is no longer wanted. Never used for the sheet itself: the
    /// tool does not delete a sheet, which is a drawing somebody may have issued.
    /// </summary>
    Remove
}

public static class SheetChangeText
{
    public static string Describe(SheetChange change) => change switch
    {
        SheetChange.Create => "新增",
        SheetChange.Update => "更新",
        SheetChange.Unchanged => "不變",
        SheetChange.Remove => "刪除",
        _ => throw new ArgumentOutOfRangeException(nameof(change))
    };
}

/// <summary>A viewport already on the sheet, as the adapter read it back.</summary>
/// <remarks>
/// Matched to a slot by the UniqueId of the view it shows, not by a key stored in the document:
/// Revit allows a view on one sheet only and once on it, so the view is the one identity a viewport
/// cannot be given twice. <see cref="SheetSlotRequest.Key"/> identifies the slot, not the viewport.
/// </remarks>
public sealed class ExistingViewport
{
    public ExistingViewport(string viewUniqueId, string viewName, SheetRegion region, bool isManaged)
    {
        if (string.IsNullOrWhiteSpace(viewUniqueId)) throw new ArgumentException("A viewport is identified by the view it shows.", nameof(viewUniqueId));
        if (string.IsNullOrWhiteSpace(viewName)) throw new ArgumentException("A viewport's view has a name.", nameof(viewName));

        ViewUniqueId = viewUniqueId.Trim();
        ViewName = viewName.Trim();
        Region = region;
        IsManaged = isManaged;
    }

    public string ViewUniqueId { get; }

    /// <summary>What the view is called now, which is what an error message calls it.</summary>
    public string ViewName { get; }

    /// <summary>
    /// The box it occupies on the paper. Only its centre is compared against a slot — the box's size
    /// comes from the view's scale and crop, which this layer does not set.
    /// </summary>
    public SheetRegion Region { get; }

    /// <summary>
    /// Whether this viewport is the tool's own (<see cref="ManagedOutputKind.Sheet"/>'s sheet, read
    /// from the managed mark or the package's own record). It decides one thing only: whether a
    /// leftover may be deleted.
    /// </summary>
    public bool IsManaged { get; }

    public override string ToString() => ViewName + "（" + ViewUniqueId + "）";
}

/// <summary>The sheet this package already has, as the adapter read it back.</summary>
public sealed class ExistingSheet
{
    public ExistingSheet(
        string uniqueId,
        string name,
        string number,
        bool isManaged,
        string? titleBlockName = null,
        IEnumerable<ExistingViewport>? viewports = null,
        int? titleBlockCount = null)
    {
        if (string.IsNullOrWhiteSpace(uniqueId)) throw new ArgumentException("A sheet is identified by its UniqueId.", nameof(uniqueId));
        if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("A sheet has a name.", nameof(name));
        if (string.IsNullOrWhiteSpace(number)) throw new ArgumentException("A sheet has a number.", nameof(number));
        if (titleBlockCount < 0) throw new ArgumentOutOfRangeException(nameof(titleBlockCount), "A sheet cannot hold a negative number of title blocks.");

        UniqueId = uniqueId.Trim();
        Name = name.Trim();
        Number = number.Trim();
        IsManaged = isManaged;
        TitleBlockName = string.IsNullOrWhiteSpace(titleBlockName) ? null : titleBlockName!.Trim();
        TitleBlockCount = titleBlockCount ?? (TitleBlockName is null ? 0 : 1);

        var byView = new List<ExistingViewport>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var viewport in (viewports ?? Array.Empty<ExistingViewport>()).Where(viewport => viewport is not null))
            if (seen.Add(viewport.ViewUniqueId)) byView.Add(viewport);

        Viewports = new ReadOnlyCollection<ExistingViewport>(byView);
    }

    public string UniqueId { get; }

    /// <summary>
    /// What it is called now, which is what it stays called. The tool names a sheet when it creates
    /// one and never renames it afterwards — a sheet somebody retitled is one they meant to retitle
    /// (ARCHITECTURE §6.2.4). Found by UniqueId rather than by name, which is what keeps a renamed
    /// sheet findable at all (spec 10.5 item 5's 用唯一識別防止名稱變更造成失聯).
    /// </summary>
    public string Name { get; }

    /// <summary>Its sheet number, which it also keeps.</summary>
    public string Number { get; }

    /// <summary>
    /// Whether this sheet carries the tool's <see cref="ManagedOutputKind.Sheet"/> mark. A sheet the
    /// package's record points at but that is not the tool's is not rewritten: that is the whole
    /// reason the mark exists beside <c>ReviewPackage.SheetUniqueId</c>.
    /// </summary>
    public bool IsManaged { get; }

    /// <summary>
    /// The title block it has now, or null for both of the two different things that can mean:
    /// the sheet has none, and the sheet has several so no single name is its.
    /// <see cref="TitleBlockCount"/> is what tells them apart, and they are not the same thing to
    /// say to a user — telling somebody a sheet has no title block when it has two sends them to
    /// add a third.
    /// </summary>
    public string? TitleBlockName { get; }

    /// <summary>
    /// How many title block instances the sheet carries. Zero and <see cref="TitleBlockName"/> null
    /// is a sheet with no title block; more than one with the name null is a sheet the tool will not
    /// guess about. Either way the sheet keeps what it has — a title block is chosen when a sheet is
    /// created — and the difference is only in what the user is told.
    /// </summary>
    public int TitleBlockCount { get; }

    /// <summary>Everything already placed on it, the tool's own and everybody else's.</summary>
    public IReadOnlyList<ExistingViewport> Viewports { get; }

    public override string ToString() => Number + " " + Name + "（" + UniqueId + "）";
}

/// <summary>What happens to the sheet itself.</summary>
public sealed class SheetStep
{
    public SheetStep(
        SheetChange change,
        string name,
        string number,
        string? uniqueId = null,
        string? titleBlockTypeName = null)
    {
        if (!Enum.IsDefined(typeof(SheetChange), change)) throw new ArgumentOutOfRangeException(nameof(change));
        if (change == SheetChange.Remove) throw new ArgumentOutOfRangeException(nameof(change), "The tool never deletes a sheet.");
        if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("A sheet step needs a name.", nameof(name));
        if (string.IsNullOrWhiteSpace(number)) throw new ArgumentException("A sheet step needs a sheet number.", nameof(number));

        var id = uniqueId?.Trim();
        var titleBlock = titleBlockTypeName?.Trim();

        if (change == SheetChange.Create)
        {
            if (!string.IsNullOrEmpty(id))
                throw new ArgumentException("A sheet that does not exist yet has no UniqueId.", nameof(uniqueId));
        }
        else
        {
            if (string.IsNullOrEmpty(id))
                throw new ArgumentException($"A {change} step is about a sheet that exists, so it needs its UniqueId.", nameof(uniqueId));

            // The title block is chosen at the moment of creation and never afterwards: swapping the
            // title block of a sheet somebody has already issued is not an update of managed
            // content. A mismatch is a ManualAction instead (SheetAssemblyPlan).
            if (!string.IsNullOrEmpty(titleBlock))
                throw new ArgumentException("An existing sheet keeps the title block it has.", nameof(titleBlockTypeName));
        }

        Change = change;
        Name = name.Trim();
        Number = number.Trim();
        UniqueId = string.IsNullOrEmpty(id) ? null : id;
        TitleBlockTypeName = string.IsNullOrEmpty(titleBlock) ? null : titleBlock;
    }

    public SheetChange Change { get; }

    /// <summary>The name to create it with, or the name it already has.</summary>
    public string Name { get; }

    /// <summary>The sheet number to create it with, or the one it already has.</summary>
    public string Number { get; }

    /// <summary>Which sheet this is about; null only on <see cref="SheetChange.Create"/>.</summary>
    public string? UniqueId { get; }

    /// <summary>
    /// The title block to create the sheet with (<see cref="SheetTitleBlockChoice.TypeName"/>); null
    /// when the adapter picks, when the project has none, and always on an existing sheet.
    /// </summary>
    public string? TitleBlockTypeName { get; }

    public string Description => string.Format(
        CultureInfo.InvariantCulture,
        "圖紙「{0}」（圖號 {1}）",
        Name,
        Number);

    public string Text => SheetChangeText.Describe(Change) + " " + Description;

    public override string ToString() => Text;
}

/// <summary>What happens to one viewport on the sheet.</summary>
public sealed class ViewportStep
{
    public ViewportStep(
        SheetChange change,
        string label,
        SheetRegion region,
        string? slotKey = null,
        string? viewUniqueId = null)
    {
        if (!Enum.IsDefined(typeof(SheetChange), change)) throw new ArgumentOutOfRangeException(nameof(change));
        if (string.IsNullOrWhiteSpace(label)) throw new ArgumentException("A viewport step needs a label.", nameof(label));

        var key = slotKey?.Trim();
        var view = viewUniqueId?.Trim();

        if (change == SheetChange.Remove)
        {
            if (!string.IsNullOrEmpty(key))
                throw new ArgumentException("A viewport being removed is one no slot asked for.", nameof(slotKey));
            if (string.IsNullOrEmpty(view))
                throw new ArgumentException("A viewport being removed exists, so the view it shows is known.", nameof(viewUniqueId));
        }
        else
        {
            if (string.IsNullOrEmpty(key))
                throw new ArgumentException($"A {change} step is about a slot on the sheet, so it needs the slot key.", nameof(slotKey));

            // Create is the one step that may not know its view yet: the same run creates the legend
            // and places it, and the adapter fills the UniqueId in once it has created the view —
            // exactly as LegendUpdateStep.Create leaves it null.
            if (change != SheetChange.Create && string.IsNullOrEmpty(view))
                throw new ArgumentException($"A {change} step is about a viewport that exists, so it needs the view's UniqueId.", nameof(viewUniqueId));
        }

        Change = change;
        Label = label.Trim();
        Region = region;
        SlotKey = string.IsNullOrEmpty(key) ? null : key;
        ViewUniqueId = string.IsNullOrEmpty(view) ? null : view;
    }

    public SheetChange Change { get; }

    /// <summary>What the preview calls it: the slot's label, or the view's name on a removal.</summary>
    public string Label { get; }

    /// <summary>
    /// The paper it is given — the layout's slot, whose centre is where the viewport goes. On a
    /// removal, where the viewport was.
    /// </summary>
    public SheetRegion Region { get; }

    /// <summary>Which slot this fills; null only on <see cref="SheetChange.Remove"/>.</summary>
    public string? SlotKey { get; }

    /// <summary>
    /// The view that goes in it; null only when this run creates that view too, in which case the
    /// adapter fills it in after creating it.
    /// </summary>
    public string? ViewUniqueId { get; }

    /// <summary>The point Revit places a viewport at: a viewport is positioned by its centre.</summary>
    public double CenterXMm => Region.CenterXMm;
    public double CenterYMm => Region.CenterYMm;

    /// <summary>
    /// What this step is about, without saying what happens to it — the half a result line needs,
    /// which says what happened in its own words (<see cref="SheetAssemblyResultItem"/>).
    /// </summary>
    public string Description => "視埠「" + Label + "」";

    public string Text => SheetChangeText.Describe(Change) + " " + Description;

    public override string ToString() => Text;
}

/// <summary>
/// The difference between the sheet this run wants and the sheet the package already has
/// (spec 12.3, spec 12.4「每個有效工作包可產生或更新一張 Sheet」). Pure data, the same shape as
/// <see cref="LegendUpdatePlan"/>: the adapter turns the steps into create／move／delete calls, so
/// the rules about what may be rewritten and what may be deleted are testable with no document open.
/// </summary>
/// <remarks>
/// <para>
/// Three identities do three different jobs here, and keeping them apart is most of this class.
/// <c>ReviewPackage.SheetUniqueId</c> says <em>which</em> sheet is this package's; the managed mark
/// says whether that sheet is <em>the tool's</em> (ARCHITECTURE §6.2.3) — a sheet the record points
/// at but that the tool did not make is left alone and a new one is created, because the record can
/// be stale while somebody else's drawing sits at that id. A viewport, finally, is matched to a slot
/// by the UniqueId of the view it shows, never by a key written into the document.
/// </para>
/// <para>
/// Where a viewport goes was already decided by <see cref="SheetLayout.Arrange"/>, which is where a
/// position the user moved is kept (spec 12.3「若人工移動過 Viewport，更新時應保留位置」). So this
/// class does not ask whether the user moved anything: it compares where the layout says the
/// viewport belongs with where it is, and a kept manual position comes out
/// <see cref="SheetChange.Unchanged"/> on its own.
/// </para>
/// <para>
/// Only the tool's own viewports are deleted. One somebody else placed is not touched at all — but
/// when it covers paper this run is using, it is reported, because
/// <see cref="SheetLayout.Inspect"/> can only see this run's own slots.
/// </para>
/// </remarks>
public sealed class SheetAssemblyPlan
{
    private readonly string? _rememberedUniqueId;

    private SheetAssemblyPlan(
        SheetLayout layout,
        SheetStep? sheet,
        IEnumerable<ViewportStep> viewportSteps,
        IEnumerable<ManualAction> manualActions,
        string? forgottenSheetUniqueId,
        string? rememberedUniqueId,
        bool blockedByLayout)
    {
        Layout = layout;
        Sheet = sheet;
        ViewportSteps = new ReadOnlyCollection<ViewportStep>(viewportSteps.ToList());
        ManualActions = new ReadOnlyCollection<ManualAction>(manualActions.ToList());
        ForgottenSheetUniqueId = forgottenSheetUniqueId;
        _rememberedUniqueId = rememberedUniqueId;
        BlockedByLayout = blockedByLayout;
    }

    /// <summary>
    /// The layout this plan is for, carrying what only this class could find out: a viewport of
    /// somebody else's that this run's content would cover (spec 12.4「互相重疊」). The preview and
    /// the sheet builder read their issues from here rather than from the layout passed in, so they
    /// cannot disagree about what collides.
    /// </summary>
    public SheetLayout Layout { get; }

    /// <summary>What happens to the sheet; null only when <see cref="BlockedByLayout"/>.</summary>
    public SheetStep? Sheet { get; }

    /// <summary>
    /// The viewports: this run's slots in layout order, then the tool's own leftovers to remove.
    /// </summary>
    public IReadOnlyList<ViewportStep> ViewportSteps { get; }

    public IReadOnlyList<ManualAction> ManualActions { get; }

    /// <summary>
    /// The sheet UniqueId the package remembers but must stop remembering: the sheet was deleted, or
    /// it turned out not to be the tool's. Not a warning in the first case — the sheet is simply
    /// created again; the second case has a <see cref="ManualActions"/> entry of its own.
    /// </summary>
    public string? ForgottenSheetUniqueId { get; }

    /// <summary>
    /// True when the layout has something that must be dealt with first (overlap, off the paper,
    /// content that will not fit, a view Revit refuses to place), so nothing is planned at all.
    /// </summary>
    /// <remarks>
    /// The reasons are in <see cref="Layout"/>'s own issues, each with its 處理建議, which is where
    /// the user can act on them; repeating them here would say the same sentence twice. What this
    /// flag owes is <see cref="IsEmpty"/>: a blocked plan has no steps, and "no steps" must not read
    /// as "the project already says the right thing".
    /// </remarks>
    public bool BlockedByLayout { get; }

    public int CountOf(SheetChange change) => ViewportSteps.Count(step => step.Change == change);

    /// <summary>
    /// True when the project already holds exactly this sheet and there is nothing to say about it —
    /// the one case a caller may report nothing at all. A blocked plan is never empty, and neither is
    /// one carrying a <see cref="ManualActions"/> entry: both have no steps to show, and a caller
    /// that took that for "nothing to do" would print no sheet and no word about why.
    /// </summary>
    /// <remarks>
    /// <see cref="BlockedByLayout"/> and the null <see cref="Sheet"/> say the same thing today — a
    /// blocked plan has no sheet step — so neither test alone can prove the other is needed. Both
    /// are kept on purpose: the flag states the rule this property owes
    /// (P4-T03 A-3「沒有步驟不得被讀成專案已經是對的」) rather than leaving it to a null check that is
    /// only there to keep the next line safe.
    /// </remarks>
    public bool IsEmpty =>
        !BlockedByLayout &&
        Sheet is not null &&
        Sheet.Change == SheetChange.Unchanged &&
        ViewportSteps.All(step => step.Change == SheetChange.Unchanged) &&
        ForgottenSheetUniqueId is null &&
        ManualActions.Count == 0;

    /// <summary>
    /// Whether <c>ReviewPackage.SheetUniqueId</c> has to be written back: a sheet was created, the
    /// package was pointing at something else, or it has to stop pointing at a sheet.
    /// </summary>
    public bool RequiresPackageUpdate =>
        ForgottenSheetUniqueId is not null ||
        (Sheet is not null &&
            (Sheet.Change == SheetChange.Create ||
             !string.Equals(Sheet.UniqueId, _rememberedUniqueId, StringComparison.Ordinal)));

    public string Summary
    {
        get
        {
            if (BlockedByLayout) return "圖紙排版有必須先處理的問題，這次不建立也不更新圖紙。";

            var sheet = Sheet;
            var parts = new List<string>
            {
                sheet is null
                    ? "沒有要處理的圖紙"
                    : sheet.Change switch
                    {
                        SheetChange.Create => "建立" + sheet.Description,
                        SheetChange.Update => "更新" + sheet.Description + "的內容",
                        _ => sheet.Description + "內容未變更"
                    }
            };

            AppendCount(parts, "新增視埠 {0} 個", CountOf(SheetChange.Create));
            AppendCount(parts, "移動視埠 {0} 個", CountOf(SheetChange.Update));
            AppendCount(parts, "刪除多餘的視埠 {0} 個", CountOf(SheetChange.Remove));

            if (ForgottenSheetUniqueId is not null)
                parts.Add("工作包記得的圖紙已不存在或不屬於本工具，改記這一次的圖紙");
            AppendCount(parts, "需人工處理 {0} 項", ManualActions.Count);

            // Said to be a plan, because this sentence is carried into the result's 註記 and read
            // there beside steps that did happen (驗證清單 C-33): 「建立圖紙…」on its own is read as
            // a thing that was done, and a run that was undone would be describing outputs the user
            // cannot find. The blocked wording above already says what it is and keeps its own voice.
            return "本次計畫：" + string.Join("、", parts) + "。";
        }
    }

    public override string ToString() => Summary;

    private static void AppendCount(List<string> parts, string format, int count)
    {
        if (count > 0) parts.Add(string.Format(CultureInfo.InvariantCulture, format, count));
    }

    /// <summary>
    /// Works out what has to change.
    /// </summary>
    /// <param name="layout">
    /// The sheet laid out, with manual positions already applied by
    /// <see cref="SheetLayout.Arrange"/> and with whatever only the adapter knows already reported
    /// into it (a view Revit will not place, a view already on another sheet — spec 12.4).
    /// </param>
    /// <param name="defaultName">
    /// What to call the sheet if it has to be created — <see cref="ReviewOutputNaming.Sheet"/>. Used
    /// then and only then: an existing sheet keeps the name it has, even a renamed one.
    /// </param>
    /// <param name="defaultNumber">
    /// The sheet number to create it with — <see cref="ReviewOutputNaming.SheetNumber"/>. Revit
    /// refuses a duplicate number outright, which is what <paramref name="isNumberTaken"/> is for.
    /// </param>
    /// <param name="viewUniqueIds">
    /// Which view fills which slot, keyed by <see cref="SheetSlotRequest.Key"/>. A slot left out —
    /// or mapped to nothing — is one whose view this same run creates, so it has no UniqueId yet and
    /// the adapter fills it in after creating the view.
    /// </param>
    /// <param name="rememberedSheetUniqueId"><c>ReviewPackage.SheetUniqueId</c>.</param>
    /// <param name="existing">
    /// The sheet the adapter identified as this package's — found by the remembered id, or by the
    /// managed mark when the record is stale — with everything placed on it. Null when there is none.
    /// </param>
    /// <param name="titleBlock">
    /// Which title block a new sheet is created with (<see cref="SheetTitleBlockChoice"/>). Its own
    /// <see cref="SheetTitleBlockChoice.Warnings"/> are not copied into
    /// <see cref="ManualActions"/>: a caller shows both lists together, never one alone, exactly as
    /// <see cref="LegendTemplateChoice"/> and <see cref="LegendUpdatePlan"/> already require.
    /// </param>
    /// <param name="isNameTaken">
    /// Whether a sheet name is already used, for the creation name only. Left out, it is taken as free.
    /// </param>
    /// <param name="isNumberTaken">
    /// Whether a sheet number is already used, for the creation number only. Left out, it is taken
    /// as free — which Revit would then reject, so a caller that can look it up passes it.
    /// </param>
    public static SheetAssemblyPlan Build(
        SheetLayout layout,
        string defaultName,
        string defaultNumber,
        IReadOnlyDictionary<string, string?>? viewUniqueIds = null,
        string? rememberedSheetUniqueId = null,
        ExistingSheet? existing = null,
        SheetTitleBlockChoice? titleBlock = null,
        Func<string, bool>? isNameTaken = null,
        Func<string, bool>? isNumberTaken = null)
    {
        if (layout is null) throw new ArgumentNullException(nameof(layout));
        if (string.IsNullOrWhiteSpace(defaultName)) throw new ArgumentException("A sheet needs a default name to be created with.", nameof(defaultName));
        if (string.IsNullOrWhiteSpace(defaultNumber)) throw new ArgumentException("A sheet needs a default number to be created with.", nameof(defaultNumber));

        var remembered = string.IsNullOrWhiteSpace(rememberedSheetUniqueId) ? null : rememberedSheetUniqueId!.Trim();
        var manual = new List<ManualAction>();

        var mine = existing;
        string? forgotten = null;

        if (mine is not null && !mine.IsManaged)
        {
            // The record can be stale — a cancelled run, a sheet somebody deleted and replaced with
            // one of their own by the same name — and rewriting whatever sits at that id is how this
            // tool would redraw somebody else's drawing (ARCHITECTURE §6.2.3).
            manual.Add(new ManualAction(
                SheetTitleBlockChoice.Subject,
                string.Format(
                    CultureInfo.InvariantCulture,
                    "圖紙「{0}」（圖號 {1}）沒有本工具的標記，可能是使用者自己建立的，或標記已被移除；本次不改寫它，改建立一張新的圖說圖紙",
                    mine.Name,
                    mine.Number),
                "若那張圖紙就是要用的圖說，請先刪除它再重新產生圖說；若它是另一份圖面，建立出來的新圖紙才是本工作包的圖說"));

            forgotten = remembered;
            mine = null;
        }
        else if (mine is null)
        {
            // Nothing found: the user deleted the sheet. Normal, and not a warning — it is created
            // again. Reported only so the package stops carrying a dead id for ever.
            forgotten = remembered;
        }
        else if (!string.Equals(mine.UniqueId, remembered, StringComparison.Ordinal))
        {
            // Found by the mark instead of by the record: the record pointed somewhere else (or
            // nowhere), so it is replaced rather than left to find a second sheet next time.
            forgotten = remembered;
        }

        if (!layout.CanBePlaced)
            return new SheetAssemblyPlan(layout, null, Array.Empty<ViewportStep>(), manual, forgotten, remembered, blockedByLayout: true);

        var wantedViews = WantedViews(layout, viewUniqueIds);
        var placed = mine is null
            ? new Dictionary<string, ExistingViewport>(StringComparer.Ordinal)
            : mine.Viewports.ToDictionary(viewport => viewport.ViewUniqueId, StringComparer.Ordinal);

        var steps = new List<ViewportStep>();
        var kept = new HashSet<string>(StringComparer.Ordinal);

        foreach (var slot in layout.Slots)
        {
            wantedViews.TryGetValue(slot.Key, out var viewId);

            if (viewId is null || !placed.TryGetValue(viewId, out var viewport))
            {
                steps.Add(new ViewportStep(SheetChange.Create, slot.Label, slot.Region, slot.Key, viewId));
                continue;
            }

            kept.Add(viewId);

            // Adopted whoever placed it: Revit allows a view on a sheet once, so a viewport of this
            // run's own view is the viewport this run has to use. The mark governs deletion, not
            // adoption — and the view is the package's own either way.
            steps.Add(new ViewportStep(
                AtSameSpot(viewport.Region, slot.Region) ? SheetChange.Unchanged : SheetChange.Update,
                slot.Label,
                slot.Region,
                slot.Key,
                viewId));
        }

        var reportedIssues = new List<SheetLayoutIssue>();

        // In the order the adapter read them, not the dictionary's: the same sheet has to produce
        // the same list of steps and the same list of issues every time it is planned.
        var leftovers = (mine?.Viewports ?? (IReadOnlyList<ExistingViewport>)Array.Empty<ExistingViewport>())
            .Where(viewport => !kept.Contains(viewport.ViewUniqueId));

        foreach (var leftover in leftovers)
        {
            if (leftover.IsManaged)
            {
                steps.Add(new ViewportStep(SheetChange.Remove, leftover.ViewName, leftover.Region, viewUniqueId: leftover.ViewUniqueId));
                continue;
            }

            foreach (var slot in layout.Slots.Where(slot => slot.Region.Overlaps(leftover.Region)))
                reportedIssues.Add(SheetLayoutIssue.ForeignViewportOverlap(
                    slot,
                    leftover.ViewName,
                    slot.Region.Intersection(leftover.Region)));
        }

        var sheetStep = mine is null
            ? new SheetStep(
                SheetChange.Create,
                ReviewOutputNaming.MakeUnique(defaultName, isNameTaken ?? (_ => false)),
                ReviewOutputNaming.MakeUnique(defaultNumber, isNumberTaken ?? (_ => false)),
                titleBlockTypeName: titleBlock?.TypeName)
            : new SheetStep(
                // The sheet itself is never rewritten — it keeps its name, its number and its title
                // block — so what Update means here is spec 12.3's 更新受管理內容: something on the
                // sheet changes. Deriving it from the viewports is what makes 不變 on the sheet row
                // worth believing.
                steps.All(step => step.Change == SheetChange.Unchanged) ? SheetChange.Unchanged : SheetChange.Update,
                mine.Name,
                mine.Number,
                mine.UniqueId);

        if (mine is not null) AppendTitleBlockMismatch(manual, mine, titleBlock);

        return new SheetAssemblyPlan(
            layout.WithReportedIssues(reportedIssues),
            sheetStep,
            steps,
            manual,
            forgotten,
            remembered,
            blockedByLayout: false);
    }

    /// <summary>
    /// The view each slot shows, with the blanks dropped. Two slots showing the same view is a
    /// caller's mistake, not a layout to plan: Revit puts a view on a sheet once.
    /// </summary>
    private static Dictionary<string, string?> WantedViews(
        SheetLayout layout,
        IReadOnlyDictionary<string, string?>? viewUniqueIds)
    {
        var wanted = new Dictionary<string, string?>(StringComparer.Ordinal);
        if (viewUniqueIds is null) return wanted;

        var byView = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var slot in layout.Slots)
        {
            if (!viewUniqueIds.TryGetValue(slot.Key, out var id) || string.IsNullOrWhiteSpace(id)) continue;

            var viewId = id!.Trim();
            if (byView.TryGetValue(viewId, out var other))
                throw new ArgumentException(
                    $"Slots '{other}' and '{slot.Key}' show the same view; Revit places a view on a sheet once.",
                    nameof(viewUniqueIds));

            byView[viewId] = slot.Key;
            wanted[slot.Key] = viewId;
        }

        return wanted;
    }

    /// <summary>
    /// Whether the viewport is already where the layout wants it. Only the centre is compared: that
    /// is the one thing a viewport's placement decides, while the box's size follows the view's
    /// scale and crop. A position the user moved was kept by <see cref="SheetLayout.Arrange"/>, so it
    /// arrives here as the wanted position and comes out unchanged without anything being asked
    /// about who moved it.
    /// </summary>
    private static bool AtSameSpot(SheetRegion viewport, SheetRegion slot) =>
        Math.Abs(viewport.CenterXMm - slot.CenterXMm) <= SheetRegion.TouchToleranceMm &&
        Math.Abs(viewport.CenterYMm - slot.CenterYMm) <= SheetRegion.TouchToleranceMm;

    /// <summary>
    /// Says so when the sheet's title block is not the one the settings ask for. The sheet keeps
    /// what it has: a title block is chosen when a sheet is created, and changing it on a sheet
    /// somebody may have issued is not an update of the content this tool manages. Only a settings
    /// name that was actually resolved is compared — with the adapter picking, or with no title block
    /// in the project at all, there is nothing to be different from.
    /// </summary>
    private static void AppendTitleBlockMismatch(List<ManualAction> manual, ExistingSheet sheet, SheetTitleBlockChoice? titleBlock)
    {
        if (titleBlock?.TypeName is null) return;
        if (string.Equals(sheet.TitleBlockName, titleBlock.TypeName, StringComparison.Ordinal)) return;

        // Three different things, and a null name is two of them: a sheet with no title block, and a
        // sheet with several whose name would be a guess (RevitTitleBlockCatalog.OnSheet). Saying
        // 沒有圖框 about the second one is advice to add one more.
        var reason = sheet.TitleBlockName is not null
            ? string.Format(
                CultureInfo.InvariantCulture,
                "既有的圖紙「{0}」（圖號 {1}）的圖框是「{3}」，與設定指定的「{2}」不同，本次沿用既有的圖框",
                sheet.Name,
                sheet.Number,
                titleBlock.TypeName,
                sheet.TitleBlockName)
            : sheet.TitleBlockCount > 1
                ? string.Format(
                    CultureInfo.InvariantCulture,
                    "既有的圖紙「{0}」（圖號 {1}）上有 {3} 個不同的圖框，本工具無法判斷哪一個才是它的圖框，因此不與設定指定的「{2}」比較，本次沿用既有的圖框",
                    sheet.Name,
                    sheet.Number,
                    titleBlock.TypeName,
                    sheet.TitleBlockCount)
                : string.Format(
                    CultureInfo.InvariantCulture,
                    "既有的圖紙「{0}」（圖號 {1}）沒有圖框，本次沿用，沒有補上設定指定的圖框「{2}」",
                    sheet.Name,
                    sheet.Number,
                    titleBlock.TypeName);

        manual.Add(new ManualAction(
            SheetTitleBlockChoice.Subject,
            reason,
            "工具只在建立圖紙的那一刻指定圖框，以免換掉使用者後來改過的圖框；要改的話請在 Revit 中自行更換那張圖紙的圖框"));
    }
}
