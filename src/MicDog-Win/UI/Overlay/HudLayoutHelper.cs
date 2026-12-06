using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using MicDog.Config;
using MicDog.Core.Storage;
using WpfButton = System.Windows.Controls.Button;

namespace MicDog.UI.Overlay
{
    /// <summary>
    /// Applies Detailed vs. Compact layout sizing to the floating HUD capsule
    /// while preserving its shared glassmorphic look and feel.
    /// </summary>
    internal static class HudLayoutHelper
    {
        [DllImport("user32.dll")]
        private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

        private static readonly IntPtr HwndTopMost = new(-1);
        private const uint SwpNoMove = 0x0002;
        private const uint SwpNoSize = 0x0001;
        private const uint SwpNoActivate = 0x0010;

        public static void EnsureTopMost(Window window)
        {
            try
            {
                window.Topmost = true;
                var hwnd = new WindowInteropHelper(window).Handle;
                if (hwnd != IntPtr.Zero)
                {
                    SetWindowPos(hwnd, HwndTopMost, 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpNoActivate);
                }
            }
            catch { }
        }

        public static bool IsCompactMode()
        {
            string style = UserSettingsManager.Current.OverlayStyle;
            if (string.IsNullOrWhiteSpace(style))
            {
                style = AppConfig.Defaults.OverlayStyle;
            }
            return style.Equals("Compact", StringComparison.OrdinalIgnoreCase);
        }

        public static void ApplyStyle(Border hudCard, StackPanel iconRail, StackPanel textInfoPanel, WpfButton btnDismiss, bool isMuted)
        {
            if (IsCompactMode())
            {
                bool hasApps = iconRail.Children.Count > 0;
                hudCard.MinWidth = 0;
                hudCard.Padding = new Thickness(10, 5, 10, 5);
                hudCard.CornerRadius = new CornerRadius(17);
                iconRail.Margin = new Thickness(hasApps ? 6 : 0, 0, 0, 0);
                iconRail.Visibility = (!isMuted && hasApps) ? Visibility.Visible : Visibility.Collapsed;
                textInfoPanel.Visibility = Visibility.Collapsed;
                btnDismiss.Visibility = Visibility.Collapsed;
            }
            else
            {
                hudCard.MinWidth = 0;
                hudCard.Padding = new Thickness(12, 7, 10, 7);
                hudCard.CornerRadius = new CornerRadius(19);
                iconRail.Margin = new Thickness(iconRail.Children.Count > 0 ? 6 : 2, 0, iconRail.Children.Count > 0 ? 8 : 6, 0);
                iconRail.Visibility = iconRail.Children.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
                textInfoPanel.Visibility = Visibility.Visible;
                btnDismiss.Visibility = Visibility.Visible;
            }
        }
    }
}
