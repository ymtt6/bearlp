using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing.Printing;
using System.Xml;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

[assembly: System.Reflection.AssemblyCompany("yinming")]
[assembly: System.Reflection.AssemblyProduct("bearlp")]
[assembly: System.Reflection.AssemblyTitle("bearlp StationAgent")]
[assembly: System.Reflection.AssemblyCopyright("Copyright © 2026 yinming. bearlp.")]
[assembly: System.Reflection.AssemblyFileVersion("2026.12.3.2")]
[assembly: System.Reflection.AssemblyInformationalVersion("2026.12.3.2")]

// .NET Framework on the Windows workstation. The original bearlp owns every printed pixel.
internal sealed class StationAgent
{
    const int MaxBody = 1024 * 1024;
    // Status and job queries must answer while a slow print is still in flight.
    const int MaxConcurrentRequests = 8;
    const int SubmitWaitMs = 90000;
    const int BodyTimeoutMs = 20000;
    const int SpoolerLookupMs = 2500;
    const string ArchiveEngineHash = "B5854F00A8B44FA831B15FF430A87EBE4DE8ABFF5EDD8FFF4418697FD35CA111";
    const string StationEngineHash = "7EC40EDA6038BB8D5A8B451FEC987FC7D5BFBB906FB6C4C5C0E02339E9134B1A";
    const string CatalogEngineHash = "CC9C74FC71252981C8B4F01CE42A4EB7ACD946B4E1545C7F3702CE29C1F86519";
    static readonly SemaphoreSlim RequestSlots = new SemaphoreSlim(MaxConcurrentRequests, MaxConcurrentRequests);
    static readonly SemaphoreSlim SubmitGate = new SemaphoreSlim(1, 1);
    static readonly string Root = AppDomain.CurrentDomain.BaseDirectory;
    static readonly string CatalogEngine = Path.Combine(Root, "Runtime", "bearlp.exe");
    static readonly string CatalogDirectory = Path.Combine(Root, "Runtime", "template");
    static readonly string Jobs = Path.Combine(Root, "jobs");
    static readonly JavaScriptSerializer Json = new JavaScriptSerializer { MaxJsonLength = MaxBody };
    static readonly JavaScriptSerializer ResponseJson = new JavaScriptSerializer { MaxJsonLength = 8 * MaxBody };
    static readonly Encoding Utf8 = new UTF8Encoding(false, true);
    // Child console output keeps the console code page; decode leniently so a stray byte cannot
    // fault the redirected stream. Error text is written as UTF-8 by the engine when redirected.
    static readonly Encoding ChildOutputEncoding = new UTF8Encoding(false, false);

    public sealed class Config
    {
        public string listenUrl { get; set; }
        public string apiKey { get; set; }
        public string enginePath { get; set; }
        public string templatePath { get; set; }
        public string printerName { get; set; }
        public string station { get; set; }
        public string templateCode { get; set; }
        // Missing in pre-wizard installations: retain their existing v1 behavior.
        public bool? legacyEnabled { get; set; }
    }
    public sealed class Receipt
    {
        // Pre-P0 fields: existing receipts must keep working after an upgrade.
        public string fingerprint { get; set; }
        public string jobId { get; set; }
        public string date { get; set; }
        public string state { get; set; }
        public string printerName { get; set; }
        // P0 traceability. Read-only query reports these; nothing is rewritten by a query.
        public string station { get; set; }
        public string createdAt { get; set; }
        public string updatedAt { get; set; }
        public string submittedAt { get; set; }
        public string templateCode { get; set; }
        public string templateSha256 { get; set; }
        // 预览时看到、提交时要求核对的哈希。旧回执没有这个字段，读取时保持为 null。
        public string expectedTemplateSha256 { get; set; }
        public int copies { get; set; }
        public string printerKey { get; set; }
        public string windowsQueue { get; set; }
        public string documentName { get; set; }
        public int windowsJobId { get; set; }
        public string queueState { get; set; }
        public bool queueAccepted { get; set; }
        // Queue acceptance is not paper. Only an explicit device-side report may confirm delivery.
        public string deviceDelivery { get; set; }
        public string deviceNote { get; set; }
        public string lastError { get; set; }
        public string originalJobId { get; set; }
        public string reprintReason { get; set; }
    }
    sealed class Job
    {
        public string Id, Code, Part, Order, Date, Fingerprint;
        public string TemplateCode, PrinterKey, Queue, Engine, Template;
        public string DocumentName, TemplateSha, OriginalJobId, ReprintReason;
        // 客户端可选的期望模板哈希：只有 v2 请求会带，缺失时保留原有行为。
        public string ExpectedTemplateSha;
        public Dictionary<string, object> Fields;
        public int Copies = 1;
        public bool Generic, AfterSales, FactoryCompatibilityRoute;
        public bool Routed { get { return TemplateCode != null; } }
    }
    sealed class DriverCopiesUnavailableException : Exception { }
    /// <summary>The engine refused the job in its driver precheck (paper, orientation, clipping, barcode DPI)
    /// before anything reached the Windows queue. Nothing was printed, so the receipt stays retryable.</summary>
    sealed class PrecheckRejectedException : Exception
    {
        public PrecheckRejectedException(string message) : base(message) { }
    }

