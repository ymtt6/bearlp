using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Windows.Forms;

namespace bearlp
{
    /// <summary>
    /// 统一界面外观：颜色、字体、圆角卡片、扁平按钮和列表的绘制都在这里，
    /// 业务页面只负责摆放控件，不再各自设置零散的配色。
    /// </summary>
    internal static class Theme
    {
        internal const string UiFont = "Microsoft YaHei UI";

        // 概念图配色：冷白工作区 + 浅蓝灰画布 + 深蓝主操作 + 深石墨蓝导航。
        internal static readonly Color Background = Color.FromArgb(243, 246, 250);
        internal static readonly Color Surface = Color.White;
        internal static readonly Color SurfaceAlt = Color.FromArgb(249, 251, 253);
        internal static readonly Color Border = Color.FromArgb(219, 227, 237);
        internal static readonly Color BorderStrong = Color.FromArgb(199, 213, 229);
        internal static readonly Color Text = Color.FromArgb(20, 34, 56);
        internal static readonly Color TextSecondary = Color.FromArgb(83, 102, 128);
        internal static readonly Color TextMuted = Color.FromArgb(132, 148, 169);
        internal static readonly Color Primary = Color.FromArgb(22, 73, 187);
        internal static readonly Color PrimaryHover = Color.FromArgb(20, 64, 164);
        internal static readonly Color PrimaryPressed = Color.FromArgb(16, 52, 136);
        internal static readonly Color PrimarySoft = Color.FromArgb(234, 241, 255);
        internal static readonly Color Success = Color.FromArgb(23, 100, 73);
        internal static readonly Color SuccessSoft = Color.FromArgb(232, 245, 239);
        internal static readonly Color Warning = Color.FromArgb(178, 84, 9);
        internal static readonly Color WarningSoft = Color.FromArgb(253, 243, 227);
        internal static readonly Color Danger = Color.FromArgb(190, 48, 48);
        internal static readonly Color DangerSoft = Color.FromArgb(253, 237, 237);
        internal static readonly Color Canvas = Color.FromArgb(236, 242, 249);
        internal static readonly Color Guide = Color.FromArgb(214, 222, 234);
        internal static readonly Color Sidebar = Color.FromArgb(21, 34, 52);
        internal static readonly Color SidebarHover = Color.FromArgb(32, 49, 74);
        internal static readonly Color SidebarActive = Color.FromArgb(42, 67, 104);
        internal static readonly Color SidebarInk = Color.FromArgb(202, 214, 231);
        internal static readonly Color SidebarMuted = Color.FromArgb(124, 141, 163);

        internal static Font Regular(float size)
        {
            return new Font(UiFont, size, FontStyle.Regular, GraphicsUnit.Point);
        }

        internal static Font Bold(float size)
        {
            return new Font(UiFont, size, FontStyle.Bold, GraphicsUnit.Point);
        }

        // ---------------- 绘图基元 ----------------

