using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using FCZBroadcaster.Models;

namespace FCZBroadcaster.Services.SchedulerService
{
    public class SchedulerService : ISchedulerService, IDisposable
    {
        private readonly List<ScheduledEvent> _events;
        private CancellationTokenSource? _cancellationTokenSource;
        private Task? _schedulerTask;

        public event EventHandler<ScheduledEvent>? EventTriggered;

        public bool IsRunning { get; private set; }

        public SchedulerService()
        {
            _events = new List<ScheduledEvent>();
        }

        public Task AddEventAsync(ScheduledEvent scheduledEvent)
        {
            scheduledEvent.NextExecution = scheduledEvent.CalculateNextExecution();
            _events.Add(scheduledEvent);
            return Task.CompletedTask;
        }

        public Task RemoveEventAsync(Guid eventId)
        {
            var eventToRemove = _events.FirstOrDefault(e => e.Id == eventId);
            if (eventToRemove != null)
            {
                _events.Remove(eventToRemove);
            }
            return Task.CompletedTask;
        }

        public Task UpdateEventAsync(ScheduledEvent scheduledEvent)
        {
            var existingEvent = _events.FirstOrDefault(e => e.Id == scheduledEvent.Id);
            if (existingEvent != null)
            {
                _events.Remove(existingEvent);
                scheduledEvent.NextExecution = scheduledEvent.CalculateNextExecution();
                _events.Add(scheduledEvent);
            }
            return Task.CompletedTask;
        }

        public Task<IEnumerable<ScheduledEvent>> GetAllEventsAsync()
        {
            return Task.FromResult<IEnumerable<ScheduledEvent>>(_events.ToList());
        }

        public Task<IEnumerable<ScheduledEvent>> GetUpcomingEventsAsync()
        {
            var upcoming = _events
                .Where(e => e.IsEnabled && e.NextExecution.HasValue && e.NextExecution.Value > DateTime.Now)
                .OrderBy(e => e.NextExecution)
                .Take(10);
            
            return Task.FromResult<IEnumerable<ScheduledEvent>>(upcoming.ToList());
        }

        public Task StartSchedulerAsync()
        {
            if (IsRunning)
                return Task.CompletedTask;

            _cancellationTokenSource = new CancellationTokenSource();
            _schedulerTask = Task.Run(() => SchedulerLoop(_cancellationTokenSource.Token));
            IsRunning = true;

            return Task.CompletedTask;
        }

        public async Task StopSchedulerAsync()
        {
            if (!IsRunning)
                return;

            _cancellationTokenSource?.Cancel();
            
            if (_schedulerTask != null)
            {
                await _schedulerTask;
            }

            IsRunning = false;
        }

        private async Task SchedulerLoop(CancellationToken cancellationToken)
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                try
                {
                    var now = DateTime.Now;
                    
                    // Check for events that need to be triggered
                    var eventsToTrigger = _events
                        .Where(e => e.IsEnabled && 
                               e.NextExecution.HasValue && 
                               e.NextExecution.Value <= now)
                        .ToList();

                    foreach (var scheduledEvent in eventsToTrigger)
                    {
                        // Trigger the event
                        EventTriggered?.Invoke(this, scheduledEvent);

                        // Update last executed
                        scheduledEvent.LastExecuted = now;

                        // Calculate next execution
                        if (scheduledEvent.RepeatMode != EventRepeat.Once)
                        {
                            scheduledEvent.NextExecution = scheduledEvent.CalculateNextExecution();
                        }
                        else
                        {
                            // Disable one-time events after execution
                            scheduledEvent.IsEnabled = false;
                        }
                    }

                    // Sleep for 1 second before checking again
                    await Task.Delay(1000, cancellationToken);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (Exception)
                {
                    // Log error and continue
                    await Task.Delay(1000, cancellationToken);
                }
            }
        }

        public void Dispose()
        {
            // Use timeout protection to avoid hanging
            try
            {
                var stopTask = StopSchedulerAsync();
                if (!stopTask.Wait(TimeSpan.FromSeconds(3)))
                {
                    // Timeout - log but continue cleanup
                    System.Diagnostics.Debug.WriteLine("StopSchedulerAsync timeout during dispose");
                }
            }
            catch (Exception ex)
            {
                // Log but don't throw - we're disposing
                System.Diagnostics.Debug.WriteLine($"Error stopping scheduler: {ex.Message}");
            }
            finally
            {
                _cancellationTokenSource?.Dispose();
            }
        }
    }
}

