using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;

namespace bearlp
{
    public sealed class BatchField
    {
        public string Key { get; private set; }
        public string DisplayName { get; private set; }
        public bool Required { get; private set; }
        internal BatchField(string key, string name, bool required) { Key = key; DisplayName = name; Required = required; }
    }

    public sealed class BatchPlanError
    {
        public int SourceRow { get; private set; }
        public string FieldKey { get; private set; }
        public string Message { get; private set; }
        internal BatchPlanError(int row, string field, string message) { SourceRow = row; FieldKey = field ?? ""; Message = message; }
        public override string ToString() { return (SourceRow > 0 ? "第 " + SourceRow + " 行" : "批次") +
            (string.IsNullOrEmpty(FieldKey) ? "" : " · " + FieldKey) + "：" + Message; }
    }

    public sealed class BatchPlanResult
    {
        public List<BatchPlanError> Errors { get; private set; } = new List<BatchPlanError>();
        public BatchPrintPlan Plan { get; internal set; }
        public bool Success { get { return Plan != null && Errors.Count == 0; } }
        internal void Error(int row, string field, string message) { Errors.Add(new BatchPlanError(row, field, message)); }
    }

    /// <summary>A validated, fully rendered batch. Mutable editor/import DTOs never escape into this snapshot.</summary>
    public sealed class BatchPrintPlan
    {
        public const int MaximumLabels = 5000;
        public const int MaximumCopiesPerRecord = 1000;
        private readonly LabelSpec template;
        private readonly List<LabelData> labels;
        private readonly List<List<LabelData>> pages;
        public int SelectedRecordCount { get; private set; }
        public int RequestedLabels { get { return labels.Count; } }
        public int PhysicalLabels { get; private set; }
        public int PageCount { get { return pages.Count; } }
        public int FilledCells { get; private set; }

        private BatchPrintPlan(LabelSpec spec, List<LabelData> data, int records)
        {
            template = spec; labels = data; SelectedRecordCount = records;
            pages = PrintService.BuildPages(template, labels);
            FilledCells = PrintService.FilledCells(template, labels);
            PhysicalLabels = template.RepeatAcross ? checked(labels.Count * template.LabelsAcross) : labels.Count + FilledCells;
        }

        public LabelSpec CloneSpec() { return template.Clone(); }
        public List<LabelData> CloneLabels() { return labels.Select(d => d.Clone()).ToList(); }
        public Bitmap RenderPage(int zeroBasedPage, int dpi, out LabelRenderer.PageInfo info)
        {
            if (zeroBasedPage < 0 || zeroBasedPage >= pages.Count) throw new ArgumentOutOfRangeException(nameof(zeroBasedPage));
            CheckRenderSize(template, dpi);
            return LabelRenderer.RenderPageBitmap(template, pages[zeroBasedPage], dpi, out info);
        }

        public static List<BatchField> GetFields(LabelSpec spec)
        {
            if (spec?.GenericLayout == null) throw new ArgumentException("请先选择通用模板。", nameof(spec));
            return spec.GenericLayout.FieldNames().Select(key => {
                var definition = (spec.GenericLayout.Fields ?? new TemplateFieldDefinition[0]).FirstOrDefault(f => f.Key == key);
                return new BatchField(key, string.IsNullOrWhiteSpace(definition?.DisplayName) ? key : definition.DisplayName,
                    TemplateBusinessRules.HasRules(spec.GenericLayout) ? TemplateBusinessRules.RequiredForInput(spec.GenericLayout, key) :
                    definition == null || definition.Required || spec.GenericLayout.Objects.Any(o => o.Printable && o.Field == key && o.Type != GenericObjectType.Text));
            }).ToList();
        }

