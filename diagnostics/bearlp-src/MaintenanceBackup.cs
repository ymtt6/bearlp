using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using System.Xml;
using System.Xml.Serialization;

namespace bearlp
{
    internal sealed class MaintenanceStationSnapshot
    {
        public string ListenAddress { get; set; }
        public int Port { get; set; }
        public string Station { get; set; }
        public string RemoteHost { get; set; }
        public List<StationPrinterMapping> Printers { get; set; } = new List<StationPrinterMapping>();

        internal void ApplyTo(StationInterfaceSettings current)
        {
            if (current == null || !current.IsInstalled) throw new InvalidOperationException("请先安装工位接收服务，再恢复工位设置。");
            Validate();
            // Keep the current API key, installation ownership and optimistic-concurrency hashes.
            current.ListenAddress = ListenAddress; current.Port = Port; current.Station = Station;
            current.RemoteHost = RemoteHost;
            current.Printers = Printers.Select(p => new StationPrinterMapping { Key = p.Key, Queue = p.Queue }).ToList();
        }

        internal void Validate()
        {
            System.Net.IPAddress address;
            if (!System.Net.IPAddress.TryParse(ListenAddress, out address) || address.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork ||
                address.ToString() != ListenAddress || Port < 1 || Port > 65535 || !Text(Station, 128) || !Text(RemoteHost, 256) ||
                Printers == null || Printers.Count < 1 || Printers.Count > 100 ||
                Printers.Any(p => p == null || !Text(p.Key, 128) || !Text(p.Queue, 256)) ||
                Printers.Select(p => p.Key).Distinct(StringComparer.OrdinalIgnoreCase).Count() != Printers.Count)
                throw new InvalidDataException("备份中的工位连接设置无效。");
        }
        private static bool Text(string value, int max) { return !string.IsNullOrWhiteSpace(value) && value.Length <= max && !value.Any(char.IsControl); }
    }

    internal sealed class MaintenanceBackupInfo
    {
        internal string ArchiveSha256 { get; set; }
        internal string CreatedUtc { get; set; }
        internal string ApplicationVersion { get; set; }
        internal int TemplateCount { get; set; }
        internal int InvalidTemplateCount { get; set; }
        internal int PreferenceCount { get; set; }
        internal MaintenanceStationSnapshot StationSettings { get; set; }
        internal string StationNote { get; set; }
        internal string[] Warnings { get; set; }
    }

    internal sealed class MaintenanceRestoreResult
    {
        internal string TemplateDirectory { get; set; }
        internal string PreferenceRollbackDirectory { get; set; }
        internal int RestoredTemplateCount { get; set; }
        internal int AppliedPreferenceCount { get; set; }
        internal MaintenanceStationSnapshot StationSettings { get; set; }
    }

