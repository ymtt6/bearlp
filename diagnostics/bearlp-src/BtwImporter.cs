using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;

namespace bearlp
{
    /// <summary>Reads the single-design, named ScreenDs subset of the 88535 MFC archive.</summary>
    public static class BtwImporter
    {
        public const string CalibrationNote = "已识别的码下明文与条码共用字段，可单独移动。待核对的明文保留在对象列表，暂不输出。条码墨宽仍按可用纸宽取值，最大 38 mm，请对照原稿校准。";
        private const int MaxBytes = 16 * 1024 * 1024;
        private static readonly byte[] UnicodeTag = { 255, 254, 255 };
        private static readonly byte[] ClassTag = { 255, 255, 1, 0 };
        private static readonly byte[] ArchiveMarker = { 0, 0, 0, 0, 73, 69, 78, 68, 174, 66, 96, 130, 0, 0, 0, 0, 0, 1 };
        private static readonly byte[] DesignHeader = { 1, 0, 0, 0, 255, 254, 255, 0, 0, 0, 0, 0, 1, 2, 0, 0, 0 };
        private static readonly byte[] SingleSource = { 0, 0, 0, 0, 1, 0, 3, 128 };
        private static readonly HashSet<string> KnownClasses = new HashSet<string>(StringComparer.Ordinal) {
            "BackgroundRFIDData", "ScreenDs", "ScriptEvent", "FormatData", "TextData", "BcC128Data",
            "BackgroundData", "DialogData", "NumberFormatData"
        };

        private static InvalidDataException Unsupported(string detail)
        {
            return new InvalidDataException("BTW 导入失败：" + detail);
        }

        private static string HeaderLine(string header, string name)
        {
            using (var reader = new StringReader(header))
            {
                string line;
                while ((line = reader.ReadLine()) != null)
                {
                    int colon = line.IndexOf(':');
                    if (colon > 0 && line.Substring(0, colon).Trim().Equals(name, StringComparison.OrdinalIgnoreCase))
                        return line.Substring(colon + 1).Trim();
                }
            }
            return null;
        }

