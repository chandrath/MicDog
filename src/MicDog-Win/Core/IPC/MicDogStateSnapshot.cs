namespace MicDog.Core.IPC
{
    public class MicDogStateSnapshot
    {
        public bool IsInUse { get; set; }
        public bool IsMuted { get; set; }
        public int MicCount { get; set; }
        public string ActiveApp { get; set; } = string.Empty;
        public string MicrophoneDevice { get; set; } = string.Empty;
        public string ProtectionMode { get; set; } = "Normal";
    }
}
