using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace MicDog.Core.Audio
{
    public class AppProcessDetails
    {
        public int ProcessId { get; set; }
        public string FriendlyName { get; set; } = "Unknown Application";
        public string ExecutablePath { get; set; } = string.Empty;
        public string ExecutableDirectory => !string.IsNullOrEmpty(ExecutablePath) ? Path.GetDirectoryName(ExecutablePath) ?? string.Empty : string.Empty;
        public ImageSource? AppIconSource { get; set; }
    }

    public static class ProcessResolver
    {
        private static readonly ConcurrentDictionary<int, AppProcessDetails> _cache = new();

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Auto)]
        private static extern bool QueryFullProcessImageName(IntPtr hProcess, int dwFlags, [Out] StringBuilder lpExeName, ref int lpdwSize);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr OpenProcess(uint processAccess, bool bInheritHandle, int processId);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CloseHandle(IntPtr hObject);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool DestroyIcon(IntPtr hIcon);

        private const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;

        public static AppProcessDetails GetDetails(int processId)
        {
            if (processId <= 0)
            {
                return new AppProcessDetails { ProcessId = processId, FriendlyName = "System Audio" };
            }

            if (_cache.TryGetValue(processId, out var cached))
                return cached;

            var details = new AppProcessDetails { ProcessId = processId };

            try
            {
                using var proc = Process.GetProcessById(processId);
                string procName = proc.ProcessName;
                details.FriendlyName = procName;

                string exePath = QueryProcessPath(processId);
                if (string.IsNullOrEmpty(exePath))
                {
                    try { exePath = proc.MainModule?.FileName ?? string.Empty; } catch { }
                }

                details.ExecutablePath = exePath;

                // Extract authentic application icon
                if (!string.IsNullOrEmpty(exePath) && File.Exists(exePath))
                {
                    try
                    {
                        using var sysIcon = System.Drawing.Icon.ExtractAssociatedIcon(exePath);
                        if (sysIcon != null)
                        {
                            IntPtr hIcon = sysIcon.Handle;
                            var bmpSource = Imaging.CreateBitmapSourceFromHIcon(
                                hIcon,
                                System.Windows.Int32Rect.Empty,
                                BitmapSizeOptions.FromEmptyOptions());
                            bmpSource.Freeze();
                            details.AppIconSource = bmpSource;
                        }
                    }
                    catch { }

                    try
                    {
                        var vi = FileVersionInfo.GetVersionInfo(exePath);
                        if (!string.IsNullOrWhiteSpace(vi.FileDescription))
                        {
                            details.FriendlyName = vi.FileDescription;
                        }
                    }
                    catch { }
                }

                if (string.IsNullOrWhiteSpace(details.FriendlyName) && !string.IsNullOrWhiteSpace(proc.MainWindowTitle))
                {
                    details.FriendlyName = proc.MainWindowTitle;
                }
            }
            catch
            {
                details.FriendlyName = $"Process ({processId})";
            }

            _cache[processId] = details;
            return details;
        }

        private static string QueryProcessPath(int pid)
        {
            IntPtr hProcess = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
            if (hProcess == IntPtr.Zero) return string.Empty;

            try
            {
                var sb = new StringBuilder(1024);
                int size = sb.Capacity;
                if (QueryFullProcessImageName(hProcess, 0, sb, ref size))
                {
                    return sb.ToString();
                }
            }
            finally
            {
                CloseHandle(hProcess);
            }
            return string.Empty;
        }

        public static void ClearCache() => _cache.Clear();
    }
}
