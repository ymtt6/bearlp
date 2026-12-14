using System.Net;
using System.Text.Json;
using bearlp.Connector;

// 工位主动出站：心跳、模板清单、队列可用性、领取、执行授权、打印、回执。
// 任何断点都以本地派发记录为准，重启后先按原 jobId 在同一工位对账。

return await Program2.RunAsync(args);

public sealed class ConnectorConfig
{
    public string PortalBaseUrl { get; init; } = "";
    public string DeviceId { get; init; } = "";
    public string DeviceSecret { get; init; } = "";
    public string StationId { get; init; } = "";
    public string AgentBaseUrl { get; init; } = "http://127.0.0.1:18190/";
    public string AgentApiKey { get; init; } = "";
    public string AgentRoot { get; init; } = "";
    public string DispatchDirectory { get; init; } = "";
    public string EngineVersion { get; init; } = "";
    public bool LegacyEnabled { get; init; }
    public int PollSeconds { get; init; } = 5;
    public int MaxJobsPerCycle { get; init; } = 4;
    public int HttpTimeoutSeconds { get; init; } = 30;
    public int PrintTimeoutSeconds { get; init; } = 90;

    private sealed class FileConfig
    {
        public string? PortalBaseUrl { get; set; }
        public string? DeviceId { get; set; }
        public string? DeviceSecret { get; set; }
        public string? StationId { get; set; }
        public string? AgentBaseUrl { get; set; }
        public string? AgentApiKey { get; set; }
        public string? AgentRoot { get; set; }
        public string? DispatchDirectory { get; set; }
        public string? EngineVersion { get; set; }
        public bool? LegacyEnabled { get; set; }
        public int? PollSeconds { get; set; }
        public int? MaxJobsPerCycle { get; set; }
        public int? HttpTimeoutSeconds { get; set; }
        public int? PrintTimeoutSeconds { get; set; }
    }

    public static ConnectorConfig Load()
    {
        FileConfig file = new();
        var path = System.IO.Path.Combine(AppContext.BaseDirectory, "station-connector.json");
        if (File.Exists(path))
        {
            file = JsonSerializer.Deserialize<FileConfig>(
                File.ReadAllText(path), new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? new FileConfig();
        }

        string Pick(string? fromFile, string envName, string fallback = "")
        {
            var env = Environment.GetEnvironmentVariable(envName);
            if (!string.IsNullOrWhiteSpace(env)) return env.Trim();
            if (!string.IsNullOrWhiteSpace(fromFile)) return fromFile!.Trim();
            return fallback;
        }

        int PickInt(int? fromFile, string envName, int fallback)
        {
            var env = Environment.GetEnvironmentVariable(envName);
            return int.TryParse(env, out var value) && value > 0 ? value : fromFile is > 0 ? fromFile.Value : fallback;
        }

        var dispatchDirectory = Pick(file.DispatchDirectory, "DISPATCH_DIR");
        if (string.IsNullOrWhiteSpace(dispatchDirectory))
            dispatchDirectory = DispatchMigration.ResolveDefaultDirectory(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));

        var config = new ConnectorConfig
        {
            PortalBaseUrl = Pick(file.PortalBaseUrl, "PORTAL_BASE_URL"),
            DeviceId = Pick(file.DeviceId, "DEVICE_ID"),
            DeviceSecret = Pick(file.DeviceSecret, "DEVICE_SECRET"),
            StationId = Pick(file.StationId, "STATION_ID"),
            AgentBaseUrl = Pick(file.AgentBaseUrl, "AGENT_BASE_URL", "http://127.0.0.1:18190/"),
            AgentApiKey = Pick(file.AgentApiKey, "AGENT_API_KEY"),
            AgentRoot = Pick(file.AgentRoot, "AGENT_ROOT", AppContext.BaseDirectory),
            DispatchDirectory = dispatchDirectory,
            EngineVersion = Pick(file.EngineVersion, "ENGINE_VERSION", "2026.11.16.4"),
            LegacyEnabled = file.LegacyEnabled ?? false,
            PollSeconds = PickInt(file.PollSeconds, "POLL_SECONDS", 5),
            MaxJobsPerCycle = PickInt(file.MaxJobsPerCycle, "MAX_JOBS_PER_CYCLE", 4),
            HttpTimeoutSeconds = PickInt(file.HttpTimeoutSeconds, "HTTP_TIMEOUT_SECONDS", 30),
            PrintTimeoutSeconds = PickInt(file.PrintTimeoutSeconds, "PRINT_TIMEOUT_SECONDS", 90),
        };
        return config;
    }

