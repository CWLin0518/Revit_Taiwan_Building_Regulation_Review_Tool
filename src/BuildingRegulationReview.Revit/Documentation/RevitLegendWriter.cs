using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using Autodesk.Revit.DB;
using BuildingRegulationReview.Application.Documentation;
using BuildingRegulationReview.Application.WriteBack;
using BuildingRegulationReview.Domain.Geometry;
using BuildingRegulationReview.Domain.Regions;
using BuildingRegulationReview.Domain.ReviewPackages;
using BuildingRegulationReview.Revit.WriteBack;
using RevitApplicationException = Autodesk.Revit.Exceptions.ApplicationException;

namespace BuildingRegulationReview.Revit.Documentation;

/// <summary>
/// What carrying out a <see cref="LegendUpdatePlan"/> produced: the view the sheet's legend slot
/// gets, and what the package has to remember afterwards.
/// </summary>
/// <remarks>
/// The same shape as <c>DraftingViewLookup</c>, and for the same reason: the sheet cannot place a
/// viewport without a real <see cref="ElementId"/>, so the legend has to exist before
/// <see cref="SheetAssemblyPlan"/> is built (<see cref="RevitSheetWriter.Assemble"/> does not create
/// views — a slot whose view it cannot find is reported as 找不到要放上圖紙的視圖).
/// </remarks>
public sealed class LegendApplyResult
{
    private LegendApplyResult(
        ElementId viewId,
        string? viewUniqueId,
        bool created,
        IEnumerable<string> rememberedUniqueIds,
        string? failure)
    {
        ViewId = viewId;
        ViewUniqueId = viewUniqueId;
        Created = created;
        RememberedUniqueIds = new ReadOnlyCollection<string>(rememberedUniqueIds.ToList());
        Failure = failure;
    }

    /// <summary>The view to put in the sheet's legend slot; <see cref="ElementId.InvalidElementId"/> when there is none.</summary>
    public ElementId ViewId { get; }

    public string? ViewUniqueId { get; }

    /// <summary>True when this run made the view, which is what a 新增 row in the result reports.</summary>
    public bool Created { get; }

    /// <summary>
    /// What <c>ReviewPackage.WithLegendViews</c> is given: the legend this run printed first, then
    /// the package's own views that are still there and were not removed. Written back even when
    /// there is no view, because the ids the package remembered for views the user has since deleted
    /// have to stop being remembered (<see cref="LegendUpdatePlan.ForgottenUniqueIds"/>).
    /// </summary>
    public IReadOnlyList<string> RememberedUniqueIds { get; }

    /// <summary>
    /// Why there is no legend, in a sentence for the user; null when there is one. What to do about
    /// it is in the <see cref="DocumentationNotes"/> the apply was given — this is only the headline.
    /// </summary>
    public string? Failure { get; }

    public bool HasView => ViewUniqueId is not null && ViewId != ElementId.InvalidElementId;

    public static LegendApplyResult Drawn(View view, bool created, IEnumerable<string> rememberedUniqueIds)
    {
        if (view is null) throw new ArgumentNullException(nameof(view));

        return new LegendApplyResult(view.Id, view.UniqueId, created, rememberedUniqueIds, null);
    }

    public static LegendApplyResult Without(string failure, IEnumerable<string> rememberedUniqueIds) =>
        new LegendApplyResult(ElementId.InvalidElementId, null, false, rememberedUniqueIds, failure);

    /// <summary>
    /// The same apply, after the caller's <see cref="TransactionGroup"/> was rolled back: the view
    /// this printed is gone, so the result may no longer name it (驗證清單 C-33).
    /// </summary>
    /// <remarks>
    /// <para>
    /// The legend is created and committed before <see cref="RevitSheetWriter.Assemble"/> can place
    /// it, and it is the outer group that undoes it — so the writer cannot know this has happened,
    /// and the ids it handed back outlive the elements they point at. A reader given those ids goes
    /// looking for a view that is not there, which is worse than being told there is none.
    /// </para>
    /// <para>
    /// <see cref="Created"/> goes with them: nothing was created. That a legend <em>would</em> have
    /// been is in the plan and in the run's steps, which is where a preview's reader looks for it —
    /// the same division <c>SheetAssemblyResult.Preview</c> already makes for the sheet.
    /// <see cref="RememberedUniqueIds"/> empties because its first entry is the view that was undone
    /// and nothing was written back.
    /// </para>
    /// </remarks>
    public LegendApplyResult Discarded() => new LegendApplyResult(
        ElementId.InvalidElementId, null, false, Array.Empty<string>(), Failure);

    public override string ToString() => HasView
        ? (Created ? "已建立圖例視圖" : "已更新圖例視圖")
        : Failure ?? "沒有圖例視圖";
}

/// <summary>
/// Draws the 防火檢討圖例 in Revit: what the project can host a legend in, what the package's legend
/// says now, and the <see cref="LegendUpdatePlan"/> carried out line by line (spec 12.2).
/// </summary>
/// <remarks>
/// <para>
/// The division of labour is <see cref="RevitSheetWriter"/>'s. Every decision about what is created,
/// rewritten or deleted was made in <see cref="LegendUpdatePlan"/> and
/// <see cref="LegendTemplateChoice"/> with no Revit open; the geometry was laid out in
/// <see cref="ReviewLegendModel.Draw"/>, from which the layout also took the paper it reserved
/// (ARCHITECTURE §6.2.6). This class turns those into duplicate／write／delete calls and reports what
/// only a document can answer.
/// </para>
/// <para>
/// A legend view can only be made by duplicating one, so a project with none falls back to a
/// Drafting View and says so (<see cref="LegendHostKind"/>, ARCHITECTURE §6.2.2). Either way the
/// view is drawn at 1:1, so a millimetre in <see cref="LegendDrawing"/> is a millimetre of paper and
/// the conversion to feet happens here and only here (AGENT.md §3).
/// </para>
/// <para>
/// <see cref="Apply"/> does <em>not</em> own a transaction: the caller opens one, exactly as
/// <c>RevitDraftingViewWriter.Ensure</c> requires, because the legend has to be created and
/// committed before <see cref="RevitSheetWriter.Assemble"/> — which opens a transaction group of its
/// own — can place it. A caller honouring <c>dryRun</c> therefore wraps the whole 圖說 phase in one
/// <see cref="TransactionGroup"/> and rolls that back; rolling back only the legend would leave the
/// sheet preview reporting a legend view that does not exist.
/// </para>
/// </remarks>
public sealed class RevitLegendWriter
{
    /// <summary>
    /// The text type the legend's own lines use. Named rather than borrowed so the height can be set
    /// to <see cref="LegendDrawing.TextHeightMm"/> without changing the size of text anywhere else in
    /// the project.
    /// </summary>
    private const string TextTypeName = "防火檢討圖例文字";

