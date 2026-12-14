using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Linq;

namespace bearlp
{
    internal sealed class SmartLayoutResult
    {
        internal LabelSpec Template;
        internal bool Changed;
        internal string Message;
        internal string LayoutName;
    }

    /// <summary>
    /// Local, content-aware label layout. Candidates are built on private snapshots; a layout is
    /// returned only after the existing renderer has verified its actual ink and barcode clear areas.
    /// No template names, business field names, filesystem or online model are involved.
    /// </summary>
    internal static class SmartLayoutEngine
    {
        private const int MaxObjects = 200;
        private const long MaxPixels = 8000000;
        private const double Epsilon = .12;

        private sealed class Block
        {
            internal int[] Members;
            internal RectangleF Bounds;
            internal bool Fixed, Flexible, Title, Matrix, Explicit;
            internal int Label = -1, Value = -1;
            internal double Font;
        }

        private sealed class Placement
        {
            internal Block Block;
            internal RectangleF Box;
        }

        private sealed class Candidate
        {
            internal LabelSpec Spec;
            internal List<Placement> Placements = new List<Placement>();
            internal double Score;
            internal string Name;
        }

        private sealed class Union
        {
            private readonly int[] roots;
            internal Union(int n) { roots = Enumerable.Range(0, n).ToArray(); }
            internal int Find(int i) { while (roots[i] != i) { roots[i] = roots[roots[i]]; i = roots[i]; } return i; }
            internal void Join(int a, int b) { roots[Find(b)] = Find(a); }
        }

        internal static SmartLayoutResult Create(LabelSpec source, LabelData data)
        {
            if (source?.GenericLayout?.Objects == null || data == null)
                return Unchanged("请先打开有内容的模板。", source);
            var objects = source.GenericLayout.Objects;
            if (objects.Length == 0 || !objects.Any(o => o != null && o.Printable))
                return Unchanged("当前模板没有参与打印的对象。", source);
            if (objects.Length > MaxObjects)
                return Unchanged("当前模板对象较多，请分组整理后再试智能排版。", source);
            if (!Finite(source.LabelWidthMm) || !Finite(source.LabelHeightMm) ||
                source.LabelWidthMm <= 0 || source.LabelHeightMm <= 0 || objects.Any(o => o == null))
                return Unchanged("请先修正纸张尺寸或无效对象。", source);

            int dpi = Math.Max(72, Math.Min(1200, source.PreviewDpi));
            int budgetDpi = Math.Max(300, dpi);
            double widthPx = source.PageWidthMm * budgetDpi / 25.4;
            double heightPx = source.LabelHeightMm * budgetDpi / 25.4;
            if (!Finite(widthPx * heightPx) || widthPx * heightPx > MaxPixels || widthPx > 16000 || heightPx > 16000)
                return Unchanged("当前预览画面较大，请降低预览 DPI 后再试智能排版。", source);

            var clock = Stopwatch.StartNew();
            var snapshot = source.Clone();
            var input = data.Clone();
            try
            {
                // Resolve and validate once before inference. Hidden conditional content is retained
                // as a fixed obstacle rather than made visible with fabricated business values.
                snapshot.GenericLayout.ValidateData(input);
                var visible = snapshot.GenericLayout.Objects.Select(o => o.Printable &&
                    TemplateBusinessRules.IsVisible(o, snapshot.GenericLayout, input)).ToArray();
                RectangleF[] ink, quiet;
                MeasureSource(snapshot, input, dpi, out ink, out quiet);
                var blocks = BuildBlocks(snapshot, input, visible, ink, quiet);
                if (blocks.All(b => b.Fixed))
                    return Unchanged("对象已锁定或受组合、条件及专用布局约束，保留当前排版。", source);

                double preferredMargin = Math.Max(.6, Math.Min(2, Math.Min(source.LabelWidthMm, source.LabelHeightMm) * .035));
                double shift = (Math.Max(1, source.LabelsAcross) - 1) * source.ColumnContentOffsetMm;
                var area = RectangleF.Empty;
                Candidate best = null;
                // Comfortable outer whitespace is a preference, not a physical requirement.
                // Small labels can use the full stock when their real barcode clear area needs it.
                // Search tighter margins only if every preferred-margin candidate was rejected.
                foreach (double margin in new[] { preferredMargin, .1, 0d })
                {
                    area = RectangleF.FromLTRB(
                        (float)Math.Max(margin, margin - source.OffsetXMm - Math.Min(0, shift)),
                        (float)Math.Max(margin, margin - source.OffsetYMm),
                        (float)Math.Min(source.LabelWidthMm - margin, source.LabelWidthMm - margin - source.OffsetXMm - Math.Max(0, shift)),
                        (float)Math.Min(source.LabelHeightMm - margin, source.LabelHeightMm - margin - source.OffsetYMm));
                    if (area.Width < 1 || area.Height < 1) continue;
                    var candidates = new List<Candidate>();
                    // A small, bounded search over composition and typographic density. The paper's
                    // proportions and the measured content determine which branches are feasible.
                    foreach (double fontFactor in new[] { 1d, .9, .8 })
                    {
                        foreach (int columns in new[] { 1, 2, 3 })
                        {
                            if (columns == 3 && (area.Width < 55 || blocks.Count < 5)) continue;
                            if (columns == 2 && blocks.Count < 2) continue;
                            var candidate = Arrange(snapshot, input, blocks, area, columns, 0, fontFactor, clock);
                            if (candidate != null) candidates.Add(candidate);
                        }
                        if (blocks.Any(b => b.Matrix && !b.Fixed))
                            foreach (int side in new[] { 1, -1 })
                            {
                                var candidate = Arrange(snapshot, input, blocks, area, 1, side, fontFactor, clock);
                                if (candidate != null) candidates.Add(candidate);
                            }
                        if (clock.ElapsedMilliseconds > 2500) break;
                    }
                    foreach (var candidate in candidates.OrderBy(c => c.Score).Take(10))
                    {
                        if (clock.ElapsedMilliseconds > 6500) break;
                        if (!Verify(candidate.Spec, input, blocks, dpi)) continue;
                        best = candidate;
                        break;
                    }
                    if (best != null || clock.ElapsedMilliseconds > 3500) break;
                }
                if (best == null)
                {
                    var tooLarge = blocks.FirstOrDefault(b => !b.Fixed && !b.Flexible && (b.Bounds.Width > area.Width || b.Bounds.Height > area.Height));
                    string detail = tooLarge == null ? "" : string.Format(System.Globalization.CultureInfo.InvariantCulture,
                        " 内容组至少需要 {0:0.#}×{1:0.#}mm（含保护留白），当前可用 {2:0.#}×{3:0.#}mm。",
                        tooLarge.Bounds.Width, tooLarge.Bounds.Height, area.Width, area.Height);
                    return Unchanged("保留原模板：在不缩小条码、不移动锁定对象的条件下，暂时没有可安全放下全部内容的布局。" + detail, source);
                }
                bool changed = Changed(source, best.Spec);
                return new SmartLayoutResult { Template = changed ? best.Spec : source.Clone(), Changed = changed,
                    LayoutName = best.Name,
                    Message = changed ? "智能排版完成 · " + best.Name + "；可撤销恢复，保存后生效。" : "当前模板已经采用合适的布局，无需调整。" };
            }
            catch (Exception ex) when (ex is ArgumentException || ex is InvalidOperationException || ex is System.Runtime.InteropServices.ExternalException || ex is OverflowException)
            {
                return Unchanged("当前内容暂时无法完成安全排版，请检查字段、尺寸或文字框；原模板已保留。", source);
            }
        }

