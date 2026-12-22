using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Collections.Concurrent;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using FCZBroadcaster.Helpers;
using FCZBroadcaster.Models;
using FCZBroadcaster.Services.Configuration;

namespace FCZBroadcaster.Services.PlaylistService
{
    public class PlaylistService : IPlaylistService, IDisposable
    {
        private readonly IConfigurationService _configurationService;
        private Playlist? _currentPlaylist;
        private MediaFile? _currentTrack;
        private AudioFileReader? _audioFileReader;
        private WaveOutEvent? _waveOut;
        private readonly System.Timers.Timer _positionTimer;
        private int _currentTrackIndex = -1;
        private float _volume = 1.0f;
        private readonly object _audioLock = new object();
        private readonly ConcurrentQueue<float> _localQueue = new();
        private readonly ConcurrentQueue<float> _broadcastQueue = new();
        private WaveFormat? _sourceFormat;
        private ISampleProvider? _broadcastResampler;
        private int _lastTargetSampleRate;
        private bool _streamingMode = false; // When true, no local playback, only stream data
        private bool _trackFinishedTriggered = false; // Track if we've already triggered next track for current track

        public event EventHandler<MediaFile>? CurrentTrackChanged;
        public event EventHandler<TimeSpan>? PlaybackPositionChanged;
        public event EventHandler<float[]>? MusicDataAvailable;
        public event EventHandler<PlaylistPlaybackState>? PlaybackStateChanged;
        public event EventHandler<MediaFile>? TrackCompleted;

        public MediaFile? CurrentTrack => _currentTrack;
        public Playlist? CurrentPlaylist => _currentPlaylist;
        public bool IsPlaying => _waveOut?.PlaybackState == NAudio.Wave.PlaybackState.Playing;
        public TimeSpan CurrentPosition => _audioFileReader?.CurrentTime ?? TimeSpan.Zero;

        public PlaylistService(IConfigurationService configurationService)
        {
            _configurationService = configurationService;
            
            // Load playlist from settings
            _currentPlaylist = new Playlist { Name = "Default Playlist" };
            foreach (var file in _configurationService.Settings.PlaylistFiles)
            {
                MediaMetadataHelper.ApplyTagsAndArt(file);
                var item = new PlaylistItem
                {
                    PlaylistId = _currentPlaylist.Id,
                    MediaFileId = file.Id,
                    MediaFile = file,
                    Position = _currentPlaylist.Items.Count
                };
                _currentPlaylist.Items.Add(item);
            }

            _positionTimer = new System.Timers.Timer(500);
            _positionTimer.Elapsed += (s, e) => PlaybackPositionChanged?.Invoke(this, CurrentPosition);
        }

        public Task<Playlist> CreatePlaylistAsync(string name)
        {
            if (_currentPlaylist == null)
            {
                _currentPlaylist = new Playlist { Name = name };
            }
            return Task.FromResult(_currentPlaylist);
        }

        public async Task<bool> AddMediaFileAsync(Guid playlistId, string filePath)
        {
            if (!File.Exists(filePath))
                return false;

            try
            {
                var mediaFile = await LoadMediaFileInfoAsync(filePath);
                
                if (_currentPlaylist?.Id == playlistId)
                {
                    var playlistItem = new PlaylistItem
                    {
                        PlaylistId = playlistId,
                        MediaFileId = mediaFile.Id,
                        MediaFile = mediaFile,
                        Position = _currentPlaylist.Items.Count
                    };
                    
                    _currentPlaylist.Items.Add(playlistItem);
                    SavePlaylistToSettings();
                }

                return true;
            }
            catch
            {
                return false;
            }
        }

        public Task<bool> RemoveMediaFileAsync(Guid playlistId, Guid mediaFileId)
        {
            if (_currentPlaylist?.Id == playlistId)
            {
                var item = _currentPlaylist.Items.FirstOrDefault(i => i.MediaFileId == mediaFileId);
                if (item != null)
                {
                    _currentPlaylist.Items.Remove(item);
                    SavePlaylistToSettings();
                    return Task.FromResult(true);
                }
            }
            return Task.FromResult(false);
        }

        public async Task PlayAsync(Guid playlistId)
        {
            // If paused, resume
            if (_waveOut != null && _waveOut.PlaybackState == NAudio.Wave.PlaybackState.Paused)
            {
                _waveOut.Play();
                _positionTimer.Start();
                PlaybackStateChanged?.Invoke(this, PlaylistPlaybackState.Playing);
                return;
            }

            // Load playlist and start playback
            if (_currentPlaylist?.Items.Any() == true)
            {
                if (_currentTrackIndex < 0) _currentTrackIndex = 0;
                await PlayTrackAtIndexAsync(_currentTrackIndex);
            }
        }

