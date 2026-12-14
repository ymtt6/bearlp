using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using bearlp.Portal;
using Microsoft.AspNetCore.DataProtection;

namespace bearlp.Portal;

public sealed record SignInRequest(string? User, string? Password);
public sealed record PreviewCreateRequest(string? StationId, string? PrinterKey, string? TemplateCode,
    Dictionary<string, string>? Fields, int? Copies);
public sealed record PreviewCompleteRequest(string? PngBase64, string? TemplateSha256);
public sealed record HeartbeatQueue(string? PrinterKey, string? PrinterName, bool? Available);
public sealed record HeartbeatTemplate(string? TemplateCode, List<string>? Fields);
public sealed record HeartbeatRequest(string? EngineVersion, bool? LegacyEnabled,
    List<HeartbeatQueue>? Queues, List<HeartbeatTemplate>? Templates);
public sealed record ClaimRequest(string? JobId);
public sealed record AuthorizeRequest(string? LeaseToken);
public sealed record JobEventRequest(string? Type, string? Detail);
public sealed record JobCreateRequest(string? StationId, string? PrinterKey, string? TemplateCode,
    string? TemplateSha256, Dictionary<string, string>? Fields, int? Copies, int? ExpiresInMinutes);
public sealed record ReprintRequest(string? Reason);
public sealed record ConfirmRequest(string? Note);
public sealed record PublishTemplateRequest(string? TemplateSha256, List<string>? Fields);

public static partial class PortalEndpoints
{
    private const string SessionProtectorPurpose = "Portal.Session";
    private const int MaxFieldLength = 500;
    private const int MaxFields = 64;

    [GeneratedRegex("^[0-9A-Fa-f]{64}$")]
    private static partial Regex Sha256Pattern();

    public static void MapPortalEndpoints(this WebApplication app)
    {
        MapAuth(app);
        MapOperator(app);
        MapDevice(app);
        MapAdmin(app);
    }

    // ---------------------------------------------------------------- 登录

    private static void MapAuth(WebApplication app)
    {
        app.MapPost("/api/auth/signin", async (HttpContext context, PortalOptions options,
            IDataProtectionProvider protection, CancellationToken ct) =>
        {
            var body = await context.Request.ReadFromJsonAsync<SignInRequest>(PortalJson.Options, ct);
            if (body?.User == null || body.Password == null)
                return Fail(400, "缺少用户名或口令。");
            var account = options.Operators.FirstOrDefault(o =>
                string.Equals(o.User, body.User, StringComparison.Ordinal));
            if (account == null || !PortalSession.VerifyPassword(body.Password, account.Password))
                return Fail(401, "用户名或口令不正确。");
            var identity = new PortalIdentity
            {
                User = account.User,
                Name = string.IsNullOrWhiteSpace(account.Name) ? account.User : account.Name,
                Role = string.IsNullOrWhiteSpace(account.Role) ? "operator" : account.Role,
                Sites = account.Sites.Count == 0 ? new List<string>() : account.Sites,
            };
            PortalSession.Sign(context, identity, protection.CreateProtector(SessionProtectorPurpose));
            return Results.Json(new
            {
                user = identity.User, name = identity.Name, role = identity.Role, sites = identity.Sites,
            }, PortalJson.Options);
        });

        app.MapPost("/api/auth/signout", (HttpContext context) =>
        {
            PortalSession.Clear(context);
            return Results.Json(new { signedOut = true }, PortalJson.Options);
        });
    }

    // ---------------------------------------------------------------- 操作员

