# Revit 建築防火檢討工具 — 優化功能規格

## 1. 文件資訊

- 文件狀態：Draft v1.1（加入四階段 Task Boundary、Commit、Handoff 與 Session 切換協議）
- 目標平台：Autodesk Revit（實際支援版本由專案設定決定）
- 實作型態：Revit Add-in（C# / .NET，WPF 或等效桌面 UI）
- 主要目的：建立可追溯、可重跑、可出圖的建築防火區劃檢討流程
- 核心原則：模型資料、法規規則、檢討結果與圖說輸出分離；所有自動修改皆可預覽、確認、復原及重跑

## 2. 目標與非目標

### 2.1 目標

1. 由樓層平面視圖建立對應的 Area Plan。
2. 以牆中心線等幾何資訊輔助建立防火區劃，並寫回 Area Boundary 與 Area。
3. 依結構化法規規則檢討區劃面積、構件防火時效及區劃上的門窗。
4. 在模型視圖中標示問題、產生可讀的檢討明細，並建立圖例與圖紙。
5. 保存來源視圖與衍生視圖之間的關聯，使結果能更新而非重複建立。
6. 對每項結果保存依據、證據、時間與模型版本，支援人工覆核。

### 2.2 非目標

- 不以自由文字直接推論法規結果；規則必須先轉換為有版本的結構化規則。
- 不在未確認的情況下自動修改原始牆、柱、梁、樓板、門或窗。
- 不保證僅靠牆中心線可正確辨識所有區劃；幾何異常必須交由使用者修正或確認。
- 第一版不處理跨專案自動同步、雲端多人同時編輯與中央模型排程執行。

## 3. Revit 概念與實作修正

| 原始稱呼／需求 | 規格化定義 |
| --- | --- |
| Area Plan Type | 使用 `Area Scheme`。使用者選擇 Area Scheme 與來源 Floor Plan；系統建立相對應 Area Plan。 |
| Drafting View 的 Area Boundary | Drafting View 中建立的是 Detail Curve 複本，用於出圖或參考；真正的 Area Boundary 只寫入 Area Plan。 |
| 覆蓋 Area Boundary | 僅刪除本工具擁有且屬於目前工作包的 Boundary；不得刪除使用者或其他工具建立的線。 |
| Legend 自動表格 | 優先以可控的文字、Detail Component、Filled Region 或 Schedule/Key Schedule 組成。若目標 Revit API 無法完整控制 Legend Component，使用預先配置的 Legend Template 再更新其可編輯內容。 |
| 防火時效欄位 | 採 Shared Parameter，綁定至指定 Category 的 Type；避免只建立不可跨專案辨識的 Project Parameter。 |
| 防火門窗 bool | 建議使用可稽核的列舉文字參數（例如 `未設定／是／否／不適用`），而非只能表達 True/False 的布林值。 |

## 4. 使用者角色

- 建築設計者：建立區劃、修正幾何、執行檢討及出圖。
- 法規維護者：維護規則版本、適用條件、條文依據及優先順序。
- BIM 管理者：設定 Shared Parameter、命名規則、樣板、圖紙與權限。
- 覆核者：查看結果、證據與例外，執行人工確認或覆寫。

## 5. 整體架構

### 5.1 模組

1. **Project Setup**：版本、Area Scheme、參數、樣板與命名設定。
2. **View Package Manager**：管理來源 Floor Plan、Area Plan、Drafting View、Legend、Sheet 的一對一工作包關聯。
3. **Geometry Extraction**：取得牆中心線、柱輪廓、連接關係與視圖範圍。
4. **Region Editor**：在獨立編輯畫布顯示線網、Region、選取狀態與錯誤。
5. **Model Writer**：經使用者確認後，使用 Revit Transaction 寫入 Boundary、Area、參數與視圖元素。
6. **Rule Engine**：載入有版本的法規規則，判定適用條件、需求值與結果。
7. **Evidence Engine**：保存實際值、規定值、條文、元素 UniqueId、幾何與錯誤原因。
8. **Visualization**：建立 Filled Region、視圖 Override、文字與圖例。
9. **Documentation**：建立或更新 Legend、Sheet、Viewport 與檢討摘要。
10. **Persistence & Audit**：保存工作包、工具生成元素、檢討紀錄及人工覆寫。

### 5.2 分層

- UI 層：Wizard、檢討表、Region Editor、差異預覽與錯誤訊息。
- Application 層：四階段 Use Case、工作包狀態機、Transaction 協調。
- Domain 層：區劃、構件需求、開口需求、法規判定與檢討結果；不得依賴 Revit UI。
- Infrastructure 層：Revit API Adapter、規則資料來源、Extensible Storage／DataStorage、日誌與輸出。

## 6. 工作包資料模型

每個來源 Floor Plan 建立一個 `ReviewPackage`，其永久識別不可依賴視圖名稱。

```yaml
ReviewPackage:
  packageId: uuid
  schemaVersion: string
  sourceFloorPlanUniqueId: string
  levelUniqueId: string
  areaSchemeUniqueId: string
  areaPlanUniqueId: string?
  draftingViewUniqueId: string?
  legendViewUniqueIds: [string]
  sheetUniqueId: string?
  generatedElementUniqueIds: [string]
  boundaryRevision: integer
  ruleSetId: string?
  ruleSetVersion: string?
  lastReviewRunId: string?
  status: Setup | BoundaryDraft | Ready | Reviewed | Documented | Stale | Error
  updatedAtUtc: datetime
```

關聯資料應存於 Revit `DataStorage + Extensible Storage`；必要的 Package ID 同步寫到工具所建立元素，以支援追蹤、更新與安全刪除。外部 JSON 僅作匯出、除錯或備份，不作唯一真實來源。

## 7. UI、階段與 Agent 執行流程

主介面採四步驟導引，同時提供「專案設定」「規則版本」「執行紀錄」入口：

1. 建立視圖
2. 建立區劃範圍
3. 開始檢討
4. 製作圖說

每一步顯示 `未開始／進行中／完成／需更新／錯誤`。上游資料改變時，下游狀態必須標示為 `需更新`，不可沿用過期結果。

> **2026-10-30 註**：本節的 Phase／Task／Handoff 協議是防火檢討 Phase 1～3 開發時的流程，紀錄已移至 `history/`。
> 之後的開發（含 Phase 4）改依根目錄 [`AGENT.md`](../../../AGENT.md)：一個功能一個分支、subagent code review＋MCP 驗證。

### 7.1 四階段執行限制

- 一次執行只允許選擇一個 Phase；不得在同一次執行自動跨越 Phase。
- Phase 內拆成多個有順序的 Task。每個新 Session 只負責一個 Task Boundary 內的工作。
- Agent 達成目前 Task 的 Exit Criteria 後，必須依序執行：驗證、更新進度、建立 Git commit、寫入 handoff、發出 `NEW_SESSION` 事件。
- Session Manager 收到事件後開啟乾淨 Session，載入 SPEC、Phase 狀態與 handoff，接續同一 Phase 的下一個 Task。
- 當 Phase 最後一個 Task 完成時，Agent 建立 Phase 完成 commit 與 handoff，發出 `PHASE_COMPLETE` 並停止。不得自行開始下一 Phase。
- 下一 Phase 必須由使用者或 Orchestrator 明確啟動。
- Task 未達 Exit Criteria、測試失敗、需求需決策或存在阻斷問題時，不得宣告 Boundary 完成或建立虛假的完成 commit；改發出 `BLOCKED`。

### 7.2 Task Boundary 定義

每個 Task 必須標示以下欄位：

| 欄位 | 說明 |
| --- | --- |
| Task ID | 穩定識別，例如 `P2-T03`。 |
| Goal | 此 Session 唯一主要目標。 |
| In Scope | 允許修改的模組、檔案與行為。 |
| Out of Scope | 明確禁止順手實作的後續功能。 |
| Inputs | 開始前必須存在的程式、設定、決策或前一份 handoff。 |
| Deliverables | 本 Task 必須產生的程式碼、測試、文件或資料。 |
| Verification | 必須執行的 build、test、lint 或 Revit 手動驗證。 |
| Exit Criteria | 可安全 commit 與交棒的客觀條件。 |
| Next Task | 同一 Phase 的下一個 Task ID；最後一項填 `PHASE_COMPLETE`。 |

禁止只以 token 數、對話長度或「看起來差不多完成」作為 Boundary。若 Task 過大，Agent可在修改程式前提出拆分，但須更新 SPEC／Phase Plan 並保存新的 Task ID，不可在執行途中私自擴大範圍。

### 7.3 Boundary Commit 協議

1. 確認目前分支與 `git status`；不得覆蓋或納入不屬於本 Task 的既有變更。
2. 僅 stage 本 Task 允許範圍內的檔案，禁止 `git add .`。
3. 執行 Task 指定的 Verification，保存命令與結果摘要。
4. 更新 `docs/tools/fire-review/history/phase-state.yaml` 與 `docs/tools/fire-review/history/HANDOFF.md`。
5. 建立 commit：`feat(fire-review): [P{phase}-T{task}] <summary>`；純測試、修正或文件可用 `test`、`fix`、`docs`。
6. 取得 commit SHA，補入 handoff。若因此修改 handoff，使用同一 Task 的第二個 `docs` commit；不得 amend 已由其他 Agent 取得的 commit。
7. 不自動 push、merge、rebase、reset 或切換分支，除非 Orchestrator 另有明確授權。

若工作目錄包含使用者或其他 Agent 的未提交變更且無法安全分離，發出 `BLOCKED_DIRTY_WORKTREE`，不得把那些變更包入本次 commit。

### 7.4 Handoff 格式

`docs/tools/fire-review/history/HANDOFF.md` 每次覆寫為最新交棒內容，Git 歷史保留先前版本：

```markdown
# Agent Handoff
- Phase: P2
- Completed Task: P2-T03
- Next Task: P2-T04
- Status: READY_FOR_NEW_SESSION
- Commit: <sha>
- Spec Version: <version or commit>

## Completed
## Changed Files
## Decisions and Assumptions
## Verification Results
## Known Issues / Risks
## Exact Next Steps
## Do Not Do
```

`docs/tools/fire-review/history/phase-state.yaml` 為機器可讀狀態：

```yaml
workflow: fire-review-addon
activePhase: P2
completedTask: P2-T03
nextTask: P2-T04
status: ready_for_new_session
commit: <sha>
updatedAtUtc: <iso-8601>
```

### 7.5 Session Manager 介面

Agent 完成 commit 與 handoff 後，輸出單一 JSON 事件；外層 CLI Hook、Agent-HQ 或其他 Orchestrator 負責真的建立新 Session：

```json
{
  "event": "NEW_SESSION",
  "phase": "P2",
  "completedTask": "P2-T03",
  "nextTask": "P2-T04",
  "commit": "<sha>",
  "handoffPath": "docs/tools/fire-review/history/HANDOFF.md"
}
```

新 Session 的啟動內容只需包含：system/developer instructions、目前 SPEC、`phase-state.yaml`、`HANDOFF.md`、指定 Phase／Task，以及必要程式碼。不得把完整舊對話當成主要交接方式。

若下一項是 `PHASE_COMPLETE`，事件改為：

```json
{
  "event": "PHASE_COMPLETE",
  "phase": "P2",
  "commit": "<sha>",
  "handoffPath": "docs/tools/fire-review/history/HANDOFF.md"
}
```

Session Manager 此時不得建立下一階段 Session。

### 7.6 新 Session 啟動檢查

新 Agent 必須在修改前完成：

1. 讀取完整 SPEC 中的共通規則、目前 Phase 與指定 Task。
2. 讀取 `phase-state.yaml` 與 `HANDOFF.md`。
3. 確認目前 `HEAD` 等於 handoff 記載的 commit，或解釋可接受的差異。
4. 檢查前一 Task 的 Deliverables 與 Verification 證據確實存在。
5. 僅執行 `nextTask`；不得重做已完成 Task 或提前進入後續 Task。

## 8. 共通前置設定（納入 Phase 1）

### 8.1 設定項目

- Revit 支援版本與專案單位。
- Area Scheme。
- 防火時效 Shared Parameter Definition、名稱、GUID、Category Binding 與資料型態。
- 防火開口屬性 Shared Parameter Definition，建議值為 `未設定／是／否／不適用`。
- 規則集與版本。
- Area Color Scheme 名稱及配色策略。
- Area Boundary、問題標註、圖例、圖紙及視埠的命名規則。
- Blank Legend、Title Block、View Template 等樣板。
- 幾何容差：端點吸附、延伸上限、最短線段、最小 Region 面積。

### 8.2 參數建立

「檢查／建立參數」先產生差異預覽，列出缺少的 Definition、Binding、Category、型別與 GUID 衝突。經確認後才建立或補綁。既有同名但 GUID 或型別不符時禁止直接覆蓋，顯示修正指引。

#### 8.2.1 實作：「防火參數一鍵建立」

檢討面板 › 建築防火檢討 › `1. 參數一鍵建立`（`FireReviewParameterSetupCommand.Run`）。模式對話框先顯示差異
預覽，按「建立並綁定」才在**一個交易**裡建立與補綁。

- **要建哪些參數不另外手寫一份**：`FireReviewParameterCatalog` 由 `ReviewInputSources.All`（檢討真正會
  讀的來源）推出清單，同一個名稱在多個欄位下的**類別取聯集**——`防火檢討_設計防火時效` 既答主要構造的
  第70條、也答管道間維修門的第79條之2第1項，兩邊的類別都要綁到。規則日後新增輸入欄位時，這個功能會
  自動跟著建立它；只差在 catalog 要補上它的 GUID 與說明，沒補會讓 `FireReviewParameterCatalogTests`
  直接失敗，不會靜靜漏掉。