        public Task PauseAsync()
        {
            _waveOut?.Pause();
            _positionTimer.Stop();
            PlaybackStateChanged?.Invoke(this, PlaylistPlaybackState.Paused);
            return Task.CompletedTask;
        }

        public Task StopAsync()
        {
            if (_waveOut == null && _audioFileReader == null && _currentTrack == null)
                return Task.CompletedTask;

            MediaFile? stoppedTrack = _currentTrack;
            lock (_audioLock)
            {
                _waveOut?.Stop();
                _positionTimer.Stop();
                _audioFileReader?.Dispose();
                _audioFileReader = null;
                _currentTrack = null;
                _currentTrackIndex = -1;
                
                // Clear queues
                while (_localQueue.TryDequeue(out _)) ;
                while (_broadcastQueue.TryDequeue(out _)) ;
                _broadcastResampler = null;
            }
            if (stoppedTrack != null)
                TrackCompleted?.Invoke(this, stoppedTrack);
            PlaybackStateChanged?.Invoke(this, PlaylistPlaybackState.Stopped);
            return Task.CompletedTask;
        }

        public async Task NextTrackAsync()
        {
            if (_currentPlaylist?.Items.Any() == true)
            {
                if (_currentTrack != null)
                    TrackCompleted?.Invoke(this, _currentTrack);
                _currentTrackIndex = (_currentTrackIndex + 1) % _currentPlaylist.Items.Count;
                await PlayTrackAtIndexAsync(_currentTrackIndex);
            }
        }

        public async Task PreviousTrackAsync()
        {
            if (_currentPlaylist?.Items.Any() == true)
            {
                if (_currentTrack != null)
                    TrackCompleted?.Invoke(this, _currentTrack);
                _currentTrackIndex--;
                if (_currentTrackIndex < 0)
                    _currentTrackIndex = _currentPlaylist.Items.Count - 1;
                
                await PlayTrackAtIndexAsync(_currentTrackIndex);
            }
        }

        public async Task PlayTrackAsync(PlaylistItem item)
        {
            if (_currentPlaylist != null && item != null)
            {
                int index = _currentPlaylist.Items.IndexOf(item);
                if (index >= 0)
                {
                    // Check if this is the same track that's already playing
                    bool isSameTrack = (_currentTrackIndex == index && _currentTrack != null);
                    
                    if (isSameTrack)
                    {
                        if (_currentTrack != null)
                            TrackCompleted?.Invoke(this, _currentTrack);
                        // Stop current playback completely to restart from beginning
                        lock (_audioLock)
                        {
                            // Stop and dispose WaveOut
                            if (_waveOut != null)
                            {
                                try
                                {
                                    _waveOut.Stop();
                                    _waveOut.Dispose();
                                }
                                catch { /* Silent fail */ }
                                _waveOut = null;
                            }
                            
                            // Dispose audio file reader
                            if (_audioFileReader != null)
                            {
                                _audioFileReader.Dispose();
                                _audioFileReader = null;
                            }
                            
                            // Clear all queues
                            while (_localQueue.TryDequeue(out _)) ;
                            while (_broadcastQueue.TryDequeue(out _)) ;
                            _broadcastResampler = null;
                        }
                    }
                    else if (_currentTrack != null)
                    {
                        TrackCompleted?.Invoke(this, _currentTrack);
                    }
                    
                    _currentTrackIndex = index;
                    await PlayTrackAtIndexAsync(_currentTrackIndex);
                }
            }
        }

        public Task SeekAsync(TimeSpan position)
        {
            if (_audioFileReader != null)
            {
                _audioFileReader.CurrentTime = position;
            }
            return Task.CompletedTask;
        }

        public void SetVolume(float volume)
        {
            _volume = Math.Clamp(volume, 0.0f, 1.0f);
            if (_waveOut != null)
            {
                _waveOut.Volume = _volume;
            }
        }

