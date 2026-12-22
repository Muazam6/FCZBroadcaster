using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Linq;
using System.Net.NetworkInformation;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FCZBroadcaster.Helpers;
using FCZBroadcaster.Models;
using FCZBroadcaster.Services.Diagnostics;
using FCZBroadcaster.Services.Studio;

namespace FCZBroadcaster.ViewModels
{
    /// <summary>
    /// v3.0 studio features: dashboard telemetry, stereo output meters, stream statistics and health,
    /// session history, station profiles, mic test / monitor, push-to-talk and notifications.
    /// The audio engine itself lives in MainViewModel.cs.
    /// </summary>
    /// <summary>Checkbox row: is this saved server part of the selected profile?</summary>
    public sealed partial class ProfileServerOption : ObservableObject
    {
        private readonly StationProfile _profile;
        public StreamServer Server { get; }

        public ProfileServerOption(StreamServer server, StationProfile profile)
        {
            Server = server;
            _profile = profile;
            _isIncluded = profile.EnabledServerIds.Contains(server.Id);
        }

        [ObservableProperty] private bool _isIncluded;

        partial void OnIsIncludedChanged(bool value)
        {
            _profile.EnabledServerIds.Remove(Server.Id);
            if (value) _profile.EnabledServerIds.Add(Server.Id);
        }
    }

    public partial class MainViewModel
    {
        private INotificationService _notifications = null!;
        private ISessionHistoryService _sessionHistory = null!;
        private IAudioToolsService _audioTools = null!;

        private int _streamChannels = 2;
        private float[] _monoBuffer = new float[4096];
        private volatile bool _monitorActive;
        private DateTime? _recordingStartedAt;
        private string? _lastRecordingPath;
        private BroadcastSession? _currentSession;
        private string? _pendingStopReason;

        private DispatcherTimer? _studioTimer;
        private DateTime _lastOutputMeterUpdate = DateTime.MinValue;
        private float _outPeakL, _outPeakR;
        private readonly Dictionary<Guid, (long Bytes, DateTime At)> _lastServerBytes = new();
        private TimeSpan _lastCpuTime;
        private DateTime _lastCpuSample = DateTime.UtcNow;
        private bool _networkWasUp = true;

        public INotificationService Notifications => _notifications;

        // ------------------------------------------------------------------ observable state

        [ObservableProperty] private float _outputPeakLeft;
        [ObservableProperty] private float _outputPeakRight;
        [ObservableProperty] private bool _isOutputClipping;

        [ObservableProperty] private int _connectedServerCount;
        [ObservableProperty] private int _enabledServerCount;
        [ObservableProperty] private string _totalKbpsText = "0 kbps";
        [ObservableProperty] private string _totalDataSentText = "0 B";
        [ObservableProperty] private string _streamHealthText = "Offline";
        /// <summary>0 = offline, 1 = good, 2 = degraded, 3 = reconnecting/problem.</summary>
        [ObservableProperty] private int _streamHealthLevel;
        [ObservableProperty] private string _encoderInfoText = string.Empty;
        [ObservableProperty] private string _recordingDurationText = "00:00:00";
        [ObservableProperty] private string _cpuText = "–";
        [ObservableProperty] private string _memoryText = "–";
        [ObservableProperty] private string _networkStatusText = "Online";
        [ObservableProperty] private bool _isNetworkAvailable = true;

        [ObservableProperty] private string _nowPlayingTitle = "Nothing playing";
        [ObservableProperty] private string _nowPlayingArtist = string.Empty;
        [ObservableProperty] private string _nowPlayingAlbum = string.Empty;
        public string NowPlayingSubtitle =>
            string.Join("  ·  ", new[] { NowPlayingArtist, NowPlayingAlbum }.Where(x => !string.IsNullOrWhiteSpace(x)));
        partial void OnNowPlayingArtistChanged(string value) => OnPropertyChanged(nameof(NowPlayingSubtitle));
        partial void OnNowPlayingAlbumChanged(string value) => OnPropertyChanged(nameof(NowPlayingSubtitle));
        [ObservableProperty] private string _nowPlayingDeck = string.Empty;
        [ObservableProperty] private double _nowPlayingProgress;
        [ObservableProperty] private string _nowPlayingTimeText = string.Empty;
        [ObservableProperty] private string _customNowPlayingText = string.Empty;

        /// <summary>
        /// Lock title: keep the custom "now playing" text (e.g. the DJ's name) on listeners' players.
        /// While on, songs starting on the decks do not replace it.
        /// </summary>
        [ObservableProperty] private bool _isNowPlayingLocked;
        private bool _loadingNowPlayingLock;

