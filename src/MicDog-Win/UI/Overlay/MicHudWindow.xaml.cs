using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using MediaColor = System.Windows.Media.Color;
using SolidColorBrush = System.Windows.Media.SolidColorBrush;
using WpfBrushes = System.Windows.Media.Brushes;
using WpfImage = System.Windows.Controls.Image;
using WpfContextMenu = System.Windows.Controls.ContextMenu;
using WpfMenuItem = System.Windows.Controls.MenuItem;
using WpfSeparator = System.Windows.Controls.Separator;
using WpfHorizontalAlignment = System.Windows.HorizontalAlignment;
using WpfVerticalAlignment = System.Windows.VerticalAlignment;
using MicDog.Core.Audio;
using MicDog.Core.Storage;
using MicDog.UI.About;
using MicDog.UI.Theme;

namespace MicDog.UI.Overlay
{
    public partial class MicHudWindow : Window
    {
        private const int GWL_EXSTYLE = -20;
        private const int WS_EX_TOOLWINDOW = 0x00000080;
        private const int WS_EX_NOACTIVATE = 0x08000000;

        [DllImport("user32.dll")]
        private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

        [DllImport("user32.dll")]
        private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

        private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern bool IsWindowVisible(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool IsIconic(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        private static extern int GetClassName(IntPtr hWnd, System.Text.StringBuilder lpClassName, int nMaxCount);

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT
        {
            public int Left, Top, Right, Bottom;
        }

        private readonly DispatcherTimer _dismissTimer;
        private Storyboard? _fadeIn;
        private Storyboard? _fadeOut;
        private Storyboard? _dotPulse;

        private List<AppProcessDetails> _currentApps = new();
        private string _currentMicDevice = string.Empty;
        private bool _isDismissedByUser;
        private AboutWindow? _aboutWindow;

        public event Action? MuteToggleRequested;
        public event Action? OpenDashboardRequested;

        public MicHudWindow()
        {
            InitializeComponent();

            _dismissTimer = new DispatcherTimer();
            _dismissTimer.Tick += (s, e) => HideNotification();

            Loaded += OnWindowLoaded;
            BuildCardContextMenu();
        }

        private void OnWindowLoaded(object sender, RoutedEventArgs e)
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            int exStyle = GetWindowLong(hwnd, GWL_EXSTYLE);
            SetWindowLong(hwnd, GWL_EXSTYLE, exStyle | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE);

            _fadeIn = (Storyboard)FindResource("FadeInStoryboard");
            _fadeOut = (Storyboard)FindResource("FadeOutStoryboard");
            _dotPulse = (Storyboard)FindResource("DotPulseStoryboard");

            if (_fadeOut != null)
            {
                _fadeOut.Completed += (s, args) => Hide();
            }

            PositionOverlay();
        }

        private void BuildCardContextMenu()
        {
            var menu = new WpfContextMenu();

            var openLocationItem = new WpfMenuItem { Header = "📁 Open Executable Location" };
            openLocationItem.Click += (s, e) => OpenFirstAppFileLocation();

            var muteItem = new WpfMenuItem { Header = "🔇 Toggle Microphone Mute" };
            muteItem.Click += (s, e) => MuteToggleRequested?.Invoke();

            var aboutItem = new WpfMenuItem { Header = "ℹ About MicDog" };
            aboutItem.Click += (s, e) => OnAboutClicked();

            var dismissItem = new WpfMenuItem { Header = "✕ Dismiss Overlay" };
            dismissItem.Click += (s, e) => OnDismissClicked(s, e);

            menu.Items.Add(openLocationItem);
            menu.Items.Add(muteItem);
            menu.Items.Add(aboutItem);
            menu.Items.Add(new WpfSeparator());
            menu.Items.Add(dismissItem);

            HudCard.ContextMenu = menu;
        }

        public void RepositionIfVisible()
        {
            Dispatcher.Invoke(() =>
            {
                if (IsVisible) PositionOverlay();
            });
        }

        public void PositionOverlay()
        {
            UpdateLayout();
            var workArea = SystemParameters.WorkArea;
            double hudW = ActualWidth > 0 ? ActualWidth : 280;
            double hudH = ActualHeight > 0 ? ActualHeight : 54;

            string horiz = UserSettingsManager.Current.OverlayHorizontal;
            string vert = UserSettingsManager.Current.OverlayVertical;

            double targetLeft = horiz.ToLowerInvariant() switch
            {
                "left" => workArea.Left + 14,
                "center" => workArea.Left + (workArea.Width - hudW) / 2.0,
                _ => workArea.Right - hudW - 14
            };

            bool isTop = vert.Equals("Top", StringComparison.OrdinalIgnoreCase);
            double targetTop = isTop ? workArea.Top + 12 : workArea.Bottom - hudH - 12;

            targetTop = AvoidFloatingWindowCollisions(targetLeft, targetTop, hudW, hudH, workArea, isTop);

            Left = targetLeft;
            Top = targetTop;
        }

        private double AvoidFloatingWindowCollisions(double leftDip, double topDip, double widthDip, double heightDip, Rect workArea, bool isTop)
        {
            try
            {
                var source = PresentationSource.FromVisual(this);
                double dpiX = source?.CompositionTarget?.TransformToDevice.M11 ?? 1.0;
                double dpiY = source?.CompositionTarget?.TransformToDevice.M22 ?? 1.0;

                IntPtr selfHwnd = new WindowInteropHelper(this).Handle;
                int x1 = (int)(leftDip * dpiX);
                int y1 = (int)(topDip * dpiY);
                int wPx = (int)(widthDip * dpiX);
                int hPx = (int)(heightDip * dpiY);
                int workTopPx = (int)(workArea.Top * dpiY);
                int workBottomPx = (int)(workArea.Bottom * dpiY);
                int workWPx = (int)(workArea.Width * dpiX);
                int workHPx = (int)(workArea.Height * dpiY);
                int gapPx = (int)(10 * dpiY);

                var floatingRects = new List<RECT>();
                var classSb = new System.Text.StringBuilder(64);

                EnumWindows((hWnd, _) =>
                {
                    if (hWnd == selfHwnd || !IsWindowVisible(hWnd) || IsIconic(hWnd)) return true;
                    if (!GetWindowRect(hWnd, out RECT r)) return true;

                    int rw = r.Right - r.Left;
                    int rh = r.Bottom - r.Top;
                    if (rw <= 20 || rh <= 20) return true;
                    // Ignore full/large background windows so editors/browsers don't push the HUD
                    if (rw > workWPx * 0.60 || rh > workHPx * 0.35) return true;

                    classSb.Clear();
                    if (GetClassName(hWnd, classSb, classSb.Capacity) > 0)
                    {
                        string cls = classSb.ToString();
                        if (cls is "Shell_TrayWnd" or "Progman" or "WorkerW" or "Shell_SecondaryTrayWnd") return true;
                    }

                    bool isTopmost = (GetWindowLong(hWnd, GWL_EXSTYLE) & 0x00000008 /* WS_EX_TOPMOST */) != 0;
                    if (isTopmost || (rw <= workWPx * 0.45 && rh <= workHPx * 0.25))
                    {
                        floatingRects.Add(r);
                    }
                    return true;
                }, IntPtr.Zero);

                for (int pass = 0; pass < 3; pass++)
                {
                    bool moved = false;
                    int y2 = y1 + hPx;
                    int x2 = x1 + wPx;

                    foreach (var r in floatingRects)
                    {
                        bool overlaps = x1 < r.Right && x2 > r.Left && y1 < r.Bottom && y2 > r.Top;
                        if (!overlaps) continue;

                        if (isTop)
                        {
                            int candidate = r.Bottom + gapPx;
                            if (candidate + hPx <= workBottomPx && candidate != y1)
                            {
                                y1 = candidate;
                                moved = true;
                            }
                        }
                        else
                        {
                            int candidate = r.Top - hPx - gapPx;
                            if (candidate >= workTopPx && candidate != y1)
                            {
                                y1 = candidate;
                                moved = true;
                            }
                        }
                    }
                    if (!moved) break;
                }

                return y1 / dpiY;
            }
            catch
            {
                return topDip;
            }
        }

        public void ShowNotification(IReadOnlyList<AppProcessDetails> apps, string micDevice, bool isMuted, string overlayMode, int displayDurationMs = 2800)
        {
            Dispatcher.Invoke(() =>
            {
                if (overlayMode == "Disabled" || _isDismissedByUser) return;

                _currentApps = apps.ToList();
                _currentMicDevice = micDevice;
                _dismissTimer.Stop();

                BuildIconRail();
                UpdateVisualState(isMuted);

                PositionOverlay();
                _isDismissedByUser = false;
                Show();

                _fadeIn?.Begin(HudCard);

                if (overlayMode == "AutoDismiss" || _currentApps.Count == 0 || isMuted)
                {
                    _dismissTimer.Interval = TimeSpan.FromMilliseconds(displayDurationMs);
                    _dismissTimer.Start();
                }
            });
        }

        private void BuildIconRail()
        {
            IconRail.Children.Clear();

            int displayCount = Math.Min(_currentApps.Count, 3);
            for (int i = 0; i < displayCount; i++)
            {
                var app = _currentApps[i];
                var img = new WpfImage
                {
                    Width = 22,
                    Height = 22,
                    Source = app.AppIconSource,
                    Margin = new Thickness(0, 0, 5, 0),
                    ToolTip = $"{app.FriendlyName} (PID: {app.ProcessId})",
                    HorizontalAlignment = WpfHorizontalAlignment.Center,
                    VerticalAlignment = WpfVerticalAlignment.Center
                };
                IconRail.Children.Add(img);
            }

            if (_currentApps.Count > 3)
            {
                var badge = new Border
                {
                    Width = 20,
                    Height = 20,
                    CornerRadius = new CornerRadius(10),
                    Background = new SolidColorBrush(MediaColor.FromArgb(160, 40, 40, 50)),
                    Child = new TextBlock
                    {
                        Text = $"+{_currentApps.Count - 3}",
                        FontSize = 9.5,
                        FontWeight = FontWeights.Bold,
                        Foreground = WpfBrushes.White,
                        HorizontalAlignment = WpfHorizontalAlignment.Center,
                        VerticalAlignment = WpfVerticalAlignment.Center
                    }
                };
                IconRail.Children.Add(badge);
            }
        }

        private void UpdateVisualState(bool isMuted)
        {
            bool isLight = UserSettingsManager.Current.Theme.Equals("Light", StringComparison.OrdinalIgnoreCase) ||
                           (UserSettingsManager.Current.Theme.Equals("System", StringComparison.OrdinalIgnoreCase) && SystemThemeWatcher.IsSystemLightTheme());

            if (isMuted)
            {
                StatusGlow.Visibility = Visibility.Collapsed;
                StatusDot.Visibility = Visibility.Collapsed;
                TxtMuteGlyph.Visibility = Visibility.Visible;
                _dotPulse?.Stop();

                TxtAppName.Text = "Microphone Muted";
                TxtStatus.Text = "Hardware capture blocked";
                BtnMuteAction.Content = "🎙️";
                BtnMuteAction.ToolTip = "Click to Unmute";

                if (isLight)
                {
                    CardBgBrush.Color = MediaColor.FromArgb(245, 254, 242, 242);
                    HudCard.BorderBrush = new SolidColorBrush(MediaColor.FromArgb(120, 248, 113, 113));
                    TxtAppName.Foreground = new SolidColorBrush(MediaColor.FromRgb(220, 38, 38));
                    TxtStatus.Foreground = new SolidColorBrush(MediaColor.FromRgb(153, 27, 27));
                    BtnMuteAction.Foreground = new SolidColorBrush(MediaColor.FromRgb(220, 38, 38));
                    BtnDismiss.Foreground = new SolidColorBrush(MediaColor.FromRgb(148, 163, 184));
                }
                else
                {
                    CardBgBrush.Color = MediaColor.FromArgb(220, 24, 14, 20);
                    HudCard.BorderBrush = new SolidColorBrush(MediaColor.FromArgb(70, 248, 113, 113));
                    TxtAppName.Foreground = new SolidColorBrush(MediaColor.FromRgb(248, 113, 113));
                    TxtStatus.Foreground = new SolidColorBrush(MediaColor.FromRgb(148, 163, 184));
                    BtnMuteAction.Foreground = WpfBrushes.White;
                    BtnDismiss.Foreground = new SolidColorBrush(MediaColor.FromRgb(148, 163, 184));
                }
            }
            else
            {
                StatusGlow.Visibility = Visibility.Visible;
                StatusDot.Visibility = Visibility.Visible;
                TxtMuteGlyph.Visibility = Visibility.Collapsed;
                _dotPulse?.Begin();

                BtnMuteAction.Content = "🔇";
                BtnMuteAction.ToolTip = "Click to Mute";

                if (isLight)
                {
                    CardBgBrush.Color = MediaColor.FromArgb(242, 255, 255, 255);
                    HudCard.BorderBrush = (System.Windows.Media.Brush)FindResource("LightSpecularBrush");
                    TxtAppName.Foreground = new SolidColorBrush(MediaColor.FromRgb(15, 23, 42));
                    TxtStatus.Foreground = new SolidColorBrush(MediaColor.FromRgb(100, 116, 139));
                    BtnMuteAction.Foreground = new SolidColorBrush(MediaColor.FromRgb(71, 85, 105));
                    BtnDismiss.Foreground = new SolidColorBrush(MediaColor.FromRgb(100, 116, 139));
                }
                else
                {
                    CardBgBrush.Color = MediaColor.FromArgb(220, 16, 18, 26);
                    HudCard.BorderBrush = (System.Windows.Media.Brush)FindResource("DarkSpecularBrush");
                    TxtAppName.Foreground = WpfBrushes.White;
                    TxtStatus.Foreground = new SolidColorBrush(MediaColor.FromRgb(148, 163, 184));
                    BtnMuteAction.Foreground = WpfBrushes.White;
                    BtnDismiss.Foreground = new SolidColorBrush(MediaColor.FromRgb(148, 163, 184));
                }

                if (_currentApps.Count == 0)
                {
                    TxtAppName.Text = "Microphone Live";
                    TxtStatus.Text = !string.IsNullOrWhiteSpace(_currentMicDevice) ? _currentMicDevice : "Audio capture active";
                }
                else if (_currentApps.Count == 1)
                {
                    TxtAppName.Text = _currentApps[0].FriendlyName;
                    TxtStatus.Text = _currentMicDevice;
                }
                else if (_currentApps.Count == 2)
                {
                    TxtAppName.Text = $"{_currentApps[0].FriendlyName} + {_currentApps[1].FriendlyName}";
                    TxtStatus.Text = _currentMicDevice;
                }
                else
                {
                    TxtAppName.Text = $"{_currentApps[0].FriendlyName}, {_currentApps[1].FriendlyName} +{_currentApps.Count - 2}";
                    TxtStatus.Text = _currentMicDevice;
                }
            }
        }

        private void OnCardClicked(object sender, MouseButtonEventArgs e)
        {
            if (e.OriginalSource is FrameworkElement fe && (fe == BtnDismiss || fe.Parent == BtnDismiss || fe == BtnMuteAction || fe.Parent == BtnMuteAction))
                return;

            OpenDashboardRequested?.Invoke();
        }

        private void OnMuteButtonClicked(object sender, RoutedEventArgs e)
        {
            e.Handled = true;
            MuteToggleRequested?.Invoke();
        }

        public void HideNotification()
        {
            Dispatcher.Invoke(() =>
            {
                _isDismissedByUser = false;
                _dismissTimer.Stop();
                _dotPulse?.Stop();
                _fadeOut?.Begin(HudCard);
            });
        }

        private void OnDismissClicked(object sender, RoutedEventArgs e)
        {
            e.Handled = true;
            _isDismissedByUser = true;
            HideNotification();
        }

        private void OnAboutClicked()
        {
            if (_aboutWindow == null || !_aboutWindow.IsLoaded) _aboutWindow = new AboutWindow();
            _aboutWindow.Show();
            _aboutWindow.Activate();
        }

        private void OpenFirstAppFileLocation()
        {
            var first = _currentApps.FirstOrDefault();
            if (first != null && !string.IsNullOrEmpty(first.ExecutablePath) && File.Exists(first.ExecutablePath))
            {
                try { Process.Start("explorer.exe", $"/select,\"{first.ExecutablePath}\""); } catch { }
            }
        }
    }
}
