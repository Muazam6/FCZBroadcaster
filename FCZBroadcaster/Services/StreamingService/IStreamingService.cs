using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using FCZBroadcaster.Models;

namespace FCZBroadcaster.Services.StreamingService
{
    public readonly record struct StreamConnectionStats(bool IsConnected, long BytesSent, long DroppedChunks, int Reconnects, int QueueDepth);

    public interface IStreamingService
    {
        event EventHandler<StreamServer>? StreamStatusChanged;
        event EventHandler<(Guid ServerId, int Listeners)>? ListenersCountChanged;

        /// <summary>Tell the service what the encoder actually produces, so server headers are truthful.</summary>
        void ConfigureAudioFormat(int bitrateKbps, int sampleRate, int channels = 2);

        Task<bool> ConnectAsync(StreamServer server, bool notifyFailure = true);
        Task DisconnectAsync(Guid serverId);

        /// <summary>Queue encoded audio for one server (non-blocking).</summary>
        Task SendAudioDataAsync(Guid serverId, byte[] audioData);

        /// <summary>Queue encoded audio for every connected server. Each server has its own send queue,
        /// so a slow connection never delays the others. Non-blocking.</summary>
        void BroadcastAudio(byte[] audioData);

        /// <summary>Push "now playing" text to one server.</summary>
        Task UpdateMetadataAsync(Guid serverId, string metadata);

        /// <summary>Push "now playing" text to every connected server (also re-sent after a reconnect).</summary>
        Task UpdateMetadataAllAsync(string metadata);

        IEnumerable<StreamServer> GetActiveStreams();
        StreamStatus GetStreamStatus(Guid serverId);

        /// <summary>Performs the real source login (same handshake as Go Live) and disconnects immediately.</summary>
        Task<(bool Success, string Message)> TestConnectionAsync(StreamServer server);

        /// <summary>Station name/genre/description/URL sent in the ice-*/icy-* headers.</summary>
        void ConfigureStation(StationIdentity identity);

        /// <summary>Automatic reconnection policy. maxAttempts 0 = keep trying until stopped.</summary>
        void ConfigureReconnect(bool enabled, int maxAttempts, int baseDelaySeconds);

        /// <summary>Bytes sent and audio chunks dropped (network too slow) for a live connection.</summary>
        StreamConnectionStats GetStats(Guid serverId);
    }
}
