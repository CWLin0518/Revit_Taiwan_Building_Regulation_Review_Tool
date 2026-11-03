using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using BuildingRegulationReview.Application.Documentation;
using BuildingRegulationReview.Application.RegionEditing;
using BuildingRegulationReview.Application.Reviews;
using BuildingRegulationReview.Application.WriteBack;
using BuildingRegulationReview.Domain.ReviewPackages;
using BuildingRegulationReview.Domain.Reviews;
using BuildingRegulationReview.Revit.Documentation;
using BuildingRegulationReview.Revit.ReviewPackages;
using BuildingRegulationReview.Revit.Reviews;
using BuildingRegulationReview.Revit.WriteBack;

namespace BuildingRegulationReview.FireReview
{
    /// <summary>
    /// What producing the 圖說 did. <see cref="Blocked"/> and <see cref="Sheet"/> are the two
    /// outcomes: either the run never started, or it ran and the result says how far it got.
    /// </summary>
    internal sealed class FireReviewDocumentResult
    {
        /// <summary>Why nothing was produced; null when the run reached the sheet.</summary>
        public string Blocked { get; set; }

        /// <summary>True when the model was left as it was on purpose (dryRun).</summary>
        public bool IsPreview { get; set; }

        public ReviewSummary Summary { get; set; }
        public ReviewLegendModel Legend { get; set; }
        public LegendDrawing Drawing { get; set; }
        public LegendTemplateChoice LegendHost { get; set; }
        public LegendUpdatePlan LegendPlan { get; set; }
        public LegendApplyResult LegendApplied { get; set; }

        /// <summary>The arrangement the viewports were placed by, with every issue reported against it.</summary>
        public SheetLayout Layout { get; set; }

        public SheetAssemblyPlan SheetPlan { get; set; }
        public SheetAssemblyResult Sheet { get; set; }

        /// <summary>
        /// Everything the run had to decide for itself, from both stages — measuring the paper, the
        /// legend's template fallbacks, the viewport positions it kept. The only place those appear.
        /// </summary>
        public DocumentationNotes Notes { get; set; }

        /// <summary>The package as it should now be stored; the one that was read when nothing moved.</summary>
        public ReviewPackage Package { get; set; }

        /// <summary>Whether the package's record of its legend views and its sheet reached the model.</summary>
        public bool Saved { get; set; }

        /// <summary>True when the sheet is now what the plan asked for.</summary>
        public bool IsComplete => Blocked == null && !IsPreview && Sheet != null && Sheet.IsComplete;
    }

    /// <summary>
    /// 製作圖說 (spec 12): builds the summary and the legend from the stored run, draws the legend
    /// into a view, and assembles the sheet — everything inside the Revit API context, with no WPF
    /// and no dialogs, so the panel item and the MCP tools run the same code (docs/adr/0004).
    /// </summary>
    /// <remarks>
    /// <para>
    /// One outer <see cref="TransactionGroup"/> covers the whole phase, because the two stages cannot
    /// be undone separately and mean nothing apart: the legend view has to exist and be committed
    /// before <see cref="RevitSheetWriter.Assemble"/> can put it on a sheet, and
    /// <c>Assemble</c> opens a transaction group of its own. So <c>dryRun</c> is rolled back
    /// <em>here</em>, by this group — <c>Assemble(dryRun: true)</c> only rolls back its own, which
    /// would leave the legend view behind, and letting the legend roll itself back would make the
    /// sheet preview report「找不到要放上圖紙的視圖」 for a view the real run would have had.
    /// </para>
    /// <para>
    /// Nothing here judges 符合／未符合: the summary, the legend and both plans only print and
    /// compare what the stored run already decided (AGENT.md §3).
    /// </para>
    /// </remarks>
    internal static class FireReviewDocumentModel
    {
        /// <summary>
        /// What can be documented, from a scan that has already been taken. Reads nothing further
        /// and opens no transaction, so the panel can grey out its button and an agent can ask,
        /// without a run that creates views and rolls them back to find out.
        /// </summary>
        /// <remarks>
        /// The judgement itself is <see cref="DocumentationEligibility"/>'s (spec 12.4); this only
        /// hands it what the scan read.
        /// </remarks>
        public static DocumentationEligibility Read(FireReviewScan scan, DocumentationSettings settings)
        {
            if (scan == null) throw new ArgumentNullException(nameof(scan));

            return DocumentationEligibility.Of(scan.StoredTable, scan.PackageStaleness, settings ?? DocumentationSettings.Default);
        }

