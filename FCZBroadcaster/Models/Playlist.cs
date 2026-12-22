using System;
using System.Collections.ObjectModel;

namespace FCZBroadcaster.Models
{
    public enum PlaylistMode
    {
        Sequential,
        Shuffle,
        RepeatOne,
        RepeatAll
    }

    public class Playlist
    {
        public Guid Id { get; set; }
        public string Name { get; set; } = string.Empty;
        public ObservableCollection<PlaylistItem> Items { get; set; }
        public PlaylistMode Mode { get; set; }
        public bool CrossfadeEnabled { get; set; }
        public int CrossfadeDuration { get; set; } = 5; // seconds
        public DateTime CreatedAt { get; set; }
        public DateTime? ModifiedAt { get; set; }
        public bool IsActive { get; set; }

        public Playlist()
        {
            Id = Guid.NewGuid();
            Items = new ObservableCollection<PlaylistItem>();
            CreatedAt = DateTime.Now;
            Mode = PlaylistMode.Sequential;
        }

        public int TotalItems => Items.Count;
        public TimeSpan TotalDuration
        {
            get
            {
                TimeSpan total = TimeSpan.Zero;
                foreach (var item in Items)
                {
                    if (item.MediaFile != null)
                        total += item.MediaFile.Duration;
                }
                return total;
            }
        }
    }

    public class PlaylistItem
    {
        public Guid Id { get; set; }
        public Guid PlaylistId { get; set; }
        public Guid MediaFileId { get; set; }
        public MediaFile? MediaFile { get; set; }
        public int Position { get; set; }
        public bool IsPlaying { get; set; }
        public DateTime AddedAt { get; set; }

        public PlaylistItem()
        {
            Id = Guid.NewGuid();
            AddedAt = DateTime.Now;
        }
    }
}

