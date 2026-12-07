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
using MicDog.Core.Privacy;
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

        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr hWnd);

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
        private AppProcessDetails? _rightClickedApp;
        private HashSet<int> _knownRecordingPids = new();
        private Storyboard? _fadeIn;
        private Storyboard? _fadeOut;

        private List<AppProcessDetails> _currentApps = new();
        private string _currentMicDevice = string.Empty;
        private bool _isCurrentlyMuted;
        private OverlayMicState _currentState = OverlayMicState.Ready;
        private OverlayMicState? _lastEvaluatedState;
        private string? _blockedAlertAppName;
        private DateTime _blockedAlertExpiresUtc = DateTime.MinValue;
        private bool _isDismissedByUser;
        private AboutWindow? _aboutWindow;

        public event Action? MuteToggleRequested;
        public event Action? OpenDashboardRequested;
        public event Action? OverlaySettingsChanged;

        private readonly System.Windows.Media.ImageSource? _hudDogSource;
        private readonly System.Windows.Media.ImageSource? _hudClassicReadySource;
        private readonly System.Windows.Media.ImageSource? _hudClassicMutedSource;
        private readonly System.Windows.Media.ImageSource? _hudClassicNoMicSource;

        public MicHudWindow()
        {
            InitializeComponent();
            _hudDogSource = MicDog.UI.Tray.IconGenerator.CreateOverlayDogImageSource();
            _hudClassicReadySource = MicDog.UI.Tray.IconGenerator.CreateOverlayClassicReadySource();
            _hudClassicMutedSource = MicDog.UI.Tray.IconGenerator.CreateOverlayClassicMutedSource();
            _hudClassicNoMicSource = MicDog.UI.Tray.IconGenerator.CreateOverlayClassicNoMicSource();
            StatusDogIcon.Source = _hudDogSource;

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

            if (_fadeOut != null)
            {
                _fadeOut.Completed += (s, args) =>
                {
                    Hide();
                    MicDog.Core.MemoryHelper.TrimWorkingSet();
                };
            }

            PositionOverlay();
        }

        private void BuildCardContextMenu()
        {
            var menu = new WpfContextMenu();

            var muteItem = new WpfMenuItem { Header = "🔇 Mute Microphone", FontWeight = FontWeights.Bold };
            muteItem.Click += (s, e) => MuteToggleRequested?.Invoke();

            var openLocationItem = new WpfMenuItem { Header = "📁 Open App Location" };
            openLocationItem.Click += (s, e) =>
            {
                if ((s as WpfMenuItem)?.Tag is AppProcessDetails app) OpenAppFileLocation(app);
            };

            var endTaskItem = new WpfMenuItem { Header = "🛑 End Task" };
            endTaskItem.Click += (s, e) =>
            {
                if ((s as WpfMenuItem)?.Tag is AppProcessDetails app) EndAppTask(app);
            };

            var activeAppsMenu = new WpfMenuItem { Header = "🎙 Active Apps", Visibility = Visibility.Collapsed };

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

            var compactItem = new WpfMenuItem { Header = "✨ Compact Mode", IsCheckable = true };
            compactItem.Click += (s, e) =>
            {
                UserSettingsManager.Current.OverlayStyle = HudLayoutHelper.IsCompactMode() ? "Detailed" : "Compact";
                UserSettingsManager.Save();
                UpdateVisualState(_isCurrentlyMuted);
                PositionOverlay();
                OverlaySettingsChanged?.Invoke();
            };

            var aboutItem = new WpfMenuItem { Header = "ℹ About MicDog" };
            aboutItem.Click += (s, e) => OnAboutClicked();

            var dashboardItem = new WpfMenuItem { Header = "⚙ Open Dashboard" };
            dashboardItem.Click += (s, e) => Dispatcher.BeginInvoke(() => OpenDashboardRequested?.Invoke());

            var dismissItem = new WpfMenuItem { Header = "✕ Dismiss Overlay" };
            dismissItem.Click += (s, e) => OnDismissClicked(s, e);

            menu.Items.Add(muteItem);
            menu.Items.Add(openLocationItem);
            menu.Items.Add(endTaskItem);
            menu.Items.Add(activeAppsMenu);
            menu.Items.Add(new WpfSeparator());
            menu.Items.Add(posMenu);
            menu.Items.Add(compactItem);
            menu.Items.Add(dashboardItem);
            menu.Items.Add(aboutItem);
            menu.Items.Add(new WpfSeparator());
            menu.Items.Add(dismissItem);

            void PopulateContextMenu()
            {
                muteItem.Header = _isCurrentlyMuted ? "🔊 Unmute Microphone" : "🔇 Mute Microphone";

                var targetApp = _rightClickedApp ?? (_currentApps.Count == 1 ? _currentApps[0] : null);
                if (targetApp != null)
                {
                    bool hasPath = !string.IsNullOrEmpty(targetApp.ExecutablePath) && File.Exists(targetApp.ExecutablePath);
                    openLocationItem.Header = $"📁 Open {targetApp.FriendlyName} Location";
                    openLocationItem.Tag = targetApp;
                    openLocationItem.Visibility = hasPath ? Visibility.Visible : Visibility.Collapsed;

                    endTaskItem.Header = $"🛑 End {targetApp.FriendlyName} Task";
                    endTaskItem.Tag = targetApp;
                    endTaskItem.Visibility = Visibility.Visible;
                    activeAppsMenu.Visibility = Visibility.Collapsed;
                }
                else if (_currentApps.Count > 1)
                {
                    openLocationItem.Visibility = Visibility.Collapsed;
                    endTaskItem.Visibility = Visibility.Collapsed;
                    activeAppsMenu.Items.Clear();

                    const int maxMenuApps = 10;
                    foreach (var app in _currentApps.Take(maxMenuApps))
                    {
                        var appSub = new WpfMenuItem { Header = app.FriendlyName };
                        if (!string.IsNullOrEmpty(app.ExecutablePath) && File.Exists(app.ExecutablePath))
                        {
                            var locItem = new WpfMenuItem { Header = "📁 Open Location" };
                            locItem.Click += (_, _) => OpenAppFileLocation(app);
                            appSub.Items.Add(locItem);
                        }
                        var killItem = new WpfMenuItem { Header = "🛑 End Task" };
                        killItem.Click += (_, _) => EndAppTask(app);
                        appSub.Items.Add(killItem);
                        activeAppsMenu.Items.Add(appSub);
                    }

                    if (_currentApps.Count > maxMenuApps)
                    {
                        activeAppsMenu.Items.Add(new WpfSeparator());
                        var moreItem = new WpfMenuItem { Header = $"📋 +{_currentApps.Count - maxMenuApps} more (Open Dashboard)..." };
                        moreItem.Click += (_, _) => Dispatcher.BeginInvoke(() => OpenDashboardRequested?.Invoke());
                        activeAppsMenu.Items.Add(moreItem);
                    }

                    activeAppsMenu.Visibility = Visibility.Visible;
                }
                else
                {
                    openLocationItem.Visibility = Visibility.Collapsed;
                    endTaskItem.Visibility = Visibility.Collapsed;
                    activeAppsMenu.Visibility = Visibility.Collapsed;
                }

                compactItem.IsChecked = HudLayoutHelper.IsCompactMode();
                string curH = UserSettingsManager.Current.OverlayHorizontal;
                string curV = UserSettingsManager.Current.OverlayVertical;
                foreach (var (mi, kind, val) in posItems)
                {
                    mi.IsChecked = kind == "h"
                        ? val.Equals(curH, StringComparison.OrdinalIgnoreCase)
                        : val.Equals(curV, StringComparison.OrdinalIgnoreCase);
                }
            }

            menu.Closed += (s, e) =>
            {
                var hwnd = new WindowInteropHelper(this).Handle;
                if (hwnd != IntPtr.Zero)
                {
                    int exStyle = GetWindowLong(hwnd, GWL_EXSTYLE);
                    SetWindowLong(hwnd, GWL_EXSTYLE, exStyle | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE);
                }
            };

            HudCard.PreviewMouseRightButtonDown += (s, e) =>
            {
                _rightClickedApp = FindRightClickedApp(e.OriginalSource as DependencyObject);
                var hwnd = new WindowInteropHelper(this).Handle;
                if (hwnd != IntPtr.Zero)
                {
                    int exStyle = GetWindowLong(hwnd, GWL_EXSTYLE);
                    SetWindowLong(hwnd, GWL_EXSTYLE, (exStyle | WS_EX_TOOLWINDOW) & ~WS_EX_NOACTIVATE);
                    SetForegroundWindow(hwnd);
                }
            };

            HudCard.PreviewMouseRightButtonUp += (s, e) =>
            {
                e.Handled = true;
                _rightClickedApp ??= FindRightClickedApp(e.OriginalSource as DependencyObject);

                var hwnd = new WindowInteropHelper(this).Handle;
                if (hwnd != IntPtr.Zero)
                {
                    SetForegroundWindow(hwnd);
                }

                PopulateContextMenu();
                if (menu.IsOpen) menu.IsOpen = false;
                menu.PlacementTarget = HudCard;
                menu.Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint;
                menu.IsOpen = true;
            };
        }

        private static AppProcessDetails? FindRightClickedApp(DependencyObject? source)
        {
            while (source != null)
            {
                if (source is FrameworkElement fe && fe.Tag is AppProcessDetails app)
                    return app;

                source = source is System.Windows.Media.Visual
                    ? System.Windows.Media.VisualTreeHelper.GetParent(source)
                    : LogicalTreeHelper.GetParent(source);
            }
            return null;
        }

        private static void EndAppTask(AppProcessDetails app)
        {
            var res = System.Windows.MessageBox.Show(
                $"Force close '{app.FriendlyName}' (PID: {app.ProcessId})?\nAny unsaved work in that application may be lost.",
                "End Task",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning);

            if (res == MessageBoxResult.Yes)
            {
                try
                {
                    using var proc = Process.GetProcessById(app.ProcessId);
                    proc.Kill();
                }
                catch { }
            }
        }

        public void RepositionIfVisible()
        {
            Dispatcher.Invoke(() =>
            {
                if (IsVisible)
                {
                    UpdateVisualState(_isCurrentlyMuted);
                    PositionOverlay();
                }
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

        public void UpdateOverlayState(IReadOnlyList<AppProcessDetails> apps, string micDevice, bool isMuted, int micCount, bool forceShow = false)
        {
            Dispatcher.Invoke(() =>
            {
                var s = UserSettingsManager.Current;
                if (!s.EnableOverlay || string.Equals(s.OverlayMode, "Disabled", StringComparison.OrdinalIgnoreCase))
                {
                    HideNotification();
                    return;
                }

                if (!string.IsNullOrEmpty(_blockedAlertAppName))
                {
                    if (DateTime.UtcNow < _blockedAlertExpiresUtc && !forceShow)
                    {
                        return;
                    }
                    _blockedAlertAppName = null;
                }

                OverlayMicState nextState = micCount <= 0
                    ? OverlayMicState.NoDevice
                    : (isMuted ? OverlayMicState.Muted : (apps.Count > 0 ? OverlayMicState.Recording : OverlayMicState.Ready));

                // Never show the redundant "Dog Mode Active" pill while a Dog Mode Allow/Deny prompt is open
                if (nextState == OverlayMicState.Muted &&
                    MicAccessPolicy.CurrentMode == ProtectionMode.DogMode &&
                    MicAccessPolicy.GetPendingPrompts().Count > 0)
                {
                    _lastEvaluatedState = nextState;
                    _currentState = nextState;
                    _currentApps = new List<AppProcessDetails>();
                    HideImmediate();
                    return;
                }

                bool isInitial = !_lastEvaluatedState.HasValue;
                OverlayMicState? prevState = _lastEvaluatedState;
                bool stateChanged = isInitial || _lastEvaluatedState!.Value != nextState;

                bool hasNewRecordingApp = false;
                if (nextState == OverlayMicState.Recording)
                {
                    hasNewRecordingApp = apps.Any(a => !_knownRecordingPids.Contains(a.ProcessId));
                    _knownRecordingPids = apps.Select(a => a.ProcessId).ToHashSet();
                }
                else
                {
                    _knownRecordingPids.Clear();
                }

                if (stateChanged || hasNewRecordingApp)
                {
                    _isDismissedByUser = false;
                }

                string rule = GetRuleForState(nextState, s);
                _lastEvaluatedState = nextState;
                _currentState = nextState;
                _currentApps = nextState == OverlayMicState.Recording ? apps.ToList() : new List<AppProcessDetails>();
                _currentMicDevice = micDevice;

                if (string.Equals(rule, "Off", StringComparison.OrdinalIgnoreCase))
                {
                    _dismissTimer.Stop();
                    if (IsVisible) _fadeOut?.Begin(HudCard);
                    return;
                }

                if (_isDismissedByUser && !forceShow)
                {
                    return;
                }

                // Avoid popping up "Mic Ready" or "Dog Mode Active" on initial boot or right after Recording ends when set to AutoHide
                bool suppressIdleAfterRec =
                    (nextState == OverlayMicState.Ready && (isInitial || prevState == OverlayMicState.Recording)) ||
                    (nextState == OverlayMicState.Muted && MicAccessPolicy.CurrentMode == ProtectionMode.DogMode && prevState == OverlayMicState.Recording);
                if (!forceShow && suppressIdleAfterRec && string.Equals(rule, "AutoHide", StringComparison.OrdinalIgnoreCase))
                {
                    if (IsVisible) HideNotification();
                    return;
                }

                if (!stateChanged && !hasNewRecordingApp && !forceShow)
                {
                    if (string.Equals(rule, "AutoHide", StringComparison.OrdinalIgnoreCase) && !IsVisible)
                    {
                        return;
                    }

                    if (IsVisible)
                    {
                        BuildIconRail();
                        UpdateVisualState(isMuted);
                        PositionOverlay();
                        HudLayoutHelper.EnsureTopMost(this);
                        return;
                    }
                }

                _isDismissedByUser = false;
                _dismissTimer.Stop();

                bool wasVisible = IsVisible;
                BuildIconRail();
                UpdateVisualState(isMuted);
                PositionOverlay();

                if (!wasVisible)
                {
                    Show();
                    _fadeIn?.Begin(HudCard);
                }

                if (string.Equals(rule, "AutoHide", StringComparison.OrdinalIgnoreCase))
                {
                    int sec = Math.Max(1, s.OverlayAutoHideSeconds);
                    _dismissTimer.Interval = TimeSpan.FromSeconds(sec);
                    _dismissTimer.Start();
                }
            });
        }

        private static string GetRuleForState(OverlayMicState state, UserSettings s) => state switch
        {
            OverlayMicState.NoDevice => s.OverlayNoDeviceRule,
            OverlayMicState.Recording => s.OverlayRecordingRule,
            OverlayMicState.Muted => s.OverlayMutedRule,
            _ => s.OverlayReadyRule
        };

        public void ShowNotification(IReadOnlyList<AppProcessDetails> apps, string micDevice, bool isMuted, string overlayMode, int displayDurationMs = 6000)
        {
            Dispatcher.Invoke(() =>
            {
                if (overlayMode == "Disabled" || _isDismissedByUser) return;

                _currentState = isMuted ? OverlayMicState.Muted : (apps.Count > 0 ? OverlayMicState.Recording : OverlayMicState.Ready);
                _currentApps = apps.ToList();
                _currentMicDevice = micDevice;
                _dismissTimer.Stop();

                BuildIconRail();
                UpdateVisualState(isMuted);

                PositionOverlay();
                _isDismissedByUser = false;
                Show();
                HudLayoutHelper.EnsureTopMost(this);

                _fadeIn?.Begin(HudCard);

                if (overlayMode == "AutoDismiss" || _currentApps.Count == 0 || isMuted)
                {
                    _dismissTimer.Interval = TimeSpan.FromMilliseconds(displayDurationMs);
                    _dismissTimer.Start();
                }
            });
        }

        public void ShowAppBlockedAlert(AppProcessDetails app)
        {
            string rule = UserSettingsManager.Current.OverlayAppBlockedRule;
            if (string.Equals(rule, "Off", StringComparison.OrdinalIgnoreCase)) return;

            bool isAlways = string.Equals(rule, "Always", StringComparison.OrdinalIgnoreCase);
            int durationMs = Math.Max(1, UserSettingsManager.Current.OverlayAutoHideSeconds) * 1000;
            _isDismissedByUser = false;
            _blockedAlertAppName = app.FriendlyName;
            _blockedAlertExpiresUtc = isAlways ? DateTime.MaxValue : DateTime.UtcNow.AddMilliseconds(durationMs);

            ShowNotification(
                new List<AppProcessDetails> { app },
                "Mic access was blocked",
                isMuted: true,
                overlayMode: isAlways ? "Persistent" : "AutoDismiss",
                displayDurationMs: durationMs);
        }

        private void BuildIconRail()
        {
            IconRail.Children.Clear();

            int displayCount = Math.Min(_currentApps.Count, 3);
            for (int i = 0; i < displayCount; i++)
            {
                var app = _currentApps[i];
                string pathLine = string.IsNullOrWhiteSpace(app.ExecutablePath) ? string.Empty : $"\n{app.ExecutablePath}";
                var img = new WpfImage
                {
                    Width = 24,
                    Height = 24,
                    Source = app.AppIconSource,
                    Tag = app,
                    Margin = new Thickness(0, 0, 5, 0),
                    ToolTip = $"{app.FriendlyName} (PID: {app.ProcessId}){pathLine}\nUsing: {_currentMicDevice}\nRight-click for app options",
                    HorizontalAlignment = WpfHorizontalAlignment.Center,
                    VerticalAlignment = WpfVerticalAlignment.Center
                };
                System.Windows.Media.RenderOptions.SetBitmapScalingMode(img, System.Windows.Media.BitmapScalingMode.HighQuality);

                var iconHitSlot = new Border
                {
                    Width = 26,
                    Height = 26,
                    Background = WpfBrushes.Transparent,
                    Margin = new Thickness(0, 0, 4, 0),
                    Tag = app,
                    ToolTip = img.ToolTip,
                    Child = img
                };
                img.Margin = new Thickness(0);
                img.ToolTip = null;
                IconRail.Children.Add(iconHitSlot);

                if (MicAccessPolicy.CurrentMode == ProtectionMode.DogMode && MicAccessPolicy.IsWhitelisted(app))
                {
                    IconRail.Children.Add(new TextBlock
                    {
                        Text = "✓",
                        FontSize = 11,
                        FontWeight = FontWeights.Bold,
                        Foreground = new SolidColorBrush(MediaColor.FromRgb(74, 222, 128)),
                        VerticalAlignment = VerticalAlignment.Bottom,
                        Margin = new Thickness(-6, 0, 4, 0),
                        ToolTip = $"{app.FriendlyName} is Whitelisted (Auto-Allowed in Dog Mode)"
                    });
                }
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

        public void SetBlinkPhase(bool isOn)
        {
            Dispatcher.Invoke(() =>
            {
                if (StatusTallyPanel.Visibility == Visibility.Visible)
                {
                    StatusTallyOn.Visibility = isOn ? Visibility.Visible : Visibility.Collapsed;
                }
            });
        }

        private void UpdateVisualState(bool isMuted)
        {
            _isCurrentlyMuted = isMuted;
            HudLayoutHelper.ApplyStyle(HudCard, IconRail, TextInfoPanel, BtnDismiss, isMuted);
            bool isLight = UserSettingsManager.Current.Theme.Equals("Light", StringComparison.OrdinalIgnoreCase) ||
                           (UserSettingsManager.Current.Theme.Equals("System", StringComparison.OrdinalIgnoreCase) && SystemThemeWatcher.IsSystemLightTheme());

            bool useClassicBrand = !string.Equals(UserSettingsManager.Current.TrayIconStyle, "Minimal", StringComparison.OrdinalIgnoreCase);

            if (_currentState == OverlayMicState.NoDevice)
            {
                StatusTallyPanel.Visibility = Visibility.Collapsed;
                ApplyHudStatusIcon(useClassicBrand, _hudClassicNoMicSource, MediaColor.FromRgb(245, 158, 11), isSlashed: false, showNoDeviceBadge: true);

                TxtAppName.Text = "No Microphone";
                TxtStatus.Text = "Disconnected or disabled";
                HudCard.ToolTip = "No Microphone (Disconnected or disabled) — Click to view Dashboard";

                if (isLight)
                {
                    CardBgBrush.Color = MediaColor.FromArgb(245, 255, 251, 235);
                    HudCard.BorderBrush = new SolidColorBrush(MediaColor.FromArgb(140, 245, 158, 11));
                    TxtAppName.Foreground = new SolidColorBrush(MediaColor.FromRgb(180, 83, 9));
                    TxtStatus.Foreground = new SolidColorBrush(MediaColor.FromRgb(146, 64, 14));
                    BtnDismiss.Foreground = new SolidColorBrush(MediaColor.FromRgb(148, 163, 184));
                }
                else
                {
                    CardBgBrush.Color = MediaColor.FromArgb(220, 26, 20, 12);
                    HudCard.BorderBrush = new SolidColorBrush(MediaColor.FromArgb(90, 245, 158, 11));
                    TxtAppName.Foreground = new SolidColorBrush(MediaColor.FromRgb(251, 191, 36));
                    TxtStatus.Foreground = new SolidColorBrush(MediaColor.FromRgb(148, 163, 184));
                    BtnDismiss.Foreground = new SolidColorBrush(MediaColor.FromRgb(148, 163, 184));
                }
            }
            else if (!string.IsNullOrEmpty(_blockedAlertAppName) && DateTime.UtcNow < _blockedAlertExpiresUtc)
            {
                StatusTallyPanel.Visibility = Visibility.Collapsed;
                ApplyHudStatusIcon(useClassicBrand, _hudClassicMutedSource, MediaColor.FromRgb(239, 68, 68), isSlashed: true, showNoDeviceBadge: false);
                if (IconRail.Children.Count > 0) IconRail.Visibility = Visibility.Visible;

                TxtAppName.Text = $"⛔ {_blockedAlertAppName} is Blacklisted";
                TxtStatus.Text = "Mic access was blocked";
                HudCard.ToolTip = $"{_blockedAlertAppName} is blacklisted — Click to view Dashboard";

                if (isLight)
                {
                    CardBgBrush.Color = MediaColor.FromArgb(245, 254, 242, 242);
                    HudCard.BorderBrush = new SolidColorBrush(MediaColor.FromArgb(120, 248, 113, 113));
                    TxtAppName.Foreground = new SolidColorBrush(MediaColor.FromRgb(220, 38, 38));
                    TxtStatus.Foreground = new SolidColorBrush(MediaColor.FromRgb(153, 27, 27));
                    BtnDismiss.Foreground = new SolidColorBrush(MediaColor.FromRgb(148, 163, 184));
                }
                else
                {
                    CardBgBrush.Color = MediaColor.FromArgb(220, 24, 14, 20);
                    HudCard.BorderBrush = new SolidColorBrush(MediaColor.FromArgb(70, 248, 113, 113));
                    TxtAppName.Foreground = new SolidColorBrush(MediaColor.FromRgb(248, 113, 113));
                    TxtStatus.Foreground = new SolidColorBrush(MediaColor.FromRgb(148, 163, 184));
                    BtnDismiss.Foreground = new SolidColorBrush(MediaColor.FromRgb(148, 163, 184));
                }
            }
            else if (isMuted && MicAccessPolicy.CurrentMode == ProtectionMode.DogMode && _currentApps.Count == 0)
            {
                StatusTallyPanel.Visibility = Visibility.Collapsed;
                StatusMicIcon.Visibility = Visibility.Collapsed;
                StatusDogIcon.Source = _hudDogSource;
                StatusDogIcon.Visibility = Visibility.Visible;

                TxtAppName.Text = "Dog Mode Active";
                TxtStatus.Text = "Guarding mic (Ask on access)";
                HudCard.ToolTip = "Dog Mode Active — Click to view Dashboard";

                if (isLight)
                {
                    CardBgBrush.Color = MediaColor.FromArgb(245, 240, 249, 255);
                    HudCard.BorderBrush = new SolidColorBrush(MediaColor.FromArgb(130, 56, 189, 248));
                    TxtAppName.Foreground = new SolidColorBrush(MediaColor.FromRgb(2, 132, 199));
                    TxtStatus.Foreground = new SolidColorBrush(MediaColor.FromRgb(3, 105, 161));
                    BtnDismiss.Foreground = new SolidColorBrush(MediaColor.FromRgb(148, 163, 184));
                }
                else
                {
                    CardBgBrush.Color = MediaColor.FromArgb(220, 14, 20, 32);
                    HudCard.BorderBrush = new SolidColorBrush(MediaColor.FromArgb(95, 56, 189, 248));
                    TxtAppName.Foreground = new SolidColorBrush(MediaColor.FromRgb(56, 189, 248));
                    TxtStatus.Foreground = new SolidColorBrush(MediaColor.FromRgb(148, 163, 184));
                    BtnDismiss.Foreground = new SolidColorBrush(MediaColor.FromRgb(148, 163, 184));
                }
            }
            else if (isMuted)
            {
                StatusTallyPanel.Visibility = Visibility.Collapsed;
                ApplyHudStatusIcon(useClassicBrand, _hudClassicMutedSource, MediaColor.FromRgb(239, 68, 68), isSlashed: true, showNoDeviceBadge: false);

                bool isGlobalMute = MicAccessPolicy.CurrentMode == ProtectionMode.GlobalMute;
                TxtAppName.Text = isGlobalMute ? "Global Mute" : "Mic Muted";
                TxtStatus.Text = "Capture blocked";
                HudCard.ToolTip = isGlobalMute ? "Global Mute Active — Click to view Dashboard" : "Mic Muted — Click to view Dashboard";

                if (isLight)
                {
                    CardBgBrush.Color = MediaColor.FromArgb(245, 254, 242, 242);
                    HudCard.BorderBrush = new SolidColorBrush(MediaColor.FromArgb(120, 248, 113, 113));
                    TxtAppName.Foreground = new SolidColorBrush(MediaColor.FromRgb(220, 38, 38));
                    TxtStatus.Foreground = new SolidColorBrush(MediaColor.FromRgb(153, 27, 27));
                    BtnDismiss.Foreground = new SolidColorBrush(MediaColor.FromRgb(148, 163, 184));
                }
                else
                {
                    CardBgBrush.Color = MediaColor.FromArgb(220, 24, 14, 20);
                    HudCard.BorderBrush = new SolidColorBrush(MediaColor.FromArgb(70, 248, 113, 113));
                    TxtAppName.Foreground = new SolidColorBrush(MediaColor.FromRgb(248, 113, 113));
                    TxtStatus.Foreground = new SolidColorBrush(MediaColor.FromRgb(148, 163, 184));
                    BtnDismiss.Foreground = new SolidColorBrush(MediaColor.FromRgb(148, 163, 184));
                }
            }
            else
            {
                StatusDogIcon.Visibility = Visibility.Collapsed;
                bool isRecordingApp = _currentApps.Count > 0;
                if (isRecordingApp)
                {
                    StatusTallyPanel.Visibility = Visibility.Visible;
                    StatusMicIcon.Visibility = Visibility.Collapsed;
                    StatusTallyOn.Visibility = ((Environment.TickCount64 / 650) % 2 == 0) ? Visibility.Visible : Visibility.Collapsed;
                }
                else
                {
                    StatusTallyPanel.Visibility = Visibility.Collapsed;
                    var greenColor = isLight ? MediaColor.FromRgb(22, 163, 74) : MediaColor.FromRgb(34, 197, 94);
                    ApplyHudStatusIcon(useClassicBrand, _hudClassicReadySource, greenColor, isSlashed: false, showNoDeviceBadge: false);
                }

                if (isLight)
                {
                    CardBgBrush.Color = MediaColor.FromArgb(242, 255, 255, 255);
                    HudCard.BorderBrush = (System.Windows.Media.Brush)FindResource("LightSpecularBrush");
                    TxtAppName.Foreground = new SolidColorBrush(MediaColor.FromRgb(15, 23, 42));
                    TxtStatus.Foreground = new SolidColorBrush(MediaColor.FromRgb(100, 116, 139));
                    BtnDismiss.Foreground = new SolidColorBrush(MediaColor.FromRgb(100, 116, 139));
                }
                else
                {
                    CardBgBrush.Color = MediaColor.FromArgb(220, 16, 18, 26);
                    HudCard.BorderBrush = (System.Windows.Media.Brush)FindResource("DarkSpecularBrush");
                    TxtAppName.Foreground = WpfBrushes.White;
                    TxtStatus.Foreground = new SolidColorBrush(MediaColor.FromRgb(148, 163, 184));
                    BtnDismiss.Foreground = new SolidColorBrush(MediaColor.FromRgb(148, 163, 184));
                }

                if (_currentApps.Count == 0)
                {
                    TxtAppName.Text = "Mic Ready";
                    TxtStatus.Text = !string.IsNullOrWhiteSpace(_currentMicDevice) ? _currentMicDevice : "Ready to capture";
                    HudCard.ToolTip = "Mic Ready — Click to view Dashboard";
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

        private void ApplyHudStatusIcon(bool useClassic, System.Windows.Media.ImageSource? classicSource, MediaColor minimalColor, bool isSlashed, bool showNoDeviceBadge)
        {
            if (useClassic && classicSource != null)
            {
                StatusMicIcon.Visibility = Visibility.Collapsed;
                StatusDogIcon.Source = classicSource;
                StatusDogIcon.Visibility = Visibility.Visible;
                return;
            }

            StatusDogIcon.Visibility = Visibility.Collapsed;
            StatusMicIcon.Visibility = Visibility.Visible;
            StatusMicPath.Fill = new SolidColorBrush(minimalColor);
            StatusMicSlash.Visibility = isSlashed ? Visibility.Visible : Visibility.Collapsed;
            StatusNoDeviceBadge.Visibility = showNoDeviceBadge ? Visibility.Visible : Visibility.Collapsed;
        }

        private void OnCardClicked(object sender, MouseButtonEventArgs e)
        {
            if (e.OriginalSource is FrameworkElement fe && (fe == BtnDismiss || fe.Parent == BtnDismiss))
                return;

            if (!UserSettingsManager.Current.LeftClickOverlayOpensDashboard)
                return;

            OpenDashboardRequested?.Invoke();
        }

        public void HideImmediate()
        {
            Dispatcher.Invoke(() =>
            {
                _dismissTimer.Stop();
                _fadeIn?.Stop(HudCard);
                _fadeOut?.Stop(HudCard);
                Hide();
            });
        }

        public void HideNotification()
        {
            Dispatcher.Invoke(() =>
            {
                _dismissTimer.Stop();
                _fadeOut?.Begin(HudCard);
            });
        }

        public void DismissOverlay()
        {
            Dispatcher.Invoke(() =>
            {
                _isDismissedByUser = true;
                HideNotification();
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

        private static void OpenAppFileLocation(AppProcessDetails app)
        {
            if (!string.IsNullOrEmpty(app.ExecutablePath) && File.Exists(app.ExecutablePath))
            {
                try { Process.Start("explorer.exe", $"/select,\"{app.ExecutablePath}\""); } catch { }
            }
        }
    }
}
