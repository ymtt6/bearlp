using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;

namespace bearlp
{
    /// <summary>
    /// 版式渲染核心：屏幕预览与真机打印走同一段代码，
    /// 区别只在传入的 Graphics 与 dpi（预览用假定 dpi，打印用打印机实际 dpi）。
    /// 支持一版多拼（如 50×22 两个并排 → 100×22 卷料）。
    /// 条码按整点阵绘制（不做缩放），保证条宽精确、扫码等级稳定。
    /// </summary>
    public static partial class LabelRenderer
    {
        public sealed class Info
        {
            public int Index;                // 第几拼（从 0 起）
            public string Code = "";
            public int Modules;              // 不含静区的模块数
            public int BarDots;              // 最窄条宽（点）
            public double BarMm;             // 最窄条宽（mm）
            public double BarcodeWidthMm;    // 条码墨水宽度（mm）
            public double BarHeightMm;
            public bool Overflow;            // 条码超出版面
            internal RectangleF QuietBounds, InkBounds;
            internal RectangleF[] TextBounds;
            public RectangleF[] ObjectBounds;
            /// <summary>逐对象静区外框，与 ObjectBounds 同索引、同设备像素坐标；非条码与未绘制对象为空。</summary>
            public RectangleF[] ObjectQuietBounds;
            internal double InkLeftMm, InkTopMm;
            public string Note = "";
        }

        public sealed class PageInfo
        {
            public List<Info> Cells = new List<Info>();
            public double PageWidthMm;
            public double PageHeightMm;
            public bool Overflow;
            public string Text = "";
            /// <summary>打印时记录的实际纸张/分辨率诊断（预览为空）</summary>
            public string PrintDiag = "";
        }

        /// <summary>渲染一整版（含 LabelsAcross 个标签）。cells 不足时重复最后一个。</summary>
        public static PageInfo DrawPage(Graphics g, LabelSpec spec, IList<LabelData> cells, double dpiX, double dpiY, bool allowOverflow = false)
        {
            PageInfo page = new PageInfo();
            int across = Math.Max(1, spec.LabelsAcross);
            page.PageWidthMm = across * spec.LabelWidthMm + (across - 1) * spec.ColumnGapMm;
            page.PageHeightMm = spec.LabelHeightMm;

            g.SmoothingMode = SmoothingMode.None;
            g.InterpolationMode = InterpolationMode.NearestNeighbor;
            g.PixelOffsetMode = PixelOffsetMode.None;
            g.TextRenderingHint = spec.TextRenderMode == 1
                ? TextRenderingHint.SingleBitPerPixelGridFit
                : TextRenderingHint.AntiAliasGridFit;

            double pxX = dpiX / 25.4;
            double pxY = dpiY / 25.4;

            using (SolidBrush black = new SolidBrush(Color.Black))
            using (Pen framePen = spec.ShowFrame ? new Pen(Color.Silver, 1f) : null)
            {
                if (framePen != null) framePen.DashStyle = DashStyle.Dot;

                for (int i = 0; i < across; i++)
                {
                    LabelData data = null;
                    if (cells != null && cells.Count > 0)
                        data = i < cells.Count ? cells[i] : cells[cells.Count - 1];
                    if (data == null) data = new LabelData();

                    double originMm = i * (spec.LabelWidthMm + spec.ColumnGapMm);
                    double shiftMm = i * spec.ColumnContentOffsetMm;
                    Info info;
                    if (spec.GenericLayout != null)
                        info = DrawGenericCell(g, spec, data, originMm, shiftMm, pxX, pxY, dpiY, black, framePen, allowOverflow);
                    else if (spec.AfterSalesQr != null)
                        info = DrawAfterSalesCell(g, spec, data, originMm, shiftMm, pxX, pxY, black, framePen);
                    else
                        info = DrawCell(g, spec, data, black, framePen, originMm, shiftMm, pxX, pxY, dpiX, dpiY);
                    info.Index = i;
                    page.Cells.Add(info);
                    if (info.Overflow) page.Overflow = true;
                }
            }

            page.Text = BuildPageText(spec, page);
            return page;
        }

