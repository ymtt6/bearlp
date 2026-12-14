using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;

namespace bearlp
{
    /// <summary>Frozen output-only correction in final paper coordinates; never changes template data.</summary>
    public sealed class PrinterCalibrationSnapshot
    {
        public string QueueName { get; private set; }
        public string DeviceFingerprint { get; private set; }
        public string ProfileId { get; private set; }
        public double OutputWidthMm { get; private set; }
        public double OutputHeightMm { get; private set; }
        public double DriverPaperWidthMm { get; private set; }
        public double DriverPaperHeightMm { get; private set; }
        public bool? DriverLandscape { get; private set; }
        public int DpiX { get; private set; }
        public int DpiY { get; private set; }
        public double OffsetXMm { get; private set; }
        public double OffsetYMm { get; private set; }
        public int PixelX { get; private set; }
        public int PixelY { get; private set; }
        public bool HasOffset { get { return PixelX != 0 || PixelY != 0; } }
        public string Summary { get { return string.Format(CultureInfo.InvariantCulture,
            "纸面校准 X {0:+0.###;-0.###;0} mm / Y {1:+0.###;-0.###;0} mm（{2:+0;-0;0}/{3:+0;-0;0} 点，{4}×{5} DPI）",
            OffsetXMm, OffsetYMm, PixelX, PixelY, DpiX, DpiY); } }

        private PrinterCalibrationSnapshot() { }
        public static PrinterCalibrationSnapshot Create(string queueName, string deviceFingerprint,
            double outputWidthMm, double outputHeightMm, int dpiX, int dpiY,
            double offsetXMm, double offsetYMm, string profileId = null,
            double driverPaperWidthMm = 0, double driverPaperHeightMm = 0, bool? driverLandscape = null)
        {
            if (string.IsNullOrWhiteSpace(queueName) || queueName.Length > 1024 || queueName.Any(char.IsControl))
                throw new ArgumentException("请确认校准绑定的打印队列。", nameof(queueName));
            if (string.IsNullOrWhiteSpace(deviceFingerprint) || deviceFingerprint.Length > 256 || deviceFingerprint.Any(char.IsControl))
                throw new ArgumentException("设备身份未确认，请刷新设备后重新校准。", nameof(deviceFingerprint));
            PrinterCalibration.CheckDimensions(outputWidthMm, outputHeightMm);
            PrinterCalibration.CheckDpi(dpiX, dpiY);
            PrinterCalibration.CheckOffset(offsetXMm); PrinterCalibration.CheckOffset(offsetYMm);
            if (driverPaperWidthMm != 0 || driverPaperHeightMm != 0) PrinterCalibration.CheckDimensions(driverPaperWidthMm, driverPaperHeightMm);
            if (profileId != null && (profileId.Length > 256 || profileId.Any(char.IsControl))) throw new ArgumentException("校准档案标识无效。", nameof(profileId));
            return new PrinterCalibrationSnapshot {
                QueueName = queueName, DeviceFingerprint = deviceFingerprint, ProfileId = profileId ?? "",
                OutputWidthMm = outputWidthMm, OutputHeightMm = outputHeightMm, DpiX = dpiX, DpiY = dpiY,
                DriverPaperWidthMm = driverPaperWidthMm, DriverPaperHeightMm = driverPaperHeightMm,
                DriverLandscape = driverLandscape,
                OffsetXMm = offsetXMm, OffsetYMm = offsetYMm,
                PixelX = PrinterCalibration.MmToDots(offsetXMm, dpiX), PixelY = PrinterCalibration.MmToDots(offsetYMm, dpiY)
            };
        }

