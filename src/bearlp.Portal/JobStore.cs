using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Npgsql;
using NpgsqlTypes;

namespace bearlp.Portal;

// 作业状态：网页只显示服务端判定的状态，站端不能自己发明状态。
public static class PortalStates
{
    public const string Pending = "pending";       // 待发（还没有领取凭证）
    public const string Claimed = "claimed";       // 已领取（仅准备，有领取凭证和有效期）
    public const string Authorized = "authorized"; // 已取得执行授权（可提交驱动，失联则冻结待对账）
    public const string Submitted = "submitted";   // Windows 队列已接收
    public const string Delivered = "delivered";   // 设备反馈或现场人员确认的实物出纸
    public const string Failed = "failed";         // 明确失败（未进入队列）
    public const string Uncertain = "uncertain";   // 结果不明，必须人工核对
    public const string Expired = "expired";       // 过期，不能首次取得执行授权

    public static string Describe(string state) => state switch
    {
        Pending => "待发",
        Claimed => "已领取",
        Authorized => "已授权（待提交/待对账）",
        Submitted => "Windows 队列已接收",
        Delivered => "已确认出纸",
        Failed => "明确失败",
        Uncertain => "待人工核对",
        Expired => "已过期",
        _ => "未知状态",
    };
}

public static class PortalEvents
{
    public const string Claimed = "claimed";
    public const string Authorized = "authorized";
    public const string QueueAccepted = "queue-accepted";
    public const string DeviceFeedback = "device-feedback";
    public const string OnsiteConfirmed = "onsite-confirmed";
    public const string Reconcile = "reconcile-result";
    public const string Failed = "failed";
    public const string Uncertain = "uncertain";
    public const string Expired = "expired";
    public const string Reprint = "reprint-created";
}

public static class EventSources
{
    public const string Portal = "portal";
    public const string WindowsQueue = "windows-queue";
    public const string Device = "device";
    public const string Onsite = "onsite";
    public const string Station = "station";
}

public sealed class QueueRecord
{
    public string PrinterKey { get; set; } = "";
    public string PrinterName { get; set; } = "";
    public bool Available { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

public sealed class TemplateRecord
{
    public string TemplateCode { get; set; } = "";
    public string TemplateSha256 { get; set; } = "";
    public List<string> Fields { get; set; } = new();
    public DateTimeOffset PublishedAt { get; set; }
    public string PublishedBy { get; set; } = "";
    public DateTimeOffset? RevokedAt { get; set; }
}

public sealed class StationRecord
{
    public string StationId { get; set; } = "";
    public string Name { get; set; } = "";
    public string SiteId { get; set; } = "";
    public string DeviceId { get; set; } = "";
    public string DeviceSecretHash { get; set; } = "";
    public bool Enabled { get; set; } = true;
    public string? EngineVersion { get; set; }
    public bool LegacyEnabled { get; set; }
    public DateTimeOffset? LastSeenAt { get; set; }
    public List<QueueRecord> Queues { get; set; } = new();
    public List<TemplateRecord> Templates { get; set; } = new();
}

public sealed class PortalJob
{
    public string JobId { get; set; } = "";
    public string StationId { get; set; } = "";
    public string SiteId { get; set; } = "";
    public string IdempotencyKey { get; set; } = "";
    public string PrinterKey { get; set; } = "";
    public string TemplateCode { get; set; } = "";
    public string TemplateSha256 { get; set; } = "";
    public Dictionary<string, string> Fields { get; set; } = new();
    public int Copies { get; set; } = 1;
    public string SubmittedBy { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
    public string State { get; set; } = PortalStates.Pending;
    public string? ClaimToken { get; set; }
    public DateTimeOffset? ClaimExpiresAt { get; set; }
    public DateTimeOffset? PermitIssuedAt { get; set; }
    public DateTimeOffset? QueueAcceptedAt { get; set; }
    public string? DeliverySource { get; set; }
    public DateTimeOffset LastEventAt { get; set; }
    public string? OriginalJobId { get; set; }
    public string? ReprintReason { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }

    // 提交后固定的路由与内容。任何修改都必须新开作业；服务端用它判断幂等键是否同内容。
    public string CanonicalFingerprint()
    {
        var ordered = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var pair in Fields) ordered[pair.Key] = pair.Value;
        var builder = new StringBuilder();
        builder.Append(StationId).Append('\u001f').Append(PrinterKey).Append('\u001f')
            .Append(TemplateCode).Append('\u001f').Append(TemplateSha256).Append('\u001f')
            .Append(Copies.ToString(CultureInfo.InvariantCulture));
        foreach (var pair in ordered)
            builder.Append('\u001f').Append(pair.Key).Append('=').Append(pair.Value);
        if (OriginalJobId != null) builder.Append('\u001f').Append("orig=").Append(OriginalJobId);
        return Hashing.Sha256Hex(builder.ToString());
    }
}

public sealed class JobEvent
{
    public string StationId { get; set; } = "";
    public string JobId { get; set; } = "";
    public string Type { get; set; } = "";
    public string Source { get; set; } = "";
    public string Actor { get; set; } = "";
    public string? Detail { get; set; }
    public DateTimeOffset At { get; set; }
}

public sealed class PreviewRequest
{
    public string PreviewId { get; set; } = "";
    public string StationId { get; set; } = "";
    public string PrinterKey { get; set; } = "";
    public string TemplateCode { get; set; } = "";
    public Dictionary<string, string> Fields { get; set; } = new();
    public int Copies { get; set; } = 1;
    public string State { get; set; } = "pending"; // pending | ready | expired
    public string? TemplateSha256 { get; set; }
    public byte[]? Png { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset? CompletedAt { get; set; }
}

public enum CreateJobOutcome { Created, Duplicate, Conflict }
public sealed record CreateJobResult(CreateJobOutcome Outcome, PortalJob? Job);

public enum PermitOutcome { Issued, AlreadyIssued, NotFound, NotClaimed, Expired, StationDisabled }
public sealed record PermitResult(PermitOutcome Outcome, PortalJob? Job, string? Message);

public enum EventOutcome { Applied, Duplicate, NotFound, InvalidTransition }
public sealed record EventResult(EventOutcome Outcome, PortalJob? Job, string? Message);

public static class Hashing
{
    public static string Sha256Hex(string value)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(value));
        return Convert.ToHexString(bytes);
    }

    public static bool FixedEquals(string? left, string? right)
    {
        if (left == null || right == null) return false;
        var a = Encoding.UTF8.GetBytes(left);
        var b = Encoding.UTF8.GetBytes(right);
        return CryptographicOperations.FixedTimeEquals(a, b);
    }
}

public static class JsonFields
{
    public static string Serialize(IReadOnlyDictionary<string, string> fields) =>
        JsonSerializer.Serialize(fields, JsonOptions);

    public static Dictionary<string, string> Parse(string json) =>
        JsonSerializer.Deserialize<Dictionary<string, string>>(json, JsonOptions) ?? new();

    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = null,
        WriteIndented = false,
    };
}

