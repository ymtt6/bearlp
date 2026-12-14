using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;
using System.Windows.Forms;

namespace bearlp
{
    public partial class MainForm : Form
    {
        // ---- 数据控件 ----
        private TextBox txtCode, txtPn, txtMo, txtDate, txtDateLabel;
        private TextBox txtQrContent, txtSku, txtSn;
        private Control[] factoryInputs;
        private Panel afterSalesInputs;
        private GroupBox barcodeGroup, textGroup, textTransformGroup;
        private AfterSalesEditor afterSalesEditor;
        private Label lblDataHint, lblSizeHint;
        private NumericUpDown numCopies, numStep;
        private CheckBox chkIncrement;
        private ComboBox cboPrinter, cboFont, cboDateFont, cboDateFmt, cboAlign, cboRender, cboDpi, cboDateAlign, cboDateThicken;
        private CheckBox chkFrame, chkHriCenter, chkHriFit, chkPnBold, chkMoBold, chkShowDate, chkFillLast, chkDateBold;
        private CheckBox chkUseDriverPaper;
        private LabelSpec _template;
        private string activeTemplatePath;
        private readonly Panel legacyPage = new Panel { Name = "legacyEditorPage", Dock = DockStyle.Fill };
        private GenericEditorPage genericEditor;
        private bool showingGeneric;
        private string savedLayout;
        private static readonly System.Xml.Serialization.XmlSerializer SnapshotSerializer =
            new System.Xml.Serialization.XmlSerializer(typeof(LabelSpec));
        private ThemeChip currentTemplateLabel;
        private TemplateListPanel templateList;
        private NumericUpDown numW, numH, numOffX, numOffY, numAcross, numGap;
        private Label lblPageSize, lblCopies, lblCountHint, lblPartNo, lblMoNo;
        private Button btnTest;
        private ComboBox cboPageAlign;
        private NumericUpDown numBarDots, numBarH, numBarLeft, numBarRight, numBarTop, numQuiet;
        private NumericUpDown numHriSize, numHriBase, numPnSize, numPnBase, numPnLeft, numMoSize, numMoBase, numMoLeft;
        private NumericUpDown numDateSize, numDateBase, numDateGap, numDateScale;
        private NumericUpDown numHriScaleX, numHriScaleY, numHriSpacing;
        private NumericUpDown numPnScaleX, numPnScaleY, numPnSpacing;
        private NumericUpDown numMoScaleX, numMoScaleY, numMoSpacing;
        private NumericUpDown numDateScaleY, numDateSpacing;

        // ---- 预览 ----
        private PictureBox picPreview;
        private Label lblInfo;
        private ThemeZoomBar zoomBar;
        private Panel previewSurface;
        private bool previewFit = true;
        private double previewScale = 1;
        private CheckBox chkGuides;
        private Timer tmrPreview;
        private Bitmap _bmp;
        // 状态三处：数据/预览画面/队列提交。颜色只是辅助，文字始终在。
        private ThemeStatusPill previewState, submitState, sizeChip, countChip;
        private Label lblPreviewMeta, lblTemplateName, lblTemplateMeta;
        private ThemeStatusText lblStatus;

        // ---- 布局容器（自检截图用） ----
        private ThemeSideNav nav;
        private Panel contentHost, businessHost, designHost, businessStack, designStack;
        private ThemeSegments businessSegments, designSegments;
        private Control[] sections;
        private int lastBusiness = 1, lastDesign = 2;
        private static readonly int[] BusinessSections = { 1, 6 };
        private static readonly int[] DesignSections = { 2, 3, 4, 5 };
        private DriverCheck cachedCheck;
        private string cachedCheckKey;
        private readonly ToolTip targetTip = new ToolTip();
        private Button btnPrint;

        private bool _loading = true;

        public MainForm() : this(null, null, true) { }

        internal MainForm(string settingsPath) : this(settingsPath, null, settingsPath == null) { }

        internal MainForm(string settingsPath, LabelSpec initialSpec) : this(settingsPath, initialSpec, false) { }

