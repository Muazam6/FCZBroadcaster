using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using FCZBroadcaster.Models;

namespace FCZBroadcaster.Services.SchedulerService
{
    public interface ISchedulerService
    {
        event EventHandler<ScheduledEvent>? EventTriggered;
        
        Task AddEventAsync(ScheduledEvent scheduledEvent);
        Task RemoveEventAsync(Guid eventId);
        Task UpdateEventAsync(ScheduledEvent scheduledEvent);
        Task<IEnumerable<ScheduledEvent>> GetAllEventsAsync();
        Task<IEnumerable<ScheduledEvent>> GetUpcomingEventsAsync();
        Task StartSchedulerAsync();
        Task StopSchedulerAsync();
        bool IsRunning { get; }
    }
}

