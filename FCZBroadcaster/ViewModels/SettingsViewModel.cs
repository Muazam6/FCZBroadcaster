using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FCZBroadcaster.Models;
using FCZBroadcaster.Models.Configuration;
using FCZBroadcaster.Services.Configuration;
using FCZBroadcaster.Helpers;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Win32;
using System.Reflection;
using System;

namespace FCZBroadcaster.ViewModels
{
    public partial class SettingsViewModel : ObservableObject
    {
        private readonly IConfigurationService _configurationService;
        private readonly IThemeService _themeService;
        private bool _isLoadingSettings;

        [ObservableProperty]
        private string _statusMessage = string.Empty;

        [ObservableProperty]
        private string _selectedTheme = AppTheme.DefaultKey;

        public System.Collections.Generic.IReadOnlyList<AppTheme> AvailableThemes => _themeService.AvailableThemes;

        public AppTheme SelectedThemeInfo => AppTheme.Find(SelectedTheme);

        /// <summary>Sun / moon switch: flips between the last light and the last dark theme.</summary>
        public bool IsDarkTheme
        {
            get => AppTheme.Find(SelectedTheme).IsDark;
            set
            {
                if (value == IsDarkTheme) return;
                var s = _configurationService.Settings;
                string key = value ? s.LastDarkTheme : s.LastLightTheme;
                if (AppTheme.Find(key).IsDark != value) key = value ? "Graphite" : AppTheme.DefaultKey;
                SelectedTheme = AppTheme.Find(key).Key;
            }
        }

        [ObservableProperty]
        private bool _animationsEnabled = true;

        partial void OnAnimationsEnabledChanged(bool value) => FCZBroadcaster.Controls.Booth.BoothClock.Enabled = value;

        [ObservableProperty]
        private bool _startMinimized;

        [ObservableProperty]
        private bool _minimizeToTray;

        [ObservableProperty]
        private bool _startWithWindows;

        [ObservableProperty]
        private bool _checkForUpdatesOnStartup = true;

        [ObservableProperty]
        private string _selectedSampleRate = "44100 Hz";

        [ObservableProperty]
        private string _selectedBitrate = "128 kbps";

        [ObservableProperty]
        private string _recordingPath = string.Empty;

        [ObservableProperty]
        private bool _autoReconnect = true;

        [ObservableProperty]
        private int _maxReconnectAttempts = 5;

        [ObservableProperty]
        private string _selectedRecordingFormat = "MP3";

        [ObservableProperty]
        private string _selectedRecordingBitrate = "96 kbps";

        [ObservableProperty]
        private string _recordingFileNamePrefix = "FCZ_Recording";

        public string RecordingSizeEstimate => BuildRecordingSizeEstimate();
        
        // ---- v3.0 encoder / connection / hotkeys / notifications ----
        [ObservableProperty] private string _selectedChannels = "Stereo";
        [ObservableProperty] private int _reconnectDelaySeconds = 5;
        [ObservableProperty] private bool _unlimitedReconnect;
        [ObservableProperty] private bool _globalHotkeysEnabled = true;
        [ObservableProperty] private string _hotkeyToggleMic = string.Empty;
        [ObservableProperty] private string _hotkeyToggleRecording = string.Empty;
        [ObservableProperty] private string _hotkeyToggleChatPanel = string.Empty;
        [ObservableProperty] private string _hotkeyGoLive = string.Empty;
        [ObservableProperty] private string _hotkeyPushToTalk = string.Empty;
        [ObservableProperty] private string _hotkeyStatus = string.Empty;
        [ObservableProperty] private bool _showTrayNotifications = true;
        [ObservableProperty] private bool _confirmEndBroadcast = true;
        [ObservableProperty] private string _encoderValidationMessage = string.Empty;

