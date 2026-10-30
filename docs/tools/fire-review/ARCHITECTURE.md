# 建築防火檢討 — 架構

工具 ID：`fire-review`。規格見 [SPEC.md](SPEC.md)（§5 模組與分層、§6 工作包、§11 檢討、§13 失效）；
各條的細部設計見 [`rules/`](rules/)；Phase 1～3 的任務與交接紀錄見 [`history/`](history/)。

## 1. 動作與入口

| 面板動作 | 原 Ribbon 按鈕（已移除） | Command／視窗 | use case | MCP |
| --- | --- | --- | --- | --- |
| 1. 參數一鍵建立 | 防火參數一鍵建立 | `FireReviewParameterSetupCommand`、`FireReviewParameterSetupWindow` | `FireReviewParameterSetupPlanner`、`RevitFireReviewParameterInstaller` | — |
| 2. 防火區劃設定 | 防火區劃設定 | `FireReviewSetupCommand`、`FireReviewSetupWindow`（modeless） | `ReviewPackageSetup`、`AreaPlanProvisioning` | — |
| 3. 參數批次設定 | 防火參數批次設定 | `FireReviewParameterPanelCommand`、`FireReviewParameterPanelWindow` | `FireReviewParameterDraft`、`RevitFireReviewParameterWriter` | `fire_review_scan_parameters`、`_set_parameters` |
| 4. 開啟防火區劃編輯器 | 防火區劃編輯器 | `RegionEditorCommand`、`RegionEditor/*`（modeless） | `RegionEditorSession`、`RegionSolver`、`ApplyPlan`、`RevitZoneWriteBack` | — |
| 5. 開始檢討 | 防火區劃檢討 | `FireReviewCommand`、`FireReviewWindow`（modeless） | `FireReviewModel`（`AvailablePackages`／`TryScan`／`RunAndSave`）→ `FireReviewRunner` | `fire_review_list_packages`、`_check`、`_run`、`_get_results`、`_describe_result` |

五個動作在檢討面板的 `fire-review` 項目中依序列出（`Features/FireReview/FireReviewFeature.cs`），見 [review-panel SPEC](../review-panel/SPEC.md)。

## 2. 分層對應

| 層 | 專案／目錄 | 內容 |
| --- | --- | --- |
| Domain | `Domain/{Geometry,Regions,ReviewPackages,Reviews,Rules,ProjectSetup}` | 幾何、區劃草稿、套件、結果、規則引擎與運算式 |
| Application | `Application/Geometry` | 線網修復、區域求解、裁切 |
| | `Application/RegionEditing`、`WriteBack` | 編輯器狀態、差異預覽、寫回計畫、色彩方案 |
| | `Application/Candidates` | 區劃邊界候選、帷幕牆曝露與交接、挑空堆疊、樓層帶 |
| | `Application/Checks` | 面積、防火時效、防火門窗、帷幕牆交接、垂直區劃、第 79 條之 1 |
| | `Application/Parameters`、`ProjectSetup` | 參數目錄、用途類組、區劃用途、樓層編號、共用參數 |
| | `Application/Reviews`、`ReviewPackages` | Runner、檢討表、篩選、明細、標示、覆寫、失效 |
| | `Application/Documentation` | 圖說資料模型與版面：摘要列、圖例、圖紙版面與碰撞檢查、樣板設定（§6） |
| | `Application/Rules` | 規則集文件、Schema 驗證、編譯 |
| Revit Adapter | `Revit/{Candidates,Geometry,Parameters,ProjectSetup,ReviewPackages,Reviews,WriteBack,Versioning}` | 讀取模型、寫回 Area、標示檢討視圖、Extensible Storage |
| 外掛 | `src/BuildingRegulationReview/{FireReview,RegionEditor}`、`FireReview*Command.cs`、`RegionEditorCommand.cs` | WPF 視窗、Command、ExternalEvent |
| MCP | `src/BuildingRegulationReview/Mcp/FireReview/` | `FireReviewMcpTools`、`FireReviewJson` |
| 規則資料 | `src/BuildingRegulationReview/Data/fire-review-rules.json` | 有版本的結構化規則 |
| 共用參數 | `assets/SharedParameters/*.txt` | Big5＋CRLF，見 `.gitattributes` |

## 3. 資料與持久化

- 檢討套件（`ReviewPackage`）、檢討紀錄（`ReviewRun`）、覆寫存在 Revit `DataStorage + Extensible Storage`
  （`RevitReviewPackageRepository`、`RevitReviewRunRepository`）。
- 工具建立的元素以 `ManagedElementMark` 標記，重跑時只處理自己的元素。
- 失效：`ReviewStaleness`、`ReviewRunValidity`、`ReviewBaselineBuilder` 比對證據基線，標示需更新。

## 4. 設計決策

ADR-0002（刪除的 Area Plan 套件隱藏不刪）、ADR-0003（編輯器寫入區劃用途）、ADR-0004（MCP）、ADR-0005（用途類組逐區劃），
見 [`docs/adr/`](../../adr/)。

## 5. 驗證

單元測試在 `tests/BuildingRegulationReview.Core.Tests`；Revit 實機驗證見 [`docs/verification/`](../../verification/checklist.md)。

## 6. 圖說（Phase 4）

規格見 [SPEC.md](SPEC.md) §12。資料模型全部放在 `Application/Documentation`，不參考 Revit API 與 WPF：
版面要在建立任何視圖之前就能預覽與做碰撞檢查（SPEC §12.3），所以排版與碰撞必須在沒有開 Revit
的情況下也能算、也能測。

### 6.1 類別

