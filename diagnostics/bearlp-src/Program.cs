using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using System.Web.Script.Serialization;

namespace bearlp
{
    internal static class Program
    {
        internal const string PackageVersion = "2026.12.3.2";

        internal static string BuildDescription => "bearlp " + PackageVersion + "\n" +
            UiText.Get(ProductOwnership.AuthorLine) + "\n" + ProductOwnership.CopyrightLine + "\n" +
            UiText.Get("归属标识：") + ProductOwnership.AttributionId + "\n" +
            Application.ExecutablePath + UiText.Get("\n.NET Framework 4.8 · 自助模板设计器");

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool AttachConsole(int dwProcessId);

        private const int ATTACH_PARENT_PROCESS = -1;

        [STAThread]
        private static int Main(string[] args)
        {
            if (args.Length == 1 && string.Equals(args[0], "--printer-center-probe", StringComparison.Ordinal))
            {
                AttachConsole(ATTACH_PARENT_PROCESS);
                return PrinterCenterService.RunWorker();
            }
            if (args.Length == 1 && string.Equals(args[0], "--diagnostic-printers", StringComparison.Ordinal))
            {
                AttachConsole(ATTACH_PARENT_PROCESS);
                return DiagnosticPrinterProbe.Run();
            }
            Options opt;
            try { opt = Options.Parse(args); }
            catch (ArgumentException ex)
            {
                AttachConsole(ATTACH_PARENT_PROCESS);
                WriteError("参数错误：" + ex.Message);
                return 1;
            }

            if (opt.Help)
            {
                AttachConsole(ATTACH_PARENT_PROCESS);
                Console.WriteLine(Options.Usage);
                return 0;
            }

            if (opt.IsHeadless)
            {
                AttachConsole(ATTACH_PARENT_PROCESS);
                return RunHeadless(opt);
            }

            UiText.Initialize();
            PrinterCenterIntegration.DesktopCalibrationEnabled = true;
            OnboardingGuide.AutomaticEnabled = string.IsNullOrEmpty(opt.UiTestPath);
            UiDpi.Enable();
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            try
            {
                string startupPath = null;
                if (opt.TemplateCode != null)
                {
                    startupPath = TemplateCatalog.Resolve(opt.TemplateCode);
                    TemplateCatalog.SetWorkspaceRoot(Path.GetDirectoryName(startupPath));
                }
                else if (opt.SettingsPath != null) startupPath = OpenWorkspaceFile(opt.SettingsPath);
                if (startupPath != null) TemplateWorkspace.Remember(TemplateCatalog.Root);
                using (var f = startupPath == null ? MainForm.CreateWelcome() : new MainForm(startupPath))
                {
                    if (string.IsNullOrEmpty(opt.UiTestPath))
                    {
                        f.InitializeAiCompanion();
                        f.InitializeDraftRecovery();
                        Application.Run(f);
                    }
                    else
                    {
                        f.StartPosition = FormStartPosition.Manual;
                        f.Location = new System.Drawing.Point(-32000, -32000);   // 屏幕外显示，仅用于自检截图
                        f.Show();
                        Application.DoEvents();
                        f.RunUiTest(opt.UiTestPath);
                        f.Close();
                    }
                }
                return 0;
            }
            catch (Exception ex)
            {
                string message = UiText.Get("无法打开界面：") + UiText.Get(ex.Message);
                if (!string.IsNullOrEmpty(opt.UiTestPath))
                {
                    AttachConsole(ATTACH_PARENT_PROCESS);
                    WriteError(message);
                }
                else MessageBox.Show(message, UiText.Get("标签打印"), MessageBoxButtons.OK, MessageBoxIcon.Error);
                return 1;
            }
        }

        private static void WriteUtf8(string value)
        {
            byte[] data = new UTF8Encoding(false).GetBytes(value);
            Stream stdout = Console.OpenStandardOutput();
            stdout.Write(data, 0, data.Length);
            stdout.Flush();
        }

        /// <summary>
        /// 错误输出。控制台直连时按控制台代码页写；被站端重定向时统一写 UTF-8，
        /// 这样 CETA 看到的是可读的预检结论，而不是乱码。
        /// </summary>
        private static void WriteError(string value)
        {
            if (!Console.IsErrorRedirected)
            {
                Console.Error.WriteLine(value);
                return;
            }
            byte[] data = new UTF8Encoding(false).GetBytes(value + Environment.NewLine);
            Stream stderr = Console.OpenStandardError();
            stderr.Write(data, 0, data.Length);
            stderr.Flush();
        }

        private static string DefaultCatalogTemplate()
        {
            string[] files = TemplateCatalog.ListFiles();
            return files.FirstOrDefault(f => Path.GetFileName(f).Equals("标准厂内码.xml", StringComparison.OrdinalIgnoreCase)) ?? files.FirstOrDefault();
        }

        // An explicitly opened file selects its containing directory. Starting the
        // desktop without a file never calls the headless legacy default selector.
        private static string OpenWorkspaceFile(string source)
        {
            string full = Path.GetFullPath(source);
            if (!File.Exists(full)) throw new FileNotFoundException("找不到模板文件：" + full, full);
            TemplateCatalog.SetWorkspaceRoot(Path.GetDirectoryName(full));
            if (!IsBtw(full))
            {
                try { return TemplateCatalog.Resolve(TemplateCatalog.CodeFromPath(full)); }
                catch (InvalidDataException)
                {
                    // Conversion XML keeps its original name and bytes. The explicit
                    // import writes a separate XML into this workspace.
                    var xml = new System.Xml.XmlDocument { XmlResolver = null };
                    using (var reader = System.Xml.XmlReader.Create(full, new System.Xml.XmlReaderSettings {
                        DtdProcessing = System.Xml.DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 16L * 1024 * 1024 }))
                        xml.Load(reader);
                    if (xml.DocumentElement?.Name == "LabelSpec") throw;
                }
            }
            string stem = Path.GetFileNameWithoutExtension(full);
            if (!IsBtw(full) || File.Exists(Path.Combine(TemplateCatalog.Root, stem + ".xml"))) stem += "-导入";
            string code = stem;
            for (int index = 2; File.Exists(Path.Combine(TemplateCatalog.Root, code + ".xml")) || Directory.Exists(Path.Combine(TemplateCatalog.Root, code + ".xml")); index++)
                code = stem + "-" + index;
            return IsBtw(full) ? TemplateCatalog.ImportBtw(full, code) : TemplateCatalog.ImportXml(full, code);
        }

