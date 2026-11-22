using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using MediaColor = System.Windows.Media.Color;
using WpfContextMenu = System.Windows.Controls.ContextMenu;
using WpfMenuItem = System.Windows.Controls.MenuItem;
using WpfSeparator = System.Windows.Controls.Separator;
using MicDog.Core.Audio;
using MicDog.UI.About;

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

        private readonly DispatcherTimer _dismissTimer;
        private Storyboard? _fadeIn;
        private Storyboard? _fadeOut;
        private Storyboard? _dotPulse;

        private AppProcessDetails? _currentApp;
        private string _currentMicDevice = string.Empty;
        private bool _isDismissedByUser;
        private AboutWindow? _aboutWindow;

        public event Action? MuteToggleRequested;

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

            PositionBottomRight();
        }

        private void BuildCardContextMenu()
        {
            var menu = new WpfContextMenu();

            var openLocationItem = new WpfMenuItem { Header = "📁 Open File Location" };
            openLocationItem.Click += (s, e) => OpenAppFileLocation();

            var muteItem = new WpfMenuItem { Header = "🔇 Toggle Microphone Mute" };
            muteItem.Click += (s, e) => MuteToggleRequested?.Invoke();

            var aboutItem = new WpfMenuItem { Header = "ℹ About MicDog & Privacy" };
            aboutItem.Click += (s, e) => OnAboutClicked(s, e);

            var dismissItem = new WpfMenuItem { Header = "✕ Dismiss Overlay" };
            dismissItem.Click += (s, e) => OnDismissClicked(s, e);

            menu.Items.Add(openLocationItem);
            menu.Items.Add(muteItem);
            menu.Items.Add(aboutItem);
            menu.Items.Add(new WpfSeparator());
            menu.Items.Add(dismissItem);

            HudCard.ContextMenu = menu;
        }

        public void PositionBottomRight()
        {
            var workArea = SystemParameters.WorkArea;
            Left = workArea.Right - Width - 16;
            Top = workArea.Bottom - Height - 16;
        }

        public void ShowNotification(AppProcessDetails? app, string micDevice, bool isMuted, string overlayMode, int displayDurationMs = 3500)
        {
            Dispatcher.Invoke(() =>
            {
                if (overlayMode == "Disabled" || _isDismissedByUser)
                {
                    return;
                }

                _currentApp = app;
                _currentMicDevice = micDevice;
                _dismissTimer.Stop();

                string appName = app?.FriendlyName ?? "Microphone";
                TxtAppName.Text = appName;

                // Authentic App Icon display
                if (app?.AppIconSource != null)
                {
                    ImgAppIcon.Source = app.AppIconSource;
                    ImgAppIcon.Visibility = Visibility.Visible;
                    ImgFallback.Visibility = Visibility.Collapsed;
                }
                else
                {
                    ImgAppIcon.Source = null;
                    ImgAppIcon.Visibility = Visibility.Collapsed;
                    ImgFallback.Visibility = Visibility.Visible;
                }

                if (isMuted)
                {
                    TxtStatus.Text = "Microphone is Muted";
                    StatusDot.Fill = new SolidColorBrush(MediaColor.FromRgb(255, 69, 58));
                    StatusGlow.Fill = new SolidColorBrush(MediaColor.FromArgb(40, 255, 69, 58));
                    _dotPulse?.Stop();
                }
                else
                {
                    string micText = !string.IsNullOrWhiteSpace(micDevice) ? $"Mic: {micDevice}" : "Microphone active";
                    TxtStatus.Text = micText;
                    StatusDot.Fill = new SolidColorBrush(MediaColor.FromRgb(255, 59, 48));
                    StatusGlow.Fill = new SolidColorBrush(MediaColor.FromArgb(80, 255, 59, 48));
                    _dotPulse?.Begin();
                }

                // Deep Tooltip
                string tooltipText = $"Application: {appName}\n" +
                                     $"Executable: {(string.IsNullOrEmpty(app?.ExecutablePath) ? "Unknown" : app.ExecutablePath)}\n" +
                                     $"Process ID: {(app?.ProcessId > 0 ? app.ProcessId.ToString() : "N/A")}\n" +
                                     $"Input Device: {(!string.IsNullOrEmpty(micDevice) ? micDevice : "Default Device")}\n" +
                                     $"Protected by: MicDog (GPL-3.0)\n" +
                                     $"(Right-click for options)";
                HudCard.ToolTip = tooltipText;

                PositionBottomRight();
                _isDismissedByUser = false;
                Show();

                _fadeIn?.Begin(HudCard);

                if (overlayMode == "AutoDismiss")
                {
                    _dismissTimer.Interval = TimeSpan.FromMilliseconds(displayDurationMs);
                    _dismissTimer.Start();
                }
            });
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
            _isDismissedByUser = true;
            HideNotification();
        }

        private void OnAboutClicked(object sender, RoutedEventArgs e)
        {
            if (_aboutWindow == null || !_aboutWindow.IsLoaded)
            {
                _aboutWindow = new AboutWindow();
            }
            _aboutWindow.Show();
            _aboutWindow.Activate();
        }

        private void OpenAppFileLocation()
        {
            try
            {
                string path = _currentApp?.ExecutablePath ?? string.Empty;
                if (!string.IsNullOrEmpty(path) && File.Exists(path))
                {
                    Process.Start("explorer.exe", $"/select,\"{path}\"");
                }
                else if (!string.IsNullOrEmpty(_currentApp?.ExecutableDirectory) && Directory.Exists(_currentApp.ExecutableDirectory))
                {
                    Process.Start("explorer.exe", $"\"{_currentApp.ExecutableDirectory}\"");
                }
                else
                {
                    System.Windows.MessageBox.Show("Executable location could not be determined for this process.", "MicDog", MessageBoxButton.OK, MessageBoxImage.Information);
                }
            }
            catch (Exception ex)
            {
                System.Windows.MessageBox.Show($"Could not open location: {ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
    }
}