    /// <summary>
    /// One Filled Region type per colour, named after the colour so the next run can read the colour
    /// back off the type instead of guessing it from the geometry (ARCHITECTURE §6.2.2: 色塊要比).
    /// </summary>
    private const string SwatchTypePrefix = "防火檢討圖例色塊 ";

    /// <summary>
    /// What the mark's signature says for the legend's own content. Its own prefix, so it is never
    /// half-read as a <see cref="ViewportPlacementSignature"/>.
    /// </summary>
    private const string SignaturePrefix = "BCRLG/1/";

    /// <summary>The signature part of a 區劃 colour swatch — the only sample <see cref="ContentOf"/> reads a colour off.</summary>
    private const string SwatchPart = "swatch";

    /// <summary>The signature part of a section's 圖式 sample, which carries a style rather than a colour.</summary>
    private const string SymbolPart = "symbol";

    /// <summary>The signature part of a line of text.</summary>
    private const string LinePart = "line";

    private readonly Document _document;

    public RevitLegendWriter(Document document) =>
        _document = document ?? throw new ArgumentNullException(nameof(document));

    // ---- what the project can host -------------------------------------------------------------

    /// <summary>
    /// What a legend can be made in here. Needs no transaction.
    /// </summary>
    /// <remarks>
    /// <see cref="LegendHostAvailability.HasLegendView"/> asks for a legend view that can actually be
    /// <em>duplicated</em>, not merely one that exists, and <see cref="Apply"/> duplicates from the
    /// same list. A project whose only legend view refuses to be duplicated then falls back to a
    /// Drafting View and says so, rather than being told a legend is available and failing at the one
    /// moment a warning is of no use any more (ARCHITECTURE §6.2.2).
    /// </remarks>
    public LegendHostAvailability Availability() =>
        new LegendHostAvailability(DuplicableLegends().Any(), DraftingViewFamilyType() is not null);

    /// <summary>
    /// The View Templates the project holds that could apply to a legend, each with the kind of view
    /// it belongs to — which is what keeps a Legend template from being offered to a Drafting View
    /// (<see cref="LegendTemplateOption.Host"/>). Templates of any other kind of view are left out:
    /// they can never apply to either host.
    /// </summary>
    public IReadOnlyList<LegendTemplateOption> Templates() => TemplateViews()
        .Select(view => new { View = view, Host = HostKindOf(view) })
        .Where(entry => entry.Host.HasValue)
        .Select(entry => new LegendTemplateOption(entry.View.Name, entry.Host!.Value))
        .ToList();

    /// <summary>
    /// Where the legend goes and which template it gets, with the warnings that go with every
    /// fallback — the same shape as <see cref="RevitTitleBlockCatalog.Decide"/>.
    /// </summary>
    /// <param name="requestedTemplateName"><c>DocumentationSettings.LegendTemplateName</c>.</param>
    public LegendTemplateChoice Decide(string? requestedTemplateName) =>
        LegendTemplateChoice.Decide(requestedTemplateName, Availability(), Templates());

    /// <summary>
    /// Whether a view name is already used in the project, for
    /// <see cref="LegendUpdatePlan.Build"/>'s <c>isNameTaken</c>.
    /// </summary>
    /// <remarks>
    /// Case-insensitive, and over every view rather than only the legends: Revit's own uniqueness
    /// rule is what this has to predict, and it spans views of every kind. The same probe as
    /// <c>RevitDraftingViewWriter</c>, in the class that owns the creation it guards.
    /// </remarks>
    public bool IsViewNameTaken(string name) => !string.IsNullOrWhiteSpace(name) && new FilteredElementCollector(_document)
        .OfClass(typeof(View))
        .Cast<View>()
        .Any(view => string.Equals(view.Name, name, StringComparison.OrdinalIgnoreCase));

    // ---- reading back --------------------------------------------------------------------------

    /// <summary>
    /// The package's own legends and what they say now, ready for
    /// <see cref="LegendUpdatePlan.Build"/>. Needs no transaction.
    /// </summary>
    /// <remarks>
    /// Only <c>package.LegendViewUniqueIds</c> is looked at, in the order the package holds them: a
    /// legend the tool did not make is not the tool's to rewrite (ARCHITECTURE §6.2.2). Nothing here
    /// renames anything — the name is read from what is there, and
    /// <see cref="ReviewOutputNaming.Legend"/> is only ever used at the moment of creation.
    /// <para>
    /// A remembered id that resolves to a view which is neither a Legend nor a Drafting View is left
    /// out, so the plan treats it as forgotten and the package stops remembering it. Such a view
    /// cannot hold a legend, and rewriting whatever it is instead would be worse than building a new
    /// legend beside it.
    /// </para>
    /// </remarks>
    public IReadOnlyList<ExistingLegendView> Read(ReviewPackage package)
    {
        if (package is null) throw new ArgumentNullException(nameof(package));

        var found = new List<ExistingLegendView>();

        foreach (var uniqueId in package.LegendViewUniqueIds)
        {
            var view = Resolve(uniqueId);
            if (view is null) continue;

            var host = HostKindOf(view);
            if (host is null) continue;

            found.Add(new ExistingLegendView(
                view.UniqueId,
                view.Name,
                ContentOf(view, package.PackageId),
                host.Value,
                OtherSheetName(view, package)));
        }

        return found;
    }

