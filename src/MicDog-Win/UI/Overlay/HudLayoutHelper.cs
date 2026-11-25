using System;
using System.Windows;
using System.Windows.Controls;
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
