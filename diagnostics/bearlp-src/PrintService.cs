using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Printing;
using System.IO;
using System.Text;

namespace bearlp
{
    internal sealed class DriverCopiesUnavailableException : InvalidOperationException
    {
        public DriverCopiesUnavailableException(string message) : base(message) { }
    }

    /// <summary>正式打印前的驱动预检明确不匹配（纸型/方向/裁切/条码），在入队前中止。</summary>
    public sealed class PaperRejectedException : InvalidOperationException
    {
        public PaperRejectedException(string message) : base(message) { }
    }

    /// <summary>打印输出：单张/连打，每页一张标签。</summary>
    public static partial class PrintService
    {
        public static List<string> GetPrinters()
        {
            List<string> list = new List<string>();
            foreach (string name in PrinterSettings.InstalledPrinters) list.Add(name);
            list.Sort(StringComparer.CurrentCulture);
            return list;
        }

        public static string GetDefaultPrinter()
        {
            try { return new PrinterSettings().PrinterName; }
            catch { return string.Empty; }
        }

        /// <summary>打开当前 Windows 打印队列的驱动首选项；浓度由驱动保存并供手动/自动打印共用。</summary>
        public static void OpenPrinterPreferences(string printerName)
        {
            if (string.IsNullOrWhiteSpace(printerName)) throw new InvalidOperationException("请先选择打印机。");
            var settings = new PrinterSettings { PrinterName = printerName };
            if (!settings.IsValid) throw new InvalidOperationException("打印机不可用：" + printerName);

            string rundll32 = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "rundll32.exe");
            var start = new ProcessStartInfo {
                FileName = rundll32,
                Arguments = "printui.dll,PrintUIEntry /e /n " + QuoteArgument(printerName),
                UseShellExecute = false
            };
            using (Process process = Process.Start(start))
            {
                if (process == null) throw new InvalidOperationException("无法打开打印机首选项。");
                process.WaitForExit();
                if (process.ExitCode != 0)
                    throw new InvalidOperationException("打印机驱动未能打开首选项（退出代码 " + process.ExitCode + "）。");
            }
        }

        private static string QuoteArgument(string value)
        {
            var result = new StringBuilder("\"");
            int backslashes = 0;
            foreach (char c in value)
            {
                if (c == '\\') { backslashes++; continue; }
                if (c == '"') result.Append('\\', backslashes * 2 + 1);
                else result.Append('\\', backslashes);
                result.Append(c);
                backslashes = 0;
            }
            return result.Append('\\', backslashes * 2).Append('"').ToString();
        }

        /// <summary>
        /// Windows 队列里的文档名。站端用它把回执和队列作业关联起来，
        /// 因此要求单行、可显示、长度受控，不改动调用方传入的语义。
        /// </summary>
        public static string NormalizeDocumentName(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return "bearlp";
            var sb = new StringBuilder(name.Length);
            foreach (char c in name.Trim())
                sb.Append(char.IsControl(c) ? ' ' : c);
            string value = sb.ToString().Trim();
            if (value.Length == 0) return "bearlp";
            return value.Length > 220 ? value.Substring(0, 220) : value;
        }

        /// <summary>
        /// 打印一组标签数据。普通拼版依次填格，同号拼版每份数据占整版。
        /// 返回每版（一次走纸）的渲染信息，便于界面回显。
        /// </summary>
        public static List<LabelRenderer.PageInfo> Print(LabelSpec spec, IList<LabelData> labels,
                                                    string printerName, string jobName, int driverCopies = 1, string templateName = null)
        {
            return PrintInternal(spec, labels, printerName, jobName, driverCopies, templateName, null, false);
        }

        public static List<LabelRenderer.PageInfo> PrintWithCalibration(LabelSpec spec, IList<LabelData> labels,
            string printerName, string jobName, PrinterCalibrationSnapshot calibration, int driverCopies = 1, string templateName = null)
        {
            return PrintInternal(spec, labels, printerName, jobName, driverCopies, templateName, calibration, true);
        }

        private static List<LabelRenderer.PageInfo> PrintInternal(LabelSpec spec, IList<LabelData> labels,
            string printerName, string jobName, int driverCopies, string templateName, PrinterCalibrationSnapshot calibration, bool explicitCalibration)
        {
            labels = FreezeTypedLabels(spec, labels);
            var history = PrintHistoryIntegration.BeginLocal(spec, labels, printerName, jobName, driverCopies);
            if (!string.IsNullOrWhiteSpace(templateName)) { history.TemplateName = templateName; new PrintHistoryStore().Save(history); }
            try {
                string queue = string.IsNullOrEmpty(printerName) ? GetDefaultPrinter() : printerName;
                if (explicitCalibration) PrinterCenterIntegration.Verify(calibration, spec, queue);
                else calibration = PrinterCenterIntegration.Resolve(spec, queue);
                PrinterCenterIntegration.Record(history, calibration);
                var result = PrintCore(spec, labels, queue, jobName, driverCopies, history, calibration);
                PrintHistoryIntegration.Update(history, "accepted", "windows-accepted");
                return result;
            } catch {
                PrintHistoryIntegration.Update(history, history.State == "sending" ? "uncertain" : "failed", "print-exception");
                throw;
            }
        }

