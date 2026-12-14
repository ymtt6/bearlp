using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace bearlp
{
    internal sealed partial class GenericEditorPage
    {
        private readonly DataGridView layerGrid = new DataGridView {
            Name = "layerGrid", Dock = DockStyle.Fill, AutoGenerateColumns = false,
            AllowUserToAddRows = false, AllowUserToDeleteRows = false, AllowUserToResizeRows = false,
            MultiSelect = true, SelectionMode = DataGridViewSelectionMode.FullRowSelect,
            RowHeadersVisible = false, BackgroundColor = Theme.Surface, BorderStyle = BorderStyle.FixedSingle,
            AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill, RowTemplate = { Height = 27 }
        };
        private bool syncingLayers;

        private Control BuildLayerPanel()
        {
            var panel = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, Margin = Padding.Empty };
            panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            panel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            panel.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            var header = Row();
            header.Controls.Add(new Label { Text = UiText.Get("图层 · 上方为前景"), AutoSize = true, ForeColor = Theme.TextSecondary, Margin = new Padding(0, 4, 12, 3) });
            var menu = new ContextMenuStrip();
            Action<string, Action> item = (text, action) => menu.Items.Add(text, null, (s, e) => SafeEdit(action));
            item(UiText.Get("上移一层"), () => MoveLayers(1));
            item(UiText.Get("下移一层"), () => MoveLayers(-1));
            item(UiText.Get("置顶"), () => ChangeLayer(true));
            item(UiText.Get("置底"), () => ChangeLayer(false));
            item(UiText.Get("重命名图层"), BeginRenameLayer);
            item(UiText.Get("锁定所选图层"), () => LockObjects(true));
            item(UiText.Get("解锁所选图层"), () => LockObjects(false));
            var actions = ButtonAt(header, UiText.Get("图层操作 ▾"), () => { });
            actions.Height = 26;
            actions.Margin = new Padding(0, 0, 0, 3);
            actions.Click += (s, e) => menu.Show(actions, 0, actions.Height);
            panel.Controls.Add(header, 0, 0);
            layerGrid.Columns.Add(new DataGridViewTextBoxColumn {
                Name = "layerName", HeaderText = UiText.Get("图层名称"), FillWeight = 42, MinimumWidth = 90,
                ToolTipText = UiText.Get("双击或按 F2 编辑图层名称，原对象 ID 和关联字段保留。")
            });
            layerGrid.Columns.Add(new DataGridViewTextBoxColumn {
                Name = "layerDetail", HeaderText = UiText.Get("类型 / 字段"), ReadOnly = true, FillWeight = 38, MinimumWidth = 85
            });
            layerGrid.Columns.Add(new DataGridViewCheckBoxColumn {
                Name = "layerLocked", HeaderText = UiText.Get("锁定"), AutoSizeMode = DataGridViewAutoSizeColumnMode.None,
                Width = 48, MinimumWidth = 45, ToolTipText = UiText.Get("锁定后保护对象几何位置和层序。")
            });
            layerGrid.Columns.Add(new DataGridViewCheckBoxColumn {
                Name = "layerPrintable", HeaderText = UiText.Get(UiText.IsEnglish ? "打印" : "参与打印"), AutoSizeMode = DataGridViewAutoSizeColumnMode.None,
                Width = 76, MinimumWidth = 72, ToolTipText = UiText.Get("控制实际打印、PNG 和 PDF 输出。")
            });
            layerGrid.EditMode = DataGridViewEditMode.EditOnKeystrokeOrF2;
            layerGrid.SelectionChanged += (s, e) => LayerSelectionChanged();
            layerGrid.CellDoubleClick += (s, e) => { if (e.RowIndex >= 0 && e.ColumnIndex == 0) layerGrid.BeginEdit(true); };
            layerGrid.CurrentCellDirtyStateChanged += (s, e) => {
                if (!syncingLayers && layerGrid.IsCurrentCellDirty && layerGrid.CurrentCell is DataGridViewCheckBoxCell)
                    layerGrid.CommitEdit(DataGridViewDataErrorContexts.Commit);
            };
            layerGrid.CellEndEdit += (s, e) => {
                if (syncingLayers || loading || e.RowIndex < 0 || e.ColumnIndex != 0) return;
                var row = layerGrid.Rows[e.RowIndex];
                RenameLayer((string)row.Tag, Convert.ToString(row.Cells["layerName"].Value));
            };
            layerGrid.CellValidating += (s, e) => {
                if (syncingLayers || loading || e.RowIndex < 0 || e.ColumnIndex != 0) return;
                try {
                    NormalizeLayerName(Convert.ToString(e.FormattedValue));
                    layerGrid.Rows[e.RowIndex].ErrorText = "";
                } catch (ArgumentException error) {
                    e.Cancel = true;
                    layerGrid.Rows[e.RowIndex].ErrorText = UiText.Get(error.Message);
                    Notice(UiText.Get(error.Message), true);
                }
            };
            layerGrid.CellValueChanged += (s, e) => {
                if (syncingLayers || loading || e.RowIndex < 0 || e.ColumnIndex < 0) return;
                var row = layerGrid.Rows[e.RowIndex];
                string id = row.Tag as string;
                if (id == null) return;
                string name = layerGrid.Columns[e.ColumnIndex].Name;
                if (name == "layerLocked") SetLayerLocked(id, Convert.ToBoolean(row.Cells[e.ColumnIndex].Value));
                if (name == "layerPrintable") SetLayerPrintable(id, Convert.ToBoolean(row.Cells[e.ColumnIndex].Value));
            };
            layerGrid.DataError += (s, e) => { e.ThrowException = false; };
            panel.Controls.Add(layerGrid, 0, 1);
            return panel;
        }

        private void RefreshLayerRows()
        {
            if (spec?.GenericLayout == null || layerGrid.Columns.Count == 0) return;
            syncingLayers = true;
            try {
                layerGrid.Rows.Clear();
                foreach (var layer in spec.GenericLayout.Objects.Reverse()) {
                    int row = layerGrid.Rows.Add(LayerTitle(layer), layer.Type + (string.IsNullOrEmpty(layer.Field) ? "" : " · " + layer.Field), layer.Locked, layer.Printable);
                    layerGrid.Rows[row].Tag = layer.Id;
                    layerGrid.Rows[row].Cells["layerName"].ToolTipText = UiText.Get("对象 ID  ") + layer.Id;
                    if (!layer.Printable) layerGrid.Rows[row].DefaultCellStyle.ForeColor = Theme.TextMuted;
                }
                layerGrid.ClearSelection();
            } finally { syncingLayers = false; }
            SyncLayerSelection();
        }

        private static string LayerTitle(GenericLabelObject layer)
        {
            return string.IsNullOrWhiteSpace(layer.LayerName) ? layer.Id : layer.LayerName;
        }

        private void SyncLayerSelection()
        {
            if (syncingLayers || layerGrid.Rows.Count == 0 || spec == null) return;
            var ids = new HashSet<string>(SelectedItems().Select(o => o.Id), StringComparer.Ordinal);
            string primary = Selected?.Id;
            syncingLayers = true;
            try {
                DataGridViewRow current = null;
                foreach (DataGridViewRow row in layerGrid.Rows) {
                    row.Selected = ids.Contains((string)row.Tag);
                    if ((string)row.Tag == primary) current = row;
                }
                if (current != null && layerGrid.CurrentRow != current) layerGrid.CurrentCell = current.Cells["layerName"];
                foreach (DataGridViewRow row in layerGrid.Rows) row.Selected = ids.Contains((string)row.Tag);
            } finally { syncingLayers = false; }
        }

        private void LayerSelectionChanged()
        {
            if (syncingLayers || loading || spec == null) return;
            var selected = layerGrid.SelectedRows.Cast<DataGridViewRow>().Select(row => row.Tag as string).Where(id => id != null).ToArray();
            string primary = layerGrid.CurrentRow?.Tag as string;
            syncingLayers = true;
            bool wasLoading = loading;
            loading = true;
            try {
                selection.Clear();
                foreach (var layer in spec.GenericLayout.Objects.Where(o => selected.Contains(o.Id))) SelectWithGroup(layer);
                if (primary == null || !selection.Contains(primary)) primary = selected.FirstOrDefault();
                objects.SelectedIndex = primary == null ? -1 : Array.FindIndex(spec.GenericLayout.Objects, o => o.Id == primary);
            } finally { loading = wasLoading; syncingLayers = false; }
            ShowSelection();
        }

        private void BeginRenameLayer()
        {
            var current = layerGrid.CurrentRow;
            if (current == null) return;
            layerGrid.CurrentCell = current.Cells["layerName"];
            layerGrid.BeginEdit(true);
        }

        internal void RenameLayer(string id, string name)
        {
            var layer = spec?.GenericLayout.Objects.FirstOrDefault(o => o.Id == id);
            if (layer == null) return;
            name = NormalizeLayerName(name);
            if (layer.LayerName == name) return;
            layer.LayerName = name;
            CommitLayerChange();
        }
        internal void SetLayerLocked(string id, bool value)
        {
            var layer = spec?.GenericLayout.Objects.FirstOrDefault(o => o.Id == id);
            if (layer == null || layer.Locked == value) return;
            layer.Locked = value;
            CommitLayerChange();
        }
        internal void SetLayerPrintable(string id, bool value)
        {
            var layer = spec?.GenericLayout.Objects.FirstOrDefault(o => o.Id == id);
            if (layer == null || layer.Printable == value) return;
            layer.Printable = value;
            int disabled = 0;
            if (!value) {
                foreach (var dependent in spec.GenericLayout.Objects.Where(o => o.Printable && (o.BarcodeCaptionFor == id || o.FitTo == id))) {
                    dependent.Printable = false;
                    disabled++;
                }
            }
            CommitLayerChange();
            if (disabled > 0) Notice(UiText.Get("已同步关闭 ") + disabled + UiText.Get(" 个关联对象的参与打印；独立字段保持原设置。"), ThemeTone.Info);
        }

        private static string NormalizeLayerName(string name)
        {
            if (name != null && (name.Length > 128 || name.Any(char.IsControl)))
                throw new ArgumentException(UiText.Get("图层名称最多 128 个字符，且不能包含换行或控制字符。"));
            return string.IsNullOrWhiteSpace(name) ? null : name.Trim();
        }

        private void CommitLayerChange()
        {
            RefreshObjects(objects.SelectedIndex);
            BuildFields();
            UpdateModel(false);
        }

        internal void MoveLayers(int direction)
        {
            if (direction != 1 && direction != -1) throw new ArgumentOutOfRangeException(nameof(direction));
            var movable = spec.GenericLayout.Objects.Where(o => !o.Locked).ToArray();
            var selected = new HashSet<string>(SelectedItems().Where(o => !o.Locked).Select(o => o.Id));
            string primary = Selected?.Id;
            if (direction == 1) {
                for (int i = movable.Length - 2; i >= 0; i--)
                    if (selected.Contains(movable[i].Id) && !selected.Contains(movable[i + 1].Id)) SwapLayers(movable, i, i + 1);
            } else {
                for (int i = 1; i < movable.Length; i++)
                    if (selected.Contains(movable[i].Id) && !selected.Contains(movable[i - 1].Id)) SwapLayers(movable, i, i - 1);
            }
            ApplyLayerOrder(movable, primary);
        }

        private static void SwapLayers(GenericLabelObject[] layers, int first, int second)
        {
            var temporary = layers[first];
            layers[first] = layers[second];
            layers[second] = temporary;
        }

        private void ApplyLayerOrder(GenericLabelObject[] movable, string primary)
        {
            if (spec.GenericLayout.Objects.Where(o => !o.Locked).SequenceEqual(movable)) return;
            int next = 0;
            for (int i = 0; i < spec.GenericLayout.Objects.Length; i++)
                if (!spec.GenericLayout.Objects[i].Locked) spec.GenericLayout.Objects[i] = movable[next++];
            RefreshObjects(Math.Max(0, Array.FindIndex(spec.GenericLayout.Objects, o => o.Id == primary)));
            BuildFields();
            UpdateModel(false);
        }
    }
}