        /// <summary>
        /// What this project offers the two settings that pick something out of it — the Title Blocks
        /// and the legend's View Templates. Reads only; opens no transaction.
        /// </summary>
        /// <remarks>
        /// Here rather than in each adapter because both need the same two lists and neither may
        /// enumerate them itself: the spelling of a Title Block's name
        /// (<see cref="RevitTitleBlockCatalog"/>) and which templates can apply to a legend
        /// (<see cref="RevitLegendWriter.Templates"/>) are each decided in exactly one place, and the
        /// run resolves the chosen name through those same two classes (AGENT.md 原則 4).
        /// </remarks>
        public static DocumentationChoices ReadChoices(Document document)
        {
            if (document == null) throw new ArgumentNullException(nameof(document));

            var legends = new RevitLegendWriter(document);
            return new DocumentationChoices(
                new RevitTitleBlockCatalog(document).Options(),
                legends.Templates(),
                legends.Availability());
        }

        /// <summary><see cref="Produce"/>, with an unexpected exception turned into a blocked result.</summary>
        public static FireReviewDocumentResult TryProduce(
            Document document,
            FireReviewScan scan,
            DocumentationSettings settings,
            SheetLayoutMode mode = SheetLayoutMode.KeepManualPositions,
            bool dryRun = false,
            IReadOnlyDictionary<string, SheetRegion> placements = null)
        {
            try
            {
                return Produce(document, scan, settings, mode, dryRun, placements);
            }
            catch (Exception exception)
            {
                return new FireReviewDocumentResult
                {
                    Blocked = "製作圖說時發生錯誤：" + exception.Message,
                    IsPreview = dryRun,
                    Notes = new DocumentationNotes()
                };
            }
        }