/// <summary>站端与网页共用的状态机。任何回传都要先通过这里。</summary>
public static class JobRules
{
    public static EventOutcome Apply(PortalJob job, string type, string source, string actor,
        string? detail, DateTimeOffset now, out string? message)
    {
        message = null;
        switch (type)
        {
            case PortalEvents.QueueAccepted:
                if (source != EventSources.WindowsQueue)
                {
                    message = "queue-accepted 只能由 Windows 队列回执产生。";
                    return EventOutcome.InvalidTransition;
                }
                if (job.State == PortalStates.Submitted) return EventOutcome.Duplicate;
                if (job.State != PortalStates.Authorized)
                {
                    message = "只有已取得执行授权的作业才能回传 Windows 队列接收。当前状态：" + PortalStates.Describe(job.State);
                    return EventOutcome.InvalidTransition;
                }
                job.State = PortalStates.Submitted;
                job.QueueAcceptedAt = now;
                return EventOutcome.Applied;

            case PortalEvents.DeviceFeedback:
                if (source != EventSources.Device)
                {
                    message = "device-feedback 只能由工位设备回执产生。";
                    return EventOutcome.InvalidTransition;
                }
                if (job.State == PortalStates.Delivered && job.DeliverySource == EventSources.Device)
                    return EventOutcome.Duplicate;
                if (job.State != PortalStates.Submitted && job.State != PortalStates.Uncertain)
                {
                    message = "设备反馈只接受已接收或待核对的作业。当前状态：" + PortalStates.Describe(job.State);
                    return EventOutcome.InvalidTransition;
                }
                job.State = PortalStates.Delivered;
                job.DeliverySource = EventSources.Device;
                return EventOutcome.Applied;

            case PortalEvents.OnsiteConfirmed:
                if (source != EventSources.Onsite)
                {
                    message = "现场确认必须由授权人员执行。";
                    return EventOutcome.InvalidTransition;
                }
                if (job.State == PortalStates.Delivered && job.DeliverySource == EventSources.Onsite)
                    return EventOutcome.Duplicate;
                if (job.State != PortalStates.Submitted && job.State != PortalStates.Uncertain &&
                    job.State != PortalStates.Authorized)
                {
                    message = "现场确认只接受已授权、已接收或待核对的作业。当前状态：" + PortalStates.Describe(job.State);
                    return EventOutcome.InvalidTransition;
                }
                job.State = PortalStates.Delivered;
                job.DeliverySource = EventSources.Onsite;
                return EventOutcome.Applied;

            case PortalEvents.Reconcile:
                return ApplyReconcile(job, source, detail, now, out message);

            case PortalEvents.Failed:
                if (job.State != PortalStates.Pending && job.State != PortalStates.Claimed &&
                    job.State != PortalStates.Authorized)
                {
                    message = "只有未进入队列的作业才能标记为明确失败。当前状态：" + PortalStates.Describe(job.State);
                    return EventOutcome.InvalidTransition;
                }
                job.State = PortalStates.Failed;
                return EventOutcome.Applied;

            case PortalEvents.Uncertain:
                if (job.State != PortalStates.Authorized && job.State != PortalStates.Submitted)
                {
                    message = "只有已授权或已接收的作业才可能结果不明。当前状态：" + PortalStates.Describe(job.State);
                    return EventOutcome.InvalidTransition;
                }
                if (job.State == PortalStates.Uncertain) return EventOutcome.Duplicate;
                job.State = PortalStates.Uncertain;
                return EventOutcome.Applied;

            default:
                message = "未知的状态事件：" + type;
                return EventOutcome.InvalidTransition;
        }
    }

    // 站端重启后按原 ID 对账：站端只报告本地回执看到的事实，服务端决定落到哪个状态。
    private static EventOutcome ApplyReconcile(PortalJob job, string source, string? detail,
        DateTimeOffset now, out string? message)
    {
        message = null;
        if (source != EventSources.Station)
        {
            message = "对账结果只能由绑定的工位提交。";
            return EventOutcome.InvalidTransition;
        }
        var stationState = ReadStationState(detail);
        if (stationState == null)
        {
            message = "对账结果需要说明站端本地回执状态（ready / submitted / uncertain / none）。";
            return EventOutcome.InvalidTransition;
        }
        if (job.State == PortalStates.Delivered || job.State == PortalStates.Failed)
        {
            message = "作业已终结，不能再按站端回执改写。当前状态：" + PortalStates.Describe(job.State);
            return EventOutcome.InvalidTransition;
        }
        switch (stationState)
        {
            case "submitted":
                if (job.State == PortalStates.Submitted) return EventOutcome.Duplicate;
                job.State = PortalStates.Submitted;
                job.QueueAcceptedAt ??= now;
                return EventOutcome.Applied;
            case "ready":
                // 站端确认没有进入队列：只允许回到待发，可控重试。
                if (job.State == PortalStates.Pending) return EventOutcome.Duplicate;
                job.State = PortalStates.Pending;
                job.ClaimToken = null;
                job.ClaimExpiresAt = null;
                job.PermitIssuedAt = null;
                job.QueueAcceptedAt = null;
                return EventOutcome.Applied;
            default:
                if (job.State == PortalStates.Uncertain) return EventOutcome.Duplicate;
                job.State = PortalStates.Uncertain;
                return EventOutcome.Applied;
        }
    }

    public static string? ReadStationState(string? detail)
    {
        if (string.IsNullOrWhiteSpace(detail)) return null;
        var value = detail.Trim();
        if (value.StartsWith("stationState=", StringComparison.OrdinalIgnoreCase))
            value = value.Substring("stationState=".Length);
        value = value.Trim().ToLowerInvariant();
        return value is "ready" or "submitted" or "uncertain" or "none" ? value : null;
    }
}

public interface IJobStore
{
    string Kind { get; }
    Task InitializeAsync(CancellationToken ct);
    Task<StationRecord?> GetStationAsync(string stationId, CancellationToken ct);
    Task<StationRecord?> FindStationByDeviceAsync(string deviceId, CancellationToken ct);
    Task<IReadOnlyList<StationRecord>> ListStationsAsync(CancellationToken ct);
    Task SeedStationAsync(StationRecord station, CancellationToken ct);
    Task HeartbeatAsync(string stationId, string? engineVersion, bool legacyEnabled,
        IReadOnlyList<QueueRecord> queues, IReadOnlyList<TemplateRecord> templates, DateTimeOffset now, CancellationToken ct);
    Task PublishTemplateAsync(string stationId, TemplateRecord template, CancellationToken ct);
    Task RotateDeviceSecretAsync(string stationId, string secretHash, DateTimeOffset now, CancellationToken ct);
    Task SetStationEnabledAsync(string stationId, bool enabled, CancellationToken ct);
    Task<CreateJobResult> CreateJobAsync(PortalJob candidate, CancellationToken ct);
    Task<PortalJob?> GetJobAsync(string stationId, string jobId, CancellationToken ct);
    Task<IReadOnlyList<PortalJob>> ListJobsAsync(IReadOnlyCollection<string> sites, int limit, CancellationToken ct);
    Task<PortalJob?> ClaimAsync(string stationId, string? jobId, string claimToken, DateTimeOffset now,
        TimeSpan lease, CancellationToken ct);
    Task<PermitResult> AuthorizeAsync(string stationId, string jobId, string claimToken, DateTimeOffset now, CancellationToken ct);
    Task<EventResult> AppendEventAsync(string stationId, string jobId, string type, string source,
        string actor, string? detail, DateTimeOffset now, CancellationToken ct);
    Task<int> ExpireJobsAsync(DateTimeOffset now, CancellationToken ct);
    Task<IReadOnlyList<JobEvent>> ListEventsAsync(string stationId, string jobId, CancellationToken ct);
    Task<PreviewRequest> CreatePreviewAsync(PreviewRequest request, CancellationToken ct);
    Task<PreviewRequest?> GetPreviewAsync(string previewId, CancellationToken ct);
    Task<PreviewRequest?> TakeNextPreviewAsync(string stationId, DateTimeOffset now, CancellationToken ct);
    Task<bool> CompletePreviewAsync(string previewId, string stationId, byte[] png, string templateSha256,
        DateTimeOffset now, CancellationToken ct);
}

/// <summary>没有试验数据库时的本地持久存储：单进程、加锁、原子替换。用于模拟工位验收。</summary>
public sealed class FileJobStore : IJobStore
{
    private sealed class State
    {
        public Dictionary<string, StationRecord> Stations { get; set; } = new(StringComparer.Ordinal);
        public Dictionary<string, PortalJob> Jobs { get; set; } = new(StringComparer.Ordinal);
        public List<JobEvent> Events { get; set; } = new();
        public Dictionary<string, PreviewRequest> Previews { get; set; } = new(StringComparer.Ordinal);
    }

    private readonly string _directory;
    private readonly string _path;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private State _state = new();

    public FileJobStore(string directory)
    {
        _directory = Path.GetFullPath(directory);
        _path = Path.Combine(_directory, "portal-state.json");
    }

    public string Kind => "file";

    private static string Key(string stationId, string jobId) => stationId + "\u001f" + jobId;

