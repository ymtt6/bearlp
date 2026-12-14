using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;

namespace bearlp.Connector;

public sealed record StationQueue(string PrinterKey, string PrinterName, bool Available);
public sealed record StationTemplate(string TemplateCode, List<string> Fields, string TemplateSha256);
public sealed record StationPreview(string TemplateSha256, byte[] Png);

/// <summary>打印结果只描述到队列为止：accepted 表示 Windows 队列已接收，不是实物出纸。</summary>
public sealed record StationPrintResult(string Kind, string Message)
{
    public const string Accepted = "accepted";
    public const string RejectedBeforeQueue = "rejected";
    public const string Uncertain = "uncertain";
    public const string Busy = "busy";
    public const string Fatal = "fatal";
}

public sealed record StationReceipt(string State, string QueueState, bool QueueAccepted, string DeviceDelivery,
    string? DocumentName, int WindowsJobId);

/// <summary>同机访问现有 StationAgent 的 v2 接口：目录、预览、打印、作业查询。</summary>
public sealed class StationClient : IDisposable
{
    private readonly HttpClient _http;
    private readonly string _agentRoot;
    private readonly string _stationId;

    public StationClient(ConnectorConfig config)
    {
        _agentRoot = config.AgentRoot;
        _stationId = config.StationId;
        _http = new HttpClient
        {
            BaseAddress = new Uri(config.AgentBaseUrl, UriKind.Absolute),
            Timeout = TimeSpan.FromSeconds(config.PrintTimeoutSeconds),
        };
        _http.DefaultRequestHeaders.Add("X-bearlp-Key", config.AgentApiKey);
    }

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true,
    };

    public async Task<List<StationQueue>> GetQueuesAsync(CancellationToken ct)
    {
        using var response = await _http.GetAsync("bearlp/v2/status", ct);
        response.EnsureSuccessStatusCode();
        var wire = await response.Content.ReadFromJsonAsync<StatusWire>(Json, ct);
        return wire?.Printers?.Select(p => new StationQueue(p.PrinterKey, p.PrinterName, p.Available)).ToList()
               ?? new List<StationQueue>();
    }

    /// <summary>模板清单来自站端目录接口，哈希来自站端实际要渲染的 XML 文件。</summary>
    public async Task<List<StationTemplate>> GetTemplatesAsync(CancellationToken ct)
    {
        using var response = await _http.GetAsync("bearlp/v2/templates", ct);
        response.EnsureSuccessStatusCode();
        var wire = await response.Content.ReadFromJsonAsync<TemplatesWire>(Json, ct);
        var list = new List<StationTemplate>();
        if (wire?.Templates == null) return list;
        foreach (var code in wire.Templates)
        {
            var fields = wire.TemplateFields != null && wire.TemplateFields.TryGetValue(code, out var f)
                ? f
                : new List<string>();
            var hash = ComputeTemplateHash(code);
            if (hash != null) list.Add(new StationTemplate(code, fields, hash));
        }
        return list;
    }

    public string? ComputeTemplateHash(string code)
    {
        var path = Path.Combine(_agentRoot, "Runtime", "template", code + ".xml");
        if (!File.Exists(path)) return null;
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var sha = SHA256.Create();
        return Convert.ToHexString(sha.ComputeHash(stream));
    }

    public async Task<StationPreview> PreviewAsync(string previewId, string templateCode, string printerKey,
        Dictionary<string, string> fields, int copies, CancellationToken ct)
    {
        var body = new
        {
            station = _stationId,
            jobId = "preview-" + previewId,
            templateCode,
            printerKey,
            fields,
            copies,
        };
        using var response = await _http.PostAsJsonAsync("bearlp/v2/preview", body, Json, ct);
        var text = await response.Content.ReadAsStringAsync(ct);
        if (!response.IsSuccessStatusCode)
            throw new StationException((int)response.StatusCode, "站端预览失败：" + Trim(text));
        var wire = JsonSerializer.Deserialize<PreviewWire>(text, Json);
        if (wire?.PngBase64 == null || string.IsNullOrEmpty(wire.TemplateSha256))
            throw new StationException((int)response.StatusCode, "站端预览没有返回模板哈希：" + Trim(text));
        return new StationPreview(wire.TemplateSha256, Convert.FromBase64String(wire.PngBase64));
    }

    public async Task<StationPrintResult> PrintAsync(PortalClaim claim, CancellationToken ct)
    {
        var body = new Dictionary<string, object?>
        {
            ["station"] = _stationId,
            ["jobId"] = claim.JobId,
            ["templateCode"] = claim.TemplateCode,
            ["printerKey"] = claim.PrinterKey,
            ["templateSha256"] = claim.TemplateSha256,
            ["fields"] = claim.Fields,
            ["copies"] = claim.Copies,
        };
        if (claim.OriginalJobId != null)
        {
            body["originalJobId"] = claim.OriginalJobId;
            body["reason"] = "网页补打";
        }
        HttpResponseMessage response;
        string text;
        try
        {
            response = await _http.PostAsJsonAsync("bearlp/v2/print", body, Json, ct);
            text = await response.Content.ReadAsStringAsync(ct);
        }
        catch (TaskCanceledException)
        {
            return new StationPrintResult(StationPrintResult.Uncertain,
                "站端在打印时限内没有回应；不自动重提，按人工核对处理。");
        }
        catch (HttpRequestException ex)
        {
            return new StationPrintResult(StationPrintResult.Uncertain,
                "与站端连接中断：" + ex.Message + "；不自动重提。");
        }

        var envelope = TryParse<ErrorWire>(text);
        var message = envelope?.Message ?? Trim(text);
        switch ((int)response.StatusCode)
        {
            case 200:
                var ok = TryParse<PrintWire>(text);
                return new StationPrintResult(StationPrintResult.Accepted,
                    $"Windows 队列已接收：文档 {ok?.DocumentName ?? "?"}，队列 {ok?.QueueState ?? "?"}，" +
                    $"设备交付 {ok?.DeviceDelivery ?? "unconfirmed"}");
            case 422:
                // 站端在入队前拒绝：驱动预检、份数或模板哈希不符，没有消耗耗材。
                return new StationPrintResult(StationPrintResult.RejectedBeforeQueue, message);
            case 409:
                return new StationPrintResult(StationPrintResult.Uncertain, message);
            case 503:
                if (message.Contains("busy", StringComparison.OrdinalIgnoreCase))
                    return new StationPrintResult(StationPrintResult.Busy, message);
                return new StationPrintResult(StationPrintResult.Uncertain, message);
            default:
                return new StationPrintResult(StationPrintResult.Fatal,
                    $"站端返回 HTTP {(int)response.StatusCode}：{message}");
        }
    }

    public async Task<StationReceipt?> GetReceiptAsync(string jobId, CancellationToken ct)
    {
        using var response = await _http.GetAsync("bearlp/v2/jobs/" + Uri.EscapeDataString(jobId), ct);
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound) return null;
        var text = await response.Content.ReadAsStringAsync(ct);
        if (!response.IsSuccessStatusCode)
            throw new StationException((int)response.StatusCode, "站端作业查询失败：" + Trim(text));
        var wire = JsonSerializer.Deserialize<ReceiptWire>(text, Json);
        if (wire == null) return null;
        return new StationReceipt(wire.State ?? "unknown", wire.QueueState ?? "unknown", wire.QueueAccepted,
            wire.DeviceDelivery ?? "unconfirmed", wire.DocumentName, wire.WindowsJobId);
    }

    private static string Trim(string text) => text.Length <= 300 ? text : text[..300];

    private static T? TryParse<T>(string json) where T : class
    {
        try { return JsonSerializer.Deserialize<T>(json, Json); }
        catch (JsonException) { return null; }
    }

    private sealed class StatusWire
    {
        public List<QueueWire>? Printers { get; set; }
    }

    private sealed class QueueWire
    {
        public string PrinterKey { get; set; } = "";
        public string PrinterName { get; set; } = "";
        public bool Available { get; set; }
    }

    private sealed class TemplatesWire
    {
        public List<string>? Templates { get; set; }
        public Dictionary<string, List<string>>? TemplateFields { get; set; }
    }

    private sealed class PreviewWire
    {
        public string? PngBase64 { get; set; }
        public string? TemplateSha256 { get; set; }
    }

    private sealed class PrintWire
    {
        public string? Status { get; set; }
        public string? DocumentName { get; set; }
        public string? QueueState { get; set; }
        public bool QueueAccepted { get; set; }
        public int WindowsJobId { get; set; }
        public string? DeviceDelivery { get; set; }
        public string? TemplateSha256 { get; set; }
    }

    private sealed class ReceiptWire
    {
        public string? State { get; set; }
        public string? QueueState { get; set; }
        public bool QueueAccepted { get; set; }
        public string? DeviceDelivery { get; set; }
        public string? DocumentName { get; set; }
        public int WindowsJobId { get; set; }
    }

    private sealed class ErrorWire
    {
        public string? Code { get; set; }
        public string? Message { get; set; }
    }

    public void Dispose() => _http.Dispose();
}

public sealed class StationException : Exception
{
    public StationException(int status, string message) : base(message) => Status = status;
    public int Status { get; }
}

