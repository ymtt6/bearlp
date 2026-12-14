using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Text;
using System.Xml;
using System.Xml.Serialization;

namespace bearlp
{
    /// <summary>
    /// 版式规格：所有几何量单位为毫米(mm)，条宽单位为打印点(dot)。
    /// 默认值来自现场实测：单张 50×22mm、两个并排（版面 100×22 卷料）、300dpi、条宽 2 点。
    /// </summary>
    [Serializable]
    public class LabelSpec
    {
        public AfterSalesQrLayout AfterSalesQr { get; set; }
        public GenericLabelLayout GenericLayout { get; set; }
        // ---------- 标签纸 ----------
        public double LabelWidthMm { get; set; }
        public double LabelHeightMm { get; set; }
        /// <summary>一版横向拼几张（1 = 单张；2 = 50×22 双拼，版面 100×22）</summary>
        public int LabelsAcross { get; set; }
        /// <summary>拼与拼之间的间隙（mm），无间隙的 kiss-cut 填 0</summary>
        public double ColumnGapMm { get; set; }
        /// <summary>每向右一列，图案相对格子起点额外移动的毫米数（不改变纸宽）。</summary>
        public double ColumnContentOffsetMm { get; set; }
        /// <summary>每份数据占一整版，版内各列印相同的内容。</summary>
        public bool RepeatAcross { get; set; }
        /// <summary>整体位置微调（打印机走纸偏差用）</summary>
        public double OffsetXMm { get; set; }
        public double OffsetYMm { get; set; }
        /// <summary>预览/试印分辨率</summary>
        public int PreviewDpi { get; set; }
        /// <summary>画一圈极细边框，用于对位标定</summary>
        public bool ShowFrame { get; set; }

        // ---------- 条码 ----------
        public double BarcodeLeftMm { get; set; }
        public double BarcodeRightMarginMm { get; set; }
        public double BarcodeTopMm { get; set; }
        public double BarcodeHeightMm { get; set; }
        /// <summary>最窄条宽（点）。0 = 自动：用可用宽度能放下的最大整数点宽</summary>
        public int BarWidthDots { get; set; }
        /// <summary>左右静区（模块数），Code128 建议 >= 10</summary>
        public int QuietZoneModules { get; set; }
        /// <summary>0 = 左对齐（默认，与实物一致），1 = 可用宽度内居中</summary>
        public int BarcodeAlign { get; set; }

        // ---------- 文字 ----------
        public string FontFamilyName { get; set; }
        /// <summary>模板在录入区使用的业务字段名称。留空时显示通用的料号和 MO 号。</summary>
        public string PartNoCaption { get; set; }
        public string MoNoCaption { get; set; }
        /// <summary>0 = 抗锯齿，1 = 单色锐利（热敏是 1 位设备，抗锯齿的灰边会被丢点，字发浅）</summary>
        public int TextRenderMode { get; set; }
        /// <summary>
        /// 文字加粗点数：0 = 不加，1 = 向右补 1 点（推荐，细笔画由 1 点变 2 点），2 = 右下各补 1 点。
        /// 热敏机上小字号最容易发浅，补 1 点能把笔画从"半灰"变成实心。
        /// </summary>
        public int TextThickenDots { get; set; }

        public double HriFontSize { get; set; }
        public double HriBaselineMm { get; set; }
        public bool HriCentered { get; set; }
        public bool HriBold { get; set; }
        public double HriWidthScale { get; set; } = 1.0;
        public double HriHeightScale { get; set; } = 1.0;
        public double HriLetterSpacingPt { get; set; }

        public double PnFontSize { get; set; }
        public double PnBaselineMm { get; set; }
        public double PnLeftMm { get; set; }
        public bool PnBold { get; set; }
        public double PnWidthScale { get; set; } = 1.0;
        public double PnHeightScale { get; set; } = 1.0;
        public double PnLetterSpacingPt { get; set; }

