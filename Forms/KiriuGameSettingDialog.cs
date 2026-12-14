using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using XelLauncher.Helpers;
using XelLauncher.Models;

namespace XelLauncher.Forms
{
    /// <summary>
    /// Official Hypergryph-style per-game settings dialog (opened from the launch capsule menu).
    /// Faithfully reproduces the 3 official tabs: 游戏管理, 高级设置, 游戏日志.
    /// </summary>
    public sealed class KiriuGameSettingDialog : Form
    {
        private static readonly Color LeftRailBg = Color.FromArgb(20, 21, 23);
        private static readonly Color RightAreaBg = Color.FromArgb(26, 27, 30);
        private static readonly Color CardBg = Color.FromArgb(35, 36, 40);
        private static readonly Color CardBorder = Color.FromArgb(46, 48, 53);
        private static readonly Color DividerColor = Color.FromArgb(46, 48, 53);
        private static readonly Color NavSelectedBg = Color.FromArgb(64, 65, 69);
        private static readonly Color NavHoverBg = Color.FromArgb(40, 41, 45);
        private static readonly Color RowHoverBg = Color.FromArgb(48, 50, 56);
        private static readonly Color InputBg = Color.FromArgb(24, 25, 29);
        private static readonly Color TextPrimary = Color.FromArgb(238, 240, 244);
        private static readonly Color TextSecondary = Color.FromArgb(142, 146, 154);

        private readonly GameEntry _game;
        private readonly Overview _overview;
        private readonly Action _onAccountSwitchChanged;
        private readonly Action _onPathChanged;
        private readonly Panel _leftPanel;
        private readonly Panel _rightPanel;
        private readonly Panel _contentHost;
        private readonly List<GameNavItem> _navItems = new();
        private readonly Control[] _pages = new Control[3];
        private int _activeTab = -1;

        private string _currentPath = "";
        private bool _linkedGroupActive;
        private GameChevronRow _pathRow;
        private GameChevronRow _detachLinkedRow;
        private GameChevronRow _replaceLegacyRow;
        private TextBox _argsTextBox;
        private Label _argsCountLabel;
        private GameChevronRow _manageSyncAppsRow;
        private GameSectionCard _advancedOptionsCard;
        private GameScrollViewport _advancedViewport;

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

        public KiriuGameSettingDialog(
            GameEntry game,
            Overview overview,
            Action onAccountSwitchChanged = null,
            Action onPathChanged = null)
        {
            _game = game;
            _overview = overview;
            _onAccountSwitchChanged = onAccountSwitchChanged;
            _onPathChanged = onPathChanged;

            var cfg = ConfigHelper.Load();
            var latest = cfg.Games.Find(g => g.IconName == game.IconName);
            _currentPath = latest?.RootPath ?? game.RootPath ?? "";
            _linkedGroupActive = LinkedClientPolicy.IsSharedClient(game.IconName, _currentPath);

            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.CenterParent;
            ShowInTaskbar = false;
            DoubleBuffered = true;
            BackColor = RightAreaBg;
            ForeColor = TextPrimary;
            Font = new Font("Microsoft YaHei UI", 10F);
            KeyPreview = true;
            Size = new Size(S(860), S(540));

            KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Escape) Close();
            };

            // Left navigation rail
            _leftPanel = new Panel
            {
                Dock = DockStyle.Left,
                Width = S(204),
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
            titlePanel.Paint += (s, e) =>
            {
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                KiriuVectorGlyphs.DrawGear(e.Graphics, S(28), S(31), S(9), TextPrimary);
                using var font = new Font("Microsoft YaHei UI", 12.5F, FontStyle.Bold);
                TextRenderer.DrawText(e.Graphics, "设置", font, new Point(S(46), S(19)), TextPrimary);
            };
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

            var closeBtn = new GameCloseButton { Size = new Size(S(34), S(34)) };
            closeBtn.Click += (s, e) => Close();
            topBar.Controls.Add(closeBtn);
            topBar.SizeChanged += (s, e) => closeBtn.Location = new Point(topBar.Width - closeBtn.Width - S(14), S(8));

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

            string[] tabs = { "游戏管理", "高级设置", "游戏日志" };
            int navY = S(4);
            for (int i = 0; i < tabs.Length; i++)
            {
                int idx = i;
                var item = new GameNavItem(tabs[i])
                {
                    Bounds = new Rectangle(S(14), navY, _leftPanel.Width - S(28), S(42)),
                    Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
                };
                item.Click += (s, e) => SelectTab(idx);
                _navItems.Add(item);
                navContainer.Controls.Add(item);
                navY += S(48);
            }

            _pages[0] = BuildGameManagePage();
            _pages[1] = BuildAdvancedSettingsPage();
            _pages[2] = BuildGameLogPage();

            foreach (var p in _pages)
            {
                p.Dock = DockStyle.Fill;
                p.Visible = false;
                _contentHost.Controls.Add(p);
            }

            Load += (s, e) =>
            {
                closeBtn.Location = new Point(topBar.Width - closeBtn.Width - S(14), S(8));
                SelectTab(0);
            };
            SizeChanged += (s, e) => ApplyWindowRegion();
            HandleCreated += (s, e) => ApplyWindowRegion();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using var pen = new Pen(Color.FromArgb(58, 60, 66), 1.5F);
            using var path = KiriuSettingDialog.CreateRoundedRect(new RectangleF(0.5F, 0.5F, Width - 1F, Height - 1F), S(14));
            e.Graphics.DrawPath(pen, path);
        }

