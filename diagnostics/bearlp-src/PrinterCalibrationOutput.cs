using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Printing;

namespace bearlp
{
    public static partial class PrintService
    {
        private static void ValidateCalibratedPages(LabelSpec spec, IList<List<LabelData>> pages,
            double dpiX, double dpiY, PrintFit fit, PageSettings settings, PrinterCalibrationSnapshot calibration)
        {
            ValidateCalibrationDrawing(spec, dpiX, dpiY, fit, settings, calibration, pages.Count, (graphics, i) => {
                if (fit != null && fit.DriverPaper && fit.Shrunk) DrawShrunkOutputPage(graphics, spec, pages[i], dpiX, dpiY, fit);
                else DrawOutputPage(graphics, spec, pages[i], dpiX, dpiY);
            });
        }

        private static void ValidateCalibratedTestCard(LabelSpec spec, double dpiX, double dpiY,
            PageSettings settings, PrinterCalibrationSnapshot calibration)
        {
            ValidateCalibrationDrawing(spec, dpiX, dpiY, null, settings, calibration, 1, (graphics, i) => {
                ApplyOutputRotation(graphics, spec, dpiX, dpiY);
                TestCard.Draw(graphics, spec, spec.PrintSwapsAxes ? dpiY : dpiX, spec.PrintSwapsAxes ? dpiX : dpiY);
            });
        }

        private static void ValidateCalibrationDrawing(LabelSpec spec, double dpiX, double dpiY, PrintFit fit,
            PageSettings settings, PrinterCalibrationSnapshot calibration, int pageCount, Action<Graphics, int> draw)
        {
            if (calibration == null) return;
            PrinterCalibration.ValidateMatch(calibration, calibration.QueueName, calibration.DeviceFingerprint,
                spec.PrintWidthMm, spec.PrintHeightMm, (int)Math.Round(dpiX), (int)Math.Round(dpiY));
            double paperW = settings.PaperSize.Width * 0.254, paperH = settings.PaperSize.Height * 0.254;
            PrinterCalibration.ValidateDriverPaper(calibration, paperW, paperH, settings.Landscape);
            if (!calibration.HasOffset) return;
            if (settings.Landscape)
                throw new PaperRejectedException("当前驱动使用横向纸面，尚未应用偏移校准。请在厂家驱动设为纵向，并使用模板打印旋转调整方向后重新检查。");
            RectangleF printable; PointF origin;
            CalibrationPlacement(spec, fit, paperW, paperH, settings.HardMarginX * 0.254, settings.HardMarginY * 0.254,
                settings.PrintableArea.Width * 0.254, settings.PrintableArea.Height * 0.254, dpiX, dpiY, out printable, out origin);
            double width = Math.Ceiling(spec.PrintWidthMm / 25.4 * dpiX), height = Math.Ceiling(spec.PrintHeightMm / 25.4 * dpiY);
            if (double.IsNaN(width) || double.IsNaN(height) || double.IsInfinity(width) || double.IsInfinity(height) ||
                width < 1 || height < 1 || width * height > PrinterCalibration.MaximumPagePixels)
                throw new InvalidOperationException("校准预检页面过大，整批尚未提交。");
            using (var bitmap = new Bitmap((int)width, (int)height)) {
                bitmap.SetResolution((float)dpiX, (float)dpiY);
                using (var graphics = Graphics.FromImage(bitmap)) for (int i = 0; i < pageCount; i++) {
                    var state = graphics.Save();
                    try {
                        graphics.PageUnit = GraphicsUnit.Pixel; graphics.PageScale = 1;
                        graphics.Clear(Color.White); draw(graphics, i);
                        PrinterCalibration.ValidatePlacement(bitmap, printable, origin.X, origin.Y, calibration);
                    } catch (Exception error) {
                        throw new PaperRejectedException("第 " + (i + 1) + " 页校准输出校验失败，整批尚未提交：" + error.Message);
                    } finally { graphics.Restore(state); }
                }
            }
        }

        internal static void CalibrationPlacement(LabelSpec spec, PrintFit fit, double paperW, double paperH,
            double hardX, double hardY, double printableW, double printableH, double dpiX, double dpiY,
            out RectangleF printable, out PointF origin)
        {
            if (fit != null && fit.DriverPaper) {
                printableW = fit.PrintableWidthMm; printableH = fit.PrintableHeightMm;
                origin = new PointF((float)Math.Round(fit.AlignOffsetXMm * dpiX / 25.4), (float)Math.Round(fit.AlignOffsetYMm * dpiY / 25.4));
            } else {
                double extraX = paperW - spec.PrintWidthMm, extraY = paperH - spec.PrintHeightMm;
                float hx = (float)(hardX * dpiX / 25.4), hy = (float)(hardY * dpiY / 25.4);
                float ox = hx >= 1 || hy >= 1 ? -hx : 0, oy = hx >= 1 || hy >= 1 ? -hy : 0;
                if (extraX > 0.2 || extraY > 0.2) {
                    float dx = spec.PageAlign >= 1 && extraX > 0 ? (float)(extraX / 2 * dpiX / 25.4) : 0;
                    float dy = spec.PageAlign >= 2 && extraY > 0 ? (float)(extraY / 2 * dpiY / 25.4) : 0;
                    if (dx > 0.5 || dy > 0.5) { ox += dx; oy += dy; }
                }
                origin = new PointF(ox, oy);
            }
            if (!ValidDimension(paperW) || !ValidDimension(paperH) || !ValidDimension(printableW) || !ValidDimension(printableH) ||
                double.IsNaN(hardX) || double.IsNaN(hardY) || double.IsInfinity(hardX) || double.IsInfinity(hardY) || hardX < 0 || hardY < 0 ||
                printableW > paperW + 1 || printableH > paperH + 1)
                throw new PaperRejectedException("驱动可打印范围未确认，未应用偏移校准，也未提交打印。请在打印机中心复核。");
            printable = new RectangleF(0, 0, (float)(printableW * dpiX / 25.4), (float)(printableH * dpiY / 25.4));
        }
        private static bool ValidDimension(double value) { return !double.IsNaN(value) && !double.IsInfinity(value) && value > 0; }
    }
}