        public double MoFontSize { get; set; }
        public double MoBaselineMm { get; set; }
        public double MoLeftMm { get; set; }
        public bool MoBold { get; set; }
        public double MoWidthScale { get; set; } = 1.0;
        public double MoHeightScale { get; set; } = 1.0;
        public double MoLetterSpacingPt { get; set; }

        // ---------- 生产日期（与 MO 同一行，右侧） ----------
        /// <summary>是否打印生产日期</summary>
        public bool ShowDate { get; set; }
        /// <summary>日期前的固定文字，如“生产日期:”；留空则只打日期</summary>
        public string DateLabelText { get; set; }
        /// <summary>日期显示格式（.NET 日期格式串）</summary>
        public string DateFormat { get; set; }
        /// <summary>日期用的字体，需支持中文（雅黑 / 黑体 / 宋体）</summary>
        public string DateFontFamilyName { get; set; }
        public double DateFontSize { get; set; }
        public double DateBaselineMm { get; set; }
        /// <summary>DateAlign=1 时生效的左边距</summary>
        public double DateLeftMm { get; set; }
        /// <summary>跟随 MO 时，与 MO 文本之间留的空隙</summary>
        public double DateGapMm { get; set; }
        /// <summary>0 = 紧跟 MO（默认，与样张一致），1 = 固定左边距，2 = 右对齐到条码右边</summary>
        public int DateAlign { get; set; }
        public bool DateBold { get; set; }
        public int DateThickenDots { get; set; } = -1;
        public double DateWidthScale { get; set; } = 1.0;
        public double DateHeightScale { get; set; } = 1.0;
        public double DateLetterSpacingPt { get; set; }

        /// <summary>HRI 字号自动缩到条码宽度以内（码值变长时不会溢出）</summary>
        public bool HriFitBarcode { get; set; }

        /// <summary>
        /// true（默认）= 按模板输出尺寸向驱动请求纸型，原尺寸打印，纸型不符或预检发现裁切时拦截。
        /// false = 使用所选队列的默认纸型：整版放不下时先按可打印区等比缩小，
        /// 缩小后仍无法完整输出或条码不满足渲染要求才拦截。界面上的「使用驱动默认纸型」勾选即 false。
        /// </summary>
        public bool UseProgramPaperSize { get; set; }

        /// <summary>以顺时针角度旋转整版打印输出，编辑坐标保持在原版面。</summary>
        [DefaultValue(0)]
        public int PrintRotationDegrees { get; set; }

        internal bool PrintSwapsAxes => PrintRotationDegrees == 90 || PrintRotationDegrees == 270;
        internal double PrintWidthMm => PrintSwapsAxes ? LabelHeightMm : PageWidthMm;
        internal double PrintHeightMm => PrintSwapsAxes ? PageWidthMm : LabelHeightMm;

        /// <summary>
        /// 纸张比版面大时，内容放在哪里（内容尺寸始终按毫米固定，绝不随纸张缩放）。
        /// 0 = 左上角（默认，与标签机一致），1 = 水平居中，2 = 水平垂直都居中。
        /// </summary>
        public int PageAlign { get; set; }

        /// <summary>
        /// 末版不足一版时（例如 2 拼只打 1 张），空位用上一张补齐，而不是留白。
        /// 默认 true：预览上是两个图案，打出来也必须是两个，不能只剩一个。
        /// 关掉则维持"空位留白"（exe 只打真实张数，但要浪费空白标签）。
        /// </summary>
        public bool FillLastPage { get; set; }

