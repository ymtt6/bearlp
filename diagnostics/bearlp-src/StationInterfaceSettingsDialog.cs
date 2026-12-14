using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Diagnostics;
using System.Linq;
using System.Windows.Forms;

namespace bearlp
{
    internal sealed class StationInterfaceSettingsDialog : Form
    {
        private StationInterfaceSettings model;
        private readonly ComboBox address = new ComboBox { Name = "interfaceAddress", DropDownStyle = ComboBoxStyle.DropDownList, Width = 210 };
        private readonly NumericUpDown port = new NumericUpDown { Name = "interfacePort", Minimum = 1, Maximum = 65535, Value = 18190, Width = 110 };
        private readonly TextBox station = new TextBox { Name = "interfaceStation", Width = 260, MaxLength = 128 };
        private readonly TextBox apiKey = new TextBox { Name = "interfaceApiKey", Width = 340, UseSystemPasswordChar = true, MaxLength = 4096 };
        private readonly TextBox remoteHost = new TextBox { Name = "interfaceRemoteHost", Width = 210 };
        private readonly Label endpoint = new Label { Name = "interfaceEndpoint", AutoSize = true, ForeColor = Theme.Primary };
        private readonly Label status = new Label { Name = "interfaceStatus", Dock = DockStyle.Fill, AutoSize = true, ForeColor = Theme.TextSecondary };
        private readonly Label installation = new Label { Name = "interfaceInstallation", Dock = DockStyle.Fill, AutoSize = true };
        private readonly CheckBox showKey = new CheckBox { Name = "interfaceShowKey", Text = UiText.Get("显示密钥"), AutoSize = true };
        private readonly CheckBox maintenance = new CheckBox { Name = "interfaceMaintenance", Text = UiText.Get("我已暂停上游派发，并等待当前打印完成"), AutoSize = true };
        private readonly DataGridView printers = new DataGridView { Name = "interfacePrinters", Dock = DockStyle.Fill,
            AllowUserToAddRows = true, AllowUserToDeleteRows = true, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
            BackgroundColor = Theme.Surface, BorderStyle = BorderStyle.FixedSingle, RowHeadersWidth = 28 };
        private readonly Button apply = new ThemeButton(UiText.Get("保存并应用"), ThemeButtonKind.Primary) { Name = "applyInterfaceSettings", AutoSize = true };
        private readonly Button check = new ThemeButton(UiText.Get("检查已保存接口")) { Name = "checkInterfaceStatus", AutoSize = true };
        private readonly Button openPage = new ThemeButton(UiText.Get("打开打印网页")) { Name = "openStationWeb", AutoSize = true };
        private readonly FlowLayoutPanel mappingHeader = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, Margin = new Padding(0, 10, 0, 5) };
        private readonly TableLayoutPanel configuration = new TableLayoutPanel { Name = "interfaceConfiguration", Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 7, AutoSize = true };
        private BindingList<StationPrinterMapping> mappings;
        private bool busy;
        private OnboardingSession guide;
        private bool guideApplied, guideChecked;

        internal static void ShowGuided(IWin32Window owner)
        {
            using (var dialog = new StationInterfaceSettingsDialog(StationInterfaceSettings.Load(AppDomain.CurrentDomain.BaseDirectory))) {
                dialog.Shown += (s, e) => dialog.BeginInvoke((Action)dialog.StartGuide);
                dialog.ShowDialog(owner);
            }
        }

