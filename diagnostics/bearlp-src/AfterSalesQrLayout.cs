using System;
using System.Drawing;
using System.Globalization;
using System.Xml.Serialization;

namespace bearlp
{
    public enum AfterSalesTextSource { Caption, CustomerSku, CustomerCode }

    public class AfterSalesTextLine
    {
        [XmlAttribute] public string ReferenceId { get; set; }
        [XmlAttribute] public AfterSalesTextSource Source { get; set; }
        [XmlAttribute] public double LeftMm { get; set; }
        [XmlAttribute] public double TopMm { get; set; }
        [XmlAttribute] public double FontSizePt { get; set; }
        [XmlAttribute] public double LetterSpacingPt { get; set; }
        [XmlAttribute] public bool Bold { get; set; }
        [XmlText] public string Text { get; set; }

        internal AfterSalesTextLine Clone() { return (AfterSalesTextLine)MemberwiseClone(); }
    }

    public class QrPlacement
    {
        public double LeftMm { get; set; }
        public double TopMm { get; set; }
        /// <summary>新 SAMPLEF 模板指定黑码目标宽度；旧模板指定包含四个模块静区的外框。</summary>
        public double SizeMm { get; set; }
        public bool SizeIsInk { get; set; }
        public bool UseDesignOrigin { get; set; }
    }

    public class AfterSalesQrLayout : QrPlacement
    {
        [XmlElement("Line")] public AfterSalesTextLine[] Lines { get; set; }
        public AfterSalesReference Reference { get; set; }

        internal AfterSalesQrLayout Clone()
        {
            var copy = (AfterSalesQrLayout)MemberwiseClone();
            if (Lines != null) copy.Lines = Array.ConvertAll(Lines, line => line?.Clone());
            return copy;
        }

        internal string Validate(LabelSpec spec)
        {
            if (!(LeftMm >= 0 && TopMm >= 0 && SizeMm > 0 &&
                  LeftMm + SizeMm <= spec.LabelWidthMm && TopMm + SizeMm <= spec.LabelHeightMm))
                return "二维码的设置范围超出标签，请检查左距、上距和边长。";
            if (Lines == null || Lines.Length == 0) return "售后模板缺少文字行。";
            foreach (var line in Lines)
            {
                if (line == null || !(line.LeftMm >= 0 && line.LeftMm < spec.LabelWidthMm &&
                    line.TopMm >= 0 && line.FontSizePt > 0 &&
                    line.TopMm + line.FontSizePt * 25.4 / 72 <= spec.LabelHeightMm &&
                    line.LetterSpacingPt >= 0 && line.LetterSpacingPt * 25.4 / 72 <= spec.LabelWidthMm))
                    return "售后模板的文字坐标或字号超出纸张范围。";
            }
            return null;
        }
    }

    public static partial class LabelRenderer
    {
        private static Info DrawAfterSalesCell(Graphics g, LabelSpec spec, LabelData data, double originMm,
            double shiftMm, double pxX, double pxY, Brush ink, Pen framePen)
        {
            if (data.IsPadding) return new Info();
            data.ValidateAfterSales();
            var layout = spec.AfterSalesQr;
            var info = DrawQrSymbol(g, spec, layout, data.QrContent, originMm, shiftMm, pxX, pxY, ink);
            double cellLeft = originMm + spec.OffsetXMm;
            double contentLeft = cellLeft + shiftMm;
            using (var format = new StringFormat(StringFormat.GenericTypographic))
            {
                format.FormatFlags |= StringFormatFlags.NoWrap | StringFormatFlags.MeasureTrailingSpaces;
                info.TextBounds = new RectangleF[layout.Lines.Length];
                int lineIndex = 0;
                foreach (var line in layout.Lines)
                {
                    string text = line.Text ?? "";
                    if (line.Source == AfterSalesTextSource.CustomerSku) text += data.CustomerSku;
                    if (line.Source == AfterSalesTextSource.CustomerCode) text += data.CustomerCode;
                    var style = line.Bold ? FontStyle.Bold : FontStyle.Regular;
                    using (var font = CreateFont(spec.FontFamilyName, line.FontSizePt, style))
                    {
                        float left = (float)Math.Round((contentLeft + line.LeftMm) * pxX);
                        float top = (float)Math.Round((spec.OffsetYMm + line.TopMm) * pxY);
                        var bounds = DrawSpacedText(g, text, font, ink, left, top, format, line.LetterSpacingPt);
                        if (bounds.Left < originMm * pxX - 1 || bounds.Top < 0 ||
                            bounds.Right > (originMm + spec.LabelWidthMm) * pxX + 1 ||
                            bounds.Bottom > spec.LabelHeightMm * pxY + 1)
                            throw new InvalidOperationException("文字超出纸张：" + line.Text);
                        info.TextBounds[lineIndex++] = bounds;
                        if (info.QuietBounds.IntersectsWith(bounds))
                            throw new InvalidOperationException("文字进入二维码静区：" + line.Text);
                    }
                }
            }
            if (framePen != null)
                g.DrawRectangle(framePen, (float)(cellLeft * pxX), (float)(spec.OffsetYMm * pxY),
                    (float)Math.Round(spec.LabelWidthMm * pxX) - 1, (float)Math.Round(spec.LabelHeightMm * pxY) - 1);
            return info;
        }
        
