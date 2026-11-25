using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using MicDog.Config;
using MicDog.Core.Audio;

namespace MicDog.Core.Privacy
{
    public class PrivacyLogEntry
    {
        public string Id { get; set; } = Guid.NewGuid().ToString("N");
        public string AppName { get; set; } = string.Empty;
        public string ExecutablePath { get; set; } = string.Empty;
        public string MicrophoneDevice { get; set; } = string.Empty;
        public DateTime StartTime { get; set; } = DateTime.Now;
        public DateTime? EndTime { get; set; }
        public int DurationSeconds { get; set; }
        public bool IsActive => EndTime == null;

        public string FormattedTime => StartTime.ToLocalTime().ToString("MMM dd, yyyy • hh:mm tt");
        public string FormattedDuration => IsActive ? "Active now" : FormatDuration(DurationSeconds);

        private static string FormatDuration(int seconds)
        {
            if (seconds < 60) return $"{seconds}s";
            if (seconds < 3600) return $"{seconds / 60}m {seconds % 60}s";
            return $"{seconds / 3600}h {(seconds % 3600) / 60}m";
        }
    }

    public static class PrivacyHistoryManager
    {
        private static readonly string LogDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            AppConfig.Vendor,
            AppConfig.AppName);

        private static readonly string LogFilePath = Path.Combine(LogDir, "access_history.json");
        private static readonly object _lock = new();
        private static readonly ConcurrentDictionary<int, PrivacyLogEntry> _activeSessions = new();
        private static List<PrivacyLogEntry> _entries = new();

        public static event Action? HistoryUpdated;

        static PrivacyHistoryManager()
        {
            Load();
        }

        public static void Load()
        {
            lock (_lock)
            {
                try
                {
                    if (File.Exists(LogFilePath))
                    {
                        string json = File.ReadAllText(LogFilePath);
                        var loaded = JsonSerializer.Deserialize<List<PrivacyLogEntry>>(json);
                        if (loaded != null)
                        {
                            _entries = loaded;
                            bool cleanedStale = false;
                            foreach (var entry in _entries)
                            {
                                if (entry.EndTime == null)
                                {
                                    entry.EndTime = entry.StartTime;
                                    entry.DurationSeconds = Math.Max(1, entry.DurationSeconds);
                                    cleanedStale = true;
                                }
                            }
                            Prune();
                            if (cleanedStale) Save();
                            return;
                        }
                    }
                }
                catch { }

                _entries = new List<PrivacyLogEntry>();
            }
        }

        public static void Save()
        {
            lock (_lock)
            {
                try
                {
                    if (!Directory.Exists(LogDir))
                        Directory.CreateDirectory(LogDir);

                    string json = JsonSerializer.Serialize(_entries, new JsonSerializerOptions { WriteIndented = true });
                    File.WriteAllText(LogFilePath, json);
                }
                catch { }
            }
        }

        public static void RecordStart(AppProcessDetails app, string micDevice)
        {
            if (app.ProcessId <= 0) return;

            // If session already open, update
            if (_activeSessions.TryGetValue(app.ProcessId, out var existing))
            {
                existing.MicrophoneDevice = micDevice;
                return;
            }

            var entry = new PrivacyLogEntry
            {
                AppName = app.FriendlyName,
                ExecutablePath = app.ExecutablePath,
                MicrophoneDevice = micDevice,
                StartTime = DateTime.UtcNow
            };

            _activeSessions[app.ProcessId] = entry;

            lock (_lock)
            {
                _entries.Insert(0, entry);
                Prune();
            }

            Save();
            HistoryUpdated?.Invoke();
        }

        public static void RecordEnd(int pid)
        {
            if (_activeSessions.TryRemove(pid, out var entry))
            {
                entry.EndTime = DateTime.UtcNow;
                entry.DurationSeconds = (int)Math.Max(1, (entry.EndTime.Value - entry.StartTime).TotalSeconds);

                Save();
                HistoryUpdated?.Invoke();
            }
        }

        public static void CloseAllActive()
        {
            foreach (var kvp in _activeSessions)
            {
                kvp.Value.EndTime = DateTime.UtcNow;
                kvp.Value.DurationSeconds = (int)Math.Max(1, (kvp.Value.EndTime.Value - kvp.Value.StartTime).TotalSeconds);
            }
            _activeSessions.Clear();
            Save();
        }

        private static void Prune()
        {
            int maxRecords = AppConfig.PrivacyLog.MaxRecords;
            int retentionDays = AppConfig.PrivacyLog.RetentionDays;
            DateTime cutoff = DateTime.UtcNow.AddDays(-retentionDays);

            _entries = _entries
                .Where(e => e.StartTime >= cutoff)
                .Take(maxRecords)
                .ToList();
        }

        public static List<PrivacyLogEntry> GetAllEntries()
        {
            lock (_lock)
            {
                return _entries.ToList();
            }
        }

        public static void Clear()
        {
            lock (_lock)
            {
                _entries.Clear();
                _activeSessions.Clear();
                Save();
            }
            HistoryUpdated?.Invoke();
        }
    }
}
