using System;
using System.ComponentModel;
using System.Drawing;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace bearlp
{
    // Keep the standard PropertyGrid editor and its validation/commit/undo path.
    internal sealed class NumericPropertyGrid : PropertyGrid
    {
        private TextBoxBase edit;
        private StepButtons buttons;
        private EditKeys editKeys;
        private bool adjusting;
        private bool stepAccepted;
        private bool layingOut;
        private int fullEditWidth, lastEditWidth = -1;

        protected override void OnCreateControl()
        {
            base.OnCreateControl();
            AttachEditor(this);
        }

        private void AttachEditor(Control parent)
        {
            foreach (Control child in parent.Controls)
            {
                var text = child as TextBoxBase;
                if (text != null && edit == null)
                {
                    edit = text;
                    buttons = new StepButtons(this) { Name = "numericStepButtons" };
                    // A sibling survives the native editor's brief hide/show during commit.
                    edit.Parent.Controls.Add(buttons);
                    edit.VisibleChanged += EditorChanged;
                    edit.SizeChanged += EditorChanged;
                    edit.LocationChanged += EditorChanged;
                    edit.GotFocus += EditorChanged;
                    edit.HandleCreated += EditorHandleCreated;
                    edit.HandleDestroyed += delegate { editKeys?.ReleaseHandle(); };
                    if (edit.IsHandleCreated) HookKeys();
                    UpdateButtons();
                    return;
                }
                AttachEditor(child);
                if (edit != null) return;
            }
        }

        private void EditorHandleCreated(object sender, EventArgs e) { HookKeys(); UpdateButtons(); }
        private void HookKeys()
        {
            editKeys?.ReleaseHandle();
            editKeys = new EditKeys(this);
            editKeys.AssignHandle(edit.Handle);
        }
        private void EditorChanged(object sender, EventArgs e)
        {
            UpdateButtons();
            // Native PropertyGrid brings its editor forward after laying it out.
            if (!adjusting && IsHandleCreated && !IsDisposed)
                BeginInvoke((Action)(() => { if (!IsDisposed) UpdateButtons(); }));
        }

        protected override void OnSelectedGridItemChanged(SelectedGridItemChangedEventArgs e)
        {
            if (!adjusting) buttons?.Stop();
            base.OnSelectedGridItemChanged(e);
            UpdateButtons();
        }
        protected override void OnSelectedObjectsChanged(EventArgs e)
        {
            buttons?.Stop();
            base.OnSelectedObjectsChanged(e);
            UpdateButtons();
        }

        private PropertyDescriptor NumericProperty()
        {
            var property = SelectedGridItem?.PropertyDescriptor;
            if (SelectedObjects.Length != 1 || property == null || property.IsReadOnly) return null;
            Type type = property.PropertyType;
            return type == typeof(double) || type == typeof(float) || type == typeof(decimal) ||
                type == typeof(int) || type == typeof(long) || type == typeof(short) || type == typeof(byte)
                ? property : null;
        }

        private void UpdateButtons()
        {
            if (adjusting || layingOut || edit == null || buttons == null || edit.IsDisposed) return;
            bool visible = edit.Visible && !edit.ReadOnly && NumericProperty() != null;
            buttons.Visible = visible;
            if (!visible) buttons.Stop();
            int width = UiDpi.Scale(this, 18);
            if (edit.Width != lastEditWidth) fullEditWidth = edit.Width;
            layingOut = true;
            try
            {
                // Reserve real space, so native text painting cannot cover the arrow buttons.
                lastEditWidth = Math.Max(1, fullEditWidth - (visible ? width : 0));
                edit.Width = lastEditWidth;
                buttons.SetBounds(edit.Right, edit.Top + 1, width, Math.Max(1, edit.Height - 2));
                buttons.BringToFront();
            }
            finally { layingOut = false; }
        }

        private bool Step(int direction, bool large)
        {
            stepAccepted = false;
            var property = NumericProperty();
            if (adjusting || property == null || edit == null || !edit.Visible || edit.ReadOnly) return false;
            adjusting = true;
            try
            {
                // Parse the pending text, so typing a value and then clicking an arrow never loses the edit.
                object parsed = property.Converter.ConvertFromString(null, CultureInfo.CurrentCulture, edit.Text);
                decimal value = Convert.ToDecimal(parsed, CultureInfo.CurrentCulture);
                bool fractional = property.PropertyType == typeof(double) || property.PropertyType == typeof(float) || property.PropertyType == typeof(decimal);
                decimal next = checked(value + direction * (fractional ? 0.01m : 1m) * (large ? 10 : 1));
                object converted = Convert.ChangeType(next, property.PropertyType, CultureInfo.CurrentCulture);
                string text = property.Converter.ConvertToString(null, CultureInfo.CurrentCulture, converted);
                edit.Text = text;
                // The native editor handles conversion, setter validation and PropertyValueChanged.
                SendMessage(edit.Handle, 0x100, (IntPtr)Keys.Enter, IntPtr.Zero);
                stepAccepted = SelectedGridItem?.PropertyDescriptor?.Name == property.Name && Equals(SelectedGridItem.Value, converted);
                return true;
            }
            catch (Exception ex) when (ex is FormatException || ex is OverflowException || ex is ArgumentException || ex is NotSupportedException)
            {
                // Invalid pending text stays available for correction or Escape; do not invent a value.
                System.Media.SystemSounds.Beep.Play();
                buttons.Stop();
                return true;
            }
            finally { adjusting = false; UpdateButtons(); }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                buttons?.Stop();
                editKeys?.ReleaseHandle();
            }
            base.Dispose(disposing);
        }

        [DllImport("user32.dll")]
        private static extern IntPtr SendMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam);

        private sealed class EditKeys : NativeWindow
        {
            private readonly NumericPropertyGrid owner;
            internal EditKeys(NumericPropertyGrid owner) { this.owner = owner; }
            protected override void WndProc(ref Message m)
            {
                if (m.Msg == 0x100 && (Control.ModifierKeys & (Keys.Control | Keys.Alt)) == 0)
                {
                    Keys key = (Keys)m.WParam.ToInt32();
                    if ((key == Keys.Up || key == Keys.Down) && owner.Step(key == Keys.Up ? 1 : -1, (Control.ModifierKeys & Keys.Shift) != 0))
                        return;
                }
                base.WndProc(ref m);
            }
        }

        private sealed class StepButtons : Control
        {
            private readonly NumericPropertyGrid owner;
            private readonly Timer repeat = new Timer();
            private int direction;
            private bool pointerInside;
            internal StepButtons(NumericPropertyGrid owner)
            {
                this.owner = owner;
                SetStyle(ControlStyles.Selectable, false);
                SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
                TabStop = false;
                AccessibleName = UiText.Get("数值微调：上增加，下减少，Shift十倍");
                AccessibleRole = AccessibleRole.SpinButton;
                repeat.Tick += delegate {
                    if (Capture && direction != 0 && pointerInside)
                    {
                        if (ApplyStep(direction)) { repeat.Interval = 75; repeat.Start(); }
                    }
                    else if (!Capture || direction == 0) Stop();
                };
            }
            private bool ApplyStep(int requested)
            {
                owner.Step(requested, (ModifierKeys & Keys.Shift) != 0);
                // PropertyGrid releases mouse capture when committing. Resume only after an accepted edit.
                if (!owner.stepAccepted || !Visible) { Stop(); return false; }
                direction = requested;
                Capture = true;
                Invalidate();
                return true;
            }
            internal void Stop() { repeat.Stop(); direction = 0; Capture = false; Invalidate(); }
            protected override void OnMouseDown(MouseEventArgs e)
            {
                base.OnMouseDown(e);
                if (e.Button != MouseButtons.Left) return;
                pointerInside = ClientRectangle.Contains(e.Location);
                if (ApplyStep(e.Y < Height / 2 ? 1 : -1)) { repeat.Interval = 400; repeat.Start(); }
                Invalidate();
            }
            protected override void OnMouseMove(MouseEventArgs e)
            {
                pointerInside = ClientRectangle.Contains(e.Location);
                base.OnMouseMove(e);
            }
            protected override void OnMouseUp(MouseEventArgs e) { Stop(); base.OnMouseUp(e); }
            protected override void OnMouseCaptureChanged(EventArgs e)
            {
                if (!Capture) { repeat.Stop(); direction = 0; Invalidate(); }
                base.OnMouseCaptureChanged(e);
            }
            protected override void OnPaint(PaintEventArgs e)
            {
                int half = Height / 2;
                ControlPaint.DrawScrollButton(e.Graphics, new Rectangle(0, 0, Width, half), ScrollButton.Up,
                    direction > 0 ? ButtonState.Pushed : ButtonState.Normal);
                ControlPaint.DrawScrollButton(e.Graphics, new Rectangle(0, half, Width, Height - half), ScrollButton.Down,
                    direction < 0 ? ButtonState.Pushed : ButtonState.Normal);
            }
            protected override void Dispose(bool disposing)
            {
                if (disposing) repeat.Dispose();
                base.Dispose(disposing);
            }
        }
    }
}
