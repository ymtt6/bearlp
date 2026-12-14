using System;
using System.Collections;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Drawing.Printing;
using System.IO;
using System.Linq;
using System.Management;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using System.Windows.Forms;

[assembly: CompilationRelaxations(8)]
[assembly: RuntimeCompatibility(WrapNonExceptionThrows = true)]
[assembly: AssemblyVersion("2026.12.2.5")]
[assembly: AssemblyFileVersion("2026.12.2.5")]
[assembly: AssemblyTitle("bearlp 安装向导")]
[assembly: AssemblyProduct("bearlp")]
namespace bearlp.Setup
{
	internal sealed class PrinterRoute
	{
		public string key { get; set; }

		public string queue { get; set; }
	}
	internal sealed class InstallRequest
	{
		public string role { get; set; }

		public string localIP { get; set; }

		public string station { get; set; }

		public string cetaHost { get; set; }

		public string installRoot { get; set; }

		public string stationUser { get; set; }

		public List<PrinterRoute> printers { get; set; }

		public string templateSource { get; set; }

		public bool update { get; set; }

		public bool maintenanceConfirmed { get; set; }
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

		internal static readonly JavaScriptSerializer Json = new JavaScriptSerializer
		{
			MaxJsonLength = 4194304
		};

		internal static readonly Encoding Utf8 = new UTF8Encoding(false);

		internal static readonly string PackageRoot = AppDomain.CurrentDomain.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar);

		[STAThread]
		private static int Main(string[] args)
		{
			if (args.Length == 1 && args[0] == "--self-test")
			{
				return SelfTest();
			}
			bool flag = args.Contains("--preview-ui");
			string screenshot = null;
			int num = Array.IndexOf(args, "--screenshot");
			if (num >= 0 && num + 1 < args.Length)
			{
				screenshot = args[num + 1];
			}
			if (args.Any((string a) => a != "--preview-ui" && a != "--screenshot" && a != screenshot))
			{
				MessageBox.Show("安装向导支持直接启动，或 --preview-ui、--self-test。", "bearlp 安装向导");
				return 2;
			}
			if (screenshot != null && !flag)
			{
				MessageBox.Show("截图模式必须与 --preview-ui 一起使用。", "bearlp 安装向导");
				return 2;
			}
			Application.EnableVisualStyles();
			Application.SetCompatibleTextRenderingDefault(false);
			Application.Run(new SetupForm(flag, screenshot));
			return 0;
		}

		internal static bool ValidIPv4(string text)
		{
			IPAddress address;
			if (IPAddress.TryParse(text, out address) && address.AddressFamily == AddressFamily.InterNetwork && address.ToString() == text && !IPAddress.Any.Equals(address) && !IPAddress.Loopback.Equals(address) && address.GetAddressBytes()[0] != 127)
			{
				return address.GetAddressBytes()[0] < 224;
			}
			return false;
		}

		internal static string QuoteArgument(string text)
		{
			StringBuilder stringBuilder = new StringBuilder("\"");
			int num = 0;
			foreach (char c in text)
			{
				if (c == '\\')
				{
					num++;
					continue;
				}
				stringBuilder.Append('\\', (c == '"') ? (num * 2 + 1) : num);
				stringBuilder.Append(c);
				num = 0;
			}
			return stringBuilder.Append('\\', num * 2).Append('"').ToString();
		}

		internal static string Validate(InstallRequest request, IEnumerable<string> localAddresses, IEnumerable<string> installedQueues, bool checkLocalFiles)
		{
			if (request == null) return "安装请求为空。";
			if (!string.IsNullOrEmpty(request.role) && request.role != "receiver" && request.role != "sender")
				return "请选择有效的电脑用途。";
			try
			{
				string folder = Path.GetFullPath(request.installRoot ?? "").TrimEnd('\\');
				if (string.IsNullOrWhiteSpace(request.installRoot) || !Regex.IsMatch(folder, @"^[A-Za-z]:\\.+") || folder.Length > 180)
					return "安装目录须为本机磁盘上的独立文件夹，且路径不能超过 180 字符。";
			}
			catch { return "安装目录格式无效。"; }
			if (request.role == "sender") return null;
			if (!ValidIPv4(request.localIP))
			{
				return "请选择有效的本机 IPv4 地址。";
			}
			if (!localAddresses.Contains(request.localIP, StringComparer.Ordinal))
			{
				return "所选 IP 不属于当前工控机，请先检查 Windows 网卡设置。";
			}
			if (!ValidIPv4(request.cetaHost))
			{
				return "请填写允许访问此工位的电脑 IPv4 地址。";
			}
			if (string.IsNullOrWhiteSpace(request.station) || !Regex.IsMatch(request.station, "^[A-Za-z0-9][A-Za-z0-9_.-]{0,127}$"))
			{
				return "请填写工位编码（字母、数字、下划线、点或连字符），例如 D_SNM_003。";
			}
			if (string.IsNullOrWhiteSpace(request.stationUser) || request.stationUser.Any(char.IsControl))
			{
				return "请选择实际登录工控机并使用打印机的 Windows 账户。";
			}
			try
			{
				string text = Path.GetFullPath(request.installRoot ?? "").TrimEnd('\\');
				if (!Regex.IsMatch(text, "^[A-Za-z]:\\\\.+") || text == Path.GetPathRoot(text).TrimEnd('\\'))
				{
					return "安装目录须为本机磁盘上的独立文件夹。";
				}
				if (text.Length > 180)
				{
					return "安装目录路径过长，请选择较短的本机路径。";
				}
			}
			catch
			{
				return "安装目录格式无效。";
			}
			if (request.printers == null || request.printers.Count == 0)
			{
				return "请至少添加一台 Windows 打印机。";
			}
			HashSet<string> hashSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			foreach (PrinterRoute printer in request.printers)
			{
				if (string.IsNullOrWhiteSpace(printer.key) || printer.key.Length > 128 || printer.key != printer.key.Trim() || printer.key.Any(char.IsControl))
				{
					return "CETA 打印机名称不能为空，不能含首尾空格或控制字符。";
				}
				if (!hashSet.Add(printer.key))
				{
					return "CETA 打印机名称重复，请为每条映射设置不同名称。";
				}
				if (string.IsNullOrWhiteSpace(printer.queue) || !installedQueues.Contains(printer.queue, StringComparer.OrdinalIgnoreCase))
				{
					return "所选 Windows 打印队列不存在，请安装驱动后刷新打印机列表。";
				}
			}
			if (checkLocalFiles && !string.IsNullOrWhiteSpace(request.templateSource) && !Directory.Exists(request.templateSource))
			{
				return "模板来源文件夹不存在。可以留空，安装后再添加模板。";
			}
			return null;
		}

		internal static bool MaintenanceRequired(bool hasInstall, bool? taskRunning)
		{
			if (hasInstall)
			{
				return taskRunning != false;
			}
			return false;
		}

		internal static string InstallationTaskName(string root, string address)
		{
			string fallback = "CETA-bearlp-" + address.Split('.').Last();
			string marker = Path.Combine(root, ".setup-owner.json");
			if (!File.Exists(marker)) return fallback;
			var owner = Json.Deserialize<Dictionary<string, object>>(File.ReadAllText(marker, Utf8));
			// Compatibility: early owner markers identified old installs through the engine path.
			if (!owner.ContainsKey("taskName") && File.Exists(Path.Combine(root, "Runtime", "LabelPrint.exe")) && owner.ContainsKey("localIP") && ValidIPv4(Convert.ToString(owner["localIP"])))
				fallback = "CETA-LabelPrint-" + Convert.ToString(owner["localIP"]).Split('.').Last();
			string task = owner.ContainsKey("taskName") ? Convert.ToString(owner["taskName"]) : fallback;
			// Compatibility: an existing installation keeps its recorded OS resource identity.
			if (!owner.ContainsKey("root") || !string.Equals(Path.GetFullPath(Convert.ToString(owner["root"])).TrimEnd('\\'), Path.GetFullPath(root).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase) || !Regex.IsMatch(task, @"^CETA-(bearlp|LabelPrint)-[A-Za-z0-9._-]+$"))
				throw new InvalidDataException("安装归属标记与目录不一致。");
			return task;
		}