        private void ApplyWindowRegion()
        {
            if (Width <= 0 || Height <= 0) return;
            using var path = KiriuSettingDialog.CreateRoundedRect(new RectangleF(0, 0, Width, Height), S(14));
            var old = Region;
            Region = new Region(path);
            old?.Dispose();
        }

        private void SelectTab(int index)
        {
            if (_activeTab == index) return;
            _activeTab = index;

            for (int i = 0; i < _navItems.Count; i++)
                _navItems[i].Selected = (i == index);

            for (int i = 0; i < _pages.Length; i++)
                _pages[i].Visible = (i == index);

            if (_pages[index] is GameScrollViewport vp)
                vp.Relayout();
        }

        // =====================================================================
        // Tab 0: 游戏管理 (Matches official screenshot 1)
        // =====================================================================
        private Control BuildGameManagePage()
        {
            var viewport = new GameScrollViewport(S(14));

            // Top game identity header (icon + localized name + version)
            var headerBanner = BuildGameHeaderBanner();
            viewport.AddElement(headerBanner);

            // Card 1: 游戏安装路径 (path chevron row + open folder chevron row)
            var pathCard = new GameSectionCard("游戏安装路径", null, S(10));
            _pathRow = new GameChevronRow(FormatDisplayPath(_currentPath), BrowseInstallPath, S, enabled: !_linkedGroupActive);
            pathCard.AddRow(_pathRow);
            pathCard.AddRow(new GameChevronRow("打开文件目录", OpenInstallDirectory, S));
            viewport.AddElement(pathCard);

            // Card 2: 渠道切换与多账号 (all original GameSettingForm channel features)
            var channelCard = new GameSectionCard("渠道与账号管理", "管理官服 / B 服共用路径与多账号功能", S(10));
            bool addedChannelRow = false;

            if (_game.IconName == "Arknights")
            {
                channelCard.AddRow(new GameChevronRow("同步路径到 B 服（明日方舟）", () => SyncPathToPeer("BiliArknights"), S));
                addedChannelRow = true;
            }
            else if (_game.IconName == "Endfield")
            {
                channelCard.AddRow(new GameChevronRow("同步路径到 B 服（终末地）", () => SyncPathToPeer("BiliEndfield"), S));
                addedChannelRow = true;
            }
            else if (_game.IconName == "BiliArknights")
            {
                _detachLinkedRow = new GameChevronRow("解除 B 服共享链接", DetachLinkedBilibiliClient, S, enabled: _linkedGroupActive);
                _detachLinkedRow.Visible = _linkedGroupActive;
                channelCard.AddRow(_detachLinkedRow);

                _replaceLegacyRow = new GameChevronRow("替换官服客户端为 B 服", () => ReplaceClientChannel("BiliArknights", "Arknights"), S, enabled: !_linkedGroupActive);
                channelCard.AddRow(_replaceLegacyRow);
                addedChannelRow = true;
            }
            else if (_game.IconName is "BiliEndfield" or "GlobalEndfield" or "PlayEndfield")
            {
                channelCard.AddRow(new GameChevronRow($"一键替换为 {GameChannelCatalog.Get(_game.IconName)?.ChannelLabel ?? _game.IconName} 渠道文件",
                    () => ReplaceClientChannel(_game.IconName, null), S));
                addedChannelRow = true;
            }

            if (GameChannelCatalog.Get(_game.IconName)?.SupportsAccountSwitch == true)
            {
                var cfg = ConfigHelper.Load();
                bool accOn = cfg.Games.Find(g => g.IconName == _game.IconName)?.AccountSwitchEnabled == true;
                channelCard.AddRow(new GameSwitchRow(
                    "启用多账号无感切换",
                    "在主界面右下角显示账号选择栏，支持快速切换已保存的本地账号",
                    accOn,
                    on =>
                    {
                        var c = ConfigHelper.Load();
                        var e = c.Games.Find(g => g.IconName == _game.IconName);
                        if (e != null)
                        {
                            e.AccountSwitchEnabled = on;
                            ConfigHelper.Save(c);
                        }
                        _onAccountSwitchChanged?.Invoke();
                    },
                    S));
                addedChannelRow = true;
            }

            if (addedChannelRow)
                viewport.AddElement(channelCard);

            // Card 3: 渲染模式 (Endfield official Vulkan / DirectX 11 selector)
            if (GameChannelCatalog.IsFamily(_game.IconName, GameFamily.Endfield))
            {
                var cfg = ConfigHelper.Load();
                var entry = cfg.Games.Find(g => g.IconName == _game.IconName);
                bool dx11 = (entry?.CustomLaunchArgs ?? "").Contains("-force-d3d11", StringComparison.OrdinalIgnoreCase);

                var renderCard = new GameSectionCard("渲染模式", "如启动异常，可尝试切换选项", S(10));
                GameRadioRow vulkanRow = null;
                GameRadioRow dx11Row = null;
                vulkanRow = new GameRadioRow("Vulkan优先（推荐）", !dx11, v =>
                {
                    if (!v) { vulkanRow.Checked = true; return; }
                    if (dx11Row != null) dx11Row.Checked = false;
                    SetDirectX11Flag(false);
                }, S);
                dx11Row = new GameRadioRow("DirectX 11优先（显卡兼容性最佳）", dx11, v =>
                {
                    if (!v) { dx11Row.Checked = true; return; }
                    if (vulkanRow != null) vulkanRow.Checked = false;
                    SetDirectX11Flag(true);
                }, S);
                renderCard.AddRow(vulkanRow);
                renderCard.AddRow(dx11Row);
                viewport.AddElement(renderCard);
            }

            return viewport;
        }