        public void ApplyToGraphics(Graphics graphics)
        {
            if (graphics == null) throw new ArgumentNullException(nameof(graphics));
            if (!HasOffset) return;
            if (graphics.PageUnit != GraphicsUnit.Pixel || Math.Abs(graphics.PageScale - 1) > 0.00001)
                throw new InvalidOperationException("校准输出必须使用实际打印点坐标。");
            if (Math.Abs(graphics.DpiX - DpiX) > 1 || Math.Abs(graphics.DpiY - DpiY) > 1)
                throw new InvalidOperationException("实际输出 DPI 已改变，请重新预检并校准。");
            // Append makes the shift a paper-space translation even when the caller
            // already has content rotation or scale in its graphics transform.
            graphics.TranslateTransform(PixelX, PixelY, MatrixOrder.Append);
        }
    }

    public sealed class PrinterCalibrationCard
    {
        private readonly LabelSpec spec;
        private readonly List<LabelData> labels;
        internal PrinterCalibrationCard(LabelSpec template, LabelData data) { spec = template.Clone(); labels = new List<LabelData> { data.Clone() }; }
        public LabelSpec CloneSpec() { return spec.Clone(); }
        public List<LabelData> CloneLabels() { return labels.Select(d => d.Clone()).ToList(); }
    }

    public static class PrinterCalibration
    {
        public const double MaximumOffsetMm = 10;
        public const long MaximumPagePixels = 32000000;
        public const double PaperToleranceMm = 0.3;

        internal static bool Finite(double value) { return !double.IsNaN(value) && !double.IsInfinity(value); }
        internal static void CheckDimensions(double width, double height)
        {
            if (!Finite(width) || !Finite(height) || width <= 0 || height <= 0 || width > 2000 || height > 2000)
                throw new ArgumentOutOfRangeException("width", "校准纸型尺寸须为大于 0 且不超过 2000 mm 的有限数值。");
        }
        internal static void CheckDpi(int x, int y)
        {
            if (x < 36 || y < 36 || x > 2400 || y > 2400) throw new ArgumentOutOfRangeException("dpi", "校准需要确认 36～2400 DPI 的实际输出分辨率。");
        }
        internal static void CheckOffset(double value)
        {
            if (!Finite(value) || Math.Abs(value) > MaximumOffsetMm)
                throw new ArgumentOutOfRangeException("offset", "校准修正须为 -10～10 mm 的有限数值。");
        }
        public static int MmToDots(double mm, int dpi)
        {
            CheckOffset(mm); CheckDpi(dpi, dpi);
            double dots = mm / 25.4 * dpi;
            double half = Math.Round(dots * 2) / 2;
            if (Math.Abs(dots - half) < 1e-10) dots = half;
            return checked((int)Math.Round(dots, MidpointRounding.AwayFromZero));
        }
        public static double CorrectOffset(double previousCorrectionMm, double observedErrorMm)
        {
            CheckOffset(previousCorrectionMm);
            if (!Finite(observedErrorMm)) throw new ArgumentOutOfRangeException(nameof(observedErrorMm), "观察偏差必须为有限毫米数值。");
            double corrected = previousCorrectionMm - observedErrorMm; CheckOffset(corrected); return corrected;
        }

