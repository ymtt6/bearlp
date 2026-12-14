using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using System.Xml.Serialization;

namespace bearlp
{
    public class ReferenceElement
    {
        [XmlAttribute] public string Id { get; set; }
        [XmlAttribute] public string Name { get; set; }
        [XmlAttribute] public double LeftPt { get; set; }
        [XmlAttribute] public double TopPt { get; set; }
        [XmlAttribute] public double WidthPt { get; set; }
        [XmlAttribute] public double HeightPt { get; set; }
        [XmlAttribute] public double FontPt { get; set; }
        [XmlAttribute] public int Weight { get; set; }
        [XmlAttribute] public double SpacingPt { get; set; }

        internal const double MmPerPt = 25.4 / 72;
        internal double LeftMm => LeftPt * MmPerPt;
        internal double TopMm => TopPt * MmPerPt;
    }

    // Pack the reference with the editable XML so a saved copy still compares to its original.
    public class AfterSalesReference
    {
        [XmlAttribute] public string Name { get; set; }
        [XmlAttribute] public string FontFamily { get; set; }
        [XmlAttribute] public bool QrIncludesQuietZone { get; set; }
        [XmlAttribute] public bool UseDesignOrigin { get; set; }
        [XmlElement("Object")] public ReferenceElement[] Objects { get; set; }

        internal ReferenceElement Find(AfterSalesQrLayout layout, int index)
        {
            if (Objects == null || index < -1 || index >= layout.Lines.Length) return null;
            string id = index < 0 ? "qr" : layout.Lines[index].ReferenceId;
            return string.IsNullOrEmpty(id) ? null : Array.Find(Objects, o => o != null && o.Id == id);
        }

        internal static void CaptureIfMissing(LabelSpec spec)
        {
            var layout = spec.AfterSalesQr;
            if (layout == null || layout.Reference != null) return;
            const double scale = 72 / 25.4;
            var elements = new List<ReferenceElement> { new ReferenceElement {
                Id = "qr", Name = "二维码", LeftPt = layout.LeftMm * scale, TopPt = layout.TopMm * scale,
                WidthPt = layout.SizeMm * scale, HeightPt = layout.SizeMm * scale
            }};
            for (int i = 0; i < layout.Lines.Length; i++)
            {
                var line = layout.Lines[i];
                line.ReferenceId = "line" + i;
                elements.Add(new ReferenceElement {
                    Id = line.ReferenceId, Name = line.Text ?? ("第 " + (i + 1) + " 行"),
                    LeftPt = line.LeftMm * scale, TopPt = line.TopMm * scale,
                    FontPt = line.FontSizePt, SpacingPt = line.LetterSpacingPt, Weight = line.Bold ? 700 : 400
                });
            }
            layout.Reference = new AfterSalesReference { Name = "首次打开的 XML", FontFamily = spec.FontFamilyName,
                QrIncludesQuietZone = !layout.SizeIsInk, UseDesignOrigin = layout.UseDesignOrigin, Objects = elements.ToArray() };
        }
    }

    public partial class MainForm
    {
        private CheckBox chkReference;
        private Label lblReference;
        private Button btnRestoreObject;

        private void UpdateReferenceReadout(LabelSpec spec, LabelRenderer.PageInfo page)
        {
            var layout = spec?.AfterSalesQr;
            int index = afterSalesEditor.SelectedObject;
            var original = layout?.Reference?.Find(layout, index);
            btnRestoreObject.Enabled = original != null;
            if (original == null || page == null || page.Cells.Count == 0)
            {
                lblReference.Text = "";
                return;
            }
            var cell = page.Cells[Math.Min(pointCell, page.Cells.Count - 1)];
            if (cell.TextBounds == null) { lblReference.Text = ""; return; }
            double mm = 25.4 / spec.PreviewDpi;
            RectangleF box = index >= 0 ? cell.TextBounds[index] :
                layout.Reference.QrIncludesQuietZone ? cell.QuietBounds : cell.InkBounds;
            double x = box.Left * mm - cell.Index * (spec.LabelWidthMm + spec.ColumnGapMm);
            double y = box.Top * mm;
            string size = index < 0
                ? string.Format("边长 {0:F2} → {1:F2} mm", original.WidthPt * ReferenceElement.MmPerPt, box.Width * mm)
                : string.Format("字号 {0:0.##} → {1:0.##} pt，字距 {2:0.##} → {3:0.##} pt",
                    original.FontPt, layout.Lines[index].FontSizePt, original.SpacingPt, layout.Lines[index].LetterSpacingPt);
            lblReference.Text = string.Format("{0} · {1}　{2}\n左/上（mm）　原稿 {3:F2} / {4:F2}　实际 {5:F2} / {6:F2}　差 {7:+0.00;-0.00;0.00} / {8:+0.00;-0.00;0.00}",
                layout.Reference.Name, original.Name, size, original.LeftMm, original.TopMm, x, y, x - original.LeftMm, y - original.TopMm);
        }

        private void RestoreReferenceObject()
        {
            var spec = ReadSpec();
            var layout = spec.AfterSalesQr;
            int index = afterSalesEditor.SelectedObject;
            var original = layout?.Reference?.Find(layout, index);
            if (original == null) return;
            if (index < 0)
            {
                layout.LeftMm = original.LeftMm; layout.TopMm = original.TopMm;
                layout.SizeMm = original.WidthPt * ReferenceElement.MmPerPt;
                layout.SizeIsInk = !layout.Reference.QrIncludesQuietZone;
                layout.UseDesignOrigin = layout.Reference.UseDesignOrigin;
            }
            else
            {
                var line = layout.Lines[index];
                line.LeftMm = original.LeftMm; line.TopMm = original.TopMm;
                line.FontSizePt = original.FontPt; line.LetterSpacingPt = original.SpacingPt; line.Bold = original.Weight >= 600;
            }
            string error = spec.Validate();
            if (error != null) { lblStatus.Text = "无法还原该对象：" + error; lblStatus.ForeColor = Color.Firebrick; return; }
            afterSalesEditor.LoadSpec(spec);
            afterSalesEditor.SelectObject(index);
            UpdatePreview();
        }

        private static void DrawDesignReference(Bitmap image, LabelSpec spec, LabelRenderer.PageInfo page)
        {
            var layout = spec.AfterSalesQr;
            if (layout.Reference?.Objects == null) return;
            float scale = image.HorizontalResolution / 72f;
            using (var g = Graphics.FromImage(image))
            using (var pen = new Pen(Color.MediumVioletRed, Math.Max(1f, image.HorizontalResolution / 150f)))
            {
                pen.DashStyle = System.Drawing.Drawing2D.DashStyle.Dash;
                foreach (var cell in page.Cells)
                {
                    if (cell.TextBounds == null) continue;
                    float x0 = (float)(cell.Index * (spec.LabelWidthMm + spec.ColumnGapMm) * image.HorizontalResolution / 25.4);
                    foreach (var obj in layout.Reference.Objects)
                    {
                        if (obj == null) continue;
                        float x = x0 + (float)obj.LeftPt * scale, y = (float)obj.TopPt * scale;
                        if (obj.WidthPt > 0 && obj.HeightPt > 0)
                            g.DrawRectangle(pen, x, y, (float)obj.WidthPt * scale, (float)obj.HeightPt * scale);
                        else
                        {
                            g.DrawLine(pen, x - scale, y, x + scale, y);
                            g.DrawLine(pen, x, y - scale, x, y + scale);
                        }
                    }
                }
            }
        }
    }
}
