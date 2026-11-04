# DESIGN.md — 介面與共用設計原則

這份文件規定「工具長什麼樣、怎麼被操作、哪些東西要共用」。程式分層見 [`ARCHITECTURE.md`](ARCHITECTURE.md)，
開發流程見 [`AGENT.md`](AGENT.md)。

---

## 1. 三個操作入口，一條執行路徑

```text
人  ── Ribbon「開啟檢討面板」──▶ 檢討面板（Dockable Pane）──┐
                                                          ├─▶ 工具 use case（無 UI）──▶ Application / Domain / Revit Adapter
代理 ── MCP（building-regulation-review）──▶ MCP 工具 ─────┘
```

1. **人從檢討面板操作**：所有檢討工具都從面板啟動；Ribbon 只放「開啟檢討面板」與「AI 代理 › MCP 服務」開關。
2. **代理從 MCP 操作**：每個工具都有對應的 MCP 工具（[`docs/tools/mcp-server/SPEC.md`](docs/tools/mcp-server/SPEC.md)）。
3. **兩邊走同一段 use case**：面板按鈕與 MCP 工具只是外殼，判定、寫入、結果格式都在 use case。
   代理用 MCP 驗證通過，就代表使用者按按鈕也得到相同結果。

## 2. 檢討面板設計原則

檢討面板是 Revit 的 Dockable Pane「建築技術規則檢討」（`ReviewPaneControl`），是所有檢討工具的唯一人工入口。
整合既有工具的需求與步驟見 [`docs/tools/review-panel/SPEC.md`](docs/tools/review-panel/SPEC.md)。

### 2.1 角色：目錄＋啟動器＋狀態，不是把所有視窗塞進去

- 面板負責：**找工具**（搜尋、分類）、**看說明**（法條、操作步驟、產出）、**按動作**、**看狀態**。
- 複雜的工作畫面（防火區劃編輯器、參數批次設定、檢討表）維持獨立視窗，由面板的動作按鈕開啟。
  不把大型表格或畫布硬塞進停駐面板，避免窄欄位不可用。
- 面板常駐開著，不得因為某個工具出錯而整個失效：單一工具的例外只影響該工具。

### 2.2 資料驅動：新增工具不改 XAML

- 面板上的工具清單、分類、法條、說明、操作步驟、預計產出全部來自 `Data/review-items.json`。
- 工具行為來自 `IReviewFeature`（註冊於 `ReviewFeatureRegistry`）。新增工具＝加一筆 JSON＋實作一個
  `IReviewFeature`，**不修改** `ReviewPaneControl.xaml`。
- 工具 ID 是唯一鍵，JSON、`IReviewFeature.Id`、文件資料夾 `docs/tools/<工具 ID>/`、MCP 工具前綴必須一致。
- 不得把某一個工具的操作說明寫死在 XAML（目前第 164 條的操作說明就是寫死的，整合時移到 JSON）。

### 2.3 一個工具＝一組有順序的動作

- 每個工具在面板上顯示為一個項目；選取後在下方顯示該工具的**動作清單**，依工作流程排序。
  例如防火檢討：`參數一鍵建立 → 區劃設定 → 參數批次設定 → 區劃編輯器 → 開始檢討`；
  第 164 條：`開始檢討 → 圖說製作`。
- 動作由 `IReviewFeature` 宣告（ID、名稱、說明、是否可用、不可用的原因），面板依宣告產生按鈕，
  不再只有固定的「開始檢討／圖說製作」兩顆。
- 動作不可用時按鈕停用，並以文字說明原因與先做哪一步（例如「需先完成開始檢討且結果為符合」）。
  （尚未實作，見 review-panel SPEC §7；目前由動作本身在執行時擋下並說明。）
- 動作名稱用動詞開頭、與實際結果一致（「開啟編輯器」開的就是編輯器，見 C-12 的教訓）。

### 2.4 狀態看得見

- 每個工具項目可顯示狀態：`未開始／進行中／完成／需更新／錯誤`（沿用防火檢討 spec §7 的五態）。
- 狀態由工具自己回報（讀模型或套件狀態），面板只負責顯示；面板開啟或文件切換時重新讀取。
- 「需更新」必須說明是什麼變了（模型、規則集、參數），不能只亮一個標誌。

