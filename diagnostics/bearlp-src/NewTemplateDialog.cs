using System;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace bearlp
{
    internal sealed class NewTemplateDialog : Form
    {
        private readonly TextBox title = new TextBox { Text = "新建模板", Width = 230 };
        private readonly ComboBox preset = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 230 };
        private readonly ComboBox source = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 230 };
        private readonly NumericUpDown width = Number(80, 10, 500), height = Number(40, 10, 500), across = Number(1, 1, 20), gap = Number(0, 0, 50);
        private readonly ComboBox rotate = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 230 };
        internal LabelSpec Result { get; private set; }
        internal NewTemplateDialog()
        {
            Text = UiText.Get("新建标签模板"); Width = 420; Height = 390; StartPosition = FormStartPosition.CenterParent;
            across.DecimalPlaces = 0;
            rotate.Items.AddRange(new object[] { "0°", "90°", "180°", "270°" });
            rotate.SelectedIndex = 0;
            FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false; MinimizeBox = false;
            var panel = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, Padding = new Padding(18), AutoScroll = true };
            Add(panel, UiText.Get("模板名称"), title); Add(panel, UiText.Get("起点"), source); Add(panel, UiText.Get("常用尺寸"), preset);
            Add(panel, UiText.Get("宽度 mm"), width); Add(panel, UiText.Get("高度 mm"), height); Add(panel, UiText.Get("横向拼数"), across); Add(panel, UiText.Get("列间距 mm"), gap); Add(panel, UiText.Get("输出方向"), rotate);
            source.Items.Add(UiText.Get("空白模板"));
            foreach (string file in TemplateCatalog.ListFiles()) {
                try {
                    if (LabelSpec.Load(file).GenericLayout != null) source.Items.Add(TemplateCatalog.CodeFromPath(file));
                } catch (InvalidDataException) { }
            }
            source.SelectedIndex = 0;
            preset.Items.AddRange(new object[] { "80 × 40 mm", "180 × 80 mm", "60 × 40 mm", "66 × 20 mm", UiText.Get("自定义") }); preset.SelectedIndex = 0;
            preset.SelectedIndexChanged += (s, e) => { var sizes = new[] { new[] { 80, 40 }, new[] { 180, 80 }, new[] { 60, 40 }, new[] { 66, 20 } }; if (preset.SelectedIndex < 4) { width.Value = sizes[preset.SelectedIndex][0]; height.Value = sizes[preset.SelectedIndex][1]; } };
            source.SelectedIndexChanged += (s, e) => {
                if (source.SelectedIndex == 0) return;
                try {
                    var model = LabelSpec.Load(TemplateCatalog.Resolve(source.Text));
                    width.Value = (decimal)model.LabelWidthMm;
                    height.Value = (decimal)model.LabelHeightMm;
                    across.Value = model.LabelsAcross;
                    gap.Value = (decimal)model.ColumnGapMm;
                    rotate.SelectedIndex = model.PrintRotationDegrees / 90;
                    title.Text = source.Text + "-副本";
                }
                catch (Exception ex) { MessageBox.Show(this, UiText.Get(ex.Message)); }
            };
            var create = new Button { Text = UiText.Get("创建"), AutoSize = true };
            create.Click += (s, e) => {
                try {
                    if (string.IsNullOrWhiteSpace(title.Text)) throw new InvalidOperationException(UiText.Get("请填写模板名称。"));
                    Result = source.SelectedIndex == 0 ? new LabelSpec { GenericLayout = new GenericLabelLayout { Objects = new[] { new GenericLabelObject { Id = "title1", Type = GenericObjectType.Text, Text = "标题", LeftMm = 3, TopMm = 2, FontSizePt = 6, WidthMm = (double)width.Value - 6, AutoCompressText = true } } } } : LabelSpec.Load(TemplateCatalog.Resolve(source.Text)).Clone();
                    if (Result.GenericLayout == null) throw new InvalidOperationException(UiText.Get("请选择通用样板。"));
                    Result.GenericLayout.Name = title.Text.Trim(); Result.LabelWidthMm = (double)width.Value; Result.LabelHeightMm = (double)height.Value;
                    Result.LabelsAcross = (int)across.Value; Result.ColumnGapMm = (double)gap.Value; Result.PrintRotationDegrees = rotate.SelectedIndex * 90;
                    Result.GenericLayout.ReferenceObjects = new GenericLabelObject[0];
                    string error = Result.Validate();
                    if (error != null) throw new InvalidOperationException(error);
                    DialogResult = DialogResult.OK;
                } catch (Exception ex) { MessageBox.Show(this, UiText.Get(ex.Message), UiText.Get("新建模板")); }
            };
            var cancel = new Button { Text = UiText.Get("取消"), DialogResult = DialogResult.Cancel, AutoSize = true };
            var buttons = new FlowLayoutPanel { AutoSize = true }; buttons.Controls.Add(create); buttons.Controls.Add(cancel); Add(panel, "", buttons);
            Controls.Add(panel); AcceptButton = create; CancelButton = cancel; Theme.Apply(this);
        }
        internal static NumericUpDown Number(decimal value, decimal min, decimal max) => new NumericUpDown { Minimum = min, Maximum = max, Value = Math.Max(min, Math.Min(max, value)), DecimalPlaces = 1, Width = 160 };
        internal static void Add(TableLayoutPanel panel, string label, Control control)
        {
            int row = panel.RowCount++; panel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            panel.Controls.Add(new Label { Text = label, AutoSize = true, Margin = new Padding(0, 8, 14, 8) }, 0, row); panel.Controls.Add(control, 1, row);
        }
    }
}
