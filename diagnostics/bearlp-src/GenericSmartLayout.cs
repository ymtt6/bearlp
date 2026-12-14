using System;
using System.Drawing;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace bearlp
{
    internal sealed partial class GenericEditorPage
    {
        private Button smartLayoutButton;
        private bool smartLayoutBusy;

        // Work only on a frozen copy. An edit, template switch or closed window
        // while the worker runs invalidates the result rather than losing edits.
        private async void RunSmartLayout()
        {
            if (smartLayoutBusy || spec?.GenericLayout == null || IsDisposed || Disposing) return;
            if (!Validate()) return;
            Bitmap image = null;
            try
            {
                var original = spec;
                string revision = DraftSnapshot.Xml(original);
                string inputRevision = DraftInputFingerprint();
                var frozen = original.Clone();
                bool sample;
                var data = Data(true, out sample).Clone();
                int count = Math.Min((int)copies.Value, Math.Max(1, frozen.LabelsAcross));
                smartLayoutBusy = true;
                smartLayoutButton.Enabled = false;
                Notice(UiText.Get("正在分析内容关系并调整布局…"), ThemeTone.Info);
                LabelRenderer.PageInfo rendered = null;
                var result = await Task.Run(() =>
                {
                    var candidate = SmartLayoutEngine.Create(frozen, data);
                    if (candidate.Changed && candidate.Template != null)
                    {
                        var first = PrintService.BuildPages(candidate.Template,
                            PrintService.BuildBatch(data, count, 0))[0];
                        image = LabelRenderer.RenderPageBitmap(candidate.Template, first,
                            candidate.Template.PreviewDpi, out rendered, false);
                    }
                    return candidate;
                });
                if (IsDisposed || Disposing) return;
                if (!ReferenceEquals(spec, original) || DraftSnapshot.Xml(spec) != revision ||
                    DraftInputFingerprint() != inputRevision)
                {
                    Notice(UiText.Get("模板或输入已变化，本次排版未应用；可再次点击智能排版。"), ThemeTone.Info);
                    return;
                }
                if (!result.Changed || result.Template == null || image == null)
                {
                    Notice(UiText.Get(result.Message) ?? UiText.Get("当前布局无需调整。"), ThemeTone.Info);
                    return;
                }

                // The candidate, including its preview, has succeeded in full.
                // Field bindings and order are unchanged, so preserve input controls.
                string primary = Selected?.Id;
                bool previousDirty = dirty;
                try
                {
                    spec = result.Template;
                    dirty = true;
                    paper.SelectedObject = new PaperProperties(spec);
                    RefreshObjects(Math.Max(0, Array.FindIndex(spec.GenericLayout.Objects, o => o.Id == primary)));
                    RefreshImportNotice(); UpdateReadout(); RefreshTargetSummary(); UpdateTitle();
                }
                catch
                {
                    spec = original;
                    dirty = previousDirty;
                    paper.SelectedObject = new PaperProperties(original);
                    RefreshObjects(Math.Max(0, Array.FindIndex(original.GenericLayout.Objects, o => o.Id == primary)));
                    RefreshImportNotice(); UpdateTitle();
                    throw;
                }
                editHistory.Record(spec);
                ReplacePreview(image, rendered);
                image = null;
                UpdatePreviewMeta();
                string note = rendered.Cells.Select(cell => cell.Note).FirstOrDefault(n => !string.IsNullOrEmpty(n));
                SetPreviewPlaceholder(note ?? (sample ? UiText.Get("智能排版预览 · 含设计样值") : UiText.Get("智能排版预览")),
                    note == null ? ThemeTone.Success : ThemeTone.Warning);
                Notice(UiText.Get("智能排版完成 · ") + UiText.Get(result.LayoutName) + UiText.Get("。可撤销恢复，保存后写入模板。"), ThemeTone.Success);
            }
            catch (Exception ex)
            {
                if (!IsDisposed && !Disposing)
                    Notice(UiText.Get("本次智能排版未完成：") + UiText.Get(ex.Message), ThemeTone.Warning);
            }
            finally
            {
                image?.Dispose();
                smartLayoutBusy = false;
                if (!IsDisposed && !Disposing && smartLayoutButton != null && !smartLayoutButton.IsDisposed)
                    smartLayoutButton.Enabled = true;
            }
        }
    }
}
