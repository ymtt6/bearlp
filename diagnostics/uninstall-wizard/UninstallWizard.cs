using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: System.Reflection.AssemblyTitle("bearlp 卸载向导")]
[assembly: System.Reflection.AssemblyProduct("bearlp")]
[assembly: System.Reflection.AssemblyVersion("2026.12.2.5")]
[assembly: System.Reflection.AssemblyFileVersion("2026.12.2.5")]

namespace bearlp.Uninstall
{
    internal sealed class Options
    {
        internal string Root;
        internal bool Relocated;
        internal bool DryRun;
        internal bool NoRelocate;
        internal string SelfTestPath;
        internal string SnapshotPath;
        internal int SnapshotPage = -1;

        internal static Options Parse(string[] args)
        {
            var options = new Options();
            for (int i = 0; i < args.Length; i++)
            {
                switch (args[i].ToLowerInvariant())
                {
                    case "--root": options.Root = Next(args, ref i); break;
                    case "--relocated": options.Relocated = true; break;
                    case "--dry-run": options.DryRun = true; break;
                    case "--no-relocate": options.NoRelocate = true; break;
                    case "--selftest": options.SelfTestPath = Next(args, ref i); break;
                    case "--snapshot": options.SnapshotPath = Next(args, ref i); break;
                    case "--page":
                        string pageText = Next(args, ref i);
                        int page;
                        int.TryParse(pageText, out page);
                        options.SnapshotPage = page;
                        break;
                }
            }
            return options;
        }

        private static string Next(string[] args, ref int index)
        {
            if (index + 1 >= args.Length) throw new ArgumentException("缺少参数取值。");
            return args[++index];
        }
    }

    internal static class Program
    {
        internal static Icon BrandIcon()
        {
            using (Stream stream = typeof(Program).Assembly.GetManifestResourceStream("bearlp.BrandIcon.ico"))
            using (Icon icon = new Icon(stream)) return (Icon)icon.Clone();
        }

        internal static Image BrandLogo()
        {
            using (Stream stream = typeof(Program).Assembly.GetManifestResourceStream("bearlp.BrandLogo.png"))
            using (Image image = Image.FromStream(stream)) return new Bitmap(image);
        }

        internal static readonly Color Header = Color.FromArgb(27, 37, 53);
        internal static readonly Color Primary = Color.FromArgb(37, 99, 235);
        internal static readonly Color PrimaryHover = Color.FromArgb(29, 78, 216);
        internal static readonly Color Text = Color.FromArgb(30, 41, 59);
        internal static readonly Color Muted = Color.FromArgb(104, 116, 134);
        internal static readonly Color Border = Color.FromArgb(222, 228, 238);
        internal static readonly Color Surface = Color.White;
        internal static readonly Color Background = Color.FromArgb(244, 246, 251);
        internal static readonly Color Warning = Color.FromArgb(178, 84, 9);
        internal static readonly Color Danger = Color.FromArgb(190, 48, 48);
        internal static readonly Color Success = Color.FromArgb(15, 118, 84);