        partial void OnIsNowPlayingLockedChanged(bool value)
        {
            if (_loadingNowPlayingLock) return;
            var s = _configurationService.Settings;
            s.NowPlayingLocked = value;
            s.CustomNowPlayingText = (CustomNowPlayingText ?? string.Empty).Trim();
            _configurationService.RequestSave();

            if (value)
            {
                var text = (CustomNowPlayingText ?? string.Empty).Trim();
                if (text.Length > 0)
                {
                    if (text.Length > 255) text = text.Substring(0, 255);
                    _ = _metadataService.UpdateCustomMetadataAsync(text);
                    _notifications.Notify(AppLogLevel.Success, "Title locked",
                        $"Listeners keep seeing \"{text}\". Songs on the decks won't replace it.", "Metadata");
                }
                else
                {
                    _notifications.Notify(AppLogLevel.Info, "Title locked",
                        "The current title stays. Type a title and press Send title to change it.", "Metadata", log: false);
                }
            }
            else
            {
                // Unlocked: show the song that is playing right now
                _lastNowPlaying = string.Empty;
                var playing = _dualDeckService.Deck1.IsPlaying ? _dualDeckService.Deck1.CurrentTrack
                            : _dualDeckService.Deck2.IsPlaying ? _dualDeckService.Deck2.CurrentTrack : null;
                if (playing != null) PushNowPlaying(playing);
                _notifications.Notify(AppLogLevel.Info, "Title unlocked", "Song titles from the decks are shown again.", "Metadata", log: false);
            }
        }

        private void LoadNowPlayingLock(FCZBroadcaster.Models.Configuration.AppSettings s)
        {
            _loadingNowPlayingLock = true;
            try
            {
                CustomNowPlayingText = s.CustomNowPlayingText ?? string.Empty;
                IsNowPlayingLocked = s.NowPlayingLocked;
            }
            finally { _loadingNowPlayingLock = false; }

            // Locked title from last time is sent as soon as you go live
            var text = (CustomNowPlayingText ?? string.Empty).Trim();
            if (IsNowPlayingLocked && text.Length > 0)
                _ = _metadataService.UpdateCustomMetadataAsync(text.Length > 255 ? text.Substring(0, 255) : text);
        }

        [ObservableProperty] private bool _isPushToTalkActive;

        /// <summary>Left navigation page (0 Dashboard … 8 About).</summary>
        [ObservableProperty] private int _currentPage;
        partial void OnCurrentPageChanged(int value)
        {
            _configurationService.Settings.LastNavigationPage = value;
            _configurationService.RequestSave();
        }

        // Mic test & monitor
        [ObservableProperty] private bool _isMicTesting;
        [ObservableProperty] private float _micTestLevel;
        [ObservableProperty] private ObservableCollection<CaptureDeviceInfo> _monitorDevices = new();
        [ObservableProperty] private CaptureDeviceInfo? _selectedMonitorDevice;
        [ObservableProperty] private bool _isMicMonitorEnabled;
        [ObservableProperty] private float _micMonitorVolume = 0.8f;

        // Profiles & sessions
        [ObservableProperty] private ObservableCollection<StationProfile> _stationProfiles = new();
        [ObservableProperty] private StationProfile? _activeStationProfile;
        [ObservableProperty] private StationProfile? _selectedStationProfile;
        [ObservableProperty] private ObservableCollection<BroadcastSession> _broadcastSessions = new();

        public string BroadcastModeText => IsCallerShowMode ? "Caller show — browser audio on air" : "Normal show — decks + mic";
        public string MicStatusText => IsMicMuted ? (IsPushToTalkActive ? "PTT" : "MIC OFF") : "MIC LIVE";
        public string StationDisplayName =>
            string.IsNullOrWhiteSpace(ActiveStationProfile?.StationName) ? "FriendChatZone Radio" : ActiveStationProfile!.StationName;
        public string PushToTalkKeyText => _configurationService.Settings.HotkeyPushToTalk;
        public bool HasPushToTalk => !string.IsNullOrWhiteSpace(_configurationService.Settings.HotkeyPushToTalk);
        public bool CanEditProfiles => !IsStreaming && !IsConnectingToStream;

        partial void OnIsCallerShowModeChanged(bool value) => OnPropertyChanged(nameof(BroadcastModeText));
        partial void OnIsPushToTalkActiveChanged(bool value) => OnPropertyChanged(nameof(MicStatusText));
        partial void OnActiveStationProfileChanged(StationProfile? value) => OnPropertyChanged(nameof(StationDisplayName));

        // ------------------------------------------------------------------ setup / teardown