        public string[] SampleRateOptions { get; } = { "22050 Hz", "32000 Hz", "44100 Hz", "48000 Hz" };
        public string[] BitrateOptions { get; } = { "32 kbps", "48 kbps", "64 kbps", "96 kbps", "128 kbps", "160 kbps", "192 kbps", "256 kbps", "320 kbps" };
        public string[] ChannelOptions { get; } = { "Stereo", "Mono" };
        public string[] RecordingFormatOptions { get; } = { "MP3", "WAV" };
        public string[] RecordingBitrateOptions { get; } = { "64 kbps", "96 kbps", "128 kbps", "192 kbps", "256 kbps", "320 kbps" };

        /// <summary>Raised after hotkey settings are saved so the window can re-register them.</summary>
        public event EventHandler? HotkeysChanged;
        /// <summary>Raised after encoder settings change (dashboard info refresh).</summary>
        public event EventHandler? EncoderSettingsChanged;

        [ObservableProperty]
        private string _customChatroomUrl = "https://www.mixchatroom.com";
        
        [ObservableProperty]
        private string _customChatroomTabName = "MixChatRoom";
        
        // Event to notify MainWindow to reload custom chatroom
        public event EventHandler<string>? CustomChatroomUrlChanged;

        public SettingsViewModel(IConfigurationService configurationService, IThemeService themeService)
        {
            _configurationService = configurationService;
            _themeService = themeService;
            LoadSettings();
        }

        // ---------------------------------------------------------------- auto-save
        // Settings save themselves ~0.7 s after a change (no big Save buttons). The chatroom URL keeps its
        // own Apply button because changing it reloads a web page.
        private static readonly System.Collections.Generic.HashSet<string> AutoSaveProperties = new()
        {
            nameof(AnimationsEnabled), nameof(StartMinimized), nameof(MinimizeToTray), nameof(StartWithWindows), nameof(CheckForUpdatesOnStartup),
            nameof(SelectedSampleRate), nameof(SelectedBitrate), nameof(SelectedChannels),
            nameof(RecordingPath), nameof(SelectedRecordingFormat), nameof(SelectedRecordingBitrate), nameof(RecordingFileNamePrefix),
            nameof(AutoReconnect), nameof(MaxReconnectAttempts), nameof(ReconnectDelaySeconds), nameof(UnlimitedReconnect),
            nameof(GlobalHotkeysEnabled), nameof(HotkeyToggleMic), nameof(HotkeyToggleRecording), nameof(HotkeyToggleChatPanel),
            nameof(HotkeyGoLive), nameof(HotkeyPushToTalk), nameof(ShowTrayNotifications), nameof(ConfirmEndBroadcast),
            nameof(PresenterRole), nameof(PresenterName),
        };
        private System.Windows.Threading.DispatcherTimer? _autoSaveTimer;
        private bool _autoSaving;

        protected override void OnPropertyChanged(System.ComponentModel.PropertyChangedEventArgs e)
        {
            base.OnPropertyChanged(e);
            if (_isLoadingSettings || _autoSaving || e.PropertyName == null || !AutoSaveProperties.Contains(e.PropertyName))
                return;
            if (_autoSaveTimer == null)
            {
                _autoSaveTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(700) };
                _autoSaveTimer.Tick += async (_, _) =>
                {
                    _autoSaveTimer!.Stop();
                    _autoSaving = true;
                    try { await SaveSettingsCore(auto: true); }
                    catch (Exception ex) { FCZBroadcaster.Services.Diagnostics.AppLog.Error("Settings", "Auto-save failed", ex); }
                    finally { _autoSaving = false; }
                };
            }
            _autoSaveTimer.Stop();
            _autoSaveTimer.Start();
        }

        [RelayCommand]
        private Task SaveSettings() => SaveSettingsCore(auto: false);