    internal static class MaintenanceBackup
    {
        private const int MaxEntries = 1024;
        private const int MaxArchiveBytes = 64 * 1024 * 1024;
        private const int MaxEntryBytes = 16 * 1024 * 1024;
        private const long MaxExpandedBytes = 128L * 1024 * 1024;
        private const string Product = "bearlp-user-backup";
        private static readonly string[] Preferences = { "workspaces.json", "navigation-generic.txt", "navigation-legacy.txt" };
        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);
        private static readonly Regex DeviceName = new Regex(@"^(CON|PRN|AUX|NUL|CONIN\$|CONOUT\$|COM[0-9¹²³]|LPT[0-9¹²³])(\.|$)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        // A bounded, operation-local fault seam exercises rollback without touching real settings.
        internal static Action<int> PreferenceWriteTestHook { get; set; }

        private sealed class Entry
        {
            public string Path { get; set; }
            public long Length { get; set; }
            public string Sha256 { get; set; }
        }
        private sealed class Manifest
        {
            public string Product { get; set; }
            public int FormatVersion { get; set; }
            public string ApplicationVersion { get; set; }
            public string CreatedUtc { get; set; }
            public string StationNote { get; set; }
            public List<Entry> Entries { get; set; }
        }
        private sealed class Archive
        {
            internal readonly Dictionary<string, byte[]> Files = new Dictionary<string, byte[]>(StringComparer.Ordinal);
            internal MaintenanceBackupInfo Info;
        }
        private static JavaScriptSerializer Json() { return new JavaScriptSerializer { MaxJsonLength = 1024 * 1024, RecursionLimit = 32 }; }
        private static string Hash(byte[] data) { using (var h = SHA256.Create()) return BitConverter.ToString(h.ComputeHash(data)).Replace("-", ""); }
        private static bool HashValue(string value) { return value != null && value.Length == 64 && value.All(Uri.IsHexDigit); }

        internal static MaintenanceBackupInfo Backup(string templateRoot, string userDataRoot, string runtimeDirectory, string destinationZip)
        {
            RequireZip(destinationZip);
            string output = Path.GetFullPath(destinationZip);
            PlainDirectory(Path.GetDirectoryName(output));
            if (File.Exists(output)) ReadPlain(output, MaxArchiveBytes); // Existing links are never replaced.
            var files = new Dictionary<string, byte[]>(StringComparer.Ordinal);
            if (!string.IsNullOrWhiteSpace(templateRoot))
            {
                string directory = PlainDirectory(templateRoot);
                foreach (string file in Directory.GetFiles(directory, "*", SearchOption.TopDirectoryOnly).Where(p => string.Equals(Path.GetExtension(p), ".xml", StringComparison.OrdinalIgnoreCase)).OrderBy(p => p, StringComparer.Ordinal))
                {
                    string leaf = Path.GetFileName(file); RequireLeaf(leaf);
                    files.Add("templates/" + leaf, ReadPlain(file, MaxEntryBytes));
                }
            }
            if (!string.IsNullOrWhiteSpace(userDataRoot) && Directory.Exists(userDataRoot))
            {
                string user = PlainDirectory(userDataRoot);
                foreach (string name in Preferences)
                {
                    string path = Path.Combine(user, name);
                    if (File.Exists(path)) files.Add("preferences/" + name, ReadPlain(path, 262144));
                }
            }
            string stationNote = "未安装工位接收服务，备份不含工位设置。";
            if (!string.IsNullOrWhiteSpace(runtimeDirectory))
            {
                var station = StationInterfaceSettings.Load(runtimeDirectory);
                if (station.IsInstalled)
                {
                    // Config ownership is checked by the existing loader; enforce the same
                    // plain-source rule as template/preferences before serializing its values.
                    foreach (string name in new[] { ".setup-owner.json", "station-agent.json", "routes.json" })
                        ReadPlain(Path.Combine(station.InstallRoot, name), 1024 * 1024);
                    var snapshot = new MaintenanceStationSnapshot { ListenAddress = station.ListenAddress, Port = station.Port,
                        Station = station.Station, RemoteHost = station.RemoteHost,
                        Printers = station.Printers.Select(p => new StationPrinterMapping { Key = p.Key, Queue = p.Queue }).ToList() };
                    try
                    {
                        snapshot.Validate();
                        files.Add("station-settings.json", Utf8.GetBytes(Json().Serialize(snapshot)));
                        stationNote = "含工位连接设置；不含工位密钥，恢复时沿用本机现有密钥。";
                    }
                    catch (InvalidDataException) { stationNote = "工位配置无法完整读取，备份不含工位设置。"; }
                }
                else if (!string.IsNullOrEmpty(station.LoadError)) stationNote = "工位配置无法完整读取，备份不含工位设置。";
            }
            if (files.Count > MaxEntries) throw new InvalidDataException("备份文件数量超过上限。");
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string name in files.Keys) if (!names.Add(name.Normalize(NormalizationForm.FormC))) throw new InvalidDataException("备份文件名存在大小写或字符规范化冲突。");
            if (files.Values.Sum(payload => (long)payload.Length) > MaxExpandedBytes) throw new InvalidDataException("备份展开大小超过上限。");
            var manifest = new Manifest { Product = Product, FormatVersion = 1, ApplicationVersion = Program.PackageVersion,
                CreatedUtc = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture), StationNote = stationNote,
                Entries = files.Select(p => new Entry { Path = p.Key, Length = p.Value.Length, Sha256 = Hash(p.Value) }).ToList() };
            byte[] bytes;
            using (var memory = new MemoryStream())
            {
                using (var zip = new ZipArchive(memory, ZipArchiveMode.Create, true))
                {
                    WriteEntry(zip, "backup-manifest.json", Utf8.GetBytes(Json().Serialize(manifest)));
                    foreach (var file in files) WriteEntry(zip, file.Key, file.Value);
                }
                if (memory.Length > MaxArchiveBytes) throw new InvalidDataException("备份ZIP超过64 MiB上限。");
                bytes = memory.ToArray();
            }
            var checkedArchive = Parse(bytes);
            TemplateExporter.WriteAtomic(output, path => File.WriteAllBytes(path, bytes));
            return checkedArchive.Info;
        }

        internal static MaintenanceBackupInfo Inspect(string zipPath) { RequireZip(zipPath); return Parse(ReadPlain(zipPath, MaxArchiveBytes)).Info; }

        internal static MaintenanceRestoreResult Restore(string zipPath, string parentDirectory, bool applyPreferences, string userDataRoot, string expectedArchiveSha256 = null)
        {
            RequireZip(zipPath);
            var archive = Parse(ReadPlain(zipPath, MaxArchiveBytes));
            if (expectedArchiveSha256 != null && (!HashValue(expectedArchiveSha256) || !string.Equals(expectedArchiveSha256, archive.Info.ArchiveSha256, StringComparison.OrdinalIgnoreCase)))
                throw new InvalidDataException("备份已在检查后更改，请重新选择并检查备份。");
            string parent = PlainDirectory(parentDirectory);
            var prefs = archive.Files.Where(p => p.Key.StartsWith("preferences/", StringComparison.Ordinal)).ToDictionary(p => p.Key.Substring("preferences/".Length), p => p.Value, StringComparer.Ordinal);
            PreferenceTransaction transaction = null;
            if (applyPreferences && prefs.Count > 0) transaction = new PreferenceTransaction(userDataRoot, prefs);
            string suffix = DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + "-" + Guid.NewGuid().ToString("N");
            string temporary = Path.Combine(parent, ".bearlp-restore-" + suffix), restored = Path.Combine(parent, "bearlp-restored-" + suffix);
            var created = new List<string>();
            Directory.CreateDirectory(temporary);
            try
            {
                PlainDirectory(temporary);
                Directory.CreateDirectory(Path.Combine(temporary, "templates"));
                foreach (var file in archive.Files)
                {
                    string target = Path.Combine(temporary, file.Key.Replace('/', Path.DirectorySeparatorChar));
                    Directory.CreateDirectory(Path.GetDirectoryName(target));
                    using (var stream = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None)) { stream.Write(file.Value, 0, file.Value.Length); stream.Flush(true); }
                    created.Add(target);
                }
                transaction?.Apply();
                Directory.Move(temporary, restored);
                return new MaintenanceRestoreResult { TemplateDirectory = Path.Combine(restored, "templates"), PreferenceRollbackDirectory = transaction?.RollbackDirectory,
                    RestoredTemplateCount = archive.Info.TemplateCount, AppliedPreferenceCount = transaction == null ? 0 : prefs.Count, StationSettings = archive.Info.StationSettings };
            }
            catch
            {
                transaction?.Rollback();
                // Only delete names created by this operation, never recursively traverse a selected folder.
                if (string.Equals(Path.GetDirectoryName(temporary), parent, StringComparison.OrdinalIgnoreCase))
                {
                    foreach (string path in created) try { File.Delete(path); } catch (IOException) { } catch (UnauthorizedAccessException) { }
                    foreach (string folder in new[] { "templates", "preferences", "" }) try { Directory.Delete(Path.Combine(temporary, folder), false); } catch (IOException) { } catch (UnauthorizedAccessException) { }
                }
                throw;
            }
        }

        private sealed class PreferenceTransaction
        {
            private readonly string root;
            private readonly Dictionary<string, byte[]> next, prior = new Dictionary<string, byte[]>(StringComparer.Ordinal);
            private readonly Dictionary<string, string> written = new Dictionary<string, string>(StringComparer.Ordinal);
            internal string RollbackDirectory { get; private set; }
            internal PreferenceTransaction(string directory, Dictionary<string, byte[]> content)
            {
                if (string.IsNullOrWhiteSpace(directory)) throw new ArgumentException("无法确定当前用户偏好目录。");
                root = Path.GetFullPath(directory);
                EnsureCanCreateDirectory(root);
                if (Directory.Exists(root)) PlainDirectory(root);
                next = content;
                foreach (string name in next.Keys)
                {
                    if (!Preferences.Contains(name, StringComparer.Ordinal)) throw new InvalidDataException();
                    string path = Path.Combine(root, name);
                    prior[name] = File.Exists(path) ? ReadPlain(path, 262144) : null;
                }
            }
            internal void Apply()
            {
                Directory.CreateDirectory(root); PlainDirectory(root);
                string rollbackRoot = Path.Combine(root, "maintenance-rollback");
                EnsureCanCreateDirectory(rollbackRoot); Directory.CreateDirectory(rollbackRoot); PlainDirectory(rollbackRoot);
                RollbackDirectory = Path.Combine(rollbackRoot, Guid.NewGuid().ToString("N")); Directory.CreateDirectory(RollbackDirectory);
                foreach (var item in prior) if (item.Value != null) WriteNew(Path.Combine(RollbackDirectory, item.Key), item.Value);
                WriteNew(Path.Combine(RollbackDirectory, "rollback-manifest.json"), Utf8.GetBytes(Json().Serialize(prior.Select(p => new { Name = p.Key, Existed = p.Value != null, Sha256 = p.Value == null ? null : Hash(p.Value) }).ToArray())));
                int count = 0;
                foreach (var item in next)
                {
                    string target = Path.Combine(root, item.Key);
                    byte[] current = File.Exists(target) ? ReadPlain(target, 262144) : null;
                    if (!Same(current, prior[item.Key])) throw new IOException("当前偏好已被其它窗口修改，请重新恢复。");
                    WritePreference(target, item.Value);
                    written[item.Key] = Hash(item.Value);
                    PreferenceWriteTestHook?.Invoke(++count);
                }
            }
            internal void Rollback()
            {
                bool incomplete = false;
                foreach (var item in written)
                {
                    try
                    {
                        string target = Path.Combine(root, item.Key);
                        if (!File.Exists(target) || Hash(ReadPlain(target, 262144)) != item.Value) { incomplete = true; continue; }
                        if (prior[item.Key] == null) File.Delete(target);
                        else WritePreference(target, prior[item.Key]);
                    }
                    catch (IOException) { incomplete = true; } catch (UnauthorizedAccessException) { incomplete = true; }
                }
                written.Clear();
                if (incomplete) throw new IOException("偏好恢复未完成，当前内容可能已被其它窗口修改。原偏好副本保存在：" + RollbackDirectory);
            }
        }

        private static Archive Parse(byte[] bytes)
        {
            if (bytes.Length == 0 || bytes.Length > MaxArchiveBytes) throw new InvalidDataException("备份ZIP为空或超过大小上限。");
            var result = new Archive();
            using (var memory = new MemoryStream(bytes, false))
            using (var zip = new ZipArchive(memory, ZipArchiveMode.Read))
            {
                if (zip.Entries.Count < 1 || zip.Entries.Count > MaxEntries + 1) throw new InvalidDataException("备份条目数量无效。");
                var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase); long total = 0;
                foreach (var item in zip.Entries)
                {
                    if (!names.Add(item.FullName.Normalize(NormalizationForm.FormC)) || !AllowedName(item.FullName)) throw new InvalidDataException("备份包含未知、重复或不安全路径。");
                    int unixType = (item.ExternalAttributes >> 16) & 0xf000;
                    if ((unixType != 0 && unixType != 0x8000) || (item.ExternalAttributes & (int)FileAttributes.ReparsePoint) != 0 || (item.ExternalAttributes & 0x10) != 0)
                        throw new InvalidDataException("备份不允许链接或目录条目。");
                    int limit = item.FullName == "backup-manifest.json" ? 1024 * 1024 : item.FullName.StartsWith("templates/", StringComparison.Ordinal) ? MaxEntryBytes : 262144;
                    if (item.Length < 0 || item.Length > limit || (total += item.Length) > MaxExpandedBytes) throw new InvalidDataException("备份展开大小超过上限。");
                    using (var stream = item.Open()) result.Files.Add(item.FullName, ReadStream(stream, limit));
                    if (result.Files[item.FullName].LongLength != item.Length) throw new InvalidDataException("备份条目长度不符。");
                }
            }
            byte[] manifestBytes;
            if (!result.Files.TryGetValue("backup-manifest.json", out manifestBytes)) throw new InvalidDataException("缺少备份清单。");
            Manifest manifest;
            try { manifest = Json().Deserialize<Manifest>(Utf8.GetString(manifestBytes)); }
            catch (Exception ex) when (ex is ArgumentException || ex is InvalidOperationException || ex is DecoderFallbackException) { throw new InvalidDataException("备份清单无法读取。"); }
            DateTime stamp;
            if (manifest == null || manifest.Product != Product || manifest.FormatVersion != 1 || string.IsNullOrWhiteSpace(manifest.ApplicationVersion) || manifest.ApplicationVersion.Length > 64 ||
                !DateTime.TryParseExact(manifest.CreatedUtc, "o", CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out stamp) || manifest.Entries == null || manifest.Entries.Count > MaxEntries || manifest.Entries.Count != result.Files.Count - 1)
                throw new InvalidDataException("备份格式或清单版本不受支持。");
            var entries = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in manifest.Entries)
            {
                byte[] data;
                if (item == null || item.Path == "backup-manifest.json" || !AllowedName(item.Path) || !entries.Add(item.Path.Normalize(NormalizationForm.FormC)) ||
                    !result.Files.TryGetValue(item.Path, out data) || item.Length != data.LongLength || !HashValue(item.Sha256) || !string.Equals(Hash(data), item.Sha256, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("备份内容与清单长度或SHA-256不符。");
            }
            result.Files.Remove("backup-manifest.json");
            var templates = result.Files.Where(p => p.Key.StartsWith("templates/", StringComparison.Ordinal)).ToArray();
            int invalid = templates.Count(p => !ReadableTemplate(p.Value));
            MaintenanceStationSnapshot station = null;
            byte[] stationBytes;
            if (result.Files.TryGetValue("station-settings.json", out stationBytes)) station = ReadStation(stationBytes);
            var warnings = new List<string>();
            if (invalid > 0) warnings.Add(invalid + " 个XML需复核，备份保留其原始字节。");
            if (station == null) warnings.Add(manifest.StationNote == "工位配置无法完整读取，备份不含工位设置。" ? manifest.StationNote : "备份不含工位设置。");
            result.Info = new MaintenanceBackupInfo { ArchiveSha256 = Hash(bytes), ApplicationVersion = manifest.ApplicationVersion, CreatedUtc = manifest.CreatedUtc,
                TemplateCount = templates.Length, InvalidTemplateCount = invalid, PreferenceCount = result.Files.Keys.Count(k => k.StartsWith("preferences/", StringComparison.Ordinal)),
                StationSettings = station, StationNote = station == null ? warnings.Last() : "含工位连接设置；不含工位密钥。", Warnings = warnings.ToArray() };
            return result;
        }

        private static MaintenanceStationSnapshot ReadStation(byte[] bytes)
        {
            try
            {
                var raw = Json().DeserializeObject(Utf8.GetString(bytes)) as Dictionary<string, object>;
                if (raw == null || raw.Keys.Any(k => !new[] { "ListenAddress", "Port", "Station", "RemoteHost", "Printers" }.Contains(k, StringComparer.Ordinal))) throw new InvalidDataException();
                object mappings;
                if (!raw.TryGetValue("Printers", out mappings) || !(mappings is object[])) throw new InvalidDataException();
                foreach (object mapping in (object[])mappings)
                {
                    var record = mapping as Dictionary<string, object>;
                    if (record == null || record.Keys.Any(k => k != "Key" && k != "Queue")) throw new InvalidDataException();
                }
                var station = Json().Deserialize<MaintenanceStationSnapshot>(Utf8.GetString(bytes)); station.Validate(); return station;
            }
            catch (Exception ex) when (ex is ArgumentException || ex is InvalidOperationException || ex is DecoderFallbackException) { throw new InvalidDataException("备份工位设置无法读取。"); }
        }
        private static bool ReadableTemplate(byte[] bytes)
        {
            try
            {
                bool unknown = false;
                var events = new XmlDeserializationEvents { OnUnknownAttribute = (s, e) => unknown = true, OnUnknownElement = (s, e) => unknown = true };
                using (var memory = new MemoryStream(bytes, false))
                using (var reader = XmlReader.Create(memory, new XmlReaderSettings { XmlResolver = null, DtdProcessing = DtdProcessing.Prohibit, MaxCharactersInDocument = MaxEntryBytes }))
                {
                    var model = (LabelSpec)new XmlSerializer(typeof(LabelSpec)).Deserialize(reader, events);
                    return !unknown && model != null && model.Validate() == null;
                }
            }
            catch (Exception ex) when (ex is InvalidOperationException || ex is XmlException || ex is ArgumentException || ex is IOException) { return false; }
        }
        private static bool AllowedName(string name)
        {
            if (name == "backup-manifest.json" || name == "station-settings.json") return true;
            if (name == null || name.Length > 220 || name.Contains('\\') || name.Contains(':') || name.StartsWith("/", StringComparison.Ordinal)) return false;
            if (name.StartsWith("preferences/", StringComparison.Ordinal)) return Preferences.Contains(name.Substring("preferences/".Length), StringComparer.Ordinal);
            if (!name.StartsWith("templates/", StringComparison.Ordinal)) return false;
            try { RequireLeaf(name.Substring("templates/".Length)); return true; } catch (InvalidDataException) { return false; }
        }
        private static void RequireLeaf(string name)
        {
            if (string.IsNullOrWhiteSpace(name) || name.Length > 180 || name != Path.GetFileName(name) || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
                name.Any(char.IsControl) || name.EndsWith(" ", StringComparison.Ordinal) || name.EndsWith(".", StringComparison.Ordinal) ||
                !name.EndsWith(".xml", StringComparison.OrdinalIgnoreCase) || DeviceName.IsMatch(name)) throw new InvalidDataException("模板文件名不安全。");
        }
        private static string PlainDirectory(string path) { return TemplateCatalog.ValidateWorkspaceRoot(path); }
        private static void EnsureCanCreateDirectory(string path)
        {
            string ancestor = Path.GetFullPath(path);
            while (!Directory.Exists(ancestor))
            {
                if (File.Exists(ancestor)) throw new IOException("目标目录被文件占用。");
                ancestor = Path.GetDirectoryName(ancestor); if (ancestor == null) throw new DirectoryNotFoundException();
            }
            PlainDirectory(ancestor);
        }
        private static byte[] ReadPlain(string path, int limit)
        {
            string full = Path.GetFullPath(path); PlainDirectory(Path.GetDirectoryName(full));
            using (var stream = new FileStream(full, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                TemplateCatalog.VerifyOpenedFile(stream, full);
                if (stream.Length > limit) throw new InvalidDataException("文件超过备份大小上限。");
                return ReadStream(stream, limit);
            }
        }
        private static byte[] ReadStream(Stream stream, int limit)
        {
            using (var memory = new MemoryStream())
            {
                var buffer = new byte[8192]; int count;
                while ((count = stream.Read(buffer, 0, buffer.Length)) > 0) { if (memory.Length + count > limit) throw new InvalidDataException("文件展开超过大小上限。"); memory.Write(buffer, 0, count); }
                return memory.ToArray();
            }
        }
        private static void WriteEntry(ZipArchive zip, string name, byte[] bytes) { using (var stream = zip.CreateEntry(name, CompressionLevel.Optimal).Open()) stream.Write(bytes, 0, bytes.Length); }
        private static void WriteNew(string path, byte[] bytes) { using (var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None)) { file.Write(bytes, 0, bytes.Length); file.Flush(true); } }
        private static void WritePreference(string target, byte[] bytes)
        {
            // Empty navigation preferences are legitimate. The export helper intentionally
            // rejects empty artifacts, so use an atomic writer that preserves zero bytes here.
            string directory = PlainDirectory(Path.GetDirectoryName(target));
            string temporary = Path.Combine(directory, ".bearlp-preference-" + Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                WriteNew(temporary, bytes);
                if (File.Exists(target)) File.Replace(temporary, target, null); else File.Move(temporary, target);
            }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
        }
        private static bool Same(byte[] a, byte[] b) { return a == null || b == null ? a == b : a.SequenceEqual(b); }
        private static void RequireZip(string path) { if (string.IsNullOrWhiteSpace(path) || !string.Equals(Path.GetExtension(path), ".zip", StringComparison.OrdinalIgnoreCase)) throw new ArgumentException("请选择.zip文件。"); }
    }
}
