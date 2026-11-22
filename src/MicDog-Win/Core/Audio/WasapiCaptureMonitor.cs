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
        public IReadOnlyList<AppProcessDetails> ActiveApplications { get; }
        public string MicrophoneDeviceName { get; }

        public CaptureStateEventArgs(bool isInUse, List<AppProcessDetails> activeApps, string micDeviceName)
        {
            IsInUse = isInUse;
            ActiveApplications = activeApps;
            MicrophoneDeviceName = micDeviceName;
        }
    }

    public class WasapiCaptureMonitor : IDisposable
    {
        private readonly MMDeviceEnumerator _deviceEnumerator;
        private readonly System.Timers.Timer _pollingTimer;
        private bool _isDisposed;
        private bool _lastState;
        private string _lastSignature = string.Empty;

        public event EventHandler<CaptureStateEventArgs>? StateChanged;

        public bool IsMicrophoneInUse { get; private set; }
        public List<AppProcessDetails> CurrentActiveApplications { get; private set; } = new();
        public string CurrentMicrophoneDevice { get; private set; } = "Default Microphone";

        public WasapiCaptureMonitor(int intervalMs = 800)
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

        public void Stop() => _pollingTimer.Stop();

        private void OnTimerElapsed(object? sender, ElapsedEventArgs e) => CheckCurrentState();

        public void CheckCurrentState()
        {
            if (_isDisposed) return;

            try
            {
                var activeAppsMap = new Dictionary<int, AppProcessDetails>();
                bool inUse = false;
                string activeMicName = "Default Microphone";

                var devices = _deviceEnumerator.EnumerateAudioEndPoints(DataFlow.Capture, DeviceState.Active);
                foreach (var device in devices)
                {
                    try
                    {
                        var sessionManager = device.AudioSessionManager;
                        if (sessionManager == null) continue;

                        sessionManager.RefreshSessions();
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
                                    activeMicName = device.FriendlyName;
                                    if (!activeAppsMap.ContainsKey(pid))
                                    {
                                        activeAppsMap[pid] = ProcessResolver.GetDetails(pid);
                                    }
                                }
                            }
                        }
                    }
                    catch { }
                }

                IsMicrophoneInUse = inUse;
                CurrentActiveApplications = activeAppsMap.Values.ToList();
                CurrentMicrophoneDevice = activeMicName;

                string sig = $"{inUse}:{activeMicName}:{string.Join(",", CurrentActiveApplications.Select(x => x.ProcessId))}";
                if (_lastState != inUse || _lastSignature != sig)
                {
                    _lastState = inUse;
                    _lastSignature = sig;
                    StateChanged?.Invoke(this, new CaptureStateEventArgs(inUse, CurrentActiveApplications, CurrentMicrophoneDevice));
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
