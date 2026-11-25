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
        public bool IsSystemSoundSettings { get; set; }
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

        [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Auto)]
        private static extern IntPtr SendMessageTimeout(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam, uint fuFlags, uint uTimeout, out IntPtr lpdwResult);

        [DllImport("user32.dll", EntryPoint = "GetClassLongPtr", SetLastError = true)]
        private static extern IntPtr GetClassLongPtr64(IntPtr hWnd, int nIndex);

        [DllImport("user32.dll", EntryPoint = "GetClassLong", SetLastError = true)]
        private static extern uint GetClassLong32(IntPtr hWnd, int nIndex);

        private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        [DllImport("user32.dll")]
        private static extern bool IsWindowVisible(IntPtr hWnd);

        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        private static extern int GetWindowText(IntPtr hWnd, StringBuilder lpString, int nMaxCount);

        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        private static extern int GetWindowTextLength(IntPtr hWnd);

        private const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;
        private const uint WM_GETICON = 0x007F;
        private const uint SMTO_ABORTIFHUNG = 0x0002;
        private const int GCLP_HICON = -14;
        private const int GCLP_HICONSM = -34;

        private static bool IsGenericHostProcess(string procName) =>
            procName.Equals("rundll32", StringComparison.OrdinalIgnoreCase) ||
            procName.Equals("dllhost", StringComparison.OrdinalIgnoreCase) ||
            procName.Equals("mmc", StringComparison.OrdinalIgnoreCase) ||
            procName.Equals("control", StringComparison.OrdinalIgnoreCase);

        private static (IntPtr hwnd, string title) FindVisibleWindowForProcess(int pid)
        {
            IntPtr foundHwnd = IntPtr.Zero;
            string foundTitle = string.Empty;

            EnumWindows((hWnd, _) =>
            {
                GetWindowThreadProcessId(hWnd, out uint winPid);
                if (winPid != (uint)pid || !IsWindowVisible(hWnd)) return true;

                int len = GetWindowTextLength(hWnd);
                if (len <= 0) return true;

                var sb = new StringBuilder(len + 1);
                if (GetWindowText(hWnd, sb, sb.Capacity) > 0)
                {
                    string title = sb.ToString().Trim();
                    if (!string.IsNullOrEmpty(title))
                    {
                        foundHwnd = hWnd;
                        foundTitle = title;
                        return false;
                    }
                }
                return true;
            }, IntPtr.Zero);

            return (foundHwnd, foundTitle);
        }

        private static IntPtr GetClassLongPtrSafe(IntPtr hWnd, int nIndex) =>
            IntPtr.Size > 4 ? GetClassLongPtr64(hWnd, nIndex) : new IntPtr(GetClassLong32(hWnd, nIndex));

        private static ImageSource? TryGetWindowIcon(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero) return null;

            IntPtr hIcon = IntPtr.Zero;
            int[] iconTypes = { 1 /* ICON_BIG */, 0 /* ICON_SMALL */, 2 /* ICON_SMALL2 */ };
            foreach (int t in iconTypes)
            {
                if (SendMessageTimeout(hwnd, WM_GETICON, new IntPtr(t), IntPtr.Zero, SMTO_ABORTIFHUNG, 100, out hIcon) != IntPtr.Zero && hIcon != IntPtr.Zero)
                    break;
            }

            if (hIcon == IntPtr.Zero) hIcon = GetClassLongPtrSafe(hwnd, GCLP_HICON);
            if (hIcon == IntPtr.Zero) hIcon = GetClassLongPtrSafe(hwnd, GCLP_HICONSM);
            if (hIcon == IntPtr.Zero) return null;

            try
            {
                var bmpSource = Imaging.CreateBitmapSourceFromHIcon(
                    hIcon,
                    System.Windows.Int32Rect.Empty,
                    BitmapSizeOptions.FromEmptyOptions());
                bmpSource.Freeze();
                return bmpSource;
            }
            catch
            {
                return null;
            }
        }

        public static AppProcessDetails GetDetails(int processId)
        {
            if (processId <= 0)
            {
                return new AppProcessDetails { ProcessId = processId, FriendlyName = "System Audio" };
            }

            if (_cache.TryGetValue(processId, out var cached))
                return cached;

            var details = new AppProcessDetails { ProcessId = processId };
            bool shouldCache = true;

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

                bool isHost = IsGenericHostProcess(procName);
                string windowTitle = string.Empty;
                IntPtr hwnd = IntPtr.Zero;
                try
                {
                    windowTitle = proc.MainWindowTitle;
                    hwnd = proc.MainWindowHandle;
                }
                catch { }

                if (isHost)
                {
                    if (procName.Equals("rundll32", StringComparison.OrdinalIgnoreCase))
                    {
                        try
                        {
                            foreach (ProcessModule mod in proc.Modules)
                            {
                                if (mod.ModuleName.Equals("mmsys.cpl", StringComparison.OrdinalIgnoreCase))
                                {
                                    details.IsSystemSoundSettings = true;
                                    break;
                                }
                            }
                        }
                        catch { }
                    }

                    if (string.IsNullOrWhiteSpace(windowTitle) || hwnd == IntPtr.Zero)
                    {
                        var found = FindVisibleWindowForProcess(processId);
                        if (!string.IsNullOrWhiteSpace(found.title))
                        {
                            windowTitle = found.title;
                            hwnd = found.hwnd;
                        }
                    }

                    if (!string.IsNullOrWhiteSpace(windowTitle))
                    {
                        details.FriendlyName = $"{windowTitle} (System)";
                        details.AppIconSource = TryGetWindowIcon(hwnd);
                    }
                    else
                    {
                        // Host window may still be initializing; avoid caching generic host name prematurely
                        shouldCache = false;
                    }
                }

                // Extract authentic application icon from exe if not already resolved from window
                if (details.AppIconSource == null && !string.IsNullOrEmpty(exePath) && File.Exists(exePath))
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
                }

                if (!isHost && !string.IsNullOrEmpty(exePath) && File.Exists(exePath))
                {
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

                if (string.IsNullOrWhiteSpace(details.FriendlyName) && !string.IsNullOrWhiteSpace(windowTitle))
                {
                    details.FriendlyName = windowTitle;
                }
            }
            catch
            {
                details.FriendlyName = $"Process ({processId})";
            }

            if (shouldCache)
            {
                if (_cache.Count > 40)
                {
                    PruneDeadProcesses();
                }
                _cache[processId] = details;
            }
            return details;
        }

        private static void PruneDeadProcesses()
        {
            foreach (var pid in _cache.Keys)
            {
                try
                {
                    using var p = Process.GetProcessById(pid);
                    if (p.HasExited) _cache.TryRemove(pid, out _);
                }
                catch
                {
                    _cache.TryRemove(pid, out _);
                }
            }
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
