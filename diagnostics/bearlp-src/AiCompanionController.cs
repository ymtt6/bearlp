using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace bearlp
{
    internal sealed class AiCompanionController : IDisposable, IMessageFilter
    {
        private readonly Form owner;
        private readonly Func<CompanionLayout> captureLayout;
        private readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer { Interval = 500 };
        private readonly Random random = new Random();
        private readonly Label bubbleText;
        private readonly List<CompanionMessage> history = new List<CompanionMessage>();
        private readonly CompanionActivitySchedule activitySchedule = new CompanionActivitySchedule();
        private CompanionOptions options;
        private CancellationTokenSource request;
        private DateTime nextChatter, bubbleExpires, changedAt, lastAdvice = DateTime.MinValue;
        private string layoutSignature;
        private bool disposed, arranging, wasEligible, advicePending, chatHiddenForOwner;
        private int requestGeneration, lastSaying = -1;
        private IDisposable guidePause;
        internal BearCompanionControl Pet { get; private set; }
        internal Panel Bubble { get; private set; }
        internal AiCompanionChatDialog Chat { get; private set; }
        internal IList<CompanionMessage> History => history.AsReadOnly();
        internal bool IsBusy => request != null;

        internal AiCompanionController(Form owner, Func<CompanionLayout> captureLayout)
        {
            this.owner = owner ?? throw new ArgumentNullException(nameof(owner));
            this.captureLayout = captureLayout ?? (() => null);
            options = CompanionSettings.Load();
            Pet = new BearCompanionControl { Name = "bearCompanion", Size = new Size(S(72), S(76)),
                AccessibleName = UiText.Get("小熊 AI 伙伴"), AccessibleDescription = UiText.Get("按住鼠标拖动位置，点击打开聊天；右键打开伙伴设置。") };
            Pet.Activated = OpenChat;
            Pet.DragCompleted = RememberPosition;
            Pet.DragMoved = delegate { Bubble.Hide(); };
            var menu = new ContextMenuStrip();
            menu.Items.Add(UiText.Get("和小熊聊天"), null, (s, e) => OpenChat());
            menu.Items.Add(UiText.Get("AI 伙伴设置…"), null, (s, e) => OpenSettings());
            menu.Items.Add(UiText.Get("说一句熊话"), null, (s, e) => SpeakTransient());
            menu.Items.Add(UiText.Get("隐藏小熊"), null, (s, e) => {
                var next = CompanionSettings.Load(); next.Enabled = false;
                try { CompanionSettings.Save(next); } catch { ShowBubble(UiText.Get("暂时无法保存设置，请到 AI 伙伴设置中重试。"), false); }
            });
            Pet.ContextMenuStrip = menu;
            Bubble = new Panel { Name = "companionBubble", BackColor = Theme.PrimarySoft, Visible = false,
                Padding = new Padding(S(12), S(10), S(32), S(10)), TabStop = false,
                AccessibleName = UiText.Get("小熊临时气泡，不进入聊天历史") };
            bubbleText = new Label { Name = "companionBubbleText", Dock = DockStyle.Fill, AutoSize = false,
                Font = Theme.Regular(9), ForeColor = Theme.Text, BackColor = Theme.PrimarySoft, UseMnemonic = false };
            var close = new Label { Name = "dismissCompanionBubble", Text = "×", Font = Theme.Bold(12),
                TextAlign = ContentAlignment.MiddleCenter, Size = new Size(S(26), S(26)), Cursor = Cursors.Hand,
                Anchor = AnchorStyles.Top | AnchorStyles.Right, AccessibleName = UiText.Get("关闭临时气泡"), TabStop = false };
            close.Click += (s, e) => Bubble.Hide();
            Bubble.Controls.Add(bubbleText); Bubble.Controls.Add(close);
            Bubble.SizeChanged += delegate { close.Location = new Point(Bubble.Width - close.Width - S(2), S(2)); };
            Bubble.Paint += (s, e) => { using (var pen = new Pen(Theme.BorderStrong)) e.Graphics.DrawRectangle(pen, 0, 0, Bubble.Width - 1, Bubble.Height - 1); };
            owner.Controls.Add(Bubble); owner.Controls.Add(Pet);
            owner.Resize += OwnerLayout; owner.Layout += OwnerLayout;
            owner.VisibleChanged += OwnerVisibility; owner.Activated += OwnerVisibility;
            owner.Disposed += OwnerDisposed;
            CompanionSettings.Changed += SettingsChanged;
            timer.Tick += Tick;
            nextChatter = DateTime.UtcNow.AddMinutes(options.ChatterMinutes);
            Arrange();
            Application.AddMessageFilter(this);
            timer.Start();
        }

        private int S(int value) { return UiDpi.Scale(owner, value); }
        internal bool CanSpeak => !disposed && options.Enabled && owner.Visible && owner.Enabled &&
            owner.WindowState != FormWindowState.Minimized && Form.ActiveForm == owner &&
            !OnboardingGuide.IsActive(owner) && !Pet.IsDragging && !(Chat?.Visible ?? false);

        // Observe only this application's main window; never consume input or retain key values.
        public bool PreFilterMessage(ref Message message)
        {
            if (disposed || !options.Enabled || !options.ChatterEnabled ||
                (message.Msg != 0x0202 && message.Msg != 0x0101 && message.Msg != 0x020A)) return false;
            try {
                var target = Control.FromChildHandle(message.HWnd);
                if (target == null || target.IsDisposed || target.FindForm() != owner ||
                    target == Pet || Pet.Contains(target) || target == Bubble || Bubble.Contains(target)) return false;
                if (message.Msg == 0x0101) {
                    long key = message.WParam.ToInt64();
                    if (key == 16 || key == 17 || key == 18 || key == 20 || key == 91 || key == 92 || key == 144 || key == 145) return false;
                }
                activitySchedule.Notify(ActivityKind(target), DateTime.UtcNow);
            } catch { /* A destroyed native child must never interrupt the user's operation. */ }
            return false;
        }
        private static string ActivityKind(Control target)
        {
            var button = target as Button;
            if (button != null) {
                string caption = button.Text ?? "";
                if (caption.Contains("保存") || caption.IndexOf("save", StringComparison.OrdinalIgnoreCase) >= 0) return "save";
                if (caption.Contains("撤销") || caption.Contains("重做") || caption.IndexOf("undo", StringComparison.OrdinalIgnoreCase) >= 0 || caption.IndexOf("redo", StringComparison.OrdinalIgnoreCase) >= 0) return "undo";
                if (caption.Contains("插入") || caption.Contains("对齐") || caption.Contains("删除") || caption.IndexOf("insert", StringComparison.OrdinalIgnoreCase) >= 0 || caption.IndexOf("align", StringComparison.OrdinalIgnoreCase) >= 0 || caption.IndexOf("delete", StringComparison.OrdinalIgnoreCase) >= 0) return "edit";
            }
            for (Control current = target; current != null && !(current is Form); current = current.Parent)
                if (current is TextBoxBase || current is NumericUpDown || current is PropertyGrid || current.Name == "genericCanvas") return "edit";
            return "browse";
        }

        private CompanionLayout LayoutSnapshot()
        {
            try { return captureLayout(); } catch { return null; }
        }
        private void OwnerLayout(object sender, EventArgs args) { SyncChatVisibility(); Arrange(); }
        private void OwnerVisibility(object sender, EventArgs args) { SyncChatVisibility(); }
        private void SyncChatVisibility()
        {
            if (disposed || Chat == null || Chat.IsDisposed) return;
            if (!owner.Visible || owner.WindowState == FormWindowState.Minimized) {
                Bubble.Hide();
                if (Chat.Visible) { chatHiddenForOwner = true; Chat.Hide(); CancelRequest(); }
            } else if (chatHiddenForOwner && owner.Enabled && Form.ActiveForm == owner && (!OnboardingGuide.IsActive(owner) || guidePause != null)) {
                chatHiddenForOwner = false; Chat.Show(owner);
            }
        }
        private static string DescribeLayout(CompanionLayout layout)
        {
            try { return layout?.Describe(); } catch { return null; }
        }
        private void OwnerDisposed(object sender, EventArgs args) { Dispose(); }
        private void Arrange()
        {
            if (disposed || arranging || Pet.IsDragging) return;
            arranging = true;
            try {
                Pet.Visible = options.Enabled;
                var size = owner.ClientSize;
                Pet.Location = new Point((int)Math.Round(Math.Max(0, size.Width - Pet.Width) * options.PositionX),
                    (int)Math.Round(Math.Max(0, size.Height - Pet.Height) * options.PositionY));
                if (Pet.Visible && owner.Controls.GetChildIndex(Pet) != 0) Pet.BringToFront();
                if (Bubble.Visible) PositionBubble();
            } finally { arranging = false; }
        }
        private void RememberPosition()
        {
            var next = CompanionSettings.Load();
            next.PositionX = owner.ClientSize.Width <= Pet.Width ? 0 : (double)Pet.Left / (owner.ClientSize.Width - Pet.Width);
            next.PositionY = owner.ClientSize.Height <= Pet.Height ? 0 : (double)Pet.Top / (owner.ClientSize.Height - Pet.Height);
            try { CompanionSettings.Save(next); }
            catch { options.PositionX = next.PositionX; options.PositionY = next.PositionY; }
        }
        private void SettingsChanged(object sender, EventArgs args)
        {
            if (disposed) return;
            var next = CompanionSettings.Load();
            bool differentService = options.OnlineEnabled != next.OnlineEnabled || options.Endpoint != next.Endpoint ||
                options.Model != next.Model || options.ApiKey != next.ApiKey;
            bool requestPolicyChanged = differentService || options.ShareLayout != next.ShareLayout || options.Enabled != next.Enabled;
            if (requestPolicyChanged) CancelRequest();
            if (differentService) { history.Clear(); Chat?.RefreshHistory(); }
            options = next; nextChatter = DateTime.UtcNow.AddMinutes(options.ChatterMinutes);
            activitySchedule.Clear();
            Bubble.Hide(); if (!options.Enabled) Chat?.Close();
            Chat?.UpdateMode(); Arrange();
        }
        private void Tick(object sender, EventArgs args)
        {
            if (disposed) return;
            SyncChatVisibility();
            Arrange();
            bool eligible = CanSpeak;
            var now = DateTime.UtcNow;
            if (!eligible) { Bubble.Hide(); wasEligible = false; advicePending = false; activitySchedule.Clear(); return; }
            if (!wasEligible) { wasEligible = true; nextChatter = now.AddMinutes(options.ChatterMinutes); }
            if (Bubble.Visible && now >= bubbleExpires) Bubble.Hide();
            string activity;
            if (activitySchedule.TryTake(now, options.ChatterEnabled, Bubble.Visible, out activity))
                ShowBubble(AiCompanionKnowledge.ActivitySaying(activity, random.Next(3)), true);
            if (options.ChatterEnabled && now >= nextChatter && !Bubble.Visible) {
                SpeakTransient(); nextChatter = now.AddMinutes(options.ChatterMinutes);
            }
            if (!options.SuggestionsEnabled) { layoutSignature = null; advicePending = false; return; }
            var layout = LayoutSnapshot();
            string signature = DescribeLayout(layout);
            if (signature != layoutSignature) {
                bool hadLayout = layoutSignature != null;
                layoutSignature = signature; changedAt = now; advicePending = hadLayout && signature != null;
            }
            if (advicePending && now - changedAt >= TimeSpan.FromSeconds(1.5) && now - lastAdvice >= TimeSpan.FromSeconds(60) && !Bubble.Visible) {
                advicePending = false;
                string advice = AiCompanionKnowledge.LayoutAdvice(layout);
                if (advice.StartsWith(UiText.IsEnglish ? "Some" : "有", StringComparison.Ordinal) || advice.StartsWith(UiText.IsEnglish ? "Several" : "几段", StringComparison.Ordinal)) {
                    ShowBubble(UiText.Get("熊熊小建议：") + advice, true); lastAdvice = now;
                }
            }
        }
        internal void SpeakTransient()
        {
            if (!CanSpeak) return;
            int index = random.Next(AiCompanionKnowledge.SayingCount - 1);
            if (index >= lastSaying && lastSaying >= 0) index++;
            lastSaying = index;
            ShowBubble(AiCompanionKnowledge.Saying(index), true);
        }
        internal void ShowBubble(string text, bool requireForeground)
        {
            if (disposed || !options.Enabled || (requireForeground && !CanSpeak)) return;
            bubbleText.Text = text;
            int width = Math.Min(S(300), Math.Max(S(150), owner.ClientSize.Width - S(20)));
            var measured = TextRenderer.MeasureText(text, bubbleText.Font, new Size(width - S(44), int.MaxValue), TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
            Bubble.Size = new Size(width, Math.Min(S(190), Math.Max(S(76), measured.Height + S(24))));
            Bubble.Show(); PositionBubble(); Bubble.BringToFront(); Pet.BringToFront();
            var now = DateTime.UtcNow;
            bubbleExpires = now.AddSeconds(6);
            nextChatter = now.AddMinutes(options.ChatterMinutes);
            activitySchedule.ReserveSpeech(now);
        }
        private void PositionBubble()
        {
            int x = Math.Max(S(4), Math.Min(Pet.Right - Bubble.Width, owner.ClientSize.Width - Bubble.Width - S(4)));
            int y = Pet.Top - Bubble.Height - S(6);
            if (y < S(4)) y = Pet.Bottom + S(6);
            Bubble.Location = new Point(x, Math.Max(S(4), Math.Min(y, owner.ClientSize.Height - Bubble.Height - S(4))));
        }
        internal void OpenChat()
        {
            if (disposed) return;
            if (guidePause == null) guidePause = OnboardingGuide.Pause(owner);
            Bubble.Hide();
            chatHiddenForOwner = false;
            if (Chat == null || Chat.IsDisposed) {
                Chat = new AiCompanionChatDialog(this);
                Chat.FormClosed += (s, e) => {
                    CancelRequest(); Chat = null; chatHiddenForOwner = false;
                    var paused = guidePause; guidePause = null; paused?.Dispose();
                };
                Rectangle bounds = owner.RectangleToScreen(owner.ClientRectangle);
                Rectangle area = Screen.FromControl(owner).WorkingArea;
                Chat.Location = new Point(Math.Max(area.Left, Math.Min(bounds.Right - Chat.Width - S(16), area.Right - Chat.Width)),
                    Math.Max(area.Top, Math.Min(bounds.Bottom - Chat.Height - S(80), area.Bottom - Chat.Height)));
                Chat.Show(owner);
            } else { Chat.Show(); Chat.Activate(); }
        }
        internal void OpenSettings()
        {
            if (disposed) return;
            Bubble.Hide(); AiCompanionSettingsDialog.ShowFor(owner);
        }
        internal void ClearHistory()
        {
            CancelRequest(); history.Clear(); Chat?.RefreshHistory();
        }
        internal void CancelRequest()
        {
            requestGeneration++;
            var old = request; request = null;
            if (old != null) old.Cancel();
            if (Chat != null && !Chat.IsDisposed) Chat.SetBusy(false);
        }
        internal async Task SubmitQuestionAsync(string question)
        {
            if (disposed || IsBusy || string.IsNullOrWhiteSpace(question)) return;
            if (question.Length > 2000) return;
            options = CompanionSettings.Load();
            history.Add(new CompanionMessage { Role = "user", Content = question.Trim() });
            while (history.Count > 39) history.RemoveAt(0);
            Chat?.RefreshHistory();
            var layout = LayoutSnapshot();
            if (!options.OnlineEnabled) {
                history.Add(new CompanionMessage { Role = "assistant", Content = UiText.Get("【本地简单问答】\n") + AiCompanionKnowledge.Reply(question, layout) });
                Chat?.RefreshHistory(); return;
            }
            var cancellation = new CancellationTokenSource(); request = cancellation;
            int generation = ++requestGeneration;
            Chat?.SetBusy(true);
            try {
                var conversation = history.Select(m => new CompanionMessage { Role = m.Role, Content = m.Content }).ToList();
                var documents = await Task.Run(() => AiCompanionDocuments.Retrieve(conversation), cancellation.Token);
                if (disposed || generation != requestGeneration) return;
                string answer = await AiCompanionClient.AskWithDocumentsAsync(options.Clone(), conversation,
                    options.ShareLayout ? DescribeLayout(layout) : null, documents, cancellation.Token);
                if (disposed || generation != requestGeneration) return;
                history.Add(new CompanionMessage { Role = "assistant", Content = UiText.Get("【在线 AI】\n") + answer + "\n\n" + AiCompanionDocuments.ReferenceSummary(documents) });
            }
            catch (OperationCanceledException) {
                if (!disposed && generation == requestGeneration) history.Add(new CompanionMessage { Role = "assistant", Content = UiText.Get("本次请求已取消。") });
            }
            catch (Exception) {
                if (!disposed && generation == requestGeneration) history.Add(new CompanionMessage { Role = "assistant", Content =
                    UiText.Get("【在线未成功，改用本地简单问答】\n请检查 AI 接口设置或使用“测试连接”。\n") + AiCompanionKnowledge.Reply(question, layout) });
            }
            finally {
                if (request == cancellation) request = null;
                cancellation.Dispose();
                if (!disposed && generation == requestGeneration) { Chat?.SetBusy(false); Chat?.RefreshHistory(); }
            }
        }
        public void Dispose()
        {
            if (disposed) return;
            disposed = true; CancelRequest(); timer.Stop(); timer.Dispose();
            Application.RemoveMessageFilter(this); activitySchedule.Clear();
            CompanionSettings.Changed -= SettingsChanged;
            owner.Resize -= OwnerLayout; owner.Layout -= OwnerLayout; owner.Disposed -= OwnerDisposed;
            owner.VisibleChanged -= OwnerVisibility; owner.Activated -= OwnerVisibility;
            Chat?.Dispose(); Chat = null; Pet.Dispose(); Bubble.Dispose(); history.Clear();
            var paused = guidePause; guidePause = null; paused?.Dispose();
        }
    }

    // Clock-driven policy is independent of windows and contains no business or keyboard data.
    internal sealed class CompanionActivitySchedule
    {
        private string pending;
        private DateTime lastSeen, due, nextAllowed = DateTime.MinValue;
        internal void Notify(string kind, DateTime now)
        {
            if (now < nextAllowed) { Clear(); return; }
            pending = kind == "edit" || kind == "save" || kind == "undo" ? kind : "browse";
            lastSeen = now; due = now.AddMilliseconds(900);
        }
        internal bool TryTake(DateTime now, bool allowed, bool occupied, out string kind)
        {
            kind = null;
            if (!allowed) { Clear(); return false; }
            if (pending == null) return false;
            if (now - lastSeen > TimeSpan.FromSeconds(5)) { Clear(); return false; }
            if (occupied || now < due || now < nextAllowed) return false;
            kind = pending; Clear(); ReserveSpeech(now); return true;
        }
        internal void Clear() { pending = null; }
        internal void ReserveSpeech(DateTime now)
        {
            DateTime next = now.AddSeconds(20);
            if (next > nextAllowed) nextAllowed = next;
        }
    }

    internal sealed class BearCompanionControl : Control
    {
        private Point pressedScreen, origin;
        private bool pressed, moved, hover;
        internal Action Activated, DragCompleted, DragMoved;
        internal bool IsDragging => pressed && moved;
        internal BearCompanionControl()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent; Cursor = Cursors.Hand; TabStop = true;
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e); e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            var box = new Rectangle(2, 2, Math.Max(1, Width - 4), Math.Max(1, Height - 4));
            using (var brush = new SolidBrush(hover || Focused ? Theme.PrimarySoft : Theme.Surface)) e.Graphics.FillEllipse(brush, box);
            using (var pen = new Pen(hover || Focused ? Theme.Primary : Theme.BorderStrong, 1)) e.Graphics.DrawEllipse(pen, box);
            e.Graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
            e.Graphics.DrawImage(BrandAssets.LogoImage, new Rectangle(7, 6, Math.Max(1, Width - 14), Math.Max(1, Height - 12)));
        }
        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hover = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hover = false; Invalidate(); }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            pressed = true; moved = false; pressedScreen = PointToScreen(e.Location); origin = Location; Capture = true;
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (!pressed || Parent == null) return;
            Point current = PointToScreen(e.Location);
            int dx = current.X - pressedScreen.X, dy = current.Y - pressedScreen.Y;
            if (!moved && Math.Abs(dx) < SystemInformation.DragSize.Width / 2 && Math.Abs(dy) < SystemInformation.DragSize.Height / 2) return;
            moved = true;
            Location = new Point(Math.Max(0, Math.Min(origin.X + dx, Parent.ClientSize.Width - Width)),
                Math.Max(0, Math.Min(origin.Y + dy, Parent.ClientSize.Height - Height)));
            BringToFront(); DragMoved?.Invoke();
        }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button != MouseButtons.Left || !pressed) return;
            bool dragged = moved; pressed = false; Capture = false;
            if (dragged) DragCompleted?.Invoke(); else Activated?.Invoke();
        }
        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            base.OnMouseCaptureChanged(e);
            if (!Capture && pressed) { bool dragged = moved; pressed = false; if (dragged) DragCompleted?.Invoke(); }
        }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Enter || e.KeyCode == Keys.Space) { e.Handled = true; e.SuppressKeyPress = true; Activated?.Invoke(); }
        }
        protected override void Dispose(bool disposing)
        {
            if (disposing) ContextMenuStrip?.Dispose();
            base.Dispose(disposing);
        }
    }
}
