using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Printing;
using System.Globalization;
using System.Text;

namespace bearlp
{
    /// <summary>驱动默认纸型下的条码核对结果：按实际数据逐页算出会阻断提交的项。</summary>
    public sealed class FitBarcodeReport
    {
        public readonly List<string> Blocking = new List<string>();
        public readonly List<string> Warnings = new List<string>();
        public readonly List<string> Unconfirmed = new List<string>();
    }

    /// <summary>
    /// 驱动默认纸型（<see cref="LabelSpec.UseProgramPaperSize"/> = false）下的整版适配。
    ///
    /// 比例取 1、可打印宽 / 整版宽、可打印高 / 整版高三者的最小值：整版放得下就保持原尺寸，
    /// 放不下才等比缩小。整版宽高是旋转后的输出尺寸，已包含拼数与列间距。
    /// 纸型、可打印矩形、硬边距和 DPI 都取自实际页面设置与驱动，取不到时给出明确提示，
    /// 不猜边距。驱动预览、正式打印和离线核对共用这里的计算和条码判定。
    /// </summary>
    public sealed class PrintFit
    {
        /// <summary>比例小于该值即视为需要缩小（避免 0.9999 之类的往返误差被当成缩放）。</summary>
        public const double ShrinkEpsilon = 0.0005;

        /// <summary>可打印矩形与纸张尺寸比较时的容差（毫米），与纸型判定同一口径。</summary>
        public const double AreaToleranceMm = 1.0;

        /// <summary>true = 使用驱动默认纸型（模板配置 false）；false = 按模板输出尺寸请求纸型。</summary>
        public bool DriverPaper;

        /// <summary>整版输出尺寸（毫米，已按打印旋转互换宽高，含拼数与列间距）。</summary>
        public double PageWidthMm;
        public double PageHeightMm;

        /// <summary>驱动默认纸型（毫米）。</summary>
        public double PaperWidthMm;
        public double PaperHeightMm;
        public string PaperName = "";

        /// <summary>驱动报告的可打印矩形（毫米）。</summary>
        public double PrintableWidthMm;
        public double PrintableHeightMm;

        /// <summary>驱动报告的硬边距（毫米）。</summary>
        public double HardMarginXMm;
        public double HardMarginYMm;

        public int DpiX;
        public int DpiY;

        /// <summary>等比缩小比例，1 = 原尺寸。</summary>
        public double Scale = 1.0;

        public int PageAlign;
        public int RotationDegrees;
        public int LabelsAcross = 1;

        /// <summary>非空表示必须阻止提交（无法取得可打印范围等）。</summary>
        public string Blocking = "";
        /// <summary>提示项：驱动未上报纸型等，不阻断。</summary>
        public readonly List<string> Warnings = new List<string>();
        /// <summary>未确认项：无法离线核实的部分。</summary>
        public readonly List<string> Unconfirmed = new List<string>();
        /// <summary>给用户看的一行诊断。</summary>
        public string Note = "";

        /// <summary>回退计算：驱动未上报纸型时按版面尺寸假定，仅供诊断。</summary>
        public bool PaperAssumed;

        public bool Blocked { get { return Blocking.Length > 0; } }

        public bool Shrunk { get { return Scale < 1.0 - ShrinkEpsilon; } }

        public double ScaledWidthMm { get { return PageWidthMm * Scale; } }
        public double ScaledHeightMm { get { return PageHeightMm * Scale; } }

        /// <summary>缩小后的有效输出分辨率；位图重新渲染和条码核对都用它。</summary>
        public double EffectiveDpiX { get { return DpiX > 0 ? DpiX * Scale : 0.0; } }
        public double EffectiveDpiY { get { return DpiY > 0 ? DpiY * Scale : 0.0; } }

