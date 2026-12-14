using System;
using System.Drawing;
using System.Windows.Forms;

namespace bearlp
{
    internal enum TemplateExportFormat { Pdf, Png, Xml, Btw }

    internal sealed class TemplateExportDialog : Form
    {
        private readonly ComboBox format = new ComboBox {
            Name = "exportFormat", DropDownStyle = ComboBoxStyle.DropDownList,
            Dock = DockStyle.Top, Margin = new Padding(0, 8, 0, 12)
        };
        private readonly Label description = new Label {
            Name = "exportDescription", Dock = DockStyle.Fill,
            Padding = new Padding(0, 14, 0, 8), AutoSize = false
        };
        internal TemplateExportFormat SelectedFormat => (TemplateExportFormat)format.SelectedIndex;

        internal TemplateExportDialog()
        {
            Text = UiText.Get("导出标签");
            Name = "templateExportDialog";
            ClientSize = new Size(480, 300);
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            var layout = new TableLayoutPanel {
                Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4,
                Padding = new Padding(20)
            };
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.Controls.Add(new Label { Text = UiText.Get("选择导出格式"), AutoSize = true }, 0, 0);
            format.Items.AddRange(new object[] {
                UiText.Get("PDF · 按实际尺寸打印"), UiText.Get("PNG · 标签图片"),
                UiText.Get("XML · 可编辑的 bearlp 模板"), UiText.Get("BTW · BarTender 版面图像")
            });
            format.SelectedIndexChanged += (s, e) => description.Text = DescriptionFor(SelectedFormat);
            format.SelectedIndex = 0;
            layout.Controls.Add(format, 0, 1);
            layout.Controls.Add(description, 0, 2);
            var actions = new FlowLayoutPanel {
                AutoSize = true, Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft
            };
            var cancel = new Button { Text = UiText.Get("取消"), DialogResult = DialogResult.Cancel, AutoSize = true };
            var next = new Button { Name = "chooseExportFile", Text = UiText.Get("选择保存位置…"), DialogResult = DialogResult.OK, AutoSize = true };
            actions.Controls.Add(cancel);
            actions.Controls.Add(next);
            layout.Controls.Add(actions, 0, 3);
            Controls.Add(layout);
            AcceptButton = next;
            CancelButton = cancel;
            Theme.Apply(this);
        }

        internal static string ExtensionFor(TemplateExportFormat value)
        {
            return "." + value.ToString().ToLowerInvariant();
        }

        internal static string DescriptionFor(TemplateExportFormat value)
        {
            switch (value) {
                case TemplateExportFormat.Pdf:
                    return UiText.Get("生成按模板实际尺寸的 PDF，包含当前份数、拼版和输出旋转。\r\n\r\n按当前已填字段值导出，填入的示例值也可直接输出。PDF 中的标签以图像保存，可用 PDF 阅读器打印。");
                case TemplateExportFormat.Png:
                    return UiText.Get("生成当前标签版面的 PNG 图片，适合核对和分享。\r\n\r\n按当前已填字段值导出，填入的示例值也可直接输出。图片保留预览分辨率，可用图片软件查看。");
                case TemplateExportFormat.Xml:
                    return UiText.Get("保存可在 bearlp 中继续编辑的模板副本。对象、字段定义和内嵌图片会一同保存。\r\n\r\n可在业务字段尚未填写时导出，之后通过“导入模板”打开。");
                default:
                    return UiText.Get("按当前设计样值生成内嵌图像，可在 BarTender 移动或缩放整版。\r\n\r\n文字和码值请在 bearlp 修改后重新导出。需要本机安装 BarTender 及适用授权。在 BarTender 打印前核对打印机和介质纸型。");
            }
        }
    }
}