        // =====================================================================
        // Tab 1: 高级设置 (Matches official screenshot 2: CLI input + OFF/ON switches)
        // =====================================================================
        private Control BuildAdvancedSettingsPage()
        {
            _advancedViewport = new GameScrollViewport(S(14));

            var cfg = ConfigHelper.Load();
            var entry = cfg.Games.Find(g => g.IconName == _game.IconName);
            string savedArgs = entry?.CustomLaunchArgs ?? "";
            bool argsEnabled = entry?.CustomLaunchArgsEnabled ?? false;
            bool syncEnabled = entry?.SyncLaunchEnabled ?? false;

            // Card 1: 启动命令行 (official dark input box + 0/500 counter + hint)
            var cliCard = new GameSectionCard("启动命令行", null, S(10));
            var cliBody = new Panel
            {
                Height = S(96),
                BackColor = CardBg,
            };

            var inputBoxFrame = new Panel
            {
                Height = S(44),
                BackColor = InputBg,
                Location = new Point(S(18), S(10)),
            };
            inputBoxFrame.Paint += (s, e) =>
            {
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                using var path = KiriuSettingDialog.CreateRoundedRect(new RectangleF(0.5F, 0.5F, inputBoxFrame.Width - 1F, inputBoxFrame.Height - 1F), S(8));
                using var fill = new SolidBrush(InputBg);
                e.Graphics.FillPath(fill, path);
                using var border = new Pen(Color.FromArgb(52, 54, 60), 1F);
                e.Graphics.DrawPath(border, path);
            };

            _argsTextBox = new TextBox
            {
                BorderStyle = BorderStyle.None,
                BackColor = InputBg,
                ForeColor = TextPrimary,
                Font = new Font("Microsoft YaHei UI", 10F),
                MaxLength = 500,
                Text = savedArgs,
                PlaceholderText = "请输入启动命令行参数",
                Location = new Point(S(12), S(11)),
            };

            _argsCountLabel = new Label
            {
                Text = $"{savedArgs.Length}/500",
                Font = new Font("Microsoft YaHei UI", 9F),
                ForeColor = TextSecondary,
                AutoSize = false,
                TextAlign = ContentAlignment.MiddleRight,
                Size = new Size(S(64), S(24)),
                BackColor = InputBg,
            };

            _argsTextBox.TextChanged += (s, e) =>
            {
                _argsCountLabel.Text = $"{_argsTextBox.Text.Length}/500";
                var c = ConfigHelper.Load();
                var target = c.Games.Find(g => g.IconName == _game.IconName);
                if (target != null)
                {
                    target.CustomLaunchArgs = _argsTextBox.Text;
                    if (!string.IsNullOrWhiteSpace(_argsTextBox.Text))
                        target.CustomLaunchArgsEnabled = true;
                    ConfigHelper.Save(c);
                }
            };

            inputBoxFrame.Controls.Add(_argsTextBox);
            inputBoxFrame.Controls.Add(_argsCountLabel);
            inputBoxFrame.SizeChanged += (s, e) =>
            {
                _argsCountLabel.Location = new Point(inputBoxFrame.Width - _argsCountLabel.Width - S(12), (inputBoxFrame.Height - _argsCountLabel.Height) / 2);
                _argsTextBox.Width = Math.Max(S(80), _argsCountLabel.Left - S(18));
            };

            var lblHint = new Label
            {
                Text = "如非必要，保持此项为空",
                Font = new Font("Microsoft YaHei UI", 8.8F),
                ForeColor = TextSecondary,
                AutoSize = true,
                Location = new Point(S(20), S(64)),
                BackColor = Color.Transparent,
            };

            cliBody.Controls.Add(inputBoxFrame);
            cliBody.Controls.Add(lblHint);
            cliBody.SizeChanged += (s, e) => inputBoxFrame.Width = Math.Max(S(160), cliBody.Width - S(36));
            cliCard.AddRow(cliBody);
            _advancedViewport.AddElement(cliCard);

            // Card 2: 启动选项 (official pill OFF/ON switches)
            _advancedOptionsCard = new GameSectionCard("启动选项", null, S(10));
            _advancedOptionsCard.AddRow(new GameSwitchRow(
                "启用自定义启动命令行",
                "启动游戏时自动附加以上自定义启动参数",
                argsEnabled,
                on =>
                {
                    var c = ConfigHelper.Load();
                    var target = c.Games.Find(g => g.IconName == _game.IconName);
                    if (target != null)
                    {
                        target.CustomLaunchArgsEnabled = on;
                        ConfigHelper.Save(c);
                    }
                },
                S));

            _advancedOptionsCard.AddRow(new GameSwitchRow(
                "启用联动软件启动",
                "启动游戏时自动拉起已绑定的辅助或联动工具（如 MAA）",
                syncEnabled,
                on =>
                {
                    var c = ConfigHelper.Load();
                    var target = c.Games.Find(g => g.IconName == _game.IconName);
                    if (target != null)
                    {
                        target.SyncLaunchEnabled = on;
                        ConfigHelper.Save(c);
                    }
                    if (_manageSyncAppsRow != null)
                    {
                        _manageSyncAppsRow.Visible = on;
                        _advancedOptionsCard.RecalculateHeight();
                        _advancedViewport.Relayout();
                    }
                },
                S));

            _manageSyncAppsRow = new GameChevronRow("管理联动软件列表", () =>
            {
                var c = ConfigHelper.Load();
                var target = c.Games.Find(g => g.IconName == _game.IconName) ?? _game;
                var syncForm = new SyncAppManagerForm(target, _overview);
                AntdUI.Modal.open(new AntdUI.Modal.Config(_overview, Localizer.GetRequiredString("App.SyncApp.Manage"), syncForm)
                {
                    OkText = null,
                    CancelText = null,
                    BtnHeight = 0,
                    CloseIcon = true,
                    MaskClosable = true,
                });
            }, S);
            _manageSyncAppsRow.Visible = syncEnabled;
            _advancedOptionsCard.AddRow(_manageSyncAppsRow);

            _advancedViewport.AddElement(_advancedOptionsCard);
            return _advancedViewport;
        }

