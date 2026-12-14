using System;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace bearlp
{
    internal sealed partial class GenericEditorPage
    {
        private bool showQuietZones = true;

        // The renderer owns quiet-zone geometry. The editor only applies its transient drag offset.
        internal static RectangleF QuietOverlayBounds(LabelRenderer.Info cell, int objectIndex, Point dragDelta)
        {
            if (cell?.ObjectQuietBounds == null || objectIndex < 0 || objectIndex >= cell.ObjectQuietBounds.Length)
                return RectangleF.Empty;
            RectangleF bounds = cell.ObjectQuietBounds[objectIndex];
            if (!UsableQuietOverlayBounds(bounds)) return RectangleF.Empty;
            bounds.Offset(dragDelta);
            return UsableQuietOverlayBounds(bounds) ? bounds : RectangleF.Empty;
        }

        private static bool UsableQuietOverlayBounds(RectangleF bounds)
        {
            return bounds.Width > 0 && bounds.Height > 0 &&
                !float.IsNaN(bounds.Left) && !float.IsInfinity(bounds.Left) &&
                !float.IsNaN(bounds.Top) && !float.IsInfinity(bounds.Top) &&
                !float.IsNaN(bounds.Right) && !float.IsInfinity(bounds.Right) &&
                !float.IsNaN(bounds.Bottom) && !float.IsInfinity(bounds.Bottom);
        }

        private void DrawQuietZoneOverlay(Graphics g, LabelRenderer.Info cell, float scale)
        {
            if (!showQuietZones || g == null || cell?.ObjectQuietBounds == null ||
                spec?.GenericLayout?.Objects == null || !(scale > 0) || float.IsInfinity(scale)) return;
            var delta = dragging && activeCell == cell.Index && !resizing ? dragOffset : Point.Empty;
            var state = g.Save();
            try
            {
                // A linear-code quiet rectangle shares its top/bottom edge with the bars.
                // Only exclude barcode bounds: hollow shapes can surround a code, and their
                // bounding rectangles do not describe where the shape actually has ink.
                var objects = spec.GenericLayout.Objects;
                for (int i = 0; cell.ObjectBounds != null && i < Math.Min(objects.Length, cell.ObjectBounds.Length); i++)
                {
                    if (!objects[i].Printable || (!objects[i].IsLinearBarcode && !objects[i].IsMatrixBarcode)) continue;
                    RectangleF ink = cell.ObjectBounds[i];
                    if (UsableQuietOverlayBounds(ink)) g.SetClip(ink, CombineMode.Exclude);
                }
                using (var pen = new Pen(Color.FromArgb(225, 0, 155, 175), 1.3f / scale))
                {
                    pen.DashStyle = DashStyle.Dash;
                    foreach (var item in SelectedItems())
                    {
                        if (!item.Printable || (!item.IsLinearBarcode && !item.IsMatrixBarcode)) continue;
                        int index = Array.IndexOf(spec.GenericLayout.Objects, item);
                        RectangleF bounds = QuietOverlayBounds(cell, index, delta);
                        if (bounds.IsEmpty) continue;
                        g.DrawRectangle(pen, bounds.X, bounds.Y, bounds.Width, bounds.Height);
                    }
                }
            }
            finally { g.Restore(state); }
        }
    }
}
