using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace XelLauncher.Forms
{
    internal sealed class GameLaunchButton : AntdUI.Button
    {
        private static readonly Color OfficialYellow = Color.FromArgb(255, 234, 0);
        private static readonly Color OfficialYellowHover = Color.FromArgb(255, 242, 64);
        private static readonly Color OfficialYellowPressed = Color.FromArgb(232, 212, 0);
        private static readonly Color OfficialDarkInk = Color.FromArgb(20, 21, 24);

        private bool _runningAppearance;
        private bool _hovered;
        private bool _pressed;

        public void SetRunningAppearance(bool running)
        {
            if (_runningAppearance == running) return;
            _runningAppearance = running;
            Invalidate();
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            _hovered = true;
            Invalidate();
            base.OnMouseEnter(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            _hovered = false;
            _pressed = false;
            Invalidate();
            base.OnMouseLeave(e);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left)
            {
                _pressed = true;
                Invalidate();
            }
            base.OnMouseDown(e);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (_pressed)
            {
                _pressed = false;
                Invalidate();
            }
            base.OnMouseUp(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;

            var rect = new RectangleF(0.5F, 0.5F, Width - 1F, Height - 1F);
            if (rect.Width <= 0 || rect.Height <= 0)
                return;

            float diameter = Math.Min(rect.Height, rect.Width);

            using var outline = new GraphicsPath();
            outline.AddArc(rect.Left, rect.Top, diameter, diameter, 90, 180);
            outline.AddArc(rect.Right - diameter, rect.Top, diameter, diameter, 270, 180);
            outline.CloseFigure();

            Color fillColor = _runningAppearance
                ? Color.FromArgb(148, 150, 156)
                : !Enabled
                    ? Color.FromArgb(186, 176, 86)
                    : _pressed
                        ? OfficialYellowPressed
                        : _hovered
                            ? OfficialYellowHover
                            : OfficialYellow;

            using (var fill = new SolidBrush(fillColor))
                g.FillPath(fill, outline);

            // Draw smooth anti-aliased dark circular housing on the right side of the capsule
            // so the embedded menu button sits inside a crisp circle with zero square corners or jagged Region edges.
            float menuDiameter = Math.Max(32F, Height - 14F);
            float menuInset = (Height - menuDiameter) / 2F;
            var menuCircle = new RectangleF(Width - menuDiameter - menuInset, menuInset, menuDiameter, menuDiameter);
            using (var circleBg = new SolidBrush(Color.FromArgb(36, 37, 42)))
                g.FillEllipse(circleBg, menuCircle);

            // Reserve right area for the embedded circular menu button
            float rightReserve = menuDiameter + menuInset * 2F;
            float contentLeft = Math.Max(14F, Padding.Left);
            float contentWidth = Math.Max(20F, Width - contentLeft - rightReserve);

            var textStr = Text ?? string.Empty;
            var textSize = TextRenderer.MeasureText(
                textStr,
                Font,
                new Size((int)Math.Ceiling(contentWidth), Height),
                TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);

            bool drawPlayGlyph = !_runningAppearance && !Loading;
            float iconDiameter = Math.Max(16F, Height * 0.36F);
            float iconGap = drawPlayGlyph ? Math.Max(8F, Height * 0.16F) : 0F;
            float totalContentWidth = (drawPlayGlyph ? iconDiameter + iconGap : 0F) + textSize.Width;

            float startX = contentLeft + Math.Max(0F, (contentWidth - totalContentWidth) / 2F);
            float cy = Height / 2F;

            if (drawPlayGlyph)
            {
                float ix = startX;
                float iy = cy - iconDiameter / 2F;
                using var circlePen = new Pen(OfficialDarkInk, Math.Max(1.7F, iconDiameter * 0.095F));
                g.DrawEllipse(circlePen, ix, iy, iconDiameter, iconDiameter);

                // Centered crisp play triangle inside the ring
                float triW = iconDiameter * 0.34F;
                float triH = iconDiameter * 0.42F;
                float tx = ix + iconDiameter * 0.40F;
                var tri = new[]
                {
                    new PointF(tx, cy - triH / 2F),
                    new PointF(tx + triW, cy),
                    new PointF(tx, cy + triH / 2F),
                };
                using var triBrush = new SolidBrush(OfficialDarkInk);
                g.FillPolygon(triBrush, tri);

                startX += iconDiameter + iconGap;
            }

            var textRect = new Rectangle(
                (int)Math.Round(startX),
                0,
                (int)Math.Ceiling(Math.Max(16F, contentLeft + contentWidth - startX + 4F)),
                Height);

            TextRenderer.DrawText(
                g,
                textStr,
                Font,
                textRect,
                _runningAppearance ? Color.FromArgb(32, 34, 38) : OfficialDarkInk,
                TextFormatFlags.Left |
                TextFormatFlags.VerticalCenter |
                TextFormatFlags.SingleLine |
                TextFormatFlags.EndEllipsis |
                TextFormatFlags.NoPrefix);
        }
    }
}
