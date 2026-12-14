using System;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Xml;
using Microsoft.Win32.SafeHandles;

namespace bearlp
{
    internal static partial class TemplateCatalog
    {
        private const uint RenameDeleteAccess = 0x00010000;
        private const uint RenameReadAttributes = 0x00000080;
        private const uint RenameGenericReadWrite = 0xC0000000;
        private const uint RenameOpenReparsePoint = 0x00200000;
        private const int RenameInformationClass = 3;
        private const int DispositionInformationClass = 4;
        private const int RenameMaximumBytes = 16 * 1024 * 1024;

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool WriteFile(SafeFileHandle file, IntPtr bytes, uint count, out uint written, IntPtr overlapped);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool FlushFileBuffers(SafeFileHandle file);

        internal static string RenameRestriction(string code)
        {
            string restriction = DeleteRestriction(code);
            return restriction == null ? null : restriction.Replace("不能删除", "不能重命名");
        }

        internal static string RenameTemplate(string sourcePath, string newCode)
        {
            return RenameTemplate(sourcePath, newCode, null);
        }

        /// <summary>The notification must update in-memory identity only, and undo its own changes on failure.</summary>
        internal static string RenameTemplate(string sourcePath, string newCode, Action<string, string> onRenamed)
        {
            string sourceCode = CodeFromPath(sourcePath);
            CheckCode(newCode);
            string directory = Root;
            string source = Path.Combine(directory, sourceCode + ".xml");
            string destination = Path.Combine(directory, newCode + ".xml");
            using (var heldRoot = LockForMove(directory, true))
            using (var original = LockForMove(source, false))
            {
                // Check against the real directory entry rather than caller-provided case.
                string actualName = FinalFileName(original);
                source = Path.Combine(directory, actualName);
                sourceCode = Path.GetFileNameWithoutExtension(actualName);
                if (string.Equals(source, destination, StringComparison.Ordinal)) return source;
                string restriction = RenameRestriction(sourceCode);
                if (restriction != null) throw new InvalidOperationException(restriction);
                FileInfoByHandle info;
                if (!GetFileInformationByHandle(original, out info)) throw RenameError(UiText.Get("无法读取原模板属性"));
                if (((FileAttributes)info.Attributes & FileAttributes.ReadOnly) != 0)
                    throw new IOException(UiText.Get("模板为只读文件，不能重命名。"));
                bool caseOnly = string.Equals(source, destination, StringComparison.OrdinalIgnoreCase);
                if (!caseOnly && (File.Exists(destination) || Directory.Exists(destination)))
                    throw new IOException(UiText.Get("同名模板已存在：") + newCode);

                // Load the saved model under the source lock. Never serialize the active editor.
                LabelSpec saved = LabelSpec.Load(source, true);
                string problem = saved.Validate();
                if (problem != null) throw new InvalidDataException(UiText.Get("模板无效：") + problem);
                byte[] bytes = RenamedXml(source, newCode, saved.GenericLayout != null);
                string preparedPath = Path.Combine(directory, ".bearlp-rename-" + Guid.NewGuid().ToString("N") + ".tmp");
                string backupPath = Path.Combine(directory, ".bearlp-original-" + Guid.NewGuid().ToString("N") + ".bak");
                using (var prepared = CreateRenamePrepared(preparedPath))
                {
                    bool movedOriginal = false, originalDeletePending = false, committed = false;
                    try
                    {
                        WriteRenamePrepared(prepared, bytes);
                        VerifyHandle(prepared, preparedPath, false);
                        MoveRenameHandle(original, backupPath);
                        movedOriginal = true;
                        MoveRenameHandle(prepared, destination);
                        // Perform the last fallible cleanup operation before notifying the UI.
                        // The original remains open and can have this flag cleared for rollback.
                        SetRenameDisposition(original, true);
                        originalDeletePending = true;
                        onRenamed?.Invoke(source, destination);
                        committed = true;
                        return destination;
                    }
                    catch (Exception failure)
                    {
                        Exception rollbackFailure = null;
                        try
                        {
                            if (originalDeletePending) SetRenameDisposition(original, false);
                            // Delete this exact prepared object, never a path that another process
                            // could have replaced. Closing it frees the name for case-only rollback.
                            SetRenameDisposition(prepared, true);
                            prepared.Dispose();
                            if (movedOriginal) MoveRenameHandle(original, source);
                        }
                        catch (Exception rollback) { rollbackFailure = rollback; }
                        if (rollbackFailure != null)
                            throw new IOException(UiText.Get("重命名未完成，原模板已保留在：") + (movedOriginal ? backupPath : source) +
                                UiText.Get("。请勿覆盖同名文件，并检查目录权限或占用。"), new AggregateException(failure, rollbackFailure));
                        throw;
                    }
                    finally
                    {
                        // On success, only SafeFileHandle.Close remains: no further I/O or UI callback.
                        // On failure, the catch already removed our prepared object by its held handle.
                        if (!committed && !prepared.IsClosed) prepared.Dispose();
                    }
                }
            }
        }

