using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Printing;
using System.Linq;
using System.Text;

namespace bearlp
{
    /// <summary>纸型比较结果。统一按毫米判定，同一方向对同一方向，容差 1 mm。</summary>
    public sealed class PaperMatch
    {
        public PaperSize Paper;
        public double ExpectedWidthMm, ExpectedHeightMm;
        public int ExpectedWidthHundredth, ExpectedHeightHundredth;
        public double DeltaWidthMm, DeltaHeightMm;
        public bool OrientationMismatch;

        public bool Found { get { return Paper != null; } }

        public bool WithinTolerance
        {
            get
            {
                return Found && !OrientationMismatch &&
                    PrinterProbe.WithinTolerance(Paper.Width, Paper.Height,
                        ExpectedWidthHundredth, ExpectedHeightHundredth);
            }
        }

        public string Describe()
        {
            if (!Found) return "驱动未列出接近的纸型";
            if (OrientationMismatch)
                return string.Format("同尺寸但方向相反：驱动 {0:F1}×{1:F1} mm，期望 {2:F1}×{3:F1} mm{4}",
                    ActualWidthMm, ActualHeightMm, ExpectedWidthMm, ExpectedHeightMm, PaperName);
            if (WithinTolerance)
                return string.Format("匹配「{0}」（偏差 {1:F2} / {2:F2} mm，容差 {3:F1} mm）",
                    Paper.PaperName, DeltaWidthMm, DeltaHeightMm, PrinterProbe.PaperToleranceMm);
            return string.Format("不匹配：驱动 {0:F1}×{1:F1} mm，期望 {2:F1}×{3:F1} mm，偏差 {4:F1} / {5:F1} mm{6}",
                ActualWidthMm, ActualHeightMm, ExpectedWidthMm, ExpectedHeightMm,
                DeltaWidthMm, DeltaHeightMm, PaperName);
        }

        private string PaperName
        {
            get { return Paper != null && !string.IsNullOrEmpty(Paper.PaperName) ? "（" + Paper.PaperName + "）" : ""; }
        }

        public double ActualWidthMm
        {
            get { return Paper == null ? 0 : Paper.Width / 100.0 * 25.4; }
        }

        public double ActualHeightMm
        {
            get { return Paper == null ? 0 : Paper.Height / 100.0 * 25.4; }
        }
    }

    /// <summary>打印前从驱动读到的实际值，以及按版面判定出的阻止项、提示项和未确认项。</summary>
    public sealed class DriverCheck
    {
        public string Queue = "";
        public bool QueueAvailable;
        public bool DriverReported;
        public double ExpectedWidthMm, ExpectedHeightMm;
        public string ExpectedOrientation = "";
        public string PaperName = "";
        public double PaperWidthMm, PaperHeightMm;
        public double PrintableWidthMm, PrintableHeightMm;
        public double HardMarginXMm, HardMarginYMm;
        public int DpiX, DpiY;
        public bool PaperMatched, PaperOrientationMismatch, PaperTooSmall, PaperTooLarge, CustomPaper;
        public int Labels = 1, LabelsPerPage = 1, EstimatedPages = 1;

        /// <summary>本次是否按「使用驱动默认纸型」适配（模板配置 UseProgramPaperSize=false）。</summary>
        public bool Adaptive;
        /// <summary>适配比例，1 = 原尺寸。</summary>
        public double Scale = 1.0;
        /// <summary>适配诊断：模板输出尺寸、驱动纸型、可打印尺寸、DPI、比例与摆放。</summary>
        public string FitNote = "";
        /// <summary>本次预检使用的适配结果，供界面与命令行共用。</summary>
        public PrintFit Fit;

        public readonly List<string> Blocking = new List<string>();
        public readonly List<string> Warnings = new List<string>();
        public readonly List<string> Unconfirmed = new List<string>();

        public bool Blocked { get { return Blocking.Count > 0; } }

        public bool Shrunk { get { return Adaptive && Scale < 1.0 - PrintFit.ShrinkEpsilon; } }

        /// <summary>适配比例的显示文字，供纸型摘要与命令行共用。</summary>
        public string ScaleText
        {
            get
            {
                if (Math.Abs(Scale - 1.0) < PrintFit.ShrinkEpsilon) return "100%";
                return (Scale * 100.0).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) + "%";
            }
        }

        public string Summary
        {
            get
            {
                var parts = new List<string>();
                if (Adaptive && !string.IsNullOrEmpty(FitNote))
                {
                    parts.Add(FitNote);
                }
                else
                {
                    if (QueueAvailable && DriverReported)
                        parts.Add(string.Format("纸 {0:F1}×{1:F1}mm / 期望 {2:F1}×{3:F1}mm", PaperWidthMm, PaperHeightMm,
                            ExpectedWidthMm, ExpectedHeightMm));
                    if (DpiX > 0) parts.Add(string.Format("{0}×{1}dpi", DpiX, DpiY));
                }
                parts.Add(string.Format("预计 {0} 版 / {1} 张", EstimatedPages, Labels));
                if (Blocked) parts.Add("★ 预检未通过：" + Blocking[0]);
                else if (Unconfirmed.Count > 0) parts.Add("部分未确认：" + Unconfirmed[0]);
                else if (Warnings.Count > 0) parts.Add(Warnings[0]);
                return string.Join(" · ", parts.ToArray());
            }
        }