        public LabelSpec()
        {
            LabelWidthMm = 50.0;
            LabelHeightMm = 22.0;
            LabelsAcross = 2;
            ColumnGapMm = 0.0;
            OffsetXMm = 0.0;
            OffsetYMm = 0.0;
            PreviewDpi = 300;
            ShowFrame = false;

            BarcodeLeftMm = 5.0;
            BarcodeRightMarginMm = 2.0;
            BarcodeTopMm = 1.6;
            BarcodeHeightMm = 7.2;
            BarWidthDots = 0;
            QuietZoneModules = 10;
            BarcodeAlign = 0;

            FontFamilyName = "Arial Narrow";
            TextRenderMode = 1;      // 热敏是 1 位设备：默认单色锐利，抗锯齿会丢灰边变浅
            TextThickenDots = 1;     // 细笔画补 1 点，5~7pt 小字才不会发虚

            HriFontSize = 11.0;
            HriBaselineMm = 11.8;
            HriCentered = true;
            HriBold = false;
            HriFitBarcode = true;

            PnFontSize = 10.5;
            PnBaselineMm = 14.95;
            PnLeftMm = 5.0;
            PnBold = true;

            MoFontSize = 7.5;
            MoBaselineMm = 17.6;
            MoLeftMm = 5.0;
            MoBold = false;

            ShowDate = true;
            DateLabelText = "生产日期:";
            DateFormat = "yyyy-MM-dd";
            DateFontFamilyName = "Microsoft YaHei";
            DateFontSize = 6.0;
            DateBaselineMm = 17.6;
            DateLeftMm = 0.0;
            DateGapMm = 2.0;
            DateAlign = 0;
            DateBold = false;

            UseProgramPaperSize = true;
            PageAlign = 0;
            FillLastPage = true;
        }

        public LabelSpec Clone()
        {
            var copy = (LabelSpec)MemberwiseClone();
            if (AfterSalesQr != null) copy.AfterSalesQr = AfterSalesQr.Clone();
            if (GenericLayout != null) copy.GenericLayout = GenericLayout.Clone();
            return copy;
        }

        /// <summary>整版宽度 = 拼数 × 单张宽 + 间隙</summary>
        public double PageWidthMm
        {
            get
            {
                int n = Math.Max(1, LabelsAcross);
                return n * LabelWidthMm + (n - 1) * ColumnGapMm;
            }
        }

        private static bool ValidTextScale(double value)
        {
            return value >= 0.5 && value <= 2.0 && !double.IsNaN(value) && !double.IsInfinity(value);
        }

        private static bool ValidLetterSpacing(double value)
        {
            return value >= 0 && value <= 20 && !double.IsNaN(value) && !double.IsInfinity(value);
        }