        internal void StartGuide()
        {
            guideApplied = guideChecked = false;
            if (!model.IsInstalled || !model.CanApply) {
                guide = OnboardingGuide.Start(this, "station", new[] {
                    OnboardingContent.Step(UiText.Get("请在连接打印机的电脑上准备工位"), model.IsInstalled
                        ? UiText.Get("当前安装缺少设置辅助程序。请先用新版安装包更新这台接收电脑，再从已安装的 bearlp 打开设置。更新前核对并保留当前工位配置和模板。")
                        : UiText.Get("这台电脑尚未安装工位接收服务。请在连接打印机的电脑上运行 bearlp 安装包，安装驱动、放好生产模板，再从已安装的 bearlp 打开“设置”。如果你只想向现有工位打印，返回“远程打印”即可，无需在发送电脑安装接收服务。"),
                        () => new Control[] { installation }) });
                return;
            }
            guide = OnboardingGuide.Start(this, "station", new[] {
                OnboardingContent.Step(UiText.Get("这台电脑负责接收并出纸"), UiText.Get("打印机、Windows 驱动和生产模板都准备在这台电脑。接收工位使用其部署的 Runtime/template 目录，桌面切换本地目录不会自动改变接收服务的模板。工位账号需保持登录。"),
                    () => new Control[] { installation }),
                OnboardingContent.Step(UiText.Get("确认本机地址和端口"), UiText.Get("选择其他电脑能够访问的本机 IPv4、端口及工位名称。这是接收电脑的地址；后面会显示可供发送方使用的网址。"),
                    () => new Control[] { address, port, station }),
                OnboardingContent.Step(UiText.Get("准备密钥与允许访问的电脑"), UiText.Get("API Key 是发送方的连接凭据。填写实际发送电脑或业务服务器的 IPv4；接收电脑的网络与端口需要可达。变更密钥后，要同步通知发送方更新。"),
                    () => new Control[] { apiKey, remoteHost }),
                OnboardingContent.Step(UiText.Get("映射实际打印机"), UiText.Get("为实际 Windows 打印队列设置接口标识。发送方看到的目标来自这些映射。请确认驱动、标签尺寸和队列可用，模板也已部署在接收工位。"),
                    () => new Control[] { printers }),
                OnboardingContent.Step(UiText.Get("核对后保存并应用"), UiText.Get("先暂停上游派发并等当前打印完成，再勾选维护确认、亲自点击“保存并应用”。此操作需要管理员授权并短暂重启接收服务；取消或失败不会推进指引。"),
                    () => new Control[] { maintenance, apply }, true, () => guideApplied && !busy),
                OnboardingContent.Step(UiText.Get("检查已保存的接收接口"), UiText.Get("点击“检查已保存接口”。连接正常后再把地址与密钥提供给发送方；检查失败时，根据窗口提示核对服务、地址与端口。这里只检查连接，不会打印。"),
                    () => new Control[] { check, status }, true, () => guideChecked && !busy),
                OnboardingContent.Step(UiText.Get("从其他电脑开始打印"), UiText.Get("将“网页与接口地址”和 API Key 通过合适方式交给允许访问的电脑。对方可在 bearlp“远程打印”输入它们，也可用浏览器打开工位网址。先预览并试打一张，再由现场核对出纸。"),
                    () => new Control[] { endpoint, openPage }) });
        }

        internal static void ShowFor(IWin32Window owner)
        {
            using (var dialog = new StationInterfaceSettingsDialog(StationInterfaceSettings.Load(AppDomain.CurrentDomain.BaseDirectory)))
                dialog.ShowDialog(owner);
        }

