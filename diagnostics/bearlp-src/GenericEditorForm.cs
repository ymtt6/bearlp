using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace bearlp
{
    internal sealed partial class GenericEditorPage : UserControl
    {
        internal static void RequireOutputExtension(string target, string extension)
        {
            if (!string.Equals(Path.GetExtension(target), extension, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException(UiText.Get("请选择以 ") + extension + UiText.Get(" 结尾的输出文件名。"));
        }
        internal const int NavWidth = 176;
        internal const int DataSection = 1;      // 业务数据（默认入口）
        internal const int DesignSection = 2;    // 版式编辑（对象与属性 / 纸张与拼版）

        private LabelSpec spec;
        private string path, convertedSourcePath;
        private bool dirty, loading, captureFirstDesign;
        private Dictionary<string, string> values = new Dictionary<string, string>(StringComparer.Ordinal);
        private readonly HashSet<string> sampleInputs = new HashSet<string>(StringComparer.Ordinal);
        private readonly TemplateListPanel templateList;
        private readonly ListBox objects = new ThemeListBox { Name = "objectList", Dock = DockStyle.Fill };
        private readonly PropertyGrid properties = Grid("objectProperties"), paper = Grid("paperProperties");
        private ThemeSideNav sideNav;
        private Button workspaceButton;
        private Action workspaceRequested;
        internal Action WorkspaceRequested
        {
            get { return workspaceRequested; }
            set { workspaceRequested = value; if (workspaceButton != null) workspaceButton.Enabled = value != null; }
        }
        private Panel contentHost, designHost;
        private int designView;
        private SplitContainer editorSplit;
        private Control[] sections;
        private Control objectCard, propertyCard, paperCard;
        private readonly TableLayoutPanel fieldRows = new TableLayoutPanel {
            Name = "fieldRows", AutoSize = true, Dock = DockStyle.Top, ColumnCount = 2
        };
        private readonly GenericCanvas canvas = new GenericCanvas();
        private readonly Panel viewport = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty, BackColor = Theme.Canvas };
        private readonly ThemeZoomBar zoomBar = new ThemeZoomBar();
        private double previewScale = 1;
        private bool fitToWindow = true;
        private const double MinZoom = 0.1, MaxZoom = 4.0;
        private readonly Label report = new Label { Name = "objectReadout", Dock = DockStyle.Fill, AutoEllipsis = true,
            TextAlign = ContentAlignment.MiddleLeft, Font = Theme.Regular(8.5F), ForeColor = Theme.TextSecondary };
        // 三处状态各自说明一件事：数据来源、预览画面、队列提交结果。颜色只是辅助，文字始终在。
        private readonly ThemeStatusPill dataState = new ThemeStatusPill { Name = "dataState", Width = 300, Anchor = AnchorStyles.Right };
        private readonly ThemeStatusPill previewState = new ThemeStatusPill { Name = "previewState", Width = 360 };
        private readonly ThemeStatusPill submitState = new ThemeStatusPill { Name = "submitState", Width = 430 };
        private readonly ThemeStatusPill sizeChip = new ThemeStatusPill { Name = "sizeChip", Width = 310 };
        private readonly ThemeStatusPill countChip = new ThemeStatusPill { Name = "countChip", Width = 190 };
        private readonly Label lblTemplateName = new Label { Name = "currentTemplateName", AutoSize = true, Font = Theme.Bold(14F),
            ForeColor = Theme.Text, Margin = new Padding(0, 1, 0, 1), BackColor = Theme.Background };
        private readonly Label lblTemplateMeta = new Label { Name = "currentTemplateMeta", AutoSize = true, Font = Theme.Regular(8.5F),
            ForeColor = Theme.TextSecondary, Margin = Padding.Empty, BackColor = Theme.Background };
        private readonly Label lblPreviewMeta = new Label { Name = "previewMeta", AutoSize = true, Font = Theme.Regular(8.5F),
            ForeColor = Theme.TextSecondary, Margin = new Padding(0, 8, 8, 4), BackColor = Theme.Surface };
        private Button printButton;
        private readonly Label importNotice = new Label { Name = "btwCalibrationNotice", Dock = DockStyle.Fill, AutoSize = true,
            Padding = new Padding(6, 4, 6, 4), BackColor = Color.LemonChiffon, Text = UiText.Get("BTW 导入校准　") + UiText.Get(BtwImporter.CalibrationNote) };
        private readonly ComboBox printers = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 205 };
        private readonly NumericUpDown copies = new NumericUpDown { Width = 56, Minimum = 1, Maximum = 9999, Value = 1 };
        private readonly CheckBox reference = new CheckBox { AutoSize = true, Text = UiText.Get("原稿轮廓"), Name = "showReference" };
        private CheckBox chkUseDriverPaper;
        private readonly ToolTip targetTip = new ToolTip();
        private readonly ToolTip fieldTips = new ToolTip();
        private DriverCheck cachedCheck;
        private string cachedCheckKey;
        private readonly BackgroundPaperProbe paperProbe;
        private bool paperProbePending;
        private string pendingPaperKey, paperProbeError;
        private bool deferPaperProbeUntilModel;
        private int activeCell;
        private Point dragStart, dragOffset;
        private bool dragging;
        private Bitmap preview;
        private LabelRenderer.PageInfo page;

        internal GenericEditorPage(Action<string> openTemplate, Action<string> afterDelete)
            : this(openTemplate, afterDelete, false) { }

        internal GenericEditorPage(Action<string> openTemplate, Action<string> afterDelete, bool deferPaperProbeUntilModel)
        {
            this.deferPaperProbeUntilModel = deferPaperProbeUntilModel;
            Name = "genericEditorPage";
            Font = Theme.Regular(9F);
            Size = new Size(1240, 736);
            Dock = DockStyle.Fill;
            BackColor = Theme.Background;
            paperProbe = new BackgroundPaperProbe(
                System.Threading.SynchronizationContext.Current as WindowsFormsSynchronizationContext
                    ?? new WindowsFormsSynchronizationContext(), PaperProbeCompleted);

            var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, Margin = Padding.Empty, BackColor = Theme.Background };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));      // 0 顶栏：品牌 + 模板操作
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));      // 1 导入校准提示
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));  // 2 工作区

            // 顶栏只放模板级操作；保存 / 导入用次级样式，深蓝只留给打印。
            var top = new TableLayoutPanel
            {
                Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 2, RowCount = 1,
                Padding = new Padding(16, 9, 16, 9), BackColor = Theme.Surface, Margin = Padding.Empty
            };
            top.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            top.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            var brand = new FlowLayoutPanel { AutoSize = true, WrapContents = false, BackColor = Theme.Surface, Margin = Padding.Empty };
            brand.Controls.Add(new PictureBox
            {
                Image = BrandAssets.LogoImage, SizeMode = PictureBoxSizeMode.Zoom, Size = new Size(26, 26),
                Margin = new Padding(0, 2, 10, 0), BackColor = Theme.Surface
            });
            brand.Controls.Add(new Label
            {
                Text = "bearlp", Font = Theme.Bold(13F), ForeColor = Theme.Text, AutoSize = true,
                Margin = new Padding(0, 2, 10, 0), BackColor = Theme.Surface
            });
            brand.Controls.Add(new Label
            {
                Text = UiText.Get("通用模板 · 业务录入与版式"), Font = Theme.Regular(8.5F), ForeColor = Theme.TextSecondary,
                AutoSize = true, Margin = new Padding(0, 9, 0, 0), BackColor = Theme.Surface
            });
            var templateBar = Row();
            var versionButton = new ThemeButton(UiText.Get("版本")) { Name = "showVersion", AutoSize = true, Margin = new Padding(6, 0, 0, 0) };
            versionButton.Click += (s,e) => MessageBox.Show(this, Program.BuildDescription, "bearlp");
            brand.Controls.Add(versionButton);
            brand.Controls.SetChildIndex(versionButton, 2);
            workspaceButton = new ThemeButton(UiText.Get("模板目录…")) {
                Name = "workspaceMenu", Width = 100, Height = 32, Enabled = false, Margin = new Padding(8, 0, 8, 0)
            };
            workspaceButton.Click += delegate { WorkspaceRequested?.Invoke(); };
            brand.Controls.Add(workspaceButton);
            brand.Controls.SetChildIndex(workspaceButton, 3);
            templateBar.WrapContents = false;
            ButtonAt(templateBar, UiText.Get("新建"), NewTemplate);
            ButtonAt(templateBar, UiText.Get("导入模板…"), () => templateList.ImportTemplate());
            ButtonAt(templateBar, UiText.Get("另存为…"), () => Save(true));
            ButtonAt(templateBar, UiText.Get("保存"), () => Save(false));
            top.Controls.Add(brand, 0, 0);
            top.Controls.Add(templateBar, 1, 0);
            root.Controls.Add(top, 0, 0);
            root.Controls.Add(importNotice, 0, 1);

            templateList = new TemplateListPanel(openTemplate, afterDelete) { Dock = DockStyle.Fill };
            templateList.TemplateRenamed = (oldPath, newPath) => {
                if (TemplateRenamed != null) TemplateRenamed(oldPath, newPath);
                else RetargetTemplateIdentity(oldPath, newPath);
            };

            // ---- 左导航：模板库 / 业务数据 / 版式编辑 ----
            sideNav = new ThemeSideNav(UiText.Get("工作台"), UiText.Get("模板 · 图层 · 对象属性"));
            sideNav.SelectionChanged = index => ShowGroup(new[] { 0, 1, 2, 5, 6, 3, 4 }[index]);

            contentHost = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Background, Padding = new Padding(0, 0, 12, 0) };

            // 业务数据：字段录入，带有中文名 + 数据来源状态
            var dataCard = new ThemeCard(UiText.Get("业务数据")) { Dock = DockStyle.Fill, Padding = new Padding(16, 36, 16, 14) };
            var dataLayout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, BackColor = Theme.Surface };
            dataLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            dataLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            dataLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            dataLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            var dataTools = Row();
            dataTools.WrapContents = true;
            ButtonAt(dataTools, UiText.Get("填入示例值"), FillSamples);
            ButtonAt(dataTools, UiText.Get("载入业务 JSON…"), OpenBusinessData);
            ButtonAt(dataTools, UiText.Get("Excel/CSV 批量…"), OpenBatchPrint).Name = "showBatchPrint";
            dataTools.Controls.Add(dataState);
            var dataHint = new Label
            {
                Text = UiText.Get("常见字段显示中文名，未收录的字段沿用原字段名；导入 JSON 仍按原字段键匹配。填入示例值后可直接打印或导出 PDF/PNG，将按当前字段值输出。模板可用 XML/BTW 导出。"),
                AutoSize = true, Dock = DockStyle.Top, MaximumSize = new Size(300, 0), ForeColor = Theme.TextSecondary,
                Font = Theme.Regular(8.25F), Margin = new Padding(0, 4, 0, 4), BackColor = Theme.Surface
            };
            dataLayout.Resize += delegate {
                dataHint.MaximumSize = new Size(Math.Max(UiDpi.Scale(this, 160), dataLayout.ClientSize.Width - dataHint.Margin.Horizontal), 0);
            };
            var dataScroll = new Panel { Dock = DockStyle.Fill, AutoScroll = true, BackColor = Theme.Surface };
            fieldRows.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 42));
            fieldRows.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 58));
            dataScroll.Controls.Add(fieldRows);
            dataLayout.Controls.Add(dataTools, 0, 0);
            dataLayout.Controls.Add(dataHint, 0, 1);
            dataLayout.Controls.Add(dataScroll, 0, 2);
            dataCard.Controls.Add(dataLayout);

            // Three independent inspector pages: each uses the full available height.
            var objectCard = new Panel { Name = "layersPage", Dock = DockStyle.Fill, Padding = new Padding(8), BackColor = Theme.Surface };
            var tools = Row();
            BuildDesignTools(tools);
            objects.Visible = false;
            objectCard.Controls.Add(objects);
            objectCard.Controls.Add(BuildLayerPanel());
            var propertyCard = new Panel { Name = "propertiesPage", Dock = DockStyle.Fill, Padding = new Padding(8), BackColor = Theme.Surface };
            var propertyLayout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, Margin = Padding.Empty };
            propertyLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            propertyLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            propertyLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            var propertyTools = Row();
            propertyTools.Controls.Add(new Label {
                Text = UiText.Get("对象属性"), AutoSize = true, Font = Theme.Bold(9F), Margin = new Padding(2, 6, 12, 4)
            });
            var propertyHelp = new CheckBox { Name = "showObjectPropertyHelp", Text = UiText.Get("显示说明"), AutoSize = true,
                Margin = new Padding(0, 5, 0, 4) };
            properties.HelpVisible = false;
            propertyHelp.CheckedChanged += delegate { properties.HelpVisible = propertyHelp.Checked; };
            propertyTools.Controls.Add(propertyHelp);
            var quietZoneToggle = new CheckBox {
                Name = "showQuietZones", Text = UiText.Get("显示静区"), Checked = showQuietZones,
                AutoSize = true, Margin = new Padding(12, 5, 0, 4)
            };
            quietZoneToggle.CheckedChanged += (s, e) => { showQuietZones = quietZoneToggle.Checked; canvas.Invalidate(); };
            propertyLayout.Controls.Add(propertyTools, 0, 0);
            propertyLayout.Controls.Add(properties, 0, 1);
            propertyCard.Controls.Add(propertyLayout);

            var paperCard = new Panel { Dock = DockStyle.Fill, Padding = new Padding(8), BackColor = Theme.Surface };
            // 「使用驱动默认纸型」放在属性表下面：属性表只承载几何参数，纸型开关单独一行更清楚。
            var paperLayout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, BackColor = Theme.Surface, Margin = Padding.Empty
            };
            paperLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            paperLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            paperLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            paper.Dock = DockStyle.Fill;
            paperLayout.Controls.Add(paper, 0, 0);
            var paperFooter = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill, AutoSize = true, WrapContents = false, FlowDirection = FlowDirection.TopDown,
                BackColor = Theme.Surface, Margin = new Padding(0, 6, 0, 0)
            };
            chkUseDriverPaper = new CheckBox
            {
                Name = "useDriverPaper", Text = UiText.Get("使用驱动默认纸型"), AutoSize = true,
                Font = Theme.Bold(9F), Margin = new Padding(0, 0, 0, 4)
            };
            chkUseDriverPaper.CheckedChanged += OnUseDriverPaperChanged;
            paperFooter.Controls.Add(chkUseDriverPaper);
            var paperHint = new Label
            {
                Text = UiText.Get("按驱动默认纸型适配；需要时等比缩小，条码不满足要求时阻止打印。"),
                AutoSize = true, MaximumSize = new Size(260, 0), ForeColor = Theme.TextSecondary,
                Font = Theme.Regular(8.5F), Margin = Padding.Empty
            };
            paperFooter.Controls.Add(paperHint);
            paperFooter.Resize += (s, e) => paperHint.MaximumSize = new Size(Math.Max(140, paperFooter.ClientSize.Width), 0);
            targetTip.SetToolTip(paperHint, UiText.Get("按所选队列的默认纸型取可打印范围，放不下才等比缩小；缩小后条码不满足渲染要求时在入队前拦截。"));
            paperLayout.Controls.Add(paperFooter, 0, 1);
            paperCard.Controls.Add(paperLayout);
            this.objectCard = objectCard;
            this.propertyCard = propertyCard;
            this.paperCard = paperCard;

            designHost = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Background };
            var designLayout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, BackColor = Theme.Background, Margin = Padding.Empty };
            designLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            designLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            designLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            designLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 26));
            var designStack = new Panel { Name = "editorPages", Dock = DockStyle.Fill };
            designStack.Controls.Add(objectCard);
            designStack.Controls.Add(propertyCard);
            designStack.Controls.Add(paperCard);
            designLayout.Controls.Add(tools, 0, 0);
            designLayout.Controls.Add(designStack, 0, 1);
            var designFooter = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = Padding.Empty };
            designFooter.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            designFooter.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            quietZoneToggle.Margin = Padding.Empty;
            designFooter.Controls.Add(report, 0, 0);
            designFooter.Controls.Add(quietZoneToggle, 1, 0);
            designLayout.Controls.Add(designFooter, 0, 2);
            designHost.Controls.Add(designLayout);

            sections = new Control[] { templateList, dataCard, designHost };
            string[] badges = { "模", "①", "②" };
            string[] labels = { "模板库", "业务数据", "图层" };
            for (int i = 0; i < sections.Length; i++)
            {
                sections[i].Dock = DockStyle.Fill;
                sections[i].Visible = false;
                contentHost.Controls.Add(sections[i]);
                sideNav.AddItem(badges[i], labels[i]);
            }
            sideNav.AddItem("属", "对象属性");
            sideNav.AddItem("纸", "纸张与拼版");
            sideNav.AddItem("⚙", "设置");
            sideNav.AddItem("↗", "远程打印");
            sideNav.EnableOrdering("generic");

            ((ThemeCard)dataCard).Subtitle = UiText.Get("字段值与示例数据");
            ShowDesign(0);

            // ---- 右侧：预览 + 缩放入口 + 画面状态 ----
            var previewCard = new ThemeCard(UiText.Get("打印预览")) { Dock = DockStyle.Fill, Padding = new Padding(12, 36, 12, 12) };
            var previewLayout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4, BackColor = Theme.Surface, Margin = Padding.Empty };
            previewLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            previewLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            previewLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            previewLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            previewLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));
            var previewHead = new ThemeWrapRow();
            previewHead.Controls.Add(lblPreviewMeta);
            previewHead.Controls.Add(zoomBar);
            var previewOptions = new FlowLayoutPanel { Name = "previewOptions", AutoSize = true, WrapContents = true, BackColor = Theme.Surface, Margin = Padding.Empty };
            previewOptions.Controls.Add(reference);
            ButtonAt(previewOptions, UiText.Get("还原所选排版"), RestoreGeometry);
            previewOptions.Controls.Add(Caption(UiText.Get("方向键微调 1 点，Shift + 方向键 10 点")));
            ButtonAt(previewOptions, UiText.Get("恢复草稿"), () => DraftRecoveryRequested?.Invoke()).Name = "showDraftRecovery";
            viewport.Controls.Add(canvas);
            var previewFoot = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, BackColor = Theme.Surface, Margin = Padding.Empty };
            previewFoot.Controls.Add(previewState);
            previewLayout.Controls.Add(previewHead, 0, 0);
            previewLayout.Controls.Add(previewOptions, 0, 1);
            previewLayout.Controls.Add(viewport, 0, 2);
            previewLayout.Controls.Add(previewFoot, 0, 3);
            previewCard.Controls.Add(previewLayout);
            var right = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Background, Padding = new Padding(0, 0, 0, 0) };
            right.Controls.Add(previewCard);

            // ---- 顶部标题：当前模板 ----
            var heading = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 2, RowCount = 1, Margin = Padding.Empty, BackColor = Theme.Background };
            heading.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            heading.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            var titles = new FlowLayoutPanel { AutoSize = true, WrapContents = false, FlowDirection = FlowDirection.TopDown, BackColor = Theme.Background, Margin = Padding.Empty };
            titles.Controls.Add(new Label
            {
                Text = UiText.Get("当前模板"), AutoSize = true, Font = Theme.Regular(8.5F), ForeColor = Theme.TextSecondary,
                Margin = Padding.Empty, BackColor = Theme.Background
            });
            titles.Controls.Add(lblTemplateName);
            titles.Controls.Add(lblTemplateMeta);
            heading.Controls.Add(titles, 0, 0);
            heading.Controls.Add(dataState, 1, 0);

            // ---- 底部：打印机 · 尺寸 · 数量 · 打印 ----
            var actionBar = BuildActionBar();

            var columns = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, Margin = Padding.Empty, BackColor = Theme.Background };
            columns.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            columns.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            columns.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            columns.Controls.Add(heading, 0, 0);
            editorSplit = new SplitContainer { Name = "editorPreviewSplit", Dock = DockStyle.Fill,
                Size = new Size(900, 450), FixedPanel = FixedPanel.Panel1, SplitterWidth = 6,
                Panel1MinSize = 280, Panel2MinSize = 300, SplitterDistance = 340,
                BackColor = Theme.Background };
            editorSplit.Panel1.Controls.Add(contentHost);
            editorSplit.Panel2.Controls.Add(right);
            columns.Controls.Add(editorSplit, 0, 1);

            var main = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, Margin = Padding.Empty, BackColor = Theme.Background };
            main.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            main.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            main.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            main.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            var body = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = Padding.Empty, BackColor = Theme.Background };
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, NavWidth));
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            body.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            var work = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Background, Padding = new Padding(14, 10, 16, 6) };
            work.Controls.Add(columns);
            body.Controls.Add(sideNav, 0, 0);
            body.Controls.Add(work, 1, 0);
            var footerHost = new Panel { Dock = DockStyle.Fill, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, BackColor = Theme.Background, Padding = new Padding(14, 0, 16, 8) };
            footerHost.Controls.Add(actionBar);
            var noticeHost = new Panel { Dock = DockStyle.Fill, AutoSize = true, BackColor = Theme.Background, Padding = new Padding(14, 0, 16, 8) };
            noticeHost.Controls.Add(submitHost());

            main.Controls.Add(body, 0, 0);
            main.Controls.Add(noticeHost, 0, 1);
            main.Controls.Add(footerHost, 0, 2);
            root.Controls.Add(main, 0, 2);
            Controls.Add(root);

            objects.SelectedIndexChanged += delegate { if (!loading) ShowSelection(); };
            objects.MouseDown += (s,e) => { selection.Clear(); };
            properties.PropertyValueChanged += (sender, e) => {
                var type = e.ChangedItem.PropertyDescriptor?.PropertyType;
                bool numeric = type == typeof(double) || type == typeof(int);
                // Numeric edits do not change field bindings. Keep the active editor for repeated steps.
                UpdateModel(!numeric);
                if (numeric) properties.Refresh();
            };
            paper.PropertyValueChanged += delegate { UpdateModel(false); };
            copies.ValueChanged += delegate { RenderPreview(); RefreshTargetSummary(); };
            reference.CheckedChanged += delegate { canvas.Invalidate(); };
            zoomBar.ZoomOutRequested = delegate { ZoomBy(0.8); };
            zoomBar.ZoomInRequested = delegate { ZoomBy(1.25); };
            zoomBar.FitRequested = delegate { fitToWindow = true; ApplyZoom(); };
            zoomBar.ActualSizeRequested = delegate { fitToWindow = false; previewScale = 1; ApplyZoom(); };
            zoomBar.OpenRequested = OpenZoomWindow;
            viewport.Resize += delegate { if (fitToWindow) ApplyZoom(); };
            viewport.MouseWheel += ZoomWheel;
            canvas.MouseWheel += ZoomWheel;
            canvas.Paint += PaintCanvas;
            canvas.MouseDown += CanvasDown; canvas.MouseMove += CanvasMove; canvas.MouseUp += CanvasUp;
            canvas.KeyDown += CanvasKeyDown;
            canvas.MouseCaptureChanged += delegate { if (!canvas.Capture) CancelDrag(); };
            Theme.Apply(this);
            editorSplit.Panel1MinSize = UiDpi.Scale(this, 280);
            editorSplit.Panel2MinSize = UiDpi.Scale(this, 300);
            editorSplit.SplitterWidth = UiDpi.Scale(this, 6);
            editorSplit.SplitterDistance = UiDpi.Scale(this, 340);
            ShowGroup(1);
            RefreshPrinters();
            SetPreviewPlaceholder(UiText.Get("尚未渲染"), ThemeTone.Neutral);
            SetSubmitStatus(UiText.Get("尚未提交打印"), ThemeTone.Neutral);
        }

        /// <summary>提交状态单独占一行，紧挨底部操作区，改动后立即可见。</summary>
        private Control submitHost()
        {
            var host = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, WrapContents = false, BackColor = Theme.Background, Margin = Padding.Empty };
            host.Controls.Add(submitState);
            return host;
        }

        /// <summary>底部操作区：打印机、纸型、数量和打印按钮放在同一处。</summary>
        private Control BuildActionBar()
        {
            var bar = new TableLayoutPanel
            {
                Name = "printActionBar", Dock = DockStyle.Fill, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 1, RowCount = 2,
                Padding = new Padding(12, 8, 12, 8), BackColor = Theme.Surface, Margin = Padding.Empty
            };
            bar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            bar.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            bar.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            var line = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 3, RowCount = 1, BackColor = Theme.Surface, Margin = Padding.Empty };
            line.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            line.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            line.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            line.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            var destination = new FlowLayoutPanel { Name = "printActionDestinations", AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, BackColor = Theme.Surface, Margin = Padding.Empty };
            destination.Controls.Add(Caption(UiText.Get("打印机")));
            printers.SelectedIndexChanged += delegate { OnPrinterChanged(); };
            destination.Controls.Add(printers);
            ButtonAt(destination, UiText.Get("刷新"), RefreshPrinters);
            ButtonAt(destination, UiText.Get(UiText.IsEnglish ? "打印机中心短标题" : "打印机中心"), ShowPrinterCenter).Name = "showPrinterCenter";
            ButtonAt(destination, UiText.Get("打印历史"), () => PrintHistoryDialog.ShowFor(this)).Name = "showPrintHistory";
            ButtonAt(destination, UiText.Get("备份与诊断"), () => MaintenanceDialog.ShowFor(this, TemplateCatalog.Root,
                printers.SelectedItem as string)).Name = "showMaintenance";
            var quantity = new FlowLayoutPanel { AutoSize = true, WrapContents = false, BackColor = Theme.Surface, Margin = new Padding(8, 0, 0, 0) };
            quantity.Controls.Add(Caption(UiText.Get("数量")));
            quantity.Controls.Add(copies);
            quantity.Controls.Add(Caption(UiText.Get("份")));
            line.Controls.Add(destination, 0, 0);
            line.Controls.Add(quantity, 1, 0);
            var actions = new FlowLayoutPanel { AutoSize = true, WrapContents = false, BackColor = Theme.Surface, Margin = Padding.Empty };
            ButtonAt(actions, UiText.Get("导出…"), ExportTemplate);
            printButton = new ThemeButton(UiText.Get("打印"), ThemeButtonKind.Primary)
            {
                Width = 104, Height = ThemeButton.PrimaryHeight, Margin = new Padding(8, 0, 0, 0), TabIndex = 0
            };
            printButton.Click += delegate { Print(); };
            actions.Controls.Add(printButton);
            line.Controls.Add(actions, 2, 0);
            var chips = new FlowLayoutPanel { AutoSize = true, WrapContents = true, BackColor = Theme.Surface, Margin = new Padding(0, 6, 0, 0) };
            chips.Controls.Add(sizeChip);
            chips.Controls.Add(countChip);
            bar.Controls.Add(line, 0, 0);
            bar.Controls.Add(chips, 0, 1);
            sizeChip.Margin = new Padding(0, 0, 8, 0);
            countChip.Margin = Padding.Empty;
            return bar;
        }

        internal void StartGuide()
        {
            ShowGroup(DataSection);
            var input = OnboardingContent.Step(UiText.Get("填写标签内容"), fieldRows.Controls.Count == 0
                    ? UiText.Get("这个模板使用固定内容，无需录入业务字段。可直接核对右侧预览；需要修改文字或版式时进入图层或对象属性。")
                    : UiText.Get("在这里填写业务字段。可以填入示例值熟悉效果，也可以载入业务 JSON。修改业务内容后，请核对右侧预览。"),
                    () => new Control[] { fieldRows.Controls.Count == 0 ? (Control)dataState : fieldRows });
            input.Enter = () => ShowGroup(DataSection);
            OnboardingGuide.Start(FindForm(), "basic", new[] {
                input,
                OnboardingContent.Step(UiText.Get("核对标签预览"), UiText.Get("预览用于检查文字、条码和版式。可调整缩放或放大查看；提示中若有错误，先修正再继续。"),
                    () => new[] { OnboardingGuide.For(this, "genericCanvas") }),
                OnboardingContent.Step(UiText.Get("确认打印机和数量"), UiText.Get("打印前核对底部目标、纸型和数量，第一次建议试打一张。点击“打印”仍会执行原有检查；引导不会替你发单。随时可从文档中心重新查看指引。"),
                    () => new Control[] { printers, copies, printButton }) });
        }

        /// <summary>切换工作区：0 模板库 / 1 业务数据 / 2 版式编辑。切换不会重建字段，已填内容保留。</summary>
        private void ShowSection(int index)
        {
            if (sections == null || index < 0 || index >= sections.Length) return;
            for (int i = 0; i < sections.Length; i++) sections[i].Visible = i == index;
            sideNav.SelectQuiet(index == DesignSection ? 2 + designView : index);
        }

        /// <summary>设置独立打开，标签工作区和未保存内容保持原状。</summary>
        private void ShowGroup(int group)
        {
            switch (group)
            {
                case 0: ShowSection(0); break;
                case 1: ShowSection(DataSection); break;
                case 2: ShowSection(DesignSection); ShowDesign(0); break;
                case 5: ShowSection(DesignSection); ShowDesign(1); break;
                case 6: ShowSection(DesignSection); ShowDesign(2); break;
                case 3:
                    int previous = Array.FindIndex(sections, section => section.Visible);
                    try { StationInterfaceSettingsDialog.ShowFor(this); }
                    finally { sideNav.SelectQuiet(previous == DesignSection ? 2 + designView : previous < 0 ? DataSection : previous); }
                    break;
                case 4:
                    int remotePrevious = Array.FindIndex(sections, section => section.Visible);
                    try { RemotePrintDialog.ShowFor(this); }
                    finally { sideNav.SelectQuiet(remotePrevious == DesignSection ? 2 + designView : remotePrevious < 0 ? DataSection : remotePrevious); }
                    break;
            }
        }

        /// <summary>Left inspector tabs: 0 layers, 1 object properties, 2 paper.</summary>
        private void ShowDesign(int view)
        {
            if (view < 0 || view > 2) return;
            designView = view;
            if (objectCard != null) objectCard.Visible = view == 0;
            if (propertyCard != null) propertyCard.Visible = view == 1;
            if (paperCard != null) paperCard.Visible = view == 2;
            if (sections != null && sections[DesignSection].Visible) sideNav.SelectQuiet(2 + view);
        }

        /// <summary>逐个分区截图，供界面自检使用。首屏保持「业务数据」。</summary>
        internal void RunUiTest(string path)
        {
            Application.DoEvents();
            string full = Path.GetFullPath(path);
            string prefix = Path.Combine(Path.GetDirectoryName(full), Path.GetFileNameWithoutExtension(full));
            SaveShot(full);
            for (int i = 0; i < sections.Length; i++)
            {
                ShowGroup(i);
                Application.DoEvents();
                SaveShot(prefix + "_s" + i + ".png");
                if (i == DesignSection)
                {
                    ShowDesign(1);
                    Application.DoEvents();
                    SaveShot(prefix + "_s2-properties.png");
                    ShowDesign(2);
                    Application.DoEvents();
                    SaveShot(prefix + "_s2-paper.png");
                    ShowDesign(0);
                }
            }
            ShowGroup(1);
            Application.DoEvents();
        }

        private void SaveShot(string path)
        {
            using (Bitmap shot = new Bitmap(Math.Max(1, ClientSize.Width), Math.Max(1, ClientSize.Height)))
            {
                DrawToBitmap(shot, new Rectangle(0, 0, shot.Width, shot.Height));
                shot.Save(path, System.Drawing.Imaging.ImageFormat.Png);
            }
        }

        private static PropertyGrid Grid(string name) => new NumericPropertyGrid {
            Name = name, Dock = DockStyle.Fill, ToolbarVisible = false, HelpVisible = true,
            PropertySort = PropertySort.Categorized, HelpBackColor = Color.WhiteSmoke
        };
        private static FlowLayoutPanel Row() => new FlowLayoutPanel {
            AutoSize = true, Dock = DockStyle.Fill, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = true,
            Padding = new Padding(0, 2, 0, 2), BackColor = Theme.Surface
        };
        private static Label Caption(string text) => new Label { Text = text, AutoSize = true, Anchor = AnchorStyles.Left,
            ForeColor = Theme.TextSecondary, Margin = new Padding(6, 8, 4, 4) };
        private static Button ButtonAt(Control parent, string text, Action click, ThemeButtonKind kind = ThemeButtonKind.Secondary)
        {
            var button = new ThemeButton(text, kind) {
                Width = (int)Math.Ceiling(TextRenderer.MeasureText(text, Theme.Regular(9F)).Width * 96.0 / UiDpi.SystemDpi) + 24,
                Height = 32, Margin = new Padding(0, 0, 8, 0) };
            button.Click += delegate { click(); }; parent.Controls.Add(button);
            return button;
        }

        private static LabelSpec BlankTemplate()
        {
            var title = new GenericLabelObject {
                Id = "text1", Type = GenericObjectType.Text, Text = "标签标题", Printable = true,
                LeftMm = 3, TopMm = 2, FontSizePt = 9
            };
            return new LabelSpec { LabelWidthMm = 80, LabelHeightMm = 40, LabelsAcross = 1, ShowDate = false, FontFamilyName = "Microsoft YaHei",
                GenericLayout = new GenericLabelLayout { Name = UiText.Get("新建模板"), Objects = new[] { title } } };
        }
        internal void LoadModel(LabelSpec next, string nextPath)
        {
            if (next.GenericLayout == null) throw new InvalidDataException(UiText.Get("请在主界面打开此旧版专用模板。"));
            string error = next.Validate();
            if (error != null && !restoringDraft) throw new InvalidDataException(error);
            string libraryPath = nextPath == null ? null : TemplateCatalog.Resolve(TemplateCatalog.CodeFromPath(nextPath));
            deferPaperProbeUntilModel = false;
            CancelPaperProbe();
            spec = next.Clone(); selection.Clear(); inputStates.Clear();
            convertedSourcePath = null;
            path = libraryPath;
            // 换模板时先丢掉上一张预览，避免旧模板的画面挂在界面上被当成新模板。
            ClearPreview(UiText.Get("切换模板：") + spec.GenericLayout.Name);
            cachedCheck = null; cachedCheckKey = null;
            RefreshImportNotice();
            captureFirstDesign = false;
            if (spec.GenericLayout.ReferenceObjects == null || spec.GenericLayout.ReferenceObjects.Length == 0)
                spec.GenericLayout.ReferenceObjects = spec.GenericLayout.Objects.Select(o => o.Clone()).ToArray();
            values.Clear(); sampleInputs.Clear(); dirty = false; activeCell = 0; inputJobDate = DateTime.Today;
            if (spec.GenericLayout.LegacyFactoryCompatibility && !TypedFieldValues.HasTypedFields(spec.GenericLayout))
                foreach (var date in spec.GenericLayout.Objects.Where(o => o.FactoryRole == GenericFactoryRole.ProductionDate && !string.IsNullOrWhiteSpace(o.Field)))
                    values[date.Field] = DateTime.Today.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
            paper.SelectedObject = new PaperProperties(spec);
            // 勾选 = 使用驱动默认纸型 = 模板配置 UseProgramPaperSize=false。
            // 载入期间屏蔽 CheckedChanged，避免把「回显」当成用户改动。
            if (chkUseDriverPaper != null)
            {
                bool wasLoading = loading;
                loading = true;
                try { chkUseDriverPaper.Checked = !spec.UseProgramPaperSize; }
                finally { loading = wasLoading; }
            }
            // Loading a different document must not navigate away from the user's page.
            // 换模板时核实一次驱动纸型，之后的输入和重绘不再探测驱动。
            ProbePaper();
            RefreshObjects(0); BuildFields(); RenderPreview(); UpdateTitle();
            editHistory.Reset(spec);
            templateList.SetCurrentTemplate(path ?? convertedSourcePath);
            BeginGenericDraft();
        }

        internal void ShowTemplateLibrary() { ShowGroup(0); }

        internal Action<string, string> TemplateRenamed { get; set; }

        // A filename/metadata change is not a document reload. Keep values, edits and history.
        internal Action RetargetTemplateIdentity(string previousPath, string nextPath)
        {
            if (IsDisposed || Disposing) throw new ObjectDisposedException(nameof(GenericEditorPage));
            bool active = string.Equals(path, previousPath, StringComparison.OrdinalIgnoreCase);
            bool converted = string.Equals(convertedSourcePath, previousPath, StringComparison.OrdinalIgnoreCase);
            if (!active && !converted) return delegate { };
            string oldPath = path, oldSource = convertedSourcePath, oldName = spec.GenericLayout.Name;
            string[] historyNames = editHistory.CaptureDocumentNames();
            Action restore = delegate {
                path = oldPath; convertedSourcePath = oldSource; spec.GenericLayout.Name = oldName;
                editHistory.RestoreDocumentNames(historyNames);
                if (!IsDisposed && !Disposing) UpdateTitle();
            };
            try
            {
                if (active)
                {
                    path = nextPath;
                    spec.GenericLayout.Name = Path.GetFileNameWithoutExtension(nextPath);
                    editHistory.RetitleDocument(spec.GenericLayout.Name);
                }
                if (converted) convertedSourcePath = nextPath;
                UpdateTitle();
                return restore;
            }
            catch { restore(); throw; }
        }
        private void UpdateTitle()
        {
            string document = path != null ? Path.GetFileName(path) : convertedSourcePath != null
                ? Path.GetFileName(convertedSourcePath) + UiText.Get("（待另存 XML）") : UiText.Get("未命名模板");
            Text = UiText.Get("bearlp · 通用模板设计　") + spec.GenericLayout.Name + " · " + document + (dirty ? " *" : "");
            if (lblTemplateName != null)
                lblTemplateName.Text = spec.GenericLayout.Name + (dirty ? " *" : "");
            if (lblTemplateMeta != null)
                lblTemplateMeta.Text = UiText.Get("通用模板 · ") + document +
                    string.Format(UiText.Get("　·　模板尺寸 {0:0.##} × {1:0.##} mm · {2} dpi"), spec.PageWidthMm, spec.LabelHeightMm, spec.PreviewDpi) +
                    (spec.LabelsAcross > 1 ? UiText.Get("　·　横向 ") + spec.LabelsAcross + UiText.Get(" 拼") : "");
            UpdateDataState();
            RefreshTargetSummary();
        }

        /// <summary>数据来源状态：已录入 / 部分录入 / 示例值。来源提示不限制输出。</summary>
        private void UpdateDataState()
        {
            if (dataState == null || spec == null || spec.GenericLayout == null) return;
            string[] names = spec.GenericLayout.FieldNames().ToArray();
            int samples = names.Count(name => sampleInputs.Contains(name));
            int filled = names.Count(name => { string value; return values.TryGetValue(name, out value) && !string.IsNullOrWhiteSpace(value); });
            if (names.Length == 0) dataState.Show(UiText.Get("模板没有业务字段"), ThemeTone.Neutral);
            else if (samples > 0) dataState.Show(string.Format(UiText.Get("示例值 × {0} 字段 · 将按当前值输出"), samples), ThemeTone.Info);
            else if (filled >= names.Length) dataState.Show(string.Format(UiText.Get("业务数据已录入 · {0} 个字段"), names.Length), ThemeTone.Success);
            else if (filled == 0) dataState.Show(string.Format(UiText.Get("未录入 · 预览使用示例值（{0} 字段）"), names.Length), ThemeTone.Info);
            else dataState.Show(string.Format(UiText.Get("已填 {0} / {1} 字段 · 空字段预览用示例值"), filled, names.Length), ThemeTone.Info);
        }

        /// <summary>
        /// 纸型与数量摘要：已核实的驱动纸型标「驱动纸型」，否则标「模板尺寸」。
        /// 只在换打印机、换模板、点刷新或打印前核实驱动，输入和重绘不反复探测。
        /// </summary>
        private void RefreshTargetSummary()
        {
            if (sizeChip == null || spec == null) return;
            if (paperProbePending && pendingPaperKey != CheckKey()) CancelPaperProbe();
            string queue = printers.SelectedItem as string;
            if (printers.Items.Count == 0)
            {
                sizeChip.Show(UiText.Get("无可选打印机 · 点「刷新」重新检测"), ThemeTone.Danger);
            }
            else if (CachedCheckMatches() && cachedCheck.DriverReported && cachedCheck.PaperWidthMm > 0)
            {
                string adapt = cachedCheck.Adaptive
                    ? (cachedCheck.Shrunk ? UiText.Get("　·　等比 ") + cachedCheck.ScaleText : UiText.Get("　·　原尺寸"))
                    : "";
                sizeChip.Show(string.Format(UiText.Get("驱动纸型 {0:0.#} × {1:0.#} mm"), cachedCheck.PaperWidthMm, cachedCheck.PaperHeightMm) +
                    (string.IsNullOrEmpty(cachedCheck.PaperName) ? "" : "　" + cachedCheck.PaperName) + adapt,
                    cachedCheck.Blocked ? ThemeTone.Danger : cachedCheck.PaperMatched ? ThemeTone.Success : ThemeTone.Warning);
            }
            else
            {
                sizeChip.Show(string.Format(UiText.Get("模板尺寸 {0:0.##} × {1:0.##} mm · {2}"), spec.PageWidthMm, spec.LabelHeightMm,
                    paperProbePending ? UiText.Get("正在核实驱动纸型") : UiText.Get("驱动纸型未核实")),
                    paperProbeError == null ? ThemeTone.Neutral : ThemeTone.Warning);
            }
            targetTip.SetToolTip(sizeChip, paperProbeError);
            int count = (int)copies.Value;
            countChip.Show(spec.RepeatAcross
                ? string.Format(UiText.Get("数量 {0} 份 · 每份一整版"), count)
                : spec.LabelsAcross > 1
                    ? string.Format(UiText.Get("数量 {0} 张 · 横向 {1} 拼"), count, spec.LabelsAcross)
                    : string.Format(UiText.Get("数量 {0} 张"), count), ThemeTone.Neutral);
            if (printButton != null) printButton.Enabled = printers.Items.Count > 0;
            targetTip.SetToolTip(printers, string.IsNullOrEmpty(queue) ? UiText.Get("没有可用的 Windows 打印机队列") : queue);
        }

        private string CheckKey()
        {
            return (printers.SelectedItem as string ?? "") + "|" + spec.PageWidthMm.ToString("F3") + "|" +
                spec.LabelHeightMm.ToString("F3") + "|" + spec.PrintRotationDegrees + "|" + spec.UseProgramPaperSize;
        }

        private bool CachedCheckMatches()
        {
            return cachedCheck != null && spec != null && cachedCheckKey == CheckKey();
        }

        /// <summary>核实驱动纸型：换打印机、换模板、点刷新时各做一次。</summary>
        private void ProbePaper()
        {
            if (spec == null || deferPaperProbeUntilModel) return;
            string queue = printers.SelectedItem as string;
            if (string.IsNullOrEmpty(queue)) { CancelPaperProbe(); cachedCheck = null; cachedCheckKey = null; return; }
            if (CachedCheckMatches()) return;
            string key = CheckKey();
            if (paperProbePending && pendingPaperKey == key) return;
            try
            {
                // Driver calls can take seconds. The preview is independent of this summary;
                // formal printing still runs its fresh synchronous preflight in Print().
                LabelSpec snapshot = spec.Clone();
                paperProbePending = true; pendingPaperKey = key; paperProbeError = null;
                paperProbe.Request(snapshot, queue, (int)copies.Value);
            }
            catch (Exception ex)
            {
                cachedCheck = null; cachedCheckKey = null;
                paperProbePending = false; pendingPaperKey = null; paperProbeError = UiText.Get(ex.Message);
            }
        }

        private void CancelPaperProbe()
        {
            paperProbe.Cancel();
            paperProbePending = false; pendingPaperKey = null; paperProbeError = null;
        }

        private void PaperProbeCompleted(DriverCheck result, Exception error)
        {
            if (IsDisposed || Disposing || !paperProbePending) return;
            if (pendingPaperKey != CheckKey()) { CancelPaperProbe(); RefreshTargetSummary(); return; }
            paperProbePending = false;
            cachedCheck = result; cachedCheckKey = error == null ? pendingPaperKey : null;
            pendingPaperKey = null; paperProbeError = error?.Message;
            // Preserve the latest print/submit receipt; the async result owns only the size summary.
            RefreshTargetSummary();
        }

        private void OnPrinterChanged()
        {
            if (loading) return;
            CancelPaperProbe();
            cachedCheck = null; cachedCheckKey = null;
            ProbePaper();
            RefreshTargetSummary();
        }

        /// <summary>
        /// 「使用驱动默认纸型」改动：写回模板配置，作废预检缓存并按新纸型重新核实驱动。
        /// 勾选 = UseProgramPaperSize=false。
        /// </summary>
        private void OnUseDriverPaperChanged(object sender, EventArgs e)
        {
            if (loading || spec == null || chkUseDriverPaper == null) return;
            spec.UseProgramPaperSize = !chkUseDriverPaper.Checked;
            cachedCheck = null; cachedCheckKey = null;
            ProbePaper();
            UpdateModel(false);
            Notice(spec.UseProgramPaperSize
                ? UiText.Get("已改为按模板尺寸请求纸型：原尺寸打印。")
                : UiText.Get("已改为使用驱动默认纸型：整版放不下时等比缩小。"), ThemeTone.Info);
        }
        private void RefreshObjects(int select)
        {
            loading = true;
            try {
                objects.Items.Clear();
                foreach (var item in spec.GenericLayout.Objects)
                    objects.Items.Add((item.Printable ? "" : UiText.Get("[不打印] ")) + (item.Locked ? "🔒 " : "") + item.Id + "  ·  " + item.Type + (string.IsNullOrEmpty(item.Field) ? "" : "  ·  " + item.Field));
                objects.SelectedIndex = Math.Min(Math.Max(0, select), objects.Items.Count - 1);
            }
            finally { loading = false; }
            if (spec != null) selection.IntersectWith(spec.GenericLayout.Objects.Select(o => o.Id));
            RefreshLayerRows();
            ShowSelection();
        }
        private GenericLabelObject Selected => objects.SelectedIndex < 0 ? null : spec.GenericLayout.Objects[objects.SelectedIndex];
        private void ShowSelection()
        {
            if (Selected == null) properties.SelectedObject = null;
            else if (Selected.Type == GenericObjectType.Text && Selected.WrapText) properties.SelectedObject = new WrappedTextProperties(Selected);
            else if (Selected.FactoryRole == GenericFactoryRole.ProductionDate) properties.SelectedObject = new FactoryDateProperties(Selected);
            else if (Selected.FactoryRole == GenericFactoryRole.Hri) properties.SelectedObject = new FactoryHriProperties(Selected);
            else if (Selected.FactoryRole == GenericFactoryRole.PartNumber || Selected.FactoryRole == GenericFactoryRole.WorkOrder) properties.SelectedObject = new FactoryTextProperties(Selected);
            else if (Selected.FactoryRole == GenericFactoryRole.Barcode) properties.SelectedObject = new FactoryBarcodeProperties(Selected);
            else if (Selected.Type == GenericObjectType.Text) properties.SelectedObject = new TextProperties(Selected);
            else if (Selected.Type == GenericObjectType.Ean13) properties.SelectedObject = new Ean13Properties(Selected);
            else if (ExtendedBarcodeSupport.IsExtended(Selected.Type)) properties.SelectedObject = Selected.IsLinearBarcode ? (object)new ExtendedBarcodeProperties(Selected) : new ContentProperties(Selected);
            else if (Selected.IsLinearBarcode) properties.SelectedObject = new BarcodeProperties(Selected);
            else if (Selected.Type == GenericObjectType.QrCode) properties.SelectedObject = new QrProperties(Selected);
            else if (Selected.Type == GenericObjectType.Image) properties.SelectedObject = new ImageProperties(Selected);
            else if (Selected.Type == GenericObjectType.Rectangle || Selected.Type == GenericObjectType.Ellipse) properties.SelectedObject = new RectangleProperties(Selected);
            else if (Selected.Type == GenericObjectType.VerticalLine || Selected.Type == GenericObjectType.HorizontalLine) properties.SelectedObject = new LineProperties(Selected);
            else properties.SelectedObject = new ObjectProperties(Selected);
            SyncLayerSelection();
            UpdateReadout(); canvas.Invalidate();
        }
        private void UpdateReadout()
        {
            var item = Selected;
            if (item == null) { report.Text = UiText.Get("未选择对象"); return; }
            var baseline = spec.GenericLayout.ReferenceObjects?.FirstOrDefault(b => b != null && b.Id == item.Id);
            report.Text = string.Format(UiText.Get("{0}　当前左/上 {1:0.####} / {2:0.####} mm　{3}"), item.Id, item.LeftMm, item.TopMm,
                baseline == null ? UiText.Get("新对象") : string.Format(UiText.Get("原稿 {0:0.####} / {1:0.####} mm　偏差 {2:+0.####;-0.####;0} / {3:+0.####;-0.####;0} mm"),
                    baseline.LeftMm, baseline.TopMm, item.LeftMm - baseline.LeftMm, item.TopMm - baseline.TopMm));
        }
        /// <summary>
        /// 常见字段的中文名。只为显示：底层 JSON 键、导入和保存都用原字段名，
        /// 未收录的字段一律沿用原字段名。
        /// </summary>
        internal static string FieldCaption(string name)
        {
            if (string.IsNullOrEmpty(name)) return "";
            switch (name.Trim().ToLowerInvariant())
            {
                case "productname": return UiText.Get("商品名称");
                case "productmodel": return UiText.Get("产品型号");
                case "snwebsitenumber": return UiText.Get("售后二维码链接");
                case "productgrossweight": return UiText.Get("毛重");
                case "productcolor": return UiText.Get("颜色");
                case "productiondate": return UiText.Get("生产日期");
                case "customercode": return UiText.Get("客户编码");
                case "snlabel": return UiText.Get("SN 标签");
                case "skulabel": return UiText.Get("SKU 标签");
                case "ean13": return "EAN-13";
                case "code": return UiText.Get("条码内容");
                case "partno": return UiText.Get("料号");
                case "mono": return UiText.Get("MO 号");
                case "qrcontent": return UiText.Get("二维码内容");
                case "customersku": return "SKU";
                case "sku": return "SKU";
                case "sn": return "SN";
                case "batchno": return UiText.Get("批次");
                case "lotno": return UiText.Get("批号");
                case "quantity": return UiText.Get("数量");
                case "weight": return UiText.Get("重量");
                case "supplier": return UiText.Get("供应商");
                case "material": return UiText.Get("物料");
                case "date": return UiText.Get("日期");
                case "remark": return UiText.Get("备注");
                default: return name;
            }
        }

        private DateTime inputJobDate = DateTime.Today;
        private void BuildFields()
        {
            fieldRows.SuspendLayout();
            try {
                while (fieldRows.Controls.Count > 0) fieldRows.Controls[0].Dispose();
                fieldRows.RowStyles.Clear(); fieldRows.RowCount = 0;
                foreach (var name in spec.GenericLayout.FieldNames()) {
                    string value;
                    bool supplied = values.TryGetValue(name, out value);
                    var definition = spec.GenericLayout.Fields.FirstOrDefault(f => f.Key == name);
                    if (!supplied && definition != null && definition.DefaultSource != FieldDefaultSource.None) {
                        value = TypedFieldValues.ResolveValue(definition, null, false, inputJobDate); values[name] = value;
                    }
                    var input = TypedFieldInput.Create(definition ?? new TemplateFieldDefinition { Key = name }, value ?? "", next => {
                        values[name] = next;
                        sampleInputs.Remove(name);
                        UpdateDataState();
                        if (!loading) RenderPreview();
                    });
                    input.Dock = DockStyle.Fill; input.Name = "field_" + name; input.Margin = new Padding(0, 4, 0, 4);
                    int row = fieldRows.RowCount++;
                    // 中文名只用于显示；对应关系放在工具提示里，方便核对 JSON 键。
                    string captionText = string.IsNullOrWhiteSpace(definition?.DisplayName) ? FieldCaption(name) : definition.DisplayName;
                    var caption = new Label {
                        Text = captionText, AutoSize = true, ForeColor = Theme.TextSecondary,
                        Margin = new Padding(0, 10, 8, 4), BackColor = Theme.Surface
                    };
                    fieldTips.SetToolTip(caption, captionText == name ? UiText.Get("字段键：") + name : UiText.Get("字段键：") + name + UiText.Get("（显示名：") + captionText + "）");
                    fieldTips.SetToolTip(input, UiText.Get("字段键：") + name + " " + definition?.Hint);
                    fieldRows.Controls.Add(caption, 0, row); fieldRows.Controls.Add(input, 1, row);
                }
                if ((spec.GenericLayout.Rules?.Length ?? 0) > 0) {
                    int row = fieldRows.RowCount++;
                    var computed = new Label { Name = "computedFieldsHint", AutoSize = true, MaximumSize = new Size(320, 0),
                        Text = UiText.Get("自动计算：") + string.Join("、", spec.GenericLayout.Rules.Select(r => r.TargetField)) + UiText.Get("。输入来源字段后，预览和打印自动生成；可在业务规则中试算。"), Margin = new Padding(0, 8, 0, 4) };
                    fieldRows.Controls.Add(computed, 0, row); fieldRows.SetColumnSpan(computed, 2);
                }
            } finally { fieldRows.ResumeLayout(); Theme.Apply(fieldRows); }
            UpdateDataState();
        }
        private void FillSamples()
        {
            sampleInputs.Clear();
            foreach (string name in spec.GenericLayout.FieldNames())
            {
                values[name] = spec.GenericLayout.SampleFor(name);
                sampleInputs.Add(name);
            }
            BuildFields(); RenderPreview();
        }
        private void OpenBusinessData()
        {
            using (var dialog = new OpenFileDialog { Filter = UiText.Get("业务数据 (*.json)|*.json"), RestoreDirectory = true }) {
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                try { LoadBusinessDataFile(dialog.FileName); }
                catch (Exception ex) { ErrorBox(ex); }
            }
        }
        private void OpenBatchPrint()
        {
            try {
                BatchPrintDialog.ShowFor(this, spec.Clone(), path == null ? spec.GenericLayout.Name : Path.GetFileNameWithoutExtension(path),
                    printers.SelectedItem as string);
            } catch (Exception ex) { ErrorBox(ex); }
        }
        internal void ShowPrinterCenter()
        {
            try { PrinterCenterDialog.ShowFor(this, spec.Clone(), printers.SelectedItem as string); }
            catch (Exception ex) { ErrorBox(ex); }
        }
        private void LoadBusinessDataFile(string filename)
        {
            var next = Program.ReadFields(filename, spec.GenericLayout);
            ShowPreview(new LabelData { Fields = next }, false);
            values = next.Where(pair => !(spec.GenericLayout.Rules ?? new BusinessFieldRule[0]).Any(r => r.TargetField == pair.Key)).ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);
            sampleInputs.Clear();
            BuildFields(); UpdateReadout();
            Notice(UiText.Get("已载入业务数据：") + Path.GetFileName(filename) + UiText.Get("（按原字段键匹配）"), ThemeTone.Info);
        }

        private LabelData Data(bool allowSample, out bool usedSample)
        {
            usedSample = false;
            var data = new LabelData { JobDate = inputJobDate };
            bool factoryReady = spec.GenericLayout.LegacyFactoryCompatibility && spec.GenericLayout.FieldNames().All(name => {
                var definition = spec.GenericLayout.Fields.FirstOrDefault(f => f.Key == name);
                string entered;
                return definition?.Required == false || (values.TryGetValue(name, out entered) && !string.IsNullOrWhiteSpace(entered));
            });
            foreach (var name in spec.GenericLayout.FieldNames()) {
                string value;
                bool entered = values.TryGetValue(name, out value);
                var definition = spec.GenericLayout.Fields.FirstOrDefault(f => f.Key == name);
                bool blankFactoryOptional = spec.GenericLayout.LegacyFactoryCompatibility && definition?.Required == false && (entered || factoryReady);
                bool typed = definition != null && TypedFieldValues.IsConfigured(definition);
                if (allowSample && string.IsNullOrWhiteSpace(value) && !blankFactoryOptional && (!typed || !entered)) {
                    value = spec.GenericLayout.SampleFor(name);
                    if (data.PreviewSampleFields == null) data.PreviewSampleFields = new HashSet<string>(StringComparer.Ordinal);
                    data.PreviewSampleFields.Add(name);
                    usedSample = true;
                }
                else if (allowSample && sampleInputs.Contains(name)) usedSample = true;
                if (value != null) data.Fields[name] = value;
            }
            spec.GenericLayout.ValidateData(data);
            return TypedFieldValues.HasTypedFields(spec.GenericLayout) ? TemplateBusinessRules.ResolveData(spec.GenericLayout, data) : data;
        }
        private List<LabelData> FirstPage(LabelData data) => PrintService.BuildPages(spec,
            PrintService.BuildBatch(data, Math.Min((int)copies.Value, Math.Max(1,spec.LabelsAcross)), 0))[0];
        private void RenderPreview()
        {
            if (spec == null) return;
            EnsureRotatedBounds();
            try {
                var data = Data(true, out bool sample);
                ShowPreview(data, sample);
            } catch (Exception ex) {
                // 不要清空预览：保留上一张可用图，同时说明这次为什么没重绘。
                if (preview != null) SetPreviewPlaceholder(UiText.Get("上一张预览 · 本次重绘失败：") + UiText.Get(ex.Message), ThemeTone.Warning);
                else SetPreviewPlaceholder(UiText.Get("渲染失败：") + UiText.Get(ex.Message), ThemeTone.Danger);
            }
            UpdateReadout();
            UpdatePreviewMeta();
            RefreshTargetSummary();
        }

        /// <summary>预览画面状态：示例来源、渲染警告、上一张预览都在图下同一条状态里说明。</summary>
        private void SetPreviewPlaceholder(string text, ThemeTone tone)
        {
            if (previewState != null) previewState.Show(text, tone);
        }

        private void SetSubmitStatus(string text, ThemeTone tone)
        {
            if (submitState != null) submitState.Show(text, tone);
        }

        private void UpdatePreviewMeta()
        {
            if (lblPreviewMeta == null || spec == null) return;
            lblPreviewMeta.Text = (fitToWindow ? UiText.Get("适应窗口") : string.Format(UiText.Get("{0}% 缩放"), (int)Math.Round(previewScale * 100)))
                + string.Format("　·　{0:0.##} × {1:0.##} mm", spec.PageWidthMm, spec.LabelHeightMm)
                + (preview == null ? "" : string.Format("　·　{0} × {1} px", preview.Width, preview.Height));
        }

        /// <summary>清掉上一张预览图：切换模板或重绘失败重来时调用，避免旧画面被误认成新模板。</summary>
        private void ClearPreview(string reason)
        {
            var previous = preview;
            preview = null; page = null; dragging = false; dragOffset = Point.Empty;
            if (previous != null) previous.Dispose();
            canvas.Dock = DockStyle.Fill;
            canvas.Size = new Size(1, 1);
            canvas.Invalidate();
            zoomBar.SetReadout("—");
            zoomBar.SetOpenEnabled(false);
            SetPreviewPlaceholder(reason, ThemeTone.Neutral);
            UpdatePreviewMeta();
        }

        /// <summary>放大查看：把当前预览位图复制到可滚动的大图窗口，Esc 关闭后焦点回到按钮。</summary>
        private void OpenZoomWindow()
        {
            if (preview == null || spec == null)
            {
                SetPreviewPlaceholder(UiText.Get("没有可放大的预览图，请先生成预览"), ThemeTone.Neutral);
                return;
            }
            string subtitle = string.Format("{0:0.##} × {1:0.##} mm · {2} dpi", spec.PageWidthMm, spec.LabelHeightMm, spec.PreviewDpi);
            ThemeZoomWindow.Open(this, preview, subtitle, zoomBar.OpenButton);
        }

        /// <summary>
        /// 旋转 90/270 度要求对象有明确的宽高。文字对象默认高度为 0（按内容自动排），
        /// 直接旋转会触发校验失败并把预览清空；这里按上一张渲染出的实际外框补上宽高。
        /// </summary>
        private void EnsureRotatedBounds()
        {
            if (spec == null || spec.GenericLayout == null || spec.GenericLayout.Objects == null) return;
            var objects = spec.GenericLayout.Objects;
            RectangleF[] bounds = page != null && page.Cells.Count > 0 ? page.Cells[0].ObjectBounds : null;
            bool repaired = false;
            for (int i = 0; i < objects.Length; i++)
            {
                var item = objects[i];
                if (item == null) continue;
                if (item.RotationDegrees != 90 && item.RotationDegrees != 270) continue;
                bool hasWidth = item.WidthMm > 0, hasHeight = item.HeightMm > 0;
                if (hasWidth && hasHeight) continue;
                double width = 0, height = 0;
                if (bounds != null && i < bounds.Length && !bounds[i].IsEmpty)
                {
                    width = bounds[i].Width * 25.4 / spec.PreviewDpi;
                    height = bounds[i].Height * 25.4 / spec.PreviewDpi;
                }
                if (!hasWidth) { item.WidthMm = Math.Round(width > 0 ? width : 10.0, 3); repaired = true; }
                if (!hasHeight) { item.HeightMm = Math.Round(height > 0 ? height : (item.WidthMm > 0 ? item.WidthMm : 10.0), 3); repaired = true; }
                // 旋转会把宽/高对调；物体靠近纸边时按旋转后的外框把位置收进纸内，
                // 否则渲染会以「实际输出超出纸面」中止，看起来就像旋转后没反应。
                if (bounds != null && i < bounds.Length && !bounds[i].IsEmpty)
                {
                    double inkWidth = bounds[i].Width * 25.4 / spec.PreviewDpi;
                    double inkHeight = bounds[i].Height * 25.4 / spec.PreviewDpi;
                    double rotatedWidth = inkHeight, rotatedHeight = inkWidth;
                    double centerX = item.LeftMm + spec.OffsetXMm + item.WidthMm / 2.0;
                    double centerY = item.TopMm + spec.OffsetYMm + item.HeightMm / 2.0;
                    double minX = rotatedWidth / 2.0, maxX = spec.PageWidthMm - rotatedWidth / 2.0;
                    double minY = rotatedHeight / 2.0, maxY = spec.LabelHeightMm - rotatedHeight / 2.0;
                    if (maxX < minX) { minX = maxX = spec.PageWidthMm / 2.0; }
                    if (maxY < minY) { minY = maxY = spec.LabelHeightMm / 2.0; }
                    double newCenterX = Math.Max(minX, Math.Min(maxX, centerX));
                    double newCenterY = Math.Max(minY, Math.Min(maxY, centerY));
                    item.LeftMm = Math.Round(Math.Max(0, Math.Min(spec.LabelWidthMm - item.WidthMm,
                        newCenterX - spec.OffsetXMm - item.WidthMm / 2.0)), 3);
                    item.TopMm = Math.Round(Math.Max(0, Math.Min(spec.LabelHeightMm - item.HeightMm,
                        newCenterY - spec.OffsetYMm - item.HeightMm / 2.0)), 3);
                }
            }
            if (repaired)
            {
                properties.Refresh();
                dirty = true;
                UpdateTitle();
            }
        }
        private void ShowPreview(LabelData data, bool sample)
        {
            var bitmap = LabelRenderer.RenderPageBitmap(spec, FirstPage(data), spec.PreviewDpi, out var renderedPage, true);
            ReplacePreview(bitmap, renderedPage);
            string note = renderedPage.Cells.Select(cell => cell.Note).FirstOrDefault(n => !string.IsNullOrEmpty(n));
            string size = string.Format("{0:0.##} × {1:0.##} mm · {2} dpi", spec.PageWidthMm, spec.LabelHeightMm, spec.PreviewDpi);
            if (note != null) SetPreviewPlaceholder(UiText.Get("渲染警告 · ") + note + (sample ? UiText.Get(" · 示例预览") : ""), ThemeTone.Warning);
            else if (sample) SetPreviewPlaceholder(UiText.Get("示例预览 · ") + size + UiText.Get(" · 已填字段可直接打印或导出"), ThemeTone.Info);
            else SetPreviewPlaceholder(UiText.Get("预览就绪 · ") + size, ThemeTone.Success);
            UpdatePreviewMeta();
        }
        private void ReplacePreview(Bitmap bitmap, LabelRenderer.PageInfo info)
        {
            var previous = preview; preview = bitmap; page = info;
            if (info != null) activeCell = Math.Min(activeCell, info.Cells.Count - 1);
            zoomBar.SetOpenEnabled(true);
            ApplyZoom();
            previous?.Dispose(); canvas.Invalidate();
        }
        /// <summary>预览自适应窗口；手动缩放时按比例放大缩小并可滚动。</summary>
        private void ApplyZoom()
        {
            if (preview == null) { zoomBar.SetReadout("—"); zoomBar.SetOpenEnabled(false); UpdatePreviewMeta(); return; }
            int viewWidth = Math.Max(40, viewport.ClientSize.Width - 2);
            int viewHeight = Math.Max(40, viewport.ClientSize.Height - 2);
            double scale = fitToWindow
                ? Math.Min((double)viewWidth / preview.Width, (double)viewHeight / preview.Height)
                : previewScale;
            scale = Math.Max(MinZoom, Math.Min(MaxZoom, scale));
            previewScale = scale;
            int width = Math.Max(1, (int)Math.Round(preview.Width * scale));
            int height = Math.Max(1, (int)Math.Round(preview.Height * scale));
            canvas.Dock = DockStyle.None;
            canvas.Size = new Size(width, height);
            canvas.Location = new Point(Math.Max(0, (viewWidth - width) / 2), Math.Max(0, (viewHeight - height) / 2));
            viewport.AutoScroll = width > viewWidth || height > viewHeight;
            zoomBar.SetReadout((int)Math.Round(scale * 100) + "%");
            zoomBar.SetOpenEnabled(true);
            canvas.Invalidate();
            UpdatePreviewMeta();
        }

        private void ZoomBy(double factor)
        {
            fitToWindow = false;
            previewScale = Math.Max(MinZoom, Math.Min(MaxZoom, previewScale * factor));
            ApplyZoom();
        }

        private void ZoomWheel(object sender, MouseEventArgs e)
        {
            if ((ModifierKeys & Keys.Control) == Keys.None) return;
            ZoomBy(e.Delta > 0 ? 1.25 : 0.8);
        }
        private void Notice(string text, bool error = false)
        {
            SetSubmitStatus(text, error ? ThemeTone.Danger : ThemeTone.Success);
        }

        private void Notice(string text, ThemeTone tone)
        {
            SetSubmitStatus(text, tone);
        }
        private void UpdateModel(bool fieldsChanged)
        {
            dirty = true;
            if (fieldsChanged && Selected?.IsLinearBarcode == true)
            {
                var bar = Selected;
                foreach (var caption in spec.GenericLayout.Objects.Where(o => o.BarcodeCaptionFor == bar.Id))
                {
                    caption.Field = bar.Field;
                    caption.Text = bar.Text;
                    caption.Sample = bar.Sample;
                }
            }
            editHistory.Record(spec);
            RefreshImportNotice();
            if (fieldsChanged) { RefreshObjects(objects.SelectedIndex); BuildFields(); }
            RenderPreview(); UpdateTitle();
        }
        private void RefreshImportNotice()
        {
            var items = spec.GenericLayout.Objects;
            importNotice.Visible = items.Any(o => !string.IsNullOrEmpty(o.BarcodeCaptionFor) &&
                items.Any(bar => bar.Id == o.BarcodeCaptionFor && bar.Type == GenericObjectType.Code128));
            importNotice.Text = UiText.Get(spec.GenericLayout.CaptionReport()) + " " + UiText.Get(BtwImporter.CalibrationNote);
        }
        private void AddObject(GenericObjectType type)
        {
            string id = UniqueId(type.ToString().ToLowerInvariant());
            bool shape = type == GenericObjectType.Rectangle || type == GenericObjectType.Ellipse ||
                type == GenericObjectType.VerticalLine || type == GenericObjectType.HorizontalLine;
            var obj = new GenericLabelObject {
                Id = id, Type = type, LeftMm = 3, TopMm = 3, FontSizePt = spec.LabelWidthMm < 20 ? 6 : 8,
                AutoCompressText = type == GenericObjectType.Text,
                Text = type == GenericObjectType.Text ? "文字" : "",
                Field = shape || type == GenericObjectType.Text ? "" : id,
                Sample = type == GenericObjectType.Ean13 ? Ean13.DefaultSample : ExtendedBarcodeSupport.IsExtended(type) ? ExtendedBarcode.SampleFor(ExtendedBarcodeSupport.Kind(type)) : "DEMO001",
                WidthMm = Math.Max(1, Math.Min(spec.LabelWidthMm - 6, type == GenericObjectType.QrCode || type == GenericObjectType.DataMatrix || type == GenericObjectType.Gs1DataMatrix ? 14 : ExtendedBarcodeSupport.IsExtended(type) ? 60 : 30)),
                HeightMm = Math.Min(spec.LabelHeightMm - 6, type == GenericObjectType.QrCode || type == GenericObjectType.DataMatrix || type == GenericObjectType.Gs1DataMatrix ? 14 : 8),
                WrapText = addingWrappedText,
                ShowEan13Caption = type == GenericObjectType.Ean13
            };
            if (type == GenericObjectType.VerticalLine) obj.WidthMm = 0.3;
            if (obj.IsMatrixBarcode) obj.WidthMm = obj.HeightMm = Math.Min(obj.WidthMm, obj.HeightMm);
            if (type == GenericObjectType.HorizontalLine) obj.HeightMm = 0.3;
            var previous = spec.GenericLayout.Objects;
            spec.GenericLayout.Objects = previous.Concat(new[] { obj }).ToArray();
            if (!PlaceNewObject(obj)) {
                spec.GenericLayout.Objects = previous;
                Notice(UiText.Get("没有找到能容纳新对象的空位。请先扩大标签或移动已有对象。"), true);
                return;
            }
            RefreshObjects(spec.GenericLayout.Objects.Length - 1); UpdateModel(true);
        }
        private bool PlaceNewObject(GenericLabelObject candidate)
        {
            var xs = new SortedSet<double> { candidate.Type == GenericObjectType.Code128 ? 5 : 3 };
            var ys = new SortedSet<double> { candidate.Type == GenericObjectType.QrCode ? 3 : 2 };
            var boxes = page?.Cells.FirstOrDefault()?.ObjectBounds;
            if (boxes != null) foreach (var box in boxes) {
                if (box.IsEmpty) continue;
                xs.Add(box.Right * 25.4 / spec.PreviewDpi - spec.OffsetXMm + 3);
                ys.Add(box.Bottom * 25.4 / spec.PreviewDpi - spec.OffsetYMm + 3);
            }
            foreach (var y in ys) foreach (var x in xs) {
                if (x + candidate.WidthMm > spec.LabelWidthMm || y + candidate.HeightMm > spec.LabelHeightMm) continue;
                candidate.LeftMm = x; candidate.TopMm = y;
                try {
                    var data = Data(true, out _);
                    using (LabelRenderer.RenderPageBitmap(spec, FirstPage(data), spec.PreviewDpi, out var trial)) {
                        var all = trial.Cells[0].ObjectBounds;
                        var added = all[all.Length - 1];
                        if (all.Take(all.Length - 1).Select((b, i) => new { Bounds = b, Object = spec.GenericLayout.Objects[i] }).Any(b => !b.Bounds.IsEmpty && !b.Object.IsShape && !candidate.IsShape && b.Bounds.IntersectsWith(added))) continue;
                    }
                    return true;
                }
                catch (ArgumentException) {}
                catch (InvalidOperationException) {}
            }
            return false;
        }
        private void DeleteObject()
        {
            var ids = new HashSet<string>(SelectedItems().Where(o => !o.Locked).Select(o => o.Id));
            if (ids.Count == 0) return;
            spec.GenericLayout.Objects = spec.GenericLayout.Objects.Where(o => !ids.Contains(o.Id) && !ids.Contains(o.BarcodeCaptionFor ?? "")).ToArray();
            foreach (var item in spec.GenericLayout.Objects)
                if (ids.Contains(item.FitTo ?? "")) item.FitTo = null;
            selection.Clear(); RefreshObjects(0); UpdateModel(true);
        }
        private void RestoreGeometry()
        {
            var obj = Selected;
            if (obj == null) return;
            if (obj.Locked) { Notice(UiText.Get("请先解锁对象。"), true); return; }
            var old = spec.GenericLayout.ReferenceObjects.FirstOrDefault(o => o != null && o.Id == obj.Id);
            if (old == null) { Notice(UiText.Get("这个对象是在当前设计中新增的，没有原稿坐标。")); return; }
            obj.LeftMm = old.LeftMm; obj.TopMm = old.TopMm; obj.WidthMm = old.WidthMm; obj.HeightMm = old.HeightMm;
            obj.FontFamily = old.FontFamily; obj.FontSizePt = old.FontSizePt; obj.Bold = old.Bold;
            obj.TextThickenDots = old.TextThickenDots; obj.TextScaleX = old.TextScaleX; obj.TextScaleY = old.TextScaleY;
            obj.AutoCompressText = old.AutoCompressText;
            obj.TextAlign = old.TextAlign; obj.TextVerticalAlign = old.TextVerticalAlign; obj.RotationDegrees = old.RotationDegrees;
            obj.LetterSpacingPt = old.LetterSpacingPt; obj.Baseline = old.Baseline; obj.QrMode = old.QrMode;
            obj.WholeModuleWidth = old.WholeModuleWidth;
            obj.FactoryOriginLeftMm = old.FactoryOriginLeftMm;
            obj.FactoryAnchorId = old.FactoryAnchorId;
            obj.FactoryDateAlign = old.FactoryDateAlign;
            obj.FactoryDateGapMm = old.FactoryDateGapMm;
            obj.FactoryDateFormat = old.FactoryDateFormat;
            obj.FactoryBarWidthDots = old.FactoryBarWidthDots;
            obj.FactoryQuietZoneModules = old.FactoryQuietZoneModules;
            obj.FactoryLongCodeFallback = old.FactoryLongCodeFallback;
            properties.Refresh(); UpdateModel(false);
        }
        internal bool CanDiscard()
        {
            if (!dirty) return true;
            var choice = MessageBox.Show(this, UiText.Get("保存当前模板的修改？"), UiText.Get("切换模板"), MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
            bool leave = choice == DialogResult.No || (choice == DialogResult.Yes && Save(false));

            return leave;
        }
        private void NewTemplate()
        {
            if (!CanDiscard()) return;
            using (var wizard = new NewTemplateDialog()) {
                if (wizard.ShowDialog(this) != DialogResult.OK) return;
                LoadModel(wizard.Result, null); captureFirstDesign = true; ShowSection(DesignSection);
            }
        }
        internal void StartBlank()
        {
            LoadModel(BlankTemplate(), null);
            captureFirstDesign = true;
        }
        internal void StartNew(LabelSpec next)
        {
            LoadModel(next, null);
            captureFirstDesign = true;
            dirty = true;
            ShowSection(DesignSection);
            UpdateTitle();
        }
        internal void LoadConvertedCopy(LabelSpec converted, string source, string warning)
        {
            LoadModel(converted, null);
            convertedSourcePath = source;
            dirty = true;
            UpdateTitle();
            Notice(UiText.Get("当前为通用副本，请另存新模板。") + warning);
        }
        internal void DetachDeleted(string deleted)
        {
            if (string.Equals(path, deleted, StringComparison.OrdinalIgnoreCase)) {
                path = null;
                templateList.SetCurrentTemplate(null);
                UpdateTitle();
                Notice(UiText.Get("此模板已移除；编辑内容已保留，保存时请选择新模板名。"));
            } else if (string.Equals(convertedSourcePath, deleted, StringComparison.OrdinalIgnoreCase)) {
                convertedSourcePath = null;
                UpdateTitle();
            }
        }
        private bool Save(bool copy)
        {
            try {
                string error = spec.Validate(); if (error != null) throw new InvalidDataException(error);
                // A template can be saved before live data is available. Exercise the renderer
                // with entered values or clearly defined design samples before publishing it.
                using (LabelRenderer.RenderPageBitmap(spec, FirstPage(Data(true, out _)), spec.PreviewDpi, out _)) { }
                bool saveAs = copy || path == null;
                string target;
                if (saveAs) {
                    string initial = path == null && convertedSourcePath == null ? "通用标签" :
                        Path.GetFileNameWithoutExtension(path ?? convertedSourcePath) + "-副本";
                    string code = TemplateListPanel.AskNewCode(this, UiText.Get("另存为新模板"), initial);
                    if (code == null) return false;
                    target = TemplateCatalog.PathForNew(code);
                } else target = TemplateCatalog.Resolve(TemplateCatalog.CodeFromPath(path));
                SaveTemplateFile(target, !saveAs);
                return true;
            } catch(Exception ex) { ErrorBox(ex); return false; }
        }
        private void SaveTemplateFile(string target, bool overwrite)
        {
            TemplateCatalog.CodeFromPath(target);
            if (string.Equals(Path.GetFullPath(target), convertedSourcePath, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException(UiText.Get("请使用新的 XML 文件名，保留旧版源模板。"));
            if (captureFirstDesign)
                spec.GenericLayout.ReferenceObjects = spec.GenericLayout.Objects.Select(o => o.Clone()).ToArray();
            spec.Save(target, overwrite); path = target; convertedSourcePath = null; captureFirstDesign = false; dirty = false;
            templateList.SetCurrentTemplate(Path.GetFullPath(target));
            UpdateTitle(); UpdateReadout(); Notice(UiText.Get("已保存 ") + path);
            GenericDraftSaved();
        }
        private void ErrorBox(Exception ex)
        {
            Notice(UiText.Get(ex.Message), true); MessageBox.Show(this, UiText.Get(ex.Message), UiText.Get("模板设计"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        private void ExportPng()
        {
            try {
                var data = Data(false, out _);
                using (var dialog = new SaveFileDialog { Filter = UiText.Get("PNG 图片 (*.png)|*.png"), FileName = "标签.png" }) {
                    if (dialog.ShowDialog(this) != DialogResult.OK) return;
                    RequireOutputExtension(dialog.FileName, ".png");
                    using (var bmp = LabelRenderer.RenderPageBitmap(spec, FirstPage(data), spec.PreviewDpi, out _))
                        bmp.Save(dialog.FileName, ImageFormat.Png);
                    Notice(UiText.Get("已导出 ") + dialog.FileName);
                }
            } catch(Exception ex) { ErrorBox(ex); }
        }
        private void RefreshPrinters()
        {
            string selected = printers.SelectedItem as string ?? PrintService.GetDefaultPrinter();
            CancelPaperProbe();
            cachedCheck = null; cachedCheckKey = null;
            bool wasLoading = loading;
            loading = true;
            try {
                printers.Items.Clear();
                foreach (var item in PrintService.GetPrinters()) printers.Items.Add(item);
                if (printers.Items.Contains(selected)) printers.SelectedItem = selected;
                else if (printers.Items.Count > 0) printers.SelectedIndex = 0;
            }
            catch (Exception ex) { RefreshTargetSummary(); Notice(UiText.Get("读取打印机失败：") + UiText.Get(ex.Message), true); return; }
            finally { loading = wasLoading; }
            if (printers.Items.Count == 0)
            {
                sizeChip.Show(UiText.Get("无可选打印机 · 点「刷新」重新检测"), ThemeTone.Danger);
                SetSubmitStatus(UiText.Get("未检测到 Windows 打印机队列。请先安装或连接打印机，再点「刷新」。"), ThemeTone.Danger);
            }
            else
            {
                ProbePaper();
                SetSubmitStatus(UiText.Get("打印目标：") + (printers.SelectedItem as string), ThemeTone.Neutral);
            }
            RefreshTargetSummary();
        }
        private void OpenPrinterPreferences()
        {
            try
            {
                string queue = printers.SelectedItem as string;
                if (string.IsNullOrEmpty(queue)) throw new InvalidOperationException(UiText.Get("没有可用的打印机队列，请点「刷新」。"));
                PrintService.OpenPrinterPreferences(queue);
                Notice(UiText.Get("已关闭“") + queue + UiText.Get("”的打印首选项；保存的浓度将在后续打印中生效。"), ThemeTone.Info);
            }
            catch (Exception ex) { ErrorBox(ex); }
        }
        private void Print()
        {
            try {
                CancelPaperProbe();
                if (printers.Items.Count == 0 || printers.SelectedItem == null)
                    throw new InvalidOperationException(UiText.Get("没有可用的 Windows 打印机队列。请点「刷新」重新检测，或先安装打印机。"));
                var data = Data(false, out _);
                string queue = printers.SelectedItem as string;
                int count = (int)copies.Value;
                // 与命令行 --print / --probe 共用同一套纸型与驱动判定：明确不匹配时在入队前阻止。
                DriverCheck check = PrinterProbe.Inspect(spec, queue, count);
                cachedCheck = check; cachedCheckKey = CheckKey();
                RefreshTargetSummary();
                using (LabelRenderer.RenderPageBitmap(spec, FirstPage(data), spec.PreviewDpi, out _)) { }
                if (check.Blocked)
                {
                    Notice(UiText.Get("驱动预检未通过，") + string.Format(UiText.Get("未向「{0}」提交："), queue) + UiText.Get(check.Blocking[0]), true);
                    MessageBox.Show(this, UiText.Report(check.Report), UiText.Get("驱动预检未通过，未提交"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
                string unconfirmed = check.Unconfirmed.Count == 0 ? "" :
                    Environment.NewLine + Environment.NewLine + UiText.Get("未确认（不影响提交，出纸后请核对）：") +
                    Environment.NewLine + string.Join(Environment.NewLine, check.Unconfirmed.ToArray());
                if (MessageBox.Show(this, string.Format(UiText.Get("向「{0}」提交 {1} 份标签？"), queue, count) +
                    Environment.NewLine + check.Summary + unconfirmed,
                    UiText.Get("打印确认"), MessageBoxButtons.OKCancel) != DialogResult.OK)
                {
                    Notice(UiText.Get("已取消打印：未向「") + queue + UiText.Get("」提交任何作业。"), ThemeTone.Neutral);
                    return;
                }
                var infos = PrintService.Print(spec, PrintService.BuildBatch(data, count, 0), queue, "bearlp " + spec.GenericLayout.Name, 1, path == null ? null : Path.GetFileNameWithoutExtension(path));
                Notice(string.Format(UiText.Get("已提交到 Windows 队列：{0} 版 → 「{1}」（实物出纸待现场核对）"), infos.Count, queue) + (PrintHistoryStore.LastWarning == null ? "" : " · " + UiText.Get(PrintHistoryStore.LastWarning)));
            } catch(Exception ex) { ErrorBox(ex); }
        }

        private RectangleF ImageRect()
        {
            if (preview == null || canvas.ClientSize.Width < 1 || canvas.ClientSize.Height < 1) return RectangleF.Empty;
            float scale = Math.Min((float)canvas.ClientSize.Width/preview.Width, (float)canvas.ClientSize.Height/preview.Height);
            float w = preview.Width * scale, h = preview.Height * scale;
            return new RectangleF((canvas.ClientSize.Width-w)/2, (canvas.ClientSize.Height-h)/2, w, h);
        }
        private Point ToPixel(Point client)
        {
            var rect = ImageRect();
            return new Point((int)Math.Round((client.X-rect.X)*preview.Width/rect.Width),
                             (int)Math.Round((client.Y-rect.Y)*preview.Height/rect.Height));
        }
        private void PaintCanvas(object sender, PaintEventArgs e)
        {
            RectangleF rect = ImageRect();
            if (rect.IsEmpty || page == null) return;
            var g = e.Graphics;
            // Downsample the on-screen paper cleanly; actual-size pixels remain exact.
            g.InterpolationMode = rect.Width < preview.Width ? InterpolationMode.HighQualityBicubic : InterpolationMode.NearestNeighbor;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            g.DrawImage(preview, rect, new RectangleF(0, 0, preview.Width, preview.Height), GraphicsUnit.Pixel);
            var state = g.Save();
            g.TranslateTransform(rect.X, rect.Y);
            float scale = rect.Width / preview.Width; g.ScaleTransform(scale, scale);
            if (showGrid) DrawGrid(g, scale);
            foreach (var cell in page.Cells) {
                if (cell.ObjectBounds == null) continue;
                DrawQuietZoneOverlay(g, cell, scale);
                if (reference.Checked) DrawReferences(g, cell.Index, scale);
                foreach (var item in SelectedItems()) {
                    int index = Array.IndexOf(spec.GenericLayout.Objects, item);
                    if (index < 0 || index >= cell.ObjectBounds.Length) continue;
                    var box = cell.ObjectBounds[index]; if (box.IsEmpty) continue;
                    if (dragging && activeCell == cell.Index && !resizing) box.Offset(dragOffset);
                    using (var pen = new Pen(item.Locked ? Color.Gray : Color.DarkOrange, 2 / scale)) {
                        pen.DashStyle = DashStyle.Dash; g.DrawRectangle(pen, box.X, box.Y, box.Width, box.Height);
                    }
                    if (!item.Locked) g.FillRectangle(Brushes.DarkOrange, box.Right - 4 / scale, box.Bottom - 4 / scale, 8 / scale, 8 / scale);
                }
            }
            if (selectingBox) {
                var box = Rectangle.FromLTRB(Math.Min(dragStart.X, dragStart.X + dragOffset.X), Math.Min(dragStart.Y, dragStart.Y + dragOffset.Y),
                    Math.Max(dragStart.X, dragStart.X + dragOffset.X), Math.Max(dragStart.Y, dragStart.Y + dragOffset.Y));
                using (var pen = new Pen(Color.DodgerBlue, 1 / scale)) g.DrawRectangle(pen, box);
            }
            g.Restore(state);
        }
        private void DrawReferences(Graphics g, int cellIndex, float scale)
        {
            double dots = spec.PreviewDpi/25.4;
            double start = cellIndex*(spec.LabelWidthMm+spec.ColumnGapMm+spec.ColumnContentOffsetMm)+spec.OffsetXMm;
            using (var pen = new Pen(Color.MediumVioletRed,1.3f/scale)) {
                foreach(var obj in spec.GenericLayout.ReferenceObjects) {
                    if (obj == null || !obj.Printable) continue;
                    float x=(float)((start+obj.LeftMm)*dots), y=(float)((spec.OffsetYMm+obj.TopMm)*dots);
                    if (obj.WidthMm>0 && obj.HeightMm>0)
                        g.DrawRectangle(pen,x,y,(float)(obj.WidthMm*dots),(float)(obj.HeightMm*dots));
                    else {g.DrawLine(pen,x-3/scale,y,x+3/scale,y);g.DrawLine(pen,x,y-3/scale,x,y+3/scale);}
                }
            }
        }
        private void CanvasDown(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left || page == null || !ImageRect().Contains(e.Location)) return;
            Point p = ToPixel(e.Location);
            if (placementPending && SelectedItems().Any()) {
                var items = SelectedItems().ToArray();
                var before = items.ToDictionary(o => o.Id, o => o.LeftMm);
                double left = items.Min(o => o.LeftMm), top = items.Min(o => o.TopMm);
                double nextX = p.X * 25.4 / spec.PreviewDpi - spec.OffsetXMm;
                double nextY = p.Y * 25.4 / spec.PreviewDpi - spec.OffsetYMm;
                foreach (var item in items) {
                    item.LeftMm += nextX - left;
                    item.TopMm += nextY - top;
                }
                AdjustFactoryGroupAnchors(items, before);
                placementPending = false;
                canvas.Cursor = Cursors.Default;
                UpdateModel(false);
                canvas.Focus();
                dragging = true;
                resizing = items.Length == 1;
                dragStart = p;
                dragOffset = Point.Empty;
                canvas.Capture = true;
                return;
            }
            foreach (var cell in page.Cells) {
                if (cell.ObjectBounds == null) continue;
                for (int i = cell.ObjectBounds.Length - 1; i >= 0; i--) {
                    if (!HitObject(spec.GenericLayout.Objects[i], cell.ObjectBounds[i], p)) continue;
                    activeCell = cell.Index;
                    var item = spec.GenericLayout.Objects[i];
                    if ((ModifierKeys & (Keys.Control | Keys.Shift)) == 0 && !selection.Contains(item.Id)) selection.Clear();
                    if ((ModifierKeys & Keys.Control) != 0 && selection.Contains(item.Id)) selection.Remove(item.Id);
                    else SelectWithGroup(item);
                    objects.SelectedIndex = i; ShowSelection(); ShowSection(DesignSection);
                    canvas.Focus();
                    resizing = !item.Locked && Distance(p, new PointF(cell.ObjectBounds[i].Right, cell.ObjectBounds[i].Bottom)) < 10;
                    dragging = !item.Locked; dragStart = p; dragOffset = Point.Empty; canvas.Capture = dragging;
                    canvas.Invalidate(); return;
                }
            }
            selection.Clear(); objects.SelectedIndex = -1; dragStart = p; dragOffset = Point.Empty;
            selectingBox = true; canvas.Capture = true; canvas.Focus();
        }
        private void CanvasMove(object sender, MouseEventArgs e)
        {
            if ((!dragging && !selectingBox) || preview == null) return;
            var point = ToPixel(e.Location); dragOffset = new Point(point.X - dragStart.X, point.Y - dragStart.Y); canvas.Invalidate();
        }
        private void CanvasUp(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            CanvasMove(sender, e);
            if (selectingBox) {
                var box = Rectangle.FromLTRB(Math.Min(dragStart.X, dragStart.X + dragOffset.X), Math.Min(dragStart.Y, dragStart.Y + dragOffset.Y),
                    Math.Max(dragStart.X, dragStart.X + dragOffset.X), Math.Max(dragStart.Y, dragStart.Y + dragOffset.Y));
                foreach (var cell in page.Cells)
                    for (int i = 0; i < cell.ObjectBounds.Length; i++)
                        if (box.Contains(Rectangle.Round(cell.ObjectBounds[i]))) SelectWithGroup(spec.GenericLayout.Objects[i]);
                selectingBox = false;
                if (selection.Count > 0) objects.SelectedIndex = Array.FindIndex(spec.GenericLayout.Objects, o => selection.Contains(o.Id));
                ShowSelection(); CancelDrag(); return;
            }
            if (!dragging) return;
            var delta = dragOffset; bool resize = resizing; CancelDrag();
            if (resize && Selected != null) {
                var o = Selected;
                bool swapped = o.RotationDegrees == 90 || o.RotationDegrees == 270;
                o.WidthMm = Math.Max(0.3, o.WidthMm + (swapped ? delta.Y : delta.X) * 25.4 / spec.PreviewDpi);
                o.HeightMm = Math.Max(0.3, o.HeightMm + (swapped ? delta.X : delta.Y) * 25.4 / spec.PreviewDpi);
                if (o.Type == GenericObjectType.QrCode) o.HeightMm = o.WidthMm;
                UpdateModel(false); properties.Refresh();
            } else if (!delta.IsEmpty) {
                applyDragSnap = true;
                try { MoveSelected(delta.X, delta.Y); }
                finally { applyDragSnap = false; }
            }
        }
        private void CancelDrag()
        {
            dragging = false; resizing = false; selectingBox = false; dragOffset = Point.Empty; canvas.Capture = false; canvas.Invalidate();
        }
        private void CanvasKeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Escape) { placementPending = false; canvas.Cursor = Cursors.Default; CancelDrag(); return; }
            if (e.Control) {
                switch (e.KeyCode) {
                    case Keys.Z: UndoEdit(); break;
                    case Keys.Y: RedoEdit(); break;
                    case Keys.C: CopyObjects(); break;
                    case Keys.V: PasteObjects(); break;
                    case Keys.A: foreach (var o in spec.GenericLayout.Objects) selection.Add(o.Id); ShowSelection(); break;
                    default: return;
                }
                e.SuppressKeyPress = true; return;
            }
            if (e.KeyCode == Keys.Delete) { DeleteObject(); e.SuppressKeyPress = true; return; }
            if (Selected == null || page == null || e.Alt || dragging) return;
            int n = e.Shift ? 10 : 1;
            switch (e.KeyCode) {
                case Keys.Left: MoveSelected(-n, 0); break;
                case Keys.Right: MoveSelected(n, 0); break;
                case Keys.Up: MoveSelected(0, -n); break;
                case Keys.Down: MoveSelected(0, n); break;
                default: return;
            }
            e.SuppressKeyPress = true;
        }
        private void MoveSelected(int dx, int dy)
        {
            var items = SelectedItems().Where(o => !o.Locked).ToArray();
            if (items.Length == 0) return;
            var anchor = items[0];
            double originX = activeCell * (spec.LabelWidthMm + spec.ColumnGapMm + spec.ColumnContentOffsetMm) + spec.OffsetXMm;
            double x = NextPoint(anchor.LeftMm, originX, dx, 25.4 / spec.PreviewDpi);
            double y = NextPoint(anchor.TopMm, spec.OffsetYMm, dy, 25.4 / spec.PreviewDpi);
            if (snapGrid && applyDragSnap) {
                x = Math.Round(x * 2) / 2;
                y = Math.Round(y * 2) / 2;
            }
            double shiftX = x - anchor.LeftMm, shiftY = y - anchor.TopMm;
            var before = items.ToDictionary(o => o.Id, o => o.LeftMm);
            foreach (var item in items) {
                item.LeftMm += shiftX;
                item.TopMm += shiftY;
            }
            AdjustFactoryGroupAnchors(items, before);
            UpdateModel(false); properties.Refresh();
        }
        private static double NextPoint(double current, double origin, int dots, double mmPerDot)
        {
            double requested = current + dots * mmPerDot;
            double expected = Math.Round((current + origin) / mmPerDot) + dots;
            return Math.Round((requested + origin) / mmPerDot) == expected ? requested : expected * mmPerDot - origin;
        }
        private void AdjustFactoryGroupAnchors(GenericLabelObject[] moved, Dictionary<string, double> before)
        {
            foreach (var item in moved)
            {
                var anchor = FactoryAnchorFor(item);
                double oldLeft;
                if (anchor != null && before.TryGetValue(anchor.Id, out oldLeft)) item.FactoryOriginLeftMm += anchor.LeftMm - oldLeft;
            }
        }
        private GenericLabelObject FactoryAnchorFor(GenericLabelObject item)
        {
            if (item.FactoryRole != GenericFactoryRole.Hri && item.FactoryRole != GenericFactoryRole.ProductionDate) return null;
            if (item.FactoryRole == GenericFactoryRole.ProductionDate && item.FactoryDateAlign == GenericFactoryDateAlign.Fixed) return null;
            var role = item.FactoryRole == GenericFactoryRole.Hri || item.FactoryDateAlign == GenericFactoryDateAlign.BarcodeRight
                ? GenericFactoryRole.Barcode : GenericFactoryRole.WorkOrder;
            return spec.GenericLayout.Objects.FirstOrDefault(o => o.Id == item.FactoryAnchorId && o.FactoryRole == role)
                ?? spec.GenericLayout.Objects.FirstOrDefault(o => o.FactoryRole == role);
        }
        protected override void Dispose(bool disposing)
        {
            if (disposing) { draftTimer?.Dispose(); paperProbe.Dispose(); preview?.Dispose(); }
            base.Dispose(disposing);
        }
        private sealed class GenericCanvas : Panel
        {
            internal GenericCanvas() {Name="genericCanvas"; Dock=DockStyle.Fill; BackColor=Theme.Canvas; DoubleBuffered=true; TabStop=true; SetStyle(ControlStyles.Selectable,true);}
            protected override bool IsInputKey(Keys key)
            {
                var k=key & Keys.KeyCode;
                return k==Keys.Left||k==Keys.Right||k==Keys.Up||k==Keys.Down||base.IsInputKey(key);
            }
        }
        private class ObjectProperties
        {
            protected readonly GenericLabelObject obj;
            protected void RequireUnlocked() { if (obj.Locked) throw new InvalidOperationException(UiText.Get("请先解锁对象。")); }
            internal ObjectProperties(GenericLabelObject item){obj=item;}
            [Category("1 对象")] public string 标识 => obj.Id;
            [Category("1 对象"),Description("图层显示名称，重命名不会改变对象标识或字段关联。")]
            public string 图层名称 { get => obj.LayerName; set => obj.LayerName = NormalizeLayerName(value); }
            [Category("1 对象")] public GenericObjectType 类型 => obj.Type;
            [Category("1 对象")] public bool 参与打印 {get=>obj.Printable;set=>obj.Printable=value;}
            [Category("1 对象")] public bool 锁定 {get=>obj.Locked;set=>obj.Locked=value;}
            [Category("1 对象")] public string 组合 => obj.GroupId;
            [Category("3 坐标和尺寸 mm")] public double 左距 {get=>Math.Round(obj.LeftMm,4);set { RequireUnlocked(); obj.LeftMm=value; }}
            [Category("3 坐标和尺寸 mm")] public double 上距 {get=>Math.Round(obj.TopMm,4);set { RequireUnlocked(); obj.TopMm=value; }}
            [Category("3 坐标和尺寸 mm")] public double 宽 {get=>Math.Round(obj.WidthMm,4);set{RequireUnlocked(); obj.WidthMm=value;if(obj.IsMatrixBarcode)obj.HeightMm=value;}}
            [Category("3 坐标和尺寸 mm")] public double 高 {get=>Math.Round(obj.HeightMm,4);set{RequireUnlocked(); obj.HeightMm=value;if(obj.IsMatrixBarcode)obj.WidthMm=value;}}
            [Category("5 条件显示"),TypeConverter(typeof(FieldKeyConverter)),Description("条件使用的字段键，可为原始输入或计算字段。")]
            public string 条件字段 {get=>obj.VisibleWhenField;set=>obj.VisibleWhenField=(value??"").Trim();}
            [Category("5 条件显示"),Description("None始终显示；Equals/NotEquals精确比较文本，IsEmpty/IsNotEmpty判断空白。")]
            public RuleConditionOperator 显示条件 {get=>obj.VisibleWhenOperator;set=>obj.VisibleWhenOperator=value;}
            [Category("5 条件显示"),Description("比较文本保留前导零；空/非空条件不使用此值。")]
            public string 比较值 {get=>obj.VisibleWhenValue;set=>obj.VisibleWhenValue=value;}
            [Category("3 坐标和尺寸 mm"),Description("绕对象框中心旋转。导入的标签设计器对象会保留 transform。")]
            public GenericRotation 旋转 {get=>(GenericRotation)obj.RotationDegrees;set { RequireUnlocked(); obj.RotationDegrees=(int)value; }}
        }
        private class ContentProperties : ObjectProperties
        {
            internal ContentProperties(GenericLabelObject item) : base(item) { }
            [Category("2 内容"),TypeConverter(typeof(FieldKeyConverter)),Description("业务字段名称。绑定同名字段的对象共用一个值。")]
            public string 绑定字段 {get=>obj.Field;set=>obj.Field=(value??"").Trim();}
            [Category("2 内容"),Description("未绑定字段时为固定内容，有绑定时为前缀。")]
            
            public string 固定内容或前缀 {get=>obj.Text;set=>obj.Text=value;}
            [Category("2 内容")] public string 预览样值 {get=>obj.Sample;set=>obj.Sample=value;}
        }
        private sealed class RectangleProperties : ObjectProperties
        {
            internal RectangleProperties(GenericLabelObject item) : base(item) { }
            [Category("3 坐标和尺寸 mm")] public double 边线宽度 {get=>obj.StrokeWidthMm;set=>obj.StrokeWidthMm=value;}
        }
        private sealed class LineProperties : ObjectProperties
        {
            internal LineProperties(GenericLabelObject item) : base(item) { }
            [Category("3 坐标和尺寸 mm")] public bool 虚线 {get=>obj.Dashed;set=>obj.Dashed=value;}
        }
        private sealed class TextProperties : ContentProperties
        {
            internal TextProperties(GenericLabelObject item) : base(item) { }
            [Category("4 文字"),Description("关联条码提供码值。明文位置可单独调整。")]
            public string 关联条码 => obj.BarcodeCaptionFor;
            [Category("4 文字")] public bool 自动换行 {get=>obj.WrapText;set=>obj.WrapText=value;}
            [Category("4 文字")] public bool 自动缩小字号 {get=>obj.AutoShrinkText;set=>obj.AutoShrinkText=value;}
            [Category("4 文字")] public double 最小字号pt {get=>obj.MinFontSizePt;set=>obj.MinFontSizePt=value;}
            [Category("4 文字"),Description("原件显隐待核对时，先设置“参与打印”，再勾选此项并保存。")]
            public bool 已核对明文显隐 { get => !obj.CaptionNeedsReview; set { if (!string.IsNullOrEmpty(obj.BarcodeCaptionFor)) obj.CaptionNeedsReview = !value; } }
            [Category("4 文字")] public string 字体 {get=>obj.FontFamily;set=>obj.FontFamily=value;}
            [Category("4 文字")] public double 字号pt {get=>obj.FontSizePt;set=>obj.FontSizePt=value;}
            [Category("4 文字")] public bool 粗体 {get=>obj.Bold;set=>obj.Bold=value;}
            [Category("4 文字"),Description("只增强当前文字。300dpi 下 1 点约 0.085mm；二维码和条码不受影响。")]
            public GenericTextStroke 笔画增强 {get=>(GenericTextStroke)obj.TextThickenDots;set=>obj.TextThickenDots=(int)value;}
            [Category("4 文字"),Description("当前文字的左右缩放比例。1.00 = 原宽，范围 0.50～2.00。")]
            public double 横向缩放 {get=>obj.TextScaleX;set=>obj.TextScaleX=TextScale(value,UiText.Get("横向缩放"));}
            [Category("4 文字"),DefaultValue(false),Description("文字超出可用宽度时，沿文字自身横向压缩整串内容。")]
            public bool 超宽时自动压缩 {get=>obj.AutoCompressText;set=>obj.AutoCompressText=value;}
            [Category("4 文字"),Description("当前文字的上下缩放比例。1.00 = 原高，范围 0.50～2.00。")]
            public double 纵向缩放 {get=>obj.TextScaleY;set=>obj.TextScaleY=TextScale(value,UiText.Get("纵向缩放"));}
            [Category("4 文字"),Description("按文字框的左/中/右边缘对齐；文字框宽为 0 时按左对齐。")]
            public GenericTextAlign 对齐 {get=>obj.TextAlign;set=>obj.TextAlign=value;}
            [Category("4 文字"),Description("文字框内的上、中、下对齐；按基线定位时不生效。")]
            public GenericTextVerticalAlign 纵向对齐 {get=>obj.TextVerticalAlign;set=>obj.TextVerticalAlign=value;}
            [Category("4 文字"),Description("字符之间增加的距离，单位 pt；0 表示使用字体原始间距。")]
            public double 字间距pt {get=>obj.LetterSpacingPt;set=>obj.LetterSpacingPt=TextSpacing(value);}
            [Category("4 文字"),Description("开启时“上距”表示文字基线；关闭时表示文本框顶部。")]
            public bool 按基线定位 {get=>obj.Baseline;set=>obj.Baseline=value;}
            [Category("4 文字"),Description("需要按条码宽度自适应字号时，填写本行之前一维条码对象的标识。")]
            public string 对齐条码宽度 {get=>obj.FitTo;set=>obj.FitTo=(value??"").Trim();}

            private static double TextScale(double value, string name)
            {
                if (!(value >= 0.5 && value <= 2.0))
                    throw new ArgumentOutOfRangeException(name, UiText.Get("请输入 0.50～2.00。"));
                return Math.Round(value, 3);
            }

            private static double TextSpacing(double value)
            {
                if (!(value >= 0 && value <= 20))
                    throw new ArgumentOutOfRangeException("字间距pt", UiText.Get("请输入 0～20pt。"));
                return Math.Round(value, 3);
            }
        }
        public enum FactoryTextStroke { 不增强 = 0, 增强一档 = 1, 增强二档 = 2, 增强三档 = 3 }
        private class FactoryTextProperties : ContentProperties
        {
            internal FactoryTextProperties(GenericLabelObject item) : base(item) { }
            [Category("4 文字")] public string 字体 { get => obj.FontFamily; set => obj.FontFamily = value; }
            [Category("4 文字")] public double 字号pt { get => obj.FontSizePt; set => obj.FontSizePt = value; }
            [Category("4 文字")] public bool 粗体 { get => obj.Bold; set => obj.Bold = value; }
            [Category("4 文字")] public FactoryTextStroke 笔画增强 { get => (FactoryTextStroke)obj.TextThickenDots; set => obj.TextThickenDots = (int)value; }
            [Category("4 文字")] public double 横向缩放 { get => obj.TextScaleX; set => obj.TextScaleX = ScaleValue(value); }
            [Category("4 文字")] public double 纵向缩放 { get => obj.TextScaleY; set => obj.TextScaleY = ScaleValue(value); }
            [Category("4 文字")] public double 字间距pt { get => obj.LetterSpacingPt; set { if (!(value >= 0 && value <= 20)) throw new ArgumentOutOfRangeException("字间距pt", UiText.Get("请输入0到20。")); obj.LetterSpacingPt = value; } }
            [Category("4 文字"), Description("开启时上距表示文字基线；关闭时表示文字顶部。")]
            public bool 按基线定位 { get => obj.Baseline; set => obj.Baseline = value; }
            private static double ScaleValue(double value) { if (!(value >= 0.5 && value <= 2)) throw new ArgumentOutOfRangeException("缩放", UiText.Get("请输入0.50到2.00。")); return value; }
        }
        private sealed class FactoryHriProperties : FactoryTextProperties
        {
            internal FactoryHriProperties(GenericLabelObject item) : base(item) { }
            [Category("4 文字"), Description("按关联条码的实际条纹范围对齐；左距可微调文字。")]
            public GenericTextAlign 对齐 { get => obj.TextAlign; set => obj.TextAlign = value; }
            [Category("4 文字")] public string 关联条码 { get => obj.FactoryAnchorId; set { obj.FactoryAnchorId = (value ?? "").Trim(); if (!string.IsNullOrEmpty(obj.FitTo)) obj.FitTo = obj.FactoryAnchorId; } }
            [Category("4 文字"), Description("明文超过条码宽度时自动减小字号。")]
            public bool 适应条码宽度 { get => !string.IsNullOrEmpty(obj.FitTo); set { if (value && string.IsNullOrEmpty(obj.FactoryAnchorId)) throw new InvalidOperationException(UiText.Get("请先选择关联条码。")); obj.FitTo = value ? obj.FactoryAnchorId : null; } }
        }
        public enum FactoryDatePlacement { 跟随工单 = 0, 固定左距 = 1, 条码右对齐 = 2 }
        private sealed class FactoryDateProperties : FactoryTextProperties
        {
            internal FactoryDateProperties(GenericLabelObject item) : base(item) { }
            [Category("5 日期"), Description("例如yyyy-MM-dd、yyyy.MM或yyyyMMdd；输入值仍可使用原日期格式。")]
            public string 日期格式 { get => obj.FactoryDateFormat; set => obj.FactoryDateFormat = value; }
            [Category("5 日期"), Description("跟随工单会随工单文字长度移动；固定左距使用纸面坐标；右对齐参考条码。")]
            public FactoryDatePlacement 日期定位 { get => (FactoryDatePlacement)obj.FactoryDateAlign; set => obj.FactoryDateAlign = (GenericFactoryDateAlign)value; }
            [Category("5 日期"), Description("跟随工单时与工单末尾的距离，单位mm。")]
            public double 工单后间距 { get => obj.FactoryDateGapMm; set { if (!(value >= 0 && value <= 1000)) throw new ArgumentOutOfRangeException("工单后间距"); obj.FactoryDateGapMm = value; } }
            [Category("5 日期"), Description("关联的工单或条码对象标识；留空按当前定位方式自动选择。")]
            public string 关联对象 { get => obj.FactoryAnchorId; set => obj.FactoryAnchorId = (value ?? "").Trim(); }
        }
        private sealed class FactoryBarcodeProperties : ContentProperties
        {
            internal FactoryBarcodeProperties(GenericLabelObject item) : base(item) { }
            [Category("4 条码"), Description("0为按可用宽度自动取整数打印点；大于0固定每个模块的点数。")]
            public int 条宽点数 { get => obj.FactoryBarWidthDots; set { if (value < 0 || value > 100) throw new ArgumentOutOfRangeException("条宽点数"); obj.FactoryBarWidthDots = value; } }
            [Category("4 条码")] public int 静区模块数 { get => obj.FactoryQuietZoneModules; set { if (value < 0 || value > 1000) throw new ArgumentOutOfRangeException("静区模块数"); obj.FactoryQuietZoneModules = value; } }
            [Category("4 条码"), Description("过长码值可在纸面范围内使用部分右边距，争取更宽的整数条纹。")]
            public bool 长码自动扩展 { get => obj.FactoryLongCodeFallback; set => obj.FactoryLongCodeFallback = value; }
            [Category("4 条码")] public GenericTextAlign 对齐 { get => obj.TextAlign; set => obj.TextAlign = value; }
            [Category("4 条码")] public string 明文形式 => UiText.Get("独立文字图层");
        }
        private class BarcodeProperties : ContentProperties
        {
            internal BarcodeProperties(GenericLabelObject item) : base(item) {}
            [Category("4 条码")] public bool 显示明文 {get=>obj.ShowCode128Caption;set=>obj.ShowCode128Caption=value;}
            [Category("4 条码"),Description("启用后，各模块使用相等的整数点宽；实际条码宽度可能小于设定宽度。")]
            public bool 模块等宽整点 {get=>obj.WholeModuleWidth;set=>obj.WholeModuleWidth=value;}
        }
        private sealed class Ean13Properties : BarcodeProperties
        {
            internal Ean13Properties(GenericLabelObject item) : base(item) {}
            [Category("4 条码")] public bool 数字等距排列 {get=>obj.Ean13CaptionUngrouped;set=>obj.Ean13CaptionUngrouped=value;}
            [Category("4 条码"),Description("数字取自条码值，和条码一起移动。开启时对象高度包含数字。")]
            public bool 显示码下数字 {get=>obj.ShowEan13Caption;set=>obj.ShowEan13Caption=value;}
            [Category("4 条码"),Description("码下数字的最大字号。数字宽度按条码宽度适配。")]
            public double 数字字号pt {get=>obj.FontSizePt;set=>obj.FontSizePt=value;}
        }
        private sealed class ExtendedBarcodeProperties : ContentProperties
        {
            internal ExtendedBarcodeProperties(GenericLabelObject item) : base(item) { }
            [Category("4 条码"),Description("显示标准化明文；GS1括号仅表示AI，不进入编码数据。")]
            public bool 显示明文 {get=>obj.ShowCode128Caption;set=>obj.ShowCode128Caption=value;}
            [Category("4 条码")] public double 明文字号pt {get=>obj.FontSizePt;set=>obj.FontSizePt=value;}
        }
        private sealed class QrProperties : ContentProperties
        {
            internal QrProperties(GenericLabelObject item) : base(item) {}
            [Category("4 二维码"),Description("InkAtOrigin 按黑码原点，InkWithQuietZone 保留四模块静区，OuterBox 按含静区外框，DesignInkAtOrigin 保留原稿黑码位置并提示静区不足。")]
            public GenericQrMode 尺寸和静区 {get=>obj.QrMode;set=>obj.QrMode=value;}
        }
        private sealed class PaperProperties
        {
            private readonly LabelSpec s;
            internal PaperProperties(LabelSpec spec){s=spec;}
            [Category("1 模板")] public string 名称 {get=>s.GenericLayout.Name;set=>s.GenericLayout.Name=value;}
            [Category("2 标签尺寸 mm")] public double 单张宽 {get=>s.LabelWidthMm;set=>s.LabelWidthMm=value;}
            [Category("2 标签尺寸 mm")] public double 单张高 {get=>s.LabelHeightMm;set=>s.LabelHeightMm=value;}
            [Category("2 标签尺寸 mm")] public int 横向拼数 {get=>s.LabelsAcross;set=>s.LabelsAcross=value;}
            [Category("2 标签尺寸 mm")] public double 列间距 {get=>s.ColumnGapMm;set=>s.ColumnGapMm=value;}
            [Category("3 输出"),Description("预览的每一点对应 25.4/DPI 毫米。")]
            public int 预览DPI {get=>s.PreviewDpi;set {if(value<72||value>1200)throw new ArgumentOutOfRangeException("预览DPI",UiText.Get("支持 72 到 1200。"));s.PreviewDpi=value;}}
            [Category("3 输出"),Description("将整版旋转后打印和导出 PDF，纸张尺寸按输出方向计算。")]
            public GenericRotation 打印旋转 {get=>(GenericRotation)s.PrintRotationDegrees;set=>s.PrintRotationDegrees=(int)value;}
        }
    }
}
