using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Windows.Forms;

namespace bearlp
{
    internal sealed class WorkspaceWelcomePage : UserControl
    {
        private readonly ToolTip pathTip = new ToolTip();
        private readonly Panel header = new Panel { BackColor = Theme.Surface, Dock = DockStyle.Top };
        private readonly Label copyright = TextLabel(ProductOwnership.CopyrightLine, 8.5F, false, true);
        private readonly Panel body = new Panel { Dock = DockStyle.Fill, AutoScroll = true, BackColor = Theme.Background };
        private readonly Panel content = new Panel { BackColor = Theme.Background };
        private readonly Label brand = TextLabel("bearlp", 15, true);
        private readonly PictureBox brandMark = new PictureBox { SizeMode = PictureBoxSizeMode.Zoom };
        private readonly FlowLayoutPanel headerActions = new FlowLayoutPanel { WrapContents = false, AutoSize = false, FlowDirection = FlowDirection.RightToLeft, BackColor = Theme.Surface };
        private readonly PictureBox heroLogo = new PictureBox { Name = "welcomeBrandLogo", SizeMode = PictureBoxSizeMode.Zoom };
        private readonly Label heroTitle = TextLabel(UiText.Get("从一个模板目录开始"), 26, true);
        private readonly Label heroSubtitle = TextLabel(UiText.Get("设计标签、管理模板，然后直接打印。"), 10, false, true);
        private readonly Label startTitle = TextLabel(UiText.Get("开始"), 12, true);
        private readonly Label startHint = TextLabel(UiText.Get("选择存放标签模板的文件夹"), 9, false, true);
        private readonly Label recentTitle = TextLabel(UiText.Get("最近目录"), 12, true);
        private readonly Label recentHint = TextLabel(UiText.Get("双击目录继续使用"), 8.5F, false, true);
        private readonly ListBox recent = new RecentDirectoryList { Name = "recentWorkspaceList" };
        private readonly EmptyHint recentEmpty = new EmptyHint(UiText.Get("还没有最近目录"), UiText.Get("打开过的模板目录会显示在这里。"), false);
        private readonly Label footerHint = TextLabel(UiText.Get("模板保留在你选择的目录中。"), 8.5F, false, true);
        private readonly Label directoryTitle = TextLabel(UiText.Get("模板目录"), 22, true);
        private readonly Label directory = TextLabel("", 9, false, true);
        private readonly FolderMark directoryMark = new FolderMark();
        private readonly Panel templatesHost = new Panel { Name = "workspaceTemplatesHost", BackColor = Theme.Background };
        private readonly EmptyHint emptyState = new EmptyHint(UiText.Get("这个目录还没有模板"), UiText.Get("点击上方“新建模板”或“导入模板”开始使用。"), true) { Name = "workspaceEmptyState" };
        private readonly ThemeButton openButton;
        private readonly ThemeButton openRecentButton;
        private readonly WelcomeAction newAction, importAction, builtinAction;
        private readonly Action<string> openRecent, openTemplate, afterDelete;
        private TemplateListPanel templates;
        private string activeRoot;
        internal Action<string, string> TemplateRenamed { get; set; }
        internal Action DraftRecoveryRequested { get; set; }
        internal Action MaintenanceRequested { get; set; }
        internal Action PrinterCenterRequested { get; set; }
        private int recentHover = -1;
        private bool arranging;

