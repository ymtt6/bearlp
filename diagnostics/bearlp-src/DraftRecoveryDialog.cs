using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace bearlp
{
    internal sealed class DraftRecoveryDialog : Form
    {
        private readonly ListBox list = new ListBox { Dock = DockStyle.Fill, IntegralHeight = false };
        private readonly Label detail = new Label { Dock = DockStyle.Fill, AutoEllipsis = true };
        private readonly List<DraftSnapshot> drafts;
        internal DraftSnapshot Selected { get; private set; }
        internal bool Discard { get; private set; }
        internal DraftRecoveryDialog(List<DraftSnapshot> items)
        {
            drafts = items; Text = UiText.Get("恢复未完成的编辑"); StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(670, 410); MinimumSize = new Size(600, 360); Font = Theme.Regular(9F); Icon = Theme.AppIcon();
            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(16), RowCount = 4, ColumnCount = 1 };
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 50)); layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 90)); layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
            layout.Controls.Add(new Label { Dock = DockStyle.Fill, Text = UiText.Get("发现上次留下的自动草稿。恢复将打开一个副本，包含模板与业务输入。\r\n恢复不会改写源文件，也不会打印。") });
            layout.Controls.Add(list); layout.Controls.Add(detail);
            foreach (var item in drafts) list.Items.Add((item.Title ?? UiText.Get("未命名模板")) + UiText.Get("　·　") + LocalTime(item.SavedUtc));
            list.SelectedIndexChanged += delegate {
                var item = list.SelectedIndex < 0 ? null : drafts[list.SelectedIndex];
                if (item == null) return;
                string currentHash = DraftRecoveryStore.SourceHash(item.SourcePath);
                bool changed = !string.IsNullOrEmpty(item.SourcePath) && (currentHash == null || currentHash != item.SourceHash);
                detail.Text = UiText.Get("来源：") + (item.SourcePath ?? UiText.Get("未保存的新模板")) + "\r\n" +
                    (changed ? UiText.Get("源文件已变更、缺失或无法读取。将恢复为独立副本，请核对。") : UiText.Get("恢复后请另存，原模板保留。")) + UiText.Get("\r\n草稿仅存本机当前用户目录。");
            };
            var buttons = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft };
            var later = new ThemeButton(UiText.Get("稍后")) { DialogResult = DialogResult.Cancel, Width = 90 };
            var recover = new ThemeButton(UiText.Get("恢复副本")) { Width = 110 };
            var discard = new ThemeButton(UiText.Get("丢弃选中草稿")) { Width = 130 };
            recover.Click += delegate { Choose(false); }; discard.Click += delegate { Choose(true); };
            buttons.Controls.Add(later); buttons.Controls.Add(recover); buttons.Controls.Add(discard); layout.Controls.Add(buttons);
            Controls.Add(layout); CancelButton = later; Theme.Apply(this);
            if (items.Count > 0) list.SelectedIndex = 0;
        }
        private void Choose(bool discard)
        {
            if (list.SelectedIndex < 0) return;
            Selected = drafts[list.SelectedIndex]; Discard = discard; DialogResult = DialogResult.OK; Close();
        }
        private static string LocalTime(string value)
        { DateTime time; return DateTime.TryParse(value, out time) ? time.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss") : value; }
    }
}
