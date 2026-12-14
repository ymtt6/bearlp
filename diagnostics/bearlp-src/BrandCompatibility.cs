using System;
using System.IO;
using System.Threading;

namespace bearlp
{
    // Old names are used only to recover data from installations predating the rename.
    internal static class BrandCompatibility
    {
        internal const string LegacyBrand = "LabelPrint";
        private static readonly object Gate = new object();
        private static string userRoot;

        internal static string UserDataRoot
        {
            get
            {
                lock (Gate)
                {
                    if (userRoot == null)
                    {
                        string parent = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                        string target = Path.Combine(parent, "bearlp");
                        MigrateUserData(Path.Combine(parent, LegacyBrand), target);
                        userRoot = target;
                    }
                    return userRoot;
                }
            }
        }

        internal static void AssertNoLinks(string path)
        {
            for (string p = Path.GetFullPath(path); p != null; p = Path.GetDirectoryName(p))
                if ((Directory.Exists(p) || File.Exists(p)) && (File.GetAttributes(p) & FileAttributes.ReparsePoint) != 0)
                    throw new IOException("用户数据迁移不支持链接路径：" + p);
        }

        internal static void MigrateUserData(string source, string target)
        {
            source = Path.GetFullPath(source); target = Path.GetFullPath(target);
            if (string.Equals(source, target, StringComparison.OrdinalIgnoreCase) ||
                target.StartsWith(source + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) ||
                source.StartsWith(target + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                throw new IOException("用户数据迁移源和目标必须为独立目录。");
            AssertNoLinks(source); AssertNoLinks(target);
            if (!Directory.Exists(source)) return;
            Directory.CreateDirectory(target);
            string marker = Path.Combine(target, ".brand-migration-v1.complete");
            string lockPath = Path.Combine(target, ".brand-migration-v1.lock");
            AssertNoLinks(lockPath); AssertNoLinks(marker);
            using (var migrationLock = AcquireLock(lockPath))
            {
                if (File.Exists(marker)) return;
                CopyMissing(source, target, true);
                using (var complete = new FileStream(marker, FileMode.CreateNew, FileAccess.Write, FileShare.Read))
                    complete.Flush(true);
            }
        }

        private static FileStream AcquireLock(string path)
        {
            for (int attempt = 0; ; attempt++)
            {
                try { return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
                catch (IOException) { if (attempt >= 100) throw; Thread.Sleep(50); }
            }
        }

        private static void CopyMissing(string source, string target, bool userRoot = false)
        {
            AssertNoLinks(source); AssertNoLinks(target);
            Directory.CreateDirectory(target);
            foreach (string file in Directory.GetFiles(source))
            {
                AssertNoLinks(file);
                string destination = Path.Combine(target, Path.GetFileName(file));
                AssertNoLinks(destination);
                if (!File.Exists(destination)) File.Copy(file, destination, false);
            }
            foreach (string directory in Directory.GetDirectories(source))
            {
                // Connector owns its dispatch migration and completion marker. Do not resurrect
                // records it has already migrated and later removed.
                if (userRoot && string.Equals(Path.GetFileName(directory), "dispatch", StringComparison.OrdinalIgnoreCase)) continue;
                CopyMissing(directory, Path.Combine(target, Path.GetFileName(directory)));
            }
        }

        internal static string DefaultSettingsPath(string directory)
        {
            string current = Path.Combine(directory, "bearlp.settings.xml");
            string previous = Path.Combine(directory, LegacyBrand + ".settings.xml");
            if (!File.Exists(current) && File.Exists(previous))
            {
                AssertNoLinks(previous); AssertNoLinks(current);
                File.Copy(previous, current, false);
            }
            return current;
        }

        internal static bool IsLegacyStationRuntime(string runtime)
        {
            return string.Equals(runtime, Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                "CETA-" + LegacyBrand + "-193", "Runtime"), StringComparison.OrdinalIgnoreCase);
        }
    }
}
