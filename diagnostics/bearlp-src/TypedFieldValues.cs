using System;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace bearlp
{
    /// <summary>Explicit field types only; never infer numeric/date semantics from a field name or text.</summary>
    public static class TypedFieldValues
    {
        private const int MaximumValueLength = 32768;
        private static readonly string[] Formats = { "yyyy-MM-dd", "yyyyMMdd", "yyyy/MM/dd", "yyyy年MM月dd日" };
        public static string[] DateFormats { get { return (string[])Formats.Clone(); } }

        public static bool IsConfigured(TemplateFieldDefinition field)
        {
            return field != null && (field.DataType != FieldDataType.Text || field.DefaultSource != FieldDefaultSource.None ||
                !string.IsNullOrEmpty(field.MinimumValue) || !string.IsNullOrEmpty(field.MaximumValue) || field.DecimalPlaces != 2 ||
                (!string.IsNullOrEmpty(field.DateFormat) && field.DateFormat != "yyyy-MM-dd") || !string.IsNullOrEmpty(field.DefaultValue));
        }
        public static bool HasTypedFields(GenericLabelLayout layout)
        { return layout != null && (layout.Fields ?? new TemplateFieldDefinition[0]).Any(IsConfigured); }

        public static string ValidateDefinition(TemplateFieldDefinition field)
        {
            try {
                Metadata(field);
                if (field.DefaultSource == FieldDefaultSource.Fixed) {
                    if (field.DefaultValue == null) throw Error(field, "固定默认值未设置；不需要默认值时请选择None。");
                    string value = Normalize(field, field.DefaultValue);
                    var data = new LabelData(); data.Fields[field.Key ?? ""] = value;
                    field.ValidateValue(data);
                }
                return null;
            }
            catch (Exception error) when (error is ArgumentException || error is InvalidOperationException || error is OverflowException || error is RegexMatchTimeoutException)
            { return error.Message; }
        }

        /// <summary>Fill defaults only for an absent key. Explicit empty strings remain empty.</summary>
        public static string ResolveValue(TemplateFieldDefinition field, string raw, bool supplied, DateTime jobDate)
        {
            if (field == null) return raw ?? "";
            Metadata(field);
            string value = supplied ? raw ?? "" : "";
            if (!supplied) {
                if (field.DefaultSource == FieldDefaultSource.Fixed) value = field.DefaultValue ?? "";
                else if (field.DefaultSource == FieldDefaultSource.JobDate) value = jobDate.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            }
            return Normalize(field, value);
        }

        /// <summary>Validate only the type and numeric range; existing required/regex/length rules stay on the definition.</summary>
        public static void ValidateValue(TemplateFieldDefinition field, string raw)
        {
            if (field == null) throw new ArgumentNullException(nameof(field));
            // Legacy text fields do not acquire new length/culture/definition restrictions.
            if (!IsConfigured(field)) return;
            Metadata(field);
            Normalize(field, raw ?? "");
        }

        public static string SampleFor(TemplateFieldDefinition field)
        {
            if (field == null) return "DEMO01";
            Metadata(field);
            if (field.DefaultSource == FieldDefaultSource.Fixed && !string.IsNullOrEmpty(field.DefaultValue)) return Normalize(field, field.DefaultValue);
            if (field.DataType == FieldDataType.Date) return new DateTime(2026, 1, 1).ToString(field.DateFormat, CultureInfo.InvariantCulture);
            if (field.DataType == FieldDataType.Text) return "DEMO01";
            decimal value = 1, bound;
            if (!string.IsNullOrEmpty(field.MinimumValue)) { bound = Number(field, field.MinimumValue); if (value < bound) value = bound; }
            if (!string.IsNullOrEmpty(field.MaximumValue)) { bound = Number(field, field.MaximumValue); if (value > bound) value = bound; }
            return FormatNumber(field, value);
        }

        private static InvalidOperationException Error(TemplateFieldDefinition field, string reason)
        { return new InvalidOperationException("字段 " + (string.IsNullOrWhiteSpace(field?.DisplayName) ? field?.Key : field.DisplayName) + "：" + reason); }

        private static void Metadata(TemplateFieldDefinition field)
        {
            if (field == null) throw new ArgumentNullException(nameof(field));
            if (!Enum.IsDefined(typeof(FieldDataType), field.DataType)) throw Error(field, "不支持的字段类型。");
            if (!Enum.IsDefined(typeof(FieldDefaultSource), field.DefaultSource)) throw Error(field, "不支持的默认值来源。");
            if (field.DecimalPlaces < 0 || field.DecimalPlaces > 28) throw Error(field, "小数位数须为0～28。");
            if ((field.DefaultValue?.Length ?? 0) > MaximumValueLength) throw Error(field, "默认值最多32768字符。");
            if ((field.MinimumValue?.Length ?? 0) > 128 || (field.MaximumValue?.Length ?? 0) > 128) throw Error(field, "最小值/最大值的文本最多128字符。");
            if (field.DefaultSource == FieldDefaultSource.Fixed && field.DefaultValue == null) throw Error(field, "固定默认值未设置；不需要默认值时请选择None。");
            if (field.DefaultSource == FieldDefaultSource.JobDate && field.DataType != FieldDataType.Date) throw Error(field, "本次作业日期默认值只适用于日期字段。");
            if (field.DataType == FieldDataType.Date && !Formats.Contains(field.DateFormat, StringComparer.Ordinal)) throw Error(field, "日期格式须从支持的明确格式中选择。");
            if (field.DataType != FieldDataType.Integer && field.DataType != FieldDataType.Decimal) {
                if (!string.IsNullOrEmpty(field.MinimumValue) || !string.IsNullOrEmpty(field.MaximumValue)) throw Error(field, "最小值/最大值只适用于整数或小数字段。");
                return;
            }
            decimal? min = string.IsNullOrEmpty(field.MinimumValue) ? (decimal?)null : Number(field, field.MinimumValue);
            decimal? max = string.IsNullOrEmpty(field.MaximumValue) ? (decimal?)null : Number(field, field.MaximumValue);
            if (min.HasValue && max.HasValue && min.Value > max.Value) throw Error(field, "最小值不能大于最大值。");
        }

        private static string Normalize(TemplateFieldDefinition field, string raw)
        {
            if (field.DataType == FieldDataType.Text) return raw;
            if (raw.Length == 0) return "";
            if (raw.Length > MaximumValueLength) throw Error(field, "值最多32768字符。");
            if (field.DataType == FieldDataType.Date) {
                DateTime date;
                if (!DateTime.TryParseExact(raw, Formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out date))
                    throw Error(field, "日期无效；请使用yyyy-MM-dd、yyyyMMdd、yyyy/MM/dd或yyyy年MM月dd日。");
                return date.ToString(field.DateFormat, CultureInfo.InvariantCulture);
            }
            decimal number = Number(field, raw);
            if (!string.IsNullOrEmpty(field.MinimumValue) && number < Number(field, field.MinimumValue)) throw Error(field, "小于最小值 " + field.MinimumValue + "。");
            if (!string.IsNullOrEmpty(field.MaximumValue) && number > Number(field, field.MaximumValue)) throw Error(field, "大于最大值 " + field.MaximumValue + "。");
            return FormatNumber(field, number);
        }

        private static string FormatNumber(TemplateFieldDefinition field, decimal number)
        { return number.ToString(field.DataType == FieldDataType.Integer ? "0" : "F" + field.DecimalPlaces, CultureInfo.InvariantCulture); }

        private static decimal Number(TemplateFieldDefinition field, string raw)
        {
            if (raw == null || raw.Length == 0 || raw.Length > MaximumValueLength) throw Error(field, "数值为空或过长。");
            bool negative = raw[0] == '-'; int begin = negative || raw[0] == '+' ? 1 : 0;
            if (begin == raw.Length) throw Error(field, "数值格式无效。");
            int point = -1;
            for (int i = begin; i < raw.Length; i++) {
                char c = raw[i];
                if (c == '.' && point < 0 && field.DataType == FieldDataType.Decimal) point = i;
                else if (c < '0' || c > '9') throw Error(field, "请使用十进制数字；不接受空白、千分符、指数或区域化小数分隔符。");
            }
            if (point == begin || point == raw.Length - 1) throw Error(field, "小数点前后均须有数字。");
            string whole = raw.Substring(begin, (point < 0 ? raw.Length : point) - begin).TrimStart('0');
            string fraction = point < 0 ? "" : raw.Substring(point + 1).TrimEnd('0');
            // Normalize zeros before parsing so decimal.TryParse can never silently round
            // an over-precision input. This also keeps F-format output idempotent.
            if (whole.Length + fraction.Length > 28 || fraction.Length > 28) throw Error(field, "数值精度最多28位，不能舍入或丢失精度。");
            if (field.DataType == FieldDataType.Decimal && fraction.Length > field.DecimalPlaces) throw Error(field, "超出允许的 " + field.DecimalPlaces + " 位小数，不能自动四舍五入。");
            string canonical = (negative ? "-" : "") + (whole.Length == 0 ? "0" : whole) + (fraction.Length == 0 ? "" : "." + fraction);
            decimal value;
            if (!decimal.TryParse(canonical, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out value)) throw Error(field, "数值超出支持范围。");
            return value;
        }
    }
}