    // ---- applying ------------------------------------------------------------------------------

    /// <summary>
    /// Carries out the plan. <strong>Requires an open transaction</strong> — it creates and deletes
    /// views and content but owns no transaction of its own, so the caller can commit the legend
    /// before <see cref="RevitSheetWriter.Assemble"/> opens its own group and still roll the whole
    /// phase back for a <c>dryRun</c>.
    /// </summary>
    /// <param name="plan">What has to change, from <see cref="LegendUpdatePlan.Build"/>.</param>
    /// <param name="drawing">
    /// The lines to draw, from <see cref="ReviewLegendModel.Draw"/> — the same calculation the layout
    /// reserved paper from, which is the whole point of there being one (ARCHITECTURE §6.2.6).
    /// </param>
    /// <param name="package">
    /// Whose legend this is. Both halves are needed: the <c>PackageId</c> goes into every mark, and
    /// <c>LegendViewUniqueIds</c> is what <see cref="LegendApplyResult.RememberedUniqueIds"/> is
    /// worked out from — including the package's own spare legends that are on somebody else's sheet
    /// and so were reported rather than deleted. Dropping those from the record would leave them
    /// orphaned, with nothing left that knows they were ever the tool's.
    /// </param>
    /// <param name="host">
    /// Where a new legend goes and which template it gets. Its
    /// <see cref="LegendTemplateChoice.Warnings"/> are written into <paramref name="notes"/> here,
    /// together with the plan's own <see cref="LegendUpdatePlan.ManualActions"/>: the two have to be
    /// shown together and only the choice carries the reason a blocked plan was blocked
    /// (ARCHITECTURE §6.2.2). This is the one exit, so a caller neither has to remember the rule nor
    /// may report them a second time.
    /// </param>
    /// <param name="notes">
    /// Where everything this stage has to say goes. Taken as a parameter because the 圖說 phase has
    /// no result to speak through until the sheet's plan exists, and the sheet's plan cannot exist
    /// until the legend does (<see cref="DocumentationNotes"/>); the caller hands the same collector
    /// to <see cref="RevitSheetWriter.Assemble"/> as its <c>carried</c>.
    /// </param>
    public LegendApplyResult Apply(
        LegendUpdatePlan plan,
        LegendDrawing drawing,
        ReviewPackage package,
        LegendTemplateChoice host,
        DocumentationNotes notes)
    {
        if (plan is null) throw new ArgumentNullException(nameof(plan));
        if (drawing is null) throw new ArgumentNullException(nameof(drawing));
        if (package is null) throw new ArgumentNullException(nameof(package));
        if (host is null) throw new ArgumentNullException(nameof(host));
        if (notes is null) throw new ArgumentNullException(nameof(notes));

        notes.Note(plan.Summary);
        foreach (var warning in host.Warnings) notes.Manual(warning);
        foreach (var action in plan.ManualActions) notes.Manual(action);

        if (plan.BlockedByHost)
        {
            // Still written back: the ids the package remembered for legends the user has since
            // deleted have to stop being remembered even when this run prints nothing.
            return LegendApplyResult.Without(
                "這次沒有建立圖例，原因見需人工處理的項目。",
                plan.Remember(package.LegendViewUniqueIds));
        }

        var packageId = package.PackageId;
        var removed = new List<string>();
        View? target = null;
        var created = false;

        foreach (var step in plan.Steps)
        {
            switch (step.Change)
            {
                case LegendChange.Create:
                {
                    var view = Create(step, host, packageId, notes);
                    if (view is null) break;

                    Draw(view, drawing, packageId, notes);
                    target = view;
                    created = true;
                    break;
                }

                case LegendChange.Update:
                {
                    var view = Reuse(step, packageId, notes);
                    if (view is null) break;

                    Draw(view, drawing, packageId, notes);
                    target = view;
                    break;
                }

                case LegendChange.Remove:
                    Remove(step, packageId, removed, notes);
                    break;

                default:
                {
                    // Unchanged: the legend already says exactly this, so nothing is redrawn — that
                    // is what makes a second run idempotent. The view is still resolved, because the
                    // sheet's legend slot needs its ElementId either way.
                    var view = Reuse(step, packageId, notes);
                    if (view is not null) target = view;
                    break;
                }
            }
        }

        // What survives the run, and in which order, is the plan's rule (LegendUpdatePlan.Remember);
        // this method only contributes the two facts it alone knows — which view ended up being the
        // legend, and which deletions Revit actually carried out.
        var remembered = plan.Remember(package.LegendViewUniqueIds, target?.UniqueId, removed);

        return target is null
            ? LegendApplyResult.Without("這次沒有可用的圖例視圖，圖紙上不會放圖例。", remembered)
            : LegendApplyResult.Drawn(target, created, remembered);
    }

    // ---- the view ------------------------------------------------------------------------------

    private View? Create(LegendUpdateStep step, LegendTemplateChoice host, Guid packageId, DocumentationNotes notes)
    {
        var view = step.Host == LegendHostKind.Legend ? DuplicateLegend(notes) : CreateDraftingView(notes);
        if (view is null) return null;

        try
        {
            view.Name = step.Name;
        }
        catch (RevitApplicationException exception)
        {
            // Not fatal, for the reason RevitSheetWriter.Rename gives: Revit keeps a name of its own
            // and the user can change it in a second, while throwing the legend away over it is not
            // something they can undo.
            notes.Note(string.Format(
                CultureInfo.InvariantCulture,
                "Revit 不接受圖例名稱「{0}」（{1}），這個視圖保留 Revit 給的名稱「{2}」。",
                step.Name,
                exception.Message,
                view.Name));
        }

        ApplyTemplate(view, host, notes);
        SetOneToOne(view, notes);
        ManagedElementMark.Write(view, Key(packageId), view.Name);
        return view;
    }