    private static void MapOperator(WebApplication app)
    {
        app.MapGet("/api/portal/scope", async (HttpContext context, IJobStore store, PortalOptions options,
            IDataProtectionProvider protection, CancellationToken ct) =>
        {
            var identity = Require(context, protection);
            if (identity == null) return Fail(401, "未登录或会话已过期。");
            var stations = await store.ListStationsAsync(ct);
            var now = DateTimeOffset.UtcNow;
            var visible = stations
                .Where(s => identity.IsAdmin || identity.CanSee(s.SiteId))
                .Select(s => StationView(s, options, now))
                .ToList();
            return Results.Json(new
            {
                user = identity.User, name = identity.Name, role = identity.Role, sites = identity.Sites,
                serverTime = now, stations = visible,
            }, PortalJson.Options);
        });

        app.MapPost("/api/portal/previews", async (HttpContext context, IJobStore store, PortalOptions options,
            IDataProtectionProvider protection, CancellationToken ct) =>
        {
            var identity = Require(context, protection);
            if (identity == null) return Fail(401, "未登录或会话已过期。");
            var body = await context.Request.ReadFromJsonAsync<PreviewCreateRequest>(PortalJson.Options, ct);
            if (body?.StationId == null || body.TemplateCode == null)
                return Fail(400, "缺少工位或模板。");
            var station = await store.GetStationAsync(body.StationId, ct);
            var denied = CheckStationAccess(identity, station, options, out var why);
            if (denied != null) return denied;
            var queue = station!.Queues.FirstOrDefault(q =>
                string.Equals(q.PrinterKey, body.PrinterKey, StringComparison.Ordinal));
            if (queue == null) return Fail(422, "该工位没有这个逻辑队列。");
            var template = station.Templates.FirstOrDefault(t =>
                string.Equals(t.TemplateCode, body.TemplateCode, StringComparison.Ordinal));
            if (template == null || template.RevokedAt != null || template.TemplateSha256.Length == 0)
                return Fail(409, "该模板还没有在本工位发布，不能预览。");
            var fields = NormalizeFields(body.Fields, template.Fields, out var fieldError);
            if (fields == null) return Fail(422, fieldError!);
            var copies = body.Copies ?? 1;
            if (copies < 1 || copies > 32767) return Fail(422, "份数必须在 1 到 32767 之间。");
            var now = DateTimeOffset.UtcNow;
            var preview = new PreviewRequest
            {
                PreviewId = Guid.NewGuid().ToString("N"),
                StationId = station.StationId,
                PrinterKey = queue.PrinterKey,
                TemplateCode = template.TemplateCode,
                Fields = fields,
                Copies = copies,
                CreatedAt = now,
                ExpiresAt = now.AddSeconds(options.PreviewTtlSeconds),
                State = "pending",
            };
            await store.CreatePreviewAsync(preview, ct);
            return Results.Json(new
            {
                previewId = preview.PreviewId, state = preview.State, expiresAt = preview.ExpiresAt,
                printerKey = preview.PrinterKey, templateSha256 = template.TemplateSha256,
            }, PortalJson.Options, statusCode: 202);
        });

        app.MapGet("/api/portal/previews/{previewId}", async (string previewId, HttpContext context,
            IJobStore store, PortalOptions options, IDataProtectionProvider protection, CancellationToken ct) =>
        {
            var identity = Require(context, protection);
            if (identity == null) return Fail(401, "未登录或会话已过期。");
            var preview = await store.GetPreviewAsync(previewId, ct);
            if (preview == null) return Fail(404, "没有这个预览请求。");
            var station = await store.GetStationAsync(preview.StationId, ct);
            if (station != null && !identity.IsAdmin && !identity.CanSee(station.SiteId))
                return Fail(404, "没有这个预览请求。");
            return Results.Json(new
            {
                previewId = preview.PreviewId,
                state = preview.State,
                stationId = preview.StationId,
                printerKey = preview.PrinterKey,
                templateCode = preview.TemplateCode,
                templateSha256 = preview.TemplateSha256,
                copies = preview.Copies,
                expiresAt = preview.ExpiresAt,
                pngBase64 = preview.Png == null ? null : Convert.ToBase64String(preview.Png),
            }, PortalJson.Options);
        });

        app.MapPost("/api/portal/jobs", async (HttpContext context, IJobStore store, PortalOptions options,
            IDataProtectionProvider protection, CancellationToken ct) =>
        {
            var identity = Require(context, protection);
            if (identity == null) return Fail(401, "未登录或会话已过期。");
            var key = context.Request.Headers["Idempotency-Key"].ToString();
            if (string.IsNullOrWhiteSpace(key) || key.Length > 128 || key.Any(char.IsControl))
                return Fail(400, "缺少 Idempotency-Key，页面用同一个提交键重试。");
            var body = await context.Request.ReadFromJsonAsync<JobCreateRequest>(PortalJson.Options, ct);
            if (body?.StationId == null || body.TemplateCode == null || body.PrinterKey == null)
                return Fail(400, "缺少工位、队列或模板。");
            var station = await store.GetStationAsync(body.StationId, ct);
            var denied = CheckStationAccess(identity, station, options, out var why);
            if (denied != null) return denied;
            var queue = station!.Queues.FirstOrDefault(q =>
                string.Equals(q.PrinterKey, body.PrinterKey, StringComparison.Ordinal));
            if (queue == null) return Fail(422, "该工位没有这个逻辑队列。");
            if (!queue.Available)
                return Fail(409, "该队列当前不可用（工位离线或缺纸/驱动异常），先不要提交。");
            var template = station.Templates.FirstOrDefault(t =>
                string.Equals(t.TemplateCode, body.TemplateCode, StringComparison.Ordinal));
            if (template == null || template.RevokedAt != null || template.TemplateSha256.Length == 0)
                return Fail(409, "该模板还没有在本工位发布。");
            if (body.TemplateSha256 == null || !Sha256Pattern().IsMatch(body.TemplateSha256))
                return Fail(400, "缺少预期模板哈希，先预览再提交。");
            if (!string.Equals(template.TemplateSha256, body.TemplateSha256, StringComparison.OrdinalIgnoreCase))
                return Fail(409, "模板已变更，旧哈希的作业不予受理，请重新预览。");
            var fields = NormalizeFields(body.Fields, template.Fields, out var fieldError);
            if (fields == null) return Fail(422, fieldError!);
            var copies = body.Copies ?? 1;
            if (copies < 1 || copies > 32767) return Fail(422, "份数必须在 1 到 32767 之间。");
            var now = DateTimeOffset.UtcNow;
            var ttl = body.ExpiresInMinutes ?? options.JobTtlMinutes;
            if (ttl < 1 || ttl > 7 * 24 * 60) return Fail(422, "有效期超出允许范围。");
            var job = new PortalJob
            {
                JobId = Guid.NewGuid().ToString("N"),
                StationId = station.StationId,
                SiteId = station.SiteId,
                IdempotencyKey = key,
                PrinterKey = queue.PrinterKey,
                TemplateCode = template.TemplateCode,
                TemplateSha256 = template.TemplateSha256,
                Fields = fields,
                Copies = copies,
                SubmittedBy = identity.User,
                CreatedAt = now,
                ExpiresAt = now.AddMinutes(ttl),
                State = PortalStates.Pending,
                LastEventAt = now,
                UpdatedAt = now,
            };
            var result = await store.CreateJobAsync(job, ct);
            switch (result.Outcome)
            {
                case CreateJobOutcome.Conflict:
                    return Fail(409, "同一个提交键已对应另一份作业内容，请刷新后重新提交。");
                case CreateJobOutcome.Duplicate:
                    return Results.Json(new
                    {
                        job = BuildJobView(result.Job!, options, IsOnline(station, options, now)),
                        duplicate = true,
                    }, PortalJson.Options);
                default:
                    return Results.Json(new
                    {
                        job = BuildJobView(result.Job!, options, IsOnline(station, options, now)),
                        duplicate = false,
                    }, PortalJson.Options, statusCode: 201);
            }
        });

        app.MapGet("/api/portal/jobs", async (HttpContext context, IJobStore store, PortalOptions options,
            IDataProtectionProvider protection, CancellationToken ct) =>
        {
            var identity = Require(context, protection);
            if (identity == null) return Fail(401, "未登录或会话已过期。");
            var stations = await store.ListStationsAsync(ct);
            var byId = stations.ToDictionary(s => s.StationId, StringComparer.Ordinal);
            var jobs = await store.ListJobsAsync(identity.Sites, 200, ct);
            var now = DateTimeOffset.UtcNow;
            var views = jobs
                .Where(j => identity.IsAdmin || identity.CanSee(j.SiteId))
                .Select(j => BuildJobView(j, options,
                    byId.TryGetValue(j.StationId, out var s) && IsOnline(s, options, now)))
                .ToList();
            return Results.Json(new { jobs = views, serverTime = now }, PortalJson.Options);
        });

        app.MapGet("/api/portal/jobs/{jobId}", async (string jobId, HttpContext context, IJobStore store,
            PortalOptions options, IDataProtectionProvider protection, CancellationToken ct) =>
        {
            var identity = Require(context, protection);
            if (identity == null) return Fail(401, "未登录或会话已过期。");
            var lookup = await FindJobAsync(store, identity, jobId, ct);
            if (lookup.Job == null) return Fail(404, "没有这个作业。");
            var events = await store.ListEventsAsync(lookup.Job.StationId, jobId, ct);
            var online = lookup.Station != null && IsOnline(lookup.Station, options, DateTimeOffset.UtcNow);
            return Results.Json(new
            {
                job = BuildJobView(lookup.Job, options, online, events),
                station = lookup.Station == null ? null : StationView(lookup.Station, options, DateTimeOffset.UtcNow),
            }, PortalJson.Options);
        });

        app.MapPost("/api/portal/jobs/{jobId}/reprint", async (string jobId, HttpContext context,
            IJobStore store, PortalOptions options, IDataProtectionProvider protection, CancellationToken ct) =>
        {
            var identity = Require(context, protection);
            if (identity == null) return Fail(401, "未登录或会话已过期。");
            var body = await context.Request.ReadFromJsonAsync<ReprintRequest>(PortalJson.Options, ct);
            var reason = body?.Reason?.Trim();
            if (string.IsNullOrWhiteSpace(reason) || reason.Length > 500)
                return Fail(422, "补打必须说明原因。");
            var lookup = await FindJobAsync(store, identity, jobId, ct);
            if (lookup.Job == null || lookup.Station == null) return Fail(404, "没有这个作业。");
            var original = lookup.Job;
            if (original.State == PortalStates.Pending || original.State == PortalStates.Claimed ||
                original.State == PortalStates.Authorized)
                return Fail(409, "原作业还没有明确结果，先核对再补打。");
            var now = DateTimeOffset.UtcNow;
            var job = new PortalJob
            {
                JobId = Guid.NewGuid().ToString("N"),
                StationId = original.StationId,
                SiteId = original.SiteId,
                IdempotencyKey = "reprint:" + original.JobId + ":" + Guid.NewGuid().ToString("N"),
                PrinterKey = original.PrinterKey,
                TemplateCode = original.TemplateCode,
                TemplateSha256 = original.TemplateSha256,
                Fields = new Dictionary<string, string>(original.Fields, StringComparer.Ordinal),
                Copies = original.Copies,
                SubmittedBy = identity.User,
                CreatedAt = now,
                ExpiresAt = now.AddMinutes(options.JobTtlMinutes),
                State = PortalStates.Pending,
                LastEventAt = now,
                UpdatedAt = now,
                OriginalJobId = original.JobId,
                ReprintReason = reason,
            };
            var result = await store.CreateJobAsync(job, ct);
            if (result.Outcome == CreateJobOutcome.Conflict)
                return Fail(409, "补打提交键冲突，请重试。");
            var updated = await store.GetJobAsync(original.StationId, original.JobId, ct);
            return Results.Json(new
            {
                job = BuildJobView(result.Job!, options, IsOnline(lookup.Station, options, now)),
                original = updated == null ? null : BuildJobView(updated, options,
                    IsOnline(lookup.Station, options, now)),
            }, PortalJson.Options, statusCode: 201);
        });

        app.MapPost("/api/portal/jobs/{jobId}/confirm", async (string jobId, HttpContext context,
            IJobStore store, PortalOptions options, IDataProtectionProvider protection, CancellationToken ct) =>
        {
            var identity = Require(context, protection);
            if (identity == null) return Fail(401, "未登录或会话已过期。");
            var body = await context.Request.ReadFromJsonAsync<ConfirmRequest>(PortalJson.Options, ct);
            var lookup = await FindJobAsync(store, identity, jobId, ct);
            if (lookup.Job == null) return Fail(404, "没有这个作业。");
            var note = body?.Note?.Trim();
            var detail = string.IsNullOrWhiteSpace(note) ? "现场人员确认" : note;
            if (detail.Length > 500) detail = detail[..500];
            var result = await store.AppendEventAsync(lookup.Job.StationId, jobId, PortalEvents.OnsiteConfirmed,
                EventSources.Onsite, identity.User, detail, DateTimeOffset.UtcNow, ct);
            return EventReply(result, options, lookup.Station);
        });
    }

