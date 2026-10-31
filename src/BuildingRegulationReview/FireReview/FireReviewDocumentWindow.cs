using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using Autodesk.Revit.UI;
using BuildingRegulationReview.Application.Documentation;
using BuildingRegulationReview.Documentation;
using UIApplication = Autodesk.Revit.UI.UIApplication;

namespace BuildingRegulationReview.FireReview
{
    /// <summary>
    /// 圖說製作 (spec 12): the one window of the panel item. It reads the package's stored run, says
    /// whether a 圖說 may be produced from it, and runs the use case — as a preview that changes
    /// nothing, or for real.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Modeless, like 開始檢討's window: everything that touches the model goes through
    /// <see cref="Post"/>, which runs the handler on Revit's API context. That context is also the
    /// WPF UI thread, so the window does not repaint while a run is under way — the status line is
    /// set before the work is posted, not after it returns.
    /// </para>
    /// <para>
    /// It decides nothing about the model. Whether the result may be issued is
    /// <see cref="DocumentationEligibility"/>'s answer and the use case asks it again, so the greyed
    /// out button is a convenience, not the rule (AGENT.md §3).
    /// </para>
    /// </remarks>
    internal sealed class FireReviewDocumentWindow : Window
    {
        // The one palette every review window shares (DESIGN.md §2.6, §4.1).
        private static readonly Brush FailBrush = ReviewBrushes.Fail;
        private static readonly Brush PendingBrush = ReviewBrushes.Pending;
        private static readonly Brush PassBrush = ReviewBrushes.Pass;
        private static readonly Brush MutedBrush = ReviewBrushes.Muted;
        private static readonly Brush HeadingBrush = ReviewBrushes.Heading;
        private static readonly Brush PanelBrush = ReviewBrushes.Panel;

        private readonly Guid _packageId;

        private readonly TextBlock _header = new TextBlock
            { FontSize = 14, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };

        private readonly TextBlock _verdict = new TextBlock
            { FontSize = 13, Margin = new Thickness(0, 6, 0, 0), TextWrapping = TextWrapping.Wrap };

        private readonly TextBlock _status = new TextBlock
            { Foreground = MutedBrush, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };

        /// <summary>
        /// 圖說設定: the shared editor for every <see cref="DocumentationSettings"/> field, collapsed
        /// until the user wants it (DESIGN.md §4.1). The window keeps no settings of its own — what
        /// each button runs with is read out of here at the moment it is pressed.
        /// </summary>
        private readonly DocumentationSettingsEditor _settings = new DocumentationSettingsEditor();

        private readonly CheckBox _relayout = new CheckBox
        {
            Content = "重新排版（不保留先前手動移動過的視埠位置）",
            Margin = new Thickness(0, 10, 0, 8),
            ToolTip = "勾選後，圖紙上的視埠一律照圖框樣板重新擺放；不勾選時，先前手動移動過的視埠會留在原位。"
        };

        private readonly Button _rescan = new Button
            { Content = "重新檢查", Padding = new Thickness(10, 2, 10, 2), Margin = new Thickness(0, 0, 6, 0) };

        private readonly Button _preview = new Button
        {
            Content = "預覽",
            Padding = new Thickness(10, 2, 10, 2),
            Margin = new Thickness(0, 0, 6, 0),
            IsEnabled = false,
            ToolTip = "完整跑一次圖說製作並回報結果，最後整批復原；模型不會留下任何變更。"
        };

        private readonly Button _arrange = new Button
        {
            Content = "排版預覽",
            Padding = new Thickness(10, 2, 10, 2),
            Margin = new Thickness(0, 0, 6, 0),
            IsEnabled = false,
            ToolTip = "先試算一次圖說，在圖紙上拖曳視埠安排位置；按「確定」後就照那個排版產生圖說。"
        };

        private readonly Button _produce = new Button
        {
            Content = "產生圖說",
            Padding = new Thickness(10, 2, 10, 2),
            Margin = new Thickness(0, 0, 6, 0),
            IsEnabled = false,
            ToolTip = "建立或更新這個工作包的檢討圖例與圖紙，整段算一個復原步驟。"
        };

        private readonly Button _copy = new Button
        {
            Content = "複製結果",
            Padding = new Thickness(10, 2, 10, 2),
            Margin = new Thickness(0, 0, 6, 0),
            IsEnabled = false
        };

