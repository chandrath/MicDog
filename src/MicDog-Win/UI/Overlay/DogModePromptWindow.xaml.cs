using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Effects;
using MicDog.Core.Privacy;
using MicDog.Core.Storage;
using WpfButton = System.Windows.Controls.Button;
using WpfColor = System.Windows.Media.Color;

namespace MicDog.UI.Overlay
{
    public partial class DogModePromptWindow : Window
    {
        private PendingPromptItem? _currentPrompt;
        private int _pendingCount;
        private Popup? _gearPopup;

        public DogModePromptWindow()
        {
            InitializeComponent();
        }

        public void RefreshPrompts(IReadOnlyList<PendingPromptItem> prompts)
        {
            if (prompts.Count == 0)
            {
                _currentPrompt = null;
                _pendingCount = 0;
                if (_gearPopup != null) _gearPopup.IsOpen = false;
                Hide();
                return;
            }

            _pendingCount = prompts.Count;
            _currentPrompt = prompts[0];
            var app = _currentPrompt.App;

            ImgAppIcon.Source = app.AppIconSource;
            bool compact = HudLayoutHelper.IsCompactMode();
            if (compact)
            {
                PromptCard.Padding = new Thickness(10, 5, 10, 5);
                PromptCard.CornerRadius = new CornerRadius(17);
                TxtPromptTitle.Text = $"{app.FriendlyName}?";
            }
            else
            {
                PromptCard.Padding = new Thickness(12, 7, 10, 7);
                PromptCard.CornerRadius = new CornerRadius(19);
                TxtPromptTitle.Text = $"{app.FriendlyName} wants to access mic";
            }
            TxtPromptTitle.ToolTip = $"{app.FriendlyName} ({_currentPrompt.AppKey})";

            BadgeQueue.Visibility = prompts.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
            TxtQueueCount.Text = $"1/{prompts.Count}";

            if (!IsVisible) Show();
            PositionUsingOverlaySettings();
            HudLayoutHelper.EnsureTopMost(this);
        }

        public void PositionUsingOverlaySettings()
        {
            UpdateLayout();
            var workArea = SystemParameters.WorkArea;
            double w = ActualWidth > 0 ? ActualWidth : 340;
            double h = ActualHeight > 0 ? ActualHeight : 64;

            string horiz = UserSettingsManager.Current.OverlayHorizontal;
            string vert = UserSettingsManager.Current.OverlayVertical;

            double targetLeft = horiz.ToLowerInvariant() switch
            {
                "left" => workArea.Left - 2,
                "center" => workArea.Left + (workArea.Width - w) / 2.0,
                _ => workArea.Right - w + 2
            };

            bool isTop = vert.Equals("Top", StringComparison.OrdinalIgnoreCase);
            double targetTop = isTop ? workArea.Top - 4 : workArea.Bottom - h + 4;

            foreach (Window win in System.Windows.Application.Current.Windows)
            {
                if (win is MicHudWindow hud && hud.IsVisible)
                {
                    double hudH = hud.ActualHeight > 0 ? hud.ActualHeight : 68;
                    targetTop = isTop ? (hud.Top + hudH - 12) : (hud.Top - h + 12);
                    break;
                }
            }

            Left = Math.Max(workArea.Left - 2, Math.Min(targetLeft, workArea.Right - w + 2));
            Top = Math.Max(workArea.Top - 4, Math.Min(targetTop, workArea.Bottom - h + 4));
        }

        private void OnAllowClicked(object sender, RoutedEventArgs e)
        {
            if (_currentPrompt != null) MicAccessPolicy.ApproveSession(_currentPrompt.App);
        }

        private void OnDenyClicked(object sender, RoutedEventArgs e)
        {
            if (_currentPrompt != null) MicAccessPolicy.DenySession(_currentPrompt.App);
        }

        private void OnGearClicked(object sender, RoutedEventArgs e)
        {
            if (_currentPrompt == null) return;
            if (_gearPopup != null && _gearPopup.IsOpen)
            {
                _gearPopup.IsOpen = false;
                return;
            }

            var item = _currentPrompt;
            var stack = new StackPanel();
            stack.Children.Add(MakePopupOption($"✓  Always Allow ({item.AppKey})?", WpfColor.FromRgb(74, 222, 128), () =>
            {
                MicAccessPolicy.ApproveWhitelist(item.App);
            }));
            stack.Children.Add(MakePopupOption($"✕  Blacklist ({item.AppKey})?", WpfColor.FromRgb(248, 113, 113), () =>
            {
                MicAccessPolicy.AddToBlacklist(item.AppKey, item.App.ProcessId);
            }));

            if (_pendingCount > 1)
            {
                stack.Children.Add(new Border
                {
                    Height = 1,
                    Background = new SolidColorBrush(WpfColor.FromArgb(40, 255, 255, 255)),
                    Margin = new Thickness(6, 4, 6, 4)
                });
                stack.Children.Add(MakePopupOption($"⛔  Deny All ({_pendingCount} pending)", WpfColor.FromRgb(251, 191, 36), () =>
                {
                    MicAccessPolicy.DenyAllPending();
                }));
            }

            var card = new Border
            {
                Background = new SolidColorBrush(WpfColor.FromArgb(245, 20, 23, 36)),
                BorderBrush = new SolidColorBrush(WpfColor.FromRgb(51, 65, 85)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(5),
                Margin = new Thickness(6),
                Effect = new DropShadowEffect { BlurRadius = 14, ShadowDepth = 3, Opacity = 0.5, Color = Colors.Black },
                Child = stack
            };

            bool isTop = UserSettingsManager.Current.OverlayVertical.Equals("Top", StringComparison.OrdinalIgnoreCase);
            _gearPopup = new Popup
            {
                PlacementTarget = BtnGear,
                Placement = isTop ? PlacementMode.Bottom : PlacementMode.Top,
                AllowsTransparency = true,
                StaysOpen = false,
                Child = card
            };
            _gearPopup.IsOpen = true;
        }

        private WpfButton MakePopupOption(string text, WpfColor fgColor, Action onClick)
        {
            var normalBg = System.Windows.Media.Brushes.Transparent;
            var hoverBg = new SolidColorBrush(WpfColor.FromArgb(28, 255, 255, 255));
            var btn = new WpfButton
            {
                Content = text,
                Foreground = new SolidColorBrush(fgColor),
                Background = normalBg,
                BorderThickness = new Thickness(0),
                Padding = new Thickness(10, 6, 12, 6),
                HorizontalContentAlignment = System.Windows.HorizontalAlignment.Left,
                FontSize = 12,
                FontWeight = FontWeights.Medium,
                Cursor = System.Windows.Input.Cursors.Hand
            };
            btn.MouseEnter += (s, e) => btn.Background = hoverBg;
            btn.MouseLeave += (s, e) => btn.Background = normalBg;
            btn.Click += (s, e) =>
            {
                if (_gearPopup != null) _gearPopup.IsOpen = false;
                onClick();
            };
            return btn;
        }
    }
}