    // ---------------------------------------------------------------- 工位设备

    private static void MapDevice(WebApplication app)
    {
        app.MapPost("/api/device/heartbeat", async (HttpContext context, IJobStore store, PortalOptions options,
            CancellationToken ct) =>
        {
            var auth = await RequireDevice(context, store, ct);
            if (auth.Fail != null) return auth.Fail;
            var station = auth.Station!;
            var body = await context.Request.ReadFromJsonAsync<HeartbeatRequest>(PortalJson.Options, ct)
                       ?? new HeartbeatRequest(null, null, null, null);
            var now = DateTimeOffset.UtcNow;
            var queues = (body.Queues ?? new List<HeartbeatQueue>())
                .Where(q => !string.IsNullOrWhiteSpace(q.PrinterKey))
                .Select(q => new QueueRecord
                {
                    PrinterKey = q.PrinterKey!,
                    PrinterName = q.PrinterName ?? "",
                    Available = q.Available ?? false,
                    UpdatedAt = now,
                }).ToList();
            var templates = (body.Templates ?? new List<HeartbeatTemplate>())
                .Where(t => !string.IsNullOrWhiteSpace(t.TemplateCode))
                .Select(t => new TemplateRecord
                {
                    TemplateCode = t.TemplateCode!,
                    Fields = t.Fields ?? new List<string>(),
                }).ToList();
            await store.HeartbeatAsync(station.StationId, body.EngineVersion, body.LegacyEnabled ?? false,
                queues, templates, now, ct);
            var refreshed = await store.GetStationAsync(station.StationId, ct);
            return Results.Json(new
            {
                serverTime = now,
                stationId = station.StationId,
                authorizedTemplates = (refreshed?.Templates ?? new List<TemplateRecord>())
                    .Where(t => t.RevokedAt == null && t.TemplateSha256.Length > 0)
                    .Select(t => new { templateCode = t.TemplateCode, templateSha256 = t.TemplateSha256, fields = t.Fields })
                    .ToList(),
            }, PortalJson.Options);
        });

        app.MapGet("/api/device/templates", async (HttpContext context, IJobStore store, CancellationToken ct) =>
        {
            var auth = await RequireDevice(context, store, ct);
            if (auth.Fail != null) return auth.Fail;
            var templates = auth.Station!.Templates
                .Where(t => t.RevokedAt == null && t.TemplateSha256.Length > 0)
                .Select(t => new { templateCode = t.TemplateCode, templateSha256 = t.TemplateSha256, fields = t.Fields })
                .ToList();
            return Results.Json(new { stationId = auth.Station.StationId, templates }, PortalJson.Options);
        });

        app.MapGet("/api/device/previews/next", async (HttpContext context, IJobStore store, CancellationToken ct) =>
        {
            var auth = await RequireDevice(context, store, ct);
            if (auth.Fail != null) return auth.Fail;
            var now = DateTimeOffset.UtcNow;
            var preview = await store.TakeNextPreviewAsync(auth.Station!.StationId, now, ct);
            if (preview == null) return Results.NoContent();
            return Results.Json(new
            {
                previewId = preview.PreviewId,
                stationId = preview.StationId,
                printerKey = preview.PrinterKey,
                templateCode = preview.TemplateCode,
                fields = preview.Fields,
                copies = preview.Copies,
                expiresAt = preview.ExpiresAt,
            }, PortalJson.Options);
        });

        app.MapPost("/api/device/previews/{previewId}", async (string previewId, HttpContext context,
            IJobStore store, CancellationToken ct) =>
        {
            var auth = await RequireDevice(context, store, ct);
            if (auth.Fail != null) return auth.Fail;
            var body = await context.Request.ReadFromJsonAsync<PreviewCompleteRequest>(PortalJson.Options, ct);
            if (body?.PngBase64 == null || body.TemplateSha256 == null)
                return Fail(400, "缺少预览图或模板哈希。");
            byte[] png;
            try { png = Convert.FromBase64String(body.PngBase64); }
            catch (FormatException) { return Fail(400, "预览图必须是 base64 PNG。"); }
            if (png.Length == 0 || png.Length > 8 * 1024 * 1024) return Fail(413, "预览图体积超限。");
            if (!Sha256Pattern().IsMatch(body.TemplateSha256)) return Fail(400, "模板哈希格式不正确。");
            var ok = await store.CompletePreviewAsync(previewId, auth.Station!.StationId, png,
                body.TemplateSha256.ToUpperInvariant(), DateTimeOffset.UtcNow, ct);
            if (!ok) return Fail(404, "没有属于本工位的这个预览请求。");
            return Results.Json(new { previewId, state = "ready" }, PortalJson.Options);
        });

        app.MapPost("/api/device/claims", async (HttpContext context, IJobStore store, PortalOptions options,
            CancellationToken ct) =>
        {
            var auth = await RequireDevice(context, store, ct);
            if (auth.Fail != null) return auth.Fail;
            var station = auth.Station!;
            var body = await context.Request.ReadFromJsonAsync<ClaimRequest>(PortalJson.Options, ct);
            var now = DateTimeOffset.UtcNow;
            var lease = TimeSpan.FromSeconds(options.ClaimTtlSeconds);
            var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
            var job = await store.ClaimAsync(station.StationId, body?.JobId, token, now, lease, ct);
            if (job == null) return Results.NoContent();
            var queue = station.Queues.FirstOrDefault(q =>
                string.Equals(q.PrinterKey, job.PrinterKey, StringComparison.Ordinal));
            return Results.Json(new
            {
                jobId = job.JobId,
                stationId = job.StationId,
                siteId = job.SiteId,
                printerKey = job.PrinterKey,
                printerName = queue?.PrinterName,
                templateCode = job.TemplateCode,
                templateSha256 = job.TemplateSha256,
                fields = job.Fields,
                copies = job.Copies,
                submittedBy = job.SubmittedBy,
                createdAt = job.CreatedAt,
                expiresAt = job.ExpiresAt,
                originalJobId = job.OriginalJobId,
                leaseToken = token,
                leaseExpiresAt = job.ClaimExpiresAt,
            }, PortalJson.Options);
        });

        app.MapPost("/api/device/jobs/{jobId}/authorize", async (string jobId, HttpContext context,
            IJobStore store, PortalOptions options, CancellationToken ct) =>
        {
            var auth = await RequireDevice(context, store, ct);
            if (auth.Fail != null) return auth.Fail;
            var body = await context.Request.ReadFromJsonAsync<AuthorizeRequest>(PortalJson.Options, ct);
            if (string.IsNullOrWhiteSpace(body?.LeaseToken)) return Fail(400, "缺少领取凭证。");
            var result = await store.AuthorizeAsync(auth.Station!.StationId, jobId, body.LeaseToken!,
                DateTimeOffset.UtcNow, ct);
            var status = result.Outcome switch
            {
                PermitOutcome.Issued => 200,
                PermitOutcome.AlreadyIssued => 200,
                PermitOutcome.NotFound => 404,
                PermitOutcome.Expired => 409,
                PermitOutcome.NotClaimed => 409,
                PermitOutcome.StationDisabled => 403,
                _ => 409,
            };
            if (result.Job == null) return Fail(status, result.Message ?? "执行授权未发出。");
            var queue = auth.Station.Queues.FirstOrDefault(q =>
                string.Equals(q.PrinterKey, result.Job.PrinterKey, StringComparison.Ordinal));
            return Results.Json(new
            {
                authorized = result.Outcome is PermitOutcome.Issued or PermitOutcome.AlreadyIssued,
                duplicate = result.Outcome == PermitOutcome.AlreadyIssued,
                message = result.Message,
                jobId = result.Job.JobId,
                stationId = result.Job.StationId,
                printerKey = result.Job.PrinterKey,
                printerName = queue?.PrinterName,
                templateCode = result.Job.TemplateCode,
                templateSha256 = result.Job.TemplateSha256,
                copies = result.Job.Copies,
                permitIssuedAt = result.Job.PermitIssuedAt,
                expiresAt = result.Job.ExpiresAt,
                state = result.Job.State,
                stateText = PortalStates.Describe(result.Job.State),
                reconcileRequired = true,
            }, PortalJson.Options, statusCode: status);
        });

        app.MapGet("/api/device/jobs/{jobId}", async (string jobId, HttpContext context, IJobStore store,
            PortalOptions options, CancellationToken ct) =>
        {
            var auth = await RequireDevice(context, store, ct);
            if (auth.Fail != null) return auth.Fail;
            var job = await store.GetJobAsync(auth.Station!.StationId, jobId, ct);
            if (job == null) return Fail(404, "本工位没有这个作业。");
            var events = await store.ListEventsAsync(job.StationId, job.JobId, ct);
            return Results.Json(new
            {
                job = BuildJobView(job, options, IsOnline(auth.Station, options, DateTimeOffset.UtcNow), events),
            }, PortalJson.Options);
        });

        app.MapPost("/api/device/jobs/{jobId}/events", async (string jobId, HttpContext context,
            IJobStore store, PortalOptions options, CancellationToken ct) =>
        {
            var auth = await RequireDevice(context, store, ct);
            if (auth.Fail != null) return auth.Fail;
            var body = await context.Request.ReadFromJsonAsync<JobEventRequest>(PortalJson.Options, ct);
            if (string.IsNullOrWhiteSpace(body?.Type)) return Fail(400, "缺少事件类型。");
            var source = body.Type switch
            {
                PortalEvents.QueueAccepted => EventSources.WindowsQueue,
                PortalEvents.DeviceFeedback => EventSources.Device,
                PortalEvents.Reconcile => EventSources.Station,
                PortalEvents.Uncertain => EventSources.Station,
                PortalEvents.Failed => EventSources.WindowsQueue,
                _ => (string?)null,
            };
            if (source == null)
                return Fail(422, "站端只能回传 queue-accepted、device-feedback、reconcile-result、uncertain、failed。");
            var detail = body.Detail;
            if (detail != null && detail.Length > 500) detail = detail[..500];
            var result = await store.AppendEventAsync(auth.Station!.StationId, jobId, body.Type, source,
                auth.Station.StationId, detail, DateTimeOffset.UtcNow, ct);
            return EventReply(result, options, auth.Station);
        });
    }

