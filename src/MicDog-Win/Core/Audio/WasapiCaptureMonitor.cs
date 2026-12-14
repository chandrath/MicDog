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

        private static readonly HashSet<int> _mutedPids = new();
        private static readonly HashSet<int> _policyMutedPids = new();
        private static readonly object _muteLock = new();

        public event EventHandler<CaptureStateEventArgs>? StateChanged;
        public Func<AppProcessDetails, bool>? ShouldForceMuteApp { get; set; }

        public bool IsMicrophoneInUse { get; private set; }
        public List<AppProcessDetails> CurrentActiveApplications { get; private set; } = new();
        public string CurrentMicrophoneDevice { get; private set; } = "Default Microphone";

        public WasapiCaptureMonitor(int intervalMs = 250)
        {
            _deviceEnumerator = new MMDeviceEnumerator();
            _pollingTimer = new System.Timers.Timer(intervalMs)
            {
                AutoReset = true
            };
            _pollingTimer.Elapsed += OnTimerElapsed;
            RegisterSessionNotifications();
        }

        private readonly List<MMDevice> _watchedDevices = new();
        private readonly List<AudioSessionManager> _watchedManagers = new();

        private void RegisterSessionNotifications()
        {
            try
            {
                var devices = _deviceEnumerator.EnumerateAudioEndPoints(DataFlow.Capture, DeviceState.Active);
                foreach (var device in devices)
                {
                    try
                    {
                        var sm = device.AudioSessionManager;
                        if (sm != null)
                        {
                            sm.OnSessionCreated += OnAudioSessionCreated;
                            _watchedDevices.Add(device);
                            _watchedManagers.Add(sm);
                        }
                        else
                        {
                            device.Dispose();
                        }
                    }
                    catch
                    {
                        device.Dispose();
                    }
                }
            }
            catch { }
        }

        private void OnAudioSessionCreated(object sender, object newSession)
        {
            // Immediately enforce policy & refresh state when any app opens a capture stream
            CheckCurrentState();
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
                bool anyEndpointMuted = false;
                string activeMicName = "Default Microphone";

                var devices = _deviceEnumerator.EnumerateAudioEndPoints(DataFlow.Capture, DeviceState.Active);
                int activeDeviceCount = devices.Count;
                foreach (var device in devices)
                {
                    using (device)
                    try
                    {
                        try
                        {
                            if (device.AudioEndpointVolume.Mute) anyEndpointMuted = true;
                        }
                        catch { }

                        var sessionManager = device.AudioSessionManager;
                        if (sessionManager == null) continue;

                        sessionManager.RefreshSessions();
                        var sessions = sessionManager.Sessions;
                        for (int i = 0; i < sessions.Count; i++)
                        {
                            using var session = sessions[i];
                            if (session.State == AudioSessionState.AudioSessionStateActive)
                            {
                                int pid = (int)session.GetProcessID;
                                if (pid > 0)
                                {
                                    var procDetails = ProcessResolver.GetDetails(pid);
                                    if (Core.Storage.UserSettingsManager.Current.IgnoreSoundSettings && procDetails.IsSystemSoundSettings)
                                    {
                                        continue;
                                    }

                                    inUse = true;
                                    activeMicName = device.FriendlyName;
                                    if (!activeAppsMap.ContainsKey(pid))
                                    {
                                        activeAppsMap[pid] = procDetails;
                                    }

                                    // Enforce per-app mute persistently across session resets, and auto-heal allowed sessions
                                    bool manualMute;
                                    bool policyMute = ShouldForceMuteApp?.Invoke(procDetails) == true;
                                    lock (_muteLock)
                                    {
                                        manualMute = _mutedPids.Contains(pid);
                                        if (policyMute && !manualMute) _policyMutedPids.Add(pid);
                                        else if (!policyMute && !manualMute) _policyMutedPids.Remove(pid);
                                    }

                                    if (manualMute || policyMute)
                                    {
                                        try
                                        {
                                            if (!session.SimpleAudioVolume.Mute)
                                            {
                                                session.SimpleAudioVolume.Mute = true;
                                            }
                                        }
                                        catch { }
                                    }
                                    else
                                    {
                                        try
                                        {
                                            if (session.SimpleAudioVolume.Mute)
                                            {
                                                session.SimpleAudioVolume.Mute = false;
                                            }
                                        }
                                        catch { }
                                    }
                                }
                            }
                        }
                    }
                    catch { }
                }

                IsMicrophoneInUse = inUse;
                CurrentActiveApplications = activeAppsMap.Values
                    .OrderBy(a => a.FriendlyName, StringComparer.OrdinalIgnoreCase)
                    .ThenBy(a => a.ProcessId)
                    .ToList();
                CurrentMicrophoneDevice = activeMicName;

                string sig = $"{inUse}:{anyEndpointMuted}:{activeDeviceCount}:{activeMicName}:{string.Join(",", CurrentActiveApplications.Select(x => x.ProcessId))}";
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
            foreach (var sm in _watchedManagers)
            {
                try { sm.OnSessionCreated -= OnAudioSessionCreated; } catch { }
            }
            _watchedManagers.Clear();
            foreach (var d in _watchedDevices)
            {
                try { d.Dispose(); } catch { }
            }
            _watchedDevices.Clear();
            _deviceEnumerator.Dispose();
        }

        public static bool IsAppCaptureMuted(int pid)
        {
            lock (_muteLock)
            {
                if (_mutedPids.Contains(pid)) return true;
            }

            try
            {
                using var enumerator = new MMDeviceEnumerator();
                var devices = enumerator.EnumerateAudioEndPoints(DataFlow.Capture, DeviceState.Active);
                foreach (var device in devices)
                {
                    var sm = device.AudioSessionManager;
                    if (sm == null) continue;
                    sm.RefreshSessions();
                    var sessions = sm.Sessions;
                    for (int i = 0; i < sessions.Count; i++)
                    {
                        if ((int)sessions[i].GetProcessID == pid && sessions[i].SimpleAudioVolume.Mute)
                            return true;
                    }
                }
            }
            catch { }
            return false;
        }

        public static bool ToggleAppCaptureMute(int pid)
        {
            bool newMute;
            lock (_muteLock)
            {
                if (_mutedPids.Contains(pid))
                {
                    _mutedPids.Remove(pid);
                    newMute = false;
                }
                else
                {
                    _mutedPids.Add(pid);
                    newMute = true;
                }
            }

            try
            {
                using var enumerator = new MMDeviceEnumerator();
                var devices = enumerator.EnumerateAudioEndPoints(DataFlow.Capture, DeviceState.Active);
                foreach (var device in devices)
                {
                    var sm = device.AudioSessionManager;
                    if (sm == null) continue;
                    sm.RefreshSessions();
                    var sessions = sm.Sessions;
                    for (int i = 0; i < sessions.Count; i++)
                    {
                        if ((int)sessions[i].GetProcessID == pid)
                        {
                            try { sessions[i].SimpleAudioVolume.Mute = newMute; } catch { }
                        }
                    }
                }
            }
            catch { }

            return newMute;
        }
    }
}