- **另外兩個不是檢討讀的**：`結構材料` 與 `防火被覆厚度` 也一起建，否則「防火參數批次設定」面板無法依
  第71～73條推定時效。不在清單裡的只有 `防火檢討_法規要求防火時效`（主檔 …000a，保留給回寫）。
- **定義來源是外掛部署的共用參數主檔** `Data\fire-review-shared-params.txt`（由
  `assets/SharedParameters/fire-review-shared-params.txt` 複製），不在程式裡另造一份定義。查定義一律
  **以 GUID**（純 ASCII，不受代碼頁影響），查到之後才核對中文名稱：名稱對不上就是 Windows 的 ANSI
  代碼頁不是 Big5／cp950，回報編碼問題而不是綁出一批亂碼參數。
- **四種狀態**（`FireReviewParameterSetupPlanner`）：已綁定（不動）、將建立、將補綁類別（只加類別，
  既有值不受影響）、衝突。衝突涵蓋同名但非共用參數、GUID 不同、資料型別不同、實體／類型不同，一律
  **不覆蓋**，只給「先到管理 > 專案參數移除，再按一次」的修正指引——Revit 不允許同名的兩個專案參數並存，
  換掉一個等於先移除舊的，原本填在上面的值會跟著消失（主檔頭記的 …0009 → …000d 那次就是這樣）。
- 部分失敗時仍提交成功的那些，並逐項說明沒成功的是哪一個、為什麼；一項都沒成功則回滾，模型完全不動。
- 前置檢查的「修正方式」文字（§11.1）已改為先指向這個按鈕，手動路徑仍保留。
- **一個 host 的每一個內建類別都綁到才算綁好**：柱是兩個內建類別（建築柱 `OST_Columns`、結構柱
  `OST_StructuralColumns`），只綁到其中一個要判「將補綁類別」而不是「已綁定」，否則使用者永遠補不上
  另一半，而檢討在那一半的型別上一律答資料不足。
- **`ReInsert` 之前會再核對一次定義**（GUID、資料型別、實體／類型）。預覽是先算好的、動手是後來的事，
  「絕不覆蓋定義不符的參數」必須是動手那一刻的結構保證，不能只靠呼叫端剛好先跑過 planner。同名多筆時
  一律判衝突，連相符的那一筆也不動——挑哪一筆取決於 Revit 的列舉順序，不是一個決定。
- `結構材料`／`防火被覆厚度` 也綁到**梁與帷幕嵌板**：梁綁是因為批次面板的「缺少參數」提示看的是
  `CarriesMaterial`（非開口一律為真），不綁會讓每一列梁都掛著一個永遠填不掉的提示；帷幕嵌板綁是因為
  實心嵌板的時效要由厚度加材料推定（決議 16）。梁的推定本身仍不適用（第71～73條的「樑」款未設尺寸門檻）。
  主檔這兩個參數的 DESCRIPTION 已同步改寫，`防火檢討_設計防火時效` 原本寫的「梁不適用」也一併修正。
- **2026-10-04 實機驗證完成**（Revit 2024，驗證清單 V-22／第 1 輪）：建立 16 個參數、回讀綁定、補綁不清值、
  衝突不覆蓋、共用參數檔路徑還原、`結構材料` 未與內建參數撞名、柱只綁一半判「將補綁類別」皆通過。
  僅整體確認、未留逐字原文；非 Big5 代碼頁的「整批失敗並說明原因」分支未在實機走到。

## 9. Phase 1：建立視圖

### 9.0 Phase 1 任務邊界

| Task ID | Goal | In Scope / Deliverables | Verification / Exit Criteria | Next |
| --- | --- | --- | --- | --- |
| P1-T01 | 建立外掛骨架與共通 Domain Contract | Solution、Revit 版本適配層、DI／模組邊界、Result/Error 型別；不實作視圖建立 | Solution 可 build，核心測試可執行，架構決策有文件 | P1-T02 |
| P1-T02 | 建立專案設定與 Shared Parameter 檢查 | 第 8 節設定模型、GUID／Binding 驗證、差異預覽；不實際建立 Area Plan | 單元測試涵蓋缺參數、同名異 GUID、錯誤型別；Revit 測試模型能完成 dry-run | P1-T03 |
| P1-T03 | 建立 ReviewPackage 持久化 | DataStorage + Extensible Storage Schema、Repository、schemaVersion 與遷移測試 | 建立、讀取、更新後 ID 穩定；重新開啟模型仍可讀 | P1-T04 |
| P1-T04 | 實作來源視圖與 Area Scheme 選擇 UI | Floor Plan 篩選、多選、Area Scheme、Template、Crop 策略、輸入驗證 | UI 狀態與輸入驗證測試完成，不建立模型元素 | P1-T05 |
| P1-T05 | 實作 Area Plan 建立／更新服務 | 重複偵測、Area Plan 建立、可寫入 Crop／Scope Box／Template 設定、Transaction | Revit 整合測試證明重跑不新增重複視圖，失敗可 Rollback | P1-T06 |
| P1-T06 | 整合 Phase 1、驗收與使用說明 | 串接 UI、服務、進度、錯誤與日誌；完成第 9.4 節驗收 | Phase 1 驗收全數通過，建立完成 handoff；不得開始 Phase 2 | PHASE_COMPLETE |

### 9.1 輸入

- 一個或多個非 Template 的 Floor Plan。
- Area Scheme。
- Area Plan View Template（選填）。
- Crop 設定：複製來源／使用 Template／不設定。

### 9.2 流程

1. 檢查來源視圖、Level 與 Area Scheme。
2. 搜尋是否已有相同 `sourceFloorPlan + areaScheme` 的工作包。
3. 若已有 Area Plan，提供「開啟」「更新設定」；不得再建立重複視圖。
4. 建立 Area Plan，套用 View Template，複製可寫入的 CropBox、CropBoxActive、CropBoxVisible 與 Scope Box 設定。
5. 建立並保存 ReviewPackage。

### 9.3 Area and Volume Computations

按鈕開啟 Revit 原生設定頁（若 API／版本允許）；否則導引使用者至正確位置，不模擬未公開 API 操作。設定值在執行面積檢討前須再次驗證。

### 9.4 驗收

- 每個來源視圖與 Area Scheme 最多一個受管理的 Area Plan。
- 重新執行不產生重複視圖。
- 無法複製的視圖設定會列入警告，不造成整批失敗。

## 10. Phase 2：建立區劃範圍

### 10.0 Phase 2 任務邊界

| Task ID | Goal | In Scope / Deliverables | Verification / Exit Criteria | Next |
| --- | --- | --- | --- | --- |
| P2-T01 | 定義純資料 2D 幾何模型與擷取介面 | Segment、Loop、Region、SourceRef、座標與容差 Contract；不做 UI／Revit 寫回 | 幾何資料可序列化，單位與座標轉換測試通過 | P2-T02 |
| P2-T02 | 實作 Revit 幾何擷取 Adapter | 牆 Location Curve、柱輪廓、Crop／Scope、來源 UniqueId、選用 Link 讀取策略 | 固定測試模型輸出穩定，可追溯來源元素 | P2-T03 |
| P2-T03 | 實作線網正規化與修復 | 去重、交點分割、吸附、受限延伸、共線合併、修復紀錄 | 正常、短缺口、超容差、自交案例測試通過 | P2-T04 |
| P2-T04 | 實作閉環與 Region 求解 | 閉環、孔洞、MultiPolygon、鄰接關係、草算面積 | 幾何 golden tests 通過；歧義案例輸出錯誤而非猜測 | P2-T05 |
| P2-T05 | 實作 Region Editor 基礎互動 | 顯示、縮放、選取、左右鍵增減、建立／刪除、名稱、顏色 | UI 測試或可重現手動測試清單通過 | P2-T06 |
| P2-T06 | 完成 Editor 狀態與差異預覽 | Undo/Redo、唯一歸屬、非連通警告、未套用提示、Add/Update/Delete Preview | 狀態回放穩定，差異只涵蓋目前 Package | P2-T07 |
| P2-T07 | 實作 Area Plan 寫回 | 工具擁有權標記、Boundary／Area 冪等建立更新、安全刪除、TransactionGroup | 三次重跑元素數量不增加；不刪除人工元素；失敗 Rollback | P2-T08 |
| P2-T08 | 實作 Color Scheme 與 Drafting View 輸出 | 可用 API 路徑、Template fallback、Detail Curve 複本與命名更新 | 重跑不重複，API 不支援時產生明確人工處理項 | P2-T09 |
| P2-T09 | 整合 Phase 2 與驗收 | 串接抽取、編輯、預覽、寫回、狀態失效與日誌 | 第 10.6 節及相關驗收模型全數通過；不得開始 Phase 3 | PHASE_COMPLETE |

### 10.1 幾何提取

預設範圍為所選 Area Plan 的 Level、Crop／Scope Box 與可見模型。可設定納入：

- Wall Location Curve（中心線、核心中心線或指定策略）。
- 柱的平面 Bounding/輪廓，用於判斷遮斷與補線。
- Linked Model（第一版可設為唯讀參考，寫入仍發生於 Host）。
- 使用者指定的防火區劃輔助線。
- 本樓層的房間分隔線（Room Separation Lines）。挑空沒有牆圍著，其區劃邊界由房間分隔線界定；僅讀 Host，且依 Area Plan 可見性過濾；視圖隱藏「線 > <房間分隔>」子品類時列入警告，不默默略過。房間分隔線多鎖點在牆面，其懸空端點可沿原方向延伸至多 300 mm 接上**牆中心線**（只接牆，不接其他分隔線；一般延伸容差不變），並記入修復紀錄。
  **2026-10-04 實機驗證完成**（驗證清單 V-25／第 2 輪）：延伸接上、隱藏子品類警告、超過 300 mm 不接、雙牆不誤接皆如預期；整體確認，未附逐字原文。

幾何處理須先轉換為一致的 2D 平面座標，並保留來源 Element UniqueId。

### 10.2 線網修復

依序執行：去除重複線、分割交點、端點吸附、短缺口延伸、共線合併、閉環偵測。不得無限制自動 Fillet。每個修復需保存原始幾何、修復方式與距離；超出容差者標示為錯誤並交由使用者處理。

### 10.3 Region Editor

- 平移、縮放、框選、顯示來源元素。
- 左鍵加入 Region，右鍵移除 Region。
- 支援建立、選取、重新命名、改色、刪除區劃草稿。
- 一個 Region 同一時間只能屬於一個區劃。
- 合併後區劃允許為 MultiPolygon，但需顯示是否連通；預設禁止不連通區塊合併，除非使用者明確確認。
- 顯示區劃名稱、草算面積、孔洞與未閉合錯誤。
- 支援 Undo/Redo；離開前提示未套用變更。

### 10.4 套用前差異預覽

列出將新增、更新、刪除的 Area Boundary、Area、Detail Curve 與標註。刪除範圍只限相同 Package ID 的工具生成元素。

### 10.5 寫回 Revit

1. 在 Area Plan 建立／更新 Area Boundary Line。
2. 在各閉合區劃內建立／更新 Area，寫入區劃 ID、名稱及必要分類參數。
3. 更新或建立 Area Color Scheme Entry；若 API 版本不支援完整編輯，套用預先配置方案並列出需人工處理項。
4. 建立／更新 Drafting View，以 Detail Curve 複製區劃單線圖。
5. Drafting View 命名預設為 `{AreaScheme}_{SourceFloorPlan}_防火區劃`，並用唯一識別防止名稱變更造成失聯。

所有寫入使用 `TransactionGroup`。發生致命錯誤時整組 Rollback；局部錯誤可由使用者選擇略過，但須寫入日誌。

### 10.6 驗收

- 同一份草稿重複套用不會累加線、Area 或 Drafting View。
- 工具不刪除未受管理的元素。
- 面積與 Revit Area 的差異超過容許值時，禁止進入 Ready，並指出可能的邊界問題。
- 所有區劃均可由 Package ID 與 Zone ID 追溯。

## 11. Phase 3：開始檢討

### 11.0 Phase 3 任務邊界

| Task ID | Goal | In Scope / Deliverables | Verification / Exit Criteria | Next |
| --- | --- | --- | --- | --- |
| P3-T01 | 定義規則與結果 Schema | Rule、RuleSet、ReviewRun、ReviewResult、六態狀態、schema 驗證 | 有效／無效規則 fixture 與序列化測試通過 | P3-T02 |
| P3-T02 | 實作受限規則引擎 | 白名單欄位、Expression DSL、優先序、豁免、單位與衝突偵測 | 禁止任意程式碼；邊界值、衝突、缺資料測試通過 | P3-T03 |
| P3-T03 | 實作候選元素與空間關係解析 | 區劃、邊界牆、相交構件、Hosted 開口、來源證據 | 固定模型的候選集合可重現；歧義回傳 ManualReview | P3-T04 |
| P3-T04 | 實作區劃面積檢討 | 適用條件、Revit Area、幾何交叉驗證、要求值與證據 | 等於上限、超限、缺輸入與豁免測試通過 | P3-T05 |
| P3-T05 | 實作構件防火時效檢討 | Required／Provided 分離、Type 彙總、缺值與格式錯誤 | 各 Category 與邊界值測試通過，不覆寫 Provided 值 | P3-T06 |
| P3-T06 | 實作門窗防火保護檢討 | 適用性、Hosted Door/Window；幕牆／非 Hosted 依 MVP 政策 | 是／否／未設定／不適用結果與證據正確 | P3-T07 |
| P3-T07 | 實作結果持久化與失效 | Run ID、規則版本、元素證據、模型變更 Stale、人工覆寫稽核 | 重開模型可讀；模型／規則變更能使結果失效 | P3-T08 |
| P3-T08 | 實作視圖標示與檢討表 | 專用檢討 View、Filled Region、Override、定位、條文與統計 | 只更新目前 Run 管理元素，六態彙總規則正確 | P3-T09 |
| P3-T09 | 整合 Phase 3 與驗收 | 前置檢查、三類檢討、取消／Rollback、日誌與效能 | 第 11 節及相關驗收模型全數通過；不得開始 Phase 4 | PHASE_COMPLETE |

