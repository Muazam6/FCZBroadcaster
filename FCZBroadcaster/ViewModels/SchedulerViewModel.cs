using System;
using System.Collections.ObjectModel;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FCZBroadcaster.Models;
using FCZBroadcaster.Services.SchedulerService;

namespace FCZBroadcaster.ViewModels
{
    public partial class SchedulerViewModel : ObservableObject
    {
        private readonly ISchedulerService _schedulerService;

        [ObservableProperty]
        private ObservableCollection<ScheduledEvent> _scheduledEvents;

        [ObservableProperty]
        private ScheduledEvent? _selectedEvent;

        [ObservableProperty]
        private bool _isSchedulerRunning;

        public SchedulerViewModel(ISchedulerService schedulerService)
        {
            _schedulerService = schedulerService;
            _scheduledEvents = new ObservableCollection<ScheduledEvent>();

            _schedulerService.EventTriggered += OnEventTriggered;
            LoadEvents();
        }

        [RelayCommand]
        private async Task StartScheduler()
        {
            await _schedulerService.StartSchedulerAsync();
            IsSchedulerRunning = true;
        }

        [RelayCommand]
        private async Task StopScheduler()
        {
            await _schedulerService.StopSchedulerAsync();
            IsSchedulerRunning = false;
        }

        [RelayCommand]
        private void AddEvent()
        {
            var newEvent = new ScheduledEvent
            {
                Name = "New Event",
                Type = EventType.StartStream,
                ScheduledTime = DateTime.Now.AddHours(1),
                RepeatMode = EventRepeat.Once
            };

            ScheduledEvents.Add(newEvent);
            _schedulerService.AddEventAsync(newEvent);
        }

        [RelayCommand]
        private async Task RemoveEvent(ScheduledEvent scheduledEvent)
        {
            ScheduledEvents.Remove(scheduledEvent);
            await _schedulerService.RemoveEventAsync(scheduledEvent.Id);
        }

        [RelayCommand]
        private async Task UpdateEvent(ScheduledEvent scheduledEvent)
        {
            await _schedulerService.UpdateEventAsync(scheduledEvent);
        }

        private void OnEventTriggered(object? sender, ScheduledEvent scheduledEvent)
        {
            // Handle triggered event
            // This would call the appropriate service based on EventType
        }

        private async void LoadEvents()
        {
            var events = await _schedulerService.GetAllEventsAsync();
            ScheduledEvents.Clear();
            
            foreach (var evt in events)
            {
                ScheduledEvents.Add(evt);
            }
        }
    }
}