        private static SmartLayoutResult Unchanged(string message, LabelSpec source)
        {
            return new SmartLayoutResult { Template = source?.Clone(), Message = message, LayoutName = "保留原布局" };
        }

        private static bool Finite(double value) { return !double.IsNaN(value) && !double.IsInfinity(value); }

        private static void MeasureSource(LabelSpec spec, LabelData data, int dpi, out RectangleF[] ink, out RectangleF[] quiet)
        {
            ink = new RectangleF[spec.GenericLayout.Objects.Length];
            quiet = new RectangleF[ink.Length];
            try
            {
                LabelRenderer.PageInfo page;
                using (LabelRenderer.RenderPageBitmap(spec, new[] { data }, dpi, out page, true)) { }
                var cell = page.Cells[0];
                for (int i = 0; i < ink.Length; i++)
                {
                    ink[i] = ToLocal(cell.ObjectBounds[i], spec, dpi);
                    quiet[i] = ToLocal(cell.ObjectQuietBounds[i], spec, dpi);
                }
            }
            catch (Exception ex) when (ex is ArgumentException || ex is InvalidOperationException)
            {
                // Existing text may already overflow its design box. Estimate its natural extent
                // so the optimizer can repair it; only the final real render can authorize a result.
            }
            using (var bitmap = new Bitmap(1, 1))
            {
                bitmap.SetResolution(300, 300);
                using (var g = Graphics.FromImage(bitmap))
                {
                    for (int i = 0; i < ink.Length; i++)
                    {
                        var o = spec.GenericLayout.Objects[i];
                        if (!ink[i].IsEmpty) continue;
                        double w = o.WidthMm, h = o.HeightMm;
                        if (o.Type == GenericObjectType.Text)
                        {
                            string text;
                            try { text = o.Resolve(data, spec.GenericLayout); }
                            catch (InvalidOperationException) { text = o.Sample ?? o.Text ?? ""; }
                            var size = TextSize(g, spec, o, text, o.FontSizePt, 0, false);
                            w = Math.Max(w, size.Width); h = Math.Max(h, size.Height);
                        }
                        var r = new RectangleF((float)o.LeftMm, (float)o.TopMm, (float)Math.Max(.1, w), (float)Math.Max(.1, h));
                        if (o.RotationDegrees == 90 || o.RotationDegrees == 270)
                            r = new RectangleF(r.X + r.Width / 2 - r.Height / 2, r.Y + r.Height / 2 - r.Width / 2, r.Height, r.Width);
                        ink[i] = r;
                        if (o.IsLinearBarcode)
                        {
                            double extra = o.WidthMm * .12;
                            quiet[i] = RectangleF.FromLTRB((float)(r.Left - extra), r.Top, (float)(r.Right + extra), r.Bottom);
                        }
                        else if (o.IsMatrixBarcode && o.QrMode != GenericQrMode.OuterBox)
                        {
                            quiet[i] = r; quiet[i].Inflate(r.Width * .19f, r.Height * .19f);
                        }
                    }
                }
            }
        }

