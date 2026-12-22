using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Data;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FCZBroadcaster.Models;
using FCZBroadcaster.Services.AudioService;
using FCZBroadcaster.Services.Configuration;
using FCZBroadcaster.Services.Diagnostics;

namespace FCZBroadcaster.ViewModels
{
    /// <summary>Logs &amp; Diagnostics page: live event log with filters, export, and a copyable diagnostics report.</summary>
    public partial class DiagnosticsViewModel : ObservableObject
    {
        private const int MaxEntries = 2000;
        private readonly IConfigurationService _config;
        private readonly IAudioCaptureService _capture;

        public ObservableCollection<LogEntry> Entries { get; } = new();
        public ObservableCollection<LogEntry> RecentEntries { get; } = new();
        public ICollectionView EntriesView { get; }

        public string[] FilterOptions { get; } = { "All events", "Warnings & errors", "Connection", "Broadcast", "Audio", "Encoder", "Recording", "Settings" };

        [ObservableProperty] private string _selectedFilter = "All events";
        [ObservableProperty] private string _searchText = string.Empty;
        [ObservableProperty] private int _warningCount;
        [ObservableProperty] private int _errorCount;
        [ObservableProperty] private string _statusText = string.Empty;

        public string LogFolder => AppLog.LogFolder;
        public string DataFolder => ConfigurationService.UserDataFolder;
        public string VersionText => $"FCZBroadcaster {AppConstants.VersionDisplay}";
        public string RuntimeText => $".NET {Environment.Version} · {(Environment.Is64BitProcess ? "64-bit" : "32-bit")} · {Environment.OSVersion.VersionString}";

        [ObservableProperty] private string _webViewVersion = "Checking…";

        public DiagnosticsViewModel(IConfigurationService config, IAudioCaptureService capture)
        {
            _config = config;
            _capture = capture;

            foreach (var e in AppLog.GetRecent().TakeLast(MaxEntries))
                AddEntry(e);

            EntriesView = CollectionViewSource.GetDefaultView(Entries);
            EntriesView.SortDescriptions.Add(new SortDescription(nameof(LogEntry.Timestamp), ListSortDirection.Descending));
            EntriesView.Filter = o => o is LogEntry e && Matches(e);

            AppLog.EntryAdded += OnEntryAdded;

            try
            {
                WebViewVersion = Microsoft.Web.WebView2.Core.CoreWebView2Environment.GetAvailableBrowserVersionString() ?? "Not installed";
            }
            catch
            {
                WebViewVersion = "Not installed";
            }
        }

        private void OnEntryAdded(LogEntry e)
        {
            var app = Application.Current;
            if (app == null || app.Dispatcher.HasShutdownStarted) return;
            app.Dispatcher.BeginInvoke(() => AddEntry(e), DispatcherPriority.Background);
        }

        private void AddEntry(LogEntry e)
        {
            Entries.Add(e);
            if (Entries.Count > MaxEntries) Entries.RemoveAt(0);
            RecentEntries.Insert(0, e);
            while (RecentEntries.Count > 8) RecentEntries.RemoveAt(RecentEntries.Count - 1);
            if (e.Level == AppLogLevel.Warning) WarningCount++;
            if (e.Level == AppLogLevel.Error) ErrorCount++;
        }

        private bool Matches(LogEntry e)
        {
            bool filterOk = SelectedFilter switch
            {
                "Warnings & errors" => e.Level is AppLogLevel.Warning or AppLogLevel.Error,
                "Connection" => e.Category is "Connection" or "Reconnect" or "Metadata" or "Network",
                "Broadcast" => e.Category is "Broadcast" or "History" or "Profiles",
                "Audio" => e.Category is "Audio" or "Hotkeys",
                "Encoder" => e.Category == "Encoder",
                "Recording" => e.Category == "Recording",
                "Settings" => e.Category is "Settings" or "App" or "Chatroom",
                _ => true
            };
            if (!filterOk) return false;
            if (string.IsNullOrWhiteSpace(SearchText)) return true;
            return e.Message.Contains(SearchText, StringComparison.OrdinalIgnoreCase) ||
                   e.Category.Contains(SearchText, StringComparison.OrdinalIgnoreCase);
        }

        partial void OnSelectedFilterChanged(string value) => EntriesView.Refresh();
        partial void OnSearchTextChanged(string value) => EntriesView.Refresh();

