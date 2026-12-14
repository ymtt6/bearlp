using System;
using System.IO;
using System.Windows.Forms;

namespace bearlp
{
    public partial class MainForm
    {
        private WorkspaceWelcomePage welcomePage;
        private bool workspaceOpen;
        private string workspaceDirectory;
        private bool showingWorkspace;
        private OwnedMenuLifetime workspaceMenuLifetime;
        internal bool WorkspaceIsOpen { get { return workspaceOpen; } }
        internal string WorkspaceDirectory { get { return workspaceDirectory; } }
        internal bool HasActiveDocument { get { return !showingWorkspace; } }
        internal ContextMenuStrip WorkspaceMenu { get { return workspaceMenuLifetime?.Menu; } }

        internal static MainForm CreateWelcome() { return new MainForm(); }

        private void InitializeWorkspace()
        {
            showingWorkspace = true;
            UiDpi.Configure(this);
            welcomePage = new WorkspaceWelcomePage(PickWorkspace, OpenBuiltinWorkspace,
                NewWorkspaceTemplate, ImportWorkspaceTemplate,
                () => OnboardingGuide.OpenRoute(this, "station"),
                () => OnboardingGuide.OpenRoute(this, "remote"),
                ShowWorkspaceMenu, path => OpenWorkspace(path), TryOpenTemplate, OnTemplateDeleted);
            welcomePage.TemplateRenamed = OnTemplateRenamed;
            welcomePage.DraftRecoveryRequested = ShowDraftRecovery;
            welcomePage.MaintenanceRequested = ShowMaintenance;
            welcomePage.PrinterCenterRequested = ShowPrinterCenter;
            Controls.Add(welcomePage);
            welcomePage.RefreshDirectory(null);
            Text = UiText.Get("bearlp · 欢迎");
            Theme.Apply(this);
            Shown += delegate { if (showingWorkspace) OnboardingGuide.Offer(this, "home",
                () => OnboardingContent.Home(this, welcomePage, StartBasicGuide)); };
        }

        internal void StartBasicGuide()
        {
            if (genericEditor != null && !showingWorkspace) { genericEditor.StartGuide(); return; }
            if (!showingWorkspace) {
                ShowGroup(1);
                OnboardingGuide.Start(this, "basic", new[] {
                    OnboardingContent.Step(UiText.Get("录入与预览"), UiText.Get("在业务数据中填写内容，核对预览。打印前确认底部的目标打印机、纸型和数量；需要制作标签时切换版式编辑。"),
                        () => new[] { businessHost ?? legacyPage }) });
                return;
            }
            var opened = OnboardingContent.Step(UiText.Get("打开一个模板"), UiText.Get("在目录里点击模板即可打开。空目录可以新建或导入；内置示例可用于熟悉操作。"),
                () => new[] { OnboardingGuide.For(welcomePage, "workspaceTemplatesHost"), OnboardingGuide.For(welcomePage, "newWorkspaceTemplate") },
                true, () => !showingWorkspace);
            var editor = OnboardingContent.Step(UiText.Get("接下来了解录入与预览"), UiText.Get("已打开模板。点击下方按钮查看业务录入、预览和打印目标的位置。"),
                () => new[] { (Control)genericEditor ?? legacyPage });
            editor.ActionText = UiText.Get("查看录入与预览 →"); editor.Action = StartBasicGuide;
            OnboardingGuide.Start(this, "basic", new[] {
                OnboardingContent.Step(UiText.Get("从一个模板目录开始"), UiText.Get("选择存放模板的文件夹；还没有模板时，可以点击“打开内置示例目录”。目录只用于本地模板，远程打印可直接从顶部进入。"),
                    () => new[] { OnboardingGuide.For(welcomePage, "openWorkspace"), OnboardingGuide.For(welcomePage, "openBuiltinWorkspace") },
                    true, () => workspaceOpen), opened, editor });
        }