        // =====================================================================
        // Tab 2: 游戏日志 (Matches official screenshot 3)
        // =====================================================================
        private Control BuildGameLogPage()
        {
            var viewport = new GameScrollViewport(S(14));

            var logCard = new GameSectionCard("日志信息", null, S(10));
            logCard.AddRow(new GameChevronRow("查看客户端日志", () =>
            {
                try
                {
                    var logDir = Path.Combine(
                        Path.GetDirectoryName(Environment.ProcessPath ?? AppContext.BaseDirectory)!, "logs");
                    Directory.CreateDirectory(logDir);
                    Process.Start(new ProcessStartInfo { FileName = logDir, UseShellExecute = true });
                }
                catch { }
            }, S));
            logCard.AddRow(new GameChevronRow("打开游戏安装目录", OpenInstallDirectory, S));
            viewport.AddElement(logCard);

            return viewport;
        }

        private Panel BuildGameHeaderBanner()
        {
            var banner = new Panel
            {
                Height = S(62),
                BackColor = RightAreaBg,
            };

            Image gameIcon = TryLoadGameIcon(_game.IconName);
            var pic = new PictureBox
            {
                Image = gameIcon,
                SizeMode = PictureBoxSizeMode.Zoom,
                Bounds = new Rectangle(S(2), S(6), S(48), S(48)),
                BackColor = Color.Transparent,
            };
            pic.SizeChanged += (s, e) =>
            {
                using var path = KiriuSettingDialog.CreateRoundedRect(new RectangleF(0, 0, pic.Width, pic.Height), S(10));
                pic.Region = new Region(path);
            };
            using (var path = KiriuSettingDialog.CreateRoundedRect(new RectangleF(0, 0, pic.Width, pic.Height), S(10)))
                pic.Region = new Region(path);

            string version = ResolveGameVersion();
            var lblName = new Label
            {
                Text = _game.GetLocalizedName(),
                Font = new Font("Microsoft YaHei UI", 12.5F, FontStyle.Bold),
                ForeColor = TextPrimary,
                AutoSize = true,
                Location = new Point(S(62), S(7)),
                BackColor = Color.Transparent,
            };
            var lblVer = new Label
            {
                Text = $"游戏版本: {version}",
                Font = new Font("Microsoft YaHei UI", 9.2F),
                ForeColor = TextSecondary,
                AutoSize = true,
                Location = new Point(S(62), S(35)),
                BackColor = Color.Transparent,
            };

            banner.Controls.Add(pic);
            banner.Controls.Add(lblName);
            banner.Controls.Add(lblVer);
            return banner;
        }

        private string ResolveGameVersion()
        {
            try
            {
                var cfg = ConfigHelper.Load();
                var entry = cfg.Games.Find(g => g.IconName == _game.IconName);
                string ver = entry?.LocalVersion;
                if (string.IsNullOrWhiteSpace(ver) && cfg.GameStatusCache.TryGetValue(_game.IconName, out var cached))
                    ver = cached.LocalVersion;
                if (string.IsNullOrWhiteSpace(ver) && !string.IsNullOrWhiteSpace(_currentPath))
                    ver = SharedRootManager.ReadInstalledVersion(_currentPath);
                return string.IsNullOrWhiteSpace(ver) ? "--" : (ver.StartsWith("v", StringComparison.OrdinalIgnoreCase) ? ver : "v" + ver);
            }
            catch { return "--"; }
        }

        private static Image TryLoadGameIcon(string iconName)
        {
            try
            {
                string file = GameChannelCatalog.Get(iconName)?.IconFileName;
                if (string.IsNullOrEmpty(file)) return Properties.Resources.logo;
                string fullPath = Path.Combine(AppContext.BaseDirectory, "Resources", "Icon", file);
                if (!File.Exists(fullPath)) return Properties.Resources.logo;
                using var ico = new Icon(fullPath, 128, 128);
                return ico.ToBitmap();
            }
            catch { return Properties.Resources.logo; }
        }

        private static string FormatDisplayPath(string path) =>
            string.IsNullOrWhiteSpace(path) ? "未配置路径（点击选择游戏安装目录）" : path.Replace('\\', '/');

        private void BrowseInstallPath()
        {
            using var dlg = new FolderBrowserDialog
            {
                Description = Localizer.GetRequiredString("App.GameSetting.SelectGameDir"),
                UseDescriptionForTitle = true,
            };
            if (!string.IsNullOrWhiteSpace(_currentPath) && Directory.Exists(_currentPath))
                dlg.InitialDirectory = _currentPath;

            if (dlg.ShowDialog(this) != DialogResult.OK) return;

            _currentPath = dlg.SelectedPath;
            var cfg = ConfigHelper.Load();
            var entry = cfg.Games.Find(g => g.IconName == _game.IconName);
            if (entry != null)
            {
                entry.RootPath = _currentPath;
                ConfigHelper.SyncCompatibleChannelRootPaths(cfg, _game.IconName);
                ConfigHelper.Save(cfg);
            }
            _game.RootPath = _currentPath;
            _pathRow?.SetTitle(FormatDisplayPath(_currentPath));
            _onPathChanged?.Invoke();
        }