        /// <summary>
        /// 產生防火檢討圖說: the legend view and the sheet, as one undo step.
        /// </summary>
        /// <param name="scan">
        /// The scan the review itself works from (<see cref="FireReviewModel.Scan"/>), so the stored
        /// run, its 過期 judgement and the package all come from one reading of the model rather than
        /// a second one that could disagree with the review table the user is looking at.
        /// </param>
        /// <param name="mode">
        /// 「重新排版」 is <see cref="SheetLayoutMode.Relayout"/>; the default keeps the positions the
        /// user moved viewports to (spec 12.3).
        /// </param>
        /// <param name="dryRun">
        /// Builds everything, reports it, and leaves the model exactly as it was. The only way to
        /// document a 過期 result, and what the layout preview and the MCP verification run use.
        /// </param>
        /// <param name="placements">
        /// Where the user put each viewport in 排版預覽, keyed by <see cref="ReviewSheetSlots"/>
        /// (<see cref="SheetLayout.Regions"/>). Every slot it names is placed there, so the sheet is
        /// the arrangement that was confirmed; <paramref name="mode"/> then has nothing left to
        /// decide, because the preview was itself produced under it. Null for a run nobody arranged
        /// by hand, which is every MCP run and 產生圖說 straight from the window.
        /// </param>
        public static FireReviewDocumentResult Produce(
            Document document,
            FireReviewScan scan,
            DocumentationSettings settings,
            SheetLayoutMode mode = SheetLayoutMode.KeepManualPositions,
            bool dryRun = false,
            IReadOnlyDictionary<string, SheetRegion> placements = null)
        {
            if (document == null) throw new ArgumentNullException(nameof(document));
            if (scan == null) throw new ArgumentNullException(nameof(scan));

            settings = settings ?? DocumentationSettings.Default;

            // A scan that failed never got as far as a package, and its own reason is the accurate
            // one: saying「還沒有檢討紀錄」 about a package that is no longer in the model would send
            // the user to 開始檢討, which cannot run either.
            if (scan.Failure != null) return Stopped(scan.Failure, null, dryRun);
            if (scan.Package == null) return Stopped("這個檢討套件已經不在模型中，請重新執行「防火區劃設定」。", null, dryRun);

            var reading = Read(scan, settings);

            if (reading.Blocked != null)
                return Stopped(reading.Blocked, reading.Summary, dryRun);
            if (!dryRun && reading.StaleBlock != null)
                return Stopped(reading.StaleBlock, reading.Summary, false);

            var notes = new DocumentationNotes();
            var package = scan.Package;
            var summary = reading.Summary;

            if (reading.StaleBlock != null) notes.Note(summary.StalenessNote);

            var legendModel = ReviewLegend.Build(summary, Zones(document, package, notes), Markup(scan, notes));
            var drawing = legendModel.Draw(settings);

            var legendWriter = new RevitLegendWriter(document);
            var host = legendWriter.Decide(settings.LegendTemplateName);
            var legendPlan = LegendUpdatePlan.Build(
                legendModel,
                ReviewOutputNaming.Legend(AreaSchemeName(document, package), SourcePlanName(document, package)),
                package.LegendViewUniqueIds,
                legendWriter.Read(package),
                legendWriter.IsViewNameTaken,
                host,
                // The drawing, not the rows: what the adapter will draw and read back are the
                // wrapped lines, so that is what「已經是這樣了」has to be compared against.
                drawing);

            var sheetWriter = new RevitSheetWriter(document);
            var result = new FireReviewDocumentResult
            {
                IsPreview = dryRun,
                Summary = summary,
                Legend = legendModel,
                Drawing = drawing,
                LegendHost = host,
                LegendPlan = legendPlan,
                Notes = notes,
                Package = package
            };

            using (var group = new TransactionGroup(document, "產生防火檢討圖說"))
            {
                group.Start();
                try
                {
                    result.LegendApplied = ApplyLegend(document, legendWriter, legendPlan, drawing, host, result);

                    if (!AssembleSheet(document, sheetWriter, settings, mode, dryRun, placements, result))
                    {
                        // No 圖說 may be kept — nothing to put on paper, or the sheet that was built
                        // measured out unusable — and AssembleSheet has already said why. The whole
                        // group goes, so the legend printed above is undone with it (驗證清單 C-32).
                        group.RollBack();
                        return Discarded(result);
                    }

                    if (dryRun)
                    {
                        group.RollBack();
                        return Discarded(result);
                    }

                    if (group.Assimilate() != TransactionStatus.Committed)
                    {
                        result.Blocked = "Revit 未能提交防火檢討圖說，模型沒有變更。";
                        result.Saved = false;
                        result.Package = package;
                        return Discarded(result);
                    }

                    return result;
                }
                catch (Exception exception)
                {
                    if (group.GetStatus() == TransactionStatus.Started) group.RollBack();

                    result.Blocked = "製作圖說時發生錯誤，已整批復原，模型沒有變更。";
                    result.Saved = false;
                    result.Package = package;
                    result = Discarded(result);
                    notes.Manual(
                        "防火檢討圖說",
                        "Revit 回報：" + exception.Message,
                        "請確認模型未被鎖定（Worksharing 借用）、目前沒有開著的對話框，再重新產生圖說");
                    return result;
                }
            }
        }

