using System.Collections.ObjectModel;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FCZBroadcaster.Models;
using FCZBroadcaster.Services.StreamingService;
using FCZBroadcaster.Views;

namespace FCZBroadcaster.ViewModels
{
    public partial class StreamViewModel : ObservableObject
    {
        private readonly IStreamingService _streamingService;

        [ObservableProperty]
        private ObservableCollection<StreamServer> _streamServers;

        [ObservableProperty]
        private StreamServer? _selectedServer;

        public StreamViewModel(IStreamingService streamingService)
        {
            _streamingService = streamingService;
            _streamServers = new ObservableCollection<StreamServer>();

            _streamingService.StreamStatusChanged += OnStreamStatusChanged;
        }

        [RelayCommand]
        private async Task ConnectServer(StreamServer server)
        {
            await _streamingService.ConnectAsync(server);
        }

        [RelayCommand]
        private async Task DisconnectServer(StreamServer server)
        {
            await _streamingService.DisconnectAsync(server.Id);
        }

        [RelayCommand]
        private void AddServer()
        {
            var dialog = new StreamServerDialog();
            if (dialog.ShowDialog() == true)
            {
                StreamServers.Add(dialog.StreamServer);
            }
        }

        [RelayCommand]
        private void EditServer(StreamServer server)
        {
            if (server == null) return;

            var dialog = new StreamServerDialog(server);
            if (dialog.ShowDialog() == true)
            {
                // Server object is updated in place
                // Trigger UI update
                var index = StreamServers.IndexOf(server);
                if (index >= 0)
                {
                    StreamServers.RemoveAt(index);
                    StreamServers.Insert(index, server);
                }
            }
        }

        [RelayCommand]
        private void RemoveServer(StreamServer server)
        {
            StreamServers.Remove(server);
        }

        private void OnStreamStatusChanged(object? sender, StreamServer server)
        {
            // Update UI when stream status changes
        }
    }
}

