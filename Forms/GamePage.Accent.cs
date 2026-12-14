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
        public void UpdateLaunchPanelColor()
        {
            panelLaunch.BackExtend = "";
            panelLaunch.Back = Color.Transparent;
            panelLaunch.BackColor = Color.Transparent;

            if (_toolSidebar != null)
            {
                _toolSidebar.Back = Color.FromArgb(165, 18, 19, 22);
                _toolSidebar.BorderColor = Color.FromArgb(24, 255, 255, 255);
            }

            ApplyCoverAccentToLaunchControls();
            if (_gameDataPanel != null && !_gameDataPanel.IsDisposed)
                _gameDataPanel.AccentColor = GetCoverAccentPalette().PrimaryHover;
            if (_gameInfoBadge != null && !_gameInfoBadge.IsDisposed)
                _gameInfoBadge.AccentColor = GetCoverAccentPalette().PrimaryHover;
        }

        private static readonly Color OfficialLaunchYellow = Color.FromArgb(245, 232, 22);
        private static readonly Color OfficialLaunchYellowHover = Color.FromArgb(255, 241, 48);
        private static readonly Color OfficialLaunchYellowActive = Color.FromArgb(224, 210, 14);
        private static readonly Color OfficialLaunchTextDark = Color.FromArgb(20, 21, 24);
        private static readonly Color OfficialDarkCircle = Color.FromArgb(35, 36, 40);
        private static readonly Color OfficialDarkCircleHover = Color.FromArgb(52, 54, 60);
        private static readonly Color OfficialDarkCircleActive = Color.FromArgb(24, 25, 29);

        private void ApplyCoverAccentToLaunchControls()
        {
            var palette = GetCoverAccentPalette();

            // Official Hypergryph signature bright yellow launch capsule with embedded dark circular menu button
            GameStart.BackExtend = "";
            GameStart.BackColor = OfficialLaunchYellow;
            GameStart.BackHover = OfficialLaunchYellowHover;
            GameStart.BackActive = OfficialLaunchYellowActive;
            GameStart.ForeColor = OfficialLaunchTextDark;
            GameStart.LoadingWaveColor = Color.FromArgb(55, 20, 21, 24);

            floatMenu.BackExtend = "";
            floatMenu.BackColor = OfficialDarkCircle;
            floatMenu.BackHover = OfficialDarkCircleHover;
            floatMenu.BackActive = OfficialDarkCircleActive;
            floatMenu.ForeColor = Color.FromArgb(242, 244, 248);

            if (_noticePanel != null)
            {
                _noticePanel.ToggleBackColor = Color.FromArgb(215, 24, 25, 29);
                _noticePanel.Invalidate();
            }

            btnAccountManage.BackExtend = "";
            btnAccountManage.BackColor = Color.FromArgb(205, 24, 25, 29);
            btnAccountManage.BackHover = OfficialDarkCircleHover;
            btnAccountManage.BackActive = OfficialDarkCircleActive;
            btnAccountManage.ForeColor = Color.FromArgb(242, 244, 248);
            btnAccountManage.BorderWidth = 0;
            btnAccountManage.WaveSize = 0;

            accountSelect.BackExtend = "";
            accountSelect.BackColor = Color.FromArgb(205, 24, 25, 29);
            accountSelect.BorderColor = Color.FromArgb(64, 255, 255, 255);
            accountSelect.BorderHover = Color.FromArgb(130, 255, 255, 255);
            accountSelect.BorderActive = OfficialLaunchYellow;
            accountSelect.ForeColor = Color.FromArgb(242, 244, 248);
            accountSelect.PlaceholderColor = Color.FromArgb(180, 242, 244, 248);
            accountSelect.SelectionColor = Color.FromArgb(72, 245, 232, 22);
            ApplyGlobalAccentPalette(palette);
            ApplyLaunchPopupItemColors(palette);
        }

        private void ApplyLaunchPopupItemColors(
            (Color Primary, Color PrimaryHover, Color PrimaryActive, Color Muted, Color MutedHover, Color MutedActive, Color Danger, Color DangerHover, Color Text) palette)
        {
            foreach (var item in accountSelect.Items.OfType<AntdUI.SelectItem>())
                item.BackActive = palette.MutedHover;

            foreach (var item in floatMenu.Items.OfType<AntdUI.SelectItem>())
                item.BackActive = palette.MutedHover;
        }

        private static void ApplyGlobalAccentPalette((Color Primary, Color PrimaryHover, Color PrimaryActive, Color Muted, Color MutedHover, Color MutedActive, Color Danger, Color DangerHover, Color Text) palette)
        {
            AntdUI.Style.SetPrimary(palette.Primary);

            AntdUI.Style.Set(AntdUI.Colour.Primary.ToString(), palette.Primary, nameof(AntdUI.Button));
            AntdUI.Style.Set(AntdUI.Colour.PrimaryHover.ToString(), palette.PrimaryHover, nameof(AntdUI.Button));
            AntdUI.Style.Set(AntdUI.Colour.PrimaryActive.ToString(), palette.PrimaryActive, nameof(AntdUI.Button));
            AntdUI.Style.Set(AntdUI.Colour.PrimaryColor.ToString(), palette.Text, nameof(AntdUI.Button));

            AntdUI.Style.Set(AntdUI.Colour.Primary.ToString(), palette.Primary, nameof(AntdUI.Switch));
            AntdUI.Style.Set(AntdUI.Colour.PrimaryHover.ToString(), palette.PrimaryHover, nameof(AntdUI.Switch));
            AntdUI.Style.Set(AntdUI.Colour.PrimaryActive.ToString(), palette.PrimaryActive, nameof(AntdUI.Switch));

            AntdUI.Style.Set(AntdUI.Colour.TextQuaternary.ToString(), Color.FromArgb(188, 245, 245, 245), nameof(AntdUI.Select));
        }

        public (Color Primary, Color PrimaryHover, Color PrimaryActive, Color Muted, Color MutedHover, Color MutedActive, Color Danger, Color DangerHover, Color Text) GetCoverAccentPalette()
        {
            if (_coverAccentPaletteValid)
                return _coverAccentPalette;

            var accent = PickCoverAccentColor(_coverImage);
            var primary = NormalizeAccent(accent, 0.56f, 0.30f, 0.48f);
            var primaryHover = ShiftLightness(primary, 0.07f);
            var primaryActive = ShiftLightness(primary, -0.16f);
            var muted = ShiftLightness(primary, -0.34f);
            var mutedHover = ShiftLightness(primary, -0.26f);
            var mutedActive = ShiftLightness(primary, -0.42f);
            var danger = ShiftHue(primary, -14F, 0.30f, 0.48f);
            var dangerHover = ShiftLightness(danger, 0.07f);
            _coverAccentPalette = (primary, primaryHover, primaryActive, muted, mutedHover, mutedActive, danger, dangerHover, Color.FromArgb(245, 255, 255, 255));
            _coverAccentPaletteValid = true;
            return _coverAccentPalette;
        }
    }
}
