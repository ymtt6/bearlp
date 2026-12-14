using System;
using System.Drawing;
using System.Drawing.Text;
using System.Windows.Forms;

namespace bearlp
{
    internal sealed class AfterSalesEditor : GroupBox
    {
        private readonly NumericUpDown qrLeft = Number("qrLeft"), qrTop = Number("qrTop"), qrSize = Number("qrSize");
        private readonly NumericUpDown lineLeft = Number("lineLeft"), lineTop = Number("lineTop"), fontSize = Number("fontSize");
        private readonly NumericUpDown spacing = Number("letterSpacing", 0.01m);
        private readonly ComboBox linePicker = List("linePicker"), fontPicker = List("fontPicker");
        private readonly TextBox content = new TextBox { Name = "lineContent", Dock = DockStyle.Fill };
        private readonly CheckBox bold = new CheckBox { Name = "lineBold", Text = UiText.Get("粗体"), Anchor = AnchorStyles.Left, AutoSize = true };
        private readonly CheckBox designOrigin = new CheckBox {
            Name = "useDesignOrigin", Text = UiText.Get("按原稿坐标"), Anchor = AnchorStyles.Left, AutoSize = true
        };
        private readonly Label contentCaption = Caption(UiText.Get("固定文字"));
        private readonly Label sizeCaption = Caption(UiText.Get("边长"));
        private readonly Label hint = Caption("");
        private AfterSalesQrLayout layout;
        private bool loading;

        internal event EventHandler Edited;
        internal event EventHandler SelectionChanged;
        // -1 表示二维码；文字对象使用模板 Lines 数组的下标。
        internal int SelectedObject
        {
            get
            {
                int index = linePicker.SelectedIndex;
                return layout == null || index >= layout.Lines.Length ? -1 : index;
            }
        }

        internal AfterSalesEditor()
        {
            Text = UiText.Get("售后标签对象调试（位置与边长单位为 mm）");
            Name = "afterSalesEditor";
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            MinimumSize = new Size(548, 0);
            Padding = new Padding(8);
            Margin = new Padding(0, 0, 0, 8);
            var grid = new TableLayoutPanel {
                Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
                ColumnCount = 6, RowCount = 6, GrowStyle = TableLayoutPanelGrowStyle.FixedSize
            };
            for (int i = 0; i < grid.ColumnCount; i++)
                grid.ColumnStyles.Add(i % 2 == 0 ? new ColumnStyle(SizeType.AutoSize) : new ColumnStyle(SizeType.Percent, 33.33f));
            for (int i = 0; i < grid.RowCount; i++) grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            grid.Controls.Add(Caption(UiText.Get("当前对象")), 0, 0);
            grid.Controls.Add(linePicker, 1, 0);
            grid.SetColumnSpan(linePicker, 3);
            grid.Controls.Add(designOrigin, 4, 0);
            grid.SetColumnSpan(designOrigin, 2);
            grid.Controls.Add(Caption(UiText.Get("二维码左距")), 0, 1);
            grid.Controls.Add(qrLeft, 1, 1);
            grid.Controls.Add(Caption(UiText.Get("上距")), 2, 1);
            grid.Controls.Add(qrTop, 3, 1);
            grid.Controls.Add(sizeCaption, 4, 1);
            grid.Controls.Add(qrSize, 5, 1);
            grid.Controls.Add(Caption(UiText.Get("文字左距")), 0, 2);
            grid.Controls.Add(lineLeft, 1, 2);
            grid.Controls.Add(Caption(UiText.Get("上距")), 2, 2);
            grid.Controls.Add(lineTop, 3, 2);
            grid.Controls.Add(Caption(UiText.Get("字号 pt")), 4, 2);
            grid.Controls.Add(fontSize, 5, 2);
            grid.Controls.Add(contentCaption, 0, 3);
            grid.Controls.Add(content, 1, 3);
            grid.SetColumnSpan(content, 5);
            grid.Controls.Add(Caption(UiText.Get("字距 pt")), 0, 4);
            grid.Controls.Add(spacing, 1, 4);
            grid.Controls.Add(Caption(UiText.Get("整签字体")), 2, 4);
            grid.Controls.Add(fontPicker, 3, 4);
            grid.SetColumnSpan(fontPicker, 2);
            grid.Controls.Add(bold, 5, 4);
            hint.ForeColor = SystemColors.GrayText;
            grid.Controls.Add(hint, 0, 5);
            grid.SetColumnSpan(hint, 6);
            Controls.Add(grid);

            using (var fonts = new InstalledFontCollection())
            {
                fontPicker.Sorted = true;
                foreach (var family in fonts.Families)
                    using (family) fontPicker.Items.Add(family.Name);
            }
            foreach (var coord in new[] { qrLeft, qrTop, lineLeft, lineTop }) coord.DecimalPlaces = 4;
            qrLeft.ValueChanged += delegate { Edit(() => layout.LeftMm = (double)qrLeft.Value); };
            qrTop.ValueChanged += delegate { Edit(() => layout.TopMm = (double)qrTop.Value); };
            qrSize.ValueChanged += delegate { Edit(() => layout.SizeMm = (double)qrSize.Value); };
            designOrigin.CheckedChanged += delegate
            {
                if (loading || layout == null || !layout.SizeIsInk || SelectedObject != -1) return;
                Edit(() => { layout.UseDesignOrigin = designOrigin.Checked; hint.Text = QrHint(); });
            };
            lineLeft.ValueChanged += delegate { EditLine(line => line.LeftMm = (double)lineLeft.Value); };
            lineTop.ValueChanged += delegate { EditLine(line => line.TopMm = (double)lineTop.Value); };
            fontSize.ValueChanged += delegate { EditLine(line => line.FontSizePt = (double)fontSize.Value); };
            spacing.ValueChanged += delegate { EditLine(line => line.LetterSpacingPt = (double)spacing.Value); };
            bold.CheckedChanged += delegate { EditLine(line => line.Bold = bold.Checked); };
            content.TextChanged += delegate { EditLine(UpdateText); };
            fontPicker.SelectedIndexChanged += delegate { if (!loading) Edited?.Invoke(this, EventArgs.Empty); };
            linePicker.SelectedIndexChanged += delegate
            {
                if (loading || linePicker.SelectedIndex < 0) return;
                ShowSelectedObject();
                SelectionChanged?.Invoke(this, EventArgs.Empty);
            };
        }