        private void InitializeStudio()
        {
            var s = _configurationService.Settings;

            // Profiles: create a "Default" profile from the current setup the first time v3 runs
            if (s.StationProfiles == null || s.StationProfiles.Count == 0)
            {
                var p = new StationProfile
                {
                    Name = "Default",
                    StationName = "FriendChatZone Radio",
                    EnabledServerIds = StreamServers.Where(x => x.IsEnabled).Select(x => x.Id).ToList(),
                    Bitrate = s.DefaultBitrate,
                    SampleRate = s.DefaultSampleRate,
                    Channels = s.StreamChannels == 1 ? 1 : 2
                };
                s.StationProfiles = new List<StationProfile> { p };
                s.ActiveStationProfileId = p.Id;
                _configurationService.RequestSave();
            }
            StationProfiles = new ObservableCollection<StationProfile>(s.StationProfiles);
            ActiveStationProfile = StationProfiles.FirstOrDefault(p => p.Id == s.ActiveStationProfileId) ?? StationProfiles.First();
            SelectedStationProfile = ActiveStationProfile;

            BroadcastSessions = new ObservableCollection<BroadcastSession>(_sessionHistory.Sessions);

            // Monitor
            RefreshMonitorDevices();
            IsMicMonitorEnabled = s.MicMonitorEnabled;
            MicMonitorVolume = s.MicMonitorVolume;
            _audioTools.MonitorVolume = MicMonitorVolume;
            _audioTools.MicTestLevel += OnMicTestLevel;

            _notifications.TrayNotificationsEnabled = s.ShowTrayNotifications;
            LoadNowPlayingLock(s);

            try
            {
                _networkWasUp = NetworkInterface.GetIsNetworkAvailable();
                IsNetworkAvailable = _networkWasUp;
                NetworkStatusText = _networkWasUp ? "Online" : "No network";
                NetworkChange.NetworkAvailabilityChanged += OnNetworkAvailabilityChanged;
            }
            catch { }

            _lastCpuTime = Process.GetCurrentProcess().TotalProcessorTime;
            _studioTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(1) };
            _studioTimer.Tick += (_, _) => StudioTick();
            _studioTimer.Start();

            UpdateServerCounts();
            EncoderInfoText = BuildEncoderInfo();
            AppLog.Info("App", $"Studio ready — profile \"{ActiveStationProfile?.Name}\", {StreamServers.Count} server(s), {AvailableDevices.Count} microphone(s)");
        }

        private void DisposeStudio()
        {
            try { _studioTimer?.Stop(); } catch { }
            _studioTimer = null;
            try { NetworkChange.NetworkAvailabilityChanged -= OnNetworkAvailabilityChanged; } catch { }
            try { _audioTools.MicTestLevel -= OnMicTestLevel; } catch { }
            try { _audioTools.Dispose(); } catch { }
            _monitorActive = false;
        }

        // ------------------------------------------------------------------ periodic telemetry (1 Hz, UI thread)

        private void StudioTick()
        {
            if (_disposed) return;
            try
            {
                UpdateServerStats();
                UpdateNowPlaying();

                RecordingDurationText = IsRecording && _recordingStartedAt.HasValue
                    ? (DateTime.Now - _recordingStartedAt.Value).ToString(@"hh\:mm\:ss")
                    : "00:00:00";

                using var proc = Process.GetCurrentProcess();
                var now = DateTime.UtcNow;
                var cpu = proc.TotalProcessorTime;
                double elapsed = (now - _lastCpuSample).TotalMilliseconds;
                if (elapsed > 0)
                {
                    double pct = (cpu - _lastCpuTime).TotalMilliseconds / (elapsed * Environment.ProcessorCount) * 100.0;
                    CpuText = $"{Math.Clamp(pct, 0, 100):0.0}%";
                }
                _lastCpuTime = cpu;
                _lastCpuSample = now;
                MemoryText = $"{proc.WorkingSet64 / 1048576.0:0} MB";
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Studio tick error: {ex.Message}");
            }
        }

