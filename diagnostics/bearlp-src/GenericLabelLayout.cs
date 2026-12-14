using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Linq;
using System.Runtime.InteropServices;
using System.Xml.Serialization;

namespace bearlp
{
    public enum GenericObjectType { Text, Code128, QrCode, Ean13, VerticalLine, Rectangle, HorizontalLine, Ellipse, Image,
        Code39, Ean8, UpcA, Itf14, Gs1128, DataMatrix, Gs1DataMatrix }
    public enum GenericQrMode { InkAtOrigin, InkWithQuietZone, OuterBox, DesignInkAtOrigin }
    public enum GenericTextAlign { Left, Center, Right }
    public enum GenericTextVerticalAlign { Top, Middle, Bottom }
    public enum GenericRotation { 不旋转 = 0, 顺时针90度 = 90, 旋转180度 = 180, 顺时针270度 = 270 }
    public enum GenericTextStroke { 不增强 = 0, 增强1点 = 1, 增强2点 = 2 }
    public enum GenericFactoryRole { None, Barcode, Hri, PartNumber, WorkOrder, ProductionDate }
    public enum GenericFactoryDateAlign { FollowWorkOrder, Fixed, BarcodeRight }

    public sealed class GenericLabelObject
    {
        internal const double DefaultStrokeWidthMm = 25.4 / 72;

        [XmlAttribute] public string Id { get; set; }
        [XmlAttribute] public string LayerName { get; set; }
        public bool ShouldSerializeLayerName() { return !string.IsNullOrEmpty(LayerName); }
        [XmlAttribute] public GenericObjectType Type { get; set; }
        [XmlAttribute] public string Field { get; set; }
        [XmlAttribute] public string Text { get; set; }
        [XmlAttribute] public string Sample { get; set; }
        [XmlAttribute] public double LeftMm { get; set; }
        [XmlAttribute] public double TopMm { get; set; }
        [XmlAttribute] public double WidthMm { get; set; }
        [XmlAttribute] public double HeightMm { get; set; }
        [XmlAttribute, DefaultValue(DefaultStrokeWidthMm)] public double StrokeWidthMm { get; set; } = DefaultStrokeWidthMm;
        [XmlAttribute, DefaultValue(false)] public bool Dashed { get; set; }
        [XmlAttribute] public double FontSizePt { get; set; } = 8;
        [XmlAttribute] public string FontFamily { get; set; }
        [XmlAttribute] public bool Bold { get; set; }
        [XmlAttribute, DefaultValue(0)] public int TextThickenDots { get; set; }
        [XmlAttribute, DefaultValue(1d)] public double TextScaleX { get; set; } = 1d;
        [XmlAttribute, DefaultValue(1d)] public double TextScaleY { get; set; } = 1d;
        [XmlAttribute, DefaultValue(false)] public bool AutoCompressText { get; set; }
        [XmlAttribute, DefaultValue(GenericTextAlign.Left)] public GenericTextAlign TextAlign { get; set; }
        [XmlAttribute, DefaultValue(GenericTextVerticalAlign.Top)] public GenericTextVerticalAlign TextVerticalAlign { get; set; }
        [XmlAttribute, DefaultValue(0)] public int RotationDegrees { get; set; }
        [XmlAttribute, DefaultValue(0d)] public double LetterSpacingPt { get; set; }
        [XmlAttribute, DefaultValue(GenericQrMode.InkAtOrigin)] public GenericQrMode QrMode { get; set; }
        [XmlAttribute, DefaultValue(false)] public bool WholeModuleWidth { get; set; }
        [XmlAttribute, DefaultValue(false)] public bool ShowEan13Caption { get; set; }
        [XmlAttribute, DefaultValue(false)] public bool Ean13CaptionUngrouped { get; set; }
        [XmlAttribute, DefaultValue(false)] public bool Baseline { get; set; }
        [XmlAttribute] public string FitTo { get; set; }
        [XmlAttribute] public string BarcodeCaptionFor { get; set; }
        [XmlAttribute, DefaultValue(false)] public bool CaptionNeedsReview { get; set; }
        [XmlAttribute, DefaultValue(true)] public bool Printable { get; set; } = true;
        [XmlAttribute] public string VisibleWhenField { get; set; }
        [XmlAttribute, DefaultValue(RuleConditionOperator.None)] public RuleConditionOperator VisibleWhenOperator { get; set; }
        [XmlAttribute] public string VisibleWhenValue { get; set; }

        [XmlAttribute] public string GroupId { get; set; }
        [XmlAttribute, DefaultValue(false)] public bool Locked { get; set; }
        [XmlAttribute, DefaultValue(false)] public bool WrapText { get; set; }
        [XmlAttribute, DefaultValue(false)] public bool AutoShrinkText { get; set; }
        [XmlAttribute, DefaultValue(4d)] public double MinFontSizePt { get; set; } = 4;
        [XmlAttribute, DefaultValue(false)] public bool ShowCode128Caption { get; set; }
        [XmlAttribute] public string ImageResourceId { get; set; }
        [XmlAttribute, DefaultValue(GenericImageFit.Fit)] public GenericImageFit ImageFit { get; set; }
        [XmlAttribute, DefaultValue(false)] public bool ImageMonochrome { get; set; }
        [XmlAttribute, DefaultValue(128)] public int ImageThreshold { get; set; } = 128;
        [XmlAttribute, DefaultValue(GenericFactoryRole.None)] public GenericFactoryRole FactoryRole { get; set; }
        [XmlAttribute] public string FactoryAnchorId { get; set; }
        [XmlAttribute, DefaultValue(0d)] public double FactoryOriginLeftMm { get; set; }
        [XmlAttribute, DefaultValue(GenericFactoryDateAlign.FollowWorkOrder)] public GenericFactoryDateAlign FactoryDateAlign { get; set; }
        [XmlAttribute, DefaultValue(0d)] public double FactoryDateGapMm { get; set; }
        [XmlAttribute] public string FactoryDateFormat { get; set; }
        [XmlAttribute, DefaultValue(0)] public int FactoryBarWidthDots { get; set; }
        [XmlAttribute, DefaultValue(10)] public int FactoryQuietZoneModules { get; set; } = 10;
        [XmlAttribute, DefaultValue(true)] public bool FactoryLongCodeFallback { get; set; } = true;
        internal bool IsShape => Type == GenericObjectType.VerticalLine || Type == GenericObjectType.Rectangle ||
            Type == GenericObjectType.HorizontalLine || Type == GenericObjectType.Ellipse;
        internal bool IsGraphic => IsShape || Type == GenericObjectType.Image;
        internal bool IsLinearBarcode => Type == GenericObjectType.Code128 || Type == GenericObjectType.Ean13 ||
            (Type >= GenericObjectType.Code39 && Type <= GenericObjectType.Gs1128);
        internal bool IsMatrixBarcode => Type == GenericObjectType.QrCode || Type == GenericObjectType.DataMatrix || Type == GenericObjectType.Gs1DataMatrix;

        public GenericLabelObject Clone() { return (GenericLabelObject)MemberwiseClone(); }