        public static LabelSpec Load(string path)
        {
            byte[] file;
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            using (var reader = new BinaryReader(stream))
            {
                if (stream.Length < 32 || stream.Length > MaxBytes) throw Unsupported("文件为空、过短或超过 16 MiB。");
                file = reader.ReadBytes((int)stream.Length);
            }
            string header = Encoding.ASCII.GetString(file, 0, Math.Min(file.Length, 2048));
            if (!header.StartsWith("\r\nBar Tender Format File\r\n", StringComparison.Ordinal))
                throw Unsupported("未识别到 BarTender 文件头。");
            string document = HeaderLine(header, "Document");
            if (document == null ||
                !Regex.IsMatch(document, @"(?:^|;\s*)CompatibleVersion=10\.0(?:\s|;|$)") ||
                !Regex.IsMatch(document, @"(?:^|;\s*)ArchiveVersion=88535(?:\s|;|$)"))
                throw Unsupported("当前离线读取器只支持 CompatibleVersion=10.0、ArchiveVersion=88535 的单版式文档。" +
                    (document == null ? "未找到 Document 行。" : "当前文件：" + document + "。"));
            byte[] data = Unpack(file);
            int pos = 0;
            if (ReadString(data, ref pos) != "BarTender" || ReadString(data, ref pos) != "idbtlf")
                throw Unsupported("压缩记录头不完整。");
            var classAt = ReadClasses(data);
            int page = Find(data, StringToken("BackgroundPicturePage"), 0, data.Length);
            int columns = page < 87 ? 0 : I32(data, page - 51);
            int rows = page < 87 ? 0 : I32(data, page - 47);
            if (page < 87 || columns != 1 || rows < 1 || rows > 1000)
                throw Unsupported("只支持单列版芯（当前 columns=" + columns + "，rows=" + rows + "）。");
            int width = I32(data, page - 59), height = I32(data, page - 55);
            if (width <= 0 || width > 40000 || height <= 0 || height > 40000)
                throw Unsupported("版芯尺寸超出已支持范围。");

            var roots = new List<int>();
            byte[] rootPrefix = Encoding.Unicode.GetBytes("Root.");
            int tail = -1;
            foreach (var item in classAt)
                if (item.Value == "BackgroundData") tail = item.Key;
            if (tail <= page) throw Unsupported("模板结束标记缺失。");
            for (int i = page; i < tail - 14; i++)
            {
                if (!Match(data, i, UnicodeTag)) continue;
                int lengthBytes = data[i + 3] == 255 ? (U16(data, i + 4) == 65535 ? 7 : 3) : 1;
                if (!Match(data, i + 3 + lengthBytes, rootPrefix)) continue;
                // A field or a designer caption may also start with "Root.". Only an MFC object
                // declaration/reference immediately before the coordinate record starts a root object.
                if (DeclaredAt(classAt, i - 20) < 0 && U16(data, i - 22) < 0x8001) continue;
                roots.Add(i);
                if (roots.Count > 2048) throw Unsupported("模板对象数量超过 2048。");
            }
            if (roots.Count == 0) throw Unsupported("未找到可核对的根对象。");
            int firstClass = DeclaredAt(classAt, roots[0] - 20);
            int countPos = firstClass - 2;
            if (firstClass < 24 || !Match(data, countPos - DesignHeader.Length, DesignHeader) ||
                U16(data, countPos) != roots.Count)
                throw Unsupported("根对象数量与原件声明不符，可能含有不支持的图形、组合或多版式。");
            int nameEnd = countPos - DesignHeader.Length;
            int templatePos = nameEnd - 4;
            while (templatePos >= page && !Match(data, templatePos, UnicodeTag)) templatePos--;
            int after = templatePos;
            if (templatePos < page || ReadString(data, ref after).Length == 0 || after != nameEnd || I32(data, templatePos - 4) != 1)
                throw Unsupported("只支持一份文档中的一个设计模板。");
            CheckScripts(data, classAt);
            CheckBackground(data, classAt, page, tail);
            var spec = new LabelSpec {
                LabelWidthMm = Math.Round(Mm(width), 1), LabelHeightMm = Math.Round(Mm(height), 1),
                LabelsAcross = 1, TextRenderMode = 1, TextThickenDots = 0, ShowDate = false,
                GenericLayout = new GenericLabelLayout { Name = Path.GetFileNameWithoutExtension(path) }
            };
            var declared = new HashSet<string>(StringComparer.Ordinal);
            var refs = new Dictionary<int, string>();
            var objects = new List<GenericLabelObject>(roots.Count);
            var names = new HashSet<string>(StringComparer.Ordinal);
            int bars = 0;
            for (int i = 0; i < roots.Count; i++)
            {
                int root = roots[i];
                int next = i + 1 == roots.Count ? tail : roots[i + 1] - 22;
                GenericLabelObject caption;
                var obj = ReadObject(data, root, next, classAt, declared, refs, out caption);
                names.Add(obj.Id);
                if (obj.Type == GenericObjectType.Code128) obj.Sample = "BT" + (++bars).ToString("D6");
                else obj.Sample = "A";
                if (obj.LeftMm < 0 || obj.TopMm < 0 || obj.LeftMm >= spec.LabelWidthMm || obj.TopMm >= spec.LabelHeightMm)
                {
                    // A negative origin alone does not prove that the object is completely off-paper.
                    double extentY = obj.Type == GenericObjectType.Text ? 1.6 * obj.FontSizePt * 25.4 / 72 : obj.HeightMm;
                    if (obj.TopMm + extentY > 0)
                        throw Unsupported("对象「" + obj.Id + "」位于纸边或画布外，需先在 BarTender 核对其归属。");
                    obj.Printable = false;
                    obj.Sample = null;
                }
                objects.Add(obj);
                if (caption != null)
                {
                    caption.Printable = obj.Printable && !caption.CaptionNeedsReview;
                    caption.Sample = obj.Sample;
                    objects.Add(caption);
                }
            }
            foreach (var obj in objects)
            {
                if (obj.BarcodeCaptionFor == null) continue;
                string id = obj.Id;
                for (int suffix = 2; !names.Add(obj.Id); suffix++) obj.Id = id + " " + suffix;
            }
            ApplyBarcodeWidths(objects, spec.LabelWidthMm);
            spec.GenericLayout.Objects = objects.ToArray();
            spec.GenericLayout.ReferenceObjects = Array.ConvertAll(spec.GenericLayout.Objects, obj => obj.Clone());
            string error = spec.Validate();
            if (error != null) throw Unsupported(error);
            return spec;
        }