    /// <summary>
    /// A legend view, the only way the API makes one: by duplicating an existing one. The copy
    /// arrives holding a copy of the source legend's content, which is emptied — everything in a view
    /// this call has just made is a copy it made, and leaving it would print somebody else's legend
    /// under this package's.
    /// </summary>
    private View? DuplicateLegend(DocumentationNotes notes)
    {
        var source = DuplicableLegends().FirstOrDefault();
        if (source is null)
        {
            // Availability() asks the same question, so this is the project changing under the run.
            notes.Manual(
                LegendTemplateChoice.Subject,
                "這個專案已經沒有可以複製的圖例視圖（Legend），Revit API 無法從零建立圖例視圖",
                "請先在專案中建立一個圖例視圖，再重新產生圖說");
            return null;
        }

        try
        {
            var id = source.Duplicate(ViewDuplicateOption.Duplicate);
            if (!(_document.GetElement(id) is View copy))
            {
                notes.Manual(
                    LegendTemplateChoice.Subject,
                    "Revit 複製圖例視圖後沒有回傳可用的視圖",
                    "請重新產生圖說；若持續失敗，請改以繪圖視圖製作圖例（把專案裡的圖例視圖暫時刪除）");
                return null;
            }

            Empty(copy, notes);
            return copy;
        }
        catch (RevitApplicationException exception)
        {
            notes.Manual(
                LegendTemplateChoice.Subject,
                "Revit 拒絕複製圖例視圖「" + source.Name + "」：" + exception.Message,
                "請確認該圖例視圖可以複製，或在專案中另建一個圖例視圖，再重新產生圖說");
            return null;
        }
    }

    private View? CreateDraftingView(DocumentationNotes notes)
    {
        var viewFamilyType = DraftingViewFamilyType();
        if (viewFamilyType is null)
        {
            // The same condition, and the same sentence, as RevitDraftingViewWriter reports for 單線圖.
            notes.Manual(
                LegendTemplateChoice.Subject,
                "這個專案沒有任何繪圖視圖（Drafting View）類型，Revit 無法建立圖例視圖",
                "請先在專案中建立一個繪圖視圖類型，或從樣板載入，再重新產生圖說");
            return null;
        }

        try
        {
            return ViewDrafting.Create(_document, viewFamilyType.Id);
        }
        catch (RevitApplicationException exception)
        {
            notes.Manual(
                LegendTemplateChoice.Subject,
                "Revit 拒絕建立圖例用的繪圖視圖：" + exception.Message,
                "請確認目前的視圖類型與工作集可以新增視圖，再重新產生圖說");
            return null;
        }
    }

    /// <summary>
    /// The package's legend a step is about. The mark is refreshed rather than assumed, for the
    /// reason <c>RevitDraftingViewWriter.Ensure</c> gives: a view the package points at but that lost
    /// its mark is still the package's view, and the mark is what the next run reads.
    /// </summary>
    private View? Reuse(LegendUpdateStep step, Guid packageId, DocumentationNotes notes)
    {
        var view = Resolve(step.UniqueId);
        if (view is null)
        {
            // The plan was built from a read, and the model is live: the user can delete the view in
            // between. Creating one instead is not this layer's decision to make (the plan says what
            // happens), so the run says what it found and the next one creates it.
            notes.Manual(
                LegendTemplateChoice.Subject,
                step.Description + "在產生圖說的過程中已經不在專案裡了，本次沒有產生圖例",
                "請重新產生圖說，工具會重新建立這個圖例");
            return null;
        }

        ManagedElementMark.Write(view, Key(packageId), view.Name);
        return view;
    }

    /// <param name="removed">
    /// What the package may stop remembering: the ids of the views that are genuinely gone. A
    /// deletion Revit refused, or one blocked by a missing mark, leaves the view in the project, so
    /// it stays in the record rather than being orphaned.
    /// </param>
    private void Remove(LegendUpdateStep step, Guid packageId, List<string> removed, DocumentationNotes notes)
    {
        var view = Resolve(step.UniqueId);
        if (view is null)
        {
            Gone(removed, step.UniqueId);
            notes.Note("多餘的" + step.Description + "已經不在了，不需要刪除。");
            return;
        }

        // Asked again at the moment of deletion, not of the plan: the document is live and a mark can
        // have gone since (ARCHITECTURE §6.2.5, the same rule as for a viewport).
        if (!IsOurs(view, packageId))
        {
            notes.Manual(
                LegendTemplateChoice.Subject,
                "多餘的" + step.Description + "已經不帶本工具的標記，本次不刪除它",
                "若確定這個圖例不再需要，請在 Revit 中自行刪除");
            return;
        }

        try
        {
            _document.Delete(view.Id);
            Gone(removed, step.UniqueId);
            notes.Note("已刪除多餘的" + step.Description + "。");
        }
        catch (RevitApplicationException exception)
        {
            notes.Manual(
                LegendTemplateChoice.Subject,
                "Revit 拒絕刪除多餘的" + step.Description + "：" + exception.Message,
                "請在 Revit 中自行刪除這個視圖");
        }
    }

    private void ApplyTemplate(View view, LegendTemplateChoice host, DocumentationNotes notes)
    {
        // Only on creation. A template re-applied every run would fight a user who changed it, for
        // the same reason the view is never renamed (ARCHITECTURE §6.2.2).
        if (host.TemplateName is null) return;

        var template = TemplateViews().FirstOrDefault(candidate =>
            HostKindOf(candidate) == host.Host &&
            string.Equals(candidate.Name, host.TemplateName, StringComparison.Ordinal));

        if (template is null)
        {
            // The choice listed it a moment ago, so this is the project changing under the run — the
            // one case LegendTemplateChoice cannot foresee (RevitTitleBlockCatalog.Resolve says the
            // same about a title block).
            notes.Manual(
                LegendTemplateChoice.Subject,
                "要套用的視圖樣板「" + host.TemplateName + "」在建立圖例時已經不在專案裡了，本次的圖例沒有套用視圖樣板",
                "請確認樣板還在專案中，再重新產生圖說；或自行為這個視圖指定樣板");
            return;
        }

        try
        {
            view.ViewTemplateId = template.Id;
        }
        catch (RevitApplicationException exception)
        {
            notes.Manual(
                LegendTemplateChoice.Subject,
                "Revit 拒絕把視圖樣板「" + template.Name + "」套到圖例上：" + exception.Message,
                "請確認該樣板適用於這種視圖，或把設定的圖例樣板留空以使用預設，再重新產生圖說");
        }
    }

