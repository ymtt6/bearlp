using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;

namespace bearlp
{
    internal sealed partial class GenericEditorPage
    {
        private Timer draftTimer;
        private string draftId, draftHash, draftInputBaseline, draftSourceHash;
        private bool draftWarningShown;
        private bool restoringDraft;
        internal Action DraftRecoveryRequested { get; set; }
        internal bool HasPersistedDraft { get { return draftHash != null; } }
        internal void DiscardCurrentDraft() { ClearGenericDraft(); }

        internal void EnableDraftRecovery()
        {
            if (draftTimer != null) return;
            draftTimer = new Timer { Interval = 2000 };
            draftTimer.Tick += delegate { FlushDraft(); };
            draftTimer.Start();
            if (spec?.GenericLayout != null && draftId == null) BeginGenericDraft();
        }
        private DraftSnapshot CaptureDraft()
        {
            return new DraftSnapshot { Kind = "generic", Title = spec.GenericLayout.Name,
                SourcePath = path ?? convertedSourcePath, SourceHash = draftSourceHash,
                TemplateXml = DraftSnapshot.Xml(spec), Inputs = new Dictionary<string, string>(values, StringComparer.Ordinal),
                SampleFields = sampleInputs.OrderBy(x => x, StringComparer.Ordinal).ToArray(), Copies = (int)copies.Value };
        }
        private string DraftInputFingerprint()
        {
            return DraftRecoveryStore.HashText(DraftRecoveryStore.Serializer().Serialize(new { Inputs = values,
                Samples = sampleInputs.OrderBy(x => x, StringComparer.Ordinal).ToArray(), Copies = (int)copies.Value }));
        }
        private void BeginGenericDraft()
        {
            ClearGenericDraft(); draftId = Guid.NewGuid().ToString("N"); draftHash = null;
            draftSourceHash = DraftRecoveryStore.SourceHash(path ?? convertedSourcePath);
            draftInputBaseline = DraftInputFingerprint();
        }
        internal void FlushDraft()
        {
            if (draftTimer == null || loading || spec?.GenericLayout == null || draftId == null || IsDisposed || Disposing) return;
            try
            {
                if (!dirty && draftInputBaseline == DraftInputFingerprint()) { if (draftHash != null) ClearGenericDraft(); return; }
                var snapshot = CaptureDraft(); var hash = snapshot.Fingerprint();
                if (hash == draftHash) return;
                DraftRecoveryStore.Shared.Save(draftId, snapshot); draftHash = hash;
            }
            catch (Exception ex) when (ex is System.IO.IOException || ex is UnauthorizedAccessException || ex is InvalidOperationException || ex is ArgumentException)
            {
                if (!draftWarningShown) { draftWarningShown = true; Notice(UiText.Get("自动草稿暂时无法保存，请手动保存模板。") , ThemeTone.Warning); }
            }
        }
        private void ClearGenericDraft()
        {
            try { if (draftTimer != null && draftId != null) DraftRecoveryStore.Shared.Clear(draftId); }
            catch (System.IO.IOException) { } catch (UnauthorizedAccessException) { }
            draftHash = null;
        }
        private void GenericDraftSaved()
        {
            draftSourceHash = DraftRecoveryStore.SourceHash(path);
            if (draftInputBaseline == DraftInputFingerprint()) { ClearGenericDraft(); return; }
            draftHash = null;
            FlushDraft(); // Business values are not part of the saved template.
        }
        internal void RestoreDraft(DraftSnapshot snapshot)
        {
            var recovered = snapshot.ReadTemplate();
            restoringDraft = true;
            try { LoadModel(recovered, null); } finally { restoringDraft = false; }
            values = new Dictionary<string, string>(snapshot.Inputs, StringComparer.Ordinal);
            sampleInputs.Clear(); foreach (var key in snapshot.SampleFields) sampleInputs.Add(key);
            copies.Value = Math.Max(copies.Minimum, Math.Min(copies.Maximum, snapshot.Copies));
            dirty = true; captureFirstDesign = false;
            BuildFields(); RenderPreview(); UpdateTitle();
            Notice(UiText.Get("已恢复草稿副本，请核对后另存到恢复目录：") + TemplateCatalog.Root + UiText.Get("；业务输入已恢复，尚未打印。"), ThemeTone.Info);
            FlushDraft();
        }
    }
}