### 11.1 前置檢查

- 工作包為 Ready，且 Area／Boundary 未過期。
- 規則集存在且版本已鎖定。
- Area Scheme、專案單位、Phase、Design Option、Link 狀態符合設定。
- 必要參數存在且可讀。
- 來源元素與區劃空間關係可解析。

任一關鍵條件不成立時停止檢討並列出修正方式。

### 11.2 規則資料模型

```yaml
Rule:
  ruleId: string
  version: string
  category: CompartmentArea | FireResistance | OpeningProtection
  legalReference: string
  effectiveDate: date
  jurisdiction: string
  priority: integer
  appliesWhen: expression
  requiredValue: expression
  exemptions: [expression]
  evidenceFields: [string]
  severity: Error | Warning | Info
```

規則運算採白名單欄位與受限 Expression DSL，不執行任意程式碼。所有單位進入 Domain 層前轉成明確單位值。

### 11.3 結果模型

每個檢查項目結果為：`未檢討／符合／未符合／資料不足／不適用／人工覆核`，不可將資料不足誤判為未符合。

```yaml
ReviewResult:
  resultId: uuid
  runId: uuid
  packageId: uuid
  checkType: string
  subjectUniqueIds: [string]
  zoneId: string?
  status: NotRun | Pass | Fail | InsufficientData | NotApplicable | ManualReview
  actualValue: object?
  requiredValue: object?
  ruleId: string
  ruleVersion: string
  legalReference: string
  message: string
  evidence: object
  reviewedBy: string?
  reviewedAtUtc: datetime?
```

### 11.4 防火區劃面積

1. 依區劃用途、樓層、構造、灑水設備等規則輸入判斷適用規定。
2. 取得 Revit Area 作為主要實際值，幾何草算作為交叉驗證。
3. 比較實際值與規定上限，保存計算過程與條文。
4. 未符合區劃於檢討用 View 建立紅色 Filled Region；標註元素須含 Package ID、Run ID、Zone ID。
5. 符合、未符合、資料不足均顯示於檢討表。

### 11.5 柱、梁、牆、樓板防火時效

1. 取得與區劃相交、構成邊界或依規則需檢查的構件集合；不同類別的空間關係策略須可設定。
2. 由規則引擎算出「要求防火時效」。
3. 讀取所選 Type Parameter 作為「設計／認證防火時效」。規則要求值不得直接覆寫設計值。
4. 若需要寫回計算結果，使用獨立參數，例如 `防火檢討_法規要求防火時效`；原設計值使用 `防火檢討_設計防火時效`。
5. `Provided >= Required` 為符合；缺值、格式錯誤或複合構造無法判定為資料不足／人工覆核。
6. 未符合元素在專用檢討 View 使用 By Element Override 紅色標示；保存原視圖狀態與本工具覆寫的元素集合。
7. 生成材料／牆體防火時效圖例。圖例內容按 Type 彙總，不為每個 Instance 重複列出。

### 11.6 防火門窗

1. 以區劃邊界牆及其 Hosted Door/Window 為主要候選；對非 Hosted、幕牆嵌板、Link 元素與幾何相交案例採獨立策略。
2. 先判斷該開口是否依法需要防火保護，再檢查 `ProvidedFireProtection`，不得只要位於邊界就一律要求 True。
3. `是` 且滿足要求為符合；`否` 為未符合；`未設定` 為資料不足；`不適用` 仍須保存適用性證據。
   `ProvidedFireProtection` 來源為門／窗／帷幕嵌板**類型**上的是非（YESNO）共享參數
   `防火檢討_設計防火保護`——是不是防火門窗是型號的性質，勾一次即代表該型號的所有實體。
   Revit 的是非參數在介面上無法區分「未勾選」與「從未設定」，故此項的「未設定」專指
   **參數未綁定到該類別**；已綁定而未勾選視為 `否`（未符合）。若不如此，任何模型都無法表達
   「這個型號不是防火門窗」，所有開口將永遠停在待確認。此為第 11.3 節「不可將資料不足誤判為
   未符合」在是非參數上的界定，不是放寬：未綁定參數仍然是資料不足。
4. 未符合元素在專用檢討 View 以紅色 Override 標示。

### 11.7 檢討表

| 項目 | 狀態 | 統計 | 操作 |
| --- | --- | --- | --- |
| 防火區劃面積 | 六態結果 | Pass／Fail／Unknown 數量 | 展開、定位、顯示條文 |
| 構件防火時效 | 六態結果 | 依類別與 Type 統計 | 展開、選取元素、人工覆核 |
| 防火門窗 | 六態結果 | 依門／窗／幕牆統計 | 展開、選取元素、人工覆核 |

總狀態規則：任何 Fail 則為未符合；無 Fail 但有資料不足或人工覆核則為待確認；其餘檢查皆 Pass／NotApplicable 才可顯示符合。

#### 11.7.1 檢討表的呈現規則

檢討表與展開後的明細是給人看的，不是傾印內部識別碼。凡要顯示給使用者的內容一律遵守下列規則
（實作於 `ReviewElementReference`、`ReviewValueText`、`ReviewFieldText`、`ReviewEntryReport`）：

1. **元素一律以 Revit 元素編號（ElementId）稱呼**，不顯示 UniqueId。編號由 UniqueId 末段十六進位
   還原，使用者可直接貼進 Revit 的「依 ID 選取」。純 GUID（例如區劃編號）不是 UniqueId，原樣顯示。
   清單過長時只列前 12 筆，但一定寫出總數。
2. **數值以條文的單位呈現**：面積 `㎡`、長度 `m`、時效 `分鐘`、計數 `個`，四位小數（足以顯示與
   900 mm 但書差一公釐的差距，也足以吃掉浮點雜訊）。`ReviewValue.ToString()` 是儲存與比對用的
   往返文字，不因此改動。
3. **證據欄位一律有中文名稱**：規則欄位取自 `RuleFieldCatalog` 的描述，檢查自己記錄的欄位
   （`source.*`、`provided.*`、`area.*` 等）另有對照表。不認得的欄位原樣顯示而不是隱藏——新檢查的
   證據當天就要看得到。
4. **證據值中的列舉名稱、欄位名稱與 UniqueId 一律翻成中文或元素編號**（例如 `provided.kind =
   Missing` 顯示為「設計值讀取結果：參數未填寫」）。原因說明（`message`）同樣處理。
5. **明細依閱讀順序分段**：檢討對象 → 檢討結果（狀態、原因說明、實際值、要求值、條文）→ 人工覆寫
   → 判定依據 → 相關元素 → 量測設定 → 規則來源。規則編號與版本排在最後，因為那是最後才會問的事。
   標題已寫過的欄位不在證據裡重複。

**2026-10-05 實機驗證完成**（驗證清單 V-20／第 4 輪）：上述呈現規則在檢討視窗中皆如預期，長列折行不需備案；整體確認，未附逐字原文。

#### 11.7.2 檢討表的篩選

一層樓的檢討動輒數百列，但使用者一次只處理一種問題。檢討表上方有一列篩選條件
（實作於 `ReviewTableFilter`、`ReviewTableView`，WPF 只負責接線）：

| 條件 | 值 | 說明 |
| --- | --- | --- |
| 狀態 | 未符合／待確認／符合／不適用 | 四個核取方塊，預設全開。與統計欄的四個數字同一套定義（`ReviewStatusBand`），`待確認` 一律是資料不足＋人工覆核＋未檢討 |
| 只看需更新 | 開／關 | 只留下模型或規則集變動後失效的列（§13.1） |
| 檢討項目 | 全部或單一 | 下拉選單，項目就是 §11.7 的六列 |
| 搜尋 | 自由文字 | 比對元素編號、UniqueId、類型名稱、區劃名稱與編號、檢討圖號、條文、規則編號與完整原因說明 |

規則：

1. **篩選只決定哪幾列在畫面上，不重算任何統計**。每一列標題的狀態與統計始終是該列全部結果的數字；
   當篩選藏起其中一部分，標題後面另外加上「顯示 3／12」，不是把統計改小。
2. **搜尋比對的是完整原因說明**，不是檢討表上被截短到 60 字的那一段；元素則是**每一個**主體都可搜尋
   （以元素編號與 UniqueId 兩種寫法），不是只有列上寫出來的第一個。
3. **空白分隔的詞必須全部命中**（AND），大小寫不分。
4. **四個狀態全不勾等同全勾**：清空條件顯示全部，而不是顯示空白畫面。
5. **篩選中時，群組自動展開**——使用者按下篩選就是要看到列，不是看到收合的標題。
6. **沒有結果的檢討項目列，只在篩選中時隱藏**。未篩選時六列一定都在（空列讀作「未檢討」，那正是
   一個沒有帷幕牆的工作包的真實狀態）。
7. **重建樹時保留選取**：篩選後若原本選取的列仍在畫面上，選取與右側明細不會被清掉。
8. 篩選是純顯示行為：不寫入模型、不影響檢討結果、不影響標示與匯出。

**2026-10-05 實機驗證完成**（驗證清單 V-21／第 4 輪）：篩選列 8 項操作皆如預期；整體確認，未附逐字原文。

### 11.8 人工覆寫

人工覆寫需輸入原因，可附註解；保存操作者、時間、原始結果與覆寫結果。模型或規則版本變更後，覆寫不得無條件沿用，狀態改為需重新確認。

## 12. Phase 4：製作圖說

### 12.0 Phase 4 任務邊界

| Task ID | Goal | In Scope / Deliverables | Verification / Exit Criteria | Next |
| --- | --- | --- | --- | --- |
| P4-T01 | 定義圖說資料模型與版面配置 | 摘要 Row、Legend Model、Sheet Layout、Viewport Slot、樣板設定 | 設定 schema 與版面碰撞測試通過 | P4-T02 |
| P4-T02 | 實作區劃檢討摘要 | 名稱、實際值、規定值、狀態、條文、單位與精度 | 六態輸出完整，不產生只有 `ok` 的不可追溯文字 | P4-T03 |
| P4-T03 | 實作防火時效與狀態圖例 | Type 彙總、色彩說明、規則版本、時間；Legend Template fallback | 重跑更新既有內容，不重複建立；fallback 有明確警告 | P4-T04 |
| P4-T04 | 實作 Sheet 與 Viewport 編排 | Title Block、視圖放置、座標、碰撞、保留人工位置、重新排版選項 | 重跑不新增重複 Sheet；碰撞／不可放置錯誤可操作 | P4-T05 |
| P4-T05 | 實作過期防護與批次更新 | Stale 阻擋、Package 選擇、預覽、進度、取消與結果摘要 | 過期結果不能成正式圖說；批次局部失敗可追蹤 | P4-T3R |
| P4-T3R | 檢討表改為送審版面（P4-T03 內容的退回重做） | 七節檢討表資料模型、現行條文表、圖式樣本、結論行彙總、雙欄版面；`ReviewLegendModel`／`ReviewLegend` 重做，`Draw`／`RevitLegendWriter` 擴充 | 七節全印且不適用的節有理由；條文逐字為現行條文；人工節不印判定字樣；重跑更新不重複建立 | P4-T06 |
| P4-T06 | Phase 4 全流程與最終驗收 | 完成圖說、文件、安裝／操作說明、完整回歸與效能測試 | 第 12.4、16、18 節全數通過，建立最終 handoff | PHASE_COMPLETE |

**進度**

