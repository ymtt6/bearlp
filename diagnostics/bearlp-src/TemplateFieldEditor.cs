using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace bearlp
{
    internal sealed class TemplateFieldEditor : Form
    {
        internal Dictionary<string, string> RenamedKeys { get; } = new Dictionary<string, string>(StringComparer.Ordinal);
        private readonly DataGridView grid = new DataGridView { Name = "fieldGrid", Dock = DockStyle.Fill, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill, AllowUserToAddRows = false, AllowUserToDeleteRows = false, MultiSelect = true, SelectionMode = DataGridViewSelectionMode.FullRowSelect };
        private readonly GenericLabelLayout originalLayout;
        private readonly Label feedback = new Label { Name = "fieldFeedback", AutoSize = true, Dock = DockStyle.Fill };
        private readonly Dictionary<DataGridViewRow, TemplateFieldDefinition> drafts = new Dictionary<DataGridViewRow, TemplateFieldDefinition>();
        private readonly PropertyGrid typedSettings = new PropertyGrid { Name = "typedFieldSettings", Dock = DockStyle.Fill, HelpVisible = true, ToolbarVisible = false, PropertySort = PropertySort.Categorized };
        private readonly ComboBox typedSelection = new ComboBox { Name = "typedFieldSelection", Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList, DisplayMember = "Caption" };
        private bool refreshing;
        private sealed class FieldChoice { internal DataGridViewRow Row; public string Caption { get; set; } }
        private sealed class TypeChoice { public FieldDataType Value { get; set; } public string Caption { get; set; } }
        internal TemplateFieldEditor(GenericLabelLayout layout)
        {
            originalLayout = layout;
            Text = UiText.Get("字段设置 · 修改字段键会同步绑定对象"); ClientSize = new Size(1080, 610); MinimumSize = new Size(980, 540); StartPosition = FormStartPosition.CenterParent;
            Font = Theme.Regular(9F); Icon = Theme.AppIcon();
            grid.Columns.Add("Key", UiText.Get("字段键")); grid.Columns.Add("DisplayName", UiText.Get("中文名称")); grid.Columns.Add("Hint", UiText.Get("录入提示"));
            grid.Columns.Add(new DataGridViewCheckBoxColumn { Name = "Required", HeaderText = UiText.Get("必填") });
            grid.DefaultValuesNeeded += (s,e) => { e.Row.Cells["Required"].Value = true; e.Row.Cells["MaxLength"].Value = 0; };
            grid.Columns.Add("Sample", UiText.Get("设计样值")); grid.Columns.Add("MaxLength", UiText.Get("最大长度 0=不限")); grid.Columns.Add("Pattern", UiText.Get("格式正则"));
            var dataType = new DataGridViewComboBoxColumn { Name = "DataType", HeaderText = UiText.Get("字段类型"), DisplayMember = "Caption", ValueMember = "Value", FlatStyle = FlatStyle.Flat, FillWeight = 90 };
            dataType.DataSource = new[] { new TypeChoice { Value = FieldDataType.Text, Caption = UiText.Get("文本") }, new TypeChoice { Value = FieldDataType.Integer, Caption = UiText.Get("整数") }, new TypeChoice { Value = FieldDataType.Decimal, Caption = UiText.Get("小数") }, new TypeChoice { Value = FieldDataType.Date, Caption = UiText.Get("日期") } };
            grid.Columns.Add(dataType);
            grid.Columns["Required"].FillWeight = 48; grid.Columns["MaxLength"].FillWeight = 120;
            grid.CurrentCellDirtyStateChanged += (s, e) => { if (grid.IsCurrentCellDirty) grid.CommitEdit(DataGridViewDataErrorContexts.Commit); };
            grid.DataError += (s, e) => { e.ThrowException = false; feedback.Text = UiText.Get("请从字段类型列表中选择文本、整数、小数或日期。"); };
            foreach (string key in layout.FieldNames().Union(layout.Fields.Select(f => f.Key)).Distinct()) {
                var field = layout.Fields.FirstOrDefault(f => f.Key == key);
                int row = grid.Rows.Add(key, field?.DisplayName ?? GenericEditorPage.FieldCaption(key), field?.Hint ?? "", field?.Required ?? true, field?.Sample ?? layout.SampleFor(key), field?.MaxLength ?? 0, field?.Pattern ?? "", field?.DataType ?? FieldDataType.Text);
                grid.Rows[row].Tag = key;
                drafts[grid.Rows[row]] = field?.Clone() ?? new TemplateFieldDefinition { Key = key };
            }
            grid.CurrentCellChanged += (s, e) => SelectTypedRow(grid.CurrentRow);
            grid.CellValueChanged += (s, e) => {
                if (refreshing || e.RowIndex < 0) return;
                var row = grid.Rows[e.RowIndex];
                TemplateFieldDefinition draft;
                if (drafts.TryGetValue(row, out draft)) draft.DataType = RowType(row);
                RefreshChoices(row); typedSettings.Refresh();
            };
            var ok = new Button { Text = UiText.Get("保存字段设置"), Dock = DockStyle.Bottom, Height = 36 };
            ok.Click += (s, e) => {
                try {
                    grid.EndEdit(); ValidateRows();
                    foreach (var original in layout.FieldNames().Union(TemplateBusinessRules.HasRules(layout) ? TemplateBusinessRules.ReferencedFields(layout) : Enumerable.Empty<string>())) {
                        if (!grid.Rows.Cast<DataGridViewRow>().Any(r => !r.IsNewRow && (string)r.Tag == original))
                            throw new InvalidOperationException(UiText.Get("字段仍被对象引用，请先解除绑定再删除：") + original);
                    }
                    DialogResult = DialogResult.OK;
                } catch (Exception ex) { MessageBox.Show(this, UiText.Get(ex.Message), UiText.Get("字段设置")); }
            };
            ok.Name = "saveFieldSettings";
            var tools = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true };
            var add = new ThemeButton(UiText.Get("新增字段")) { Name = "addField", AutoSize = true };
            add.Click += (s,e) => AddField();
            var remove = new ThemeButton(UiText.Get("删除所选"), ThemeButtonKind.Danger) { Name = "deleteFields", AutoSize = true };
            remove.Click += (s,e) => DeleteSelectedFields();
            var cancel = new ThemeButton(UiText.Get("取消")) { Name = "cancelFieldSettings", AutoSize = true, DialogResult = DialogResult.Cancel };
            tools.Controls.Add(add); tools.Controls.Add(remove); tools.Controls.Add(cancel);
            var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4, Padding = new Padding(10) };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize)); root.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize)); root.RowStyles.Add(new RowStyle(SizeType.Absolute,36));
            var tabs = new TabControl { Name = "fieldSettingsTabs", Dock = DockStyle.Fill };
            var basic = new TabPage(UiText.Get("1  字段列表")) { Padding = new Padding(4) }; basic.Controls.Add(grid); tabs.TabPages.Add(basic);
            var typed = new TabPage(UiText.Get("2  类型与默认值")) { Padding = new Padding(10) };
            var typedRoot = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3 };
            typedRoot.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); typedRoot.RowStyles.Add(new RowStyle(SizeType.AutoSize)); typedRoot.RowStyles.Add(new RowStyle(SizeType.Percent, 100)); typedRoot.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            typedRoot.Controls.Add(typedSelection, 0, 0); typedRoot.Controls.Add(typedSettings, 0, 1);
            typedRoot.Controls.Add(new Label { Name = "typedFieldHelp", AutoSize = true, Dock = DockStyle.Fill, Text = UiText.Get("字段名称由模板自行定义。数值类型不用于保留前导零的编号；日期默认只填缺失值，手工空值不自动补。标签数量字段与打印份数相互独立。") }, 0, 2);
            typed.Controls.Add(typedRoot); tabs.TabPages.Add(typed);
            typedSelection.SelectedIndexChanged += (s, e) => { if (!refreshing && typedSelection.SelectedItem is FieldChoice choice) { grid.CurrentCell = choice.Row.Cells["Key"]; SelectTypedRow(choice.Row); } };
            root.Controls.Add(tools,0,0); root.Controls.Add(tabs,0,1); root.Controls.Add(feedback,0,2); root.Controls.Add(ok,0,3);
            ok.Dock = DockStyle.Fill;
            Controls.Add(root); AcceptButton = ok; CancelButton = cancel; Theme.Apply(this); UiDpi.Configure(this);
            RefreshChoices(grid.CurrentRow ?? grid.Rows.Cast<DataGridViewRow>().FirstOrDefault());
            SelectTypedRow(grid.CurrentRow ?? grid.Rows.Cast<DataGridViewRow>().FirstOrDefault());
        }
        private void AddField()
        {
            grid.EndEdit();
            var keys = new HashSet<string>(grid.Rows.Cast<DataGridViewRow>().Select(r => Cell(r,"Key")),StringComparer.Ordinal);
            int number=1; while(keys.Contains("field"+number)) number++;
            int index=grid.Rows.Add("field"+number,"新字段","",true,"",0,"",FieldDataType.Text);
            drafts[grid.Rows[index]] = new TemplateFieldDefinition { Key = "field" + number };
            grid.ClearSelection(); grid.Rows[index].Selected=true; grid.CurrentCell=grid.Rows[index].Cells["Key"];
            grid.BeginEdit(true); feedback.Text=UiText.Get("新增后可修改字段键，并在对象属性中选择该绑定字段。");
            RefreshChoices(grid.Rows[index]); SelectTypedRow(grid.Rows[index]);
        }
        private void DeleteSelectedFields()
        {
            grid.EndEdit();
            var rows=grid.SelectedRows.Cast<DataGridViewRow>().ToArray();
            if(rows.Length==0){feedback.Text=UiText.Get("请先选择要删除的字段。");return;}
            var blocked=rows.Where(r=>r.Tag is string).SelectMany(r=>originalLayout.Objects.Where(o=>o.Field==(string)r.Tag).Select(o=>(string)r.Tag+UiText.Get("（对象 ")+o.Id+UiText.Get("）"))).ToArray();
            if(blocked.Length>0){feedback.Text=UiText.Get("字段仍被使用，请先在对象属性中解除绑定：")+string.Join(UiText.Get("、"),blocked);return;}
            var ruleFields = TemplateBusinessRules.HasRules(originalLayout) ? new HashSet<string>(TemplateBusinessRules.ReferencedFields(originalLayout), StringComparer.Ordinal) : new HashSet<string>();
            var referenced = rows.Where(r => r.Tag is string && ruleFields.Contains((string)r.Tag)).Select(r => (string)r.Tag).ToArray();
            if (referenced.Length > 0) { feedback.Text = UiText.Get("字段仍被业务规则或显示条件引用，请先解除引用：") + string.Join(UiText.Get("、"), referenced); return; }
            foreach(var row in rows) { drafts.Remove(row); grid.Rows.Remove(row); }
            RefreshChoices(grid.CurrentRow); SelectTypedRow(grid.CurrentRow);
            feedback.Text=UiText.Get("已删除 ")+rows.Length+UiText.Get(" 个字段，保存字段设置后生效。");
        }
        private static string Cell(DataGridViewRow row, string column) => Convert.ToString(row.Cells[column].Value)?.Trim() ?? "";
        private void ValidateRows()
        {
            var keys = new HashSet<string>(StringComparer.Ordinal);
            foreach (DataGridViewRow row in grid.Rows) {
                if (row.IsNewRow) continue;
                string key = Cell(row, "Key");
                if (string.IsNullOrWhiteSpace(key)) throw new InvalidOperationException(UiText.Get("字段键不能为空。"));
                if (!keys.Add(key)) throw new InvalidOperationException(UiText.Get("字段键重复：") + key);
                int length;
                if (Cell(row, "MaxLength").Length == 0) row.Cells["MaxLength"].Value = 0;
                if (!int.TryParse(Cell(row, "MaxLength"), out length) || length < 0) throw new InvalidOperationException(UiText.Get("最大长度应为非负整数：") + key);
                string pattern = Cell(row, "Pattern");
                if (pattern.Length > 0) new Regex(pattern, RegexOptions.None, TimeSpan.FromSeconds(1));
                string typedError = TypedFieldValues.ValidateDefinition(ReadDefinition(row));
                if (typedError != null) throw new InvalidOperationException(UiText.Get("字段 ") + key + UiText.Get("：") + UiText.Get(typedError));
            }
        }
        internal void Apply(GenericLabelLayout layout)
        {
            ValidateRows();
            var definitions = new List<TemplateFieldDefinition>();
            var renamed = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (DataGridViewRow row in grid.Rows) {
                if (row.IsNewRow) continue;
                string key = Cell(row, "Key");
                if (row.Tag is string original) { renamed[original] = key; RenamedKeys[original] = key; }
                definitions.Add(ReadDefinition(row));
            }
            foreach (var item in layout.Objects) {
                if (!string.IsNullOrEmpty(item.Field) && renamed.TryGetValue(item.Field, out var key)) item.Field = key;
            }
            layout.Fields = definitions.ToArray();
            if (TemplateBusinessRules.HasRules(layout)) TemplateBusinessRules.RenameReferences(layout, renamed);
        }
        private static FieldDataType RowType(DataGridViewRow row)
        {
            var value = row.Cells["DataType"].Value;
            return value is FieldDataType type ? type : FieldDataType.Text;
        }
        private TemplateFieldDefinition ReadDefinition(DataGridViewRow row)
        {
            TemplateFieldDefinition draft;
            var result = drafts.TryGetValue(row, out draft) ? draft.Clone() : new TemplateFieldDefinition();
            result.Key = Cell(row, "Key"); result.DisplayName = Cell(row, "DisplayName"); result.Hint = Cell(row, "Hint");
            result.Required = Convert.ToBoolean(row.Cells["Required"].Value); result.Sample = Cell(row, "Sample"); result.MaxLength = int.Parse(Cell(row, "MaxLength")); result.Pattern = Cell(row, "Pattern"); result.DataType = RowType(row);
            return result;
        }
        private void RefreshChoices(DataGridViewRow selected)
        {
            if (refreshing) return; refreshing = true;
            try {
                typedSelection.Items.Clear();
                foreach (DataGridViewRow row in grid.Rows) typedSelection.Items.Add(new FieldChoice { Row = row, Caption = Cell(row, "Key") + (Cell(row, "DisplayName").Length == 0 ? "" : UiText.Get("（") + Cell(row, "DisplayName") + UiText.Get("）")) });
                int index = typedSelection.Items.Cast<FieldChoice>().ToList().FindIndex(c => c.Row == selected);
                typedSelection.SelectedIndex = index >= 0 ? index : typedSelection.Items.Count > 0 ? 0 : -1;
            } finally { refreshing = false; }
        }
        private void SelectTypedRow(DataGridViewRow row)
        {
            if (refreshing) return;
            TemplateFieldDefinition draft;
            typedSettings.SelectedObject = row != null && drafts.TryGetValue(row, out draft) ? new TypedProperties(this, row, draft) : null;
            if (row != null) RefreshChoices(row);
        }
        private sealed class TypedProperties
        {
            private readonly TemplateFieldEditor owner; private readonly DataGridViewRow row; private readonly TemplateFieldDefinition draft;
            internal TypedProperties(TemplateFieldEditor owner, DataGridViewRow row, TemplateFieldDefinition draft) { this.owner = owner; this.row = row; this.draft = draft; }
            [Category("1 字段"), ReadOnly(true)] public string 字段键 { get { return Cell(row, "Key"); } }
            [Category("1 字段"), TypeConverter(typeof(FieldTypeChoices)), Description("文本保留原值与前导零；数值和日期在所有输入路径使用同一类型校验。")]
            public string 类型 { get { return FieldTypeChoices.Label(RowType(row)); } set { draft.DataType = FieldTypeChoices.Parse(value); row.Cells["DataType"].Value = draft.DataType; } }
            [Category("2 数值"), Description("仅整数/小数使用；留空表示不设下限，使用英文小数点。")]
            public string 最小值 { get { return draft.MinimumValue; } set { draft.MinimumValue = value; } }
            [Category("2 数值"), Description("仅整数/小数使用；留空表示不设上限，超限数据会被拒绝，不会钳制。")]
            public string 最大值 { get { return draft.MaximumValue; } set { draft.MaximumValue = value; } }
            [Category("2 数值"), Description("仅小数使用，0～28位。输入超出精度将报错，不会自动四舍五入。")]
            public int 小数位数 { get { return draft.DecimalPlaces; } set { draft.DecimalPlaces = value; } }
            [Category("3 日期"), TypeConverter(typeof(DateFormatChoices))]
            public string 日期格式 { get { return draft.DateFormat; } set { draft.DateFormat = value; } }
            [Category("4 默认值"), TypeConverter(typeof(DefaultSourceChoices)), Description("本次作业日期仅适用于日期字段；只有缺失输入才应用默认，显式空值不会补回。")]
            public string 默认来源 { get { return DefaultSourceChoices.Label(draft.DefaultSource); } set { draft.DefaultSource = DefaultSourceChoices.Parse(value); } }
            [Category("4 默认值"), Description("默认来源为固定值时使用；保存时按字段类型验证。")]
            public string 固定默认值 { get { return draft.DefaultValue; } set { draft.DefaultValue = value; } }
        }
        private sealed class FieldTypeChoices : StringConverter
        {
            internal static string Label(FieldDataType type) { return type == FieldDataType.Integer ? UiText.Get("整数") : type == FieldDataType.Decimal ? UiText.Get("小数") : type == FieldDataType.Date ? UiText.Get("日期") : UiText.Get("文本"); }
            internal static FieldDataType Parse(string value) { if (value == "文本" || value == UiText.Get("文本")) return FieldDataType.Text; if (value == "整数" || value == UiText.Get("整数")) return FieldDataType.Integer; if (value == "小数" || value == UiText.Get("小数")) return FieldDataType.Decimal; if (value == "日期" || value == UiText.Get("日期")) return FieldDataType.Date; throw new ArgumentException(UiText.Get("请选择有效字段类型。")); }
            public override bool GetStandardValuesSupported(ITypeDescriptorContext context) { return true; }
            public override bool GetStandardValuesExclusive(ITypeDescriptorContext context) { return true; }
            public override StandardValuesCollection GetStandardValues(ITypeDescriptorContext context) { return new StandardValuesCollection(new[] { UiText.Get("文本"), UiText.Get("整数"), UiText.Get("小数"), UiText.Get("日期") }); }
        }
        private sealed class DefaultSourceChoices : StringConverter
        {
            internal static string Label(FieldDefaultSource source) { return source == FieldDefaultSource.Fixed ? UiText.Get("固定值") : source == FieldDefaultSource.JobDate ? UiText.Get("本次作业日期") : UiText.Get("无默认值"); }
            internal static FieldDefaultSource Parse(string value) { if (value == "无默认值" || value == UiText.Get("无默认值")) return FieldDefaultSource.None; if (value == "固定值" || value == UiText.Get("固定值")) return FieldDefaultSource.Fixed; if (value == "本次作业日期" || value == UiText.Get("本次作业日期")) return FieldDefaultSource.JobDate; throw new ArgumentException(UiText.Get("请选择有效默认来源。")); }
            public override bool GetStandardValuesSupported(ITypeDescriptorContext context) { return true; }
            public override bool GetStandardValuesExclusive(ITypeDescriptorContext context) { return true; }
            public override StandardValuesCollection GetStandardValues(ITypeDescriptorContext context) { return new StandardValuesCollection(new[] { UiText.Get("无默认值"), UiText.Get("固定值"), UiText.Get("本次作业日期") }); }
        }
        private sealed class DateFormatChoices : StringConverter
        {
            public override bool GetStandardValuesSupported(ITypeDescriptorContext context) { return true; }
            public override bool GetStandardValuesExclusive(ITypeDescriptorContext context) { return true; }
            public override StandardValuesCollection GetStandardValues(ITypeDescriptorContext context) { return new StandardValuesCollection(TypedFieldValues.DateFormats); }
        }
    }
}
