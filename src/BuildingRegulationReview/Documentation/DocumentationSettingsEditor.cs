using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using BuildingRegulationReview.Application.Documentation;
using BuildingRegulationReview.Application.Reviews;

namespace BuildingRegulationReview.Documentation
{
    /// <summary>
    /// 圖說設定 (spec 12.3「內容可由配置檔定義」): the eleven <see cref="DocumentationSettings"/>
    /// fields a user may set, as one collapsed <see cref="Expander"/> that any tool laying out a
    /// sheet can drop into its window (DESIGN.md §4.1).
    /// </summary>
    /// <remarks>
    /// <para>
    /// It reads the model for nothing. The two dropdowns are filled by <see cref="ShowChoices"/>
    /// from a <see cref="DocumentationChoices"/> the caller read in Revit's API context, which is
    /// also the only place they can be read — so the control stays usable with no document at all,
    /// and the lists it offers are the adapter's, never its own enumeration (AGENT.md 原則 4).
    /// </para>
    /// <para>
    /// Every range is checked here with the ranges <see cref="DocumentationSettings"/> declares, so
    /// the user is told in Chinese which field is out of range before anything is constructed. The
    /// <c>catch</c> in <see cref="TryBuild"/> is a backstop for a rule this control does not know
    /// about, and even then the exception's own words are quoted after a Chinese sentence rather
    /// than shown as the message.
    /// </para>
    /// <para>
    /// Collapsed by default because the defaults are the answer for most sheets and an open panel of
    /// eleven fields would push the verdict and the report off the top of the window.
    /// </para>
    /// </remarks>
    internal sealed class DocumentationSettingsEditor : Expander
    {
        /// <summary>What the dropdowns show for「leave it to the project」—— i.e. the setting left out.</summary>
        private const string ProjectDecidesTitleBlock = "（由專案決定）";

        private const string NoLegendTemplate = "（不套用視圖樣板）";

        private static readonly Brush MutedBrush = ReviewBrushes.Muted;

        /// <summary>
        /// The layout template of whatever <see cref="Show"/> was last given, carried through
        /// <see cref="TryBuild"/> with the paper the two paper fields ask for
        /// (<see cref="SheetLayoutTemplate.WithChosenPaper"/>). The paper is the only part of it a
        /// field edits; the margins, the gap, the plan column fraction and the title block's
        /// reserved strip have no field and would otherwise be lost on the first button press — and
        /// the default legend width limit is read off this template
        /// (<c>DocumentationSettings.LegendWidthLimitMm</c>).
        /// </summary>
        private SheetLayoutTemplate _layout;

        private readonly TextBox _textHeight = Entry(
            "圖例與圖紙上文字印在紙上的高度（公釐）。");

        private readonly TextBox _areaDecimals = Entry(
            "圖紙上所有面積統一印到幾位小數。");

        private readonly TextBox _sheetNumberPrefix = Entry(
            "圖號的前綴，後面接樓層，例如 FR-3F。不可空白。");

        private readonly TextBox _legendMaxWidth = Entry(
            "圖例印在紙上最多多寬（公釐）。留空表示用圖框樣板在平面圖旁邊留下的欄寬。");

        private readonly TextBox _paperWidth = Entry(
            "排版用的紙張寬度（公釐）。圖框量得出圖紙尺寸時以圖框為準，量不出來時用這個值排版。");

        private readonly TextBox _paperHeight = Entry(
            "排版用的紙張高度（公釐）。圖框量得出圖紙尺寸時以圖框為準，量不出來時用這個值排版。");

        private readonly TextBox _maxRowLines = Entry(
            "圖例每一列最多印幾行，超出的部分以「…（詳見檢討表）」代替。0 表示不限行數、整段印完（預設）。");

        private readonly ComboBox _titleBlock = new ComboBox
        {
            Margin = new Thickness(0, 0, 12, 6),
            MinWidth = 200,
            ToolTip = "建立圖紙要用的圖框類型，格式是「家族名 : 類型名」。選「由專案決定」時由工具挑一個並在結果裡說明用了哪一個。"
        };

        private readonly ComboBox _legendTemplate = new ComboBox
        {
            Margin = new Thickness(0, 0, 0, 6),
            MinWidth = 200,
            ToolTip = "建立圖例視圖要套用的視圖樣板。只列出可以套用到本專案圖例的樣板。"
        };