        private void OpenInstallDirectory()
        {
            if (!string.IsNullOrWhiteSpace(_currentPath) && Directory.Exists(_currentPath))
            {
                try { Process.Start(new ProcessStartInfo("explorer.exe", _currentPath) { UseShellExecute = true }); }
                catch { }
            }
            else
            {
                AntdUI.Message.warn(_overview, Localizer.GetRequiredString("App.GameSetting.WarnPathNotFound"));
            }
        }

        private void SyncPathToPeer(string peerIconName)
        {
            if (string.IsNullOrWhiteSpace(_currentPath) || !Directory.Exists(_currentPath))
            {
                AntdUI.Message.warn(_overview, Localizer.GetRequiredString("App.GameSetting.WarnSetPathFirst"));
                return;
            }
            var cfg = ConfigHelper.Load();
            var peer = cfg.Games.Find(g => g.IconName == peerIconName);
            if (peer == null)
            {
                AntdUI.Message.warn(_overview, "请先在左侧边栏添加对应 B 服入口。");
                return;
            }
            peer.RootPath = _currentPath;
            LinkedClientPolicy.ClearLegacyPairState(cfg);
            ConfigHelper.Save(cfg);
            AntdUI.Message.success(_overview, $"已同步路径到 {peer.GetLocalizedName()}");
        }

        private void DetachLinkedBilibiliClient()
        {
            var res = MessageBox.Show(this, "确定要解除 B 服共享链接并恢复独立路径配置吗？", "解除共享链接", MessageBoxButtons.OKCancel, MessageBoxIcon.Warning);
            if (res != DialogResult.OK) return;

            try
            {
                var cfg = ConfigHelper.Load();
                LinkedClientPolicy.ClearLegacyPairState(cfg);
                ConfigHelper.Save(cfg, allowLinkedClientStateChange: true);
                _linkedGroupActive = false;
                if (_detachLinkedRow != null) _detachLinkedRow.Visible = false;
                if (_pathRow != null) _pathRow.SetEnabledState(true);
                if (_replaceLegacyRow != null) _replaceLegacyRow.SetEnabledState(true);
                AntdUI.Message.success(_overview, "已解除 B 服共享状态。");
            }
            catch (Exception ex)
            {
                AntdUI.Message.error(_overview, ex.Message);
            }
        }

        private void ReplaceClientChannel(string targetIconName, string syncOfficialIconName)
        {
            if (string.IsNullOrWhiteSpace(_currentPath) || !Directory.Exists(_currentPath))
            {
                AntdUI.Message.warn(_overview, Localizer.GetRequiredString("App.GameSetting.WarnSetBiliPath"));
                return;
            }
            var res = MessageBox.Show(this, $"确认将目录中的渠道文件切换为 {targetIconName}？请先关闭游戏客户端。", "确认切换渠道文件", MessageBoxButtons.OKCancel, MessageBoxIcon.Warning);
            if (res != DialogResult.OK) return;

            bool isEndfield = GameChannelCatalog.IsFamily(targetIconName, GameFamily.Endfield);
            AntdUI.Message.loading(_overview, Localizer.GetRequiredString("App.GameSetting.Replacing"), async msgCfg =>
            {
                try
                {
                    GameLauncher.EnsureGameClientClosed(_currentPath, isEndfield);
                    await GameLauncher.SwitchServerWithResult(_currentPath, targetIconName, msg =>
                    {
                        msgCfg.Text = msg;
                        msgCfg.Refresh();
                    }, false, _ => { });

                    if (!string.IsNullOrEmpty(syncOfficialIconName))
                    {
                        var cfg2 = ConfigHelper.Load();
                        var official = cfg2.Games.Find(g => g.IconName == syncOfficialIconName);
                        LinkedClientPolicy.ClearLegacyPairState(cfg2);
                        if (official != null) official.RootPath = _currentPath;
                        ConfigHelper.Save(cfg2);
                    }
                    msgCfg.OK(Localizer.GetRequiredString("App.GameSetting.ReplaceSuccess"));
                    _onPathChanged?.Invoke();
                }
                catch (Exception ex)
                {
                    msgCfg.Error(Localizer.GetRequiredString("App.GameSetting.ReplaceFailed") + ex.Message);
                }
            });
        }