        private static Info DrawCell(Graphics g, LabelSpec spec, LabelData data, SolidBrush black, Pen framePen,
                                     double originXMm, double columnShiftMm, double pxX, double pxY, double dpiX, double dpiY)
        {
            Info info = new Info();
            info.Code = (data.Code ?? string.Empty).Trim();

            float X(double mm) { return (float)Math.Round((mm + originXMm + columnShiftMm + spec.OffsetXMm) * pxX); }
            float Y(double mm) { return (float)Math.Round((mm + spec.OffsetYMm) * pxY); }

            double cellLeftPx0 = (originXMm + spec.OffsetXMm) * pxX;
            double cellRightPx0 = cellLeftPx0 + spec.LabelWidthMm * pxX;

            // ---------- 1. 条码 ----------
            Code128.Result code = null;
            string codeError = null;
            if (info.Code.Length > 0)
            {
                try { code = Code128.Encode(info.Code); }
                catch (Exception ex) { codeError = ex.Message; }
            }

            int bcLeftPx = 0, bcWidthPx = 0;
            if (code != null)
            {
                int modules = code.Modules.Length;
                int quiet = Math.Max(0, spec.QuietZoneModules);

                float areaLeftMm = (float)spec.BarcodeLeftMm;
                double maxShift = Math.Max(0, (spec.LabelsAcross - 1) * spec.ColumnContentOffsetMm);
                float areaRightMm = (float)(spec.LabelWidthMm - Math.Max(spec.BarcodeRightMarginMm, maxShift));
                int areaPx = (int)Math.Round((areaRightMm - areaLeftMm) * pxX);

                // 自动条宽：在可用宽度里取最大的整数点宽（条宽必须是整数点，否则会被驱动缩放成非整数）
                int dots = spec.BarWidthDots > 0
                    ? spec.BarWidthDots
                    : Math.Max(1, areaPx / Math.Max(1, modules));

                // 码值偏长时整数取整会掉到 1 点（0.085mm，几乎扫不出）。
                // 这时允许吃掉右侧边距，只要能换到 2 点以上就用 2 点，宁可静区紧一点也不打废码。
                if (spec.BarWidthDots <= 0 && dots <= 1)
                {
                    int edgePx = (int)Math.Round((spec.LabelWidthMm - spec.BarcodeLeftMm - maxShift - 0.6) * pxX);
                    int dotsEdge = edgePx / Math.Max(1, modules);
                    if (dotsEdge >= 2) dots = dotsEdge;
                }

                int widthPx = dots * modules;
                int x = (int)X(spec.BarcodeLeftMm);
                if (spec.BarcodeAlign == 1 && widthPx < areaPx) x += (areaPx - widthPx) / 2;

                int y = (int)Y(spec.BarcodeTopMm);
                int h = (int)Math.Round(spec.BarcodeHeightMm * pxY);

                bcLeftPx = x; bcWidthPx = widthPx;

                int cursor = x;
                int i = 0;
                while (i < code.Modules.Length)
                {
                    if (code.Modules[i] == '1')
                    {
                        int run = 0;
                        while (i + run < code.Modules.Length && code.Modules[i + run] == '1') run++;
                        g.FillRectangle(black, cursor, y, run * dots, h);
                        cursor += run * dots;
                        i += run;
                    }
                    else
                    {
                        cursor += dots;
                        i++;
                    }
                }

                info.Modules = modules;
                info.BarDots = dots;
                info.BarMm = dots / pxX;
                info.BarcodeWidthMm = widthPx / pxX;
                info.BarHeightMm = h / pxY;

                double cellLeftPx = (originXMm + spec.OffsetXMm) * pxX;
                double cellRightPx = cellLeftPx + spec.LabelWidthMm * pxX;
                info.Overflow = x < cellLeftPx - 1 || x + widthPx > cellRightPx + 1;

                double leftQuietModules = (x - cellLeftPx) / Math.Max(1, dots);
                if (quiet > 0 && leftQuietModules < quiet)
                    info.Note = string.Format("左侧静区不足（{0:F0} < {1} 模块）", leftQuietModules, quiet);
                if (info.BarMm < 0.15)
                    info.Note = (info.Note.Length > 0 ? info.Note + "；" : "") +
                        string.Format("条宽仅 {0:F3}mm，过窄易掉读，建议提高分辨率或换更宽的纸", info.BarMm);
            }

            // ---------- 2. 文字 ----------
            StringFormat sf = new StringFormat(StringFormat.GenericTypographic);
            sf.FormatFlags |= StringFormatFlags.NoWrap | StringFormatFlags.NoClip;
            sf.Trimming = StringTrimming.None;

            Font fHri = CreateFactoryFont(spec.FontFamilyName, spec.HriFontSize, spec.HriBold ? FontStyle.Bold : FontStyle.Regular);
            Font fPn = CreateFactoryFont(spec.FontFamilyName, spec.PnFontSize, spec.PnBold ? FontStyle.Bold : FontStyle.Regular);
            Font fMo = CreateFactoryFont(spec.FontFamilyName, spec.MoFontSize, spec.MoBold ? FontStyle.Bold : FontStyle.Regular);
            Font fDate = null;
            try
            {
                string hri = code != null ? info.Code : (codeError != null ? "条码无效: " + codeError : string.Empty);

                // HRI 宽度自适应：字号按需缩小到条码宽度以内（码值变长也不会压出纸边）
                if (spec.HriFitBarcode && bcWidthPx > 0 && hri.Length > 0)
                {
                    float w = ScaledTextWidth(g, hri, fHri, sf, spec.HriLetterSpacingPt,
                        spec.HriWidthScale, spec.TextThickenDots);
                    if (w > bcWidthPx && w > 0)
                    {
                        double shrunk = spec.HriFontSize * (bcWidthPx * 0.985 / w);
                        if (shrunk < 2.0) shrunk = 2.0;
                        Font smaller = CreateFactoryFont(spec.FontFamilyName, shrunk, spec.HriBold ? FontStyle.Bold : FontStyle.Regular);
                        fHri.Dispose();
                        fHri = smaller;
                    }
                }

                if (hri.Length > 0)
                {
                    float xPx = (spec.HriCentered && bcWidthPx > 0)
                        ? bcLeftPx + bcWidthPx / 2f
                        : X(spec.BarcodeLeftMm);
                    DrawAtBaseline(g, hri, fHri, black, xPx, Y(spec.HriBaselineMm), spec.HriCentered,
                        dpiY, sf, spec.TextThickenDots, spec.HriWidthScale, spec.HriHeightScale, spec.HriLetterSpacingPt);
                }

                if (!string.IsNullOrEmpty(data.PartNo))
                    DrawAtBaseline(g, data.PartNo, fPn, black, X(spec.PnLeftMm), Y(spec.PnBaselineMm), false,
                        dpiY, sf, spec.TextThickenDots, spec.PnWidthScale, spec.PnHeightScale, spec.PnLetterSpacingPt);

                float moRightPx = X(spec.MoLeftMm);
                if (!string.IsNullOrEmpty(data.MoNo))
                {
                    DrawAtBaseline(g, data.MoNo, fMo, black, X(spec.MoLeftMm), Y(spec.MoBaselineMm), false,
                        dpiY, sf, spec.TextThickenDots, spec.MoWidthScale, spec.MoHeightScale, spec.MoLetterSpacingPt);
                    moRightPx += ScaledTextWidth(g, data.MoNo, fMo, sf, spec.MoLetterSpacingPt,
                        spec.MoWidthScale, spec.TextThickenDots);
                }

                // ---------- 2b. 生产日期（与 MO 同行） ----------
                string dateText = BuildDateText(spec, data.ProductionDate);
                if (spec.ShowDate && dateText.Length > 0)
                {
                    fDate = CreateFactoryFont(spec.DateFontFamilyName, spec.DateFontSize, spec.DateBold ? FontStyle.Bold : FontStyle.Regular);
                    int dateThicken = spec.DateThickenDots >= 0 ? spec.DateThickenDots : spec.TextThickenDots;
                    float drawWidth = ScaledTextWidth(g, dateText, fDate, sf, spec.DateLetterSpacingPt,
                        spec.DateWidthScale, dateThicken);

                    float xPx;
                    if (spec.DateAlign == 2 && bcWidthPx > 0) xPx = bcLeftPx + bcWidthPx - drawWidth;
                    else if (spec.DateAlign == 1) xPx = X(spec.DateLeftMm);
                    else xPx = moRightPx + (float)(spec.DateGapMm * pxX);

                    // 日期字重、缩放和字间距可单独设定，避免影响 HRI / 料号 / MO。
                    DrawAtBaseline(g, dateText, fDate, black, xPx, Y(spec.DateBaselineMm), false,
                        dpiY, sf, dateThicken, spec.DateWidthScale, spec.DateHeightScale, spec.DateLetterSpacingPt);

                    if (xPx + drawWidth > cellRightPx0 + 1)
                        info.Note = (info.Note.Length > 0 ? info.Note + "；" : "") +
                            string.Format("生产日期右端超出标签 {0:F1}mm，请减小字号/间距或调小日期宽比", (xPx + drawWidth - cellRightPx0) / pxX);
                }
            }
            finally
            {
                fHri.Dispose(); fPn.Dispose(); fMo.Dispose();
                if (fDate != null) fDate.Dispose();
                sf.Dispose();
            }

            // ---------- 3. 标定边框（可选） ----------
            if (framePen != null)
            {
                float left = (float)Math.Round((originXMm + spec.OffsetXMm) * pxX);
                float top = (float)Math.Round(spec.OffsetYMm * pxY);
                g.DrawRectangle(framePen, left, top,
                    (float)Math.Round(spec.LabelWidthMm * pxX) - 1, (float)Math.Round(spec.LabelHeightMm * pxY) - 1);
            }

            return info;
        }

