using System;
using System.Collections.Generic;
using FCZBroadcaster.Models;

namespace FCZBroadcaster.Models.Configuration
{
    public class AppSettings
    {
        public Guid Id { get; set; }
        public string Version { get; set; } = "3.2.0";

        /// <summary>Bumped when default preferences change; used for one-time migrations.</summary>
        public int PreferencesVersion { get; set; } = 7;
        
        // General Settings
        public bool StartMinimized { get; set; }
        public bool MinimizeToTray { get; set; } = false;
        public bool StartWithWindows { get; set; }
        public string Theme { get; set; } = "Cream";
        /// <summary>Last dark theme used, so the sun / moon switch returns to it.</summary>
        public string LastDarkTheme { get; set; } = "Graphite";
        public string LastLightTheme { get; set; } = "Cream";
        /// <summary>Turntables, robot, page transitions. Off = still pictures, for slow PCs.</summary>
        public bool AnimationsEnabled { get; set; } = true;
        public string Language { get; set; } = "en-US";
        
        // Audio Settings
        // NOTE: 44100 Hz is recommended for best compatibility and performance
        // 48000 Hz may cause audio issues on some systems (stuttering/glitches)
        // 22050 Hz will reduce quality significantly
        public int DefaultSampleRate { get; set; } = 44100;
        
        // MP3 Bitrate Guide:
        // 64 kbps  - Low quality, talk-only streams, minimal bandwidth
        // 96 kbps  - Medium quality, talk with background music
        // 128 kbps - Good quality (RECOMMENDED), balanced for most streams
        // 192 kbps - High quality, music-focused streams
        // 256 kbps - Very high quality, requires good internet
        // 320 kbps - Maximum MP3 quality, large bandwidth requirement
        public int DefaultBitrate { get; set; } = 128;

        /// <summary>
        /// MP3 bitrate for local recordings (separate from stream bitrate).
        /// 96 kbps ≈ 86 MB per hour — good balance for 1–2 hour shows.
        /// </summary>
        public int RecordingBitrate { get; set; } = 96;
        
        // Professional broadcast buffer settings
        // Larger values = more stable playback, slightly higher latency
        // Based on SAM Broadcaster and other professional DJ software
        public int BufferSize { get; set; } = 8192;   // Doubled from 4096 for stability
        public int Latency { get; set; } = 500;        // 500ms for broadcast-quality stability (industry standard)
        public int NumberOfBuffers { get; set; } = 3;  // Triple buffering for smooth playback

        /// <summary>
        /// Mic WaveIn buffer only (ms). Kept short for responsive voice; independent of music Latency.
        /// </summary>
        public int MicCaptureBufferMilliseconds { get; set; } = 40;
        
        // Recording Settings
        public string RecordingPath { get; set; } = Environment.GetFolderPath(Environment.SpecialFolder.MyMusic);
        public AudioFormat DefaultRecordingFormat { get; set; } = AudioFormat.MP3;
        public bool RecordWhileBroadcasting { get; set; }
        public string RecordingFileNamePrefix { get; set; } = "FCZ_Recording";
        
        // Stream Settings
        public bool AutoReconnect { get; set; } = true;
        public int MaxReconnectAttempts { get; set; } = 5;
        public int ReconnectDelay { get; set; } = 5; // seconds
        public bool ShowListenerCount { get; set; } = true;
        
        // UI Settings
        public bool ShowVuMeters { get; set; } = true;
        public int VuMeterRefreshRate { get; set; } = 30; // fps
        public bool ShowWaveform { get; set; } = true;
        
        // Metadata Settings
        public bool AutoUpdateMetadata { get; set; } = true;
        public string MetadataFormat { get; set; } = "{artist} - {title}";
        
        // Advanced Settings
        public bool EnableLogging { get; set; } = true;
        public string LogLevel { get; set; } = "Info";
        public int MaxLogFiles { get; set; } = 10;
        
