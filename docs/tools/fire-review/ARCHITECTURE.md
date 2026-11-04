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
的情況下也能算、也能測。真的動到 Revit 文件的只有 `Revit/Documentation` 下的三個 Adapter 類別
（`RevitSheetWriter`、`RevitTitleBlockCatalog`，§6.2.5；`RevitLegendWriter`，§6.2.7），
它們只負責讀回實況與把計畫執行出來。

### 6.1 類別

| 類別 | 檔案 | 責任 |
| --- | --- | --- |
| `SheetRegion` | `SheetRegion.cs` | 圖紙上的矩形（公釐，原點在圖紙左下、Y 向上）；重疊、包含、交集、扣除邊緣帶 |
| `SheetLayoutTemplate` | `SheetLayoutTemplate.cs` | 樣板設定：紙張、留白、間距、平面圖欄寬比例、圖框保留區、最小可讀尺寸；`ContentRegion`、`SideColumnWidthMm`（非平面圖那一欄的寬度，`Arrange` 與圖例寬度上限共用同一個定義）、`Resolve`；換紙張走 `WithMeasuredPaper`（圖框量到的）或 `WithChosenPaper`（使用者填的，範圍 `MinPaperMm`～`MaxPaperMm`，§6.2.16），兩者都把保留區重新貼齊邊界 |
| `SheetSlotRequest`、`ViewportSlot` | `ViewportSlot.cs` | 一個視埠要什麼（key、種類、最小尺寸、是否選填）與拿到哪塊紙（自動／人工位置） |
| `SheetLayoutIssue` | `SheetLayoutIssue.cs` | SPEC §12.4 的可操作錯誤：重疊、超出邊界、壓到圖框、放不下、沒有可排版空間、不可放置、已在其他圖紙 |
| `SheetLayout` | `SheetLayout.cs` | `Arrange`（排版）、`WithSlotMovedTo`（預覽拖曳）、`WithReportedIssues`（Revit 才知道的問題）、`CanBePlaced` |
| `ReviewSummaryRow` | `ReviewSummaryRow.cs` | SPEC §12.1 的摘要列；非符合狀態一定要有理由，且拒收只寫「ok／符合」的不可追溯文字；過期標〔需更新〕、推定符號標在條文括號內 |
| `ReviewSummary`、`ReviewSummarySection` | `ReviewSummary.cs` | SPEC §12.1 的區劃檢討摘要：由 `ReviewTable` 建出每個檢討項目的摘要列、總狀態、統計與圖紙註記（規則版本、檢討時間、過期、推定符號） |
| `ReviewLegendModel`、`LegendBlock`、`LegendRow` | `ReviewLegendModel.cs` | SPEC §12.2 的一張表：永遠七節的 `Sections`（檢討表）＋三區 `LegendBlock`（構件防火時效對照、顏色說明、檢討紀錄）。`Draw` 把七節排在三區之前，依 `columns` 分欄排出逐行版面（雙欄的左欄＝`TwoColumnLeftSections`，一節不切兩欄，放不下整節往下一欄流）；`SlotRequest` 直接取它的尺寸餵給排版（P4-T3R 改寫，§6.2.22、§6.2.23） |
| `ReviewTableSection`、`ReviewTableLine`、`ReviewTableClause`、`ReviewTableSymbol`、`ReviewTableApplicability`、`ReviewTableSectionSource` | `ReviewTableSection.cs` | SPEC §12.2 送審版面「防火區劃檢討表」的一節：節次、標題、法源、逐字條文、圖式樣本（`StyleKey`＝樣式鍵，§6.2.24）、結論行（沿用 `LegendRow`）、適用性、判定來源。`PrintedLines`（`ReviewTableLine`：是否標題、是否可截短、色塊）是這一節印什麼的**單一來源**，`Lines` 與 `ReviewLegendModel.Draw` 都讀它（P4-T3R，§6.2.21、§6.2.22）；`SummaryText` 是這一節一行摘要（節次＋標題＋判定來源＋適用性＋結論首列）的單一來源，MCP 當 `text` 帶出去（§6.2.25）。**命名注意**：與 `Application.Reviews.ReviewTableSection`（檢討結果表的檢討項目區塊）同名，**決定不改名**（§6.2.25），同時 import 兩個命名空間時要用 `using` 別名 |
| `ReviewTableVerdict` | `ReviewTableVerdict.cs` | 自動節（一、二）的結論行彙總（檢討表規格 §5.1）：`◎⟨發現⟩→⟨判定⟩` 一行，後面逐列列出未符合與待確認的摘要原文行。只加文字不判定，待確認不得印成 OK（P4-T3R，§6.2.22） |
| `ReviewTableCaseFacts`、`ReviewTableApplicabilityRules` | `ReviewTableApplicabilityRules.cs` | 七節的適用性推導（檢討表規格 §3.3）：facts 只讀該次 run 自己存的 evidence，推不出來就「資料不足＋說出缺什麼」，不猜、不補預設值（P4-T3R，§6.2.22） |
| `ReviewTableSectionKind`、`ReviewTableSectionDefinition`、`ReviewTableSections` | `ReviewTableSections.cs` | 七節的固定部分：標題、法源、**現行條文逐字原文**（2026-11-04 以 `taiwan-building-code` MCP 核對）、預設圖式、判定來源、條文本身要說的話（`Notes`）；`ManualVerdictText` 是人工節印的空格（P4-T3R，§6.2.21） |
| `LegendTextMetrics` | `LegendTextMetrics.cs` | 一行字在紙上多寬（em）、超過寬度怎麼斷行（`Wrap`，不丟字、續行不縮排）、要截斷時截在哪（`Cap`，行尾 `…（詳見檢討表）`）。`EmWidth` 全域唯一一份（P4-T05，§6.2.12） |
| `LegendDrawing`、`LegendLinePlacement` | `LegendDrawing.cs` | 圖例在紙上的逐行位置（公釐、以圖例自己的左下角為原點、Y 向上）與樣本矩形（顏色或 `FillPatternName`＝圖式的樣式鍵，§6.2.23、§6.2.24）；`Content` 由畫出來的行回推 `LegendContent`，所以「要畫的」與「要比的」同一個來源（P4-T05） |
| `ReviewLegend` | `ReviewLegend.cs` | 組出七節＋三區：第一、二節的結論由 `ReviewTableVerdict` 彙總摘要，第三～七節印條文與人工確認欄位，七節的適用性由 `ReviewTableApplicabilityRules` 推導；三區仍是檢討表的 Type 彙總、`ReviewMarkupPlan` 的紅色標示與區劃底色、規則版本／時間／執行狀態（P4-T03，P4-T3R 改寫） |
| `LegendTemplateChoice`、`LegendHostKind`、`LegendTemplateOption`、`LegendHostAvailability` | `LegendTemplateChoice.cs` | 圖例要放在哪種視圖（圖例視圖／退用繪圖視圖）、要套哪個 View Template，以及每一種 fallback 的明確警告（P4-T03） |
| `LegendContent` | `LegendContent.cs` | 一份檢討表「說了什麼」：印出的行（七節在前、三區在後）＋色塊，兩邊同樣正規化，供重跑比對。條文也是內容，所以手改過條文的圖例會被判為需更新（P4-T3R） |
| `LegendUpdatePlan`、`LegendUpdateStep`、`ExistingLegendView` | `LegendUpdatePlan.cs` | 重跑時的 Create／Update／Unchanged／Remove 步驟、需人工處理項與「工作包記得但已不存在」的 UniqueId（P4-T03）；`Remember` 算出執行後工作包要記住哪些圖例、以什麼順序（P4-T05） |
| `SheetTitleBlockChoice`、`SheetTitleBlockResolution`、`SheetTitleBlockOption` | `SheetTitleBlockChoice.cs` | 圖紙要用哪一個圖框（設定指定／由專案決定／專案沒有圖框），以及每一種 fallback 的明確警告（P4-T04） |
| `SheetAssemblyPlan`、`SheetChange`、`SheetStep`、`ViewportStep`、`ExistingSheet`、`ExistingViewport` | `SheetAssemblyPlan.cs` | 重跑時圖紙本身（Create／Update／不變）與每個視埠（Create／Update／不變／刪除）的步驟、需人工處理項、`ForgottenSheetUniqueId`、`BlockedByLayout`，以及帶著「別人的視埠擋到路」的 `Layout`（P4-T04） |
| `ViewportPlacementSignature` | `ViewportPlacementSignature.cs` | 視埠位置記錄的格式與解析（`BCRVP/1/<slotKey>/<x>/<y>`，數字用 invariant）、`IsManualPosition`（記錄與現況對不上、或沒有記錄／讀不懂＝人工位置）（P4-T04） |
| `SheetAssemblyResult`、`SheetAssemblyResultItem`、`SheetAssemblyResult.Builder` | `SheetAssemblyResult.cs` | 圖說組裝的結果：四種結局（`Complete`／`Preview`／`RolledBack`／`Stopped`）、每個步驟成功與否、註記與需人工處理項、`Remember(package)` 回寫 `SheetUniqueId`；`Builder` 的 `carried` 收下 plan 之前就說過的話、`Said` 是之後繼續寫的同一個收集器（P4-T04） |
| `DocumentationNotes` | `DocumentationNotes.cs` | 還沒有 plan（因此還沒有 `Builder`）的階段怎麼說話：量紙張與讀回圖紙的註記與需人工處理項，交給 `Builder` 的 `carried`；另含訊息裡長名單的截短（`Abbreviate`）（P4-T04 review 修正） |
| `RevitTitleBlockCatalog` | `Revit/Documentation/RevitTitleBlockCatalog.cs` | 列出圖框（「家族名 : 類型名」）、包 `SheetTitleBlockChoice.Decide`、`Pick`（排版前就要知道「由專案決定」會挑哪一個）／`Resolve`（交易內啟用並回報）、`OnSheet`（既有圖紙的圖框名＋數量）、從 `SHEET_WIDTH`／`SHEET_HEIGHT` 量紙張並交給 `WithMeasuredPaper`（P4-T04） |
| `RevitSheetWriter`、`SheetReadback` | `Revit/Documentation/RevitSheetWriter.cs` | Revit 端唯一會動到圖紙與視埠的地方：`Read`（既有圖紙、`ExistingSheet`、人工位置三樣一起讀）、`ReusableSheet`（只有帶本工具標記的圖紙才會被沿用，`Inspect` 與 `Assemble` 都只拿它）、`Inspect`（只有 Revit 知道的不可放置／已在其他圖紙）、`Assemble`（`TransactionGroup` 下建立／更新圖紙與視埠，`dryRun` 整組 `RollBack`）（P4-T04） |
| `RevitLegendWriter`、`LegendApplyResult` | `Revit/Documentation/RevitLegendWriter.cs` | Revit 端唯一會動到圖例視圖的地方：`Availability`／`Templates`／`Decide`（專案能用哪種視圖與哪些樣板）、`Read`（工作包自己的圖例現在說什麼、是否被放在別人的圖紙上）、`Apply`（**要求呼叫端已開好 Transaction**：複製圖例視圖或建繪圖視圖、套樣板、1:1、逐行畫文字與色塊、刪多餘的圖例），結果帶要放進圖紙 slot 的 `ElementId` 與工作包要記住的 UniqueId（P4-T05）。圖式樣本與區劃色塊走兩條路、兩種簽章（`symbol`／`swatch`），讀回只算色塊（§6.2.24） |
| `ReviewSymbolStyles`、`ReviewSymbolStyle`、`ReviewSymbolRecipe` | `Revit/Documentation/ReviewSymbolStyles.cs` | 「一個圖式長什麼樣」的唯一決定點：以 `ReviewTableSymbol.StyleKey` 取（或建立）穩定名稱的 `FilledRegionType`——網格類建填滿樣式、線框類設成無填滿並由邊界線寬／虛線線樣式表現、實心取專案的 Solid fill；找不到指定樣式時退回實心並留警告。**平面圖的區劃種類著色要向這裡取同一個型別**（P4-T3R，§6.2.24） |
| `ReviewMarkupColors` | `../Reviews/ReviewMarkupColors.cs` | 檢討視圖唯一會自己上的顏色（未符合＝`#FF0000`）；Revit 標示器與圖例共用同一個值 |
| `ReviewRunStateText` | `../Reviews/ReviewReadableText.cs` | 執行狀態的中文（執行中／已完成／已取消／執行失敗），SPEC §12.2 要印在圖上 |
| `DocumentationSettings` | `DocumentationSettings.cs` | 樣板設定：版面、文字高度、面積精度、圖框與圖例樣板名稱、是否放單線圖、圖號前綴、圖例寬度上限（`LegendMaxWidthMm`，null＝由樣板側欄決定）、每列最多行數（`MaxRowLines`，0＝不限制）、檢討表欄數（`ReviewTableColumns`，1～2，預設 2＝雙欄，§6.2.23）；唯讀的 `LegendWidthLimitMm`、`LegendHeightLimitMm`（＝`Layout.ContentRegion.HeightMm`，分欄的流動上界） |
| `DocumentationChoices` | `DocumentationChoices.cs` | 專案給那兩個「從專案裡挑」的設定什麼可挑：圖框類型清單、可套用到圖例的視圖樣板清單（`ForHost`）、`LegendHostAvailability`。主視圖種類問 `LegendTemplateChoice`，面板下拉與 `fire_review_document_check` 的 `choices` 同一份（P4-T05，§6.2.13） |
| `DocumentationEligibility` | `DocumentationEligibility.cs` | SPEC §12.4 的過期防護：沒有已完成紀錄＝連預覽都不行、過期＝只能預覽、現行＝可以出圖；拒絕的理由用摘要自己的字（P4-T05） |
| `ReviewSheetSlots` | `ReviewSheetSlots.cs` | 圖紙的三個 slot key（`plan`、`legend`、`diagram`）。會被寫進視埠的位置記錄，所以逐字固定（P4-T05） |
| `FireReviewDocumentModel`、`FireReviewDocumentResult` | `src/BuildingRegulationReview/FireReview/FireReviewDocumentModel.cs` | 圖說的 use case（外掛專案，吃 `Document`、不碰 WPF）：`Read`（能不能出圖，不開交易）、`ReadChoices`（圖框與圖例樣板的候選清單，單一讀取點，§6.2.13）、`Produce`／`TryProduce`（外層 `TransactionGroup` 底下建圖例→量紙張→讀回圖紙→排版→組裝→回寫工作包，`dryRun` 整批復原）（P4-T05，§6.2.8） |
| `DocumentationReport`、`DocumentationReportSection` | `DocumentationReport.cs` | 一次圖說製作給人看的樣子：一行標題＋六塊（模型變更／檢討摘要／圖紙排版／註記／需人工處理／逐項結果）。面板項目與 MCP 工具共用；被擋的理由優先於圖紙摘要，同一句話只出現一次但只有一個階段知道的話一定出現（P4-T05，§6.2.9） |
| `FireReviewDocumentWindow`、`FireReviewDocumentCommand`、`ReviewPackagePicker` | `src/BuildingRegulationReview/FireReview/`、`src/BuildingRegulationReview/FireReviewDocumentCommand.cs` | 面板項目「圖說製作」：無模式視窗（掃描／預覽／產生都經一個 `ExternalEvent`）、面板進入點、三個面板項目共用的套件選擇流程（P4-T05，§6.2.9）；視窗嵌一個 `DocumentationSettingsEditor`，按鈕按下時才讀欄位、掃描時順便填下拉清單（§6.2.13） |
| `DocumentCheckTool`、`DocumentRunTool`、`DocumentOutputTool`、`FireReviewDocumentJson` | `src/BuildingRegulationReview/Mcp/FireReview/FireReviewMcpTools.cs`、`FireReviewDocumentJson.cs` | 圖說的三個 MCP 工具（`fire_review_document_check`／`_run`／`_get_output`）與它們的 JSON：包的是面板按下去呼叫的同一段 use case 與同一份 `DocumentationReport` 用字，只多加 UniqueId、毫米與筆數（P4-T05，§6.2.10）；`_check` 與 `_run` 開同樣十一個圖說設定參數（`AddDocumentSettingsSchema`／`DocumentSettings` 共用一份，含檢討表欄數），`_check` 另回傳 `choices`；`_run` 與 `_get_output` 回傳 `reviewTable`＝七節的判定來源、適用性與結論（§6.2.13、§6.2.16、§6.2.25） |
| `SheetLayoutPreviewWindow` | `src/BuildingRegulationReview/Documentation/SheetLayoutPreviewWindow.cs` | 共用的排版預覽視窗（DESIGN §4.1）：畫紙張、保留區與每個視埠，拖曳安排位置，隨拖曳列出重疊／超出邊界／放不下，「重新排版」，有擋下的問題時不讓確定。只顯示與拖曳，位置與碰撞一律問 `SheetLayout`（P4-T05，§6.2.11） |
| `DocumentationSettingsEditor` | `src/BuildingRegulationReview/Documentation/DocumentationSettingsEditor.cs` | 共用的「圖說設定」`Expander`（DESIGN §4.1，預設收合）：十一個 `DocumentationSettings` 欄位（含紙張寬高與「檢討表欄數」下拉，§6.2.16、§6.2.25）、以宣告的範圍常數做中文範圍檢查（`TryBuild`／`BuildOrDefault`）、下拉清單由呼叫端在 API context 讀好的 `DocumentationChoices` 填（`ShowChoices`）。自己不讀模型（P4-T05，§6.2.13） |

檔案欄的相對路徑以 `src/BuildingRegulationReview.Application/Documentation/` 為基準；標 `Revit/` 開頭的兩個
類別在 Revit Adapter 專案（`src/BuildingRegulationReview.Revit/Documentation/`），是這一節唯一參考 Revit API 的程式。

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
- **比較符號存在結果裡，不由圖說推算**（使用者 2026-10-31 決定，P4-T02 實作）。
  `ReviewResult.Comparator` 由規則引擎的 `RuleOutcome.Comparator` 一路傳下來，持久化
  schema 升到 `1.2`（存名稱不存數字）。`null` 是三種合法答案，不是遺漏：沒有比較的結果；
  比較方式不屬六個符號的結果（第79條之2第3項拿「第一款」比「第一款或第二款」，那是歸屬而非相等）；
  以及 `1.1` 以前存的 run。
- **舊的持久化版本一律續讀，不升版即拒**。`ReviewRunStorageMapper.SupportedSchemaVersions`
  列出 1.0／1.1／1.2 三種；讀不出來的 run 等於使用者整份檢討作廢。
- **讀不懂的符號退成「沒有符號」，不讓一個字作廢整份檢討**（P4-T02 code review 修正）。
  符號不參與判定——判定與兩個值各自分開存——所以 `ReviewRunStorageMapper` 讀到不認得的名稱
  （未來新增第 7 個 `RuleComparator` 而未升版、或單一欄位毀損）時當 `null`，該列印「／規定」不宣稱
  方向。拋錯的後果與拒讀舊版一樣：使用者模型裡那份檢討打不開。**判定真正依賴的欄位（狀態、規則、
  實際值、規定值）仍然嚴格**，讀不懂就拋。
- **run 記住自己是從哪個 schema 版本讀出來的**（`ReviewRun.SchemaVersion`，P4-T02 code review 修正）。
  原本回傳常數 `CurrentSchemaVersion`，等於讀完就忘，圖說無從分辨「`1.1` 沒存符號」與「`1.2` 的這個
  結果本來就沒有比較」。兩者的處置相反（前者可推定、要提示重跑；後者不可推定、重跑也不會變），
  所以版本隨 `FromRecord` 存進 run，並經 `WithOverrides` 傳下去（`Complete` 產生的是本版結果，固定
  帶 `CurrentSchemaVersion`）。
