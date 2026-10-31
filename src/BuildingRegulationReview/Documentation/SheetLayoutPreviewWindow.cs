using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using BuildingRegulationReview.Application.Documentation;

namespace BuildingRegulationReview.Documentation
{
    /// <summary>
    /// 排版預覽 (spec 12.3「建立前顯示視埠位置預覽與碰撞檢查」): the paper, the viewports on it, and
    /// everything wrong with where they are. Shared by every tool that lays a sheet out — the 第 164
    /// 條 drawing command and 防火檢討圖說製作 (DESIGN.md §4.1).
    /// </summary>
    /// <remarks>
    /// <para>
    /// The window displays and drags; it works nothing out. Every position it shows, every collision
    /// it reports and 「重新排版」 itself are <see cref="SheetLayout"/>'s answers, so the preview
    /// cannot disagree with the sheet that is built from it (DESIGN.md §4.1「視窗只負責顯示與拖曳，
    /// 不要再自己算一套」). A drag is <see cref="SheetLayout.WithSlotMovedTo"/>; what the caller reads
    /// back is <see cref="Placements"/>, which <see cref="SheetLayout.Arrange"/> takes as its manual
    /// positions.
    /// </para>
    /// <para>
    /// Paper is millimetres here as it is in the layout; pixels appear only in
    /// <see cref="_pixelsPerMm"/> and the drawing that uses it. Revit's feet stay on the far side of
    /// the caller (AGENT.md §3).
    /// </para>
    /// <para>
    /// 確定 is refused while a blocking issue stands, because the sheet would not be built either:
    /// <see cref="SheetAssemblyPlan"/> places nothing from a layout whose
    /// <see cref="SheetLayout.CanBePlaced"/> is false. The reason is on the button and in the list.
    /// </para>
    /// </remarks>
    internal sealed class SheetLayoutPreviewWindow : Window
    {
        private const double MaxCanvasWidthPixels = 760;
        private const double MaxCanvasHeightPixels = 520;

        /// <summary>
        /// The smallest a viewport is drawn at. It applies to the drawing only — what the layout
        /// reports, what a drag moves and what the caller reads back are the true millimetres — so a
        /// slot the paper squeezed to nothing is still visible and still grabbable instead of
        /// disappearing with no way to drag it out.
        /// </summary>
        private const double MinBoxPixels = 8;

        private static readonly Brush PaperBrush = Brushes.White;

        // The paper's own greys stay here: they are this drawing's, and nothing else paints a
        // reserved strip or a content outline.
        private static readonly Brush ReservedBrush = new SolidColorBrush(Color.FromRgb(0xE4, 0xE4, 0xE4));
        private static readonly Brush ContentOutlineBrush = new SolidColorBrush(Color.FromRgb(0xBB, 0xBB, 0xBB));
        private static readonly Brush BoxBorderBrush = Brushes.DimGray;

        // An issue that blocks is the same red as 未符合 and a warning the same amber as 待確認: a
        // user reads these beside the window that reported them (DESIGN.md §2.6, §4.1).
        private static readonly Brush BlockingBrush = ReviewBrushes.Fail;
        private static readonly Brush WarningBrush = ReviewBrushes.Pending;
        private static readonly Brush PassBrush = ReviewBrushes.Pass;
        private static readonly Brush MutedBrush = ReviewBrushes.Muted;
        private static readonly Brush PanelBrush = ReviewBrushes.Panel;

        private readonly Canvas _canvas;
        private readonly StackPanel _issueList = new StackPanel();
        private readonly TextBlock _summary = new TextBlock
            { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) };

        private readonly Button _ok = new Button
            { Content = "確定", Padding = new Thickness(14, 4, 14, 4), Margin = new Thickness(8, 0, 0, 0), IsDefault = true };

        private readonly Button _reset = new Button
            { Content = "重新排版", Padding = new Thickness(12, 4, 12, 4) };

        private readonly Dictionary<string, Border> _boxes = new Dictionary<string, Border>(StringComparer.Ordinal);

        private readonly double _pixelsPerMm;
        private readonly double _paperHeightMm;