        public string Validate()
        {
            if (!(LabelWidthMm > 0 && LabelHeightMm > 0) || double.IsInfinity(LabelWidthMm) || double.IsInfinity(LabelHeightMm))
                return "标签尺寸必须为大于 0 的有限数值。";
            if (LabelsAcross < 1 || LabelsAcross > 6) return "拼数只能是 1~6。";
            if (!(ColumnGapMm >= 0) || double.IsInfinity(ColumnGapMm)) return "列间距需为非负有限数值。";
            if (double.IsNaN(OffsetXMm) || double.IsInfinity(OffsetXMm) ||
                double.IsNaN(OffsetYMm) || double.IsInfinity(OffsetYMm) ||
                double.IsNaN(ColumnContentOffsetMm) || double.IsInfinity(ColumnContentOffsetMm))
                return "标签位置微调和列内偏移必须是有限数值。";
            if (PageAlign < 0 || PageAlign > 2) return "大纸摆放方式只能是 左上 / 水平居中 / 居中。";
            if (PrintRotationDegrees != 0 && PrintRotationDegrees != 90 &&
                PrintRotationDegrees != 180 && PrintRotationDegrees != 270)
                return "打印旋转角度只能是 0、90、180 或 270 度。";
            if (GenericLayout != null)
            {
                if (AfterSalesQr != null) return "同一模板不能同时指定通用布局和售后专用布局。";
                return GenericLayout.Validate(this);
            }
            double lastShift = (LabelsAcross - 1) * ColumnContentOffsetMm;
            double codeLeft = AfterSalesQr == null ? BarcodeLeftMm : AfterSalesQr.LeftMm;
            if (double.IsNaN(lastShift) || double.IsInfinity(lastShift) ||
                (lastShift != 0 && (codeLeft + Math.Min(0, lastShift) < 0 ||
                                    codeLeft + Math.Max(0, lastShift) >= LabelWidthMm)))
                return "列内偏移使条码起点超出单张标签。";
            if (PrintWidthMm > 104.5) return string.Format("打印宽 {0:F1}mm 超过打印机最大打印宽度 104mm。", PrintWidthMm);
            if (AfterSalesQr != null) return AfterSalesQr.Validate(this);
            if (!ValidTextScale(HriWidthScale) || !ValidTextScale(HriHeightScale) ||
                !ValidTextScale(PnWidthScale) || !ValidTextScale(PnHeightScale) ||
                !ValidTextScale(MoWidthScale) || !ValidTextScale(MoHeightScale) ||
                !ValidTextScale(DateWidthScale) || !ValidTextScale(DateHeightScale))
                return "文字横向和纵向缩放只能是 0.50～2.00。";
            if (!ValidLetterSpacing(HriLetterSpacingPt) || !ValidLetterSpacing(PnLetterSpacingPt) ||
                !ValidLetterSpacing(MoLetterSpacingPt) || !ValidLetterSpacing(DateLetterSpacingPt))
                return "文字字间距只能是 0～20pt。";
            if (BarcodeHeightMm <= 0) return "条码高度必须大于 0。";
            if (BarcodeLeftMm + BarcodeRightMarginMm >= LabelWidthMm) return "条码左右边距之和已超过单张标签宽度。";
            if (BarWidthDots < 0) return "条宽不能为负数。";
            if (TextThickenDots < 0 || TextThickenDots > 3) return "文字加粗点数只能是 0~3。";
            if (ShowDate)
            {
                if (DateThickenDots < -1 || DateThickenDots > 3) return "生产日期补点数应为 -1 到 3。";
                if (DateFontSize <= 0) return "生产日期字号必须大于 0。";
                if (DateBaselineMm > LabelHeightMm) return string.Format("生产日期基线 {0:F1}mm 超出标签高度 {1:F1}mm。", DateBaselineMm, LabelHeightMm);
                if (DateAlign == 1 && DateLeftMm < 0) return "生产日期左边距不能为负。";
            }
            return null;
        }

        public static LabelSpec Load(string path, bool catalog = false)
        {
            var document = new XmlDocument { XmlResolver = null, PreserveWhitespace = true };
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
            using (var reader = XmlReader.Create(fs, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null,
                MaxCharactersInDocument = catalog ? 16L * 1024 * 1024 : 0 }))
            {
                if (fs.Length > 16L * 1024 * 1024) throw new InvalidDataException("模板超过 16 MiB，请减小内嵌图片。");
                if (catalog) TemplateCatalog.VerifyOpenedFile(fs, path);
                document.Load(reader);
            }
            var root = document.DocumentElement;
            if (catalog && (root?.Name != "LabelSpec" || root.NamespaceURI.Length != 0 ||
                root["LabelWidthMm"] == null || root["LabelHeightMm"] == null))
                throw new InvalidDataException("template 中的 XML 必须是带标签宽高的 LabelSpec 模板。");
            var layoutNode = root?["GenericLayout"];
            if (layoutNode != null)
            {
                int version;
                if (layoutNode.HasAttribute("FormatVersion") && (!int.TryParse(layoutNode.GetAttribute("FormatVersion"), out version) || version < 1 || version > 4))
                    throw new InvalidDataException("该模板格式需要更新的 bearlp，请更新程序后打开。");
                var minimum = layoutNode.GetAttribute("MinimumEngineVersion");
                Version required;
                if (!string.IsNullOrEmpty(minimum) && (!Version.TryParse(minimum, out required) || required > new Version(Program.PackageVersion)))
                    throw new InvalidDataException("模板要求引擎 " + minimum + "，请更新 bearlp。");
            }
            var events = new XmlDeserializationEvents();
            if (root?["GenericLayout"] != null)
            {
                // 生产标签不能在忽略未支持元素后继续出纸。旧版固定布局沿用原来的宽松读取。
                foreach (XmlElement obj in root["GenericLayout"].GetElementsByTagName("Object"))
                    if (!obj.HasAttribute("Type")) throw new InvalidDataException("通用模板对象缺少 Type：" + obj.GetAttribute("Id"));
                events.OnUnknownNode = (sender, e) =>
                {
                    if (e.NodeType == XmlNodeType.Element || e.NodeType == XmlNodeType.Attribute || !string.IsNullOrWhiteSpace(e.Text))
                        throw new InvalidDataException("通用模板包含不支持的元素或属性：" + e.Name);
                };
            }
            LabelSpec spec;
            using (var reader = new XmlNodeReader(document))
            {
                try { spec = (LabelSpec)new XmlSerializer(typeof(LabelSpec)).Deserialize(reader, events); }
                catch (InvalidOperationException ex)
                {
                    throw new InvalidDataException("模板 XML 无效：" + ex.GetBaseException().Message, ex);
                }
            }