        /// <summary>对齐偏移（相对可打印区左上角）。沿用模板的「大纸摆放」设置。</summary>
        public double AlignOffsetXMm
        {
            get { return PageAlign >= 1 && PrintableWidthMm - ScaledWidthMm > 0.01 ? (PrintableWidthMm - ScaledWidthMm) / 2.0 : 0.0; }
        }

        public double AlignOffsetYMm
        {
            get { return PageAlign >= 2 && PrintableHeightMm - ScaledHeightMm > 0.01 ? (PrintableHeightMm - ScaledHeightMm) / 2.0 : 0.0; }
        }

        public string ScaleText
        {
            get { return Math.Abs(Scale - 1.0) < ShrinkEpsilon ? "100%" : (Scale * 100.0).ToString("0.#", CultureInfo.InvariantCulture) + "%"; }
        }

        // ---------------------------------------------------------------- 构造

        /// <summary>
        /// 打印与驱动预览共用：从实际页面设置和本次图形的 DPI 计算适配结果。
        /// 驱动默认纸型以外的路径只记录模板输出尺寸，保持原有行为。
        /// </summary>
        public static PrintFit ForPage(LabelSpec spec, PageSettings page, double dpiX, double dpiY)
        {
            var fit = new PrintFit
            {
                DriverPaper = !spec.UseProgramPaperSize,
                PageWidthMm = spec.PrintWidthMm,
                PageHeightMm = spec.PrintHeightMm,
                PageAlign = spec.PageAlign,
                RotationDegrees = spec.PrintRotationDegrees,
                LabelsAcross = Math.Max(1, spec.LabelsAcross),
                DpiX = (int)Math.Round(dpiX),
                DpiY = (int)Math.Round(dpiY)
            };
            if (!fit.DriverPaper) return fit;

            if (page == null || page.PaperSize == null || page.PaperSize.Width <= 0 || page.PaperSize.Height <= 0)
            {
                fit.Blocking = "驱动未上报默认纸型，无法按「使用驱动默认纸型」计算可打印范围。请在驱动里确认标签纸型，或取消勾选按模板尺寸打印。";
                return fit;
            }

            fit.PaperWidthMm = PrinterProbe.HundredthInchToMm(page.PaperSize.Width);
            fit.PaperHeightMm = PrinterProbe.HundredthInchToMm(page.PaperSize.Height);
            fit.PaperName = page.PaperSize.PaperName ?? "";
            fit.HardMarginXMm = PrinterProbe.HundredthInchToMm(page.HardMarginX);
            fit.HardMarginYMm = PrinterProbe.HundredthInchToMm(page.HardMarginY);

            double areaW = 0, areaH = 0;
            bool hasArea = false;
            try
            {
                RectangleF area = page.PrintableArea;
                if (area.Width > 0 && area.Height > 0)
                {
                    areaW = PrinterProbe.HundredthInchToMm(area.Width);
                    areaH = PrinterProbe.HundredthInchToMm(area.Height);
                    // 驱动返回的可打印矩形不应大于纸张；超出说明该值是按别的纸型或未刷新，不采信。
                    hasArea = areaW <= fit.PaperWidthMm + AreaToleranceMm && areaH <= fit.PaperHeightMm + AreaToleranceMm;
                }
            }
            catch (Exception ex)
            {
                fit.Unconfirmed.Add("读取可打印矩形失败：" + ex.Message);
            }

            if (hasArea)
            {
                fit.PrintableWidthMm = areaW;
                fit.PrintableHeightMm = areaH;
            }
            else
            {
                // 不猜边距：只用驱动报告的硬边距把纸张缩到可打印范围，并明确说明来源。
                fit.PrintableWidthMm = fit.PaperWidthMm - 2 * fit.HardMarginXMm;
                fit.PrintableHeightMm = fit.PaperHeightMm - 2 * fit.HardMarginYMm;
                if (!(fit.PrintableWidthMm > 0.5 && fit.PrintableHeightMm > 0.5))
                {
                    fit.Blocking = string.Format(
                        "驱动未上报可打印范围，按纸张 {0:F1}×{1:F1} mm 与硬边距 {2:F1}/{3:F1} mm 也算不出可打印区。请在打印机属性里确认标签纸型与边距，或取消「使用驱动默认纸型」按模板尺寸打印。",
                        fit.PaperWidthMm, fit.PaperHeightMm, fit.HardMarginXMm, fit.HardMarginYMm);
                    return fit;
                }
                fit.Warnings.Add(string.Format(
                    "驱动未上报可打印矩形，按纸张 {0:F1}×{1:F1} mm 与硬边距 {2:F1}/{3:F1} mm 计算，实际可打印范围需在实机核对。",
                    fit.PaperWidthMm, fit.PaperHeightMm, fit.HardMarginXMm, fit.HardMarginYMm));
            }

            if (!(fit.PageWidthMm > 0 && fit.PageHeightMm > 0))
            {
                fit.Blocking = "模板输出尺寸无效，无法计算适配比例。";
                return fit;
            }

            double sx = fit.PrintableWidthMm / fit.PageWidthMm;
            double sy = fit.PrintableHeightMm / fit.PageHeightMm;
            double scale = Math.Min(1.0, Math.Min(sx, sy));
            if (!(scale > 0) || double.IsInfinity(scale) || double.IsNaN(scale))
            {
                fit.Blocking = string.Format("可打印区 {0:F1}×{1:F1} mm 无法容纳整版 {2:F1}×{3:F1} mm。",
                    fit.PrintableWidthMm, fit.PrintableHeightMm, fit.PageWidthMm, fit.PageHeightMm);
                return fit;
            }
            fit.Scale = scale;
            fit.Note = fit.BuildNote();
            if (fit.DpiX <= 0 || fit.DpiY <= 0)
                fit.Unconfirmed.Add("驱动未上报分辨率，缩小后的条码渲染未确认。");
            return fit;
        }