        private readonly StackPanel _reportBody = new StackPanel { Margin = new Thickness(12, 8, 12, 12) };

        private readonly ScrollViewer _report = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Background = PanelBrush
        };

        private FireReviewScan _scan;
        private DocumentationEligibility _eligibility;

        /// <summary>What 複製結果 puts on the clipboard: the report exactly as it reads.</summary>
        private string _reportText = string.Empty;

        private bool _busy;

        public FireReviewDocumentWindow(Guid packageId, string packageLabel)
        {
            _packageId = packageId;

            Title = "防火檢討圖說製作";
            Width = 820;
            Height = 620;
            MinWidth = 620;
            MinHeight = 420;
            ShowInTaskbar = false;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;

            _header.Text = string.IsNullOrWhiteSpace(packageLabel)
                ? "防火檢討圖說製作"
                : "防火檢討圖說製作：" + packageLabel;

            _rescan.Click += (_, __) => RequestScan();
            _preview.Click += (_, __) => RequestProduce(dryRun: true);
            _arrange.Click += (_, __) => RequestLayoutPreview();
            _produce.Click += (_, __) => RequestProduce(dryRun: false);
            _copy.Click += (_, __) => CopyReport();

            _report.Content = _reportBody;

            var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
            buttons.Children.Add(_rescan);
            buttons.Children.Add(_preview);
            buttons.Children.Add(_arrange);
            buttons.Children.Add(_produce);
            buttons.Children.Add(_copy);
            buttons.Children.Add(_status);

            var grid = new Grid { Margin = new Thickness(16) };
            for (var row = 0; row < 5; row++)
                grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            Add(grid, _header, 0);
            Add(grid, _verdict, 1);
            Add(grid, _settings, 2);
            Add(grid, _relayout, 3);
            Add(grid, buttons, 4);
            Add(grid, _report, 5);

            Content = grid;

            ShowVerdict("按「重新檢查」讀取這個工作包的檢討結果。", MutedBrush);
        }

        /// <summary>
        /// Runs the handler in Revit's API context. Set by the command that opened the window; the
        /// window itself never touches the model.
        /// </summary>
        public Action<Action<UIApplication>> Post { get; set; }

        /// <summary>
        /// Reads the package's stored run and reports whether it can be documented. Called once when
        /// the window opens and again by 重新檢查.
        /// </summary>
        public void RequestScan()
        {
            // A missing Post would leave the window 忙碌 for ever, with every button greyed out and
            // nothing on the way to re-enable them.
            if (_busy || Post == null) return;

            SetBusy(true, "正在讀取檢討結果…");
            Post(application =>
            {
                try
                {
                    var document = application.ActiveUIDocument?.Document;
                    if (document == null)
                    {
                        SetBusy(false, string.Empty);
                        ShowVerdict("找不到作用中的 Revit 專案。", FailBrush);
                        return;
                    }

                    // The dropdowns are filled from the same request as the scan: both are reads of
                    // the model and neither may happen anywhere but here (ARCHITECTURE §6.2.13).
                    _settings.ShowChoices(FireReviewDocumentModel.ReadChoices(document));

                    // acceptRuleSetUpdate is false on purpose: 圖說製作 prints a stored run, and
                    // switching the project to today's rule version is 開始檢討's decision to offer,
                    // not this one's.
                    var scan = FireReviewModel.TryScan(document, _packageId, acceptRuleSetUpdate: false);
                    Apply(scan);
                    SetBusy(false, string.Empty);
                }
                finally
                {
                    ReleaseBusy();
                }
            });
        }

        private void RequestProduce(bool dryRun)
        {
            if (_busy || _scan == null || Post == null) return;

            var mode = _relayout.IsChecked == true ? SheetLayoutMode.Relayout : SheetLayoutMode.KeepManualPositions;
            if (!TryReadSettings(out var settings)) return;

            SetBusy(true, dryRun ? "正在試算圖說…" : "正在產生圖說…");
            Post(application =>
            {
                try
                {
                    var document = application.ActiveUIDocument?.Document;
                    if (document == null)
                    {
                        SetBusy(false, string.Empty);
                        ShowVerdict("找不到作用中的 Revit 專案，這次沒有產生圖說。", FailBrush);
                        return;
                    }

                    var result = FireReviewDocumentModel.TryProduce(document, _scan, settings, mode, dryRun);

                    // The package now remembers its sheet and its legend views. Keeping that on the
                    // scan is what makes a second 產生圖說 update the same sheet instead of creating
                    // another one (spec 12.4「重跑不新增重複 Sheet」).
                    if (!dryRun && result.Package != null) _scan.Package = result.Package;

                    Apply(result);
                    SetBusy(false, string.Empty);
                }
                finally
                {
                    ReleaseBusy();
                }
            });
        }