        internal bool OpenWorkspace(string directory)
        {
            try
            {
                string next = TemplateCatalog.ValidateWorkspaceRoot(directory);
                if (!CanLeave()) return false;
                ChangePage(() => {
                    TemplateCatalog.SetWorkspaceRoot(next);
                    workspaceDirectory = TemplateCatalog.Root;
                    workspaceOpen = true;
                    TemplateWorkspace.Remember(workspaceDirectory);
                    ClearWorkspaceDocument();
                    DisplayWorkspacePanel();
                });
                return true;
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, UiText.Get(ex.Message), UiText.Get("无法打开模板目录"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return false;
            }
        }

        internal bool ShowWorkspacePanel()
        {
            if (!CanLeave()) return false;
            ChangePage(() => { ClearWorkspaceDocument(); DisplayWorkspacePanel(); });
            return true;
        }

        internal bool CloseWorkspace()
        {
            if (!CanLeave()) return false;
            ChangePage(() => {
                TemplateCatalog.ResetWorkspaceRoot();
                workspaceOpen = false;
                workspaceDirectory = null;
                ClearWorkspaceDocument();
                DisplayWorkspacePanel();
            });
            return true;
        }

        private void ClearWorkspaceDocument()
        {
            tmrPreview?.Stop();
            genericEditor?.DiscardCurrentDraft(); ClearLegacyDraft();
            showingGeneric = false;
            showingWorkspace = true;
            if (genericEditor != null)
            {
                Controls.Remove(genericEditor);
                genericEditor.Dispose();
                genericEditor = null;
            }
            legacyPage?.Hide();
            activeTemplatePath = null;
        }

        private void DisplayWorkspacePanel()
        {
            if (welcomePage == null) InitializeWorkspace();
            welcomePage.RefreshDirectory(workspaceOpen ? workspaceDirectory : null);
            welcomePage.Show();
            welcomePage.BringToFront();
            Text = workspaceOpen ? UiText.Get("bearlp · 模板目录 · ") + workspaceDirectory : UiText.Get("bearlp · 欢迎");
        }

        internal void ShowWorkspaceMenu()
        {
            if (IsDisposed || Disposing || !IsHandleCreated) return;
            if (workspaceMenuLifetime == null)
            {
                workspaceMenuLifetime = new OwnedMenuLifetime(this);
                Disposed += delegate { workspaceMenuLifetime = null; };
            }
            var lifetime = workspaceMenuLifetime;
            if (lifetime.CommandPending) return;
            var menu = lifetime.Menu;
            if (menu.Visible) { menu.Close(); return; }
            // The menu belongs to this Form for its whole lifetime. Rebuild only while closed,
            // after any earlier item click has returned to the normal window message loop.
            menu.Items.Clear();
            string shownDirectory = workspaceDirectory;
            var root = menu.Items.Add(workspaceOpen ? shownDirectory : UiText.Get("尚未打开模板目录"));
            root.Enabled = false;
            root.ToolTipText = shownDirectory;
            if (workspaceOpen)
                menu.Items.Add(UiText.Get("复制目录路径"), null, (s, e) => lifetime.RunAfterClose(() => {
                    try { Clipboard.SetText(shownDirectory); }
                    catch (System.Runtime.InteropServices.ExternalException)
                    {
                        MessageBox.Show(this, UiText.Get("剪贴板暂时不可用，请稍后重试。"), UiText.Get("无法复制目录路径"), MessageBoxButtons.OK, MessageBoxIcon.Information);
                    }
                }));
            menu.Items.Add(UiText.Get("打印历史…"), null, (s,e) => lifetime.RunAfterClose(() => PrintHistoryDialog.ShowFor(this)));
            menu.Items.Add(UiText.Get("恢复自动草稿…"), null, (s,e) => lifetime.RunAfterClose(ShowDraftRecovery));
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(UiText.Get("备份恢复与诊断…"), null, (s, e) => lifetime.RunAfterClose(ShowMaintenance));
            menu.Items.Add(UiText.Get("打印机管理与校准…"), null, (s, e) => lifetime.RunAfterClose(ShowPrinterCenter));
            menu.Items.Add(UiText.Get("打开 / 切换模板目录…"), null, (s, e) => lifetime.RunAfterClose(PickWorkspace));
            menu.Items.Add(UiText.Get("返回目录"), null, (s, e) => lifetime.RunAfterClose(() => ShowWorkspacePanel()));
            var close = menu.Items.Add(UiText.Get("关闭目录"), null, (s, e) => lifetime.RunAfterClose(() => CloseWorkspace()));
            close.Enabled = workspaceOpen;
            // Showing by screen position leaves SourceControl unset: destroying an editor never
            // leaves the popup attached to that disposed editor or one of its toolbar buttons.
            menu.Show(Cursor.Position);
        }

        private void PickWorkspace()
        {
            using (var picker = new FolderBrowserDialog { Description = UiText.Get("选择模板所在的文件夹"), ShowNewFolderButton = true,
                SelectedPath = workspaceOpen ? workspaceDirectory : "" })
            {
                if (picker.ShowDialog(this) == DialogResult.OK) OpenWorkspace(picker.SelectedPath);
            }
        }

        private void OpenBuiltinWorkspace() { OpenWorkspace(TemplateCatalog.BuiltinRoot); }

        private bool EnsureWorkspace()
        {
            if (!workspaceOpen) PickWorkspace();
            return workspaceOpen;
        }

        private void NewWorkspaceTemplate()
        {
            if (!EnsureWorkspace() || !CanLeave()) return;
            using (var wizard = new NewTemplateDialog())
            {
                if (wizard.ShowDialog(this) != DialogResult.OK) return;
                ShowGeneric(page => page.StartNew(wizard.Result));
            }
        }

        private void ImportWorkspaceTemplate()
        {
            if (!EnsureWorkspace()) return;
            welcomePage.ImportTemplate();
        }
    }
}
