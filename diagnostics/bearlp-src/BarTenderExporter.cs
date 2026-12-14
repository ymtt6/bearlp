using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Xml;

namespace bearlp
{
    internal static class BarTenderExporter
    {
        // BarTender's published COM enumeration values, kept local to avoid an SDK deployment dependency.
        private const int UnitsMillimeters = 3;
        private const int PictureObject = 6;
        private const int DoNotSaveChanges = 1;
        private sealed class ExportOperation
        {
            internal volatile bool Cancelled;
            internal volatile int OwnedProcessId;
            internal Exception Failure;
        }

        internal static bool IsAvailable => Type.GetTypeFromProgID("BarTender.Application", false) != null;

        // Native BTW containing one self-contained design image. It never submits a print job.
        internal static void Export(LabelSpec spec, string path)
        {
            if (spec == null) throw new ArgumentNullException(nameof(spec));
            if (!string.Equals(Path.GetExtension(path), ".btw", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("请选择 .btw 文件。");
            string problem = spec.Validate();
            if (problem != null) throw new InvalidOperationException(problem);
            if (!IsAvailable)
                throw new InvalidOperationException("原生 BTW 导出需要本机安装并授权 BarTender Designer 12.1 或更高版本。");

            var snapshot = spec.Clone();
            string imageBase64;
            int dpi = snapshot.PreviewDpi;
            if (dpi < 72 || dpi > 1200) throw new InvalidOperationException("模板输出 DPI 应为 72～1200。");
            using (var image = CreateDesignImage(snapshot, dpi))
            using (var stream = new MemoryStream())
            {
                image.Save(stream, ImageFormat.Png);
                imageBase64 = Convert.ToBase64String(stream.ToArray());
            }
            string destination = Path.GetFullPath(path);
            string directory = Path.GetDirectoryName(destination);
            Directory.CreateDirectory(directory);
            string pending = Path.Combine(directory, ".bearlp-" + Guid.NewGuid().ToString("N") + ".btw");
            var operation = new ExportOperation();
            var existing = new HashSet<int>(Process.GetProcessesByName("BarTend").Select(process => process.Id));
            var worker = new Thread(() =>
            {
                try { SaveNativeDocument(snapshot, imageBase64, pending, existing, operation); }
                catch (Exception ex) { operation.Failure = ex; }
                finally
                {
                    if (operation.Cancelled) TryDelete(pending);
                }
            });
            worker.IsBackground = true;
            worker.SetApartmentState(ApartmentState.STA);
            worker.Start();
            try
            {
                if (!worker.Join(TimeSpan.FromMinutes(2)))
                {
                    operation.Cancelled = true;
                    int id = operation.OwnedProcessId;
                    if (id > 0 && !existing.Contains(id))
                    {
                        try { using (var process = Process.GetProcessById(id)) process.Kill(); }
                        catch (ArgumentException) { }
                        catch (InvalidOperationException) { }
                    }
                    throw new IOException("BarTender 导出超时，请检查本机 BarTender 授权或启动提示后重试。");
                }
                if (operation.Failure != null)
                    throw new InvalidOperationException("BarTender 未完成 BTW 导出：" + operation.Failure.Message, operation.Failure);
                if (!File.Exists(pending) || new FileInfo(pending).Length == 0)
                    throw new IOException("BarTender 未生成有效 BTW 文件。");
                if (File.Exists(destination)) File.Replace(pending, destination, null);
                else File.Move(pending, destination);
            }
            finally { TryDelete(pending); }
        }

        private static Bitmap CreateDesignImage(LabelSpec spec, int dpi)
        {
            var data = new LabelData();
            if (spec.GenericLayout != null)
            {
                data.Fields = new Dictionary<string, string>(StringComparer.Ordinal);
                data.PreviewSampleFields = new HashSet<string>(StringComparer.Ordinal);
                foreach (string field in spec.GenericLayout.FieldNames())
                {
                    data.Fields[field] = spec.GenericLayout.SampleFor(field);
                    data.PreviewSampleFields.Add(field);
                }
            }
            else if (spec.AfterSalesQr != null)
            {
                data.QrContent = "https://example.invalid/bearlp/sample";
                data.CustomerSku = "SKU-DEMO001";
                data.CustomerCode = "SN-DEMO001";
            }
            var cells = PrintService.BuildPages(spec, PrintService.BuildBatch(data, 1, 0))[0];
            var image = LabelRenderer.RenderPageBitmap(spec, cells, dpi, out var info);
            if (spec.PrintRotationDegrees != 0)
                image.RotateFlip(spec.PrintRotationDegrees == 90 ? RotateFlipType.Rotate90FlipNone :
                    spec.PrintRotationDegrees == 180 ? RotateFlipType.Rotate180FlipNone : RotateFlipType.Rotate270FlipNone);
            image.SetResolution(dpi, dpi);
            return image;
        }

        private static void SaveNativeDocument(LabelSpec spec, string imageBase64, string pending,
            HashSet<int> existing, ExportOperation operation)
        {
            dynamic application = null;
            dynamic document = null;
            dynamic formats = null;
            dynamic setup = null;
            dynamic objects = null;
            dynamic picture = null;
            bool ownsApplication = false;
            string phase = "启动 BarTender";
            try
            {
                application = Activator.CreateInstance(Type.GetTypeFromProgID("BarTender.Application", true));
                int processId = (int)application.ProcessId;
                ownsApplication = !existing.Contains(processId);
                if (ownsApplication) operation.OwnedProcessId = processId;
                Version version;
                if (!Version.TryParse((string)application.Version, out version) || version < new Version(12, 1))
                    throw new InvalidOperationException("此 BTW 导出路径需要 BarTender 12.1 或更高版本。");
                if (operation.Cancelled) return;
                phase = "创建独立文档";
                formats = application.Formats;
                document = formats.Add();
                phase = "设置页面尺寸";
                document.MeasurementUnits = UnitsMillimeters;
                setup = document.PageSetup;
                setup.LabelRows = 1;
                setup.LabelColumns = 1;
                setup.LabelSizeManual = true;
                SetDimension(setup, "PaperWidth", spec.PrintWidthMm);
                SetDimension(setup, "PaperHeight", spec.PrintHeightMm);
                SetDimension(setup, "MarginLeft", 0);
                SetDimension(setup, "MarginRight", 0);
                SetDimension(setup, "MarginTop", 0);
                SetDimension(setup, "MarginBottom", 0);
                SetDimension(setup, "LabelWidth", spec.PrintWidthMm);
                SetDimension(setup, "LabelHeight", spec.PrintHeightMm);

                phase = "创建版面图片";
                objects = document.Objects;
                picture = objects.Create(PictureObject);
                var configuration = new XmlDocument { XmlResolver = null };
                var root = configuration.CreateElement("Picture");
                configuration.AppendChild(root);
                root.SetAttribute("Name", "bearlp-page");
                root.SetAttribute("SourceType", "DataSourced");
                root.SetAttribute("PictureSource", "Base64");
                root.SetAttribute("ReferencePoint", "TopLeft");
                root.SetAttribute("Position.X", "0 mm");
                root.SetAttribute("Position.Y", "0 mm");
                root.SetAttribute("Width", Millimeters(spec.PrintWidthMm));
                root.SetAttribute("Height", Millimeters(spec.PrintHeightMm));
                phase = "配置内嵌图片";
                picture.SetXML(configuration.OuterXml);
                var data = new XmlDocument { XmlResolver = null };
                data.LoadXml((string)objects.ExportDataSourceValuesToXML());
                var value = data.SelectSingleNode("/Command/DataMerge/Object[@Name='bearlp-page']/SubString/Value") as XmlElement;
                if (value == null) throw new InvalidOperationException("BarTender 未创建图片数据源。");
                value.SetAttribute("Encoding", "base64");
                value.InnerText = Convert.ToBase64String(Encoding.Unicode.GetBytes(imageBase64));
                phase = "写入内嵌图片数据";
                if (!(bool)objects.ImportDataSourceValuesFromXML(data.OuterXml))
                    throw new InvalidOperationException("BarTender 未能嵌入标签图片。");
                if (operation.Cancelled) return;
                phase = "保存 BTW";
                document.SaveAs(pending, false);
                document.Close(DoNotSaveChanges);
                Release((object)document);
                document = null;
                if (operation.Cancelled) return;
                phase = "重新打开 BTW";
                document = formats.Open(pending, false, "");
                phase = "校验重开后的图片数据";
                Release((object)objects);
                objects = document.Objects;
                if ((int)objects.Count != 1)
                    throw new InvalidDataException("BTW 重开后版面对象数量不符。");
                var persisted = new XmlDocument { XmlResolver = null };
                persisted.LoadXml((string)objects.ExportDataSourceValuesToXML());
                var persistedValue = persisted.SelectSingleNode("/Command/DataMerge/Object[@Name='bearlp-page']/SubString/Value");
                if (persistedValue == null || Encoding.Unicode.GetString(Convert.FromBase64String(persistedValue.InnerText)) != imageBase64)
                    throw new InvalidDataException("BTW 重开后的内嵌图片数据不完整。");
                Release((object)setup);
                setup = document.PageSetup;
                double paperWidth = GetDimension(setup, "PaperWidth");
                double paperHeight = GetDimension(setup, "PaperHeight");
                double labelWidth = GetDimension(setup, "LabelWidth");
                double labelHeight = GetDimension(setup, "LabelHeight");
                if (Math.Abs(labelWidth - spec.PrintWidthMm) > 0.15 || Math.Abs(labelHeight - spec.PrintHeightMm) > 0.15)
                    throw new InvalidDataException(string.Format(CultureInfo.InvariantCulture,
                        "BarTender 页面尺寸 {0:0.###}×{1:0.###} mm、标签尺寸 {2:0.###}×{3:0.###} mm 与模板 {4:0.###}×{5:0.###} mm 不一致。",
                        paperWidth, paperHeight, labelWidth, labelHeight, spec.PrintWidthMm, spec.PrintHeightMm));
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException(phase + "失败：" + ex.Message, ex);
            }
            finally
            {
                if (document != null) { try { document.Close(DoNotSaveChanges); } catch (COMException) { } }
                if (application != null && ownsApplication) { try { application.Quit(DoNotSaveChanges); } catch (COMException) { } }
                Release((object)picture); Release((object)objects); Release((object)setup); Release((object)document); Release((object)formats); Release((object)application);
            }
        }

        private static void SetDimension(object setup, string property, double value)
        {
            setup.GetType().InvokeMember(property, BindingFlags.SetProperty, null, setup,
                new object[] { UnitsMillimeters, (float)value }, CultureInfo.InvariantCulture);
        }

        private static double GetDimension(object setup, string property)
        {
            return Convert.ToDouble(setup.GetType().InvokeMember(property, BindingFlags.GetProperty, null, setup,
                new object[] { UnitsMillimeters }, CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
        }

        private static string Millimeters(double value) => value.ToString("0.########", CultureInfo.InvariantCulture) + " mm";

        private static void Release(object value)
        {
            if (value != null && Marshal.IsComObject(value)) Marshal.FinalReleaseComObject(value);
        }

        private static void TryDelete(string path)
        {
            try { if (File.Exists(path)) File.Delete(path); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
