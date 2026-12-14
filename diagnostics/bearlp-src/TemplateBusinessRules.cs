using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Xml.Serialization;

namespace bearlp
{
    public enum BusinessRuleKind { Concatenate, DateFormat }
    public enum RuleConditionOperator { None, Equals, NotEquals, IsEmpty, IsNotEmpty }

    public sealed class BusinessFieldRule
    {
        [XmlAttribute] public string TargetField { get; set; }
        [XmlAttribute] public BusinessRuleKind Kind { get; set; }
        [XmlAttribute] public string Expression { get; set; }
        [XmlAttribute] public string SourceField { get; set; }
        [XmlAttribute] public string DateFormat { get; set; }
        public BusinessFieldRule Clone() { return (BusinessFieldRule)MemberwiseClone(); }
    }

    /// <summary>Bounded, declarative field transforms. No script execution, I/O, network or implicit current date.</summary>
    public static class TemplateBusinessRules
    {
        public const int MaximumRules = 64;
        public const int MaximumExpressionLength = 4096;
        public const int MaximumValueLength = 32768;
        private static readonly string[] OutputFormats = {
            "yyyy-MM-dd", "yyyyMMdd", "yyMMdd", "yyyy/MM/dd", "yyyy年MM月dd日",
            "yyyy-MM-dd HH:mm:ss", "yyyyMMddHHmmss", "HH:mm:ss"
        };
        private static readonly string[] InputFormats = {
            "yyyy-MM-dd", "yyyyMMdd", "yyyy/MM/dd", "yyyy-MM-dd HH:mm:ss",
            "yyyy-MM-dd'T'HH:mm:ss", "yyyy-MM-dd'T'HH:mm:ss.FFFFFFF",
            "yyyy-MM-dd'T'HH:mm:sszzz", "yyyy-MM-dd'T'HH:mm:ss.FFFFFFFzzz",
            "yyyy-MM-dd'T'HH:mm:ss'Z'", "yyyy-MM-dd'T'HH:mm:ss.FFFFFFF'Z'"
        };
        public static string[] DateOutputFormats { get { return (string[])OutputFormats.Clone(); } }
        public static bool HasRules(GenericLabelLayout layout)
        {
            return layout != null && (TypedFieldValues.HasTypedFields(layout) || (layout.Rules?.Length ?? 0) != 0 ||
                (layout.Objects ?? new GenericLabelObject[0]).Any(o => o != null && o.VisibleWhenOperator != RuleConditionOperator.None));
        }

        private sealed class Token
        {
            internal bool Field;
            internal string Value;
            internal int Start, Length;
        }
        private sealed class Structure
        {
            internal readonly Dictionary<string, BusinessFieldRule> Rules = new Dictionary<string, BusinessFieldRule>(StringComparer.Ordinal);
            internal readonly Dictionary<string, List<Token>> Tokens = new Dictionary<string, List<Token>>(StringComparer.Ordinal);
            internal readonly Dictionary<string, TemplateFieldDefinition> Definitions = new Dictionary<string, TemplateFieldDefinition>(StringComparer.Ordinal);
            internal readonly HashSet<string> Known = new HashSet<string>(StringComparer.Ordinal);
            internal readonly Dictionary<GenericLabelObject, GenericLabelObject> CaptionParents = new Dictionary<GenericLabelObject, GenericLabelObject>();
            internal GenericLabelObject[] Objects;
        }

        public static string Validate(GenericLabelLayout layout)
        {
            try { Describe(layout); return null; }
            catch (Exception error) when (error is ArgumentException || error is InvalidOperationException)
            { return error.Message; }
        }