        internal WorkspaceWelcomePage(Action openDirectory, Action openBuiltin, Action createTemplate,
            Action importTemplate, Action settings, Action remote, Action menu,
            Action<string> openRecent, Action<string> openTemplate, Action<string> afterDelete)
        {
            this.openRecent = openRecent;
            this.openTemplate = openTemplate;
            this.afterDelete = afterDelete;
            Name = "welcomePage";
            Dock = DockStyle.Fill;
            Font = Theme.Regular(9F);
            BackColor = Theme.Background;
            directory.Name = "workspaceDirectory";
            directory.AutoEllipsis = true;
            directoryTitle.AutoEllipsis = true;
            brandMark.Image = BrandAssets.LogoImage;
            heroLogo.Image = BrandAssets.LogoImage;
            header.Controls.Add(brandMark);
            header.Controls.Add(brand);
            header.Controls.Add(headerActions);
            AddHeaderAction(UiText.Get("远程打印"), "workspaceRemote", remote, 88);
            AddHeaderAction(UiText.Get("打印历史"), "workspaceHistory", () => PrintHistoryDialog.ShowFor(this), 88);
            AddHeaderAction(UiText.Get("恢复草稿"), "workspaceDrafts", () => DraftRecoveryRequested?.Invoke(), 88);
            AddHeaderAction(UiText.Get("维护"), "workspaceMaintenance", () => MaintenanceRequested?.Invoke(), 64);
            AddHeaderAction(UiText.Get("打印机中心"), "workspacePrinters", () => PrinterCenterRequested?.Invoke(), 88);
            AddHeaderAction(UiText.Get("设置"), "workspaceSettings", settings, 56);
            AddHeaderAction(UiText.Get("模板目录…"), "workspaceMenu", menu, 90);
            AddHeaderAction(UiText.Get("版本"), "showVersion", () => MessageBox.Show(this, Program.BuildDescription, "bearlp"), 56);
            header.Paint += (sender, args) => {
                using (var pen = new Pen(Theme.Border)) args.Graphics.DrawLine(pen, 0, header.Height - 1, header.Width, header.Height - 1);
            };
            openButton = new ThemeButton(UiText.Get("打开模板目录…"), ThemeButtonKind.Primary) {
                Name = "openWorkspace", Font = Theme.Bold(10.5F)
            };
            openButton.Click += delegate { openDirectory(); };
            newAction = new WelcomeAction(UiText.Get("新建模板"), UiText.Get("选择尺寸，创建新的标签版式"), WelcomeIcon.New) { Name = "newWorkspaceTemplate" };
            importAction = new WelcomeAction(UiText.Get("导入模板"), UiText.Get("从 XML 或 BarTender 模板导入"), WelcomeIcon.Import) { Name = "importWorkspaceTemplate" };
            builtinAction = new WelcomeAction(UiText.Get("打开内置示例目录"), UiText.Get("从示例了解 bearlp"), WelcomeIcon.Folder) { Name = "openBuiltinWorkspace" };
            newAction.Click += delegate { createTemplate(); };
            importAction.Click += delegate { importTemplate(); };
            builtinAction.Click += delegate { openBuiltin(); };
            openRecentButton = new ThemeButton(UiText.Get("打开所选"), ThemeButtonKind.Ghost) { Name = "openRecentWorkspace", Font = Theme.Regular(8.5F), BackColor = Theme.Background };
            openRecentButton.Click += delegate { OpenRecent(); };
            recent.SelectedIndexChanged += delegate { openRecentButton.Enabled = recent.SelectedIndex >= 0; };
            recent.DoubleClick += delegate { OpenRecent(); };
            recent.KeyDown += (sender, args) => { if (args.KeyCode == Keys.Enter) { args.SuppressKeyPress = true; OpenRecent(); } };
            recent.MouseMove += (sender, args) => {
                int index = recent.IndexFromPoint(args.Location);
                if (index == recentHover) return;
                recentHover = index;
                pathTip.SetToolTip(recent, index < 0 ? null : recent.Items[index] as string);
            };
            recent.MouseLeave += delegate { recentHover = -1; pathTip.SetToolTip(recent, null); };
            content.Controls.AddRange(new Control[] { heroLogo, heroTitle, heroSubtitle, startTitle, startHint,
                openButton, newAction, importAction, builtinAction, recentTitle, recentHint, openRecentButton,
                recent, recentEmpty, footerHint, directoryMark, directoryTitle, directory, templatesHost });
            body.Controls.Add(content);
            Controls.Add(body);
            Controls.Add(header);
            copyright.Name = "productCopyright";
            copyright.Dock = DockStyle.Fill;
            copyright.TextAlign = ContentAlignment.MiddleCenter;
            copyright.BackColor = Theme.Background;
            var documentationFooter = new Panel { Name = "workspaceFooter", Dock = DockStyle.Bottom, Height = 44, BackColor = Theme.Background, Padding = new Padding(16, 4, 16, 4) };
            var documentation = DocumentationCenter.CreateEntry(false);
            documentation.Dock = DockStyle.Left;
            documentationFooter.Controls.Add(copyright);
            documentationFooter.Controls.Add(documentation);
            var companion = AiCompanionSettingsDialog.CreateEntry(false);
            companion.Dock = DockStyle.Left;
            documentationFooter.Controls.Add(companion);
            var language = UiLanguageMenu.CreateEntry(false);
            language.Dock = DockStyle.Left;
            documentationFooter.Controls.Add(language);
            Controls.Add(documentationFooter);
            documentationFooter.SendToBack();
            body.SizeChanged += delegate { ArrangePage(); };
            SizeChanged += delegate { ArrangePage(); };
            Theme.Apply(this);
            recent.BackColor = Theme.Background;
            UiDpi.Configure(this);
            ArrangePage();
        }

