using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using MicDog.Config;
using MicDog.Core.Audio;
using MicDog.Core.AudioFeedback;
using MicDog.Core.Hotkey;
using MicDog.Core.Idle;
using MicDog.Core.IPC;
using MicDog.Core.Privacy;
using MicDog.Core.Storage;
using MicDog.UI.Dashboard;
using MicDog.UI.Overlay;
using MicDog.UI.Theme;
using MicDog.UI.Tray;

namespace MicDog
{
    public partial class App : System.Windows.Application
    {
        private SingleInstanceManager? _singleInstanceManager;
        private GlobalAudioMuter? _audioMuter;
        private WasapiCaptureMonitor? _captureMonitor;
        private WasapiDeviceManager? _deviceManager;
        private TrayIconManager? _trayManager;
        private MicHudWindow? _hudWindow;
        private DashboardWindow? _dashboardWindow;
        private IdleDetector? _idleDetector;
        private GlobalHotkeyManager? _hotkeyManager;
        private HashSet<int> _lastActivePids = new();

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);

            AppConfig.Load();
            UserSettingsManager.Initialize();

            // Handle CLI Commands
            if (HandleCliCommands(e.Args))
            {
                Shutdown();
                return;
            }

            // Single instance guard
            _singleInstanceManager = new SingleInstanceManager();
            if (!_singleInstanceManager.TryAcquireMutex())
            {
                _singleInstanceManager.SendCommandToRunningInstance("--show-dashboard");
                Shutdown();
                return;
            }

            _singleInstanceManager.StartIpcServer();
            _singleInstanceManager.CommandReceived += OnIpcCommandReceived;

            // Generate icons in Assets
            string assetsDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Assets", "Icons");
            IconGenerator.EnsureIconFilesExist(assetsDir);