        private void UpdateServerStats()
        {
            long totalBytes = 0;
            double totalKbps = 0;
            bool anyDropsRecently = false;
            var now = DateTime.UtcNow;

            foreach (var server in StreamServers)
            {
                var st = _streamingService.GetStats(server.Id);
                server.ReconnectCount = st.Reconnects;
                if (st.IsConnected)
                {
                    double kbps = 0;
                    if (_lastServerBytes.TryGetValue(server.Id, out var last) && st.BytesSent >= last.Bytes)
                    {
                        double secs = (now - last.At).TotalSeconds;
                        if (secs > 0.2) kbps = (st.BytesSent - last.Bytes) * 8 / 1000.0 / secs;
                    }
                    if (st.DroppedChunks > server.DroppedChunks) anyDropsRecently = true;
                    _lastServerBytes[server.Id] = (st.BytesSent, now);
                    server.BytesSent = st.BytesSent;
                    server.DroppedChunks = st.DroppedChunks;
                    server.CurrentKbps = Math.Round(kbps, 1);
                    server.UptimeText = server.Uptime.HasValue ? server.Uptime.Value.ToString(@"hh\:mm\:ss") : "--:--:--";
                    totalKbps += kbps;
                }
                else
                {
                    _lastServerBytes.Remove(server.Id);
                    if (server.CurrentKbps != 0) server.CurrentKbps = 0;
                    if (server.Status != StreamStatus.Connected) server.UptimeText = "--:--:--";
                }
                totalBytes += server.BytesSent;
            }

            UpdateServerCounts();
            TotalKbpsText = $"{totalKbps:0} kbps";
            TotalDataSentText = StreamHelpers.FormatFileSize(totalBytes);
            if (_currentSession != null) _currentSession.BytesSent = totalBytes;

            if (!IsStreaming)
            {
                StreamHealthLevel = 0;
                StreamHealthText = IsConnectingToStream ? "Connecting" : "Offline";
            }
            else if (EnabledServerCount > 0 && ConnectedServerCount == 0)
            {
                StreamHealthLevel = 3;
                StreamHealthText = "Reconnecting";
            }
            else if (anyDropsRecently || (EnabledServerCount > 0 && ConnectedServerCount < EnabledServerCount) || !IsNetworkAvailable)
            {
                StreamHealthLevel = 2;
                StreamHealthText = anyDropsRecently ? "Network slow — dropping audio" : "Degraded";
            }
            else
            {
                StreamHealthLevel = 1;
                StreamHealthText = "Excellent";
            }
        }

        private void UpdateServerCounts()
        {
            EnabledServerCount = StreamServers.Count(s => s.IsEnabled);
            ConnectedServerCount = StreamServers.Count(s => s.Status == StreamStatus.Connected);
        }

        private void UpdateNowPlaying()
        {
            DeckViewModel? deck = Deck1ViewModel.IsPlaying ? Deck1ViewModel : Deck2ViewModel.IsPlaying ? Deck2ViewModel : null;
            var track = deck?.CurrentTrack;
            if (track == null)
            {
                NowPlayingDeck = string.Empty;
                NowPlayingProgress = 0;
                NowPlayingTimeText = string.Empty;
                // Keep showing what listeners see (custom title / last title)
                NowPlayingTitle = string.IsNullOrWhiteSpace(CurrentMetadata) || CurrentMetadata == "Not Playing" ? "Nothing playing" : CurrentMetadata;
                NowPlayingArtist = string.Empty;
                NowPlayingAlbum = string.Empty;
                return;
            }

            NowPlayingDeck = deck!.DeckName;
            NowPlayingTitle = string.IsNullOrWhiteSpace(track.Title) ? System.IO.Path.GetFileNameWithoutExtension(track.FilePath) : track.Title;
            NowPlayingArtist = track.Artist ?? string.Empty;
            NowPlayingAlbum = track.Album ?? string.Empty;
            double dur = track.Duration.TotalSeconds;
            double pos = deck.CurrentPosition.TotalSeconds;
            NowPlayingProgress = dur > 0 ? Math.Clamp(pos / dur, 0, 1) : 0;
            NowPlayingTimeText = dur > 0 ? $"{deck.CurrentPosition:mm\\:ss} / {track.Duration:mm\\:ss}" : deck.CurrentPosition.ToString(@"mm\:ss");
        }

        private string BuildEncoderInfo()
        {
            var s = _configurationService.Settings;
            int br = IsStreaming && _encodingService.CurrentBitrate > 0 ? _encodingService.CurrentBitrate : s.DefaultBitrate;
            int sr = IsStreaming && _encodingService.CurrentSampleRate > 0 ? _encodingService.CurrentSampleRate : s.DefaultSampleRate;
            int ch = IsStreaming ? _streamChannels : (s.StreamChannels == 1 ? 1 : 2);
            return $"MP3 · {br} kbps CBR · {sr / 1000.0:0.#} kHz · {(ch == 1 ? "Mono" : "Stereo")}";
        }

        public void RefreshEncoderInfo() => EncoderInfoText = BuildEncoderInfo();

        // ------------------------------------------------------------------ meters (audio thread)

        private void UpdateOutputMeters(float[] interleaved)
        {
            float l = 0, r = 0;
            int n = interleaved.Length - 1;
            for (int i = 0; i < n; i += 2)
            {
                float a = Math.Abs(interleaved[i]);
                float b = Math.Abs(interleaved[i + 1]);
                if (a > l) l = a;
                if (b > r) r = b;
            }
            if (l > _outPeakL) _outPeakL = l;
            if (r > _outPeakR) _outPeakR = r;

            var now = DateTime.UtcNow;
            if ((now - _lastOutputMeterUpdate).TotalMilliseconds < 50) return;
            _lastOutputMeterUpdate = now;
            float pl = _outPeakL, pr = _outPeakR;
            _outPeakL = _outPeakR = 0;

            var app = Application.Current;
            if (app == null || app.Dispatcher.HasShutdownStarted || _disposed) return;
            app.Dispatcher.BeginInvoke(() =>
            {
                if (_disposed) return;
                OutputPeakLeft = pl;
                OutputPeakRight = pr;
                IsOutputClipping = pl >= 0.989f || pr >= 0.989f;
            }, DispatcherPriority.Background);
        }