        public void EnableStreamingMode(bool enable)
        {
            lock (_audioLock)
            {
                _streamingMode = enable;
                
                if (enable)
                {
                    // CRITICAL FIX: Stop local playback to free audio resources for WASAPI Loopback
                    // Must dispose WaveOutEvent REGARDLESS of its state (Playing, Paused, Stopped)
                    // Even a paused/stopped WaveOutEvent holds the audio device and blocks Chrome capture!
                    if (_waveOut != null)
                    {
                        try
                        {
                            _waveOut.Stop(); // Stop if playing
                        }
                        catch { /* Silent fail - may already be stopped */ }
                        
                        _waveOut.PlaybackStopped -= OnPlaybackStopped; // Unsubscribe
                        _waveOut.Dispose(); // ALWAYS dispose to free device
                        _waveOut = null;
                    }
                    // Clear local queue since we're not using it
                    while (_localQueue.TryDequeue(out _)) ;
                }
                else
                {
                    if (_audioFileReader != null && _sourceFormat != null && _waveOut == null)
                    {
                        var localProvider = new QueueSampleProvider(_localQueue, _sourceFormat, () => FillBuffers(4096));
                        var targetSampleRate = _configurationService.Settings.DefaultSampleRate;
                        var resampler = new WdlResamplingSampleProvider(localProvider, targetSampleRate);
                        var stereoResampler = resampler.WaveFormat.Channels == 1 ? resampler.ToStereo() : resampler;
                        
                        _waveOut = new WaveOutEvent
                        {
                            DesiredLatency = _configurationService.Settings.Latency,
                            Volume = _volume
                        };
                        
                        _waveOut.PlaybackStopped += OnPlaybackStopped;
                        _waveOut.Init(stereoResampler);
                        _waveOut.Play();
                    }
                }
            }
        }

        public void SavePlaylist()
        {
            SavePlaylistToSettings();
        }

        private void SavePlaylistToSettings()
        {
            if (_currentPlaylist != null)
            {
                _configurationService.Settings.PlaylistFiles = _currentPlaylist.Items
                    .Select(i => i.MediaFile)
                    .Where(m => m != null)
                    .ToList()!;
                _configurationService.SaveSettings();
            }
        }

        private async Task PlayTrackAtIndexAsync(int index)
        {
            if (_currentPlaylist?.Items.Count > index && index >= 0)
            {
                var item = _currentPlaylist.Items.ElementAt(index);
                if (item.MediaFile != null)
                {
                    _currentTrack = item.MediaFile;
                    
                    lock (_audioLock)
                    {
                        // Reset track finished flag for new track
                        _trackFinishedTriggered = false;
                        
                        // Stop and dispose any existing WaveOut
                        if (_waveOut != null)
                        {
                            try
                            {
                                _waveOut.Stop();
                                _waveOut.Dispose();
                            }
                            catch { /* Silent fail */ }
                            _waveOut = null;
                        }
                        
                        // Dispose any existing audio file reader
                        if (_audioFileReader != null)
                        {
                            _audioFileReader.Dispose();
                            _audioFileReader = null;
                        }

                        // Clear all queues before loading new track
                        while (_localQueue.TryDequeue(out _)) ;
                        while (_broadcastQueue.TryDequeue(out _)) ;
                        _broadcastResampler = null;

                        // Load new track
                        _audioFileReader = new AudioFileReader(_currentTrack.FilePath);
                        _sourceFormat = _audioFileReader.WaveFormat;

                        // CRITICAL FIX: Only create WaveOutEvent if NOT in streaming mode
                        // In streaming mode, we only read audio data for broadcast, no local playback
                        // Creating WaveOutEvent would hold the audio device and block Chrome capture!
                        if (!_streamingMode)
                        {
                            var localProvider = new QueueSampleProvider(_localQueue, _sourceFormat, () => FillBuffers(4096));
                            var targetSampleRate = _configurationService.Settings.DefaultSampleRate;
                            var resampler = new WdlResamplingSampleProvider(localProvider, targetSampleRate);
                            var stereoResampler = resampler.WaveFormat.Channels == 1 ? resampler.ToStereo() : resampler;
                            
                            _waveOut = new WaveOutEvent
                            {
                                DesiredLatency = _configurationService.Settings.Latency,
                                Volume = _volume
                            };
                            
                            _waveOut.PlaybackStopped += OnPlaybackStopped;
                            _waveOut.Init(stereoResampler);
                            _waveOut.Play();
                        }
                        
                        _positionTimer.Start();
                        PlaybackStateChanged?.Invoke(this, PlaylistPlaybackState.Playing);
                    }

                    CurrentTrackChanged?.Invoke(this, _currentTrack);
                }
            }
            await Task.CompletedTask;
        }

