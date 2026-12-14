using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace bearlp
{
    // Per-user presentation preferences only; never persist fields, endpoints or credentials.
    internal static class NavOrderStore
    {
        internal static string StorageDirectoryOverride { get; set; }
        private static readonly Encoding Utf8 = new UTF8Encoding(false, true);
        private const int MaxPreferenceBytes = 65536;
        private const int MaxKeys = 256;

        internal static bool ValidProfile(string profile)
        {
            return !string.IsNullOrEmpty(profile) && profile.Length <= 32 &&
                profile.All(c => (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '-');
        }

        private static bool ValidKey(string key)
        {
            return !string.IsNullOrWhiteSpace(key) && key.Length <= 128 &&
                key == key.Trim() && !key.Any(char.IsControl);
        }

        internal static string PreferencePath(string profile)
        {
            if (!ValidProfile(profile)) throw new ArgumentException("Invalid navigation preference profile.");
            string directory = StorageDirectoryOverride ?? BrandCompatibility.UserDataRoot;
            return Path.Combine(Path.GetFullPath(directory), "navigation-" + profile + ".txt");
        }

        // Ignore removed/foreign keys and append new navigation items in their default order.
        internal static string[] Reconcile(IEnumerable<string> preferred, IEnumerable<string> defaults)
        {
            string[] known = (defaults ?? Enumerable.Empty<string>()).Where(ValidKey)
                .Distinct(StringComparer.Ordinal).Take(MaxKeys).ToArray();
            var available = new HashSet<string>(known, StringComparer.Ordinal);
            var seen = new HashSet<string>(StringComparer.Ordinal);
            return (preferred ?? Enumerable.Empty<string>()).Concat(known)
                .Where(key => key != null && available.Contains(key) && seen.Add(key)).ToArray();
        }

        internal static string[] Load(string profile, IEnumerable<string> defaults)
        {
            string[] fallback = Reconcile(null, defaults);
            try
            {
                string path = PreferencePath(profile);
                if (!File.Exists(path)) return fallback;
                using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read,
                    FileShare.ReadWrite | FileShare.Delete))
                {
                    if (stream.Length > MaxPreferenceBytes) return fallback;
                    using (var reader = new StreamReader(stream, Utf8, true))
                    {
                        var keys = new List<string>();
                        string line;
                        while ((line = reader.ReadLine()) != null)
                        {
                            if (keys.Count >= MaxKeys || !ValidKey(line)) return fallback;
                            keys.Add(line);
                        }
                        return Reconcile(keys, fallback);
                    }
                }
            }
            catch { return fallback; } // Missing permissions or malformed preferences never break navigation.
        }

        internal static bool Save(string profile, IEnumerable<string> keys)
        {
            string temporary = null;
            try
            {
                string[] order = (keys ?? Enumerable.Empty<string>()).ToArray();
                if (order.Length > MaxKeys || order.Any(key => !ValidKey(key))) return false;
                order = order.Distinct(StringComparer.Ordinal).ToArray();
                int newlineBytes = Utf8.GetByteCount(Environment.NewLine);
                if (order.Sum(key => Utf8.GetByteCount(key) + newlineBytes) > MaxPreferenceBytes) return false;
                string path = PreferencePath(profile);
                string directory = Path.GetDirectoryName(path);
                Directory.CreateDirectory(directory);
                temporary = Path.Combine(directory, ".navigation-" + profile + "-" + Guid.NewGuid().ToString("N") + ".tmp");
                using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    using (var writer = new StreamWriter(stream, Utf8, 1024, true))
                    {
                        foreach (string key in order) writer.WriteLine(key);
                        writer.Flush();
                    }
                    stream.Flush(true);
                }
                if (File.Exists(path)) File.Replace(temporary, path, null);
                else File.Move(temporary, path);
                return true;
            }
            catch { return false; }
            finally
            {
                if (temporary != null)
                    try { if (File.Exists(temporary)) File.Delete(temporary); } catch { }
            }
        }

        internal static bool Clear(string profile)
        {
            try { File.Delete(PreferencePath(profile)); return true; }
            catch { return false; }
        }
    }
}