        private static void Key(string key, string title)
        {
            if (string.IsNullOrWhiteSpace(key) || key.Length > 128 || key != key.Trim() || key.Any(char.IsControl) || key.IndexOfAny(new[] { '{', '}' }) >= 0)
                throw new InvalidOperationException(title + "须为1～128字符的字段键，不能含花括号、控制字符或首尾空白。");
        }
        private static List<Token> Parse(string expression)
        {
            if (expression == null || expression.Length > MaximumExpressionLength)
                throw new InvalidOperationException("拼接表达式不能为空值且最多4096字符。");
            var result = new List<Token>(); var literal = new StringBuilder();
            Action flush = () => { if (literal.Length > 0) { result.Add(new Token { Value = literal.ToString() }); literal.Clear(); } };
            for (int i = 0; i < expression.Length; i++)
            {
                char c = expression[i];
                if (c == '{')
                {
                    if (i + 1 < expression.Length && expression[i + 1] == '{') { literal.Append('{'); i++; continue; }
                    flush(); int end = expression.IndexOf('}', i + 1);
                    if (end < 0) throw new InvalidOperationException("拼接表达式的字段花括号未闭合。");
                    string field = expression.Substring(i + 1, end - i - 1); Key(field, "拼接引用");
                    result.Add(new Token { Field = true, Value = field, Start = i, Length = end - i + 1 }); i = end;
                }
                else if (c == '}')
                {
                    if (i + 1 < expression.Length && expression[i + 1] == '}') { literal.Append('}'); i++; }
                    else throw new InvalidOperationException("拼接表达式含未配对的右花括号；固定花括号请写成 {{ 或 }}。");
                }
                else literal.Append(c);
            }
            flush();
            if (result.Count(t => t.Field) > 128) throw new InvalidOperationException("单条拼接规则最多引用128次字段。");
            return result;
        }

