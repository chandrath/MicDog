using System;
using System.IO;
using System.Media;
using System.Threading.Tasks;

namespace MicDog.Core.AudioFeedback
{
    public static class EarconPlayer
    {
        public static void PlayMuted()
        {
            Task.Run(() =>
            {
                try
                {
                    // Subtle lower frequency earcon: 440 Hz for 80ms
                    PlayTone(440, 80);
                }
                catch
                {
                    SystemSounds.Hand.Play();
                }
            });
        }

        public static void PlayUnmuted()
        {
            Task.Run(() =>
            {
                try
                {
                    // High-pitch dual chime for unmuted: 659 Hz -> 880 Hz
                    PlayTone(659, 60);
                    PlayTone(880, 80);
                }
                catch
                {
                    SystemSounds.Asterisk.Play();
                }
            });
        }

        private static void PlayTone(int frequency, int durationMs)
        {
            try
            {
                Console.Beep(frequency, durationMs);
            }
            catch
            {
                // Fallback on platforms where Console.Beep is unrouted
            }
        }
    }
}
