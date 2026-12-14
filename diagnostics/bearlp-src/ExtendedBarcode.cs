using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;

namespace bearlp
{
    public enum ExtendedBarcodeKind { Code39, Ean8, UpcA, Itf14, Gs1128, DataMatrix, Gs1DataMatrix }

    public sealed class ExtendedBarcodeSymbol
    {
        private readonly bool[,] modules;
        public bool[,] Modules { get { return (bool[,])modules.Clone(); } }
        public int WidthModules { get { return modules.GetLength(1); } }
        public int HeightModules { get { return modules.GetLength(0); } }
        public string NormalizedValue { get; private set; }
        public string HumanReadable { get; private set; }
        public int QuietZoneModulesX { get; private set; }
        public int QuietZoneModulesY { get; private set; }
        public bool IsMatrix { get; private set; }
        public bool BearerFrame { get; private set; }
        internal bool Dark(int x, int y) { return modules[y, x]; }
        internal ExtendedBarcodeSymbol(bool[,] matrix, string normalized, string human, int qx, int qy, bool isMatrix, bool bearer)
        { modules = matrix; NormalizedValue = normalized; HumanReadable = human; QuietZoneModulesX = qx; QuietZoneModulesY = qy; IsMatrix = isMatrix; BearerFrame = bearer; }
    }

    /// <summary>Additional formats only. Existing Code128/QR/EAN13 pixels are unchanged.</summary>
    public static class ExtendedBarcode
    {
        private static readonly object Gate = new object();
        private static readonly Dictionary<string, ExtendedBarcodeSymbol> Cache = new Dictionary<string, ExtendedBarcodeSymbol>(StringComparer.Ordinal);
        private static readonly Queue<string> CacheOrder = new Queue<string>();
        private const string Code39Alphabet = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ-. $/+%";
        public static string SampleFor(ExtendedBarcodeKind kind)
        {
            switch (kind) {
                case ExtendedBarcodeKind.Code39: return "TEST-001";
                case ExtendedBarcodeKind.Ean8: return "96385074";
                case ExtendedBarcodeKind.UpcA: return "012345678905";
                case ExtendedBarcodeKind.Itf14: return "10012345000017";
                case ExtendedBarcodeKind.Gs1128:
                case ExtendedBarcodeKind.Gs1DataMatrix: return "(01)04006381333931(17)271231(10)LOT01";
                case ExtendedBarcodeKind.DataMatrix: return "DM000123";
                default: throw new ArgumentOutOfRangeException(nameof(kind));
            }
        }
        public static void Validate(ExtendedBarcodeKind kind, string value) { Encode(kind, value); }
        public static ExtendedBarcodeSymbol Encode(ExtendedBarcodeKind kind, string value)
        {
            if (!Enum.IsDefined(typeof(ExtendedBarcodeKind), kind)) throw new ArgumentException("未支持的扩展码制。");
            if (string.IsNullOrEmpty(value) || value.Length > 1024) throw new ArgumentException("条码内容需要1～1024个字符。");
            string normalized = value, human = value;
            switch (kind) {
                case ExtendedBarcodeKind.Code39:
                    if (value.Length > 80 || value.Any(c => Code39Alphabet.IndexOf(c) < 0)) throw new ArgumentException("Code 39最多80字符，仅支持大写字母、数字、空格及 - . $ / + %；不会自动更改大小写。");
                    break;
                case ExtendedBarcodeKind.Ean8: normalized = NormalizeDigits(value, 8, "EAN-8"); human = normalized; break;
                case ExtendedBarcodeKind.UpcA: normalized = NormalizeDigits(value, 12, "UPC-A"); human = normalized; break;
                case ExtendedBarcodeKind.Itf14: normalized = NormalizeDigits(value, 14, "ITF-14"); human = normalized; break;
                case ExtendedBarcodeKind.Gs1128:
                case ExtendedBarcodeKind.Gs1DataMatrix:
                    var gs = Gs1BarcodeData.Parse(value); normalized = gs.EncodedData; human = gs.HumanReadable;
                    if (kind == ExtendedBarcodeKind.Gs1128 && normalized.Length > 80) throw new ArgumentException("首版GS1-128编码内容最多80字符（含AI及分隔符），请减少元素或使用GS1 DataMatrix。");
                    break;
                case ExtendedBarcodeKind.DataMatrix:
                    if (value.Any(c => char.IsControl(c))) throw new ArgumentException("普通Data Matrix不接受控制字符。");
                    try { if (new UTF8Encoding(false, true).GetByteCount(value) > 1200) throw new ArgumentException("普通Data Matrix首版最多1200个UTF-8字节，请缩短内容。"); }
                    catch (EncoderFallbackException) { throw new ArgumentException("Data Matrix含无效Unicode字符，请检查输入。"); }
                    break;
            }
            string key = ((int)kind).ToString(CultureInfo.InvariantCulture) + ":" + value;
            lock (Gate) {
                ExtendedBarcodeSymbol cached; if (Cache.TryGetValue(key, out cached)) return cached;
                BarcodeLibrary.EnsureLoaded();
                var symbol = EncodeCore(kind, normalized, human);
                Cache.Add(key, symbol); CacheOrder.Enqueue(key);
                while (CacheOrder.Count > 128) Cache.Remove(CacheOrder.Dequeue());
                return symbol;
            }
        }
        private static string NormalizeDigits(string value, int length, string name)
        {
            if ((value.Length != length - 1 && value.Length != length) || value.Any(c => c < '0' || c > '9'))
                throw new ArgumentException(name + "需要" + (length - 1) + "或" + length + "位数字，保留前导零。");
            if (value.Length == length - 1) return value + Gs1BarcodeData.CalculateCheckDigit(value);
            Gs1BarcodeData.ValidateCheckDigit(value, name); return value;
        }