        private void SetDirectX11Flag(bool enableDx11)
        {
            var cfg = ConfigHelper.Load();
            var entry = cfg.Games.Find(g => g.IconName == _game.IconName);
            if (entry == null) return;

            var parts = (entry.CustomLaunchArgs ?? "")
                .Split(' ', StringSplitOptions.RemoveEmptyEntries)
                .Where(p => !string.Equals(p, "-force-d3d11", StringComparison.OrdinalIgnoreCase))
                .ToList();
            if (enableDx11) parts.Add("-force-d3d11");

            entry.CustomLaunchArgs = string.Join(" ", parts);
            entry.CustomLaunchArgsEnabled = parts.Count > 0;
            ConfigHelper.Save(cfg);

            if (_argsTextBox != null && !_argsTextBox.IsDisposed)
                _argsTextBox.Text = entry.CustomLaunchArgs;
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

        // =====================================================================
        // Local reusable official-style controls (matching KiriuSettingDialog)
        // =====================================================================
        private sealed class GameScrollViewport : Control
        {
            private readonly List<Control> _elements = new();
            private readonly int _gap;
            private int _scrollOffset;
            private int _totalHeight;
            private bool _draggingThumb;
            private int _dragStartY;
            private int _dragStartScroll;

            public GameScrollViewport(int gap)
            {
                _gap = gap;
                DoubleBuffered = true;
                BackColor = RightAreaBg;
                SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
            }

            public void AddElement(Control element)
            {
                _elements.Add(element);
                Controls.Add(element);
                HookWheelRecursive(element);
                Relayout();
            }

            private void HookWheelRecursive(Control c)
            {
                c.MouseWheel += (s, e) => HandleWheel(e.Delta);
                foreach (Control child in c.Controls) HookWheelRecursive(child);
                c.ControlAdded += (s, e) => HookWheelRecursive(e.Control);
            }

            protected override void OnMouseWheel(MouseEventArgs e) { HandleWheel(e.Delta); base.OnMouseWheel(e); }

            private void HandleWheel(int delta)
            {
                int maxScroll = Math.Max(0, _totalHeight - ClientSize.Height);
                if (maxScroll <= 0) return;
                int step = Math.Max(36, ClientSize.Height / 10);
                int next = Math.Max(0, Math.Min(maxScroll, _scrollOffset - (delta > 0 ? step : -step)));
                if (next == _scrollOffset) return;
                _scrollOffset = next;
                PositionElements();
                Invalidate();
            }

            protected override void OnSizeChanged(EventArgs e) { base.OnSizeChanged(e); Relayout(); }

            public void Relayout()
            {
                if (ClientSize.Width <= 0) return;
                int w = Math.Max(260, ClientSize.Width - 16);
                int y = 4;
                foreach (var el in _elements)
                {
                    if (el is GameSectionCard card) card.SetCardWidth(w);
                    else el.Width = w;
                    y += el.Height + _gap;
                }
                _totalHeight = y;
                _scrollOffset = Math.Max(0, Math.Min(_scrollOffset, Math.Max(0, _totalHeight - ClientSize.Height)));
                PositionElements();
                Invalidate();
            }

            private void PositionElements()
            {
                int y = 4 - _scrollOffset;
                foreach (var el in _elements)
                {
                    el.Location = new Point(0, y);
                    y += el.Height + _gap;
                }
            }

            private RectangleF GetThumbRect()
            {
                int maxScroll = Math.Max(0, _totalHeight - ClientSize.Height);
                if (maxScroll <= 0 || ClientSize.Height <= 0) return RectangleF.Empty;
                int trackH = Math.Max(20, ClientSize.Height - 16);
                float thumbH = Math.Max(36F, trackH * ((float)ClientSize.Height / _totalHeight));
                float thumbY = 8 + (trackH - thumbH) * ((float)_scrollOffset / maxScroll);
                return new RectangleF(ClientSize.Width - 7F, thumbY, 4.5F, thumbH);
            }

            protected override void OnMouseDown(MouseEventArgs e)
            {
                if (e.Button == MouseButtons.Left && !GetThumbRect().IsEmpty && e.X >= ClientSize.Width - 16)
                {
                    _draggingThumb = true;
                    _dragStartY = e.Y;
                    _dragStartScroll = _scrollOffset;
                    Capture = true;
                }
                base.OnMouseDown(e);
            }

            protected override void OnMouseMove(MouseEventArgs e)
            {
                if (_draggingThumb)
                {
                    int maxScroll = Math.Max(0, _totalHeight - ClientSize.Height);
                    float travel = Math.Max(1F, (ClientSize.Height - 16) - GetThumbRect().Height);
                    int next = Math.Max(0, Math.Min(maxScroll, _dragStartScroll + (int)Math.Round((e.Y - _dragStartY) / travel * maxScroll)));
                    if (next != _scrollOffset) { _scrollOffset = next; PositionElements(); Invalidate(); }
                }
                base.OnMouseMove(e);
            }

            protected override void OnMouseUp(MouseEventArgs e)
            {
                if (_draggingThumb) { _draggingThumb = false; Capture = false; }
                base.OnMouseUp(e);
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                e.Graphics.Clear(RightAreaBg);
                var thumb = GetThumbRect();
                if (thumb.IsEmpty) return;
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                using var path = KiriuSettingDialog.CreateRoundedRect(thumb, 2.2F);
                using var brush = new SolidBrush(Color.FromArgb(_draggingThumb ? 150 : 96, 175, 178, 186));
                e.Graphics.FillPath(brush, path);
            }
        }

        private sealed class GameSectionCard : Panel
        {
            private readonly string _title;
            private readonly string _subtitle;
            private readonly int _radius;
            private readonly List<Control> _rows = new();
            private readonly int _headerHeight;

            public GameSectionCard(string title, string subtitle, int radius)
            {
                _title = title;
                _subtitle = subtitle;
                _radius = radius;
                _headerHeight = string.IsNullOrEmpty(subtitle) ? 48 : 66;
                DoubleBuffered = true;
                BackColor = CardBg;
                SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
            }

            public void AddRow(Control row) { _rows.Add(row); Controls.Add(row); RecalculateHeight(); }
            public void SetCardWidth(int width) { if (width <= 0) return; Width = width; RecalculateHeight(); }

            public void RecalculateHeight()
            {
                int y = _headerHeight + 6;
                int rowW = Math.Max(40, Width - 2);
                foreach (var r in _rows)
                {
                    if (!r.Visible) continue;
                    r.Bounds = new Rectangle(1, y, rowW, r.Height);
                    y += r.Height;
                }
                Height = y + 10;
                if (Width > 0 && Height > 0)
                {
                    using var path = KiriuSettingDialog.CreateRoundedRect(new RectangleF(0, 0, Width, Height), _radius);
                    var old = Region;
                    Region = new Region(path);
                    old?.Dispose();
                }
                Invalidate();
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                var g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(CardBg);

                using var titleFont = new Font("Microsoft YaHei UI", 10.5F, FontStyle.Bold);
                if (string.IsNullOrEmpty(_subtitle))
                {
                    TextRenderer.DrawText(g, _title, titleFont, new Rectangle(18, 0, Width - 36, _headerHeight), TextPrimary,
                        TextFormatFlags.VerticalCenter | TextFormatFlags.Left);
                }
                else
                {
                    TextRenderer.DrawText(g, _title, titleFont, new Point(18, 12), TextPrimary);
                    using var subFont = new Font("Microsoft YaHei UI", 8.8F);
                    TextRenderer.DrawText(g, _subtitle, subFont, new Point(18, 38), TextSecondary);
                }

                using var divPen = new Pen(DividerColor, 1F);
                g.DrawLine(divPen, 16, _headerHeight, Width - 16, _headerHeight);

                using var borderPen = new Pen(CardBorder, 1F);
                using var borderPath = KiriuSettingDialog.CreateRoundedRect(new RectangleF(0.5F, 0.5F, Width - 1F, Height - 1F), _radius);
                g.DrawPath(borderPen, borderPath);
            }
        }

        private sealed class GameNavItem : Control
        {
            private readonly string _text;
            private bool _selected;
            private bool _hovered;

            [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
            public bool Selected { get => _selected; set { if (_selected != value) { _selected = value; Invalidate(); } } }

            public GameNavItem(string text) { _text = text; DoubleBuffered = true; Cursor = Cursors.Hand; BackColor = LeftRailBg; }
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
                    using var path = KiriuSettingDialog.CreateRoundedRect(new RectangleF(0, 0, Width - 1, Height - 1), 8F);
                    g.FillPath(brush, path);
                }
                using var font = new Font("Microsoft YaHei UI", 10F, _selected ? FontStyle.Bold : FontStyle.Regular);
                TextRenderer.DrawText(g, _text, font, new Rectangle(16, 0, Width - 22, Height), _selected ? TextPrimary : TextSecondary,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.Left);
            }
        }

