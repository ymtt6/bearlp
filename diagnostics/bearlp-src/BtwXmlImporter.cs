using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Xml;

namespace bearlp
{
    /// <summary>
    /// 把 btw2xml.py 生成的 &lt;BarTenderFormat&gt; 描述 XML 转成 bearlp 的通用布局。
    /// 只做对象/坐标/字段的搬运，不读取 .btw 二进制，也不调用外部脚本。
    /// </summary>
    internal static class BtwXmlImporter
    {
        internal const double DefaultBarWidthMm = 38.0;
        internal const double DefaultCaptionFontPt = 9.5;
        internal const double DefaultCaptionGapMm = 1.5;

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
            if (root == null || root.Name != "BarTenderFormat" || root.NamespaceURI.Length != 0)
                throw new InvalidDataException("不是 btw2xml.py 生成的 BarTenderFormat XML。");

            XmlElement page = root["Page"];
            if (page == null) throw new InvalidDataException("BarTenderFormat XML 缺少 Page 元素。");
            double widthMm = Round4(RequiredNumber(page, "widthMm"));
            double heightMm = Round4(RequiredNumber(page, "heightMm"));
            int across = Math.Max(1, (int)OptionalNumber(page, "columns", 1));

            var objects = new List<GenericLabelObject>();
            var barcodes = new List<GenericLabelObject>();
            var unsupported = new List<string>();
            XmlNodeList nodes = root.SelectNodes("Template/Objects/Object");
            if (nodes != null)
            {
                foreach (XmlElement node in nodes)
                {
                    string kind = Attribute(node, "kind");
                    GenericObjectType type;
                    switch (kind.ToLowerInvariant())
                    {
                        case "text": type = GenericObjectType.Text; break;
                        case "code128": type = GenericObjectType.Code128; break;
                        case "ean13":
                        case "ean-13": type = GenericObjectType.Ean13; break;
                        case "qrcode": type = GenericObjectType.QrCode; break;
                        case "vline":
                        case "verticalline": type = GenericObjectType.VerticalLine; break;
                        case "rect":
                        case "rectangle": type = GenericObjectType.Rectangle; break;
                        default:
                            unsupported.Add("对象「" + Attribute(node, "id") + "」类型「" + kind + "」");
                            continue;
                    }

                    string id = Attribute(node, "id");
                    if (string.IsNullOrWhiteSpace(id))
                        throw new InvalidDataException("BarTender XML 中有对象缺少 id。");

                    var obj = new GenericLabelObject {
                        Id = id,
                        Type = type,
                        Field = Attribute(node, "dataField"),
                        Sample = node.HasAttribute("sample") ? node.GetAttribute("sample") : null,
                        Text = node.HasAttribute("text") ? node.GetAttribute("text") : null,
                        LeftMm = Round4(RequiredNumber(node, "xMm")),
                        TopMm = Round4(RequiredNumber(node, "yMm")),
                        Bold = Attribute(node, "bold") == "true",
                        Printable = Attribute(node, "printable") != "false"
                    };
                    if (type == GenericObjectType.Code128)
                    {
                        obj.WidthMm = Round4(DefaultBarWidthMm);
                        obj.HeightMm = Round4(RequiredNumber(node, "heightMm"));
                        obj.FontSizePt = 8;
                        barcodes.Add(obj);
                    }
                    else if (type == GenericObjectType.Text)
                    {
                        obj.WidthMm = 0;
                        obj.HeightMm = 0;
                        obj.FontSizePt = Round4(RequiredNumber(node, "fontSizePt"));
                        string family = Attribute(node, "fontFamily");
                        if (!string.IsNullOrWhiteSpace(family)) obj.FontFamily = family;
                    }
                    else
                    {
                        obj.HeightMm = Round4(RequiredNumber(node, "heightMm"));
                        obj.WidthMm = type == GenericObjectType.VerticalLine
                            ? Round4(OptionalNumber(node, "widthMm", GenericLabelObject.DefaultStrokeWidthMm))
                            : Round4(RequiredNumber(node, "widthMm"));
                        if (type == GenericObjectType.Rectangle)
                            obj.StrokeWidthMm = OptionalNumber(node, "strokeWidthMm", GenericLabelObject.DefaultStrokeWidthMm);
                        if (type == GenericObjectType.QrCode)
                            obj.QrMode = GenericQrMode.DesignInkAtOrigin;
                        if (!obj.IsShape && string.IsNullOrWhiteSpace(obj.Field) && obj.Text == null)
                            obj.Text = obj.Sample;
                    }
                    if (node.HasAttribute("rotationDegrees"))
                    {
                        double angle = RequiredNumber(node, "rotationDegrees");
                        if (angle % 90 != 0)
                            throw new InvalidDataException("BarTender XML 的旋转角度须为 90 度的整数倍：" + id);
                        obj.RotationDegrees = (int)((angle % 360 + 360) % 360);
                    }
                    objects.Add(obj);
                }
            }
            if (unsupported.Count > 0)
                throw new InvalidDataException("导入发现无法还原的对象，请核对原件：\n" + string.Join("\n", unsupported));
            if (objects.Count == 0)
                throw new InvalidDataException("BarTender XML 中没有可导入的对象。");

            foreach (GenericLabelObject barcode in barcodes)
            {
                objects.Add(new GenericLabelObject {
                    Id = barcode.Id + "（码下明文）",
                    Type = GenericObjectType.Text,
                    Field = barcode.Field,
                    Text = barcode.Text,
                    Sample = barcode.Sample,
                    LeftMm = barcode.LeftMm,
                    TopMm = Round4(barcode.TopMm + barcode.HeightMm + DefaultCaptionGapMm),
                    WidthMm = 0,
                    HeightMm = 0,
                    FontSizePt = DefaultCaptionFontPt,
                    FontFamily = "SimHei",
                    Bold = false,
                    BarcodeCaptionFor = barcode.Id
                });
            }

            var layout = new GenericLabelLayout { Name = string.IsNullOrWhiteSpace(name) ? "导入模板" : name, Objects = objects.ToArray() };
            return new LabelSpec {
                GenericLayout = layout,
                LabelWidthMm = widthMm,
                LabelHeightMm = heightMm,
                LabelsAcross = across,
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
                throw new InvalidDataException("BarTender XML 的 " + element.Name + " 缺少有效的 " + name + "。");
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
