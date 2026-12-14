using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Xml;

namespace bearlp
{
    /// <summary>
    /// 把标签设计器导出的 &lt;template&gt;&lt;panels&gt;&lt;panel&gt; XML 转成通用布局。
    /// panel 的 width/height 是毫米；printElement 的 left/top/width/height 是点（1/72 英寸），
    /// fontSize 本身已经是 pt。
    /// </summary>
    internal static class PanelTemplateImporter
    {
        private const double PtToMm = 25.4 / 72.0;

        public static LabelSpec Load(string path, string name)
        {
            var document = new XmlDocument { XmlResolver = null };
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
            using (var reader = XmlReader.Create(stream, new XmlReaderSettings {
                DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 16L * 1024 * 1024 }))
            {
                document.Load(reader);
            }
            return Convert(document, name);
        }

        internal static LabelSpec Convert(XmlDocument document, string name)
        {
            if (document == null) throw new ArgumentNullException("document");
            XmlElement root = document.DocumentElement;
            if (root == null || root.Name != "template" || root.NamespaceURI.Length != 0)
                throw new InvalidDataException("不是标签设计器导出的 template XML。");

            XmlElement panels = root["panels"];
            XmlNodeList panelNodes = panels == null ? null : panels.SelectNodes("panel");
            if (panelNodes == null || panelNodes.Count == 0)
                throw new InvalidDataException("template XML 缺少 panels/panel。");
            if (panelNodes.Count > 1)
                throw new InvalidDataException("暂不支持包含多个 panel 的 template XML；请先拆成单个 panel。");
            XmlElement panel = (XmlElement)panelNodes[0];

            double widthMm = OptionalNumber(panel, "width", 0);
            double heightMm = OptionalNumber(panel, "height", 0);
            if (widthMm <= 0 || heightMm <= 0)
            {
                string paperType = Attribute(panel, "paperType");
                string[] parts = paperType.Split(new[] { '*', 'x', 'X', '×' }, StringSplitOptions.RemoveEmptyEntries);
                double parsedWidth, parsedHeight;
                if (parts.Length == 2 &&
                    double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out parsedWidth) &&
                    double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out parsedHeight))
                {
                    widthMm = parsedWidth;
                    heightMm = parsedHeight;
                }
            }
            if (widthMm <= 0 || heightMm <= 0)
                throw new InvalidDataException("template XML 的 panel 缺少有效的宽高或 paperType。");