        public string Report
        {
            get
            {
                var sb = new StringBuilder();
                sb.AppendLine("=== 驱动预检 ===");
                sb.AppendLine("队列        : " + (string.IsNullOrEmpty(Queue) ? "（默认打印机）" : Queue) +
                    (QueueAvailable ? "（可用）" : "（不可用）"));
                sb.AppendLine(string.Format("期望版面    : {0:F2} × {1:F2} mm（{2}）",
                    ExpectedWidthMm, ExpectedHeightMm, ExpectedOrientation));
                if (Adaptive)
                {
                    sb.AppendLine("纸型模式    : 使用驱动默认纸型（整版放不下时等比缩小）");
                    sb.AppendLine(string.Format("驱动纸型    : {0:F2} × {1:F2} mm{2}", PaperWidthMm, PaperHeightMm,
                        string.IsNullOrEmpty(PaperName) ? "" : "  「" + PaperName + "」"));
                    sb.AppendLine(string.Format("可打印范围  : {0:F2} × {1:F2} mm（硬边距 {2:F2} / {3:F2} mm）",
                        PrintableWidthMm, PrintableHeightMm, HardMarginXMm, HardMarginYMm));
                    sb.AppendLine(string.Format("分辨率      : {0} × {1} dpi", DpiX, DpiY));
                    if (!string.IsNullOrEmpty(FitNote)) sb.AppendLine("适配结果    : " + FitNote);
                }
                else if (DriverReported)
                {
                    sb.AppendLine(string.Format("驱动纸型    : {0:F2} × {1:F2} mm{2}",
                        PaperWidthMm, PaperHeightMm, string.IsNullOrEmpty(PaperName) ? "" : "  「" + PaperName + "」"));
                    sb.AppendLine("纸型判定    : " + PaperVerdict);
                    sb.AppendLine(string.Format("可打印范围  : {0:F2} × {1:F2} mm（硬边距 {2:F2} / {3:F2} mm）",
                        PrintableWidthMm, PrintableHeightMm, HardMarginXMm, HardMarginYMm));
                    sb.AppendLine(string.Format("分辨率      : {0} × {1} dpi", DpiX, DpiY));
                }
                else
                {
                    sb.AppendLine("驱动纸型    : 未确认（驱动未上报页面设置或测量图形）");
                }
                sb.AppendLine(string.Format("预计标签    : {0} 张 / {1} 版（每版 {2} 个格子）",
                    Labels, EstimatedPages, LabelsPerPage));
                foreach (string line in Blocking) sb.AppendLine("  ★ 阻止提交：" + line);
                foreach (string line in Warnings) sb.AppendLine("  · 提示：" + line);
                foreach (string line in Unconfirmed) sb.AppendLine("  · 未确认：" + line);
                sb.Append("结论        : " + (Blocked ? "阻止提交（先处理上面的★项）" :
                    (Unconfirmed.Count > 0 ? "可以提交，部分能力未确认" : "通过")));
                return sb.ToString();
            }
        }