            InitializeServices();
        }

        private bool HandleCliCommands(string[] args)
        {
            if (args.Length == 0) return false;

            string cmd = args[0].ToLowerInvariant();
            if (cmd is "--toggle-mute" or "-t" or "--mute" or "--unmute")
            {
                var ipc = new SingleInstanceManager();
                if (ipc.SendCommandToRunningInstance(cmd)) return true;

                using var muter = new GlobalAudioMuter();
                if (cmd is "--toggle-mute" or "-t") muter.ToggleMute();
                else if (cmd == "--mute") muter.SetMute(true);
                else if (cmd == "--unmute") muter.SetMute(false);
                return true;
            }

            return false;
        }

        private void InitializeServices()
        {
            _audioMuter = new GlobalAudioMuter();
            _captureMonitor = new WasapiCaptureMonitor(800);
            _deviceManager = new WasapiDeviceManager();
            _hudWindow = new MicHudWindow();
            _dashboardWindow = new DashboardWindow();
            _trayManager = new TrayIconManager();
            _idleDetector = new IdleDetector();
            _hotkeyManager = new GlobalHotkeyManager();

            // Wire Tray Actions
            _trayManager.ToggleMuteRequested += OnToggleMute;
            _trayManager.OpenDashboardRequested += ShowDashboard;
            _trayManager.ExitRequested += ExitApplication;
            _trayManager.OverlayModeChanged += mode => OnSettingsChanged();
            _trayManager.BlinkPhaseChanged += phase => _hudWindow?.SetBlinkPhase(phase);

            // Wire Dashboard Actions
            _dashboardWindow.SettingsChanged += OnSettingsChanged;
            _dashboardWindow.MuteToggleRequested += OnToggleMute;

            // Wire HUD Actions
            _hudWindow.MuteToggleRequested += OnToggleMute;
            _hudWindow.OpenDashboardRequested += ShowDashboard;
            _hudWindow.OverlaySettingsChanged += OnSettingsChanged;

            // Wire Audio Monitor
            _captureMonitor.StateChanged += OnCaptureStateChanged;
            _captureMonitor.Start();

            // Wire Idle Detector
            _idleDetector.IsEnabled = UserSettingsManager.Current.AutoMuteOnIdle;
            _idleDetector.TimeoutMinutes = UserSettingsManager.Current.AutoMuteIdleTimeoutMinutes;
            _idleDetector.IdleTimeoutReached += OnIdleTimeout;
            _idleDetector.Start();

            // Wire Hotkey
            _hudWindow.Loaded += (s, e) =>
            {
                var helper = new System.Windows.Interop.WindowInteropHelper(_hudWindow);
                _hotkeyManager.Initialize(helper.Handle);
                _hotkeyManager.HotkeyPressed += OnToggleMute;
                _hotkeyManager.Register(UserSettingsManager.Current.MuteHotkey);
            };

            // Initialize System Theme Listener
            SystemThemeWatcher.Initialize();

            // Initialize StreamDeck IPC Servers
            IpcService.StartServer(OnIpcCommandReceived);
            IpcService.StartStateServer();

            // Initial State Sync
            SyncState();
        }

        private void OnToggleMute()
        {
            if (_audioMuter == null) return;
            bool isMuted = _audioMuter.ToggleMute();

            if (UserSettingsManager.Current.EnableAudioFeedback)
            {
                if (isMuted) EarconPlayer.PlayMuted();
                else EarconPlayer.PlayUnmuted();
            }

            SyncState();

            var currentApps = _captureMonitor?.CurrentActiveApplications ?? new List<AppProcessDetails>();
            string micDevice = _captureMonitor?.CurrentMicrophoneDevice ?? "Microphone";

            if (UserSettingsManager.Current.EnableOverlay && _hudWindow != null)
            {
                _hudWindow.ShowNotification(currentApps, micDevice, isMuted, UserSettingsManager.Current.OverlayMode, UserSettingsManager.Current.OverlayDisplayDurationMs);
            }
        }

        private void OnCaptureStateChanged(object? sender, CaptureStateEventArgs e)
        {
            Dispatcher.Invoke(() =>
            {
                SyncState();

                // Track and log Privacy History
                var currentPids = new HashSet<int>(e.ActiveApplications.Select(a => a.ProcessId));

                // Started sessions
                foreach (var app in e.ActiveApplications)
                {
                    if (!_lastActivePids.Contains(app.ProcessId))
                    {
                        PrivacyHistoryManager.RecordStart(app, e.MicrophoneDeviceName);
                    }
                }

                // Ended sessions
                foreach (int pid in _lastActivePids)
                {
                    if (!currentPids.Contains(pid))
                    {
                        PrivacyHistoryManager.RecordEnd(pid);
                    }
                }

                _lastActivePids = currentPids;
                _dashboardWindow?.UpdateActiveSessions(e.ActiveApplications, e.MicrophoneDeviceName);

                if (e.IsInUse)
                {
                    bool isMuted = _audioMuter?.IsMuted() ?? false;
                    _hudWindow?.ShowNotification(e.ActiveApplications, e.MicrophoneDeviceName, isMuted, UserSettingsManager.Current.OverlayMode, UserSettingsManager.Current.OverlayDisplayDurationMs);
                }
                else
                {
                    _hudWindow?.HideNotification();
                }
            });
        }

        private void OnIdleTimeout()
        {
            Dispatcher.Invoke(() =>
            {
                if (UserSettingsManager.Current.AutoMuteOnIdle && _audioMuter != null && !_audioMuter.IsMuted())
                {
                    _audioMuter.SetMute(true);
                    if (UserSettingsManager.Current.EnableAudioFeedback) EarconPlayer.PlayMuted();
                    SyncState();

                    var topApp = new AppProcessDetails { FriendlyName = AppConfig.DisplayName };
                    _hudWindow?.ShowNotification(new List<AppProcessDetails> { topApp }, "Auto-muted due to inactivity", true, "AutoDismiss", 4000);
                }
            });
        }

        private void SyncState()
        {
            if (_audioMuter == null || _trayManager == null || _captureMonitor == null || _deviceManager == null) return;

            bool isMuted = _audioMuter.IsMuted();
            bool isRecording = _captureMonitor.IsMicrophoneInUse;
            int micCount = _deviceManager.GetConnectedDevices().Count;
            string activeApp = _captureMonitor.CurrentActiveApplications.FirstOrDefault()?.FriendlyName ?? string.Empty;
            string micDevice = _captureMonitor.CurrentMicrophoneDevice ?? "Microphone";

            _trayManager.UpdateState(isRecording, isMuted, micCount, activeApp);

            IpcService.BroadcastState(new MicDogStateSnapshot
            {
                IsInUse = isRecording,
                IsMuted = isMuted,
                MicCount = micCount,
                ActiveApp = activeApp,
                MicrophoneDevice = micDevice
            });
        }

        private void OnIpcCommandReceived(string command)
        {
            Dispatcher.Invoke(() =>
            {
                switch (command.ToLowerInvariant())
                {
                    case "toggle_mute":
                    case "--toggle-mute":
                    case "-t":
                        OnToggleMute();
                        break;
                    case "--mute":
                        _audioMuter?.SetMute(true);
                        SyncState();
                        break;
                    case "--unmute":
                        _audioMuter?.SetMute(false);
                        SyncState();
                        break;
                    case "--show-dashboard":
                    case "--show-settings":
                        ShowDashboard();
                        break;
                }
            });
        }

        private void OnSettingsChanged()
        {
            if (_idleDetector != null)
            {
                _idleDetector.IsEnabled = UserSettingsManager.Current.AutoMuteOnIdle;
                _idleDetector.TimeoutMinutes = UserSettingsManager.Current.AutoMuteIdleTimeoutMinutes;
            }

            _hotkeyManager?.Register(UserSettingsManager.Current.MuteHotkey);
            _trayManager?.ApplyTheme();
            _trayManager?.UpdateOverlaySubMenuChecks();
            _hudWindow?.RepositionIfVisible();
            _captureMonitor?.CheckCurrentState();
            SyncState();
        }

        private void ShowDashboard()
        {
            if (_dashboardWindow == null) return;
            _dashboardWindow.SelectDevicesTab();
            if (_captureMonitor != null)
            {
                _dashboardWindow.UpdateActiveSessions(_captureMonitor.CurrentActiveApplications, _captureMonitor.CurrentMicrophoneDevice);
            }
            _dashboardWindow.Show();
            _dashboardWindow.Activate();
        }

        private void ExitApplication()
        {
            PrivacyHistoryManager.CloseAllActive();
            _captureMonitor?.Dispose();
            _deviceManager?.Dispose();
            _audioMuter?.Dispose();
            _trayManager?.Dispose();
            _idleDetector?.Dispose();
            _hotkeyManager?.Dispose();
            _singleInstanceManager?.Dispose();

            Shutdown();
        }
    }
}
