using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace bearlp
{
    /// <summary>只读表格导入及一次性批次；不修改编辑器的单条数据或原模板。</summary>
    public sealed class BatchPrintDialog : Form
    {
        private readonly LabelSpec template;
        private readonly string templateName;
        private BatchWorkbook workbook;
        private BatchSheet sheet;
        private BatchPrintPlan plan;
        private string sourceFile;
        private bool busy, refreshing, attempted;
        private int pageIndex;

        private readonly TabControl tabs = new TabControl { Name = "batchTabs", Dock = DockStyle.Fill };
        private readonly TextBox source = new TextBox { Name = "batchSource", ReadOnly = true, Dock = DockStyle.Fill };
        private readonly ComboBox encoding = Combo("batchEncoding");
        private readonly ComboBox sheets = Combo("batchSheet");
        private readonly NumericUpDown header = new NumericUpDown { Name = "batchHeader", Minimum = 1, Maximum = 1048576, Value = 1, Width = 82 };
        private readonly NumericUpDown copies = new NumericUpDown { Name = "batchCopies", Minimum = 1, Maximum = 1000, Value = 1, Width = 66 };
        private readonly ComboBox copyColumn = Combo("batchCopiesColumn");
        private readonly ComboBox printers = Combo("batchPrinter");
        private readonly DataGridView mappings = Grid("batchMappings", false);
        private readonly DataGridView records = Grid("batchRecords", false);
        private readonly DataGridView errors = Grid("batchErrors", true);
        private readonly PictureBox preview = new PictureBox { Name = "batchPreview", Dock = DockStyle.Fill, BackColor = Color.White, SizeMode = PictureBoxSizeMode.Zoom };
        private readonly Label summary = new Label { Name = "batchSummary", AutoSize = true, Dock = DockStyle.Fill, Text = UiText.Get("先导入表格，再检查字段映射。"), ForeColor = Theme.Text };
        private readonly TextBox warnings = new TextBox { Name = "batchWarnings", ReadOnly = true, Multiline = true, ScrollBars = ScrollBars.Vertical, Dock = DockStyle.Fill, BackColor = Color.White };
        private readonly Label pageLabel = new Label { Name = "batchPageNumber", AutoSize = true, Margin = new Padding(12, 9, 12, 0), Text = UiText.Get("尚未校验") };
        private readonly Label status = new Label { Name = "batchStatus", AutoSize = true, Dock = DockStyle.Fill, ForeColor = Theme.TextSecondary, Margin = new Padding(0, 7, 10, 0) };
        private readonly Button import = Button("batchImport", UiText.Get("导入 Excel / CSV…"));
        private readonly Button validate = Button("batchValidate", UiText.Get("校验整批并预览"), true);
        private readonly Button print = Button("batchPrint", UiText.Get("打印此批次…"), true);
        private readonly Button export = Button("batchExport", UiText.Get("导出批次 PDF…"));
        private readonly Button previous = Button("batchPrevious", UiText.Get("上一页"));
        private readonly Button next = Button("batchNext", UiText.Get("下一页"));
        private readonly Button all = Button("batchAll", UiText.Get("全选数据行"));
        private readonly Button none = Button("batchNone", UiText.Get("全部不选"));
        private readonly Button close = Button("batchClose", UiText.Get("关闭"));
        private readonly Control configuration;

        internal Func<string> ChooseDataPath { get; set; }
        internal Func<string> ChoosePdfPath { get; set; }
        internal Func<string, bool> ConfirmSubmission { get; set; }
        internal Func<LabelSpec, IList<LabelData>, string, DriverCheck> ProbeBeforePrint { get; set; }
        internal Action<LabelSpec, IList<LabelData>, string, string> SubmitBatch { get; set; }
        internal bool IsBusy { get { return busy; } }

        public static void ShowFor(IWin32Window owner, LabelSpec template, string templateName, string printerName)
        { using (var dialog = new BatchPrintDialog(template, templateName, printerName)) dialog.ShowDialog(owner); }

        public BatchPrintDialog(LabelSpec template, string templateName, string printerName = null)
        {
            if (template == null) throw new ArgumentNullException(nameof(template));
            this.template = template.Clone(); this.templateName = templateName ?? UiText.Get("当前模板");
            Text = UiText.Get("bearlp · Excel / CSV 批量打印"); Name = "batchPrintDialog";
            ClientSize = new Size(1110, 760); MinimumSize = new Size(1000, 680);
            StartPosition = FormStartPosition.CenterParent; Font = Theme.Regular(9F);
            BackColor = Theme.Background; Icon = Theme.AppIcon();
            ChooseDataPath = PickData; ChoosePdfPath = PickPdf;
            ConfirmSubmission = message => MessageBox.Show(this, message, UiText.Get("确认批量打印"), MessageBoxButtons.OKCancel, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.OK;
            ProbeBeforePrint = (s, labels, queue) => PrinterProbe.Inspect(s, queue, labels);
            SubmitBatch = (s, labels, queue, name) => PrintService.Print(s, labels, queue, "bearlp 批量 " + name, 1, name);

            var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 5, Padding = new Padding(16) };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize)); root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize)); root.RowStyles.Add(new RowStyle(SizeType.Percent, 100)); root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.Controls.Add(new Label { Text = UiText.Get("Excel / CSV 批量打印 · ") + this.templateName, AutoSize = true, Font = Theme.Bold(16F), ForeColor = Theme.Text, Margin = new Padding(0, 0, 0, 10) }, 0, 0);
            var fileLine = new TableLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, ColumnCount = 2, Margin = new Padding(0, 0, 0, 6) };
            fileLine.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); fileLine.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            fileLine.Controls.Add(source, 0, 0); fileLine.Controls.Add(import, 1, 0); root.Controls.Add(fileLine, 0, 1);
            var settings = Flow(); configuration = settings;
            encoding.Width = 150; encoding.Items.AddRange(new object[] { UiText.Get("自动 UTF / BOM"), "UTF-8", UiText.Get("GB18030（中文）") }); encoding.SelectedIndex = 0;
            sheets.Width = 180; copyColumn.Width = 160;
            AddSetting(settings, UiText.Get("CSV 编码"), encoding); AddSetting(settings, UiText.Get("工作表"), sheets); AddSetting(settings, UiText.Get("表头源行"), header);
            AddSetting(settings, UiText.Get("每行份数"), copies); AddSetting(settings, UiText.Get("或取列"), copyColumn); root.Controls.Add(settings, 0, 2);
            BuildDataPage(); BuildPreviewPage(); root.Controls.Add(tabs, 0, 3);
            var footer = new TableLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, Margin = new Padding(0, 7, 0, 0) };
            var commands = Flow(); printers.Width = 230; AddSetting(commands, UiText.Get("打印机"), printers);
            commands.Controls.Add(validate); commands.Controls.Add(export); commands.Controls.Add(print); commands.Controls.Add(close);
            var center = Button("batchPrinterCenter", UiText.Get("打印机中心"));
            center.Click += (s, e) => { if (!busy) PrinterCenterDialog.ShowFor(this, template.Clone(), printers.SelectedItem as string); };
            commands.Controls.Add(center);
            footer.Controls.Add(commands, 0, 0); footer.Controls.Add(status, 0, 1); root.Controls.Add(footer, 0, 4);
            Controls.Add(root); close.DialogResult = DialogResult.Cancel; CancelButton = close;
            try { printers.Items.AddRange(PrintService.GetPrinters().Cast<object>().ToArray()); } catch { }
            if (!string.IsNullOrEmpty(printerName) && !printers.Items.Contains(printerName)) printers.Items.Add(printerName);
            if (!string.IsNullOrEmpty(printerName)) printers.SelectedItem = printerName;
            else if (printers.Items.Contains(PrintService.GetDefaultPrinter())) printers.SelectedItem = PrintService.GetDefaultPrinter();
            import.Click += async (s, e) => { string path = ChooseDataPath(); if (path != null) await LoadFileAsync(path); };
            encoding.SelectedIndexChanged += async (s, e) => { if (!refreshing && sourceFile != null) await LoadFileAsync(sourceFile); };
            sheets.SelectedIndexChanged += (s, e) => { if (!refreshing) SelectSheet(); };
            header.ValueChanged += (s, e) => { if (!refreshing) BuildRowsAndMappings(); };
            copies.ValueChanged += (s, e) => InvalidatePlan(); copyColumn.SelectedIndexChanged += (s, e) => { copies.Enabled = !busy && copyColumn.SelectedIndex <= 0; InvalidatePlan(); };
            mappings.CurrentCellDirtyStateChanged += (s, e) => { if (mappings.IsCurrentCellDirty) mappings.CommitEdit(DataGridViewDataErrorContexts.Commit); };
            mappings.CellValueChanged += (s, e) => InvalidatePlan(); mappings.DataError += (s, e) => { e.ThrowException = false; };
            records.CurrentCellDirtyStateChanged += (s, e) => { if (records.IsCurrentCellDirty) records.CommitEdit(DataGridViewDataErrorContexts.Commit); };
            records.CellValueChanged += (s, e) => { if (e.ColumnIndex == 0) InvalidatePlan(); };
            all.Click += (s, e) => SelectAllRows(true); none.Click += (s, e) => SelectAllRows(false);
            validate.Click += async (s, e) => await ValidateBatchAsync();
            previous.Click += (s, e) => { if (plan != null && pageIndex > 0) { pageIndex--; ShowPage(); } };
            next.Click += (s, e) => { if (plan != null && pageIndex + 1 < plan.PageCount) { pageIndex++; ShowPage(); } };
            export.Click += async (s, e) => await ExportAsync(); print.Click += async (s, e) => await PrintAsync();
            errors.CellDoubleClick += (s, e) => { if (e.RowIndex >= 0) LocateError(e.RowIndex); };
            FormClosing += (s, e) => { if (busy) { e.Cancel = true; SetStatus(UiText.Get("当前操作尚未结束，请等待完成后关闭。")); } };
            Theme.Apply(this); UiDpi.Configure(this); RefreshActions();
            SetStatus(UiText.Get("支持 .xlsx、CSV；旧版 .xls 请先另存为 .xlsx 或 CSV。不会自动填入示例值。"));
        }

        private static ComboBox Combo(string name) { return new ComboBox { Name = name, DropDownStyle = ComboBoxStyle.DropDownList, Margin = new Padding(0, 3, 10, 5) }; }
        private static Button Button(string name, string text, bool primary = false) { return new ThemeButton(text, primary ? ThemeButtonKind.Primary : ThemeButtonKind.Secondary) { Name = name, AutoSize = true, Margin = new Padding(0, 2, 8, 3) }; }
        private static FlowLayoutPanel Flow() { return new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, WrapContents = true, Margin = Padding.Empty }; }
        private static void AddSetting(FlowLayoutPanel row, string text, Control control)
        {
            var pair = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, Margin = Padding.Empty };
            pair.Controls.Add(new Label { Text = text, AutoSize = true, Margin = new Padding(0, 8, 6, 0), ForeColor = Theme.TextSecondary });
            pair.Controls.Add(control); row.Controls.Add(pair);
        }
        private static DataGridView Grid(string name, bool readOnly) { return new DataGridView { Name = name, Dock = DockStyle.Fill, ReadOnly = readOnly, AllowUserToAddRows = false, AllowUserToDeleteRows = false, RowHeadersVisible = false, BackgroundColor = Color.White, BorderStyle = BorderStyle.FixedSingle, MultiSelect = false, AutoGenerateColumns = false, SelectionMode = DataGridViewSelectionMode.FullRowSelect }; }

        private void BuildDataPage()
        {
            var page = new TabPage(UiText.Get("1  导入、映射与选行")) { Padding = new Padding(10) };
            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 3 };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 34)); layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 66));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize)); layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100)); layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 74));
            layout.Controls.Add(new Label { Text = UiText.Get("模板字段 → 表格列（* 为必填）"), AutoSize = true, Margin = new Padding(0, 2, 0, 9) }, 0, 0);
            var rowTools = Flow(); rowTools.Controls.Add(all); rowTools.Controls.Add(none); layout.Controls.Add(rowTools, 1, 0);
            mappings.Columns.Add(new DataGridViewTextBoxColumn { Name = "field", HeaderText = UiText.Get("模板字段"), ReadOnly = true, AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill, FillWeight = 48 });
            mappings.Columns.Add(new DataGridViewComboBoxColumn { Name = "column", HeaderText = UiText.Get("数据列"), AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill, FillWeight = 52, FlatStyle = FlatStyle.Flat });
            layout.Controls.Add(mappings, 0, 1); layout.Controls.Add(records, 1, 1);
            layout.Controls.Add(warnings, 0, 2); layout.SetColumnSpan(warnings, 2); page.Controls.Add(layout); tabs.TabPages.Add(page);
        }

        private void BuildPreviewPage()
        {
            var page = new TabPage(UiText.Get("2  整批校验与预览")) { Padding = new Padding(10) };
            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4 };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize)); layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize)); layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 104));
            summary.Margin = new Padding(0, 2, 0, 8); layout.Controls.Add(summary, 0, 0); layout.Controls.Add(preview, 0, 1);
            var navigation = Flow(); navigation.Controls.Add(previous); navigation.Controls.Add(pageLabel); navigation.Controls.Add(next); layout.Controls.Add(navigation, 0, 2);
            errors.Columns.Add(new DataGridViewTextBoxColumn { Name = "row", HeaderText = UiText.Get("源行"), Width = 72 });
            errors.Columns.Add(new DataGridViewTextBoxColumn { Name = "field", HeaderText = UiText.Get("字段"), Width = 140 });
            errors.Columns.Add(new DataGridViewTextBoxColumn { Name = "message", HeaderText = UiText.Get("问题（双击定位源行）"), AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill });
            layout.Controls.Add(errors, 0, 3); page.Controls.Add(layout); tabs.TabPages.Add(page);
        }

        private string PickData() { using (var dialog = new OpenFileDialog { Filter = UiText.Get("Excel / CSV (*.xlsx;*.csv)|*.xlsx;*.csv|所有文件 (*.*)|*.*"), RestoreDirectory = true }) return dialog.ShowDialog(this) == DialogResult.OK ? dialog.FileName : null; }
        private string PickPdf() { using (var dialog = new SaveFileDialog { Filter = "PDF (*.pdf)|*.pdf", FileName = "bearlp-batch.pdf", AddExtension = true, RestoreDirectory = true }) return dialog.ShowDialog(this) == DialogResult.OK ? dialog.FileName : null; }
        private string EncodingName() { return encoding.SelectedIndex == 2 ? "gb18030" : encoding.SelectedIndex == 1 ? "utf-8" : "auto"; }

        internal async Task LoadFileAsync(string path)
        {
            if (busy) return;
            string selectedEncoding = EncodingName(); SetBusy(true); InvalidatePlan();
            SetStatus(UiText.Get("正在读取表格…"));
            try {
                var loaded = await Task.Run(() => {
                    var result = BatchDataReader.Read(path, selectedEncoding);
                    if (result.Sheets.Any(item => (long)item.ColumnCount * item.Rows.Count > 250000))
                        throw new InvalidDataException(UiText.Get("展示表格过大（每表最多 25 万单元格），请减少行列后重新导入。"));
                    return result;
                });
                workbook = loaded; sourceFile = path; source.Text = Path.GetFileName(path);
                refreshing = true; sheets.Items.Clear(); foreach (var item in workbook.Sheets) sheets.Items.Add(item.Name);
                sheets.SelectedIndex = sheets.Items.Count > 0 ? 0 : -1; refreshing = false; SelectSheet();
                tabs.SelectedIndex = 0; SetStatus(UiText.Get("已载入 ") + Path.GetFileName(path) + UiText.Get("。检查表头和映射，再校验整批。编码：") + workbook.EncodingName);
            } catch (Exception ex) {
                // 失败时不保留旧文件的可打印数据，避免文件名与数据混淆。
                workbook = null; sheet = null; sourceFile = path; source.Text = Path.GetFileName(path) + UiText.Get("（未载入）");
                refreshing = true; sheets.Items.Clear(); mappings.Rows.Clear(); records.Rows.Clear(); records.Columns.Clear(); copyColumn.Items.Clear(); refreshing = false;
                warnings.Text = UiText.Get("未载入数据。"); SetStatus(UiText.Get("导入失败：") + UiText.Get(ex.Message), true);
            } finally { refreshing = false; SetBusy(false); }
        }

        private void SelectSheet()
        {
            sheet = workbook != null && sheets.SelectedIndex >= 0 ? workbook.Sheets[sheets.SelectedIndex] : null;
            refreshing = true; header.Value = sheet != null && sheet.Rows.Count > 0 ? Math.Max(1, sheet.Rows[0].SourceRow) : 1; refreshing = false;
            BuildRowsAndMappings();
        }

        private sealed class ColumnChoice
        {
            public int Index { get; set; }
            public string Label { get; set; }
            public override string ToString() { return Label; }
        }
        private static string ColumnName(int index) { string text = ""; do { text = (char)('A' + index % 26) + text; index = index / 26 - 1; } while (index >= 0); return text; }
        private List<ColumnChoice> Choices(BatchRow heading)
        {
            var result = new List<ColumnChoice> { new ColumnChoice { Index = -1, Label = UiText.Get("（不映射）") } };
            for (int i = 0; i < sheet.ColumnCount; i++) {
                string value = heading != null && i < heading.Values.Length ? heading.Values[i] : "";
                result.Add(new ColumnChoice { Index = i, Label = ColumnName(i) + " · " + (string.IsNullOrWhiteSpace(value) ? UiText.Get("无表头") : value.Replace('\r', ' ').Replace('\n', ' ')) });
            }
            return result;
        }

        private void BuildRowsAndMappings()
        {
            refreshing = true;
            try {
                mappings.Rows.Clear(); records.Rows.Clear(); records.Columns.Clear(); copyColumn.Items.Clear();
                if (sheet == null) return;
                var heading = sheet.Rows.FirstOrDefault(row => row.SourceRow == (int)header.Value);
                var choices = Choices(heading); var auto = heading == null ? new Dictionary<string, int>() : BatchPrintPlan.AutoMap(template, heading);
                foreach (var field in BatchPrintPlan.GetFields(template)) {
                    int rowIndex = mappings.Rows.Add((field.Required ? "* " : "") + field.DisplayName, null);
                    var gridRow = mappings.Rows[rowIndex]; gridRow.Tag = field.Key; gridRow.Cells[0].ToolTipText = field.Key;
                    var cell = (DataGridViewComboBoxCell)gridRow.Cells[1]; cell.DisplayMember = "Label"; cell.ValueMember = "Index"; cell.DataSource = choices.ToList();
                    int value; cell.Value = auto.TryGetValue(field.Key, out value) ? value : -1;
                }
                copyColumn.Items.Add(new ColumnChoice { Index = -1, Label = UiText.Get("统一份数（左侧）") });
                foreach (var choice in choices.Skip(1)) copyColumn.Items.Add(choice); copyColumn.SelectedIndex = 0;
                records.Columns.Add(new DataGridViewCheckBoxColumn { Name = "selected", HeaderText = UiText.Get("打印"), Width = 56 });
                records.Columns.Add(new DataGridViewTextBoxColumn { Name = "sourceRow", HeaderText = UiText.Get("源行"), Width = 90, ReadOnly = true });
                foreach (var choice in choices.Skip(1)) records.Columns.Add(new DataGridViewTextBoxColumn { Name = "c" + choice.Index, HeaderText = choice.Label, Width = 145, ReadOnly = true });
                foreach (var row in sheet.Rows.Where(row => row.SourceRow > (int)header.Value)) {
                    var cells = new object[sheet.ColumnCount + 2]; cells[0] = row.Values.Any(value => !string.IsNullOrWhiteSpace(value)); cells[1] = row.SourceRow;
                    for (int i = 0; i < sheet.ColumnCount; i++) cells[i + 2] = i < row.Values.Length ? row.Values[i] : "";
                    int index = records.Rows.Add(cells); records.Rows[index].Tag = row.SourceRow;
                    if (row.Warnings.Count > 0) records.Rows[index].Cells[1].ToolTipText = string.Join(Environment.NewLine, row.Warnings.Select(UiText.Get));
                }
                warnings.Text = string.Join(Environment.NewLine, (workbook?.Warnings ?? new List<string>()).Select(UiText.Get).Concat(sheet.Rows.SelectMany(row => row.Warnings.Select(warning => UiText.Get("源行 ") + row.SourceRow + UiText.Get("：") + UiText.Get(warning)))).Take(100));
                if (string.IsNullOrEmpty(warnings.Text)) warnings.Text = UiText.Get("数据按原值读取。Excel 长编号请存为文本；导入不会计算公式，也不会自动补示例值。");
                if (heading == null) warnings.Text = UiText.Get("所选表头源行不存在，请调整表头行。") + Environment.NewLine + warnings.Text;
            } finally { refreshing = false; InvalidatePlan(); }
        }

        private void SelectAllRows(bool selected)
        {
            if (busy) return; refreshing = true;
            foreach (DataGridViewRow row in records.Rows) row.Cells[0].Value = selected;
            refreshing = false; InvalidatePlan();
        }
        private void InvalidatePlan()
        {
            if (refreshing) return;
            plan = null; attempted = false; pageIndex = 0; SetPreview(null); errors.Rows.Clear();
            summary.Text = UiText.Get("配置已更新，请校验整批后预览和打印。"); pageLabel.Text = UiText.Get("尚未校验"); RefreshActions();
            SetStatus(UiText.Get("配置已更新，请重新校验整批。未提交打印。"));
        }
        private void RefreshActions()
        {
            import.Enabled = !busy; configuration.Enabled = !busy; mappings.Enabled = !busy; records.Enabled = !busy;
            all.Enabled = none.Enabled = !busy && sheet != null; validate.Enabled = !busy && sheet != null;
            printers.Enabled = !busy; close.Enabled = !busy; export.Enabled = !busy && plan != null;
            print.Enabled = !busy && plan != null && !attempted;
            previous.Enabled = !busy && plan != null && pageIndex > 0; next.Enabled = !busy && plan != null && pageIndex + 1 < plan.PageCount;
            copies.Enabled = !busy && copyColumn.SelectedIndex <= 0;
        }
        private void SetBusy(bool value) { busy = value; UseWaitCursor = value; RefreshActions(); }
        private void SetStatus(string text, bool error = false) { status.Text = text; status.ForeColor = error ? Theme.Danger : Theme.TextSecondary; }
        private void SetPreview(Image image) { var old = preview.Image; preview.Image = image; if (old != null) old.Dispose(); }

        internal async Task ValidateBatchAsync()
        {
            if (busy || sheet == null) return;
            mappings.EndEdit(); records.EndEdit();
            var mapping = mappings.Rows.Cast<DataGridViewRow>().ToDictionary(row => (string)row.Tag, row => Convert.ToInt32(row.Cells[1].Value ?? -1), StringComparer.Ordinal);
            var selection = records.Rows.Cast<DataGridViewRow>().Where(row => Convert.ToBoolean(row.Cells[0].Value ?? false)).Select(row => (int)row.Tag).ToArray();
            int headerRow = (int)header.Value, count = (int)copies.Value;
            var column = copyColumn.SelectedItem as ColumnChoice; int? copyIndex = column != null && column.Index >= 0 ? (int?)column.Index : null;
            var currentSheet = sheet; InvalidatePlan(); SetBusy(true); SetStatus(UiText.Get("正在校验所有选中记录并渲染全部页面…"));
            try {
                var result = await Task.Run(() => BatchPrintPlan.Build(template, currentSheet, headerRow, mapping, selection, count, copyIndex));
                errors.Rows.Clear(); foreach (var error in result.Errors) errors.Rows.Add(error.SourceRow > 0 ? (object)error.SourceRow : "—", error.FieldKey, UiText.Get(error.Message));
                if (!result.Success) { summary.Text = UiText.Get("整批未通过：") + result.Errors.Count + UiText.Get(" 项问题，未提交打印。双击问题可定位源行。"); SetStatus(UiText.Get("请修正映射或取消选中有问题的记录，再重新校验。"), true); }
                else { plan = result.Plan; pageIndex = 0; attempted = false; summary.Text = SummaryText(plan); ShowPage(); SetStatus(UiText.Get("整批校验通过。请核对预览、总量及打印机后提交。预览为模板版面，驱动设置会在提交前复核。")); }
                tabs.SelectedIndex = 1;
            } catch (Exception ex) { SetStatus(UiText.Get("校验失败：") + UiText.Get(ex.Message), true); }
            finally { SetBusy(false); }
        }
        private static string SummaryText(BatchPrintPlan item)
        {
            return UiText.Get("选中 ") + item.SelectedRecordCount + UiText.Get(" 条记录 · 展开 ") + item.RequestedLabels + UiText.Get(" 份 · 输出 ") + item.PhysicalLabels + UiText.Get(" 张标签 · 走纸 ") + item.PageCount + UiText.Get(" 页 · 末页补 ") + item.FilledCells + UiText.Get(" 格");
        }
        private void ShowPage()
        {
            if (plan == null) return;
            try { LabelRenderer.PageInfo info; var image = plan.RenderPage(pageIndex, template.PreviewDpi, out info); SetPreview(image); pageLabel.Text = (pageIndex + 1) + " / " + plan.PageCount + UiText.Get(" 页"); }
            catch (Exception ex) { SetPreview(null); plan = null; SetStatus(UiText.Get("预览失败：") + UiText.Get(ex.Message), true); }
            RefreshActions();
        }
        private void LocateError(int index)
        {
            int sourceRow; if (!int.TryParse(Convert.ToString(errors.Rows[index].Cells[0].Value), out sourceRow)) return;
            var row = records.Rows.Cast<DataGridViewRow>().FirstOrDefault(item => (int)item.Tag == sourceRow);
            if (row == null) return; tabs.SelectedIndex = 0; records.ClearSelection(); row.Selected = true; records.CurrentCell = row.Cells[1]; records.FirstDisplayedScrollingRowIndex = row.Index;
        }
        internal async Task ExportAsync()
        {
            if (busy || plan == null) return;
            string path = ChoosePdfPath(); if (path == null) return;
            var snapshot = plan; var spec = snapshot.CloneSpec(); const int dpi = 203;
            double pixels = Math.Ceiling(spec.PrintWidthMm / 25.4 * dpi) * Math.Ceiling(spec.PrintHeightMm / 25.4 * dpi) * snapshot.PageCount;
            if (pixels > 64000000) { SetStatus(UiText.Get("此批次 PDF 图像较大，请减少选中记录分批导出。打印仍可按当前批次提交。"), true); return; }
            SetBusy(true); SetStatus(UiText.Get("正在导出批次 PDF…"));
            string temporary = null;
            try {
                string full = Path.GetFullPath(path); temporary = Path.Combine(Path.GetDirectoryName(full), ".bearlp-batch-" + Guid.NewGuid().ToString("N") + ".pdf");
                string temp = temporary; await Task.Run(() => PrintService.ExportPdf(spec, snapshot.CloneLabels(), temp, dpi));
                if (File.Exists(full)) File.Replace(temporary, full, null); else File.Move(temporary, full);
                temporary = null; SetStatus(UiText.Get("已导出 ") + snapshot.PageCount + UiText.Get(" 页 PDF：") + Path.GetFileName(path) + UiText.Get("（203 DPI）。"));
            } catch (Exception ex) { SetStatus(UiText.Get("导出失败：") + UiText.Get(ex.Message), true); }
            finally { if (temporary != null) try { File.Delete(temporary); } catch { } SetBusy(false); }
        }
        internal async Task PrintAsync()
        {
            if (busy || plan == null || attempted) return;
            string queue = printers.SelectedItem as string;
            if (string.IsNullOrWhiteSpace(queue)) { SetStatus(UiText.Get("请先选择打印机。"), true); return; }
            var snapshot = plan; SetBusy(true); SetStatus(UiText.Get("正在复核当前打印机、纸型及条码…"));
            try {
                var spec = snapshot.CloneSpec(); var labels = snapshot.CloneLabels();
                var check = await Task.Run(() => ProbeBeforePrint(spec, labels, queue));
                if (check == null || check.Blocked) { SetStatus(UiText.Get("驱动预检未通过，未提交。") + (check == null ? "" : UiText.Report(check.Report)), true); return; }
                string message = UiText.Get("打印机：") + queue + Environment.NewLine + SummaryText(snapshot) + Environment.NewLine + Environment.NewLine + UiText.Report(check.Report) + Environment.NewLine + Environment.NewLine + UiText.Get("将作为一个批次提交。确认后如结果不明，请先检查 Windows 队列和打印历史，避免重复出纸。");
                if (!ConfirmSubmission(message)) { SetStatus(UiText.Get("已取消提交，没有发送打印任务。")); return; }
                attempted = true; SetStatus(UiText.Get("正在提交整批，请等待队列回执…"));
                await Task.Run(() => SubmitBatch(spec, labels, queue, templateName));
                SetStatus(UiText.Get("Windows 队列已接收此批次；实物出纸请现场核对。此批次已锁定，再次打印需重新校验。"));
            } catch (Exception ex) {
                SetStatus(attempted ? UiText.Get("提交出现异常，结果可能不明。请先检查打印历史和 Windows 队列，勿直接补打。详情：") + UiText.Get(ex.Message) : UiText.Get("预检失败，未提交：") + UiText.Get(ex.Message), true);
            } finally { SetBusy(false); }
        }
        protected override void Dispose(bool disposing) { if (disposing) SetPreview(null); base.Dispose(disposing); }
    }
}
