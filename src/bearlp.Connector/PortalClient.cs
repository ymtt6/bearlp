using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace bearlp.Connector;

public sealed record PortalQueue(string PrinterKey, string PrinterName, bool Available);
public sealed record PortalTemplate(string TemplateCode, string TemplateSha256, List<string> Fields);
public sealed record PortalHeartbeatResult(DateTimeOffset ServerTime, List<PortalTemplate> AuthorizedTemplates);
public sealed record PortalPreview(string PreviewId, string PrinterKey, string TemplateCode, Dictionary<string, string> Fields, int Copies);
public sealed record PortalClaim(string JobId, string StationId, string SiteId, string PrinterKey, string? PrinterName,
    string TemplateCode, string TemplateSha256, Dictionary<string, string> Fields, int Copies, string SubmittedBy,
    DateTimeOffset CreatedAt, DateTimeOffset ExpiresAt, string? OriginalJobId, string LeaseToken,
    DateTimeOffset? LeaseExpiresAt);
public sealed record PortalAuthorize(bool Authorized, bool Duplicate, string? Message, string JobId, string? PrinterName,
    string TemplateSha256, int Copies, DateTimeOffset? PermitIssuedAt, string State, bool ReconcileRequired);
public sealed record PortalEvent(bool Applied, bool Duplicate, string? Message, string JobState, string JobStateText);
public sealed record PortalJobState(string JobId, string State, string StateText, string TemplateSha256,
    string? DeliverySource, DateTimeOffset? PermitIssuedAt, DateTimeOffset? QueueAcceptedAt, bool AwaitingReconcile);

/// <summary>工位主动出站访问网页服务。只带本工位设备凭据，不持有站端共享密钥。</summary>
public sealed class PortalClient : IDisposable
{
    private readonly HttpClient _http;
    private readonly ConnectorConfig _config;

    public PortalClient(ConnectorConfig config)
    {
        _config = config;
        _http = new HttpClient
        {
            BaseAddress = new Uri(config.PortalBaseUrl, UriKind.Absolute),
            Timeout = TimeSpan.FromSeconds(config.HttpTimeoutSeconds),
        };
        _http.DefaultRequestHeaders.Add("X-Device-Id", config.DeviceId);
        _http.DefaultRequestHeaders.Add("X-Device-Secret", config.DeviceSecret);
        _http.DefaultRequestHeaders.Add("User-Agent", "bearlp.Connector/1.0");
    }

    public async Task<PortalHeartbeatResult> HeartbeatAsync(string engineVersion, bool legacyEnabled,
        IReadOnlyList<StationQueue> queues, IReadOnlyList<StationTemplate> templates, CancellationToken ct)
    {
        var body = new
        {
            engineVersion,
            legacyEnabled,
            queues = queues.Select(q => new { printerKey = q.PrinterKey, printerName = q.PrinterName, available = q.Available }),
            templates = templates.Select(t => new { templateCode = t.TemplateCode, fields = t.Fields }),
        };
        using var response = await _http.PostAsJsonAsync("api/device/heartbeat", body, Json, ct);
        await EnsureAsync(response, "心跳", ct);
        var result = await response.Content.ReadFromJsonAsync<HeartbeatWire>(Json, ct);
        return new PortalHeartbeatResult(result?.ServerTime ?? DateTimeOffset.UtcNow,
            result?.AuthorizedTemplates?.Select(t => new PortalTemplate(t.TemplateCode, t.TemplateSha256, t.Fields ?? new List<string>())).ToList()
            ?? new List<PortalTemplate>());
    }

    public async Task<List<PortalTemplate>> GetTemplatesAsync(CancellationToken ct)
    {
        using var response = await _http.GetAsync("api/device/templates", ct);
        await EnsureAsync(response, "模板清单", ct);
        var result = await response.Content.ReadFromJsonAsync<TemplatesWire>(Json, ct);
        return result?.Templates?.Select(t => new PortalTemplate(t.TemplateCode, t.TemplateSha256, t.Fields ?? new List<string>())).ToList()
               ?? new List<PortalTemplate>();
    }

