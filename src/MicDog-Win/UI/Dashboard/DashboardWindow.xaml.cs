using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Navigation;
using WpfMessageBox = System.Windows.MessageBox;
using WpfProgressBar = System.Windows.Controls.ProgressBar;
using WpfButton = System.Windows.Controls.Button;
using WpfImage = System.Windows.Controls.Image;
using WpfBrush = System.Windows.Media.Brush;
using WpfBrushes = System.Windows.Media.Brushes;
using WpfColor = System.Windows.Media.Color;
using WpfOrientation = System.Windows.Controls.Orientation;
using WpfHorizontalAlignment = System.Windows.HorizontalAlignment;
using SolidColorBrush = System.Windows.Media.SolidColorBrush;
using System.Windows.Shapes;
using System.Windows.Media.Animation;
using MicDog.Config;
using MicDog.Core.Audio;
using MicDog.Core.Privacy;
using MicDog.Core.Storage;
using MicDog.Core.Updates;
using MicDog.UI.Theme;

namespace MicDog.UI.Dashboard
{
    public partial class DashboardWindow : Window
    {
        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;

        private readonly WasapiDeviceManager _deviceManager;
        private int _displayedHistoryCount;
        private int _currentTabIndex;
        private bool _isRecordingHotkey;
        private string _recordedHotkey = "Ctrl+Alt+M";
        private string _overlayStyle = AppConfig.Defaults.OverlayStyle;
        private string _overlayHorizontal = AppConfig.Defaults.OverlayHorizontal;
        private string _overlayVertical = AppConfig.Defaults.OverlayVertical;
        private List<AppProcessDetails> _activeSessions = new();
        private string _activeMicName = "Default Microphone";
        private string _latestReleaseUrl = AppConfig.GitHubLatestReleaseUrl;
        private readonly Dictionary<string, WpfProgressBar> _meterBars = new();

        public event Action? SettingsChanged;
        public event Action? MuteToggleRequested;

        public DashboardWindow()
        {
            InitializeComponent();
            _deviceManager = new WasapiDeviceManager();
            _deviceManager.MetersUpdated += OnDeviceMetersUpdated;

            _displayedHistoryCount = AppConfig.PrivacyLog.InitialDisplayCount;

            Loaded += OnWindowLoaded;
            Activated += (s, e) => UpdateStreamDeckStatusCard();
            Closing += (s, e) =>
            {
                e.Cancel = true;
                Hide();
                _deviceManager.StopMonitoring();
                MicDog.Core.MemoryHelper.TrimWorkingSet();
            };
        }

        private void UpdateStreamDeckStatusCard()
        {
            string manifestPath = System.IO.Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "Elgato", "StreamDeck", "Plugins", "com.appsphinx.micdog.sdPlugin", "manifest.json");

            if (File.Exists(manifestPath))
            {
                var green = new SolidColorBrush(WpfColor.FromRgb(16, 185, 129));
                DotStreamDeckStatus.Fill = green;
                TxtStreamDeckStatus.Foreground = green;
                TxtStreamDeckStatus.Text = "Elgato Stream Deck: Installed & Ready";
                RunStreamDeckDesc.Text = "Plugin detected. Monitor mic status & mute directly from your keypad. If keys don't respond, verify your firewall allows local loopback (127.0.0.1) for MicDog.StreamDeck.exe, or ";
                RunStreamDeckLink.Text = "reinstall the latest release.";
            }
            else
            {
                var amber = new SolidColorBrush(WpfColor.FromRgb(245, 158, 11));
                DotStreamDeckStatus.Fill = amber;
                TxtStreamDeckStatus.Foreground = amber;
                TxtStreamDeckStatus.Text = "Elgato Stream Deck: Not Installed";
                RunStreamDeckDesc.Text = "Plugin not detected. Run the installer with Stream Deck selected, or ";
                RunStreamDeckLink.Text = "download the latest release.";
            }
        }

        private void OnStreamDeckReleaseClicked(object sender, RoutedEventArgs e)
        {
            try
            {
                string latestUrl = $"{AppConfig.GitHubUrl.TrimEnd('/')}/releases/latest";
                Process.Start(new ProcessStartInfo(latestUrl) { UseShellExecute = true });
            }
            catch { }
        }

        private void OnWindowLoaded(object sender, RoutedEventArgs e)
        {
            LoadSettings();
            UpdateStreamDeckStatusCard();
            string savedTheme = UserSettingsManager.Current.Theme;
            ApplyTheme(savedTheme);

            CmbTheme.SelectionChanged += (s, args) =>
            {
                if (CmbTheme.SelectedItem is ComboBoxItem item && item.Tag is string thm)
                {
                    ApplyTheme(thm);
                }
            };

            CmbTrayIconStyle.SelectionChanged += (s, args) => UpdateTrayIconPreview();

            SystemThemeWatcher.ThemeChanged += isLight =>
            {
                Dispatcher.Invoke(() =>
                {
                    if (UserSettingsManager.Current.Theme.Equals("System", StringComparison.OrdinalIgnoreCase))
                    {
                        ApplyTheme("System");
                    }
                });
            };

            RenderActiveSessions();
            LoadDevices();
            LoadHistory();
            _deviceManager.StartMonitoring();
        }

        public void ApplyTheme(string theme)
        {
            bool isLight = theme.Equals("Light", StringComparison.OrdinalIgnoreCase);
            if (theme.Equals("System", StringComparison.OrdinalIgnoreCase))
            {
                isLight = SystemThemeWatcher.IsSystemLightTheme();
            }

            void SetColor(string k, byte r, byte g, byte b, byte a = 255) => Resources[k] = new SolidColorBrush(WpfColor.FromArgb(a, r, g, b));

            if (isLight)
            {
                SetColor("WindowBgBrush", 248, 250, 252);
                SetColor("CardBgBrush", 255, 255, 255);
                SetColor("CardSubtleBgBrush", 241, 245, 249);
                SetColor("BorderBrush", 226, 232, 240);
                SetColor("TextPrimaryBrush", 15, 23, 42);
                SetColor("TextSecondaryBrush", 100, 116, 139);
                SetColor("AccentBrush", 2, 132, 199);
                SetColor("ButtonBgBrush", 241, 245, 249);
                SetColor("ButtonHoverBrush", 226, 232, 240);
                SetColor("InputBgBrush", 255, 255, 255);
            }
            else
            {
                SetColor("WindowBgBrush", 14, 14, 18);
                SetColor("CardBgBrush", 24, 24, 29);
                SetColor("CardSubtleBgBrush", 20, 20, 24);
                SetColor("BorderBrush", 255, 255, 255, 41);
                SetColor("TextPrimaryBrush", 255, 255, 255);
                SetColor("TextSecondaryBrush", 148, 163, 184);
                SetColor("AccentBrush", 56, 189, 248);
                SetColor("ButtonBgBrush", 34, 34, 41);
                SetColor("ButtonHoverBrush", 51, 51, 63);
                SetColor("InputBgBrush", 36, 36, 44);
            }

            UpdateTitleBarTheme(isLight);
            SetActiveTab(_currentTabIndex);
            RenderActiveSessions();
            LoadDevices();
            LoadHistory();
        }