        private static Label TextLabel(string text, float size, bool bold, bool muted = false)
        {
            return new Label { Text = text, AutoSize = false, Font = bold ? Theme.Bold(size) : Theme.Regular(size),
                ForeColor = muted ? Theme.TextSecondary : Theme.Text, BackColor = Color.Transparent, UseMnemonic = false };
        }

        private int S(int value) { return UiDpi.Scale(this, value); }

        private void AddHeaderAction(string text, string name, Action action, int width)
        {
            var button = new ThemeButton(text, ThemeButtonKind.Plain) {
                Name = name, Width = width, Height = 32, Margin = new Padding(8, 0, 0, 0)
            };
            button.Click += delegate { action(); };
            headerActions.Controls.Add(button);
        }

        private void ArrangePage()
        {
            if (arranging || openButton == null || Width < 1) return;
            arranging = true;
            try
            {
                header.Height = S(68);
                brandMark.SetBounds(S(28), S(18), S(30), S(30));
                brand.SetBounds(S(68), S(19), S(160), S(32));
                int actionWidth = Math.Min(S(740), Math.Max(1, header.Width - S(250)));
                headerActions.SetBounds(header.Width - actionWidth - S(24), S(18), actionWidth, S(34));
                int width = Math.Max(1, Math.Min(S(1050), body.ClientSize.Width - S(64)));
                int left = Math.Max(S(16), (body.ClientSize.Width - width) / 2);
                bool hasDirectory = activeRoot != null;
                bool stacked = width < S(790);
                content.SuspendLayout();
                content.Location = new Point(left, S(28));
                content.Width = width;
                foreach (Control control in new Control[] { heroLogo, heroTitle, heroSubtitle, startTitle, startHint, recentTitle, recentHint, recent, footerHint })
                    control.Visible = !hasDirectory;
                foreach (Control control in new Control[] { directoryMark, directoryTitle, directory, templatesHost })
                    control.Visible = hasDirectory;
                newAction.Compact = importAction.Compact = builtinAction.Compact = hasDirectory;
                openButton.Text = hasDirectory ? UiText.Get("切换模板目录…") : UiText.Get("打开模板目录…");
                recentEmpty.Visible = !hasDirectory && recent.Items.Count == 0;
                recent.Visible = !hasDirectory && recent.Items.Count > 0;
                openRecentButton.Visible = !hasDirectory && recent.Items.Count > 0;
                if (hasDirectory)
                {
                    directoryMark.SetBounds(0, S(12), S(52), S(52));
                    directoryTitle.SetBounds(S(72), S(6), Math.Max(1, width - S(300)), S(48));
                    directory.SetBounds(S(72), S(58), Math.Max(1, width - S(72)), S(28));
                    openButton.SetBounds(width - S(196), S(12), S(196), S(42));
                    newAction.SetBounds(0, S(108), S(150), S(42));
                    importAction.SetBounds(S(162), S(108), S(150), S(42));
                    builtinAction.SetBounds(S(324), S(108), S(220), S(42));
                    int listHeight = Math.Max(S(270), body.ClientSize.Height - S(236));
                    templatesHost.SetBounds(0, S(176), width, listHeight);
                    content.Height = S(176) + listHeight;
                }
                else
                {
                    heroLogo.SetBounds(0, S(12), S(112), S(112));
                    heroTitle.SetBounds(S(140), S(22), Math.Max(1, width - S(140)), S(64));
                    heroSubtitle.SetBounds(S(143), S(94), Math.Max(1, width - S(143)), S(30));
                    int startY = S(185);
                    int startWidth = stacked ? width : S(390);
                    startTitle.SetBounds(0, startY, startWidth, S(28));
                    openButton.SetBounds(0, startY + S(45), Math.Min(startWidth, S(360)), S(48));
                    startHint.SetBounds(S(2), startY + S(103), startWidth, S(25));
                    newAction.SetBounds(0, startY + S(144), startWidth, S(60));
                    importAction.SetBounds(0, startY + S(212), startWidth, S(60));
                    builtinAction.SetBounds(0, startY + S(280), startWidth, S(60));
                    int recentLeft = stacked ? 0 : S(474);
                    int recentTop = stacked ? startY + S(388) : startY;
                    int recentWidth = width - recentLeft;
                    recentTitle.SetBounds(recentLeft, recentTop, Math.Max(1, recentWidth - S(110)), S(28));
                    recentHint.SetBounds(recentLeft, recentTop + S(34), recentWidth, S(24));
                    openRecentButton.SetBounds(width - S(94), recentTop - S(2), S(94), S(32));
                    recent.SetBounds(recentLeft - S(10), recentTop + S(70), recentWidth + S(10), S(300));
                    recent.ItemHeight = S(60);
                    recentEmpty.SetBounds(recentLeft, recentTop + S(70), recentWidth, S(180));
                    footerHint.SetBounds(0, stacked ? recentTop + S(392) : startY + S(392), width, S(26));
                    content.Height = footerHint.Bottom;
                }
                content.ResumeLayout(false);
                body.AutoScrollMinSize = new Size(0, content.Bottom + S(28));
            }
            finally { arranging = false; }
        }

