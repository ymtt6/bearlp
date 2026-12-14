using System;
using System.Collections.Generic;

namespace bearlp
{
    /// <summary>将旧版固定布局另存为可继续增删对象的副本，源规格保持独立。</summary>
    public static class LegacyGenericAdapter
    {
        public const string FactoryCodeField = "wip.wipId";
        public const string FactoryPartField = "printMaterialCode25";
        public const string FactoryOrderField = "workOrder.belongOrder.label";
        public const string FactoryDateField = "productionDate";

        public static void MapFactoryData(LabelSpec spec, LabelData data)
        {
            if (spec?.GenericLayout?.LegacyFactoryCompatibility != true)
                throw new InvalidOperationException("只有迁移厂内码模板支持旧字段映射。");
            if (data == null) throw new ArgumentNullException(nameof(data));
            if (data.Fields == null) data.Fields = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var obj in spec.GenericLayout.Objects)
            {
                if (string.IsNullOrWhiteSpace(obj.Field)) continue;
                string value;
                switch (obj.FactoryRole)
                {
                    case GenericFactoryRole.Barcode:
                    case GenericFactoryRole.Hri: value = data.Code; break;
                    case GenericFactoryRole.PartNumber: value = data.PartNo; break;
                    case GenericFactoryRole.WorkOrder: value = data.MoNo; break;
                    case GenericFactoryRole.ProductionDate: value = data.ProductionDate; break;
                    default: continue;
                }
                data.Fields[obj.Field] = value ?? "";
            }
            var barcode = Array.Find(spec.GenericLayout.Objects, obj => obj.FactoryRole == GenericFactoryRole.Barcode);
            data.FactoryCodeField = barcode?.Field ?? FactoryCodeField;
            data.IsFactoryCompatibility = true;
        }
        public static LabelSpec Convert(LabelSpec source, out string warning)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            string error = source.Validate();
            if (error != null) throw new InvalidOperationException(error);
            var result = source.Clone();
            warning = null;
            if (result.GenericLayout != null) return result;
            if (source.AfterSalesQr != null)
                result.GenericLayout = ConvertAfterSales(source);
            else
            {
                result.GenericLayout = ConvertFactory(source);
            }
            result.AfterSalesQr = null;
            error = result.Validate();
            if (error != null) throw new NotSupportedException("无法生成通用副本：" + error);
            return result;
        }

        private static GenericLabelLayout ConvertAfterSales(LabelSpec spec)
        {
            var src = spec.AfterSalesQr;
            var items = new List<GenericLabelObject> { new GenericLabelObject {
                Id = "qr", Type = GenericObjectType.QrCode, Field = "snWebsiteNumber", Sample = "DEMO-SERVICE-000123",
                LeftMm = src.LeftMm, TopMm = src.TopMm, WidthMm = src.SizeMm, HeightMm = src.SizeMm,
                QrMode = QrMode(src.SizeIsInk, src.UseDesignOrigin)
            }};
            for (int i = 0; i < src.Lines.Length; i++)
            {
                var line = src.Lines[i];
                var obj = new GenericLabelObject {
                    Id = string.IsNullOrWhiteSpace(line.ReferenceId) ? "line-" + (i + 1) : line.ReferenceId,
                    Type = GenericObjectType.Text, Text = line.Text, LeftMm = line.LeftMm, TopMm = line.TopMm,
                    FontFamily = spec.FontFamilyName, FontSizePt = line.FontSizePt, Bold = line.Bold,
                    LetterSpacingPt = line.LetterSpacingPt
                };
                if (line.Source == AfterSalesTextSource.CustomerSku) { obj.Field = "customerSku"; obj.Sample = "DEMO-AC01"; }
                if (line.Source == AfterSalesTextSource.CustomerCode) { obj.Field = "customerCode"; obj.Sample = "DEMO000123"; }
                items.Add(obj);
            }
            var result = new GenericLabelLayout { Name = "售后二维码 · 通用副本", Objects = items.ToArray() };
            result.ReferenceObjects = Array.ConvertAll(result.Objects, o => o.Clone());
            if (src.Reference != null)
                for (int i = 0; i < result.ReferenceObjects.Length; i++)
                {
                    var reference = src.Reference.Find(src, i - 1);
                    if (reference == null) continue;
                    var target = result.ReferenceObjects[i];
                    target.LeftMm = reference.LeftMm;
                    target.TopMm = reference.TopMm;
                    if (i == 0)
                    {
                        target.WidthMm = reference.WidthPt * ReferenceElement.MmPerPt;
                        target.HeightMm = reference.HeightPt * ReferenceElement.MmPerPt;
                        target.QrMode = QrMode(!src.Reference.QrIncludesQuietZone, src.Reference.UseDesignOrigin);
                    }
                    else
                    {
                        target.FontSizePt = reference.FontPt;
                        target.LetterSpacingPt = reference.SpacingPt;
                        target.Bold = reference.Weight >= 600;
                    }
                }
            return result;
        }

        private static GenericQrMode QrMode(bool inkSize, bool useDesignOrigin)
        {
            if (!inkSize) return GenericQrMode.OuterBox;
            return useDesignOrigin ? GenericQrMode.InkAtOrigin : GenericQrMode.InkWithQuietZone;
        }

        private static GenericLabelLayout ConvertFactory(LabelSpec s)
        {
            var sample = new LabelData();
            var objects = new[] {
                new GenericLabelObject { Id = "barcode", LayerName = "条码", Type = GenericObjectType.Code128, FactoryRole = GenericFactoryRole.Barcode,
                    Field = FactoryCodeField, Sample = sample.Code, FactoryBarWidthDots = s.BarWidthDots, FactoryQuietZoneModules = Math.Max(0, s.QuietZoneModules),
                    TextAlign = s.BarcodeAlign == 1 ? GenericTextAlign.Center : GenericTextAlign.Left,
                    LeftMm = s.BarcodeLeftMm, TopMm = s.BarcodeTopMm, HeightMm = s.BarcodeHeightMm, WholeModuleWidth = true,
                    WidthMm = s.LabelWidthMm - s.BarcodeLeftMm - Math.Max(s.BarcodeRightMarginMm, Math.Max(0, (s.LabelsAcross - 1) * s.ColumnContentOffsetMm)) },
                new GenericLabelObject { Id = "hri", LayerName = "条码明文", Type = GenericObjectType.Text, FactoryRole = GenericFactoryRole.Hri,
                    Field = FactoryCodeField, Sample = sample.Code, LeftMm = s.BarcodeLeftMm, FactoryOriginLeftMm = s.BarcodeLeftMm,
                    TopMm = s.HriBaselineMm, Baseline = true, FontFamily = s.FontFamilyName, FontSizePt = s.HriFontSize, Bold = s.HriBold,
                    TextAlign = s.HriCentered ? GenericTextAlign.Center : GenericTextAlign.Left, FactoryAnchorId = "barcode", FitTo = s.HriFitBarcode ? "barcode" : null,
                    TextThickenDots = s.TextThickenDots, TextScaleX = s.HriWidthScale, TextScaleY = s.HriHeightScale, LetterSpacingPt = s.HriLetterSpacingPt },
                new GenericLabelObject { Id = "partNo", LayerName = "料号", Type = GenericObjectType.Text, FactoryRole = GenericFactoryRole.PartNumber,
                    Field = FactoryPartField, Sample = sample.PartNo, LeftMm = s.PnLeftMm, TopMm = s.PnBaselineMm, Baseline = true,
                    FontFamily = s.FontFamilyName, FontSizePt = s.PnFontSize, Bold = s.PnBold,
                    TextThickenDots = s.TextThickenDots, TextScaleX = s.PnWidthScale, TextScaleY = s.PnHeightScale, LetterSpacingPt = s.PnLetterSpacingPt },
                new GenericLabelObject { Id = "moNo", LayerName = "工单", Type = GenericObjectType.Text, FactoryRole = GenericFactoryRole.WorkOrder,
                    Field = FactoryOrderField, Sample = sample.MoNo, LeftMm = s.MoLeftMm, TopMm = s.MoBaselineMm, Baseline = true,
                    FontFamily = s.FontFamilyName, FontSizePt = s.MoFontSize, Bold = s.MoBold,
                    TextThickenDots = s.TextThickenDots, TextScaleX = s.MoWidthScale, TextScaleY = s.MoHeightScale, LetterSpacingPt = s.MoLetterSpacingPt },
                new GenericLabelObject { Id = "productionDate", LayerName = "生产日期", Type = GenericObjectType.Text, FactoryRole = GenericFactoryRole.ProductionDate,
                    Field = FactoryDateField, Sample = sample.ProductionDate, Text = s.DateLabelText, Printable = s.ShowDate,
                    LeftMm = s.DateLeftMm, FactoryOriginLeftMm = s.DateLeftMm, TopMm = s.DateBaselineMm, Baseline = true,
                    FontFamily = s.DateFontFamilyName, FontSizePt = s.DateFontSize, Bold = s.DateBold,
                    TextThickenDots = s.DateThickenDots >= 0 ? s.DateThickenDots : s.TextThickenDots, TextScaleX = s.DateWidthScale,
                    TextScaleY = s.DateHeightScale, LetterSpacingPt = s.DateLetterSpacingPt, FactoryDateFormat = s.DateFormat,
                    FactoryDateAlign = (GenericFactoryDateAlign)s.DateAlign, FactoryDateGapMm = s.DateGapMm,
                    FactoryAnchorId = s.DateAlign == 2 ? "barcode" : "moNo" }
            };
            return new GenericLabelLayout { Name = "厂内码 · 通用版式", LegacyFactoryCompatibility = true,
                FormatVersion = 2, MinimumEngineVersion = "2026.11.20.7", Objects = objects,
                ReferenceObjects = Array.ConvertAll(objects, o => o.Clone()), Fields = new[] {
                    new TemplateFieldDefinition { Key = FactoryCodeField, DisplayName = "条码", Sample = sample.Code },
                    new TemplateFieldDefinition { Key = FactoryPartField, DisplayName = "料号", Sample = sample.PartNo, Required = false },
                    new TemplateFieldDefinition { Key = FactoryOrderField, DisplayName = "工单", Sample = sample.MoNo, Required = false },
                    new TemplateFieldDefinition { Key = FactoryDateField, DisplayName = "生产日期", Sample = sample.ProductionDate, Required = false }
                } };
        }
    }
}