- **Revit Extensible Storage 的已釋出 GUID 不改寫**。加 `Comparator` 一欄另立
  `BCR_ReviewResult_v2`／`BCR_ReviewRun_v2`（Run 的 `Results` 以子 schema GUID 指向 Result，
  所以兩個都要新 GUID）。讀取時 `LookupRuns()` 新版優先、舊版續讀（`ResultFrom` 對缺少的
  `Comparator` 欄位容忍）；遷移發生在 Save：寫入新版後刪掉同一個 DataStorage 上的舊 entity，
  否則同一個 run 會被讀到兩次、其中一次沒有符號。
- **舊版 schema 由外掛自己定義，不依賴「Revit 開檔會註冊文件裡的 schema」**
  （`ReviewRunSchemas.EnsureLegacy`，P4-T02 code review 修正）。v1 的 run schema 以子 schema GUID
  指向 v1 的 result schema，所以讀舊 run 需要兩者都存在；若只 `Schema.Lookup` 而該假設不成立，
  `LookupRuns()` 會回空、舊 run 讀成「不含任何已知 schema」——正是這次遷移最想避免的事。
  `Lookup ?? Build` 本來就是冪等的（文件自己註冊過就用那一份），成本只有把 v1 定義逐字保留一份。
  v1 的定義**不得修改**：已釋出的 GUID 不能換定義。
- **符號只在「每條規則方向一致」的檢討項目才推定**（`ReviewSummary.InferredComparator`）。
  依出貨規則檔 `fire-review-rules.json`：區劃面積全部 `<=`、構件防火時效全部 `>=`、防火門窗全部
  `==`，可以推定並在該列條文括號內標「比較符號依檢討項目推定」；帷幕牆區劃交接（投射深度／時效
  `>=` 與遮煙 `==` 混用）、垂直區劃（第79條之2第1項同時要求時效與遮煙性能）、區劃面積免除
  （不做比較）**不推定**，印「／規定」只說明哪個值是哪個，不宣稱方向。猜錯方向印在圖上收不回來。
  這個分類有測試直接讀出貨規則檔核對（`The_inference_policy_matches_the_shipped_rules_it_was_derived_from`），
  規則檔哪天多一條方向不同的規則，測試會先失敗，而不是讓舊 run 的圖上出現錯的方向。
- **推定還要再滿足兩個條件**（P4-T02 code review 修正）：run 的來源 schema 版本沒存符號
  （`ReviewRunStorageMapper.RecordsComparators`），且該列**實際值與規定值都在**。少了前者，
  `1.2` 的保留判斷／不適用列會被標成「符號未隨結果保存，重新執行檢討即會保存實際符號」——那句話對
  這些列永遠做不到，等於圖上掛著一個使用者無法消除的警語。少了後者，沒有值可比的列也會拿到符號。
- **人工覆寫的理由也要過不可追溯守門**（P4-T02 code review 修正）。`ReviewSummaryRow` 的守門看的是
  組好的整句，而覆寫路徑組出來的是「人工覆寫（原為…；某人，日期）：ok」，永遠不等於裸的「ok」，
  守門形同虛設——而這正是守門存在的理由：覆寫成「符合」時，那行理由就是圖上全部的依據。
  `ReviewSummary.Reason` 改成在組句**前**先問 `IsReasonUntraceable(覆寫原因)`，為真時保留原文並附
  「（未留下可追溯理由，詳見檢討表結果 <id>）」。不刪原文，因為刪掉就看不出這個覆寫沒有依據。
- **摘要由 `ReviewTable` 建，不自己再判一次**。有效狀態（人工覆寫）、過期、區劃名稱、類別、Type、
  開口種類、第79條之2款次都已由檢討表決定；圖說再算一套就等於第二種意見，而跟自己的檢討表不一致的
  圖說比沒有圖說更糟（AGENT.md 原則 4）。
- **人工覆寫的列可以沒有數字，但一定有理由**。覆寫常常正是因為量不到東西，所以
  `ReviewSummaryRow` 的「有判定就要印數字」守門對 `verdictIsManual` 讓路——代價是這種列一律要通過
  理由守門（含 `符合` 狀態），因為那行理由就是它全部的依據。

#### 6.2.1 圖例內容（P4-T03）

- **圖例不自己判定、也不自己算第二套數字**。狀態與統計一律取檢討表的 `ReviewTableGroup`，
  數字與比較符號一律取 `ReviewSummaryRow`（用 `ResultId` 對上，不靠位置），精度因此自動跟著摘要。
  同一張圖紙上的圖例與摘要互相矛盾，比沒有圖例更糟。
- **`構件防火時效` 只按 Type 彙總**（SPEC §11.5 第 7 項明文）。400 面牆六種 Type 就是六列；
  列的順序改用 `ReviewTableGroup.Label`（類別→Type 名稱）排序，而不是跑檢討時遇到的順序——
  排序不是判定，而使用者要拿這次的圖例跟上一次的印出來比對（P4-T03「重跑更新既有內容」）。
- **一個 Type 在不同區劃可能被要求不同時效，就把它們都印出來**，不挑一個：只印其中一個會被讀成
  全部都是那個要求。超過三種改印「等 n 種」，沒有值的印「—」並排在最後。
- **一個 Type 的各列符號不一致時不印符號**，改印「設計 x／法規要求 y」只說明哪個值是哪個。
  推定來的符號（1.1 run）在 Type 列上也要標註「比較符號依檢討項目推定」：這一列正是使用者
  拿來跟性能認證書核對的那一列，方向就是它全部的主張。
- **顏色說明只說明這張圖上真的有的顏色**。有 `ReviewMarkupPlan` 時逐類列出並報數量（區劃填滿區域、
  元素顯示覆寫、立面層間帶）。沒有 plan 時**不是印一句通用的「紅色填滿區域與紅色元素顯示覆寫」**，
  而是照 `ReviewMarkupPlan.Build` 的同一組判斷、同一個順序推出要印哪幾列（2026-10-31 code review
  修正，原本的單列同時聲明兩種標示，只有區劃未符合的套件一定有一半在說謊）：過期的不畫
  （SPEC §13.1）→ 區劃面積未符合畫填滿區域 → **連結模型裡的元素不畫**（主模型無法逐元素覆寫）→
  其餘畫在元素上。所以未符合全在連結模型的套件不印任何紅色列。
  剩下一個方向的近似：`Build` 還會跳過抓不到邊界的區劃，那只有 Adapter 知道，所以**退路的列不報數量**
  （數字錯比沒有數字更糟），拿得到 plan 的呼叫端一定要把 plan 傳進來。
  其餘五態不上色，所以圖例不提——它們逐列寫在上面的摘要區。
- **`#FF0000` 只定義一次**（`ReviewMarkupColors.Fail`，放在 Application）。原本紅色寫在
  `RevitReviewViewMarker` 裡，圖例要解釋顏色就得抄一份；抄錯的後果是圖例說的顏色跟圖上畫的不同。
- **區劃底色按區劃而非按 Area 列**：一個區劃切成數塊會有數個 Area，名稱與顏色相同
  （`ColorSchemeEntries` 也是這樣摺疊）。只列本工作包檢討過的區劃（比對 `ZoneId`），
  並同時印出色碼，讓黑白輸出也讀得出對應。
- **過期與推定符號兩句話用摘要自己的字**（`ReviewSummary.StalenessNote`、`InferredComparatorsNote`，
  由 `Notes` 組起來）。圖例與摘要下方的註記若各寫一句，同一張圖紙會出現兩種說法。
- **印在圖上的字不引用本專案 SPEC 的章節號**（2026-10-31 code review 修正）。`StalenessNote` 原本寫
  「…不得作為正式完成圖說（規則第12.4節）」，但那是本工具 SPEC 的 §12.4，而這句話在圖紙上就緊鄰著
  真正的法條引用（建築技術規則建築設計施工編第79條、第79條之1…），讀圖的人分不出來；
  建築技術規則的防火區劃是**第四節／第79～86條**，根本沒有第12.4節，查也查不到。
  SPEC 條號留在程式註解與這份文件裡（註解引用 spec 條號是本專案的規範），不進使用者看得到的字串。

#### 6.2.2 圖例的樣板 fallback 與重跑更新（P4-T03）

- **指名的樣板找不到就退用預設，但一定要說**（`DocumentationSettings.LegendTemplateName` 的 XML doc
  早就寫了這條）。沒指名樣板不是警告（那正是設定留空的意思）；指名而專案裡沒有、或名稱只差大小寫、
  或那個樣板屬於另一種視圖，都各有一句話說明發生什麼事，並附上「專案目前有哪些樣板」讓使用者能改。
  只差大小寫的情形**仍然套用**並標註（看得見的提醒不是悄悄替換）；有數個只差大小寫的同名樣板則不猜。
- **樣板帶著它屬於哪種視圖**（`LegendTemplateOption.Host`）。Revit 的 View Template 綁定視圖類型，
  圖例視圖樣板套不到繪圖視圖上；少了這個資訊，退用繪圖視圖的專案會「看起來找到了樣板」，
  然後在真的要套上去的那一刻失敗——那是警告已經來不及的地方。
- **專案裡一個圖例視圖都沒有時退用繪圖視圖，並明確警告**（使用者 2026-10-31 決定）。
  Revit API 無法從零建立 Legend 視圖，只能複製既有的，所以這是真實情境。退用繪圖視圖的代價是
  那張圖例不能跨圖紙重複使用（本工具一個工作包一張圖紙，目前用不到），換來的是圖說內容完整。
  連繪圖視圖類型都沒有時回報無法建立，與 `RevitDraftingViewWriter` 對單線圖的處置一致。
- **呼叫端一定要把 `LegendTemplateChoice.Warnings` 和 `LegendUpdatePlan.ManualActions` 一起顯示，
  不能只看其中一個**（P4-T04 接圖紙時的硬性要求）。樣板 fallback 的話只在 `choice.Warnings` 裡，
  所以 plan 不重複存一份（同一句話出現兩次）；代價是 `BlockedByHost` 的計畫自己不帶原因。
  為了不讓它被整個吞掉，`IsEmpty` 明確排除 `BlockedByHost`（也要求 `Steps` 非空）：
  「沒有步驟」不得被讀成「專案已經是對的」，否則就會印出一張既沒有圖例、也沒有任何說明的圖紙——
  那正好抵銷這條 fallback 存在的理由（2026-10-31 code review 修正）。
- **既有的退用結果是黏著的**：之後專案多了圖例視圖，也沿用既有的繪圖視圖、只標註一句，不改建。
  改建會把使用者已經排好的視埠一起丟掉。
- **重跑比對的是「圖例說了什麼」，不是版本號**（`LegendContent`：印出的行＋色塊）。
  色塊要比，因為顏色就是內容：區劃在編輯器裡改了顏色，每一行字都還一樣（紅色的列只有色塊帶顏色），
  而還在解釋上週顏色的圖例比沒有圖例更糟。兩邊都**先在換行處拆開**、都 trim、都丟掉空行，
  否則每次重跑都在改寫同一份內容。換行這一步是必要的（2026-10-31 code review 補）：人工覆寫的理由
  是在多行輸入框打的（`FireReviewOverrideDialog`），所以一個 `LegendRow` 可能自己帶著換行，
  這一側算一行、Adapter 逐行讀回來算兩行，那麼這個套件**永遠不會出現 `不變`**。兩邊都正規化到
  比較小的單位，比對就與各自怎麼包行無關。
  Adapter 讀不到內容時回 `LegendContent.Empty`，那永遠不等於要印的內容，所以改寫而不是假設它一樣。
- **`LegendContent.Swatches` 不是逐行對齊的**：第 n 個色塊是第 n 個**帶顏色的列**，標題、不帶色的列與
  空區塊提示都不貢獻色塊。Adapter 讀回來時照閱讀順序列出找到的色塊就好，補成與行數一樣長會導致
  每次都比不相等。
- **一律靠 UniqueId 找既有圖例，不靠名稱，也不改名**（SPEC §10.5 第 5 項）。使用者改過名的圖例還是
  這個工作包的圖例，`ReviewOutputNaming.Legend` 只在建立那一刻用得到。
- **只動工作包自己記得的圖例**（`ReviewPackage.LegendViewUniqueIds`，依記錄順序，第一個還在的就是這次要更新
  的那一個）。不在清單裡的圖例是別人做的，不碰。多餘的自己的圖例會刪掉（取消的執行、手動複製都會留下），
  但**已經放在別的圖紙上就改回報**——刪視圖會連那張圖紙上的視埠一起刪掉，與 `ColorSchemePlan`
  不刪「使用中」色彩項目同一個理由。
- **工作包記得但已不存在的 UniqueId 列成 `ForgottenUniqueIds`，不當成警告**：使用者刪掉視圖是正常的，
  重建就好；列出來是為了讓工作包停止記著死掉的 id。
- **圖例的受管理標記用 `ManagedOutputKey` 的新種類 `Legend`**（不是放寬 `ManagedElementKey`）。
  `ManagedOutputKey` 本來就是「一個工作包一份的容器」用的鍵，不要求 Zone ID，圖例正好是這種東西；
  一個工作包一份，所以 `HasSubject` 為 false。既有 token 的格式不變，新增種類是純增加。

#### 6.2.3 圖紙的受管理標記與圖框（P4-T04）

- **圖紙的受管理標記走 `ManagedOutputKey` 的新種類 `Sheet`（token `sheet`），不是只靠
  `ReviewPackage.SheetUniqueId` 單獨認**（§6.3 原本待定，2026-10-31 定案）。兩者都要，各管一件事：
  `SheetUniqueId` 是「這個工作包的圖紙是哪一張」，標記是「這張圖紙是不是本工具做的」。只有前者時，
  使用者自己做了一張同名圖紙、或工作包的記錄因取消的執行而對不上，重跑就會去改寫不屬於自己的圖紙；
  這與圖例、面積色彩配置用標記的理由完全相同，所以不另立一套。一個工作包一張圖紙，`HasSubject` 為 false。
  新種類加在 enum **最後面**，既有五個 token 一字未改（持久化只走 token 字串）。
- **圖框的決定與圖框的幾何分開**：`SheetTitleBlockChoice` 只決定「用哪一個圖框」（設定指定／由專案
  決定／專案沒有圖框），不帶紙張尺寸。紙張大小與圖框保留區都要從真正的族群量，量到之後必須
  **成對**交給 `SheetLayoutTemplate.WithPaper` 與 `WithReserved`（`WithPaper` 會丟掉既有保留區，
  只改紙張尺寸就會讓內容排到圖框上去），所以整個量測留在 Revit 端一次做完，不在這裡先湊半套。
- **圖框名稱是一個字串，因為設定就是一個字串**。Revit 的圖框是 `FamilySymbol`（有族群名也有類型名），
  專案裡的人把哪一個、或哪種組合叫做「A1 圖框」是專案慣例，不是這一層能決定的事；Adapter 在
  `DocumentationSettings.TitleBlockTypeName` 與 `SheetTitleBlockOption.Name` 兩邊用同一種拼法，
  警告再把它原字引回去，對不上時看得見而不是莫名其妙。
- **指定的圖框找不到時不阻擋圖紙，只退回「由專案決定」並警告**。圖例與圖紙在這點不同：
  圖例在專案連一種可用視圖都沒有時真的無處可畫（`LegendTemplateChoice.CanCreate`），
  而圖紙沒有圖框照樣建得起來，所以 `SheetTitleBlockChoice` 沒有 `CanCreate`。
  只差大小寫時沿用並說一句；有數個只差大小寫的同名圖框時**不猜**，退回由專案決定。
  設定留空不是警告——那正是 `DocumentationSettings.TitleBlockTypeName` 留空的意思（由 Adapter 挑並回報）。
- **`ReviewPackage.WithLegendViews` 整份取代、不累加**：`LegendUpdatePlan` 已經算出這次工作包要記住
  哪些 id（含該忘掉的 `ForgottenUniqueIds`），只能累加的工作包會永遠帶著每一次取消執行留下的圖例。
  因此它允許傳空（忘掉被刪掉的圖例正是用途之一），而 `WithSheet` 與 `WithDraftingView` 一樣要求有 id。

#### 6.2.4 圖紙與視埠的重跑計畫（P4-T04）

`SheetAssemblyPlan` 是 `LegendUpdatePlan` 的對應物：純資料，輸入是排好的 `SheetLayout`、圖框決定、
工作包記得的 `SheetUniqueId` 與 Adapter 讀回的既有圖紙，輸出是圖紙一個步驟＋每個視埠一個步驟，
所以「什麼可以改寫、什麼可以刪」在沒有開 Revit 的情況下就能測（SPEC §12.4）。

- **三種身分各管一件事，不互相代替**。`ReviewPackage.SheetUniqueId` 說「是哪一張」、受管理標記說
  「是不是本工具的」（§6.2.3）、視埠靠「它顯示的那個視圖的 UniqueId」對上 slot。記錄指到的圖紙
  **沒有標記時不改寫**，改建立一張新的並回報需人工處理——記錄可能是舊的（取消的執行），而那個 id 上
  現在坐著的可能是別人的圖面。`SheetSlotRequest.Key` 是 slot 的身分，不往文件裡寫。
- **以標記找到、而記錄指向別處（或空）時，改記這次找到的那一張**（`ForgottenSheetUniqueId`）。
  不改記的話，下一次重跑又會去找第二張。「工作包記得但已不存在」不是警告（使用者刪掉圖紙是正常的，
  重建就好）；「記得但不是本工具的」才有一句需人工處理。
- **不問「使用者有沒有移動過」**。位置在 `SheetLayout.Arrange(manualRegions, mode)` 就已經決定了
  （SPEC §12.3「若人工移動過 Viewport，更新時應保留位置，除非選擇『重新排版』」），所以這裡只比
  「該在哪」與「現在在哪」：保留下來的人工位置自然比成**不變**，不需要再判斷一次。再判斷一次就是
  第二種意見，而兩種意見不一致時使用者的位置會被改掉。
  「哪些是人工位置」由 Adapter 比對視埠上的位置記錄算出後傳進 `Arrange`（§6.2.5），那是整條流程裡
  唯一判斷這件事的地方，所以這裡只需要相信 `manualRegions` 已經是對的。
- **只比中心點，不比框的大小**。視埠的框來自視圖的比例與裁剪，不是這一層設的；工具設的只有中心點
  （`ViewportSlot.CenterXMm`／`CenterYMm`）。比大小會讓每次重跑都在「更新」一個其實沒變的視埠。
  容差用 `SheetRegion.TouchToleranceMm`。
- **只刪自己的視埠**。別人加在同一張圖紙上的視埠完全不動；擋到本次 slot 時以
  `SheetLayoutIssue.ForeignViewportOverlap` 回報，**是警告不是阻擋**：工具不會移動也不會刪除它，
  阻擋等於讓唯一的出路穿過別人的圖面，而且「重新排版」也清不掉（自動排版看不到它）。
  `SheetLayout.Inspect` 只看得到本次自己的 slot，所以這一項只能在這裡算，算完經
  `WithReportedIssues` 併回 `SheetAssemblyPlan.Layout`——預覽與圖紙建立讀同一份問題清單。
