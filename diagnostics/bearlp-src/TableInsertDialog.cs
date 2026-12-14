using System;
using System.Collections.Generic;
using System.Windows.Forms;

namespace bearlp
{
    internal sealed class TableInsertDialog : Form
    {
        private readonly NumericUpDown rows = NewTemplateDialog.Number(3, 1, 30), columns = NewTemplateDialog.Number(2, 1, 12);
        private readonly NumericUpDown width, height;
        internal TableInsertDialog(double labelWidth, double labelHeight)
        {
            rows.DecimalPlaces = 0; columns.DecimalPlaces = 0;
            Text = UiText.Get("插入固定表格"); Width = 380; Height = 280; StartPosition = FormStartPosition.CenterParent;
            width = NewTemplateDialog.Number((decimal)Math.Min(45, labelWidth - 6), 5, (decimal)Math.Max(5, labelWidth - 6));
            height = NewTemplateDialog.Number((decimal)Math.Min(24, labelHeight - 6), 5, (decimal)Math.Max(5, labelHeight - 6));
            var panel = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, Padding = new Padding(16) };
            NewTemplateDialog.Add(panel, UiText.Get("行数"), rows); NewTemplateDialog.Add(panel, UiText.Get("列数"), columns);
            NewTemplateDialog.Add(panel, UiText.Get("总宽 mm"), width); NewTemplateDialog.Add(panel, UiText.Get("总高 mm"), height);
            var ok = new Button { Text = UiText.Get("插入"), DialogResult = DialogResult.OK }; NewTemplateDialog.Add(panel, "", ok);
            Controls.Add(panel); AcceptButton = ok; Theme.Apply(this);
        }
        internal GenericLabelObject[] CreateObjects()
        {
            var result = new List<GenericLabelObject>(); string group = Guid.NewGuid().ToString("N");
            double cellWidth = (double)width.Value / (int)columns.Value, cellHeight = (double)height.Value / (int)rows.Value;
            Func<string, string> id = kind => kind + "_" + Guid.NewGuid().ToString("N");
            for (int row = 0; row <= rows.Value; row++) result.Add(new GenericLabelObject { Id = id("tableline"), GroupId = group, Type = GenericObjectType.HorizontalLine, LeftMm = 3, TopMm = 3 + row * cellHeight, WidthMm = (double)width.Value, HeightMm = 0.2, StrokeWidthMm = 0.2 });
            for (int col = 0; col <= columns.Value; col++) result.Add(new GenericLabelObject { Id = id("tableline"), GroupId = group, Type = GenericObjectType.VerticalLine, LeftMm = 3 + col * cellWidth, TopMm = 3, WidthMm = 0.2, HeightMm = (double)height.Value, StrokeWidthMm = 0.2 });
            for (int row = 0; row < rows.Value; row++) for (int col = 0; col < columns.Value; col++) result.Add(new GenericLabelObject { Id = id("cell"), GroupId = group, Type = GenericObjectType.Text, Text = "内容", LeftMm = 3.7 + col * cellWidth, TopMm = 3.5 + row * cellHeight, WidthMm = Math.Max(0.5, cellWidth - 1.4), HeightMm = Math.Max(0.5, cellHeight - 1), FontSizePt = 7, WrapText = true, AutoShrinkText = true });
            return result.ToArray();
        }
    }
}
