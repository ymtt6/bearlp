using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;

namespace bearlp
{
    internal sealed class PrintHistoryRecord
    {
        public string Id { get; set; }
        public string CreatedUtc { get; set; }
        public string UpdatedUtc { get; set; }
        public string Source { get; set; }
        public string JobId { get; set; }
        public string TemplateName { get; set; }
        public string TemplateSha256 { get; set; }
        public string DataSha256 { get; set; }
        public int LabelCount { get; set; }
        public int DriverCopies { get; set; }
        public int FieldCount { get; set; }
        public string Queue { get; set; }
        public string State { get; set; }
        public string Endpoint { get; set; }
        public string Station { get; set; }
        public string ResultCode { get; set; }
        public string CalibrationProfileId { get; set; }
        public string CalibrationSha256 { get; set; }
        public double CalibrationOffsetXMm { get; set; }
        public double CalibrationOffsetYMm { get; set; }
        public int CalibrationDpiX { get; set; }
        public int CalibrationDpiY { get; set; }
    }

    internal sealed class PrintHistoryStore
    {
        internal static string DirectoryOverride;
        internal static string LastWarning { get; private set; }
        internal readonly string DirectoryPath;
        internal PrintHistoryStore(string directory = null)
        {
            DirectoryPath = directory ?? DirectoryOverride ?? Path.Combine(BrandCompatibility.UserDataRoot, "print-history");
        }
        internal static string Digest(byte[] bytes)
        {
            using (var sha = SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "");
        }
        internal static string Digest(string text) => Digest(Encoding.UTF8.GetBytes(text ?? ""));
        internal static string UtcNow() => DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture);
        internal static void Warn()
        {
            LastWarning = "打印历史未能完整读写；打印结果请以本次回执和现场核对为准。";
            try { Console.Error.WriteLine(LastWarning); } catch { }
        }
        internal bool Save(PrintHistoryRecord record, bool onlyNew = false)
        {
            try {
                if (record == null || !ValidId(record.Id)) throw new InvalidDataException();
                record.UpdatedUtc = UtcNow();
                string json = new JavaScriptSerializer().Serialize(record);
                if (json.Length > 32768) throw new InvalidDataException();
                Directory.CreateDirectory(DirectoryPath);
                string destination = Path.Combine(DirectoryPath, record.Id + ".json");
                string temporary = Path.Combine(DirectoryPath, "." + Guid.NewGuid().ToString("N") + ".tmp");
                try {
                    using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None)) {
                        byte[] bytes = new UTF8Encoding(false).GetBytes(json);
                        stream.Write(bytes, 0, bytes.Length); stream.Flush(true);
                    }
                    if (onlyNew) {
                        try { File.Move(temporary, destination); }
                        catch (IOException) { if (!File.Exists(destination)) throw; }
                    } else {
                        if (File.Exists(destination)) File.Replace(temporary, destination, null);
                        else {
                            try { File.Move(temporary, destination); }
                            catch (IOException) { if (!File.Exists(destination)) throw; File.Replace(temporary, destination, null); }
                        }
                    }
                } finally { if (File.Exists(temporary)) File.Delete(temporary); }
                return true;
            } catch { Warn(); return false; }
        }
        private static bool ValidId(string value) => value != null && value.Length == 64 && value.All(Uri.IsHexDigit);
        internal List<PrintHistoryRecord> ReadAll()
        {
            var result = new List<PrintHistoryRecord>();
            try {
                if (!Directory.Exists(DirectoryPath)) return result;
                foreach (string file in Directory.EnumerateFiles(DirectoryPath, "*.json")) {
                    try {
                        if (new FileInfo(file).Length > 65536) throw new InvalidDataException();
                        var item = new JavaScriptSerializer().Deserialize<PrintHistoryRecord>(File.ReadAllText(file, Encoding.UTF8));
                        if (item == null || !ValidId(item.Id) || Path.GetFileNameWithoutExtension(file) != item.Id) throw new InvalidDataException();
                        result.Add(item);
                    } catch { Warn(); }
                }
            } catch { Warn(); }
            return result.OrderByDescending(r => r.CreatedUtc, StringComparer.Ordinal).ToList();
        }
        internal void ImportLegacy(string path = null)
        {
            path = path ?? Path.Combine(Path.GetDirectoryName(DirectoryPath), "remote-jobs.json");
            try {
                if (!File.Exists(path)) return;
                if (new FileInfo(path).Length > 1024 * 1024) throw new InvalidDataException();
                var entries = new JavaScriptSerializer().Deserialize<List<RemotePrintDialog.RemoteJobRecord>>(File.ReadAllText(path, Encoding.UTF8));
                if (entries == null) return;
                foreach (var old in entries.Take(30)) {
                    string endpoint = PrintHistoryIntegration.SafeEndpoint(old?.Endpoint);
                    if (endpoint == null || string.IsNullOrWhiteSpace(old.JobId) || old.JobId.Length > 192 || old.JobId.Any(char.IsControl)) continue;
                    string id = RemoteId(endpoint, old.JobId);
                    if (File.Exists(Path.Combine(DirectoryPath, id + ".json"))) continue;
                    DateTime time;
                    string created = DateTime.TryParseExact(old.CreatedAt, "yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out time) ? time.ToUniversalTime().ToString("o") : UtcNow();
                    Save(new PrintHistoryRecord { Id=id, CreatedUtc=created, Source="remote", JobId=old.JobId,
                        TemplateName=old.TemplateCode, Queue=old.PrinterName, LabelCount=old.Copies, DriverCopies=1,
                        Endpoint=endpoint, Station=old.Station, State=old.State, ResultCode="legacy-import" }, true);
                }
            } catch { Warn(); }
        }
        internal static string RemoteId(string endpoint, string jobId) => Digest((endpoint ?? "").ToLowerInvariant() + "\n" + jobId);
    }
}