- **既有視埠即使沒有標記，只要顯示的是本次要放的視圖就沿用**。Revit 一個視圖只能放在一張圖紙上、
  一張圖紙上一次，所以那就是本次非用不可的視埠，重建不可能。標記只管「可不可以刪」，不管
  「可不可以用」。同理，兩個 slot 指到同一個視圖直接拒絕（`ArgumentException`）而不是排出一個
  做到一半才失敗的計畫。
- **既有圖紙的名稱、圖號、圖框都不改寫**。名稱與圖號只在建立那一刻用（`ReviewOutputNaming.Sheet`／
  `SheetNumber`，各自過 `MakeUnique`——名稱可以重複、圖號 Revit 不接受重複，所以兩個判斷式分開傳）。
  圖框也是建立那一刻的事：換掉使用者可能已經出圖的圖紙的圖框不算「更新受管理內容」，所以設定指定的
  圖框與既有圖紙不同時回報需人工處理，不動手。圖框由專案決定或專案沒有圖框時無從比較，不回報。
  回報的訊息分三種，因為「圖框不同」「沒有圖框」「有好幾個、叫不出是哪一個」是三件不同的事
  （`ExistingSheet.TitleBlockName` 為 null 同時代表後兩種，靠 `TitleBlockCount` 分辨；
  把第三種說成「沒有圖框」，使用者照著去補就變成多一個，見 §6.2.5）。
- **圖紙列的「更新」由視埠步驟推導**。圖紙本身不被改寫，所以 SPEC §12.3 的「更新受管理內容」在圖紙列
  上的意思就是「這張圖紙上有東西要變」。推導出來的「不變」才可信，使用者看到不變就真的什麼都不會動。
  圖紙永遠不會有 `Remove`：工具不刪圖紙（那可能是已經發出去的圖面），`SheetStep` 直接拒收。
- **排版有阻擋問題時整個計畫不出步驟**（`BlockedByLayout`），理由不重複抄一遍——它們連著處理建議留在
  `Layout` 的問題清單裡，那才是使用者能動手的地方。`IsEmpty` 因此排除 `BlockedByLayout`，也排除
  「只有需人工處理項」的情形（P4-T03 A-3 的教訓：沒有步驟不得被讀成專案已經是對的）。
  `SheetTitleBlockChoice.Warnings` 同樣不併進 `ManualActions`：呼叫端一定要兩份一起顯示。
- **`SheetChange` 自己一個 enum**。`LegendChange`／`ColorSchemeChange`／`ApplyChangeKind` 已經是
  「一個計畫一個 change enum＋自己的 `ChangeText`」的慣例；四個相同的字不值得把三個計畫的詞彙綁在一起。

#### 6.2.5 Revit 端的圖紙組裝與視埠位置記錄（P4-T04）

`RevitSheetWriter` 是 Phase 4 第一段真的會動到 Revit 文件的程式；`RevitTitleBlockCatalog` 負責圖框與
量紙張。兩者都只做「讀回實況、把計畫執行出來」，判定與排版仍然全部在 Application 層（AGENT.md §3）。

- **誰是人工位置靠「位置記錄」判斷，不靠啟發式猜**（解掉 §6.3 原本標「待實測」的 `manualRegions`
  問題，2026-10-31 定案）。工具建立或移動視埠時，把 `slot key` 與**中心點 mm** 寫進受管理標記的
  signature 欄（`ViewportPlacementSignature`，格式 `BCRVP/1/<slotKey>/<x>/<y>`，數字用 invariant
  格式，換成逗號小數點的機器也讀得回來）。重跑時比對「上次工具放在哪」與「現在在哪」：對得上＝這是
  工具自己放的，交給自動排版重新安排；對不上＝使用者在 Revit 裡拖過，當人工位置傳進
  `SheetLayout.Arrange`。§6.3 原本擔心的「把每一個既有視埠都當人工位置，自動排版從第二次起就永遠
  不會重排」因此不會發生，而 SPEC §12.3 的「保留人工位置」也不必靠猜。容差用
  `SheetRegion.TouchToleranceMm`（剛好 0.5 mm 不算移動）。
- **沒有位置記錄、或記錄讀不懂的，一律算人工位置**。兩種錯法的代價不對等：把工具自己放的視埠誤當
  人工位置，代價是它不會被自動重排，出路是「重新排版」，而且 Adapter 會明講（note）；把使用者排好的
  視埠誤當工具放的，代價是把人家排好的版面搬走，那是會弄丟工作的那一種。讀不懂也走同一條路——
  前綴或版本不符、欄位數不對、數字是 `NaN`／`Infinity` 都不得被半讀懂成一個座標。
- **`Unchanged` 的視埠刻意不改寫位置記錄**。那個位置可能正是使用者選的、被排版保留下來的；
  改寫記錄就等於把「使用者動過」這件事的唯一證據抹掉，下一次重跑它就會被自動排版搬走。
- **只量紙張，不量標題欄**。圖框裡的標題欄是固定物理寬度（A1 與 A0 上的字一樣大），而
  **Revit API 量不出圖框內哪一塊是標題欄**，只量得到紙張尺寸（`BuiltInParameter.SHEET_WIDTH`／
  `SHEET_HEIGHT`，feet→mm）。所以 `SheetLayoutTemplate.WithMeasuredPaper` 換紙張時把保留區
  **依原本貼齊的邊重新貼齊**、寬度照設定不縮放：跨滿整個方向的繼續跨滿、貼遠端邊的繼續貼遠端邊、
  兩者都不是（紙中央）的留在原位。`WithPaper` 與 `WithReserved` 不分開呼叫——分開會漏掉保留區，
  把內容排到圖框上（§6.2.3 已記下這個陷阱，這裡用一個方法把它關掉）。量不到紙張、紙張小到扣掉留白
  就排不下、或**扣掉重新貼齊後的保留區之後沒有可用版面**（保留區是固定物理寬度，170 mm 的標題欄條帶
  會吃掉整張 150 mm 的紙）時，沿用設定的尺寸並回報需人工處理，不自己改小。
- **slot key 不得含 `/`，而且在 key 被建立的地方就擋掉**。`/` 是位置記錄的欄位分隔字元，含它的 key
  寫不出記錄。這條檢查放在 `SheetSlotRequest` 的建構式：留給 `ViewportPlacementSignature.Format`
  才擋的話，排版、預覽、計畫全都會通過，然後在組裝交易中途拋出，把整組復原，還把 `Format` 給開發者
  看的英文訊息當成失敗原因顯示給使用者。
- **圖例視圖不報「已在其他圖紙」**。Revit 的圖例視圖可以同時放在多張圖紙上，平面與繪圖視圖不行；
  所以 `Inspect` 的 `ViewAlreadyPlaced` 跳過 `ViewType.Legend`。其餘一律問
  `Viewport.CanAddViewToSheet`（Revit 自己的規則才是對的，不自己列舉），並排除「已經在自己這張圖紙上」
  的情形。這兩種問題只有 Revit 知道，算完經 `SheetLayout.WithReportedIssues` 併回計畫，
  預覽與實際建立讀的是同一份問題清單（§6.2.4）。
- **`dryRun` 連那張圖紙都不留**。`Assemble` 自己開一個 `TransactionGroup`，底下兩個 `Transaction`
  （建立／更新圖紙、排列視埠）；`dryRun` 結束時 `group.RollBack()`，專案裡不會留下圖紙、視埠或標記。
  不用 `Assimilate` 之後再刪：刪得乾不乾淨要靠程式記得每一樣東西，而 `RollBack` 是 Revit 自己保證的。
  結果型別因此有 `Preview`，而且 **preview 不把 sheet id 帶出去、也不改寫工作包**——被復原的圖紙
  id 寫進工作包，下一次重跑就會去找一張不存在的圖紙。
- **`Stopped` 與 `RolledBack` 分開**。`RolledBack` 是「做了又復原」（執行中途出例外），`Stopped` 是
  「沒有交出圖紙，而且模型裡沒有留下任何東西」——`BlockedByLayout` 時連第一個 Transaction 都不開，
  找不到也建不出圖紙時雖然已經開過並當場 `RollBack()`，但同樣什麼都沒留下。兩者都誠實，差別在措辭：
  對一次從未動過模型的執行說「已全部復原」，會讓使用者去模型裡找根本不存在的變更。
- **例外訊息不直接當使用者訊息**。`catch` 住的例外文字是給開發者看的英文，寫進 note（「技術細節：…」），
  `RolledBack` 的理由另給一句中文（SPEC §14「UI 顯示使用者可理解的訊息，技術堆疊僅寫入本機日誌」）。
- **`Preview` 的 `SheetCreated` 是 false**。試算沒有做出任何圖紙；「會建立一張」這件事在 `新增` 那個
  步驟列裡，那才是使用者讀試算結果的地方。
- **量紙張、讀回圖紙的註記走 `DocumentationNotes`，不走 `SheetAssemblyResult.Builder`**
  （2026-10-31 補）。順序上沒有別的辦法：紙張要先量出來才排得出版面，版面才建得出
  `SheetAssemblyPlan`，而 `Builder` 是從 plan 種出來的——所以量紙張與讀回圖紙這兩步跑的時候還沒有
  `Builder` 可以講話。`DocumentationNotes` 是一個不依賴 plan 的收集器，呼叫端一路帶著它走過
  `Measure`／`Read`，再交給 `Builder`（建構式的 `carried` 參數），`Builder` 之後繼續往同一個收集器
  裡寫（`Said`）。沒有這條路，「量不到紙張、本次改用設定尺寸」與「有幾個視埠沒有位置記錄」這兩句
  使用者永遠看不到，而沒人被告知的退用等於沒有退用。
- **`signature` 只在「標記確實是自己的」時才算數**。`ManagedElementMark.TryRead` 讀到任何 token 都會
  把 signature 一起填出來，所以 `IsOurs` 回 false 時一律把 signature 清成空字串：別的工作包的視埠
  被複製到這張圖紙上時（Extensible Storage 隨元素複製），它身上那筆格式完全正確的
  `BCRVP/1/plan/…` 不得被讀成本工作包的位置記錄，否則視埠會被搬到為另一張圖紙算出來的位置上。
- **人工位置只從「本次要沿用的那張圖紙」讀**。沒有本工具標記的圖紙不會被改寫（§6.2.4 會改建一張新的），
  所以從它身上讀到的位置與「視圖是否已在別的圖紙上」都是在問一張本次不會動到的圖紙；
  `SheetReadback.ReusableSheet` 把這個判斷收在 Adapter 裡，`Inspect` 與 `Assemble` 都只拿它，
  不讓每個呼叫端各自記得這條規則（忘記是靜默的：`Inspect` 會把「在別人圖紙上」當成「在自己圖紙上」而
  什麼都不報，然後建出一張每個視埠都失敗的圖紙）。
- **人工位置的 key 來自本次的排版，不來自記錄**。記錄裡的 slot key 說的是「上次工具把這個視圖放在哪個
  slot」，那回答的是「有沒有被移動過」；「現在它屬於哪個 slot」只有本次的 `viewsBySlotKey` 知道。
  用記錄當 key 的話，slot 的視圖在兩次執行之間換過時，新 slot 會被釘在一個已經被刪掉的視埠的位置上。
  `Read` 的 `viewsBySlotKey` 因此是**必填**：少了它 `ManualRegions` 會是空的，使用者排好的位置全部
  會被重排，正好是上面說「會弄丟工作」的那一種錯。
- **圖框由專案決定時也要能先量紙張**。`SheetTitleBlockChoice` 在 `ProjectDefault` 下不帶型別名稱，
  實際挑哪一個是 Adapter 的事；但那個答案在**建立圖紙之前**就需要，否則只能照設定的 A1 排版再把內容
  放到一張可能是 A3 或 A0 的紙上，而且 `SheetLayout` 的超出邊界檢查是對著 A1 算的，什麼都不會報。
  所以 `Pick(choice)` 把「要用哪一個」獨立成不動文件、不說話的查詢，`Resolve` 在交易裡用它再啟用並
  回報；呼叫端排版前先 `Measure(template, Pick(choice), notes)`。
- **既有圖紙「沒有圖框」與「有好幾個、叫不出是哪一個」要分開講**。`OnSheet` 在同一張圖紙上有兩個不同
  圖框時刻意不猜，回 null；但把這個情形說成「沒有圖框」，使用者照著去補就變成三個。
  `RevitTitleBlockCatalog.OnSheet` 因此同時回名稱與數量，`ExistingSheet.TitleBlockCount` 帶著它，
  §6.2.4 的比對訊息分三種寫法。
- **單位只在這一層換 mm；中心點一律用 `GetBoxCenter()`**。Revit 圖紙座標是 feet，換算集中在
  `RevitSheetWriter`（AGENT.md §3）。視埠的框用 `GetBoxOutline()` 取大小，但位置比對一律對著
  `GetBoxCenter()`：工具設的就是中心點（`SetBoxCenter`）、計畫也只比中心點（§6.2.4），比對必須
  對著 Revit 回報的同一個數字，否則框的大小一變（視圖比例、裁剪）就會比出一堆假的「更新」。
- **視埠的刪除在刪掉的那一刻再確認一次標記**。`Remove` 步驟是計畫算出來的，但從讀回到執行之間
  使用者可能動過；標記不在了就改回報需人工處理，不刪。只刪自己的視埠這條在 §6.2.4 是計畫層的規則，
  在這裡是執行層的最後一道關。
- **排列視埠的那個交易裡還做兩件事：先調視圖比例、後量回真實尺寸**（2026-11-01 補，見 §6.2.15）。
  順序是必要的——視埠的大小＝視圖範圍 ÷ 視圖比例，所以比例沒定下來就放上去，等於把一個錯大小的框
  放在對的中心點上。`Rescale` → `Viewports` → `Measure`，`Measure` 的結果經
  `SheetAssemblyResult.Builder.Measured` 帶出去。**量回的那份排版同時決定這一趟留不留得下來**
  （2026-11-02 補，見 §6.2.18）：放不下就整批復原，不再「照樣寫進去再回報有問題」。
- **組裝可能跑兩趟**（2026-11-02 補，見 §6.2.17）：use case 在正式組裝前先跑一趟 `dryRun=true` 的
  量測趟，量回的尺寸裝不進欄位時用重排後的版面重建計畫再正式跑一次。`Assemble` 本身不知道這件事，
  跑兩趟由 `FireReviewDocumentModel.AssembleSheet` 編排。

#### 6.2.6 圖例的逐行版面（P4-T05）

- **「保留多少紙」與「要畫什麼幾何」出自同一次計算**（`ReviewLegendModel.Draw` → `LegendDrawing`，
  `SlotRequest` 直接取它的 `WidthMm`／`HeightMm`）。兩邊各算一次的代價不是算錯一點：排版檢查的是
  它自己發明的那個數字，所以圖例溢出視埠時 `SheetLayoutIssue` **什麼都不會報**——那正是這組
  issue 存在的理由。估算本身仍然是估算（文字的真實寬度要等 Revit 排好字形才知道，而版面必須在
  建立任何視圖之前就預覽得出來，SPEC §12.3），這一條消掉的是另一種、可以避免的錯：兩邊互相不一致。
- **一行就是一行印出來的字**。一列的文字自帶換行時逐行拆開，拆法與 `LegendContent.Of` 兩側的
  正規化完全相同（在 `\r`／`\n` 處拆、trim、丟掉空行）。這同時解決兩件事：`LegendContent` 的比對
  單位一致（§6.2.2），以及紙張要按真正會印出幾行來保留——人工覆寫的理由是在多行輸入框打的
  （`FireReviewOverrideDialog`），按一行保留卻印出三行就是前一條說的那種無人回報的溢出。
- **一列的顏色只掛在它的第一行**。色塊屬於那一列（一列一個結果），沿著折行重複畫會讓圖上看起來
  有好幾個結果。整列印不出任何字時仍然產生一行（空字串），色塊才不會被默默丟掉——`LegendContent`
  兩側都會丟掉那個空行、兩側都留著色塊，所以比對仍然相等。
- **色塊是與文字一樣高的色條，不是邊長 `SwatchFactor` × 文字高的正方形**。那個係數是色塊欄
  **保留的寬度**（2.2×），而行高只有 1.6×；畫成正方形會比它所屬的那一行還高，蓋到上下兩列。
- **整份圖例沒有任何顏色時不保留色塊欄**，各行就從 padding 開始，而不是留一條空的欄溝。
- **座標與這一層其他地方同一個慣例**：公釐、以圖例自己的左下角為原點、Y 向上（`SheetRegion`），
  所以 Adapter 只在邊界換成 feet，不必翻轉任何軸。閱讀順序就是 Y 由大到小，正好是 Adapter
  讀回文字時的排序方式。
- **高度公式與排版迴圈必須對得上**：高度是公式算的、各行是迴圈排的，兩邊對「有幾個區塊間距」的
  看法一旦不同，圖例就會一端多出空白、另一端的內容貼著邊，而所有「有沒有超出範圍」的斷言都還是
  會通過。所以測試同時釘住第一行的上緣與最後一行的下緣（`TheHeightIsExactlyTheLinesAndGapsItPlaced`）。
  反向驗證中「最後一個區塊後面也加間距」這個變異**確認不可觀察**（`top` 在最後一行之後沒人再讀），
  刻意不為它硬湊一條測試。

#### 6.2.7 Revit 端的圖例視圖（P4-T05）

`RevitLegendWriter` 把 §6.2.2 的計畫與 §6.2.6 的逐行版面執行到 Revit 文件上。先做它而不先做 use case：
圖紙的圖例 slot 需要**真實的 `ElementId`** 才放得上視埠，而 `RevitSheetWriter.Assemble` 不會自己建立
視圖（找不到就回報「找不到要放上圖紙的視圖」）。

- **`Apply` 不自己開 Transaction**，與 `RevitDraftingViewWriter.Ensure` 一致，和 `Assemble` 相反。
  原因是順序：圖例視圖必須在 `SheetAssemblyPlan` 建起來之前就存在並提交，而 `Assemble` 會開**它自己的**
  `TransactionGroup`。所以 `dryRun` 要由呼叫端用一個外層 `TransactionGroup` 包住整個圖說階段再
  `RollBack`；只復原圖例那一段會讓圖紙預覽變成「找不到要放上圖紙的視圖」，預覽本身就是錯的。
- **`Availability` 問的是「有沒有圖例視圖可以複製」，不是「有沒有圖例視圖」**
  （`CanViewBeDuplicated`），而且 `Apply` 從同一份清單複製。否則唯一的圖例視圖拒絕被複製時，
  使用者會先被告知「有圖例視圖可用」，然後在真的要建立的那一刻失敗——§6.2.2 說過那是警告來不及的地方。
- **複製來的圖例視圖要先清空**。Revit 複製 Legend 視圖會連內容一起複製，而那些元素不帶本工具的標記，
  `Erase` 不會動它們；留著就會把別人的圖例印在本工作包的圖例底下。清空只發生在**這次剛複製出來的**
  視圖上（裡面每一樣東西都是這次複製產生的），既有視圖一律只刪自己標記過的內容（SPEC §10.4）。
- **視圖比例設 1:1，而且設完要讀回來確認**。1:1 時模型 mm ＝ 紙上 mm，`LegendDrawing` 的座標才對得上
  （`Article164DrawingBuilder` 的圖例也是這樣）。視圖樣板可能鎖住比例，那會讓圖例印出來的大小與排版
  保留的空間不一致——正是 §6.2.6 要消掉的那種「無人回報的溢出」。所以 `SetOneToOne` 設定失敗不拋，
  改成讀回 `view.Scale`，不是 1 就回報需人工處理。