        private static RectangleF ToLocal(RectangleF r, LabelSpec spec, int dpi)
        {
            if (r.IsEmpty) return r;
            float mm = 25.4f / dpi;
            return new RectangleF(r.Left * mm - (float)spec.OffsetXMm, r.Top * mm - (float)spec.OffsetYMm, r.Width * mm, r.Height * mm);
        }

        private static List<Block> BuildBlocks(LabelSpec spec, LabelData data, bool[] visible, RectangleF[] ink, RectangleF[] quiet)
        {
            var objects = spec.GenericLayout.Objects;
            var union = new Union(objects.Length);
            var explicitMember = new bool[objects.Length];
            var ids = new Dictionary<string, int>(StringComparer.Ordinal);
            for (int i = 0; i < objects.Length; i++) if (!string.IsNullOrEmpty(objects[i].Id)) ids[objects[i].Id] = i;
            foreach (var group in Enumerable.Range(0, objects.Length).Where(i => !string.IsNullOrEmpty(objects[i].GroupId)).GroupBy(i => objects[i].GroupId))
                foreach (int i in group) { union.Join(group.First(), i); explicitMember[i] = true; }
            for (int i = 0; i < objects.Length; i++)
            {
                foreach (string link in new[] { objects[i].BarcodeCaptionFor, objects[i].FitTo, objects[i].FactoryAnchorId })
                    if (!string.IsNullOrEmpty(link) && ids.TryGetValue(link, out int parent))
                    {
                        union.Join(i, parent); explicitMember[i] = explicitMember[parent] = true;
                    }
            }

            // A small frame with text fully inside it is a content container (for example a
            // certificate panel), not an empty hole into which unrelated fields may be packed.
            // Infer the smallest enclosing frame first. Explicit user groups retain precedence;
            // page-wide borders remain scaffolding rather than merging the entire document.
            foreach (int frame in Enumerable.Range(0, objects.Length).Where(i => objects[i].Printable &&
                objects[i].Type == GenericObjectType.Rectangle && objects[i].RotationDegrees == 0 &&
                !explicitMember[i] && objects[i].WidthMm * objects[i].HeightMm < spec.LabelWidthMm * spec.LabelHeightMm * .5)
                .OrderBy(i => objects[i].WidthMm * objects[i].HeightMm))
            {
                var container = new RectangleF((float)objects[frame].LeftMm, (float)objects[frame].TopMm,
                    (float)objects[frame].WidthMm, (float)objects[frame].HeightMm);
                var contents = Enumerable.Range(0, objects.Length).Where(i => i != frame && objects[i].Printable &&
                    objects[i].Type == GenericObjectType.Text && !explicitMember[i] && !ink[i].IsEmpty &&
                    container.Contains(ink[i])).ToArray();
                if (contents.Length == 0) continue;
                foreach (int i in contents) { union.Join(frame, i); explicitMember[i] = true; }
                explicitMember[frame] = true;
            }

            // A standalone text with the identical field/content immediately below a code is a
            // human-readable companion. A distant repetition of the same field is not a caption.
            for (int i = 0; i < objects.Length; i++)
            {
                var o = objects[i];
                if (!o.Printable || o.Type != GenericObjectType.Text || explicitMember[i]) continue;
                var candidates = Enumerable.Range(0, objects.Length).Where(j => objects[j].Printable &&
                    (objects[j].IsLinearBarcode || objects[j].IsMatrixBarcode) && !explicitMember[j] &&
                    objects[j].Field == o.Field && (objects[j].Text ?? "") == (o.Text ?? "") &&
                    (!string.IsNullOrEmpty(o.Field) || !string.IsNullOrEmpty(o.Text)) &&
                    ink[i].Top >= ink[j].Bottom - .5 && ink[i].Top - ink[j].Bottom <= Math.Max(2, ink[i].Height) &&
                    Math.Abs(CenterX(ink[i]) - CenterX(ink[j])) < Math.Max(ink[j].Width / 2, 3)).ToArray();
                if (candidates.Length == 1) union.Join(i, candidates[0]);
            }

            // Recognize ordinary label/value rows by geometry and binding roles, never by keys.
            // Ambiguous labels stay independent. Explicit user groups always take precedence.
            for (int i = 0; i < objects.Length; i++)
            {
                var label = objects[i];
                if (!SimpleText(label) || !visible[i] || explicitMember[i] || union.Find(i) != i || !string.IsNullOrEmpty(label.Field) ||
                    string.IsNullOrWhiteSpace(label.Text) || label.Text.Length > 18) continue;
                var matches = Enumerable.Range(0, objects.Length).Where(j => j != i && visible[j] && !explicitMember[j] &&
                    union.Find(j) == j && SimpleText(objects[j]) && !string.IsNullOrEmpty(objects[j].Field) &&
                    Math.Abs(CenterY(ink[j]) - CenterY(ink[i])) < Math.Max(ink[i].Height, ink[j].Height) * .6 &&
                    ink[j].Left >= ink[i].Right - .3 && ink[j].Left - ink[i].Right <= Math.Max(3, ink[i].Height * 1.5)).ToArray();
                if (matches.Length == 1) union.Join(i, matches[0]);
            }

            double median = objects.Where(o => o.Printable && o.Type == GenericObjectType.Text).Select(o => o.FontSizePt).DefaultIfEmpty(8).OrderBy(n => n).ElementAt(Math.Max(0, objects.Count(o => o.Printable && o.Type == GenericObjectType.Text) - 1) / 2);
            var result = new List<Block>();
            foreach (var group in Enumerable.Range(0, objects.Length).GroupBy(union.Find))
            {
                var members = group.ToArray();
                if (!members.Any(i => objects[i].Printable)) continue;
                var block = new Block { Members = members, Explicit = members.Any(i => explicitMember[i]) };
                block.Fixed = members.Any(i => objects[i].Locked || !visible[i] || objects[i].FactoryRole != GenericFactoryRole.None ||
                    (objects[i].Type == GenericObjectType.Text && objects[i].WrapText && objects[i].WidthMm > 0 &&
                    objects[i].WidthMm < objects[i].FontSizePt * 25.4 / 72 * 3 && objects[i].HeightMm > objects[i].WidthMm * 2)) ||
                    members.All(i => objects[i].IsShape);
                block.Flexible = !block.Explicit && members.All(i => SimpleText(objects[i])) && members.Length <= 2;
                if (members.Length == 2 && block.Flexible)
                {
                    var labels = members.Where(i => string.IsNullOrEmpty(objects[i].Field)).ToArray();
                    var values = members.Where(i => !string.IsNullOrEmpty(objects[i].Field)).ToArray();
                    if (labels.Length == 1 && values.Length == 1) { block.Label = labels[0]; block.Value = values[0]; }
                    else block.Flexible = false;
                }
                block.Matrix = members.Any(i => objects[i].IsMatrixBarcode);
                block.Font = members.Where(i => objects[i].Type == GenericObjectType.Text).Select(i => objects[i].FontSizePt).DefaultIfEmpty(0).Max();
                block.Title = block.Flexible && members.Length == 1 && block.Font >= 10 && block.Font >= median * 1.2;
                var extent = RectangleF.Empty;
                foreach (int i in members)
                {
                    var o = objects[i];
                    var r = ink[i];
                    if (!quiet[i].IsEmpty) r = Combine(r, quiet[i]);
                    if (o.Type == GenericObjectType.Ean13)
                    {
                        // EAN's fixed module geometry is position-independent. Raster-derived
                        // quiet bounds can cross a half-mm rounding threshold after moving and
                        // otherwise make a second click nudge the entire code again.
                        const double rasterAllowance = 25.4 / 203 * 2;
                        r = RectangleF.FromLTRB((float)(o.LeftMm - o.WidthMm * 11 / 95 - rasterAllowance),
                            (float)(o.TopMm - rasterAllowance),
                            (float)(o.LeftMm + o.WidthMm + o.WidthMm * 7 / 95 + rasterAllowance),
                            (float)(o.TopMm + o.HeightMm + rasterAllowance));
                        double cx = o.LeftMm + o.WidthMm / 2, cy = o.TopMm + o.HeightMm / 2;
                        if (o.RotationDegrees == 90)
                            r = new RectangleF((float)(cx + cy - r.Bottom), (float)(cy - cx + r.Left), r.Height, r.Width);
                        else if (o.RotationDegrees == 180)
                            r = new RectangleF((float)(2 * cx - r.Right), (float)(2 * cy - r.Bottom), r.Width, r.Height);
                        else if (o.RotationDegrees == 270)
                            r = new RectangleF((float)(cx - cy + r.Top), (float)(cy + cx - r.Right), r.Height, r.Width);
                    }
                    if (!block.Flexible)
                        r = Combine(r, new RectangleF((float)o.LeftMm, (float)o.TopMm, (float)o.WidthMm, (float)o.HeightMm));
                    extent = Combine(extent, r);
                }
                if (!block.Flexible && !block.Fixed)
                {
                    // Pixel rounding depends on the object's current position. A conservative
                    // half-millimetre envelope anchored to its design origin makes subsequent
                    // invocations stable while still reserving all measured quiet-zone pixels.
                    double originX = members.Min(i => objects[i].LeftMm);
                    double originY = members.Min(i => objects[i].TopMm);
                    extent = RectangleF.FromLTRB(
                        (float)(originX - Math.Ceiling((originX - extent.Left + .15) * 2) / 2),
                        (float)(originY - Math.Ceiling((originY - extent.Top + .15) * 2) / 2),
                        (float)(originX + Math.Ceiling((extent.Right - originX + .15) * 2) / 2),
                        (float)(originY + Math.Ceiling((extent.Bottom - originY + .15) * 2) / 2));
                }
                block.Bounds = extent;
                result.Add(block);
            }
            // Object order is a stable document tie-breaker. Re-sorting already moved blocks by
            // their new positions would make repeated clicks continually choose a new reading order.
            return result.OrderBy(b => b.Members.Min()).ToList();
        }