        [RelayCommand]
        private void ClearView()
        {
            Entries.Clear();
            RecentEntries.Clear();
            WarningCount = 0;
            ErrorCount = 0;
            StatusText = "View cleared (the log file on disk is kept).";
        }

        [RelayCommand]
        private void ExportLog()
        {
            var dlg = new Microsoft.Win32.SaveFileDialog
            {
                Title = "Export event log",
                FileName = $"FCZBroadcaster-log-{DateTime.Now:yyyyMMdd-HHmm}.txt",
                Filter = "Text file (*.txt)|*.txt",
                InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.Desktop)
            };
            if (dlg.ShowDialog() != true) return;
            try
            {
                AppLog.ExportTo(dlg.FileName, Entries.OrderBy(e => e.Timestamp));
                StatusText = $"Exported {Entries.Count} events to {dlg.FileName}";
                AppLog.Info("App", $"Event log exported ({Entries.Count} events)");
            }
            catch (Exception ex)
            {
                StatusText = $"Export failed: {ex.Message}";
            }
        }

        [RelayCommand]
        private void CopyDiagnostics()
        {
            try
            {
                Clipboard.SetText(BuildDiagnosticsReport());
                StatusText = "Diagnostic information copied to the clipboard (passwords are never included).";
            }
            catch (Exception ex)
            {
                StatusText = $"Could not copy: {ex.Message}";
            }
        }

        [RelayCommand]
        private void OpenLogFolder()
        {
            try
            {
                Directory.CreateDirectory(LogFolder);
                Process.Start(new ProcessStartInfo { FileName = LogFolder, UseShellExecute = true });
            }
            catch (Exception ex)
            {
                StatusText = $"Could not open folder: {ex.Message}";
            }
        }

        public string BuildDiagnosticsReport()
        {
            var s = _config.Settings;
            var sb = new StringBuilder();
            sb.AppendLine($"=== {VersionText} — diagnostics {DateTime.Now:yyyy-MM-dd HH:mm:ss} ===");
            sb.AppendLine(RuntimeText);
            sb.AppendLine($"WebView2 runtime: {WebViewVersion}");
            using (var p = Process.GetCurrentProcess())
                sb.AppendLine($"Memory: {p.WorkingSet64 / 1048576} MB working set · uptime {(DateTime.Now - p.StartTime):hh\\:mm\\:ss}");
            sb.AppendLine($"Data folder: {DataFolder}");
            sb.AppendLine();
            sb.AppendLine("[Encoder]");
            sb.AppendLine($"MP3 {s.DefaultBitrate} kbps · {s.DefaultSampleRate} Hz · {(s.StreamChannels == 1 ? "mono" : "stereo")} · mic buffer {s.MicCaptureBufferMilliseconds} ms");
            sb.AppendLine($"Reconnect: {(s.AutoReconnect ? "on" : "off")} · attempts {(s.MaxReconnectAttempts == 0 ? "unlimited" : s.MaxReconnectAttempts.ToString())} · delay {s.ReconnectDelay}s");
            sb.AppendLine();
            sb.AppendLine("[Audio devices]");
            try
            {
                foreach (var d in _capture.GetAvailableInputDevices())
                    sb.AppendLine($"  {(d.ProductName == s.SelectedDeviceName ? "*" : " ")} {d.ProductName}");
            }
            catch (Exception ex) { sb.AppendLine($"  (could not list: {ex.Message})"); }
            sb.AppendLine();
            sb.AppendLine("[Servers] (passwords omitted)");
            foreach (var srv in s.StreamServers)
                sb.AppendLine($"  {(srv.IsEnabled ? "[on] " : "[off]")} {srv.Name} — {srv.Protocol} {srv.EndpointDisplay} user={(srv.Protocol == StreamProtocol.Shoutcast ? "-" : srv.Username)} · status {srv.Status}{(string.IsNullOrWhiteSpace(srv.StatusMessage) ? "" : " (" + srv.StatusMessage + ")")}");
            sb.AppendLine();
            sb.AppendLine("[Recent warnings & errors]");
            foreach (var e in Entries.Where(e => e.Level is AppLogLevel.Warning or AppLogLevel.Error).TakeLast(25))
                sb.AppendLine("  " + e);
            return AppLog.Scrub(sb.ToString());
        }
    }
}