### 2.5 不在 UI 執行緒改模型

- 面板是 modeless，按鈕事件內**不得**直接呼叫會修改文件的 Revit API。一律經
  `ReviewExternalEventDispatcher.Raise(featureId, action)` 進入 API context。
- Revit 忙碌（`Raise` 未被接受）時，告訴使用者「Revit 正在執行其他命令，請完成目前操作後再試一次」，不排隊重送。
- 動作開啟的 modeless 視窗（例如防火區劃檢討視窗）自己的 ExternalEvent 維持現狀；整合時不改它們的內部流程。

### 2.6 視覺與用字

- 沿用目前面板的視覺：底色 `#F5F6F7`、卡片白底＋`#DDE0E3` 細框＋圓角 4、強調色 `#246BCE`、次要文字 `#62666A`、
  標題 20pt SemiBold。新視窗沿用同一組色彩，不另訂主題——視窗端的這三個色連同三個狀態色（未符合／待確認／符合）
  都只定義在 `ReviewBrushes`（§4.1），不要在視窗裡各自寫一組色值。
- 寬度以面板最小寬度 300 px 設計，文字一律可折行，不出現水平捲軸。
- 介面文字繁體中文；法條寫法統一為「建築技術規則建築設計施工編第 N 條」。
- 元素以 Revit 元素編號（ElementId）稱呼，數值以條文單位呈現（`㎡`、`m`、`分鐘`），規則同防火檢討 spec §11.7.1。

### 2.7 結果呈現共用一套規則

- 有檢討表的工具沿用 `ReviewTable` / `ReviewTableFilter` / `ReviewEntryReport` 的呈現與篩選規則
  （防火檢討 spec §11.7.1、§11.7.2），六態結果與四個狀態帶（未符合／待確認／符合／不適用）全專案一致。
- 總狀態規則全專案一致：任何未符合 → 未符合；無未符合但有資料不足或待覆核 → 待確認；其餘才是符合。
- 判定不得在 UI 推導；UI 只顯示 use case 給的結果。

## 3. Ribbon 規則

| 面板 | 按鈕 | 說明 |
| --- | --- | --- |
| 法規檢討 | 開啟檢討面板 | 唯一的人工入口 |
| AI 代理 | MCP 服務（啟動／停止） | 保留在 Ribbon，不整合進檢討面板 |

- **不再新增任何檢討工具按鈕到 Ribbon。**
- 既有的檢討按鈕已於 2026-10-30 整合進面板並移除（見 review-panel SPEC §7）。

## 4. 共用元件目錄

開發新工具前先查這張表（[`AGENT.md`](AGENT.md) 原則 4）。能用就沿用，差一點就擴充，第二個工具也用得到的新東西要登記進來。

### 4.1 面板與 UI

