using System;
using System.Runtime.InteropServices;
using System.Timers;

namespace MicDog.Core.Idle
{
    [StructLayout(LayoutKind.Sequential)]
    internal struct LASTINPUTINFO
    {
        public uint cbSize;
        public uint dwTime;
    }

    public class IdleDetector : IDisposable
    {
        [DllImport("user32.dll")]
        private static extern bool GetLastInputInfo(ref LASTINPUTINFO plii);

        private readonly System.Timers.Timer _timer;
        private bool _isTriggered;

        public event Action? IdleTimeoutReached;
        public event Action? UserReturned;

        public bool IsEnabled { get; set; }
        public int TimeoutMinutes { get; set; } = 10;

        public IdleDetector()
        {
            _timer = new System.Timers.Timer(5000) // check every 5 seconds
            {
                AutoReset = true
            };
            _timer.Elapsed += OnTimerElapsed;
        }

        public void Start() => _timer.Start();
        public void Stop() => _timer.Stop();

        public static TimeSpan GetIdleTime()
        {
            var lii = new LASTINPUTINFO { cbSize = (uint)Marshal.SizeOf<LASTINPUTINFO>() };
            if (GetLastInputInfo(ref lii))
            {
                uint currentTick = (uint)Environment.TickCount;
                uint idleTicks = currentTick - lii.dwTime;
                return TimeSpan.FromMilliseconds(idleTicks);
            }
            return TimeSpan.Zero;
        }

        private void OnTimerElapsed(object? sender, ElapsedEventArgs e)
        {
            if (!IsEnabled) return;

            var idle = GetIdleTime();
            if (idle.TotalMinutes >= TimeoutMinutes)
            {
                if (!_isTriggered)
                {
                    _isTriggered = true;
                    IdleTimeoutReached?.Invoke();
                }
            }
            else
            {
                if (_isTriggered)
                {
                    _isTriggered = false;
                    UserReturned?.Invoke();
                }
            }
        }

        public void Dispose()
        {
            _timer.Stop();
            _timer.Dispose();
        }
    }
}