        // The archive records a barcode size field, but older production files leave it unset and
        // print at the 38mm default. Prefer 38mm when it still fits; when two barcodes sit close
        // together (e.g. a 49.73mm label with two 16.92mm bars), fall back to the recorded size or
        // the gap to the next bar so the objects cannot overlap.
        private static void ApplyBarcodeWidths(List<GenericLabelObject> objects, double labelWidth)
        {
            var bars = objects.FindAll(o => o.Type == GenericObjectType.Code128);
            foreach (var bar in bars)
            {
                double available = labelWidth - Math.Max(0, bar.LeftMm);
                double limit = available;
                foreach (var other in bars)
                {
                    if (other == bar || other.LeftMm <= bar.LeftMm) continue;
                    double gap = other.LeftMm - bar.LeftMm - 1.0;
                    if (gap < limit) limit = gap;
                }
                if (limit <= 0) throw Unsupported("条码「" + bar.Id + "」与右侧条码间距不足。");
                bar.WidthMm = 38 <= limit ? 38 : (bar.WidthMm > 0 && bar.WidthMm <= limit ? bar.WidthMm : limit);
            }
        }

        private static GenericLabelObject ReadObject(byte[] data, int root, int end, Dictionary<int, string> classes,
            HashSet<string> declared, Dictionary<int, string> references, out GenericLabelObject caption)
        {
            caption = null;
            int pos = root;
            ReadString(data, ref pos);
            if (!Zero(data, root - 12, 12) || ReadString(data, ref pos) != "" || ReadString(data, ref pos) != "")
                throw Unsupported("根对象存在未支持的变换、链接或属性。");
            int properties = pos;
            pos += 24;
            string name = ReadString(data, ref pos);
            if (string.IsNullOrWhiteSpace(name) || !Match(data, pos, new byte[] { 255, 255, 0 }))
                throw Unsupported("对象名称或属性区无法读取。");
            pos += 3;
            ReadString(data, ref pos);  // last selected property page
            if (!Match(data, pos, SingleSource))
                throw Unsupported("对象「" + name + "」含有多数据源或未支持的数据源。");
            pos += SingleSource.Length;
            string field = ReadString(data, ref pos);
            if (string.IsNullOrWhiteSpace(field))
                throw Unsupported("对象「" + name + "」使用固定内容或未命名数据源，目前无法可靠还原。");
            if (data[properties + 13] != 0 && data[properties + 13] != 4)
                throw Unsupported("对象「" + name + "」使用未支持的对象属性。");
            bool barcode = data[properties + 13] == 4;
            string type = barcode ? "BcC128Data" : "TextData";
            int declaration = DeclaredAt(classes, root - 20);
            if (declaration >= 0)
            {
                if (classes[declaration] != type || !declared.Add(type))
                    throw Unsupported("对象「" + name + "」的原生类型为 " + classes[declaration] + "，与可还原的类型不符。");
                if (declared.Count == 1) references.Add(0x800b, type);
            }
            else
            {
                int tag = U16(data, root - 22);
                string referenced;
                if (tag < 0x8001 || tag == 0xffff || !declared.Contains(type) ||
                    (references.TryGetValue(tag, out referenced) ? referenced != type : references.ContainsValue(type)))
                    throw Unsupported("对象「" + name + "」的原生类型引用不受支持。");
                references[tag] = type;
            }
            var obj = new GenericLabelObject {
                Id = name, Field = field, LeftMm = Mm(I32(data, root - 20)), TopMm = Mm(I32(data, root - 16)),
                Type = barcode ? GenericObjectType.Code128 : GenericObjectType.Text
            };
            if (barcode)
            {
                if (!Zero(data, properties, 13) || !Zero(data, properties + 14, 8) ||
                    U16(data, properties + 22) != 1)
                    throw Unsupported("条码「" + name + "」的对象属性或打印条件尚未核对。");
                int hri = Find(data, StringToken("DataSource"), pos, end);
                if (hri < pos + 48 || !Zero(data, hri - 12, 12) || I32(data, hri - 48) != -1 ||
                    I32(data, hri - 44) != -1 || I32(data, hri - 30) != 0 || I32(data, hri - 26) != 2 ||
                    I32(data, hri - 34) <= 0 || I32(data, hri - 34) > 40000)
                    throw Unsupported("条码「" + name + "」的条高或码下文字记录无法读取。");
                obj.HeightMm = Mm(I32(data, hri - 34));
                int widthMil = I32(data, hri - 40);
                if (widthMil > 0 && widthMil <= 40000) obj.WidthMm = Mm(widthMil);
                try { caption = ReadBarcodeCaption(data, hri, end, obj); }
                catch (InvalidDataException ex)
                {
                    if (ex.Message.Contains("「" + name + "」")) throw;
                    throw Unsupported("条码「" + name + "」的码下明文记录无法读取。" + ex.Message);
                }
            }
            else ReadFont(data, pos, end, obj);
            return obj;
        }