        private SheetLayout _layout;

        /// <param name="layout">
        /// The arrangement to show. It already carries whatever the adapter could only find out by
        /// opening the document (<see cref="SheetLayout.WithReportedIssues"/>), and those issues
        /// survive 「重新排版」.
        /// </param>
        /// <param name="title">The window's title; the default names what every caller is doing.</param>
        /// <param name="intro">
        /// One line above the paper, for what only the calling tool knows — which run this is
        /// arranging, or what pressing 確定 will go on to do.
        /// </param>
        public SheetLayoutPreviewWindow(SheetLayout layout, string title = null, string intro = null)
        {
            _layout = layout ?? throw new ArgumentNullException(nameof(layout));

            Title = string.IsNullOrWhiteSpace(title) ? "圖說排版預覽" : title;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            SizeToContent = SizeToContent.WidthAndHeight;

            var template = _layout.Template;
            _paperHeightMm = template.PaperHeightMm;
            _pixelsPerMm = Math.Min(
                MaxCanvasWidthPixels / template.PaperWidthMm,
                MaxCanvasHeightPixels / template.PaperHeightMm);

            _canvas = new Canvas
            {
                Width = template.PaperWidthMm * _pixelsPerMm,
                Height = template.PaperHeightMm * _pixelsPerMm,
                Background = PaperBrush,
                ClipToBounds = true
            };

            DrawPaper(template);
            foreach (var slot in _layout.Slots) _boxes[slot.Key] = AddBox(slot);

            Content = BuildContent(intro);
            Refresh();
        }

        /// <summary>The arrangement as it now stands, with every issue re-checked after every drag.</summary>
        public SheetLayout Layout => _layout;

        /// <summary>
        /// Where the user left every viewport, in the shape <see cref="SheetLayout.Arrange"/> takes
        /// its manual positions in: hand this back to the run and the sheet is the one that was
        /// confirmed here.
        /// </summary>
        public IReadOnlyDictionary<string, SheetRegion> Placements => _layout.Regions;

        // ---- building the window --------------------------------------------------------------

        private UIElement BuildContent(string intro)
        {
            var root = new StackPanel { Margin = new Thickness(16) };

            if (!string.IsNullOrWhiteSpace(intro))
                root.Children.Add(new TextBlock
                {
                    Text = intro,
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0, 0, 0, 6),
                    MaxWidth = MaxCanvasWidthPixels + 320
                });

            root.Children.Add(new TextBlock
            {
                Text = "拖曳圖紙上的色塊安排視埠位置；下方會隨著移動重新檢查重疊與邊界。",
                TextWrapping = TextWrapping.Wrap,
                Foreground = MutedBrush,
                Margin = new Thickness(0, 0, 0, 10)
            });

            var paper = new Border
            {
                BorderBrush = Brushes.Black,
                BorderThickness = new Thickness(1),
                Child = _canvas,
                VerticalAlignment = VerticalAlignment.Top
            };

            var issues = new ScrollViewer
            {
                Width = 300,
                Height = _canvas.Height,
                Margin = new Thickness(12, 0, 0, 0),
                Background = PanelBrush,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Content = new StackPanel
                {
                    Margin = new Thickness(10, 8, 10, 10),
                    Children =
                    {
                        new TextBlock
                        {
                            Text = "碰撞與邊界檢查",
                            FontWeight = FontWeights.SemiBold,
                            Margin = new Thickness(0, 0, 0, 6)
                        },
                        _issueList
                    }
                }
            };

            var middle = new StackPanel { Orientation = Orientation.Horizontal };
            middle.Children.Add(paper);
            middle.Children.Add(issues);
            root.Children.Add(middle);
            root.Children.Add(_summary);

            _reset.Click += (sender, args) =>
            {
                _layout = _layout.Rearranged();
                Refresh();
            };
            _ok.Click += (sender, args) => DialogResult = true;

            var cancel = new Button
            {
                Content = "取消",
                Padding = new Thickness(14, 4, 14, 4),
                Margin = new Thickness(8, 0, 0, 0),
                IsCancel = true
            };

