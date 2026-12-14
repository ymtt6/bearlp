using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;

namespace bearlp
{
    internal static class TemplateWorkspace
    {
        private const int RecentLimit = 8;
        private const int MaxPreferenceBytes = 262144;
        internal static string StorageDirectoryOverride { get; set; }
        private static string PreferencePath => Path.Combine(StorageDirectoryOverride ??
            BrandCompatibility.UserDataRoot, "workspaces.json");

        private sealed class Preferences
        {
            public int Version { get; set; }
            public string[] Recent { get; set; }
        }

        private static string NormalizeRecent(string directory)
        {
            if (string.IsNullOrWhiteSpace(directory) || directory.Any(char.IsControl)) return null;
            try
            {
                if (!Path.IsPathRooted(directory)) return null;
                string full = Path.GetFullPath(directory);
                return full.Length > Path.GetPathRoot(full).Length
                    ? full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) : full;
            }
            catch (Exception ex) when (ex is ArgumentException || ex is NotSupportedException || ex is IOException) { return null; }
        }

        internal static string[] GetRecent()
        {
            try
            {
                string path = PreferencePath;
                if (!File.Exists(path) || new FileInfo(path).Length > MaxPreferenceBytes) return new string[0];
                var content = new JavaScriptSerializer().Deserialize<Preferences>(File.ReadAllText(path, new UTF8Encoding(false, true)));
                if (content == null || content.Version != 1 || content.Recent == null) return new string[0];
                // Missing removable drives remain selectable, never opened automatically.
                return content.Recent.Select(NormalizeRecent).Where(p => p != null)
                    .Distinct(StringComparer.OrdinalIgnoreCase).Take(RecentLimit).ToArray();
            }
            catch { return new string[0]; }
        }

        internal static bool Remember(string directory)
        {
            string temporary = null;
            try
            {
                string full = NormalizeRecent(directory);
                if (full == null) return false;
                string[] recent = new[] { full }.Concat(GetRecent()).Distinct(StringComparer.OrdinalIgnoreCase).Take(RecentLimit).ToArray();
                string json = new JavaScriptSerializer().Serialize(new Preferences { Version = 1, Recent = recent });
                if (Encoding.UTF8.GetByteCount(json) > MaxPreferenceBytes) return false;
                string path = Path.GetFullPath(PreferencePath);
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
                using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    byte[] bytes = new UTF8Encoding(false).GetBytes(json);
                    stream.Write(bytes, 0, bytes.Length);
                    stream.Flush(true);
                }
                if (File.Exists(path)) File.Replace(temporary, path, null);
                else File.Move(temporary, path);
                return true;
            }
            catch { return false; }
            finally { if (temporary != null) try { if (File.Exists(temporary)) File.Delete(temporary); } catch { } }
        }
    }
}