        /// <summary>
        /// Said once, for every path that rolls the outer group back: the model kept nothing of this
        /// run, so the result may not go on naming what it produced (驗證清單 C-33).
        /// </summary>
        /// <remarks>
        /// <para>
        /// Both halves need it, for the same reason and at different moments.
        /// <see cref="RevitLegendWriter"/> hands back ids from inside a transaction it committed and
        /// cannot see the group above it being undone. <see cref="SheetAssemblyResult"/> withholds
        /// its sheet's id on the four outcomes that know they kept nothing
        /// (<c>Preview</c>, <c>RolledBack</c>, <c>BlockedByMeasured</c>, <c>Stopped</c>) — but
        /// <c>Complete()</c> is handed back while this group is still open, so the commit it cannot
        /// make and the exception after it are undone behind its back
        /// (<see cref="SheetAssemblyResult.AsRolledBack"/>, which is a no-op on the four that
        /// already name no sheet).
        /// </para>
        /// <para>
        /// Here rather than in each reader, which is where it used to be: the MCP mapping withheld
        /// the ids on a <c>dryRun</c> and nowhere else, so the rollbacks that are not previews —
        /// a 排版 that had to be dealt with first, a commit Revit refused — went on reporting a
        /// legend view and a sheet that were no longer in the model.
        /// </para>
        /// </remarks>
        private static FireReviewDocumentResult Discarded(FireReviewDocumentResult result)
        {
            if (result.LegendApplied != null) result.LegendApplied = result.LegendApplied.Discarded();
            if (result.Sheet != null) result.Sheet = result.Sheet.AsRolledBack(result.Blocked);
            return result;
        }

        // ---- the two halves of a run ---------------------------------------------------------

        /// <summary>
        /// 圖例: creates or updates the legend views inside the caller's transaction group
        /// (ARCHITECTURE §6.2.14).
        /// </summary>
        /// <remarks>
        /// Its own transaction, and committed before the sheet is assembled:
        /// <see cref="RevitLegendWriter.Apply"/> deliberately does not open one — it has to be able
        /// to run inside the group — and <see cref="RevitSheetWriter.Assemble"/> opens a group of its
        /// own, which a transaction left open here would make illegal.
        /// </remarks>
        private static LegendApplyResult ApplyLegend(
            Document document,
            RevitLegendWriter legendWriter,
            LegendUpdatePlan legendPlan,
            LegendDrawing drawing,
            LegendTemplateChoice host,
            FireReviewDocumentResult result)
        {
            using (var transaction = new Transaction(document, "建立或更新防火檢討圖例"))
            {
                transaction.Start();
                var applied = legendWriter.Apply(legendPlan, drawing, result.Package, host, result.Notes);
                transaction.Commit();
                return applied;
            }
        }