        // ------------------------------------------------------------------ broadcast sessions

        private void ApplyStationAndReconnectSettings()
        {
            var s = _configurationService.Settings;
            _streamingService.ConfigureStation(StationIdentity.From(ActiveStationProfile));
            _streamingService.ConfigureReconnect(s.AutoReconnect, s.MaxReconnectAttempts, Math.Max(1, s.ReconnectDelay));
        }

        private void BeginBroadcastSession(IEnumerable<StreamServer> servers)
        {
            _currentSession = new BroadcastSession
            {
                StartedAt = DateTime.Now,
                ProfileName = ActiveStationProfile?.Name ?? string.Empty,
                Servers = string.Join(", ", servers.Select(x => x.Name)),
                Bitrate = _encodingService.CurrentBitrate,
                SampleRate = _encodingService.CurrentSampleRate,
                Channels = _streamChannels,
                WasRecorded = IsRecording
            };
            EncoderInfoText = BuildEncoderInfo();
            AppLog.Success("Broadcast", $"ON AIR — {_currentSession.FormatText} → {(_currentSession.Servers.Length > 0 ? _currentSession.Servers : "no servers")}");
            OnPropertyChanged(nameof(CanEditProfiles));

            if (IsMicMonitorEnabled) StartMonitor();
        }

        private void EndBroadcastSession(string reason)
        {
            StopMonitor();
            OnPropertyChanged(nameof(CanEditProfiles));
            EncoderInfoText = BuildEncoderInfo();
            var session = _currentSession;
            _currentSession = null;
            if (session == null) return;

            session.EndedAt = DateTime.Now;
            session.EndReason = reason;
            session.Reconnects = StreamServers.Sum(x => x.ReconnectCount);
            session.BytesSent = Math.Max(session.BytesSent, StreamServers.Sum(x => x.BytesSent));
            _sessionHistory.Add(session);
            BroadcastSessions.Insert(0, session);
            AppLog.Info("Broadcast", $"OFF AIR after {session.DurationText} — {reason} ({session.DataText} sent, {session.Reconnects} reconnect(s))");
            if (!reason.StartsWith("Stopped by user", StringComparison.Ordinal))
                _notifications.Notify(AppLogLevel.Error, "Broadcast ended", reason, "Broadcast", log: false);
        }

        [RelayCommand]
        private void ClearSessionHistory()
        {
            _sessionHistory.Clear();
            BroadcastSessions.Clear();
            AppLog.Info("History", "Session history cleared");
        }

        // ------------------------------------------------------------------ notifications

        private readonly Dictionary<Guid, StreamStatus> _lastNotifiedStatus = new();

        private void NotifyServerStatus(StreamServer server)
        {
            _lastNotifiedStatus.TryGetValue(server.Id, out var prev);
            if (prev == server.Status) return;
            _lastNotifiedStatus[server.Id] = server.Status;

            switch (server.Status)
            {
                case StreamStatus.Reconnecting when prev == StreamStatus.Connected:
                    _notifications.Notify(AppLogLevel.Warning, $"{server.Name}: connection lost", "Reconnecting automatically…", "Connection", log: false);
                    break;
                case StreamStatus.Connected when prev == StreamStatus.Reconnecting:
                    _notifications.Notify(AppLogLevel.Success, $"{server.Name}: reconnected", "Back on air.", "Connection", log: false);
                    break;
                case StreamStatus.Error when IsStreaming:
                    _notifications.Notify(AppLogLevel.Error, $"{server.Name}: offline", server.StatusMessage ?? "Connection failed", "Connection", log: false);
                    break;
            }
            UpdateServerCounts();
        }

        private void OnNetworkAvailabilityChanged(object? sender, NetworkAvailabilityEventArgs e)
        {
            var app = Application.Current;
            app?.Dispatcher.BeginInvoke(() =>
            {
                if (_disposed || e.IsAvailable == _networkWasUp) return;
                _networkWasUp = e.IsAvailable;
                IsNetworkAvailable = e.IsAvailable;
                NetworkStatusText = e.IsAvailable ? "Online" : "No network";
                if (e.IsAvailable)
                    _notifications.Notify(AppLogLevel.Success, "Network restored", IsStreaming ? "Servers will reconnect automatically." : "You are back online.", "Network");
                else
                    _notifications.Notify(AppLogLevel.Error, "Network connection lost",
                        IsStreaming ? "Your stream will reconnect when the network returns." : "Check your internet connection.", "Network");
            });
        }

