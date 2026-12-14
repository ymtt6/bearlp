using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;
using System.Xml;
using System.Xml.Serialization;

namespace bearlp
{
    internal sealed class DraftSnapshot
    {
        public int Version { get; set; } = 1;
        public string Kind { get; set; }
        public string Title { get; set; }
        public string SourcePath { get; set; }
        public string SourceHash { get; set; }
        public string SavedUtc { get; set; }
        public string TemplateXml { get; set; }
        public Dictionary<string, string> Inputs { get; set; } = new Dictionary<string, string>();
        public string[] SampleFields { get; set; } = new string[0];
        public int Copies { get; set; } = 1;
        public int Step { get; set; }
        public bool Increment { get; set; }
        [ScriptIgnore] public string FilePath { get; set; }
        internal LabelSpec ReadTemplate()
        {
            using (var reader = XmlReader.Create(new StringReader(TemplateXml), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 24 * 1024 * 1024 }))
                return (LabelSpec)new XmlSerializer(typeof(LabelSpec)).Deserialize(reader);
        }
        internal static string Xml(LabelSpec spec)
        {
            using (var writer = new StringWriter(System.Globalization.CultureInfo.InvariantCulture))
            { new XmlSerializer(typeof(LabelSpec)).Serialize(writer, spec); return writer.ToString(); }
        }
        internal string Fingerprint()
        {
            var saved = SavedUtc; SavedUtc = null;
            try { return DraftRecoveryStore.HashText(DraftRecoveryStore.Serializer().Serialize(this)); }
            finally { SavedUtc = saved; }
        }
    }

    // Each process owns a locked session. Recovery/deletion always holds the abandoned session lock.
    internal sealed class DraftRecoveryStore : IDisposable
    {
        private static DraftRecoveryStore shared;
        internal static string StorageDirectoryOverride { get; set; }
        internal static DraftRecoveryStore Shared { get { return shared ?? (shared = new DraftRecoveryStore(StorageDirectoryOverride ?? Path.Combine(BrandCompatibility.UserDataRoot, "drafts"))); } }
        internal static void CloseShared() { shared?.Dispose(); shared = null; }
        private readonly string root, session;
        private readonly FileStream lease;
        internal string SessionDirectory { get { return session; } }
        internal string RecoveredTemplatesDirectory { get { return Path.Combine(Path.GetDirectoryName(root), "RecoveredTemplates"); } }
        internal static JavaScriptSerializer Serializer() { return new JavaScriptSerializer { MaxJsonLength = 32 * 1024 * 1024, RecursionLimit = 100 }; }
        internal DraftRecoveryStore(string directory)
        {
            root = Path.GetFullPath(directory);
            Directory.CreateDirectory(root);
            session = Path.Combine(root, Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(session);
            lease = new FileStream(Path.Combine(session, "session.lock"), FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);
        }
        internal static string HashText(string text)
        { using (var hash = SHA256.Create()) return BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(text ?? ""))).Replace("-", ""); }
        internal static string SourceHash(string path)
        {
            try { if (string.IsNullOrEmpty(path) || !File.Exists(path)) return null; using (var h = SHA256.Create()) using (var f = File.OpenRead(path)) return BitConverter.ToString(h.ComputeHash(f)).Replace("-", ""); }
            catch (IOException) { return null; } catch (UnauthorizedAccessException) { return null; }
        }
        internal void Save(string id, DraftSnapshot snapshot)
        {
            Guid parsed; if (!Guid.TryParseExact(id, "N", out parsed)) throw new ArgumentException("Invalid draft ID");
            snapshot.SavedUtc = DateTime.UtcNow.ToString("o");
            string target = Path.Combine(session, id + ".json"), pending = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                var bytes = Encoding.UTF8.GetBytes(Serializer().Serialize(snapshot));
                if (bytes.Length > 32 * 1024 * 1024) throw new InvalidDataException("草稿超过32MB，请手动保存。");
                using (var stream = new FileStream(pending, FileMode.CreateNew, FileAccess.Write, FileShare.None)) { stream.Write(bytes, 0, bytes.Length); stream.Flush(true); }
                if (File.Exists(target)) File.Replace(pending, target, null); else File.Move(pending, target);
            }
            finally { if (File.Exists(pending)) File.Delete(pending); }
        }
        internal void Clear(string id)
        {
            Guid parsed; if (!Guid.TryParseExact(id, "N", out parsed)) return;
            var file = Path.Combine(session, id + ".json"); if (File.Exists(file)) File.Delete(file);
        }
        private FileStream OpenAbandoned(string directory)
        {
            if (string.Equals(directory, session, StringComparison.OrdinalIgnoreCase)) return null;
            if (!string.Equals(Path.GetDirectoryName(directory), root, StringComparison.OrdinalIgnoreCase) || (File.GetAttributes(directory) & FileAttributes.ReparsePoint) != 0) return null;
            try { return new FileStream(Path.Combine(directory, "session.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
            catch (IOException) { return null; } catch (UnauthorizedAccessException) { return null; }
        }
        internal List<DraftSnapshot> Discover()
        {
            var result = new List<DraftSnapshot>();
            foreach (var directory in Directory.GetDirectories(root))
            {
                using (var guard = OpenAbandoned(directory))
                {
                    if (guard == null) continue;
                    foreach (var file in Directory.GetFiles(directory, "*.json"))
                    {
                        try
                        {
                            if ((File.GetAttributes(file) & FileAttributes.ReparsePoint) != 0 || new FileInfo(file).Length > 32 * 1024 * 1024) throw new InvalidDataException();
                            var item = Serializer().Deserialize<DraftSnapshot>(File.ReadAllText(file, Encoding.UTF8));
                            if (item == null || item.Version != 1 || (item.Kind != "generic" && item.Kind != "legacy") || item.Inputs == null || item.SampleFields == null || item.ReadTemplate() == null) throw new InvalidDataException();
                            item.FilePath = file; result.Add(item);
                        }
                        catch (Exception ex) when (ex is IOException || ex is ArgumentException || ex is InvalidOperationException || ex is InvalidDataException || ex is XmlException)
                        { try { File.Move(file, file + ".quarantine-" + Guid.NewGuid().ToString("N")); } catch (IOException) { } }
                    }
                }
            }
            return result.OrderByDescending(i => i.SavedUtc).ToList();
        }
        internal bool DeleteAbandoned(DraftSnapshot snapshot)
        {
            if (snapshot == null || string.IsNullOrEmpty(snapshot.FilePath)) return false;
            var file = Path.GetFullPath(snapshot.FilePath);
            using (var guard = OpenAbandoned(Path.GetDirectoryName(file)))
            { if (guard == null) return false; if (File.Exists(file)) File.Delete(file); return true; }
        }
        public void Dispose() { lease.Dispose(); }
    }
}