        private static List<LabelRenderer.PageInfo> PrintCore(LabelSpec spec, IList<LabelData> labels,
                                                    string printerName, string jobName, int driverCopies, PrintHistoryRecord history, PrinterCalibrationSnapshot calibration)
        {
            if (labels == null || labels.Count == 0) throw new ArgumentException("没有要打印的数据。");
            string err = spec.Validate();
            if (err != null) throw new InvalidOperationException(err);

            string pending = spec.GenericLayout?.PendingCaptions();
            if (!string.IsNullOrEmpty(pending))
                throw new InvalidOperationException("请先在模板编辑器核对码下文字是否参与打印，并保存 XML：" + pending);

            // 正式提交前和 --probe / --print-preview 用同一套判定。
            // 使用驱动默认纸型时先按可打印区等比缩小；缩小后仍放不下或条码不满足渲染
            // 要求时，在入队前中止（此时还没有任何页面提交给 Windows 队列）。
            List<List<LabelData>> pages = BuildPages(spec, labels);
            string queue = printerName;
            if (string.IsNullOrEmpty(queue)) queue = new PrinterSettings().PrinterName;
            DriverCheck check = PrinterProbe.Inspect(spec, queue, labels);
            if (check.Blocked)
                throw new PaperRejectedException("驱动预检未通过，未提交到 Windows 队列。" + Environment.NewLine + check.Report);

            List<LabelRenderer.PageInfo> infos = new List<LabelRenderer.PageInfo>();
            int index = 0;
            string diagNote = "";

            using (PrintDocument doc = new PrintDocument())
            {
                if (!string.IsNullOrEmpty(printerName)) doc.PrinterSettings.PrinterName = printerName;
                if (!doc.PrinterSettings.IsValid)
                    throw new InvalidOperationException("打印机不可用：" + doc.PrinterSettings.PrinterName);

                if (driverCopies > 1)
                {
                    if (driverCopies > short.MaxValue || driverCopies > doc.PrinterSettings.MaximumCopies)
                        throw new DriverCopiesUnavailableException("打印驱动不支持请求的份数：" + driverCopies);
                    doc.PrinterSettings.Copies = (short)driverCopies;
                    if (doc.PrinterSettings.Copies != driverCopies)
                        throw new DriverCopiesUnavailableException("打印驱动未接受请求的份数：" + driverCopies);
                }

                doc.DocumentName = NormalizeDocumentName(jobName);
                doc.PrintController = new StandardPrintController();   // 不弹进度框
                doc.OriginAtMargins = false;                            // 坐标原点 = 可打印区左上角
                doc.DefaultPageSettings.Margins = new Margins(0, 0, 0, 0);

                diagNote = ApplyPaperSettings(doc, spec) + "；预检 " + check.Summary;

                // 提交前再按实际页面设置算一次适配，比例比预检更小时不入队。
                PrintFit fit = PrintFit.ForSettings(spec, doc.PrinterSettings, doc.DefaultPageSettings);
                if (fit.DriverPaper)
                {
                    if (fit.Blocked)
                        throw new PaperRejectedException("驱动默认纸型的可打印范围无法确认，未提交到 Windows 队列。" + Environment.NewLine + fit.Blocking);
                    if (fit.Scale + PrintFit.ShrinkEpsilon < check.Scale)
                        throw new PaperRejectedException(string.Format(
                            "页面设置在提交前变小（等比 {0} → {1}），缩小后的条码无法按预检结果保证，未提交到 Windows 队列。请重新预览后再打印。",
                            check.Fit != null ? check.Fit.ScaleText : "100%", fit.ScaleText));
                }

                // 信息绘图上下文不启动打印作业；先把整批按实际驱动 DPI 绘制一遍，
                // 避免后面某条业务数据的渲染错误在前几页已经入队后才暴露。
                using (Graphics measurement = doc.PrinterSettings.CreateMeasurementGraphics(doc.DefaultPageSettings)) {
                    if (calibration == null || !calibration.HasOffset) ValidatePagesForOutput(spec, pages, measurement.DpiX, measurement.DpiY, fit);
                    ValidateCalibratedPages(spec, pages, measurement.DpiX, measurement.DpiY, fit, doc.DefaultPageSettings, calibration);
                }

                doc.PrintPage += delegate (object sender, PrintPageEventArgs e)
                {
                    infos.Add(RenderOnePage(e.Graphics, e.PageSettings, spec, pages[index], diagNote, fit, calibration));
                    index++;
                    e.HasMorePages = index < pages.Count;
                };

                history.Queue = doc.PrinterSettings.PrinterName;
                PrintHistoryIntegration.Update(history, "sending", "driver-started");
                doc.Print();
            }

            int filled = FilledCells(spec, labels);
            if (filled > 0 && infos.Count > 0)
                infos[infos.Count - 1].Text += string.Format("  ·  末版补了 {0} 格（复用本版第 1 张，避免半版空白）", filled);

            return infos;
        }

