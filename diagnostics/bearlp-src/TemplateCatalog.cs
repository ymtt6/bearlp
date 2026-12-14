using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.Win32.SafeHandles;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;

namespace bearlp
{
    internal static partial class TemplateCatalog
    {
        public static string BuiltinRoot => Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "template");
        private static string workspaceRoot;
        // Only the interactive process selects a workspace. CLI and station processes
        // start with BuiltinRoot and never restore the desktop's recent directories.
        internal static string WorkspaceRoot => workspaceRoot;
        public static string Root => workspaceRoot ?? BuiltinRoot;

        internal static string ValidateWorkspaceRoot(string directory)
        {
            if (string.IsNullOrWhiteSpace(directory)) throw new ArgumentException("请选择模板目录。");
            string full = Path.GetFullPath(directory);
            string volume = Path.GetPathRoot(full);
            if (full.StartsWith(@"\\", StringComparison.Ordinal) || full.Length > volume.Length)
                full = full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (!Directory.Exists(full)) throw new DirectoryNotFoundException("模板目录不存在或不可访问：" + full);
            using (var handle = CreateFile(full, 0x80, 7, IntPtr.Zero, 3, 0x02200000, IntPtr.Zero))
            {
                if (handle.IsInvalid) throw new IOException("无法打开模板目录：" + full, new Win32Exception(Marshal.GetLastWin32Error()));
                VerifyHandle(handle, full, true);
            }
            // Validate read access without creating files or copying the directory.
            using (var entries = Directory.EnumerateFileSystemEntries(full).GetEnumerator()) entries.MoveNext();
            return full;
        }

        internal static void SetWorkspaceRoot(string directory)
        {
            string validated = ValidateWorkspaceRoot(directory);
            workspaceRoot = validated;
        }

