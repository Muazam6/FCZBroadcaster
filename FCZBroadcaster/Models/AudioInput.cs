using System;

namespace FCZBroadcaster.Models
{
    public enum AudioInputType
    {
        Microphone,
        LineIn,
        SystemAudio,
        AudioFile,
        VirtualDevice
    }

    public class AudioInput
    {
        public Guid Id { get; set; }
        public string Name { get; set; } = string.Empty;
        public AudioInputType InputType { get; set; }
        public int DeviceIndex { get; set; }
        /// <summary>WASAPI endpoint ID when available (stable across restarts).</summary>
        public string DeviceId { get; set; } = string.Empty;
        public float Volume { get; set; } = 1.0f;
        public bool IsMuted { get; set; }
        public bool IsSolo { get; set; }
        public float PanBalance { get; set; } = 0.0f; // -1.0 (left) to 1.0 (right)
        public bool IsActive { get; set; }
        public DateTime CreatedAt { get; set; }
        public DateTime? LastUsedAt { get; set; }

        public AudioInput()
        {
            Id = Guid.NewGuid();
            CreatedAt = DateTime.Now;
        }
    }
}