        /// <summary>
        /// 打印预览：走与 Print 完全相同的驱动流程（同一个 Graphics、同一套坐标），
        /// 但用 PreviewPrintController 把每页截下来存成 PNG，不真的出纸。
        /// 用来验证"打印机到底会输出成什么样"，不必浪费标签。
        /// </summary>
        /// <summary>
        /// 打印自检卡：一张纸上并排四种文字渲染 + 一把细节尺。
        /// 打印路径与正式打印完全一致（同 PageUnit、同硬边距补偿），所以能代表真实效果。
        /// </summary>
        public static void PrintTestCard(LabelSpec spec, string printerName, string templateName = null)
        {
            var history = PrintHistoryIntegration.BeginLocal(spec, null, printerName, "自检卡", 1, true);
            if (!string.IsNullOrWhiteSpace(templateName)) { history.TemplateName = templateName; new PrintHistoryStore().Save(history); }
            try {
                string queue = string.IsNullOrEmpty(printerName) ? GetDefaultPrinter() : printerName;
                var calibration = PrinterCenterIntegration.Resolve(spec, queue);
                PrinterCenterIntegration.Record(history, calibration);
                PrintTestCardCore(spec, queue, history, calibration);
                PrintHistoryIntegration.Update(history, "accepted", "windows-accepted");
            } catch {
                PrintHistoryIntegration.Update(history, history.State == "sending" ? "uncertain" : "failed", "print-exception");
                throw;
            }
        }

        private static void PrintTestCardCore(LabelSpec spec, string printerName, PrintHistoryRecord history, PrinterCalibrationSnapshot calibration)
        {
            using (PrintDocument doc = new PrintDocument())
            {
                if (!string.IsNullOrEmpty(printerName)) doc.PrinterSettings.PrinterName = printerName;
                if (!doc.PrinterSettings.IsValid)
                    throw new InvalidOperationException("打印机不可用：" + doc.PrinterSettings.PrinterName);

                doc.DocumentName = "打印自检卡";
                doc.PrintController = new StandardPrintController();
                doc.OriginAtMargins = false;
                doc.DefaultPageSettings.Margins = new Margins(0, 0, 0, 0);
                ApplyPaperSettings(doc, spec);
                using (Graphics measurement = doc.PrinterSettings.CreateMeasurementGraphics(doc.DefaultPageSettings))
                    ValidateCalibratedTestCard(spec, measurement.DpiX, measurement.DpiY, doc.DefaultPageSettings, calibration);

                doc.PrintPage += delegate (object sender, PrintPageEventArgs e)
                {
                    Graphics g = e.Graphics;
                    g.PageUnit = GraphicsUnit.Pixel;
                    g.PageScale = 1f;
                    if (calibration != null) calibration.ApplyToGraphics(g);
                    float hx = (float)(e.PageSettings.HardMarginX / 100.0 * g.DpiX);
                    float hy = (float)(e.PageSettings.HardMarginY / 100.0 * g.DpiY);
                    if (hx >= 1f || hy >= 1f) g.TranslateTransform(-hx, -hy);
                    g.Clear(Color.White);
                    ApplyOutputRotation(g, spec, g.DpiX, g.DpiY);
                    TestCard.Draw(g, spec, spec.PrintSwapsAxes ? g.DpiY : g.DpiX, spec.PrintSwapsAxes ? g.DpiX : g.DpiY);
                    e.HasMorePages = false;
                };

                history.Queue = doc.PrinterSettings.PrinterName;
                PrintHistoryIntegration.Update(history, "sending", "driver-started");
                doc.Print();
            }
        }

        public static List<LabelRenderer.PageInfo> PreviewPrint(LabelSpec spec, IList<LabelData> labels,
                                                               string printerName, string pngPath)
        {
            DriverCheck unused;
            return PreviewPrint(spec, labels, printerName, pngPath, out unused);
        }

