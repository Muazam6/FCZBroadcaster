using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using FCZBroadcaster.Models;
using FCZBroadcaster.Services.Configuration;
using FCZBroadcaster.Services.Diagnostics;

namespace FCZBroadcaster.Services.Studio
{
    public interface ISessionHistoryService
    {
        IReadOnlyList<BroadcastSession> Sessions { get; }
        event EventHandler? Changed;
        void Add(BroadcastSession session);
        void Clear();
    }

    /// <summary>Keeps the last 200 broadcast sessions in sessions.json (atomic writes).</summary>
    public class SessionHistoryService : ISessionHistoryService
    {
        private const int MaxSessions = 200;
        private readonly object _lock = new();
        private readonly string _path = Path.Combine(ConfigurationService.UserDataFolder, "sessions.json");
        private List<BroadcastSession> _sessions = new();

        public event EventHandler? Changed;

        public SessionHistoryService()
        {
            try
            {
                if (File.Exists(_path))
                    _sessions = JsonSerializer.Deserialize<List<BroadcastSession>>(File.ReadAllText(_path)) ?? new();
            }
            catch (Exception ex)
            {
                AppLog.Warn("History", $"Session history could not be read and was reset ({ex.Message})");
                try { File.Copy(_path, _path + ".corrupt", true); } catch { }
                _sessions = new();
            }
        }

        public IReadOnlyList<BroadcastSession> Sessions
        {
            get { lock (_lock) return _sessions.OrderByDescending(s => s.StartedAt).ToList(); }
        }

        public void Add(BroadcastSession session)
        {
            lock (_lock)
            {
                _sessions.Add(session);
                if (_sessions.Count > MaxSessions)
                    _sessions = _sessions.OrderByDescending(s => s.StartedAt).Take(MaxSessions).ToList();
                Save();
            }
            Changed?.Invoke(this, EventArgs.Empty);
        }

        public void Clear()
        {
            lock (_lock)
            {
                _sessions.Clear();
                Save();
            }
            Changed?.Invoke(this, EventArgs.Empty);
        }

        private void Save()
        {
            try
            {
                Directory.CreateDirectory(ConfigurationService.UserDataFolder);
                var tmp = _path + ".tmp";
                File.WriteAllText(tmp, JsonSerializer.Serialize(_sessions, new JsonSerializerOptions { WriteIndented = true }));
                if (File.Exists(_path)) File.Replace(tmp, _path, null, true);
                else File.Move(tmp, _path);
            }
            catch (Exception ex)
            {
                AppLog.Warn("History", $"Could not save session history: {ex.Message}");
            }
        }
    }
}