        internal static LabelSpec LoadSettings(string path)
        {
            if (path == null)
            {
                path = LabelSpec.DefaultSettingsPath;
                if (!File.Exists(path)) return new LabelSpec();
            }
            if (!File.Exists(path)) throw new FileNotFoundException("找不到模板文件：" + path, path);
            return IsBtw(path) ? BtwImporter.Load(path) : LabelSpec.Load(path);
        }

        internal static bool IsBtw(string path) =>
            string.Equals(Path.GetExtension(path), ".btw", StringComparison.OrdinalIgnoreCase);

        // ---------------- 无界面模式：给 MES / 批处理 / 自检调用 ----------------
        private static int RunHeadless(Options opt)
        {
            try
            {
                if (opt.ListTemplates)
                {
                    WriteUtf8(new JavaScriptSerializer().Serialize(TemplateCatalog.ListFiles().Select(Path.GetFileNameWithoutExtension).ToArray()) + Environment.NewLine);
                    return 0;
                }
                if (opt.Version)
                {
                    WriteUtf8(BuildDescription + Environment.NewLine);
                    return 0;
                }
                if (opt.ImportBtw || opt.ImportXml || opt.OutputTemplate != null)
                {
                    bool xml = opt.ImportXml || (opt.OutputTemplate != null && !IsBtw(opt.SettingsPath));
                    if (xml && !string.Equals(Path.GetExtension(opt.SettingsPath), ".xml", StringComparison.OrdinalIgnoreCase))
                        throw new ArgumentException("请选择要导入的 XML 文件。");
                    if (!xml && !IsBtw(opt.SettingsPath)) throw new ArgumentException("请选择要导入的 BTW 文件。");
                    string code = Path.GetFileNameWithoutExtension(opt.SettingsPath);
                    if (opt.OutputTemplate != null)
                    {
                        string target = opt.OutputTemplate;
                        if (target == Path.GetFileName(target)) target = Path.Combine(TemplateCatalog.Root, target);
                        code = TemplateCatalog.CodeFromPath(target);
                    }
                    string path = xml ? TemplateCatalog.ImportXml(opt.SettingsPath, code) : TemplateCatalog.ImportBtw(opt.SettingsPath, code);
                    LabelSpec imported = LabelSpec.Load(path);
                    if (imported.GenericLayout != null) Console.WriteLine(imported.GenericLayout.CaptionReport());
                    else Console.WriteLine("已导入固定布局模板：" + TemplateCatalog.CodeFromPath(path));
                    Console.WriteLine("已加入模板列表：" + path);
                    return 0;
                }
                string selected = opt.TemplateCode == null ? opt.SettingsPath : TemplateCatalog.Resolve(opt.TemplateCode);
                LabelSpec spec = LoadSettings(selected ?? DefaultCatalogTemplate());
                if (opt.WidthMm > 0) spec.LabelWidthMm = opt.WidthMm;
                if (opt.HeightMm > 0) spec.LabelHeightMm = opt.HeightMm;
                if (opt.Across > 0) spec.LabelsAcross = opt.Across;
                if (opt.GapMm >= 0) spec.ColumnGapMm = opt.GapMm;
                if (opt.Align >= 0) spec.PageAlign = opt.Align;
                if (opt.Fill >= 0) spec.FillLastPage = opt.Fill != 0;
                if (opt.RenderMode >= 0) spec.TextRenderMode = opt.RenderMode;
                if (opt.ThickenDots >= 0) spec.TextThickenDots = opt.ThickenDots;
                if (opt.DateThickenDots.HasValue) spec.DateThickenDots = opt.DateThickenDots.Value;
                if (opt.Probe)
                {
                    WriteUtf8(PrinterProbe.Report(spec, opt.Printer));
                    return 0;
                }
                bool templateExport = opt.ExportXmlPath != null || opt.ExportBtwPath != null;
                if (opt.ExportXmlPath != null)
                {
                    TemplateExporter.ExportXml(spec, opt.ExportXmlPath);
                    WriteUtf8("XML 模板已导出：" + Path.GetFullPath(opt.ExportXmlPath) + Environment.NewLine);
                }
                if (opt.ExportBtwPath != null)
                {
                    TemplateExporter.ExportBtw(spec, opt.ExportBtwPath);
                    WriteUtf8("BarTender 模板已导出：" + Path.GetFullPath(opt.ExportBtwPath) + Environment.NewLine);
                }
                if (!string.IsNullOrEmpty(opt.SaveSettingsPath))
                {
                    spec.Save(opt.SaveSettingsPath);
                    Console.WriteLine("配置已写入: " + Path.GetFullPath(opt.SaveSettingsPath));
                    if (opt.NoPrint && string.IsNullOrEmpty(opt.RenderPath) && string.IsNullOrEmpty(opt.PdfPath)) return 0;
                }
                if (templateExport && !opt.PrintFlag && opt.RenderPath == null && opt.PdfPath == null &&
                    opt.PrintPreviewPath == null && opt.TestCardPath == null) return 0;

                LabelData data;
                if (opt.DataFile != null && spec.GenericLayout == null)
                    throw new ArgumentException("--data-file 适用于通用对象模板，请用 --settings 指定模板。");
                if (spec.GenericLayout != null)
                {
                    if (spec.GenericLayout.LegacyFactoryCompatibility) data = FactoryInput(spec, opt);
                    else
                    {
                        if (opt.SerialStep != 0) throw new ArgumentException("通用模板按字段原值打印。每枚不同的码请传入各自的完整字段值。");
                        if (opt.Code != null || opt.PartNo != null || opt.MoNo != null || opt.QrContent != null ||
                            opt.CustomerSku != null || opt.CustomerCode != null || opt.ProductionDate != null)
                            throw new ArgumentException("通用模板请用 --data-file 传入对象绑定的字段。");
                        data = new LabelData { Code = "", PartNo = "", MoNo = "", ProductionDate = "" };
                        if (opt.DataFile != null) data.Fields = ReadFields(opt.DataFile, spec.GenericLayout);
                    }
                    if (opt.TestCardPath == null || opt.RenderPath != null) spec.GenericLayout.ValidateData(data);
                }
                else if (spec.AfterSalesQr != null)
                {
                    data = new LabelData {
                        Code = "", PartNo = "", MoNo = "", ProductionDate = "",
                        QrContent = opt.QrContent, CustomerSku = opt.CustomerSku, CustomerCode = opt.CustomerCode
                    };
                    if (opt.TestCardPath == null || opt.RenderPath != null)
                    {
                        if (opt.SerialStep != 0) throw new ArgumentException("售后标签每张使用提交的 SN 与二维码内容，--step 必须为 0。");
                        data.ValidateAfterSales();
                    }
                }
                else
                {
                    if (opt.QrContent != null || opt.CustomerSku != null || opt.CustomerCode != null)
                        throw new ArgumentException("--qr-content、--sku、--sn 需要用 --settings 指定售后二维码模板。");
                    data = new LabelData();
                    if (!string.IsNullOrEmpty(opt.Code)) data.Code = opt.Code.Trim();
                    if (!string.IsNullOrEmpty(opt.PartNo)) data.PartNo = opt.PartNo;
                    if (!string.IsNullOrEmpty(opt.MoNo)) data.MoNo = opt.MoNo;
                    if (opt.ProductionDate != null) data.ProductionDate = LabelData.NormalizeDate(opt.ProductionDate);
                    if (opt.NoDate) { data.ProductionDate = ""; spec.ShowDate = false; }
                    if (!string.IsNullOrEmpty(opt.DateFormat)) spec.DateFormat = opt.DateFormat;
                }

                if (!string.IsNullOrEmpty(opt.RenderPath))
                {
                    int dpi = opt.Dpi > 0 ? opt.Dpi : spec.PreviewDpi;
                    // 与打印同源：张数=序列张数，不足一版由 FillLastPage 补满
                    List<LabelData> cells = PrintService.BuildBatch(data, Math.Max(1, opt.Copies), opt.SerialStep);
                    List<List<LabelData>> rpages = PrintService.BuildPages(spec, cells);
                    if (rpages.Count > 0) cells = rpages[0];
                    LabelRenderer.PageInfo page;
                    using (var bmp = LabelRenderer.RenderPageBitmap(spec, cells, dpi, out page))
                    {
                        string full = Path.GetFullPath(opt.RenderPath);
                        string dir = Path.GetDirectoryName(full);
                        if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
                        TemplateExporter.WriteAtomic(full, temporary => bmp.Save(temporary, ImageFormat.Png));
                        Console.WriteLine("预览已生成: " + full);
                        Console.WriteLine("  " + Safe(page.Text));
                    }
                    if (opt.NoPrint) return 0;
                }

                if (!string.IsNullOrEmpty(opt.TestCardPath))
                {
                    int cdpi = opt.Dpi > 0 ? opt.Dpi : spec.PreviewDpi;
                    using (Bitmap card = TestCard.Render(spec, cdpi))
                    {
                        string full = Path.GetFullPath(opt.TestCardPath);
                        string dir = Path.GetDirectoryName(full);
                        if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
                        card.Save(full, ImageFormat.Png);
                        Console.WriteLine("自检卡已生成: " + full);
                    }
                    if (opt.NoPrint) return 0;
                    PrintService.PrintTestCard(spec, opt.Printer,
                        opt.TemplateCode ?? Path.GetFileNameWithoutExtension(opt.SettingsPath));
                    Console.WriteLine("自检卡已发送到打印机: " + (string.IsNullOrEmpty(opt.Printer) ? "默认打印机" : opt.Printer));
                    return 0;
                }

                if (!string.IsNullOrEmpty(opt.PdfPath))
                {
                    int dpi = opt.Dpi > 0 ? opt.Dpi : spec.PreviewDpi;
                    // 与正式打印用同一份数据：张数就是序列张数，不足一版由 FillLastPage 补满，
                    // 这样 PDF 里看到的就是纸上真正会出来的两个图案，不会多出一个新流水号。
                    int pdfCount = Math.Max(1, opt.Copies);
                    List<LabelData> pdfBatch = PrintService.BuildBatch(data, pdfCount, opt.SerialStep);
                    List<LabelRenderer.PageInfo> pdfInfos = null;
                    TemplateExporter.WriteAtomic(opt.PdfPath, temporary =>
                        pdfInfos = PrintService.ExportPdf(spec, pdfBatch, temporary, dpi, opt.PaperWmm, opt.PaperHmm));
                    bool bigPaper = opt.PaperWmm > spec.PrintWidthMm + 0.2 || opt.PaperHmm > spec.PrintHeightMm + 0.2;
                    Console.WriteLine("PDF 已生成: " + Path.GetFullPath(opt.PdfPath) +
                        string.Format("（{0} 页，{1:F0}×{2:F0}mm，{3}dpi）", pdfInfos.Count,
                            bigPaper ? opt.PaperWmm : spec.PrintWidthMm,
                            bigPaper ? opt.PaperHmm : spec.PrintHeightMm, dpi));
                    if (bigPaper)
                        Console.WriteLine(string.Format("  版面 {0:F0}×{1:F0}mm 按原尺寸贴在纸上，未缩放（摆放：{2}）",
                            spec.PrintWidthMm, spec.PrintHeightMm, PrintService.AlignNamePublic(spec.PageAlign)));
                    if (opt.NoPrint) return 0;
                }

                if (!string.IsNullOrEmpty(opt.PrintPreviewPath))
                {
                    // 走真实驱动流程但不消耗标签：用来核对"打印机到底会打出什么"。
                    // 必须和正式打印用同样的张数，否则 -copies 1 -拼2 的"半版空白"会被预览掩盖。
                    List<LabelData> pvCells = PrintService.BuildBatch(data,
                        Math.Max(1, opt.Copies), opt.SerialStep);
                    DriverCheck pvCheck;
                    List<LabelRenderer.PageInfo> pvInfos = PrintService.PreviewPrint(spec, pvCells,
                        opt.Printer, opt.PrintPreviewPath, out pvCheck);
                    Console.WriteLine("打印预览已生成: " + Path.GetFullPath(opt.PrintPreviewPath));
                    WriteUtf8(pvCheck.Report + Environment.NewLine);
                    if (pvCheck.Blocked) WriteError("预检结论: 正式打印会在入队前被阻止，请先处理★项。");
                    if (pvInfos.Count > 0) Console.WriteLine("  " + Safe(pvInfos[0].PrintDiag));
                    if (opt.NoPrint) return 0;
                }

                if (!opt.PrintFlag || opt.NoPrint) return 0;
                bool useDriverCopies = opt.DriverCopies && opt.Copies > 1 &&
                    opt.SerialStep == 0 && spec.LabelsAcross == 1;
                List<LabelData> batch = PrintService.BuildBatch(data, useDriverCopies ? 1 : opt.Copies, opt.SerialStep);
                string documentName = PrintService.NormalizeDocumentName(
                    string.IsNullOrEmpty(opt.DocName) ? "bearlp CLI" : opt.DocName);
                List<LabelRenderer.PageInfo> infos = PrintService.Print(spec, batch, opt.Printer, documentName,
                    useDriverCopies ? opt.Copies : 1, opt.TemplateCode ?? Path.GetFileNameWithoutExtension(opt.SettingsPath));
                if (useDriverCopies)
                {
                    Console.WriteLine("已提交 1 页，由 Windows 打印驱动处理 " + opt.Copies + " 份。");
                    PrintDocumentTrace(documentName);
                    return 0;
                }

                Console.WriteLine(string.Format(spec.RepeatAcross ? "已发送 {0} 份（{1} 版，每版 {2} 枚同码）→ {3}" :
                    "已发送 {0} 张（{1} 版 × {2} 拼）→ {3}", batch.Count, infos.Count, spec.LabelsAcross,
                    string.IsNullOrEmpty(opt.Printer) ? "默认打印机" : opt.Printer));
                int padCells = PrintService.FilledCells(spec, batch);
                if (padCells > 0)
                    Console.WriteLine(string.Format("  末版补了 {0} 格（复用上一张，实际 {1} 个图案）", padCells, batch.Count + padCells));
                if (spec.GenericLayout != null) Console.WriteLine("  模板 " + spec.GenericLayout.Name);
                else if (spec.AfterSalesQr != null) Console.WriteLine("  SKU " + data.CustomerSku + "　SN " + data.CustomerCode);
                else
                {
                    Console.WriteLine("  首张: " + batch[0].Dump());
                    if (batch.Count > 1) Console.WriteLine("  末张: " + batch[batch.Count - 1].Dump());
                }
                if (infos.Count > 0) Console.WriteLine("  " + Safe(infos[0].Text));
                PrintDocumentTrace(documentName);
                return 0;
            }
            catch (DriverCopiesUnavailableException ex)
            {
                WriteError("错误: " + ex.Message);
                return 3; // The driver rejected the count before any document was submitted.
            }
            catch (PaperRejectedException ex)
            {
                WriteError("错误: " + ex.Message);
                return 4; // Driver precheck blocked the job before any document was queued.
            }
            catch (Exception ex)
            {
                WriteError("错误: " + ex.Message);
                return 1;
            }
        }

