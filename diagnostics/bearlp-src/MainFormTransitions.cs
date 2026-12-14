using System;
using System.Windows.Forms;

namespace bearlp
{
    public partial class MainForm
    {
        private PageTransition pageTransition;

        private Control CurrentPage()
        {
            return showingWorkspace && welcomePage != null ? (Control)welcomePage
                : showingGeneric && genericEditor != null ? (Control)genericEditor : legacyPage;
        }

        private void ChangePage(Action change)
        {
            ChangePage(change, true);
        }

        private void ChangePage(Action change, bool animate)
        {
            if (pageTransition == null) pageTransition = new PageTransition(this);
            PageTransition transition = pageTransition;
            if (animate) transition.Begin(CurrentPage());
            else transition.Cancel();
            if (IsDisposed || Disposing) return;
            bool completed = false;
            SuspendLayout();
            try { change(); completed = true; }
            finally
            {
                if (!IsDisposed && !Disposing) ResumeLayout(true);
                if (completed && !IsDisposed && !Disposing)
                {
                    PerformLayout();
                    transition.KeepOnTop();
                    if (animate) transition.Complete(CurrentPage());
                }
                else transition.Cancel();
            }
        }
    }
}