        /// <summary>打印预览，并把本次使用的驱动预检结果带回给调用方。</summary>
        public static List<LabelRenderer.PageInfo> PreviewPrint(LabelSpec spec, IList<LabelData> labels,
                                                               string printerName, string pngPath, out DriverCheck check)
        {
            labels = FreezeTypedLabels(spec, labels);
            List<List<LabelData>> pages = BuildPages(spec, labels);
            List<LabelRenderer.PageInfo> infos = new List<LabelRenderer.PageInfo>();
            int index = 0;
            string diagNote = "";

            // 预览不消耗标签：即使预检明确不匹配也照常出图，同时把阻止项写进诊断，
            // 让操作员先看到「会打到什么」再决定是否修正纸型。
            string queue = printerName;
            if (string.IsNullOrEmpty(queue)) queue = new PrinterSettings().PrinterName;
            check = PrinterProbe.Inspect(spec, queue, labels);
            var calibration = PrinterCenterIntegration.Resolve(spec, queue);

            using (PrintDocument doc = new PrintDocument())
            {
                if (!string.IsNullOrEmpty(printerName)) doc.PrinterSettings.PrinterName = printerName;
                if (!doc.PrinterSettings.IsValid)
                    throw new InvalidOperationException("打印机不可用：" + doc.PrinterSettings.PrinterName);

                doc.DocumentName = "打印预览";
                doc.OriginAtMargins = false;
                doc.DefaultPageSettings.Margins = new Margins(0, 0, 0, 0);
                diagNote = ApplyPaperSettings(doc, spec) + "；预检 " + check.Summary +
                    (check.Blocked ? "（正式打印会被阻止，见 --probe）" : "");

                // 与正式打印同一套适配：同一个比例、同一段坐标与条码判定。
                PrintFit fit = PrintFit.ForSettings(spec, doc.PrinterSettings, doc.DefaultPageSettings);
                using (Graphics measurement = doc.PrinterSettings.CreateMeasurementGraphics(doc.DefaultPageSettings))
                    ValidateCalibratedPages(spec, pages, measurement.DpiX, measurement.DpiY, fit, doc.DefaultPageSettings, calibration);

                PreviewPrintController pc = new PreviewPrintController();
                doc.PrintController = pc;

                doc.PrintPage += delegate (object sender, PrintPageEventArgs e)
                {
                    infos.Add(RenderOnePage(e.Graphics, e.PageSettings, spec, pages[index], diagNote, fit, calibration));
                    index++;
                    e.HasMorePages = index < pages.Count;
                };

                doc.Print();

                PreviewPageInfo[] pis = pc.GetPreviewPageInfo();
                if (pis != null && pis.Length > 0 && !string.IsNullOrEmpty(pngPath))
                    SavePreview(pis, pngPath);
            }
            return infos;
        }

        internal static void ValidatePagesForOutput(LabelSpec spec, IList<List<LabelData>> pages,
            double dpiX, double dpiY, PrintFit fit = null)
        {
            if (pages == null || pages.Count == 0) throw new ArgumentException("没有待校验页面。");
            double width = Math.Ceiling(spec.PrintWidthMm / 25.4 * dpiX);
            double height = Math.Ceiling(spec.PrintHeightMm / 25.4 * dpiY);
            if (double.IsNaN(width) || double.IsNaN(height) || width < 1 || height < 1 ||
                double.IsInfinity(width) || double.IsInfinity(height) || width * height > 32000000)
                throw new InvalidOperationException("实际输出页面过大，无法安全完成整批预检；请减小纸张尺寸或驱动分辨率。");
            using (var bitmap = new Bitmap((int)width, (int)height)) {
                bitmap.SetResolution((float)dpiX, (float)dpiY);
                using (var graphics = Graphics.FromImage(bitmap)) {
                    for (int i = 0; i < pages.Count; i++) {
                        var state = graphics.Save();
                        try {
                            graphics.Clear(Color.White);
                            if (fit != null && fit.DriverPaper && fit.Shrunk)
                                DrawShrunkOutputPage(graphics, spec, pages[i], dpiX, dpiY, fit);
                            else DrawOutputPage(graphics, spec, pages[i], dpiX, dpiY);
                        } catch (Exception ex) {
                            throw new InvalidOperationException("第 " + (i + 1) + " 页输出校验失败，整批尚未提交：" + ex.Message, ex);
                        } finally { graphics.Restore(state); }
                    }
                }
            }
        }

        private static void SavePreview(PreviewPageInfo[] pages, string path)
        {
            Image first = pages[0].Image;
            int w = first.Width, h = first.Height;
            using (Bitmap bmp = new Bitmap(w, h))
            {
                if (first.HorizontalResolution > 1) bmp.SetResolution(first.HorizontalResolution, first.VerticalResolution);
                using (Graphics g = Graphics.FromImage(bmp))
                {
                    g.Clear(Color.White);
                    g.DrawImage(first, new Rectangle(0, 0, w, h));
                }
                string dir = Path.GetDirectoryName(Path.GetFullPath(path));
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
                bmp.Save(path, System.Drawing.Imaging.ImageFormat.Png);
            }
        }