        /// <summary>
        /// 队列提交与实物出纸分开记录：这里只能证明文档已交给 Windows 队列，
        /// 出纸由站端按队列作业和现场核对确认。
        /// </summary>
        private static void PrintDocumentTrace(string documentName)
        {
            Console.WriteLine("已提交到 Windows 队列：文档名 " + documentName);
            Console.WriteLine("  设备实际出纸未确认；站端回执单独记录队列接收与设备交付。");
        }

        /// <summary>GBK 控制台打不出 U+26A0，输出前换成 U+2605，避免出现问号。</summary>
        private static string Safe(string s)        {
            return s == null ? string.Empty : s.Replace('\u26A0', '\u2605');
        }

        private static LabelData FactoryInput(LabelSpec spec, Options opt)
        {
            if (opt.QrContent != null || opt.CustomerSku != null || opt.CustomerCode != null)
                throw new ArgumentException("厂内码模板不使用售后二维码字段。");
            if (opt.DataFile != null && (opt.Code != null || opt.PartNo != null || opt.MoNo != null))
                throw new ArgumentException("请选择 --data-file 或旧厂内码参数中的一种输入方式。");
            var data = new LabelData();
            var objects = spec.GenericLayout.Objects;
            bool typed = TypedFieldValues.HasTypedFields(spec.GenericLayout);
            if (typed) data.ProductionDate = "";
            if (opt.DataFile != null)
            {
                data.Fields = ReadFields(opt.DataFile, spec.GenericLayout);
                data.Code = FactoryFieldValue(objects, data.Fields, GenericFactoryRole.Barcode);
                data.PartNo = FactoryFieldValue(objects, data.Fields, GenericFactoryRole.PartNumber);
                data.MoNo = FactoryFieldValue(objects, data.Fields, GenericFactoryRole.WorkOrder);
                data.ProductionDate = FactoryFieldValue(objects, data.Fields, GenericFactoryRole.ProductionDate);
            }
            else
            {
                if (opt.Code != null) data.Code = opt.Code.Trim();
                if (opt.PartNo != null) data.PartNo = opt.PartNo;
                if (opt.MoNo != null) data.MoNo = opt.MoNo;
                if (opt.ProductionDate != null) data.ProductionDate = LabelData.NormalizeDate(opt.ProductionDate);
                if (opt.NoDate) data.ProductionDate = "";
                LegacyGenericAdapter.MapFactoryData(spec, data);
                if (typed && opt.ProductionDate == null && !opt.NoDate)
                    foreach (var date in objects.Where(o => o.FactoryRole == GenericFactoryRole.ProductionDate && !string.IsNullOrWhiteSpace(o.Field)))
                        data.Fields.Remove(date.Field);
            }
            if (opt.ProductionDate != null || opt.NoDate)
            {
                data.ProductionDate = opt.NoDate ? "" : LabelData.NormalizeDate(opt.ProductionDate);
                foreach (var date in objects.Where(o => o.FactoryRole == GenericFactoryRole.ProductionDate && !string.IsNullOrWhiteSpace(o.Field)))
                    data.Fields[date.Field] = data.ProductionDate;
            }
            if (opt.NoDate)
                foreach (var date in objects.Where(o => o.FactoryRole == GenericFactoryRole.ProductionDate)) date.Printable = false;
            foreach (var item in objects.Where(o => o.FactoryRole != GenericFactoryRole.None))
            {
                if (item.FactoryRole == GenericFactoryRole.ProductionDate)
                {
                    if (opt.DateFormat != null) item.FactoryDateFormat = opt.DateFormat;
                    if (opt.DateThickenDots.HasValue) item.TextThickenDots = opt.DateThickenDots.Value;
                    else if (opt.ThickenDots >= 0 && spec.DateThickenDots < 0) item.TextThickenDots = opt.ThickenDots;
                }
                else if (opt.ThickenDots >= 0 && item.Type == GenericObjectType.Text) item.TextThickenDots = opt.ThickenDots;
            }
            data.IsFactoryCompatibility = true;
            data.FactoryCodeField = objects.FirstOrDefault(o => o.FactoryRole == GenericFactoryRole.Barcode)?.Field;
            return data;
        }