        internal string Resolve(LabelData data, GenericLabelLayout layout = null)
        {
            if (IsGraphic) return "";
            if (string.IsNullOrWhiteSpace(Field)) return Text ?? "";
            if (TemplateBusinessRules.HasRules(layout)) return (Text ?? "") + TemplateBusinessRules.ResolveField(layout, data, Field);
            string value;
            if (data.Fields == null || !data.Fields.TryGetValue(Field, out value) || string.IsNullOrWhiteSpace(value))
            {
                var definition = layout?.Fields?.FirstOrDefault(f => f.Key == Field);
                if (definition == null || definition.Required || Type != GenericObjectType.Text)
                    throw new InvalidOperationException("请填写字段 " + Field + "（对象 " + Id + "）。");
                value = "";
            }
            if (data.PreviewSampleFields?.Contains(Field) == true)
            {
                string fieldSample = layout?.Fields?.FirstOrDefault(field => field.Key == Field)?.Sample;
                if (!string.IsNullOrWhiteSpace(fieldSample)) value = fieldSample;
                else if (!string.IsNullOrWhiteSpace(Sample)) value = Sample;
            }
            return (Text ?? "") + value;
        }
    }

    public sealed class GenericLabelLayout
    {
        [XmlAttribute] public string Name { get; set; }
        [XmlElement("Object")] public GenericLabelObject[] Objects { get; set; } = new GenericLabelObject[0];
        [XmlArrayItem("Object")] public GenericLabelObject[] ReferenceObjects { get; set; }

        [XmlArrayItem("Image")] public TemplateImageResource[] Images { get; set; } = new TemplateImageResource[0];
        [XmlArrayItem("Field")] public TemplateFieldDefinition[] Fields { get; set; } = new TemplateFieldDefinition[0];
        [XmlArrayItem("Rule")] public BusinessFieldRule[] Rules { get; set; } = new BusinessFieldRule[0];
        [XmlAttribute, DefaultValue(1)] public int FormatVersion { get; set; } = 1;
        [XmlAttribute] public string MinimumEngineVersion { get; set; }
        [XmlAttribute, DefaultValue(false)] public bool LegacyFactoryCompatibility { get; set; }

        public bool ShouldSerializeImages() { return Images != null && Images.Length > 0; }
        public bool ShouldSerializeFields() { return Fields != null && Fields.Length > 0; }
        public bool ShouldSerializeRules() { return Rules != null && Rules.Length > 0; }

        internal void StampCapabilities()
        {
            if (TypedFieldValues.HasTypedFields(this)) { FormatVersion = 4; MinimumEngineVersion = "2026.11.23.6"; return; }
            if (TemplateBusinessRules.HasRules(this) || Objects.Concat(ReferenceObjects ?? new GenericLabelObject[0]).Any(o => o != null && o.Type >= GenericObjectType.Code39)) {
                FormatVersion = 3; MinimumEngineVersion = "2026.11.23.4"; return;
            }
            if (LegacyFactoryCompatibility || Objects.Concat(ReferenceObjects ?? new GenericLabelObject[0]).Any(obj => obj != null && obj.FactoryRole != GenericFactoryRole.None))
            {
                FormatVersion = 2;
                MinimumEngineVersion = "2026.11.20.7";
                return;
            }
            bool namedLayers = Objects.Concat(ReferenceObjects ?? new GenericLabelObject[0])
                .Any(obj => !string.IsNullOrEmpty(obj?.LayerName));
            bool extended = ShouldSerializeImages() || ShouldSerializeFields() || Objects.Any(obj => obj.Type == GenericObjectType.HorizontalLine ||
                obj.Type == GenericObjectType.Ellipse || obj.Type == GenericObjectType.Image || obj.WrapText || obj.ShowCode128Caption ||
                obj.Locked || !string.IsNullOrEmpty(obj.GroupId));
            if (!extended && !namedLayers) return;
            FormatVersion = 2;
            MinimumEngineVersion = namedLayers ? "2026.11.20.2" : "2026.11.19.1";
        }

        public GenericLabelLayout Clone()
        {
            var copy = (GenericLabelLayout)MemberwiseClone();
            if (Objects != null) copy.Objects = Array.ConvertAll(Objects, obj => obj?.Clone());
            if (ReferenceObjects != null) copy.ReferenceObjects = Array.ConvertAll(ReferenceObjects, obj => obj?.Clone());
            copy.Images = (Images ?? new TemplateImageResource[0]).Select(i => i.Clone()).ToArray();
            copy.Fields = (Fields ?? new TemplateFieldDefinition[0]).Select(f => f.Clone()).ToArray();
            copy.Rules = (Rules ?? new BusinessFieldRule[0]).Select(r => r.Clone()).ToArray();
            return copy;
        }

        public IEnumerable<string> FieldNames()
        {
            if (TemplateBusinessRules.HasRules(this)) {
                foreach (var key in TemplateBusinessRules.InputFieldNames(this)) yield return key;
                yield break;
            }
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var obj in Objects)
                if (obj.Printable && !obj.IsGraphic && !string.IsNullOrWhiteSpace(obj.Field) && seen.Add(obj.Field))
                    yield return obj.Field;
        }

        public string SampleFor(string field)
        {
            var definition = (Fields ?? new TemplateFieldDefinition[0]).FirstOrDefault(f => f.Key == field);
            if (!string.IsNullOrEmpty(definition?.Sample)) return definition.Sample;
            if (definition != null && TypedFieldValues.IsConfigured(definition)) return TypedFieldValues.SampleFor(definition);
            var ean = Objects.FirstOrDefault(obj => obj.Printable && obj.Type == GenericObjectType.Ean13 && obj.Field == field);
            if (ean != null) return string.IsNullOrWhiteSpace(ean.Sample) ? Ean13.DefaultSample : ean.Sample;
            var extended = Objects.FirstOrDefault(obj => obj.Printable && ExtendedBarcodeSupport.IsExtended(obj.Type) && obj.Field == field);
            if (extended != null) return string.IsNullOrWhiteSpace(extended.Sample) ? ExtendedBarcode.SampleFor(ExtendedBarcodeSupport.Kind(extended.Type)) : extended.Sample;
            string best = null;
            foreach (var obj in Objects)
                if (obj.Printable && !obj.IsGraphic && obj.Field == field && !string.IsNullOrWhiteSpace(obj.Sample) &&
                    (best == null || obj.Sample.Length > best.Length)) best = obj.Sample;
            return best ?? "DEMO01";
        }

        public void ValidateData(LabelData data)
        {
            if (data == null) throw new ArgumentNullException(nameof(data));
            if (TemplateBusinessRules.HasRules(this)) {
                TemplateBusinessRules.ValidateData(this, data);
                var resolved = TemplateBusinessRules.ResolveData(this, data);
                foreach (var obj in Objects) {
                    if (!obj.Printable || obj.IsGraphic || !TemplateBusinessRules.IsVisible(obj, this, resolved)) continue;
                    string value = obj.Resolve(resolved, this);
                    if (obj.Type == GenericObjectType.Ean13) Ean13.Normalize(value);
                    else if (ExtendedBarcodeSupport.IsExtended(obj.Type)) ExtendedBarcode.Validate(ExtendedBarcodeSupport.Kind(obj.Type), value);
                }
                return;
            }
            foreach (var definition in Fields ?? new TemplateFieldDefinition[0])
                if (FieldNames().Contains(definition.Key)) definition.ValidateValue(data);
            foreach (var obj in Objects)
            {
                if (!obj.Printable || obj.IsGraphic) continue;
                string value = obj.Resolve(data, this);
                if (obj.Type == GenericObjectType.Ean13) Ean13.Normalize(value);
                else if (ExtendedBarcodeSupport.IsExtended(obj.Type)) ExtendedBarcode.Validate(ExtendedBarcodeSupport.Kind(obj.Type), value);
            }
        }

        public string PendingCaptions()
        {
            return string.Join("、", Objects.Where(o => o.CaptionNeedsReview).Select(o => o.Id));
        }