    /// <summary>
    /// Draws the legend at 1:1, so a millimetre of <see cref="LegendDrawing"/> is a millimetre of
    /// paper (<c>Article164DrawingBuilder</c> does the same for its own legend).
    /// </summary>
    /// <remarks>
    /// A view template can hold the scale, and then the legend is printed at a size the layout never
    /// reserved paper for — the overflow nothing reports, which ARCHITECTURE §6.2.6 exists to
    /// prevent. So the scale is read back and the mismatch is said out loud rather than assumed away.
    /// </remarks>
    private static void SetOneToOne(View view, DocumentationNotes notes)
    {
        try
        {
            if (view.Scale != 1) view.Scale = 1;
        }
        catch (RevitApplicationException)
        {
            // Said below, once, from what the view actually reports.
        }

        if (view.Scale == 1) return;

        notes.Manual(
            LegendTemplateChoice.Subject,
            string.Format(
                CultureInfo.InvariantCulture,
                "圖例視圖「{0}」的比例是 1:{1} 而不是 1:1（通常是套用的視圖樣板鎖住了比例），圖例印在圖紙上的大小會與排版保留的空間不一致",
                view.Name,
                view.Scale),
            "請把這個圖例視圖的比例改成 1:1，或改用不鎖住比例的視圖樣板，再重新產生圖說");
    }

    // ---- the content ---------------------------------------------------------------------------

    /// <summary>
    /// Writes the legend's lines into the view: this package's own content first removed, then one
    /// text note per printed line and one Filled Region per colour swatch, each marked as the
    /// package's.
    /// </summary>
    /// <remarks>
    /// <para>
    /// One note per line rather than one per block, because a swatch can only be aligned against a
    /// line that is placed on its own, and because the next run reads back exactly what this one
    /// wrote (<see cref="LegendContent"/>). A line with no text at all still has its swatch drawn:
    /// the row is a result, and <see cref="LegendContent"/> drops the blank line on both sides of the
    /// comparison while keeping the swatch, so a re-run still comes out 不變
    /// (ARCHITECTURE §6.2.6).
    /// </para>
    /// <para>
    /// A line's sample is one of two things, and they are not interchangeable. A
    /// <see cref="LegendLinePlacement.FillPatternName"/> is a section's 圖式 — drawn from
    /// <see cref="ReviewSymbolStyles"/>, so the sample and the plan's own hatch are the same style
    /// (table spec §4) — and is marked <c>symbol</c>. A bare <see cref="LegendLinePlacement.Color"/>
    /// is a 區劃 colour swatch, marked <c>swatch</c>, and is the only one of the two
    /// <see cref="ContentOf"/> reads back as a colour: a 圖式 carries no colour of its own, so
    /// counting its region as a swatch would make every re-run report a change that is not one.
    /// </para>
    /// </remarks>
    private void Draw(View view, LegendDrawing drawing, Guid packageId, DocumentationNotes notes)
    {
        Erase(view, packageId, notes);

        var key = Key(packageId);
        var textTypeId = TextNoteTypeId(drawing.TextHeightMm, notes);
        var swatchTypes = new Dictionary<string, ElementId>(StringComparer.Ordinal);
        var symbolStyles = new ReviewSymbolStyles(_document);
        var tolerance = _document.Application.ShortCurveTolerance;

        var tooSmall = 0;
        var textRefused = 0;
        var swatchRefused = 0;
        string? firstRefusal = null;

        for (var index = 0; index < drawing.Lines.Count; index++)
        {
            var line = drawing.Lines[index];

            if (line.Swatch.HasValue && line.FillPatternName is not null)
            {
                var style = symbolStyles.Resolve(line.FillPatternName, line.Color, notes);

                // Outermost ring first, each one inset from the last: that is what makes 雙線框 two
                // frames rather than one. A ring that comes out under Revit's shortest curve is
                // counted with the swatches that were too small to draw and reported with them.
                for (var ring = 0; ring < style.Rings && !style.IsNone; ring++)
                {
                    var rect = line.Swatch.Value.Inflate(-ring * style.RingInsetMm);
                    var loop = Rectangle(rect, tolerance);

                    if (loop is null)
                    {
                        tooSmall++;
                        continue;
                    }

                    try
                    {
                        var region = FilledRegion.Create(_document, style.TypeId, view.Id, new List<CurveLoop> { loop });
                        if (style.LineStyleId != ElementId.InvalidElementId) region.SetLineStyleId(style.LineStyleId);
                        ManagedElementMark.Write(region, key, Signature(SymbolPart, index, ring));
                    }
                    catch (RevitApplicationException exception)
                    {
                        swatchRefused++;
                        firstRefusal ??= exception.Message;
                    }
                }
            }
            else if (line.Swatch.HasValue && line.Color.HasValue)
            {
                var swatchTypeId = SwatchTypeId(line.Color.Value, swatchTypes, notes);
                var loop = Rectangle(line.Swatch.Value, tolerance);

                if (swatchTypeId == ElementId.InvalidElementId)
                {
                    // Already reported, once, by SwatchTypeId.
                }
                else if (loop is null)
                {
                    tooSmall++;
                }
                else
                {
                    try
                    {
                        var region = FilledRegion.Create(_document, swatchTypeId, view.Id, new List<CurveLoop> { loop });
                        ManagedElementMark.Write(region, key, Signature(SwatchPart, index));
                    }
                    catch (RevitApplicationException exception)
                    {
                        swatchRefused++;
                        firstRefusal ??= exception.Message;
                    }
                }
            }

            if (line.Text.Length == 0 || textTypeId == ElementId.InvalidElementId) continue;

            try
            {
                // Left-aligned and vertically centred on the line's own middle, so the text sits
                // level with its swatch whatever the font's own metrics are — the convention
                // Article164DrawingBuilder's legend table already uses.
                var note = TextNote.Create(_document, view.Id, Origin(line.TextRegion), line.Text, textTypeId);
                note.HorizontalAlignment = HorizontalTextAlignment.Left;
                note.VerticalAlignment = VerticalTextAlignment.Middle;
                ManagedElementMark.Write(note, key, Signature(LinePart, index));
            }
            catch (RevitApplicationException exception)
            {
                textRefused++;
                firstRefusal ??= exception.Message;
            }
        }

        if (tooSmall > 0)
        {
            notes.Manual(
                LegendTemplateChoice.Subject,
                string.Format(
                    CultureInfo.InvariantCulture,
                    "圖例有 {0} 個色塊因為尺寸小於 Revit 可接受的最短長度而沒有畫出來（目前的文字高度 {1:0.#} mm 太小）",
                    tooSmall,
                    drawing.TextHeightMm),
                "請把圖說設定的文字高度加大，再重新產生圖說");
        }

        if (textRefused + swatchRefused > 0)
        {
            notes.Manual(
                LegendTemplateChoice.Subject,
                string.Format(
                    CultureInfo.InvariantCulture,
                    "圖例有 {0} 行文字與 {1} 個色塊 Revit 拒絕建立（第一個原因：{2}），圖例的內容不完整",
                    textRefused,
                    swatchRefused,
                    firstRefusal),
                "請確認這個圖例視圖沒有被鎖定或由樣板限制，再重新產生圖說");
        }
    }