        private static string FactoryFieldValue(GenericLabelObject[] objects, Dictionary<string, string> fields, GenericFactoryRole role)
        {
            string key = objects.FirstOrDefault(o => o.FactoryRole == role)?.Field;
            string value;
            return key != null && fields.TryGetValue(key, out value) ? value : "";
        }

        internal static Dictionary<string, string> ReadFields(string path, GenericLabelLayout layout)
        {
            var serializer = new JavaScriptSerializer();
            var record = serializer.DeserializeObject(File.ReadAllText(path, Encoding.UTF8)) as Dictionary<string, object>;
            if (record == null) throw new InvalidDataException("字段文件必须是 JSON 对象。");
            var names = layout.FieldNames().ToArray();
            record.TryGetValue("data", out var payload);
            // The CETA rendering node may serialize its one-record array into the data string.
            // A template with a literal string field named "data" can still read its flat JSON.
            if (payload is string wire && !names.Contains("data") && wire.TrimStart().StartsWith("[") &&
                (record.ContainsKey("template") || names.Any(name => FieldValue(record, name) == null)))
                payload = serializer.DeserializeObject(wire);
            if (payload is System.Collections.IList rows)
            {
                if (rows.Count != 1 || !(rows[0] is Dictionary<string, object> single))
                    throw new InvalidDataException("CETA 的 data 需要恰好包含一条业务记录。");
                record = single;
            }
            var fields = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (string name in names)
            {
                var value = FieldValue(record, name);
                var definition = layout.Fields?.FirstOrDefault(field => field.Key == name);
                if (value == null && definition != null && TypedFieldValues.IsConfigured(definition) && HasField(record, name))
                    throw new InvalidDataException("字段值须为文本；清空请传空字符串，不能使用 null：" + name);
                bool required = TemplateBusinessRules.HasRules(layout) ? TemplateBusinessRules.RequiredForInput(layout, name) : definition == null || definition.Required;
                if (value == null && !required)
                {
                    if (definition != null && definition.DefaultSource != FieldDefaultSource.None) continue;
                    bool factoryDate = layout.LegacyFactoryCompatibility && layout.Objects.Any(o => o.FactoryRole == GenericFactoryRole.ProductionDate && o.Field == name);
                    fields.Add(name, factoryDate && !TemplateBusinessRules.HasRules(layout) ? DateTime.Today.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture) : "");
                    continue;
                }
                if (value == null) throw new InvalidDataException("业务数据中缺少字段或值为 null：" + name);
                if (!(value is string text)) throw new InvalidDataException("字段值须用双引号表示为文本（保留条码前导零）：" + name);
                if (required && string.IsNullOrWhiteSpace(text)) throw new InvalidDataException("业务字段不能为空：" + name);
                fields.Add(name, text);
            }
            foreach (var rule in layout.Rules ?? new BusinessFieldRule[0]) {
                var supplied = FieldValue(record, rule.TargetField);
                if (supplied == null) continue;
                if (!(supplied is string text)) throw new InvalidDataException("计算字段若提供校对值，也须使用文本：" + rule.TargetField);
                fields[rule.TargetField] = text;
            }
            var data = new LabelData { Fields = fields };
            layout.ValidateData(data);
            if (TypedFieldValues.HasTypedFields(layout)) return TemplateBusinessRules.ResolveData(layout, data).Fields;
            return fields;
        }

