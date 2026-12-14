using System;
using System.Drawing;
using System.Globalization;
using System.Windows.Forms;

namespace bearlp
{
    /// <summary>Input controls preserve invalid/empty data so the shared validator can report it.</summary>
    internal static class TypedFieldInput
    {
        internal static Control Create(TemplateFieldDefinition definition, string value, Action<string> changed)
        {
            if (changed == null) throw new ArgumentNullException(nameof(changed));
            if (definition == null || definition.DataType == FieldDataType.Text) return Text(value, changed);
            var snapshot = definition.Clone();
            if (snapshot.DataType == FieldDataType.Integer || snapshot.DataType == FieldDataType.Decimal) return Number(snapshot, value, changed);
            if (snapshot.DataType == FieldDataType.Date) return Date(snapshot, value, changed);
            return Text(value, changed);
        }
        private static TextBox Text(string value, Action<string> changed)
        {
            var input = new TextBox { Dock = DockStyle.Fill, Text = value ?? "", Margin = new Padding(0, 4, 0, 4) };
            input.TextChanged += (s, e) => changed(input.Text);
            return input;
        }
        private static Control Number(TemplateFieldDefinition definition, string value, Action<string> changed)
        {
            var root = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 3, RowCount = 1, Margin = new Padding(0, 4, 0, 4) };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); root.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 30)); root.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 30));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            var input = new TextBox { Name = "typedNumberText", Dock = DockStyle.Fill, Text = value ?? "", Margin = Padding.Empty };
            var down = new Button { Name = "typedNumberDecrease", Text = "−", Dock = DockStyle.Fill, Margin = new Padding(2, 0, 0, 0), TabStop = false, MinimumSize = new Size(26, 0) };
            var up = new Button { Name = "typedNumberIncrease", Text = "+", Dock = DockStyle.Fill, Margin = new Padding(2, 0, 0, 0), TabStop = false, MinimumSize = new Size(26, 0) };
            root.Controls.Add(input, 0, 0); root.Controls.Add(down, 1, 0); root.Controls.Add(up, 2, 0);
            string description = definition.DataType == FieldDataType.Integer ? UiText.Get("整数；保持空值或原始错误输入，校验后才输出。") : UiText.Get("小数；最多") + definition.DecimalPlaces + UiText.Get("位小数，不会自动四舍五入。");
            if (!string.IsNullOrEmpty(definition.MinimumValue)) description += UiText.Get(" 最小值：") + definition.MinimumValue + "。";
            if (!string.IsNullOrEmpty(definition.MaximumValue)) description += UiText.Get(" 最大值：") + definition.MaximumValue + "。";
            root.AccessibleDescription = input.AccessibleDescription = description;
            var tip = new ToolTip(); tip.SetToolTip(input, description); tip.SetToolTip(up, UiText.Get("增加一个最小单位；超出范围时保留原值")); tip.SetToolTip(down, UiText.Get("减少一个最小单位；超出范围时保留原值")); root.Disposed += (s, e) => tip.Dispose();
            input.TextChanged += (s, e) => changed(input.Text);
            Action<int> step = direction => {
                try {
                    string normalized = string.IsNullOrEmpty(input.Text) ? "0" : TypedFieldValues.ResolveValue(definition, input.Text, true, DateTime.MinValue);
                    decimal number;
                    if (!decimal.TryParse(normalized, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out number)) return;
                    decimal amount = 1m;
                    if (definition.DataType == FieldDataType.Decimal) for (int i = 0; i < definition.DecimalPlaces; i++) amount /= 10m;
                    decimal next = checked(number + direction * amount);
                    string text = TypedFieldValues.ResolveValue(definition, next.ToString(CultureInfo.InvariantCulture), true, DateTime.MinValue);
                    // Validation is explicit: no NumericUpDown clamping or display rounding.
                    TypedFieldValues.ValidateValue(definition, text);
                    input.Text = text;
                } catch (Exception error) when (error is ArgumentException || error is InvalidOperationException || error is OverflowException) {
                    tip.SetToolTip(root, UiText.Get(error.Message)); input.AccessibleDescription = description + UiText.Get(" 当前步进未应用：") + UiText.Get(error.Message);
                }
            };
            up.Click += (s, e) => step(1); down.Click += (s, e) => step(-1);
            return root;
        }
        private static Control Date(TemplateFieldDefinition definition, string value, Action<string> changed)
        {
            DateTime initial = DateTime.MinValue; bool hasValue = !string.IsNullOrEmpty(value);
            if (hasValue) {
                try {
                    string normalized = TypedFieldValues.ResolveValue(definition, value, true, DateTime.MinValue);
                    if (!DateTime.TryParseExact(normalized, definition.DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out initial) || initial < DateTimePicker.MinimumDateTime || initial > DateTimePicker.MaximumDateTime)
                        return InvalidDateText(value, changed, definition.DateFormat);
                } catch (Exception error) when (error is ArgumentException || error is InvalidOperationException) { return InvalidDateText(value, changed, definition.DateFormat); }
            }
            var input = new DateTimePicker { Dock = DockStyle.Fill, Format = DateTimePickerFormat.Custom, CustomFormat = definition.DateFormat,
                ShowCheckBox = true, Margin = new Padding(0, 4, 0, 4), Name = "typedDatePicker" };
            if (hasValue) input.Value = initial;
            input.Checked = hasValue;
            input.AccessibleDescription = UiText.Get("日期格式：") + definition.DateFormat + UiText.Get("。勾选后填写；取消勾选表示显式空值，不会自动补默认日期。");
            var tip = new ToolTip(); tip.SetToolTip(input, input.AccessibleDescription); input.Disposed += (s, e) => tip.Dispose();
            string previous = hasValue ? initial.ToString(definition.DateFormat, CultureInfo.InvariantCulture) : "";
            Action notify = () => {
                string next = input.Checked ? input.Value.ToString(definition.DateFormat, CultureInfo.InvariantCulture) : "";
                if (next == previous) return; previous = next; changed(next);
            };
            input.ValueChanged += (s, e) => notify(); input.CloseUp += (s, e) => notify(); input.KeyUp += (s, e) => notify(); input.MouseUp += (s, e) => notify();
            return input;
        }
        private static Control InvalidDateText(string value, Action<string> changed, string format)
        {
            var input = Text(value, changed); input.AccessibleDescription = UiText.Get("日期原值无法用于日历控件，已原样保留。请输入明确日期；输出格式：") + format + "。";
            var tip = new ToolTip(); tip.SetToolTip(input, input.AccessibleDescription); input.Disposed += (s, e) => tip.Dispose(); return input;
        }
    }
}
