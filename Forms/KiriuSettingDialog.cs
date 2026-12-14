using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using XelLauncher.Helpers;
using XelLauncher.Models;

namespace XelLauncher.Forms
{
    /// <summary>
    /// Official Hypergryph-style dark rounded settings dialog.
    /// Faithfully reproduces the official layout (left rail, grouped rounded cards,
    /// white radio/checkbox indicators, hover chevron rows, thin dark custom scrollbar)
    /// while preserving all launcher settings, migrated top-bar tools, live logs, and updater.
    /// </summary>
    public sealed class KiriuSettingDialog : Form
    {
        private static readonly Color LeftRailBg = Color.FromArgb(20, 21, 23);
        private static readonly Color RightAreaBg = Color.FromArgb(26, 27, 30);
        private static readonly Color CardBg = Color.FromArgb(35, 36, 40);
        private static readonly Color CardBorder = Color.FromArgb(46, 48, 53);
        private static readonly Color DividerColor = Color.FromArgb(46, 48, 53);
        private static readonly Color NavSelectedBg = Color.FromArgb(64, 65, 69);
        private static readonly Color NavHoverBg = Color.FromArgb(40, 41, 45);
        private static readonly Color RowHoverBg = Color.FromArgb(48, 50, 56);
        private static readonly Color TextPrimary = Color.FromArgb(238, 240, 244);
        private static readonly Color TextSecondary = Color.FromArgb(142, 146, 154);

        private readonly Overview _overview;
        private readonly Panel _leftPanel;
        private readonly Panel _rightPanel;
        private readonly Panel _contentHost;
        private readonly List<KiriuNavItem> _navItems = new();
        private readonly Control[] _pages = new Control[4];
        private int _activeTab = -1;

        // Live log viewer
        private RichTextBox _logBox;

        // Updater state & controls
        private UpdateInfo _updateInfo;
        private CancellationTokenSource _downloadCts;
        private bool _isDownloadingUpdate;
        private KiriuSectionCard _versionCard;
        private KiriuChevronRow _checkUpdateRow;
        private Label _updateMetaLabel;
        private Panel _updateActionPanel;
        private KiriuFlatButton _btnDownloadSetup;
        private KiriuFlatButton _btnDownloadPortable;
        private KiriuFlatButton _btnOpenNetdisk;
        private KiriuFlatButton _btnCancelDownload;
        private KiriuProgressBar _downloadProgress;
        private Label _downloadStatusLabel;
        private RichTextBox _changelogBox;
        private KiriuScrollViewport _aboutViewport;

        // Bound launcher setting values
        public bool StartWithWindows { get; private set; }
        public bool CheckGameUpdates { get; private set; }
        public bool ArchiveLauncherImages { get; private set; }
        public bool MinimizeToTray { get; private set; }
        public bool HideToTrayOnLaunch { get; private set; }
        public bool CloseAfterLaunch { get; private set; }
        public bool UseHardLink { get; private set; }
        public bool HideToolSidebar { get; private set; }
        public bool ShowGameData { get; private set; }
        public string UpdateDownloadSource { get; private set; } = UpdateHelper.DownloadSourceGitHub;

        [DllImport("user32.dll")]
        private static extern bool ReleaseCapture();

        [DllImport("user32.dll")]
        private static extern IntPtr SendMessage(IntPtr hWnd, int msg, int wParam, int lParam);