        private static bool SimpleText(GenericLabelObject o)
        {
            return o.Type == GenericObjectType.Text && o.FactoryRole == GenericFactoryRole.None &&
                o.RotationDegrees == 0 && !o.Baseline && string.IsNullOrEmpty(o.FitTo) && string.IsNullOrEmpty(o.BarcodeCaptionFor);
        }

        private static Candidate Arrange(LabelSpec source, LabelData data, List<Block> blocks, RectangleF area, int columns, int side, double fontFactor, Stopwatch clock)
        {
            var result = new Candidate { Spec = source.Clone(), Name = side == 0 ? (columns == 1 ? "纵向内容流" : columns + "栏内容布局") : side > 0 ? "右侧码区布局" : "左侧码区布局" };
            var free = new List<RectangleF> { area };
            float gap = (float)Math.Max(.65, Math.Min(1.8, Math.Min(area.Width, area.Height) * .035));
            foreach (var block in blocks.Where(b => b.Fixed))
            {
                if (clock.ElapsedMilliseconds > 3500) return null;
                result.Placements.Add(new Placement { Block = block, Box = block.Bounds });
                foreach (var obstacle in Obstacles(block, source)) CutFree(free, Inflate(obstacle, gap / 2));
            }
            var remaining = blocks.Where(b => !b.Fixed).ToList();
            var titles = remaining.Where(b => b.Title).OrderByDescending(b => b.Font).ToArray();
            using (var bitmap = new Bitmap(1, 1))
            {
                bitmap.SetResolution(300, 300);
                using (var g = Graphics.FromImage(bitmap))
                {
                    float titleWidth = area.Width;
                    if (side != 0)
                    {
                        var panel = remaining.Where(b => b.Matrix).OrderByDescending(b => b.Bounds.Width * b.Bounds.Height).FirstOrDefault();
                        if (panel == null || panel.Bounds.Width >= area.Width * .7) return null;
                        if (!Place(result, free, panel, panel.Bounds.Width, gap, fontFactor, data, g, side > 0, clock, out var panelPlaced)) return null;
                        remaining.Remove(panel);
                        titleWidth = area.Width - panelPlaced.Width - gap;
                    }
                    foreach (var title in titles)
                    {
                        if (!Place(result, free, title, titleWidth, gap, fontFactor, data, g, false, clock, out var placed)) return null;
                        remaining.Remove(title);
                    }
                    float targetWidth = side == 0 ? (area.Width - gap * (columns - 1)) / columns : area.Width;
                    foreach (var block in remaining)
                        if (!Place(result, free, block, targetWidth, gap, fontFactor, data, g, false, clock, out var placed)) return null;
                }
            }

            // Center the finished composition as a whole when there are no fixed anchors. Semantic
            // groups retain their local coordinates, and barcode dimensions stay exactly unchanged.
            if (!blocks.Any(b => b.Fixed) && result.Placements.Count > 0)
            {
                var used = result.Placements.Select(p => p.Box).Aggregate(Combine);
                double dx = area.Left + (area.Width - used.Width) / 2 - used.Left;
                double dy = area.Top + (area.Height - used.Height) / 2 - used.Top;
                foreach (var p in result.Placements)
                {
                    Shift(result.Spec, p.Block, dx, dy);
                    p.Box = new RectangleF((float)(p.Box.X + dx), (float)(p.Box.Y + dy), p.Box.Width, p.Box.Height);
                }
            }
            result.Score = Score(result, source, area, fontFactor, columns, side);
            return result;
        }

