using System;
using System.Collections.Generic;
using System.Drawing;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace bearlp
{
    /// <summary>User-managed companion preferences. Opening or saving never contacts an API.</summary>
    internal sealed class AiCompanionSettingsDialog : Form
    {
        private readonly CompanionOptions original;
        private readonly TabControl tabs = new TabControl { Name = "aiSettingsTabs", Dock = DockStyle.Fill };
        private readonly CheckBox enabled = Check("aiCompanionEnabled", UiText.Get("显示可拖动的小熊伙伴"));
        private readonly CheckBox chatter = Check("aiChatterEnabled", UiText.Get("操作时让小熊偶尔说话，也保留定时熊语"));
        private readonly CheckBox suggestions = Check("aiSuggestionsEnabled", UiText.Get("编辑版式后，适时显示本地设计建议"));
        private readonly NumericUpDown interval = new NumericUpDown { Name = "aiChatterMinutes", Minimum = 1, Maximum = 120, Width = 84 };
        private readonly CheckBox online = Check("aiOnlineEnabled", UiText.Get("启用在线 AI（主动发送问题时才联网）"));
        private readonly CheckBox share = Check("aiShareLayout", UiText.Get("提问时附带当前版式结构"));
        private readonly TextBox endpoint = new TextBox { Name = "aiEndpoint", Dock = DockStyle.Fill, MaxLength = 2048 };
        private readonly TextBox model = new TextBox { Name = "aiModel", Dock = DockStyle.Fill, MaxLength = 128 };
        private readonly TextBox apiKey = new TextBox { Name = "aiApiKey", Dock = DockStyle.Fill, MaxLength = 4096, UseSystemPasswordChar = true };
        private readonly Label keyState = Hint("aiKeyState", "");
        private readonly Label mode = Hint("aiSettingsMode", "");
        private readonly Label status = Hint("aiSettingsStatus", "");
        private readonly Button test = new ThemeButton(UiText.Get("测试连接")) { Name = "aiTestConnection", AutoSize = true, Margin = new Padding(0, 6, 0, 0) };
        private readonly Button save = new ThemeButton(UiText.Get("保存设置"), ThemeButtonKind.Primary) { Name = "aiSaveSettings", AutoSize = true, Margin = new Padding(8, 0, 0, 0) };
        private CancellationTokenSource testing;
        private bool changedEndpoint, clearSavedKey, resetPosition;

        internal static Button CreateEntry(bool sidebar)
        {
            var button = new ThemeButton(UiText.Get("AI 伙伴"), sidebar ? ThemeButtonKind.Sidebar : ThemeButtonKind.Ghost)
            {
                Name = "openAiCompanionSettings", AccessibleName = UiText.Get("AI 伙伴与 AI API 接口设置"),
                AccessibleDescription = UiText.Get("设置小熊伙伴、熊语和可选的在线 AI，不会自动联网。"),
                Height = 34, Width = 136, Margin = Padding.Empty, Font = Theme.Regular(9)
            };
            button.Click += delegate { ShowFor(button.FindForm()); };
            return button;
        }

        internal static void ShowFor(IWin32Window owner)
        {
            var form = owner as Form;
            using (OnboardingGuide.Pause(form))
            using (var dialog = new AiCompanionSettingsDialog()) dialog.ShowDialog(owner);
        }

        internal AiCompanionSettingsDialog()
        {
            original = CompanionSettings.Load();
            Name = "aiCompanionSettingsDialog";
            Text = UiText.Get("bearlp · AI 伙伴");
            Font = Theme.Regular(9);
            BackColor = Theme.Background;
            ClientSize = new Size(700, 590);
            MinimumSize = new Size(620, 500);
            StartPosition = FormStartPosition.CenterParent;
            ShowInTaskbar = false;
            MinimizeBox = false;
            Icon = Theme.AppIcon();

            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4, Padding = new Padding(16) };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 46));
            var heading = new Label { Name = "aiSettingsHeading", Text = UiText.Get("让小熊陪你做标签"), AutoSize = true,
                Font = Theme.Bold(14), ForeColor = Theme.Text, Margin = new Padding(0, 0, 0, 12) };
            layout.Controls.Add(heading, 0, 0);
            tabs.TabPages.Add(BuildCompanionPage());
            tabs.TabPages.Add(BuildApiPage());
            layout.Controls.Add(tabs, 0, 1);
            status.Margin = new Padding(0, 8, 0, 4);
            layout.Controls.Add(status, 0, 2);
            var footer = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft,
                WrapContents = false, Padding = new Padding(0, 7, 0, 0), Margin = Padding.Empty };
            var cancel = new ThemeButton(UiText.Get("取消")) { Name = "aiCancelSettings", AutoSize = true, DialogResult = DialogResult.Cancel, Margin = Padding.Empty };
            footer.Controls.Add(cancel);
            footer.Controls.Add(save);
            layout.Controls.Add(footer, 0, 3);
            Controls.Add(layout);
            CancelButton = cancel;

            enabled.Checked = original.Enabled;
            chatter.Checked = original.ChatterEnabled;
            suggestions.Checked = original.SuggestionsEnabled;
            interval.Value = Math.Max(1, Math.Min(120, original.ChatterMinutes));
            online.Checked = original.OnlineEnabled;
            endpoint.Text = original.Endpoint ?? "";
            model.Text = original.Model ?? "";
            share.Checked = original.ShareLayout;
            UpdateKeyState();
            UpdateMode();
            status.Text = CompanionSettings.LastWarning ?? UiText.Get("设置仅保存在当前 Windows 用户下；取消不会保存。");

            enabled.CheckedChanged += delegate { UpdateMode(); };
            chatter.CheckedChanged += delegate { UpdateMode(); };
            online.CheckedChanged += delegate { UpdateMode(); };
            endpoint.TextChanged += delegate {
                // A saved credential must never be silently sent to a newly entered service.
                changedEndpoint = true;
                clearSavedKey = true;
                apiKey.Clear();
                UpdateKeyState();
                UpdateMode();
            };
            apiKey.TextChanged += delegate { UpdateKeyState(); UpdateMode(); };
            model.TextChanged += delegate { UpdateMode(); };
            save.Click += delegate { SaveSettings(); };
            test.Click += async delegate { await TestConnection(); };
            FormClosing += delegate { testing?.Cancel(); };
            Resize += delegate { FitText(layout); };
            Theme.Apply(this);
            UiDpi.Configure(this);
            FitText(layout);
        }

        private TabPage BuildCompanionPage()
        {
            TableLayoutPanel content;
            var page = Page("aiCompanionPage", UiText.Get("AI 伙伴"), out content);
            var welcome = new TableLayoutPanel { AutoSize = true, Dock = DockStyle.Top, ColumnCount = 2, Margin = new Padding(0, 0, 0, 12) };
            welcome.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 80));
            welcome.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            welcome.Controls.Add(new PictureBox { Name = "aiSettingsLogo", Image = BrandAssets.LogoImage, SizeMode = PictureBoxSizeMode.Zoom,
                Size = new Size(64, 64), Margin = new Padding(0, 0, 12, 0), AccessibleName = UiText.Get("bearlp 小熊") }, 0, 0);
            welcome.Controls.Add(Hint("aiCompanionDescription", UiText.Get("按住小熊，用鼠标拖到顺手的位置；轻点一下，打开小对话框。\n没有 AI 接口时，也能进行简单问答和查看本地提示。")), 1, 0);
            Add(content, welcome);
            Add(content, enabled);
            Add(content, suggestions);
            Add(content, Hint("aiSuggestionDescription", UiText.Get("建议只帮助你检查版式，不会自动修改模板或执行打印。")));
            Add(content, chatter);
            var timing = new FlowLayoutPanel { Name = "aiChatterIntervalRow", AutoSize = true, Dock = DockStyle.Top, WrapContents = true, Margin = new Padding(0, 0, 0, 8) };
            timing.Controls.Add(new Label { Text = UiText.Get("每隔"), AutoSize = true, Margin = new Padding(0, 5, 6, 0) });
            timing.Controls.Add(interval);
            timing.Controls.Add(new Label { Text = UiText.Get("分钟说一句熊语"), AutoSize = true, Margin = new Padding(6, 5, 0, 0) });
            Add(content, timing);
            Add(content, Hint("aiChatterDescription", UiText.Get("点击、调整或输入后停顿片刻，小熊会偶尔回应；回应至少间隔20秒。文字从小熊旁冒出，约6秒自动消失，不打开聊天、不抢焦点、不留历史。上方分钟数控制额外的定时熊语。切换软件、最小化或查看指引时会安静等待。")));
            var reset = new ThemeButton(UiText.Get("重置小熊位置")) { Name = "aiResetPosition", AutoSize = true, Margin = new Padding(0, 6, 0, 6) };
            reset.Click += delegate { resetPosition = true; status.Text = UiText.Get("保存后，小熊会回到默认位置。"); };
            Add(content, reset);
            Add(content, Hint("aiLocalPrivacy", UiText.Get("对话仅保留在本次运行的内存中；随机熊语始终在本地生成，不调用 AI 接口。")));
            return page;
        }

        private TabPage BuildApiPage()
        {
            TableLayoutPanel content;
            var page = Page("aiApiPage", UiText.Get("AI API 接口设置"), out content);
            Add(content, online);
            Add(content, mode);
            Add(content, Hint("aiApiProtocol", UiText.Get("支持兼容 OpenAI Chat Completions 的服务。请填写服务商提供的地址、模型名称和自己的 API 密钥；默认不开启在线 AI。")));
            Add(content, Hint("aiDocumentReference", UiText.Get("在线提问会先在本地查找内置操作手册和接口文档，把相关章节节选随问题发给所填服务，帮助 AI 按本软件的真实用法回答。聊天中会列出本次提供的章节；不会自动读取业务文件。")));
            Add(content, FieldLabel(UiText.Get("API 地址"), "aiEndpointLabel"));
            Add(content, endpoint);
            Add(content, Hint("aiEndpointHint", UiText.Get("可填完整 /v1/chat/completions 地址或 API 基础地址。在线服务使用 HTTPS；本机模型允许回环 HTTP。更换地址后需重新填写密钥。")));
            Add(content, FieldLabel(UiText.Get("模型名称"), "aiModelLabel"));
            Add(content, model);
            Add(content, FieldLabel(UiText.Get("API 密钥"), "aiKeyLabel"));
            Add(content, apiKey);
            Add(content, keyState);
            var clear = new ThemeButton(UiText.Get("清除已保存密钥")) { Name = "aiClearApiKey", AutoSize = true, Margin = new Padding(0, 4, 0, 8) };
            clear.Click += delegate { clearSavedKey = true; apiKey.Clear(); UpdateKeyState(); UpdateMode(); };
            Add(content, clear);
            Add(content, share);
            Add(content, Hint("aiShareDescription", UiText.Get("可选发送纸张尺寸、对象类型、位置和字号；不包含模板文字、业务字段值、图片、密钥或文件路径。无论是否勾选，你主动输入的问题都会发往所填服务。")));
            Add(content, test);
            Add(content, Hint("aiTestDescription", UiText.Get("测试连接只发送一条固定测试问题，不发送当前模板，也不会保存配置。可能按服务商规则产生调用费用。")));
            Add(content, Hint("aiKeyProtection", UiText.Get("密钥使用当前 Windows 用户的系统加密保护，不随模板或安装包分享。")));
            return page;
        }

        private CompanionOptions Draft()
        {
            var result = original.Clone();
            result.Enabled = enabled.Checked;
            result.ChatterEnabled = chatter.Checked;
            result.SuggestionsEnabled = suggestions.Checked;
            result.ChatterMinutes = (int)interval.Value;
            result.OnlineEnabled = online.Checked;
            result.Endpoint = endpoint.Text.Trim();
            result.Model = model.Text.Trim();
            result.ShareLayout = share.Checked;
            result.ApiKey = !string.IsNullOrWhiteSpace(apiKey.Text) ? apiKey.Text.Trim()
                : (clearSavedKey || changedEndpoint ? "" : original.ApiKey);
            if (resetPosition) { result.PositionX = .86; result.PositionY = .72; }
            return result;
        }

        private void SaveSettings()
        {
            if (testing != null) return;
            try
            {
                var options = Draft();
                CompanionSettings.Validate(options);
                CompanionSettings.Save(options);
                DialogResult = DialogResult.OK;
                Close();
            }
            catch (ArgumentException)
            {
                SetStatus(UiText.Get("设置尚未保存。启用在线 AI 时，请填写有效的 HTTPS（或本机回环 HTTP）地址、模型名称和密钥。"), true);
            }
            catch (Exception)
            {
                SetStatus(UiText.Get("设置尚未保存。请检查填写内容和用户设置目录是否可写，再重试。"), true);
            }
        }

        private async Task TestConnection()
        {
            if (testing != null) { testing.Cancel(); return; }
            if (!online.Checked) { SetStatus(UiText.Get("请先勾选“启用在线 AI”，再主动测试连接。"), true); return; }
            var options = Draft();
            try { CompanionSettings.Validate(options); }
            catch (Exception) { SetStatus(UiText.Get("请先填写有效的 API 地址、模型名称和密钥，再测试连接。"), true); return; }
            var cancellation = new CancellationTokenSource();
            testing = cancellation;
            SetTesting(true);
            SetStatus(UiText.Get("正在测试连接；只发送固定测试问题，不发送模板。"), false);
            try
            {
                await AiCompanionClient.TestAsync(options, cancellation.Token);
                if (!IsDisposed && !Disposing && !cancellation.IsCancellationRequested)
                    SetStatus(UiText.Get("连接成功：接口已返回有效文字回复。需要保存设置后才会应用。"), false);
            }
            catch (OperationCanceledException)
            {
                if (!IsDisposed && !Disposing) SetStatus(UiText.Get("已取消连接测试，未保存设置。"), false);
            }
            catch (Exception)
            {
                if (!IsDisposed && !Disposing) SetStatus(UiText.Get("连接测试未成功，请核对地址、模型、密钥和网络。配置尚未保存。"), true);
            }
            finally
            {
                if (ReferenceEquals(testing, cancellation)) testing = null;
                cancellation.Dispose();
                if (!IsDisposed && !Disposing) SetTesting(false);
            }
        }

        private void SetTesting(bool value)
        {
            endpoint.Enabled = model.Enabled = apiKey.Enabled = online.Enabled = share.Enabled = !value;
            save.Enabled = !value;
            test.Text = value ? UiText.Get("取消测试") : UiText.Get("测试连接");
            test.Enabled = value || online.Checked;
        }

        private void UpdateKeyState()
        {
            if (!string.IsNullOrWhiteSpace(apiKey.Text)) keyState.Text = UiText.Get("已填写新密钥；保存后替换。");
            else if (changedEndpoint) keyState.Text = UiText.Get("API 地址已修改，请为此地址重新填写密钥。");
            else if (clearSavedKey) keyState.Text = UiText.Get("保存后将清除原密钥；取消则保留。");
            else keyState.Text = string.IsNullOrEmpty(original.ApiKey) ? UiText.Get("尚未配置密钥。") : UiText.Get("已保存密钥。留空保留原密钥，或点击下方按钮清除。");
        }

        private void UpdateMode()
        {
            interval.Enabled = enabled.Checked && chatter.Checked;
            bool hasKey = !string.IsNullOrWhiteSpace(apiKey.Text) || (!clearSavedKey && !changedEndpoint && !string.IsNullOrWhiteSpace(original.ApiKey));
            mode.Text = !online.Checked ? UiText.Get("当前选择：本地简单问答，不联网。")
                : (!hasKey || string.IsNullOrWhiteSpace(model.Text) || string.IsNullOrWhiteSpace(endpoint.Text))
                ? UiText.Get("在线配置尚未完整；填写并保存后才可使用在线 AI。")
                : UiText.Get("保存后，主动提问会使用你配置的 AI 服务。");
            if (testing == null) test.Enabled = online.Checked;
        }

        private void SetStatus(string text, bool error)
        {
            status.Text = text;
            status.ForeColor = error ? Theme.Warning : Theme.TextSecondary;
        }

        private void FitText(Control root)
        {
            int width = Math.Max(UiDpi.Scale(this, 200), tabs.ClientSize.Width - UiDpi.Scale(this, 66));
            foreach (var label in DescendantLabels(root))
                label.MaximumSize = new Size(label.Name == "aiCompanionDescription" ? Math.Max(140, width - UiDpi.Scale(this, 80)) : width, 0);
            foreach (var check in new[] { enabled, chatter, suggestions, online, share })
                check.MaximumSize = new Size(width, 0);
        }

        private static IEnumerable<Label> DescendantLabels(Control root)
        {
            foreach (Control child in root.Controls)
            {
                var label = child as Label;
                if (label != null && label.AutoSize) yield return label;
                foreach (var nested in DescendantLabels(child)) yield return nested;
            }
        }

        private static CheckBox Check(string name, string text)
        {
            return new CheckBox { Name = name, Text = text, AutoSize = true, Margin = new Padding(0, 6, 0, 8) };
        }

        private static Label Hint(string name, string text)
        {
            return new Label { Name = name, Text = text, AutoSize = true, ForeColor = Theme.TextSecondary,
                Margin = new Padding(0, 2, 0, 10), UseMnemonic = false };
        }

        private static Label FieldLabel(string text, string name)
        {
            return new Label { Name = name, Text = text, AutoSize = true, ForeColor = Theme.Text,
                Font = Theme.Bold(9), Margin = new Padding(0, 6, 0, 5) };
        }

        private static TabPage Page(string name, string title, out TableLayoutPanel content)
        {
            var page = new TabPage(title) { Name = name, BackColor = Theme.Surface };
            var scroll = new Panel { Dock = DockStyle.Fill, AutoScroll = true, Padding = new Padding(14) };
            content = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 1, Margin = Padding.Empty, Padding = Padding.Empty };
            content.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            scroll.Controls.Add(content);
            page.Controls.Add(scroll);
            return page;
        }

        private static void Add(TableLayoutPanel content, Control control)
        {
            int row = content.RowCount++;
            content.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            control.Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top;
            content.Controls.Add(control, 0, row);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) testing?.Cancel();
            base.Dispose(disposing);
        }
    }
}