        /// <summary>
        /// 圖紙: works out the arrangement, carries it out, and records what came of it on
        /// <paramref name="result"/> — <see cref="FireReviewDocumentResult.Layout"/>,
        /// <see cref="FireReviewDocumentResult.SheetPlan"/>,
        /// <see cref="FireReviewDocumentResult.Sheet"/> and, when the package's own record changed,
        /// <see cref="FireReviewDocumentResult.Package"/> (ARCHITECTURE §6.2.14).
        /// </summary>
        /// <remarks>
        /// Reads the legend half's output off <paramref name="result"/> rather than taking it apart
        /// again as parameters: it is already there, and the one thing that must not be read from it
        /// is the package, which this method itself replaces at the end.
        /// </remarks>
        /// <returns>
        /// False when no 圖說 may be kept — there was nothing to put on paper, the sheet was built
        /// and what was measured off it cannot stand (驗證清單 C-32), or the assembly came back with
        /// no sheet for any other reason (驗證清單 C-34) — in which case
        /// <see cref="FireReviewDocumentResult.Blocked"/> says so and the caller rolls the run back.
        /// There is no fourth answer: every path that ends without a readable sheet ends with the
        /// whole run undone, 圖例 included (ARCHITECTURE §6.2.18).
        /// </returns>
        private static bool AssembleSheet(
            Document document,
            RevitSheetWriter sheetWriter,
            DocumentationSettings settings,
            SheetLayoutMode mode,
            bool dryRun,
            IReadOnlyDictionary<string, SheetRegion> placements,
            FireReviewDocumentResult result)
        {
            var package = result.Package;
            var notes = result.Notes;
            var legendApplied = result.LegendApplied;

            var titleBlock = sheetWriter.TitleBlocks.Decide(settings.TitleBlockTypeName);
            var template = sheetWriter.TitleBlocks.Measure(
                settings.Layout, sheetWriter.TitleBlocks.Pick(titleBlock), notes);

            var views = Views(document, package, settings, legendApplied, notes);
            if (views.Count == 0)
            {
                // Nothing to put on paper: no plan, no legend, no diagram. A sheet would still be
                // created, named and numbered, and would be empty — so the run stops here instead,
                // and the reasons are already in the notes.
                result.Blocked = "這次沒有任何可以放上圖紙的視圖，因此沒有建立圖說圖紙；原因見下面的註記與需人工處理的項目。";
                return false;
            }

            var viewsBySlotKey = views.ToDictionary(pair => pair.Key, pair => pair.Value.Id, StringComparer.Ordinal);
            var viewUniqueIds = views.ToDictionary(pair => pair.Key, pair => pair.Value.UniqueId, StringComparer.Ordinal);

            var readback = sheetWriter.Read(package, viewsBySlotKey, notes);

            // An arrangement the user confirmed in 排版預覽 replaces both the positions read back off
            // the sheet and the mode: it was produced under that mode, and 「重新排版」 inside the
            // preview has already had its say. Every slot it names is therefore a manual position,
            // which is the one reading under which the sheet comes out as the window drew it.
            var arranged = placements != null && placements.Count > 0;
            var layout = SheetLayout.Arrange(
                template,
                Requests(views, result.Legend, settings),
                arranged ? placements : readback.ManualRegions,
                arranged ? SheetLayoutMode.KeepManualPositions : mode);
            layout = layout.WithReportedIssues(sheetWriter.Inspect(layout, viewsBySlotKey, readback));
            result.Layout = layout;

            var sheetPlan = BuildSheetPlan(
                document, sheetWriter, settings, layout, viewUniqueIds, package, readback, titleBlock);
            result.SheetPlan = sheetPlan;
            result.Layout = sheetPlan.Layout;

            // 量測趟 (驗證清單 C-29): a viewport's size is only knowable once Revit has built it, and
            // a 圖例 is printed at the size it is rather than scaled to fit — so a column too narrow
            // for it can only be found out by building the sheet, reading the sizes back and
            // arranging again. This trial rolls its own transaction group back, so nothing of it
            // reaches the model; the legend this run printed sits in a committed transaction of its
            // own and is untouched by that rollback.
            SheetAssemblyResult measured = null;
            if (layout.CouldRearrangeToFitMeasured && !sheetPlan.BlockedByLayout)
            {
                measured = sheetWriter.Assemble(
                    sheetPlan, package.PackageId, titleBlock, viewsBySlotKey, readback, notes, dryRun: true);

                var rearranged = measured.MeasuredLayout?.RearrangedToFitMeasured();

                // Reference equality, not a comparison of regions: RearrangedToFitMeasured hands
                // back the very same layout when nothing came out needing more room, and a slot's
                // reserved region is never equal to the measurement taken inside it anyway.
                if (rearranged != null && !ReferenceEquals(rearranged, measured.MeasuredLayout))
                {
                    // 驗證清單 C-35: whether the plan really did lose room is read off the two
                    // arrangements rather than assumed from the fact that a minimum was raised. The
                    // side column widens only as far as leaves the plan one legible slot, so a
                    // column already at that ceiling takes nothing from the plan — and the run must
                    // not then announce a narrower plan and a recalculated scale that never
                    // happened (SheetLayout.GivesRescaledContentDifferentRoomThan). Both sides are
                    // reservations, which is what makes them comparable (ARCHITECTURE §6.2.17).
                    notes.Note(rearranged.GivesRescaledContentDifferentRoomThan(sheetPlan.Layout)
                        ? "有視埠量回來的實際尺寸超出原本配給它的欄位，已依量回的尺寸重新排版一次才製作圖紙；" +
                          "檢討平面圖分到的空間因此改變，它的比例也跟著重新計算。"
                        : "有視埠量回來的實際尺寸超出原本配給它的欄位，已依量回的尺寸重新排版一次才製作圖紙；" +
                          "檢討平面圖分到的空間沒有因此改變，它的比例也維持原樣。");

                    layout = rearranged;
                    sheetPlan = BuildSheetPlan(
                        document, sheetWriter, settings, layout, viewUniqueIds, package, readback, titleBlock);
                    result.SheetPlan = sheetPlan;
                    result.Layout = sheetPlan.Layout;

                    // What was measured is about the arrangement that has just been replaced, so it
                    // cannot stand in for the run — one more pass, and by contract only one.
                    measured = null;
                }
            }

            // The trial is the run itself when the caller only asked what would happen and the
            // arrangement it measured still stands. Anything else gets built again: either the
            // arrangement changed under it, or this run is the real one and the trial undid itself.
            var sheet = dryRun && measured != null
                ? measured
                : sheetWriter.Assemble(
                    sheetPlan, package.PackageId, titleBlock, viewsBySlotKey, readback, notes, dryRun);
            result.Sheet = sheet;

            // What the window and the MCP tool report is the arrangement measured off the viewports
            // Revit built, whenever there was anything to measure: a viewport's size is the view's
            // extent divided by its scale, so the paper that was reserved is a statement about a
            // sheet nobody built (RevitSheetWriter.Measure, 驗證清單 C-26).
            result.Layout = sheet.MeasuredLayout ?? sheetPlan.Layout;

            // 驗證清單 C-32: the arrangement that came out has something that must be dealt with
            // first. The sheet writer has already rolled its own assembly back; the whole run goes
            // with it, legend included, so a 圖說 is either in the model as a readable sheet or not
            // at all — and the headline says so instead of counting the viewports it would have
            // written. The numbers to act on are in the 圖紙排版 block, which reads the measured
            // layout set just above.
            if (sheet.BlockedByMeasuredLayout)
            {
                result.Blocked = dryRun
                    ? "視埠實際做出來的尺寸會造成圖紙排版有必須先處理的問題，正式產生時會停下來、不會寫入模型；" +
                      "詳見下面的「圖紙排版」清單。"
                    : "視埠實際做出來的尺寸造成圖紙排版有必須先處理的問題，因此沒有寫入這次的圖說，模型沒有變更；" +
                      "詳見下面的「圖紙排版」清單。";
                return false;
            }

            // 驗證清單 C-34: the assembly came back with no sheet at all — the paper reserved cannot
            // hold what this run has to put on it (SheetAssemblyPlan.BlockedByLayout), the sheet
            // could neither be found nor created, or Revit refused a transaction and the writer
            // undid its own work. None of those leaves a readable 圖說 behind, so none of them may
            // leave the 圖例 behind either: the whole run goes, by the same rule as the measured
            // block above and as the run that had nothing to put on paper (ARCHITECTURE §6.2.18).
            // Returning false is also what keeps the package from being saved remembering legend
            // ids with no sheet to show them on, and what makes the report say 「沒有產生圖說」
            // instead of counting the viewports it never wrote.
            if (sheet.IsStopped)
            {
                result.Blocked = (dryRun
                    ? "正式產生時會停下來、不會寫入模型："
                    : "沒有寫入這次的圖說，模型沒有變更：") + sheet.FatalError;
                return false;
            }

            // Written back even when no legend was printed: the ids of legends the user has since
            // deleted have to stop being remembered, or the package carries them for ever. A preview
            // writes nothing at all — the views it made are about to be rolled back, so their ids
            // would name nothing.
            var updated = sheet.Remember(package).WithLegendViews(legendApplied.RememberedUniqueIds);
            if (!dryRun && (sheet.RequiresPackageUpdate || !SameIds(package.LegendViewUniqueIds, legendApplied.RememberedUniqueIds)))
            {
                using (var transaction = new Transaction(document, "更新防火檢討圖說紀錄"))
                {
                    transaction.Start();
                    new RevitReviewPackageRepository(document).Save(updated);
                    transaction.Commit();
                }

                result.Package = updated;
                result.Saved = true;
            }

            return true;
        }