        internal void LoadSpec(LabelSpec spec)
        {
            layout = spec.AfterSalesQr.Clone();
            loading = true;
            try
            {
                qrLeft.Value = (decimal)layout.LeftMm;
                qrTop.Value = (decimal)layout.TopMm;
                qrSize.Value = (decimal)layout.SizeMm;
                sizeCaption.Text = layout.SizeIsInk ? UiText.Get("黑码边长") : UiText.Get("外框边长");
                designOrigin.Visible = layout.SizeIsInk;
                if (!string.IsNullOrEmpty(spec.FontFamilyName) && !fontPicker.Items.Contains(spec.FontFamilyName))
                    fontPicker.Items.Add(spec.FontFamilyName);
                fontPicker.SelectedItem = spec.FontFamilyName;
                linePicker.Items.Clear();
                for (int i = 0; i < layout.Lines.Length; i++)
                {
                    linePicker.Items.Add(LineName(i));
                }
                linePicker.Items.Add(UiText.Get("二维码"));
                linePicker.SelectedIndex = layout.Lines.Length;
            }
            finally { loading = false; }
            ShowSelectedObject();
        }

        internal void ApplyTo(LabelSpec spec)
        {
            spec.AfterSalesQr = layout.Clone();
            spec.FontFamilyName = fontPicker.SelectedItem as string;
        }

        internal void SelectObject(int index)
        {
            if (layout == null) return;
            CheckIndex(index);
            linePicker.SelectedIndex = index == -1 ? layout.Lines.Length : index;
        }

        private void CheckIndex(int index)
        {
            if (index < -1 || index >= layout.Lines.Length) throw new ArgumentOutOfRangeException(nameof(index));
        }