    /// <summary>
    /// Removes this package's own text and swatches from the view, and nothing else: anything in
    /// there without the package's <see cref="ManagedOutputKind.Legend"/> mark is somebody's own
    /// drawing (spec 10.4「刪除範圍只限相同 Package ID 的工具生成元素」).
    /// </summary>
    private void Erase(View view, Guid packageId, DocumentationNotes notes)
    {
        var ours = Content(view)
            .Where(element => IsOurs(element, packageId))
            .Select(element => element.Id)
            .ToList();

        if (ours.Count == 0) return;

        try
        {
            _document.Delete(ours);
        }
        catch (RevitApplicationException exception)
        {
            notes.Manual(
                LegendTemplateChoice.Subject,
                "圖例原本的內容沒有刪乾淨（" + exception.Message + "），圖例上可能同時留著舊的與新的說明",
                "請在圖例視圖中自行刪除重複的文字與色塊，或刪除整個圖例視圖後重新產生圖說");
        }
    }

    /// <summary>
    /// Empties a view this run has just duplicated. Everything in it is a copy this run made, so
    /// there is nothing of anybody else's to protect — unlike <see cref="Erase"/>, which is about a
    /// view that has been in the project.
    /// </summary>
    private void Empty(View view, DocumentationNotes notes)
    {
        // The view was made a moment ago in this same transaction, and a collector only sees what the
        // document has regenerated (Article164DrawingBuilder regenerates for the same reason before
        // measuring a note it has just created).
        _document.Regenerate();

        var ids = new FilteredElementCollector(_document, view.Id)
            .WhereElementIsNotElementType()
            .ToElementIds()
            .Where(id => id != view.Id)
            .ToList();

        if (ids.Count == 0) return;

        try
        {
            _document.Delete(ids);
        }
        catch (RevitApplicationException exception)
        {
            notes.Manual(
                LegendTemplateChoice.Subject,
                "複製來的圖例視圖裡還留著來源圖例的內容，工具無法刪除它（" + exception.Message + "）",
                "請在新建立的圖例視圖中自行刪除不屬於本檢討的內容");
        }
    }

    /// <summary>
    /// What this package's legend says now: its text in reading order, and the colours of its
    /// swatches in the same order.
    /// </summary>
    /// <remarks>
    /// Reading order is Y from the top down then X from the left, which is exactly the order
    /// <see cref="ReviewLegendModel.Draw"/> places the lines in (Y points up, ARCHITECTURE §6.2.6).
    /// The swatches are <em>not</em> padded to the number of lines: the nth swatch is the nth
    /// coloured row, and a list padded to match the lines would compare unequal on every run
    /// (<see cref="LegendContent.Swatches"/>). A swatch whose colour cannot be read is left out
    /// rather than guessed, so the legend is rewritten instead of being assumed correct.
    /// </remarks>
    private LegendContent ContentOf(View view, Guid packageId)
    {
        var ours = Content(view).Where(element => IsOurs(element, packageId)).ToList();

        var lines = ours
            .OfType<TextNote>()
            .OrderByDescending(note => note.Coord.Y)
            .ThenBy(note => note.Coord.X)
            .ThenBy(note => note.Id.Value)
            .Select(note => note.Text)
            .ToList();

        var swatches = ours
            .OfType<FilledRegion>()
            .Where(IsColorSwatch)
            .Select(region => new { Region = region, Box = region.get_BoundingBox(view) })
            .OrderByDescending(entry => entry.Box?.Max.Y ?? 0)
            .ThenBy(entry => entry.Box?.Min.X ?? 0)
            .ThenBy(entry => entry.Region.Id.Value)
            .Select(entry => ColorOf(entry.Region))
            .Where(color => color.HasValue)
            .Select(color => color!.Value)
            .ToList();

        return LegendContent.Of(lines, swatches);
    }

    // ---- types ---------------------------------------------------------------------------------

