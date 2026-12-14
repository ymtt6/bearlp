using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;

namespace bearlp
{
    /// <summary>
    /// 打印自检卡：同一段文字用四种渲染方式并排打出来，再加一把"细节尺"。
    /// 现场觉得"颜色很浅"时打一张，就能分清是**图稿太细**（左边几列明显发虚）
    /// 还是**机器浓度/压力不够**（四列都浅、细线整条缺失）。
    /// </summary>
    public static class TestCard
    {
        private static readonly string[] Titles = { "抗锯齿", "单色", "单色+1点", "单色+2点" };

        public static void Draw(Graphics g, LabelSpec spec, double dpiX, double dpiY)
        {
            g.PageUnit = GraphicsUnit.Pixel;
            g.PageScale = 1f;
            g.SmoothingMode = SmoothingMode.None;
            g.InterpolationMode = InterpolationMode.NearestNeighbor;
            g.PixelOffsetMode = PixelOffsetMode.None;

            double pageW = spec.LabelsAcross * spec.LabelWidthMm + (spec.LabelsAcross - 1) * spec.ColumnGapMm;
            double pageH = spec.LabelHeightMm;

            float X(double mm) { return (float)Math.Round(mm / 25.4 * dpiX); }
            float Y(double mm) { return (float)Math.Round(mm / 25.4 * dpiY); }
            float W(double mm) { return (float)Math.Round(mm / 25.4 * dpiX); }
            float H(double mm) { return (float)Math.Round(mm / 25.4 * dpiY); }

            using (SolidBrush black = new SolidBrush(Color.Black))
            using (Font fTitle = new Font("Microsoft YaHei", 5.5f, FontStyle.Regular, GraphicsUnit.Point))
            using (Font fMid = new Font("Microsoft YaHei", 6.5f, FontStyle.Regular, GraphicsUnit.Point))
            using (Font fSmall = new Font("Arial", 5.5f, FontStyle.Regular, GraphicsUnit.Point))
            {
                StringFormat sf = new StringFormat(StringFormat.GenericTypographic);
                sf.FormatFlags |= StringFormatFlags.NoWrap | StringFormatFlags.NoClip;

                // 右侧细节尺 21mm，其余给 4 列样本
                double rulerW = Math.Min(21.0, pageW * 0.24);
                double samplesW = pageW - rulerW - 1.6;
                double colW = samplesW / 4.0;
                double bigSize = FitSize(g, "3120909618", "Arial", FontStyle.Bold, 8.5f, colW - 2.4, sf);

                for (int i = 0; i < 4; i++)
                {
                    double x0 = i * colW + 0.8;
                    int mode = (i == 0) ? 0 : 1;
                    int thick = (i == 1) ? 0 : (i == 2 ? 1 : 2);

                    g.TextRenderingHint = mode == 0
                        ? TextRenderingHint.AntiAliasGridFit
                        : TextRenderingHint.SingleBitPerPixelGridFit;

                    Text(g, Titles[i], fTitle, black, X(x0), Y(3.0), sf, thick);
                    using (Font fBig = new Font("Arial", (float)bigSize, FontStyle.Bold, GraphicsUnit.Point))
                        Text(g, "3120909618", fBig, black, X(x0), Y(6.6), sf, thick);
                    Text(g, "生产日期", fMid, black, X(x0), Y(10.4), sf, thick);
                    Text(g, "MO603236-1", fSmall, black, X(x0), Y(13.8), sf, thick);
                    Text(g, "2026-10-30", fSmall, black, X(x0), Y(16.4), sf, thick);

                    // 列间分隔虚线（1 点宽，本身也是清晰度样本）
                    if (i > 0)
                    {
                        float xd = X(i * colW + 0.2);
                        for (float yy = Y(1.0); yy < Y(20.0); yy += H(0.9))
                            g.FillRectangle(black, xd, yy, 1, H(0.45));
                    }
                }

                // ---------- 右侧细节尺（全部 1 位，不抗锯齿） ----------
                g.TextRenderingHint = TextRenderingHint.SingleBitPerPixelGridFit;
                double rx = pageW - rulerW + 1.0;
                Text(g, "细节尺", fTitle, black, X(rx), Y(3.0), sf, 1);

                // 1 点竖线（三档间距）—— 打印头状态/浓度最直接的镜子
                for (int row = 0; row < 3; row++)
                {
                    float ly = Y(4.0 + row * 2.2);
                    int step = 1 + row;                       // 1/2/3 mm 间距
                    for (int k = 0; k * step < rulerW - 2; k++)
                        g.FillRectangle(black, X(rx + k * step), ly, 1, H(1.6));
                }
                // 2 点竖线
                for (int k = 0; k * 2 < rulerW - 2; k++)
                    g.FillRectangle(black, X(rx + k * 2.0), Y(10.8), 2, H(1.6));

                // 50% 棋盘（看网点会不会糊死）
                float cw = Math.Max(2f, W(0.8));
                for (int a = 0; a < 10; a++)
                    for (int b = 0; b < 4; b++)
                        if (((a + b) & 1) == 0)
                            g.FillRectangle(black, X(rx) + a * cw, Y(13.4) + b * cw, cw, cw);

                // 实心块
                g.FillRectangle(black, X(rx), Y(17.6), W(8.0), H(2.6));
                Text(g, "实心黑", fSmall, black, X(rx + 9.0), Y(19.9), sf, 0);
            }
        }

        /// <summary>在 maxMm 内放得下的最大字号（pt），逐 0.5 递减找。</summary>
        private static double FitSize(Graphics g, string text, string family, FontStyle style,
                                      double startPt, double maxMm, StringFormat sf)
        {
            double size = startPt;
            while (size > 5.0)
            {
                using (Font f = new Font(family, (float)size, style, GraphicsUnit.Point))
                {
                    float wPx = g.MeasureString(text, f, PointF.Empty, sf).Width;
                    if (wPx / g.DpiX * 25.4 <= maxMm) return size;
                }
                size -= 0.5;
            }
            return 5.0;
        }

        /// <summary>按基线画（与 LabelRenderer.DrawAtBaseline 同一套算法，便于对照）。</summary>
        private static void Text(Graphics g, string s, Font f, Brush brush, float x, float baseline, StringFormat sf, int thicken)
        {
            FontFamily fam = f.FontFamily;
            float ascentPt = f.Size * fam.GetCellAscent(f.Style) / (float)fam.GetEmHeight(f.Style);
            float ascentPx = (float)(ascentPt / 72.0 * g.DpiY);
            float y = baseline - ascentPx;
            g.DrawString(s, f, brush, x, y, sf);
            if (thicken >= 1) g.DrawString(s, f, brush, x + 1f, y, sf);
            if (thicken >= 2)
            {
                g.DrawString(s, f, brush, x, y + 1f, sf);
                g.DrawString(s, f, brush, x + 1f, y + 1f, sf);
            }
        }

        /// <summary>渲染成位图（命令行 --testcard 用）。</summary>
        public static Bitmap Render(LabelSpec spec, int dpi)
        {
            double pageW = spec.LabelsAcross * spec.LabelWidthMm + (spec.LabelsAcross - 1) * spec.ColumnGapMm;
            int w = Math.Max(1, (int)Math.Round(pageW / 25.4 * dpi));
            int h = Math.Max(1, (int)Math.Round(spec.LabelHeightMm / 25.4 * dpi));
            Bitmap bmp = new Bitmap(w, h);
            bmp.SetResolution(dpi, dpi);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.White);
                Draw(g, spec, dpi, dpi);
            }
            return bmp;
        }
    }
}