        internal void SetObjectPosition(int index, double leftMm, double topMm)
        {
            if (layout == null) throw new InvalidOperationException(UiText.Get("请先打开售后模板。"));
            CheckIndex(index);
            decimal x = (decimal)leftMm, y = (decimal)topMm;
            if (x < 0 || y < 0) throw new ArgumentOutOfRangeException("标签内的坐标不能为负数。");
            loading = true;
            try
            {
                if (index == -1)
                {
                    layout.LeftMm = leftMm;
                    layout.TopMm = topMm;
                    qrLeft.Value = x;
                    qrTop.Value = y;
                }
                else
                {
                    layout.Lines[index].LeftMm = leftMm;
                    layout.Lines[index].TopMm = topMm;
                    if (index == SelectedObject) { lineLeft.Value = x; lineTop.Value = y; }
                }
            }
            finally { loading = false; }
            Edited?.Invoke(this, EventArgs.Empty);
        }

        private void ShowSelectedObject()
        {
            int index = SelectedObject;
            bool isQr = index == -1;
            designOrigin.Enabled = isQr && layout.SizeIsInk;
            qrLeft.Enabled = qrTop.Enabled = qrSize.Enabled = isQr;
            lineLeft.Enabled = lineTop.Enabled = fontSize.Enabled = spacing.Enabled = bold.Enabled = content.Enabled = !isQr;
            hint.Text = isQr ? QrHint()
                : UiText.Get("正在调第 ") + (index + 1) + UiText.Get(" 行文字。位置和样式只作用于当前行，整签字体作用于全部文字。");
            loading = true;
            try
            {
                designOrigin.Checked = layout.SizeIsInk && layout.UseDesignOrigin;
                if (isQr)
                {
                    content.Text = "";
                    contentCaption.Text = UiText.Get("文字内容");
                    return;
                }
                var line = layout.Lines[index];
                lineLeft.Value = (decimal)line.LeftMm;
                lineTop.Value = (decimal)line.TopMm;
                fontSize.Value = (decimal)line.FontSizePt;
                spacing.Value = (decimal)line.LetterSpacingPt;
                bold.Checked = line.Bold;
                content.Text = line.Text;
                contentCaption.Text = line.Source == AfterSalesTextSource.Caption ? UiText.Get("固定文字") : UiText.Get("字段前缀");
            }
            finally { loading = false; }
        }

        private string QrHint()
        {
            if (!layout.SizeIsInk) return UiText.Get("正在调二维码外框的位置和边长，含四周扫码留白。");
            return layout.UseDesignOrigin ? UiText.Get("按原稿坐标放置黑码。距纸边不足 4 模块时，预览会提示。")
                : UiText.Get("靠近纸边时自动向内移动黑码，留足 4 模块扫码空间。");
        }

        private void Edit(Action update)
        {
            if (loading || layout == null) return;
            update();
            Edited?.Invoke(this, EventArgs.Empty);
        }

        private void EditLine(Action<AfterSalesTextLine> update)
        {
            if (loading || SelectedObject < 0) return;
            update(layout.Lines[SelectedObject]);
            Edited?.Invoke(this, EventArgs.Empty);
        }

        private void UpdateText(AfterSalesTextLine line)
        {
            line.Text = content.Text;
            if (line.Source == AfterSalesTextSource.Caption)
            {
                int index = linePicker.SelectedIndex;
                loading = true;
                try
                {
                    linePicker.Items[index] = LineName(index);
                    linePicker.SelectedIndex = -1;
                    linePicker.SelectedIndex = index;
                }
                finally { loading = false; }
            }
        }

        private string LineName(int index)
        {
            var line = layout.Lines[index];
            string label = line.Source == AfterSalesTextSource.CustomerSku ? UiText.Get("SKU 字段") :
                line.Source == AfterSalesTextSource.CustomerCode ? UiText.Get("SN 字段") : line.Text;
            return string.Format(UiText.Get("第 {0} 行　{1}"), index + 1, label);
        }

        private static ComboBox List(string name)
        {
            return new ComboBox { Name = name, Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList };
        }

        private static NumericUpDown Number(string name, decimal step = 0.10m)
        {
            return new NumericUpDown {
                Name = name, Dock = DockStyle.Fill, DecimalPlaces = 2, Increment = step,
                Maximum = decimal.MaxValue, TextAlign = HorizontalAlignment.Right
            };
        }

        private static Label Caption(string text)
        {
            return new Label { Text = text, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 5, 3, 5) };
        }
    }
}