        /// <summary>
        /// 檢討表欄數 as a dropdown rather than a number box: the setting has exactly two meaningful
        /// values (<c>DocumentationSettings.MinReviewTableColumns</c> to <c>Max</c>), and each of them
        /// is a named layout from the draft the format came from — a user choosing between
        /// 「雙欄」 and 「單欄依序」 should not have to know which integer each one is.
        /// </summary>
        private readonly ComboBox _reviewTableColumns = new ComboBox
        {
            Margin = new Thickness(0, 0, 12, 6),
            MinWidth = 140,
            HorizontalAlignment = HorizontalAlignment.Left,
            ToolTip = "送審檢討表印成幾欄。「雙欄」是送審表本身的形狀：左欄一、二節，右欄三～七節。" +
                "圖例寬度上限是整張表的上限，兩欄各分到一半，所以改欄數只改斷行，不會改變圖例佔掉的紙。"
        };

        private readonly CheckBox _includeDiagram = new CheckBox
        {
            Content = "把區劃單線圖放上圖紙",
            Margin = new Thickness(0, 2, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            ToolTip = "不勾選時圖紙上只有檢討平面圖與圖例。"
        };

        private readonly Grid _fields = new Grid { Margin = new Thickness(0, 8, 0, 0) };

        private readonly TextBlock _hint = new TextBlock
        {
            Foreground = MutedBrush,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 6, 0, 0)
        };

        public DocumentationSettingsEditor()
        {
            Header = "圖說設定";
            IsExpanded = false;
            Margin = new Thickness(0, 8, 0, 0);

            _fields.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            _fields.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            _fields.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            _fields.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            for (var row = 0; row < 6; row++)
                _fields.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            // 兩個命名的版面，不是兩個數字：使用者看到的是送審表的兩種形狀（表格規格 §6）。
            _reviewTableColumns.Items.Add(new ComboBoxItem
            {
                Content = "雙欄（左一、二節）",
                Tag = DocumentationSettings.DefaultReviewTableColumns
            });
            _reviewTableColumns.Items.Add(new ComboBoxItem
            {
                Content = "單欄依序",
                Tag = DocumentationSettings.MinReviewTableColumns
            });

            Place(0, 0, "文字高度（mm）", _textHeight);
            Place(0, 2, "面積小數位", _areaDecimals);
            Place(1, 0, "圖號前綴", _sheetNumberPrefix);
            Place(1, 2, "圖例寬度上限（mm）", _legendMaxWidth);
            Place(2, 0, "圖框", _titleBlock);
            Place(2, 2, "圖例樣板", _legendTemplate);
            Place(3, 0, "紙張寬度（mm）", _paperWidth);
            Place(3, 2, "紙張高度（mm）", _paperHeight);
            Place(4, 0, "每列最多行數", _maxRowLines);
            Place(4, 2, "檢討表欄數", _reviewTableColumns);

            Grid.SetRow(_includeDiagram, 5);
            Grid.SetColumn(_includeDiagram, 0);
            Grid.SetColumnSpan(_includeDiagram, 4);
            _fields.Children.Add(_includeDiagram);

            var body = new StackPanel();
            body.Children.Add(_fields);
            body.Children.Add(_hint);
            Content = body;

            // The control opens showing the defaults rather than empty boxes, so a user who expands
            // it sees what the run would have done and changes one field.
            Show(DocumentationSettings.Default);

            // Only the dropdowns, and deliberately not ShowChoices: an empty DocumentationChoices is
            //「沒有讀過這個專案」, not「這個專案什麼都沒有」, and the notes ShowChoices writes would
            // state the second. Nothing is said about the project until it has actually been read.
            FillChoices(DocumentationChoices.Empty);
        }

        /// <summary>Puts a settings object into the fields — the defaults, or what a run last used.</summary>
        public void Show(DocumentationSettings settings)
        {
            if (settings == null) throw new ArgumentNullException(nameof(settings));

            _layout = settings.Layout;
            _paperWidth.Text = settings.Layout.PaperWidthMm.ToString("0.##", CultureInfo.InvariantCulture);
            _paperHeight.Text = settings.Layout.PaperHeightMm.ToString("0.##", CultureInfo.InvariantCulture);
            _textHeight.Text = settings.TextHeightMm.ToString("0.##", CultureInfo.InvariantCulture);
            _areaDecimals.Text = settings.AreaDecimals.ToString(CultureInfo.InvariantCulture);
            _sheetNumberPrefix.Text = settings.SheetNumberPrefix;
            _legendMaxWidth.Text = settings.LegendMaxWidthMm.HasValue
                ? settings.LegendMaxWidthMm.Value.ToString("0.##", CultureInfo.InvariantCulture)
                : string.Empty;
            _maxRowLines.Text = settings.MaxRowLines.ToString(CultureInfo.InvariantCulture);
            _includeDiagram.IsChecked = settings.IncludeSingleLineDiagram;
            SelectColumns(settings.ReviewTableColumns);

            Select(_titleBlock, settings.TitleBlockTypeName);
            Select(_legendTemplate, settings.LegendTemplateName);
        }