        /// <summary>
        /// 排版預覽 (spec 12.3「建立前顯示視埠位置預覽與碰撞檢查」): a run that changes nothing, the
        /// arrangement it produced shown for the user to move things around in, and then — only if
        /// they accept it — the real run, built from exactly what they confirmed.
        /// </summary>
        /// <remarks>
        /// The dialog is shown inside the request, which is Revit's API context and also the WPF UI
        /// thread, so the trial run, the arranging and the real run are one operation: nothing of
        /// the model can change under the arrangement between it being drawn and it being built.
        /// </remarks>
        private void RequestLayoutPreview()
        {
            if (_busy || _scan == null || Post == null) return;

            var mode = _relayout.IsChecked == true ? SheetLayoutMode.Relayout : SheetLayoutMode.KeepManualPositions;
            if (!TryReadSettings(out var settings)) return;

            SetBusy(true, "正在試算排版…");
            Post(application =>
            {
                try
                {
                    var document = application.ActiveUIDocument?.Document;
                    if (document == null)
                    {
                        SetBusy(false, string.Empty);
                        ShowVerdict("找不到作用中的 Revit 專案，這次沒有產生圖說。", FailBrush);
                        return;
                    }

                    var trial = FireReviewDocumentModel.TryProduce(document, _scan, settings, mode, dryRun: true);
                    if (trial.Blocked != null || trial.Layout == null)
                    {
                        // Nothing to arrange: the trial says why, in its own words.
                        Apply(trial);
                        SetBusy(false, string.Empty);
                        return;
                    }

                    var preview = new SheetLayoutPreviewWindow(
                        trial.Layout,
                        "防火檢討圖說排版預覽",
                        "這是試算出來的排版，模型目前還沒有變更；按「確定」後才會依這個排版產生圖說。");

                    // Owned by Revit's main window, not by this one. A modal dialog only disables its
                    // owner, and the window that must not take input while the arrangement is being
                    // confirmed is Revit's: what makes 「確認的是舊模型、做出來的是新模型」 impossible
                    // (ARCHITECTURE §6.2.11) is that nothing can reach the model in between, and
                    // owning only this tool window would leave Revit itself clickable behind it.
                    new WindowInteropHelper(preview).Owner = application.MainWindowHandle;

                    if (preview.ShowDialog() != true)
                    {
                        Apply(trial);
                        SetBusy(false, "已取消排版，模型沒有變更。");
                        return;
                    }

                    var result = FireReviewDocumentModel.TryProduce(
                        document, _scan, settings, mode, dryRun: false, preview.Placements);

                    // No dryRun test beside it, unlike RequestProduce: this run is the real one by
                    // definition — the trial above was the preview, and the user accepted it.
                    if (result.Package != null) _scan.Package = result.Package;

                    Apply(result);
                    SetBusy(false, string.Empty);
                }
                finally
                {
                    ReleaseBusy();
                }
            });
        }

        /// <summary>
        /// The 圖說設定 the user has typed, or false with the first thing wrong with them shown and the
        /// panel opened on it. Nothing is posted to the model until they are valid, so a mistyped
        /// field never reaches <see cref="DocumentationSettings"/>'s own range checks.
        /// </summary>
        private bool TryReadSettings(out DocumentationSettings settings)
        {
            if (_settings.TryBuild(out settings, out var error)) return true;

            _settings.IsExpanded = true;
            _status.Text = error;
            _status.Foreground = FailBrush;
            return false;
        }