        public static void ValidateMatch(PrinterCalibrationSnapshot snapshot, string queueName, string deviceFingerprint,
            double outputWidthMm, double outputHeightMm, int dpiX, int dpiY)
        {
            if (snapshot == null) return;
            CheckDimensions(outputWidthMm, outputHeightMm); CheckDpi(dpiX, dpiY);
            if (!string.Equals(snapshot.QueueName, queueName, StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(snapshot.DeviceFingerprint, deviceFingerprint, StringComparison.Ordinal) ||
                Math.Abs(snapshot.OutputWidthMm - outputWidthMm) > PaperToleranceMm ||
                Math.Abs(snapshot.OutputHeightMm - outputHeightMm) > PaperToleranceMm || snapshot.DpiX != dpiX || snapshot.DpiY != dpiY)
                throw new InvalidOperationException("校准档案与当前队列、设备、纸型或 DPI 不一致；请到打印机中心重新核对后再打印。");
        }

        public static void ValidateDriverPaper(PrinterCalibrationSnapshot snapshot, double actualWidthMm, double actualHeightMm,
            bool? actualLandscape = null)
        {
            if (snapshot == null) return;
            if (snapshot.DriverLandscape.HasValue && (!actualLandscape.HasValue || snapshot.DriverLandscape.Value != actualLandscape.Value))
                throw new InvalidOperationException("驱动纸张方向与校准时不同或未能确认；请重新核对方向，尚未提交打印。");
            if (snapshot.DriverPaperWidthMm == 0 && snapshot.DriverPaperHeightMm == 0) return;
            if (!Finite(actualWidthMm) || !Finite(actualHeightMm) || actualWidthMm <= 0 || actualHeightMm <= 0 ||
                Math.Abs(snapshot.DriverPaperWidthMm - actualWidthMm) > PaperToleranceMm ||
                Math.Abs(snapshot.DriverPaperHeightMm - actualHeightMm) > PaperToleranceMm)
                throw new InvalidOperationException("驱动实际纸型与校准时不同或未能确认；请到打印机中心重新核对，尚未提交打印。");
        }

        /// <summary>Bounds of visible non-white ink, before any correction can crop it.</summary>
        public static Rectangle InkBounds(Bitmap image)
        {
            if (image == null) throw new ArgumentNullException(nameof(image));
            if ((long)image.Width * image.Height > MaximumPagePixels) throw new InvalidOperationException("单页超过 3200 万像素，无法安全核对校准裁切。");
            if (image.PixelFormat != PixelFormat.Format32bppArgb)
            {
                using (var converted = new Bitmap(image.Width, image.Height, PixelFormat.Format32bppArgb))
                { using (var graphics = Graphics.FromImage(converted)) { graphics.Clear(Color.White); graphics.DrawImageUnscaled(image, 0, 0); } return InkBounds(converted); }
            }
            var bits = image.LockBits(new Rectangle(0, 0, image.Width, image.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                var row = new byte[checked(image.Width * 4)];
                int left = image.Width, top = image.Height, right = -1, bottom = -1;
                for (int y = 0; y < image.Height; y++)
                {
                    Marshal.Copy(IntPtr.Add(bits.Scan0, checked(y * bits.Stride)), row, 0, row.Length);
                    for (int x = 0; x < image.Width; x++)
                    {
                        int at = x * 4, alpha = row[at + 3];
                        if (alpha == 0) continue;
                        bool ink = false;
                        for (int channel = 0; channel < 3; channel++)
                            if (255 - ((255 - row[at + channel]) * alpha + 127) / 255 < 250) { ink = true; break; }
                        if (!ink) continue;
                        left = Math.Min(left, x); right = Math.Max(right, x); top = Math.Min(top, y); bottom = Math.Max(bottom, y);
                    }
                }
                return right < left ? Rectangle.Empty : Rectangle.FromLTRB(left, top, right + 1, bottom + 1);
            }
            finally { image.UnlockBits(bits); }
        }

        /// <summary>One device-dot tolerance accommodates rounding between driver and bitmap extents.</summary>
        public static void ValidatePlacement(Bitmap unshiftedPage, RectangleF printablePixelBounds,
            double originXpx, double originYpx, PrinterCalibrationSnapshot snapshot)
        {
            if (snapshot == null || !snapshot.HasOffset) return;
            if (!Finite(originXpx) || !Finite(originYpx) || !Finite(printablePixelBounds.X) || !Finite(printablePixelBounds.Y) ||
                !Finite(printablePixelBounds.Width) || !Finite(printablePixelBounds.Height) || printablePixelBounds.Width <= 0 || printablePixelBounds.Height <= 0)
                throw new InvalidOperationException("无法确认实际可打印区，尚未应用校准或提交打印。");
            var ink = InkBounds(unshiftedPage); if (ink.IsEmpty) return;
            double x = ink.Left + originXpx + snapshot.PixelX, y = ink.Top + originYpx + snapshot.PixelY;
            const double tolerance = 1;
            if (x < printablePixelBounds.Left - tolerance || y < printablePixelBounds.Top - tolerance ||
                x + ink.Width > printablePixelBounds.Right + tolerance || y + ink.Height > printablePixelBounds.Bottom + tolerance)
                throw new InvalidOperationException("校准后实际着墨超出可打印区，整批尚未提交；请减小偏移、核对纸型或重新校准。");
        }

        public static Bitmap RenderPreview(LabelSpec spec, IList<LabelData> labels, PrinterCalibrationSnapshot snapshot,
            int dpi, out LabelRenderer.PageInfo info)
        {
            if (spec == null) throw new ArgumentNullException(nameof(spec));
            if (labels == null || labels.Count == 0) throw new ArgumentException("校准预览没有数据。", nameof(labels));
            int dpiX = snapshot == null ? dpi : snapshot.DpiX, dpiY = snapshot == null ? dpi : snapshot.DpiY;
            CheckDpi(dpiX, dpiY);
            if (snapshot != null && (Math.Abs(snapshot.OutputWidthMm - spec.PrintWidthMm) > PaperToleranceMm || Math.Abs(snapshot.OutputHeightMm - spec.PrintHeightMm) > PaperToleranceMm))
                throw new InvalidOperationException("校准预览纸型与档案不一致，请重新核对。");
            double width = Math.Round(spec.PrintWidthMm / 25.4 * dpiX), height = Math.Round(spec.PrintHeightMm / 25.4 * dpiY);
            double pixels = width * height;
            if (!Finite(pixels) || pixels > MaximumPagePixels) throw new InvalidOperationException("校准预览单页超过 3200 万像素，请降低分辨率或减小纸型。");
            var page = PrintService.BuildPages(spec, labels)[0];
            Bitmap source = new Bitmap(Math.Max(1, (int)width), Math.Max(1, (int)height), PixelFormat.Format32bppArgb);
            try
            {
                source.SetResolution(dpiX, dpiY);
                using (var graphics = Graphics.FromImage(source))
                {
                    graphics.PageUnit = GraphicsUnit.Pixel; graphics.PageScale = 1; graphics.Clear(Color.White);
                    // Reuse actual print rotation/DPI semantics. Rotating a pre-rendered
                    // bitmap differs for text on devices with asymmetric X/Y resolution.
                    info = PrintService.DrawOutputPage(graphics, spec, page, dpiX, dpiY);
                }
                info.PageWidthMm = spec.PrintWidthMm; info.PageHeightMm = spec.PrintHeightMm;
                if (snapshot == null || !snapshot.HasOffset) { var unchanged = source; source = null; return unchanged; }
                ValidatePlacement(source, new RectangleF(0, 0, source.Width, source.Height), 0, 0, snapshot);
                var shifted = new Bitmap(source.Width, source.Height, PixelFormat.Format32bppArgb);
                try
                {
                    shifted.SetResolution(dpiX, dpiY);
                    using (var graphics = Graphics.FromImage(shifted))
                    {
                        graphics.Clear(Color.White); graphics.PageUnit = GraphicsUnit.Pixel; graphics.PageScale = 1;
                        snapshot.ApplyToGraphics(graphics); graphics.DrawImageUnscaled(source, 0, 0);
                    }
                    info.PrintDiag = snapshot.Summary; return shifted;
                }
                catch { shifted.Dispose(); throw; }
            }
            finally { if (source != null) source.Dispose(); }
        }

        public static PrinterCalibrationCard CreateCard(double widthMm = 60, double heightMm = 40, int dpi = 203)
        {
            CheckDimensions(widthMm, heightMm); CheckDpi(dpi, dpi);
            if (widthMm < 10 || heightMm < 10 || widthMm > 500 || heightMm > 500)
                throw new ArgumentOutOfRangeException("widthMm", "校准卡支持 10～500 mm 的纸型；较小纸型只显示定位框和毫米尺。");
            var objects = new List<GenericLabelObject>();
            double margin = Math.Min(5, Math.Min(widthMm, heightMm) / 5), inkW = widthMm - margin * 2, inkH = heightMm - margin * 2;
            Action<string, GenericObjectType, double, double, double, double> shape = (id, type, x, y, w, h) => objects.Add(new GenericLabelObject {
                Id = id, Type = type, LeftMm = x, TopMm = y, WidthMm = w, HeightMm = h, StrokeWidthMm = 0.15
            });
            Action<string, string, double, double, double, double, double> text = (id, value, x, y, w, h, size) => objects.Add(new GenericLabelObject {
                Id = id, Type = GenericObjectType.Text, Text = value, LeftMm = x, TopMm = y, WidthMm = w, HeightMm = h, FontSizePt = size, FontFamily = "Arial",
                WrapText = true, AutoShrinkText = true, MinFontSizePt = 3.5
            });
            shape("safe-frame", GenericObjectType.Rectangle, margin, margin, inkW, inkH);
            double cx = widthMm / 2, cy = heightMm / 2, arm = Math.Min(2, Math.Min(inkW, inkH) / 4);
            shape("center-x", GenericObjectType.HorizontalLine, cx - arm, cy, arm * 2, 0.15);
            shape("center-y", GenericObjectType.VerticalLine, cx, cy - arm, 0.15, arm * 2);
            double rulerLength = Math.Min(100, Math.Max(1, inkW - 2));
            for (int i = 0; i <= (int)rulerLength; i++)
                shape("x-tick-" + i, GenericObjectType.VerticalLine, margin + 1 + i, margin + 0.5, 0.13, i % 5 == 0 ? 1.5 : 0.7);
            double verticalLength = Math.Min(100, Math.Max(1, inkH - 2));
            for (int i = 0; i <= (int)verticalLength; i++)
                shape("y-tick-" + i, GenericObjectType.HorizontalLine, margin + 0.5, margin + 1 + i, i % 5 == 0 ? 1.5 : 0.7, 0.13);
            if (inkW >= 30 && inkH >= 18)
            {
                text("title", "CALIBRATION", margin + 4, margin + 3, inkW - 8, 3.5, 7);
                text("ruler-note", "1 mm / tick", margin + 4, margin + 7, inkW - 8, 3, 6);
                text("paper-size", widthMm.ToString("0.#", CultureInfo.InvariantCulture) + " x " + heightMm.ToString("0.#", CultureInfo.InvariantCulture) + " mm", margin + 4, heightMm - margin - 4, inkW - 8, 3, 6);
            }
            if (inkW >= 45 && inkH >= 27)
            {
                objects.Add(new GenericLabelObject { Id = "linear-detail", Type = GenericObjectType.Code128, Text = "CAL123", LeftMm = margin + 4, TopMm = heightMm - margin - 12, WidthMm = Math.Min(33, inkW - 18), HeightMm = 6 });
                objects.Add(new GenericLabelObject { Id = "qr-detail", Type = GenericObjectType.QrCode, Text = "CAL", LeftMm = widthMm - margin - 12, TopMm = heightMm - margin - 16, WidthMm = 10, HeightMm = 10, QrMode = GenericQrMode.OuterBox });
            }
            var spec = new LabelSpec { LabelWidthMm = widthMm, LabelHeightMm = heightMm, LabelsAcross = 1,
                OffsetXMm = 0, OffsetYMm = 0, ColumnContentOffsetMm = 0, ColumnGapMm = 0, RepeatAcross = false, FillLastPage = false,
                PrintRotationDegrees = 0, PageAlign = 0, ShowFrame = false, ShowDate = false, UseProgramPaperSize = true, PreviewDpi = dpi,
                GenericLayout = new GenericLabelLayout { Name = "打印机校准卡", FormatVersion = 2, Objects = objects.ToArray(), Fields = new TemplateFieldDefinition[0] }
            };
            string error = spec.Validate(); if (error != null) throw new InvalidOperationException("校准卡尺寸不适用：" + error);
            return new PrinterCalibrationCard(spec, new LabelData { Code = "", PartNo = "", MoNo = "", ProductionDate = "", QrContent = "", CustomerCode = "", CustomerSku = "" });
        }
    }
}
