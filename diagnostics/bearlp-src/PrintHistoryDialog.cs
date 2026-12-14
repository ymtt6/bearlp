using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;

namespace bearlp
{
    internal sealed class PrintHistoryDialog : Form
    {
        private readonly PrintHistoryStore store;
        private readonly TextBox search = new TextBox { Name="historySearch", Width=240 };
        private readonly ComboBox source = new ComboBox { Name="historySource", DropDownStyle=ComboBoxStyle.DropDownList, Width=115 };
        private readonly ComboBox state = new ComboBox { Name="historyState", DropDownStyle=ComboBoxStyle.DropDownList, Width=150 };
        private readonly DataGridView grid = new DataGridView { Name="historyGrid", Dock=DockStyle.Fill, ReadOnly=true, AllowUserToAddRows=false,
            AllowUserToDeleteRows=false, RowHeadersVisible=false, SelectionMode=DataGridViewSelectionMode.FullRowSelect, MultiSelect=false, AutoGenerateColumns=false };
        private readonly TextBox detail = new TextBox { Name="historyDetail", Dock=DockStyle.Fill, ReadOnly=true, Multiline=true, ScrollBars=ScrollBars.Vertical };
        private readonly Label status = new Label { Name="historyStatus", AutoSize=true, Dock=DockStyle.Fill, ForeColor=Theme.TextSecondary };
        private readonly Button query = new ThemeButton(UiText.Get("查询远程原作业")) { Name="historyQuery", AutoSize=true, Enabled=false };
        private List<PrintHistoryRecord> records = new List<PrintHistoryRecord>();
        internal static void ShowFor(IWin32Window owner)
        {
            using (var dialog = new PrintHistoryDialog()) dialog.ShowDialog(owner);
        }
        internal PrintHistoryDialog(string directory = null)
        {
            store=new PrintHistoryStore(directory);
            Text=UiText.Get("bearlp · 打印历史"); Name="printHistoryDialog"; StartPosition=FormStartPosition.CenterParent;
            Font=Theme.Regular(9F); ClientSize=new Size(1000,700); MinimumSize=new Size(760,560);
            var root=new TableLayoutPanel { Dock=DockStyle.Fill, ColumnCount=1, RowCount=5, Padding=new Padding(16) };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize)); root.RowStyles.Add(new RowStyle(SizeType.Percent,60));
            root.RowStyles.Add(new RowStyle(SizeType.Percent,40)); root.RowStyles.Add(new RowStyle(SizeType.AutoSize)); root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            var filters=new FlowLayoutPanel { AutoSize=true, Dock=DockStyle.Fill, WrapContents=true };
            source.Items.AddRange(new object[] { UiText.Get("全部来源"), UiText.Get("本地打印"), UiText.Get("远程发送"), UiText.Get("测试卡") }); source.SelectedIndex=0;
            state.Items.AddRange(new object[] { UiText.Get("全部状态"), UiText.Get("队列已接收"), UiText.Get("入队前失败"), UiText.Get("需要核对"), UiText.Get("实物已确认") }); state.SelectedIndex=0;
            filters.Controls.Add(new Label { Text=UiText.Get("搜索模板 / 队列 / ID"), AutoSize=true, Margin=new Padding(0,6,6,0) });
            filters.Controls.Add(search); filters.Controls.Add(source); filters.Controls.Add(state);
            var refresh=new ThemeButton(UiText.Get("刷新")) { Name="historyRefresh", AutoSize=true }; filters.Controls.Add(refresh);
            root.Controls.Add(filters,0,0);
            foreach(var column in new[] { new[] {"CreatedUtc",UiText.Get("时间"),"150"}, new[] {"TemplateName",UiText.Get("模板"),"160"}, new[] {"Queue",UiText.Get("目标队列"),"160"}, new[] {"Quantity",UiText.Get("数量"),"80"}, new[] {"StateText",UiText.Get("已知结果"),"260"} })
                grid.Columns.Add(new DataGridViewTextBoxColumn { Name=column[0], HeaderText=column[1], Width=int.Parse(column[2]), SortMode=DataGridViewColumnSortMode.NotSortable });
            root.Controls.Add(grid,0,1); root.Controls.Add(detail,0,2);
            var actions=new FlowLayoutPanel { Dock=DockStyle.Fill, AutoSize=true }; actions.Controls.Add(query);
            actions.Controls.Add(new Label { Text=UiText.Get("当前 Windows 用户的记录；预览与导出不计入。不会从历史重新发送打印。"), AutoSize=true, Margin=new Padding(8,8,0,0) });
            root.Controls.Add(actions,0,3); root.Controls.Add(status,0,4); Controls.Add(root);
            refresh.Click+=(s,e)=>Reload(); search.TextChanged+=(s,e)=>Filter(); source.SelectedIndexChanged+=(s,e)=>Filter(); state.SelectedIndexChanged+=(s,e)=>Filter();
            grid.SelectionChanged+=(s,e)=>ShowDetail();
            query.Click+=(s,e)=> { var record=Selected(); if(record!=null && record.Source=="remote") { RemotePrintDialog.ShowQuery(this,record.Endpoint,record.JobId); Reload(); } };
            Theme.Apply(this); Reload();
        }
        private PrintHistoryRecord Selected() => grid.CurrentRow?.Tag as PrintHistoryRecord;
        internal void Reload()
        {
            store.ImportLegacy(); records=store.ReadAll(); Filter();
        }
        internal static bool Matches(PrintHistoryRecord record, string text, int sourceIndex, int stateIndex)
        {
            if(sourceIndex>0 && record.Source != new[] {"","local","remote","test-card"}[sourceIndex]) return false;
            bool accepted=record.State=="accepted" || record.State=="queue-completed";
            if(stateIndex==1 && !accepted || stateIndex==2 && record.State!="failed" || stateIndex==3 && (accepted || record.State=="failed" || record.State=="confirmed") || stateIndex==4 && record.State!="confirmed") return false;
            string combined=string.Join(" ",record.TemplateName,record.Queue,record.JobId,record.Id,record.Station,record.Endpoint);
            return string.IsNullOrWhiteSpace(text) || combined.IndexOf(text.Trim(),StringComparison.CurrentCultureIgnoreCase)>=0;
        }
        private void Filter()
        {
            string selected=Selected()?.Id;
            grid.Rows.Clear();
            foreach(var record in records.Where(r=>Matches(r,search.Text,source.SelectedIndex,state.SelectedIndex))) {
                DateTime time; string stamp=DateTime.TryParse(record.CreatedUtc,CultureInfo.InvariantCulture,DateTimeStyles.RoundtripKind,out time) ? time.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss") : record.CreatedUtc;
                int i=grid.Rows.Add(stamp,record.TemplateName,record.Queue,record.LabelCount+(record.Source=="remote" ? UiText.Get(" 份") : UiText.Get(" 记录 × ")+record.DriverCopies),PrintHistoryIntegration.StateLabel(record.State));
                grid.Rows[i].Tag=record;
                if(record.Id==selected) grid.CurrentCell=grid.Rows[i].Cells[0];
            }
            status.Text=UiText.Get("共 ")+records.Count+UiText.Get(" 条，显示 ")+grid.Rows.Count+UiText.Get(" 条。")+(UiText.Get(PrintHistoryStore.LastWarning) ?? ""); ShowDetail();
        }
        private void ShowDetail()
        {
            var record=Selected(); query.Enabled=record!=null && record.Source=="remote" && PrintHistoryIntegration.SafeEndpoint(record.Endpoint)!=null && !string.IsNullOrWhiteSpace(record.JobId);
            detail.Text=record==null ? UiText.Get("选择一条记录查看详情。") : string.Join(Environment.NewLine,
                UiText.Get("记录 ID：")+record.Id, UiText.Get("原作业 ID：")+(record.JobId ?? UiText.Get("本地提交，未分配远程 jobId")), UiText.Get("来源：")+record.Source,
                UiText.Get("创建时间：")+record.CreatedUtc, UiText.Get("更新时间：")+record.UpdatedUtc, UiText.Get("模板：")+record.TemplateName,
                UiText.Get("模板快照 SHA-256：")+(record.TemplateSha256 ?? UiText.Get("旧记录未提供")),
                record.Source=="remote" ? UiText.Get("模板哈希为远端预览版本。") : UiText.Get("模板哈希为本次内存 XML 快照，不等同于磁盘原文件哈希。"),
                UiText.Get("业务数据 SHA-256：")+(record.DataSha256 ?? UiText.Get("旧记录未提供")), UiText.Get("字段数量：")+record.FieldCount,
                string.IsNullOrEmpty(record.CalibrationSha256) ? UiText.Get("设备校准：未应用或旧记录未提供") :
                    UiText.Get("设备校准：X ") + record.CalibrationOffsetXMm.ToString("+0.###;-0.###;0") + " / Y " + record.CalibrationOffsetYMm.ToString("+0.###;-0.###;0") +
                    UiText.Get(" mm，") + record.CalibrationDpiX + "×" + record.CalibrationDpiY + UiText.Get(" DPI；快照 ") + record.CalibrationSha256,
                UiText.Get("目标：")+record.Queue, UiText.Get("数量：")+record.LabelCount+(record.Source=="remote" ? UiText.Get(" 请求份数") : UiText.Get(" 输入记录 × 驱动份数 ")+record.DriverCopies+UiText.Get("（不等于物理标签枚数，拼版/补位另计）")),
                UiText.Get("工位：")+record.Station+" "+record.Endpoint, UiText.Get("结果：")+PrintHistoryIntegration.StateLabel(record.State), UiText.Get("结果类型：")+record.ResultCode,
                UiText.Get("记录不含原始业务字段。队列接收或队列完成均不代表实际出纸。查询远程记录需重新输入工位密钥。"));
        }
    }
}