            var buttons = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 12, 0, 0)
            };
            buttons.Children.Add(_reset);
            buttons.Children.Add(cancel);
            buttons.Children.Add(_ok);
            root.Children.Add(buttons);

            return root;
        }

        /// <summary>
        /// The paper itself: the margins the automatic layout works inside, and the strips the title
        /// block keeps for itself. Drawn once — none of it moves when a viewport does.
        /// </summary>
        private void DrawPaper(SheetLayoutTemplate template)
        {
            foreach (var reserved in template.ReservedRegions)
            {
                var strip = new Border { Background = ReservedBrush, IsHitTestVisible = false };
                Place(strip, reserved);
                _canvas.Children.Add(strip);
            }

            var content = template.ContentRegion;
            if (!content.IsEmpty)
            {
                var outline = new Border
                {
                    BorderBrush = ContentOutlineBrush,
                    BorderThickness = new Thickness(1),
                    IsHitTestVisible = false
                };
                Place(outline, content);
                _canvas.Children.Add(outline);
            }
        }

        private Border AddBox(ViewportSlot slot)
        {
            var box = new Border
            {
                Background = Fill(slot.Kind),
                BorderBrush = BoxBorderBrush,
                BorderThickness = new Thickness(1.5),
                Cursor = Cursors.SizeAll,
                ClipToBounds = true,
                Child = new TextBlock
                {
                    TextWrapping = TextWrapping.Wrap,
                    TextAlignment = TextAlignment.Center,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(2)
                }
            };

            EnableDrag(box, slot.Key);
            _canvas.Children.Add(box);
            return box;
        }

        private static Brush Fill(SheetSlotKind kind)
        {
            switch (kind)
            {
                case SheetSlotKind.ReviewPlan: return new SolidColorBrush(Color.FromRgb(0xCF, 0xE2, 0xF3));
                case SheetSlotKind.SingleLineDiagram: return new SolidColorBrush(Color.FromRgb(0xD9, 0xEA, 0xD3));
                case SheetSlotKind.Schedule: return new SolidColorBrush(Color.FromRgb(0xE6, 0xD9, 0xF2));
                default: return new SolidColorBrush(Color.FromRgb(0xFF, 0xF2, 0xCC));
            }
        }

        // ---- dragging --------------------------------------------------------------------------

        /// <summary>
        /// Moving a box is <see cref="SheetLayout.WithSlotMovedTo"/>, in millimetres: the pixels only
        /// say how far the mouse went. The centre is kept on the paper, so a viewport cannot be
        /// dragged off the sheet and then reported for being off it.
        /// </summary>
        private void EnableDrag(Border box, string key)
        {
            Point? dragStart = null;

            box.MouseLeftButtonDown += (sender, args) =>
            {
                dragStart = args.GetPosition(_canvas);
                box.CaptureMouse();
                args.Handled = true;
            };

            box.MouseMove += (sender, args) =>
            {
                if (dragStart == null || args.LeftButton != MouseButtonState.Pressed) return;

                var slot = _layout.Slot(key);
                if (slot == null) return;

                var position = args.GetPosition(_canvas);
                var centerXMm = slot.Region.CenterXMm + ((position.X - dragStart.Value.X) / _pixelsPerMm);

                // Y is up on paper and down in pixels, which is the one place this window has to
                // know the difference.
                var centerYMm = slot.Region.CenterYMm - ((position.Y - dragStart.Value.Y) / _pixelsPerMm);

                _layout = _layout.WithSlotMovedTo(
                    key,
                    OnPaper(centerXMm, slot.Region.WidthMm, _layout.Template.PaperWidthMm),
                    OnPaper(centerYMm, slot.Region.HeightMm, _paperHeightMm));

                dragStart = position;
                Refresh();
            };

            box.MouseLeftButtonUp += (sender, args) =>
            {
                dragStart = null;
                box.ReleaseMouseCapture();
            };
        }

        /// <summary>
        /// The centre, moved back far enough that the box is wholly on the paper. A box wider than
        /// the paper cannot be: it is centred instead, which is where the layout's own
        /// 「超出邊界」 report will find it.
        /// </summary>
        private static double OnPaper(double centerMm, double lengthMm, double paperMm)
        {
            if (lengthMm >= paperMm) return paperMm / 2;

            var half = lengthMm / 2;
            return Math.Min(Math.Max(centerMm, half), paperMm - half);
        }

        // ---- what the window shows -------------------------------------------------------------

        /// <summary>
        /// Everything the window shows, read off <see cref="_layout"/> again: the boxes, what the
        /// boxes say, the issue list, the status line and whether 確定 is allowed. Called after every
        /// drag, so one reading of the layout drives all of it.
        /// </summary>
        private void Refresh()
        {
            var blocking = new HashSet<string>(
                _layout.BlockingIssues.SelectMany(issue => issue.SlotKeys), StringComparer.Ordinal);
            var warned = new HashSet<string>(
                _layout.Warnings.SelectMany(issue => issue.SlotKeys), StringComparer.Ordinal);

            foreach (var slot in _layout.Slots)
            {
                Border box;
                if (!_boxes.TryGetValue(slot.Key, out box)) continue;

                Place(box, slot.Region);
                box.BorderBrush = blocking.Contains(slot.Key)
                    ? BlockingBrush
                    : warned.Contains(slot.Key) ? WarningBrush : BoxBorderBrush;
                box.BorderThickness = new Thickness(
                    blocking.Contains(slot.Key) || warned.Contains(slot.Key) ? 2.5 : 1.5);

                var label = (TextBlock)box.Child;
                label.Text = Caption(slot);
                box.ToolTip = slot.ToString();
            }

            _issueList.Children.Clear();
            if (_layout.Issues.Count == 0)
                _issueList.Children.Add(new TextBlock
                {
                    Text = "沒有重疊、超出邊界或放不下的問題。",
                    Foreground = PassBrush,
                    TextWrapping = TextWrapping.Wrap
                });
            else
                foreach (var issue in _layout.Issues)
                    _issueList.Children.Add(new TextBlock
                    {
                        Text = (issue.IsBlocking ? "● " : "○ ") + issue.Text,
                        Foreground = issue.IsBlocking ? BlockingBrush : WarningBrush,
                        TextWrapping = TextWrapping.Wrap,
                        Margin = new Thickness(0, 0, 0, 6)
                    });

            _summary.Text = _layout.Summary;
            _summary.Foreground = _layout.CanBePlaced ? MutedBrush : BlockingBrush;

            _ok.IsEnabled = _layout.CanBePlaced;
            _ok.ToolTip = _layout.CanBePlaced
                ? "照這個排版繼續。"
                : "還有必須處理的問題，請移動視埠或按「重新排版」：" + _layout.BlockingIssues.First().Message;

            _reset.IsEnabled = _layout.HasManualPositions;
            _reset.ToolTip = _layout.HasManualPositions
                ? "放棄手動移動過的位置，全部照圖框樣板重新安排。"
                : "目前所有視埠都是工具自動安排的位置。";
        }

        /// <summary>What a box says: what it is, how big it is on the paper, and who put it there.</summary>
        private static string Caption(ViewportSlot slot) => string.Format(
            CultureInfo.InvariantCulture,
            "{0}\n{1:0} × {2:0} mm{3}",
            slot.Label,
            slot.Region.WidthMm,
            slot.Region.HeightMm,
            slot.Placement == SheetSlotPlacement.Manual ? "\n（人工位置）" : string.Empty);

        /// <summary>
        /// Puts a rectangle of paper on the canvas. Millimetres from the bottom-left of the sheet
        /// become pixels from the top-left, which is the only conversion in this window.
        /// </summary>
        private void Place(FrameworkElement element, SheetRegion region)
        {
            element.Width = Math.Max(MinBoxPixels, region.WidthMm * _pixelsPerMm);
            element.Height = Math.Max(MinBoxPixels, region.HeightMm * _pixelsPerMm);
            Canvas.SetLeft(element, region.LeftMm * _pixelsPerMm);
            Canvas.SetTop(element, (_paperHeightMm - region.TopMm) * _pixelsPerMm);
        }
    }
}