            // 旧配置（v1.4 之前）没有 TextThickenDots，当时的默认是"抗锯齿"，
            // 热敏机会把灰边丢点导致字发浅。这里自动切到新的默认，免得"升级了还是浅"。
            if (root["TextThickenDots"] == null)
            {
                spec.TextRenderMode = 1;
                spec.TextThickenDots = 1;
            }
            return spec;
        }

        public void Save(string path) { Save(path, true); }

        internal void Save(string path, bool overwrite)
        {
            GenericLayout?.StampCapabilities();
            string full = Path.GetFullPath(path);
            if (string.Equals(Path.GetExtension(full), ".btw", StringComparison.OrdinalIgnoreCase))
                throw new IOException("不能将 XML 保存到 BarTender 原件，请另存为 .xml。");
            string dir = Path.GetDirectoryName(full);
            Directory.CreateDirectory(dir);
            string pending = Path.Combine(dir, ".bearlp-" + Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                using (var fs = new FileStream(pending, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    new XmlSerializer(typeof(LabelSpec)).Serialize(fs, this);
                    if (fs.Length > 16L * 1024 * 1024) throw new InvalidDataException("模板超过 16 MiB，请减小内嵌图片。");
                    fs.Flush(true);
                }
                if (overwrite && File.Exists(full)) File.Replace(pending, full, null);
                else File.Move(pending, full);
            }
            finally { if (File.Exists(pending)) File.Delete(pending); }
        }

        public static string DefaultSettingsPath
        {
            get
            {
                return BrandCompatibility.DefaultSettingsPath(AppDomain.CurrentDomain.BaseDirectory);
            }
        }
    }

    /// <summary>一张标签上的可变字段。</summary>
    public class LabelData
    {
        internal DateTime JobDate { get; set; } = DateTime.Today;
        [XmlIgnore] public Dictionary<string, string> Fields { get; set; } = new Dictionary<string, string>(StringComparer.Ordinal);
        internal HashSet<string> PreviewSampleFields { get; set; }
        internal bool IsFactoryCompatibility { get; set; }
        internal string FactoryCodeField { get; set; }
        public string QrContent { get; set; }
        public string CustomerSku { get; set; }
        public string CustomerCode { get; set; }
        internal bool IsPadding { get; private set; }

