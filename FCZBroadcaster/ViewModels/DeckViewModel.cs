using System;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FCZBroadcaster.Models;
using FCZBroadcaster.Services.DeckService;
using FCZBroadcaster.Services.HistoryService;

namespace FCZBroadcaster.ViewModels
{
    public partial class DeckViewModel : ObservableObject
    {
        private readonly IDeckPlayer _deckPlayer;
        private readonly IHistoryService _historyService;
        private readonly string _deckName;
        private bool _suppressStopHistory;
        private bool _hadActivePlayback;
        private bool _isRepeatRestarting;

        public bool IsRepeatRestarting => _isRepeatRestarting;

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
                    OnPropertyChanged(nameof(FormattedRemainingTime));
                    OnPropertyChanged(nameof(CurrentPositionSeconds));
                }
            }
        }

        public void UpdatePositionFromTimer(TimeSpan position)
        {
            // Updates the display only (never seeks). It must NOT touch _isSeeking: doing so from the
            // timer thread used to cancel the seek guard and let two seeks run at once (deck freeze).
            _currentPosition = position;
            OnPropertyChanged(nameof(CurrentPosition));
            OnPropertyChanged(nameof(FormattedCurrentPosition));
            OnPropertyChanged(nameof(FormattedRemainingTime));
            OnPropertyChanged(nameof(CurrentPositionSeconds));
        }

        private bool _isSeeking;
        private double? _pendingSeekSeconds;

        public double CurrentPositionSeconds
        {
            get => CurrentPosition.TotalSeconds;
            set => _ = SeekFromUiAsync(value);
        }

        /// <summary>Duration used by waveform/timer — kept in sync with the actual decoder length.</summary>
        public double DurationSeconds =>
            CurrentTrack != null && CurrentTrack.Duration.TotalSeconds > 0.01
                ? CurrentTrack.Duration.TotalSeconds
                : 0;

        private async Task SeekFromUiAsync(double seconds)
        {
            if (CurrentTrack == null || double.IsNaN(seconds) || double.IsInfinity(seconds))
                return;

            seconds = Math.Clamp(seconds, 0, Math.Max(0, DurationSeconds));

            // Coalesce rapid seeks (drag was already reduced to mouse-up; still guard races)
            if (_isSeeking)
            {
                _pendingSeekSeconds = seconds;
                return;
            }

            if (Math.Abs(CurrentPosition.TotalSeconds - seconds) < 0.05)
                return;

            _isSeeking = true;
            try
            {
                do
                {
                    var target = _pendingSeekSeconds ?? seconds;
                    _pendingSeekSeconds = null;

                    UpdatePositionFromTimer(TimeSpan.FromSeconds(target));
                    await _deckPlayer.SeekAsync(TimeSpan.FromSeconds(target));
                    seconds = target;
                }
                while (_pendingSeekSeconds.HasValue);
            }
            finally
            {
                _isSeeking = false;
            }
        }

        [ObservableProperty]
        private float _volume = 1.0f;

        /// <summary>When on, this deck replays the current track when it ends.</summary>
        [ObservableProperty]
        private bool _isRepeatEnabled;

        /// <summary>When on, auto-DJ picks a random track from the queue for this deck.</summary>
        [ObservableProperty]
        private bool _isShuffleEnabled;

        /// <summary>When on, this deck is silent on your speakers but still goes to the stream.</summary>
        [ObservableProperty]
        private bool _isLocalMuted;

        partial void OnIsLocalMutedChanged(bool value) => _deckPlayer.LocalMuted = value;

        // Repeat is done gaplessly inside the player (no stop → restart gap)
        partial void OnIsRepeatEnabledChanged(bool value) => _deckPlayer.LoopEnabled = value;

        public string DeckName => _deckName;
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

        public DeckViewModel(IDeckPlayer deckPlayer, string deckName, IHistoryService historyService)
        {
            _deckPlayer = deckPlayer;
            _deckName = deckName;
            _historyService = historyService;
            
            _deckPlayer.CurrentTrackChanged += HandlePlayerCurrentTrackChanged;
            _deckPlayer.PlaybackPositionChanged += OnPlaybackPositionChanged;
            _deckPlayer.PlaybackStateChanged += OnPlaybackStateChanged;
            _deckPlayer.TrackLooped += OnTrackLooped;

            // Sync UI slider to player (OnVolumeChanged only runs when slider moves)
            _deckPlayer.SetVolume(Math.Clamp(Volume, 0.0f, 1.0f));
        }

        private void SyncVolumeToPlayer()
        {
            _deckPlayer.SetVolume(Math.Clamp(Volume, 0.0f, 1.0f));
        }

        /// <summary>Supplies the next queued song when Play is pressed on an empty deck.</summary>
        public Func<Task<MediaFile?>>? EmptyDeckTrackProvider { get; set; }

        [RelayCommand]
        private async Task Play()
        {
            // Empty deck: take the next song from the queue automatically
            if (CurrentTrack == null && EmptyDeckTrackProvider != null)
            {
                var next = await EmptyDeckTrackProvider();
                if (next != null)
                    await LoadTrack(next);
            }

            if (CurrentTrack != null)
            {
                SyncVolumeToPlayer();
                await _deckPlayer.PlayTrackAsync(CurrentTrack);
            }
        }

        [RelayCommand]
        private async Task Pause()
        {
            await _deckPlayer.PauseAsync();
        }

        [RelayCommand]
        private async Task Stop()
        {
            await _deckPlayer.StopAsync();
        }

        [RelayCommand]
        private async Task Seek(double seconds)
        {
            if (CurrentTrack != null)
            {
                var position = TimeSpan.FromSeconds(seconds);
                await _deckPlayer.SeekAsync(position);
            }
        }

        /// <summary>Restart the current track from the beginning (used by per-deck repeat).</summary>
        public async Task ReplayCurrentTrackAsync()
        {
            if (CurrentTrack == null) return;

            _isRepeatRestarting = true;
            SyncVolumeToPlayer();
            try
            {
                await _deckPlayer.RestartCurrentTrackAsync();
            }
            finally
            {
                _isRepeatRestarting = false;
            }
        }

        public async Task LoadTrack(MediaFile mediaFile)
        {
            if (_isRepeatRestarting)
                return;

            var previous = CurrentTrack;
            if (IsPlaying && previous != null && mediaFile != null &&
                !string.Equals(previous.FilePath, mediaFile.FilePath, StringComparison.OrdinalIgnoreCase))
            {
                _historyService.AddToHistory(previous, _deckName);
            }

            _suppressStopHistory = true;
            CurrentTrack = mediaFile;
            SyncVolumeToPlayer();
            try
            {
                await _deckPlayer.LoadTrackAsync(mediaFile);
            }
            finally
            {
                _suppressStopHistory = false;
                // Force duration/timer bindings to refresh after decoder sets real length
                OnPropertyChanged(nameof(CurrentTrack));
                OnPropertyChanged(nameof(DurationSeconds));
                OnPropertyChanged(nameof(FormattedRemainingTime));
            }
        }

        partial void OnVolumeChanged(float value)
        {
            // Ensure volume is clamped and applied only to this specific deck player instance
            // This prevents any cross-deck volume interference
            float clampedVolume = Math.Clamp(value, 0.0f, 1.0f);
            
            // Apply volume directly to this deck's player - each deck has its own independent player instance
            _deckPlayer.SetVolume(clampedVolume);
            
            // Debug output to verify independence (can be removed in production)
            System.Diagnostics.Debug.WriteLine($"{_deckName} volume changed to: {clampedVolume}");
        }

        private void HandlePlayerCurrentTrackChanged(object? sender, MediaFile mediaFile)
        {
            CurrentTrack = mediaFile;
            OnPropertyChanged(nameof(FormattedRemainingTime));
            OnPropertyChanged(nameof(DurationSeconds));
        }

        private void OnPlaybackPositionChanged(object? sender, TimeSpan position)
        {
            // Raised from the player's timer thread: update the screen on the UI thread.
            var dispatcher = System.Windows.Application.Current?.Dispatcher;
            if (dispatcher != null && !dispatcher.CheckAccess())
            {
                dispatcher.BeginInvoke(new Action(() => { if (!_isSeeking) UpdatePositionFromTimer(position); }),
                    System.Windows.Threading.DispatcherPriority.Background);
                return;
            }
            if (!_isSeeking)
                UpdatePositionFromTimer(position);
        }

        private void OnTrackLooped(object? sender, EventArgs e)
        {
            // Each repeat counts as a play in the history
            if (CurrentTrack != null)
                _historyService.AddToHistory(CurrentTrack, _deckName);
            UpdatePositionFromTimer(TimeSpan.Zero);
        }

        partial void OnCurrentTrackChanged(MediaFile? value)
        {
            OnPropertyChanged(nameof(DurationSeconds));
            OnPropertyChanged(nameof(FormattedRemainingTime));
        }

        private bool _isPaused;
        /// <summary>True while the deck is paused (Play resumes from the same point).</summary>
        public bool IsPaused
        {
            get => _isPaused;
            private set => SetProperty(ref _isPaused, value);
        }

        private void OnPlaybackStateChanged(object? sender, DeckPlaybackState state)
        {
            if (state == DeckPlaybackState.Playing)
                _hadActivePlayback = true;

            IsPlaying = state == DeckPlaybackState.Playing;
            IsPaused = state == DeckPlaybackState.Paused;

            if (state == DeckPlaybackState.Stopped && !_suppressStopHistory && CurrentTrack != null && _hadActivePlayback)
            {
                _historyService.AddToHistory(CurrentTrack, _deckName);
                _hadActivePlayback = false;
            }
        }
    }
}

