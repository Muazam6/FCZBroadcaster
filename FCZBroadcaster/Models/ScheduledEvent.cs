using System;

namespace FCZBroadcaster.Models
{
    public enum EventType
    {
        StartStream,
        StopStream,
        StartRecording,
        StopRecording,
        PlayPlaylist,
        UpdateMetadata,
        Custom
    }

    public enum EventRepeat
    {
        Once,
        Daily,
        Weekly,
        Monthly
    }

    public class ScheduledEvent
    {
        public Guid Id { get; set; }
        public string Name { get; set; } = string.Empty;
        public EventType Type { get; set; }
        public DateTime ScheduledTime { get; set; }
        public EventRepeat RepeatMode { get; set; }
        public bool IsEnabled { get; set; }
        public string? Parameters { get; set; }
        public DateTime? LastExecuted { get; set; }
        public DateTime? NextExecution { get; set; }
        public DateTime CreatedAt { get; set; }

        public ScheduledEvent()
        {
            Id = Guid.NewGuid();
            CreatedAt = DateTime.Now;
            IsEnabled = true;
        }

        public DateTime CalculateNextExecution()
        {
            if (RepeatMode == EventRepeat.Once)
            {
                return ScheduledTime;
            }

            var now = DateTime.Now;
            var next = ScheduledTime;

            while (next <= now)
            {
                next = RepeatMode switch
                {
                    EventRepeat.Daily => next.AddDays(1),
                    EventRepeat.Weekly => next.AddDays(7),
                    EventRepeat.Monthly => next.AddMonths(1),
                    _ => next
                };
            }

            return next;
        }
    }
}