    // ---------------------------------------------------------------- 管理员

    private static void MapAdmin(WebApplication app)
    {
        app.MapPost("/api/admin/stations/{stationId}/rotate-device", async (string stationId, HttpContext context,
            IJobStore store, IDataProtectionProvider protection, CancellationToken ct) =>
        {
            var identity = Require(context, protection);
            if (identity == null) return Fail(401, "未登录或会话已过期。");
            if (!identity.IsAdmin) return Fail(403, "只有管理员可以轮换工位凭据。");
            var station = await store.GetStationAsync(stationId, ct);
            if (station == null) return Fail(404, "工位未登记。");
            var secret = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
            await store.RotateDeviceSecretAsync(stationId, Hashing.Sha256Hex(secret), DateTimeOffset.UtcNow, ct);
            return Results.Json(new { stationId, deviceId = station.DeviceId, secret }, PortalJson.Options);
        });

        app.MapPost("/api/admin/stations/{stationId}/revoke", async (string stationId, HttpContext context,
            IJobStore store, IDataProtectionProvider protection, CancellationToken ct) =>
        {
            var identity = Require(context, protection);
            if (identity == null) return Fail(401, "未登录或会话已过期。");
            if (!identity.IsAdmin) return Fail(403, "只有管理员可以撤销工位。");
            await store.SetStationEnabledAsync(stationId, false, ct);
            return Results.Json(new { stationId, enabled = false }, PortalJson.Options);
        });

        app.MapPost("/api/admin/stations/{stationId}/enable", async (string stationId,
            HttpContext context, IJobStore store, IDataProtectionProvider protection, CancellationToken ct) =>
        {
            var identity = Require(context, protection);
            if (identity == null) return Fail(401, "未登录或会话已过期。");
            if (!identity.IsAdmin) return Fail(403, "只有管理员可以恢复工位。");
            await store.SetStationEnabledAsync(stationId, true, ct);
            return Results.Json(new { stationId, enabled = true }, PortalJson.Options);
        });

        app.MapPost("/api/admin/stations/{stationId}/templates/{templateCode}/publish", async (
            string stationId, string templateCode, HttpContext context, IJobStore store,
            IDataProtectionProvider protection, CancellationToken ct) =>
        {
            var identity = Require(context, protection);
            if (identity == null) return Fail(401, "未登录或会话已过期。");
            if (!identity.IsAdmin) return Fail(403, "只有管理员可以发布模板。");
            var station = await store.GetStationAsync(stationId, ct);
            if (station == null) return Fail(404, "工位未登记。");
            var body = await context.Request.ReadFromJsonAsync<PublishTemplateRequest>(PortalJson.Options, ct);
            if (body?.TemplateSha256 == null || !Sha256Pattern().IsMatch(body.TemplateSha256))
                return Fail(400, "模板哈希必须是 64 位十六进制。");
            if (body.Fields == null || body.Fields.Count == 0 || body.Fields.Count > MaxFields)
                return Fail(422, "发布模板必须给出字段清单。");
            await store.PublishTemplateAsync(stationId, new TemplateRecord
            {
                TemplateCode = templateCode,
                TemplateSha256 = body.TemplateSha256.ToUpperInvariant(),
                Fields = body.Fields.Distinct(StringComparer.Ordinal).ToList(),
                PublishedAt = DateTimeOffset.UtcNow,
                PublishedBy = identity.User,
                RevokedAt = null,
            }, ct);
            return Results.Json(new
            {
                stationId, templateCode, templateSha256 = body.TemplateSha256.ToUpperInvariant(),
                fields = body.Fields,
            }, PortalJson.Options);
        });
    }