        internal static void ShowForBackup(IWin32Window owner, MaintenanceStationSnapshot snapshot)
        {
            if (snapshot == null) throw new ArgumentNullException(nameof(snapshot));
            var current = StationInterfaceSettings.Load(AppDomain.CurrentDomain.BaseDirectory);
            if (!current.IsInstalled)
            {
                MessageBox.Show(owner, UiText.Get("请先安装工位接收服务，再载入备份中的连接设置。"),
                    UiText.Get("恢复工位设置"), MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            snapshot.ApplyTo(current);
            using (var dialog = new StationInterfaceSettingsDialog(current))
            {
                dialog.status.Text = UiText.Get("已载入备份设置，尚未应用。请核对本机地址及队列；密钥沿用当前工位。");
                dialog.ShowDialog(owner);
            }
        }

        internal StationInterfaceSettingsDialog(StationInterfaceSettings settings)
        {
            model = settings ?? throw new ArgumentNullException(nameof(settings));
            Text = UiText.Get("设置 · 工位接口");
            Name = "stationInterfaceSettingsDialog";
            ClientSize = new Size(820, 720);
            MinimumSize = new Size(720, 640);
            StartPosition = FormStartPosition.CenterParent;
            BackColor = Theme.Background;
            Font = Theme.Regular(9F);
            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 8, Padding = new Padding(20) };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            installation.Margin = new Padding(0, 0, 0, 14);
            installation.MaximumSize = new Size(760, 0);
            status.MaximumSize = new Size(350, 0);
            layout.Controls.Add(installation, 0, 0);
            layout.Controls.Add(OnboardingGuide.Header(UiText.Get("连接打印机的接收电脑"), OnboardingGuide.Entry(UiText.Get("工位配置指引"), "stationGuide", StartGuide)), 0, 1);
            configuration.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 150));
            configuration.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            AddRow(0, UiText.Get("本机监听 IPv4"), address);
            AddRow(1, UiText.Get("监听端口"), port);
            AddRow(2, UiText.Get("工位名称"), station);
            var keyRow = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, WrapContents = true, Margin = Padding.Empty };
            keyRow.Controls.Add(apiKey);
            keyRow.Controls.Add(showKey);
            var generate = new ThemeButton(UiText.Get("生成新密钥")) { Name = "generateInterfaceKey", AutoSize = true };
            generate.Click += (s, e) => {
                apiKey.Text = StationInterfaceSettings.GenerateApiKey();
                status.Text = UiText.Get("已生成新密钥。保存应用后，请同步更新调用方的 API Key。");
            };
            keyRow.Controls.Add(generate);
            AddRow(3, "API Key", keyRow);
            AddRow(4, UiText.Get("允许访问的电脑 IPv4"), remoteHost);
            var webRow = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, WrapContents = true, Margin = Padding.Empty };
            webRow.Controls.Add(endpoint);
            webRow.Controls.Add(openPage);
            openPage.Click += (s, e) => {
                try { Process.Start(new ProcessStartInfo(model.ConfiguredListenUrl) { UseShellExecute = true }); }
                catch { status.Text = UiText.Get("无法打开浏览器，请手动访问已保存的工位地址。"); }
            };
            AddRow(5, UiText.Get("网页与接口地址"), webRow);
            AddRow(6, "", new Label { AutoSize = true, Text = UiText.Get("浏览器电脑或业务服务器均可作为调用方，无需 CETA。"), ForeColor = Theme.TextSecondary });
            layout.Controls.Add(configuration, 0, 2);
            mappingHeader.Controls.Add(new Label { Text = UiText.Get("打印机映射"), AutoSize = true, Font = Theme.Bold(9F), Margin = new Padding(0, 6, 15, 0) });
            var remove = new ThemeButton(UiText.Get("删除选中映射"), ThemeButtonKind.Danger) { AutoSize = true };
            remove.Click += (s, e) => {
                if (printers.CurrentRow != null && !printers.CurrentRow.IsNewRow) printers.Rows.Remove(printers.CurrentRow);
            };
            mappingHeader.Controls.Add(remove);
            var refresh = new ThemeButton(UiText.Get("刷新打印队列")) { AutoSize = true };
            refresh.Click += (s, e) => ConfigurePrinterColumns();
            mappingHeader.Controls.Add(refresh);
            layout.Controls.Add(mappingHeader, 0, 3);
            printers.AutoGenerateColumns = false;
            printers.DataError += (s, e) => { e.ThrowException = false; };
            layout.Controls.Add(printers, 0, 4);
            var notes = new Label { AutoSize = true, Dock = DockStyle.Fill, Margin = new Padding(0, 12, 0, 8), ForeColor = Theme.TextSecondary,
                Text = UiText.Get("保存应用需要管理员授权，会短暂重启接收服务。修改地址或密钥后请同步调用方。\r\n从允许访问的电脑打开上方网页地址即可远程打印；工位账号需保持登录。") };
            layout.Controls.Add(notes, 0, 5);
            var confirmation = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, Margin = Padding.Empty };
            confirmation.Controls.Add(maintenance);
            layout.Controls.Add(confirmation, 0, 6);
            var footer = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 2, Margin = new Padding(0, 10, 0, 0) };
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            footer.Controls.Add(status, 0, 0);
            var actions = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Dock = DockStyle.Fill };
            var close = new ThemeButton(UiText.Get("关闭")) { AutoSize = true, DialogResult = DialogResult.Cancel };
            actions.Controls.Add(check);
            actions.Controls.Add(apply);
            actions.Controls.Add(close);
            footer.Controls.Add(actions, 1, 0);
            layout.Controls.Add(footer, 0, 7);
            Controls.Add(layout);
            CancelButton = close;
            showKey.CheckedChanged += (s, e) => apiKey.UseSystemPasswordChar = !showKey.Checked;
            address.SelectedIndexChanged += (s, e) => UpdateEndpoint();
            port.ValueChanged += (s, e) => UpdateEndpoint();
            maintenance.CheckedChanged += (s, e) => UpdateEnabledState();
            check.Click += async (s, e) => {
                SetBusy(true, UiText.Get("正在读取已保存接口的状态…"));
                try { string rawStatus = await model.CheckStatusAsync(); guideChecked = rawStatus.StartsWith("接收服务连接正常", StringComparison.Ordinal); status.Text = UiText.Get(rawStatus); }
                finally { SetBusy(false, null); }
            };
            apply.Click += async (s, e) => {
                try {
                    ReadInputs();
                    string validation = model.Validate();
                    if (validation != null) { status.Text = UiText.Get(validation); return; }
                    if (!maintenance.Checked) { status.Text = UiText.Get("请先确认已暂停上游派发并等待打印完成。"); return; }
                    SetBusy(true, UiText.Get("正在申请管理员授权并应用设置…"));
                    var result = await model.ApplyAsync(true);
                    status.Text = UiText.Get(result.Message);
                    if (result.Ok) {
                        guideApplied = true;
                        model = StationInterfaceSettings.Load(model.InstallRoot);
                        LoadInputs();
                    }
                } catch {
                    status.Text = UiText.Get("无法应用接口设置，请检查配置内容、安装状态及管理员授权。");
                } finally { SetBusy(false, null); }
            };
            FormClosing += (s, e) => {
                if (!busy) return;
                e.Cancel = true;
                status.Text = UiText.Get("正在处理接口操作，请等待完成后关闭。");
            };
            Theme.Apply(this);
            LoadInputs();
            Shown += (s, e) => OnboardingGuide.Offer(this, "station", StartGuide);
        }

        private void AddRow(int row, string title, Control control)
        {
            configuration.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            configuration.Controls.Add(new Label { Text = title, AutoSize = true, Margin = new Padding(0, 8, 10, 8) }, 0, row);
            configuration.Controls.Add(control, 1, row);
        }
        private void ConfigurePrinterColumns()
        {
            printers.EndEdit();
            printers.Columns.Clear();
            printers.Columns.Add(new DataGridViewTextBoxColumn { Name = "printerKey", DataPropertyName = "Key", HeaderText = UiText.Get("接口标识 printerKey"), FillWeight = 35 });
            var column = new DataGridViewComboBoxColumn { Name = "windowsQueue", DataPropertyName = "Queue", HeaderText = UiText.Get("Windows 打印队列"), FillWeight = 65, DisplayStyle = DataGridViewComboBoxDisplayStyle.DropDownButton };
            var queues = new HashSet<string>(StringComparer.Ordinal);
            try { foreach (string queue in PrintService.GetPrinters()) queues.Add(queue); }
            catch { status.Text = UiText.Get("无法读取 Windows 打印队列，请检查打印服务。"); }
            if (mappings != null) foreach (var mapping in mappings) if (!string.IsNullOrWhiteSpace(mapping.Queue)) queues.Add(mapping.Queue);
            foreach (string queue in queues.OrderBy(q => q, StringComparer.CurrentCulture)) column.Items.Add(queue);
            printers.Columns.Add(column);
        }
        private void LoadInputs()
        {
            installation.Text = model.IsInstalled ? UiText.Get("当前工位安装目录  ") + model.InstallRoot :
                UiText.Get(model.LoadError) ?? UiText.Get("当前程序尚未安装工位接收服务。请先运行安装包，再从已安装的 bearlp 打开接口设置。");
            address.Items.Clear();
            try { address.Items.AddRange(StationInterfaceSettings.GetLocalAddresses()); }
            catch { status.Text = UiText.Get("无法读取本机网卡地址。"); }
            if (!string.IsNullOrEmpty(model.ListenAddress) && !address.Items.Contains(model.ListenAddress)) address.Items.Add(model.ListenAddress);
            if (address.Items.Contains(model.ListenAddress ?? "")) address.SelectedItem = model.ListenAddress;
            else if (address.Items.Count > 0) address.SelectedIndex = 0;
            port.Value = Math.Max(port.Minimum, Math.Min(port.Maximum, model.Port));
            station.Text = model.Station ?? "";
            apiKey.Text = model.ApiKey ?? "";
            showKey.Checked = false;
            remoteHost.Text = model.RemoteHost ?? "";
            mappings = new BindingList<StationPrinterMapping>(model.Printers.Select(p => new StationPrinterMapping { Key = p.Key, Queue = p.Queue }).ToList());
            printers.DataSource = mappings;
            ConfigurePrinterColumns();
            maintenance.Checked = false;
            if (model.IsInstalled && !model.CanApply) status.Text = UiText.Get("此安装缺少设置辅助程序，请用新版安装包更新工位后应用。");
            else if (model.IsInstalled && string.IsNullOrWhiteSpace(model.RemoteHost)) status.Text = UiText.Get("旧配置未保存调用方地址，请填写浏览器电脑或业务服务器的 IPv4。");
            UpdateEndpoint();
            UpdateEnabledState();
        }
        private void ReadInputs()
        {
            printers.EndEdit();
            model.ListenAddress = address.SelectedItem as string;
            model.Port = (int)port.Value;
            model.Station = station.Text.Trim();
            model.ApiKey = apiKey.Text;
            model.RemoteHost = remoteHost.Text.Trim();
            model.Printers = mappings.Select(p => new StationPrinterMapping { Key = p.Key?.Trim(), Queue = p.Queue }).ToList();
        }
        private void UpdateEndpoint()
        {
            endpoint.Text = address.SelectedItem == null ? UiText.Get("请选择本机网卡地址") : "http://" + address.SelectedItem + ":" + (int)port.Value + "/";
        }
        private void SetBusy(bool value, string message)
        {
            busy = value;
            if (message != null) status.Text = message;
            UpdateEnabledState();
        }
        private void UpdateEnabledState()
        {
            configuration.Enabled = model.IsInstalled && !busy;
            printers.Enabled = model.IsInstalled && !busy;
            mappingHeader.Enabled = model.IsInstalled && !busy;
            maintenance.Enabled = model.CanApply && !busy;
            apply.Enabled = model.CanApply && maintenance.Checked && !busy;
            check.Enabled = model.IsInstalled && !busy;
            openPage.Enabled = model.IsInstalled && !busy;
        }
    }
}