        private static string FinalFileName(SafeFileHandle handle)
        {
            var name = new StringBuilder(32768);
            uint length = GetFinalPathNameByHandle(handle, name, (uint)name.Capacity, 0);
            if (length == 0 || length >= name.Capacity) throw RenameError(UiText.Get("无法核对原模板名称"));
            return Path.GetFileName(name.ToString());
        }

        private static byte[] RenamedXml(string source, string newCode, bool generic)
        {
            byte[] original;
            using (var file = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
            using (var copy = new MemoryStream())
            {
                VerifyOpenedFile(file, source);
                if (file.Length > RenameMaximumBytes) throw new InvalidDataException(UiText.Get("模板超过16 MiB。"));
                file.CopyTo(copy);
                original = copy.ToArray();
            }
            if (!generic) return original;
            var document = new XmlDocument { PreserveWhitespace = true, XmlResolver = null };
            using (var input = new MemoryStream(original))
            using (var reader = XmlReader.Create(input, new XmlReaderSettings {
                DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = RenameMaximumBytes }))
                document.Load(reader);
            document.DocumentElement["GenericLayout"].SetAttribute("Name", newCode);
            using (var output = new MemoryStream())
            {
                using (var writer = XmlWriter.Create(output, new XmlWriterSettings {
                    Encoding = new UTF8Encoding(false), Indent = false, NewLineHandling = NewLineHandling.None, CloseOutput = false }))
                    document.Save(writer);
                if (output.Length > RenameMaximumBytes) throw new InvalidDataException(UiText.Get("更名后的模板超过16 MiB。"));
                return output.ToArray();
            }
        }

        private static SafeFileHandle CreateRenamePrepared(string path)
        {
            var file = CreateFile(path, RenameGenericReadWrite | RenameDeleteAccess | RenameReadAttributes,
                1 /* FILE_SHARE_READ */, IntPtr.Zero, 1 /* CREATE_NEW */, RenameOpenReparsePoint, IntPtr.Zero);
            if (file.IsInvalid)
            {
                var error = RenameError(UiText.Get("无法准备重命名文件"));
                file.Dispose();
                throw error;
            }
            return file;
        }

        private static void WriteRenamePrepared(SafeFileHandle file, byte[] bytes)
        {
            var pin = GCHandle.Alloc(bytes, GCHandleType.Pinned);
            try
            {
                int position = 0;
                while (position < bytes.Length)
                {
                    uint written;
                    if (!WriteFile(file, IntPtr.Add(pin.AddrOfPinnedObject(), position),
                        (uint)(bytes.Length - position), out written, IntPtr.Zero) || written == 0)
                        throw RenameError(UiText.Get("无法写入重命名文件"));
                    position += checked((int)written);
                }
                if (!FlushFileBuffers(file)) throw RenameError(UiText.Get("无法完整保存重命名文件"));
            }
            finally { pin.Free(); }
        }

        private static void MoveRenameHandle(SafeFileHandle file, string destination)
        {
            byte[] name = Encoding.Unicode.GetBytes(destination);
            int offset = Marshal.OffsetOf(typeof(RenameInfo), "FirstChar").ToInt32();
            int size = Math.Max(Marshal.SizeOf(typeof(RenameInfo)), offset + name.Length + 2);
            IntPtr data = Marshal.AllocHGlobal(size);
            try
            {
                Marshal.StructureToPtr(new RenameInfo { Length = (uint)name.Length }, data, false);
                Marshal.Copy(name, 0, IntPtr.Add(data, offset), name.Length);
                Marshal.WriteInt16(data, offset + name.Length, 0);
                if (!SetFileInformationByHandle(file, RenameInformationClass, data, (uint)size))
                    throw RenameError(UiText.Get("无法提交模板重命名"));
            }
            finally { Marshal.FreeHGlobal(data); }
        }

        private static void SetRenameDisposition(SafeFileHandle file, bool delete)
        {
            IntPtr data = Marshal.AllocHGlobal(1);
            try
            {
                Marshal.WriteByte(data, delete ? (byte)1 : (byte)0);
                if (!SetFileInformationByHandle(file, DispositionInformationClass, data, 1))
                    throw RenameError(delete ? UiText.Get("无法清理重命名事务文件") : UiText.Get("无法恢复原模板"));
            }
            finally { Marshal.FreeHGlobal(data); }
        }

        private static IOException RenameError(string message)
        {
            var native = new Win32Exception(Marshal.GetLastWin32Error());
            return new IOException(message + UiText.Get("：") + native.Message, native);
        }
    }
}
