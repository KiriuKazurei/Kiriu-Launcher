using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using XelLauncher.Helpers;

namespace XelLauncher.Forms
{
    public partial class Overview
    {
        private static readonly Color KiriuShellOuterColor = Color.FromArgb(35, 36, 40);
        private static readonly Color KiriuSidebarSurfaceColor = Color.FromArgb(20, 21, 24);
        private static readonly Color KiriuCanvasBackColor = Color.FromArgb(12, 13, 16);
        private readonly System.Collections.Generic.Dictionary<Control, (Size Size, int Radius)> _roundedRegionCache = new();
        private Panel _kiriuSidebarSpacer;
        private Panel _kiriuBrandHeader;
        private KiriuWindowButtonsBar _kiriuWindowButtons;
        private bool _startupLogged;
        private ShellFrame _shellFrame;

        [DllImport("user32.dll")]
        private static extern bool ReleaseCapture();

        [DllImport("user32.dll")]
        private static extern IntPtr SendMessage(IntPtr hWnd, int msg, int wParam, int lParam);

        private const int WmNcLButtonDown = 0xA1;
        private const int HtCaption = 0x2;
        private const int WmEraseBkgnd = 0x0014;
        private const int WmActivateApp = 0x001C;
        private const int WmNcPaint = 0x0085;
        private const int WmNcActivate = 0x0086;
        private const int WmNcUahDrawCaption = 0x00AE;
        private const int WmNcUahDrawFrame = 0x00AF;
        private const int WsClipChildren = 0x02000000;
        private const int WsCaption = 0x00C00000;
        private const int WsThickFrame = 0x00040000;
        private const int WmNcCalcSize = 0x0083;

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.Style = (cp.Style & ~(WsCaption | WsThickFrame)) | WsClipChildren;
                return cp;
            }
        }

        protected override void WndProc(ref Message m)
        {
            switch (m.Msg)
            {
                case WmNcCalcSize:
                    // Both RECT and NCCALCSIZE_PARAMS already describe the full window.
                    m.Result = IntPtr.Zero;
                    return;
                case WmActivateApp:
                    // Bypass AntdUI.Window.InvalidateNonclient() and its SWP_FRAMECHANGED.
                    DefWndProc(ref m);
                    return;
                case WmNcActivate:
                    // Preserve activation while suppressing the native frame repaint.
                    m.LParam = new IntPtr(-1);
                    DefWndProc(ref m);
                    return;
                case WmNcPaint:
                case WmNcUahDrawCaption:
                case WmNcUahDrawFrame:
                    m.Result = IntPtr.Zero;
                    return;
                case WmEraseBkgnd:
                    m.Result = (IntPtr)1;
                    return;
            }
            base.WndProc(ref m);
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            if (!_startupLogged)
            {
                _startupLogged = true;
                LogHelper.Log($"Kiriu Launcher startup ready in {Program.StartupStopwatch.ElapsedMilliseconds} ms");
            }
        }

        internal void BeginWindowDrag()
        {
            if (IsDisposed || !IsHandleCreated) return;
            ReleaseCapture();
            SendMessage(Handle, WmNcLButtonDown, HtCaption, 0);
        }

        private void InitializeKiriuShell()
        {
            FormBorderStyle = FormBorderStyle.None;
            DoubleBuffered = true;
            SetStyle(ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint, true);

            // Hide legacy top window bar and sidebar dividers to match official full-bleed layout.
            windowBar.Visible = false;
            windowBar.Height = 0;
            dividerSidebar.Visible = false;
            dividerSidebarV.Visible = false;
            sidebarBottomPad.Height = ScaleForDpi(6);

            Text = "Kiriu Launcher";
            windowBar.Text = "Kiriu Launcher";
            BackColor = KiriuShellOuterColor;
            BorderColor = KiriuShellOuterColor;
            Padding = new Padding(ScaleForDpi(10));
            // Exact 16:9 main canvas (1184 x 666) + 74 sidebar + 10 spacer + 20 outer padding
            // prevents horizontal cropping of 16:9 official covers (keeping the top-left logo inset).
            ClientSize = new Size(ScaleForDpi(1288), ScaleForDpi(686));

            // Sidebar container (official narrow dark rounded rail)
            panelSidebar.Width = ScaleForDpi(74);
            SetSurfaceColor(panelSidebar, KiriuSidebarSurfaceColor);
            SetSurfaceColor(panelSidebarItems, KiriuSidebarSurfaceColor);
            SetSurfaceColor(sidebarBottomPad, KiriuSidebarSurfaceColor);

            // Brand logo header at top of sidebar
            _kiriuBrandHeader = new Panel
            {
                Dock = DockStyle.Top,
                Height = ScaleForDpi(68),
                BackColor = KiriuSidebarSurfaceColor,
                Cursor = Cursors.SizeAll,
            };
            EnableDoubleBuffer(_kiriuBrandHeader);
            _kiriuBrandHeader.Paint += KiriuBrandHeader_Paint;
            _kiriuBrandHeader.MouseDown += (s, e) =>
            {
                if (e.Button == MouseButtons.Left) BeginWindowDrag();
            };
            panelSidebar.Controls.Add(_kiriuBrandHeader);

            // Bottom "more / game manager" four-square button
            btnSidebarManage.Height = ScaleForDpi(54);
            btnSidebarManage.BackColor = KiriuSidebarSurfaceColor;
            btnSidebarManage.ForeColor = Color.FromArgb(228, 230, 235);

            // Spacer between left rail and right main canvas
            _kiriuSidebarSpacer = new Panel
            {
                Dock = DockStyle.Left,
                Width = ScaleForDpi(10),
                BackColor = KiriuShellOuterColor,
            };
            _kiriuSidebarSpacer.MouseDown += (s, e) =>
            {
                if (e.Button == MouseButtons.Left) BeginWindowDrag();
            };
            Controls.Add(_kiriuSidebarSpacer);
            Controls.SetChildIndex(_kiriuSidebarSpacer, Controls.GetChildIndex(panelSidebar));

            // Drag window from outer shell padding or empty sidebar space
            MouseDown += (s, e) =>
            {
                if (e.Button == MouseButtons.Left) BeginWindowDrag();
            };
            panelSidebarItems.MouseDown += (s, e) =>
            {
                if (e.Button == MouseButtons.Left) BeginWindowDrag();
            };

            // Keep the docked spacer for layout. Only the layered frame paints the gap.
            panelMain.SizeChanged += (s, e) => PositionKiriuWindowButtons();
            HandleCreated += (s, e) =>
            {
                SyncShellFrame();
                PositionKiriuWindowButtons();
            };
            HandleDestroyed += (s, e) =>
            {
                var frame = _shellFrame;
                _shellFrame = null;
                if (frame != null && frame.Handle != IntPtr.Zero) frame.DestroyHandle();
            };

            SizeChanged += (s, e) => SyncShellFrame();
            LocationChanged += (s, e) => SyncShellFrame();
            VisibleChanged += (s, e) => SyncShellFrame();
            DpiChanged += (s, e) => SyncShellFrame();

            // Floating top-right controls: Settings, Minimize, Close (matching official launcher)
            _kiriuWindowButtons = new KiriuWindowButtonsBar();
            _kiriuWindowButtons.SettingsClicked += (s, e) => btn_setting_Click(s, e);
            _kiriuWindowButtons.MinimizeClicked += (s, e) => WindowState = FormWindowState.Minimized;
            _kiriuWindowButtons.CloseClicked += (s, e) => Close();

            AttachKiriuWindowControls(panelMain);
        }

        private void KiriuBrandHeader_Paint(object sender, PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;

            var logo = Properties.Resources.logo;
            if (logo == null) return;

            int size = ScaleForDpi(42);
            int x = (_kiriuBrandHeader.Width - size) / 2;
            int y = (_kiriuBrandHeader.Height - size) / 2 + ScaleForDpi(2);
            g.DrawImage(logo, new Rectangle(x, y, size, size));
        }

        internal void AttachKiriuWindowControls(Control host)
        {
            if (_kiriuWindowButtons == null || _kiriuWindowButtons.IsDisposed) return;
            var target = (host != null && !host.IsDisposed) ? host : panelMain;
            if (target == null || target.IsDisposed) return;

            if (_kiriuWindowButtons.Parent != target)
            {
                _kiriuWindowButtons.Parent?.Controls.Remove(_kiriuWindowButtons);
                target.Controls.Add(_kiriuWindowButtons);
            }
            _kiriuWindowButtons.BringToFront();
            PositionKiriuWindowButtons();
        }

        internal void PositionKiriuWindowButtons()
        {
            if (_kiriuWindowButtons == null || _kiriuWindowButtons.IsDisposed) return;
            var parent = _kiriuWindowButtons.Parent;
            if (parent == null || parent.IsDisposed) return;

            int btnSize = ScaleForDpi(38);
            int gap = ScaleForDpi(12);
            int totalWidth = btnSize * 3 + gap * 2;
            _kiriuWindowButtons.Size = new Size(totalWidth, btnSize);

            int rightMargin = ScaleForDpi(20);
            int topMargin = ScaleForDpi(18);
            _kiriuWindowButtons.Location = new Point(
                Math.Max(0, parent.ClientSize.Width - totalWidth - rightMargin),
                topMargin);
            _kiriuWindowButtons.BringToFront();
        }

        internal void ApplyLiveDisplayOption(bool hideToolSidebar, bool showGameData)
        {
            _currentGamePage?.ApplyToolSidebarVisibility(hideToolSidebar);
            _currentGamePage?.ApplyGameDataVisibility(showGameData);
        }

        internal void SetThemeModeFromSettings(bool targetDark)
        {
            btn_mode.Toggle = targetDark;
            btn_mode.SetDarkIcon(targetDark);
            var cfg = ConfigHelper.Load();
            cfg.ThemeMode = targetDark ? "dark" : "light";
            ConfigHelper.Save(cfg);
            ApplyThemeModeImmediate(targetDark);
            updateBadge.Invalidate();
        }

        internal void SetLanguageFromSettings(string lang)
        {
            if (string.IsNullOrWhiteSpace(lang)) return;
            AntdUI.Localization.Provider ??= new Localizer();
            AntdUI.Localization.SetLanguage(lang);

            var cfg = ConfigHelper.Load();
            cfg.Language = lang;
            ConfigHelper.Save(cfg);

            RebuildSidebar();
            if (_currentGame != null)
                SelectGame(_currentGame, true);
        }

        internal void OpenHelpFromSettings()
        {
            BrowserLauncher.Open(
                AntdUI.Localization.CurrentLanguage.StartsWith("en", StringComparison.OrdinalIgnoreCase)
                    ? "https://github.com/lTinchl/Xel-Launcher/blob/master/docs/wiki.en-US.md"
                    : "https://github.com/lTinchl/Xel-Launcher/blob/master/docs/wiki.zh-CN.md");
        }

        internal void OpenGithubFromSettings()
        {
            BrowserLauncher.Open("https://github.com/KiriuKazurei/Kiriu-Launcher");
        }

        internal void OpenBilibiliFromSettings()
        {
            BrowserLauncher.Open("https://www.bilibili.com/video/BV1FD9MBfED5");
        }

        private void ApplyRoundedRegion(Control control, int radius)
        {
            if (control == null || control.IsDisposed || control.Width <= 0 || control.Height <= 0) return;
            var current = (control.Size, radius);
            if (control.Region != null && _roundedRegionCache.TryGetValue(control, out var cached) && cached == current)
                return;
            _roundedRegionCache[control] = current;

            using var path = RoundedPath(control.Size, radius);
            control.Region = new Region(path);
        }

        private static GraphicsPath RoundedPath(Size size, int radius)
        {
            int d = Math.Min(radius * 2, Math.Min(size.Width, size.Height));
            var path = new GraphicsPath();
            path.AddArc(0, 0, d, d, 180, 90);
            path.AddArc(size.Width - d, 0, d, d, 270, 90);
            path.AddArc(size.Width - d, size.Height - d, d, d, 0, 90);
            path.AddArc(0, size.Height - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }
    }

    /// <summary>
    /// Official-style top-right floating circular buttons: Settings, Minimize, Close.
    /// </summary>
    internal sealed class KiriuWindowButtonsBar : Control
    {
        public event EventHandler SettingsClicked;
        public event EventHandler MinimizeClicked;
        public event EventHandler CloseClicked;

        private int _hoverIndex = -1;
        private int _pressedIndex = -1;

        public KiriuWindowButtonsBar()
        {
            DoubleBuffered = true;
            SetStyle(ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.SupportsTransparentBackColor |
                     ControlStyles.UserPaint, true);
            BackColor = Color.Transparent;
            Cursor = Cursors.Hand;
        }

        private Rectangle[] GetButtonRects()
        {
            int size = Math.Min(Height, (Width - 8) / 3);
            if (size <= 0) size = 32;
            int gap = Math.Max(4, (Width - size * 3) / 2);
            int y = (Height - size) / 2;
            return new[]
            {
                new Rectangle(0, y, size, size),
                new Rectangle(size + gap, y, size, size),
                new Rectangle((size + gap) * 2, y, size, size),
            };
        }

        private int HitTest(Point pt)
        {
            var rects = GetButtonRects();
            for (int i = 0; i < rects.Length; i++)
            {
                if (rects[i].Contains(pt)) return i;
            }
            return -1;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            int idx = HitTest(e.Location);
            if (idx != _hoverIndex)
            {
                _hoverIndex = idx;
                Invalidate();
            }
            base.OnMouseMove(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            if (_hoverIndex != -1 || _pressedIndex != -1)
            {
                _hoverIndex = -1;
                _pressedIndex = -1;
                Invalidate();
            }
            base.OnMouseLeave(e);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left)
            {
                _pressedIndex = HitTest(e.Location);
                Invalidate();
            }
            base.OnMouseDown(e);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left)
            {
                int idx = HitTest(e.Location);
                bool fire = idx >= 0 && idx == _pressedIndex;
                _pressedIndex = -1;
                Invalidate();

                if (fire)
                {
                    if (idx == 0) SettingsClicked?.Invoke(this, EventArgs.Empty);
                    else if (idx == 1) MinimizeClicked?.Invoke(this, EventArgs.Empty);
                    else if (idx == 2) CloseClicked?.Invoke(this, EventArgs.Empty);
                }
            }
            base.OnMouseUp(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var rects = GetButtonRects();

            for (int i = 0; i < rects.Length; i++)
            {
                var r = new RectangleF(rects[i].X + 0.5F, rects[i].Y + 0.5F, rects[i].Width - 1F, rects[i].Height - 1F);
                bool hovered = _hoverIndex == i;
                bool pressed = _pressedIndex == i;

                Color fill = pressed
                    ? Color.FromArgb(230, 48, 50, 56)
                    : hovered
                        ? (i == 2 ? Color.FromArgb(228, 204, 48, 56) : Color.FromArgb(222, 44, 46, 52))
                        : Color.FromArgb(196, 20, 21, 24);

                using (var bg = new SolidBrush(fill))
                    g.FillEllipse(bg, r);

                using (var border = new Pen(Color.FromArgb(hovered ? 48 : 22, 255, 255, 255), 1F))
                    g.DrawEllipse(border, r);

                DrawGlyph(g, r, i);
            }
        }

        private static void DrawGlyph(Graphics g, RectangleF r, int index)
        {
            float cx = r.X + r.Width / 2F;
            float cy = r.Y + r.Height / 2F;
            var glyphColor = Color.FromArgb(242, 244, 248);

            if (index == 0)
            {
                KiriuVectorGlyphs.DrawGear(g, cx, cy, r.Width * 0.255F, glyphColor);
            }
            else if (index == 1)
            {
                float halfW = r.Width * 0.175F;
                using var pen = new Pen(glyphColor, Math.Max(1.8F, r.Width * 0.052F))
                {
                    StartCap = LineCap.Round,
                    EndCap = LineCap.Round,
                };
                g.DrawLine(pen, cx - halfW, cy, cx + halfW, cy);
            }
            else
            {
                float d = r.Width * 0.155F;
                using var pen = new Pen(glyphColor, Math.Max(1.8F, r.Width * 0.052F))
                {
                    StartCap = LineCap.Round,
                    EndCap = LineCap.Round,
                };
                g.DrawLine(pen, cx - d, cy - d, cx + d, cy + d);
                g.DrawLine(pen, cx + d, cy - d, cx - d, cy + d);
            }
        }
    }

    /// <summary>
    /// Shared precision vector glyph renderer matching Hypergryph official Qt launcher icons.
    /// </summary>
    internal static class KiriuVectorGlyphs
    {
        public static void DrawGear(Graphics g, float cx, float cy, float outerRadius, Color color)
        {
            const int teeth = 8;
            float rootRadius = outerRadius * 0.76F;
            float holeRadius = outerRadius * 0.36F;
            double step = Math.PI * 2.0 / teeth;

            var pts = new PointF[teeth * 4];
            for (int i = 0; i < teeth; i++)
            {
                double baseAngle = i * step - Math.PI / 2.0;
                double a0 = baseAngle - step * 0.28;
                double a1 = baseAngle - step * 0.15;
                double a2 = baseAngle + step * 0.15;
                double a3 = baseAngle + step * 0.28;

                pts[i * 4 + 0] = new PointF(cx + (float)(Math.Cos(a0) * rootRadius), cy + (float)(Math.Sin(a0) * rootRadius));
                pts[i * 4 + 1] = new PointF(cx + (float)(Math.Cos(a1) * outerRadius), cy + (float)(Math.Sin(a1) * outerRadius));
                pts[i * 4 + 2] = new PointF(cx + (float)(Math.Cos(a2) * outerRadius), cy + (float)(Math.Sin(a2) * outerRadius));
                pts[i * 4 + 3] = new PointF(cx + (float)(Math.Cos(a3) * rootRadius), cy + (float)(Math.Sin(a3) * rootRadius));
            }

            using var path = new GraphicsPath { FillMode = FillMode.Alternate };
            path.AddPolygon(pts);
            path.AddEllipse(cx - holeRadius, cy - holeRadius, holeRadius * 2F, holeRadius * 2F);

            var prevMode = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using var brush = new SolidBrush(color);
            g.FillPath(brush, path);
            g.SmoothingMode = prevMode;
        }
    }
}
