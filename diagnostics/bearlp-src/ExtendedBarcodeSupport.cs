using System;
using System.Drawing;

namespace bearlp
{
    internal static class ExtendedBarcodeSupport
    {
        internal static bool IsExtended(GenericObjectType type) { return type >= GenericObjectType.Code39 && type <= GenericObjectType.Gs1DataMatrix; }
        internal static ExtendedBarcodeKind Kind(GenericObjectType type)
        {
            if (!IsExtended(type)) throw new ArgumentOutOfRangeException(nameof(type));
            return (ExtendedBarcodeKind)((int)type - (int)GenericObjectType.Code39);
        }
        internal static RectangleF Draw(Graphics graphics, GenericLabelObject obj, string value, Rectangle box, Brush ink,
            out RectangleF quiet, out RectangleF bars)
        {
            try { return ExtendedBarcode.Draw(graphics, Kind(obj.Type), value, box, ink, obj.IsLinearBarcode && obj.ShowCode128Caption,
                obj.FontSizePt, out quiet, out bars); }
            catch (Exception error) when (error is ArgumentException || error is InvalidOperationException) {
                throw new InvalidOperationException("对象 " + obj.Id + "（" + obj.Type + "）输出失败：" + error.Message, error);
            }
        }
        internal static void CheckSize(GenericLabelObject obj, string value, double dpiX, double dpiY, int outputRotation)
        {
            using (var bitmap = new Bitmap(1, 1)) {
                bitmap.SetResolution((float)dpiX, (float)dpiY);
                using (var graphics = Graphics.FromImage(bitmap)) {
                    bool swaps = outputRotation == 90 || outputRotation == 270;
                    var box = new Rectangle(0, 0, Math.Max(1, (int)Math.Round(obj.WidthMm / 25.4 * (swaps ? dpiY : dpiX))), Math.Max(1, (int)Math.Round(obj.HeightMm / 25.4 * (swaps ? dpiX : dpiY))));
                    graphics.RotateTransform(outputRotation + obj.RotationDegrees);
                    Draw(graphics, obj, value, box, Brushes.Black, out _, out _);
                }
            }
        }
    }
}
