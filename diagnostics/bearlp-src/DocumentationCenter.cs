using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Text;
using System.Windows.Forms;

namespace bearlp
{
    internal sealed class DocumentationCenter : Form
    {
        private readonly ComboBox document = new ComboBox { Name = "helpDocument", DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill };
        private readonly ListBox chapters = new ListBox { Name = "helpChapters", Dock = DockStyle.Fill, IntegralHeight = false, HorizontalScrollbar = true };
        private readonly RichTextBox reader = new RichTextBox { Name = "helpReader", Dock = DockStyle.Fill, ReadOnly = true, DetectUrls = false, WordWrap = true, BorderStyle = BorderStyle.None, HideSelection = false, BackColor = Theme.Surface, ForeColor = Theme.Text, ScrollBars = RichTextBoxScrollBars.Vertical };
        private readonly TextBox query = new TextBox { Name = "helpQuery", Dock = DockStyle.Fill, MaxLength = 200 };
        private readonly Label result = new Label { Name = "helpResult", Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, ForeColor = Theme.TextSecondary, AutoEllipsis = true };
        private readonly List<int> chapterOffsets = new List<int>();
        private readonly Font headingFont = Theme.Bold(13);
        private readonly Font subheadingFont = Theme.Bold(10.5F);
        private readonly Font bodyFont = Theme.Regular(10);
        private string body = "";
        private int nextMatch;
        internal string SelectedGuideRoute { get; private set; }

        internal static Button CreateEntry(bool sidebar)
        {
            var button = new ThemeButton(UiText.Get("文档中心"), sidebar ? ThemeButtonKind.Sidebar : ThemeButtonKind.Ghost)
            {
                Name = "openDocumentation", AccessibleName = UiText.Get("文档中心：操作手册和接口文档"),
                AccessibleDescription = UiText.Get("打开内置离线文档，不会修改当前标签。"), Height = 34, Width = 136,
                Margin = Padding.Empty, Font = Theme.Regular(9)
            };
            button.Click += delegate { ShowFor(button.FindForm()); };
            return button;
        }

        internal static void ShowFor(IWin32Window owner)
        {
            string route;
            using (var dialog = new DocumentationCenter()) { dialog.ShowDialog(owner); route = dialog.SelectedGuideRoute; }
            var host = owner as Form;
            if (route != null && host != null && !host.IsDisposed)
                host.BeginInvoke((Action)(() => OnboardingGuide.Replay(host, route)));
        }