        private async Task<MediaFile> LoadMediaFileInfoAsync(string filePath)
        {
            var mediaFile = new MediaFile
            {
                FilePath = filePath,
                FileName = Path.GetFileName(filePath),
                Format = Path.GetExtension(filePath),
                Title = Path.GetFileNameWithoutExtension(filePath)
            };

            try
            {
                using var reader = new AudioFileReader(filePath);
                mediaFile.Duration = reader.TotalTime;
                mediaFile.SampleRate = reader.WaveFormat.SampleRate;
                mediaFile.Channels = reader.WaveFormat.Channels;

                var fileInfo = new FileInfo(filePath);
                mediaFile.FileSize = fileInfo.Length;
            }
            catch
            {
                // If reading fails, use defaults
            }

            await Task.Run(() => MediaMetadataHelper.ApplyTagsAndArt(mediaFile));
            return mediaFile;
        }

        public int GetAudioData(float[] buffer, int offset, int count, int targetSampleRate)
        {
            lock (_audioLock)
            {
                if (_audioFileReader == null || _sourceFormat == null) return 0;
                
                bool isActive = _streamingMode || (_waveOut?.PlaybackState == NAudio.Wave.PlaybackState.Playing);
                if (!isActive) return 0;

                // Check if track has finished in streaming mode
                if (_streamingMode && !_trackFinishedTriggered && _audioFileReader != null)
                {
                    // Check if we've reached the end of the file
                    try
                    {
                        if (_audioFileReader.CurrentTime >= _audioFileReader.TotalTime - TimeSpan.FromMilliseconds(100))
                        {
                            _trackFinishedTriggered = true;
                            // Trigger next track on UI thread (only if application is still running)
                            var app = System.Windows.Application.Current;
                            if (app != null && app.Dispatcher != null && !app.Dispatcher.HasShutdownStarted)
                            {
                                app.Dispatcher.BeginInvoke(new Action(async () =>
                                {
                                    await TriggerNextTrackAsync();
                                }));
                            }
                        }
                    }
                    catch
                    {
                        // Silently handle errors (e.g., during shutdown)
                    }
                }

                // Fill buffers if broadcast queue is low
                if (_broadcastQueue.Count < count)
                {
                    FillBuffers(count * 2);
                }

                if (_broadcastResampler == null || _lastTargetSampleRate != targetSampleRate)
                {
                    _lastTargetSampleRate = targetSampleRate;
                    var broadcastProvider = new QueueSampleProvider(_broadcastQueue, _sourceFormat, () => FillBuffers(4096));
                    var resampler = new WdlResamplingSampleProvider(broadcastProvider, targetSampleRate);
                    _broadcastResampler = resampler.WaveFormat.Channels == 1 ? resampler.ToStereo() : resampler;
                }

                int samplesRead = _broadcastResampler.Read(buffer, offset, count);
                
                // If we couldn't read enough samples and we're in streaming mode, track might be finished
                if (_streamingMode && samplesRead < count && !_trackFinishedTriggered && _broadcastQueue.Count == 0 && _audioFileReader != null)
                {
                    // Double-check if file is at end
                    try
                    {
                        if (_audioFileReader.CurrentTime >= _audioFileReader.TotalTime - TimeSpan.FromMilliseconds(100))
                        {
                            _trackFinishedTriggered = true;
                            var app = System.Windows.Application.Current;
                            if (app != null && app.Dispatcher != null && !app.Dispatcher.HasShutdownStarted)
                            {
                                app.Dispatcher.BeginInvoke(new Action(async () =>
                                {
                                    await TriggerNextTrackAsync();
                                }));
                            }
                        }
                    }
                    catch
                    {
                        // Silently handle errors (e.g., during shutdown)
                    }
                }
                
                return samplesRead;
            }
        }

        private void FillBuffers(int count)
        {
            if (_audioFileReader == null) return;

            float[] readBuffer = new float[count];
            int read = _audioFileReader.Read(readBuffer, 0, count);

            if (read > 0)
            {
                for (int i = 0; i < read; i++)
                {
                    // Always fill broadcast queue (for streaming)
                    _broadcastQueue.Enqueue(readBuffer[i]);
                    
                    // Only fill local queue if not in streaming mode
                    if (!_streamingMode)
                    {
                        _localQueue.Enqueue(readBuffer[i]);
                    }
                }
            }
            else if (read == 0 && _streamingMode && !_trackFinishedTriggered)
            {
                // File has reached the end, trigger next track
                _trackFinishedTriggered = true;
                try
                {
                    var app = System.Windows.Application.Current;
                    if (app != null && app.Dispatcher != null && !app.Dispatcher.HasShutdownStarted)
                    {
                        app.Dispatcher.BeginInvoke(new Action(async () =>
                        {
                            await TriggerNextTrackAsync();
                        }));
                    }
                }
                catch
                {
                    // Silently handle errors (e.g., during shutdown)
                }
            }
        }