        private async Task SaveSettingsCore(bool auto)
        {
            var settings = _configurationService.Settings;
            var oldSampleRate = settings.DefaultSampleRate;
            var oldBitrate = settings.DefaultBitrate;
            
            settings.Theme = SelectedTheme;
            settings.AnimationsEnabled = AnimationsEnabled;
            settings.StartMinimized = StartMinimized;
            settings.MinimizeToTray = MinimizeToTray;
            settings.StartWithWindows = StartWithWindows;
            settings.CheckForUpdatesOnStartup = CheckForUpdatesOnStartup;
            
            bool encoderOk = ValidateEncoder(out int sampleRate, out int bitrate);
            if (encoderOk)
            {
                settings.DefaultSampleRate = sampleRate;
                settings.DefaultBitrate = bitrate;
            }
            int oldChannels = settings.StreamChannels;
            settings.StreamChannels = SelectedChannels == "Mono" ? 1 : 2;

            settings.RecordingPath = RecordingPath;
            
            // Save Recording Format
            if (Enum.TryParse<AudioFormat>(SelectedRecordingFormat, out var format))
                settings.DefaultRecordingFormat = format;

            if (int.TryParse(new string(SelectedRecordingBitrate.Where(char.IsDigit).ToArray()), out int recordingBitrate))
                settings.RecordingBitrate = recordingBitrate;
            
            // Save Recording File Name Prefix
            settings.RecordingFileNamePrefix = RecordingFileNamePrefix;
            
            settings.AutoReconnect = AutoReconnect;
            settings.MaxReconnectAttempts = UnlimitedReconnect ? 0 : Math.Clamp(MaxReconnectAttempts, 1, 1000);
            MaxReconnectAttempts = UnlimitedReconnect ? Math.Max(MaxReconnectAttempts, 1) : settings.MaxReconnectAttempts;
            settings.ReconnectDelay = Math.Clamp(ReconnectDelaySeconds, 1, 120);
            ReconnectDelaySeconds = settings.ReconnectDelay;

            bool hotkeysChanged =
                settings.GlobalHotkeysEnabled != GlobalHotkeysEnabled ||
                settings.HotkeyToggleMic != (HotkeyToggleMic ?? "") ||
                settings.HotkeyToggleRecording != (HotkeyToggleRecording ?? "") ||
                settings.HotkeyToggleChatPanel != (HotkeyToggleChatPanel ?? "") ||
                settings.HotkeyGoLive != (HotkeyGoLive ?? "") ||
                settings.HotkeyPushToTalk != (HotkeyPushToTalk ?? "");
            settings.GlobalHotkeysEnabled = GlobalHotkeysEnabled;
            settings.HotkeyToggleMic = HotkeyToggleMic ?? "";
            settings.HotkeyToggleRecording = HotkeyToggleRecording ?? "";
            settings.HotkeyToggleChatPanel = HotkeyToggleChatPanel ?? "";
            settings.HotkeyGoLive = HotkeyGoLive ?? "";
            settings.HotkeyPushToTalk = HotkeyPushToTalk ?? "";
            settings.ShowTrayNotifications = ShowTrayNotifications;
            settings.ConfirmEndBroadcast = ConfirmEndBroadcast;

            SavePresenter();
            _configurationService.SaveSettings();
            
            if (!auto || _lastStartWithWindows != StartWithWindows)
            {
                UpdateStartWithWindows(StartWithWindows);
                _lastStartWithWindows = StartWithWindows;
            }
            
            // Check what changed and show appropriate message
            bool sampleRateChanged = oldSampleRate != settings.DefaultSampleRate;
            bool bitrateChanged = oldBitrate != settings.DefaultBitrate || oldChannels != settings.StreamChannels;
            if (hotkeysChanged) HotkeysChanged?.Invoke(this, EventArgs.Empty);
            EncoderSettingsChanged?.Invoke(this, EventArgs.Empty);
            FCZBroadcaster.Services.Diagnostics.AppLog.Info("Settings", $"Settings saved (encoder {settings.DefaultBitrate} kbps / {settings.DefaultSampleRate} Hz / {(settings.StreamChannels == 1 ? "mono" : "stereo")})");
            
            string msg = !encoderOk
                ? "⚠ Stream quality not saved: " + EncoderValidationMessage
                : (sampleRateChanged || bitrateChanged)
                ? "✓ Saved. New stream quality is used the next time you go live."
                : "✓ Saved";
            StatusMessage = msg;

            await Task.Delay(auto ? 2500 : 4000);
            if (StatusMessage == msg) StatusMessage = string.Empty;
        }

        private bool? _lastStartWithWindows;