        /// <summary>
        /// What the run will do to the sheet for a given arrangement. Its own method because the
        /// arrangement can be settled twice — once from the paper the template reserves and once
        /// from the sizes measured off the viewports Revit built (驗證清單 C-29) — and both passes
        /// have to plan the sheet the same way, down to the name and number it would be given.
        /// </summary>
        private static SheetAssemblyPlan BuildSheetPlan(
            Document document,
            RevitSheetWriter sheetWriter,
            DocumentationSettings settings,
            SheetLayout layout,
            IReadOnlyDictionary<string, string> viewUniqueIds,
            ReviewPackage package,
            SheetReadback readback,
            SheetTitleBlockChoice titleBlock) =>
            SheetAssemblyPlan.Build(
                layout,
                ReviewOutputNaming.Sheet(AreaSchemeName(document, package), SourcePlanName(document, package)),
                ReviewOutputNaming.SheetNumber(settings.SheetNumberPrefix, LevelName(document, package)),
                viewUniqueIds,
                package.SheetUniqueId,
                readback.Existing,
                titleBlock,
                sheetWriter.IsSheetNameTaken,
                sheetWriter.IsSheetNumberTaken);

        // ---- what goes in which slot ---------------------------------------------------------

        /// <summary>
        /// The views the sheet shows, keyed by slot, in <see cref="ReviewSheetSlots.All"/>'s order.
        /// </summary>
        /// <remarks>
        /// A slot whose view is not there is left out rather than requested empty: an empty slot
        /// would reserve paper, plan a viewport and then fail inside the assembly transaction with
        /// 「找不到要放上圖紙的視圖」, which reads as a fault rather than as the absence it is. Why it
        /// is absent goes into <paramref name="notes"/> instead.
        /// </remarks>
        private static List<KeyValuePair<string, View>> Views(
            Document document,
            ReviewPackage package,
            DocumentationSettings settings,
            LegendApplyResult legend,
            DocumentationNotes notes)
        {
            var views = new List<KeyValuePair<string, View>>();

            // Spec 12.3「Area Plan 或專用檢討平面圖」: the marked review view when the review made one,
            // the Area Plan otherwise — the marks are what the legend's colours explain.
            var plan = (View)new RevitReviewViewMarker(document).FindView(package.PackageId)
                       ?? Resolve<View>(document, package.AreaPlanUniqueId);
            if (plan != null) views.Add(new KeyValuePair<string, View>(ReviewSheetSlots.Plan, plan));
            else
                notes.Manual(
                    "檢討平面圖",
                    "找不到這個工作包的檢討視圖，也找不到它的 Area Plan，本次圖紙沒有平面圖",
                    "請重新執行「防火區劃設定」建立 Area Plan，或執行「開始檢討」產生檢討視圖，再重新產生圖說");

            if (legend.HasView)
            {
                var view = Resolve<View>(document, legend.ViewUniqueId);
                if (view != null) views.Add(new KeyValuePair<string, View>(ReviewSheetSlots.Legend, view));
            }

            // No note when the legend is missing: Apply has already said why, and spec 12.2's legend
            // is the one thing this phase never fails silently about.
            if (settings.IncludeSingleLineDiagram)
            {
                var diagram = Resolve<ViewDrafting>(document, package.DraftingViewUniqueId);
                if (diagram != null) views.Add(new KeyValuePair<string, View>(ReviewSheetSlots.Diagram, diagram));
                else
                    notes.Note("這個工作包還沒有區劃單線圖視圖，本次圖紙只放平面圖與圖例。");
            }

            return views;
        }