| 元件 | 位置 | 用途 |
| --- | --- | --- |
| 檢討面板 | `ReviewPaneControl.xaml(.cs)`、`ReviewPaneProvider` | 所有工具的入口與動作按鈕 |
| 工具目錄資料 | `Data/review-items.json`、`ReviewItem` | 面板的項目、法條、說明 |
| 工具註冊與派送 | `Features/IReviewFeature`、`ReviewFeatureAction`、`ReviewFeatureRegistry`、`ExternalEvents/ReviewExternalEventDispatcher` | 宣告工具的有序動作；面板動作 → API context |
| 套件選擇視窗 | `RegionEditor/RegionEditorDialogs.cs` 的 `PackagePickerWindow`（文字可由建構式參數覆寫） | 選擇要處理的 Area Plan／檢討套件 |
| 套件選擇流程 | `FireReview/ReviewPackagePicker.Choose`（問句、按鈕字、「沒有套件時該先做什麼」都由呼叫端傳） | 面板項目要套件時唯一的問法：Area Plan 已被刪除的套件排除並說明、只有一個就不問、完全沒有就給一句指向前一步的訊息。編輯器、檢討、圖說製作三個項目共用 |
| 文字輸入、色彩選擇 | 同上的 `TextPromptWindow`、`ZoneColorPickerWindow` | 簡單輸入對話框 |
| 檢討結果視窗 | `FireReview/FireReviewWindow.cs` | 前置檢查、進度／取消、檢討表、明細、覆寫、日誌；新工具的結果視窗以它為範本 |
| 人工覆寫對話框 | `FireReview/FireReviewOverrideDialog.cs` | 覆寫原因與註解 |
| 排版預覽視窗 | `Documentation/SheetLayoutPreviewWindow.cs` | 吃一個 `SheetLayout`（§4.2），畫出紙張、保留區與每個視埠，拖曳安排位置，隨拖曳列出重疊／超出邊界／放不下，並提供「重新排版」；有擋下的問題時「確定」停用。視窗只負責顯示與拖曳，位置與碰撞一律問 `SheetLayout`，不自己算一套。回傳 `Placements`（＝`SheetLayout.Regions`），呼叫端原樣交給 `SheetLayout.Arrange` 的人工位置就會做出使用者確認的那張圖。第 164 條圖說與防火檢討圖說製作共用 |
| 圖說設定欄位 | `Documentation/DocumentationSettingsEditor.cs` | 收合式 `Expander`「圖說設定」，`DocumentationSettings` 的十一個欄位（文字高度、面積小數位、圖號前綴、圖例寬度上限、每列最多行數、檢討表欄數、圖框、圖例樣板、是否放單線圖、紙張寬度、紙張高度）。檢討表欄數是下拉而不是數字框：只有兩個有意義的值，而每個值都是送審表的一種形狀（「雙欄（左一、二節）」／「單欄依序」），使用者不該去記哪個整數對哪一種。紙張走 `SheetLayoutTemplate.WithChosenPaper`（圖框量得出尺寸時仍以圖框為準，量不出來才用這兩個欄位），其餘版面設定由私有 `_layout` 記住 `Show` 進來的樣板帶回去。範圍一律取 `DocumentationSettings`／`SheetLayoutTemplate` 宣告的常數並以中文說明，驗不過就不組設定（`TryBuild`）；`BuildOrDefault` 給「不該因為打錯字而失敗」的讀取路徑用。自己不讀模型——兩個下拉由呼叫端在 API context 讀好 `DocumentationChoices` 再 `ShowChoices`。任何要讓使用者設定圖說版面的工具都用這個，不要各自做一組欄位 |
| 圖框與文字大小 | `Article164TitleBlockWindow` | 選圖框族群類型與文字高度（第 164 條專用，尚未共用；日後可改用上一列的 `DocumentationSettingsEditor`） |
| 視窗配色 | `ReviewBrushes.cs` | 所有檢討視窗共用的六支刷子：`Fail`（未符合）、`Pending`（待確認／需更新）、`Pass`（符合）、`Muted`（次要文字）、`Heading`（標題／強調）、`Panel`（視窗底色）。`Muted`／`Heading`／`Panel` 就是 §2.6 面板那三個色，`Fail`／`Pending`／`Pass` 是 §2.6 沒規定的狀態色。新視窗一律從這裡取，不要再各自 `new SolidColorBrush`；**模型裡**未符合的紅色仍只能從 `ReviewMarkupColors.Fail` 取，與這裡無關 |

### 4.2 Application／Domain