        // In the 88535 Code 128 record the nested DataSource text and two trailing "Box Options"
        // records hold the caption properties. Even a disabled style retains its font and location.
        private static GenericLabelObject ReadBarcodeCaption(byte[] data, int hri, int end, GenericLabelObject bar)
        {
            string problem = "条码「" + bar.Id + "」的码下明文使用了未核对的显示方式、外观或数据源。";
            int pos = hri;
            if (ReadString(data, ref pos) != "DataSource" || ReadString(data, ref pos) != "" ||
                ReadString(data, ref pos) != "" || !Zero(data, pos, 9) ||
                !Zero(data, pos + 17, 5) || U16(data, pos + 22) != 1 || U16(data, hri - 22) != 1)
                throw Unsupported(problem);
            pos += 24;
            if (string.IsNullOrWhiteSpace(ReadString(data, ref pos)) ||
                !Match(data, pos, new byte[] { 255, 255, 0 })) throw Unsupported(problem);
            pos += 3;
            if (ReadString(data, ref pos) != "") throw Unsupported(problem);

            // Check the known text source and display/format options surrounding the LOGFONTW.
            // The child object name may be localized or renamed. All offsets below are relative
            // to the end of that variable-length header.
            int format = pos;
            int style = format + 287;
            if (style + 24 > end || !Match(data, format, CaptionTextFormat) ||
                !Match(data, format + 230, CaptionFontTrailer) || !Zero(data, style + 4, 20))
                throw Unsupported(problem);
            int variant = I32(data, style);
            if (variant != 0 && variant != 1) throw Unsupported(problem);
            pos = style + 24;
            ReadCaptionBox(data, ref pos, end, false, problem);
            if (ReadString(data, ref pos) != "(???) ???-????" || pos + 47 > end ||
                !Zero(data, pos + 4, 6) || I32(data, pos) != 1 ||
                I32(data, pos + 14) != 2 || data[pos + 18] != 0 || I32(data, pos + 19) != 2 ||
                !Zero(data, pos + 23, 4) || !Zero(data, pos + 35, 12))
                throw Unsupported(problem);
            int gap = I32(data, pos + 10);
            int anchor = I32(data, hri - 16);
            if (gap < 0 || gap > 40000 ||
                Math.Abs(Mm(anchor) - (bar.TopMm + bar.HeightMm + Mm(gap))) > 0.0001)
                throw Unsupported(problem);
            pos += 47;
            ReadCaptionBox(data, ref pos, end, true, problem);
            if (pos + CaptionBarTrailer.Length > end || !Match(data, pos, CaptionBarTrailer))
                throw Unsupported(problem);

            var caption = new GenericLabelObject {
                Id = bar.Id + "（码下明文）", Type = GenericObjectType.Text, Field = bar.Field,
                BarcodeCaptionFor = bar.Id, LeftMm = bar.LeftMm,
                TopMm = Mm(anchor),
                // Variant 1 has a confirmed visible reference. The other observed style is
                // retained for explicit review, since its native output was not confirmed.
                CaptionNeedsReview = variant == 0
            };
            ReadFont(data, format + 134, format + 230, caption);
            return caption;
        }

