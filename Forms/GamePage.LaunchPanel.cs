using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Hi3Helper.Plugin.Core.Management;
using XelLauncher.Helpers;
using XelLauncher.Models;
namespace XelLauncher.Forms
{
    public partial class GamePage : UserControl
    {
        private KiriuCapsuleMenuButton _capsuleMenuButton;
        private KiriuLaunchMenuPopup _activeLaunchMenuPopup;
        private DateTime _lastMenuClosedAtUtc = DateTime.MinValue;

        private void BuildLaunchPanel()
        {
            btnArknightsWiki = new AntdUI.Button
            {
                IconSvg = "PlusOutlined",
                Type = AntdUI.TTypeMini.Default,
                BackColor = AntdUI.Config.IsDark ? AppTheme.DarkSurfaceActive : Color.White,
                Size = new Size(52, 52),
                Location = new Point(0, 0),
                BorderWidth = 0,
                Radius = 26,
                WaveSize = 4,
            };

            var tooltip = new AntdUI.TooltipComponent();
            tooltip.SetTip(btnArknightsWiki, Localizer.GetRequiredString("App.Game.Toolbox"));
            btnArknightsWiki.Click += btnArknightsWiki_Click;

            btnAccountManage = new AntdUI.Button
            {
                IconSvg = "UserOutlined",
                Type = AntdUI.TTypeMini.Primary,
                Size = new Size(44, 44),
                Location = new Point(4, 4),
                BorderWidth = 0,
                Radius = 22,
                WaveSize = 0,
            };
            TopTooltip().SetTip(btnAccountManage, Localizer.GetRequiredString("App.Game.AccountManage"));
            btnAccountManage.Click += btnAccountManage_Click;

            accountSelect = new AntdUI.Select
            {
                Location = new Point(56, 0),
                Size = new Size(164, 52),
                Radius = 24,
                BorderWidth = 1F,
                PlaceholderText = Localizer.GetRequiredString("App.Game.SelectAccount"),
                AllowClear = true,
                Font = new Font("Microsoft YaHei UI", 11F),
                DropDownRadius = 8,
                Placement = AntdUI.TAlignFrom.TL,
                ColorScheme = AntdUI.TAMode.Dark,
            };

            btnPreload = new AntdUI.Button
            {
                IconSvg = "CloudDownloadOutlined",
                Type = AntdUI.TTypeMini.Primary,
                Size = new Size(52, 52),
                Location = new Point(224, 0),
                BorderWidth = 0,
                Radius = 26,
                WaveSize = 4,
                Visible = false,
            };
            TopTooltip().SetTip(btnPreload, Localizer.GetRequiredString("App.Game.Preload"));
            btnPreload.Click += (s, e) => PreloadGame();

            GameStart = new GameLaunchButton
            {
                BackExtend = "",
                BackColor = Color.FromArgb(245, 232, 22),
                ForeColor = Color.FromArgb(20, 21, 24),
                IconSvg = "PlayCircleOutlined",
                Text = Localizer.GetRequiredString("App.Game.Start"),
                Location = new Point(224, 0),
                Size = new Size(226, 56),
                BorderWidth = 0,
                Radius = 28,
                WaveSize = 0,
                Padding = new Padding(8, 0, 50, 0),
                LoadingWaveColor = Color.FromArgb(65, 20, 21, 24),
                Type = AntdUI.TTypeMini.Primary,
                Font = new Font("Microsoft YaHei UI", 13F, FontStyle.Bold),
                TabStop = false,
            };
            GameStart.Click += GameStart_Click;
            GameStart.GotFocus += (s, e) => _overview.Focus();
            GameStart.MouseUp += (s, e) => _overview.Focus();

            floatMenu = new AntdUI.Dropdown
            {
                Visible = false,
                Size = new Size(44, 44),
            };

            _capsuleMenuButton = new KiriuCapsuleMenuButton
            {
                Location = new Point(400, 6),
                Size = new Size(44, 44),
            };
            _capsuleMenuButton.Click += (s, e) => ToggleOfficialLaunchMenu();

            AcrylicPopupHelper.Attach(accountSelect);

            floatMenu.Items.Add(new AntdUI.SelectItem(Localizer.GetRequiredString("App.Game.Setting"), "setting").SetIcon("SettingOutlined"));
            floatMenu.SelectedValueChanged += (s, e) =>
            {
                if (e.Value is string v && v == "setting")
                {
                    BeginInvoke(() =>
                    {
                        var drawer = AntdUI.Drawer.open(_overview, new GameSettingForm(_game, _overview, UpdateAccountControlsVisibility, () => _ = CheckGameStatusAsync(), this), AntdUI.TAlignMini.Right);
                        if (drawer != null)
                            drawer.Disposed += (sender, args) => BeginInvokeResetFloatMenuVisualState();
                        else
                            ResetFloatMenuVisualState();
                    });
                }
            };
            if (SupportsGameManagement)
                floatMenu.Items.Add(new AntdUI.SelectItem(Localizer.GetRequiredString("App.Game.Repair"), "repair").SetIcon("SafetyCertificateOutlined"));
            floatMenu.SelectedValueChanged += (s, e) =>
            {
                if (e.Value is string v && v == "repair")
                {
                    BeginInvoke(() =>
                    {
                        ResetFloatMenuVisualState();
                        RepairGameIntegrity();
                    });
                }
            };

            if (ServerPayloadUpdater.IsUpdateSupported(_game.IconName))
                floatMenu.Items.Add(new AntdUI.SelectItem(
                    Localizer.GetRequiredString("App.Game.PayloadUpdate"),
                    "payloadUpdate").SetIcon("CloudSyncOutlined"));
            floatMenu.SelectedValueChanged += (s, e) =>
            {
                if (e.Value is string v && v == "payloadUpdate")
                {
                    BeginInvoke(() =>
                    {
                        ResetFloatMenuVisualState();
                        var content = new ServerPayloadUpdateForm(_overview);
                        AntdUI.Modal.open(new AntdUI.Modal.Config(
                            _overview,
                            Localizer.GetRequiredString("App.PayloadUpdate.Title"),
                            content)
                        {
                            OkText = null,
                            CancelText = null,
                            BtnHeight = 0,
                            MaskClosable = false,
                            Keyboard = false,
                        });
                    });
                }
            };

            if (SupportsGameManagement)
                floatMenu.Items.Add(new AntdUI.SelectItem(Localizer.GetRequiredString("App.Game.Deledwonload"), "Deledwonload").SetIcon("DeleteOutlined"));
            floatMenu.SelectedValueChanged += (s, e) =>
            {
                if (e.Value is string v && v == "Deledwonload")
                {
                    BeginInvoke(() =>
                    {
                        ResetFloatMenuVisualState();
                        var cfg = ConfigHelper.Load();
                        var entry = cfg.Games.Find(g => g.IconName == _game.IconName);
                        string path = entry?.RootPath ?? _game.RootPath;
                        string cachePath = Path.Combine(path, "Diffs");
                        if (Directory.Exists(cachePath))
                        {
                            try
                            {
                                Directory.Delete(cachePath, true);
                                ResetInstallStateAfterDownloadCacheClear(path);
                                AntdUI.Message.success(_overview, Localizer.GetRequiredString("App.Game.ClearCacheSuccess"));
                            }
                            catch (Exception ex)
                            {
                                AntdUI.Message.error(_overview, string.Format(Localizer.GetRequiredString("App.Game.ClearCacheFailed"), ex.Message));
                            }
                        }
                        else
                        {
                            ResetInstallStateAfterDownloadCacheClear(path);
                            AntdUI.Message.info(_overview, Localizer.GetRequiredString("App.Game.NoCache"));
                        }
                    });
                }
            };

            panelLaunch = new AntdUI.Panel
            {
                Radius = 28,
                Shadow = 0,
                ShadowOpacity = 0F,
                BackColor = Color.Transparent,
                Size = new Size(460, 56),
                Anchor = AnchorStyles.None,
            };

            panelLaunch.Controls.Add(btnAccountManage);
            panelLaunch.Controls.Add(accountSelect);
            panelLaunch.Controls.Add(btnPreload);
            panelLaunch.Controls.Add(GameStart);
            panelLaunch.Controls.Add(_capsuleMenuButton);
            _capsuleMenuButton.BringToFront();

            DpiChangedAfterParent += (s, e) => ApplyLaunchPanelLayout();
        }

