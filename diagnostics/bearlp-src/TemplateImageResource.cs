using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Xml.Serialization;
namespace bearlp
{
    public enum GenericImageFit { Fit, Crop }
    public sealed class TemplateImageResource
    {
        [XmlAttribute] public string Id { get; set; }
        public string PngBase64 { get; set; }
        public TemplateImageResource Clone() { return (TemplateImageResource)MemberwiseClone(); }
        public static TemplateImageResource FromFile(string path)
        {
            using (var stream = File.OpenRead(path))
            using (var image = System.Drawing.Image.FromStream(stream))
                return FromImage(image);
        }
        public static TemplateImageResource FromImage(System.Drawing.Image image)
        {
            CheckDimensions(image);
            using (var stream = new MemoryStream())
            {
                image.Save(stream, ImageFormat.Png);
                if (stream.Length > 8 * 1024 * 1024) throw new InvalidOperationException("图片资源超过 8 MiB，请缩小图片后添加。");
                return new TemplateImageResource { Id = "image-" + Guid.NewGuid().ToString("N"), PngBase64 = Convert.ToBase64String(stream.ToArray()) };
            }
        }
        private static void CheckDimensions(System.Drawing.Image image)
        {
            if (image.Width < 1 || image.Height < 1 || (long)image.Width * image.Height > 16000000) throw new InvalidOperationException("图片像素超过内存预算，请使用较小图片。");
        }
        public Bitmap Open()
        {
            if (string.IsNullOrEmpty(PngBase64) || PngBase64.Length > 12 * 1024 * 1024) throw new InvalidOperationException("图片数据为空或超过大小限制。");
            using (var stream = new MemoryStream(Convert.FromBase64String(PngBase64)))
            using (var image = System.Drawing.Image.FromStream(stream))
            {
                CheckDimensions(image);
                return new Bitmap(image);
            }
        }
    }
}