        private static object FieldValue(Dictionary<string, object> record, string name)
        {
            if (record.TryGetValue(name, out object value)) return value;
            value = record;
            foreach (string key in name.Split('.'))
                if (!(value is Dictionary<string, object> parent) || !parent.TryGetValue(key, out value)) return null;
            return value;
        }
        private static bool HasField(Dictionary<string, object> record, string name)
        {
            if (record.ContainsKey(name)) return true;
            object value = record;
            foreach (string key in name.Split('.')) {
                var parent = value as Dictionary<string, object>;
                if (parent == null || !parent.TryGetValue(key, out value)) return false;
            }
            return true;
        }

        private sealed class Options
        {
            public bool Help;
            public bool NoPrint;
            public bool PrintFlag;
            public bool Probe;
            public string Code;
            public string PartNo;
            public string MoNo;
            public string ProductionDate;
            public string QrContent, CustomerSku, CustomerCode;
            public string DataFile;
            public string DateFormat;
            public bool NoDate;
            public int Copies = 1;
            public bool DriverCopies;
            public int SerialStep;
            public string Printer;
            public string SettingsPath;
            public string RenderPath;
            public string PdfPath;
            public string ExportXmlPath;
            public string ExportBtwPath;
            public string TestCardPath;
            public string PrintPreviewPath;
            public string UiTestPath;
            public string SaveSettingsPath;
            public string OutputTemplate;
            public string TemplateCode;
            public string DocName;
            public bool ListTemplates, ImportBtw, ImportXml;
            public double WidthMm;
            public double HeightMm;
            public int Across;
            public double GapMm = -1;
            public int Align = -1;
            public int Fill = -1;
            public int RenderMode = -1;
            public int ThickenDots = -1;
            public int? DateThickenDots;
            public double PaperWmm;
            public double PaperHmm;
            public int Dpi;

