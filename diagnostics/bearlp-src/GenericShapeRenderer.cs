using System;
using System.Drawing;
using System.Drawing.Drawing2D;
namespace bearlp
{
    internal static class GenericShapeRenderer
    {
        internal static RectangleF Draw(Graphics g, GenericLabelObject obj, Rectangle box, Brush ink, double pxX, double pxY, out RectangleF[] outline)
        {
            if (box.Width < 1 || box.Height < 1)
                throw new InvalidOperationException("图形在当前分辨率下宽或高不足一个打印点：" + obj.Id);
            outline = null;
            if (obj.Type == GenericObjectType.HorizontalLine)
            {
                int step = Math.Max(1, box.Height * 5);
                for (int x = box.Left; x < box.Right; x += obj.Dashed ? step : box.Width)
                    g.FillRectangle(ink, x, box.Top, Math.Min(obj.Dashed ? box.Height * 3 : box.Width, box.Right - x), box.Height);
                return box;
            }
            float width = Math.Max(1, (float)(obj.StrokeWidthMm * Math.Min(pxX, pxY)));
            var bounds = new RectangleF(box.X + width / 2, box.Y + width / 2, Math.Max(0, box.Width - width), Math.Max(0, box.Height - width));
            if (bounds.Width <= 0 || bounds.Height <= 0)
            {
                g.FillEllipse(ink, box);
                outline = new RectangleF[] { box };
                return box;
            }
            using (var pen = new Pen(ink, width))
            {
                if (obj.Dashed) pen.DashStyle = DashStyle.Dash;
                g.DrawEllipse(pen, bounds);
            }
            // Thin slices follow the ellipse's actual border for barcode collision checks.
            var slices = new System.Collections.Generic.List<RectangleF>();
            for (int y = box.Top; y < box.Bottom; y++)
            {
                double normalized = (y + .5 - (box.Top + box.Height / 2.0)) / (box.Height / 2.0);
                double half = Math.Sqrt(Math.Max(0, 1 - normalized * normalized)) * box.Width / 2.0;
                float center = box.Left + box.Width / 2f;
                slices.Add(new RectangleF(center - (float)half, y, width, 1));
                slices.Add(new RectangleF(center + (float)half - width, y, width, 1));
            }
            outline = slices.ToArray();
            return box;
        }
    }
}
