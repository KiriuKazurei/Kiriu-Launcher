using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace XelLauncher.Forms
{
    internal sealed class KiriuLaunchMenuEntry
    {
        public string Text { get; }
        public bool Enabled { get; }
        public Action OnClick { get; }

        public KiriuLaunchMenuEntry(string text, bool enabled, Action onClick)
        {
            Text = text;
            Enabled = enabled;
            OnClick = onClick;
        }
    }

    /// <summary>
    /// Official circular menu toggle button embedded inside the right side of the yellow launch capsule.
    /// Switches crisply between hamburger (≡) and close (×) while the popup menu is open.
    /// </summary>
    internal sealed class KiriuCapsuleMenuButton : Control
    {
        private bool _hovered;
        private bool _pressed;
        private bool _menuOpen;

        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public bool MenuOpen
        {
            get => _menuOpen;
            set
            {
                if (_menuOpen == value) return;
                _menuOpen = value;
                Invalidate();
            }
        }

        public KiriuCapsuleMenuButton()
        {
            DoubleBuffered = true;
            Cursor = Cursors.Hand;
            SetStyle(ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint, true);
            BackColor = Color.FromArgb(36, 37, 42);
        }

        protected override void OnMouseEnter(EventArgs e) { _hovered = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hovered = false; _pressed = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { if (e.Button == MouseButtons.Left) { _pressed = true; Invalidate(); } base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { if (_pressed) { _pressed = false; Invalidate(); } base.OnMouseUp(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;

            Color fill = _pressed
                ? Color.FromArgb(24, 25, 29)
                : _menuOpen
                    ? Color.FromArgb(62, 58, 22)
                    : _hovered
                        ? Color.FromArgb(52, 54, 60)
                        : Color.FromArgb(36, 37, 42);

            using (var bg = new SolidBrush(fill))
                g.FillRectangle(bg, ClientRectangle);

            float cx = Width / 2F;
            float cy = Height / 2F;
            float stroke = Math.Max(1.8F, Width * 0.048F);
            using var pen = new Pen(Color.FromArgb(245, 246, 250), stroke)
            {
                StartCap = LineCap.Round,
                EndCap = LineCap.Round,
            };

            if (_menuOpen)
            {
                float d = Width * 0.165F;
                g.DrawLine(pen, cx - d, cy - d, cx + d, cy + d);
                g.DrawLine(pen, cx + d, cy - d, cx - d, cy + d);
            }
            else
            {
                float halfW = Width * 0.175F;
                float gap = Width * 0.125F;
                g.DrawLine(pen, cx - halfW, cy - gap, cx + halfW, cy - gap);
                g.DrawLine(pen, cx - halfW, cy, cx + halfW, cy);
                g.DrawLine(pen, cx - halfW, cy + gap, cx + halfW, cy + gap);
            }
        }
    }

    /// <summary>
    /// Official dark rounded popover card anchored directly above the launch capsule.
    /// </summary>
    internal sealed class KiriuLaunchMenuPopup : Form
    {
        private readonly List<KiriuLaunchMenuEntry> _items;
        private readonly int _rowHeight;
        private readonly int _padY;
        private int _hoverIndex = -1;

        public KiriuLaunchMenuPopup(List<KiriuLaunchMenuEntry> items, int width, int dpi)
        {
            _items = items ?? new List<KiriuLaunchMenuEntry>();
            float scale = Math.Max(1F, dpi / 96F);
            _rowHeight = Math.Max(38, (int)Math.Round(46 * scale));
            _padY = Math.Max(8, (int)Math.Round(10 * scale));
            int totalHeight = _padY * 2 + _items.Count * _rowHeight;

            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            TopMost = false;
            DoubleBuffered = true;
            BackColor = Color.FromArgb(26, 27, 31);
            Opacity = 0.94;
            Size = new Size(Math.Max(180, width), Math.Max(48, totalHeight));
            Cursor = Cursors.Hand;

            Deactivate += (s, e) => Close();
            KeyPreview = true;
            KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Escape) Close();
            };

            HandleCreated += (s, e) => ApplyRegion();
            SizeChanged += (s, e) => ApplyRegion();
        }

        protected override bool ShowWithoutActivation => false;

        private void ApplyRegion()
        {
            if (Width <= 0 || Height <= 0) return;
            using var path = KiriuSettingDialog.CreateRoundedRect(new RectangleF(0, 0, Width, Height), 12F);
            var old = Region;
            Region = new Region(path);
            old?.Dispose();
        }

        private int HitTest(Point pt)
        {
            int y = pt.Y - _padY;
            if (y < 0) return -1;
            int idx = y / _rowHeight;
            return idx >= 0 && idx < _items.Count ? idx : -1;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            int idx = HitTest(e.Location);
            if (idx != _hoverIndex)
            {
                _hoverIndex = idx;
                Cursor = (idx >= 0 && _items[idx].Enabled) ? Cursors.Hand : Cursors.Default;
                Invalidate();
            }
            base.OnMouseMove(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            if (_hoverIndex != -1)
            {
                _hoverIndex = -1;
                Invalidate();
            }
            base.OnMouseLeave(e);
        }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left)
            {
                int idx = HitTest(e.Location);
                if (idx >= 0 && _items[idx].Enabled)
                {
                    var action = _items[idx].OnClick;
                    Close();
                    action?.Invoke();
                }
            }
            base.OnMouseClick(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.FromArgb(26, 27, 31));

            for (int i = 0; i < _items.Count; i++)
            {
                var item = _items[i];
                var rowRect = new Rectangle(8, _padY + i * _rowHeight, Width - 16, _rowHeight);

                if (i == _hoverIndex && item.Enabled)
                {
                    using var hoverBrush = new SolidBrush(Color.FromArgb(46, 48, 54));
                    using var hoverPath = KiriuSettingDialog.CreateRoundedRect(new RectangleF(rowRect.X, rowRect.Y + 2, rowRect.Width, rowRect.Height - 4), 8F);
                    g.FillPath(hoverBrush, hoverPath);
                }

                var color = item.Enabled ? Color.FromArgb(240, 242, 246) : Color.FromArgb(112, 116, 124);
                using var font = new Font("Microsoft YaHei UI", 10.5F, FontStyle.Regular);
                TextRenderer.DrawText(
                    g,
                    item.Text,
                    font,
                    new Rectangle(rowRect.X + 12, rowRect.Y, rowRect.Width - 24, rowRect.Height),
                    color,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
            }

            using var border = new Pen(Color.FromArgb(62, 65, 72), 1F);
            using var borderPath = KiriuSettingDialog.CreateRoundedRect(new RectangleF(0.5F, 0.5F, Width - 1F, Height - 1F), 12F);
            g.DrawPath(border, borderPath);
        }
    }
}