        private void UpdateStartWithWindows(bool enable)
        {
            try
            {
                string appName = "FCZBroadcaster";
                string exePath = Assembly.GetExecutingAssembly().Location;
                // For .NET Core/5+, Location might be empty or point to a dll. 
                // Process.GetCurrentProcess().MainModule.FileName is more reliable.
                exePath = System.Diagnostics.Process.GetCurrentProcess().MainModule?.FileName ?? exePath;

                using (RegistryKey? key = Registry.CurrentUser.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Run", true))
                {
                    if (key != null)
                    {
                        if (enable)
                            key.SetValue(appName, $"\"{exePath}\"");
                        else
                            key.DeleteValue(appName, false);
                    }
                }
            }
            catch (Exception ex)
            {
                StatusMessage = $"Error updating startup setting: {ex.Message}";
            }
        }

        [RelayCommand]
        private void BrowseRecordingPath()
        {
            var dialog = new System.Windows.Forms.FolderBrowserDialog
            {
                Description = "Select Recording Folder",
                UseDescriptionForTitle = true,
                SelectedPath = RecordingPath
            };

            if (dialog.ShowDialog() == System.Windows.Forms.DialogResult.OK)
            {
                RecordingPath = dialog.SelectedPath;
            }
        }

        [RelayCommand]
        private void ResetSettings()
        {
            _configurationService.ResetSettings();
            LoadSettings();
            _themeService.ApplySettings();
            StatusMessage = "Settings reset to defaults.";
        }

        [RelayCommand]
        private void ApplyCustomChatroomUrl()
        {
            if (string.IsNullOrWhiteSpace(CustomChatroomUrl))
            {
                StatusMessage = "Please enter a valid URL.";
                return;
            }
            
            // Validate URL format
            if (!Uri.TryCreate(CustomChatroomUrl, UriKind.Absolute, out var uri) ||
                (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            {
                StatusMessage = "Invalid URL format. Please enter a valid http:// or https:// URL.";
                return;
            }
            
            // Save to settings
            _configurationService.Settings.CustomChatroomUrl = CustomChatroomUrl;
            _configurationService.Settings.CustomChatroomTabName = CustomChatroomTabName;
            _configurationService.SaveSettings();
            
            // Notify MainWindow to reload the custom chatroom
            CustomChatroomUrlChanged?.Invoke(this, CustomChatroomUrl);
            
            StatusMessage = "Custom chatroom settings applied! Switch to the custom chatroom tab to see it.";
        }
        
        private void LoadSettings()
        {
            var settings = _configurationService.Settings;

            _isLoadingSettings = true;
            try
            {
            SelectedTheme = AppTheme.Find(settings.Theme).Key;

            AnimationsEnabled = settings.AnimationsEnabled;
            StartMinimized = settings.StartMinimized;
            MinimizeToTray = settings.MinimizeToTray;
            StartWithWindows = settings.StartWithWindows;
            CheckForUpdatesOnStartup = settings.CheckForUpdatesOnStartup;
            SelectedSampleRate = $"{settings.DefaultSampleRate} Hz";
            SelectedBitrate = $"{settings.DefaultBitrate} kbps";
            RecordingPath = settings.RecordingPath;
            SelectedRecordingFormat = settings.DefaultRecordingFormat.ToString();
            SelectedRecordingBitrate = $"{settings.RecordingBitrate} kbps";
            RecordingFileNamePrefix = settings.RecordingFileNamePrefix;
            AutoReconnect = settings.AutoReconnect;
            UnlimitedReconnect = settings.MaxReconnectAttempts == 0;
            MaxReconnectAttempts = settings.MaxReconnectAttempts == 0 ? 5 : settings.MaxReconnectAttempts;
            ReconnectDelaySeconds = settings.ReconnectDelay <= 0 ? 5 : settings.ReconnectDelay;
            SelectedChannels = settings.StreamChannels == 1 ? "Mono" : "Stereo";
            GlobalHotkeysEnabled = settings.GlobalHotkeysEnabled;
            HotkeyToggleMic = settings.HotkeyToggleMic;
            HotkeyToggleRecording = settings.HotkeyToggleRecording;
            HotkeyToggleChatPanel = settings.HotkeyToggleChatPanel;
            HotkeyGoLive = settings.HotkeyGoLive;
            HotkeyPushToTalk = settings.HotkeyPushToTalk;
            ShowTrayNotifications = settings.ShowTrayNotifications;
            ConfirmEndBroadcast = settings.ConfirmEndBroadcast;
            CustomChatroomUrl = settings.CustomChatroomUrl;
            CustomChatroomTabName = settings.CustomChatroomTabName;
            LoadPresenter();
            _lastStartWithWindows = settings.StartWithWindows;
            }
            finally
            {
                _isLoadingSettings = false;
            }
        }

        partial void OnSelectedThemeChanged(string value)
        {
            if (_isLoadingSettings || string.IsNullOrWhiteSpace(value))
                return;

            _themeService.ApplyTheme(value);
            _configurationService.Settings.Theme = value;
            if (AppTheme.Find(value).IsDark) _configurationService.Settings.LastDarkTheme = value;
            else _configurationService.Settings.LastLightTheme = value;
            _configurationService.SaveSettings();
            OnPropertyChanged(nameof(SelectedThemeInfo));
            OnPropertyChanged(nameof(IsDarkTheme));
        }

        /// <summary>Re-read encoder values after a station profile was applied.</summary>
        public void ReloadEncoderSettings()
        {
            var settings = _configurationService.Settings;
            _isLoadingSettings = true;
            try
            {
                SelectedSampleRate = $"{settings.DefaultSampleRate} Hz";
                SelectedBitrate = $"{settings.DefaultBitrate} kbps";
                SelectedChannels = settings.StreamChannels == 1 ? "Mono" : "Stereo";
            }
            finally { _isLoadingSettings = false; }
        }

        partial void OnSelectedSampleRateChanged(string value) => ValidateEncoder(out _, out _);
        partial void OnSelectedBitrateChanged(string value) => ValidateEncoder(out _, out _);

        /// <summary>MP3 rules: below 32 kHz (MPEG-2) the maximum bitrate is 160 kbps.</summary>
        private bool ValidateEncoder(out int sampleRate, out int bitrate)
        {
            sampleRate = ParseDigits(SelectedSampleRate, 44100);
            bitrate = ParseDigits(SelectedBitrate, 128);
            string msg = string.Empty;
            bool ok = true;
            if (sampleRate is not (22050 or 32000 or 44100 or 48000))
            {
                msg = "Choose a supported sample rate (22.05, 32, 44.1 or 48 kHz).";
                ok = false;
            }
            else if (sampleRate < 32000 && bitrate > 160)
            {
                msg = $"MP3 at {sampleRate / 1000.0:0.##} kHz supports up to 160 kbps. Pick 44.1 kHz for {bitrate} kbps.";
                ok = false;
            }
            else if (bitrate is < 32 or > 320)
            {
                msg = "Bitrate must be between 32 and 320 kbps.";
                ok = false;
            }
            EncoderValidationMessage = msg;
            return ok;
        }

        private static int ParseDigits(string? text, int fallback) =>
            int.TryParse(new string((text ?? string.Empty).Where(char.IsDigit).ToArray()), out int v) ? v : fallback;

        partial void OnSelectedRecordingBitrateChanged(string value) =>
            OnPropertyChanged(nameof(RecordingSizeEstimate));

        partial void OnSelectedRecordingFormatChanged(string value) =>
            OnPropertyChanged(nameof(RecordingSizeEstimate));

        private string BuildRecordingSizeEstimate()
        {
            int bitrate = 96;
            if (int.TryParse(new string(SelectedRecordingBitrate.Where(char.IsDigit).ToArray()), out int parsed))
                bitrate = parsed;

            var format = Enum.TryParse<AudioFormat>(SelectedRecordingFormat, out var fmt)
                ? fmt
                : AudioFormat.MP3;

            return StreamHelpers.FormatRecordingSizeEstimate(bitrate, format, 2.0);
        }
    }
}

