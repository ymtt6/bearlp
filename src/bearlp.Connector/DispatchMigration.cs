namespace bearlp.Connector;

/// <summary>Preserve existing dispatch/reconciliation records when adopting the new brand directory.</summary>
public static class DispatchMigration
{
    private const string MarkerName = ".brand-dispatch-migration-v1.complete";
    private const string LockName = ".brand-dispatch-migration-v1.lock";

    public static string ResolveDefaultDirectory(string localAppData)
    {
        var directory = Path.GetFullPath(Path.Combine(localAppData, "bearlp", "dispatch"));
        // Compatibility input only: never write or delete records in the former product directory.
        var previous = Path.GetFullPath(Path.Combine(localAppData, "LabelPrint", "dispatch"));
        AssertNoReparsePath(previous);
        AssertNoReparsePath(directory);
        if (Directory.Exists(previous))
        {
            Directory.CreateDirectory(directory);
            var marker = Path.Combine(directory, MarkerName);
            var lockPath = Path.Combine(directory, LockName);
            AssertNoReparsePath(marker);
            AssertNoReparsePath(lockPath);
            using var migrationLock = AcquireLock(lockPath);
            if (!File.Exists(marker))
            {
                CopyMissing(previous, directory);
                // Mark completion only after every old record has been considered successfully.
                using var complete = new FileStream(marker, FileMode.CreateNew, FileAccess.Write, FileShare.Read);
                complete.Flush(true);
            }
        }
        return directory;
    }

    private static FileStream AcquireLock(string path)
    {
        for (var attempt = 0; ; attempt++)
        {
            AssertNoReparsePath(path);
            try { return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
            catch (IOException)
            {
                if (attempt >= 100) throw;
                Thread.Sleep(50);
            }
        }
    }

    private static void CopyMissing(string source, string destination)
    {
        AssertNoReparsePath(source);
        AssertNoReparsePath(destination);
        Directory.CreateDirectory(destination);
        foreach (var entry in Directory.EnumerateFileSystemEntries(source))
        {
            if (Path.GetFileName(entry) is MarkerName or LockName) continue;
            AssertNoReparsePath(entry);
            var target = Path.Combine(destination, Path.GetFileName(entry));
            AssertNoReparsePath(target);
            if ((File.GetAttributes(entry) & FileAttributes.Directory) != 0)
            {
                if (File.Exists(target)) throw new IOException("派发记录迁移遇到文件与目录冲突。");
                CopyMissing(entry, target);
            }
            else
            {
                if (Directory.Exists(target)) throw new IOException("派发记录迁移遇到文件与目录冲突。");
                if (File.Exists(target)) continue;
                try { File.Copy(entry, target, false); }
                catch (IOException) when (File.Exists(target))
                {
                    // Another process may have copied or saved this record first. Keep that record.
                    AssertNoReparsePath(target);
                }
            }
        }
    }

    private static void AssertNoReparsePath(string path)
    {
        string? current = Path.GetFullPath(path);
        while (current != null)
        {
            try
            {
                if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                    throw new IOException("派发记录迁移不接受链接或重解析点。");
            }
            catch (FileNotFoundException) { }
            catch (DirectoryNotFoundException) { }
            current = Path.GetDirectoryName(current);
        }
    }
}
