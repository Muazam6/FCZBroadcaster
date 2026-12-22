using System;

namespace FCZBroadcaster.Models
{
    public class PlayHistory
    {
        public Guid Id { get; set; } = Guid.NewGuid();
        public string Title { get; set; } = string.Empty;
        public string Artist { get; set; } = string.Empty;
        public string FilePath { get; set; } = string.Empty;
        public DateTime PlayedAt { get; set; }
        public string DeckName { get; set; } = string.Empty; // "Deck 1" or "Deck 2"
        public TimeSpan Duration { get; set; }
        
        // Display properties
        public string PlayedAtFormatted => PlayedAt.ToString("yyyy-MM-dd HH:mm:ss");
        public string DurationFormatted => Duration.ToString(@"mm\:ss");
        public string DisplayText => $"{Artist} - {Title}";
    }
}