    /// <summary>返回第一条配置错误；空表示可用。正式部署的网页服务必须是 HTTPS。</summary>
    public string? Validate()
    {
        if (!Uri.TryCreate(PortalBaseUrl, UriKind.Absolute, out var portal))
            return "portalBaseUrl 必须是绝对地址。";
        if (!portal.Scheme.Equals("https", StringComparison.OrdinalIgnoreCase) && !IsLoopback(portal))
            return "网页服务必须用 HTTPS；只有本机回环地址允许 http（试点自测）。";
        if (!PortalBaseUrl.EndsWith('/')) return "portalBaseUrl 必须以 / 结尾。";
        if (DeviceId.Length < 16) return "deviceId 少于 16 个字符。";
        if (DeviceSecret.Length < 32) return "deviceSecret 少于 32 个字符。";
        if (StationId.Length == 0) return "缺少 stationId。";
        if (!Uri.TryCreate(AgentBaseUrl, UriKind.Absolute, out var agent))
            return "agentBaseUrl 必须是绝对地址。";
        if (!IsLoopback(agent)) return "站端接口应绑定本机回环（http://127.0.0.1:18190/）。";
        if (AgentApiKey.Length < 32) return "agentApiKey 少于 32 个字符。";
        if (!Directory.Exists(AgentRoot)) return "agentRoot 不存在：" + AgentRoot;
        if (PollSeconds < 1) return "pollSeconds 必须大于 0。";
        return null;
    }

    private static bool IsLoopback(Uri uri) =>
        uri.IsLoopback ||
        string.Equals(uri.Host, "127.0.0.1", StringComparison.Ordinal) ||
        string.Equals(uri.Host, "localhost", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(uri.Host, "[::1]", StringComparison.Ordinal);
}

internal static class Program2
{
    private const string Usage = """
bearlp.Connector.exe [--once] [--reconcile] [--templates] [--help]

  --once        跑一个周期后退出（用于本机自测）
  --reconcile   只做一次对账后退出（不领取、不打印）
  --templates   打印站端目录里的模板编码、哈希和字段（发布模板时用）
  --help        显示这段说明

配置来自 EXE 同目录 station-connector.json，也可用环境变量覆盖：
  PORTAL_BASE_URL / DEVICE_ID / DEVICE_SECRET / STATION_ID / AGENT_BASE_URL /
  AGENT_API_KEY / AGENT_ROOT / DISPATCH_DIR / POLL_SECONDS / MAX_JOBS_PER_CYCLE
""";

    public static async Task<int> RunAsync(string[] args)
    {
        if (args.Contains("--help") || args.Contains("-h"))
        {
            Console.WriteLine(Usage);
            return 0;
        }

        var config = ConnectorConfig.Load();
        var invalid = config.Validate();
        if (invalid != null)
        {
            Console.Error.WriteLine("配置错误：" + invalid);
            return 2;
        }

        using var portal = new PortalClient(config);
        using var station = new StationClient(config);
        var store = new DispatchStore(config.DispatchDirectory);
        await store.InitializeAsync(CancellationToken.None);

        if (args.Contains("--templates"))
            return await PrintTemplatesAsync(config, station);

        var once = args.Contains("--once");
        var log = (string text) => Console.WriteLine(DateTimeOffset.Now.ToString("HH:mm:ss") + " " + text);

        log($"连接器启动：工位 {config.StationId}，网页 {config.PortalBaseUrl}，站端 {config.AgentBaseUrl}，" +
            $"派发记录 {config.DispatchDirectory}");

        // 只做一次对账：人工排查和演练用，不领取、不打印，跑完即退出。
        if (args.Contains("--reconcile"))
        {
            await ReconcileAsync(config, store, portal, station, log);
            log("对账完成。");
            return 0;
        }

        do
        {
            try
            {
                // 每个周期都先对账：重启后未决作业只会被核对，不会被重新推送。
                await ReconcileAsync(config, store, portal, station, log);
                await HeartbeatAsync(config, station, portal, log);
                await ServePreviewsAsync(store, portal, station, log);
                await DispatchAsync(config, store, portal, station, log);
            }
            catch (Exception ex)
            {
                log("本周期失败：" + ex.Message);
            }
            if (once) break;
            await Task.Delay(TimeSpan.FromSeconds(config.PollSeconds));
        } while (true);

        log("连接器退出。");
        return 0;
    }

    private static async Task<int> PrintTemplatesAsync(ConnectorConfig config, StationClient station)
    {
        try
        {
            var templates = await station.GetTemplatesAsync(CancellationToken.None);
            foreach (var template in templates)
            {
                Console.WriteLine($"{template.TemplateCode}  {template.TemplateSha256}");
                Console.WriteLine("  字段：" + string.Join(", ", template.Fields));
            }
            if (templates.Count == 0) Console.WriteLine("站端目录里没有模板。");
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("读取站端模板失败：" + ex.Message);
            return 1;
        }
    }

