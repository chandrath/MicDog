using System;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace MicDog.Core
{
    public static class MemoryHelper
    {
        [DllImport("kernel32.dll")]
        private static extern bool SetProcessWorkingSetSize(IntPtr hProcess, IntPtr dwMinimumWorkingSetSize, IntPtr dwMaximumWorkingSetSize);

        /// <summary>
        /// Safely compacts the managed heap and trims cold startup/UI pages from the Windows working set.
        /// </summary>
        public static void TrimWorkingSet()
        {
            try
            {
                GC.Collect(2, GCCollectionMode.Optimized, false);
                using var proc = Process.GetCurrentProcess();
                SetProcessWorkingSetSize(proc.Handle, new IntPtr(-1), new IntPtr(-1));
            }
            catch { }
        }
    }
}