        /// <summary>
        /// How much paper each slot asks for. The legend's size comes from the drawing it will
        /// actually print (<see cref="ReviewLegendModel.SlotRequest"/>), never from a second guess;
        /// the other two leave it to the template's minimum readable size.
        /// </summary>
        private static IReadOnlyList<SheetSlotRequest> Requests(
            IEnumerable<KeyValuePair<string, View>> views,
            ReviewLegendModel legend,
            DocumentationSettings settings)
        {
            var requests = new List<SheetSlotRequest>();

            foreach (var pair in views)
            {
                switch (pair.Key)
                {
                    case ReviewSheetSlots.Plan:
                        requests.Add(new SheetSlotRequest(ReviewSheetSlots.Plan, SheetSlotKind.ReviewPlan));
                        break;
                    case ReviewSheetSlots.Legend:
                        requests.Add(legend.SlotRequest(ReviewSheetSlots.Legend, settings, isOptional: true));
                        break;
                    case ReviewSheetSlots.Diagram:
                        requests.Add(new SheetSlotRequest(
                            ReviewSheetSlots.Diagram, SheetSlotKind.SingleLineDiagram, isOptional: true));
                        break;
                }
            }

            return requests;
        }

        // ---- what the legend is built from ---------------------------------------------------

        /// <summary>
        /// The package's Areas as they are coloured now, for the 區劃底色 lines of the colour block.
        /// Null rather than empty when they could not be read: the block then explains only what the
        /// review itself paints, instead of claiming the package has no coloured 區劃.
        /// </summary>
        private static IReadOnlyList<WrittenZoneArea> Zones(Document document, ReviewPackage package, DocumentationNotes notes)
        {
            if (package.AreaPlanUniqueId == null) return null;

            try
            {
                return new RevitWrittenZoneReader(document).Read(package.PackageId, package.AreaPlanUniqueId);
            }
            catch (Exception exception)
            {
                notes.Note("無法讀取區劃底色，圖例的顏色說明只會說明檢討標示的顏色（" + exception.Message + "）。");
                return null;
            }
        }