        /// <summary>
        /// Fills the two dropdowns from what the project holds. A name that is selected now and
        /// still on offer stays selected; one that has gone falls back to 「由專案決定」／
        /// 「不套用視圖樣板」, which is what the setting means when it is left out.
        /// </summary>
        public void ShowChoices(DocumentationChoices choices)
        {
            if (choices == null) throw new ArgumentNullException(nameof(choices));

            FillChoices(choices);

            // No title block in the project is worth saying out loud: the sheet is created without
            // one and the run reports it, but a user looking at an empty dropdown would read it as
            // the window failing to list them.
            var notes = new List<string>();
            if (choices.TitleBlocks.Count == 0)
                notes.Add("這個專案裡沒有圖框類型，產生的圖紙會沒有圖框。");

            if (choices.LegendHost is LegendHostKind host)
            {
                if (host == LegendHostKind.DraftingView)
                    notes.Add("這個專案沒有可複製的圖例視圖，圖例會以繪圖視圖製作。");
                if (choices.ForHost.Count == 0)
                    notes.Add("這個專案沒有可以套用到" + LegendHostKindText.Describe(host) + "的視圖樣板。");
            }
            else
            {
                notes.Add("這個專案沒有可用的圖例視圖或繪圖視圖類型，無法建立圖例。");
            }

            _hint.Text = string.Join(" ", notes);
            _hint.Visibility = notes.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        }

        /// <summary>
        /// The two dropdowns, without the notes about the project that <see cref="ShowChoices"/>
        /// writes beside them. What the constructor uses, so the control opens with the fallback
        /// entries selectable and says nothing about a project it has not read.
        /// </summary>
        private void FillChoices(DocumentationChoices choices)
        {
            Fill(_titleBlock, ProjectDecidesTitleBlock,
                choices.TitleBlocks.Select(option => option.Name));
            Fill(_legendTemplate, NoLegendTemplate,
                choices.ForHost.Select(option => option.Name));
        }

        /// <summary>
        /// The settings the fields describe, or the first thing wrong with them in words a user can
        /// act on. Builds nothing and reports no error when it returns true with everything valid.
        /// </summary>
        public bool TryBuild(out DocumentationSettings settings, out string error)
        {
            settings = null;

            if (!Number(_textHeight, "文字高度",
                    DocumentationSettings.MinTextHeightMm, DocumentationSettings.MaxTextHeightMm,
                    "公釐", out var textHeightMm, out error))
                return false;

            if (!Integer(_areaDecimals, "面積小數位",
                    DocumentationSettings.MinAreaDecimals, ReviewValueText.MaxFixedDecimals,
                    out var areaDecimals, out error))
                return false;

            if (!Integer(_maxRowLines, "每列最多行數", 0, DocumentationSettings.MaxRowLineLimit,
                    out var maxRowLines, out error))
                return false;

            if (!Number(_paperWidth, "紙張寬度",
                    SheetLayoutTemplate.MinPaperMm, SheetLayoutTemplate.MaxPaperMm,
                    "公釐", out var paperWidthMm, out error))
                return false;

            if (!Number(_paperHeight, "紙張高度",
                    SheetLayoutTemplate.MinPaperMm, SheetLayoutTemplate.MaxPaperMm,
                    "公釐", out var paperHeightMm, out error))
                return false;

            double? legendMaxWidthMm = null;
            if (!string.IsNullOrWhiteSpace(_legendMaxWidth.Text))
            {
                if (!Number(_legendMaxWidth, "圖例寬度上限",
                        DocumentationSettings.MinLegendWidthMm, DocumentationSettings.MaxLegendWidthMm,
                        "公釐，留空表示依圖框樣板", out var width, out error))
                    return false;
                legendMaxWidthMm = width;
            }

            var prefix = _sheetNumberPrefix.Text?.Trim();
            if (string.IsNullOrEmpty(prefix))
            {
                error = "圖號前綴不能空白，請填一段文字（預設是 " + DocumentationSettings.DefaultSheetNumberPrefix + "）。";
                return false;
            }

            try
            {
                // The paper goes on through WithChosenPaper, never a new template: it carries the
                // title block's reserved strip onto the chosen paper, and WithPaper alone would
                // drop it and lay the content over the title block (SheetLayoutTemplate).
                settings = new DocumentationSettings(
                    layout: _layout.WithChosenPaper(paperWidthMm, paperHeightMm),
                    textHeightMm: textHeightMm,
                    areaDecimals: areaDecimals,
                    titleBlockTypeName: Selected(_titleBlock),
                    legendTemplateName: Selected(_legendTemplate),
                    includeSingleLineDiagram: _includeDiagram.IsChecked == true,
                    sheetNumberPrefix: prefix,
                    legendMaxWidthMm: legendMaxWidthMm,
                    maxRowLines: maxRowLines,
                    reviewTableColumns: SelectedColumns());
                return true;
            }
            catch (ArgumentException exception)
            {
                // Everything this control checks is checked above, so reaching here means a rule it
                // does not know about. The user still gets a Chinese sentence first.
                error = "圖說設定有一項不能使用，請修改後再試（" + exception.Message + "）。";
                return false;
            }
        }