            var objects = new List<GenericLabelObject>();
            var ids = new HashSet<string>(StringComparer.Ordinal);
            var unsupported = new List<string>();
            XmlNodeList elements = panel.SelectNodes("printElements/printElement");
            if (elements != null)
            {
                int index = 0;
                foreach (XmlElement element in elements)
                {
                    index++;
                    XmlElement options = element["options"];
                    XmlElement typeNode = element["printElementType"];
                    if (options == null || typeNode == null)
                    {
                        unsupported.Add("第 " + index + " 个对象缺少 options 或 printElementType。");
                        continue;
                    }
                    string kind = Attribute(typeNode, "type").ToLowerInvariant();
                    if (kind == "text")
                    {
                        string textType = Attribute(options, "textType").ToLowerInvariant();
                        if (textType == "barcode" || textType == "qrcode") kind = textType;
                    }
                    bool verticalLine = kind == "vline" || kind == "verticalline";
                    bool rectangle = kind == "rect" || kind == "rectangle";
                    if (kind != "text" && kind != "barcode" && kind != "qrcode" && !verticalLine && !rectangle)
                    {
                        unsupported.Add("第 " + index + " 个对象「" + Attribute(options, "title") + "」类型「" + kind + "」");
                        continue;
                    }

                    string title = Attribute(options, "title");
                    string fallbackTitle = verticalLine ? "竖线 " : rectangle ? "矩形 " :
                        kind == "text" ? "文本 " : kind == "qrcode" ? "二维码 " : "条码 ";
                    string id = UniqueId(ids, string.IsNullOrWhiteSpace(title) ? fallbackTitle + index : title);
                    string field = Attribute(options, "field");
                    string sample = options.GetAttribute("testData");
                    double left = RequiredNumber(options, "left");
                    double top = RequiredNumber(options, "top");
                    double width = OptionalNumber(options, "width", 0);
                    double height = OptionalNumber(options, "height", 0);
                    int rotation = ParseRotation(Attribute(options, "transform"));
                    bool printable = Attribute(options, "printable") != "false";

                    if (kind == "text")
                    {
                        GenericTextVerticalAlign vertical = ParseVerticalAlign(Attribute(options, "textContentVerticalAlign"));
                        var obj = new GenericLabelObject {
                            Id = id,
                            Type = GenericObjectType.Text,
                            Field = field,
                            Sample = sample,
                            LeftMm = Round4(left * PtToMm),
                            TopMm = Round4(top * PtToMm),
                            WidthMm = Round4(Math.Max(0, width) * PtToMm),
                            HeightMm = rotation != 0 || vertical != GenericTextVerticalAlign.Top
                                ? Round4(Math.Max(0, height) * PtToMm) : 0,
                            FontSizePt = Round4(OptionalNumber(options, "fontSize", 9)),
                            FontFamily = Attribute(options, "fontFamily"),
                            Bold = IsBold(Attribute(options, "fontWeight")),
                            TextAlign = ParseAlign(Attribute(options, "textAlign")),
                            TextVerticalAlign = vertical,
                            RotationDegrees = rotation,
                            LetterSpacingPt = Round4(OptionalNumber(options, "letterSpacing", 0)),
                            Printable = printable
                        };
                        if (string.IsNullOrWhiteSpace(obj.Field) && !string.IsNullOrWhiteSpace(sample)) obj.Text = sample;
                        if (string.IsNullOrWhiteSpace(obj.Field) && string.IsNullOrEmpty(obj.Text)) continue;
                        objects.Add(obj);
                    }
                    else if (verticalLine || rectangle)
                    {
                        double stroke = OptionalNumber(options, "borderWidth", verticalLine && width > 0 ? width : 1);
                        if (height <= 0) height = RequiredNumber(options, "bottom") - top;
                        if (verticalLine) width = stroke;
                        else if (width <= 0) width = RequiredNumber(options, "right") - left;
                        objects.Add(new GenericLabelObject {
                            Id = id,
                            Type = verticalLine ? GenericObjectType.VerticalLine : GenericObjectType.Rectangle,
                            LeftMm = Round4(left * PtToMm),
                            TopMm = Round4(top * PtToMm),
                            WidthMm = Round4(width * PtToMm),
                            HeightMm = Round4(height * PtToMm),
                            StrokeWidthMm = rectangle ? stroke * PtToMm : GenericLabelObject.DefaultStrokeWidthMm,
                            Dashed = verticalLine && Attribute(options, "borderStyle").Equals("dashed", StringComparison.OrdinalIgnoreCase),
                            RotationDegrees = rotation,
                            Printable = printable
                        });
                    }
                    else
                    {
                        string barcodeType = kind == "qrcode" ? "qrcode" : Attribute(options, "barcodeType").ToLowerInvariant();
                        GenericObjectType type;
                        if (barcodeType.IndexOf("qr", StringComparison.Ordinal) >= 0) type = GenericObjectType.QrCode;
                        else if (barcodeType == "ean13" || barcodeType == "ean-13") type = GenericObjectType.Ean13;
                        else if (barcodeType == "code128" || barcodeType == "code-128") type = GenericObjectType.Code128;
                        else
                        {
                            unsupported.Add("对象「" + id + "」的条码类型「" + barcodeType + "」无法识别。");
                            continue;
                        }
                        if (width <= 0) width = OptionalNumber(options, "right", 0) - left;
                        if (height <= 0) height = OptionalNumber(options, "bottom", 0) - top;
                        if (width <= 0 || height <= 0)
                        {
                            unsupported.Add("对象「" + id + "」的条码宽高无效。");
                            continue;
                        }
                        if (type == GenericObjectType.QrCode)
                        {
                            double side = Math.Min(width, height);
                            width = height = side;
                        }
                        objects.Add(new GenericLabelObject {
                            Id = id,
                            Type = type,
                            Field = field,
                            Sample = sample,
                            Text = string.IsNullOrWhiteSpace(field) ? (sample.Length > 0 ? sample : title) : null,
                            LeftMm = Round4(left * PtToMm),
                            TopMm = Round4(top * PtToMm),
                            WidthMm = Round4(width * PtToMm),
                            HeightMm = Round4(height * PtToMm),
                            FontSizePt = 8,
                            Bold = false,
                            RotationDegrees = rotation,
                            QrMode = type == GenericObjectType.QrCode ? GenericQrMode.DesignInkAtOrigin : GenericQrMode.InkAtOrigin,
                            Printable = printable
                        });
                    }
                }
            }
            if (unsupported.Count > 0)
                throw new InvalidDataException("导入发现无法还原的对象，请核对原件：\n" + string.Join("\n", unsupported));
            if (objects.Count == 0)
                throw new InvalidDataException("template XML 中没有可导入的对象。");
            NudgeTextAboveBarcodes(objects);

