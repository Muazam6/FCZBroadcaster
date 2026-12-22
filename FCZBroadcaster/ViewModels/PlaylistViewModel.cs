using System;
using System.Collections.ObjectModel;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FCZBroadcaster.Models;
using FCZBroadcaster.Services.PlaylistService;
using FCZBroadcaster.Services.DeckService;

namespace FCZBroadcaster.ViewModels
{
    public partial class PlaylistViewModel : ObservableObject
    {
        private readonly IPlaylistService _playlistService;
        private readonly IDualDeckService _dualDeckService;
        private readonly System.Threading.SemaphoreSlim _queueSemaphore = new System.Threading.SemaphoreSlim(1, 1);

        [ObservableProperty]
        private Playlist? _currentPlaylist;

        [ObservableProperty]
        private MediaFile? _currentTrack;

        [ObservableProperty]
        private bool _isPlaying;

        private TimeSpan _currentPosition;
        public TimeSpan CurrentPosition
        {
            get => _currentPosition;
            set
            {
                if (SetProperty(ref _currentPosition, value))
                {
                    OnPropertyChanged(nameof(FormattedCurrentPosition));
                    // Trigger seek
                    _playlistService.SeekAsync(value);
                }
            }
        }

        // Separate method for timer updates to avoid triggering Seek
        public void UpdatePositionFromTimer(TimeSpan position)
        {
            _currentPosition = position;
            OnPropertyChanged(nameof(CurrentPosition));
            OnPropertyChanged(nameof(FormattedCurrentPosition));
            OnPropertyChanged(nameof(FormattedRemainingTime));
            OnPropertyChanged(nameof(CurrentPositionSeconds));
        }

        public double CurrentPositionSeconds
        {
            get => CurrentPosition.TotalSeconds;
            set
            {
                if (Math.Abs(CurrentPosition.TotalSeconds - value) > 0.5) // Debounce small changes
                {
                    CurrentPosition = TimeSpan.FromSeconds(value);
                    OnPropertyChanged(nameof(CurrentPositionSeconds));
                }
            }
        }

        [ObservableProperty]
        private PlaylistItem? _selectedTrack;

        public string FormattedCurrentPosition => CurrentPosition.ToString(@"mm\:ss");
        public string FormattedRemainingTime
        {
            get
            {
                if (CurrentTrack == null) return "00:00";
                var remaining = CurrentTrack.Duration - CurrentPosition;
                return remaining.ToString(@"mm\:ss");
            }
        }

        public PlaylistViewModel(IPlaylistService playlistService, IDualDeckService dualDeckService)
        {
            _playlistService = playlistService;
            _dualDeckService = dualDeckService;
            _playlistService.CurrentTrackChanged += OnCurrentTrackChanged;
            _playlistService.PlaybackPositionChanged += OnPlaybackPositionChanged;
            _playlistService.PlaybackStateChanged += OnPlaybackStateChanged;

            InitializePlaylist();
        }

        [RelayCommand]
        private async Task Play()
        {
            if (CurrentPlaylist != null)
            {
                await _playlistService.PlayAsync(CurrentPlaylist.Id);
            }
        }

        [RelayCommand]
        private async Task Pause()
        {
            await _playlistService.PauseAsync();
        }

        [RelayCommand]
        private async Task Stop()
        {
            await _playlistService.StopAsync();
        }

        [RelayCommand]
        private async Task NextTrack()
        {
            await _playlistService.NextTrackAsync();
        }

        [RelayCommand]
        private async Task PreviousTrack()
        {
            await _playlistService.PreviousTrackAsync();
        }

        [RelayCommand]
        internal async Task AddMediaFile(string filePath)
        {
            if (CurrentPlaylist != null)
            {
                await _playlistService.AddMediaFileAsync(CurrentPlaylist.Id, filePath);
            }
        }

        [RelayCommand]
        private async Task AddFiles()
        {
            var openFileDialog = new Microsoft.Win32.OpenFileDialog
            {
                Filter = "Audio Files|*.mp3;*.wav;*.flac;*.ogg;*.m4a;*.aac|All Files|*.*",
                Multiselect = true,
                Title = "Select Audio Files"
            };

            if (openFileDialog.ShowDialog() == true)
            {
                foreach (var fileName in openFileDialog.FileNames)
                {
                    await AddMediaFile(fileName);
                }
            }
        }

        [RelayCommand]
        private async Task RemoveTrack(PlaylistItem? item)
        {
            var trackItem = item ?? SelectedTrack;
            if (CurrentPlaylist != null && trackItem != null)
            {
                await _playlistService.RemoveMediaFileAsync(CurrentPlaylist.Id, trackItem.MediaFileId);
            }
        }

