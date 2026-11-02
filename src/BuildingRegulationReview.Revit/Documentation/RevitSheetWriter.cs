using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Autodesk.Revit.DB;
using BuildingRegulationReview.Application.Documentation;
using BuildingRegulationReview.Application.WriteBack;
using BuildingRegulationReview.Domain.Geometry;
using BuildingRegulationReview.Domain.ReviewPackages;
using BuildingRegulationReview.Revit.WriteBack;
using RevitApplicationException = Autodesk.Revit.Exceptions.ApplicationException;

namespace BuildingRegulationReview.Revit.Documentation;

/// <summary>What looking for the package's 圖說 sheet turned up, ready for the layout and the plan.</summary>
/// <remarks>
/// Three things come out of one read, because they all come from the same viewports and must agree:
/// the sheet itself (for measuring its paper), <see cref="Existing"/> for
/// <see cref="SheetAssemblyPlan.Build"/>, and <see cref="ManualRegions"/> for
/// <see cref="SheetLayout.Arrange"/>. Reading them separately is how the preview and the sheet end
/// up disagreeing about where a viewport is.
/// </remarks>
public sealed class SheetReadback
{
    internal SheetReadback(
        ViewSheet? sheet,
        ExistingSheet? existing,
        IReadOnlyDictionary<string, SheetRegion> manualRegions)
    {
        Sheet = sheet;
        Existing = existing;
        ManualRegions = manualRegions;
    }

    /// <summary>The sheet, or null when the package has none in the project any more.</summary>
    public ViewSheet? Sheet { get; }

    /// <summary>
    /// The sheet as <see cref="SheetAssemblyPlan.Build"/> reads it. Null exactly when
    /// <see cref="Sheet"/> is.
    /// </summary>
    public ExistingSheet? Existing { get; }

    /// <summary>
    /// Where viewports sit that somebody moved, keyed by <see cref="SheetSlotRequest.Key"/> — what
    /// spec 12.3's「若人工移動過 Viewport，更新時應保留位置」needs and nothing more. A viewport still
    /// where the tool left it is deliberately not in here, or the automatic layout would never
    /// rearrange anything again (<see cref="ViewportPlacementSignature"/>).
    /// </summary>
    public IReadOnlyDictionary<string, SheetRegion> ManualRegions { get; }

    /// <summary>
    /// The sheet this run may actually put its viewports on: the one that was found, but only when
    /// it carries the tool's mark. A sheet the package's record points at but that is not the tool's
    /// is left alone and a new one is built instead (<see cref="SheetAssemblyPlan.Build"/>), so
    /// anything read off it — where a viewport sits, whether Revit would place a view on it — is
    /// about a sheet this run is not going to touch.
    /// </summary>
    /// <remarks>
    /// Here rather than at the call site because every caller would otherwise have to remember the
    /// same rule, and forgetting it is silent: <see cref="Inspect"/> would call a view already on
    /// somebody else's sheet「already on ours」and report nothing, and the run would build a sheet
    /// with every viewport failing.
    /// </remarks>
    public ViewSheet? ReusableSheet => Existing is not null && Existing.IsManaged ? Sheet : null;

    public static SheetReadback None => new SheetReadback(
        null,
        null,
        new Dictionary<string, SheetRegion>(StringComparer.Ordinal));
}

/// <summary>
/// Builds the 圖說 sheet in Revit: finds the package's sheet, reads back what is on it, and carries
/// out a <see cref="SheetAssemblyPlan"/> (spec 12.3, spec 12.4「每個有效工作包可產生或更新一張 Sheet」).
/// </summary>
/// <remarks>
/// <para>
/// This is the first place in the 圖說 phase that touches a document, and the division of labour is
/// the one the rest of the tool already uses: every decision about what may be rewritten, deleted or
/// kept was made in <see cref="SheetAssemblyPlan"/> with no Revit open, and this class does what the
/// steps say. What is genuinely only knowable here — a view Revit will not place, a view already on
/// somebody else's sheet, the paper a title block measures, where a viewport actually sits — is read
/// and handed back to those classes rather than decided here (<see cref="Inspect"/>,
/// <see cref="Read"/>, <see cref="RevitTitleBlockCatalog.Measure"/>).
/// </para>
/// <para>
/// Sheet coordinates are feet in Revit and millimetres in the layout, so the conversion happens here
/// and only here (AGENT.md §3「計算在 Revit 邊界用 internal feet，顯示與輸入才換成公制」).
/// </para>
/// <para>
/// <see cref="Assemble"/> owns its transactions, so <c>dryRun</c> can be honoured by rolling the
/// group back: a preview leaves the project exactly as it was, which is what the MCP tools promise.
/// </para>
/// </remarks>
public sealed class RevitSheetWriter
{
    private readonly Document _document;
    private readonly RevitTitleBlockCatalog _titleBlocks;

    public RevitSheetWriter(Document document)
    {
        _document = document ?? throw new ArgumentNullException(nameof(document));
        _titleBlocks = new RevitTitleBlockCatalog(_document);
    }

    public RevitTitleBlockCatalog TitleBlocks => _titleBlocks;

