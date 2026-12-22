using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using FCZBroadcaster.Models;

namespace FCZBroadcaster.Services.PlaylistService
{
    public enum PlaylistPlaybackState
    {
        Playing,
        Paused,
        Stopped
    }

    public interface IPlaylistService : IDisposable
    {
        event EventHandler<MediaFile>? CurrentTrackChanged;
        event EventHandler<TimeSpan>? PlaybackPositionChanged;
        event EventHandler<float[]>? MusicDataAvailable;
        event EventHandler<PlaylistPlaybackState>? PlaybackStateChanged;
        /// <summary>Raised when the current playlist track finishes naturally (before advancing).</summary>
        event EventHandler<MediaFile>? TrackCompleted;
        
        Task<Playlist> CreatePlaylistAsync(string name);
        int GetAudioData(float[] buffer, int offset, int count, int targetSampleRate);
        Task<bool> AddMediaFileAsync(Guid playlistId, string filePath);
        Task<bool> RemoveMediaFileAsync(Guid playlistId, Guid mediaFileId);
        Task PlayAsync(Guid playlistId);
        Task PauseAsync();
        Task StopAsync();
        Task NextTrackAsync();
        Task PreviousTrackAsync();
        Task PlayTrackAsync(PlaylistItem item);
        Task SeekAsync(TimeSpan position);
        void SetVolume(float volume);
        void EnableStreamingMode(bool enable); // Enable/disable streaming mode (no local playback)
        void SavePlaylist(); // Save current playlist to settings
        
        MediaFile? CurrentTrack { get; }
        Playlist? CurrentPlaylist { get; }
        bool IsPlaying { get; }
        TimeSpan CurrentPosition { get; }
    }
}