        private static bool Place(Candidate candidate, List<RectangleF> free, Block block, float targetWidth,
            float gap, double fontFactor, LabelData data, Graphics g, bool right, Stopwatch clock, out RectangleF placed)
        {
            placed = RectangleF.Empty;
            LabelSpec best = null;
            RectangleF bestBox = RectangleF.Empty;
            double bestCost = double.MaxValue;
            foreach (var rect in free.Take(96))
            {
                if (clock.ElapsedMilliseconds > 3500) return false;
                float width = block.Flexible ? Math.Min(targetWidth, rect.Width) : block.Bounds.Width;
                if (width < .5 || width > rect.Width + .02) continue;
                var trial = candidate.Spec.Clone();
                SizeF size;
                if (!FitBlock(trial, block, data, g, width, rect.Height, fontFactor, out size)) continue;
                if (size.Width > rect.Width + .02 || size.Height > rect.Height + .02) continue;
                float x = right ? rect.Right - size.Width : rect.Left;
                float y = rect.Top;
                double cost = y * 10000 + (right ? -x : x) * 10 + (rect.Width - size.Width) * .01;
                if (cost >= bestCost) continue;
                bestCost = cost; best = trial; bestBox = new RectangleF(x, y, size.Width, size.Height);
            }
            if (best == null) return false;
            candidate.Spec = best;
            if (block.Flexible)
            {
                var all = candidate.Spec.GenericLayout.Objects;
                double minX = block.Members.Min(i => all[i].LeftMm), minY = block.Members.Min(i => all[i].TopMm);
                Shift(candidate.Spec, block, bestBox.X - minX, bestBox.Y - minY);
            }
            else Shift(candidate.Spec, block, bestBox.X - block.Bounds.X, bestBox.Y - block.Bounds.Y);
            placed = bestBox;
            candidate.Placements.Add(new Placement { Block = block, Box = bestBox });
            CutFree(free, RectangleF.FromLTRB(bestBox.Left, bestBox.Top, bestBox.Right + gap, bestBox.Bottom + gap));
            return true;
        }