        // Public entry point loads the embedded dependency before this method is JITted.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static ExtendedBarcodeSymbol EncodeCore(ExtendedBarcodeKind kind, string normalized, string human)
        {
            var hints = new Dictionary<ZXing.EncodeHintType, object> { { ZXing.EncodeHintType.MARGIN, 0 } };
            bool matrix = kind == ExtendedBarcodeKind.DataMatrix || kind == ExtendedBarcodeKind.Gs1DataMatrix;
            bool[,] modules;
            if (kind == ExtendedBarcodeKind.Gs1DataMatrix) {
                modules = EncodeGs1DataMatrix(normalized);
            } else if (matrix) {
                hints[ZXing.EncodeHintType.DATA_MATRIX_SHAPE] = ZXing.Datamatrix.Encoder.SymbolShapeHint.FORCE_SQUARE;
                // Classic UTF8+ECI handles Unicode scalar values including surrogate pairs.
                hints[ZXing.EncodeHintType.DATA_MATRIX_COMPACT] = false;
                hints[ZXing.EncodeHintType.CHARACTER_SET] = "UTF-8";
                var bits = new ZXing.Datamatrix.DataMatrixWriter().encode(normalized, ZXing.BarcodeFormat.DATA_MATRIX, 0, 0, hints);
                // The pinned library's 144x144 symbols fail independent decoding.
                // Never emit that unsupported boundary, even if a future input compacts poorly.
                if (bits.Width > 132 || bits.Height > 132) throw new ArgumentException("普通Data Matrix首版最多1200个UTF-8字节且最多132×132模块，请缩短内容。");
                modules = new bool[bits.Height, bits.Width];
                for (int y = 0; y < bits.Height; y++) for (int x = 0; x < bits.Width; x++) modules[y, x] = bits[x, y];
            } else {
                bool[] bits;
                switch (kind) {
                    case ExtendedBarcodeKind.Code39: bits = new ZXing.OneD.Code39Writer().encode(normalized); break;
                    case ExtendedBarcodeKind.Ean8: bits = new ZXing.OneD.EAN8Writer().encode(normalized); break;
                    case ExtendedBarcodeKind.UpcA: bits = new ZXing.OneD.EAN13Writer().encode("0" + normalized); break;
                    case ExtendedBarcodeKind.Itf14: bits = new ZXing.OneD.ITFWriter().encode(normalized); break;
                    case ExtendedBarcodeKind.Gs1128:
                        hints[ZXing.EncodeHintType.GS1_FORMAT] = true;
                        bits = new ZXing.OneD.Code128Writer().encode(normalized.Replace((char)29, (char)241), hints); break;
                    default: throw new ArgumentOutOfRangeException(nameof(kind));
                }
                modules = new bool[1, bits.Length]; for (int x = 0; x < bits.Length; x++) modules[0, x] = bits[x];
            }
            return new ExtendedBarcodeSymbol(modules, normalized, human, matrix ? 1 : kind == ExtendedBarcodeKind.Ean8 ? 7 : 10,
                matrix ? 1 : 0, matrix, kind == ExtendedBarcodeKind.Itf14);
        }

