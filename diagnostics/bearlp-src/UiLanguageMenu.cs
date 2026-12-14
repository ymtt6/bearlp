using System;
using System.Drawing;
using System.Windows.Forms;

namespace bearlp
{
    internal static class UiLanguageMenu
    {
        internal static ThemeButton CreateEntry(bool dark)
        {
            var button = new ThemeButton("语言 / Language", dark ? ThemeButtonKind.Sidebar : ThemeButtonKind.Ghost) {
                Name = "uiLanguage", Width = dark ? 164 : 132, Height = 30,
                Font = Theme.Regular(8.5F), Margin = new Padding(0, 2, 0, 2),
                AccessibleName = "语言 / Language"
            };
            if (dark) { button.BackColor = Theme.Sidebar; button.ForeColor = Color.White; }
            OwnedMenuLifetime lifetime = null;
            button.Disposed += delegate {
                button.ContextMenuStrip = null;
                lifetime?.Dispose();
                lifetime = null;
            };
            button.Click += delegate {
                Form owner = button.FindForm();
                if (owner == null || owner.IsDisposed || !owner.IsHandleCreated) return;
                if (lifetime == null) {
                    lifetime = new OwnedMenuLifetime(owner);
                    button.ContextMenuStrip = lifetime.Menu;
                    lifetime.Menu.Opening += delegate {
                        string selected = "language-" + UiText.ReadPreference(UiText.PreferencePath);
                        foreach (ToolStripItem entry in button.ContextMenuStrip.Items) {
                            var choice = entry as ToolStripMenuItem;
                            if (choice != null && choice.Name.StartsWith("language-", StringComparison.Ordinal))
                                choice.Checked = choice.Name == selected;
                        }
                    };
                }
                if (lifetime.CommandPending) return;
                var menu = lifetime.Menu;
                if (menu.Visible) { menu.Close(); return; }
                menu.Items.Clear();
                menu.Name = "uiLanguageMenu";
                string pending = UiText.ReadPreference(UiText.PreferencePath);
                Add(menu, button, lifetime, "简体中文", "zh-CN", pending);
                Add(menu, button, lifetime, "English", "en", pending);
                menu.Items.Add(new ToolStripSeparator());
                menu.Items.Add(new ToolStripMenuItem(UiText.Get("下次启动生效，当前工作会保留")) { Enabled = false });
                menu.Show(button, new Point(0, button.Height));
            };
            return button;
        }

        private static void Add(ContextMenuStrip menu, Control owner, OwnedMenuLifetime lifetime, string caption, string value, string pending)
        {
            var item = new ToolStripMenuItem(caption) { Name = "language-" + value, Checked = pending == value };
            item.Click += delegate { lifetime.RunAfterClose(() => {
                try
                {
                    UiText.SavePreference(value);
                    MessageBox.Show(owner.FindForm(), "语言选择已保存，下次启动 bearlp 时生效。\n当前窗口和未保存的工作会继续保留。\n\nLanguage saved. It will apply the next time you open bearlp.\nYour current window and unsaved work stay open.",
                        "语言 / Language", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                catch (Exception ex) when (ex is System.IO.IOException || ex is UnauthorizedAccessException || ex is ArgumentException || ex is System.Security.SecurityException)
                {
                    MessageBox.Show(owner.FindForm(), UiText.Get("无法保存语言选择，请检查用户设置目录权限。"), "语言 / Language", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            }); };
            menu.Items.Add(item);
        }
    }
}