        private static bool FitBlock(LabelSpec spec, Block block, LabelData data, Graphics g, float width, float maxHeight, double factor, out SizeF size)
        {
            size = block.Bounds.Size;
            if (!block.Flexible) return size.Width <= width + .02 && size.Height <= maxHeight + .02;
            var objects = spec.GenericLayout.Objects;
            if (block.Members.Length == 1)
            {
                var o = objects[block.Members[0]];
                if (!FitText(g, spec, o, o.Resolve(data, spec.GenericLayout), width, maxHeight, factor, out var h)) return false;
                o.LeftMm = 0; o.TopMm = 0;
                size = new SizeF(width, h); return true;
            }
            var label = objects[block.Label]; var value = objects[block.Value];
            string labelText = label.Resolve(data, spec.GenericLayout), valueText = value.Resolve(data, spec.GenericLayout);
            double labelFont = FontSize(label, factor);
            float labelWidth = TextSize(g, spec, label, labelText, labelFont, 0, false).Width + .35f;
            float internalGap = .8f;
            // Prefer a readable label/value row; on narrow stock stack the label above its value.
            bool row = labelWidth < width * .5;
            float valueWidth = row ? width - labelWidth - internalGap : width;
            if (valueWidth < 1) return false;
            if (!FitText(g, spec, label, labelText, row ? labelWidth : width, maxHeight, factor, out var labelH)) return false;
            if (!FitText(g, spec, value, valueText, valueWidth, row ? maxHeight : maxHeight - labelH - .5f, factor, out var valueH)) return false;
            label.LeftMm = 0; label.TopMm = 0;
            value.LeftMm = row ? labelWidth + internalGap : 0; value.TopMm = row ? 0 : labelH + .5;
            size = new SizeF(width, row ? Math.Max(labelH, valueH) : labelH + .5f + valueH);
            return size.Height <= maxHeight;
        }

        private static double FontSize(GenericLabelObject o, double factor)
        {
            // Never enlarge or shrink a previously small type below its existing size. Ordinary
            // text has a 6pt readability floor, and the search changes font size only when needed.
            double minimum = Math.Min(o.FontSizePt, Math.Max(6, o.MinFontSizePt));
            if (factor >= 1) return o.FontSizePt;
            return Math.Min(o.FontSizePt, Math.Max(minimum, Math.Round(o.FontSizePt * factor * 2) / 2));
        }

        private static bool FitText(Graphics g, LabelSpec spec, GenericLabelObject o, string text, float width, float maxHeight, double factor, out float height)
        {
            height = 0;
            if (maxHeight < .5) return false;
            double size = FontSize(o, factor);
            bool canWrap = Math.Abs(o.TextScaleX - 1) < .0001 && Math.Abs(o.TextScaleY - 1) < .0001 && o.LetterSpacingPt == 0 && o.TextThickenDots == 0;
            var natural = TextSize(g, spec, o, text, size, 0, false);
            bool wrap = o.WrapText || text.IndexOf('\n') >= 0 || natural.Width + .2 > width;
            if (wrap && !canWrap) return false;
            if (wrap)
            {
                // A legal text box can still be unreadable if a horizontal paragraph is stuffed
                // into a one-character sliver. Preserve short labels on a line and reserve at least
                // four measured CJK characters for a newly flowing paragraph.
                float readableWidth = Math.Min(natural.Width + .2f,
                    TextSize(g, spec, o, "排版内容", size, 0, false).Width + .2f);
                if (!o.WrapText && string.IsNullOrEmpty(o.Field) && text.IndexOf('\n') < 0 && text.Length <= 8)
                    readableWidth = natural.Width + .2f;
                if (width < readableWidth) return false;
            }
            var measured = wrap ? TextSize(g, spec, o, text, size, width, true) : natural;
            height = measured.Height + (wrap ? .55f : .3f);
            if (height > maxHeight || (!wrap && measured.Width + .15 > width)) return false;
            o.WidthMm = Round(width); o.HeightMm = Round(height);
            o.FontSizePt = size;
            o.WrapText = wrap;
            // The wrapped renderer does not inherit the label's default family.
            if (wrap && string.IsNullOrEmpty(o.FontFamily)) o.FontFamily = spec.FontFamilyName;
            // Keep the user's future-data fitting policy. A layout for the current value must
            // not silently disable compression/shrinking when the template is reused later.
            return true;
        }