    private static async Task HeartbeatAsync(ConnectorConfig config, StationClient station,
        PortalClient portal, Action<string> log)
    {
        var queues = await station.GetQueuesAsync(CancellationToken.None);
        var templates = await station.GetTemplatesAsync(CancellationToken.None);
        var result = await portal.HeartbeatAsync(config.EngineVersion, config.LegacyEnabled, queues,
            templates, CancellationToken.None);
        var available = queues.Count(q => q.Available);
        log($"心跳：队列 {available}/{queues.Count} 可用，站端模板 {templates.Count} 个，已发布 {result.AuthorizedTemplates.Count} 个");
        foreach (var published in result.AuthorizedTemplates)
        {
            var local = templates.FirstOrDefault(t => t.TemplateCode == published.TemplateCode);
            if (local != null && !string.Equals(local.TemplateSha256, published.TemplateSha256,
                    StringComparison.OrdinalIgnoreCase))
                log($"模板 {published.TemplateCode} 本地哈希与已发布值不一致（本地 {local.TemplateSha256[..12]}… / " +
                    $"已发布 {published.TemplateSha256[..12]}…）；该模板的作业会在站端被拦下。");
        }
    }

    private static async Task ServePreviewsAsync(DispatchStore store, PortalClient portal,
        StationClient station, Action<string> log)
    {
        for (var i = 0; i < 3; i++)
        {
            var preview = await portal.TakePreviewAsync(CancellationToken.None);
            if (preview == null) return;
            try
            {
                var rendered = await station.PreviewAsync(preview.PreviewId, preview.TemplateCode,
                    preview.PrinterKey, preview.Fields, preview.Copies, CancellationToken.None);
                await portal.CompletePreviewAsync(preview.PreviewId, rendered.Png, rendered.TemplateSha256,
                    CancellationToken.None);
                log($"预览已回传：{preview.PreviewId} 模板 {preview.TemplateCode} 哈希 {rendered.TemplateSha256[..12]}…");
            }
            catch (Exception ex)
            {
                log($"预览失败：{preview.PreviewId} {ex.Message}");
            }
        }
    }

    private static async Task DispatchAsync(ConnectorConfig config, DispatchStore store, PortalClient portal,
        StationClient station, Action<string> log)
    {
        for (var i = 0; i < config.MaxJobsPerCycle; i++)
        {
            var claim = await portal.ClaimAsync(null, CancellationToken.None);
            if (claim == null) return;
            await ProcessClaimAsync(store, portal, station, claim, log);
        }
    }