    // ---------------------------------------------------------------- 公共判定

    private static PortalIdentity? Require(HttpContext context, IDataProtectionProvider protection) =>
        PortalSession.Read(context, protection.CreateProtector(SessionProtectorPurpose));

    private sealed record DeviceAuth(StationRecord? Station, IResult? Fail);

    private static async Task<DeviceAuth> RequireDevice(HttpContext context, IJobStore store, CancellationToken ct)
    {
        var deviceId = context.Request.Headers["X-Device-Id"].ToString();
        var secret = context.Request.Headers["X-Device-Secret"].ToString();
        if (string.IsNullOrWhiteSpace(deviceId) || string.IsNullOrWhiteSpace(secret))
            return new DeviceAuth(null, Fail(401, "缺少设备凭据。"));
        var station = await store.FindStationByDeviceAsync(deviceId, ct);
        if (station == null || !Hashing.FixedEquals(Hashing.Sha256Hex(secret), station.DeviceSecretHash))
            return new DeviceAuth(null, Fail(401, "设备凭据无效。"));
        if (!station.Enabled)
            return new DeviceAuth(null, Fail(403, "工位凭据已撤销，不能领取新作业。"));
        return new DeviceAuth(station, null);
    }

    private static IResult? CheckStationAccess(PortalIdentity identity, StationRecord? station,
        PortalOptions options, out string why)
    {
        why = "";
        if (station == null) return Fail(404, "工位未登记。");
        if (!station.Enabled) return Fail(409, "工位已撤销，不能提交新作业。");
        if (!identity.IsAdmin && !identity.CanSee(station.SiteId))
        {
            why = "not-authorized";
            return Fail(403, "没有该站点的授权。");
        }
        return null;
    }