        internal string CaptionReport()
        {
            var captions = Objects.Where(o => !string.IsNullOrEmpty(o.BarcodeCaptionFor)).ToArray();
            string pending = PendingCaptions();
            return "检测到 " + captions.Length + " 个条码明文对象，参与输出 " + captions.Count(o => o.Printable) + " 个。" +
                (pending.Length == 0 ? "" : " 原件是否显示待核对：" + pending + "。请在对象属性中核对「参与打印」，再勾选「已核对明文显隐」。");
        }

        internal string Validate(LabelSpec spec)
        {
            if (Objects == null || Objects.Length == 0) return "通用模板至少需要一个对象。";
            var ids = new HashSet<string>(StringComparer.Ordinal);
            var printableBars = new Dictionary<string, GenericLabelObject>(StringComparer.Ordinal);
            if (FormatVersion < 1 || FormatVersion > 4) return "模板需要更新的 bearlp，请更新程序后打开。";
            if (!string.IsNullOrEmpty(MinimumEngineVersion) &&
                (!Version.TryParse(MinimumEngineVersion, out var required) || required > new Version(Program.PackageVersion)))
                return "模板要求引擎 " + MinimumEngineVersion + "，请更新 bearlp。";
            if ((Images ?? new TemplateImageResource[0]).Any(i => i == null) || (Fields ?? new TemplateFieldDefinition[0]).Any(f => f == null)) return "资源或字段定义不能为空。";
            if (TemplateBusinessRules.HasRules(this)) { string ruleError = TemplateBusinessRules.Validate(this); if (ruleError != null) return ruleError; }
            if ((Images ?? new TemplateImageResource[0]).Sum(i => (long)(i.PngBase64?.Length ?? 0)) > 14L * 1024 * 1024) return "内嵌图片总量过大，请压缩图片。";
            foreach (var field in Fields ?? new TemplateFieldDefinition[0])
            {
                if (field.MaxLength < 0) return "字段最大长度不能为负数：" + field.Key;
                if (!string.IsNullOrEmpty(field.Pattern))
                    try { System.Text.RegularExpressions.Regex.IsMatch("", field.Pattern, System.Text.RegularExpressions.RegexOptions.None, TimeSpan.FromSeconds(1)); }
                    catch (ArgumentException) { return "字段格式规则无效：" + field.Key; }
            }
            foreach (var image in Images ?? new TemplateImageResource[0])
                try { using (image.Open()) { } } catch (Exception ex) { return "图片资源无效：" + image.Id + " " + ex.Message; }
            if ((Images ?? new TemplateImageResource[0]).GroupBy(i => i.Id).Any(g => string.IsNullOrEmpty(g.Key) || g.Count() > 1)) return "图片资源标识重复或为空。";
            if ((Fields ?? new TemplateFieldDefinition[0]).GroupBy(f => f.Key).Any(g => string.IsNullOrWhiteSpace(g.Key) || g.Count() > 1)) return "字段键重复或为空。";
            foreach (var obj in Objects.Concat(ReferenceObjects ?? new GenericLabelObject[0]).Where(obj => obj?.LayerName != null))
                if (obj.LayerName.Length > 128 || obj.LayerName.Any(char.IsControl))
                    return "图层名称不能超过 128 字符或包含控制字符：" + obj.Id;
            foreach (var bar in Objects.Where(o => o != null && o.Printable && o.IsLinearBarcode))
                if (!string.IsNullOrWhiteSpace(bar.Id) && !printableBars.ContainsKey(bar.Id)) printableBars.Add(bar.Id, bar);
            bool hasPrintable = false;
            foreach (var obj in Objects)
            {
                if (obj == null || string.IsNullOrWhiteSpace(obj.Id)) return "每个通用模板对象都需要一个标识。";
                if (!ids.Add(obj.Id)) return "模板内的对象标识重复：" + obj.Id;
                if (obj.FactoryRole < GenericFactoryRole.None || obj.FactoryRole > GenericFactoryRole.ProductionDate ||
                    (obj.FactoryRole != GenericFactoryRole.None && !LegacyFactoryCompatibility))
                    return "厂内码对象角色需要启用兼容布局：" + obj.Id;
                if (obj.FactoryRole != GenericFactoryRole.None &&
                    (obj.FactoryRole == GenericFactoryRole.Barcode ? obj.Type != GenericObjectType.Code128 : obj.Type != GenericObjectType.Text))
                    return "厂内码对象角色与类型不一致：" + obj.Id;
                if (obj.FactoryRole != GenericFactoryRole.None &&
                    (double.IsNaN(obj.FactoryOriginLeftMm) || double.IsInfinity(obj.FactoryOriginLeftMm) ||
                    double.IsNaN(obj.FactoryDateGapMm) || double.IsInfinity(obj.FactoryDateGapMm) || obj.FactoryBarWidthDots < 0 ||
                    obj.FactoryQuietZoneModules < 0 ||
                    obj.FactoryDateAlign < GenericFactoryDateAlign.FollowWorkOrder || obj.FactoryDateAlign > GenericFactoryDateAlign.BarcodeRight))
                    return "厂内码兼容参数无效：" + obj.Id;
                if (obj.FactoryRole != GenericFactoryRole.None &&
                    (obj.WrapText || obj.AutoCompressText || obj.AutoShrinkText || obj.ShowCode128Caption ||
                    obj.ShowEan13Caption || obj.Ean13CaptionUngrouped || !string.IsNullOrEmpty(obj.BarcodeCaptionFor) ||
                    (obj.FactoryRole != GenericFactoryRole.Hri && !string.IsNullOrEmpty(obj.FitTo))))
                    return "厂内兼容对象不支持此文本框或内置明文选项，请添加普通通用对象：" + obj.Id;
                if (obj.FactoryRole == GenericFactoryRole.Barcode &&
                    !obj.WholeModuleWidth)
                    return "厂内条码使用整数点条宽：" + obj.Id;
                if (!obj.Printable) continue;  // 导入的画布外变量可保留元数据，不参与输出。
                hasPrintable = true;
                if (!string.IsNullOrEmpty(obj.BarcodeCaptionFor))
                {
                    GenericLabelObject parent;
                    if (obj.Type != GenericObjectType.Text || !printableBars.TryGetValue(obj.BarcodeCaptionFor, out parent))
                        return "码下文字「" + obj.Id + "」需要关联可打印一维条码。";
                    if (obj.Field != parent.Field || (obj.Text ?? "") != (parent.Text ?? ""))
                        return "码下文字「" + obj.Id + "」与条码「" + parent.Id + "」需要使用相同的字段和内容。";
                }
                if (obj.Type != GenericObjectType.Text && !obj.IsLinearBarcode && !obj.IsMatrixBarcode && !obj.IsGraphic)
                    return "不支持的对象类型：" + obj.Id;
                if (obj.RotationDegrees != 0 && obj.RotationDegrees != 90 &&
                    obj.RotationDegrees != 180 && obj.RotationDegrees != 270)
                    return "对象旋转角度只能是 0、90、180 或 270 度：" + obj.Id;
                if ((obj.RotationDegrees == 90 || obj.RotationDegrees == 270) &&
                    (!(obj.WidthMm > 0) || !(obj.HeightMm > 0)))
                    return "旋转 90/270 度的对象需要有效的宽和高：" + obj.Id;
                if (!obj.IsGraphic && string.IsNullOrWhiteSpace(obj.Field) && string.IsNullOrEmpty(obj.Text))
                    return "对象 " + obj.Id + " 需要绑定字段或填写固定内容。";
                if (!(obj.LeftMm >= 0 && obj.LeftMm < spec.LabelWidthMm && obj.TopMm >= 0 && obj.TopMm < spec.LabelHeightMm &&
                      obj.WidthMm >= 0 && obj.HeightMm >= 0 &&
                      obj.LeftMm + obj.WidthMm <= spec.LabelWidthMm + 1e-6 && obj.TopMm + obj.HeightMm <= spec.LabelHeightMm + 1e-6))
                    return "对象超出单张标签或尺寸无效：" + obj.Id;
                if (obj.Type == GenericObjectType.Text)
                {
                    if (!(obj.FontSizePt > 0 && obj.FontSizePt <= 1000)) return "文字字号无效：" + obj.Id;
                    if (obj.TextThickenDots < 0 || obj.TextThickenDots > (obj.FactoryRole == GenericFactoryRole.None ? 2 : 3)) return "文字笔画增强点数无效：" + obj.Id;
                    if (!(obj.TextScaleX >= 0.5 && obj.TextScaleX <= 2.0) ||
                        !(obj.TextScaleY >= 0.5 && obj.TextScaleY <= 2.0))
                        return "文字横向和纵向缩放只能是 0.50～2.00：" + obj.Id;
                    if (obj.TextVerticalAlign < GenericTextVerticalAlign.Top ||
                        obj.TextVerticalAlign > GenericTextVerticalAlign.Bottom)
                        return "文字纵向对齐选项无效：" + obj.Id;
                    if (!(obj.LetterSpacingPt >= 0 && obj.LetterSpacingPt <= 20 &&
                          obj.LetterSpacingPt * 25.4 / 72 <= spec.LabelWidthMm))
                        return "文字字间距只能是 0～20pt，且不能超过标签宽度：" + obj.Id;
                    if (!string.IsNullOrEmpty(obj.FitTo) && !printableBars.ContainsKey(obj.FitTo))
                        return "文字宽度参考的条码不存在：" + obj.Id + " → " + obj.FitTo;
                }
                else if (obj.WidthMm <= 0 || obj.HeightMm <= 0)
                    return "对象需要设置有效的宽度和高度：" + obj.Id;
                if (((obj.Type == GenericObjectType.Ean13 && obj.ShowEan13Caption) || (obj.Type == GenericObjectType.Code128 && obj.ShowCode128Caption)) &&
                    !(obj.FontSizePt > 0 && obj.FontSizePt <= 1000))
                    return "EAN-13 码下数字字号无效：" + obj.Id;
                if ((obj.Type == GenericObjectType.Rectangle || obj.Type == GenericObjectType.Ellipse) &&
                    !(obj.StrokeWidthMm > 0 && obj.StrokeWidthMm <= Math.Min(obj.WidthMm, obj.HeightMm)))
                    return "矩形边线宽度必须大于 0 且不能超过矩形宽或高：" + obj.Id;
                if (obj.IsMatrixBarcode && Math.Abs(obj.WidthMm - obj.HeightMm) > 0.01)
                    return "二维码的宽度和高度应相等：" + obj.Id;
                if (obj.Type == GenericObjectType.Image && !(Images ?? new TemplateImageResource[0]).Any(image => image.Id == obj.ImageResourceId))
                    return "对象缺少图片资源：" + obj.Id;
                if (obj.WrapText && (!(obj.WidthMm > 0) || !(obj.HeightMm > 0) || !(obj.MinFontSizePt > 0 && obj.MinFontSizePt <= obj.FontSizePt)))
                    return "文本框尺寸或最小字号无效：" + obj.Id;
                if (obj.ImageThreshold < 0 || obj.ImageThreshold > 255) return "黑白阈值须为 0～255：" + obj.Id;
            }
            return hasPrintable ? null : "通用模板至少需要一个可打印对象。";
        }
    }

    public static partial class LabelRenderer
    {
        private static Info DrawGenericCell(Graphics g, LabelSpec spec, LabelData data, double originMm,
            double shiftMm, double pxX, double pxY, double dpiY, Brush ink, Pen frame, bool allowOverflow = false)
        {
            var objects = spec.GenericLayout.Objects;
            var info = new Info {
                ObjectBounds = new RectangleF[objects.Length],
                ObjectQuietBounds = new RectangleF[objects.Length]
            };
            if (data.IsPadding) return info;
            if (TemplateBusinessRules.HasRules(spec.GenericLayout)) data = TemplateBusinessRules.ResolveData(spec.GenericLayout, data);
            spec.GenericLayout.ValidateData(data);
            var factory = spec.GenericLayout.LegacyFactoryCompatibility ? new FactoryObjectContext(spec, data, originMm, shiftMm, pxX, pxY, dpiY) : null;
            var label = Rectangle.FromLTRB((int)Math.Round(originMm * pxX), 0,
                (int)Math.Round((originMm + spec.LabelWidthMm) * pxX), (int)Math.Round(spec.LabelHeightMm * pxY));
            string overflowNote = null;
            var clearAreas = info.ObjectQuietBounds;
            var outlines = new RectangleF[objects.Length][];
            var opacity = new RectangleF[objects.Length][];
            var barBounds = new Dictionary<string, RectangleF>(StringComparer.Ordinal);
            using (var scratch = new Bitmap(1, 1))
            {
                scratch.SetResolution(g.DpiX, g.DpiY);
                using (var probe = Graphics.FromImage(scratch))
                {
                    probe.TextRenderingHint = g.TextRenderingHint;
                    probe.TextContrast = g.TextContrast;
                    foreach (var bar in objects.Where(o => o.Printable && o.IsLinearBarcode))
                    {
                        if (!TemplateBusinessRules.IsVisible(bar, spec.GenericLayout, data)) continue;
                        if (factory != null && bar.FactoryRole == GenericFactoryRole.Barcode)
                        {
                            barBounds[bar.Id] = factory.Barcode(bar).Bounds;
                            continue;
                        }
                        var box = new Rectangle((int)Math.Round((originMm + spec.OffsetXMm + shiftMm + bar.LeftMm) * pxX),
                            (int)Math.Round((spec.OffsetYMm + bar.TopMm) * pxY), (int)Math.Round(bar.WidthMm * pxX), (int)Math.Round(bar.HeightMm * pxY));
                        RectangleF quiet, bounds;
                        if (ExtendedBarcodeSupport.IsExtended(bar.Type)) ExtendedBarcodeSupport.Draw(probe, bar, bar.Resolve(data, spec.GenericLayout), box, ink, out quiet, out bounds);
                        else DrawGenericBars(probe, bar, bar.Resolve(data, spec.GenericLayout), box, ink, out quiet, out bounds);
                        barBounds[bar.Id] = bounds;
                    }
                }
            }
            for (int i = 0; i < objects.Length; i++)
            {
                var obj = objects[i];
                if (!obj.Printable) continue;
                if (!TemplateBusinessRules.IsVisible(obj, spec.GenericLayout, data)) continue;
                string value = obj.Resolve(data, spec.GenericLayout);
                int left = (int)Math.Round((originMm + spec.OffsetXMm + shiftMm + obj.LeftMm) * pxX);
                int top = (int)Math.Round((spec.OffsetYMm + obj.TopMm) * pxY);
                var box = new Rectangle(left, top, (int)Math.Round(obj.WidthMm * pxX), (int)Math.Round(obj.HeightMm * pxY));
                bool needsPixelBox = obj.Type == GenericObjectType.HorizontalLine || obj.Type == GenericObjectType.Ellipse ||
                    obj.Type == GenericObjectType.Image || (obj.Type == GenericObjectType.Text && obj.WrapText);
                if (needsPixelBox && (obj.WidthMm * pxX < 1 || obj.HeightMm * pxY < 1 || box.Width < 1 || box.Height < 1))
                    throw new InvalidOperationException("对象在当前分辨率下宽或高不足一个打印点：" + obj.Id);
                if (obj.Type == GenericObjectType.VerticalLine || obj.Type == GenericObjectType.Rectangle)
                {
                    box.Width = Math.Max(1, box.Width);
                    box.Height = Math.Max(1, box.Height);
                }
                RectangleF bounds;
                float centerX = box.Left + box.Width / 2f;
                float centerY = box.Top + box.Height / 2f;
                var rotationState = g.Save();
                try
                {
                    if (obj.RotationDegrees != 0)
                    {
                        g.TranslateTransform(centerX, centerY);
                        g.RotateTransform(obj.RotationDegrees);
                        g.TranslateTransform(-centerX, -centerY);
                    }
                    if (factory != null && obj.FactoryRole != GenericFactoryRole.None)
                        bounds = factory.Draw(g, obj, value, ink, info, out clearAreas[i]);
                    else switch (obj.Type)
                    {
                        case GenericObjectType.Text:
                            RectangleF eanBarBounds = RectangleF.Empty;
                            bool eanCaption = !string.IsNullOrEmpty(obj.BarcodeCaptionFor) &&
                                Array.Exists(objects, bar => bar.Id == obj.BarcodeCaptionFor && bar.Type == GenericObjectType.Ean13);
                            if (eanCaption)
                            {
                                value = Ean13.Normalize(value);
                                eanBarBounds = barBounds[obj.BarcodeCaptionFor];
                            }
                            float fitWidth = 0f;
                            if (!string.IsNullOrEmpty(obj.FitTo)) {
                                if (barBounds.TryGetValue(obj.FitTo, out var fitBars)) fitWidth = fitBars.Width;
                                else { var anchor = objects.FirstOrDefault(bar => bar.Id == obj.FitTo); if (anchor != null) fitWidth = (float)(anchor.WidthMm * pxX); }
                            }
                            var textPaper = obj.RotationDegrees == 0 ? (RectangleF)label :
                                RotatedBounds(label, centerX, centerY, 360 - obj.RotationDegrees);
                            bounds = obj.WrapText ? DrawWrappedText(g, obj, value, box, ink) : DrawGenericText(g, spec, obj, value, box, ink, fitWidth, eanCaption, eanBarBounds, textPaper);
                            break;
                        case GenericObjectType.Code128:
                        case GenericObjectType.Ean13:
                            bounds = DrawGenericBars(g, obj, value, box, ink, out clearAreas[i], out var bars);
                            barBounds[obj.Id] = bars;
                            break;
                        case GenericObjectType.Code39:
                        case GenericObjectType.Ean8:
                        case GenericObjectType.UpcA:
                        case GenericObjectType.Itf14:
                        case GenericObjectType.Gs1128:
                        case GenericObjectType.DataMatrix:
                        case GenericObjectType.Gs1DataMatrix:
                            bounds = ExtendedBarcodeSupport.Draw(g, obj, value, box, ink, out clearAreas[i], out var extendedBars);
                            if (obj.IsLinearBarcode) barBounds[obj.Id] = extendedBars;
                            break;
                        case GenericObjectType.VerticalLine:
                        case GenericObjectType.Rectangle:
                            bounds = box;
                            if (obj.Type == GenericObjectType.VerticalLine)
                            {
                                if (obj.Dashed)
                                {
                                    int dash = 3 * box.Width;
                                    int step = 5 * box.Width;
                                    for (int y = box.Top; y < box.Bottom; y += step)
                                        g.FillRectangle(ink, box.Left, y, box.Width, Math.Min(dash, box.Bottom - y));
                                }
                                else g.FillRectangle(ink, box);
                            }
                            else
                                outlines[i] = DrawGenericOutline(g, box, ink, obj.StrokeWidthMm * pxX, obj.StrokeWidthMm * pxY);
                            break;
                        case GenericObjectType.HorizontalLine:
                        case GenericObjectType.Ellipse:
                            bounds = GenericShapeRenderer.Draw(g, obj, box, ink, pxX, pxY, out outlines[i]);
                            break;
                        case GenericObjectType.Image:
                            bounds = GenericImageRenderer.Draw(g, obj, spec.GenericLayout.Images, box, out outlines[i], out opacity[i]);
                            break;
                        case GenericObjectType.QrCode:
                            var placement = new QrPlacement { LeftMm = obj.LeftMm, TopMm = obj.TopMm, SizeMm = obj.WidthMm,
                                SizeIsInk = obj.QrMode != GenericQrMode.OuterBox,
                                UseDesignOrigin = obj.QrMode == GenericQrMode.InkAtOrigin || obj.QrMode == GenericQrMode.DesignInkAtOrigin };
                            var qr = DrawQrSymbol(g, spec, placement, value, originMm, shiftMm, pxX, pxY, ink);
                            bounds = qr.InkBounds;
                            clearAreas[i] = qr.QuietBounds;
                            break;
                        default: throw new InvalidOperationException("不支持的对象类型：" + obj.Type);
                    }
                }
                finally { g.Restore(rotationState); }
                if (obj.RotationDegrees != 0)
                {
                    bounds = RotatedBounds(bounds, centerX, centerY, obj.RotationDegrees);
                    if (!clearAreas[i].IsEmpty)
                        clearAreas[i] = RotatedBounds(clearAreas[i], centerX, centerY, obj.RotationDegrees);
                    if (opacity[i] != null)
                        for (int j = 0; j < opacity[i].Length; j++)
                            opacity[i][j] = RotatedBounds(opacity[i][j], centerX, centerY, obj.RotationDegrees);
                    if (outlines[i] != null)
                        for (int j = 0; j < outlines[i].Length; j++)
                            outlines[i][j] = RotatedBounds(outlines[i][j], centerX, centerY, obj.RotationDegrees);
                }
                if (bounds.Left < label.Left || bounds.Top < label.Top ||
                    bounds.Right > label.Right + 0.5f || bounds.Bottom > label.Bottom + 0.5f)
                {
                    if (!allowOverflow && !(factory != null && obj.FactoryRole != GenericFactoryRole.None))
                        throw new InvalidOperationException("对象的实际输出超出纸面：" + obj.Id);
                    // 设计预览允许溢出：提示但不中断，打印仍用严格校验。
                    overflowNote = string.IsNullOrEmpty(overflowNote)
                        ? "「" + obj.Id + "」超出纸面，打印前请调整位置或字号" : overflowNote;
                }
                info.ObjectBounds[i] = bounds;
            }
            var notes = new List<string>();
            if (factory != null) notes.AddRange(factory.Notes);
            for (int i = 0; i < clearAreas.Length; i++)
            {
                if (clearAreas[i].IsEmpty) continue;
                if (!label.Contains(Rectangle.Ceiling(clearAreas[i])))
                    notes.Add("纸边留白不足，请核对静区：" + objects[i].Id);
                for (int j = 0; j < info.ObjectBounds.Length; j++)
                {
                    var visibleInk = j > i && opacity[j] != null ? opacity[j] : outlines[j];
                    if (j == i || !IntersectsInk(clearAreas[i], info.ObjectBounds[j], visibleInk)) continue;
                    if (objects[i].Type == GenericObjectType.QrCode && objects[i].QrMode == GenericQrMode.DesignInkAtOrigin &&
                        !IntersectsInk(info.ObjectBounds[i], info.ObjectBounds[j], visibleInk))
                    {
                        notes.Add("按原稿坐标绘制，二维码静区不足：" + objects[i].Id);
                        continue;
                    }
                    notes.Add("对象 " + objects[j].Id + " 进入了 " + objects[i].Id + " 的条码或静区，可能影响识读。");
                }
            }
            if (overflowNote != null) notes.Add(overflowNote);
            info.Note = string.Join("；", notes.Distinct());
            if (frame != null) g.DrawRectangle(frame, (int)Math.Round((originMm + spec.OffsetXMm) * pxX),
                (int)Math.Round(spec.OffsetYMm * pxY), factory == null ? label.Width - 1 : (int)Math.Round(spec.LabelWidthMm * pxX) - 1, label.Height - 1);
            return info;
        }

        private static bool IntersectsInk(RectangleF area, RectangleF bounds, RectangleF[] outline)
        {
            return area.IntersectsWith(bounds) && (outline == null || outline.Any(edge => area.IntersectsWith(edge)));
        }

        private static RectangleF[] DrawGenericOutline(Graphics g, Rectangle box, Brush ink, double strokeX, double strokeY)
        {
            int x = Math.Max(1, (int)Math.Round(strokeX));
            int y = Math.Max(1, (int)Math.Round(strokeY));
            RectangleF[] edges;
            if (x * 2 >= box.Width || y * 2 >= box.Height)
                edges = new RectangleF[] { box };
            else
                edges = new RectangleF[] {
                    new Rectangle(box.Left, box.Top, box.Width, y),
                    new Rectangle(box.Left, box.Bottom - y, box.Width, y),
                    new Rectangle(box.Left, box.Top + y, x, box.Height - 2 * y),
                    new Rectangle(box.Right - x, box.Top + y, x, box.Height - 2 * y)
                };
            foreach (var edge in edges) g.FillRectangle(ink, edge);
            return edges;
        }

        private static RectangleF RotatedBounds(RectangleF bounds, float centerX, float centerY, int degrees)
        {
            if (degrees == 180)
                return new RectangleF(2 * centerX - bounds.Right, 2 * centerY - bounds.Bottom, bounds.Width, bounds.Height);
            if (degrees == 90)
                return new RectangleF(centerX + centerY - bounds.Bottom, centerY - centerX + bounds.Left, bounds.Height, bounds.Width);
            return new RectangleF(centerX - centerY + bounds.Top, centerY + centerX - bounds.Right, bounds.Height, bounds.Width);
        }

        private static RectangleF DrawGenericText(Graphics g, LabelSpec spec, GenericLabelObject obj, string value,
            Rectangle box, Brush ink, float fitWidth, bool eanCaption, RectangleF eanBarBounds, RectangleF textPaper)
        {
            double scaleX = obj.TextScaleX;
            double scaleY = obj.TextScaleY;
            int thicken = Math.Max(0, Math.Min(2, obj.TextThickenDots));
            using (var fmt = new StringFormat(StringFormat.GenericTypographic))
            {
                fmt.FormatFlags |= StringFormatFlags.NoWrap | (obj.Baseline ? StringFormatFlags.NoClip : StringFormatFlags.MeasureTrailingSpaces);
                string family = obj.FontFamily ?? spec.FontFamilyName;
                FontStyle style = obj.Bold ? FontStyle.Bold : FontStyle.Regular;
                double sizePt = obj.FontSizePt;
                double spacingPt = obj.LetterSpacingPt;
                var font = CreateFont(family, sizePt, style);
                try
                {
                    if (fitWidth > 0)
                    {
                        SizeF raw = MeasureSpacedText(g, value, font, fmt, spacingPt);
                        double rawWidth = raw.Width * scaleX + (thicken > 0 ? 1.0 : 0.0);
                        if (rawWidth > fitWidth)
                        {
                            double ratio = fitWidth * 0.985 / rawWidth;
                            sizePt = Math.Max(2.0, sizePt * ratio);
                            spacingPt *= ratio;
                            font.Dispose();
                            font = CreateFont(family, sizePt, style);
                        }
                    }

                    SizeF textSize = MeasureSpacedText(g, value, font, fmt, spacingPt);
                    float actualWidthPx = (float)(textSize.Width * scaleX + (thicken > 0 ? 1.0 : 0.0));
                    float actualHeightPx = (float)(textSize.Height * scaleY + (thicken == 2 ? 1.0 : 0.0));
                    float y = box.Top;
                    if (obj.Baseline)
                    {
                        using (var familyInfo = font.FontFamily)
                        {
                            float ascent = font.Size * familyInfo.GetCellAscent(style) / familyInfo.GetEmHeight(style);
                            y -= (float)(ascent / 72.0 * g.DpiY * scaleY);
                        }
                    }
                    else if (box.Height > 0)
                    {
                        if (obj.TextVerticalAlign == GenericTextVerticalAlign.Middle)
                            y = box.Top + (box.Height - actualHeightPx) / 2f;
                        else if (obj.TextVerticalAlign == GenericTextVerticalAlign.Bottom)
                            y = box.Bottom - actualHeightPx;
                    }
                    if (eanCaption)
                        return DrawEanCaption(g, value, font, ink, y, fmt, scaleX, scaleY, thicken, eanBarBounds);

                    float left = box.Left;
                    bool alignCaptionInk = !string.IsNullOrEmpty(obj.BarcodeCaptionFor);
                    int captionOffset = 0;
                    if (alignCaptionInk)
                    {
                        value = value.TrimStart(' ');
                        if (value.Length == 0) throw new InvalidOperationException("条码「" + obj.BarcodeCaptionFor + "」没有可显示的字符。");
                        captionOffset = CaptionInkOffset(g, font, fmt, value[0]);
                        left -= (float)(captionOffset * scaleX);
                    }
                    else if (obj.TextAlign != GenericTextAlign.Left && box.Width > 0)
                    {
                        if (obj.TextAlign == GenericTextAlign.Right) left = box.Right - actualWidthPx;
                        else left = box.Left + (box.Width - actualWidthPx) / 2f;
                    }

                    if (obj.AutoCompressText)
                        return DrawFittedGenericText(g, obj, value, box, textPaper, font, ink, fmt,
                            textSize, left, y, spacingPt, thicken, alignCaptionInk, captionOffset);

                    DrawGenericTextRun(g, value, font, ink, left, y, fmt, spacingPt, thicken, scaleX, scaleY);

                    var bounds = new RectangleF(left, y, actualWidthPx, actualHeightPx);
                    if (alignCaptionInk) bounds = RectangleF.FromLTRB(box.Left, bounds.Top, bounds.Right, bounds.Bottom);
                    if ((obj.WidthMm > 0 && bounds.Width > box.Width + 0.5f) ||
                        (obj.HeightMm > 0 && bounds.Height > box.Height + 0.5f))
                        throw new InvalidOperationException("对象 " + obj.Id + " 的文字装不进设定尺寸，请加大文字框或减小字号、缩放或字间距。");
                    return bounds;
                }
                finally { font.Dispose(); }
            }
        }

        private static RectangleF DrawFittedGenericText(Graphics g, GenericLabelObject obj, string value,
            Rectangle box, RectangleF paper, Font font, Brush ink, StringFormat format, SizeF textSize,
            float originalLeft, float top, double spacingPt, int thicken, bool alignCaptionInk, int captionOffset)
        {
            // TextScaleX already has a minimum of 0.50. Use the same absolute floor for automatic fitting.
            const double minimumScale = 0.50;
            double scale = obj.TextScaleX;
            using (Matrix transform = g.Transform)
            using (Matrix inverse = transform.Clone())
            {
                inverse.Invert();

                bool Fits(double scaleX, bool compressed, out float left, out RectangleF bounds)
                {
                    float width = (float)(textSize.Width * scaleX + (thicken > 0 ? 1 : 0));
                    float height = (float)(textSize.Height * obj.TextScaleY + (thicken == 2 ? 1 : 0));
                    left = originalLeft;
                    if (compressed)
                    {
                        if (alignCaptionInk) left = box.Left - (float)(captionOffset * scaleX);
                        else if (box.Width > 0 && obj.TextAlign == GenericTextAlign.Right) left = box.Right - width;
                        else if (box.Width > 0 && obj.TextAlign == GenericTextAlign.Center)
                            left = box.Left + (box.Width - width) / 2f;
                    }
                    var estimate = new RectangleF(left, top, width, height);
                    float pad = 2 + font.SizeInPoints * Math.Max(g.DpiX, g.DpiY) / 72f *
                        (float)Math.Max(scaleX, obj.TextScaleY);
                    if (!TryMeasureGenericInk(g, transform, inverse, estimate, pad, value, font, format,
                        spacingPt, thicken, scaleX, obj.TextScaleY, out bounds))
                        return false;
                    if (bounds.IsEmpty) return true;

                    // Raster bounds include whole device dots. Quarter turns can place the box on half dots.
                    const float boxTolerance = 0.5f;
                    float right = Math.Min(paper.Right, obj.WidthMm > 0 ? box.Right + boxTolerance : paper.Right);
                    float bottom = Math.Min(paper.Bottom, obj.HeightMm > 0 && !obj.Baseline ?
                        box.Bottom + boxTolerance : paper.Bottom);
                    float minLeft = Math.Max(paper.Left, obj.WidthMm > 0 ? box.Left - boxTolerance : paper.Left);
                    float minTop = Math.Max(paper.Top, obj.HeightMm > 0 && !obj.Baseline ?
                        box.Top - boxTolerance : paper.Top);
                    // Reserve one output dot at the moving end(s) after a resize.
                    if (compressed)
                    {
                        if (!alignCaptionInk && obj.TextAlign != GenericTextAlign.Left && box.Width > 0)
                            minLeft += 1;
                        if (alignCaptionInk || obj.TextAlign != GenericTextAlign.Right || box.Width == 0)
                            right -= 1;
                    }
                    return bounds.Left >= minLeft && bounds.Right <= right &&
                        bounds.Top >= minTop && bounds.Bottom <= bottom &&
                        (!obj.Baseline || obj.HeightMm <= 0 || bounds.Height <= box.Height + boxTolerance);
                }

                if (!Fits(scale, false, out float fittedLeft, out RectangleF fittedBounds))
                {
                    if (scale <= minimumScale ||
                        !Fits(minimumScale, true, out fittedLeft, out fittedBounds))
                        throw new InvalidOperationException("对象「" + obj.Id +
                            "」的文字在横向缩放 50% 的可读下限内仍无法放入文字框或纸面。");

                    double upper = scale;
                    scale = minimumScale;
                    // Keep a verified result because glyph hinting rounds differently at nearby scales.
                    for (int i = 0; i < 10; i++)
                    {
                        double candidate = (scale + upper) / 2;
                        if (Fits(candidate, true, out float left, out RectangleF bounds))
                        {
                            scale = candidate;
                            fittedLeft = left;
                            fittedBounds = bounds;
                        }
                        else upper = candidate;
                    }
                }

                DrawGenericTextRun(g, value, font, ink, fittedLeft, top, format, spacingPt, thicken, scale, obj.TextScaleY);
                return fittedBounds.IsEmpty ? new RectangleF(box.Left, box.Top, 0, 0) : fittedBounds;
            }
        }

        private static bool TryMeasureGenericInk(Graphics target, Matrix transform, Matrix inverse, RectangleF estimate,
            float pad, string value, Font font, StringFormat format, double spacingPt, int thicken,
            double scaleX, double scaleY, out RectangleF bounds)
        {
            bounds = RectangleF.Empty;
            float left = estimate.Left, top = estimate.Top;
            estimate.Inflate(pad, pad);
            RectangleF device = TransformTextBounds(transform, estimate);
            Rectangle crop = Rectangle.FromLTRB((int)Math.Floor(device.Left), (int)Math.Floor(device.Top),
                (int)Math.Ceiling(device.Right), (int)Math.Ceiling(device.Bottom));
            if (crop.Width <= 0 || crop.Height <= 0 || (long)crop.Width * crop.Height > 4 * 1024 * 1024)
                return false;
            using (var bitmap = new Bitmap(crop.Width, crop.Height, PixelFormat.Format32bppArgb))
            {
                bitmap.SetResolution(target.DpiX, target.DpiY);
                using (var probe = Graphics.FromImage(bitmap))
                using (Matrix shifted = transform.Clone())
                {
                    probe.PageUnit = GraphicsUnit.Pixel;
                    probe.TextRenderingHint = target.TextRenderingHint;
                    probe.TextContrast = target.TextContrast;
                    shifted.Translate(-crop.Left, -crop.Top, MatrixOrder.Append);
                    probe.Transform = shifted;
                    DrawGenericTextRun(probe, value, font, Brushes.Black, left, top, format, spacingPt, thicken, scaleX, scaleY);
                }

                var pixels = bitmap.LockBits(new Rectangle(0, 0, crop.Width, crop.Height),
                    ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
                int xMin = crop.Width, yMin = crop.Height, xMax = -1, yMax = -1;
                try
                {
                    var row = new int[crop.Width];
                    for (int y = 0; y < crop.Height; y++)
                    {
                        Marshal.Copy(IntPtr.Add(pixels.Scan0, y * pixels.Stride), row, 0, row.Length);
                        for (int x = 0; x < row.Length; x++)
                        {
                            if ((uint)row[x] >> 24 == 0) continue;
                            xMin = Math.Min(x, xMin);
                            xMax = Math.Max(x, xMax);
                            yMin = Math.Min(y, yMin);
                            yMax = y;
                        }
                    }
                }
                finally { bitmap.UnlockBits(pixels); }
                if (xMax < 0) return true;
                if (xMin == 0 || yMin == 0 || xMax == crop.Width - 1 || yMax == crop.Height - 1) return false;
                bounds = TransformTextBounds(inverse, RectangleF.FromLTRB(crop.Left + xMin, crop.Top + yMin,
                    crop.Left + xMax + 1, crop.Top + yMax + 1));
                return true;
            }
        }

        private static RectangleF TransformTextBounds(Matrix transform, RectangleF bounds)
        {
            var corners = new[] { new PointF(bounds.Left, bounds.Top), new PointF(bounds.Right, bounds.Top),
                new PointF(bounds.Left, bounds.Bottom), new PointF(bounds.Right, bounds.Bottom) };
            transform.TransformPoints(corners);
            return RectangleF.FromLTRB(corners.Min(p => p.X), corners.Min(p => p.Y),
                corners.Max(p => p.X), corners.Max(p => p.Y));
        }

        private static void DrawGenericTextRun(Graphics g, string value, Font font, Brush ink, float left, float top,
            StringFormat format, double spacingPt, int thicken, double scaleX, double scaleY)
        {
            var state = g.Save();
            try
            {
                g.TranslateTransform(left, top);
                g.ScaleTransform((float)scaleX, (float)scaleY);
                g.TranslateTransform(-left, -top);
                DrawSpacedText(g, value, font, ink, left, top, format, spacingPt, thicken,
                    (float)(1.0 / scaleX), (float)(1.0 / scaleY));
            }
            finally { g.Restore(state); }
        }

        private static RectangleF DrawEanCaption(Graphics g, string digits, Font font, Brush ink, float top,
            StringFormat format, double scaleX, double scaleY, int thickenDots, RectangleF barBounds, bool ungrouped = false)
        {
            if (digits == null || digits.Length != 13 || barBounds.Width <= 0)
                throw new InvalidOperationException("EAN-13 码下明文缺少对应的条码范围。");
            double module = barBounds.Width / 95.0;
            RectangleF result = RectangleF.Empty;
            for (int i = 0; i < digits.Length; i++)
            {
                double centerModules = ungrouped ? (i + 0.5) * 95.0 / digits.Length
                    : i == 0 ? -5.0 : (i <= 6 ? 6.5 + (i - 1) * 7.0 : 53.5 + (i - 7) * 7.0);
                float center = barBounds.Left + (float)(centerModules * module);
                string digit = digits[i].ToString();
                SizeF size = MeasureSpacedText(g, digit, font, format, 0);
                float extraX = thickenDots >= 3 ? 2f : (thickenDots > 0 ? 1f : 0f);
                float extraY = thickenDots >= 3 ? 2f : (thickenDots == 2 ? 1f : 0f);
                float width = (float)(size.Width * scaleX + extraX);
                float height = (float)(size.Height * scaleY + extraY);
                float left = center - width / 2f;
                var state = g.Save();
                try
                {
                    g.TranslateTransform(left, top);
                    g.ScaleTransform((float)scaleX, (float)scaleY);
                    g.TranslateTransform(-left, -top);
                    DrawSpacedText(g, digit, font, ink, left, top, format, 0, thickenDots,
                        (float)(1.0 / scaleX), (float)(1.0 / scaleY));
                }
                finally { g.Restore(state); }
                var digitBounds = new RectangleF(left, top, width, height);
                result = result.IsEmpty ? digitBounds : RectangleF.Union(result, digitBounds);
            }
            return result;
        }

        // Font side bearings depend on the character, font and device resolution. Measure the same
        // rasterized glyph as DrawString rather than baking a millimetre offset into the template.
        private static int CaptionInkOffset(Graphics target, Font font, StringFormat format, char first)
        {
            string glyph = first.ToString();
            var size = target.MeasureString(glyph, font, PointF.Empty, format);
            int pad = Math.Max(2, (int)Math.Ceiling(font.SizeInPoints * target.DpiX / 72 / 4));
            int width = checked((int)Math.Ceiling(size.Width) + 2 * pad);
            int height = checked((int)Math.Ceiling(size.Height) + 2);
            if ((long)width * height > 4 * 1024 * 1024)
                throw new InvalidOperationException("码下文字字号超出当前输出分辨率支持的范围。");
            using (var bitmap = new Bitmap(width, height))
            {
                bitmap.SetResolution(target.DpiX, target.DpiY);
                using (var probe = Graphics.FromImage(bitmap))
                {
                    probe.PageUnit = GraphicsUnit.Pixel;
                    probe.TextRenderingHint = target.TextRenderingHint;
                    probe.TextContrast = target.TextContrast;
                    probe.DrawString(glyph, font, Brushes.Black, pad, 0, format);
                }
                for (int x = 0; x < width; x++)
                    for (int y = 0; y < height; y++)
                        if (bitmap.GetPixel(x, y).A >= 128) return x - pad;
            }
            return 0;
        }

        private static RectangleF DrawGenericBars(Graphics g, GenericLabelObject obj, string value,
            Rectangle box, Brush ink, out RectangleF quiet, out RectangleF bars)
        {
            // 只对齐模块边界到打印点，码宽由模板设置。不以插值缩放条码图片。
            bool ean = obj.Type == GenericObjectType.Ean13;
            var modules = ean ? Ean13.Encode(value) : Code128.Encode(value).Modules;
            if (box.Width < modules.Length || box.Height < 1)
                throw new InvalidOperationException("对象 " + obj.Id + " 的 " + (ean ? "EAN-13" : "Code 128") + " 尺寸不足以容纳当前码值。");
            if (obj.WholeModuleWidth) box.Width = (box.Width / modules.Length) * modules.Length;
            var edges = ModuleEdges(box.Left, box.Width, modules.Length);
            double moduleWidth = (double)box.Width / modules.Length;
            int guardExtension = ean ? Math.Min(box.Height - 1, Math.Max(1, (int)Math.Round(moduleWidth * 5))) : 0;
            RectangleF captionBounds = RectangleF.Empty;
            if (ean && obj.ShowEan13Caption)
            {
                captionBounds = DrawIntegratedEanCaption(g, obj, Ean13.Normalize(value), box, ink, moduleWidth);
                int barHeight = Math.Max(1, (int)Math.Floor(captionBounds.Top - box.Top));
                guardExtension = obj.Ean13CaptionUngrouped ? 0
                    : Math.Min(box.Height - barHeight, Math.Max(1, (int)Math.Round(moduleWidth * 3)));
                box.Height = barHeight + guardExtension;
            }
            if (!ean && obj.ShowCode128Caption)
            {
                if (obj.FontSizePt * g.DpiY / 72 < 1)
                    throw new InvalidOperationException("条码明文在当前分辨率下字号不足一个打印点：" + obj.Id);
                using (var font = CreateFont(obj.FontFamily, obj.FontSizePt, obj.Bold ? FontStyle.Bold : FontStyle.Regular))
                using (var fmt = new StringFormat(StringFormat.GenericTypographic))
                {
                    fmt.FormatFlags |= StringFormatFlags.NoWrap;
                    var size = g.MeasureString(value, font, int.MaxValue, fmt);
                    if (size.Width > box.Width || size.Height >= box.Height) throw new InvalidOperationException("条码明文超出对象：" + obj.Id);
                    captionBounds = new RectangleF(box.Left + (box.Width - size.Width) / 2, box.Bottom - size.Height, size.Width, size.Height);
                    g.DrawString(value, font, ink, captionBounds.Location, fmt);
                    box.Height = Math.Max(1, (int)Math.Floor(captionBounds.Top - box.Top));
                }
            }
            for (int i = 0; i < modules.Length; i++)
            {
                if (modules[i] != '1') continue;
                int start = i;
                while (i + 1 < modules.Length && modules[i + 1] == '1') i++;
                bool guard = ean && (start < 3 || (start < 50 && i >= 45) || i >= 92);
                int height = guard ? box.Height : box.Height - guardExtension;
                g.FillRectangle(ink, edges[start], box.Top, edges[i + 1] - edges[start], height);
            }
            quiet = RectangleF.FromLTRB(box.Left - (float)Math.Ceiling((ean ? 11 : 10) * moduleWidth), box.Top,
                box.Right + (float)Math.Ceiling((ean ? 7 : 10) * moduleWidth), box.Bottom);
            bars = box;
            return captionBounds.IsEmpty ? bars : RectangleF.Union(bars, captionBounds);
        }

        private static RectangleF DrawIntegratedEanCaption(Graphics g, GenericLabelObject obj, string digits,
            Rectangle box, Brush ink, double moduleWidth)
        {
            using (var font = CreateFont(obj.FontFamily, obj.FontSizePt, obj.Bold ? FontStyle.Bold : FontStyle.Regular))
            using (var format = new StringFormat(StringFormat.GenericTypographic))
            {
                format.FormatFlags |= StringFormatFlags.NoWrap;
                SizeF digitSize = MeasureSpacedText(g, "0", font, format, 0);
                double scaleX = 5.6 * moduleWidth / digitSize.Width;
                float height = Math.Min(box.Height * 0.4f, digitSize.Height);
                double scaleY = height / digitSize.Height;
                return DrawEanCaption(g, digits, font, ink, box.Bottom - height, format, scaleX, scaleY, 0, box,
                    obj.Ean13CaptionUngrouped);
            }
        }

    }
}