- **樣板只在建立那一刻套用**。每次重跑都重套會跟改過樣板的使用者打架，與「既有圖例不改名」同一個理由
  （§6.2.2）。樣板在列出之後、套用之前消失（專案在執行中途被改）時回報需人工處理、不拋，
  與 `RevitTitleBlockCatalog.Resolve` 對圖框的處置一致。
- **一行一個 `TextNote`，左對齊、垂直居中於該行的中線**。一行一個是為了色塊能精確對齊，也讓「讀回來的」
  就是「畫出去的」那一份（§6.2.2 的比對單位）。垂直居中讓文字與色塊齊平，不依賴字型的 ascent／descent
  （`Article164DrawingBuilder` 的圖例表格已經用這個慣例）。**整行沒有字時不建立 `TextNote`（Revit 不收
  空字串），但色塊照畫**——`LegendContent` 兩側都會丟掉那個空行、兩側都留著色塊，所以重跑仍然比得相等。
- **一種顏色一個 `FilledRegionType`，名稱帶 hex**（`防火檢討圖例色塊 #RRGGBB`），每次執行都重設它的
  實心填滿與前景色。這樣**讀回色塊就是讀型別的 `ForegroundPatternColor`**，不必從幾何猜顏色，
  而名稱的承諾（這個型別就是這個顏色）也不會被別人改掉之後一直錯下去。
  文字型別同理（`防火檢討圖例文字`，每次都把 `TEXT_SIZE` 設成 `LegendDrawing.TextHeightMm`）。
- **讀不到顏色的色塊不列進 `LegendContent`，不猜一個顏色補上**。少一個色塊會比出「要更新」然後重畫，
  猜錯則會讓圖例一直停在錯的顏色上並宣稱「不變」。
- **文字型別建不出來時退用專案既有的型別並說明「高度可能與設定不同」**，而不是整份圖例不印字：
  一張沒有圖例的圖紙比字高差一點的圖例更糟。專案連一個文字型別／填滿區域型別都沒有時回報需人工處理。
- **色塊小於 Revit 的最短曲線長度時跳過並回報「請把文字高度加大」**。色塊是與文字一樣高的色條
  （§6.2.6），所以文字高度小到某個程度它就畫不出來；這是使用者改得動的設定，不是程式錯誤。
- **刪除多餘圖例在刪掉的那一刻再確認一次標記**（與 §6.2.5 對視埠的規則相同）。
  已經放在別人圖紙上的多餘圖例在 plan 層就改成回報，不會進到這裡。
- **`Read` 只看 `package.LegendViewUniqueIds`，依記錄順序**；記錄指到的視圖既不是圖例視圖也不是繪圖視圖時
  **跳過**（當成「工作包記得但不存在」），因為那種視圖裝不了圖例，改寫它比在旁邊另建一個更糟。
- **執行後工作包要記住什麼，由 `LegendUpdatePlan.Remember` 決定，不在 Adapter 裡算**。
  哪些 id 留下、順序怎麼排都是對「記錄」的決定（純邏輯、可測）；Adapter 只提供兩個只有它知道的事實：
  哪個視圖最後成了圖例、哪些刪除 Revit 真的做掉了。**順序是規則不是整理**：`Build` 把第一個還存在的
  id 當成要更新的那一個，所以這次印出來的必須排第一，否則下一次會去更新一個多餘的、然後計畫刪掉
  真正在圖紙上的那一個。**Revit 拒絕的刪除（或因標記不在而沒刪的）要留在記錄裡**，否則那個視圖會變成
  孤兒——再也沒有東西知道它曾經是本工具做的。`BlockedByHost`（這次沒建圖例）時記錄照樣要修剪，
  不然使用者刪掉的視圖 id 會被永遠記著。
- **`LegendTemplateChoice.Warnings` 與 `LegendUpdatePlan.ManualActions` 由 `Apply` 一起寫進
  `DocumentationNotes`**，這是唯一出口（§6.2.2 要求兩者一起顯示，而 `BlockedByHost` 的計畫自己不帶
  原因）。呼叫端因此不必記得這條規則，也**不得**再重複回報一次。plan 的 `Summary` 一併寫成註記，
  比照 `SheetAssemblyResult.Builder` 把 plan 的摘要種進結果。

#### 6.2.8 圖說的 use case 與過期防護（P4-T05）

`FireReviewDocumentModel`（外掛專案 `FireReview/`，吃 `Document`、不碰 WPF，ADR-0004）是 §6.2.1～§6.2.7
全部零件的唯一呼叫端：面板項目與 `fire_review_document_*` MCP 工具都呼叫它，所以代理驗到的就是按鈕做的事。

- **過期防護是三態，不是兩態**（SPEC §12.4「過期結果不得標示為正式完成圖說」）。判定抽成
  `Application/Documentation/DocumentationEligibility`（純邏輯、可測，不吃 `Document`）：
  **沒有已完成的檢討紀錄**＝連預覽都不行（沒有東西可印）；**過期**＝可以預覽、不可出圖；
  **現行**＝兩者皆可。預覽不寫任何東西到模型，拒絕它只會讓使用者在重新檢討之前看不到哪幾列掛著
  〔需更新〕。拒絕的理由用 `ReviewSummary.StaleReasons` 的原字，不自己另寫一套說法（同 §6.2.1：
  一張圖紙與那個擋下它的訊息不能對「為什麼過期」給出兩種版本）。
  這條**不是** `DocumentationSettings` 的欄位、也不得變成欄位：「不得」是規則，有開關的規則是偏好。
- **一個外層 `TransactionGroup`「產生防火檢討圖說」包住整個階段**。圖例必須先存在且提交，
  `RevitSheetWriter.Assemble` 才放得上圖紙，而 `Assemble` 會開**它自己的** `TransactionGroup`
  （所以呼叫 `Assemble` 前一定要先關掉圖例那個 `Transaction`）。因此 `dryRun` 由**這個外層 group**
  `RollBack()`：`Assemble(dryRun: true)` 只復原它自己那一組，圖例視圖會留著；反過來若讓圖例自己復原，
  圖紙預覽會變成「找不到要放上圖紙的視圖」，預覽出來的就不是真的那張圖。非 `dryRun` 時
  `Assimilate()`（SPEC §13.2，比照 `FireReviewModel.Save`）。
- **slot key 是持久化的字串**（`Application/Documentation/ReviewSheetSlots`：`plan`、`legend`、
  `diagram`）。每個本工具放的視埠都把 slot 記在位置記錄裡（`ViewportPlacementSignature`），改字串等於
  告訴既有圖紙「你身上那個視埠屬於一個沒人要的 slot」——記錄對不上就被當成人工位置，新 slot 會排到
  它上面。比照 `ManagedOutputKey` 的 token，逐字測試守住。
- **沒有視圖的 slot 不送進排版**。空 slot 會保留紙、計畫一個視埠，然後在組裝交易裡以
  「找不到要放上圖紙的視圖」失敗——讀起來像故障，但它其實只是「沒有」。改成不送這個 slot，
  原因寫進 `DocumentationNotes`。三個 slot 全都沒有視圖時整批復原、不建立一張空圖紙。
- **工作包的回寫在外層 group 內、只在非 `dryRun` 時做**。`LegendApplyResult.RememberedUniqueIds`
  一律回寫（即使這次沒印出圖例），否則使用者刪掉的圖例 id 會被永遠記著；`dryRun` 不回寫
  （比照 `SheetAssemblyResult.Preview` 不帶 sheet id——那些視圖馬上要被復原，id 會指向不存在的東西）。
- **scan 失敗的理由優先於「還沒有檢討紀錄」**。工作包已不在模型中時說「請先執行開始檢討」是把使用者
  送去一個同樣跑不起來的功能，所以 `Produce` 先看 `FireReviewScan.Failure`。
- **圖說與檢討讀的是同一次掃描**（`FireReviewScan`）。另讀一次模型就可能跟使用者眼前的檢討表不一致；
  `FireReviewScan` 為此多帶一個 `PackageStaleness`（`Scan` 本來就算過，只是沒有留下來），
  讓摘要能同時說出紀錄自己的過期理由與工作包的。

#### 6.2.9 面板項目「圖說製作」與結果呈現（P4-T05）

面板項目是 `FireReviewFeature` 的第六個動作 `documentation`（SPEC §12.3、原則 2：只在檢討面板出現，
不往 Ribbon 加按鈕）→ `FireReviewDocumentCommand` → 無模式的 `FireReview/FireReviewDocumentWindow`。

- **視窗照「開始檢討」的 `Post` 模式**：視窗本身不碰模型，掃描、預覽、產生都包成
  `Action<UIApplication>` 交給一個 `ExternalEvent`（原則 3）。那個 context 同時是 WPF 的 UI 執行緒，
  所以狀態字是在**送出工作之前**就設好的，不是等它回來才設——跑的時候視窗根本不會重畫。
- **掃描用 `acceptRuleSetUpdate: false`**。圖說印的是既存的檢討紀錄；要不要把專案改用今天的規則版本，
  是「開始檢討」該問的事（它問的時候會把舊結果與人工覆寫標成需更新），不是按「圖說製作」的副作用。
- **正式產生後把 `result.Package` 寫回 `_scan.Package`**。工作包這時才記得自己的圖紙與圖例 id；
  不寫回去的話，第二次按「產生圖說」用的還是那份「還沒有圖紙」的工作包，於是**再建一張**圖紙，
  正好違反 SPEC §12.4「重跑不新增重複 Sheet」。`dryRun` 不寫回（預覽建的東西馬上被復原）。
- **三態直接畫成按鈕狀態**：`DocumentationEligibility.CanPreview` → 「預覽」，`CanIssue` →
  「產生圖說」。灰掉只是方便，規則仍在 use case 裡（`Produce` 會再問一次），UI 不做判定（AGENT §3）。
- **結果呈現抽成 `Application/Documentation/DocumentationReport`**，面板與 `fire_review_document_*`
  共用同一份用字（原則 1），而且放在測得到的層：
  - 一行標題（`Headline`）＋六塊（模型變更／檢討摘要／圖紙排版／註記／需人工處理／逐項結果），
    空的塊不顯示。
  - **被擋下的理由優先於圖紙摘要**。use case 的 catch 路徑會同時留下 `Sheet` 與 `Blocked`
    （`Assemble` 回來之後、回寫工作包時才丟例外，整批復原），這時印「建立圖紙與視埠 3 項」
    等於告訴使用者有一張已經不存在的圖紙。
  - **一句話只出現一次，但只有一個階段知道的話一定出現**。`SheetAssemblyResult.Builder` 在建構時
    *複製* 傳進去的 `DocumentationNotes`，所以：組裝前說的話在結果與 notes **兩邊都有**（要去重）、
    組裝之後說的話**只在 notes**（要合併進來）、整批被擋在組裝之前時**只有 notes**（唯一出口）。
    這三種情形各有測試，反向驗證過。
  - **排版問題自成一塊，並從「註記」裡排除**。計畫的 `Layout.Issues` 本來就被灌進
    `SheetAssemblyResult.Notes`，不排除就會同一句出現兩次；必須處理的重疊也該在使用者找得到的標題下。
- **選套件的流程抽成 `FireReview/ReviewPackagePicker.Choose`**（原則 4，DESIGN §4.1）。問句、按鈕字、
  「沒有套件時該先做什麼」由呼叫端傳（驗證清單 C-12），行為則統一：Area Plan 已被刪除的套件排除並
  說明、只有一個就不問、完全沒有就給一句指向前一步的訊息。編輯器與檢討兩個既有呼叫端一併改用它，
  編輯器的標籤因此也會退用來源樓層平面名稱（原本只會退成 GUID）。
- **欄位 UI 後來補上**（2026-11-01，見 §6.2.13；紙張寬高是同日補的第九、第十個，§6.2.16）：
  十個 `DocumentationSettings` 欄位做在共用的
  `DocumentationSettingsEditor`（「圖說設定」`Expander`，預設收合），按鈕按下時才讀；視窗本身不保存
  任何設定。另有「重新排版」勾選框（`SheetLayoutMode`），視埠位置由「排版預覽」按鈕負責（§6.2.11）。

#### 6.2.10 圖說的 MCP 工具（P4-T05）

原則 1：沒有 MCP 工具的檢討工具不算完成。三個工具都在既有模組
`src/BuildingRegulationReview/Mcp/FireReview/FireReviewMcpTools.cs` 裡（`RevitMcpHost` 已註冊該模組，
不必改 Host），JSON 轉換在同資料夾的 `FireReviewDocumentJson.cs`。**沒有任何流程被重寫**：面板按下去
呼叫的 `FireReviewDocumentModel.Read`／`TryProduce` 與 `DocumentationReport.Of` 就是工具呼叫的那一段。

| 工具 | 包的是 | 會不會動模型 |
| --- | --- | --- |
| `fire_review_document_check` | `TryScan` → `FireReviewDocumentModel.Read` | 只有掃描會把「需更新」寫回套件（標 U，與 `fire_review_check` 相同），不建視圖也不建圖紙 |
| `fire_review_document_run` | `FireReviewDocumentModel.TryProduce` | `dryRun=false` 時建立／更新圖例視圖與圖紙（標 W） |
| `fire_review_document_get_output` | `RevitSheetWriter.Read`＋`RevitLegendWriter.Read` | 不會（標 R，不開交易、不重算） |

- **`dryRun` 預設 true**（`fire_review_run`、`fire_review_set_parameters` 預設 false）。這個工具建立的
  是圖例視圖與圖紙這類使用者會在專案瀏覽器裡看到的東西，所以要寫進模型必須明確傳 `dryRun=false`；
  回傳一律回報 `dryRun` 的實際值。
- **不用基底的 `WithDryRun`**。`Produce` 自己有外層 `TransactionGroup` 並由它復原（§6.2.8：圖例必須先
  commit 才放得上圖紙，`Assemble` 又自己開一組），外面再包一層只是多一個 group。
- **`document_run` 的 annotation 是 `Updates`（`destructiveHint: false`）而不是 `Overwrites`**，雖然
  MCP 文件的工具表把它歸在 W。`Overwrites` 的定義是「可能蓋掉使用者自己填的東西」，而這個工具只動帶本
  工具受管理標記的圖紙與視埠（沒有標記的圖紙一律另建一張、別人的視埠完全不動，§6.2.5），重跑也不會多做
  一件事——正好是 `Updates` 的定義。`fire_review_run` 同樣是 W 而 `destructive: false`，慣例一致。
- **第三個工具讀的是「現在模型裡有什麼」**，不是重跑一次。它同時回報「工作包記住哪些 UniqueId」與
  「實際找到什麼」，`missingLegendUniqueIds` 是記住了但已被刪除的——這正是「重跑是更新同一張圖紙
  還是另建一張」唯一可以被核對的地方（SPEC §12.4）。`RevitSheetWriter.Read` 的 `viewsBySlotKey` 傳空
  字典：那個參數只用來判斷「哪些視埠被使用者手動移動過」，而那要有本次的排版才知道，這裡刻意不算。
- **回傳的用字一律來自 `DocumentationReport`**（§6.2.9）。`FireReviewDocumentJson` 只負責加上視窗用不到
  的機器可讀部分（UniqueId、ElementId、毫米、筆數）；在這一層另寫一句「圖例沒有印出來」就等於同一個
  問題有兩個答案。每一塊的行數以 `lineLimit` 截斷（預設 20），`lineCount` 與 `truncated` 永遠說出全部
  有幾行（B-04）。
- **組裝有失敗項時回 `McpToolResult.Failure`**：模型可能已經留下一半的結果（use case 只在例外時整批
  復原），不能讓代理讀成做完了。`dryRun` 不看 `IsComplete`——試跑按定義永遠不完整。

#### 6.2.11 排版預覽（P4-T05）

SPEC §12.3「建立前顯示視埠位置預覽與碰撞檢查」。視窗是共用的
`src/BuildingRegulationReview/Documentation/SheetLayoutPreviewWindow.cs`（DESIGN §4.1；第 164 條圖說
一併改用它，原本的 `Article164LayoutPreviewWindow` 已刪除）。

| 層 | 做什麼 |
| --- | --- |
| `SheetLayout`（Application） | 位置、碰撞、「重新排版」。新增 `Regions`（每個視埠在哪裡，形狀就是 `Arrange` 吃的人工位置）與 `Rearranged()`（丟掉人工位置重排，保留 adapter 回報的問題）、`ReportedIssues` |
| `SheetLayoutPreviewWindow`（外掛） | 只畫與拖曳：紙張、保留區、每個視埠的色塊與公釐尺寸、隨拖曳更新的問題清單、「重新排版」、`Placements` |
| `FireReviewDocumentModel.Produce` | 新參數 `placements`：有給就當成全部的人工位置（`mode` 不再決定什麼，預覽本來就是在那個 mode 下算出來的） |
| 面板「排版預覽」按鈕 | 在同一個 request（API context＝WPF UI thread）裡：`dryRun` 試算 → 開預覽 → 按確定才用 `placements` 真的跑 |
| `fire_review_document_run` 的 `placements` | 代理版的同一件事：`slotKey` ＋中心點公釐，先內部試算拿到排版再 `WithSlotMovedTo` 套上去（原則 1） |

**幾個刻意的決定**

- **視窗不自己算位置、不自己判斷重疊**。一次拖曳就是一次 `SheetLayout.WithSlotMovedTo`，畫面上的每個
  數字、每一條問題、「重新排版」都是重新問 `SheetLayout`。否則預覽會跟真的做出來的圖紙各說一套
  （DESIGN §4.1 的要求）。
- **回傳整塊 `Regions` 而不是中心點**。使用者可能在視窗裡按過「重新排版」，那時視埠大小會跟試算那次
  不同（`Stack` 會重新分配高度）；只送中心點，真的跑的時候會用另一組大小算，畫面上確認的排版就不是
  做出來的那一張。MCP 的 `placements` 收中心點是因為代理沒有「看過的那一張」，中心點要套在本次算出來
  的大小上才對。
- **有擋下的問題時「確定」停用**，理由寫在按鈕的提示與清單上。這不是多一道防線：`SheetAssemblyPlan`
  對 `CanBePlaced` 為 false 的排版本來就一個視埠都不放（`blockedByLayout`），讓人按下去只會換一個比較
  晚、比較難懂的失敗。
- **預覽到真的跑之間不經過第二次讀模型**。試算、拖曳、真的跑都在同一個 request 裡（Revit 的 API
  context 就是 WPF UI thread），所以沒有「確認的是舊模型、做出來的是新模型」這個空窗。
- **`placements` 讓 `mode` 失效是故意的**。預覽是在使用者勾的「重新排版」狀態下算出來的，視窗裡的
  「重新排版」按鈕也已經給過一次機會；真的跑的時候再套一次 mode 會把剛剛確認的位置丟掉。
- **第 164 條那邊沒有留白也沒有保留區**（`marginMm: 0`）。`GetTitleBlockBounds` 量到的是圖框族群的整體
  範圍，API 沒有說哪一條是圖框文字區；猜一條出來會對著不存在的圖框報警，所以那個工具維持原本「整張紙
  都能放」。兩個色塊以人工位置傳進 `Arrange`，預覽一打開就是它原本的左右配置。

#### 6.2.12 圖例的行寬與理由長度（P4-T05）

§6.3 從 P4-T04 拖到現在的「摘要列理由長度上限」。**答案是斷行，不是截斷**。

改以前：`ReviewLegendModel.Draw` 的寬度就是最長那一行的寬度，所以第 79 條之 4 外牆那幾句數百字的
`說明` 一來，圖例會要一個比 A1 還寬的視埠——一句話決定整張圖紙的版面。