| Task | 狀態 | 說明 |
| --- | --- | --- |
| P4-T01 | 完成（2026-10-31） | `Application/Documentation`：`SheetRegion`、`SheetLayoutTemplate`、`SheetSlotRequest`／`ViewportSlot`、`SheetLayoutIssue`、`SheetLayout`、`ReviewSummaryRow`、`ReviewLegendModel`、`DocumentationSettings`。設定 schema 與版面碰撞測試 106 項全數通過（`tests/.../Documentation/`）。2026-10-31 的 code review（subagent）找到並修掉四項：`WithReportedIssues` 重複累加衍生問題、`WithSlotMovedTo` 遺失 Adapter 回報的問題、人工移動過的視埠不參與欄位劃分導致圖紙從此無法更新、不可追溯理由的守門可被全形英數繞過；不變量改用八種極端樣板掃描守住。MCP 實機驗證不適用且未執行（本 Task 沒有 Revit 端程式碼），已登記 V-36（[checklist](../../verification/checklist.md) §3.1）。類別與已定案的設計決定見 [ARCHITECTURE.md](ARCHITECTURE.md) §6；未決事項見 §6.3 |
| P4-T02 | 完成（2026-10-31） | 比較符號落地到 `ReviewResult.Comparator` 與持久化（run schema 1.1 → **1.2**；`ReviewRunStorageMapper` 同時讀 1.0／1.1／1.2，Revit Extensible Storage 另立 `BCR_ReviewResult_v2`／`BCR_ReviewRun_v2` 並在 Save 時遷移），`Application/Documentation/ReviewSummary`＋`ReviewSummarySection` 由 `ReviewTable` 建出摘要列：六態完整、六種檢討項目各有寫法、人工覆寫與待重新確認各有說法、過期以〔需更新〕標在每一列、精度取自 `DocumentationSettings.AreaDecimals`。未隨結果保存符號的 1.1 run 只在「每條規則方向一致」的三種項目推定（區劃面積 `≦`、構件防火時效 `≧`、防火門窗 `＝`），帷幕牆交接與垂直區劃混用 `≧`／`＝` 故不推定。**code review（原則 5）已完成並修正四項**：推定再加兩個條件（run 的來源 schema 版本沒存符號＋該列實際值與規定值都在，否則 `1.2` 的保留判斷列會被掛上消不掉的「請重新執行檢討」警語）、`ReviewRun` 記住來源 schema 版本並經 `WithOverrides` 傳下去、人工覆寫的理由改在組句前過不可追溯守門（原本整句被包成「人工覆寫（…）：ok」就繞過守門）、讀不懂的符號退成「沒有符號」而非拋錯作廢整份檢討、以及 v1 schema 由外掛自己 `Lookup ?? Build` 不再依賴「Revit 開檔會註冊文件裡的 schema」。測試 2571 項全數通過（新增 40 項，含一條直接讀出貨規則檔核對推定分類的測試；並以刻意破壞六處反向驗證）。Revit ES 遷移與 MCP 驗證須實機驗，已登記 **V-37** |
| P4-T03 | 完成（2026-10-31） | **圖例內容**：`Application/Documentation/ReviewLegend` 把四個圖例區填滿——區劃面積摘要（§12.1 的那一行，第79條之1 免除列接在它後面）、構件類型與防火時效對照（只按 Type 彙總，§11.5 第 7 項）、圖面顏色與狀態說明（有 `ReviewMarkupPlan` 時逐類報數量，沒有時照 `ReviewMarkupPlan.Build` 的同一組判斷推出要印哪幾列、不報數量）、法規版本／檢討時間／執行狀態／工作包與檢討紀錄編號。狀態與統計取檢討表的 Type 群組，數字與符號取摘要列（以 `ResultId` 對上），不另算一套。`#FF0000` 改由 `ReviewMarkupColors.Fail` 單一定義，Revit 標示器與圖例共用。新增測試 25 項（2571 → 2596），並刻意破壞八處反向驗證。**Legend Template fallback**：`LegendTemplateChoice` 由「設定要的樣板名稱＋專案實際有的樣板＋專案能放圖例的視圖種類」決定要套哪一個樣板、圖例放在哪種視圖，指名的樣板不存在、只差大小寫、屬於另一種視圖、或專案連一個圖例視圖都沒有（Revit API 無法從零建立 Legend，使用者 2026-10-31 決定退到繪圖視圖）都有明確的 `ManualAction` 警告，絕不悄悄替換。**重跑更新既有內容**：`LegendUpdatePlan` 比對本次要印的 `LegendContent`（印出的行＋色塊）與工作包記得的既有圖例（一律靠 UniqueId，不靠名稱），輸出 Create／Update／Unchanged／Remove 步驟；多餘的圖例若已放在別人的圖紙上就改回報、不刪。新增測試 39 項（2596 → 2635），並刻意破壞十處反向驗證。**Code review 修正（原則 5，2026-10-31）**：退路的顏色列不再無條件聲明兩種標示、連結模型元素不算已畫；`LegendContent` 兩邊都在換行處拆開（多行覆寫理由本來會讓 `不變` 永遠不出現）；`BlockedByHost` 的計畫不再回報 `IsEmpty`；圖上的字不再印本專案 SPEC 章節號「（規則第12.4節）」（建築技術規則沒有這一節，會被讀成法條）；V-36 補第⑤項實機待驗（紅色改讀 `ReviewMarkupColors.Fail`，是 P4-T01～T03 唯一在 Revit 跑得到的程式）。再加測試 6 項（2635 → **2641**），每一項修正都反向驗證過。**未做**：Revit 端建立／更新圖例視圖與放上圖紙（P4-T04）。設計決定見 [ARCHITECTURE.md](ARCHITECTURE.md) §6.2.1、§6.2.2 |
| P4-T04 | 進行中 | **受管理標記與圖框選擇（Application，2026-10-31）**：`ManagedOutputKind` 新增 `Sheet`（token `sheet`，加在 enum 最後、既有五個 token 未動），圖紙比照圖例用標記辨識自己做的圖紙，`ReviewPackage.SheetUniqueId` 則負責「是哪一張」，兩者各管一件事（決定與理由見 [ARCHITECTURE.md](ARCHITECTURE.md) §6.2.3）。新增 `Application/Documentation/SheetTitleBlockChoice`：設定指定的圖框找不到、只差大小寫、有數個只差大小寫的同名圖框、專案完全沒有圖框，四種情形各有明確警告且絕不悄悄替換；與圖例不同的是它不阻擋圖紙（沒有圖框照樣建得起來），所以沒有 `CanCreate`。紙張尺寸與圖框保留區刻意不放進這個決定——量測要成對交給 `SheetLayoutTemplate.WithPaper`／`WithReserved`，留在 Revit 端一次做完。補上 `ReviewPackage.WithLegendViews`（整份取代，允許傳空以忘掉被刪掉的圖例）與 `WithSheet`（要求有 UniqueId）。新增測試 27 項（2641 → 2668），八處刻意破壞都反向驗證過。**圖紙與視埠的重跑計畫（Application，2026-10-31）**：`Application/Documentation/SheetAssemblyPlan` 排出圖紙一個步驟（Create／Update／不變，永遠不會是刪除）＋每個視埠一個步驟（Create／Update／不變／刪除）＋需人工處理項＋`ForgottenSheetUniqueId`＋`BlockedByLayout`。重跑不新增重複圖紙靠三種身分各管一件事：工作包記錄說「是哪一張」、受管理標記說「是不是本工具的」（沒有標記就不改寫，改建新圖紙並回報）、視埠靠「它顯示的視圖 UniqueId」對上 slot。位置不再判斷一次（`SheetLayout.Arrange` 已經保留人工位置，這裡只比中心點該在哪與現在在哪）；只刪自己的視埠，別人的視埠完全不動、擋到路時以 `SheetLayoutIssue.ForeignViewportOverlap` 回報為警告而非阻擋；既有圖紙的名稱、圖號、圖框一律沿用，設定的圖框與既有圖紙不同時回報需人工處理。排版有阻擋問題時不出任何步驟，且 `IsEmpty` 排除這種情形與「只有需人工處理項」的情形。新增測試 36 項（2668 → **2704**），十二處刻意破壞中十一處有測試失敗（第十二處「`IsEmpty` 的 `!BlockedByLayout`」與同一條的 `Sheet is not null` 今天重疊，刻意保留並在程式註解說明）。**Revit 端的圖紙組裝（2026-10-31）**：`Revit/Documentation/RevitSheetWriter`（含 `SheetReadback`）與 `RevitTitleBlockCatalog` 讓計畫真的動到 Revit——`Read` 一次讀出既有圖紙、`ExistingSheet` 與人工位置三樣互相必須一致的東西；`Inspect` 補上只有 Revit 知道的「不可放置」／「已在其他圖紙」（圖例視圖可以放在多張圖紙上，故不報後者）並經 `WithReportedIssues` 併回計畫；`Assemble` 在自己的 `TransactionGroup` 下建立／更新圖紙與視埠，`dryRun` 以 `group.RollBack()` 連那張圖紙都不留。「哪些視埠是使用者移動過的」改用 `Application/Documentation/ViewportPlacementSignature` 判斷（位置記錄 `BCRVP/1/<slotKey>/<x>/<y>` 寫在受管理標記的 signature 欄，重跑時比對上次工具放在哪與現在在哪），不是啟發式猜；沒有記錄或記錄讀不懂的一律算人工位置（弄丟使用者排好的版面是不對等的那一種錯），`Unchanged` 刻意不改寫記錄。紙張尺寸改由 `SheetLayoutTemplate.WithMeasuredPaper` 一步帶上保留區（Revit API 量不出圖框內哪一塊是標題欄，所以保留區只跟著紙張重新貼齊、寬度不縮放）。結果型別 `Application/Documentation/SheetAssemblyResult` 分四種結局，`Stopped`（從未開始）與 `RolledBack`（做了又復原）分開，preview 不帶 sheet id 也不改寫工作包。設計決定見 [ARCHITECTURE.md](ARCHITECTURE.md) §6.2.5。**單元測試（2026-10-31）**：新增 `ViewportPlacementSignatureTests`（32）、`SheetAssemblyResultTests`（20）、`SheetLayoutTemplateTests`（10）共 62 項（2704 → **2766**），十一處刻意破壞中十個有效破壞全部有測試失敗；第一版變異（`TryParse` 失敗時 out 參數為 0，而測試座標離 0 很遠）沒被抓到，已補一條座標落在 (0,0) 的斷言，讓「沒有記錄一律算人工位置」不依賴座標值。**Code review 修正（原則 5，2026-10-31）**：subagent review 提出 1 項阻擋合併、6 項應修，全部修掉。阻擋項是一個封閉的相依循環——`Measure` 要 `SheetAssemblyResult.Builder`，`Builder` 由 plan 種出，而 plan 要先有量好的紙張——呼叫端沒有合法順序可走，且 `Assemble` 內部自己 new 一個 Builder，量紙張與讀回圖紙的註記（「量不到紙張，本次改用設定的尺寸」「有幾個視埠沒有位置記錄」）全部到不了使用者；改法是把註記收集從 Builder 抽成不依賴 plan 的 `Application/Documentation/DocumentationNotes`，`Builder` 以 `carried` 收下、以 `Said` 繼續寫。應修六項：`IsOurs` 在標記不屬於本工作包時把 signature 清空（`ManagedElementMark.TryRead` 讀到任何 token 都會填 signature，別的工作包被複製過來的視埠身上那筆格式正確的記錄本來會被當成自己的，視埠被搬到為另一張圖紙算出的位置）、人工位置只從「帶本工具標記、本次會沿用」的圖紙讀（`SheetReadback.ReusableSheet`，`Inspect` 與 `Assemble` 都只拿它）、人工位置的 key 改用本次排版的 slot 而非記錄裡的 slot key（視圖換過 slot 時原本會把新 slot 釘在已被刪掉的視埠位置上）、`Read` 的 `viewsBySlotKey` 由選填改必填（原本不傳就讓 `ManualRegions` 全空，使用者排好的位置全被重排）、含 `/` 的 slot key 改在 `SheetSlotRequest` 建構式就擋（原本排版預覽全過、組裝交易中途才拋出並把英文例外訊息當成失敗原因顯示）、`RevitTitleBlockCatalog.Pick` 讓「由專案決定」的圖框在排版前就量得到紙張（原本只能照設定的 A1 排版再放到可能是 A3／A0 的紙上，而超出邊界檢查是對著 A1 算的所以什麼都不報）、既有圖紙「沒有圖框」與「有好幾個叫不出是哪一個」分成不同訊息（`ExistingSheet.TitleBlockCount`；把後者說成沒有圖框，使用者照著補就變成多一個）。另修建議項：例外訊息改走 note、`RolledBack` 的理由給中文、`Preview` 的 `SheetCreated` 改 false、`Unchanged` 的步驟改讀「…未變更」而非「已不變…」、`Record` 移除不可能到達的空 signature 分支、圖框名單過長時截短、`Inspect` 的「視圖在哪些圖紙上」改一次建表（原本每個 slot 掃一次全專案視埠）、`Measure` 的守門加上「扣掉重新貼齊後的保留區還有沒有版面」、`Stopped` 的語意與文件對齊、兩處 SPEC 引用改正（`spec 12.4` 的逐字是「每個有效工作包可產生或更新一張 Sheet」，「重跑不新增重複 Sheet」出自 Phase 表的驗收欄；圖紙沿用既有名稱是本工具的設計決定，不是 spec 10.5 item 5）。新增測試 9 項（2766 → **2775**），七處刻意破壞全部有測試失敗。review 也確認：分層未被破壞（Domain／Application 原始碼零 `Autodesk`／`System.Windows` 命中）、`ManagedOutputKey` 既有五個 token 一字未動、`ViewportPlacementSignature` 的 parse 容錯沒有「半讀懂」風險、`Remove` 的二次確認在刪的那一刻。**未做**：`Assemble` 還沒有任何呼叫端（面板項目與 use case 屬 P4-T05，`RevitSheetWriter`／`RevitTitleBlockCatalog` 仍是 `internal` 且一行都還沒被執行過）、Revit 端建立／更新圖例視圖、排版預覽視窗抽共用。**待實機驗證**：已登記 **V-38**（[checklist](../../verification/checklist.md) §3.1，五項，須等 P4-T05 接上入口才驗得到） |
| P4-T05 | 進行中 | **圖例的逐行版面（Application，2026-10-31）**：`ReviewLegendModel.Draw` 新增，回傳 `Application/Documentation/LegendDrawing`（`LegendLinePlacement` 逐行位置＋色塊矩形，公釐、以圖例自己的左下角為原點、Y 向上），`SlotRequest` 改成直接取它的尺寸——「保留多少紙」與「要畫什麼幾何」從此出自同一次計算，兩邊各算一次時排版檢查的是它自己發明的數字，圖例溢出視埠**不會有任何回報**。一行就是一行印出來的字：一列的文字自帶換行時逐行拆開（拆法與 `LegendContent.Of` 兩側的正規化相同），人工覆寫的理由本來就是在多行輸入框打的；一列的顏色只掛第一行；色塊是與文字一樣高的色條而非邊長 2.2× 的正方形（那個係數是欄寬，正方形會蓋到上下兩列）；整份沒有顏色時不保留色塊欄。`LegendDrawing.Content` 由畫出來的行回推 `LegendContent`，所以「要畫的」與「重跑要比的」不會分岔。新增測試 15 項（2775 → **2790**），十一處刻意破壞中十處有測試失敗（第十一處「最後一個區塊後面也加間距」確認不可觀察——`top` 在最後一行之後沒人再讀，刻意不硬湊測試）。決定與理由見 [ARCHITECTURE.md](ARCHITECTURE.md) §6.2.6。**Revit 端的圖例視圖（2026-10-31）**：`Revit/Documentation/RevitLegendWriter`（含 `LegendApplyResult`）讓圖例真的畫在 Revit 裡，先做它是因為圖紙的圖例 slot 需要真實的 `ElementId`，而 `RevitSheetWriter.Assemble` 不會自己建視圖。`Availability`／`Templates`／`Decide` 回報專案能用哪種視圖與哪些樣板（`Availability` 問的是「有沒有圖例視圖**可以複製**」，並與 `Apply` 用同一份清單，否則使用者會先被告知可用、再在建立那一刻失敗）；`Read` 只看 `ReviewPackage.LegendViewUniqueIds`、依記錄順序讀回內容與「是否被放在別人的圖紙上」；`Apply` 走 plan 的步驟（複製圖例視圖或建繪圖視圖、套樣板、設 1:1、每行一個 `TextNote`＋每個色塊一個 `FilledRegion`、刪多餘的圖例），**要求呼叫端已開好 Transaction**（與 `RevitDraftingViewWriter.Ensure` 一致，`dryRun` 必須由呼叫端的外層 `TransactionGroup` 復原整個圖說階段——只復原圖例會讓圖紙預覽變成「找不到要放上圖紙的視圖」）。複製來的圖例視圖先清空（Revit 複製 Legend 會連內容一起複製，而那些元素不帶本工具標記、`Erase` 不會動它們）；比例設完要讀回來確認，被樣板鎖住時回報需人工處理（比例不是 1:1 就等於圖例大小與排版保留的空間不一致，正是 §6.2.6 要消掉的無人回報的溢出）；樣板只在建立那一刻套用（每次重套會跟改過樣板的使用者打架，與「不改名」同一個理由）；一種顏色一個帶 hex 名稱的 `FilledRegionType` 並每次重設顏色，所以**讀回色塊就是讀型別的前景色**、不必從幾何猜。「執行後工作包要記住哪些 id、以什麼順序」抽成 `LegendUpdatePlan.Remember`（純邏輯、可測）：這次印出來的排第一（`Build` 把第一個還存在的 id 當成要更新的那一個），Revit 拒絕的刪除要留在記錄裡（否則那個視圖變成孤兒），`BlockedByHost` 時記錄照樣修剪。`LegendTemplateChoice.Warnings` 與 `LegendUpdatePlan.ManualActions` 由 `Apply` 一起寫進 `DocumentationNotes`，是唯一出口。新增測試 6 項（2790 → **2796**），五處刻意破壞全部有測試失敗。決定與理由見 [ARCHITECTURE.md](ARCHITECTURE.md) §6.2.7。**圖說 use case 與過期防護（2026-11-01）**：`src/BuildingRegulationReview/FireReview/FireReviewDocumentModel`（外掛專案、吃 `Document`、不碰 WPF，ADR-0004）成為 §6.2.1～§6.2.7 全部零件的唯一呼叫端，面板與 MCP 之後都呼叫它；三個 Adapter（`RevitSheetWriter`、`RevitTitleBlockCatalog`、`RevitLegendWriter`）因此從 `internal` 改為 `public`。流程是「建圖例（自己的 `Transaction`，提交）→ 決定圖框並量紙張 → 讀回既有圖紙與人工位置 → 排版並併入只有 Revit 知道的問題 → 組裝 → 回寫工作包」，整段包在一個外層 `TransactionGroup`「產生防火檢討圖說」裡：`dryRun` 由**這個外層** group `RollBack()`（`Assemble(dryRun: true)` 只復原它自己那一組，圖例會留著；反過來讓圖例自己復原，圖紙預覽會變成「找不到要放上圖紙的視圖」），非 `dryRun` 則 `Assimilate()`，所以正式產生是**一個** Undo 步驟。**過期防護抽成 `Application/Documentation/DocumentationEligibility`**（純邏輯、可測，不吃 `Document`）：三態而非兩態——沒有已完成的檢討紀錄＝連預覽都不行、過期＝可以預覽不可出圖、現行＝兩者皆可；拒絕的理由用 `ReviewSummary.StaleReasons` 的原字（一張圖紙與擋下它的訊息不能對「為什麼過期」給出兩種說法），且刻意**不是** `DocumentationSettings` 的欄位（「不得」是規則，有開關的規則是偏好）。另新增 `Application/Documentation/ReviewSheetSlots`（`plan`、`legend`、`diagram`）：這三個字串會被寫進每個視埠的位置記錄，改字串等於讓既有圖紙的視埠變成「屬於沒人要的 slot」，所以比照 `ManagedOutputKey` 的 token 逐字固定。沒有視圖的 slot 不送進排版（空 slot 會保留紙、計畫視埠，然後在組裝交易裡以「找不到要放上圖紙的視圖」失敗，讀起來像故障但其實只是「沒有」），三個 slot 全空時整批復原、不建立空圖紙。`FireReviewScan` 多帶一個 `PackageStaleness`（`Scan` 本來就算過，只是沒留下來），讓圖說與檢討表讀同一次掃描。新增測試 13 項（2796 → **2809**），六處刻意破壞全部有測試失敗（第一版的「沒有紀錄也算可出圖」破壞因 nullable 檢查變成建置失敗，改成回傳 eligible 才成立）。決定與理由見 [ARCHITECTURE.md](ARCHITECTURE.md) §6.2.8。**面板項目「圖說製作」（2026-11-01）**：`FireReviewFeature` 的第六個動作 `documentation` → `FireReviewDocumentCommand`（只在面板出現，不進 Ribbon，原則 2）→ 無模式（modeless）的 `FireReview/FireReviewDocumentWindow`，與「開始檢討」同一個 `Post` 模式（視窗本身不碰模型，所有讀寫經一個 `ExternalEvent` 在 API context 執行）。視窗開啟即掃描一次（`TryScan`，`acceptRuleSetUpdate: false`——圖說印的是既存紀錄，要不要改用今天的規則版本是「開始檢討」才該問的），把 `DocumentationEligibility` 的三態畫成顏色與按鈕狀態：被擋＝兩個按鈕都不能按、過期＝只能「預覽」、現行＝兩個都能按。`DocumentationSettings.Default`（欄位 UI 留待排版預覽視窗一起做），`SheetLayoutMode` 由「重新排版」勾選框決定。**正式產生後把 `result.Package` 寫回 `_scan.Package`**：否則第二次按「產生圖說」會因為掃描裡的工作包還不記得圖紙而**再建一張**，違反 §12.4「重跑不新增重複 Sheet」。結果呈現抽成 `Application/Documentation/DocumentationReport`（＋`DocumentationReportSection`），面板與之後的 MCP 工具共用同一份用字（原則 1）：一行標題＋模型變更／檢討摘要／圖紙排版／註記／需人工處理／逐項結果六塊，空的塊不顯示。兩個對使用者最要緊的性質由測試守住——只有一個階段知道的話一定出現（量紙張的註記只在結果裡、組裝之後才說的話只在 `DocumentationNotes` 裡、整批被擋時兩邊都只有 notes），兩個階段都知道的話只出現一次；另外**被擋下的理由優先於圖紙摘要**（use case 的 catch 路徑會同時有 `Sheet` 與 `Blocked`，印圖紙摘要等於告訴使用者有一張已經復原掉的圖紙）。選套件的流程抽成 `FireReview/ReviewPackagePicker.Choose`（原則 4），編輯器與檢討兩個既有呼叫端一併改用它，編輯器的套件標籤因此也會退用來源樓層平面名稱而不是 GUID。新增測試 16 項（2809 → **2825**），四處刻意破壞中三處立刻被抓到，第四處（圖紙摘要蓋過被擋理由）沒被抓到並因此補了一項測試。**待實機驗證**：V-38／V-39／V-40 現在入口已通，可以實機驗；另登記 **V-41**（面板項目七項）。**圖說的 MCP 工具（2026-11-01）**：三個工具加進既有模組 `Mcp/FireReview/FireReviewMcpTools.cs`（`RevitMcpHost` 本來就註冊了這個模組，不必改 Host），JSON 在同資料夾新檔 `FireReviewDocumentJson.cs`——`fire_review_document_check`（包 `FireReviewDocumentModel.Read`，回 `eligibility` 三態與圖紙會印的整份摘要，標 U）、`fire_review_document_run`（包 `TryProduce`，回與面板同一份 `DocumentationReport` 的 `report` 加上 `produced` 的 UniqueId／毫米／筆數，標 W）、`fire_review_document_get_output`（`RevitSheetWriter.Read`＋`RevitLegendWriter.Read`，回「工作包記住什麼」與「實際找到什麼」加 `missingLegendUniqueIds`，標 R、不開交易）。三個決定：**`dryRun` 預設 true**（與 `fire_review_run`、`_set_parameters` 的 false 不同——這個工具建的是使用者在專案瀏覽器看得到的圖例視圖與圖紙，所以要寫進模型必須明確傳 `dryRun=false`）；**不用基底的 `WithDryRun`**（`Produce` 自己有外層 `TransactionGroup` 並由它復原，§6.2.8：圖例必須先 commit 才放得上圖紙）；**第三個工具讀模型現狀而不是重跑**，因為「重跑是更新同一張圖紙還是另建一張」只有把「記住的 id」與「實際找到的」並排才核對得出來，`Read` 的 `viewsBySlotKey` 因此傳空字典（那個參數只用來判斷視埠有沒有被手動移動過，要有本次排版才知道）。組裝有失敗項時回 `McpToolResult.Failure`（模型可能已留下一半結果），`dryRun` 不看 `IsComplete`（試跑按定義永遠不完整）。用字一行都沒有重寫，全部來自 `DocumentationReport`（原則 1）；每塊以 `lineLimit` 截斷（預設 20），`lineCount`／`truncated` 照舊說出全部有幾行。**沒有新增單元測試**：工具在外掛專案（吃 `Document`、要 Revit API），Core 測試驗不到，與既有的 `FireReviewJson`、其他七個 `fire_review_*` 工具一致；驗證改以實機進行，另登記 **V-42**（六項）。決定與理由見 [ARCHITECTURE.md](ARCHITECTURE.md) §6.2.10。**排版預覽視窗抽成共用（2026-11-01）**：新檔 `src/BuildingRegulationReview/Documentation/SheetLayoutPreviewWindow.cs` 取代第 164 條專用的 `Article164LayoutPreviewWindow`（已刪除），兩個圖說工具共用（DESIGN §4.1 原本就標註要抽）。視窗吃一個 `SheetLayout`，畫出紙張、圖框保留區與每個視埠（色塊上寫它在紙上的公釐尺寸），拖曳一次就是一次 `SheetLayout.WithSlotMovedTo`，右側問題清單、狀態列與「重新排版」全部是重新問 `SheetLayout` 的答案——**視窗不自己算位置也不自己判斷重疊**，否則預覽會與做出來的圖紙各說一套。有擋下的問題時「確定」停用，因為 `SheetAssemblyPlan` 對 `CanBePlaced` 為 false 的排版本來就一個視埠都不放，讓人按下去只會換一個比較晚的失敗。Application 層為此新增 `SheetLayout.Regions`（每個視埠在哪裡，形狀就是 `Arrange` 吃的人工位置，所以排版可以原樣來回）、`Rearranged()`（丟掉人工位置重排，但保留 adapter 回報的「視圖不可放置」「已在其他圖紙」）與 `ReportedIssues`。`FireReviewDocumentModel.Produce` 新增 `placements` 參數：有給就當成全部的人工位置、`mode` 不再決定什麼（預覽本來就是在那個 mode 下算出來的，再套一次會把剛確認的位置丟掉）。面板「排版預覽」按鈕在**同一個 request**（Revit API context＝WPF UI thread）裡做完「`dryRun` 試算 → 開預覽 → 確定才用 `placements` 真的跑」，所以沒有「確認的是舊模型、做出來的是新模型」的空窗；取消時模型完全沒有變更。回傳整塊 `Regions` 而不是中心點，是因為使用者可能在視窗裡按過「重新排版」，那時視埠大小會與試算那次不同。`fire_review_document_run` 同步開 `placements`（`slotKey` ＋中心點公釐，原則 1）：工具內部先試算拿到本次的視埠大小，再把中心點套上去，所以代理不必知道視埠多大。第 164 條那邊沒有留白也沒有保留區（`GetTitleBlockBounds` 量到的是圖框整體範圍，API 沒有說哪一條是圖框文字區），兩個色塊以人工位置傳進 `Arrange` 讓預覽一打開就是它原本的左右配置；平面圖比例尺改依**確認後的色塊大小**決定（沒按「重新排版」時與改版前完全相同）。新增測試 4 項（2825 → **2829**）：`Regions` 來回不變、`Rearranged()` 把人工位置放回自動位置、`Rearranged()` 保留 adapter 回報的問題、連按兩次不會把回報的問題疊兩份。決定與理由見 [ARCHITECTURE.md](ARCHITECTURE.md) §6.2.11；**待實機驗證** 另登記 **V-43**（八項，含第 164 條的迴歸驗證）。**圖例的行寬與理由長度（Application，2026-11-01）**：從 P4-T04 拖到現在的「摘要列理由長度上限」定案為**斷行，不截斷**。改以前 `ReviewLegendModel.Draw` 的寬度就是最長那一行，第 79 條之 4 外牆那幾句數百字的 `說明` 一來，圖例會要一個比 A1 還寬的視埠——一句話決定整張圖紙的版面。新檔 `Application/Documentation/LegendTextMetrics` 收下三件事：一行有多寬（`EmWidth`，全形 1 em、半形 0.55 em，從 `ReviewLegendModel` 搬過來，全域只剩這一份）、超過欄寬怎麼斷（`Wrap`，一個字都不丟；半形連續字串的斷點會往回退到空白或 `-_/\,;:.)]}=` 之後，整段退不到才硬切；全形照字斷）、真的要截時截在哪（`Cap`，行尾 `…（詳見檢討表）`，且縮短到讓標記留在欄寬內）。`Draw` 新增 `maxWidthMm` 與 `maxRowLines`（另有吃 `DocumentationSettings` 的多載，`SlotRequest` 同樣），斷行後才量寬度，所以 `WidthMm ≤ maxWidthMm`。`DocumentationSettings` 新增 `LegendMaxWidthMm`（`double?`，null＝由樣板側欄寬度決定）、`MaxRowLines`（0＝不限行數）與唯讀的 `LegendWidthLimitMm`；`SheetLayoutTemplate` 新增 `SideColumnWidthMm` 並由 `SheetLayout.Arrange` 改用它切欄，「圖例會拿到多寬」兩邊只剩一個定義（原則 4）。**預設不截斷**：`ReviewSummaryRow` 存在的理由就是「多年後重看圖說的人只有紙上那些字」（§12.1），剪掉解釋未符合的那句話等於剪掉圖說唯一要回答的東西，所以預設改成圖例變高而不是變寬，高到放不進視埠時由 `SheetLayoutIssue` 照常回報。**續行不縮排**是被逼出來的：`LegendContent.Of` 會把讀回來的每一行 trim，縮排會讓「畫出去的」與「讀回來的」永遠不同，每次重跑都改寫一個其實已經對的圖例。同理 `LegendUpdatePlan.Build` 新增選填參數 `drawing`，比對改用 `drawing.Content`（畫出去的那幾行），`FireReviewDocumentModel.Produce` 已改傳。新增測試 26 項（2829 → **2855**）。決定與理由見 [ARCHITECTURE.md](ARCHITECTURE.md) §6.2.12。**圖說設定的欄位 UI 與 MCP 參數（2026-11-01）**：在這之前面板視窗與三個 MCP 工具一律用 `DocumentationSettings.Default`，八個欄位只有程式改得動。新檔 `Application/Documentation/DocumentationChoices` 收下「專案給那兩個從專案裡挑的設定什麼可挑」（圖框類型、可套用到圖例的視圖樣板、`LegendHostAvailability`）；主視圖種類與 `ForHost` 過濾一律問 `LegendTemplateChoice.Decide`，不自己從 `LegendHostAvailability` 推——下拉過濾用的種類必須與真的會用的那個一致，否則清單會提供一個跑起來被退掉的選項（`LegendTemplates` 仍保留兩種視圖的樣板，「你指定的是另一種視圖的樣板」那句警告需要完整清單才寫得出來）。Revit 端的讀取點只有 `FireReviewDocumentModel.ReadChoices`（包 `RevitTitleBlockCatalog.Options` ＋ `RevitLegendWriter.Templates`／`Availability`），面板與 MCP 共用，兩個 Adapter 各自管好「圖框名稱怎麼拼」與「哪些樣板套得到圖例」（原則 4）。UI 是新檔 `src/BuildingRegulationReview/Documentation/DocumentationSettingsEditor.cs`：共用的收合式 `Expander`「圖說設定」（DESIGN §4.1），八個欄位、以 `DocumentationSettings` 宣告的範圍常數做中文範圍檢查、`TryBuild`／`BuildOrDefault`、`ShowChoices`、`SetFieldsEnabled`，**自己不讀模型**（下拉由呼叫端在 API context 讀好再餵）。範圍常數 `MinTextHeightMm`／`MaxTextHeightMm`／`MaxLegendWidthMm`／`MaxRowLineLimit` 改為 `public`，因為面板與 MCP schema 都要把範圍講給使用者聽，寫第二份數字就會出現「標籤說可以、建構式說不行」（新測試 `TheRangesItDeclaresAreTheRangesItAccepts` 專防這件事）。視窗多一列 `_settings`，按鈕按下時才 `TryReadSettings`（驗不過就不送出、狀態列紅字、`Expander` 自動展開），但「重新檢查」走 `BuildOrDefault`——設定在那一步只影響摘要的面積小數位，打錯一個字就讓使用者看不到自己的檢討結果是不對等的。MCP 端 `fire_review_document_check` 與 `_document_run` 開同樣八個參數（schema 與組裝各一份共用的 `AddDocumentSettingsSchema`／`DocumentSettings`，原則 1；參數意義在兩個工具之間若不同，檢查的就不是會被產生的那張圖），兩者都回傳 `settings`（含 `legendWidthLimitMm`——沒傳寬度時，那是圖例實際被排到多寬的唯一答案），`_check` 另回傳 `choices`（代理不可能憑空猜出圖框名稱）；`placements` 的內部試跑改用同一組設定（文字高度與圖例寬度會改變視埠大小，用預設值試跑等於叫代理對著另一張圖紙決定位置）。數字範圍由 `McpToolArguments.OptionalNumber`／`OptionalInt` 與編輯器自己的檢查擋下（都用中文講範圍），`try/catch` 只接住這兩層不知道的規則（空白圖號前綴），且例外原文一律接在一句中文後面。`JsonSchema` 補 `Number`（min／max／default）並讓 `NullableNumber` 也吃 `maximum`。新增測試 12 項（2855 → **2867**）：`DocumentationChoicesTests`（8）、`JsonSchemaTests`（3）、範圍常數守門（1）。決定與理由見 [ARCHITECTURE.md](ARCHITECTURE.md) §6.2.13；**待實機驗證**另登記 **V-45**（九項），並讓 V-44 第 5、6 項從「等欄位 UI」變成現在就驗得到。**Code review 與修正（原則 5，2026-11-01）**：上面六段（use case、面板項目、三個 MCP 工具、排版預覽視窗抽共用、圖例行寬與斷行、圖說設定欄位 UI）一起交 subagent review，結論 REQUEST CHANGES：2 項 Major、9 項 Minor、數項 Nit，**全部修掉**。Major 之一是 `ReviewLegendModel.Draw` 的 `maxEms` 沒夾下限，算出 ≤ 0 時被 `LegendTextMetrics.Limit` 讀成「不限寬」，**斷行整個失效**（實測圖例寬 6,863 mm）——觸發條件落在允許範圍內（圖例寬度上限 40 mm ＋ 文字高度 ≥ 6.9 mm，有色塊時色塊欄佔 3.4×文字高度），而註解寫的是「會夾到 `MinLineEms`」，是實作與文件不符而非刻意；下限必須夾在 `Draw` 這一層，因為 `Limit` 把「一點都不剩」解釋成「沒有上限」，恰好與寬度上限的目的相反。Major 之二是 `FireReviewDocumentWindow` 三條 `Post` lambda 沒有 `try/finally`，lambda 丟例外會被命令的 catch 吃掉而 `_busy` 永遠留 true，視窗從此只能關掉重開（風險集中在沒有 Try 包裝的 `ReadChoices` 與 `preview.ShowDialog()`）；改為 `try/finally` ＋ 新增 `ReleaseBusy()`。Minor 修正：排版預覽的 modal 改以 **Revit 主視窗**為 owner（原本 `Owner = this` 只停用工具視窗，§6.2.11 說的「沒有空窗」等於靠假設而非程式擋住）；`dryRun` 不再回傳圖例的 `viewUniqueId`／`viewElementId`／`rememberedUniqueIds`（圖例先 commit、最後整批復原，那些 id 指向已不存在的元素，圖紙那邊本來就是 null）；`placements` 的 `centerXMm`／`centerYMm` 從 `NullableNumber` 改 `Number` 且上限取**那張紙**的寬高（原本只給下限，傳負值時使用者看到的訊息是「必須介於 0 與 1.79769313486232E+308 之間」）；`DocumentationSettingsEditor` 建構式不再說「這個專案沒有可用的圖例視圖」（`Empty` 是「還沒讀過」不是「什麼都沒有」）；`TryBuild` 記住 `Show` 進來的紙張樣板而不是固定 `null`；`FireReviewDocumentCommand` 記住開窗時的 `Document`，切到別的專案再按會關掉重開而不是回到綁在前一個專案的視窗；六支刷子抽成 `ReviewBrushes`（DESIGN §4.1）並把 §2.6 規定的三個色對齊面板。Nit 修正：`LegendTextMetrics.Wrap` 斷點後改跳過所有空白字元（原本只跳空白鍵，續行可能以 tab 開頭 ⇒ 畫出去的與讀回來的分岔 ⇒ **每次重跑都改寫一個其實已經對的圖例**）、`MinAreaDecimals` 命名並納入範圍守門、`SheetLayout.Regions` 與 `DocumentationChoices.LegendHost`／`ForHost` 各只算一次、`Article164DrawingCommand.SlotSizeFeet` 補 null 守門、`RevitLegendWriter` 的 doc comment 歸位、`SideColumnWidthMm` 的註解把「最寬」改正為「最窄的配額」、`lineLimit = 0` 的語意寫進 schema。兩個 Major 都補了守門測試並**實際驗證過未修正時會失敗**（第一版測試兩次都沒踩到缺陷：圖例那條漏了色塊欄所以 `maxEms` 仍為正、斷行那條因為續行會被 `TrimEnd` 清成空字串再被過濾掉，各改過輸入才真的抓到）。新增測試 4 項（2867 → **2871**）。reviewer 提出但**未採用**一項：`Produce` 單一方法 180 行建議再拆——純可讀性、不改行為，而這段一行都還沒實機跑過，等 V-38～V-43 驗過再動。詳見 [ARCHITECTURE.md](ARCHITECTURE.md) §6.2.14。**MCP 實機驗證未執行**（Revit 未開啟／MCP 服務未啟動），依原則 5 不得視為通過；法規核對（`taiwan-building-code`）已做，第 79、79-1、79-2、79-3、79-4、83、164 條的條號與現行條文逐條核對無誤，這六段沒有引用任何函釋字號。**C-26 視埠尺寸與排版無關（2026-11-01，V-38 第 1 項實測發現並修正）**：圖紙與三個視埠都建得出來、每個視埠**中心**與排版計畫分毫不差，但視埠在紙上的**大小**＝視圖範圍 ÷ **視圖比例**，而 `Viewport.Create`／`SetBoxCenter` 只設中心點、平面圖與單線圖的 `View.Scale` 從頭到尾沒被動過——所以「保留一塊紙、把視埠放在它的中心」決定了位置，對大小一句話都沒說，重疊與超出邊界的檢查建立在排版自己保留的那塊紙而不是模型裡那個框上（FL2 實測：單線圖 slot 248 × 81 mm，紙上實際 4551 × 3463 mm 且 left −1728，三個視埠互相覆蓋並大幅超出紙張，排版仍回報「沒有重疊或超出邊界的問題」）。修法**兩件一起做，缺一不可**：(1) 新檔 `Application/Documentation/ViewScaleFit` 選視圖比例——Adapter 只量「視圖在**目前**比例下印在紙上的尺寸」（`View.Outline`，紙面座標、feet→mm），Application 換算回 1:1 內容尺寸再取**第一個 ≥ 需求的標準級距**（`Ladder`，1～10000；Revit 其實接受任意正整數，但 1:187 不是拿比例尺量得出來的圖），所以答案與「問的時候視圖剛好在哪個比例」無關、重跑選同一級距不會震盪，整段邏輯不開 Revit 就測得到；(2) `SheetLayout.WithMeasuredRegions`＋`SheetAssemblyResult.MeasuredLayout` 把視埠建好後**量回的真實尺寸**餵回去重算重疊與超出邊界。只做 (1) 不夠（視圖的印出範圍含不隨模型縮放的註解，而圖例根本不調比例），只做 (2) 不夠（誠實回報一張爛圖紙仍然是一張爛圖紙）。**圖例絕對不調比例**：圖例刻意 1:1，改比例會縮小幾何卻不縮小文字，圖例印太大是圖例內容的問題，這裡只靠量回尺寸誠實回報。`不變` 的視埠也要調比例（位置對不代表內容塞得下）；人工位置不必寫例外（它的區域就是從使用者自己的視埠量回來的，算出來就是現在的比例）；寫完比例要**讀回來確認**（視圖樣板鎖住比例時指派是靜默無效而不是拋例外，讀回不符改報需人工處理）；改完比例、量尺寸之前要 `Regenerate()`。使用者看得到的三段文字（改了比例的註記／比例改不動／連最粗的級距也塞不下）放在 Application 層以便逐字測試，其中改比例的註記一定要講出**取捨**：比例是**視圖本身**的屬性，別的圖紙用到同一個視圖也會跟著改變。`dryRun` 走同一條路（視埠在 `RollBack()` 之前是真的存在的，所以排版預覽量得到真實尺寸）；量回的版面**不得**回頭中止組裝（`BlockedByLayout` 是組裝前的判斷，已經建好的圖紙要誠實回報而不是整批復原），所以 `MeasuredLayout` 只在 `Complete`／`Preview` 有值。`FireReviewDocumentModel.Produce` 回報的 `Layout` 改成 `sheet.MeasuredLayout ?? sheetPlan.Layout`，面板與 MCP 的 `produced.layout` 因此自動變誠實、JSON 結構不用改，只**新增**一個 `layout.isMeasured` 讓代理分得出這組數字是量回來的還是保留值。順手把 §6.2.14 末尾那項「reviewer 提出但未採用」做掉：`Produce` 拆成 `ApplyLegend`（圖例階段的交易）與 `AssembleSheet`（排版、計畫、組裝、工作包紀錄），交易群組的編排留在 `Produce`。新增測試 22 項（2871 → **2893**，`ViewScaleFitTests` 13、`SheetLayoutTests` +5、`SheetAssemblyResultTests` +2；Revit 接線本身在外掛／Adapter 專案，Core 測試驗不到，靠實機驗）。決定與理由見 [ARCHITECTURE.md](ARCHITECTURE.md) §6.2.15。**C-27 紙張尺寸沒有欄位也沒有參數（2026-11-01，同一輪 V-38 實測發現並修正）**：圖框量不出紙張尺寸時，`RevitTitleBlockCatalog.Unmeasured` 退回圖說設定的紙張（樣板預設的 A1）並建議「請在圖說設定中改成正確的紙張尺寸」，但「圖說設定」的欄位裡沒有紙張、MCP 也沒有紙張參數——**本專案 A0、A3 兩個圖框都讀不出 `SHEET_WIDTH`／`SHEET_HEIGHT`，所以這條 fallback 是常態路徑**。修法是**補欄位與參數，不改那句建議**（退回設定的紙張並說出退回到幾乘幾是對的行為，錯的是使用者被指向一個不存在的欄位）：`SheetLayoutTemplate` 新增 `MinPaperMm`（50）、`MaxPaperMm`（2000）與 `WithChosenPaper`（＝範圍檢查 ＋ `WithMeasuredPaper`），`DocumentationSettingsEditor` 多兩個欄位（紙張寬度、紙張高度，共十個），`fire_review_document_check`／`_run` 多兩個參數（`paperWidthMm`／`paperHeightMm`，共十個）。**圖框量得出來時仍以圖框為準**（欄位是 fallback 的值而不是覆寫：量測是關於這個專案的事實，欄位是使用者的猜測），欄位 ToolTip 與參數說明都明講這個先後順序。換紙張一律走 `WithChosenPaper`，**不可以只呼叫 `WithPaper`**（會丟掉圖框保留區，內容就排到標題欄上）；「量到的」與「填進去的」是兩種數字所以是兩個方法，範圍**刻意不加進建構式**——建構式要能承接圖框量出來的任何尺寸，量到不像紙的尺寸由 `Measure` 退回設定並說明。面板只開紙張寬高兩個欄位，樣板其餘六項（留白、間距、平面圖欄寬比例、兩個最小 slot、保留區）仍只有程式改得動，由 `_layout` 記住 `Show` 進來的樣板帶回去。MCP 兩個參數都沒傳時 `layout` 仍是 `null`（＝「這次呼叫沒提到紙張」），只傳一個時另一個取 A1；回傳不必改（`settings.paperWidthMm`／`paperHeightMm` 本來就在）。新增測試 12 項（2893 → **2905**，`SheetLayoutTemplateTests` +12；面板與 MCP 在外掛專案，Core 測試驗不到，靠實機驗）。決定與理由見 [ARCHITECTURE.md](ARCHITECTURE.md) §6.2.16。**待實機驗證**：尚未部署、V-38 全部十一項待重驗、V-45 新增的紙張兩項待驗。**未做**：**C-28** 只好了一半（使用者填對紙張時排版就以真紙張計算，沒填時排版仍以 A1 計算而圖紙可能是 A3，只有 `Unmeasured` 的「需人工處理」註記出聲；要完全消掉得改成量圖框**實體**在圖紙上的外框當第二層 fallback，待 V-38 重驗後再決定）；V-38～V-46 的實機驗證 |
| P4-T3R | 規格草擬（2026-11-04） | 使用者提供送審用的「防火區劃檢討表」Excel 初稿，§12.2 改寫為七節檢討表，格式與逐節條文定稿於 [`rules/compartment-review-table.md`](rules/compartment-review-table.md)。初稿引用的八條條文已用 `taiwan-building-code` MCP 逐條核對，查出 21 項與現行條文的差異（最重要的三項：第 79 條引的是舊制「甲種防火門窗」用語、第 79 條之 2 把應區劃的「昇降機道」寫成法律意義不同的「昇降機間」、第 107 條的條文本體是實務解讀而非條文原文），一律以現行條文為準。本次範圍只做格式：第一、二節沿用既有判定，第三～七節印條文與人工確認欄位，不新增檢討規則。退回範圍限於 `ReviewLegendModel`／`LegendBlockKind`（P4-T01 的一小塊）與 `ReviewLegend`（P4-T03 主體），加上 `Draw`／`LegendLinePlacement`／`RevitLegendWriter` 的圖式與雙欄擴充；P4-T04 與 P4-T05 的過期防護、MCP、面板、預覽、設定 UI 全部不動。待確認問題六項見該文件 §8，其中第 100 條引用的第 69 條第一類／第四類在現行條文已不存在（Q-1）、各類場所消防安全設備設置標準第 190 條不在本專案法規 MCP 的資料範圍（Q-4） |
| P4-T3R | 資料模型完成（2026-11-04） | 七節檢討表的資料模型寫完：`ReviewTableSection`（節次／標題／法源／逐字條文／圖式／結論／適用性／判定來源，結論行沿用既有 `LegendRow`，不另立型別）與 `ReviewTableSections`（七節的固定定義＋現行條文逐字常數）。條文一律以 `taiwan-building-code` MCP 的現行條文為準；款脫離本文讀不出規定什麼的，本文以 `Citation = "本文"` 另立一段，不與款的文字接在一起。不適用與資料不足**一定要寫理由**（建構式直接擋），資料不足不折進不適用；不適用的節照印條文與圖式但**不印結論行**；圖式的有無是節的性質，呼叫端改不動（第七節印「圖式：無圖式」）；第四、七節用 `※` 註記說出 Q-1（第 100 條引的第 69 條第一類至第四類已不存在）與 Q-4（第 190 條不在法規 MCP 範圍）。新增 27 項單元測試（`ReviewTableSectionTests`），含三項關鍵斷言（不得出現舊制「甲種防火門窗」、第二節第一項須為「昇降機道」而非「昇降機間」、第六節須印第 107 條第三款「每二部昇降機…隔開」）與用字標點掃描（編／昇降／區劃／全角標點／條文須以「。」或「：」收尾）。測試總數 2932 → **2959**，`dotnet build -c Release` 與 `dotnet test` 全數通過。`ReviewLegendModel`／`ReviewLegend` 尚未改（下一步：內容組裝），既有四區圖例與其測試完全不動。類別與設計決定見 [ARCHITECTURE.md](ARCHITECTURE.md) §6.2.21 |
| P4-T3R | 內容組裝完成（2026-11-04） | `ReviewLegendModel` 改為「七節檢討表 ＋ 三區圖例」：`LegendBlockKind` 移除 `ZoneAreaSummary`（區劃面積的結論移進第一節），模型同時持有永遠七節的 `Sections` 與三個 `LegendBlock`，缺的節以 `ReviewTableSection.NotProduced` 印出「本次執行未產生這一節的內容」而不消失。`Draw` 把七節排在三區之前，每一節以標題行＋條文／註記／圖式／結論／適用性成段；**只有結論行可被 `MaxRowLines` 截短，條文、註記與適用性一律只斷行不縮字**（規格 §6）。為避免「內容」與「版面」各有一份印製順序，`ReviewTableSection` 新增 `PrintedLines`（`ReviewTableLine`：是否標題、是否可截短、色塊）作為單一來源，`Lines` 與 `Draw` 都讀它；`LegendContent.From` 也納入七節的行與色塊，所以手改過條文的圖例會被判為需更新。新增 §5.1 的結論彙總層 `ReviewTableVerdict`（全數符合／有未符合／有待確認／全數不適用四種寫法，待確認不得印成 OK，未符合與待確認逐列列出摘要原文行）與 §3.3 的適用性推導 `ReviewTableApplicabilityRules`＋`ReviewTableCaseFacts`。**適用性只讀該次 run 自己存下來的 evidence**（`building.fireResistiveConstruction`、`building.floorsAboveGround`、`zone.use`、`zone.floorNumber`），不讀現況模型，也不補預設值；能確立的「不適用」只有兩種（非防火構造建築物→第一、二節；地上層數未超過十層→第六節依第 55 條第 1 款、第 106 條），其餘一律「資料不足＋說出缺什麼」：第三節因第 96 條第 2 款是「戶外安全梯**或**特別安全梯」且但書得改設一般安全梯（Q-2）、第四節因第 100 條引的第 69 條第一類至第四類已不存在（Q-1）、第六節超過十層時因第 106 條第 2 款另有免設情形、第七節因第 190 條不在法規核對範圍（Q-4）。`zone.use` 一律逐字比對不折疊（`電梯井` 不當成 `昇降機道`）。新增測試 29 項（`ReviewTableApplicabilityTests` 23 項、檢討表結論與版面 6 項），測試總數 2959 → **2988**，`dotnet build -c Release` 0 錯誤 0 警告、`dotnet test` 全數通過。注意命名風險：`Application.Documentation.ReviewTableSection`（七節）與 `Application.Reviews.ReviewTableSection`（檢討表的檢討項目區塊）同名，同時 import 兩個命名空間的檔案要用 `using` 別名 |
| P4-T3R | 版面完成（2026-11-04） | 檢討表改為可選欄數的版面（規格 §6）：`DocumentationSettings` 新增 `ReviewTableColumns`（1～2，**預設 2＝雙欄**，對應初稿工作表「防火區劃檢討表(原圖雙欄)」）與推導而來的 `LegendHeightLimitMm`，`Draw`／`SlotRequest` 新增 `columns` 與 `maxColumnHeightMm` 兩個參數。雙欄＝左欄 `ReviewLegendModel.TwoColumnLeftSections`（一、二節），右欄三～七節與三區圖例；單欄＝一到七節與三區依序。**欄寬上限仍是「整張表」的上限**（沿用 `LegendWidthLimitMm`，Q-6 預設）：每欄分到的是扣掉留白、色塊欄與欄距之後的 1/N，所以雙欄表不會變成兩倍寬而溢出版面（A1 預設側欄 248.1 mm：雙欄 246.8 × 210 mm、單欄 247.9 × 286 mm）。`Draw` 由「一條直線往下排」改為「先分欄、各欄從同一條上緣往下排」，整表高度取最高的一欄；**一節永遠不被切成兩欄**，`maxColumnHeightMm`（預設取 `Layout.ContentRegion.HeightMm`，是任何排法都不可能超過的上界）放不下時整節往下一欄流，最後一欄不受限制地收下剩餘內容——放不下由既有 `SheetLayoutIssueKind.DoesNotFit` 與 `Produce` 的整趟 rollback 回報，**不縮字、不截斷條文**。欄的順序即閱讀順序，所以 `LegendContent`（不認識欄）仍然描述得出畫了什麼，雙欄與單欄的 `Content` 相同、重跑比較不受影響。圖式樣本不再寫死實心：`ReviewTableLine`／`LegendLinePlacement` 新增 `FillPatternName`（沿用 `ReviewTableSymbol.FillPatternName`，Q-5 未定時為 null＝交給 Adapter 退回實心並警告），有顏色**或**有填滿樣式就畫樣本並佔用色塊欄；取 `FilledRegionType` 是下一步 Revit 端的事，`LegendDrawing.Content` 暫不納入樣式名稱（讀不回來的欄位會讓每次重跑都判為需更新）。新增測試 21 項（`LegendColumnLayoutTests` 18 項、設定 3 項），測試總數 2988 → **3009**，`dotnet build -c Release` 0 錯誤 0 警告、`dotnet test` 全數通過。`ReviewTableColumns` 尚未接進 MCP schema／JSON 輸出與 `DocumentationSettingsEditor`（第 5 步一起做） |
| P4-T3R | Revit 端圖式完成（2026-11-04） | 檢討表的「圖式」接到 Revit（規格 §4、§4.1）。使用者定案 Q-5：**由本工具建立固定名稱的 `FilledRegionType`**（重跑覆寫、不累積），六個圖式採**網格與邊界線混合**的表現——斜線網（45° 單向網格）／交叉網（45°＋135°）／實心用填滿樣式；單線框（無填滿、細邊界）／雙線框（無填滿、巢狀兩圈框）／粗虛線（無填滿、線寬 5 ＋本工具建立的虛線線樣式，經 `FilledRegion.SetLineStyleId`）用邊界表現；第七節「無圖式」不畫樣本。新增 `ReviewSymbolStyles`（Revit Adapter）為「一個圖式長什麼樣」的唯一決定點，型別名稱前綴 `防火檢討圖式 `、樣式與線樣式前綴 `BCR_防火檢討_`；平面圖的區劃種類著色尚未實作，實作時必須向這裡以同一個鍵取型別，不得另建一組。Application 側 `ReviewTableSymbol` 新增 `StyleKey`（＝`FillPatternName ?? Name`）：樣式由本工具以圖式名稱命名，所以**六個圖式都畫得出樣本**（原本全是 null＝不畫），色塊欄因此永遠保留。三段 fallback 都留明確警告、不靜默換樣式：指定的樣式找不到→實心、專案沒有任何填滿區域類型→不畫樣本、專案不接受「無填滿」型別→實心。樣本與區劃色塊改用不同的 managed 簽章（`symbol` 與 `swatch`），`ContentOf` 讀回色塊時**只算 swatch**——圖式沒有自己的顏色而 `FilledRegionType` 永遠讀得出前景色，混算會讓每次重跑都比出「有變更」；同理樣式名稱不納入 `LegendContent`，正確性靠「每趟重寫型別屬性」維持。dryRun 仍不留痕跡（型別、樣式、線樣式都在呼叫端的 `TransactionGroup` 內）。同時結案 Q-6（欄寬維持等寬、沿用 `LegendWidthLimitMm`）與 Q-7（條文段落不做縮排）。新增／改寫測試：`ReviewTableSectionTests` 2 項、`LegendColumnLayoutTests` 與 `LegendDrawingTests`／`ReviewLegendModelTests` 共 4 項重新對準新行為（色塊欄現在永遠保留），測試總數 3009 → **3011**，`dotnet build -c Release` 0 錯誤 0 警告、`dotnet test` 全數通過。**Revit 端這一段無法用單元測試驗，實機／MCP 驗證待補**（驗證項 V-46）。設計決定見 [ARCHITECTURE.md](ARCHITECTURE.md) §6.2.24 |
| P4-T3R | MCP 與面板接線完成（2026-11-05） | 檢討表接進 MCP 與面板（規格 §5.3）。**`fire_review_document_run` 新增 `reviewTable`**：七節逐節的 `source`／`sourceText`（`Automatic`＝工具判定、`Manual`＝只印條文與人工確認欄位）、`applicability`（適用／不適用／資料不足，後兩者必帶理由）、`verdict`（含 `status` 與 `resultId`，不適用的節是空陣列）、`symbol.styleKey`、`lines`，以及一行摘要 `text`。這是這一步真正要解決的事：七節裡有五節只印條文與「◎本案人工確認：________」，代理原本只讀得到圖例行數，分不出哪一節是工具判定，會從一張五節沒檢討的表回報「七節全部檢討完畢」（規格 §5.2、ARCHITECTURE §6.2.21 末段）。**`fire_review_document_get_output` 回同一個欄位但只有七節的固定部分**（節次、標題、法源、判定來源、圖式）並把 `fromThisRun` 標成 `false`——它是讀回工具、不重算圖說，而適用性與結論是某一次 run 的 evidence 決定的，在這裡重推等於對同一個問題給出第二個答案；要那兩項向 `_run`（可先 `dryRun`）要。另回傳 `manualVerdictText` 逐字原文，讓代理從圖例讀回的行裡認得出等人簽的空格。**條文本體刻意不進 JSON**（常數、每張圖都一樣，二十幾段全印會埋掉每趟才變的兩個欄位），回的是 `clauseCount` ＋ `clauseCitations`，逐字原文在 `rules/compartment-review-table.md` §2.1，要逐字比對可讀 `lines`。摘要那一句寫在 Application（`ReviewTableSection.SummaryText`）而不是 Adapter，MCP 只把它當 `text` 帶出去。**欄數設定開給兩邊**：`AddDocumentSettingsSchema`／`DocumentSettings` 第十一個參數 `reviewTableColumns`（1～2，預設 2，範圍寫進 schema），`FireReviewDocumentJson.Settings` 回傳它，`DocumentationSettingsEditor` 多一個下拉（「雙欄（左一、二節）」／「單欄依序」）而不是數字框——這個設定只有兩個有意義的值，每個值都是送審表的一種形狀。**命名衝突決定不改名**：`Application.Documentation.ReviewTableSection` 與 `Application.Reviews.ReviewTableSection` 同名保留，受影響檔案用 `using` 別名（改一個會讓 Documentation 那一族十個同字首型別名稱不一致，改一族是上百處編輯換不到任何行為）。新增測試 3 項（`SummaryText` 的判定來源與適用性、明細列計數、不適用的節沒有結論），測試總數 3011 → **3014**，`dotnet build -c Release` 0 錯誤 0 警告、`dotnet test` 全數通過。**外掛專案這三個檔案無法用單元測試驗**（參考 Revit API 與 WPF，`Core.Tests` 參考不到），實機／MCP 驗證待補（驗證項 V-48）。另外發現 `BuildingRegulationReview.sln` **不含外掛專案** `src/BuildingRegulationReview/`，`dotnet build <sln>` 編不到它，要另外指定 csproj 建置。設計決定見 [ARCHITECTURE.md](ARCHITECTURE.md) §6.2.25 |
| P4-T06 | 未開始 | — |

