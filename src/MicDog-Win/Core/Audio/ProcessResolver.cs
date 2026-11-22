using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;

namespace MicDog.Core.Audio
{
    public static class ProcessResolver
    {
        private static readonly ConcurrentDictionary<int, string> _cache = new();

        public static string GetProcessFriendlyName(int processId)
        {
            if (processId <= 0)
                return "System Audio";

            if (_cache.TryGetValue(processId, out string? cached))
                return cached;

            try
            {
                using var proc = Process.GetProcessById(processId);
                string name = proc.ProcessName;

                // Attempt to get friendly window title or MainModule description
                try
                {
                    if (!string.IsNullOrWhiteSpace(proc.MainWindowTitle))
                    {
                        name = proc.MainWindowTitle;
                    }
                    else if (proc.MainModule?.FileVersionInfo.FileDescription is { Length: > 0 } desc)
                    {
                        name = desc;
                    }
                }
                catch
                {
                    // Access denied for elevated processes; fallback to ProcessName
                }

                _cache[processId] = name;
                return name;
            }
            catch
            {
                return $"Process ({processId})";
            }
        }

        public static void ClearCache() => _cache.Clear();
    }
}