        public void ValidateAfterSales()
        {
            if (string.IsNullOrWhiteSpace(QrContent)) throw new InvalidOperationException("请填写售后二维码内容。");
            if (string.IsNullOrWhiteSpace(CustomerSku)) throw new InvalidOperationException("请填写客户 SKU。");
            if (string.IsNullOrWhiteSpace(CustomerCode)) throw new InvalidOperationException("请填写客户 SN。");
            if (CustomerSku.IndexOfAny(new[] { '\r', '\n', '\t' }) >= 0 ||
                CustomerCode.IndexOfAny(new[] { '\r', '\n', '\t' }) >= 0)
                throw new InvalidOperationException("SKU 和 SN 只能使用单行文本。");
        }
        /// <summary>条码内容 / HRI 文本（同一字符串）</summary>
        public string Code { get; set; }
        /// <summary>料号，如 3120909618</summary>
        public string PartNo { get; set; }
        /// <summary>制造订单号，如 MO603236-1</summary>
        public string MoNo { get; set; }
        /// <summary>生产日期，统一按 yyyy-MM-dd 存放，显示格式由 LabelSpec.DateFormat 决定</summary>
        public string ProductionDate { get; set; }

        public LabelData()
        {
            Code = "3911013500222FNVQ100487";
            PartNo = "3120909618";
            MoNo = "MO603236-1";
            ProductionDate = DateTime.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }

        public LabelData Clone()
        {
            var copy = (LabelData)MemberwiseClone();
            if (Fields != null) copy.Fields = new Dictionary<string, string>(Fields, Fields.Comparer);
            return copy;
        }

        /// <summary>末版补位用的空标签（什么都不打）。</summary>
        public static LabelData Empty()
        {
            return new LabelData { Code = "", PartNo = "", MoNo = "", ProductionDate = "", IsPadding = true };
        }

        /// <summary>把用户输入的日期（2026-10-14 / 2026/10/14 / 20261014 / 2026年10月14日）规整成 yyyy-MM-dd。</summary>
        public static string NormalizeDate(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return string.Empty;
            string s = text.Trim();
            string[] formats = { "yyyy-MM-dd", "yyyy-M-d", "yyyy/MM/dd", "yyyy/M/d",
                                 "yyyyMMdd", "yyyy.MM.dd", "yyyy.M.d", "yyyy年M月d日", "yyyy年MM月dd日" };
            DateTime dt;
            if (DateTime.TryParseExact(s, formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out dt))
                return dt.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            if (DateTime.TryParse(s, CultureInfo.CurrentCulture, DateTimeStyles.None, out dt))
                return dt.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            return s;   // 认不出来就原样输出，避免吞掉用户输入
        }

        /// <summary>
        /// 尾部数字流水号递增：保持前缀与位数不变，如 ...CMQ101141 +1 → ...CMQ101142
        /// </summary>
        public static string IncrementTail(string code, int step)
        {
            if (string.IsNullOrEmpty(code) || step == 0) return code;
            int i = code.Length;
            while (i > 0 && code[i - 1] >= '0' && code[i - 1] <= '9') i--;
            if (i == code.Length) return code;              // 末尾没有数字，无法递增

            string prefix = code.Substring(0, i);
            string digits = code.Substring(i);
            long value;
            if (long.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out value))
            {
                long next = value + step;
                string s = next.ToString(CultureInfo.InvariantCulture);
                if (s.Length < digits.Length) s = s.PadLeft(digits.Length, '0');
                return prefix + s;
            }

            // 超长数字：逐位手算加法
            char[] buf = digits.ToCharArray();
            int carry = step;
            for (int k = buf.Length - 1; k >= 0 && carry != 0; k--)
            {
                int sum = (buf[k] - '0') + Math.Abs(carry);
                buf[k] = (char)('0' + sum % 10);
                carry = sum / 10;
            }
            return prefix + new string(buf);
        }

        public string Dump()
        {
            return string.Format("Code={0}; PartNo={1}; MoNo={2}; 生产日期={3}", Code, PartNo, MoNo, ProductionDate);
        }
    }
}
