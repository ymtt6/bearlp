using System.Text.Json;

namespace bearlp.Connector;

public static class DispatchStates
{
    public const string Claimed = "claimed";           // 已领取，还没有执行授权
    public const string Authorized = "authorized";     // 已取得执行授权，可以提交驱动
    public const string Submitting = "submitting";     // 正在提交驱动（崩溃点在这里必须对账）
    public const string Submitted = "submitted";       // 站端报告 Windows 队列已接收
    public const string Failed = "failed";             // 站端在入队前拒绝
    public const string ManualReview = "manual-review";// 结果不明，必须人工核对
    public const string Released = "released";         // 对账确认未进入队列，已退回待发
    public const string Unauthorized = "unauthorized";  // 服务端没发执行授权
    public const string Reconciled = "reconciled";     // 服务端已终结（设备回执或现场确认）
}

/// <summary>连接器本地派发记录：先写本地状态再执行，崩溃后据此按原 ID 对账。</summary>
public sealed class DispatchRecord
{
    public string JobId { get; set; } = "";
    public string StationId { get; set; } = "";
    public string PrinterKey { get; set; } = "";
    public string TemplateCode { get; set; } = "";
    public string TemplateSha256 { get; set; } = "";
    public int Copies { get; set; } = 1;
    public string State { get; set; } = DispatchStates.Claimed;
    public string? LastError { get; set; }
    public DateTimeOffset ClaimedAt { get; set; }
    public DateTimeOffset? PermitIssuedAt { get; set; }
    public DateTimeOffset? SubmittedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public int Attempts { get; set; }
}

public sealed class DispatchStore
{
    private readonly string _directory;
    private readonly SemaphoreSlim _gate = new(1, 1);

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
    };

    public DispatchStore(string directory)
    {
        _directory = Path.GetFullPath(directory);
    }

    public string Directory_ => _directory;

    private string PathFor(string jobId)
    {
        var safe = new string(jobId.Where(c => char.IsLetterOrDigit(c) || c is '-' or '_').ToArray());
        if (safe.Length == 0) safe = "unknown";
        return Path.Combine(_directory, safe + ".json");
    }

    public async Task InitializeAsync(CancellationToken ct)
    {
        Directory.CreateDirectory(_directory);
        await Task.CompletedTask;
    }

    public async Task SaveAsync(DispatchRecord record, CancellationToken ct)
    {
        record.UpdatedAt = DateTimeOffset.UtcNow;
        await _gate.WaitAsync(ct);
        try
        {
            var path = PathFor(record.JobId);
            var tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            await File.WriteAllTextAsync(tmp, JsonSerializer.Serialize(record, Json), ct);
            File.Move(tmp, path, true);
        }
        finally { _gate.Release(); }
    }

    public async Task<DispatchRecord?> GetAsync(string jobId, CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        try
        {
            var path = PathFor(jobId);
            if (!File.Exists(path)) return null;
            var json = await File.ReadAllTextAsync(path, ct);
            return JsonSerializer.Deserialize<DispatchRecord>(json, Json);
        }
        finally { _gate.Release(); }
    }

    public async Task<List<DispatchRecord>> ListAsync(CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        try
        {
            var list = new List<DispatchRecord>();
            if (!Directory.Exists(_directory)) return list;
            foreach (var file in Directory.EnumerateFiles(_directory, "*.json"))
            {
                try
                {
                    var json = await File.ReadAllTextAsync(file, ct);
                    var record = JsonSerializer.Deserialize<DispatchRecord>(json, Json);
                    if (record != null) list.Add(record);
                }
                catch (JsonException) { }
                catch (IOException) { }
            }
            return list.OrderBy(r => r.ClaimedAt).ToList();
        }
        finally { _gate.Release(); }
    }

    /// <summary>需要在启动时先对账的记录：已领取、已授权、正在提交。</summary>
    public static bool NeedsReconcile(DispatchRecord record) =>
        record.State is DispatchStates.Claimed or DispatchStates.Authorized or DispatchStates.Submitting;
}