        private sealed class GameChevronRow : Control
        {
            private string _title;
            private readonly Action _onClick;
            private readonly Func<int, int> _s;
            private bool _hovered;
            private bool _enabledState;

            public GameChevronRow(string title, Action onClick, Func<int, int> scale, bool enabled = true)
            {
                _title = title;
                _onClick = onClick;
                _s = scale;
                _enabledState = enabled;
                Height = _s(46);
                DoubleBuffered = true;
                Cursor = enabled ? Cursors.Hand : Cursors.Default;
                BackColor = CardBg;
            }

            public void SetTitle(string title) { _title = title; Invalidate(); }
            public void SetEnabledState(bool enabled) { _enabledState = enabled; Cursor = enabled ? Cursors.Hand : Cursors.Default; Invalidate(); }

            protected override void OnMouseEnter(EventArgs e) { _hovered = true; Invalidate(); base.OnMouseEnter(e); }
            protected override void OnMouseLeave(EventArgs e) { _hovered = false; Invalidate(); base.OnMouseLeave(e); }
            protected override void OnClick(EventArgs e) { if (_enabledState) _onClick?.Invoke(); base.OnClick(e); }

            protected override void OnPaint(PaintEventArgs e)
            {
                var g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(CardBg);
                if (_hovered && _enabledState)
                {
                    using var hoverBrush = new SolidBrush(RowHoverBg);
                    using var hoverPath = KiriuSettingDialog.CreateRoundedRect(new RectangleF(10, 2, Width - 20, Height - 4), 8F);
                    g.FillPath(hoverBrush, hoverPath);
                }
                using var font = new Font("Microsoft YaHei UI", 10F);
                TextRenderer.DrawText(g, _title, font, new Rectangle(_s(20), 0, Math.Max(40, Width - _s(60)), Height),
                    _enabledState ? TextPrimary : TextSecondary,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);

                float cx = Width - _s(24);
                float cy = Height / 2F;
                float s = _s(4);
                using var pen = new Pen(_enabledState ? Color.FromArgb(210, 214, 222) : Color.FromArgb(92, 96, 104), 1.8F)
                { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
                g.DrawLines(pen, new[] { new PointF(cx - s * 0.6F, cy - s), new PointF(cx + s * 0.6F, cy), new PointF(cx - s * 0.6F, cy + s) });
            }
        }

        private sealed class GameRadioRow : Control
        {
            private readonly string _title;
            private readonly Action<bool> _onChanged;
            private readonly Func<int, int> _s;
            private bool _checked;
            private bool _hovered;

            [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
            public bool Checked { get => _checked; set { if (_checked != value) { _checked = value; Invalidate(); } } }

            public GameRadioRow(string title, bool initial, Action<bool> onChanged, Func<int, int> scale)
            {
                _title = title;
                _checked = initial;
                _onChanged = onChanged;
                _s = scale;
                Height = _s(46);
                DoubleBuffered = true;
                Cursor = Cursors.Hand;
                BackColor = CardBg;
            }

            protected override void OnMouseEnter(EventArgs e) { _hovered = true; Invalidate(); base.OnMouseEnter(e); }
            protected override void OnMouseLeave(EventArgs e) { _hovered = false; Invalidate(); base.OnMouseLeave(e); }
            protected override void OnClick(EventArgs e) { _checked = !_checked; Invalidate(); _onChanged?.Invoke(_checked); base.OnClick(e); }

            protected override void OnPaint(PaintEventArgs e)
            {
                var g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(CardBg);
                if (_hovered)
                {
                    using var hoverBrush = new SolidBrush(RowHoverBg);
                    using var hoverPath = KiriuSettingDialog.CreateRoundedRect(new RectangleF(10, 2, Width - 20, Height - 4), 8F);
                    g.FillPath(hoverBrush, hoverPath);
                }
                int size = _s(18);
                int bx = _s(20);
                int by = (Height - size) / 2;
                using var pen = new Pen(_checked ? Color.White : Color.FromArgb(118, 122, 130), 1.8F);
                g.DrawEllipse(pen, bx, by, size, size);
                if (_checked)
                {
                    float inset = size * 0.28F;
                    using var dot = new SolidBrush(Color.White);
                    g.FillEllipse(dot, bx + inset, by + inset, size - inset * 2F, size - inset * 2F);
                }
                using var font = new Font("Microsoft YaHei UI", 10F);
                TextRenderer.DrawText(g, _title, font, new Rectangle(bx + size + _s(12), 0, Math.Max(40, Width - bx - size - _s(30)), Height),
                    _checked ? TextPrimary : TextSecondary, TextFormatFlags.VerticalCenter | TextFormatFlags.Left);
            }
        }