    /// <summary>
    /// The legend's own text type, set to the height the drawing was laid out at. Falls back to the
    /// project's default type and says so, rather than printing no text at all.
    /// </summary>
    private ElementId TextNoteTypeId(double textHeightMm, DocumentationNotes notes)
    {
        var types = new FilteredElementCollector(_document)
            .OfClass(typeof(TextNoteType))
            .Cast<TextNoteType>()
            .OrderBy(type => type.Id.Value)
            .ToList();

        if (types.Count == 0)
        {
            notes.Manual(
                LegendTemplateChoice.Subject,
                "這個專案沒有任何文字型別（Text Note Type），圖例的文字無法建立",
                "請先在專案中建立或載入一個文字型別，再重新產生圖說");
            return ElementId.InvalidElementId;
        }

        try
        {
            var type = types.FirstOrDefault(candidate => string.Equals(candidate.Name, TextTypeName, StringComparison.Ordinal))
                ?? (TextNoteType)types[0].Duplicate(TextTypeName);

            // Set every run, including on a type that already existed: the name promises this height,
            // and the drawing's geometry was laid out for it.
            var size = type.get_Parameter(BuiltInParameter.TEXT_SIZE);
            if (size is not null && !size.IsReadOnly)
                size.Set(UnitUtils.ConvertToInternalUnits(textHeightMm, UnitTypeId.Millimeters));

            return type.Id;
        }
        catch (RevitApplicationException exception)
        {
            var fallback = DefaultTextNoteTypeId(types);
            notes.Manual(
                LegendTemplateChoice.Subject,
                "Revit 拒絕建立圖例專用的文字型別（" + exception.Message + "），本次改用專案既有的文字型別，圖例的文字高度可能與設定不同",
                "請確認專案可以新增文字型別，再重新產生圖說");
            return fallback;
        }
    }

    private ElementId DefaultTextNoteTypeId(IReadOnlyList<TextNoteType> types)
    {
        // The project's own default first, like RevitReviewViewMarker.
        var preferred = _document.GetDefaultElementTypeId(ElementTypeGroup.TextNoteType);
        return preferred != ElementId.InvalidElementId && _document.GetElement(preferred) is TextNoteType
            ? preferred
            : types[0].Id;
    }

    /// <summary>
    /// One Filled Region type per colour, solid-filled in that colour. Looked up and re-coloured by
    /// name every run, which is what makes the colour readable back off the type instead of having
    /// to be guessed from the drawing.
    /// </summary>
    private ElementId SwatchTypeId(ZoneColor color, IDictionary<string, ElementId> cache, DocumentationNotes notes)
    {
        var hex = color.ToHex();
        if (cache.TryGetValue(hex, out var cached)) return cached;

        var id = ElementId.InvalidElementId;

        var types = new FilteredElementCollector(_document)
            .OfClass(typeof(FilledRegionType))
            .Cast<FilledRegionType>()
            .OrderBy(type => type.Id.Value)
            .ToList();

        if (types.Count == 0)
        {
            notes.Manual(
                LegendTemplateChoice.Subject,
                "這個專案沒有任何填滿區域類型（Filled Region Type），圖例的色塊無法建立",
                "請先在專案中建立或載入一個填滿區域類型，再重新產生圖說");
        }
        else
        {
            var name = SwatchTypePrefix + hex;
            try
            {
                var type = types.FirstOrDefault(candidate => string.Equals(candidate.Name, name, StringComparison.Ordinal))
                    ?? (FilledRegionType)types[0].Duplicate(name);

                var solid = SolidFillPatternId();
                if (solid != ElementId.InvalidElementId) type.ForegroundPatternId = solid;
                type.ForegroundPatternColor = new Color(color.Red, color.Green, color.Blue);
                type.BackgroundPatternId = ElementId.InvalidElementId;
                type.IsMasking = false;

                id = type.Id;
            }
            catch (RevitApplicationException exception)
            {
                notes.Manual(
                    LegendTemplateChoice.Subject,
                    "Revit 拒絕建立圖例色塊的填滿區域類型（" + hex + "）：" + exception.Message,
                    "請確認專案可以新增填滿區域類型，再重新產生圖說");
            }
        }

        cache[hex] = id;
        return id;
    }

    private ZoneColor? ColorOf(FilledRegion region)
    {
        if (!(_document.GetElement(region.GetTypeId()) is FilledRegionType type)) return null;

        var color = type.ForegroundPatternColor;
        return color is null || !color.IsValid ? (ZoneColor?)null : new ZoneColor(color.Red, color.Green, color.Blue);
    }

    private ElementId SolidFillPatternId() => new FilteredElementCollector(_document)
        .OfClass(typeof(FillPatternElement))
        .Cast<FillPatternElement>()
        .FirstOrDefault(pattern => pattern.GetFillPattern().IsSolidFill)?.Id ?? ElementId.InvalidElementId;

    // ---- helpers -------------------------------------------------------------------------------

    private static ManagedOutputKey Key(Guid packageId) => new ManagedOutputKey(packageId, ManagedOutputKind.Legend);

    private static string Signature(string part, int index) =>
        SignaturePrefix + part + "/" + index.ToString(CultureInfo.InvariantCulture);

    /// <summary>One of a sample's nested rings, so the two frames of 雙線框 are told apart.</summary>
    private static string Signature(string part, int index, int ring) =>
        Signature(part, index) + "/" + ring.ToString(CultureInfo.InvariantCulture);

    /// <summary>
    /// Whether a region of ours is a 區劃 colour swatch rather than a section's 圖式 sample. Only the
    /// swatches are content to compare: a 圖式 has no colour of its own, so reading its region's type
    /// colour back would add a swatch the <see cref="ReviewLegendModel"/> side never lists and make
    /// every re-run rewrite a legend that already says the right thing (<see cref="LegendContent"/>).
    /// </summary>
    private static bool IsColorSwatch(Element element) =>
        ManagedElementMark.TryRead(element, out _, out var signature) &&
        signature.StartsWith(SignaturePrefix + SwatchPart + "/", StringComparison.Ordinal);

    /// <summary>
    /// Whether the element carries this package's <see cref="ManagedOutputKind.Legend"/> mark. The
    /// kind is checked as well as the package, for the reason <c>RevitSheetWriter.IsOurs</c> gives: a
    /// package marks several kinds of thing, and only the legend's own mark says「this is part of the
    /// 圖例」.
    /// </summary>
    private static bool IsOurs(Element element, Guid packageId) =>
        IsOurs(element, packageId, ManagedOutputKind.Legend);