        internal DocumentationCenter()
        {
            Name = "documentationCenter";
            Text = UiText.Get("bearlp · 文档中心");
            Font = Theme.Regular(9);
            BackColor = Theme.Background;
            ClientSize = new Size(1040, 700);
            MinimumSize = new Size(780, 520);
            StartPosition = FormStartPosition.CenterParent;
            ShowInTaskbar = false;
            MinimizeBox = false;

            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 5, Padding = new Padding(16), BackColor = Theme.Background };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 50));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 38));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
            var toolbar = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 5, RowCount = 1, Margin = new Padding(0, 0, 0, 10) };
            toolbar.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 170));
            toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 68));
            toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, UiText.IsEnglish ? 112 : 90));
            toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, UiText.IsEnglish ? 110 : 100));
            document.Items.AddRange(new object[] { UiText.Get("操作手册"), UiText.Get("接口文档") });
            document.AccessibleName = UiText.Get("选择文档");
            query.AccessibleName = UiText.Get("查找文档内容");
            chapters.AccessibleName = UiText.Get("文档章节");
            reader.AccessibleName = UiText.Get("只读文档正文");
            var find = new ThemeButton(UiText.Get("查找下一个")) { Name = "helpFind", Dock = DockStyle.Fill, Margin = new Padding(6, 0, 0, 0) };
            var copy = new ThemeButton(UiText.Get("复制全文")) { Name = "helpCopy", Dock = DockStyle.Fill, Margin = new Padding(8, 0, 0, 0) };
            toolbar.Controls.Add(document, 0, 0);
            toolbar.Controls.Add(new Label { Text = UiText.Get("查找"), TextAlign = ContentAlignment.MiddleRight, Dock = DockStyle.Fill }, 1, 0);
            toolbar.Controls.Add(query, 2, 0);
            toolbar.Controls.Add(find, 3, 0);
            toolbar.Controls.Add(copy, 4, 0);
            var content = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = Padding.Empty };
            content.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            content.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 218));
            content.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            chapters.Margin = new Padding(0, 0, 12, 0);
            reader.Margin = Padding.Empty;
            content.Controls.Add(chapters, 0, 0);
            content.Controls.Add(reader, 1, 0);
            var bottom = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = Padding.Empty };
            bottom.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            bottom.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            bottom.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 90));
            bottom.Controls.Add(new Label { Text = UiText.Get("内置离线文档 · 随软件版本更新 · ") + Program.PackageVersion, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, ForeColor = Theme.TextSecondary }, 0, 0);
            var close = new ThemeButton(UiText.Get("关闭")) { Name = "helpClose", DialogResult = DialogResult.Cancel, Dock = DockStyle.Fill, Margin = new Padding(0, 6, 0, 0) };
            bottom.Controls.Add(close, 1, 0);
            layout.Controls.Add(toolbar, 0, 0);
            layout.Controls.Add(content, 0, 1);
            layout.Controls.Add(result, 0, 2);
            var guideBar = new FlowLayoutPanel { Name = "helpGuideBar", AutoSize = true, Dock = DockStyle.Fill, WrapContents = true, Margin = Padding.Empty };
            var guideRoute = new ComboBox { Name = "helpGuideRoute", DropDownStyle = ComboBoxStyle.DropDownList, Width = UiText.IsEnglish ? 345 : 210 };
            guideRoute.Items.AddRange(new object[] { UiText.Get("远程打印：向其他电脑发送"), UiText.Get("接收工位：配置这台电脑"), UiText.Get("基础操作：模板与本地打印") });
            guideRoute.SelectedIndex = 0;
            var replay = new ThemeButton(UiText.Get("重新查看指引")) { Name = "helpReplayGuide", AutoSize = true };
            replay.Click += (s, e) => {
                SelectedGuideRoute = new[] { "remote", "station", "basic" }[guideRoute.SelectedIndex];
                DialogResult = DialogResult.OK;
                Close();
            };
            guideBar.Controls.Add(guideRoute); guideBar.Controls.Add(replay);
            layout.Controls.Add(guideBar, 0, 3);
            layout.Controls.Add(bottom, 0, 4);
            Controls.Add(layout);
            CancelButton = close;
            find.Click += delegate { FindNext(); };
            copy.Click += delegate {
                try { Clipboard.SetText(body); result.Text = UiText.Get("已复制当前文档全文。"); }
                catch (System.Runtime.InteropServices.ExternalException) { result.Text = UiText.Get("剪贴板暂时不可用，请稍后重试。"); }
            };
            query.TextChanged += delegate { nextMatch = 0; result.Text = UiText.Get("输入关键词，按 Enter 查找；再次查找会从文末回到开头。"); };
            query.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; FindNext(); } };
            document.SelectedIndexChanged += delegate { LoadDocument(); };
            chapters.SelectedIndexChanged += delegate {
                if (chapters.SelectedIndex < 0) return;
                reader.Select(chapterOffsets[chapters.SelectedIndex], 0);
                reader.ScrollToCaret();
            };
            Theme.Apply(this);
            document.SelectedIndex = 0;
            Shown += delegate {
                // Keep the complete dialog inside the owner's working screen at high DPI.
                Rectangle screen = Screen.FromControl(this).WorkingArea;
                MinimumSize = new Size(Math.Min(MinimumSize.Width, screen.Width), Math.Min(MinimumSize.Height, screen.Height));
                Size = new Size(Math.Min(Width, screen.Width), Math.Min(Height, screen.Height));
                Location = new Point(Math.Max(screen.Left, Math.Min(Left, screen.Right - Width)), Math.Max(screen.Top, Math.Min(Top, screen.Bottom - Height)));
            };
        }

        private void LoadDocument()
        {
            string name = document.SelectedIndex == 1 ? "api-reference" : "user-manual";
            using (Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("bearlp.Help." + name + (UiText.IsEnglish ? ".en" : "") + ".txt"))
            {
                if (stream == null) { body = UiText.Get("文档资源缺失，请重新安装完整版本。"); }
                else using (var text = new StreamReader(stream, Encoding.UTF8, true)) body = text.ReadToEnd();
            }
            // RichEdit normalizes CRLF to LF. Use the same text for offsets and searching.
            body = body.Replace("\r\n", "\n").Replace('\r', '\n');
            reader.Text = body;
            reader.SelectAll();
            reader.SelectionFont = bodyFont;
            reader.SelectionColor = Theme.Text;
            chapterOffsets.Clear();
            chapters.Items.Clear();
            int offset = 0;
            foreach (string line in body.Split('\n'))
            {
                if (offset == 0 || line.StartsWith("## ", StringComparison.Ordinal) || line.StartsWith("### ", StringComparison.Ordinal))
                {
                    reader.Select(offset, line.Length);
                    reader.SelectionFont = line.StartsWith("### ", StringComparison.Ordinal) ? subheadingFont : headingFont;
                    reader.SelectionColor = Theme.Primary;
                    if (line.StartsWith("## ", StringComparison.Ordinal)) { chapters.Items.Add(line.Substring(3)); chapterOffsets.Add(offset); }
                }
                offset += line.Length + 1;
            }
            reader.Select(0, 0);
            reader.ScrollToCaret();
            query.Clear();
            nextMatch = 0;
            result.Text = UiText.Get("选择左侧章节，或输入关键词查找。正文可选择复制（Ctrl+C）。");
            Text = UiText.Get("bearlp · 文档中心 · ") + document.SelectedItem;
        }

        private void FindNext()
        {
            string value = query.Text.Trim();
            if (value.Length == 0) { result.Text = UiText.Get("请先输入查找关键词。"); query.Focus(); return; }
            int index = body.IndexOf(value, nextMatch, StringComparison.OrdinalIgnoreCase);
            bool wrapped = index < 0 && nextMatch > 0;
            if (wrapped) index = body.IndexOf(value, StringComparison.OrdinalIgnoreCase);
            if (index < 0) { result.Text = UiText.Get("未找到：") + value; nextMatch = 0; return; }
            reader.Select(index, value.Length);
            reader.ScrollToCaret();
            nextMatch = index + value.Length;
            result.Text = (wrapped ? UiText.Get("已回到开头，找到：") : UiText.Get("已找到：")) + value;
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (disposing) { headingFont.Dispose(); subheadingFont.Dispose(); bodyFont.Dispose(); }
        }
    }
}
