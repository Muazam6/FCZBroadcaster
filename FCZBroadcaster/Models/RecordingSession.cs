using System;

namespace FCZBroadcaster.Models
{
    public enum RecordingStatus
    {
        Stopped,
        Recording,
        Paused
    }

    public class RecordingSession
    {
        public Guid Id { get; set; }
        public string FilePath { get; set; } = string.Empty;
        public string FileName { get; set; } = string.Empty;
        public AudioFormat Format { get; set; }
        public int Bitrate { get; set; } = 96;
        public int SampleRate { get; set; } = 44100;
        public RecordingStatus Status { get; set; }
        public DateTime? StartedAt { get; set; }
        public DateTime? StoppedAt { get; set; }
        public TimeSpan Duration { get; set; }
        public long FileSize { get; set; }
        public bool AutoSplit { get; set; }
        public int AutoSplitDuration { get; set; } = 3600; // seconds (1 hour)
        public long AutoSplitSize { get; set; } = 500 * 1024 * 1024; // 500MB

        public RecordingSession()
        {
            Id = Guid.NewGuid();
            Status = RecordingStatus.Stopped;
            Format = AudioFormat.MP3;
        }

        public TimeSpan CurrentDuration => StartedAt.HasValue 
            ? (Status == RecordingStatus.Recording ? DateTime.Now - StartedAt.Value : Duration)
            : TimeSpan.Zero;
    }
}

