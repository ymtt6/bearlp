using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace bearlp
{
    internal sealed class GuideStep
    {
        internal string Title, Body, ActionText, SecondaryText, AlternateText;
        internal Func<Control[]> Targets;
        internal Func<bool> Complete;
        internal bool WaitForAction;
        internal Action Action, SecondaryAction, AlternateAction;
        internal Action Enter;
    }

    internal static class OnboardingGuide
    {
        internal static bool AutomaticEnabled { get; set; }
        internal static string StorageDirectoryOverride { get; set; }
        private static readonly HashSet<string> sessionSeen = new HashSet<string>(StringComparer.Ordinal);
        private static readonly Dictionary<Form, OnboardingSession> active = new Dictionary<Form, OnboardingSession>();
        private static readonly Dictionary<Form, OnboardingSession> transitions = new Dictionary<Form, OnboardingSession>();
        private static string PreferencePath => Path.Combine(StorageDirectoryOverride ?? BrandCompatibility.UserDataRoot, "onboarding-v1.json");
        private static bool Known(string route) => route == "home" || route == "basic" || route == "remote" || route == "station";

        internal static bool WasSeen(string route)
        {
            if (!Known(route)) return false;
            string key = PreferencePath + "|" + route;
            if (sessionSeen.Contains(key)) return true;
            try {
                if (!File.Exists(PreferencePath) || new FileInfo(PreferencePath).Length > 4096) return false;
                var values = new JavaScriptSerializer().Deserialize<string[]>(File.ReadAllText(PreferencePath, Encoding.UTF8));
                return values != null && values.Contains(route);
            } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException || ex is InvalidOperationException || ex is System.Security.SecurityException) { return false; }
        }

        internal static void MarkSeen(string route)
        {
            if (!Known(route)) return;
            var seen = new[] { "home", "basic", "remote", "station" }.Where(WasSeen).ToList();
            if (!seen.Contains(route)) seen.Add(route);
            sessionSeen.Add(PreferencePath + "|" + route);
            try {
                TemplateExporter.WriteAtomic(PreferencePath, file => File.WriteAllText(file,
                    new JavaScriptSerializer().Serialize(seen.ToArray()), new UTF8Encoding(false)));
            } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException || ex is InvalidOperationException || ex is System.Security.SecurityException) { }
        }

        internal static Control For(Control root, string name)
        {
            if (root == null || root.IsDisposed) return null;
            if (root.Name == name) return root;
            foreach (Control child in root.Controls) { var found = For(child, name); if (found != null) return found; }
            return null;
        }

        internal static OnboardingSession Start(Form owner, string route, IEnumerable<GuideStep> steps)
        {
            OnboardingSession parent;
            if (!transitions.TryGetValue(owner, out parent)) Stop(owner);
            var guide = new OnboardingSession(owner, route, steps.ToArray(), parent);
            active[owner] = guide;
            guide.Refresh();
            return guide;
        }

        internal static IDisposable Pause(Form owner)
        {
            OnboardingSession guide;
            if (owner != null && active.TryGetValue(owner, out guide)) { guide.Pause(); return new PauseLease(guide); }
            return new PauseLease(null);
        }

        private sealed class PauseLease : IDisposable
        {
            private OnboardingSession guide;
            internal PauseLease(OnboardingSession guide) { this.guide = guide; }
            public void Dispose() { var previous = guide; guide = null; previous?.Resume(); }
        }

        internal static void RunAction(Form owner, OnboardingSession parent, Action action)
        {
            if (owner.IsDisposed || !parent.IsActive) return;
            parent.Pause();
            owner.BeginInvoke((Action)(() => {
                if (owner.IsDisposed || !parent.IsActive) return;
                transitions[owner] = parent;
                try { action(); }
                finally {
                    transitions.Remove(owner);
                    OnboardingSession current;
                    if (active.TryGetValue(owner, out current) && current == parent) parent.Resume();
                }
            }));
        }

        internal static void OpenRoute(Form owner, string route)
        {
            OnboardingSession current;
            if (active.TryGetValue(owner, out current)) RunAction(owner, current, () => Replay(owner, route));
            else if (route == "remote") RemotePrintDialog.ShowFor(owner);
            else StationInterfaceSettingsDialog.ShowFor(owner);
        }

        internal static bool HasParentWindow(Form owner)
        { return owner.Owner != null && IsActive(owner.Owner); }

        internal static void Restore(Form owner, OnboardingSession parent)
        { active[owner] = parent; parent.Resume(); }

        internal static void Stop(Form owner)
        {
            OnboardingSession guide;
            if (owner != null && active.TryGetValue(owner, out guide)) guide.Dispose();
        }

        internal static bool IsActive(Form owner)
        {
            OnboardingSession guide;
            return owner != null && active.TryGetValue(owner, out guide) && guide.IsActive;
        }

        internal static void Forget(Form owner, OnboardingSession guide)
        {
            OnboardingSession current;
            if (active.TryGetValue(owner, out current) && current == guide) active.Remove(owner);
        }

        internal static void Offer(Form owner, string route, Action start)
        {
            if (!AutomaticEnabled || WasSeen(route)) return;
            var delay = new Timer { Interval = 600 };
            EventHandler disposed = null;
            disposed = (s, e) => { delay.Dispose(); owner.Disposed -= disposed; };
            owner.Disposed += disposed;
            delay.Tick += (s, e) => {
                if (owner.IsDisposed) return;
                if (!owner.Visible || !owner.Enabled || Form.ActiveForm != owner) return;
                delay.Stop(); delay.Dispose(); owner.Disposed -= disposed;
                if (!WasSeen(route)) start();
            };
            delay.Start();
        }

        internal static Button Entry(string text, string name, Action start)
        {
            var button = new ThemeButton(text, ThemeButtonKind.Ghost) { Name = name, AutoSize = true, Margin = new Padding(6, 0, 0, 4) };
            button.Click += (s, e) => start();
            return button;
        }

        internal static Control Header(string title, Button entry)
        {
            var row = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 2, Margin = new Padding(0, 0, 0, 6) };
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); row.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            row.Controls.Add(new Label { Text = title, AutoSize = true, ForeColor = Theme.Text, Font = Theme.Bold(10), Margin = new Padding(0, 6, 0, 4) }, 0, 0);
            row.Controls.Add(entry, 1, 0); return row;
        }

        internal static void Replay(Form owner, string route)
        {
            if (owner == null || owner.IsDisposed) return;
            var remote = owner as RemotePrintDialog;
            var station = owner as StationInterfaceSettingsDialog;
            var main = owner as MainForm;
            if (route == "remote") {
                if (remote != null) remote.StartGuide(); else RemotePrintDialog.ShowGuided(owner);
            } else if (route == "station") {
                if (station != null) station.StartGuide(); else StationInterfaceSettingsDialog.ShowGuided(owner);
            } else if (main != null) main.StartBasicGuide();
        }
    }

    internal sealed class OnboardingSession : IDisposable, IMessageFilter
    {
        private readonly Form owner;
        private readonly GuideStep[] steps;
        private readonly GuideShade shade;
        private readonly OnboardingCard card;
        private readonly Timer timer;
        private Rectangle lastOwner;
        private Rectangle[] lastHoles = new Rectangle[0];
        private bool disposed, rendering, reviewing;
        private int pauseDepth, reviewLimit;
        private OnboardingSession parent;
        internal int Index { get; private set; }
        internal bool IsActive => !disposed;
        internal bool IsReviewing => reviewing;
        internal bool IsPaused => pauseDepth > 0 || !owner.Visible || !owner.Enabled || owner.WindowState == FormWindowState.Minimized;
        internal string Route { get; private set; }
        internal Form Shade => shade;
        internal Form Card => card;
        internal Action Sync { get; set; }

        internal OnboardingSession(Form owner, string route, GuideStep[] steps, OnboardingSession parent = null)
        {
            this.owner = owner; this.steps = steps; this.parent = parent; Route = route;
            shade = new GuideShade(); card = new OnboardingCard();
            card.FormClosed += OwnerClosed;
            card.Disposed += OwnerClosed;
            shade.Disposed += OwnerClosed;
            card.Next.Click += (s, e) => Next();
            card.Previous.Click += (s, e) => Previous();
            card.Secondary.Click += (s, e) => Run(steps[Index].SecondaryAction);
            card.Alternate.Click += (s, e) => Run(steps[Index].AlternateAction);
            card.Skip.Click += (s, e) => Dispose();
            owner.FormClosed += OwnerClosed;
            owner.Disposed += OwnerClosed;
            owner.VisibleChanged += OwnerVisibility;
            timer = new Timer { Interval = 180 };
            timer.Tick += (s, e) => Refresh();
            Application.AddMessageFilter(this);
            OnboardingGuide.MarkSeen(route);
            BindStep(); timer.Start();
        }

        private void Run(Action action)
        { if (action != null && !disposed) OnboardingGuide.RunAction(owner, this, action); }
        private void OwnerClosed(object sender, EventArgs args) { Dispose(); }
        private void OwnerVisibility(object sender, EventArgs args) { Refresh(); }
        internal void Pause() { if (!disposed) { pauseDepth++; shade.Hide(); card.Hide(); } }
        internal void Resume() { if (!disposed) { if (pauseDepth > 0) pauseDepth--; Refresh(); } }
        internal void Previous()
        {
            if (disposed) return;
            if (Index > 0) {
                if (!reviewing) reviewLimit = Index;
                reviewing = true;
                SetStep(Index - 1);
            } else if (parent != null) {
                var previous = parent; parent = null;
                Dispose(); OnboardingGuide.Restore(owner, previous);
            } else if (OnboardingGuide.HasParentWindow(owner)) owner.Close();
        }
        internal void Next()
        {
            if (disposed) return;
            if (reviewing && Index < reviewLimit) {
                if (Index + 1 == reviewLimit) reviewing = false;
                SetStep(Index + 1); return;
            }
            var step = steps[Index];
            if (step.WaitForAction && !(step.Complete?.Invoke() ?? false)) return;
            if (step.Action != null) Run(step.Action);
            else if (Index + 1 >= steps.Length) Dispose();
            else SetStep(Index + 1);
        }
        internal void SetStep(int index)
        {
            if (disposed || index < 0 || index >= steps.Length || Index == index) return;
            Index = index; steps[Index].Enter?.Invoke(); BindStep(); Refresh();
        }
        private void BindStep()
        {
            var step = steps[Index];
            card.Heading.Text = step.Title; card.Body.Text = step.Body;
            card.Progress.Text = UiText.Get("使用指引  ") + (Index + 1) + " / " + steps.Length;
            card.SetProgress(Index, steps.Length);
            card.Previous.Enabled = Index > 0 || parent != null || OnboardingGuide.HasParentWindow(owner);
            card.Next.Text = step.ActionText ?? (Index == steps.Length - 1 ? UiText.Get("完成并收起") : UiText.Get("下一步 →"));
            card.Next.Enabled = !step.WaitForAction || (reviewing && Index < reviewLimit) || (step.Complete?.Invoke() ?? false);
            card.Status.Text = reviewing ? UiText.Get("正在回看，不会重复执行操作。") : step.WaitForAction ? UiText.Get("请操作高亮区域，小熊会等你完成这一步。") : UiText.Get("慢慢来，随时可以回到上一步。");
            card.Secondary.Text = step.SecondaryText ?? ""; card.Secondary.Visible = step.SecondaryAction != null;
            card.Alternate.Text = step.AlternateText ?? ""; card.Alternate.Visible = step.AlternateAction != null;
            lastOwner = Rectangle.Empty;
        }

        internal void Refresh()
        {
            if (disposed || rendering) return;
            if (owner.IsDisposed || owner.Disposing) { Dispose(); return; }
            if (IsPaused) { shade.Hide(); card.Hide(); return; }
            if (steps.Length == 0) { Dispose(); return; }
            rendering = true;
            try {
                if (!reviewing) {
                    Sync?.Invoke();
                    while (Index < steps.Length - 1 && steps[Index].Complete != null && steps[Index].Complete()) {
                        Index++; steps[Index].Enter?.Invoke(); BindStep();
                    }
                }
                var bounds = owner.RectangleToScreen(owner.ClientRectangle);
                bounds = Rectangle.Intersect(bounds, Screen.FromControl(owner).WorkingArea);
                if (bounds.Width < 160 || bounds.Height < 160) { shade.Hide(); card.Hide(); return; }
                var controls = steps[Index].Targets == null ? new Control[0] : steps[Index].Targets();
                var holes = (controls ?? new Control[0]).Where(c => c != null && !c.IsDisposed && c.Visible)
                    .Select(VisibleRectangle).Where(r => r.Width > 0 && r.Height > 0).ToArray();
                if (holes.Length == 0) {
                    shade.Hide();
                    card.Status.Text = UiText.Get("这一步的操作暂时不在当前页面；你可以回看，或回到对应页面继续。");
                    PositionCard(bounds, holes);
                    if (!card.Visible) card.Show(owner);
                    return;
                }
                card.Status.Text = reviewing ? UiText.Get("正在回看，不会重复执行操作。") : steps[Index].WaitForAction ? UiText.Get("请操作高亮区域，小熊会等你完成这一步。") : UiText.Get("慢慢来，随时可以回到上一步。");
                if (bounds != lastOwner || !holes.SequenceEqual(lastHoles)) {
                    lastOwner = bounds; lastHoles = holes;
                    shade.Bounds = bounds;
                    var region = new Region(new Rectangle(Point.Empty, bounds.Size));
                    foreach (var hole in holes) { var local = hole; local.Offset(-bounds.Left, -bounds.Top); local.Inflate(4, 4); region.Exclude(local); }
                    var old = shade.Region; shade.Region = region; old?.Dispose();
                    PositionCard(bounds, holes);
                }
                if (!shade.Visible) shade.Show(owner);
                if (!card.Visible) card.Show(owner);
                if (owner.OwnedForms.LastOrDefault() != card) card.BringToFront();
            } finally { rendering = false; }
        }

        private static Rectangle VisibleRectangle(Control control)
        {
            Rectangle rectangle = control.RectangleToScreen(control.ClientRectangle);
            for (Control parent = control.Parent; parent != null; parent = parent.Parent)
                rectangle = Rectangle.Intersect(rectangle, parent.RectangleToScreen(parent.ClientRectangle));
            return rectangle;
        }

        private void PositionCard(Rectangle bounds, Rectangle[] holes)
        {
            int pad = UiDpi.Scale(owner, 16);
            int width = Math.Min(UiDpi.Scale(owner, 366), bounds.Width - pad * 2);
            int sideSpace = holes.Length == 0 ? 0 : Math.Max(holes.Min(r => r.Left) - bounds.Left - pad * 2,
                bounds.Right - holes.Max(r => r.Right) - pad * 2);
            if (sideSpace >= UiDpi.Scale(owner, 260)) width = Math.Min(width, sideSpace);
            card.SizeFor(width);
            int height = Math.Min(card.Height, bounds.Height - pad * 2);
            card.ConstrainHeight(height);
            if (holes.Length == 0) {
                card.Bounds = new Rectangle(bounds.Right - width - pad, bounds.Top + Math.Max(pad, (bounds.Height - height) / 2), width, height);
                lastOwner = Rectangle.Empty;
                return;
            }
            var anchor = holes[0];
            var candidates = new[] {
                new Point(anchor.Right + pad, anchor.Top), new Point(anchor.Left - width - pad, anchor.Top),
                new Point(anchor.Left, anchor.Bottom + pad), new Point(anchor.Left, anchor.Top - height - pad),
                new Point(bounds.Right - width - pad, bounds.Top + pad), new Point(bounds.Left + pad, bounds.Bottom - height - pad)
            };
            Rectangle best = Rectangle.Empty; long score = long.MaxValue;
            foreach (var point in candidates) {
                var candidate = new Rectangle(Math.Max(bounds.Left + pad, Math.Min(point.X, bounds.Right - width - pad)),
                    Math.Max(bounds.Top + pad, Math.Min(point.Y, bounds.Bottom - height - pad)), width, height);
                long overlap = 0;
                foreach (var hole in holes) { var hit = Rectangle.Intersect(candidate, hole); overlap += (long)hit.Width * hit.Height; }
                if (overlap < score) { score = overlap; best = candidate; }
            }
            card.Bounds = best;
        }

        public bool PreFilterMessage(ref Message message)
        {
            if (!disposed && message.Msg == 0x100 && (Keys)(int)message.WParam == Keys.Escape &&
                (Form.ActiveForm == owner || Form.ActiveForm == card || Form.ActiveForm == shade)) { Dispose(); return true; }
            return false;
        }
        public void Dispose()
        {
            if (disposed) return;
            disposed = true; timer.Stop(); timer.Dispose(); Application.RemoveMessageFilter(this);
            owner.FormClosed -= OwnerClosed; owner.Disposed -= OwnerClosed; owner.VisibleChanged -= OwnerVisibility;
            OnboardingGuide.Forget(owner, this);
            card.Dispose(); shade.Dispose();
            var previous = parent; parent = null; previous?.Dispose();
        }

        private sealed class GuideShade : Form
        {
            internal GuideShade() { Name = "onboardingShade"; FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false;
                StartPosition = FormStartPosition.Manual; BackColor = Theme.Sidebar; Opacity = 0.30; }
            protected override bool ShowWithoutActivation => true;
            protected override CreateParams CreateParams { get { var value = base.CreateParams; value.ExStyle |= 0x08000000; return value; } }
        }

    }
}