        private const int WmNcLButtonDown = 0xA1;
        private const int HtCaption = 0x2;
        private const int WmEraseBkgnd = 0x0014;
        private const int WsClipChildren = 0x02000000;

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.Style |= WsClipChildren;
                return cp;
            }
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WmEraseBkgnd)
            {
                m.Result = (IntPtr)1;
                return;
            }
            base.WndProc(ref m);
        }

        public KiriuSettingDialog(Overview overview, int initialTab = 0)
        {
            _overview = overview;
            LoadInitialSettings();

            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.CenterParent;
            ShowInTaskbar = false;
            DoubleBuffered = true;
            BackColor = RightAreaBg;
            ForeColor = TextPrimary;
            Font = new Font("Microsoft YaHei UI", 10F);
            KeyPreview = true;
            Size = new Size(S(880), S(560));

            KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Escape)
                    Close();
            };

            // Left rail
            _leftPanel = new Panel
            {
                Dock = DockStyle.Left,
                Width = S(206),
                BackColor = LeftRailBg,
            };
            _leftPanel.Paint += (s, e) =>
            {
                using var pen = new Pen(DividerColor, 1F);
                e.Graphics.DrawLine(pen, _leftPanel.Width - 1, 0, _leftPanel.Width - 1, _leftPanel.Height);
            };
            AttachDrag(_leftPanel);

            var titlePanel = new Panel
            {
                Dock = DockStyle.Top,
                Height = S(62),
                BackColor = LeftRailBg,
            };
            titlePanel.Paint += TitlePanel_Paint;
            AttachDrag(titlePanel);
            _leftPanel.Controls.Add(titlePanel);

            var navContainer = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = LeftRailBg,
            };
            AttachDrag(navContainer);
            _leftPanel.Controls.Add(navContainer);
            navContainer.BringToFront();

            // Right content area
            _rightPanel = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = RightAreaBg,
            };

            var topBar = new Panel
            {
                Dock = DockStyle.Top,
                Height = S(46),
                BackColor = RightAreaBg,
            };
            AttachDrag(topBar);

            var closeBtn = new KiriuDialogCloseButton
            {
                Size = new Size(S(34), S(34)),
            };
            closeBtn.Click += (s, e) => Close();
            topBar.Controls.Add(closeBtn);
            topBar.SizeChanged += (s, e) =>
            {
                closeBtn.Location = new Point(topBar.Width - closeBtn.Width - S(14), S(8));
            };

            _contentHost = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = RightAreaBg,
                Padding = new Padding(S(20), S(0), S(12), S(18)),
            };

            _rightPanel.Controls.Add(_contentHost);
            _rightPanel.Controls.Add(topBar);

            Controls.Add(_rightPanel);
            Controls.Add(_leftPanel);

            // Navigation tabs matching official structure + dedicated log viewer
            string[] tabTitles =
            {
                "启动器设置",
                "页面展示",
                "软件日志",
                "关于",
            };

            int navY = S(4);
            for (int i = 0; i < tabTitles.Length; i++)
            {
                int idx = i;
                var item = new KiriuNavItem(tabTitles[i])
                {
                    Bounds = new Rectangle(S(14), navY, _leftPanel.Width - S(28), S(42)),
                    Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
                };
                item.Click += (s, e) => SelectTab(idx);
                _navItems.Add(item);
                navContainer.Controls.Add(item);
                navY += S(48);
            }

            _pages[0] = BuildLauncherSettingsPage();
            _pages[1] = BuildDisplayAndMorePage();
            _pages[2] = BuildLogPage();
            _pages[3] = BuildAboutAndUpdatePage();

            foreach (var p in _pages)
            {
                p.Dock = DockStyle.Fill;
                p.Visible = false;
                _contentHost.Controls.Add(p);
            }

            LogHelper.OnLog += OnLogReceived;
            FormClosed += (s, e) =>
            {
                LogHelper.OnLog -= OnLogReceived;
                try { _downloadCts?.Cancel(); } catch { }
                _downloadCts?.Dispose();
                _downloadCts = null;
            };

            Load += (s, e) =>
            {
                closeBtn.Location = new Point(topBar.Width - closeBtn.Width - S(14), S(8));
                LoadCachedUpdateState();
                RefreshLogText();
                SelectTab(Math.Max(0, Math.Min(_pages.Length - 1, initialTab)));
            };

            SizeChanged += (s, e) => ApplyWindowRegion();
            HandleCreated += (s, e) => ApplyWindowRegion();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using var pen = new Pen(Color.FromArgb(58, 60, 66), 1.5F);
            using var path = CreateRoundedRect(new RectangleF(0.5F, 0.5F, Width - 1F, Height - 1F), S(14));
            e.Graphics.DrawPath(pen, path);
        }

        private void ApplyWindowRegion()
        {
            if (Width <= 0 || Height <= 0) return;
            using var path = CreateRoundedRect(new RectangleF(0, 0, Width, Height), S(14));
            var old = Region;
            Region = new Region(path);
            old?.Dispose();
        }

        private void LoadInitialSettings()
        {
            var cfg = ConfigHelper.Load();
            StartWithWindows = Setting.GetStartWithWindowsSafe();
            CheckGameUpdates = cfg.CheckGameUpdates;
            ArchiveLauncherImages = cfg.ArchiveLauncherImages;
            MinimizeToTray = cfg.MinimizeToTray;
            HideToTrayOnLaunch = cfg.HideToTrayOnLaunch;
            CloseAfterLaunch = cfg.CloseAfterLaunch;
            UseHardLink = cfg.UseHardLink;
            HideToolSidebar = cfg.HideToolSidebar;
            ShowGameData = cfg.ShowGameData;
            UpdateDownloadSource = UpdateHelper.NormalizeDownloadSource(cfg.UpdateDownloadSource);
        }

        private void SelectTab(int index)
        {
            if (_activeTab == index) return;
            _activeTab = index;

            for (int i = 0; i < _navItems.Count; i++)
                _navItems[i].Selected = (i == index);

            for (int i = 0; i < _pages.Length; i++)
                _pages[i].Visible = (i == index);

            if (index == 2)
                RefreshLogText();
            else if (_pages[index] is KiriuScrollViewport vp)
                vp.Relayout();
        }

        private void TitlePanel_Paint(object sender, PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;

            KiriuVectorGlyphs.DrawGear(g, S(28), S(31), S(9), TextPrimary);

            using var font = new Font("Microsoft YaHei UI", 12.5F, FontStyle.Bold);
            TextRenderer.DrawText(g, "设置", font, new Point(S(46), S(19)), TextPrimary);
        }

        // =====================================================================
        // Tab 0: 启动器设置 (matches official screenshot cards & all settings)
        // =====================================================================
        private Control BuildLauncherSettingsPage()
        {
            var viewport = new KiriuScrollViewport(S(14));

            // 1. 启动设置
            var startupCard = new KiriuSectionCard("启动设置", null, S(10));
            startupCard.AddRow(new KiriuOptionRow(
                "开机自动启动",
                "开机后自动运行 Kiriu Launcher",
                StartWithWindows,
                isRadio: false,
                onChanged: v => StartWithWindows = v,
                scale: S));
            startupCard.AddRow(new KiriuOptionRow(
                "使用 NTFS 硬链接共享资源",
                "同盘符官服 / B 服共用大体积游戏文件，不占双倍硬盘空间",
                UseHardLink,
                isRadio: false,
                onChanged: v => UseHardLink = v,
                scale: S));
            viewport.AddCard(startupCard);

            // 2. 更新设置
            var updateCard = new KiriuSectionCard("更新设置", null, S(10));
            updateCard.AddRow(new KiriuOptionRow(
                "启动时自动检查游戏更新",
                "启动器打开时自动检测游戏版本更新与预下载状态",
                CheckGameUpdates,
                isRadio: false,
                onChanged: v => CheckGameUpdates = v,
                scale: S));
            updateCard.AddRow(new KiriuOptionRow(
                "归档启动器背景图",
                "自动保存每次拉取的游戏官方背景封面到本地",
                ArchiveLauncherImages,
                isRadio: false,
                onChanged: v => ArchiveLauncherImages = v,
                scale: S));

            bool isNetdisk = UpdateHelper.IsNetdiskDownloadSource(UpdateDownloadSource);
            KiriuOptionRow githubSourceRow = null;
            KiriuOptionRow netdiskSourceRow = null;
            githubSourceRow = new KiriuOptionRow(
                "更新下载源：GitHub 官方源",
                "优先从 GitHub Releases 直连下载更新包",
                !isNetdisk,
                isRadio: true,
                onChanged: v =>
                {
                    if (!v) { githubSourceRow.Checked = true; return; }
                    if (netdiskSourceRow != null) netdiskSourceRow.Checked = false;
                    UpdateDownloadSource = UpdateHelper.DownloadSourceGitHub;
                    RefreshUpdateActionButtons();
                },
                scale: S);
            netdiskSourceRow = new KiriuOptionRow(
                "更新下载源：网盘备用源",
                "点击更新时跳转夸克网盘下载页（适合 GitHub 网络受限时使用）",
                isNetdisk,
                isRadio: true,
                onChanged: v =>
                {
                    if (!v) { netdiskSourceRow.Checked = true; return; }
                    if (githubSourceRow != null) githubSourceRow.Checked = false;
                    UpdateDownloadSource = UpdateHelper.DownloadSourceNetdisk;
                    RefreshUpdateActionButtons();
                },
                scale: S);
            updateCard.AddRow(githubSourceRow);
            updateCard.AddRow(netdiskSourceRow);
            viewport.AddCard(updateCard);

            // 3. 关闭设置 (strict radio pair matching official screenshot + post-launch behaviors)
            var closeCard = new KiriuSectionCard("关闭设置", null, S(10));
            KiriuOptionRow rowMinTray = null;
            KiriuOptionRow rowExitApp = null;
            rowMinTray = new KiriuOptionRow(
                "最小化到托盘",
                null,
                MinimizeToTray,
                isRadio: true,
                onChanged: v =>
                {
                    if (!v) { rowMinTray.Checked = true; return; }
                    if (rowExitApp != null) rowExitApp.Checked = false;
                    MinimizeToTray = true;
                },
                scale: S);
            rowExitApp = new KiriuOptionRow(
                "关闭启动器",
                null,
                !MinimizeToTray,
                isRadio: true,
                onChanged: v =>
                {
                    if (!v) { rowExitApp.Checked = true; return; }
                    if (rowMinTray != null) rowMinTray.Checked = false;
                    MinimizeToTray = false;
                },
                scale: S);
            closeCard.AddRow(rowMinTray);
            closeCard.AddRow(rowExitApp);

            closeCard.AddRow(new KiriuOptionRow(
                "启动游戏后隐藏到托盘",
                "拉起游戏进程后自动将启动器收进系统托盘",
                HideToTrayOnLaunch,
                isRadio: false,
                onChanged: v => HideToTrayOnLaunch = v,
                scale: S));
            closeCard.AddRow(new KiriuOptionRow(
                "启动游戏后自动关闭启动器",
                "拉起游戏进程后直接退出启动器释放内存",
                CloseAfterLaunch,
                isRadio: false,
                onChanged: v => CloseAfterLaunch = v,
                scale: S));
            viewport.AddCard(closeCard);

            return viewport;
        }

        // =====================================================================
        // Tab 1: 页面展示 (Display options + migrated top-right theme/lang/more)
        // =====================================================================
        private Control BuildDisplayAndMorePage()
        {
            var viewport = new KiriuScrollViewport(S(14));

            var displayCard = new KiriuSectionCard("主界面模块显示", null, S(10));
            displayCard.AddRow(new KiriuOptionRow(
                "隐藏右侧快捷工具栏",
                "隐藏主界面右侧悬浮的森空岛签到 / Wiki / 快捷工具栏",
                HideToolSidebar,
                isRadio: false,
                onChanged: v =>
                {
                    HideToolSidebar = v;
                    _overview?.ApplyLiveDisplayOption(hideToolSidebar: v, showGameData: ShowGameData);
                },
                scale: S));
            displayCard.AddRow(new KiriuOptionRow(
                "显示游戏时长与数据面板",
                "在主界面右上角展示周游玩时长、总时长与森空岛数据面板",
                ShowGameData,
                isRadio: false,
                onChanged: v =>
                {
                    ShowGameData = v;
                    _overview?.ApplyLiveDisplayOption(hideToolSidebar: HideToolSidebar, showGameData: v);
                },
                scale: S));
            viewport.AddCard(displayCard);

            // Migrated from old top-right red box (Theme + Language)
            var themeCard = new KiriuSectionCard("外观与语言（原顶栏快捷区）", null, S(10));
            themeCard.AddRow(new KiriuOptionRow(
                "深色外观主题",
                "切换弹窗与内部控件的深色 / 浅色主题",
                AntdUI.Config.IsDark,
                isRadio: false,
                onChanged: isDark => _overview?.SetThemeModeFromSettings(isDark),
                scale: S));

            bool isEn = AntdUI.Localization.CurrentLanguage?.StartsWith("en", StringComparison.OrdinalIgnoreCase) == true;
            KiriuOptionRow zhRow = null;
            KiriuOptionRow enRow = null;
            zhRow = new KiriuOptionRow(
                "简体中文 (zh-CN)",
                null,
                !isEn,
                isRadio: true,
                onChanged: v =>
                {
                    if (!v) { zhRow.Checked = true; return; }
                    if (enRow != null) enRow.Checked = false;
                    _overview?.SetLanguageFromSettings("zh-CN");
                },
                scale: S);
            enRow = new KiriuOptionRow(
                "English (en-US)",
                null,
                isEn,
                isRadio: true,
                onChanged: v =>
                {
                    if (!v) { enRow.Checked = true; return; }
                    if (zhRow != null) zhRow.Checked = false;
                    _overview?.SetLanguageFromSettings("en-US");
                },
                scale: S);
            themeCard.AddRow(zhRow);
            themeCard.AddRow(enRow);
            viewport.AddCard(themeCard);

            // Migrated from old top-right "..." menu (official chevron rows)
            var moreCard = new KiriuSectionCard("更多与帮助（原「…」菜单）", null, S(10));
            moreCard.AddRow(new KiriuChevronRow("使用文档 / Wiki", () => _overview?.OpenHelpFromSettings(), S));
            moreCard.AddRow(new KiriuChevronRow("GitHub 项目仓库", () => _overview?.OpenGithubFromSettings(), S));
            moreCard.AddRow(new KiriuChevronRow("Bilibili 视频教程", () => _overview?.OpenBilibiliFromSettings(), S));
            viewport.AddCard(moreCard);

            return viewport;
        }

        // =====================================================================
        // Tab 2: 软件日志 (Full live log viewer restored from original Setting)
        // =====================================================================
        private Control BuildLogPage()
        {
            var container = new Panel
            {
                BackColor = RightAreaBg,
                Padding = new Padding(0, S(2), S(10), 0),
            };

            var headerBar = new Panel
            {
                Dock = DockStyle.Top,
                Height = S(44),
                BackColor = RightAreaBg,
            };

            var lblTitle = new Label
            {
                Text = "客户端运行日志",
                Font = new Font("Microsoft YaHei UI", 10.5F, FontStyle.Bold),
                ForeColor = TextPrimary,
                AutoSize = true,
                Location = new Point(S(2), S(10)),
                BackColor = Color.Transparent,
            };

            var btnRefresh = new KiriuFlatButton("刷新", S(74), S(30));
            var btnCopy = new KiriuFlatButton("复制全部", S(92), S(30));
            var btnOpenDir = new KiriuFlatButton("打开日志目录", S(112), S(30));

            btnRefresh.Click += (s, e) => RefreshLogText();
            btnCopy.Click += (s, e) =>
            {
                try
                {
                    var text = _logBox?.Text ?? "";
                    if (!string.IsNullOrEmpty(text))
                        Clipboard.SetText(text);
                }
                catch { }
            };
            btnOpenDir.Click += (s, e) => OpenLogDirectory();

            headerBar.Controls.Add(lblTitle);
            headerBar.Controls.Add(btnRefresh);
            headerBar.Controls.Add(btnCopy);
            headerBar.Controls.Add(btnOpenDir);
            headerBar.SizeChanged += (s, e) =>
            {
                int right = headerBar.Width;
                btnOpenDir.Location = new Point(right - btnOpenDir.Width, S(6));
                btnCopy.Location = new Point(btnOpenDir.Left - btnCopy.Width - S(8), S(6));
                btnRefresh.Location = new Point(btnCopy.Left - btnRefresh.Width - S(8), S(6));
            };

            var logCard = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = CardBg,
                Padding = new Padding(S(14), S(12), S(10), S(12)),
            };
            logCard.Paint += (s, e) =>
            {
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                using var pen = new Pen(CardBorder, 1F);
                using var path = CreateRoundedRect(new RectangleF(0.5F, 0.5F, logCard.Width - 1F, logCard.Height - 1F), S(10));
                e.Graphics.DrawPath(pen, path);
            };
            logCard.SizeChanged += (s, e) =>
            {
                if (logCard.Width > 0 && logCard.Height > 0)
                {
                    using var path = CreateRoundedRect(new RectangleF(0, 0, logCard.Width, logCard.Height), S(10));
                    var old = logCard.Region;
                    logCard.Region = new Region(path);
                    old?.Dispose();
                }
            };

            _logBox = new RichTextBox
            {
                Dock = DockStyle.Fill,
                ReadOnly = true,
                BorderStyle = BorderStyle.None,
                BackColor = CardBg,
                ForeColor = Color.FromArgb(208, 214, 224),
                Font = new Font("Consolas", 9F),
                WordWrap = false,
                ScrollBars = RichTextBoxScrollBars.Vertical,
            };

            logCard.Controls.Add(_logBox);
            container.Controls.Add(logCard);
            container.Controls.Add(headerBar);
            return container;
        }

        // =====================================================================
        // Tab 3: 关于 (Matches official About screenshot + integrated updater)
        // =====================================================================
        private Control BuildAboutAndUpdatePage()
        {
            _aboutViewport = new KiriuScrollViewport(S(14));

            // Card 1: 启动器版本 (Official right-aligned current version + Check Update + Changelog/Download)
            _versionCard = new KiriuSectionCard("启动器版本", $"当前版本: v{Application.ProductVersion}", S(10));
            _checkUpdateRow = new KiriuChevronRow("检查更新", async () => await CheckForUpdatesAsync(), S);
            _versionCard.AddRow(_checkUpdateRow);

            _updateActionPanel = new Panel
            {
                BackColor = CardBg,
                Height = S(220),
                Visible = false,
            };

            _updateMetaLabel = new Label
            {
                Text = "",
                Font = new Font("Microsoft YaHei UI", 9.2F),
                ForeColor = TextSecondary,
                AutoSize = false,
                Height = S(24),
                Location = new Point(S(20), S(6)),
                BackColor = Color.Transparent,
            };

            _changelogBox = new RichTextBox
            {
                ReadOnly = true,
                BorderStyle = BorderStyle.None,
                BackColor = Color.FromArgb(26, 27, 31),
                ForeColor = Color.FromArgb(214, 220, 230),
                Font = new Font("Consolas", 9F),
                ScrollBars = RichTextBoxScrollBars.Vertical,
                Location = new Point(S(20), S(34)),
                Height = S(104),
            };

            _btnDownloadSetup = new KiriuFlatButton("下载安装版", S(124), S(32), highlight: true);
            _btnDownloadPortable = new KiriuFlatButton("下载便携版", S(124), S(32));
            _btnOpenNetdisk = new KiriuFlatButton("打开网盘下载页", S(138), S(32));
            _btnCancelDownload = new KiriuFlatButton("取消下载", S(96), S(32));
            _btnCancelDownload.Visible = false;

            _btnDownloadSetup.Click += async (s, e) => await DownloadUpdatePackageAsync(isSetup: true);
            _btnDownloadPortable.Click += async (s, e) => await DownloadUpdatePackageAsync(isSetup: false);
            _btnOpenNetdisk.Click += (s, e) => BrowserLauncher.Open(UpdateHelper.FallbackUrl);
            _btnCancelDownload.Click += (s, e) =>
            {
                try { _downloadCts?.Cancel(); } catch { }
            };

            _downloadProgress = new KiriuProgressBar
            {
                Height = S(6),
                Visible = false,
            };
            _downloadStatusLabel = new Label
            {
                Text = "",
                Font = new Font("Microsoft YaHei UI", 8.8F),
                ForeColor = TextSecondary,
                AutoSize = false,
                Height = S(20),
                Visible = false,
                BackColor = Color.Transparent,
            };

            _updateActionPanel.Controls.Add(_updateMetaLabel);
            _updateActionPanel.Controls.Add(_changelogBox);
            _updateActionPanel.Controls.Add(_btnDownloadSetup);
            _updateActionPanel.Controls.Add(_btnDownloadPortable);
            _updateActionPanel.Controls.Add(_btnOpenNetdisk);
            _updateActionPanel.Controls.Add(_btnCancelDownload);
            _updateActionPanel.Controls.Add(_downloadProgress);
            _updateActionPanel.Controls.Add(_downloadStatusLabel);
            _updateActionPanel.SizeChanged += (s, e) => LayoutUpdateActionPanel();

            _versionCard.AddRow(_updateActionPanel);
            _aboutViewport.AddCard(_versionCard);

            // Card 2: 客户端日志 (Matches official About screenshot!)
            var logEntryCard = new KiriuSectionCard("客户端日志", null, S(10));
            logEntryCard.AddRow(new KiriuChevronRow("查看", () => SelectTab(2), S));
            logEntryCard.AddRow(new KiriuChevronRow("打开日志目录", OpenLogDirectory, S));
            logEntryCard.AddRow(new KiriuChevronRow("打开配置目录", OpenConfigDirectory, S));
            _aboutViewport.AddCard(logEntryCard);

            // Card 3: 关于 Kiriu Launcher & 开源声明
            var infoCard = new KiriuSectionCard("关于 Kiriu Launcher", null, S(10));
            var brandRow = new Panel
            {
                Height = S(116),
                BackColor = CardBg,
            };
            var pic = new PictureBox
            {
                Image = Properties.Resources.logo,
                SizeMode = PictureBoxSizeMode.Zoom,
                Bounds = new Rectangle(S(20), S(16), S(56), S(56)),
                BackColor = Color.Transparent,
            };
            var lblApp = new Label
            {
                Text = "Kiriu Launcher",
                Font = new Font("Microsoft YaHei UI", 13F, FontStyle.Bold),
                ForeColor = TextPrimary,
                AutoSize = true,
                Location = new Point(S(90), S(16)),
                BackColor = Color.Transparent,
            };
            var lblSub = new Label
            {
                Text = $"v{Application.ProductVersion}  ·  基于 lTinchl/Xel-Launcher (Apache-2.0) 二次开发",
                Font = new Font("Microsoft YaHei UI", 9F),
                ForeColor = TextSecondary,
                AutoSize = true,
                Location = new Point(S(90), S(46)),
                BackColor = Color.Transparent,
            };
            var lblDisclaimer = new Label
            {
                Text = "非官方工具，所有账号凭证与配置仅保存在本地，不上传至任何第三方服务器。",
                Font = new Font("Microsoft YaHei UI", 8.8F),
                ForeColor = TextSecondary,
                AutoSize = false,
                Location = new Point(S(20), S(82)),
                Height = S(24),
                BackColor = Color.Transparent,
            };
            brandRow.SizeChanged += (s, e) => lblDisclaimer.Width = Math.Max(S(200), brandRow.Width - S(40));
            brandRow.Controls.Add(pic);
            brandRow.Controls.Add(lblApp);
            brandRow.Controls.Add(lblSub);
            brandRow.Controls.Add(lblDisclaimer);

            infoCard.AddRow(brandRow);
            infoCard.AddRow(new KiriuChevronRow("访问 GitHub 仓库 (KiriuKazurei/Kiriu-Launcher)", () => _overview?.OpenGithubFromSettings(), S));
            _aboutViewport.AddCard(infoCard);

            return _aboutViewport;
        }

        private void LayoutUpdateActionPanel()
        {
            if (_updateActionPanel == null || _updateActionPanel.Width <= 0) return;
            int pad = S(20);
            int contentW = Math.Max(S(160), _updateActionPanel.Width - pad * 2);

            _updateMetaLabel.Bounds = new Rectangle(pad, S(6), contentW, S(22));
            _changelogBox.Bounds = new Rectangle(pad, S(34), contentW, S(104));

            int btnY = S(148);
            int x = pad;
            if (_btnDownloadSetup.Visible)
            {
                _btnDownloadSetup.Location = new Point(x, btnY);
                x = _btnDownloadSetup.Right + S(10);
            }
            if (_btnDownloadPortable.Visible)
            {
                _btnDownloadPortable.Location = new Point(x, btnY);
                x = _btnDownloadPortable.Right + S(10);
            }
            if (_btnOpenNetdisk.Visible)
            {
                _btnOpenNetdisk.Location = new Point(x, btnY);
                x = _btnOpenNetdisk.Right + S(10);
            }
            if (_btnCancelDownload.Visible)
            {
                _btnCancelDownload.Location = new Point(x, btnY);
            }

            _downloadProgress.Bounds = new Rectangle(pad, S(190), contentW, S(6));
            _downloadStatusLabel.Bounds = new Rectangle(pad, S(200), contentW, S(20));
        }

        private void LoadCachedUpdateState()
        {
            try
            {
                var cfg = ConfigHelper.Load();
                if (cfg.UpdateState != null && !string.IsNullOrWhiteSpace(cfg.UpdateState.LatestVersion))
                {
                    ApplyUpdateState(cfg.UpdateState);
                }
            }
            catch { }
        }

        private async Task CheckForUpdatesAsync()
        {
            if (_isDownloadingUpdate) return;
            _checkUpdateRow.SetTitle("正在检查更新...");
            try
            {
                var state = await UpdateHelper.CheckAndPersistAsync(Application.ProductVersion);
                if (IsDisposed) return;

                if (state == null)
                {
                    _checkUpdateRow.SetTitle("检查更新（请求失败，点击重试）");
                    _updateActionPanel.Visible = true;
                    _updateMetaLabel.Text = "无法连接到 GitHub Releases，可改用网盘备用源下载。";
                    _changelogBox.Text = "";
                    _btnDownloadSetup.Visible = false;
                    _btnDownloadPortable.Visible = false;
                    _btnOpenNetdisk.Visible = true;
                    _btnCancelDownload.Visible = false;
                    LayoutUpdateActionPanel();
                    _versionCard.RecalculateHeight();
                    _aboutViewport.Relayout();
                    return;
                }

                ApplyUpdateState(state);
            }
            catch (Exception ex)
            {
                LogHelper.LogError(ex, "KiriuSettingDialog.CheckForUpdates");
                if (!IsDisposed) _checkUpdateRow.SetTitle("检查更新（发生异常，点击重试）");
            }
        }

        private void ApplyUpdateState(AppUpdateState state)
        {
            var info = UpdateHelper.ToUpdateInfo(state);
            if (info == null) return;
            _updateInfo = info;

            bool hasUpdate = state.HasUpdate && UpdateHelper.IsNewer(Application.ProductVersion, info.LatestVersion);
            _checkUpdateRow.SetTitle(hasUpdate
                ? $"发现新版本 v{info.LatestVersion}（点击重新检查）"
                : $"已是最新版本 v{info.LatestVersion}（点击重新检查）");

            _updateActionPanel.Visible = true;
            string dateText = info.PublishedAt.HasValue
                ? info.PublishedAt.Value.ToLocalTime().ToString("yyyy-MM-dd")
                : "未知";
            _updateMetaLabel.Text = $"最新版本: v{info.LatestVersion}   ·   发布日期: {dateText}";
            _changelogBox.Text = string.IsNullOrWhiteSpace(info.Changelog) ? "暂无更新日志。" : info.Changelog.Trim();

            RefreshUpdateActionButtons();
            _versionCard.RecalculateHeight();
            _aboutViewport.Relayout();
        }

        private void RefreshUpdateActionButtons()
        {
            if (_updateActionPanel == null || !_updateActionPanel.Visible) return;
            bool isNetdisk = UpdateHelper.IsNetdiskDownloadSource(UpdateDownloadSource);
            bool hasSetup = !string.IsNullOrWhiteSpace(_updateInfo?.SetupDownloadUrl);
            bool hasPortable = !string.IsNullOrWhiteSpace(_updateInfo?.PortableDownloadUrl);

            _btnDownloadSetup.Visible = !isNetdisk && hasSetup;
            _btnDownloadPortable.Visible = !isNetdisk && hasPortable;
            _btnOpenNetdisk.Visible = isNetdisk || (!hasSetup && !hasPortable);
            _btnCancelDownload.Visible = _isDownloadingUpdate;
            LayoutUpdateActionPanel();
        }

        private async Task DownloadUpdatePackageAsync(bool isSetup)
        {
            if (_isDownloadingUpdate || _updateInfo == null) return;
            string url = isSetup ? _updateInfo.SetupDownloadUrl : _updateInfo.PortableDownloadUrl;
            if (string.IsNullOrWhiteSpace(url))
            {
                BrowserLauncher.Open(UpdateHelper.FallbackUrl);
                return;
            }

            string fileName = Path.GetFileName(new Uri(url).LocalPath);
            if (string.IsNullOrWhiteSpace(fileName))
                fileName = isSetup ? "KiriuLauncher-Setup.exe" : "KiriuLauncher-Portable.zip";

            string destPath = Path.Combine(ConfigHelper.ConfigDir, "Updates", fileName);

            _isDownloadingUpdate = true;
            _downloadCts?.Dispose();
            _downloadCts = new CancellationTokenSource();
            _btnDownloadSetup.Enabled = false;
            _btnDownloadPortable.Enabled = false;
            _btnCancelDownload.Visible = true;
            _downloadProgress.Visible = true;
            _downloadProgress.Value = 0;
            _downloadStatusLabel.Visible = true;
            _downloadStatusLabel.Text = "正在连接下载服务器...";
            _updateActionPanel.Height = S(230);
            LayoutUpdateActionPanel();
            _versionCard.RecalculateHeight();
            _aboutViewport.Relayout();

            try
            {
                await UpdateHelper.DownloadAsync(url, destPath, (pct, downloaded, total) =>
                {
                    if (IsDisposed || !IsHandleCreated) return;
                    BeginInvoke(() =>
                    {
                        if (IsDisposed) return;
                        _downloadProgress.Value = Math.Max(0, Math.Min(100, pct));
                        string dlMb = (downloaded / 1048576D).ToString("0.0");
                        string totalMb = total > 0 ? (total / 1048576D).ToString("0.0") : "?";
                        _downloadStatusLabel.Text = pct >= 0
                            ? $"正在下载 {pct}% ({dlMb} MB / {totalMb} MB)"
                            : $"已下载 {dlMb} MB...";
                    });
                }, _downloadCts.Token);

                if (IsDisposed) return;
                _downloadProgress.Value = 100;
                _downloadStatusLabel.Text = $"下载完成：{destPath}";
                try
                {
                    Process.Start(new ProcessStartInfo
                    {
                        FileName = isSetup ? destPath : Path.GetDirectoryName(destPath)!,
                        UseShellExecute = true,
                    });
                }
                catch { }
            }
            catch (OperationCanceledException)
            {
                if (!IsDisposed) _downloadStatusLabel.Text = "已取消下载。";
            }
            catch (Exception ex)
            {
                LogHelper.LogError(ex, "KiriuSettingDialog.DownloadUpdate");
                if (!IsDisposed)
                {
                    _downloadStatusLabel.Text = $"下载失败：{ex.Message}";
                    _btnOpenNetdisk.Visible = true;
                }
            }
            finally
            {
                _isDownloadingUpdate = false;
                if (!IsDisposed)
                {
                    _btnDownloadSetup.Enabled = true;
                    _btnDownloadPortable.Enabled = true;
                    _btnCancelDownload.Visible = false;
                    LayoutUpdateActionPanel();
                }
            }
        }

        private void OnLogReceived()
        {
            if (IsDisposed || !IsHandleCreated || _activeTab != 2) return;
            try { BeginInvoke(RefreshLogText); } catch { }
        }

        private void RefreshLogText()
        {
            if (_logBox == null || _logBox.IsDisposed) return;
            try
            {
                var content = LogHelper.GetAll();
                if (_logBox.Text == content) return;
                _logBox.Text = string.IsNullOrEmpty(content) ? "暂无运行日志。" : content;
                _logBox.SelectionStart = _logBox.TextLength;
                _logBox.ScrollToCaret();
            }
            catch { }
        }

        private static void OpenLogDirectory()
        {
            try
            {
                var logDir = Path.Combine(
                    Path.GetDirectoryName(Environment.ProcessPath ?? AppContext.BaseDirectory)!, "logs");
                Directory.CreateDirectory(logDir);
                Process.Start(new ProcessStartInfo { FileName = logDir, UseShellExecute = true });
            }
            catch { }
        }

        private static void OpenConfigDirectory()
        {
            try
            {
                Directory.CreateDirectory(ConfigHelper.ConfigDir);
                Process.Start(new ProcessStartInfo { FileName = ConfigHelper.ConfigDir, UseShellExecute = true });
            }
            catch { }
        }

        private void AttachDrag(Control control)
        {
            control.MouseDown += (s, e) =>
            {
                if (e.Button == MouseButtons.Left && IsHandleCreated)
                {
                    ReleaseCapture();
                    SendMessage(Handle, WmNcLButtonDown, HtCaption, 0);
                }
            };
        }

        private int S(int value)
        {
            int dpi = DeviceDpi > 0 ? DeviceDpi : 96;
            return Math.Max(1, (int)Math.Round(value * dpi / 96D));
        }

        internal static GraphicsPath CreateRoundedRect(RectangleF r, float radius)
        {
            float d = Math.Min(radius * 2F, Math.Min(r.Width, r.Height));
            var path = new GraphicsPath();
            path.AddArc(r.X, r.Y, d, d, 180, 90);
            path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        // =====================================================================
        // Custom smooth scroll viewport with thin official dark scrollbar
        // =====================================================================
        private sealed class KiriuScrollViewport : Control
        {
            private readonly List<KiriuSectionCard> _cards = new();
            private readonly int _cardGap;
            private int _scrollOffset;
            private int _totalContentHeight;
            private bool _draggingThumb;
            private int _dragStartY;
            private int _dragStartScroll;

            public KiriuScrollViewport(int cardGap)
            {
                _cardGap = cardGap;
                DoubleBuffered = true;
                BackColor = RightAreaBg;
                SetStyle(ControlStyles.AllPaintingInWmPaint |
                         ControlStyles.OptimizedDoubleBuffer |
                         ControlStyles.UserPaint, true);
            }

            public void AddCard(KiriuSectionCard card)
            {
                _cards.Add(card);
                Controls.Add(card);
                HookWheelRecursive(card);
                Relayout();
            }

            private void HookWheelRecursive(Control c)
            {
                c.MouseWheel += (s, e) => HandleWheel(e.Delta);
                foreach (Control child in c.Controls)
                    HookWheelRecursive(child);
                c.ControlAdded += (s, e) => HookWheelRecursive(e.Control);
            }

            protected override void OnMouseWheel(MouseEventArgs e)
            {
                HandleWheel(e.Delta);
                base.OnMouseWheel(e);
            }

            private void HandleWheel(int delta)
            {
                int maxScroll = Math.Max(0, _totalContentHeight - ClientSize.Height);
                if (maxScroll <= 0) return;

                int step = Math.Max(36, ClientSize.Height / 10);
                int next = Math.Max(0, Math.Min(maxScroll, _scrollOffset - (delta > 0 ? step : -step)));
                if (next == _scrollOffset) return;

                _scrollOffset = next;
                PositionCards();
                Invalidate();
            }

            protected override void OnSizeChanged(EventArgs e)
            {
                base.OnSizeChanged(e);
                Relayout();
            }

            public void Relayout()
            {
                if (ClientSize.Width <= 0) return;
                int scrollbarReserve = 16;
                int cardWidth = Math.Max(260, ClientSize.Width - scrollbarReserve);

                int y = 4;
                foreach (var card in _cards)
                {
                    card.SetCardWidth(cardWidth);
                    y += card.Height + _cardGap;
                }
                _totalContentHeight = y;

                int maxScroll = Math.Max(0, _totalContentHeight - ClientSize.Height);
                _scrollOffset = Math.Max(0, Math.Min(_scrollOffset, maxScroll));
                PositionCards();
                Invalidate();
            }

            private void PositionCards()
            {
                int y = 4 - _scrollOffset;
                foreach (var card in _cards)
                {
                    card.Location = new Point(0, y);
                    y += card.Height + _cardGap;
                }
            }

            private RectangleF GetThumbRect()
            {
                int maxScroll = Math.Max(0, _totalContentHeight - ClientSize.Height);
                if (maxScroll <= 0 || ClientSize.Height <= 0) return RectangleF.Empty;

                int trackTop = 8;
                int trackHeight = Math.Max(20, ClientSize.Height - 16);
                float ratio = (float)ClientSize.Height / _totalContentHeight;
                float thumbH = Math.Max(36F, trackHeight * ratio);
                float thumbY = trackTop + (trackHeight - thumbH) * ((float)_scrollOffset / maxScroll);
                return new RectangleF(ClientSize.Width - 7F, thumbY, 4.5F, thumbH);
            }

            protected override void OnMouseDown(MouseEventArgs e)
            {
                if (e.Button == MouseButtons.Left)
                {
                    var thumb = GetThumbRect();
                    if (!thumb.IsEmpty && e.X >= ClientSize.Width - 16)
                    {
                        _draggingThumb = true;
                        _dragStartY = e.Y;
                        _dragStartScroll = _scrollOffset;
                        Capture = true;
                    }
                }
                base.OnMouseDown(e);
            }

            protected override void OnMouseMove(MouseEventArgs e)
            {
                if (_draggingThumb)
                {
                    int maxScroll = Math.Max(0, _totalContentHeight - ClientSize.Height);
                    var thumb = GetThumbRect();
                    float travel = Math.Max(1F, (ClientSize.Height - 16) - thumb.Height);
                    int next = _dragStartScroll + (int)Math.Round((e.Y - _dragStartY) / travel * maxScroll);
                    next = Math.Max(0, Math.Min(maxScroll, next));
                    if (next != _scrollOffset)
                    {
                        _scrollOffset = next;
                        PositionCards();
                        Invalidate();
                    }
                }
                base.OnMouseMove(e);
            }

            protected override void OnMouseUp(MouseEventArgs e)
            {
                if (_draggingThumb)
                {
                    _draggingThumb = false;
                    Capture = false;
                }
                base.OnMouseUp(e);
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                var g = e.Graphics;
                g.Clear(RightAreaBg);

                var thumb = GetThumbRect();
                if (thumb.IsEmpty) return;

                g.SmoothingMode = SmoothingMode.AntiAlias;
                using var path = CreateRoundedRect(thumb, 2.2F);
                using var brush = new SolidBrush(Color.FromArgb(_draggingThumb ? 150 : 96, 175, 178, 186));
                g.FillPath(brush, path);
            }
        }

        // =====================================================================
        // Explicit-width official rounded group card (never collapses to 1px!)
        // =====================================================================
        private sealed class KiriuSectionCard : Panel
        {
            private readonly string _title;
            private readonly string _rightSubtitle;
            private readonly int _radius;
            private readonly List<Control> _rows = new();
            private readonly int _headerHeight = 48;
            private readonly int _bottomPadding = 10;

            public KiriuSectionCard(string title, string rightSubtitle, int radius)
            {
                _title = title;
                _rightSubtitle = rightSubtitle;
                _radius = radius;
                DoubleBuffered = true;
                BackColor = CardBg;
                SetStyle(ControlStyles.AllPaintingInWmPaint |
                         ControlStyles.OptimizedDoubleBuffer |
                         ControlStyles.UserPaint, true);
            }

            public void AddRow(Control row)
            {
                _rows.Add(row);
                Controls.Add(row);
                RecalculateHeight();
            }

            public void SetCardWidth(int width)
            {
                if (width <= 0) return;
                Width = width;
                RecalculateHeight();
            }

            public void RecalculateHeight()
            {
                int y = _headerHeight + 6;
                int rowWidth = Math.Max(40, Width - 2);
                foreach (var row in _rows)
                {
                    if (!row.Visible) continue;
                    row.Bounds = new Rectangle(1, y, rowWidth, row.Height);
                    y += row.Height;
                }
                Height = y + _bottomPadding;
                UpdateCardRegion();
                Invalidate();
            }

            private void UpdateCardRegion()
            {
                if (Width <= 0 || Height <= 0) return;
                using var path = CreateRoundedRect(new RectangleF(0, 0, Width, Height), _radius);
                var old = Region;
                Region = new Region(path);
                old?.Dispose();
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                var g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(CardBg);

                using var titleFont = new Font("Microsoft YaHei UI", 10.5F, FontStyle.Bold);
                TextRenderer.DrawText(
                    g,
                    _title,
                    titleFont,
                    new Rectangle(18, 0, Width - 36, _headerHeight),
                    TextPrimary,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.Left);

                if (!string.IsNullOrEmpty(_rightSubtitle))
                {
                    using var rightFont = new Font("Microsoft YaHei UI", 9.5F, FontStyle.Regular);
                    TextRenderer.DrawText(
                        g,
                        _rightSubtitle,
                        rightFont,
                        new Rectangle(18, 0, Width - 36, _headerHeight),
                        TextSecondary,
                        TextFormatFlags.VerticalCenter | TextFormatFlags.Right);
                }

                using var divPen = new Pen(DividerColor, 1F);
                g.DrawLine(divPen, 16, _headerHeight, Width - 16, _headerHeight);

                using var borderPen = new Pen(CardBorder, 1F);
                using var borderPath = CreateRoundedRect(new RectangleF(0.5F, 0.5F, Width - 1F, Height - 1F), _radius);
                g.DrawPath(borderPen, borderPath);
            }
        }

        private sealed class KiriuNavItem : Control
        {
            private readonly string _text;
            private bool _selected;
            private bool _hovered;

            [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
            public bool Selected
            {
                get => _selected;
                set { if (_selected != value) { _selected = value; Invalidate(); } }
            }

            public KiriuNavItem(string text)
            {
                _text = text;
                DoubleBuffered = true;
                Cursor = Cursors.Hand;
                BackColor = LeftRailBg;
            }

            protected override void OnMouseEnter(EventArgs e) { _hovered = true; Invalidate(); base.OnMouseEnter(e); }
            protected override void OnMouseLeave(EventArgs e) { _hovered = false; Invalidate(); base.OnMouseLeave(e); }

            protected override void OnPaint(PaintEventArgs e)
            {
                var g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(LeftRailBg);

                if (_selected || _hovered)
                {
                    using var brush = new SolidBrush(_selected ? NavSelectedBg : NavHoverBg);
                    using var path = CreateRoundedRect(new RectangleF(0, 0, Width - 1, Height - 1), 8F);
                    g.FillPath(brush, path);
                }

                using var font = new Font("Microsoft YaHei UI", 10F, _selected ? FontStyle.Bold : FontStyle.Regular);
                TextRenderer.DrawText(
                    g,
                    _text,
                    font,
                    new Rectangle(16, 0, Width - 22, Height),
                    _selected ? TextPrimary : TextSecondary,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.Left);
            }
        }

        private sealed class KiriuOptionRow : Control
        {
            private readonly string _title;
            private readonly string _subtitle;
            private readonly bool _isRadio;
            private readonly Action<bool> _onChanged;
            private readonly Func<int, int> _s;
            private bool _checked;
            private bool _hovered;

            [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
            public bool Checked
            {
                get => _checked;
                set { if (_checked != value) { _checked = value; Invalidate(); } }
            }

            public KiriuOptionRow(string title, string subtitle, bool initial, bool isRadio, Action<bool> onChanged, Func<int, int> scale)
            {
                _title = title;
                _subtitle = subtitle;
                _checked = initial;
                _isRadio = isRadio;
                _onChanged = onChanged;
                _s = scale;
                Height = string.IsNullOrEmpty(subtitle) ? _s(46) : _s(66);
                DoubleBuffered = true;
                Cursor = Cursors.Hand;
                BackColor = CardBg;
            }

            protected override void OnMouseEnter(EventArgs e) { _hovered = true; Invalidate(); base.OnMouseEnter(e); }
            protected override void OnMouseLeave(EventArgs e) { _hovered = false; Invalidate(); base.OnMouseLeave(e); }

            protected override void OnClick(EventArgs e)
            {
                _checked = !_checked;
                Invalidate();
                _onChanged?.Invoke(_checked);
                base.OnClick(e);
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                var g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(CardBg);

                if (_hovered)
                {
                    using var hoverBrush = new SolidBrush(RowHoverBg);
                    using var hoverPath = CreateRoundedRect(new RectangleF(10, 2, Width - 20, Height - 4), 8F);
                    g.FillPath(hoverBrush, hoverPath);
                }

                int boxSize = _s(18);
                int bx = _s(20);
                int by = string.IsNullOrEmpty(_subtitle) ? (Height - boxSize) / 2 : _s(15);
                var boxRect = new RectangleF(bx, by, boxSize, boxSize);

                if (_isRadio)
                {
                    // Official white ring + centered white dot when selected
                    using var borderPen = new Pen(_checked ? Color.White : Color.FromArgb(118, 122, 130), 1.8F);
                    g.DrawEllipse(borderPen, boxRect);
                    if (_checked)
                    {
                        float inset = boxSize * 0.28F;
                        using var dotBrush = new SolidBrush(Color.White);
                        g.FillEllipse(dotBrush, bx + inset, by + inset, boxSize - inset * 2F, boxSize - inset * 2F);
                    }
                }
                else
                {
                    using var path = CreateRoundedRect(boxRect, 4F);
                    using var fillBrush = new SolidBrush(_checked ? Color.White : Color.FromArgb(90, 92, 98));
                    g.FillPath(fillBrush, path);
                    if (_checked)
                    {
                        using var checkPen = new Pen(Color.FromArgb(20, 21, 24), 2.1F)
                        {
                            StartCap = LineCap.Round,
                            EndCap = LineCap.Round,
                            LineJoin = LineJoin.Round,
                        };
                        g.DrawLines(checkPen, new[]
                        {
                            new PointF(bx + boxSize * 0.24F, by + boxSize * 0.52F),
                            new PointF(bx + boxSize * 0.43F, by + boxSize * 0.72F),
                            new PointF(bx + boxSize * 0.78F, by + boxSize * 0.32F),
                        });
                    }
                }

                int textX = bx + boxSize + _s(12);
                using var titleFont = new Font("Microsoft YaHei UI", 10F, FontStyle.Regular);
                if (string.IsNullOrEmpty(_subtitle))
                {
                    TextRenderer.DrawText(
                        g,
                        _title,
                        titleFont,
                        new Rectangle(textX, 0, Math.Max(40, Width - textX - _s(20)), Height),
                        _checked ? TextPrimary : Color.FromArgb(208, 212, 218),
                        TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis);
                }
                else
                {
                    TextRenderer.DrawText(g, _title, titleFont, new Point(textX, _s(12)), TextPrimary);
                    using var subFont = new Font("Microsoft YaHei UI", 8.8F, FontStyle.Regular);
                    TextRenderer.DrawText(g, _subtitle, subFont, new Point(textX, _s(37)), TextSecondary);
                }
            }
        }

        private sealed class KiriuChevronRow : Control
        {
            private string _title;
            private readonly Action _onClick;
            private readonly Func<int, int> _s;
            private bool _hovered;

            public KiriuChevronRow(string title, Action onClick, Func<int, int> scale)
            {
                _title = title;
                _onClick = onClick;
                _s = scale;
                Height = _s(46);
                DoubleBuffered = true;
                Cursor = Cursors.Hand;
                BackColor = CardBg;
            }

            public void SetTitle(string title)
            {
                _title = title;
                Invalidate();
            }

            protected override void OnMouseEnter(EventArgs e) { _hovered = true; Invalidate(); base.OnMouseEnter(e); }
            protected override void OnMouseLeave(EventArgs e) { _hovered = false; Invalidate(); base.OnMouseLeave(e); }
            protected override void OnClick(EventArgs e) { _onClick?.Invoke(); base.OnClick(e); }

            protected override void OnPaint(PaintEventArgs e)
            {
                var g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(CardBg);

                if (_hovered)
                {
                    using var hoverBrush = new SolidBrush(RowHoverBg);
                    using var hoverPath = CreateRoundedRect(new RectangleF(10, 2, Width - 20, Height - 4), 8F);
                    g.FillPath(hoverBrush, hoverPath);
                }

                using var font = new Font("Microsoft YaHei UI", 10F, FontStyle.Regular);
                TextRenderer.DrawText(
                    g,
                    _title,
                    font,
                    new Rectangle(_s(20), 0, Math.Max(40, Width - _s(60)), Height),
                    TextPrimary,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis);

                // Official crisp right chevron ">"
                float cx = Width - _s(24);
                float cy = Height / 2F;
                float s = _s(4);
                using var pen = new Pen(Color.FromArgb(210, 214, 222), 1.8F)
                {
                    StartCap = LineCap.Round,
                    EndCap = LineCap.Round,
                    LineJoin = LineJoin.Round,
                };
                g.DrawLines(pen, new[]
                {
                    new PointF(cx - s * 0.6F, cy - s),
                    new PointF(cx + s * 0.6F, cy),
                    new PointF(cx - s * 0.6F, cy + s),
                });
            }
        }

        private sealed class KiriuFlatButton : Control
        {
            private readonly string _text;
            private readonly bool _highlight;
            private bool _hovered;

            public KiriuFlatButton(string text, int width, int height, bool highlight = false)
            {
                _text = text;
                _highlight = highlight;
                Size = new Size(width, height);
                DoubleBuffered = true;
                Cursor = Cursors.Hand;
                BackColor = CardBg;
            }

            protected override void OnMouseEnter(EventArgs e) { _hovered = true; Invalidate(); base.OnMouseEnter(e); }
            protected override void OnMouseLeave(EventArgs e) { _hovered = false; Invalidate(); base.OnMouseLeave(e); }

            protected override void OnPaint(PaintEventArgs e)
            {
                var g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Parent?.BackColor ?? CardBg);

                var rect = new RectangleF(0.5F, 0.5F, Width - 1F, Height - 1F);
                using var path = CreateRoundedRect(rect, 7F);

                Color fill = _highlight
                    ? (_hovered ? Color.FromArgb(255, 242, 64) : Color.FromArgb(245, 232, 22))
                    : (_hovered ? Color.FromArgb(68, 70, 78) : Color.FromArgb(50, 52, 58));
                using var fillBrush = new SolidBrush(fill);
                g.FillPath(fillBrush, path);

                if (!_highlight)
                {
                    using var border = new Pen(Color.FromArgb(72, 74, 82), 1F);
                    g.DrawPath(border, path);
                }

                using var font = new Font("Microsoft YaHei UI", 9.2F, _highlight ? FontStyle.Bold : FontStyle.Regular);
                TextRenderer.DrawText(
                    g,
                    _text,
                    font,
                    ClientRectangle,
                    _highlight ? Color.FromArgb(20, 21, 24) : TextPrimary,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            }
        }

        private sealed class KiriuProgressBar : Control
        {
            private int _value;

            [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
            public int Value
            {
                get => _value;
                set { int clamped = Math.Max(0, Math.Min(100, value)); if (_value != clamped) { _value = clamped; Invalidate(); } }
            }

            public KiriuProgressBar()
            {
                DoubleBuffered = true;
                BackColor = CardBg;
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                var g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(CardBg);
                using var trackPath = CreateRoundedRect(new RectangleF(0, 0, Width, Height), Height / 2F);
                using var trackBrush = new SolidBrush(Color.FromArgb(52, 54, 60));
                g.FillPath(trackBrush, trackPath);

                if (_value > 0)
                {
                    float fillW = Math.Max(Height, Width * (_value / 100F));
                    using var fillPath = CreateRoundedRect(new RectangleF(0, 0, fillW, Height), Height / 2F);
                    using var fillBrush = new SolidBrush(Color.FromArgb(245, 232, 22));
                    g.FillPath(fillBrush, fillPath);
                }
            }
        }

        private sealed class KiriuDialogCloseButton : Control
        {
            private bool _hovered;

            public KiriuDialogCloseButton()
            {
                DoubleBuffered = true;
                Cursor = Cursors.Hand;
                BackColor = RightAreaBg;
            }

            protected override void OnMouseEnter(EventArgs e) { _hovered = true; Invalidate(); base.OnMouseEnter(e); }
            protected override void OnMouseLeave(EventArgs e) { _hovered = false; Invalidate(); base.OnMouseLeave(e); }

            protected override void OnPaint(PaintEventArgs e)
            {
                var g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(RightAreaBg);

                if (_hovered)
                {
                    using var brush = new SolidBrush(Color.FromArgb(54, 56, 62));
                    using var path = CreateRoundedRect(new RectangleF(2, 2, Width - 4, Height - 4), 8F);
                    g.FillPath(brush, path);
                }

                float cx = Width / 2F;
                float cy = Height / 2F;
                float d = 5.8F;
                using var pen = new Pen(TextPrimary, 1.8F)
                {
                    StartCap = LineCap.Round,
                    EndCap = LineCap.Round,
                };
                g.DrawLine(pen, cx - d, cy - d, cx + d, cy + d);
                g.DrawLine(pen, cx + d, cy - d, cx - d, cy + d);
            }
        }
    }
}