    public async Task InitializeAsync(CancellationToken ct)
    {
        Directory.CreateDirectory(_directory);
        await _gate.WaitAsync(ct);
        try
        {
            if (File.Exists(_path))
            {
                var json = await File.ReadAllTextAsync(_path, ct);
                _state = JsonSerializer.Deserialize<State>(json, FileOptions) ?? new State();
                _state.Stations = new Dictionary<string, StationRecord>(_state.Stations, StringComparer.Ordinal);
                _state.Jobs = new Dictionary<string, PortalJob>(_state.Jobs, StringComparer.Ordinal);
                _state.Previews = new Dictionary<string, PreviewRequest>(_state.Previews, StringComparer.Ordinal);
            }
        }
        finally { _gate.Release(); }
    }

    private static readonly JsonSerializerOptions FileOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = null,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.Never,
    };

    private async Task SaveAsync(CancellationToken ct)
    {
        var json = JsonSerializer.Serialize(_state, FileOptions);
        var tmp = _path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        await File.WriteAllTextAsync(tmp, json, ct);
        File.Move(tmp, _path, true);
    }

    private static StationRecord Clone(StationRecord station) => new()
    {
        StationId = station.StationId,
        Name = station.Name,
        SiteId = station.SiteId,
        DeviceId = station.DeviceId,
        DeviceSecretHash = station.DeviceSecretHash,
        Enabled = station.Enabled,
        EngineVersion = station.EngineVersion,
        LegacyEnabled = station.LegacyEnabled,
        LastSeenAt = station.LastSeenAt,
        Queues = station.Queues.Select(q => new QueueRecord
        {
            PrinterKey = q.PrinterKey, PrinterName = q.PrinterName, Available = q.Available, UpdatedAt = q.UpdatedAt,
        }).ToList(),
        Templates = station.Templates.Select(t => new TemplateRecord
        {
            TemplateCode = t.TemplateCode, TemplateSha256 = t.TemplateSha256, Fields = new List<string>(t.Fields),
            PublishedAt = t.PublishedAt, PublishedBy = t.PublishedBy, RevokedAt = t.RevokedAt,
        }).ToList(),
    };

    private PortalJob Clone(PortalJob job) => JsonSerializer.Deserialize<PortalJob>(
        JsonSerializer.Serialize(job, FileOptions), FileOptions)!;

    public async Task<StationRecord?> GetStationAsync(string stationId, CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        try { return _state.Stations.TryGetValue(stationId, out var s) ? Clone(s) : null; }
        finally { _gate.Release(); }
    }

    public async Task<StationRecord?> FindStationByDeviceAsync(string deviceId, CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        try
        {
            var found = _state.Stations.Values.FirstOrDefault(s =>
                string.Equals(s.DeviceId, deviceId, StringComparison.Ordinal));
            return found == null ? null : Clone(found);
        }
        finally { _gate.Release(); }
    }

    public async Task<IReadOnlyList<StationRecord>> ListStationsAsync(CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        try { return _state.Stations.Values.Select(Clone).OrderBy(s => s.StationId, StringComparer.Ordinal).ToList(); }
        finally { _gate.Release(); }
    }

    public async Task SeedStationAsync(StationRecord station, CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        try
        {
            if (_state.Stations.ContainsKey(station.StationId)) return;
            _state.Stations[station.StationId] = Clone(station);
            await SaveAsync(ct);
        }
        finally { _gate.Release(); }
    }

    public async Task HeartbeatAsync(string stationId, string? engineVersion, bool legacyEnabled,
        IReadOnlyList<QueueRecord> queues, IReadOnlyList<TemplateRecord> templates, DateTimeOffset now,
        CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        try
        {
            if (!_state.Stations.TryGetValue(stationId, out var station)) return;
            station.LastSeenAt = now;
            station.EngineVersion = engineVersion;
            station.LegacyEnabled = legacyEnabled;
            station.Queues = queues.Select(q => new QueueRecord
            {
                PrinterKey = q.PrinterKey, PrinterName = q.PrinterName, Available = q.Available, UpdatedAt = now,
            }).ToList();
            // 站端上报的模板清单只更新哈希与字段，发布动作仍由管理员执行。
            foreach (var template in templates)
            {
                var current = station.Templates.FirstOrDefault(t =>
                    string.Equals(t.TemplateCode, template.TemplateCode, StringComparison.Ordinal));
                if (current == null)
                {
                    station.Templates.Add(new TemplateRecord
                    {
                        TemplateCode = template.TemplateCode,
                        TemplateSha256 = "",
                        Fields = new List<string>(template.Fields),
                        PublishedAt = DateTimeOffset.MinValue,
                        PublishedBy = "",
                    });
                }
                else current.Fields = new List<string>(template.Fields);
            }
            await SaveAsync(ct);
        }
        finally { _gate.Release(); }
    }

    public async Task PublishTemplateAsync(string stationId, TemplateRecord template, CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        try
        {
            if (!_state.Stations.TryGetValue(stationId, out var station)) return;
            var current = station.Templates.FirstOrDefault(t =>
                string.Equals(t.TemplateCode, template.TemplateCode, StringComparison.Ordinal));
            if (current == null) station.Templates.Add(template);
            else
            {
                current.TemplateSha256 = template.TemplateSha256;
                current.Fields = new List<string>(template.Fields);
                current.PublishedAt = template.PublishedAt;
                current.PublishedBy = template.PublishedBy;
                current.RevokedAt = template.RevokedAt;
            }
            await SaveAsync(ct);
        }
        finally { _gate.Release(); }
    }

    public async Task RotateDeviceSecretAsync(string stationId, string secretHash, DateTimeOffset now, CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        try
        {
            if (_state.Stations.TryGetValue(stationId, out var station)) station.DeviceSecretHash = secretHash;
            await SaveAsync(ct);
        }
        finally { _gate.Release(); }
    }

    public async Task SetStationEnabledAsync(string stationId, bool enabled, CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        try
        {
            if (_state.Stations.TryGetValue(stationId, out var station)) station.Enabled = enabled;
            await SaveAsync(ct);
        }
        finally { _gate.Release(); }
    }

    public async Task<CreateJobResult> CreateJobAsync(PortalJob candidate, CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        try
        {
            var existing = _state.Jobs.Values.FirstOrDefault(j =>
                j.StationId == candidate.StationId &&
                string.Equals(j.IdempotencyKey, candidate.IdempotencyKey, StringComparison.Ordinal));
            if (existing != null)
            {
                return existing.CanonicalFingerprint() == candidate.CanonicalFingerprint()
                    ? new CreateJobResult(CreateJobOutcome.Duplicate, Clone(existing))
                    : new CreateJobResult(CreateJobOutcome.Conflict, Clone(existing));
            }
            _state.Jobs[Key(candidate.StationId, candidate.JobId)] = Clone(candidate);
            _state.Events.Add(new JobEvent
            {
                StationId = candidate.StationId,
                JobId = candidate.JobId,
                Type = "created",
                Source = EventSources.Portal,
                Actor = candidate.SubmittedBy,
                Detail = candidate.SubmittedBy,
                At = candidate.CreatedAt,
            });
            await SaveAsync(ct);
            return new CreateJobResult(CreateJobOutcome.Created, Clone(candidate));
        }
        finally { _gate.Release(); }
    }

    public async Task<PortalJob?> GetJobAsync(string stationId, string jobId, CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        try
        {
            return _state.Jobs.TryGetValue(Key(stationId, jobId), out var job) ? Clone(job) : null;
        }
        finally { _gate.Release(); }
    }

    public async Task<IReadOnlyList<PortalJob>> ListJobsAsync(IReadOnlyCollection<string> sites, int limit,
        CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        try
        {
            return _state.Jobs.Values
                .Where(j => sites.Contains("*") || sites.Contains(j.SiteId))
                .OrderByDescending(j => j.CreatedAt)
                .Take(limit)
                .Select(Clone)
                .ToList();
        }
        finally { _gate.Release(); }
    }

    public async Task<PortalJob?> ClaimAsync(string stationId, string? jobId, string claimToken,
        DateTimeOffset now, TimeSpan lease, CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        try
        {
            var candidates = _state.Jobs.Values
                .Where(j => j.StationId == stationId)
                .Where(j => jobId == null || j.JobId == jobId)
                .OrderBy(j => j.CreatedAt)
                .ToList();
            foreach (var job in candidates)
            {
                if (job.ExpiresAt <= now) continue;
                if (job.State == PortalStates.Claimed && (job.ClaimExpiresAt == null || job.ClaimExpiresAt <= now))
                {
                    // 领取凭证过期但未取得执行授权：可以重新领取。
                }
                else if (job.State != PortalStates.Pending) continue;
                job.State = PortalStates.Claimed;
                job.ClaimToken = claimToken;
                job.ClaimExpiresAt = now + lease;
                job.LastEventAt = now;
                job.UpdatedAt = now;
                _state.Events.Add(new JobEvent
                {
                    StationId = stationId, JobId = job.JobId, Type = PortalEvents.Claimed,
                    Source = EventSources.Station, Actor = stationId,
                    Detail = "lease-until=" + job.ClaimExpiresAt, At = now,
                });
                await SaveAsync(ct);
                return Clone(job);
            }
            return null;
        }
        finally { _gate.Release(); }
    }

    public async Task<PermitResult> AuthorizeAsync(string stationId, string jobId, string claimToken,
        DateTimeOffset now, CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        try
        {
            if (!_state.Stations.TryGetValue(stationId, out var station))
                return new PermitResult(PermitOutcome.NotFound, null, "工位未登记。");
            if (!station.Enabled)
                return new PermitResult(PermitOutcome.StationDisabled, null, "工位凭据已撤销。");
            if (!_state.Jobs.TryGetValue(Key(stationId, jobId), out var job))
                return new PermitResult(PermitOutcome.NotFound, null, "本工位没有这个作业。");
            if (job.State == PortalStates.Authorized && job.PermitIssuedAt != null)
                return new PermitResult(PermitOutcome.AlreadyIssued, Clone(job), "同一作业已授权，沿用原授权。");
            if (job.ExpiresAt <= now ||
                (job.State == PortalStates.Expired) ||
                (job.State == PortalStates.Pending && job.ExpiresAt <= now))
            {
                if (job.State != PortalStates.Expired)
                {
                    job.State = PortalStates.Expired;
                    job.UpdatedAt = now;
                    job.LastEventAt = now;
                    _state.Events.Add(new JobEvent
                    {
                        StationId = stationId, JobId = jobId, Type = PortalEvents.Expired,
                        Source = EventSources.Portal, Actor = "service", Detail = "expired-before-permit", At = now,
                    });
                    await SaveAsync(ct);
                }
                return new PermitResult(PermitOutcome.Expired, Clone(job), "作业已过期，不能首次取得执行授权。");
            }
            if (job.State != PortalStates.Claimed)
                return new PermitResult(PermitOutcome.NotClaimed, Clone(job),
                    "执行授权只发给当前领取凭证，当前状态：" + PortalStates.Describe(job.State));
            if (job.ClaimExpiresAt == null || job.ClaimExpiresAt <= now ||
                !Hashing.FixedEquals(job.ClaimToken, claimToken))
                return new PermitResult(PermitOutcome.NotClaimed, Clone(job), "领取凭证已过期或不匹配。");
            job.State = PortalStates.Authorized;
            job.PermitIssuedAt = now;
            job.LastEventAt = now;
            job.UpdatedAt = now;
            _state.Events.Add(new JobEvent
            {
                StationId = stationId, JobId = jobId, Type = PortalEvents.Authorized,
                Source = EventSources.Station, Actor = stationId, Detail = "execution-permit", At = now,
            });
            await SaveAsync(ct);
            return new PermitResult(PermitOutcome.Issued, Clone(job), null);
        }
        finally { _gate.Release(); }
    }

    public async Task<EventResult> AppendEventAsync(string stationId, string jobId, string type, string source,
        string actor, string? detail, DateTimeOffset now, CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        try
        {
            if (!_state.Jobs.TryGetValue(Key(stationId, jobId), out var job))
                return new EventResult(EventOutcome.NotFound, null, "本工位没有这个作业。");
            var outcome = JobRules.Apply(job, type, source, actor, detail, now, out var message);
            if (outcome == EventOutcome.InvalidTransition)
                return new EventResult(outcome, Clone(job), message);
            if (outcome == EventOutcome.Applied)
            {
                job.LastEventAt = now;
                job.UpdatedAt = now;
                _state.Events.Add(new JobEvent
                {
                    StationId = stationId, JobId = jobId, Type = type, Source = source, Actor = actor,
                    Detail = detail, At = now,
                });
                await SaveAsync(ct);
            }
            return new EventResult(outcome, Clone(job), message);
        }
        finally { _gate.Release(); }
    }

    public async Task<int> ExpireJobsAsync(DateTimeOffset now, CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        try
        {
            var count = 0;
            foreach (var job in _state.Jobs.Values)
            {
                if ((job.State != PortalStates.Pending && job.State != PortalStates.Claimed) ||
                    job.ExpiresAt > now) continue;
                job.State = PortalStates.Expired;
                job.UpdatedAt = now;
                job.LastEventAt = now;
                _state.Events.Add(new JobEvent
                {
                    StationId = job.StationId, JobId = job.JobId, Type = PortalEvents.Expired,
                    Source = EventSources.Portal, Actor = "service", Detail = "expired", At = now,
                });
                count++;
            }
            if (count > 0) await SaveAsync(ct);
            return count;
        }
        finally { _gate.Release(); }
    }

    public async Task<IReadOnlyList<JobEvent>> ListEventsAsync(string stationId, string jobId, CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        try
        {
            return _state.Events
                .Where(e => e.StationId == stationId && e.JobId == jobId)
                .OrderBy(e => e.At)
                .Select(e => new JobEvent
                {
                    StationId = e.StationId, JobId = e.JobId, Type = e.Type, Source = e.Source,
                    Actor = e.Actor, Detail = e.Detail, At = e.At,
                })
                .ToList();
        }
        finally { _gate.Release(); }
    }

    public async Task<PreviewRequest> CreatePreviewAsync(PreviewRequest request, CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        try
        {
            _state.Previews[request.PreviewId] = request;
            await SaveAsync(ct);
            return request;
        }
        finally { _gate.Release(); }
    }

    public async Task<PreviewRequest?> GetPreviewAsync(string previewId, CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        try
        {
            if (!_state.Previews.TryGetValue(previewId, out var preview)) return null;
            if (preview.State == "pending" && preview.ExpiresAt <= DateTimeOffset.UtcNow)
                preview.State = "expired";
            return preview;
        }
        finally { _gate.Release(); }
    }

    public async Task<PreviewRequest?> TakeNextPreviewAsync(string stationId, DateTimeOffset now, CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        try
        {
            var preview = _state.Previews.Values
                .Where(p => p.StationId == stationId && p.State == "pending" && p.ExpiresAt > now)
                .OrderBy(p => p.CreatedAt)
                .FirstOrDefault();
            return preview;
        }
        finally { _gate.Release(); }
    }

    public async Task<bool> CompletePreviewAsync(string previewId, string stationId, byte[] png,
        string templateSha256, DateTimeOffset now, CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        try
        {
            if (!_state.Previews.TryGetValue(previewId, out var preview)) return false;
            if (preview.StationId != stationId) return false;
            preview.State = "ready";
            preview.Png = png;
            preview.TemplateSha256 = templateSha256;
            preview.CompletedAt = now;
            await SaveAsync(ct);
            return true;
        }
        finally { _gate.Release(); }
    }
}