    sealed class Fault : Exception
    {
        public readonly int Http;
        public Fault(int http, string message) : base(message) { Http = http; }
    }
    static Config config;
    static bool LegacyEnabled { get { return config != null && config.legacyEnabled != false; } }
    static string Hash(byte[] bytes)
    {
        using (var sha = SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "");
    }
    static string Today() { return DateTime.UtcNow.AddHours(8).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture); }
    static string Now()
    {
        return DateTime.UtcNow.AddHours(8).ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture) + "+08:00";
    }
    static string ReceiptPath(string jobId)
    {
        return Path.Combine(Jobs, Hash(Utf8.GetBytes(jobId)), "receipt.json");
    }
    static Receipt ReadReceipt(string jobId)
    {
        if (String.IsNullOrWhiteSpace(jobId) || jobId.Length > 192 || jobId.Any(Char.IsControl) || jobId != jobId.Trim())
            throw new Fault(400, "Invalid jobId.");
        string path = ReceiptPath(jobId);
        if (!File.Exists(path)) throw new Fault(404, "No local receipt for this jobId.");
        try { return Json.Deserialize<Receipt>(File.ReadAllText(path, Utf8)); }
        catch (Exception e)
        {
            Console.Error.WriteLine("Receipt " + jobId + ": " + e.Message);
            throw new Fault(500, "The local receipt is unreadable.");
        }
    }

    // ------------------------------------------------------------------
    // Windows print queue: read-only job association. A queue job proves the
    // document reached Windows; it never proves paper came out of the device.
    // ------------------------------------------------------------------
    [StructLayout(LayoutKind.Sequential)]
    struct SYSTEMTIME
    {
        public short Year, Month, DayOfWeek, Day, Hour, Minute, Second, Milliseconds;
    }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct JOB_INFO_1
    {
        public int JobId;
        [MarshalAs(UnmanagedType.LPWStr)] public string pPrinterName;
        [MarshalAs(UnmanagedType.LPWStr)] public string pMachineName;
        [MarshalAs(UnmanagedType.LPWStr)] public string pUserName;
        [MarshalAs(UnmanagedType.LPWStr)] public string pDocument;
        [MarshalAs(UnmanagedType.LPWStr)] public string pDatatype;
        [MarshalAs(UnmanagedType.LPWStr)] public string pStatus;
        public int Status;
        public int Priority;
        public int Position;
        public int TotalPages;
        public int PagesPrinted;
        public SYSTEMTIME Submitted;
    }
    const int JobStatusPaused = 0x1, JobStatusError = 0x2, JobStatusPrinting = 0x10, JobStatusOffline = 0x20,
        JobStatusPaperOut = 0x40, JobStatusPrinted = 0x80, JobStatusBlocked = 0x200, JobStatusUserIntervention = 0x400;

    [DllImport("winspool.drv", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern bool OpenPrinter(string printerName, out IntPtr handle, IntPtr defaults);
    [DllImport("winspool.drv", SetLastError = true)]
    static extern bool ClosePrinter(IntPtr handle);
    [DllImport("winspool.drv", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern bool EnumJobs(IntPtr handle, int firstJob, int jobCount, int level, IntPtr buffer,
        int bufferSize, out int bytesNeeded, out int jobsReturned);

    sealed class QueueJob
    {
        public int JobId;
        public string Document = "";
        public int Status;
        public int TotalPages;
        public int PagesPrinted;
        public string State = "unknown";
        public string Text = "";
    }
    static List<QueueJob> QueueJobs(string queue)
    {
        var list = new List<QueueJob>();
        IntPtr handle;
        if (!OpenPrinter(queue, out handle, IntPtr.Zero))
            throw new InvalidOperationException("Cannot open the Windows queue: " +
                new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error()).Message);
        try
        {
            int needed, returned;
            EnumJobs(handle, 0, 99, 1, IntPtr.Zero, 0, out needed, out returned);
            if (needed <= 0) return list;
            IntPtr buffer = Marshal.AllocHGlobal(needed);
            try
            {
                if (!EnumJobs(handle, 0, 99, 1, buffer, needed, out needed, out returned) || returned <= 0) return list;
                int size = Marshal.SizeOf(typeof(JOB_INFO_1));
                for (int i = 0; i < returned; i++)
                {
                    var info = (JOB_INFO_1)Marshal.PtrToStructure(
                        new IntPtr(buffer.ToInt64() + (long)i * size), typeof(JOB_INFO_1));
                    var job = new QueueJob
                    {
                        JobId = info.JobId,
                        Document = info.pDocument == null ? "" : info.pDocument,
                        Status = info.Status,
                        TotalPages = info.TotalPages,
                        PagesPrinted = info.PagesPrinted
                    };
                    job.State = QueueState(info.Status);
                    job.Text = QueueStateText(job.State);
                    list.Add(job);
                }
            }
            finally { Marshal.FreeHGlobal(buffer); }
        }
        finally { ClosePrinter(handle); }
        return list;
    }
    static string QueueState(int status)
    {
        if ((status & JobStatusPrinted) != 0) return "completed";
        if ((status & JobStatusPrinting) != 0) return "printing";
        if ((status & (JobStatusPaused | JobStatusError | JobStatusOffline | JobStatusPaperOut |
                       JobStatusBlocked | JobStatusUserIntervention)) != 0) return "error";
        return "queued";
    }
    static string QueueStateText(string state)
    {
        switch (state)
        {
            case "completed": return "队列报告完成";
            case "printing": return "队列正在出纸";
            case "error": return "队列报错、暂停或缺纸";
            case "not-listed": return "队列已不再列出该文档（未确认完成）";
            case "unavailable": return "队列状态不可用";
            case "queued": return "队列中";
            default: return "未确认";
        }
    }
    static QueueJob FindQueueJob(string queue, string documentName, int jobId)
    {
        foreach (var item in QueueJobs(queue))
        {
            if (!String.IsNullOrEmpty(documentName) && String.Equals(item.Document, documentName, StringComparison.Ordinal))
                return item;
            if (jobId > 0 && item.JobId == jobId) return item;
        }
        return null;
    }
    static QueueJob WaitQueueJob(string queue, string documentName, int timeoutMs)
    {
        var watch = Stopwatch.StartNew();
        while (true)
        {
            try
            {
                QueueJob found = FindQueueJob(queue, documentName, 0);
                if (found != null) return found;
            }
            catch (Exception e)
            {
                Console.Error.WriteLine("Queue lookup: " + e.Message);
                return null;
            }
            if (watch.ElapsedMilliseconds >= timeoutMs) return null;
            Thread.Sleep(250);
        }
    }
    static object JobReply(string jobId)
    {
        Receipt receipt = ReadReceipt(jobId);
        string queue = String.IsNullOrEmpty(receipt.windowsQueue) ? receipt.printerName : receipt.windowsQueue;
        bool found = false;
        int windowsJobId = receipt.windowsJobId;
        string queueState = String.IsNullOrEmpty(receipt.queueState)
            ? (receipt.queueAccepted ? "queued" : "unknown") : receipt.queueState;
        string statusText = QueueStateText(queueState);
        int totalPages = 0, pagesPrinted = 0;
        if (!String.IsNullOrEmpty(queue))
        {
            try
            {
                QueueJob live = FindQueueJob(queue, receipt.documentName, receipt.windowsJobId);
                if (live == null) { queueState = "not-listed"; statusText = QueueStateText(queueState); }
                else
                {
                    found = true;
                    windowsJobId = live.JobId;
                    queueState = live.State;
                    statusText = live.Text;
                    totalPages = live.TotalPages;
                    pagesPrinted = live.PagesPrinted;
                }
            }
            catch (Exception e)
            {
                queueState = "unavailable";
                statusText = e.Message;
            }
        }
        string device = String.IsNullOrEmpty(receipt.deviceDelivery) ? "unconfirmed" : receipt.deviceDelivery;
        return new
        {
            code = "0", station = config.station, jobId = receipt.jobId ?? jobId,
            state = receipt.state, productionDate = receipt.date,
            templateCode = receipt.templateCode, templateSha256 = receipt.templateSha256,
            expectedTemplateSha256 = receipt.expectedTemplateSha256,
            printerName = receipt.printerName, printerKey = receipt.printerKey,
            windowsQueue = queue, copies = receipt.copies == 0 ? 1 : receipt.copies,
            createdAt = receipt.createdAt, updatedAt = receipt.updatedAt, submittedAt = receipt.submittedAt,
            documentName = receipt.documentName, windowsJobId = windowsJobId,
            queueAccepted = receipt.queueAccepted, queueState = queueState, queueStateText = statusText,
            queueJob = new
            {
                found = found, jobId = windowsJobId, status = queueState, statusText = statusText,
                totalPages = totalPages, pagesPrinted = pagesPrinted
            },
            deviceDelivery = device, deviceConfirmed = device == "confirmed", deviceNote = receipt.deviceNote,
            originalJobId = receipt.originalJobId, reprintReason = receipt.reprintReason, lastError = receipt.lastError
        };
    }
    static void WriteResult(string line)
    {
        byte[] bytes = Utf8.GetBytes(line + Environment.NewLine);
        using (Stream stream = Console.OpenStandardOutput()) stream.Write(bytes, 0, bytes.Length);
    }
    static int Main(string[] args)
    {
        try
        {
            bool offline = args.Length == 3 && (args[0] == "--preview" || args[0] == "--preview-v2");
            bool list = args.Length == 1 && args[0] == "--list-templates";
            if (args.Length != 0 && !offline && !list && !(args.Length == 1 && args[0] == "--check"))
                throw new ArgumentException("StationAgent.exe [--check | --list-templates | --preview job.json output.png | --preview-v2 job.json output.png]");
            string configFile = Path.Combine(Root, "station-agent.json");
            try { config = Json.Deserialize<Config>(File.ReadAllText(configFile, Utf8)); }
            catch { throw new InvalidDataException("Could not read station-agent.json. Check the file and its JSON format locally."); }
            if (config == null || String.IsNullOrWhiteSpace(config.station) ||
                (LegacyEnabled && String.IsNullOrWhiteSpace(config.templateCode)))
                throw new InvalidDataException("Configure station; legacy mode also requires templateCode.");
            if (list)
            {
                WriteResult(ResponseJson.Serialize(CatalogReply()));
                return 0;
            }
            if (offline)
            {
                string body = File.ReadAllText(args[1], Utf8);
                Job job = args[0] == "--preview-v2" ? ParseRouted(body) : Parse(body);
                string path = Path.GetFullPath(args[2]);
                if (!String.Equals(Path.GetExtension(path), ".png", StringComparison.OrdinalIgnoreCase) || File.Exists(path))
                    throw new InvalidDataException("Select a new .png file.");
                ResolveRoute(job);
                string tmp = Render(job, false);
                try { File.Copy(tmp, path, false); }
                finally { File.Delete(tmp); }
                Console.WriteLine("Preview: " + path);
                if (job.Routed) WriteResult(Json.Serialize(new {templateCode=job.TemplateCode,templateSha256=job.TemplateSha,printerKey=job.PrinterKey,printerName=job.Queue,copies=job.Copies}));
                return 0;
            }
            Uri address;
            if (!Uri.TryCreate(config.listenUrl, UriKind.Absolute, out address) || address.Scheme != "http" ||
                address.AbsolutePath != "/" || address.UserInfo.Length != 0 || address.Query.Length != 0 ||
                address.Fragment.Length != 0 || address.Host == "*" || address.Host == "+" || address.Host == "0.0.0.0" ||
                !config.listenUrl.EndsWith("/", StringComparison.Ordinal))
                throw new InvalidDataException("Set listenUrl to the workstation's specific http://host:port/.");
            if (String.IsNullOrEmpty(config.apiKey) || config.apiKey.Length < 32 || config.apiKey.Any(c => c < 33 || c > 126))
                throw new InvalidDataException("Configure a random ASCII apiKey of at least 32 characters.");
            // With multiple routes, a removed legacy queue must not stop unrelated printers.
            // A v1-only installation and the explicit compatibility check retain their original checks.
            if (LegacyEnabled && (args.Length != 0 || !File.Exists(Path.Combine(Root, "routes.json"))))
            {
                var original = new Job();
                ResolveRoute(original);
                VerifyEngine(original);
                ValidateTemplate(original);
                VerifyQueue(original.Queue);
                Console.WriteLine("Template SHA256 " + Hash(File.ReadAllBytes(original.Template)));
            }
            else if (args.Length != 0)
            {
                CatalogReply();
                foreach (var queue in ReadPrinterRoutes()) VerifyQueue(queue.Value);
                Console.WriteLine("Catalog and configured Windows queues are available.");
            }
            Directory.CreateDirectory(Jobs);
            if (args.Length != 0) return 0;
            using (var owner = new FileStream(Path.Combine(Jobs, ".owner.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
            using (var listener = new HttpListener())
            {
                listener.Prefixes.Add(config.listenUrl);
                try
                {
                    listener.TimeoutManager.HeaderWait = TimeSpan.FromSeconds(15);
                    listener.TimeoutManager.EntityBody = TimeSpan.FromSeconds(30);
                }
                catch (Exception e) { Console.Error.WriteLine("Listener timeouts: " + e.Message); }
                listener.Start();
                Console.WriteLine("Listening: " + config.listenUrl + " station: " + config.station);
                while (true)
                {
                    HttpListenerContext ctx;
                    try { ctx = listener.GetContext(); }
                    catch (HttpListenerException e) { Console.Error.WriteLine("Listener: " + e.Message); continue; }
                    // Each request gets its own worker: status and job queries must not wait
                    // behind a slow print. Submissions are still serialized inside Handle.
                    if (!RequestSlots.Wait(0))
                    {
                        RejectBusy(ctx);
                        continue;
                    }
                    ThreadPool.QueueUserWorkItem(delegate (object state)
                    {
                        try { Handle((HttpListenerContext)state); }
                        catch (Exception e) { Console.Error.WriteLine("Request: " + e); }
                        finally { RequestSlots.Release(); }
                    }, ctx);
                }
            }
        }
        catch (Exception ex) { Console.Error.WriteLine(ex.Message); return 1; }
    }

    static object Decode(string json)
    {
        try { return Json.DeserializeObject(json); }
        catch (Exception ex)
        {
            if (ex is ArgumentException || ex is InvalidOperationException) throw new Fault(400, "Invalid JSON.");
            throw;
        }
    }
    static object Field(object parent, string name)
    {
        var obj = parent as Dictionary<string, object>;
        object value;
        return obj != null && obj.TryGetValue(name, out value) ? value : null;
    }
    static string Required(object parent, string name, int max)
    {
        string value = Field(parent, name) as string;
        if (String.IsNullOrWhiteSpace(value) || value.Length > max || value.Any(Char.IsControl) || value != value.Trim())
            throw new Fault(400, "Missing or invalid text field: " + name);
        return value;
    }
    static string Optional(object parent, string name, int max)
    {
        object value = Field(parent, name);
        if (value == null) return null;
        string text = value as string;
        if (text == null || String.IsNullOrWhiteSpace(text) || text.Length > max ||
            text.Any(Char.IsControl) || text != text.Trim())
            throw new Fault(400, "Invalid text field: " + name);
        return text;
    }
    static Job Parse(string body)
    {
        if (!LegacyEnabled) throw new Fault(404, "Legacy interface is disabled on this station. Use /bearlp/v2/print.");
        object input = Decode(body);
        if (Required(input, "station", 128) != config.station || Required(input, "templateCode", 128) != config.templateCode)
            throw new Fault(422, "Station or templateCode does not match this station.");
        var job = new Job { Id = Required(input, "jobId", 192) };
        object data = Field(input, "data");
        if (data is string) data = Decode((string)data);
        var records = data as IList;
        if (records == null || records.Count != 1) throw new Fault(400, "data must contain exactly one record.");
        ReadLegacyFields(job, records[0]);
        job.Fingerprint = Hash(Utf8.GetBytes(Json.Serialize(new[] {config.station, config.templateCode, job.Code, job.Part, job.Order, job.Date})));
        return job;
    }
    static void ReadLegacyFields(Job job, object r)
    {
        job.Code = job.Routed && Field(r,"wip.wipId") != null ? Required(r, "wip.wipId", 128) : Required(Field(r, "wip"), "wipId", 128);
        if (job.Code.Any(c => c < 32 || c > 126)) throw new Fault(400, "wipId must be printable Code 128 data.");
        job.Part = Required(r, "printMaterialCode25", 128);
        job.Order = job.Routed && Field(r,"workOrder.belongOrder.label") != null ? Required(r, "workOrder.belongOrder.label", 128)
            : Required(Field(Field(r, "workOrder"), "belongOrder"), "label", 128);
        if (((Dictionary<string, object>)r).ContainsKey("productionDate"))
        {
            job.Date = Required(r, "productionDate", 10);
            DateTime day;
            if (!DateTime.TryParseExact(job.Date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out day))
                throw new Fault(400, "productionDate must be yyyy-MM-dd.");
        }
    }
    static Job ParseRouted(string body)
    {
        object input = Decode(body);
        if (Required(input, "station", 128) != config.station) throw new Fault(422, "Wrong station.");
        var job = new Job {
            Id=Required(input, "jobId", 192), TemplateCode=Required(input, "templateCode", 128),
            PrinterKey=Required(input, "printerKey", 128), Fields=Field(input, "fields") as Dictionary<string, object>,
            OriginalJobId=Optional(input, "originalJobId", 192), ReprintReason=Optional(input, "reason", 500)
        };
        object copies = Field(input, "copies");
        if (!(copies is int) || (int)copies < 1 || (int)copies > Int16.MaxValue)
            throw new Fault(400, "copies must be a JSON integer from 1 to 32767.");
        job.Copies = (int)copies;
        if (job.Fields == null) throw new Fault(400, "fields must be one JSON object.");
        // 预期模板哈希只用于核对，不参与请求指纹：同一内容的重试即使在补齐哈希后仍然复用原回执。
        string expected = Optional(input, "templateSha256", 64);
        if (expected != null)
        {
            if (expected.Length != 64 || expected.Any(c => !Uri.IsHexDigit(c)))
                throw new Fault(400, "templateSha256 must be 64 hexadecimal characters.");
            job.ExpectedTemplateSha = expected.ToUpperInvariant();
        }
        job.Fingerprint = Hash(Utf8.GetBytes(Json.Serialize(new object[] {"v2",config.station,job.TemplateCode,
            job.PrinterKey,job.Copies,Canonical(job.Fields)})));
        return job;
    }
    // JSON objects have no property order. Retries must hash identically even if serialized differently.
    static object Canonical(object value)
    {
        var map = value as Dictionary<string, object>;
        if (map != null)
        {
            var sorted = new SortedDictionary<string, object>(StringComparer.Ordinal);
            foreach (var pair in map) sorted.Add(pair.Key, Canonical(pair.Value));
            return sorted;
        }
        var array = value as IList;
        return array == null ? value : array.Cast<object>().Select(Canonical).ToArray();
    }

    static void ResolveRoute(Job job)
    {
        if (!job.Routed)
        {
            if (!LegacyEnabled) throw new Fault(404, "Legacy interface is disabled on this station.");
            job.Engine = config.enginePath;
            job.Template = CatalogFile("标准厂内码");
            var layout = ReadTemplate(job.Template)["GenericLayout"];
            job.FactoryCompatibilityRoute = layout != null && layout.HasAttribute("LegacyFactoryCompatibility") &&
                XmlConvert.ToBoolean(layout.GetAttribute("LegacyFactoryCompatibility"));
            if (job.FactoryCompatibilityRoute) job.Engine = CatalogEngine;
            if (String.IsNullOrEmpty(job.Engine) || !Path.IsPathRooted(job.Engine))
                throw new Fault(503, "Set an absolute path for the installed legacy engine.");
            return;
        }
        string file = Path.Combine(Root, "routes.json");
        if (!File.Exists(file)) throw new Fault(503, "Set up routes.json on this station first.");
        object routes;
        try { routes = Json.DeserializeObject(File.ReadAllText(file, Utf8)); }
        catch (Exception e) { Console.Error.WriteLine(e.Message); throw new Fault(503, "Invalid local routes.json."); }
        if (!CatalogCodes().Contains(job.TemplateCode, StringComparer.Ordinal))
            throw new Fault(422, "Unknown templateCode in the template folder.");
        job.Engine = CatalogEngine;
        job.Template = CatalogFile(job.TemplateCode);
        job.Queue = Field(Field(routes, "printers"), job.PrinterKey) as string;
        if (String.IsNullOrWhiteSpace(job.Queue) || job.Queue.Any(Char.IsControl))
            throw new Fault(422, "No Windows queue mapping for " + job.PrinterKey);
    }
    static void CheckLocalFile(string path)
    {
        for (string item = Path.GetFullPath(path); item != null; item = Path.GetDirectoryName(item))
            if ((File.GetAttributes(item) & FileAttributes.ReparsePoint) != 0)
                throw new Fault(422, "Reparse points are not allowed in the template or runtime path.");
    }
    static string CatalogFile(string code)
    {
        if (String.IsNullOrWhiteSpace(code) || code != Path.GetFileName(code) || code.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            throw new Fault(422, "Invalid template code.");
        string path = Path.Combine(CatalogDirectory, code + ".xml");
        CheckLocalFile(path);
        return path;
    }
    static string[] CatalogCodes()
    {
        CheckLocalFile(CatalogEngine);
        CheckLocalFile(CatalogDirectory);
        using (File.Open(CatalogEngine, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            if (Hash(File.ReadAllBytes(CatalogEngine)) != CatalogEngineHash) throw new Fault(503, "Unexpected catalog bearlp build.");
            var start = new ProcessStartInfo(CatalogEngine, "--list-templates") {
                WorkingDirectory=Path.GetDirectoryName(CatalogEngine), UseShellExecute=false, CreateNoWindow=true,
                RedirectStandardOutput=true, RedirectStandardError=true, StandardOutputEncoding=Utf8
            };
            using (var p = Process.Start(start))
            {
                var output = p.StandardOutput.ReadToEndAsync();
                var error = p.StandardError.ReadToEndAsync();
                if (!p.WaitForExit(15000)) { if (!p.HasExited) p.Kill(); throw new Fault(503, "Listing templates timed out."); }
                if (p.ExitCode != 0) {
                    Console.Error.WriteLine(error.Result);
                    throw new Fault(503, "bearlp could not read its template directory.");
                }
                return Json.Deserialize<string[]>(output.Result);
            }
        }
    }
    static object CatalogReply()
    {
        var fields = new Dictionary<string,string[]>(StringComparer.Ordinal);
        var hashes = new Dictionary<string,string>(StringComparer.Ordinal);
        var codes = new List<string>();
        foreach (string code in CatalogCodes())
        {
            try {
                string file = CatalogFile(code);
                // Keep the file stable while deriving both metadata and the advertised version.
                using (File.Open(file, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    string[] templateFields = RequiredFields(ReadTemplate(file), false);
                    string digest = Hash(File.ReadAllBytes(file));
                    fields.Add(code, templateFields);
                    hashes.Add(code, digest);
                    codes.Add(code);
                }
            }
            catch (FileNotFoundException) { } // A local edit removed the file between list and metadata.
            catch (XmlException) { }
        }
        return new {code="0",station=config.station,templates=codes,templateFields=fields,templateHashes=hashes};
    }

    static Dictionary<string,string> ReadPrinterRoutes()
    {
        string file = Path.Combine(Root, "routes.json");
        CheckLocalFile(file);
        var data = Field(Json.DeserializeObject(File.ReadAllText(file, Utf8)), "printers") as Dictionary<string,object>;
        if (data == null || data.Count == 0) throw new Fault(503, "No Windows printer routes are configured.");
        var routes = new Dictionary<string,string>(StringComparer.Ordinal);
        foreach (var item in data)
        {
            string name = item.Value as string;
            if (String.IsNullOrWhiteSpace(item.Key) || String.IsNullOrWhiteSpace(name) ||
                item.Key.Any(Char.IsControl) || name.Any(Char.IsControl))
                throw new Fault(503, "Invalid Windows printer route.");
            routes.Add(item.Key, name);
        }
        return routes;
    }

    static object StatusReply()
    {
        var queues = new List<object>();
        foreach (var route in ReadPrinterRoutes())
        {
            bool available;
            try { VerifyQueue(route.Value); available = true; }
            catch (Fault) { available = false; }
            queues.Add(new {printerKey=route.Key,printerName=route.Value,available});
        }
        return new {code="0",station=config.station,legacyEnabled=LegacyEnabled,
            templateDirectory=CatalogDirectory,printers=queues};
    }
    static bool Authenticated(string key)
    {
        if (key == null) return false;
        string got = Hash(Utf8.GetBytes(key)), expected = Hash(Utf8.GetBytes(config.apiKey));
        int diff = 0;
        for (int i=0; i<got.Length; i++) diff |= got[i] ^ expected[i];
        return diff == 0;
    }
    static string ReadBody(HttpListenerRequest request)
    {
        if (request.ContentLength64 > MaxBody) throw new Fault(413, "Request too large.");
        using (var data = new MemoryStream())
        {
            byte[] buffer = new byte[8192];
            var watch = Stopwatch.StartNew();
            int count;
            while ((count = request.InputStream.Read(buffer, 0, buffer.Length)) > 0)
            {
                if (data.Length + count > MaxBody) throw new Fault(413, "Request too large.");
                if (watch.ElapsedMilliseconds > BodyTimeoutMs) throw new Fault(408, "Timed out reading the request body.");
                data.Write(buffer, 0, count);
            }
            try { return Utf8.GetString(data.ToArray()); }
            catch (DecoderFallbackException) { throw new Fault(400,"Body must be UTF-8."); }
        }
    }
    static string JobIdFrom(HttpListenerRequest request, string path)
    {
        const string prefix = "/bearlp/v2/jobs/";
        string jobId = null;
        if (path.Length > prefix.Length && path.StartsWith(prefix, StringComparison.Ordinal))
            jobId = path.Substring(prefix.Length);
        if (String.IsNullOrEmpty(jobId)) jobId = request.QueryString["jobId"];
        if (jobId != null) jobId = Uri.UnescapeDataString(jobId);
        if (String.IsNullOrWhiteSpace(jobId)) throw new Fault(400, "Provide jobId in the path or query string.");
        return jobId;
    }
    static void SetResponseHeaders(HttpListenerResponse response)
    {
        response.Headers["Cache-Control"] = "no-store";
        response.Headers["Pragma"] = "no-cache";
        response.Headers["Expires"] = "0";
        response.Headers["X-Content-Type-Options"] = "nosniff";
        response.Headers["X-Frame-Options"] = "DENY";
        response.Headers["Referrer-Policy"] = "no-referrer";
        response.Headers["Content-Security-Policy"] = "default-src 'self'; script-src 'self'; style-src 'self'; img-src 'self' data:; connect-src 'self'; object-src 'none'; base-uri 'none'; frame-ancestors 'none'; form-action 'self'";
    }
    static bool TryGetWebResource(string rawUrl, out string resourceName, out string contentType)
    {
        // Match the original request path, without URI decoding or path normalization.
        // No requested path is ever combined with a filesystem location.
        resourceName = null;
        contentType = null;
        if (rawUrl == null) return false;
        int query = rawUrl.IndexOf('?');
        string path = query < 0 ? rawUrl : rawUrl.Substring(0, query);
        switch (path)
        {
            case "/":
            case "/index.html":
                resourceName = "bearlp.StationWeb.index.html";
                contentType = "text/html; charset=utf-8";
                return true;
            case "/app.js":
                resourceName = "bearlp.StationWeb.app.js";
                contentType = "text/javascript; charset=utf-8";
                return true;
            case "/site.css":
                resourceName = "bearlp.StationWeb.site.css";
                contentType = "text/css; charset=utf-8";
                return true;
            case "/brand-logo.png":
                resourceName = "bearlp.Brand.logo.png";
                contentType = "image/png";
                return true;
            case "/favicon.ico":
                resourceName = "bearlp.Brand.logo.ico";
                contentType = "image/x-icon";
                return true;
            default:
                return false;
        }
    }
    static bool TryServeWeb(HttpListenerContext ctx)
    {
        string resourceName, contentType;
        if (!TryGetWebResource(ctx.Request.RawUrl, out resourceName, out contentType)) return false;
        bool head = ctx.Request.HttpMethod == "HEAD";
        if (!head && ctx.Request.HttpMethod != "GET") throw new Fault(405, "GET or HEAD required.");
        using (Stream resource = typeof(StationAgent).Assembly.GetManifestResourceStream(resourceName))
        {
            if (resource == null) throw new Fault(503, "The station webpage is unavailable; repair the installation.");
            SetResponseHeaders(ctx.Response);
            ctx.Response.StatusCode = 200;
            ctx.Response.ContentType = contentType;
            ctx.Response.ContentLength64 = resource.Length;
            if (!head) resource.CopyTo(ctx.Response.OutputStream);
        }
        ctx.Response.Close();
        return true;
    }
    static void RejectBusy(HttpListenerContext ctx)
    {
        try
        {
            byte[] bytes = Utf8.GetBytes(ResponseJson.Serialize(
                new { code = "1", message = "Station is busy; retry the same jobId." }));
            SetResponseHeaders(ctx.Response);
            ctx.Response.StatusCode = 503;
            ctx.Response.ContentType = "application/json; charset=utf-8";
            ctx.Response.ContentLength64 = bytes.Length;
            ctx.Response.OutputStream.Write(bytes, 0, bytes.Length);
        }
        catch (Exception e) { Console.Error.WriteLine("Busy reply: " + e.Message); }
        finally { try { ctx.Response.Close(); } catch (HttpListenerException) { } }
    }
    // Compatibility aliases share the exact same authentication, submission gate and receipt store.
    const string LegacyApiPrefix = "/labelprint";
    const string LegacyKeyHeader = "X-LabelPrint-Key";
    static string CanonicalApiPath(string path)
    {
        return path.StartsWith(LegacyApiPrefix + "/", StringComparison.Ordinal)
            ? "/bearlp" + path.Substring(LegacyApiPrefix.Length) : path;
    }
    static void Handle(HttpListenerContext ctx)
    {
        object reply; int status = 200;
        try
        {
            if (TryServeWeb(ctx)) return;
            string path = CanonicalApiPath(ctx.Request.Url.AbsolutePath);
            bool routed = path == "/bearlp/v2/print" || path == "/bearlp/v2/preview";
            bool preview = path == "/bearlp/preview" || path == "/bearlp/v2/preview";
            bool list = path == "/bearlp/v2/templates";
            bool statusOnly = path == "/bearlp/v2/status";
            bool jobs = path.StartsWith("/bearlp/v2/jobs", StringComparison.Ordinal);
            bool get = list || statusOnly || jobs;
            if (!get && !routed && !preview && path != "/bearlp/wip") throw new Fault(404, "Unknown path.");
            if (ctx.Request.HttpMethod != (get ? "GET" : "POST")) throw new Fault(405, get ? "GET required." : "POST required.");
            // Prefer the canonical key if both are supplied; old deployments may still use the legacy header.
            if (!Authenticated(ctx.Request.Headers["X-bearlp-Key"] ?? ctx.Request.Headers[LegacyKeyHeader])) throw new Fault(403, "Access denied.");
            if (statusOnly) reply = StatusReply();
            else if (list) reply = CatalogReply();
            else if (jobs) reply = JobReply(JobIdFrom(ctx.Request, path));
            else {
                string body = ReadBody(ctx.Request);
                Job job = routed ? ParseRouted(body) : Parse(body);
                if (preview) reply = PreviewReply(job);
                else
                {
                    // Print submissions stay serialized (same jobId cannot race); queries never take this gate.
                    if (!SubmitGate.Wait(SubmitWaitMs))
                        throw new Fault(503, "Another print is still being submitted; retry the same jobId.");
                    try { reply = Submit(job); }
                    finally { SubmitGate.Release(); }
                }
            }
        }
        catch (Fault e) { status=e.Http; reply=new {code="1",message=e.Message}; }
        catch (Exception e) { status=500; reply=new {code="1",message="Station error; inspect agent console and job receipt."}; Console.Error.WriteLine(e); }
        try
        {
            byte[] bytes = Utf8.GetBytes(ResponseJson.Serialize(reply));
            SetResponseHeaders(ctx.Response);
            ctx.Response.Headers["X-CETA-bearlp-Mode"] = "windows-queue";
            if (ctx.Request.Url.AbsolutePath.StartsWith(LegacyApiPrefix + "/", StringComparison.Ordinal))
                ctx.Response.Headers["X-CETA-LabelPrint-Mode"] = "windows-queue"; // Legacy caller compatibility only.
            ctx.Response.StatusCode=status; ctx.Response.ContentType="application/json; charset=utf-8";
            ctx.Response.ContentLength64=bytes.Length; ctx.Response.OutputStream.Write(bytes,0,bytes.Length);
        }
        catch (Exception e) { Console.Error.WriteLine("Client disconnected: " + e.Message); }
        finally { try { ctx.Response.Close(); } catch (HttpListenerException) { } }
    }

    static object PreviewReply(Job job)
    {
        ResolveRoute(job);
        string tmp = Render(job, job.Routed);
        try {
            if (new FileInfo(tmp).Length > 5L * MaxBody) throw new Fault(422, "Preview exceeds station response limit.");
            string png = Convert.ToBase64String(File.ReadAllBytes(tmp));
            return job.Routed ? (object)new { code="0", status="preview", jobId=job.Id, productionDate=job.Date, pngBase64=png,
                templateCode=job.TemplateCode, templateSha256=job.TemplateSha, printerKey=job.PrinterKey, printerName=job.Queue, copies=job.Copies }
                : new { code="0", status="preview", jobId=job.Id, productionDate=job.Date, pngBase64=png };
        }
        finally { File.Delete(tmp); }
    }
    static void SaveReceipt(string path, Receipt receipt)
    {
        string tmp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try
        {
            byte[] content=Utf8.GetBytes(Json.Serialize(receipt));
            using (var fs=new FileStream(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            { fs.Write(content,0,content.Length); fs.Flush(true); }
            if (File.Exists(path)) File.Replace(tmp,path,null); else File.Move(tmp,path);
        }
        finally { if (File.Exists(tmp)) File.Delete(tmp); }
    }
    static object Submit(Job job)
    {
        string folder=Path.Combine(Jobs,Hash(Utf8.GetBytes(job.Id)));
        Directory.CreateDirectory(folder);
        string path=Path.Combine(folder,"receipt.json");
        Receipt receipt = null;
        if (File.Exists(path))
        {
            receipt=Json.Deserialize<Receipt>(File.ReadAllText(path,Utf8));
            if (receipt.jobId != job.Id || receipt.fingerprint != job.Fingerprint)
                throw new Fault(409,"jobId already has different print data.");
            if (receipt.state=="submitted")
                return Acknowledged(job, receipt, "duplicate");
            if (receipt.state!="ready") throw new Fault(409,"Delivery uncertain; check the paper before any reprint.");
        }
        ValidateReprint(job);
        ResolveRoute(job);
        job.DocumentName = DocumentName(job);
        using (File.Open(job.Engine, FileMode.Open, FileAccess.Read, FileShare.Read))
        using (File.Open(job.Template, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            VerifyEngine(job);
            ValidateTemplate(job,true);
            job.TemplateSha = Hash(File.ReadAllBytes(job.Template));
            // 模板在预览与提交之间被换掉时在这里拦下：尚未写回执，也没有进入驱动或队列。
            if (job.ExpectedTemplateSha != null && !String.Equals(job.ExpectedTemplateSha, job.TemplateSha, StringComparison.Ordinal))
                throw new Fault(422, "The template changed since preview (expected " +
                    job.ExpectedTemplateSha.Substring(0, 12) + ", actual " + job.TemplateSha.Substring(0, 12) +
                    "). Preview again before printing.");
            if (receipt == null)
            {
                receipt=new Receipt {jobId=job.Id,fingerprint=job.Fingerprint,date=job.Date ?? Today(),state="ready",
                    station=config.station,createdAt=Now(),updatedAt=Now()};
                SaveReceipt(path,receipt);
            }
            if (receipt.station == null) receipt.station=config.station;
            receipt.templateCode=job.Routed ? job.TemplateCode : "标准厂内码";
            receipt.templateSha256=job.TemplateSha;
            receipt.expectedTemplateSha256=job.ExpectedTemplateSha;
            receipt.copies=job.Copies;
            receipt.printerKey=job.PrinterKey;
            receipt.windowsQueue=job.Queue;
            receipt.documentName=job.DocumentName;
            receipt.deviceDelivery="unconfirmed";
            receipt.deviceNote="Windows 队列接收不等于实物出纸；走纸、方向和条码需现场确认。";
            receipt.originalJobId=job.OriginalJobId;
            receipt.reprintReason=job.ReprintReason;
            try { VerifyQueue(job.Queue); }
            catch (Fault e)
            {
                receipt.updatedAt=Now();
                receipt.lastError=Truncate("Queue unavailable: " + e.Message, 1000);
                SaveReceipt(path, receipt);
                throw;
            }
            receipt.printerName=job.Queue;
            receipt.state="sending";
            receipt.updatedAt=Now();
            SaveReceipt(path, receipt);
            try
            {
                string[] printArgs = job.Routed && job.Generic && job.Copies > 1
                    ? new[] {"--print", "--printer", job.Queue, "--driver-copies"}
                    : new[] {"--print", "--printer", job.Queue};
                RunPlugin(job, receipt.date, printArgs, 60000);
                // Queue acceptance is what this receipt can prove; paper is a separate, on-site fact.
                receipt.state="submitted";
                receipt.queueAccepted=true;
                receipt.submittedAt=Now();
                receipt.updatedAt=receipt.submittedAt;
                QueueJob spool = WaitQueueJob(job.Queue, job.DocumentName, SpoolerLookupMs);
                if (spool != null) { receipt.windowsJobId=spool.JobId; receipt.queueState=spool.State; }
                else receipt.queueState="not-listed";
                receipt.lastError=null;
                SaveReceipt(path, receipt);
            }
            catch (DriverCopiesUnavailableException)
            {
                receipt.state="ready";
                receipt.updatedAt=Now();
                receipt.lastError="The driver rejected the requested copies.";
                SaveReceipt(path, receipt);
                throw new Fault(422, "The Windows printer driver does not support the requested copies: " + job.Copies + ".");
            }
            catch (PrecheckRejectedException e)
            {
                // The engine blocked the job before it reached the queue: no paper was consumed,
                // so keep the receipt retryable and report the exact driver findings.
                receipt.state="ready";
                receipt.updatedAt=Now();
                receipt.queueAccepted=false;
                receipt.lastError=Truncate(e.Message, 1000);
                SaveReceipt(path, receipt);
                throw new Fault(422, "Driver precheck blocked the job before it reached the Windows queue. " + e.Message);
            }
            catch (Exception e)
            {
                // Unknown whether Windows accepted the document. Do not auto-resubmit; the operator
                // compares the receipt with the paper and reprints under a new jobId with a reason.
                receipt.state="uncertain";
                receipt.updatedAt=Now();
                receipt.queueAccepted=false;
                receipt.lastError=Truncate(e.Message, 1000);
                SaveReceipt(path, receipt);
                Console.Error.WriteLine(e.Message);
                throw new Fault(503, "Delivery uncertain; check Windows queue and paper before any reprint.");
            }
        }
        Console.WriteLine("Submitted job " + job.Id + " document " + job.DocumentName + " queue " + job.Queue);
        return Acknowledged(job, receipt, "submitted");
    }
    static string Truncate(string value, int max)
    {
        if (value == null) return null;
        value = value.Replace("\r", " ").Replace("\n", " ");
        return value.Length <= max ? value : value.Substring(0, max);
    }
    static string DocumentName(Job job)
    {
        string stamp = DateTime.UtcNow.AddHours(8).ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        return "bearlp-" + Hash(Utf8.GetBytes(job.Id)).Substring(0, 8) + "-" + stamp;
    }
    static void ValidateReprint(Job job)
    {
        if (job.OriginalJobId == null) return;
        if (String.Equals(job.OriginalJobId, job.Id, StringComparison.Ordinal))
            throw new Fault(422, "originalJobId must be a different jobId.");
        if (String.IsNullOrWhiteSpace(job.ReprintReason))
            throw new Fault(422, "A reprint needs a reason.");
        ReadReceipt(job.OriginalJobId); // Unknown originals must not be referenced.
    }
    static object Acknowledged(Job job, Receipt receipt, string status)
    {
        if (!job.Routed) return new {code="0",status,jobId=job.Id,productionDate=receipt.date};
        return new {code="0",status,jobId=job.Id,productionDate=receipt.date,
            templateCode=job.TemplateCode,printerKey=job.PrinterKey,printerName=receipt.printerName,copies=job.Copies,
            templateSha256=receipt.templateSha256,expectedTemplateSha256=receipt.expectedTemplateSha256,
            queueAccepted=receipt.queueAccepted,queueState=receipt.queueState,windowsJobId=receipt.windowsJobId,
            documentName=receipt.documentName,deviceDelivery=receipt.deviceDelivery};
    }

    static string Quote(string s)
    {
        var result=new StringBuilder("\""); int backslashes=0;
        foreach (char c in s)
        {
            if (c=='\\') { backslashes++; continue; }
            if (c=='"') result.Append('\\',backslashes*2+1);
            else result.Append('\\',backslashes);
            result.Append(c); backslashes=0;
        }
        return result.Append('\\',backslashes*2).Append('"').ToString();
    }
    static void VerifyEngine(Job job)
    {
        string digest = Hash(File.ReadAllBytes(job.Engine));
        bool allowed = job.Routed || job.FactoryCompatibilityRoute ? digest == CatalogEngineHash : (digest == ArchiveEngineHash || digest == StationEngineHash);
        if (!allowed)
            throw new InvalidDataException("Unsupported bearlp.exe build (SHA-256 " + digest + ").");
    }

    static XmlElement ReadTemplate(string path)
    {
        var doc = new XmlDocument { XmlResolver = null };
        using (var file = File.Open(path,FileMode.Open,FileAccess.Read,FileShare.Read))
        using (var reader = XmlReader.Create(file, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument=16*1024*1024 }))
            doc.Load(reader);
        var root = doc.DocumentElement;
        if (root == null || root.Name != "LabelSpec" || root.NamespaceURI.Length != 0)
            throw new Fault(422, "Expected a bearlp XML template.");
        return root;
    }

    static bool HasBusinessRules(XmlElement layout)
    {
        return layout != null && (layout.SelectNodes("Rules/Rule").Count != 0 ||
            layout.SelectNodes("Fields/Field").Cast<XmlElement>().Any(f =>
                (f.HasAttribute("DataType") && f.GetAttribute("DataType") != "Text") ||
                (f.HasAttribute("DefaultSource") && f.GetAttribute("DefaultSource") != "None") ||
                f.HasAttribute("MinimumValue") || f.HasAttribute("MaximumValue")) ||
            layout.SelectNodes("Object[@VisibleWhenOperator]").Cast<XmlElement>().Any(o => o.GetAttribute("VisibleWhenOperator") != "None"));
    }
    static string[] BusinessInputFields(XmlElement layout)
    {
        // The engine has already validated the catalog document. Advertise only raw
        // dependencies; actual conditional requirements are checked by its pre-render.
        var rules = layout.SelectNodes("Rules/Rule").Cast<XmlElement>().ToDictionary(r => r.GetAttribute("TargetField"), StringComparer.Ordinal);
        var result = new List<string>(); var seen = new HashSet<string>(StringComparer.Ordinal);
        Action<string> add = null;
        add = key => {
            if (String.IsNullOrWhiteSpace(key) || !seen.Add(key)) return;
            XmlElement rule;
            if (!rules.TryGetValue(key, out rule)) { result.Add(key); return; }
            if (rule.GetAttribute("Kind") == "DateFormat") { add(rule.GetAttribute("SourceField")); return; }
            string expression = rule.GetAttribute("Expression");
            for (int i = 0; i < expression.Length; i++) {
                if (expression[i] == '{') {
                    if (i + 1 < expression.Length && expression[i + 1] == '{') { i++; continue; }
                    int end = expression.IndexOf('}', i + 1);
                    if (end < 0) throw new Fault(422, "Invalid business rule expression.");
                    add(expression.Substring(i + 1, end - i - 1)); i = end;
                } else if (expression[i] == '}' && i + 1 < expression.Length && expression[i + 1] == '}') i++;
            }
        };
        var objects = layout.SelectNodes("Object").Cast<XmlElement>().ToArray();
        foreach (var item in objects) {
            if (item.HasAttribute("Printable") && !XmlConvert.ToBoolean(item.GetAttribute("Printable"))) continue;
            var parent = objects.FirstOrDefault(o => o.GetAttribute("Id") == item.GetAttribute("BarcodeCaptionFor"));
            foreach (var condition in new[] { parent, item })
                if (condition != null && condition.HasAttribute("VisibleWhenOperator") && condition.GetAttribute("VisibleWhenOperator") != "None") add(condition.GetAttribute("VisibleWhenField"));
            if (!new[] { "Rectangle", "VerticalLine", "HorizontalLine", "Ellipse", "Image" }.Contains(item.GetAttribute("Type"))) add(item.GetAttribute("Field"));
        }
        return result.ToArray();
    }
    static string[] RequiredFields(XmlElement root, bool requiredOnly = true)
    {
        if (root["GenericLayout"] != null)
        {
            var layout = root["GenericLayout"];
            if (HasBusinessRules(layout)) return requiredOnly ? new string[0] : BusinessInputFields(layout);
            var optional = new HashSet<string>(layout.SelectNodes("Fields/Field[@Key]").Cast<XmlElement>()
                .Where(field => field.HasAttribute("Required") && !XmlConvert.ToBoolean(field.GetAttribute("Required")))
                .Select(field => field.GetAttribute("Key")), StringComparer.Ordinal);
            return layout.SelectNodes("Object[@Field]").Cast<XmlElement>()
                .Where(o => !o.HasAttribute("Printable") || XmlConvert.ToBoolean(o.GetAttribute("Printable")))
                .Where(o => !requiredOnly || o.GetAttribute("Type") != "Text" || !optional.Contains(o.GetAttribute("Field")))
                .Select(o => o.GetAttribute("Field")).Where(k => !String.IsNullOrWhiteSpace(k)).Distinct(StringComparer.Ordinal).ToArray();
        }
        if (root["AfterSalesQr"] != null) return new[]{"snWebsiteNumber","customerSku","customerCode"};
        return new[]{"wip.wipId","printMaterialCode25","workOrder.belongOrder.label"};
    }

    static void ValidateTemplate(Job job, bool forPrint = false)
    {
        // The legacy executable has no catalog validation. Check the same document as the UI
        // after its read lock has been acquired for rendering or submission.
        if (!job.Routed && !CatalogCodes().Contains("标准厂内码",StringComparer.Ordinal))
            throw new Fault(422,"The field internal-code XML must be a valid catalog template.");
        var root = ReadTemplate(job.Template);
        job.Generic = root["GenericLayout"] != null;
        job.AfterSales = root["AfterSalesQr"] != null && !job.Generic;
        if (forPrint && job.Routed && job.Copies > 100)
        {
            XmlElement across = root["LabelsAcross"];
            int columns;
            if (!job.Generic || across == null || !Int32.TryParse(across.InnerText, out columns) || columns != 1)
                throw new Fault(422, "More than 100 copies require a single-column generic template.");
        }
        bool factoryCompatibility = job.Generic && root["GenericLayout"].HasAttribute("LegacyFactoryCompatibility") &&
            XmlConvert.ToBoolean(root["GenericLayout"].GetAttribute("LegacyFactoryCompatibility"));
        if (!job.Routed && factoryCompatibility != job.FactoryCompatibilityRoute)
            throw new Fault(409,"The template layout changed during routing. Refresh the preview and retry.");
        if (!job.Routed && (job.AfterSales || (job.Generic && !factoryCompatibility)))
            throw new Fault(422, "The original internal-code action requires the fixed layout XML.");
        if (!job.Routed && factoryCompatibility)
            job.Fields = new Dictionary<string,object>(StringComparer.Ordinal) {
                {"wip.wipId",job.Code}, {"printMaterialCode25",job.Part}, {"workOrder.belongOrder.label",job.Order}
            };
        if (job.Generic)
        {
            if (forPrint && root["GenericLayout"].SelectNodes("Object[@CaptionNeedsReview]").Cast<XmlElement>()
                .Any(o => XmlConvert.ToBoolean(o.GetAttribute("CaptionNeedsReview"))))
                throw new Fault(422, "Review barcode caption visibility in bearlp before printing.");
            foreach (string name in RequiredFields(root))
            {
                object value;
                if (!job.Fields.TryGetValue(name, out value))
                {
                    value = job.Fields;
                    foreach (string key in name.Split('.')) value = Field(value, key);
                }
                if (String.IsNullOrWhiteSpace(value as string))
                    throw new Fault(422, "Missing or non-text template field: " + name);
            }
        }
        else if (job.AfterSales)
        {
            job.Code = Required(job.Fields, "snWebsiteNumber", 2048);
            job.Part = Required(job.Fields, "customerSku", 128);
            job.Order = Required(job.Fields, "customerCode", 128);
        }
        else if (job.Routed)
        {
            ReadLegacyFields(job, job.Fields);
        }
        // The explicitly requested and mapped printer wins for every v2 job, including legacy XML.
        if (job.Routed) return;
        XmlNode queue = root["PrinterName"];
        string queueName = queue == null ? null : queue.InnerText.Trim();
        if (String.IsNullOrWhiteSpace(queueName)) queueName = config.printerName;
        if (String.IsNullOrWhiteSpace(queueName) || queueName.Any(Char.IsControl))
            throw new InvalidDataException("Set the exact queue selected in bearlp during setup.");
        job.Queue = queueName;
    }

    static void VerifyQueue(string name)
    {
        if (!PrinterSettings.InstalledPrinters.Cast<string>().Any(p => String.Equals(name, p, StringComparison.OrdinalIgnoreCase)) ||
            !(new PrinterSettings { PrinterName = name }).IsValid)
            throw new Fault(503, "The selected Windows printer queue is unavailable to the station account.");
    }

    static void RunPlugin(Job job, string date, string[] modeArgs, int timeout)
    {
        var arguments = new List<string> {job.Routed ? "--template-code" : "--settings",
            job.Routed ? job.TemplateCode : job.Template,"--copies",job.Copies.ToString(CultureInfo.InvariantCulture),"--step","0"};
        string dataFile = null;
        try
        {
            if (job.Generic)
            {
                var layout = ReadTemplate(job.Template)["GenericLayout"];
                if (layout != null && !HasBusinessRules(layout) && layout.HasAttribute("LegacyFactoryCompatibility") && XmlConvert.ToBoolean(layout.GetAttribute("LegacyFactoryCompatibility")))
                {
                    // The existing station contract supplies today's date when omitted.
                    // Explicit blank dates remain blank; GUI workspace preferences are never read.
                    var input = new Dictionary<string,object>(job.Fields,StringComparer.Ordinal);
                    foreach (XmlElement item in layout.SelectNodes("Object[@FactoryRole='ProductionDate'][@Field]"))
                    {
                        string name = item.GetAttribute("Field");
                        object value;
                        bool supplied = input.TryGetValue(name,out value);
                        if (!supplied)
                        {
                            value = input;
                            foreach (string key in name.Split('.')) value = Field(value,key);
                            supplied = value != null;
                        }
                        if (!supplied && !String.IsNullOrWhiteSpace(name)) input[name] = date;
                    }
                    job.Fields = input;
                }
                dataFile = Path.Combine(Path.GetTempPath(),"bearlp-input-"+Guid.NewGuid().ToString("N")+".json");
                File.WriteAllText(dataFile,Json.Serialize(new {data=new[]{job.Fields}}),Utf8);
                arguments.AddRange(new[] {"--data-file",dataFile});
            }
            else if (job.AfterSales) arguments.AddRange(new[] {"--qr-content",job.Code,"--sku",job.Part,"--sn",job.Order});
            else arguments.AddRange(new[] {"--code",job.Code,"--pn",job.Part,"--mo",job.Order,"--date",date});
            if (job.DocumentName != null) arguments.AddRange(new[] {"--doc-name",job.DocumentName});
            arguments.AddRange(modeArgs);
            var start = new ProcessStartInfo(job.Engine,String.Join(" ",arguments.Select(Quote))) {
                WorkingDirectory=Path.GetDirectoryName(job.Engine), UseShellExecute=false, CreateNoWindow=true,
                RedirectStandardOutput=true, RedirectStandardError=true,
                StandardOutputEncoding=ChildOutputEncoding, StandardErrorEncoding=ChildOutputEncoding
            };
            using (var p=Process.Start(start))
            {
                var output = p.StandardOutput.ReadToEndAsync();
                var error = p.StandardError.ReadToEndAsync();
                if (!p.WaitForExit(timeout))
                {
                    if (!p.HasExited) p.Kill();
                    throw new Fault(503,"bearlp timed out.");
                }
                string detail = (error.Result ?? String.Empty).Trim();
                if (p.ExitCode == 3 && modeArgs.Contains("--driver-copies"))
                    throw new DriverCopiesUnavailableException();
                if (p.ExitCode == 4)
                    throw new PrecheckRejectedException(detail.Length == 0
                        ? "Paper size, print direction, printable area or barcode DPI did not pass the driver precheck."
                        : detail);
                if (p.ExitCode != 0)
                    throw new Fault(422, detail.Length == 0
                        ? "bearlp rejected the job. Inspect template and printer."
                        : detail);
            }
        }
        finally { if (dataFile != null) File.Delete(dataFile); }
    }

    static string Render(Job job, bool checkQueue)
    {
        string path=Path.Combine(Path.GetTempPath(),"bearlp-"+Guid.NewGuid().ToString("N")+".png");
        try
        {
            using (File.Open(job.Engine, FileMode.Open, FileAccess.Read, FileShare.Read))
            using (File.Open(job.Template, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                VerifyEngine(job);
                ValidateTemplate(job);
                // 与提交时同一把读锁：预览看到的哈希就是随后提交要比对的哈希。
                job.TemplateSha = Hash(File.ReadAllBytes(job.Template));
                if (checkQueue) VerifyQueue(job.Queue);
                if (job.Date == null) job.Date = Today();
                RunPlugin(job,job.Date,new[] {"--dpi","300","--render",path,"--no-print"},15000);
            }
            if (!File.Exists(path)) throw new Fault(422,"bearlp produced no preview.");
            return path;
        }
        catch { if (File.Exists(path)) File.Delete(path); throw; }
    }
}

