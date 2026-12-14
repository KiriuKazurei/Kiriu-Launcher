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
        private GameEntry _game;
        private readonly Overview _overview;
        private int _channelSwitchVersion;
        private int _maintenanceVersion;
        private string _maintenanceRootPath;
        private bool _hasVerifiedMaintenanceState;
        private bool _maintenanceCheckInFlight;

        private AntdUI.Button btnArknightsWiki;
        private AntdUI.Button btnAccountManage;
        private AntdUI.Select accountSelect;
        private AntdUI.Button btnPreload;
        private AntdUI.Button GameStart;
        private AntdUI.Dropdown floatMenu;
        private AntdUI.Panel panelLaunch;

        private AntdUI.FormFloatButton? _floatBtn;
        private bool _floatExpanded = false;
        private AntdUI.Panel _toolSidebar;
        private AntdUI.TooltipComponent _leftTooltip;
        private AntdUI.TooltipComponent _topTooltip;
        private AntdUI.TooltipComponent _bottomTooltip;
        private CoverPictureBox _coverPictureBox;
        private GameInfoBadgeControl _gameInfoBadge;
        private NoticeCarouselPanel _noticePanel;
        private Image _coverImage;
        private string _coverTransitionKey = "";
        private string _coverTransitionSignature = "";
        private bool _coverAccentPaletteValid;
        private (Color Primary, Color PrimaryHover, Color PrimaryActive, Color Muted, Color MutedHover, Color MutedActive, Color Danger, Color DangerHover, Color Text) _coverAccentPalette;
        private readonly CancellationTokenSource _coverCts = new();
        private CancellationTokenSource _channelStatusCts;
        private const int SwitchAnimationDurationMs = 360;
        private const int SwitchAnimationMinFrameIntervalMs = 7;
        private const int CoverFadeDurationMs = 420;
        private const int CoverFadeMinFrameIntervalMs = 7;
        private System.Windows.Forms.Timer _coverFadeTimer;
        private Stopwatch _coverFadeWatch;
        private bool _coverFadeActive;
        private bool _switchAnimationActive = false;
        private float _switchAnimationProgress = 0F;
        private int _switchAnimationVersion = 0;
        private Point _launchPanelHome;
        private Rectangle _noticePanelHome;
        private Point _toolSidebarHome;

        private bool _accountExpanded = false;
        private readonly List<AntdUI.Avatar> _subBtns = new();

        private EndfieldService _service;
        private bool SupportsGameManagement =>
            GameChannelCatalog.Get(_game.IconName)?.SupportsGameManagement == true;
        private enum GameState { Unknown, NotInstalled, HasUpdate, HasPreload, Ready, Downloading, Paused, Repairing }
        private GameState _gameState = GameState.Unknown;
        private ActiveGameUpdate _activeUpdate;
        private string _repairingPath;
        private bool _preloadRunning;
        private bool _preloadCompleted;

        public GamePage(GameEntry game, Overview overview, Image initialCoverImage = null, string initialCoverPath = null)
        {
            _game = game;
            _overview = overview;
            Dock = DockStyle.Fill;
            Margin = Padding.Empty;
            Padding = Padding.Empty;
            BackColor = Color.FromArgb(12, 13, 16);
            DoubleBuffered = true;
            SetStyle(ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.ResizeRedraw |
                     ControlStyles.UserPaint, true);

            BuildLaunchPanel();
            BuildCoverImage(initialCoverImage, initialCoverPath);
            BuildGameDataPanel();
            InitializeGameRunningMonitor();

            LoadAccountSelect();
            UpdateAccountControlsVisibility();

            // Apply cached game status before network check
            ApplyCachedGameStatus();

            _ = CheckGameStatusAsync();
        }

        internal bool CanSwitchInPlaceTo(GameEntry target)
        {
            if (target == null || _game == null || IsDisposed) return false;
            var currentChannel = GameChannelCatalog.Get(_game.IconName);
            var targetChannel = GameChannelCatalog.Get(target.IconName);
            if (currentChannel == null || targetChannel == null) return false;

            // Arknights Official <-> Bilibili share the exact same cover, notices, and toolbars;
            // switch in place without recreating any UI controls or repainting the background.
            return currentChannel.Family == GameFamily.Arknights &&
                   targetChannel.Family == GameFamily.Arknights &&
                   currentChannel.SupportsGameManagement == targetChannel.SupportsGameManagement;
        }

        internal void SwitchGameEntryInPlace(GameEntry newGame)
        {
            if (newGame == null || IsDisposed) return;

            var previousGame = _game;
            var cfg = ConfigHelper.Load();
            string previousPath = ResolveConfiguredPath(cfg, previousGame);
            string nextPath = ResolveConfiguredPath(cfg, newGame);
            string previousLaunchDirectory = GetExpectedGameLaunchDirectory(previousGame?.IconName, previousPath);
            string nextLaunchDirectory = GetExpectedGameLaunchDirectory(newGame.IconName, nextPath);

            bool reuseMaintenance = CanReuseSharedMaintenanceState(previousGame, newGame, previousPath, nextPath);

            _game = newGame;
            if (!string.IsNullOrEmpty(nextPath))
                _game.RootPath = nextPath;

            Interlocked.Increment(ref _channelSwitchVersion);

            if (!reuseMaintenance)
            {
                Interlocked.Increment(ref _maintenanceVersion);
                CancelCurrentChannelStatusCheck();
                _maintenanceCheckInFlight = false;
                _hasVerifiedMaintenanceState = false;
                _maintenanceRootPath = nextPath;

                _activeUpdate = null;
                _repairingPath = null;
                _preloadRunning = false;
                _preloadCompleted = false;
                _gameState = GameState.Unknown;
                ApplyCachedGameStatus();
            }

            // Refresh only channel-bound UI state: target badge, accounts, dashboard role, and launch target.
            RefreshGameInfoBadge();
            RefreshChannelAccountControls();
            RefreshChannelDataPanel();

            bool launchDirectoryChanged = !SharedRootManager.PathsEqual(previousLaunchDirectory, nextLaunchDirectory);
            if (launchDirectoryChanged)
                _isGameRunning = false;

            RefreshGameStartButton();
            _ = UpdateGameRunningStateAsync();

            if (!reuseMaintenance)
                _ = CheckGameStatusAsync(skipVisualMediaRefresh: true);
        }

        private static string ResolveConfiguredPath(AppConfig cfg, GameEntry game)
        {
            if (game == null) return "";
            var entry = cfg?.Games?.Find(g => string.Equals(g.IconName, game.IconName, StringComparison.OrdinalIgnoreCase));
            return entry?.RootPath ?? game.RootPath ?? "";
        }

        private bool CanReuseSharedMaintenanceState(
            GameEntry previousGame,
            GameEntry newGame,
            string previousPath,
            string nextPath)
        {
            if (previousGame == null || newGame == null) return false;

            var prevChannel = GameChannelCatalog.Get(previousGame.IconName);
            var nextChannel = GameChannelCatalog.Get(newGame.IconName);
            if (prevChannel == null || nextChannel == null) return false;
            if (!prevChannel.SupportsGameManagement || !nextChannel.SupportsGameManagement) return false;
            if (string.IsNullOrWhiteSpace(prevChannel.ClientCompatibilityGroup) ||
                !string.Equals(prevChannel.ClientCompatibilityGroup, nextChannel.ClientCompatibilityGroup, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            if (string.IsNullOrWhiteSpace(previousPath) ||
                string.IsNullOrWhiteSpace(nextPath) ||
                !SharedRootManager.PathsEqual(previousPath, nextPath))
            {
                return false;
            }

            bool hasActiveOrVerifiedState =
                _hasVerifiedMaintenanceState ||
                _maintenanceCheckInFlight ||
                _activeUpdate != null ||
                !string.IsNullOrEmpty(_repairingPath) ||
                _preloadRunning;
            if (!hasActiveOrVerifiedState) return false;

            return string.IsNullOrWhiteSpace(_maintenanceRootPath) ||
                   SharedRootManager.PathsEqual(_maintenanceRootPath, nextPath);
        }

        private bool IsCurrentMaintenanceCheck(int maintenanceVersion, CancellationToken token)
        {
            return !token.IsCancellationRequested &&
                   !IsDisposed &&
                   !Disposing &&
                   Volatile.Read(ref _maintenanceVersion) == maintenanceVersion;
        }

        private CancellationTokenSource BeginChannelStatusCts()
        {
            CancellationTokenSource next;
            try
            {
                next = CancellationTokenSource.CreateLinkedTokenSource(_coverCts.Token);
            }
            catch (ObjectDisposedException)
            {
                next = new CancellationTokenSource();
                next.Cancel();
            }

            var previous = Interlocked.Exchange(ref _channelStatusCts, next);
            if (previous != null)
            {
                try { previous.Cancel(); } catch (ObjectDisposedException) { }
            }

            return next;
        }

        private void CancelCurrentChannelStatusCheck()
        {
            var current = Interlocked.Exchange(ref _channelStatusCts, null);
            if (current != null)
            {
                try { current.Cancel(); } catch (ObjectDisposedException) { }
            }
        }

        private void ReleaseChannelStatusCts(CancellationTokenSource cts)
        {
            if (cts == null) return;
            Interlocked.CompareExchange(ref _channelStatusCts, null, cts);
            try { cts.Dispose(); } catch { }
        }

        private bool IsCurrentChannelCheck(int switchVersion, CancellationToken token)
        {
            return !token.IsCancellationRequested &&
                   !IsDisposed &&
                   !Disposing &&
                   Volatile.Read(ref _channelSwitchVersion) == switchVersion;
        }

        internal Control GetServerPayloadNotificationHost()
        {
            if (_coverPictureBox != null && !_coverPictureBox.IsDisposed)
                return _coverPictureBox;

            return this;
        }

        private void ApplyCachedGameStatus()
        {
            if (!SupportsGameManagement) return;
            try
            {
                var cfg = ConfigHelper.Load();
                var entry = cfg.Games.Find(g => g.IconName == _game.IconName);
                var path = entry?.RootPath ?? _game.RootPath;
                if (!string.IsNullOrEmpty(path))
                {
                    var activeUpdate = GameUpdateManager.Find(path);
                    if (activeUpdate != null)
                    {
                        _activeUpdate = activeUpdate;
                        _gameState = activeUpdate.IsCancellationRequested ? GameState.Paused : GameState.Downloading;
                        if (IsHandleCreated)
                            RefreshGameStartButton();
                        else
                            HandleCreated += (s, e) => RefreshGameStartButton();
                        return;
                    }

                    if (GameUpdateManager.IsPaused(path))
                    {
                        _gameState = GameState.Paused;
                        if (IsHandleCreated)
                            RefreshGameStartButton();
                        else
                            HandleCreated += (s, e) => RefreshGameStartButton();
                        return;
                    }
                }

                if (ConfigHelper.TryGetSharedGameStatusCache(cfg, _game.IconName, path, out var cached))
                {
                    var hasUpdate = cached.HasUpdate;
                    var hasPreload = !hasUpdate && cached.HasPreload;
                    _preloadCompleted = hasPreload &&
                                        IsPreloadCompletedForPath(cfg.GameStatusCache.Values, path,
                                            cached.PreloadVersion);
                    _gameState = !cached.IsInstalled ? GameState.NotInstalled
                               : hasUpdate           ? GameState.HasUpdate
                               : hasPreload          ? GameState.HasPreload
                                                     : GameState.Ready;

                    if (IsHandleCreated)
                        RefreshGameStartButton();
                    else
                        HandleCreated += (s, e) => RefreshGameStartButton();
                }
            }
            catch { }
        }

        private static bool IsSameInstallPath(string a, string b)
        {
            if (string.IsNullOrWhiteSpace(a) || string.IsNullOrWhiteSpace(b)) return false;
            try
            {
                var left = Path.GetFullPath(a).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                var right = Path.GetFullPath(b).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                return string.Equals(left, right, StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                return false;
            }
        }

        private static bool IsPreloadCompletedForPath(
            IEnumerable<CachedGameStatus> cachedStatuses,
            string installPath,
            string preloadVersion)
        {
            if (string.IsNullOrWhiteSpace(preloadVersion)) return false;

            return cachedStatuses.Any(cached =>
                cached.PreloadCompleted &&
                string.Equals(cached.PreloadVersion ?? "", preloadVersion, StringComparison.OrdinalIgnoreCase) &&
                IsSameInstallPath(cached.InstallPath, installPath));
        }


    }


}
