using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using FCZBroadcaster.Models;
using FCZBroadcaster.Services.Configuration;

namespace FCZBroadcaster.Services.HistoryService
{
    public class HistoryService : IHistoryService
    {
        private const int MaxHistoryItems = 1000;

        private readonly List<PlayHistory> _history = new();
        private readonly object _lock = new();
        private readonly string _historyFilePath;
        
        public event EventHandler<PlayHistory>? HistoryItemAdded;
        
        public HistoryService()
        {
            var appDataFolder = Configuration.ConfigurationService.UserDataFolder;
            Directory.CreateDirectory(appDataFolder);
            _historyFilePath = Path.Combine(appDataFolder, "play_history.json");
            
            // Load existing history on startup
            LoadHistoryFromDisk();
        }
        
        public void AddToHistory(MediaFile mediaFile, string deckName)
        {
            if (mediaFile == null) return;

            lock (_lock)
            {
                // Ignore double-stop / double-skip within a few seconds (same file + source)
                var latest = _history.Count > 0 ? _history[0] : null;
                if (latest != null &&
                    string.Equals(latest.FilePath, mediaFile.FilePath, StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(latest.DeckName, deckName, StringComparison.Ordinal) &&
                    (DateTime.Now - latest.PlayedAt).TotalSeconds < 3)
                {
                    return;
                }
            }
            
            var historyItem = new PlayHistory
            {
                Title = mediaFile.Title,
                Artist = mediaFile.Artist,
                FilePath = mediaFile.FilePath,
                PlayedAt = DateTime.Now,
                DeckName = deckName,
                Duration = mediaFile.Duration
            };
            
            lock (_lock)
            {
                _history.Insert(0, historyItem); // Most recent first
                while (_history.Count > MaxHistoryItems)
                    _history.RemoveAt(_history.Count - 1);
            }
            
            HistoryItemAdded?.Invoke(this, historyItem);
            
            // Save to disk after adding
            SaveHistoryToDisk();
        }
        
        public List<PlayHistory> GetAllHistory()
        {
            lock (_lock)
            {
                return new List<PlayHistory>(_history);
            }
        }
        
        public List<PlayHistory> SearchHistory(string searchTerm)
        {
            if (string.IsNullOrWhiteSpace(searchTerm))
            {
                return GetAllHistory();
            }
            
            lock (_lock)
            {
                return _history
                    .Where(h => 
                        (h.Title?.Contains(searchTerm, StringComparison.OrdinalIgnoreCase) ?? false) ||
                        (h.Artist?.Contains(searchTerm, StringComparison.OrdinalIgnoreCase) ?? false))
                    .ToList();
            }
        }
        
        public void ClearHistory()
        {
            lock (_lock)
            {
                _history.Clear();
            }
            
            // Save cleared state to disk
            SaveHistoryToDisk();
        }
        
        private void SaveHistoryToDisk()
        {
            try
            {
                lock (_lock)
                {
                    var json = JsonSerializer.Serialize(_history, new JsonSerializerOptions
                    {
                        WriteIndented = true
                    });
                    File.WriteAllText(_historyFilePath, json);
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Error saving history: {ex.Message}");
            }
        }
        
        private void LoadHistoryFromDisk()
        {
            try
            {
                if (File.Exists(_historyFilePath))
                {
                    var json = File.ReadAllText(_historyFilePath);
                    var loadedHistory = JsonSerializer.Deserialize<List<PlayHistory>>(json);
                    
                    if (loadedHistory != null)
                    {
                        lock (_lock)
                        {
                            _history.Clear();
                            _history.AddRange(loadedHistory);
                            System.Diagnostics.Debug.WriteLine($"Loaded {_history.Count} items from history file");
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Error loading history: {ex.Message}");
            }
        }
    }
}