### 12.1 區劃檢討摘要

每一區劃至少顯示：

`{區劃名稱}：{實際面積} ≤ {規定面積} — {結果}（{條文}）`

若不符合、資料不足或人工覆核，顯示明確原因，不使用只有 `...ok` 的自由文字。面積採專案單位並統一精度。

### 12.2 防火區劃檢討表與圖例

圖說上的文字內容分兩種，兩種都由同一次檢討結果產生：

**一、防火區劃檢討表（送審版面，2026-11-04 起為主要產出）**

依送審實務的七節版面產出，格式、逐節條文、圖式、結論行與適用性推導見
[`rules/compartment-review-table.md`](rules/compartment-review-table.md)：

| 節 | 標題 | 法源 | 結論 |
| --- | --- | --- | --- |
| 一 | 面積區劃 | 設計施工編第 79 條、第 79 條之 1、第 83 條 | 工具判定 |
| 二 | 豎道區劃 | 設計施工編第 79 條之 2 | 工具判定 |
| 三 | 特別安全梯排煙室區劃 | 設計施工編第 97 條第 3 款第 1 目 | 人工確認 |
| 四 | 排煙設備與防煙壁區劃 | 設計施工編第 100 條第 1 項、第 2 項 | 人工確認 |
| 五 | 昇降機道區劃 | 建築設備編第 110 條第 2、3 款 | 人工確認 |
| 六 | 緊急用昇降機道區劃 | 設計施工編第 107 條第 1 款第 2 目、第 3 款 | 人工確認 |
| 七 | 免設排煙設備規定 | 各類場所消防安全設備設置標準第 190 條 | 人工確認 |

