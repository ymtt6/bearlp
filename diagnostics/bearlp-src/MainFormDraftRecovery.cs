using System;
using System.Collections.Generic;
using System.IO;
using System.Windows.Forms;

namespace bearlp
{
    public partial class MainForm
    {
        private bool draftRecoveryEnabled, draftClosing, legacyRecovered, draftFailureShown;
        private Timer legacyDraftTimer;
        private string legacyDraftId, legacyDraftFingerprint, legacyInputBaseline, legacyDraftSourceHash;
        internal void InitializeDraftRecovery()
        {
            if (draftRecoveryEnabled) return;
            draftRecoveryEnabled = true;
            legacyDraftTimer = new Timer { Interval = 2000 };
            legacyDraftTimer.Tick += delegate { FlushLegacyDraft(); };
            legacyDraftTimer.Start();
            BindGenericDraftRecovery(); BeginLegacyDraft();
            Shown += delegate {
                BeginInvoke((Action)(() => {
                    if (IsDisposed || Disposing) return;
                    try { if (DraftRecoveryStore.Shared.Discover().Count > 0) ShowDraftRecovery(); }
                    catch (Exception ex) when (DraftIoError(ex)) { ReportDraftError(); }
                }));
            };
            FormClosed += delegate { draftClosing = true; genericEditor?.DiscardCurrentDraft(); ClearLegacyDraft(); };
        }
        private static bool DraftIoError(Exception ex)
        { return ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException || ex is InvalidOperationException || ex is System.Security.SecurityException; }
        private void ReportDraftError()
        {
            if (draftFailureShown) return;
            draftFailureShown = true;
            if (!showingWorkspace && !showingGeneric) SetSubmitStatus(UiText.Get("自动草稿暂时无法保存，请手动保存模板。"), ThemeTone.Warning);
        }
        internal void BindGenericDraftRecovery()
        {
            if (genericEditor == null) return;
            genericEditor.DraftRecoveryRequested = ShowDraftRecovery;
            if (draftRecoveryEnabled) { ClearLegacyDraft(); genericEditor.EnableDraftRecovery(); }
        }
        private Dictionary<string,string> LegacyInputs()
        {
            var result = new Dictionary<string,string>();
            foreach (var entry in new[] { new KeyValuePair<string,TextBox>("code",txtCode), new KeyValuePair<string,TextBox>("pn",txtPn),
                new KeyValuePair<string,TextBox>("mo",txtMo),new KeyValuePair<string,TextBox>("date",txtDate),
                new KeyValuePair<string,TextBox>("qr",txtQrContent),new KeyValuePair<string,TextBox>("sku",txtSku),new KeyValuePair<string,TextBox>("sn",txtSn) })
                if (entry.Value != null) result[entry.Key] = entry.Value.Text;
            return result;
        }
        private string LegacyInputFingerprint()
        { return DraftRecoveryStore.HashText(DraftRecoveryStore.Serializer().Serialize(new { Inputs = LegacyInputs(), Copies = numCopies?.Value, Step = numStep?.Value, Increment = chkIncrement?.Checked })); }
        internal void BeginLegacyDraft()
        {
            if (!draftRecoveryEnabled || showingWorkspace || showingGeneric || _template == null) return;
            ClearLegacyDraft(); genericEditor?.DiscardCurrentDraft(); legacyDraftId = Guid.NewGuid().ToString("N"); legacyDraftFingerprint = null;
            legacyInputBaseline = LegacyInputFingerprint(); legacyDraftSourceHash = DraftRecoveryStore.SourceHash(activeTemplatePath); legacyRecovered = false;
        }
        internal void FlushLegacyDraft()
        {
            if (!draftRecoveryEnabled || draftClosing || _loading || showingWorkspace || showingGeneric || IsDisposed || legacyDraftId == null) return;
            try {
                var xml = DraftSnapshot.Xml(ReadSpec());
                if (!legacyRecovered && xml == savedLayout && LegacyInputFingerprint() == legacyInputBaseline) { ClearLegacyDraft(); return; }
                var snapshot = new DraftSnapshot { Kind="legacy", Title=activeTemplatePath == null ? "未命名模板" : Path.GetFileNameWithoutExtension(activeTemplatePath),
                    SourcePath=activeTemplatePath,SourceHash=legacyDraftSourceHash,TemplateXml=xml, Inputs=LegacyInputs(),
                    Copies=(int)numCopies.Value,Step=(int)numStep.Value,Increment=chkIncrement.Checked };
                string hash=snapshot.Fingerprint(); if(hash==legacyDraftFingerprint)return;
                DraftRecoveryStore.Shared.Save(legacyDraftId,snapshot);legacyDraftFingerprint=hash;
            } catch(Exception ex) when(DraftIoError(ex)) { ReportDraftError(); }
        }
        private void ClearLegacyDraft()
        {
            try { if (draftRecoveryEnabled && legacyDraftId != null) DraftRecoveryStore.Shared.Clear(legacyDraftId); }
            catch(Exception ex) when(DraftIoError(ex)) { ReportDraftError(); }
            legacyDraftFingerprint=null;
        }
        internal void LegacyDraftSaved()
        {
            legacyRecovered=false; legacyDraftFingerprint=null; legacyDraftSourceHash=DraftRecoveryStore.SourceHash(activeTemplatePath); FlushLegacyDraft();
        }
        internal bool CanLeaveLegacyDraft()
        {
            bool unchanged=false;
            try { unchanged=!legacyRecovered && (savedLayout==null || savedLayout==LayoutSnapshot()); } catch(Exception) { }
            if(unchanged)return true;
            var answer=MessageBox.Show(this,UiText.Get("保存当前模板的修改？"),UiText.Get("切换模板"),MessageBoxButtons.YesNoCancel,MessageBoxIcon.Question);
            bool leave=answer==DialogResult.No || (answer==DialogResult.Yes && SaveCurrentTemplate());
            return leave;
        }
        internal void ShowDraftRecovery()
        {
            try {
                var drafts=DraftRecoveryStore.Shared.Discover();
                if(drafts.Count==0){MessageBox.Show(this,UiText.Get("没有可恢复的草稿。正在其它窗口编辑的内容不会列出。"),UiText.Get("自动草稿"),MessageBoxButtons.OK,MessageBoxIcon.Information);return;}
                using(var dialog=new DraftRecoveryDialog(drafts)){
                    if(dialog.ShowDialog(this)!=DialogResult.OK || dialog.Selected==null)return;
                    if(dialog.Discard){DraftRecoveryStore.Shared.DeleteAbandoned(dialog.Selected);return;}
                    RestoreRecoveredDraft(dialog.Selected);
                }
            } catch(Exception ex) when(DraftIoError(ex)){MessageBox.Show(this,UiText.Get("草稿暂时无法读取或恢复，原草稿已保留。"),UiText.Get("自动草稿"),MessageBoxButtons.OK,MessageBoxIcon.Warning);}
        }
        internal bool RestoreRecoveredDraft(DraftSnapshot snapshot)
        {
            var model=snapshot.ReadTemplate();
            // Recovery copies always get a user-owned directory, even when the original
            // directory still exists but belongs to a read-only installed application.
            string directory=DraftRecoveryStore.Shared.RecoveredTemplatesDirectory;
            Directory.CreateDirectory(directory);
            directory=TemplateCatalog.ValidateWorkspaceRoot(directory);
            using(var probe=new FileStream(Path.Combine(directory,".bearlp-recovery-"+Guid.NewGuid().ToString("N")+".tmp"),
                FileMode.CreateNew,FileAccess.ReadWrite,FileShare.None,1,FileOptions.DeleteOnClose))
            { probe.WriteByte(0); probe.Flush(true); }
            if(!CanLeave())return false;
            TemplateCatalog.SetWorkspaceRoot(directory);workspaceDirectory=directory;workspaceOpen=true;
            if(model.GenericLayout!=null)
            {
                ShowGeneric(p=>p.RestoreDraft(snapshot));
                // A newly created editor gets its recovery timer after LoadModel. Persist
                // the replacement now, before deciding whether the abandoned copy can go.
                genericEditor.FlushDraft();
            }
            else {
                ShowLegacyTemplate(model,null);
                _loading=true;
                try{
                    var controls=new Dictionary<string,TextBox>{{"code",txtCode},{"pn",txtPn},{"mo",txtMo},{"date",txtDate},{"qr",txtQrContent},{"sku",txtSku},{"sn",txtSn}};
                    foreach(var pair in snapshot.Inputs)if(controls.ContainsKey(pair.Key) && controls[pair.Key]!=null)controls[pair.Key].Text=pair.Value;
                    numCopies.Value=Math.Max(numCopies.Minimum,Math.Min(numCopies.Maximum,snapshot.Copies));
                    numStep.Value=Math.Max(numStep.Minimum,Math.Min(numStep.Maximum,snapshot.Step));chkIncrement.Checked=snapshot.Increment;
                }finally{_loading=false;}
                legacyRecovered=true;UpdatePreview();FlushLegacyDraft();
                SetSubmitStatus(UiText.Get("已恢复草稿副本，请另存到恢复目录：")+directory+UiText.Get("；尚未打印。"),ThemeTone.Info);
            }
            // Keep the old abandoned draft if its replacement could not be persisted.
            if(draftRecoveryEnabled && ((model.GenericLayout!=null && genericEditor.HasPersistedDraft) || (model.GenericLayout==null && legacyDraftFingerprint!=null)))
                DraftRecoveryStore.Shared.DeleteAbandoned(snapshot);
            return true;
        }
        internal void DisposeDraftRecovery()
        {
            legacyDraftTimer?.Dispose();legacyDraftTimer=null;
            // Disposing alone may follow an error; only FormClosed / explicit leave discards drafts.
        }
    }
}
