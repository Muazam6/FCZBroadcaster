using System;
using System.Threading.Tasks;
using FCZBroadcaster.Models;

namespace FCZBroadcaster.Services.MetadataService
{
    public class MetadataService : IMetadataService
    {
        private string _currentMetadata = string.Empty;

        public event EventHandler<string>? MetadataChanged;

        public string CurrentMetadata => _currentMetadata;

        public Task UpdateMetadataAsync(MediaFile mediaFile)
        {
            _currentMetadata = GetFormattedMetadata(mediaFile, "{artist} - {title}");
            MetadataChanged?.Invoke(this, _currentMetadata);
            return Task.CompletedTask;
        }

        public Task UpdateCustomMetadataAsync(string metadata)
        {
            _currentMetadata = metadata;
            MetadataChanged?.Invoke(this, _currentMetadata);
            return Task.CompletedTask;
        }

        public string GetFormattedMetadata(MediaFile mediaFile, string format)
        {
            var result = format;
            result = result.Replace("{artist}", mediaFile.Artist);
            result = result.Replace("{title}", mediaFile.Title);
            result = result.Replace("{album}", mediaFile.Album);
            result = result.Replace("{year}", mediaFile.Year.ToString());
            result = result.Replace("{genre}", mediaFile.Genre);
            return result;
        }
    }
}