        /// <summary>Ambiguous headers stay unmapped; column indices, never titles, identify an imported column.</summary>
        public static Dictionary<string, int> AutoMap(LabelSpec spec, BatchRow header)
        {
            var result = new Dictionary<string, int>(StringComparer.Ordinal);
            var values = header?.Values ?? new string[0];
            foreach (var field in GetFields(spec))
            {
                var exact = Enumerable.Range(0, values.Length).Where(i => string.Equals((values[i] ?? "").Trim(), field.Key, StringComparison.OrdinalIgnoreCase)).ToList();
                var named = Enumerable.Range(0, values.Length).Where(i => string.Equals((values[i] ?? "").Trim(), field.DisplayName, StringComparison.OrdinalIgnoreCase)).ToList();
                if (exact.Count == 1) result[field.Key] = exact[0];
                else if (exact.Count == 0 && named.Count == 1) result[field.Key] = named[0];
            }
            return result;
        }

        public static BatchPlanResult Build(LabelSpec template, BatchSheet sheet, int headerSourceRow,
            IDictionary<string, int> mapping, IEnumerable<int> selectedSourceRows, int commonCopies, int? copiesColumn)
        {
            var result = new BatchPlanResult();
            if (template?.GenericLayout == null) { result.Error(0, "", "请先选择通用模板。"); return result; }
            LabelSpec spec = template.Clone();
            string invalid = spec.Validate();
            if (invalid != null) { result.Error(0, "", invalid); return result; }
            string pending = spec.GenericLayout.PendingCaptions();
            if (!string.IsNullOrEmpty(pending)) { result.Error(0, "", "请先核对模板码下文字参与打印状态：" + pending); return result; }
            if (sheet?.Rows == null || mapping == null || selectedSourceRows == null) { result.Error(0, "", "请选择数据表、字段映射及记录。"); return result; }
            if (sheet.Rows.Any(r => r == null || r.SourceRow <= 0) || sheet.Rows.GroupBy(r => r.SourceRow).Any(g => g.Count() > 1))
            { result.Error(0, "", "数据表源行号为空、重复或无效，请重新导入。"); return result; }
            var header = sheet.Rows.FirstOrDefault(r => r.SourceRow == headerSourceRow);
            if (header == null) { result.Error(0, "", "所选表头行不存在。"); return result; }
            int columns = Math.Max(sheet.ColumnCount, sheet.Rows.Max(r => r.Values?.Length ?? 0));
            if (columns < 0 || columns > 256) { result.Error(0, "", "数据列数超过 256 列。"); return result; }
            if (copiesColumn.HasValue && (copiesColumn.Value < 0 || copiesColumn.Value >= columns))
                result.Error(0, "份数", "所选份数列不存在。");
            if (!copiesColumn.HasValue && (commonCopies < 1 || commonCopies > MaximumCopiesPerRecord))
                result.Error(0, "份数", "每行份数须为 1～" + MaximumCopiesPerRecord + " 的整数。");
            var fields = GetFields(spec);
            foreach (var field in fields)
            {
                int column;
                if (!mapping.TryGetValue(field.Key, out column) || column == -1)
                { if (field.Required) result.Error(0, field.Key, "请映射必填字段列。"); }
                else if (column < 0 || column >= columns) result.Error(0, field.Key, "映射列不存在。");
            }
            foreach (string key in mapping.Keys)
                if (!fields.Any(f => string.Equals(f.Key, key, StringComparison.Ordinal))) result.Error(0, key, "字段不属于当前模板，请重新映射。");
            var selected = selectedSourceRows.ToList();
            if (selected.Count == 0) result.Error(0, "", "请至少勾选一条记录。");
            if (selected.Count > MaximumLabels) result.Error(0, "", "单批最多选择 " + MaximumLabels + " 条记录。");
            if (selected.Distinct().Count() != selected.Count) result.Error(0, "", "选中记录含重复源行号。");
            var rowsByNumber = sheet.Rows.ToDictionary(r => r.SourceRow);
            foreach (int row in selected)
                if (row <= headerSourceRow || !rowsByNumber.ContainsKey(row)) result.Error(row, "", "选中行须为表头后的现有数据记录。");
            if (result.Errors.Count > 0) return result;

            // Preserve worksheet order, regardless of selection/enumeration order supplied by the UI.
            var selectedSet = new HashSet<int>(selected);
            var rows = sheet.Rows.Where(r => selectedSet.Contains(r.SourceRow)).OrderBy(r => r.SourceRow).ToList();
            var labels = new List<LabelData>();
            DateTime jobDate = DateTime.Today;
            var expandedSources = new List<int>();
            foreach (var row in rows)
            {
                int before = result.Errors.Count;
                var data = new LabelData { Code = "", PartNo = "", MoNo = "", ProductionDate = "", QrContent = "", CustomerCode = "", CustomerSku = "" };
                data.JobDate = jobDate;
                foreach (var field in fields)
                {
                    int column;
                    string value = mapping.TryGetValue(field.Key, out column) && column >= 0 ? Cell(row, column) : "";
                    var definition = (spec.GenericLayout.Fields ?? new TemplateFieldDefinition[0]).FirstOrDefault(f => f.Key == field.Key);
                    bool mapped = mapping.TryGetValue(field.Key, out column) && column >= 0;
                    if (mapped || definition == null || definition.DefaultSource == FieldDefaultSource.None) data.Fields[field.Key] = value;
                    if (field.Required && string.IsNullOrWhiteSpace(value)) result.Error(row.SourceRow, field.Key, "必填字段为空。");
                    else if (definition != null && !TemplateBusinessRules.HasRules(spec.GenericLayout))
                    {
                        try { definition.ValidateValue(data); }
                        catch (Exception ex) { result.Error(row.SourceRow, field.Key, ex.Message); }
                    }
                }
                int copies = commonCopies;
                if (copiesColumn.HasValue && (!int.TryParse(Cell(row, copiesColumn.Value).Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out copies) || copies < 1 || copies > MaximumCopiesPerRecord))
                    result.Error(row.SourceRow, "份数", "份数列须为 1～" + MaximumCopiesPerRecord + " 的整数。");
                if (before == result.Errors.Count)
                {
                    try { spec.GenericLayout.ValidateData(data); }
                    catch (Exception ex) { result.Error(row.SourceRow, "", ex.Message); }
                }
                if (before != result.Errors.Count) continue;
                if (TemplateBusinessRules.HasRules(spec.GenericLayout)) data = TemplateBusinessRules.ResolveData(spec.GenericLayout, data);
                if (labels.Count + copies > MaximumLabels)
                { result.Error(row.SourceRow, "份数", "展开后超过单批 " + MaximumLabels + " 份上限，请减少记录或份数。"); break; }
                for (int i = 0; i < copies; i++) { labels.Add(data.Clone()); expandedSources.Add(row.SourceRow); }
            }
            if (result.Errors.Count > 0) return result;
            var plan = new BatchPrintPlan(spec, labels, rows.Count);
            try { CheckRenderSize(spec, spec.PreviewDpi); }
            catch (Exception ex) { result.Error(0, "", ex.Message); return result; }
            for (int p = 0; p < plan.PageCount; p++)
            {
                try { using (plan.RenderPage(p, spec.PreviewDpi, out _)) { } }
                catch (Exception ex)
                {
                    int stride = spec.RepeatAcross ? 1 : spec.LabelsAcross;
                    var sourceNumbers = expandedSources.Skip(p * stride).Take(stride).Distinct().ToArray();
                    foreach (int row in sourceNumbers) result.Error(row, "", "第 " + (p + 1) + " 页渲染失败：" + ex.Message);
                }
            }
            if (result.Errors.Count == 0) result.Plan = plan;
            return result;
        }

        private static string Cell(BatchRow row, int index) { return row.Values != null && index < row.Values.Length ? row.Values[index] ?? "" : ""; }
        private static void CheckRenderSize(LabelSpec spec, int dpi)
        {
            double pixels = Math.Ceiling(spec.PageWidthMm / 25.4 * dpi) * Math.Ceiling(spec.LabelHeightMm / 25.4 * dpi);
            if (dpi < 36 || dpi > 1200 || double.IsNaN(pixels) || double.IsInfinity(pixels) || pixels > 32000000)
                throw new InvalidOperationException("批次预览尺寸或分辨率过大，请将单页控制在 3200 万像素内（36～1200 DPI）。");
        }
    }
}
