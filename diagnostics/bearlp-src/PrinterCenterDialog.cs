using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace bearlp
{
    /// <summary>当前用户的打印队列与纸面偏移校准；模板和系统默认打印机不在这里修改。</summary>
    public sealed class PrinterCenterDialog : Form
    {
        private readonly LabelSpec currentTemplate;
        private readonly string preferredQueue;
        private readonly PrinterProfileStore store;
        private PrinterProfileSnapshot profiles;
        private PrinterDeviceInfo device;
        private DriverCheck check;
        private PrinterCalibrationCard card;
        private PrinterCalibrationSnapshot previewCalibration;
        private CancellationTokenSource cancellation;
        private int generation, selectedQueueIndex = -1;
        private bool refreshing, probing, working, dirty, attempted, profileError;
        private decimal previousWidth, previousHeight;

        private readonly ComboBox queues = new ComboBox { Name = "printerCenterQueue", DropDownStyle = ComboBoxStyle.DropDownList, Width = 330 };
        private readonly ComboBox savedProfiles = new ComboBox { Name = "printerCenterSavedProfiles", DropDownStyle = ComboBoxStyle.DropDownList, Width = 440 };
        private readonly Button disableSaved = Button("printerCenterDisableSaved", UiText.Get("停用所选档案"));
        private readonly Button deleteSaved = Button("printerCenterDeleteSaved", UiText.Get("删除所选档案…"));
        private readonly TabControl tabs = new TabControl { Name = "printerCenterTabs", Dock = DockStyle.Fill };
        private readonly TextBox details = Readout("printerCenterDetails");
        private readonly Label templateInfo = Label("printerCenterTemplate", "");
        private readonly Label profileInfo = Label("printerCenterProfile", UiText.Get("请先读取打印队列。"));
        private readonly Label status = Label("printerCenterStatus", UiText.Get("读取能力不会打印；队列可访问不代表实物设备已就绪。"));
        private readonly NumericUpDown width = Number("printerCenterWidth", 10, 5000, 60);
        private readonly NumericUpDown height = Number("printerCenterHeight", 10, 5000, 40);
        private readonly NumericUpDown offsetX = Number("printerCenterOffsetX", -10, 10, 0);
        private readonly NumericUpDown offsetY = Number("printerCenterOffsetY", -10, 10, 0);
        private readonly NumericUpDown observedX = Number("printerCenterObservedX", -30, 30, 0);
        private readonly NumericUpDown observedY = Number("printerCenterObservedY", -30, 30, 0);
        private readonly CheckBox enabled = new CheckBox { Name = "printerCenterEnabled", Text = UiText.Get("启用此设备与纸型的桌面打印校准"), AutoSize = true };
        private readonly TextBox note = new TextBox { Name = "printerCenterNote", MaxLength = 512, Dock = DockStyle.Fill };
        private readonly PictureBox ideal = Picture("printerCenterIdeal");
        private readonly PictureBox corrected = Picture("printerCenterCorrected");
        private readonly Button refresh = Button("printerCenterRefresh", UiText.Get("刷新设备"));
        private readonly Button inspect = Button("printerCenterInspect", UiText.Get("核对纸型 / 驱动"));
        private readonly Button preferences = Button("printerCenterPreferences", UiText.Get("浓度 / 驱动首选项…"));
        private readonly Button windows = Button("printerCenterWindows", UiText.Get("Windows 打印机设置…"));
        private readonly Button save = Button("printerCenterSave", UiText.Get("保存校准档案"), true);
        private readonly Button reload = Button("printerCenterReload", UiText.Get("重载档案"));
        private readonly Button reset = Button("printerCenterReset", UiText.Get("归零并停用"));
        private readonly Button calculate = Button("printerCenterCalculate", UiText.Get("反算并启用修正"));
        private readonly Button previewButton = Button("printerCenterPreview", UiText.Get("更新校准卡预览"));
        private readonly Button png = Button("printerCenterPng", UiText.Get("导出校准卡 PNG…"));
        private readonly Button pdf = Button("printerCenterPdf", UiText.Get("导出校准卡 PDF…"));
        private readonly Button print = Button("printerCenterPrint", UiText.Get("打印校准卡 1 页…"), true);
        private readonly Button close = Button("printerCenterClose", UiText.Get("关闭"));

        internal Func<CancellationToken, Task<PrinterCenterResult>> ListDevices { get; set; }
        internal Func<string, LabelSpec, CancellationToken, Task<PrinterCenterResult>> InspectDevice { get; set; }
        internal Func<string, bool> ConfirmDiscard { get; set; }
        internal Func<string, bool> ConfirmPrint { get; set; }
        internal Func<string, bool> ConfirmProfileChange { get; set; }
        internal Func<string, string> ChooseOutputPath { get; set; }
        internal Action OpenWindowsSettings { get; set; }
        internal Action<string> OpenPreferences { get; set; }
        internal Action<LabelSpec, IList<LabelData>, string, PrinterCalibrationSnapshot> SubmitCard { get; set; }
        internal bool IsBusy { get { return probing || working; } }
        internal bool HasUnsavedChanges { get { return dirty; } }

        public static void ShowFor(IWin32Window owner, LabelSpec currentTemplate = null, string preferredQueue = null)
        { using (var dialog = new PrinterCenterDialog(currentTemplate, preferredQueue)) dialog.ShowDialog(owner); }

        public PrinterCenterDialog(LabelSpec currentTemplate = null, string preferredQueue = null, PrinterProfileStore store = null)
        {
            this.currentTemplate = currentTemplate?.Clone(); this.preferredQueue = preferredQueue; this.store = store ?? new PrinterProfileStore();
            Text = UiText.Get("bearlp · 打印机管理与校准中心"); Name = "printerCenterDialog";
            ClientSize = new Size(1120, 760); MinimumSize = new Size(1030, 710);
            StartPosition = FormStartPosition.CenterParent; Font = Theme.Regular(9F); BackColor = Theme.Background; Icon = Theme.AppIcon();
            var service = new PrinterCenterService(); ListDevices = service.ListAsync; InspectDevice = service.InspectAsync;
            ConfirmDiscard = text => MessageBox.Show(this, text, UiText.Get("未保存的校准"), MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes;
            ConfirmPrint = text => MessageBox.Show(this, text, UiText.Get("确认打印校准卡"), MessageBoxButtons.OKCancel, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.OK;
            ConfirmProfileChange = text => MessageBox.Show(this, text, UiText.Get("管理校准档案"), MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes;
            ChooseOutputPath = extension => { using (var dialog = new SaveFileDialog { Filter = extension == "pdf" ? "PDF (*.pdf)|*.pdf" : "PNG (*.png)|*.png", FileName = "bearlp-calibration." + extension, AddExtension = true, RestoreDirectory = true }) return dialog.ShowDialog(this) == DialogResult.OK ? dialog.FileName : null; };
            OpenWindowsSettings = () => Process.Start(new ProcessStartInfo("ms-settings:printers") { UseShellExecute = true });
            OpenPreferences = PrintService.OpenPrinterPreferences;
            SubmitCard = (spec, labels, queue, calibration) => PrintService.PrintWithCalibration(spec, labels, queue, "bearlp 校准卡", calibration, 1, "校准卡");

            var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 5, Padding = new Padding(16) };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize)); root.RowStyles.Add(new RowStyle(SizeType.AutoSize)); root.RowStyles.Add(new RowStyle(SizeType.AutoSize)); root.RowStyles.Add(new RowStyle(SizeType.Percent, 100)); root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.Controls.Add(new Label { Text = UiText.Get("打印机管理与校准中心"), AutoSize = true, Font = Theme.Bold(17F), ForeColor = Theme.Text, Margin = new Padding(0, 0, 0, 10) }, 0, 0);
            var commands = Flow(); Pair(commands, UiText.Get("Windows 队列"), queues); commands.Controls.Add(refresh); commands.Controls.Add(inspect); commands.Controls.Add(preferences); commands.Controls.Add(windows); root.Controls.Add(commands, 0, 1);
            templateInfo.Margin = new Padding(0, 3, 0, 9); root.Controls.Add(templateInfo, 0, 2);
            var devicePage = new TabPage(UiText.Get("设备信息与模板预检")) { Padding = new Padding(10) };
            var deviceLayout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2 }; deviceLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); deviceLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100)); deviceLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            deviceLayout.Controls.Add(details, 0, 0); var profileActions = Flow(); Pair(profileActions, UiText.Get("已保存的校准"), savedProfiles); profileActions.Controls.Add(disableSaved); profileActions.Controls.Add(deleteSaved); deviceLayout.Controls.Add(profileActions, 0, 1); devicePage.Controls.Add(deviceLayout); tabs.TabPages.Add(devicePage);
            BuildCalibrationPage(); root.Controls.Add(tabs, 0, 3);
            var footer = new TableLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, ColumnCount = 2, Margin = new Padding(0, 8, 0, 0) };
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize)); footer.Controls.Add(status, 0, 0); footer.Controls.Add(close, 1, 0); root.Controls.Add(footer, 0, 4);
            Controls.Add(root); CancelButton = close;
            refreshing = true;
            if (this.currentTemplate != null) { width.Value = Within(this.currentTemplate.PrintWidthMm, width); height.Value = Within(this.currentTemplate.PrintHeightMm, height); }
            previousWidth = width.Value; previousHeight = height.Value; refreshing = false;
            templateInfo.Text = this.currentTemplate == null ? UiText.Get("未选择模板：先用 60 × 40 mm 校准卡；可修改下面的纸型尺寸再核对。") : UiText.Get("当前模板整版：") + this.currentTemplate.PrintWidthMm.ToString("0.###") + " × " + this.currentTemplate.PrintHeightMm.ToString("0.###") + UiText.Get(" mm；模板原稿、业务输入和设计导出保持原样。");
            width.Enabled = height.Enabled = this.currentTemplate == null;
            refresh.Click += async (s, e) => await RefreshDevicesAsync(); inspect.Click += async (s, e) => await InspectSelectedAsync();
            queues.SelectedIndexChanged += async (s, e) => { if (!refreshing) await QueueChangedAsync(); };
            preferences.Click += async (s, e) => await PreferencesAsync(); windows.Click += (s, e) => { try { OpenWindowsSettings(); } catch (Exception ex) { SetStatus(UiText.Get("无法打开 Windows 设置：") + UiText.Get(ex.Message), true); } };
            width.ValueChanged += (s, e) => DimensionsChanged(); height.ValueChanged += (s, e) => DimensionsChanged();
            offsetX.ValueChanged += (s, e) => Edited(); offsetY.ValueChanged += (s, e) => Edited(); enabled.CheckedChanged += (s, e) => Edited(); note.TextChanged += (s, e) => Edited();
            calculate.Click += (s, e) => CalculateCorrection(); reset.Click += (s, e) => { refreshing = true; offsetX.Value = offsetY.Value = 0; enabled.Checked = false; refreshing = false; Edited(); };
            previewButton.Click += (s, e) => UpdatePreview(); save.Click += (s, e) => SaveProfile(); reload.Click += (s, e) => { if (CanDiscard()) LoadProfile(); };
            png.Click += async (s, e) => await ExportAsync("png"); pdf.Click += async (s, e) => await ExportAsync("pdf"); print.Click += async (s, e) => await PrintCardAsync();
            close.Click += (s, e) => Close(); FormClosing += ClosingCenter;
            disableSaved.Click += (s, e) => ChangeSavedProfile(false); deleteSaved.Click += (s, e) => ChangeSavedProfile(true); savedProfiles.SelectedIndexChanged += (s, e) => RefreshActions();
            Shown += async (s, e) => await RefreshDevicesAsync();
            Theme.Apply(this); UiDpi.Configure(this); ReadProfiles(); RefreshActions();
        }

        private static Label Label(string name, string text) { return new Label { Name = name, Text = text, AutoSize = true, Dock = DockStyle.Fill, ForeColor = Theme.TextSecondary }; }
        private static TextBox Readout(string name) { return new TextBox { Name = name, Dock = DockStyle.Fill, ReadOnly = true, Multiline = true, ScrollBars = ScrollBars.Both, WordWrap = false, BackColor = Color.White, Font = Theme.Regular(9F) }; }
        private static NumericUpDown Number(string name, decimal minimum, decimal maximum, decimal value) { return new NumericUpDown { Name = name, Minimum = minimum, Maximum = maximum, Value = value, DecimalPlaces = 2, Increment = 0.1M, Width = 92, Margin = new Padding(0, 3, 10, 4) }; }
        private static PictureBox Picture(string name) { return new PictureBox { Name = name, Dock = DockStyle.Fill, BackColor = Color.White, SizeMode = PictureBoxSizeMode.Zoom, BorderStyle = BorderStyle.FixedSingle }; }
        private static Button Button(string name, string text, bool primary = false) { return new ThemeButton(text, primary ? ThemeButtonKind.Primary : ThemeButtonKind.Secondary) { Name = name, AutoSize = true, Margin = new Padding(0, 2, 8, 4) }; }
        private static FlowLayoutPanel Flow() { return new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, WrapContents = true, Margin = Padding.Empty }; }
        private static void Pair(FlowLayoutPanel parent, string text, Control field) { var group = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty }; group.Controls.Add(new Label { Text = text, AutoSize = true, Margin = new Padding(0, 8, 7, 0) }); group.Controls.Add(field); parent.Controls.Add(group); }
        private static decimal Within(double value, NumericUpDown control) { return Math.Max(control.Minimum, Math.Min(control.Maximum, (decimal)value)); }
        private void BuildCalibrationPage()
        {
            var page = new TabPage(UiText.Get("纸面偏移校准与测试卡")) { Padding = new Padding(10) };
            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 2 }; layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 342)); layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100)); layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            var scroll = new Panel { Dock = DockStyle.Fill, AutoScroll = true, Padding = new Padding(0, 0, 10, 0) };
            var settings = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 1 }; settings.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            var size = Flow(); Pair(size, UiText.Get("宽 mm"), width); Pair(size, UiText.Get("高 mm"), height); settings.Controls.Add(size);
            profileInfo.MaximumSize = new Size(315, 0); profileInfo.Margin = new Padding(0, 4, 0, 10); settings.Controls.Add(profileInfo);
            enabled.MaximumSize = new Size(315, 0); settings.Controls.Add(enabled);
            var offsets = Flow(); Pair(offsets, UiText.Get("修正 X mm"), offsetX); Pair(offsets, UiText.Get("修正 Y mm"), offsetY); settings.Controls.Add(offsets);
            settings.Controls.Add(new Label { AutoSize = true, MaximumSize = new Size(315, 0), Text = UiText.Get("纸面方向：正 X 向右，正 Y 向下。仅平移，不缩放条码；修正范围 ±10 mm。"), ForeColor = Theme.TextSecondary, Margin = new Padding(0, 4, 0, 12) });
            settings.Controls.Add(new Label { AutoSize = true, Text = UiText.Get("量测刚打印的校准卡（右 / 下偏为正）"), ForeColor = Theme.Text });
            var measured = Flow(); Pair(measured, UiText.Get("偏差 X mm"), observedX); Pair(measured, UiText.Get("偏差 Y mm"), observedY); settings.Controls.Add(measured); settings.Controls.Add(calculate);
            settings.Controls.Add(new Label { AutoSize = true, Text = UiText.Get("备注（可选）"), Margin = new Padding(0, 10, 0, 3) }); settings.Controls.Add(note);
            settings.Controls.Add(new Label { AutoSize = true, MaximumSize = new Size(315, 0), Text = UiText.Get("保存后仅此设备、纸型与 DPI 的桌面打印生效。校准卡导出展示当前草稿；业务 PDF 和模板设计预览不套用设备补偿。浓度、速度请在厂家驱动首选项中设置。"), ForeColor = Theme.TextSecondary, Margin = new Padding(0, 10, 0, 8) });
            scroll.Controls.Add(settings); layout.Controls.Add(scroll, 0, 0);
            var images = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 2, Margin = new Padding(7, 0, 0, 0) }; images.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50)); images.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50)); images.RowStyles.Add(new RowStyle(SizeType.AutoSize)); images.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            images.Controls.Add(new Label { Text = UiText.Get("未补偿定位卡"), AutoSize = true, Margin = new Padding(0, 4, 0, 8) }, 0, 0); images.Controls.Add(new Label { Text = UiText.Get("当前草稿（最终纸面方向）"), AutoSize = true, Margin = new Padding(0, 4, 0, 8) }, 1, 0); images.Controls.Add(ideal, 0, 1); images.Controls.Add(corrected, 1, 1); layout.Controls.Add(images, 1, 0);
            var actions = Flow(); actions.Margin = new Padding(0, 8, 0, 0); actions.Controls.Add(save); actions.Controls.Add(reload); actions.Controls.Add(reset); actions.Controls.Add(previewButton); actions.Controls.Add(png); actions.Controls.Add(pdf); actions.Controls.Add(print); layout.Controls.Add(actions, 0, 1); layout.SetColumnSpan(actions, 2); page.Controls.Add(layout); tabs.TabPages.Add(page);
        }

        private bool CanDiscard() { return !dirty || ConfirmDiscard(UiText.Get("当前校准修改尚未保存。放弃这些修改并继续？")); }
        private bool ReadProfiles() { try { profiles = store.Load(); profileError = false; FillSavedProfiles(); return true; } catch (Exception ex) { profiles = null; profileError = true; profileInfo.Text = UiText.Get("档案未载入；保存与设备校准停用，请先复核原件。"); savedProfiles.Items.Clear(); SetStatus(UiText.Get("校准档案未载入，未应用任何校准：") + UiText.Get(ex.Message), true); return false; } }
        private sealed class SavedChoice { public PrinterCalibrationProfile Profile; public override string ToString() { return Profile.QueueName + " · " + SizeText(Profile.OutputWidthMm, Profile.OutputHeightMm) + " · " + Profile.DpiX + "×" + Profile.DpiY + " DPI · " + (Profile.Enabled ? UiText.Get("启用") : UiText.Get("停用")); } }
        private void FillSavedProfiles() { savedProfiles.Items.Clear(); if (profiles != null) foreach (var profile in profiles.Profiles) savedProfiles.Items.Add(new SavedChoice { Profile = profile.Clone() }); if (savedProfiles.Items.Count > 0) savedProfiles.SelectedIndex = 0; }
        private void ChangeSavedProfile(bool delete)
        {
            var selected = savedProfiles.SelectedItem as SavedChoice;
            if (IsBusy || selected == null || profileError || !CanDiscard()) return;
            if (delete && !ConfirmProfileChange(UiText.Get("删除这条校准档案？") + Environment.NewLine + selected + Environment.NewLine + UiText.Get("不会删除打印机或模板。"))) return;
            try { if (delete) profiles = store.Delete(selected.Profile.Id, profiles.Revision); else { var profile = selected.Profile.Clone(); profile.Enabled = false; profiles = store.Save(profile, profiles.Revision); } dirty = false; FillSavedProfiles(); LoadProfile(); SetStatus(delete ? UiText.Get("已删除所选校准档案，Windows 打印机保持原样。") : UiText.Get("已停用所选档案，其他设备 / 纸型档案保持原样。")); }
            catch (Exception ex) { SetStatus(UiText.Get("档案操作失败，未自动覆盖：") + UiText.Get(ex.Message), true); }
            RefreshActions();
        }
        private void SetStatus(string text, bool error = false) { status.Text = text; status.ForeColor = error ? Theme.Danger : Theme.TextSecondary; }
        private string QueueName { get { return queues.SelectedItem as string; } }
        private int DpiX { get { return device != null && device.DpiX > 0 ? device.DpiX : 203; } }
        private int DpiY { get { return device != null && device.DpiY > 0 ? device.DpiY : 203; } }
        private bool LandscapeMode { get { return device?.Landscape == true || device?.DefaultLandscape == true; } }
        private bool DeviceKnown { get { return device != null && !LandscapeMode && device.Status == "capabilities-read" && device.Available && device.DpiX >= 36 && device.DpiY >= 36 && device.PaperWidthMm > 0 && device.PaperHeightMm > 0 && !string.IsNullOrEmpty(device.DeviceFingerprint); } }
        private double CardWidth { get { return DeviceKnown ? device.PaperWidthMm : (double)width.Value; } }
        private double CardHeight { get { return DeviceKnown ? device.PaperHeightMm : (double)height.Value; } }
        private string BindingText { get { return UiText.Get("档案版面：") + SizeText((double)width.Value, (double)height.Value) + UiText.Get("；校准卡实际纸型：") + (DeviceKnown ? SizeText(CardWidth, CardHeight) : UiText.Get("未确认")) + UiText.Get("。"); } }
        private void SetPicture(PictureBox target, Image image) { var old = target.Image; target.Image = image; old?.Dispose(); }
        private void ClearPreview() { card = null; previewCalibration = null; SetPicture(ideal, null); SetPicture(corrected, null); attempted = false; }
        private void Edited() { if (refreshing) return; dirty = true; ClearPreview(); SetStatus(UiText.Get("校准草稿已改变；更新预览后可保存或试打。保存前不会改变已启用的档案。")); RefreshActions(); }
        private void DimensionsChanged()
        {
            if (refreshing) return;
            if (!CanDiscard()) { refreshing = true; width.Value = previousWidth; height.Value = previousHeight; refreshing = false; return; }
            previousWidth = width.Value; previousHeight = height.Value; dirty = false; device = null; check = null; ClearPreview(); SetStatus(UiText.Get("纸型已改变，请点击“核对纸型 / 驱动”读取并载入该尺寸的档案。")); RefreshActions();
        }
        private void RefreshActions()
        {
            bool free = !probing && !working;
            refresh.Enabled = !working; inspect.Enabled = !working && QueueName != null; queues.Enabled = !working;
            preferences.Enabled = free && QueueName != null; windows.Enabled = free;
            width.Enabled = height.Enabled = free && currentTemplate == null;
            bool calibrationAllowed = free && !LandscapeMode;
            offsetX.Enabled = offsetY.Enabled = enabled.Enabled = observedX.Enabled = observedY.Enabled = note.Enabled = calibrationAllowed;
            calculate.Enabled = reset.Enabled = previewButton.Enabled = calibrationAllowed;
            save.Enabled = free && DeviceKnown && !profileError && card != null; reload.Enabled = free && DeviceKnown;
            png.Enabled = pdf.Enabled = free && DeviceKnown && card != null; print.Enabled = free && DeviceKnown && card != null && !attempted;
            close.Enabled = !working;
            savedProfiles.Enabled = free; disableSaved.Enabled = deleteSaved.Enabled = free && !profileError && savedProfiles.SelectedItem != null;
        }
        private CancellationToken BeginProbe()
        {
            cancellation?.Cancel(); cancellation?.Dispose(); cancellation = new CancellationTokenSource(); probing = true; generation++; RefreshActions(); return cancellation.Token;
        }
        internal async Task RefreshDevicesAsync()
        {
            if (working || !CanDiscard()) return;
            dirty = false; var token = BeginProbe(); int ticket = generation; string previous = QueueName ?? preferredQueue; device = null; ClearPreview(); SetStatus(UiText.Get("正在读取 Windows 打印队列…"));
            try {
                var result = await ListDevices(token); if (ticket != generation || token.IsCancellationRequested || IsDisposed) return;
                refreshing = true; queues.Items.Clear(); foreach (var item in result.Queues ?? new List<PrinterDeviceInfo>()) queues.Items.Add(item.QueueName);
                if (previous != null && queues.Items.Contains(previous)) queues.SelectedItem = previous;
                else { string defaultQueue = result.Queues?.FirstOrDefault(q => q.IsDefault)?.QueueName; if (defaultQueue != null && queues.Items.Contains(defaultQueue)) queues.SelectedItem = defaultQueue; else if (queues.Items.Count > 0) queues.SelectedIndex = 0; }
                selectedQueueIndex = queues.SelectedIndex; refreshing = false;
                details.Text = UiText.Get(result.Message) ?? "";
                if (queues.Items.Count == 0) { SetStatus(result.Status == "ok" ? UiText.Get("没有读到打印队列。请打开 Windows 打印机设置，安装或连接厂家驱动后刷新。") : UiText.Get("队列读取未完成：") + UiText.Get(result.Message) + UiText.Get("。请刷新重试，Windows 设置未改变。"), true); return; }
                if (result.Truncated) SetStatus(UiText.Get("队列列表已截断，请减少系统中的重复队列后再核对。"), true);
            } catch (OperationCanceledException) { }
            catch (Exception ex) { if (ticket == generation) SetStatus(UiText.Get("读取队列失败：") + UiText.Get(ex.Message), true); }
            finally { refreshing = false; if (ticket == generation) { probing = false; RefreshActions(); } }
            if (ticket == generation && !token.IsCancellationRequested && QueueName != null) await InspectSelectedAsync(false);
        }
        private async Task QueueChangedAsync()
        {
            if (working) return;
            if (!CanDiscard()) { refreshing = true; queues.SelectedIndex = selectedQueueIndex; refreshing = false; return; }
            selectedQueueIndex = queues.SelectedIndex; dirty = false; await InspectSelectedAsync(false);
        }
        internal async Task InspectSelectedAsync(bool askDiscard = true)
        {
            if (working || QueueName == null || (askDiscard && !CanDiscard())) return;
            dirty = false; string selected = QueueName; var token = BeginProbe(); int ticket = generation; device = null; check = null; ClearPreview(); SetStatus(UiText.Get("正在限时读取所选驱动与纸型…"));
            LabelSpec probeTemplate;
            try { probeTemplate = currentTemplate?.Clone() ?? PrinterCalibration.CreateCard((double)width.Value, (double)height.Value, 203).CloneSpec(); }
            catch (Exception ex) { probing = false; SetStatus(UiText.Get("纸型不能用于校准卡：") + UiText.Get(ex.Message), true); RefreshActions(); return; }
            try {
                var result = await InspectDevice(selected, probeTemplate, token); if (ticket != generation || token.IsCancellationRequested || IsDisposed) return;
                device = result.Device; check = result.Check; ShowDevice(result); LoadProfile();
                if (device == null) SetStatus(UiText.Get("驱动能力未确认：") + UiText.Get(result.Message), true);
                else SetStatus(UiText.Get("已读取队列与驱动信息。缺纸、开盖及实际出纸状态仍需设备或现场确认。"));
            } catch (OperationCanceledException) { }
            catch (Exception ex) { if (ticket == generation) { details.Text = UiText.Get(ex.Message); SetStatus(UiText.Get("驱动读取失败，未应用校准：") + UiText.Get(ex.Message), true); } }
            finally { if (ticket == generation) { probing = false; RefreshActions(); } }
        }
        private void ShowDevice(PrinterCenterResult result)
        {
            var text = new StringBuilder();
            if (device == null) { details.Text = UiText.Get(result.Message) ?? UiText.Get("驱动能力未确认。"); return; }
            text.AppendLine(UiText.Get("打印队列：") + device.QueueName); text.AppendLine(UiText.Get("厂家驱动：") + (device.DriverName ?? UiText.Get("未确认"))); text.AppendLine(UiText.Get("连接端口：") + (device.PortName ?? UiText.Get("未确认")));
            text.AppendLine(UiText.Get("系统默认：") + (device.IsDefault ? UiText.Get("是") : UiText.Get("否"))); text.AppendLine(UiText.Get("队列可访问：") + (device.Available ? UiText.Get("是（不代表实物设备已就绪）") : UiText.Get("未确认 / 不可用")));
            text.AppendLine(UiText.Get("驱动 DPI：") + (device.DpiX > 0 && device.DpiY > 0 ? device.DpiX + " × " + device.DpiY : UiText.Get("未确认")));
            text.AppendLine(UiText.Get("驱动默认纸型：") + device.DefaultPaperName + "  " + SizeText(device.DefaultPaperWidthMm, device.DefaultPaperHeightMm));
            text.AppendLine(UiText.Get("当前选择后的实际纸型：") + device.PaperName + "  " + SizeText(device.PaperWidthMm, device.PaperHeightMm));
            text.AppendLine(UiText.Get("驱动默认方向：") + (device.DefaultLandscape ? UiText.Get("横向（首版校准暂不支持）") : UiText.Get("纵向")));
            text.AppendLine(UiText.Get("本次选择后方向：") + (device.Landscape ? UiText.Get("横向（首版校准暂不支持）") : UiText.Get("纵向")));
            text.AppendLine(UiText.Get("可打印范围：") + SizeText(device.PrintableWidthMm, device.PrintableHeightMm)); text.AppendLine(UiText.Get("硬边距 X / Y：") + (device.Status == "capabilities-read" ? device.HardMarginXMm.ToString("0.###") + " / " + device.HardMarginYMm.ToString("0.###") + " mm" : UiText.Get("未确认")));
            text.AppendLine(); text.AppendLine(currentTemplate == null ? UiText.Get("60 × 40 mm 或所选尺寸的独立校准卡预检：") : UiText.Get("当前模板的驱动预检：")); text.AppendLine(UiText.Report(check?.Report) ?? UiText.Get("未取得模板预检结果。"));
            text.AppendLine(UiText.Get("速度、浓度、间隙 / 黑标感应、切刀等能力由具体驱动提供，请打开厂家首选项。这里不会安装驱动或更改默认打印机。")); details.Text = text.ToString();
        }
        private static string SizeText(double w, double h) { return w > 0 || h > 0 ? w.ToString("0.###", CultureInfo.InvariantCulture) + " × " + h.ToString("0.###", CultureInfo.InvariantCulture) + " mm" : UiText.Get("未确认"); }
        internal void LoadProfile()
        {
            if (!ReadProfiles()) { RefreshActions(); return; }
            refreshing = true;
            try {
                var existing = DeviceKnown ? profiles.Profiles.FirstOrDefault(p => p.Id == PrinterProfileStore.ProfileKey(QueueName, (double)width.Value, (double)height.Value, device.DpiX, device.DpiY)) : null;
                bool changedIdentity = existing != null && (!string.Equals(existing.DeviceFingerprint, device.DeviceFingerprint, StringComparison.OrdinalIgnoreCase) || Math.Abs(existing.DriverPaperWidthMm - device.PaperWidthMm) > 0.3 || Math.Abs(existing.DriverPaperHeightMm - device.PaperHeightMm) > 0.3 || existing.DriverLandscape != device.Landscape);
                offsetX.Value = existing == null ? 0 : Within(existing.OffsetXMm, offsetX); offsetY.Value = existing == null ? 0 : Within(existing.OffsetYMm, offsetY); enabled.Checked = existing != null && existing.Enabled && !changedIdentity; note.Text = existing?.Note ?? ""; observedX.Value = observedY.Value = 0;
                bool changedDpi = existing == null && device != null && profiles.Profiles.Any(p => p.Enabled && string.Equals(p.QueueName, QueueName, StringComparison.OrdinalIgnoreCase) && Math.Abs(p.OutputWidthMm - (double)width.Value) < 0.001 && Math.Abs(p.OutputHeightMm - (double)height.Value) < 0.001);
                profileInfo.Text = (LandscapeMode ? UiText.Get("当前驱动为横向，校准未应用。请在厂家驱动设为纵向，并用模板打印旋转调整方向后重新检查。") : !DeviceKnown ? UiText.Get("驱动身份、实际纸型或 DPI 未确认：仅供基准示意，不能保存或输出设备校准卡。") : changedIdentity ? UiText.Get("设备身份或实际纸型已改变，旧校准未启用；复核后重新保存。") : changedDpi ? UiText.Get("实际 DPI 已改变，旧校准未套用；可保存新档案，或到设备页停用旧档案。") : existing == null ? UiText.Get("此设备 / 纸型 / DPI 尚无档案。校准默认关闭。") : UiText.Get("已载入当前用户档案：") + (existing.Enabled ? UiText.Get("启用") : UiText.Get("停用")) + UiText.Get("；") + device.DpiX + " × " + device.DpiY + UiText.Get(" DPI。")) + Environment.NewLine + BindingText;
                dirty = changedIdentity; ClearPreview();
            } finally { refreshing = false; }
            UpdatePreview();
        }
        internal void CalculateCorrection()
        {
            try {
                double x = PrinterCalibration.CorrectOffset(enabled.Checked ? (double)offsetX.Value : 0, (double)observedX.Value), y = PrinterCalibration.CorrectOffset(enabled.Checked ? (double)offsetY.Value : 0, (double)observedY.Value);
                if (x < -10 || x > 10 || y < -10 || y > 10) throw new InvalidOperationException(UiText.Get("反算修正超过 ±10 mm，请先核对驱动纸型、感应模式及走纸方向。"));
                refreshing = true; offsetX.Value = (decimal)x; offsetY.Value = (decimal)y; enabled.Checked = true; refreshing = false; Edited(); UpdatePreview();
                SetStatus(UiText.Get("修正 = 当前实际使用修正 − 实测偏差。请先试打核对，再保存档案。"));
            } catch (Exception ex) { refreshing = false; SetStatus(UiText.Get("无法反算修正：") + UiText.Get(ex.Message), true); }
        }
        private PrinterCalibrationSnapshot DraftSnapshot()
        {
            if (!DeviceKnown) return null;
            return PrinterCalibrationSnapshot.Create(QueueName, device.DeviceFingerprint, CardWidth, CardHeight, device.DpiX, device.DpiY,
                enabled.Checked ? (double)offsetX.Value : 0, enabled.Checked ? (double)offsetY.Value : 0,
                PrinterProfileStore.ProfileKey(QueueName, (double)width.Value, (double)height.Value, device.DpiX, device.DpiY), CardWidth, CardHeight, device.Landscape);
        }
        internal void UpdatePreview()
        {
            if (working) return; ClearPreview();
            if (LandscapeMode) { SetStatus(UiText.Get("驱动横向模式暂不应用校准。请在厂家驱动设为纵向，并用模板打印旋转调整方向后重新检查。"), true); RefreshActions(); return; }
            try {
                var next = PrinterCalibration.CreateCard(CardWidth, CardHeight, DpiX); var snapshot = DraftSnapshot();
                LabelRenderer.PageInfo info;
                var baseline = PrinterCalibration.RenderPreview(next.CloneSpec(), next.CloneLabels(), DeviceKnown ? PrinterCalibrationSnapshot.Create(QueueName, device.DeviceFingerprint, CardWidth, CardHeight, DpiX, DpiY, 0, 0) : null, DpiX, out info);
                Bitmap shifted = null;
                try { shifted = PrinterCalibration.RenderPreview(next.CloneSpec(), next.CloneLabels(), snapshot, DpiX, out info); SetPicture(ideal, baseline); baseline = null; SetPicture(corrected, shifted); shifted = null; card = next; previewCalibration = snapshot; }
                finally { baseline?.Dispose(); shifted?.Dispose(); }
                SetStatus(DeviceKnown ? UiText.Get("校准卡按 ") + DpiX + " × " + DpiY + UiText.Get(" DPI 绘制；草稿补偿 ") + (snapshot == null ? "0" : snapshot.OffsetXMm.ToString("0.##") + " / " + snapshot.OffsetYMm.ToString("0.##")) + UiText.Get(" mm。") : UiText.Get("基准卡仅按 203 DPI 示意；请确认设备身份与实际 DPI 后试打。"));
            } catch (Exception ex) { SetStatus(UiText.Get("校准卡未通过：") + UiText.Get(ex.Message), true); }
            RefreshActions();
        }
        internal void SaveProfile()
        {
            if (IsBusy || !DeviceKnown || profileError || card == null) return;
            try {
                var profile = new PrinterCalibrationProfile { QueueName = QueueName, DeviceFingerprint = device.DeviceFingerprint, OutputWidthMm = (double)width.Value, OutputHeightMm = (double)height.Value, DriverPaperWidthMm = device.PaperWidthMm, DriverPaperHeightMm = device.PaperHeightMm, DriverLandscape = device.Landscape, DpiX = device.DpiX, DpiY = device.DpiY, OffsetXMm = (double)offsetX.Value, OffsetYMm = (double)offsetY.Value, Enabled = enabled.Checked, Note = note.Text };
                profile.Id = PrinterProfileStore.ProfileKey(profile.QueueName, profile.OutputWidthMm, profile.OutputHeightMm, profile.DpiX, profile.DpiY);
                profiles = store.Save(profile, profiles.Revision); dirty = false; FillSavedProfiles(); profileInfo.Text = UiText.Get("档案已保存：") + (profile.Enabled ? UiText.Get("启用") : UiText.Get("停用")) + UiText.Get("；仅此设备 / 纸型 / DPI。") + Environment.NewLine + BindingText; SetStatus(UiText.Get("校准档案已保存。模板、业务字段、Windows 默认打印机保持原样。"));
            } catch (Exception ex) { SetStatus(UiText.Get("保存失败，原档案保留：") + UiText.Get(ex.Message) + UiText.Get(" 请重载后复核，未自动覆盖其他窗口的修改。"), true); }
            RefreshActions();
        }
        private async Task PreferencesAsync()
        {
            if (IsBusy || QueueName == null || !CanDiscard()) return; working = true; RefreshActions();
            try { string queue = QueueName; await Task.Run(() => OpenPreferences(queue)); dirty = false; }
            catch (Exception ex) { SetStatus(UiText.Get("无法打开厂家驱动首选项：") + UiText.Get(ex.Message), true); }
            finally { working = false; RefreshActions(); }
            await InspectSelectedAsync(false);
        }
        internal async Task ExportAsync(string extension)
        {
            if (IsBusy || card == null || !DeviceKnown) return; string path = ChooseOutputPath(extension); if (path == null) return;
            var spec = card.CloneSpec(); var labels = card.CloneLabels(); var snapshot = previewCalibration; int dpi = DpiX; string temporary = null; working = true; RefreshActions();
            try {
                string full = Path.GetFullPath(path); temporary = Path.Combine(Path.GetDirectoryName(full), ".bearlp-calibration-" + Guid.NewGuid().ToString("N") + "." + extension); string temp = temporary;
                await Task.Run(() => { LabelRenderer.PageInfo info; using (var bitmap = PrinterCalibration.RenderPreview(spec, labels, snapshot, dpi, out info)) { if (extension == "pdf") PdfWriter.Save(temp, new[] { bitmap }, dpi, spec.PrintWidthMm, spec.PrintHeightMm); else bitmap.Save(temp, ImageFormat.Png); } });
                if (File.Exists(full)) File.Replace(temporary, full, null); else File.Move(temporary, full); temporary = null; SetStatus(UiText.Get("已导出当前草稿校准卡：") + Path.GetFileName(path) + UiText.Get("（1 页）。"));
            } catch (Exception ex) { SetStatus(UiText.Get("导出失败，原目标保留：") + UiText.Get(ex.Message), true); }
            finally { if (temporary != null) try { File.Delete(temporary); } catch { } working = false; RefreshActions(); }
        }
        internal async Task PrintCardAsync()
        {
            if (IsBusy || card == null || !DeviceKnown || attempted) return;
            var selected = QueueName; var spec = card.CloneSpec(); var labels = card.CloneLabels(); var snapshot = previewCalibration;
            string text = UiText.Get("打印机：") + selected + Environment.NewLine + UiText.Get("独立校准卡：") + SizeText(spec.PrintWidthMm, spec.PrintHeightMm) + UiText.Get("，1 页。") + Environment.NewLine +
                UiText.Get("纸面修正 X / Y：") + snapshot.OffsetXMm.ToString("0.##") + " / " + snapshot.OffsetYMm.ToString("0.##") + UiText.Get(" mm。") + Environment.NewLine +
                (dirty ? UiText.Get("本次使用当前未保存草稿，不改已保存档案。") : UiText.Get("本次使用预览所示修正。")) + Environment.NewLine + UiText.Get("将重新核对设备身份、DPI 和纸型后提交；结果不明时先查看打印历史及 Windows 队列，不自动重发。");
            if (!ConfirmPrint(text)) { SetStatus(UiText.Get("已取消，未提交校准卡。")); return; }
            attempted = true; working = true; RefreshActions(); SetStatus(UiText.Get("正在复核并提交校准卡 1 页…"));
            try { await Task.Run(() => SubmitCard(spec, labels, selected, snapshot)); SetStatus(UiText.Get("Windows 队列已接收校准卡 1 页；请量测实物偏差。此次试打已锁定，重新预览后可再次确认试打。")); }
            catch (Exception ex) { SetStatus(UiText.Get("校准卡提交异常，可能尚未入队或结果不明。请先检查历史和队列，勿直接补打。详情：") + UiText.Get(ex.Message), true); }
            finally { working = false; RefreshActions(); }
        }
        private void ClosingCenter(object sender, FormClosingEventArgs e)
        {
            if (working) { e.Cancel = true; SetStatus(UiText.Get("导出或提交尚未结束，请等待结果后关闭。")); return; }
            if (!CanDiscard()) { e.Cancel = true; return; }
            generation++; cancellation?.Cancel();
        }
        protected override void Dispose(bool disposing) { if (disposing) { generation++; var pending = cancellation; cancellation = null; pending?.Cancel(); pending?.Dispose(); SetPicture(ideal, null); SetPicture(corrected, null); } base.Dispose(disposing); }
    }
}
