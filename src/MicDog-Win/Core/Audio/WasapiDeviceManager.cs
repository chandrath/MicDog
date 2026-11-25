using System;
using System.Collections.Generic;
using System.Linq;
using System.Timers;
using NAudio.CoreAudioApi;

namespace MicDog.Core.Audio
{
    public class AudioDeviceInfo
    {
        public string Id { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public bool IsDefault { get; set; }
        public bool IsMuted { get; set; }
        public float PeakLevel { get; set; } // 0.0 to 1.0
    }

    public class WasapiDeviceManager : IDisposable
    {
        private readonly MMDeviceEnumerator _deviceEnumerator;
        private readonly System.Timers.Timer _meterTimer;
        private bool _isDisposed;

        public event Action<List<AudioDeviceInfo>>? MetersUpdated;

        public WasapiDeviceManager()
        {
            _deviceEnumerator = new MMDeviceEnumerator();
            _meterTimer = new System.Timers.Timer(50) // 20 FPS live meters when active
            {
                AutoReset = true
            };
            _meterTimer.Elapsed += (s, e) => PollMeters();
        }

        public void StartMonitoring() => _meterTimer.Start();
        public void StopMonitoring() => _meterTimer.Stop();

        public List<AudioDeviceInfo> GetConnectedDevices()
        {
            var list = new List<AudioDeviceInfo>();
            try
            {
                string defaultId = string.Empty;
                try
                {
                    using var def = _deviceEnumerator.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Communications);
                    defaultId = def.ID;
                }
                catch { }

                var devices = _deviceEnumerator.EnumerateAudioEndPoints(DataFlow.Capture, DeviceState.Active);
                foreach (var d in devices)
                {
                    using (d)
                    try
                    {
                        float peak = 0;
                        try { peak = d.AudioMeterInformation.MasterPeakValue; } catch { }

                        list.Add(new AudioDeviceInfo
                        {
                            Id = d.ID,
                            Name = d.FriendlyName,
                            IsDefault = string.Equals(d.ID, defaultId, StringComparison.OrdinalIgnoreCase),
                            IsMuted = d.AudioEndpointVolume.Mute,
                            PeakLevel = peak
                        });
                    }
                    catch { }
                }
            }
            catch { }
            return list;
        }

        private void PollMeters()
        {
            if (_isDisposed) return;
            var devices = GetConnectedDevices();
            MetersUpdated?.Invoke(devices);
        }

        public void Dispose()
        {
            if (_isDisposed) return;
            _isDisposed = true;
            _meterTimer.Stop();
            _meterTimer.Dispose();
            _deviceEnumerator.Dispose();
        }
    }
}
