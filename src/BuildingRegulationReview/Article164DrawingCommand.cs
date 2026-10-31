using System;
using System.Collections.Generic;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using BuildingRegulationReview.Application.Documentation;
using BuildingRegulationReview.Documentation;
using BuildingRegulationReview.Domain.Geometry;

namespace BuildingRegulationReview
{
    internal static class Article164DrawingCommand
    {
        /// <summary>
        /// The two slots of a 第 164 條 sheet. Local to this tool: nothing records them, unlike the
        /// 防火檢討's <see cref="ReviewSheetSlots"/>, which every viewport it places carries.
        /// </summary>
        private const string PlanSlotKey = "article164-plan";
        private const string LegendSlotKey = "article164-legend";

        internal static Result Run(UIApplication application, ref string message)
        {
            var doc = application.ActiveUIDocument?.Document;
            if (doc == null) { message = "找不到目前的 Revit 文件。"; return Result.Failed; }

            var run = Article164ReviewSession.GetResult(doc);
            if (run == null)
            {
                message = "請先在本次 Revit 工作階段對目前模型執行「開始檢討」，通過後才能製作圖說。";
                return Result.Failed;
            }
            if (!run.Compliant)
            {
                message = "上一次「開始檢討」結果為不符合，無法製作圖說；請先調整設計並重新檢討至符合為止。";
                return Result.Failed;
            }
            if (run.FootprintSilhouette == null || run.FootprintSilhouette.Count == 0)
            {
                message = "上一次「開始檢討」沒有成功建立建物平面投影輪廓，無法製作圖說；請重新執行開始檢討並確認牆／樓板幾何正常。";
                return Result.Failed;
            }

            var titleBlockWindow = new Article164TitleBlockWindow(doc);
            if (titleBlockWindow.ShowDialog() != true) return Result.Cancelled;

            try
            {
                var builder = new Article164DrawingBuilder(doc, run);

                ViewSheet sheet;
                using (var tx = new Transaction(doc, "第164條圖說製作－建立圖紙"))
                {
                    tx.Start();
                    sheet = builder.CreateSheetShell(titleBlockWindow.SelectedTitleBlockTypeId);
                    tx.Commit();
                }

                var textSizeFeet = UnitUtils.ConvertToInternalUnits(titleBlockWindow.TextSizeMillimeters, UnitTypeId.Millimeters);

                var paperBounds = builder.GetTitleBlockBounds(sheet);
                var paperWidth = paperBounds.Max.X - paperBounds.Min.X;
                var paperHeight = paperBounds.Max.Y - paperBounds.Min.Y;
                if (paperWidth <= 0 || paperHeight <= 0)
                {
                    message = "無法量出這張圖紙的圖框大小，因此無法排版；請確認圖框族群已載入並放在圖紙上。";
                    return Result.Failed;
                }

                var (planWidth, planHeight) = Article164DrawingBuilder.ComputePlanBoxSize(paperWidth, paperHeight);
                var (legendWidth, legendHeight) = builder.EstimateLegendBoxSize(textSizeFeet);

                var previewWindow = new SheetLayoutPreviewWindow(
                    ArrangeOnPaper(paperWidth, paperHeight, planWidth, planHeight, legendWidth, legendHeight),
                    "第 164 條圖說排版預覽",
                    "按「確定」後就依這個排版把平面視圖與圖例放上圖紙。");
                if (previewWindow.ShowDialog() != true) return Result.Cancelled;

                // The paper the user actually left each box on, which is what the plan is scaled to
                // and what the legend's size is judged against — not the estimate the preview opened
                // with, which 「重新排版」 may have replaced.
                var planBox = SlotSizeFeet(previewWindow.Layout, PlanSlotKey);
                var legendBox = SlotSizeFeet(previewWindow.Layout, LegendSlotKey);

                double actualLegendWidth, actualLegendHeight;
                using (var tx = new Transaction(doc, "第164條圖說製作－排版"))
                {
                    tx.Start();
                    var scale = builder.ComputePlanViewScale(planBox.WidthFeet, planBox.HeightFeet);
                    builder.ApplyPlanViewScale(scale);
                    var (legendView, actualWidth, actualHeight) = builder.CreateLegendView(textSizeFeet);
                    actualLegendWidth = actualWidth;
                    actualLegendHeight = actualHeight;
                    var planView = builder.GetPlanView();

                    var planCenter = new XYZ(paperBounds.Min.X + planBox.CenterXFeet, paperBounds.Min.Y + planBox.CenterYFeet, 0);
                    var legendCenter = new XYZ(paperBounds.Min.X + legendBox.CenterXFeet, paperBounds.Min.Y + legendBox.CenterYFeet, 0);
                    Viewport.Create(doc, sheet.Id, planView.Id, planCenter);
                    var legendViewport = Viewport.Create(doc, sheet.Id, legendView.Id, legendCenter);
                    legendViewport.ChangeTypeId(builder.GetOrCreateNoTitleViewportType(legendViewport));
                    tx.Commit();
                }

                var sizeMismatch = actualLegendWidth > legendBox.WidthFeet * 1.15 || actualLegendHeight > legendBox.HeightFeet * 1.15;
                var overflowNote = sizeMismatch
                    ? "\n\n提醒：圖例實際大小比排版預覽時的估計大，可能與平面圖重疊，建議重新執行圖說製作並在預覽視窗預留更大的圖例空間。"
                    : string.Empty;
                TaskDialog.Show("圖說製作", "已建立第164條檢討圖說（平面視圖＋圖例＋圖紙）。" + overflowNote);
                return Result.Succeeded;
            }
            catch (System.Exception ex)
            {
                message = ex.Message;
                return Result.Failed;
            }
        }