            var layout = new GenericLabelLayout { Name = string.IsNullOrWhiteSpace(name) ? "导入模板" : name, Objects = objects.ToArray() };
            return new LabelSpec {
                GenericLayout = layout,
                LabelWidthMm = Round4(widthMm),
                LabelHeightMm = Round4(heightMm),
                LabelsAcross = 1,
                ColumnGapMm = 0,
                ColumnContentOffsetMm = 0,
                RepeatAcross = false,
                OffsetXMm = 0,
                OffsetYMm = 0,
                PreviewDpi = 300,
                ShowFrame = false,
                BarcodeLeftMm = 5,
                BarcodeRightMarginMm = 2,
                BarcodeTopMm = 1.6,
                BarcodeHeightMm = 7.2,
                BarWidthDots = 0,
                QuietZoneModules = 10,
                BarcodeAlign = 0,
                FontFamilyName = "Arial Narrow",
                TextRenderMode = 1,
                TextThickenDots = 0,
                HriFontSize = 11,
                HriBaselineMm = 11.8,
                HriCentered = true,
                HriBold = false,
                HriFitBarcode = true,
                PnFontSize = 10.5,
                PnBaselineMm = 14.95,
                PnLeftMm = 5,
                PnBold = true,
                MoFontSize = 7.5,
                MoBaselineMm = 17.6,
                MoLeftMm = 5,
                MoBold = false,
                ShowDate = false,
                DateLabelText = "生产日期:",
                DateFormat = "yyyy-MM-dd",
                DateFontFamilyName = "Microsoft YaHei",
                DateFontSize = 6,
                DateBaselineMm = 17.6,
                DateLeftMm = 0,
                DateGapMm = 2,
                DateAlign = 0,
                DateBold = false,
                DateThickenDots = -1,
                DateWidthScale = 1,
                UseProgramPaperSize = true,
                PageAlign = 0,
                FillLastPage = true
            };
        }

        // 设计器允许文字紧贴条码上沿；bearlp 的通用渲染器要求文字不能压到条码框。
        // 只把“在条码上方且估算会相交”的文字向上让 0.05mm，保持原有左右位置。
        private static void NudgeTextAboveBarcodes(List<GenericLabelObject> objects)
        {
            var barcodes = objects.FindAll(o => o.Printable && o.RotationDegrees == 0 &&
                o.Type == GenericObjectType.Code128 && o.HeightMm > 0);
            if (barcodes.Count == 0) return;
            foreach (GenericLabelObject text in objects)
            {
                if (!text.Printable || text.Type != GenericObjectType.Text || text.RotationDegrees != 0 ||
                    !string.IsNullOrEmpty(text.BarcodeCaptionFor)) continue;
                double estimatedHeight = text.FontSizePt * 1.35 * PtToMm;
                double estimatedWidth = text.WidthMm > 0 ? text.WidthMm : text.FontSizePt * PtToMm * 4;
                double top = text.TopMm;
                foreach (GenericLabelObject barcode in barcodes)
                {
                    if (text.LeftMm >= barcode.LeftMm + barcode.WidthMm ||
                        text.LeftMm + estimatedWidth <= barcode.LeftMm) continue;
                    if (text.TopMm >= barcode.TopMm || text.TopMm + estimatedHeight <= barcode.TopMm) continue;
                    double allowed = barcode.TopMm - estimatedHeight - 0.05;
                    if (allowed < top) top = allowed;
                }
                if (top < text.TopMm) text.TopMm = Round4(Math.Max(0, top));
            }
        }

        private static string UniqueId(HashSet<string> ids, string baseId)
        {
            string id = baseId;
            int suffix = 2;
            while (!ids.Add(id)) id = baseId + "-" + suffix++;
            return id;
        }

        private static GenericTextAlign ParseAlign(string value)
        {
            value = (value ?? "").Trim().ToLowerInvariant();
            if (value == "right") return GenericTextAlign.Right;
            if (value == "center" || value == "centre" || value == "middle") return GenericTextAlign.Center;
            return GenericTextAlign.Left;
        }

        private static GenericTextVerticalAlign ParseVerticalAlign(string value)
        {
            value = (value ?? "").Trim().ToLowerInvariant();
            if (value == "middle" || value == "center" || value == "centre") return GenericTextVerticalAlign.Middle;
            if (value == "bottom") return GenericTextVerticalAlign.Bottom;
            return GenericTextVerticalAlign.Top;
        }

        private static int ParseRotation(string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return 0;
            double raw;
            if (!double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out raw) ||
                double.IsNaN(raw) || double.IsInfinity(raw))
                throw new InvalidDataException("template XML 的 transform 不是有效角度：" + value);
            int rounded = (int)Math.Round(raw);
            int normalized = ((rounded % 360) + 360) % 360;
            if (Math.Abs(raw - rounded) > 0.001 ||
                (normalized != 0 && normalized != 90 && normalized != 180 && normalized != 270))
                throw new InvalidDataException("template XML 暂只支持 0、90、180、270 度旋转：" + value);
            return normalized;
        }

        private static bool IsBold(string value)
        {
            value = (value ?? "").Trim();
            if (value.Equals("bold", StringComparison.OrdinalIgnoreCase) ||
                value.Equals("bolder", StringComparison.OrdinalIgnoreCase)) return true;
            double weight;
            return double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out weight) && weight >= 600;
        }

        private static double Round4(double value)
        {
            return Math.Round(value, 4, MidpointRounding.AwayFromZero);
        }

        private static string Attribute(XmlElement element, string name)
        {
            string value = element.GetAttribute(name);
            return value == null ? "" : value.Trim();
        }

        private static double RequiredNumber(XmlElement element, string name)
        {
            string text = Attribute(element, name);
            double value;
            if (text.Length == 0 || !double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value) ||
                double.IsNaN(value) || double.IsInfinity(value))
                throw new InvalidDataException("template XML 的 " + element.Name + " 缺少有效的 " + name + "。");
            return value;
        }

        private static double OptionalNumber(XmlElement element, string name, double fallback)
        {
            string text = Attribute(element, name);
            double value;
            return text.Length > 0 && double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value) &&
                !double.IsNaN(value) && !double.IsInfinity(value) ? value : fallback;
        }
    }
}
