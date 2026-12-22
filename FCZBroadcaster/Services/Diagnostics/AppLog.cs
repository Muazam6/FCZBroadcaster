using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using FCZBroadcaster.Models;

namespace FCZBroadcaster.Services.Diagnostics
{
    /// <summary>
    /// Application event log: timestamped connection, broadcast, audio-device and encoder events.
    /// - Callable from any thread (audio, network, UI).
    /// - Written to %LocalAppData%\FCZBroadcaster\Logs\fcz-yyyyMMdd.log by a background writer.
    /// - Passwords are scrubbed before anything is stored or displayed.
    /// </summary>
    public static class AppLog
    {
        private const int MemoryCapacity = 2000;
        private static readonly ConcurrentQueue<LogEntry> _recent = new();
        private static readonly BlockingCollection<LogEntry> _fileQueue = new(new ConcurrentQueue<LogEntry>(), 10000);
        private static readonly ConcurrentDictionary<string, byte> _secrets = new();
        private static readonly Regex PassQuery = new(@"(?i)(pass(word)?=)[^&\s]+", RegexOptions.Compiled);
        private static readonly Regex BasicAuth = new(@"(?i)(Authorization:\s*Basic\s+)\S+", RegexOptions.Compiled);
        private static Thread? _writer;
        private static int _maxFiles = 10;

        public static event Action<LogEntry>? EntryAdded;

        public static string LogFolder =>
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FCZBroadcaster", "Logs");

        public static string CurrentLogFile => Path.Combine(LogFolder, $"fcz-{DateTime.Now:yyyyMMdd}.log");

        public static void Initialize(int maxLogFiles)
        {
            _maxFiles = Math.Clamp(maxLogFiles, 2, 60);
            if (_writer != null) return;
            try { Directory.CreateDirectory(LogFolder); } catch { }
            _writer = new Thread(WriterLoop) { IsBackground = true, Name = "FCZ-LogWriter", Priority = ThreadPriority.BelowNormal };
            _writer.Start();
            PruneOldFiles();
        }

        /// <summary>Remember a secret (e.g. a stream password) so it is masked if it ever appears in a message.</summary>
        public static void RegisterSecret(string? secret)
        {
            if (!string.IsNullOrEmpty(secret) && secret.Length >= 3)
                _secrets.TryAdd(secret, 0);
        }

        public static void Info(string category, string message) => Write(AppLogLevel.Info, category, message);
        public static void Success(string category, string message) => Write(AppLogLevel.Success, category, message);
        public static void Warn(string category, string message) => Write(AppLogLevel.Warning, category, message);
        public static void Error(string category, string message) => Write(AppLogLevel.Error, category, message);
        public static void Error(string category, string message, Exception ex) =>
            Write(AppLogLevel.Error, category, $"{message}: {ex.Message}");

        public static void Write(AppLogLevel level, string category, string message)
        {
            try
            {
                var entry = new LogEntry
                {
                    Timestamp = DateTime.Now,
                    Level = level,
                    Category = category,
                    Message = Scrub(message ?? string.Empty)
                };

                _recent.Enqueue(entry);
                while (_recent.Count > MemoryCapacity && _recent.TryDequeue(out _)) { }

                if (!_fileQueue.IsAddingCompleted)
                    _fileQueue.TryAdd(entry);

                System.Diagnostics.Debug.WriteLine(entry.ToString());
                EntryAdded?.Invoke(entry);
            }
            catch
            {
                // logging must never break the app
            }
        }

        public static IReadOnlyList<LogEntry> GetRecent() => _recent.ToArray();

        public static string Scrub(string text)
        {
            if (string.IsNullOrEmpty(text)) return text;
            foreach (var secret in _secrets.Keys)
                text = text.Replace(secret, "••••••", StringComparison.Ordinal);
            text = PassQuery.Replace(text, "$1••••••");
            text = BasicAuth.Replace(text, "$1••••••");
            return text;
        }

        /// <summary>Exports everything still in memory (this session) to a text file.</summary>
        public static void ExportTo(string path, IEnumerable<LogEntry>? entries = null)
        {
            var sb = new StringBuilder();
            sb.AppendLine($"FCZBroadcaster {AppConstants.Version} — event log exported {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
            sb.AppendLine(new string('-', 72));
            foreach (var e in entries ?? GetRecent())
                sb.AppendLine(e.ToString());
            File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
        }

        public static void Shutdown()
        {
            try
            {
                _fileQueue.CompleteAdding();
                _writer?.Join(1500);
            }
            catch { }
        }

        private static void WriterLoop()
        {
            StreamWriter? sw = null;
            string? openFile = null;
            try
            {
                foreach (var entry in _fileQueue.GetConsumingEnumerable())
                {
                    try
                    {
                        var file = CurrentLogFile;
                        if (sw == null || openFile != file)
                        {
                            sw?.Dispose();
                            Directory.CreateDirectory(LogFolder);
                            sw = new StreamWriter(new FileStream(file, FileMode.Append, FileAccess.Write, FileShare.ReadWrite), new UTF8Encoding(false))
                            { AutoFlush = false };
                            openFile = file;
                        }
                        sw.WriteLine(entry.ToString());
                        if (_fileQueue.Count == 0) sw.Flush();
                    }
                    catch
                    {
                        try { sw?.Dispose(); } catch { }
                        sw = null;
                        openFile = null;
                    }
                }
            }
            catch { }
            finally
            {
                try { sw?.Flush(); sw?.Dispose(); } catch { }
            }
        }

        private static void PruneOldFiles()
        {
            try
            {
                var files = new DirectoryInfo(LogFolder).GetFiles("fcz-*.log")
                    .OrderByDescending(f => f.Name).Skip(_maxFiles).ToList();
                foreach (var f in files)
                {
                    try { f.Delete(); } catch { }
                }
            }
            catch { }
        }
    }
}