| 元件 | 位置 | 用途 |
| --- | --- | --- |
| 結果模型 | `Domain/Reviews/ReviewResult`、`ReviewStatus`、`ReviewEvidence`、`ReviewRun`、`ReviewOverride` | 六態結果、證據、覆寫 |
| 規則引擎 | `Domain/Rules/*`、`Application/Rules/RuleSetCompiler` 等 | 結構化、有版本的規則（JSON） |
| 檢討表與篩選 | `Application/Reviews/ReviewTable`、`ReviewTableFilter` | 統計、分組、篩選 |
| 明細與可讀文字 | `ReviewEntryReport`（含 `Subject`）、`ReviewReadableText`、`ReviewLegalReference` | 給人看的明細、條文引用；`Subject` 是檢討表與圖說共用的主體寫法（類別「Type」（元素 id）＠區劃） |
| 需更新標記 | `Application/Reviews/ReviewStaleMark` | 過期列加的〔需更新〕，檢討表與圖說共用一份字 |
| 前置檢查 | `ReviewReadiness`、`ReviewPreconditions` | 阻擋／提醒＋修正方式 |
| 失效判定 | `ReviewStaleness`、`ReviewRunValidity`、`ReviewBaselineBuilder` | 模型或規則變動後標示需更新 |
| 檢討視圖標示 | `ReviewMarkup`、`ReviewMarkupColors`、`Revit/Reviews/RevitReviewViewMarker` | 在專用視圖塗色、標示未符合；未符合的顏色（`#FF0000`）只定義在 `ReviewMarkupColors.Fail`，標示器與圖例共用 |
| 圖說版面與碰撞 | `Application/Documentation/SheetRegion`、`SheetLayoutTemplate`、`SheetSlotRequest`、`ViewportSlot`、`SheetLayout`、`SheetLayoutIssue` | 紙張（公釐）、自動排版、保留人工位置、重新排版、重疊／超出邊界／放不下的可操作錯誤。`SheetLayoutTemplate.SideColumnWidthMm` 是「非平面圖那一欄有多寬」，`Arrange` 切欄與圖例的寬度上限共用它。`SheetLayout.Regions` 是「這個排版的每個視埠在哪裡」，形狀就是 `Arrange` 吃的人工位置，所以排版可以原樣來回；`Rearranged()` 是「重新排版」（丟掉人工位置、保留 adapter 回報的問題）；`WithSlotMovedTo` 是拖曳一次；`WithMeasuredRegions` 是「用 Revit 裡視埠的**真實尺寸**取代保留的紙面並重算碰撞」，`IsMeasured` 說這組數字是量回來的還是保留值——沒有它，排版檢查的是自己保留的那塊紙而不是模型裡那個框（搭配 `ViewScaleFit`，見上一列）。換紙張只有兩條路：`WithMeasuredPaper`（圖框量到的）與 `WithChosenPaper`（使用者填的，先檢查 `MinPaperMm`～`MaxPaperMm`）——都會把圖框保留區一起重新貼齊邊界，**不要單獨呼叫 `WithPaper`**（會丟掉保留區，內容排到標題欄上）。量回來發現放不下時的那一趟重排也在這裡：`CouldRearrangeToFitMeasured` 在建出圖紙之前就答得出「量了有沒有用」（全人工位置的沙盤就省掉整趟量測），`RearrangedToFitMeasured()` 把量回的尺寸餵回去當下限、**只重排一次**（沒有任何下限被升高時原樣交回自己，呼叫端用參考相等判斷「要不要重排」），`GivesRescaledContentDifferentRoomThan(other)` 回答「重排之後檢討平面圖有沒有真的讓出空間」——側欄寬被 `ceiling` 夾住時一毫米都讓不出來，不問就會對使用者說一個從未發生的比例變更。兩邊都必須是 `Arrange` 的產物（保留區比保留區）；**保留區與量回值永遠不相等，不要拿來相比** |
| 哪一種視埠會被調比例 | `Application/Documentation/SheetSlotKinds.IsRescaled` | 「房間決定大小」還是「大小決定房間」的**單一來源**：檢討平面圖與單線圖的比例會被調到塞進配給的那塊紙（量回來超寬＝比例不夠粗，不是欄位該變大），圖例與明細表是 1:1 印出來的（調比例只會縮小幾何、不縮小文字，所以是欄位要讓給它）。`RevitSheetWriter` 決定要不要 `Rescale` 與 `SheetLayout.RearrangedToFitMeasured` 決定要不要升下限，兩層都讀它——新增 slot 種類時只改這一個 `switch` |
| 圖說內容模型 | `Application/Documentation/ReviewSummaryRow`、`ReviewSummary`、`ReviewLegendModel`、`ReviewLegend`、`DocumentationSettings` | 摘要列（拒收不可追溯文字）、由 `ReviewTable` 建出的區劃檢討摘要與圖紙註記、四區圖例與所需紙張估算（`Draw`／`SlotRequest` 都有吃 `DocumentationSettings` 的多載，寬度上限與每列行數從設定來）、由摘要與標示計畫填出圖例內容（Type 彙總、顏色說明、規則版本與執行狀態）、樣板設定 |
| 圖例的逐行版面 | `Application/Documentation/ReviewLegendModel.Draw`、`LegendDrawing`、`LegendLinePlacement` | 圖例在紙上的逐行位置（公釐、以圖例自己的左下角為原點、Y 向上）＋色塊矩形，**同時**是 `SlotRequest` 保留的尺寸與 Adapter 要畫的幾何（兩邊各算一次必定對不上，溢出視埠且沒人回報）。一列的文字自帶換行時逐行拆開，與 `LegendContent` 的比對單位相同。任何「先預覽版面、後才真的畫」的內容都可沿用這個形式 |
| 視圖要用哪個比例才塞得進版面 | `Application/Documentation/ViewScaleFit` | 視埠在紙上的大小＝視圖範圍 ÷ 視圖比例，不是能直接設的東西，所以要把視圖的比例調到內容塞得進排版給它的那塊紙。Adapter 只量「視圖在**目前**比例下印在紙上的尺寸」，`Of` 換算回 1:1 內容尺寸再取**第一個 ≥ 需求的標準級距**（`Ladder`，1～10000），所以答案與「問的時候視圖剛好在哪個比例」無關、重跑不會在兩個級距之間震盪。回 null＝沒什麼要決定的（不要動這個視圖）。`NoteFor`／`LockedFor`／`TooLargeFor` 是使用者看得到的三段字，其中 `NoteFor` 一定要講出取捨：比例是**視圖本身**的屬性，別的圖紙用到同一個視圖也會跟著改變。**刻意 1:1 的視圖（圖例）不要套這個**——改比例會縮小幾何卻不縮小文字。搭配 `SheetLayout.WithMeasuredRegions`（量回視埠真實尺寸重算碰撞）才完整 |
| 紙上的字有多寬、怎麼斷行 | `Application/Documentation/LegendTextMetrics` | `EmWidth`（全形 1 em、半形 0.55 em，全域唯一一份）、`Wrap`（超過欄寬就斷行，不丟字、續行不縮排——讀回來會被 trim）、`Cap`（真的要截才截，行尾 `…（詳見檢討表）`）。欄寬預設取 `SheetLayoutTemplate.SideColumnWidthMm`。任何要把長字串排進固定寬度的圖面文字都用這個，不要再估一次字寬 |
| 圖說設定可以挑什麼 | `Application/Documentation/DocumentationChoices` | 專案提供給「圖框」與「圖例樣板」兩個設定的候選清單，外加 `LegendHostAvailability`。`LegendHost`／`ForHost` 問 `LegendTemplateChoice.Decide`，所以下拉過濾用的主視圖種類與真的會用的那個一定一致；`LegendTemplates` 仍保留兩種視圖的樣板，警告要用。面板的兩個下拉與 MCP 回傳的 `choices` 同一份。Revit 端的讀取點只有 `FireReviewDocumentModel.ReadChoices` |
| 圖紙的圖框選擇 | `Application/Documentation/SheetTitleBlockChoice`、`SheetTitleBlockOption` | 設定指定的圖框找不到／只差大小寫／有數個同名／專案完全沒有圖框，四種情形各有明確警告且不悄悄替換；不阻擋圖紙建立。紙張尺寸與圖框保留區不在這裡，要一起交給 `SheetLayoutTemplate.WithMeasuredPaper`（或使用者填的 `WithChosenPaper`），不可以只換紙張 |
| 圖例視圖的樣板與重跑更新 | `Application/Documentation/LegendTemplateChoice`、`LegendContent`、`LegendUpdatePlan` | 指名的 View Template 找不到就退用預設並明確警告、專案沒有圖例視圖時退用繪圖視圖、重跑靠 UniqueId 找既有圖例並比對內容輸出 Create／Update／Unchanged／Remove（別的圖紙上的多餘圖例改回報不刪） |
| 圖紙與視埠的重跑更新 | `Application/Documentation/SheetAssemblyPlan`、`SheetStep`、`ViewportStep`、`ExistingSheet`、`ExistingViewport` | 重跑不新增重複圖紙：工作包記錄說「是哪一張」、受管理標記說「是不是本工具的」，沒有標記就不改寫而另建並回報；視埠靠「它顯示的視圖 UniqueId」對上 slot，位置由 `SheetLayout.Arrange` 決定（保留人工位置），只刪自己的視埠、別人的視埠擋到路時回報不動 |
| 圖紙組裝的結果 | `Application/Documentation/SheetAssemblyResult`、`SheetAssemblyResultItem`、`SheetAssemblyResult.Builder` | 一次圖紙組裝實際做了什麼，用 `SheetAssemblyPlan` 同一組 `SheetChange` 字彙說，所以結果行可以直接對上計畫行。**出口只有五個，選哪一個就是在宣告這次執行算什麼**：`Complete`（做完）、`Preview`（`dryRun`，模型沒動）、`RolledBack`（做了一半被復原）、`BlockedByMeasured`（圖紙做出來、量過、被量回的版面否決——**唯一會帶著 `MeasuredLayout` 的復原**）、`Stopped`（根本沒開始；`isPreview` 參數讓被擋下的 `dryRun` 仍報得出自己是 `dryRun`）。判斷用三個問句：`IsStopped`（這次有沒有交出圖紙，為真就該整趟不留，見 fire-review ARCHITECTURE §6.2.19）、`BlockedByLayout`（計畫階段就擋下來，在 `SheetAssemblyPlan` 上）、`BlockedByMeasuredLayout`（做出來才知道不合）——**後兩個並存不合併**，問的是同一件事對著不同時刻的事實。`MeasuredLayout` 不是 null **不等於**量過了（量不到任何視埠時回的是計畫版面），要問 `SheetLayout.IsMeasured`。任何「建圖紙並回報」的工具都用這個，不要另外定義一組結果型別 |
| 寫回前就要說的話 | `Application/Documentation/DocumentationNotes` | 還沒有計畫（因此還沒有結果 Builder）的階段怎麼對使用者說話：量紙張、讀回既有內容時的註記與需人工處理項，一路帶著走再交給結果的 `carried`；另含訊息裡長名單的截短（`Abbreviate`）。任何「先探查、後才建得出計畫」的寫回流程都可沿用 |
| 圖說結果的呈現 | `Application/Documentation/DocumentationReport`、`DocumentationReportSection` | 一次圖說製作給人看的樣子：一行標題＋模型變更／檢討摘要／圖紙排版／註記／需人工處理／逐項結果六塊。面板項目與 MCP 工具共用這一份用字（原則 1）。被擋下的理由優先於圖紙摘要；同一句話只出現一次，但只有一個階段知道的話一定出現 |
| 檢討套件 | `Domain/ReviewPackages/ReviewPackage`、`IReviewPackageRepository` | 來源視圖與衍生視圖的關聯、狀態 |
| 工具產生元素的標記與命名 | `Revit/WriteBack/ManagedElementMark`、`ReviewOutputNaming` | 重跑時找回自己建立的元素，不碰使用者的 |
| 結果型別與錯誤 | `Domain/Common/Result`、`Error`、`Diagnostics/ReviewErrorCode`、`ReviewLog` | 預期內失敗、錯誤碼、日誌 |

### 4.3 MCP

| 元件 | 位置 | 用途 |
| --- | --- | --- |
| 工具基底 | `Mcp/RevitMcpTool`（`RequireProject`、`WithDryRun`） | 在 API context 執行、dryRun 回復 |
| 派送器 | `Mcp/RevitMcpDispatcher` | 單一 ExternalEvent 佇列、忙碌偵測、逾時 |
| 協定層 | `BuildingRegulationReview.Mcp`（`McpToolRegistry`、`JsonSchema`、`McpToolArguments`、`Json*`） | 不參考 Revit，可單獨測試 |

## 5. 新工具的設計檢查表

- [ ] 工具 ID 已定，JSON、`IReviewFeature`、文件資料夾、MCP 前綴一致。
- [ ] 面板項目與動作清單已定義，未改 XAML、未加 Ribbon 按鈕。
- [ ] 每個動作都有對應的 use case，且有 MCP 工具（或在 MCP SPEC 寫明暫不開放的理由與計畫）。
- [ ] 已列出沿用的共用元件；新做的共用元件已登記到 §4。
- [ ] 結果呈現遵守 §2.7；介面遵守 §2.6。
