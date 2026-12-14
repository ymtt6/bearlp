using System;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace bearlp
{
    internal sealed class MaintenanceDialog : Form
    {
        private readonly string userDataRoot, runtimeDirectory, selectedQueue;
        private string templateRoot, inspectedArchive, lastBackupPath, lastReportPath;
        private MaintenanceBackupInfo inspection;
        private MaintenanceRestoreResult restoration;
        private MaintenanceDiagnosticReport diagnosticReport;
        private bool busy;

        private readonly TabControl pages = new TabControl { Name = "maintenancePages", Dock = DockStyle.Fill };
        private readonly TextBox templatePath = PathBox("maintenanceTemplatePath");
        private readonly TextBox archivePath = PathBox("maintenanceArchivePath");
        private readonly TextBox backupSummary = TextBoxArea("maintenanceBackupSummary");
        private readonly TextBox restoreSummary = TextBoxArea("maintenanceRestoreSummary");
        private readonly TextBox restoreLocation = TextBoxArea("maintenanceRestoreLocation");
        private readonly TextBox diagnosticDetail = TextBoxArea("maintenanceDiagnosticDetail");
        private readonly CheckBox applyPreferences = new CheckBox { Name = "maintenanceApplyPreferences", Text = UiText.Get("恢复界面偏好（重启后生效，当前偏好会先自动备份）"), AutoSize = true };
        private readonly Label status = new Label { Name = "maintenanceStatus", AutoSize = true, Dock = DockStyle.Fill, ForeColor = Theme.TextSecondary, Margin = new Padding(0, 8, 8, 4) };
        private readonly ProgressBar progress = new ProgressBar { Name = "maintenanceProgress", Dock = DockStyle.Fill, Height = 8, Style = ProgressBarStyle.Marquee, Visible = false, Margin = new Padding(0, 6, 0, 0) };
        private readonly Button close = new ThemeButton(UiText.Get("关闭")) { Name = "maintenanceClose", AutoSize = true, DialogResult = DialogResult.Cancel };
        private readonly Button chooseTemplates = new ThemeButton(UiText.Get("选择模板目录…")) { Name = "maintenanceChooseTemplates", AutoSize = true };
        private readonly Button backup = new ThemeButton(UiText.Get("创建备份…"), ThemeButtonKind.Primary) { Name = "maintenanceBackup", AutoSize = true };
        private readonly Button inspect = new ThemeButton(UiText.Get("选择并检查备份…")) { Name = "maintenanceInspect", AutoSize = true };
        private readonly Button restore = new ThemeButton(UiText.Get("恢复到新目录…"), ThemeButtonKind.Primary) { Name = "maintenanceRestore", AutoSize = true };
        private readonly Button loadStation = new ThemeButton(UiText.Get("载入工位设置…")) { Name = "maintenanceLoadStation", AutoSize = true };
        private readonly Button openRestored = new ThemeButton(UiText.Get("打开恢复目录")) { Name = "maintenanceOpenRestored", AutoSize = true };
        private readonly Button diagnose = new ThemeButton(UiText.Get("开始只读诊断"), ThemeButtonKind.Primary) { Name = "maintenanceDiagnose", AutoSize = true };
        private readonly Button export = new ThemeButton(UiText.Get("导出脱敏报告…")) { Name = "maintenanceExport", AutoSize = true };
        private readonly DataGridView findings = new DataGridView {
            Name = "maintenanceFindings", Dock = DockStyle.Fill, ReadOnly = true, AllowUserToAddRows = false,
            AllowUserToDeleteRows = false, RowHeadersVisible = false, MultiSelect = false,
            SelectionMode = DataGridViewSelectionMode.FullRowSelect, AutoGenerateColumns = false,
            AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.AllCells, BackgroundColor = Color.White
        };

        // UI tests supply selected paths without opening file dialogs or touching user folders.
        internal Func<string> ChooseBackupPath { get; set; }
        internal Func<string> ChooseArchivePath { get; set; }
        internal Func<string> ChooseRestoreParent { get; set; }
        internal Func<string> ChooseReportPath { get; set; }
        internal Func<string> ChooseTemplateRoot { get; set; }
        internal Action<string> OpenDirectory { get; set; }
        internal bool IsBusy { get { return busy; } }

        internal static void ShowFor(IWin32Window owner, string templateRoot, string selectedQueue = null)
        {
            using (var dialog = new MaintenanceDialog(templateRoot, selectedQueue)) dialog.ShowDialog(owner);
        }

        internal MaintenanceDialog(string templateRoot, string selectedQueue = null, string userDataRoot = null, string runtimeDirectory = null)
        {
            this.templateRoot = templateRoot;
            this.selectedQueue = selectedQueue;
            this.userDataRoot = userDataRoot ?? BrandCompatibility.UserDataRoot;
            this.runtimeDirectory = runtimeDirectory ?? AppDomain.CurrentDomain.BaseDirectory;
            Text = UiText.Get("bearlp · 备份恢复与诊断"); Name = "maintenanceDialog";
            ClientSize = new Size(900, 640); MinimumSize = new Size(800, 560);
            StartPosition = FormStartPosition.CenterParent; BackColor = Theme.Background;
            Font = Theme.Regular(9F); Icon = Theme.AppIcon();

            ChooseBackupPath = () => SaveZip(UiText.Get("保存模板与设置备份"), "bearlp-backup-");
            ChooseArchivePath = OpenBackup;
            ChooseRestoreParent = () => PickDirectory(UiText.Get("选择恢复位置，将在其中新建独立文件夹"), null);
            ChooseReportPath = () => SaveZip(UiText.Get("导出脱敏诊断报告"), "bearlp-diagnostics-");
            ChooseTemplateRoot = () => PickDirectory(UiText.Get("选择要备份的模板所在目录"), this.templateRoot);
            OpenDirectory = directory => Process.Start(new ProcessStartInfo { FileName = directory, UseShellExecute = true });

            var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4, Padding = new Padding(18), Margin = Padding.Empty };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize)); root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100)); root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.Controls.Add(new Label { Text = UiText.Get("备份恢复与诊断"), AutoSize = true, Font = Theme.Bold(18F), ForeColor = Theme.Text, Margin = new Padding(0, 0, 0, 6) }, 0, 0);
            root.Controls.Add(new Label { Text = UiText.Get("保留模板与常用设置，恢复到独立目录；遇到问题时导出一份脱敏诊断报告。"), AutoSize = true, ForeColor = Theme.TextSecondary, Margin = new Padding(0, 0, 0, 12) }, 0, 1);
            BuildBackupPage(); BuildRestorePage(); BuildDiagnosticPage(); root.Controls.Add(pages, 0, 2);
            var footer = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 2, RowCount = 2, Margin = new Padding(0, 8, 0, 0) };
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            footer.Controls.Add(status, 0, 0); footer.Controls.Add(close, 1, 0); footer.Controls.Add(progress, 0, 1); footer.SetColumnSpan(progress, 2);
            root.Controls.Add(footer, 0, 3); Controls.Add(root); CancelButton = close;

            chooseTemplates.Click += delegate { SelectTemplates(); };
            backup.Click += async delegate { await CreateBackupAsync(); };
            inspect.Click += async delegate { await InspectBackupAsync(); };
            restore.Click += async delegate { await RestoreBackupAsync(); };
            diagnose.Click += async delegate { await RunDiagnosticsAsync(); };
            export.Click += async delegate { await ExportDiagnosticsAsync(); };
            loadStation.Click += delegate {
                if (!busy && inspection?.StationSettings != null)
                    StationInterfaceSettingsDialog.ShowForBackup(this, inspection.StationSettings);
            };
            openRestored.Click += delegate {
                if (busy || restoration == null) return;
                try { OpenDirectory(restoration.TemplateDirectory); }
                catch { ShowStatus(UiText.Get("恢复文件已保留，请从上方位置打开该目录。"), ThemeTone.Warning); }
            };
            findings.SelectionChanged += delegate { ShowFinding(); };
            FormClosing += (s, e) => {
                if (!busy) return;
                e.Cancel = true;
                ShowStatus(UiText.Get("当前操作尚未结束，请等待完成后关闭。"), ThemeTone.Neutral);
            };
            Theme.Apply(this); UiDpi.Configure(this);
            RefreshTemplateScope(); ResetInspection(); SetBusy(false);
            ShowStatus(UiText.Get("选择一项操作开始。备份和诊断报告会分别保存到你选择的位置。"), ThemeTone.Neutral);
        }

        private static TextBox PathBox(string name)
        { return new TextBox { Name = name, ReadOnly = true, Dock = DockStyle.Fill, Margin = new Padding(0, 5, 8, 5) }; }
        private static TextBox TextBoxArea(string name)
        { return new TextBox { Name = name, ReadOnly = true, Multiline = true, ScrollBars = ScrollBars.Vertical, Dock = DockStyle.Fill, BackColor = Color.White, Margin = new Padding(0, 8, 0, 8) }; }
        private static Label Hint(string text)
        { return new Label { Text = text, AutoSize = true, Dock = DockStyle.Fill, ForeColor = Theme.TextSecondary, Margin = new Padding(0, 0, 0, 8) }; }
        private static FlowLayoutPanel Actions()
        { return new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, WrapContents = true, Margin = new Padding(0, 5, 0, 3) }; }
        private static TableLayoutPanel PageLayout(TabPage page, params RowStyle[] rows)
        {
            page.BackColor = Theme.Background; page.Padding = new Padding(14);
            var content = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = rows.Length, Margin = Padding.Empty };
            content.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); foreach (var row in rows) content.RowStyles.Add(row);
            page.Controls.Add(content); return content;
        }
        private static RowStyle Auto() { return new RowStyle(SizeType.AutoSize); }
        private static RowStyle Fill(float portion = 100) { return new RowStyle(SizeType.Percent, portion); }

        private void BuildBackupPage()
        {
            var page = new TabPage(UiText.Get("备份")) { Name = "maintenanceBackupPage" };
            var content = PageLayout(page, Auto(), Auto(), Fill(), Auto());
            content.Controls.Add(Hint(UiText.Get("备份已保存的模板文件、界面偏好及工位连接设置。未保存的编辑请先保存；模板图片随文件保留。")), 0, 0);
            var scope = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 2, Margin = Padding.Empty };
            scope.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); scope.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            scope.Controls.Add(templatePath, 0, 0); scope.Controls.Add(chooseTemplates, 1, 0); content.Controls.Add(scope, 0, 1);
            content.Controls.Add(backupSummary, 0, 2); var actions = Actions(); actions.Controls.Add(backup); content.Controls.Add(actions, 0, 3);
            pages.TabPages.Add(page);
        }
        private void BuildRestorePage()
        {
            var page = new TabPage(UiText.Get("恢复")) { Name = "maintenanceRestorePage" };
            var content = PageLayout(page, Auto(), Auto(), Fill(60), Auto(), Auto(), Fill(40));
            content.Controls.Add(Hint(UiText.Get("先检查备份，再选择恢复位置。模板将写入新文件夹，当前编辑内容和原模板保持原样。")), 0, 0);
            var file = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 2, Margin = Padding.Empty };
            file.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); file.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            file.Controls.Add(archivePath, 0, 0); file.Controls.Add(inspect, 1, 0); content.Controls.Add(file, 0, 1);
            content.Controls.Add(restoreSummary, 0, 2); content.Controls.Add(applyPreferences, 0, 3);
            var actions = Actions(); actions.Controls.Add(restore); actions.Controls.Add(loadStation); actions.Controls.Add(openRestored); content.Controls.Add(actions, 0, 4);
            content.Controls.Add(restoreLocation, 0, 5); pages.TabPages.Add(page);
        }
        private void BuildDiagnosticPage()
        {
            var page = new TabPage(UiText.Get("一键诊断")) { Name = "maintenanceDiagnosticPage" };
            var content = PageLayout(page, Auto(), Auto(), Fill(58), Fill(42));
            content.Controls.Add(Hint(UiText.Get("只读检查程序、模板、打印队列和工位配置。报告使用脱敏摘要，不会自动上传或提交打印。")), 0, 0);
            var actions = Actions(); actions.Controls.Add(diagnose); actions.Controls.Add(export); content.Controls.Add(actions, 0, 1);
            findings.DefaultCellStyle.WrapMode = DataGridViewTriState.True;
            findings.Columns.Add(new DataGridViewTextBoxColumn { Name = "diagnosticCategory", HeaderText = UiText.Get("检查项"), Width = 160, SortMode = DataGridViewColumnSortMode.NotSortable });
            findings.Columns.Add(new DataGridViewTextBoxColumn { Name = "diagnosticState", HeaderText = UiText.Get("结果"), Width = 85, SortMode = DataGridViewColumnSortMode.NotSortable });
            findings.Columns.Add(new DataGridViewTextBoxColumn { Name = "diagnosticSummary", HeaderText = UiText.Get("摘要"), AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill, MinimumWidth = 180, SortMode = DataGridViewColumnSortMode.NotSortable });
            content.Controls.Add(findings, 0, 2); content.Controls.Add(diagnosticDetail, 0, 3); pages.TabPages.Add(page);
        }

        private void RefreshTemplateScope()
        {
            templatePath.Text = string.IsNullOrEmpty(templateRoot) ? UiText.Get("未选择模板目录，将仅备份设置") : templateRoot;
            backupSummary.Text = UiText.Get("备份内容\r\n\r\n• 所选目录中已保存的 XML 模板，图片随模板携带。\r\n• 最近目录及两种编辑器的导航顺序。\r\n• 已安装工位的连接设置与打印机映射，密钥沿用恢复机器的当前设置。\r\n\r\n未保存的编辑请先保存。打印历史和自动草稿独立保存在当前用户目录。\r\n备份文件包含模板内容，请保存在你选择的合适位置。");
        }
        private void SelectTemplates()
        {
            if (busy) return;
            string path = ChoosePath(ChooseTemplateRoot); if (string.IsNullOrEmpty(path)) return;
            if (!Directory.Exists(path)) { ShowStatus(UiText.Get("所选模板目录不存在或无法访问，请重新选择。"), ThemeTone.Warning); return; }
            templateRoot = Path.GetFullPath(path); RefreshTemplateScope();
            ShowStatus(UiText.Get("已选择备份范围；当前编辑器的模板目录未切换。"), ThemeTone.Neutral);
        }
        private void ResetInspection()
        {
            inspection = null; inspectedArchive = null; restoration = null;
            archivePath.Text = UiText.Get("尚未选择备份文件");
            restoreSummary.Text = UiText.Get("选择备份文件后，会先校验文件格式、完整性及全部条目，再显示可恢复内容。");
            restoreLocation.Text = UiText.Get("恢复后的文件位置会显示在这里。"); applyPreferences.Checked = false;
        }
        private void SetBusy(bool value)
        {
            busy = value; pages.Enabled = !value; close.Enabled = !value; progress.Visible = value;
            chooseTemplates.Enabled = backup.Enabled = inspect.Enabled = diagnose.Enabled = !value;
            restore.Enabled = !value && inspection != null;
            loadStation.Enabled = !value && inspection?.StationSettings != null;
            openRestored.Enabled = !value && restoration != null;
            applyPreferences.Enabled = !value && inspection != null && inspection.PreferenceCount > 0;
            export.Enabled = !value && diagnosticReport != null;
        }
        private void ShowStatus(string text, ThemeTone tone)
        {
            status.Text = text;
            status.ForeColor = tone == ThemeTone.Warning ? Theme.Warning : tone == ThemeTone.Danger ? Theme.Danger : tone == ThemeTone.Success ? Theme.Success : Theme.TextSecondary;
        }
        private async Task ExecuteAsync(string message, string failure, Func<Task> action)
        {
            if (busy) return; SetBusy(true); ShowStatus(message, ThemeTone.Neutral);
            try { await action(); }
            catch { if (!IsDisposed && !Disposing) ShowStatus(failure, ThemeTone.Warning); }
            finally { if (!IsDisposed && !Disposing) SetBusy(false); }
        }
        internal async Task CreateBackupAsync()
        {
            if (busy) return; string path = ChoosePath(ChooseBackupPath); if (string.IsNullOrEmpty(path)) return;
            if (SamePath(path, lastReportPath)) { ShowStatus(UiText.Get("请为备份与诊断报告选择不同的文件名。"), ThemeTone.Warning); return; }
            await ExecuteAsync(UiText.Get("正在创建备份…"), UiText.Get("备份未完成，请检查模板目录、文件大小及保存位置的写入权限。"), async () => {
                var result = await Task.Run(() => MaintenanceBackup.Backup(templateRoot, userDataRoot, runtimeDirectory, path));
                if (IsDisposed || Disposing) return;
                lastBackupPath = path;
                backupSummary.Text = UiText.Get("备份已创建\r\n\r\n") + path + "\r\n\r\n" + Describe(result);
                ShowStatus(UiText.Get("备份已创建。可到“恢复”页选择此文件检查和恢复。"), result.InvalidTemplateCount > 0 ? ThemeTone.Warning : ThemeTone.Success);
            });
        }
        internal async Task InspectBackupAsync()
        {
            if (busy) return; string path = ChoosePath(ChooseArchivePath); if (string.IsNullOrEmpty(path)) return;
            ResetInspection(); archivePath.Text = path;
            await ExecuteAsync(UiText.Get("正在检查备份完整性…"), UiText.Get("备份检查未通过。请选择完整的 bearlp 备份文件。"), async () => {
                var result = await Task.Run(() => MaintenanceBackup.Inspect(path));
                if (IsDisposed || Disposing) return;
                inspection = result; inspectedArchive = path;
                restoreSummary.Text = Describe(result) + UiText.Get("\r\n\r\n模板恢复到新的独立文件夹。工位设置可单独载入原设置窗口，核对后再保存并应用。");
                ShowStatus(UiText.Get("备份检查通过，请选择要恢复的内容和位置。"), result.InvalidTemplateCount > 0 ? ThemeTone.Warning : ThemeTone.Success);
            });
        }
        internal async Task RestoreBackupAsync()
        {
            if (busy || inspection == null) return; string parent = ChoosePath(ChooseRestoreParent); if (string.IsNullOrEmpty(parent)) return;
            string path = inspectedArchive, expectedHash = inspection.ArchiveSha256;
            bool preferences = applyPreferences.Checked;
            await ExecuteAsync(UiText.Get("正在恢复到新目录…"), UiText.Get("恢复未完成，请重新检查备份文件及恢复位置的写入权限。"), async () => {
                var result = await Task.Run(() => MaintenanceBackup.Restore(path, parent, preferences, userDataRoot, expectedHash));
                if (IsDisposed || Disposing) return;
                restoration = result;
                restoreLocation.Text = UiText.Get("恢复目录：\r\n") + result.TemplateDirectory + UiText.Get("\r\n\r\n模板：") + result.RestoredTemplateCount + UiText.Get(" 个。") +
                    (result.AppliedPreferenceCount > 0 ? UiText.Get("已恢复 ") + result.AppliedPreferenceCount + UiText.Get(" 项界面偏好，重启后生效。\r\n原偏好备份：") + result.PreferenceRollbackDirectory : UiText.Get("界面偏好未应用。")) +
                    UiText.Get("\r\n当前编辑器保持原样；可稍后从首页打开恢复目录。");
                ShowStatus(UiText.Get("恢复已完成，原模板未被覆盖。"), ThemeTone.Success);
            });
        }
        internal async Task RunDiagnosticsAsync()
        {
            if (busy) return; diagnosticReport = null; findings.Rows.Clear(); diagnosticDetail.Clear();
            await ExecuteAsync(UiText.Get("正在只读诊断，打印机驱动检查有等待上限…"), UiText.Get("诊断未能完成，请重试；也可先检查程序目录和用户目录的读取权限。"), async () => {
                var result = await MaintenanceDiagnostics.RunAsync(runtimeDirectory, templateRoot, userDataRoot, selectedQueue);
                if (IsDisposed || Disposing) return;
                diagnosticReport = result;
                foreach (var finding in result.Findings) {
                    int row = findings.Rows.Add(UiText.Get(finding.Category), StateText(finding.Status), UiText.Get(finding.Summary));
                    findings.Rows[row].Tag = finding;
                    findings.Rows[row].Cells[1].Style.ForeColor = finding.Status == "ok" ? Theme.Success : finding.Status == "failed" ? Theme.Danger : Theme.Warning;
                }
                ShowFinding();
                int attention = result.Findings.Count(item => item.Status != "ok");
                ShowStatus(UiText.Get("诊断完成：") + result.Findings.Count + UiText.Get(" 项，") + attention + UiText.Get(" 项需要查看。可导出脱敏报告。"), attention > 0 ? ThemeTone.Warning : ThemeTone.Success);
            });
        }
        internal async Task ExportDiagnosticsAsync()
        {
            if (busy || diagnosticReport == null) return; string path = ChoosePath(ChooseReportPath); if (string.IsNullOrEmpty(path)) return;
            if (SamePath(path, lastBackupPath) || SamePath(path, inspectedArchive)) { ShowStatus(UiText.Get("请为备份与诊断报告选择不同的文件名。"), ThemeTone.Warning); return; }
            var report = diagnosticReport;
            await ExecuteAsync(UiText.Get("正在导出脱敏诊断报告…"), UiText.Get("报告未能保存，请检查保存位置的写入权限。"), async () => {
                await Task.Run(() => MaintenanceDiagnostics.Export(report, path));
                if (!IsDisposed && !Disposing) { lastReportPath = path; ShowStatus(UiText.Get("脱敏报告已保存：") + path, ThemeTone.Success); }
            });
        }
        private void ShowFinding()
        {
            var finding = findings.CurrentRow?.Tag as MaintenanceDiagnosticFinding;
            diagnosticDetail.Text = finding == null ? UiText.Get("选择一条检查结果查看建议。") : UiText.Get(finding.Category) + " · " + StateText(finding.Status) + "\r\n\r\n" +
                UiText.Get(finding.Summary) + UiText.Get("\r\n\r\n建议：") + UiText.Get(finding.Advice) +
                (finding.Details == null || finding.Details.Length == 0 ? "" : "\r\n\r\n" + string.Join("\r\n", finding.Details.Select(UiText.Get)));
        }
        private static string Describe(MaintenanceBackupInfo info)
        {
            DateTime created;
            string time = DateTime.TryParse(info.CreatedUtc, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out created) ? created.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss") : UiText.Get("未提供");
            return UiText.Get("创建时间：") + time + UiText.Get("\r\n程序版本：") + info.ApplicationVersion + UiText.Get("\r\n模板：") + info.TemplateCount + UiText.Get(" 个") +
                (info.InvalidTemplateCount > 0 ? UiText.Get("（其中 ") + info.InvalidTemplateCount + UiText.Get(" 个当前无法校验，原文件已保留，恢复后需检查）") : "") +
                UiText.Get("\r\n界面偏好：") + info.PreferenceCount + UiText.Get(" 项\r\n工位连接设置：") + (info.StationSettings == null ? UiText.Get(info.StationNote) : UiText.Get("有，密钥沿用当前工位")) + (info.Warnings == null || info.Warnings.Length == 0 ? "" : "\r\n\r\n" + string.Join("\r\n", info.Warnings.Select(UiText.Get)));
        }
        private static string StateText(string state)
        { switch (state) { case "ok": return UiText.Get("正常"); case "warning": return UiText.Get("警告"); case "failed": return UiText.Get("失败"); default: return UiText.Get("未确认"); } }
        private static bool SamePath(string first, string second)
        {
            if (string.IsNullOrEmpty(first) || string.IsNullOrEmpty(second)) return false;
            try { return string.Equals(Path.GetFullPath(first), Path.GetFullPath(second), StringComparison.OrdinalIgnoreCase); }
            catch (Exception error) when (error is ArgumentException || error is NotSupportedException || error is PathTooLongException) { return false; }
        }
        private string ChoosePath(Func<string> choose)
        {
            try { return choose?.Invoke(); }
            catch { ShowStatus(UiText.Get("无法打开路径选择窗口，请检查所选位置后重试。"), ThemeTone.Warning); return null; }
        }
        private string PickDirectory(string description, string initial)
        {
            using (var picker = new FolderBrowserDialog { Description = description, ShowNewFolderButton = true, SelectedPath = initial ?? "" })
                return picker.ShowDialog(this) == DialogResult.OK ? picker.SelectedPath : null;
        }
        private string SaveZip(string title, string prefix)
        {
            using (var picker = new SaveFileDialog { Title = title, Filter = UiText.Get("ZIP 文件 (*.zip)|*.zip"), DefaultExt = "zip", AddExtension = true, OverwritePrompt = true, FileName = prefix + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".zip" })
                return picker.ShowDialog(this) == DialogResult.OK ? picker.FileName : null;
        }
        private string OpenBackup()
        {
            using (var picker = new OpenFileDialog { Title = UiText.Get("选择 bearlp 备份文件"), Filter = UiText.Get("ZIP 备份 (*.zip)|*.zip"), CheckFileExists = true, Multiselect = false })
                return picker.ShowDialog(this) == DialogResult.OK ? picker.FileName : null;
        }
    }
}
