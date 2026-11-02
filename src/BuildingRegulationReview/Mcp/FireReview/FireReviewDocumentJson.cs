using System.Collections.Generic;
using System.Linq;
using BuildingRegulationReview.Application.Documentation;
using BuildingRegulationReview.Application.Reviews;
using BuildingRegulationReview.Domain.ReviewPackages;
using BuildingRegulationReview.FireReview;
using BuildingRegulationReview.Mcp.Json;

namespace BuildingRegulationReview.Mcp.FireReview
{
    /// <summary>
    /// 製作圖說 (spec 12) as JSON, built from the same objects the panel's window renders —
    /// <see cref="DocumentationEligibility"/>, <see cref="DocumentationReport"/>,
    /// <see cref="FireReviewDocumentResult"/> — so an agent reads what a user would see, field by
    /// field.
    /// </summary>
    /// <remarks>
    /// The wording is never written here. Every line an agent reads back comes from
    /// <see cref="DocumentationReport"/>, which both adapters share for exactly that reason
    /// (AGENT.md 原則 1): a second spelling of「圖例沒有印出來」 in this file would be a second answer
    /// to the same question. What this class adds is the machine-readable part a window has no use
    /// for — UniqueIds, millimetres, counts — so the agent can go and look at what the run left.
    /// </remarks>
    internal static class FireReviewDocumentJson
    {
        /// <summary>Whether a 圖說 may be produced, and why not when it may not (spec 12.4).</summary>
        public static JsonObject Eligibility(DocumentationEligibility reading) => new JsonObject
        {
            ["canPreview"] = reading.CanPreview,
            ["canIssue"] = reading.CanIssue,
            ["blocked"] = reading.Blocked,
            ["staleBlock"] = reading.StaleBlock,
            ["reason"] = reading.Reason,
            ["summary"] = Summary(reading.Summary)
        };

        /// <summary>
        /// 圖說設定 as the run read them, echoed back so an agent can see what its parameters became
        /// — including the two it did not pass and the width an omitted 圖例寬度上限 resolved to.
        /// </summary>
        public static JsonObject Settings(DocumentationSettings settings) => new JsonObject
        {
            ["text"] = settings.ToString(),
            ["schemaVersion"] = settings.SchemaVersion,
            ["textHeightMm"] = settings.TextHeightMm,
            ["areaDecimals"] = settings.AreaDecimals,
            ["titleBlockTypeName"] = settings.TitleBlockTypeName,
            ["legendTemplateName"] = settings.LegendTemplateName,
            ["includeSingleLineDiagram"] = settings.IncludeSingleLineDiagram,
            ["sheetNumberPrefix"] = settings.SheetNumberPrefix,
            ["legendMaxWidthMm"] = settings.LegendMaxWidthMm,
            // What the legend was actually laid out to, which is the answer an agent needs when it
            // passed no width: the column the paper leaves beside the plan.
            ["legendWidthLimitMm"] = settings.LegendWidthLimitMm,
            ["maxRowLines"] = settings.MaxRowLines,
            ["paperWidthMm"] = settings.Layout.PaperWidthMm,
            ["paperHeightMm"] = settings.Layout.PaperHeightMm
        };

        /// <summary>
        /// What this project offers the two settings that name something in it — the same two lists
        /// the panel's dropdowns hold, so an agent picks a 圖框 or a 圖例樣板 from what is there
        /// instead of guessing a name (原則 1).
        /// </summary>
        public static JsonObject Choices(DocumentationChoices choices) => new JsonObject
        {
            ["titleBlockTypeNames"] = JsonValue.Array(choices.TitleBlocks.Select(option => option.Name)),
            ["legendHost"] = JsonValue.Of(choices.LegendHost),
            ["legendHostText"] = choices.LegendHost.HasValue
                ? LegendHostKindText.Describe(choices.LegendHost.Value)
                : null,
            ["hasLegendView"] = choices.LegendHosts.HasLegendView,
            ["hasDraftingViewType"] = choices.LegendHosts.HasDraftingViewType,
            // Only the templates that can apply to the host this project will use; a Legend template
            // cannot be applied to a Drafting View, so offering it would be offering a warning.
            ["legendTemplateNames"] = JsonValue.Array(choices.ForHost.Select(option => option.Name)),
            ["summary"] = choices.ToString()
        };