        private void ToggleOfficialLaunchMenu()
        {
            if (_capsuleMenuButton == null || _capsuleMenuButton.IsDisposed || GameStart == null) return;

            // If just closed by clicking the button itself (Deactivate fires right before Click), do not reopen.
            if ((DateTime.UtcNow - _lastMenuClosedAtUtc).TotalMilliseconds < 180)
                return;

            if (_activeLaunchMenuPopup != null && !_activeLaunchMenuPopup.IsDisposed)
            {
                _activeLaunchMenuPopup.Close();
                return;
            }

            var items = new List<KiriuLaunchMenuEntry>
            {
                new("游戏设置", true, OpenOfficialGameSettings),
            };

            if (SupportsGameManagement)
            {
                items.Add(new("游戏完整性检查", true, RepairGameIntegrity));
            }

            if (ServerPayloadUpdater.IsUpdateSupported(_game.IconName))
            {
                items.Add(new("切服资源更新", true, () =>
                {
                    var content = new ServerPayloadUpdateForm(_overview);
                    AntdUI.Modal.open(new AntdUI.Modal.Config(
                        _overview,
                        Localizer.GetRequiredString("App.PayloadUpdate.Title"),
                        content)
                    {
                        OkText = null,
                        CancelText = null,
                        BtnHeight = 0,
                        MaskClosable = false,
                        Keyboard = false,
                    });
                }));
            }

            if (SupportsGameManagement)
            {
                var cfg = ConfigHelper.Load();
                var entry = cfg.Games.Find(g => g.IconName == _game.IconName);
                string path = entry?.RootPath ?? _game.RootPath ?? "";
                bool hasCache = !string.IsNullOrWhiteSpace(path) && Directory.Exists(Path.Combine(path, "Diffs"));
                items.Add(new("清理下载缓存", hasCache, () => ClearDownloadCache(path)));
            }

            var popup = new KiriuLaunchMenuPopup(items, GameStart.Width, DeviceDpi > 0 ? DeviceDpi : 96);
            var capsuleScreenTopLeft = GameStart.PointToScreen(Point.Empty);
            int gap = ScaleLaunchPanelValue(8);
            popup.Location = new Point(capsuleScreenTopLeft.X, capsuleScreenTopLeft.Y - popup.Height - gap);

            _activeLaunchMenuPopup = popup;
            _capsuleMenuButton.MenuOpen = true;
            popup.FormClosed += (s, e) =>
            {
                _lastMenuClosedAtUtc = DateTime.UtcNow;
                if (ReferenceEquals(_activeLaunchMenuPopup, popup))
                    _activeLaunchMenuPopup = null;
                if (_capsuleMenuButton != null && !_capsuleMenuButton.IsDisposed)
                    _capsuleMenuButton.MenuOpen = false;
            };
            popup.Show(_overview);
        }