		internal static string ValidateResult(Dictionary<string, object> result, InstallRequest request, int exitCode)
		{
			if (exitCode != 0)
			{
				return "安装程序退出码为 " + exitCode + "，未确认安装成功。请查看安装日志。";
			}
			object value;
			if (result == null || !result.TryGetValue("ok", out value) || !(value is bool))
			{
				return "安装程序返回了无效结果。";
			}
			if (!(bool)value)
			{
				return null;
			}
			try
			{
				string text = Path.GetFullPath(request.installRoot).TrimEnd('\\');
				string b = Path.GetFullPath(Convert.ToString(result["installRoot"])).TrimEnd('\\');
				string a = Path.GetFullPath(Convert.ToString(result["templateDirectory"])).TrimEnd('\\');
				bool sender = request.role == "sender";
				if (result.ContainsKey("role") && Convert.ToString(result["role"]) != (sender ? "sender" : "receiver"))
					return "安装结果的电脑用途与本次选择不一致。";
				if (sender)
				{
					if (!result.ContainsKey("role") || !string.Equals(text, b, StringComparison.OrdinalIgnoreCase) ||
						!string.Equals(a, Path.Combine(text, "Runtime", "template"), StringComparison.OrdinalIgnoreCase) ||
						(result.ContainsKey("endpoint") && !string.IsNullOrEmpty(Convert.ToString(result["endpoint"]))) ||
						(result.ContainsKey("taskName") && !string.IsNullOrEmpty(Convert.ToString(result["taskName"]))))
						return "远程电脑安装结果与所选目录或用途不一致。";
					return null;
				}
				string b2 = "http://" + request.localIP + ":18190/";
				string configPath = Path.Combine(text, "station-agent.json");
				if (request.update && File.Exists(configPath))
				{
					var config = Json.Deserialize<Dictionary<string, object>>(File.ReadAllText(configPath, Utf8));
					Uri endpoint;
					if (config.ContainsKey("listenUrl") && Uri.TryCreate(Convert.ToString(config["listenUrl"]), UriKind.Absolute, out endpoint) && endpoint.Scheme == "http" && endpoint.Host == request.localIP)
						b2 = endpoint.AbsoluteUri;
				}
				if (!string.Equals(text, b, StringComparison.OrdinalIgnoreCase) || !string.Equals(Convert.ToString(result["station"]), request.station, StringComparison.Ordinal) || !string.Equals(Convert.ToString(result["endpoint"]), b2, StringComparison.Ordinal) || !string.Equals(a, Path.Combine(text, "Runtime", "template"), StringComparison.OrdinalIgnoreCase) || !string.Equals(Convert.ToString(result["taskName"]), InstallationTaskName(text, request.localIP), StringComparison.Ordinal))
				{
					return "安装结果与本次工位、接收地址或安装目录不一致，未启用后续操作。请核对日志。";
				}
			}
			catch
			{
				return "安装结果缺少有效的工位、接收地址或安装目录。";
			}
			return null;
		}

		private static int SelfTest()
		{
			try
			{
				InstallRequest installRequest = new InstallRequest();
				installRequest.localIP = "192.168.180.185";
				installRequest.station = "D_SNM_003";
				installRequest.cetaHost = "192.168.15.231";
				installRequest.installRoot = "C:\\ProgramData\\CETA-bearlp-185";
				installRequest.stationUser = "PC\\Operator";
				installRequest.templateSource = "";
				installRequest.printers = new List<PrinterRoute>
				{
					new PrinterRoute
					{
						key = "标签机",
						queue = "ZDesigner Test"
					}
				};
				InstallRequest installRequest2 = installRequest;
				string[] array = new string[1] { installRequest2.localIP };
				string[] installedQueues = new string[1] { "ZDesigner Test" };
				Assert(Validate(installRequest2, array, installedQueues, false) == null, "valid-request");
				installRequest2.station = "";
				Assert(Validate(installRequest2, array, installedQueues, false) != null, "missing-station");
				installRequest2.station = "D_SNM_003";
				installRequest2.printers.Add(new PrinterRoute
				{
					key = "标签机",
					queue = "ZDesigner Test"
				});
				Assert(Validate(installRequest2, array, installedQueues, false) != null, "duplicate-key");
				installRequest2.printers.RemoveAt(1);
				installRequest2.localIP = "192.168.180.193";
				Assert(Validate(installRequest2, array, installedQueues, false) != null, "nonlocal-address");
				installRequest2.localIP = array[0];
				installRequest2.installRoot = "C:\\";
				Assert(Validate(installRequest2, array, installedQueues, false) != null, "drive-root");
				installRequest2.installRoot = "C:\\ProgramData\\CETA-bearlp-185";
				Assert(!ValidIPv4("127.0.0.1") && !ValidIPv4("0.0.0.0") && !ValidIPv4("224.0.0.1"), "ipv4-limits");
				Assert(QuoteArgument("C:\\with space\\") == "\"C:\\with space\\\\\"", "quote-trailing-slash");
				string text = Json.Serialize(installRequest2);
				InstallRequest installRequest3 = Json.Deserialize<InstallRequest>(text);
				Assert(installRequest3.station == "D_SNM_003" && installRequest3.printers[0].key == "标签机", "json-round-trip");
				Assert(!text.Contains("apiKey"), "request-has-no-secret");
				Assert(MaintenanceRequired(true, true) && MaintenanceRequired(true, null) && !MaintenanceRequired(true, false) && !MaintenanceRequired(false, true), "maintenance-state");
				installRequest2.update = true;
				installRequest2.maintenanceConfirmed = true;
				installRequest3 = Json.Deserialize<InstallRequest>(Json.Serialize(installRequest2));
				Assert(installRequest3.update && installRequest3.maintenanceConfirmed, "maintenance-request-round-trip");
				Dictionary<string, object> dictionary = new Dictionary<string, object>();
				dictionary.Add("ok", true);
				dictionary.Add("station", installRequest2.station);
				dictionary.Add("endpoint", "http://192.168.180.185:18190/");
				dictionary.Add("installRoot", installRequest2.installRoot);
				dictionary.Add("templateDirectory", Path.Combine(installRequest2.installRoot, "Runtime", "template"));
				dictionary.Add("taskName", "CETA-bearlp-185");
				Dictionary<string, object> dictionary2 = dictionary;
				Assert(ValidateResult(dictionary2, installRequest2, 0) == null, "matching-result");
				Assert(ValidateResult(dictionary2, installRequest2, 1) != null, "nonzero-exit-fails");
				dictionary2["station"] = "D_CNMSAMPLEF_001";
				Assert(ValidateResult(dictionary2, installRequest2, 0) != null, "wrong-station-result");
				dictionary2["station"] = installRequest2.station;
				dictionary2["endpoint"] = "http://192.168.180.193:18190/";
				Assert(ValidateResult(dictionary2, installRequest2, 0) != null, "wrong-endpoint-result");
				dictionary2["endpoint"] = "http://192.168.180.185:18190/";
				dictionary2["installRoot"] = "C:\\ProgramData\\CETA-bearlp-193";
				Assert(ValidateResult(dictionary2, installRequest2, 0) != null, "wrong-root-result");
				dictionary2["installRoot"] = installRequest2.installRoot;
				dictionary2["templateDirectory"] = "C:\\Windows";
				Assert(ValidateResult(dictionary2, installRequest2, 0) != null, "wrong-template-directory-result");
				Console.WriteLine(Json.Serialize(new
				{
					ok = true,
					checks = 17,
					installationExecuted = false,
					printingExecuted = false
				}));
				return 0;
			}
			catch (Exception ex)
			{
				Console.Error.WriteLine("Self-test failed: " + ex.Message);
				return 1;
			}
		}

