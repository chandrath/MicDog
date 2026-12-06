using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using MicDog.Config;
using MicDog.Core.Audio;
using MicDog.Core.Storage;

namespace MicDog.Core.Privacy
{
    public enum ProtectionMode
    {
        Normal,
        DogMode,
        GlobalMute
    }

    public enum AppAccessDecision
    {
        Allow,
        AllowWhitelisted,
        BlockBlacklisted,
        BlockGlobalMute,
        PromptRequired
    }

    public class PendingPromptItem
    {
        public string AppKey { get; init; } = string.Empty;
        public AppProcessDetails App { get; init; } = new();
        public DateTime RequestedAtUtc { get; init; } = DateTime.UtcNow;
    }

    /// <summary>
    /// Isolated application-level microphone firewall and policy engine.
    /// Evaluates Normal, DogMode, and GlobalMute rules using SSOT config values.
    /// </summary>
    public static class MicAccessPolicy
    {
        private static readonly object _lock = new();
        private static readonly HashSet<int> _sessionAllowedPids = new();
        private static readonly Dictionary<string, DateTime> _denyCooldownsUtc = new(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, DateTime> _blockedAlertCooldownsUtc = new(StringComparer.OrdinalIgnoreCase);
        private static readonly List<PendingPromptItem> _pendingPrompts = new();
        private static HashSet<string> _lastActiveAppKeys = new(StringComparer.OrdinalIgnoreCase);
        private static AppProcessDetails? _lastRequestedApp;

        public static AppProcessDetails? LastRequestedApp
        {
            get { lock (_lock) { return _lastRequestedApp; } }
        }

        public static event Action? PendingPromptsChanged;
        public static event Action<AppProcessDetails>? BlockedAppDetected;
        public static event Action? PolicyChanged;

        public static ProtectionMode CurrentMode
        {
            get
            {
                string raw = UserSettingsManager.Current.ProtectionMode;
                if (Enum.TryParse<ProtectionMode>(raw, ignoreCase: true, out var mode))
                    return mode;
                return ProtectionMode.Normal;
            }
        }

        public static void SetMode(ProtectionMode mode)
        {
            lock (_lock)
            {
                if (mode != ProtectionMode.GlobalMute)
                {
                    UserSettingsManager.Current.LastNonMuteMode = mode.ToString();
                }

                UserSettingsManager.Current.ProtectionMode = mode.ToString();
                UserSettingsManager.Save();

                if (mode != ProtectionMode.DogMode)
                {
                    _sessionAllowedPids.Clear();
                    _pendingPrompts.Clear();
                    _denyCooldownsUtc.Clear();
                    _lastRequestedApp = null;
                }
            }

            PendingPromptsChanged?.Invoke();
            PolicyChanged?.Invoke();
        }

        public static ProtectionMode ToggleGlobalMuteMode()
        {
            ProtectionMode next;
            if (CurrentMode == ProtectionMode.GlobalMute)
            {
                next = Enum.TryParse<ProtectionMode>(UserSettingsManager.Current.LastNonMuteMode, true, out var prev) &&
                       prev != ProtectionMode.GlobalMute
                    ? prev
                    : ProtectionMode.Normal;
            }
            else
            {
                next = ProtectionMode.GlobalMute;
            }

            SetMode(next);
            return next;
        }

        public static string ResolveAppKey(AppProcessDetails app, bool exactPath = false)
        {
            if (!exactPath && !string.IsNullOrWhiteSpace(app.ExecutablePath))
            {
                string fileName = Path.GetFileName(app.ExecutablePath).Trim();
                if (!string.IsNullOrEmpty(fileName)) return fileName;
            }

            if (!string.IsNullOrWhiteSpace(app.ExecutablePath))
                return app.ExecutablePath.Trim();

            return app.FriendlyName.Trim();
        }

        public static bool IsSystemIgnored(AppProcessDetails app)
        {
            if (app.IsSystemSoundSettings) return true;

            string fileName = !string.IsNullOrWhiteSpace(app.ExecutablePath)
                ? Path.GetFileName(app.ExecutablePath)
                : app.FriendlyName;

            if (string.IsNullOrWhiteSpace(fileName)) return false;

            return AppConfig.Guard.SystemIgnoredProcessNames
                .Any(ignored => string.Equals(ignored, fileName, StringComparison.OrdinalIgnoreCase));
        }

        private static bool IsEntryMatch(string entry, AppProcessDetails app)
        {
            if (string.IsNullOrWhiteSpace(entry)) return false;
            string trimmed = entry.Trim();
            bool isExactPathRule = trimmed.Contains('\\') || trimmed.Contains('/');
            if (isExactPathRule)
            {
                return !string.IsNullOrWhiteSpace(app.ExecutablePath) &&
                       string.Equals(trimmed, app.ExecutablePath.Trim(), StringComparison.OrdinalIgnoreCase);
            }

            string fileName = !string.IsNullOrWhiteSpace(app.ExecutablePath)
                ? Path.GetFileName(app.ExecutablePath).Trim()
                : app.FriendlyName.Trim();
            return !string.IsNullOrEmpty(fileName) &&
                   string.Equals(trimmed, fileName, StringComparison.OrdinalIgnoreCase);
        }

        public static bool IsBlacklisted(AppProcessDetails app) =>
            UserSettingsManager.Current.BlacklistedApps.Any(entry => IsEntryMatch(entry, app));

        public static bool IsWhitelisted(AppProcessDetails app) =>
            UserSettingsManager.Current.WhitelistedApps.Any(entry => IsEntryMatch(entry, app));

        public static AppAccessDecision Evaluate(AppProcessDetails app)
        {
            if (IsSystemIgnored(app)) return AppAccessDecision.Allow;

            var mode = CurrentMode;
            if (mode == ProtectionMode.GlobalMute)
                return AppAccessDecision.BlockGlobalMute;

            if (IsBlacklisted(app))
                return AppAccessDecision.BlockBlacklisted;

            if (mode == ProtectionMode.Normal)
                return AppAccessDecision.Allow;

            // DogMode
            if (IsWhitelisted(app))
                return AppAccessDecision.AllowWhitelisted;

            lock (_lock)
            {
                if (_sessionAllowedPids.Contains(app.ProcessId))
                    return AppAccessDecision.Allow;
            }

            return AppAccessDecision.PromptRequired;
        }

        public static bool ShouldForceMuteSession(AppProcessDetails app)
        {
            var decision = Evaluate(app);
            return decision is AppAccessDecision.BlockBlacklisted
                or AppAccessDecision.BlockGlobalMute
                or AppAccessDecision.PromptRequired;
        }

        /// <summary>
        /// Updates session tracking, prompt queue, and rate-limited blacklist alerts
        /// based on the current active capture applications.
        /// </summary>
        public static void ProcessActiveApps(IReadOnlyList<AppProcessDetails> activeApps)
        {
            var activePids = new HashSet<int>(activeApps.Select(a => a.ProcessId));
            var currentKeys = new HashSet<string>(
                activeApps.Where(a => !IsSystemIgnored(a)).Select(a => ResolveAppKey(a)),
                StringComparer.OrdinalIgnoreCase);
            var blockedToNotify = new List<AppProcessDetails>();
            bool queueChanged = false;
            var now = DateTime.UtcNow;

            lock (_lock)
            {
                // Reset timeout/deny & alert cooldowns when an app stops its mic session so a fresh retry prompts/alerts immediately
                foreach (string prevKey in _lastActiveAppKeys)
                {
                    if (!currentKeys.Contains(prevKey))
                    {
                        _denyCooldownsUtc.Remove(prevKey);
                        _blockedAlertCooldownsUtc.Remove(prevKey);
                    }
                }
                _lastActiveAppKeys = currentKeys;
                // Strict (default): revoke temporary Allow when mic stream goes idle; Optional: keep until OS process exits
                bool keepUntilExit = UserSettingsManager.Current.KeepSessionAllowUntilAppExits;
                _sessionAllowedPids.RemoveWhere(pid => keepUntilExit ? !IsProcessAlive(pid) : !activePids.Contains(pid));

                // Expire timed-out prompts (auto-deny)
                int timeoutSec = Math.Max(5, AppConfig.Guard.PromptTimeoutSeconds);
                int removedTimedOut = _pendingPrompts.RemoveAll(p =>
                {
                    bool expired = (now - p.RequestedAtUtc).TotalSeconds >= timeoutSec || !activePids.Contains(p.App.ProcessId);
                    if (expired && (now - p.RequestedAtUtc).TotalSeconds >= timeoutSec)
                    {
                        _denyCooldownsUtc[p.AppKey] = now;
                    }
                    return expired;
                });
                if (removedTimedOut > 0) queueChanged = true;

                foreach (var app in activeApps)
                {
                    if (IsSystemIgnored(app)) continue;

                    var decision = Evaluate(app);
                    string key = ResolveAppKey(app);

                    if (decision == AppAccessDecision.BlockBlacklisted)
                    {
                        int alertCooldown = Math.Max(5, AppConfig.Guard.BlockedAlertCooldownSeconds);
                        if (!_blockedAlertCooldownsUtc.TryGetValue(key, out var lastAlert) ||
                            (now - lastAlert).TotalSeconds >= alertCooldown)
                        {
                            _blockedAlertCooldownsUtc[key] = now;
                            blockedToNotify.Add(app);
                        }
                    }
                    else if (decision == AppAccessDecision.PromptRequired)
                    {
                        int denyCooldown = Math.Max(5, AppConfig.Guard.DenyCooldownSeconds);
                        if (_denyCooldownsUtc.TryGetValue(key, out var deniedAt) &&
                            (now - deniedAt).TotalSeconds < denyCooldown)
                        {
                            continue;
                        }

                        bool alreadyQueued = _pendingPrompts.Any(p => string.Equals(p.AppKey, key, StringComparison.OrdinalIgnoreCase));
                        _lastRequestedApp = app;
                        if (!alreadyQueued && _pendingPrompts.Count < Math.Max(1, AppConfig.Guard.MaxPendingPrompts))
                        {
                            _pendingPrompts.Add(new PendingPromptItem
                            {
                                AppKey = key,
                                App = app,
                                RequestedAtUtc = now
                            });
                            queueChanged = true;
                        }
                    }
                }
            }

            if (queueChanged) PendingPromptsChanged?.Invoke();
            foreach (var blocked in blockedToNotify)
            {
                BlockedAppDetected?.Invoke(blocked);
            }
        }

        private static bool IsProcessAlive(int pid)
        {
            try
            {
                using var proc = Process.GetProcessById(pid);
                return !proc.HasExited;
            }
            catch
            {
                return false;
            }
        }

        public static IReadOnlyList<PendingPromptItem> GetPendingPrompts()
        {
            lock (_lock)
            {
                return _pendingPrompts.ToList();
            }
        }

        public static void ApproveSession(AppProcessDetails app)
        {
            string key = ResolveAppKey(app);
            lock (_lock)
            {
                _sessionAllowedPids.Add(app.ProcessId);
                _pendingPrompts.RemoveAll(p => string.Equals(p.AppKey, key, StringComparison.OrdinalIgnoreCase));
                _denyCooldownsUtc.Remove(key);
                if (_lastRequestedApp != null && string.Equals(ResolveAppKey(_lastRequestedApp), key, StringComparison.OrdinalIgnoreCase))
                {
                    _lastRequestedApp = null;
                }
            }

            PendingPromptsChanged?.Invoke();
            PolicyChanged?.Invoke();
        }

        public static void ApproveLastRequestedApp()
        {
            AppProcessDetails? target;
            lock (_lock) { target = _lastRequestedApp; }
            if (target != null) ApproveSession(target);
        }

        public static void ApproveWhitelist(AppProcessDetails app)
        {
            AddToWhitelist(ResolveAppKey(app));
            ApproveSession(app);
        }

        public static void DenySession(AppProcessDetails app)
        {
            string key = ResolveAppKey(app);
            lock (_lock)
            {
                _sessionAllowedPids.Remove(app.ProcessId);
                _denyCooldownsUtc[key] = DateTime.UtcNow;
                _pendingPrompts.RemoveAll(p => string.Equals(p.AppKey, key, StringComparison.OrdinalIgnoreCase));
            }

            PendingPromptsChanged?.Invoke();
            PolicyChanged?.Invoke();
        }

        public static void DenyAllPending()
        {
            var now = DateTime.UtcNow;
            lock (_lock)
            {
                foreach (var item in _pendingPrompts)
                {
                    _denyCooldownsUtc[item.AppKey] = now;
                }
                _pendingPrompts.Clear();
            }

            PendingPromptsChanged?.Invoke();
            PolicyChanged?.Invoke();
        }

        public static void AddToWhitelist(string appKey)
        {
            if (string.IsNullOrWhiteSpace(appKey)) return;
            var settings = UserSettingsManager.Current;
            settings.BlacklistedApps.RemoveAll(x => string.Equals(x, appKey, StringComparison.OrdinalIgnoreCase));
            if (!settings.WhitelistedApps.Any(x => string.Equals(x, appKey, StringComparison.OrdinalIgnoreCase)))
            {
                settings.WhitelistedApps.Add(appKey);
            }
            UserSettingsManager.Save();
            PolicyChanged?.Invoke();
        }

        public static void RemoveFromWhitelist(string appKey)
        {
            if (string.IsNullOrWhiteSpace(appKey)) return;
            UserSettingsManager.Current.WhitelistedApps.RemoveAll(x => string.Equals(x, appKey, StringComparison.OrdinalIgnoreCase));
            UserSettingsManager.Save();
            PolicyChanged?.Invoke();
        }

        public static void AddToBlacklist(string appKey, int? pid = null)
        {
            if (string.IsNullOrWhiteSpace(appKey)) return;
            var settings = UserSettingsManager.Current;
            settings.WhitelistedApps.RemoveAll(x => string.Equals(x, appKey, StringComparison.OrdinalIgnoreCase));
            if (!settings.BlacklistedApps.Any(x => string.Equals(x, appKey, StringComparison.OrdinalIgnoreCase)))
            {
                settings.BlacklistedApps.Add(appKey);
            }
            UserSettingsManager.Save();

            lock (_lock)
            {
                if (pid.HasValue) _sessionAllowedPids.Remove(pid.Value);
                _pendingPrompts.RemoveAll(p => string.Equals(p.AppKey, appKey, StringComparison.OrdinalIgnoreCase));
            }

            PendingPromptsChanged?.Invoke();
            PolicyChanged?.Invoke();
        }

        public static void RemoveFromBlacklist(string appKey)
        {
            if (string.IsNullOrWhiteSpace(appKey)) return;
            UserSettingsManager.Current.BlacklistedApps.RemoveAll(x => string.Equals(x, appKey, StringComparison.OrdinalIgnoreCase));
            UserSettingsManager.Save();
            PolicyChanged?.Invoke();
        }
    }
}