        private static SizeF TextSize(Graphics g, LabelSpec spec, GenericLabelObject o, string text, double size, float width, bool wrap)
        {
            using (var format = new StringFormat(StringFormat.GenericTypographic))
            using (var font = NewFont(o.FontFamily ?? spec.FontFamilyName, size, o.Bold))
            {
                if (!wrap) format.FormatFlags |= StringFormatFlags.NoWrap | StringFormatFlags.MeasureTrailingSpaces;
                format.Trimming = StringTrimming.None;
                var measured = g.MeasureString(text ?? "", font, wrap ? new SizeF(Math.Max(1, width * g.DpiX / 25.4f - 1), 100000) : new SizeF(100000, 100000), format);
                float w = measured.Width * 25.4f / g.DpiX;
                float h = measured.Height * 25.4f / g.DpiY;
                if (!wrap)
                {
                    w = (float)((w + Math.Max(0, (text?.Length ?? 0) - 1) * o.LetterSpacingPt * 25.4 / 72) * o.TextScaleX + o.TextThickenDots * 25.4 / 300);
                    h = (float)(h * o.TextScaleY + (o.TextThickenDots == 2 ? 25.4 / 300 : 0));
                }
                return new SizeF(w, Math.Max(.1f, h));
            }
        }

        private static Font NewFont(string family, double size, bool bold)
        {
            // Match LabelRenderer.CreateFont: Font(string) silently substitutes a different family
            // for a missing imported font, whereas the renderer explicitly prefers CJK fallbacks.
            string name = string.IsNullOrWhiteSpace(family) ? "Arial" : family.Trim();
            foreach (string candidate in new[] { name, "Microsoft YaHei", "SimHei", "SimSun", "Arial" })
                try
                {
                    using (var installed = new FontFamily(candidate))
                        return new Font(installed, (float)size, bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Point);
                }
                catch (ArgumentException) { }
            return new Font("Arial", (float)size, bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Point);
        }

        private static IEnumerable<RectangleF> Obstacles(Block block, LabelSpec spec)
        {
            if (block.Members.Length != 1 || !spec.GenericLayout.Objects[block.Members[0]].IsShape)
            {
                yield return block.Bounds; yield break;
            }
            var o = spec.GenericLayout.Objects[block.Members[0]];
            if (o.Type == GenericObjectType.Rectangle)
            {
                // A frame encloses content. Reserve its edges, not its empty interior.
                float t = (float)Math.Max(.2, o.StrokeWidthMm);
                var r = block.Bounds;
                yield return new RectangleF(r.Left, r.Top, r.Width, t);
                yield return new RectangleF(r.Left, r.Bottom - t, r.Width, t);
                yield return new RectangleF(r.Left, r.Top, t, r.Height);
                yield return new RectangleF(r.Right - t, r.Top, t, r.Height);
            }
            else yield return block.Bounds;
        }

        private static void CutFree(List<RectangleF> free, RectangleF used)
        {
            var next = new List<RectangleF>();
            foreach (var rect in free)
            {
                if (!rect.IntersectsWith(used)) { next.Add(rect); continue; }
                if (used.Left > rect.Left) next.Add(RectangleF.FromLTRB(rect.Left, rect.Top, Math.Min(used.Left, rect.Right), rect.Bottom));
                if (used.Right < rect.Right) next.Add(RectangleF.FromLTRB(Math.Max(used.Right, rect.Left), rect.Top, rect.Right, rect.Bottom));
                if (used.Top > rect.Top) next.Add(RectangleF.FromLTRB(rect.Left, rect.Top, rect.Right, Math.Min(used.Top, rect.Bottom)));
                if (used.Bottom < rect.Bottom) next.Add(RectangleF.FromLTRB(rect.Left, Math.Max(used.Bottom, rect.Top), rect.Right, rect.Bottom));
            }
            next = next.Where(r => r.Width >= .5 && r.Height >= .5).ToList();
            for (int i = next.Count - 1; i >= 0; i--)
                if (next.Where((r, j) => j != i && (j < i || r != next[i])).Any(r => r.Contains(next[i]))) next.RemoveAt(i);
            free.Clear(); free.AddRange(next.OrderBy(r => r.Top).ThenBy(r => r.Left).Take(96));
        }

        private static double Score(Candidate candidate, LabelSpec source, RectangleF area, double factor, int columns, int side)
        {
            var moving = candidate.Placements.Where(p => !p.Block.Fixed).ToArray();
            if (moving.Length == 0) return double.MaxValue;
            var used = moving.Select(p => p.Box).Aggregate(Combine);
            double score = (1 - factor) * 120;
            // Prefer a balanced footprint to very narrow stacks or shallow, scattered rows.
            double occupiedRatio = used.Width / Math.Max(1, used.Height);
            double paperRatio = area.Width / Math.Max(1, area.Height);
            score += Math.Abs(Math.Log(Math.Max(.01, occupiedRatio / paperRatio))) * 12;
            score += Math.Abs(CenterX(used) - CenterX(area)) + Math.Abs(CenterY(used) - CenterY(area));
            score += columns * .15;
            if (side != 0) score -= 1.5;
            foreach (var p in moving)
            {
                // Penalize text fragmentation, preserve initial font hierarchy, and prefer few
                // large readable regions over densely packed tiny columns.
                if (p.Block.Flexible && p.Box.Width < 12) score += 7;
                if (p.Block.Title && p.Box.Width < area.Width * .7) score += 12;
            }
            return score;
        }

        private static bool Verify(LabelSpec spec, LabelData data, List<Block> blocks, int dpi)
        {
            // Layout is a physical design. Verify both field resolutions in addition to the
            // current preview; wrapping and module rounding can differ at the other resolution.
            foreach (int actual in new[] { dpi, 203, 300 }.Distinct())
                if (!VerifyAtDpi(spec, data, blocks, actual)) return false;
            return true;
        }

