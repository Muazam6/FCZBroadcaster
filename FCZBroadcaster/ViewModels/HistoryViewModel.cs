using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FCZBroadcaster.Models;
using FCZBroadcaster.Services.HistoryService;
using FCZBroadcaster.Services.PlaylistService;

namespace FCZBroadcaster.ViewModels
{
    public partial class HistoryViewModel : ObservableObject
    {
        private readonly IHistoryService _historyService;
        private readonly IPlaylistService _playlistService;
        
        [ObservableProperty]
        private ObservableCollection<PlayHistory> _historyItems = new();
        
        [ObservableProperty]
        private string _searchText = string.Empty;
        
        [ObservableProperty]
        private PlayHistory? _selectedHistoryItem;
        
        [ObservableProperty]
        private int _totalItems;
        
        public HistoryViewModel(IHistoryService historyService, IPlaylistService playlistService)
        {
            _historyService = historyService;
            _playlistService = playlistService;
            
            // Subscribe to history updates
            _historyService.HistoryItemAdded += OnHistoryItemAdded;
            
            // Load initial history
            LoadHistory();
        }
        
        partial void OnSearchTextChanged(string value)
        {
            PerformSearch();
        }
        
        private void OnHistoryItemAdded(object? sender, PlayHistory e)
        {
            System.Windows.Application.Current?.Dispatcher.Invoke(() =>
            {
                if (string.IsNullOrWhiteSpace(SearchText) ||
                    (e.Title?.Contains(SearchText, StringComparison.OrdinalIgnoreCase) ?? false) ||
                    (e.Artist?.Contains(SearchText, StringComparison.OrdinalIgnoreCase) ?? false))
                {
                    HistoryItems.Insert(0, e);
                }
                TotalItems = _historyService.GetAllHistory().Count;
            });
        }
        
        private void LoadHistory()
        {
            var history = _historyService.GetAllHistory();
            HistoryItems = new ObservableCollection<PlayHistory>(history);
            TotalItems = HistoryItems.Count;
        }
        
        private void PerformSearch()
        {
            var results = _historyService.SearchHistory(SearchText);
            HistoryItems = new ObservableCollection<PlayHistory>(results);
            TotalItems = HistoryItems.Count;
        }
        
        [RelayCommand]
        private void ClearSearch()
        {
            SearchText = string.Empty;
            LoadHistory();
        }
        
        [RelayCommand]
        private void ClearHistory()
        {
            var result = System.Windows.MessageBox.Show(
                "Are you sure you want to clear all play history?",
                "Clear History",
                System.Windows.MessageBoxButton.YesNo,
                System.Windows.MessageBoxImage.Question);
            
            if (result == System.Windows.MessageBoxResult.Yes)
            {
                _historyService.ClearHistory();
                HistoryItems.Clear();
                TotalItems = 0;
            }
        }
        
        [RelayCommand]
        private async void AddToPlaylist(PlayHistory? historyItem)
        {
            if (historyItem == null) return;
            
            // Check if file still exists
            if (!System.IO.File.Exists(historyItem.FilePath))
            {
                System.Windows.MessageBox.Show(
                    $"File not found: {historyItem.FilePath}",
                    "File Not Found",
                    System.Windows.MessageBoxButton.OK,
                    System.Windows.MessageBoxImage.Warning);
                return;
            }
            
            // Add to current playlist
            if (_playlistService.CurrentPlaylist != null)
            {
                var success = await _playlistService.AddMediaFileAsync(_playlistService.CurrentPlaylist.Id, historyItem.FilePath);
                
                if (success)
                {
                    System.Windows.MessageBox.Show(
                        $"Added '{historyItem.DisplayText}' to playlist",
                        "Added to Playlist",
                        System.Windows.MessageBoxButton.OK,
                        System.Windows.MessageBoxImage.Information);
                }
                else
                {
                    System.Windows.MessageBox.Show(
                        $"Failed to add '{historyItem.DisplayText}' to playlist",
                        "Error",
                        System.Windows.MessageBoxButton.OK,
                        System.Windows.MessageBoxImage.Error);
                }
            }
            else
            {
                System.Windows.MessageBox.Show(
                    "No active playlist. Please create a playlist first.",
                    "No Playlist",
                    System.Windows.MessageBoxButton.OK,
                    System.Windows.MessageBoxImage.Warning);
            }
        }
        
        public void Dispose()
        {
            _historyService.HistoryItemAdded -= OnHistoryItemAdded;
        }
    }
}