        private void OpenRecent()
        {
            string path = recent.SelectedItem as string;
            if (path != null) openRecent(path);
        }

        internal void RefreshDirectory(string root)
        {
            activeRoot = root;
            directoryTitle.Text = root == null ? UiText.Get("模板目录") : DirectoryName(root);
            directory.Text = root ?? "";
            pathTip.SetToolTip(directory, root);
            pathTip.SetToolTip(directoryTitle, root);
            recentHover = -1;
            pathTip.SetToolTip(recent, null);
            recent.Items.Clear();
            recent.Items.AddRange(TemplateWorkspace.GetRecent());
            openRecentButton.Enabled = false;
            if (templates == null && root != null)
            {
                templates = new TemplateListPanel(openTemplate, path => { afterDelete?.Invoke(path); UpdateEmptyDirectory(); }) { Dock = DockStyle.Fill };
                templates.TemplateRenamed = (oldPath, newPath) => TemplateRenamed?.Invoke(oldPath, newPath);
                Theme.Apply(templates);
                templates.Scale(new SizeF(UiDpi.SystemDpi / 96F, UiDpi.SystemDpi / 96F));
                templatesHost.Controls.Add(templates);
                emptyState.Dock = DockStyle.Fill;
                templates.Controls.Add(emptyState);
                templates.Controls.SetChildIndex(emptyState, 0);
                foreach (string name in new[] { "refreshTemplateList", "deleteTemplate" })
                    foreach (Control control in templates.Controls.Find(name, true)) control.Click += delegate { UpdateEmptyDirectory(); };
            }
            if (templates != null && root != null) templates.SetCurrentTemplate(null);
            UpdateEmptyDirectory();
            ArrangePage();
            body.AutoScrollPosition = Point.Empty;
        }

        private void UpdateEmptyDirectory()
        {
            if (templates == null) { emptyState.Hide(); return; }
            Control[] lists = templates.Controls.Find("templateFileList", true);
            bool isEmpty = activeRoot != null && lists.Length == 1 && ((ListBox)lists[0]).Items.Count == 0;
            if (lists.Length == 1) lists[0].Visible = !isEmpty;
            emptyState.Visible = isEmpty;
            if (isEmpty) emptyState.BringToFront();
        }

        internal void ImportTemplate()
        {
            templates?.ImportTemplate();
            UpdateEmptyDirectory();
        }

        private static string DirectoryName(string path)
        {
            string trimmed = path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            string name = Path.GetFileName(trimmed);
            return string.IsNullOrEmpty(name) ? path : name;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                pathTip.Dispose();
                emptyState.Dispose();
            }
            base.Dispose(disposing);
        }

        private enum WelcomeIcon { Folder, New, Import }

        private static void DrawFolder(Graphics graphics, Rectangle bounds, Color ink, Color soft)
        {
            using (var path = new GraphicsPath())
            using (var fill = new SolidBrush(soft))
            using (var pen = new Pen(ink, Math.Max(1F, UiDpi.SystemDpi / 96F * 1.5F)))
            {
                float x = bounds.X, y = bounds.Y, w = bounds.Width, h = bounds.Height;
                path.AddLines(new[] { new PointF(x, y + h * .22F), new PointF(x + w * .4F, y + h * .22F),
                    new PointF(x + w * .53F, y + h * .4F), new PointF(x + w, y + h * .4F),
                    new PointF(x + w, y + h), new PointF(x, y + h), new PointF(x, y + h * .22F) });
                path.CloseFigure();
                graphics.FillPath(fill, path);
                graphics.DrawPath(pen, path);
            }
        }

