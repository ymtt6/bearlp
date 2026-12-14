using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace bearlp
{
    /// <summary>
    /// 表单排版整理：按控件原始纵坐标聚类成行，再把行距统一拉开、行内文字垂直居中。
    /// 只调整位置，不改变控件、事件和数据绑定，所以升级后原有行为不变。
    /// </summary>
    internal static class UiPolish
    {
        private const int RowTolerance = 8;

        private sealed class Row
        {
            internal int Anchor;
            internal int Height;
            internal readonly List<Control> Items = new List<Control>();
        }

        /// <summary>整理一张卡片里的控件，返回内容底部（相对卡片）。</summary>
        internal static int SpreadRows(Control card, int top, int gap)
        {
            if (card == null) return top;
            var rows = new List<Row>();
            var controls = card.Controls.Cast<Control>()
                .Where(control => !(control is Panel))   // 复合面板（售后录入块）单独排布
                .OrderBy(control => control.Top).ThenBy(control => control.Left)
                .ToList();

            foreach (Control control in controls)
            {
                Row row = rows.LastOrDefault(item => Math.Abs(item.Anchor - control.Top) <= RowTolerance);
                if (row == null)
                {
                    row = new Row { Anchor = control.Top };
                    rows.Add(row);
                }
                row.Items.Add(control);
                row.Height = Math.Max(row.Height, control.Height);
            }

            int y = top;
            foreach (Row row in rows)
            {
                foreach (Control control in row.Items)
                {
                    bool centered = control is Label || control is CheckBox || control is RadioButton;
                    int offset = centered ? Math.Max(0, (row.Height - control.Height) / 2) : 0;
                    control.Top = y + offset;
                }
                y += row.Height + gap;
            }
            return y - gap;
        }

        /// <summary>排布卡片内的复合录入面板（如售后二维码三行字段）。</summary>
        internal static int LayoutEmbeddedPanel(Control panel, int left, int top, int width, int gap)
        {
            if (panel == null) return top;
            panel.Location = new Point(left, top);
            panel.Width = width;
            int bottom = SpreadRows(panel, 4, gap);
            panel.Height = Math.Max(60, bottom + 6);
            return top + panel.Height;
        }
    }
}