        private static Structure Describe(GenericLabelLayout layout)
        {
            if (layout == null) throw new ArgumentNullException(nameof(layout));
            var s = new Structure { Objects = layout.Objects ?? new GenericLabelObject[0] };
            var definitions = layout.Fields ?? new TemplateFieldDefinition[0];
            if (definitions.Length > 512) throw new InvalidOperationException("业务规则模板最多512个字段定义。");
            foreach (var field in definitions)
            {
                if (field == null) throw new InvalidOperationException("业务规则包含空字段定义。");
                string typedError = TypedFieldValues.ValidateDefinition(field); if (typedError != null) throw new InvalidOperationException(typedError);
                Key(field.Key, "字段定义");
                if (s.Definitions.ContainsKey(field.Key)) throw new InvalidOperationException("字段键重复：" + field.Key);
                s.Definitions.Add(field.Key, field); s.Known.Add(field.Key);
            }
            foreach (var obj in s.Objects)
                if (obj != null && !string.IsNullOrWhiteSpace(obj.Field)) s.Known.Add(obj.Field);
            var rules = layout.Rules ?? new BusinessFieldRule[0];
            if (rules.Length > MaximumRules) throw new InvalidOperationException("计算字段规则最多64条。");
            foreach (var rule in rules)
            {
                if (rule == null) throw new InvalidOperationException("计算字段规则不能为null。");
                Key(rule.TargetField, "计算目标字段");
                if (!s.Known.Contains(rule.TargetField)) throw new InvalidOperationException("计算目标字段未定义：" + rule.TargetField);
                if (s.Rules.ContainsKey(rule.TargetField)) throw new InvalidOperationException("同一字段不能有多条计算规则：" + rule.TargetField);
                if (rule.Kind != BusinessRuleKind.Concatenate && rule.Kind != BusinessRuleKind.DateFormat)
                    throw new InvalidOperationException("计算规则处理方式无效：" + rule.TargetField);
                if ((rule.Expression?.Length ?? 0) > MaximumExpressionLength || (rule.DateFormat?.Length ?? 0) > 64 || (rule.SourceField?.Length ?? 0) > 128)
                    throw new InvalidOperationException("计算规则内容超过长度上限：" + rule.TargetField);
                if (rule.Kind == BusinessRuleKind.Concatenate) s.Tokens.Add(rule.TargetField, Parse(rule.Expression));
                else
                {
                    Key(rule.SourceField, "日期来源字段");
                    if (!OutputFormats.Contains(rule.DateFormat, StringComparer.Ordinal))
                        throw new InvalidOperationException("日期输出格式不受支持：" + rule.TargetField + "。请从明确的日期格式中选择。");
                }
                s.Rules.Add(rule.TargetField, rule);
            }
            foreach (var rule in rules)
                foreach (string dependency in Dependencies(s, rule.TargetField))
                    if (!s.Known.Contains(dependency)) throw new InvalidOperationException("计算字段 " + rule.TargetField + " 引用未定义字段：" + dependency);
            var visited = new HashSet<string>(StringComparer.Ordinal); var stack = new HashSet<string>(StringComparer.Ordinal);
            foreach (string field in s.Rules.Keys) Visit(s, field, visited, stack);
            foreach (var obj in s.Objects.Concat(layout.ReferenceObjects ?? new GenericLabelObject[0]))
            {
                if (obj == null) continue;
                if (obj.VisibleWhenOperator < RuleConditionOperator.None || obj.VisibleWhenOperator > RuleConditionOperator.IsNotEmpty)
                    throw new InvalidOperationException("对象显示条件无效：" + obj.Id);
                if ((obj.VisibleWhenValue?.Length ?? 0) > MaximumValueLength) throw new InvalidOperationException("对象条件比较值过长：" + obj.Id);
                if (obj.VisibleWhenOperator == RuleConditionOperator.None) continue;
                Key(obj.VisibleWhenField, "条件字段");
                if (!s.Known.Contains(obj.VisibleWhenField)) throw new InvalidOperationException("对象 " + obj.Id + " 的条件字段未定义：" + obj.VisibleWhenField);
            }
            foreach (var obj in s.Objects)
            {
                if (obj == null || string.IsNullOrEmpty(obj.BarcodeCaptionFor)) continue;
                var parent = s.Objects.FirstOrDefault(o => o != null && o.Id == obj.BarcodeCaptionFor && o.IsLinearBarcode);
                if (obj.Type != GenericObjectType.Text || parent == null)
                    throw new InvalidOperationException("码下文字「" + obj.Id + "」需要关联一维条码。");
                s.CaptionParents.Add(obj, parent);
            }
            return s;
        }
        private static IEnumerable<string> Dependencies(Structure s, string target)
        {
            var rule = s.Rules[target];
            return rule.Kind == BusinessRuleKind.DateFormat ? new[] { rule.SourceField } : s.Tokens[target].Where(t => t.Field).Select(t => t.Value);
        }
        private static void Visit(Structure s, string key, HashSet<string> visited, HashSet<string> stack)
        {
            if (visited.Contains(key)) return;
            if (!stack.Add(key)) throw new InvalidOperationException("计算字段存在循环依赖：" + key);
            foreach (string dependency in Dependencies(s, key)) if (s.Rules.ContainsKey(dependency)) Visit(s, dependency, visited, stack);
            stack.Remove(key); visited.Add(key);
        }
        private static void Roots(Structure s, string field, ISet<string> seen, List<string> result)
        {
            if (!seen.Add(field)) return;
            if (s.Rules.ContainsKey(field)) foreach (string dependency in Dependencies(s, field)) Roots(s, dependency, seen, result);
            else result.Add(field);
        }
        private static void ConditionRoots(Structure s, GenericLabelObject obj, ISet<string> seen, List<string> result)
        {
            GenericLabelObject parent;
            if (s.CaptionParents.TryGetValue(obj, out parent) && parent.VisibleWhenOperator != RuleConditionOperator.None)
                Roots(s, parent.VisibleWhenField, seen, result);
            if (obj.VisibleWhenOperator != RuleConditionOperator.None) Roots(s, obj.VisibleWhenField, seen, result);
        }
        private static bool Unconditional(Structure s, GenericLabelObject obj)
        {
            if (!obj.Printable || obj.VisibleWhenOperator != RuleConditionOperator.None) return false;
            GenericLabelObject parent;
            return !s.CaptionParents.TryGetValue(obj, out parent) || (parent.Printable && parent.VisibleWhenOperator == RuleConditionOperator.None);
        }
        public static IEnumerable<string> InputFieldNames(GenericLabelLayout layout)
        {
            var s = Describe(layout); var result = new List<string>(); var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var obj in s.Objects)
            {
                if (obj == null || !obj.Printable) continue;
                ConditionRoots(s, obj, seen, result);
                if (!obj.IsGraphic && !string.IsNullOrWhiteSpace(obj.Field)) Roots(s, obj.Field, seen, result);
            }
            return result;
        }
        public static IEnumerable<string> ReferencedFields(GenericLabelLayout layout)
        {
            var s = Describe(layout); var result = new HashSet<string>(StringComparer.Ordinal);
            foreach (string key in s.Rules.Keys) { result.Add(key); foreach (string dep in Dependencies(s, key)) result.Add(dep); }
            foreach (var obj in s.Objects.Concat(layout.ReferenceObjects ?? new GenericLabelObject[0]))
                if (obj != null && obj.VisibleWhenOperator != RuleConditionOperator.None) result.Add(obj.VisibleWhenField);
            return result.ToArray();
        }
        public static bool RequiredForInput(GenericLabelLayout layout, string key)
        {
            var s = Describe(layout);
            TemplateFieldDefinition defaulted;
            if (s.Definitions.TryGetValue(key, out defaulted) && defaulted.DefaultSource != FieldDefaultSource.None) return false;
            foreach (var obj in s.Objects)
            {
                if (obj == null || obj.IsGraphic || !Unconditional(s, obj) || string.IsNullOrWhiteSpace(obj.Field)) continue;
                var roots = new List<string>(); Roots(s, obj.Field, new HashSet<string>(StringComparer.Ordinal), roots);
                if (!roots.Contains(key, StringComparer.Ordinal)) continue;
                TemplateFieldDefinition definition;
                if (!s.Definitions.TryGetValue(key, out definition) || definition.Required || (obj.Field == key && obj.Type != GenericObjectType.Text)) return true;
            }
            return false;
        }