/// <summary>试验/生产 PostgreSQL 存储。事务内分配作业与追加状态事件。</summary>
public sealed class PostgresJobStore : IJobStore
{
    private readonly string _connectionString;
    private readonly NpgsqlDataSource _source;

    private const string JobColumns =
        "station_id, job_id, idempotency_key, site_id, printer_key, template_code, template_sha256, " +
        "fields, copies, submitted_by, created_at, expires_at, state, claim_token, claim_expires_at, " +
        "permit_issued_at, queue_accepted_at, delivery_source, last_event_at, original_job_id, " +
        "reprint_reason, updated_at";

    public PostgresJobStore(string connectionString)
    {
        _connectionString = connectionString;
        _source = NpgsqlDataSource.Create(connectionString);
    }

    public string Kind => "postgres";

    public async Task InitializeAsync(CancellationToken ct)
    {
        var scriptPath = Path.Combine(AppContext.BaseDirectory, "Database", "001_initial.sql");
        if (!File.Exists(scriptPath))
            throw new FileNotFoundException("找不到建库脚本 Database/001_initial.sql。", scriptPath);
        var script = await File.ReadAllTextAsync(scriptPath, ct);
        await using var command = _source.CreateCommand(script);
        await command.ExecuteNonQueryAsync(ct);
    }