- 條文一律印**現行條文逐字原文**，款目與節次都要標。初稿 Excel 的條文是舊版用語（例如第 79 條的
  「防火牆、防火樓板及甲種防火門窗」），不得沿用；差異清單見該文件 §2。
- 七節永遠都印，不適用的節印「本案不適用：⟨理由⟩」，不得整節消失。
- 人工確認的節不印任何像判定的字樣，並在面板與 MCP 的輸出標 `Source = Manual`。
- 版面雙欄（預設）或單欄依序，由設定選。

**二、圖例**

- 牆／樓板／柱／梁 Type 與防火時效對照。
- 圖面顏色與狀態說明（紅色未符合標示的意義）。
- 法規版本、檢討時間及執行狀態。

區劃面積檢討摘要（§12.1）移到檢討表第一節的結論行，不在圖例重複一次。

### 12.3 Sheet 組裝

一個 ReviewPackage 預設對應一張 Sheet，內容可由配置檔定義：

- Area Plan 或專用檢討平面圖。
- Drafting View 區劃單線圖（選填）。
- 一個或多個 Legend／Schedule。
- Title Block 與自訂圖紙參數。

建立前顯示視埠位置預覽與碰撞檢查。既有 Sheet 預設更新受管理內容，而非重新建立。若人工移動過 Viewport，更新時應保留位置，除非選擇「重新排版」。