        /// <summary>
        /// The two boxes where this tool has always opened the preview with them — the plan inset
        /// from the left edge, the legend from the right, both centred up the page — expressed as a
        /// <see cref="SheetLayout"/> so the shared preview window can draw them and check them
        /// (DESIGN.md §4.1).
        /// </summary>
        /// <remarks>
        /// <para>
        /// No margin and no reserved region: <c>GetTitleBlockBounds</c> measures the title block's
        /// own extent, and nothing in the API says which strip of it holds the text. Inventing one
        /// would warn about covering a title block that may not be there, so this tool keeps the
        /// whole paper available, as it always has.
        /// </para>
        /// <para>
        /// Both boxes are handed to <see cref="SheetLayout.Arrange"/> as manual positions, which is
        /// what makes the preview open on exactly these two boxes rather than on the automatic
        /// two-column arrangement. 「重新排版」 in the window is the way to that one.
        /// </para>
        /// </remarks>
        private static SheetLayout ArrangeOnPaper(
            double paperWidthFeet,
            double paperHeightFeet,
            double planWidthFeet,
            double planHeightFeet,
            double legendWidthFeet,
            double legendHeightFeet)
        {
            var template = new SheetLayoutTemplate(
                PlanUnits.FeetToMillimeters(paperWidthFeet),
                PlanUnits.FeetToMillimeters(paperHeightFeet),
                marginMm: 0);

            // Resolved first: the template floors every box at its minimum readable size, and a
            // region smaller than the request it belongs to would be reported as 放不下 before the
            // user had moved anything.
            var plan = template.Resolve(new SheetSlotRequest(
                PlanSlotKey,
                SheetSlotKind.ReviewPlan,
                "平面圖",
                PlanUnits.FeetToMillimeters(planWidthFeet),
                PlanUnits.FeetToMillimeters(planHeightFeet)));

            var legend = template.Resolve(new SheetSlotRequest(
                LegendSlotKey,
                SheetSlotKind.Legend,
                "圖例",
                PlanUnits.FeetToMillimeters(legendWidthFeet),
                PlanUnits.FeetToMillimeters(legendHeightFeet)));

            var insetMm = template.PaperWidthMm * 0.03;
            var regions = new Dictionary<string, SheetRegion>(StringComparer.Ordinal)
            {
                [PlanSlotKey] = AgainstEdge(template, plan, insetMm, againstLeftEdge: true),
                [LegendSlotKey] = AgainstEdge(template, legend, insetMm, againstLeftEdge: false)
            };

            return SheetLayout.Arrange(template, new[] { plan, legend }, regions);
        }

        /// <summary>
        /// One box inset from the left or the right edge and centred up the page. A box wider or
        /// taller than the paper is cut down to it: the paper is the one thing the user cannot drag
        /// their way out of, and the layout reports what will not fit.
        /// </summary>
        private static SheetRegion AgainstEdge(
            SheetLayoutTemplate template,
            SheetSlotRequest request,
            double insetMm,
            bool againstLeftEdge)
        {
            var width = Math.Min(request.MinWidthMm, template.PaperWidthMm);
            var height = Math.Min(request.MinHeightMm, template.PaperHeightMm);
            var furthestLeft = Math.Max(0, template.PaperWidthMm - width);

            return new SheetRegion(
                againstLeftEdge ? Math.Min(insetMm, furthestLeft) : Math.Max(0, furthestLeft - insetMm),
                Math.Max(0, (template.PaperHeightMm - height) / 2),
                width,
                height);
        }

        /// <summary>Where one slot ended up, back in the feet Revit places a viewport in.</summary>
        private static (double CenterXFeet, double CenterYFeet, double WidthFeet, double HeightFeet) SlotSizeFeet(
            SheetLayout layout,
            string slotKey)
        {
            // Both slots are put in by this command and 重新排版 keeps every request, so a missing one
            // would be a bug here rather than anything the user did — said plainly instead of
            // surfacing as a NullReferenceException from inside a transaction.
            var slot = layout.Slot(slotKey)
                ?? throw new InvalidOperationException(
                    $"The sheet layout has no slot '{slotKey}'; it was arranged from a plan that asked for one.");

            var region = slot.Region;
            return (
                PlanUnits.MillimetersToFeet(region.CenterXMm),
                PlanUnits.MillimetersToFeet(region.CenterYMm),
                PlanUnits.MillimetersToFeet(region.WidthMm),
                PlanUnits.MillimetersToFeet(region.HeightMm));
        }
    }
}
