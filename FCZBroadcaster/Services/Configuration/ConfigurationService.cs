using System;
using System.IO;
using System.Text.Json;
using System.Threading;
using FCZBroadcaster.Models;
using FCZBroadcaster.Models.Configuration;

namespace FCZBroadcaster.Services.Configuration
{
    public class ConfigurationService : IConfigurationService, IDisposable
    {
        private readonly object _saveLock = new();
        private Timer? _debounceTimer;
        private volatile bool _savePending;
        private const int CurrentPreferencesVersion = 7;

        /// <summary>All user data (settings, history, WebView2) lives here — installers must never delete this folder.</summary>
        public static string UserDataFolder =>
            Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "FCZBroadcaster");

        private readonly string _settingsPath;
        private AppSettings _settings;

        public AppSettings Settings => _settings;

        public ConfigurationService()
        {
            Directory.CreateDirectory(UserDataFolder);
            _settingsPath = Path.Combine(UserDataFolder, "settings.json");
            MigrateSettingsFromLegacyFolderIfNeeded();
            _settings = new AppSettings();
            LoadSettings();
        }

        /// <summary>
        /// Older builds stored settings under %AppData% (Roaming). Installers that uninstalled
        /// the old product often deleted that folder. Prefer LocalAppData and import if found.
        /// </summary>
        private static void MigrateSettingsFromLegacyFolderIfNeeded()
        {
            var localFile = Path.Combine(UserDataFolder, "settings.json");
            if (File.Exists(localFile))
                return;

            var legacyFolder = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "FCZBroadcaster");
            var legacyFile = Path.Combine(legacyFolder, "settings.json");
            if (!File.Exists(legacyFile))
                return;

