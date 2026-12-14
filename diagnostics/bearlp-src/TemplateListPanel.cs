using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace bearlp
{
    internal sealed class TemplateListPanel : ThemeCard
    {
        private readonly Action<string> openTemplate;
        private readonly Action<string> afterDelete;
        private readonly Button remove = new ThemeButton(UiText.Get("删除"), ThemeButtonKind.Danger) {
            Name = "deleteTemplate", Dock = DockStyle.Right, Width = 62, Height = 28, Enabled = false, Margin = new Padding(6, 2, 0, 2) };
        private readonly Button rename = new ThemeButton(UiText.Get("重命名")) {
            Name = "renameTemplate", Dock = DockStyle.Right, Width = 78, Height = 28, Enabled = false, Margin = new Padding(6, 2, 0, 2) };
        private readonly ListBox files = new ThemeListBox {
            Name = "templateFileList", Dock = DockStyle.Fill, HorizontalScrollbar = true
        };
        private readonly Label location = new Label {
            Dock = DockStyle.Fill, AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft,
            ForeColor = Theme.TextMuted, Font = Theme.Regular(8.25F)
        };
        private string activePath;
        private bool updating;
        private bool openingSelection;
        private bool renaming;
        private readonly ToolTip pathTip = new ToolTip();
        internal Action<string, string> TemplateRenamed { get; set; }

        private static string Shorten(string text, int max)
        {
            if (string.IsNullOrEmpty(text) || text.Length <= max) return text;
            return "…" + text.Substring(text.Length - (max - 1));
        }

        internal TemplateListPanel(Action<string> openTemplate, Action<string> afterDelete = null) : base(UiText.Get("模板列表"))
        {
            this.openTemplate = openTemplate;
            this.afterDelete = afterDelete;
            Name = "templateListPanel";
            Height = 240;
            Padding = new Padding(12, 20, 12, 12);
            var refresh = new ThemeButton(UiText.Get("刷新"), ThemeButtonKind.Secondary) {
                Name = "refreshTemplateList", Dock = DockStyle.Right, Width = 62, Height = 28, Margin = new Padding(6, 2, 0, 2) };
            var header = new Panel { Dock = DockStyle.Top, Height = 62 };
            var actions = new Panel { Dock = DockStyle.Bottom, Height = 32 };
            header.Controls.Add(location);
            actions.Controls.Add(rename);
            actions.Controls.Add(remove);
            actions.Controls.Add(refresh);
            header.Controls.Add(actions);
            Controls.Add(files);
            Controls.Add(header);
            refresh.Click += delegate { Reload(); };
            remove.Click += delegate { DeleteSelected(); };
            rename.Click += delegate { RenameSelected(); };
            files.KeyDown += (sender, args) => {
                if (args.KeyCode != Keys.F2) return;
                args.Handled = true;
                args.SuppressKeyPress = true;
                RenameSelected();
            };
            files.SelectedIndexChanged += delegate {
                UpdateDeleteButton();
                if (updating || openingSelection || renaming || !(files.SelectedItem is TemplateFile selected) || SamePath(selected.Path, activePath)) return;
                // A cancelled template switch leaves the previous document active.
                string previousPath = activePath;
                int previousTop = files.Items.Count == 0 ? 0 : files.TopIndex;
                openingSelection = true;
                UpdateDeleteButton();
                try { openTemplate(selected.Path); }
                finally {
                    openingSelection = false;
                    if (!IsDisposed && !Disposing && !files.IsDisposed) {
                        SelectActiveFile();
                        if (SamePath(previousPath, activePath) && files.Items.Count > 0 && files.TopIndex != previousTop)
                            files.TopIndex = Math.Min(previousTop, files.Items.Count - 1);
                    }
                }
            };
        }

        internal void SetCurrentTemplate(string path)
        {
            activePath = path == null ? null : Path.GetFullPath(path);
            if (renaming) return;
            Reload();
        }

        internal void Reload()
        {
            if (IsDisposed || Disposing || files.IsDisposed) return;
            string[] paths;
            try {
                paths = TemplateCatalog.ListFiles();
                location.Text = Shorten(paths.Length == 0 ? UiText.Get("暂无模板 · ") + TemplateCatalog.Root
                    : paths.Length + UiText.Get(" 个模板 · ") + TemplateCatalog.Root, 58);
            }
            catch (Exception ex) {
                paths = Array.Empty<string>();
                location.Text = Shorten(UiText.Get("无法读取模板目录 · ") + UiText.Get(ex.Message), 58);
            }
            if (pathTip != null) pathTip.SetToolTip(location, TemplateCatalog.Root);
            var previousItems = files.Items.Cast<TemplateFile>().ToArray();
            bool unchanged = previousItems.Length == paths.Length && previousItems.Select((item, index) =>
                string.Equals(item.Path, paths[index], StringComparison.Ordinal)).All(same => same);
            if (unchanged) { SelectActiveFile(); return; }
            // Reuse entries that survived a real directory change; unchanged refreshes never reset the native list.
            TemplateFile[] items = paths.Select(path => previousItems.FirstOrDefault(previous =>
                string.Equals(previous.Path, path, StringComparison.Ordinal)) ?? new TemplateFile(path)).ToArray();
            int top = files.Items.Count == 0 ? 0 : files.TopIndex;
            string topPath = top >= 0 && top < previousItems.Length ? previousItems[top].Path : null;
            bool wasUpdating = updating;
            updating = true;
            files.BeginUpdate();
            try {
                files.Items.Clear();
                files.Items.AddRange(items);
                SelectActiveFile();
                if (items.Length > 0) {
                    int keptTop = Array.FindIndex(items, item => SamePath(item.Path, topPath));
                    files.TopIndex = keptTop >= 0 ? keptTop : Math.Min(top, items.Length - 1);
                }
            }
            finally { files.EndUpdate(); updating = wasUpdating; UpdateDeleteButton(); }
        }

        private void UpdateDeleteButton()
        {
            bool enabled = files.SelectedItem is TemplateFile && !renaming && !openingSelection;
            remove.Enabled = enabled;
            rename.Enabled = enabled;
        }

        private void RenameSelected()
        {
            if (renaming || openingSelection || !(files.SelectedItem is TemplateFile selected)) return;
            string oldPath = selected.Path;
            string restriction = TemplateCatalog.RenameRestriction(selected.ToString());
            if (restriction != null) {
                MessageBox.Show(this, UiText.Get(restriction), UiText.Get("保留现场模板"), MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            using (var dialog = Dialog(UiText.Get("重命名模板"), 520, 220)) {
                dialog.Name = "renameTemplateDialog";
                var code = new TextBox { Name = "renameTemplateCode", Dock = DockStyle.Top, Text = selected.ToString() };
                var label = new Label { Text = UiText.Get("新的模板名称（XML 文件名，不含扩展名）"), Dock = DockStyle.Top, Height = 26 };
                var hint = new Label { Text = UiText.Get("新名称同时是 API 模板编码；调用此模板的接口需改用新编码。"), Dock = DockStyle.Top, Height = 48, Padding = new Padding(0, 10, 0, 0), ForeColor = Theme.TextSecondary };
                var error = new Label { Name = "renameTemplateError", Dock = DockStyle.Fill, ForeColor = Theme.Danger };
                var panel = new Panel { Dock = DockStyle.Fill };
                panel.Controls.Add(error);
                panel.Controls.Add(hint);
                panel.Controls.Add(code);
                panel.Controls.Add(label);
                var ok = AddDialogControls(dialog, panel, UiText.Get("重命名"));
                ok.Name = "confirmTemplateRename";
                ((Control)dialog.CancelButton).Name = "cancelTemplateRename";
                ok.DialogResult = DialogResult.None;
                ok.Click += delegate {
                    try {
                        RenameTemplateFile(oldPath, code.Text);
                        dialog.DialogResult = DialogResult.OK;
                    }
                    catch (Exception ex) {
                        error.Text = UiText.Get(ex.Message);
                        code.Focus();
                        code.SelectAll();
                    }
                };
                code.TextChanged += delegate { error.Text = ""; };
                dialog.Shown += delegate { code.Focus(); code.SelectAll(); };
                dialog.ShowDialog(this);
            }
        }

        internal string RenameTemplateFile(string oldPath, string newCode)
        {
            if (IsDisposed || Disposing) throw new ObjectDisposedException(Name);
            if (renaming || openingSelection) throw new InvalidOperationException(UiText.Get("正在切换模板，请稍后重试。"));
            string before = activePath;
            string renamed;
            renaming = true;
            UpdateDeleteButton();
            try { renamed = TemplateCatalog.RenameTemplate(oldPath, newCode, TemplateRenamed); }
            catch {
                activePath = before;
                if (!IsDisposed && !Disposing) Reload();
                throw;
            }
            finally { renaming = false; if (!IsDisposed && !Disposing) UpdateDeleteButton(); }
            activePath = SamePath(before, oldPath) ? renamed : before;
            Reload();
            return renamed;
        }

        private void DeleteSelected()
        {
            if (!(files.SelectedItem is TemplateFile selected)) return;
            string code = selected.ToString();
            string restriction = TemplateCatalog.DeleteRestriction(code);
            if (restriction != null) {
                MessageBox.Show(this, UiText.Get(restriction), UiText.Get("保留现场模板"), MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            if (MessageBox.Show(this, UiText.Get("将模板「") + code + UiText.Get("」移入回收区？\n\n删除后，当前目录将不再显示它，使用该文件的打印调用也将找不到模板。回收区保留的是已保存的 XML，不包含未保存的修改。"),
                UiText.Get("删除模板"), MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            string destination;
            try { destination = TemplateCatalog.MoveToRecovery(selected.Path); }
            catch (Exception ex) {
                Reload();
                MessageBox.Show(this, UiText.Get(ex.Message), UiText.Get("未删除模板"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            if (SamePath(selected.Path, activePath)) activePath = null;
            Reload();
            var owner = FindForm();
            afterDelete?.Invoke(selected.Path);
            MessageBox.Show(owner == null || owner.IsDisposed ? null : owner, UiText.Get("已将「") + code + UiText.Get("」移到：\n") + destination + UiText.Get("\n\n要恢复，请将这个 XML 按原名移回当前模板目录第一层，并点「刷新」。如已有同名模板，请勿覆盖。"),
                UiText.Get("已移入回收区"), MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        internal void ImportTemplate()
        {
            Import(UiText.Get("导入模板"), UiText.Get("标签模板 (*.xml;*.btw)|*.xml;*.btw|bearlp / BarTender XML (*.xml)|*.xml|BarTender 模板 (*.btw)|*.btw"),
                UiText.Get("导入模板到模板目录"), ImportFile);
        }

        private static string ImportFile(string source, string code)
        {
            if (Program.IsBtw(source)) return TemplateCatalog.ImportBtw(source, code);
            if (string.Equals(Path.GetExtension(source), ".xml", StringComparison.OrdinalIgnoreCase))
                return TemplateCatalog.ImportXml(source, code);
            throw new ArgumentException(UiText.Get("请选择 .xml 或 .btw 模板文件。"));
        }

        private void Import(string title, string filter, string codeTitle, Func<string, string, string> import)
        {
            string source = null;
            try {
                using (var picker = new OpenFileDialog { Title = title, RestoreDirectory = true,
                    Filter = filter, CheckFileExists = true, Multiselect = false }) {
                    if (picker.ShowDialog(this) != DialogResult.OK) return;
                    source = picker.FileName;
                    string code = AskNewCode(this, codeTitle, Path.GetFileNameWithoutExtension(source));
                    if (code == null) return;
                    string saved = import(source, code);
                    Reload();
                    MessageBox.Show(this, UiText.Get("已导入 ") + Path.GetFileName(saved) + UiText.Get("，可从模板列表选择。"), UiText.Get("导入完成"));
                }
            }
            catch (Exception ex) {
                MessageBox.Show(this, (source == null ? "" : source + "\n") + UiText.Get(ex.Message),
                    UiText.Get("无法导入模板"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        internal static string AskNewCode(IWin32Window owner, string title, string initial)
        {
            using (var dialog = Dialog(title, 490, 125)) {
                var code = new TextBox { Name = "newTemplateCode", Dock = DockStyle.Top, Text = initial };
                var label = new Label { Text = UiText.Get("模板编码（XML 文件名，不含扩展名）"), Dock = DockStyle.Top, Height = 24 };
                var panel = new Panel { Dock = DockStyle.Fill };
                panel.Controls.Add(code);
                panel.Controls.Add(label);
                var ok = AddDialogControls(dialog, panel, UiText.Get("确定"));
                ok.DialogResult = DialogResult.None;
                ok.Click += delegate {
                    try {
                        TemplateCatalog.PathForNew(code.Text);
                        dialog.DialogResult = DialogResult.OK;
                    } catch (Exception ex) {
                        MessageBox.Show(dialog, UiText.Get(ex.Message), title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        code.Focus(); code.SelectAll();
                    }
                };
                dialog.Shown += delegate { code.Focus(); code.SelectAll(); };
                return dialog.ShowDialog(owner) == DialogResult.OK ? code.Text : null;
            }
        }

        private static Form Dialog(string title, int width, int height)
        {
            return new Form {
                Text = title, ClientSize = new Size(width, height), Padding = new Padding(16),
                StartPosition = FormStartPosition.CenterParent, FormBorderStyle = FormBorderStyle.FixedDialog,
                MinimizeBox = false, MaximizeBox = false, ShowInTaskbar = false,
                BackColor = Theme.Surface, Font = Theme.Regular(9F)
            };
        }

        private static Button AddDialogControls(Form dialog, Control content, string action)
        {
            var row = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 42, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(0, 6, 0, 0) };
            var cancel = new ThemeButton(UiText.Get("取消"), ThemeButtonKind.Secondary) { Width = 82, DialogResult = DialogResult.Cancel, Margin = new Padding(8, 0, 0, 0) };
            var accept = new ThemeButton(action, ThemeButtonKind.Primary) { Width = 92, DialogResult = DialogResult.OK };
            row.Controls.Add(cancel); row.Controls.Add(accept);
            dialog.AcceptButton = accept; dialog.CancelButton = cancel;
            dialog.Controls.Add(content); dialog.Controls.Add(row);
            Theme.Apply(dialog);
            return accept;
        }

        private void SelectActiveFile()
        {
            if (IsDisposed || Disposing || files.IsDisposed) return;
            bool wasUpdating = updating;
            updating = true;
            try {
                var selected = files.Items.Cast<TemplateFile>().FirstOrDefault(item => SamePath(item.Path, activePath));
                if (!ReferenceEquals(files.SelectedItem, selected)) files.SelectedItem = selected;
            }
            finally { updating = wasUpdating; UpdateDeleteButton(); }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) pathTip.Dispose();
            base.Dispose(disposing);
        }

        private static bool SamePath(string first, string second) => string.Equals(first, second, StringComparison.OrdinalIgnoreCase);

        private sealed class TemplateFile
        {
            internal readonly string Path;
            internal TemplateFile(string path) { Path = path; }
            public override string ToString() => System.IO.Path.GetFileNameWithoutExtension(Path);
        }
    }
}