    private static async Task ProcessClaimAsync(DispatchStore store, PortalClient portal, StationClient station,
        PortalClaim claim, Action<string> log)
    {
        var existing = await store.GetAsync(claim.JobId, CancellationToken.None);
        if (existing != null && !DispatchStore.NeedsReconcile(existing))
        {
            log($"作业 {claim.JobId} 本地已是 {existing.State}，不重复提交。");
            return;
        }

        var record = existing ?? new DispatchRecord
        {
            JobId = claim.JobId,
            StationId = claim.StationId,
            ClaimedAt = DateTimeOffset.UtcNow,
        };
        record.PrinterKey = claim.PrinterKey;
        record.TemplateCode = claim.TemplateCode;
        record.TemplateSha256 = claim.TemplateSha256;
        record.Copies = claim.Copies;
        record.State = DispatchStates.Claimed;
        record.Attempts++;
        await store.SaveAsync(record, CancellationToken.None);

        // 先核对本地模板文件与提交时固定的哈希，避免把不可能的作业送进驱动。
        var localHash = station.ComputeTemplateHash(claim.TemplateCode);
        if (localHash == null)
        {
            record.State = DispatchStates.Failed;
            record.LastError = "站端目录里没有模板 " + claim.TemplateCode + "。";
            await store.SaveAsync(record, CancellationToken.None);
            await portal.ReportEventAsync(claim.JobId, "failed", record.LastError, CancellationToken.None);
            log(record.LastError);
            return;
        }
        if (!string.Equals(localHash, claim.TemplateSha256, StringComparison.OrdinalIgnoreCase))
        {
            record.State = DispatchStates.Failed;
            record.LastError = $"模板哈希与提交时不一致（提交 {claim.TemplateSha256[..12]}… / 本地 {localHash[..12]}…）；" +
                               "不提交驱动。";
            await store.SaveAsync(record, CancellationToken.None);
            await portal.ReportEventAsync(claim.JobId, "failed", record.LastError, CancellationToken.None);
            log(record.LastError);
            return;
        }

        var permit = await portal.AuthorizeAsync(claim.JobId, claim.LeaseToken, CancellationToken.None);
        if (!permit.Authorized)
        {
            record.State = DispatchStates.Unauthorized;
            record.LastError = permit.Message ?? "服务端未发执行授权。";
            await store.SaveAsync(record, CancellationToken.None);
            log($"作业 {claim.JobId} 未取得执行授权：{record.LastError}");
            return;
        }
        record.State = DispatchStates.Authorized;
        record.PermitIssuedAt = permit.PermitIssuedAt ?? DateTimeOffset.UtcNow;
        await store.SaveAsync(record, CancellationToken.None);

        // 授权已落盘再提交驱动：崩溃点落在这里时，重启只能对账，不能重提。
        record.State = DispatchStates.Submitting;
        await store.SaveAsync(record, CancellationToken.None);

        var result = await station.PrintAsync(claim, CancellationToken.None);
        switch (result.Kind)
        {
            case StationPrintResult.Accepted:
                record.State = DispatchStates.Submitted;
                record.SubmittedAt = DateTimeOffset.UtcNow;
                record.LastError = null;
                await store.SaveAsync(record, CancellationToken.None);
                await portal.ReportEventAsync(claim.JobId, "queue-accepted", result.Message, CancellationToken.None);
                log($"作业 {claim.JobId} 已进入 Windows 队列：{result.Message}");
                break;
            case StationPrintResult.RejectedBeforeQueue:
                record.State = DispatchStates.Failed;
                record.LastError = result.Message;
                await store.SaveAsync(record, CancellationToken.None);
                await portal.ReportEventAsync(claim.JobId, "failed", result.Message, CancellationToken.None);
                log($"作业 {claim.JobId} 在入队前被拒：{result.Message}");
                break;
            case StationPrintResult.Busy:
                record.State = DispatchStates.Authorized;
                record.LastError = result.Message;
                await store.SaveAsync(record, CancellationToken.None);
                log($"作业 {claim.JobId} 遇到站端忙，保持已授权，下一周期同 jobId 重试。");
                break;
            case StationPrintResult.Uncertain:
            default:
                record.State = DispatchStates.ManualReview;
                record.LastError = result.Message;
                await store.SaveAsync(record, CancellationToken.None);
                await portal.ReportEventAsync(claim.JobId, "uncertain", result.Message, CancellationToken.None);
                log($"作业 {claim.JobId} 结果不明，进入人工核对：{result.Message}");
                break;
        }
    }

    private static async Task ReconcileAsync(ConnectorConfig config, DispatchStore store, PortalClient portal,
        StationClient station, Action<string> log)
    {
        var records = await store.ListAsync(CancellationToken.None);
        foreach (var record in records.Where(DispatchStore.NeedsReconcile))
        {
            try
            {
                var portalJob = await portal.GetJobAsync(record.JobId, CancellationToken.None);
                if (portalJob == null)
                {
                    log($"对账：{record.JobId} 服务端查不到（可能已迁移工位），保留本地记录。");
                    continue;
                }
                if (portalJob.State is "delivered" or "failed")
                {
                    record.State = DispatchStates.Reconciled;
                    record.LastError = "服务端已终结：" + portalJob.State;
                    await store.SaveAsync(record, CancellationToken.None);
                    log($"对账：{record.JobId} 服务端已终结（{portalJob.StateText}）。");
                    continue;
                }

                var receipt = await station.GetReceiptAsync(record.JobId, CancellationToken.None);
                var stationState = receipt?.State switch
                {
                    "submitted" => "submitted",
                    // StationAgent persists sending before invoking the print engine.
                    "sending" => "uncertain",
                    "uncertain" => "uncertain",
                    "ready" => "ready",
                    null => "ready",   // 站端没有回执 = 从未提交驱动，确认未进入队列
                    _ => "uncertain",
                };
                var result = await portal.ReportEventAsync(record.JobId, "reconcile-result",
                    "stationState=" + stationState, CancellationToken.None);
                record.State = stationState switch
                {
                    "submitted" => DispatchStates.Submitted,
                    "ready" => DispatchStates.Released,
                    _ => DispatchStates.ManualReview,
                };
                record.LastError = "对账：" + result.Message;
                await store.SaveAsync(record, CancellationToken.None);
                log($"对账：{record.JobId} 站端 {stationState} → 服务端 {result.JobState}（{result.Message}）");
            }
            catch (Exception ex)
            {
                log($"对账失败：{record.JobId} {ex.Message}");
            }
        }
    }
}



