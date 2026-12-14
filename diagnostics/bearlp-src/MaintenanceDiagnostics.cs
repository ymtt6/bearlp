using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace bearlp
{
    internal sealed class MaintenanceDiagnosticContext
    {
        public string RuntimeDirectory { get; set; }
        public string TemplateDirectory { get; set; }
        public string UserDataDirectory { get; set; }
        public string PreferredPrinter { get; set; }
        public int PrinterTimeoutMilliseconds { get; set; } = 8000;
        // Internal dependency injection only. No user config or CLI selects an executable.
        internal string PrinterExecutableOverride { get; set; }
    }

    internal sealed class MaintenanceDiagnosticFinding
    {
        public string Id { get; set; }
        public string Category { get; set; }
        public string Status { get; set; }
        public string Summary { get; set; }
        public string Advice { get; set; }
        public string[] Details { get; set; } = new string[0];
    }

    internal sealed class MaintenanceDiagnosticReport
    {
        public int FormatVersion { get; set; } = 1;
        public string Product { get; set; } = "bearlp";
        public string AppVersion { get; set; }
        public string GeneratedUtc { get; set; }
        public List<MaintenanceDiagnosticFinding> Findings { get; set; } = new List<MaintenanceDiagnosticFinding>();
    }

    internal static class MaintenanceDiagnostics
    {
        private const int MaxProbeBytes = 128 * 1024;
        private static readonly Encoding Utf8 = new UTF8Encoding(false, true);
        private sealed class CapturedReport { internal string Json; internal string Text; }
        private static readonly ConditionalWeakTable<MaintenanceDiagnosticReport, CapturedReport> Captures =
            new ConditionalWeakTable<MaintenanceDiagnosticReport, CapturedReport>();
        private static readonly HashSet<string> KnownStates = new HashSet<string>(new[] {
            "preparing", "sending", "uncertain", "accepted", "queue-completed", "confirmed", "failed"
        }, StringComparer.Ordinal);

        internal static Task<MaintenanceDiagnosticReport> RunAsync(string runtimeDirectory, string templateRoot,
            string userDataRoot, string selectedQueue = null)
        {
            return CollectAsync(new MaintenanceDiagnosticContext { RuntimeDirectory = runtimeDirectory,
                TemplateDirectory = templateRoot, UserDataDirectory = userDataRoot, PreferredPrinter = selectedQueue });
        }

        internal static Task<MaintenanceDiagnosticReport> CollectAsync(MaintenanceDiagnosticContext context,
            CancellationToken cancellation = default(CancellationToken))
        {
            if (context == null) throw new ArgumentNullException(nameof(context));
            // Snapshot all paths and selection before yielding to a worker.
            var copy = new MaintenanceDiagnosticContext { RuntimeDirectory = context.RuntimeDirectory,
                TemplateDirectory = context.TemplateDirectory, UserDataDirectory = context.UserDataDirectory,
                PreferredPrinter = context.PreferredPrinter, PrinterTimeoutMilliseconds = context.PrinterTimeoutMilliseconds,
                PrinterExecutableOverride = context.PrinterExecutableOverride };
            return Task.Run(() => Collect(copy, cancellation), cancellation);
        }

        private static MaintenanceDiagnosticReport Collect(MaintenanceDiagnosticContext context, CancellationToken cancellation)
        {
            var report = new MaintenanceDiagnosticReport { AppVersion = Program.PackageVersion,
                GeneratedUtc = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture) };
            Add(report, "environment", "程序", "ok", "已读取程序与运行环境版本。", "排查版本问题时，请核对本报告中的程序版本。",
                "程序版本：" + Program.PackageVersion, ".NET：" + Environment.Version,
                "Windows版本：" + Environment.OSVersion.Version, "64位进程：" + Environment.Is64BitProcess);
            Section(report, "package", "交付文件", () => CheckPackage(report, context, cancellation));
            Section(report, "templates", "模板", () => CheckTemplates(report, context, cancellation));
            Section(report, "station", "工位接口", () => CheckStation(report, context));
            Section(report, "history", "打印历史", () => CheckHistory(report, context, cancellation));
            Section(report, "drafts", "自动草稿", () => CheckDrafts(report, context, cancellation));
            cancellation.ThrowIfCancellationRequested();
            Section(report, "printers", "打印机", () => CheckPrinters(report, context, cancellation));
            cancellation.ThrowIfCancellationRequested();
            string json = new JavaScriptSerializer { MaxJsonLength = 1024 * 1024 }.Serialize(report);
            if (Encoding.UTF8.GetByteCount(json) > 1024 * 1024) throw new InvalidDataException("诊断摘要超过支持范围。");
            // Export only this controlled, immutable projection. UI binding or an internal
            // caller mutating a DTO later must never introduce raw paths/credentials.
            Captures.Add(report, new CapturedReport { Json = json, Text = FormatText(report) });
            return report;
        }

        private static void Section(MaintenanceDiagnosticReport report, string id, string category, Action check)
        {
            try { check(); }
            catch (OperationCanceledException) { throw; }
            catch { Add(report, id, category, "unknown", "本项检查未能完成。", "检查本机读取权限；可稍后重试。原始异常与文件内容未进入报告。"); }
        }

        private static void Add(MaintenanceDiagnosticReport report, string id, string category, string status,
            string summary, string advice, params string[] details)
        {
            report.Findings.Add(new MaintenanceDiagnosticFinding { Id = id, Category = category, Status = status,
                Summary = summary, Advice = advice, Details = details ?? new string[0] });
        }

        private static string Full(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return null;
            string full = Path.GetFullPath(path);
            return full.Length > Path.GetPathRoot(full).Length ? full.TrimEnd(Path.DirectorySeparatorChar) : full;
        }
        private static bool IsOrdinary(string path) { return (File.GetAttributes(path) & FileAttributes.ReparsePoint) == 0; }
        private static string HashFile(string path, long limit)
        {
            if (!IsOrdinary(path)) throw new InvalidDataException();
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                if (stream.Length > limit) throw new InvalidDataException();
                using (var sha = SHA256.Create())
                {
                    var buffer = new byte[16384]; int count; long read = 0;
                    while ((count = stream.Read(buffer, 0, buffer.Length)) > 0)
                    { read += count; if (read > limit) throw new InvalidDataException(); sha.TransformBlock(buffer, 0, count, buffer, 0); }
                    sha.TransformFinalBlock(new byte[0], 0, 0);
                    return BitConverter.ToString(sha.Hash).Replace("-", "");
                }
            }
        }
        private static bool HashValue(string value) { return value != null && value.Length == 64 && value.All(Uri.IsHexDigit); }
        private static Dictionary<string, object> ReadObject(string path, int limit)
        {
            if (!IsOrdinary(path)) throw new InvalidDataException();
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var memory = new MemoryStream())
            {
                var buffer = new byte[4096]; int read;
                while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
                { if (memory.Length + read > limit) throw new InvalidDataException(); memory.Write(buffer, 0, read); }
                var result = new JavaScriptSerializer { MaxJsonLength = limit }.DeserializeObject(Utf8.GetString(memory.ToArray())) as Dictionary<string, object>;
                if (result == null) throw new InvalidDataException(); return result;
            }
        }
        private static string Text(Dictionary<string, object> data, string key)
        { object value; return data.TryGetValue(key, out value) && value is string ? (string)value : null; }

        private static string PackageRoot(string runtime)
        {
            if (runtime == null) return null;
            if (File.Exists(Path.Combine(runtime, "package-manifest.json"))) return runtime;
            string parent = Path.GetDirectoryName(runtime);
            return parent != null && string.Equals(Path.GetFileName(runtime), "Runtime", StringComparison.OrdinalIgnoreCase)
                && File.Exists(Path.Combine(parent, "package-manifest.json")) ? parent : null;
        }

        private static bool AllowedManifestPath(string name)
        {
            if (string.IsNullOrEmpty(name) || name.Contains('\\') || name.StartsWith("/", StringComparison.Ordinal) ||
                name.Any(char.IsControl) || name.Split('/').Any(p => p.Length == 0 || p == "." || p == "..")) return false;
            if (new[] { "Install-Station.ps1", "Configure-Station.ps1", "Uninstall-Station.ps1", "bearlp-Setup.exe",
                "bearlp-Uninstall.exe", "StationAgent.exe", "Runtime/bearlp.exe", "Runtime/bearlp.exe.config", "Runtime.zip" }.Contains(name, StringComparer.Ordinal)) return true;
            if (!name.StartsWith("Runtime/template/", StringComparison.Ordinal)) return false;
            string file = name.Substring("Runtime/template/".Length);
            return file.Length <= 220 && file.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 && file == Path.GetFileName(file)
                && file.EndsWith(".xml", StringComparison.OrdinalIgnoreCase);
        }

        private static void CheckPackage(MaintenanceDiagnosticReport report, MaintenanceDiagnosticContext context, CancellationToken token)
        {
            string runtime = Full(context.RuntimeDirectory);
            if (runtime == null) { Add(report, "runtime", "交付文件", "unknown", "未指定运行目录。", "从正在使用的程序打开维护工具后重试。"); return; }
            string executable = Path.Combine(runtime, "bearlp.exe");
            if (File.Exists(executable)) Add(report, "engine-hash", "程序", "ok", "已读取当前引擎文件指纹。", "可用此指纹核对支持人员提供的发布清单。", "引擎SHA-256：" + HashFile(executable, 64L * 1024 * 1024));
            else Add(report, "engine-hash", "程序", "failed", "运行目录未找到引擎文件。", "重新解压完整客户端包或使用安装包修复。");
            string root = PackageRoot(runtime);
            if (root == null) { Add(report, "package-manifest", "交付文件", "unknown", "未发现此运行目录对应的发布清单。", "便携客户端可正常使用；需要核验完整交付时请使用配套安装包。"); return; }
            if (!IsOrdinary(root)) throw new InvalidDataException();
            var manifest = ReadObject(Path.Combine(root, "package-manifest.json"), 512 * 1024);
            object values; var files = manifest.TryGetValue("files", out values) ? values as Dictionary<string, object> : null;
            if (files == null || files.Count == 0 || files.Count > 256 || files.Any(p => !AllowedManifestPath(p.Key) || !(p.Value is string) || !HashValue((string)p.Value)) ||
                files.Keys.Distinct(StringComparer.OrdinalIgnoreCase).Count() != files.Count)
            { Add(report, "package-manifest", "交付文件", "failed", "发布清单结构或文件范围无效。", "不要用此清单指定其它路径；请重新取得可信的完整安装包。"); return; }
            int matched = 0, missing = 0, different = 0, unreadable = 0, number = 0;
            foreach (var entry in files.OrderBy(p => p.Key, StringComparer.Ordinal))
            {
                token.ThrowIfCancellationRequested(); number++;
                string path = Path.GetFullPath(Path.Combine(root, entry.Key.Replace('/', Path.DirectorySeparatorChar)));
                if (!path.StartsWith(root.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException();
                // Every component must remain an ordinary directory/file, including template.
                string component = root;
                bool linked = !IsOrdinary(root);
                foreach (string part in entry.Key.Split('/')) { component = Path.Combine(component, part); if (File.Exists(component) || Directory.Exists(component)) linked |= !IsOrdinary(component); }
                if (linked) { unreadable++; continue; }
                if (!File.Exists(path)) { missing++; continue; }
                try { if (string.Equals(HashFile(path, 64L * 1024 * 1024), (string)entry.Value, StringComparison.OrdinalIgnoreCase)) matched++; else different++; }
                catch { unreadable++; }
            }
            bool versionMatches = string.Equals(Text(manifest, "version"), Program.PackageVersion, StringComparison.Ordinal);
            bool good = missing == 0 && different == 0 && unreadable == 0 && versionMatches;
            Add(report, "package-manifest", "交付文件", good ? "ok" : "warning", good ? "发布清单文件指纹一致。" : "发布清单存在差异或未确认项。",
                good ? "文件完整性通过；实际驱动与实物出纸仍按现场检查。" : "用户编辑模板可能产生正常差异；程序文件差异请用可信完整包核对，不要直接覆盖正在编辑的模板。",
                "条目：" + files.Count + "；一致：" + matched + "；缺失：" + missing + "；差异：" + different + "；不可读取：" + unreadable,
                "清单版本与当前程序：" + (versionMatches ? "一致" : "不一致"));
        }

        private static void CheckTemplates(MaintenanceDiagnosticReport report, MaintenanceDiagnosticContext context, CancellationToken token)
        {
            string directory = Full(context.TemplateDirectory);
            if (directory == null) { Add(report, "templates", "模板", "unknown", "尚未选择模板目录。", "可先打开模板目录，再针对当前模板集合运行诊断。"); return; }
            if (!Directory.Exists(directory) || !IsOrdinary(directory)) { Add(report, "templates", "模板", "failed", "模板目录不可读取或不是普通目录。", "重新选择可读取的本地模板目录；原始路径未进入报告。"); return; }
            int valid = 0, invalid = 0, skipped = 0, count = 0; long total = 0;
            foreach (string file in Directory.EnumerateFiles(directory, "*.xml", SearchOption.TopDirectoryOnly).Take(257).OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
            {
                token.ThrowIfCancellationRequested(); count++;
                if (count > 256) { skipped++; continue; }
                try
                {
                    long size = new FileInfo(file).Length;
                    if (!IsOrdinary(file) || size > 16L * 1024 * 1024 || total + size > 64L * 1024 * 1024) { skipped++; continue; }
                    total += size;
                    var template = LabelSpec.Load(file, true);
                    if (template.Validate() != null) throw new InvalidDataException();
                    valid++;
                }
                catch
                {
                    invalid++;
                    Add(report, "template-" + count, "模板", "warning", "模板 #" + count + " 未通过读取或兼容性校验。",
                        "在模板目录中逐个打开并查看提示；本报告不包含模板名、字段或XML原文。");
                }
            }
            Add(report, "templates", "模板", invalid > 0 || skipped > 0 || count == 0 ? "warning" : "ok", "已检查模板目录第一层XML。",
                skipped > 0 ? "部分文件超出本次大小/数量范围或为链接，请在受控本地目录单独核验。" : count == 0 ? "当前目录没有XML模板，可新建或从备份恢复。" : "模板读取检查不能代替实际预览、纸型核对和扫码。",
                "本次列出：" + count + "；有效：" + valid + "；需检查：" + invalid + "；未检查至少：" + skipped);
        }

        private static void CheckStation(MaintenanceDiagnosticReport report, MaintenanceDiagnosticContext context)
        {
            string runtime = Full(context.RuntimeDirectory);
            if (runtime == null) { Add(report, "station", "工位接口", "unknown", "未指定运行目录，无法识别工位安装。", "从实际程序目录运行维护工具。"); return; }
            var model = StationInterfaceSettings.Load(runtime);
            if (!model.IsInstalled)
            {
                Add(report, "station", "工位接口", model.LoadError == null ? "unknown" : "warning",
                    model.LoadError == null ? "未识别到完整的工位接收服务安装。" : "工位配置无法读取或结构不完整。",
                    model.LoadError == null ? "本机打印不要求安装接收服务；需要远程接收时请运行安装向导。" : "在接口设置中核对配置；不要直接复制系统监听或任务配置文件。请保留现有密钥。");
                return;
            }
            bool valid = model.Validate(false) == null;
            Add(report, "station-settings", "工位接口", valid ? "ok" : "warning", valid ? "工位连接设置结构通过检查。" : "工位连接设置需要检查。",
                "请在接口设置中核对本机地址、端口、允许调用方及队列映射；密钥和地址未进入报告。", "队列映射数量：" + model.Printers.Count);
            bool local = IPAddress.IsLoopback(IPAddress.Parse(model.ListenAddress)) || StationInterfaceSettings.GetLocalAddresses().Contains(model.ListenAddress, StringComparer.Ordinal);
            if (!local) { Add(report, "station-listener", "工位接口", "warning", "保存的监听地址不属于当前本机网卡。", "网卡地址可能改变，请在接口设置中重新选择并按原流程应用。"); return; }
            bool listening = IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Any(p => p.Port == model.Port && (p.Address.ToString() == model.ListenAddress || p.Address.Equals(IPAddress.Any)));
            Add(report, "station-listener", "工位接口", listening ? "unknown" : "warning", listening ? "配置端口存在本机监听，未确认服务身份或鉴权。" : "配置地址和端口未发现本机监听。",
                "使用接口设置中的“检查已保存接口”验证鉴权；本次诊断不发送密钥、不调用打印接口。");
        }

        private static void CheckHistory(MaintenanceDiagnosticReport report, MaintenanceDiagnosticContext context, CancellationToken token)
        {
            string root = Full(context.UserDataDirectory);
            if (root == null) { Add(report, "history", "打印历史", "unknown", "未指定当前用户数据目录。", "从正常程序会话运行诊断。"); return; }
            string directory = Path.Combine(root, "print-history");
            if (!Directory.Exists(directory)) { Add(report, "history", "打印历史", "ok", "当前用户尚无打印历史文件。", "正常打印或远程发送后可在打印历史中查看记录。"); return; }
            if (!IsOrdinary(directory)) throw new InvalidDataException();
            int checkedCount = 0, skipped = 0, bad = 0;
            var counts = KnownStates.ToDictionary(p => p, p => 0, StringComparer.Ordinal);
            foreach (string file in Directory.EnumerateFiles(directory, "*.json", SearchOption.TopDirectoryOnly).Take(513))
            {
                token.ThrowIfCancellationRequested();
                if (checkedCount >= 512) { skipped++; continue; }
                checkedCount++;
                try { string state = Text(ReadObject(file, 65536), "State"); if (!KnownStates.Contains(state ?? "")) bad++; else counts[state]++; }
                catch { bad++; }
            }
            int review = counts["preparing"] + counts["sending"] + counts["uncertain"];
            Add(report, "history", "打印历史", review > 0 || bad > 0 || skipped > 0 ? "warning" : "ok", "已汇总当前用户的已知打印状态。",
                review > 0 ? "结果不明的记录请查询原作业并核对现场；不要自动重发。" : "队列接收/完成不等于实物出纸，历史详情以原作业回执为准。",
                "已检查：" + checkedCount + "；需核对：" + review + "；队列已接收：" + counts["accepted"] + "；队列报告完成：" + counts["queue-completed"],
                "实物已确认：" + counts["confirmed"] + "；入队前失败：" + counts["failed"] + "；无效/未知记录：" + bad + "；范围外：" + skipped);
        }

        private static void CheckDrafts(MaintenanceDiagnosticReport report, MaintenanceDiagnosticContext context, CancellationToken token)
        {
            string root = Full(context.UserDataDirectory);
            if (root == null) { Add(report, "drafts", "自动草稿", "unknown", "未指定当前用户数据目录。", "从正常程序会话运行诊断。"); return; }
            string directory = Path.Combine(root, "drafts");
            if (!Directory.Exists(directory)) { Add(report, "drafts", "自动草稿", "ok", "当前用户尚无自动草稿目录。", "正常GUI编辑后会按需保存自动草稿。"); return; }
            if (!IsOrdinary(directory)) throw new InvalidDataException();
            int sessions = 0, drafts = 0, quarantined = 0;
            foreach (string session in Directory.EnumerateDirectories(directory))
            {
                token.ThrowIfCancellationRequested();
                Guid id; if (!Guid.TryParseExact(Path.GetFileName(session), "N", out id) || !IsOrdinary(session)) continue;
                if (++sessions > 512) break;
                foreach (string file in Directory.EnumerateFiles(session).Take(1024))
                { string extension = Path.GetExtension(file); if (extension.Equals(".json", StringComparison.OrdinalIgnoreCase)) drafts++; else if (Path.GetFileName(file).Contains(".quarantine-")) quarantined++; }
            }
            Add(report, "drafts", "自动草稿", quarantined > 0 || sessions > 512 ? "warning" : "ok", "已统计草稿文件数量，未读取草稿业务内容。",
                quarantined > 0 ? "存在隔离草稿，请保留文件供本机恢复排查。" : "这里包含活跃会话草稿；实际可恢复项请以“恢复草稿”窗口为准。",
                "会话：" + Math.Min(sessions, 512) + "；草稿：" + drafts + "；隔离文件：" + quarantined);
        }

        private static void TryKill(Process process)
        { try { if (!process.HasExited) process.Kill(); } catch { } }
        private static byte[] ReadBounded(Stream stream, int limit, Process child)
        {
            using (var memory = new MemoryStream())
            {
                var buffer = new byte[4096]; int count;
                while ((count = stream.Read(buffer, 0, buffer.Length)) > 0)
                { if (memory.Length + count > limit) { TryKill(child); throw new InvalidDataException(); } memory.Write(buffer, 0, count); }
                return memory.ToArray();
            }
        }
        private static bool Number(double value) { return !double.IsNaN(value) && !double.IsInfinity(value) && value >= 0 && value <= 1000000; }
        private static void CheckPrinters(MaintenanceDiagnosticReport report, MaintenanceDiagnosticContext context, CancellationToken token)
        {
            string runtime = Full(context.RuntimeDirectory);
            string executable = context.PrinterExecutableOverride ?? (runtime == null ? null : Path.Combine(runtime, "bearlp.exe"));
            if (string.IsNullOrEmpty(executable) || !File.Exists(executable)) { Add(report, "printers", "打印机", "unknown", "未能启动只读驱动检查。", "从完整程序目录重试诊断。"); return; }
            token.ThrowIfCancellationRequested();
            var start = new ProcessStartInfo(executable, "--diagnostic-printers") { UseShellExecute = false,
                CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = Path.GetDirectoryName(executable) };
            DiagnosticPrinterPacket packet;
            using (var child = new Process { StartInfo = start })
            {
                child.Start();
                using (token.Register(() => TryKill(child)))
                {
                    var output = Task.Run(() => ReadBounded(child.StandardOutput.BaseStream, MaxProbeBytes, child));
                    var errors = Task.Run(() => ReadBounded(child.StandardError.BaseStream, 8192, child));
                    int timeout = Math.Max(100, Math.Min(15000, context.PrinterTimeoutMilliseconds));
                    bool ended = child.WaitForExit(timeout);
                    bool terminated = ended;
                    if (!ended) { TryKill(child); terminated = child.WaitForExit(1500); }
                    bool drained;
                    try { drained = Task.WaitAll(new Task[] { output, errors }, 1500); }
                    catch (AggregateException) { drained = true; }
                    if (!drained) { try { child.StandardOutput.Close(); child.StandardError.Close(); } catch { } }
                    token.ThrowIfCancellationRequested();
                    if (!ended)
                    {
                        Add(report, "printers", "打印机", "unknown", terminated ? "驱动查询超过限定时间，已停止本次检查子进程。" : "驱动查询超过限定时间，未能确认检查子进程已结束。",
                            terminated ? "主程序仍可继续使用；请检查驱动/队列状态后重试，未提交任何打印。" : "请先由本机支持人员核对驱动及该诊断进程，再重试检查；未提交任何打印。");
                        return;
                    }
                    if (!drained || output.IsFaulted || errors.IsFaulted || child.ExitCode != 0) throw new InvalidDataException();
                    string json = Utf8.GetString(output.Result);
                    packet = new JavaScriptSerializer { MaxJsonLength = MaxProbeBytes }.Deserialize<DiagnosticPrinterPacket>(json);
                }
            }
            if (packet == null || packet.FormatVersion != 1 || packet.Queues == null || packet.Queues.Count > 16 || packet.QueueCount < packet.Queues.Count || packet.QueueCount > 100000 ||
                packet.Queues.Select(p => p == null ? 0 : p.Number).Distinct().Count() != packet.Queues.Count ||
                (packet.Status != "ok" && packet.Status != "enumeration-error") || packet.Queues.Any(p => p == null || p.Number < 1 || p.Number > 16 || !HashValue(p.NameFingerprint) ||
                    (p.Status != "ok" && p.Status != "unavailable" && p.Status != "driver-error") || p.DpiX < 0 || p.DpiX > 100000 || p.DpiY < 0 || p.DpiY > 100000 ||
                    !new[] { p.PaperWidthMm, p.PaperHeightMm, p.PrintableWidthMm, p.PrintableHeightMm, p.HardMarginXMm, p.HardMarginYMm }.All(Number))) throw new InvalidDataException();
            if (packet.Status != "ok") { Add(report, "printers", "打印机", "unknown", "Windows打印队列枚举未能完成。", "检查打印后台服务与驱动是否可用；本次没有打印。"); return; }
            Add(report, "printers", "打印机", packet.QueueCount == 0 || packet.Truncated ? "warning" : "ok", "已完成只读打印队列检查。",
                packet.QueueCount == 0 ? "安装或连接目标打印机驱动，再刷新打印机列表。" : "能力来自驱动默认设置；模板适配与实际出纸仍需正式预检/现场核对。",
                "队列总数：" + packet.QueueCount + "；本次能力检查：" + packet.Queues.Count + (packet.Truncated ? "（数量范围已截断）" : ""));
            string preferred = string.IsNullOrEmpty(context.PreferredPrinter) ? null : DiagnosticPrinterProbe.Fingerprint(context.PreferredPrinter);
            bool selectedFound = preferred == null;
            foreach (var queue in packet.Queues)
            {
                bool selected = preferred != null && string.Equals(preferred, queue.NameFingerprint, StringComparison.Ordinal);
                selectedFound |= selected;
                string designation = selected ? "（当前选择）" : preferred == null && queue.IsDefault ? "（系统默认）" : "";
                bool readable = queue.Status == "ok" && queue.Available;
                bool hasDpi = readable && queue.DpiX > 0 && queue.DpiY > 0;
                bool hasPaper = readable && queue.PaperWidthMm > 0 && queue.PaperHeightMm > 0;
                bool hasArea = readable && queue.PrintableWidthMm > 0 && queue.PrintableHeightMm > 0;
                bool complete = hasDpi && hasPaper && hasArea;
                Add(report, "printer-" + queue.Number, "打印机", complete ? "ok" : readable ? "unknown" : "warning",
                    "打印队列 #" + queue.Number + designation + (complete ? " 可读取驱动默认能力。" : readable ? " 部分驱动能力未确认。" : " 能力不可用或未完整读取。"),
                    complete ? "纸型和DPI是驱动默认值，不代表模板已匹配，也不确认实物出纸。" : readable ? "驱动未提供完整的数值DPI/纸型/可打印区域，请在打印首选项核对并执行实际预检。" : "在Windows打印机设置中检查该队列，必要时更新驱动后重新诊断。",
                    "队列指纹：" + queue.NameFingerprint, "DPI：" + (hasDpi ? queue.DpiX + " × " + queue.DpiY : "未确认"),
                    "默认纸型mm：" + (hasPaper ? queue.PaperWidthMm.ToString("0.###", CultureInfo.InvariantCulture) + " × " + queue.PaperHeightMm.ToString("0.###", CultureInfo.InvariantCulture) : "未确认"),
                    "可打印区域mm：" + (hasArea ? queue.PrintableWidthMm.ToString("0.###", CultureInfo.InvariantCulture) + " × " + queue.PrintableHeightMm.ToString("0.###", CultureInfo.InvariantCulture) : "未确认"),
                    "硬边距mm：" + (readable ? queue.HardMarginXMm.ToString("0.###", CultureInfo.InvariantCulture) + " / " + queue.HardMarginYMm.ToString("0.###", CultureInfo.InvariantCulture) : "未确认"));
            }
            if (!selectedFound) Add(report, "printer-selected", "打印机", "unknown", "本次受限检查未找到当前选择的队列。", "队列可能被移除或超出本次检查范围；请刷新选择后重试。");
        }

        internal static string ToText(MaintenanceDiagnosticReport report)
        {
            if (report == null) throw new ArgumentNullException(nameof(report));
            CapturedReport capture;
            if (!Captures.TryGetValue(report, out capture)) throw new ArgumentException("请先运行诊断生成报告。");
            return capture.Text;
        }

        private static string FormatText(MaintenanceDiagnosticReport report)
        {
            var text = new StringBuilder("bearlp 一键诊断\r\n");
            text.AppendLine("程序版本：" + report.AppVersion).AppendLine("生成时间UTC：" + report.GeneratedUtc);
            text.AppendLine("报告仅含脱敏检查结果；没有执行打印、系统修复或自动上传。");
            foreach (var finding in report.Findings)
            {
                string status = finding.Status == "ok" ? "正常" : finding.Status == "failed" ? "失败" : finding.Status == "warning" ? "警告" : "未确认";
                text.AppendLine().Append('[').Append(status).Append("] ").Append(finding.Category).Append("：").AppendLine(finding.Summary);
                foreach (string detail in finding.Details ?? new string[0]) text.Append("  ").AppendLine(detail);
                text.Append("  建议：").AppendLine(finding.Advice);
            }
            return text.ToString();
        }

        internal static void Export(MaintenanceDiagnosticReport report, string destinationZip)
        {
            if (report == null) throw new ArgumentNullException(nameof(report));
            if (!string.Equals(Path.GetExtension(destinationZip), ".zip", StringComparison.OrdinalIgnoreCase)) throw new ArgumentException("请选择.zip报告文件。");
            CapturedReport capture;
            if (!Captures.TryGetValue(report, out capture)) throw new ArgumentException("请先运行诊断生成报告。");
            string text = capture.Text;
            string json = capture.Json;
            TemplateExporter.WriteAtomic(destinationZip, pending => {
                using (var file = new FileStream(pending, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                using (var zip = new ZipArchive(file, ZipArchiveMode.Create))
                {
                    foreach (var item in new[] { new[] { "report.json", json }, new[] { "report.txt", text } })
                    using (var stream = zip.CreateEntry(item[0], CompressionLevel.Optimal).Open())
                    { byte[] bytes = new UTF8Encoding(false).GetBytes(item[1]); stream.Write(bytes, 0, bytes.Length); }
                }
            });
        }
    }
}