        private sealed class Evaluation
        {
            private readonly Structure s;
            private readonly LabelData input;
            private readonly Dictionary<string, string> strict = new Dictionary<string, string>(StringComparer.Ordinal);
            private readonly Dictionary<string, string> condition = new Dictionary<string, string>(StringComparer.Ordinal);
            private readonly HashSet<string> resolving = new HashSet<string>(StringComparer.Ordinal);
            internal Evaluation(Structure structure, LabelData data)
            {
                s = structure; input = data ?? throw new ArgumentNullException(nameof(data));
                if ((data.Fields?.Count ?? 0) > 1024) throw new InvalidOperationException("业务规则输入最多1024个字段。");
            }
            internal string Value(string key, bool required)
            {
                if (!s.Known.Contains(key)) throw new InvalidOperationException("业务字段未定义：" + key);
                string value;
                if (strict.TryGetValue(key, out value) || (!required && condition.TryGetValue(key, out value))) return value;
                BusinessFieldRule rule;
                TemplateFieldDefinition definition; s.Definitions.TryGetValue(key, out definition);
                if (s.Rules.TryGetValue(key, out rule))
                {
                    if (!resolving.Add(key)) throw new InvalidOperationException("计算字段存在循环依赖：" + key);
                    try
                    {
                        if (rule.Kind == BusinessRuleKind.Concatenate)
                        {
                            var text = new StringBuilder();
                            foreach (var token in s.Tokens[key])
                            {
                                string piece = token.Field ? Value(token.Value, required) : token.Value;
                                if (text.Length + piece.Length > MaximumValueLength) throw new InvalidOperationException("计算字段超过32768字符：" + key);
                                text.Append(piece);
                            }
                            value = text.ToString();
                        }
                        else
                        {
                            string source = Value(rule.SourceField, required);
                            if (string.IsNullOrWhiteSpace(source)) value = "";
                            else
                            {
                                DateTimeOffset date;
                                TemplateFieldDefinition sourceDefinition;
                                string[] formats = s.Definitions.TryGetValue(rule.SourceField, out sourceDefinition) && sourceDefinition.DataType == FieldDataType.Date
                                    ? InputFormats.Concat(new[] { sourceDefinition.DateFormat }).Distinct().ToArray() : InputFormats;
                                if (!DateTimeOffset.TryParseExact(source, formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out date))
                                    throw new InvalidOperationException("计算字段 " + key + " 的日期来源 " + rule.SourceField + " 无效；请使用 yyyy-MM-dd、yyyyMMdd、yyyy/MM/dd 或完整ISO日期时间。");
                                value = date.ToString(rule.DateFormat, CultureInfo.InvariantCulture);
                            }
                        }
                        if (definition != null && TypedFieldValues.IsConfigured(definition)) value = TypedFieldValues.ResolveValue(definition, value, true, input.JobDate);
                        string supplied;
                        if (input.Fields != null && input.Fields.TryGetValue(key, out supplied) && !string.IsNullOrEmpty(supplied) && supplied != value)
                        {
                            string normalized = definition != null && TypedFieldValues.IsConfigured(definition) ? TypedFieldValues.ResolveValue(definition, supplied, true, input.JobDate) : supplied;
                            if (normalized != value) throw new InvalidOperationException("计算字段 " + key + " 为只读，传入值与规则结果冲突；请仅提供原始来源字段。");
                        }
                    }
                    catch (Exception error) when (error is ArgumentException || error is InvalidOperationException)
                    { throw new InvalidOperationException("计算字段 " + key + " 求值失败：" + error.Message, error); }
                    finally { resolving.Remove(key); }
                }
                else {
                    value = ""; bool supplied = input.Fields != null && input.Fields.TryGetValue(key, out value);
                    value = value ?? "";
                    if (definition != null && TypedFieldValues.IsConfigured(definition)) value = TypedFieldValues.ResolveValue(definition, value, supplied, input.JobDate);
                }
                if (value.Length > MaximumValueLength) throw new InvalidOperationException("业务字段超过32768字符：" + key);
                if (definition != null)
                {
                    var validation = definition.Clone(); if (!required) validation.Required = false;
                    try { validation.ValidateValue(new LabelData { Fields = new Dictionary<string, string>(StringComparer.Ordinal) { { key, value } } }); }
                    catch (Exception error) when (error is ArgumentException || error is InvalidOperationException)
                    { throw new InvalidOperationException("业务字段 " + key + " 校验失败：" + error.Message, error); }
                }
                if (required) strict[key] = value; else condition[key] = value;
                return value;
            }
            internal bool Visible(GenericLabelObject obj)
            {
                if (obj == null || !obj.Printable) return false;
                GenericLabelObject parent;
                if (s.CaptionParents.TryGetValue(obj, out parent) && !Visible(parent)) return false;
                if (obj.VisibleWhenOperator == RuleConditionOperator.None) return true;
                string value = Value(obj.VisibleWhenField, false), comparison = obj.VisibleWhenValue ?? "";
                switch (obj.VisibleWhenOperator)
                {
                    case RuleConditionOperator.Equals: return string.Equals(value, comparison, StringComparison.Ordinal);
                    case RuleConditionOperator.NotEquals: return !string.Equals(value, comparison, StringComparison.Ordinal);
                    case RuleConditionOperator.IsEmpty: return string.IsNullOrWhiteSpace(value);
                    case RuleConditionOperator.IsNotEmpty: return !string.IsNullOrWhiteSpace(value);
                    default: throw new InvalidOperationException("对象显示条件无效：" + obj.Id);
                }
            }
            internal LabelData Prepare()
            {
                foreach (var obj in s.Objects)
                {
                    if (!Visible(obj) || obj.IsGraphic || string.IsNullOrWhiteSpace(obj.Field)) continue;
                    string value = Value(obj.Field, true);
                    TemplateFieldDefinition definition;
                    if (string.IsNullOrWhiteSpace(value) && (!s.Definitions.TryGetValue(obj.Field, out definition) || definition.Required || obj.Type != GenericObjectType.Text))
                        throw new InvalidOperationException("请填写字段 " + obj.Field + "（对象 " + obj.Id + "）。");
                }
                var result = input.Clone(); result.Fields = input.Fields == null ? new Dictionary<string, string>(StringComparer.Ordinal) : new Dictionary<string, string>(input.Fields, StringComparer.Ordinal);
                foreach (var pair in condition) if (NeedsSnapshot(pair.Key)) result.Fields[pair.Key] = pair.Value;
                foreach (var pair in strict) if (NeedsSnapshot(pair.Key)) result.Fields[pair.Key] = pair.Value;
                return result;
            }
            private bool NeedsSnapshot(string key)
            {
                TemplateFieldDefinition field;
                return s.Rules.ContainsKey(key) || (s.Definitions.TryGetValue(key, out field) && TypedFieldValues.IsConfigured(field));
            }
        }

