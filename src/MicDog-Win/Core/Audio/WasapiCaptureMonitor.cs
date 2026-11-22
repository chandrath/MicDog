using System;
using System.Collections.Generic;
using System.Linq;
using System.Timers;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;

namespace MicDog.Core.Audio
{
    public class CaptureStateEventArgs : EventArgs
    {
        public bool IsInUse { get; }
        public IReadOnlyList<string> ActiveApplications { get; }
        public IReadOnlyList<int> ActiveProcessIds { get; }

        public CaptureStateEventArgs(bool isInUse, List<string> activeApps, List<int> processIds)
        {
            IsInUse = isInUse;
            ActiveApplications = activeApps;
            ActiveProcessIds = processIds;
        }
    }

    public class WasapiCaptureMonitor : IDisposable
    {
        private readonly MMDeviceEnumerator _deviceEnumerator;
        private readonly System.Timers.Timer _pollingTimer;
        private bool _isDisposed;
        private bool _lastState;
        private string _lastAppSignature = string.Empty;

        public event EventHandler<CaptureStateEventArgs>? StateChanged;

        public bool IsMicrophoneInUse { get; private set; }
        public List<string> CurrentActiveApplications { get; private set; } = new();

        public WasapiCaptureMonitor(int intervalMs = 1000)
        {
            _deviceEnumerator = new MMDeviceEnumerator();
            _pollingTimer = new System.Timers.Timer(intervalMs)
            {
                AutoReset = true
            };
            _pollingTimer.Elapsed += OnTimerElapsed;
        }

        public void Start()
        {
            _pollingTimer.Start();
            CheckCurrentState();
        }

        public void Stop()
        {
            _pollingTimer.Stop();
        }

        private void OnTimerElapsed(object? sender, ElapsedEventArgs e)
        {
            CheckCurrentState();
        }

        public void CheckCurrentState()
        {
            if (_isDisposed) return;

            try
            {
                var activeApps = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var activePids = new HashSet<int>();
                bool inUse = false;

                var devices = _deviceEnumerator.EnumerateAudioEndPoints(DataFlow.Capture, DeviceState.Active);
                foreach (var device in devices)
                {
                    try
                    {
                        var sessionManager = device.AudioSessionManager;
                        if (sessionManager == null) continue;

                        var sessions = sessionManager.Sessions;
                        for (int i = 0; i < sessions.Count; i++)
                        {
                            var session = sessions[i];
                            if (session.State == AudioSessionState.AudioSessionStateActive)
                            {
                                int pid = (int)session.GetProcessID;
                                if (pid > 0)
                                {
                                    inUse = true;
                                    activePids.Add(pid);
                                    string friendlyName = ProcessResolver.GetProcessFriendlyName(pid);
                                    activeApps.Add(friendlyName);
                                }
                            }
                        }
                    }
                    catch
                    {
                        // Some endpoints might be temporarily busy or changing state
                    }
                }

                IsMicrophoneInUse = inUse;
                CurrentActiveApplications = activeApps.ToList();

                string currentSignature = $"{inUse}:{string.Join(",", CurrentActiveApplications.OrderBy(x => x))}";
                if (_lastState != inUse || _lastAppSignature != currentSignature)
                {
                    _lastState = inUse;
                    _lastAppSignature = currentSignature;
                    StateChanged?.Invoke(this, new CaptureStateEventArgs(inUse, CurrentActiveApplications, activePids.ToList()));
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[WasapiCaptureMonitor] Scan error: {ex.Message}");
            }
        }

        public void Dispose()
        {
            if (_isDisposed) return;
            _isDisposed = true;
            _pollingTimer.Stop();
            _pollingTimer.Dispose();
            _deviceEnumerator.Dispose();
        }
    }
}