        private void OpenOfficialGameSettings()
        {
            using var dlg = new KiriuGameSettingDialog(
                _game,
                _overview,
                UpdateAccountControlsVisibility,
                () =>
                {
                    RefreshGameInfoBadge();
                    _ = CheckGameStatusAsync(skipVisualMediaRefresh: true);
                });
            dlg.ShowDialog(_overview);
        }

        private void ClearDownloadCache(string path)
        {
            string cachePath = Path.Combine(path, "Diffs");
            if (Directory.Exists(cachePath))
            {
                try
                {
                    Directory.Delete(cachePath, true);
                    ResetInstallStateAfterDownloadCacheClear(path);
                    AntdUI.Message.success(_overview, Localizer.GetRequiredString("App.Game.ClearCacheSuccess"));
                }
                catch (Exception ex)
                {
                    AntdUI.Message.error(_overview, string.Format(Localizer.GetRequiredString("App.Game.ClearCacheFailed"), ex.Message));
                }
            }
            else
            {
                ResetInstallStateAfterDownloadCacheClear(path);
                AntdUI.Message.info(_overview, Localizer.GetRequiredString("App.Game.NoCache"));
            }
        }

        private void RefreshPreloadButton()
        {
            if (btnPreload == null || btnPreload.IsDisposed) return;

            var showPreload = _preloadRunning || _gameState == GameState.HasPreload;
            btnPreload.Visible = showPreload;
            btnPreload.Enabled = !_preloadRunning;
            btnPreload.Loading = _preloadRunning;
            btnPreload.IconSvg = _preloadCompleted && !_preloadRunning ? "CheckCircleOutlined" : "CloudDownloadOutlined";
            var tooltipKey = _preloadCompleted && !_preloadRunning
                ? "App.Game.Preload.Success"
                : "App.Game.Preload";
            TopTooltip().SetTip(btnPreload, Localizer.GetRequiredString(tooltipKey));
            ApplyLaunchPanelLayout();
        }