        /// <summary>What the scan found: the verdict line, and which buttons it allows.</summary>
        private void Apply(FireReviewScan scan)
        {
            _scan = scan;
            _reportBody.Children.Clear();
            _reportText = string.Empty;
            _copy.IsEnabled = false;

            if (scan == null || scan.Failure != null)
            {
                _eligibility = null;
                ShowVerdict(scan?.Failure ?? "讀取檢討結果失敗。", FailBrush);
                UpdateButtons();
                return;
            }

            // BuildOrDefault, not TryReadSettings: a mistyped field must not turn 讀取檢討結果 into a
            // validation error — the only thing the settings change here is how the summary's areas
            // are rounded, and the buttons report the mistake when one is pressed.
            _eligibility = FireReviewDocumentModel.Read(scan, _settings.BuildOrDefault());
            UpdateButtons();

            if (_eligibility.Blocked != null) ShowVerdict(_eligibility.Blocked, FailBrush);
            else if (_eligibility.StaleBlock != null) ShowVerdict(_eligibility.StaleBlock, PendingBrush);
            else ShowVerdict("這個工作包的檢討結果可以產生圖說：" + _eligibility.Summary, PassBrush);
        }

        /// <summary>What the run did, as the shared report reads it.</summary>
        private void Apply(FireReviewDocumentResult result)
        {
            var report = DocumentationReport.Of(
                result.Blocked, result.IsPreview, result.Summary, result.Sheet, result.Notes, result.Layout, result.Saved);

            _reportText = report.Text;
            _copy.IsEnabled = true;

            ShowVerdict(report.Headline, report.IsBlocked ? FailBrush : report.IsPreview ? PendingBrush : PassBrush);

            _reportBody.Children.Clear();
            foreach (var section in report.Sections)
            {
                _reportBody.Children.Add(new TextBlock
                {
                    Text = section.Title,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = HeadingBrush,
                    Margin = new Thickness(0, 10, 0, 2),
                    TextWrapping = TextWrapping.Wrap
                });

                foreach (var line in section.Lines)
                {
                    _reportBody.Children.Add(new TextBlock
                    {
                        Text = "・" + line,
                        Margin = new Thickness(8, 1, 0, 1),
                        TextWrapping = TextWrapping.Wrap
                    });
                }
            }
        }

        private void UpdateButtons()
        {
            _preview.IsEnabled = !_busy && _eligibility != null && _eligibility.CanPreview;

            // 過期 may be previewed but not issued (spec 12.4): the preview writes nothing, and it is
            // the only way to see which lines carry 〔需更新〕 before re-running the review.
            _produce.IsEnabled = !_busy && _eligibility != null && _eligibility.CanIssue;

            // 排版預覽 ends in a real run, so it is offered exactly where 產生圖說 is. A 過期 result's
            // layout is still visible — the 預覽 report lists every viewport and every collision.
            _arrange.IsEnabled = _produce.IsEnabled;
        }

        private void SetBusy(bool busy, string status)
        {
            _busy = busy;
            _rescan.IsEnabled = !busy;
            _settings.SetFieldsEnabled(!busy);
            _status.Text = status;
            _status.Foreground = MutedBrush;
            UpdateButtons();
        }

        /// <summary>
        /// Clears 忙碌 for a request that ended without clearing it itself — an exception on its way
        /// out of the handler, which <c>FireReviewDocumentCommand</c> reports in a dialog of its own.
        /// </summary>
        /// <remarks>
        /// Every request sets 忙碌 before it posts and clears it on each of its own paths, so this
        /// does nothing in the ordinary case. It exists for the paths nobody wrote: a model read that
        /// throws (<see cref="FireReviewDocumentModel.ReadChoices"/> is not a Try- method) or the
        /// modal preview failing to open. Without it the window would keep every button greyed out
        /// with nothing left to re-enable them, and closing and reopening it would be the only way on.
        /// </remarks>
        private void ReleaseBusy()
        {
            if (!_busy) return;

            // The reason is in the dialog the command is about to show; repeating a guess at it here
            // would only risk contradicting it.
            SetBusy(false, "這次的操作沒有完成。");
        }

        private void ShowVerdict(string text, Brush brush)
        {
            _verdict.Text = text;
            _verdict.Foreground = brush;
        }

        private void CopyReport()
        {
            if (string.IsNullOrEmpty(_reportText)) return;

            try
            {
                Clipboard.SetText(_reportText);
                _status.Text = "已複製結果。";
            }
            catch (Exception exception)
            {
                // Another process can own the clipboard; that is not worth a dialog.
                _status.Text = "複製失敗：" + exception.Message;
            }
        }

        private static void Add(Grid grid, UIElement element, int row)
        {
            Grid.SetRow(element, row);
            grid.Children.Add(element);
        }
    }
}
