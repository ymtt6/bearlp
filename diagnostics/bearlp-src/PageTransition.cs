using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace bearlp
{
    /// <summary>A short presentation effect. The real page/model is loaded exactly once.</summary>
    internal sealed class PageTransition : IDisposable, IMessageFilter
    {
        internal const int DurationMilliseconds = 180;
        private const long MaxSnapshotPixels = 4200000;
        private readonly Form owner;
        private readonly Func<bool> motionAllowed;
        private readonly Timer timer = new Timer { Interval = 15 };
        private readonly Stopwatch clock = new Stopwatch();
        private readonly ImageAttributes opacity = new ImageAttributes();
        private readonly ColorMatrix matrix = new ColorMatrix();
        private Bitmap previous, next;
        private TransitionSurface surface;
        private bool disposed, filterInstalled;

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SystemParametersInfo(uint action, uint parameter, out int value, uint flags);

        internal PageTransition(Form owner, Func<bool> motionAllowed = null)
        {
            this.owner = owner ?? throw new ArgumentNullException(nameof(owner));
            this.motionAllowed = motionAllowed ?? SystemMotionAllowed;
            timer.Tick += Advance;
            owner.ClientSizeChanged += OwnerSizeChanged;
            owner.VisibleChanged += OwnerVisibilityChanged;
            owner.Disposed += OwnerDisposed;
        }

        internal bool IsActive { get { return surface != null; } }
        internal bool IsAnimating { get { return timer.Enabled; } }
        internal double Progress { get { return next == null ? 0 : Math.Min(1, clock.Elapsed.TotalMilliseconds / DurationMilliseconds); } }
        internal Control Overlay { get { return surface; } }

        private static bool SystemMotionAllowed()
        {
            int enabled;
            // SPI_GETCLIENTAREAANIMATION: respect the Windows accessibility preference.
            return !SystemInformation.HighContrast && SystemParametersInfo(0x1042, 0, out enabled, 0) && enabled != 0;
        }

        internal bool Begin(Control source)
        {
            if (disposed) return false;
            Bitmap continuation = null;
            if (IsActive && next != null && CanCapture(surface))
            {
                try
                {
                    continuation = NewBitmap(surface.Size);
                    using (var graphics = Graphics.FromImage(continuation)) RenderFrame(graphics, Progress);
                }
                catch (Exception error) when (IsSnapshotError(error)) { continuation?.Dispose(); continuation = null; }
            }
            Cancel();
            if (!owner.Visible || !owner.IsHandleCreated || owner.WindowState == FormWindowState.Minimized ||
                !motionAllowed() || !CanCapture(source)) { continuation?.Dispose(); return false; }
            try
            {
                previous = continuation ?? Capture(source);
                if (disposed) { previous.Dispose(); previous = null; return false; }
                surface = new TransitionSurface(this) { Name = "pageTransitionOverlay", Dock = DockStyle.Fill, Visible = false };
                TransitionSurface created = surface;
                owner.Controls.Add(created);
                if (surface != created || disposed) return false;
                KeepOnTop();
                created.Show();
                if (surface != created || disposed) return false;
                if (surface.Size != previous.Size) { Cancel(); return false; }
                Application.AddMessageFilter(this);
                filterInstalled = true;
                // Paint just this cover, never pump messages while the model is changing.
                surface.Update();
                return true;
            }
            catch (Exception error) when (IsSnapshotError(error)) { Cancel(); return false; }
        }

        internal void Complete(Control target)
        {
            if (!IsActive || disposed) return;
            try
            {
                if (!owner.Visible || !CanCapture(target)) { Cancel(); return; }
                target.PerformLayout();
                if (!IsActive || disposed) return;
                KeepOnTop();
                if (!IsActive || disposed) return;
                Bitmap captured = Capture(target);
                if (!IsActive || disposed) { captured.Dispose(); return; }
                next?.Dispose(); next = captured;
                if (next.Size != previous.Size || surface.Size != previous.Size) { Cancel(); return; }
                clock.Restart();
                timer.Start();
                surface.Invalidate();
            }
            catch (Exception error) when (IsSnapshotError(error)) { Cancel(); }
        }

        private static bool CanCapture(Control control)
        {
            return control != null && !control.IsDisposed && !control.Disposing && control.Visible && control.IsHandleCreated &&
                control.Width > 0 && control.Height > 0 && (long)control.Width * control.Height <= MaxSnapshotPixels;
        }

        private static Bitmap NewBitmap(Size size) { return new Bitmap(size.Width, size.Height, PixelFormat.Format32bppRgb); }

        private static Bitmap Capture(Control page)
        {
            Bitmap image = NewBitmap(page.Size);
            try { page.DrawToBitmap(image, new Rectangle(Point.Empty, image.Size)); return image; }
            catch { image.Dispose(); throw; }
        }

        private static bool IsSnapshotError(Exception error)
        {
            return error is ArgumentException || error is ExternalException || error is InvalidOperationException ||
                error is NotSupportedException || error is OutOfMemoryException;
        }

        internal void KeepOnTop() { if (surface != null && !surface.IsDisposed) surface.BringToFront(); }

        internal void RenderFrame(Graphics graphics, double progress)
        {
            var state = graphics.Save();
            try
            {
                graphics.PageUnit = GraphicsUnit.Pixel;
                if (previous == null) { graphics.Clear(Theme.Background); return; }
                if (next == null)
                {
                    graphics.DrawImage(previous, new Rectangle(Point.Empty, previous.Size), 0, 0,
                        previous.Width, previous.Height, GraphicsUnit.Pixel);
                    return;
                }
                double t = Math.Max(0, Math.Min(1, progress));
                double eased = t * t * (3 - 2 * t);
                graphics.DrawImage(next, new Rectangle(Point.Empty, next.Size), 0, 0,
                    next.Width, next.Height, GraphicsUnit.Pixel);
                if (t >= 1) return;
                matrix.Matrix33 = (float)(1 - eased);
                opacity.SetColorMatrix(matrix);
                graphics.DrawImage(previous, new Rectangle(Point.Empty, previous.Size), 0, 0,
                    previous.Width, previous.Height, GraphicsUnit.Pixel, opacity);
            }
            finally { graphics.Restore(state); }
        }

        private void Advance(object sender, EventArgs args)
        {
            if (owner.IsDisposed || owner.Disposing || !owner.Visible || !IsActive || Progress >= 1) { Cancel(); return; }
            surface.Invalidate();
        }

        public bool PreFilterMessage(ref Message message)
        {
            if (!IsActive || message.Msg < 0x100 || message.Msg > 0x109) return false;
            Control recipient = Control.FromChildHandle(message.HWnd);
            if (recipient == null || (recipient != owner && !owner.Contains(recipient))) return false;
            // Preserve system close; avoid entering/saving/printing while the cover shows a snapshot.
            if ((message.Msg == 0x104 || message.Msg == 0x105) && message.WParam.ToInt32() == (int)Keys.F4) return false;
            if (message.Msg == 0x100 && message.WParam.ToInt32() == (int)Keys.Escape) Cancel();
            return true;
        }

        internal void Cancel()
        {
            if (disposed && surface == null && previous == null && next == null && !filterInstalled) return;
            timer.Stop(); clock.Reset();
            if (filterInstalled) { Application.RemoveMessageFilter(this); filterInstalled = false; }
            TransitionSurface cover = surface; surface = null;
            if (cover != null)
            {
                if (!owner.IsDisposed && !owner.Disposing) owner.Controls.Remove(cover);
                cover.Dispose();
            }
            previous?.Dispose(); previous = null;
            next?.Dispose(); next = null;
        }

        private void OwnerSizeChanged(object sender, EventArgs args) { Cancel(); }
        private void OwnerVisibilityChanged(object sender, EventArgs args) { if (!owner.Visible) Cancel(); }
        private void OwnerDisposed(object sender, EventArgs args) { Dispose(); }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            Cancel();
            owner.ClientSizeChanged -= OwnerSizeChanged;
            owner.VisibleChanged -= OwnerVisibilityChanged;
            owner.Disposed -= OwnerDisposed;
            timer.Dispose(); opacity.Dispose();
        }

        private sealed class TransitionSurface : Control
        {
            private readonly PageTransition transition;
            internal TransitionSurface(PageTransition transition)
            {
                this.transition = transition;
                TabStop = false;
                SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                    ControlStyles.Opaque, true);
            }
            protected override void OnPaintBackground(PaintEventArgs args) { }
            protected override void OnPaint(PaintEventArgs args) { transition.RenderFrame(args.Graphics, transition.Progress); }
        }
    }
}