            try
            {
                File.Copy(legacyFile, localFile, overwrite: false);
                System.Diagnostics.Debug.WriteLine($"Migrated settings from {legacyFile} to {localFile}");
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Settings migration failed: {ex.Message}");
            }
        }

        public void LoadSettings()
        {
            var backupPath = _settingsPath + ".bak";
            if (File.Exists(_settingsPath))
            {
                var loaded = TryReadSettings(_settingsPath, out var error);
                if (loaded != null)
                {
                    _settings = loaded;
                }
                else
                {
                    // Never silently throw away the user's servers: keep the damaged file for inspection,
                    // then fall back to the last good backup.
                    System.Diagnostics.Debug.WriteLine($"settings.json unreadable ({error}); trying backup");
                    try
                    {
                        var corruptCopy = Path.Combine(UserDataFolder, $"settings.corrupt-{DateTime.Now:yyyyMMdd-HHmmss}.json");
                        File.Copy(_settingsPath, corruptCopy, overwrite: true);
                        // Remove the damaged file so the next save doesn't rotate it over the good backup
                        File.Delete(_settingsPath);
                    }
                    catch { }

                    var fromBackup = File.Exists(backupPath) ? TryReadSettings(backupPath, out _) : null;
                    _settings = fromBackup ?? new AppSettings();
                }
            }
            else if (File.Exists(backupPath))
            {
                _settings = TryReadSettings(backupPath, out _) ?? new AppSettings();
            }

            ApplySettingsMigrations();
            if (_settings.RecordingBitrate <= 0)
                _settings.RecordingBitrate = 96;
            if (string.IsNullOrWhiteSpace(_settings.Theme))
                _settings.Theme = Models.AppTheme.DefaultKey;
            _settings.StationProfiles ??= new();
            _settings.StreamServers ??= new();
        }

        private void ApplySettingsMigrations()
        {
            if (_settings.PreferencesVersion >= CurrentPreferencesVersion)
                return;

            if (_settings.PreferencesVersion < 2)
            {
                _settings.IsMicMuted = true;
                _settings.IsSystemMuted = true;
            }

            if (_settings.PreferencesVersion < 3 &&
                _settings.MusicVolume >= 0.69f && _settings.MusicVolume <= 0.71f)
            {
                _settings.MusicVolume = 1.0f;
            }

            if (_settings.PreferencesVersion < 4)
            {
                if (_settings.RecordingBitrate <= 0)
                    _settings.RecordingBitrate = 96;

                if (_settings.DefaultRecordingFormat == AudioFormat.FLAC ||
                    _settings.DefaultRecordingFormat == AudioFormat.AAC ||
                    _settings.DefaultRecordingFormat == AudioFormat.OGG)
                {
                    _settings.DefaultRecordingFormat = AudioFormat.MP3;
                }
            }

            if (_settings.PreferencesVersion < 5)
            {
                // v3.0 studio: keep a copy of the pre-upgrade settings, move to the dark studio theme
                // (the old accent colour is carried over), and make sure new values are sane.
                try
                {
                    if (File.Exists(_settingsPath))
                        File.Copy(_settingsPath, Path.Combine(UserDataFolder, "settings.v2-backup.json"), overwrite: false);
                }
                catch { }
                _settings.Theme = Models.AppTheme.MigrateLegacyKey(_settings.Theme);
                if (_settings.StreamChannels is not (1 or 2)) _settings.StreamChannels = 2;
                if (_settings.ReconnectDelay <= 0) _settings.ReconnectDelay = 5;
                if (_settings.ChatPanelWidth < 280) _settings.ChatPanelWidth = 420;
            }

            if (_settings.PreferencesVersion < 6)
            {
                // v3.1 "easy studio": light (cream) theme by default — dark stays available in Settings —,
                // closing the window really closes the app (tray is opt-in), and open on the Studio screen.
                _settings.Theme = Models.AppTheme.DefaultKey;
                _settings.MinimizeToTray = false;
                _settings.LastNavigationPage = 1;
            }

            if (_settings.PreferencesVersion < 7)
            {
                // v3.2.0 booth: the first start shows the full studio with the chatroom folded away (one click opens it)
                _settings.ChatPanelCollapsed = true;
            }

            _settings.PreferencesVersion = CurrentPreferencesVersion;
            SaveSettings();
        }

        private static AppSettings? TryReadSettings(string path, out string? error)
        {
            error = null;
            try
            {
                var json = File.ReadAllText(path);
                if (string.IsNullOrWhiteSpace(json))
                {
                    error = "empty file";
                    return null;
                }
                return JsonSerializer.Deserialize<AppSettings>(json);
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return null;
            }
        }

        /// <summary>
        /// Writes settings immediately, atomically: write a temp file, keep the previous good file as
        /// settings.json.bak, then swap. A crash or power cut mid-save can no longer corrupt settings.
        /// </summary>
        public void SaveSettings()
        {
            lock (_saveLock)
            {
                _savePending = false;
                try
                {
                    Directory.CreateDirectory(UserDataFolder);
                    var options = new JsonSerializerOptions { WriteIndented = true };
                    var json = JsonSerializer.Serialize(_settings, options);

                    var tempPath = _settingsPath + ".tmp";
                    using (var fs = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None))
                    using (var writer = new StreamWriter(fs, new System.Text.UTF8Encoding(false)))
                    {
                        writer.Write(json);
                        writer.Flush();
                        fs.Flush(flushToDisk: true);
                    }

                    if (File.Exists(_settingsPath))
                        File.Replace(tempPath, _settingsPath, _settingsPath + ".bak", ignoreMetadataErrors: true);
                    else
                        File.Move(tempPath, _settingsPath);
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine($"Error saving settings: {ex.Message}");
                }
            }
        }

        /// <summary>
        /// Coalesces rapid changes (e.g. dragging a fader) into one write ~0.6 s after the last change.
        /// </summary>
        public void RequestSave()
        {
            _savePending = true;
            lock (_saveLock)
            {
                _debounceTimer ??= new Timer(_ =>
                {
                    if (_savePending) SaveSettings();
                }, null, Timeout.Infinite, Timeout.Infinite);
                _debounceTimer.Change(600, Timeout.Infinite);
            }
        }

        /// <summary>Writes any pending debounced change now (call on exit).</summary>
        public void FlushPendingSave()
        {
            if (_savePending) SaveSettings();
        }

        public void Dispose()
        {
            FlushPendingSave();
            lock (_saveLock)
            {
                _debounceTimer?.Dispose();
                _debounceTimer = null;
            }
        }

        /// <summary>
        /// Restores default preferences. Saved servers (with passwords), station profiles, the playlist,
        /// effects and chatroom URLs are kept, and the previous file is copied to settings.before-reset-*.json first.
        /// </summary>
        public void ResetSettings()
        {
            try
            {
                if (File.Exists(_settingsPath))
                    File.Copy(_settingsPath, Path.Combine(UserDataFolder, $"settings.before-reset-{DateTime.Now:yyyyMMdd-HHmmss}.json"), true);
            }
            catch { }

            var old = _settings;
            _settings = new AppSettings
            {
                Id = old.Id,
                StreamServers = old.StreamServers,
                StationProfiles = old.StationProfiles,
                ActiveStationProfileId = old.ActiveStationProfileId,
                PlaylistFiles = old.PlaylistFiles,
                CurrentAudioEffects = old.CurrentAudioEffects,
                CustomChatroomUrl = old.CustomChatroomUrl,
                CustomChatroomTabName = old.CustomChatroomTabName,
                SelectedDeviceName = old.SelectedDeviceName,
                RecordingPath = old.RecordingPath,
                SkippedUpdateVersion = old.SkippedUpdateVersion
            };
            SaveSettings();
        }
    }
}