    private static Dictionary<string, string>? NormalizeFields(Dictionary<string, string>? given,
        IEnumerable<string> required, out string? error)
    {
        error = null;
        if (given == null) { error = "缺少字段值。"; return null; }
        if (given.Count > MaxFields) { error = "字段数量超限。"; return null; }
        var expected = required.Distinct(StringComparer.Ordinal).ToList();
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var name in expected)
        {
            if (!given.TryGetValue(name, out var value) || string.IsNullOrWhiteSpace(value))
            {
                error = "缺少必填字段：" + name;
                return null;
            }
            if (value.Length > MaxFieldLength || value.Any(char.IsControl))
            {
                error = "字段内容超长或包含控制字符：" + name;
                return null;
            }
            result[name] = value;
        }
        foreach (var name in given.Keys)
        {
            if (result.ContainsKey(name)) continue;
            error = "模板没有这个字段：" + name;
            return null;
        }
        return result;
    }

    private static bool IsOnline(StationRecord station, PortalOptions options, DateTimeOffset now) =>
        station.LastSeenAt != null &&
        now - station.LastSeenAt.Value <= TimeSpan.FromSeconds(options.StationOnlineSeconds);

    private static object StationView(StationRecord station, PortalOptions options, DateTimeOffset now)
    {
        var online = IsOnline(station, options, now);
        return new
        {
            stationId = station.StationId,
            name = station.Name,
            siteId = station.SiteId,
            deviceId = station.DeviceId,
            enabled = station.Enabled,
            online,
            lastSeenAt = station.LastSeenAt,
            engineVersion = station.EngineVersion,
            legacyEnabled = station.LegacyEnabled,
            queues = station.Queues.Select(q => new
            {
                printerKey = q.PrinterKey, printerName = q.PrinterName, available = q.Available && online,
            }),
            templates = station.Templates.Select(t => new
            {
                templateCode = t.TemplateCode,
                templateSha256 = t.TemplateSha256,
                published = t.TemplateSha256.Length > 0 && t.RevokedAt == null,
                fields = t.Fields,
                publishedAt = t.TemplateSha256.Length > 0 ? t.PublishedAt : (DateTimeOffset?)null,
            }),
        };
    }

    private static object BuildJobView(PortalJob job, PortalOptions options, bool stationOnline,
        IReadOnlyList<JobEvent>? events = null)
    {
        var awaitingReconcile = job.State == PortalStates.Authorized && !stationOnline;
        return new
        {
            jobId = job.JobId,
            stationId = job.StationId,
            siteId = job.SiteId,
            printerKey = job.PrinterKey,
            templateCode = job.TemplateCode,
            templateSha256 = job.TemplateSha256,
            fields = job.Fields,
            copies = job.Copies,
            submittedBy = job.SubmittedBy,
            createdAt = job.CreatedAt,
            expiresAt = job.ExpiresAt,
            state = job.State,
            stateText = PortalStates.Describe(job.State),
            stationOnline,
            awaitingReconcile,
            leaseActive = job.State == PortalStates.Claimed && job.ClaimExpiresAt > DateTimeOffset.UtcNow,
            claimExpiresAt = job.ClaimExpiresAt,
            permitIssuedAt = job.PermitIssuedAt,
            queueAcceptedAt = job.QueueAcceptedAt,
            deliverySource = job.DeliverySource,
            originalJobId = job.OriginalJobId,
            reprintReason = job.ReprintReason,
            lastEventAt = job.LastEventAt,
            updatedAt = job.UpdatedAt,
            events = events?.Select(e => new
            {
                type = e.Type, source = e.Source, actor = e.Actor, detail = e.Detail, at = e.At,
            }),
        };
    }

    private sealed record JobLookup(PortalJob? Job, StationRecord? Station);

    private static async Task<JobLookup> FindJobAsync(IJobStore store, PortalIdentity identity, string jobId,
        CancellationToken ct)
    {
        var stations = await store.ListStationsAsync(ct);
        foreach (var station in stations)
        {
            var job = await store.GetJobAsync(station.StationId, jobId, ct);
            if (job == null) continue;
            if (!identity.IsAdmin && !identity.CanSee(job.SiteId)) return new JobLookup(null, null);
            return new JobLookup(job, station);
        }
        return new JobLookup(null, null);
    }

    private static IResult EventReply(EventResult result, PortalOptions options, StationRecord? station)
    {
        var status = result.Outcome switch
        {
            EventOutcome.Applied => 200,
            EventOutcome.Duplicate => 200,
            EventOutcome.NotFound => 404,
            _ => 409,
        };
        if (result.Job == null)
            return Fail(status, result.Message ?? "作业不存在。");
        var online = station != null && IsOnline(station, options, DateTimeOffset.UtcNow);
        return Results.Json(new
        {
            applied = result.Outcome == EventOutcome.Applied,
            duplicate = result.Outcome == EventOutcome.Duplicate,
            message = result.Message,
            job = BuildJobView(result.Job, options, online),
        }, PortalJson.Options, statusCode: status);
    }

    private static IResult Fail(int status, string message) =>
        Results.Json(new { code = "1", message }, PortalJson.Options, statusCode: status);
}