        /// <summary>
        /// What the review view actually draws, so the colour block names this drawing's marks and
        /// counts them. Null when the candidates could not be read or the plan could not be built —
        /// the block then falls back to what red means on a drawing that has any.
        /// </summary>
        private static ReviewMarkupPlan Markup(FireReviewScan scan, DocumentationNotes notes)
        {
            if (scan.Candidates == null || scan.StoredTable == null) return null;

            var plan = ReviewMarkupPlan.Build(scan.StoredTable, scan.Candidates.Zones);
            if (plan.IsSuccess) return plan.Value;

            notes.Note("圖例的顏色說明無法逐類報出數量（" + plan.Error.Message + "）。");
            return null;
        }

        // ---- names ---------------------------------------------------------------------------

        private static string AreaSchemeName(Document document, ReviewPackage package) =>
            Resolve<AreaScheme>(document, package.AreaSchemeUniqueId)?.Name;

        private static string SourcePlanName(Document document, ReviewPackage package) =>
            Resolve<View>(document, package.SourceFloorPlanUniqueId)?.Name;

        /// <summary>
        /// The storey the sheet number carries (<c>FR-3F</c>). Taken from the Area Plan first,
        /// because that is the view the review is about; the source floor plan is the fallback for a
        /// package whose Area Plan has been deleted.
        /// </summary>
        private static string LevelName(Document document, ReviewPackage package) =>
            Resolve<ViewPlan>(document, package.AreaPlanUniqueId)?.GenLevel?.Name
            ?? Resolve<ViewPlan>(document, package.SourceFloorPlanUniqueId)?.GenLevel?.Name;

        private static T Resolve<T>(Document document, string uniqueId) where T : Element
        {
            if (string.IsNullOrWhiteSpace(uniqueId)) return null;

            var element = document.GetElement(uniqueId) as T;
            return element is View view && view.IsTemplate ? null : element;
        }

        private static bool SameIds(IReadOnlyList<string> stored, IReadOnlyList<string> wanted) =>
            stored.Count == wanted.Count && !stored.Where((id, index) => !string.Equals(id, wanted[index], StringComparison.Ordinal)).Any();

        private static FireReviewDocumentResult Stopped(string blocked, ReviewSummary summary, bool dryRun) =>
            new FireReviewDocumentResult
            {
                Blocked = blocked,
                Summary = summary,
                IsPreview = dryRun,
                Notes = new DocumentationNotes()
            };
    }
}
