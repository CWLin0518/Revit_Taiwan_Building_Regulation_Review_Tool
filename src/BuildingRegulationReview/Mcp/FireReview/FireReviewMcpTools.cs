using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using BuildingRegulationReview.Application.Checks;
using BuildingRegulationReview.Application.Documentation;
using BuildingRegulationReview.Application.Parameters;
using BuildingRegulationReview.Application.Reviews;
using BuildingRegulationReview.Domain.Reviews;
using BuildingRegulationReview.FireReview;
using BuildingRegulationReview.Mcp.Json;
using BuildingRegulationReview.Mcp.Tools;
using BuildingRegulationReview.Revit.Documentation;
using BuildingRegulationReview.Revit.Parameters;

namespace BuildingRegulationReview.Mcp.FireReview
{
    /// <summary>
    /// 防火區劃檢討 and 防火參數批次設定 as MCP tools. Each one calls what the window's button calls
    /// (<see cref="FireReviewModel"/>, <see cref="FireReviewParameterDraft"/>,
    /// <see cref="RevitFireReviewParameterWriter"/>); nothing here decides anything about the review.
    /// </summary>
    internal sealed class FireReviewMcpTools : IMcpToolModule
    {
        private readonly RevitMcpDispatcher _dispatcher;

        public FireReviewMcpTools(RevitMcpDispatcher dispatcher) =>
            _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));

        public IEnumerable<IMcpTool> Tools => new IMcpTool[]
        {
            new ListPackagesTool(_dispatcher),
            new ScanParametersTool(_dispatcher),
            new SetParametersTool(_dispatcher),
            new CheckTool(_dispatcher),
            new RunTool(_dispatcher),
            new GetResultsTool(_dispatcher),
            new DescribeResultTool(_dispatcher),
            new DocumentCheckTool(_dispatcher),
            new DocumentRunTool(_dispatcher),
            new DocumentOutputTool(_dispatcher)
        };

        // ---- shared argument handling -------------------------------------------------------

        private const string PackageIdDescription =
            "檢討套件 ID（fire_review_list_packages 的 packageId）。專案只有一個套件時可省略。";

        private static JsonObject PackageIdSchema() => JsonSchema.String(PackageIdDescription);

        /// <summary>The package the call is about: the one named, or the only one there is.</summary>
        private static FireReviewPackageResolution ResolvePackage(Document document, McpToolArguments arguments)
        {
            var packages = FireReviewModel.AvailablePackages(document);
            var requested = arguments.OptionalGuid("packageId");

            if (requested.HasValue)
            {
                var package = packages.Package(requested.Value);
                if (package != null) return new FireReviewPackageResolution(package.PackageId, packages);
                throw new McpToolException(
                    "找不到這個檢討套件，或它的 Area Plan 已被刪除。" + (packages.HiddenNotice == null ? string.Empty : " " + packages.HiddenNotice),
                    new JsonObject { ["packages"] = PackageList(document, packages) });
            }

            if (packages.Choices.Count == 1) return new FireReviewPackageResolution(packages.Choices[0].PackageId, packages);

            if (packages.Choices.Count == 0)
            {
                throw new McpToolException(
                    "這個專案還沒有可檢討的套件，請先在 Revit 執行「防火區劃設定」與「防火區劃編輯器」。" +
                    (packages.HiddenNotice == null ? string.Empty : " " + packages.HiddenNotice));
            }

            throw new McpToolException("專案有多個檢討套件，請用 packageId 指定其中一個。",
                new JsonObject { ["packages"] = PackageList(document, packages) });
        }

        private static JsonArray PackageList(Document document, FireReviewPackageList packages)
        {
            var list = new JsonArray();
            foreach (var choice in packages.Choices)
            {
                var package = packages.Package(choice.PackageId);
                if (package != null) list.Add(FireReviewJson.Package(package, FireReviewModel.LabelOf(document, package)));
            }
            return list;
        }

        /// <summary>A scan that failed outright is a tool error; one that ran says what it found, blocking items included.</summary>
        private static FireReviewScan Scan(Document document, Guid packageId, bool acceptRuleSetUpdate)
        {
            var scan = FireReviewModel.TryScan(document, packageId, acceptRuleSetUpdate);
            if (scan.Failure != null) throw new McpToolException(scan.Failure);
            return scan;
        }

        private static JsonObject CheckFreshnessSchema(bool fallback) => JsonSchema.Boolean(
            "是否重新讀取模型判定哪些項目需更新（與視窗開啟時相同，大模型可能要數十秒）。false 時直接讀儲存的結果，" +
            "快，但不會標示需更新。", fallback);

        /// <summary>
        /// The latest run as a 檢討表: judged against the model through a full pre-scan, as the window
        /// does, or — when the caller only needs what was stored — read straight from the model's
        /// storage, which is what lets an agent walk many results without a pre-scan each time.
        /// </summary>
        private static StoredResult ReadStored(Document document, FireReviewPackageResolution resolution, bool checkFreshness)
        {
            if (checkFreshness)
            {
                var scan = Scan(document, resolution.PackageId, acceptRuleSetUpdate: false);
                return new StoredResult(FireReviewJson.Package(scan.Package, scan.PackageLabel), scan.StoredTable, freshnessChecked: true);
            }

            var package = resolution.Packages.Package(resolution.PackageId);
            ReviewRun latest;
            try
            {
                latest = FireReviewModel.LatestRun(document, resolution.PackageId);
            }
            catch (Exception exception)
            {
                throw new McpToolException("上一次的檢討紀錄無法讀取：" + exception.Message);
            }

            return new StoredResult(FireReviewJson.Package(package, FireReviewModel.LabelOf(document, package)),
                latest == null ? null : ReviewTable.Build(latest), freshnessChecked: false);
        }

        private sealed class StoredResult
        {
            public StoredResult(JsonObject package, ReviewTable table, bool freshnessChecked)
            {
                Package = package;
                Table = table;
                FreshnessChecked = freshnessChecked;
            }

            public JsonObject Package { get; }
            public ReviewTable Table { get; }
            public bool FreshnessChecked { get; }
        }

        private static JsonObject ScanSummary(FireReviewScan scan) => new JsonObject
        {
            ["package"] = FireReviewJson.Package(scan.Package, scan.PackageLabel),
            ["ruleSet"] = scan.RuleSet.IsSuccess ? FireReviewJson.RuleSet(scan.RuleSet.Value.RuleSet) : JsonValue.Null,
            ["ruleSetError"] = scan.RuleSet.IsFailure ? scan.RuleSet.Error.Message : null,
            ["prescanSeconds"] = scan.Prescan.TotalSeconds,
            ["readiness"] = FireReviewJson.Readiness(scan.Readiness)
        };

        private static readonly IReadOnlyList<string> StatusBandNames =
            ReviewStatusBands.All.Select(band => band.ToString()).ToList();

        private static JsonObject FilterSchemaProperties(JsonObject properties, int defaultLimit)
        {
            properties["statuses"] = JsonSchema.Array(
                JsonSchema.Enum("狀態類別", StatusBandNames),
                "只列出這些狀態類別的項目：Fail＝未符合、Pending＝待確認（資料不足／人工覆核／未檢討）、Pass＝符合、NotApplicable＝不適用。省略表示全部。統計數字永遠是全部項目。");
            properties["checkType"] = JsonSchema.Enum("只列出這個檢討項目。", ReviewTable.CheckTypes);
            properties["search"] = JsonSchema.String("全文搜尋：元素編號、類型名稱、區劃名稱、圖號、條文、規則編號、說明；空白分隔的詞必須全部命中。");
            properties["staleOnly"] = JsonSchema.Boolean("只列出需更新的項目。", false);
            properties["limit"] = JsonSchema.Integer("最多列出幾筆項目。", 0, 2000, defaultLimit);
            return properties;
        }

        private static ReviewTableFilter Filter(McpToolArguments arguments)
        {
            var bands = new List<ReviewStatusBand>();
            foreach (var name in arguments.OptionalStrings("statuses"))
            {
                if (!Enum.TryParse(name, ignoreCase: true, out ReviewStatusBand band) || !Enum.IsDefined(typeof(ReviewStatusBand), band))
                    throw new McpToolException($"statuses 只能是 {string.Join("、", StatusBandNames)}，收到「{name}」。");
                bands.Add(band);
            }

            var checkType = arguments.OptionalString("checkType");
            if (checkType != null && !ReviewTable.CheckTypes.Contains(checkType, StringComparer.Ordinal))
                throw new McpToolException($"checkType 只能是 {string.Join("、", ReviewTable.CheckTypes)}。");

            return new ReviewTableFilter(bands, checkType, arguments.OptionalString("search"), arguments.OptionalBool("staleOnly", false));
        }

        /// <summary>
        /// 一次檢討的日誌可以有上百筆、每筆好幾百字，整包回傳會超過代理一次能讀的上限，連統計都看不到。
        /// 所以回傳的筆數由呼叫端決定，預設只給最重要的前
        /// <see cref="Application.Diagnostics.ReviewLogDigest.DefaultLimit"/> 筆（B-04）。
        /// </summary>
        private const string LogLimitDescription =
            "日誌最多回傳幾筆（依嚴重度遞減取前幾筆）。0＝只回統計不回 entries。" +
            "log.total、log.errors、log.warnings 永遠是全部的實情，被截斷時 log.truncated 為 true；" +
            "要看全部就把這個值開大。";

        private static JsonObject LogLimitSchema() => JsonSchema.Integer(
            LogLimitDescription, 0, 2000, Application.Diagnostics.ReviewLogDigest.DefaultLimit);

        private static int LogLimit(McpToolArguments arguments) =>
            arguments.OptionalInt("logLimit", Application.Diagnostics.ReviewLogDigest.DefaultLimit, 0, 2000);

        private static JsonObject AddLog(JsonObject result, int logLimit, params Application.Diagnostics.ReviewLog[] logs)
        {
            result["log"] = FireReviewJson.Log(logs.Where(log => log != null).SelectMany(log => log.Entries), logLimit);
            return result;
        }

        // ---- tools --------------------------------------------------------------------------

        private sealed class ListPackagesTool : RevitMcpTool
        {
            public ListPackagesTool(RevitMcpDispatcher dispatcher) : base(dispatcher) { }

            public override string Name => "fire_review_list_packages";
            public override string Title => "列出防火區劃檢討套件";

            public override string Description =>
                "列出目前專案中可以執行防火區劃檢討的套件（每個套件是一個樓層的 Area Plan）。" +
                "其他 fire_review_* 工具用回傳的 packageId 指定套件。不會修改模型。";

            public override JsonObject InputSchema => JsonSchema.Empty();
            public override McpToolAnnotations Annotations => McpToolAnnotations.ReadOnly;

            protected override McpToolResult Execute(UIApplication application, McpToolArguments arguments, CancellationToken cancellation)
            {
                var document = RequireProject(application);
                var packages = FireReviewModel.AvailablePackages(document);
                var list = PackageList(document, packages);
                return McpToolResult.Success(new JsonObject
                {
                    ["packages"] = list,
                    ["awaitingAreaPlan"] = packages.Selection.AwaitingAreaPlan.Count,
                    ["hiddenNotice"] = packages.HiddenNotice
                }, $"共 {list.Count} 個可檢討的套件。");
            }
        }

        private sealed class CheckTool : RevitMcpTool
        {
            public CheckTool(RevitMcpDispatcher dispatcher) : base(dispatcher) { }

            public override string Name => "fire_review_check";
            public override string Title => "防火區劃檢討前置檢查";

            public override string Description =>
                "執行「防火區劃檢討」視窗開啟時的前置掃描與前置檢查：讀取套件、規則集、候選元素與參數，回傳每一項" +
                "必須修正（Blocking）／建議確認（Warning）的項目與修正方式，以及 canRun。也會判定上一次檢討結果是否需更新。" +
                "會把『需更新』等狀態寫回套件（與視窗相同），但不會產生新的檢討結果。";

            public override JsonObject InputSchema => JsonSchema.Object(new JsonObject
            {
                ["packageId"] = PackageIdSchema(),
                ["acceptRuleSetUpdate"] = JsonSchema.Boolean(
                    "套件鎖定的規則集版本與外掛目前的不同時，是否改用目前版本（視窗的「改用目前規則版本」勾選框）。舊結果與人工覆寫會標示為需更新。", false),
                ["logLimit"] = LogLimitSchema()
            });

            public override McpToolAnnotations Annotations => McpToolAnnotations.Updates;
            protected override TimeSpan RunTimeout => TimeSpan.FromMinutes(10);

            protected override McpToolResult Execute(UIApplication application, McpToolArguments arguments, CancellationToken cancellation)
            {
                var document = RequireProject(application);
                var package = ResolvePackage(document, arguments);
                var scan = Scan(document, package.PackageId, arguments.OptionalBool("acceptRuleSetUpdate", false));

                var result = ScanSummary(scan);
                result["storedResult"] = scan.StoredTable == null ? JsonValue.Null : new JsonObject
                {
                    ["runId"] = JsonValue.Of(scan.StoredTable.RunId),
                    ["verdict"] = JsonValue.Of(scan.StoredTable.Verdict),
                    ["verdictText"] = ReviewVerdictText.Label(scan.StoredTable.Verdict),
                    ["counts"] = FireReviewJson.Counts(scan.StoredTable.Counts),
                    ["isStale"] = scan.StoredTable.IsStale,
                    ["staleReasons"] = JsonValue.Array(scan.StoredTable.StaleReasons)
                };
                return McpToolResult.Success(AddLog(result, LogLimit(arguments), scan.Log), scan.Readiness.Message);
            }
        }

        private sealed class RunTool : RevitMcpTool
        {
            public RunTool(RevitMcpDispatcher dispatcher) : base(dispatcher) { }

            public override string Name => "fire_review_run";
            public override string Title => "執行防火區劃檢討";

            public override string Description =>
                "與視窗的「開始檢討」相同：前置掃描 → 前置檢查 → 檢討防火區劃面積、區劃面積免除、構件防火時效、防火門窗、" +
                "帷幕牆區劃交接與垂直區劃 → 儲存結果並標示檢討視圖。前置檢查未通過時不執行，回傳必須修正的項目。" +
                "dryRun=true 時照常計算並回傳結果，但結束後整批復原，模型（含檢討紀錄與標示）完全不變——驗證時建議先用；" +
                "此時 saved.saved 為 false、saved.rolledBack 為 true，saved.mark.summary 仍是實際算出的標示結果。" +
                "回傳總狀態、各檢討項目統計與依篩選列出的項目；完整表格可再用 fire_review_get_results。";

            public override JsonObject InputSchema => JsonSchema.Object(FilterSchemaProperties(new JsonObject
            {
                ["packageId"] = PackageIdSchema(),
                ["acceptRuleSetUpdate"] = JsonSchema.Boolean("規則集版本不同時是否改用目前版本（同 fire_review_check）。", false),
                ["dryRun"] = JsonSchema.Boolean("只計算不留下任何變更。", false),
                ["logLimit"] = LogLimitSchema()
            }, defaultLimit: RunEntryLimit));

            /// <summary>
            /// 這個工具的回傳本來就帶著規則集、前置檢查、統計與日誌，項目再預設給五十筆就讀不完了。
            /// 看完整表格有 fire_review_get_results（預設 100 筆）；這裡預設少一點，要多再自己開大。
            /// matchedCount 與 truncated 照舊說出全部有幾筆（B-04）。
            /// </summary>
            private const int RunEntryLimit = 20;

            public override McpToolAnnotations Annotations => new McpToolAnnotations(readOnly: false, destructive: false, idempotent: false);

            protected override TimeSpan RunTimeout => TimeSpan.FromMinutes(10);

            protected override McpToolResult Execute(UIApplication application, McpToolArguments arguments, CancellationToken cancellation)
            {
                var document = RequireProject(application);
                var package = ResolvePackage(document, arguments);
                var accept = arguments.OptionalBool("acceptRuleSetUpdate", false);
                var dryRun = arguments.OptionalBool("dryRun", false);
                var filter = Filter(arguments);
                var limit = arguments.OptionalInt("limit", RunEntryLimit, 0, 2000);
                var logLimit = LogLimit(arguments);

                return WithDryRun(document, dryRun, "防火區劃檢討", () =>
                {
                    var scan = Scan(document, package.PackageId, accept);
                    var result = ScanSummary(scan);
                    result["dryRun"] = dryRun;

                    if (!FireReviewModel.CanRun(scan))
                    {
                        AddLog(result, logLimit, scan.Log);
                        return McpToolResult.Failure(scan.Readiness.Message, result);
                    }

                    var run = FireReviewModel.RunAndSave(document, scan, cancellation);
                    if (run.Outcome == null)
                    {
                        AddLog(result, logLimit, scan.Log);
                        return McpToolResult.Failure(run.Failure, result);
                    }

                    result["outcome"] = FireReviewJson.Outcome(run.Outcome);
                    // dryRun 時 saved.saved 回 false：整批在這個呼叫回傳之前就被復原了（B-05）。下面的
                    // 失敗判斷讀的是領域物件 run.Saved.Saved，不是這個 JSON，所以試跑仍然走 Success。
                    result["saved"] = FireReviewJson.Saved(run.Saved, rolledBack: dryRun);
                    if (run.Outcome.Table != null)
                        result["result"] = FireReviewJson.Table(run.Outcome.Table, filter, limit, includeGroups: false);
                    AddLog(result, logLimit, scan.Log, run.Outcome.Log, run.Saved?.Log);

                    if (!run.Outcome.IsCompleted) return McpToolResult.Failure(run.Outcome.Message, result);
                    if (run.Saved != null && !run.Saved.Saved)
                        return McpToolResult.Failure("檢討已完成，但結果沒有寫入模型（已整批復原）：" + run.Saved.Error, result);

                    return McpToolResult.Success(result, (dryRun ? "〔試跑，已復原〕" : string.Empty) + run.Outcome.Message);
                });
            }
        }

        private sealed class GetResultsTool : RevitMcpTool
        {
            public GetResultsTool(RevitMcpDispatcher dispatcher) : base(dispatcher) { }

            public override string Name => "fire_review_get_results";
            public override string Title => "讀取防火區劃檢討結果";

            public override string Description =>
                "讀取套件最近一次的檢討結果（檢討表），並依目前模型判定哪些項目需更新，與視窗開啟時看到的相同。" +
                "可依狀態、檢討項目、全文搜尋篩選；統計永遠是全部項目。單一項目的完整明細用 fire_review_describe_result。";

            public override JsonObject InputSchema => JsonSchema.Object(FilterSchemaProperties(new JsonObject
            {
                ["packageId"] = PackageIdSchema(),
                ["includeGroups"] = JsonSchema.Boolean("是否附上各檢討項目依區劃／類別／類型的分組統計。", true),
                ["checkFreshness"] = CheckFreshnessSchema(fallback: true)
            }, defaultLimit: 100));

            public override McpToolAnnotations Annotations => McpToolAnnotations.Updates;
            protected override TimeSpan RunTimeout => TimeSpan.FromMinutes(10);

            protected override McpToolResult Execute(UIApplication application, McpToolArguments arguments, CancellationToken cancellation)
            {
                var document = RequireProject(application);
                var package = ResolvePackage(document, arguments);
                var filter = Filter(arguments);
                var limit = arguments.OptionalInt("limit", 100, 0, 2000);
                var stored = ReadStored(document, package, arguments.OptionalBool("checkFreshness", true));

                var result = new JsonObject { ["package"] = stored.Package, ["freshnessChecked"] = stored.FreshnessChecked };
                if (stored.Table == null)
                {
                    result["result"] = JsonValue.Null;
                    return McpToolResult.Success(result, "這個套件尚未檢討。");
                }

                result["result"] = FireReviewJson.Table(stored.Table, filter, limit, arguments.OptionalBool("includeGroups", true));
                return McpToolResult.Success(result,
                    $"總狀態：{ReviewVerdictText.Label(stored.Table.Verdict)}（{stored.Table.Counts.Text}）。");
            }
        }

        private sealed class DescribeResultTool : RevitMcpTool
        {
            public DescribeResultTool(RevitMcpDispatcher dispatcher) : base(dispatcher) { }

            public override string Name => "fire_review_describe_result";
            public override string Title => "檢討項目明細";

            public override string Description =>
                "回傳檢討表中一個項目的完整明細（視窗右側明細面板的內容）：檢討對象、判定與理由、實際值與要求值、條文、規則與證據。";

            public override JsonObject InputSchema => JsonSchema.Object(new JsonObject
            {
                ["packageId"] = PackageIdSchema(),
                ["resultId"] = JsonSchema.String("項目的 resultId（fire_review_run／fire_review_get_results 回傳的 entries[].resultId）。"),
                ["checkFreshness"] = CheckFreshnessSchema(fallback: false)
            }, "resultId");

            public override McpToolAnnotations Annotations => McpToolAnnotations.Updates;
            protected override TimeSpan RunTimeout => TimeSpan.FromMinutes(10);

            protected override McpToolResult Execute(UIApplication application, McpToolArguments arguments, CancellationToken cancellation)
            {
                var document = RequireProject(application);
                var package = ResolvePackage(document, arguments);
                var resultId = arguments.RequireGuid("resultId");
                var stored = ReadStored(document, package, arguments.OptionalBool("checkFreshness", false));

                var table = stored.Table ?? throw new McpToolException("這個套件尚未檢討。");
                var entry = table.Entry(resultId) ?? throw new McpToolException("最近一次的檢討結果中沒有這個 resultId；結果可能已被新的檢討取代。");
                var mark = CurtainWallMarkNumbers.Of(CurtainWallMarkNumbers.Assign(table), entry.ResultId);
                var sections = ReviewEntryReport.Describe(table, entry, mark);

                return McpToolResult.Success(new JsonObject
                {
                    ["entry"] = FireReviewJson.Entry(entry, mark),
                    ["sections"] = FireReviewJson.Detail(sections),
                    ["text"] = ReviewEntryReport.ToText(sections)
                }, ReviewEntryReport.Headline(entry, mark));
            }
        }

        // ---- 製作圖說 (spec 12) --------------------------------------------------------------

        // Why 圖說製作 is three tools and not one: whether a stored run may be documented is a
        // question with an answer and no side effects (DocumentCheckTool), producing the 圖說 writes
        // views and a sheet (DocumentRunTool), and what is in the model now is neither — it is what
        // the agent has to read back to tell a rerun that updated one sheet from a rerun that built a
        // second (DocumentOutputTool).

        private const string DocumentLineLimitDescription =
            "報告的每一個區塊最多回傳幾行。lineCount 與 truncated 永遠說出全部有幾行；要看完整內容就把這個值開大。" +
            "0 表示只要行數不要內容：每個區塊回空的 lines 與 truncated=true，用來先看報告有多大。";

        private static JsonObject DocumentLineLimitSchema() => JsonSchema.Integer(
            DocumentLineLimitDescription, 0, 500, DocumentLineLimit);

        /// <summary>
        /// 逐項結果 prints one line per thing the assembly did and 註記 one per decision the run made
        /// for itself, so a whole report is readable but crowds out the fields around it. Twenty
        /// covers a normal three-viewport sheet whole.
        /// </summary>
        private const int DocumentLineLimit = 20;

        /// <summary>
        /// 圖說設定 as tool parameters: the same eleven fields the panel's 圖說設定 panel holds, added
        /// to whichever tool takes them so neither adapter offers a choice the other cannot make
        /// (原則 1). Returns the same object, for use inside <see cref="JsonSchema.Object"/>.
        /// </summary>
        /// <remarks>
        /// Every parameter is optional and every default is <see cref="DocumentationSettings"/>'s
        /// own, so a call that passes none behaves exactly as it did before these existed. The
        /// ranges are declared here as well as checked there: a schema that states 0.5–20 is what
        /// stops an agent from spending a call to find out.
        /// </remarks>
        private static JsonObject AddDocumentSettingsSchema(JsonObject properties)
        {
            properties["textHeightMm"] = JsonSchema.Number(
                "圖例與圖紙上文字印在紙上的高度（公釐）。",
                DocumentationSettings.MinTextHeightMm,
                DocumentationSettings.MaxTextHeightMm,
                DocumentationSettings.DefaultTextHeightMm);

            properties["areaDecimals"] = JsonSchema.Integer(
                "圖紙上所有面積統一印到幾位小數。",
                DocumentationSettings.MinAreaDecimals, ReviewValueText.MaxFixedDecimals,
                ReviewSummaryRow.DefaultDecimals);

            properties["titleBlockTypeName"] = JsonSchema.NullableString(
                "建立圖紙要用的圖框類型，格式是「家族名 : 類型名」；" +
                "可選的名稱見 fire_review_document_check 的 choices.titleBlockTypeNames。" +
                "null（預設）表示由工具挑一個，並在結果的註記裡說明用了哪一個。" +
                "指定了但專案裡找不到時不會換成別的，會建立沒有圖框的圖紙並回報。");

            properties["legendTemplateName"] = JsonSchema.NullableString(
                "建立圖例視圖要套用的視圖樣板名稱；可選的名稱見 fire_review_document_check 的 " +
                "choices.legendTemplateNames（已排除套不到本專案圖例的樣板）。null（預設）表示不套用視圖樣板。");

            properties["includeSingleLineDiagram"] = JsonSchema.Boolean(
                "把區劃單線圖放上圖紙（預設 true）。false 時圖紙上只有檢討平面圖與圖例。", true);

            properties["sheetNumberPrefix"] = JsonSchema.String(
                "圖號前綴，後面接樓層，例如 FR-3F。不可空白；預設 " +
                DocumentationSettings.DefaultSheetNumberPrefix + "。");

            properties["legendMaxWidthMm"] = JsonSchema.NullableNumber(
                "圖例印在紙上最多多寬（公釐）；超過的理由會斷行，不會被截掉。" +
                "null（預設）表示用圖框樣板在平面圖旁邊留下的欄寬，實際用到的寬度見回傳的 " +
                "settings.legendWidthLimitMm。",
                DocumentationSettings.MinLegendWidthMm,
                DocumentationSettings.MaxLegendWidthMm);

            properties["maxRowLines"] = JsonSchema.Integer(
                "圖例每一列最多印幾行，超出的部分以「…（詳見檢討表）」代替。" +
                "0（預設）表示不限行數、整段印完。",
                0, DocumentationSettings.MaxRowLineLimit, DocumentationSettings.DefaultMaxRowLines);

            properties["reviewTableColumns"] = JsonSchema.Integer(
                "防火區劃檢討表印成幾欄。2（預設）是送審表本身的形狀：左欄一、二節，右欄三～七節；" +
                "1 是一到七節依序排成一欄。圖例寬度上限是整張表的上限，兩欄各分到扣掉留白與欄距之後的一半，" +
                "所以改欄數只改斷行，不會改變圖例佔掉的紙。一節永遠不會被切成兩欄，放不下時整節往下一欄流。",
                DocumentationSettings.MinReviewTableColumns,
                DocumentationSettings.MaxReviewTableColumns,
                DocumentationSettings.DefaultReviewTableColumns);

            properties["paperWidthMm"] = JsonSchema.Number(
                "排版用的紙張寬度（公釐）。圖框讀得出圖紙寬度與高度時以圖框量到的為準，" +
                "讀不出來才用這個值排版並在註記裡說明；實際用到的尺寸見回傳的 settings.paperWidthMm。",
                SheetLayoutTemplate.MinPaperMm, SheetLayoutTemplate.MaxPaperMm,
                SheetLayoutTemplate.A1WidthMm);

            properties["paperHeightMm"] = JsonSchema.Number(
                "排版用的紙張高度（公釐）。圖框讀得出圖紙寬度與高度時以圖框量到的為準，" +
                "讀不出來才用這個值排版並在註記裡說明；實際用到的尺寸見回傳的 settings.paperHeightMm。",
                SheetLayoutTemplate.MinPaperMm, SheetLayoutTemplate.MaxPaperMm,
                SheetLayoutTemplate.A1HeightMm);

            return properties;
        }

        /// <summary>
        /// The 圖說設定 a call asks for. One place for both tools, because a parameter that meant one
        /// thing to <c>_check</c> and another to <c>_run</c> would make the check's answer about a
        /// different sheet from the one produced.
        /// </summary>
        private static DocumentationSettings DocumentSettings(McpToolArguments arguments)
        {
            var paperWidthMm = arguments.OptionalNumber(
                "paperWidthMm", SheetLayoutTemplate.MinPaperMm, SheetLayoutTemplate.MaxPaperMm);
            var paperHeightMm = arguments.OptionalNumber(
                "paperHeightMm", SheetLayoutTemplate.MinPaperMm, SheetLayoutTemplate.MaxPaperMm);

            // Out-of-range numbers are refused by McpToolArguments itself, in Chinese and naming the
            // parameter. The catch is for the rules it cannot know — a blank 圖號前綴 — and even then
            // the exception's own English words are quoted after a Chinese sentence, never shown as
            // the message.
            try
            {
                return new DocumentationSettings(
                    // Neither paper given is the only way to get null, and null is not the same as
                    // the A1 default written out: it is「this call said nothing about the paper」,
                    // which keeps a call that passes no settings the call it was before these two
                    // parameters existed. One given takes the other from A1, the paper the default
                    // template is on. WithChosenPaper rather than a new template, because the title
                    // block's reserved strip has to come along onto the chosen paper (C-27).
                    layout: paperWidthMm is null && paperHeightMm is null
                        ? null
                        : SheetLayoutTemplate.Default.WithChosenPaper(
                            paperWidthMm ?? SheetLayoutTemplate.A1WidthMm,
                            paperHeightMm ?? SheetLayoutTemplate.A1HeightMm),
                    textHeightMm: arguments.OptionalNumber(
                        "textHeightMm",
                        DocumentationSettings.MinTextHeightMm,
                        DocumentationSettings.MaxTextHeightMm)
                        ?? DocumentationSettings.DefaultTextHeightMm,
                    areaDecimals: arguments.OptionalInt(
                        "areaDecimals", ReviewSummaryRow.DefaultDecimals,
                        DocumentationSettings.MinAreaDecimals, ReviewValueText.MaxFixedDecimals),
                    titleBlockTypeName: arguments.OptionalString("titleBlockTypeName"),
                    legendTemplateName: arguments.OptionalString("legendTemplateName"),
                    includeSingleLineDiagram: arguments.OptionalBool("includeSingleLineDiagram", true),
                    sheetNumberPrefix: arguments.OptionalString("sheetNumberPrefix"),
                    legendMaxWidthMm: arguments.OptionalNumber(
                        "legendMaxWidthMm",
                        DocumentationSettings.MinLegendWidthMm,
                        DocumentationSettings.MaxLegendWidthMm),
                    maxRowLines: arguments.OptionalInt(
                        "maxRowLines", DocumentationSettings.DefaultMaxRowLines,
                        0, DocumentationSettings.MaxRowLineLimit),
                    reviewTableColumns: arguments.OptionalInt(
                        "reviewTableColumns", DocumentationSettings.DefaultReviewTableColumns,
                        DocumentationSettings.MinReviewTableColumns,
                        DocumentationSettings.MaxReviewTableColumns));
            }
            catch (ArgumentException exception)
            {
                throw new McpToolException("圖說設定有一項不能使用，請修正參數後再試（" + exception.Message + "）。");
            }
        }

        private sealed class DocumentCheckTool : RevitMcpTool
        {
            public DocumentCheckTool(RevitMcpDispatcher dispatcher) : base(dispatcher) { }

            public override string Name => "fire_review_document_check";
            public override string Title => "檢討圖說製作前置檢查";

            public override string Description =>
                "與「圖說製作」視窗開啟時相同：讀取套件最近一次的檢討結果，回傳能不能產生圖說（canIssue）、" +
                "能不能預覽（canPreview）與不能的理由，以及圖紙會印出的檢討摘要（總狀態、各檢討項目統計、規則版本、需更新的理由）。" +
                "沒有檢討紀錄或上次檢討未完成時不能產生也不能預覽；結果已過期時只能預覽，不能產生正式圖說。" +
                "另外回傳 choices：這個專案可以選的圖框類型與圖例樣板名稱（相當於面板「圖說設定」的兩個下拉清單），" +
                "以及 settings：本次參數組出來的圖說設定。" +
                "不會建立任何視圖或圖紙。";

            public override JsonObject InputSchema => JsonSchema.Object(AddDocumentSettingsSchema(new JsonObject
            {
                ["packageId"] = PackageIdSchema(),
                ["logLimit"] = LogLimitSchema()
            }));

            // 與 fire_review_check 相同：前置掃描會把「需更新」等狀態寫回套件，所以不是 readOnly。
            public override McpToolAnnotations Annotations => McpToolAnnotations.Updates;
            protected override TimeSpan RunTimeout => TimeSpan.FromMinutes(10);

            protected override McpToolResult Execute(UIApplication application, McpToolArguments arguments, CancellationToken cancellation)
            {
                var document = RequireProject(application);
                var package = ResolvePackage(document, arguments);

                // acceptRuleSetUpdate 固定 false（與視窗相同）：圖說製作印的是已儲存的檢討結果，
                // 要不要改用目前的規則版本是「開始檢討」才該問的事。
                var settings = DocumentSettings(arguments);
                var scan = Scan(document, package.PackageId, acceptRuleSetUpdate: false);
                var reading = FireReviewDocumentModel.Read(scan, settings);

                var result = new JsonObject
                {
                    ["package"] = FireReviewJson.Package(scan.Package, scan.PackageLabel),
                    ["settings"] = FireReviewDocumentJson.Settings(settings),

                    // The dropdown contents, read from the project the same way the panel reads them
                    // when its window opens: this is where an agent finds the names it may pass to
                    // titleBlockTypeName and legendTemplateName.
                    ["choices"] = FireReviewDocumentJson.Choices(FireReviewDocumentModel.ReadChoices(document)),
                    ["eligibility"] = FireReviewDocumentJson.Eligibility(reading)
                };
                AddLog(result, LogLimit(arguments), scan.Log);

                return McpToolResult.Success(result,
                    reading.Reason ?? "這個工作包的檢討結果可以產生圖說：" + reading.Summary);
            }
        }

        private sealed class DocumentRunTool : RevitMcpTool
        {
            public DocumentRunTool(RevitMcpDispatcher dispatcher) : base(dispatcher) { }

            public override string Name => "fire_review_document_run";
            public override string Title => "產生防火檢討圖說";

            public override string Description =>
                "與「圖說製作」視窗的「預覽」／「產生圖說」相同：由套件最近一次的檢討結果做出檢討摘要與圖例，" +
                "把圖例畫進圖例視圖，再把檢討平面圖、圖例與區劃單線圖排上一張檢討圖紙；整段算一個復原步驟。" +
                "重跑會更新同一張圖紙與同一個圖例視圖，不會新增重複的。" +
                "dryRun 預設為 true：照常計算並回傳完整報告，結束後整批復原，模型（含新建的圖例視圖與圖紙）完全不變；" +
                "要真的寫進模型必須明確傳 dryRun=false。" +
                "檢討結果已過期時只能 dryRun；未完成或沒有檢討紀錄時兩者都不行，理由在 report.headline。" +
                "placements 相當於面板的「排版預覽」：指定視埠中心位置，等於在預覽視窗裡把它拖到那裡。" +
                "文字高度、圖框、圖例樣板等圖說設定與面板「圖說設定」同一組欄位，全部可省略（省略就是預設值）；" +
                "可選的圖框與圖例樣板名稱見 fire_review_document_check 的 choices。" +
                "reviewTable 回傳檢討表七節逐節的判定來源（source：Automatic＝工具判定，Manual＝只印條文與" +
                "人工確認欄位）、本案適用性（applicability：適用／不適用／資料不足，都帶理由）與結論行；" +
                "**不要把 Manual 的節讀成工具判定過的結果**，那五節印的是等人簽的空格。";

            public override JsonObject InputSchema => JsonSchema.Object(AddDocumentSettingsSchema(new JsonObject
            {
                ["packageId"] = PackageIdSchema(),
                ["dryRun"] = JsonSchema.Boolean(
                    "只計算不留下任何變更（預設）。false 才會建立或更新圖例視圖與圖紙。", true),
                ["relayout"] = JsonSchema.Boolean(
                    "視窗的「重新排版」勾選框：true 時圖紙上的視埠一律照圖框樣板重新擺放；false（預設）保留先前手動移動過的視埠位置。", false),
                ["placements"] = JsonSchema.Array(
                    JsonSchema.Object(
                        new JsonObject
                        {
                            ["slotKey"] = JsonSchema.String(
                                "視埠代號，就是 produced.layout.slots[].key：plan（檢討平面圖）、legend（圖例）、diagram（區劃單線圖）。"),
                            // Number 而不是 NullableNumber：兩者都在 required 裡，宣告成可為 null
                            // 會讓代理以為傳 null 可以，而實際上傳 null 會被擋下來。上限不寫死在
                            // schema 裡，因為它是那張紙的尺寸（圖框樣板決定），只有算過才知道；
                            // 傳超出範圍時錯誤訊息會講出實際的上限。
                            ["centerXMm"] = JsonSchema.Number(
                                "視埠中心離圖紙左下角的水平距離（公釐），不得超過圖紙寬度。", 0),
                            ["centerYMm"] = JsonSchema.Number(
                                "視埠中心離圖紙左下角的垂直距離（公釐，向上為正），不得超過圖紙高度。", 0)
                        },
                        "slotKey", "centerXMm", "centerYMm"),
                    "要指定位置的視埠。沒列到的視埠照原本的排版擺放。" +
                    "先用 dryRun 跑一次，從 produced.layout 讀圖紙尺寸與每個視埠現在的位置與大小，再決定要放哪裡；" +
                    "位置會套用在本次重新計算出來的視埠大小上，重疊與超出邊界照樣檢查，有擋下的問題就不會建立圖紙。"),
                ["lineLimit"] = DocumentLineLimitSchema()
            }));

            public override McpToolAnnotations Annotations => McpToolAnnotations.Updates;
            protected override TimeSpan RunTimeout => TimeSpan.FromMinutes(10);

            protected override McpToolResult Execute(UIApplication application, McpToolArguments arguments, CancellationToken cancellation)
            {
                var document = RequireProject(application);
                var package = ResolvePackage(document, arguments);
                var dryRun = arguments.OptionalBool("dryRun", true);
                var mode = arguments.OptionalBool("relayout", false)
                    ? SheetLayoutMode.Relayout
                    : SheetLayoutMode.KeepManualPositions;
                var lineLimit = arguments.OptionalInt("lineLimit", DocumentLineLimit, 0, 500);
                var settings = DocumentSettings(arguments);

                var scan = Scan(document, package.PackageId, acceptRuleSetUpdate: false);

                // placements 走的是面板「排版預覽」那條路：先試跑一次拿到排版（視埠大小只有算過才
                // 知道），把代理給的中心點當成「在預覽視窗裡拖到這裡」套上去，再用這個排版真的跑。
                // 試跑整批復原，所以這一步不會在模型留下東西。
                var placements = Arrange(document, scan, settings, mode, arguments);

                // 這裡刻意不用基底的 WithDryRun：FireReviewDocumentModel.Produce 自己有一個外層
                // TransactionGroup，dryRun 由它復原。外面再包一層只是多一個 group，而且圖例必須先
                // commit 才能放上圖紙，那段邏輯只在 use case 裡成立。
                var produced = FireReviewDocumentModel.TryProduce(
                    document, scan, settings, mode, dryRun, placements);

                var report = DocumentationReport.Of(
                    produced.Blocked, produced.IsPreview, produced.Summary,
                    produced.Sheet, produced.Notes, produced.Layout, produced.Saved);

                var result = new JsonObject
                {
                    ["package"] = FireReviewJson.Package(scan.Package, scan.PackageLabel),
                    ["dryRun"] = dryRun,
                    ["relayout"] = mode == SheetLayoutMode.Relayout,
                    ["settings"] = FireReviewDocumentJson.Settings(settings),
                    ["report"] = FireReviewDocumentJson.Report(report, lineLimit, includeText: false),

                    // 七節的判定來源、適用性與結論。`report` 給的是「這一趟做了什麼」，這裡給的是
                    // 「表上印了什麼」——少了它，代理只讀得到圖例的行數，分不出哪一節是工具判定、
                    // 哪一節是等人簽的空格（表格規格 §5.2）。
                    ["reviewTable"] = FireReviewDocumentJson.ReviewTable(produced.Legend),
                    ["produced"] = FireReviewDocumentJson.Produced(produced)
                };

                if (produced.Blocked != null) return McpToolResult.Failure(produced.Blocked, result);

                // 圖紙組裝有失敗的項目時回 Failure：模型可能已經留下一半的結果（use case 只在例外時
                // 整批復原），所以不能讓代理把它讀成做完了。dryRun 不看 IsComplete——試跑永遠不完整。
                if (produced.Sheet != null && (produced.Sheet.IsStopped || produced.Sheet.FailedCount > 0))
                    return McpToolResult.Failure(report.Headline, result);

                return McpToolResult.Success(result,
                    (dryRun ? "〔試跑，已復原〕" : string.Empty) + report.Headline);
            }

            /// <summary>
            /// 代理指定的視埠位置，換成 use case 吃的排版。null 表示沒有指定，照原本的排版走。
            /// </summary>
            /// <remarks>
            /// 位置是「移動」而不是「整塊」：視埠多大由本次計算決定（圖例有幾列只有畫過才知道），
            /// 代理只決定中心點，和在預覽視窗裡拖曳一樣（<see cref="SheetLayout.WithSlotMovedTo"/>）。
            /// </remarks>
            private IReadOnlyDictionary<string, SheetRegion> Arrange(
                Document document,
                FireReviewScan scan,
                DocumentationSettings settings,
                SheetLayoutMode mode,
                McpToolArguments arguments)
            {
                var requested = arguments.OptionalArray("placements");
                if (requested == null || requested.Count == 0) return null;

                // 同一組設定試跑：圖例多寬、文字多高都會改變視埠大小，用預設值試跑等於叫代理對著
                // 另一張圖紙決定位置。
                var trial = FireReviewDocumentModel.TryProduce(
                    document, scan, settings, mode, dryRun: true);

                if (trial.Blocked != null)
                    throw new McpToolException("無法指定視埠位置，因為這個工作包目前做不出圖說：" + trial.Blocked);
                if (trial.Layout == null)
                    throw new McpToolException("無法指定視埠位置，因為這次沒有任何可以放上圖紙的視圖。");

                var layout = trial.Layout;

                // 範圍用這張紙本身，而不是一個寫死的大數字：中心點落在紙外沒有意義，而範圍講得出
                // 具體數字，代理才知道自己錯在哪（視埠只有一部分超出邊界的情形由排版檢查擋）。
                var paperWidthMm = layout.Template.PaperWidthMm;
                var paperHeightMm = layout.Template.PaperHeightMm;

                foreach (var item in requested)
                {
                    var placement = McpToolArguments.Of(item, "placements");
                    var slotKey = placement.RequireString("slotKey");
                    var centerXMm = Millimeters(placement, "centerXMm", slotKey, paperWidthMm);
                    var centerYMm = Millimeters(placement, "centerYMm", slotKey, paperHeightMm);

                    if (layout.Slot(slotKey) == null)
                        throw new McpToolException(
                            $"這次的圖紙上沒有「{slotKey}」這個視埠；可以放的是：" +
                            string.Join("、", layout.Slots.Select(slot => slot.Key + "（" + slot.Label + "）")) + "。");

                    layout = layout.WithSlotMovedTo(slotKey, centerXMm, centerYMm);
                }

                return layout.Regions;
            }

            private static double Millimeters(
                McpToolArguments placement, string name, string slotKey, double maxMm) =>
                placement.OptionalNumber(name, 0, maxMm)
                ?? throw new McpToolException(
                    $"「{slotKey}」的 {name} 必須是 0 到 " +
                    maxMm.ToString("0.#", CultureInfo.InvariantCulture) +
                    " 之間的數字（公釐），不能留空。");
        }

        private sealed class DocumentOutputTool : RevitMcpTool
        {
            public DocumentOutputTool(RevitMcpDispatcher dispatcher) : base(dispatcher) { }

            public override string Name => "fire_review_document_get_output";
            public override string Title => "讀取檢討圖說產出";

            public override string Description =>
                "讀回這個套件目前在模型裡的圖說產出：它記住的圖紙與圖例視圖 UniqueId，以及實際找到的圖紙" +
                "（圖號、名稱、圖框、每一個視埠的視圖與位置）與圖例視圖（名稱、行數、色塊數）。" +
                "missingLegendUniqueIds 是記住了但已被刪除的圖例。" +
                "用來確認 fire_review_document_run 或面板按鈕真的做了什麼、重跑是更新同一張圖紙而不是另建一張。" +
                "另外回傳 reviewTable：防火區劃檢討表七節的節次、標題、法源與**判定來源**" +
                "（source：Automatic＝工具判定，Manual＝只印條文與人工確認欄位），" +
                "用來判讀圖例裡讀回的行分別屬於哪一節、哪幾節不是工具判定的結果。" +
                "本工具不重算圖說，所以不回傳本案適用性與結論（fromThisRun=false）；" +
                "要那兩項請用 fire_review_document_run（可先 dryRun）。" +
                "不會修改模型，也不會重算圖說。";

            public override JsonObject InputSchema => JsonSchema.Object(new JsonObject
            {
                ["packageId"] = PackageIdSchema()
            });

            public override McpToolAnnotations Annotations => McpToolAnnotations.ReadOnly;

            protected override McpToolResult Execute(UIApplication application, McpToolArguments arguments, CancellationToken cancellation)
            {
                var document = RequireProject(application);
                var resolution = ResolvePackage(document, arguments);
                var package = resolution.Packages.Package(resolution.PackageId)
                    ?? throw new McpToolException("找不到這個檢討套件的紀錄，它可能已經不在模型中。");

                var notes = new DocumentationNotes();

                // 空的 slot 對照表：那個參數只用來判斷「哪些視埠被使用者手動移動過」，而那要有本次的排版
                // 才知道。這裡只要讀回圖紙本身（圖號、圖框、視埠），不重算任何排版。
                var readback = new RevitSheetWriter(document).Read(
                    package, new Dictionary<string, ElementId>(StringComparer.Ordinal), notes);
                var legends = new RevitLegendWriter(document).Read(package);

                var existing = FireReviewDocumentJson.Existing(package, readback.Existing, legends, notes.Notes);
                var result = new JsonObject
                {
                    ["package"] = FireReviewJson.Package(package, FireReviewModel.LabelOf(document, package)),
                    ["existing"] = existing,

                    // 七節的固定部分，含每一節是誰判定的。null＝這一趟沒有重算圖說，所以適用性與
                    // 結論不在裡面（fromThisRun=false）——那兩項是某一次 run 的結果決定的，在讀回
                    // 工具裡重推一次等於對同一個問題給出第二個答案（AGENT.md §3）。
                    ["reviewTable"] = FireReviewDocumentJson.ReviewTable(null)
                };

                var sheet = readback.Existing;
                var summary = sheet == null
                    ? "這個工作包目前沒有檢討圖紙。"
                    : $"圖紙「{sheet.Number} {sheet.Name}」：{sheet.Viewports.Count} 個視埠" +
                      (sheet.IsManaged ? "，由本工具建立（重跑會更新這一張）。" : "，沒有本工具的標記（重跑會另建一張）。");

                return McpToolResult.Success(result, summary + $" 圖例視圖 {legends.Count} 個。");
            }
        }

        private sealed class ScanParametersTool : RevitMcpTool
        {
            public ScanParametersTool(RevitMcpDispatcher dispatcher) : base(dispatcher) { }

            public override string Name => "fire_review_scan_parameters";
            public override string Title => "讀取防火檢討參數";

            public override string Description =>
                "讀取「防火參數批次設定」面板的內容：牆／柱／樑／樓板／門窗／帷幕嵌板的每個類型（結構材料、被覆厚度、設計防火時效、" +
                "防火門窗、遮煙性能、阻熱性、嵌板種類）、每個區劃（用途、滅火設備、樓層序…）與專案資訊。" +
                "asks 表示這一列需要填哪些欄位，derived 是依第71～73條由材料與尺寸推定的時效。不會修改模型。" +
                "被覆厚度存的是 0 時回 coverCm \"0\"（宣告 0 公分，derived 推定為無防火時效），" +
                "與從未填寫的空字串分得開。";

            public override JsonObject InputSchema => JsonSchema.Object(new JsonObject
            {
                ["viewId"] = JsonSchema.Integer("用來排序類型與計算「視圖中的數量」的視圖 ElementId；省略時用作用中視圖。類型清單本身一律涵蓋整個專案。"),
                ["onlyNeedingAttention"] = JsonSchema.Boolean("只列出缺參數、待填材料／被覆／嵌板種類、推定時效與填寫值不同的類型，以及缺必要值的區劃。", false),
                ["limit"] = JsonSchema.Integer("類型與區劃各最多列出幾筆。", 0, 5000, 500)
            });

            public override McpToolAnnotations Annotations => McpToolAnnotations.ReadOnly;

            protected override McpToolResult Execute(UIApplication application, McpToolArguments arguments, CancellationToken cancellation)
            {
                var document = RequireProject(application);
                var view = ResolveView(application, document, arguments.OptionalNullableInt("viewId", 0));
                var draft = new FireReviewParameterDraft(new RevitFireReviewTypeScanner(document).ScanAll(view));
                var limit = arguments.OptionalInt("limit", 500, 0, 5000);
                var attention = arguments.OptionalBool("onlyNeedingAttention", false);

                var result = FireReviewJson.ParameterSet(draft, view == null ? "專案" : "視圖「" + view.Name + "」");
                var types = draft.Rows.Where(r => !attention || NeedsAttention(r)).ToList();
                var zones = draft.Zones.Where(z => !attention || z.HasMissingParameters || string.IsNullOrEmpty(z.Sprinklered) || string.IsNullOrEmpty(z.FloorNumber)).ToList();
                result["types"] = new JsonArray(types.Take(limit).Select(r => (JsonValue)FireReviewJson.TypeRow(r)));
                result["zones"] = new JsonArray(zones.Take(limit).Select(z => (JsonValue)FireReviewJson.ZoneRow(z)));
                result["typeCount"] = types.Count;
                result["zoneCount"] = zones.Count;
                result["truncated"] = types.Count > limit || zones.Count > limit;

                return McpToolResult.Success(result,
                    $"類型 {draft.Rows.Count} 個、區劃 {draft.Zones.Count} 個；可推定時效 {draft.Rows.Count(r => r.CanApplyDerived)} 列。");
            }

            /// <remarks>
            /// 待填材料／被覆走 <c>AwaitsMaterial</c>／<c>AwaitsCover</c>（<c>FireRatingDerivationGaps</c>），
            /// 與面板狀態列和 <c>FireReviewTypeTable.AwaitingMaterial</c> 同一個判斷。只比
            /// <c>Derivation.Kind</c> 會把已宣告玻璃的帷幕嵌板列為待處理，而它那一格是停用的（決議 16、B-07）。
            /// </remarks>
            private static bool NeedsAttention(FireReviewTypeRowViewModel row) =>
                row.MissingParameters.Length > 0 || row.AwaitsPanelKind || row.RatingDiffers ||
                row.AwaitsMaterial || row.AwaitsCover;
        }

        private sealed class SetParametersTool : RevitMcpTool
        {
            public SetParametersTool(RevitMcpDispatcher dispatcher) : base(dispatcher) { }

            public override string Name => "fire_review_set_parameters";
            public override string Title => "批次寫入防火檢討參數";

            public override string Description =>
                "與「防火參數批次設定」面板相同：把值填進面板的列，只寫入與模型不同的值，整批一個交易（任何錯誤整批復原）。" +
                "類型參數會套用到專案中該類型的所有實體。值的寫法與面板相同：是否類欄位用 true／false，" +
                "被覆厚度單位為公分，防火時效如「1h」「60min」。文字欄位傳 null 等於清成空白；" +
                "是否類、整數與長度欄位傳 null 不會清除——Revit 的 YESNO／Integer 參數只能設值、不能取消設值，" +
                "長度參數（coverCm）則是寫入 0 會變成「宣告 0 公分」而不是「未填」，三者都回不到未填狀態，" +
                "這種請求會列在 ignored 並附上理由（要清空只能在 Revit 中直接刪除該參數的值）。" +
                "面板不會問的欄位（見 fire_review_scan_parameters 的 asks）會被略過並列在 ignored。" +
                "不會寫入「防火檢討_法規要求防火時效」。dryRun=true 時只回報會寫入什麼，模型不變。" +
                "回應另有 notices，帶的是「這一批的寫入要留意什麼」：目前只有一種——被覆厚度送 0 的" +
                "意思（宣告 0 公分，依第71～73條推定為無防火時效）；" +
                "dryRun 或整批復原時那一句會改說本批尚未寫入。沒有這種情形時 notices 是空陣列。";

            public override JsonObject InputSchema => JsonSchema.Object(new JsonObject
            {
                ["types"] = JsonSchema.Array(JsonSchema.Object(new JsonObject
                {
                    ["typeUniqueId"] = JsonSchema.String("類型的 UniqueId（scan 的 typeUniqueId）；或改用 typeElementId。"),
                    ["typeElementId"] = JsonSchema.Integer("類型的 ElementId。"),
                    ["panelKind"] = JsonSchema.NullableString("帷幕嵌板種類：實心 或 玻璃；null 清除。"),
                    ["material"] = JsonSchema.NullableString("結構材料：RC、SRC 或 SC；null 清除。"),
                    // 驗證清單 C-20（乙）：0 讀得回來了，下次 scan 的 coverCm 就是 "0"。
                    ["coverCm"] = JsonSchema.NullableNumber(
                        "SC 的防火被覆厚度（公分）；0 是「宣告被覆 0 公分」（第73條推定為無防火時效），" +
                        "不是未填，下次 fire_review_scan_parameters 會讀回 0。送 0 時本工具的回應會在 notices 重述這一句。" +
                        "null 不會清除已寫入的值（見本工具說明）。", 0),
                    ["rating"] = JsonSchema.NullableString("防火檢討_設計防火時效，例如 1h、2h、60min；null 清除。"),
                    ["applyDerivedRating"] = JsonSchema.Boolean("改用依第71～73條推定的時效（面板的「套用推定值」）。不可與 rating 同時使用。"),
                    ["fireProtection"] = JsonSchema.Boolean("防火檢討_設計防火保護（防火門窗）。"),
                    ["smokeProtection"] = JsonSchema.Boolean("防火檢討_遮煙性能。"),
                    ["insulation"] = JsonSchema.Boolean("防火檢討_阻熱性。")
                }), "要修改的構件類型。"),
                ["zones"] = JsonSchema.Array(JsonSchema.Object(new JsonObject
                {
                    ["elementUniqueId"] = JsonSchema.String("區劃（Area）的 UniqueId；或改用 elementId。"),
                    ["elementId"] = JsonSchema.Integer("區劃（Area）的 ElementId。"),
                    ["use"] = JsonSchema.NullableString("防火檢討_區劃用途；一般區劃留空（null）。必須與清單逐字相符才有作用，例如 挑空、樓梯間、昇降機道、管道間、觀眾席。"),
                    ["useGroup"] = JsonSchema.NullableString(
                        "防火檢討_用途類組：這個 Area 的建築物使用類組，例如 H-2、B-2；文字參數，null 清成空白。" +
                        "同一區劃各 Area 可填不同類組，檢討讀成「混合（…）」，各類組規定都要符合（Ｈ－２組但書不適用）。"),
                    ["sprinklered"] = JsonSchema.NullableBoolean("防火檢討_自動滅火設備；null 不會清除已寫入的值（見本工具說明）。"),
                    ["floorNumber"] = JsonSchema.NullableInteger("防火檢討_所在樓層序；null 不會清除已寫入的值（見本工具說明）。"),
                    ["linksRefugeFloor"] = JsonSchema.NullableBoolean("防火檢討_避難層通達（只有挑空需要）；null 不會清除已寫入的值。"),
                    ["cannotBeSubdivided"] = JsonSchema.NullableBoolean("防火檢討_無法區劃分隔（只有第79條之1 的六種用途需要）；null 不會清除已寫入的值。")
                }), "要修改的區劃。"),
                ["project"] = JsonSchema.Object(new JsonObject
                {
                    ["fireResistiveConstruction"] = JsonSchema.NullableBoolean(
                        "防火檢討_防火構造建築物；未填時整份檢討都會是資料不足，明確填 false 則四類規則的適用條件都不成立、" +
                        "每一列都判「不適用」（不代表合格）。null 不會清除已寫入的值（見本工具說明）。"),
                    ["floorsAboveGround"] = JsonSchema.NullableInteger("地上層數；null 不會清除已寫入的值（見本工具說明）。")
                }),
                ["deriveFloors"] = JsonSchema.Boolean("先依樓層高程填入每個區劃的樓層序與地上層數（面板的「依樓層推定」），再套用其他值。", false),
                ["acceptProposedPanelKinds"] = JsonSchema.Boolean(
                    "一併寫入工具由嵌板材料提案、模型尚未宣告的嵌板種類（面板按「寫入模型」時會一起寫入的那些）。預設不寫，只列在 unrequested。", false),
                ["dryRun"] = JsonSchema.Boolean("只回報會寫入的變更，不修改模型。", false)
            });

            public override McpToolAnnotations Annotations => McpToolAnnotations.Overwrites;

            protected override McpToolResult Execute(UIApplication application, McpToolArguments arguments, CancellationToken cancellation)
            {
                var document = RequireProject(application);
                var dryRun = arguments.OptionalBool("dryRun", false);
                var draft = new FireReviewParameterDraft(new RevitFireReviewTypeScanner(document).ScanAll(null));
                var requested = new List<RequestedValue>();
                var ignored = new JsonArray();

                if (arguments.OptionalBool("deriveFloors", false))
                {
                    var derived = draft.DeriveFloors();
                    if (derived == null) ignored.Add(new JsonObject { ["field"] = "deriveFloors", ["reason"] = "模型中沒有樓層可以判斷樓層序。" });
                    else
                    {
                        if (derived.UnknownZones.Count > 0)
                            ignored.Add(new JsonObject { ["field"] = "deriveFloors", ["reason"] = "這些區劃讀不到所屬樓層", ["zones"] = JsonValue.Array(derived.UnknownZones) });
                        foreach (var zone in draft.Zones.Where(z => z.DerivedFloorNumber.HasValue))
                            requested.Add(new RequestedValue("deriveFloors", zone.Source.ElementUniqueId, zone.DisplayName, ReviewInputSources.FloorNumber, null));
                        if (draft.Project != null)
                            requested.Add(new RequestedValue("deriveFloors", draft.Project.Source.ElementUniqueId, "專案資訊", ReviewInputSources.FloorsAboveGround, null));
                    }
                }

                foreach (var item in arguments.OptionalArray("types") ?? new JsonArray())
                    ApplyType(document, draft, McpToolArguments.Of(item, "types"), requested);
                foreach (var item in arguments.OptionalArray("zones") ?? new JsonArray())
                    ApplyZone(document, draft, McpToolArguments.Of(item, "zones"), requested);
                if (arguments.Raw("project") is JsonObject project)
                    ApplyProject(draft, new McpToolArguments(project), requested);

                // The panel's rows can hold values nobody asked for — chiefly the 嵌板種類 the reader
                // proposes from a panel's material, which the panel writes along with everything else
                // once its confirmation is accepted (決議 16、D3). An agent has no such confirmation, so
                // only what it named is written, and the rest is listed for it to decide on.
                var acceptProposals = arguments.OptionalBool("acceptProposedPanelKinds", false);
                var batch = draft.CollectEdits();
                var edits = new List<FireReviewParameterEdit>();
                var unrequested = new JsonArray();
                foreach (var edit in batch.All)
                {
                    var asked = requested.Any(v => v.Reason == null && v.UniqueId == edit.ElementUniqueId && v.Parameter == edit.ParameterName);
                    var proposal = acceptProposals && edit.ParameterName == CurtainPanelKindParameters.Provided;
                    if (asked || proposal) edits.Add(edit);
                    else unrequested.Add(FireReviewJson.Edit(edit));
                }

                foreach (var value in requested.Where(v => v.Field != "deriveFloors" && !edits.Any(e => e.ElementUniqueId == v.UniqueId && e.ParameterName == v.Parameter)))
                {
                    // 驗證清單 C-05：做不到的清除（整數／是否類參數清不回未填）有它自己的理由，不能
                    // 落到「值與模型相同，或面板不會問這個欄位」那句預設話——那句對它是錯的，呼叫端
                    // 會以為自己傳錯了欄位名。
                    var blocked = batch.Blocked
                        .FirstOrDefault(b => b.ElementUniqueId == value.UniqueId && b.ParameterName == value.Parameter);
                    ignored.Add(new JsonObject
                    {
                        ["field"] = value.Field,
                        ["elementUniqueId"] = value.UniqueId,
                        ["name"] = value.Name,
                        ["reason"] = value.Reason ?? blocked?.Reason
                            ?? "值與模型相同，或面板不會在這一列問這個欄位（見 fire_review_scan_parameters 的 asks）。"
                    });
                }

                var touchedTypes = draft.Rows
                    .Where(r => edits.Any(e => e.ElementUniqueId == r.Source.TypeUniqueId))
                    .ToList();

                // 驗證清單 C-20：這一批有沒有在宣告被覆 0 公分、以及那件事該怎麼講，要等寫入結果
                // 出來才知道（見下方）。欄位先在這裡佔位，好讓每一條回傳路徑的形狀一致。
                var result = new JsonObject
                {
                    ["dryRun"] = dryRun,
                    ["edits"] = new JsonArray(edits.Select(e => (JsonValue)FireReviewJson.Edit(e))),
                    ["typeEdits"] = edits.Count(batch.TypeEdits.Contains),
                    ["zoneEdits"] = edits.Count(batch.ZoneEdits.Contains),
                    ["projectEdits"] = edits.Count(batch.ProjectEdits.Contains),
                    ["affectedTypes"] = touchedTypes.Count,
                    ["affectedInstances"] = touchedTypes.Sum(r => r.Source.ProjectInstanceCount),
                    ["ignored"] = ignored,
                    ["unrequested"] = unrequested,
                    ["notices"] = new JsonArray()
                };

                if (edits.Count == 0) return McpToolResult.Success(result, "沒有任何變更需要寫入。");

                var write = WithDryRun(document, dryRun, "批次設定防火檢討參數",
                    () => new RevitFireReviewParameterWriter(document).Apply(edits));

                result["written"] = write.Written;
                result["unchanged"] = write.Unchanged;
                result["committed"] = write.Committed && !dryRun;
                result["failures"] = new JsonArray(write.Failures.Select(f => (JsonValue)new JsonObject
                {
                    ["elementUniqueId"] = f.Edit.ElementUniqueId,
                    ["name"] = f.TypeName,
                    ["parameter"] = f.Edit.ParameterName,
                    ["reason"] = f.Reason
                }));

                // 驗證清單 C-20：送 coverCm: 0 是一個宣告——依第71～73條推定為無防火時效。乙方案之後
                // 它讀得回來，這裡講的是它的意思，讓只是想「清掉」這一格的呼叫端知道後果。
                // 述詞與兩句文案都在 Application 的 FireReviewParameterLimits，與面板的確認視窗共用。
                //
                // 這一句**必須跟著「這一批到底有沒有落地」走**，所以算在寫入之後：
                //  * 寫入途中失敗 → 整批 rollback，模型裡什麼都沒有；
                //  * dryRun → WithDryRun 是內層正常 commit、外層 TransactionGroup 回滾，所以
                //    write.Committed 仍是 true，單看它會把試跑說成已寫入，而自動化呼叫端很可能因此
                //    認為 0 已經宣告完成、不再真的寫一次。
                //  * 整批 commit 了，但**這一筆**被寫入器略過（例如那個參數沒綁到這個類別）→ 其他值
                //    進去了，這個 0 沒有，所以它同樣不算落地。
                // 條件因此是 result["committed"] 那一個（Committed && !dryRun）再排掉第三種，兩條
                // 未落地的路改講「尚未寫入」那一句。JSON 欄位與摘要文字兩邊都要帶：只放在 JSON 裡，
                // 呼叫端很容易整段略過。整批復原那一條只改 JSON——它的摘要文字是「寫入失敗，已整批
                // 復原」，那句話本身已經把「什麼都沒寫進去」講完了。
                var landed = write.Committed && !dryRun &&
                             !write.Failures.Any(f => FireReviewParameterLimits.DeclaresZeroCover(f.Edit));
                var zeroCover = FireReviewParameterLimits.ZeroCoverNotice(edits, landed);
                if (zeroCover != null) result["notices"] = JsonValue.Array(new[] { zeroCover });
                var noticeText = zeroCover is null ? string.Empty : " " + zeroCover;

                if (!write.Committed) return McpToolResult.Failure("寫入失敗，已整批復原：" + write.Error, result);

                // The writer commits what it could and skips what it could not (a parameter not bound to
                // that category, say). Half a request is not a success the agent should read past.
                var prefix = dryRun ? "〔試跑，已復原〕" : string.Empty;
                if (write.Failures.Count > 0)
                    return McpToolResult.Failure($"{prefix}有 {write.Failures.Count} 個值沒有寫入（其餘 {write.Written} 個已寫入）：見 failures。" + noticeText, result);
                return McpToolResult.Success(result, prefix + write.Summary + noticeText);
            }

            private static void ApplyType(Document document, FireReviewParameterDraft draft, McpToolArguments item,
                List<RequestedValue> requested)
            {
                var uniqueId = UniqueIdOf(document, item, "typeUniqueId", "typeElementId", "types");
                var row = draft.Rows.FirstOrDefault(r => r.Source.TypeUniqueId == uniqueId)
                          ?? throw new McpToolException($"types 中的 {uniqueId} 不是面板會列出的類型（牆、柱、樑、樓板、門、窗、帷幕嵌板）。");

                if (item.Has("rating") && item.OptionalBool("applyDerivedRating", false))
                    throw new McpToolException($"{row.DisplayName}：rating 與 applyDerivedRating 不可同時使用。");

                // Each field is set only when the panel would let a user type into that cell — the same
                // predicates the XAML binds IsEnabled to, read after the fields before it were set,
                // because the 嵌板種類 decides which of the rest are asked and the material decides
                // whether a cover is. A field the panel would not offer is reported, not written.
                bool Offer(string field, string parameter, bool editable, string notAsked)
                {
                    var reason = row.IsSubstituted
                        ? "這一列是 Revit 的保留嵌板型別，參數唯讀；請改它的來源牆型別「" + row.SubstitutionSource + "」。"
                        : editable ? null : notAsked;
                    requested.Add(new RequestedValue(field, uniqueId, row.DisplayName, parameter, reason));
                    return reason == null;
                }

                if (item.Has("panelKind") &&
                    Offer("panelKind", CurtainPanelKindParameters.Provided, row.CanEditPanelKind, "只有帷幕嵌板要填嵌板種類。"))
                {
                    row.PanelKind = PanelKindText(item.OptionalString("panelKind"), row.DisplayName);
                }
                if (item.Has("material") &&
                    Offer("material", StructuralMaterialParameters.Material, row.CanEditMaterial, "這一列不填結構材料（門窗，或尚未宣告為實心的帷幕嵌板）。"))
                {
                    row.Material = MaterialText(item.OptionalString("material"), row.DisplayName);
                }
                if (item.Has("coverCm") &&
                    Offer("coverCm", StructuralMaterialParameters.Cover, row.CanEditMaterial && row.NeedsCover, "只有結構材料為 SC 的列要填防火被覆厚度。"))
                {
                    var cover = item.OptionalNumber("coverCm", 0);
                    row.CoverCm = cover.HasValue ? cover.Value.ToString(CultureInfo.InvariantCulture) : string.Empty;
                }
                if (item.OptionalBool("applyDerivedRating", false) &&
                    Offer("applyDerivedRating", FireRatingParameters.Provided, row.CanEditRating && row.CanApplyDerived,
                        row.CanEditRating ? "無法推定時效：" + row.DerivedBasis : "這一列不填設計防火時效。"))
                {
                    row.ApplyDerived();
                }
                if (item.Has("rating") &&
                    Offer("rating", FireRatingParameters.Provided, row.CanEditRating, "這一列不填設計防火時效（窗、玻璃嵌板以防火門窗作答）。"))
                {
                    row.Rating = item.OptionalString("rating") ?? string.Empty;
                }

                var opening = row.CarriesProtection && row.IsEditable;
                if (item.Has("fireProtection") &&
                    Offer("fireProtection", FireProtectionParameters.Provided, opening, "這一列不問防火門窗。"))
                {
                    row.Protection = RequireBool(item, "fireProtection", row.DisplayName);
                }
                if (item.Has("insulation") &&
                    Offer("insulation", InsulationParameters.Provided, opening, "這一列不問阻熱性。"))
                {
                    row.Insulation = RequireBool(item, "insulation", row.DisplayName);
                }
                if (item.Has("smokeProtection") &&
                    Offer("smokeProtection", SmokeProtectionParameters.Provided, row.CarriesSmokeProtection && row.IsEditable, "只有門窗要填遮煙性能。"))
                {
                    row.SmokeProtection = RequireBool(item, "smokeProtection", row.DisplayName);
                }
            }

            /// <summary>實心／玻璃 as the panel's dropdown offers them, or blank; anything else is refused rather than written.</summary>
            private static string PanelKindText(string text, string row)
            {
                if (string.IsNullOrWhiteSpace(text)) return string.Empty;
                var kind = CurtainPanelKinds.Parse(text);
                if (kind == null || !CurtainPanelKinds.Declarable.Contains(kind.Value))
                    throw new McpToolException($"{row}：panelKind 只能是 {string.Join("、", CurtainPanelKinds.Declarable.Select(CurtainPanelKinds.ParameterText))} 或 null，收到「{text}」。");
                return CurtainPanelKinds.ParameterText(kind.Value);
            }

            /// <summary>RC／SRC／SC as the panel's dropdown offers them, or blank; anything else is refused rather than written.</summary>
            private static string MaterialText(string text, string row)
            {
                if (string.IsNullOrWhiteSpace(text)) return string.Empty;
                var material = StructuralMaterialText.Parse(text);
                if (material == null)
                    throw new McpToolException($"{row}：material 只能是 {string.Join("、", StructuralMaterialText.All.Select(StructuralMaterialText.Code))} 或 null，收到「{text}」。");
                return StructuralMaterialText.Code(material.Value);
            }

            private static void ApplyZone(Document document, FireReviewParameterDraft draft, McpToolArguments item, List<RequestedValue> requested)
            {
                var uniqueId = UniqueIdOf(document, item, "elementUniqueId", "elementId", "zones");
                var zone = draft.Zones.FirstOrDefault(z => z.Source.ElementUniqueId == uniqueId)
                           ?? throw new McpToolException($"zones 中的 {uniqueId} 不是防火檢討會讀的區劃（Area）。");

                void Ask(string field, string parameter) =>
                    requested.Add(new RequestedValue(field, uniqueId, zone.DisplayName, parameter, null));

                if (item.Has("use"))
                {
                    zone.Use = item.OptionalString("use") ?? string.Empty;
                    Ask("use", ReviewInputSources.ZoneUse);
                }
                if (item.Has("useGroup"))
                {
                    zone.UseGroup = item.OptionalString("useGroup") ?? string.Empty;
                    Ask("useGroup", ReviewInputSources.UseGroup);
                }
                if (item.Has("sprinklered"))
                {
                    zone.Sprinklered = YesNo(item.OptionalNullableBool("sprinklered"));
                    Ask("sprinklered", ReviewInputSources.Sprinklered);
                }
                if (item.Has("floorNumber"))
                {
                    zone.FloorNumber = Integer(item.OptionalNullableInt("floorNumber"));
                    Ask("floorNumber", ReviewInputSources.FloorNumber);
                }
                if (item.Has("linksRefugeFloor"))
                {
                    zone.LinksRefugeFloor = YesNo(item.OptionalNullableBool("linksRefugeFloor"));
                    Ask("linksRefugeFloor", ReviewInputSources.LinksRefugeFloor);
                }
                if (item.Has("cannotBeSubdivided"))
                {
                    // Read after 用途 was set, exactly like the panel's column lights up when 用途 changes.
                    if (zone.CanEditCannotBeSubdivided)
                    {
                        zone.CannotBeSubdivided = YesNo(item.OptionalNullableBool("cannotBeSubdivided"));
                        Ask("cannotBeSubdivided", ReviewInputSources.CannotBeSubdivided);
                    }
                    else
                    {
                        requested.Add(new RequestedValue("cannotBeSubdivided", uniqueId, zone.DisplayName,
                            ReviewInputSources.CannotBeSubdivided, "只有第79條之1 的六種用途要填無法區劃分隔（先設 use）。"));
                    }
                }
            }

            private static void ApplyProject(FireReviewParameterDraft draft, McpToolArguments item, List<RequestedValue> requested)
            {
                var project = draft.Project ?? throw new McpToolException("這個文件沒有可讀取的專案資訊。");
                var uniqueId = project.Source.ElementUniqueId;

                void Ask(string field, string parameter) =>
                    requested.Add(new RequestedValue(field, uniqueId, "專案資訊", parameter, null));

                if (item.Has("fireResistiveConstruction"))
                {
                    project.FireResistive = YesNo(item.OptionalNullableBool("fireResistiveConstruction"));
                    Ask("fireResistiveConstruction", ReviewInputSources.FireResistiveConstruction);
                }
                if (item.Has("buildingUse"))
                {
                    throw new McpToolException(
                        "project.buildingUse 已停用：用途類組改為逐區劃填寫，請改用 zones[].useGroup（防火檢討_用途類組）。");
                }
                if (item.Has("floorsAboveGround"))
                {
                    project.FloorsAboveGround = Integer(item.OptionalNullableInt("floorsAboveGround"));
                    Ask("floorsAboveGround", ReviewInputSources.FloorsAboveGround);
                }
            }

            private static string UniqueIdOf(Document document, McpToolArguments item, string uniqueIdName, string elementIdName, string where)
            {
                var uniqueId = item.OptionalString(uniqueIdName);
                if (!string.IsNullOrWhiteSpace(uniqueId)) return uniqueId.Trim();

                var elementId = item.OptionalNullableInt(elementIdName, 1);
                if (!elementId.HasValue) throw new McpToolException($"{where} 的每一項都要有 {uniqueIdName} 或 {elementIdName}。");
                var element = document.GetElement(new ElementId((long)elementId.Value))
                              ?? throw new McpToolException($"{where} 中的 ElementId {elementId.Value} 不存在。");
                return element.UniqueId;
            }

            private static bool RequireBool(McpToolArguments item, string name, string row) =>
                item.OptionalNullableBool(name) ?? throw new McpToolException($"{row}：{name} 只能是 true 或 false（面板的勾選框沒有「未填」）。");

            /// <summary>是／否／空白, the three values the panel's 是否 columns hold.</summary>
            private static string YesNo(bool? value) =>
                value == true ? FireReviewEditableRow.YesText : value == false ? FireReviewEditableRow.NoText : string.Empty;

            private static string Integer(int? value) =>
                value.HasValue ? value.Value.ToString(CultureInfo.InvariantCulture) : string.Empty;

            private sealed class RequestedValue
            {
                public RequestedValue(string field, string uniqueId, string name, string parameter, string reason)
                {
                    Field = field;
                    UniqueId = uniqueId;
                    Name = name;
                    Parameter = parameter;
                    Reason = reason;
                }

                public string Field { get; }
                public string UniqueId { get; }
                public string Name { get; }
                public string Parameter { get; }
                public string Reason { get; }
            }
        }

        private static View ResolveView(UIApplication application, Document document, int? viewId)
        {
            if (viewId.HasValue)
            {
                var view = document.GetElement(new ElementId((long)viewId.Value)) as View
                           ?? throw new McpToolException($"ElementId {viewId.Value} 不是視圖。");
                if (view.IsTemplate) throw new McpToolException("這是視圖樣板，沒有可收集的構件。");
                return view;
            }

            var active = application.ActiveUIDocument?.ActiveGraphicalView ?? document.ActiveView;
            return active == null || active.IsTemplate ? null : active;
        }

        private sealed class FireReviewPackageResolution
        {
            public FireReviewPackageResolution(Guid packageId, FireReviewPackageList packages)
            {
                PackageId = packageId;
                Packages = packages;
            }

            public Guid PackageId { get; }
            public FireReviewPackageList Packages { get; }
        }
    }
}