        private void ReportDeviceChanges(List<CaptureDeviceInfo> devices, string? previousId, string? previousName)
        {
            var oldIds = AvailableDevices.Select(d => d.DeviceId).ToHashSet();
            var newIds = devices.Select(d => d.DeviceId).ToHashSet();
            foreach (var added in devices.Where(d => !oldIds.Contains(d.DeviceId)))
                AppLog.Info("Audio", $"Microphone connected: {added.ProductName}");
            foreach (var removed in AvailableDevices.Where(d => !newIds.Contains(d.DeviceId)))
            {
                bool wasSelected = removed.DeviceId == previousId;
                if (wasSelected)
                    _notifications.Notify(AppLogLevel.Warning, "Microphone disconnected",
                        devices.Count > 0 ? $"\"{removed.ProductName}\" was unplugged — switched to \"{devices[0].ProductName}\"."
                                          : $"\"{removed.ProductName}\" was unplugged and no other microphone is available.", "Audio");
                else
                    AppLog.Info("Audio", $"Microphone removed: {removed.ProductName}");
            }
        }

        // ------------------------------------------------------------------ commands: broadcast, mic, recording

        /// <summary>Raised before ending a broadcast so the view can ask for confirmation. Return false to cancel.</summary>
        public Func<bool>? ConfirmEndBroadcast { get; set; }

        [RelayCommand]
        private void ToggleBroadcast()
        {
            if (IsStreaming || IsConnectingToStream)
            {
                if (IsStreaming && _configurationService.Settings.ConfirmEndBroadcast && ConfirmEndBroadcast?.Invoke() == false)
                    return;
                StopStreaming();
            }
            else
            {
                StartStreaming();
            }
        }

        [RelayCommand]
        private void ToggleMic()
        {
            IsMicMuted = !IsMicMuted;
            AppLog.Info("Audio", IsMicMuted ? "Microphone muted" : "Microphone live");
        }

        [RelayCommand]
        private void ToggleRecording()
        {
            if (IsRecording) StopRecording();
            else StartRecording();
        }

        /// <summary>Push-to-talk key held / released.</summary>
        public void SetPushToTalk(bool down)
        {
            IsPushToTalkActive = down;
            IsMicMuted = !down;
        }

        public void RefreshHotkeyInfo()
        {
            OnPropertyChanged(nameof(PushToTalkKeyText));
            OnPropertyChanged(nameof(HasPushToTalk));
        }

        partial void OnIsMicMutedChanged(bool oldValue, bool newValue) => OnPropertyChanged(nameof(MicStatusText));

        [RelayCommand]
        private async Task SendCustomNowPlaying()
        {
            var text = (CustomNowPlayingText ?? string.Empty).Trim();
            if (text.Length == 0)
            {
                _notifications.Notify(AppLogLevel.Warning, "Now playing", "Type a title first.", "Metadata", log: false);
                return;
            }
            if (text.Length > 255) text = text.Substring(0, 255);
            await _metadataService.UpdateCustomMetadataAsync(text);
            _configurationService.Settings.CustomNowPlayingText = text;
            _configurationService.RequestSave();
            string until = IsNowPlayingLocked ? " It stays until you unlock it." : " The next deck song replaces it (tick Lock title to keep it).";
            _notifications.Notify(AppLogLevel.Success, "Now playing updated",
                (IsStreaming ? $"Listeners now see \"{text}\"." : $"\"{text}\" will be sent when you go live.") + until, "Metadata");
        }

        [RelayCommand]
        private async Task TestServer(StreamServer? server)
        {
            if (server == null) return;
            server.StatusMessage = "Testing…";
            var (ok, msg) = await _streamingService.TestConnectionAsync(server);
            server.StatusMessage = msg;
            _notifications.Notify(ok ? AppLogLevel.Success : AppLogLevel.Error,
                ok ? $"{server.Name}: connection OK" : $"{server.Name}: test failed", msg, "Connection", log: false);
        }

        [RelayCommand]
        private async Task RetryServerNow(StreamServer? server)
        {
            if (server == null || !IsStreaming || !server.IsEnabled) return;
            if (server.Status == StreamStatus.Connected) return;
            AppLog.Info("Reconnect", $"{server.Name}: manual retry requested");
            await _streamingService.ConnectAsync(server);
        }

        [RelayCommand]
        private void ToggleServerEnabled(StreamServer? server)
        {
            if (server == null) return;
            SaveSettings();
            UpdateServerCounts();
        }

        // ------------------------------------------------------------------ station profiles

        partial void OnSelectedStationProfileChanged(StationProfile? value)
        {
            OnPropertyChanged(nameof(SelectedProfileIsActive));
            RebuildProfileServerOptions();
        }

        [ObservableProperty] private ObservableCollection<ProfileServerOption> _profileServerOptions = new();

