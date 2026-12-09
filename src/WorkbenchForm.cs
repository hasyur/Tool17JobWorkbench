using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using Microsoft.Web.WebView2.WinForms;

namespace Tool17
{
    public sealed partial class WorkbenchForm : Form
    {
        private WorkbenchStore _store;
        private TabControl _mainTabs;
        private TabPage _workbenchPage;
        private TabPage _settingsPage;
        private TabPage _browserPage;
        private TabControl _jobTabs;
        private readonly Dictionary<string, DataGridView> _grids = new Dictionary<string, DataGridView>();
        private readonly Dictionary<string, TabPage> _jobTabPages = new Dictionary<string, TabPage>();
        private RecruiterActivityFilter _recruiterActivityFilter;
        private DateTime _activityViewsDate;
        private Dictionary<string, List<DisplayEntry>> _visibleEntries = new Dictionary<string, List<DisplayEntry>>();
        private TextBox _detailsBox;
        private Label _headlineStatus;
        private Label _nextUpdateLabel;
        private Label _countsLabel;
        private Button _updateButton;
        private Button _stopButton;
        private Button _reviewButton;
        private Button _contactButton;
        private Button _skipButton;
        private Button _undoButton;
        private Button _openJobButton;
        private Button _blockCompanyButton;
        private TextBox _termsBox;
        private TextBox _descriptionKeywordsBox;
        private TextBox _excludedTitleTermsBox;
        private TextBox _blockedCompaniesBox;
        private TextBox _cityBox;
        private TextBox _cityCodeBox;
        private NumericUpDown _salaryMinBox;
        private NumericUpDown _salaryMaxBox;
        private readonly List<CheckBox> _experienceBoxes = new List<CheckBox>();
        private CheckBox _autoSyncBox;
        private NumericUpDown _intervalBox;
        private TextBox _browserAddress;
        private FlowLayoutPanel _browserNavigationPanel;
        private WebView2 _browser;
        private ToolStripStatusLabel _statusBarText;
        private ToolStripStatusLabel _statusBarTime;
        private System.Windows.Forms.Timer _scheduleTimer;
        private DisplayEntry _selectedEntry;
        private bool _isSyncing;

        public WorkbenchForm()
            : this(WorkbenchStore.OpenDefault(), Path.Combine(WorkbenchStore.DataDirectory, "BrowserData"))
        {
        }

        internal WorkbenchForm(WorkbenchStore store, string browserDataFolder)
        {
            _store = store;
            _browserDataFolder = browserDataFolder;
            Text = "求职工作台 · BOSS 直聘职位筛选";
            StartPosition = FormStartPosition.CenterScreen;
            MinimumSize = new Size(1080, 700);
            Size = new Size(1460, 940);
            Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Regular, GraphicsUnit.Point);
            BackColor = Color.FromArgb(246, 248, 251);
            BuildInterface();
            PopulateSettings();
            RefreshAllViews();
            UpdateStatusLabels();
            Shown += async delegate { await InitializeBrowserAsync(); };
            FormClosing += delegate
            {
                if (_scheduleTimer != null) _scheduleTimer.Stop();
                if (_openedJobCheck != null) _openedJobCheck.Cancel();
                StopLanWorkbench();
            };
            _scheduleTimer = new System.Windows.Forms.Timer();
            _scheduleTimer.Interval = 30000;
            _scheduleTimer.Tick += ScheduleTimer_Tick;
            _scheduleTimer.Start();
        }