        /// <summary>一页的实际绘制：单位、硬边距、诊断信息都在这里统一处理。</summary>
        private static LabelRenderer.PageInfo RenderOnePage(Graphics g, PageSettings ps, LabelSpec spec,
                                                            IList<LabelData> cells, string diagNote, PrintFit fit = null, PrinterCalibrationSnapshot calibration = null)
        {
            if (calibration != null && (calibration.PixelX != 0 || calibration.PixelY != 0)) {
                var state = g.Save();
                try {
                    g.PageUnit = GraphicsUnit.Pixel; g.PageScale = 1f;
                    calibration.ApplyToGraphics(g);
                    var calibrated = RenderOnePage(g, ps, spec, cells, diagNote, fit);
                    calibrated.PrintDiag += "；设备校准 X " + calibration.OffsetXMm + " / Y " + calibration.OffsetYMm + " mm";
                    calibrated.Text += " · " + calibration.Summary;
                    return calibrated;
                } finally { g.Restore(state); }
            }
            // ★ 关键：打印机 Graphics 的 PageUnit 默认是 Display（1/100 英寸），
            //   而位图 Graphics 的同一单位等于像素。下面全部按像素计算，
            //   不显式改成 Pixel 的话，600dpi 打印机上会被放大 6 倍、整版飞出纸外。
            g.PageUnit = GraphicsUnit.Pixel;
            g.PageScale = 1f;

            double dpiX = g.DpiX, dpiY = g.DpiY;

            if (fit != null && fit.DriverPaper)
            {
                // 使用驱动默认纸型：绘制原点就是可打印区左上角（OriginAtMargins=false），
                // 比例与摆放由 PrintFit 决定，条码约束在预检里按同一比例核对过。
                float dx = (float)Math.Round(fit.AlignOffsetXMm * dpiX / 25.4);
                float dy = (float)Math.Round(fit.AlignOffsetYMm * dpiY / 25.4);
                LabelRenderer.PageInfo fitted;
                var state = g.Save();
                try
                {
                    if (dx >= 1f || dy >= 1f) g.TranslateTransform(dx, dy);
                    fitted = fit.Shrunk
                        ? DrawShrunkOutputPage(g, spec, cells, dpiX, dpiY, fit)
                        : DrawOutputPage(g, spec, cells, dpiX, dpiY);
                }
                finally { g.Restore(state); }
                if (fitted.PageWidthMm <= 0) fitted.PageWidthMm = fit.PageWidthMm;
                if (fitted.PageHeightMm <= 0) fitted.PageHeightMm = fit.PageHeightMm;
                fitted.PrintDiag = fit.Note + (string.IsNullOrEmpty(diagNote) ? "" : "；" + diagNote);
                fitted.Text += "  ·  " + fitted.PrintDiag;
                return fitted;
            }

            // OriginAtMargins=false 时原点是驱动报告的硬边距内侧；
            // 标签要贴物理纸边，所以把这块偏移掉（标签机该值为 0，等于不做）。
            float hx = (float)(ps.HardMarginX / 100.0 * dpiX);
            float hy = (float)(ps.HardMarginY / 100.0 * dpiY);
            if (hx >= 1f || hy >= 1f) g.TranslateTransform(-hx, -hy);

            // 纸张比版面大：内容仍按毫米原尺寸画，只决定"摆在哪"，绝不缩放。
            double paperWmm = ps.PaperSize.Width / 100.0 * 25.4;
            double paperHmm = ps.PaperSize.Height / 100.0 * 25.4;
            double extraXmm = paperWmm - spec.PrintWidthMm;
            double extraYmm = paperHmm - spec.PrintHeightMm;
            if (extraXmm > 0.2 || extraYmm > 0.2)
            {
                float dx = spec.PageAlign >= 1 && extraXmm > 0 ? (float)(extraXmm / 2.0 * dpiX / 25.4) : 0f;
                float dy = spec.PageAlign >= 2 && extraYmm > 0 ? (float)(extraYmm / 2.0 * dpiY / 25.4) : 0f;
                if (dx > 0.5f || dy > 0.5f) g.TranslateTransform(dx, dy);
            }

            LabelRenderer.PageInfo info = DrawOutputPage(g, spec, cells, dpiX, dpiY);
            info.PrintDiag = Describe(spec, ps, g, dpiX, dpiY) + diagNote;
            info.Text += "  ·  " + info.PrintDiag;
            return info;
        }