| 層 | 做什麼 |
| --- | --- |
| `LegendTextMetrics`（Application，新檔） | 一行有多寬（em）、超過寬度怎麼斷（`Wrap`）、要截斷時截在哪（`Cap`）。`EmWidth` 從 `ReviewLegendModel` 搬過來，全域只有這一份 |
| `ReviewLegendModel.Draw(textHeightMm, maxWidthMm, maxRowLines)` | 斷行後才量寬度，所以 `WidthMm ≤ maxWidthMm`；另有吃 `DocumentationSettings` 的多載，`SlotRequest` 同樣 |
| `SheetLayoutTemplate.SideColumnWidthMm`（新） | 圖例實際會拿到的欄寬。`SheetLayout.Arrange` 改用它來切欄，兩邊只有一個定義（原則 4） |
| `DocumentationSettings` | `LegendMaxWidthMm`（`double?`，null＝由樣板的側欄寬度決定）、`MaxRowLines`（0＝不限行數）、唯讀的 `LegendWidthLimitMm` |
| `LegendUpdatePlan.Build` 的新參數 `drawing` | 比對「既有圖例說的」要跟**畫出去的那幾行**比，不能跟未斷行的列比 |

**幾個刻意的決定**

- **預設不截斷（`MaxRowLines = 0`）**。`ReviewSummaryRow` 存在的理由就是「多年後重看圖說的人只有紙上
  那些字」（SPEC §12.1）；把解釋未符合的那句話剪掉，剪掉的正好是圖說唯一要回答的東西。所以預設一個字
  都不少，圖例改成變高而不是變寬；真的高到放不進視埠時由 `SheetLayoutIssue` 報出來（本來就會報）。
  `MaxRowLines` 留給「寧願要一張短圖紙」的使用者，截掉時行尾寫
  `…（詳見檢討表）`——說出剩下的在哪，而不是讓字自己斷掉。
- **續行不縮排**。這不是美觀取捨：`LegendContent.Of` 會把讀回來的每一行左右都 trim，縮排會變成「畫出去
  有、讀回來沒有」，於是每次重跑都改寫一個其實已經對的圖例。
- **斷行屬於內容，不屬於畫圖**。Adapter 畫的是 `LegendDrawing.Lines`、讀回來的也是那幾行，所以
  `LegendUpdatePlan.Build` 必須拿 `drawing.Content` 去比（新參數 `drawing`）。拿 `LegendContent.From(模型)`
  去比就會「永遠不 Unchanged」。
- **寬度上限預設來自樣板的側欄寬度**，不是寫死一個數字：換成 A3 的人不必再調一次。但那是**設定裡的
  紙張**，不是量到的紙張——圖例在量圖框之前就要畫好（`Produce` 的順序），所以實際圖框是別的尺寸時，
  圖例會照設定的寬度畫，放不進去再由排版報出來。
- **寬度小到放不下字時，守住 `LegendTextMetrics.MinLineEms`（4 em）**。寧可圖例比要求的寬、由視埠報
  問題，也不要一行一個字、圖例高到離譜。
- **區塊標題與「本工作包沒有…」的空區塊提示會斷行但不會被截斷**。那是區塊的名字，說不出自己是什麼的
  區塊會被讀成沒人看過（SPEC §18 第 5 點）。
- **色塊留在該列的第一行**。一列就是一個結果，往下每一行都畫一塊會讓人以為有好幾個結果。
- **半形連續字串的斷點會往回退**到空白或 `-_/\,;:.)]}=` 之後，整段都退不到就硬切；全形照字斷，中文本來
  就是這樣排的。

#### 6.2.13 圖說設定的欄位 UI 與 MCP 參數（P4-T05）

§6.3 的「欄位 UI 尚未做」。在這之前，面板視窗與三個 MCP 工具一律用 `DocumentationSettings.Default`：
`DocumentationSettings` 的八個欄位全都只有程式改得動，使用者唯一真的設定得到的是「重新排版」勾選框。

| 層 | 做什麼 |
| --- | --- |
| `DocumentationChoices`（Application，新檔） | 下拉清單的內容：專案裡的圖框類型、可套用到圖例的視圖樣板、`LegendHostAvailability`。`LegendHost` 與 `ForHost` 問 `LegendTemplateChoice.Decide`，不自己判斷主視圖種類（原則 4） |
| `FireReviewDocumentModel.ReadChoices(document)`（外掛） | 唯一的讀取點：`RevitTitleBlockCatalog.Options()` ＋ `RevitLegendWriter.Templates()`／`Availability()`，面板與 MCP 共用 |
| `DocumentationSettingsEditor`（外掛，新檔，`Documentation/`） | 共用的「圖說設定」`Expander`（預設收合）：八個欄位、範圍檢查、`TryBuild`／`BuildOrDefault`、`ShowChoices`、`SetFieldsEnabled` |
| `FireReviewDocumentWindow` | 多一列 `_settings`；按鈕按下時才讀欄位（`TryReadSettings`），掃描時順便填下拉清單 |
| `AddDocumentSettingsSchema`／`DocumentSettings`（`FireReviewMcpTools`） | 八個 MCP 參數的 schema 與組裝，`_check` 與 `_run` 共用一份 |
| `FireReviewDocumentJson.Settings`／`Choices` | 回傳本次用的設定（含 `legendWidthLimitMm`）與可選的名稱清單 |

**八個欄位**（範圍即 `DocumentationSettings` 宣告的常數，不另寫一份）

| 欄位 | MCP 參數 | 範圍／預設 |
| --- | --- | --- |
| 文字高度 | `textHeightMm` | `MinTextHeightMm`～`MaxTextHeightMm`（0.5～20），預設 2.5 |
| 面積小數位 | `areaDecimals` | 0～`ReviewValueText.MaxFixedDecimals`，預設 2 |
| 圖號前綴 | `sheetNumberPrefix` | 不可空白，預設 `FR` |
| 圖例寬度上限 | `legendMaxWidthMm` | `MinLegendWidthMm`～`MaxLegendWidthMm`（40～2000）或留空／null＝依圖框樣板側欄 |
| 每列最多行數 | `maxRowLines` | 0（不限）～`MaxRowLineLimit`（20），預設 0 |
| 圖框 | `titleBlockTypeName` | 下拉／null＝由專案決定 |
| 圖例樣板 | `legendTemplateName` | 下拉／null＝不套用 |
| 區劃單線圖 | `includeSingleLineDiagram` | 勾選框，預設 true |

**幾個刻意的決定**

- **候選清單只有一個讀取點**。`ReadChoices` 在 use case 那一層，面板（經 `Post`，Revit API context）與
  `fire_review_document_check` 都呼叫它；兩個 Adapter 各自管好「圖框名稱怎麼拼」（`家族名 : 類型名`）與
  「哪些樣板套得到圖例」，面板不自己列舉（原則 4）。
- **`ForHost` 只給本專案主視圖種類的樣板**。圖例樣板套不到繪圖視圖，下拉裡放它等於先給一個警告；但
  `LegendTemplates` 仍保留兩種，因為「你指定的是另一種視圖的樣板」那句警告是 `LegendTemplateChoice`
  要寫的，而它需要完整清單才寫得出來。
- **`LegendHost` 問 `LegendTemplateChoice.Decide`**，不從 `LegendHostAvailability` 自己推。下拉過濾用的
  主視圖種類必須跟真的會用的那個一致，否則清單會提供一個跑起來被退掉的選項。
- **範圍常數改成 `public`**（`MinTextHeightMm`、`MaxTextHeightMm`、`MaxLegendWidthMm`、`MaxRowLineLimit`）。
  面板與 MCP schema 都要把範圍講給使用者聽，寫死第二份數字就會出現「標籤說可以、建構式說不行」。
  `DocumentationSettingsTests.TheRangesItDeclaresAreTheRangesItAccepts` 就是防這件事。
- **面板先驗再組，MCP 也先驗再組**。數字範圍由 `DocumentationSettingsEditor.Number`／`Integer` 與
  `McpToolArguments.OptionalNumber`／`OptionalInt` 擋下（都用中文講範圍）；`try/catch` 只是接住這兩層
  不知道的規則（空白圖號前綴），而且例外原文一律接在一句中文後面，不直接當訊息。
- **「讀取檢討結果」不做欄位驗證**（`Apply(scan)` 走 `BuildOrDefault`）。設定在這一步只影響摘要的面積
  小數位；打錯一個字就讓「重新檢查」變成驗證錯誤，會讓使用者看不到自己的檢討結果。按下預覽／排版
  預覽／產生圖說時才 `TryReadSettings`，訊息寫在狀態列並把 `Expander` 展開。
- **`placements` 的試跑用同一組設定**。文字高度與圖例寬度會改變視埠大小，用預設值試跑等於叫代理對著
  另一張圖紙決定位置。
- **`_check` 回傳 `choices`**。代理不可能憑空猜出圖框名稱；面板有兩個下拉，代理就要有同樣的兩份清單
  （原則 1）。`settings.legendWidthLimitMm` 同理：沒傳寬度時，那是圖例實際被排到多寬的唯一答案。
- **`Expander` 預設收合**。八個欄位攤開會把判定行與報告擠出視窗；預設值對多數圖紙就是答案。

#### 6.2.14 Code review 後的修正（P4-T05，2026-11-01）

§6.2.8～§6.2.13 六段一起做了 subagent code review（AGENT.md 原則 5）。下面只記**改變了行為或決定**的項目；
純文件與命名的修正不在此列。MCP 實機驗證在這一輪**未執行**（Revit 未開啟），仍掛在 V-38～V-45。

| 嚴重度 | 問題 | 修正 |
| --- | --- | --- |
| Major | `ReviewLegendModel.Draw` 的 `maxEms` 沒夾下限，算出 ≤ 0 時被 `LegendTextMetrics.Limit` 解釋成「不限寬」，**斷行整個失效**，圖例又變回一句理由決定整張紙的寬度（實測寬 6,863 mm）。觸發條件在允許範圍內：`legendMaxWidthMm ≦ 2.4×textHeight + 色塊欄`，有色塊時色塊欄＝`3.4×textHeight`，所以 40 mm 搭配 ≥ 6.9 mm 的文字高度一律踩到 | `maxEms` 夾 `LegendTextMetrics.MinLineEms`（null 仍是 0＝不限）。**下限必須夾在這裡**，因為 `Limit` 把「一點都不剩」讀成「沒有上限」，剛好與寬度上限的目的相反。守門測試 `AWidthLimitTooNarrowToLeaveAnyRoomStillWrapsRatherThanGivingUpOnTheLimit`（3 例，已驗證未修正時會失敗） |
| Major | `FireReviewDocumentWindow` 三條 `Post` lambda 都是「`SetBusy(true)` → 做事 → `SetBusy(false)`」，中間沒有 `try/finally`。lambda 丟例外會被 `FireReviewDocumentCommand` 的 catch 吃掉（只跳一個 TaskDialog），`_busy` 永遠留 true，四個按鈕與八個欄位全部灰掉，只能關掉視窗重開。風險集中在沒有 Try 包裝的 `ReadChoices` 與 `preview.ShowDialog()` | 三條 lambda 包 `try/finally`，`finally` 呼叫新增的 `ReleaseBusy()`：只在還是忙碌時解除，狀態列寫「這次的操作沒有完成。」，理由留給命令自己的對話框說（不猜、不與它矛盾） |
| Minor | 排版預覽的 modal `ShowDialog` 設 `Owner = this`（工具視窗），**Revit 主視窗沒有被 modal 停用**；§6.2.11 說的「沒有『確認的是舊模型、做出來的是新模型』這個空窗」因此靠「external event 期間 Revit 不收輸入」這個假設，而不是程式擋住 | 改成 `new WindowInteropHelper(preview).Owner = application.MainWindowHandle`，與 `ReviewPackagePicker`、各命令一致。**V-43 要實機確認**對話框期間 Revit 主視窗真的不能點 |
| Minor | `fire_review_document_run` 在 `dryRun` 時照樣回傳 `produced.legend.viewUniqueId`／`viewElementId`／`rememberedUniqueIds`，但圖例是先 commit、最後才由外層 group 整批復原的，那些 id 指向已不存在的元素（圖紙那邊因為 `SheetAssemblyResult.SheetUniqueId` 在 preview 本來就是 null 而沒這問題） | `FireReviewDocumentJson.Produced` 在 `IsPreview` 時三個欄位分別回 null／null／空陣列（`hasView`、`created`、`failure` 保留）。規則記在 JSON 這一層，因為圖例的 writer 不知道自己在不在試跑裡 |
| Minor | `placements` 的 `centerXMm`／`centerYMm` 在 required 裡卻用 `JsonSchema.NullableNumber`（schema 說可以傳 null，實際傳 null 會被擋）；而且只給下限，傳負值時使用者看到的訊息是「必須介於 0 與 1.79769313486232E+308 之間」 | 改用 `JsonSchema.Number`；範圍上限用**那張紙本身**的寬／高（`layout.Template.PaperWidthMm`／`PaperHeightMm`），所以訊息講得出具體數字。紙張尺寸由圖框樣板決定、只有算過才知道，因此不寫進 schema 而寫在說明裡 |
| Minor | `DocumentationSettingsEditor` 建構式呼叫 `ShowChoices(DocumentationChoices.Empty)`，於是第一次掃描完成前提示列就寫「這個專案沒有可用的圖例視圖或繪圖視圖類型」——對專案的不實陳述 | 新增私有 `FillChoices`（只填下拉、不寫提示），建構式改用它。`Empty` 的意思是「還沒讀過這個專案」，不是「這個專案什麼都沒有」 |
| Minor | `DocumentationSettingsEditor.TryBuild` 固定 `layout: null`，任何呼叫端 `Show` 了非 A1 紙張的設定，按一次按鈕就被默默換回 `SheetLayoutTemplate.Default`；圖例寬度上限的預設又是從 `Layout.SideColumnWidthMm` 推出來的 | 新增 `_layout` 記住 `Show` 進來的紙張並由 `TryBuild` 帶回去。紙張仍然沒有欄位可改（§6.3） |
| Minor | `FireReviewDocumentCommand` 的 static 單例視窗只檢查「存在就 `Activate`」，使用者切到另一個專案再按「圖說製作」會被帶回綁在上一個專案 package 的視窗 | 記住開窗時的 `Document`（`_documentOfWindow`，含 `IsValidObject`），不同專案就 `Close()` 再重新選套件開一個 |
| Minor | 六支刷子從 `FireReviewWindow` 逐字複製到 4 個檔案（原則 4 要擋的「複製一份改名」），而且 `#F7F7F7`／`#1F4E79`／`#666666` 與 DESIGN §2.6 規定的 `#F5F6F7`／`#246BCE`／`#62666A` 不一致 | 抽成 `ReviewBrushes`（DESIGN §4.1 已登記）並 `Freeze()`；§2.6 規定的那三個色對齊面板，§2.6 沒規定的三個狀態色沿用原值。`SheetLayoutPreviewWindow` 的 `BlockingBrush`／`WarningBrush` 改指 `Fail`／`Pending`，紙張自己的灰留在原地 |
| Nit | `LegendTextMetrics.Wrap` 斷點後只跳過 `' '`，而 `'\t'` 也是斷點，所以續行可能以 tab 開頭；`LegendContent.Of` 讀回來左右都 trim ⇒ 畫出去的與讀回來的分岔 ⇒ **每次重跑都改寫一個其實已經對的圖例** | 改成 `char.IsWhiteSpace`。守門測試 `NoContinuationLineStartsWithWhitespaceOfAnyKind`（已驗證未修正時會失敗；觸發要「半形不斷行長串剛好填滿一行＋下一字是 tab＋該段結尾落在全形字」） |
| Nit | 其他 | `MinAreaDecimals` 命名並納入範圍守門測試；`SheetLayout.Regions` 改成建一次就留著（拖曳時每次 `MouseMove` 都讀）；`DocumentationChoices.LegendHost`／`ForHost` 改在建構式算一次；`Article164DrawingCommand.SlotSizeFeet` 補 slot null 的守門；`RevitLegendWriter` 的 doc comment 歸位（`IsViewNameTaken` 身上有兩組、`Read` 一組都沒有）；`SheetLayoutTemplate.SideColumnWidthMm` 的註解把「最寬的情形」改正為「最窄的配額」；`lineLimit = 0` 的語意寫進 schema 說明 |

**reviewer 提出但未採用的一項**：`FireReviewDocumentModel.Produce` 單一方法 180 行，建議把圖例階段與圖紙階段
各抽一個私有方法。純可讀性、不改行為，而這段還沒做過任何實機驗證——先留著，等 V-38～V-43 驗過再動。
**已於 C-26 一併處理**（2026-11-01，見 §6.2.15 末段）。

#### 6.2.15 視圖比例與量回版面（C-26，2026-11-01）

V-38 實機驗證發現：排版說「沒有重疊或超出邊界的問題」，模型裡三個視埠卻互相覆蓋，單線圖還跑到紙外
（`layout.slots` 404 × 574 mm vs. 模型實際 642 × 434 mm；單線圖 248 × 81 mm vs. 4551 × 3463 mm，
left −1728）。三組**中心點分毫不差**，所以寫入端沒有 bug，壞的是排版的前提。

- **視埠的大小不是能設的東西**。`Viewport.Create(..., center)`／`SetBoxCenter(center)` 只設中心點；
  大小＝視圖範圍 ÷ **視圖比例**。所以「保留一塊紙、把視埠放在它的中心」決定了位置，對大小**一句話
  都沒說**——這就是排版明明算過重疊卻什麼都不報的原因：它檢查的是自己保留的那塊紙，不是模型裡那個框。
- **修法是兩件事，缺一不可**：(1) 把視圖的比例調到內容塞得進那塊紙（`ViewScaleFit`）；
  (2) 視埠建好後**量回真實尺寸**，用那組數字重算重疊與超出邊界（`SheetLayout.WithMeasuredRegions`）。
  只做 (1) 不夠：視圖的印出範圍含不隨模型縮放的註解，而圖例根本不調比例；只做 (2) 不夠：誠實回報
  一張爛圖紙仍然是一張爛圖紙。
- **比例的選擇在 Application 層，不在 Adapter**（`ViewScaleFit.Of`）。Adapter 只量兩個尺寸
  （視圖在**目前**比例下印在紙上的大小，`View.Outline`，紙面座標、feet→mm），Application 換算回
  1:1 內容尺寸再選級距，所以**答案與「問的時候視圖剛好在哪個比例」無關**，整段邏輯不開 Revit 就測得到。
- **往粗的方向進位，而且只落在標準級距上**（`ViewScaleFit.Ladder`，1 到 10000）。Revit 其實接受任意
  正整數，但 1:187 不是拿比例尺量得出來的圖。取「第一個 ≥ `exact` 的級距」有兩個好處：選到的一定塞得下，
  而且答案是「1:1 內容尺寸」與「slot」的函數——兩者都不因改比例而變，所以**重跑選同一級距、不會在兩個
  級距之間震盪**（AGENT.md §3「重跑時覆蓋不累積」）。
- **圖例絕對不調比例**。圖例刻意 1:1（§6.2.7，一毫米 `LegendDrawing` 等於一毫米紙張），改比例會縮小
  幾何卻**不縮小文字**。圖例印太大是 §6.2.6／§6.2.12 的內容問題，這裡只靠量回尺寸誠實回報。
  `RevitSheetWriter.IsFitted` 因此只收 `ReviewPlan` 與 `SingleLineDiagram`。