        private string PaperVerdict
        {
            get
            {
                if (PaperOrientationMismatch) return "★ 方向与版面不符";
                if (PaperMatched) return "匹配";
                if (PaperTooSmall) return "★ 比版面小，会裁切";
                if (PaperTooLarge) return "大于版面（内容按原尺寸输出，不缩放）";
                return "未确认";
            }
        }
    }

    /// <summary>打印时实际会请求的纸型。与 PreviewPrint / Print 共用同一套判定。</summary>
    public sealed class PaperSelection
    {
        public PaperSize Paper;
        public bool Custom;
        public bool MatchedFromDriver;
        public string Note = "";
        public string BlockingNote = "";
    }

    /// <summary>
    /// 打印机体检：把「打印时机到底拿到什么 Graphics」打印出来。
    /// 关键在 PageUnit —— 屏幕/位图 Graphics 的 Display 单位等于像素，
    /// 而打印机 Graphics 的 Display 单位是 1/100 英寸。同一份像素坐标，
    /// 后者会按 1/100 英寸解释，结果就是尺寸放大 dpi/100 倍、整版飞出纸外。
    /// 纸型比较统一走 MatchPaper / SelectPaper，正式打印、打印预览和命令行预检共用。
    /// </summary>
    public static class PrinterProbe
    {
        /// <summary>纸型容差（毫米）。沿用现有旋转路径约 1 mm 的口径，驱动取整误差不超过 0.3 mm。</summary>
        public const double PaperToleranceMm = 1.0;

        public static int ToleranceHundredthInch
        {
            get { return Math.Max(4, MmToHundredthInch(PaperToleranceMm)); }
        }

        public static int MmToHundredthInch(double mm)
        {
            return (int)Math.Round(mm / 25.4 * 100.0);
        }

        public static double HundredthInchToMm(double value)
        {
            return value / 100.0 * 25.4;
        }

        /// <summary>驱动纸型与期望尺寸是否在容差内（同一方向，允许毫米取整）。</summary>
        public static bool WithinTolerance(int paperWidth, int paperHeight, int expectedWidth, int expectedHeight)
        {
            int tolerance = ToleranceHundredthInch;
            return Math.Abs(paperWidth - expectedWidth) <= tolerance &&
                   Math.Abs(paperHeight - expectedHeight) <= tolerance;
        }

        /// <summary>
        /// 在驱动支持的纸型里找同一规格的一张：宽对宽、高对高，各自容差 1 mm。
        /// 60×20 与 66×20 相差 6 mm，不再互相匹配；180×80 与 80×180 也不互换方向。
        /// </summary>
        public static PaperMatch MatchPaper(IEnumerable<PaperSize> papers, double widthMm, double heightMm)
        {
            var match = new PaperMatch
            {
                ExpectedWidthMm = widthMm,
                ExpectedHeightMm = heightMm,
                ExpectedWidthHundredth = MmToHundredthInch(widthMm),
                ExpectedHeightHundredth = MmToHundredthInch(heightMm)
            };
            if (papers == null) return match;
            int width = match.ExpectedWidthHundredth, height = match.ExpectedHeightHundredth;
            int tolerance = ToleranceHundredthInch;
            PaperSize direct = null, swapped = null;
            int directDiff = int.MaxValue, swappedDiff = int.MaxValue;
            foreach (PaperSize paper in papers)
            {
                if (paper == null || paper.Width <= 0 || paper.Height <= 0) continue;
                int dw = Math.Abs(paper.Width - width), dh = Math.Abs(paper.Height - height);
                if (dw <= tolerance && dh <= tolerance)
                {
                    if (dw + dh < directDiff) { directDiff = dw + dh; direct = paper; }
                    continue;
                }
                int sw = Math.Abs(paper.Width - height), sh = Math.Abs(paper.Height - width);
                if (sw <= tolerance && sh <= tolerance && sw + sh < swappedDiff) { swappedDiff = sw + sh; swapped = paper; }
            }
            if (direct == null && swapped != null)
            {
                match.OrientationMismatch = true;
                direct = swapped;
            }
            if (direct != null)
            {
                match.Paper = direct;
                match.DeltaWidthMm = Math.Abs(HundredthInchToMm(direct.Width) - widthMm);
                match.DeltaHeightMm = Math.Abs(HundredthInchToMm(direct.Height) - heightMm);
            }
            return match;
        }

        /// <summary>在驱动支持的纸型里找最接近的一张（避免自定义尺寸被忽略）。</summary>
        public static PaperSize FindPaper(PrinterSettings ps, double wMm, double hMm)
        {
            PaperMatch match = MatchPaper(PaperList(ps), wMm, hMm);
            return match.WithinTolerance ? match.Paper : null;
        }

        private static List<PaperSize> PaperList(PrinterSettings ps)
        {
            var list = new List<PaperSize>();
            if (ps == null) return list;
            try
            {
                foreach (PaperSize paper in ps.PaperSizes) list.Add(paper);
            }
            catch { }
            return list;
        }

        /// <summary>
        /// 选纸：优先用驱动里已存在的同规格纸型（Zebra 等标签驱动都靠这个），
        /// 没有才塞自定义尺寸（多数 PDF/办公驱动会忽略，所以另有 PDF 导出兜底）。
        /// 返回实际请求的纸型，供预检和打印共用。
        /// </summary>
        public static PaperSelection SelectPaper(PrinterSettings ps, LabelSpec spec, PageSettings page)
        {
            var selection = new PaperSelection();
            if (page == null) throw new ArgumentNullException("page");
            if (!spec.UseProgramPaperSize)
            {
                // 使用驱动默认纸型：纸型和方向都照驱动现在的设置，不在这里改。
                selection.Paper = page.PaperSize;
                selection.Note = "";
                return selection;
            }
            if (spec.PrintRotationDegrees != 0) page.Landscape = false;
            int width = MmToHundredthInch(spec.PrintWidthMm);
            int height = MmToHundredthInch(spec.PrintHeightMm);
            if (spec.PrintRotationDegrees != 0 && page.PaperSize != null &&
                WithinTolerance(page.PaperSize.Width, page.PaperSize.Height, width, height))
            {
                selection.Paper = page.PaperSize;
                selection.MatchedFromDriver = true;
                return selection;
            }
            PaperMatch match = MatchPaper(PaperList(ps), spec.PrintWidthMm, spec.PrintHeightMm);
            if (match.WithinTolerance &&
                (spec.PrintRotationDegrees == 0 || WithinTolerance(match.Paper.Width, match.Paper.Height, width, height)))
            {
                try
                {
                    page.PaperSize = match.Paper;
                    selection.Paper = match.Paper;
                    selection.MatchedFromDriver = true;
                    return selection;
                }
                catch (Exception ex) { selection.Note = "；驱动拒绝切换纸型：" + ex.Message; }
            }

            try
            {
                var custom = new PaperSize("Label", width, height);
                page.PaperSize = custom;
                selection.Paper = page.PaperSize;
                selection.Custom = true;
                return selection;
            }
            catch (Exception ex)
            {
                selection.Paper = page.PaperSize;
                selection.BlockingNote = "驱动不接受自定义纸型，请先在打印机属性里建好 " +
                    string.Format("{0:F0}×{1:F0}mm", spec.PrintWidthMm, spec.PrintHeightMm) + "（" + ex.Message + "）";
                return selection;
            }
        }

        /// <summary>按队列预检：纸型、方向、可打印范围、DPI 和条码是否能按点渲染。</summary>
        public static DriverCheck Inspect(LabelSpec spec, string printerName, int labels = 1)
        {
            return Inspect(spec, printerName, labels, null);
        }

        /// <summary>按实际待打印数据预检：驱动默认纸型下逐页核对缩小后的条码。</summary>
        public static DriverCheck Inspect(LabelSpec spec, string printerName, IList<LabelData> labels)
        {
            return Inspect(spec, printerName, labels == null ? 1 : labels.Count, labels);
        }

        private static DriverCheck Inspect(LabelSpec spec, string printerName, int labelCount, IList<LabelData> labels)
        {
            if (spec == null) throw new ArgumentNullException("spec");
            var check = new DriverCheck
            {
                ExpectedWidthMm = spec.PrintWidthMm,
                ExpectedHeightMm = spec.PrintHeightMm,
                Labels = Math.Max(1, labelCount),
                LabelsPerPage = Math.Max(1, spec.LabelsAcross),
                Adaptive = !spec.UseProgramPaperSize
            };
            check.EstimatedPages = (int)Math.Ceiling(check.Labels / (double)check.LabelsPerPage);
            check.ExpectedOrientation = spec.PrintRotationDegrees != 0
                ? string.Format("整版顺时针 {0}°，走纸方向按输出尺寸", spec.PrintRotationDegrees)
                : (spec.PrintWidthMm >= spec.PrintHeightMm ? "横向走纸" : "纵向走纸");

            PrinterSettings probe;
            try
            {
                probe = new PrinterSettings();
                if (!string.IsNullOrWhiteSpace(printerName)) probe.PrinterName = printerName;
            }
            catch (Exception ex)
            {
                check.Unconfirmed.Add("读取打印机失败：" + ex.Message);
                return check;
            }
            check.Queue = probe.PrinterName;
            try { check.QueueAvailable = probe.IsValid; }
            catch (Exception ex) { check.Unconfirmed.Add("无法确认打印机状态：" + ex.Message); }
            if (!check.QueueAvailable)
            {
                check.Blocking.Add("打印机不可用：" + (string.IsNullOrEmpty(check.Queue) ? "默认打印机" : check.Queue));
                return check;
            }

            PageSettings page;
            try { page = (PageSettings)probe.DefaultPageSettings.Clone(); }
            catch (Exception ex)
            {
                check.Unconfirmed.Add("驱动未上报页面设置：" + ex.Message);
                return check;
            }

            try
            {
                using (Graphics g = probe.CreateMeasurementGraphics(page))
                {
                    check.DpiX = (int)Math.Round(g.DpiX);
                    check.DpiY = (int)Math.Round(g.DpiY);
                }
            }
            catch (Exception ex)
            {
                check.Unconfirmed.Add("驱动未上报分辨率：" + ex.Message);
            }

            PaperSelection selection;
            try { selection = SelectPaper(probe, spec, page); }
            catch (Exception ex)
            {
                check.Unconfirmed.Add("读取驱动纸型失败：" + ex.Message);
                return check;
            }

            if (check.Adaptive) InspectAdaptivePaper(check, spec, probe, page, selection, labels);
            else InspectProgramPaper(check, spec, probe, page, selection);
            return check;
        }

        /// <summary>
        /// 驱动默认纸型：不再要求纸型与版面一致，按可打印区等比缩小；
        /// 缩小后仍放不下或条码不满足渲染要求才拦截。
        /// </summary>
        private static void InspectAdaptivePaper(DriverCheck check, LabelSpec spec, PrinterSettings probe,
            PageSettings page, PaperSelection selection, IList<LabelData> labels)
        {
            PrintFit fit = PrintFit.ForPage(spec, page, check.DpiX, check.DpiY);
            check.Fit = fit;
            check.FitNote = fit.Note;
            check.Scale = fit.Scale;
            check.DriverReported = fit.PaperWidthMm > 0;
            check.PaperName = fit.PaperName;
            check.PaperWidthMm = fit.PaperWidthMm;
            check.PaperHeightMm = fit.PaperHeightMm;
            check.PrintableWidthMm = fit.PrintableWidthMm;
            check.PrintableHeightMm = fit.PrintableHeightMm;
            check.HardMarginXMm = fit.HardMarginXMm;
            check.HardMarginYMm = fit.HardMarginYMm;
            check.CustomPaper = selection != null && selection.Custom;
            check.PaperMatched = check.DriverReported && WithinTolerance(
                MmToHundredthInch(fit.PaperWidthMm), MmToHundredthInch(fit.PaperHeightMm),
                MmToHundredthInch(spec.PrintWidthMm), MmToHundredthInch(spec.PrintHeightMm));

            if (fit.Blocked)
            {
                check.Blocking.Add(fit.Blocking);
                return;
            }
            check.Warnings.AddRange(fit.Warnings);
            check.Unconfirmed.AddRange(fit.Unconfirmed);
            if (fit.Shrunk)
                check.Warnings.Add(string.Format("整版放不进可打印区，已等比缩小到 {0}（{1:F1}×{2:F1} mm），按「{3}」摆放。",
                    fit.ScaleText, fit.ScaledWidthMm, fit.ScaledHeightMm, PrintFit.AlignName(spec.PageAlign)));

            if (check.DpiX > 0 && check.DpiY > 0)
            {
                FitBarcodeReport bars = fit.CheckBarcodes(spec, labels);
                check.Blocking.AddRange(bars.Blocking);
                check.Warnings.AddRange(bars.Warnings);
                check.Unconfirmed.AddRange(bars.Unconfirmed);
            }
            else
            {
                check.Unconfirmed.Add("条码渲染未确认：驱动未上报实际 DPI。");
            }
        }

        /// <summary>按模板输出尺寸请求纸型：沿用原有纸型匹配与裁切判定。</summary>
        private static void InspectProgramPaper(DriverCheck check, LabelSpec spec, PrinterSettings probe,
            PageSettings page, PaperSelection selection)
        {
            PaperSize requested = selection.Paper;
            if (requested == null || requested.Width <= 0 || requested.Height <= 0)
            {
                check.Unconfirmed.Add("驱动未上报纸型，按版面尺寸继续，实际值需现场核对");
                check.CustomPaper = selection.Custom;
            }
            else
            {
                check.DriverReported = true;
                check.CustomPaper = selection.Custom;
                check.PaperName = requested.PaperName;
                check.PaperWidthMm = HundredthInchToMm(requested.Width);
                check.PaperHeightMm = HundredthInchToMm(requested.Height);
                check.PaperMatched = selection.MatchedFromDriver;
                if (!selection.MatchedFromDriver)
                {
                    // 纸型不是从驱动列表里选出来的：宽对宽、高对高逐项判定，
                    // 只有当驱动纸型确实小于版面（会被裁）或方向相反时才算明确不匹配。
                    check.PaperMatched = WithinTolerance(requested.Width, requested.Height,
                        MmToHundredthInch(spec.PrintWidthMm), MmToHundredthInch(spec.PrintHeightMm));
                    if (!check.PaperMatched)
                    {
                        check.PaperOrientationMismatch = WithinTolerance(requested.Width, requested.Height,
                            MmToHundredthInch(spec.PrintHeightMm), MmToHundredthInch(spec.PrintWidthMm));
                    }
                    check.PaperTooSmall = check.PaperWidthMm + PaperToleranceMm < spec.PrintWidthMm ||
                                          check.PaperHeightMm + PaperToleranceMm < spec.PrintHeightMm;
                    check.PaperTooLarge = !check.PaperTooSmall &&
                        (check.PaperWidthMm > spec.PrintWidthMm + PaperToleranceMm ||
                         check.PaperHeightMm > spec.PrintHeightMm + PaperToleranceMm);
                }
                if (check.PaperOrientationMismatch)
                    check.Blocking.Add(string.Format("驱动纸型方向与版面不符：驱动 {0:F1}×{1:F1} mm，版面需要 {2:F1}×{3:F1} mm。请在驱动里按走纸方向建纸型，或调整模板的打印旋转，或改用「使用驱动默认纸型」。",
                        check.PaperWidthMm, check.PaperHeightMm, spec.PrintWidthMm, spec.PrintHeightMm));
                else if (check.PaperTooSmall)
                    check.Blocking.Add(string.Format("驱动纸型比版面小，边缘会被裁：驱动 {0:F1}×{1:F1} mm，版面 {2:F1}×{3:F1} mm。",
                        check.PaperWidthMm, check.PaperHeightMm, spec.PrintWidthMm, spec.PrintHeightMm));
                else if (check.PaperTooLarge && check.PaperMatched)
                    check.Warnings.Add(string.Format("驱动纸型大于版面 {0:F1}×{1:F1} mm，内容按原尺寸输出，不缩放。", check.PaperWidthMm, check.PaperHeightMm));
                else if (check.PaperMatched && selection.Custom)
                    check.Unconfirmed.Add("驱动纸型列表里没有同规格纸型，已按自定义尺寸提交；驱动是否接受需现场核对。");
            }

            if (!string.IsNullOrEmpty(selection.BlockingNote)) check.Blocking.Add(selection.BlockingNote);

            if (DriverPaperList(probe).Count > 0 && selection.Custom)
            {
                PaperMatch nearest = NearestPaper(probe, spec.PrintWidthMm, spec.PrintHeightMm);
                if (nearest.Found && !nearest.WithinTolerance && nearest.DeltaWidthMm <= 15 && nearest.DeltaHeightMm <= 15)
                    check.Blocking.Add(string.Format("驱动里没有 {0:F0}×{1:F0}mm 的纸型，最接近的是「{2}」（{3:F1}×{4:F1} mm）。先在驱动里建好该纸型再打印。",
                        spec.PrintWidthMm, spec.PrintHeightMm, nearest.Paper.PaperName, nearest.ActualWidthMm, nearest.ActualHeightMm));
            }

            try
            {
                check.HardMarginXMm = HundredthInchToMm(page.HardMarginX);
                check.HardMarginYMm = HundredthInchToMm(page.HardMarginY);
                double paperWidthMm = check.DriverReported ? check.PaperWidthMm : spec.PrintWidthMm;
                double paperHeightMm = check.DriverReported ? check.PaperHeightMm : spec.PrintHeightMm;
                // 驱动返回的 PrintableArea 是按默认纸型算的，切换纸型后可能没刷新；
                // 只有它不超过本次纸型时才采信，否则按纸张减硬边距估算。
                check.PrintableWidthMm = paperWidthMm - 2 * check.HardMarginXMm;
                check.PrintableHeightMm = paperHeightMm - 2 * check.HardMarginYMm;
                RectangleF area = page.PrintableArea;
                if (area.Width > 0 && area.Height > 0)
                {
                    double reportedWidthMm = HundredthInchToMm(area.Width);
                    double reportedHeightMm = HundredthInchToMm(area.Height);
                    if (reportedWidthMm <= paperWidthMm + PaperToleranceMm &&
                        reportedHeightMm <= paperHeightMm + PaperToleranceMm)
                    {
                        check.PrintableWidthMm = reportedWidthMm;
                        check.PrintableHeightMm = reportedHeightMm;
                    }
                }
                if (check.HardMarginXMm > 0.5 || check.HardMarginYMm > 0.5)
                    check.Warnings.Add(string.Format("硬边距 {0:F2}/{1:F2} mm 已在打印时补偿，可打印范围按纸张减硬边距计算。",
                        check.HardMarginXMm, check.HardMarginYMm));
                if (check.PrintableWidthMm + PaperToleranceMm < spec.PrintWidthMm ||
                    check.PrintableHeightMm + PaperToleranceMm < spec.PrintHeightMm)
                    check.Blocking.Add(string.Format("可打印范围不足，边缘会被裁：可打印 {0:F1}×{1:F1} mm，版面 {2:F1}×{3:F1} mm。",
                        check.PrintableWidthMm, check.PrintableHeightMm, spec.PrintWidthMm, spec.PrintHeightMm));
            }
            catch (Exception ex)
            {
                check.Unconfirmed.Add("读取可打印范围失败：" + ex.Message);
            }

            if (check.DpiX > 0 && check.DpiY > 0) CheckRenderableAtDpi(check, spec);
            else check.Unconfirmed.Add("条码渲染未确认：驱动未上报实际 DPI。");
        }

        private static List<PaperSize> DriverPaperList(PrinterSettings ps)
        {
            return PaperList(ps);
        }

        private static PaperMatch NearestPaper(PrinterSettings ps, double widthMm, double heightMm)
        {
            var best = new PaperMatch
            {
                ExpectedWidthMm = widthMm,
                ExpectedHeightMm = heightMm,
                ExpectedWidthHundredth = MmToHundredthInch(widthMm),
                ExpectedHeightHundredth = MmToHundredthInch(heightMm)
            };
            double bestDiff = double.MaxValue;
            foreach (PaperSize paper in PaperList(ps))
            {
                if (paper == null || paper.Width <= 0 || paper.Height <= 0) continue;
                double dw = Math.Abs(HundredthInchToMm(paper.Width) - widthMm);
                double dh = Math.Abs(HundredthInchToMm(paper.Height) - heightMm);
                if (dw + dh < bestDiff)
                {
                    bestDiff = dw + dh;
                    best.Paper = paper;
                    best.DeltaWidthMm = dw;
                    best.DeltaHeightMm = dh;
                }
            }
            return best;
        }

        /// <summary>条码/二维码在当前 DPI 下是否还能按整点渲染；不足 1 点就无法稳定出码。</summary>
        private static void CheckRenderableAtDpi(DriverCheck check, LabelSpec spec)
        {
            if (spec.GenericLayout != null)
            {
                LabelData ruleSample = null;
                if (TemplateBusinessRules.HasRules(spec.GenericLayout)) {
                    ruleSample = new LabelData();
                    foreach (string key in spec.GenericLayout.FieldNames()) ruleSample.Fields[key] = spec.GenericLayout.SampleFor(key);
                }
                foreach (GenericLabelObject obj in spec.GenericLayout.Objects)
                {
                    if (obj == null || !obj.Printable) continue;
                    string sample;
                    try {
                        if (ruleSample != null && !TemplateBusinessRules.IsVisible(obj, spec.GenericLayout, ruleSample)) continue;
                        sample = ruleSample != null ? obj.Resolve(ruleSample, spec.GenericLayout) : string.IsNullOrEmpty(obj.Field) ? obj.Text : spec.GenericLayout.SampleFor(obj.Field);
                    }
                    catch (Exception ex) { check.Unconfirmed.Add("对象 " + obj.Id + " 的规则示例未确认：" + ex.Message); continue; }
                    bool rotated = obj.RotationDegrees == 90 || obj.RotationDegrees == 270;
                    double widthMm = rotated ? obj.HeightMm : obj.WidthMm;
                    double heightMm = rotated ? obj.WidthMm : obj.HeightMm;
                    if (ExtendedBarcodeSupport.IsExtended(obj.Type))
                    {
                        try { ExtendedBarcode.Validate(ExtendedBarcodeSupport.Kind(obj.Type), sample); }
                        catch (Exception ex) { check.Unconfirmed.Add("对象 " + obj.Id + " 的示例无法编码：" + ex.Message); continue; }
                        try { ExtendedBarcodeSupport.CheckSize(obj, sample, check.DpiX, check.DpiY, spec.PrintRotationDegrees); }
                        catch (Exception ex) { check.Blocking.Add(ex.Message); }
                    }
                    else if (obj.IsLinearBarcode)
                    {
                        int modules = LinearModules(obj, sample, check, obj.Id);
                        if (modules <= 0) continue;
                        double widthPx = widthMm / 25.4 * check.DpiX;
                        double modulePx = widthPx / modules;
                        if (modulePx < 1.0)
                            check.Blocking.Add(string.Format("对象 {0} 在当前 {1}dpi 下每模块只有 {2:F2} 点，条码无法按点渲染。请换更宽的纸型或提高驱动分辨率。",
                                obj.Id, check.DpiX, modulePx));
                        else if (modulePx < 2.0)
                            check.Warnings.Add(string.Format("对象 {0} 在当前 {1}dpi 下每模块 {2:F2} 点，偏窄，扫码成功率会下降。",
                                obj.Id, check.DpiX, modulePx));
                    }
                    else if (obj.Type == GenericObjectType.QrCode)
                    {
                        int qrModules = QrModules(sample, check, obj.Id);
                        if (qrModules <= 0) continue;
                        double sizePx = Math.Min(widthMm / 25.4 * check.DpiX, heightMm / 25.4 * check.DpiY);
                        // 与渲染器同一口径：黑码不足 2 点/模块时渲染器直接中止。
                        if (sizePx / qrModules < 2.0)
                            check.Blocking.Add(string.Format("对象 {0} 的二维码在 {1}dpi 下每模块不足 2 点，无法按点渲染。请加大二维码或提高分辨率。",
                                obj.Id, check.DpiX));
                    }
                }
                return;
            }

            if (spec.AfterSalesQr != null)
            {
                check.Unconfirmed.Add("售后二维码按提交内容编码，模块宽度需在实机核对。");
                return;
            }

            string code = "3911013500222FNVQ100487";
            int fixedModules;
            try { fixedModules = Code128.Encode(code).Modules.Length; }
            catch (Exception ex) { check.Unconfirmed.Add("条码渲染未确认：" + ex.Message); return; }
            double areaPx = (spec.LabelWidthMm - spec.BarcodeLeftMm - spec.BarcodeRightMarginMm) / 25.4 * check.DpiX;
            double dots = areaPx / Math.Max(1, fixedModules);
            if (dots < 1.0)
                check.Blocking.Add(string.Format("当前 {0}dpi 下 Code 128 每模块只有 {1:F2} 点，条码无法按点渲染。请减小条宽设置或提高分辨率。",
                    check.DpiX, dots));
            else if (dots < 2.0)
                check.Warnings.Add(string.Format("当前 {0}dpi 下 Code 128 每模块 {1:F2} 点，偏窄，扫码成功率会下降。", check.DpiX, dots));
        }

        private static int LinearModules(GenericLabelObject obj, string sample, DriverCheck check, string id)
        {
            if (string.IsNullOrWhiteSpace(sample)) return 0;
            try
            {
                return obj.Type == GenericObjectType.Ean13
                    ? Ean13.Encode(sample).Length
                    : Code128.Encode(sample).Modules.Length;
            }
            catch (Exception ex)
            {
                check.Unconfirmed.Add(string.Format("对象 {0} 的示例值无法编码，条码渲染未确认：{1}", id, ex.Message));
                return 0;
            }
        }

        private static int QrModules(string sample, DriverCheck check, string id)
        {
            if (string.IsNullOrWhiteSpace(sample)) return 0;
            try { return QrCode.Encode(sample).GetLength(0); }
            catch (Exception ex)
            {
                check.Unconfirmed.Add(string.Format("对象 {0} 的示例值无法编码为二维码，渲染未确认：{1}", id, ex.Message));
                return 0;
            }
        }

        public static string Report(LabelSpec spec, string printerName)
        {
            StringBuilder sb = new StringBuilder();
            List<string> names = new List<string>();
            if (!string.IsNullOrEmpty(printerName)) names.Add(printerName);
            else foreach (string n in PrinterSettings.InstalledPrinters) names.Add(n);

            sb.AppendLine("=== 打印机体检 ===");
            sb.AppendLine(string.Format("标签版式：{0:F1} × {1:F1} mm（{2} 拼，单张 {3:F1}mm）",
                spec.PageWidthMm, spec.LabelHeightMm, spec.LabelsAcross, spec.LabelWidthMm));
            if (spec.PrintRotationDegrees != 0)
                sb.AppendLine(string.Format("打印输出：{0:F1} × {1:F1} mm（顺时针 {2}°）",
                    spec.PrintWidthMm, spec.PrintHeightMm, spec.PrintRotationDegrees));
            sb.AppendLine();

            foreach (string name in names)
            {
                sb.AppendLine("--- " + name + " ---");
                try
                {
                    DriverCheck check = Inspect(spec, name);
                    sb.AppendLine(check.Report);
                    sb.AppendLine();
                    sb.AppendLine(LegacyDetail(spec, name));
                }
                catch (Exception ex)
                {
                    sb.AppendLine("  读取失败：" + ex.Message);
                }
                sb.AppendLine();
            }

            sb.AppendLine("结论：PageUnit=Display 的打印机必须把 PageUnit 改成 Pixel 再绘制，");
            sb.AppendLine("      否则 1181px 的整版会被当成 11.81 英寸 = 300mm 来画。");
            sb.AppendLine("      纸型比较统一按毫米、同一方向对同一方向，容差 " + PaperToleranceMm.ToString("F1") + " mm；");
            sb.AppendLine("      驱动未上报的能力显示「未确认」，不当作已通过。");
            return sb.ToString();
        }

        private static string LegacyDetail(LabelSpec spec, string printerName)
        {
            StringBuilder sb = new StringBuilder();
            try
            {
                PrinterSettings ps = new PrinterSettings();
                ps.PrinterName = printerName;
                if (!ps.IsValid) return "  （不可用）";
                PageSettings pageSettings = (PageSettings)ps.DefaultPageSettings.Clone();
                PaperSelection selection = SelectPaper(ps, spec, pageSettings);
                using (Graphics g = ps.CreateMeasurementGraphics(pageSettings))
                {
                    sb.AppendLine(string.Format("  分辨率     : {0} × {1} dpi", g.DpiX, g.DpiY));
                    sb.AppendLine(string.Format("  PageUnit   : {0}   PageScale: {1}", g.PageUnit, g.PageScale));

                    float pxPerUnit = g.DpiX / 100f;
                    if (g.PageUnit == GraphicsUnit.Pixel) pxPerUnit = 1f;
                    else if (g.PageUnit == GraphicsUnit.Millimeter) pxPerUnit = g.DpiX / 25.4f;
                    else if (g.PageUnit == GraphicsUnit.Inch) pxPerUnit = g.DpiX;
                    sb.AppendLine(string.Format("  1 单位 ≈   : {0:F2} px  → 若按像素传值，实际放大 {1:F2} 倍", pxPerUnit, pxPerUnit));

                    double needW = spec.PrintWidthMm / 25.4 * g.DpiX;
                    double needH = spec.PrintHeightMm / 25.4 * g.DpiY;
                    GraphicsUnit origUnit = g.PageUnit;
                    double availUnitsW = g.VisibleClipBounds.Width;
                    double availUnitsH = g.VisibleClipBounds.Height;
                    g.PageUnit = GraphicsUnit.Pixel;
                    g.PageScale = 1f;
                    double availPxW = g.VisibleClipBounds.Width;
                    double availPxH = g.VisibleClipBounds.Height;
                    sb.AppendLine(string.Format("  待绘像素   : {0:F0} × {1:F0}", needW, needH));
                    sb.AppendLine(string.Format("  修复前     : 可见区只有 {0:F0}×{1:F0} 个 {2} 单位，要画 {3:F0}×{4:F0} → {5}",
                        availUnitsW, availUnitsH, origUnit, needW, needH,
                        (needW <= availUnitsW && needH <= availUnitsH) ? "勉强放下" : "★ 超出，版式乱掉"));
                    sb.AppendLine(string.Format("  修复后     : PageUnit=Pixel，可见 {0:F0}×{1:F0} px → {2}",
                        availPxW, availPxH,
                        (needW <= availPxW && needH <= availPxH) ? "放得下" : "★ 仍放不下（纸太小）"));
                }
                PageSettings dps = ps.DefaultPageSettings;
                sb.AppendLine(string.Format("  纸张(驱动) : {0}  {1:F1} × {2:F1} mm",
                    dps.PaperSize == null ? "未上报" : dps.PaperSize.PaperName,
                    dps.PaperSize == null ? 0 : HundredthInchToMm(dps.PaperSize.Width),
                    dps.PaperSize == null ? 0 : HundredthInchToMm(dps.PaperSize.Height)));
                sb.AppendLine(string.Format("  硬边距     : 左 {0:F2} 上 {1:F2} mm",
                    HundredthInchToMm((int)Math.Round(dps.HardMarginX)), HundredthInchToMm((int)Math.Round(dps.HardMarginY))));
                sb.AppendLine("  选纸       : " + (selection.Paper == null ? "驱动未上报"
                    : (selection.Custom ? "自定义 " : selection.MatchedFromDriver ? "驱动纸型 " : "沿用 ") +
                      string.Format("{0:F1} × {1:F1} mm", HundredthInchToMm(selection.Paper.Width), HundredthInchToMm(selection.Paper.Height))));
            }
            catch (Exception ex)
            {
                return "  读取失败：" + ex.Message;
            }
            return sb.ToString();
        }
    }
}