### 12.4 驗收

- 每個有效工作包可產生或更新一張 Sheet。
- 視圖不可放置、已在其他圖紙、超出邊界或互相重疊時顯示可操作的錯誤。
- 圖紙標示的規則版本與 ReviewRun 完全一致。
- 過期結果不得標示為正式完成圖說。

## 13. 更新、失效與冪等性

### 13.1 失效條件

以下任一變更使相關結果成為 Stale：來源視圖／Level、Area Boundary、Area、參與檢討的元素、參數、Area Scheme、規則版本、專案 Phase／Design Option 或幾何容差。

### 13.2 更新策略

- 以 UniqueId + Package ID + Zone ID／Run ID 尋找既有物件。
- 更新既有受管理元素；不存在才新增。
- 只刪除已確認屬於該工作包且已不再需要的工具生成元素。
- 所有批次操作支援取消、進度回報與 TransactionGroup Rollback。

## 14. 錯誤處理與日誌

錯誤至少包含：錯誤碼、階段、Package ID、元素 UniqueId、使用者訊息、技術細節、處理建議與時間。UI 顯示使用者可理解的訊息，技術堆疊僅寫入本機日誌。不得在錯誤紀錄中保存機密路徑或憑證。

重要錯誤類型：

- 幾何未閉合、容差修復失敗、重疊或自交。
- 元素位於 Group、Design Option、Link 或不可編輯 Workset。
- 參數缺失、GUID 衝突、資料型態錯誤或唯讀。
- 視圖／樣板不相容、名稱衝突或無法放置。
- 規則缺失、條件衝突、運算錯誤或版本不一致。

