using System;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;
using FCZBroadcaster.Helpers;

namespace FCZBroadcaster.Models
{
    public enum StreamProtocol
    {
        Icecast,
        Shoutcast,
        RTMP
    }

    public enum StreamStatus
    {
        Disconnected,
        Connecting,
        Connected,
        Error,
        Reconnecting
    }

    public enum AudioFormat
    {
        MP3,
        WAV,
        AAC,
        OGG,
        FLAC
    }

    public class StreamServer : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler? PropertyChanged;

        private void Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
        {
            if (Equals(field, value)) return;
            field = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        }

        /// <summary>Raise change notification for computed/runtime values (safe from any thread for WPF bindings).</summary>
        public void Notify(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

        public Guid Id { get; set; }
        public string Name { get; set; } = string.Empty;
        public string ServerUrl { get; set; } = string.Empty;
        public int Port { get; set; } = 8000;
        public string MountPoint { get; set; } = "/stream";
        public string Username { get; set; } = "Username";
        /// <summary>Plain password, in memory only. Saved encrypted (DPAPI) as <see cref="PasswordProtected"/>.</summary>
        [JsonIgnore]
        public string Password { get; set; } = string.Empty;

        /// <summary>Encrypted for the current Windows user. If it can't be decrypted, the stored value is kept as-is
        /// so it is never overwritten with an empty password by accident.</summary>
        [JsonPropertyName("PasswordProtected")]
        public string? PasswordProtected
        {
            get => string.IsNullOrEmpty(Password) && !string.IsNullOrEmpty(_undecryptablePassword)
                ? _undecryptablePassword
                : (SecretProtector.Protect(Password) ?? _undecryptablePassword ?? string.Empty);
            set
            {
                var plain = SecretProtector.Unprotect(value);
                if (plain != null)
                {
                    Password = plain;
                    _undecryptablePassword = null;
                }
                else
                {
                    _undecryptablePassword = value;
                }
            }
        }
        private string? _undecryptablePassword;

        /// <summary>Reads plain-text passwords written by older versions; never written again.</summary>
        [JsonPropertyName("Password")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? LegacyPassword
        {
            get => null;
            set
            {
                if (!string.IsNullOrEmpty(value) && string.IsNullOrEmpty(Password))
                    Password = value;
            }
        }
        public StreamProtocol Protocol { get; set; }
        public AudioFormat Format { get; set; }
        public int Bitrate { get; set; } = 128;
        public int SampleRate { get; set; } = 44100;
        private bool _isEnabled;
        public bool IsEnabled { get => _isEnabled; set => Set(ref _isEnabled, value); }

        private StreamStatus _status;
        [JsonIgnore]
        public StreamStatus Status { get => _status; set => Set(ref _status, value); }

        private string? _statusMessage;
        [JsonIgnore]
        public string? StatusMessage { get => _statusMessage; set => Set(ref _statusMessage, value); }

        [JsonIgnore]
        public int CurrentListeners { get; set; }
        public int PeakListeners { get; set; }

        private DateTime? _connectedAt;
        [JsonIgnore]
        public DateTime? ConnectedAt { get => _connectedAt; set => Set(ref _connectedAt, value); }
        [JsonIgnore]
        public TimeSpan? Uptime => ConnectedAt.HasValue ? DateTime.Now - ConnectedAt.Value : null;

        // ---- live statistics (runtime only, refreshed about once a second by the studio) ----
        private long _bytesSent;
        [JsonIgnore]
        public long BytesSent { get => _bytesSent; set => Set(ref _bytesSent, value); }

        private double _currentKbps;
        [JsonIgnore]
        public double CurrentKbps { get => _currentKbps; set => Set(ref _currentKbps, value); }

        private long _droppedChunks;
        [JsonIgnore]
        public long DroppedChunks { get => _droppedChunks; set => Set(ref _droppedChunks, value); }

        private int _reconnectCount;
        [JsonIgnore]
        public int ReconnectCount { get => _reconnectCount; set => Set(ref _reconnectCount, value); }

        private string _uptimeText = "--:--:--";
        [JsonIgnore]
        public string UptimeText { get => _uptimeText; set => Set(ref _uptimeText, value); }

        /// <summary>"host:port/mount" for display (never contains credentials).</summary>
        [JsonIgnore]
        public string EndpointDisplay =>
            Protocol == StreamProtocol.Shoutcast
                ? $"{ServerUrl}:{Port}"
                : $"{ServerUrl}:{Port}{(string.IsNullOrWhiteSpace(MountPoint) ? "/" : (MountPoint.StartsWith("/") ? MountPoint : "/" + MountPoint))}";

        public bool AutoReconnect { get; set; } = true;
        /// <summary>Max reconnect tries after a drop (not a live counter).</summary>
        public int ReconnectAttempts { get; set; } = 5;
        public DateTime CreatedAt { get; set; }

        public StreamServer()
        {
            Id = Guid.NewGuid();
            CreatedAt = DateTime.Now;
            Status = StreamStatus.Disconnected;
        }
    }
}