        private void RebuildProfileServerOptions()
        {
            var p = SelectedStationProfile;
            ProfileServerOptions = new ObservableCollection<ProfileServerOption>(
                p == null ? Enumerable.Empty<ProfileServerOption>()
                          : StreamServers.Select(sv => new ProfileServerOption(sv, p)));
        }
        public bool SelectedProfileIsActive => SelectedStationProfile != null && ReferenceEquals(SelectedStationProfile, ActiveStationProfile);

        [RelayCommand]
        private void NewStationProfile()
        {
            var p = new StationProfile
            {
                Name = UniqueProfileName("New profile"),
                StationName = ActiveStationProfile?.StationName ?? "FriendChatZone Radio",
                Genre = ActiveStationProfile?.Genre ?? "Various",
                Description = ActiveStationProfile?.Description ?? string.Empty,
                WebsiteUrl = ActiveStationProfile?.WebsiteUrl ?? string.Empty,
                EnabledServerIds = StreamServers.Where(x => x.IsEnabled).Select(x => x.Id).ToList(),
                Bitrate = _configurationService.Settings.DefaultBitrate,
                SampleRate = _configurationService.Settings.DefaultSampleRate,
                Channels = _configurationService.Settings.StreamChannels == 1 ? 1 : 2
            };
            StationProfiles.Add(p);
            SelectedStationProfile = p;
            PersistProfiles();
            AppLog.Info("Profiles", $"Created profile \"{p.Name}\"");
        }

        [RelayCommand]
        private void DuplicateStationProfile()
        {
            var src = SelectedStationProfile;
            if (src == null) return;
            var p = new StationProfile
            {
                Name = UniqueProfileName(src.Name + " copy"),
                StationName = src.StationName, Genre = src.Genre, Description = src.Description,
                WebsiteUrl = src.WebsiteUrl, ListInPublicDirectory = src.ListInPublicDirectory,
                EnabledServerIds = src.EnabledServerIds.ToList(),
                Bitrate = src.Bitrate, SampleRate = src.SampleRate, Channels = src.Channels
            };
            StationProfiles.Add(p);
            SelectedStationProfile = p;
            PersistProfiles();
        }

        [RelayCommand]
        private void DeleteStationProfile()
        {
            var p = SelectedStationProfile;
            if (p == null) return;
            if (StationProfiles.Count <= 1)
            {
                _notifications.Notify(AppLogLevel.Warning, "Profiles", "At least one profile is required.", "Profiles", log: false);
                return;
            }
            if (ReferenceEquals(p, ActiveStationProfile))
            {
                _notifications.Notify(AppLogLevel.Warning, "Profiles", "Switch to another profile before deleting the active one.", "Profiles", log: false);
                return;
            }
            StationProfiles.Remove(p);
            SelectedStationProfile = ActiveStationProfile;
            PersistProfiles();
            AppLog.Info("Profiles", $"Deleted profile \"{p.Name}\"");
        }

        [RelayCommand]
        private void SaveStationProfile()
        {
            var p = SelectedStationProfile;
            if (p == null) return;
            p.Name = string.IsNullOrWhiteSpace(p.Name) ? UniqueProfileName("Profile") : p.Name.Trim();
            if (!string.IsNullOrWhiteSpace(p.WebsiteUrl) &&
                !(Uri.TryCreate(p.WebsiteUrl.Trim(), UriKind.Absolute, out var u) && (u.Scheme == Uri.UriSchemeHttp || u.Scheme == Uri.UriSchemeHttps)))
            {
                _notifications.Notify(AppLogLevel.Warning, "Website URL", "Enter a full address starting with http:// or https://", "Profiles", log: false);
                return;
            }
            p.UpdatedAt = DateTime.Now;
            PersistProfiles();
            // Refresh list display names
            int i = StationProfiles.IndexOf(p);
            if (i >= 0) { StationProfiles.RemoveAt(i); StationProfiles.Insert(i, p); SelectedStationProfile = p; }
            OnPropertyChanged(nameof(StationDisplayName));
            _notifications.Notify(AppLogLevel.Success, "Profile saved", p.Name, "Profiles");
        }

        /// <summary>Stores the servers currently enabled and the current encoder settings into the selected profile.</summary>
        [RelayCommand]
        private void CaptureCurrentSetupIntoProfile()
        {
            var p = SelectedStationProfile;
            if (p == null) return;
            var s = _configurationService.Settings;
            p.EnabledServerIds = StreamServers.Where(x => x.IsEnabled).Select(x => x.Id).ToList();
            p.Bitrate = s.DefaultBitrate;
            p.SampleRate = s.DefaultSampleRate;
            p.Channels = s.StreamChannels == 1 ? 1 : 2;
            p.UpdatedAt = DateTime.Now;
            PersistProfiles();
            _notifications.Notify(AppLogLevel.Success, "Profile updated",
                $"\"{p.Name}\" now uses {p.EnabledServerIds.Count} server(s) at {p.Bitrate} kbps.", "Profiles");
        }

