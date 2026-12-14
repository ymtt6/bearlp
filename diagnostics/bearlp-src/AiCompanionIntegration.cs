using System;

namespace bearlp
{
    public partial class MainForm
    {
        private AiCompanionController aiCompanion;
        internal void InitializeAiCompanion()
        {
            if (aiCompanion != null || IsDisposed) return;
            aiCompanion = new AiCompanionController(this, CaptureCompanionLayout);
        }
        private CompanionLayout CaptureCompanionLayout()
        {
            if (showingWorkspace) return null;
            if (showingGeneric && genericEditor != null) return genericEditor.CaptureCompanionLayout();
            return _template == null ? null : CompanionLayout.FromSpec(ReadSpec());
        }
    }
    internal sealed partial class GenericEditorPage
    {
        internal CompanionLayout CaptureCompanionLayout() { return CompanionLayout.FromSpec(spec); }
    }
}