        private void UpdateTitleBarTheme(bool isLight)
        {
            try
            {
                var hwnd = new WindowInteropHelper(this).Handle;
                if (hwnd != IntPtr.Zero)
                {
                    int darkMode = isLight ? 0 : 1;
                    DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref darkMode, sizeof(int));
                }
            }
            catch { }
        }

        #region Segmented Navigation Bar
        private void SetActiveTab(int tabIndex)
        {
            _currentTabIndex = tabIndex;
            ViewDevices.Visibility = tabIndex == 0 ? Visibility.Visible : Visibility.Collapsed;
            ViewHistory.Visibility = tabIndex == 1 ? Visibility.Visible : Visibility.Collapsed;
            ViewSettings.Visibility = tabIndex == 2 ? Visibility.Visible : Visibility.Collapsed;
            ViewAbout.Visibility = tabIndex == 3 ? Visibility.Visible : Visibility.Collapsed;

            var activeBg = (WpfBrush)FindResource("ButtonBgBrush");
            var inactiveBg = WpfBrushes.Transparent;
            var activeFg = (WpfBrush)FindResource("TextPrimaryBrush");
            var inactiveFg = (WpfBrush)FindResource("TextSecondaryBrush");

            void StyleNav(WpfButton btn, bool active) { btn.Background = active ? activeBg : inactiveBg; btn.Foreground = active ? activeFg : inactiveFg; }
            StyleNav(NavBtnDevices, tabIndex == 0);
            StyleNav(NavBtnHistory, tabIndex == 1);
            StyleNav(NavBtnSettings, tabIndex == 2);
            StyleNav(NavBtnAbout, tabIndex == 3);

            if (tabIndex == 0) _deviceManager.StartMonitoring();
            else _deviceManager.StopMonitoring();

            if (tabIndex == 1) LoadHistory();
        }

        public void SelectDevicesTab() => SetActiveTab(0);

        private void OnNavDevicesClicked(object sender, RoutedEventArgs e) => SetActiveTab(0);
        private void OnNavHistoryClicked(object sender, RoutedEventArgs e) => SetActiveTab(1);
        private void OnNavSettingsClicked(object sender, RoutedEventArgs e) => SetActiveTab(2);
        private void OnNavAboutClicked(object sender, RoutedEventArgs e) => SetActiveTab(3);
        #endregion

        #region Microphones Hub & Live Meters
        public void UpdateActiveSessions(IReadOnlyList<AppProcessDetails> apps, string micName)
        {
            _activeSessions = apps.ToList();
            _activeMicName = micName;
            Dispatcher.Invoke(RenderActiveSessions);
        }

        private void RenderActiveSessions()
        {
            if (ActiveSessionsContainer == null) return;
            ActiveSessionsContainer.Children.Clear();
            TxtActiveSessionCount.Text = $"{_activeSessions.Count} Active";

            if (_activeSessions.Count == 0)
            {
                ActiveSessionsContainer.Children.Add(new TextBlock
                {
                    Text = "🛡️ All microphones idle — No applications currently capturing audio.",
                    Foreground = (WpfBrush)FindResource("TextSecondaryBrush"),
                    FontSize = 12.5,
                    Margin = new Thickness(0, 4, 0, 4)
                });
                return;
            }

            foreach (var app in _activeSessions)
            {
                var card = new Border
                {
                    Background = (WpfBrush)FindResource("ButtonBgBrush"),
                    BorderBrush = (WpfBrush)FindResource("BorderBrush"),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(8),
                    Padding = new Thickness(10, 8, 10, 8),
                    Margin = new Thickness(0, 0, 0, 6)
                };

                var grid = new Grid();
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(30) });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var icon = new WpfImage
                {
                    Width = 22,
                    Height = 22,
                    Source = app.AppIconSource,
                    HorizontalAlignment = WpfHorizontalAlignment.Left,
                    VerticalAlignment = VerticalAlignment.Center
                };

                var details = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 6, 0) };
                var titlePanel = new StackPanel { Orientation = WpfOrientation.Horizontal };
                titlePanel.Children.Add(new TextBlock { Text = app.FriendlyName, FontWeight = FontWeights.SemiBold, FontSize = 13, Foreground = (WpfBrush)FindResource("TextPrimaryBrush") });
                titlePanel.Children.Add(new TextBlock { Text = $" (PID: {app.ProcessId})", FontSize = 11, Foreground = (WpfBrush)FindResource("TextSecondaryBrush"), VerticalAlignment = VerticalAlignment.Center });

                var subPanel = new TextBlock
                {
                    Text = $"🎙️ {_activeMicName}",
                    FontSize = 11,
                    Foreground = (WpfBrush)FindResource("TextSecondaryBrush"),
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    Margin = new Thickness(0, 2, 0, 0)
                };

                string exePath = !string.IsNullOrEmpty(app.ExecutablePath) ? app.ExecutablePath : "Path Unavailable";
                var pathPanel = new TextBlock
                {
                    Text = $"📁 {exePath}",
                    FontSize = 10.5,
                    Opacity = 0.85,
                    Foreground = (WpfBrush)FindResource("TextSecondaryBrush"),
                    TextWrapping = TextWrapping.Wrap,
                    ToolTip = exePath,
                    Margin = new Thickness(0, 2, 0, 0)
                };

                details.Children.Add(titlePanel);
                details.Children.Add(subPanel);
                details.Children.Add(pathPanel);

                var actionsPanel = new StackPanel { Orientation = WpfOrientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                int pid = app.ProcessId;
                string friendlyName = app.FriendlyName;
                bool isMuted = WasapiCaptureMonitor.IsAppCaptureMuted(pid);

                var recBadge = new Border
                {
                    Background = new SolidColorBrush(WpfColor.FromArgb(28, 239, 68, 68)),
                    BorderBrush = new SolidColorBrush(WpfColor.FromArgb(90, 239, 68, 68)),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(4),
                    Padding = new Thickness(6, 1, 6, 1),
                    Margin = new Thickness(8, 0, 0, 0),
                    VerticalAlignment = VerticalAlignment.Center,
                    Visibility = isMuted ? Visibility.Collapsed : Visibility.Visible
                };

                var recDot = new System.Windows.Shapes.Ellipse
                {
                    Width = 7,
                    Height = 7,
                    Fill = new SolidColorBrush(WpfColor.FromRgb(239, 68, 68)),
                    Margin = new Thickness(0, 0, 5, 0),
                    VerticalAlignment = VerticalAlignment.Center
                };
                var blinkAnimation = new DoubleAnimation
                {
                    From = 1.0,
                    To = 0.2,
                    Duration = new Duration(TimeSpan.FromSeconds(0.7)),
                    AutoReverse = true,
                    RepeatBehavior = RepeatBehavior.Forever
                };
                recDot.BeginAnimation(UIElement.OpacityProperty, blinkAnimation);

                var recPanel = new StackPanel { Orientation = WpfOrientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                recPanel.Children.Add(recDot);
                recPanel.Children.Add(new TextBlock
                {
                    Text = "LIVE",
                    FontSize = 9.5,
                    FontWeight = FontWeights.Bold,
                    Foreground = new SolidColorBrush(WpfColor.FromRgb(239, 68, 68))
                });
                recBadge.Child = recPanel;
                titlePanel.Children.Add(recBadge);

                var mutedBadge = new Border
                {
                    Background = new SolidColorBrush(WpfColor.FromArgb(35, 239, 68, 68)),
                    BorderBrush = new SolidColorBrush(WpfColor.FromArgb(120, 239, 68, 68)),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(4),
                    Padding = new Thickness(6, 1, 6, 1),
                    Margin = new Thickness(8, 0, 0, 0),
                    VerticalAlignment = VerticalAlignment.Center,
                    Visibility = isMuted ? Visibility.Visible : Visibility.Collapsed,
                    Child = new TextBlock
                    {
                        Text = "MUTED",
                        FontSize = 9.5,
                        FontWeight = FontWeights.Bold,
                        Foreground = new SolidColorBrush(WpfColor.FromRgb(239, 68, 68))
                    }
                };
                titlePanel.Children.Add(mutedBadge);

                var muteBtn = new WpfButton
                {
                    Padding = new Thickness(10, 4, 10, 4),
                    FontSize = 11,
                    Cursor = System.Windows.Input.Cursors.Hand,
                    Margin = new Thickness(0, 0, 4, 0)
                };

                void SetMuteUiState(bool muted)
                {
                    mutedBadge.Visibility = muted ? Visibility.Visible : Visibility.Collapsed;
                    recBadge.Visibility = muted ? Visibility.Collapsed : Visibility.Visible;
                    if (muted)
                    {
                        muteBtn.Content = "Unmute";
                        muteBtn.ToolTip = "Microphone capture is blocked for this app. Click to unmute.";
                        muteBtn.Background = new SolidColorBrush(WpfColor.FromArgb(35, 239, 68, 68));
                        muteBtn.BorderBrush = new SolidColorBrush(WpfColor.FromArgb(160, 239, 68, 68));
                        muteBtn.Foreground = new SolidColorBrush(WpfColor.FromRgb(239, 68, 68));
                        muteBtn.FontWeight = FontWeights.SemiBold;
                    }
                    else
                    {
                        muteBtn.Content = "Mute";
                        muteBtn.ToolTip = "Mute this application's microphone stream";
                        muteBtn.Background = (WpfBrush)FindResource("ButtonBgBrush");
                        muteBtn.BorderBrush = (WpfBrush)FindResource("BorderBrush");
                        muteBtn.Foreground = (WpfBrush)FindResource("TextPrimaryBrush");
                        muteBtn.FontWeight = FontWeights.Medium;
                    }
                }

                SetMuteUiState(isMuted);

                muteBtn.Click += (s, e) =>
                {
                    bool newMute = WasapiCaptureMonitor.ToggleAppCaptureMute(pid);
                    SetMuteUiState(newMute);
                };

                var openBtn = new WpfButton
                {
                    Content = "📁",
                    Width = 28,
                    Height = 26,
                    Padding = new Thickness(0),
                    FontSize = 11,
                    Cursor = System.Windows.Input.Cursors.Hand,
                    ToolTip = "Open Executable Location",
                    Margin = new Thickness(0, 0, 4, 0)
                };
                string path = app.ExecutablePath;
                openBtn.Click += (s, e) =>
                {
                    if (!string.IsNullOrEmpty(path) && File.Exists(path))
                    {
                        try { Process.Start("explorer.exe", $"/select,\"{path}\""); } catch { }
                    }
                };

                var endBtn = new WpfButton
                {
                    Content = "🛑 End Task",
                    Padding = new Thickness(8, 3, 8, 3),
                    FontSize = 11,
                    FontWeight = FontWeights.Medium,
                    Foreground = new SolidColorBrush(WpfColor.FromRgb(239, 68, 68)),
                    Cursor = System.Windows.Input.Cursors.Hand,
                    ToolTip = "Terminate this application process"
                };
                endBtn.Click += (s, e) =>
                {
                    var res = WpfMessageBox.Show(
                        $"Are you sure you want to terminate {friendlyName} (PID: {pid})?\n\nAny unsaved work in this application will be lost.",
                        "End Task Confirmation",
                        MessageBoxButton.YesNo,
                        MessageBoxImage.Warning);

                    if (res == MessageBoxResult.Yes)
                    {
                        try
                        {
                            var proc = Process.GetProcessById(pid);
                            proc.Kill();
                            _activeSessions.RemoveAll(x => x.ProcessId == pid);
                            RenderActiveSessions();
                        }
                        catch (Exception ex)
                        {
                            WpfMessageBox.Show($"Could not terminate process: {ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
                        }
                    }
                };

                var ruleGearBtn = new WpfButton
                {
                    Content = "⚙",
                    ToolTip = "Whitelist / Blacklist options",
                    Padding = new Thickness(8, 4, 8, 4),
                    FontSize = 12,
                    Cursor = System.Windows.Input.Cursors.Hand,
                    Margin = new Thickness(4, 0, 0, 0)
                };
                ruleGearBtn.Click += (s, e) => ShowLiveSessionRulePopup(ruleGearBtn, app);

                if (MicAccessPolicy.Evaluate(app) == AppAccessDecision.PromptRequired)
                {
                    var allowBtn = new WpfButton
                    {
                        Content = "✓ Allow",
                        ToolTip = "Allow this app for the current session",
                        Padding = new Thickness(8, 4, 8, 4),
                        FontSize = 11,
                        Background = new SolidColorBrush(WpfColor.FromArgb(35, 22, 163, 74)),
                        BorderBrush = new SolidColorBrush(WpfColor.FromArgb(140, 22, 163, 74)),
                        Foreground = new SolidColorBrush(WpfColor.FromRgb(74, 222, 128)),
                        FontWeight = FontWeights.SemiBold,
                        Cursor = System.Windows.Input.Cursors.Hand,
                        Margin = new Thickness(0, 0, 4, 0)
                    };
                    allowBtn.Click += (s, e) =>
                    {
                        MicAccessPolicy.ApproveSession(app);
                        RenderActiveSessions();
                    };
                    actionsPanel.Children.Add(allowBtn);
                }

                actionsPanel.Children.Add(muteBtn);
                actionsPanel.Children.Add(openBtn);
                actionsPanel.Children.Add(endBtn);
                actionsPanel.Children.Add(ruleGearBtn);

                Grid.SetColumn(icon, 0);
                Grid.SetColumn(details, 1);
                Grid.SetColumn(actionsPanel, 2);

                grid.Children.Add(icon);
                grid.Children.Add(details);
                grid.Children.Add(actionsPanel);
                card.Child = grid;

                ActiveSessionsContainer.Children.Add(card);
            }
        }
        private void LoadDevices()
        {
            DeviceListContainer.Children.Clear();
            _meterBars.Clear();

            var devices = _deviceManager.GetConnectedDevices();
            if (devices.Count == 0)
            {
                DeviceListContainer.Children.Add(new TextBlock
                {
                    Text = "No active audio capture devices found.",
                    Foreground = (WpfBrush)FindResource("TextSecondaryBrush"),
                    Margin = new Thickness(0, 14, 0, 0),
                    FontSize = 13
                });
                return;
            }

            foreach (var d in devices)
            {
                var card = new Border
                {
                    Background = (WpfBrush)FindResource("CardBgBrush"),
                    BorderBrush = (WpfBrush)FindResource("BorderBrush"),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(12),
                    Padding = new Thickness(16, 12, 16, 12),
                    Margin = new Thickness(0, 0, 0, 10)
                };

                var grid = new Grid();
                grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

                var headerPanel = new StackPanel { Orientation = WpfOrientation.Horizontal };
                headerPanel.Children.Add(new TextBlock { Text = d.Name, FontWeight = FontWeights.SemiBold, FontSize = 14, Foreground = (WpfBrush)FindResource("TextPrimaryBrush") });

                if (d.IsDefault)
                {
                    headerPanel.Children.Add(new Border
                    {
                        Background = new SolidColorBrush(WpfColor.FromArgb(40, 56, 189, 248)),
                        CornerRadius = new CornerRadius(4),
                        Padding = new Thickness(6, 2, 6, 2),
                        Margin = new Thickness(10, 0, 0, 0),
                        Child = new TextBlock { Text = "DEFAULT MIC", FontSize = 10, Foreground = (WpfBrush)FindResource("AccentBrush"), FontWeight = FontWeights.Bold }
                    });
                }

                var meter = new WpfProgressBar
                {
                    Height = 8,
                    Margin = new Thickness(0, 10, 0, 2),
                    Minimum = 0,
                    Maximum = 1.0,
                    Value = d.PeakLevel,
                    Foreground = new SolidColorBrush(WpfColor.FromRgb(52, 199, 89)),
                    Background = new SolidColorBrush(WpfColor.FromArgb(35, 128, 128, 128)),
                    BorderThickness = new Thickness(0)
                };

                _meterBars[d.Id] = meter;

                Grid.SetRow(headerPanel, 0);
                Grid.SetRow(meter, 1);
                grid.Children.Add(headerPanel);
                grid.Children.Add(meter);
                card.Child = grid;

                DeviceListContainer.Children.Add(card);
            }
        }

        private void OnDeviceMetersUpdated(List<AudioDeviceInfo> devices)
        {
            Dispatcher.Invoke(() =>
            {
                foreach (var d in devices)
                {
                    if (_meterBars.TryGetValue(d.Id, out var bar))
                    {
                        bar.Value = d.PeakLevel;
                        if (d.PeakLevel > 0.85) bar.Foreground = new SolidColorBrush(WpfColor.FromRgb(255, 69, 58));
                        else if (d.PeakLevel > 0.5) bar.Foreground = new SolidColorBrush(WpfColor.FromRgb(255, 179, 64));
                        else bar.Foreground = new SolidColorBrush(WpfColor.FromRgb(52, 199, 89));
                    }
                }
            });
        }
        #endregion

        #region Privacy History
        private void LoadHistory()
        {
            HistoryListContainer.Children.Clear();
            var all = PrivacyHistoryManager.GetAllEntries();

            TxtHistorySummary.Text = $"Microphone Access Log ({all.Count} entries)";

            var displayed = all.Take(_displayedHistoryCount).ToList();
            if (displayed.Count == 0)
            {
                HistoryListContainer.Children.Add(new TextBlock
                {
                    Text = "No microphone access recorded yet.",
                    Foreground = (WpfBrush)FindResource("TextSecondaryBrush"),
                    Margin = new Thickness(0, 24, 0, 0),
                    FontSize = 13,
                    HorizontalAlignment = WpfHorizontalAlignment.Center
                });
                BtnShowMore.Visibility = Visibility.Collapsed;
                return;
            }

            foreach (var item in displayed)
            {
                var card = new Border
                {
                    Background = (WpfBrush)FindResource("CardBgBrush"),
                    BorderBrush = (WpfBrush)FindResource("BorderBrush"),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(10),
                    Padding = new Thickness(14, 10, 14, 10),
                    Margin = new Thickness(0, 0, 0, 8)
                };

                var grid = new Grid();
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var leftStack = new StackPanel();
                leftStack.Children.Add(new TextBlock { Text = item.AppName, FontWeight = FontWeights.Bold, FontSize = 13.5, Foreground = (WpfBrush)FindResource("TextPrimaryBrush") });
                leftStack.Children.Add(new TextBlock { Text = $"{item.MicrophoneDevice} • {item.FormattedTime}", FontSize = 11.5, Foreground = (WpfBrush)FindResource("TextSecondaryBrush"), Margin = new Thickness(0, 2, 0, 0) });

                var durBadge = new Border
                {
                    Background = item.IsActive ? new SolidColorBrush(WpfColor.FromArgb(40, 255, 69, 58)) : new SolidColorBrush(WpfColor.FromArgb(40, 56, 189, 248)),
                    CornerRadius = new CornerRadius(6),
                    Padding = new Thickness(8, 4, 8, 4),
                    VerticalAlignment = VerticalAlignment.Center,
                    Child = new TextBlock
                    {
                        Text = item.FormattedDuration,
                        FontSize = 12,
                        Foreground = item.IsActive ? new SolidColorBrush(WpfColor.FromRgb(255, 69, 58)) : (WpfBrush)FindResource("AccentBrush"),
                        FontWeight = FontWeights.SemiBold
                    }
                };

                Grid.SetColumn(leftStack, 0);
                Grid.SetColumn(durBadge, 1);
                grid.Children.Add(leftStack);
                grid.Children.Add(durBadge);

                card.Child = grid;
                HistoryListContainer.Children.Add(card);
            }

            BtnShowMore.Visibility = all.Count > _displayedHistoryCount ? Visibility.Visible : Visibility.Collapsed;
        }

        private void OnShowMoreClicked(object sender, RoutedEventArgs e)
        {
            _displayedHistoryCount += AppConfig.PrivacyLog.InitialDisplayCount;
            LoadHistory();
        }

        private void OnClearHistoryClicked(object sender, RoutedEventArgs e)
        {
            if (WpfMessageBox.Show("Are you sure you want to clear your microphone privacy history?", "Clear History", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
            {
                PrivacyHistoryManager.Clear();
                LoadHistory();
            }
        }
        #endregion

        #region Settings & Actions
        private void LoadSettings()
        {
            TxtAppTitle.Text = AppConfig.DisplayName;
            TxtAboutVersion.Text = $"v{AppConfig.Version} by {AppConfig.Developer} • {AppConfig.Vendor}";
            TxtUpdateCurrentVersion.Text = $"Current version: v{AppConfig.Version}";
            if (Uri.TryCreate(AppConfig.GitHubUrl, UriKind.Absolute, out var ghUri))
            {
                LnkGitHub.NavigateUri = ghUri;
                TxtGitHubUrl.Text = AppConfig.GitHubUrl;
            }

            var s = UserSettingsManager.Current;
            ChkRunAtStartup.IsChecked = s.RunAtStartup;
            ChkAutoCheckForUpdates.IsChecked = s.AutoCheckForUpdates;
            ChkEnableMuteSound.IsChecked = s.EnableAudioFeedback && s.EnableMuteSound;
            ChkEnableUnmuteSound.IsChecked = s.EnableAudioFeedback && s.EnableUnmuteSound;
            _recordedHotkey = s.MuteHotkey;
            TxtHotkeyDisplay.Text = string.IsNullOrWhiteSpace(_recordedHotkey) ? "None (Click to set)" : _recordedHotkey;
            _overlayStyle = string.IsNullOrWhiteSpace(s.OverlayStyle) ? AppConfig.Defaults.OverlayStyle : s.OverlayStyle;
            _overlayHorizontal = s.OverlayHorizontal;
            _overlayVertical = s.OverlayVertical;
            UpdateOverlayPositionButtons();
            ChkIgnoreSoundSettings.IsChecked = s.IgnoreSoundSettings;
            ChkAutoMuteOnIdle.IsChecked = s.AutoMuteOnIdle;
            TxtIdleTimeout.Text = s.AutoMuteIdleTimeoutMinutes.ToString();

            SelectComboBoxTag(CmbRuleRecording, s.OverlayRecordingRule);
            SelectComboBoxTag(CmbRuleMuted, s.OverlayMutedRule);
            SelectComboBoxTag(CmbRuleReady, s.OverlayReadyRule);
            SelectComboBoxTag(CmbRuleNoDevice, s.OverlayNoDeviceRule);
            SelectComboBoxTag(CmbRuleAppBlocked, s.OverlayAppBlockedRule);
            SelectComboBoxTag(CmbProtectionMode, s.ProtectionMode);
            ChkKeepSessionAllowUntilExit.IsChecked = s.KeepSessionAllowUntilAppExits;
            UpdateRulesVisibilityForSelectedMode();
            RefreshRuleLists();
            TxtOverlayAutoHideSec.Text = Math.Max(1, s.OverlayAutoHideSeconds).ToString();
            ChkLeftClickOpensDashboard.IsChecked = s.LeftClickOverlayOpensDashboard;

            SelectComboBoxTag(CmbTheme, s.Theme);
            SelectComboBoxTag(CmbTrayIconStyle, s.TrayIconStyle);
            UpdateTrayIconPreview();
        }

        private void UpdateTrayIconPreview()
        {
            string style = (CmbTrayIconStyle.SelectedItem as ComboBoxItem)?.Tag as string ?? AppConfig.Defaults.TrayIconStyle;
            var (ready, muted, noMic) = MicDog.UI.Tray.IconGenerator.CreateStateIcons(style);
            using var rec = MicDog.UI.Tray.IconGenerator.CreateRecordingIcon(true);
            using var dog = MicDog.UI.Tray.IconGenerator.CreateDogModeIcon();
            using (ready)
            using (muted)
            using (noMic)
            {
                ImgPreviewReady.Source = MicDog.UI.Tray.IconGenerator.ToImageSource(ready);
                ImgPreviewRecording.Source = MicDog.UI.Tray.IconGenerator.ToImageSource(rec);
                ImgPreviewMuted.Source = MicDog.UI.Tray.IconGenerator.ToImageSource(muted);
                ImgPreviewNoMic.Source = MicDog.UI.Tray.IconGenerator.ToImageSource(noMic);
                ImgPreviewDogMode.Source = MicDog.UI.Tray.IconGenerator.ToImageSource(dog);
            }
        }

        private System.Windows.Controls.Primitives.Popup? _liveRulePopup;

        private void ShowLiveSessionRulePopup(WpfButton anchor, AppProcessDetails app)
        {
            if (_liveRulePopup != null && _liveRulePopup.IsOpen)
            {
                _liveRulePopup.IsOpen = false;
                if (_liveRulePopup.PlacementTarget == anchor) return;
            }

            string nameKey = MicAccessPolicy.ResolveAppKey(app, exactPath: false);
            string exactKey = MicAccessPolicy.ResolveAppKey(app, exactPath: true);
            bool hasDistinctExact = !string.IsNullOrWhiteSpace(app.ExecutablePath) &&
                                    !string.Equals(nameKey, exactKey, StringComparison.OrdinalIgnoreCase);

            var stack = new StackPanel();
            if (MicAccessPolicy.IsWhitelisted(app))
            {
                stack.Children.Add(MakeDarkPopupBtn($"✕ Remove {nameKey} from Whitelist", WpfColor.FromRgb(248, 113, 113), () =>
                {
                    MicAccessPolicy.RemoveFromWhitelist(nameKey);
                    if (hasDistinctExact) MicAccessPolicy.RemoveFromWhitelist(exactKey);
                    RefreshRuleLists();
                    RenderActiveSessions();
                }));
            }
            else
            {
                stack.Children.Add(MakeDarkPopupBtn($"✓ Whitelist ({nameKey} — By Name)", WpfColor.FromRgb(74, 222, 128), () =>
                {
                    AddRuleAndRefresh(nameKey, isWhitelist: true);
                    RenderActiveSessions();
                }));
                if (hasDistinctExact)
                {
                    stack.Children.Add(MakeDarkPopupBtn($"✓ Whitelist (Exact .exe)", WpfColor.FromRgb(74, 222, 128), () =>
                    {
                        AddRuleAndRefresh(exactKey, isWhitelist: true);
                        RenderActiveSessions();
                    }));
                }
            }

            stack.Children.Add(new Border { Height = 1, Background = new SolidColorBrush(WpfColor.FromArgb(40, 255, 255, 255)), Margin = new Thickness(4, 3, 4, 3) });

            if (MicAccessPolicy.IsBlacklisted(app))
            {
                stack.Children.Add(MakeDarkPopupBtn($"✓ Remove {nameKey} from Blacklist", WpfColor.FromRgb(74, 222, 128), () =>
                {
                    MicAccessPolicy.RemoveFromBlacklist(nameKey);
                    if (hasDistinctExact) MicAccessPolicy.RemoveFromBlacklist(exactKey);
                    RefreshRuleLists();
                    RenderActiveSessions();
                }));
            }
            else
            {
                stack.Children.Add(MakeDarkPopupBtn($"✕ Blacklist ({nameKey} — By Name)", WpfColor.FromRgb(248, 113, 113), () =>
                {
                    MicAccessPolicy.AddToBlacklist(nameKey, app.ProcessId);
                    RefreshRuleLists();
                    RenderActiveSessions();
                }));
                if (hasDistinctExact)
                {
                    stack.Children.Add(MakeDarkPopupBtn($"✕ Blacklist (Exact .exe)", WpfColor.FromRgb(248, 113, 113), () =>
                    {
                        MicAccessPolicy.AddToBlacklist(exactKey, app.ProcessId);
                        RefreshRuleLists();
                        RenderActiveSessions();
                    }));
                }
            }

            var card = new Border
            {
                Background = new SolidColorBrush(WpfColor.FromArgb(248, 20, 23, 36)),
                BorderBrush = new SolidColorBrush(WpfColor.FromRgb(56, 189, 248)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(6),
                Child = stack
            };

            _liveRulePopup = new System.Windows.Controls.Primitives.Popup
            {
                PlacementTarget = anchor,
                Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom,
                AllowsTransparency = true,
                StaysOpen = false,
                Child = card
            };
            _liveRulePopup.IsOpen = true;
        }

        private WpfButton MakeDarkPopupBtn(string text, WpfColor fgColor, Action onClick)
        {
            var normalBg = System.Windows.Media.Brushes.Transparent;
            var hoverBg = new SolidColorBrush(WpfColor.FromArgb(28, 255, 255, 255));
            var btn = new WpfButton
            {
                Content = text,
                Foreground = new SolidColorBrush(fgColor),
                Background = normalBg,
                BorderThickness = new Thickness(0),
                Padding = new Thickness(10, 5, 12, 5),
                HorizontalContentAlignment = WpfHorizontalAlignment.Left,
                FontSize = 11.5,
                FontWeight = FontWeights.Medium,
                Cursor = System.Windows.Input.Cursors.Hand
            };
            btn.MouseEnter += (s, e) => btn.Background = hoverBg;
            btn.MouseLeave += (s, e) => btn.Background = normalBg;
            btn.Click += (s, e) =>
            {
                if (_liveRulePopup != null) _liveRulePopup.IsOpen = false;
                onClick();
            };
            return btn;
        }

        private void OnProtectionModeSelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            UpdateRulesVisibilityForSelectedMode();
        }

        private void UpdateRulesVisibilityForSelectedMode()
        {
            if (PanelRulesGrid == null || PanelTempAllowOption == null || PanelWhitelist == null || TxtGlobalMuteNote == null)
                return;

            string raw = (CmbProtectionMode.SelectedItem as ComboBoxItem)?.Tag as string ?? MicAccessPolicy.CurrentMode.ToString();
            if (!Enum.TryParse<ProtectionMode>(raw, true, out var mode)) mode = ProtectionMode.Normal;

            switch (mode)
            {
                case ProtectionMode.DogMode:
                    if (TxtModeDescription != null)
                        TxtModeDescription.Text = "Blocks all apps by default and asks permission each time an app requests the mic (except Whitelist/Blacklist).";
                    PanelTempAllowOption.Visibility = Visibility.Visible;
                    PanelWhitelist.Visibility = Visibility.Visible;
                    PanelBlacklist.Margin = new Thickness(6, 0, 0, 0);
                    PanelRulesGrid.Columns = 2;
                    PanelRulesGrid.Visibility = Visibility.Visible;
                    TxtGlobalMuteNote.Visibility = Visibility.Collapsed;
                    break;

                case ProtectionMode.GlobalMute:
                    if (TxtModeDescription != null)
                        TxtModeDescription.Text = "Total kill switch — hard-mutes the microphone for all apps, ignoring Whitelist.";
                    PanelTempAllowOption.Visibility = Visibility.Collapsed;
                    PanelRulesGrid.Visibility = Visibility.Collapsed;
                    TxtGlobalMuteNote.Visibility = Visibility.Visible;
                    break;

                default: // ProtectionMode.Normal
                    if (TxtModeDescription != null)
                        TxtModeDescription.Text = "Monitors microphone usage and shows live alerts. Only Blacklisted apps are blocked.";
                    PanelTempAllowOption.Visibility = Visibility.Collapsed;
                    PanelWhitelist.Visibility = Visibility.Collapsed;
                    PanelBlacklist.Margin = new Thickness(0);
                    PanelRulesGrid.Columns = 1;
                    PanelRulesGrid.Visibility = Visibility.Visible;
                    TxtGlobalMuteNote.Visibility = Visibility.Collapsed;
                    break;
            }
        }

        private void RefreshRuleLists()
        {
            if (WhitelistContainer == null || BlacklistContainer == null) return;
            RenderRuleRows(WhitelistContainer, UserSettingsManager.Current.WhitelistedApps, isWhitelist: true);
            RenderRuleRows(BlacklistContainer, UserSettingsManager.Current.BlacklistedApps, isWhitelist: false);
        }

        private void RenderRuleRows(StackPanel container, IReadOnlyList<string> entries, bool isWhitelist)
        {
            container.Children.Clear();
            if (entries.Count == 0)
            {
                container.Children.Add(new TextBlock
                {
                    Text = isWhitelist ? "No whitelisted apps yet." : "No blacklisted apps yet.",
                    FontSize = 11.5,
                    Foreground = (WpfBrush)FindResource("TextSecondaryBrush"),
                    Margin = new Thickness(6, 6, 6, 6)
                });
                return;
            }

            foreach (string entry in entries)
            {
                bool isExact = entry.Contains('\\') || entry.Contains('/');
                string displayName = isExact ? System.IO.Path.GetFileName(entry) : entry;
                string? folderPath = isExact ? System.IO.Path.GetDirectoryName(entry) : null;

                var row = new Grid { Margin = new Thickness(3, 3, 3, 3) };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var textStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 6, 0) };
                textStack.Children.Add(new TextBlock
                {
                    Text = displayName,
                    ToolTip = entry,
                    FontSize = 12,
                    FontWeight = FontWeights.Medium,
                    Foreground = (WpfBrush)FindResource("TextPrimaryBrush"),
                    TextTrimming = TextTrimming.CharacterEllipsis
                });
                if (!string.IsNullOrWhiteSpace(folderPath))
                {
                    textStack.Children.Add(new TextBlock
                    {
                        Text = $"📁 {folderPath}",
                        ToolTip = entry,
                        FontSize = 10,
                        Foreground = (WpfBrush)FindResource("TextSecondaryBrush"),
                        TextTrimming = TextTrimming.CharacterEllipsis
                    });
                }

                var badge = new Border
                {
                    Background = new SolidColorBrush(isExact ? WpfColor.FromArgb(30, 245, 158, 11) : WpfColor.FromArgb(30, 56, 189, 248)),
                    CornerRadius = new CornerRadius(5),
                    Padding = new Thickness(6, 2, 6, 2),
                    Margin = new Thickness(0, 0, 6, 0),
                    VerticalAlignment = VerticalAlignment.Center,
                    ToolTip = isExact ? $"Only this exact .exe: {entry}" : "Matches this .exe name anywhere",
                    Child = new TextBlock
                    {
                        Text = isExact ? "Exact .exe" : "By Name",
                        FontSize = 10,
                        Foreground = new SolidColorBrush(isExact ? WpfColor.FromRgb(251, 191, 36) : WpfColor.FromRgb(56, 189, 248))
                    }
                };

                var delBtn = new WpfButton
                {
                    Content = "✕",
                    FontSize = 10.5,
                    Padding = new Thickness(6, 2, 6, 2),
                    Background = System.Windows.Media.Brushes.Transparent,
                    BorderThickness = new Thickness(0),
                    Foreground = new SolidColorBrush(WpfColor.FromRgb(248, 113, 113)),
                    Cursor = System.Windows.Input.Cursors.Hand,
                    ToolTip = $"Remove {displayName}"
                };
                delBtn.Click += (s, e) =>
                {
                    if (isWhitelist) MicAccessPolicy.RemoveFromWhitelist(entry);
                    else MicAccessPolicy.RemoveFromBlacklist(entry);
                    RefreshRuleLists();
                    SettingsChanged?.Invoke();
                };

                Grid.SetColumn(textStack, 0);
                Grid.SetColumn(badge, 1);
                Grid.SetColumn(delBtn, 2);
                row.Children.Add(textStack);
                row.Children.Add(badge);
                row.Children.Add(delBtn);
                container.Children.Add(row);
            }
        }

        private System.Windows.Controls.Primitives.Popup? _appPickerPopup;

        private void OnAddWhitelistPickerClicked(object sender, RoutedEventArgs e)
        {
            if (sender is WpfButton btn) ShowAddAppPicker(btn, isWhitelist: true);
        }

        private void OnAddBlacklistPickerClicked(object sender, RoutedEventArgs e)
        {
            if (sender is WpfButton btn) ShowAddAppPicker(btn, isWhitelist: false);
        }

        private void ShowAddAppPicker(WpfButton anchor, bool isWhitelist)
        {
            if (_appPickerPopup != null && _appPickerPopup.IsOpen)
            {
                _appPickerPopup.IsOpen = false;
                if (_appPickerPopup.PlacementTarget == anchor) return;
            }

            var root = new StackPanel();
            root.Children.Add(new TextBlock
            {
                Text = isWhitelist ? "Add to Whitelist (Recent Mic Apps)" : "Add to Blacklist (Recent Mic Apps)",
                FontWeight = FontWeights.SemiBold,
                FontSize = 12.5,
                Foreground = new SolidColorBrush(WpfColor.FromRgb(56, 189, 248)),
                Margin = new Thickness(4, 2, 4, 8)
            });

            var recentApps = PrivacyHistoryManager.GetAllEntries()
                .Where(e => !string.IsNullOrWhiteSpace(e.ExecutablePath))
                .GroupBy(e => e.ExecutablePath, StringComparer.OrdinalIgnoreCase)
                .Select(g => g.First())
                .Take(8)
                .ToList();

            var listPanel = new StackPanel();
            if (recentApps.Count == 0)
            {
                listPanel.Children.Add(new TextBlock
                {
                    Text = "No recent mic apps recorded yet. Use Browse below.",
                    FontSize = 11.5,
                    Foreground = new SolidColorBrush(WpfColor.FromRgb(148, 163, 184)),
                    Margin = new Thickness(4, 4, 4, 8)
                });
            }
            else
            {
                foreach (var item in recentApps)
                {
                    string exeName = System.IO.Path.GetFileName(item.ExecutablePath);
                    var rGrid = new Grid { Margin = new Thickness(2, 2, 2, 4) };
                    rGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                    rGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                    rGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                    var info = new StackPanel { Margin = new Thickness(2, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
                    info.Children.Add(new TextBlock { Text = string.IsNullOrWhiteSpace(item.AppName) ? exeName : item.AppName, Foreground = System.Windows.Media.Brushes.White, FontSize = 12, FontWeight = FontWeights.Medium });
                    info.Children.Add(new TextBlock { Text = item.ExecutablePath, Foreground = new SolidColorBrush(WpfColor.FromRgb(148, 163, 184)), FontSize = 10, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 210, ToolTip = item.ExecutablePath });

                    var btnAny = new WpfButton { Content = "By Name", Padding = new Thickness(7, 3, 7, 3), Margin = new Thickness(0, 0, 4, 0), FontSize = 10.5, Cursor = System.Windows.Input.Cursors.Hand, ToolTip = $"Match {exeName} anywhere (survives updates)" };
                    btnAny.Click += (s, args) =>
                    {
                        AddRuleAndRefresh(exeName, isWhitelist);
                        if (_appPickerPopup != null) _appPickerPopup.IsOpen = false;
                    };

                    var btnExact = new WpfButton { Content = "Exact .exe", Padding = new Thickness(7, 3, 7, 3), FontSize = 10.5, Cursor = System.Windows.Input.Cursors.Hand, ToolTip = $"Match only {item.ExecutablePath}" };
                    btnExact.Click += (s, args) =>
                    {
                        AddRuleAndRefresh(item.ExecutablePath, isWhitelist);
                        if (_appPickerPopup != null) _appPickerPopup.IsOpen = false;
                    };

                    Grid.SetColumn(info, 0);
                    Grid.SetColumn(btnAny, 1);
                    Grid.SetColumn(btnExact, 2);
                    rGrid.Children.Add(info);
                    rGrid.Children.Add(btnAny);
                    rGrid.Children.Add(btnExact);
                    listPanel.Children.Add(rGrid);
                }
            }

            root.Children.Add(new ScrollViewer { MaxHeight = 200, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = listPanel });
            root.Children.Add(new Border { Height = 1, Background = new SolidColorBrush(WpfColor.FromArgb(40, 255, 255, 255)), Margin = new Thickness(2, 6, 2, 6) });

            var footer = new Grid();
            footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            footer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var browseExact = new WpfButton { Content = "📁 Browse .exe...", Padding = new Thickness(8, 4, 8, 4), Margin = new Thickness(0, 0, 8, 0), FontSize = 11, Cursor = System.Windows.Input.Cursors.Hand, ToolTip = "Pick a specific .exe file (Exact .exe)" };
            browseExact.Click += (s, args) =>
            {
                if (_appPickerPopup != null) _appPickerPopup.IsOpen = false;
                string picked = BrowseForAppKey("Select Application (.exe)", exactPath: true);
                if (!string.IsNullOrEmpty(picked)) AddRuleAndRefresh(picked, isWhitelist);
            };

            var nameInput = new System.Windows.Controls.TextBox
            {
                Background = new SolidColorBrush(WpfColor.FromRgb(30, 35, 52)),
                Foreground = System.Windows.Media.Brushes.White,
                BorderBrush = new SolidColorBrush(WpfColor.FromRgb(71, 85, 105)),
                Padding = new Thickness(6, 4, 6, 4),
                Margin = new Thickness(0, 0, 4, 0),
                FontSize = 11,
                ToolTip = "Type .exe name (e.g. Discord.exe)"
            };
            var addByNameBtn = new WpfButton { Content = "Add By Name", Padding = new Thickness(8, 4, 8, 4), FontSize = 11, Cursor = System.Windows.Input.Cursors.Hand };
            addByNameBtn.Click += (s, args) =>
            {
                string val = nameInput.Text.Trim().Trim('"');
                if (string.IsNullOrEmpty(val)) return;
                if (val.Contains('\\') || val.Contains('/')) val = System.IO.Path.GetFileName(val);
                if (!val.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) val += ".exe";
                AddRuleAndRefresh(val, isWhitelist);
                if (_appPickerPopup != null) _appPickerPopup.IsOpen = false;
            };

            Grid.SetColumn(browseExact, 0);
            Grid.SetColumn(nameInput, 1);
            Grid.SetColumn(addByNameBtn, 2);
            footer.Children.Add(browseExact);
            footer.Children.Add(nameInput);
            footer.Children.Add(addByNameBtn);
            root.Children.Add(footer);

            var card = new Border
            {
                Background = new SolidColorBrush(WpfColor.FromArgb(248, 20, 23, 36)),
                BorderBrush = new SolidColorBrush(WpfColor.FromRgb(56, 189, 248)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(10),
                Width = 410,
                Child = root
            };

            _appPickerPopup = new System.Windows.Controls.Primitives.Popup
            {
                PlacementTarget = anchor,
                Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom,
                AllowsTransparency = true,
                StaysOpen = false,
                Child = card
            };
            _appPickerPopup.IsOpen = true;
        }

        private void AddRuleAndRefresh(string rule, bool isWhitelist)
        {
            if (isWhitelist) MicAccessPolicy.AddToWhitelist(rule);
            else MicAccessPolicy.AddToBlacklist(rule);
            RefreshRuleLists();
            SettingsChanged?.Invoke();
        }

        private static string BrowseForAppKey(string title, bool exactPath)
        {
            var dlg = new Microsoft.Win32.OpenFileDialog
            {
                Title = title,
                Filter = "Applications (*.exe)|*.exe|All files (*.*)|*.*",
                CheckFileExists = true
            };
            if (dlg.ShowDialog() != true || string.IsNullOrWhiteSpace(dlg.FileName))
                return string.Empty;

            return exactPath ? dlg.FileName : System.IO.Path.GetFileName(dlg.FileName);
        }

        private System.Windows.Controls.Primitives.Popup? _infoPopup;

        private void OnInfoIconClicked(object sender, RoutedEventArgs e)
        {
            if (sender is not WpfButton btn || btn.Tag is not string infoText) return;
            if (_infoPopup != null && _infoPopup.IsOpen)
            {
                _infoPopup.IsOpen = false;
                if (_infoPopup.PlacementTarget == btn) return;
            }

            var card = new Border
            {
                Background = new SolidColorBrush(WpfColor.FromArgb(245, 20, 23, 36)),
                BorderBrush = new SolidColorBrush(WpfColor.FromRgb(56, 189, 248)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(12, 9, 12, 9),
                MaxWidth = 340,
                Child = new TextBlock
                {
                    Text = infoText,
                    Foreground = System.Windows.Media.Brushes.White,
                    FontSize = 12,
                    TextWrapping = TextWrapping.Wrap,
                    LineHeight = 18
                }
            };

            _infoPopup = new System.Windows.Controls.Primitives.Popup
            {
                PlacementTarget = btn,
                Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom,
                AllowsTransparency = true,
                StaysOpen = false,
                Child = card
            };
            _infoPopup.IsOpen = true;
        }

        private static void SelectComboBoxTag(System.Windows.Controls.ComboBox combo, string? tagValue)
        {
            foreach (ComboBoxItem item in combo.Items)
            {
                if (string.Equals(item.Tag?.ToString(), tagValue, StringComparison.OrdinalIgnoreCase))
                {
                    item.IsSelected = true;
                    break;
                }
            }
        }

        private void OnSaveClicked(object sender, RoutedEventArgs e)
        {
            var s = UserSettingsManager.Current;
            if (CmbRuleRecording.SelectedItem is ComboBoxItem r1 && r1.Tag is string recRule) s.OverlayRecordingRule = recRule;
            if (CmbRuleMuted.SelectedItem is ComboBoxItem r2 && r2.Tag is string muteRule) s.OverlayMutedRule = muteRule;
            if (CmbRuleReady.SelectedItem is ComboBoxItem r3 && r3.Tag is string readyRule) s.OverlayReadyRule = readyRule;
            if (CmbRuleNoDevice.SelectedItem is ComboBoxItem r4 && r4.Tag is string noDevRule) s.OverlayNoDeviceRule = noDevRule;
            if (CmbRuleAppBlocked.SelectedItem is ComboBoxItem r5 && r5.Tag is string blkRule) s.OverlayAppBlockedRule = blkRule;
            if (CmbProtectionMode.SelectedItem is ComboBoxItem pm && pm.Tag is string modeStr &&
                Enum.TryParse<ProtectionMode>(modeStr, true, out var parsedMode))
            {
                MicAccessPolicy.SetMode(parsedMode);
            }
            s.KeepSessionAllowUntilAppExits = ChkKeepSessionAllowUntilExit.IsChecked == true;

            if (int.TryParse(TxtOverlayAutoHideSec.Text, out int sec) && sec >= 1)
            {
                s.OverlayAutoHideSeconds = sec;
                s.OverlayDisplayDurationMs = sec * 1000;
            }

            bool allOff = s.OverlayRecordingRule == "Off" && s.OverlayMutedRule == "Off" &&
                          s.OverlayReadyRule == "Off" && s.OverlayNoDeviceRule == "Off" &&
                          s.OverlayAppBlockedRule == "Off";
            s.EnableOverlay = !allOff;
            if (allOff) s.OverlayMode = "Disabled";
            else if (s.OverlayMode == "Disabled") s.OverlayMode = "Persistent";
            s.RunAtStartup = ChkRunAtStartup.IsChecked == true;
            s.AutoCheckForUpdates = ChkAutoCheckForUpdates.IsChecked == true;
            s.LeftClickOverlayOpensDashboard = ChkLeftClickOpensDashboard.IsChecked == true;
            s.EnableMuteSound = ChkEnableMuteSound.IsChecked == true;
            s.EnableUnmuteSound = ChkEnableUnmuteSound.IsChecked == true;
            s.EnableAudioFeedback = s.EnableMuteSound || s.EnableUnmuteSound;
            s.MuteHotkey = _recordedHotkey;
            s.OverlayStyle = _overlayStyle;
            s.OverlayHorizontal = _overlayHorizontal;
            s.OverlayVertical = _overlayVertical;
            s.IgnoreSoundSettings = ChkIgnoreSoundSettings.IsChecked == true;
            s.AutoMuteOnIdle = ChkAutoMuteOnIdle.IsChecked == true;
            if (int.TryParse(TxtIdleTimeout.Text, out int t) && t > 0) s.AutoMuteIdleTimeoutMinutes = t;
            if (CmbTheme.SelectedItem is ComboBoxItem th && th.Tag is string thm) s.Theme = thm;
            if (CmbTrayIconStyle.SelectedItem is ComboBoxItem ti && ti.Tag is string tis) s.TrayIconStyle = tis;

            UserSettingsManager.Save();
            SettingsChanged?.Invoke();
            ShowSavedStatusBadge();
        }

        private int _saveToastVersion;
        private async void ShowSavedStatusBadge()
        {
            int ver = ++_saveToastVersion;
            TxtSaveStatus.Visibility = Visibility.Visible;
            await System.Threading.Tasks.Task.Delay(2000);
            if (_saveToastVersion == ver)
            {
                TxtSaveStatus.Visibility = Visibility.Collapsed;
            }
        }

        private void OnOverlayStyleClicked(object sender, RoutedEventArgs e)
        {
            if (sender is WpfButton btn && btn.Tag is string val)
            {
                _overlayStyle = val;
                UpdateOverlayPositionButtons();
            }
        }

        private void OnOverlayHorizontalClicked(object sender, RoutedEventArgs e)
        {
            if (sender is WpfButton btn && btn.Tag is string val)
            {
                _overlayHorizontal = val;
                UpdateOverlayPositionButtons();
            }
        }

        private void OnOverlayVerticalClicked(object sender, RoutedEventArgs e)
        {
            if (sender is WpfButton btn && btn.Tag is string val)
            {
                _overlayVertical = val;
                UpdateOverlayPositionButtons();
            }
        }

        private void UpdateOverlayPositionButtons()
        {
            var accent = (WpfBrush)FindResource("AccentBrush");
            var normalBg = (WpfBrush)FindResource("ButtonBgBrush");
            var normalBorder = (WpfBrush)FindResource("BorderBrush");
            var normalFg = (WpfBrush)FindResource("TextPrimaryBrush");
            var activeBg = new SolidColorBrush(WpfColor.FromArgb(40, 56, 189, 248));

            void StyleBtn(WpfButton b, bool active)
            {
                b.Background = active ? activeBg : normalBg;
                b.BorderBrush = active ? accent : normalBorder;
                b.Foreground = active ? accent : normalFg;
                b.FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal;
            }

            StyleBtn(BtnStyleDetailed, !_overlayStyle.Equals("Compact", StringComparison.OrdinalIgnoreCase));
            StyleBtn(BtnStyleCompact, _overlayStyle.Equals("Compact", StringComparison.OrdinalIgnoreCase));
            StyleBtn(BtnPosLeft, _overlayHorizontal.Equals("Left", StringComparison.OrdinalIgnoreCase));
            StyleBtn(BtnPosCenter, _overlayHorizontal.Equals("Center", StringComparison.OrdinalIgnoreCase));
            StyleBtn(BtnPosRight, _overlayHorizontal.Equals("Right", StringComparison.OrdinalIgnoreCase));
            StyleBtn(BtnPosTop, _overlayVertical.Equals("Top", StringComparison.OrdinalIgnoreCase));
            StyleBtn(BtnPosBottom, _overlayVertical.Equals("Bottom", StringComparison.OrdinalIgnoreCase));
        }

        private void OnRecordHotkeyClicked(object sender, RoutedEventArgs e)
        {
            if (_isRecordingHotkey)
            {
                CancelHotkeyRecording();
                return;
            }
            _isRecordingHotkey = true;
            TxtHotkeyDisplay.Text = "⌨️ Press keys... (Esc to cancel)";
            BtnRecordHotkey.Focus();
        }

        private void CancelHotkeyRecording()
        {
            if (!_isRecordingHotkey) return;
            _isRecordingHotkey = false;
            TxtHotkeyDisplay.Text = string.IsNullOrWhiteSpace(_recordedHotkey) ? "None (Click to set)" : _recordedHotkey;
        }

        protected override void OnPreviewMouseDown(System.Windows.Input.MouseButtonEventArgs e)
        {
            if (_isRecordingHotkey && !BtnRecordHotkey.IsMouseOver)
            {
                CancelHotkeyRecording();
            }
            base.OnPreviewMouseDown(e);
        }

        private void OnClearHotkeyClicked(object sender, RoutedEventArgs e)
        {
            _isRecordingHotkey = false;
            _recordedHotkey = string.Empty;
            TxtHotkeyDisplay.Text = "None (Click to set)";
        }

        protected override void OnPreviewKeyDown(System.Windows.Input.KeyEventArgs e)
        {
            if (_isRecordingHotkey)
            {
                e.Handled = true;
                if (e.Key == System.Windows.Input.Key.Escape)
                {
                    _isRecordingHotkey = false;
                    TxtHotkeyDisplay.Text = string.IsNullOrWhiteSpace(_recordedHotkey) ? "None (Click to set)" : _recordedHotkey;
                    return;
                }

                var modifiers = System.Windows.Input.Keyboard.Modifiers;
                var key = e.Key == System.Windows.Input.Key.System ? e.SystemKey : e.Key;

                if (key is System.Windows.Input.Key.LeftCtrl or System.Windows.Input.Key.RightCtrl or System.Windows.Input.Key.LeftAlt or System.Windows.Input.Key.RightAlt or System.Windows.Input.Key.LeftShift or System.Windows.Input.Key.RightShift or System.Windows.Input.Key.LWin or System.Windows.Input.Key.RWin)
                {
                    return;
                }

                var parts = new List<string>();
                if ((modifiers & System.Windows.Input.ModifierKeys.Control) != 0) parts.Add("Ctrl");
                if ((modifiers & System.Windows.Input.ModifierKeys.Alt) != 0) parts.Add("Alt");
                if ((modifiers & System.Windows.Input.ModifierKeys.Shift) != 0) parts.Add("Shift");
                if ((modifiers & System.Windows.Input.ModifierKeys.Windows) != 0) parts.Add("Win");

                parts.Add(key.ToString());
                _recordedHotkey = string.Join("+", parts);
                TxtHotkeyDisplay.Text = _recordedHotkey;
                _isRecordingHotkey = false;
                return;
            }

            base.OnPreviewKeyDown(e);
        }

        private void OnHeaderModeClicked(object sender, RoutedEventArgs e)
        {
            var next = MicAccessPolicy.CurrentMode == ProtectionMode.DogMode
                ? ProtectionMode.Normal
                : ProtectionMode.DogMode;
            MicAccessPolicy.SetMode(next);
            SelectComboBoxTag(CmbProtectionMode, next.ToString());
        }

        public void UpdateMuteState(bool isMuted)
        {
            Dispatcher.Invoke(() =>
            {
                var mode = MicAccessPolicy.CurrentMode;
                bool isDog = mode == ProtectionMode.DogMode;
                bool isGlobalMute = mode == ProtectionMode.GlobalMute;

                if (isDog)
                {
                    var sky = new SolidColorBrush(WpfColor.FromRgb(56, 189, 248));
                    BtnHeaderMode.Background = new SolidColorBrush(WpfColor.FromArgb(30, 56, 189, 248));
                    BtnHeaderMode.BorderBrush = new SolidColorBrush(WpfColor.FromArgb(140, 56, 189, 248));
                    BtnHeaderMode.Foreground = sky;
                    HeaderModeNormalPath.Visibility = Visibility.Collapsed;
                    HeaderModeDogPath.Visibility = Visibility.Visible;
                    TxtHeaderMode.Text = "Dog Mode";
                }
                else
                {
                    var green = new SolidColorBrush(WpfColor.FromRgb(16, 185, 129));
                    BtnHeaderMode.Background = new SolidColorBrush(WpfColor.FromArgb(24, 16, 185, 129));
                    BtnHeaderMode.BorderBrush = new SolidColorBrush(WpfColor.FromArgb(110, 16, 185, 129));
                    BtnHeaderMode.Foreground = green;
                    HeaderModeNormalPath.Visibility = Visibility.Visible;
                    HeaderModeDogPath.Visibility = Visibility.Collapsed;
                    TxtHeaderMode.Text = "Normal Mode";
                }

                SelectComboBoxTag(CmbProtectionMode, mode.ToString());
                UpdateRulesVisibilityForSelectedMode();

                if (isGlobalMute || isMuted)
                {
                    var red = new SolidColorBrush(WpfColor.FromRgb(239, 68, 68));
                    BtnHeaderMute.Background = new SolidColorBrush(WpfColor.FromArgb(35, 239, 68, 68));
                    BtnHeaderMute.BorderBrush = new SolidColorBrush(WpfColor.FromArgb(160, 239, 68, 68));
                    BtnHeaderMute.Foreground = red;
                    HeaderMuteMicPath.Fill = red;
                    HeaderMuteMicSlash.Visibility = Visibility.Visible;
                    TxtHeaderMute.Text = isGlobalMute ? "Global Mute" : "Mic Muted";
                    BtnHeaderMute.ToolTip = isGlobalMute ? "Global Mute active — Click to restore mode" : "Microphone is muted — Click to unmute";
                }
                else
                {
                    var green = new SolidColorBrush(WpfColor.FromRgb(16, 185, 129));
                    BtnHeaderMute.Background = new SolidColorBrush(WpfColor.FromArgb(30, 16, 185, 129));
                    BtnHeaderMute.BorderBrush = new SolidColorBrush(WpfColor.FromArgb(140, 16, 185, 129));
                    BtnHeaderMute.Foreground = green;
                    HeaderMuteMicPath.Fill = green;
                    HeaderMuteMicSlash.Visibility = Visibility.Collapsed;
                    TxtHeaderMute.Text = "Mic Live";
                    BtnHeaderMute.ToolTip = "Microphone is live — Click to mute";
                }
            });
        }

        private void OnToggleMuteClicked(object sender, RoutedEventArgs e) => MuteToggleRequested?.Invoke();

        private void OnOpenWindowsSoundClicked(object sender, RoutedEventArgs e)
        {
            try
            {
                Process.Start(new ProcessStartInfo("rundll32.exe", "shell32.dll,Control_RunDLL mmsys.cpl,,1") { UseShellExecute = true });
            }
            catch { }
        }
        private void OnCloseClicked(object sender, RoutedEventArgs e) => Hide();

        private void OnOpenConfigFolderClicked(object sender, RoutedEventArgs e)
        {
            try { Process.Start(new ProcessStartInfo { FileName = UserSettingsManager.GetConfigDirPath(), UseShellExecute = true }); } catch { }
        }

        private void OnCreateShortcutDialogClicked(object sender, RoutedEventArgs e) => ShortcutHelper.CreateShortcutDialog();

        private void OnRequestNavigate(object sender, RequestNavigateEventArgs e)
        {
            try { Process.Start(new ProcessStartInfo { FileName = e.Uri.AbsoluteUri, UseShellExecute = true }); e.Handled = true; } catch { }
        }

        private async void OnCheckForUpdatesClicked(object sender, RoutedEventArgs e)
        {
            BtnCheckForUpdates.IsEnabled = false;
            TxtUpdateStatusWrap.Visibility = Visibility.Visible;
            TxtUpdateStatus.Foreground = (WpfBrush)FindResource("TextSecondaryBrush");
            TxtUpdateStatus.Text = "Checking for updates...";
            RunUpdateDownload.Text = string.Empty;

            var result = await UpdateChecker.CheckForUpdatesAsync();

            BtnCheckForUpdates.IsEnabled = true;
            if (!result.Success)
            {
                TxtUpdateStatus.Foreground = new SolidColorBrush(WpfColor.FromRgb(245, 158, 11));
                TxtUpdateStatus.Text = $"Unable to check for updates: {result.ErrorMessage}";
                return;
            }

            if (result.IsUpdateAvailable)
            {
                _latestReleaseUrl = result.ReleaseUrl;
                TxtUpdateStatus.Foreground = (WpfBrush)FindResource("AccentBrush");
                TxtUpdateStatus.Text = $"Update available: v{result.LatestVersion}  ";
                RunUpdateDownload.Text = "Download latest release →";
            }
            else
            {
                TxtUpdateStatus.Foreground = new SolidColorBrush(WpfColor.FromRgb(16, 185, 129));
                TxtUpdateStatus.Text = $"You're up to date (v{result.CurrentVersion}).";
            }
        }

        private void OnUpdateDownloadClicked(object sender, RoutedEventArgs e)
        {
            try
            {
                Process.Start(new ProcessStartInfo(_latestReleaseUrl) { UseShellExecute = true });
            }
            catch { }
        }
        #endregion
    }
}
