using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using bearlp.Portal;
using Microsoft.AspNetCore.DataProtection;

// 部署配置全部由环境注入，命令行和源码里不放站点、密钥或数据库地址。
var builder = WebApplication.CreateBuilder(args);
builder.Services.AddRazorPages();
builder.Services.AddDataProtection().SetApplicationName("bearlp.Portal");

PortalOptions options;
try
{
    options = PortalOptions.FromEnvironment();
}
catch (InvalidOperationException ex)
{
    // 部署配置是环境注入的，配错时给出可读结论，不带堆栈给现场。
    Console.Error.WriteLine("部署配置错误：" + ex.Message);
    return 2;
}
builder.Services.AddSingleton(options);
builder.Services.AddSingleton<IJobStore>(_ =>
{
    if (!string.IsNullOrWhiteSpace(options.Database))
        return new PostgresJobStore(options.Database);
    return new FileJobStore(options.DataDirectory);
});
builder.Services.AddHostedService<ExpirySweeper>();

var app = builder.Build();

try
{
    var store = app.Services.GetRequiredService<IJobStore>();
    await store.InitializeAsync(CancellationToken.None);
    foreach (var device in options.Devices)
    {
        await store.SeedStationAsync(new StationRecord
        {
            StationId = device.StationId,
            Name = device.Name,
            SiteId = device.SiteId,
            DeviceId = device.DeviceId,
            DeviceSecretHash = Hashing.Sha256Hex(device.Secret),
            Enabled = true,
            LegacyEnabled = device.LegacyEnabled,
            Templates = device.Templates.Select(t => new TemplateRecord
            {
                TemplateCode = t.TemplateCode,
                TemplateSha256 = t.TemplateSha256,
                Fields = t.Fields.ToList(),
                PublishedAt = DateTimeOffset.UtcNow,
                PublishedBy = "seed",
            }).ToList(),
        }, CancellationToken.None);
    }

    app.UseStaticFiles();
    app.UseRouting();
    app.MapRazorPages();
    app.MapPortalEndpoints();

    var startup = $"bearlp Portal · 存储 {store.Kind} · 站点 {options.Devices.Count} · 操作员 {options.Operators.Count}";
    app.Logger.LogInformation("{Startup}", startup);
    await app.RunAsync();
    return 0;
}
catch (Exception ex)
{
    Console.Error.WriteLine("启动失败：" + ex.Message);
    return 2;
}

public sealed class OperatorAccount
{
    public string User { get; set; } = "";
    public string Password { get; set; } = "";
    public string Name { get; set; } = "";
    public string Role { get; set; } = "operator";
    public List<string> Sites { get; set; } = new();
}

public sealed class TemplateSeed
{
    public string TemplateCode { get; set; } = "";
    public string TemplateSha256 { get; set; } = "";
    public List<string> Fields { get; set; } = new();
}

public sealed class DeviceSeed
{
    public string StationId { get; set; } = "";
    public string Name { get; set; } = "";
    public string SiteId { get; set; } = "";
    public string DeviceId { get; set; } = "";
    public string Secret { get; set; } = "";
    public bool LegacyEnabled { get; set; }
    public List<TemplateSeed> Templates { get; set; } = new();
}

public sealed class PortalOptions
{
    public string? Database { get; private init; }
    public string DataDirectory { get; private init; } = "portal-data";
    public int JobTtlMinutes { get; private init; } = 120;
    public int ClaimTtlSeconds { get; private init; } = 90;
    public int PreviewTtlSeconds { get; private init; } = 180;
    public int StationOnlineSeconds { get; private init; } = 90;
    public List<OperatorAccount> Operators { get; private init; } = new();
    public List<DeviceSeed> Devices { get; private init; } = new();

    public static PortalOptions FromEnvironment()
    {
        var operators = ReadJson("PORTAL_OPERATORS", new List<OperatorAccount>());
        var devices = ReadJson("PORTAL_DEVICES", new List<DeviceSeed>());
        if (operators.Count == 0)
        {
            // 与现有登录体系对接前的试点账号；正式部署必须用 PORTAL_OPERATORS 覆盖。
            operators.Add(new OperatorAccount
            {
                User = "pilot",
                Password = "pilot-pass",
                Name = "试点操作员",
                Role = "admin",
                Sites = new List<string> { "*" },
            });
        }
        return new PortalOptions
        {
            Database = Environment.GetEnvironmentVariable("PORTAL_DB"),
            DataDirectory = Environment.GetEnvironmentVariable("PORTAL_DATA_DIR")
                ?? Path.Combine(AppContext.BaseDirectory, "portal-data"),
            JobTtlMinutes = ReadInt("PORTAL_JOB_TTL_MINUTES", 120),
            ClaimTtlSeconds = ReadInt("PORTAL_CLAIM_TTL_SECONDS", 90),
            PreviewTtlSeconds = ReadInt("PORTAL_PREVIEW_TTL_SECONDS", 180),
            StationOnlineSeconds = ReadInt("PORTAL_STATION_ONLINE_SECONDS", 90),
            Operators = operators,
            Devices = devices,
        };
    }

