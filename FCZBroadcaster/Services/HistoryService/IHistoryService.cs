using System;
using System.Collections.Generic;
using FCZBroadcaster.Models;

namespace FCZBroadcaster.Services.HistoryService
{
    public interface IHistoryService
    {
        /// <summary>
        /// Add a song to play history
        /// </summary>
        void AddToHistory(MediaFile mediaFile, string deckName);
        
        /// <summary>
        /// Get all play history
        /// </summary>
        List<PlayHistory> GetAllHistory();
        
        /// <summary>
        /// Search history by title or artist
        /// </summary>
        List<PlayHistory> SearchHistory(string searchTerm);
        
        /// <summary>
        /// Clear all history
        /// </summary>
        void ClearHistory();
        
        /// <summary>
        /// Event raised when a new item is added to history
        /// </summary>
        event EventHandler<PlayHistory>? HistoryItemAdded;
    }
}