        /// <summary>打印与驱动预览用的重载：先用测量图形取实际 DPI，再按页面设置计算。</summary>
        public static PrintFit ForSettings(LabelSpec spec, PrinterSettings printer, PageSettings page)
        {
            double dpiX = 0, dpiY = 0;
            if (printer != null && page != null)
            {
                try
                {
                    using (Graphics g = printer.CreateMeasurementGraphics(page))
                    {
                        dpiX = g.DpiX;
                        dpiY = g.DpiY;
                    }
                }
                catch (Exception) { }
            }
            return ForPage(spec, page, dpiX, dpiY);
        }

        /// <summary>
        /// 纯计算入口：给定纸张、可打印矩形、硬边距和 DPI 得出比例。
        /// 供离线核对与条码判定使用，不访问驱动。
        /// </summary>
        public static PrintFit From(LabelSpec spec, double paperWidthMm, double paperHeightMm,
            double printableWidthMm, double printableHeightMm,
            double hardMarginXMm, double hardMarginYMm, int dpiX, int dpiY)
        {
            var fit = new PrintFit
            {
                DriverPaper = true,
                PageWidthMm = spec.PrintWidthMm,
                PageHeightMm = spec.PrintHeightMm,
                PageAlign = spec.PageAlign,
                RotationDegrees = spec.PrintRotationDegrees,
                LabelsAcross = Math.Max(1, spec.LabelsAcross),
                PaperWidthMm = paperWidthMm,
                PaperHeightMm = paperHeightMm,
                PrintableWidthMm = printableWidthMm,
                PrintableHeightMm = printableHeightMm,
                HardMarginXMm = hardMarginXMm,
                HardMarginYMm = hardMarginYMm,
                DpiX = dpiX,
                DpiY = dpiY
            };
            if (paperWidthMm <= 0 || paperHeightMm <= 0)
            {
                fit.Blocking = "纸张尺寸无效，无法计算适配比例。";
                return fit;
            }
            if (!(printableWidthMm > 0 && printableHeightMm > 0) ||
                printableWidthMm > paperWidthMm + AreaToleranceMm || printableHeightMm > paperHeightMm + AreaToleranceMm)
            {
                fit.Blocking = string.Format("可打印区 {0:F1}×{1:F1} mm 与纸张 {2:F1}×{3:F1} mm 不一致，无法确认可打印范围。",
                    printableWidthMm, printableHeightMm, paperWidthMm, paperHeightMm);
                return fit;
            }
            if (!(fit.PageWidthMm > 0 && fit.PageHeightMm > 0))
            {
                fit.Blocking = "模板输出尺寸无效，无法计算适配比例。";
                return fit;
            }
            double sx = printableWidthMm / fit.PageWidthMm;
            double sy = printableHeightMm / fit.PageHeightMm;
            fit.Scale = Math.Min(1.0, Math.Min(sx, sy));
            fit.Note = fit.BuildNote();
            return fit;
        }