        /// <summary>
        /// 等比缩小后的整版：按有效 DPI（DPI × 比例）重新渲染到设备像素位图，再 1:1 贴到纸上。
        /// 条码仍在整数点上生成，绝不对已生成的点阵做比例重采样。
        /// </summary>
        private static LabelRenderer.PageInfo DrawShrunkOutputPage(Graphics g, LabelSpec spec, IList<LabelData> cells,
                                                                   double dpiX, double dpiY, PrintFit fit)
        {
            double effectiveX = dpiX * fit.Scale;
            double effectiveY = dpiY * fit.Scale;
            if (spec.PrintSwapsAxes && spec.GenericLayout != null && Array.Exists(spec.GenericLayout.Objects, obj => obj != null && ExtendedBarcodeSupport.IsExtended(obj.Type))) {
                double previousX = effectiveX; effectiveX = effectiveY; effectiveY = previousX;
            }
            LabelRenderer.PageInfo info;
            using (Bitmap page = LabelRenderer.RenderPageBitmap(spec, cells, effectiveX, effectiveY, out info))
            {
                if (spec.PrintRotationDegrees != 0)
                {
                    page.RotateFlip(spec.PrintRotationDegrees == 90 ? RotateFlipType.Rotate90FlipNone :
                        spec.PrintRotationDegrees == 180 ? RotateFlipType.Rotate180FlipNone : RotateFlipType.Rotate270FlipNone);
                    info.PageWidthMm = spec.PrintWidthMm;
                    info.PageHeightMm = spec.PrintHeightMm;
                }
                var interpolation = g.InterpolationMode;
                var pixelOffset = g.PixelOffsetMode;
                try
                {
                    g.InterpolationMode = InterpolationMode.NearestNeighbor;
                    g.PixelOffsetMode = PixelOffsetMode.None;
                    g.DrawImage(page, new Rectangle(0, 0, page.Width, page.Height),
                        0, 0, page.Width, page.Height, GraphicsUnit.Pixel);   // 1:1，不重采样
                }
                finally
                {
                    g.InterpolationMode = interpolation;
                    g.PixelOffsetMode = pixelOffset;
                }
            }
            return info;
        }

        /// <summary>
        /// 离线核对入口：按适配结果把整版画到「可打印区大小」的位图上，用的是打印时同一段
        /// 绘制、坐标和对齐逻辑，便于在没有实机队列时核对比例、摆放与条码点宽。
        /// </summary>
        public static Bitmap RenderFittedPage(LabelSpec spec, IList<LabelData> cells, PrintFit fit, int dpi,
                                              out LabelRenderer.PageInfo info)
        {
            if (fit == null) throw new ArgumentNullException("fit");
            if (dpi <= 0) dpi = 300;
            int width = Math.Max(1, (int)Math.Round(fit.PrintableWidthMm / 25.4 * dpi));
            int height = Math.Max(1, (int)Math.Round(fit.PrintableHeightMm / 25.4 * dpi));
            var bitmap = new Bitmap(width, height);
            try
            {
                bitmap.SetResolution(dpi, dpi);
                using (Graphics g = Graphics.FromImage(bitmap))
                {
                    g.Clear(Color.White);
                    info = RenderOnePage(g, null, spec, cells, "", fit);
                }
                return bitmap;
            }
            catch
            {
                bitmap.Dispose();
                throw;
            }
        }

        internal static LabelRenderer.PageInfo DrawOutputPage(Graphics g, LabelSpec spec, IList<LabelData> cells,
                                                               double dpiX, double dpiY)
        {
            if (spec.PrintRotationDegrees == 0) return LabelRenderer.DrawPage(g, spec, cells, dpiX, dpiY);
            var state = g.Save();
            try
            {
                ApplyOutputRotation(g, spec, dpiX, dpiY);
                var info = LabelRenderer.DrawPage(g, spec, cells, spec.PrintSwapsAxes ? dpiY : dpiX,
                    spec.PrintSwapsAxes ? dpiX : dpiY);
                info.PageWidthMm = spec.PrintWidthMm;
                info.PageHeightMm = spec.PrintHeightMm;
                return info;
            }
            finally { g.Restore(state); }
        }

        private static void ApplyOutputRotation(Graphics g, LabelSpec spec, double dpiX, double dpiY)
        {
            if (spec.PrintRotationDegrees == 0) return;
            float width = (float)Math.Round(spec.PrintWidthMm * dpiX / 25.4);
            float height = (float)Math.Round(spec.PrintHeightMm * dpiY / 25.4);
            Matrix rotation;
            if (spec.PrintRotationDegrees == 90) rotation = new Matrix(0, 1, -1, 0, width, 0);
            else if (spec.PrintRotationDegrees == 180) rotation = new Matrix(-1, 0, 0, -1, width, height);
            else rotation = new Matrix(0, -1, 1, 0, 0, height);
            using (rotation) g.MultiplyTransform(rotation, MatrixOrder.Prepend);
        }

        /// <summary>
        /// 选纸：与 PrinterProbe.SelectPaper 完全同一套判定（驱动同规格纸型优先，没有才用自定义尺寸）。
        /// 返回需要提示给用户的说明。
        /// </summary>
        private static IList<LabelData> FreezeTypedLabels(LabelSpec spec, IList<LabelData> labels)
        {
            if (!TypedFieldValues.HasTypedFields(spec?.GenericLayout) || labels == null) return labels;
            var frozen = new List<LabelData>(labels.Count);
            foreach (var data in labels) {
                if (data == null || data.IsPadding) { frozen.Add(data); continue; }
                spec.GenericLayout.ValidateData(data);
                frozen.Add(TemplateBusinessRules.ResolveData(spec.GenericLayout, data));
            }
            return frozen;
        }
        private static string ApplyPaperSettings(PrintDocument doc, LabelSpec spec)
        {
            PaperSelection selection = PrinterProbe.SelectPaper(doc.PrinterSettings, spec, doc.DefaultPageSettings);
            return selection.Note;
        }