        /// <summary>拼出“生产日期: 2026-10-14”这样的整串文本；没有日期则返回空串。</summary>
        public static string BuildDateText(LabelSpec spec, string productionDate)
        {
            string d = FormatDate(spec, productionDate);
            if (d.Length == 0) return string.Empty;
            string label = (spec.DateLabelText ?? string.Empty).Trim();
            return label.Length == 0 ? d : label + " " + d;
        }

        public static string FormatDate(LabelSpec spec, string productionDate)
        {
            if (string.IsNullOrWhiteSpace(productionDate)) return string.Empty;
            string iso = LabelData.NormalizeDate(productionDate);
            DateTime dt;
            if (DateTime.TryParseExact(iso, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture,
                                       System.Globalization.DateTimeStyles.None, out dt))
            {
                string fmt = string.IsNullOrWhiteSpace(spec.DateFormat) ? "yyyy-MM-dd" : spec.DateFormat;
                try { return dt.ToString(fmt, System.Globalization.CultureInfo.InvariantCulture); }
                catch { return iso; }
            }
            return iso;
        }

        private static string BuildPageText(LabelSpec spec, PageInfo page)
        {
            if (page.Cells.Count == 0) return "";
            Info c = page.Cells[0];
            if (spec.GenericLayout != null)
            {
                string text = string.Format("{0} · 每格 {1} 个可打印对象 · 版面 {2:F1}×{3:F1} mm",
                    spec.GenericLayout.Name ?? "通用模板", Array.FindAll(spec.GenericLayout.Objects, obj => obj.Printable).Length,
                    page.PageWidthMm, page.PageHeightMm);
                List<string> genericNotes = new List<string>();
                foreach (Info cell in page.Cells)
                    if (!string.IsNullOrEmpty(cell.Note) && !genericNotes.Contains(cell.Note)) genericNotes.Add(cell.Note);
                if (genericNotes.Count > 0) text += "  ⚠ " + string.Join("；", genericNotes.ToArray());
                return text;
            }
            if (spec.AfterSalesQr != null)
                return string.Format("二维码 {0}×{0} 模块 · 平均 {1:0.##} 点/模块 · 实际黑码 {2:F2} mm · 黑码左 {3:F2} / 上 {4:F2} mm",
                    c.Modules, c.InkBounds.Width / c.Modules, c.BarcodeWidthMm, c.InkLeftMm, c.InkTopMm);
            if (string.IsNullOrEmpty(c.Code) || c.Modules == 0)
                return "条码无效或为空";

            string s = string.Format("{0} 模块 · 条宽 {1} 点 ({2:F3}mm) · 条码宽 {3:F1}mm × 高 {4:F1}mm",
                c.Modules, c.BarDots, c.BarMm, c.BarcodeWidthMm, c.BarHeightMm);
            if (spec.LabelsAcross > 1)
                s += string.Format(" · {0} 拼 / 版面 {1:F1}×{2:F1}mm", spec.LabelsAcross, page.PageWidthMm, page.PageHeightMm);

            List<string> notes = new List<string>();
            foreach (Info cell in page.Cells)
            {
                if (cell.Overflow) notes.Add("第 " + (cell.Index + 1) + " 拼条码超出版面");
                if (!string.IsNullOrEmpty(cell.Note) && !notes.Contains(cell.Note)) notes.Add(cell.Note);
            }
            if (notes.Count > 0) s += "  ⚠ " + string.Join("；", notes.ToArray());
            return s;
        }