		private static void Assert(bool condition, string name)
		{
			if (!condition)
			{
				throw new InvalidOperationException(name);
			}
		}
	}
	internal sealed class SetupForm : Form
	{
		private readonly bool previewOnly;

		private readonly string screenshotPath;

		private readonly List<string> localIPs = new List<string>();

		private readonly List<string> queueNames = new List<string>();

		private readonly ComboBox ip = new ComboBox();

		private readonly RadioButton receiverRole = new RadioButton();
		private readonly RadioButton senderRole = new RadioButton();
		private readonly TabPage roleTab = new TabPage("1  电脑用途");
		private TableLayoutPanel configuration;
		private readonly Label roleHelp = new Label();
		private readonly Label doneHelp = new Label();
		private bool roleConflict;
		private float layoutScale = 1f;
		private bool senderMode { get { return senderRole.Checked; } }

		private readonly ComboBox queue = new ComboBox();

		private readonly TextBox station = new TextBox();

		private readonly TextBox ceta = new TextBox();

		private readonly TextBox root = new TextBox();

		private readonly TextBox user = new TextBox();

		private readonly TextBox source = new TextBox();

		private readonly TextBox printerKey = new TextBox();

		private readonly DataGridView routes = new DataGridView();

		private readonly Label detected = new Label();

		private readonly Label status = new Label();

		private readonly TextBox summary = new TextBox();

		private readonly CheckBox maintenance = new CheckBox();

		private readonly Button install = new Button();

		private readonly Button openEditor = new Button();

		private readonly Button openTemplates = new Button();

		private readonly Button copyEndpoint = new Button();

		private readonly Button copyKey = new Button();

		private readonly Button openSummary = new Button();

		private readonly TextBox log = new TextBox();

		private readonly TabControl tabs = new TabControl();

		private readonly TabPage configTab = new TabPage("2  安装配置");

		private readonly TabPage logTab = new TabPage("3  安装过程");

		private readonly TabPage doneTab = new TabPage("4  完成后操作");

		private readonly Panel bottom = new Panel();

		private bool loading;

		private bool busy;

		private bool existing;

		private bool requiresMaintenance;

		private string autoRoot;

		private string detectedRoot;

		private Dictionary<string, object> lastResult;

		private InstallRequest lastRequest;

		internal SetupForm(bool preview, string screenshot)
		{
			previewOnly = preview;
			screenshotPath = screenshot;
			Text = "bearlp 安装向导" + (preview ? "  ·  界面预览" : "");
			Font = new Font("Microsoft YaHei UI", 9f);
			base.AutoScaleDimensions = new SizeF(96f, 96f);
			base.AutoScaleMode = AutoScaleMode.Dpi;
			MinimumSize = new Size(980, 670);
			base.Size = new Size(1120, 710);
			base.StartPosition = FormStartPosition.CenterScreen;
			BackColor = Color.White;
			Icon = Program.BrandIcon();
			BuildLayout();
			loading = true;
			LoadLocalInventory();
			ip.Text = (localIPs.Contains("192.168.180.185") ? "192.168.180.185" : (localIPs.FirstOrDefault() ?? "192.168.180.185"));
			station.Text = "D_SNM_003";
			ceta.Text = "192.168.15.231";
			user.Text = (preview ? "DESKTOP\\Administrator" : InteractiveUser());
			autoRoot = DefaultRoot(ip.Text);
			root.Text = autoRoot;
			source.Text = Path.Combine(Program.PackageRoot, "Runtime", "template");
			if (!preview && !Directory.Exists(source.Text))
			{
				source.Text = "";
			}
			if (queue.Items.Count > 0)
			{
				queue.SelectedIndex = 0;
			}
			if (queue.SelectedItem != null)
			{
				AddRoute(queue.Text, queue.Text);
			}
			loading = false;
			ApplyRole();
			if (preview)
			{
				detected.Text = "预览模式：模拟设备，仅检查界面，不执行安装或打印。";
			}
			else
			{
				DetectExisting();
			}
			UpdateInstallButton();
			base.Shown += delegate
			{
				using (Graphics graphics = CreateGraphics()) layoutScale = graphics.DpiX / 96f;
				UpdateRoleRows();
				UpdateInstallButton();
				if (screenshotPath != null)
				{
					Timer timer = new Timer
					{
						Interval = 350
					};
					timer.Tick += delegate
					{
						timer.Stop();
						try
						{
							string fullPath = Path.GetFullPath(screenshotPath);
							Directory.CreateDirectory(Path.GetDirectoryName(fullPath));
							using (Bitmap bitmap = new Bitmap(base.Width, base.Height))
							{
								DrawToBitmap(bitmap, new Rectangle(Point.Empty, base.Size));
								bitmap.Save(fullPath, ImageFormat.Png);
							}
						}
						catch (Exception ex)
						{
							MessageBox.Show(ex.Message, "截图失败");
						}
						Close();
						timer.Dispose();
					};
					timer.Start();
				}
			};
			base.FormClosing += delegate(object sender, FormClosingEventArgs e)
			{
				if (busy)
				{
					e.Cancel = true;
					MessageBox.Show(this, "安装正在执行，请等待结果后再关闭。", "安装进行中", MessageBoxButtons.OK, MessageBoxIcon.Asterisk);
				}
			};
		}

		private void BuildLayout()
		{
			Label label = new Label();
			label.Text = "bearlp · 选择这台电脑的用途";
			label.AutoSize = false;
			label.Dock = DockStyle.Top;
			label.Height = 48;
			label.Padding = new Padding(62, 12, 0, 0);
			var brandLogo = new PictureBox { Image = Program.BrandLogo(), SizeMode = PictureBoxSizeMode.Zoom, Location = new Point(18, 7), Size = new Size(34, 34) };
			brandLogo.Disposed += delegate { brandLogo.Image.Dispose(); };
			label.Controls.Add(brandLogo);
			label.Font = new Font(Font.FontFamily, 16f, FontStyle.Bold);
			Label value = label;
			Label label2 = new Label();
			label2.Text = "同一个安装包，可安装连接打印机的接收工位，或发送打印任务的远程客户端。";
			label2.Dock = DockStyle.Top;
			label2.Height = 34;
			label2.Padding = new Padding(19, 4, 0, 0);
			label2.ForeColor = Color.FromArgb(70, 70, 70);
			Label value2 = label2;
			bottom.Dock = DockStyle.Bottom;
			bottom.Height = 58;
			bottom.Padding = new Padding(18, 8, 18, 8);
			install.Text = "安装并检查";
			install.Width = 142;
			install.Dock = DockStyle.Right;
			install.BackColor = Color.FromArgb(30, 90, 160);
			install.ForeColor = Color.White;
			install.FlatStyle = FlatStyle.Flat;
			install.Click += delegate
			{
				if (tabs.SelectedTab == roleTab) { tabs.SelectedTab = configTab; return; }
				BeginInstall();
			};
			status.Dock = DockStyle.Fill;
			status.TextAlign = ContentAlignment.MiddleLeft;
			status.Text = "尚未安装。填写配置后开始。";
			bottom.Controls.Add(status);
			bottom.Controls.Add(install);
			tabs.Dock = DockStyle.Fill;
			tabs.Padding = new Point(18, 7);
			tabs.TabPages.AddRange(new TabPage[4] { roleTab, configTab, logTab, doneTab });
			tabs.SelectedIndexChanged += delegate { UpdateInstallButton(); };
			tabs.Selecting += delegate(object sender, TabControlCancelEventArgs e)
			{
				if ((busy && e.TabPage != logTab) || (!busy && lastResult == null && (e.TabPage == logTab || e.TabPage == doneTab))) e.Cancel = true;
			};
			foreach (TabPage tabPage in tabs.TabPages)
			{
				tabPage.BackColor = Color.White;
				tabPage.Padding = new Padding(14, 10, 14, 10);
			}
			base.Controls.Add(tabs);
			base.Controls.Add(bottom);
			base.Controls.Add(value2);
			base.Controls.Add(value);
			var choices = new TableLayoutPanel { Dock = DockStyle.Top, Height = 330, ColumnCount = 1, RowCount = 5, Padding = new Padding(24, 16, 24, 0) };
			choices.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));
			choices.RowStyles.Add(new RowStyle(SizeType.Absolute, 70));
			choices.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));
			choices.RowStyles.Add(new RowStyle(SizeType.Absolute, 70));
			choices.RowStyles.Add(new RowStyle(SizeType.Absolute, 60));
			receiverRole.Text = "打印电脑（连接打印机）";
			senderRole.Text = "远程电脑（发送打印任务）";
			foreach (var choice in new[] { receiverRole, senderRole })
			{
				choice.Dock = DockStyle.Fill;
				choice.Font = new Font(Font.FontFamily, 13f, FontStyle.Bold);
				choice.CheckedChanged += delegate { if (!loading && configuration != null) ApplyRole(); };
			}
			receiverRole.Checked = true;
			choices.Controls.Add(receiverRole, 0, 0);
			choices.Controls.Add(new Label { Text = "这台电脑连接标签打印机，负责接收任务并实际打印。\r\n安装客户端和工位接收程序；需要配置本机地址、允许访问的电脑及打印机。", Dock = DockStyle.Fill, Padding = new Padding(24, 4, 0, 0) }, 0, 1);
			choices.Controls.Add(senderRole, 0, 2);
			choices.Controls.Add(new Label { Text = "从这台电脑向打印电脑发送任务。\r\n仅安装客户端，无需本地打印机；使用时填写打印电脑的工位地址和密钥。", Dock = DockStyle.Fill, Padding = new Padding(24, 4, 0, 0) }, 0, 3);
			choices.Controls.Add(new Label { Text = "选择后点击“下一步”。打印电脑也保留本地设计、打印和远程发送能力。", Dock = DockStyle.Fill, ForeColor = Color.FromArgb(80, 80, 80) }, 0, 4);
			roleTab.Controls.Add(choices);
			TableLayoutPanel tableLayoutPanel = new TableLayoutPanel();
			tableLayoutPanel.Dock = DockStyle.Fill;
			tableLayoutPanel.ColumnCount = 4;
			tableLayoutPanel.RowCount = 10;
			tableLayoutPanel.Padding = new Padding(0);
			tableLayoutPanel.AutoScroll = true;
			TableLayoutPanel tableLayoutPanel2 = tableLayoutPanel;
			configuration = tableLayoutPanel2;
			tableLayoutPanel2.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 116f));
			tableLayoutPanel2.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 55f));
			tableLayoutPanel2.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 112f));
			tableLayoutPanel2.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 45f));
			int[] array = new int[10] { 34, 34, 34, 34, 30, 34, 30, 114, 30, 36 };
			foreach (int num in array)
			{
				tableLayoutPanel2.RowStyles.Add(new RowStyle(SizeType.Absolute, num));
			}
			configTab.Controls.Add(tableLayoutPanel2);
			AddLabel(tableLayoutPanel2, "本机 IPv4", 0, 0);
			AddField(tableLayoutPanel2, ip, 1, 0);
			ip.DropDownStyle = ComboBoxStyle.DropDown;
			AddLabel(tableLayoutPanel2, "工位编码", 2, 0);
			AddField(tableLayoutPanel2, station, 3, 0);
			AddLabel(tableLayoutPanel2, "允许电脑 IPv4", 0, 1);
			AddField(tableLayoutPanel2, ceta, 1, 1);
			AddLabel(tableLayoutPanel2, "Windows 账户", 2, 1);
			AddField(tableLayoutPanel2, user, 3, 1);
			AddLabel(tableLayoutPanel2, "安装目录", 0, 2);
			Control control = FolderInput(root, delegate
			{
				DetectExisting();
			});
			tableLayoutPanel2.Controls.Add(control, 1, 2);
			tableLayoutPanel2.SetColumnSpan(control, 3);
			AddLabel(tableLayoutPanel2, "导入 XML 目录", 0, 3);
			Control control2 = FolderInput(source, null);
			tableLayoutPanel2.Controls.Add(control2, 1, 3);
			tableLayoutPanel2.SetColumnSpan(control2, 3);
			detected.AutoSize = false;
			detected.Dock = DockStyle.Fill;
			detected.ForeColor = Color.FromArgb(80, 80, 80);
			detected.TextAlign = ContentAlignment.MiddleLeft;
			tableLayoutPanel2.Controls.Add(detected, 0, 4);
			tableLayoutPanel2.SetColumnSpan(detected, 4);
			AddLabel(tableLayoutPanel2, "Windows 打印机", 0, 5);
			AddField(tableLayoutPanel2, queue, 1, 5);
			queue.DropDownStyle = ComboBoxStyle.DropDownList;
			FlowLayoutPanel flowLayoutPanel = new FlowLayoutPanel();
			flowLayoutPanel.Dock = DockStyle.Fill;
			flowLayoutPanel.WrapContents = false;
			flowLayoutPanel.Margin = new Padding(0);
			FlowLayoutPanel flowLayoutPanel2 = flowLayoutPanel;
			Button button = new Button();
			button.Text = "刷新打印机";
			button.AutoSize = true;
			button.Height = 28;
			Button button2 = button;
			button2.Click += delegate
			{
				RefreshPrinters();
			};
			flowLayoutPanel2.Controls.Add(button2);
			tableLayoutPanel2.Controls.Add(flowLayoutPanel2, 2, 5);
			tableLayoutPanel2.SetColumnSpan(flowLayoutPanel2, 2);
			AddLabel(tableLayoutPanel2, "逻辑打印机名", 0, 6);
			AddField(tableLayoutPanel2, printerKey, 1, 6);
			FlowLayoutPanel flowLayoutPanel3 = new FlowLayoutPanel();
			flowLayoutPanel3.Dock = DockStyle.Fill;
			flowLayoutPanel3.WrapContents = false;
			flowLayoutPanel3.Margin = new Padding(0);
			FlowLayoutPanel flowLayoutPanel4 = flowLayoutPanel3;
			Button button3 = new Button();
			button3.Text = "加入列表";
			button3.Width = 82;
			button3.Height = 27;
			Button button4 = button3;
			Button button5 = new Button();
			button5.Text = "移除选中";
			button5.Width = 82;
			button5.Height = 27;
			Button button6 = button5;
			button4.Click += delegate
			{
				AddRoute(printerKey.Text.Trim(), queue.Text);
			};
			button6.Click += delegate
			{
				foreach (DataGridViewRow selectedRow in routes.SelectedRows)
				{
					if (!selectedRow.IsNewRow)
					{
						routes.Rows.Remove(selectedRow);
					}
				}
			};
			flowLayoutPanel4.Controls.Add(button4);
			flowLayoutPanel4.Controls.Add(button6);
			tableLayoutPanel2.Controls.Add(flowLayoutPanel4, 2, 6);
			tableLayoutPanel2.SetColumnSpan(flowLayoutPanel4, 2);
			routes.Dock = DockStyle.Fill;
			routes.AllowUserToAddRows = false;
			routes.AllowUserToDeleteRows = false;
			routes.RowHeadersVisible = false;
			routes.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
			routes.MultiSelect = false;
			routes.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
			routes.BackgroundColor = Color.White;
			routes.BorderStyle = BorderStyle.FixedSingle;
			routes.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.AutoSize;
			routes.Columns.Add(new DataGridViewTextBoxColumn
			{
				Name = "key",
				HeaderText = "远程调用使用的打印机名称",
				FillWeight = 45f
			});
			routes.Columns.Add(new DataGridViewTextBoxColumn
			{
				Name = "queue",
				HeaderText = "本机 Windows 打印队列",
				FillWeight = 55f,
				ReadOnly = true
			});
			tableLayoutPanel2.Controls.Add(routes, 0, 7);
			tableLayoutPanel2.SetColumnSpan(routes, 4);
			Label label3 = roleHelp;
			label3.Text = "默认两侧同名；可编辑左侧名称。一台电脑可登记多台打印机，发送端按任务选择。";
			label3.Dock = DockStyle.Fill;
			label3.TextAlign = ContentAlignment.MiddleLeft;
			label3.ForeColor = Color.FromArgb(80, 80, 80);
			Label control3 = label3;
			tableLayoutPanel2.Controls.Add(control3, 0, 8);
			tableLayoutPanel2.SetColumnSpan(control3, 4);
			maintenance.Text = "已暂停此工位扫码下发，并确认在途打印任务已完成";
			maintenance.Dock = DockStyle.Fill;
			maintenance.Visible = false;
			maintenance.CheckedChanged += delegate
			{
				UpdateInstallButton();
			};
			tableLayoutPanel2.Controls.Add(maintenance, 0, 9);
			tableLayoutPanel2.SetColumnSpan(maintenance, 4);
			ip.SelectionChangeCommitted += delegate
			{
				ChangedIP();
			};
			ip.Validated += delegate
			{
				ChangedIP();
			};
			root.Validated += delegate
			{
				if (!loading)
				{
					DetectExisting();
				}
			};
			queue.SelectedIndexChanged += delegate
			{
				printerKey.Text = queue.Text;
			};
			log.Multiline = true;
			log.ReadOnly = true;
			log.ScrollBars = ScrollBars.Both;
			log.WordWrap = false;
			log.Dock = DockStyle.Fill;
			log.Font = new Font("Consolas", 9f);
			log.BackColor = Color.FromArgb(248, 249, 250);
			logTab.Controls.Add(log);
			TableLayoutPanel tableLayoutPanel3 = new TableLayoutPanel();
			tableLayoutPanel3.Dock = DockStyle.Fill;
			tableLayoutPanel3.ColumnCount = 1;
			tableLayoutPanel3.RowCount = 3;
			TableLayoutPanel tableLayoutPanel4 = tableLayoutPanel3;
			tableLayoutPanel4.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
			tableLayoutPanel4.RowStyles.Add(new RowStyle(SizeType.Absolute, 46f));
			tableLayoutPanel4.RowStyles.Add(new RowStyle(SizeType.Absolute, 58f));
			summary.Dock = DockStyle.Fill;
			summary.Multiline = true;
			summary.ReadOnly = true;
			summary.ScrollBars = ScrollBars.Vertical;
			summary.WordWrap = true;
			summary.BorderStyle = BorderStyle.None;
			summary.BackColor = Color.White;
			summary.Text = "安装成功后，这里会显示本机接收地址、工位、模板目录和下一步操作。";
			summary.Margin = new Padding(8, 12, 8, 8);
			summary.Font = new Font(Font.FontFamily, 10f);
			tableLayoutPanel4.Controls.Add(summary, 0, 0);
			FlowLayoutPanel flowLayoutPanel5 = new FlowLayoutPanel();
			flowLayoutPanel5.Dock = DockStyle.Fill;
			flowLayoutPanel5.WrapContents = false;
			FlowLayoutPanel flowLayoutPanel6 = flowLayoutPanel5;
			ConfigureAction(openEditor, "打开 bearlp", delegate
			{
				OpenInstalled("Runtime\\bearlp.exe");
			});
			ConfigureAction(openTemplates, "打开模板目录", delegate
			{
				OpenPath(ResultText("templateDirectory"));
			});
			ConfigureAction(copyEndpoint, "复制接收地址", delegate
			{
				CopyText(ResultText("endpoint"), false);
			});
			ConfigureAction(copyKey, "复制打印密钥", delegate
			{
				CopyApiKey();
			});
			ConfigureAction(openSummary, "查看配置摘要", delegate
			{
				ShowSummary();
			});
			flowLayoutPanel6.Controls.AddRange(new Control[5] { openEditor, openTemplates, copyEndpoint, copyKey, openSummary });
			tableLayoutPanel4.Controls.Add(flowLayoutPanel6, 0, 1);
			Label label4 = doneHelp;
			label4.Dock = DockStyle.Fill;
			label4.Padding = new Padding(8, 6, 8, 0);
			label4.Text = "安装后核对打印机驱动和纸型，再生成预览并受控试打。向导不会自动发送打印任务。";
			label4.ForeColor = Color.FromArgb(70, 70, 70);
			Label control4 = label4;
			tableLayoutPanel4.Controls.Add(control4, 0, 2);
			doneTab.Controls.Add(tableLayoutPanel4);
		}

		private void AddLabel(TableLayoutPanel grid, string text, int col, int row)
		{
			grid.Controls.Add(new Label
			{
				Text = text,
				Dock = DockStyle.Fill,
				TextAlign = ContentAlignment.MiddleLeft
			}, col, row);
		}

		private void AddField(TableLayoutPanel grid, Control control, int col, int row)
		{
			control.Dock = DockStyle.Fill;
			control.Margin = new Padding(2, 4, 8, 4);
			grid.Controls.Add(control, col, row);
		}

		private Control FolderInput(TextBox text, Action changed)
		{
			TableLayoutPanel tableLayoutPanel = new TableLayoutPanel();
			tableLayoutPanel.Dock = DockStyle.Fill;
			tableLayoutPanel.ColumnCount = 2;
			tableLayoutPanel.Margin = new Padding(2, 2, 8, 2);
			TableLayoutPanel tableLayoutPanel2 = tableLayoutPanel;
			tableLayoutPanel2.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
			tableLayoutPanel2.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 66f));
			text.Dock = DockStyle.Fill;
			text.Margin = new Padding(0, 3, 5, 0);
			Button button = new Button();
			button.Text = "浏览…";
			button.Dock = DockStyle.Fill;
			button.Margin = new Padding(0);
			Button button2 = button;
			button2.Click += delegate
			{
				using (FolderBrowserDialog folderBrowserDialog = new FolderBrowserDialog
				{
					Description = "选择本机文件夹",
					ShowNewFolderButton = true
				})
				{
					if (Directory.Exists(text.Text))
					{
						folderBrowserDialog.SelectedPath = text.Text;
					}
					if (folderBrowserDialog.ShowDialog(this) == DialogResult.OK)
					{
						text.Text = folderBrowserDialog.SelectedPath;
						if (changed != null)
						{
							changed();
						}
					}
				}
			};
			tableLayoutPanel2.Controls.Add(text, 0, 0);
			tableLayoutPanel2.Controls.Add(button2, 1, 0);
			return tableLayoutPanel2;
		}

		private void ConfigureAction(Button button, string text, EventHandler handler)
		{
			button.Text = text;
			button.Width = 132;
			button.Height = 32;
			button.Enabled = false;
			button.Click += handler;
		}

		private void LoadLocalInventory()
		{
			localIPs.Clear();
			if (previewOnly)
			{
				localIPs.AddRange(new string[2] { "192.168.180.185", "192.168.100.2" });
			}
			else
			{
				NetworkInterface[] allNetworkInterfaces = NetworkInterface.GetAllNetworkInterfaces();
				foreach (NetworkInterface networkInterface in allNetworkInterfaces)
				{
					if (networkInterface.NetworkInterfaceType == NetworkInterfaceType.Loopback)
					{
						continue;
					}
					foreach (UnicastIPAddressInformation unicastAddress in networkInterface.GetIPProperties().UnicastAddresses)
					{
						if (unicastAddress.Address.AddressFamily == AddressFamily.InterNetwork && Program.ValidIPv4(unicastAddress.Address.ToString()))
						{
							localIPs.Add(unicastAddress.Address.ToString());
						}
					}
				}
			}
			ip.Items.Clear();
			ip.Items.AddRange(localIPs.Distinct().Cast<object>().ToArray());
			RefreshPrinters();
		}

		private void RefreshPrinters()
		{
			string text = queue.Text;
			queueNames.Clear();
			if (previewOnly)
			{
				queueNames.AddRange(new string[2] { "ZDesigner ZT411-300dpi ZPL", "ZDesigner ZT411-600dpi ZPL" });
			}
			else
			{
				foreach (string installedPrinter in PrinterSettings.InstalledPrinters)
				{
					queueNames.Add(installedPrinter);
				}
			}
			queue.Items.Clear();
			queue.Items.AddRange(queueNames.Cast<object>().ToArray());
			if (queueNames.Contains(text))
			{
				queue.SelectedItem = text;
			}
			else if (queue.Items.Count > 0)
			{
				queue.SelectedIndex = 0;
			}
		}

		private static string InteractiveUser()
		{
			try
			{
				using (ManagementObjectSearcher managementObjectSearcher = new ManagementObjectSearcher("SELECT UserName FROM Win32_ComputerSystem"))
				{
					foreach (ManagementObject item in managementObjectSearcher.Get())
					{
						string text = item["UserName"] as string;
						if (!string.IsNullOrWhiteSpace(text))
						{
							return text;
						}
					}
				}
			}
			catch
			{
			}
			return WindowsIdentity.GetCurrent().Name;
		}

		private static string DefaultRoot(string address)
		{
			string text = (Program.ValidIPv4(address) ? address.Split('.').Last() : "185");
			string canonical = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "CETA-bearlp-" + text);
			// Compatibility: discover the existing install, including a custom registered path.
			foreach (string identity in new[] { "CETA-bearlp-" + text, "CETA-LabelPrint-" + text })
			{
				try
				{
					using (var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\" + identity))
					{
						string candidate = key == null ? null : Convert.ToString(key.GetValue("InstallLocation"));
						if (MatchesExistingRoot(candidate, address)) return Path.GetFullPath(candidate).TrimEnd('\\');
					}
				}
				catch { }
			}
			if (MatchesExistingRoot(canonical, address)) return canonical;
			string legacy = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "CETA-LabelPrint-" + text);
			return MatchesExistingRoot(legacy, address) ? legacy : canonical;
		}

		private static bool MatchesExistingRoot(string path, string address)
		{
			try
			{
				if (string.IsNullOrWhiteSpace(path) || !Path.IsPathRooted(path)) return false;
				var config = Program.Json.Deserialize<Dictionary<string, object>>(File.ReadAllText(Path.Combine(path, "station-agent.json"), Program.Utf8));
				Uri endpoint;
				if (!config.ContainsKey("listenUrl") || !Uri.TryCreate(Convert.ToString(config["listenUrl"]), UriKind.Absolute, out endpoint) || endpoint.Host != address || endpoint.Scheme != "http") return false;
				Program.InstallationTaskName(path, address);
				return true;
			}
			catch { return false; }
		}

		private void ChangedIP()
		{
			if (!loading && !senderMode)
			{
				string text = DefaultRoot(ip.Text.Trim());
				if (root.Text == autoRoot || string.IsNullOrWhiteSpace(root.Text))
				{
					root.Text = text;
				}
				autoRoot = text;
				DetectExisting();
			}
		}

		private void AddRoute(string key, string name)
		{
			if (string.IsNullOrWhiteSpace(key) || string.IsNullOrWhiteSpace(name))
			{
				if (!loading)
				{
					MessageBox.Show(this, "请先选择 Windows 打印机并填写 CETA 名称。", "添加打印机");
				}
				return;
			}
			foreach (DataGridViewRow item in (IEnumerable)routes.Rows)
			{
				if (string.Equals(Convert.ToString(item.Cells[0].Value), key, StringComparison.OrdinalIgnoreCase))
				{
					if (!loading)
					{
						MessageBox.Show(this, "该 CETA 打印机名称已在列表中。", "添加打印机");
					}
					return;
				}
			}
			routes.Rows.Add(key, name);
		}

		private void DetectExisting(bool preserveConfirmation = false)
		{
			if (loading || previewOnly)
			{
				return;
			}
			string fullPath;
			try
			{
				fullPath = Path.GetFullPath(root.Text.Trim());
			}
			catch
			{
				detected.Text = "安装目录格式无效。";
				roleConflict = true;
				UpdateInstallButton();
				return;
			}
			roleConflict = false;
			string ownerPath = Path.Combine(fullPath, ".setup-owner.json");
			bool senderOwner = false;
			if (File.Exists(ownerPath))
			{
				try
				{
					var owner = Program.Json.Deserialize<Dictionary<string, object>>(File.ReadAllText(ownerPath, Program.Utf8));
					senderOwner = owner.ContainsKey("role") && Convert.ToString(owner["role"]) == "sender";
					if (!owner.ContainsKey("root") || !string.Equals(Path.GetFullPath(Convert.ToString(owner["root"])).TrimEnd('\\'), fullPath.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) roleConflict = true;
				}
				catch { roleConflict = true; }
			}
			bool receiverConfig = File.Exists(Path.Combine(fullPath, "station-agent.json"));
			if ((senderMode && receiverConfig) || (!senderMode && senderOwner)) roleConflict = true;
			if (roleConflict)
			{
				existing = false;
				requiresMaintenance = false;
				maintenance.Visible = maintenance.Checked = false;
				detected.Text = "目录用途或安装归属不匹配。请选择独立目录；已有安装不能直接切换电脑用途。";
				UpdateInstallButton();
				return;
			}
			if (senderMode)
			{
				existing = senderOwner;
				requiresMaintenance = false;
				maintenance.Visible = maintenance.Checked = false;
				detectedRoot = existing ? fullPath : null;
				detected.Text = existing ? "检测到远程客户端：更新程序并保留本地模板和用户数据。" : "仅安装远程客户端，无需配置本机打印机或接收接口。";
				UpdateInstallButton();
				return;
			}
			bool flag = preserveConfirmation && maintenance.Checked && string.Equals(fullPath, detectedRoot, StringComparison.OrdinalIgnoreCase);
			existing = File.Exists(Path.Combine(fullPath, "station-agent.json"));
			requiresMaintenance = false;
			if (!existing)
			{
				detected.Text = "首次安装：自动生成独立密钥。安装后，模板统一放在安装目录的 Runtime\\template。";
				detectedRoot = null;
			}
			else
			{
				bool? taskRunning = null;
				try { taskRunning = IsTaskRunning(Program.InstallationTaskName(fullPath, ip.Text.Trim())); }
				catch { }
				requiresMaintenance = Program.MaintenanceRequired(existing, taskRunning);
				detected.Text = (requiresMaintenance ? "检测到现有安装：升级会保留密钥、模板和任务回执。请先暂停扫码并确认在途任务已完成。" : "检测到现有安装：升级会保留密钥、模板和任务回执。");
				if (!string.Equals(fullPath, detectedRoot, StringComparison.OrdinalIgnoreCase))
				{
					try
					{
						Dictionary<string, object> dictionary = Program.Json.Deserialize<Dictionary<string, object>>(File.ReadAllText(Path.Combine(fullPath, "station-agent.json"), Program.Utf8));
						Uri result;
						if (!dictionary.ContainsKey("listenUrl") || !Uri.TryCreate(Convert.ToString(dictionary["listenUrl"]), UriKind.Absolute, out result) || result.Host != ip.Text.Trim())
						{
							detected.Text = "该安装目录属于另一个接收地址。请核对 IP 和目录，不要覆盖其他工控机的配置。";
							requiresMaintenance = true;
						}
						else
						{
							if (dictionary.ContainsKey("station"))
							{
								station.Text = Convert.ToString(dictionary["station"]);
							}
							if (dictionary.ContainsKey("cetaHost"))
							{
								ceta.Text = Convert.ToString(dictionary["cetaHost"]);
							}
							string path = Path.Combine(fullPath, "routes.json");
							if (File.Exists(path))
							{
								Dictionary<string, object> dictionary2 = Program.Json.Deserialize<Dictionary<string, object>>(File.ReadAllText(path, Program.Utf8));
								Dictionary<string, object> dictionary3 = (dictionary2.ContainsKey("printers") ? (dictionary2["printers"] as Dictionary<string, object>) : null);
								if (dictionary3 != null)
								{
									routes.Rows.Clear();
									foreach (KeyValuePair<string, object> item in dictionary3)
									{
										routes.Rows.Add(item.Key, Convert.ToString(item.Value));
									}
								}
							}
							source.Text = Path.Combine(fullPath, "Runtime", "template");
							detectedRoot = fullPath;
						}
					}
					catch
					{
						detected.Text = "检测到现有配置，但读取失败。请先核对安装目录中的 JSON 文件。";
						requiresMaintenance = true;
					}
				}
			}
			maintenance.Visible = requiresMaintenance;
			maintenance.Checked = flag && requiresMaintenance;
			UpdateInstallButton();
		}

		private static bool? IsTaskRunning(string taskName)
		{
			dynamic val = null;
			try
			{
				val = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service"));
				val.Connect();
				return (int)val.GetFolder("\\").GetTask(taskName).State == 4;
			}
			catch
			{
				return null;
			}
			finally
			{
				if (val != null)
				{
					try
					{
						Marshal.FinalReleaseComObject(val);
					}
					catch
					{
					}
				}
			}
		}

		private void UpdateInstallButton()
		{
			bool choosing = tabs.SelectedTab == roleTab;
			install.Enabled = !busy && (choosing || (!previewOnly && !roleConflict && (!requiresMaintenance || maintenance.Checked)));
			install.Text = choosing ? "下一步" : (previewOnly ? "预览模式" : (existing ? "更新并检查" : "安装并检查"));
		}

		private void ApplyRole()
		{
			if (busy || configuration == null) return;
			configuration.SuspendLayout();
			foreach (Control control in configuration.Controls)
			{
				int row = configuration.GetRow(control);
				control.Visible = !senderMode || row == 2 || row == 4 || row == 8;
			}
			UpdateRoleRows();
			roleHelp.Text = senderMode
				? "安装后打开桌面的“bearlp 远程打印”，在首页点击“远程打印”。\r\n向打印电脑的管理员获取工位地址和密钥，连接后选择远端打印机与模板，再填写数据、预览并提交。\r\n远程打印使用打印电脑上的模板，本机无需安装打印机驱动。"
				: "默认两侧同名；可编辑左侧名称。一台电脑可登记多台打印机，发送端按任务选择。";
			string nextRoot = senderMode ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "bearlp-Client") : DefaultRoot(ip.Text.Trim());
			if (root.Text == autoRoot || string.IsNullOrWhiteSpace(root.Text)) root.Text = nextRoot;
			autoRoot = nextRoot;
			existing = false;
			requiresMaintenance = roleConflict = false;
			detectedRoot = null;
			maintenance.Visible = maintenance.Checked = false;
			lastResult = null;
			lastRequest = null;
			summary.Text = "安装完成后，将在这里显示所选电脑用途和下一步操作。";
			UpdateResultActions();
			configuration.ResumeLayout(true);
			if (!previewOnly) DetectExisting();
			UpdateInstallButton();
		}

		private void UpdateRoleRows()
		{
			// Dynamic controls are created after WinForms' initial DPI pass. Size
			// absolute columns from the actual font so labels and Browse stay whole.
			configuration.ColumnStyles[0].Width = Math.Max(116f, TextRenderer.MeasureText("Windows 打印机", Font).Width + 14);
			configuration.ColumnStyles[2].Width = Math.Max(112f, TextRenderer.MeasureText("Windows 账户", Font).Width + 14);
			foreach (Control control in configuration.Controls)
			{
				var folder = control as TableLayoutPanel;
				if (folder != null && folder.ColumnCount == 2)
					folder.ColumnStyles[1].Width = Math.Max(66f, TextRenderer.MeasureText("浏览…", Font).Width + 24);
			}
			int[] heights = { 34, 34, 34, 34, 42, 34, 30, 114, 42, 36 };
			for (int row = 0; row < heights.Length; row++)
				configuration.RowStyles[row].Height = layoutScale * (senderMode ? (row == 2 ? 40 : row == 4 ? 54 : row == 8 ? 110 : 0) : heights[row]);
		}

		private void UpdateResultActions()
		{
			bool sender = ResultText("role") == "sender" || (lastResult == null && senderMode);
			bool success = lastResult != null && lastResult.ContainsKey("ok") && lastResult["ok"] is bool && (bool)lastResult["ok"];
			openEditor.Text = sender ? "打开远程客户端" : "打开 bearlp";
			openTemplates.Visible = copyEndpoint.Visible = copyKey.Visible = !sender;
			foreach (Button button in new[] { openEditor, openTemplates, copyEndpoint, copyKey, openSummary }) button.Enabled = success;
			doneHelp.Text = sender ? "在客户端首页点击“远程打印”，输入打印电脑提供的工位地址和密钥。" : "将接收地址和密钥提供给发送电脑。核对驱动、纸型及预览后，再受控试打。";
		}

		private InstallRequest ReadRequest()
		{
			routes.EndEdit();
			List<PrinterRoute> list = new List<PrinterRoute>();
			foreach (DataGridViewRow item in (IEnumerable)routes.Rows)
			{
				list.Add(new PrinterRoute
				{
					key = Convert.ToString(item.Cells[0].Value),
					queue = Convert.ToString(item.Cells[1].Value)
				});
			}
			InstallRequest installRequest = new InstallRequest();
			installRequest.role = senderMode ? "sender" : "receiver";
			installRequest.localIP = ip.Text.Trim();
			installRequest.station = station.Text.Trim();
			installRequest.cetaHost = ceta.Text.Trim();
			installRequest.installRoot = root.Text.Trim();
			installRequest.stationUser = user.Text.Trim();
			installRequest.printers = list;
			installRequest.templateSource = source.Text.Trim();
			installRequest.update = existing;
			installRequest.maintenanceConfirmed = requiresMaintenance && maintenance.Checked;
			if (senderMode)
			{
				installRequest.localIP = installRequest.station = installRequest.cetaHost = installRequest.stationUser = installRequest.templateSource = "";
				installRequest.printers.Clear();
			}
			return installRequest;
		}

		private void BeginInstall()
		{
			if (busy || previewOnly)
			{
				return;
			}
			DetectExisting(true);
			if (roleConflict) return;
			if (requiresMaintenance && !maintenance.Checked)
			{
				MessageBox.Show(this, "请先勾选已暂停扫码并确认在途任务完成。", "更新现有安装");
				return;
			}
			InstallRequest request = ReadRequest();
			string text = Program.Validate(request, localIPs, queueNames, true);
			if (text != null)
			{
				MessageBox.Show(this, text, "请检查安装配置", MessageBoxButtons.OK, MessageBoxIcon.Asterisk);
				return;
			}
			string script = Path.Combine(Program.PackageRoot, "Install-Station.ps1");
			if (!File.Exists(script))
			{
				MessageBox.Show(this, "接入包不完整：缺少 Install-Station.ps1。请完整解压接入包后运行。", "无法安装");
				return;
			}
			if (!new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator))
			{
				MessageBox.Show(this, "请右键安装向导，选择“以管理员身份运行”。", "需要管理员权限");
				return;
			}
			lastRequest = request;
			lastResult = null;
			log.Clear();
			busy = true;
			configTab.Enabled = false;
			install.Enabled = false;
			tabs.SelectedTab = logTab;
			status.Text = senderMode ? "正在安装远程客户端，请勿关闭窗口。" : "正在安装并检查本机接收端，请勿关闭窗口。";
			Button[] array = new Button[5] { openEditor, openTemplates, copyEndpoint, copyKey, openSummary };
			foreach (Button button in array)
			{
				button.Enabled = false;
			}
			BackgroundWorker worker = new BackgroundWorker();
			worker.DoWork += delegate(object sender, DoWorkEventArgs e)
			{
				e.Result = RunInstaller(script, request);
			};
			worker.RunWorkerCompleted += delegate(object sender, RunWorkerCompletedEventArgs e)
			{
				busy = false;
				configTab.Enabled = true;
				if (e.Error != null)
				{
					AppendLog("安装未完成：" + SafeLog(e.Error.Message));
					status.Text = "安装未完成，请查看日志。";
				}
				else
				{
					lastResult = e.Result as Dictionary<string, object>;
					if (lastResult != null && lastResult.ContainsKey("ok") && Convert.ToBoolean(lastResult["ok"]))
					{
						existing = true;
						detectedRoot = root.Text.Trim();
						DetectExisting();
						summary.Text = ResultSummary();
						tabs.SelectedTab = doneTab;
						status.Text = ResultWarnings().Any() ? "安装完成，有提示需核对。" : "安装和检查成功。";
						UpdateResultActions();
					}
					else
					{
						string text2 = ResultText("message");
						AppendLog(text2);
						status.Text = "安装未完成，请根据日志处理后重试。";
					}
				}
				UpdateInstallButton();
				worker.Dispose();
			};
			worker.RunWorkerAsync();
		}

		private Dictionary<string, object> RunInstaller(string script, InstallRequest request)
		{
			string text = Path.Combine(Path.GetTempPath(), "bearlp-Setup-" + Guid.NewGuid().ToString("N"));
			Directory.CreateDirectory(text);
			string text2 = Path.Combine(text, "request.json");
			string text3 = Path.Combine(text, "result.json");
			File.WriteAllText(text2, Program.Json.Serialize(request), Program.Utf8);
			string fileName = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "WindowsPowerShell", "v1.0", "powershell.exe");
			string[] array = new string[9] { "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", script, "-RequestFile", text2, "-ResultFile", text3 };
			ProcessStartInfo processStartInfo = new ProcessStartInfo(fileName, string.Join(" ", array.Select(Program.QuoteArgument)));
			processStartInfo.WorkingDirectory = Program.PackageRoot;
			processStartInfo.UseShellExecute = false;
			processStartInfo.CreateNoWindow = true;
			processStartInfo.RedirectStandardOutput = true;
			processStartInfo.RedirectStandardError = true;
			processStartInfo.StandardOutputEncoding = Program.Utf8;
			processStartInfo.StandardErrorEncoding = Program.Utf8;
			ProcessStartInfo startInfo = processStartInfo;
			Process process = new Process();
			process.StartInfo = startInfo;
			using (Process process2 = process)
			{
				process2.OutputDataReceived += delegate(object sender, DataReceivedEventArgs e)
				{
					if (e.Data != null)
					{
						AppendLog(e.Data);
					}
				};
				process2.ErrorDataReceived += delegate(object sender, DataReceivedEventArgs e)
				{
					if (e.Data != null)
					{
						AppendLog(e.Data);
					}
				};
				process2.Start();
				process2.BeginOutputReadLine();
				process2.BeginErrorReadLine();
				process2.WaitForExit();
				try
				{
					if (File.Exists(text3))
					{
						Dictionary<string, object> result = Program.Json.Deserialize<Dictionary<string, object>>(File.ReadAllText(text3, Program.Utf8));
						string text4 = Program.ValidateResult(result, request, process2.ExitCode);
						if (text4 != null)
						{
							Dictionary<string, object> dictionary = new Dictionary<string, object>();
							dictionary.Add("ok", false);
							dictionary.Add("message", text4);
							return dictionary;
						}
						return result;
					}
					Dictionary<string, object> dictionary2 = new Dictionary<string, object>();
					dictionary2.Add("ok", false);
					dictionary2.Add("message", "安装程序未返回结果，退出码 " + process2.ExitCode + "。请查看上方日志。");
					return dictionary2;
				}
				finally
				{
					try
					{
						if (File.Exists(text2))
						{
							File.Delete(text2);
						}
						if (File.Exists(text3))
						{
							File.Delete(text3);
						}
						Directory.Delete(text);
					}
					catch
					{
					}
				}
			}
		}

		private static string SafeLog(string text)
		{
			if (text == null)
			{
				return "";
			}
			if (!Regex.IsMatch(text, "(?i)(apikey|x-bearlp-key|password)\\s*['\"]?\\s*[:=]"))
			{
				return text;
			}
			return "[已隐藏密钥相关输出]";
		}

		private void AppendLog(string text)
		{
			if (base.IsDisposed || text == null)
			{
				return;
			}
			if (base.InvokeRequired)
			{
				try
				{
					BeginInvoke(new Action<string>(AppendLog), text);
					return;
				}
				catch (InvalidOperationException)
				{
					return;
				}
			}
			log.AppendText(SafeLog(text) + Environment.NewLine);
		}

		private string ResultText(string key)
		{
			if (lastResult == null || !lastResult.ContainsKey(key))
			{
				return "";
			}
			return Convert.ToString(lastResult[key]);
		}

		private IEnumerable<string> ResultWarnings()
		{
			object value;
			if (lastResult == null || !lastResult.TryGetValue("warnings", out value) || value == null)
			{
				return Enumerable.Empty<string>();
			}
			IEnumerable enumerable = value as IEnumerable;
			if (enumerable == null || value is string)
			{
				return new string[1] { SafeLog(Convert.ToString(value)) };
			}
			return (from x in enumerable.Cast<object>().Select(Convert.ToString)
				where !string.IsNullOrWhiteSpace(x)
				select x).Select(WarningText).ToArray();
		}

		private static string WarningText(string value)
		{
			if (value.StartsWith("Kept existing template without overwrite: ", StringComparison.Ordinal))
			{
				return "保留了已有同名模板，未用导入文件覆盖：" + value.Substring("Kept existing template without overwrite: ".Length);
			}
			if (value == "No usable XML templates are installed yet. Add templates before production use.")
			{
				return "当前没有有效 XML 模板，请添加模板并预览确认后再用于生产。";
			}
			return SafeLog(value);
		}

		private string ResultSummary()
		{
			if (ResultText("role") == "sender")
				return "远程电脑客户端已安装\r\n\r\n安装目录    " + ResultText("installRoot") +
					"\r\n\r\n1. 打开桌面的“bearlp 远程打印”。\r\n2. 在首页点击“远程打印”。\r\n3. 填写打印电脑提供的工位地址和密钥，点击“连接工位”。\r\n4. 选择远端打印机和模板，填写数据并生成预览。\r\n5. 核对预览后提交打印。\r\n\r\n本机无需连接打印机。生产模板由打印电脑提供。\r\n" + string.Join("\r\n", ResultWarnings());
			IEnumerable<string> values = Enumerable.Empty<string>();
			object value;
			if (lastResult != null && lastResult.TryGetValue("templates", out value) && value is IEnumerable && !(value is string))
			{
				values = ((IEnumerable)value).Cast<object>().Select(Convert.ToString);
			}
			return "打印电脑接收端已安装\r\n\r\n工位编码    " + ResultText("station") + "\r\n接收地址    " + ResultText("endpoint") + "\r\n安装目录    " + ResultText("installRoot") + "\r\n模板目录    " + ResultText("templateDirectory") + "\r\n启动任务    " + ResultText("taskName") + "\r\n\r\n可用模板    " + (values.Any() ? string.Join("、", values) : "暂无。请打开模板目录，添加有效 XML 后再查询。") + "\r\n\r\n运行账户需保持登录，接收任务需保持运行。\r\n将上方接收地址和本机打印密钥提供给远程电脑。\r\n远程客户端或浏览器可访问此工位；业务系统也可调用接口。\r\n\r\n" + (ResultWarnings().Any() ? ("需要核对的安装提示\r\n" + string.Join("\r\n", from x in ResultWarnings()
				select "• " + x)) : "");
		}

		private void OpenInstalled(string relative)
		{
			OpenPath(Path.Combine(ResultText("installRoot"), relative));
		}

		private void OpenPath(string path)
		{
			if (string.IsNullOrWhiteSpace(path))
			{
				return;
			}
			try
			{
				ProcessStartInfo processStartInfo = new ProcessStartInfo(path);
				processStartInfo.UseShellExecute = true;
				Process.Start(processStartInfo);
			}
			catch (Exception ex)
			{
				MessageBox.Show(this, "无法打开：" + ex.Message, "打开失败");
			}
		}

		private void CopyText(string text, bool secret)
		{
			try
			{
				Clipboard.SetText(text);
				status.Text = (secret ? "打印密钥已复制，请粘贴到对应 CETA 连接器。" : "接收地址已复制。");
			}
			catch
			{
				MessageBox.Show(this, secret ? "剪贴板暂时不可用。请在本机 station-agent.json 中查看 apiKey，并填写对应 CETA 连接器。" : "剪贴板暂时不可用，请稍后重试。", "复制失败");
			}
		}

		private void CopyApiKey()
		{
			try
			{
				Dictionary<string, object> dictionary = Program.Json.Deserialize<Dictionary<string, object>>(File.ReadAllText(Path.Combine(ResultText("installRoot"), "station-agent.json"), Program.Utf8));
				string value = (dictionary.ContainsKey("apiKey") ? (dictionary["apiKey"] as string) : null);
				if (string.IsNullOrWhiteSpace(value))
				{
					throw new InvalidDataException();
				}
				CopyText(value, true);
			}
			catch
			{
				MessageBox.Show(this, "无法读取本机打印密钥，请核对正式 station-agent.json。", "读取失败");
			}
		}

		private void ShowSummary()
		{
			string text = ((lastRequest == null) ? "" : string.Join(Environment.NewLine, lastRequest.printers.Select((PrinterRoute p) => p.key + " → " + p.queue)));
			MessageBox.Show(this, ResultSummary() + "\r\n\r\n打印机映射\r\n" + text, "配置摘要", MessageBoxButtons.OK, MessageBoxIcon.Asterisk);
		}
	}
}