    private static int ReadInt(string name, int fallback)
    {
        var raw = Environment.GetEnvironmentVariable(name);
        return int.TryParse(raw, out var value) && value > 0 ? value : fallback;
    }

    private static List<T> ReadJson<T>(string name, List<T> fallback)
    {
        var raw = Environment.GetEnvironmentVariable(name);
        if (string.IsNullOrWhiteSpace(raw)) return fallback;
        try
        {
            var parsed = JsonSerializer.Deserialize<List<T>>(raw, PortalJson.Options);
            return parsed ?? fallback;
        }
        catch (JsonException ex)
        {
            throw new InvalidOperationException(
                $"{name} 必须是 JSON 数组（例如 [{name} 的一项]）：{ex.Message}");
        }
    }
}

public static class PortalJson
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true,
    };
}

public sealed class PortalIdentity
{
    public string User { get; init; } = "";
    public string Name { get; init; } = "";
    public string Role { get; init; } = "";
    public List<string> Sites { get; init; } = new();

    public bool IsAdmin => string.Equals(Role, "admin", StringComparison.Ordinal);
    public bool CanSee(string siteId) => IsAdmin || Sites.Contains("*") || Sites.Contains(siteId);
}

public static class PortalSession
{
    public const string CookieName = "lp_portal";
    private static readonly TimeSpan Lifetime = TimeSpan.FromHours(8);

    public static void Sign(HttpContext context, PortalIdentity identity, IDataProtector protector)
    {
        var payload = string.Join('\u001f', identity.User, identity.Name, identity.Role, string.Join(',', identity.Sites));
        var token = protector.Protect(payload);
        context.Response.Cookies.Append(CookieName, token, new CookieOptions
        {
            HttpOnly = true,
            SameSite = SameSiteMode.Lax,
            Secure = context.Request.IsHttps,
            Path = "/",
            MaxAge = Lifetime,
        });
    }

    public static void Clear(HttpContext context) =>
        context.Response.Cookies.Delete(CookieName, new CookieOptions { Path = "/" });

    public static PortalIdentity? Read(HttpContext context, IDataProtector protector)
    {
        if (!context.Request.Cookies.TryGetValue(CookieName, out var token) || string.IsNullOrEmpty(token))
            return null;
        try
        {
            var payload = protector.Unprotect(token);
            var parts = payload.Split('\u001f');
            if (parts.Length < 4) return null;
            return new PortalIdentity
            {
                User = parts[0],
                Name = parts[1],
                Role = parts[2],
                Sites = parts[3].Length == 0 ? new List<string>() : parts[3].Split(',').ToList(),
            };
        }
        catch (CryptographicException)
        {
            return null;
        }
        catch (FormatException)
        {
            return null;
        }
    }

    public static bool VerifyPassword(string given, string expected)
    {
        var a = SHA256.HashData(Encoding.UTF8.GetBytes(given));
        var b = SHA256.HashData(Encoding.UTF8.GetBytes(expected));
        return CryptographicOperations.FixedTimeEquals(a, b);
    }
}

/// <summary>到期判定由服务端负责：网页不推断，站端也不决定过期。</summary>
public sealed class ExpirySweeper : BackgroundService
{
    private readonly IJobStore _store;
    private readonly ILogger<ExpirySweeper> _logger;

    public ExpirySweeper(IJobStore store, ILogger<ExpirySweeper> logger)
    {
        _store = store;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var expired = await _store.ExpireJobsAsync(DateTimeOffset.UtcNow, stoppingToken);
                if (expired > 0) _logger.LogInformation("过期作业 {Count} 条", expired);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "过期扫描失败");
            }
            try { await Task.Delay(TimeSpan.FromSeconds(15), stoppingToken); }
            catch (OperationCanceledException) { break; }
        }
    }
}