        /// <summary>诊断行：模板输出尺寸、驱动纸型、可打印尺寸、DPI、缩放比例与摆放。</summary>
        public string BuildNote()
        {
            if (!DriverPaper) return string.Format("模板输出 {0:F1}×{1:F1}mm · 按模板尺寸请求纸型", PageWidthMm, PageHeightMm);
            var sb = new StringBuilder();
            sb.AppendFormat(CultureInfo.InvariantCulture, "模板输出 {0:F1}×{1:F1}mm", PageWidthMm, PageHeightMm);
            if (PaperWidthMm > 0)
                sb.AppendFormat(CultureInfo.InvariantCulture, " · 驱动纸型 {0:F1}×{1:F1}mm{2}",
                    PaperWidthMm, PaperHeightMm, string.IsNullOrEmpty(PaperName) ? "" : "「" + PaperName + "」");
            if (PrintableWidthMm > 0 && PrintableHeightMm > 0)
                sb.AppendFormat(CultureInfo.InvariantCulture, " · 可打印 {0:F1}×{1:F1}mm", PrintableWidthMm, PrintableHeightMm);
            if (DpiX > 0)
                sb.AppendFormat(CultureInfo.InvariantCulture, " · {0}×{1}dpi", DpiX, DpiY);
            sb.AppendFormat(CultureInfo.InvariantCulture, " · 等比 {0}", ScaleText);
            if (Shrunk)
                sb.AppendFormat(CultureInfo.InvariantCulture, " → {0:F1}×{1:F1}mm", ScaledWidthMm, ScaledHeightMm);
            else
                sb.Append("（原尺寸）");
            sb.AppendFormat(" · 摆放 {0}", AlignName(PageAlign));
            return sb.ToString();
        }

        public static string AlignName(int align)
        {
            if (align == 1) return "水平居中";
            if (align == 2) return "居中";
            return "左上";
        }

        // ---------------------------------------------------------------- 条码核对