        // Volume Settings
        // PROFESSIONAL MIXING:
        // - Mic: MicVolume slider up to 2.0 (200%); mic path has presence + noise suppress + mild makeup compression
        // - Music: per-deck sliders on stream; MusicVolume applies to playlist local playback only
        // - System: System Volume slider; bus limiter does not duck Chrome
        // - CRITICAL: NO Noise Gate on final mix (mic-only gate only)
        public float MasterVolume { get; set; } = 1.0f;
        public float MicVolume { get; set; } = 1.0f; // Mix gain; UI allows up to 2.0
        public float MusicVolume { get; set; } = 1.0f; // Playlist local playback; decks use per-deck sliders on stream
        public float SystemVolume { get; set; } = 1.0f; // Reduced 0.6x in mixing (effective 60%)
        public bool IsMicMuted { get; set; } = true;
        public bool IsSystemMuted { get; set; } = true; // When true, capture is stopped (not just muted)

        /// <summary>
        /// FCZcaster-style auto-duck: when mic voice is detected, music drops to ~12% then returns.
        /// Does not duck Chrome/system (Caller Show) audio.
        /// </summary>
        public bool DuckMusicWhenSpeaking { get; set; } = true;

        // Device Settings
        public string SelectedDeviceName { get; set; } = string.Empty;
        
        // Playlist Settings
        public List<MediaFile> PlaylistFiles { get; set; } = new List<MediaFile>();

        // Audio Effects Settings
        public AudioEffects CurrentAudioEffects { get; set; } = new AudioEffects();

        // Stream Servers
        public List<StreamServer> StreamServers { get; set; } = new List<StreamServer>();
        
        // Chatroom Settings
        public string CustomChatroomUrl { get; set; } = "https://www.mixchatroom.com";
        public string CustomChatroomTabName { get; set; } = "MixChatRoom";

        // On-air presenter identity shown in the header (v3.2.0)
        public string PresenterRole { get; set; } = "RJ";
        public string PresenterName { get; set; } = string.Empty;
        public string PresenterPhotoPath { get; set; } = string.Empty;
        public bool NavCollapsed { get; set; } = true;

        // Custom "now playing" title (Live stats). When locked, deck songs never replace it.
        public string CustomNowPlayingText { get; set; } = string.Empty;
        public bool NowPlayingLocked { get; set; }

        // Update notifications (Store / hosted manifest)
        public bool CheckForUpdatesOnStartup { get; set; } = true;
        public DateTime? LastUpdateCheckUtc { get; set; }
        /// <summary>User chose "Later" / dismiss for this version — don't show again until a newer one.</summary>
        public string SkippedUpdateVersion { get; set; } = string.Empty;

        // ---------------- v3.0 Studio ----------------

        /// <summary>Encoder channels for the stream: 2 = stereo, 1 = mono.</summary>
        public int StreamChannels { get; set; } = 2;

        // MaxReconnectAttempts (above): 0 now means "keep retrying until the broadcast is stopped".
        // ReconnectDelay (above): seconds before the first retry; later retries back off up to 60 s.

        /// <summary>Saved station setups (identity + enabled servers + encoder).</summary>
        public List<StationProfile> StationProfiles { get; set; } = new List<StationProfile>();
        public Guid? ActiveStationProfileId { get; set; }

        // Chat panel (right side)
        public double ChatPanelWidth { get; set; } = 420;
        public bool ChatPanelCollapsed { get; set; } = true; // hidden the first time; afterwards your choice is remembered
        public int ChatPanelSelectedTab { get; set; }

        // Navigation
        public int LastNavigationPage { get; set; } = 1;

        // Hotkeys (global, work while the chatroom or another app has focus). Empty = off.
        public bool GlobalHotkeysEnabled { get; set; } = true;
        public string HotkeyToggleMic { get; set; } = "Ctrl+Alt+M";
        public string HotkeyToggleRecording { get; set; } = "Ctrl+Alt+R";
        public string HotkeyToggleChatPanel { get; set; } = "Ctrl+Alt+C";
        public string HotkeyGoLive { get; set; } = string.Empty;
        /// <summary>Hold to talk: mic opens while held, closes on release. Empty = off.</summary>
        public string HotkeyPushToTalk { get; set; } = string.Empty;

        // Monitoring
        public string MonitorDeviceId { get; set; } = string.Empty;
        public bool MicMonitorEnabled { get; set; }
        public float MicMonitorVolume { get; set; } = 0.8f;

        // Notifications
        public bool ShowTrayNotifications { get; set; } = true;
        public bool ConfirmEndBroadcast { get; set; } = true;

        public AppSettings()
        {
            Id = Guid.NewGuid();
        }
    }
}

