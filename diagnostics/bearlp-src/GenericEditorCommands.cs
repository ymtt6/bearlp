using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace bearlp
{
    internal sealed partial class GenericEditorPage
    {
        private readonly TemplateEditHistory editHistory = new TemplateEditHistory();
        private readonly HashSet<string> selection = new HashSet<string>();
        private GenericLabelObject[] copiedObjects;
        private TemplateImageResource[] copiedImages = new TemplateImageResource[0];
        private TemplateFieldDefinition[] copiedFields = new TemplateFieldDefinition[0];
        private BusinessFieldRule[] copiedRules = new BusinessFieldRule[0];
        private Dictionary<string, double> copiedFactoryLeft = new Dictionary<string, double>();
        private sealed class FieldInputState
        {
            internal Dictionary<string, string> Values;
            internal HashSet<string> Samples;
            internal DateTime JobDate;
        }
        private readonly Dictionary<string, FieldInputState> inputStates = new Dictionary<string, FieldInputState>();
        private string BindingSignature()
        {
            string signature = string.Join("\n", spec.GenericLayout.Objects.OrderBy(o => o.Id).Select(o => o.Id + "=" + o.Field));
            if (TemplateBusinessRules.HasRules(spec.GenericLayout)) signature += "\n" + new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(new {
                Rules = spec.GenericLayout.Rules,
                Fields = spec.GenericLayout.Fields,
                Conditions = spec.GenericLayout.Objects.Select(o => new { o.Id, o.VisibleWhenField, o.VisibleWhenOperator, o.VisibleWhenValue }).ToArray()
            });
            return signature;
        }
        private void SaveInputState()
        {
            inputStates[BindingSignature()] = new FieldInputState {
                Values = new Dictionary<string, string>(values, StringComparer.Ordinal),
                Samples = new HashSet<string>(sampleInputs, StringComparer.Ordinal), JobDate = inputJobDate
            };
        }
        private bool selectingBox, resizing, showGrid, snapGrid, placementPending, addingWrappedText, applyDragSnap;

        private void DrawGrid(Graphics g, float scale)
        {
            float dots = spec.PreviewDpi / 25.4f;
            using (var pen = new Pen(Color.FromArgb(80, Color.SteelBlue), 1 / scale))
            using (var font = new Font("Arial", Math.Max(4, 8 / scale), GraphicsUnit.Pixel)) {
                for (int x = 0; x <= spec.LabelWidthMm; x += 5) {
                    g.DrawLine(pen, x * dots, 0, x * dots, preview.Height);
                    g.DrawString(x.ToString(), font, Brushes.SteelBlue, x * dots, 0);
                }
                for (int y = 0; y <= spec.LabelHeightMm; y += 5) {
                    g.DrawLine(pen, 0, y * dots, preview.Width, y * dots);
                    g.DrawString(y.ToString(), font, Brushes.SteelBlue, 0, y * dots);
                }
            }
            var selected = Selected;
            if (selected == null) return;
            using (var guide = new Pen(Color.DeepSkyBlue, 1 / scale)) {
                guide.DashStyle = System.Drawing.Drawing2D.DashStyle.Dash;
                g.DrawLine(guide, (float)(selected.LeftMm * dots), 0, (float)(selected.LeftMm * dots), preview.Height);
                g.DrawLine(guide, 0, (float)(selected.TopMm * dots), preview.Width, (float)(selected.TopMm * dots));
            }
        }

        private void BuildDesignTools(FlowLayoutPanel tools)
        {
            var menu = new ContextMenuStrip();
            Action<string, Action> insert = (label, action) => menu.Items.Add(label, null, (s, e) => SafeEdit(action));
            insert(UiText.Get("文字"), () => BeginPlaceObject(GenericObjectType.Text));
            insert(UiText.Get("多行文本框"), AddWrappedText);
            insert("Code 128", () => BeginPlaceObject(GenericObjectType.Code128));
            insert("EAN-13", () => BeginPlaceObject(GenericObjectType.Ean13));
            insert(UiText.Get("QR 二维码"), () => BeginPlaceObject(GenericObjectType.QrCode));
            insert("Code 39", () => BeginPlaceObject(GenericObjectType.Code39));
            insert("EAN-8", () => BeginPlaceObject(GenericObjectType.Ean8));
            insert("UPC-A", () => BeginPlaceObject(GenericObjectType.UpcA));
            insert(UiText.Get("ITF-14（包装箱）"), () => BeginPlaceObject(GenericObjectType.Itf14));
            insert("GS1-128", () => BeginPlaceObject(GenericObjectType.Gs1128));
            insert("Data Matrix", () => BeginPlaceObject(GenericObjectType.DataMatrix));
            insert("GS1 DataMatrix", () => BeginPlaceObject(GenericObjectType.Gs1DataMatrix));
            insert(UiText.Get("图片 / Logo…"), AddImage);
            insert(UiText.Get("矩形框"), () => BeginPlaceObject(GenericObjectType.Rectangle));
            insert(UiText.Get("椭圆"), () => BeginPlaceObject(GenericObjectType.Ellipse));
            insert(UiText.Get("横线"), () => BeginPlaceObject(GenericObjectType.HorizontalLine));
            insert(UiText.Get("竖线"), () => BeginPlaceObject(GenericObjectType.VerticalLine));
            insert(UiText.Get("固定表格…"), AddTable);
            var add = ButtonAt(tools, UiText.Get("插入 ▾"), () => { });
            add.Click += (s, e) => menu.Show(add, 0, add.Height);
            ButtonAt(tools, UiText.Get("撤销"), UndoEdit);
            ButtonAt(tools, UiText.Get("重做"), RedoEdit);
            smartLayoutButton = ButtonAt(tools, UiText.Get("智能排版"), RunSmartLayout);
            smartLayoutButton.Name = "smartLayout";
            targetTip.SetToolTip(smartLayoutButton, UiText.Get("根据当前内容自动调整布局；保留锁定对象与条码尺寸，可整次撤销。"));
            var edit = new ContextMenuStrip();
            Action<string, Action> command = (label, action) => edit.Items.Add(UiText.Get(label), null, (s, e) => SafeEdit(action));
            command(UiText.Get("复制 Ctrl+C"), CopyObjects);
            command(UiText.Get("粘贴 Ctrl+V"), PasteObjects);
            command(UiText.Get("删除 Delete"), DeleteObject);
            command(UiText.Get("编辑多行文字…"), EditText);
            command(UiText.Get("组合"), () => GroupObjects(true));
            command(UiText.Get("取消组合"), () => GroupObjects(false));
            command(UiText.Get("锁定"), () => LockObjects(true));
            command(UiText.Get("解锁"), () => LockObjects(false));
            foreach (string name in new[] { "左对齐", "右对齐", "顶对齐", "底对齐", "水平居中", "垂直居中", "水平等距", "垂直等距" }) {
                string operation = name;
                command(name, () => AlignObjects(operation));
            }
            command(UiText.Get("置顶"), () => ChangeLayer(true));
            command(UiText.Get("置底"), () => ChangeLayer(false));
            command(UiText.Get("显示 / 隐藏毫米网格"), () => { showGrid = !showGrid; canvas.Invalidate(); });
            command(UiText.Get("开启 / 关闭 0.5mm 吸附"), () => { snapGrid = !snapGrid; Notice(snapGrid ? UiText.Get("已开启 0.5mm 吸附") : UiText.Get("已关闭吸附")); });
            var editButton = ButtonAt(tools, UiText.Get("编辑 ▾"), () => { });
            editButton.Click += (s, e) => edit.Show(editButton, 0, editButton.Height);
            ButtonAt(tools, UiText.Get("字段…"), EditFields);
            ButtonAt(tools, UiText.Get("业务规则…"), EditBusinessRules).Name = "editBusinessRules";
            properties.Enter += (s, e) => FieldKeyConverter.Keys = spec?.GenericLayout.Fields.Select(f => f.Key).Union(spec.GenericLayout.FieldNames()).ToArray() ?? new string[0];
        }
        private void AddWrappedText()
        {
            addingWrappedText = true;
            try { BeginPlaceObject(GenericObjectType.Text); }
            finally { addingWrappedText = false; }
        }
        private void BeginPlaceObject(GenericObjectType type)
        {
            int before = spec.GenericLayout.Objects.Length;
            AddObject(type);
            if (spec.GenericLayout.Objects.Length > before) BeginPlacement();
        }
        private void BeginPlacement()
        {
            selection.Clear();
            if (Selected != null) SelectWithGroup(Selected);
            placementPending = true;
            canvas.Cursor = Cursors.Cross;
            Notice(UiText.Get("在画布单击放置对象，可拖动调整尺寸；Esc 保留当前位置。"));
        }
        private void SafeEdit(Action operation)
        {
            try { operation(); }
            catch (Exception ex) { ErrorBox(ex); }
        }
        private IEnumerable<GenericLabelObject> SelectedItems()
        {
            if (selection.Count == 0 && Selected != null) return new[] { Selected };
            return spec.GenericLayout.Objects.Where(o => selection.Contains(o.Id)).ToArray();
        }
        private void SelectWithGroup(GenericLabelObject item)
        {
            selection.Add(item.Id);
            if (!string.IsNullOrEmpty(item.GroupId))
                foreach (var member in spec.GenericLayout.Objects.Where(o => o.GroupId == item.GroupId)) selection.Add(member.Id);
        }
        private static double Distance(Point a, PointF b)
        {
            return Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));
        }
        private bool HitObject(GenericLabelObject item, RectangleF box, Point point)
        {
            if (!box.Contains(point)) return false;
            if (item.Type != GenericObjectType.Rectangle && item.Type != GenericObjectType.Ellipse) return true;
            float edge = Math.Max(3, (float)(item.StrokeWidthMm * spec.PreviewDpi / 25.4));
            if (item.Type == GenericObjectType.Rectangle)
                return point.X <= box.Left + edge || point.X >= box.Right - edge || point.Y <= box.Top + edge || point.Y >= box.Bottom - edge;
            double x = (point.X - box.Left - box.Width / 2) / (box.Width / 2);
            double y = (point.Y - box.Top - box.Height / 2) / (box.Height / 2);
            return Math.Abs(x * x + y * y - 1) <= edge * 4 / Math.Min(box.Width, box.Height);
        }
        private string UniqueId(string stem)
        {
            int suffix = 1;
            while (spec.GenericLayout.Objects.Any(o => o.Id == stem + suffix)) suffix++;
            return stem + suffix;
        }
        private void RestoreEdit(LabelSpec restored)
        {
            if (restored == null) return;
            string primary = Selected?.Id;
            string[] previousSelection = SelectedItems().Select(o => o.Id).ToArray();
            SaveInputState();
            spec = restored;
            FieldInputState state;
            if (inputStates.TryGetValue(BindingSignature(), out state)) {
                values = new Dictionary<string, string>(state.Values, StringComparer.Ordinal);
                inputJobDate = state.JobDate;
                sampleInputs.Clear();
                foreach (var key in state.Samples) sampleInputs.Add(key);
            }
            selection.Clear();
            foreach (var item in spec.GenericLayout.Objects.Where(o => previousSelection.Contains(o.Id))) SelectWithGroup(item);
            dirty = true;
            paper.SelectedObject = new PaperProperties(spec);
            RefreshObjects(Math.Max(0, Array.FindIndex(spec.GenericLayout.Objects, o => o.Id == primary)));
            BuildFields();
            RenderPreview();
            UpdateTitle();
        }
        private void UndoEdit() { RestoreEdit(editHistory.Undo()); }
        private void RedoEdit() { RestoreEdit(editHistory.Redo()); }
        private void CopyObjects()
        {
            copiedObjects = SelectedItems().Select(o => o.Clone()).ToArray();
            foreach (var item in copiedObjects.Where(o => o.FactoryRole == GenericFactoryRole.Hri || o.FactoryRole == GenericFactoryRole.ProductionDate))
                item.FactoryAnchorId = FactoryAnchorFor(item)?.Id;
            copiedFactoryLeft.Clear();
            if (page != null && activeCell < page.Cells.Count && page.Cells[activeCell].ObjectBounds != null)
                foreach (var item in copiedObjects.Where(o => o.FactoryRole != GenericFactoryRole.None))
                {
                    int index = Array.FindIndex(spec.GenericLayout.Objects, o => o.Id == item.Id);
                    var cell = page.Cells[activeCell];
                    if (index < 0 || index >= cell.ObjectBounds.Length || cell.ObjectBounds[index].IsEmpty) continue;
                    double origin = activeCell * (spec.LabelWidthMm + spec.ColumnGapMm + spec.ColumnContentOffsetMm) + spec.OffsetXMm;
                    copiedFactoryLeft[item.Id] = cell.ObjectBounds[index].Left * 25.4 / spec.PreviewDpi - origin;
                }
            copiedImages = spec.GenericLayout.Images.Where(r => copiedObjects.Any(o => o.ImageResourceId == r.Id)).Select(r => r.Clone()).ToArray();
            copiedRules = (spec.GenericLayout.Rules ?? new BusinessFieldRule[0]).Select(r => r.Clone()).ToArray();
            var referenced = TemplateBusinessRules.HasRules(spec.GenericLayout) ? new HashSet<string>(TemplateBusinessRules.ReferencedFields(spec.GenericLayout), StringComparer.Ordinal) : new HashSet<string>();
            copiedFields = spec.GenericLayout.Fields.Where(f => copiedObjects.Any(o => o.Field == f.Key || o.VisibleWhenField == f.Key) || referenced.Contains(f.Key)).Select(f => f.Clone()).ToArray();
            Notice(UiText.Get("已复制 ") + copiedObjects.Length + UiText.Get(" 个对象"));
        }
        private void PasteObjects()
        {
            if (copiedObjects == null || copiedObjects.Length == 0) return;
            var additions = copiedObjects.Select(o => o.Clone()).ToArray();
            var rules = (spec.GenericLayout.Rules ?? new BusinessFieldRule[0]).Select(r => r.Clone()).ToList();
            foreach (var rule in copiedRules) {
                var existing = rules.FirstOrDefault(r => r.TargetField == rule.TargetField);
                if (existing != null && (existing.Kind != rule.Kind || existing.Expression != rule.Expression || existing.SourceField != rule.SourceField || existing.DateFormat != rule.DateFormat))
                    throw new InvalidOperationException(UiText.Get("粘贴对象的计算字段规则与当前模板冲突：") + rule.TargetField);
                if (existing == null) rules.Add(rule.Clone());
            }
            var ids = new Dictionary<string, string>();
            var groups = new Dictionary<string, string>();
            var imageIds = new Dictionary<string, string>();
            var resources = spec.GenericLayout.Images.ToList();
            foreach (var resource in copiedImages) {
                var existing = resources.FirstOrDefault(r => r.PngBase64 == resource.PngBase64);
                if (existing != null) { imageIds[resource.Id] = existing.Id; continue; }
                var next = resource.Clone();
                if (resources.Any(r => r.Id == next.Id)) next.Id = "image-" + Guid.NewGuid().ToString("N");
                imageIds[resource.Id] = next.Id;
                resources.Add(next);
            }
            var fields = spec.GenericLayout.Fields.ToList();
            foreach (var field in copiedFields)
                if (!fields.Any(f => f.Key == field.Key)) fields.Add(field.Clone());
            foreach (var item in additions) ids[item.Id] = "copy_" + Guid.NewGuid().ToString("N");
            foreach (var item in additions) {
                string sourceId = item.Id;
                item.Id = ids[item.Id];
                item.LeftMm += 2;
                item.TopMm += 2;
                item.Locked = false;
                if (item.ImageResourceId != null && imageIds.ContainsKey(item.ImageResourceId)) item.ImageResourceId = imageIds[item.ImageResourceId];
                if (!string.IsNullOrEmpty(item.GroupId)) {
                    if (!groups.ContainsKey(item.GroupId)) groups[item.GroupId] = Guid.NewGuid().ToString("N");
                    item.GroupId = groups[item.GroupId];
                }
                if (item.BarcodeCaptionFor != null) {
                    if (ids.ContainsKey(item.BarcodeCaptionFor)) item.BarcodeCaptionFor = ids[item.BarcodeCaptionFor];
                    else if (!spec.GenericLayout.Objects.Any(o => o.Id == item.BarcodeCaptionFor)) item.BarcodeCaptionFor = null;
                }
                if (item.FitTo != null) {
                    if (ids.ContainsKey(item.FitTo)) item.FitTo = ids[item.FitTo];
                    else if (!spec.GenericLayout.Objects.Any(o => o.Id == item.FitTo)) item.FitTo = null;
                }
                if (!string.IsNullOrEmpty(item.FactoryAnchorId))
                {
                    string mapped;
                    if (ids.TryGetValue(item.FactoryAnchorId, out mapped))
                    {
                        item.FactoryAnchorId = mapped;
                        item.FactoryOriginLeftMm += 2;
                    }
                    else if (!spec.GenericLayout.Objects.Any(o => o.Id == item.FactoryAnchorId))
                    {
                        item.FactoryAnchorId = null;
                        double visibleLeft;
                        if (copiedFactoryLeft.TryGetValue(sourceId, out visibleLeft)) item.LeftMm = visibleLeft + 2;
                        if (item.FactoryRole == GenericFactoryRole.ProductionDate) item.FactoryDateAlign = GenericFactoryDateAlign.Fixed;
                        if (item.FactoryRole == GenericFactoryRole.Hri) item.TextAlign = GenericTextAlign.Left;
                    }
                }
            }
            var candidate = spec.GenericLayout.Clone();
            candidate.Rules = rules.ToArray(); candidate.Fields = fields.ToArray(); candidate.Objects = candidate.Objects.Concat(additions).ToArray();
            if (TemplateBusinessRules.HasRules(candidate)) { string issue = TemplateBusinessRules.Validate(candidate); if (issue != null) throw new InvalidOperationException(issue); }
            if (additions.Any(o => o.FactoryRole != GenericFactoryRole.None)) spec.GenericLayout.LegacyFactoryCompatibility = true;
            spec.GenericLayout.Images = resources.ToArray();
            spec.GenericLayout.Fields = fields.ToArray();
            spec.GenericLayout.Rules = rules.ToArray();
            spec.GenericLayout.Objects = spec.GenericLayout.Objects.Concat(additions).ToArray();
            selection.Clear();
            foreach (var item in additions) selection.Add(item.Id);
            RefreshObjects(spec.GenericLayout.Objects.Length - 1);
            UpdateModel(true);
        }
        private void GroupObjects(bool grouped)
        {
            string group = grouped ? Guid.NewGuid().ToString("N") : null;
            foreach (var item in SelectedItems().Where(o => !o.Locked)) item.GroupId = group;
            UpdateModel(false);
            properties.Refresh();
        }
        private void LockObjects(bool locked)
        {
            foreach (var item in SelectedItems()) item.Locked = locked;
            CommitLayerChange();
            properties.Refresh();
        }
        private void ChangeLayer(bool top)
        {
            string primary = Selected?.Id;
            var selected = SelectedItems().Where(o => !o.Locked).ToArray();
            var rest = spec.GenericLayout.Objects.Where(o => !o.Locked).Except(selected);
            ApplyLayerOrder((top ? rest.Concat(selected) : selected.Concat(rest)).ToArray(), primary);
        }
        private void AlignObjects(string operation)
        {
            var items = SelectedItems().Where(o => !o.Locked).ToArray();
            if (items.Length < 2) { Notice(UiText.Get("请用 Ctrl 或框选选择至少两个对象")); return; }
            var before = items.ToDictionary(o => o.Id, o => o.LeftMm);
            double left = items.Min(o => o.LeftMm), top = items.Min(o => o.TopMm);
            double right = items.Max(o => o.LeftMm + o.WidthMm), bottom = items.Max(o => o.TopMm + o.HeightMm);
            if (operation.EndsWith("等距")) {
                bool horizontal = operation.StartsWith("水平");
                var ordered = items.OrderBy(o => horizontal ? o.LeftMm : o.TopMm).ToArray();
                double total = items.Sum(o => horizontal ? o.WidthMm : o.HeightMm);
                double gap = ((horizontal ? right - left : bottom - top) - total) / (items.Length - 1);
                double cursor = horizontal ? left : top;
                foreach (var item in ordered) {
                    if (horizontal) item.LeftMm = cursor;
                    else item.TopMm = cursor;
                    cursor += (horizontal ? item.WidthMm : item.HeightMm) + gap;
                }
            } else foreach (var item in items) {
                switch (operation) {
                    case "左对齐": item.LeftMm = left; break;
                    case "右对齐": item.LeftMm = right - item.WidthMm; break;
                    case "顶对齐": item.TopMm = top; break;
                    case "底对齐": item.TopMm = bottom - item.HeightMm; break;
                    case "水平居中": item.LeftMm = (left + right - item.WidthMm) / 2; break;
                    case "垂直居中": item.TopMm = (top + bottom - item.HeightMm) / 2; break;
                }
            }
            AdjustFactoryGroupAnchors(items, before);
            UpdateModel(false);
            properties.Refresh();
        }
        private void AddImage()
        {
            using (var dialog = new OpenFileDialog { Filter = UiText.Get("图片 (*.png;*.jpg;*.jpeg)|*.png;*.jpg;*.jpeg") }) {
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                var resource = TemplateImageResource.FromFile(dialog.FileName);
                var oldImages = spec.GenericLayout.Images;
                var oldObjects = spec.GenericLayout.Objects;
                spec.GenericLayout.Images = oldImages.Concat(new[] { resource }).ToArray();
                var item = new GenericLabelObject { Id = UniqueId("image"), Type = GenericObjectType.Image, ImageResourceId = resource.Id,
                    LeftMm = 3, TopMm = 3, WidthMm = Math.Min(20, spec.LabelWidthMm - 6), HeightMm = Math.Min(12, spec.LabelHeightMm - 6) };
                spec.GenericLayout.Objects = oldObjects.Concat(new[] { item }).ToArray();
                if (!PlaceNewObject(item)) {
                    spec.GenericLayout.Images = oldImages; spec.GenericLayout.Objects = oldObjects;
                    throw new InvalidOperationException(UiText.Get("没有找到放置图片的空位，请先移动已有对象。"));
                }
                RefreshObjects(spec.GenericLayout.Objects.Length - 1); UpdateModel(true);
                BeginPlacement();
            }
        }
        private void AddTable()
        {
            using (var dialog = new TableInsertDialog(spec.LabelWidthMm, spec.LabelHeightMm)) {
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                var previous = spec.GenericLayout.Objects;
                spec.GenericLayout.Objects = previous.Concat(dialog.CreateObjects()).ToArray();
                try {
                    using (LabelRenderer.RenderPageBitmap(spec, FirstPage(Data(true, out _)), spec.PreviewDpi, out _)) { }
                } catch {
                    spec.GenericLayout.Objects = previous;
                    throw;
                }
                RefreshObjects(spec.GenericLayout.Objects.Length - 1); UpdateModel(true);
                BeginPlacement();
            }
        }
        private void EditFields()
        {
            using (var dialog = new TemplateFieldEditor(spec.GenericLayout)) {
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                SaveInputState();
                dialog.Apply(spec.GenericLayout);
                var nextValues = new Dictionary<string, string>(StringComparer.Ordinal);
                var nextSamples = new HashSet<string>(StringComparer.Ordinal);
                foreach (var pair in values) {
                    string key;
                    if (!dialog.RenamedKeys.TryGetValue(pair.Key, out key)) key = pair.Key;
                    nextValues[key] = pair.Value;
                    if (sampleInputs.Contains(pair.Key)) nextSamples.Add(key);
                }
                values = nextValues;
                sampleInputs.Clear();
                foreach (var key in nextSamples) sampleInputs.Add(key);
                SaveInputState();
                UpdateModel(true);
            }
        }
        private void EditBusinessRules()
        {
            using (var dialog = new BusinessRulesDialog(spec.GenericLayout)) {
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                SaveInputState(); dialog.Apply(spec.GenericLayout); SaveInputState(); UpdateModel(true);
                Notice(UiText.Get("业务规则已应用；计算字段自动生成，条件显示按每条业务数据判断。保存模板后可重开使用。"), ThemeTone.Info);
            }
        }
        private void EditText()
        {
            if (Selected == null || Selected.Type != GenericObjectType.Text || Selected.Locked) return;
            using (var dialog = new Form { Text = UiText.Get("文字内容 / 前缀"), Width = 500, Height = 330, StartPosition = FormStartPosition.CenterParent }) {
                var input = new TextBox { Multiline = true, AcceptsReturn = true, ScrollBars = ScrollBars.Vertical, Dock = DockStyle.Fill, Text = Selected.Text ?? "" };
                var save = new Button { Text = UiText.Get("确定"), Dock = DockStyle.Bottom, Height = 36, DialogResult = DialogResult.OK };
                dialog.Controls.Add(input); dialog.Controls.Add(save); dialog.AcceptButton = save;
                if (dialog.ShowDialog(this) == DialogResult.OK) { Selected.Text = input.Text; UpdateModel(false); properties.Refresh(); }
            }
        }
        private void ExportTemplate()
        {
            using (var dialog = new TemplateExportDialog()) {
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                ExportSelectedFormat(dialog.SelectedFormat);
            }
        }

        private void ExportSelectedFormat(TemplateExportFormat format)
        {
            try {
                string extension = TemplateExportDialog.ExtensionFor(format);
                string filename = string.IsNullOrWhiteSpace(spec.GenericLayout.Name) ? "标签" : spec.GenericLayout.Name;
                foreach (char invalid in Path.GetInvalidFileNameChars()) filename = filename.Replace(invalid, '_');
                using (var dialog = new SaveFileDialog {
                    Title = UiText.Get("导出 ") + format.ToString().ToUpperInvariant(),
                    Filter = format.ToString().ToUpperInvariant() + UiText.Get(" 文件 (*") + extension + ")|*" + extension,
                    DefaultExt = extension.Substring(1), AddExtension = true,
                    FileName = filename + extension, OverwritePrompt = true
                }) {
                    if (dialog.ShowDialog(this) != DialogResult.OK) return;
                    try {
                        UseWaitCursor = true;
                        Notice(UiText.Get("正在导出 ") + format.ToString().ToUpperInvariant() + UiText.Get("，请稍候。"), ThemeTone.Info);
                        Update();
                        WriteTemplateExport(format, dialog.FileName);
                    } finally { UseWaitCursor = false; }
                    Notice(UiText.Get("已导出 ") + dialog.FileName);
                }
            } catch (Exception ex) { ErrorBox(ex); }
        }

        internal void WriteTemplateExport(TemplateExportFormat format, string destination)
        {
            RequireOutputExtension(destination, TemplateExportDialog.ExtensionFor(format));
            switch (format) {
                case TemplateExportFormat.Xml:
                    TemplateExporter.ExportXml(spec, destination);
                    return;
                case TemplateExportFormat.Btw:
                    TemplateExporter.ExportBtw(spec, destination);
                    return;
                case TemplateExportFormat.Pdf:
                    var pdfData = Data(false, out _);
                    TemplateExporter.WriteAtomic(destination, temporary =>
                        PrintService.ExportPdf(spec, PrintService.BuildBatch(pdfData, (int)copies.Value, 0), temporary, spec.PreviewDpi, 0, 0));
                    return;
                case TemplateExportFormat.Png:
                    var imageData = Data(false, out _);
                    using (var image = LabelRenderer.RenderPageBitmap(spec, FirstPage(imageData), spec.PreviewDpi, out _))
                        TemplateExporter.WriteAtomic(destination, temporary => image.Save(temporary, System.Drawing.Imaging.ImageFormat.Png));
                    return;
                default:
                    throw new ArgumentOutOfRangeException(nameof(format));
            }
        }

        private void ExportPdf()
        {
            try {
                var data = Data(false, out _);
                using (var dialog = new SaveFileDialog { Filter = UiText.Get("PDF 文件 (*.pdf)|*.pdf"), FileName = "标签.pdf" }) {
                    if (dialog.ShowDialog(this) != DialogResult.OK) return;
                    RequireOutputExtension(dialog.FileName, ".pdf");
                    PrintService.ExportPdf(spec, PrintService.BuildBatch(data, (int)copies.Value, 0), dialog.FileName, spec.PreviewDpi, 0, 0);
                    Notice(UiText.Get("已导出 ") + dialog.FileName);
                }
            } catch (Exception ex) { ErrorBox(ex); }
        }

        public sealed class FieldKeyConverter : StringConverter
        {
            public FieldKeyConverter() { }
            internal static string[] Keys = new string[0];
            public override bool GetStandardValuesSupported(ITypeDescriptorContext context) => true;
            public override bool GetStandardValuesExclusive(ITypeDescriptorContext context) => false;
            public override StandardValuesCollection GetStandardValues(ITypeDescriptorContext context) => new StandardValuesCollection(Keys);
        }
        private sealed class ImageProperties : ObjectProperties
        {
            internal ImageProperties(GenericLabelObject item) : base(item) { }
            [Category("4 图片")] public GenericImageFit 适配 { get => obj.ImageFit; set => obj.ImageFit = value; }
            [Category("4 图片")] public bool 黑白 { get => obj.ImageMonochrome; set => obj.ImageMonochrome = value; }
            [Category("4 图片")] public int 黑白阈值 { get => obj.ImageThreshold; set => obj.ImageThreshold = value; }
        }
        private sealed class WrappedTextProperties : ContentProperties
        {
            internal WrappedTextProperties(GenericLabelObject item) : base(item) { }
            [Category("4 文本框")] public bool 自动换行 { get => obj.WrapText; set => obj.WrapText = value; }
            [Category("4 文本框")] public string 字体 { get => obj.FontFamily; set => obj.FontFamily = value; }
            [Category("4 文本框")] public double 字号pt { get => obj.FontSizePt; set => obj.FontSizePt = value; }
            [Category("4 文本框")] public bool 粗体 { get => obj.Bold; set => obj.Bold = value; }
            [Category("4 文本框")] public bool 自动缩小字号 { get => obj.AutoShrinkText; set => obj.AutoShrinkText = value; }
            [Category("4 文本框")] public double 最小字号pt { get => obj.MinFontSizePt; set => obj.MinFontSizePt = value; }
            [Category("4 文本框")] public GenericTextAlign 对齐 { get => obj.TextAlign; set => obj.TextAlign = value; }
            [Category("4 文本框")] public GenericTextVerticalAlign 纵向对齐 { get => obj.TextVerticalAlign; set => obj.TextVerticalAlign = value; }
        }
    }
}