| 類別 | 檔案 | 責任 |
| --- | --- | --- |
| `SheetRegion` | `SheetRegion.cs` | 圖紙上的矩形（公釐，原點在圖紙左下、Y 向上）；重疊、包含、交集、扣除邊緣帶 |
| `SheetLayoutTemplate` | `SheetLayoutTemplate.cs` | 樣板設定：紙張、留白、間距、平面圖欄寬比例、圖框保留區、最小可讀尺寸；`ContentRegion`、`Resolve` |
| `SheetSlotRequest`、`ViewportSlot` | `ViewportSlot.cs` | 一個視埠要什麼（key、種類、最小尺寸、是否選填）與拿到哪塊紙（自動／人工位置） |
| `SheetLayoutIssue` | `SheetLayoutIssue.cs` | SPEC §12.4 的可操作錯誤：重疊、超出邊界、壓到圖框、放不下、沒有可排版空間、不可放置、已在其他圖紙 |
| `SheetLayout` | `SheetLayout.cs` | `Arrange`（排版）、`WithSlotMovedTo`（預覽拖曳）、`WithReportedIssues`（Revit 才知道的問題）、`CanBePlaced` |
| `ReviewSummaryRow` | `ReviewSummaryRow.cs` | SPEC §12.1 的摘要列；非符合狀態一定要有理由，且拒收只寫「ok／符合」的不可追溯文字 |
| `ReviewLegendModel`、`LegendBlock`、`LegendRow` | `ReviewLegendModel.cs` | SPEC §12.2 的四區圖例；`SlotRequest` 估算所需紙張大小餵給排版 |
| `DocumentationSettings` | `DocumentationSettings.cs` | 樣板設定：版面、文字高度、面積精度、圖框與圖例樣板名稱、是否放單線圖、圖號前綴 |

名稱沿用 `Application/WriteBack/ReviewOutputNaming`（新增 `Sheet`、`Legend`、`SheetNumber`）。

### 6.2 已定案的設計決定

- **單位是公釐**。排版是紙張上的事，使用者輸入與閱讀的都是公釐；Revit 的圖紙座標是 feet，
  在 Adapter 邊界換一次（AGENT.md §3）。
- **自動排版不會產生重疊或超出邊界**。欄位放不下時是把視埠縮小並回報「放不下」，不是讓它溢出。
  因此一旦出現重疊或超出邊界，必定來自人工移動過的位置——那正是要告訴使用者的時候。
  這條是不變量，由 `SheetLayoutTests.AnAutomaticLayoutNeverOverlapsAndNeverLeavesThePaperOnAnyTemplate`
  以八種極端樣板（無留白、間距大於欄高、間距幾乎等於紙寬、平面幾乎佔滿寬度、最小尺寸大於紙張、
  保留區蓋滿整張紙、小到不能排版的紙）乘上 0～60 個圖例掃描守住，不是只驗一組版面。
- **人工位置參與欄位劃分，但工具不替使用者繞開它**。`SheetLayout.Arrange` 判斷「要不要留出圖例欄」
  時看的是圖紙上**所有**視埠，不只這次要自動排的那些：使用者把圖例挪動幾公釐之後，它仍然是一個
  佔住側欄的圖例，平面圖不能因此長大並壓上去——否則 SPEC §12.3「更新時應保留位置」會變成
  「位置保留了，但這張圖紙從此無法更新」。反過來，使用者把視埠拖進另一個欄位而造成的重疊，
  是使用者自己造成的，工具照實回報、不去設計繞道（矩形欄位也無法繞開紙中央的方塊）。
- **圖框保留區是提醒而非阻擋**。Revit 允許視埠壓在圖框上，而且很多圖框本來就留了空白給圖說；
  不允許的是悄悄放上去。重疊、超出邊界、放不下才是阻擋。
- **過期結果能不能出圖不做成設定**。SPEC §12.4 寫的是「不得」，做成選項就等於可以關掉。
- **最小可讀尺寸由樣板統一補足**（`SheetLayoutTemplate.Resolve`）：沒宣告尺寸的視埠不會被分到
  高度為零的一條，也不會變成看不見的視埠。

### 6.3 待定

- 摘要列的比較符號（`≦`／`≧`）來源：**已定案為存進 `ReviewResult` 與持久化 schema**
  （使用者 2026-10-31 決定）。`RuleOutcome.Comparator` 目前沒有傳進 `ReviewResult`，P4-T02 要
  新增該欄位、由 `RuleOutcome.ToReviewResult` 傳下去、`ReviewResultRecord` 加一欄並把
  `ReviewRun.CurrentSchemaVersion` 升到 `1.2`。注意 `ReviewRunStorageMapper.FromRecord` 現在只接受
  `1.0`（legacy）與當前版本，升版後**必須**同時讓它接受 `1.1`，否則既有模型裡存的 run 會讀不出來；
  `1.1` 的 run 沒有符號，摘要列退回由檢討項目推定並標示。
- Legend／Sheet 的受管理標記：`ManagedElementKey` 要求 Zone ID，圖紙與圖例是整個套件一份，
  P4-T04 要決定是放寬該鍵還是另立一組鍵。
- `ReviewPackage` 目前只有 `LegendViewUniqueIds`、`SheetUniqueId` 欄位，還沒有對應的
  `WithLegendViews`／`WithSheet`，P4-T04 補。
- 圖說的 MCP 工具（原則 1）在 P4-T05 一併設計：`fire_review_document_*`。
- 排版預覽視窗要把 `Article164LayoutPreviewWindow` 抽成共用（DESIGN.md §4.1 已標註），P4-T04 處理。

