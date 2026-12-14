using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;

namespace bearlp
{
    // This setting changes presentation only. Never change CurrentCulture, template data or CLI output.
    internal static partial class UiText
    {
        private static readonly Dictionary<string, string> english = CreateEnglish();
        private static readonly List<MessagePattern> messagePatterns = CreatePatterns();
        private static string language = "zh-CN";
        private static string preferencePath;
        internal static bool IsEnglish { get { return language == "en"; } }
        internal static string CurrentLanguage { get { return language; } }
        internal static string PreferencePath { get { return preferencePath ?? DefaultPath; } }
        private static string DefaultPath { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "bearlp", "ui-language.json"); } }

        private static Dictionary<string, string> CreateEnglish()
        {
            var result = new Dictionary<string, string>(StringComparer.Ordinal);
            AddCore(result); AddMain(result); AddDialogs(result); AddAssistant(result);
            return result;
        }

        internal static string Get(string source)
        {
            if (!IsEnglish || string.IsNullOrEmpty(source)) return source;
            string value;
            if (english.TryGetValue(source, out value)) return value;
            if (source.Length <= 16384)
                foreach (MessagePattern pattern in messagePatterns)
                    if (pattern.TryTranslate(source, out value)) return value;
            return source;
        }

        // Use only at explicit software diagnostic report boundaries, never for templates or user input.
        internal static string Report(string source)
        {
            if (!IsEnglish || string.IsNullOrEmpty(source)) return source;
            string[] lines = source.Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                bool cr = lines[i].EndsWith("\r", StringComparison.Ordinal);
                string line = cr ? lines[i].Substring(0, lines[i].Length - 1) : lines[i];
                if (line.StartsWith("  ★ 阻止提交：", StringComparison.Ordinal))
                    lines[i] = "  ★ Submission blocked: " + Get(line.Substring("  ★ 阻止提交：".Length));
                else if (line.StartsWith("  · 提示：", StringComparison.Ordinal))
                    lines[i] = "  · Note: " + Get(line.Substring("  · 提示：".Length));
                else lines[i] = Get(line);
                if (cr) lines[i] += "\r";
            }
            return string.Join("\n", lines);
        }

        private static List<MessagePattern> CreatePatterns()
        {
            var formats = new List<KeyValuePair<string, string>>();
            AddCorePatterns(formats); AddMainPatterns(formats); AddDialogPatterns(formats);
            formats.Sort((a, b) => Regex.Replace(b.Key, @"\{\d+\}", "").Length.CompareTo(Regex.Replace(a.Key, @"\{\d+\}", "").Length));
            var result = new List<MessagePattern>();
            foreach (var format in formats) result.Add(new MessagePattern(format.Key, format.Value));
            return result;
        }

        private sealed class MessagePattern
        {
            private readonly string prefix, translation;
            private readonly Regex expression;
            internal MessagePattern(string source, string target)
            {
                translation = target;
                var pattern = new StringBuilder("\\A");
                int offset = 0;
                var seen = new HashSet<string>();
                var placeholders = Regex.Matches(source, @"\{(\d+)\}");
                prefix = placeholders.Count == 0 ? source : source.Substring(0, placeholders[0].Index);
                foreach (Match placeholder in placeholders)
                {
                    pattern.Append(Regex.Escape(source.Substring(offset, placeholder.Index - offset)));
                    string group = "p" + placeholder.Groups[1].Value;
                    pattern.Append(seen.Add(group) ? "(?<" + group + ">.*?)" : "\\k<" + group + ">");
                    offset = placeholder.Index + placeholder.Length;
                }
                pattern.Append(Regex.Escape(source.Substring(offset))).Append("\\z");
                expression = new Regex(pattern.ToString(), RegexOptions.Singleline | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(30));
            }
            internal bool TryTranslate(string source, out string value)
            {
                value = null;
                if (!source.StartsWith(prefix, StringComparison.Ordinal)) return false;
                try
                {
                    Match match = expression.Match(source);
                    if (!match.Success) return false;
                    value = Regex.Replace(translation, @"\{(\d+)\}", m => match.Groups["p" + m.Groups[1].Value].Value);
                    return true;
                }
                catch (RegexMatchTimeoutException) { return false; }
            }
        }

        internal static void Initialize(string path = null)
        {
            preferencePath = path ?? DefaultPath;
            language = ReadPreference(preferencePath);
            Thread.CurrentThread.CurrentUICulture = CultureInfo.GetCultureInfo(IsEnglish ? "en-US" : "zh-CN");
            UiPropertyLocalization.Initialize();
        }

        internal static string ReadPreference(string path)
        {
            try
            {
                var file = new FileInfo(path);
                if (!file.Exists || file.Length > 1024 || (file.Attributes & FileAttributes.ReparsePoint) != 0) return "zh-CN";
                var data = new JavaScriptSerializer { MaxJsonLength = 1024 }.Deserialize<Dictionary<string, object>>(File.ReadAllText(path, Encoding.UTF8));
                object selected;
                return data != null && data.TryGetValue("language", out selected) && selected is string && (string)selected == "en" ? "en" : "zh-CN";
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException || ex is InvalidOperationException || ex is NotSupportedException || ex is System.Security.SecurityException)
            {
                return "zh-CN";
            }
        }

        internal static void SavePreference(string selected)
        {
            if (selected != "zh-CN" && selected != "en") throw new ArgumentException("Unknown interface language.", "selected");
            string path = PreferencePath;
            string parent = Path.GetDirectoryName(path);
            Directory.CreateDirectory(parent);
            if ((File.GetAttributes(parent) & FileAttributes.ReparsePoint) != 0 ||
                (File.Exists(path) && (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0))
                throw new IOException("The language settings path is not a regular file location.");
            string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(temporary, "{\"language\":\"" + selected + "\"}", new UTF8Encoding(false));
                if (File.Exists(path)) File.Replace(temporary, path, null);
                else File.Move(temporary, path);
            }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
        }
    }
}