        private static Info DrawQrSymbol(Graphics g, LabelSpec spec, QrPlacement layout, string payload,
            double originMm, double shiftMm, double pxX, double pxY, Brush ink)
        {
            var info = new Info();
            var matrix = QrCode.Encode(payload);
            int side = matrix.GetLength(0);
            const int quiet = 4;
            int total = side + 2 * quiet;
            // 黑码外接框对齐到最近的打印点，内部网格的每一条边独立取整。
            // 这样没有抗锯齿灰边，也不会因先取整模块宽而累积多个像素的尺寸误差。
            int inkWidth = (int)Math.Round(layout.SizeMm * pxX);
            int inkHeight = (int)Math.Round(layout.SizeMm * pxY);
            if (!layout.SizeIsInk)
            {
                double moduleMm = Math.Min(Math.Floor(layout.SizeMm * pxX / total) / pxX,
                                           Math.Floor(layout.SizeMm * pxY / total) / pxY);
                inkWidth = side * (int)Math.Round(moduleMm * pxX);
                inkHeight = side * (int)Math.Round(moduleMm * pxY);
            }
            if (Math.Min(inkWidth, inkHeight) < 2 * side)
                throw new InvalidOperationException("二维码在此尺寸和分辨率下不足 2 点/模块，请缩短内容、提高 DPI 或放大二维码。");
            double cellLeft = originMm + spec.OffsetXMm;
            double contentLeft = cellLeft + shiftMm;
            int marginX = (int)Math.Ceiling((double)quiet * inkWidth / side);
            int marginY = (int)Math.Ceiling((double)quiet * inkHeight / side);
            int cellStart = (int)Math.Round(originMm * pxX);
            int cellEnd = (int)Math.Round((originMm + spec.LabelWidthMm) * pxX);
            int cellBottom = (int)Math.Round(spec.LabelHeightMm * pxY);
            int x = (int)Math.Round((contentLeft + layout.LeftMm) * pxX);
            int y = (int)Math.Round((spec.OffsetYMm + layout.TopMm) * pxY);
            if (!layout.SizeIsInk)
            {
                x = (int)Math.Round((contentLeft + layout.LeftMm + layout.SizeMm / 2) * pxX - (inkWidth + marginX * 2) / 2.0) + marginX;
                y = (int)Math.Round((spec.OffsetYMm + layout.TopMm + layout.SizeMm / 2) * pxY - (inkHeight + marginY * 2) / 2.0) + marginY;
            }
            else if (!layout.UseDesignOrigin)
            {
                if (inkWidth + 2 * marginX > cellEnd - cellStart || inkHeight + 2 * marginY > cellBottom)
                    throw new InvalidOperationException("目标黑码连同四模块静区放不下，请减小二维码边长。");
                x = Math.Max(cellStart + marginX, Math.Min(x, cellEnd - marginX - inkWidth));
                y = Math.Max(marginY, Math.Min(y, cellBottom - marginY - inkHeight));
            }
            if (x < cellStart || y < 0 || x + inkWidth > cellEnd || y + inkHeight > cellBottom)
                throw new InvalidOperationException("二维码黑码超出标签，请调整位置或边长。");
            info.InkBounds = new RectangleF(x, y, inkWidth, inkHeight);
            info.QuietBounds = RectangleF.Inflate(info.InkBounds, marginX, marginY);
            if (info.QuietBounds.Left < cellStart || info.QuietBounds.Top < 0 ||
                info.QuietBounds.Right > cellEnd || info.QuietBounds.Bottom > cellBottom)
            {
                if (!layout.UseDesignOrigin || !layout.SizeIsInk) throw new InvalidOperationException("位置微调使二维码静区超出标签。");
                info.Note = "按原稿坐标绘制，纸边留白不足四模块；取消「按原稿坐标」可留足静区。";
            }
            info.InkLeftMm = (info.InkBounds.Left / pxX) - originMm;
            info.InkTopMm = info.InkBounds.Top / pxY;
            var edgesX = ModuleEdges(x, inkWidth, side);
            var edgesY = ModuleEdges(y, inkHeight, side);
            for (int row = 0; row < side; row++)
                for (int col = 0; col < side; col++)
                    if (matrix[row, col])
                        g.FillRectangle(ink, edgesX[col], edgesY[row], edgesX[col + 1] - edgesX[col], edgesY[row + 1] - edgesY[row]);

            info.Code = payload;
            info.Modules = side;
            info.BarDots = inkWidth / side;
            info.BarcodeWidthMm = inkWidth / pxX;
            info.BarMm = info.BarcodeWidthMm / side;
            info.BarHeightMm = inkHeight / pxY;
            return info;
        }