    public async Task<PortalPreview?> TakePreviewAsync(CancellationToken ct)
    {
        using var response = await _http.GetAsync("api/device/previews/next", ct);
        if (response.StatusCode == System.Net.HttpStatusCode.NoContent) return null;
        await EnsureAsync(response, "取预览请求", ct);
        var preview = await response.Content.ReadFromJsonAsync<PreviewWire>(Json, ct);
        if (preview == null) return null;
        return new PortalPreview(preview.PreviewId, preview.PrinterKey ?? "", preview.TemplateCode,
            preview.Fields ?? new Dictionary<string, string>(), preview.Copies);
    }

    public async Task CompletePreviewAsync(string previewId, byte[] png, string templateSha256, CancellationToken ct)
    {
        var body = new { pngBase64 = Convert.ToBase64String(png), templateSha256 };
        using var response = await _http.PostAsJsonAsync($"api/device/previews/{previewId}", body, Json, ct);
        await EnsureAsync(response, "回传预览", ct);
    }

    public async Task<PortalClaim?> ClaimAsync(string? jobId, CancellationToken ct)
    {
        using var response = await _http.PostAsJsonAsync("api/device/claims", new { jobId }, Json, ct);
        if (response.StatusCode == System.Net.HttpStatusCode.NoContent) return null;
        await EnsureAsync(response, "领取作业", ct);
        var claim = await response.Content.ReadFromJsonAsync<ClaimWire>(Json, ct);
        if (claim == null) return null;
        return new PortalClaim(claim.JobId, claim.StationId, claim.SiteId, claim.PrinterKey, claim.PrinterName,
            claim.TemplateCode, claim.TemplateSha256, claim.Fields ?? new Dictionary<string, string>(), claim.Copies,
            claim.SubmittedBy, claim.CreatedAt, claim.ExpiresAt, claim.OriginalJobId, claim.LeaseToken,
            claim.LeaseExpiresAt);
    }

    public async Task<PortalAuthorize> AuthorizeAsync(string jobId, string leaseToken, CancellationToken ct)
    {
        using var response = await _http.PostAsJsonAsync($"api/device/jobs/{jobId}/authorize",
            new { leaseToken }, Json, ct);
        var text = await response.Content.ReadAsStringAsync(ct);
        var wire = TryParse<AuthorizeWire>(text);
        if (wire == null)
            return new PortalAuthorize(false, false, $"执行授权失败（HTTP {(int)response.StatusCode}）：{Trim(text)}",
                jobId, null, "", 0, null, "unknown", true);
        return new PortalAuthorize(wire.Authorized, wire.Duplicate, wire.Message, wire.JobId, wire.PrinterName,
            wire.TemplateSha256 ?? "", wire.Copies, wire.PermitIssuedAt, wire.State ?? "unknown",
            wire.ReconcileRequired);
    }

    public async Task<PortalEvent> ReportEventAsync(string jobId, string type, string? detail, CancellationToken ct)
    {
        using var response = await _http.PostAsJsonAsync($"api/device/jobs/{jobId}/events",
            new { type, detail }, Json, ct);
        var text = await response.Content.ReadAsStringAsync(ct);
        var wire = TryParse<EventWire>(text);
        if (wire == null)
            return new PortalEvent(false, false, $"状态回传失败（HTTP {(int)response.StatusCode}）：{Trim(text)}",
                "unknown", "");
        return new PortalEvent(wire.Applied, wire.Duplicate, wire.Message, wire.Job?.State ?? "unknown",
            wire.Job?.StateText ?? "");
    }