        internal static GraphicsPath Round(Rectangle bounds, int radius)
        {
            var path = new GraphicsPath();
            int d = Math.Max(1, Math.Min(radius * 2, Math.Min(bounds.Width, bounds.Height)));
            path.AddArc(bounds.Left, bounds.Top, d, d, 180, 90);
            path.AddArc(bounds.Right - d, bounds.Top, d, d, 270, 90);
            path.AddArc(bounds.Right - d, bounds.Bottom - d, d, d, 0, 90);
            path.AddArc(bounds.Left, bounds.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        internal static void FillRound(Graphics g, Color color, Rectangle bounds, int radius)
        {
            using (GraphicsPath path = Round(bounds, radius))
            using (var brush = new SolidBrush(color))
                g.FillPath(brush, path);
        }

        internal static void StrokeRound(Graphics g, Color color, Rectangle bounds, int radius, float width = 1f)
        {
            using (GraphicsPath path = Round(bounds, radius))
            using (var pen = new Pen(color, width))
                g.DrawPath(pen, path);
        }

        internal static void DrawText(Graphics g, string text, Font font, Color color, Rectangle bounds,
            TextFormatFlags flags)
        {
            TextRenderer.DrawText(g, text, font, bounds, color, flags);
        }

        internal static Color Blend(Color baseColor, Color overlay, double ratio)
        {
            return Color.FromArgb(
                (int)Math.Round(baseColor.R * (1 - ratio) + overlay.R * ratio),
                (int)Math.Round(baseColor.G * (1 - ratio) + overlay.G * ratio),
                (int)Math.Round(baseColor.B * (1 - ratio) + overlay.B * ratio));
        }

        /// <summary>圆角以外的像素也必须重绘，避免继承控件的背景绘制留下边角。</summary>
        internal static void ClearRoundedBackground(Control control, Graphics graphics)
        {
            Control background = control.Parent;
            while (background != null && background.BackColor.A != 255) background = background.Parent;
            Color color = background != null ? background.BackColor
                : control.BackColor.A == 255 ? control.BackColor : Background;
            graphics.Clear(color);
        }

        // ---------------- 应用图标 ----------------

        internal static Icon AppIcon() { return BrandAssets.AppIcon(); }
        // ---------------- 统一套用 ----------------

        /// <summary>把主题套到既有控件上（新建的控件仍需在创建后调用一次）。</summary>
        internal static void Apply(Control root)
        {
            if (root == null) return;
            if (root is Form) ((Form)root).Icon = AppIcon();
            foreach (Control child in root.Controls) Apply(child);
            if (root is ThemeButton || root is ThemeCard || root is ThemeChip || root is ThemeTabs) return;

            Color parentColor = root.Parent != null && root.Parent.BackColor.A == 255
                ? root.Parent.BackColor : Theme.Background;
            if (root is TextBox)
            {
                var box = (TextBox)root;
                box.BorderStyle = BorderStyle.FixedSingle;
                box.BackColor = Surface;
                box.ForeColor = Text;
            }
            else if (root is ComboBox)
            {
                var combo = (ComboBox)root;
                combo.FlatStyle = FlatStyle.Flat;
                combo.BackColor = Surface;
                combo.ForeColor = Text;
            }
            else if (root is NumericUpDown)
            {
                var number = (NumericUpDown)root;
                number.BorderStyle = BorderStyle.FixedSingle;
                number.BackColor = Surface;
                number.ForeColor = Text;
            }
            else if (root is CheckBox)
            {
                var check = (CheckBox)root;
                check.FlatStyle = FlatStyle.Flat;
                check.BackColor = parentColor;
                check.ForeColor = Text;
            }
            else if (root is Label)
            {
                var label = (Label)root;
                if (label.ForeColor.ToArgb() == SystemColors.ControlText.ToArgb())
                    label.ForeColor = Text;
                if (label.BackColor == SystemColors.Control)
                    label.BackColor = parentColor;
            }
            else if (root is Button)
            {
                var button = (Button)root;
                if (button.BackColor == SystemColors.Control)
                {
                    button.FlatStyle = FlatStyle.Flat;
                    button.FlatAppearance.BorderColor = BorderStrong;
                    button.FlatAppearance.BorderSize = 1;
                    button.BackColor = Surface;
                    button.ForeColor = Text;
                }
                if (button.Height > 0 && button.Height < 26) button.Height = 26;
            }
            else if (root is ListBox)
            {
                var list = (ListBox)root;
                list.BorderStyle = BorderStyle.None;
                list.BackColor = Surface;
                list.ForeColor = Text;
            }
            else if (root is DataGridView)
            {
                var grid = (DataGridView)root;
                grid.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.AutoSize;
                grid.BackgroundColor = Surface;
                grid.GridColor = Border;
                grid.EnableHeadersVisualStyles = false;
                grid.ColumnHeadersDefaultCellStyle.BackColor = SurfaceAlt;
                grid.ColumnHeadersDefaultCellStyle.ForeColor = Text;
                grid.ColumnHeadersDefaultCellStyle.SelectionBackColor = PrimarySoft;
                grid.ColumnHeadersDefaultCellStyle.SelectionForeColor = Text;
                grid.RowHeadersDefaultCellStyle.BackColor = SurfaceAlt;
                grid.RowHeadersDefaultCellStyle.ForeColor = Text;
                grid.RowHeadersDefaultCellStyle.SelectionBackColor = PrimarySoft;
                grid.RowHeadersDefaultCellStyle.SelectionForeColor = Text;
                grid.DefaultCellStyle.BackColor = Surface;
                grid.DefaultCellStyle.ForeColor = Text;
                grid.DefaultCellStyle.SelectionBackColor = PrimarySoft;
                grid.DefaultCellStyle.SelectionForeColor = Text;
            }
            else if (root is PropertyGrid)
            {
                var grid = (PropertyGrid)root;
                grid.BackColor = Surface;
                grid.ViewBackColor = Surface;
                grid.ViewForeColor = Text;
                grid.HelpBackColor = SurfaceAlt;
                grid.HelpForeColor = TextSecondary;
                grid.CategorySplitterColor = Border;
                grid.LineColor = Border;
                grid.CommandsBackColor = SurfaceAlt;
                grid.CommandsForeColor = Text;
                grid.SelectedItemWithFocusBackColor = PrimarySoft;
                grid.SelectedItemWithFocusForeColor = Text;
                grid.DisabledItemForeColor = TextMuted;
                grid.CategoryForeColor = TextSecondary;
            }
            else if (root is GroupBox)
            {
                if (root.BackColor == SystemColors.Control) root.BackColor = Surface;
            }
            else if (root is TableLayoutPanel || root is FlowLayoutPanel || root is Panel)
            {
                if (root.BackColor == SystemColors.Control)
                    root.BackColor = parentColor;   // 跟随父容器，避免默认灰色块（不能用透明色）
            }
            if (root is Form || root is GenericEditorPage) UiDpi.Configure(root as ContainerControl);
        }
    }

    internal enum ThemeButtonKind { Primary, Secondary, Ghost, Danger, Sidebar, Plain }

    /// <summary>状态色调：颜色只是辅助，文字始终说明状态。</summary>
    internal enum ThemeTone { Neutral, Info, Success, Warning, Danger }

    /// <summary>圆角扁平按钮：主操作、次操作和危险操作三档外观。</summary>
    internal sealed class ThemeButton : Button
    {
        private readonly ThemeButtonKind kind;
        private bool hover, pressed, keyboardPressed, selected;

        /// <summary>分段选择的选中态：浅蓝底 + 深蓝字。</summary>
        internal bool Selected
        {
            get { return selected; }
            set { if (selected != value) { selected = value; Invalidate(); } }
        }

        /// <summary>主操作按钮（深蓝）在浅色工作区里统一高度。</summary>
        internal const int PrimaryHeight = 38;

        internal ThemeButton(string text, ThemeButtonKind kind = ThemeButtonKind.Secondary)
        {
            this.kind = kind;
            Text = text;
            AutoSize = false;
            Height = 32;
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
            UseVisualStyleBackColor = false;
            BackColor = Theme.Surface;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }

        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; pressed = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { pressed = Enabled && e.Button == MouseButtons.Left; Invalidate(); base.OnMouseDown(e); }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (Capture && e.Button == MouseButtons.Left) { pressed = ClientRectangle.Contains(e.Location); Invalidate(); }
            base.OnMouseMove(e);
        }
        protected override void OnMouseUp(MouseEventArgs e) { pressed = false; Invalidate(); base.OnMouseUp(e); }
        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            if (!Capture) pressed = false;
            Invalidate(); base.OnMouseCaptureChanged(e);
        }
        protected override void OnEnabledChanged(EventArgs e)
        {
            if (!Enabled) { hover = false; pressed = false; keyboardPressed = false; }
            Invalidate(); base.OnEnabledChanged(e);
        }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e)
        {
            pressed = false; keyboardPressed = false; Invalidate(); base.OnLostFocus(e);
        }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (Enabled && (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter)) { keyboardPressed = true; Invalidate(); }
            base.OnKeyDown(e);
        }
        protected override void OnKeyUp(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter) { keyboardPressed = false; Invalidate(); }
            base.OnKeyUp(e);
        }
        protected override void OnPaintBackground(PaintEventArgs e) { Theme.ClearRoundedBackground(this, e.Graphics); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Theme.ClearRoundedBackground(this, g);
            if (Width < 2 || Height < 2) return;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var bounds = new Rectangle(0, 0, Width - 1, Height - 1);
            bool down = Enabled && (pressed || keyboardPressed);
            Color disabledInk = Color.FromArgb(100, 116, 139);
            Color fill, border, ink;
            switch (kind)
            {
                case ThemeButtonKind.Primary:
                    fill = !Enabled ? Color.FromArgb(224, 231, 242)
                        : down ? Theme.PrimaryPressed : hover ? Theme.PrimaryHover : Theme.Primary;
                    border = fill;
                    ink = !Enabled ? Color.FromArgb(78, 96, 123) : Color.White;
                    break;
                case ThemeButtonKind.Danger:
                    fill = !Enabled ? Theme.SurfaceAlt : down ? Theme.DangerSoft : hover ? Color.FromArgb(252, 242, 242) : Theme.Surface;
                    border = !Enabled ? Theme.BorderStrong : Color.FromArgb(204, 143, 143);
                    ink = !Enabled ? disabledInk : Theme.Danger;
                    break;
                case ThemeButtonKind.Ghost:
                    fill = down ? Color.FromArgb(219, 229, 245)
                        : hover && Enabled ? Theme.PrimarySoft
                        : BackColor.A == 255 ? BackColor : Theme.Surface;
                    border = Color.Transparent;
                    ink = !Enabled ? disabledInk : Theme.Primary;
                    break;
                case ThemeButtonKind.Sidebar:
                    fill = !Enabled ? Theme.Sidebar
                        : down ? Color.FromArgb(52, 70, 96)
                        : hover ? Theme.SidebarHover : Theme.Sidebar;
                    border = Color.Transparent;
                    ink = !Enabled ? Theme.SidebarMuted : Theme.SidebarInk;
                    break;
                case ThemeButtonKind.Plain:
                    fill = down ? Color.FromArgb(226, 234, 245)
                        : hover && Enabled ? Color.FromArgb(239, 244, 251) : Theme.Surface;
                    border = Color.Transparent;
                    ink = !Enabled ? disabledInk : ForeColor;
                    break;
                default:
                    fill = !Enabled ? Theme.SurfaceAlt : down ? Color.FromArgb(226, 234, 245)
                        : hover ? Color.FromArgb(246, 249, 253) : Theme.Surface;
                    border = Enabled && (hover || down) ? Color.FromArgb(113, 142, 181) : Theme.BorderStrong;
                    ink = !Enabled ? disabledInk : Theme.Text;
                    break;
            }
            // 分段导航的选中项：浅蓝底 + 深蓝字，无论原本是哪一档样式。
            if (Selected && kind != ThemeButtonKind.Primary && kind != ThemeButtonKind.Sidebar)
            {
                fill = Theme.PrimarySoft;
                border = Color.FromArgb(153, 180, 226);
                ink = !Enabled ? disabledInk : Theme.Primary;
            }
            int radius = UiDpi.Scale(this, 7);
            if (fill.A > 0) Theme.FillRound(g, fill, bounds, radius);
            if (border.A > 0 && kind != ThemeButtonKind.Primary) Theme.StrokeRound(g, border, bounds, radius);
            int focusInset = UiDpi.Scale(this, 4);
            if (Enabled && Focused && ShowFocusCues && Width > focusInset * 2 + 2 && Height > focusInset * 2 + 2)
            {
                using (var focus = new Pen(kind == ThemeButtonKind.Primary || kind == ThemeButtonKind.Sidebar ? Color.White : Theme.Primary))
                using (var outline = Theme.Round(new Rectangle(focusInset, focusInset, Width - focusInset * 2 - 1, Height - focusInset * 2 - 1), UiDpi.Scale(this, 4)))
                {
                    focus.DashStyle = DashStyle.Dot;
                    g.DrawPath(focus, outline);
                }
            }

            Theme.DrawText(g, Text, Font, ink, ClientRectangle,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine |
                TextFormatFlags.EndEllipsis);
        }
    }

    /// <summary>圆角卡片容器：白色底、浅边框、标题栏，替代默认 GroupBox 的凹槽外观。</summary>
    internal class ThemeCard : GroupBox
    {
        internal ThemeCard(string title)
        {
            Text = title;
            BackColor = Theme.Surface;
            DoubleBuffered = true;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }

        internal int HeaderInset
        {
            get { return UiDpi.Scale(this, 30); }
        }

        private string subtitle = "";
        internal string Subtitle
        {
            get { return subtitle; }
            set { subtitle = value ?? ""; Invalidate(); }
        }

        protected override void OnPaintBackground(PaintEventArgs e) { Theme.ClearRoundedBackground(this, e.Graphics); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Theme.ClearRoundedBackground(this, g);
            if (Width < 2 || Height < 2) return;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var bounds = new Rectangle(0, 0, Width - 1, Height - 1);
            Theme.FillRound(g, Theme.Surface, bounds, UiDpi.Scale(this, 10));
            Theme.StrokeRound(g, Theme.Border, bounds, UiDpi.Scale(this, 10));
            // 标题左侧短竖条 + 粗体标题（占 4..20，内容从 24 开始，避免压住第一行输入）
            using (var accent = new SolidBrush(Theme.Primary))
                g.FillRectangle(accent, UiDpi.Scale(this, 14), UiDpi.Scale(this, 6), UiDpi.Scale(this, 3), UiDpi.Scale(this, 11));
            int subtitleWidth = string.IsNullOrEmpty(subtitle) ? 0
                : Math.Min(UiDpi.Scale(this, 250), Math.Max(0, Width / 2 - UiDpi.Scale(this, 24)));
            int subtitleLeft = Width - UiDpi.Scale(this, 24) - subtitleWidth;
            int titleWidth = subtitleWidth == 0 ? Width - UiDpi.Scale(this, 40)
                : subtitleLeft - UiDpi.Scale(this, 35);
            using (Font titleFont = Theme.Bold(9f))
                Theme.DrawText(g, Text, titleFont,
                    Color.FromArgb(51, 65, 85), new Rectangle(UiDpi.Scale(this, 23), UiDpi.Scale(this, 2), Math.Max(1, titleWidth), UiDpi.Scale(this, 19)),
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine |
                    TextFormatFlags.EndEllipsis);
            if (!string.IsNullOrEmpty(subtitle))
                using (Font subtitleFont = Theme.Regular(8f))
                    Theme.DrawText(g, subtitle, subtitleFont,
                        Theme.TextSecondary, new Rectangle(subtitleLeft, UiDpi.Scale(this, 2), subtitleWidth, UiDpi.Scale(this, 19)),
                        TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine |
                        TextFormatFlags.EndEllipsis);
        }
    }

    /// <summary>浅色小胶囊，用来显示当前模板、状态等标签。</summary>
    internal sealed class ThemeChip : Control
    {
        private readonly Font font = Theme.Bold(8.5f);
        private readonly Font mono = new Font("Consolas", 9f, FontStyle.Regular, GraphicsUnit.Point);

        internal ThemeChip(string text)
        {
            Text = text;
            BackColor = Theme.Surface;
            ForeColor = Theme.Primary;
            DoubleBuffered = true;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }

        internal bool UseMono { get; set; }

        protected override void OnTextChanged(EventArgs e) { UpdateSize(); base.OnTextChanged(e); }

        private void UpdateSize()
        {
            Font measure = UseMono ? mono : font;
            Size size = TextRenderer.MeasureText(Text, measure, new Size(int.MaxValue, 32), TextFormatFlags.SingleLine);
            Width = size.Width + 22;
            Height = 26;
        }

        protected override void OnPaintBackground(PaintEventArgs e) { Theme.ClearRoundedBackground(this, e.Graphics); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Theme.ClearRoundedBackground(this, g);
            if (Width < 2 || Height < 2) return;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var bounds = new Rectangle(0, 0, Width - 1, Height - 1);
            Theme.FillRound(g, Theme.PrimarySoft, bounds, UiDpi.Scale(this, 13));
            Theme.DrawText(g, Text, UseMono ? mono : font, ForeColor,
                new Rectangle(0, 0, Width, Height),
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { font.Dispose(); mono.Dispose(); }
            base.Dispose(disposing);
        }
    }

    /// <summary>
    /// 会在窄栏里折行的选项行。AutoSize 的 FlowLayoutPanel 只有给了最大宽度才会换行，
    /// 所以这里跟随父容器宽度更新 MaximumSize：小屏时按钮换行而不是被裁掉。
    /// </summary>
    internal sealed class ThemeWrapRow : FlowLayoutPanel
    {
        internal ThemeWrapRow()
        {
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            WrapContents = true;
            BackColor = Theme.Surface;
            Margin = Padding.Empty;
        }

        protected override void OnParentChanged(EventArgs e)
        {
            base.OnParentChanged(e);
            if (Parent != null) Parent.Resize += delegate { SyncWidth(); };
            SyncWidth();
        }

        private void SyncWidth()
        {
            int width = Parent == null ? 0 : Parent.ClientSize.Width - Margin.Horizontal - Padding.Horizontal;
            if (width <= 0) return;
            if (MaximumSize.Width != width) MaximumSize = new Size(width, 0);
        }
    }

    /// <summary>
    /// 预览缩放入口：缩小 / 比例 / 放大 / 适应窗口 / 原图像素 / 放大查看。
    /// 两套界面共用同一个工具条，操作员不用记不同位置的按钮；窄栏时自动折行。
    /// </summary>
    internal sealed class ThemeZoomBar : FlowLayoutPanel
    {
        private readonly ThemeButton smaller, larger, fit, actual, open;
        private readonly Label readout;

        internal ThemeZoomBar()
        {
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            WrapContents = true;
            BackColor = Theme.Surface;
            Margin = Padding.Empty;
            smaller = new ThemeButton("－", ThemeButtonKind.Plain) { Width = 28, Height = 28, Margin = new Padding(0, 0, 2, 0), TabIndex = 1 };
            readout = new Label { Text = "—", AutoSize = false, Width = 40, Height = 28, TextAlign = ContentAlignment.MiddleCenter,
                ForeColor = Theme.TextSecondary, Font = Theme.Regular(8.5F), Margin = new Padding(2, 0, 2, 0), BackColor = Theme.Surface };
            larger = new ThemeButton("＋", ThemeButtonKind.Plain) { Width = 28, Height = 28, Margin = new Padding(0, 0, 8, 0), TabIndex = 2 };
            fit = new ThemeButton(UiText.Get("适应窗口"), ThemeButtonKind.Plain) { Width = 76, Height = 28, Margin = new Padding(0, 0, 4, 0), TabIndex = 3 };
            actual = new ThemeButton(UiText.Get("原图像素"), ThemeButtonKind.Plain) { Width = 76, Height = 28, Margin = new Padding(0, 0, 8, 0), TabIndex = 4 };
            open = new ThemeButton(UiText.Get("放大查看"), ThemeButtonKind.Secondary) { Width = 86, Height = 28, Margin = Padding.Empty, TabIndex = 5 };
            Controls.Add(smaller);
            Controls.Add(readout);
            Controls.Add(larger);
            Controls.Add(fit);
            Controls.Add(actual);
            Controls.Add(open);
            smaller.Click += delegate { if (ZoomOutRequested != null) ZoomOutRequested(); };
            larger.Click += delegate { if (ZoomInRequested != null) ZoomInRequested(); };
            fit.Click += delegate { if (FitRequested != null) FitRequested(); };
            actual.Click += delegate { if (ActualSizeRequested != null) ActualSizeRequested(); };
            open.Click += delegate { if (OpenRequested != null) OpenRequested(); };
        }

        internal Action ZoomOutRequested, ZoomInRequested, FitRequested, ActualSizeRequested, OpenRequested;

        protected override void OnParentChanged(EventArgs e)
        {
            base.OnParentChanged(e);
            if (Parent != null) Parent.Resize += delegate { SyncWidth(); };
            SyncWidth();
        }

        /// <summary>跟随父容器宽度设上限，窄栏时按钮换行而不是被裁掉。</summary>
        private void SyncWidth()
        {
            int width = Parent == null ? 0 : Parent.ClientSize.Width - Margin.Horizontal - Padding.Horizontal;
            if (width <= 0) return;
            if (MaximumSize.Width != width) MaximumSize = new Size(width, 0);
        }

        /// <summary>「放大查看」按钮本身，用于关闭大图后把焦点还回去。</summary>
        internal Control OpenButton { get { return open; } }

        internal void SetReadout(string text) { readout.Text = text; }

        /// <summary>没有可放大的图时置灰，但文字保留说明。</summary>
        internal void SetOpenEnabled(bool enabled) { open.Enabled = enabled; }
    }

    /// <summary>分段选择条：一个容器里放多个分区（对象与属性 / 纸张与拼版等）。</summary>
    internal sealed class ThemeSegments : FlowLayoutPanel
    {
        private readonly List<ThemeButton> buttons = new List<ThemeButton>();
        private int selected = -1;

        internal ThemeSegments()
        {
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            WrapContents = false;
            BackColor = Theme.Surface;
            Margin = Padding.Empty;
            Padding = new Padding(0, 2, 0, 2);
        }

        internal Action<int> SelectionChanged;
        internal int Count { get { return buttons.Count; } }

        internal int SelectedIndex
        {
            get { return selected; }
            set { Select(value); }
        }

        internal int Add(string text)
        {
            int index = buttons.Count;
            var button = new ThemeButton(text, ThemeButtonKind.Plain)
            {
                Height = 30, Margin = new Padding(0, 0, 6, 0), Font = Theme.Regular(9F), TabIndex = index
            };
            button.Width = TextRenderer.MeasureText(text, button.Font).Width + 26;
            button.Click += delegate { Select(index); };
            buttons.Add(button);
            Controls.Add(button);
            if (selected < 0) Select(0);
            else UpdateVisuals();
            return index;
        }

        internal void SetItemEnabled(int index, bool enabled)
        {
            if (index < 0 || index >= buttons.Count) return;
            buttons[index].Enabled = enabled;
            if (!enabled && selected == index) Select(0);
        }

        internal bool ItemEnabled(int index)
        {
            return index >= 0 && index < buttons.Count && buttons[index].Enabled;
        }

        /// <summary>外部切换分区时静默同步选中态，避免再次触发回调。</summary>
        internal void SelectQuiet(int index)
        {
            if (index < 0 || index >= buttons.Count || selected == index) return;
            selected = index;
            UpdateVisuals();
        }

        private void Select(int index)
        {
            if (index < 0 || index >= buttons.Count || !buttons[index].Enabled) return;
            if (selected == index) return;
            selected = index;
            UpdateVisuals();
            if (SelectionChanged != null) SelectionChanged(index);
        }

        private void UpdateVisuals()
        {
            for (int i = 0; i < buttons.Count; i++)
            {
                buttons[i].Selected = i == selected;
                buttons[i].Font = Theme.Regular(9F);
                buttons[i].Invalidate();
            }
        }
    }

    /// <summary>
    /// 状态胶囊：颜色和文字一起表达状态（就绪 / 示例预览 / 警告 / 阻止）。
    /// 文字始终完整可读，过长时省略并放进工具提示。
    /// </summary>
    internal sealed class ThemeStatusPill : Control
    {
        private readonly ToolTip tip = new ToolTip();
        private ThemeTone tone = ThemeTone.Neutral;
        private readonly Font font = Theme.Regular(8.5F);

        internal ThemeStatusPill()
        {
            BackColor = Theme.Surface;
            Height = 24;
            DoubleBuffered = true;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }

        internal ThemeTone Tone { get { return tone; } }

        /// <summary>更新状态：颜色 + 文字同步变化，提示文字同一份。</summary>
        internal void Show(string text, ThemeTone next)
        {
            Text = text ?? "";
            tone = next;
            tip.SetToolTip(this, Text);
            Invalidate();
        }

        private Color Ink
        {
            get
            {
                switch (tone)
                {
                    case ThemeTone.Success: return Theme.Success;
                    case ThemeTone.Warning: return Theme.Warning;
                    case ThemeTone.Danger: return Theme.Danger;
                    case ThemeTone.Info: return Theme.Primary;
                    default: return Theme.TextSecondary;
                }
            }
        }

        private Color Soft
        {
            get
            {
                switch (tone)
                {
                    case ThemeTone.Success: return Theme.SuccessSoft;
                    case ThemeTone.Warning: return Theme.WarningSoft;
                    case ThemeTone.Danger: return Theme.DangerSoft;
                    case ThemeTone.Info: return Theme.PrimarySoft;
                    default: return Theme.SurfaceAlt;
                }
            }
        }

        protected override void OnTextChanged(EventArgs e)
        {
            tip.SetToolTip(this, Text);
            base.OnTextChanged(e);
        }

        protected override void OnPaintBackground(PaintEventArgs e) { Theme.ClearRoundedBackground(this, e.Graphics); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Theme.ClearRoundedBackground(this, g);
            if (Width < 2 || Height < 2) return;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var bounds = new Rectangle(0, 0, Width - 1, Height - 1);
            Theme.FillRound(g, Soft, bounds, UiDpi.Scale(this, 11));
            Color ink = Enabled ? Ink : Theme.TextMuted;
            int diameter = UiDpi.Scale(this, 6);
            using (var dot = new SolidBrush(ink))
                g.FillEllipse(dot, UiDpi.Scale(this, 10), (Height - diameter) / 2, diameter, diameter);
            Theme.DrawText(g, Text, font, ink,
                new Rectangle(UiDpi.Scale(this, 22), 0, Math.Max(0, Width - UiDpi.Scale(this, 26)), Height),
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine |
                TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { font.Dispose(); tip.Dispose(); }
            base.Dispose(disposing);
        }
    }

    /// <summary>
    /// 既有代码仍按 Label 的写法汇报状态（先 Text、再 ForeColor）。
    /// 这里把两者都落到状态胶囊上：文字照常显示，颜色映射成色调，状态始终带文字。
    /// </summary>
    internal sealed class ThemeStatusText
    {
        private readonly ThemeStatusPill pill;
        private ThemeTone tone = ThemeTone.Info;

        internal ThemeStatusText(ThemeStatusPill target) { pill = target; }

        internal string Text
        {
            get { return pill == null ? "" : pill.Text; }
            set { if (pill != null) pill.Show(value ?? "", tone); }
        }

        internal Color ForeColor
        {
            get { return pill == null ? Theme.TextSecondary : Theme.TextSecondary; }
            set
            {
                tone = ToneOf(value);
                if (pill != null) pill.Show(pill.Text, tone);
            }
        }

        private static ThemeTone ToneOf(Color color)
        {
            if (color.R > 150 && color.G < 90 && color.B < 90) return ThemeTone.Danger;
            if (color.R > 150 && color.G > 90 && color.G < 170 && color.B < 90) return ThemeTone.Warning;
            if (color.G > 90 && color.R < 110) return ThemeTone.Success;
            if (color.B > 150) return ThemeTone.Info;
            return ThemeTone.Neutral;
        }
    }

    /// <summary>白色纸面：把预览位图按指定缩放画在浅蓝灰画布上，供放大窗口复用。</summary>
    internal sealed class ThemeBitmapView : Control
    {
        private readonly Bitmap image;

        internal ThemeBitmapView(Bitmap source)
        {
            image = source;
            BackColor = Color.White;
            DoubleBuffered = true;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }

        internal Bitmap Image { get { return image; } }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(Color.White);
            if (image == null || Width < 1 || Height < 1) return;
            g.InterpolationMode = Width == image.Width && Height == image.Height
                ? InterpolationMode.NearestNeighbor : InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            g.DrawImage(image, new Rectangle(0, 0, Width, Height));
            using (var pen = new Pen(Theme.BorderStrong))
                g.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
        }
    }

    /// <summary>
    /// 标签大图窗口：复用当前预览位图（打开时复制一份，切换模板也不会画错），
    /// 支持适应窗口 / 原图像素（可滚动）、Esc 关闭，关闭后把焦点还给「放大查看」。
    /// </summary>
    internal sealed class ThemeZoomWindow : Form
    {
        private readonly Bitmap source;
        private readonly Panel host = new Panel { Dock = DockStyle.Fill, AutoScroll = true, BackColor = Color.FromArgb(226, 233, 241) };
        private readonly ThemeBitmapView view;
        private readonly ThemeSegments modes = new ThemeSegments();
        private readonly Label readout = new Label
        {
            AutoSize = true, ForeColor = Theme.TextSecondary, Font = Theme.Regular(8.5F),
            Margin = new Padding(10, 8, 0, 0), BackColor = Theme.Surface
        };
        private readonly Control returnFocus;
        private bool fit = true;

        private ThemeZoomWindow(Bitmap bitmap, string subtitle, Control focusBack)
        {
            source = bitmap;
            returnFocus = focusBack;
            view = new ThemeBitmapView(source);
            Text = UiText.Get("标签大图");
            ClientSize = new Size(960, 600);
            MinimumSize = new Size(420, 320);
            StartPosition = FormStartPosition.CenterParent;
            Font = Theme.Regular(9F);
            Icon = Theme.AppIcon();
            BackColor = Theme.Surface;
            KeyPreview = true;
            DoubleBuffered = true;

            var head = new TableLayoutPanel
            {
                Dock = DockStyle.Top, AutoSize = true, ColumnCount = 2, RowCount = 1,
                Padding = new Padding(12, 10, 12, 6), BackColor = Theme.Surface, Margin = Padding.Empty
            };
            head.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            head.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            var title = new FlowLayoutPanel { AutoSize = true, WrapContents = false, BackColor = Theme.Surface, Margin = Padding.Empty };
            title.Controls.Add(new Label
            {
                Text = UiText.Get("标签大图"), Font = Theme.Bold(10.5F), ForeColor = Theme.Text, AutoSize = true,
                Margin = new Padding(0, 6, 10, 0), BackColor = Theme.Surface
            });
            title.Controls.Add(new Label
            {
                Text = subtitle ?? "", Font = Theme.Regular(8.5F), ForeColor = Theme.TextSecondary, AutoSize = true,
                Margin = new Padding(0, 9, 0, 0), BackColor = Theme.Surface
            });
            var actions = new FlowLayoutPanel { AutoSize = true, WrapContents = false, BackColor = Theme.Surface, Margin = Padding.Empty };
            int fitIndex = modes.Add(UiText.Get("适应窗口"));
            int actualIndex = modes.Add(UiText.Get("原图像素"));
            modes.Margin = new Padding(0, 0, 10, 0);
            modes.SelectionChanged = delegate(int index)
            {
                fit = index == fitIndex;
                LayoutView();
            };
            modes.SelectedIndex = fitIndex;
            actions.Controls.Add(modes);
            actions.Controls.Add(readout);
            var close = new ThemeButton(UiText.Get("关闭"), ThemeButtonKind.Secondary) { Width = 76, Height = 30, Margin = new Padding(10, 0, 0, 0), TabIndex = 0 };
            close.Click += delegate { Close(); };
            actions.Controls.Add(close);
            head.Controls.Add(title, 0, 0);
            head.Controls.Add(actions, 1, 0);

            host.Controls.Add(view);
            Controls.Add(host);
            Controls.Add(head);
            host.Resize += delegate { LayoutView(); };
            KeyDown += delegate(object sender, KeyEventArgs e) { if (e.KeyCode == Keys.Escape) { e.SuppressKeyPress = true; Close(); } };
            Shown += delegate { modes.Focus(); LayoutView(); };
            FormClosed += delegate { if (returnFocus != null && returnFocus.CanFocus) returnFocus.Focus(); };
            UiDpi.Configure(this);
        }

        /// <summary>打开大图：位图在打开时复制，调用方后续替换预览不影响本窗口。</summary>
        internal static void Open(IWin32Window owner, Bitmap bitmap, string subtitle, Control focusBack)
        {
            if (bitmap == null) return;
            Bitmap copy;
            using (var buffer = new Bitmap(bitmap.Width, bitmap.Height))
            {
                using (Graphics g = Graphics.FromImage(buffer)) g.DrawImage(bitmap, 0, 0);
                copy = new Bitmap(buffer);
            }
            copy.SetResolution(96, 96);
            var window = new ThemeZoomWindow(copy, subtitle, focusBack);
            try { window.ShowDialog(owner); }
            finally { window.Dispose(); copy.Dispose(); }
        }

        private void LayoutView()
        {
            if (source == null) return;
            int viewWidth = Math.Max(40, host.ClientSize.Width - 24);
            int viewHeight = Math.Max(40, host.ClientSize.Height - 24);
            double scale = fit
                ? Math.Min((double)viewWidth / source.Width, (double)viewHeight / source.Height)
                : 1.0;
            scale = Math.Max(0.05, Math.Min(8.0, scale));
            int width = Math.Max(1, (int)Math.Round(source.Width * scale));
            int height = Math.Max(1, (int)Math.Round(source.Height * scale));
            view.Dock = DockStyle.None;
            view.Size = new Size(width, height);
            view.Location = new Point(Math.Max(12, (viewWidth - width) / 2 + 12), Math.Max(12, (viewHeight - height) / 2 + 12));
            host.AutoScroll = width > viewWidth || height > viewHeight;
            if (host.AutoScroll)
            {
                host.AutoScrollMinSize = new Size(width + 24, height + 24);
                view.Location = new Point(Math.Max(12, (host.ClientSize.Width - width) / 2), 12);
            }
            readout.Text = string.Format("{0}%　·　{1} × {2} px", (int)Math.Round(scale * 100),
                source.Width, source.Height);
        }
    }

    /// <summary>深色侧边导航项：编号 + 名称，选中时高亮并带左侧强调条。</summary>
    internal sealed class ThemeNavItem : Control
    {
        private bool hover;
        private bool active;

        internal ThemeNavItem(string badge, string text)
        {
            Badge = UiText.Get(badge);
            OrderKey = text;
            Text = UiText.Get(UiText.IsEnglish && text == "纸张与拼版" ? "纸张" : text);
            Height = 42;
            Width = 180;
            BackColor = Theme.Sidebar;
            ForeColor = Theme.SidebarInk;
            Cursor = Cursors.Hand;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }

        internal string Badge { get; private set; }
        // Persist the original navigation identity across language changes.
        internal string OrderKey { get; private set; }

        internal bool Active
        {
            get { return active; }
            set { if (active != value) { active = value; Invalidate(); } }
        }

        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }

        protected override void OnPaintBackground(PaintEventArgs e) { Theme.ClearRoundedBackground(this, e.Graphics); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Theme.ClearRoundedBackground(this, g);
            if (Width < 2 || Height < 2) return;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var bounds = new Rectangle(0, 0, Width - 1, Height - 1);
            if (active) FillRound(g, Theme.SidebarActive, bounds, UiDpi.Scale(this, 8));
            else if (hover && Enabled) FillRound(g, Theme.SidebarHover, bounds, UiDpi.Scale(this, 8));
            if (active)
                using (var accent = new SolidBrush(Theme.Primary))
                    g.FillRectangle(accent, UiDpi.Scale(this, 4), UiDpi.Scale(this, 11), UiDpi.Scale(this, 3), Math.Max(1, Height - UiDpi.Scale(this, 22)));
            Color badgeInk = !Enabled ? Theme.SidebarMuted : active ? Color.FromArgb(147, 178, 235) : Theme.SidebarMuted;
            Color ink = !Enabled ? Theme.SidebarMuted : active ? Color.White : Theme.SidebarInk;
            using (Font badgeFont = Theme.Bold(9f))
                Theme.DrawText(g, Badge, badgeFont, badgeInk,
                    new Rectangle(UiDpi.Scale(this, UiText.IsEnglish ? 10 : 16), 0, UiDpi.Scale(this, UiText.IsEnglish ? 18 : 24), Height), TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
            using (Font textFont = new Font(Theme.UiFont, UiText.IsEnglish ? 9f : 9.5f, active ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Point))
                Theme.DrawText(g, Text, textFont,
                    ink, new Rectangle(UiDpi.Scale(this, UiText.IsEnglish ? 30 : 44), 0, Math.Max(1, Width - UiDpi.Scale(this, UiText.IsEnglish ? 53 : 70)), Height),
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
            // 纯绘制手柄保留整行鼠标事件，导航点击与拖拽共用同一逻辑项。
            int dot = Math.Max(2, UiDpi.Scale(this, 2));
            int gap = UiDpi.Scale(this, 5);
            int handleLeft = Width - UiDpi.Scale(this, 17);
            int handleTop = (Height - gap * 2 - dot) / 2;
            using (var handle = new SolidBrush(!Enabled ? Theme.SidebarMuted : Color.FromArgb(157, 178, 205)))
                for (int row = 0; row < 3; row++)
                    for (int column = 0; column < 2; column++)
                        g.FillEllipse(handle, handleLeft + column * gap, handleTop + row * gap, dot, dot);
        }

        private static void FillRound(Graphics g, Color color, Rectangle bounds, int radius)
        {
            using (GraphicsPath path = Theme.Round(bounds, radius))
            using (var brush = new SolidBrush(color)) g.FillPath(brush, path);
        }
    }

    /// <summary>深色侧边导航：分组标题、导航项和底部操作按钮。</summary>
    internal sealed partial class ThemeSideNav : Panel
    {
        private readonly List<ThemeNavItem> entries = new List<ThemeNavItem>();
        private readonly Panel header = new Panel { Dock = DockStyle.None, Height = 58, BackColor = Theme.Sidebar };
        private readonly FlowLayoutPanel list = new FlowLayoutPanel
        {
            Dock = DockStyle.None, FlowDirection = FlowDirection.TopDown, WrapContents = false,
            BackColor = Theme.Sidebar, Padding = new Padding(10, 4, 10, 8)
        };
        private readonly FlowLayoutPanel footer = new FlowLayoutPanel
        {
            Dock = DockStyle.None, Height = 92, FlowDirection = FlowDirection.TopDown, WrapContents = false,
            BackColor = Theme.Sidebar, Padding = new Padding(12, 4, 12, 4)
        };
        private int selected = -1;

        internal ThemeSideNav(string caption, string hint)
        {
            Dock = DockStyle.Fill;
            BackColor = Theme.Sidebar;
            header.Controls.Add(new Label
            {
                Text = caption, ForeColor = Color.White, Font = Theme.Bold(10.5f),
                AutoSize = true, Location = new Point(16, 12), BackColor = Theme.Sidebar
            });
            header.Controls.Add(new Label
            {
                Text = hint, ForeColor = Theme.SidebarMuted, Font = Theme.Regular(8f),
                AutoSize = true, Location = new Point(17, 34), BackColor = Theme.Sidebar
            });
            Controls.Add(list);
            Controls.Add(footer);
            Controls.Add(header);
            footer.Name = "navigationFooter";
            footer.Controls.Add(DocumentationCenter.CreateEntry(true));
            footer.Controls.Add(AiCompanionSettingsDialog.CreateEntry(true));
            footer.Controls.Add(UiLanguageMenu.CreateEntry(true));
            Resize += delegate { ResizeItems(); };
            VisibleChanged += delegate { if (Visible) OnResize(EventArgs.Empty); };
            InitializeOrdering();
        }

        internal FlowLayoutPanel Footer { get { return footer; } }
        internal int Count { get { return entries.Count; } }
        internal Action<int> SelectionChanged;

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            // 显式摆放，避免 Dock 顺序在 AutoSize 容器里把底部按钮挤出可视区。
            int headerHeight = UiDpi.Scale(this, 58);
            int footerHeight = UiDpi.Scale(this, 126);
            header.SetBounds(0, 0, Width, headerHeight);
            footer.SetBounds(0, Math.Max(headerHeight, Height - footerHeight), Width, footerHeight);
            list.SetBounds(0, headerHeight, Width, Math.Max(0, Height - headerHeight - footerHeight));
            ResizeItems();
        }

        internal int SelectedIndex
        {
            get { return selected; }
            set { Select(value, true); }
        }

        /// <summary>由页面代码同步选中态时使用：只改高亮，不再回调 SelectionChanged。</summary>
        internal void SelectQuiet(int index)
        {
            if (index < 0 || index >= entries.Count || !entries[index].Enabled || selected == index) return;
            selected = index;
            for (int i = 0; i < entries.Count; i++) entries[i].Active = i == index;
        }

        internal ThemeNavItem AddItem(string badge, string text)
        {
            var item = new ThemeNavItem(badge, text) { Margin = new Padding(0, 2, 0, 2) };
            int index = entries.Count;
            item.Click += delegate { if (OrderingClickAllowed(item)) Select(index, true); };
            entries.Add(item);
            list.Controls.Add(item);
            AttachOrdering(item);
            ResizeItems();
            return item;
        }

        internal void SetItemEnabled(int index, bool enabled)
        {
            if (index < 0 || index >= entries.Count) return;
            entries[index].Enabled = enabled;
            if (!enabled && selected == index) Select(0, true);
        }

        internal bool ItemEnabled(int index)
        {
            return index >= 0 && index < entries.Count && entries[index].Enabled;
        }

        private void Select(int index, bool notify)
        {
            if (index < 0 || index >= entries.Count || !entries[index].Enabled) return;
            selected = index;
            for (int i = 0; i < entries.Count; i++) entries[i].Active = i == index;
            if (notify && SelectionChanged != null) SelectionChanged(index);
        }

        private void ResizeItems()
        {
            int width = Math.Max(UiDpi.Scale(this, 120), list.ClientSize.Width - list.Padding.Horizontal - UiDpi.Scale(this, 4));
            foreach (ThemeNavItem item in entries)
            {
                item.Width = width;
                item.Height = UiDpi.Scale(this, 42);
            }
            foreach (Control control in footer.Controls) control.Width = Math.Max(UiDpi.Scale(this, 120), footer.ClientSize.Width - footer.Padding.Horizontal - UiDpi.Scale(this, 2));
        }
    }
    /// <summary>分段式标签页：顶部胶囊按钮 + 内容区；TabPage 仍由原生 TabControl 承载，只是把标签条裁到可视区外。</summary>
    internal sealed class ThemeTabs : Panel
    {
        internal sealed class PageCollection
        {
            private readonly ThemeTabs owner;
            internal PageCollection(ThemeTabs owner) { this.owner = owner; }
            internal void Add(TabPage page) { owner.AddPage(page); }
            internal int Count { get { return owner.inner.TabPages.Count; } }
            internal TabPage this[int index] { get { return owner.inner.TabPages[index]; } }
        }

        private readonly TabControl inner = new TabControl
        {
            Appearance = TabAppearance.FlatButtons,
            SizeMode = TabSizeMode.Fixed,
            ItemSize = new Size(1, 1),
            Dock = DockStyle.None,
            BackColor = Theme.Surface
        };
        private readonly List<TabPage> pages = new List<TabPage>();
        private readonly List<ThemeButton> buttons = new List<ThemeButton>();
        private readonly FlowLayoutPanel bar = new FlowLayoutPanel
        {
            Dock = DockStyle.Top, Height = 44, WrapContents = false, Padding = new Padding(2, 8, 0, 4),
            BackColor = Theme.Surface
        };
        private readonly Panel host = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Surface };
        private int selected = -1;

        internal ThemeTabs()
        {
            Dock = DockStyle.Fill;
            BackColor = Theme.Surface;
            DoubleBuffered = true;
            host.Controls.Add(inner);
            Controls.Add(host);
            Controls.Add(bar);
            bar.Paint += PaintTabStrip;
            TabPages = new PageCollection(this);
            host.Resize += delegate { LayoutInner(); };
            inner.SelectedIndexChanged += delegate { SyncFromInner(); };
        }

        internal PageCollection TabPages { get; private set; }

        internal int SelectedIndex
        {
            get { return selected; }
            set { Select(value); }
        }

        private void AddPage(TabPage page)
        {
            page.BackColor = Theme.Surface;
            page.Padding = new Padding(2);
            inner.TabPages.Add(page);
            pages.Add(page);
            int index = pages.Count - 1;
            var button = new ThemeButton(page.Text, ThemeButtonKind.Plain) { Height = 34, Margin = new Padding(0, 0, 4, 0) };
            button.Font = new Font(Theme.UiFont, 9f, FontStyle.Regular, GraphicsUnit.Point);
            button.Width = TextRenderer.MeasureText(page.Text, button.Font).Width + 30;
            button.Click += delegate { Select(index); };
            buttons.Add(button);
            bar.Controls.Add(button);
            if (selected < 0) Select(0);
            LayoutInner();
            UpdateButtons();
        }

        private void Select(int index)
        {
            if (index < 0 || index >= pages.Count) return;
            selected = index;
            if (inner.SelectedIndex != index) inner.SelectedIndex = index;
            UpdateButtons();
        }

        private void SyncFromInner()
        {
            if (inner.SelectedIndex >= 0) selected = inner.SelectedIndex;
            UpdateButtons();
        }

        /// <summary>把原生标签条推到可视区上方，内容区正好从按钮栏下方开始。</summary>
        private void LayoutInner()
        {
            if (host.ClientSize.Width <= 0 || host.ClientSize.Height <= 0) return;
            int hidden = inner.DisplayRectangle.Top;
            if (hidden <= 0) hidden = inner.ItemSize.Height + 6;
            inner.Bounds = new Rectangle(0, -hidden, host.ClientSize.Width, host.ClientSize.Height + hidden);
        }

        private void PaintTabStrip(object sender, PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.None;
            using (var pen = new Pen(Theme.Border))
                e.Graphics.DrawLine(pen, 0, bar.Height - 1, bar.Width, bar.Height - 1);
            if (selected >= 0 && selected < buttons.Count)
            {
                ThemeButton button = buttons[selected];
                using (var brush = new SolidBrush(Theme.Primary))
                    e.Graphics.FillRectangle(brush, button.Left + 6, bar.Height - 3, Math.Max(8, button.Width - 12), 2);
            }
        }
        private void UpdateButtons()
        {
            for (int i = 0; i < buttons.Count; i++)
            {
                bool active = i == selected;
                buttons[i].ForeColor = active ? Theme.Primary : Theme.TextSecondary;
                buttons[i].BackColor = Theme.Surface;
                buttons[i].Font = new Font(Theme.UiFont, 9f, active ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Point);
                buttons[i].Invalidate();
            }
        }
    }
    /// <summary>带内边距和选中强调线的列表，用于模板列表。</summary>
    internal sealed class ThemeListBox : ListBox
    {
        private int hoverIndex = -1;

        internal ThemeListBox()
        {
            DrawMode = DrawMode.OwnerDrawFixed;
            ItemHeight = 28;
            BorderStyle = BorderStyle.None;
            BackColor = Theme.Surface;
            ForeColor = Theme.Text;
            IntegralHeight = false;
            DoubleBuffered = true;
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            int index = IndexFromPoint(e.Location);
            if (index != hoverIndex) { hoverIndex = index; Invalidate(); }
            base.OnMouseMove(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            if (hoverIndex != -1) { hoverIndex = -1; Invalidate(); }
            base.OnMouseLeave(e);
        }

        protected override void OnDrawItem(DrawItemEventArgs e)
        {
            if (e.Index < 0) return;
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var row = new Rectangle(e.Bounds.X + 2, e.Bounds.Y + 2, e.Bounds.Width - 6, e.Bounds.Height - 4);
            bool selected = (e.State & DrawItemState.Selected) == DrawItemState.Selected;
            if (selected) Theme.FillRound(g, Theme.PrimarySoft, row, 7);
            else if (e.Index == hoverIndex) Theme.FillRound(g, Theme.SurfaceAlt, row, 7);
            if (selected)
                using (var accent = new SolidBrush(Theme.Primary))
                    g.FillRectangle(accent, row.Left + 4, row.Top + 7, 3, row.Height - 14);
            string text = GetItemText(Items[e.Index]);
            var textBounds = new Rectangle(row.Left + 14, row.Top, row.Width - 20, row.Height);
            using (Font itemFont = selected ? Theme.Bold(9f) : Theme.Regular(9f))
                Theme.DrawText(g, text, itemFont,
                    selected ? Theme.Primary : Theme.Text, textBounds,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
        }
    }
}