        private static SizeF MeasureSpacedText(Graphics g, string text, Font font, StringFormat format, double spacingPt)
        {
            var size = g.MeasureString(text, font, PointF.Empty, format);
            int[] starts = spacingPt > 0 ? StringInfo.ParseCombiningCharacters(text) : null;
            if (starts != null && starts.Length > 1)
            {
                float spacing = (float)(spacingPt * g.DpiX / 72.0);
                float width = 0;
                for (int i = 0; i < starts.Length; i++)
                    width += g.MeasureString(TextElement(text, starts, i), font, PointF.Empty, format).Width + spacing;
                size.Width = width - spacing;
            }
            return size;
        }

        private static RectangleF DrawSpacedText(Graphics g, string text, Font font, Brush ink,
            float left, float top, StringFormat format, double spacingPt, int thickenDots = 0,
            float thickenStepX = 1f, float thickenStepY = 1f)
        {
            var size = MeasureSpacedText(g, text, font, format, spacingPt);
            int[] starts = spacingPt > 0 ? StringInfo.ParseCombiningCharacters(text) : null;
            float[] advances = null;
            if (starts != null && starts.Length > 1)
            {
                advances = new float[starts.Length];
                float spacing = (float)(spacingPt * g.DpiX / 72.0);
                for (int i = 0; i < starts.Length; i++)
                    advances[i] = g.MeasureString(TextElement(text, starts, i), font, PointF.Empty, format).Width + spacing;
            }
            int n = Math.Max(0, Math.Min(3, thickenDots));
            float extraX = n >= 3 ? 2f * thickenStepX : (n > 0 ? thickenStepX : 0f);
            float extraY = n >= 3 ? 2f * thickenStepY : (n == 2 ? thickenStepY : 0f);
            var bounds = new RectangleF(left, top, size.Width + extraX, size.Height + extraY);
            DrawSpacedTextOnce(g, text, font, ink, left, top, format, starts, advances);
            if (n == 1) DrawSpacedTextOnce(g, text, font, ink, left + thickenStepX, top, format, starts, advances);
            if (n == 2)
            {
                DrawSpacedTextOnce(g, text, font, ink, left + thickenStepX, top, format, starts, advances);
                DrawSpacedTextOnce(g, text, font, ink, left, top + thickenStepY, format, starts, advances);
                DrawSpacedTextOnce(g, text, font, ink, left + thickenStepX, top + thickenStepY, format, starts, advances);
            }
            if (n >= 3)
            {
                for (int dy = 0; dy < 3; dy++)
                    for (int dx = 0; dx < 3; dx++)
                        if (dx != 0 || dy != 0)
                            DrawSpacedTextOnce(g, text, font, ink, left + dx * thickenStepX,
                                top + dy * thickenStepY, format, starts, advances);
            }
            return bounds;
        }

        private static void DrawSpacedTextOnce(Graphics g, string text, Font font, Brush ink,
            float left, float top, StringFormat format, int[] starts, float[] advances)
        {
            if (advances == null)
            {
                g.DrawString(text, font, ink, left, top, format);
                return;
            }
            for (int i = 0; i < advances.Length; i++)
            {
                g.DrawString(TextElement(text, starts, i), font, ink, left, top, format);
                left += advances[i];
            }
        }

        private static int[] ModuleEdges(int origin, int extent, int side)
        {
            var edges = new int[side + 1];
            for (int i = 0; i <= side; i++) edges[i] = origin + (int)Math.Round((double)i * extent / side);
            return edges;
        }

        private static string TextElement(string text, int[] starts, int index)
        {
            int end = index + 1 < starts.Length ? starts[index + 1] : text.Length;
            return text.Substring(starts[index], end - starts[index]);
        }
    }
}