        private static bool VerifyAtDpi(LabelSpec spec, LabelData data, List<Block> blocks, int dpi)
        {
            if (spec.Validate() != null) return false;
            LabelRenderer.PageInfo page;
            try { using (LabelRenderer.RenderPageBitmap(spec, new[] { data }, dpi, out page, false)) { } }
            catch (Exception ex) when (ex is ArgumentException || ex is InvalidOperationException) { return false; }
            var objects = spec.GenericLayout.Objects;
            var owner = new int[objects.Length];
            for (int k = 0; k < blocks.Count; k++) foreach (int i in blocks[k].Members) owner[i] = k;
            float tolerance = (float)(Epsilon * dpi / 25.4);
            foreach (var cell in page.Cells)
            {
                float left = (float)(cell.Index * (spec.LabelWidthMm + spec.ColumnGapMm) * dpi / 25.4);
                var paper = RectangleF.FromLTRB(left - tolerance, -tolerance, left + (float)(spec.LabelWidthMm * dpi / 25.4) + tolerance, (float)(spec.LabelHeightMm * dpi / 25.4) + tolerance);
                for (int i = 0; i < objects.Length; i++)
                {
                    var ink = cell.ObjectBounds[i];
                    var quiet = cell.ObjectQuietBounds[i];
                    if (!ink.IsEmpty && !paper.Contains(ink)) return false;
                    if (!quiet.IsEmpty && !paper.Contains(quiet)) return false;
                    for (int j = 0; j < i; j++)
                    {
                        var other = cell.ObjectBounds[j];
                        if (ink.IsEmpty || other.IsEmpty) continue;
                        bool sameRigid = owner[i] == owner[j] && !blocks[owner[i]].Flexible;
                        if (!sameRigid && InkIntersects(ink, objects[i], other, objects[j], dpi, tolerance)) return false;
                    }
                    if (quiet.IsEmpty) continue;
                    for (int j = 0; j < objects.Length; j++)
                    {
                        if (i == j || cell.ObjectBounds[j].IsEmpty) continue;
                        if (InkIntersects(quiet, null, cell.ObjectBounds[j], objects[j], dpi, tolerance)) return false;
                    }
                }
            }
            return true;
        }

        private static bool InkIntersects(RectangleF a, GenericLabelObject ao, RectangleF b, GenericLabelObject bo, int dpi, float tolerance)
        {
            foreach (var aa in InkParts(a, ao, dpi)) foreach (var bb in InkParts(b, bo, dpi))
            {
                var overlap = RectangleF.Intersect(aa, bb);
                if (overlap.Width > tolerance && overlap.Height > tolerance) return true;
            }
            return false;
        }

        private static IEnumerable<RectangleF> InkParts(RectangleF box, GenericLabelObject obj, int dpi)
        {
            // Ellipse ink lies on a curved border, not on a rectangle's four edges. Treat its
            // entire bounding box conservatively until curve-aware packing is available.
            if (obj == null || obj.Type != GenericObjectType.Rectangle)
            { yield return box; yield break; }
            float t = (float)Math.Max(1, obj.StrokeWidthMm * dpi / 25.4);
            yield return new RectangleF(box.Left, box.Top, box.Width, t);
            yield return new RectangleF(box.Left, box.Bottom - t, box.Width, t);
            yield return new RectangleF(box.Left, box.Top, t, box.Height);
            yield return new RectangleF(box.Right - t, box.Top, t, box.Height);
        }

        private static void Shift(LabelSpec spec, Block block, double dx, double dy)
        {
            foreach (int i in block.Members)
            {
                var o = spec.GenericLayout.Objects[i];
                o.LeftMm = Round(o.LeftMm + dx); o.TopMm = Round(o.TopMm + dy);
            }
        }

        private static bool Changed(LabelSpec a, LabelSpec b)
        {
            for (int i = 0; i < a.GenericLayout.Objects.Length; i++)
            {
                var x = a.GenericLayout.Objects[i]; var y = b.GenericLayout.Objects[i];
                if (Math.Abs(x.LeftMm - y.LeftMm) > .005 || Math.Abs(x.TopMm - y.TopMm) > .005 ||
                    Math.Abs(x.WidthMm - y.WidthMm) > .005 || Math.Abs(x.HeightMm - y.HeightMm) > .005 ||
                    x.FontSizePt != y.FontSizePt || x.WrapText != y.WrapText || x.AutoShrinkText != y.AutoShrinkText ||
                    x.AutoCompressText != y.AutoCompressText || x.FontFamily != y.FontFamily) return true;
            }
            return false;
        }

        private static double Round(double n) { return Math.Round(Math.Abs(n) < .00005 ? 0 : n, 4); }
        private static float CenterX(RectangleF r) { return r.Left + r.Width / 2; }
        private static float CenterY(RectangleF r) { return r.Top + r.Height / 2; }
        private static RectangleF Inflate(RectangleF r, float amount) { r.Inflate(amount, amount); return r; }
        private static RectangleF Combine(RectangleF a, RectangleF b)
        { return a.IsEmpty ? b : b.IsEmpty ? a : RectangleF.Union(a, b); }
    }
}
