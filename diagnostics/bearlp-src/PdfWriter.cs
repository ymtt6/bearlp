using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;

namespace bearlp
{
    /// <summary>
    /// 极简 PDF 生成器：把渲染好的位图按「实际毫米尺寸」写成单页/多页 PDF。
    /// 不经过任何虚拟打印机 —— 虚拟打印机（Microsoft Print to PDF / WPS / Foxit）
    /// 普遍会把自定义 100×22 纸型改回 A4，再叠加自己的边距和缩放，版式必然走样。
    /// 这里直接用 PDF 的 /MediaBox 声明页面尺寸，图像按 1:1 铺满，任何阅读器打开都是原尺寸。
    /// </summary>
    public static class PdfWriter
    {
        /// <summary>
        /// 写 PDF。每张位图一页，页面宽高按 位图宽/dpi 换算成毫米。
        /// 图像用 8bit 灰度 + 无损 Flate 压缩（条码边缘不会有 JPEG 那种振铃）。
        /// pageWidthMm/pageHeightMm 给定时以其为准声明页面尺寸（位图取整后的
        /// 0.1px 误差用铺满抵消，页面正好是设定的毫米数）。
        /// </summary>
        public static void Save(string path, IList<Bitmap> pages, double dpi,
                                double pageWidthMm = 0, double pageHeightMm = 0)
        {
            if (pages == null || pages.Count == 0) throw new ArgumentException("没有可写入的页面。");
            if (dpi <= 0) dpi = 300;

            string dir = Path.GetDirectoryName(Path.GetFullPath(path));
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);

            List<byte[]> imageData = new List<byte[]>();
            List<int> imgW = new List<int>(), imgH = new List<int>();
            List<double> pageW = new List<double>(), pageH = new List<double>();

            foreach (Bitmap bmp in pages)
            {
                int w, h;
                imageData.Add(EncodeGray(bmp, out w, out h));
                imgW.Add(w); imgH.Add(h);
                if (pageWidthMm > 0 && pageHeightMm > 0)
                {
                    pageW.Add(pageWidthMm / 25.4 * 72.0);
                    pageH.Add(pageHeightMm / 25.4 * 72.0);
                }
                else
                {
                    pageW.Add(w / dpi * 72.0);      // pt = px / dpi * 72
                    pageH.Add(h / dpi * 72.0);
                }
            }

            using (FileStream fs = new FileStream(path, FileMode.Create, FileAccess.Write))
            {
                List<long> offsets = new List<long>();
                Action<string> w = delegate (string s)
                {
                    byte[] b = Encoding.ASCII.GetBytes(s);
                    fs.Write(b, 0, b.Length);
                };
                Action<int> objStart = delegate (int id)
                {
                    offsets.Add(fs.Position);
                    w(id.ToString() + " 0 obj\n");
                };

                w("%PDF-1.4\n");
                fs.Write(new byte[] { 0x25, 0xE2, 0xE3, 0xCF, 0xD3, 0x0A }, 0, 6);

                int n = pages.Count;
                // 1 = Catalog，2 = Pages，之后每页 3 个对象
                objStart(1);
                w("<< /Type /Catalog /Pages 2 0 R >>\nendobj\n");

                int page1 = 3;
                StringBuilder kids = new StringBuilder();
                for (int i = 0; i < n; i++) kids.Append((page1 + i * 3).ToString()).Append(" 0 R ");
                objStart(2);
                w("<< /Type /Pages /Kids [" + kids.ToString().Trim() + "] /Count " + n + " >>\nendobj\n");

                for (int i = 0; i < n; i++)
                {
                    int pageId = page1 + i * 3;
                    int imgId = pageId + 1;
                    int contentId = pageId + 2;

                    objStart(pageId);
                    w(string.Format(System.Globalization.CultureInfo.InvariantCulture,
                        "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {0:F4} {1:F4}] " +
                        "/Resources << /XObject << /Im0 {2} 0 R >> /ProcSet [/PDF /ImageC] >> " +
                        "/Contents {3} 0 R >>\nendobj\n",
                        pageW[i], pageH[i], imgId, contentId));

                    objStart(imgId);
                    w(string.Format(System.Globalization.CultureInfo.InvariantCulture,
                        "<< /Type /XObject /Subtype /Image /Width {0} /Height {1} " +
                        "/ColorSpace /DeviceGray /BitsPerComponent 8 /Filter /FlateDecode /Length {2} >>\nstream\n",
                        imgW[i], imgH[i], imageData[i].Length));
                    fs.Write(imageData[i], 0, imageData[i].Length);
                    w("\nendstream\nendobj\n");

                    string content = string.Format(System.Globalization.CultureInfo.InvariantCulture,
                        "q\n{0:F4} 0 0 {1:F4} 0 0 cm\n/Im0 Do\nQ\n", pageW[i], pageH[i]);
                    objStart(contentId);
                    w("<< /Length " + Encoding.ASCII.GetByteCount(content) + " >>\nstream\n" + content + "endstream\nendobj\n");
                }

                long xref = fs.Position;
                w("xref\n0 " + (offsets.Count + 1).ToString() + "\n");
                w("0000000000 65535 f \n");
                foreach (long off in offsets)
                    w(off.ToString("D10") + " 00000 n \n");
                w("trailer\n<< /Size " + (offsets.Count + 1).ToString() + " /Root 1 0 R >>\nstartxref\n");
                w(xref.ToString() + "\n%%EOF\n");
            }
        }

        /// <summary>取位图灰度字节（自左至右、自上而下，每像素 1 字节）。</summary>
        private static byte[] EncodeGray(Bitmap bmp, out int w, out int h)
        {
            w = bmp.Width; h = bmp.Height;
            BitmapData bd = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                int stride = bd.Stride;
                byte[] buf = new byte[stride * h];
                Marshal.Copy(bd.Scan0, buf, 0, buf.Length);
                byte[] raw = new byte[w * h];
                for (int y = 0; y < h; y++)
                {
                    int si = y * stride, di = y * w;
                    for (int x = 0; x < w; x++)
                    {
                        int b = buf[si], g2 = buf[si + 1], r = buf[si + 2];
                        raw[di] = (byte)((r * 29 + g2 * 150 + b * 77) >> 8);   // 0.299R + 0.587G + 0.114B
                        si += 4; di++;
                    }
                }
                return ZlibDeflate(raw);
            }
            finally { bmp.UnlockBits(bd); }
        }

        /// <summary>PDF 的 /FlateDecode 要 zlib 容器（0x78 0x9C + deflate + adler32），DeflateStream 只给裸流。</summary>
        private static byte[] ZlibDeflate(byte[] raw)
        {
            using (MemoryStream ms = new MemoryStream())
            {
                ms.WriteByte(0x78);
                ms.WriteByte(0x9C);
                using (DeflateStream ds = new DeflateStream(ms, CompressionMode.Compress, true))
                    ds.Write(raw, 0, raw.Length);
                uint a = Adler32(raw);
                ms.WriteByte((byte)(a >> 24));
                ms.WriteByte((byte)(a >> 16));
                ms.WriteByte((byte)(a >> 8));
                ms.WriteByte((byte)a);
                return ms.ToArray();
            }
        }

        private static uint Adler32(byte[] data)
        {
            const uint MOD = 65521;
            uint a = 1, b = 0;
            for (int i = 0; i < data.Length; i++)
            {
                a = (a + data[i]) % MOD;
                b = (b + a) % MOD;
            }
            return (b << 16) | a;
        }
    }
}