        // 厂内码现场版的字体回落行为影响已有纸样，固定布局继续沿用原实现。
        private static Font CreateFactoryFont(string family, double sizePt, FontStyle style)
        {
            string name = string.IsNullOrWhiteSpace(family) ? "Arial" : family.Trim();
            try
            {
                Font f = new Font(name, (float)sizePt, style, GraphicsUnit.Point);
                if (string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase)) return f;
                f.Dispose();
            }
            catch { }

            // 缺字体时按“中文可用 → 通用无衬线”逐级回落
            string[] fallbacks = { "Microsoft YaHei", "SimHei", "SimSun", "Arial" };
            foreach (string fb in fallbacks)
            {
                if (string.Equals(fb, name, StringComparison.OrdinalIgnoreCase)) continue;
                try
                {
                    Font f2 = new Font(fb, (float)sizePt, style, GraphicsUnit.Point);
                    if (string.Equals(f2.Name, fb, StringComparison.OrdinalIgnoreCase)) return f2;
                    f2.Dispose();
                }
                catch { }
            }
            return new Font("Arial", (float)sizePt, style, GraphicsUnit.Point);
        }

        private static Font CreateFont(string family, double sizePt, FontStyle style)
        {
            string name = string.IsNullOrWhiteSpace(family) ? "Arial" : family.Trim();
            // Font.Name 会返回本地化名称，如 “Microsoft YaHei” 对应“微软雅黑”。
            // 按字族直接查找，只有真正缺失时才回落。
            foreach (string candidate in new[] { name, "Microsoft YaHei", "SimHei", "SimSun", "Arial" })
            {
                try
                {
                    using (var installed = new FontFamily(candidate))
                        return new Font(installed, (float)sizePt, style, GraphicsUnit.Point);
                }
                catch (ArgumentException) { }
            }
            return new Font("Arial", (float)sizePt, style, GraphicsUnit.Point);
        }