        /// <summary>
        /// Official screenshot 2 style pill toggle row with "OFF" / "ON" pill capsule on the right.
        /// </summary>
        private sealed class GameSwitchRow : Control
        {
            private readonly string _title;
            private readonly string _subtitle;
            private readonly Action<bool> _onChanged;
            private readonly Func<int, int> _s;
            private bool _checked;
            private bool _hovered;

            public GameSwitchRow(string title, string subtitle, bool initial, Action<bool> onChanged, Func<int, int> scale)
            {
                _title = title;
                _subtitle = subtitle;
                _checked = initial;
                _onChanged = onChanged;
                _s = scale;
                Height = string.IsNullOrEmpty(subtitle) ? _s(52) : _s(68);
                DoubleBuffered = true;
                Cursor = Cursors.Hand;
                BackColor = CardBg;
            }

            protected override void OnMouseEnter(EventArgs e) { _hovered = true; Invalidate(); base.OnMouseEnter(e); }
            protected override void OnMouseLeave(EventArgs e) { _hovered = false; Invalidate(); base.OnMouseLeave(e); }
            protected override void OnClick(EventArgs e) { _checked = !_checked; Invalidate(); _onChanged?.Invoke(_checked); base.OnClick(e); }

            protected override void OnPaint(PaintEventArgs e)
            {
                var g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(CardBg);
                if (_hovered)
                {
                    using var hoverBrush = new SolidBrush(RowHoverBg);
                    using var hoverPath = KiriuSettingDialog.CreateRoundedRect(new RectangleF(10, 2, Width - 20, Height - 4), 8F);
                    g.FillPath(hoverBrush, hoverPath);
                }

                int pillW = _s(58);
                int pillH = _s(24);
                int px = Width - pillW - _s(22);
                int py = (Height - pillH) / 2;

                using var titleFont = new Font("Microsoft YaHei UI", 10F);
                TextRenderer.DrawText(g, _title, titleFont, new Point(_s(20), _s(12)), TextPrimary);
                if (!string.IsNullOrEmpty(_subtitle))
                {
                    using var subFont = new Font("Microsoft YaHei UI", 8.8F);
                    TextRenderer.DrawText(g, _subtitle, subFont, new Point(_s(20), _s(38)), TextSecondary);
                }

                // Official pill switch matching screenshot 2
                var pillRect = new RectangleF(px, py, pillW, pillH);
                using var pillPath = KiriuSettingDialog.CreateRoundedRect(pillRect, pillH / 2F);
                using var pillBg = new SolidBrush(_checked ? Color.FromArgb(245, 232, 22) : Color.FromArgb(26, 27, 30));
                g.FillPath(pillBg, pillPath);
                using var pillBorder = new Pen(_checked ? Color.FromArgb(245, 232, 22) : Color.FromArgb(62, 65, 72), 1F);
                g.DrawPath(pillBorder, pillPath);

                float knobSize = pillH - _s(6);
                float knobX = _checked ? px + pillW - knobSize - _s(3) : px + _s(3);
                float knobY = py + _s(3);
                using var knobBrush = new SolidBrush(_checked ? Color.FromArgb(20, 21, 24) : Color.FromArgb(228, 230, 235));
                g.FillEllipse(knobBrush, knobX, knobY, knobSize, knobSize);

                using var badgeFont = new Font("Microsoft YaHei UI", 7.8F, FontStyle.Bold);
                var labelRect = _checked
                    ? new Rectangle(px + _s(6), py, pillW - (int)knobSize - _s(8), pillH)
                    : new Rectangle(px + (int)knobSize + _s(4), py, pillW - (int)knobSize - _s(8), pillH);
                TextRenderer.DrawText(g, _checked ? "ON" : "OFF", badgeFont, labelRect,
                    _checked ? Color.FromArgb(20, 21, 24) : Color.FromArgb(215, 218, 224),
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            }
        }

        private sealed class GameCloseButton : Control
        {
            private bool _hovered;
            public GameCloseButton() { DoubleBuffered = true; Cursor = Cursors.Hand; BackColor = RightAreaBg; }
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
                    using var path = KiriuSettingDialog.CreateRoundedRect(new RectangleF(2, 2, Width - 4, Height - 4), 8F);
                    g.FillPath(brush, path);
                }
                float cx = Width / 2F;
                float cy = Height / 2F;
                float d = 5.8F;
                using var pen = new Pen(TextPrimary, 1.8F) { StartCap = LineCap.Round, EndCap = LineCap.Round };
                g.DrawLine(pen, cx - d, cy - d, cx + d, cy + d);
                g.DrawLine(pen, cx + d, cy - d, cx - d, cy + d);
            }
        }
    }
}