        /// <summary>
        /// 缩小后各条码在最窄条、二维码模块和静区上是否仍满足渲染器约束。
        /// 一维条码整版宽不足模块数、二维码不足 2 点/模块时无法按点渲染；静区不足仅提示。
        /// </summary>
        public FitBarcodeReport CheckBarcodes(LabelSpec spec, IList<LabelData> labels)
        {
            var report = new FitBarcodeReport();
            if (!DriverPaper || Blocked) return report;
            if (spec.GenericLayout == null)
            {
                if (spec.AfterSalesQr != null)
                    report.Unconfirmed.Add("售后二维码按提交内容编码，缩小后的模块宽度需在实机核对。");
                return report;
            }
            if (DpiX <= 0 || DpiY <= 0)
            {
                report.Unconfirmed.Add("驱动未上报分辨率，缩小后的条码渲染未确认。");
                return report;
            }

            List<List<LabelData>> pages;
            if (labels != null && labels.Count > 0)
                pages = PrintService.BuildPages(spec, labels);
            else
                pages = new List<List<LabelData>> { SampleCells(spec) };

            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (List<LabelData> page in pages)
            {
                foreach (LabelData data in page)
                {
                    if (data == null || data.IsPadding) continue;
                    foreach (GenericLabelObject obj in spec.GenericLayout.Objects)
                    {
                        if (obj == null || !TemplateBusinessRules.IsVisible(obj, spec.GenericLayout, data)) continue;
                        // Migrated factory bars retain the legacy integer-dot/right-margin
                        // fallback. Their actual renderer checks geometry; an ordinary generic
                        // width/modules estimate would incorrectly reject valid legacy output.
                        if (spec.GenericLayout.LegacyFactoryCompatibility && obj.FactoryRole == GenericFactoryRole.Barcode) continue;
                        string value;
                        try { value = obj.Resolve(data, spec.GenericLayout); }
                        catch (Exception) { continue; }
                        if (string.IsNullOrWhiteSpace(value)) continue;
                        string key = obj.Id + "|" + value;
                        if (!seen.Add(key)) continue;

                        bool rotated = obj.RotationDegrees == 90 || obj.RotationDegrees == 270;
                        double widthMm = rotated ? obj.HeightMm : obj.WidthMm;
                        double heightMm = rotated ? obj.WidthMm : obj.HeightMm;
                        if (ExtendedBarcodeSupport.IsExtended(obj.Type)) {
                            try { ExtendedBarcodeSupport.CheckSize(obj, value, EffectiveDpiX, EffectiveDpiY, spec.PrintRotationDegrees); }
                            catch (Exception ex) { report.Blocking.Add("缩小到 " + ScaleText + " 后" + ex.Message); }
                        }
                        else if (obj.IsLinearBarcode) CheckLinear(report, spec, obj, value, widthMm, rotated);
                        else if (obj.Type == GenericObjectType.QrCode) CheckQr(report, spec, obj, value, widthMm, heightMm);
                    }
                }
            }
            return report;
        }

        private static List<LabelData> SampleCells(LabelSpec spec)
        {
            var data = new LabelData { Fields = new Dictionary<string, string>(StringComparer.Ordinal) };
            if (TemplateBusinessRules.HasRules(spec.GenericLayout)) {
                foreach (string key in spec.GenericLayout.FieldNames()) data.Fields[key] = spec.GenericLayout.SampleFor(key);
                return new List<LabelData> { data };
            }
            foreach (GenericLabelObject obj in spec.GenericLayout.Objects)
            {
                if (obj == null || obj.IsGraphic) continue;
                if (string.IsNullOrWhiteSpace(obj.Field)) continue;
                if (data.Fields.ContainsKey(obj.Field)) continue;
                data.Fields[obj.Field] = obj.Sample ?? "";
            }
            return new List<LabelData> { data };
        }