    public async Task<PortalJobState?> GetJobAsync(string jobId, CancellationToken ct)
    {
        using var response = await _http.GetAsync($"api/device/jobs/{jobId}", ct);
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound) return null;
        await EnsureAsync(response, "查询作业", ct);
        var text = await response.Content.ReadAsStringAsync(ct);
        var wire = TryParse<JobWire>(text);
        if (wire?.Job == null) return null;
        return new PortalJobState(wire.Job.JobId, wire.Job.State, wire.Job.StateText, wire.Job.TemplateSha256 ?? "",
            wire.Job.DeliverySource, wire.Job.PermitIssuedAt, wire.Job.QueueAcceptedAt, wire.Job.AwaitingReconcile);
    }

    private static async Task EnsureAsync(HttpResponseMessage response, string what, CancellationToken ct)
    {
        if (response.IsSuccessStatusCode) return;
        var text = await response.Content.ReadAsStringAsync(ct);
        throw new PortalException($"{(int)response.StatusCode}", $"{what}失败（HTTP {(int)response.StatusCode}）：{Trim(text)}");
    }

    private static string Trim(string text) => text.Length <= 300 ? text : text[..300];

    private static T? TryParse<T>(string json) where T : class
    {
        try { return JsonSerializer.Deserialize<T>(json, Json); }
        catch (JsonException) { return null; }
    }

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true,
    };

    public void Dispose() => _http.Dispose();

    private sealed class HeartbeatWire
    {
        public DateTimeOffset ServerTime { get; set; }
        public List<TemplateWire>? AuthorizedTemplates { get; set; }
    }

    private sealed class TemplatesWire
    {
        public List<TemplateWire>? Templates { get; set; }
    }

    private sealed class TemplateWire
    {
        public string TemplateCode { get; set; } = "";
        public string TemplateSha256 { get; set; } = "";
        public List<string>? Fields { get; set; }
    }

    private sealed class PreviewWire
    {
        public string PreviewId { get; set; } = "";
        public string? PrinterKey { get; set; }
        public string TemplateCode { get; set; } = "";
        public Dictionary<string, string>? Fields { get; set; }
        public int Copies { get; set; } = 1;
    }

    private sealed class ClaimWire
    {
        public string JobId { get; set; } = "";
        public string StationId { get; set; } = "";
        public string SiteId { get; set; } = "";
        public string PrinterKey { get; set; } = "";
        public string? PrinterName { get; set; }
        public string TemplateCode { get; set; } = "";
        public string TemplateSha256 { get; set; } = "";
        public Dictionary<string, string>? Fields { get; set; }
        public int Copies { get; set; } = 1;
        public string SubmittedBy { get; set; } = "";
        public DateTimeOffset CreatedAt { get; set; }
        public DateTimeOffset ExpiresAt { get; set; }
        public string? OriginalJobId { get; set; }
        public string LeaseToken { get; set; } = "";
        public DateTimeOffset? LeaseExpiresAt { get; set; }
    }

    private sealed class AuthorizeWire
    {
        public bool Authorized { get; set; }
        public bool Duplicate { get; set; }
        public string? Message { get; set; }
        public string JobId { get; set; } = "";
        public string? PrinterName { get; set; }
        public string? TemplateSha256 { get; set; }
        public int Copies { get; set; }
        public DateTimeOffset? PermitIssuedAt { get; set; }
        public string? State { get; set; }
        public bool ReconcileRequired { get; set; }
    }

    private sealed class EventWire
    {
        public bool Applied { get; set; }
        public bool Duplicate { get; set; }
        public string? Message { get; set; }
        public JobBody? Job { get; set; }
    }

    private sealed class JobWire
    {
        public JobBody? Job { get; set; }
    }

    private sealed class JobBody
    {
        public string JobId { get; set; } = "";
        public string State { get; set; } = "";
        public string StateText { get; set; } = "";
        public string? TemplateSha256 { get; set; }
        public string? DeliverySource { get; set; }
        public DateTimeOffset? PermitIssuedAt { get; set; }
        public DateTimeOffset? QueueAcceptedAt { get; set; }
        public bool AwaitingReconcile { get; set; }
    }
}

public sealed class PortalException : Exception
{
    public PortalException(string status, string message) : base(message) => Status = status;
    public string Status { get; }
}