    private async Task<NpgsqlConnection> OpenAsync(CancellationToken ct)
    {
        var connection = await _source.OpenConnectionAsync(ct);
        return connection;
    }

    public async Task<StationRecord?> GetStationAsync(string stationId, CancellationToken ct)
    {
        await using var connection = await OpenAsync(ct);
        return await ReadStationAsync(connection, null, "where station_id = @id",
            new() { ["id"] = stationId }, ct);
    }

    public async Task<StationRecord?> FindStationByDeviceAsync(string deviceId, CancellationToken ct)
    {
        await using var connection = await OpenAsync(ct);
        return await ReadStationAsync(connection, null, "where device_id = @id",
            new() { ["id"] = deviceId }, ct);
    }

    public async Task<IReadOnlyList<StationRecord>> ListStationsAsync(CancellationToken ct)
    {
        var result = new List<StationRecord>();
        await using var connection = await OpenAsync(ct);
        await using var command = connection.CreateCommand();
        command.CommandText = "select station_id from stations order by station_id";
        await using var reader = await command.ExecuteReaderAsync(ct);
        var ids = new List<string>();
        while (await reader.ReadAsync(ct)) ids.Add(reader.GetString(0));
        await reader.DisposeAsync();
        foreach (var id in ids)
        {
            var station = await ReadStationAsync(connection, null, "where station_id = @id",
                new() { ["id"] = id }, ct);
            if (station != null) result.Add(station);
        }
        return result;
    }

