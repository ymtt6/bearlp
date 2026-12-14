using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
namespace bearlp
{
    internal static class GenericImageRenderer
    {
        internal static RectangleF Draw(Graphics g, GenericLabelObject obj, TemplateImageResource[] resources, Rectangle box, out RectangleF[] outline, out RectangleF[] opaque)
        {
            if (box.Width < 1 || box.Height < 1)
                throw new InvalidOperationException("图片在当前分辨率下宽或高不足一个打印点：" + obj.Id);
            if ((long)box.Width * box.Height > 16000000)
                throw new InvalidOperationException("图片输出尺寸超出内存预算：" + obj.Id);
            var resource = (resources ?? new TemplateImageResource[0]).FirstOrDefault(r => r.Id == obj.ImageResourceId);
            if (resource == null) throw new InvalidOperationException("图片资源不存在：" + obj.Id);
            using (var source = resource.Open())
            using (var rendered = new Bitmap(box.Width, box.Height))
            {
                rendered.SetResolution(g.DpiX, g.DpiY);
                double scale = obj.ImageFit == GenericImageFit.Crop ? Math.Max((double)box.Width / source.Width, (double)box.Height / source.Height) : Math.Min((double)box.Width / source.Width, (double)box.Height / source.Height);
                var target = new RectangleF((float)((box.Width - source.Width * scale) / 2), (float)((box.Height - source.Height * scale) / 2), (float)(source.Width * scale), (float)(source.Height * scale));
                using (var renderer = Graphics.FromImage(rendered))
                {
                    renderer.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    renderer.DrawImage(source, target);
                }
                var opaqueRows = new System.Collections.Generic.List<RectangleF>();
                var inkRows = new System.Collections.Generic.List<RectangleF>();
                for (int y = 0; y < rendered.Height; y++)
                {
                    int run = -1;
                    int opaqueRun = -1;
                    for (int x = 0; x <= rendered.Width; x++)
                    {
                        bool ink = false;
                        bool covers = false;
                        if (x < rendered.Width)
                        {
                            var pixel = rendered.GetPixel(x, y);
                            covers = pixel.A > 0;
                            int luminance = (pixel.R * 299 + pixel.G * 587 + pixel.B * 114) / 1000;
                            if (obj.ImageMonochrome && pixel.A > 0)
                            {
                                pixel = Color.FromArgb(pixel.A, luminance < obj.ImageThreshold ? Color.Black : Color.White);
                                rendered.SetPixel(x, y, pixel);
                            }
                            ink = pixel.A > 0 && (obj.ImageMonochrome ? luminance < obj.ImageThreshold : luminance < 250);
                        }
                        if (covers && opaqueRun < 0) opaqueRun = x;
                        if (!covers && opaqueRun >= 0)
                        {
                            opaqueRows.Add(new RectangleF(box.Left + opaqueRun, box.Top + y, x - opaqueRun, 1));
                            opaqueRun = -1;
                        }
                        if (ink && run < 0) run = x;
                        if (!ink && run >= 0)
                        {
                            inkRows.Add(new RectangleF(box.Left + run, box.Top + y, x - run, 1));
                            run = -1;
                        }
                    }
                }
                g.DrawImage(rendered, box, 0, 0, rendered.Width, rendered.Height, GraphicsUnit.Pixel);
                outline = inkRows.ToArray();
                opaque = opaqueRows.ToArray();
                return box;
            }
        }
    }
    public static partial class LabelRenderer
    {
        private static RectangleF DrawWrappedText(Graphics g, GenericLabelObject obj, string value, Rectangle box, Brush ink)
        {
            if (box.Width < 1 || box.Height < 1)
                throw new InvalidOperationException("文本框在当前分辨率下宽或高不足一个打印点：" + obj.Id);
            using (var format = new StringFormat(StringFormat.GenericTypographic))
            {
                format.Alignment = obj.TextAlign == GenericTextAlign.Center ? StringAlignment.Center : obj.TextAlign == GenericTextAlign.Right ? StringAlignment.Far : StringAlignment.Near;
                format.LineAlignment = obj.TextVerticalAlign == GenericTextVerticalAlign.Middle ? StringAlignment.Center : obj.TextVerticalAlign == GenericTextVerticalAlign.Bottom ? StringAlignment.Far : StringAlignment.Near;
                format.Trimming = StringTrimming.None;
                double size = obj.FontSizePt;
                while (true)
                {
                    if (size * g.DpiY / 72 < 1)
                        throw new InvalidOperationException("文本框在当前分辨率下字号不足一个打印点：" + obj.Id);
                    using (var font = CreateFont(obj.FontFamily, size, obj.Bold ? FontStyle.Bold : FontStyle.Regular))
                    {
                        int characters, lines;
                        g.MeasureString(value, font, box.Size, format, out characters, out lines);
                        if (characters >= value.Length)
                        {
                            g.DrawString(value, font, ink, box, format);
                            return box;
                        }
                    }
                    if (!obj.AutoShrinkText || size <= obj.MinFontSizePt) throw new InvalidOperationException("文本框内容溢出：" + obj.Id);
                    size = Math.Max(obj.MinFontSizePt, size - .5);
                }
            }
        }
    }
}
