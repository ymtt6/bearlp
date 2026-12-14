using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Printing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Xml;
using System.Xml.Serialization;

namespace bearlp
{
    public sealed class PrinterDeviceInfo
    {
        public string QueueName { get; set; }
        public string DriverName { get; set; }
        public string PortName { get; set; }
        public string DeviceFingerprint { get; set; }
        public bool IsDefault { get; set; }
        public bool Available { get; set; }
        public bool Landscape { get; set; }
        public bool DefaultLandscape { get; set; }
        public string Status { get; set; }
        public string PaperName { get; set; }
        public string DefaultPaperName { get; set; }
        public double DefaultPaperWidthMm { get; set; }
        public double DefaultPaperHeightMm { get; set; }
        public int DpiX { get; set; }
        public int DpiY { get; set; }
        public double PaperWidthMm { get; set; }
        public double PaperHeightMm { get; set; }
        public double PrintableWidthMm { get; set; }
        public double PrintableHeightMm { get; set; }
        public double HardMarginXMm { get; set; }
        public double HardMarginYMm { get; set; }
    }
    public sealed class PrinterCenterResult
    {
        public int FormatVersion { get; set; } = 1;
        public string Status { get; set; }
        public string Message { get; set; }
        public List<PrinterDeviceInfo> Queues { get; set; } = new List<PrinterDeviceInfo>();
        public PrinterDeviceInfo Device { get; set; }
        public DriverCheck Check { get; set; }
        public bool Truncated { get; set; }
    }
    public sealed class PrinterCenterService
    {
        private sealed class Request { public int FormatVersion { get; set; } = 1; public string Action { get; set; } public string QueueName { get; set; } public string TemplateXml { get; set; } }
        private const int MaximumRequest = 24 * 1024 * 1024, MaximumOutput = 1024 * 1024;
        private readonly string executable;
        private readonly int timeoutMilliseconds;
        public PrinterCenterService(string executable = null, int timeoutMilliseconds = 8000)
        { this.executable = Path.GetFullPath(executable ?? typeof(LabelSpec).Assembly.Location); this.timeoutMilliseconds = Math.Max(100, Math.Min(15000, timeoutMilliseconds)); }
        public Task<PrinterCenterResult> ListAsync(CancellationToken token) { return SendAsync(new Request { Action = "list" }, token); }
        public Task<PrinterCenterResult> InspectAsync(string queue, LabelSpec template, CancellationToken token)
        {
            if (!ValidQueue(queue)) throw new ArgumentException("请先选择有效的打印队列。");
            string xml = null;
            if (template != null) {
                var clone = template.Clone(); string error = clone.Validate(); if (error != null) throw new ArgumentException(error);
                using (var writer = new StringWriter(CultureInfo.InvariantCulture)) { new XmlSerializer(typeof(LabelSpec)).Serialize(writer, clone); xml = writer.ToString(); }
            }
            return SendAsync(new Request { Action = "inspect", QueueName = queue, TemplateXml = xml }, token);
        }
        private Task<PrinterCenterResult> SendAsync(Request request, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            string json = new JavaScriptSerializer { MaxJsonLength = MaximumRequest }.Serialize(request);
            if (Encoding.UTF8.GetByteCount(json) > MaximumRequest) throw new InvalidDataException("当前模板过大，无法完成独立驱动检查。");
            return Task.Run(() => RunChild(json, token), token);
        }
        private PrinterCenterResult RunChild(string json, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            var start = new ProcessStartInfo(executable, "--printer-center-probe") { UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = Path.GetDirectoryName(executable) };
            using (var child = new Process { StartInfo = start }) {
                child.Start();
                using (token.Register(() => Kill(child))) {
                    var writing = Task.Run(() => { try { byte[] input = new UTF8Encoding(false).GetBytes(json); child.StandardInput.BaseStream.Write(input, 0, input.Length); child.StandardInput.Close(); } catch (IOException) { } });
                    var output = Task.Run(() => ReadBounded(child.StandardOutput.BaseStream, MaximumOutput, child));
                    var errors = Task.Run(() => ReadBounded(child.StandardError.BaseStream, 8192, child));
                    bool ended = child.WaitForExit(timeoutMilliseconds);
                    bool terminated = ended;
                    if (!ended) { Kill(child); terminated = child.WaitForExit(1500); }
                    bool drained = false;
                    try { drained = Task.WaitAll(new Task[] { writing, output, errors }, 1500); } catch (AggregateException) { drained = true; }
                    if (!drained) { try { child.StandardInput.Close(); child.StandardOutput.Close(); child.StandardError.Close(); } catch { } }
                    token.ThrowIfCancellationRequested();
                    if (!ended) return Failure("timeout", terminated ? "驱动查询超过等待上限，已停止本次检查；请检查Windows打印队列后重试。" : "驱动查询超过等待上限，未能确认自有子进程结束；请检查本次诊断进程。");
                    if (!drained || output.IsFaulted || errors.IsFaulted || writing.IsFaulted || child.ExitCode != 0) return Failure("error", "未能完成独立驱动检查，请重试或检查打印后台服务。");
                    PrinterCenterResult result;
                    try { result = new JavaScriptSerializer { MaxJsonLength = MaximumOutput, RecursionLimit = 32 }.Deserialize<PrinterCenterResult>(new UTF8Encoding(false, true).GetString(output.Result)); }
                    catch { return Failure("error", "驱动检查返回内容无效，未应用任何校准。"); }
                    if (!ValidResult(result)) return Failure("error", "驱动检查返回内容不完整，未应用任何校准。");
                    return result;
                }
            }
        }
        private static PrinterCenterResult Failure(string state, string message) { return new PrinterCenterResult { Status = state, Message = message }; }
        private static byte[] ReadBounded(Stream input, int maximum, Process child)
        {
            using (var result = new MemoryStream()) {
                var buffer = new byte[4096]; int read;
                while ((read = input.Read(buffer, 0, buffer.Length)) > 0) { if (result.Length + read > maximum) { Kill(child); throw new InvalidDataException("驱动检查输出超限。"); } result.Write(buffer, 0, read); }
                return result.ToArray();
            }
        }
        private static void Kill(Process child) { try { if (!child.HasExited) child.Kill(); } catch { } }
        public static int RunWorker()
        {
            PrinterCenterResult result;
            try {
                byte[] bytes = ReadBounded(Console.OpenStandardInput(), MaximumRequest, null);
                var request = new JavaScriptSerializer { MaxJsonLength = MaximumRequest }.Deserialize<Request>(new UTF8Encoding(false, true).GetString(bytes));
                if (request == null || request.FormatVersion != 1 || (request.Action != "list" && request.Action != "inspect") || (request.Action == "inspect" && !ValidQueue(request.QueueName))) throw new InvalidDataException();
                if (request.Action == "list") result = List();
                else {
                    LabelSpec template = null;
                    if (request.TemplateXml != null) {
                        using (var input = new StringReader(request.TemplateXml))
                        using (var reader = XmlReader.Create(input, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = MaximumRequest })) template = (LabelSpec)new XmlSerializer(typeof(LabelSpec)).Deserialize(reader);
                        string invalid = template.Validate(); if (invalid != null) throw new InvalidDataException();
                    }
                    result = Inspect(request.QueueName, template);
                }
            } catch { result = Failure("error", "无法读取打印机能力。请检查队列、驱动和当前模板。"); }
            byte[] output = new UTF8Encoding(false).GetBytes(new JavaScriptSerializer { MaxJsonLength = MaximumOutput }.Serialize(result));
            if (output.Length > MaximumOutput) output = Encoding.UTF8.GetBytes("{\"FormatVersion\":1,\"Status\":\"error\",\"Message\":\"驱动检查输出超限。\",\"Queues\":[]}");
            using (var stream = Console.OpenStandardOutput()) { stream.Write(output, 0, output.Length); stream.Flush(); }
            return 0;
        }
        private static PrinterCenterResult List()
        {
            string[] names = PrinterSettings.InstalledPrinters.Cast<string>().OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase).ToArray();
            string selected = null; try { selected = new PrinterSettings().PrinterName; } catch { }
            var result = new PrinterCenterResult { Status = "ok", Truncated = names.Length > 64, Message = names.Length == 0 ? "未发现Windows打印队列，请先添加打印机。" : "已列出Windows打印队列；实体设备状态和出纸结果尚未确认。" };
            foreach (string name in names.Take(64)) {
                var device = Identity(name); device.IsDefault = string.Equals(name, selected, StringComparison.OrdinalIgnoreCase); result.Queues.Add(device);
            }
            return result;
        }
        private static PrinterCenterResult Inspect(string queue, LabelSpec template)
        {
            var device = Identity(queue); var result = new PrinterCenterResult { Status = "ok", Device = device, Message = "能力来自Windows驱动；缺纸、开盖及实物出纸尚未确认。" };
            try {
                var settings = new PrinterSettings { PrinterName = queue }; device.Available = settings.IsValid;
                if (!device.Available) { device.Status = "unavailable"; return result; }
                device.IsDefault = string.Equals(new PrinterSettings().PrinterName, queue, StringComparison.OrdinalIgnoreCase);
                var page = (PageSettings)settings.DefaultPageSettings.Clone();
                device.DefaultPaperName = page.PaperSize.PaperName; device.DefaultPaperWidthMm = Mm(page.PaperSize.Width); device.DefaultPaperHeightMm = Mm(page.PaperSize.Height); device.DefaultLandscape = page.Landscape;
                page.Margins = new Margins(0, 0, 0, 0);
                if (template != null) PrinterProbe.SelectPaper(settings, template, page);
                device.Landscape = page.Landscape;
                device.PaperName = page.PaperSize.PaperName; device.PaperWidthMm = Mm(page.PaperSize.Width); device.PaperHeightMm = Mm(page.PaperSize.Height);
                device.PrintableWidthMm = Mm(page.PrintableArea.Width); device.PrintableHeightMm = Mm(page.PrintableArea.Height);
                device.HardMarginXMm = Mm(page.HardMarginX); device.HardMarginYMm = Mm(page.HardMarginY);
                using (Graphics graphics = settings.CreateMeasurementGraphics(page)) { device.DpiX = (int)Math.Round(graphics.DpiX); device.DpiY = (int)Math.Round(graphics.DpiY); }
                device.Status = "capabilities-read";
                if (template != null) {
                    result.Check = PrinterProbe.Inspect(template, queue, 1);
                    if (!ValidCheck(result.Check)) { result.Check = null; device.Status = "driver-error"; result.Message = "驱动未提供完整数值，模板预检未确认；请在厂家首选项核对纸型和DPI。"; }
                }
            } catch { device.Status = "driver-error"; result.Message = "驱动仅提供部分能力，请在厂家首选项核对纸型和DPI。"; }
            return result;
        }
        private static double Mm(double hundredth) { double result = hundredth * 0.254; return double.IsNaN(result) || double.IsInfinity(result) || result < 0 || result > 100000 ? 0 : Math.Round(result, 3); }
        public static string GetDeviceFingerprint(string queue)
        {
            if (!ValidQueue(queue)) throw new ArgumentException("无效打印队列。");
            var device = Identity(queue);
            if (string.IsNullOrEmpty(device.DeviceFingerprint)) throw new InvalidOperationException("无法确认打印机身份，未应用校准；请在打印机中心重新检查。");
            return device.DeviceFingerprint;
        }
        private static PrinterDeviceInfo Identity(string queue)
        {
            var device = new PrinterDeviceInfo { QueueName = queue, Status = "listed" };
            IntPtr printer;
            if (!OpenPrinter(queue, out printer, IntPtr.Zero)) { device.Status = "identity-unconfirmed"; return device; }
            try {
                uint needed; GetPrinter(printer, 2, IntPtr.Zero, 0, out needed);
                if (needed == 0 || needed > 1024 * 1024) return device;
                IntPtr buffer = Marshal.AllocHGlobal((int)needed);
                try {
                    if (!GetPrinter(printer, 2, buffer, needed, out needed)) return device;
                    var native = (PrinterInfo2)Marshal.PtrToStructure(buffer, typeof(PrinterInfo2));
                    device.DriverName = String(native.DriverName); device.PortName = String(native.PortName);
                    if (!string.IsNullOrWhiteSpace(device.DriverName) && !string.IsNullOrWhiteSpace(device.PortName)) {
                        using (var sha = SHA256.Create()) device.DeviceFingerprint = BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(queue.Trim().ToUpperInvariant() + "\n" + device.DriverName + "\n" + device.PortName))).Replace("-", "");
                    }
                } finally { Marshal.FreeHGlobal(buffer); }
            } finally { ClosePrinter(printer); }
            return device;
        }
        private static string String(IntPtr pointer) { if (pointer == IntPtr.Zero) return ""; string value = Marshal.PtrToStringUni(pointer); return value.Length <= 2048 ? value : ""; }
        private static bool ValidQueue(string value) { return !string.IsNullOrWhiteSpace(value) && value.Length <= 512 && !value.Any(char.IsControl); }
        private static bool ValidDevice(PrinterDeviceInfo item)
        { return item != null && ValidQueue(item.QueueName) && (item.DriverName ?? "").Length <= 2048 && (item.PortName ?? "").Length <= 2048 && (item.PaperName ?? "").Length <= 2048 && (item.DeviceFingerprint == null || PrinterCalibrationProfile.Hash(item.DeviceFingerprint)) && item.DpiX >= 0 && item.DpiX <= 100000 && item.DpiY >= 0 && item.DpiY <= 100000 && new[] { item.PaperWidthMm, item.PaperHeightMm, item.PrintableWidthMm, item.PrintableHeightMm, item.HardMarginXMm, item.HardMarginYMm }.All(n => PrinterCalibrationProfile.Finite(n, 0, 100000)); }
        private static bool ValidResult(PrinterCenterResult result)
        { return result != null && result.FormatVersion == 1 && (result.Status == "ok" || result.Status == "error") && (result.Message ?? "").Length <= 8192 && result.Queues != null && result.Queues.Count <= 64 && result.Queues.All(ValidDevice) && (result.Device == null || ValidDevice(result.Device)) && (result.Check == null || ValidCheck(result.Check)); }
        private static bool ValidCheck(DriverCheck check)
        {
            if (check == null || !ValidQueue(check.Queue) || check.DpiX < 0 || check.DpiX > 100000 || check.DpiY < 0 || check.DpiY > 100000 ||
                !new[] { check.ExpectedWidthMm, check.ExpectedHeightMm, check.PaperWidthMm, check.PaperHeightMm, check.PrintableWidthMm, check.PrintableHeightMm, check.HardMarginXMm, check.HardMarginYMm }.All(n => PrinterCalibrationProfile.Finite(n, 0, 100000)) ||
                !PrinterCalibrationProfile.Finite(check.Scale, 0, 1) || check.Blocking.Count + check.Warnings.Count + check.Unconfirmed.Count > 512) return false;
            var fit = check.Fit;
            return fit == null || new[] { fit.PageWidthMm, fit.PageHeightMm, fit.PaperWidthMm, fit.PaperHeightMm, fit.PrintableWidthMm, fit.PrintableHeightMm, fit.HardMarginXMm, fit.HardMarginYMm }.All(n => PrinterCalibrationProfile.Finite(n, 0, 100000));
        }
        [StructLayout(LayoutKind.Sequential)] private struct PrinterInfo2
        {
            public IntPtr ServerName, PrinterName, ShareName, PortName, DriverName, Comment, Location, DevMode, SepFile, PrintProcessor, Datatype, Parameters, SecurityDescriptor;
            public uint Attributes, Priority, DefaultPriority, StartTime, UntilTime, Status, Jobs, AveragePpm;
        }
        [DllImport("winspool.drv", EntryPoint = "OpenPrinterW", CharSet = CharSet.Unicode, SetLastError = true)] private static extern bool OpenPrinter(string name, out IntPtr printer, IntPtr defaults);
        [DllImport("winspool.drv", EntryPoint = "GetPrinterW", SetLastError = true)] private static extern bool GetPrinter(IntPtr printer, uint level, IntPtr buffer, uint size, out uint needed);
        [DllImport("winspool.drv", SetLastError = true)] private static extern bool ClosePrinter(IntPtr printer);
    }
}