        /// <summary>打印时把“实际拿到的纸和分辨率”记下来，版式不对时用户能立刻看到原因。</summary>
        private static string Describe(LabelSpec spec, PageSettings ps, Graphics g, double dpiX, double dpiY)
        {
            double pw = ps.PaperSize.Width / 100.0 * 25.4;
            double ph = ps.PaperSize.Height / 100.0 * 25.4;
            string s = string.Format("{0:F0}dpi · 纸 {1:F0}×{2:F0}mm", dpiX, pw, ph);

            // 与 PrinterProbe 同一容差：驱动回报纸型常有零点几毫米的取整误差。
            const double tolerance = PrinterProbe.PaperToleranceMm;
            bool tooSmall = (pw + tolerance < spec.PrintWidthMm) || (ph + tolerance < spec.PrintHeightMm);
            bool bigger = (pw > spec.PrintWidthMm + tolerance) || (ph > spec.PrintHeightMm + tolerance);

            if (tooSmall)
                s += string.Format("；★ 纸比版面小（需 {0:F0}×{1:F0}），边缘会被裁",
                    spec.PrintWidthMm, spec.PrintHeightMm);
            else if (bigger)
                s += string.Format("；纸大于版面，内容按 {0:F0}×{1:F0} 原尺寸输出，不缩放（{2}）",
                    spec.PrintWidthMm, spec.PrintHeightMm, AlignName(spec.PageAlign));
            else
                s += "；纸与版面一致";

            float hx = (float)(ps.HardMarginX / 100.0 * dpiX);
            float hy = (float)(ps.HardMarginY / 100.0 * dpiY);
            // 可用面积 = 纸张 - 左右/上下硬边距（VisibleClipBounds 在预览控制器下单位不可靠，不用它）
            double hardMmX = ps.HardMarginX / 100.0 * 25.4;
            double hardMmY = ps.HardMarginY / 100.0 * 25.4;
            double availW = pw - 2 * hardMmX;
            double availH = ph - 2 * hardMmY;
            // 只有"纸本身够大、但硬边距吃掉可打印区"时，才提示这一条（否则与上面重复）
            if (!tooSmall && (availW + 0.5 < spec.PrintWidthMm || availH + 0.5 < spec.PrintHeightMm))
                s += string.Format("；★ 扣掉硬边距后只剩 {0:F0}×{1:F0}mm，边缘会被裁", availW, availH);
            else if (hx >= 1f || hy >= 1f)
                s += string.Format("；硬边距 {0:F1}/{1:F1}mm 已补偿", hardMmX, hardMmY);

            return s;
        }

        private static string AlignName(int align)
        {
            if (align == 1) return "水平居中";
            if (align == 2) return "居中";
            return "左上";
        }

        /// <summary>给命令行回显用。</summary>
        public static string AlignNamePublic(int align) { return AlignName(align); }

        /// <summary>
        /// 导出 PDF：不经过虚拟打印机，页面就是标签的实际毫米尺寸。
        /// 每版一页，图像 1:1 铺满，任何阅读器打开都不会走样。
        /// </summary>
        public static List<LabelRenderer.PageInfo> ExportPdf(LabelSpec spec, IList<LabelData> labels,
                                                             string path, int dpi)
        {
            return ExportPdf(spec, labels, path, dpi, 0, 0);
        }

