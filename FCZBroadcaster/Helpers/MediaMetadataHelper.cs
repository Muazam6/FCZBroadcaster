using System;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using FCZBroadcaster.Models;

namespace FCZBroadcaster.Helpers
{
    public static class MediaMetadataHelper
    {
        public static void ApplyTagsAndArt(MediaFile mediaFile)
        {
            if (mediaFile == null || string.IsNullOrWhiteSpace(mediaFile.FilePath) || !File.Exists(mediaFile.FilePath))
                return;

            try
            {
                using var file = TagLib.File.Create(mediaFile.FilePath);
                if (!string.IsNullOrWhiteSpace(file.Tag.Title))
                    mediaFile.Title = file.Tag.Title.Trim();
                else if (string.IsNullOrWhiteSpace(mediaFile.Title))
                    mediaFile.Title = Path.GetFileNameWithoutExtension(mediaFile.FilePath);

                if (!string.IsNullOrWhiteSpace(file.Tag.FirstPerformer))
                    mediaFile.Artist = file.Tag.FirstPerformer.Trim();

                if (!string.IsNullOrWhiteSpace(file.Tag.Album))
                    mediaFile.Album = file.Tag.Album.Trim();

                if (!string.IsNullOrWhiteSpace(file.Tag.FirstGenre))
                    mediaFile.Genre = file.Tag.FirstGenre.Trim();

                if (file.Tag.Year > 0)
                    mediaFile.Year = (int)file.Tag.Year;

                mediaFile.AlbumArt = CreateAlbumArt(file.Tag.Pictures);
            }
            catch
            {
                if (string.IsNullOrWhiteSpace(mediaFile.Title))
                    mediaFile.Title = Path.GetFileNameWithoutExtension(mediaFile.FilePath);
            }
        }

        private static ImageSource? CreateAlbumArt(TagLib.IPicture[] pictures)
        {
            if (pictures == null || pictures.Length == 0)
                return null;

            try
            {
                var data = pictures[0].Data?.Data;
                if (data == null || data.Length < 32)
                    return null;

                using var ms = new MemoryStream(data);
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.DecodePixelWidth = 72;
                bmp.StreamSource = ms;
                bmp.EndInit();
                bmp.Freeze();
                return bmp;
            }
            catch
            {
                return null;
            }
        }
    }
}
