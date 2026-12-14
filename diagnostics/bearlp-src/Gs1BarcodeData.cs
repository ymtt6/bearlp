using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace bearlp
{
    public sealed class Gs1Element
    {
        public string ApplicationIdentifier { get; private set; }
        public string Value { get; private set; }
        public bool VariableLength { get; private set; }
        internal Gs1Element(string ai, string value, bool variable) { ApplicationIdentifier = ai; Value = value; VariableLength = variable; }
    }

    /// <summary>A bounded subset of GS1 AI element strings. Parentheses are input/HRI only.</summary>
    public sealed class Gs1BarcodeData
    {
        public string EncodedData { get; private set; }
        public string HumanReadable { get; private set; }
        public IList<Gs1Element> Elements { get; private set; }
        public const string SupportedApplicationIdentifiers = "00, 01, 02, 10, 11, 13, 15, 17, 20, 21, 30, 37, 240, 241, 400";
        private sealed class Definition
        {
            internal int Length; internal bool Variable, Numeric, CheckDigit, Date;
            internal Definition(int length, bool variable = false, bool numeric = false, bool checkDigit = false, bool date = false)
            { Length = length; Variable = variable; Numeric = numeric; CheckDigit = checkDigit; Date = date; }
        }
        private static readonly Dictionary<string, Definition> Definitions = new Dictionary<string, Definition>(StringComparer.Ordinal) {
            {"00",new Definition(18,false,true,true)}, {"01",new Definition(14,false,true,true)}, {"02",new Definition(14,false,true,true)},
            {"10",new Definition(20,true)}, {"11",new Definition(6,false,true,false,true)}, {"13",new Definition(6,false,true,false,true)},
            {"15",new Definition(6,false,true,false,true)}, {"17",new Definition(6,false,true,false,true)}, {"20",new Definition(2,false,true)},
            {"21",new Definition(20,true)}, {"30",new Definition(8,true,true)}, {"37",new Definition(8,true,true)},
            {"240",new Definition(30,true)}, {"241",new Definition(30,true)}, {"400",new Definition(30,true)}
        };
        // GS1 CSET 82. Parentheses cannot be represented unambiguously in this
        // deliberately bracketed editor syntax and are rejected in field values.
        private const string Alpha = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz!\"%&'*+,-./:;<=>?_";

        public static Gs1BarcodeData Parse(string value)
        {
            if (string.IsNullOrEmpty(value) || value.Length > 1024) throw new ArgumentException("GS1 请输入不超过1024字符的括号AI格式，例如 (01)04006381333931(10)LOT01。");
            var elements = new List<Gs1Element>(); var seen = new HashSet<string>(StringComparer.Ordinal); int at = 0;
            while (at < value.Length)
            {
                if (elements.Count >= 32 || value[at] != '(') throw new ArgumentException("GS1 只接受逐项 (AI)数据 格式，最多32项；不接受原始FNC1/GS或多余空白。");
                int close = value.IndexOf(')', at + 1);
                if (close < 0 || close - at < 3 || close - at > 5) throw new ArgumentException("GS1 AI括号格式无效。");
                string ai = value.Substring(at + 1, close - at - 1); Definition definition;
                if (!Definitions.TryGetValue(ai, out definition)) throw new ArgumentException("首版尚不支持GS1 AI " + ai + "。支持：" + SupportedApplicationIdentifiers);
                if (!seen.Add(ai)) throw new ArgumentException("GS1 AI不能在同一符号中重复：" + ai);
                int next = value.IndexOf('(', close + 1); if (next < 0) next = value.Length;
                string data = value.Substring(close + 1, next - close - 1);
                if (data.Length == 0 || (definition.Variable ? data.Length > definition.Length : data.Length != definition.Length))
                    throw new ArgumentException("GS1 AI " + ai + (definition.Variable ? " 需要1～" : " 需要") + definition.Length + "位数据。");
                if (data.Any(c => definition.Numeric ? c < '0' || c > '9' : Alpha.IndexOf(c) < 0))
                    throw new ArgumentException("GS1 AI " + ai + (definition.Numeric ? " 只接受数字。" : " 含不支持字符；首版AI值不支持空格、括号、控制字符或非ASCII文字。"));
                if (definition.CheckDigit) ValidateCheckDigit(data, "GS1 AI " + ai);
                if (definition.Date) ValidateDate(data, ai);
                elements.Add(new Gs1Element(ai, data, definition.Variable)); at = next;
            }
            // This product validates only this supported, single-symbol subset;
            // full multi-carrier associations and allocation checks are out of scope.
            if (!seen.Contains("00") && !seen.Contains("01") && !seen.Contains("02")) throw new ArgumentException("首版GS1符号需包含标识键AI 00、01或02。");
            if (seen.Contains("01") && seen.Contains("02")) throw new ArgumentException("同一GS1符号不能同时包含AI 01和02。");
            if (seen.Contains("02") && (!seen.Contains("00") || !seen.Contains("37"))) throw new ArgumentException("首版AI 02需与00和37一起提供，以完整标识物流单元及内含数量。");
            if (seen.Contains("37") && (!seen.Contains("00") || !seen.Contains("02") || seen.Contains("01"))) throw new ArgumentException("AI 37需与00和02关联，不能与01同用。");
            if (seen.Contains("21") && !seen.Contains("01")) throw new ArgumentException("首版AI 21需与AI 01一起提供。");
            if (elements.Any(e => new[] {"10","11","13","15","17","20","30","240","241"}.Contains(e.ApplicationIdentifier)) && !seen.Contains("01") && !seen.Contains("02"))
                throw new ArgumentException("这些GS1属性需与AI 01或02一起提供。");
            var encoded = new StringBuilder(); var hri = new StringBuilder();
            for (int i = 0; i < elements.Count; i++)
            {
                var element = elements[i]; encoded.Append(element.ApplicationIdentifier).Append(element.Value);
                hri.Append('(').Append(element.ApplicationIdentifier).Append(')').Append(element.Value);
                if (element.VariableLength && i + 1 < elements.Count) encoded.Append((char)29);
            }
            return new Gs1BarcodeData { EncodedData = encoded.ToString(), HumanReadable = hri.ToString(), Elements = elements.AsReadOnly() };
        }
        public static char CalculateCheckDigit(string digits)
        {
            if (string.IsNullOrEmpty(digits) || digits.Any(c => c < '0' || c > '9')) throw new ArgumentException("校验位只接受数字。");
            int sum = 0, weight = 3;
            for (int i = digits.Length - 1; i >= 0; i--) { sum += (digits[i] - '0') * weight; weight = 4 - weight; }
            return (char)('0' + (10 - sum % 10) % 10);
        }
        public static void ValidateCheckDigit(string digits, string name)
        {
            if (digits == null || digits.Length < 2 || digits.Any(c => c < '0' || c > '9')) throw new ArgumentException(name + "只接受数字。");
            char expected = CalculateCheckDigit(digits.Substring(0, digits.Length - 1));
            if (digits[digits.Length - 1] != expected) throw new ArgumentException(name + "校验位错误，应为 " + expected + "。");
        }
        private static void ValidateDate(string data, string ai)
        {
            int year = 2000 + int.Parse(data.Substring(0, 2), CultureInfo.InvariantCulture), month = int.Parse(data.Substring(2, 2), CultureInfo.InvariantCulture), day = int.Parse(data.Substring(4, 2), CultureInfo.InvariantCulture);
            // General GS1 syntax permits DD00 (interpreted as the month's last day).
            // Preserve the supplied six digits. Product validation fixes YY to 2000–2099;
            // regulated-healthcare restrictions are outside this general subset.
            if (month < 1 || month > 12 || day < 0 || day > DateTime.DaysInMonth(year, month)) throw new ArgumentException("GS1 AI " + ai + " 日期须为有效YYMMDD（年份按2000～2099校验）；DD=00表示该月末日，原码保留00。医疗用途请填写真实日。");
        }
    }
}
