using System;
using NAudio.CoreAudioApi;

namespace MicDog.Core.Audio
{
    public class GlobalAudioMuter : IDisposable
    {
        private readonly MMDeviceEnumerator _deviceEnumerator;
        public event Action<bool>? MuteStateChanged;

        public GlobalAudioMuter()
        {
            _deviceEnumerator = new MMDeviceEnumerator();
        }

        public bool IsMuted()
        {
            try
            {
                using var defaultDevice = _deviceEnumerator.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Communications);
                return defaultDevice.AudioEndpointVolume.Mute;
            }
            catch
            {
                try
                {
                    using var defaultConsole = _deviceEnumerator.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Console);
                    return defaultConsole.AudioEndpointVolume.Mute;
                }
                catch
                {
                    return false;
                }
            }
        }

        public bool ToggleMute()
        {
            bool current = IsMuted();
            bool target = !current;
            SetMute(target);
            return target;
        }

        public void SetMute(bool mute)
        {
            try
            {
                var captureDevices = _deviceEnumerator.EnumerateAudioEndPoints(DataFlow.Capture, DeviceState.Active);
                foreach (var device in captureDevices)
                {
                    using (device)
                    try
                    {
                        device.AudioEndpointVolume.Mute = mute;
                    }
                    catch
                    {
                        // Some virtual or locked devices may reject volume changes
                    }
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[GlobalAudioMuter] Error muting devices: {ex.Message}");
            }

            MuteStateChanged?.Invoke(mute);
        }

        public void Dispose()
        {
            _deviceEnumerator.Dispose();
        }
    }
}