    private async Task<StationRecord?> ReadStationAsync(NpgsqlConnection connection, NpgsqlTransaction? tx,
        string filter, Dictionary<string, object> parameters, CancellationToken ct)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = tx;
        command.CommandText =
            "select station_id, name, site_id, device_id, device_secret_hash, enabled, engine_version, " +
            "legacy_enabled, last_seen_at, created_at from stations " + filter;
        foreach (var pair in parameters) command.Parameters.AddWithValue(pair.Key, pair.Value);
        StationRecord? station = null;
        await using (var reader = await command.ExecuteReaderAsync(ct))
        {
            if (await reader.ReadAsync(ct))
            {
                station = new StationRecord
                {
                    StationId = reader.GetString(0),
                    Name = reader.GetString(1),
                    SiteId = reader.GetString(2),
                    DeviceId = reader.GetString(3),
                    DeviceSecretHash = reader.GetString(4),
                    Enabled = reader.GetBoolean(5),
                    EngineVersion = reader.IsDBNull(6) ? null : reader.GetString(6),
                    LegacyEnabled = reader.GetBoolean(7),
                    LastSeenAt = reader.IsDBNull(8) ? null : reader.GetFieldValue<DateTimeOffset>(8),
                };
            }
        }
        if (station == null) return null;
        station.Queues = await ReadQueuesAsync(connection, tx, station.StationId, ct);
        station.Templates = await ReadTemplatesAsync(connection, tx, station.StationId, ct);
        return station;
    }

    private static async Task<List<QueueRecord>> ReadQueuesAsync(NpgsqlConnection connection,
        NpgsqlTransaction? tx, string stationId, CancellationToken ct)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = tx;
        command.CommandText =
            "select printer_key, printer_name, available, updated_at from station_queues " +
            "where station_id = @id order by printer_key";
        command.Parameters.AddWithValue("id", stationId);
        var list = new List<QueueRecord>();
        await using var reader = await command.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            list.Add(new QueueRecord
            {
                PrinterKey = reader.GetString(0),
                PrinterName = reader.GetString(1),
                Available = reader.GetBoolean(2),
                UpdatedAt = reader.GetFieldValue<DateTimeOffset>(3),
            });
        }
        return list;
    }

    private static async Task<List<TemplateRecord>> ReadTemplatesAsync(NpgsqlConnection connection,
        NpgsqlTransaction? tx, string stationId, CancellationToken ct)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = tx;
        command.CommandText =
            "select template_code, template_sha256, fields, published_at, published_by, revoked_at " +
            "from station_templates where station_id = @id order by template_code";
        command.Parameters.AddWithValue("id", stationId);
        var list = new List<TemplateRecord>();
        await using var reader = await command.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            list.Add(new TemplateRecord
            {
                TemplateCode = reader.GetString(0),
                TemplateSha256 = reader.GetString(1),
                Fields = JsonSerializer.Deserialize<List<string>>(reader.GetString(2)) ?? new List<string>(),
                PublishedAt = reader.GetFieldValue<DateTimeOffset>(3),
                PublishedBy = reader.GetString(4),
                RevokedAt = reader.IsDBNull(5) ? null : reader.GetFieldValue<DateTimeOffset>(5),
            });
        }
        return list;
    }

    public async Task SeedStationAsync(StationRecord station, CancellationToken ct)
    {
        await using var connection = await OpenAsync(ct);
        await using var command = connection.CreateCommand();
        command.CommandText =
            "insert into stations (station_id, name, site_id, device_id, device_secret_hash, enabled, legacy_enabled) " +
            "values (@id, @name, @site, @device, @hash, @enabled, @legacy) on conflict (station_id) do nothing";
        command.Parameters.AddWithValue("id", station.StationId);
        command.Parameters.AddWithValue("name", station.Name);
        command.Parameters.AddWithValue("site", station.SiteId);
        command.Parameters.AddWithValue("device", station.DeviceId);
        command.Parameters.AddWithValue("hash", station.DeviceSecretHash);
        command.Parameters.AddWithValue("enabled", station.Enabled);
        command.Parameters.AddWithValue("legacy", station.LegacyEnabled);
        await command.ExecuteNonQueryAsync(ct);
    }

    public async Task HeartbeatAsync(string stationId, string? engineVersion, bool legacyEnabled,
        IReadOnlyList<QueueRecord> queues, IReadOnlyList<TemplateRecord> templates, DateTimeOffset now,
        CancellationToken ct)
    {
        await using var connection = await OpenAsync(ct);
        await using var tx = await connection.BeginTransactionAsync(ct);
        await using (var command = connection.CreateCommand())
        {
            command.Transaction = tx;
            command.CommandText =
                "update stations set last_seen_at = @now, engine_version = @engine, legacy_enabled = @legacy " +
                "where station_id = @id";
            command.Parameters.AddWithValue("now", now);
            command.Parameters.AddWithValue("engine", (object?)engineVersion ?? DBNull.Value);
            command.Parameters.AddWithValue("legacy", legacyEnabled);
            command.Parameters.AddWithValue("id", stationId);
            await command.ExecuteNonQueryAsync(ct);
        }
        await using (var command = connection.CreateCommand())
        {
            command.Transaction = tx;
            command.CommandText = "delete from station_queues where station_id = @id";
            command.Parameters.AddWithValue("id", stationId);
            await command.ExecuteNonQueryAsync(ct);
        }
        foreach (var queue in queues)
        {
            await using var command = connection.CreateCommand();
            command.Transaction = tx;
            command.CommandText =
                "insert into station_queues (station_id, printer_key, printer_name, available, updated_at) " +
                "values (@id, @key, @name, @available, @now)";
            command.Parameters.AddWithValue("id", stationId);
            command.Parameters.AddWithValue("key", queue.PrinterKey);
            command.Parameters.AddWithValue("name", queue.PrinterName);
            command.Parameters.AddWithValue("available", queue.Available);
            command.Parameters.AddWithValue("now", now);
            await command.ExecuteNonQueryAsync(ct);
        }
        await tx.CommitAsync(ct);
    }

    public async Task PublishTemplateAsync(string stationId, TemplateRecord template, CancellationToken ct)
    {
        await using var connection = await OpenAsync(ct);
        await using var command = connection.CreateCommand();
        command.CommandText =
            "insert into station_templates (station_id, template_code, template_sha256, fields, published_at, published_by, revoked_at) " +
            "values (@id, @code, @sha, @fields, @at, @by, @revoked) " +
            "on conflict (station_id, template_code) do update set template_sha256 = excluded.template_sha256, " +
            "fields = excluded.fields, published_at = excluded.published_at, " +
            "published_by = excluded.published_by, revoked_at = excluded.revoked_at";
        command.Parameters.AddWithValue("id", stationId);
        command.Parameters.AddWithValue("code", template.TemplateCode);
        command.Parameters.AddWithValue("sha", template.TemplateSha256);
        command.Parameters.Add(new NpgsqlParameter("fields", NpgsqlDbType.Jsonb)
        {
            Value = JsonSerializer.Serialize(template.Fields),
        });
        command.Parameters.AddWithValue("at", template.PublishedAt);
        command.Parameters.AddWithValue("by", template.PublishedBy);
        command.Parameters.AddWithValue("revoked", (object?)template.RevokedAt ?? DBNull.Value);
        await command.ExecuteNonQueryAsync(ct);
    }

    public async Task RotateDeviceSecretAsync(string stationId, string secretHash, DateTimeOffset now,
        CancellationToken ct)
    {
        await using var connection = await OpenAsync(ct);
        await using var command = connection.CreateCommand();
        command.CommandText = "update stations set device_secret_hash = @hash where station_id = @id";
        command.Parameters.AddWithValue("hash", secretHash);
        command.Parameters.AddWithValue("id", stationId);
        await command.ExecuteNonQueryAsync(ct);
    }

    public async Task SetStationEnabledAsync(string stationId, bool enabled, CancellationToken ct)
    {
        await using var connection = await OpenAsync(ct);
        await using var command = connection.CreateCommand();
        command.CommandText = "update stations set enabled = @enabled where station_id = @id";
        command.Parameters.AddWithValue("enabled", enabled);
        command.Parameters.AddWithValue("id", stationId);
        await command.ExecuteNonQueryAsync(ct);
    }

    public async Task<CreateJobResult> CreateJobAsync(PortalJob candidate, CancellationToken ct)
    {
        await using var connection = await OpenAsync(ct);
        await using var tx = await connection.BeginTransactionAsync(ct);
        var inserted = new List<PortalJob>();
        await using (var command = connection.CreateCommand())
        {
            command.Transaction = tx;
            command.CommandText =
                "insert into jobs (station_id, job_id, idempotency_key, site_id, printer_key, template_code, " +
                "template_sha256, fields, copies, submitted_by, created_at, expires_at, state, last_event_at, " +
                "original_job_id, reprint_reason, updated_at) values (@station, @job, @key, @site, @printer, " +
                "@code, @sha, @fields, @copies, @by, @created, @expires, 'pending', @created, @orig, @reason, @created) " +
                "on conflict (station_id, idempotency_key) do nothing returning " + JobColumns;
            command.Parameters.AddWithValue("station", candidate.StationId);
            command.Parameters.AddWithValue("job", candidate.JobId);
            command.Parameters.AddWithValue("key", candidate.IdempotencyKey);
            command.Parameters.AddWithValue("site", candidate.SiteId);
            command.Parameters.AddWithValue("printer", candidate.PrinterKey);
            command.Parameters.AddWithValue("code", candidate.TemplateCode);
            command.Parameters.AddWithValue("sha", candidate.TemplateSha256);
            command.Parameters.Add(new NpgsqlParameter("fields", NpgsqlDbType.Jsonb)
            {
                Value = JsonFields.Serialize(candidate.Fields),
            });
            command.Parameters.AddWithValue("copies", candidate.Copies);
            command.Parameters.AddWithValue("by", candidate.SubmittedBy);
            command.Parameters.AddWithValue("created", candidate.CreatedAt);
            command.Parameters.AddWithValue("expires", candidate.ExpiresAt);
            command.Parameters.AddWithValue("orig", (object?)candidate.OriginalJobId ?? DBNull.Value);
            command.Parameters.AddWithValue("reason", (object?)candidate.ReprintReason ?? DBNull.Value);
            await using var reader = await command.ExecuteReaderAsync(ct);
            if (await reader.ReadAsync(ct)) inserted.Add(MapJob(reader));
        }
        if (inserted.Count == 1)
        {
            await AppendCreatedEventAsync(connection, tx, inserted[0], ct);
            await tx.CommitAsync(ct);
            return new CreateJobResult(CreateJobOutcome.Created, inserted[0]);
        }
        var existing = await ReadJobAsync(connection, tx, candidate.StationId, null, candidate.IdempotencyKey, ct);
        await tx.CommitAsync(ct);
        if (existing == null) return new CreateJobResult(CreateJobOutcome.Conflict, null);
        return existing.CanonicalFingerprint() == candidate.CanonicalFingerprint()
            ? new CreateJobResult(CreateJobOutcome.Duplicate, existing)
            : new CreateJobResult(CreateJobOutcome.Conflict, existing);
    }

    private static async Task AppendCreatedEventAsync(NpgsqlConnection connection, NpgsqlTransaction tx,
        PortalJob job, CancellationToken ct)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = tx;
        command.CommandText =
            "insert into job_events (station_id, job_id, type, source, actor, detail, at) " +
            "values (@station, @job, 'created', @source, @actor, @detail, @at)";
        command.Parameters.AddWithValue("station", job.StationId);
        command.Parameters.AddWithValue("job", job.JobId);
        command.Parameters.AddWithValue("source", EventSources.Portal);
        command.Parameters.AddWithValue("actor", job.SubmittedBy);
        command.Parameters.AddWithValue("detail", job.SubmittedBy);
        command.Parameters.AddWithValue("at", job.CreatedAt);
        await command.ExecuteNonQueryAsync(ct);
    }

    public async Task<PortalJob?> GetJobAsync(string stationId, string jobId, CancellationToken ct)
    {
        await using var connection = await OpenAsync(ct);
        return await ReadJobAsync(connection, null, stationId, jobId, null, ct);
    }

    private static async Task<PortalJob?> ReadJobAsync(NpgsqlConnection connection, NpgsqlTransaction? tx,
        string stationId, string? jobId, string? idempotencyKey, CancellationToken ct)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = tx;
        command.CommandText = "select " + JobColumns + " from jobs where station_id = @station and " +
                              (jobId != null ? "job_id = @job" : "idempotency_key = @key") +
                              " for update";
        if (tx == null) command.CommandText = command.CommandText.Replace(" for update", "");
        command.Parameters.AddWithValue("station", stationId);
        command.Parameters.AddWithValue("job", (object?)jobId ?? DBNull.Value);
        command.Parameters.AddWithValue("key", (object?)idempotencyKey ?? DBNull.Value);
        await using var reader = await command.ExecuteReaderAsync(ct);
        return await reader.ReadAsync(ct) ? MapJob(reader) : null;
    }

    private static PortalJob MapJob(NpgsqlDataReader reader) => new()
    {
        StationId = reader.GetString(0),
        JobId = reader.GetString(1),
        IdempotencyKey = reader.GetString(2),
        SiteId = reader.GetString(3),
        PrinterKey = reader.GetString(4),
        TemplateCode = reader.GetString(5),
        TemplateSha256 = reader.GetString(6),
        Fields = JsonFields.Parse(reader.GetString(7)),
        Copies = reader.GetInt32(8),
        SubmittedBy = reader.GetString(9),
        CreatedAt = reader.GetFieldValue<DateTimeOffset>(10),
        ExpiresAt = reader.GetFieldValue<DateTimeOffset>(11),
        State = reader.GetString(12),
        ClaimToken = reader.IsDBNull(13) ? null : reader.GetString(13),
        ClaimExpiresAt = reader.IsDBNull(14) ? null : reader.GetFieldValue<DateTimeOffset>(14),
        PermitIssuedAt = reader.IsDBNull(15) ? null : reader.GetFieldValue<DateTimeOffset>(15),
        QueueAcceptedAt = reader.IsDBNull(16) ? null : reader.GetFieldValue<DateTimeOffset>(16),
        DeliverySource = reader.IsDBNull(17) ? null : reader.GetString(17),
        LastEventAt = reader.GetFieldValue<DateTimeOffset>(18),
        OriginalJobId = reader.IsDBNull(19) ? null : reader.GetString(19),
        ReprintReason = reader.IsDBNull(20) ? null : reader.GetString(20),
        UpdatedAt = reader.GetFieldValue<DateTimeOffset>(21),
    };

    public async Task<IReadOnlyList<PortalJob>> ListJobsAsync(IReadOnlyCollection<string> sites, int limit,
        CancellationToken ct)
    {
        await using var connection = await OpenAsync(ct);
        await using var command = connection.CreateCommand();
        command.CommandText = "select " + JobColumns + " from jobs where (@all or site_id = any(@sites)) " +
                              "order by created_at desc limit @limit";
        command.Parameters.AddWithValue("all", sites.Contains("*"));
        command.Parameters.AddWithValue("sites", sites.ToArray());
        command.Parameters.AddWithValue("limit", limit);
        var list = new List<PortalJob>();
        await using var reader = await command.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct)) list.Add(MapJob(reader));
        return list;
    }

    public async Task<PortalJob?> ClaimAsync(string stationId, string? jobId, string claimToken,
        DateTimeOffset now, TimeSpan lease, CancellationToken ct)
    {
        await using var connection = await OpenAsync(ct);
        await using var tx = await connection.BeginTransactionAsync(ct);
        var candidate = new List<(string JobId, PortalJob? Job)>();
        await using (var command = connection.CreateCommand())
        {
            command.Transaction = tx;
            command.CommandText = "select " + JobColumns + " from jobs where station_id = @station " +
                                  "and (job_id = @job or @job is null) and expires_at > @now " +
                                  "and (state = 'pending' or (state = 'claimed' and " +
                                  "(claim_expires_at is null or claim_expires_at <= @now))) " +
                                  "order by created_at limit 1 for update skip locked";
            command.Parameters.AddWithValue("station", stationId);
            command.Parameters.AddWithValue("job", (object?)jobId ?? DBNull.Value);
            command.Parameters.AddWithValue("now", now);
            await using var reader = await command.ExecuteReaderAsync(ct);
            if (await reader.ReadAsync(ct)) candidate.Add((reader.GetString(1), MapJob(reader)));
        }
        if (candidate.Count == 0)
        {
            await tx.CommitAsync(ct);
            return null;
        }
        var job = candidate[0].Job!;
        await using (var command = connection.CreateCommand())
        {
            command.Transaction = tx;
            command.CommandText = "update jobs set state = 'claimed', claim_token = @token, " +
                                  "claim_expires_at = @until, last_event_at = @now, updated_at = @now " +
                                  "where station_id = @station and job_id = @job";
            command.Parameters.AddWithValue("token", claimToken);
            command.Parameters.AddWithValue("until", now + lease);
            command.Parameters.AddWithValue("now", now);
            command.Parameters.AddWithValue("station", stationId);
            command.Parameters.AddWithValue("job", job.JobId);
            await command.ExecuteNonQueryAsync(ct);
        }
        await AppendEventRowsAsync(connection, tx, stationId, job.JobId, PortalEvents.Claimed,
            EventSources.Station, stationId, "lease-until=" + (now + lease), now, ct);
        await tx.CommitAsync(ct);
        job.State = PortalStates.Claimed;
        job.ClaimToken = claimToken;
        job.ClaimExpiresAt = now + lease;
        job.LastEventAt = now;
        job.UpdatedAt = now;
        return job;
    }

    private static async Task AppendEventRowsAsync(NpgsqlConnection connection, NpgsqlTransaction tx,
        string stationId, string jobId, string type, string source, string actor, string? detail,
        DateTimeOffset at, CancellationToken ct)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = tx;
        command.CommandText =
            "insert into job_events (station_id, job_id, type, source, actor, detail, at) " +
            "values (@station, @job, @type, @source, @actor, @detail, @at)";
        command.Parameters.AddWithValue("station", stationId);
        command.Parameters.AddWithValue("job", jobId);
        command.Parameters.AddWithValue("type", type);
        command.Parameters.AddWithValue("source", source);
        command.Parameters.AddWithValue("actor", actor);
        command.Parameters.AddWithValue("detail", (object?)detail ?? DBNull.Value);
        command.Parameters.AddWithValue("at", at);
        await command.ExecuteNonQueryAsync(ct);
    }

    public async Task<PermitResult> AuthorizeAsync(string stationId, string jobId, string claimToken,
        DateTimeOffset now, CancellationToken ct)
    {
        await using var connection = await OpenAsync(ct);
        await using var tx = await connection.BeginTransactionAsync(ct);
        var station = await ReadStationAsync(connection, tx, "where station_id = @id",
            new() { ["id"] = stationId }, ct);
        if (station == null)
        {
            await tx.RollbackAsync(ct);
            return new PermitResult(PermitOutcome.NotFound, null, "工位未登记。");
        }
        if (!station.Enabled)
        {
            await tx.RollbackAsync(ct);
            return new PermitResult(PermitOutcome.StationDisabled, null, "工位凭据已撤销。");
        }
        var job = await ReadJobAsync(connection, tx, stationId, jobId, null, ct);
        if (job == null)
        {
            await tx.RollbackAsync(ct);
            return new PermitResult(PermitOutcome.NotFound, null, "本工位没有这个作业。");
        }
        if (job.State == PortalStates.Authorized && job.PermitIssuedAt != null)
        {
            await tx.RollbackAsync(ct);
            return new PermitResult(PermitOutcome.AlreadyIssued, job, "同一作业已授权，沿用原授权。");
        }
        if (job.State == PortalStates.Expired || job.ExpiresAt <= now)
        {
            await using (var command = connection.CreateCommand())
            {
                command.Transaction = tx;
                command.CommandText =
                    "update jobs set state = 'expired', updated_at = @now, last_event_at = @now " +
                    "where station_id = @station and job_id = @job and state <> 'authorized'";
                command.Parameters.AddWithValue("now", now);
                command.Parameters.AddWithValue("station", stationId);
                command.Parameters.AddWithValue("job", jobId);
                await command.ExecuteNonQueryAsync(ct);
            }
            await AppendEventRowsAsync(connection, tx, stationId, jobId, PortalEvents.Expired,
                EventSources.Portal, "service", "expired-before-permit", now, ct);
            await tx.CommitAsync(ct);
            job.State = PortalStates.Expired;
            return new PermitResult(PermitOutcome.Expired, job, "作业已过期，不能首次取得执行授权。");
        }
        if (job.State != PortalStates.Claimed || job.ClaimExpiresAt == null || job.ClaimExpiresAt <= now ||
            !Hashing.FixedEquals(job.ClaimToken, claimToken))
        {
            await tx.RollbackAsync(ct);
            return new PermitResult(PermitOutcome.NotClaimed, job,
                "执行授权只发给有效的领取凭证，当前状态：" + PortalStates.Describe(job.State));
        }
        await using (var command = connection.CreateCommand())
        {
            command.Transaction = tx;
            command.CommandText = "update jobs set state = 'authorized', permit_issued_at = @now, " +
                                  "last_event_at = @now, updated_at = @now " +
                                  "where station_id = @station and job_id = @job and state = 'claimed'";
            command.Parameters.AddWithValue("now", now);
            command.Parameters.AddWithValue("station", stationId);
            command.Parameters.AddWithValue("job", jobId);
            if (await command.ExecuteNonQueryAsync(ct) != 1)
            {
                await tx.RollbackAsync(ct);
                return new PermitResult(PermitOutcome.NotClaimed, job, "领取凭证已失效。");
            }
        }
        await AppendEventRowsAsync(connection, tx, stationId, jobId, PortalEvents.Authorized,
            EventSources.Station, stationId, "execution-permit", now, ct);
        await tx.CommitAsync(ct);
        job.State = PortalStates.Authorized;
        job.PermitIssuedAt = now;
        job.LastEventAt = now;
        job.UpdatedAt = now;
        return new PermitResult(PermitOutcome.Issued, job, null);
    }

    public async Task<EventResult> AppendEventAsync(string stationId, string jobId, string type, string source,
        string actor, string? detail, DateTimeOffset now, CancellationToken ct)
    {
        await using var connection = await OpenAsync(ct);
        await using var tx = await connection.BeginTransactionAsync(ct);
        var job = await ReadJobAsync(connection, tx, stationId, jobId, null, ct);
        if (job == null)
        {
            await tx.RollbackAsync(ct);
            return new EventResult(EventOutcome.NotFound, null, "本工位没有这个作业。");
        }
        var outcome = JobRules.Apply(job, type, source, actor, detail, now, out var message);
        if (outcome == EventOutcome.InvalidTransition)
        {
            await tx.RollbackAsync(ct);
            return new EventResult(outcome, job, message);
        }
        if (outcome == EventOutcome.Duplicate)
        {
            await tx.RollbackAsync(ct);
            return new EventResult(outcome, job, message);
        }
        await using (var command = connection.CreateCommand())
        {
            command.Transaction = tx;
            command.CommandText =
                "update jobs set state = @state, queue_accepted_at = @queue, delivery_source = @delivery, " +
                "claim_token = @claim, claim_expires_at = @claimUntil, permit_issued_at = @permit, " +
                "last_event_at = @now, updated_at = @now where station_id = @station and job_id = @job";
            command.Parameters.AddWithValue("state", job.State);
            command.Parameters.AddWithValue("queue", (object?)job.QueueAcceptedAt ?? DBNull.Value);
            command.Parameters.AddWithValue("delivery", (object?)job.DeliverySource ?? DBNull.Value);
            command.Parameters.AddWithValue("claim", (object?)job.ClaimToken ?? DBNull.Value);
            command.Parameters.AddWithValue("claimUntil", (object?)job.ClaimExpiresAt ?? DBNull.Value);
            command.Parameters.AddWithValue("permit", (object?)job.PermitIssuedAt ?? DBNull.Value);
            command.Parameters.AddWithValue("now", now);
            command.Parameters.AddWithValue("station", stationId);
            command.Parameters.AddWithValue("job", jobId);
            await command.ExecuteNonQueryAsync(ct);
        }
        await AppendEventRowsAsync(connection, tx, stationId, jobId, type, source, actor, detail, now, ct);
        await tx.CommitAsync(ct);
        job.LastEventAt = now;
        job.UpdatedAt = now;
        return new EventResult(EventOutcome.Applied, job, null);
    }

    public async Task<int> ExpireJobsAsync(DateTimeOffset now, CancellationToken ct)
    {
        await using var connection = await OpenAsync(ct);
        await using var tx = await connection.BeginTransactionAsync(ct);
        var ids = new List<string>();
        await using (var command = connection.CreateCommand())
        {
            command.Transaction = tx;
            command.CommandText =
                "update jobs set state = 'expired', last_event_at = @now, updated_at = @now " +
                "where state in ('pending','claimed') and expires_at <= @now " +
                "returning station_id, job_id";
            command.Parameters.AddWithValue("now", now);
            await using var reader = await command.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct)) ids.Add(reader.GetString(0) + "\u001f" + reader.GetString(1));
        }
        foreach (var id in ids)
        {
            var parts = id.Split('\u001f');
            await AppendEventRowsAsync(connection, tx, parts[0], parts[1], PortalEvents.Expired,
                EventSources.Portal, "service", "expired", now, ct);
        }
        await tx.CommitAsync(ct);
        return ids.Count;
    }

    public async Task<IReadOnlyList<JobEvent>> ListEventsAsync(string stationId, string jobId, CancellationToken ct)
    {
        await using var connection = await OpenAsync(ct);
        await using var command = connection.CreateCommand();
        command.CommandText =
            "select station_id, job_id, type, source, actor, detail, at from job_events " +
            "where station_id = @station and job_id = @job order by at, event_id";
        command.Parameters.AddWithValue("station", stationId);
        command.Parameters.AddWithValue("job", jobId);
        var list = new List<JobEvent>();
        await using var reader = await command.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            list.Add(new JobEvent
            {
                StationId = reader.GetString(0),
                JobId = reader.GetString(1),
                Type = reader.GetString(2),
                Source = reader.GetString(3),
                Actor = reader.GetString(4),
                Detail = reader.IsDBNull(5) ? null : reader.GetString(5),
                At = reader.GetFieldValue<DateTimeOffset>(6),
            });
        }
        return list;
    }

    public async Task<PreviewRequest> CreatePreviewAsync(PreviewRequest request, CancellationToken ct)
    {
        await using var connection = await OpenAsync(ct);
        await using var command = connection.CreateCommand();
        command.CommandText =
            "insert into preview_requests (preview_id, station_id, printer_key, template_code, fields, copies, state, " +
            "created_at, expires_at) values (@id, @station, @printer, @code, @fields, @copies, 'pending', @created, @expires)";
        command.Parameters.AddWithValue("id", request.PreviewId);
        command.Parameters.AddWithValue("station", request.StationId);
        command.Parameters.AddWithValue("printer", request.PrinterKey);
        command.Parameters.AddWithValue("code", request.TemplateCode);
        command.Parameters.Add(new NpgsqlParameter("fields", NpgsqlDbType.Jsonb)
        {
            Value = JsonFields.Serialize(request.Fields),
        });
        command.Parameters.AddWithValue("copies", request.Copies);
        command.Parameters.AddWithValue("created", request.CreatedAt);
        command.Parameters.AddWithValue("expires", request.ExpiresAt);
        await command.ExecuteNonQueryAsync(ct);
        return request;
    }

    public async Task<PreviewRequest?> GetPreviewAsync(string previewId, CancellationToken ct)
    {
        await using var connection = await OpenAsync(ct);
        return await ReadPreviewAsync(connection, "where preview_id = @id",
            new() { ["id"] = previewId }, ct);
    }

    private static async Task<PreviewRequest?> ReadPreviewAsync(NpgsqlConnection connection, string filter,
        Dictionary<string, object> parameters, CancellationToken ct)
    {
        await using var command = connection.CreateCommand();
        command.CommandText =
            "select preview_id, station_id, printer_key, template_code, fields, copies, state, template_sha256, png, " +
            "created_at, expires_at, completed_at from preview_requests " + filter;
        foreach (var pair in parameters) command.Parameters.AddWithValue(pair.Key, pair.Value);
        await using var reader = await command.ExecuteReaderAsync(ct);
        if (!await reader.ReadAsync(ct)) return null;
        return new PreviewRequest
        {
            PreviewId = reader.GetString(0),
            StationId = reader.GetString(1),
            PrinterKey = reader.GetString(2),
            TemplateCode = reader.GetString(3),
            Fields = JsonFields.Parse(reader.GetString(4)),
            Copies = reader.GetInt32(5),
            State = reader.GetString(6),
            TemplateSha256 = reader.IsDBNull(7) ? null : reader.GetString(7),
            Png = reader.IsDBNull(8) ? null : (byte[])reader.GetValue(8),
            CreatedAt = reader.GetFieldValue<DateTimeOffset>(9),
            ExpiresAt = reader.GetFieldValue<DateTimeOffset>(10),
            CompletedAt = reader.IsDBNull(11) ? null : reader.GetFieldValue<DateTimeOffset>(11),
        };
    }

    public async Task<PreviewRequest?> TakeNextPreviewAsync(string stationId, DateTimeOffset now, CancellationToken ct)
    {
        await using var connection = await OpenAsync(ct);
        await using var command = connection.CreateCommand();
        command.CommandText =
            "update preview_requests set state = 'pending' where preview_id = (" +
            "select preview_id from preview_requests where station_id = @station and state = 'pending' " +
            "and expires_at > @now order by created_at limit 1) returning preview_id";
        command.Parameters.AddWithValue("station", stationId);
        command.Parameters.AddWithValue("now", now);
        var id = await command.ExecuteScalarAsync(ct) as string;
        if (id == null) return null;
        return await ReadPreviewAsync(connection, "where preview_id = @id", new() { ["id"] = id }, ct);
    }

    public async Task<bool> CompletePreviewAsync(string previewId, string stationId, byte[] png,
        string templateSha256, DateTimeOffset now, CancellationToken ct)
    {
        await using var connection = await OpenAsync(ct);
        await using var command = connection.CreateCommand();
        command.CommandText =
            "update preview_requests set state = 'ready', png = @png, template_sha256 = @sha, completed_at = @now " +
            "where preview_id = @id and station_id = @station";
        command.Parameters.AddWithValue("png", png);
        command.Parameters.AddWithValue("sha", templateSha256);
        command.Parameters.AddWithValue("now", now);
        command.Parameters.AddWithValue("id", previewId);
        command.Parameters.AddWithValue("station", stationId);
        return await command.ExecuteNonQueryAsync(ct) == 1;
    }
}

