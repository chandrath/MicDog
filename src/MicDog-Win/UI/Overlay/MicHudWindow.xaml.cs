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

        [DllImport("dwmapi.dll")]
        private static extern int DwmGetWindowAttribute(IntPtr hwnd, int dwAttribute, out RECT pvAttribute, int cbAttribute);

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
        public event Action? OverlaySettingsChanged;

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

            var posMenu = new WpfMenuItem { Header = "📍 Position" };
            var posItems = new List<(WpfMenuItem item, string kind, string val)>();
            void AddPosItem(string label, string kind, string val)
            {
                var mi = new WpfMenuItem { Header = label, IsCheckable = true };
                mi.Click += (s, e) =>
                {
                    if (kind == "h") UserSettingsManager.Current.OverlayHorizontal = val;
                    else UserSettingsManager.Current.OverlayVertical = val;
                    UserSettingsManager.Save();
                    PositionOverlay();
                    OverlaySettingsChanged?.Invoke();
                };
                posMenu.Items.Add(mi);
                posItems.Add((mi, kind, val));
            }
            AddPosItem("Left", "h", "Left");
            AddPosItem("Center", "h", "Center");
            AddPosItem("Right", "h", "Right");
            posMenu.Items.Add(new WpfSeparator());
            AddPosItem("Top", "v", "Top");
            AddPosItem("Bottom", "v", "Bottom");

            var aboutItem = new WpfMenuItem { Header = "ℹ About MicDog" };
            aboutItem.Click += (s, e) => OnAboutClicked();

            var dismissItem = new WpfMenuItem { Header = "✕ Dismiss Overlay" };
            dismissItem.Click += (s, e) => OnDismissClicked(s, e);

            menu.Items.Add(openLocationItem);
            menu.Items.Add(muteItem);
            menu.Items.Add(posMenu);
            menu.Items.Add(aboutItem);
            menu.Items.Add(new WpfSeparator());
            menu.Items.Add(dismissItem);

            menu.Opened += (s, e) =>
            {
                string curH = UserSettingsManager.Current.OverlayHorizontal;
                string curV = UserSettingsManager.Current.OverlayVertical;
                foreach (var (mi, kind, val) in posItems)
                {
                    mi.IsChecked = kind == "h"
                        ? val.Equals(curH, StringComparison.OrdinalIgnoreCase)
                        : val.Equals(curV, StringComparison.OrdinalIgnoreCase);
                }
            };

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
            double hudH = ActualHeight > 0 ? ActualHeight : 68;

            string horiz = UserSettingsManager.Current.OverlayHorizontal;
            string vert = UserSettingsManager.Current.OverlayVertical;

            // HudCard has Margin="16" for shadow bleed; edge offsets compensate so visible pill sits ~14px from screen/taskbar
            double targetLeft = horiz.ToLowerInvariant() switch
            {
                "left" => workArea.Left - 2,
                "center" => workArea.Left + (workArea.Width - hudW) / 2.0,
                _ => workArea.Right - hudW + 2
            };

            bool isTop = vert.Equals("Top", StringComparison.OrdinalIgnoreCase);
            double targetTop = isTop ? workArea.Top - 4 : workArea.Bottom - hudH + 4;

            // If a floating widget (e.g. Handy/AIMP) occupies the target anchor, step cleanly by ~0.75 inch (72 DIPs)
            if (HasFloatingWindowCollision(targetLeft, targetTop, hudW, hudH, workArea))
            {
                double stepped = isTop ? targetTop + 72 : targetTop - 72;
                if (stepped >= workArea.Top - 4 && stepped + hudH <= workArea.Bottom + 4)
                {
                    targetTop = stepped;
                }
            }

            Left = targetLeft;
            Top = targetTop;
        }

        private bool HasFloatingWindowCollision(double leftDip, double topDip, double widthDip, double heightDip, Rect workArea)
        {
            try
            {
                var source = PresentationSource.FromVisual(this);
                double dpiX = source?.CompositionTarget?.TransformToDevice.M11 ?? 1.0;
                double dpiY = source?.CompositionTarget?.TransformToDevice.M22 ?? 1.0;

                IntPtr selfHwnd = new WindowInteropHelper(this).Handle;
                int x1 = (int)((leftDip + 16) * dpiX);
                int y1 = (int)((topDip + 16) * dpiY);
                int x2 = (int)((leftDip + widthDip - 16) * dpiX);
                int y2 = (int)((topDip + heightDip - 16) * dpiY);
                int workWPx = (int)(workArea.Width * dpiX);
                int workHPx = (int)(workArea.Height * dpiY);

                bool collision = false;
                var classSb = new System.Text.StringBuilder(64);

                EnumWindows((hWnd, _) =>
                {
                    if (hWnd == selfHwnd || !IsWindowVisible(hWnd) || IsIconic(hWnd)) return true;
                    if (DwmGetWindowAttribute(hWnd, 9 /* DWMWA_EXTENDED_FRAME_BOUNDS */, out RECT r, Marshal.SizeOf<RECT>()) != 0)
                    {
                        if (!GetWindowRect(hWnd, out r)) return true;
                    }

                    int rw = r.Right - r.Left;
                    int rh = r.Bottom - r.Top;
                    if (rw <= 20 || rh <= 20) return true;
                    if (rw > workWPx * 0.60 || rh > workHPx * 0.35) return true;

                    classSb.Clear();
                    if (GetClassName(hWnd, classSb, classSb.Capacity) > 0)
                    {
                        string cls = classSb.ToString();
                        if (cls is "Shell_TrayWnd" or "Progman" or "WorkerW" or "Shell_SecondaryTrayWnd") return true;
                    }

                    bool isTopmost = (GetWindowLong(hWnd, GWL_EXSTYLE) & 0x00000008 /* WS_EX_TOPMOST */) != 0;
                    if ((isTopmost || (rw <= workWPx * 0.45 && rh <= workHPx * 0.25)) &&
                        x1 < r.Right && x2 > r.Left && y1 < r.Bottom && y2 > r.Top)
                    {
                        collision = true;
                        return false;
                    }
                    return true;
                }, IntPtr.Zero);

                return collision;
            }
            catch
            {
                return false;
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
                HudCard.ToolTip = "Microphone Muted — Click to view Dashboard";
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
                    HudCard.ToolTip = "Audio capture active — Click to view Dashboard";
                }
                else if (_currentApps.Count == 1)
                {
                    var app = _currentApps[0];
                    TxtAppName.Text = app.FriendlyName;
                    TxtStatus.Text = _currentMicDevice;
                    string pathLine = string.IsNullOrWhiteSpace(app.ExecutablePath) ? string.Empty : $"\n{app.ExecutablePath}";
                    HudCard.ToolTip = $"{app.FriendlyName} (PID: {app.ProcessId}){pathLine}\nUsing: {_currentMicDevice}";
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