            public bool IsHeadless
            {
                get
                {
                    return Version || ListTemplates || ImportBtw || ImportXml || PrintFlag || ExportXmlPath != null || ExportBtwPath != null || !string.IsNullOrEmpty(RenderPath) || Probe
                        || !string.IsNullOrEmpty(PdfPath) || !string.IsNullOrEmpty(TestCardPath) || !string.IsNullOrEmpty(PrintPreviewPath)
                        || !string.IsNullOrEmpty(SaveSettingsPath) || OutputTemplate != null || Help;
                }
            }

            public bool Version;

            public static Options Parse(string[] args)
            {
                Options o = new Options();
                if (args.Length == 1 && (IsBtw(args[0]) || string.Equals(Path.GetExtension(args[0]), ".xml", StringComparison.OrdinalIgnoreCase)))
                {
                    o.SettingsPath = args[0];  // 把模板文件直接拖到 EXE 上。
                    return o;
                }
                for (int i = 0; i < args.Length; i++)
                {
                    string a = args[i];
                    switch (a.ToLowerInvariant())
                    {
                        case "-h":
                        case "--help":
                        case "/?":
                            o.Help = true; break;
                        case "--print":
                            o.PrintFlag = true; break;
                        case "--probe":
                            o.Probe = true; break;
                        case "--no-print":
                            o.NoPrint = true; break;
                        case "--code":
                            o.Code = Next(args, ref i); break;
                        case "--qr-content":
                            o.QrContent = Next(args, ref i); break;
                        case "--sku":
                            o.CustomerSku = Next(args, ref i); break;
                        case "--sn":
                            o.CustomerCode = Next(args, ref i); break;
                        case "--pn":
                        case "--partno":
                            o.PartNo = Next(args, ref i); break;
                        case "--mo":
                        case "--mono":
                            o.MoNo = Next(args, ref i); break;
                        case "--date":
                            o.ProductionDate = Next(args, ref i); break;
                        case "--date-format":
                            o.DateFormat = Next(args, ref i); break;
                        case "--no-date":
                            o.NoDate = true; break;
                        case "--copies":
                            o.Copies = ParseInt(Next(args, ref i), 1); break;
                        case "--driver-copies":
                            o.DriverCopies = true; break;
                        case "--step":
                            o.SerialStep = ParseInt(Next(args, ref i), 0); break;
                        case "--printer":
                            o.Printer = Next(args, ref i); break;
                        case "--settings":
                            o.SettingsPath = Next(args, ref i); break;
                        case "--list-templates":
                            o.ListTemplates = true; break;
                        case "--version":
                            o.Version = true; break;
                        case "--template-code":
                            o.TemplateCode = Next(args, ref i); break;
                        case "--doc-name":
                            o.DocName = Next(args, ref i); break;
                        case "--import-btw":
                            o.SettingsPath = Next(args, ref i);
                            o.ImportBtw = true;
                            if (!IsBtw(o.SettingsPath)) throw new ArgumentException("--import-btw 需要 .btw 文件。");
                            break;
                        case "--import-xml":
                            o.SettingsPath = Next(args, ref i);
                            o.ImportXml = true;
                            if (!string.Equals(Path.GetExtension(o.SettingsPath), ".xml", StringComparison.OrdinalIgnoreCase))
                                throw new ArgumentException("--import-xml 需要 .xml 文件。");
                            break;
                        case "--out-template":
                            o.OutputTemplate = Next(args, ref i); break;
                        case "--data-file":
                            o.DataFile = Next(args, ref i); break;
                        case "--render":
                            o.RenderPath = Next(args, ref i); break;
                        case "--pdf":
                            o.PdfPath = Next(args, ref i); break;
                        case "--export-xml":
                            o.ExportXmlPath = Next(args, ref i); break;
                        case "--export-btw":
                            o.ExportBtwPath = Next(args, ref i); break;
                        case "--print-preview":
                            o.PrintPreviewPath = Next(args, ref i); break;
                        case "--dpi":
                            o.Dpi = ParseInt(Next(args, ref i), 0); break;
                        case "--uitest":
                            o.UiTestPath = Next(args, ref i); break;
                        case "--save-settings":
                            o.SaveSettingsPath = Next(args, ref i); break;
                        case "--width":
                            o.WidthMm = ParseDouble(Next(args, ref i)); break;
                        case "--height":
                            o.HeightMm = ParseDouble(Next(args, ref i)); break;
                        case "--across":
                            o.Across = ParseInt(Next(args, ref i), 0); break;
                        case "--gap":
                            o.GapMm = ParseDouble(Next(args, ref i)); break;
                        case "--align":
                            {
                                string v = Next(args, ref i).ToLowerInvariant();
                                if (v == "center" || v == "居中" || v == "2") o.Align = 2;
                                else if (v == "hcenter" || v == "水平居中" || v == "1") o.Align = 1;
                                else o.Align = 0;
                            }
                            break;
                        case "--fill":
                            // 末版不足一版时是否用上一张补满（默认开）。
                            // 关掉就留白 —— 2 拼只打 1 张时会打出半版空白。
                            {
                                string v = Next(args, ref i).ToLowerInvariant();
                                o.Fill = (v == "0" || v == "off" || v == "no" || v == "false") ? 0 : 1;
                            }
                            break;
                        case "--render-mode":                            {
                                string v = Next(args, ref i).ToLowerInvariant();
                                if (v == "aa" || v == "抗锯齿") o.RenderMode = 0;
                                else if (v == "sharp" || v == "单色" || v == "1bit") o.RenderMode = 1;
                                else throw new ArgumentException("--render-mode 只能是 sharp（单色，推荐）或 aa（抗锯齿）。");
                            }
                            break;
                        case "--thicken":
                            o.ThickenDots = (int)ParseDouble(Next(args, ref i)); break;
                        case "--date-thicken":
                            {
                                int dots = (int)ParseDouble(Next(args, ref i));
                                if (dots < -1 || dots > 3)
                                    throw new ArgumentException("--date-thicken 只能是 -1（跟随全局）或 0~3。");
                                o.DateThickenDots = dots;
                            }
                            break;
                        case "--testcard":
                            o.TestCardPath = Next(args, ref i); break;
                        case "--paper":
                            {
                                // 210x297 / 210*297 / A4
                                string v = Next(args, ref i).Trim().ToLowerInvariant();
                                if (v == "a4") { o.PaperWmm = 210; o.PaperHmm = 297; }
                                else if (v == "a5") { o.PaperWmm = 148; o.PaperHmm = 210; }
                                else if (v == "letter") { o.PaperWmm = 215.9; o.PaperHmm = 279.4; }
                                else
                                {
                                    string[] parts = v.Split(new char[] { 'x', '*', '×' }, StringSplitOptions.RemoveEmptyEntries);
                                    if (parts.Length != 2) throw new ArgumentException("--paper 需要写成 210x297（宽x高，mm）。");
                                    o.PaperWmm = ParseDouble(parts[0]);
                                    o.PaperHmm = ParseDouble(parts[1]);
                                }
                            }
                            break;
                    }
                }
                foreach (string target in new[] { o.RenderPath, o.PdfPath, o.TestCardPath, o.PrintPreviewPath, o.SaveSettingsPath, o.OutputTemplate, o.UiTestPath })
                    if (IsBtw(target)) throw new ArgumentException("输出文件不能使用 .btw 扩展名。请选择新的 XML、PNG 或 PDF 文件。");
                if (o.ListTemplates && args.Length != 1)
                    throw new ArgumentException("--list-templates 不能与其他选项组合。");
                if (o.ImportBtw && o.ImportXml)
                    throw new ArgumentException("--import-btw 与 --import-xml 不能同用。");
                if (o.TemplateCode != null && o.SettingsPath != null)
                    throw new ArgumentException("--template-code 不能与 --settings、--import-btw 或 --import-xml 同用。");
                return o;
            }

