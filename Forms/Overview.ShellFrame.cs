using System;
using System.ComponentModel;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace XelLauncher.Forms
{
    public partial class Overview
    {
        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e); // Docking must finish before we read the panel bounds.
            SyncShellFrame();
        }

        private void SyncShellFrame()
        {
            if (_kiriuSidebarSpacer == null || !IsHandleCreated || Disposing || IsDisposed) return;
            if (!Visible || WindowState == FormWindowState.Minimized)
            {
                _shellFrame?.Hide();
                return;
            }

            if (panelSidebar.Width <= 0 || panelSidebar.Height <= 0 ||
                panelMain.Width <= 0 || panelMain.Height <= 0) return;

            ApplyRoundedRegion(panelSidebar, ScaleForDpi(14));
            ApplyRoundedRegion(panelMain, ScaleForDpi(14));
            _shellFrame ??= new ShellFrame(this);
            _shellFrame.Sync(PointToScreen(Point.Empty), ClientSize, ScaleForDpi(16));
        }

        // A native owned popup keeps the frame out of the launcher's modal Form list.
        // Its transparent holes pass input to the ordinary, fully opaque child HWNDs.
        private sealed class ShellFrame : NativeWindow
        {
            private const int WsPopup = unchecked((int)0x80000000);
            private const int WsExLayered = 0x80000, WsExNoActivate = 0x08000000, WsExToolWindow = 0x80;
            private const int WmMouseActivate = 0x21, MaNoActivate = 3, WmLButtonDown = 0x201;
            private const int SwpNoSize = 1, SwpNoZOrder = 4, SwpNoActivate = 16, SwpShowWindow = 64;
            private const int UlwAlpha = 2, AcSrcAlpha = 1;
            private readonly Overview _owner;
            private (Size Size, Rectangle Rail, Rectangle Main, int Radius, int Dpi) _geometry;
            private Point _origin;
            private bool _shown;

            public ShellFrame(Overview owner)
            {
                _owner = owner;
                CreateHandle(new CreateParams
                {
                    Parent = owner.Handle,
                    Style = WsPopup,
                    ExStyle = WsExLayered | WsExNoActivate | WsExToolWindow
                });
            }

            protected override void WndProc(ref Message m)
            {
                if (m.Msg == WmMouseActivate)
                {
                    m.Result = MaNoActivate;
                    return;
                }
                if (m.Msg == WmLButtonDown)
                {
                    if (_owner.Enabled)
                    {
                        _owner.Activate();
                        _owner.BeginWindowDrag();
                    }
                    return;
                }
                base.WndProc(ref m);
            }

            public void Hide()
            {
                if (_shown && Handle != IntPtr.Zero) ShowWindow(Handle, 0);
                _shown = false;
            }

            public void Sync(Point origin, Size size, int radius)
            {
                var geometry = (size, _owner.panelSidebar.Bounds, _owner.panelMain.Bounds, radius, _owner.DeviceDpi);
                if (_geometry != geometry)
                {
                    using var content = PanelRegion(_owner.panelSidebar);
                    using var main = PanelRegion(_owner.panelMain);
                    content.Union(main);
                    using var pixels = new Bitmap(size.Width, size.Height, PixelFormat.Format32bppPArgb);
                    PaintFrame(pixels, content, radius);
                    Upload(pixels, origin);
                    _geometry = geometry;
                    // Cut out the backing HWND itself. Otherwise the tint would blend
                    // with Overview.BackColor instead of the windows underneath.
                    _owner.Region = content.Clone();
                }
                if (!_shown || origin != _origin)
                {
                    if (!SetWindowPos(Handle, IntPtr.Zero, origin.X, origin.Y, 0, 0,
                        SwpNoSize | SwpNoActivate | SwpNoZOrder | SwpShowWindow))
                        throw new Win32Exception();
                    _shown = true;
                    _origin = origin;
                }
            }

            private static Region PanelRegion(Control panel)
            {
                var region = panel.Region.Clone();
                region.Translate(panel.Left, panel.Top);
                return region;
            }

            private static void PaintFrame(Bitmap pixels, Region content, int radius)
            {
                using var g = Graphics.FromImage(pixels);
                using var path = RoundedPath(pixels.Size, radius);
                using var tint = new SolidBrush(Color.FromArgb(178, KiriuShellOuterColor));
                g.Clear(Color.Transparent);
                g.ExcludeClip(content);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.FillPath(tint, path);
            }

            private void Upload(Bitmap pixels, Point origin)
            {
                // Preserve premultiplied alpha all the way to ULW_ALPHA. No WinForms
                // background paint or BufferedGraphics copy runs on this surface.
                var dc = CreateCompatibleDC(IntPtr.Zero);
                if (dc == IntPtr.Zero) throw new Win32Exception();
                try
                {
                    var bitmap = pixels.GetHbitmap(Color.FromArgb(0));
                    var previous = SelectObject(dc, bitmap);
                    try
                    {
                        if (previous == IntPtr.Zero) throw new Win32Exception();
                        var size = pixels.Size;
                        var source = Point.Empty;
                        var blend = new BlendFunction { SourceConstantAlpha = 255, AlphaFormat = AcSrcAlpha };
                        if (!UpdateLayeredWindow(Handle, IntPtr.Zero, ref origin, ref size, dc,
                            ref source, 0, ref blend, UlwAlpha)) throw new Win32Exception();
                    }
                    finally
                    {
                        if (previous != IntPtr.Zero) SelectObject(dc, previous);
                        DeleteObject(bitmap);
                    }
                }
                finally { DeleteDC(dc); }
            }

            [StructLayout(LayoutKind.Sequential)]
            private struct BlendFunction
            {
                public byte BlendOp, BlendFlags, SourceConstantAlpha, AlphaFormat;
            }

            [DllImport("user32.dll", SetLastError = true)]
            private static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr dst, ref Point origin,
                ref Size size, IntPtr src, ref Point source, uint key, ref BlendFunction blend, int flags);
            [DllImport("user32.dll", SetLastError = true)]
            private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int cx, int cy, int flags);
            [DllImport("user32.dll")]
            private static extern bool ShowWindow(IntPtr hwnd, int command);
            [DllImport("gdi32.dll", SetLastError = true)]
            private static extern IntPtr CreateCompatibleDC(IntPtr dc);
            [DllImport("gdi32.dll", SetLastError = true)]
            private static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
            [DllImport("gdi32.dll")]
            private static extern bool DeleteObject(IntPtr obj);
            [DllImport("gdi32.dll")]
            private static extern bool DeleteDC(IntPtr dc);
        }
    }
}
