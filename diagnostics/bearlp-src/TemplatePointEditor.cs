using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace bearlp
{
    internal sealed class PointPreviewPictureBox : PictureBox
    {
        internal PointPreviewPictureBox()
        {
            SetStyle(ControlStyles.Selectable, true);
            TabStop = true;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (Image != null)
            {
                Rectangle client = ClientRectangle;
                float scale = SizeMode == PictureBoxSizeMode.Zoom
                    ? Math.Min((float)client.Width / Image.Width, (float)client.Height / Image.Height) : 1f;
                int width = (int)(Image.Width * scale), height = (int)(Image.Height * scale);
                var rect = new Rectangle((client.Width - width) / 2, (client.Height - height) / 2, width, height);
                using (var shadow = new SolidBrush(Color.FromArgb(26, 15, 23, 42)))
                    e.Graphics.FillRectangle(shadow, rect.X + 5, rect.Y + 7, rect.Width, rect.Height);
                using (var border = new Pen(Color.FromArgb(36, 15, 23, 42)))
                    e.Graphics.DrawRectangle(border, rect.X - 1, rect.Y - 1, rect.Width + 1, rect.Height + 1);
            }
            base.OnPaint(e);
        }

        protected override bool IsInputKey(Keys keyData)
        {
            switch (keyData & Keys.KeyCode)
            {
                case Keys.Up: case Keys.Down: case Keys.Left: case Keys.Right: return true;
                default: return base.IsInputKey(keyData);
            }
        }
    }

    public partial class MainForm
    {
        // This snapshot belongs to the bitmap currently shown, including its sample data and DPI.
        private LabelSpec pointSpec;
        private LabelRenderer.PageInfo pointPage;
        private IList<LabelData> pointCells;
        private bool pointSelected, pointDragging;
        private int pointCell;
        private PointF pointDragStart;
        private Point pointDragDelta;

        private void InitializePointEditor()
        {
            picPreview.MouseDown += PointMouseDown;
            picPreview.MouseMove += PointMouseMove;
            picPreview.MouseUp += PointMouseUp;
            picPreview.MouseCaptureChanged += delegate { if (!picPreview.Capture) EndPointDrag(); };
            picPreview.KeyDown += PointKeyDown;
            picPreview.Paint += PaintPointSelection;
            afterSalesEditor.SelectionChanged += delegate
            {
                pointSelected = true;
                UpdateReferenceReadout(pointSpec, pointPage);
                picPreview.Invalidate();
            };
        }

        private void SetPointPreview(LabelSpec spec, LabelRenderer.PageInfo page, IList<LabelData> cells = null)
        {
            EndPointDrag();
            pointSpec = spec != null && spec.AfterSalesQr != null ? spec : null;
            pointPage = pointSpec == null ? null : page;
            pointCells = pointSpec == null ? null : cells;
            if (pointPage == null) pointSelected = false;
            if (pointPage == null || pointCell >= pointPage.Cells.Count || pointPage.Cells[pointCell].TextBounds == null)
                pointCell = 0;
            UpdateReferenceReadout(pointSpec, pointPage);
            picPreview.Invalidate();
        }

        // Mouse events use PictureBox client coordinates, also when its parent has scrolled in 1:1 mode.
        private Rectangle ImageDisplayRect()
        {
            if (_bmp == null) return Rectangle.Empty;
            if (picPreview.SizeMode != PictureBoxSizeMode.Zoom)
                return new Rectangle(Point.Empty, _bmp.Size);
            Rectangle client = picPreview.ClientRectangle;
            float scale = Math.Min((float)client.Width / _bmp.Width, (float)client.Height / _bmp.Height);
            int w = (int)(_bmp.Width * scale), h = (int)(_bmp.Height * scale);
            return new Rectangle((client.Width - w) / 2, (client.Height - h) / 2, w, h);
        }

        private PointF ToBitmapPoint(Point location, Rectangle display)
        {
            return new PointF((location.X - display.X) * (float)_bmp.Width / display.Width,
                              (location.Y - display.Y) * (float)_bmp.Height / display.Height);
        }

        private bool HitPointObject(Point location, out int cellIndex, out int objectIndex)
        {
            cellIndex = objectIndex = -1;
            Rectangle display = ImageDisplayRect();
            if (pointPage == null || !display.Contains(location)) return false;
            PointF pixel = ToBitmapPoint(location, display);
            foreach (var cell in pointPage.Cells)
            {
                if (cell.TextBounds == null) continue;
                cellIndex = cell.Index;
                if (cell.InkBounds.Contains(pixel)) return true;
                for (int i = cell.TextBounds.Length - 1; i >= 0; i--)
                    if (cell.TextBounds[i].Contains(pixel)) { objectIndex = i; return true; }
            }
            return false;
        }

        private void PointMouseDown(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left || pointPage == null) return;
            // A just-edited input may be waiting for the normal preview debounce.
            if (tmrPreview != null && tmrPreview.Enabled) { tmrPreview.Stop(); UpdatePreview(); }
            int cellIndex, index;
            pointSelected = HitPointObject(e.Location, out cellIndex, out index);
            picPreview.Focus();
            if (pointSelected)
            {
                pointCell = cellIndex;
                afterSalesEditor.SelectObject(index);
                if (nav != null) nav.SelectedIndex = 6;   // 售后版式分区
                pointDragStart = ToBitmapPoint(e.Location, ImageDisplayRect());
                pointDragDelta = Point.Empty;
                pointDragging = true;
                picPreview.Capture = true;
                picPreview.Cursor = Cursors.SizeAll;
            }
            picPreview.Invalidate();
        }

        private Point PointDelta(Point location)
        {
            Rectangle display = ImageDisplayRect();
            if (display.Width <= 0 || display.Height <= 0) return Point.Empty;
            PointF to = ToBitmapPoint(location, display);
            return new Point((int)Math.Round(to.X - pointDragStart.X), (int)Math.Round(to.Y - pointDragStart.Y));
        }

        private void PointMouseMove(object sender, MouseEventArgs e)
        {
            if (pointDragging)
            {
                pointDragDelta = PointDelta(e.Location);
                picPreview.Invalidate();
            }
            else
            {
                int cellIndex, index;
                picPreview.Cursor = HitPointObject(e.Location, out cellIndex, out index) ? Cursors.SizeAll : Cursors.Default;
            }
        }

        private void PointMouseUp(object sender, MouseEventArgs e)
        {
            if (!pointDragging || e.Button != MouseButtons.Left) return;
            Point delta = PointDelta(e.Location);
            EndPointDrag();
            if (!delta.IsEmpty) MovePointObject(delta);
        }

        private void EndPointDrag()
        {
            if (!pointDragging) return;
            pointDragging = false;
            pointDragDelta = Point.Empty;
            picPreview.Capture = false;
            picPreview.Invalidate();
        }

        private void PointKeyDown(object sender, KeyEventArgs e)
        {
            if (pointPage == null || !pointSelected || e.Control || e.Alt) return;
            int step = e.Shift ? 10 : 1;
            Point delta = Point.Empty;
            switch (e.KeyCode)
            {
                case Keys.Left: delta.X = -step; break;
                case Keys.Right: delta.X = step; break;
                case Keys.Up: delta.Y = -step; break;
                case Keys.Down: delta.Y = step; break;
                case Keys.Escape: EndPointDrag(); e.SuppressKeyPress = true; return;
                default: return;
            }
            e.SuppressKeyPress = true;
            if (!pointDragging) MovePointObject(delta);
        }

        private static RectangleF PointObjectBounds(LabelRenderer.Info cell, int index)
        {
            return index < 0 ? cell.InkBounds : cell.TextBounds[index];
        }

        private void MovePointObject(Point delta)
        {
            if (pointSpec == null || pointCells == null || delta.IsEmpty) return;
            int index = afterSalesEditor.SelectedObject;
            var cell = pointPage.Cells[pointCell];
            if (cell.TextBounds == null || index < -1 || index >= cell.TextBounds.Length) return;
            var candidate = pointSpec.Clone();
            var layout = candidate.AfterSalesQr;
            var line = index == -1 ? null : layout.Lines[index];
            double left = line == null ? layout.LeftMm : line.LeftMm;
            double top = line == null ? layout.TopMm : line.TopMm;
            double mm = 25.4 / candidate.PreviewDpi;
            // Start each moved axis at the visible ink position if the renderer shifted it to protect the quiet zone.
            if (line == null && layout.SizeIsInk)
            {
                if (delta.X != 0) left = cell.InkLeftMm - candidate.OffsetXMm - pointCell * candidate.ColumnContentOffsetMm;
                if (delta.Y != 0) top = cell.InkTopMm - candidate.OffsetYMm;
            }
            left += delta.X * mm;
            top += delta.Y * mm;
            if (line == null) { layout.LeftMm = left; layout.TopMm = top; }
            else { line.LeftMm = left; line.TopMm = top; }
            try
            {
                string error = candidate.Validate();
                if (error != null) throw new InvalidOperationException(error);
                // Measure and validate every cell using the same renderer and data before changing the editor.
                using (var sample = new Bitmap(1, 1))
                {
                    sample.SetResolution(candidate.PreviewDpi, candidate.PreviewDpi);
                    using (var g = Graphics.FromImage(sample))
                    {
                        var actual = LabelRenderer.DrawPage(g, candidate, pointCells, candidate.PreviewDpi, candidate.PreviewDpi);
                        RectangleF before = PointObjectBounds(cell, index);
                        RectangleF after = PointObjectBounds(actual.Cells[pointCell], index);
                        if (Math.Abs(after.Left - before.Left - delta.X) > .5 || Math.Abs(after.Top - before.Top - delta.Y) > .5)
                            throw new InvalidOperationException(UiText.Get("此位置已到纸边或二维码静区边界。"));
                    }
                }
                afterSalesEditor.SetObjectPosition(index, left, top);
                tmrPreview.Stop();
                UpdatePreview();
            }
            catch (Exception ex)
            {
                lblStatus.Text = UiText.Get("未移动：") + UiText.Get(ex.Message);
                lblStatus.ForeColor = Color.Firebrick;
            }
        }

        private void PaintPointSelection(object sender, PaintEventArgs e)
        {
            if (!pointSelected || pointPage == null || _bmp == null) return;
            var cell = pointPage.Cells[pointCell];
            int index = afterSalesEditor.SelectedObject;
            if (cell.TextBounds == null || index < -1 || index >= cell.TextBounds.Length) return;
            Rectangle display = ImageDisplayRect();
            if (display.Width <= 0 || display.Height <= 0) return;
            RectangleF source = PointObjectBounds(cell, index);
            if (source.Width <= 0 || source.Height <= 0) return;
            float sx = (float)display.Width / _bmp.Width, sy = (float)display.Height / _bmp.Height;
            var box = new RectangleF(display.X + (source.X + pointDragDelta.X) * sx,
                display.Y + (source.Y + pointDragDelta.Y) * sy, source.Width * sx, source.Height * sy);
            if (pointDragging && !pointDragDelta.IsEmpty) e.Graphics.DrawImage(_bmp, box, source, GraphicsUnit.Pixel);
            using (var pen = new Pen(Color.DarkOrange, Math.Max(2f, e.Graphics.DpiX / 48f)))
            {
                pen.DashStyle = DashStyle.Dash;
                e.Graphics.DrawRectangle(pen, box.X, box.Y, box.Width, box.Height);
            }
        }
    }
}