    private static bool IsOurs(Element element, Guid packageId, ManagedOutputKind kind) =>
        ManagedElementMark.TryRead(element, out var token, out _) &&
        ManagedOutputKey.TryParse(token, out var key) &&
        key.PackageId == packageId &&
        key.Kind == kind;

    private View? Resolve(string? uniqueId)
    {
        if (string.IsNullOrWhiteSpace(uniqueId)) return null;

        var view = _document.GetElement(uniqueId) as View;
        return view is not null && !view.IsTemplate ? view : null;
    }

    /// <summary>Records that a view of the package's is no longer in the project.</summary>
    private static void Gone(List<string> removed, string? uniqueId)
    {
        if (!string.IsNullOrWhiteSpace(uniqueId)) removed.Add(uniqueId!.Trim());
    }

    /// <summary>Which kind of host a view is, or null when it can hold no legend at all.</summary>
    private static LegendHostKind? HostKindOf(View view) => view.ViewType switch
    {
        ViewType.Legend => LegendHostKind.Legend,
        ViewType.DraftingView => LegendHostKind.DraftingView,
        _ => (LegendHostKind?)null
    };

    /// <summary>
    /// The legend views this run could duplicate, in a fixed order so the same project always
    /// duplicates the same one.
    /// </summary>
    private IEnumerable<View> DuplicableLegends() => new FilteredElementCollector(_document)
        .OfClass(typeof(View))
        .Cast<View>()
        .Where(view => !view.IsTemplate && view.ViewType == ViewType.Legend)
        .OrderBy(view => view.Id.Value)
        .Where(view => view.CanViewBeDuplicated(ViewDuplicateOption.Duplicate));

    private IEnumerable<View> TemplateViews() => new FilteredElementCollector(_document)
        .OfClass(typeof(View))
        .Cast<View>()
        .Where(view => view.IsTemplate)
        .OrderBy(view => view.Id.Value);

    private ViewFamilyType? DraftingViewFamilyType() => new FilteredElementCollector(_document)
        .OfClass(typeof(ViewFamilyType))
        .Cast<ViewFamilyType>()
        .OrderBy(type => type.Id.Value)
        .FirstOrDefault(type => type.ViewFamily == ViewFamily.Drafting);

    /// <summary>The text and swatches drawn in a view — the two kinds of element a legend is made of.</summary>
    private IEnumerable<Element> Content(View view) => new FilteredElementCollector(_document, view.Id)
        .WherePasses(new ElementMulticlassFilter(new List<Type> { typeof(FilledRegion), typeof(TextNote) }));

    /// <summary>
    /// The sheet a legend is placed on when that sheet is not this package's, spelled as the user
    /// sees it. Null when it is on no sheet, or only on the package's own.
    /// </summary>
    /// <remarks>
    /// A spare legend on somebody else's sheet is reported rather than deleted, because deleting the
    /// view takes the viewport on that sheet with it (<see cref="ExistingLegendView.OtherSheetName"/>).
    /// </remarks>
    private string? OtherSheetName(View view, ReviewPackage package)
    {
        foreach (var sheet in SheetsHolding(view))
        {
            if (IsOwnSheet(sheet, package)) continue;

            return (sheet.SheetNumber + " " + sheet.Name).Trim();
        }

        return null;
    }

    /// <summary>
    /// Whether a sheet is this package's own: the one its record names, or one carrying its
    /// <see cref="ManagedOutputKind.Sheet"/> mark — both, because a record can go stale while the
    /// mark is what <c>RevitSheetWriter</c> falls back to (ARCHITECTURE §6.2.4).
    /// </summary>
    private static bool IsOwnSheet(ViewSheet sheet, ReviewPackage package) =>
        string.Equals(sheet.UniqueId, package.SheetUniqueId, StringComparison.Ordinal) ||
        IsOurs(sheet, package.PackageId, ManagedOutputKind.Sheet);

    private IEnumerable<ViewSheet> SheetsHolding(View view) => new FilteredElementCollector(_document)
        .OfClass(typeof(Viewport))
        .Cast<Viewport>()
        .Where(viewport => viewport.ViewId == view.Id && viewport.SheetId != ElementId.InvalidElementId)
        .Select(viewport => _document.GetElement(viewport.SheetId) as ViewSheet)
        .Where(sheet => sheet is not null)
        .Select(sheet => sheet!)
        .OrderBy(sheet => sheet.Id.Value);

    // ---- geometry at the boundary --------------------------------------------------------------

    /// <summary>
    /// Where a line's text note goes: the left edge of its line box, at the line's own middle — the
    /// point a left-aligned, vertically centred note is attached by.
    /// </summary>
    private static XYZ Origin(SheetRegion region) => new XYZ(
        PlanUnits.MillimetersToFeet(region.LeftMm),
        PlanUnits.MillimetersToFeet(region.CenterYMm),
        0);

    /// <summary>
    /// A swatch's rectangle in feet, or null when it is smaller than Revit will accept as a curve —
    /// a bar as tall as the text, so a small enough text height takes it under the tolerance
    /// (ARCHITECTURE §6.2.6).
    /// </summary>
    private static CurveLoop? Rectangle(SheetRegion region, double toleranceFeet)
    {
        var left = PlanUnits.MillimetersToFeet(region.LeftMm);
        var bottom = PlanUnits.MillimetersToFeet(region.BottomMm);
        var right = PlanUnits.MillimetersToFeet(region.RightMm);
        var top = PlanUnits.MillimetersToFeet(region.TopMm);

        if (right - left <= toleranceFeet || top - bottom <= toleranceFeet) return null;

        var corners = new[]
        {
            new XYZ(left, bottom, 0),
            new XYZ(right, bottom, 0),
            new XYZ(right, top, 0),
            new XYZ(left, top, 0)
        };

        var loop = new CurveLoop();
        for (var index = 0; index < corners.Length; index++)
            loop.Append(Line.CreateBound(corners[index], corners[(index + 1) % corners.Length]));

        return loop;
    }
}