        /// <summary>
        /// 导出 PDF。paperWidthMm/HeightMm 为 0 时页面就是版面尺寸；
        /// 给一个更大的纸（如 210×297）时，内容仍按版面毫米原尺寸贴上去，
        /// 位置由 spec.PageAlign 决定 —— 与打印时完全同一套规则，绝不放缩。
        /// </summary>
        public static List<LabelRenderer.PageInfo> ExportPdf(LabelSpec spec, IList<LabelData> labels,
                                                             string path, int dpi,
                                                             double paperWidthMm, double paperHeightMm)
        {
            labels = FreezeTypedLabels(spec, labels);
            if (labels == null || labels.Count == 0) throw new ArgumentException("没有要导出的数据。");
            string err = spec.Validate();
            if (err != null) throw new InvalidOperationException(err);
            if (dpi <= 0) dpi = 300;

            bool onBigPaper = paperWidthMm > spec.PrintWidthMm + 0.2 || paperHeightMm > spec.PrintHeightMm + 0.2;
            double pageW = onBigPaper ? paperWidthMm : spec.PrintWidthMm;
            double pageH = onBigPaper ? paperHeightMm : spec.PrintHeightMm;

            List<List<LabelData>> pages = BuildPages(spec, labels);
            List<LabelRenderer.PageInfo> infos = new List<LabelRenderer.PageInfo>();
            List<Bitmap> bitmaps = new List<Bitmap>();
            try
            {
                foreach (List<LabelData> page in pages)
                {
                    LabelRenderer.PageInfo info;
                    Bitmap bmp = LabelRenderer.RenderPageBitmap(spec, page, dpi, out info);
                    if (spec.PrintRotationDegrees != 0)
                    {
                        bmp.RotateFlip(spec.PrintRotationDegrees == 90 ? RotateFlipType.Rotate90FlipNone :
                            spec.PrintRotationDegrees == 180 ? RotateFlipType.Rotate180FlipNone : RotateFlipType.Rotate270FlipNone);
                        info.PageWidthMm = spec.PrintWidthMm;
                        info.PageHeightMm = spec.PrintHeightMm;
                    }
                    if (onBigPaper)
                    {
                        Bitmap big = ComposeOnPaper(bmp, spec, dpi, pageW, pageH);
                        bmp.Dispose();
                        bmp = big;
                        info.Text += string.Format("  ·  贴在 {0:F0}×{1:F0}mm 纸上（{2}，原尺寸）",
                            pageW, pageH, AlignName(spec.PageAlign));
                    }
                    bitmaps.Add(bmp);
                    infos.Add(info);
                }
                PdfWriter.Save(path, bitmaps, dpi, pageW, pageH);

                int filled = FilledCells(spec, labels);
                if (filled > 0 && infos.Count > 0)
                    infos[infos.Count - 1].Text += string.Format("  ·  末版补了 {0} 格（复用本版第 1 张）", filled);
            }
            finally
            {
                foreach (Bitmap b in bitmaps) b.Dispose();
            }
            return infos;
        }

        /// <summary>把版面图原尺寸贴到大纸上，不缩放（目标尺寸 = 原图尺寸）。</summary>
        private static Bitmap ComposeOnPaper(Bitmap label, LabelSpec spec, int dpi,
                                             double paperWmm, double paperHmm)
        {
            int w = Math.Max(label.Width, (int)Math.Round(paperWmm / 25.4 * dpi));
            int h = Math.Max(label.Height, (int)Math.Round(paperHmm / 25.4 * dpi));
            Bitmap bmp = new Bitmap(w, h);
            bmp.SetResolution(dpi, dpi);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.White);
                g.PageUnit = GraphicsUnit.Pixel;
                int ox = spec.PageAlign >= 1 ? (w - label.Width) / 2 : 0;
                int oy = spec.PageAlign >= 2 ? (h - label.Height) / 2 : 0;
                g.DrawImage(label, ox, oy, label.Width, label.Height);   // 1:1，不重采样
            }
            return bmp;
        }

        /// <summary>
        /// 同号拼版把每份数据重复到整版。普通拼版末版不足时按 FillLastPage 处理：
        /// true（默认）= 用本版最后一张补齐 —— 一走纸就是一整版，预览两格打出来也必须两格；
        /// false = 空位留白（只打真实张数，但会废掉空白标签）。
        /// </summary>
        public static List<List<LabelData>> BuildPages(LabelSpec spec, IList<LabelData> labels)
        {
            int across = Math.Max(1, spec.LabelsAcross);
            int recordsPerPage = spec.RepeatAcross ? 1 : across;
            List<List<LabelData>> pages = new List<List<LabelData>>();
            for (int i = 0; i < labels.Count; i += recordsPerPage)
            {
                List<LabelData> page = new List<LabelData>();
                for (int k = 0; k < recordsPerPage && i + k < labels.Count; k++) page.Add(labels[i + k]);
                int real = page.Count;
                while (page.Count < across)
                    page.Add(spec.RepeatAcross || spec.FillLastPage ? page[real - 1] : LabelData.Empty());
                pages.Add(page);
            }
            return pages;
        }

        /// <summary>末版被补齐的格数（0 = 没有补齐）。用于界面/命令行回显。</summary>
        public static int FilledCells(LabelSpec spec, IList<LabelData> labels)
        {
            int across = Math.Max(1, spec.LabelsAcross);
            if (labels == null || labels.Count == 0 || across <= 1 || spec.RepeatAcross || !spec.FillLastPage) return 0;
            int rest = labels.Count % across;
            return rest == 0 ? 0 : across - rest;
        }

        /// <summary>按“数量 + 尾部流水递增”展开成待打印列表。</summary>
        public static List<LabelData> BuildBatch(LabelData first, int copies, int serialStep)
        {
            if (copies < 1) copies = 1;
            List<LabelData> list = new List<LabelData>();
            for (int k = 0; k < copies; k++)
            {
                LabelData d = first.Clone();
                if (serialStep != 0) d.Code = LabelData.IncrementTail(first.Code, serialStep * k);
                if (d.IsFactoryCompatibility)
                    d.Fields[d.FactoryCodeField ?? LegacyGenericAdapter.FactoryCodeField] = d.Code ?? "";
                list.Add(d);
            }
            return list;
        }
    }
}