        private static void ReadCaptionBox(byte[] data, ref int pos, int end, bool last, string problem)
        {
            if (ReadString(data, ref pos) != "Box Options" || ReadString(data, ref pos) != "" ||
                ReadString(data, ref pos) != "" || pos + 24 > end || !Zero(data, pos, 22) ||
                U16(data, pos + 22) != 1) throw Unsupported(problem);
            pos += 24;
            if (string.IsNullOrWhiteSpace(ReadString(data, ref pos)) || pos + 11 > end ||
                !Match(data, pos, new byte[] { 255,255,0,0,0,0,255,255,255,255 }) ||
                data[pos + 10] != (last ? 255 : 0))
                throw Unsupported(problem);
            pos += 11;
        }

        // Format records for the supported untransformed, single-source HRI. Unrecognized
        // switches must not silently enable a caption in a different native style.
        private static readonly byte[] CaptionTextFormat = {
            0,0,0,0,0,0,255,255,255,255,255,255,0,0,0,0,0,0,0,0,208,7,0,0,
            0,0,0,0,244,1,0,0,0,238,2,0,0,0,0,0,0,0,1,0,0,0,0,0,
            0,0,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,1,0,0,0,208,2,
            0,0,0,0,0,0,0,0,0,0,0,0,0,0,244,1,0,0,232,3,0,0,232,3,
            0,0,1,0,0,0,1,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,
            0,0,0,0,0,0,244,1,0,0,0,0,0,0
        };
        private static readonly byte[] CaptionFontTrailer = {
            0,0,0,0,0,0,0,0,0,232,3,0,0,1,0,0,0,0,0,0,0,0,0,0,
            1,1,0,0,0,255,0,0,0,0,0,0,0,0,255,232,3,0,0,0,0,0,0,0,
            0,0,0,255,255,1,0,0,0
        };
        private static readonly byte[] CaptionBarTrailer = { 255,0,0,0,2,0,1,159,78,0,0,255,255 };

        // The verified LOGFONTW is preceded by its repeated logical height in twentieths of a point.
        private static void ReadFont(byte[] data, int start, int end, GenericLabelObject obj)
        {
            for (int face = start + 32; face <= end - 64; face++)
            {
                int h = I32(data, face - 28);
                if (h > -10 || h < -20000 || I32(data, face - 32) != h || !Zero(data, face - 24, 12)) continue;
                int weight = I32(data, face - 12);
                if (weight < 100 || weight > 1000) continue;
                int n = 0;
                while (n < 32 && U16(data, face + 2 * n) >= 32) n++;
                if (n == 0 || n == 32 || U16(data, face + 2 * n) != 0) continue;
                if (!Zero(data, face - 8, 3)) throw Unsupported("文字「" + obj.Id + "」含有斜体、下划线或删除线。");
                string family = Encoding.Unicode.GetString(data, face, 2 * n);
                obj.FontFamily = family == "黑体" ? "SimHei" : family == "宋体" ? "SimSun" : family;
                obj.FontSizePt = -h / 20.0;
                obj.Bold = weight >= 600;
                return;
            }
            throw Unsupported("文字「" + obj.Id + "」的字体或旋转信息无法读取。");
        }

        private static Dictionary<int, string> ReadClasses(byte[] data)
        {
            var result = new Dictionary<int, string>();
            for (int i = 0; i <= data.Length - 7; i++)
            {
                if (data[i] != 255 || data[i + 1] != 255 || data[i + 3] != 0) continue;
                int length = U16(data, i + 4);
                if (length < 2 || length > 128 || i + 6 + length > data.Length) continue;
                string name = Encoding.ASCII.GetString(data, i + 6, length);
                if (name[0] < 'A' || name[0] > 'Z') continue;
                bool identifier = true;
                foreach (char c in name)
                    if (!(c >= 'A' && c <= 'Z' || c >= 'a' && c <= 'z' || c >= '0' && c <= '9' || c == '_')) identifier = false;
                if (!identifier) continue;
                if (!Match(data, i, ClassTag) || !KnownClasses.Contains(name))
                    throw Unsupported("发现未支持的原生对象或数据源类型「" + name + "」。");
                result.Add(i, name);
            }
            return result;
        }

