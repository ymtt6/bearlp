using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace bearlp
{
    // Native UI, using the existing shared bear image. No screenshot or AI request is involved.
    internal sealed class OnboardingCard : Form
    {
        private static readonly Color Paper = Color.FromArgb(255, 253, 249);
        internal readonly Label Progress = new Label { AutoSize = false, ForeColor = Theme.TextSecondary };
        internal readonly Label Heading = new Label { AutoSize = false, ForeColor = Theme.Text };
        internal readonly Label Body = new Label { AutoSize = false, ForeColor = Theme.TextSecondary };
        internal readonly Label Status = new Label { AutoSize = false, ForeColor = Theme.TextSecondary };
        internal readonly Button Previous = new ThemeButton(UiText.Get("← 上一步"), ThemeButtonKind.Secondary) { Name = "guidePrevious" };
        internal readonly Button Next = new ThemeButton(UiText.Get("下一步 →"), ThemeButtonKind.Primary) { Name = "guideNext" };
        internal readonly Button Skip = new ThemeButton("×", ThemeButtonKind.Plain) { Name = "guideSkip", AccessibleName = UiText.Get("收起指引") };
        internal readonly Button Secondary = new ThemeButton("", ThemeButtonKind.Ghost) { Name = "guideSecondary" };
        internal readonly Button Alternate = new ThemeButton("", ThemeButtonKind.Ghost) { Name = "guideAlternate" };
        private readonly PictureBox bear = new PictureBox { Name = "guideBear", SizeMode = PictureBoxSizeMode.Zoom,
            Image = BrandAssets.LogoImage, AccessibleName = UiText.Get("陪你学操作的小熊"), TabStop = false };
        private readonly Label greeting = new Label { Text = UiText.Get("小熊带你学"), AutoSize = false, ForeColor = Theme.Primary };
        private readonly StepDots dots = new StepDots { Name = "guideStepDots" };
        private readonly Panel bodyScroll = new Panel { Name = "guideBodyScroll", AutoScroll = true };
        private readonly ToolTip tip = new ToolTip();
        private bool sizing;

        internal OnboardingCard()
        {
            Name = "onboardingCard"; Text = UiText.Get("bearlp · 小熊使用指引");
            FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual; AutoScaleMode = AutoScaleMode.None;
            BackColor = Paper; Font = Theme.Regular(9);
            DoubleBuffered = true;
            Heading.Font = Theme.Bold(13); Body.Font = Theme.Regular(9.5F);
            Progress.Font = Theme.Regular(8.3F); Status.Font = Theme.Regular(8.3F);
            greeting.Font = Theme.Bold(10);
            Skip.Font = Theme.Regular(15); Skip.TabIndex = 5;
            Previous.TabIndex = 0; Next.TabIndex = 1; Secondary.TabIndex = 2; Alternate.TabIndex = 3;
            tip.SetToolTip(Skip, UiText.Get("收起指引（Esc）"));
            Body.UseMnemonic = Heading.UseMnemonic = Status.UseMnemonic = Progress.UseMnemonic = false;
            Body.BackColor = bodyScroll.BackColor = Paper;
            bodyScroll.Controls.Add(Body);
            Controls.AddRange(new Control[] { bear, greeting, Progress, dots, Heading, bodyScroll, Status,
                Secondary, Alternate, Previous, Next, Skip });
            foreach (var button in new[] { Previous, Next, Secondary, Alternate }) {
                button.Font = Theme.Bold(9); button.Padding = Padding.Empty; button.Margin = Padding.Empty;
            }
            SizeChanged += (s, e) => {
                if (Width < 1 || Height < 1) return;
                using (var shape = Theme.Round(new Rectangle(0, 0, Width, Height), S(18))) {
                    var old = Region; Region = new Region(shape); old?.Dispose();
                }
                Invalidate();
            };
        }

        private int S(int value) { return UiDpi.Scale(this, value); }
        protected override bool ShowWithoutActivation => true;
        internal void SetProgress(int index, int count) { dots.Index = index; dots.Count = count; dots.Invalidate(); }
        private int TextHeight(Label label, int width)
        {
            return TextRenderer.MeasureText(label.Text.Length == 0 ? " " : label.Text, label.Font,
                new Size(Math.Max(S(70), width), int.MaxValue), TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix).Height + S(3);
        }
        internal void SizeFor(int width) { LayoutCard(width, int.MaxValue); }
        internal void ConstrainHeight(int height) { LayoutCard(Width, height); }
        private void LayoutCard(int width, int limit)
        {
            if (sizing) return;
            sizing = true;
            try {
                int pad = S(22), inner = width - 2 * pad;
                int headingHeight = TextHeight(Heading, inner), bodyWidth = Math.Max(S(90), inner - SystemInformation.VerticalScrollBarWidth);
                int bodyHeight = TextHeight(Body, bodyWidth), statusHeight = TextHeight(Status, inner);
                bool secondary = !string.IsNullOrEmpty(Secondary.Text), alternate = !string.IsNullOrEmpty(Alternate.Text);
                int options = (secondary ? S(39) : 0) + (alternate ? S(39) : 0);
                int fixedHeight = S(91) + headingHeight + S(10) + S(12) + statusHeight + S(14) + options + S(44) + pad;
                int height = Math.Min(fixedHeight + bodyHeight, limit);
                int bodySpace = Math.Max(S(28), height - fixedHeight);
                ClientSize = new Size(width, height);
                bear.SetBounds(pad, S(17), S(56), S(56));
                greeting.SetBounds(S(92), S(19), Math.Max(S(70), width - S(148)), S(23));
                Progress.SetBounds(S(92), S(43), Math.Max(S(70), width - S(148)), S(21));
                dots.SetBounds(S(92), S(69), Math.Max(S(70), width - S(125)), S(9));
                Skip.SetBounds(width - S(45), S(10), S(32), S(32));
                int y = S(91);
                Heading.SetBounds(pad, y, inner, headingHeight); y += headingHeight + S(10);
                bodyScroll.SetBounds(pad, y, inner, bodySpace);
                Body.SetBounds(0, 0, bodyWidth, bodyHeight);
                y += bodySpace + S(12);
                Status.SetBounds(pad, y, inner, statusHeight); y += statusHeight + S(14);
                if (secondary) { Secondary.SetBounds(pad, y, inner, S(34)); y += S(39); }
                if (alternate) { Alternate.SetBounds(pad, y, inner, S(34)); y += S(39); }
                int previousWidth = S(94), gap = S(10);
                Previous.SetBounds(pad, y, previousWidth, S(40));
                Next.SetBounds(pad + previousWidth + gap, y, inner - previousWidth - gap, S(40));
            } finally { sizing = false; }
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using (var path = Theme.Round(new Rectangle(1, 1, Width - 3, Height - 3), S(18)))
            using (var pen = new Pen(Color.FromArgb(211, 225, 245), Math.Max(1, S(1)))) e.Graphics.DrawPath(pen, path);
            using (var brush = new SolidBrush(Color.FromArgb(236, 244, 255)))
                e.Graphics.FillEllipse(brush, S(16), S(11), S(68), S(68));
            using (var pen = new Pen(Color.FromArgb(233, 238, 245)))
                e.Graphics.DrawLine(pen, S(22), S(83), Width - S(22), S(83));
        }
        protected override void Dispose(bool disposing) { if (disposing) tip.Dispose(); base.Dispose(disposing); }

        private sealed class StepDots : Control
        {
            internal int Index, Count;
            internal StepDots() { DoubleBuffered = true; }
            protected override void OnPaint(PaintEventArgs e)
            {
                base.OnPaint(e); e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                int unit = UiDpi.Scale(this, 5), gap = UiDpi.Scale(this, 5), left = 0;
                for (int index = 0; index < Math.Min(Count, 10); index++) {
                    int width = index == Index ? unit * 3 : unit;
                    using (var brush = new SolidBrush(index == Index ? Theme.Primary : Color.FromArgb(209, 221, 238)))
                    using (var path = Theme.Round(new Rectangle(left, 0, width, unit), Math.Max(1, unit / 2)))
                        e.Graphics.FillPath(brush, path);
                    left += width + gap;
                }
            }
        }
    }
}