    /// <summary>
    /// Whether a sheet name is already used, for <see cref="SheetAssemblyPlan.Build"/>'s
    /// <c>isNameTaken</c>. Case-insensitive, as Revit's own uniqueness rule is.
    /// </summary>
    public bool IsSheetNameTaken(string name) => !string.IsNullOrWhiteSpace(name) && Sheets()
        .Any(sheet => string.Equals(sheet.Name, name, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Whether a sheet number is already used, for <see cref="SheetAssemblyPlan.Build"/>'s
    /// <c>isNumberTaken</c>.
    /// </summary>
    /// <remarks>
    /// Revit refuses a duplicate sheet number outright, so a plan built without this probe is a plan
    /// that fails inside the assembly transaction on the second storey of the same prefix — the one
    /// case this tool is certain to meet.
    /// </remarks>
    public bool IsSheetNumberTaken(string number) => !string.IsNullOrWhiteSpace(number) && Sheets()
        .Any(sheet => string.Equals(sheet.SheetNumber, number, StringComparison.OrdinalIgnoreCase));

    private IEnumerable<ViewSheet> Sheets() => new FilteredElementCollector(_document)
        .OfClass(typeof(ViewSheet))
        .Cast<ViewSheet>();

    // ---- reading back --------------------------------------------------------------------------

    /// <summary>
    /// Finds this package's sheet and reads everything on it. Needs no transaction.
    /// </summary>
    /// <param name="package">
    /// Its <c>SheetUniqueId</c> is tried first — that is the record of「which sheet is this
    /// package's」. A record that resolves to nothing, or to something that is not a sheet, falls
    /// back to the ownership mark, so a package whose record went stale finds its own sheet again
    /// instead of building a second one (ARCHITECTURE §6.2.4).
    /// </param>
    /// <param name="viewsBySlotKey">
    /// Which view this run means to put in which slot. Required, not optional: it is the only thing
    /// that says which slot a viewport on the sheet belongs to this time round, and without it
    /// <see cref="SheetReadback.ManualRegions"/> comes back empty — so every position the user
    /// arranged would be rearranged, which is the one way of being wrong that loses work
    /// (<see cref="ViewportPlacementSignature"/>).
    /// </param>
    /// <param name="notes">
    /// Where the read says what it kept without knowing who chose it. Taken as a parameter because
    /// this runs before there is a plan, and therefore before there is a
    /// <see cref="SheetAssemblyResult.Builder"/> to say it to (<see cref="DocumentationNotes"/>).
    /// </param>
    public SheetReadback Read(
        ReviewPackage package,
        IReadOnlyDictionary<string, ElementId> viewsBySlotKey,
        DocumentationNotes notes)
    {
        if (package is null) throw new ArgumentNullException(nameof(package));
        if (viewsBySlotKey is null) throw new ArgumentNullException(nameof(viewsBySlotKey));
        if (notes is null) throw new ArgumentNullException(nameof(notes));

        var sheet = Resolve(package.SheetUniqueId) ?? Owned(package.PackageId);
        if (sheet is null) return SheetReadback.None;

        var sheetIsOurs = IsOurs(sheet, package.PackageId, out _);
        var slotsByView = SlotsByViewUniqueId(viewsBySlotKey);
        var viewports = new List<ExistingViewport>();
        var manual = new Dictionary<string, SheetRegion>(StringComparer.Ordinal);
        var unrecorded = new List<string>();

        foreach (var viewport in ViewportsOn(sheet))
        {
            if (!(_document.GetElement(viewport.ViewId) is View view)) continue;

            var region = RegionOf(viewport);
            var ours = IsOurs(viewport, package.PackageId, out var signature);
            viewports.Add(new ExistingViewport(view.UniqueId, view.Name, region, ours));

            // Positions are only carried over from a sheet this run will reuse. A sheet without the
            // tool's mark is not rewritten — the plan builds a new one — so arranging the new
            // sheet's content around where things sit on somebody else's drawing would be laying out
            // against a sheet nobody asked about (SheetReadback.ReusableSheet).
            if (!sheetIsOurs) continue;

            // The slot is this run's, never the record's. The record says where the tool last put
            // this view and under which slot key, which answers「was it moved」; which slot it is in
            // now is only knowable from this run's own layout, and keying by the record would pin a
            // slot to the position of a viewport that has since been given a different slot — or
            // deleted.
            if (!slotsByView.TryGetValue(view.UniqueId, out var slotKey)) continue;

            var recorded = ViewportPlacementSignature.TryParse(signature, out _, out _, out _);
            if (recorded && !ViewportPlacementSignature.IsManualPosition(signature, region.CenterXMm, region.CenterYMm))
                continue;

            manual[slotKey] = region;
            if (!recorded) unrecorded.Add(view.Name);
        }

        if (unrecorded.Count > 0)
        {
            notes.Note(string.Format(
                CultureInfo.InvariantCulture,
                "圖紙上有 {0} 個視埠（{1}）沒有本工具的位置記錄，本次沿用它們現在的位置。若要讓工具重新安排，請選「重新排版」。",
                unrecorded.Count,
                DocumentationNotes.Abbreviate(unrecorded)));
        }

        var titleBlock = _titleBlocks.OnSheet(sheet);

        return new SheetReadback(
            sheet,
            new ExistingSheet(
                sheet.UniqueId,
                sheet.Name,
                sheet.SheetNumber,
                sheetIsOurs,
                titleBlock.Name,
                viewports,
                titleBlock.Count),
            manual);
    }

    /// <summary>
    /// The two problems spec 12.4 names that only a document can answer — 視圖不可放置 and
    /// 已在其他圖紙 — for the views this run means to place, ready for
    /// <see cref="SheetLayout.WithReportedIssues"/>.
    /// </summary>
    /// <remarks>
    /// Asked of Revit itself (<see cref="Viewport.CanAddViewToSheet"/>) whenever there is a sheet to
    /// ask about, because Revit's rule is the one that decides. Legend views are the reason the
    /// question is asked that way round rather than by counting sheets: a Legend may be placed on
    /// any number of sheets, so「already on another sheet」is not an error for one.
    /// </remarks>
    /// <param name="readback">
    /// What <see cref="Read"/> found. The sheet the questions are asked against is
    /// <see cref="SheetReadback.ReusableSheet"/>, not <see cref="SheetReadback.Sheet"/>: a sheet
    /// without the tool's mark is one the plan will replace with a new one, so a view sitting on it
    /// is a view on <em>another</em> sheet and has to be reported as one.
    /// </param>
    public IReadOnlyList<SheetLayoutIssue> Inspect(
        SheetLayout layout,
        IReadOnlyDictionary<string, ElementId> viewsBySlotKey,
        SheetReadback readback)
    {
        if (layout is null) throw new ArgumentNullException(nameof(layout));
        if (viewsBySlotKey is null) throw new ArgumentNullException(nameof(viewsBySlotKey));
        if (readback is null) throw new ArgumentNullException(nameof(readback));

        var issues = new List<SheetLayoutIssue>();
        var ownSheet = readback.ReusableSheet;

        // One pass over the project's viewports, not one per slot: the question is asked of every
        // slot and the answer comes from the same collector each time.
        var holdersByView = SheetsByViewId();

        foreach (var slot in layout.Slots)
        {
            if (!viewsBySlotKey.TryGetValue(slot.Key, out var viewId) || viewId == ElementId.InvalidElementId) continue;
            if (!(_document.GetElement(viewId) is View view)) continue;

            var holders = holdersByView.TryGetValue(viewId, out var found) ? found : new List<ElementId>();
            var elsewhere = holders.Where(id => ownSheet is null || id != ownSheet.Id).ToList();
            var onOwnSheet = ownSheet is not null && holders.Contains(ownSheet.Id);

            if (elsewhere.Count > 0 && view.ViewType != ViewType.Legend)
            {
                issues.Add(AlreadyPlaced(slot, view, elsewhere[0]));
                continue;
            }

            // Already on our own sheet: that viewport is the one this run uses, so there is nothing
            // to add and nothing to complain about. Asking Revit would say "no" for that very reason.
            if (onOwnSheet) continue;

            if (!CanPlace(view, ownSheet)) issues.Add(NotPlaceable(slot, view));
        }

        return issues;
    }

    // ---- assembling ---------------------------------------------------------------------------

    /// <summary>
    /// Carries out the plan. Owns its own transaction group, so it must <em>not</em> be called inside
    /// one that the caller intends to keep open; <paramref name="dryRun"/> rolls everything back and
    /// reports what would have happened.
    /// </summary>
    /// <param name="plan">
    /// Built from the layout, the title block choice and <see cref="Read"/>'s
    /// <see cref="SheetReadback.Existing"/>.
    /// </param>
    /// <param name="packageId">Whose sheet this is; it goes into every mark this run writes.</param>
    /// <param name="titleBlock">
    /// Which title block a new sheet is created with. Its own
    /// <see cref="SheetTitleBlockChoice.Warnings"/> are added to the result here, because the plan
    /// deliberately does not copy them and the two lists have to be shown together
    /// (ARCHITECTURE §6.2.3).
    /// </param>
    /// <param name="viewsBySlotKey">
    /// The view to put in each slot. A step whose view this same run created arrives with no
    /// UniqueId, and this is where it is filled in.
    /// </param>
    /// <param name="readback">
    /// What <see cref="Read"/> found, so the sheet is not looked up twice;
    /// <see cref="SheetReadback.ReusableSheet"/> is the only sheet an update step is allowed to
    /// reuse. Null is fine — an update step carries the UniqueId to find it by.
    /// </param>
    /// <param name="carried">
    /// What measuring the paper and reading the sheet had to say
    /// (<see cref="DocumentationNotes"/>). Those steps run before a plan can be built, so the result
    /// is the first place their notes can appear and this is the only way in; left out, the user is
    /// never told which paper size the run fell back to or whose viewport positions it kept.
    /// </param>
    public SheetAssemblyResult Assemble(
        SheetAssemblyPlan plan,
        Guid packageId,
        SheetTitleBlockChoice? titleBlock,
        IReadOnlyDictionary<string, ElementId>? viewsBySlotKey = null,
        SheetReadback? readback = null,
        DocumentationNotes? carried = null,
        bool dryRun = false)
    {
        if (plan is null) throw new ArgumentNullException(nameof(plan));

        var log = new SheetAssemblyResult.Builder(packageId, plan, carried);
        if (titleBlock is not null) foreach (var warning in titleBlock.Warnings) log.Manual(warning);

        // 驗證清單 C-36: a stop carries the caller's dryRun with it. Nothing was touched either way,
        // but a preview that came back saying it was not one reads like a real run that failed, and
        // the caller cannot tell the two apart from the result alone.
        if (plan.BlockedByLayout)
            return log.Stopped("圖紙排版有必須先處理的問題，詳見下面的排版問題清單", dryRun);

        var views = viewsBySlotKey ?? new Dictionary<string, ElementId>(StringComparer.Ordinal);

        using (var group = new TransactionGroup(_document, "組裝防火檢討圖說圖紙"))
        {
            group.Start();
            try
            {
                ViewSheet? sheet;
                SheetLayout? measuredLayout = null;
                using (var transaction = new Transaction(_document, "建立或更新圖說圖紙"))
                {
                    transaction.Start();
                    sheet = EnsureSheet(plan, packageId, titleBlock, readback?.ReusableSheet, log);
                    if (sheet is null)
                    {
                        transaction.RollBack();
                        group.RollBack();
                        return log.Stopped("找不到也無法建立這個工作包的圖說圖紙", dryRun);
                    }

                    if (transaction.Commit() != TransactionStatus.Committed)
                    {
                        group.RollBack();
                        return log.RolledBack("Revit 無法提交圖紙的建立或更新。");
                    }
                }

                using (var transaction = new Transaction(_document, "排列圖說圖紙上的視埠"))
                {
                    transaction.Start();

                    // The scale is settled before anything is placed, and the sheet is measured
                    // after: a viewport's size is its view's extent divided by the view's scale, so
                    // placing one decides where the drawing sits and nothing about how big it comes
                    // out (ViewScaleFit, 驗證清單 C-26).
                    Rescale(plan, views, log);
                    Viewports(plan, sheet, packageId, views, log);
                    measuredLayout = Measure(plan, sheet, views);
                    log.Measured(measuredLayout);

                    if (transaction.Commit() != TransactionStatus.Committed)
                    {
                        group.RollBack();
                        return log.RolledBack("Revit 無法提交視埠的排列。");
                    }
                }

                if (dryRun)
                {
                    // Nothing of a preview may survive it, the sheet included: the user asked what
                    // would happen, not for a sheet they then have to delete. A preview that
                    // measured a blocked arrangement still comes back as a preview — the answer to
                    // 「會發生什麼事」 is in the measurement it carries, and the caller is what turns
                    // that into 「正式產生會停下來」 (驗證清單 C-32).
                    group.RollBack();
                    return log.Preview();
                }

                // 驗證清單 C-32: what the measurement found cannot be reported and then written
                // anyway. The plan was unblocked — that was checked before anything was built — so a
                // blocking issue here is one only the built sheet could show: a viewport that came
                // out wider than the paper reserved for it runs off the sheet or over its
                // neighbour, and the arrangement on the paper is not the one the plan describes.
                // Keeping it would leave the user a sheet to repair while the run called itself
                // done, and would overwrite viewport positions they had placed by hand.
                if (measuredLayout is not null && measuredLayout.IsMeasured && !measuredLayout.CanBePlaced)
                {
                    foreach (var issue in measuredLayout.BlockingIssues) log.Note(issue.Text);

                    group.RollBack();
                    return log.BlockedByMeasured("視埠實際做出來的尺寸造成圖紙排版有必須先處理的問題");
                }

                if (group.Assimilate() != TransactionStatus.Committed)
                    return log.RolledBack("Revit 無法提交圖紙組裝交易。");
            }
            catch (Exception exception)
            {
                if (group.GetStatus() == TransactionStatus.Started) group.RollBack();

                // The user gets a sentence about their model; the exception's own text is a
                // developer's and goes in a note, where the log keeps it for diagnosis without it
                // becoming the headline of a failed run (spec 14「UI 顯示使用者可理解的訊息，技術
                // 堆疊僅寫入本機日誌」).
                log.Note("技術細節：" + exception.GetType().Name + "：" + exception.Message);
                return log.RolledBack("組裝圖說圖紙時發生未預期的錯誤");
            }
        }

        return log.Complete();
    }

    /// <summary>
    /// The sheet the viewports go on: created, or the one the plan says is already there. Null only
    /// when there is none to work with, which stops the run rather than scattering viewports.
    /// </summary>
    private ViewSheet? EnsureSheet(
        SheetAssemblyPlan plan,
        Guid packageId,
        SheetTitleBlockChoice? titleBlock,
        ViewSheet? existingSheet,
        SheetAssemblyResult.Builder log)
    {
        var step = plan.Sheet;
        if (step is null) return null;

        if (step.Change != SheetChange.Create)
        {
            var sheet = existingSheet ?? Resolve(step.UniqueId);
            if (sheet is null)
            {
                log.Failed(step.Change, step.Description, "這張圖紙已經不在專案裡了");
                return null;
            }

            // Refreshed rather than assumed, for the reason RevitDraftingViewWriter gives: a sheet
            // the package points at but that lost its mark is still the package's sheet, and the
            // mark is what the next run reads.
            ManagedElementMark.Write(sheet, Key(packageId), sheet.Name);
            log.Sheet(sheet.UniqueId, created: false);

            // The sheet itself is never rewritten, so this row is about its content; which viewport
            // changed is in the rows below it.
            log.Did(step.Change, step.Description);
            return sheet;
        }

        var symbol = titleBlock is null ? null : _titleBlocks.Resolve(titleBlock, log.Said);

        try
        {
            var created = ViewSheet.Create(_document, symbol?.Id ?? ElementId.InvalidElementId);
            Rename(created, step, log);
            ManagedElementMark.Write(created, Key(packageId), created.Name);
            log.Sheet(created.UniqueId, created: true);
            log.Did(SheetChange.Create, step.Description);
            return created;
        }
        catch (RevitApplicationException exception)
        {
            log.Failed(SheetChange.Create, step.Description, "Revit 拒絕建立圖紙：" + exception.Message);
            return null;
        }
    }

    /// <summary>
    /// Gives a new sheet the name and number the plan picked. Neither is fatal: Revit keeps a name
    /// of its own, and a sheet with the wrong number is something the user can fix in a second,
    /// while a run that threw away the whole sheet over it would not be.
    /// </summary>
    private static void Rename(ViewSheet sheet, SheetStep step, SheetAssemblyResult.Builder log)
    {
        try
        {
            sheet.Name = step.Name;
        }
        catch (RevitApplicationException exception)
        {
            log.Note(string.Format(
                CultureInfo.InvariantCulture,
                "Revit 不接受圖紙名稱「{0}」（{1}），這張圖紙保留 Revit 給的名稱「{2}」。",
                step.Name,
                exception.Message,
                sheet.Name));
        }

        try
        {
            sheet.SheetNumber = step.Number;
        }
        catch (RevitApplicationException exception)
        {
            log.Note(string.Format(
                CultureInfo.InvariantCulture,
                "Revit 不接受圖號「{0}」（{1}），這張圖紙保留 Revit 給的圖號「{2}」；圖號不得重複，請自行改成要用的圖號。",
                step.Number,
                exception.Message,
                sheet.SheetNumber));
        }
    }

    /// <summary>
    /// Puts each fitted view at the 視圖比例 its slot needs, before any viewport is placed
    /// (<see cref="ViewScaleFit"/>, 驗證清單 C-26).
    /// </summary>
    /// <remarks>
    /// <para>
    /// Only the plan and the 區劃單線圖 are touched. The 圖例 is drawn at 1:1 on purpose — a
    /// millimetre of <see cref="LegendDrawing"/> is a millimetre of paper
    /// (<c>RevitLegendWriter.SetOneToOne</c>) — and rescaling it would shrink its geometry while
    /// leaving its text the size it was, so a legend that prints too big is reported by the
    /// measuring below rather than fixed here.
    /// </para>
    /// <para>
    /// 不變 steps are rescaled too: the viewport is where it belongs, which says nothing about
    /// whether what it shows fits. A slot the user moved is exempt without an exception for it —
    /// its region is the one measured off their own viewport, so the fit lands on the scale the
    /// view is already at (<see cref="SheetSlotPlacement.Manual"/>).
    /// </para>
    /// </remarks>
    private void Rescale(
        SheetAssemblyPlan plan,
        IReadOnlyDictionary<string, ElementId> viewsBySlotKey,
        SheetAssemblyResult.Builder log)
    {
        var rescaled = false;

        foreach (var step in plan.ViewportSteps)
        {
            if (step.Change == SheetChange.Remove) continue;

            var slot = plan.Layout.Slot(step.SlotKey);
            if (slot is null || !IsFitted(slot.Kind)) continue;

            // A view that cannot be found is reported by the step that needs it — Place and Move
            // both say so — and saying it twice in different words reads like two problems.
            var viewId = ViewFor(step, viewsBySlotKey);
            if (viewId is null || _document.GetElement(viewId) is not View view) continue;

            var printed = PrintedSizeOf(view);
            if (printed is null) continue;

            var fit = ViewScaleFit.Of(view.Scale, printed.Value.WidthMm, printed.Value.HeightMm, slot.Region);
            if (fit is null) continue;

            if (fit.IsChange && Apply(view, fit, log)) rescaled = true;

            // Said whether or not the scale had to change: the coarsest scale this tool issues
            // still being too fine is about the drawing, not about this run's arrangement.
            if (!fit.Fits) log.Manual(fit.TooLargeFor(view.Name));
        }

        // Until the document is regenerated, the outlines Revit reports are the ones from before
        // the rescale — and both placing and measuring go by them.
        if (rescaled) _document.Regenerate();
    }

    /// <summary>
    /// Whether this kind of slot has its view's scale fitted to the paper it was given. The answer
    /// lives in <see cref="SheetSlotKinds"/>, because the arrangement decides by the same one which
    /// way round a slot and its content constrain each other (AGENT.md 原則 4).
    /// </summary>
    private static bool IsFitted(SheetSlotKind kind) => SheetSlotKinds.IsRescaled(kind);

    /// <summary>
    /// Writes the fitted scale and says what came of it. True only when the view is now at
    /// <paramref name="fit"/>'s scale, which is what decides whether the document has to be
    /// regenerated.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The scale is read back rather than assumed: a view template holding 視圖比例 makes the
    /// assignment a silent no-op rather than an error, which is the case 驗證清單 V-39 asks about.
    /// </para>
    /// <para>
    /// A scale that was written is recorded as a step and not only as a note (驗證清單 C-30 的 (a)):
    /// it is a change to the model this run made, so it has to be counted among the run's changes.
    /// Left out, a run whose only change was a rescale came back as「未變更 4 項」while two views in
    /// the project were now at different scales.
    /// </para>
    /// </remarks>
    private static bool Apply(View view, ViewScaleFit fit, SheetAssemblyResult.Builder log)
    {
        try
        {
            view.Scale = fit.Scale;
        }
        catch (RevitApplicationException)
        {
            log.Manual(fit.LockedFor(view.Name, view.Scale));
            return false;
        }

        if (view.Scale != fit.Scale)
        {
            log.Manual(fit.LockedFor(view.Name, view.Scale));
            return false;
        }

        log.Did(SheetChange.Update, fit.StepFor(view.Name));
        log.Note(fit.NoteFor(view.Name));
        return true;
    }

    /// <summary>
    /// How big the view's own extent comes out on paper at the scale it is at now, in millimetres —
    /// what <see cref="ViewScaleFit.Of"/> works from. Null when Revit has no outline to give, which
    /// means there is nothing to fit rather than that something went wrong.
    /// </summary>
    /// <remarks>
    /// <see cref="View.Outline"/> is in paper space and in feet, so it is the printed size and not
    /// the model's: the 1:1 content size is derived from it inside <see cref="ViewScaleFit"/>, which
    /// is why the answer does not depend on the scale the view happens to be at when it is asked.
    /// </remarks>
    private static (double WidthMm, double HeightMm)? PrintedSizeOf(View view)
    {
        BoundingBoxUV outline;
        try
        {
            outline = view.Outline;
        }
        catch (RevitApplicationException)
        {
            return null;
        }

        if (outline is null) return null;

        return (
            PlanUnits.FeetToMillimeters(outline.Max.U - outline.Min.U),
            PlanUnits.FeetToMillimeters(outline.Max.V - outline.Min.V));
    }

    /// <summary>
    /// The arrangement as the model now has it: every slot's region read off the viewport Revit
    /// built, with the overlap and 超出邊界 checks run again over those numbers
    /// (<see cref="SheetLayout.WithMeasuredRegions"/>, 驗證清單 C-26).
    /// </summary>
    /// <remarks>
    /// <para>
    /// Runs on a preview too. The viewports exist until the transaction group is rolled back, so a
    /// 排版預覽 that measures them is showing the sheet that would be produced rather than the paper
    /// that was reserved — which is the whole point of previewing it.
    /// </para>
    /// <para>
    /// What comes back is also what decides whether the run may be kept
    /// (<see cref="SheetAssemblyResult.BlockedByMeasuredLayout"/>, 驗證清單 C-32).
    /// <see cref="SheetAssemblyPlan.BlockedByLayout"/> is the question asked before anything was
    /// built and this is the same question asked of the sheet that was: a blocking issue found here
    /// rolls the assembly back, because a viewport that came out off the paper or over its neighbour
    /// is not a sheet to hand over as done. A <c>dryRun</c> is unaffected — it rolls itself back
    /// either way, and its measurement is what tells the user what a real run would hit.
    /// </para>
    /// </remarks>
    private SheetLayout Measure(
        SheetAssemblyPlan plan,
        ViewSheet sheet,
        IReadOnlyDictionary<string, ElementId> viewsBySlotKey)
    {
        _document.Regenerate();

        var measured = new Dictionary<string, SheetRegion>(StringComparer.Ordinal);

        foreach (var step in plan.ViewportSteps)
        {
            if (step.Change == SheetChange.Remove || step.SlotKey is null) continue;

            var viewId = ViewFor(step, viewsBySlotKey);
            if (viewId is null || _document.GetElement(viewId) is not View view) continue;

            // A slot with no viewport stays out of the dictionary and keeps the paper it was
            // reserved, which is the only thing there is to say about a view Revit would not place.
            var viewport = Find(sheet, view.UniqueId);
            if (viewport is null) continue;

            measured[step.SlotKey] = RegionOf(viewport);
        }

        return plan.Layout.WithMeasuredRegions(measured);
    }

    private void Viewports(
        SheetAssemblyPlan plan,
        ViewSheet sheet,
        Guid packageId,
        IReadOnlyDictionary<string, ElementId> viewsBySlotKey,
        SheetAssemblyResult.Builder log)
    {
        foreach (var step in plan.ViewportSteps)
        {
            switch (step.Change)
            {
                case SheetChange.Create:
                    Place(sheet, step, packageId, viewsBySlotKey, log);
                    break;
                case SheetChange.Update:
                    Move(sheet, step, packageId, log);
                    break;
                case SheetChange.Remove:
                    Remove(sheet, step, packageId, log);
                    break;
                default:
                    // Already where it belongs. Its placement record is left exactly as it is: the
                    // position may be one the user chose and the layout kept, and rewriting the
                    // record with today's centre would erase the only evidence of that
                    // (ViewportPlacementSignature).
                    log.Did(SheetChange.Unchanged, step.Description);
                    break;
            }
        }
    }

    private void Place(
        ViewSheet sheet,
        ViewportStep step,
        Guid packageId,
        IReadOnlyDictionary<string, ElementId> viewsBySlotKey,
        SheetAssemblyResult.Builder log)
    {
        var viewId = ViewFor(step, viewsBySlotKey);
        if (viewId is null)
        {
            log.Failed(step.Change, step.Description, "找不到要放上圖紙的視圖");
            return;
        }

        try
        {
            if (!Viewport.CanAddViewToSheet(_document, sheet.Id, viewId))
            {
                log.Failed(step.Change, step.Description, "Revit 不接受把這個視圖放到這張圖紙上（可能是視圖樣板、不可放置的視圖，或已經放在別的圖紙上）");
                return;
            }

            var viewport = Viewport.Create(_document, sheet.Id, viewId, Center(step));
            if (viewport is null)
            {
                log.Failed(step.Change, step.Description, "Revit 建立視埠後沒有回傳可用的元素");
                return;
            }

            Record(viewport, step, packageId);
            log.Did(step.Change, step.Description);
        }
        catch (RevitApplicationException exception)
        {
            log.Failed(step.Change, step.Description, "Revit 拒絕建立視埠：" + exception.Message);
        }
    }

    private void Move(ViewSheet sheet, ViewportStep step, Guid packageId, SheetAssemblyResult.Builder log)
    {
        var viewport = Find(sheet, step.ViewUniqueId);
        if (viewport is null)
        {
            log.Failed(step.Change, step.Description, "圖紙上已經找不到這個視埠");
            return;
        }

        try
        {
            viewport.SetBoxCenter(Center(step));
            Record(viewport, step, packageId);
            log.Did(step.Change, step.Description);
        }
        catch (RevitApplicationException exception)
        {
            log.Failed(step.Change, step.Description, "Revit 拒絕移動視埠：" + exception.Message);
        }
    }

    private void Remove(ViewSheet sheet, ViewportStep step, Guid packageId, SheetAssemblyResult.Builder log)
    {
        var viewport = Find(sheet, step.ViewUniqueId);
        if (viewport is null)
        {
            log.Note("圖紙上的多餘視埠「" + step.Label + "」已經不在了，不需要刪除。");
            return;
        }

        // Asked again at the moment of deletion, not of the plan: the document is live and a mark
        // can have gone since (ManagedElementMark.IsOwnedBy).
        if (!IsOurs(viewport, packageId, out _))
        {
            log.Manual(
                ManagedOutputKey.Describe(ManagedOutputKind.Sheet),
                "圖紙上的視埠「" + step.Label + "」已經不帶本工具的標記，本次不刪除它",
                "若確定這個視埠不再需要，請在 Revit 中自行刪除");
            return;
        }

        try
        {
            _document.Delete(viewport.Id);
            log.Did(step.Change, step.Description);
        }
        catch (RevitApplicationException exception)
        {
            log.Failed(step.Change, step.Description, "Revit 拒絕刪除視埠：" + exception.Message);
        }
    }

    /// <summary>
    /// Marks the viewport as the tool's and records where the tool put it, which is what lets the
    /// next run tell its own placement from a position somebody moved (spec 12.3).
    /// </summary>
    /// <remarks>
    /// Only reached from <see cref="Place"/> and <see cref="Move"/>, whose steps are 新增 and 更新,
    /// and <see cref="ViewportStep"/>'s own constructor guarantees both carry a slot key. So the key
    /// is read without a fallback: a null here would be a step built wrong, not a viewport without a
    /// slot, and writing an empty record for it would quietly cost the user their position next run.
    /// </remarks>
    private static void Record(Viewport viewport, ViewportStep step, Guid packageId) => ManagedElementMark.Write(
        viewport,
        Key(packageId),
        ViewportPlacementSignature.Format(step.SlotKey!, step.CenterXMm, step.CenterYMm));

    // ---- helpers ------------------------------------------------------------------------------

    private static ManagedOutputKey Key(Guid packageId) => new ManagedOutputKey(packageId, ManagedOutputKind.Sheet);

    /// <summary>
    /// Whether the element carries this package's <see cref="ManagedOutputKind.Sheet"/> mark. The
    /// kind is checked, not just the package: a package marks several kinds of thing and only the
    /// sheet's own mark says「this is part of the 圖說 sheet」.
    /// </summary>
    /// <param name="signature">
    /// The mark's signature, and empty whenever the answer is false — including when the element
    /// carries somebody else's perfectly readable mark. <see cref="ManagedElementMark.TryRead"/>
    /// reads the signature beside any token it finds, so returning it here regardless of whose it is
    /// would let another package's placement record be read as this package's, and the viewport
    /// moved onto a position chosen for a different sheet. A signature only means anything together
    /// with the key that says whose it is.
    /// </param>
    private static bool IsOurs(Element element, Guid packageId, out string signature)
    {
        signature = string.Empty;

        if (!ManagedElementMark.TryRead(element, out var token, out var read)) return false;
        if (!ManagedOutputKey.TryParse(token, out var key)) return false;
        if (key.PackageId != packageId || key.Kind != ManagedOutputKind.Sheet) return false;

        signature = read;
        return true;
    }

    private ViewSheet? Resolve(string? uniqueId)
    {
        if (string.IsNullOrWhiteSpace(uniqueId)) return null;
        return _document.GetElement(uniqueId) as ViewSheet;
    }

    /// <summary>
    /// The sheet carrying this package's mark, for when the record went stale. Ordered, so a project
    /// that somehow holds two gives the same answer every time rather than alternating between them.
    /// </summary>
    private ViewSheet? Owned(Guid packageId) => new FilteredElementCollector(_document)
        .OfClass(typeof(ViewSheet))
        .Cast<ViewSheet>()
        .OrderBy(sheet => sheet.Id.Value)
        .FirstOrDefault(sheet => IsOurs(sheet, packageId, out _));

    private IEnumerable<Viewport> ViewportsOn(ViewSheet sheet) => sheet.GetAllViewports()
        .Select(id => _document.GetElement(id) as Viewport)
        .Where(viewport => viewport is not null)
        .Select(viewport => viewport!)
        .OrderBy(viewport => viewport.Id.Value);

    private Viewport? Find(ViewSheet sheet, string? viewUniqueId)
    {
        if (string.IsNullOrWhiteSpace(viewUniqueId)) return null;

        return ViewportsOn(sheet).FirstOrDefault(viewport =>
            _document.GetElement(viewport.ViewId) is View view &&
            string.Equals(view.UniqueId, viewUniqueId, StringComparison.Ordinal));
    }

    private ElementId? ViewFor(ViewportStep step, IReadOnlyDictionary<string, ElementId> viewsBySlotKey)
    {
        // The slot's own view first: a view this same run created arrives with no UniqueId on the
        // step, and the caller's map is the only place it exists.
        if (step.SlotKey is not null &&
            viewsBySlotKey.TryGetValue(step.SlotKey, out var mapped) &&
            mapped != ElementId.InvalidElementId &&
            _document.GetElement(mapped) is View)
        {
            return mapped;
        }

        if (string.IsNullOrWhiteSpace(step.ViewUniqueId)) return null;
        return _document.GetElement(step.ViewUniqueId) is View view ? view.Id : null;
    }

    /// <summary>
    /// The box a viewport occupies, in millimetres. Built around <c>GetBoxCenter</c> rather than
    /// around the outline's own middle: the centre is the one thing this tool sets, and the plan
    /// compares centres, so the comparison has to be against the same number Revit reports back.
    /// </summary>
    private static SheetRegion RegionOf(Viewport viewport)
    {
        var outline = viewport.GetBoxOutline();
        var center = viewport.GetBoxCenter();

        var widthMm = Math.Max(0, PlanUnits.FeetToMillimeters(outline.MaximumPoint.X - outline.MinimumPoint.X));
        var heightMm = Math.Max(0, PlanUnits.FeetToMillimeters(outline.MaximumPoint.Y - outline.MinimumPoint.Y));
        var centerXMm = PlanUnits.FeetToMillimeters(center.X);
        var centerYMm = PlanUnits.FeetToMillimeters(center.Y);

        return new SheetRegion(centerXMm - (widthMm / 2), centerYMm - (heightMm / 2), widthMm, heightMm);
    }

    private static XYZ Center(ViewportStep step) => new XYZ(
        PlanUnits.MillimetersToFeet(step.CenterXMm),
        PlanUnits.MillimetersToFeet(step.CenterYMm),
        0);

    /// <summary>
    /// Which slot each of this run's views fills, keyed by the view's UniqueId — the way round a
    /// viewport read off the sheet can be looked up, since a viewport knows its view and nothing
    /// about slots.
    /// </summary>
    private Dictionary<string, string> SlotsByViewUniqueId(IReadOnlyDictionary<string, ElementId>? viewsBySlotKey)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        if (viewsBySlotKey is null) return map;

        foreach (var pair in viewsBySlotKey)
        {
            if (pair.Value == ElementId.InvalidElementId) continue;
            if (_document.GetElement(pair.Value) is View view) map[view.UniqueId] = pair.Key;
        }

        return map;
    }

    /// <summary>
    /// Which sheets hold each view, from one pass over the project's viewports. Built once per
    /// <see cref="Inspect"/> rather than per slot, which asked the whole project the same question
    /// as many times as there were slots.
    /// </summary>
    private Dictionary<ElementId, List<ElementId>> SheetsByViewId()
    {
        var map = new Dictionary<ElementId, List<ElementId>>();

        foreach (var viewport in new FilteredElementCollector(_document).OfClass(typeof(Viewport)).Cast<Viewport>())
        {
            if (viewport.SheetId == ElementId.InvalidElementId) continue;

            if (!map.TryGetValue(viewport.ViewId, out var sheets))
            {
                sheets = new List<ElementId>();
                map[viewport.ViewId] = sheets;
            }

            if (!sheets.Contains(viewport.SheetId)) sheets.Add(viewport.SheetId);
        }

        return map;
    }

    /// <summary>
    /// Whether Revit would put this view on a sheet. Asked of Revit when there is a sheet to ask
    /// about; without one — the sheet is about to be created — a view template is the one answer that
    /// can be given without guessing, and everything else is left to the placement itself, which
    /// reports what Revit said.
    /// </summary>
    private bool CanPlace(View view, ViewSheet? ownSheet) => ownSheet is null
        ? !view.IsTemplate
        : Viewport.CanAddViewToSheet(_document, ownSheet.Id, view.Id);

    private SheetLayoutIssue NotPlaceable(ViewportSlot slot, View view) => new SheetLayoutIssue(
        SheetLayoutIssueKind.ViewNotPlaceable,
        SheetLayoutIssueSeverity.Blocking,
        new[] { slot.Key },
        string.Format(
            CultureInfo.InvariantCulture,
            "「{0}」要放的視圖「{1}」，Revit 不接受放到圖紙上。",
            slot.Label,
            view.Name),
        "請確認那不是視圖樣板，且是可以放到圖紙上的視圖類型；必要時改用另一個視圖再重新產生圖說。");

    private SheetLayoutIssue AlreadyPlaced(ViewportSlot slot, View view, ElementId sheetId)
    {
        var other = _document.GetElement(sheetId) as ViewSheet;
        var where = other is null
            ? "另一張圖紙"
            : string.Format(CultureInfo.InvariantCulture, "圖紙「{0} {1}」", other.SheetNumber, other.Name);

        return new SheetLayoutIssue(
            SheetLayoutIssueKind.ViewAlreadyPlaced,
            SheetLayoutIssueSeverity.Blocking,
            new[] { slot.Key },
            string.Format(
                CultureInfo.InvariantCulture,
                "「{0}」要放的視圖「{1}」已經放在{2}上；Revit 的同一個視圖只能放在一張圖紙上。",
                slot.Label,
                view.Name,
                where),
            "請先從那張圖紙上移除該視埠，或複製一份視圖給這份圖說使用，再重新產生圖說。");
    }
}
