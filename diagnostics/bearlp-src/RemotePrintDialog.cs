using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace bearlp
{
    internal sealed class RemotePrintDialog : Form
    {
        private readonly TextBox endpointInput = new TextBox { Name = "remoteEndpoint", Width = 340 };
        private readonly TextBox keyInput = new TextBox { Name = "remoteApiKey", Width = 340, UseSystemPasswordChar = true, MaxLength = 4096 };
        private readonly Button connectButton = new ThemeButton(UiText.Get("连接工位"), ThemeButtonKind.Primary) { Name = "remoteConnect", AutoSize = true };
        private readonly ComboBox printerSelect = new ComboBox { Name = "remotePrinter", DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill };
        private readonly ComboBox templateSelect = new ComboBox { Name = "remoteTemplate", DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill };
        private readonly NumericUpDown copiesInput = new NumericUpDown { Name = "remoteCopies", Minimum = 1, Maximum = 32767, Value = 1, Width = 110 };
        private readonly TableLayoutPanel fieldRows = new TableLayoutPanel { Name = "remoteFields", AutoSize = true, Dock = DockStyle.Top, ColumnCount = 1 };
        private readonly Button previewButton = new ThemeButton(UiText.Get("生成预览")) { Name = "remotePreview", AutoSize = true, Dock = DockStyle.Fill };
        private readonly PictureBox previewImage = new PictureBox { Name = "remotePreviewImage", Dock = DockStyle.Fill, SizeMode = PictureBoxSizeMode.Zoom, BackColor = Theme.Canvas };
        private readonly CheckBox confirmPrint = new CheckBox { Name = "remoteConfirmation", Text = UiText.Get("我已核对预览、目标打印机及份数"), AutoSize = true };
        private readonly Button submitButton = new ThemeButton(UiText.Get("提交到远程工位"), ThemeButtonKind.Primary) { Name = "remoteSubmit", AutoSize = true, Dock = DockStyle.Fill };
        private readonly TextBox jobIdInput = new TextBox { Name = "remoteJobId", Dock = DockStyle.Fill };
        private readonly Button queryButton = new ThemeButton(UiText.Get("查询原作业")) { Name = "remoteQuery", AutoSize = true };
        private readonly ComboBox historySelect = new ComboBox { Name = "remoteHistory", DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill };
        private readonly Label status = new Label { Name = "remoteStatus", AutoSize = true, Dock = DockStyle.Fill, Padding = new Padding(0, 8, 0, 0), ForeColor = Theme.TextSecondary };
        private readonly Label previewStatus = new Label { Name = "remotePreviewStatus", AutoSize = true, Dock = DockStyle.Fill, Text = UiText.Get("连接远程工位后，填写业务内容并生成预览。"), ForeColor = Theme.TextSecondary };
        private readonly Label connectionStatus = new Label { Name = "remoteConnectionStatus", AutoSize = true, Dock = DockStyle.Fill, Text = UiText.Get("工位地址如 http://192.168.1.185:18190/。API Key 仅保存在本窗口内存。"), ForeColor = Theme.TextSecondary };
        private readonly TableLayoutPanel inputPanel = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 8 };
        private readonly Dictionary<string, TextBox> fields = new Dictionary<string, TextBox>(StringComparer.Ordinal);
        private readonly List<PrinterChoice> printers = new List<PrinterChoice>();
        private readonly List<RemoteJobRecord> recent = new List<RemoteJobRecord>();
        private readonly string historyPath;
        private readonly string unifiedHistoryDirectory;
        private readonly int operationTimeoutMs;
        private RemoteStationClient client;
        private Dictionary<string, object> templateFields, templateHashes;
        private RemotePrintRequest pendingPreview;
        private string stationName, connectedEndpoint;
        private bool busy, loading;
        private int revision;
        private OnboardingSession guide;
        private bool guideSubmitted;

        internal static void ShowGuided(IWin32Window owner)
        {
            using (var dialog = new RemotePrintDialog()) {
                dialog.Shown += (s, e) => dialog.BeginInvoke((Action)dialog.StartGuide);
                dialog.ShowDialog(owner);
            }
        }

        internal void StartGuide()
        {
            guideSubmitted = false;
            var preparation = OnboardingContent.Step(UiText.Get("先准备好接收工位"), OnboardingContent.RemotePreparation,
                () => new Control[] { connectionStatus });
            preparation.SecondaryText = UiText.Get("我要配置这台接收工位");
            preparation.SecondaryAction = () => StationInterfaceSettingsDialog.ShowGuided(this);
            guide = OnboardingGuide.Start(this, "remote", new[] {
                preparation,
                OnboardingContent.Step(UiText.Get("填写地址并连接工位"), OnboardingContent.RemoteConnection,
                    () => new Control[] { endpointInput, keyInput, connectButton, status }, true, () => client != null && !busy),
                OnboardingContent.Step(UiText.Get("选择远端模板并填写内容"), OnboardingContent.RemoteFields,
                    () => new Control[] { printerSelect, templateSelect, fieldRows, copiesInput }),
                OnboardingContent.Step(UiText.Get("生成并核对标签预览"), OnboardingContent.RemotePreview,
                    () => new Control[] { previewButton }, true, () => pendingPreview != null && !busy),
                OnboardingContent.Step(UiText.Get("核对后亲自提交"), OnboardingContent.RemoteSubmit,
                    () => new Control[] { previewImage, confirmPrint, submitButton, previewStatus }, true, () => guideSubmitted && !busy),
                OnboardingContent.Step(UiText.Get("结果不明时查询原作业"), OnboardingContent.RemoteResult,
                    () => new Control[] { jobIdInput, queryButton, historySelect }) });
            guide.Sync = () => {
                if (!guide.IsActive || guide.IsReviewing || busy) return;
                if (guide.Index >= 2 && client == null) guide.SetStep(1);
                else if (guide.Index == 4 && pendingPreview == null && !guideSubmitted) guide.SetStep(3);
            };
        }

        internal sealed class RemoteJobRecord
        {
            public string JobId { get; set; }
            public string Endpoint { get; set; }
            public string Station { get; set; }
            public string PrinterKey { get; set; }
            public string PrinterName { get; set; }
            public string TemplateCode { get; set; }
            public int Copies { get; set; }
            public string CreatedAt { get; set; }
            public string State { get; set; }
            public override string ToString() => CreatedAt + " · " + TemplateCode + " · " + Copies + UiText.Get(" 份 · ") + StateLabel(State);
        }
        private sealed class PrinterChoice
        {
            internal string Key, Queue;
            internal bool Available;
            public override string ToString() => Queue + (Available ? "" : UiText.Get("（队列不可用）"));
        }

        internal static void ShowFor(IWin32Window owner)
        {
            using (var dialog = new RemotePrintDialog()) dialog.ShowDialog(owner);
        }

        internal static void ShowQuery(IWin32Window owner, string endpoint, string jobId)
        {
            if (PrintHistoryIntegration.SafeEndpoint(endpoint) == null) return;
            using (var dialog = new RemotePrintDialog()) {
                dialog.endpointInput.Text = endpoint;
                dialog.jobIdInput.Text = jobId;
                dialog.status.Text = UiText.Get("请输入工位密钥并连接，再查询原作业；此操作不会重发打印。");
                dialog.ShowDialog(owner);
            }
        }

        internal RemotePrintDialog(string historyDirectory = null, int operationTimeoutMs = 95000)
        {
            this.operationTimeoutMs = operationTimeoutMs;
            historyPath = Path.Combine(historyDirectory ?? BrandCompatibility.UserDataRoot, "remote-jobs.json");
            unifiedHistoryDirectory = historyDirectory == null ? null : Path.Combine(historyDirectory, "print-history");
            Text = UiText.Get("bearlp · 远程工位打印");
            Name = "remotePrintDialog";
            ClientSize = new Size(1000, 740);
            MinimumSize = new Size(840, 640);
            StartPosition = FormStartPosition.CenterParent;
            Font = Theme.Regular(9F);
            BackColor = Theme.Background;
            var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 5, Padding = new Padding(18) };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            var connection = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 2, Padding = new Padding(0, 0, 0, 14) };
            connection.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 100));
            connection.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            AddConnectionRow(connection, UiText.Get("工位地址"), endpointInput, 0);
            var credentials = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, WrapContents = true, Margin = Padding.Empty };
            credentials.Controls.Add(keyInput);
            credentials.Controls.Add(connectButton);
            AddConnectionRow(connection, "API Key", credentials, 1);
            connection.Controls.Add(connectionStatus, 1, 2);
            root.Controls.Add(OnboardingGuide.Header(UiText.Get("发送到另一台电脑"), OnboardingGuide.Entry(UiText.Get("使用指引"), "remoteGuide", StartGuide)), 0, 0);
            root.Controls.Add(connection, 0, 1);

            var workspace = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1 };
            workspace.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 38));
            workspace.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 62));
            var inputCard = new Panel { Dock = DockStyle.Fill, Padding = new Padding(14), BackColor = Theme.Surface, Margin = new Padding(0, 0, 12, 0) };
            inputPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            for (int row = 0; row < 8; row++) inputPanel.RowStyles.Add(new RowStyle(row == 4 ? SizeType.Percent : SizeType.AutoSize, row == 4 ? 100 : 0));
            inputPanel.Controls.Add(Caption(UiText.Get("打印机")), 0, 0);
            inputPanel.Controls.Add(printerSelect, 0, 1);
            inputPanel.Controls.Add(Caption(UiText.Get("标签模板")), 0, 2);
            inputPanel.Controls.Add(templateSelect, 0, 3);
            var fieldScroll = new Panel { Dock = DockStyle.Fill, AutoScroll = true, Margin = new Padding(0, 12, 0, 8) };
            fieldScroll.Controls.Add(fieldRows);
            inputPanel.Controls.Add(fieldScroll, 0, 4);
            inputPanel.Controls.Add(Caption(UiText.Get("份数")), 0, 5);
            inputPanel.Controls.Add(copiesInput, 0, 6);
            inputPanel.Controls.Add(previewButton, 0, 7);
            inputCard.Controls.Add(inputPanel);
            workspace.Controls.Add(inputCard, 0, 0);
            var outputCard = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 6, BackColor = Theme.Surface, Padding = new Padding(14) };
            outputCard.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            outputCard.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            outputCard.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            for (int row = 2; row < 6; row++) outputCard.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            outputCard.Controls.Add(Caption(UiText.Get("标签预览")), 0, 0);
            outputCard.Controls.Add(previewImage, 0, 1);
            outputCard.Controls.Add(previewStatus, 0, 2);
            outputCard.Controls.Add(confirmPrint, 0, 3);
            outputCard.Controls.Add(submitButton, 0, 4);
            outputCard.Controls.Add(new Label { Text = UiText.Get("Windows 队列接收后，实际出纸仍需现场核对。"), AutoSize = true, Dock = DockStyle.Fill, ForeColor = Theme.TextSecondary, Margin = new Padding(0, 10, 0, 0) }, 0, 5);
            workspace.Controls.Add(outputCard, 1, 0);
            root.Controls.Add(workspace, 0, 2);

            var queries = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 3, Padding = new Padding(0, 14, 0, 0) };
            queries.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 100));
            queries.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            queries.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            queries.Controls.Add(Caption(UiText.Get("近期发送记录")), 0, 0);
            queries.Controls.Add(historySelect, 1, 0);
            var allHistory = new ThemeButton(UiText.Get("全部打印历史")) { Name = "remoteAllHistory", AutoSize = true };
            allHistory.Click += (s, e) => { using (var dialog = new PrintHistoryDialog(unifiedHistoryDirectory)) dialog.ShowDialog(this); };
            queries.Controls.Add(allHistory, 2, 0);
            queries.Controls.Add(Caption(UiText.Get("原作业 ID")), 0, 1);
            queries.Controls.Add(jobIdInput, 1, 1);
            queries.Controls.Add(queryButton, 2, 1);
            root.Controls.Add(queries, 0, 3);
            root.Controls.Add(status, 0, 4);
            root.Resize += (s, e) => {
                status.MaximumSize = new Size(Math.Max(100, root.ClientSize.Width - 40), 0);
                connectionStatus.MaximumSize = new Size(Math.Max(100, connection.ClientSize.Width - 120), 0);
                previewStatus.MaximumSize = new Size(Math.Max(100, outputCard.ClientSize.Width - 28), 0);
            };
            Controls.Add(root);

            endpointInput.TextChanged += (s, e) => CredentialsChanged();
            keyInput.TextChanged += (s, e) => CredentialsChanged();
            templateSelect.SelectedIndexChanged += (s, e) => { if (!loading) BuildFields(); };
            printerSelect.SelectedIndexChanged += (s, e) => InvalidatePreview();
            copiesInput.ValueChanged += (s, e) => InvalidatePreview();
            confirmPrint.CheckedChanged += (s, e) => UpdateEnabledState();
            jobIdInput.TextChanged += (s, e) => UpdateEnabledState();
            historySelect.SelectedIndexChanged += (s, e) => {
                if (loading) return;
                var record = historySelect.SelectedItem as RemoteJobRecord;
                if (record == null) return;
                jobIdInput.Text = record.JobId;
                status.Text = UiText.Get("记录目标 ") + record.Endpoint + " · " + record.PrinterName + " · " + StateLabel(record.State);
            };
            connectButton.Click += async (s, e) => await ConnectAsync();
            previewButton.Click += async (s, e) => await GeneratePreviewAsync();
            submitButton.Click += async (s, e) => await SubmitAsync();
            queryButton.Click += async (s, e) => await QueryAsync();
            FormClosing += (s, e) => { if (busy) { e.Cancel = true; status.Text = UiText.Get("正在等待工位响应，请完成后关闭。"); } };
            LoadHistory();
            RenderHistory();
            Theme.Apply(this);
            UpdateEnabledState();
            Shown += (s, e) => { if (string.IsNullOrEmpty(jobIdInput.Text)) OnboardingGuide.Offer(this, "remote", StartGuide); };
        }

        private static Label Caption(string text) => new Label { Text = text, AutoSize = true, Margin = new Padding(0, 8, 8, 5), ForeColor = Theme.Text };
        private static void AddConnectionRow(TableLayoutPanel panel, string caption, Control input, int row)
        {
            panel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            panel.Controls.Add(Caption(caption), 0, row);
            panel.Controls.Add(input, 1, row);
        }
        private void CredentialsChanged()
        {
            if (loading) return;
            client = null;
            connectedEndpoint = null;
            connectionStatus.Text = UiText.Get("连接地址或密钥已改变，请重新连接工位。");
            InvalidatePreview();
        }
        private void InvalidatePreview()
        {
            if (loading) return;
            revision++;
            pendingPreview = null;
            confirmPrint.Checked = false;
            var old = previewImage.Image;
            previewImage.Image = null;
            old?.Dispose();
            previewStatus.Text = UiText.Get("内容或目标已改变，请重新生成预览。");
            UpdateEnabledState();
        }
        private void SetBusy(bool value, string text)
        {
            busy = value;
            if (text != null) status.Text = text;
            UpdateEnabledState();
        }
        private void UpdateEnabledState()
        {
            bool connected = client != null;
            endpointInput.Enabled = !busy;
            keyInput.Enabled = !busy;
            connectButton.Enabled = !busy;
            inputPanel.Enabled = connected && !busy;
            historySelect.Enabled = !busy;
            jobIdInput.Enabled = !busy;
            previewButton.Enabled = connected && !busy && templateSelect.SelectedItem != null && printerSelect.SelectedItem is PrinterChoice && ((PrinterChoice)printerSelect.SelectedItem).Available;
            confirmPrint.Enabled = pendingPreview != null && !busy;
            submitButton.Enabled = connected && !busy && pendingPreview != null && confirmPrint.Checked;
            queryButton.Enabled = connected && !busy && !string.IsNullOrWhiteSpace(jobIdInput.Text);
        }

        internal async Task ConnectAsync()
        {
            if (busy) return;
            InvalidatePreview();
            SetBusy(true, UiText.Get("正在读取远程工位及模板目录…"));
            try {
                var next = new RemoteStationClient(endpointInput.Text.Trim(), keyInput.Text, operationTimeoutMs);
                var statusTask = next.GetStatusAsync();
                var catalogTask = next.GetCatalogAsync();
                await Task.WhenAll(statusTask, catalogTask);
                var reply = statusTask.Result;
                var catalog = catalogTask.Result;
                string station = RemoteStationClient.Text(reply, "station");
                if (station.Length == 0 || RemoteStationClient.Text(catalog, "station") != station)
                    throw new InvalidOperationException(UiText.Get("远程目录与工位状态不一致，请重新连接。"));
                client = next;
                connectedEndpoint = next.Endpoint;
                stationName = station;
                templateFields = RemoteStationClient.Object(catalog, "templateFields") ?? new Dictionary<string, object>();
                templateHashes = RemoteStationClient.Object(catalog, "templateHashes") ?? new Dictionary<string, object>();
                loading = true;
                try {
                    printers.Clear();
                    foreach (var item in RemoteStationClient.Items(reply, "printers")) {
                        var printer = item as Dictionary<string, object>;
                        if (printer == null) continue;
                        object available;
                        printers.Add(new PrinterChoice { Key = RemoteStationClient.Text(printer, "printerKey"), Queue = RemoteStationClient.Text(printer, "printerName"), Available = printer.TryGetValue("available", out available) && available is bool && (bool)available });
                    }
                    printerSelect.Items.Clear();
                    foreach (var printer in printers) printerSelect.Items.Add(printer);
                    printerSelect.SelectedItem = printers.FirstOrDefault(p => p.Available);
                    templateSelect.Items.Clear();
                    foreach (var item in RemoteStationClient.Items(catalog, "templates")) if (item is string) templateSelect.Items.Add(item);
                    if (templateSelect.Items.Count > 0) templateSelect.SelectedIndex = 0;
                    keyInput.Clear();
                } finally { loading = false; }
                BuildFields();
                connectionStatus.Text = UiText.Get("已连接 ") + stationName + " · " + connectedEndpoint;
                status.Text = UiText.Get("请选择远端队列、模板并填写业务内容。");
            } catch (Exception error) {
                client = null;
                connectedEndpoint = null;
                connectionStatus.Text = UiText.Get("连接未完成");
                status.Text = UiText.Get(error.Message);
            } finally { SetBusy(false, null); }
        }

        private void BuildFields()
        {
            fields.Clear();
            while (fieldRows.Controls.Count > 0) fieldRows.Controls[0].Dispose();
            fieldRows.RowStyles.Clear();
            fieldRows.RowCount = 0;
            string template = templateSelect.SelectedItem as string;
            object raw;
            var names = template != null && templateFields != null && templateFields.TryGetValue(template, out raw) ? raw as object[] : null;
            if (names != null) foreach (string name in names.OfType<string>().Distinct(StringComparer.Ordinal)) {
                int row = fieldRows.RowCount++;
                var label = Caption(name);
                label.MaximumSize = new Size(300, 0);
                fieldRows.Controls.Add(label, 0, row);
                var input = new TextBox { Name = "remoteField_" + name, Tag = name, Dock = DockStyle.Top, Margin = new Padding(0, 0, 8, 6) };
                input.TextChanged += (s, e) => InvalidatePreview();
                fieldRows.Controls.Add(input, 0, fieldRows.RowCount++);
                fields.Add(name, input);
            }
            InvalidatePreview();
        }
        private RemotePrintRequest CaptureRequest()
        {
            var printer = printerSelect.SelectedItem as PrinterChoice;
            string template = templateSelect.SelectedItem as string;
            if (client == null || printer == null || !printer.Available || string.IsNullOrEmpty(template))
                throw new InvalidOperationException(UiText.Get("请先连接工位并选择可用打印机和模板。"));
            var request = new RemotePrintRequest { Station = stationName, JobId = RemoteStationClient.NewJobId(), PrinterKey = printer.Key, TemplateCode = template, Copies = (int)copiesInput.Value };
            foreach (var field in fields) request.Fields[field.Key] = field.Value.Text;
            object hash;
            if (templateHashes.TryGetValue(template, out hash)) request.TemplateSha256 = hash as string;
            return request;
        }

        internal async Task GeneratePreviewAsync()
        {
            if (busy || client == null) return;
            InvalidatePreview();
            int requestedRevision = revision;
            SetBusy(true, UiText.Get("正在生成远程预览…"));
            try {
                var request = CaptureRequest();
                var reply = await client.PreviewAsync(request);
                string hash = RemoteStationClient.Text(reply, "templateSha256");
                if (RemoteStationClient.Text(reply, "jobId") != request.JobId || hash.Length != 64 || !hash.All(Uri.IsHexDigit))
                    throw new InvalidOperationException(UiText.Get("预览缺少对应作业标识或模板版本，请重新生成。"));
                if (!string.IsNullOrEmpty(request.TemplateSha256) && !string.Equals(request.TemplateSha256, hash, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException(UiText.Get("远程模板版本已改变，请重新连接并生成预览。"));
                if (requestedRevision != revision) return;
                string encoded = RemoteStationClient.Text(reply, "pngBase64");
                if (encoded.Length > 8 * 1024 * 1024) throw new InvalidOperationException(UiText.Get("预览图像超过支持大小。"));
                using (var stream = new MemoryStream(Convert.FromBase64String(encoded)))
                using (var decoded = Image.FromStream(stream)) {
                    if ((long)decoded.Width * decoded.Height > 24000000) throw new InvalidOperationException(UiText.Get("预览图像像素过大。"));
                    previewImage.Image = new Bitmap(decoded);
                }
                request.TemplateSha256 = hash;
                pendingPreview = request.Clone();
                var printer = (PrinterChoice)printerSelect.SelectedItem;
                previewStatus.Text = request.TemplateCode + " · " + printer.Queue + " · " + request.Copies + UiText.Get(" 份");
                status.Text = UiText.Get("预览已就绪，请核对标签、打印机及份数后勾选确认。");
            } catch (Exception error) {
                pendingPreview = null;
                status.Text = UiText.Get("预览未完成 · ") + UiText.Get(error.Message);
            } finally { SetBusy(false, null); }
        }

        internal async Task SubmitAsync()
        {
            if (busy || client == null || pendingPreview == null || !confirmPrint.Checked) return;
            var request = pendingPreview.Clone();
            pendingPreview = null;
            confirmPrint.Checked = false;
            SetBusy(true, UiText.Get("正在提交原作业，请等待工位响应…"));
            var selected = printerSelect.SelectedItem as PrinterChoice;
            var record = new RemoteJobRecord { JobId = request.JobId, Endpoint = connectedEndpoint, Station = request.Station, PrinterKey = request.PrinterKey,
                PrinterName = selected?.Queue ?? request.PrinterKey, TemplateCode = request.TemplateCode, Copies = request.Copies,
                CreatedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture), State = "sending" };
            jobIdInput.Text = request.JobId;
            var previousRecords = recent.ToArray();
            try {
                recent.Insert(0, record);
                if (recent.Count > 30) recent.RemoveRange(30, recent.Count - 30);
                SaveHistory();
            } catch {
                recent.Clear();
                recent.AddRange(previousRecords);
                status.Text = UiText.Get("无法保存原作业查询记录，本次请求未发送。请检查本机用户目录权限后重新生成预览。");
                SetBusy(false, null);
                return;
            }
            RenderHistory();
            var unified = PrintHistoryIntegration.BeginRemote(request, connectedEndpoint, record.PrinterName, unifiedHistoryDirectory);
            try {
                guideSubmitted = true;
                var reply = await client.SubmitAsync(request);
                if (RemoteStationClient.Text(reply, "jobId") != request.JobId) throw new InvalidOperationException(UiText.Get("工位回执与原作业标识不一致。"));
                object accepted;
                record.State = reply.TryGetValue("queueAccepted", out accepted) && accepted is bool && (bool)accepted ? "accepted" : "uncertain";
                status.Text = record.State == "accepted" ? UiText.Get("远程工位已提交到 Windows 队列，实际出纸请现场核对。") : UiText.Get("原作业结果待核对，请使用已保留的作业 ID 查询。");
            } catch (Exception error) {
                record.State = "uncertain";
                status.Text = UiText.Get("提交结果待核对 · ") + UiText.Get(error.Message) + UiText.Get(" 请查询原作业并核对现场，勿直接重发同一标签。");
            } finally {
                unified.State = record.State; unified.ResultCode = "remote-response";
                new PrintHistoryStore(unifiedHistoryDirectory).Save(unified);
                if (PrintHistoryStore.LastWarning != null) status.Text += " · " + UiText.Get(PrintHistoryStore.LastWarning);
                try { SaveHistory(); } catch { status.Text += UiText.Get(" 本机记录更新失败，请保留作业 ID。"); }
                previewStatus.Text = UiText.Get("本次预览已用于提交。再次打印需要重新生成预览。");
                RenderHistory();
                SetBusy(false, null);
            }
        }

        internal async Task QueryAsync()
        {
            if (busy || client == null) return;
            string id = jobIdInput.Text.Trim();
            if (id.Length == 0) return;
            var record = recent.FirstOrDefault(r => r.JobId == id);
            if (record != null && !string.Equals(record.Endpoint, connectedEndpoint, StringComparison.OrdinalIgnoreCase)) {
                status.Text = UiText.Get("此作业属于 ") + record.Endpoint + UiText.Get("，请连接该地址后查询。");
                return;
            }
            SetBusy(true, UiText.Get("正在查询原作业，仅核对结果…"));
            try {
                var reply = await client.GetJobAsync(id);
                if (RemoteStationClient.Text(reply, "jobId") != id || RemoteStationClient.Text(reply, "station") != stationName)
                    throw new InvalidOperationException(UiText.Get("作业回执的标识或工位不一致。"));
                object flag;
                bool confirmed = reply.TryGetValue("deviceConfirmed", out flag) && flag is bool && (bool)flag;
                bool accepted = reply.TryGetValue("queueAccepted", out flag) && flag is bool && (bool)flag;
                string value = confirmed ? "confirmed" : RemoteStationClient.Text(reply, "queueState") == "completed" ? "queue-completed" : accepted ? "accepted" : "uncertain";
                PrintHistoryIntegration.UpdateRemote(connectedEndpoint, id, value, unifiedHistoryDirectory);
                status.Text = StateLabel(value);
                if (record != null) {
                    record.State = value;
                    try { SaveHistory(); } catch { status.Text += UiText.Get(" · 本机记录更新失败"); }
                    RenderHistory();
                }
            } catch (Exception error) { status.Text = UiText.Get("查询未完成 · ") + UiText.Get(error.Message); }
            finally { SetBusy(false, null); }
        }

        private static string StateLabel(string state)
        {
            switch (state) {
                case "accepted": return UiText.Get("Windows 队列已接收，实物出纸待核对");
                case "queue-completed": return UiText.Get("Windows 队列报告完成，实物出纸待核对");
                case "confirmed": return UiText.Get("工位已记录实物出纸确认");
                case "sending": return UiText.Get("已保留原作业 ID，请查询结果");
                default: return UiText.Get("结果待核对，请查询原作业并核对现场");
            }
        }
        private void LoadHistory()
        {
            try {
                if (!File.Exists(historyPath) || new FileInfo(historyPath).Length > 1024 * 1024) return;
                var json = new JavaScriptSerializer { MaxJsonLength = 1024 * 1024 };
                var records = json.Deserialize<List<RemoteJobRecord>>(File.ReadAllText(historyPath, Encoding.UTF8));
                if (records == null) return;
                foreach (var record in records.Take(30)) {
                    Uri address;
                    if (record == null || string.IsNullOrWhiteSpace(record.JobId) || record.JobId.Length > 192 ||
                        !Uri.TryCreate(record.Endpoint, UriKind.Absolute, out address) || address.UserInfo.Length != 0 ||
                        address.Query.Length != 0 || address.AbsolutePath != "/" || (address.Scheme != "http" && address.Scheme != "https")) continue;
                    recent.Add(record);
                }
            } catch { }
        }
        private void SaveHistory()
        {
            string json = new JavaScriptSerializer().Serialize(recent.Take(30).ToArray());
            TemplateExporter.WriteAtomic(historyPath, temporary => File.WriteAllText(temporary, json, new UTF8Encoding(false)));
        }
        private void RenderHistory()
        {
            string selectedId = jobIdInput.Text;
            bool previousLoading = loading;
            loading = true;
            try {
                historySelect.Items.Clear();
                foreach (var record in recent) historySelect.Items.Add(record);
                var current = recent.FirstOrDefault(r => r.JobId == selectedId);
                if (current != null) historySelect.SelectedItem = current;
            } finally { loading = previousLoading; }
        }
        protected override void Dispose(bool disposing)
        {
            if (disposing) {
                OnboardingGuide.Stop(this);
                previewImage.Image?.Dispose();
                previewImage.Image = null;
                keyInput.Clear();
                client = null;
                pendingPreview = null;
            }
            base.Dispose(disposing);
        }
    }
}