- **`不變` 的視埠也要調比例**。視埠在該在的位置，跟它顯示的東西塞不塞得下是兩件事。
- **人工位置不必寫例外**。使用者排過的 slot，它的區域就是從人家自己的視埠量回來的真實區域，所以
  `Of` 算出來通常就是現在的比例、`IsChange == false` ——天然不會去動人家排好的視埠。
- **寫完比例要讀回來確認**（與 §6.2.7 對圖例 1:1 的規則相同）。視圖樣板鎖住比例時，指派是**靜默
  無效**而不是拋例外；讀回不符就改報需人工處理（`ViewScaleFit.LockedFor`），別把「我改好了」說成事實。
- **改完比例、量尺寸之前要 `Regenerate()`**（交易內合法）。沒有它，Revit 回報的視埠外框還是改比例前的。
- **使用者看得到的三段文字放在 Application 層**（`NoteFor`／`LockedFor`／`TooLargeFor`），因為它們
  要能被測試逐字驗證。`NoteFor` 一定要講出**取捨**：比例是**視圖本身**的屬性，別的圖紙用到同一個
  視圖也會跟著改變——這是工具替使用者做的一個有外溢效果的決定，不能默默做掉。
- **連最粗的級距也塞不下時不四捨五入掉**（`Fits == false` → `TooLargeFor`）。那時問題在內容與紙張，
  出路是換大紙、縮裁剪範圍或不要把這個視圖放上圖說，不是搬動一個框。
- **`dryRun` 也走同一條路**。視埠在 `group.RollBack()` 之前是真的存在的，所以排版預覽量得到真實尺寸，
  看到的就是會做出來的那張圖紙（V-43 的意義在此）。
- **量回的版面不得回頭中止組裝**。`SheetAssemblyPlan.BlockedByLayout` 是**組裝前**的判斷；已經建好的
  圖紙要誠實回報，不因為一個只有建好才驗得出的檢查而整批復原。`SheetAssemblyResult.MeasuredLayout`
  因此只在 `Complete`／`Preview` 有值，`Stopped`／`RolledBack`／`Nothing` 一律 null（什麼都沒建，量不到）。
- **量回的 issues 刻意不塞進 `Notes`**。`Builder` 的建構式已經把計畫的 issues 放進去了，再加一次會
  讓同一個重疊用兩組數字印兩遍。要顯示就讀 `MeasuredLayout`。
- **`Produce` 回報的 `Layout` 改成量回的那一份**（`sheet.MeasuredLayout ?? sheetPlan.Layout`），
  所以面板與 MCP 的 `produced.layout` 自動變誠實，JSON 結構不用改；只**新增**一個
  `layout.isMeasured`，讓代理分得出這組數字是量回來的還是保留值。
- **順手**把 §6.2.14 末尾那項「未採用」做掉：`Produce` 拆成 `ApplyLegend`（圖例階段的交易）與
  `AssembleSheet`（圖紙階段：排版、計畫、組裝、工作包紀錄），交易群組的編排留在 `Produce`。
  `AssembleSheet` 的圖例產出**從 `result` 上讀**而不是再拆成參數（否則是 11 個參數，比原本更難讀）；
  唯一不能從 `result` 讀的是工作包，因為這個方法自己會在最後換掉它。

#### 6.2.16 使用者自己填的紙張尺寸（C-27，2026-11-01）

同一輪 V-38 實機驗證發現的第二個問題：圖框量不出紙張尺寸時，`RevitTitleBlockCatalog.Unmeasured`
退回圖說設定的紙張（樣板預設的 A1，841 × 594）並建議「請在圖說設定中改成正確的紙張尺寸」，
**但那個動作做不到**——「圖說設定」的欄位裡沒有紙張，MCP 也沒有紙張參數。
**本專案 A0、A3 兩個圖框都讀不出 `SHEET_WIDTH`／`SHEET_HEIGHT`，所以這條 fallback 是常態路徑，不是例外。**

- **修法是補欄位與參數，不是改掉那句建議**。退回設定的紙張並說出退回到幾乘幾，是對的行為；
  錯的是使用者被指向一個不存在的欄位。所以 `Unmeasured` 的文字與邏輯一個字都沒改。
- **圖框量得出來時仍然以圖框為準**。欄位是 fallback 的值，不是覆寫：量測是關於這個專案的事實，
  欄位是使用者的猜測，事實優先（`RevitTitleBlockCatalog.Measure` 的順序沒變）。
  兩個欄位的 ToolTip 與兩個 MCP 參數的說明都明講這個先後順序。
- **換紙張一定走 `SheetLayoutTemplate.WithChosenPaper`，不可以自己 new 一個樣板**，
  也不可以只呼叫 `WithPaper`：`WithPaper` 會把圖框保留區丟掉，內容就排到標題欄上
  （§6.2.3、§6.2.5）。`WithChosenPaper` ＝ 範圍檢查 ＋ `WithMeasuredPaper`，保留區跟著重新貼齊邊界。
- **「量到的」與「填進去的」是兩種不同的數字，所以是兩個方法**。量測是事實，照收；
  填進去的是欄位，5 mm 的紙是打錯字而不是一種排版。範圍（`MinPaperMm` 50、`MaxPaperMm` 2000）
  宣告在 `SheetLayoutTemplate` 上——面板欄位與 MCP schema 都讀同一組常數，Core 測試才驗得到
  「宣告的範圍就是接受的範圍」。**刻意不加進建構式**：建構式要能承接圖框量出來的任何尺寸，
  量到一個不像紙的尺寸由讀它的地方退回設定並說明（`Measure` 已經如此），不是在這裡拋例外。
- **面板只有紙張寬、紙張高兩個欄位，`SheetLayoutTemplate` 其餘六項仍然只有程式改得動**
  （留白、間距、平面圖欄寬比例、兩個最小 slot、保留區）。紙張是會換的（A1／A3／A0），
  其餘是排版風格；`DocumentationSettingsEditor` 用私有 `_layout` 記住 `Show` 進來的樣板，
  只把紙張換掉，所以那六項不會因為按一次按鈕就被重設成預設值。
- **MCP 兩個參數都沒傳時 `layout` 仍然是 `null`**，不是寫出來的 A1。`null` 的意思是
  「這次呼叫沒提到紙張」，與「這次呼叫指定 A1」在程式上同義但在意圖上不同；保持 `null`
  才能確定沒傳設定的呼叫與這兩個參數出現之前逐位元相同。只傳一個時另一個取 A1。
- **回傳不必改**：`settings.paperWidthMm`／`paperHeightMm` 本來就在 `FireReviewDocumentJson.Settings`
  裡，所以代理傳了參數就讀得回實際用到的紙張。
- **C-28（排版用紙張與圖紙實際紙張可以是兩回事而不出聲）這樣只好了一半**：使用者填對紙張時，
  排版就以真紙張計算，C-26 量回的真實視埠尺寸也就在真紙張上檢查重疊與超出邊界；
  但使用者**沒填**時，排版仍以 A1 計算而圖紙可能是 A3。那時 `Unmeasured` 的「需人工處理」
  註記是唯一的聲音，而它說得出退回到幾乘幾。要完全消掉 C-28，得改成量圖框**實體**在圖紙上的
  外框（`BoundingBoxXYZ`）當第二層 fallback——這一項待實機確認後再決定（V-38 重驗時看）。

#### 6.2.17 量回的尺寸回頭影響排版（C-29，2026-11-02）

§6.2.15 讓排版**說實話**，但量回來的那組數字**沒有任何人拿回去重排**。後果在 V-38 重驗時暴露：
A1 樣板留給側欄 248.14 mm，1:1 繪製、刻意不調比例的圖例量回 338.028 mm，左右各溢出約 45 mm 進
平面圖欄，於是每一次自動排版都回報 `Overlap` 而阻斷，而且**沒有人工位置可清**
（視埠位置與 `ViewportPlacementSignature` 相符，`IsManualPosition` 判為非人工），所以
「重新排版」怎麼按都一樣——`relayout` 本身沒有壞。

- **第一半：欄寬改成「樣板欄寬與欄內最寬請求取大」**（`SheetLayout.Columns`）。側欄寬 =
  `min(max(SideColumnWidthMm, 欄內最寬請求的 MinWidthMm), max(SideColumnWidthMm, available − MinSlotWidthMm))`。
  上限那一項是為了**平面圖至少留得下 `MinSlotWidthMm`**：圖例再寬也不能把平面圖擠成一條線，
  塞不下就照舊回報 `DoesNotFit`。請求比樣板窄時行為**完全不變**（§6.2.15 的「側欄永不比樣板窄」還在），
  否則 `SideColumnWidthMm` 這個數字會變成一句謊話。
- **第二半：`SheetLayout.RearrangedToFitMeasured()`**——把量回的尺寸當成 slot 的**新下限**重排一次。
  只對「**不會被調比例**」的 slot 升下限（`SheetSlotKinds.IsRescaled`：圖例與明細為 false，
  檢討平面圖與單線圖為 true）。平面圖量出來比 slot 寬，意思是**比例還不夠粗**，把那個寬度當成需求
  會讓 slot 被回報為「太小」，而下一趟 `Rescale` 本來就要把它縮掉。
  `IsRescaled` 是「哪一種 slot 會被調比例」的**單一來源**，`RevitSheetWriter.IsFitted` 改成呼叫它。
- **一次，不迴圈**。slot 是**保留區**、視埠在裡面**居中**，所以「排版 → 量 → 再排版」追的是一個會
  移動的目標，迴圈會震盪。一趟能定下來的是唯一沒有別的辦法定下來的那件事：
  一個欄位對它永不縮放的內容來說太窄。
- **人工位置原樣帶過去**當 manual region：使用者排過的位置是人家的，第二趟不得把它搬回樣板
  （SPEC §12.3「更新時應保留位置」）。所以**人工位置的 slot 不升下限**——它不在欄位裡，widen 欄位
  也救不了它，溢出照常回報。
- **Revit 接線在 use case，不在 writer**（`FireReviewDocumentModel.AssembleSheet`）：正式組裝前先跑
  一趟 `dryRun=true` 的**量測趟**拿 `MeasuredLayout`，餵 `RearrangedToFitMeasured()`；版面真的被改了
  才用新版面重建 `SheetAssemblyPlan` 再正式跑一次。理由是 writer 保持單純，而且
  `placements` 那條路（`DocumentRunTool.Arrange`、面板「排版預覽」）早就是同一個模式——先試跑再正式跑。
- **量測趟不會在模型留痕**：`RevitSheetWriter.Assemble` 的 `dryRun` 把它自己的交易群組整批復原
  （含 `Rescale` 寫下的比例）。**圖例不受影響**——它在 `ApplyLegend` 自己的交易裡已經 commit，
  不屬於那個群組。
- **「要不要重排」用參考相等判斷，不是比較區域**。`RearrangedToFitMeasured()` 在沒有任何下限被升高
  時**原樣交回自己**（`SheetSlotRequest.AtLeast` 同理），因為 slot 的保留區域與在它裡面量到的尺寸
  本來就不會相等——比較區域會讓每一趟都「看起來有變」而白跑一次。
  （**2026-11-03 補**：這一條只禁止「拿保留區與量回值相比」。重排**之後**比較兩份**保留區**
  是另一個問題、而且是公平的，§6.2.19 的 `GivesRescaledContentDifferentRoomThan` 就是這樣判斷
  註記該怎麼寫的。）
- **每個 slot 都是人工位置時整趟跳過**（`SheetLayout.CouldRearrangeToFitMeasured`，建得出來之前就
  答得出來）。面板預覽確認後那條路與 MCP 的 `placements` 都是全人工，所以它們**不會多花一趟**；
  多出來的一趟只發生在「走自動排版的正式執行」上。
- **第二趟的比例會再變一次**，這是預期的：平面圖欄變窄，`Rescale` 依**新的** slot 重算，可能
  1:200 → 1:300。所以重排時加一行註記講明「已依量回尺寸重排、平面圖分到的寬度變窄、比例跟著重算」，
  不讓使用者只看到比例莫名其妙又變了。
  （**2026-11-03 補，見 §6.2.19**：這句註記原本無條件印出，但欄位被 `ceiling` 夾住時平面圖
  其實一毫米都沒少，是 C-35；現在依 `GivesRescaledContentDifferentRoomThan` 二選一。）
- **不處理 C-30**。這套修法讓「量回來才發現不合」少發生，但「比例變更不計入逐項結果」與
  「回傳沒把『計畫通過』和『做出來才知道不合』分開」是另外兩件事。
  （**2026-11-02 補**：後者已在 §6.2.18 處理，前者仍未修。）

#### 6.2.18 量回來放不下時整趟不留（C-32 的 (a)，2026-11-02）

§6.2.17 多跑的那一趟量測只重排**一次**，所以第二趟量到的超寬沒有人處理；而 §6.2.5 的
`Measure` 當時明文宣告「量回的版面永不阻斷執行」。兩件事相乘的後果在 V-38 第 25 輪重驗時暴露：
平面圖配給 315 mm、量回 341.47 mm（量回的外框含裁剪留白，留白不隨比例縮小），`canBePlaced:false`
加兩個 `Blocking`，`dryRun=false` 卻照樣寫進模型，還回報 `isStopped:false`、`isComplete:true`、
「更新 4 項」，把使用者手排的視埠位置覆蓋掉。

使用者選定**先只做止血**：讓量測趟發現的阻斷真的擋下寫入。**(b) 讓 `ViewScaleFit` 的估算對得上
量回值、(c) 允許第二趟重排都沒有做**，所以預期 V-38 ① 只是從「寫出壞圖紙」變成「明確被擋下」。
（上面「含裁剪留白」這個成因推測與「① 仍不通過」這個預期，都在第 27 輪實機驗證後修正了，
見本節末的三點補正。）

- **問題在哪裡發現，就在哪裡擋下**（`RevitSheetWriter.Assemble`）：量完之後、`group.Assimilate()`
  之前再問一次「量回來的這份排版放得下嗎」（`measuredLayout.IsMeasured && !CanBePlaced`）。
  放不下就把每一項阻斷寫進註記、把自己的 transaction group 復原。計畫階段的
  `plan.BlockedByLayout` 照舊擋在最前面，兩道關問的是同一個問題、對著不同時刻的事實。
- **`dryRun` 不受影響**，而且**必須**不受影響：§6.2.17 的量測趟就是一次 `dryRun`，它要的正是
  「量到放不下」這個答案。`dryRun` 照舊回 `Preview()` 並帶著 `MeasuredLayout`，由呼叫端把它說成
  「正式產生時會停下來」。
- **新出口 `SheetAssemblyResult.Builder.BlockedByMeasured`**：`IsRolledBack` 為真（圖紙真的做出來
  過才被否決，不是「從未動過模型」），而且是**唯一會帶著 `MeasuredLayout` 的復原**——使用者要
  處理的數字是量回的那一組，丟掉它就只剩一句「組裝失敗」。
- **整趟不留，圖例也不留**（`FireReviewDocumentModel.AssembleSheet`）：看到
  `sheet.BlockedByMeasuredLayout` 就寫 `result.Blocked` 並回 false，外層 `TransactionGroup` 連
  §6.2.14 已 commit 的圖例一起復原。圖說要嘛是一張讀得懂的圖紙、要嘛整趟不留；留下一個沒有圖紙的
  圖例，使用者還得自己去判斷它是哪一次的。`result.Layout` 在回 false **之前**就設成量回的版面，
  報告的「圖紙排版」區塊才有數字可寫。
  （**2026-11-03 補，見 §6.2.19**：這一條當時只套用在量回阻斷上，計畫阻斷等三條路都漏掉了，
  是 C-34；現在改成「`sheet.IsStopped` 一律整趟不留」。）
- **「計畫通過」與「做出來才知道不合」分成兩個旗標**（C-30 的 (b)）：
  `SheetAssemblyResult.BlockedByMeasuredLayout` 與計畫層的 `SheetAssemblyPlan.BlockedByLayout`
  並存不合併，MCP 的 `produced.sheet` 兩個都回（`blockedByLayout`、`blockedByMeasuredLayout`）。
  兩個都 false 而 `isStopped` 為真，就是別的原因（Revit 拒絕提交、找不到圖紙）。
- **headline 說得出是哪一種**：`dryRun` 時說「會造成…正式產生時會停下來、不會寫入模型」，
  正式執行時說「造成…因此沒有寫入這次的圖說，模型沒有變更」，兩句都指向報告的「圖紙排版」清單，
  那裡每一項阻斷都帶著自己的處理建議。

**2026-11-02 實機驗證（第 27 輪）補正三點**，逐字證據見
[`docs/verification/log.md`](../../verification/log.md) 第 27 輪：

- **這一道關也擋全人工位置的那條路**。上面 §6.2.17 的「每個 slot 都是人工位置時整趟跳過」指的是
  **重排**那一趟，不是這道檢查：`Measure` 在 `Assemble` 裡一律會跑，所以 MCP 的 `placements`
  同樣會被擋下（實測回「無法指定視埠位置，因為這個工作包目前做不出圖說：…」，連 report 都不回）。
  這是刻意的——人工把視埠放在哪裡，不會改變它做出來有多大。
- **「量回的外框含裁剪留白，留白不隨比例縮小」這個成因推測不成立**。`get_element_info` 顯示檢討
  平面圖的 `Crop View` 與 `Annotation Crop` 都是 `No`，**根本沒有裁剪區域**；量回外框是由視圖裡
  看得見的全部範圍決定的，而 `ViewScaleFit` 估的是內容範圍。實測超出量在兩個方向差一個量級
  （寬 +67／+107.7 mm、高只 +10～13 mm），等寬留白解釋不了。做 **(b)** 時要從「估算要用 Revit
  實際採用的那個範圍」下手，不要補等寬留白係數。（仍是推定，未讀 `ViewScaleFit` 確認。）
- **V-38 ① 這一輪其實通過了，但不是靠這套修法**：平面圖維持 1:300，量回 308.057 mm 容得進配給的
  315 mm，止血路徑沒被走到。(a) 本身是用另一個還沒有圖紙的套件 ＋ A3 驗到的（整趟復原、
  連圖例與記住的 UniqueId 都不留）。**(b)(c) 未做的代價也已實測**：該套件在 A3 紙、A1 紙、
  全人工 `placements` 三條路全部被擋下，**目前產不出任何圖說**。

#### 6.2.19 沒有圖紙的執行一律整趟不留（C-34～C-37，2026-11-03）

原則 5 的 subagent code review（審 `5af1188..4ad9eb9`）指出 §6.2.18 立下的「要嘛一張讀得懂的圖紙、
要嘛整趟不留」只套用在**量回阻斷**那一條路上。逐行核對後確認漏掉的不只計畫阻斷一條，而是
`SheetAssemblyResult.IsStopped` 為真的**全部三條**：計畫阻斷（`sheetPlan.BlockedByLayout`）、
「找不到也無法建立圖紙」、以及 Revit 拒絕提交後 writer 自己復原（`RolledBack`）。
三條都會走到 `AssembleSheet` 的 `return true`。