        // A deliberately small ASCII encodation layer for the supported GS1 character
        // subset. ZXing's minimal C40 path in 0.16.11 corrupts some embedded FNC1s;
        // use explicit FNC1 codewords and its established ECC200/placement primitives.
        // Padding and finder borders follow ZXing.Net's Apache-2.0 DataMatrix writer.
        private static bool[,] EncodeGs1DataMatrix(string normalized)
        {
            var words = new StringBuilder(); words.Append((char)232);
            for (int i = 0; i < normalized.Length; i++) {
                char c = normalized[i];
                if (c == 29) words.Append((char)232);
                else if (c >= '0' && c <= '9' && i + 1 < normalized.Length && normalized[i + 1] >= '0' && normalized[i + 1] <= '9')
                    words.Append((char)(130 + (c - '0') * 10 + normalized[++i] - '0'));
                else if (c < 128) words.Append((char)(c + 1));
                else throw new ArgumentException("GS1 DataMatrix仅接受已验证的GS1 ASCII数据。");
            }
            var info = ZXing.Datamatrix.Encoder.SymbolInfo.lookup(words.Length, ZXing.Datamatrix.Encoder.SymbolShapeHint.FORCE_SQUARE);
            int capacity = 0;
            for (int block = 1; block <= info.getInterleavedBlockCount(); block++) capacity += info.getDataLengthForInterleavedBlock(block);
            if (words.Length < capacity) words.Append((char)129);
            while (words.Length < capacity) {
                int pad = 129 + (149 * (words.Length + 1) % 253) + 1;
                words.Append((char)(pad <= 254 ? pad : pad - 254));
            }
            string ecc = ZXing.Datamatrix.Encoder.ErrorCorrection.encodeECC200(words.ToString(), info);
            var placement = new ZXing.Datamatrix.Encoder.DefaultPlacement(ecc, info.getSymbolDataWidth(), info.getSymbolDataHeight());
            placement.place();
            var result = new bool[info.getSymbolHeight(), info.getSymbolWidth()];
            for (int ry = 0; ry < info.getSymbolDataHeight() / info.matrixHeight; ry++) {
                for (int rx = 0; rx < info.getSymbolDataWidth() / info.matrixWidth; rx++) {
                    int left = rx * (info.matrixWidth + 2), top = ry * (info.matrixHeight + 2);
                    for (int x = 0; x < info.matrixWidth + 2; x++) {
                        result[top, left + x] = x % 2 == 0;
                        result[top + info.matrixHeight + 1, left + x] = true;
                    }
                    for (int y = 0; y < info.matrixHeight; y++) {
                        result[top + 1 + y, left] = true;
                        result[top + 1 + y, left + info.matrixWidth + 1] = y % 2 == 0;
                        for (int x = 0; x < info.matrixWidth; x++)
                            result[top + 1 + y, left + 1 + x] = placement.getBit(rx * info.matrixWidth + x, ry * info.matrixHeight + y);
                    }
                }
            }
            return result;
        }