        private static int DeclaredAt(Dictionary<int, string> classes, int end)
        {
            foreach (var item in classes)
                if (item.Key + 6 + item.Value.Length == end) return item.Key;
            return -1;
        }

        private static int ClassPosition(Dictionary<int, string> classes, string name)
        {
            foreach (var item in classes) if (item.Value == name) return item.Key;
            throw Unsupported("缺少文档记录「" + name + "」。");
        }

        // A ScriptEvent declaration and its MFC references precede the event body irrespective of its name.
        private static void CheckScripts(byte[] data, Dictionary<int, string> classes)
        {
            int pos = ClassPosition(classes, "ScriptEvent") + 6 + "ScriptEvent".Length;
            byte[] reference = { 5, 128, 255, 254, 255 };
            while (true)
            {
                foreach (string line in ReadString(data, ref pos).Split('\r', '\n'))
                {
                    string code = line.Trim();
                    if (code.Length != 0 && !code.StartsWith("'", StringComparison.Ordinal))
                        throw Unsupported("文档事件包含无法在 bearlp 执行的脚本。");
                }
                int next = Find(data, reference, pos, data.Length);
                if (next < 0) return;
                pos = next + 2;
            }
        }

        // These local records describe the stock and background placeholders, independently of object
        // names, source bindings, coordinates or file offsets. Only the empty, default appearance is known.
        private static void CheckBackground(byte[] data, Dictionary<int, string> classes, int page, int background)
        {
            const string error = "纸张背景、底色或图片不是已验证的空白背景。";
            int rfid = ClassPosition(classes, "BackgroundRFIDData");
            byte[] stock = StringToken("Picture.bmp");
            int pos = Find(data, stock, page, rfid);
            if (pos < 0) throw Unsupported(error);
            pos += stock.Length;
            if (ReadString(data, ref pos) != "bmp" || rfid - pos != 30 ||
                !Match(data, pos, new byte[] { 0,0,1,0,0,0,44,1,1,0,0,0,1,0,0,0,255,255,255,254,255,0,0,0,0,0,255,255,1,0 }))
                throw Unsupported(error);

            int end = ClassPosition(classes, "DialogData");
            byte[] picture = StringToken("Picture");
            int first = Find(data, picture, background, end);
            int second = first < 0 ? -1 : Find(data, picture, first + picture.Length, end);
            if (first < 0 || second < 0 || Find(data, picture, second + picture.Length, end) >= 0) throw Unsupported(error);
            byte[] style = {
                255,255,0,0,0,0,0,0,0,0,0,14,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,
                0,128,63,0,0,128,63,0,0,0,0,255,0,0,0,0,255,1,0,0,0,0,1,0,0,0,0,0,0,0,
                0,255,255,255,255,0,0,0,0,255,255,0,0,0,0,0,0,0,0,1,0,0,0,1,0,0,0,0,0,0,0
            };
            if (!Match(data, first - style.Length, style)) throw Unsupported(error);
            CheckEmptyPicture(data, first, second);
            CheckEmptyPicture(data, second, end);
        }

        private static void CheckEmptyPicture(byte[] data, int start, int end)
        {
            // The default picture has an unbound ScreenDs placeholder, five empty path/link
            // strings, and no serialized image. A changed image mode or payload needs its own importer.
            const string error = "背景图使用了未支持的图像数据或链接。";
            int field = Find(data, SingleSource, start, end);
            if (field < 0) throw Unsupported(error);
            field += SingleSource.Length;
            if (ReadString(data, ref field) != "") throw Unsupported(error);
            byte[] emptyStrings = { 255,254,255,0,255,254,255,0,255,254,255,0,255,254,255,0,255,254,255,0 };
            int links = Find(data, emptyStrings, field, end);
            if (links < 80 || !Zero(data, links - 69, 60) || I32(data, links - 4) != 1) throw Unsupported(error);
            int pos = links + emptyStrings.Length;
            byte[] options = {
                2,0,0,0,1,0,0,0,19,3,0,0,19,3,0,0,100,0,0,0,100,0,0,0,1,0,0,0,0,0,0,0,
                0,0,0,0,0,0,0,0,0,0,1,0,0,0
            };
            if (!Match(data, pos, options)) throw Unsupported(error);
            pos += options.Length;
            if (ReadString(data, ref pos) != "") throw Unsupported(error);
        }