- **政策改成以「有沒有交出圖紙」為準，不以「哪一種阻斷」為準**（C-34）：
  `AssembleSheet` 在量回阻斷那一關之後再加一關 `if (sheet.IsStopped)`，寫 `result.Blocked` 回 false。
  這一句同時解掉三個症狀：`report.isBlocked` 誠實了、已 commit 的圖例跟著外層 group 復原、
  套件寫回不再執行（原本會留下一個**記住圖例 UniqueId 卻沒有圖紙**的工作包，報告還寫
  「已更新這個工作包記住的圖例視圖與圖紙。」）。
  **沒有第四種答案**——每一條不以可讀圖紙收尾的路，都以整趟復原收尾。
  reviewer 提的另一個方案（刻意保留差異、只補 `result.Blocked`）沒有採用：§6.2.18 已經明文立下
  這條原則，而且那個方案還得另外補一道守門才攔得住「記住圖例卻沒有圖紙」。
- **headline 由 `sheet.FatalError` 組出來**，不另寫一組句子：`dryRun` 說
  「正式產生時會停下來、不會寫入模型：…」，正式執行說「沒有寫入這次的圖說，模型沒有變更：…」，
  冒號後面接 writer 自己給的理由（排版問題／找不到圖紙／Revit 拒絕提交）。
- **重排註記不再假設平面圖一定變窄**（C-35）：`RearrangedToFitMeasured()` 交回不同物件只代表
  **有下限被升高**，不代表平面圖讓出了空間——`Columns` 的 `sideWidth` 被
  `ceiling = Math.Max(SideColumnWidthMm, available − MinSlotWidthMm)` 夾住時，欄位一毫米都讓不出來。
  新增 `SheetLayout.GivesRescaledContentDifferentRoomThan(other)`：只比較
  `SheetSlotKinds.IsRescaled` 為真的 slot 的保留區，註記依它二選一（「空間因此改變／沒有因此改變」）。
  **這與 §6.2.17「不要比較區域」不衝突**：那一條反對的是拿**保留區與量回值**相比（兩者永遠不相等），
  這裡兩邊都是 `Arrange` 的產物、同類可比。
- **第二趟 `Assemble` 不是白跑，所以不跳過**。reviewer 建議「比較過發現沒變就省掉第二趟」，
  核對後沒有採用：欄位被夾住時第二趟 `Arrange` 會**新冒出** Blocking 的 `DoesNotFit`
  （圖例真的放不下），那正是使用者該看到的訊息，跳過就吞掉了；吞掉之後還會走成「照樣寫出
  一張圖例壓住平面圖的圖紙」。第一趟量回的版面不一定攔得住它——`CanBePlaced` 看的是視埠**實際落點**
  有沒有重疊，而視埠是置中的，圖例比欄位寬未必就壓到平面圖（FL2 實測即如此）。
- **被擋下的 `dryRun` 仍回報自己是 `dryRun`**（C-36）：`Builder.Stopped(reason, isPreview = false)`，
  `RevitSheetWriter` 兩個呼叫點傳 `dryRun`。旗標不改任何行為（這條路本來就沒碰模型），
  純粹是讓呼叫端分得出「問了一下，會被擋下」與「真的跑了，失敗了」。
- **`MeasuredLayout` 的註解改成與實際值一致**（C-37）：`Measure` 一個視埠都量不到時回的是
  `plan.Layout.WithMeasuredRegions(empty)` ＝ `this`（未量測的計畫版面），不是 null。
  **改註解而不改 `Measure` 的回傳**：`AssembleSheet` 的 `result.Layout = sheet.MeasuredLayout ?? sheetPlan.Layout`
  靠它拿到一份版面，改成回 null 只是把同一份版面換個來源。判斷「這是不是量回的數字」一律問
  `SheetLayout.IsMeasured`（`BlockedByMeasuredLayout` 本來就這樣做）。

**尚未部署、尚未 MCP 實機重驗**。C-34 的邏輯在外掛專案 `src/BuildingRegulationReview/`（不在 sln
與測試專案內），**單元測試碰不到，只能實機驗**；C-35 的夾住情境本專案兩種圖框都踩不到，
只有 `SheetLayoutTests` 的四項測試守門。

#### 6.2.20 報告依實際結果記帳，不依計畫（C-33、C-30 的 (a)，2026-11-03）

§6.2.19 把「沒有交出圖紙就整趟不留」補齊之後，剩下的問題全在**回報**那一層：模型確實乾淨了，
但同一份報告的「逐項結果」「註記」與 `produced.legend` 仍在描述**計畫中**的產出。兩個缺陷同源
（記帳依計畫、不依實際結果），一起修。

- **被復原掉的圖例不許再被提起**（C-33 的 `produced.legend`）：圖例是先建立並 commit、最後才由外層
  group 整批復原的（§6.2.8），所以 `LegendApplyResult` 身上的 id 在復原後指向一個**已經不存在的
  元素**。新增 `LegendApplyResult.Discarded()`（清掉 `ViewId`／`ViewUniqueId`／`Created`／
  `RememberedUniqueIds`，保留 `Failure`），由 `FireReviewDocumentModel.Discarded(result)` 在**每一條**
  復原路徑上套用：量回／計畫阻斷、`dryRun`、`Assimilate` 沒 commit、例外。
  **規則從 MCP 對應層搬到復原發生的那一刻**——原本 `FireReviewDocumentJson` 只在 `dryRun` 時把 id
  換成 null，於是「不是 `dryRun` 的復原」（排版擋下、Revit 拒絕提交）照樣回報一個不存在的圖例視圖。
- **被復原掉的圖紙也不許再被提起**（C-33 的 `produced.sheet`，2026-11-03 code review 的 I-1 補修）：
  `SheetAssemblyResult` 的四個出口（`Preview`／`RolledBack`／`BlockedByMeasured`／`Stopped`）本來就
  都不帶 `SheetUniqueId`，但**還有第五條出口**：`Builder.Complete()` 是在視埠放好、外層 group **還開著**
  的時候就交出去的，所以「`Assimilate` 沒 commit」與「之後拋例外」這兩條路會在它背後把圖紙撤掉，
  留下一份 `SheetUniqueId` 有值、`SheetCreated` 為真、逐項結果說「已新增圖紙」的結果——正是 C-33
  原本的病徵，只是換到比較罕見的路徑。新增 `SheetAssemblyResult.AsRolledBack(reason)`（丟掉
  `SheetUniqueId`、`SheetCreated`、`RequiresPackageUpdate`，`IsRolledBack` 設真，`FatalError` 取
  既有的或傳入的理由），由同一個 `Discarded(result)` 套用，**語氣仍然只有一個地方決定**。
  **`SheetUniqueId` 為 null 就是「沒有東西可收回」的全部判準**：四個既有出口因此是 no-op，
  `Preview` 不會被改寫成「已復原」（預覽被問的是「會做什麼」，C-36），`BlockedByMeasured`
  也不會因此掉了它刻意保留的量回排版（C-32）。
  **`MeasuredLayout` 保留**（與 `Builder.RolledBack` 不同）：那是尺寸、不是讀者會去找的 id，
  呼叫端在這一刻之前就已經把自己的 `Layout` 讀走了（`FireReviewDocumentModel` 的
  `result.Layout = sheet.MeasuredLayout ?? sheetPlan.Layout`），丟掉只會讓
  `BlockedByMeasuredLayout` 在「被別的原因復原」的執行上變成 false。
- **逐項結果改用「已復原」的語氣**（C-33 的「逐項結果」）：新增
  `SheetAssemblyResultItem.UndoneText`（「已復原：原訂新增圖紙「X」」）與
  `SheetAssemblyResult.StepTexts`，後者是**唯一**決定用哪種語氣的地方（`IsRolledBack` 為真就用
  `UndoneText`），報告的「逐項結果」與 `Log` 都取用它。不在每個顯示端各判一次：忘了判的那一個
  就是會說謊的那一個。
  **兩種行不受復原影響**：`Unchanged` 本來就不是變更，沒有東西可復原；Revit 拒絕的那一步本來就
  沒發生，復原不會取消這個資訊。
  **`dryRun` 刻意不改**：預覽被問的是「會做什麼」，headline 與「模型變更」已經說了它是預覽，
  它的步驟正是那個問題的答案，不是對模型的斷言。
- **plan summary 自稱「本次計畫：」**（C-33 的「註記」）：`SheetAssemblyPlan.Summary` 與
  `LegendUpdatePlan.Summary` 會被 `Builder` 餵進結果的「註記」，和真的發生過的步驟並排著讀，
  而「建立圖例「X」」單獨看就是「這個視圖現在存在」。兩者的非阻斷分支都加上前綴；
  **阻斷分支維持原句**（「…這次不建立也不更新圖紙。」已經在說「不會發生」，加前綴反而拗口）。
- **視圖比例計入逐項結果與變更統計**（C-30 的 (a)）：`RevitSheetWriter.Apply` 寫入比例成功後
  除了 `log.Note(fit.NoteFor(...))` 再加一行 `log.Did(SheetChange.Update, fit.StepFor(...))`。
  新增 `ViewScaleFit.StepFor(viewName)` 回短名詞片語「視圖「X」的比例（1:100 → 1:300）」，
  讓步驟讀成「已更新視圖「X」的比例（1:100 → 1:300）」。
  **分工**：逐項結果**記帳**，註記**解釋**（為什麼改、會連帶影響哪些圖紙）；原本只有註記，
  所以一次只改了比例的執行讀起來是「四行未變更」。

`fatalError` 這個欄位名語意上不是 fatal error（它也裝「排版被擋下」的理由），**這次沒有改**：
改欄位名是 MCP 回傳契約的破壞性變更，而欄位內容本身正確。

**Application 層有 11 項新單元測試守門**（`SheetAssemblyResultTests` 8 項——其中 3 項是 I-1 的
`AsRolledBack`——`DocumentationReportTests`、`SheetAssemblyPlanTests`、`ViewScaleFitTests` 各 1 項；
`LegendUpdatePlanTests` 與 `SheetAssemblyPlanTests` 的既有測試另補了前綴斷言）。
測試總數 2921 → **2932**，全部通過。

**驗證狀態**：`Discarded()` 的接線在外掛專案與 Revit adapter，**單元測試碰不到**。
已於 2026-11-03 第 31 輪部署並實機驗過**兩條**復原路徑（計畫阻斷、量回阻斷，逐字證據見
`docs/verification/log.md`）。剩下**兩條**——`Assimilate` 沒 commit、之後拋例外——**MCP 無法製造**
（要讓 Revit 拒絕提交交易群組），也就是 I-1 補修的那兩條；它們只有上面的單元測試與程式審查守門，
已登記在 `docs/verification/checklist.md`。I-1 本身的改動**尚未部署、尚未 MCP 實機重驗**。

#### 6.2.21 送審檢討表的一節長什麼樣（P4-T3R 第 1 步，2026-11-04）

規格見 [`rules/compartment-review-table.md`](rules/compartment-review-table.md)。這一步只做**資料模型**，
`ReviewLegendModel`／`ReviewLegend` 還沒改，所以既有的四區圖例與 2959 項測試完全不動。

**一節有八個欄位，不是四值 enum。** 退回重做的理由就在這裡：`LegendBlockKind` 是固定四值、`LegendRow`
只有 `Label`／`Value`／`Color`，表達不出「節次＋法源＋條文段落＋圖式＋結論＋適用性＋判定來源」。
`ReviewTableSection` 把這些攤開，`ReviewTableSectionKind`（七值，值＝節次）負責身分與印製順序。

**固定的部分與一次執行的部分分開。** 標題、法源、條文、預設圖式、判定來源不隨任何一次檢討改變，
所以是 `ReviewTableSectionDefinition` 的七個共享實例（`ReviewTableSections.All`），
一次執行只給 `Applicability`、`Verdict` 與（設定決定的）圖式填滿樣式。

**結論行沿用 `LegendRow`，不另立型別**（AGENT.md 原則 4）。一種「行」從內容一路走到紙上：
`Draw` 排的是行、`LegendContent` 比的是行，而 `LegendRow` 本來就帶 `Status` 與 `ResultId`——
讀者要從一個未符合追回結果，靠的就是這兩個欄位。

**條文是常數，且不准改寫。** 每一段 `Clause.Body` 都是 2026-11-04 用 `taiwan-building-code` MCP 取回的
現行條文逐字原文（差異 21 項見規格 §2）。`ReviewTableSectionTests` 用斷言把三件最關鍵的事釘住：
不得出現舊制「甲種防火門窗」、第二節第一項要是「昇降機道」而非法律意義不同的「昇降機間」、
第六節要印第 107 條第三款「每二部昇降機…隔開」而不是初稿的實務解讀。另有一組掃描斷言守住
用字與標點（編／昇降／區劃／全角標點）與「條文必須以『。』或『：』收尾」（抓截斷）。

**款不能脫離本文的，本文另立一段。** 例如第 83 條的五款、第 100 條第一項第一款、第 110 條的二、三款，
單獨印出來讀不出在規定什麼，所以本文以 `Citation = "本文"`／`"第一項本文"` 自成一段條文，
**不與款的文字接在一起**——接起來就不再是逐字原文。

**`Applicability` 的不適用與資料不足一定要寫理由**（建構式直接擋）。「本案不適用」後面什麼都沒有，
讀者分不出「條件測過了」與「這節被跳過」，正是根 SPEC §18 第 5 項要防的事。資料不足**不折進不適用**：
「沒有這筆資料」與「這條不管本案」是兩個不同的發現。

**不適用的節不印結論行。** 條文與圖式照印（「考慮過並排除」正是送審表要呈現的），但
「◎本案人工確認：________」不印——在「本案不適用」底下要人簽一個沒人須負的責任。

**圖式的有無是節的性質，呼叫端改不動。** 第七節沒有平面表示（印「圖式：無圖式」），其餘六節都有；
建構式比對 `IsNone` 不一致就擋。填滿樣式（`FillPatternName`）先留空，因為用內建樣式名稱還是本工具自建
固定名稱的 `FilledRegionType` 還沒定（規格 §8 Q-5）；留空的意思是交給 Adapter 退回實心並留警告，
與 `LegendTemplateChoice` 處理缺樣板的方式一致。

**第七節與第四節用 `Notes` 說出條文本身的問題。** 第七節引的是各類場所消防安全設備設置標準第 190 條，
不在本專案法規 MCP 的資料範圍，條文未核對（Q-4）；第四節第 100 條第一款引「本編第六十九條第一類、
第四類」，而現行第 69 條已改用使用類組表、沒有第一類～第四類（Q-1，懸空引用）。兩者都印成
`※` 開頭的註記：一個既不引條文也不說明原因的節，讀起來像漏做。

**`Source` 會一路帶到 MCP。** 人工節不印任何像判定的字樣（`ManualVerdictText` 有測試擋 OK／符合），
且 `ReviewTableSectionSource` 要帶進 `fire_review_document_get_output`，否則代理會把五節人工欄位
當成工具判定過的結果回報（規格 §5.2，接線在後續步驟）。

#### 6.2.22 七節的內容組裝：結論彙總與適用性推導（P4-T3R 第 2 步，2026-11-04）

**模型變成「七節 ＋ 三區」。** `LegendBlockKind` 移除 `ZoneAreaSummary`：區劃面積的結論改印在第一節
（送審表把面積判定印在它所依據的條文底下），兩邊都印等於同一個判定用兩種形狀講兩次。`ReviewLegendModel`
因此同時持有 `Sections`（永遠七節）與三個 `LegendBlock`，缺的節由 `ReviewTableSection.NotProduced`
印出「本次執行未產生這一節的內容」——節消失讀起來像沒人看過（規格 §3.3）。`IsEmpty` 的意思跟著改成
「三區都沒有列、七節都沒有結論行」：條文每張圖都一樣，不是用來分辨檢討過與沒檢討過的東西。

**印製順序只有一份。** 原本 `ReviewTableSection.Lines` 決定印什麼，`Draw` 又得自己走一遍同樣的順序，
兩份會漂。改成 `PrintedLines` 回傳 `ReviewTableLine`（文字、是否標題、**是否可截短**、色塊），`Lines`
是它的投影，`Draw` 也讀它。可截短的只有結論行：條文、`※` 註記與適用性一律只斷行、不縮字、不截斷
（規格 §6），`MaxRowLines` 碰不到它們——條文被截斷的送審表是錯的，理由被截斷的「本案不適用」就是
根 SPEC §18 第 5 項要防的不可追溯判定。

**`LegendContent` 納入七節。** 比對的是「這張表說了什麼」，條文也是內容：手改過或被換掉條文的圖例要
比出「需更新」。色塊順序也照畫出來的順序（各節的圖式樣本與結論色塊在前，三區的列在後），否則重跑永遠
比不相等。

**結論彙總（`ReviewTableVerdict`，規格 §5.1）只加文字。** 狀態與統計都是 `ReviewSummarySection` 的，
數字與精度都是摘要列自己的。四種寫法：全數符合 `→OK`、有未符合 `→未符合`、有待確認（資料不足／人工
覆核／未檢討）`→⟨狀態⟩`、全數不適用 `→不適用`；未符合與待確認**逐列列出摘要原文行**（帶區劃、數字、
條文與 `ResultId`），因為只說「3 處未符合」的送審表沒辦法被核對。優先序是未符合 > 待確認 > 符合：
**待確認絕不折進 OK**（規格 §5.1 明文）。第一節彙總 `CompartmentArea` ＋ `AreaExemption`，第二節彙總
`VerticalCompartment`。

**適用性推導（`ReviewTableApplicabilityRules`）只讀該次 run 的 evidence。** facts
（`ReviewTableCaseFacts`）取自 `ReviewResult.Evidence` 已經存下來的
`building.fireResistiveConstruction`、`building.floorsAboveGround`、`zone.use`、`zone.floorNumber`
——這四個欄位本來就在規則的 `evidenceFields` 裡，所以**圖說階段不必新讀模型**。讀 run 而不是讀現況是
刻意的：這張表是從檢討紀錄印出去送審的，它對本案的描述必須是當時那次檢討看到的事實。缺的事實保持缺，
不補 false／0（「地上 0 層」會變成「本案不適用緊急用昇降機」）；同一欄位在不同結果上不一致時也視為未知，
挑一個會把矛盾藏起來。

能確立的「不適用」只有兩種：

| 節 | 不適用的依據 |
| --- | --- |
| 一、二 | `building.fireResistiveConstruction == false`：第 79 條第 1 項、第 79 條之 1、第 83 條、第 79 條之 2 第 1 項都以防火構造建築物為適用對象 |
| 六 | 地上層數 ≤ 10：第 55 條第 1 款把緊急用昇降機綁在「建築物高度超過十層樓」 |

其餘一律「資料不足＋說出缺什麼」，理由各不相同（都已用 `taiwan-building-code` MCP 核對過引用的條文）：

- **第三節**：第 96 條第 2 款是「應設置戶外安全梯**或**特別安全梯」，且但書在樓地板面積未超過一百平方
  公尺時得改設一般安全梯。所以樓層數只能說本案落在該款的範圍內，**說不出採用的是哪一種**；未達該款樓層
  的也不能印「不適用」，因為特別安全梯仍得自行設置、第 96 條第 3 款另有應設情形（規格 §8 Q-2）。
- **第四節**：第 100 條第 1 項第 1 款引「本編第六十九條第一類、第四類」，現行第 69 條已改用使用類組，
  沒有第一類至第四類（Q-1）。選一種讀法等於工具替設計者認定事實。第 1 項第 2 款（2026-11-05 補收錄）
  同樣是懸空引用：條文寫「本編第一條第三十一款第三目」，而現行第 1 條第 31 款為防火時效之定義，
  無窗戶居室列於第 35 款第 3 目。兩者都寫成 `※` 註記，不改寫條文本體。