        private static float ScaledTextWidth(Graphics g, string text, Font font, StringFormat format,
                                             double spacingPt, double scaleX, int thickenDots)
        {
            SizeF size = MeasureSpacedText(g, text, font, format, spacingPt);
            int n = Math.Max(0, Math.Min(3, thickenDots));
            float extra = n >= 3 ? 2f : (n > 0 ? 1f : 0f);
            return (float)(size.Width * scaleX + extra);
        }

        /// <summary>按文字基线绘制，可独立调整横向/纵向缩放及字间距。</summary>
        private static void DrawAtBaseline(Graphics g, string text, Font font, Brush brush,
                                           float xPx, float baselinePx, bool centered, double dpiY, StringFormat sf,
                                           int thickenDots, double scaleX = 1.0, double scaleY = 1.0,
                                           double spacingPt = 0.0)
        {
            float width = ScaledTextWidth(g, text, font, sf, spacingPt, scaleX, thickenDots);
            float left = centered ? xPx - width / 2f : xPx;

            using (FontFamily fam = font.FontFamily)
            {
                float ascentPt = font.Size * fam.GetCellAscent(font.Style) / (float)fam.GetEmHeight(font.Style);
                float ascentPx = (float)(ascentPt / 72.0 * dpiY * scaleY);
                float top = baselinePx - ascentPx;

                var state = g.Save();
                try
                {
                    g.TranslateTransform(left, top);
                    g.ScaleTransform((float)scaleX, (float)scaleY);
                    g.TranslateTransform(-left, -top);
                    DrawSpacedText(g, text, font, brush, left, top, sf, spacingPt, thickenDots,
                        (float)(1.0 / scaleX), (float)(1.0 / scaleY));
                }
                finally { g.Restore(state); }
            }
        }

