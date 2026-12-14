using System;
using System.Windows.Forms;

namespace bearlp
{
    /// <summary>A window-owned popup whose commands run after ToolStrip's close/click dispatch.</summary>
    internal sealed class OwnedMenuLifetime : IDisposable
    {
        private readonly Form owner;
        private readonly Control dispatcher;
        private readonly DispatchMenu popup;
        private bool disposed;
        private bool invocationQueued;
        private bool popupReleased;
        private Action pendingCommand;
        internal bool CommandPending { get; private set; }
        internal ContextMenuStrip Menu { get; private set; }

        internal OwnedMenuLifetime(Form owner)
        {
            if (owner == null) throw new ArgumentNullException(nameof(owner));
            this.owner = owner;
            // This HWND has no owner/parent relationship to the Form or popup. Closing
            // either may destroy its HWND before ToolStrip finishes its current callback.
            dispatcher = new Control();
            IntPtr dispatcherHandle = dispatcher.Handle;
            popup = new DispatchMenu(SchedulePending) { Name = "workspaceDirectoryMenu" };
            Menu = popup;
            owner.FormClosing += OwnerClosing;
            owner.Disposed += OwnerDisposed;
        }

        internal void RunAfterClose(Action command)
        {
            if (command == null) throw new ArgumentNullException(nameof(command));
            if (disposed || CommandPending || owner.IsDisposed || owner.Disposing || !owner.IsHandleCreated) return;
            CommandPending = true;
            pendingCommand = command;
            SchedulePending();
        }

        private void SchedulePending()
        {
            if (popupReleased || invocationQueued || (!disposed && pendingCommand == null)) return;
            invocationQueued = true;
            dispatcher.BeginInvoke((Action)delegate
            {
                invocationQueued = false;
                // A Closed/Click handler can run a nested message loop. Posting alone
                // is insufficient: wait for the enclosing ToolStrip dispatch to return.
                // Its final ExitDispatch will schedule another callback when safe.
                if (popup.DispatchActive) return;
                if (disposed)
                {
                    popupReleased = true;
                    popup.Dispose();
                    dispatcher.Dispose();
                    return;
                }
                Action command = pendingCommand;
                pendingCommand = null;
                CommandPending = false;
                if (owner.IsDisposed || owner.Disposing) return;
                command?.Invoke();
            });
        }

        private void OwnerClosing(object sender, FormClosingEventArgs e)
        {
            if (!disposed && Menu.Visible) Menu.Close(ToolStripDropDownCloseReason.CloseCalled);
        }

        private void OwnerDisposed(object sender, EventArgs e) { Dispose(); }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            CommandPending = false;
            pendingCommand = null;
            owner.FormClosing -= OwnerClosing;
            owner.Disposed -= OwnerDisposed;
            ContextMenuStrip menu = Menu;
            Menu = null;
            if (ReferenceEquals(owner.ContextMenuStrip, menu)) owner.ContextMenuStrip = null;
            if (menu.Visible) menu.Close(ToolStripDropDownCloseReason.CloseCalled);
            // OnClosed can run with IsHandleCreated=false while ToolStrip still needs
            // to recreate/reparent its HWND. Never dispose synchronously in that case.
            SchedulePending();
        }

        private sealed class DispatchMenu : ContextMenuStrip
        {
            private readonly Action dispatchCompleted;
            private int dispatchDepth;
            internal bool DispatchActive { get { return dispatchDepth != 0; } }

            internal DispatchMenu(Action dispatchCompleted)
            {
                this.dispatchCompleted = dispatchCompleted;
            }

            private void ExitDispatch()
            {
                if (--dispatchDepth == 0) dispatchCompleted?.Invoke();
            }

            protected override void WndProc(ref Message message)
            {
                dispatchDepth++;
                try { base.WndProc(ref message); }
                finally { ExitDispatch(); }
            }

            protected override bool ProcessDialogKey(Keys keyData)
            {
                dispatchDepth++;
                try { return base.ProcessDialogKey(keyData); }
                finally { ExitDispatch(); }
            }

            protected override void OnItemClicked(ToolStripItemClickedEventArgs e)
            {
                dispatchDepth++;
                try { base.OnItemClicked(e); }
                finally { ExitDispatch(); }
            }

            protected override void SetVisibleCore(bool visible)
            {
                dispatchDepth++;
                try { base.SetVisibleCore(visible); }
                finally { ExitDispatch(); }
            }
        }
    }
}
