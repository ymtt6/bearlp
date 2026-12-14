using System;
using System.ComponentModel;
using System.Text.RegularExpressions;
using System.Xml.Serialization;
namespace bearlp
{
    public enum FieldDataType { Text, Integer, Decimal, Date }
    public enum FieldDefaultSource { None, Fixed, JobDate }

    public sealed class TemplateFieldDefinition
    {
        [XmlAttribute] public string Key { get; set; }
        [XmlAttribute] public string DisplayName { get; set; }
        [XmlAttribute] public string Hint { get; set; }
        [XmlAttribute, DefaultValue(true)] public bool Required { get; set; } = true;
        [XmlAttribute] public string Sample { get; set; }
        [XmlAttribute, DefaultValue(0)] public int MaxLength { get; set; }
        [XmlAttribute] public string Pattern { get; set; }
        [XmlAttribute, DefaultValue(FieldDataType.Text)] public FieldDataType DataType { get; set; } = FieldDataType.Text;
        [XmlAttribute] public string MinimumValue { get; set; }
        [XmlAttribute] public string MaximumValue { get; set; }
        [XmlAttribute, DefaultValue(2)] public int DecimalPlaces { get; set; } = 2;
        [XmlAttribute, DefaultValue("yyyy-MM-dd")] public string DateFormat { get; set; } = "yyyy-MM-dd";
        [XmlAttribute, DefaultValue(FieldDefaultSource.None)] public FieldDefaultSource DefaultSource { get; set; } = FieldDefaultSource.None;
        [XmlAttribute] public string DefaultValue { get; set; }
        public TemplateFieldDefinition Clone() { return (TemplateFieldDefinition)MemberwiseClone(); }
        public void ValidateValue(LabelData data)
        {
            string value;
            if (data.Fields == null || !data.Fields.TryGetValue(Key, out value)) value = "";
            value = value ?? "";
            string title = string.IsNullOrWhiteSpace(DisplayName) ? Key : DisplayName;
            if (Required && string.IsNullOrWhiteSpace(value)) throw new InvalidOperationException("请填写字段 " + title);
            if (MaxLength > 0 && value.Length > MaxLength) throw new InvalidOperationException("字段 " + title + " 超过最大长度 " + MaxLength);
            if (value.Length > 0 && !string.IsNullOrEmpty(Pattern) && !Regex.IsMatch(value, "\\A(?:" + Pattern + ")\\z", RegexOptions.None, TimeSpan.FromSeconds(1)))
                throw new InvalidOperationException("字段 " + title + " 不符合格式规则。");
            TypedFieldValues.ValidateValue(this, value);
        }
    }
}