        /// <summary>渲染一整版位图（预览 / 导出 PNG / 自检用）。</summary>
        public static Bitmap RenderPageBitmap(LabelSpec spec, IList<LabelData> cells, int dpi, out PageInfo info, bool allowOverflow = false)
        {
            return RenderPageBitmap(spec, cells, (double)dpi, (double)dpi, out info, allowOverflow);
        }

        /// <summary>
        /// 按有效 DPI 渲染整版位图。等比缩小时传入 dpi × 比例，条码与文字就在目标点宽上重新
        /// 生成，不需要对已生成的位图做比例重采样。
        /// </summary>
        public static Bitmap RenderPageBitmap(LabelSpec spec, IList<LabelData> cells, double dpiX, double dpiY,
                                              out PageInfo info, bool allowOverflow = false)
        {
            string error = spec.Validate();
            if (error != null) throw new ArgumentException(error);
            if (!(dpiX > 0.5 && dpiY > 0.5)) throw new ArgumentOutOfRangeException("dpiX", "渲染分辨率必须大于 0。");
            int across = Math.Max(1, spec.LabelsAcross);
            double wMm = across * spec.LabelWidthMm + (across - 1) * spec.ColumnGapMm;
            int w = Math.Max(1, (int)Math.Round(wMm / 25.4 * dpiX));
            int h = Math.Max(1, (int)Math.Round(spec.LabelHeightMm / 25.4 * dpiY));

            Bitmap bmp = new Bitmap(w, h);
            try
            {
                bmp.SetResolution((float)dpiX, (float)dpiY);
                using (Graphics g = Graphics.FromImage(bmp))
                {
                    g.Clear(Color.White);
                    info = DrawPage(g, spec, cells, dpiX, dpiY, allowOverflow);
                }
                return bmp;
            }
            catch { bmp.Dispose(); throw; }
        }

        /// <summary>单张渲染（兼容旧调用）。</summary>
        public static Bitmap RenderBitmap(LabelSpec spec, LabelData data, int dpi, out Info info)
        {
            PageInfo page;
            Bitmap bmp = RenderPageBitmap(spec, new LabelData[] { data }, dpi, out page);
            info = page.Cells.Count > 0 ? page.Cells[0] : new Info();
            return bmp;
        }
    }
}
