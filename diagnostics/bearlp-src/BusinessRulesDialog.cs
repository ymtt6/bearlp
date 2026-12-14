using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace bearlp
{
    /// <summary>Edits a detached rule draft. Samples never replace the editor's business data.</summary>
    public sealed class BusinessRulesDialog : Form
    {
        private readonly GenericLabelLayout original;
        private readonly DataGridView rules = Grid("businessRulesGrid", false);
        private readonly DataGridView inputs = Grid("businessRuleInputs", false);
        private readonly DataGridView outputs = Grid("businessRuleOutputs", true);
        private readonly TabControl tabs = new TabControl { Name = "businessRulesTabs", Dock = DockStyle.Fill };
        private readonly TextBox feedback = new TextBox { Name = "businessRulesFeedback", ReadOnly = true, Multiline = true, ScrollBars = ScrollBars.Vertical, Dock = DockStyle.Fill, BorderStyle = BorderStyle.None, BackColor = Theme.Background };
        private readonly Button add = Button("businessRuleAdd", UiText.Get("新增规则"));
        private readonly Button remove = Button("businessRuleDelete", UiText.Get("删除所选"));
        private readonly Button clear = Button("businessRulesClear", UiText.Get("清空规则"));
        private readonly Button preview = Button("businessRulesPreview", UiText.Get("运行样例预演"));
        private readonly Button save = Button("businessRulesSave", UiText.Get("保存业务规则"), true);
        private readonly Button cancel = Button("businessRulesCancel", UiText.Get("取消"));
        private readonly Dictionary<string, string> sampleValues = new Dictionary<string, string>(StringComparer.Ordinal);
        private bool refreshing;
        private readonly DateTime previewJobDate = DateTime.Today;
        private BusinessFieldRule[] accepted;

        public BusinessRulesDialog(GenericLabelLayout layout)
        {
            if (layout == null) throw new ArgumentNullException(nameof(layout));
            original = layout.Clone();
            Name = "businessRulesDialog"; Text = UiText.Get("bearlp · 业务规则");
            Font = Theme.Regular(9F); BackColor = Theme.Background; Icon = Theme.AppIcon();
            StartPosition = FormStartPosition.CenterParent; ClientSize = new Size(1120, 750); MinimumSize = new Size(980, 650);
            var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 5, Padding = new Padding(16) };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize)); root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100)); root.RowStyles.Add(new RowStyle(SizeType.Absolute, 54)); root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.Controls.Add(new Label { Text = UiText.Get("业务规则 · ") + (layout.Name ?? UiText.Get("当前模板")), AutoSize = true, Font = Theme.Bold(16F), ForeColor = Theme.Text, Margin = new Padding(0, 0, 0, 9) }, 0, 0);
            var hint = new Label { Text = UiText.Get("目标字段须先在“字段设置”中建立。拼接用 {字段键}，例如 SN:{serial}；{{ 和 }} 表示字面花括号。日期从输入字段转换，不自动取当前时间。"), AutoSize = true, Dock = DockStyle.Fill, ForeColor = Theme.TextSecondary, Margin = new Padding(0, 0, 0, 9) };
            root.Controls.Add(hint, 0, 1);
            BuildRulesPage(); BuildPreviewPage(); root.Controls.Add(tabs, 0, 2); root.Controls.Add(feedback, 0, 3);
            var actions = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, WrapContents = true, Margin = Padding.Empty };
            actions.Controls.Add(preview); actions.Controls.Add(save); actions.Controls.Add(cancel); root.Controls.Add(actions, 0, 4);
            Controls.Add(root); AcceptButton = save; CancelButton = cancel; cancel.DialogResult = DialogResult.Cancel;
            add.Click += (s, e) => AddRule(); remove.Click += (s, e) => DeleteRules(); clear.Click += (s, e) => ClearRules();
            preview.Click += (s, e) => PreviewRules(); save.Click += (s, e) => SaveDraft();
            rules.CurrentCellDirtyStateChanged += (s, e) => { if (rules.IsCurrentCellDirty) rules.CommitEdit(DataGridViewDataErrorContexts.Commit); };
            rules.DataError += (s, e) => { e.ThrowException = false; SetFeedback(UiText.Get("请从下拉列表选择处理方式或日期格式。")); };
            rules.CellValueChanged += (s, e) => { if (refreshing) return; outputs.Rows.Clear(); SetFeedback(UiText.Get("规则草稿已更改。可运行样例预演；点击保存才会应用到当前模板。")); };
            inputs.CellValueChanged += (s, e) => { if (!refreshing) { outputs.Rows.Clear(); SetFeedback(UiText.Get("样例输入已更改，请重新运行预演。样例只在此窗口使用。")); } };
            tabs.SelectedIndexChanged += (s, e) => { if (tabs.SelectedIndex == 1) BuildInputs(); };
            Theme.Apply(this); UiDpi.Configure(this);
            refreshing = true;
            foreach (var rule in original.Rules ?? new BusinessFieldRule[0]) AddRow(rule);
            refreshing = false;
            SetFeedback(UiText.Get("规则将生成只读派生字段。样例预演仅用于检查规则，不会覆盖业务输入；对象的条件显示在对象属性中设置。"));
        }

        private static DataGridView Grid(string name, bool readOnly)
        {
            return new DataGridView { Name = name, Dock = DockStyle.Fill, ReadOnly = readOnly, AutoGenerateColumns = false,
                AllowUserToAddRows = false, AllowUserToDeleteRows = false, RowHeadersVisible = false, MultiSelect = true,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect, BackgroundColor = Color.White, BorderStyle = BorderStyle.FixedSingle };
        }
        private static Button Button(string name, string text, bool primary = false)
        { return new ThemeButton(text, primary ? ThemeButtonKind.Primary : ThemeButtonKind.Secondary) { Name = name, AutoSize = true, Margin = new Padding(0, 3, 9, 4) }; }
        private void BuildRulesPage()
        {
            var page = new TabPage(UiText.Get("1  定义规则")) { Padding = new Padding(10) };
            var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3 };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100)); root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            var tools = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill }; tools.Controls.Add(add); tools.Controls.Add(remove); tools.Controls.Add(clear); root.Controls.Add(tools, 0, 0);
            rules.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
            rules.Columns.Add(new DataGridViewTextBoxColumn { Name = "TargetField", HeaderText = UiText.Get("目标字段键"), FillWeight = 17 });
            var kind = new DataGridViewComboBoxColumn { Name = "Kind", HeaderText = UiText.Get("处理方式"), FillWeight = 13, DisplayMember = "Label", ValueMember = "Value", FlatStyle = FlatStyle.Flat };
            kind.DataSource = new[] { new KindChoice { Value = BusinessRuleKind.Concatenate, Label = UiText.Get("字段拼接") }, new KindChoice { Value = BusinessRuleKind.DateFormat, Label = UiText.Get("日期格式") } }; rules.Columns.Add(kind);
            rules.Columns.Add(new DataGridViewTextBoxColumn { Name = "Expression", HeaderText = UiText.Get("拼接内容"), FillWeight = 34 });
            rules.Columns.Add(new DataGridViewTextBoxColumn { Name = "SourceField", HeaderText = UiText.Get("日期来源键"), FillWeight = 16 });
            var formats = new DataGridViewComboBoxColumn { Name = "DateFormat", HeaderText = UiText.Get("日期输出格式"), FillWeight = 20, FlatStyle = FlatStyle.Flat };
            formats.Items.Add(""); foreach (string value in TemplateBusinessRules.DateOutputFormats) formats.Items.Add(value); rules.Columns.Add(formats);
            root.Controls.Add(rules, 0, 1);
            var fields = new TextBox { Name = "businessRulesFieldList", ReadOnly = true, Multiline = true, ScrollBars = ScrollBars.Vertical, Height = 68, Dock = DockStyle.Fill, BackColor = Color.White,
                Text = UiText.Get("可用字段：") + string.Join(UiText.Get("；"), (original.Fields ?? new TemplateFieldDefinition[0]).Select(f => f.Key + (string.IsNullOrWhiteSpace(f.DisplayName) ? "" : UiText.Get("（") + f.DisplayName + UiText.Get("）")))) + Environment.NewLine +
                UiText.Get("日期输入示例：2026-11-23、20261123、2026/11/23 或明确的 ISO 日期时间。仅日期规则使用“日期来源”和“日期格式”；仅拼接规则使用“拼接内容”。") };
            root.Controls.Add(fields, 0, 2); page.Controls.Add(root); tabs.TabPages.Add(page);
        }
        private sealed class KindChoice { public BusinessRuleKind Value { get; set; } public string Label { get; set; } }
        private void BuildPreviewPage()
        {
            var page = new TabPage(UiText.Get("2  样例预演")) { Padding = new Padding(10) };
            var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 2 };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 48)); root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 52));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize)); root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            root.Controls.Add(new Label { Text = UiText.Get("原始字段样例（可修改；不写回业务数据）"), AutoSize = true, Margin = new Padding(0, 0, 0, 9) }, 0, 0);
            root.Controls.Add(new Label { Text = UiText.Get("派生字段结果（只读）"), AutoSize = true, Margin = new Padding(0, 0, 0, 9) }, 1, 0);
            inputs.Columns.Add(new DataGridViewTextBoxColumn { Name = "Key", HeaderText = UiText.Get("字段键"), ReadOnly = true, Width = 160 });
            inputs.Columns.Add(new DataGridViewTextBoxColumn { Name = "Value", HeaderText = UiText.Get("样例值"), AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill });
            outputs.Columns.Add(new DataGridViewTextBoxColumn { Name = "TargetField", HeaderText = UiText.Get("目标字段"), ReadOnly = true, Width = 160 });
            outputs.Columns.Add(new DataGridViewTextBoxColumn { Name = "Result", HeaderText = UiText.Get("结果或问题"), ReadOnly = true, AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill });
            root.Controls.Add(inputs, 0, 1); root.Controls.Add(outputs, 1, 1); page.Controls.Add(root); tabs.TabPages.Add(page);
        }

        private void SetFeedback(string text, bool error = false) { feedback.Text = text; feedback.ForeColor = error ? Theme.Danger : Theme.TextSecondary; }
        private void AddRow(BusinessFieldRule value)
        { rules.Rows.Add(value?.TargetField ?? "", value?.Kind ?? BusinessRuleKind.Concatenate, value?.Expression ?? "", value?.SourceField ?? "", value?.DateFormat ?? ""); }
        private static string Cell(DataGridViewRow row, string column) { return Convert.ToString(row.Cells[column].Value) ?? ""; }
        private BusinessFieldRule[] ReadRules()
        {
            rules.EndEdit();
            return rules.Rows.Cast<DataGridViewRow>().Select(row => new BusinessFieldRule {
                TargetField = Cell(row, "TargetField").Trim(), Kind = row.Cells["Kind"].Value is BusinessRuleKind ? (BusinessRuleKind)row.Cells["Kind"].Value : (BusinessRuleKind)Convert.ToInt32(row.Cells["Kind"].Value ?? 0),
                Expression = Cell(row, "Expression"), SourceField = Cell(row, "SourceField").Trim(), DateFormat = Cell(row, "DateFormat").Trim()
            }).ToArray();
        }
        private GenericLabelLayout Draft()
        { var layout = original.Clone(); layout.Rules = ReadRules(); return layout; }
        internal void AddRule()
        {
            rules.EndEdit(); var used = new HashSet<string>(rules.Rows.Cast<DataGridViewRow>().Select(row => Cell(row, "TargetField").Trim()), StringComparer.Ordinal);
            string target = (original.Fields ?? new TemplateFieldDefinition[0]).Select(field => field.Key).FirstOrDefault(key => !used.Contains(key)) ?? "";
            AddRow(new BusinessFieldRule { TargetField = target, Kind = BusinessRuleKind.Concatenate, Expression = "", SourceField = "", DateFormat = "" });
            var newRow = rules.Rows[rules.Rows.Count - 1]; rules.ClearSelection(); newRow.Selected = true; rules.CurrentCell = newRow.Cells["TargetField"];
            SetFeedback(UiText.Get("已新增规则草稿。选择已定义的目标字段；该字段将由规则生成，不再手工录入。"));
        }
        internal void DeleteRules()
        {
            rules.EndEdit(); var selected = rules.SelectedRows.Cast<DataGridViewRow>().OrderByDescending(row => row.Index).ToArray();
            foreach (var row in selected) rules.Rows.Remove(row); outputs.Rows.Clear(); SetFeedback(selected.Length == 0 ? UiText.Get("请先选择要删除的规则。") : UiText.Get("已删除 ") + selected.Length + UiText.Get(" 条规则草稿，保存后才生效。"));
        }
        internal void ClearRules() { rules.EndEdit(); rules.Rows.Clear(); outputs.Rows.Clear(); SetFeedback(UiText.Get("规则草稿已清空。保存后取消派生处理；字段和对象本身不会删除。")); }
        private void KeepInputs()
        {
            inputs.EndEdit(); foreach (DataGridViewRow row in inputs.Rows) sampleValues[Cell(row, "Key")] = Cell(row, "Value");
        }
        internal void BuildInputs()
        {
            KeepInputs(); refreshing = true;
            try {
                inputs.Rows.Clear();
                var draft = Draft(); var targets = new HashSet<string>((draft.Rules ?? new BusinessFieldRule[0]).Select(rule => rule.TargetField), StringComparer.Ordinal);
                var keys = (draft.Fields ?? new TemplateFieldDefinition[0]).Select(field => field.Key)
                    .Concat((draft.Objects ?? new GenericLabelObject[0]).Select(obj => obj.Field)).Where(key => !string.IsNullOrWhiteSpace(key) && !targets.Contains(key)).Distinct(StringComparer.Ordinal);
                foreach (string key in keys) {
                    string value;
                    if (!sampleValues.TryGetValue(key, out value)) {
                        var field = draft.Fields.FirstOrDefault(definition => definition.Key == key);
                        value = field != null && TypedFieldValues.IsConfigured(field)
                            ? field.DefaultSource != FieldDefaultSource.None ? TypedFieldValues.ResolveValue(field, null, false, previewJobDate) : draft.SampleFor(key)
                            : field?.Sample ?? draft.SampleFor(key);
                    }
                    inputs.Rows.Add(key, value ?? "");
                }
            } catch (Exception ex) { SetFeedback(UiText.Get("请先修正规则草稿：") + UiText.Get(ex.Message), true); }
            finally { refreshing = false; }
        }
        internal void PreviewRules()
        {
            KeepInputs(); outputs.Rows.Clear();
            try {
                var draft = Draft(); string error = TemplateBusinessRules.Validate(draft);
                if (error != null) { SetFeedback(UiText.Get("规则不能预演：") + UiText.Get(error), true); return; }
                BuildInputs(); var data = new LabelData { JobDate = previewJobDate, Fields = inputs.Rows.Cast<DataGridViewRow>().ToDictionary(row => Cell(row, "Key"), row => Cell(row, "Value"), StringComparer.Ordinal) };
                int problems = 0;
                foreach (var rule in draft.Rules ?? new BusinessFieldRule[0]) {
                    try { outputs.Rows.Add(rule.TargetField, TemplateBusinessRules.ResolveField(draft, data, rule.TargetField)); }
                    catch (Exception ex) { outputs.Rows.Add(rule.TargetField, UiText.Get("问题：") + UiText.Get(ex.Message)); problems++; }
                }
                tabs.SelectedIndex = 1;
                SetFeedback(problems == 0 ? UiText.Get("样例预演完成，共 ") + outputs.Rows.Count + UiText.Get(" 个派生结果。正式输入仍会逐条校验；样例不写回模板或业务数据。") : UiText.Get("样例预演有 ") + problems + UiText.Get(" 项问题，请核对输入或规则。"), problems != 0);
            } catch (Exception ex) { SetFeedback(UiText.Get("样例预演失败：") + UiText.Get(ex.Message), true); }
        }
        internal void SaveDraft()
        {
            try {
                var draft = Draft(); string error = TemplateBusinessRules.Validate(draft);
                if (error != null) throw new InvalidOperationException(error);
                accepted = draft.Rules.Select(rule => rule.Clone()).ToArray(); DialogResult = DialogResult.OK;
            } catch (Exception ex) { SetFeedback(UiText.Get("尚未保存：") + UiText.Get(ex.Message), true); }
        }
        public void Apply(GenericLabelLayout target)
        {
            if (target == null) throw new ArgumentNullException(nameof(target));
            if (DialogResult != DialogResult.OK || accepted == null) throw new InvalidOperationException(UiText.Get("请先保存业务规则，取消的草稿不会应用。"));
            target.Rules = accepted.Select(rule => rule.Clone()).ToArray();
        }
    }
}