        public static RectangleF Draw(Graphics graphics, ExtendedBarcodeKind kind, string value, Rectangle box,
            Brush ink, bool showCaption, double fontSizePt, out RectangleF quiet, out RectangleF inkBars)
        {
            if (graphics == null || ink == null) throw new ArgumentNullException(graphics == null ? nameof(graphics) : nameof(ink));
            var symbol = Encode(kind, value);
            if (box.Width < 1 || box.Height < 1) throw new InvalidOperationException("条码对象需要有效的打印点尺寸。");
            if (showCaption && (!(fontSizePt > 0) || fontSizePt > 1000)) throw new InvalidOperationException("条码明文字号无效。");
            if (symbol.IsMatrix && showCaption) throw new InvalidOperationException("Data Matrix不使用内置明文，请添加独立文字对象。");
            int bearer = symbol.BearerFrame ? 5 : 0;
            int across = checked(symbol.WidthModules + 2 * symbol.QuietZoneModulesX + 2 * bearer);
            int sx = box.Width / across;
            double localDpiX, localDpiY;
            using (var transform = graphics.Transform) {
                var axis = transform.Elements;
                // World X maps to device (M11,M12), world Y to (M21,M22).
                // Measure each transformed unit in physical inches; this also handles
                // a rotated object inside a rotated output page without double swapping.
                double xInches = Math.Sqrt(Math.Pow(axis[0] / graphics.DpiX, 2) + Math.Pow(axis[1] / graphics.DpiY, 2));
                double yInches = Math.Sqrt(Math.Pow(axis[2] / graphics.DpiX, 2) + Math.Pow(axis[3] / graphics.DpiY, 2));
                if (!(xInches > 0) || !(yInches > 0) || double.IsInfinity(xInches) || double.IsInfinity(yInches))
                    throw new InvalidOperationException("条码输出变换的物理轴无效。");
                localDpiX = 1 / xInches; localDpiY = 1 / yInches;
            }
            Font font = null; int captionHeight = 0; SizeF captionSize = SizeF.Empty;
            try {
                if (showCaption) {
                    using (var initial = new Font("Arial", (float)fontSizePt, FontStyle.Regular, GraphicsUnit.Point)) {
                        captionSize = graphics.MeasureString(symbol.HumanReadable, initial, int.MaxValue, StringFormat.GenericTypographic);
                        double size = Math.Min(fontSizePt, fontSizePt * (box.Width - 2.0) / Math.Max(1, captionSize.Width));
                        if (size < 2) throw new InvalidOperationException("码下明文装不进对象，请加宽对象或关闭内置明文。");
                        font = new Font("Arial", (float)size, FontStyle.Regular, GraphicsUnit.Point);
                    }
                    captionSize = graphics.MeasureString(symbol.HumanReadable, font, int.MaxValue, StringFormat.GenericTypographic);
                    captionHeight = checked((int)Math.Ceiling(captionSize.Height) + 2);
                }
                if (sx < (symbol.IsMatrix ? 2 : 1)) throw new InvalidOperationException("条码过窄，当前分辨率下模块不足" + (symbol.IsMatrix ? "2" : "1") + "个打印点，请加宽对象或提高输出DPI。");
                int sy = symbol.IsMatrix ? (box.Height - captionHeight) / (symbol.HeightModules + 2 * symbol.QuietZoneModulesY) : 1;
                if (symbol.IsMatrix) {
                    // Keep modules physically square, while each device axis uses whole dots.
                    double moduleInches = Math.Min(sx / localDpiX, sy / localDpiY);
                    sx = Math.Min(sx, (int)Math.Round(moduleInches * localDpiX));
                    sy = Math.Min(sy, (int)Math.Round(moduleInches * localDpiY));
                }
                if (symbol.IsMatrix && sx < 2) throw new InvalidOperationException("Data Matrix过窄，当前分辨率下模块不足2个打印点。");
                if (symbol.IsMatrix && sy < 2) throw new InvalidOperationException("Data Matrix过矮，当前分辨率下模块不足2个打印点。");
                int bearerHeight = bearer == 0 ? 0 : (int)Math.Ceiling(bearer * sx * localDpiY / localDpiX);
                int usedWidth = across * sx;
                int usedHeight = symbol.IsMatrix ? (symbol.HeightModules + 2 * symbol.QuietZoneModulesY) * sy : box.Height - captionHeight;
                if (!symbol.IsMatrix && usedHeight - 2 * bearerHeight < 1) throw new InvalidOperationException("条码高度不足，无法容纳条纹和ITF-14承载边框。");
                int left = box.Left + (box.Width - usedWidth) / 2;
                int top = box.Top + (symbol.IsMatrix ? (box.Height - usedHeight) / 2 : 0);
                quiet = new Rectangle(left, top, usedWidth, usedHeight);
                int barLeft = left + (symbol.QuietZoneModulesX + bearer) * sx;
                int barTop = top + (symbol.IsMatrix ? symbol.QuietZoneModulesY * sy : bearerHeight);
                int barHeight = symbol.IsMatrix ? symbol.HeightModules * sy : usedHeight - 2 * bearerHeight;
                inkBars = new Rectangle(barLeft, barTop, symbol.WidthModules * sx, barHeight);
                var smoothing = graphics.SmoothingMode; var interpolation = graphics.InterpolationMode;
                try {
                    graphics.SmoothingMode = SmoothingMode.None; graphics.InterpolationMode = InterpolationMode.NearestNeighbor;
                    for (int y = 0; y < symbol.HeightModules; y++) {
                        for (int x = 0; x < symbol.WidthModules;) {
                            if (!symbol.Dark(x, y)) { x++; continue; }
                            int start = x++; while (x < symbol.WidthModules && symbol.Dark(x, y)) x++;
                            graphics.FillRectangle(ink, barLeft + start * sx, barTop + (symbol.IsMatrix ? y * sy : 0), (x - start) * sx, symbol.IsMatrix ? sy : barHeight);
                        }
                    }
                    if (bearer > 0) {
                        int thickness = bearer * sx;
                        graphics.FillRectangle(ink, left, top, usedWidth, bearerHeight); graphics.FillRectangle(ink, left, top + usedHeight - bearerHeight, usedWidth, bearerHeight);
                        graphics.FillRectangle(ink, left, top + bearerHeight, thickness, usedHeight - 2 * bearerHeight); graphics.FillRectangle(ink, left + usedWidth - thickness, top + bearerHeight, thickness, usedHeight - 2 * bearerHeight);
                    }
                } finally { graphics.SmoothingMode = smoothing; graphics.InterpolationMode = interpolation; }
                RectangleF bounds = symbol.BearerFrame ? quiet : inkBars;
                if (font != null) {
                    float textLeft = box.Left + (box.Width - captionSize.Width) / 2;
                    var caption = new RectangleF(textLeft, top + usedHeight + 2, captionSize.Width, captionSize.Height);
                    graphics.DrawString(symbol.HumanReadable, font, ink, caption.Location, StringFormat.GenericTypographic);
                    bounds = RectangleF.Union(bounds, caption);
                }
                return bounds;
            } finally { if (font != null) font.Dispose(); }
        }
    }
}
