using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using Microsoft.Win32;
using MicDog.Config;

namespace MicDog.Core.Storage
{
    public enum OverlayMicState
    {
        NoDevice,
        Recording,
        Muted,
        Ready
    }

    public class UserSettings
    {
        public string Theme { get; set; } = AppConfig.Defaults.Theme;
        public string OverlayMode { get; set; } = AppConfig.Defaults.OverlayMode;
        public string OverlayStyle { get; set; } = AppConfig.Defaults.OverlayStyle;
        public string OverlayHorizontal { get; set; } = AppConfig.Defaults.OverlayHorizontal;
        public string OverlayVertical { get; set; } = AppConfig.Defaults.OverlayVertical;
        public bool EnableOverlay { get; set; } = AppConfig.Defaults.EnableOverlay;
        public int OverlayDisplayDurationMs { get; set; } = AppConfig.Defaults.OverlayDisplayDurationMs;
        public string OverlayRecordingRule { get; set; } = AppConfig.Defaults.OverlayRecordingRule;
        public string OverlayMutedRule { get; set; } = AppConfig.Defaults.OverlayMutedRule;
        public string OverlayReadyRule { get; set; } = AppConfig.Defaults.OverlayReadyRule;
        public string OverlayNoDeviceRule { get; set; } = AppConfig.Defaults.OverlayNoDeviceRule;
        public int OverlayAutoHideSeconds { get; set; } = AppConfig.Defaults.OverlayAutoHideSeconds;
        public bool LeftClickOverlayOpensDashboard { get; set; } = AppConfig.Defaults.LeftClickOverlayOpensDashboard;
        public bool EnableAudioFeedback { get; set; } = AppConfig.Defaults.EnableAudioFeedback;
        public bool EnableMuteSound { get; set; } = AppConfig.Defaults.EnableMuteSound;
        public bool EnableUnmuteSound { get; set; } = AppConfig.Defaults.EnableUnmuteSound;
        public string MuteHotkey { get; set; } = AppConfig.Defaults.MuteHotkey;
        public bool RunAtStartup { get; set; } = AppConfig.Defaults.RunAtStartup;
        public bool AutoMuteOnIdle { get; set; } = AppConfig.Defaults.AutoMuteOnIdle;
        public int AutoMuteIdleTimeoutMinutes { get; set; } = AppConfig.Defaults.AutoMuteIdleTimeoutMinutes;
        public string TrayBlinkMode { get; set; } = AppConfig.Defaults.TrayBlinkMode;
        public bool IgnoreSoundSettings { get; set; } = true;
        public bool AutoCheckForUpdates { get; set; } = AppConfig.Defaults.AutoCheckForUpdates;
        public string TrayIconStyle { get; set; } = AppConfig.Defaults.TrayIconStyle;
        public string ProtectionMode { get; set; } = AppConfig.Defaults.ProtectionMode;
        public string LastNonMuteMode { get; set; } = AppConfig.Defaults.ProtectionMode;
        public string OverlayAppBlockedRule { get; set; } = AppConfig.Defaults.OverlayAppBlockedRule;
        public bool MatchByAppName { get; set; } = AppConfig.Defaults.MatchByAppName;
        public bool KeepSessionAllowUntilAppExits { get; set; } = AppConfig.Defaults.KeepSessionAllowUntilAppExits;
        public bool HasCompletedOnboarding { get; set; } = AppConfig.Defaults.HasCompletedOnboarding;
        public List<string> WhitelistedApps { get; set; } = new();
        public List<string> BlacklistedApps { get; set; } = new();
    }

    public static class UserSettingsManager
    {
        private const string RunRegistryKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private static readonly string SettingsDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            AppConfig.Vendor,
            AppConfig.AppName);

        private static readonly string SettingsFile = Path.Combine(SettingsDir, "settings.json");

        public static UserSettings Current { get; private set; } = new();

        public static string GetConfigFilePath() => SettingsFile;
        public static string GetConfigDirPath() => SettingsDir;

        public static void Initialize()
        {
            try
            {
                if (!Directory.Exists(SettingsDir))
                {
                    Directory.CreateDirectory(SettingsDir);
                }

                if (File.Exists(SettingsFile))
                {
                    string json = File.ReadAllText(SettingsFile);
                    var loaded = JsonSerializer.Deserialize<UserSettings>(json);
                    if (loaded != null)
                    {
                        Current = loaded;
                        return;
                    }
                }
            }
            catch
            {
                // Fallback to defaults
            }

            // Seed with SSOT Defaults
            Current = new UserSettings
            {
                Theme = AppConfig.Defaults.Theme,
                OverlayMode = AppConfig.Defaults.OverlayMode,
                EnableOverlay = AppConfig.Defaults.EnableOverlay,
                OverlayDisplayDurationMs = AppConfig.Defaults.OverlayDisplayDurationMs,
                EnableAudioFeedback = AppConfig.Defaults.EnableAudioFeedback,
                MuteHotkey = AppConfig.Defaults.MuteHotkey,
                RunAtStartup = AppConfig.Defaults.RunAtStartup,
                AutoMuteOnIdle = AppConfig.Defaults.AutoMuteOnIdle,
                AutoMuteIdleTimeoutMinutes = AppConfig.Defaults.AutoMuteIdleTimeoutMinutes,
                TrayBlinkMode = AppConfig.Defaults.TrayBlinkMode,
                AutoCheckForUpdates = AppConfig.Defaults.AutoCheckForUpdates,
                TrayIconStyle = AppConfig.Defaults.TrayIconStyle
            };

            Save();
        }

        public static void Save()
        {
            try
            {
                if (!Directory.Exists(SettingsDir))
                    Directory.CreateDirectory(SettingsDir);

                string json = JsonSerializer.Serialize(Current, new JsonSerializerOptions { WriteIndented = true });
                File.WriteAllText(SettingsFile, json);
                ApplyStartupRegistry(Current.RunAtStartup);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[UserSettingsManager] Save failed: {ex.Message}");
            }
        }

        public static void ApplyStartupRegistry(bool enable)
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(RunRegistryKey, true);
                if (key == null) return;

                string exePath = Environment.ProcessPath ?? string.Empty;
                if (string.IsNullOrEmpty(exePath)) return;

                if (enable)
                {
                    key.SetValue(AppConfig.AppName, $"\"{exePath}\" --background");
                }
                else
                {
                    if (key.GetValue(AppConfig.AppName) != null)
                    {
                        key.DeleteValue(AppConfig.AppName, false);
                    }
                }
            }
            catch
            {
                // Non-fatal if registry write is restricted
            }
        }
    }
}