        private void CheckLinear(FitBarcodeReport report, LabelSpec spec, GenericLabelObject obj, string value,
            double widthMm, bool rotated)
        {
            int modules;
            try
            {
                modules = obj.Type == GenericObjectType.Ean13
                    ? Ean13.Encode(value).Length
                    : Code128.Encode(value).Modules.Length;
            }
            catch (Exception ex)
            {
                report.Unconfirmed.Add(string.Format("对象 {0} 的码值无法编码，缩小后渲染未确认：{1}", obj.Id, ex.Message));
                return;
            }
            if (modules <= 0 || widthMm <= 0) return;

            double widthPx = widthMm / 25.4 * (rotated ? EffectiveDpiY : EffectiveDpiX);
            double modulePx = widthPx / modules;
            string kind = obj.Type == GenericObjectType.Ean13 ? "EAN-13" : "Code 128";
            if (modulePx < 1.0)
            {
                report.Blocking.Add(string.Format(
                    "对象 {0}（{1}）缩小到 {2} 后每模块只有 {3:F2} 点（< 1 点），无法按点渲染。请降低缩小幅度（换更大的默认纸型）、加大该对象宽度或提高驱动分辨率。",
                    obj.Id, kind, ScaleText, modulePx));
                return;
            }
            if (modulePx < 2.0)
                report.Warnings.Add(string.Format("对象 {0}（{1}）缩小后每模块 {2:F2} 点，偏窄，扫码成功率会下降。",
                    obj.Id, kind, modulePx));

            if (rotated) return;   // 旋转对象的静区随整版等比缩放，几何约束由渲染器在绘制时核对。
            double moduleMm = widthMm / modules;
            double leftAvailMm = spec.OffsetXMm + obj.LeftMm;
            double rightAvailMm = spec.LabelWidthMm - (spec.OffsetXMm + obj.LeftMm + widthMm);
            bool ean = obj.Type == GenericObjectType.Ean13;
            int leftNeed = ean ? 11 : 10;
            int rightNeed = ean ? 7 : 10;
            double leftModules = leftAvailMm / moduleMm;
            double rightModules = rightAvailMm / moduleMm;
            if (leftModules + 0.01 < leftNeed || rightModules + 0.01 < rightNeed)
                report.Warnings.Add(string.Format(
                    "对象 {0}（{1}）缩小到 {2} 后静区不足：左 {3:F1} 模块 / 右 {4:F1} 模块，需要左 {5} / 右 {6}。请把条码左移或加宽标签。",
                    obj.Id, kind, ScaleText, Math.Max(0, leftModules), Math.Max(0, rightModules), leftNeed, rightNeed));
        }

        private void CheckQr(FitBarcodeReport report, LabelSpec spec, GenericLabelObject obj, string value,
            double widthMm, double heightMm)
        {
            int side;
            try { side = QrCode.Encode(value).GetLength(0); }
            catch (Exception ex)
            {
                report.Unconfirmed.Add(string.Format("对象 {0} 的码值无法编码为二维码，缩小后渲染未确认：{1}", obj.Id, ex.Message));
                return;
            }
            if (side <= 0 || widthMm <= 0 || heightMm <= 0) return;
            double sizePx = Math.Min(widthMm / 25.4 * EffectiveDpiX, heightMm / 25.4 * EffectiveDpiY);
            double modulePx = sizePx / side;
            // 渲染器要求黑码至少 2 点/模块，否则直接中止；缩小后同样口径。
            if (modulePx < 2.0)
            {
                report.Blocking.Add(string.Format(
                    "对象 {0}（二维码）缩小到 {1} 后每模块只有 {2:F2} 点（< 2 点），无法按点渲染。请降低缩小幅度（换更大的默认纸型）、加大二维码或提高驱动分辨率。",
                    obj.Id, ScaleText, modulePx));
                return;
            }
            if (modulePx < 2.5)
                report.Warnings.Add(string.Format("对象 {0}（二维码）缩小后每模块 {1:F2} 点，偏紧，建议加大二维码。", obj.Id, modulePx));

            // 黑码原点模式：四模块静区落在对象框之外。静区不足与原稿坐标模式一样只提示。
            if (obj.QrMode != GenericQrMode.InkAtOrigin) return;
            double moduleMm = Math.Min(widthMm, heightMm) / side;
            double left = spec.OffsetXMm + obj.LeftMm;
            double top = spec.OffsetYMm + obj.TopMm;
            double right = spec.LabelWidthMm - (spec.OffsetXMm + obj.LeftMm + widthMm);
            double bottom = spec.LabelHeightMm - (spec.OffsetYMm + obj.TopMm + heightMm);
            double worst = Math.Min(Math.Min(left, right), Math.Min(top, bottom)) / moduleMm;
            if (worst + 0.01 < 4.0)
                report.Warnings.Add(string.Format(
                    "对象 {0}（二维码）缩小到 {1} 后静区只有 {2:F1} 模块（< 4 模块）。请把二维码往标签内移或加宽标签。",
                    obj.Id, ScaleText, Math.Max(0, worst)));
        }
    }
}