        /// <summary>The 檢討摘要 the sheet would print; null when there is no completed run to print.</summary>
        public static JsonValue Summary(ReviewSummary summary)
        {
            if (summary == null) return JsonValue.Null;

            return new JsonObject
            {
                ["text"] = summary.ToString(),
                ["runId"] = JsonValue.Of(summary.RunId),
                ["verdict"] = JsonValue.Of(summary.Verdict),
                ["verdictText"] = ReviewVerdictText.Label(summary.Verdict),
                ["counts"] = FireReviewJson.Counts(summary.Counts),
                ["reviewedAtUtc"] = JsonValue.Of(summary.ReviewedAtUtc),
                ["reviewedAtText"] = summary.ReviewedAtText,
                ["ruleSetId"] = summary.RuleSetId,
                ["ruleSetVersion"] = summary.RuleSetVersion,
                ["isStale"] = summary.IsStale,
                ["staleReasons"] = JsonValue.Array(summary.StaleReasons),
                ["notes"] = JsonValue.Array(summary.Notes),
                ["inferredComparatorCount"] = summary.InferredComparatorCount,
                ["sections"] = new JsonArray(summary.Sections.Select(section => (JsonValue)new JsonObject
                {
                    ["checkType"] = section.CheckType,
                    ["title"] = section.Title,
                    ["heading"] = section.Heading,
                    ["verdict"] = JsonValue.Of(section.Verdict),
                    ["verdictText"] = ReviewVerdictText.Label(section.Verdict),
                    ["counts"] = FireReviewJson.Counts(section.Counts),
                    ["staleCount"] = section.StaleCount,
                    ["rowCount"] = section.Rows.Count
                }))
            };
        }

        /// <summary>
        /// The report the window shows, block by block, with each block's lines capped at
        /// <paramref name="lineLimit"/>.
        /// </summary>
        /// <remarks>
        /// 逐項結果 carries one line per thing the assembly did, so a sheet with three viewports on it
        /// already prints more than the agent needs by default. <c>lineCount</c> and
        /// <c>truncated</c> always tell the truth about how many there were (B-04).
        /// </remarks>
        public static JsonObject Report(DocumentationReport report, int lineLimit, bool includeText)
        {
            var sections = new JsonArray();
            foreach (var section in report.Sections)
            {
                sections.Add(new JsonObject
                {
                    ["title"] = section.Title,
                    ["lineCount"] = section.Lines.Count,
                    ["truncated"] = section.Lines.Count > lineLimit,
                    ["lines"] = JsonValue.Array(section.Lines.Take(lineLimit))
                });
            }

            var result = new JsonObject
            {
                ["headline"] = report.Headline,
                ["isBlocked"] = report.IsBlocked,
                ["isPreview"] = report.IsPreview,
                ["sections"] = sections
            };

            if (includeText) result["text"] = report.Text;
            return result;
        }

