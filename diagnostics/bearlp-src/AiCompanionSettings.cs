using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;

namespace bearlp
{
    internal sealed class CompanionOptions
    {
        public bool Enabled { get; set; } = true;
        public bool OnlineEnabled { get; set; }
        public string Endpoint { get; set; } = "https://api.openai.com/v1/chat/completions";
        public string Model { get; set; } = "";
        [ScriptIgnore] public string ApiKey { get; set; } = "";
        public bool ShareLayout { get; set; }
        public bool ChatterEnabled { get; set; } = true;
        public int ChatterMinutes { get; set; } = 5;
        public bool SuggestionsEnabled { get; set; } = true;
        public double PositionX { get; set; } = .86;
        public double PositionY { get; set; } = .72;
        internal CompanionOptions Clone() { return (CompanionOptions)MemberwiseClone(); }
    }

    internal static class CompanionSettings
    {
        private static readonly object Gate = new object();
        private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("bearlp.ai-companion.v1");
        internal static string StorageDirectoryOverride { get; set; }
        internal static string LastWarning { get; private set; }
        internal static event EventHandler Changed;
        private static string SettingsPath => Path.Combine(StorageDirectoryOverride ?? BrandCompatibility.UserDataRoot, "ai-companion-v1.json");

        // Deliberately separate from CompanionOptions: plaintext credentials are never serialized.
        private sealed class StoredOptions
        {
            public int Format { get; set; }
            public bool Enabled { get; set; }
            public bool OnlineEnabled { get; set; }
            public string Endpoint { get; set; }
            public string Model { get; set; }
            public string ProtectedApiKey { get; set; }
            public bool ShareLayout { get; set; }
            public bool ChatterEnabled { get; set; }
            public int ChatterMinutes { get; set; }
            public bool SuggestionsEnabled { get; set; }
            public double PositionX { get; set; }
            public double PositionY { get; set; }
        }

        internal static CompanionOptions Load()
        {
            lock (Gate)
            {
                LastWarning = null;
                try
                {
                    string path = SettingsPath;
                    BrandCompatibility.AssertNoLinks(path);
                    if (!File.Exists(path)) return new CompanionOptions();
                    if (new FileInfo(path).Length > 32768) throw new InvalidDataException();
                    var stored = Serializer().Deserialize<StoredOptions>(File.ReadAllText(path, Encoding.UTF8));
                    if (stored == null || stored.Format != 1 || (stored.ProtectedApiKey ?? "").Length > 16384)
                        throw new InvalidDataException();
                    string key = "";
                    if (!string.IsNullOrEmpty(stored.ProtectedApiKey))
                    {
                        byte[] bytes = ProtectedData.Unprotect(Convert.FromBase64String(stored.ProtectedApiKey), Entropy, DataProtectionScope.CurrentUser);
                        try { key = Encoding.UTF8.GetString(bytes); }
                        finally { Array.Clear(bytes, 0, bytes.Length); }
                    }
                    var result = new CompanionOptions {
                        Enabled = stored.Enabled, OnlineEnabled = stored.OnlineEnabled, Endpoint = stored.Endpoint ?? "",
                        Model = stored.Model ?? "", ApiKey = key, ShareLayout = stored.ShareLayout,
                        ChatterEnabled = stored.ChatterEnabled, ChatterMinutes = stored.ChatterMinutes,
                        SuggestionsEnabled = stored.SuggestionsEnabled, PositionX = stored.PositionX, PositionY = stored.PositionY
                    };
                    Validate(result);
                    return result;
                }
                catch (Exception error) when (error is IOException || error is InvalidDataException || error is UnauthorizedAccessException ||
                    error is ArgumentException || error is InvalidOperationException || error is CryptographicException ||
                    error is FormatException || error is System.Security.SecurityException)
                {
                    LastWarning = UiText.Get("AI 伙伴配置无法读取，已暂用本地默认设置；请打开设置核对并重新保存。");
                    return new CompanionOptions();
                }
            }
        }

        internal static void Validate(CompanionOptions options)
        {
            if (options == null) throw new ArgumentException(UiText.Get("伙伴设置不能为空。"));
            if (options.ChatterMinutes < 1 || options.ChatterMinutes > 120)
                throw new ArgumentException(UiText.Get("熊语间隔应为 1～120 分钟。"));
            if (!FinitePosition(options.PositionX) || !FinitePosition(options.PositionY))
                throw new ArgumentException(UiText.Get("伙伴位置无效，请重置位置。"));
            string endpoint = options.Endpoint ?? "", model = options.Model ?? "", key = options.ApiKey ?? "";
            if (endpoint.Length > 2048 || model.Length > 200 || key.Length > 4096)
                throw new ArgumentException(UiText.Get("AI 接口配置过长，请核对地址、模型和密钥。"));
            if (endpoint.Any(char.IsControl) || model.Any(char.IsControl) || key.Any(c => c <= 32 || c >= 127))
                throw new ArgumentException(UiText.Get("接口配置含不支持的字符，请重新填写。"));
            // Offline users may keep an unfinished address while they continue using local replies.
            if (options.OnlineEnabled && !string.IsNullOrWhiteSpace(endpoint)) AiCompanionClient.ResolveEndpoint(endpoint);
            if (options.OnlineEnabled && (string.IsNullOrWhiteSpace(endpoint) || string.IsNullOrWhiteSpace(model) || string.IsNullOrWhiteSpace(key)))
                throw new ArgumentException(UiText.Get("启用在线 AI 前，请填写 API 地址、模型名称和密钥。"));
        }

        private static bool FinitePosition(double value) { return !double.IsNaN(value) && !double.IsInfinity(value) && value >= 0 && value <= 1; }
        private static JavaScriptSerializer Serializer() { return new JavaScriptSerializer { MaxJsonLength = 32768, RecursionLimit = 12 }; }

        internal static void Save(CompanionOptions options)
        {
            Validate(options);
            lock (Gate)
            {
                var snapshot = options.Clone();
                string protectedKey = "";
                if (!string.IsNullOrEmpty(snapshot.ApiKey))
                {
                    byte[] bytes = Encoding.UTF8.GetBytes(snapshot.ApiKey);
                    try { protectedKey = Convert.ToBase64String(ProtectedData.Protect(bytes, Entropy, DataProtectionScope.CurrentUser)); }
                    finally { Array.Clear(bytes, 0, bytes.Length); }
                }
                var stored = new StoredOptions {
                    Format = 1, Enabled = snapshot.Enabled, OnlineEnabled = snapshot.OnlineEnabled,
                    Endpoint = snapshot.Endpoint ?? "", Model = snapshot.Model ?? "", ProtectedApiKey = protectedKey,
                    ShareLayout = snapshot.ShareLayout, ChatterEnabled = snapshot.ChatterEnabled,
                    ChatterMinutes = snapshot.ChatterMinutes, SuggestionsEnabled = snapshot.SuggestionsEnabled,
                    PositionX = snapshot.PositionX, PositionY = snapshot.PositionY
                };
                string path = SettingsPath;
                BrandCompatibility.AssertNoLinks(path);
                string json = Serializer().Serialize(stored);
                TemplateExporter.WriteAtomic(path, temporary => File.WriteAllText(temporary, json, new UTF8Encoding(false)));
                LastWarning = null;
            }
            var handlers = Changed;
            if (handlers != null) handlers(null, EventArgs.Empty);
        }
    }
}