        private MainForm(string settingsPath, LabelSpec initialSpec, bool welcome)
        {
            Text = UiText.Get("bearlp · 厂内标签打印");
            ClientSize = new Size(1240, 736);
            MinimumSize = new Size(1100, 700);
            StartPosition = FormStartPosition.CenterScreen;
            Font = Theme.Regular(9F);
            Icon = Theme.AppIcon();
            BackColor = Theme.Background;

            if (welcome || (settingsPath != null && initialSpec == null))
            {
                InitializeWorkspace();
                _loading = false;
                if (settingsPath != null)
                {
                    TemplateCatalog.SetWorkspaceRoot(Path.GetDirectoryName(Path.GetFullPath(settingsPath)));
                    workspaceDirectory = TemplateCatalog.Root;
                    workspaceOpen = true;
                    TemplateWorkspace.Remember(workspaceDirectory);
                    LoadTemplate(settingsPath);
                }
                FormClosing += delegate(object sender, FormClosingEventArgs args) { if (!CanLeave()) args.Cancel = true; };
                return;
            }

            BuildUi();

            string firstPath = null;
            LabelSpec first = null;
            try
            {
                firstPath = settingsPath == null ? null : TemplateCatalog.Resolve(TemplateCatalog.CodeFromPath(settingsPath));
                first = initialSpec ?? (firstPath == null ? new LabelSpec() : Program.LoadSettings(firstPath));
                ApplyToControls(first.GenericLayout == null ? first : new LabelSpec());
                SetTemplateIdentity(first.GenericLayout == null ? firstPath : null);
            }
            catch (Exception ex) when (settingsPath == null)
            {
                MessageBox.Show(UiText.Get("默认设置读取失败，已使用内置版式。\n") + UiText.Get(ex.Message),
                    UiText.Get("标签打印"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
                ApplyToControls(new LabelSpec());
                SetTemplateIdentity(null);
                first = null;
            }
            LabelData initial = new LabelData();
            txtCode.Text = initial.Code;
            txtPn.Text = initial.PartNo;
            txtMo.Text = initial.MoNo;
            txtDate.Text = initial.ProductionDate;
            _loading = false;
            // 启动即核实一次驱动纸型，底部摘要直接显示「驱动纸型」或「模板尺寸」。
            ProbePaper();
            RefreshTargetSummary();

            tmrPreview = new Timer { Interval = 160 };
            tmrPreview.Tick += delegate { tmrPreview.Stop(); UpdatePreview(); };
            savedLayout = LayoutSnapshot();
            if (first?.GenericLayout != null) ShowGeneric(page => page.LoadModel(first, firstPath));
            else UpdatePreview();
            FormClosing += delegate(object sender, FormClosingEventArgs args) { if (!CanLeave()) args.Cancel = true; };
        }

        // ================= 界面搭建 =================
        private void BuildUi()
        {
            previewState = new ThemeStatusPill { Name = "previewState", Width = 440 };
            submitState = new ThemeStatusPill { Name = "submitState", Width = 520 };
            sizeChip = new ThemeStatusPill { Name = "sizeChip", Width = 310 };
            countChip = new ThemeStatusPill { Name = "countChip", Width = 190 };
            lblPreviewMeta = new Label
            {
                Name = "previewMeta", AutoSize = true, Font = Theme.Regular(8.5F), ForeColor = Theme.TextSecondary,
                Margin = new Padding(0, 8, 10, 4), BackColor = Theme.Surface
            };
            lblTemplateName = new Label
            {
                Name = "currentTemplateName", AutoSize = true, Font = Theme.Bold(14F), ForeColor = Theme.Text,
                Margin = new Padding(0, 1, 0, 1), BackColor = Theme.Background
            };
            lblTemplateMeta = new Label
            {
                Name = "currentTemplateMeta", AutoSize = true, Font = Theme.Regular(8.5F), ForeColor = Theme.TextSecondary,
                Margin = Padding.Empty, BackColor = Theme.Background
            };
            lblStatus = new ThemeStatusText(submitState);

            Panel top = BuildToolbar();

            // 左导航：模板库 / 业务数据 / 版式编辑；中间录入，右侧留给预览。
            nav = new ThemeSideNav(UiText.Get("工作台"), UiText.Get("模板库 · 业务数据 · 版式编辑"));
            nav.SelectionChanged = ShowGroup;

            contentHost = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Background, Padding = new Padding(16, 10, 16, 12) };
            Panel right = new Panel { Dock = DockStyle.Fill, Padding = new Padding(0, 0, 0, 0), BackColor = Theme.Background };

            templateList = new TemplateListPanel(TryOpenTemplate, OnTemplateDeleted) {
                Dock = DockStyle.Fill, TemplateRenamed = OnTemplateRenamed
            };
            Control dataCard = BuildDataGroup();
            Control sizeCard = BuildSizeGroup();
            afterSalesEditor = new AfterSalesEditor { Dock = DockStyle.Fill };
            afterSalesEditor.Edited += OnAnyChange;
            barcodeGroup = BuildBarcodeGroup();
            textGroup = BuildTextGroup();
            textTransformGroup = BuildTextTransformGroup();

            sections = new Control[] { templateList, dataCard, sizeCard, barcodeGroup, textGroup, textTransformGroup, afterSalesEditor };

            // 统一行距：同一行的控件保持同行，行间距拉开；卡片按内容高度收口。
            foreach (Control card in new Control[] { dataCard, sizeCard, barcodeGroup, textGroup, textTransformGroup })
            {
                int bottom = UiPolish.SpreadRows(card, 34, 16);
                card.Dock = DockStyle.Fill;
                card.Height = Math.Max(160, bottom + 22);
            }
            ((ThemeCard)templateList).Subtitle = UiText.Get("本机 template 目录中的模板");
            ((ThemeCard)dataCard).Subtitle = UiText.Get("条码内容、料号、MO 与份数");
            ((ThemeCard)sizeCard).Subtitle = UiText.Get("单张尺寸、拼数、微调与末版");
            ((ThemeCard)barcodeGroup).Subtitle = UiText.Get("条宽、高度、边距与静区");
            ((ThemeCard)textGroup).Subtitle = UiText.Get("各文字字号、基线、加粗与日期");
            ((ThemeCard)textTransformGroup).Subtitle = UiText.Get("横向 / 纵向缩放与字间距");
            UiPolish.LayoutEmbeddedPanel(afterSalesInputs, 18, 36, 528, 12);
            dataCard.Resize += delegate
            {
                if (afterSalesInputs != null) afterSalesInputs.Width = Math.Max(320, dataCard.Width - 36);
            };

            // ---- 分区宿主：业务数据（打印数据 / 售后版式）、版式编辑（尺寸 / 条码 / 文字 / 缩放）----
            // ---- 分区宿主：业务数据（打印数据 / 售后版式）、版式编辑（尺寸 / 条码 / 文字 / 缩放）----
            businessHost = BuildSectionHost(BusinessSections, new[] { UiText.Get("打印数据"), UiText.Get("售后版式") }, out businessStack, out businessSegments);
            designHost = BuildSectionHost(DesignSections, new[] { UiText.Get("尺寸与拼版"), UiText.Get("条码"), UiText.Get("文字与字号"), UiText.Get("缩放与字距") }, out designStack, out designSegments);
            businessSegments.SelectionChanged = delegate(int i) { ShowSection(BusinessSections[i]); };
            designSegments.SelectionChanged = delegate(int i) { ShowSection(DesignSections[i]); };

            sections[0].Dock = DockStyle.Fill;
            contentHost.Controls.Add(templateList);
            contentHost.Controls.Add(businessHost);
            contentHost.Controls.Add(designHost);
            for (int i = 1; i < sections.Length; i++)
            {
                sections[i].Dock = DockStyle.Fill;
                bool business = Array.IndexOf(BusinessSections, i) >= 0;
                (business ? businessStack : designStack).Controls.Add(sections[i]);
                sections[i].Visible = false;
            }
            sections[0].Visible = false;
            businessHost.Visible = false;
            designHost.Visible = false;
            nav.AddItem("模", "模板库");
            nav.AddItem("①", "业务数据");
            nav.AddItem("②", "版式编辑");
            nav.AddItem("⚙", "设置");
            nav.AddItem("↗", "远程打印");
            nav.EnableOrdering("legacy");

            // ---- 右侧：预览（缩放入口 + 画面状态）+ 作业信息 ----
            TableLayoutPanel stack = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, Margin = new Padding(0) };
            stack.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            stack.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            stack.RowStyles.Add(new RowStyle(SizeType.Absolute, 132F));

            var previewBox = new ThemeCard(UiText.Get("打印预览"))
            {
                Dock = DockStyle.Fill, Margin = new Padding(0), Padding = new Padding(12, 36, 12, 12)
            };
            var previewLayout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, BackColor = Theme.Surface, Margin = Padding.Empty };
            previewLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            previewLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            previewLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            previewLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 30F));
            previewSurface = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Canvas, Padding = new Padding(1) };
            previewSurface.Paint += PaintPreviewEmpty;
            picPreview = new PointPreviewPictureBox { Dock = DockStyle.Fill, SizeMode = PictureBoxSizeMode.Zoom, BackColor = Theme.Canvas };
            previewSurface.Controls.Add(picPreview);
            zoomBar = new ThemeZoomBar();
            chkGuides = new CheckBox { AutoSize = true, Text = UiText.Get("显示静区和文字框（仅预览）") };
            chkGuides.CheckedChanged += OnAnyChange;
            chkReference = new CheckBox { Name = "showDesignReference", AutoSize = true, Text = UiText.Get("原稿轮廓（紫）") };
            chkReference.CheckedChanged += OnAnyChange;
            btnRestoreObject = new ThemeButton(UiText.Get("还原所选排版"), ThemeButtonKind.Ghost) { Width = 118, Name = "restoreReferenceObject", Margin = new Padding(6, 0, 6, 0), Height = 28 };
            btnRestoreObject.Click += delegate { RestoreReferenceObject(); };
            lblReference = new Label { Name = "referenceReadout", AutoSize = true, ForeColor = Color.MediumVioletRed, Margin = new Padding(3, 4, 0, 4) };
            var previewHead = new ThemeWrapRow();
            previewHead.Controls.Add(lblPreviewMeta);
            previewHead.Controls.Add(zoomBar);
            previewHead.Controls.Add(chkGuides);
            previewHead.Controls.Add(chkReference);
            previewHead.Controls.Add(btnRestoreObject);
            previewHead.Controls.Add(lblReference);
            var previewFoot = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, BackColor = Theme.Surface, Margin = Padding.Empty };
            previewFoot.Controls.Add(previewState);
            previewLayout.Controls.Add(previewHead, 0, 0);
            previewLayout.Controls.Add(previewSurface, 0, 1);
            previewLayout.Controls.Add(previewFoot, 0, 2);
            previewBox.Controls.Add(previewLayout);

            zoomBar.ZoomOutRequested = delegate { ZoomPreviewBy(0.8); };
            zoomBar.ZoomInRequested = delegate { ZoomPreviewBy(1.25); };
            zoomBar.FitRequested = delegate { previewFit = true; ApplyPreviewZoom(); };
            zoomBar.ActualSizeRequested = delegate { previewFit = false; previewScale = 1; ApplyPreviewZoom(); };
            zoomBar.OpenRequested = OpenZoomWindow;
            previewSurface.Resize += delegate { if (previewFit) ApplyPreviewZoom(); };
            previewSurface.MouseWheel += PreviewWheel;
            picPreview.MouseWheel += PreviewWheel;

            var infoCard = new ThemeCard(UiText.Get("作业信息"))
            {
                Dock = DockStyle.Fill, Margin = new Padding(0, 10, 0, 0), Padding = new Padding(12, 32, 12, 8)
            };
            lblInfo = new Label
            {
                Dock = DockStyle.Fill, Text = "", ForeColor = Theme.TextSecondary, Font = Theme.Regular(8.5F),
                AutoSize = false, TextAlign = ContentAlignment.TopLeft, AutoEllipsis = true
            };
            infoCard.Controls.Add(lblInfo);

            stack.Controls.Add(previewBox, 0, 0);
            stack.Controls.Add(infoCard, 0, 1);
            right.Controls.Add(stack);

            // ---- 中间工作区：当前模板标题 + 分区卡片 ----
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
            heading.Controls.Add(currentTemplateLabel, 1, 0);

            var columns = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 2, Margin = Padding.Empty, BackColor = Theme.Background };
            columns.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 568));
            columns.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            columns.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            columns.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            columns.Controls.Add(heading, 0, 0);
            columns.SetColumnSpan(heading, 2);
            columns.Controls.Add(contentHost, 0, 1);
            columns.Controls.Add(right, 1, 1);

            var body = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = Padding.Empty, BackColor = Theme.Background };
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, GenericEditorPage.NavWidth));
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            body.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            var work = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Background, Padding = new Padding(14, 8, 16, 6) };
            work.Controls.Add(columns);
            body.Controls.Add(nav, 0, 0);
            body.Controls.Add(work, 1, 0);

            var main = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, Margin = Padding.Empty, BackColor = Theme.Background };
            main.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            main.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            main.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            main.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            var submitHost = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, WrapContents = false, BackColor = Theme.Background, Margin = Padding.Empty, Padding = new Padding(30, 0, 16, 6) };
            submitHost.Controls.Add(submitState);
            var footerHost = new Panel { Dock = DockStyle.Fill, AutoSize = true, BackColor = Theme.Background, Padding = new Padding(30, 0, 16, 8) };
            footerHost.Controls.Add(BuildActionBar());
            main.Controls.Add(body, 0, 0);
            main.Controls.Add(submitHost, 0, 1);
            main.Controls.Add(footerHost, 0, 2);

            // 先加 Fill，再加 Top：Dock 按倒序生效，顶栏才能占满整宽
            legacyPage.Controls.Add(main);
            legacyPage.Controls.Add(top);
            Controls.Add(legacyPage);
            InitializePointEditor();
            Theme.Apply(this);
            LoadPrinters();
            ShowSection(1);
            SetSubmitStatus(UiText.Get("尚未提交打印"), ThemeTone.Neutral);
        }

        /// <summary>分区宿主：一个分段条 + 下方卡片区（业务数据 / 版式编辑各自一组）。</summary>
        private Panel BuildSectionHost(int[] sectionIndexes, string[] captions, out Panel stack, out ThemeSegments segments)
        {
            var host = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Background };
            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, BackColor = Theme.Background, Margin = Padding.Empty };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            segments = new ThemeSegments { Margin = new Padding(0, 0, 0, 6) };
            for (int i = 0; i < captions.Length; i++)
            {
                int section = sectionIndexes[i];
                segments.Add(captions[i]);
                segments.SetItemEnabled(i, section != 6);   // 售后版式只在售后模板可用
            }
            stack = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Background };
            layout.Controls.Add(segments, 0, 0);
            layout.Controls.Add(stack, 0, 1);
            host.Controls.Add(layout);
            return host;
        }

        /// <summary>底部操作区：打印机、纸型、数量和主打印按钮放在同一处。</summary>
        private Control BuildActionBar()
        {
            var bar = new TableLayoutPanel
            {
                Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 1, RowCount = 2,
                Padding = new Padding(12, 8, 12, 8), BackColor = Theme.Surface, Margin = Padding.Empty
            };
            bar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            var line = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 3, RowCount = 1, BackColor = Theme.Surface, Margin = Padding.Empty };
            line.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            line.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            line.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            var destination = new FlowLayoutPanel { AutoSize = true, WrapContents = false, BackColor = Theme.Surface, Margin = Padding.Empty };
            destination.Controls.Add(new Label
            {
                Text = UiText.Get("打印机"), Width = 48, Height = 32, TextAlign = ContentAlignment.MiddleLeft,
                ForeColor = Theme.TextSecondary, Margin = new Padding(2, 0, 4, 0)
            });
            cboPrinter = new ComboBox { Width = 236, DropDownStyle = ComboBoxStyle.DropDownList, Margin = new Padding(0, 5, 8, 0) };
            cboPrinter.SelectedIndexChanged += delegate { OnAnyChange(null, EventArgs.Empty); OnPrinterChanged(); };
            destination.Controls.Add(cboPrinter);
            AddToolbarButton(destination, UiText.Get("刷新"), 58, LoadPrinters);
            AddToolbarButton(destination, UiText.Get(UiText.IsEnglish ? "打印机中心短标题" : "打印机中心"), 104, ShowPrinterCenter).Name = "showPrinterCenter";
            var actions = new FlowLayoutPanel { AutoSize = true, WrapContents = false, BackColor = Theme.Surface, Margin = Padding.Empty };
            btnTest = AddToolbarButton(actions, UiText.Get("测试打印 1 张"), 116, () => DoPrint(1, 0));
            AddToolbarButton(actions, UiText.Get("导出…"), 90, ExportTemplate);
            AddToolbarButton(actions, UiText.Get("自检卡"), 68, PrintTestCard);
            btnPrint = new ThemeButton(UiText.Get("打印"), ThemeButtonKind.Primary)
            {
                Width = 108, Height = ThemeButton.PrimaryHeight, Margin = new Padding(8, 0, 0, 0), TabIndex = 0
            };
            btnPrint.Click += delegate { DoPrint((int)numCopies.Value, SerialStep); };
            actions.Controls.Add(btnPrint);
            line.Controls.Add(destination, 0, 0);
            line.Controls.Add(actions, 2, 0);
            var chips = new FlowLayoutPanel { AutoSize = true, WrapContents = true, BackColor = Theme.Surface, Margin = new Padding(0, 6, 0, 0) };
            chips.Controls.Add(sizeChip);
            chips.Controls.Add(countChip);
            AddToolbarButton(chips, UiText.Get("打印历史"), 92, () => PrintHistoryDialog.ShowFor(this)).Name = "showPrintHistory";
            AddToolbarButton(chips, UiText.Get("恢复草稿"), 92, ShowDraftRecovery).Name = "showDraftRecovery";
            AddToolbarButton(chips, UiText.Get("备份与诊断"), 104, ShowMaintenance).Name = "showMaintenance";
            AddToolbarButton(chips, UiText.Get("Excel/CSV 批量…"), 130, ShowBatchPrint).Name = "showBatchPrint";
            bar.Controls.Add(line, 0, 0);
            bar.Controls.Add(chips, 0, 1);
            sizeChip.Margin = new Padding(0, 0, 8, 0);
            countChip.Margin = Padding.Empty;
            return bar;
        }

        /// <summary>切换分区：一次只显示一张卡片，导航与分段条同步。</summary>
        private void ShowSection(int index)
        {
            if (sections == null || index < 0 || index >= sections.Length) return;
            for (int i = 0; i < sections.Length; i++) sections[i].Visible = i == index;
            bool business = index == 1 || index == 6;
            bool design = index >= 2 && index <= 5;
            if (businessHost != null) businessHost.Visible = business;
            if (designHost != null) designHost.Visible = design;
            if (business) lastBusiness = index;
            if (design) lastDesign = index;
            if (nav != null) nav.SelectQuiet(index == 0 ? 0 : business ? 1 : 2);
            if (businessSegments != null) businessSegments.SelectQuiet(Array.IndexOf(BusinessSections, index));
            if (designSegments != null) designSegments.SelectQuiet(Array.IndexOf(DesignSections, index));
        }

        /// <summary>设置独立打开，关闭后保留当前工作区和标签状态。</summary>
        private void ShowGroup(int group)
        {
            switch (group)
            {
                case 0: ShowSection(0); break;
                case 1: ShowSection(SectionAvailable(lastBusiness, BusinessSections) ? lastBusiness : FirstAvailable(BusinessSections)); break;
                case 2: ShowSection(SectionAvailable(lastDesign, DesignSections) ? lastDesign : FirstAvailable(DesignSections)); break;
                case 3:
                    int previous = sections[0].Visible ? 0 : businessHost.Visible ? 1 : 2;
                    try { StationInterfaceSettingsDialog.ShowFor(this); }
                    finally { nav.SelectQuiet(previous); }
                    break;
                case 4:
                    int remotePrevious = sections[0].Visible ? 0 : businessHost.Visible ? 1 : 2;
                    try { RemotePrintDialog.ShowFor(this); }
                    finally { nav.SelectQuiet(remotePrevious); }
                    break;
            }
        }

        private bool SectionAvailable(int index, int[] group)
        {
            if (Array.IndexOf(group, index) < 0) return false;
            ThemeSegments segments = group == BusinessSections ? businessSegments : designSegments;
            int at = Array.IndexOf(group, index);
            return segments == null || segments.ItemEnabled(at);
        }

        private int FirstAvailable(int[] group)
        {
            foreach (int index in group) if (SectionAvailable(index, group)) return index;
            return group[0];
        }

        /// <summary>模板类型决定哪些分区可用；不可用的分区从分段条里置灰。</summary>
        private void SetSectionEnabled(int index, bool enabled)
        {
            int business = Array.IndexOf(BusinessSections, index);
            if (business >= 0 && businessSegments != null)
            {
                businessSegments.SetItemEnabled(business, enabled);
                if (!enabled && sections != null && sections[index].Visible) ShowGroup(1);
                return;
            }
            int design = Array.IndexOf(DesignSections, index);
            if (design >= 0 && designSegments != null)
            {
                designSegments.SetItemEnabled(design, enabled);
                if (!enabled && sections != null && sections[index].Visible) ShowGroup(2);
            }
        }

        private void ShowPrinterCenter()
        {
            if (showingGeneric && genericEditor != null) { genericEditor.ShowPrinterCenter(); return; }
            try { PrinterCenterDialog.ShowFor(this, HasActiveDocument ? ReadSpec().Clone() : null, cboPrinter?.SelectedItem as string); }
            catch (Exception ex) { MessageBox.Show(this, UiText.Get(ex.Message), UiText.Get("打印机中心"), MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        }

        private void ShowBatchPrint()
        {
            try {
                var current = ReadSpec();
                var design = current.GenericLayout != null ? current.Clone() : LegacyGenericAdapter.Convert(current, out _);
                BatchPrintDialog.ShowFor(this, design, string.IsNullOrEmpty(activeTemplatePath) ? UiText.Get("当前模板") : Path.GetFileNameWithoutExtension(activeTemplatePath),
                    cboPrinter.SelectedItem as string);
            } catch (Exception ex) { MessageBox.Show(this, UiText.Get(ex.Message), UiText.Get("批量打印"), MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        }

        private void ShowMaintenance()
        {
            MaintenanceDialog.ShowFor(this,
                showingWorkspace && !workspaceOpen ? null : TemplateCatalog.Root,
                cboPrinter?.SelectedItem as string);
        }

        private void SetSubmitStatus(string text, ThemeTone tone)
        {
            if (tone == ThemeTone.Success && !string.IsNullOrEmpty(PrintHistoryStore.LastWarning))
            {
                text += " · " + UiText.Get(PrintHistoryStore.LastWarning);
                tone = ThemeTone.Warning;
            }
            if (submitState != null) submitState.Show(text, tone);
        }

        private void SetPreviewState(string text, ThemeTone tone)
        {
            if (previewState != null) previewState.Show(text, tone);
        }

        private void UpdatePreviewMeta()
        {
            if (lblPreviewMeta == null || _template == null) return;
            lblPreviewMeta.Text = (previewFit ? UiText.Get("适应窗口") : string.Format(UiText.Get("{0}% 缩放"), (int)Math.Round(previewScale * 100)))
                + string.Format("　·　{0:0.##} × {1:0.##} mm", _template.PageWidthMm, _template.LabelHeightMm)
                + (_bmp == null ? "" : string.Format("　·　{0} × {1} px", _bmp.Width, _bmp.Height));
        }

        /// <summary>放大查看：复用当前预览位图，支持适应窗口 / 原图像素与 Esc 关闭。</summary>
        private void OpenZoomWindow()
        {
            if (_bmp == null || _template == null)
            {
                SetPreviewState(UiText.Get("没有可放大的预览图"), ThemeTone.Neutral);
                return;
            }
            string subtitle = string.Format("{0:0.##} × {1:0.##} mm · {2} dpi", _template.PageWidthMm, _template.LabelHeightMm, _template.PreviewDpi);
            ThemeZoomWindow.Open(this, _bmp, subtitle, zoomBar.OpenButton);
        }

        /// <summary>换模板/重绘前清掉上一张预览，避免旧画面被当成新模板。</summary>
        private void ClearPreviewState(string reason)
        {
            Bitmap old = _bmp; _bmp = null;
            picPreview.Image = null;
            if (old != null) old.Dispose();
            SetPointPreview(null, null);
            zoomBar.SetReadout("—");
            zoomBar.SetOpenEnabled(false);
            SetPreviewState(reason, ThemeTone.Neutral);
            UpdatePreviewMeta();
        }

        /// <summary>纸型与数量摘要：核实过的驱动纸型标「驱动纸型」，否则标「模板尺寸」。</summary>
        private void RefreshTargetSummary()
        {
            if (sizeChip == null || _template == null || cboPrinter == null) return;
            string queue = cboPrinter.SelectedItem as string;
            if (cboPrinter.Items.Count == 0)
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
                sizeChip.Show(string.Format(UiText.Get("模板尺寸 {0:0.##} × {1:0.##} mm · 驱动纸型未核实"), _template.PageWidthMm, _template.LabelHeightMm),
                    ThemeTone.Neutral);
            }
            int count = numCopies == null ? 0 : (int)numCopies.Value;
            countChip.Show(_template.RepeatAcross
                ? string.Format(UiText.Get("数量 {0} 份 · 每份一整版"), count)
                : _template.LabelsAcross > 1
                    ? string.Format(UiText.Get("数量 {0} 张 · 横向 {1} 拼"), count, _template.LabelsAcross)
                    : string.Format(UiText.Get("数量 {0} 张"), count), ThemeTone.Neutral);
            if (btnPrint != null) btnPrint.Enabled = cboPrinter.Items.Count > 0;
            targetTip.SetToolTip(cboPrinter, string.IsNullOrEmpty(queue) ? UiText.Get("没有可用的 Windows 打印机队列") : queue);
        }

        private string CheckKey()
        {
            string queue = cboPrinter == null ? "" : cboPrinter.SelectedItem as string ?? "";
            return (_template == null ? "" : _template.PageWidthMm.ToString("F3") + "|" + _template.LabelHeightMm.ToString("F3") +
                "|" + _template.PrintRotationDegrees + "|" + _template.UseProgramPaperSize) + "|" + queue;
        }

        private bool CachedCheckMatches()
        {
            return cachedCheck != null && _template != null && cachedCheckKey == CheckKey();
        }

        /// <summary>核实驱动纸型：换打印机、换模板、点刷新时各做一次，输入和重绘不反复探测。</summary>
        private void ProbePaper()
        {
            if (_template == null || cboPrinter == null) return;
            string queue = cboPrinter.SelectedItem as string;
            if (string.IsNullOrEmpty(queue)) { cachedCheck = null; cachedCheckKey = null; return; }
            if (CachedCheckMatches()) return;
            try
            {
                cachedCheck = PrinterProbe.Inspect(_template, queue, numCopies == null ? 1 : (int)numCopies.Value);
                cachedCheckKey = CheckKey();
            }
            catch (Exception)
            {
                cachedCheck = null; cachedCheckKey = null;
            }
        }

        private void OnPrinterChanged()
        {
            cachedCheck = null; cachedCheckKey = null;
            ProbePaper();
            RefreshTargetSummary();
        }

        /// <summary>
        /// 「使用驱动默认纸型」改动：作废预检缓存，按新配置重新核实驱动纸型与适配比例。
        /// 勾选 = 模板配置 UseProgramPaperSize=false。
        /// </summary>
        private void OnDriverPaperChanged(object sender, EventArgs e)
        {
            if (_loading || _template == null) return;
            _template.UseProgramPaperSize = !chkUseDriverPaper.Checked;
            cachedCheck = null; cachedCheckKey = null;
            ProbePaper();
            RefreshTargetSummary();
            OnAnyChange(sender, e);
            SetSubmitStatus(chkUseDriverPaper.Checked
                ? UiText.Get("已改为使用驱动默认纸型：整版放不下时等比缩小。")
                : UiText.Get("已改为按模板尺寸请求纸型：原尺寸打印。"), ThemeTone.Info);
        }

        private Button NavFooterButton(string text, Action action)
        {
            var button = new ThemeButton(text, ThemeButtonKind.Sidebar) { Height = 34, Margin = new Padding(0, 0, 0, 6) };
            button.Click += delegate { action(); };
            return button;
        }

        private Panel BuildToolbar()
        {
            var top = new TableLayoutPanel
            {
                Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
                ColumnCount = 1, RowCount = 1, Padding = new Padding(18, 9, 18, 9), BackColor = Theme.Surface
            };
            top.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

            var head = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 3, RowCount = 1, Margin = Padding.Empty };
            head.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            head.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            head.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            var brand = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, WrapContents = false, Margin = Padding.Empty };
            var logo = new PictureBox
            {
                Image = BrandAssets.LogoImage, SizeMode = PictureBoxSizeMode.Zoom,
                Size = new Size(30, 30), Margin = new Padding(0, 3, 10, 0), BackColor = Theme.Surface
            };
            brand.Controls.Add(logo);
            brand.Controls.Add(new Label
            {
                Text = "bearlp", Font = Theme.Bold(15F), ForeColor = Theme.Text, AutoSize = true,
                Margin = new Padding(0, 6, 12, 0)
            });
            brand.Controls.Add(new Label
            {
                Text = UiText.Get("厂内标签打印 · 模板与 Windows 队列"), Font = Theme.Regular(8.5F),
                ForeColor = Theme.TextSecondary, AutoSize = true, Margin = new Padding(0, 14, 0, 0)
            });
            head.Controls.Add(brand, 0, 0);
            var versionButton = new ThemeButton(UiText.Get("版本")) { Name = "showVersion", AutoSize = true, Margin = new Padding(6, 3, 0, 0) };
            versionButton.Click += (s,e) => MessageBox.Show(this, Program.BuildDescription, "bearlp");
            brand.Controls.Add(versionButton);
            brand.Controls.SetChildIndex(versionButton, 2);
            currentTemplateLabel = new ThemeChip(UiText.Get("当前模板")) { Anchor = AnchorStyles.Right, Margin = new Padding(0, 8, 14, 0) };
            head.Controls.Add(currentTemplateLabel, 1, 0);
            var templateActions = ToolbarRow();
            templateActions.WrapContents = false;
            templateActions.AutoSize = true;
            templateActions.Margin = new Padding(0, 4, 0, 0);
            var workspaceButton = AddToolbarButton(templateActions, UiText.Get("模板目录…"), 104, ShowWorkspaceMenu);
            workspaceButton.Name = "workspaceMenu";
            AddToolbarButton(templateActions, UiText.Get("编辑为通用副本…"), 148, EditGenericCopy);
            AddToolbarButton(templateActions, UiText.Get("新建通用模板"), 112, () => { if (CanLeave()) ShowGeneric(p => p.StartBlank()); });
            AddToolbarButton(templateActions, UiText.Get("导入模板…"), 100, () => templateList.ImportTemplate());
            AddToolbarButton(templateActions, UiText.Get("模板另存为…"), 104, () => SaveTemplateAs());
            AddToolbarButton(templateActions, UiText.Get("保存当前模板"), 110, () => SaveCurrentTemplate());
            head.Controls.Add(templateActions, 2, 0);
            top.Controls.Add(head, 0, 0);
            return top;
        }

        private static FlowLayoutPanel ToolbarRow()
        {
            return new FlowLayoutPanel
            {
                AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Dock = DockStyle.Fill, WrapContents = true, Margin = new Padding(0, 4, 0, 0)
            };
        }

        private static Button AddToolbarButton(Control row, string label, int width, Action action,
            ThemeButtonKind kind = ThemeButtonKind.Secondary)
        {
            var button = new ThemeButton(label, kind) { Width = width, Margin = new Padding(0, 0, 8, 0) };
            button.Click += delegate { action(); };
            row.Controls.Add(button);
            return button;
        }

        private GroupBox NewGroup(string title, int height)
        {
            return new ThemeCard(title)
            {
                Width = 566,
                Height = height,
                Padding = new Padding(0),
                Margin = new Padding(0, 0, 0, 10)
            };
        }

        private static Label Lbl(string text, int x, int y, Color? color = null)
        {
            return new Label { Text = text, Location = new Point(x, y), AutoSize = true, ForeColor = color ?? Color.FromArgb(60, 60, 60) };
        }

        /// <summary>渲染下拉 ↔ (TextRenderMode, TextThickenDots)。</summary>
        private static int RenderModeToIndex(int mode, int thicken)
        {
            if (mode == 0) return 3;          // 抗锯齿
            if (thicken >= 2) return 2;
            if (thicken == 1) return 0;
            return 1;                          // 单色不加粗
        }

        private static Label Note(string text, int x, int y, int w, int h = 32)
        {
            return new Label { Text = text, Location = new Point(x, y), AutoSize = false, Size = new Size(w, h), ForeColor = Color.Gray };
        }

        private GroupBox BuildDataGroup()
        {
            GroupBox g = NewGroup(UiText.Get("① 打印数据"), 254);

            g.Controls.Add(Lbl(UiText.Get("条码内容 / HRI"), 14, 27));
            txtCode = new TextBox { Location = new Point(140, 24), Width = 388, Font = new Font("Consolas", 10F) };
            txtCode.TextChanged += OnAnyChange;
            g.Controls.Add(txtCode);

            lblPartNo = Lbl(UiText.Get("料号 (PN)"), 14, 61);
            g.Controls.Add(lblPartNo);
            txtPn = new TextBox { Location = new Point(140, 58), Width = 240 };
            txtPn.TextChanged += OnAnyChange;
            g.Controls.Add(txtPn);
            g.Controls.Add(Lbl(UiText.Get("同一 MO 内不变"), 392, 62, Color.Gray));

            lblMoNo = Lbl(UiText.Get("MO 号"), 14, 95);
            g.Controls.Add(lblMoNo);
            txtMo = new TextBox { Location = new Point(140, 92), Width = 240 };
            txtMo.TextChanged += OnAnyChange;
            g.Controls.Add(txtMo);

            g.Controls.Add(Lbl(UiText.Get("生产日期"), 14, 129));
            txtDate = new TextBox { Location = new Point(140, 126), Width = 140 };
            txtDate.TextChanged += OnAnyChange;
            g.Controls.Add(txtDate);
            Button btnToday = new Button { Text = UiText.Get("今天"), Location = new Point(288, 125), Width = 56, Height = 25 };
            btnToday.Click += delegate { txtDate.Text = DateTime.Today.ToString("yyyy-MM-dd"); };
            g.Controls.Add(btnToday);
            g.Controls.Add(Lbl(UiText.Get("也可输 2026/10/14，留空不打"), 352, 130, Color.Gray));

            factoryInputs = new Control[g.Controls.Count];
            g.Controls.CopyTo(factoryInputs, 0);
            afterSalesInputs = new Panel { Location = new Point(8, 21), Size = new Size(530, 136) };
            afterSalesInputs.Controls.Add(Lbl(UiText.Get("售后链接 / 二维码内容"), 6, 6));
            txtQrContent = new TextBox { Location = new Point(132, 3), Width = 388 };
            afterSalesInputs.Controls.Add(Lbl("SKU", 6, 40));
            txtSku = new TextBox { Location = new Point(132, 37), Width = 300 };
            afterSalesInputs.Controls.Add(Lbl("SN", 6, 74));
            txtSn = new TextBox { Location = new Point(132, 71), Width = 300 };
            foreach (TextBox field in new[] { txtQrContent, txtSku, txtSn })
            {
                afterSalesInputs.Controls.Add(field);
                field.TextChanged += OnAnyChange;
            }
            afterSalesInputs.Controls.Add(Note(UiText.Get("输入完整的售后链接或二维码原文，SKU 和 SN 显示在标签右侧。"), 6, 107, 514, 22));
            g.Controls.Add(afterSalesInputs);

            lblCopies = Lbl(UiText.Get("打印张数"), 14, 168);
            g.Controls.Add(lblCopies);
            numCopies = new NumericUpDown { Location = new Point(140, 165), Width = 68, Minimum = 1, Maximum = 9999, Value = 1, TextAlign = HorizontalAlignment.Right };
            numCopies.ValueChanged += OnAnyChange;
            g.Controls.Add(numCopies);

            g.Controls.Add(Lbl(UiText.Get("步长"), 318, 169, Color.Gray));
            chkIncrement = new CheckBox { Text = UiText.Get("尾部流水递增"), Location = new Point(224, 166), AutoSize = true, Checked = true };
            chkIncrement.CheckedChanged += delegate { numStep.Enabled = chkIncrement.Checked; OnAnyChange(null, EventArgs.Empty); };
            g.Controls.Add(chkIncrement);

            numStep = new NumericUpDown { Location = new Point(352, 165), Width = 60, Minimum = 1, Maximum = 100, Value = 1, TextAlign = HorizontalAlignment.Right };
            numStep.ValueChanged += OnAnyChange;
            numStep.Enabled = chkIncrement.Checked;
            g.Controls.Add(numStep);

            lblCountHint = Note("", 14, 196, 510, 20);
            g.Controls.Add(lblCountHint);
            lblDataHint = Note("", 14, 222, 510, 20);
            g.Controls.Add(lblDataHint);
            return g;
        }

        private GroupBox BuildSizeGroup()
        {
            GroupBox g = NewGroup(UiText.Get("② 标签尺寸 / 拼版"), 232);

            g.Controls.Add(Lbl(UiText.Get("单张 宽 × 高"), 14, 27));
            numW = Num(g, new Point(112, 24), 62, 10, 300, 1, 50);
            g.Controls.Add(Lbl("×", 180, 28));
            numH = Num(g, new Point(194, 24), 62, 5, 300, 1, 22);

            g.Controls.Add(Lbl(UiText.Get("预览分辨率"), 294, 27));
            cboDpi = new ComboBox { Location = new Point(378, 24), Width = 96, DropDownStyle = ComboBoxStyle.DropDown };
            cboDpi.Items.AddRange(new object[] { "203", "300", "600" });
            cboDpi.Text = "300";
            cboDpi.TextChanged += OnAnyChange;
            g.Controls.Add(cboDpi);

            g.Controls.Add(Lbl(UiText.Get("位置微调"), 14, 61));
            g.Controls.Add(Lbl("X", 86, 62));
            numOffX = Num(g, new Point(102, 58), 62, -30, 30, 1, 0);
            g.Controls.Add(Lbl("Y", 172, 62));
            numOffY = Num(g, new Point(188, 58), 62, -30, 30, 1, 0);

            chkFrame = new CheckBox { Text = UiText.Get("显示标定边框"), Location = new Point(294, 60), AutoSize = true };
            chkFrame.CheckedChanged += OnAnyChange;
            g.Controls.Add(chkFrame);

            g.Controls.Add(Lbl(UiText.Get("横向拼数"), 14, 95));
            numAcross = Num(g, new Point(112, 92), 62, 1, 6, 0, 2);
            g.Controls.Add(Lbl(UiText.Get("列间距"), 190, 96));
            numGap = Num(g, new Point(250, 92), 56, 0, 20, 1, 0);

            // 纸张比版面大时（A4、整张纸等），内容尺寸不变，只决定摆在哪
            g.Controls.Add(Lbl(UiText.Get("大纸摆放"), 318, 96));
            cboPageAlign = new ComboBox { Location = new Point(384, 92), Width = 126, DropDownStyle = ComboBoxStyle.DropDownList };
            cboPageAlign.Items.AddRange(new object[] { UiText.Get("左上"), UiText.Get("水平居中"), UiText.Get("居中") });
            cboPageAlign.SelectedIndex = 0;
            cboPageAlign.SelectedIndexChanged += OnAnyChange;
            g.Controls.Add(cboPageAlign);

            lblPageSize = new Label { Location = new Point(14, 126), AutoSize = true, ForeColor = Color.FromArgb(0, 100, 160) };
            g.Controls.Add(lblPageSize);

            // 一版必须填满：2 拼只打 1 张时，右格复用第 1 张，不能留白
            chkFillLast = new CheckBox
            {
                Text = UiText.Get("末版补满（张数不足一版时复用上一张）"),
                Location = new Point(14, 146),
                AutoSize = true,
                Checked = true
            };
            chkFillLast.CheckedChanged += OnAnyChange;
            g.Controls.Add(chkFillLast);

            // 勾选 = 模板配置 UseProgramPaperSize=false：沿用队列默认纸型，整版放不下就等比缩小
            chkUseDriverPaper = new CheckBox
            {
                Name = "useDriverPaper",
                Text = UiText.Get("使用驱动默认纸型"),
                Location = new Point(14, 166),
                AutoSize = true
            };
            chkUseDriverPaper.CheckedChanged += OnDriverPaperChanged;
            g.Controls.Add(chkUseDriverPaper);

            lblSizeHint = Note("", 14, 190, 510, 20);
            g.Controls.Add(lblSizeHint);
            g.Controls.Add(Note(UiText.Get("勾选后按所选队列的默认纸型打印，整版放不下时等比缩小；缩小后条码不满足渲染要求会在入队前拦截。"), 14, 210, 510, 20));
            g.Controls.Add(Note(UiText.Get("按模板尺寸打印时，纸比版面大也按毫米原尺寸输出，只决定摆在哪，绝不缩放。"), 14, 230, 510, 20));
            return g;
        }

        private GroupBox BuildBarcodeGroup()
        {
            GroupBox g = NewGroup(UiText.Get("③ 条码 (Code 128)"), 176);

            g.Controls.Add(Lbl(UiText.Get("最窄条宽"), 14, 27));
            numBarDots = Num(g, new Point(112, 24), 70, 0, 12, 0, 0);
            g.Controls.Add(Lbl(UiText.Get("点（0 = 自动）"), 190, 28, Color.Gray));

            g.Controls.Add(Lbl(UiText.Get("条码高度"), 294, 27));
            numBarH = Num(g, new Point(378, 24), 78, 1, 60, 1, 7.2);
            g.Controls.Add(Lbl("mm", 462, 28));

            g.Controls.Add(Lbl(UiText.Get("左边距 / 右边距 / 上边距"), 14, 61));
            numBarLeft = Num(g, new Point(196, 58), 62, 0, 100, 1, 5.0);
            numBarRight = Num(g, new Point(268, 58), 62, 0, 100, 1, 2.0);
            numBarTop = Num(g, new Point(340, 58), 62, 0, 100, 1, 1.6);

            g.Controls.Add(Lbl(UiText.Get("静区(模块)"), 14, 95));
            numQuiet = Num(g, new Point(112, 92), 62, 0, 40, 0, 10);

            g.Controls.Add(Lbl(UiText.Get("对齐"), 196, 95));
            cboAlign = new ComboBox { Location = new Point(240, 92), Width = 90, DropDownStyle = ComboBoxStyle.DropDownList };
            cboAlign.Items.AddRange(new object[] { UiText.Get("左对齐"), UiText.Get("居中") });
            cboAlign.SelectedIndex = 0;
            cboAlign.SelectedIndexChanged += OnAnyChange;
            g.Controls.Add(cboAlign);

            g.Controls.Add(Note(UiText.Get("300dpi 下 2 点 = 0.169mm；条宽取整数点，程序自动选最大整数点。"), 14, 122, 510, 20));
            return g;
        }

        private GroupBox BuildTextGroup()
        {
            GroupBox g = NewGroup(UiText.Get("④ 文字与字号"), 310);

            g.Controls.Add(Lbl(UiText.Get("字体"), 14, 27));
            cboFont = new ComboBox { Location = new Point(52, 24), Width = 160, DropDownStyle = ComboBoxStyle.DropDownList };
            List<string> fonts = new List<string>();
            using (InstalledFontCollection col = new InstalledFontCollection())
            {
                foreach (FontFamily ff in col.Families) fonts.Add(ff.Name);
            }
            fonts.Sort(StringComparer.CurrentCulture);
            cboFont.Items.AddRange(fonts.ToArray());
            cboFont.SelectedIndexChanged += OnAnyChange;
            g.Controls.Add(cboFont);

            g.Controls.Add(Lbl(UiText.Get("渲染"), 220, 27));
            cboRender = new ComboBox { Location = new Point(258, 24), Width = 152, DropDownStyle = ComboBoxStyle.DropDownList };
            cboRender.Items.AddRange(new object[] { UiText.Get("单色 + 加粗1点"), UiText.Get("单色 不加粗"), UiText.Get("单色 + 加粗2点"), UiText.Get("抗锯齿（不推荐）") });
            cboRender.SelectedIndex = 0;
            cboRender.SelectedIndexChanged += OnAnyChange;
            g.Controls.Add(cboRender);

            chkShowDate = new CheckBox { Text = UiText.Get("打印生产日期"), Location = new Point(418, 26), AutoSize = true, Checked = true };
            chkShowDate.CheckedChanged += OnAnyChange;
            g.Controls.Add(chkShowDate);

            // HRI
            g.Controls.Add(Lbl(UiText.Get("HRI 字号"), 14, 58));
            numHriSize = Num(g, new Point(78, 55), 56, 4, 72, 1, 11.0);
            g.Controls.Add(Lbl(UiText.Get("基线"), 142, 58));
            numHriBase = Num(g, new Point(180, 55), 56, 0, 200, 1, 11.8);
            chkHriCenter = new CheckBox { Text = UiText.Get("居中"), Location = new Point(246, 57), AutoSize = true, Checked = true };
            chkHriCenter.CheckedChanged += OnAnyChange;
            g.Controls.Add(chkHriCenter);
            chkHriFit = new CheckBox { Text = UiText.Get("宽度自适应"), Location = new Point(304, 57), AutoSize = true, Checked = true };
            chkHriFit.CheckedChanged += OnAnyChange;
            g.Controls.Add(chkHriFit);

            // PN
            g.Controls.Add(Lbl(UiText.Get("料号 字号"), 14, 92));
            numPnSize = Num(g, new Point(86, 89), 56, 4, 72, 1, 10.5);
            g.Controls.Add(Lbl(UiText.Get("基线"), 150, 92));
            numPnBase = Num(g, new Point(188, 89), 56, 0, 200, 1, 14.95);
            g.Controls.Add(Lbl(UiText.Get("左距"), 252, 92));
            numPnLeft = Num(g, new Point(286, 89), 56, 0, 100, 1, 5.0);
            chkPnBold = new CheckBox { Text = UiText.Get("加粗"), Location = new Point(350, 91), AutoSize = true, Checked = true };
            chkPnBold.CheckedChanged += OnAnyChange;
            g.Controls.Add(chkPnBold);

            // MO
            g.Controls.Add(Lbl(UiText.Get("MO 字号"), 14, 126));
            numMoSize = Num(g, new Point(86, 123), 56, 4, 72, 1, 7.5);
            g.Controls.Add(Lbl(UiText.Get("基线"), 150, 126));
            numMoBase = Num(g, new Point(188, 123), 56, 0, 200, 1, 17.6);
            g.Controls.Add(Lbl(UiText.Get("左距"), 252, 126));
            numMoLeft = Num(g, new Point(286, 123), 56, 0, 100, 1, 5.0);
            chkMoBold = new CheckBox { Text = UiText.Get("加粗"), Location = new Point(350, 125), AutoSize = true, Checked = false };
            chkMoBold.CheckedChanged += OnAnyChange;
            g.Controls.Add(chkMoBold);

            // 生产日期
            g.Controls.Add(Lbl(UiText.Get("日期 字号"), 14, 160));
            numDateSize = Num(g, new Point(86, 157), 56, 3, 72, 1, 6.0);
            g.Controls.Add(Lbl(UiText.Get("基线"), 150, 160));
            numDateBase = Num(g, new Point(188, 157), 56, 0, 200, 1, 17.6);
            g.Controls.Add(Lbl(UiText.Get("间距"), 252, 160));
            numDateGap = Num(g, new Point(286, 157), 56, 0, 60, 1, 2.0);
            cboDateAlign = new ComboBox { Location = new Point(350, 156), Width = 120, DropDownStyle = ComboBoxStyle.DropDownList };
            cboDateAlign.Items.AddRange(new object[] { UiText.Get("紧跟 MO"), UiText.Get("固定左边距"), UiText.Get("右对齐条码") });
            cboDateAlign.SelectedIndex = 0;
            cboDateAlign.SelectedIndexChanged += OnAnyChange;
            g.Controls.Add(cboDateAlign);

            g.Controls.Add(Lbl(UiText.Get("日期前缀"), 14, 194));
            txtDateLabel = new TextBox { Location = new Point(86, 191), Width = 128 };
            txtDateLabel.TextChanged += OnAnyChange;
            g.Controls.Add(txtDateLabel);
            g.Controls.Add(Lbl(UiText.Get("日期字体"), 222, 194));
            cboDateFont = new ComboBox { Location = new Point(282, 191), Width = 124, DropDownStyle = ComboBoxStyle.DropDown };
            cboDateFont.Items.AddRange(new object[] { "Microsoft YaHei", "SimHei", "SimSun", "Microsoft YaHei UI" });
            cboDateFont.TextChanged += OnAnyChange;
            g.Controls.Add(cboDateFont);
            cboDateFmt = new ComboBox { Location = new Point(414, 191), Width = 100, DropDownStyle = ComboBoxStyle.DropDown };
            cboDateFmt.Items.AddRange(new object[] { "yyyy-MM-dd", "yyyy/MM/dd", "yyyyMMdd", "yyyy年MM月dd日" });
            cboDateFmt.TextChanged += OnAnyChange;
            g.Controls.Add(cboDateFmt);

            g.Controls.Add(Lbl(UiText.Get("日期粗细"), 14, 224));
            cboDateThicken = new ComboBox { Location = new Point(86, 221), Width = 140, DropDownStyle = ComboBoxStyle.DropDownList };
            cboDateThicken.Items.AddRange(new object[] { UiText.Get("跟随全局"), UiText.Get("0 点（常规）"), UiText.Get("1 点（加粗）"), UiText.Get("2 点（更粗）"), UiText.Get("3 点（最粗）") });
            cboDateThicken.SelectedIndex = 0;
            cboDateThicken.SelectedIndexChanged += OnAnyChange;
            g.Controls.Add(cboDateThicken);
            chkDateBold = new CheckBox { Text = UiText.Get("字体加粗"), Location = new Point(274, 223), AutoSize = true };
            chkDateBold.CheckedChanged += OnAnyChange;
            g.Controls.Add(chkDateBold);
            g.Controls.Add(Lbl(UiText.Get("缩放和字间距见⑤"), 366, 224, Color.Gray));

            g.Controls.Add(Note(UiText.Get("位置按“文字基线”给值，换字号不上下漂；HRI 自适应会自动缩字号。"), 14, 254, 510, 20));
            g.Controls.Add(Note(UiText.Get("日期与 MO 同行，间距 0 = 紧贴；中文缺字体自动回落雅黑/黑体。"), 14, 278, 510, 20));
            return g;
        }

        private GroupBox BuildTextTransformGroup()
        {
            GroupBox g = NewGroup(UiText.Get("⑤ 各文字缩放 / 字间距"), 218);
            g.Controls.Add(Lbl(UiText.Get("对象"), 14, 28));
            g.Controls.Add(Lbl(UiText.Get("横向 ×"), 130, 28));
            g.Controls.Add(Lbl(UiText.Get("纵向 ×"), 258, 28));
            g.Controls.Add(Lbl(UiText.Get("字间距 pt"), 386, 28));

            g.Controls.Add(Lbl("HRI", 14, 59));
            numHriScaleX = Num(g, new Point(130, 55), 78, 0.5, 2.0, 2, 1.0);
            numHriScaleY = Num(g, new Point(258, 55), 78, 0.5, 2.0, 2, 1.0);
            numHriSpacing = Num(g, new Point(386, 55), 78, 0, 20, 2, 0);

            g.Controls.Add(Lbl(UiText.Get("料号 (PN)"), 14, 93));
            numPnScaleX = Num(g, new Point(130, 89), 78, 0.5, 2.0, 2, 1.0);
            numPnScaleY = Num(g, new Point(258, 89), 78, 0.5, 2.0, 2, 1.0);
            numPnSpacing = Num(g, new Point(386, 89), 78, 0, 20, 2, 0);

            g.Controls.Add(Lbl("MO", 14, 127));
            numMoScaleX = Num(g, new Point(130, 123), 78, 0.5, 2.0, 2, 1.0);
            numMoScaleY = Num(g, new Point(258, 123), 78, 0.5, 2.0, 2, 1.0);
            numMoSpacing = Num(g, new Point(386, 123), 78, 0, 20, 2, 0);

            g.Controls.Add(Lbl(UiText.Get("生产日期"), 14, 161));
            numDateScale = Num(g, new Point(130, 157), 78, 0.5, 2.0, 2, 1.0);
            numDateScaleY = Num(g, new Point(258, 157), 78, 0.5, 2.0, 2, 1.0);
            numDateSpacing = Num(g, new Point(386, 157), 78, 0, 20, 2, 0);

            g.Controls.Add(Note(UiText.Get("1.00 = 原尺寸；只改变对应文字，不改变条码。300dpi 下预览和打印使用同一设置。"), 14, 188, 510, 20));
            return g;
        }

        private NumericUpDown Num(Control parent, Point loc, int width, double min, double max, int decimals, double value)
        {
            NumericUpDown n = new NumericUpDown
            {
                Location = loc,
                Width = width,
                DecimalPlaces = decimals,
                Minimum = (decimal)min,
                Maximum = (decimal)max,
                Increment = decimals == 0 ? 1M : (decimal)Math.Pow(10, -Math.Min(decimals, 2)),
                TextAlign = HorizontalAlignment.Right
            };
            decimal v = (decimal)value;
            if (v < n.Minimum) v = n.Minimum;
            if (v > n.Maximum) v = n.Maximum;
            n.Value = v;
            n.ValueChanged += OnAnyChange;
            parent.Controls.Add(n);
            return n;
        }

        // ================= 数据绑定 =================

        private void SetTemplateIdentity(string path)
        {
            activeTemplatePath = path == null ? null : Path.GetFullPath(path);
            string kind = _template.AfterSalesQr != null ? UiText.Get("售后二维码") : UiText.Get("厂内条码");
            string source = activeTemplatePath == null ? UiText.Get("未命名模板") : TemplateCatalog.CodeFromPath(activeTemplatePath);
            currentTemplateLabel.Text = kind + " · " + source;
            if (lblTemplateName != null) lblTemplateName.Text = source;
            if (lblTemplateMeta != null)
                lblTemplateMeta.Text = kind + " · " +
                    string.Format(UiText.Get("模板尺寸 {0:0.##} × {1:0.##} mm · {2} dpi"), _template.PageWidthMm, _template.LabelHeightMm, _template.PreviewDpi) +
                    (_template.LabelsAcross > 1 ? UiText.Get("　·　横向 ") + _template.LabelsAcross + UiText.Get(" 拼") : "") +
                    (_template.RepeatAcross ? UiText.Get("　·　每份一整版") : "");
            if (!showingGeneric) Text = "bearlp · " + kind + " · " + source;
            templateList.SetCurrentTemplate(activeTemplatePath);
            RefreshTargetSummary();
        }

        private string LayoutSnapshot()
        {
            // Compare template settings only: changing business data or zoom does not edit the XML.
            using (var writer = new StringWriter(System.Globalization.CultureInfo.InvariantCulture)) {
                SnapshotSerializer.Serialize(writer, ReadSpec());
                return writer.ToString();
            }
        }

        private bool CanLeave()
        {
            if (showingWorkspace) return true;
            if (showingGeneric) return genericEditor.CanDiscard();
            return CanLeaveLegacyDraft();
        }

        private void ShowGeneric(Action<GenericEditorPage> load)
        {
            // Keep the native template list steady when only its document/preview changes.
            bool animate = !showingGeneric || genericEditor == null || !genericEditor.Visible;
            ChangePage(() => ShowGenericCore(load), animate);
        }

        private void ShowGenericCore(Action<GenericEditorPage> load)
        {
            if (genericEditor == null) {
                genericEditor = new GenericEditorPage(TryOpenTemplate, OnTemplateDeleted, true) { Visible = false };
                genericEditor.WorkspaceRequested = ShowWorkspaceMenu;
                genericEditor.TemplateRenamed = OnTemplateRenamed;
                Controls.Add(genericEditor);
                genericEditor.TextChanged += delegate { if (showingGeneric) Text = genericEditor.Text; };
            }
            load(genericEditor);
            BindGenericDraftRecovery();
            tmrPreview?.Stop();
            showingGeneric = true;
            showingWorkspace = false;
            legacyPage?.Hide();
            welcomePage?.Hide();
            genericEditor.Show();
            genericEditor.BringToFront();
            Text = genericEditor.Text;
        }

        private void EditGenericCopy()
        {
            try {
                // The new copy includes the current settings, and never overwrites its source.
                if (!CanLeave()) return;
                var design = LegacyGenericAdapter.Convert(ReadSpec(), out string warning);
                ShowGeneric(page => page.LoadConvertedCopy(design, activeTemplatePath, warning));
            } catch (Exception ex) { MessageBox.Show(this, UiText.Get(ex.Message), UiText.Get("无法转换模板"), MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        }

        private void OnTemplateDeleted(string deleted)
        {
            if (string.Equals(activeTemplatePath, deleted, StringComparison.OrdinalIgnoreCase)) {
                SetTemplateIdentity(null);
                SetSubmitStatus(UiText.Get("此模板已移除；编辑内容已保留，保存时请选择新模板名。"), ThemeTone.Warning);
            }
            genericEditor?.DetachDeleted(deleted);
        }

        private void OnTemplateRenamed(string oldPath, string newPath)
        {
            if (IsDisposed || Disposing) throw new ObjectDisposedException(nameof(MainForm));
            string previousPath = activeTemplatePath, previousTitle = Text;
            string previousLabel = currentTemplateLabel?.Text, previousName = lblTemplateName?.Text;
            Action undoGeneric = null;
            try
            {
                if (genericEditor != null && !genericEditor.IsDisposed)
                    undoGeneric = genericEditor.RetargetTemplateIdentity(oldPath, newPath);
                if (string.Equals(activeTemplatePath, oldPath, StringComparison.OrdinalIgnoreCase))
                {
                    activeTemplatePath = newPath;
                    string kind = _template.AfterSalesQr != null ? UiText.Get("售后二维码") : UiText.Get("厂内条码");
                    string code = Path.GetFileNameWithoutExtension(newPath);
                    if (currentTemplateLabel != null) currentTemplateLabel.Text = kind + " · " + code;
                    if (lblTemplateName != null) lblTemplateName.Text = code;
                    if (!showingGeneric && !showingWorkspace) Text = "bearlp · " + kind + " · " + code;
                }
            }
            catch
            {
                activeTemplatePath = previousPath;
                undoGeneric?.Invoke();
                if (!IsDisposed && !Disposing)
                {
                    if (currentTemplateLabel != null) currentTemplateLabel.Text = previousLabel;
                    if (lblTemplateName != null) lblTemplateName.Text = previousName;
                    Text = previousTitle;
                }
                throw;
            }
        }

        private void TryOpenTemplate(string path)
        {
            try { LoadTemplate(path); }
            catch (Exception ex)
            {
                pageTransition?.Cancel();
                MessageBox.Show(this, path + "\n" + UiText.Get(ex.Message), UiText.Get("无法打开模板"), MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void LoadTemplate(string path)
        {
            path = TemplateCatalog.Resolve(TemplateCatalog.CodeFromPath(path));
            LabelSpec next = Program.LoadSettings(path);
            if (!CanLeave()) return;
            if (next.GenericLayout != null)
            {
                bool firstDocumentPage = !showingGeneric || genericEditor == null;
                ShowGeneric(page => { page.LoadModel(next, path); if (firstDocumentPage) page.ShowTemplateLibrary(); });
                return;
            }
            if (next.AfterSalesQr == null)
            {
                var converted = LegacyGenericAdapter.Convert(next, out string warning);
                converted.GenericLayout.Name = Path.GetFileNameWithoutExtension(path);
                bool firstDocumentPage = !showingGeneric || genericEditor == null;
                ShowGeneric(page => { page.LoadModel(converted, path); if (firstDocumentPage) page.ShowTemplateLibrary(); });
                return;
            }
            ChangePage(() => ShowLegacyTemplate(next, path));
        }

        private void ShowLegacyTemplate(LabelSpec next, string path)
        {
            _loading = true;
            try {
                if (txtCode == null)
                {
                    BuildUi();
                    legacyPage.Scale(new SizeF(UiDpi.SystemDpi / 96F, UiDpi.SystemDpi / 96F));
                }
                ApplyToControls(next);
                ClearPreviewState(path == null ? UiText.Get("恢复草稿副本") : UiText.Get("切换模板：") + TemplateCatalog.CodeFromPath(path));
            }
            finally { _loading = false; }
            showingGeneric = false;
            showingWorkspace = false;
            welcomePage?.Hide();
            genericEditor?.Hide();
            legacyPage.Show();
            legacyPage.BringToFront();
            SetTemplateIdentity(path);
            cachedCheck = null; cachedCheckKey = null;
            ProbePaper();
            previewFit = true; previewScale = 1; ApplyPreviewZoom();
            UpdatePreview();
            savedLayout = LayoutSnapshot();
            BeginLegacyDraft();
        }

        private bool SaveTemplateAs()
        {
            try {
                string initial = activeTemplatePath == null
                    ? (_template.AfterSalesQr == null ? "厂内条码" : "售后二维码")
                    : TemplateCatalog.CodeFromPath(activeTemplatePath) + "-副本";
                string code = TemplateListPanel.AskNewCode(this, UiText.Get("另存为新模板"), initial);
                if (code == null) return false;
                string target = TemplateCatalog.PathForNew(code);
                SaveCurrentSpec(target, false);
                SetTemplateIdentity(target);
                LegacyDraftSaved();
                SetSubmitStatus(UiText.Get("已另存为 ") + code, ThemeTone.Success);
                return true;
            } catch (Exception ex) { MessageBox.Show(this, UiText.Get(ex.Message), UiText.Get("无法保存模板"), MessageBoxButtons.OK, MessageBoxIcon.Error); return false; }
        }

        private bool SaveCurrentTemplate()
        {
            if (activeTemplatePath == null) return SaveTemplateAs();
            try {
                string target = TemplateCatalog.Resolve(TemplateCatalog.CodeFromPath(activeTemplatePath));
                SaveCurrentSpec(target, true);
                LegacyDraftSaved();
                SetSubmitStatus(UiText.Get("已保存 ") + TemplateCatalog.CodeFromPath(target), ThemeTone.Success);
                return true;
            } catch (Exception ex) { MessageBox.Show(this, UiText.Get(ex.Message), UiText.Get("无法保存模板"), MessageBoxButtons.OK, MessageBoxIcon.Error); return false; }
        }

        private void SaveCurrentSpec(string path, bool overwrite)
        {
            var spec = ReadSpec();
            string error = spec.Validate();
            if (error != null) throw new InvalidDataException(error);
            spec.Save(path, overwrite);
            savedLayout = LayoutSnapshot();
        }

        private void LoadPrinters()
        {
            string keep = cboPrinter.SelectedItem as string;
            cboPrinter.Items.Clear();
            List<string> printers = PrintService.GetPrinters();
            foreach (string p in printers) cboPrinter.Items.Add(p);
            cachedCheck = null; cachedCheckKey = null;
            if (printers.Count == 0)
            {
                if (sizeChip != null) sizeChip.Show(UiText.Get("无可选打印机 · 点「刷新」重新检测"), ThemeTone.Danger);
                SetSubmitStatus(UiText.Get("未检测到 Windows 打印机队列。请先安装或连接打印机，再点「刷新」。"), ThemeTone.Danger);
                RefreshTargetSummary();
                return;
            }

            string target = keep;
            if (string.IsNullOrEmpty(target) || !printers.Contains(target))
            {
                string def = PrintService.GetDefaultPrinter();
                target = printers.Contains(def) ? def : printers[0];
            }
            cboPrinter.SelectedItem = target;
            ProbePaper();
            RefreshTargetSummary();
        }

        private void OpenPrinterPreferences()
        {
            string printer = cboPrinter.SelectedItem as string;
            if (string.IsNullOrEmpty(printer))
            {
                MessageBox.Show(this, UiText.Get("没有可用的打印机队列，请点「刷新」重新检测。"), UiText.Get("浓度/打印首选项"), MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            try
            {
                PrintService.OpenPrinterPreferences(printer);
                SetSubmitStatus(UiText.Get("已关闭“") + printer + UiText.Get("”的打印首选项；保存的浓度将在后续打印中生效。"), ThemeTone.Info);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, UiText.Get("无法打开打印首选项：\n") + UiText.Get(ex.Message),
                    UiText.Get("浓度/打印首选项"), MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void ApplyToControls(LabelSpec s)
        {
            string error = s.Validate();
            if (error != null) throw new InvalidDataException(error);
            if (s.PreviewDpi < 72 || s.PreviewDpi > 1200)
                throw new InvalidDataException(UiText.Get("预览分辨率须在 72～1200 dpi 范围内。"));
            bool afterSales = s.AfterSalesQr != null;
            if (!afterSales && (s.BarcodeAlign < 0 || s.BarcodeAlign > 1 || s.DateAlign < 0 || s.DateAlign > 2))
                throw new InvalidDataException(UiText.Get("模板中的条码或日期对齐选项无效。"));
            if (!afterSales && s.TextRenderMode != 0 && s.TextRenderMode != 1)
                throw new InvalidDataException(UiText.Get("模板中的文字渲染选项无效。"));
            if (!afterSales && (s.DateThickenDots < -1 || s.DateThickenDots > 3))
                throw new InvalidDataException(UiText.Get("模板中的日期粗细无效。"));
            // 先校验所有输入，再更新界面。超出可编辑范围的模板不会被截断或部分载入。
            var numbers = new List<(NumericUpDown input, double value, string name)> {
                (numW, s.LabelWidthMm, UiText.Get("单张宽")), (numH, s.LabelHeightMm, UiText.Get("单张高")),
                (numAcross, s.LabelsAcross, UiText.Get("横向拼数")), (numGap, s.ColumnGapMm, UiText.Get("列间距")),
                (numOffX, s.OffsetXMm, UiText.Get("X 微调")), (numOffY, s.OffsetYMm, UiText.Get("Y 微调"))
            };
            if (!afterSales) numbers.AddRange(new (NumericUpDown, double, string)[] {
                (numBarLeft, s.BarcodeLeftMm, UiText.Get("条码左边距")), (numBarRight, s.BarcodeRightMarginMm, UiText.Get("条码右边距")),
                (numBarTop, s.BarcodeTopMm, UiText.Get("条码上边距")), (numBarH, s.BarcodeHeightMm, UiText.Get("条码高")),
                (numBarDots, s.BarWidthDots, UiText.Get("最窄条宽")), (numQuiet, s.QuietZoneModules, UiText.Get("静区")),
                (numHriSize, s.HriFontSize, UiText.Get("HRI 字号")), (numHriBase, s.HriBaselineMm, UiText.Get("HRI 基线")),
                (numPnSize, s.PnFontSize, UiText.Get("料号字号")), (numPnBase, s.PnBaselineMm, UiText.Get("料号基线")),
                (numPnLeft, s.PnLeftMm, UiText.Get("料号左距")), (numMoSize, s.MoFontSize, UiText.Get("MO 字号")),
                (numMoBase, s.MoBaselineMm, UiText.Get("MO 基线")), (numMoLeft, s.MoLeftMm, UiText.Get("MO 左距")),
                (numDateSize, s.DateFontSize, UiText.Get("日期字号")), (numDateBase, s.DateBaselineMm, UiText.Get("日期基线")),
                (numDateGap, s.DateGapMm, UiText.Get("日期间距")),
                (numHriScaleX, s.HriWidthScale, UiText.Get("HRI 横向缩放")), (numHriScaleY, s.HriHeightScale, UiText.Get("HRI 纵向缩放")),
                (numHriSpacing, s.HriLetterSpacingPt, UiText.Get("HRI 字间距")),
                (numPnScaleX, s.PnWidthScale, UiText.Get("料号横向缩放")), (numPnScaleY, s.PnHeightScale, UiText.Get("料号纵向缩放")),
                (numPnSpacing, s.PnLetterSpacingPt, UiText.Get("料号字间距")),
                (numMoScaleX, s.MoWidthScale, UiText.Get("MO 横向缩放")), (numMoScaleY, s.MoHeightScale, UiText.Get("MO 纵向缩放")),
                (numMoSpacing, s.MoLetterSpacingPt, UiText.Get("MO 字间距")),
                (numDateScale, s.DateWidthScale, UiText.Get("日期横向缩放")), (numDateScaleY, s.DateHeightScale, UiText.Get("日期纵向缩放")),
                (numDateSpacing, s.DateLetterSpacingPt, UiText.Get("日期字间距"))
            });
            foreach (var item in numbers)
            {
                if (!(item.value >= (double)item.input.Minimum && item.value <= (double)item.input.Maximum))
                    throw new InvalidDataException(string.Format(UiText.Get("{0} 为 {1}，界面支持 {2}～{3}。"),
                        item.name, item.value, item.input.Minimum, item.input.Maximum));
            }
            if (afterSales)
            {
                AfterSalesReference.CaptureIfMissing(s);
                afterSalesEditor.LoadSpec(s);
            }
            foreach (var item in numbers) item.input.Value = (decimal)item.value;
            cboDpi.Text = s.PreviewDpi.ToString();
            chkFrame.Checked = s.ShowFrame;
            cboPageAlign.SelectedIndex = s.PageAlign >= 0 && s.PageAlign <= 2 ? s.PageAlign : 0;
            chkFillLast.Checked = s.FillLastPage;
            chkFillLast.Enabled = !s.RepeatAcross;
            // 勾选 = 使用驱动默认纸型 = 模板配置 UseProgramPaperSize=false。
            // 回显期间屏蔽 CheckedChanged，避免把载入当成用户改动。
            if (chkUseDriverPaper != null)
            {
                bool wasLoading = _loading;
                _loading = true;
                try { chkUseDriverPaper.Checked = !s.UseProgramPaperSize; }
                finally { _loading = wasLoading; }
            }
            foreach (Control input in factoryInputs) input.Visible = !afterSales;
            afterSalesInputs.Visible = afterSales;
            chkGuides.Visible = afterSales;
            chkReference.Visible = btnRestoreObject.Visible = lblReference.Visible = afterSales;
            if (nav != null)
            {
                // 售后模板没有条码 / 文字 / 缩放分区；不可用的分区在分段条里置灰并自动退回本组首项。
                SetSectionEnabled(2, true);
                SetSectionEnabled(3, !afterSales);
                SetSectionEnabled(4, !afterSales);
                SetSectionEnabled(5, !afterSales);
                SetSectionEnabled(6, afterSales);
            }
            chkIncrement.Visible = numStep.Visible = !afterSales;
            if (s.RepeatAcross && (_template == null || !_template.RepeatAcross))
                chkIncrement.Checked = false;
            lblPartNo.Text = string.IsNullOrWhiteSpace(s.PartNoCaption) ? UiText.Get("料号 (PN)") : s.PartNoCaption;
            lblMoNo.Text = string.IsNullOrWhiteSpace(s.MoNoCaption) ? UiText.Get("MO 号") : s.MoNoCaption;
            lblCopies.Text = s.RepeatAcross ? UiText.Get("打印份数（版）") : UiText.Get("打印张数");
            lblCountHint.Text = afterSales ? UiText.Get("每张使用相同的二维码、SKU 和 SN。")
                : s.RepeatAcross
                ? UiText.Get("每份占一整版，各格使用同一码。勾选流水递增时，每换一版增加一次。")
                : UiText.Get("按单枚标签计数。勾选流水递增时逐枚增加，末版空格按「末版补满」设置处理。");
            lblDataHint.Text = afterSales ? UiText.Get("在预览上点选并拖动对象。方向键微调 1 点，Shift + 方向键 10 点。")
                : UiText.Get("条码与 HRI 同字符串，改一处两边同步。");
            lblSizeHint.Text = afterSales ? UiText.Get("此售后标签模板的原始尺寸为 60×20 mm。")
                : UiText.Get("实测 50×22 双拼；若单张实量 48.5mm，宽填 48.5、列间距填 3。");
            btnTest.Text = s.RepeatAcross ? UiText.Get("测试打印 1 版") : UiText.Get("测试打印 1 张");
            _template = s;
            if (afterSales) return;

            cboAlign.SelectedIndex = s.BarcodeAlign == 1 ? 1 : 0;

            if (!string.IsNullOrEmpty(s.FontFamilyName) && !cboFont.Items.Contains(s.FontFamilyName))
                cboFont.Items.Add(s.FontFamilyName);
            cboFont.SelectedItem = s.FontFamilyName;

            if (cboRender.Items.Count > 4) cboRender.Items.RemoveAt(4);
            if (s.TextThickenDots == 3 || (s.TextRenderMode == 0 && s.TextThickenDots != 0))
            {
                string mode = s.TextRenderMode == 0 ? UiText.Get("抗锯齿") : UiText.Get("单色");
                cboRender.SelectedIndex = cboRender.Items.Add(mode + UiText.Get(" + 加粗") + s.TextThickenDots + UiText.Get("点"));
            }
            else cboRender.SelectedIndex = RenderModeToIndex(s.TextRenderMode, s.TextThickenDots);

            chkHriCenter.Checked = s.HriCentered;
            chkHriFit.Checked = s.HriFitBarcode;

            chkPnBold.Checked = s.PnBold;

            chkMoBold.Checked = s.MoBold;

            chkShowDate.Checked = s.ShowDate;
            cboDateAlign.SelectedIndex = s.DateAlign >= 0 && s.DateAlign <= 2 ? s.DateAlign : 0;
            txtDateLabel.Text = s.DateLabelText;
            cboDateThicken.SelectedIndex = s.DateThickenDots + 1;
            chkDateBold.Checked = s.DateBold;
            cboDateFont.Text = s.DateFontFamilyName;
            cboDateFmt.Text = s.DateFormat;
        }

        private LabelSpec ReadSpec()
        {
            LabelSpec s = _template.Clone();
            s.LabelWidthMm = (double)numW.Value;
            s.LabelHeightMm = (double)numH.Value;
            s.LabelsAcross = (int)numAcross.Value;
            s.ColumnGapMm = (double)numGap.Value;
            s.OffsetXMm = (double)numOffX.Value;
            s.OffsetYMm = (double)numOffY.Value;
            s.ShowFrame = chkFrame.Checked;
            s.PageAlign = cboPageAlign.SelectedIndex < 0 ? 0 : cboPageAlign.SelectedIndex;
            s.FillLastPage = chkFillLast.Checked;
            s.UseProgramPaperSize = !chkUseDriverPaper.Checked;
            int dpi;
            s.PreviewDpi = int.TryParse(cboDpi.Text.Trim(), out dpi) && dpi >= 72 && dpi <= 1200 ? dpi : 300;
            if (s.AfterSalesQr != null)
            {
                afterSalesEditor.ApplyTo(s);
                return s;
            }

            s.BarcodeLeftMm = (double)numBarLeft.Value;
            s.BarcodeRightMarginMm = (double)numBarRight.Value;
            s.BarcodeTopMm = (double)numBarTop.Value;
            s.BarcodeHeightMm = (double)numBarH.Value;
            s.BarWidthDots = (int)numBarDots.Value;
            s.QuietZoneModules = (int)numQuiet.Value;
            s.BarcodeAlign = cboAlign.SelectedIndex == 1 ? 1 : 0;

            s.FontFamilyName = cboFont.SelectedItem as string ?? _template.FontFamilyName;
            if (cboRender.SelectedIndex < 4)
            {
                s.TextRenderMode = cboRender.SelectedIndex == 3 ? 0 : 1;
                s.TextThickenDots = cboRender.SelectedIndex == 0 ? 1 : (cboRender.SelectedIndex == 2 ? 2 : 0);
            }
            s.HriFontSize = (double)numHriSize.Value;
            s.HriBaselineMm = (double)numHriBase.Value;
            s.HriCentered = chkHriCenter.Checked;
            s.HriFitBarcode = chkHriFit.Checked;
            s.HriWidthScale = (double)numHriScaleX.Value;
            s.HriHeightScale = (double)numHriScaleY.Value;
            s.HriLetterSpacingPt = (double)numHriSpacing.Value;

            s.PnFontSize = (double)numPnSize.Value;
            s.PnBaselineMm = (double)numPnBase.Value;
            s.PnLeftMm = (double)numPnLeft.Value;
            s.PnBold = chkPnBold.Checked;
            s.PnWidthScale = (double)numPnScaleX.Value;
            s.PnHeightScale = (double)numPnScaleY.Value;
            s.PnLetterSpacingPt = (double)numPnSpacing.Value;

            s.MoFontSize = (double)numMoSize.Value;
            s.MoBaselineMm = (double)numMoBase.Value;
            s.MoLeftMm = (double)numMoLeft.Value;
            s.MoBold = chkMoBold.Checked;
            s.MoWidthScale = (double)numMoScaleX.Value;
            s.MoHeightScale = (double)numMoScaleY.Value;
            s.MoLetterSpacingPt = (double)numMoSpacing.Value;

            s.ShowDate = chkShowDate.Checked;
            s.DateLabelText = txtDateLabel.Text;
            s.DateFormat = cboDateFmt.Text;
            s.DateFontFamilyName = cboDateFont.Text;
            s.DateFontSize = (double)numDateSize.Value;
            s.DateBaselineMm = (double)numDateBase.Value;
            s.DateGapMm = (double)numDateGap.Value;
            s.DateThickenDots = cboDateThicken.SelectedIndex - 1;
            s.DateWidthScale = (double)numDateScale.Value;
            s.DateHeightScale = (double)numDateScaleY.Value;
            s.DateLetterSpacingPt = (double)numDateSpacing.Value;
            s.DateBold = chkDateBold.Checked;
            s.DateAlign = cboDateAlign.SelectedIndex < 0 ? 0 : cboDateAlign.SelectedIndex;

            return s;
        }

        private LabelData ReadData()
        {
            if (_template.AfterSalesQr != null)
            {
                return new LabelData {
                    Code = "", PartNo = "", MoNo = "", ProductionDate = "",
                    QrContent = txtQrContent.Text,
                    CustomerSku = txtSku.Text.Trim(),
                    CustomerCode = txtSn.Text.Trim()
                };
            }
            return new LabelData
            {
                Code = (txtCode.Text ?? string.Empty).Trim(),
                PartNo = (txtPn.Text ?? string.Empty).Trim(),
                MoNo = (txtMo.Text ?? string.Empty).Trim(),
                ProductionDate = LabelData.NormalizeDate(txtDate.Text)
            };
        }

        private int SerialStep
        {
            get { return _template.AfterSalesQr == null && chkIncrement.Checked ? (int)numStep.Value : 0; }
        }

        private void OnAnyChange(object sender, EventArgs e)
        {
            if (_loading || showingGeneric) return;
            if (tmrPreview != null) { tmrPreview.Stop(); tmrPreview.Start(); }
            else UpdatePreview();
        }

        private void UpdatePreview()
        {
            if (picPreview == null || numW == null) return;
            try
            {
                LabelSpec spec = ReadSpec();
                LabelData data = ReadData();
                bool example = false;
                if (spec.AfterSalesQr != null)
                {
                    example = string.IsNullOrWhiteSpace(data.QrContent) || data.CustomerSku.Length == 0 || data.CustomerCode.Length == 0;
                    if (string.IsNullOrWhiteSpace(data.QrContent)) data.QrContent = "DEMO-SERVICE-000123";
                    if (data.CustomerSku.Length == 0) data.CustomerSku = "DEMO-AC01";
                    if (data.CustomerCode.Length == 0) data.CustomerCode = "DEMO000123";
                    data.ValidateAfterSales();
                }
                List<LabelData> cells = PreviewCells(spec, data);
                LabelRenderer.PageInfo page;
                Bitmap bmp = LabelRenderer.RenderPageBitmap(spec, cells, spec.PreviewDpi, out page);
                if (spec.AfterSalesQr != null && chkGuides.Checked) DrawPreviewGuides(bmp, page);
                if (spec.AfterSalesQr != null && chkReference.Checked) DrawDesignReference(bmp, spec, page);

                Bitmap old = _bmp;
                _bmp = bmp;
                picPreview.Image = _bmp;
                ApplyPreviewZoom();
                if (old != null) old.Dispose();
                SetPointPreview(spec, page, cells);

                lblInfo.Text = (example ? UiText.Get("示例预览　|　") : "") + page.Text
                    + string.Format(UiText.Get("　|　单张 {0}×{1}mm　@ {2}dpi"), spec.LabelWidthMm, spec.LabelHeightMm, spec.PreviewDpi)
                    + (spec.RepeatAcross ? UiText.Get("　|　每版同码") : "");
                if (spec.AfterSalesQr == null)
                {
                    string dateText = spec.ShowDate ? LabelRenderer.BuildDateText(spec, txtDate.Text) : "";
                    lblInfo.Text += dateText.Length > 0 ? "　|　" + dateText : UiText.Get("　|　（不打印日期）");
                }
                if (lblPageSize != null)
                    lblPageSize.Text = string.Format(UiText.Get("版面 {0:F1} × {1:F1} mm（{2} 拼 × {3:F1}mm{4}）"),
                        spec.PageWidthMm, spec.LabelHeightMm, spec.LabelsAcross, spec.LabelWidthMm,
                        spec.ColumnGapMm > 0 ? string.Format(UiText.Get(" + 间距{0:F1}"), spec.ColumnGapMm) : "");

                string err = spec.Validate();
                string size = string.Format("{0:0.##} × {1:0.##} mm · {2} dpi", spec.PageWidthMm, spec.LabelHeightMm, spec.PreviewDpi);
                if (err != null) SetPreviewState(UiText.Get("渲染受阻 · ") + err, ThemeTone.Danger);
                else if (page.Overflow) SetPreviewState(UiText.Get("渲染警告 · 条码超出版面，请减小条宽或边距"), ThemeTone.Warning);
                else if (page.Cells.Count > 0 && !string.IsNullOrEmpty(UiText.Get(page.Cells[0].Note)))
                    SetPreviewState(UiText.Get("渲染警告 · ") + UiText.Get(page.Cells[0].Note) + (example ? UiText.Get(" · 示例预览") : ""), ThemeTone.Warning);
                else if (example) SetPreviewState(UiText.Get("示例预览 · ") + size + UiText.Get(" · 打印或导出前请填全业务数据"), ThemeTone.Info);
                else SetPreviewState(UiText.Get("预览就绪 · ") + size, ThemeTone.Success);
                UpdatePreviewMeta();
                RefreshTargetSummary();
            }
            catch (Exception ex)
            {
                // 重绘失败保留上一张可用画面，并在图下说明本次为什么没更新。
                if (_bmp != null) SetPreviewState(UiText.Get("上一张预览 · 本次重绘失败：") + UiText.Get(ex.Message), ThemeTone.Warning);
                else SetPreviewState(UiText.Get("渲染失败：") + UiText.Get(ex.Message), ThemeTone.Danger);
                lblInfo.Text = UiText.Get("无法预览，请检查版式或输入内容");
                RefreshTargetSummary();
            }
        }

        private static void DrawPreviewGuides(Bitmap image, LabelRenderer.PageInfo page)
        {
            using (Graphics g = Graphics.FromImage(image))
            using (var quiet = new Pen(Color.DarkCyan, Math.Max(1f, image.HorizontalResolution / 170f)))
            using (var text = new Pen(Color.RoyalBlue, quiet.Width))
            {
                text.DashStyle = System.Drawing.Drawing2D.DashStyle.Dash;
                foreach (var cell in page.Cells)
                {
                    if (cell.TextBounds == null) continue;
                    g.DrawRectangle(quiet, Rectangle.Round(cell.QuietBounds));
                    foreach (var box in cell.TextBounds) g.DrawRectangle(text, Rectangle.Round(box));
                }
            }
        }

        /// <summary>
        /// 预览用的整版数据 —— 与打印**完全同一份**：张数 = 序列张数，
        /// 不足一版由「末版补满」补齐。这样"预览里几格、纸上就几格，号码也一致"。
        /// </summary>
        private List<LabelData> PreviewCells(LabelSpec spec, LabelData data)
        {
            int n = Math.Max(1, (int)numCopies.Value);
            List<LabelData> batch = PrintService.BuildBatch(data, n, SerialStep);
            List<List<LabelData>> pages = PrintService.BuildPages(spec, batch);
            return pages.Count > 0 ? pages[0] : batch;
        }

        // ================= 动作 =================
        private void DoPrint(int copies, int step)
        {
            try
            {
                LabelSpec spec = ReadSpec();
                string err = spec.Validate();
                if (err != null) { MessageBox.Show(this, UiText.Get(err), UiText.Get("参数有误"), MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }

                LabelData data = ReadData();
                if (spec.AfterSalesQr != null) data.ValidateAfterSales();
                else
                {
                    try { Code128.Encode(data.Code); }
                    catch (Exception ex)
                    {
                        MessageBox.Show(this, UiText.Get("条码内容无法编码：\n") + UiText.Get(ex.Message), UiText.Get("提示"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        return;
                    }
                }

                string printer = cboPrinter.SelectedItem as string;
                if (string.IsNullOrEmpty(printer))
                {
                    MessageBox.Show(this, UiText.Get("没有可用的 Windows 打印机队列。请先安装或连接打印机，再点底部「刷新」重新检测。"), UiText.Get("提示"));
                    SetSubmitStatus(UiText.Get("未检测到打印机队列，未提交任何作业。"), ThemeTone.Danger);
                    return;
                }

                List<LabelData> batch = PrintService.BuildBatch(data, copies, step);
                List<LabelRenderer.PageInfo> infos = PrintService.Print(spec, batch, printer, "标签打印", 1,
                    activeTemplatePath == null ? null : Path.GetFileNameWithoutExtension(activeTemplatePath));

                string msg = string.Format(spec.RepeatAcross
                        ? UiText.Get("已提交到 Windows 队列：{0} 份（{1} 版，每版 {2} 枚同码）→ 「{3}」")
                        : UiText.Get("已提交到 Windows 队列：{0} 张（{1} 版 × {2} 拼）→ 「{3}」"),
                    batch.Count, infos.Count, spec.LabelsAcross, printer);
                int filled = PrintService.FilledCells(spec, batch);
                if (filled > 0) msg += string.Format(UiText.Get("·末版补 {0} 格"), filled);
                SetSubmitStatus(msg + UiText.Get("（实物出纸待现场核对）"), ThemeTone.Success);
                string detail = spec.AfterSalesQr != null ? "SN " + data.CustomerCode
                    : batch.Count > 1 ? string.Format(UiText.Get("首码 {0} · 末码 {1}"), batch[0].Code, batch[batch.Count - 1].Code)
                    : UiText.Get("码值 ") + batch[0].Code;
                lblInfo.Text = UiText.Get("打印目标：「") + printer + "」　·　" + detail;

                // 打印时驱动实际用的纸和分辨率，不对就是版式跑偏的直接原因
                if (infos.Count > 0 && !string.IsNullOrEmpty(UiText.Report(infos[0].PrintDiag)))
                {
                    lblInfo.Text += UiText.Get("　·　打印：") + UiText.Report(infos[0].PrintDiag);
                    if (UiText.Report(infos[0].PrintDiag).IndexOf('★') >= 0 || UiText.Report(infos[0].PrintDiag).IndexOf('⚠') >= 0)
                    {
                        lblInfo.ForeColor = Theme.Danger;
                        MessageBox.Show(this,
                            UiText.Get("打印机状态和设定不一致：\n\n") + UiText.Report(infos[0].PrintDiag) +
                            UiText.Get("\n\n如果版式跑偏，请先在打印机属性里建好 ") +
                            string.Format(UiText.Get("{0:F0}×{1:F0}mm 的标签纸型；\n急着要文件的话，用底部「导出…」选择 PDF，那是按实际尺寸生成的。"),
                                spec.PageWidthMm, spec.LabelHeightMm),
                            UiText.Get("打印提示"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    }
                    else lblInfo.ForeColor = Theme.TextSecondary;
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, UiText.Get("打印失败：\n") + UiText.Get(ex.Message), UiText.Get("错误"), MessageBoxButtons.OK, MessageBoxIcon.Error);
                SetSubmitStatus(UiText.Get("打印失败，未确认进入队列：") + UiText.Get(ex.Message), ThemeTone.Danger);
            }
        }

        /// <summary>
        /// 导出 PDF：页面就是标签的真实毫米尺寸，不经过虚拟打印机。
        /// 虚拟打印机（Microsoft Print to PDF / WPS / Foxit）会把自定义 100×22
        /// 纸型改回 A4，再叠加自己的边距，版式必然走样 —— 所以这里自己写 PDF。
        /// </summary>
        private void ExportTemplate()
        {
            using (var dialog = new TemplateExportDialog()) {
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                if (dialog.SelectedFormat == TemplateExportFormat.Pdf) {
                    ExportPdf();
                    return;
                }
                if (dialog.SelectedFormat == TemplateExportFormat.Png) {
                    ExportPng();
                    return;
                }
                try {
                    string extension = TemplateExportDialog.ExtensionFor(dialog.SelectedFormat);
                    using (var save = new SaveFileDialog {
                        Title = UiText.Get("导出 ") + dialog.SelectedFormat.ToString().ToUpperInvariant(),
                        Filter = dialog.SelectedFormat.ToString().ToUpperInvariant() + UiText.Get(" 模板 (*") + extension + ")|*" + extension,
                        DefaultExt = extension.Substring(1), AddExtension = true,
                        FileName = UiText.Get("标签模板") + extension, OverwritePrompt = true
                    }) {
                        if (save.ShowDialog(this) != DialogResult.OK) return;
                        try {
                            UseWaitCursor = true;
                            SetSubmitStatus(UiText.Get("正在导出模板，请稍候。"), ThemeTone.Info);
                            Update();
                            WriteNativeTemplateExport(dialog.SelectedFormat, save.FileName);
                        } finally { UseWaitCursor = false; }
                        SetSubmitStatus(UiText.Get("已导出 ") + save.FileName, ThemeTone.Success);
                    }
                } catch (Exception ex) {
                    MessageBox.Show(this, UiText.Get(ex.Message), UiText.Get("模板导出"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    SetSubmitStatus(UiText.Get("导出失败 · ") + UiText.Get(ex.Message), ThemeTone.Danger);
                }
            }
        }

        internal void WriteNativeTemplateExport(TemplateExportFormat format, string destination)
        {
            LabelSpec current = ReadSpec();
            if (format == TemplateExportFormat.Xml) TemplateExporter.ExportXml(current, destination);
            else if (format == TemplateExportFormat.Btw) TemplateExporter.ExportBtw(current, destination);
            else throw new ArgumentException(UiText.Get("请选择 XML 或 BTW 模板格式。"), nameof(format));
        }

        private void ExportPdf()
        {
            try
            {
                LabelSpec spec = ReadSpec();
                string err = spec.Validate();
                if (err != null) { MessageBox.Show(this, UiText.Get(err), UiText.Get("参数有误"), MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }

                LabelData data = ReadData();
                if (spec.AfterSalesQr != null) data.ValidateAfterSales();
                using (SaveFileDialog dlg = new SaveFileDialog())
                {
                    dlg.Filter = UiText.Get("PDF 文件|*.pdf");
                    dlg.FileName = string.Format("label_{0:F0}x{1:F0}_{2}.pdf", spec.PageWidthMm, spec.LabelHeightMm,
                        DateTime.Now.ToString("yyyyMMdd_HHmm"));
                    if (dlg.ShowDialog(this) != DialogResult.OK) return;
                    GenericEditorPage.RequireOutputExtension(dlg.FileName, ".pdf");

                    // 与打印完全同源：张数=序列张数，不足一版由「末版补满」补齐，PDF 就是纸上的样子
                    int count = Math.Max(1, (int)numCopies.Value);
                    List<LabelData> batch = PrintService.BuildBatch(data, count, SerialStep);

                    List<LabelRenderer.PageInfo> infos = null;
                    TemplateExporter.WriteAtomic(dlg.FileName, temporary =>
                        infos = PrintService.ExportPdf(spec, batch, temporary, spec.PreviewDpi));
                    SetSubmitStatus(string.Format(UiText.Get("已导出 PDF：{0}（{1} 页，{2:F1}×{3:F1}mm）"),
                        dlg.FileName, infos.Count, spec.PageWidthMm, spec.LabelHeightMm), ThemeTone.Success);
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, UiText.Get("导出 PDF 失败：\n") + UiText.Get(ex.Message), UiText.Get("错误"));
                SetSubmitStatus(UiText.Get("导出 PDF 失败：") + UiText.Get(ex.Message), ThemeTone.Danger);
            }
        }

        /// <summary>打一张自检卡：四种文字渲染 + 细节尺，用来分辨"图太细"还是"机器不够浓"。</summary>
        private void PrintTestCard()
        {
            try
            {
                LabelSpec spec = ReadSpec();
                string err = spec.Validate();
                if (err != null) { MessageBox.Show(this, UiText.Get(err), UiText.Get("参数有问题")); return; }
                string printer = cboPrinter.SelectedItem as string;
                if (MessageBox.Show(this,
                        UiText.Get("会用打印机打印 1 张自检卡（不是标签内容）：\n\n") +
                        UiText.Get("  打印机：") + (printer ?? UiText.Get("系统默认")) + "\n\n" +
                        UiText.Get("卡上并排四种文字渲染 + 一把细节尺：\n") +
                        UiText.Get("  · 若「抗锯齿」列明显发虚、后三列实 → 是图稿问题，用「单色 + 加粗1点」\n") +
                        UiText.Get("  · 若四列都浅、1 点线整条断续 → 是机器浓度/压力/打印头问题\n\n") +
                        UiText.Get("继续打印？"),
                        UiText.Get("打印自检卡"), MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK)
                    return;

                PrintService.PrintTestCard(spec, printer,
                    activeTemplatePath == null ? null : Path.GetFileNameWithoutExtension(activeTemplatePath));
                SetSubmitStatus(UiText.Get("自检卡已提交到 Windows 队列 → 「") + (printer ?? UiText.Get("默认打印机")) + UiText.Get("」（实物出纸待现场核对）"), ThemeTone.Success);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, UiText.Get("打印失败：") + UiText.Get(ex.Message), UiText.Get("错误"));
            }
        }

        private void ExportPng()
        {
            try
            {
                LabelSpec spec = ReadSpec();
                LabelData data = ReadData();
                if (spec.AfterSalesQr != null) data.ValidateAfterSales();
                using (SaveFileDialog dlg = new SaveFileDialog())
                {
                    dlg.Filter = UiText.Get("PNG 图片|*.png");
                    dlg.FileName = "label.png";
                    if (dlg.ShowDialog(this) != DialogResult.OK) return;
                    GenericEditorPage.RequireOutputExtension(dlg.FileName, ".png");

                    LabelRenderer.PageInfo page;
                    using (Bitmap bmp = LabelRenderer.RenderPageBitmap(spec, PreviewCells(spec, data), spec.PreviewDpi, out page))
                        TemplateExporter.WriteAtomic(dlg.FileName, temporary => bmp.Save(temporary, ImageFormat.Png));
                    SetSubmitStatus(UiText.Get("已导出：") + dlg.FileName, ThemeTone.Success);
                }
            }
            catch (Exception ex) { MessageBox.Show(this, UiText.Get("导出失败：") + UiText.Get(ex.Message)); }
        }

        /// <summary>没有预览图时给出空状态提示，避免一大片空白看似界面坏了。</summary>
        private void PaintPreviewEmpty(object sender, PaintEventArgs e)
        {
            if (picPreview == null || picPreview.Image != null) return;
            var area = sender as Control;
            if (area == null) return;
            Theme.DrawText(e.Graphics, UiText.Get("暂无预览"), new Font(Theme.UiFont, 10F, FontStyle.Regular, GraphicsUnit.Point),
                Theme.TextMuted, area.ClientRectangle,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        }
        /// <summary>预览按窗口自适应；手动缩放时按比例放大缩小并可滚动。</summary>
        private void ApplyPreviewZoom()
        {
            if (previewSurface == null || picPreview == null) return;
            if (_bmp == null)
            {
                if (zoomBar != null) { zoomBar.SetReadout("—"); zoomBar.SetOpenEnabled(false); }
                UpdatePreviewMeta();
                return;
            }
            int viewWidth = Math.Max(40, previewSurface.ClientSize.Width - 2);
            int viewHeight = Math.Max(40, previewSurface.ClientSize.Height - 2);
            double scale = previewFit
                ? Math.Min((double)viewWidth / _bmp.Width, (double)viewHeight / _bmp.Height)
                : previewScale;
            scale = Math.Max(0.1, Math.Min(4.0, scale));
            previewScale = scale;
            int width = Math.Max(1, (int)Math.Round(_bmp.Width * scale));
            int height = Math.Max(1, (int)Math.Round(_bmp.Height * scale));
            picPreview.Dock = DockStyle.None;
            picPreview.SizeMode = PictureBoxSizeMode.Zoom;
            picPreview.Size = new Size(width, height);
            picPreview.Location = new Point(Math.Max(0, (viewWidth - width) / 2), Math.Max(0, (viewHeight - height) / 2));
            previewSurface.AutoScroll = width > viewWidth || height > viewHeight;
            if (zoomBar != null)
            {
                zoomBar.SetReadout((int)Math.Round(scale * 100) + "%");
                zoomBar.SetOpenEnabled(true);
            }
            picPreview.Invalidate();
            UpdatePreviewMeta();
        }

        private void ZoomPreviewBy(double factor)
        {
            previewFit = false;
            previewScale = Math.Max(0.1, Math.Min(4.0, previewScale * factor));
            ApplyPreviewZoom();
        }

        private void PreviewWheel(object sender, MouseEventArgs e)
        {
            if ((ModifierKeys & Keys.Control) == Keys.None) return;
            ZoomPreviewBy(e.Delta > 0 ? 1.25 : 0.8);
        }
        // ================= 自检截图 =================
        /// <summary>逐个分区截图，方便核对每类设置（含字号、缩放）都在可见区域。</summary>
        public void RunUiTest(string path)
        {
            Application.DoEvents();
            if (showingGeneric && genericEditor != null)
            {
                genericEditor.RunUiTest(path);
                return;
            }
            SaveShot(path);
            if (showingWorkspace) return;

            string full = Path.GetFullPath(path);
            string root = Path.Combine(Path.GetDirectoryName(full), Path.GetFileNameWithoutExtension(full));
            // 三个入口各截一张；版式编辑再按分段逐个截，方便核对每类设置都在可见区。
            for (int group = 0; group < 3; group++)
            {
                ShowGroup(group);
                Application.DoEvents();
                SaveShot(root + "_s" + group + ".png");
                int[] members = group == 1 ? BusinessSections : group == 2 ? DesignSections : new int[0];
                for (int m = 0; m < members.Length; m++)
                {
                    if (!SectionAvailable(members[m], group == 1 ? BusinessSections : DesignSections)) continue;
                    ShowSection(members[m]);
                    Application.DoEvents();
                    SaveShot(root + "_s" + group + "_" + m + ".png");
                }
            }
            ShowGroup(1);
            Application.DoEvents();
        }

        private void SaveShot(string path)
        {
            string full = Path.GetFullPath(path);
            string dir = Path.GetDirectoryName(full);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
            // 只截客户区内容，避免把窗口边框算进去后底部被裁掉。
            Control surface = showingWorkspace && welcomePage != null ? (Control)welcomePage
                : showingGeneric && genericEditor != null ? (Control)genericEditor : legacyPage;
            int width = Math.Max(1, surface.Width), height = Math.Max(1, surface.Height);
            using (Bitmap bmp = new Bitmap(width, height))
            {
                surface.DrawToBitmap(bmp, new Rectangle(0, 0, width, height));
                bmp.Save(full, ImageFormat.Png);
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                DisposeDraftRecovery();
                pageTransition?.Dispose(); pageTransition = null;
                if (picPreview != null) picPreview.Image = null;
                if (_bmp != null) { _bmp.Dispose(); _bmp = null; }
                if (tmrPreview != null) { tmrPreview.Dispose(); tmrPreview = null; }
            }
            base.Dispose(disposing);
        }
    }
}