        /// <summary>
        /// What the run left in the model, for an agent that has to go and look at it: the sheet, the
        /// legend view, the arrangement they were placed by, and whether the package's record of them
        /// was written.
        /// </summary>
        public static JsonObject Produced(FireReviewDocumentResult result)
        {
            var sheet = result.Sheet;
            var legend = result.LegendApplied;
            var plan = result.SheetPlan;

            // 試跑時圖例的 id 不回傳。圖例是先建立並 commit、最後才由外層 group 整批復原的
            // （ARCHITECTURE §6.2.8），所以 LegendApplyResult 身上的 id 在試跑結束後指向一個
            // 已經不存在的元素。圖紙那邊因為 SheetAssemblyResult.SheetUniqueId 在 preview 本來就是
            // null 而不會有這個問題；圖例的 writer 不知道自己在不在試跑裡，所以這條規則記在這裡。
            var legendIdsResolve = !result.IsPreview;

            return new JsonObject
            {
                // Saved is the package's record of its outputs, not the sheet: a preview writes
                // neither, and a run that reached the sheet can still have nothing new to remember.
                ["saved"] = result.Saved,
                ["isComplete"] = result.IsComplete,
                ["sheet"] = sheet == null ? JsonValue.Null : new JsonObject
                {
                    ["summary"] = sheet.Summary,
                    ["uniqueId"] = sheet.SheetUniqueId,
                    ["elementId"] = ReviewElementReference.ElementIdOf(sheet.SheetUniqueId),
                    ["name"] = plan?.Sheet?.Name,
                    ["number"] = plan?.Sheet?.Number,
                    ["created"] = sheet.SheetCreated,
                    ["isPreview"] = sheet.IsPreview,
                    ["isRolledBack"] = sheet.IsRolledBack,
                    ["isStopped"] = sheet.IsStopped,

                    // 計畫階段就擋下來的排版問題，和圖紙做出來、量過才知道不合，是兩件事，代理要能
                    // 分得出自己讀到的是哪一種：前者在任何東西被建立之前就測得到，整趟不會開始；
                    // 後者只有量回的排版看得到（配給的紙張容不容得下，要做出來才知道），會讓已經做好
                    // 的圖紙整批復原（驗證清單 C-32）。兩個都是 false 而 isStopped 為真，就是別的原因。
                    ["blockedByLayout"] = plan?.BlockedByLayout,
                    ["blockedByMeasuredLayout"] = sheet.BlockedByMeasuredLayout,
                    ["fatalError"] = sheet.FatalError,
                    ["failedCount"] = sheet.FailedCount,
                    ["problems"] = JsonValue.Array(sheet.Problems.Select(item => item.Text))
                },
                ["legend"] = legend == null ? JsonValue.Null : new JsonObject
                {
                    ["hasView"] = legend.HasView,
                    ["viewUniqueId"] = legendIdsResolve ? (JsonValue)legend.ViewUniqueId : JsonValue.Null,
                    ["viewElementId"] = legendIdsResolve
                        ? (JsonValue)ReviewElementReference.ElementIdOf(legend.ViewUniqueId)
                        : JsonValue.Null,
                    ["created"] = legend.Created,
                    ["failure"] = legend.Failure,

                    // 試跑沒有寫回工作包（saved=false），而這份清單的第一筆正是會被復原掉的那個圖例，
                    // 所以試跑時回空陣列，不要讓代理以為這些 id 已經被記住了。
                    ["rememberedUniqueIds"] = legendIdsResolve
                        ? JsonValue.Array(legend.RememberedUniqueIds)
                        : new JsonArray()
                },
                ["layout"] = result.Layout == null ? JsonValue.Null : Layout(result.Layout)
            };
        }

        /// <summary>Where each viewport went, and every issue reported against the arrangement.</summary>
        public static JsonObject Layout(SheetLayout layout) => new JsonObject
        {
            ["summary"] = layout.Summary,
            ["canBePlaced"] = layout.CanBePlaced,
            ["hasManualPositions"] = layout.HasManualPositions,

            // Whether these regions were read off the viewports Revit built or are the paper that
            // was reserved for them: the two differ whenever a view's extent divided by its scale
            // is not the size of its slot, so an agent checking the arrangement has to be able to
            // tell which it is looking at (驗證清單 C-26).
            ["isMeasured"] = layout.IsMeasured,
            ["paperWidthMm"] = layout.Template.PaperWidthMm,
            ["paperHeightMm"] = layout.Template.PaperHeightMm,
            ["slots"] = new JsonArray(layout.Slots.Select(slot => (JsonValue)new JsonObject
            {
                ["key"] = slot.Key,
                ["label"] = slot.Label,
                ["kind"] = JsonValue.Of(slot.Kind),
                ["kindText"] = SheetSlotKindText.Label(slot.Kind),
                ["placement"] = JsonValue.Of(slot.Placement),
                ["isOptional"] = slot.IsOptional,
                ["isBelowMinimum"] = slot.IsBelowMinimum,
                ["leftMm"] = slot.Region.LeftMm,
                ["bottomMm"] = slot.Region.BottomMm,
                ["widthMm"] = slot.Region.WidthMm,
                ["heightMm"] = slot.Region.HeightMm
            })),
            ["issues"] = new JsonArray(layout.Issues.Select(issue => (JsonValue)new JsonObject
            {
                ["kind"] = JsonValue.Of(issue.Kind),
                ["severity"] = JsonValue.Of(issue.Severity),
                ["isBlocking"] = issue.IsBlocking,
                ["slotKeys"] = JsonValue.Array(issue.SlotKeys),
                ["message"] = issue.Message,
                ["remedy"] = issue.Remedy,
                ["text"] = issue.Text
            }))
        };