        internal static void ResetWorkspaceRoot() { workspaceRoot = null; }
        [StructLayout(LayoutKind.Sequential)]
        private struct FileInfoByHandle
        {
            public uint Attributes;
            public System.Runtime.InteropServices.ComTypes.FILETIME Created, Accessed, Written;
            public uint Volume, SizeHigh, SizeLow, Links, IndexHigh, IndexLow;
        }
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GetFileInformationByHandle(SafeFileHandle handle, out FileInfoByHandle info);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern uint GetFinalPathNameByHandle(SafeFileHandle handle, StringBuilder path, uint length, uint flags);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr security,
            uint disposition, uint flags, IntPtr template);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool SetFileInformationByHandle(SafeFileHandle handle, int informationClass, IntPtr data, uint length);
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct RenameInfo { public uint Replace; public IntPtr RootDirectory; public uint Length; public ushort FirstChar; }

        internal static void VerifyOpenedFile(FileStream file, string path)
        {
            VerifyHandle(file.SafeFileHandle, path, false);
        }

        private static void VerifyHandle(SafeFileHandle handle, string path, bool directory)
        {
            FileInfoByHandle info;
            if (!GetFileInformationByHandle(handle, out info))
                throw new IOException("无法核对模板文件。", new Win32Exception(Marshal.GetLastWin32Error()));
            var target = new StringBuilder(32768);
            uint n = GetFinalPathNameByHandle(handle, target, (uint)target.Capacity, 0);
            string full = Path.GetFullPath(path);
            string expected = full.StartsWith(@"\\", StringComparison.Ordinal)
                ? @"\\?\UNC\" + full.Substring(2) : @"\\?\" + full;
            var attributes = (FileAttributes)info.Attributes;
            if ((attributes & FileAttributes.ReparsePoint) != 0 || directory != ((attributes & FileAttributes.Directory) != 0) ||
                (!directory && info.Links != 1) || n == 0 || n >= target.Capacity ||
                !string.Equals(expected.TrimEnd('\\'), target.ToString().TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                throw new IOException("模板目录只允许普通目录和 XML 文件，不能通过链接访问。");
        }
        private static readonly Regex DeviceName = new Regex(@"^(CON|PRN|AUX|NUL|CONIN\$|CONOUT\$|COM[0-9¹²³]|LPT[0-9¹²³])(\.|$)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static void CheckCode(string code)
        {
            if (string.IsNullOrWhiteSpace(code) || code.Length > 128 || code != code.Trim() ||
                code[0] == '.' || code.EndsWith(".", StringComparison.Ordinal) ||
                code.EndsWith(".xml", StringComparison.OrdinalIgnoreCase) ||
                code.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || DeviceName.IsMatch(code))
                throw new ArgumentException("模板编码必须是单个有效文件名，不含路径或 .xml 后缀。");
        }

        private static void CheckRoot()
        {
            if (workspaceRoot == null) Directory.CreateDirectory(Root);
            else if (!Directory.Exists(Root)) throw new DirectoryNotFoundException("工作区目录已不存在：" + Root);
            if ((File.GetAttributes(Root) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("模板目录不能使用链接。");
        }

        public static string CodeFromPath(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("请选择当前模板目录中的 XML。");
            string full = Path.GetFullPath(path);
            if (!string.Equals(Path.GetDirectoryName(full), Root, StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(Path.GetExtension(full), ".xml", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("请选择当前工作区目录第一层的 XML：" + Root);
            string code = Path.GetFileNameWithoutExtension(full);
            CheckCode(code);
            CheckRoot();
            if (File.Exists(full) && (File.GetAttributes(full) & (FileAttributes.ReparsePoint | FileAttributes.Directory)) != 0)
                throw new IOException("目录模板不能是链接或目录：" + code);
            return code;
        }

        private static string PathFor(string code)
        {
            CheckCode(code);
            string path = Path.Combine(Root, code + ".xml");
            CodeFromPath(path);
            return path;
        }

        public static string PathForNew(string code)
        {
            string path = PathFor(code);
            if (File.Exists(path) || Directory.Exists(path)) throw new IOException("同名模板已存在：" + code);
            return path;
        }

        public static string Resolve(string code)
        {
            string path = PathFor(code);
            LabelSpec spec = LabelSpec.Load(path, true);
            string problem = spec.Validate();
            if (problem != null) throw new InvalidDataException("模板 " + code + " 无效：" + problem);
            return path;
        }

        public static string[] ListFiles()
        {
            CheckRoot();
            var files = new List<string>();
            foreach (string path in Directory.EnumerateFiles(Root, "*.xml", SearchOption.TopDirectoryOnly))
            {
                try { files.Add(Resolve(CodeFromPath(path))); }
                catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is ArgumentException ||
                    ex is XmlException || ex is UnauthorizedAccessException || ex is SecurityException) { }
            }
            files.Sort(StringComparer.OrdinalIgnoreCase);
            return files.ToArray();
        }

        // The v1 station endpoint has no template parameter and always reads this one filename.
        internal static string DeleteRestriction(string code)
        {
            if (!string.Equals(code, "标准厂内码", StringComparison.OrdinalIgnoreCase)) return null;
            if (!string.Equals(Root, BuiltinRoot, StringComparison.OrdinalIgnoreCase)) return null;
            var runtime = Directory.GetParent(Root);
            string installed = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                "CETA-bearlp-193", "Runtime");
            if (runtime != null && (string.Equals(runtime.FullName, installed, StringComparison.OrdinalIgnoreCase) || BrandCompatibility.IsLegacyStationRuntime(runtime.FullName) ||
                (runtime.Parent != null && File.Exists(Path.Combine(runtime.Parent.FullName, "station-agent.json"))))
                )
                return "不能删除「标准厂内码」。这台工控机的 CETA 旧版（v1）厂内码打印接口固定使用 标准厂内码.xml。";
            return null;
        }

        private static SafeFileHandle LockForMove(string path, bool directory)
        {
            // Deny rename/replacement and writes while checking and moving; open the link itself to reject it.
            var handle = CreateFile(path, directory ? 0x80u : 0x10080u, 1, IntPtr.Zero, 3,
                0x00200000u | (directory ? 0x02000000u : 0u), IntPtr.Zero);
            if (handle.IsInvalid)
            {
                var error = new Win32Exception(Marshal.GetLastWin32Error());
                handle.Dispose();
                throw new IOException("模板目录或文件不可访问，可能正在使用：" + path + "（" + error.Message + "）", error);
            }
            try { VerifyHandle(handle, path, directory); return handle; }
            catch { handle.Dispose(); throw; }
        }

        internal static string MoveToRecovery(string path)
        {
            string code = CodeFromPath(path);
            string restriction = DeleteRestriction(code);
            if (restriction != null) throw new InvalidOperationException(restriction);
            string source = Path.Combine(Root, code + ".xml");
            using (var root = LockForMove(Root, true))
            using (var file = LockForMove(source, false))
            {
                string recovery = Path.Combine(Root, "回收区");
                Directory.CreateDirectory(recovery);
                using (var heldRecovery = LockForMove(recovery, true))
                {
                    string entry = Path.Combine(recovery, DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N").Substring(0, 12));
                    Directory.CreateDirectory(entry);
                    using (var heldEntry = LockForMove(entry, true))
                    {
                        string destination = Path.Combine(entry, Path.GetFileName(source));
                        // Rename this exact verified handle. ReplaceIfExists is false (including on a collision).
                        byte[] name = Encoding.Unicode.GetBytes(destination);
                        int offset = Marshal.OffsetOf(typeof(RenameInfo), "FirstChar").ToInt32();
                        int size = Math.Max(Marshal.SizeOf(typeof(RenameInfo)), offset + name.Length + 2);
                        IntPtr data = Marshal.AllocHGlobal(size);
                        try {
                            Marshal.StructureToPtr(new RenameInfo { Length = (uint)name.Length }, data, false);
                            Marshal.Copy(name, 0, IntPtr.Add(data, offset), name.Length);
                            Marshal.WriteInt16(data, offset + name.Length, 0);
                            if (!SetFileInformationByHandle(file, 3 /* FileRenameInfo */, data, (uint)size)) {
                                var error = new Win32Exception(Marshal.GetLastWin32Error());
                                throw new IOException("移入回收区失败：" + error.Message, error);
                            }
                        } finally { Marshal.FreeHGlobal(data); }
                        return destination;
                    }
                }
            }
        }

        public static string ImportBtw(string source, string code)
        {
            if (!Program.IsBtw(source)) throw new ArgumentException("请选择 BarTender .btw 原件。");
            string path = PathForNew(code);
            var spec = BtwImporter.Load(source);
            string error = spec.Validate();
            if (error != null) throw new InvalidDataException(error);
            spec.Save(path, false);
            return path;
        }

        public static string ImportXml(string source, string code)
        {
            if (source == null) throw new ArgumentNullException("source");
            if (!string.Equals(Path.GetExtension(source), ".xml", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("请选择 bearlp 的 .xml 模板文件。");
            string full = Path.GetFullPath(source);
            if (!File.Exists(full)) throw new FileNotFoundException("找不到模板文件：" + full, full);
            if ((File.GetAttributes(full) & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0)
                throw new IOException("请选择本地普通 XML 文件，不能是链接或目录。");

            // 先确认来源是 bearlp 模板，再占用新编码，避免留下半成品。
            var probe = new XmlDocument { XmlResolver = null };
            try
            {
                using (var fs = new FileStream(full, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
                using (var reader = XmlReader.Create(fs, new XmlReaderSettings {
                    DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 16L * 1024 * 1024 }))
                {
                    probe.Load(reader);
                }
            }
            catch (XmlException ex)
            {
                throw new InvalidDataException("XML 格式错误：" + ex.Message, ex);
            }
            var root = probe.DocumentElement;
            LabelSpec spec;
            if (root != null && root.Name == "LabelSpec" && root.NamespaceURI.Length == 0 &&
                root["LabelWidthMm"] != null && root["LabelHeightMm"] != null)
            {
                spec = LabelSpec.Load(full);
            }
            else if (root != null && root.Name == "BarTenderFormat" && root.NamespaceURI.Length == 0)
            {
                // 现场还有一批由 btw2xml.py 导出的 BarTenderFormat XML，按同一个编辑器模型导入。
                spec = BtwXmlImporter.Convert(probe, code);
            }
            else if (root != null && root.Name == "template" && root.NamespaceURI.Length == 0 &&
                root["panels"] != null)
            {
                // 标签设计器导出的 template/panels/printElements XML。
                spec = PanelTemplateImporter.Convert(probe, code);
            }
            else
            {
                throw new InvalidDataException("所选 XML 无法识别：应为 bearlp 模板（根元素 LabelSpec）、btw2xml.py 导出的 BarTenderFormat，或标签设计器导出的 template/panels XML。");
            }

            string problem = spec.Validate();
            if (problem != null) throw new InvalidDataException("模板无效：" + problem);
            string path = PathForNew(code);
            spec.Save(path, false);
            return path;
        }
    }
}
