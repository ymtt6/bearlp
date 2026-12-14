using System;
using System.Drawing;
using System.Windows.Forms;

namespace bearlp
{
    internal sealed class AiCompanionChatDialog : Form
    {
        private readonly AiCompanionController companion;
        private readonly RichTextBox transcript = new RichTextBox { Name = "companionTranscript", Dock = DockStyle.Fill,
            ReadOnly = true, DetectUrls = false, BorderStyle = BorderStyle.None, BackColor = Theme.Surface, ScrollBars = RichTextBoxScrollBars.Vertical };
        private readonly TextBox input = new TextBox { Name = "companionInput", Dock = DockStyle.Fill, Multiline = true, MaxLength = 2000, ScrollBars = ScrollBars.Vertical };
        private readonly Label mode = new Label { Name = "companionMode", AutoSize = true, ForeColor = Theme.TextSecondary, Margin = new Padding(0, 5, 0, 8) };
        private readonly Button send = new ThemeButton(UiText.Get("发送"), ThemeButtonKind.Primary) { Name = "companionSend", AutoSize = true };
        private readonly Button cancel = new ThemeButton(UiText.Get("取消请求"), ThemeButtonKind.Ghost) { Name = "companionCancel", AutoSize = true, Visible = false };
        private readonly Label status = new Label { Name = "companionChatStatus", AutoSize = true, Dock = DockStyle.Fill, ForeColor = Theme.TextSecondary };
        internal AiCompanionChatDialog(AiCompanionController companion)
        {
            this.companion = companion;
            Name = "aiCompanionChat"; Text = UiText.Get("小熊伙伴 · bearlp"); Icon = Theme.AppIcon();
            Font = Theme.Regular(9); BackColor = Theme.Background; ClientSize = new Size(370, 450);
            MinimumSize = new Size(340, 390); ShowInTaskbar = false; MinimizeBox = false; MaximizeBox = false;
            StartPosition = FormStartPosition.Manual;
            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(12), RowCount = 6, ColumnCount = 1 };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 64));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.Controls.Add(mode, 0, 0); layout.Controls.Add(transcript, 0, 1);
            var questionHint = new Label { Name = "companionQuestionHint", Text = UiText.Get("问问小熊（Enter 发送，Shift+Enter 换行）"), AutoSize = true, Margin = new Padding(0, 8, 0, 5) };
            layout.Controls.Add(questionHint, 0, 2);
            layout.Controls.Add(input, 0, 3);
            var actions = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, WrapContents = true, Margin = new Padding(0, 6, 0, 4) };
            var settings = new ThemeButton(UiText.Get("伙伴设置"), ThemeButtonKind.Ghost) { Name = "companionSettings", AutoSize = true };
            var clear = new ThemeButton(UiText.Get("清空对话"), ThemeButtonKind.Ghost) { Name = "companionClear", AutoSize = true };
            actions.Controls.AddRange(new Control[] { send, cancel, settings, clear });
            layout.Controls.Add(actions, 0, 4); layout.Controls.Add(status, 0, 5); Controls.Add(layout);
            send.Click += async (s, e) => await Send();
            cancel.Click += (s, e) => { companion.CancelRequest(); status.Text = UiText.Get("已取消请求，可继续提问。"); };
            settings.Click += (s, e) => companion.OpenSettings();
            clear.Click += (s, e) => companion.ClearHistory();
            input.KeyDown += async (s, e) => {
                if (e.KeyCode == Keys.Enter && !e.Shift) { e.SuppressKeyPress = true; e.Handled = true; await Send(); }
            };
            FormClosing += (s, e) => companion.CancelRequest();
            Resize += (s, e) => { questionHint.MaximumSize = new Size(Math.Max(160, ClientSize.Width - UiDpi.Scale(this, 24)), 0); UpdateMode(); };
            questionHint.MaximumSize = new Size(Math.Max(160, ClientSize.Width - 24), 0);
            Theme.Apply(this); UiDpi.Configure(this); UpdateMode(); RefreshHistory();
        }
        private async System.Threading.Tasks.Task Send()
        {
            if (companion.IsBusy || string.IsNullOrWhiteSpace(input.Text)) return;
            string question = input.Text; input.Clear();
            await companion.SubmitQuestionAsync(question);
        }
        internal void UpdateMode()
        {
            var options = CompanionSettings.Load();
            mode.Text = options.OnlineEnabled ? UiText.Get("在线 AI · 优先参考内置手册和接口文档") : UiText.Get("本地伙伴 · 简单问答，无需接口");
            mode.MaximumSize = new Size(Math.Max(180, ClientSize.Width - 28), 0);
        }
        internal void RefreshHistory()
        {
            if (IsDisposed) return;
            transcript.Clear();
            if (companion.History.Count == 0) transcript.AppendText(UiText.Get("小熊：我在这里陪你做标签。可以问“检查排版”，也可以聊聊蜂蜜。\n\n对话仅保留在本次运行中；定时熊语不进入这里。\n"));
            foreach (var message in companion.History) {
                transcript.SelectionStart = transcript.TextLength;
                transcript.SelectionColor = message.Role == "user" ? Theme.Primary : Theme.Text;
                transcript.AppendText((message.Role == "user" ? UiText.Get("你：") : UiText.Get("小熊：")) + message.Content + "\n\n");
            }
            transcript.SelectionStart = transcript.TextLength; transcript.ScrollToCaret();
            status.Text = UiText.Get("在线回答先查内置文档；修改和打印由你操作。");
        }
        internal void SetBusy(bool busy)
        {
            if (IsDisposed) return;
            send.Enabled = !busy; input.Enabled = !busy; cancel.Visible = busy;
            status.Text = busy ? UiText.Get("小熊正在查阅文档并思考… 可取消请求。") : UiText.Get("在线回答先查内置文档；修改和打印由你操作。");
        }
    }
}
