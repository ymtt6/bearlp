using System;
using System.Collections.Generic;
using System.Drawing.Printing;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;

namespace bearlp
{
    internal sealed class DiagnosticPrinterPacket
    {
        public int FormatVersion { get; set; } = 1;
        public int QueueCount { get; set; }
        public bool Truncated { get; set; }
        public string Status { get; set; }
        public List<DiagnosticPrinterCapability> Queues { get; set; } = new List<DiagnosticPrinterCapability>();
    }

    internal sealed class DiagnosticPrinterCapability
    {
        public int Number { get; set; }
        public string NameFingerprint { get; set; }
        public bool IsDefault { get; set; }
        public bool Available { get; set; }
        public string Status { get; set; }
        public int DpiX { get; set; }
        public int DpiY { get; set; }
        public double PaperWidthMm { get; set; }
        public double PaperHeightMm { get; set; }
        public double PrintableWidthMm { get; set; }
        public double PrintableHeightMm { get; set; }
        public double HardMarginXMm { get; set; }
        public double HardMarginYMm { get; set; }
    }

    // This entry point is run only in an owned, time-limited child process. A faulty
    // native driver may block any of these read operations, but cannot block the UI.
    internal static class DiagnosticPrinterProbe
    {
        internal static string Fingerprint(string name)
        {
            using (var hash = SHA256.Create())
                return BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes((name ?? "").Trim().ToUpperInvariant()))).Replace("-", "");
        }

        internal static int Run()
        {
            var result = new DiagnosticPrinterPacket { Status = "ok" };
            try
            {
                string[] names = PrinterSettings.InstalledPrinters.Cast<string>().OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToArray();
                result.QueueCount = names.Length;
                result.Truncated = names.Length > 16;
                string defaultName = null;
                try { defaultName = new PrinterSettings().PrinterName; } catch { }
                foreach (string name in names.Take(16))
                {
                    var item = new DiagnosticPrinterCapability {
                        Number = result.Queues.Count + 1, NameFingerprint = Fingerprint(name),
                        IsDefault = string.Equals(name, defaultName, StringComparison.OrdinalIgnoreCase), Status = "unavailable"
                    };
                    result.Queues.Add(item);
                    try
                    {
                        var settings = new PrinterSettings { PrinterName = name };
                        item.Available = settings.IsValid;
                        if (!item.Available) continue;
                        PageSettings page = settings.DefaultPageSettings;
                        item.DpiX = Math.Max(0, page.PrinterResolution.X);
                        item.DpiY = Math.Max(0, page.PrinterResolution.Y);
                        item.PaperWidthMm = Math.Round(page.PaperSize.Width * 0.254, 3);
                        item.PaperHeightMm = Math.Round(page.PaperSize.Height * 0.254, 3);
                        item.PrintableWidthMm = Math.Round(page.PrintableArea.Width * 0.254, 3);
                        item.PrintableHeightMm = Math.Round(page.PrintableArea.Height * 0.254, 3);
                        item.HardMarginXMm = Math.Round(page.HardMarginX * 0.254, 3);
                        item.HardMarginYMm = Math.Round(page.HardMarginY * 0.254, 3);
                        item.Status = "ok";
                    }
                    catch { item.Status = "driver-error"; }
                }
            }
            catch { result.Status = "enumeration-error"; }
            byte[] bytes = new UTF8Encoding(false).GetBytes(new JavaScriptSerializer().Serialize(result));
            using (var output = Console.OpenStandardOutput()) { output.Write(bytes, 0, bytes.Length); output.Flush(); }
            return 0;
        }
    }
}
