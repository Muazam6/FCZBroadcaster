using System;
using System.Threading.Tasks;
using FCZBroadcaster.Models;

namespace FCZBroadcaster.Services.MetadataService
{
    public interface IMetadataService
    {
        event EventHandler<string>? MetadataChanged;
        
        Task UpdateMetadataAsync(MediaFile mediaFile);
        Task UpdateCustomMetadataAsync(string metadata);
        string GetFormattedMetadata(MediaFile mediaFile, string format);
        string CurrentMetadata { get; }
    }
}

