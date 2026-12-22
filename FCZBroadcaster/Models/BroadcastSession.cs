using System;
using System.Text.Json.Serialization;

namespace FCZBroadcaster.Models
{
    /// <summary>One "Go Live" → "End broadcast" session, kept for the session history.</summary>
    public class BroadcastSession
    {
        public Guid Id { get; set; } = Guid.NewGuid();
        public DateTime StartedAt { get; set; }
        public DateTime? EndedAt { get; set; }
        public string ProfileName { get; set; } = string.Empty;
        public string Servers { get; set; } = string.Empty;
        public int Bitrate { get; set; }
        public int SampleRate { get; set; }
        public int Channels { get; set; } = 2;
        public long BytesSent { get; set; }
        public int Reconnects { get; set; }
        public string EndReason { get; set; } = string.Empty;
        public bool WasRecorded { get; set; }

        [JsonIgnore] public TimeSpan Duration => (EndedAt ?? DateTime.Now) - StartedAt;
        [JsonIgnore] public string DurationText => Duration.ToString(@"hh\:mm\:ss");
        [JsonIgnore] public string StartedText => StartedAt.ToString("yyyy-MM-dd HH:mm");
        [JsonIgnore] public string DataText => Helpers.StreamHelpers.FormatFileSize(BytesSent);
        [JsonIgnore] public string FormatText => $"MP3 {Bitrate} kbps · {SampleRate / 1000.0:0.#} kHz · {(Channels == 1 ? "Mono" : "Stereo")}";
    }
}