## 15. 效能與可用性需求

- 不在 Revit API Context 外存取 `Document`、`Element` 等 API 物件；背景執行僅處理已轉換的純資料。
- 長任務分段處理並回報進度，允許在安全點取消。
- 幾何快取鍵至少包含 Document、Element UniqueId、Geometry 版本與設定雜湊。
- 目標效能（基準模型需另定）：單樓層 5,000 個候選元素，前置掃描 10 秒內、一般檢討 30 秒內；超標須輸出效能診斷。
- 所有自動修改前提供範圍摘要；完成後提供新增／更新／刪除／略過數量。

## 16. 測試策略

### 16.1 單元測試

- 規則適用條件、單位換算、上下限與豁免。
- 線段吸附、交點分割、閉環、孔洞與 MultiPolygon。
- 結果彙總、失效判斷及人工覆寫。
- 工作包命名、識別與冪等更新。

### 16.2 Revit 整合測試

- 建立／更新 Area Plan、Area Boundary、Area、Drafting View、Legend、Sheet。
- Shared Parameter Binding 與不同 Category。
- Hosted Door/Window、Curtain Panel、Link、Group、Design Option、Worksharing。
- Undo、Transaction Rollback、重複執行與刪除後修復。

### 16.3 驗收模型情境

1. 正常矩形單區劃。
2. 柱造成短缺口，但在容差内可修復。
3. 缺口超過容差，必須人工修正。
4. 一個區劃含孔洞或多個 Region。
5. 區劃面積剛好等於法規上限。
6. 構件參數缺值、錯誤單位及同 Type 多 Instance。
7. 邊界牆含一般門窗、幕牆門與非 Hosted 開口。
8. 規則版本更新後舊結果與圖紙變成 Stale。
9. 使用者改名或移動視埠後仍可正確更新。
10. 重跑三次後元素數量不增加。

## 17. MVP 與後續版本

### 17.1 MVP

- 單一 Host Model、單一 Area Scheme。
- Floor Plan → Area Plan 工作包。
- 牆 Location Curve 提取、受限容差修復、Region Editor。
- Area Boundary／Area 寫回與 Detail Curve Drafting View。
- 結構化區劃面積規則與結果證據。
- 基本牆／樓板／柱／梁時效參數檢查。
- Hosted Door／Window 防火屬性檢查。
- 專用檢討 View 標示、摘要 Legend 與單張 Sheet 更新。
- DataStorage 持久化、冪等更新與日誌。

### 17.2 V1.1

- Linked Model、幕牆開口、Design Option、複雜 Worksharing。
- 更完整 Legend Template 與 Schedule 產生。
- 規則編輯器、規則衝突檢查與簽核。
- 多樓層批次檢討與報表匯出。

### 17.3 V2

- MCP／Agent 產生候選規則或 SPEC，但正式執行前需 schema 驗證與人工核准。
- 中央法規資料庫、規則發佈與版本治理。
- 跨專案儀表板及差異比較。

## 18. 完成定義（Definition of Done）

功能只有在以下條件均成立時才視為完成：

1. 通過單元、整合及上述驗收情境。
2. 相同輸入重跑不產生重複元素。
3. 所有修改可透過 Revit Undo 或 Transaction Rollback 安全復原。
4. 每項判定能追溯到規則版本、條文、實際值、規定值與元素。
5. 資料不足不會被誤標為未符合或符合。
6. 工具不刪除、覆寫非本工具擁有的模型／視圖元素。
7. 模型或規則變更後，過期結果會被辨識且不會誤用於正式圖說。
8. 安裝、Shared Parameter、樣板與使用流程均有文件。
9. 每個 Task Boundary 均有獨立驗證紀錄、範圍受控的 Git commit 與符合格式的 handoff。
10. Session Manager 能依 `NEW_SESSION` 事件只接續同一 Phase 的下一個 Task，並在 `PHASE_COMPLETE` 停止。
11. 新 Session 不依賴舊對話即可從 SPEC、Phase State、Handoff 與 Repository 重建必要上下文。

## 19. 開發前待確認事項

1. 支援的 Revit 年份，以及是否需同時支援多版本。
2. 採用的建築技術規則條文、適用地區、版本與生效日期。
3. Area Scheme、Area Color Scheme、View Template、Legend Template、Title Block 的公司標準。
4. 防火時效與門窗防火屬性的既有 Shared Parameter GUID。（`防火檢討_遮煙性能`（YESNO，GUID `…000f`，門／窗／帷幕嵌板類型）已定義在 `assets/SharedParameters/`：第 79 條之 2 對昇降機道防火設備與管道間維修門要求的遮煙性能（第 1 條第 45 款）沒有既有參數可借用，見 [垂直區劃](rules/vertical-compartment.md) §6。同一輪起 `防火檢討_設計防火時效` 也要綁到**門**，管道間維修門的一小時時效由它提供。公司既有 GUID 若與此不同仍待確認。）
5. 防火時效提供值的單位與資料型態（分鐘、文字代碼或列舉）。
6. 區劃面積規則所需的用途、構造、樓層、灑水設備等輸入來源。（用途的**用字**已議定其中會改變判定的部分——第 79 條之 2 第 1 項的五種垂直區劃，見 [`zone.use` 用字表](rules/zone-use-vocabulary.md)；其餘用途仍為自由文字。那五種用字同時決定一個區劃要受第 79 條之 2 的哪些附加要求，見 [垂直區劃](rules/vertical-compartment.md) §3.2。建築物用途類組（`building.use`）另有正規形與寫法折疊，第 83 條的Ｈ－２組但書據以比對，見 [`building.use` 寫法正規化](rules/building-use-groups.md)。第 79 條之 1 另議定六個用字（觀眾席、生產線、教室、體育館、零售市場、停車空間），它們**不**豁免面積、只產生人工覆核，且其中三個要併看 `building.use`，見 [第 79 條之 1 面積免除](rules/article-79-1-area-exemption.md)。來源本身仍待確認。）
7. 防火區劃邊界的實際判定方式，以及柱、梁、板是否依相交、邊界或服務區域納入。
8. Legend 自動化在目標 Revit API 版本的限制與可接受的樣板替代方案。
9. 是否納入 Linked Model、Design Option、Phase、Group 與 Worksharing。
10. Sheet 版型、視埠座標、圖號規則及重複視圖的處理政策。
11. 實際負責開啟新 Session 的 CLI Hook／Agent-HQ／Orchestrator，以及其事件接收與啟動命令。
12. Repository 的分支策略、允許 Agent commit 的分支，以及是否由人員負責 push／PR／merge。