        [RelayCommand]
        private void ActivateStationProfile()
        {
            var p = SelectedStationProfile;
            if (p == null) return;
            if (!CanEditProfiles)
            {
                _notifications.Notify(AppLogLevel.Warning, "Profiles", "End the broadcast before switching profiles.", "Profiles", log: false);
                return;
            }

            var s = _configurationService.Settings;
            foreach (var server in StreamServers)
                server.IsEnabled = p.EnabledServerIds.Contains(server.Id);
            s.DefaultBitrate = p.Bitrate;
            s.DefaultSampleRate = p.SampleRate;
            s.StreamChannels = p.Channels == 1 ? 1 : 2;
            s.ActiveStationProfileId = p.Id;
            ActiveStationProfile = p;
            OnPropertyChanged(nameof(SelectedProfileIsActive));
            SaveSettings();
            PersistProfiles();
            SettingsViewModel.ReloadEncoderSettings();
            EncoderInfoText = BuildEncoderInfo();
            UpdateServerCounts();
            _notifications.Notify(AppLogLevel.Success, "Profile switched",
                $"\"{p.Name}\" — {p.EnabledServerIds.Count(id => StreamServers.Any(x => x.Id == id))} server(s), {p.Bitrate} kbps.", "Profiles");
        }

        private void PersistProfiles()
        {
            _configurationService.Settings.StationProfiles = StationProfiles.ToList();
            _configurationService.RequestSave();
        }

        private string UniqueProfileName(string baseName)
        {
            string name = baseName;
            int n = 2;
            while (StationProfiles.Any(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)))
                name = $"{baseName} {n++}";
            return name;
        }


        // ------------------------------------------------------------------ mic test & monitor

        [RelayCommand]
        private void ToggleMicTest()
        {
            if (IsMicTesting)
            {
                _audioTools.StopMicTest();
                IsMicTesting = false;
                return;
            }
            if (IsStreaming || IsConnectingToStream)
            {
                _notifications.Notify(AppLogLevel.Info, "Mic test", "You are live — the MIC meter on the dashboard shows your level.", "Audio", log: false);
                return;
            }
            IsMicTesting = _audioTools.StartMicTest(SelectedDevice?.DeviceId ?? string.Empty);
            if (!IsMicTesting)
                _notifications.Notify(AppLogLevel.Error, "Mic test", "The microphone could not be opened. Check Windows privacy settings and that the device is connected.", "Audio");
        }

        private void OnMicTestLevel(object? sender, float level)
        {
            var app = Application.Current;
            app?.Dispatcher.BeginInvoke(() => { if (!_disposed) MicTestLevel = level; }, DispatcherPriority.Background);
        }

        [RelayCommand]
        private void RefreshMonitorDevices()
        {
            var savedId = _configurationService.Settings.MonitorDeviceId ?? string.Empty;
            MonitorDevices = new ObservableCollection<CaptureDeviceInfo>(_audioTools.GetOutputDevices());
            SelectedMonitorDevice = MonitorDevices.FirstOrDefault(d => d.DeviceId == savedId) ?? MonitorDevices.FirstOrDefault();
        }

        [RelayCommand]
        private void RefreshInputDevices()
        {
            RefreshAvailableInputDevices();
            _notifications.Notify(AppLogLevel.Info, "Audio devices", $"{AvailableDevices.Count} microphone(s) found.", "Audio", log: false);
        }

        partial void OnSelectedMonitorDeviceChanged(CaptureDeviceInfo? value)
        {
            _configurationService.Settings.MonitorDeviceId = value?.DeviceId ?? string.Empty;
            _configurationService.RequestSave();
            if (_monitorActive) { StopMonitor(); StartMonitor(); }
        }

        partial void OnIsMicMonitorEnabledChanged(bool value)
        {
            _configurationService.Settings.MicMonitorEnabled = value;
            _configurationService.RequestSave();
            if (value && IsStreaming) StartMonitor();
            else if (!value) StopMonitor();
        }

        partial void OnMicMonitorVolumeChanged(float value)
        {
            _audioTools.MonitorVolume = value;
            _configurationService.Settings.MicMonitorVolume = value;
            _configurationService.RequestSave();
        }

        private void StartMonitor()
        {
            if (_monitorActive || _audioTools == null) return;
            _monitorActive = _audioTools.StartMonitor(SelectedMonitorDevice?.DeviceId ?? string.Empty, _configurationService.Settings.DefaultSampleRate);
            if (!_monitorActive)
                _notifications.Notify(AppLogLevel.Warning, "Mic monitor", "The headphone output could not be opened.", "Audio");
        }

        private void StopMonitor()
        {
            if (!_monitorActive) return;
            _monitorActive = false;
            _audioTools.StopMonitor();
        }
    }
}