        public static LabelData ResolveData(GenericLabelLayout layout, LabelData data)
        {
            if (layout == null) throw new ArgumentNullException(nameof(layout));
            if (data == null) throw new ArgumentNullException(nameof(data));
            if (!HasRules(layout)) return data.Clone();
            return new Evaluation(Describe(layout), data).Prepare();
        }
        public static string ResolveField(GenericLabelLayout layout, LabelData data, string key)
        { return new Evaluation(Describe(layout), data).Value(key, true); }
        public static bool IsVisible(GenericLabelObject obj, GenericLabelLayout layout, LabelData data)
        {
            if (obj == null || !obj.Printable) return false;
            if (obj.VisibleWhenOperator == RuleConditionOperator.None && (string.IsNullOrEmpty(obj.BarcodeCaptionFor) || !HasRules(layout))) return true;
            return new Evaluation(Describe(layout), data).Visible(obj);
        }
        public static void ValidateData(GenericLabelLayout layout, LabelData data)
        { ResolveData(layout, data); }

        public static void RenameReferences(GenericLabelLayout layout, IDictionary<string, string> renamed)
        {
            if (layout == null || renamed == null) throw new ArgumentNullException();
            foreach (var pair in renamed) Key(pair.Value, "新字段键");
            foreach (var rule in layout.Rules ?? new BusinessFieldRule[0])
            {
                string replacement;
                if (renamed.TryGetValue(rule.TargetField, out replacement)) rule.TargetField = replacement;
                if (!string.IsNullOrEmpty(rule.SourceField) && renamed.TryGetValue(rule.SourceField, out replacement)) rule.SourceField = replacement;
                if (rule.Kind == BusinessRuleKind.Concatenate && rule.Expression != null)
                {
                    string text = rule.Expression;
                    foreach (var token in Parse(text).Where(t => t.Field).OrderByDescending(t => t.Start))
                        if (renamed.TryGetValue(token.Value, out replacement)) text = text.Remove(token.Start, token.Length).Insert(token.Start, "{" + replacement + "}");
                    rule.Expression = text;
                }
            }
            foreach (var obj in (layout.Objects ?? new GenericLabelObject[0]).Concat(layout.ReferenceObjects ?? new GenericLabelObject[0]))
            {
                string replacement;
                if (obj != null && !string.IsNullOrEmpty(obj.VisibleWhenField) && renamed.TryGetValue(obj.VisibleWhenField, out replacement)) obj.VisibleWhenField = replacement;
            }
        }
    }
}