        private sealed class FolderMark : Control
        {
            internal FolderMark() { DoubleBuffered = true; BackColor = Theme.Background; }
            protected override void OnPaint(PaintEventArgs args)
            {
                args.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                int inset = UiDpi.Scale(this, 5);
                DrawFolder(args.Graphics, new Rectangle(inset, inset, Math.Max(1, Width - inset * 2), Math.Max(1, Height - inset * 2)), Theme.Primary, Theme.PrimarySoft);
            }
        }

        private sealed class EmptyHint : Control
        {
            private readonly string title, detail;
            private readonly bool centered;
            internal EmptyHint(string title, string detail, bool centered)
            {
                this.title = title; this.detail = detail; this.centered = centered;
                BackColor = centered ? Theme.Surface : Theme.Background;
                DoubleBuffered = true;
            }
            protected override void OnPaint(PaintEventArgs args)
            {
                Graphics graphics = args.Graphics;
                graphics.Clear(BackColor);
                graphics.SmoothingMode = SmoothingMode.AntiAlias;
                int iconSize = UiDpi.Scale(this, centered ? 42 : 32);
                int left = centered ? (Width - iconSize) / 2 : UiDpi.Scale(this, 4);
                int top = centered ? Math.Max(UiDpi.Scale(this, 12), Height / 2 - UiDpi.Scale(this, 70)) : UiDpi.Scale(this, 10);
                DrawFolder(graphics, new Rectangle(left, top, iconSize, iconSize), Theme.BorderStrong, Theme.SurfaceAlt);
                TextFormatFlags align = centered ? TextFormatFlags.HorizontalCenter : TextFormatFlags.Left;
                using (Font titleFont = Theme.Bold(10))
                using (Font detailFont = Theme.Regular(9))
                {
                    Theme.DrawText(graphics, title, titleFont, Theme.TextSecondary,
                        new Rectangle(0, top + iconSize + UiDpi.Scale(this, 18), Width, UiDpi.Scale(this, 26)), align | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
                    Theme.DrawText(graphics, detail, detailFont, Theme.TextSecondary,
                        new Rectangle(0, top + iconSize + UiDpi.Scale(this, 52), Width, UiDpi.Scale(this, 28)), align | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
                }
            }
        }

        private sealed class WelcomeAction : Button
        {
            private readonly string caption;
            private readonly WelcomeIcon icon;
            private bool hover;
            internal bool Compact { get; set; }
            internal WelcomeAction(string title, string caption, WelcomeIcon icon)
            {
                Text = title; this.caption = caption; this.icon = icon;
                BackColor = Theme.Background; ForeColor = Theme.Text; Cursor = Cursors.Hand;
                FlatStyle = FlatStyle.Flat; FlatAppearance.BorderSize = 0; UseVisualStyleBackColor = false;
                SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            }
            protected override void OnMouseEnter(EventArgs args) { hover = true; Invalidate(); base.OnMouseEnter(args); }
            protected override void OnMouseLeave(EventArgs args) { hover = false; Invalidate(); base.OnMouseLeave(args); }
            protected override void OnGotFocus(EventArgs args) { Invalidate(); base.OnGotFocus(args); }
            protected override void OnLostFocus(EventArgs args) { Invalidate(); base.OnLostFocus(args); }
            protected override void OnPaintBackground(PaintEventArgs args) { Theme.ClearRoundedBackground(this, args.Graphics); }
            protected override void OnPaint(PaintEventArgs args)
            {
                Graphics graphics = args.Graphics;
                Theme.ClearRoundedBackground(this, graphics);
                graphics.SmoothingMode = SmoothingMode.AntiAlias;
                if (hover || Focused) Theme.FillRound(graphics, Theme.PrimarySoft, new Rectangle(0, 0, Width - 1, Height - 1), UiDpi.Scale(this, 7));
                int size = UiDpi.Scale(this, Compact ? 18 : 23);
                int x = UiDpi.Scale(this, 10), y = (Height - size) / 2;
                Color ink = Enabled ? Theme.Primary : Theme.TextMuted;
                if (icon == WelcomeIcon.Folder) DrawFolder(graphics, new Rectangle(x, y, size, size), ink, Theme.PrimarySoft);
                else
                    using (var pen = new Pen(ink, Math.Max(1F, UiDpi.SystemDpi / 96F * 1.5F)))
                    {
                        graphics.DrawRectangle(pen, x + size * .1F, y, size * .7F, size);
                        if (icon == WelcomeIcon.New)
                        {
                            graphics.DrawLine(pen, x + size * .45F, y + size * .28F, x + size * .45F, y + size * .72F);
                            graphics.DrawLine(pen, x + size * .24F, y + size * .5F, x + size * .66F, y + size * .5F);
                        }
                        else
                        {
                            graphics.DrawLine(pen, x + size * .4F, y + size * .15F, x + size * .4F, y + size * .68F);
                            graphics.DrawLines(pen, new[] { new PointF(x + size * .2F, y + size * .48F), new PointF(x + size * .4F, y + size * .68F), new PointF(x + size * .6F, y + size * .48F) });
                        }
                    }
                int textLeft = UiDpi.Scale(this, Compact ? 39 : 51);
                using (Font titleFont = Theme.Regular(10))
                    Theme.DrawText(graphics, Text, titleFont, Enabled ? Theme.Text : Theme.TextMuted,
                        new Rectangle(textLeft, Compact ? 0 : UiDpi.Scale(this, 5), Math.Max(1, Width - textLeft - UiDpi.Scale(this, 8)), Compact ? Height : UiDpi.Scale(this, 26)),
                        TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
                if (!Compact)
                    using (Font captionFont = Theme.Regular(8.5F))
                        Theme.DrawText(graphics, caption, captionFont, Theme.TextSecondary,
                            new Rectangle(textLeft, UiDpi.Scale(this, 33), Math.Max(1, Width - textLeft - UiDpi.Scale(this, 8)), UiDpi.Scale(this, 23)),
                            TextFormatFlags.Left | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
            }
        }

        private sealed class RecentDirectoryList : ListBox
        {
            private int hover = -1;
            internal RecentDirectoryList()
            {
                BorderStyle = BorderStyle.None; IntegralHeight = false; DrawMode = DrawMode.OwnerDrawFixed;
                ItemHeight = 60; BackColor = Theme.Background; ForeColor = Theme.Text;
            }
            protected override void OnBackColorChanged(EventArgs args)
            {
                if (BackColor != Theme.Background) { BackColor = Theme.Background; return; }
                base.OnBackColorChanged(args);
            }
            protected override void OnMouseMove(MouseEventArgs args)
            {
                int index = IndexFromPoint(args.Location);
                if (hover != index) { hover = index; Invalidate(); }
                base.OnMouseMove(args);
            }
            protected override void OnMouseLeave(EventArgs args) { hover = -1; Invalidate(); base.OnMouseLeave(args); }
            protected override void OnDrawItem(DrawItemEventArgs args)
            {
                if (args.Index < 0 || args.Index >= Items.Count) return;
                Graphics graphics = args.Graphics;
                graphics.SmoothingMode = SmoothingMode.AntiAlias;
                using (var background = new SolidBrush(BackColor)) graphics.FillRectangle(background, args.Bounds);
                int inset = UiDpi.Scale(this, 2);
                var row = new Rectangle(args.Bounds.X + inset, args.Bounds.Y + inset, Math.Max(1, args.Bounds.Width - inset * 2), Math.Max(1, args.Bounds.Height - inset * 2));
                if ((args.State & DrawItemState.Selected) != 0 || args.Index == hover) Theme.FillRound(graphics, Theme.PrimarySoft, row, UiDpi.Scale(this, 7));
                int size = UiDpi.Scale(this, 24);
                DrawFolder(graphics, new Rectangle(row.X + UiDpi.Scale(this, 12), row.Y + (row.Height - size) / 2, size, size), Theme.Primary, Theme.PrimarySoft);
                string path = Items[args.Index] as string ?? "";
                int textLeft = row.X + UiDpi.Scale(this, 51);
                int textWidth = Math.Max(1, row.Right - textLeft - UiDpi.Scale(this, 10));
                using (Font nameFont = Theme.Bold(10))
                using (Font pathFont = Theme.Regular(8.5F))
                {
                    Theme.DrawText(graphics, DirectoryName(path), nameFont, Theme.Text,
                        new Rectangle(textLeft, row.Y + UiDpi.Scale(this, 8), textWidth, UiDpi.Scale(this, 24)),
                        TextFormatFlags.Left | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                    Theme.DrawText(graphics, path, pathFont, Theme.TextSecondary,
                        new Rectangle(textLeft, row.Y + UiDpi.Scale(this, 34), textWidth, UiDpi.Scale(this, 20)),
                        TextFormatFlags.Left | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                }
            }
        }
    }
}