- **第六節（超過十層時）**：第 106 條第 2 款另有免設情形（超過十層樓之部分僅為樓梯間、昇降機間、機械室、
  裝飾塔、屋頂窗等用途，或超過十層樓各層樓地板面積之和未達五○○平方公尺），本工具兩者都沒檢討，
  所以印出該款要人工確認，而不是印「本案適用」。
- **第七節**：第 190 條不在本工具法規核對範圍（Q-4）。

**正向偵測有，反向推論沒有。** 第二節與第五節靠 `zone.use` 的議定用字正向認定（填了 `管道間`／
`昇降機道` 就是有），但**沒填不等於沒有**——該欄是自由文字，所以沒比中時是「資料不足」而不是「不適用」。
比對一律逐字（`ZoneUses.IsVerticalCompartment`），`電梯井` 不折成 `昇降機道`
（[`rules/zone-use-vocabulary.md`](rules/zone-use-vocabulary.md) §2.1：那是兩個不同的詞，判它們等價是
工具在替設計者認定事實）。

**`ReviewTableSection` 命名與 `Application.Reviews.ReviewTableSection` 衝突。** 前者是送審表的「節」，
後者是檢討表按檢討項目分的區塊。同一個檔案 import 兩個命名空間時編譯器會報 CS0104，要用
`using ReviewTableSection = ...Documentation.ReviewTableSection;` 指定。`ReviewLegend.cs` 不需要
（同命名空間優先），`ReviewTableApplicabilityTests.cs` 需要。後續第 5 步接 MCP／面板時會再遇到。

#### 6.2.23 檢討表的欄：雙欄是設定，一節不切兩欄（P4-T3R 第 3 步，2026-11-04）

初稿 Excel 有兩個工作表（`原圖雙欄`、`單欄依序`），兩種都要支援（規格 §6）。

**欄數是設定，不是兩段程式。** `DocumentationSettings.ReviewTableColumns`（1～2，預設 2）。
`Draw`／`SlotRequest` 多兩個參數 `columns`（原始多載預設 `SingleColumn`＝維持原本的單欄堆疊）
與 `maxColumnHeightMm`；吃 `DocumentationSettings` 的多載才是生產路徑，它把設定的欄數與
`LegendHeightLimitMm` 一起傳進去。雙欄的左欄是 `ReviewLegendModel.TwoColumnLeftSections`
（一、二節，依初稿；守門測試另外釘住「它必須是七節的前綴」，否則會印出亂序的表），
右欄是其餘五節加三區圖例。

**欄寬上限是「整張表」的上限，不是一欄的上限。** 沿用 `LegendWidthLimitMm`（Q-6 預設取樣板側欄），
每欄分到 `(上限 − 兩側留白 − 色塊欄×N − 欄距×(N−1)) / N`。把它當成一欄的上限，雙欄表會變成兩倍寬、
超出排版保留的紙——那正是 `LegendDrawing` 存在要防的溢出。A1 預設側欄 248.1 mm 下：
雙欄 246.8 × 210 mm、單欄 247.9 × 286 mm（單欄的欄較寬、斷行較少，所以行數反而少）。
色塊欄**每一欄都保留**（只要整張表有任何樣本），斷行時算的寬度才等於畫出來的寬度。
欄距 `ColumnGapFactor = BlockGapFactor × 2`：節距只要讓兩行不讀成一段，欄距要讓左欄行尾與
右欄行首不讀成一句。

**整表高度取最高的那一欄**，兩欄共用同一條上緣（否則讀起來像第一張表底下又掛了第二張）。

**一節永遠不被切成兩欄。** `maxColumnHeightMm` 放不下時，**整節**往下一欄流（`Distribute`）；
最後一欄不受限制地收下剩下的全部，表因此可能比紙高——那由既有
`SheetLayoutIssueKind.DoesNotFit` 與 `FireReviewDocumentModel.Produce` 的整趟 rollback 回報，
**不縮字、不截斷條文**（規格 §6）。半句條文留在上一欄欄底是送審表錯在表面上的寫法。
每欄至少收一節，否則上限比單節還小時會留下空欄。

**`maxColumnHeightMm` 預設取 `Layout.ContentRegion.HeightMm`，是刻意取寬鬆的上界**：真正分到多少
高度要等 `SheetLayout.Arrange` 擺完平面圖才知道，而圖例得先畫出來才有尺寸去要位置。取「任何排法
都不可能超過」的上界，等於只在確定擺不下時才流，不會在其實放得下的圖紙上把條文推到下一欄；
真的放不下仍然報得出來。

**欄的順序就是閱讀順序。** units 依序消耗，所以「左欄從上到下、再右欄從上到下」等於單欄表的順序。
`LegendContent`（不認識欄）因此仍然描述得出畫了什麼，雙欄與單欄的 `Content` 相同，重跑比較不受
欄數影響（守門測試 `ReadingTheColumnsLeftToRightGivesExactlyTheSingleColumnTable`）。

**圖式樣本不再寫死實心。** `ReviewTableLine`／`LegendLinePlacement` 新增 `FillPatternName`
（來自 `ReviewTableSymbol.StyleKey`），有顏色**或**有樣式鍵就畫樣本並佔用色塊欄
（`ReviewTableLine.HasSample`）。第 3 步只接通道；真正取 `FilledRegionType` 是第 4 步（§6.2.24）。
**樣式名稱不納入 `LegendDrawing.Content`**：Content 是重跑時讀回來比較的東西，理由見 §6.2.24。

#### 6.2.24 Revit 端的圖式：本工具自有的樣式目錄（P4-T3R 第 4 步，2026-11-04）

規格 §4 要求「圖例畫樣本、平面圖畫區劃，兩邊取同一個 `FilledRegionType`」。使用者定案（Q-5）：
**由本工具建立固定名稱的型別**，六個圖式採**網格與邊界線混合**的表現。對照表見
[`rules/compartment-review-table.md`](rules/compartment-review-table.md) §4.1。

**單一來源是 `ReviewSymbolStyles`（新檔，Revit Adapter）。** 它是「一個圖式長什麼樣」的唯一決定點：
`Resolve(styleKey, color, notes)` 回傳 `ReviewSymbolStyle`（型別 Id、幾圈框、邊界線樣式、內縮量）。
平面圖的區劃種類著色**還沒實作**（平面圖目前只有紅色未符合標示），做的時候必須向這裡以同一個鍵取型別，
不得另建一組——否則表上的樣本與圖上的網格會是兩種東西，那正是規格 §4 要防的事。

**鍵用名稱而不是另一組識別字。** `ReviewTableSymbol.StyleKey`＝`FillPatternName ?? Name`：樣式由本工具
擁有並以圖式名稱命名，所以預設鍵就是名稱（「斜線網」）；設定若以 `WithFillPattern` 指定專案既有的樣式，
鍵改為該樣式名稱，由 `ReviewSymbolStyles` 以名稱在專案裡找。副作用是六個圖式**都**有樣本了
（原本全是 null＝不畫），色塊欄因此永遠保留——`Draw` 的「無色塊欄」分支改由三區圖例以外的情形才走到。

**線框類不是填滿樣式，而是「無填滿＋邊界」。** 單線框／雙線框／粗虛線的 `ForegroundPatternId` 設成
`InvalidElementId`（先用 `IsValidForegroundPatternId` 問過），讀者看到的是邊界：線寬由
`FilledRegionType.LineWeight` 給（細 1／粗 5）；粗虛線另外建一個「線」的子類別
`BCR_防火檢討_粗虛線`（帶本工具建的虛線 `LinePatternElement`），以
`FilledRegion.SetLineStyleId` 套在樣本上（先用 `IsValidLineStyleIdForFilledRegion` 問過）。
雙線框畫**巢狀兩圈**（內圈以 `SheetRegion.Inflate(-0.5mm)` 內縮），因為 Revit 沒有「雙線」線型；
內圈小於最短曲線長度時併入既有「色塊太小」的警告，不另立一條。

**三段 fallback，每一段都說話。** 指定的樣式在專案裡找不到 → 實心＋警告並列出本工具自有的圖式名稱；
專案沒有任何 `FilledRegionType` → 不畫樣本＋警告；專案不接受「無填滿」的型別 → 實心＋警告並說明
「與平面圖的框線表示不一致」。沿用 `LegendTemplateChoice.Subject` 的 `DocumentationNotes.Manual`，
不靜默換樣式（規格 §4）。

**每次重跑都重寫型別屬性。** 型別、填滿樣式、線樣式都以穩定名稱查找，查不到才建；查到就把前景樣式、
前景色、背景、遮罩、線寬整組重新寫入。手改過的型別因此回到表所說的樣子，改過 recipe 的圖式也不會
留在舊樣子上（AGENT.md §3「自動建立的類型用穩定名稱，重跑時覆蓋不累積」）。型別本身**不**登記成
受管理輸出：被刪掉會連帶影響別人在用的區域，受管理標記寫在**樣本元素**上（既有做法）。

**樣本與色塊用不同的 managed 簽章。** 圖式樣本是 `BCRLG/1/symbol/<行>/<圈>`，區劃色塊是
`BCRLG/1/swatch/<行>`。`ContentOf` 讀回色塊時**只算 swatch**（`IsColorSwatch`）：圖式沒有自己的顏色，
而 `FilledRegionType` 永遠讀得出一個前景色，把樣本當色塊會讓 `LegendContent` 多出模型側沒有的項，
每次重跑都比出「有變更」並重寫一份已經正確的圖例。這也是樣式名稱**不**納入 `Content` 的理由：
樣式要等 Adapter 畫完才讀得回來，而型別屬性每趟都重新寫入，正確性不靠比較維持。

**dryRun 仍然不留痕跡。** `ReviewSymbolStyles` 建立的型別、樣式、線樣式都在呼叫端的
`TransactionGroup` 裡（`Apply` 不自己開交易，§6.2.7），dryRun 整組 rollback。

**不能用單元測試驗。** 這一段全部碰 Revit API，只能實機或經 MCP 驗證；Application 側新增的守門測試
是 `ReviewTableSectionTests`（`StyleKey`、六節有樣本第七節沒有）與 `LegendColumnLayoutTests`
（樣式鍵到得了 `LegendLinePlacement`）。實機驗證列入
[checklist](../../verification/checklist.md)。

#### 6.2.25 檢討表接進 MCP 與面板（P4-T3R 第 5 步，2026-11-05）

**沒有新路。** 面板與 MCP 走的還是 `FireReviewDocumentModel.TryProduce`／`Read` 同一段 use case
（§6.2.10），這一步只做兩件事：把欄數設定開給兩邊，把七節的判定來源帶出去。

**`source` 是這一步真正要解決的問題。** 七節裡有五節只印條文與
`ReviewTableSections.ManualVerdictText`（「◎本案人工確認：________」）。代理原本只讀得到
`existing.legends[].lineCount`，分不出哪一行是工具判定、哪一行是等人簽的空格，於是會從一張五節
沒檢討的表回報「七節全部檢討完畢」（§6.2.21 末段指出的風險，規格 §5.2）。所以
`FireReviewDocumentJson.ReviewTable` 逐節回傳 `source`／`sourceText`，並在 `_run` 另外回傳
`applicability`（三態＋理由）與 `verdict`（含 `status`、`resultId`）。

**同一個欄位名、兩種內容，用 `fromThisRun` 分。** `_run` 有這一趟算出來的 `ReviewLegendModel`，
所以回得出適用性與結論；`_get_output` **不重算圖說**（它是讀回工具、標 R、不開交易），所以只回七節的
固定部分（`ReviewTableSections.All`：節次、標題、法源、判定來源、圖式）並把 `fromThisRun` 標成
`false`。**讀回工具刻意不自己推一次適用性**：那是某一次 run 的 evidence 決定的，在這裡重推等於對同一個
問題給出第二個答案（AGENT.md §3）。兩種內容共用一個鍵，是為了讓代理不必記兩個欄位名，而
`fromThisRun` 讓它分得出自己讀到的是哪一種。

**條文本體不進 JSON。** 條文是常數、每張圖都一樣，二十幾段全印會把每趟才會變的兩個欄位
（`applicability`、`verdict`）埋掉。回傳的是 `clauseCount` ＋ `clauseCitations`（款目名稱），
條文逐字原文在 [`rules/compartment-review-table.md`](rules/compartment-review-table.md) §2.1 與
`ReviewTableSections`。`lines`（這一節實際印出的行）照樣給，所以要逐字比對的代理還是拿得到。

**摘要那一句寫在 Application。** `ReviewTableSection.SummaryText`
（「一、面積區劃（工具判定）：本案適用；◎區劃面積 共 3 處，皆符合規定→OK」）是唯一一處決定這句話
怎麼寫的地方，MCP 只把它當 `text` 帶出去——句子寫在 Adapter 裡就會變成對「這一節是誰判定的」的第二個
答案。它與 `PrintedLines` 的兩點差別是刻意的：**一律**印適用性（省略「本案適用」會讀成條件沒測過），
且不適用的節**不印**結論（理由同 §6.2.21）。結論有多列時只印第一列（`◎…→…` 那一行）再接
`（另 N 列明細）`，明細本體在 `verdict` 陣列裡。

**欄數設定開給兩邊**（§6.2.23 的 `DocumentationSettings.ReviewTableColumns`）：
`AddDocumentSettingsSchema`／`DocumentSettings` 第十一個參數 `reviewTableColumns`（1～2，預設 2，
範圍寫進 schema），`FireReviewDocumentJson.Settings` 回傳 `reviewTableColumns`，
`DocumentationSettingsEditor` 多一個**下拉**（「雙欄（左一、二節）」／「單欄依序」）而不是數字框——
這個設定只有兩個有意義的值，而每個值都是送審表的一種形狀，使用者不該去記哪個整數對哪一種。
面板欄位因此從十個變十一個（Grid 從 5 列變 6 列，單線圖勾選框移到自己的一列）。

**命名衝突決定不改名。** `Application.Documentation.ReviewTableSection`（送審表的一節）與
`Application.Reviews.ReviewTableSection`（檢討結果表的檢討項目區塊）同名保留，同時 import 兩個
命名空間的檔案用 `using` 別名（目前是 `FireReviewDocumentJson` 與兩個測試檔）。理由：
Documentation 那一個有十個同字首的兄弟型別（`ReviewTableSymbol`、`ReviewTableClause`、
`ReviewTableVerdict`、`ReviewTableApplicability`…），改一個會讓整族名稱不一致，改一族是上百處編輯
換不到任何行為改變；Reviews 那一個則是 `ReviewTable` 自己的區塊，名字本來就對。別名的成本是每個
受影響檔案一行。

**可驗與不可驗。** `SummaryText` 在 `ReviewTableSectionTests` 有三項測試（判定來源與適用性、明細列
計數、不適用的節沒有結論）。`FireReviewDocumentJson`、`FireReviewMcpTools`、
`DocumentationSettingsEditor` 都在外掛專案（參考 Revit API 與 WPF），`Core.Tests` 參考不到，
只能實機或經 MCP 驗證，列入 [checklist](../../verification/checklist.md) V-48。
**注意**：`BuildingRegulationReview.sln` 不含外掛專案 `src/BuildingRegulationReview/`，
`dotnet build BuildingRegulationReview.sln` 不會編到它，要另外
`dotnet build src/BuildingRegulationReview/BuildingRegulationReview.csproj -c Release`。

### 6.3 待定

- ~~摘要列的理由長度上限~~ **已定案**（2026-11-01，見 §6.2.12）：**斷行，不截斷**。寬度上限由
  `DocumentationSettings.LegendWidthLimitMm`（預設＝樣板側欄寬度）決定，超過就斷行、圖例變高；
  `MaxRowLines` 預設 0（不限行數），要截斷才設，截掉時行尾寫 `…（詳見檢討表）`。
- ~~`ReviewSummary` 還沒有圖說專屬的 MCP 工具可讓代理讀到~~ **已做**（2026-11-01，見 §6.2.10）：
  `fire_review_document_check` 回傳整份摘要（總狀態、各檢討項目統計、規則版本、註記、需更新的理由）。
- Revit 端的圖紙組裝（`RevitSheetWriter`、`RevitTitleBlockCatalog`）**已實作**（2026-10-31，見
  §6.2.5）：建立／更新圖紙與視埠、量紙張尺寸後經 `SheetLayoutTemplate.WithMeasuredPaper` 一次帶上
  保留區、讀回既有視埠餵給 `SheetLayout.Arrange` 的 `manualRegions`、把受管理標記寫上圖紙與視埠。
  原本待實測的「`manualRegions` 要傳哪些」**已定案**（2026-10-31）：靠視埠上的位置記錄
  （`ViewportPlacementSignature`）比對上次工具放在哪與現在在哪，對不上的才是人工位置；沒有記錄或
  記錄讀不懂的一律算人工位置。所以不會出現「永遠保留第一次的位置」。
- Revit 端的圖例視圖（`RevitLegendWriter`）**已實作**（2026-10-31，見 §6.2.7），
  **圖說 use case（`FireReviewDocumentModel`）已接上**（2026-11-01，見 §6.2.8），三個 Adapter
  （`RevitSheetWriter`、`RevitTitleBlockCatalog`、`RevitLegendWriter`）因此改為 `public`。
  **入口已全部接上**：面板項目「圖說製作」（2026-11-01，§6.2.9）與 `fire_review_document_*` MCP 工具
  （2026-11-01，§6.2.10）都呼叫同一段 use case。
  **排版預覽視窗已抽成共用**（2026-11-01，見 §6.2.11）：`SheetLayoutPreviewWindow`，第 164 條圖說
  一併改用它。
  **仍待實機驗證**：這 1650 行加上 use case、面板視窗與三個 MCP 工具在實機上一行都還沒被執行過
  （Core 測試驗不到，需要 `Document`）；驗證項已登記 V-38～V-42
  （[checklist](../../verification/checklist.md) §3.1）。
- 圖例的既有內容要由 Adapter 怎麼讀回來（`LegendContent.Of` 的那幾行字與色塊從哪些 Revit 元素來）
  屬 Revit 端，P4-T04 未做（這一輪只做圖紙與視埠，圖例視圖本身的建立與讀回留到 P4-T05）。
  兩邊對不起來的後果只是每次重跑都改寫一次（冪等，不會壞圖），
  但那也等於 Unchanged 永遠不出現，屆時要實測確認。
- ~~圖說的 MCP 工具（原則 1）在 P4-T05 一併設計~~ **已做**（2026-11-01，見 §6.2.10）：
  `fire_review_document_check`、`_document_run`、`_document_get_output`。
- ~~排版預覽視窗要把 `Article164LayoutPreviewWindow` 抽成共用（DESIGN.md §4.1 已標註）~~ **已做**
  （2026-11-01，見 §6.2.11）：共用視窗是 `SheetLayoutPreviewWindow`，舊的 164 專用視窗已刪除。
- ~~`DocumentationSettings` 的欄位 UI 與對應的 MCP 參數~~ **已做**（2026-11-01，見 §6.2.13）：
  八個欄位做成共用的 `DocumentationSettingsEditor`（面板的「圖說設定」`Expander`，預設收合），
  `fire_review_document_check` 與 `_document_run` 開同樣八個參數並回傳本次用的 `settings`，
  `_check` 另回傳 `choices`（圖框與圖例樣板的候選清單）。候選清單由
  `FireReviewDocumentModel.ReadChoices` 單一讀取點提供，面板經 `Post` 在 API context 讀。
  **仍待實機驗證**：欄位與下拉在實機上一行都沒被執行過，驗證項 V-45
  （[checklist](../../verification/checklist.md) §3.1）。