            private static string Next(string[] args, ref int i)
            {
                if (i + 1 >= args.Length) throw new ArgumentException("参数 " + args[i] + " 缺少取值。");
                return args[++i];
            }

            private static int ParseInt(string s, int fallback)
            {
                int v;
                return int.TryParse(s, out v) ? v : fallback;
            }

            private static double ParseDouble(string s)
            {
                double v;
                return double.TryParse(s, System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out v) ? v : 0;
            }

            public const string Usage =
@"bearlp 自助标签模板设计器

图形界面： 直接双击 bearlp.exe（顶部即打印机选择 + 打印 + 导出 PDF）
           或 bearlp.exe --template-code 标准厂内码 以目录中的模板打开界面

通用对象模板：bearlp.exe --settings template.xml --data-file fields.json --render sample.png --no-print
  fields.json 可使用 UTF-8 扁平字段、嵌套业务对象或 CETA 的单件 data 数组（含序列化数组字符串）。
  字段支持用点号取嵌套路径，绑定的值为文本。
模板目录：EXE 同级 template 文件夹，只列有效的 bearlp XML。编码即文件名（不含 .xml）。
  列出可选编码：bearlp.exe --list-templates
  查看版本与实际程序路径：bearlp.exe --version
  导出可编辑 XML：bearlp.exe --template-code 自助-资产标签 --export-xml D:\labels\资产.xml
  导出原生 BTW：bearlp.exe --template-code 自助-资产标签 --export-btw D:\labels\资产.btw
  在「导入模板…」中选 .xml 或 .btw；
  也可运行 bearlp.exe --import-xml input.xml --out-template new.xml（BTW 改用 --import-btw）。
  导入结果为 template\new.xml。采集字段并预览：bearlp.exe --template-code new --data-file fields.json --render sample.png --no-print

命令行（供 MES / 批处理调用）：
  bearlp.exe --print --code 3911013500222FNVQ100487 --pn 3120909618 --mo MO603236-1
                 [--date 2026-10-14] [--copies 5] [--step 1] [--printer ""Zebra ZT410""]

只生成预览图（不打印）：
  bearlp.exe --render out.png [--dpi 300] [--code ...] [--pn ...] [--mo ...] [--date ...]

售后二维码标签（--qr-content 传完整售后链接或二维码原文）：
  bearlp.exe --template-code SAMPLEF --render out.png --no-print
                 --qr-content ""DEMO-SERVICE-000123"" --sku DEMO-AC01 --sn DEMO000123

导出 PDF（不经过虚拟打印机，页面就是标签实际尺寸，推荐用于送印/留档）：
  bearlp.exe --pdf D:\labels\out.pdf [--dpi 300] [--copies N] [--code ...]

打印预览（走真实驱动流程但不消耗标签，抓出「打印机会打成什么样」）：
  bearlp.exe --print-preview out.png --printer ""Zebra ZT410""

打印机体检与驱动预检（打印跑偏或纸型选错时先跑这个）：
  纸型按毫米比较、同一方向对同一方向，容差 1 mm；60×20 与 66×20 不会互相选中，
  180×80 与 80×180 方向不符会明确报出。--probe 和 --print-preview 输出同一套判定：
  期望/实际纸型、走纸方向、可打印范围（含硬边距）、实际 DPI，以及条码能否按点渲染。
  明确不匹配、会被裁或条码渲染不出时，--print 在入队前中止并返回退出码 4；
  驱动没上报的能力显示「未确认」，不当作已通过。
  bearlp.exe --probe [--printer ""Zebra ZT410""]

生成并保存一份配置文件（可拷到多台电脑）：
  bearlp.exe --save-settings D:\labels\FNVQ100487.xml [--width 50] [--height 22] [--across 2] [--gap 0] --no-print

说明：
  --date    生产日期，可写 2026-10-14 / 2026/10/14 / 20261014，输出格式见 --date-format
  --date-format  日期显示格式，默认 yyyy-MM-dd（可写 ""yyyy年MM月dd日""）
  --no-date 不打印生产日期
  --copies  打印张数。同版同码模板按份计，每份占一整版。
  --driver-copies  相同内容且单拼时，把份数交给 Windows 打印驱动。
  --doc-name  Windows 队列里的文档名（站端据此关联作业回执；默认 ""bearlp CLI""）。
  --step    尾部流水递增步长。0 表示同码；同版同码模板只在换版时递增。
  --across  横向拼数（现场 50×22 双拼填 2，版面即 100×22）
  --gap     拼与拼之间的间隙 mm（kiss-cut 无间隙填 0）
  --align   纸张比版面大时内容摆哪：left（默认，左上）/ hcenter（水平居中）/ center（居中）
            内容尺寸永远按毫米固定，纸大只留白，绝不会跟着放大
  --fill    张数不足一版时是否补满：1（默认，复用上一张）/ 0（留白）。
            双拼只打 1 张时，1 会打出两个相同图案，0 会打成半版空白
  --render-mode  sharp（默认，单色锐利）/ aa（抗锯齿）。热敏是 1 位设备，aa 会把笔画变灰丢点
  --thicken  文字加粗点数 0~2，默认 1。小字号发浅时调到 2（条码不受影响）
  --paper   导出 PDF 的纸张，默认等于版面。可写 a4 / a5 / letter 或 210x297
            （加了它，PDF 页面是大纸，标签仍按 100×22 原尺寸贴在指定位置）
  --render  按指定分辨率把整版渲染成 PNG，用于核版和留档
  --dpi     预览/PDF 的位图分辨率，默认 300
  --width/--height  单张标签尺寸，配合 --save-settings 批量下发配置

自检卡（分辨「图稿太细」还是「机器浓度不够」）：
  bearlp.exe --testcard card.png [--printer 「Zebra ZT410」] [--no-print]
  卡上并排：抗锯齿 / 单色 / 单色+1点 / 单色+2点，右侧是 1 点细线与 50% 棋盘

注意：--print 走的是打印机驱动，纸型必须由驱动支持（标签机要在驱动里建好尺寸）。
      预检按毫米核对驱动纸型，宽对宽、高对高，容差 1 mm；相邻规格（如 60×20 与 66×20）
      或方向相反的纸型都不会被当作同一规格。宽高、方向或可打印范围对不上时直接阻止提交。
      虚拟 PDF 打印机（Microsoft Print to PDF / WPS / Foxit）会忽略自定义小纸张、
      按 A4 出图，要 PDF 请用 --pdf 而不是打到虚拟打印机。
";
        }
    }
}