        /// <summary>
        /// The settings to run with, or the defaults when a field is wrong — paired with
        /// <see cref="TryBuild"/> by the caller, which shows the error instead of running.
        /// </summary>
        public DocumentationSettings BuildOrDefault() =>
            TryBuild(out var settings, out _) ? settings : DocumentationSettings.Default;

        /// <summary>Greys the fields out while a run is under way; the header still collapses.</summary>
        public void SetFieldsEnabled(bool enabled) => _fields.IsEnabled = enabled;

        private void Place(int row, int column, string label, FrameworkElement field)
        {
            var text = new TextBlock
            {
                Text = label,
                Margin = new Thickness(0, 0, 8, 6),
                VerticalAlignment = VerticalAlignment.Center
            };

            Grid.SetRow(text, row);
            Grid.SetColumn(text, column);
            _fields.Children.Add(text);

            Grid.SetRow(field, row);
            Grid.SetColumn(field, column + 1);
            _fields.Children.Add(field);
        }

        private static TextBox Entry(string toolTip) => new TextBox
        {
            Width = 90,
            Margin = new Thickness(0, 0, 12, 6),
            HorizontalAlignment = HorizontalAlignment.Left,
            ToolTip = toolTip
        };

        /// <summary>
        /// Rebuilds a dropdown, keeping the name that is selected now when the project still offers
        /// it. The first item is always 「left out」, and its value is null.
        /// </summary>
        private static void Fill(ComboBox box, string emptyLabel, IEnumerable<string> names)
        {
            var selected = Selected(box);

            box.Items.Clear();
            box.Items.Add(new ComboBoxItem { Content = emptyLabel, Tag = null });

            var index = 0;
            var restored = 0;
            foreach (var name in names)
            {
                index++;
                box.Items.Add(new ComboBoxItem { Content = name, Tag = name });
                if (restored == 0 && string.Equals(name, selected, StringComparison.Ordinal)) restored = index;
            }

            box.SelectedIndex = restored;
        }

        /// <summary>Selects a name if the dropdown holds it, otherwise the 「left out」 item.</summary>
        private static void Select(ComboBox box, string name)
        {
            for (var index = 0; index < box.Items.Count; index++)
            {
                if (box.Items[index] is ComboBoxItem item &&
                    string.Equals(item.Tag as string, name, StringComparison.Ordinal))
                {
                    box.SelectedIndex = index;
                    return;
                }
            }

            box.SelectedIndex = 0;
        }

        /// <summary>The selected name, or null for the 「left out」 item.</summary>
        private static string Selected(ComboBox box) =>
            (box.SelectedItem as ComboBoxItem)?.Tag as string;

        /// <summary>
        /// Selects the entry for a column count, falling back to the default rather than leaving the
        /// dropdown blank: this setting has no 「left out」 state — the table is printed in some
        /// number of columns whatever the user picked.
        /// </summary>
        private void SelectColumns(int columns)
        {
            for (var index = 0; index < _reviewTableColumns.Items.Count; index++)
            {
                if (_reviewTableColumns.Items[index] is ComboBoxItem item && (int)item.Tag == columns)
                {
                    _reviewTableColumns.SelectedIndex = index;
                    return;
                }
            }

            _reviewTableColumns.SelectedIndex = 0;
        }

        private int SelectedColumns() =>
            (_reviewTableColumns.SelectedItem as ComboBoxItem)?.Tag is int columns
                ? columns
                : DocumentationSettings.DefaultReviewTableColumns;

        private static bool Number(
            TextBox box, string label, double min, double max, string unit, out double value, out string error)
        {
            error = null;
            if (double.TryParse(box.Text?.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out value) &&
                !double.IsNaN(value) && !double.IsInfinity(value) &&
                value >= min && value <= max)
                return true;

            error = string.Format(
                CultureInfo.InvariantCulture,
                "「{0}」必須是 {1:0.##} 到 {2:0.##} 之間的數字（{3}）。",
                label, min, max, unit);
            return false;
        }

        private static bool Integer(TextBox box, string label, int min, int max, out int value, out string error)
        {
            error = null;
            if (int.TryParse(box.Text?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out value) &&
                value >= min && value <= max)
                return true;

            error = string.Format(
                CultureInfo.InvariantCulture,
                "「{0}」必須是 {1} 到 {2} 之間的整數。",
                label, min, max);
            return false;
        }
    }
}
