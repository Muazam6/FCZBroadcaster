using System;
using System.Threading.Tasks;
using FCZBroadcaster.Models;

namespace FCZBroadcaster.Services.DeckService
{
    public enum DeckPlaybackState
    {
        Playing,
        Paused,
        Stopped
    }

    public interface IDeckPlayer : IDisposable
    {
        event EventHandler<MediaFile>? CurrentTrackChanged;
        event EventHandler<TimeSpan>? PlaybackPositionChanged;
        event EventHandler<DeckPlaybackState>? PlaybackStateChanged;
        
        int GetAudioData(float[] buffer, int offset, int count, int targetSampleRate);
        Task PlayTrackAsync(MediaFile mediaFile);
        Task LoadTrackAsync(MediaFile mediaFile); // Load track without playing
        Task PauseAsync();
        Task StopAsync();
        Task SeekAsync(TimeSpan position);
        void SetVolume(float volume);
        void SetDuckMultiplier(float multiplier);
        /// <summary>Silence this deck on the local speakers only; the stream is unaffected.</summary>
        bool LocalMuted { get; set; }
        void EnableStreamingMode(bool enable);
        Task RestartCurrentTrackAsync();

        /// <summary>True when the last Stopped state was caused by the track reaching its end (not manual stop).</summary>
        bool LastStopWasTrackEnd { get; }
        void ClearLastStopWasTrackEnd();
        
        MediaFile? CurrentTrack { get; }
        bool IsPlaying { get; }
        TimeSpan CurrentPosition { get; }
        float Volume { get; }
    }
}

