using System;
using System.IO;

namespace bearlp
{
    public static class TemplateExporter
    {
        public static void ExportXml(LabelSpec source, string path)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            RequireExtension(path, ".xml");
            var copy = source.Clone();
            string error = copy.Validate();
            if (error != null) throw new InvalidDataException(error);
            copy.Save(path);
        }

        public static void ExportBtw(LabelSpec source, string path)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            RequireExtension(path, ".btw");
            var copy = source.Clone();
            string error = copy.Validate();
            if (error != null) throw new InvalidDataException(error);
            WriteAtomic(path, temporary => BarTenderExporter.Export(copy, temporary));
        }

        internal static void WriteAtomic(string path, Action<string> write)
        {
            string destination = Path.GetFullPath(path);
            string directory = Path.GetDirectoryName(destination);
            Directory.CreateDirectory(directory);
            string pending = Path.Combine(directory, ".bearlp-export-" + Guid.NewGuid().ToString("N") + "-" + Path.GetFileName(destination));
            try
            {
                write(pending);
                if (!File.Exists(pending) || new FileInfo(pending).Length == 0)
                    throw new IOException("导出未生成有效文件。");
                if (File.Exists(destination)) File.Replace(pending, destination, null);
                else File.Move(pending, destination);
            }
            finally
            {
                if (File.Exists(pending)) File.Delete(pending);
            }
        }

        internal static void RequireExtension(string path, string extension)
        {
            if (string.IsNullOrWhiteSpace(path) ||
                !string.Equals(Path.GetExtension(path), extension, StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("请选择以 " + extension + " 结尾的导出文件名。", nameof(path));
        }
    }
}
