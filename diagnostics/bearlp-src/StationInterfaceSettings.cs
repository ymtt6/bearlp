using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace bearlp
{
    internal sealed class StationPrinterMapping
    {
        public StationPrinterMapping() { }
        public string Key { get; set; }
        public string Queue { get; set; }
    }

    internal sealed class StationSettingsApplyResult
    {
        internal bool Ok;
        internal bool Cancelled;
        internal string Message;
    }

    internal sealed class StationInterfaceSettings
    {
        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);
        internal bool IsInstalled { get; private set; }
        internal string InstallRoot { get; private set; }
        internal string LoadError { get; private set; }
        internal string ListenAddress { get; set; }
        internal int Port { get; set; } = 18190;
        internal string Station { get; set; }
        internal string ApiKey { get; set; }
        internal string RemoteHost { get; set; }
        internal List<StationPrinterMapping> Printers { get; set; } = new List<StationPrinterMapping>();
        internal string ExpectedConfigHash { get; private set; }
        internal string ExpectedRoutesHash { get; private set; }
        internal string ListenUrl => "http://" + ListenAddress + ":" + Port + "/";
        internal string ConfiguredListenUrl { get; private set; }
        private string configuredApiKey;
        internal bool CanApply => IsInstalled && File.Exists(Path.Combine(InstallRoot, "Configure-Station.ps1"));

        internal static StationInterfaceSettings Load(string runtimeDirectory)
        {
            var result = new StationInterfaceSettings();
            try {
                string runtime = Path.GetFullPath(runtimeDirectory).TrimEnd(Path.DirectorySeparatorChar);
                string parent = Path.GetDirectoryName(runtime);
                string root = File.Exists(Path.Combine(runtime, ".setup-owner.json")) ? runtime : parent;
                result.InstallRoot = root ?? runtime;
                if (root == null || !File.Exists(Path.Combine(root, ".setup-owner.json")) ||
                    !File.Exists(Path.Combine(root, "station-agent.json")) ||
                    !File.Exists(Path.Combine(root, "routes.json")) ||
                    !File.Exists(Path.Combine(root, "StationAgent.exe"))) return result;
                foreach (string name in new[] { ".setup-owner.json", "station-agent.json", "routes.json", "StationAgent.exe" }) {
                    if ((File.GetAttributes(Path.Combine(root, name)) & FileAttributes.ReparsePoint) != 0)
                        throw new InvalidDataException();
                }
                var owner = ReadObject(Path.Combine(root, ".setup-owner.json"));
                if (!string.Equals(Path.GetFullPath(Text(owner, "root")).TrimEnd(Path.DirectorySeparatorChar), root,
                    StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException();
                string configPath = Path.Combine(root, "station-agent.json");
                string routesPath = Path.Combine(root, "routes.json");
                byte[] configBytes = ReadBounded(configPath), routesBytes = ReadBounded(routesPath);
                var config = Deserialize(configBytes);
                var routes = Deserialize(routesBytes);
                Uri endpoint;
                if (!Uri.TryCreate(Text(config, "listenUrl"), UriKind.Absolute, out endpoint) ||
                    endpoint.Scheme != "http" || endpoint.AbsolutePath != "/" || endpoint.Query.Length != 0 ||
                    endpoint.Fragment.Length != 0 || endpoint.UserInfo.Length != 0 || !ValidIPv4(endpoint.Host))
                    throw new InvalidDataException();
                result.ListenAddress = endpoint.Host;
                result.Port = endpoint.Port;
                result.Station = Text(config, "station");
                result.ApiKey = Text(config, "apiKey");
                result.configuredApiKey = result.ApiKey;
                result.RemoteHost = Text(config, "cetaHost");
                object mappings;
                if (!routes.TryGetValue("printers", out mappings) || !(mappings is Dictionary<string, object>))
                    throw new InvalidDataException();
                foreach (var pair in (Dictionary<string, object>)mappings)
                    result.Printers.Add(new StationPrinterMapping { Key = pair.Key, Queue = Convert.ToString(pair.Value) });
                result.ExpectedConfigHash = Hash(configBytes);
                result.ExpectedRoutesHash = Hash(routesBytes);
                result.ConfiguredListenUrl = result.ListenUrl;
                result.IsInstalled = true;
            } catch {
                result.LoadError = "无法读取当前工位安装配置。请检查安装目录的读取权限及配置完整性。";
                result.IsInstalled = false;
                result.ApiKey = null;
                result.configuredApiKey = null;
            }
            return result;
        }

        private static Dictionary<string, object> Deserialize(byte[] bytes)
        {
            var json = new JavaScriptSerializer { MaxJsonLength = 1024 * 1024 };
            var value = json.DeserializeObject(Utf8.GetString(bytes)) as Dictionary<string, object>;
            if (value == null) throw new InvalidDataException();
            return value;
        }
        private static Dictionary<string, object> ReadObject(string path) => Deserialize(ReadBounded(path));
        private static byte[] ReadBounded(string path)
        {
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read)) {
                if (stream.Length > 1024 * 1024) throw new InvalidDataException();
                var bytes = new byte[(int)stream.Length];
                int offset = 0;
                while (offset < bytes.Length) {
                    int read = stream.Read(bytes, offset, bytes.Length - offset);
                    if (read == 0) throw new EndOfStreamException();
                    offset += read;
                }
                return bytes;
            }
        }
        private static string Text(Dictionary<string, object> data, string key)
        {
            object value;
            return data.TryGetValue(key, out value) ? Convert.ToString(value) : "";
        }
        private static string Hash(byte[] bytes)
        {
            using (var sha = SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "");
        }
        internal static string[] GetLocalAddresses()
        {
            return NetworkInterface.GetAllNetworkInterfaces()
                .SelectMany(network => network.GetIPProperties().UnicastAddresses)
                .Select(address => address.Address)
                .Where(address => address.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(address))
                .Select(address => address.ToString()).Distinct().OrderBy(address => address, StringComparer.Ordinal).ToArray();
        }
        private static bool ValidIPv4(string text)
        {
            IPAddress address;
            if (string.IsNullOrWhiteSpace(text) || !IPAddress.TryParse(text, out address) ||
                address.AddressFamily != AddressFamily.InterNetwork || address.ToString() != text || IPAddress.IsLoopback(address)) return false;
            byte first = address.GetAddressBytes()[0];
            return first != 0 && first < 224;
        }
        internal string Validate(bool requireLocalAddress = true)
        {
            if (!IsInstalled) return "请先运行安装包，安装工位接收服务后再配置。";
            if (!ValidIPv4(ListenAddress) || (requireLocalAddress && !GetLocalAddresses().Contains(ListenAddress)))
                return "监听地址必须是本机网卡的非回环 IPv4 地址。";
            if (Port < 1 || Port > 65535) return "端口范围为 1 至 65535。";
            if (string.IsNullOrWhiteSpace(Station) || Station.Length > 128 || Station.Any(char.IsControl)) return "请填写有效工位名称，最多 128 个字符。";
            if (ApiKey == null || ApiKey.Length < 32 || ApiKey.Length > 4096 || ApiKey.Any(c => c < 33 || c > 126))
                return "API Key 需要 32 至 4096 位可打印 ASCII 字符，且不含空格。";
            if (!ValidIPv4(RemoteHost)) return "请填写允许访问的浏览器电脑或业务服务器 IPv4 地址。";
            if (Printers == null || Printers.Count < 1 || Printers.Count > 100) return "请配置 1 至 100 条打印机映射。";
            var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var mapping in Printers) {
                if (mapping == null || string.IsNullOrWhiteSpace(mapping.Key) || mapping.Key.Length > 128 || mapping.Key.Any(char.IsControl))
                    return "打印机映射的接口标识不能为空，最多 128 个字符。";
                if (!keys.Add(mapping.Key)) return "打印机接口标识不能重复，包括大小写变体。";
                if (string.IsNullOrWhiteSpace(mapping.Queue) || mapping.Queue.Length > 256 || mapping.Queue.Any(char.IsControl))
                    return "请为每个接口标识选择 Windows 打印队列。";
            }
            return null;
        }
        internal Dictionary<string, object> BuildRequest(bool maintenanceConfirmed, bool requireLocalAddress = true)
        {
            if (!maintenanceConfirmed) throw new InvalidOperationException("请确认已暂停上游派发，并等待当前打印完成。");
            string error = Validate(requireLocalAddress);
            if (error != null) throw new InvalidOperationException(error);
            return new Dictionary<string, object> {
                { "installRoot", InstallRoot }, { "listenUrl", ListenUrl }, { "station", Station },
                { "apiKey", ApiKey }, { "remoteHost", RemoteHost },
                { "printers", Printers.Select(p => new Dictionary<string, object> { { "key", p.Key }, { "queue", p.Queue } }).ToArray() },
                { "maintenanceConfirmed", true }, { "expectedConfigHash", ExpectedConfigHash }, { "expectedRoutesHash", ExpectedRoutesHash }
            };
        }
        internal static string GenerateApiKey()
        {
            byte[] bytes = new byte[32];
            using (var random = RandomNumberGenerator.Create()) random.GetBytes(bytes);
            return Convert.ToBase64String(bytes);
        }

        internal Task<string> CheckStatusAsync()
        {
            return QueryStatus(ConfiguredListenUrl, configuredApiKey);
        }
        internal static Task<string> QueryStatus(string endpoint, string key)
        {
            return Task.Run(() => {
                try {
                    var uri = new Uri(new Uri(endpoint), "bearlp/v2/status");
                    var request = (HttpWebRequest)WebRequest.Create(uri);
                    request.Method = "GET";
                    request.Proxy = null;
                    request.AllowAutoRedirect = false;
                    request.Timeout = 5000;
                    request.ReadWriteTimeout = 5000;
                    request.Headers.Add("X-bearlp-Key", key);
                    using (var response = (HttpWebResponse)request.GetResponse()) {
                        if (response.StatusCode != HttpStatusCode.OK) return "连接检查未通过，请核对接口地址与鉴权配置。";
                        using (var stream = response.GetResponseStream())
                        using (var memory = new MemoryStream()) {
                            byte[] buffer = new byte[4096];
                            int read;
                            while ((read = stream.Read(buffer, 0, buffer.Length)) > 0) {
                                if (memory.Length + read > 1024 * 1024) return "状态响应过大，连接检查已停止。";
                                memory.Write(buffer, 0, read);
                            }
                            var status = Deserialize(memory.ToArray());
                            if (Text(status, "code") != "0") return "接收服务返回异常状态，请核对工位配置。";
                            object printers;
                            int count = status.TryGetValue("printers", out printers) && printers is object[] ? ((object[])printers).Length : 0;
                            return "接收服务连接正常 · " + count + " 条打印机映射。";
                        }
                    }
                } catch { return "无法连接当前接收服务，请检查服务状态、本机地址、端口及 API Key。"; }
            });
        }

        internal Task<StationSettingsApplyResult> ApplyAsync(bool maintenanceConfirmed)
        {
            var request = BuildRequest(maintenanceConfirmed);
            if (!CanApply) throw new InvalidOperationException("当前安装缺少配置辅助程序，请用新版安装包更新工位。");
            return Task.Run(() => ApplyCore(request));
        }
        private StationSettingsApplyResult ApplyCore(Dictionary<string, object> request)
        {
            string temporary = null;
            try {
                temporary = CreatePrivateDirectory();
                string requestFile = Path.Combine(temporary, "request.json");
                string resultFile = Path.Combine(temporary, "result.json");
                File.WriteAllText(requestFile, new JavaScriptSerializer().Serialize(request), Utf8);
                string helper = Path.Combine(InstallRoot, "Configure-Station.ps1");
                var start = new ProcessStartInfo {
                    FileName = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "WindowsPowerShell", "v1.0", "powershell.exe"),
                    Arguments = "-NoProfile -ExecutionPolicy Bypass -File " + Quote(helper) + " -RequestFile " + Quote(requestFile) + " -ResultFile " + Quote(resultFile),
                    WorkingDirectory = InstallRoot, UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden
                };
                using (var process = Process.Start(start)) {
                    if (process == null) throw new InvalidOperationException();
                    process.WaitForExit();
                    if (!File.Exists(resultFile)) return new StationSettingsApplyResult { Message = "配置程序未返回结果。请检查管理员授权和当前安装。" };
                    var result = ReadObject(resultFile);
                    object ok;
                    bool success = process.ExitCode == 0 && result.TryGetValue("ok", out ok) && ok is bool && (bool)ok;
                    string message = Text(result, "message");
                    foreach (string secret in new[] { ApiKey, configuredApiKey })
                        if (!string.IsNullOrEmpty(secret)) message = message.Replace(secret, "[已隐藏密钥]");
                    if (message.Length > 600) message = message.Substring(0, 600);
                    message = new string(message.Where(c => !char.IsControl(c) || c == '\r' || c == '\n').ToArray());
                    if (string.IsNullOrWhiteSpace(message)) message = success ? "接口设置已应用，请同步调用方的连接配置。" : "应用失败，请核对工位状态和配置条件后重试。";
                    return new StationSettingsApplyResult { Ok = success,
                        Message = message };
                }
            } catch (Win32Exception ex) when (ex.NativeErrorCode == 1223) {
                return new StationSettingsApplyResult { Cancelled = true, Message = "已取消管理员授权，设置未应用。" };
            } catch {
                return new StationSettingsApplyResult { Message = "无法应用接口设置。请检查安装目录权限及管理员授权。" };
            } finally {
                if (temporary != null) {
                    try { CleanupPrivateDirectory(temporary); } catch { }
                }
            }
        }
        private static string Quote(string text)
        {
            if (text.Contains("\"") || text.Contains("\r") || text.Contains("\n")) throw new InvalidDataException();
            return "\"" + text + "\"";
        }
        private static string CreatePrivateDirectory()
        {
            var acl = new DirectorySecurity();
            acl.SetAccessRuleProtection(true, false);
            var identities = new[] { WindowsIdentity.GetCurrent().User,
                new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null), new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null) };
            foreach (var identity in identities) acl.AddAccessRule(new FileSystemAccessRule(identity, FileSystemRights.FullControl,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
            string path = Path.Combine(Path.GetTempPath(), "bearlp-interface-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(path, acl);
            return path;
        }

        private static void CleanupPrivateDirectory(string path)
        {
            string full = Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar);
            string temp = Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar);
            string name = Path.GetFileName(full);
            const string prefix = "bearlp-interface-";
            if (!string.Equals(Path.GetDirectoryName(full), temp, StringComparison.OrdinalIgnoreCase) ||
                !name.StartsWith(prefix, StringComparison.Ordinal) || name.Length != prefix.Length + 32 ||
                !name.Substring(prefix.Length).All(c => (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f')))
                throw new InvalidDataException();
            if (ContainsReparsePoint(full)) throw new InvalidDataException();
            Directory.Delete(full, true);
        }

        private static bool ContainsReparsePoint(string path)
        {
            FileAttributes attributes = File.GetAttributes(path);
            if ((attributes & FileAttributes.ReparsePoint) != 0) return true;
            if ((attributes & FileAttributes.Directory) == 0) return false;
            foreach (string child in Directory.EnumerateFileSystemEntries(path))
                if (ContainsReparsePoint(child)) return true;
            return false;
        }
    }
}