        [STAThread]
        private static void Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            var options = Options.Parse(args);
            try
            {
                if (!string.IsNullOrEmpty(options.SelfTestPath))
                {
                    string root = string.IsNullOrEmpty(options.Root) ? AppDomain.CurrentDomain.BaseDirectory : options.Root;
                    string json = CoreRunner.Run(root, true, true, true, true, delegate { });
                    File.WriteAllText(options.SelfTestPath, json, new UTF8Encoding(false));
                    var parsed = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(json);
                    Environment.ExitCode = parsed.ContainsKey("ok") && Convert.ToBoolean(parsed["ok"]) ? 0 : 1;
                    return;
                }
                Application.Run(new WizardForm(options));
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message, "bearlp 卸载向导", MessageBoxButtons.OK, MessageBoxIcon.Error);
                Environment.ExitCode = 1;
            }
        }
    }

    internal sealed class WizardForm : Form
    {
        private readonly Options options;
        private readonly string root;
        private string station = "";
        private string endpoint = "";
        private string version = "";
        private bool senderMode;
        private bool displayedSenderMode;
        private bool receiverKeepJobs = true;
        private readonly Label subtitle;
        private readonly Label removalNote;
        private int step;
        private readonly Panel header;
        private readonly Panel stepBar;
        private readonly Panel body;
        private readonly Panel footer;
        private readonly Label[] stepLabels = new Label[3];
        private readonly Panel[] pages = new Panel[3];
        private readonly CheckBox removeFiles;
        private readonly CheckBox keepJobs;
        private readonly CheckBox keepTemplates;
        private readonly TextBox rootBox;
        private readonly Label stationValue;
        private readonly Label versionValue;
        private readonly Label endpointValue;
        private readonly Label statusLabel;
        private readonly ProgressBar progress;
        private readonly TextBox logBox;
        private readonly Button backButton;
        private readonly Button nextButton;
        private readonly Button uninstallButton;
        private readonly Button closeButton;
        private readonly Button openKeptButton;
        private string keptDirectory;
        private bool running;

        internal WizardForm(Options options)
        {
            this.options = options;
            root = Path.GetFullPath(string.IsNullOrEmpty(options.Root) ? AppDomain.CurrentDomain.BaseDirectory : options.Root).TrimEnd('\\');
            AutoScaleMode = AutoScaleMode.None;
            Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Regular, GraphicsUnit.Point);
            Text = "卸载 bearlp 站端";
            ClientSize = new Size(720, 560);
            StartPosition = FormStartPosition.CenterScreen;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            BackColor = Program.Background;
            Icon = Program.BrandIcon();

            // 向导若从安装目录内启动，先把自己复制到临时目录再运行，否则卸载时无法删除正在执行的 EXE。
            if (!options.Relocated && !options.NoRelocate && string.IsNullOrEmpty(options.SnapshotPath) && string.IsNullOrEmpty(options.SelfTestPath))
            {
                string self = Application.ExecutablePath;
                if (self.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                {
                    string temp = Path.Combine(Path.GetTempPath(), "bearlp-Uninstall-" + Guid.NewGuid().ToString("N"));
                    Directory.CreateDirectory(temp);
                    string copy = Path.Combine(temp, "bearlp-Uninstall.exe");
                    File.Copy(self, copy, true);
                    string arguments = "--root \"" + root + "\" --relocated";
                    if (options.DryRun) arguments += " --dry-run";
                    Process.Start(new ProcessStartInfo(copy, arguments) { UseShellExecute = true });
                    Environment.Exit(0);
                    return;
                }
            }

            header = new Panel { Dock = DockStyle.Top, Height = 96, BackColor = Program.Header };
            var title = new Label
            {
                Text = "bearlp 卸载向导", ForeColor = Color.White, AutoSize = true,
                Font = new Font("Microsoft YaHei UI", 18F, FontStyle.Bold, GraphicsUnit.Point),
                Location = new Point(90, 20)
            };
            subtitle = new Label
            {
                Text = "停止并移除站端服务，可选保留打印记录与模板", ForeColor = Color.FromArgb(178, 192, 210),
                AutoSize = true, Location = new Point(93, 60)
            };
            var brandLogo = new PictureBox { Image = Program.BrandLogo(), SizeMode = PictureBoxSizeMode.Zoom,
                Location = new Point(24, 22), Size = new Size(52, 52) };
            brandLogo.Disposed += delegate { brandLogo.Image.Dispose(); };
            header.Controls.Add(brandLogo);
            header.Controls.Add(title);
            header.Controls.Add(subtitle);

            stepBar = new Panel { Dock = DockStyle.Top, Height = 52, BackColor = Program.Surface };
            string[] captions = { "1  确认位置", "2  卸载选项", "3  执行结果" };
            for (int i = 0; i < captions.Length; i++)
            {
                var label = new Label
                {
                    Text = captions[i], AutoSize = true, Location = new Point(30 + i * 210, 18),
                    ForeColor = Program.Muted, Font = new Font("Microsoft YaHei UI", 9.5F, FontStyle.Regular, GraphicsUnit.Point)
                };
                stepLabels[i] = label;
                stepBar.Controls.Add(label);
            }

            body = new Panel { Dock = DockStyle.Fill, BackColor = Program.Background, Padding = new Padding(28, 18, 28, 8) };

            // 第一页：位置与身份
            var page1 = NewPage();
            rootBox = new TextBox { Left = 110, Top = 8, Width = 460, ReadOnly = true, BorderStyle = BorderStyle.FixedSingle };
            page1.Controls.Add(FieldLabel("安装目录", 8));
            page1.Controls.Add(rootBox);
            var browse = new Button { Text = "浏览…", Left = 580, Top = 6, Width = 78, Height = 27, FlatStyle = FlatStyle.Flat };
            browse.FlatAppearance.BorderColor = Program.Border;
            browse.Click += delegate
            {
                using (var dialog = new FolderBrowserDialog { Description = "选择 bearlp 安装目录", SelectedPath = rootBox.Text })
                    if (dialog.ShowDialog(this) == DialogResult.OK) rootBox.Text = dialog.SelectedPath;
                LoadStationInfo(rootBox.Text);
            };
            page1.Controls.Add(browse);
            stationValue = ValueLabel(page1, "电脑用途", 54);
            versionValue = ValueLabel(page1, "安装版本", 90);
            endpointValue = ValueLabel(page1, "监听地址", 126);
            removalNote = new Label
            {
                Text = "卸载会停止当前站端，并删除计划任务、防火墙规则、HTTP 保留和快捷方式。\n如果站点仍在生产使用，请先暂停 CETA 扫描并等队列作业完成。",
                Left = 8, Top = 180, Width = 640, Height = 52, ForeColor = Program.Muted
            };
            page1.Controls.Add(removalNote);
            pages[0] = page1;

            // 第二页：选项
            var page2 = NewPage();
            removeFiles = OptionCheck(page2, "删除程序文件（推荐）", "移除安装目录中的程序、脚本与运行时；不勾选则只停用并清理系统配置。", 6, true);
            keepJobs = OptionCheck(page2, "保留打印记录 jobs", "卸载前复制到安装目录旁：<目录>-jobs-<时间戳>。", 84, true);
            keepTemplates = OptionCheck(page2, "保留模板 Runtime\\template", "卸载前复制到安装目录旁：<目录>-template-<时间戳>。", 162, false);
            var warn = new Panel { Left = 8, Top = 250, Width = 650, Height = 62, BackColor = Color.FromArgb(255, 248, 235) };
            warn.Controls.Add(new Label
            {
                Text = "注意：删除程序文件后无法从本机恢复；需要保留的模板请先勾选上方选项。",
                ForeColor = Program.Warning, AutoSize = true, Left = 12, Top = 20
            });
            page2.Controls.Add(warn);
            pages[1] = page2;

            // 第三页：执行与结果
            var page3 = NewPage();
            statusLabel = new Label { Left = 8, Top = 8, Width = 650, Height = 24, ForeColor = Program.Text, Font = new Font("Microsoft YaHei UI", 10F, FontStyle.Bold, GraphicsUnit.Point) };
            progress = new ProgressBar { Left = 8, Top = 40, Width = 650, Height = 8, Style = ProgressBarStyle.Marquee, MarqueeAnimationSpeed = 28 };
            logBox = new TextBox
            {
                Left = 8, Top = 62, Width = 650, Height = 300, Multiline = true, ReadOnly = true,
                ScrollBars = ScrollBars.Vertical, BorderStyle = BorderStyle.FixedSingle, BackColor = Program.Surface,
                Font = new Font("Consolas", 9F, FontStyle.Regular, GraphicsUnit.Point)
            };
            page3.Controls.Add(statusLabel);
            page3.Controls.Add(progress);
            page3.Controls.Add(logBox);
            pages[2] = page3;

            foreach (Panel page in pages) { page.Visible = false; body.Controls.Add(page); }

            footer = new Panel { Dock = DockStyle.Bottom, Height = 66, BackColor = Program.Surface };
            statusLabel.Parent = page3;
            var footerHint = new Label { Text = "", ForeColor = Program.Muted, AutoSize = false, Width = 250, Height = 22, Left = 28, Top = 24, AutoEllipsis = true };
            footerHint.Name = "footerHint";
            footer.Controls.Add(footerHint);
            backButton = FooterButton("上一步", 300, false);
            nextButton = FooterButton("下一步", 402, true);
            uninstallButton = FooterButton("卸载", 402, true);
            uninstallButton.Visible = false;
            closeButton = FooterButton("关闭", 506, false);
            closeButton.Visible = false;
            openKeptButton = FooterButton("打开保留目录", 380, false);
            openKeptButton.Width = 116;
            openKeptButton.Visible = false;
            footer.Controls.Add(backButton); footer.Controls.Add(nextButton);
            footer.Controls.Add(uninstallButton); footer.Controls.Add(closeButton); footer.Controls.Add(openKeptButton);

            LoadStationInfo(root);
            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4, Margin = Padding.Empty };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 96F));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 52F));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 66F));
            header.Dock = DockStyle.Fill;
            stepBar.Dock = DockStyle.Fill;
            body.Dock = DockStyle.Fill;
            footer.Dock = DockStyle.Fill;
            layout.Controls.Add(header, 0, 0);
            layout.Controls.Add(stepBar, 0, 1);
            layout.Controls.Add(body, 0, 2);
            layout.Controls.Add(footer, 0, 3);
            Controls.Add(layout);

            backButton.Click += delegate { if (!running) ShowStep(step - 1); };
            nextButton.Click += delegate
            {
                if (step == 0 && !LoadStationInfo(rootBox.Text)) return;
                ShowStep(step + 1);
            };
            uninstallButton.Click += delegate { BeginUninstall(); };
            closeButton.Click += delegate { Close(); };
            openKeptButton.Click += delegate
            {
                if (!string.IsNullOrEmpty(keptDirectory) && Directory.Exists(keptDirectory))
                    Process.Start("explorer.exe", "\"" + keptDirectory + "\"");
            };
            FormClosing += delegate (object sender, FormClosingEventArgs e)
            {
                if (running) { e.Cancel = true; return; }
                ScheduleSelfCleanup();
            };
            Shown += delegate
            {
                if (!string.IsNullOrEmpty(options.SnapshotPath))
                {
                    ShowStep(options.SnapshotPage >= 0 ? Math.Min(2, options.SnapshotPage) : 0);
                    Application.DoEvents();
                    using (var bitmap = new Bitmap(Width, Height))
                    {
                        DrawToBitmap(bitmap, new Rectangle(0, 0, bitmap.Width, bitmap.Height));
                        bitmap.Save(options.SnapshotPath, System.Drawing.Imaging.ImageFormat.Png);
                    }
                    Close();
                    return;
                }
                ShowStep(options.DryRun ? 2 : 0);
                if (options.DryRun) BeginUninstall();
            };
        }

        private void LoadStationInfo()
        {
            LoadStationInfo(root);
        }

        private bool LoadStationInfo(string path)
        {
            try
            {
                path = Path.GetFullPath(path).TrimEnd('\\');
                string configPath = Path.Combine(path, "station-agent.json");
                var json = new JavaScriptSerializer();
                string marker = Path.Combine(path, ".setup-owner.json");
                Dictionary<string, object> owner = null;
                if (File.Exists(marker))
                {
                    if (new FileInfo(marker).Length > 65536) throw new InvalidDataException("安装归属标记过大。");
                    owner = json.Deserialize<Dictionary<string, object>>(File.ReadAllText(marker, Encoding.UTF8));
                    if (owner == null) throw new InvalidDataException("安装归属标记无效。");
                }
                senderMode = owner != null && owner.ContainsKey("role") && Convert.ToString(owner["role"]) == "sender";
                if (senderMode)
                {
                    ValidateSenderOwner(path, marker, owner);
                    station = "远程电脑（发送打印任务）";
                    endpoint = "无本机接收接口";
                    version = owner.ContainsKey("packageVersion") ? Convert.ToString(owner["packageVersion"]) : "";
                    if (string.IsNullOrWhiteSpace(version)) version = FileVersionInfo.GetVersionInfo(Path.Combine(path, "Runtime", "bearlp.exe")).FileVersion;
                }
                else
                {
                    if (owner != null && owner.ContainsKey("role") && Convert.ToString(owner["role"]) != "receiver")
                        throw new InvalidDataException("安装归属标记中的电脑用途无效。");
                    if (!File.Exists(configPath)) throw new InvalidDataException("该目录不是 bearlp 安装目录（缺少接收配置或远程端归属标记）。");
                    var config = json.Deserialize<Dictionary<string, object>>(File.ReadAllText(configPath, Encoding.UTF8));
                    station = config.ContainsKey("station") ? Convert.ToString(config["station"]) : "";
                    endpoint = config.ContainsKey("listenUrl") ? Convert.ToString(config["listenUrl"]) : "";
                    version = ReadInstalledVersion(path, endpoint);
                }
                if (rootBox != null) rootBox.Text = path;
                if (stationValue != null) stationValue.Text = senderMode ? station : "打印电脑 · " + station;
                if (versionValue != null) versionValue.Text = string.IsNullOrEmpty(version) ? "未知" : version;
                if (endpointValue != null) endpointValue.Text = endpoint;
                UpdateRoleText();
                return true;
            }
            catch (Exception ex)
            {
                if (rootBox != null) rootBox.Text = path;
                if (stationValue != null) stationValue.Text = "无法读取";
                if (versionValue != null) versionValue.Text = "无法读取";
                if (endpointValue != null) endpointValue.Text = ex.Message;
                return false;
            }
        }

        private static void ValidateSenderOwner(string path, string marker, Dictionary<string, object> owner)
        {
            for (string ancestor = marker; !string.IsNullOrEmpty(ancestor); ancestor = Path.GetDirectoryName(ancestor))
                if ((File.Exists(ancestor) || Directory.Exists(ancestor)) && (File.GetAttributes(ancestor) & FileAttributes.ReparsePoint) != 0)
                    throw new InvalidDataException("远程端安装路径包含重解析点。");
            string expected;
            using (var sha = SHA256.Create())
                expected = "bearlp-Client-" + BitConverter.ToString(sha.ComputeHash(new UTF8Encoding(false).GetBytes(path.ToUpperInvariant()))).Replace("-", "").Substring(0, 16);
            if (!owner.ContainsKey("root") || !string.Equals(Convert.ToString(owner["root"]), path, StringComparison.OrdinalIgnoreCase) ||
                !owner.ContainsKey("installId") || Convert.ToString(owner["installId"]) != expected)
                throw new InvalidDataException("远程端安装归属标记与目录不一致。");
            if (File.Exists(Path.Combine(path, "station-agent.json")) || File.Exists(Path.Combine(path, "StationAgent.exe")))
                throw new InvalidDataException("该目录包含打印接收端，请核对原安装用途。");
            if (!File.Exists(Path.Combine(path, "Runtime", "bearlp.exe")))
                throw new InvalidDataException("远程端客户端文件缺失。");
        }

        private void UpdateRoleText()
        {
            if (senderMode != displayedSenderMode)
            {
                if (senderMode) { receiverKeepJobs = keepJobs.Checked; keepJobs.Checked = false; }
                else keepJobs.Checked = receiverKeepJobs;
                displayedSenderMode = senderMode;
            }
            Text = senderMode ? "卸载 bearlp 远程打印" : "卸载 bearlp 站端";
            subtitle.Text = senderMode ? "移除远程打印客户端，可选保留本地模板" : "停止并移除站端服务，可选保留打印记录与模板";
            removalNote.Text = senderMode
                ? "卸载将移除远程端快捷方式和卸载登记，可选择同时删除程序文件。\n当前用户的偏好和历史保留；打印电脑上的接收服务和模板不受影响。"
                : "卸载会停止当前站端，并删除计划任务、防火墙规则、HTTP 保留和快捷方式。\n如果站点仍在生产使用，请先暂停打印下发并等队列作业完成。";
            keepJobs.Visible = !senderMode;
            var jobsDescription = keepJobs.Tag as Label;
            if (jobsDescription != null) jobsDescription.Visible = !senderMode;
            var filesDescription = removeFiles.Tag as Label;
            if (filesDescription != null) filesDescription.Text = senderMode
                ? "移除安装目录中的客户端与脚本；不勾选则只清理快捷方式和卸载登记。"
                : "移除安装目录中的程序、脚本与运行时；不勾选则只停用并清理系统配置。";
        }

        private static string ReadInstalledVersion(string installRoot, string listenUrl)
        {
            try
            {
                var match = System.Text.RegularExpressions.Regex.Match(listenUrl ?? "", @"^http://\d{1,3}(?:\.\d{1,3}){3}:(\d{1,5})/$");
                if (!match.Success) return null;
                var uri = new Uri(listenUrl);
                string identity = "CETA-bearlp-" + uri.Host.Split('.').Last();
                string marker = Path.Combine(installRoot, ".setup-owner.json");
                if (File.Exists(marker))
                {
                    var owner = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(File.ReadAllText(marker, Encoding.UTF8));
                    // Compatibility: use the original installation identity even after its IP changes.
                    if (!owner.ContainsKey("root") || !string.Equals(Path.GetFullPath(Convert.ToString(owner["root"])).TrimEnd('\\'), installRoot, StringComparison.OrdinalIgnoreCase)) return null;
                    if (owner.ContainsKey("taskName")) identity = Convert.ToString(owner["taskName"]);
                    if (!System.Text.RegularExpressions.Regex.IsMatch(identity, @"^CETA-(bearlp|LabelPrint)-[A-Za-z0-9._-]+$")) return null;
                }
                foreach (string name in new[] { identity, "CETA-LabelPrint-" + uri.Host.Split('.').Last() })
                    using (var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\" + name))
                    {
                        if (key == null || !string.Equals(Convert.ToString(key.GetValue("InstallLocation")), installRoot, StringComparison.OrdinalIgnoreCase)) continue;
                        object value = key.GetValue("DisplayVersion");
                        return value == null ? null : Convert.ToString(value);
                    }
                return null;
            }
            catch { return null; }
        }

        private Panel NewPage()
        {
            return new Panel { Dock = DockStyle.Fill, BackColor = Program.Background };
        }

        private static Label FieldLabel(string text, int top)
        {
            return new Label { Text = text, AutoSize = true, Left = 8, Top = top + 5, ForeColor = Program.Muted };
        }

        private Label ValueLabel(Panel page, string caption, int top)
        {
            page.Controls.Add(FieldLabel(caption, top));
            var value = new Label { Text = "", AutoSize = true, Left = 110, Top = top + 2, ForeColor = Program.Text, Font = new Font("Microsoft YaHei UI", 9.5F, FontStyle.Regular, GraphicsUnit.Point) };
            page.Controls.Add(value);
            return value;
        }

        private static CheckBox OptionCheck(Panel page, string title, string description, int top, bool @checked)
        {
            var check = new CheckBox
            {
                Text = title, AutoSize = true, Left = 8, Top = top, Checked = @checked,
                Font = new Font("Microsoft YaHei UI", 10F, FontStyle.Regular, GraphicsUnit.Point),
                ForeColor = Program.Text
            };
            page.Controls.Add(check);
            var detail = new Label { Text = description, AutoSize = false, Left = 28, Top = top + 26, Width = 620, Height = 34, ForeColor = Program.Muted };
            check.Tag = detail;
            page.Controls.Add(detail);
            return check;
        }

        private Button FooterButton(string text, int left, bool primary)
        {
            var button = new Button
            {
                Text = text, Left = left, Top = 18, Width = 96, Height = 32, FlatStyle = FlatStyle.Flat,
                BackColor = primary ? Program.Primary : Program.Surface,
                ForeColor = primary ? Color.White : Program.Text
            };
            button.FlatAppearance.BorderColor = primary ? Program.Primary : Program.Border;
            button.FlatAppearance.BorderSize = 1;
            return button;
        }

        private void ShowStep(int index)
        {
            if (index < 0 || index > 2) return;
            step = index;
            for (int i = 0; i < pages.Length; i++) pages[i].Visible = i == step;
            for (int i = 0; i < stepLabels.Length; i++)
            {
                bool active = i == step;
                stepLabels[i].ForeColor = active ? Program.Primary : Program.Muted;
                stepLabels[i].Font = new Font("Microsoft YaHei UI", 9.5F, active ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Point);
            }
            backButton.Visible = step > 0 && step < 2;
            nextButton.Visible = step == 0;
            uninstallButton.Visible = step == 1;
            closeButton.Visible = step == 2 && !running;
            openKeptButton.Visible = step == 2 && !running && !string.IsNullOrEmpty(keptDirectory);
            var hint = footer.Controls["footerHint"];
            if (hint != null) hint.Text = step == 1 ? "确认后点「卸载」开始" : "";
            if (step == 2 && !running && !string.IsNullOrEmpty(keptDirectory)) openKeptButton.Visible = true;
            AcceptButton = step == 0 ? nextButton : step == 1 ? uninstallButton : closeButton;
            CancelButton = step == 0 ? null : step == 1 ? backButton : closeButton;
        }

        private void BeginUninstall()
        {
            if (running) return;
            if (!LoadStationInfo(rootBox.Text)) return;
            if (!options.DryRun)
            {
                var answer = MessageBox.Show(this,
                    senderMode ? "确定要卸载 bearlp 远程打印客户端吗？\r\n\r\n打印电脑上的接收服务保持运行。" : "确定要卸载「" + station + "」吗？\r\n\r\n卸载期间站端会停止，未完成的打印作业不会被自动重打。",
                    "确认卸载", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);
                if (answer != DialogResult.Yes) { ShowStep(1); return; }
            }
            running = true;
            ShowStep(2);
            progress.Visible = true;
            statusLabel.Text = options.DryRun ? "正在演练卸载（不会修改任何文件）…" : "正在卸载…";
            statusLabel.ForeColor = Program.Text;
            logBox.Text = "";
            closeButton.Visible = false;
            openKeptButton.Visible = false;
            uninstallButton.Enabled = false;
            backButton.Enabled = false;
            nextButton.Visible = false;
            AppendLog("安装目录：" + rootBox.Text);
            AppendLog("站点名称：" + station);
            AppendLog("监听地址：" + endpoint);
            AppendLog("选项：" + OptionsText());
            AppendLog("");
            var worker = new Thread(delegate ()
            {
                string json = null;
                Exception failure = null;
                try
                {
                    json = CoreRunner.Run(rootBox.Text, removeFiles.Checked, keepJobs.Checked, keepTemplates.Checked, options.DryRun, AppendLogThread);
                }
                catch (Exception ex) { failure = ex; }
                BeginInvoke((Action)delegate { FinishUninstall(json, failure); });
            });
            worker.IsBackground = true;
            worker.Start();
        }

        private string OptionsText()
        {
            var parts = new List<string>();
            parts.Add(removeFiles.Checked ? "删除程序文件" : "保留程序文件");
            if (keepJobs.Checked) parts.Add("保留打印记录");
            if (keepTemplates.Checked) parts.Add("保留模板");
            return string.Join(" / ", parts.ToArray());
        }

        private void AppendLog(string text)
        {
            if (logBox.TextLength > 0) logBox.AppendText(Environment.NewLine);
            logBox.AppendText(text);
        }

        private void AppendLogThread(string text)
        {
            try { BeginInvoke((Action)delegate { AppendLog(text); }); } catch { }
        }

        private void FinishUninstall(string json, Exception failure)
        {
            running = false;
            progress.Visible = false;
            uninstallButton.Enabled = true;
            backButton.Enabled = true;
            var hint = footer.Controls["footerHint"];
            if (hint != null) hint.Text = "";
            if (failure != null)
            {
                statusLabel.Text = "卸载未完成";
                statusLabel.ForeColor = Program.Danger;
                AppendLog("");
                AppendLog("错误：" + failure.Message);
                ShowStep(2);
                closeButton.Visible = true;
                return;
            }
            try
            {
                var serializer = new JavaScriptSerializer();
                var result = serializer.Deserialize<Dictionary<string, object>>(json);
                bool ok = result.ContainsKey("ok") && Convert.ToBoolean(result["ok"]);
                statusLabel.Text = ok ? (options.DryRun ? "演练完成（未修改任何文件）" : "卸载完成") : "卸载未完成";
                statusLabel.ForeColor = ok ? Program.Success : Program.Danger;
                AppendResultList(result, "removed", "已移除：");
                AppendResultList(result, "kept", "已保留：");
                AppendResultList(result, "warnings", "提示：");
                if (result.ContainsKey("message")) { AppendLog(""); AppendLog(Convert.ToString(result["message"])); }
                keptDirectory = FirstKeptDirectory(result);
                if (!ok && result.ContainsKey("message"))
                    MessageBox.Show(this, Convert.ToString(result["message"]), "卸载未完成", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            catch (Exception ex)
            {
                statusLabel.Text = "结果读取失败";
                statusLabel.ForeColor = Program.Danger;
                AppendLog("无法解析卸载结果：" + ex.Message);
            }
            ShowStep(2);
            closeButton.Visible = true;
            openKeptButton.Visible = !string.IsNullOrEmpty(keptDirectory) && Directory.Exists(keptDirectory);
        }

        private void AppendResultList(Dictionary<string, object> result, string key, string caption)
        {
            if (!result.ContainsKey(key)) return;
            var list = result[key] as System.Collections.IList;
            if (list == null || list.Count == 0) return;
            AppendLog(caption);
            foreach (object item in list) AppendLog("  - " + Convert.ToString(item));
        }

        private static string FirstKeptDirectory(Dictionary<string, object> result)
        {
            if (!result.ContainsKey("kept")) return null;
            var list = result["kept"] as System.Collections.IList;
            if (list == null) return null;
            foreach (object item in list)
            {
                string text = Convert.ToString(item);
                int index = text.IndexOf("：");
                string path = index >= 0 ? text.Substring(index + 1).Trim() : text.Trim();
                if (Directory.Exists(path)) return path;
            }
            return null;
        }

        private void ScheduleSelfCleanup()
        {
            try
            {
                if (!options.Relocated) return;
                string dir = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\');
                if (!dir.StartsWith(Path.GetTempPath(), StringComparison.OrdinalIgnoreCase)) return;
                var info = new ProcessStartInfo("cmd.exe", "/c ping -n 2 127.0.0.1 >nul & rmdir /s /q \"" + dir + "\"")
                { UseShellExecute = false, CreateNoWindow = true };
                Process.Start(info);
            }
            catch { }
        }
    }

    internal static class CoreRunner
    {
        internal static string Run(string root, bool removeFiles, bool keepJobs, bool keepTemplates, bool dryRun, Action<string> log)
        {
            root = Path.GetFullPath(root).TrimEnd('\\');
            string coreSource = Path.Combine(root, "Install-Station.ps1");
            if (!File.Exists(coreSource)) throw new InvalidOperationException("安装目录缺少 Install-Station.ps1，无法执行卸载。");
            string work = Path.Combine(Path.GetTempPath(), "bearlp-Uninstall-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(work);
            try
            {
                string core = Path.Combine(work, "Install-Station.ps1");
                File.Copy(coreSource, core, false);
                var request = new Dictionary<string, object>
                {
                    { "action", "uninstall" }, { "installRoot", root },
                    { "removeFiles", removeFiles }, { "keepJobs", keepJobs },
                    { "keepTemplates", keepTemplates }, { "force", false }, { "dryRun", dryRun }
                };
                string requestPath = Path.Combine(work, "request.json");
                string resultPath = Path.Combine(work, "result.json");
                File.WriteAllText(requestPath, new JavaScriptSerializer().Serialize(request), new UTF8Encoding(false));
                log("调用卸载核心：" + core);
                var start = new ProcessStartInfo("powershell.exe",
                    "-NoProfile -ExecutionPolicy Bypass -File \"" + core + "\" -RequestFile \"" + requestPath + "\" -ResultFile \"" + resultPath + "\"")
                {
                    UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
                    StandardOutputEncoding = new UTF8Encoding(false), StandardErrorEncoding = new UTF8Encoding(false)
                };
                using (var process = Process.Start(start))
                {
                    string output = process.StandardOutput.ReadToEnd();
                    string error = process.StandardError.ReadToEnd();
                    process.WaitForExit();
                    foreach (string line in output.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
                        if (!line.TrimStart().StartsWith("{")) log(line);
                    if (!File.Exists(resultPath))
                        throw new InvalidOperationException("卸载核心没有返回结果。" + (error.Length > 0 ? " " + error : ""));
                    return File.ReadAllText(resultPath, Encoding.UTF8);
                }
            }
            finally
            {
                try { if (Directory.Exists(work)) Directory.Delete(work, true); } catch { }
            }
        }
    }
}
