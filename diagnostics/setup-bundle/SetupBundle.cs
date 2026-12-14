using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows.Forms;

internal static class SetupBundle
{
    private const string ResourceName = "bearlp.Package.zip";
    private const long MaxExpandedBytes = 128L * 1024 * 1024;
    private const int MaxEntries = 512;
    private static readonly JavaScriptSerializer Json = new JavaScriptSerializer { MaxJsonLength = 2 * 1024 * 1024 };
    private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);
    private sealed class Manifest { public string version { get; set; } public Dictionary<string, string> files { get; set; } }
    private static string Digest(Stream stream)
    {
        using (var sha = SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "");
    }
    private static string FileDigest(string file) { using (var input = File.OpenRead(file)) return Digest(input); }
    private static Stream Payload()
    {
        var stream = typeof(SetupBundle).Assembly.GetManifestResourceStream(ResourceName);
        if (stream == null) throw new InvalidDataException("安装资源缺失。");
        if (stream.Length < 22 || stream.Length > MaxExpandedBytes) { stream.Dispose(); throw new InvalidDataException("安装资源大小无效。"); }
        if (!string.Equals(Digest(stream), BundleMetadata.PayloadHash, StringComparison.OrdinalIgnoreCase)) { stream.Dispose(); throw new InvalidDataException("安装资源校验失败。"); }
        stream.Position = 0;
        return stream;
    }
    private static string Root(string path)
    {
        string full = Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (string.IsNullOrEmpty(full) || Path.GetPathRoot(full).TrimEnd('\\', '/') == full)
            throw new InvalidDataException("请选择新的安装包解压目录。");
        return full;
    }
    private static void CheckAncestors(string full)
    {
        var current = new DirectoryInfo(full);
        while (current != null) {
            if (current.Exists && (current.Attributes & FileAttributes.ReparsePoint) != 0) throw new IOException("解压路径包含文件系统链接。");
            current = current.Parent;
        }
    }
    private static string Target(string root, string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name.IndexOfAny(new[] { ':', '\\', '\0' }) >= 0 ||
            name.StartsWith("/", StringComparison.Ordinal) || name.Split('/').Any(part => part == ".." || part == "." || part.EndsWith(".", StringComparison.Ordinal) || part.EndsWith(" ", StringComparison.Ordinal)))
            throw new InvalidDataException("安装包中有无效路径：" + name);
        string full = Path.GetFullPath(Path.Combine(root, name.Replace('/', Path.DirectorySeparatorChar)));
        if (!full.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("安装包路径越界：" + name);
        return full;
    }
    private static Manifest VerifyFiles(string directory)
    {
        string root = Root(directory); CheckAncestors(root);
        string manifestPath = Path.Combine(root, "package-manifest.json");
        if (!File.Exists(manifestPath) || new FileInfo(manifestPath).Length > 1024 * 1024) throw new InvalidDataException("安装清单缺失或过大。");
        var manifest = Json.Deserialize<Manifest>(File.ReadAllText(manifestPath, Utf8));
        if (manifest == null || manifest.version != BundleMetadata.Version || manifest.files == null || manifest.files.Count == 0 || manifest.files.Count > MaxEntries)
            throw new InvalidDataException("安装清单版本无效。");
        foreach (var entry in manifest.files) {
            string path = Target(root, entry.Key.Replace('\\', '/'));
            if (entry.Value == null || entry.Value.Length != 64 || entry.Value.Any(c => !Uri.IsHexDigit(c)) ||
                !File.Exists(path) || (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0 ||
                !string.Equals(FileDigest(path), entry.Value, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("安装文件校验失败：" + entry.Key);
        }
        foreach (string required in new[] { "bearlp-Setup.exe", "Install-Station.ps1", "StationAgent.exe", "Runtime/bearlp.exe" })
            if (!manifest.files.Keys.Any(key => key.Replace('\\', '/') == required)) throw new InvalidDataException("安装清单缺少：" + required);
        return manifest;
    }
    private static Manifest Extract(string directory)
    {
        string root = Root(directory);
        CheckAncestors(root);
        if (Directory.Exists(root) || File.Exists(root)) throw new IOException("解压目标必须是全新目录。");
        using (var input = Payload())
        using (var zip = new ZipArchive(input, ZipArchiveMode.Read, false)) {
            if (zip.Entries.Count == 0 || zip.Entries.Count > MaxEntries) throw new InvalidDataException("安装包文件数量超限。");
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            long total = 0;
            foreach (var entry in zip.Entries) {
                Target(root, entry.FullName.TrimEnd('/'));
                int unixType = (entry.ExternalAttributes >> 16) & 0xF000;
                if (unixType != 0 && unixType != 0x8000 && unixType != 0x4000) throw new InvalidDataException("安装包含不支持的文件类型。");
                if (!names.Add(entry.FullName.TrimEnd('/'))) throw new InvalidDataException("安装包存在重复路径。");
                total = checked(total + entry.Length);
                if (entry.Length < 0 || total > MaxExpandedBytes) throw new InvalidDataException("安装包展开后过大。");
            }
            Directory.CreateDirectory(root);
            foreach (var entry in zip.Entries) {
                string target = Target(root, entry.FullName.TrimEnd('/'));
                if (entry.FullName.EndsWith("/", StringComparison.Ordinal)) { Directory.CreateDirectory(target); continue; }
                Directory.CreateDirectory(Path.GetDirectoryName(target));
                using (var source = entry.Open())
                using (var output = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None)) {
                    var buffer = new byte[65536]; long written = 0; int count;
                    while ((count = source.Read(buffer, 0, buffer.Length)) != 0) {
                        written = checked(written + count);
                        if (written > entry.Length || written > MaxExpandedBytes) throw new InvalidDataException("安装包文件长度不符。");
                        output.Write(buffer, 0, count);
                    }
                    if (written != entry.Length) throw new InvalidDataException("安装包文件不完整。");
                    output.Flush(true);
                }
            }
        }
        return VerifyFiles(root);
    }
    private static void Write(object value)
    {
        byte[] bytes = Utf8.GetBytes(Json.Serialize(value) + Environment.NewLine);
        using (var output = Console.OpenStandardOutput()) output.Write(bytes, 0, bytes.Length);
    }
    private static void CleanOwnedDirectory(string directory, string token)
    {
        string root = Root(directory);
        string expected = Root(Path.Combine(Path.GetTempPath(), "bearlp-Setup-" + token));
        if (root != expected || !Directory.Exists(root)) return;
        CheckAncestors(root);
        var pending = new Stack<string>();
        pending.Push(root);
        while (pending.Count != 0) {
            foreach (string entry in Directory.GetFileSystemEntries(pending.Pop())) {
                var attributes = File.GetAttributes(entry);
                if ((attributes & FileAttributes.ReparsePoint) != 0) throw new IOException("临时目录中出现链接，已保留供检查。");
                if ((attributes & FileAttributes.Directory) != 0) pending.Push(entry);
            }
        }
        Directory.Delete(root, true);
    }
    [STAThread]
    private static int Main(string[] args)
    {
        string owned = null, token = null;
        try {
            if (args.Length == 1 && args[0] == "--selftest") {
                using (var input = Payload()) Write(new { version = BundleMetadata.Version, payloadSha256 = BundleMetadata.PayloadHash, bytes = input.Length, verified = true });
                return 0;
            }
            if (args.Length == 2 && args[0] == "--verify-only") {
                var manifest = Extract(args[1]); Write(new { version = manifest.version, directory = Path.GetFullPath(args[1]), files = manifest.files.Count, verified = true }); return 0;
            }
            if (args.Length == 2 && args[0] == "--check-extracted") {
                var manifest = VerifyFiles(args[1]); Write(new { version = manifest.version, files = manifest.files.Count, verified = true }); return 0;
            }
            bool launchLog = args.Length == 2 && args[0] == "--launch-log";
            if (args.Length != 0 && !launchLog) throw new ArgumentException("参数无效。");
            string logPath = launchLog ? Path.GetFullPath(args[1]) : null;
            if (logPath != null && (File.Exists(logPath) || Directory.Exists(logPath))) throw new IOException("启动记录必须使用新文件。");
            token = Guid.NewGuid().ToString("N");
            string candidate = Path.Combine(Path.GetTempPath(), "bearlp-Setup-" + token);
            Extract(candidate);
            owned = candidate;
            var start = new ProcessStartInfo(Path.Combine(owned, "bearlp-Setup.exe")) {
                WorkingDirectory = owned, UseShellExecute = true
            };
            using (var installer = Process.Start(start)) {
                if (installer == null) throw new IOException("无法启动安装向导。");
                if (logPath != null) {
                    byte[] logBytes = Utf8.GetBytes(Json.Serialize(new { wrapperId = Process.GetCurrentProcess().Id, installerId = installer.Id, directory = owned }));
                    using (var log = new FileStream(logPath, FileMode.CreateNew, FileAccess.Write, FileShare.Read)) {
                        log.Write(logBytes, 0, logBytes.Length);
                        log.Flush(true);
                    }
                }
                installer.WaitForExit(); return installer.ExitCode;
            }
        }
        catch (System.ComponentModel.Win32Exception ex) {
            if (ex.NativeErrorCode == 1223) {
                if (args.Length != 0) Write(new { verified = false, error = "安装已取消。" });
                return 1223;
            }
            if (args.Length != 0) Write(new { verified = false, error = ex.Message });
            else MessageBox.Show(ex.Message, "bearlp 安装包", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 2;
        }
        catch (Exception ex) {
            if (args.Length != 0) { Write(new { verified = false, error = ex.Message }); return 2; }
            MessageBox.Show(ex.Message, "bearlp 安装包", MessageBoxButtons.OK, MessageBoxIcon.Error); return 2;
        }
        finally {
            if (owned != null && token != null) {
                try { CleanOwnedDirectory(owned, token); }
                catch { /* Keep a failed or still-locked temporary extraction for inspection. */ }
            }
        }
    }
}
