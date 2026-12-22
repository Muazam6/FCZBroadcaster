using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using NAudio.Wave;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FCZBroadcaster.Models;
using FCZBroadcaster.Helpers;
using FCZBroadcaster.Services.AudioService;
using FCZBroadcaster.Services.StreamingService;
using FCZBroadcaster.Services.EncodingService;
using FCZBroadcaster.Services.RecordingService;
using FCZBroadcaster.Services.PlaylistService;
using FCZBroadcaster.Services.DeckService;
using FCZBroadcaster.Services.MetadataService;
using FCZBroadcaster.Services.Configuration;
using FCZBroadcaster.Services.HistoryService;
using FCZBroadcaster.Services.Diagnostics;
using FCZBroadcaster.Services.Studio;

namespace FCZBroadcaster.ViewModels
{
    public partial class MainViewModel : ObservableObject, IDisposable
    {
        private readonly IAudioCaptureService _audioCaptureService;
        private readonly IAudioProcessingService _audioProcessingService;
        private readonly IStreamingService _streamingService;
        private readonly IEncodingService _encodingService;
        private readonly IRecordingService _recordingService;
        private readonly IPlaylistService _playlistService;
        private readonly IDualDeckService _dualDeckService;
        private readonly IMetadataService _metadataService;
        private readonly IConfigurationService _configurationService;
        private readonly ISystemAudioCaptureService _systemAudioCaptureService;
        private readonly IHistoryService _historyService;
        private readonly System.Collections.Concurrent.ConcurrentQueue<byte[]> _encodedSendQueue = new();
        private BufferedWaveProvider? _systemProvider;
        private ISampleProvider? _systemResampler;
        private MediaFoundationResampler? _systemResamplerMf;
        private CancellationTokenSource? _encodedSenderCts;
        private Task? _encodedSenderTask;
        private const int MaxEncodedQueueDepth = 48;
        private readonly object _autoDjLock = new object();
        private readonly object _systemAudioLock = new object();
        private readonly object _encodedSendLock = new object();
        private readonly AudioEffects _finalMixEffects = new();
        private DateTime _micClipUntil = DateTime.MinValue;
        private bool _micClipShown;

        [ObservableProperty]
        private bool _isMicInputClipping;
        private DateTime _lastClipLog = DateTime.MinValue;
        private AudioEffects? _subscribedAudioEffects;
        private System.Threading.Timer? _audioEffectsSaveTimer;
        private readonly object _audioEffectsSaveLock = new();
        private bool _isAutoDjRunning = false;
        // Deck-end handling runs one at a time. A second deck that ends meanwhile now WAITS its turn
        // (it used to be skipped, which left that deck stopped — "decks freeze when songs change").
        private readonly System.Threading.SemaphoreSlim _autoDjGate = new(1, 1);
        private bool _disposed = false;
        private PropertyChangedEventHandler? _deck1PropertyChangedHandler;
        private PropertyChangedEventHandler? _deck2PropertyChangedHandler;
        
        // MEMORY MANAGEMENT: Prevents 1-hour freeze issue
        private System.Threading.Timer? _memoryCleanupTimer;
        private int _cleanupCycleCount = 0;
        
        // PERFORMANCE FIX: Reusable buffers to prevent GC pressure (allocating ~5MB/sec otherwise)
        // These are allocated once and reused thousands of times per second
        private float[] _musicDataBuffer = new float[8192];
        private float[] _systemDataBuffer = new float[8192];
        private float[] _micOnlyBuffer = new float[8192];
        private float _micGainApplied;
        private DateTime _lastPeakUpdate = DateTime.MinValue;
        private DateTime _lastMicPeakUpdate = DateTime.MinValue;

        // Chrome/browser loopback: mic callback pulls samples; needs a deep buffer to avoid underruns (quiet voice).
        private const float SystemMixGain = 1.0f;
        private const int SystemBufferSeconds = 5;
        private const int SystemPrefillMilliseconds = 500;

        // Duck sidechain uses RAW mic (before leveler). Leveler used to boost noise above
        // threshold and keep music stuck at ~12% — felt like the deck "stopped".
        private const float DuckLevel = 0.12f;
        private const float VoiceThreshold = 0.025f;
        private const float VoiceHangThreshold = 0.012f;
        private const float DuckAttack = 0.35f;
        private const float DuckRelease = 0.08f;
        private float _musicDuckMultiplier = 1.0f;
        private bool _voiceDuckLatched;

        [ObservableProperty]
        private bool _isStreaming;

        [ObservableProperty]
        private bool _isConnectingToStream;

        private bool _isReconnectingStream;
        private int _streamStopGeneration; // ignore stale status events after intentional stop

        public bool CanStartBroadcast => !IsStreaming && !IsConnectingToStream;
        public bool CanStopBroadcast => IsStreaming || IsConnectingToStream;
        public string BroadcastIndicatorText =>
            IsConnectingToStream ? "CONNECTING"
            : (_isReconnectingStream && IsStreaming ? "RECONNECTING"
            : (IsStreaming ? "LIVE" : "Offline"));
        public string GoLiveButtonText =>
            IsConnectingToStream ? "CONNECTING..." : "GO LIVE";

        partial void OnIsStreamingChanged(bool value)
        {
            if (!value)
                _isReconnectingStream = false;
            OnPropertyChanged(nameof(CanStartBroadcast));
            OnPropertyChanged(nameof(CanStopBroadcast));
            OnPropertyChanged(nameof(BroadcastIndicatorText));
            OnPropertyChanged(nameof(GoLiveButtonText));
        }

        partial void OnIsConnectingToStreamChanged(bool value)
        {
            OnPropertyChanged(nameof(CanEditProfiles));
            OnPropertyChanged(nameof(CanStartBroadcast));
            OnPropertyChanged(nameof(CanStopBroadcast));
            OnPropertyChanged(nameof(BroadcastIndicatorText));
            OnPropertyChanged(nameof(GoLiveButtonText));
        }

        [ObservableProperty]
        private bool _isRecording;

        [ObservableProperty]
        private string _currentMetadata = "Not Playing";

        [ObservableProperty]
        private float _masterVolume = 1.0f;

        [ObservableProperty]
        private float _peakLevel;

        [ObservableProperty]
        private string _statusMessage = "Ready";

        [ObservableProperty]
        private float _micVolume = 1.0f;

        [ObservableProperty]
        private float _musicVolume = 1.0f;

        [ObservableProperty]
        private bool _isMicMuted = true;

        [ObservableProperty]
        private float _systemVolume = 1.0f;

        [ObservableProperty]
        private bool _isSystemMuted = true;

        /// <summary>Auto-duck music while speaking (same as FCZcaster mobile). Default on.</summary>
        [ObservableProperty]
        private bool _duckMusicWhenSpeaking = true;

        [ObservableProperty]
        private float _musicDuckMultiplierDisplay = 1.0f;
        
        partial void OnIsSystemMutedChanged(bool value)
        {
            // CRITICAL FIX: When muting system audio, actually STOP the capture service
            // This prevents WASAPI Loopback from interfering with mic at the driver level
            if (IsStreaming && IsCallerShowMode)
            {
                if (value)
                {
                    // Muted: Stop system audio capture completely
                    _systemAudioCaptureService.StopCapture();
                    lock (_systemAudioLock)
                    {
                        DisposeSystemAudioPipeline();
                    }
                    IsSystemAudioCapturing = false;
                }
                else
                {
                    var sampleRate = _configurationService.Settings.DefaultSampleRate;
                    _systemAudioCaptureService.StartCapture(sampleRate);
                    InitializeSystemAudioPipeline(sampleRate);
                    _ = PrefillSystemAudioBufferAsync(SystemPrefillMilliseconds);
                }
            }
        }

        [ObservableProperty]
        private float _systemPeakLevel;

        [ObservableProperty]
        private bool _isSystemAudioCapturing;

        [ObservableProperty]
        private ObservableCollection<StreamServer> _streamServers;

        [ObservableProperty]
        private ObservableCollection<CaptureDeviceInfo> _availableDevices;

        [ObservableProperty]
        private CaptureDeviceInfo? _selectedDevice;

        [ObservableProperty]
        private AudioEffects _currentAudioEffects;

        [ObservableProperty]
        private int _selectedTabIndex = 1; // Default to Playlist tab (0=Audio Effects, 1=Playlist, 2=Settings)

        [ObservableProperty]
        private bool _autoRecordWhenStreaming;

        [ObservableProperty]
        private TimeSpan _streamingDuration = TimeSpan.Zero;

        [ObservableProperty]
        private string _formattedStreamingDuration = "00:00:00";
        
        [ObservableProperty]
        private bool _isCallerShowMode = false; // True = Caller Show (browser capture ON), False = Normal Show (browser capture OFF, DEFAULT)

        /// <summary>
        /// Switches between Normal Show and Caller Show modes
        /// </summary>
        public void SwitchShowMode(bool isCallerShow)
        {
            IsCallerShowMode = isCallerShow;
            
            if (isCallerShow)
            {
                // CALLER SHOW MODE: Enable browser capture, disable local playback
                StatusMessage = "Switched to Caller Show mode";
                
                // If already streaming, prepare deck streaming mode + optional loopback
                if (IsStreaming)
                {
                    // Enable streaming mode (stops local playback)
                    _playlistService.EnableStreamingMode(true);
                    _dualDeckService.EnableStreamingMode(true);

                    // Only open WASAPI loopback when system is unmuted — loopback can disturb
                    // WaveIn mic at the driver level on some devices (same rule as OnIsSystemMutedChanged).
                    if (!IsSystemMuted)
                    {
                        var sampleRate = _configurationService.Settings.DefaultSampleRate;
                        _systemAudioCaptureService.StartCapture(sampleRate);
                        InitializeSystemAudioPipeline(sampleRate);
                        _ = PrefillSystemAudioBufferAsync(SystemPrefillMilliseconds);
                    }
                }
            }
            else
            {
                // NORMAL SHOW MODE: Disable browser capture, enable local playback
                StatusMessage = "Switched to Normal Show mode";
                
                // Stop system audio capture
                _systemAudioCaptureService.StopCapture();
                _systemProvider = null;
                _systemResampler = null;
                SystemPeakLevel = 0;
                IsSystemAudioCapturing = false;
                
                // Enable local playback (even if streaming)
                _playlistService.EnableStreamingMode(false);
                _dualDeckService.EnableStreamingMode(false);
                _playlistService.SetVolume(MusicVolume);
            }
        }