        private static byte[] Unpack(byte[] file)
        {
            int marker = Find(file, ArchiveMarker, 0, file.Length);
            if (marker < 0) throw Unsupported("未找到预览图后的文档压缩记录。");
            int z = marker + ArchiveMarker.Length;
            if (z + 6 > file.Length || file[z] != 0x78 || (file[z + 1] & 32) != 0 ||
                (file[z] * 256 + file[z + 1]) % 31 != 0) throw Unsupported("文档 zlib 记录头无效。");
            using (var input = new MemoryStream(file, z + 2, file.Length - z - 6, false))
            using (var inflate = new DeflateStream(input, CompressionMode.Decompress))
            using (var output = new MemoryStream())
            {
                byte[] buf = new byte[8192];
                uint a = 1, b = 0;
                int count;
                while ((count = inflate.Read(buf, 0, buf.Length)) > 0)
                {
                    if (output.Length + count > MaxBytes) throw Unsupported("解压后记录超过 16 MiB。");
                    output.Write(buf, 0, count);
                    for (int i = 0; i < count; i++) { a = (a + buf[i]) % 65521; b = (b + a) % 65521; }
                }
                int tail = file.Length - 4;
                uint sum = (uint)file[tail] << 24 | (uint)file[tail + 1] << 16 | (uint)file[tail + 2] << 8 | file[tail + 3];
                if ((b << 16 | a) != sum) throw Unsupported("zlib 文档校验失败，文件可能被截断。");
                return output.ToArray();
            }
        }

        private static string ReadString(byte[] data, ref int pos)
        {
            if (!Match(data, pos, UnicodeTag) || pos + 3 >= data.Length) throw Unsupported("字符串记录损坏或版本不受支持。");
            pos += 3;
            int length = data[pos++];
            if (length == 255)
            {
                length = U16(data, pos); pos += 2;
                if (length == 65535) { length = I32(data, pos); pos += 4; }
            }
            if (length < 0 || length > (data.Length - pos) / 2) throw Unsupported("字符串长度越界。");
            string s = Encoding.Unicode.GetString(data, pos, length * 2);
            pos += length * 2;
            return s;
        }

        private static byte[] StringToken(string s)
        {
            byte[] token = new byte[4 + s.Length * 2];
            Array.Copy(UnicodeTag, token, 3);
            token[3] = (byte)s.Length;
            Encoding.Unicode.GetBytes(s, 0, s.Length, token, 4);
            return token;
        }

        private static double Mm(int mils) { return Math.Round(mils * 0.0254, 4); }
        private static int U16(byte[] data, int pos)
        {
            if (pos < 0 || pos > data.Length - 2) throw Unsupported("记录截断。");
            return data[pos] | (data[pos + 1] << 8);
        }
        private static int I32(byte[] data, int pos)
        {
            if (pos < 0 || pos > data.Length - 4) throw Unsupported("记录截断。");
            return BitConverter.ToInt32(data, pos);
        }
        private static bool Zero(byte[] data, int pos, int n)
        {
            if (pos < 0 || pos + n > data.Length) return false;
            for (int i = 0; i < n; i++) if (data[pos + i] != 0) return false;
            return true;
        }
        private static bool Match(byte[] data, int pos, byte[] pattern)
        {
            if (pos < 0 || pos > data.Length - pattern.Length) return false;
            for (int i = 0; i < pattern.Length; i++) if (data[pos + i] != pattern[i]) return false;
            return true;
        }
        private static int Find(byte[] data, byte[] pattern, int start, int end)
        {
            for (int i = start; i <= end - pattern.Length; i++) if (Match(data, i, pattern)) return i;
            return -1;
        }
    }
}