        private void BuildInterface()
        {
            TableLayoutPanel root = new TableLayoutPanel();
            root.Dock = DockStyle.Fill;
            root.ColumnCount = 1;
            root.RowCount = 3;
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 74));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 26));
            Controls.Add(root);

            root.Controls.Add(BuildHeader(), 0, 0);
            _mainTabs = new TabControl();
            _mainTabs.Dock = DockStyle.Fill;
            _mainTabs.Font = new Font("Microsoft YaHei UI", 10F, FontStyle.Regular, GraphicsUnit.Point);
            _workbenchPage = new TabPage("职位工作台");
            _settingsPage = new TabPage("搜索设置");
            _browserPage = new TabPage("BOSS 网页");
            _mainTabs.TabPages.Add(_workbenchPage);
            _mainTabs.TabPages.Add(_settingsPage);
            _mainTabs.TabPages.Add(_browserPage);
            _mainTabs.TabPages.Add(BuildLanWorkbenchPage());
            root.Controls.Add(_mainTabs, 0, 1);
            _workbenchPage.Controls.Add(BuildWorkbenchPage());
            _settingsPage.Controls.Add(BuildSettingsPage());
            _browserPage.Controls.Add(BuildBrowserPage());

            StatusStrip status = new StatusStrip();
            status.SizingGrip = false;
            _statusBarText = new ToolStripStatusLabel();
            _statusBarText.Spring = true;
            _statusBarText.TextAlign = ContentAlignment.MiddleLeft;
            _statusBarTime = new ToolStripStatusLabel();
            status.Items.Add(_statusBarText);
            status.Items.Add(_statusBarTime);
            root.Controls.Add(status, 0, 2);
        }

        private Control BuildHeader()
        {
            Panel panel = new Panel();
            panel.Dock = DockStyle.Fill;
            panel.BackColor = Color.FromArgb(27, 42, 67);
            Label title = new Label();
            title.Text = "求职工作台";
            title.ForeColor = Color.White;
            title.Font = new Font("Microsoft YaHei UI", 18F, FontStyle.Bold, GraphicsUnit.Point);
            title.Location = new Point(20, 11);
            title.AutoSize = true;
            panel.Controls.Add(title);
            Label subtitle = new Label();
            subtitle.Text = "BOSS 直聘 · 本地筛选、去重与开聊清单";
            subtitle.ForeColor = Color.FromArgb(191, 205, 224);
            subtitle.Location = new Point(23, 43);
            subtitle.AutoSize = true;
            panel.Controls.Add(subtitle);
            _headlineStatus = new Label();
            _headlineStatus.Text = "准备中";
            _headlineStatus.ForeColor = Color.FromArgb(222, 233, 248);
            _headlineStatus.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            _headlineStatus.Location = new Point(470, 17);
            _headlineStatus.Size = new Size(475, 24);
            _headlineStatus.AutoEllipsis = true;
            panel.Controls.Add(_headlineStatus);
            _nextUpdateLabel = new Label();
            _nextUpdateLabel.ForeColor = Color.FromArgb(165, 185, 211);
            _nextUpdateLabel.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            _nextUpdateLabel.Location = new Point(470, 44);
            _nextUpdateLabel.Size = new Size(475, 20);
            _nextUpdateLabel.AutoEllipsis = true;
            panel.Controls.Add(_nextUpdateLabel);
            _updateButton = new Button();
            _updateButton.Text = "立即更新";
            _updateButton.Size = new Size(118, 40);
            _updateButton.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            _updateButton.Location = new Point(0, 16);
            _updateButton.BackColor = Color.FromArgb(36, 137, 95);
            _updateButton.ForeColor = Color.White;
            _updateButton.FlatStyle = FlatStyle.Flat;
            _updateButton.FlatAppearance.BorderSize = 0;
            _updateButton.Click += async delegate { await StartSyncAsync(true); };
            panel.Controls.Add(_updateButton);
            _stopButton = new Button();
            _stopButton.Text = "停止";
            _stopButton.Size = new Size(78, 40);
            _stopButton.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            _stopButton.Location = new Point(0, 16);
            _stopButton.Enabled = false;
            _stopButton.Click += delegate { StopSync(); };
            panel.Controls.Add(_stopButton);
            panel.Resize += delegate
            {
                _updateButton.Left = panel.ClientSize.Width - _updateButton.Width - 20;
                _stopButton.Left = _updateButton.Left - _stopButton.Width - 8;
                _headlineStatus.Width = Math.Max(230, _stopButton.Left - 485);
                _nextUpdateLabel.Width = _headlineStatus.Width;
            };
            return panel;
        }

        private Control BuildWorkbenchPage()
        {
            TableLayoutPanel layout = new TableLayoutPanel();
            layout.Dock = DockStyle.Fill;
            layout.Padding = new Padding(12, 10, 12, 10);
            layout.ColumnCount = 1;
            layout.RowCount = 3;
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 54));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 176));
            layout.Controls.Add(BuildActionBar(), 0, 0);

            _jobTabs = new TabControl();
            _jobTabs.Dock = DockStyle.Fill;
            _jobTabs.Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Regular, GraphicsUnit.Point);
            AddJobTab("today", "今日可聊");
            AddJobTab("recommend", "推荐");
            AddJobTab("review", "待核实");
            AddJobTab("exclude", "已排除");
            AddJobTab("offline", "已下线");
            AddJobTab("reviewed", "已复核");
            AddJobTab("contacted", "已联系");
            AddJobTab("skipped", "已跳过");
            AddJobTab("all", "全部");
            _jobTabs.SelectedIndexChanged += delegate { ShowSelectedEntry(); };
            layout.Controls.Add(_jobTabs, 0, 1);
            layout.Controls.Add(BuildDetailsPanel(), 0, 2);
            return layout;
        }

        private Control BuildActionBar()
        {
            FlowLayoutPanel actions = new FlowLayoutPanel();
            actions.Dock = DockStyle.Fill;
            actions.FlowDirection = FlowDirection.LeftToRight;
            actions.WrapContents = false;
            actions.Padding = new Padding(0, 5, 0, 0);
            _reviewButton = MakeActionButton("标记已复核", Color.FromArgb(66, 108, 159));
            _reviewButton.Click += delegate { SetDisposition("reviewed"); };
            _contactButton = MakeActionButton("已联系", Color.FromArgb(36, 137, 95));
            _contactButton.Click += delegate { SetDisposition("contacted"); };
            _skipButton = MakeActionButton("跳过", Color.FromArgb(112, 122, 139));
            _skipButton.Click += delegate { SetDisposition("skipped"); };
            _undoButton = MakeActionButton("撤销处理", Color.FromArgb(102, 113, 133));
            _undoButton.Click += delegate { SetDisposition("none"); };
            _openJobButton = MakeActionButton("打开原职位", Color.FromArgb(27, 42, 67));
            _openJobButton.Click += delegate { OpenSelectedJob(); };
            _blockCompanyButton = MakeActionButton("屏蔽公司", Color.FromArgb(139, 83, 55));
            _blockCompanyButton.Width = 124;
            _blockCompanyButton.Click += delegate { ToggleSelectedCompanyBlock(); };
            _countsLabel = new Label();
            _countsLabel.TextAlign = ContentAlignment.MiddleLeft;
            _countsLabel.ForeColor = Color.FromArgb(75, 91, 112);
            _countsLabel.AutoSize = false;
            _countsLabel.Width = 490;
            _countsLabel.Height = 34;
            _countsLabel.Padding = new Padding(12, 8, 0, 0);
            actions.Controls.Add(_reviewButton);
            actions.Controls.Add(_contactButton);
            actions.Controls.Add(_skipButton);
            actions.Controls.Add(_undoButton);
            actions.Controls.Add(_openJobButton);
            actions.Controls.Add(_blockCompanyButton);
            actions.Controls.Add(_countsLabel);
            return actions;
        }

        private Control BuildDetailsPanel()
        {
            GroupBox box = new GroupBox();
            box.Text = "职位证据与原始来源";
            box.Dock = DockStyle.Fill;
            _detailsBox = new TextBox();
            _detailsBox.Dock = DockStyle.Fill;
            _detailsBox.Multiline = true;
            _detailsBox.ReadOnly = true;
            _detailsBox.ScrollBars = ScrollBars.Vertical;
            _detailsBox.BorderStyle = BorderStyle.None;
            _detailsBox.BackColor = Color.FromArgb(250, 251, 253);
            _detailsBox.Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Regular, GraphicsUnit.Point);
            box.Controls.Add(_detailsBox);
            return box;
        }

        private Control BuildSettingsPage()
        {
            Panel outer = new Panel();
            outer.Dock = DockStyle.Fill;
            outer.AutoScroll = true;
            outer.Padding = new Padding(26);
            TableLayoutPanel grid = new TableLayoutPanel();
            grid.AutoSize = true;
            grid.Dock = DockStyle.Top;
            grid.ColumnCount = 2;
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 220));
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            outer.Controls.Add(grid);
            AddSettingHeader(grid, "搜索条件");
            AddSettingRow(grid, "搜索方向（每行一个）", out _termsBox);
            _termsBox.Multiline = true;
            _termsBox.Height = 110;
            _termsBox.ScrollBars = ScrollBars.Vertical;
            _termsBox.AcceptsReturn = true;
            AddSettingRow(grid, "目标城市", out _cityBox);
            AddSettingRow(grid, "BOSS 城市代码", out _cityCodeBox);
            Label cityHelp = new Label();
            cityHelp.Text = "城市代码与搜索页使用同一城市。厦门当前填写 101230200。";
            cityHelp.ForeColor = Color.FromArgb(95, 107, 125);
            cityHelp.AutoSize = true;
            AddControlRow(grid, cityHelp);
            Label salaryLabel = new Label();
            salaryLabel.Text = "目标月薪范围（K）";
            salaryLabel.Dock = DockStyle.Fill;
            salaryLabel.TextAlign = ContentAlignment.MiddleLeft;
            grid.Controls.Add(salaryLabel, 0, grid.RowCount++);
            grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            FlowLayoutPanel salaryFlow = new FlowLayoutPanel();
            salaryFlow.AutoSize = true;
            salaryFlow.Dock = DockStyle.Fill;
            _salaryMinBox = new NumericUpDown { Minimum = 0, Maximum = 300, Width = 90 };
            _salaryMaxBox = new NumericUpDown { Minimum = 1, Maximum = 300, Width = 90 };
            salaryFlow.Controls.Add(_salaryMinBox);
            salaryFlow.Controls.Add(new Label { Text = "至", AutoSize = true, Padding = new Padding(4, 6, 4, 0) });
            salaryFlow.Controls.Add(_salaryMaxBox);
            salaryFlow.Controls.Add(new Label { Text = "按页面薪资范围与目标有重叠即可进入候选；薪资始终是招聘页面标注值。", AutoSize = true, ForeColor = Color.FromArgb(95, 107, 125), Padding = new Padding(8, 6, 0, 0) });
            grid.Controls.Add(salaryFlow, 1, grid.RowCount - 1);

            int experienceRow = grid.RowCount++;
            grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            grid.Controls.Add(new Label { Text = "工作经验", Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft }, 0, experienceRow);
            FlowLayoutPanel experienceFlow = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill };
            foreach (string option in JobRules.ExperienceOptions)
            {
                CheckBox box = new CheckBox { Text = option, AutoSize = true, Margin = new Padding(0, 5, 12, 5) };
                _experienceBoxes.Add(box);
                experienceFlow.Controls.Add(box);
            }
            grid.Controls.Add(experienceFlow, 1, experienceRow);
            AddControlRow(grid, new Label
            {
                Text = "可多选，留空时保留所有经验年限。",
                ForeColor = Color.FromArgb(95, 107, 125),
                AutoSize = true
            });
            AddRecruiterActivityRow(grid);

            AddSettingHeader(grid, "职位排除");
            AddSettingRow(grid, "JD 关键词（每行一个）", out _descriptionKeywordsBox);
            _descriptionKeywordsBox.AccessibleName = "JD 关键词";
            _descriptionKeywordsBox.Multiline = true;
            _descriptionKeywordsBox.Height = 90;
            _descriptionKeywordsBox.ScrollBars = ScrollBars.Vertical;
            _descriptionKeywordsBox.AcceptsReturn = true;
            AddControlRow(grid, new Label
            {
                Text = "已读取的 JD 正文至少要命中一个词。留空关闭此条件，保存后立即重筛。",
                ForeColor = Color.FromArgb(95, 107, 125),
                AutoSize = true
            });
            AddSettingRow(grid, "标题排除词（每行一个）", out _excludedTitleTermsBox);
            _excludedTitleTermsBox.Multiline = true;
            _excludedTitleTermsBox.Height = 66;
            _excludedTitleTermsBox.ScrollBars = ScrollBars.Vertical;
            _excludedTitleTermsBox.AcceptsReturn = true;
            AddControlRow(grid, new Label
            {
                Text = "只匹配职位标题，命中任一词就排除。可增删或留空，保存后立即重筛现有职位。",
                ForeColor = Color.FromArgb(95, 107, 125),
                AutoSize = true
            });

            AddSettingHeader(grid, "公司屏蔽");
            AddSettingRow(grid, "屏蔽公司全名（每行一个）", out _blockedCompaniesBox);
            _blockedCompaniesBox.Multiline = true;
            _blockedCompaniesBox.Height = 92;
            _blockedCompaniesBox.ScrollBars = ScrollBars.Vertical;
            _blockedCompaniesBox.AcceptsReturn = true;
            AddControlRow(grid, new Label
            {
                Text = "屏蔽名单按公司全名等值匹配；也可在职位上直接添加或解除。保存后会立即重筛现有职位。",
                ForeColor = Color.FromArgb(95, 107, 125),
                AutoSize = true
            });

            AddSettingHeader(grid, "自动更新");
            _autoSyncBox = new CheckBox { Text = "程序运行期间自动更新", AutoSize = true };
            AddControlRow(grid, _autoSyncBox);
            FlowLayoutPanel intervalFlow = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill };
            _intervalBox = new NumericUpDown { Minimum = 3, Maximum = 72, Value = 12, Width = 90 };
            intervalFlow.Controls.Add(new Label { Text = "间隔", AutoSize = true, Padding = new Padding(0, 6, 4, 0) });
            intervalFlow.Controls.Add(_intervalBox);
            intervalFlow.Controls.Add(new Label { Text = "小时。自动更新只在本程序打开时运行；第一次请手动登录并点击立即更新。", AutoSize = true, ForeColor = Color.FromArgb(95, 107, 125), Padding = new Padding(8, 6, 0, 0) });
            AddControlRow(grid, intervalFlow);

            AddSettingHeader(grid, "采集说明");
            Label explanation = new Label();
            explanation.AutoSize = true;
            explanation.MaximumSize = new Size(950, 0);
            explanation.Text = "工作台通过内置 BOSS 网页读取已显示的招聘卡片，并跟随页面可识别的分页。推荐页中超过 3 天未核验或没有核验时间的职位优先复查，其后核验新职位、未读详情和卡片有变化的职位。不会自动投递、发起沟通或绕过登录/验证；遇到验证会停止并保留上次结果。数据保存在本机用户目录。";
            explanation.ForeColor = Color.FromArgb(69, 84, 105);
            AddControlRow(grid, explanation);
            Button save = new Button { Text = "保存搜索设置", Width = 148, Height = 40, BackColor = Color.FromArgb(36, 137, 95), ForeColor = Color.White, FlatStyle = FlatStyle.Flat };
            save.FlatAppearance.BorderSize = 0;
            save.Margin = new Padding(0, 20, 0, 16);
            save.Click += delegate { SaveSettingsFromFields(true); };
            AddControlRow(grid, save);
            return outer;
        }

        private Control BuildBrowserPage()
        {
            TableLayoutPanel layout = new TableLayoutPanel();
            layout.Dock = DockStyle.Fill;
            layout.ColumnCount = 1;
            layout.RowCount = 2;
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 43));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            FlowLayoutPanel navigation = new FlowLayoutPanel();
            _browserNavigationPanel = navigation;
            navigation.Dock = DockStyle.Fill;
            navigation.WrapContents = false;
            navigation.Padding = new Padding(8, 4, 8, 0);
            Button back = new Button { Text = "后退", Width = 58, Height = 30 };
            back.Click += delegate { if (_browser != null && _browser.CoreWebView2 != null && _browser.CoreWebView2.CanGoBack) _browser.CoreWebView2.GoBack(); };
            Button forward = new Button { Text = "前进", Width = 58, Height = 30 };
            forward.Click += delegate { if (_browser != null && _browser.CoreWebView2 != null && _browser.CoreWebView2.CanGoForward) _browser.CoreWebView2.GoForward(); };
            Button refresh = new Button { Text = "刷新", Width = 58, Height = 30 };
            refresh.Click += delegate { if (_browser != null && _browser.CoreWebView2 != null) _browser.CoreWebView2.Reload(); };
            _browserAddress = new TextBox { Width = 760, Height = 28 };
            Button go = new Button { Text = "打开", Width = 58, Height = 30 };
            go.Click += delegate { NavigateBrowserAddress(); };
            Button search = new Button { Text = "打开当前搜索", Width = 118, Height = 30 };
            search.Click += delegate { OpenBossSearch(); };
            navigation.Controls.Add(back);
            navigation.Controls.Add(forward);
            navigation.Controls.Add(refresh);
            navigation.Controls.Add(_browserAddress);
            navigation.Controls.Add(go);
            navigation.Controls.Add(search);
            layout.Controls.Add(navigation, 0, 0);
            _browser = new WebView2 { Dock = DockStyle.Fill, DefaultBackgroundColor = Color.White };
            layout.Controls.Add(_browser, 0, 1);
            return layout;
        }

        private void AddJobTab(string filter, string caption)
        {
            TabPage page = new TabPage(caption);
            page.Tag = filter;
            DataGridView grid = new DataGridView();
            grid.Dock = DockStyle.Fill;
            grid.ReadOnly = true;
            grid.AllowUserToAddRows = false;
            grid.AllowUserToDeleteRows = false;
            grid.AllowUserToResizeRows = false;
            grid.MultiSelect = false;
            grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
            grid.RowHeadersVisible = false;
            grid.AutoGenerateColumns = false;
            grid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
            grid.BackgroundColor = Color.White;
            grid.BorderStyle = BorderStyle.None;
            grid.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
            grid.GridColor = Color.FromArgb(232, 236, 242);
            grid.ColumnHeadersHeight = 38;
            grid.RowTemplate.Height = 34;
            grid.EnableHeadersVisualStyles = false;
            grid.ColumnHeadersDefaultCellStyle.BackColor = Color.FromArgb(242, 245, 249);
            grid.ColumnHeadersDefaultCellStyle.ForeColor = Color.FromArgb(62, 77, 98);
            grid.DefaultCellStyle.SelectionBackColor = Color.FromArgb(220, 235, 250);
            grid.DefaultCellStyle.SelectionForeColor = Color.FromArgb(34, 45, 61);
            grid.DefaultCellStyle.Padding = new Padding(5, 0, 5, 0);
            AddColumn(grid, "TodayText", "新增", 70, 8);
            AddColumn(grid, "TitleText", "职位", 210, 28);
            AddColumn(grid, "CompanyText", "公司", 160, 19);
            AddColumn(grid, "RecruiterActivityDisplay", "HR 最近活跃", 125, 17);
            AddColumn(grid, "SalaryDisplay", "页面薪资", 110, 12);
            AddColumn(grid, "ExperienceDisplay", "工作经验", 90, 10);
            AddColumn(grid, "LocationDisplay", "地点", 140, 16);
            AddColumn(grid, "HiringCheckDisplay", "招聘核验", 180, 22);
            AddColumn(grid, "DecisionDisplay", "筛选结果", 110, 12);
            AddColumn(grid, "DuplicateText", "同岗", 84, 8);
            grid.CurrentCellChanged += delegate { if (_jobTabs.SelectedTab == page) ShowSelectedEntry(); };
            page.Controls.Add(grid);
            _jobTabs.TabPages.Add(page);
            _grids.Add(filter, grid);
            _jobTabPages.Add(filter, page);
        }

        private static bool HasRecruiterActivityFilter(string filter)
        {
            return filter == "today" || filter == "recommend";
        }

        private void AddRecruiterActivityRow(TableLayoutPanel grid)
        {
            int row = grid.RowCount++;
            grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            Label label = new Label { Text = "HR 最近活跃", Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft };
            ComboBox picker = new ComboBox { AccessibleName = label.Text, DropDownStyle = ComboBoxStyle.DropDownList, Width = 125 };
            picker.Items.AddRange(new[] { "不限", "今日活跃", "3 日内活跃" });
            picker.SelectedIndex = (int)_recruiterActivityFilter;
            picker.SelectedIndexChanged += delegate
            {
                if (picker.SelectedIndex < 0) return;
                _recruiterActivityFilter = (RecruiterActivityFilter)picker.SelectedIndex;
                RefreshActivityViews(DateTime.UtcNow);
            };
            FlowLayoutPanel bar = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill };
            bar.Controls.Add(picker);
            bar.Controls.Add(new Label
            {
                Text = "立即筛选「推荐」和「今日可聊」，本次运行有效，无需保存。",
                AutoSize = true,
                ForeColor = Color.FromArgb(95, 107, 125),
                Padding = new Padding(8, 6, 0, 0)
            });
            grid.Controls.Add(label, 0, row);
            grid.Controls.Add(bar, 1, row);
        }

        private void AddColumn(DataGridView grid, string property, string caption, int width, int fill)
        {
            DataGridViewTextBoxColumn column = new DataGridViewTextBoxColumn();
            column.DataPropertyName = property;
            column.HeaderText = caption;
            column.MinimumWidth = width;
            column.FillWeight = fill;
            column.SortMode = DataGridViewColumnSortMode.NotSortable;
            grid.Columns.Add(column);
        }

        private Button MakeActionButton(string text, Color color)
        {
            Button button = new Button();
            button.Text = text;
            button.Width = 105;
            button.Height = 34;
            button.BackColor = color;
            button.ForeColor = Color.White;
            button.FlatStyle = FlatStyle.Flat;
            button.FlatAppearance.BorderSize = 0;
            button.Margin = new Padding(0, 0, 7, 0);
            return button;
        }

        private void AddSettingHeader(TableLayoutPanel grid, string text)
        {
            int row = grid.RowCount++;
            grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            Label label = new Label { Text = text, Font = new Font(Font, FontStyle.Bold), ForeColor = Color.FromArgb(33, 51, 76), AutoSize = true, Padding = new Padding(0, 18, 0, 8) };
            grid.Controls.Add(label, 0, row);
            grid.SetColumnSpan(label, 2);
        }

        private void AddSettingRow(TableLayoutPanel grid, string caption, out TextBox editor)
        {
            int row = grid.RowCount++;
            grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            Label label = new Label { Text = caption, Dock = DockStyle.Fill, TextAlign = ContentAlignment.TopLeft, Padding = new Padding(0, 8, 8, 5) };
            editor = new TextBox { Dock = DockStyle.Fill, Margin = new Padding(0, 4, 0, 6) };
            grid.Controls.Add(label, 0, row);
            grid.Controls.Add(editor, 1, row);
        }

        private void AddControlRow(TableLayoutPanel grid, Control control)
        {
            int row = grid.RowCount++;
            grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            grid.Controls.Add(control, 1, row);
            control.Margin = new Padding(0, 5, 0, 8);
        }

        private void PopulateSettings()
        {
            UserSettings settings = _store.Data.Settings ?? UserSettings.CreateDefault();
            _termsBox.Text = String.Join(Environment.NewLine, settings.SearchTerms ?? new List<string>());
            _cityBox.Text = settings.City ?? "厦门";
            _cityCodeBox.Text = settings.CityCode ?? "101230200";
            _salaryMinBox.Value = Math.Min(_salaryMinBox.Maximum, Math.Max(_salaryMinBox.Minimum, settings.SalaryMinK));
            _salaryMaxBox.Value = Math.Min(_salaryMaxBox.Maximum, Math.Max(_salaryMaxBox.Minimum, settings.SalaryMaxK));
            foreach (CheckBox box in _experienceBoxes)
                box.Checked = settings.ExperienceFilters != null && settings.ExperienceFilters.Contains(box.Text);
            _descriptionKeywordsBox.Text = String.Join(Environment.NewLine, JobRules.CleanKeywordTerms(settings.DescriptionKeywords));
            _excludedTitleTermsBox.Text = String.Join(Environment.NewLine, JobRules.CleanKeywordTerms(settings.ExcludedTitleTerms));
            if (_blockedCompaniesBox != null)
                _blockedCompaniesBox.Text = String.Join(Environment.NewLine, JobRules.CleanBlockedCompanies(settings.BlockedCompanies));
            _autoSyncBox.Checked = settings.AutoSync;
            _intervalBox.Value = Math.Min(_intervalBox.Maximum, Math.Max(_intervalBox.Minimum, settings.SyncIntervalHours));
            _desktopSettingsBaseline = ReadSettingsFromFields();
        }

        private void RefreshAllViews()
        {
            DateTime nowUtc = DateTime.UtcNow;
            _activityViewsDate = JobRules.GetChinaDate(nowUtc);
            InvalidateLanViews();
            Dictionary<JobRecord, DateTime> firstSeenDates = BuildCanonicalFirstSeenDates();
            foreach (string filter in _grids.Keys) RefreshGrid(filter, nowUtc, firstSeenDates);
            UpdateCounts();
            ShowSelectedEntry();
        }

        private void RefreshActivityViews(DateTime nowUtc)
        {
            DateTime date = JobRules.GetChinaDate(nowUtc);
            if (_activityViewsDate != date) InvalidateLanViews();
            _activityViewsDate = date;
            Dictionary<JobRecord, DateTime> firstSeenDates = BuildCanonicalFirstSeenDates();
            RefreshGrid("today", nowUtc, firstSeenDates, true);
            RefreshGrid("recommend", nowUtc, firstSeenDates, true);
            UpdateCounts();
            ShowSelectedEntry();
        }

        private void RefreshGrid(string filter, DateTime nowUtc, Dictionary<JobRecord, DateTime> firstSeenDates, bool keepSelection = false)
        {
            RecruiterActivityFilter activityFilter = HasRecruiterActivityFilter(filter) ? _recruiterActivityFilter : RecruiterActivityFilter.Any;
            List<DisplayEntry> entries = BuildDisplayEntries(filter, nowUtc, firstSeenDates, activityFilter);
            _visibleEntries[filter] = entries;
            DataGridView grid = _grids[filter];
            DisplayEntry priorEntry = keepSelection && grid.CurrentRow != null ? grid.CurrentRow.DataBoundItem as DisplayEntry : null;
            grid.DataSource = new BindingList<DisplayEntry>(entries);
            foreach (DataGridViewRow row in grid.Rows)
            {
                DisplayEntry entry = row.DataBoundItem as DisplayEntry;
                if (entry == null) continue;
                if (entry.Primary.Decision == "recommend") row.DefaultCellStyle.ForeColor = Color.FromArgb(25, 91, 65);
                else if (entry.Primary.Decision == "review") row.DefaultCellStyle.ForeColor = Color.FromArgb(131, 88, 18);
                else row.DefaultCellStyle.ForeColor = Color.FromArgb(115, 120, 129);
                if (priorEntry != null && entry.Members.Contains(priorEntry.Primary)) grid.CurrentCell = row.Cells[0];
            }
            _jobTabPages[filter].Text = GetFilterCaption(filter) + " (" + entries.Count + ")";
        }

        private List<DisplayEntry> BuildDisplayEntries(string filter, DateTime nowUtc, Dictionary<JobRecord, DateTime> firstSeenDates, RecruiterActivityFilter activityFilter)
        {
            Dictionary<string, List<JobRecord>> groups = new Dictionary<string, List<JobRecord>>(StringComparer.OrdinalIgnoreCase);
            foreach (JobRecord job in _store.Data.Jobs ?? Enumerable.Empty<JobRecord>())
            {
                if (job == null || !MatchesFilter(job, filter, nowUtc, firstSeenDates)) continue;
                string near = JobRules.GetNearDuplicateKey(job);
                string groupKey = String.IsNullOrEmpty(near) ? "single:" + JobRules.GetStableKey(job) : job.Availability + "|" + job.Decision + "|" + job.Disposition + "|" + near;
                List<JobRecord> group;
                if (!groups.TryGetValue(groupKey, out group))
                {
                    group = new List<JobRecord>();
                    groups.Add(groupKey, group);
                }
                group.Add(job);
            }
            List<DisplayEntry> entries = new List<DisplayEntry>();
            foreach (List<JobRecord> group in groups.Values)
            {
                JobRecord primary = group.Where(x => JobRules.MatchesRecruiterActivity(x, activityFilter, nowUtc))
                    .OrderByDescending(x => x.DetailStatus == "read").ThenByDescending(x => (x.Description ?? String.Empty).Length).FirstOrDefault();
                if (primary != null)
                    entries.Add(new DisplayEntry(group, primary, _store.Data.Settings, group.Min(job => firstSeenDates[job]), nowUtc));
            }
            return entries.OrderByDescending(x => x.IsRecommended)
                .ThenByDescending(x => x.IsNewToday)
                .ThenByDescending(x => x.EffectiveFirstSeenUtc)
                .ThenBy(x => x.QueryOrder)
                .ThenBy(x => x.Primary.Title ?? String.Empty, StringComparer.CurrentCultureIgnoreCase)
                .ToList();
        }

        private bool MatchesFilter(JobRecord job, string filter, DateTime nowUtc, Dictionary<JobRecord, DateTime> firstSeenDates)
        {
            string decision = job.Decision ?? "review";
            string disposition = job.Disposition ?? "none";
            if (filter == "offline") return "offline".Equals(job.Availability, StringComparison.OrdinalIgnoreCase);
            if (filter == "today") return JobRules.IsUnprocessedRecommendation(job) && JobRules.IsChinaToday(firstSeenDates[job], nowUtc);
            if (filter == "recommend") return JobRules.IsUnprocessedRecommendation(job);
            if (filter == "review") return decision == "review" && disposition == "none";
            if (filter == "exclude") return decision == "exclude" && disposition == "none" && !"offline".Equals(job.Availability, StringComparison.OrdinalIgnoreCase);
            if (filter == "reviewed") return disposition == "reviewed";
            if (filter == "contacted") return disposition == "contacted";
            if (filter == "skipped") return disposition == "skipped";
            return true;
        }

        private string GetFilterCaption(string filter)
        {
            if (filter == "today") return "今日可聊";
            if (filter == "recommend") return "推荐";
            if (filter == "review") return "待核实";
            if (filter == "exclude") return "已排除";
            if (filter == "offline") return "已下线";
            if (filter == "reviewed") return "已复核";
            if (filter == "contacted") return "已联系";
            if (filter == "skipped") return "已跳过";
            return "全部";
        }

        private void UpdateCounts()
        {
            int today = _visibleEntries.ContainsKey("today") ? _visibleEntries["today"].Count : 0;
            int review = _visibleEntries.ContainsKey("review") ? _visibleEntries["review"].Count : 0;
            int rec = _visibleEntries.ContainsKey("recommend") ? _visibleEntries["recommend"].Count : 0;
            _countsLabel.Text = "今日新增可聊 " + today + "　·　推荐 " + rec + "　·　待核实 " + review;
        }

        private Dictionary<JobRecord, DateTime> BuildCanonicalFirstSeenDates()
        {
            Dictionary<JobRecord, DateTime> dates = new Dictionary<JobRecord, DateTime>();
            // Roles share the earliest observation even when their records appear on different tabs.
            var roles = (_store.Data.Jobs ?? Enumerable.Empty<JobRecord>())
                .Where(job => job != null)
                .GroupBy(JobRules.GetNearDuplicateKey, StringComparer.OrdinalIgnoreCase);
            foreach (var role in roles)
            {
                DateTime? firstSeen = role.Key.Length == 0 ? (DateTime?)null : role.Min(job => job.FirstObservedUtc);
                foreach (JobRecord job in role)
                    dates[job] = firstSeen ?? job.FirstObservedUtc;
            }
            return dates;
        }

        private void ShowSelectedEntry()
        {
            if (_jobTabs == null || _jobTabs.SelectedTab == null) return;
            string filter = _jobTabs.SelectedTab.Tag as string;
            if (String.IsNullOrEmpty(filter) || !_grids.ContainsKey(filter)) return;
            DataGridView grid = _grids[filter];
            _selectedEntry = grid.CurrentRow == null ? null : grid.CurrentRow.DataBoundItem as DisplayEntry;
            _reviewButton.Enabled = _selectedEntry != null;
            _contactButton.Enabled = _selectedEntry != null;
            _skipButton.Enabled = _selectedEntry != null;
            _undoButton.Enabled = _selectedEntry != null && _selectedEntry.Members.Any(x => (x.Disposition ?? "none") != "none");
            _openJobButton.Enabled = !_isSyncing && _selectedEntry != null && !String.IsNullOrWhiteSpace(_selectedEntry.Primary.Url);
            UpdateCompanyBlockButton();
            if (_selectedEntry == null)
            {
                if (HasRecruiterActivityFilter(filter) && _recruiterActivityFilter != RecruiterActivityFilter.Any)
                {
                    _detailsBox.Text = "没有符合当前 HR 活跃条件的岗位。可在“搜索设置”将“HR 最近活跃”改为“不限”。";
                    return;
                }
                _detailsBox.Text = filter == "today"
                    ? "今天还没有符合条件且完成详情核验的新增职位。\r\n\r\n新结果会按 BOSS 页面首次观察时间记录；未显示具体发布日期时会明确显示“未知”。"
                    : "选择一条职位，查看筛选依据、首次观察时间和原始职位链接。";
                return;
            }
            List<string> lines = new List<string>();
            DateTime nowUtc = DateTime.UtcNow;
            if (_selectedEntry.Members.Count > 1)
                lines.Add("疑似重复组：公司、职位标题和城市相同；保留 " + _selectedEntry.Members.Count + " 条原始记录及链接，需人工确认是否为重复招聘。\r\n");
            IEnumerable<JobRecord> detailMembers = _selectedEntry.Members;
            if (HasRecruiterActivityFilter(filter) && _recruiterActivityFilter != RecruiterActivityFilter.Any)
                detailMembers = detailMembers.OrderByDescending(x => x == _selectedEntry.Primary);
            foreach (JobRecord job in detailMembers)
            {
                lines.Add("职位：" + (job.Title ?? "未读取"));
                lines.Add("公司：" + (job.Company ?? "未读取"));
                lines.Add("HR 最近活跃：" + FormatRecruiterActivity(job, nowUtc) + (job.RecruiterActivityObservedUtc.HasValue
                    ? "（观察于 " + FormatChinaTime(job.RecruiterActivityObservedUtc.Value) + "，北京时间）" : String.Empty));
                lines.Add("页面薪资：" + FormatSalary(job.SalaryText));
                lines.Add("工作经验：" + FormatExperience(job.Experience));
                lines.Add("地点：" + (String.IsNullOrWhiteSpace(job.LocationText) ? job.City ?? "未读取" : job.LocationText));
                lines.Add("结论：" + DecisionLabel(job) + "　处理状态：" + DispositionLabel(job.Disposition));
                lines.Add("首次观察：" + FormatChinaTime(job.FirstObservedUtc) + "　最近观察：" + FormatChinaTime(job.LastSeenUtc));
                lines.Add("招聘核验：" + FormatHiringCheck(job));
                lines.Add("发布日期：" + (job.PublishedDateUtc.HasValue ? FormatChinaDate(job.PublishedDateUtc.Value) : "未读取到可核实的具体日期") +
                    (String.IsNullOrWhiteSpace(job.PublishDateText) ? String.Empty : "（页面文字：" + job.PublishDateText + "）"));
                lines.Add("详情状态：" + (job.DetailStatus == "read" ? "已读取" : job.DetailStatus == "inline" ? "列表含职责摘要" : "未读取/不完整"));
                if (job.Evidence != null && job.Evidence.Count > 0)
                {
                    lines.Add("筛选依据：");
                    foreach (string item in job.Evidence) lines.Add("  · " + item);
                }
                lines.Add("原始链接：");
                foreach (string url in AllUrls(job)) lines.Add("  " + url);
                if (!String.IsNullOrWhiteSpace(job.Description))
                {
                    lines.Add("职位详情摘录：");
                    lines.Add(job.Description.Length > 1400 ? job.Description.Substring(0, 1400) + "…" : job.Description);
                }
                lines.Add("\r\n────────────────────────────────────────\r\n");
            }
            _detailsBox.Text = String.Join(Environment.NewLine, lines);
        }

        private void SetDisposition(string disposition)
        {
            if (_selectedEntry == null) return;
            try { SaveDisposition(_selectedEntry, disposition); }
            catch (Exception ex) { ReportSaveFailure("本地保存失败：" + ex.Message); }
        }

        private void SaveDisposition(DisplayEntry entry, string disposition)
        {
            string[] previousDispositions = entry.Members.Select(job => job.Disposition).ToArray();
            DateTime?[] previousDates = entry.Members.Select(job => job.DispositionAtUtc).ToArray();
            const string message = "已更新职位处理状态";
            DateTime? time = disposition == "none" ? (DateTime?)null : DateTime.UtcNow;
            foreach (JobRecord job in entry.Members)
            {
                job.Disposition = disposition;
                job.DispositionAtUtc = time;
            }
            try { SaveStoreWithStatus(_isSyncing ? null : message); }
            catch
            {
                for (int i = 0; i < entry.Members.Count; i++)
                {
                    entry.Members[i].Disposition = previousDispositions[i];
                    entry.Members[i].DispositionAtUtc = previousDates[i];
                }
                throw;
            }
            RefreshAllViews();
            if (!_isSyncing) SetStatus(message, false);
        }

        private void ToggleSelectedCompanyBlock()
        {
            if (_isSyncing || _selectedEntry == null || _store.Data.Settings == null) return;
            string company = (_selectedEntry.Primary.Company ?? String.Empty).Trim();
            string normalized = JobRules.NormalizeCompanyName(company);
            if (normalized.Length == 0) return;
            UserSettings settings = LanSettings.FromUserSettings(_store.Data.Settings).ToUserSettings();
            bool isBlocked = JobRules.IsCompanyBlocked(company, settings.BlockedCompanies);
            if (isBlocked)
                settings.BlockedCompanies = settings.BlockedCompanies
                    .Where(x => JobRules.NormalizeCompanyName(x) != normalized).ToList();
            else
                settings.BlockedCompanies.Add(company);
            settings.BlockedCompanies = JobRules.CleanBlockedCompanies(settings.BlockedCompanies);
            string message = isBlocked ? "已解除公司屏蔽：" + company : "已屏蔽公司：" + company;
            try { SaveSettings(settings, message); }
            catch (Exception ex)
            {
                ReportSaveFailure("本地保存失败：" + ex.Message);
                return;
            }
            _blockedCompaniesBox.Text = String.Join(Environment.NewLine, settings.BlockedCompanies);
            _desktopSettingsBaseline.BlockedCompanies = new List<string> { _blockedCompaniesBox.Text };
            SetStatus(message, false);
        }

        private void UpdateCompanyBlockButton()
        {
            if (_blockCompanyButton == null) return;
            string company = _selectedEntry == null ? String.Empty : _selectedEntry.Primary.Company;
            bool isBlocked = !String.IsNullOrWhiteSpace(company) &&
                JobRules.IsCompanyBlocked(company, _store.Data.Settings == null ? null : _store.Data.Settings.BlockedCompanies);
            _blockCompanyButton.Text = isBlocked ? "解除公司屏蔽" : "屏蔽公司";
            _blockCompanyButton.Enabled = !_isSyncing && !String.IsNullOrWhiteSpace(company);
        }

        private async void OpenSelectedJob()
        {
            if (_isSyncing || _selectedEntry == null || String.IsNullOrWhiteSpace(_selectedEntry.Primary.Url)) return;
            if (!_browserReady || _browser.CoreWebView2 == null)
            {
                _mainTabs.SelectedTab = _browserPage;
                SetStatus("内置 BOSS 网页尚未就绪，暂时无法打开原职位。", false);
                return;
            }
            _mainTabs.SelectedTab = _browserPage;
            await CheckOpenedJobAsync(_selectedEntry.Primary);
        }

        private void ReportSaveFailure(string message)
        {
            if (_isSyncing) MessageBox.Show(this, message, "保存失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
            else SetStatus(message, false);
        }

        private void SaveStoreWithStatus(string message)
        {
            string previousStatus = _store.Data.LastStatus;
            DateTime? previousTime = _store.Data.LastStatusAtUtc;
            if (message != null)
            {
                _store.Data.LastStatus = message;
                _store.Data.LastStatusAtUtc = DateTime.UtcNow;
            }
            try { _store.Save(); }
            catch
            {
                _store.Data.LastStatus = previousStatus;
                _store.Data.LastStatusAtUtc = previousTime;
                throw;
            }
        }

        private void SetStatus(string message, bool persist)
        {
            if (_isSyncing) _lanCollectionStatus = message;
            _headlineStatus.Text = message;
            _statusBarText.Text = message;
            _statusBarTime.Text = DateTime.Now.ToString("HH:mm");
            if (persist)
            {
                _store.Data.LastStatus = message;
                _store.Data.LastStatusAtUtc = DateTime.UtcNow;
            }
            UpdateNextUpdateLabel();
        }

        private void UpdateStatusLabels()
        {
            string message = _store.LoadError ?? _store.Data.LastStatus ?? "工作台已就绪";
            _headlineStatus.Text = message;
            _statusBarText.Text = message;
            _statusBarTime.Text = _store.Data.LastStatusAtUtc.HasValue ? FormatChinaTime(_store.Data.LastStatusAtUtc.Value) : "本机保存";
            UpdateNextUpdateLabel();
        }

        private void UpdateNextUpdateLabel()
        {
            if (_store == null || _store.Data == null || _store.Data.Settings == null) return;
            UserSettings settings = _store.Data.Settings;
            if (!settings.AutoSync)
            {
                _nextUpdateLabel.Text = "自动更新已关闭；你可以随时点“立即更新”。";
                return;
            }
            if (_store.Data.SyncPaused)
            {
                _nextUpdateLabel.Text = "自动更新已暂停；请在 BOSS 网页处理登录/验证或页面问题后，手动点击“立即更新”。";
                return;
            }
            if (!_store.Data.LastSyncUtc.HasValue)
            {
                _nextUpdateLabel.Text = "首次同步需手动登录并启动；成功后每 " + settings.SyncIntervalHours + " 小时自动更新（程序运行时）。";
                return;
            }
            DateTime scheduleBase = _store.Data.LastSyncAttemptUtc.HasValue && _store.Data.LastSyncAttemptUtc.Value > _store.Data.LastSyncUtc.Value
                ? _store.Data.LastSyncAttemptUtc.Value : _store.Data.LastSyncUtc.Value;
            DateTime due = scheduleBase.AddHours(settings.SyncIntervalHours);
            _nextUpdateLabel.Text = "上次成功更新：" + FormatChinaTime(_store.Data.LastSyncUtc.Value) +
                (scheduleBase > _store.Data.LastSyncUtc.Value ? "　·　上次尝试：" + FormatChinaTime(scheduleBase) : String.Empty) +
                "　·　下次计划：" + FormatChinaTime(due) +
                (due <= DateTime.UtcNow ? "（即将开始）" : String.Empty);
        }

        private UserSettings _desktopSettingsBaseline;

        private UserSettings ReadSettingsFromFields()
        {
            return new UserSettings
            {
                SearchTerms = new List<string> { _termsBox.Text },
                DescriptionKeywords = _descriptionKeywordsBox.Lines.ToList(),
                ExcludedTitleTerms = _excludedTitleTermsBox.Lines.ToList(),
                BlockedCompanies = new List<string> { _blockedCompaniesBox.Text },
                City = _cityBox.Text,
                CityCode = _cityCodeBox.Text,
                SalaryMinK = (int)_salaryMinBox.Value,
                SalaryMaxK = (int)_salaryMaxBox.Value,
                ExperienceFilters = _experienceBoxes.Where(box => box.Checked).Select(box => box.Text).ToList(),
                AutoSync = _autoSyncBox.Checked,
                SyncIntervalHours = (int)_intervalBox.Value
            };
        }

        private static IEnumerable<string> SplitSettingsTerms(IEnumerable<string> terms)
        {
            return (terms ?? Enumerable.Empty<string>()).SelectMany(value => (value ?? String.Empty)
                .Split(new[] { '\r', '\n', ';', '；' }, StringSplitOptions.RemoveEmptyEntries));
        }

        private static string NormalizeAndValidateSettings(UserSettings settings)
        {
            settings.SearchTerms = SplitSettingsTerms(settings.SearchTerms).Select(x => x.Trim()).Where(x => x.Length > 0)
                .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            settings.BlockedCompanies = JobRules.CleanBlockedCompanies(SplitSettingsTerms(settings.BlockedCompanies));
            settings.DescriptionKeywords = JobRules.CleanKeywordTerms(settings.DescriptionKeywords);
            settings.ExcludedTitleTerms = JobRules.CleanKeywordTerms(settings.ExcludedTitleTerms);
            settings.City = (settings.City ?? String.Empty).Trim();
            settings.CityCode = (settings.CityCode ?? String.Empty).Trim();
            if (settings.SearchTerms.Count == 0) return "至少填写一个搜索方向。";
            if (settings.City.Length == 0 || settings.CityCode.Length == 0) return "请填写目标城市和对应的 BOSS 城市代码。";
            if (settings.SalaryMinK < 0 || settings.SalaryMinK > 300 || settings.SalaryMaxK < 1 || settings.SalaryMaxK > 300)
                return "目标薪资下限应为 0–300K，上限应为 1–300K。";
            if (settings.SalaryMinK > settings.SalaryMaxK) return "目标薪资下限不能高于上限。";
            if (settings.SyncIntervalHours < 3 || settings.SyncIntervalHours > 72) return "自动更新间隔应为 3–72 小时。";
            if (settings.ExperienceFilters == null || settings.ExperienceFilters.Except(JobRules.ExperienceOptions).Any())
                return "工作经验包含未知选项。";
            settings.ExperienceFilters = JobRules.ExperienceOptions.Where(settings.ExperienceFilters.Contains).ToList();
            return null;
        }

        private void SaveSettings(UserSettings settings, string message = null)
        {
            UserSettings previousSettings = _store.Data.Settings;
            List<JobRecord> previousJobs = _store.Data.Jobs;
            List<JobRecord> jobs = (previousJobs ?? new List<JobRecord>()).Where(job => job != null).Select(CloneRecord).ToList();
            foreach (JobRecord job in jobs) JobRules.Evaluate(job, settings);
            _store.Data.Settings = settings;
            _store.Data.Jobs = jobs;
            try
            {
                SaveStoreWithStatus(message);
            }
            catch
            {
                _store.Data.Settings = previousSettings;
                _store.Data.Jobs = previousJobs;
                throw;
            }
            if (!LanSettings.AreEqual(previousSettings, settings)) _lanSettingsRevision++;
            RefreshAllViews();
            UpdateNextUpdateLabel();
        }

        private bool SaveSettingsFromFields(bool showToast)
        {
            if (_isSyncing) return false;
            UserSettings settings = ReadSettingsFromFields();
            string validation = NormalizeAndValidateSettings(settings);
            if (validation != null)
            {
                MessageBox.Show(this, validation, "搜索设置", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return false;
            }
            try { SaveSettings(settings); }
            catch (Exception ex)
            {
                SetStatus("保存搜索设置失败：" + ex.Message, false);
                return false;
            }
            PopulateSettings();
            if (showToast) SetStatus("搜索设置已保存，现有结果已按新条件重新筛选", false);
            return true;
        }

        private void UpdateButtonState(bool syncing)
        {
            _isSyncing = syncing;
            _updateButton.Enabled = !syncing;
            _stopButton.Enabled = syncing;
            _openJobButton.Enabled = !syncing && _selectedEntry != null && !String.IsNullOrWhiteSpace(_selectedEntry.Primary.Url);
            if (_settingsPage != null) _settingsPage.Enabled = !syncing;
            if (_browserNavigationPanel != null) _browserNavigationPanel.Enabled = !syncing;
            if (_browserAddress != null) _browserAddress.Enabled = !syncing;
            UpdateCompanyBlockButton();
        }

        private void PersistFailureStatus(string message, bool showDialog)
        {
            _store.Data.LastStatus = message;
            _store.Data.LastCollectionStatus = message;
            _store.Data.LastStatusAtUtc = DateTime.UtcNow;
            SetStatus(message, false);
            try { _store.Save(); }
            catch (Exception ex) { SetStatus(message + "（状态未能写入本地：" + ex.Message + "）", false); }
            if (showDialog) MessageBox.Show(this, message, "更新状态", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        private string DecisionLabel(JobRecord job)
        {
            if (job != null && "offline".Equals(job.Availability, StringComparison.OrdinalIgnoreCase)) return "已下线";
            if (job != null && job.Decision == "recommend") return "符合条件";
            if (job != null && job.Decision == "exclude") return "已排除";
            return "待核实";
        }

        private static string FormatHiringCheck(JobRecord job)
        {
            DateTime? checkedUtc = JobRules.GetEffectiveDetailCheckUtc(job);
            string time = checkedUtc.HasValue ? FormatChinaTime(checkedUtc.Value) : "时间未记录";
            if ("offline".Equals(job.Availability, StringComparison.OrdinalIgnoreCase)) return "已下线 · " + time;
            if (JobRules.IsDetailPageMissing(job)) return "详情页不存在 · " + time;
            if (!checkedUtc.HasValue)
                return "active".Equals(job.Availability, StringComparison.OrdinalIgnoreCase) ? "列表可见 · 待核验" : "待核验";
            string checkedAvailability = job.LastDetailAvailability ?? job.Availability;
            if ("active".Equals(checkedAvailability, StringComparison.OrdinalIgnoreCase)) return "在招 · " + time;
            if ("offline".Equals(checkedAvailability, StringComparison.OrdinalIgnoreCase)) return "待复查 · " + time;
            return "已核验 · " + time;
        }

        private static string FormatRecruiterActivity(JobRecord job, DateTime nowUtc)
        {
            if (String.IsNullOrWhiteSpace(job.RecruiterActivityText) || !job.RecruiterActivityObservedUtc.HasValue) return "未获取";
            return job.RecruiterActivityText + (JobRules.IsChinaToday(job.RecruiterActivityObservedUtc.Value, nowUtc)
                ? String.Empty : " · 旧记录");
        }

        private string DispositionLabel(string disposition)
        {
            if (disposition == "reviewed") return "已复核";
            if (disposition == "contacted") return "已联系";
            if (disposition == "skipped") return "已跳过";
            return "未处理";
        }

        private static string FormatSalary(string salary)
        {
            if (String.IsNullOrWhiteSpace(salary) || salary.Trim() == "元" || salary.Trim() == "K" || salary.IndexOf("登录查看", StringComparison.OrdinalIgnoreCase) >= 0)
                return "未显示";
            return JobRules.FormatSalaryForComparison(salary);
        }

        private static string FormatExperience(string experience)
        {
            return String.IsNullOrWhiteSpace(experience) ? "未读取" : experience;
        }

        private static IEnumerable<string> AllUrls(JobRecord job)
        {
            List<string> urls = new List<string>();
            if (!String.IsNullOrWhiteSpace(job.Url)) urls.Add(job.Url);
            foreach (string url in job.SourceUrls ?? new List<string>())
                if (!String.IsNullOrWhiteSpace(url) && !urls.Contains(url, StringComparer.OrdinalIgnoreCase)) urls.Add(url);
            return urls;
        }

        private static string FormatChinaTime(DateTime utc)
        {
            DateTime value = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), ChinaTimeZone());
            return value.ToString("yyyy-MM-dd HH:mm");
        }

        private static string FormatChinaDate(DateTime utc)
        {
            return TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), ChinaTimeZone()).ToString("yyyy-MM-dd");
        }

        private static TimeZoneInfo ChinaTimeZone()
        {
            try { return TimeZoneInfo.FindSystemTimeZoneById("China Standard Time"); }
            catch { return TimeZoneInfo.Utc; }
        }

        private static bool IsBossHost(string host)
        {
            return String.Equals(host, "zhipin.com", StringComparison.OrdinalIgnoreCase) || host.EndsWith(".zhipin.com", StringComparison.OrdinalIgnoreCase);
        }

        private sealed class DisplayEntry
        {
            public JobRecord Primary { get; private set; }
            public List<JobRecord> Members { get; private set; }
            public string TodayText { get; private set; }
            public string TitleText { get; private set; }
            public string CompanyText { get; private set; }
            public string SalaryDisplay { get; private set; }
            public string ExperienceDisplay { get; private set; }
            public string LocationDisplay { get; private set; }
            public string HiringCheckDisplay { get; private set; }
            public string RecruiterActivityDisplay { get; private set; }
            public string DecisionDisplay { get; private set; }
            public string DuplicateText { get; private set; }
            public bool IsRecommended { get; private set; }
            public bool IsNewToday { get; private set; }
            public int QueryOrder { get; private set; }
            public DateTime EffectiveFirstSeenUtc { get; private set; }

            public DisplayEntry(List<JobRecord> members, JobRecord primary, UserSettings settings, DateTime effectiveFirstSeenUtc, DateTime nowUtc)
            {
                Members = members;
                Primary = primary;
                IsRecommended = Primary.Decision == "recommend";
                EffectiveFirstSeenUtc = effectiveFirstSeenUtc;
                IsNewToday = JobRules.IsChinaToday(effectiveFirstSeenUtc, nowUtc);
                TodayText = IsNewToday ? "今日新增" : String.Empty;
                TitleText = Primary.Title ?? "标题未读取";
                CompanyText = Primary.Company ?? "公司未读取";
                SalaryDisplay = FormatSalary(Primary.SalaryText);
                ExperienceDisplay = FormatExperience(Primary.Experience);
                LocationDisplay = String.IsNullOrWhiteSpace(Primary.LocationText) ? Primary.City ?? "地点未读取" : Primary.LocationText;
                HiringCheckDisplay = FormatHiringCheck(Primary);
                RecruiterActivityDisplay = FormatRecruiterActivity(Primary, nowUtc);
                DecisionDisplay = "offline".Equals(Primary.Availability, StringComparison.OrdinalIgnoreCase) ? "已下线" :
                    Primary.Decision == "recommend" ? "符合条件" : Primary.Decision == "exclude" ? "已排除" : "待核实";
                DuplicateText = members.Count > 1 ? "疑似重复 ×" + members.Count : String.Empty;
                string query = (Primary.SearchTerms ?? new List<string>()).FirstOrDefault();
                int order = settings == null || settings.SearchTerms == null ? 0 : settings.SearchTerms.FindIndex(x => String.Equals(x, query, StringComparison.OrdinalIgnoreCase));
                QueryOrder = order < 0 ? Int32.MaxValue : order;
            }
        }
    }
}
