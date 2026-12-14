using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;

namespace bearlp
{
    public static partial class LabelRenderer
    {
        private sealed class FactoryBarcodeGeometry
        {
            internal string Value, Modules;
            internal int Dots;
            internal Rectangle Bounds;
        }

        // Only explicitly migrated objects use these factory primitives. They remain individual
        // Code128/Text objects in the ordinary object list and obey that list's painting order.
        private sealed class FactoryObjectContext
        {
            private readonly LabelSpec spec;
            private readonly LabelData data;
            private readonly double origin, shift, pxX, pxY, dpiY;
            internal readonly List<string> Notes = new List<string>();

            internal FactoryObjectContext(LabelSpec spec, LabelData data, double origin, double shift,
                double pxX, double pxY, double dpiY)
            {
                this.spec = spec; this.data = data; this.origin = origin; this.shift = shift;
                this.pxX = pxX; this.pxY = pxY; this.dpiY = dpiY;
            }

            private float X(double mm) { return (float)Math.Round((mm + origin + shift + spec.OffsetXMm) * pxX); }
            private float Y(double mm) { return (float)Math.Round((mm + spec.OffsetYMm) * pxY); }

            internal FactoryBarcodeGeometry Barcode(GenericLabelObject obj)
            {
                string value = obj.Resolve(data, spec.GenericLayout).Trim();
                var encoded = Code128.Encode(value);
                float areaLeft = (float)obj.LeftMm;
                float areaRight = (float)(obj.LeftMm + obj.WidthMm);
                int area = (int)Math.Round((areaRight - areaLeft) * pxX);
                int dots = obj.FactoryBarWidthDots > 0 ? obj.FactoryBarWidthDots : Math.Max(1, area / Math.Max(1, encoded.Modules.Length));
                if (obj.FactoryBarWidthDots <= 0 && obj.FactoryLongCodeFallback && dots <= 1)
                {
                    double maxShift = Math.Max(0, (spec.LabelsAcross - 1) * spec.ColumnContentOffsetMm);
                    int edge = (int)Math.Round((spec.LabelWidthMm - obj.LeftMm - maxShift - 0.6) * pxX);
                    int edgeDots = edge / Math.Max(1, encoded.Modules.Length);
                    if (edgeDots >= 2) dots = edgeDots;
                }
                int width = checked(dots * encoded.Modules.Length);
                int x = (int)X(obj.LeftMm);
                if (obj.TextAlign == GenericTextAlign.Center && width < area) x += (area - width) / 2;
                else if (obj.TextAlign == GenericTextAlign.Right && width < area) x += area - width;
                int height = (int)Math.Round(obj.HeightMm * pxY);
                if (height < 1) throw new InvalidOperationException("厂内条码高度不足一个打印点：" + obj.Id);
                return new FactoryBarcodeGeometry { Value = value, Modules = encoded.Modules, Dots = dots,
                    Bounds = new Rectangle(x, (int)Y(obj.TopMm), width, height) };
            }

            private GenericLabelObject FindAnchor(string id, GenericFactoryRole preferred)
            {
                var objects = spec.GenericLayout.Objects;
                return objects.FirstOrDefault(obj => obj.Id == id && obj.FactoryRole == preferred) ??
                    objects.FirstOrDefault(obj => obj.FactoryRole == preferred);
            }

            private FactoryBarcodeGeometry AnchorBarcode(GenericLabelObject bar)
            {
                string entered;
                bool missing = string.IsNullOrWhiteSpace(bar.Field) ? string.IsNullOrWhiteSpace(bar.Text) :
                    data.Fields == null || !data.Fields.TryGetValue(bar.Field, out entered) || string.IsNullOrWhiteSpace(entered);
                if (!TemplateBusinessRules.IsVisible(bar, spec.GenericLayout, data) && (missing || TemplateBusinessRules.HasRules(spec.GenericLayout)))
                {
                    // An unprinted, unfilled barcode can still serve as a design-box anchor.
                    // Do not encode a sample or create ink/quiet metadata for the hidden layer.
                    return new FactoryBarcodeGeometry { Bounds = new Rectangle((int)X(bar.LeftMm), (int)Y(bar.TopMm),
                        (int)Math.Round(bar.WidthMm * pxX), (int)Math.Round(bar.HeightMm * pxY)) };
                }
                return Barcode(bar);
            }

