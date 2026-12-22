using System;

namespace FCZBroadcaster.Models
{
    public enum AppLogLevel { Info, Success, Warning, Error }

    public sealed class LogEntry
    {
        public DateTime Timestamp { get; init; } = DateTime.Now;
        public AppLogLevel Level { get; init; }
        public string Category { get; init; } = "App";
        public string Message { get; init; } = string.Empty;

        public string TimeText => Timestamp.ToString("HH:mm:ss");
        public string LevelText => Level.ToString().ToUpperInvariant();

        public override string ToString() =>
            $"{Timestamp:yyyy-MM-dd HH:mm:ss.fff} [{Level,-7}] [{Category}] {Message}";
    }
}