        private void ApplyLaunchPanelLayout()
        {
            if (panelLaunch == null || GameStart == null || floatMenu == null) return;

            var hasAccounts = btnAccountManage?.Visible == true && accountSelect?.Visible == true;
            var hasPreload = btnPreload?.Visible == true;
            var x = 0;
            var compactGap = ScaleLaunchPanelValue(6);
            var regularGap = ScaleLaunchPanelValue(8);
            var capsuleHeight = ScaleLaunchPanelValue(56);
            var capsuleWidth = ScaleLaunchPanelValue(232);
            var menuSize = ScaleLaunchPanelValue(44);
            var menuInset = (capsuleHeight - menuSize) / 2;

            panelLaunch.Height = capsuleHeight;
            GameStart.Size = new Size(capsuleWidth, capsuleHeight);
            GameStart.Radius = capsuleHeight / 2;
            GameStart.Padding = new Padding(ScaleLaunchPanelValue(8), 0, menuSize + menuInset + ScaleLaunchPanelValue(6), 0);

            floatMenu.Size = new Size(menuSize, menuSize);
            floatMenu.Radius = menuSize / 2;
            ApplyCircularRegion(floatMenu);

            if (hasAccounts)
            {
                btnAccountManage.Location = new Point(0, (capsuleHeight - btnAccountManage.Height) / 2);
                accountSelect.Location = new Point(btnAccountManage.Right + compactGap, (capsuleHeight - accountSelect.Height) / 2);
                x = accountSelect.Right + regularGap;
            }

            if (hasPreload)
            {
                btnPreload.Location = new Point(x, (capsuleHeight - btnPreload.Height) / 2);
                x = btnPreload.Right + regularGap;
            }

            GameStart.Location = new Point(x, 0);
            if (_capsuleMenuButton != null && !_capsuleMenuButton.IsDisposed)
            {
                _capsuleMenuButton.Size = new Size(menuSize, menuSize);
                _capsuleMenuButton.Location = new Point(GameStart.Right - menuSize - menuInset, menuInset);
                ApplyCircularRegion(_capsuleMenuButton);
                _capsuleMenuButton.BringToFront();
            }

            panelLaunch.Width = GameStart.Right;
            PositionLaunchPanel();
            PositionNoticePanel();
        }

        private static void ApplyCircularRegion(Control control)
        {
            if (control == null || control.IsDisposed || control.Width <= 0 || control.Height <= 0) return;
            using var path = new GraphicsPath();
            path.AddEllipse(1, 1, control.Width - 2, control.Height - 2);
            var oldRegion = control.Region;
            control.Region = new Region(path);
            oldRegion?.Dispose();
        }

        private int ScaleLaunchPanelValue(int value)
        {
            var dpi = DeviceDpi > 0 ? DeviceDpi : 96;
            return Math.Max(1, (int)Math.Round(value * dpi / 96F));
        }

        private void ResetInstallStateAfterDownloadCacheClear(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return;

            GameUpdateManager.ClearPaused(path);
            if (_gameState == GameState.Paused || _gameState == GameState.Downloading)
            {
                _activeUpdate = null;
                _gameState = GameState.NotInstalled;
                RefreshGameStartButton();
            }

            _ = CheckGameStatusAsync();
        }

        private void ResetFloatMenuVisualState()
        {
            if (floatMenu == null || floatMenu.IsDisposed) return;

            floatMenu.SelectedValue = null;
            floatMenu.ExtraMouseDown = false;
            if (floatMenu.Focused) _overview.Focus();
            floatMenu.Invalidate();
        }

        private void BeginInvokeResetFloatMenuVisualState()
        {
            if (IsDisposed || !IsHandleCreated) return;

            try
            {
                BeginInvoke(ResetFloatMenuVisualState);
            }
            catch (InvalidOperationException)
            {
                // The game page may have been disposed while the drawer was closing.
            }
        }
    }
}
