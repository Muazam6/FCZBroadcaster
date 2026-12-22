using System;
using System.Text.Json.Serialization;
using System.Windows.Media;

namespace FCZBroadcaster.Models
{
    public class MediaFile
    {
        public Guid Id { get; set; }
        public string FilePath { get; set; } = string.Empty;
        public string FileName { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public string Artist { get; set; } = string.Empty;
        public string Album { get; set; } = string.Empty;
        public string Genre { get; set; } = string.Empty;
        public int Year { get; set; }
        public TimeSpan Duration { get; set; }
        public long FileSize { get; set; }
        public int Bitrate { get; set; }
        public int SampleRate { get; set; }
        public int Channels { get; set; }
        public string Format { get; set; } = string.Empty;
        public DateTime AddedAt { get; set; }
        public DateTime? LastPlayedAt { get; set; }
        public int PlayCount { get; set; }

        [JsonIgnore]
        public ImageSource? AlbumArt { get; set; }

        public MediaFile()
        {
            Id = Guid.NewGuid();
            AddedAt = DateTime.Now;
        }

        public string DisplayName => !string.IsNullOrEmpty(Title) && !string.IsNullOrEmpty(Artist)
            ? $"{Artist} - {Title}"
            : FileName;
    }
}

