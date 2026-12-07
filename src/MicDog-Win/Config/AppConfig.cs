using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace MicDog.Config
{
    public class DevConfigModel
    {
        public string AppId { get; set; } = "34294E25-68E8-4B6A-948D-A29C91A1FC16";
        public string AppName { get; set; } = "MicDog";
        public string DisplayName { get; set; } = "MicDog";
        public string Vendor { get; set; } = "Appsphinx";
        public string Developer { get; set; } = "Shree";
        public string License { get; set; } = "GPL-3.0";
        public string GitHubUrl { get; set; } = "https://github.com/chandrath/MicDog";
        public string CopyrightTemplate { get; set; } = "Copyright © {Year} Appsphinx. All rights reserved.";
        public string Version { get; set; } = "0.9.0.1";
        public string Description { get; set; } = "Real-time microphone usage monitor, privacy guard, and global mute manager for Windows.";
        public DevConfigIcons Icons { get; set; } = new();
        public DevConfigDefaultSettings DefaultSettings { get; set; } = new();
        public DevConfigGuard Guard { get; set; } = new();
        public DevConfigPrivacyLog PrivacyLog { get; set; } = new();
    }

    public class DevConfigGuard
    {
        public int PromptTimeoutSeconds { get; set; } = 20;
        public int DenyCooldownSeconds { get; set; } = 60;
        public int BlockedAlertCooldownSeconds { get; set; } = 60;
        public int MaxPendingPrompts { get; set; } = 25;
        public List<string> SystemIgnoredProcessNames { get; set; } = new()
        {
            "audiodg.exe",
            "svchost.exe",
            "system",
            "idle"
        };
    }

    public class DevConfigPrivacyLog
    {
        public int MaxRecords { get; set; } = 1000;
        public int RetentionDays { get; set; } = 365;
        public int InitialDisplayCount { get; set; } = 30;
    }

    public class DevConfigIcons
    {
        public string AppIcon { get; set; } = "Assets/Icons/app.ico";
        public string TrayReady { get; set; } = "Assets/Icons/tray_ready.ico";
        public string TrayRecording { get; set; } = "Assets/Icons/tray_recording.ico";
        public string TrayMuted { get; set; } = "Assets/Icons/tray_muted.ico";
        public string TrayUnavailable { get; set; } = "Assets/Icons/tray_unavailable.ico";
        public string TrayDogMode { get; set; } = "Assets/Icons/tray_dogmode.ico";
        public string OverlayDogMode { get; set; } = "Assets/Icons/Status/status_dogmode.png";
        public string OverlayClassicReady { get; set; } = "Assets/Icons/Status/status_classic_ready.png";
        public string OverlayClassicMuted { get; set; } = "Assets/Icons/Status/status_classic_muted.png";
        public string OverlayClassicNoMic { get; set; } = "Assets/Icons/Status/status_classic_nomic.png";
    }

    public class DevConfigDefaultSettings
    {
        public string Theme { get; set; } = "System";
        public string OverlayMode { get; set; } = "Persistent";
        public string OverlayStyle { get; set; } = "Detailed";
        public string OverlayHorizontal { get; set; } = "Center";
        public string OverlayVertical { get; set; } = "Bottom";
        public bool EnableOverlay { get; set; } = true;
        public int OverlayDisplayDurationMs { get; set; } = 4000;
        public string OverlayRecordingRule { get; set; } = "Always";
        public string OverlayMutedRule { get; set; } = "AutoHide";
        public string OverlayReadyRule { get; set; } = "AutoHide";
        public string OverlayNoDeviceRule { get; set; } = "AutoHide";
        public int OverlayAutoHideSeconds { get; set; } = 4;
        public bool LeftClickOverlayOpensDashboard { get; set; } = true;
        public bool EnableAudioFeedback { get; set; } = true;
        public bool EnableMuteSound { get; set; } = true;
        public bool EnableUnmuteSound { get; set; } = true;
        public string MuteHotkey { get; set; } = "Ctrl+Alt+M";
        public bool RunAtStartup { get; set; } = false;
        public bool AutoMuteOnIdle { get; set; } = false;
        public int AutoMuteIdleTimeoutMinutes { get; set; } = 10;
        public string TrayBlinkMode { get; set; } = "PulseGlow";
        public bool AutoCheckForUpdates { get; set; } = true;
        public string TrayIconStyle { get; set; } = "Minimal";
        public string ProtectionMode { get; set; } = "Normal";
        public string OverlayAppBlockedRule { get; set; } = "AutoHide";
        public bool MatchByAppName { get; set; } = true;
        public bool KeepSessionAllowUntilAppExits { get; set; } = false;
        public bool HasCompletedOnboarding { get; set; } = false;
    }

    /// <summary>
    /// Single Source of Truth (SSOT) Configuration loader.
    /// Exposes read-only configuration dynamically bound to DevConfig.json.
    /// </summary>
    public static class AppConfig
    {
        private static DevConfigModel _model = new();

        static AppConfig()
        {
            Load();
        }

        public static DevConfigModel Current => _model;

        public static string AppId => _model.AppId;
        public static string AppName => _model.AppName;
        public static string DisplayName => _model.DisplayName;
        public static string Vendor => _model.Vendor;
        public static string Developer => _model.Developer;
        public static string License => _model.License;
        public static string GitHubUrl => _model.GitHubUrl;
        public static string GitHubLatestReleaseUrl => $"{_model.GitHubUrl.TrimEnd('/')}/releases/latest";

        /// <summary>
        /// Derives the GitHub REST API latest-release endpoint from GitHubUrl (SSOT).
        /// </summary>
        public static string GitHubApiLatestReleaseUrl
        {
            get
            {
                if (Uri.TryCreate(_model.GitHubUrl.TrimEnd('/'), UriKind.Absolute, out var uri))
                {
                    string repoPath = uri.AbsolutePath.Trim('/');
                    if (repoPath.EndsWith(".git", StringComparison.OrdinalIgnoreCase))
                        repoPath = repoPath[..^4];
                    return $"https://api.github.com/repos/{repoPath}/releases/latest";
                }
                return string.Empty;
            }
        }
        public static string Version => _model.Version;
        public static string Description => _model.Description;
        public static DevConfigIcons Icons => _model.Icons;
        public static DevConfigDefaultSettings Defaults => _model.DefaultSettings;
        public static DevConfigGuard Guard => _model.Guard;
        public static DevConfigPrivacyLog PrivacyLog => _model.PrivacyLog;

        /// <summary>
        /// Evaluates copyright using the current device year dynamically.
        /// </summary>
        public static string Copyright =>
            _model.CopyrightTemplate.Replace("{Year}", DateTime.Now.Year.ToString());

        public static void Load()
        {
            try
            {
                string baseDir = AppDomain.CurrentDomain.BaseDirectory;
                string configPath = Path.Combine(baseDir, "Config", "DevConfig.json");

                if (!File.Exists(configPath))
                {
                    // Fallback to searching upward if running in dev folder
                    string altPath = Path.Combine(baseDir, "..", "..", "..", "Config", "DevConfig.json");
                    if (File.Exists(altPath))
                    {
                        configPath = altPath;
                    }
                }

                if (File.Exists(configPath))
                {
                    string json = File.ReadAllText(configPath);
                    var parsed = JsonSerializer.Deserialize<DevConfigModel>(json, new JsonSerializerOptions
                    {
                        PropertyNameCaseInsensitive = true
                    });
                    if (parsed != null)
                    {
                        _model = parsed;
                    }
                }
            }
            catch
            {
                // Graceful fallback to default in-memory model if read fails
            }
        }
    }
}