            internal RectangleF Draw(Graphics g, GenericLabelObject obj, string value, Brush ink,
                Info info, out RectangleF quiet)
            {
                quiet = RectangleF.Empty;
                if (obj.FactoryRole == GenericFactoryRole.Barcode)
                {
                    FactoryBarcodeGeometry barcode = Barcode(obj);
                    int cursor = barcode.Bounds.Left;
                    for (int i = 0; i < barcode.Modules.Length;)
                    {
                        if (barcode.Modules[i] != '1') { cursor += barcode.Dots; i++; continue; }
                        int run = 0;
                        while (i + run < barcode.Modules.Length && barcode.Modules[i + run] == '1') run++;
                        g.FillRectangle(ink, cursor, barcode.Bounds.Top, run * barcode.Dots, barcode.Bounds.Height);
                        cursor += run * barcode.Dots; i += run;
                    }
                    info.Code = barcode.Value;
                    info.Modules = barcode.Modules.Length;
                    info.BarDots = barcode.Dots;
                    info.BarMm = barcode.Dots / pxX;
                    info.BarcodeWidthMm = barcode.Bounds.Width / pxX;
                    info.BarHeightMm = barcode.Bounds.Height / pxY;
                    double cellLeft = (origin + spec.OffsetXMm) * pxX;
                    double cellRight = cellLeft + spec.LabelWidthMm * pxX;
                    info.Overflow |= barcode.Bounds.Left < cellLeft - 1 || barcode.Bounds.Right > cellRight + 1;
                    int margin = checked(obj.FactoryQuietZoneModules * barcode.Dots);
                    quiet = RectangleF.FromLTRB(barcode.Bounds.Left - margin, barcode.Bounds.Top, barcode.Bounds.Right + margin, barcode.Bounds.Bottom);
                    double leftModules = (barcode.Bounds.Left - cellLeft) / Math.Max(1, barcode.Dots);
                    if (obj.FactoryQuietZoneModules > 0 && leftModules < obj.FactoryQuietZoneModules)
                        Notes.Add(string.Format("左侧静区不足（{0:F0} < {1} 模块）", leftModules, obj.FactoryQuietZoneModules));
                    if (info.BarMm < 0.15)
                        Notes.Add(string.Format("条宽仅 {0:F3}mm，过窄易掉读，建议提高分辨率或换更宽的纸", info.BarMm));
                    return barcode.Bounds;
                }

                if (obj.FactoryRole == GenericFactoryRole.Hri) value = value.Trim();
                if (obj.FactoryRole == GenericFactoryRole.ProductionDate &&
                    !(spec.GenericLayout.Fields ?? new TemplateFieldDefinition[0]).Any(field => field.Key == obj.Field && field.DataType == FieldDataType.Date))
                {
                    string raw;
                    if (string.IsNullOrWhiteSpace(obj.Field)) raw = obj.Text ?? "";
                    else if (data.Fields == null || !data.Fields.TryGetValue(obj.Field, out raw)) raw = "";
                    value = BuildDateText(new LabelSpec {
                        DateLabelText = string.IsNullOrWhiteSpace(obj.Field) ? "" : obj.Text,
                        DateFormat = obj.FactoryDateFormat
                    }, raw);
                }
                if (string.IsNullOrEmpty(value)) return RectangleF.Empty;

                using (var format = new StringFormat(StringFormat.GenericTypographic))
                {
                    format.FormatFlags |= StringFormatFlags.NoWrap | StringFormatFlags.NoClip;
                    format.Trimming = StringTrimming.None;
                    Font font = CreateFactoryFont(obj.FontFamily, obj.FontSizePt, obj.Bold ? FontStyle.Bold : FontStyle.Regular);
                    try
                    {
                        var bar = obj.FactoryRole == GenericFactoryRole.Hri ||
                            (obj.FactoryRole == GenericFactoryRole.ProductionDate && obj.FactoryDateAlign == GenericFactoryDateAlign.BarcodeRight)
                            ? FindAnchor(obj.FactoryAnchorId, GenericFactoryRole.Barcode) : null;
                        FactoryBarcodeGeometry anchorBar = bar == null ? null : AnchorBarcode(bar);
                        if (obj.FactoryRole == GenericFactoryRole.Hri && !string.IsNullOrEmpty(obj.FitTo) && anchorBar != null)
                        {
                            float measured = ScaledTextWidth(g, value, font, format, obj.LetterSpacingPt, obj.TextScaleX, obj.TextThickenDots);
                            if (measured > anchorBar.Bounds.Width && measured > 0)
                            {
                                double size = Math.Max(2, obj.FontSizePt * (anchorBar.Bounds.Width * 0.985 / measured));
                                Font smaller = CreateFactoryFont(obj.FontFamily, size, obj.Bold ? FontStyle.Bold : FontStyle.Regular);
                                font.Dispose(); font = smaller;
                            }
                        }
                        float width = ScaledTextWidth(g, value, font, format, obj.LetterSpacingPt, obj.TextScaleX, obj.TextThickenDots);
                        float x = X(obj.LeftMm);
                        bool centered = false;
                        if (obj.FactoryRole == GenericFactoryRole.Hri)
                        {
                            centered = obj.TextAlign == GenericTextAlign.Center;
                            if (anchorBar != null && obj.TextAlign != GenericTextAlign.Left)
                            {
                                float offset = (float)((obj.LeftMm - obj.FactoryOriginLeftMm) * pxX);
                                x = obj.TextAlign == GenericTextAlign.Center ? anchorBar.Bounds.Left + anchorBar.Bounds.Width / 2f + offset : anchorBar.Bounds.Right - width + offset;
                            }
                        }
                        else if (obj.FactoryRole == GenericFactoryRole.ProductionDate)
                        {
                            float offset = (float)((obj.LeftMm - obj.FactoryOriginLeftMm) * pxX);
                            if (obj.FactoryDateAlign == GenericFactoryDateAlign.BarcodeRight && anchorBar != null)
                                x = anchorBar.Bounds.Right - width + offset;
                            else if (obj.FactoryDateAlign != GenericFactoryDateAlign.Fixed)
                            {
                                var order = FindAnchor(obj.FactoryAnchorId, GenericFactoryRole.WorkOrder);
                                float right = order == null ? X(obj.FactoryOriginLeftMm) : X(order.LeftMm);
                                string orderValue = order == null ? "" : order.Resolve(data, spec.GenericLayout);
                                if (!string.IsNullOrEmpty(orderValue))
                                    using (var orderFont = CreateFactoryFont(order.FontFamily, order.FontSizePt, order.Bold ? FontStyle.Bold : FontStyle.Regular))
                                        right += ScaledTextWidth(g, orderValue, orderFont, format, order.LetterSpacingPt, order.TextScaleX, order.TextThickenDots);
                                x = right + (float)(obj.FactoryDateGapMm * pxX) + offset;
                            }
                            double rightEdge = (origin + spec.OffsetXMm + spec.LabelWidthMm) * pxX;
                            if (x + width > rightEdge + 1)
                                Notes.Add(string.Format("生产日期右端超出标签 {0:F1}mm，请减小字号/间距或调小日期宽比", (x + width - rightEdge) / pxX));
                        }
                        else if (obj.WidthMm > 0 && obj.TextAlign != GenericTextAlign.Left)
                            x += obj.TextAlign == GenericTextAlign.Right ? (float)(obj.WidthMm * pxX) - width : ((float)(obj.WidthMm * pxX) - width) / 2;

                        float ascent;
                        // DrawAtBaseline owns the cached FontFamily wrapper for this font.
                        // Disposing it here first would invalidate the later legacy primitive.
                        var family = font.FontFamily;
                        ascent = (float)(font.Size * family.GetCellAscent(font.Style) / (float)family.GetEmHeight(font.Style) / 72.0 * dpiY * obj.TextScaleY);
                        float baseline = obj.Baseline ? Y(obj.TopMm) : Y(obj.TopMm) + ascent;
                        DrawAtBaseline(g, value, font, ink, x, baseline, centered, dpiY, format,
                            obj.TextThickenDots, obj.TextScaleX, obj.TextScaleY, obj.LetterSpacingPt);
                        float height = (float)(MeasureSpacedText(g, value, font, format, obj.LetterSpacingPt).Height * obj.TextScaleY +
                            (obj.TextThickenDots >= 3 ? 2 : obj.TextThickenDots == 2 ? 1 : 0));
                        return new RectangleF(centered ? x - width / 2 : x, baseline - ascent, width, height);
                    }
                    finally { font.Dispose(); }
                }
            }
        }
    }
}
