using System;
using System.IO;
using System.Linq;
using System.Windows;
using MicDog.Config;
using MicDog.Core.Audio;
using MicDog.Core.AudioFeedback;
using MicDog.Core.Hotkey;
using MicDog.Core.Idle;
using MicDog.Core.IPC;
using MicDog.Core.Storage;
using MicDog.UI.Overlay;
using MicDog.UI.Settings;
using MicDog.UI.Theme;
using MicDog.UI.Tray;

namespace MicDog
{
    public partial class App : System.Windows.Application
    {
        private SingleInstanceManager? _singleInstanceManager;
        private GlobalAudioMuter? _audioMuter;
        private WasapiCaptureMonitor? _captureMonitor;
        private TrayIconManager? _trayManager;
        private MicHudWindow? _hudWindow;
        private SettingsWindow? _settingsWindow;
        private IdleDetector? _idleDetector;
        private GlobalHotkeyManager? _hotkeyManager;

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
                _singleInstanceManager.SendCommandToRunningInstance("--show-settings");
                Shutdown();
                return;
            }

            _singleInstanceManager.StartIpcServer();
            _singleInstanceManager.CommandReceived += OnIpcCommandReceived;

            // Generate bold modern icons in Assets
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
                if (ipc.SendCommandToRunningInstance(cmd))
                {
                    return true;
                }

                // If not running, perform one-shot hardware action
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
            _hudWindow = new MicHudWindow();
            _settingsWindow = new SettingsWindow();
            _trayManager = new TrayIconManager();
            _idleDetector = new IdleDetector();
            _hotkeyManager = new GlobalHotkeyManager();

            // Wire Tray Actions
            _trayManager.ToggleMuteRequested += OnToggleMute;
            _trayManager.OpenSettingsRequested += ShowSettings;
            _trayManager.ExitRequested += ExitApplication;
            _trayManager.OverlayModeChanged += mode => OnSettingsChanged();

            // Wire HUD Actions
            _hudWindow.MuteToggleRequested += OnToggleMute;

            // Wire Audio Monitor
            _captureMonitor.StateChanged += OnCaptureStateChanged;
            _captureMonitor.Start();

            // Wire Idle Detector
            _idleDetector.IsEnabled = UserSettingsManager.Current.AutoMuteOnIdle;
            _idleDetector.TimeoutMinutes = UserSettingsManager.Current.AutoMuteIdleTimeoutMinutes;
            _idleDetector.IdleTimeoutReached += OnIdleTimeout;
            _idleDetector.Start();

            // Wire Settings Changed
            _settingsWindow.SettingsChanged += OnSettingsChanged;

            // Wire Hotkey
            _hudWindow.Loaded += (s, e) =>
            {
                var helper = new System.Windows.Interop.WindowInteropHelper(_hudWindow);
                _hotkeyManager.Initialize(helper.Handle);
                _hotkeyManager.HotkeyPressed += OnToggleMute;
                _hotkeyManager.Register(UserSettingsManager.Current.MuteHotkey);
            };

            // Wire System Theme
            SystemThemeWatcher.Initialize();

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

            var currentApp = _captureMonitor?.CurrentActiveApplications.FirstOrDefault();
            string micDevice = _captureMonitor?.CurrentMicrophoneDevice ?? "Microphone";

            if (UserSettingsManager.Current.EnableOverlay && _hudWindow != null)
            {
                _hudWindow.ShowNotification(currentApp, micDevice, isMuted, UserSettingsManager.Current.OverlayMode, UserSettingsManager.Current.OverlayDisplayDurationMs);
            }
        }

        private void OnCaptureStateChanged(object? sender, CaptureStateEventArgs e)
        {
            Dispatcher.Invoke(() =>
            {
                SyncState();

                if (e.IsInUse)
                {
                    var topApp = e.ActiveApplications.FirstOrDefault();
                    bool isMuted = _audioMuter?.IsMuted() ?? false;
                    _hudWindow?.ShowNotification(topApp, e.MicrophoneDeviceName, isMuted, UserSettingsManager.Current.OverlayMode, UserSettingsManager.Current.OverlayDisplayDurationMs);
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
                    _hudWindow?.ShowNotification(topApp, "Auto-muted due to inactivity", true, "AutoDismiss", 4000);
                }
            });
        }

        private void SyncState()
        {
            if (_audioMuter == null || _trayManager == null || _captureMonitor == null) return;

            bool isMuted = _audioMuter.IsMuted();
            bool isRecording = _captureMonitor.IsMicrophoneInUse;
            string activeApp = _captureMonitor.CurrentActiveApplications.FirstOrDefault()?.FriendlyName ?? string.Empty;

            _trayManager.UpdateState(isRecording, isMuted, activeApp);
        }

        private void OnIpcCommandReceived(string command)
        {
            Dispatcher.Invoke(() =>
            {
                switch (command.ToLowerInvariant())
                {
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
                    case "--show-settings":
                        ShowSettings();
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
            _trayManager?.UpdateOverlaySubMenuChecks();
            SyncState();
        }

        private void ShowSettings()
        {
            if (_settingsWindow == null) return;
            _settingsWindow.Show();
            _settingsWindow.Activate();
        }

        private void ExitApplication()
        {
            _captureMonitor?.Dispose();
            _audioMuter?.Dispose();
            _trayManager?.Dispose();
            _idleDetector?.Dispose();
            _hotkeyManager?.Dispose();
            _singleInstanceManager?.Dispose();

            Shutdown();
        }
    }
}
