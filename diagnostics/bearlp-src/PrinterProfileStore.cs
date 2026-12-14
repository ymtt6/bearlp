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
    public sealed class PrinterCalibrationProfile
    {
        public string Id { get; set; }
        public string QueueName { get; set; }
        public string DeviceFingerprint { get; set; }
        public double OutputWidthMm { get; set; }
        public double OutputHeightMm { get; set; }
        public double DriverPaperWidthMm { get; set; }
        public double DriverPaperHeightMm { get; set; }
        public bool DriverLandscape { get; set; }
        public int DpiX { get; set; }
        public int DpiY { get; set; }
        public double OffsetXMm { get; set; }
        public double OffsetYMm { get; set; }
        public bool Enabled { get; set; }
        public string Note { get; set; }
        public string UpdatedUtc { get; set; }
        public PrinterCalibrationProfile Clone() { return (PrinterCalibrationProfile)MemberwiseClone(); }
        public void Validate()
        {
            if (string.IsNullOrWhiteSpace(QueueName) || QueueName.Length > 512 || QueueName.Any(char.IsControl)) throw new InvalidDataException("打印队列名称无效。");
            if (!Hash(DeviceFingerprint)) throw new InvalidDataException("请先读取当前打印机身份，再保存校准。");
            if (!Finite(OutputWidthMm, 1, 5000) || !Finite(OutputHeightMm, 1, 5000)) throw new InvalidDataException("校准纸型尺寸无效。");
            if (DpiX < 36 || DpiX > 2400 || DpiY < 36 || DpiY > 2400) throw new InvalidDataException("请先确认实际打印 DPI（36～2400）。");
            if (!Finite(DriverPaperWidthMm, 0, 5000) || !Finite(DriverPaperHeightMm, 0, 5000) ||
                (Enabled && (DriverPaperWidthMm <= 0 || DriverPaperHeightMm <= 0))) throw new InvalidDataException("启用校准前请先确认实际驱动纸型。");
            if (!Finite(OffsetXMm, -10, 10) || !Finite(OffsetYMm, -10, 10)) throw new InvalidDataException("校准偏移须在 -10～10 mm 范围内。");
            if ((Note ?? "").Length > 512) throw new InvalidDataException("校准备注最多512字符。");
            if (!string.Equals(Id, PrinterProfileStore.ProfileKey(QueueName, OutputWidthMm, OutputHeightMm, DpiX, DpiY), StringComparison.Ordinal)) throw new InvalidDataException("校准档案标识与打印队列、纸型或DPI不一致。");
            DateTime parsed;
            if (!string.IsNullOrEmpty(UpdatedUtc) && !DateTime.TryParse(UpdatedUtc, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out parsed)) throw new InvalidDataException("校准更新时间无效。");
        }
        internal static bool Hash(string value) { return value != null && value.Length == 64 && value.All(Uri.IsHexDigit); }
        internal static bool Finite(double value, double low, double high) { return !double.IsNaN(value) && !double.IsInfinity(value) && value >= low && value <= high; }
    }
    public sealed class PrinterProfileSnapshot
    {
        public List<PrinterCalibrationProfile> Profiles { get; internal set; } = new List<PrinterCalibrationProfile>();
        public string Revision { get; internal set; }
    }
    public sealed class PrinterProfileStore
    {
        private sealed class Document { public int FormatVersion { get; set; } = 1; public List<PrinterCalibrationProfile> Profiles { get; set; } = new List<PrinterCalibrationProfile>(); }
        public static string DirectoryOverride { get; set; }
        private const int MaximumBytes = 1024 * 1024;
        public string DirectoryPath { get; private set; }
        public string FilePath { get { return Path.Combine(DirectoryPath, "printer-profiles.json"); } }
        public PrinterProfileStore(string directory = null)
        { DirectoryPath = Path.GetFullPath(directory ?? DirectoryOverride ?? BrandCompatibility.UserDataRoot); }
        public static string ProfileKey(string queue, double width, double height, int dpiX, int dpiY)
        {
            string key = (queue ?? "").Trim().ToUpperInvariant() + "\n" + width.ToString("0.000", CultureInfo.InvariantCulture) + "\n" + height.ToString("0.000", CultureInfo.InvariantCulture) + "\n" + dpiX + "\n" + dpiY;
            return Digest(Encoding.UTF8.GetBytes(key));
        }
        public PrinterProfileSnapshot Load()
        {
            if (!File.Exists(FilePath)) return new PrinterProfileSnapshot { Revision = "missing" };
            RejectLink(FilePath);
            byte[] bytes;
            using (var stream = new FileStream(FilePath, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete)) {
                if (stream.Length > MaximumBytes) throw new InvalidDataException("校准档案超过读取上限，请备份并复核。");
                bytes = new byte[(int)stream.Length]; int at = 0;
                while (at < bytes.Length) { int n = stream.Read(bytes, at, bytes.Length - at); if (n == 0) throw new EndOfStreamException(); at += n; }
            }
            Document doc;
            try { doc = new JavaScriptSerializer { MaxJsonLength = MaximumBytes, RecursionLimit = 16 }.Deserialize<Document>(new UTF8Encoding(false, true).GetString(bytes)); }
            catch (Exception error) when (error is ArgumentException || error is InvalidOperationException || error is DecoderFallbackException) { throw new InvalidDataException("校准档案损坏，请备份原件后复核，未应用任何校准。", error); }
            if (doc == null || doc.FormatVersion != 1 || doc.Profiles == null || doc.Profiles.Count > 256) throw new InvalidDataException("校准档案版本或数量不受支持。");
            foreach (var item in doc.Profiles) { if (item == null) throw new InvalidDataException("校准档案包含空记录。"); item.Validate(); }
            if (doc.Profiles.Select(p => p.Id).Distinct(StringComparer.Ordinal).Count() != doc.Profiles.Count) throw new InvalidDataException("校准档案存在重复设备/纸型/DPI记录。");
            return new PrinterProfileSnapshot { Profiles = doc.Profiles.Select(p => p.Clone()).ToList(), Revision = Digest(bytes) };
        }
        public PrinterProfileSnapshot Save(PrinterCalibrationProfile profile, string expectedRevision)
        {
            if (profile == null) throw new ArgumentNullException(nameof(profile));
            var item = profile.Clone(); item.Validate(); item.UpdatedUtc = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture);
            return Change(expectedRevision, list => { int at = list.FindIndex(p => p.Id == item.Id); if (at >= 0) list[at] = item; else list.Add(item); });
        }
        public PrinterProfileSnapshot Delete(string id, string expectedRevision)
        {
            if (!PrinterCalibrationProfile.Hash(id)) throw new ArgumentException("无效档案标识。");
            return Change(expectedRevision, list => list.RemoveAll(p => p.Id == id));
        }
        private PrinterProfileSnapshot Change(string expectedRevision, Action<List<PrinterCalibrationProfile>> edit)
        {
            Directory.CreateDirectory(DirectoryPath); RejectLink(DirectoryPath);
            string lockPath = Path.Combine(DirectoryPath, "printer-profiles.lock"); if (File.Exists(lockPath)) RejectLink(lockPath);
            using (var gate = new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None)) {
                var snapshot = Load();
                if (!string.Equals(snapshot.Revision, expectedRevision, StringComparison.Ordinal)) throw new InvalidOperationException("校准档案已被另一窗口或进程更新，请重新加载后保存。");
                edit(snapshot.Profiles); if (snapshot.Profiles.Count > 256) throw new InvalidDataException("校准档案最多保存256项。");
                var bytes = new UTF8Encoding(false).GetBytes(new JavaScriptSerializer { MaxJsonLength = MaximumBytes }.Serialize(new Document { Profiles = snapshot.Profiles }));
                if (bytes.Length > MaximumBytes) throw new InvalidDataException("校准档案超过保存上限。");
                string temporary = Path.Combine(DirectoryPath, ".printer-profiles-" + Guid.NewGuid().ToString("N") + ".tmp");
                try {
                    using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None)) { stream.Write(bytes, 0, bytes.Length); stream.Flush(true); }
                    if (File.Exists(FilePath)) { RejectLink(FilePath); File.Replace(temporary, FilePath, null); } else File.Move(temporary, FilePath);
                } finally { if (File.Exists(temporary)) File.Delete(temporary); }
                return Load();
            }
        }
        public static PrinterCalibrationProfile Find(PrinterProfileSnapshot snapshot, string queue, double width, double height, int dpiX, int dpiY, string fingerprint,
            double driverPaperWidthMm = 0, double driverPaperHeightMm = 0, bool? driverLandscape = null)
        {
            if (snapshot == null) throw new ArgumentNullException(nameof(snapshot));
            var candidates = snapshot.Profiles.Where(p => p.Enabled && string.Equals(p.QueueName.Trim(), (queue ?? "").Trim(), StringComparison.OrdinalIgnoreCase) &&
                Math.Abs(p.OutputWidthMm - width) < 0.001 && Math.Abs(p.OutputHeightMm - height) < 0.001).ToList();
            if (candidates.Count == 0) return null;
            var match = candidates.FirstOrDefault(p => p.DpiX == dpiX && p.DpiY == dpiY);
            if (match == null || !string.Equals(match.DeviceFingerprint, fingerprint, StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("打印机身份或DPI已变化，原校准没有套用。请打开打印机中心复核后重新保存。");
            if (!PrinterCalibrationProfile.Finite(driverPaperWidthMm, 0.001, 5000) || !PrinterCalibrationProfile.Finite(driverPaperHeightMm, 0.001, 5000) ||
                Math.Abs(match.DriverPaperWidthMm - driverPaperWidthMm) >= 0.3 || Math.Abs(match.DriverPaperHeightMm - driverPaperHeightMm) >= 0.3)
                throw new InvalidOperationException("实际驱动纸型未确认或已变化，原校准没有套用。请打开打印机中心复核后重新保存。");
            if (!driverLandscape.HasValue || match.DriverLandscape != driverLandscape.Value)
                throw new InvalidOperationException("实际驱动纸张方向未确认或已变化，原校准没有套用。请打开打印机中心复核后重新保存。");
            return match.Clone();
        }
        private static void RejectLink(string path) { if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) throw new IOException("校准档案不接受链接路径。"); }
        private static string Digest(byte[] bytes) { using (var sha = SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", ""); }
    }
}
