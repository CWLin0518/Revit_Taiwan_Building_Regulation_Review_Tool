using System.Collections.Generic;
using System.Linq;
using BuildingRegulationReview.Application.Documentation;
using BuildingRegulationReview.Application.Reviews;
using BuildingRegulationReview.Domain.ReviewPackages;
using BuildingRegulationReview.Domain.Reviews;
using BuildingRegulationReview.FireReview;
using BuildingRegulationReview.Mcp.Json;

// 兩個命名空間各有一個 ReviewTableSection，而這個檔案兩個都要用（Reviews 的是檢討結果表的檢討項目
// 區塊，Documentation 的是送審檢討表的一節）。別名放在這裡而不是把其中一個改名：Documentation 那一個
// 有十個同字首的兄弟型別（ReviewTableSymbol、ReviewTableClause、ReviewTableVerdict…），改一個會讓
// 整族名稱不一致，改一族則是上百處編輯換不到任何行為（ARCHITECTURE §6.2.25）。
using ReviewTableSection = BuildingRegulationReview.Application.Documentation.ReviewTableSection;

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
            ["reviewTableColumns"] = settings.ReviewTableColumns,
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
        /// The seven sections of the 防火區劃檢討表 (table spec §3.2), each saying who decided it.
        /// </summary>
        /// <param name="legend">
        /// The table this run built, or null when nothing was recomputed — the readback tool's case.
        /// Null gives the seven sections' fixed half only (<see cref="ReviewTableSections.All"/>) and
        /// says so in <c>fromThisRun</c>; it never guesses an applicability or a conclusion, because
        /// those are what that one run's results decided and re-deriving them here would be a second
        /// answer to a question only the use case may answer (AGENT.md §3).
        /// </param>
        /// <remarks>
        /// <c>source</c> is the field this exists for. Five of the seven sections print the statute
        /// and a blank for a person to sign (<see cref="ReviewTableSections.ManualVerdictText"/>);
        /// an agent that read those as the tool's own findings would report 七節全部檢討完畢 off a
        /// table where five were never checked (table spec §5.2, ARCHITECTURE §6.2.21). The statute
        /// bodies are deliberately left out — they are constants, identical on every sheet, and
        /// printing all twenty-odd paragraphs would bury the two fields that differ per run; the
        /// citations say which clauses are there and <c>rules/compartment-review-table.md</c> §2.1
        /// carries the words.
        /// </remarks>
        public static JsonObject ReviewTable(ReviewLegendModel legend)
        {
            var sections = new JsonArray();
            foreach (var definition in ReviewTableSections.All)
                sections.Add(Section(definition, legend?.Section(definition.Kind)));

            return new JsonObject
            {
                // 「這張表是這一趟算出來的」還是「只有七節的固定部分」：讀回工具不重算圖說，所以它
                // 回得出每一節是誰判定的，但回不出本案適不適用——代理要分得出自己讀到的是哪一種。
                ["fromThisRun"] = legend != null,
                ["sectionCount"] = ReviewTableSections.Count,
                ["automaticCount"] = ReviewTableSections.All
                    .Count(definition => definition.Source == ReviewTableSectionSource.Automatic),
                ["manualCount"] = ReviewTableSections.All
                    .Count(definition => definition.Source == ReviewTableSectionSource.Manual),

                // 人工節印的那一行空格，逐字給出去：代理比對圖例讀回的行時，靠它認出「這一行是等人簽
                // 的空格」，而不是把它當成某種判定結果。
                ["manualVerdictText"] = ReviewTableSections.ManualVerdictText,
                ["sections"] = sections
            };
        }

        /// <summary>
        /// What a section says when the tool that produced it does not recompute the table —
        /// <c>fire_review_document_get_output</c>. Said out loud rather than left to a missing key,
        /// and it names where the answer does come from.
        /// </summary>
        internal const string UnavailableWithoutRun =
            "本案適用性與結論不在讀回工具的範圍內（這一趟沒有重算圖說），請改用 fire_review_document_run（可先 dryRun=true）取得。";

        private static JsonValue Section(ReviewTableSectionDefinition definition, ReviewTableSection section)
        {
            var result = new JsonObject
            {
                ["kind"] = JsonValue.Of(definition.Kind),
                ["ordinal"] = definition.Ordinal,
                ["ordinalText"] = definition.OrdinalText,
                ["title"] = definition.Title,
                ["legalReference"] = definition.LegalReference,
                ["heading"] = definition.HeadingText,
                ["source"] = JsonValue.Of(definition.Source),
                ["sourceText"] = ReviewTableSectionSourceText.Label(definition.Source),
                ["clauseCount"] = definition.Clauses.Count,
                ["clauseCitations"] = JsonValue.Array(definition.Clauses.Select(clause => clause.Citation)),
                ["notes"] = JsonValue.Array(definition.Notes),
                ["symbol"] = Symbol(section?.Symbol ?? definition.Symbol)
            };

            if (section == null)
            {
                // 「這個工具給不出來」要說出來，不能用缺鍵表示：缺鍵在代理端讀成 undefined，
                // `section.verdict.length === 0` 這種最自然的寫法會把它當成「這一節沒有任何發現」。
                // 父層的 fromThisRun 不夠顯眼，所以每一節自己也講一次，並指出去哪裡拿（V-48 第 4 項）。
                result["fromThisRun"] = false;
                result["applicability"] = null;
                result["verdict"] = null;
                result["lines"] = null;
                result["text"] = null;
                result["unavailable"] = UnavailableWithoutRun;
                return result;
            }

            result["fromThisRun"] = true;

            // 適用性的三個狀態不折成兩個：「本案不適用」與「本案資料不足」是兩個不同的發現，理由也
            // 一併給出去（根 SPEC §18 第 5 項）。文字一律是 Application 層寫的，這裡不另外造句。
            result["applicability"] = new JsonObject
            {
                ["kind"] = JsonValue.Of(section.Applicability.Kind),
                ["isApplicable"] = section.Applicability.IsApplicable,
                ["reason"] = section.Applicability.Reason,
                ["text"] = section.Applicability.Text
            };

            // 這是「算出來的結論」，不等於「印在圖紙上的結論」：不適用的節只印未符合與待確認的列
            // （ReviewTableSection.PrintedLines），符合的列算得出來但不印。兩者差在哪裡逐列講明，
            // 代理才不會把 verdict 的列數當成 lines 的列數，或反過來以為沒印就是沒算。
            var findings = section.Findings;
            result["verdict"] = new JsonArray(section.Verdict.Select(row => (JsonValue)new JsonObject
            {
                ["text"] = row.Text,
                ["label"] = row.Label,
                ["value"] = row.Value,
                ["status"] = JsonValue.Of(row.Status),
                ["statusText"] = row.Status.HasValue ? ReviewStatusText.Label(row.Status.Value) : null,
                ["isFinding"] = findings.Contains(row),
                ["printed"] = section.Applicability.IsApplicable || findings.Contains(row),

                // 讀者從一個未符合追回結果靠的就是這個，所以明細列一定要帶得出去（表格規格 §5.1）。
                ["resultId"] = JsonValue.Of(row.ResultId)
            }));
            result["findingCount"] = findings.Count;

            result["lines"] = JsonValue.Array(section.Lines);
            result["text"] = section.SummaryText;
            return result;
        }

        private static JsonValue Symbol(ReviewTableSymbol symbol) => new JsonObject
        {
            ["name"] = symbol.IsNone ? null : symbol.Name,
            ["isNone"] = symbol.IsNone,

            // 圖例樣本與平面圖的區劃著色取的是同一個鍵，所以代理驗「表上的樣本與圖上的網格是同一種」
            // 要讀的是這個，不是名稱（§6.2.24）。
            ["styleKey"] = symbol.StyleKey,
            ["text"] = symbol.Text
        };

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
                // 這裡照 LegendApplyResult 身上的值直說就好。圖例是先建立並 commit、最後才由外層
                // group 整批復原的（ARCHITECTURE §6.2.8），所以「被復原掉的圖例不許再被提起」這條
                // 規則由 FireReviewDocumentModel.Discarded 在復原的那一刻執行——試跑與其他每一條
                // 復原路徑都走它（驗證清單 C-33）。在這裡再判斷一次，等於把同一條規則記在兩個地方。
                ["legend"] = legend == null ? JsonValue.Null : new JsonObject
                {
                    ["hasView"] = legend.HasView,
                    ["viewUniqueId"] = legend.ViewUniqueId,
                    ["viewElementId"] = ReviewElementReference.ElementIdOf(legend.ViewUniqueId),
                    ["created"] = legend.Created,
                    ["failure"] = legend.Failure,
                    ["rememberedUniqueIds"] = JsonValue.Array(legend.RememberedUniqueIds)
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