        [RelayCommand]
        private async Task PlaySelectedTrack(PlaylistItem? item)
        {
            var trackItem = item ?? SelectedTrack;
            if (trackItem?.MediaFile != null && CurrentPlaylist != null)
            {
                var trackToPlay = trackItem.MediaFile;
                
                var deck1 = _dualDeckService.Deck1;
                var deck2 = _dualDeckService.Deck2;
                
                IDeckPlayer targetDeck;
                if (!deck1.IsPlaying)
                    targetDeck = deck1;
                else if (!deck2.IsPlaying)
                    targetDeck = deck2;
                else
                    targetDeck = deck1;
                
                await targetDeck.PlayTrackAsync(trackToPlay);
                await _playlistService.RemoveMediaFileAsync(CurrentPlaylist.Id, trackItem.MediaFileId);
            }
        }

        [RelayCommand]
        private void ClearPlaylist()
        {
            if (CurrentPlaylist != null)
            {
                CurrentPlaylist.Items.Clear();
                SelectedTrack = null;
                _playlistService.SavePlaylist();
            }
        }

        /// <summary>
        /// Removes a specific track item from the playlist. Used for drag and drop operations.
        /// </summary>
        public async Task RemoveTrackItem(PlaylistItem item)
        {
            if (CurrentPlaylist != null && item != null)
            {
                // Remove from playlist service - this will handle both removal and saving
                await _playlistService.RemoveMediaFileAsync(CurrentPlaylist.Id, item.MediaFileId);
            }
        }

        /// <summary>
        /// Gets the next track from the playlist queue and removes it.
        /// Returns null if playlist is empty.
        /// </summary>
        public async Task<MediaFile?> GetNextTrackFromQueue(bool shuffle = false)
        {
            System.Diagnostics.Debug.WriteLine($"[{System.DateTime.Now:HH:mm:ss.fff}] GetNextTrackFromQueue: Waiting for semaphore...");
            await _queueSemaphore.WaitAsync();
            System.Diagnostics.Debug.WriteLine($"[{System.DateTime.Now:HH:mm:ss.fff}] GetNextTrackFromQueue: Semaphore acquired");
            
            try
            {
                if (CurrentPlaylist != null && CurrentPlaylist.Items.Count > 0)
                {
                    int index = shuffle
                        ? Random.Shared.Next(CurrentPlaylist.Items.Count)
                        : 0;
                    var nextItem = CurrentPlaylist.Items[index];
                    var nextTrack = nextItem.MediaFile;
                    
                    if (nextTrack != null)
                    {
                        System.Diagnostics.Debug.WriteLine($"[{System.DateTime.Now:HH:mm:ss.fff}] Queue: Dequeuing '{nextTrack.Title}' (shuffle={shuffle}). Total before removal: {CurrentPlaylist.Items.Count}");
                        
                        await RemoveTrackItem(nextItem);
                        
                        System.Diagnostics.Debug.WriteLine($"[{System.DateTime.Now:HH:mm:ss.fff}] Queue: Removed '{nextTrack.Title}'. Remaining: {CurrentPlaylist.Items.Count}");
                        return nextTrack;
                    }
                }
                
                System.Diagnostics.Debug.WriteLine($"[{System.DateTime.Now:HH:mm:ss.fff}] Queue: Empty, no tracks to dequeue");
                return null;
            }
            finally
            {
                _queueSemaphore.Release();
                System.Diagnostics.Debug.WriteLine($"[{System.DateTime.Now:HH:mm:ss.fff}] GetNextTrackFromQueue: Semaphore released");
            }
        }

        /// <summary>
        /// Reorders a playlist item to a new position in the queue.
        /// </summary>
        public void ReorderPlaylistItem(PlaylistItem item, int newIndex)
        {
            if (CurrentPlaylist != null && item != null)
            {
                var oldIndex = CurrentPlaylist.Items.IndexOf(item);
                if (oldIndex >= 0 && oldIndex != newIndex && newIndex >= 0 && newIndex < CurrentPlaylist.Items.Count)
                {
                    // Remove from old position
                    CurrentPlaylist.Items.RemoveAt(oldIndex);
                    
                    // Insert at new position
                    CurrentPlaylist.Items.Insert(newIndex, item);
                    
                    // Update all position values
                    for (int i = 0; i < CurrentPlaylist.Items.Count; i++)
                    {
                        CurrentPlaylist.Items[i].Position = i;
                    }
                    
                    // Save the reordered playlist
                    _playlistService.SavePlaylist();
                }
            }
        }

        private void OnCurrentTrackChanged(object? sender, MediaFile mediaFile)
        {
            CurrentTrack = mediaFile;
            OnPropertyChanged(nameof(FormattedRemainingTime));
        }

        private void OnPlaybackPositionChanged(object? sender, TimeSpan position)
        {
            UpdatePositionFromTimer(position);
        }

        [RelayCommand]
        private async Task Seek(double seconds)
        {
            if (CurrentTrack != null)
            {
                var position = TimeSpan.FromSeconds(seconds);
                await _playlistService.SeekAsync(position);
            }
        }

        private void OnPlaybackStateChanged(object? sender, PlaylistPlaybackState state)
        {
            IsPlaying = state == PlaylistPlaybackState.Playing;
        }

        private async void InitializePlaylist()
        {
            CurrentPlaylist = await _playlistService.CreatePlaylistAsync("Default Playlist");
        }
    }
}

