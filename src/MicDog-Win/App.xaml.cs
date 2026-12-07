using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using MicDog.Config;
using MicDog.Core;
using MicDog.Core.Audio;
using MicDog.Core.AudioFeedback;
using MicDog.Core.Hotkey;
using MicDog.Core.Idle;
using MicDog.Core.IPC;
using MicDog.Core.Privacy;
using MicDog.Core.Storage;
using MicDog.Core.Updates;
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
        private DogModePromptWindow? _dogPromptWindow;
        private DashboardWindow? _dashboardWindow;
        private IdleDetector? _idleDetector;
        private GlobalHotkeyManager? _hotkeyManager;
        private HashSet<int> _lastActivePids = new();
        private ProtectionMode _lastProtectionMode = MicAccessPolicy.CurrentMode;
        private bool _policyAppliedMute;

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
            _trayManager = new TrayIconManager();
            _idleDetector = new IdleDetector();
            _hotkeyManager = new GlobalHotkeyManager();

            // Wire Tray Actions
            _trayManager.ToggleMuteRequested += OnToggleMute;
            _trayManager.ProtectionModeChanged += mode => MicAccessPolicy.SetMode(mode);
            _trayManager.OpenDashboardRequested += ShowDashboard;
            _trayManager.ExitRequested += ExitApplication;
            _trayManager.OverlayModeChanged += mode => OnSettingsChanged();
            _trayManager.BlinkPhaseChanged += phase => _hudWindow?.SetBlinkPhase(phase);
            _trayManager.ShowOverlayRequested += () => SyncState(forceOverlay: true);
            _trayManager.HideOverlayRequested += () => _hudWindow?.DismissOverlay();
            _trayManager.QueryOverlayVisibility = () =>
            {
                bool isVisible = _hudWindow?.IsVisible == true;
                bool overlayEnabled = UserSettingsManager.Current.EnableOverlay &&
                                      !string.Equals(UserSettingsManager.Current.OverlayMode, "Disabled", StringComparison.OrdinalIgnoreCase);
                bool canShow = overlayEnabled && (_captureMonitor?.IsMicrophoneInUse == true);
                return (isVisible, canShow);
            };

            // Wire HUD Actions
            _hudWindow.MuteToggleRequested += OnToggleMute;
            _hudWindow.OpenDashboardRequested += ShowDashboard;
            _hudWindow.OverlaySettingsChanged += OnSettingsChanged;

            // Wire Audio Monitor & Policy Engine
            _dogPromptWindow = new DogModePromptWindow();
            _captureMonitor.ShouldForceMuteApp = MicAccessPolicy.ShouldForceMuteSession;
            _captureMonitor.StateChanged += OnCaptureStateChanged;
            MicAccessPolicy.PendingPromptsChanged += () => Dispatcher.Invoke(() =>
            {
                SyncState();
                _dogPromptWindow?.RefreshPrompts(MicAccessPolicy.GetPendingPrompts());
            });
            MicAccessPolicy.BlockedAppDetected += app => Dispatcher.Invoke(() =>
                _hudWindow?.ShowAppBlockedAlert(app));
            MicAccessPolicy.PolicyChanged += () => Dispatcher.Invoke(() =>
            {
                bool modeChanged = MicAccessPolicy.CurrentMode != _lastProtectionMode;
                if (_captureMonitor != null)
                {
                    MicAccessPolicy.ProcessActiveApps(_captureMonitor.CurrentActiveApplications);
                }
                EnforceProtectionModeAudioState();
                _captureMonitor?.CheckCurrentState();
                SyncState(forceOverlay: modeChanged);
            });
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
            EnforceProtectionModeAudioState();
            SyncState();

            if (!UserSettingsManager.Current.HasCompletedOnboarding)
            {
                var onboarding = new UI.Onboarding.OnboardingWindow();
                onboarding.Show();
            }

            if (UserSettingsManager.Current.AutoCheckForUpdates)
            {
                _ = CheckForUpdatesOnStartupAsync();
            }

            _ = Task.Delay(4000).ContinueWith(_ => MemoryHelper.TrimWorkingSet());
        }

        private async Task CheckForUpdatesOnStartupAsync()
        {
            await Task.Delay(3000);
            var result = await UpdateChecker.CheckForUpdatesAsync();
            if (!result.Success || !result.IsUpdateAvailable) return;

            await Dispatcher.InvokeAsync(() =>
            {
                var choice = System.Windows.MessageBox.Show(
                    $"A new version of {AppConfig.DisplayName} (v{result.LatestVersion}) is available.\nYou are currently running v{result.CurrentVersion}.\n\nWould you like to open the download page?",
                    $"{AppConfig.DisplayName} Update Available",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Information);

                if (choice == MessageBoxResult.Yes)
                {
                    try
                    {
                        Process.Start(new ProcessStartInfo(result.ReleaseUrl) { UseShellExecute = true });
                    }
                    catch { }
                }
            });
        }

        private void OnToggleMute()
        {
            if (_audioMuter == null) return;
            var nextMode = MicAccessPolicy.ToggleGlobalMuteMode();
            bool isMuted = nextMode == ProtectionMode.GlobalMute;

            if (UserSettingsManager.Current.EnableAudioFeedback)
            {
                if (isMuted && UserSettingsManager.Current.EnableMuteSound) EarconPlayer.PlayMuted();
                else if (!isMuted && UserSettingsManager.Current.EnableUnmuteSound) EarconPlayer.PlayUnmuted();
            }

            SyncState(forceOverlay: true);
        }

        private void OnCaptureStateChanged(object? sender, CaptureStateEventArgs e)
        {
            Dispatcher.Invoke(() =>
            {
                MicAccessPolicy.ProcessActiveApps(e.ActiveApplications);
                EnforceProtectionModeAudioState();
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
            });
        }

        private void EnforceProtectionModeAudioState()
        {
            if (_audioMuter == null || _captureMonitor == null) return;

            var mode = MicAccessPolicy.CurrentMode;
            bool modeChangedToNormal = mode == ProtectionMode.Normal && _lastProtectionMode != ProtectionMode.Normal;
            _lastProtectionMode = mode;

            var activeApps = _captureMonitor.CurrentActiveApplications;

            if (mode == ProtectionMode.GlobalMute)
            {
                _policyAppliedMute = true;
                if (!_audioMuter.IsMuted()) _audioMuter.SetMute(true);
                return;
            }

            bool anyBlacklisted = activeApps.Any(a => MicAccessPolicy.Evaluate(a) == AppAccessDecision.BlockBlacklisted);
            if (anyBlacklisted)
            {
                _policyAppliedMute = true;
                if (!_audioMuter.IsMuted()) _audioMuter.SetMute(true);
                return;
            }

            if (mode == ProtectionMode.Normal)
            {
                if (modeChangedToNormal || _policyAppliedMute)
                {
                    _policyAppliedMute = false;
                    if (_audioMuter.IsMuted()) _audioMuter.SetMute(false);
                }
                return;
            }

            if (mode == ProtectionMode.DogMode)
            {
                bool anyPromptPending = activeApps.Any(a => MicAccessPolicy.Evaluate(a) == AppAccessDecision.PromptRequired);
                bool anyAllowed = activeApps.Any(a =>
                {
                    var d = MicAccessPolicy.Evaluate(a);
                    return d == AppAccessDecision.Allow || d == AppAccessDecision.AllowWhitelisted;
                });

                bool shouldMute = anyPromptPending || !anyAllowed;
                _policyAppliedMute = shouldMute;
                if (_audioMuter.IsMuted() != shouldMute)
                {
                    _audioMuter.SetMute(shouldMute);
                }
            }
        }

        private void OnIdleTimeout()
        {
            Dispatcher.Invoke(() =>
            {
                if (UserSettingsManager.Current.AutoMuteOnIdle && _audioMuter != null && !_audioMuter.IsMuted())
                {
                    _audioMuter.SetMute(true);
                    if (UserSettingsManager.Current.EnableAudioFeedback && UserSettingsManager.Current.EnableMuteSound) EarconPlayer.PlayMuted();
                    SyncState();

                    var topApp = new AppProcessDetails { FriendlyName = AppConfig.DisplayName };
                    _hudWindow?.ShowNotification(new List<AppProcessDetails> { topApp }, "Auto-muted due to inactivity", true, "AutoDismiss", 4000);
                }
            });
        }

        private void SyncState(bool forceOverlay = false)
        {
            if (_audioMuter == null || _trayManager == null || _captureMonitor == null || _deviceManager == null) return;

            bool isMuted = _audioMuter.IsMuted();
            bool isRecording = _captureMonitor.IsMicrophoneInUse;
            int micCount = _deviceManager.GetConnectedDevices().Count;
            string activeApp = _captureMonitor.CurrentActiveApplications.FirstOrDefault()?.FriendlyName ?? string.Empty;
            string micDevice = _captureMonitor.CurrentMicrophoneDevice ?? "Microphone";

            bool mutedOnlyByBlacklist = isMuted &&
                                        MicAccessPolicy.CurrentMode == ProtectionMode.Normal &&
                                        _captureMonitor.CurrentActiveApplications.Any(a => MicAccessPolicy.Evaluate(a) == AppAccessDecision.BlockBlacklisted);
            bool trayMuted = isMuted && !mutedOnlyByBlacklist;
            bool trayRecording = isRecording && !mutedOnlyByBlacklist;

            _trayManager.UpdateState(trayRecording, trayMuted, micCount, activeApp);
            _hudWindow?.UpdateOverlayState(_captureMonitor.CurrentActiveApplications, micDevice, isMuted, micCount, forceOverlay);
            _dashboardWindow?.UpdateMuteState(isMuted);

            IpcService.BroadcastState(new MicDogStateSnapshot
            {
                IsInUse = isRecording,
                IsMuted = isMuted,
                MicCount = micCount,
                ActiveApp = activeApp,
                MicrophoneDevice = micDevice,
                ProtectionMode = MicAccessPolicy.CurrentMode.ToString()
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
            _trayManager?.ReloadIcons();
            _trayManager?.ApplyTheme();
            _trayManager?.UpdateOverlaySubMenuChecks();
            _hudWindow?.RepositionIfVisible();
            if (_dogPromptWindow?.IsVisible == true) _dogPromptWindow.RefreshPrompts(MicAccessPolicy.GetPendingPrompts());
            _captureMonitor?.CheckCurrentState();
            SyncState(forceOverlay: true);
        }

        private void ShowDashboard()
        {
            if (_dashboardWindow == null)
            {
                _dashboardWindow = new DashboardWindow();
                _dashboardWindow.SettingsChanged += OnSettingsChanged;
                _dashboardWindow.MuteToggleRequested += OnToggleMute;
            }
            _dashboardWindow.SelectDevicesTab();
            _dashboardWindow.UpdateMuteState(_audioMuter?.IsMuted() ?? false);
            if (_captureMonitor != null)
            {
                _dashboardWindow.UpdateActiveSessions(_captureMonitor.CurrentActiveApplications, _captureMonitor.CurrentMicrophoneDevice);
            }
            if (_dashboardWindow.WindowState == WindowState.Minimized)
            {
                _dashboardWindow.WindowState = WindowState.Normal;
            }
            _dashboardWindow.Show();
            _dashboardWindow.Topmost = true;
            _dashboardWindow.Topmost = false;
            _dashboardWindow.Activate();
            _dashboardWindow.Focus();
        }

        private void ExitApplication()
        {
            PrivacyHistoryManager.CloseAllActive();
            _dogPromptWindow?.Close();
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