        /// <summary>
        /// The 圖說 that is in the model now, as the readback found it: what the package remembers,
        /// and what is actually there.
        /// </summary>
        /// <remarks>
        /// An id the package still carries for a sheet or legend the user has since deleted is the
        /// thing this answers that a run cannot: the run would quietly build a new one, and both
        /// 「它記得什麼」 and 「那裡有什麼」 have to be readable for the difference to be checkable
        /// (spec 12.4「重跑不新增重複 Sheet」).
        /// </remarks>
        public static JsonObject Existing(
            ReviewPackage package,
            ExistingSheet sheet,
            IReadOnlyList<ExistingLegendView> legends,
            IReadOnlyList<string> notes)
        {
            return new JsonObject
            {
                ["remembered"] = new JsonObject
                {
                    ["sheetUniqueId"] = package.SheetUniqueId,
                    ["legendViewUniqueIds"] = JsonValue.Array(package.LegendViewUniqueIds),
                    ["draftingViewUniqueId"] = package.DraftingViewUniqueId
                },
                ["sheet"] = sheet == null ? JsonValue.Null : new JsonObject
                {
                    ["uniqueId"] = sheet.UniqueId,
                    ["elementId"] = ReviewElementReference.ElementIdOf(sheet.UniqueId),
                    ["number"] = sheet.Number,
                    ["name"] = sheet.Name,
                    // 外掛建立的圖紙才會被重跑更新；沒有這個標記的圖紙一律另建一張（不改別人的圖）。
                    ["isManaged"] = sheet.IsManaged,
                    ["titleBlockName"] = sheet.TitleBlockName,
                    ["titleBlockCount"] = sheet.TitleBlockCount,
                    ["viewports"] = new JsonArray(sheet.Viewports.Select(viewport => (JsonValue)new JsonObject
                    {
                        ["viewUniqueId"] = viewport.ViewUniqueId,
                        ["viewElementId"] = ReviewElementReference.ElementIdOf(viewport.ViewUniqueId),
                        ["viewName"] = viewport.ViewName,
                        ["isManaged"] = viewport.IsManaged,
                        ["leftMm"] = viewport.Region.LeftMm,
                        ["bottomMm"] = viewport.Region.BottomMm,
                        ["widthMm"] = viewport.Region.WidthMm,
                        ["heightMm"] = viewport.Region.HeightMm
                    }))
                },
                ["legends"] = new JsonArray(legends.Select(legend => (JsonValue)new JsonObject
                {
                    ["uniqueId"] = legend.UniqueId,
                    ["elementId"] = ReviewElementReference.ElementIdOf(legend.UniqueId),
                    ["name"] = legend.Name,
                    ["host"] = JsonValue.Of(legend.Host),
                    ["lineCount"] = legend.Content.Lines.Count,
                    ["swatchCount"] = legend.Content.Swatches.Count,
                    ["otherSheetName"] = legend.OtherSheetName
                })),
                ["missingLegendUniqueIds"] = JsonValue.Array(package.LegendViewUniqueIds
                    .Where(id => !legends.Any(legend => string.Equals(legend.UniqueId, id, System.StringComparison.Ordinal)))),
                ["notes"] = JsonValue.Array(notes)
            };
        }
    }
}