        private void OnPlaybackStopped(object? sender, StoppedEventArgs e)
        {
            if (e.Exception == null)
            {
                TriggerNextTrackAsync().ConfigureAwait(false);
            }
        }

        private async Task TriggerNextTrackAsync()
        {
            try
            {
                if (_currentTrack != null)
                    TrackCompleted?.Invoke(this, _currentTrack);

                // Auto-play next track when current track finishes
                if (_currentPlaylist != null && _currentPlaylist.Items != null && _currentPlaylist.Items.Count > 0)
                {
                    // Determine next track based on playback mode
                    int nextIndex = -1;
                    
                    switch (_currentPlaylist.Mode)
                    {
                        case PlaylistMode.Sequential:
                            nextIndex = _currentTrackIndex + 1;
                            if (nextIndex >= _currentPlaylist.Items.Count)
                            {
                                nextIndex = -1; // Stop at end of playlist
                            }
                            break;
                            
                        case PlaylistMode.RepeatAll:
                            nextIndex = (_currentTrackIndex + 1) % _currentPlaylist.Items.Count;
                            break;
                            
                        case PlaylistMode.RepeatOne:
                            nextIndex = _currentTrackIndex; // Repeat same track
                            break;
                            
                        case PlaylistMode.Shuffle:
                            // Random next track (excluding current)
                            var availableIndices = Enumerable.Range(0, _currentPlaylist.Items.Count)
                                .Where(i => i != _currentTrackIndex)
                                .ToList();
                            if (availableIndices.Any())
                            {
                                var random = new Random();
                                nextIndex = availableIndices[random.Next(availableIndices.Count)];
                            }
                            break;
                    }
                    
                    // Play next track if available
                    if (nextIndex >= 0)
                    {
                        await PlayTrackAtIndexAsync(nextIndex);
                    }
                    else
                    {
                        // Playlist ended, notify UI
                        PlaybackStateChanged?.Invoke(this, PlaylistPlaybackState.Stopped);
                    }
                }
            }
            catch (Exception ex)
            {
                // Silently handle errors during shutdown
                System.Diagnostics.Debug.WriteLine($"Error in TriggerNextTrackAsync: {ex.Message}");
            }
        }

        public void Dispose()
        {
            try
            {
                // Stop position timer
                try
                {
                    _positionTimer?.Stop();
                    _positionTimer?.Dispose();
                }
                catch { /* Ignore errors during disposal */ }
                
                // Dispose audio file reader
                try
                {
                    _audioFileReader?.Dispose();
                }
                catch { /* Ignore errors during disposal */ }
                _audioFileReader = null;
                
                // Unsubscribe from events and dispose wave out
                if (_waveOut != null)
                {
                    try
                    {
                        _waveOut.PlaybackStopped -= OnPlaybackStopped;
                        _waveOut.Stop();
                    }
                    catch { /* Ignore errors during disposal */ }
                    
                    try
                    {
                        _waveOut.Dispose();
                    }
                    catch { /* Ignore errors during disposal */ }
                    
                    _waveOut = null;
                }
                
                // Clear queues
                try
                {
                    while (_localQueue.TryDequeue(out _)) ;
                    while (_broadcastQueue.TryDequeue(out _)) ;
                }
                catch { /* Ignore errors during disposal */ }
                
                _broadcastResampler = null;
                _currentTrack = null;
                _currentPlaylist = null;
            }
            catch
            {
                // Silently handle any errors during disposal
            }
        }

        private class QueueSampleProvider : ISampleProvider
        {
            private readonly ConcurrentQueue<float> _queue;
            private readonly Action? _onQueueLow;
            public WaveFormat WaveFormat { get; }

            public QueueSampleProvider(ConcurrentQueue<float> queue, WaveFormat format, Action? onQueueLow = null)
            {
                _queue = queue;
                WaveFormat = format;
                _onQueueLow = onQueueLow;
            }

            public int Read(float[] buffer, int offset, int count)
            {
                if (_queue.Count < count)
                {
                    _onQueueLow?.Invoke();
                }

                int read = 0;
                while (read < count && _queue.TryDequeue(out float sample))
                {
                    buffer[offset + read] = sample;
                    read++;
                }
                return read;
            }
        }
    }
}

