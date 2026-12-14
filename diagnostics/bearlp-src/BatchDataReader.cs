using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace bearlp
{
    public sealed class BatchWorkbook
    {
        public string SourceName { get; set; }
        public string EncodingName { get; set; }
        public List<BatchSheet> Sheets { get; } = new List<BatchSheet>();
        public List<string> Warnings { get; } = new List<string>();
    }
    public sealed class BatchSheet
    {
        public string Name { get; set; }
        public List<BatchRow> Rows { get; } = new List<BatchRow>();
        public int ColumnCount { get; set; }
    }
    public sealed class BatchRow
    {
        public int SourceRow { get; set; }
        public string[] Values { get; set; }
        public List<string> Warnings { get; } = new List<string>();
    }

    /// <summary>只读、有界的CSV/OpenXML导入；不调用Excel，不执行公式、宏或外部关系。</summary>
    public static class BatchDataReader
    {
        public const int MaxRows = 10000;
        public const int MaxColumns = 256;
        public const int MaxCellLength = 32768;
        private const long MaxFileBytes = 16L * 1024 * 1024;
        private const long MaxExpandedBytes = 128L * 1024 * 1024;
        private const long MaxXmlBytes = 64L * 1024 * 1024;
        private const int MaxCells = 500000;

        public static BatchWorkbook Read(string filename, string csvEncoding = "auto")
        {
            if (string.IsNullOrWhiteSpace(filename)) throw new ArgumentException("请先选择数据文件。");
            string extension = Path.GetExtension(filename).ToLowerInvariant();
            if (extension == ".xls") throw new InvalidDataException("暂不支持旧版 .xls，请用 Excel 另存为 .xlsx 或 CSV 后导入。");
            if (extension != ".xlsx" && extension != ".csv") throw new InvalidDataException("请选择 .xlsx 或 .csv 数据文件。");
            using (var stream = new FileStream(filename, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                if (stream.Length == 0) throw new InvalidDataException("数据文件为空。");
                if (stream.Length > MaxFileBytes) throw new InvalidDataException("数据文件超过16 MiB导入上限。");
                BatchWorkbook result = extension == ".csv" ? ReadCsv(stream, csvEncoding) : ReadXlsx(stream);
                result.SourceName = Path.GetFileName(filename);
                return result;
            }
        }

        private static BatchWorkbook ReadCsv(Stream stream, string requested)
        {
            byte[] bytes = new byte[checked((int)stream.Length)];
            int read = 0;
            while (read < bytes.Length) { int n = stream.Read(bytes, read, bytes.Length - read); if (n == 0) throw new EndOfStreamException(); read += n; }
            Encoding encoding;
            int offset = 0;
            string choice = (requested ?? "auto").ToLowerInvariant();
            if (choice == "gb18030") encoding = Encoding.GetEncoding(54936, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);
            else if (choice == "utf8" || choice == "utf-8") { encoding = new UTF8Encoding(false, true); if (Starts(bytes, 0xEF, 0xBB, 0xBF)) offset = 3; }
            else if (choice == "auto")
            {
                if (Starts(bytes, 0xFF, 0xFE, 0, 0)) { encoding = new UTF32Encoding(false, false, true); offset = 4; }
                else if (Starts(bytes, 0, 0, 0xFE, 0xFF)) { encoding = new UTF32Encoding(true, false, true); offset = 4; }
                else if (Starts(bytes, 0xEF, 0xBB, 0xBF)) { encoding = new UTF8Encoding(false, true); offset = 3; }
                else if (Starts(bytes, 0xFF, 0xFE)) { encoding = new UnicodeEncoding(false, false, true); offset = 2; }
                else if (Starts(bytes, 0xFE, 0xFF)) { encoding = new UnicodeEncoding(true, false, true); offset = 2; }
                else encoding = new UTF8Encoding(false, true);
            }
            else throw new ArgumentException("CSV编码请选择自动、UTF-8或GB18030。");
            string text;
            try { text = encoding.GetString(bytes, offset, bytes.Length - offset); }
            catch (DecoderFallbackException) { throw new InvalidDataException("CSV编码无法识别。请明确选择GB18030，或另存为UTF-8 CSV再导入。"); }
            if (text.IndexOf('\0') >= 0) throw new InvalidDataException("CSV含空字符，请核对编码或另存为UTF-8 CSV。");
            var result = new BatchWorkbook { EncodingName = encoding.WebName };
            var sheet = new BatchSheet { Name = "CSV" }; result.Sheets.Add(sheet);
            var fields = new List<string>(); var value = new StringBuilder();
            bool quoted = false, closed = false, started = false;
            int line = 1, sourceLine = 1, cells = 0;
            Action addField = () => {
                CheckCell(value.ToString()); fields.Add(value.ToString()); value.Clear();
                if (fields.Count > MaxColumns) throw new InvalidDataException("CSV超过256列导入上限。");
                quoted = false; closed = false; started = false;
            };
            Action addRow = () => {
                addField(); cells += fields.Count;
                if (sheet.Rows.Count >= MaxRows || cells > MaxCells) throw new InvalidDataException("CSV超过10000行或500000单元格导入上限。");
                sheet.Rows.Add(new BatchRow { SourceRow = sourceLine, Values = fields.ToArray() });
                sheet.ColumnCount = Math.Max(sheet.ColumnCount, fields.Count); fields.Clear();
            };
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (quoted)
                {
                    if (c == '"') { if (i + 1 < text.Length && text[i + 1] == '"') { value.Append('"'); i++; } else { quoted = false; closed = true; } }
                    else { value.Append(c); if (c == '\r') { if (i + 1 < text.Length && text[i + 1] == '\n') value.Append(text[++i]); line++; } else if (c == '\n') line++; }
                }
                else if (c == ',') addField();
                else if (c == '\r' || c == '\n') { addRow(); if (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n') i++; line++; sourceLine = line; }
                else if (c == '"' && !started && !closed && value.Length == 0) { quoted = true; started = true; }
                else if (closed || c == '"') throw new InvalidDataException("CSV第" + line + "行引号格式不正确。");
                else { value.Append(c); started = true; }
                if (value.Length > MaxCellLength) throw new InvalidDataException("CSV第" + sourceLine + "行单元格超过32768字符。");
            }
            if (quoted) throw new InvalidDataException("CSV第" + sourceLine + "行引号未闭合。");
            if (value.Length > 0 || started || closed || fields.Count > 0) addRow();
            if (sheet.Rows.Count == 0) throw new InvalidDataException("CSV没有可读取的行。");
            return result;
        }
        private static bool Starts(byte[] data, params byte[] prefix) { return data.Length >= prefix.Length && prefix.Select((b, i) => data[i] == b).All(x => x); }

        private static BatchWorkbook ReadXlsx(Stream stream)
        {
            var result = new BatchWorkbook { EncodingName = "OpenXML" };
            try
            {
                using (var zip = new ZipArchive(stream, ZipArchiveMode.Read, true))
                {
                    var entries = new Dictionary<string, ZipArchiveEntry>(StringComparer.OrdinalIgnoreCase);
                    long total = 0;
                    if (zip.Entries.Count > 2048) throw new InvalidDataException("Excel压缩包条目过多。");
                    foreach (var entry in zip.Entries)
                    {
                        string name = entry.FullName;
                        if (name.EndsWith("/", StringComparison.Ordinal)) continue;
                        if (string.IsNullOrEmpty(name) || name.IndexOf('\\') >= 0 || name.StartsWith("/", StringComparison.Ordinal) || name.IndexOf(':') >= 0 || name.Split('/').Any(p => p == ".." || p == "." || p.Length == 0))
                            throw new InvalidDataException("Excel压缩包含不安全路径。");
                        if (!entries.TryAddCompat(name, entry)) throw new InvalidDataException("Excel压缩包含重复条目。");
                        if (((entry.ExternalAttributes >> 16) & 0xF000) == 0xA000) throw new InvalidDataException("Excel压缩包含链接条目。");
                        if (entry.Length > MaxXmlBytes || (total += entry.Length) > MaxExpandedBytes) throw new InvalidDataException("Excel解压数据超过导入上限。");
                        if (name.EndsWith("vbaProject.bin", StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("请将含宏工作簿另存为普通.xlsx后导入。");
                    }
                    var book = LoadXml(entries, "xl/workbook.xml");
                    var rels = LoadXml(entries, "xl/_rels/workbook.xml.rels");
                    var relationship = new Dictionary<string, XElement>(StringComparer.Ordinal);
                    foreach (var item in rels.Root.Elements().Where(e => e.Name.LocalName == "Relationship"))
                    {
                        string id = Attr(item, "Id");
                        if (string.IsNullOrEmpty(id) || relationship.ContainsKey(id)) throw new InvalidDataException("Excel工作表关系重复或缺失。");
                        relationship.Add(id, item);
                    }
                    var strings = new List<string>();
                    if (entries.ContainsKey("xl/sharedStrings.xml"))
                        foreach (var si in LoadXml(entries, "xl/sharedStrings.xml").Root.Elements().Where(x => x.Name.LocalName == "si"))
                        { string s = TextRuns(si); CheckCell(s); if (strings.Count >= MaxCells) throw new InvalidDataException("Excel共享字符串过多。"); strings.Add(s); }
                    var styles = ReadStyles(entries);
                    bool date1904 = book.Descendants().Any(x => x.Name.LocalName == "workbookPr" && (Attr(x, "date1904") == "1" || Attr(x, "date1904") == "true"));
                    int allCells = 0;
                    foreach (var sheet in book.Descendants().Where(x => x.Name.LocalName == "sheet"))
                    {
                        if (result.Sheets.Count >= 64) throw new InvalidDataException("Excel工作表超过64张上限。");
                        string rid = sheet.Attributes().Where(a => a.Name.LocalName == "id").Select(a => a.Value).FirstOrDefault();
                        XElement rel;
                        if (rid == null || !relationship.TryGetValue(rid, out rel) || !Attr(rel, "Type").EndsWith("/worksheet", StringComparison.Ordinal)) throw new InvalidDataException("Excel工作表关系无效。");
                        if (string.Equals(Attr(rel, "TargetMode"), "External", StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("不支持外部工作表，请先将数据保存到本工作簿。");
                        string path = ResolvePart("xl/workbook.xml", Attr(rel, "Target"));
                        var output = new BatchSheet { Name = Attr(sheet, "name") };
                        ReadSheet(LoadXml(entries, path), output, strings, styles, date1904, ref allCells);
                        result.Sheets.Add(output);
                    }
                    if (result.Sheets.Count == 0) throw new InvalidDataException("Excel没有可读取的工作表。");
                    int warnings = result.Sheets.Sum(s => s.Rows.Sum(r => r.Warnings.Count));
                    if (warnings > 0) result.Warnings.Add("有" + warnings + "项Excel单元格提示，请核对源行：公式仅读取已保存缓存；数值精度及显示格式需要复核。");
                    if (entries.Keys.Any(k => k.StartsWith("xl/externalLinks/", StringComparison.OrdinalIgnoreCase))) result.Warnings.Add("工作簿包含外部链接；未访问或刷新外部数据，仅使用文件内已保存值。");
                    result.Warnings.Add("编号等字段建议在Excel中设为文本。超过15位的Excel数值可能已丢失精度，导入无法恢复。");
                    return result;
                }
            }
            catch (InvalidDataException) { throw; }
            catch (Exception ex) when (ex is XmlException || ex is FormatException || ex is OverflowException || ex is ArgumentException)
            { throw new InvalidDataException("Excel内容损坏或格式不受支持，请另存为.xlsx或CSV后重试。", ex); }
        }

        private static void ReadSheet(XDocument doc, BatchSheet output, List<string> strings, List<string> styles, bool date1904, ref int allCells)
        {
            int previousRow = 0;
            foreach (var row in doc.Descendants().Where(e => e.Name.LocalName == "sheetData").Elements().Where(e => e.Name.LocalName == "row"))
            {
                int source = ParsePositive(Attr(row, "r"), previousRow + 1);
                if (source <= previousRow || source > 1048576) throw new InvalidDataException("Excel行号重复或无效。");
                previousRow = source;
                if (output.Rows.Count >= MaxRows) throw new InvalidDataException("每张工作表最多导入10000行。");
                var result = new BatchRow { SourceRow = source }; var cells = new List<string>(); int previousColumn = -1;
                foreach (var cell in row.Elements().Where(e => e.Name.LocalName == "c"))
                {
                    if (++allCells > MaxCells) throw new InvalidDataException("Excel超过500000单元格导入上限。");
                    string address = Attr(cell, "r"); int col = previousColumn + 1;
                    if (address.Length > 0)
                    {
                        var match = Regex.Match(address, "^([A-Z]{1,3})([1-9][0-9]{0,6})$", RegexOptions.CultureInvariant);
                        if (!match.Success || int.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture) != source) throw new InvalidDataException("Excel单元格坐标与行号不一致。");
                        col = 0; foreach (char c in match.Groups[1].Value) col = checked(col * 26 + c - 'A' + 1); col--;
                    }
                    if (col <= previousColumn || col >= MaxColumns) throw new InvalidDataException("Excel列号重复或超过256列上限。");
                    while (cells.Count < col) cells.Add("");
                    string location = "第" + source + "行第" + (col + 1) + "列";
                    string type = Attr(cell, "t"), raw = Child(cell, "v")?.Value;
                    bool formula = Child(cell, "f") != null;
                    if (formula)
                    {
                        if (raw == null || (raw.Length == 0 && type != "str")) throw new InvalidDataException(location + "公式没有已保存的计算结果，请用Excel重新计算并保存，或转为值后导入。");
                        result.Warnings.Add(location + "为公式缓存，导入不会重新计算，请核对是否最新。");
                    }
                    string value = "";
                    if (type == "s") { int index; if (!int.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out index) || index < 0 || index >= strings.Count) throw new InvalidDataException(location + "共享字符串索引无效。"); value = strings[index]; }
                    else if (type == "inlineStr") value = TextRuns(Child(cell, "is"));
                    else if (type == "e") throw new InvalidDataException(location + "包含Excel错误值，请修正源文件。");
                    else if (type == "b") { if (raw != "0" && raw != "1") throw new InvalidDataException(location + "布尔值无效。"); value = raw == "1" ? "TRUE" : "FALSE"; }
                    else if (type == "str" || type == "d") value = DecodeExcelString(raw ?? "");
                    else if (type == "" || type == "n")
                    {
                        value = raw ?? "";
                        if (value.Length > 0)
                        {
                            double number;
                            if (!double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out number) || double.IsNaN(number) || double.IsInfinity(number)) throw new InvalidDataException(location + "数值无效。");
                            int style = 0;
                            string styleText = Attr(cell, "s");
                            if (styleText.Length > 0 && (!int.TryParse(styleText, NumberStyles.None, CultureInfo.InvariantCulture, out style) || style < 0 || style >= styles.Count)) throw new InvalidDataException(location + "格式索引无效。");
                            string format = style < styles.Count ? styles[style] : "General";
                            value = FormatNumber(value, number, format, date1904, result.Warnings, location);
                        }
                    }
                    else throw new InvalidDataException(location + "含不支持的单元格类型。");
                    CheckCell(value); cells.Add(value); previousColumn = col;
                }
                output.ColumnCount = Math.Max(output.ColumnCount, cells.Count); result.Values = cells.ToArray(); output.Rows.Add(result);
            }
        }

        private static string FormatNumber(string raw, double number, string format, bool date1904, List<string> warnings, string location)
        {
            string significant = raw.Replace("-", "").Replace("+", "").Replace(".", "").TrimStart('0');
            if (Math.Abs(number) >= 1e15 || significant.TakeWhile(char.IsDigit).Count() > 15) warnings.Add(location + "数值超过15位有效数字，请核对Excel是否已丢失精度并改用文本。");
            string first = format.Split(';')[0];
            string visible = Regex.Replace(first, "\"[^\"]*\"|\\\\.|\\[[^\\]]*\\]", "").ToLowerInvariant();
            bool date = Regex.IsMatch(visible, "[yd]") || (visible.Contains("m") && (visible.Contains("h") || visible.Contains("s")));
            bool duration = Regex.IsMatch(first, "\\[[hms]+\\]", RegexOptions.IgnoreCase);
            if (date && !duration)
            {
                try
                {
                    if (!date1904 && number >= 60 && number < 61) throw new InvalidDataException(location + "为Excel虚构的1900-02-29，请将该日期转为文本后导入。");
                    double oa = date1904 ? number + 1462 : number < 60 ? number + 1 : number;
                    DateTime value = DateTime.FromOADate(oa);
                    bool time = visible.Contains("h") || visible.Contains("s");
                    string output = visible.IndexOfAny(new[] { 'y', 'd' }) >= 0 ? value.ToString(time ? "yyyy-MM-dd HH:mm:ss" : "yyyy-MM-dd", CultureInfo.InvariantCulture) : value.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
                    warnings.Add(location + "日期/时间统一为" + (time ? "ISO日期时间或24小时制" : "yyyy-MM-dd") + "，请核对模板需要的格式。");
                    return output;
                }
                catch (ArgumentException) { throw new InvalidDataException(location + "日期超出支持范围。"); }
            }
            decimal dec;
            if (Regex.IsMatch(first, "^0{1,32}$") && decimal.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out dec) && decimal.Truncate(dec) == dec)
                return dec.ToString(first, CultureInfo.InvariantCulture);
            if (format != "General" && format != "@" && format != "0") warnings.Add(location + "数值显示格式未自动转换，保留文件中的原始数值；需特定显示请在Excel中转为文本。");
            return raw;
        }
        private static List<string> ReadStyles(Dictionary<string, ZipArchiveEntry> entries)
        {
            var formats = new Dictionary<int, string> { { 0, "General" }, { 1, "0" }, { 14, "yyyy-mm-dd" }, { 15, "d-mmm-yy" }, { 16, "d-mmm" }, { 17, "mmm-yy" }, { 18, "h:mm" }, { 19, "h:mm:ss" }, { 20, "h:mm" }, { 21, "h:mm:ss" }, { 22, "yyyy-mm-dd h:mm" }, { 45, "mm:ss" }, { 46, "[h]:mm:ss" }, { 47, "mm:ss.0" }, { 49, "@" } };
            var output = new List<string>();
            if (!entries.ContainsKey("xl/styles.xml")) { output.Add("General"); return output; }
            var styles = LoadXml(entries, "xl/styles.xml");
            foreach (var item in styles.Descendants().Where(e => e.Name.LocalName == "numFmt"))
            { int id; if (!int.TryParse(Attr(item, "numFmtId"), NumberStyles.None, CultureInfo.InvariantCulture, out id)) throw new InvalidDataException("Excel数值格式ID无效。"); formats[id] = Attr(item, "formatCode"); }
            foreach (var item in styles.Descendants().Where(e => e.Name.LocalName == "cellXfs").Elements().Where(e => e.Name.LocalName == "xf"))
            { int id; if (!int.TryParse(Attr(item, "numFmtId"), NumberStyles.None, CultureInfo.InvariantCulture, out id)) throw new InvalidDataException("Excel数值格式无效。"); string format; output.Add(formats.TryGetValue(id, out format) ? format : "unsupported"); if (output.Count > 65536) throw new InvalidDataException("Excel格式过多。"); }
            if (output.Count == 0) output.Add("General"); return output;
        }
        private static XDocument LoadXml(Dictionary<string, ZipArchiveEntry> entries, string name)
        {
            ZipArchiveEntry entry;
            if (!entries.TryGetValue(name, out entry)) throw new InvalidDataException("Excel缺少必要内容：" + name);
            using (var stream = entry.Open())
            using (var reader = XmlReader.Create(stream, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = MaxXmlBytes, MaxCharactersFromEntities = 0 }))
            { var doc = XDocument.Load(reader, LoadOptions.PreserveWhitespace); if (doc.Root == null) throw new InvalidDataException("Excel XML缺少根节点。"); return doc; }
        }
        private static string ResolvePart(string source, string target)
        {
            if (string.IsNullOrEmpty(target) || target.IndexOfAny(new[] { '\\', ':', '?', '#' }) >= 0 || target.IndexOf('%') >= 0) throw new InvalidDataException("Excel工作表路径无效。");
            var parts = new List<string>();
            if (!target.StartsWith("/", StringComparison.Ordinal)) parts.AddRange(source.Split('/').Take(source.Split('/').Length - 1));
            foreach (string part in target.Split('/'))
            { if (part.Length == 0 || part == ".") continue; if (part == "..") { if (parts.Count == 0) throw new InvalidDataException("Excel工作表路径越界。"); parts.RemoveAt(parts.Count - 1); } else parts.Add(part); }
            return string.Join("/", parts);
        }
        private static string Attr(XElement e, string name) { return e.Attribute(name)?.Value ?? ""; }
        private static XElement Child(XElement e, string name) { return e.Elements().FirstOrDefault(c => c.Name.LocalName == name); }
        private static string TextRuns(XElement e) { return e == null ? "" : DecodeExcelString(string.Concat(e.Descendants().Where(t => t.Name.LocalName == "t" && !t.Ancestors().Any(a => a.Name.LocalName == "rPh")).Select(t => t.Value))); }
        private static string DecodeExcelString(string value) { return Regex.Replace(value, "_x([0-9A-Fa-f]{4})_", m => ((char)int.Parse(m.Groups[1].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture)).ToString()); }
        private static void CheckCell(string value) { if (value.Length > MaxCellLength || value.IndexOf('\0') >= 0) throw new InvalidDataException("单元格超过32768字符或含空字符。"); }
        private static int ParsePositive(string raw, int fallback) { int value; if (raw.Length == 0) return fallback; if (!int.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out value) || value <= 0) throw new InvalidDataException("Excel行号无效。"); return value; }
        private static bool TryAddCompat<T>(this Dictionary<string, T> map, string key, T value) { if (map.ContainsKey(key)) return false; map.Add(key, value); return true; }
    }
}