        private System.Windows.Threading.DispatcherTimer? _streamingTimer;
        private DateTime? _streamingStartTime;

        partial void OnAutoRecordWhenStreamingChanged(bool value)
        {
            _configurationService.Settings.RecordWhileBroadcasting = value;
            _configurationService.SaveSettings();
        }

        [RelayCommand]
        private void OpenChatroomInBrowser()
        {
            try
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                {
                    FileName = "https://www.friendchatzone.com",
                    UseShellExecute = true
                });
            }
            catch (Exception ex)
            {
                StatusMessage = $"Failed to open chatroom: {ex.Message}";
            }
        }

        [RelayCommand]
        private async Task LoadNextTrackToDeck1()
        {
            System.Diagnostics.Debug.WriteLine($"[{DateTime.Now:HH:mm:ss.fff}] LoadNextTrackToDeck1: Manual Next button pressed");
            var nextTrack = await PlaylistViewModel.GetNextTrackFromQueue(Deck1ViewModel.IsShuffleEnabled);
            if (nextTrack != null)
            {
                System.Diagnostics.Debug.WriteLine($"[{DateTime.Now:HH:mm:ss.fff}] LoadNextTrackToDeck1: Loading '{nextTrack.Title}' into Deck1");
                await Deck1ViewModel.LoadTrack(nextTrack);
                await Deck1ViewModel.PlayCommand.ExecuteAsync(null);
            }
            else
            {
                System.Diagnostics.Debug.WriteLine($"[{DateTime.Now:HH:mm:ss.fff}] LoadNextTrackToDeck1: No tracks in queue");
            }
        }

        [RelayCommand]
        private async Task LoadNextTrackToDeck2()
        {
            System.Diagnostics.Debug.WriteLine($"[{DateTime.Now:HH:mm:ss.fff}] LoadNextTrackToDeck2: Manual Next button pressed");
            var nextTrack = await PlaylistViewModel.GetNextTrackFromQueue(Deck2ViewModel.IsShuffleEnabled);
            if (nextTrack != null)
            {
                System.Diagnostics.Debug.WriteLine($"[{DateTime.Now:HH:mm:ss.fff}] LoadNextTrackToDeck2: Loading '{nextTrack.Title}' into Deck2");
                await Deck2ViewModel.LoadTrack(nextTrack);
                await Deck2ViewModel.PlayCommand.ExecuteAsync(null);
            }
            else
            {
                System.Diagnostics.Debug.WriteLine($"[{DateTime.Now:HH:mm:ss.fff}] LoadNextTrackToDeck2: No tracks in queue");
            }
        }

        // Child ViewModels
        public PlaylistViewModel PlaylistViewModel { get; }
        public SettingsViewModel SettingsViewModel { get; }
        public HistoryViewModel HistoryViewModel { get; }
        public DeckViewModel Deck1ViewModel { get; }
        public DeckViewModel Deck2ViewModel { get; }
        public DiagnosticsViewModel Diagnostics { get; }

        public MainViewModel(
            IAudioCaptureService audioCaptureService,
            IAudioProcessingService audioProcessingService,
            IStreamingService streamingService,
            IEncodingService encodingService,
            IRecordingService recordingService,
            IPlaylistService playlistService,
            IDualDeckService dualDeckService,
            IMetadataService metadataService,
            PlaylistViewModel playlistViewModel,
            SettingsViewModel settingsViewModel,
            HistoryViewModel historyViewModel,
            IConfigurationService configurationService,
            ISystemAudioCaptureService systemAudioCaptureService,
            IHistoryService historyService,
            INotificationService notificationService,
            ISessionHistoryService sessionHistoryService,
            IAudioToolsService audioToolsService,
            DiagnosticsViewModel diagnosticsViewModel)
        {
            Diagnostics = diagnosticsViewModel;
            _notifications = notificationService;
            _sessionHistory = sessionHistoryService;
            _audioTools = audioToolsService;
            _audioCaptureService = audioCaptureService;
            _audioProcessingService = audioProcessingService;
            _streamingService = streamingService;
            _encodingService = encodingService;
            _recordingService = recordingService;
            _playlistService = playlistService;
            _dualDeckService = dualDeckService;
            _metadataService = metadataService;
            _configurationService = configurationService;
            _systemAudioCaptureService = systemAudioCaptureService;
            _historyService = historyService;
            PlaylistViewModel = playlistViewModel;
            SettingsViewModel = settingsViewModel;
            HistoryViewModel = historyViewModel;
            Deck1ViewModel = new DeckViewModel(dualDeckService.Deck1, "Deck 1", historyService);
            Deck2ViewModel = new DeckViewModel(dualDeckService.Deck2, "Deck 2", historyService);
            // Play on an empty deck picks the next song from the queue
            Deck1ViewModel.EmptyDeckTrackProvider = () => PlaylistViewModel.GetNextTrackFromQueue(Deck1ViewModel.IsShuffleEnabled);
            Deck2ViewModel.EmptyDeckTrackProvider = () => PlaylistViewModel.GetNextTrackFromQueue(Deck2ViewModel.IsShuffleEnabled);
            
            _deck1PropertyChangedHandler = (_, e) =>
            {
                if (e.PropertyName == nameof(DeckViewModel.IsPlaying))
                    OnDeckPlaybackStateChanged(Deck1ViewModel, Deck2ViewModel);
            };
            _deck2PropertyChangedHandler = (_, e) =>
            {
                if (e.PropertyName == nameof(DeckViewModel.IsPlaying))
                    OnDeckPlaybackStateChanged(Deck2ViewModel, Deck1ViewModel);
            };
            Deck1ViewModel.PropertyChanged += _deck1PropertyChangedHandler;
            Deck2ViewModel.PropertyChanged += _deck2PropertyChangedHandler;
            
            // Also listen to the deck player's PlaybackStateChanged event for auto-play
            dualDeckService.Deck1.PlaybackStateChanged += OnDeck1StateChanged;
            dualDeckService.Deck2.PlaybackStateChanged += OnDeck2StateChanged;

            _streamServers = new ObservableCollection<StreamServer>(_configurationService.Settings.StreamServers);
            _availableDevices = new ObservableCollection<CaptureDeviceInfo>(_audioCaptureService.GetAvailableInputDevices());
            var savedName = _configurationService.Settings.SelectedDeviceName;
            _selectedDevice = _availableDevices.FirstOrDefault(d => d.ProductName == savedName)
                              ?? _availableDevices.FirstOrDefault();
            
            MasterVolume = _configurationService.Settings.MasterVolume;
            MicVolume = _configurationService.Settings.MicVolume;
            MusicVolume = _configurationService.Settings.MusicVolume;
            SystemVolume = _configurationService.Settings.SystemVolume;
            IsMicMuted = _configurationService.Settings.IsMicMuted;
            IsSystemMuted = _configurationService.Settings.IsSystemMuted;
            DuckMusicWhenSpeaking = _configurationService.Settings.DuckMusicWhenSpeaking;
            _audioCaptureService.SetMute(IsMicMuted);
            _audioCaptureService.SetInputVolume(1.0f);

            _currentAudioEffects = _configurationService.Settings.CurrentAudioEffects ?? new AudioEffects();
            AttachAudioEffectsHandler(CurrentAudioEffects);
            _isLoadingSettings = false;
            AutoRecordWhenStreaming = _configurationService.Settings.RecordWhileBroadcasting;

            InitializeServices();
            
            if (_streamServers.Count == 0)
            {
                LoadDefaultConfiguration();
            }

            InitializeStudio();
        }

        [RelayCommand]
        private async void StartStreaming()
        {
            if (IsConnectingToStream || IsStreaming)
                return;

            IsConnectingToStream = true;
            try
            {
                StatusMessage = "Connecting...";
                
                // Start audio capture FIRST
                var selected = SelectedDevice ?? AvailableDevices.FirstOrDefault();
                var deviceIndex = selected != null ? AvailableDevices.IndexOf(selected) : 0;
                if (deviceIndex < 0) deviceIndex = 0;

                var input = new AudioInput
                {
                    Name = selected?.ProductName ?? "Default Microphone",
                    InputType = AudioInputType.Microphone,
                    DeviceIndex = deviceIndex,
                    DeviceId = selected?.DeviceId ?? string.Empty
                };
                
                var sampleRate = _configurationService.Settings.DefaultSampleRate;
                // Mic capture buffer is independent of music Latency (keeps voice responsive)
                var bufferMs = Math.Clamp(_configurationService.Settings.MicCaptureBufferMilliseconds, 20, 80);
                
                // 1. CONDITIONAL: Enable/disable streaming mode based on Show Mode
                if (IsCallerShowMode)
                {
                StatusMessage = "Connecting — preparing audio...";
                _playlistService.EnableStreamingMode(true);
                _dualDeckService.EnableStreamingMode(true);
                await System.Threading.Tasks.Task.Delay(100);

                // Respect system mute: do not open loopback while muted (protects mic capture)
                if (!IsSystemMuted)
                {
                    StatusMessage = "Connecting — starting system audio...";
                    _systemAudioCaptureService.StartCapture(sampleRate);
                    InitializeSystemAudioPipeline(sampleRate);
                    if (_systemResampler != null)
                    {
                        StatusMessage = "Connecting — buffering browser audio...";
                        await PrefillSystemAudioBufferAsync(SystemPrefillMilliseconds);
                    }
                }
                }
                else
                {
                    _playlistService.EnableStreamingMode(false);
                    _dualDeckService.EnableStreamingMode(false);
                    _playlistService.SetVolume(MusicVolume);
                }

                if (!IsCallerShowMode)
                {
                    await System.Threading.Tasks.Task.Delay(300);
                }

                _audioProcessingService.Configure(sampleRate);
                _audioCaptureService.StartCapture(input, sampleRate, bufferMs);

                // One encoder feeds every server; tell the streaming layer the real format so the
                // Icecast/Shoutcast headers (and directory listings) show the true bitrate.
                var bitrate = _configurationService.Settings.DefaultBitrate;
                int channels = _configurationService.Settings.StreamChannels == 1 ? 1 : 2;
                _streamChannels = channels;
                _encodingService.Initialize(AudioFormat.MP3, bitrate, sampleRate, channels);
                _streamingService.ConfigureAudioFormat(
                    _encodingService.CurrentBitrate > 0 ? _encodingService.CurrentBitrate : bitrate, sampleRate, channels);
                AppLog.Info("Encoder", $"MP3 encoder ready: {(_encodingService.CurrentBitrate > 0 ? _encodingService.CurrentBitrate : bitrate)} kbps CBR, {sampleRate} Hz, {(channels == 1 ? "mono" : "joint stereo")}");
                ApplyStationAndReconnectSettings();

                StatusMessage = "Connecting to stream servers...";
                var enabledServers = StreamServers.Where(s => s.IsEnabled).ToList();
                int enabledCount = enabledServers.Count;
                foreach (var server in enabledServers)
                {
                    server.ReconnectAttempts = _configurationService.Settings.MaxReconnectAttempts;
                    server.ReconnectCount = 0;
                    server.BytesSent = 0;
                    server.DroppedChunks = 0;
                    server.CurrentKbps = 0;
                }
                if (enabledCount == 1)
                    StatusMessage = $"Connecting to {enabledServers[0].Name}...";
                else if (enabledCount > 1)
                    StatusMessage = $"Connecting to {enabledCount} servers...";

                // Connect to all servers at the same time (a slow/dead server no longer delays the others)
                var results = await Task.WhenAll(enabledServers.Select(s => _streamingService.ConnectAsync(s)));
                bool anyConnected = results.Any(r => r);

                if (enabledCount > 0 && !anyConnected)
                {
                    StatusMessage = "Connection failed — check server settings";
                    var firstError = enabledServers.Select(s => s.StatusMessage).FirstOrDefault(m => !string.IsNullOrWhiteSpace(m));
                    _notifications.Notify(AppLogLevel.Error, "Could not go live", firstError ?? "No server accepted the connection.", "Broadcast");
                    RollbackStreamingStartup();
                    return;
                }

                IsStreaming = true;
                StatusMessage = enabledCount == 0 ? "Live (no stream servers enabled)" : "Live";
                int connectedCount = results.Count(r => r);
                _notifications.Notify(AppLogLevel.Success, "You are live",
                    enabledCount == 0 ? "Broadcasting locally — no stream servers are enabled."
                                      : $"Connected to {connectedCount} of {enabledCount} server(s).", "Broadcast");
                BeginBroadcastSession(enabledServers);

                // Send the current song title right away
                if (!string.IsNullOrWhiteSpace(CurrentMetadata) && CurrentMetadata != "Not Playing")
                    _ = _streamingService.UpdateMetadataAllAsync(CurrentMetadata);

                StartEncodedSender();
                StartStreamingTimer();

                if (AutoRecordWhenStreaming && !IsRecording)
                {
                    StartRecording();
                }
            }
            catch (Exception ex)
            {
                StatusMessage = $"Error: {ex.Message}";
                _notifications.Notify(AppLogLevel.Error, "Could not go live", ex.Message, "Broadcast");
                RollbackStreamingStartup();
            }
            finally
            {
                IsConnectingToStream = false;
            }
        }

        private void RollbackStreamingStartup()
        {
            try { StopEncodedSender(); } catch { }
            try { _audioCaptureService?.StopCapture(); } catch { }
            try { _systemAudioCaptureService?.StopCapture(); } catch { }
            lock (_systemAudioLock) { DisposeSystemAudioPipeline(); }
            try { _playlistService?.EnableStreamingMode(false); } catch { }
            try { _dualDeckService?.EnableStreamingMode(false); } catch { }
            if (StreamServers != null && _streamingService != null)
            {
                foreach (var server in StreamServers.ToList())
                {
                    try { _ = _streamingService.DisconnectAsync(server.Id); } catch { }
                }
            }
            IsStreaming = false;
            StopStreamingTimer();
        }

        public void StopStreamingCore(bool waitForDisconnect)
        {
            if (!IsStreaming && !IsConnectingToStream) return;

            IsConnectingToStream = false;
            _isReconnectingStream = false;
            _streamStopGeneration++; // invalidate in-flight reconnect status callbacks

            try
            {
                StatusMessage = "Stopping stream...";

                StopEncodedSender();

                try { _audioCaptureService?.StopCapture(); } catch { }
                try { _systemAudioCaptureService?.StopCapture(); } catch { }

                lock (_systemAudioLock)
                {
                    DisposeSystemAudioPipeline();
                }

                if (StreamServers != null && _streamingService != null)
                {
                    foreach (var server in StreamServers.ToList())
                    {
                        try
                        {
                            var disconnect = _streamingService.DisconnectAsync(server.Id);
                            if (waitForDisconnect)
                                disconnect.Wait(TimeSpan.FromSeconds(5));
                        }
                        catch (Exception ex)
                        {
                            System.Diagnostics.Debug.WriteLine($"Error disconnecting server: {ex.Message}");
                        }
                    }
                }

                try
                {
                    if (_playlistService?.IsPlaying == true)
                    {
                        _playlistService.EnableStreamingMode(false);
                        _playlistService.SetVolume(MusicVolume);
                    }
                }
                catch { }

                try { _dualDeckService?.EnableStreamingMode(false); } catch { }

                SystemPeakLevel = 0;
                PeakLevel = 0;
                IsSystemAudioCapturing = false;
                IsStreaming = false;
                StopStreamingTimer();

                if (AutoRecordWhenStreaming && IsRecording)
                {
                    try { StopRecording(); } catch { }
                }

                EndBroadcastSession(_pendingStopReason ?? "Stopped by user");
                _pendingStopReason = null;
                StatusMessage = "Stream stopped";
            }
            catch (Exception ex)
            {
                StatusMessage = $"Error stopping stream: {ex.Message}";
                System.Diagnostics.Debug.WriteLine($"StopStreaming error: {ex}");
                IsStreaming = false;
                StopStreamingTimer();
            }
        }

        [RelayCommand]
        private void StopStreaming()
        {
            StopStreamingCore(waitForDisconnect: false);
        }

        [RelayCommand]
        private async void StartRecording()
        {
            try
            {
                // Get recording settings from configuration
                var recordingPath = _configurationService.Settings.RecordingPath;
                var recordingFormat = _configurationService.Settings.DefaultRecordingFormat;
                
                // Ensure recording directory exists
                if (!System.IO.Directory.Exists(recordingPath))
                {
                    System.IO.Directory.CreateDirectory(recordingPath);
                }
                
                // Get file extension based on format
                string extension = recordingFormat switch
                {
                    AudioFormat.MP3 => "mp3",
                    AudioFormat.WAV => "wav",
                    AudioFormat.FLAC => "flac",
                    _ => "wav"
                };
                
                // Get recording file name prefix from settings (default to "FCZ_Recording" if not set)
                var fileNamePrefix = !string.IsNullOrWhiteSpace(_configurationService.Settings.RecordingFileNamePrefix) 
                    ? _configurationService.Settings.RecordingFileNamePrefix 
                    : "FCZ_Recording";
                
                // Sanitize the prefix to remove invalid file name characters
                var invalidChars = System.IO.Path.GetInvalidFileNameChars();
                foreach (var c in invalidChars)
                {
                    fileNamePrefix = fileNamePrefix.Replace(c, '_');
                }
                
                var fileName = $"{fileNamePrefix}_{DateTime.Now:yyyyMMdd_HHmmss}.{extension}";
                var fullPath = System.IO.Path.Combine(recordingPath, fileName);
                
                var session = new RecordingSession
                {
                    FilePath = fullPath,
                    FileName = fileName,
                    Format = recordingFormat,
                    Bitrate = _configurationService.Settings.RecordingBitrate,
                    SampleRate = _configurationService.Settings.DefaultSampleRate
                };

                if (recordingFormat != AudioFormat.WAV && !fullPath.EndsWith(".mp3", StringComparison.OrdinalIgnoreCase))
                {
                    fullPath = System.IO.Path.ChangeExtension(fullPath, ".mp3");
                    fileName = System.IO.Path.GetFileName(fullPath);
                    session.FilePath = fullPath;
                    session.FileName = fileName;
                    session.Format = AudioFormat.MP3;
                }

                await _recordingService.StartRecordingAsync(session);
                IsRecording = true;
                var sizeHint = StreamHelpers.FormatRecordingSizeEstimate(session.Bitrate, session.Format, 2.0);
                StatusMessage = $"Recording: {fileName} ({session.Bitrate} kbps — {sizeHint})";
                _recordingStartedAt = DateTime.Now;
                _lastRecordingPath = fullPath;
                if (_currentSession != null) _currentSession.WasRecorded = true;
                _notifications.Notify(AppLogLevel.Info, "Recording started", fileName, "Recording");
                System.Diagnostics.Debug.WriteLine($"Recording started: {fullPath}");
            }
            catch (Exception ex)
            {
                StatusMessage = $"Recording Error: {ex.Message}";
                _notifications.Notify(AppLogLevel.Error, "Recording failed", ex.Message, "Recording");
                System.Diagnostics.Debug.WriteLine($"Recording error: {ex}");
            }
        }

        [RelayCommand]
        private async void StopRecording()
        {
            try
            {
                await _recordingService.StopRecordingAsync();
                IsRecording = false;
                _recordingStartedAt = null;
                StatusMessage = "Recording stopped";
                _notifications.Notify(AppLogLevel.Success, "Recording saved", System.IO.Path.GetFileName(_lastRecordingPath ?? string.Empty), "Recording");
            }
            catch (Exception ex)
            {
                StatusMessage = $"Error: {ex.Message}";
            }
        }

        [RelayCommand]
        private void AddStreamServer()
        {
            var dialog = new Views.StreamServerDialog();
            if (Application.Current?.MainWindow is Window owner && owner.IsVisible) dialog.Owner = owner;
            if (dialog.ShowDialog() == true)
            {
                StreamServers.Add(dialog.StreamServer);
                SaveSettings();
                RebuildProfileServerOptions();
                UpdateServerCounts();
                AppLog.Info("Connection", $"Added server \"{dialog.StreamServer.Name}\" ({dialog.StreamServer.EndpointDisplay})");
            }
        }

        [RelayCommand]
        private void ResetAudioEffects()
        {
            CurrentAudioEffects?.ResetAudioEffectsTabToDefaults();
            SaveSettings();
            StatusMessage = "Audio effects reset to defaults.";
        }

        [RelayCommand]
        private void ResetVoiceEffects()
        {
            CurrentAudioEffects?.ResetVoiceEffectsToDefaults();
            SaveSettings();
            StatusMessage = "Voice effects reset to defaults.";
        }

        [RelayCommand]
        private void EditServer(StreamServer server)
        {
            if (server == null) return;

            var dialog = new Views.StreamServerDialog(server);
            if (Application.Current?.MainWindow is Window owner && owner.IsVisible) dialog.Owner = owner;
            if (dialog.ShowDialog() == true)
            {
                // Server object is updated in place
                // Trigger UI update by removing and re-adding
                var index = StreamServers.IndexOf(server);
                if (index >= 0)
                {
                    StreamServers.RemoveAt(index);
                    StreamServers.Insert(index, server);
                    SaveSettings();
                    RebuildProfileServerOptions();
                    AppLog.Info("Connection", $"Updated server \"{server.Name}\"");
                }
            }
        }

        /// <summary>Set by the view: asks "Remove this server?". Return false to cancel.</summary>
        public Func<StreamServer, bool>? ConfirmRemoveServer { get; set; }

        [RelayCommand]
        public void RemoveServer(StreamServer server)
        {
            if (server == null) return;
            if (IsStreaming && server.Status == StreamStatus.Connected)
            {
                _notifications.Notify(AppLogLevel.Warning, "Server is live", "End the broadcast before removing a connected server.", "Connection", log: false);
                return;
            }
            if (ConfirmRemoveServer?.Invoke(server) == false) return;
            StreamServers.Remove(server);
            foreach (var p in StationProfiles) p.EnabledServerIds.Remove(server.Id);
            PersistProfiles();
            SaveSettings();
            RebuildProfileServerOptions();
            UpdateServerCounts();
            AppLog.Info("Connection", $"Removed server \"{server.Name}\"");
        }

        partial void OnCurrentAudioEffectsChanged(AudioEffects value)
        {
            AttachAudioEffectsHandler(value);
        }

        private void AttachAudioEffectsHandler(AudioEffects? effects)
        {
            if (_subscribedAudioEffects != null)
                _subscribedAudioEffects.PropertyChanged -= OnAudioEffectsPropertyChanged;

            _subscribedAudioEffects = effects;
            if (effects != null)
                effects.PropertyChanged += OnAudioEffectsPropertyChanged;
        }

        private void OnAudioEffectsPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            lock (_audioEffectsSaveLock)
            {
                _audioEffectsSaveTimer?.Dispose();
                _audioEffectsSaveTimer = new System.Threading.Timer(_ =>
                {
                    var app = Application.Current;
                    if (app != null && !app.Dispatcher.HasShutdownStarted)
                        app.Dispatcher.BeginInvoke(ScheduleAudioEffectsSave);
                }, null, 800, Timeout.Infinite);
            }
        }

        private void ScheduleAudioEffectsSave()
        {
            if (_disposed) return;
            try
            {
                SaveSettings();
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Audio effects auto-save failed: {ex.Message}");
            }
        }

        /// <summary>
        /// True while saved values are being copied into the view model. Without it, setting the first value
        /// (master volume) saved the defaults of every value not loaded yet, resetting mic / caller volume and effects.
        /// </summary>
        private bool _isLoadingSettings = true;

        private void SaveSettings()
        {
            if (_isLoadingSettings) return;
            _configurationService.Settings.StreamServers = new System.Collections.Generic.List<StreamServer>(StreamServers);
            _configurationService.Settings.MasterVolume = MasterVolume;
            _configurationService.Settings.MicVolume = MicVolume;
            _configurationService.Settings.MusicVolume = MusicVolume;
            _configurationService.Settings.SystemVolume = SystemVolume;
            _configurationService.Settings.IsMicMuted = IsMicMuted;
            _configurationService.Settings.IsSystemMuted = IsSystemMuted;
            _configurationService.Settings.DuckMusicWhenSpeaking = DuckMusicWhenSpeaking;
            _configurationService.Settings.SelectedDeviceName = SelectedDevice?.ProductName ?? string.Empty;
            _configurationService.Settings.CurrentAudioEffects = CurrentAudioEffects;

            // Debounced: fader drags used to rewrite settings.json on every tick
            _configurationService.RequestSave();
        }

        private void InitializeServices()
        {
            _audioCaptureService.AudioDataAvailable += OnAudioDataAvailable;
            _audioProcessingService.ProcessedAudioAvailable += OnProcessedAudioAvailable;
            _streamingService.StreamStatusChanged += OnStreamStatusChanged;
            _metadataService.MetadataChanged += OnMetadataChanged;
            _encodingService.EncodedDataAvailable += OnEncodedDataAvailable;
            _systemAudioCaptureService.AudioDataAvailable += OnSystemAudioDataAvailable;
            _systemAudioCaptureService.PeakLevelChanged += OnSystemPeakLevelChanged;
            _playlistService.PlaybackStateChanged += OnPlaylistStateChanged;
            _playlistService.TrackCompleted += OnPlaylistTrackCompleted;
        }

        private void OnPlaylistTrackCompleted(object? sender, MediaFile mediaFile)
        {
            if (mediaFile != null)
                _historyService.AddToHistory(mediaFile, "Playlist");
        }

        private void OnPlaylistStateChanged(object? sender, PlaylistPlaybackState state)
        {
            // If playlist starts playing while streaming, enable streaming mode
            // This stops local playback completely to free audio resources
            // Allows WASAPI Loopback to capture Chrome without interference
            // Enable/disable streaming mode for both playlist and decks
            if (IsStreaming)
            {
                _playlistService.EnableStreamingMode(true);
                _dualDeckService.EnableStreamingMode(true);
            }
            else
            {
                _playlistService.EnableStreamingMode(false);
                _dualDeckService.EnableStreamingMode(false);
                _playlistService.SetVolume(MusicVolume);
            }
        }

        private void DisposeSystemAudioPipeline()
        {
            _systemResampler = null;
            _systemProvider = null;
            _systemResamplerMf?.Dispose();
            _systemResamplerMf = null;
        }

        private void InitializeSystemAudioPipeline(int sampleRate)
        {
            lock (_systemAudioLock)
            {
                DisposeSystemAudioPipeline();

                var captureFormat = _systemAudioCaptureService.WaveFormat;
                if (captureFormat == null)
                    return;

                _systemProvider = new BufferedWaveProvider(captureFormat)
                {
                    DiscardOnBufferOverflow = true,
                    BufferDuration = TimeSpan.FromSeconds(SystemBufferSeconds)
                };

                var targetFormat = WaveFormat.CreateIeeeFloatWaveFormat(sampleRate, 2);
                _systemResamplerMf = new MediaFoundationResampler(_systemProvider, targetFormat)
                {
                    ResamplerQuality = 60
                };
                _systemResampler = _systemResamplerMf.ToSampleProvider();
            }
        }

        private void StartEncodedSender()
        {
            // Audio now goes straight from the encoder into each server's own send queue
            // (see StreamingService.BroadcastAudio), so no shared polling loop is needed.
            StopEncodedSender();
        }

        private void StopEncodedSender()
        {
            try
            {
                _encodedSenderCts?.Cancel();
                _encodedSenderTask?.Wait(TimeSpan.FromSeconds(2));
            }
            catch { }
            finally
            {
                _encodedSenderCts?.Dispose();
                _encodedSenderCts = null;
                _encodedSenderTask = null;
                while (_encodedSendQueue.TryDequeue(out _)) { }
            }
        }
        private async Task PrefillSystemAudioBufferAsync(int minimumMilliseconds)
        {
            var captureFormat = _systemAudioCaptureService.WaveFormat;
            if (captureFormat == null)
                return;

            int minBytes = (int)(captureFormat.AverageBytesPerSecond * (minimumMilliseconds / 1000.0));
            if (minBytes < 1)
                minBytes = 1;

            for (int attempt = 0; attempt < 30; attempt++)
            {
                await Task.Delay(50);
                lock (_systemAudioLock)
                {
                    if (_systemProvider != null && _systemProvider.BufferedBytes >= minBytes)
                        return;
                }
            }
        }

        private void OnSystemAudioDataAvailable(object? sender, SystemAudioChunk chunk)
        {
            if (chunk.Count <= 0) return;
            lock (_systemAudioLock)
            {
                _systemProvider?.AddSamples(chunk.Buffer, 0, chunk.Count);
            }
        }

        private void OnSystemPeakLevelChanged(object? sender, float peak)
        {
            var app = Application.Current;
            if (app == null || app.Dispatcher.HasShutdownStarted || _disposed)
                return;

            app.Dispatcher.InvokeAsync(() =>
            {
                if (_disposed) return;
                SystemPeakLevel = peak;
                IsSystemAudioCapturing = peak > 0.001f;
            }, System.Windows.Threading.DispatcherPriority.Background);
        }

        private void OnAudioDataAvailable(object? sender, float[] audioData)
        {
            if (_disposed || audioData == null || audioData.Length == 0) return;

            try
            {
                // PERFORMANCE FIX: Reuse buffers to prevent GC pressure
                // Ensure buffers are large enough (resize if needed, but this should be rare)
                if (_musicDataBuffer.Length < audioData.Length)
                {
                    _musicDataBuffer = new float[audioData.Length];
                    _systemDataBuffer = new float[audioData.Length];
                    _micOnlyBuffer = new float[audioData.Length];
                }
                
                // Clear only what this frame needs (CPU)
                int length = audioData.Length;
                Array.Clear(_musicDataBuffer, 0, length);
                if (IsStreaming && IsCallerShowMode)
                    Array.Clear(_systemDataBuffer, 0, length);

                // ========== STEP 1: MIC-ONLY PROCESSING (before deck read so duck applies same frame) ==========
                float micTarget = IsMicMuted ? 0f : MicVolume;
                if (micTarget <= 0f && _micGainApplied <= 0.0001f)
                {
                    // Fully muted (after the fade-out finished): skip heavy mic DSP — big CPU save on long streams
                    _micGainApplied = 0f;
                    Array.Clear(_micOnlyBuffer, 0, length);
                    UpdateMusicDucking(_micOnlyBuffer, length);
                }
                else
                {
                    Array.Copy(audioData, _micOnlyBuffer, length);
                    DetectMicInputClipping(audioData, length);

                    // Duck from RAW mic before leveler/EQ
                    UpdateMusicDucking(_micOnlyBuffer, length);

                    var micEffects = CurrentAudioEffects ?? _finalMixEffects;
                    _audioProcessingService.ApplyMicDynamicsOnly(_micOnlyBuffer, length, micEffects);

                    if (CurrentAudioEffects != null &&
                        (CurrentAudioEffects.EchoEnabled ||
                         CurrentAudioEffects.BassBoostEnabled ||
                         CurrentAudioEffects.PitchShiftEnabled ||
                         CurrentAudioEffects.RoboticVoiceEnabled ||
                         CurrentAudioEffects.RadioEffectEnabled))
                        _audioProcessingService.ApplyVoiceEffectsOnly(_micOnlyBuffer, length, CurrentAudioEffects);

                    // Mic fader + mute as a short ramp: no click when muting mid-word, no zipper on fader moves
                    _micGainApplied = Helpers.AudioDsp.ApplyGainRamp(_micOnlyBuffer, 0, length, _micGainApplied, micTarget);
                    _audioProcessingService.ApplyMicLimiter(_micOnlyBuffer, length);
                }

                if (_monitorActive)
                    _audioTools.FeedMonitor(_micOnlyBuffer, length);

                // Get music from decks (each deck: slider volume × auto-duck multiplier)
                int musicRead = 0;
                try
                {
                    musicRead = _dualDeckService.GetAudioData(_musicDataBuffer, 0, audioData.Length, _configurationService.Settings.DefaultSampleRate);
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine($"Deck read error: {ex.Message}");
                }

                // Get system audio data (captures Chrome, browser, other apps)
                // Note: Only capture in Caller Show mode
                // In Normal Show mode, this is skipped to allow local playback
            int systemRead = 0;

                if (IsStreaming && IsCallerShowMode)
                {
                    try
                    {
                        lock (_systemAudioLock)
                        {
                            if (_systemResampler != null)
                                systemRead = _systemResampler.Read(_systemDataBuffer, 0, audioData.Length);
                        }
                    }
                    catch (Exception ex)
                    {
                        System.Diagnostics.Debug.WriteLine($"System audio read error: {ex.Message}");
                    }
                }

                // Calculate peak for Chrome audio (BEFORE any effects or mixing)
                // This shows the RAW Chrome audio level for diagnostic purposes
                // PERFORMANCE FIX: Throttle UI updates to max 10 per second (was causing UI thread flooding)
                if (systemRead > 0)
                {
                    float chromePeak = 0;
                    for (int i = 0; i < systemRead; i++)
                    {
                        float abs = Math.Abs(_systemDataBuffer[i]);
                        if (abs > chromePeak) chromePeak = abs;
                    }
                    // Throttle UI updates to prevent flooding the UI thread
                    var now = DateTime.UtcNow;
                    if (chromePeak > 0.001f && (now - _lastPeakUpdate).TotalMilliseconds > 100)
                    {
                        _lastPeakUpdate = now;
                        var app = Application.Current;
                        if (app != null && !app.Dispatcher.HasShutdownStarted)
                        {
                            app.Dispatcher.InvokeAsync(() =>
                            {
                                if (_disposed || app.Dispatcher.HasShutdownStarted) return;
                                SystemPeakLevel = chromePeak;
                                IsSystemAudioCapturing = true;
                            }, System.Windows.Threading.DispatcherPriority.Background);
                        }
                    }
                }

                float micStreamPeak = 0f;

                // ========== STEP 2: MIX ALL AUDIO SOURCES ==========
                // Linear sum; peaks are handled by the master lookahead limiter, never by clipping here.
                float systemGain = IsSystemMuted ? 0f : SystemVolume * SystemMixGain;
                for (int i = 0; i < length; i++)
                {
                    float micSample = _micOnlyBuffer[i];
                    float musicSample = (i < musicRead) ? _musicDataBuffer[i] : 0f;
                    float systemSample = (i < systemRead) ? _systemDataBuffer[i] * systemGain : 0f;

                    audioData[i] = micSample + musicSample + systemSample;

                    float absMic = Math.Abs(micSample);
                    if (absMic > micStreamPeak)
                        micStreamPeak = absMic;
                }

                UpdateMicStreamPeakLevel(micStreamPeak);

                // ========== STEP 3: MASTER CHAIN (EQ + always-on -1 dBFS limiter) ==========
                if (CurrentAudioEffects != null)
                {
                    _finalMixEffects.EqualizerEnabled = CurrentAudioEffects.EqualizerEnabled;
                    _finalMixEffects.EqualizerBands = CurrentAudioEffects.EqualizerBands;
                }
                else
                {
                    _finalMixEffects.EqualizerEnabled = false;
                }

                _finalMixEffects.CompressorEnabled = false;
                _finalMixEffects.LimiterEnabled = false;
                _finalMixEffects.NormalizationEnabled = false;
                _finalMixEffects.NoiseGateEnabled = false;
                _finalMixEffects.EchoEnabled = false;
                _finalMixEffects.BassBoostEnabled = false;
                _finalMixEffects.PitchShiftEnabled = false;
                _finalMixEffects.RoboticVoiceEnabled = false;
                _finalMixEffects.RadioEffectEnabled = false;

                // Master volume is applied (ramped) BEFORE the master limiter, so it can never clip the output
                _audioProcessingService.ProcessAudio(audioData, _finalMixEffects, MasterVolume);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Audio mixing error: {ex.Message}");
                // Fill with silence on error to maintain stream continuity
                for (int i = 0; i < audioData.Length; i++)
                {
                    audioData[i] = 0;
                }
            }
        }

        /// <summary>
        /// Raw input at full scale means Windows/driver gain is too high; that clipping happens before
        /// the app and cannot be repaired, so surface it to the user for ~2 seconds.
        /// </summary>
        private void DetectMicInputClipping(float[] raw, int length)
        {
            if (IsMicMuted) return;

            int clipped = 0;
            for (int i = 0; i < length; i++)
            {
                if (Math.Abs(raw[i]) >= 0.985f && ++clipped >= 3)
                    break;
            }

            var now = DateTime.UtcNow;
            if (clipped >= 3)
                _micClipUntil = now.AddSeconds(2);

            bool clipping = now < _micClipUntil;
            if (clipping == _micClipShown) return;
            _micClipShown = clipping;
            if (clipping && (now - _lastClipLog).TotalSeconds > 30)
            {
                _lastClipLog = now;
                AppLog.Warn("Audio", "Microphone input is clipping before it reaches FCZBroadcaster — lower the mic level in Windows Sound settings");
            }

            var app = Application.Current;
            if (app == null || app.Dispatcher.HasShutdownStarted || _disposed) return;
            app.Dispatcher.InvokeAsync(() =>
            {
                if (!_disposed) IsMicInputClipping = clipping;
            }, System.Windows.Threading.DispatcherPriority.Background);
        }

        /// <summary>
        /// FCZcaster mobile auto-duck: when mic RMS exceeds voice threshold, smoothly drop each deck
        /// to ~12% of its slider volume (via DeckPlayer volume × duck multiplier).
        /// </summary>
        private void UpdateMusicDucking(float[] micBuffer, int length)
        {
            if (!DuckMusicWhenSpeaking || IsMicMuted || length <= 0)
            {
                _voiceDuckLatched = false;
                if (_musicDuckMultiplier != 1.0f)
                {
                    _musicDuckMultiplier = 1.0f;
                    try { _dualDeckService.SetDuckMultiplier(1.0f); } catch { }
                    var appReset = Application.Current;
                    if (appReset != null && !appReset.Dispatcher.HasShutdownStarted)
                    {
                        appReset.Dispatcher.InvokeAsync(() =>
                        {
                            if (!_disposed) MusicDuckMultiplierDisplay = 1.0f;
                        }, System.Windows.Threading.DispatcherPriority.Background);
                    }
                }
                return;
            }

            double sum = 0;
            for (int i = 0; i < length; i++)
            {
                float s = micBuffer[i];
                sum += s * s;
            }
            float micRms = (float)Math.Sqrt(sum / length);
            // Hysteresis: open duck on real speech, hold until level falls clearly
            if (!_voiceDuckLatched && micRms > VoiceThreshold)
                _voiceDuckLatched = true;
            else if (_voiceDuckLatched && micRms < VoiceHangThreshold)
                _voiceDuckLatched = false;

            float target = _voiceDuckLatched ? DuckLevel : 1.0f;
            float step = _voiceDuckLatched ? DuckAttack : DuckRelease;
            _musicDuckMultiplier += (target - _musicDuckMultiplier) * step;

            try { _dualDeckService.SetDuckMultiplier(_musicDuckMultiplier); } catch { }

            var now = DateTime.UtcNow;
            if ((now - _lastPeakUpdate).TotalMilliseconds > 100 &&
                Math.Abs(MusicDuckMultiplierDisplay - _musicDuckMultiplier) > 0.02f)
            {
                float duckUi = _musicDuckMultiplier;
                var app = Application.Current;
                if (app != null && !app.Dispatcher.HasShutdownStarted)
                {
                    app.Dispatcher.InvokeAsync(() =>
                    {
                        if (_disposed) return;
                        MusicDuckMultiplierDisplay = duckUi;
                    }, System.Windows.Threading.DispatcherPriority.Background);
                }
            }

        }

        private void OnProcessedAudioAvailable(object? sender, float[] audioData)
        {
            // Master volume is already applied inside the master chain (before the limiter).
            UpdateOutputMeters(audioData);

            // Encode audio (mono stream = L/R folded down; recordings stay stereo)
            if (_streamChannels == 1)
            {
                int frames = audioData.Length / 2;
                if (_monoBuffer.Length < frames) _monoBuffer = new float[frames];
                for (int i = 0; i < frames; i++)
                    _monoBuffer[i] = (audioData[2 * i] + audioData[2 * i + 1]) * 0.5f;
                _encodingService.EncodeAudio(_monoBuffer, frames);
            }
            else
            {
                _encodingService.EncodeAudio(audioData);
            }
            
            if (IsRecording)
            {
                _recordingService.WriteAudioData(audioData);
            }
        }

        private void OnEncodedDataAvailable(object? sender, byte[] encodedData)
        {
            if (_disposed || !IsStreaming || encodedData == null || encodedData.Length == 0)
                return;

            try
            {
                // Each server has its own bounded send queue inside the streaming service
                _streamingService.BroadcastAudio(encodedData);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Error queueing audio data: {ex.Message}");
            }
        }

        private void UpdateMicStreamPeakLevel(float peak)
        {
            var now = DateTime.UtcNow;
            if ((now - _lastMicPeakUpdate).TotalMilliseconds < 100)
                return;

            _lastMicPeakUpdate = now;

            var app = Application.Current;
            if (app == null || app.Dispatcher.HasShutdownStarted || _disposed)
                return;

            app.Dispatcher.InvokeAsync(() =>
            {
                if (_disposed) return;
                PeakLevel = peak;
            }, System.Windows.Threading.DispatcherPriority.Background);
        }

        private void OnStreamStatusChanged(object? sender, StreamServer server)
        {
            // May arrive from send/reconnect background threads — marshal to UI
            var app = Application.Current;
            if (app?.Dispatcher == null || app.Dispatcher.HasShutdownStarted)
                return;

            int gen = _streamStopGeneration;
            app.Dispatcher.InvokeAsync(() =>
            {
                if (_disposed || gen != _streamStopGeneration)
                    return;

                string detail = string.IsNullOrWhiteSpace(server.StatusMessage)
                    ? server.Status.ToString()
                    : server.StatusMessage;
                StatusMessage = $"{server.Name}: {detail}";

                if (!IsStreaming && !IsConnectingToStream)
                    return;

                NotifyServerStatus(server);

                switch (server.Status)
                {
                    case StreamStatus.Connected:
                        _isReconnectingStream = false;
                        OnPropertyChanged(nameof(BroadcastIndicatorText));
                        StatusMessage = "Live";
                        break;

                    case StreamStatus.Reconnecting:
                    case StreamStatus.Connecting:
                        _isReconnectingStream = true;
                        OnPropertyChanged(nameof(BroadcastIndicatorText));
                        break;

                    case StreamStatus.Error:
                        {
                            bool stillUp = StreamServers.Any(s =>
                                s.IsEnabled &&
                                (s.Status == StreamStatus.Connected ||
                                 s.Status == StreamStatus.Reconnecting ||
                                 s.Status == StreamStatus.Connecting));

                            if (!stillUp)
                            {
                                _isReconnectingStream = false;
                                _pendingStopReason = $"All servers offline — {detail}";
                                // Tear down capture/timer/LIVE so UI matches real connection state
                                StopStreamingCore(waitForDisconnect: false);
                                StatusMessage = $"Offline — {detail}";
                            }
                            break;
                        }

                    case StreamStatus.Disconnected:
                        // Intentional Stop already clears LIVE; ignore echo from DisconnectAsync.
                        // If a remote drop reported Disconnected with no active servers, go offline.
                        if (IsStreaming && !_isReconnectingStream &&
                            !_streamingService.GetActiveStreams().Any() &&
                            !StreamServers.Any(s =>
                                s.IsEnabled &&
                                (s.Status == StreamStatus.Connected ||
                                 s.Status == StreamStatus.Reconnecting ||
                                 s.Status == StreamStatus.Connecting)))
                        {
                            _pendingStopReason = "Stream disconnected by server";
                            StopStreamingCore(waitForDisconnect: false);
                            StatusMessage = "Stream disconnected";
                        }
                        break;
                }
            }, System.Windows.Threading.DispatcherPriority.Normal);
        }

        partial void OnMicVolumeChanged(float value)
        {
            if (value < 0f || value > 2f)
            {
                MicVolume = Math.Clamp(value, 0f, 2f);
                return;
            }
            SaveSettings();
        }

        partial void OnDuckMusicWhenSpeakingChanged(bool value)
        {
            if (!value)
            {
                _voiceDuckLatched = false;
                _musicDuckMultiplier = 1.0f;
                try { _dualDeckService.SetDuckMultiplier(1.0f); } catch { }
                MusicDuckMultiplierDisplay = 1.0f;
            }
            SaveSettings();
        }

        partial void OnIsMicMutedChanged(bool value)
        {
            _audioCaptureService.SetMute(value);
            if (value)
            {
                PeakLevel = 0;
                _voiceDuckLatched = false;
                _musicDuckMultiplier = 1.0f;
                try { _dualDeckService.SetDuckMultiplier(1.0f); } catch { }
                MusicDuckMultiplierDisplay = 1.0f;
            }
            SaveSettings();
        }

        private void OnStreamingTimerTick(object? sender, EventArgs e)
        {
            if (_streamingStartTime.HasValue && IsStreaming)
            {
                StreamingDuration = DateTime.Now - _streamingStartTime.Value;
                FormattedStreamingDuration = StreamingDuration.ToString(@"hh\:mm\:ss");
            }
        }

        /// <summary>
        /// Starts streaming duration timer and periodic memory cleanup (prevents 1-hour freeze)
        /// </summary>
        private void StartStreamingTimer()
        {
            try
            {
                // Initialize streaming start time
                _streamingStartTime = DateTime.Now;
                StreamingDuration = TimeSpan.Zero; // Use property instead of field
                FormattedStreamingDuration = "00:00:00";
                _cleanupCycleCount = 0;
                
                // Stop existing timer if running
                if (_streamingTimer != null)
                {
                    _streamingTimer.Tick -= OnStreamingTimerTick;
                    _streamingTimer.Stop();
                }

                // Start streaming duration timer (updates every second)
                _streamingTimer = new System.Windows.Threading.DispatcherTimer
                {
                    Interval = TimeSpan.FromSeconds(1)
                };
                _streamingTimer.Tick += OnStreamingTimerTick;
                _streamingTimer.Start();
                
                // CRITICAL: Start memory cleanup timer (runs every 10 minutes)
                // This prevents the 1-hour freeze by clearing accumulated resources
                _memoryCleanupTimer?.Dispose();
                _memoryCleanupTimer = new System.Threading.Timer(
                    callback: _ => PeriodicMemoryCleanup(),
                    state: null,
                    dueTime: TimeSpan.FromMinutes(10), // First cleanup at 10 minutes
                    period: TimeSpan.FromMinutes(10)    // Then every 10 minutes
                );
                
                System.Diagnostics.Debug.WriteLine("✅ Streaming timers started (duration + memory cleanup every 10min)");
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"⚠️ Error starting streaming timers: {ex.Message}");
            }
        }

        /// <summary>
        /// Stops all streaming timers
        /// </summary>
        private void StopStreamingTimer()
        {
            try
            {
                // Stop duration timer
                if (_streamingTimer != null)
                {
                    _streamingTimer.Tick -= OnStreamingTimerTick;
                    _streamingTimer.Stop();
                    _streamingTimer = null;
                }
                
                // Stop memory cleanup timer
                _memoryCleanupTimer?.Dispose();
                _memoryCleanupTimer = null;
                
                // Reset state
                _streamingStartTime = null;
                StreamingDuration = TimeSpan.Zero;
                FormattedStreamingDuration = "00:00:00";
                
                System.Diagnostics.Debug.WriteLine("✅ Streaming timers stopped and disposed");
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"⚠️ Error stopping streaming timers: {ex.Message}");
            }
        }
        
        /// <summary>
        /// CRITICAL: Periodic memory cleanup to prevent 1-hour freeze
        /// Runs every 10 minutes during streaming
        /// </summary>
        private void PeriodicMemoryCleanup()
        {
            try
            {
                _cleanupCycleCount++;
                System.Diagnostics.Debug.WriteLine($"\n🧹 === MEMORY CLEANUP CYCLE #{_cleanupCycleCount} (Runtime: {StreamingDuration:hh\\:mm\\:ss}) ===");

                // Cap send backlog hard — prevents RAM growth on weak networks
                int droppedEncoded = 0;
                while (_encodedSendQueue.Count > MaxEncodedQueueDepth / 3 &&
                       _encodedSendQueue.TryDequeue(out _))
                {
                    droppedEncoded++;
                }
                if (droppedEncoded > 0)
                    System.Diagnostics.Debug.WriteLine($"   ✓ Dropped {droppedEncoded} stale encoded audio chunks");

                lock (_systemAudioLock)
                {
                    if (_systemProvider != null &&
                        _systemProvider.BufferedBytes > _systemProvider.WaveFormat.AverageBytesPerSecond)
                    {
                        // Keep at most ~1s of loopback — was allowing multi-second growth
                        _systemProvider.ClearBuffer();
                        System.Diagnostics.Debug.WriteLine("   ✓ Cleared oversized system audio buffer");
                    }
                }

                var memMb = GC.GetTotalMemory(false) / 1024 / 1024;
                System.Diagnostics.Debug.WriteLine($"   ✓ Managed memory ~{memMb}MB");

                // Light GC every cycle; fuller every ~30 min
                GC.Collect(0, GCCollectionMode.Optimized, blocking: false);
                if (_cleanupCycleCount % 3 == 0)
                {
                    GC.Collect(1, GCCollectionMode.Optimized, blocking: false);
                    System.Diagnostics.Debug.WriteLine("   ✓ Gen-1 GC requested");
                }

                System.Diagnostics.Debug.WriteLine($"🧹 === CLEANUP CYCLE #{_cleanupCycleCount} COMPLETE ===\n");
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"⚠️ Error in periodic memory cleanup: {ex.Message}");
                // Continue streaming even if cleanup fails
            }
        }

        partial void OnMusicVolumeChanged(float value)
        {
            // When streaming, local playback is muted (so system audio doesn't capture it)
            // MusicVolume only affects the direct playlist audio going to stream
            if (!IsStreaming)
            {
                // When not streaming, update local playback volume normally
            _playlistService.SetVolume(value);
            }
            // Note: When streaming, MusicVolume is applied in OnAudioDataAvailable()
            // to the direct file reading, not to local playback
            SaveSettings();
        }

        partial void OnMasterVolumeChanged(float value)
        {
            SaveSettings();
        }

        partial void OnSystemVolumeChanged(float value)
        {
            // SystemVolume controls Chrome/browser audio from system loopback
            // Playlist is NOT included (it's muted locally and sent via direct reading)
            SaveSettings();
        }

        partial void OnSelectedDeviceChanged(CaptureDeviceInfo? value)
        {
            SaveSettings();
            if (IsStreaming && value != null)
                RestartMicCapture();
        }

        /// <summary>
        /// Re-scan Windows recording devices (call when USB mic plugged/unplugged).
        /// </summary>
        public void RefreshAvailableInputDevices()
        {
            var dispatcher = Application.Current?.Dispatcher;
            if (dispatcher != null && !dispatcher.CheckAccess())
            {
                dispatcher.Invoke(RefreshAvailableInputDevices);
                return;
            }

            var previousName = SelectedDevice?.ProductName;
            var previousId = SelectedDevice?.DeviceId;
            var devices = _audioCaptureService.GetAvailableInputDevices().ToList();
            ReportDeviceChanges(devices, previousId, previousName);

            AvailableDevices.Clear();
            foreach (var device in devices)
                AvailableDevices.Add(device);

            if (AvailableDevices.Count == 0)
            {
                SelectedDevice = null;
                return;
            }

            CaptureDeviceInfo? match = null;
            if (!string.IsNullOrEmpty(previousId))
                match = AvailableDevices.FirstOrDefault(d => d.DeviceId == previousId);
            if (match == null && !string.IsNullOrEmpty(previousName))
                match = AvailableDevices.FirstOrDefault(d => d.ProductName == previousName);

            SelectedDevice = match ?? AvailableDevices[0];

            if (IsStreaming)
                RestartMicCapture();
        }

        private int GetSelectedDeviceIndex()
        {
            if (AvailableDevices.Count == 0 || SelectedDevice == null)
                return 0;

            int idx = AvailableDevices.IndexOf(SelectedDevice);
            return idx >= 0 ? idx : 0;
        }

        private void RestartMicCapture()
        {
            if (!IsStreaming || AvailableDevices.Count == 0)
                return;

            try
            {
                var input = new AudioInput
                {
                    Name = SelectedDevice?.ProductName ?? "Default Microphone",
                    InputType = AudioInputType.Microphone,
                    DeviceIndex = GetSelectedDeviceIndex(),
                    DeviceId = SelectedDevice?.DeviceId ?? string.Empty
                };

                var sampleRate = _configurationService.Settings.DefaultSampleRate;
                var bufferMs = Math.Clamp(_configurationService.Settings.MicCaptureBufferMilliseconds, 20, 80);

                _audioCaptureService.StopCapture();
                _audioCaptureService.SetInputVolume(1.0f);
                _audioProcessingService.Configure(sampleRate);
                _audioCaptureService.StartCapture(input, sampleRate, bufferMs);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"RestartMicCapture failed: {ex.Message}");
            }
        }

        private void OnMetadataChanged(object? sender, string metadata)
        {
            var app = Application.Current;
            if (app != null && !app.Dispatcher.CheckAccess())
                app.Dispatcher.InvokeAsync(() => { if (!_disposed) CurrentMetadata = metadata; });
            else
                CurrentMetadata = metadata;

            // Push "now playing" to listeners' players (Icecast/Shoutcast admin API)
            if (IsStreaming && !string.IsNullOrWhiteSpace(metadata))
                _ = _streamingService.UpdateMetadataAllAsync(metadata);
        }

        private string _lastNowPlaying = string.Empty;

        private void PushNowPlaying(MediaFile? track)
        {
            if (track == null) return;
            if (IsNowPlayingLocked) return; // DJ locked a custom title (e.g. their name) — keep it
            string title = BuildStreamTitle(track);
            if (string.IsNullOrWhiteSpace(title) || title == _lastNowPlaying) return;
            _lastNowPlaying = title;
            _ = _metadataService.UpdateCustomMetadataAsync(title);
        }

        private static string BuildStreamTitle(MediaFile track)
        {
            string artist = (track.Artist ?? string.Empty).Trim();
            string title = (track.Title ?? string.Empty).Trim();
            if (artist.Length > 0 && title.Length > 0) return $"{artist} - {title}";
            if (title.Length > 0) return title;
            string name = !string.IsNullOrWhiteSpace(track.FileName) ? track.FileName : track.FilePath;
            return System.IO.Path.GetFileNameWithoutExtension(name ?? string.Empty).Trim();
        }

        private void OnDeckPlaybackStateChanged(DeckViewModel deck, DeckViewModel otherDeck)
        {
            // This is called when IsPlaying property changes
            // We'll handle auto-play in the PlaybackStateChanged events instead
        }

        private void OnDeck1StateChanged(object? sender, DeckPlaybackState state)
        {
            if (state == DeckPlaybackState.Playing)
                PushNowPlaying(_dualDeckService.Deck1.CurrentTrack);
            _ = HandleDeckTrackFinishedAsync(Deck1ViewModel, Deck2ViewModel, state);
        }

        private void OnDeck2StateChanged(object? sender, DeckPlaybackState state)
        {
            if (state == DeckPlaybackState.Playing)
                PushNowPlaying(_dualDeckService.Deck2.CurrentTrack);
            _ = HandleDeckTrackFinishedAsync(Deck2ViewModel, Deck1ViewModel, state);
        }

        private IDeckPlayer GetDeckPlayer(DeckViewModel deck) =>
            ReferenceEquals(deck, Deck1ViewModel) ? _dualDeckService.Deck1 : _dualDeckService.Deck2;

        private async Task HandleDeckTrackFinishedAsync(DeckViewModel finishedDeck, DeckViewModel otherDeck, DeckPlaybackState state)
        {
            var player = GetDeckPlayer(finishedDeck);
            System.Diagnostics.Debug.WriteLine($"[{DateTime.Now:HH:mm:ss.fff}] {finishedDeck.DeckName} state={state}, HasTrack={finishedDeck.CurrentTrack != null}, naturalEnd={player.LastStopWasTrackEnd}, repeatRestart={finishedDeck.IsRepeatRestarting}");

            if (state != DeckPlaybackState.Stopped || finishedDeck.CurrentTrack == null)
                return;

            if (finishedDeck.IsRepeatRestarting)
                return;

            await _autoDjGate.WaitAsync();
            lock (_autoDjLock) { _isAutoDjRunning = true; }
            try
            {
                // Re-check after waiting: the other deck's handler may already have restarted this deck.
                if (player.IsPlaying || finishedDeck.CurrentTrack == null)
                {
                    player.ClearLastStopWasTrackEnd();
                    return;
                }

                bool trackEndedNaturally = player.LastStopWasTrackEnd;
                if (!trackEndedNaturally)
                {
                    var trackDuration = finishedDeck.CurrentTrack.Duration;
                    var currentPos = player.CurrentPosition;
                    trackEndedNaturally = trackDuration > TimeSpan.Zero &&
                                          (currentPos >= trackDuration - TimeSpan.FromMilliseconds(1000) || currentPos >= trackDuration);
                }

                player.ClearLastStopWasTrackEnd();

                if (!trackEndedNaturally)
                {
                    System.Diagnostics.Debug.WriteLine($"[{DateTime.Now:HH:mm:ss.fff}] {finishedDeck.DeckName} manual stop — skip repeat/auto-DJ");
                    return;
                }

                if (finishedDeck.IsRepeatEnabled && finishedDeck.CurrentTrack != null)
                {
                    // Normally repeat loops gaplessly inside the player; this covers Repeat switched on
                    // during the last seconds of a song.
                    System.Diagnostics.Debug.WriteLine($"[{DateTime.Now:HH:mm:ss.fff}] {finishedDeck.DeckName} repeat ON — replaying '{finishedDeck.CurrentTrack.Title}'");
                    await finishedDeck.ReplayCurrentTrackAsync();
                }
                else
                {
                    System.Diagnostics.Debug.WriteLine($"[{DateTime.Now:HH:mm:ss.fff}] {finishedDeck.DeckName} repeat OFF — auto-DJ (shuffle={finishedDeck.IsShuffleEnabled})");
                    await RunAutoDjAfterTrackEnd(finishedDeck, otherDeck);
                }
            }
            catch (Exception ex)
            {
                AppLog.Error("Decks", $"{finishedDeck.DeckName}: next-song handling failed", ex);
            }
            finally
            {
                lock (_autoDjLock) { _isAutoDjRunning = false; }
                _autoDjGate.Release();
            }
        }

        private static bool ShouldSkipAutoDjLoad(DeckViewModel deck) =>
            deck.IsRepeatEnabled && deck.CurrentTrack != null;

        /// <summary>
        /// Classic auto-DJ: when a deck's track ends (repeat off), pick the next queue song for the other deck,
        /// or pre-load the finished deck if the other is still playing. Works the same when both decks have repeat off.
        /// </summary>
        private async Task RunAutoDjAfterTrackEnd(DeckViewModel finishedDeck, DeckViewModel otherDeck)
        {
            if (ShouldSkipAutoDjLoad(otherDeck))
            {
                System.Diagnostics.Debug.WriteLine($"[{DateTime.Now:HH:mm:ss.fff}] Auto-DJ: {otherDeck.DeckName} repeat ON — preparing next in {finishedDeck.DeckName} only");
                if (ShouldSkipAutoDjLoad(finishedDeck))
                    return;

                var queued = await PlaylistViewModel.GetNextTrackFromQueue(finishedDeck.IsShuffleEnabled);
                if (queued != null)
                    await finishedDeck.LoadTrack(queued);
                return;
            }

            await AutoPlayNextSongInOtherDeck(finishedDeck, otherDeck);
        }

        private async Task AutoPlayNextSongInOtherDeck(DeckViewModel finishedDeck, DeckViewModel otherDeck)
        {
            System.Diagnostics.Debug.WriteLine($"[{DateTime.Now:HH:mm:ss.fff}] AutoPlayNextSongInOtherDeck START: {finishedDeck.DeckName} finished");

            if (ShouldSkipAutoDjLoad(finishedDeck))
            {
                System.Diagnostics.Debug.WriteLine($"[{DateTime.Now:HH:mm:ss.fff}] Auto-DJ: {finishedDeck.DeckName} repeat ON — skip loading new track");
                return;
            }
            
            try
            {
                // Check if the other deck's track has finished (is at the end)
                bool otherDeckHasFinishedTrack = false;
                if (otherDeck.CurrentTrack != null && !otherDeck.IsPlaying)
                {
                    var trackDuration = otherDeck.CurrentTrack.Duration;
                    var currentPos = otherDeck.CurrentPosition;
                    // If the other deck is at the end of its track, it also finished
                    otherDeckHasFinishedTrack = currentPos >= trackDuration - TimeSpan.FromMilliseconds(1000) || currentPos >= trackDuration;
                }
                
                System.Diagnostics.Debug.WriteLine($"[{DateTime.Now:HH:mm:ss.fff}] Auto-DJ: {finishedDeck.DeckName} finished. Other deck ({otherDeck.DeckName}) IsPlaying={otherDeck.IsPlaying}, HasTrack={otherDeck.CurrentTrack != null}, FinishedTrack={otherDeckHasFinishedTrack}");

                // Check if other deck is playing
                if (otherDeck.IsPlaying)
                {
                    System.Diagnostics.Debug.WriteLine($"[{DateTime.Now:HH:mm:ss.fff}] Auto-DJ: {otherDeck.DeckName} is playing, preparing next song in {finishedDeck.DeckName}");
                    
                    var nextTrack = await PlaylistViewModel.GetNextTrackFromQueue(finishedDeck.IsShuffleEnabled);
                    if (nextTrack != null && !ShouldSkipAutoDjLoad(finishedDeck))
                    {
                        System.Diagnostics.Debug.WriteLine($"[{DateTime.Now:HH:mm:ss.fff}] Auto-DJ: Got track '{nextTrack.Title}' from queue");
                        await finishedDeck.LoadTrack(nextTrack);
                        System.Diagnostics.Debug.WriteLine($"[{DateTime.Now:HH:mm:ss.fff}] Auto-DJ: Loaded {nextTrack.Title} into {finishedDeck.DeckName} (ready, NOT playing)");
                    }
                    else
                    {
                        System.Diagnostics.Debug.WriteLine($"[{DateTime.Now:HH:mm:ss.fff}] Auto-DJ: No tracks in queue");
                    }
                }
                else if (otherDeck.CurrentTrack != null && !otherDeck.IsPlaying && !otherDeckHasFinishedTrack)
                {
                    if (ShouldSkipAutoDjLoad(otherDeck))
                    {
                        System.Diagnostics.Debug.WriteLine($"[{DateTime.Now:HH:mm:ss.fff}] Auto-DJ: {otherDeck.DeckName} repeat ON — skip playing pre-loaded track");
                        return;
                    }

                    System.Diagnostics.Debug.WriteLine($"[{DateTime.Now:HH:mm:ss.fff}] Auto-DJ: Playing pre-loaded track '{otherDeck.CurrentTrack.Title}' in {otherDeck.DeckName}");
                    await otherDeck.PlayCommand.ExecuteAsync(null);
                }
                else
                {
                    System.Diagnostics.Debug.WriteLine($"[{DateTime.Now:HH:mm:ss.fff}] Auto-DJ: {otherDeck.DeckName} needs new track, loading next from queue");
                    var nextTrack = await PlaylistViewModel.GetNextTrackFromQueue(finishedDeck.IsShuffleEnabled);
                    if (nextTrack != null && !ShouldSkipAutoDjLoad(otherDeck))
                    {
                        System.Diagnostics.Debug.WriteLine($"[{DateTime.Now:HH:mm:ss.fff}] Auto-DJ: Got track '{nextTrack.Title}' from queue, loading and playing in {otherDeck.DeckName}");
                        await otherDeck.LoadTrack(nextTrack);
                        await otherDeck.PlayCommand.ExecuteAsync(null);
                        System.Diagnostics.Debug.WriteLine($"[{DateTime.Now:HH:mm:ss.fff}] Auto-DJ: Started playing {nextTrack.Title} in {otherDeck.DeckName}");
                    }
                    else
                    {
                        System.Diagnostics.Debug.WriteLine($"[{DateTime.Now:HH:mm:ss.fff}] Auto-DJ: No more tracks in queue - stopping auto-DJ");
                    }
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[{DateTime.Now:HH:mm:ss.fff}] Error in AutoPlayNextSongInOtherDeck: {ex.Message}\n{ex.StackTrace}");
            }
        }

        private void LoadDefaultConfiguration()
        {
            // Load default stream server
            var defaultServer = new StreamServer
            {
                Name = "Default Stream",
                ServerUrl = "localhost",
                Port = 8000,
                MountPoint = "/stream",
                Username = "source",
                Password = "",
                Protocol = StreamProtocol.Icecast,
                Format = AudioFormat.MP3,
                Bitrate = 128,
                IsEnabled = false
            };

            StreamServers.Add(defaultServer);
            SaveSettings();
        }

        /// <summary>Stop all local playback and capture so closing the window does not leave audio running.</summary>
        private void ShutdownAllAudio()
        {
            try { StopEncodedSender(); } catch { }

            try { _audioCaptureService?.StopCapture(); } catch { }
            try { _systemAudioCaptureService?.StopCapture(); } catch { }

            try
            {
                _dualDeckService?.Deck1?.StopAsync().Wait(TimeSpan.FromSeconds(2));
                _dualDeckService?.Deck2?.StopAsync().Wait(TimeSpan.FromSeconds(2));
            }
            catch { }

            try { _playlistService?.StopAsync().Wait(TimeSpan.FromSeconds(2)); } catch { }

            try { _dualDeckService?.Dispose(); } catch { }
            try { _playlistService?.Dispose(); } catch { }

            try
            {
                lock (_systemAudioLock)
                {
                    DisposeSystemAudioPipeline();
                }
            }
            catch { }
        }

        public void Dispose()
        {
            Dispose(true);
            GC.SuppressFinalize(this);
        }

        protected virtual void Dispose(bool disposing)
        {
            if (_disposed)
                return;

            if (disposing)
            {
                try
                {
                    lock (_audioEffectsSaveLock)
                    {
                        _audioEffectsSaveTimer?.Dispose();
                        _audioEffectsSaveTimer = null;
                    }

                    if (_subscribedAudioEffects != null)
                    {
                        _subscribedAudioEffects.PropertyChanged -= OnAudioEffectsPropertyChanged;
                        _subscribedAudioEffects = null;
                    }

                    try { SaveSettings(); } catch { }

                    StopStreamingCore(waitForDisconnect: true);

                    if (IsRecording)
                    {
                        try
                        {
                            _recordingService.StopRecordingAsync().Wait(TimeSpan.FromSeconds(3));
                            IsRecording = false;
                        }
                        catch { }
                    }

                    // Unsubscribe from all service event handlers
                    try
                    {
                        _audioCaptureService.AudioDataAvailable -= OnAudioDataAvailable;
                        _audioProcessingService.ProcessedAudioAvailable -= OnProcessedAudioAvailable;
                        _streamingService.StreamStatusChanged -= OnStreamStatusChanged;
                        _metadataService.MetadataChanged -= OnMetadataChanged;
                        _encodingService.EncodedDataAvailable -= OnEncodedDataAvailable;
                        _systemAudioCaptureService.AudioDataAvailable -= OnSystemAudioDataAvailable;
                        _systemAudioCaptureService.PeakLevelChanged -= OnSystemPeakLevelChanged;
                        _playlistService.PlaybackStateChanged -= OnPlaylistStateChanged;
                        _playlistService.TrackCompleted -= OnPlaylistTrackCompleted;
                    }
                    catch (Exception ex)
                    {
                        System.Diagnostics.Debug.WriteLine($"Error unsubscribing from services: {ex.Message}");
                    }

                    try
                    {
                        if (_deck1PropertyChangedHandler != null)
                            Deck1ViewModel.PropertyChanged -= _deck1PropertyChangedHandler;
                        if (_deck2PropertyChangedHandler != null)
                            Deck2ViewModel.PropertyChanged -= _deck2PropertyChangedHandler;

                        if (_dualDeckService != null)
                        {
                            _dualDeckService.Deck1.PlaybackStateChanged -= OnDeck1StateChanged;
                            _dualDeckService.Deck2.PlaybackStateChanged -= OnDeck2StateChanged;
                        }
                    }
                    catch (Exception ex)
                    {
                        System.Diagnostics.Debug.WriteLine($"Error unsubscribing from decks: {ex.Message}");
                    }

                    // Stop and dispose streaming timer
                    try
                    {
                        StopStreamingTimer();
                    }
                    catch (Exception ex)
                    {
                        System.Diagnostics.Debug.WriteLine($"Error stopping timer: {ex.Message}");
                    }

                    try { DisposeStudio(); } catch { }

                    ShutdownAllAudio();

                    // Clear reusable buffers
                    try
                    {
                        Array.Clear(_musicDataBuffer, 0, _musicDataBuffer.Length);
                        Array.Clear(_systemDataBuffer, 0, _systemDataBuffer.Length);
                        Array.Clear(_micOnlyBuffer, 0, _micOnlyBuffer.Length);
                    }
                    catch (Exception ex)
                    {
                        System.Diagnostics.Debug.WriteLine($"Error clearing buffers: {ex.Message}");
                    }

                    System.Diagnostics.Debug.WriteLine("MainViewModel disposed successfully");
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine($"Error in MainViewModel.Dispose: {ex.Message}");
                }
            }

            _disposed = true;
        }
    }
}

