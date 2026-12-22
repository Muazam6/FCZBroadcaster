using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FCZBroadcaster.Services.Configuration;
using System;
using System.IO;
using System.Linq;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace FCZBroadcaster.ViewModels
{
    /// <summary>The presenter's on-air identity (role, name, photo) shown in the header.</summary>
    public partial class SettingsViewModel
    {
        public string[] PresenterRoleOptions { get; } = { "RJ", "DJ", "Host", "Presenter", "Guest" };

        [ObservableProperty] private string _presenterRole = "RJ";
        [ObservableProperty] private string _presenterName = string.Empty;
        [ObservableProperty] private ImageSource? _presenterPhoto;

        public string PresenterDisplay => string.IsNullOrWhiteSpace(PresenterName)
            ? "Set your name"
            : $"{PresenterRole} {PresenterName.Trim()}";

        public string PresenterInitials
        {
            get
            {
                var parts = (PresenterName ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length == 0) return (PresenterRole ?? "RJ").Length > 0 ? PresenterRole!.Substring(0, 1) : "?";
                return string.Concat(parts.Take(2).Select(p => char.ToUpperInvariant(p[0])));
            }
        }

        public bool HasPresenterPhoto => PresenterPhoto != null;

        partial void OnPresenterRoleChanged(string value) => RaisePresenter();
        partial void OnPresenterNameChanged(string value) => RaisePresenter();
        partial void OnPresenterPhotoChanged(ImageSource? value) => OnPropertyChanged(nameof(HasPresenterPhoto));

        private void RaisePresenter()
        {
            OnPropertyChanged(nameof(PresenterDisplay));
            OnPropertyChanged(nameof(PresenterInitials));
        }

        private void LoadPresenter()
        {
            var s = _configurationService.Settings;
            PresenterRole = string.IsNullOrWhiteSpace(s.PresenterRole) ? "RJ" : s.PresenterRole;
            PresenterName = s.PresenterName ?? string.Empty;
            PresenterPhoto = LoadPhoto(s.PresenterPhotoPath);
        }

        private void SavePresenter()
        {
            var s = _configurationService.Settings;
            s.PresenterRole = PresenterRole;
            s.PresenterName = (PresenterName ?? string.Empty).Trim();
        }

        private static ImageSource? LoadPhoto(string? path)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return null;
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad; // do not keep the file locked
                bmp.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
                bmp.DecodePixelWidth = 128;
                bmp.UriSource = new Uri(path, UriKind.Absolute);
                bmp.EndInit();
                bmp.Freeze();
                return bmp;
            }
            catch { return null; }
        }

        [RelayCommand]
        private void BrowsePresenterPhoto()
        {
            var dlg = new Microsoft.Win32.OpenFileDialog
            {
                Title = "Choose your profile picture",
                Filter = "Pictures|*.png;*.jpg;*.jpeg;*.bmp;*.gif"
            };
            if (dlg.ShowDialog() != true) return;
            try
            {
                // Copy into the app's data folder so the picture stays even if the original is moved.
                var dest = Path.Combine(ConfigurationService.UserDataFolder, "presenter_photo" + Path.GetExtension(dlg.FileName).ToLowerInvariant());
                foreach (var old in Directory.GetFiles(ConfigurationService.UserDataFolder, "presenter_photo.*"))
                    try { File.Delete(old); } catch { }
                File.Copy(dlg.FileName, dest, true);
                _configurationService.Settings.PresenterPhotoPath = dest;
                _configurationService.SaveSettings();
                PresenterPhoto = LoadPhoto(dest);
            }
            catch (Exception ex)
            {
                StatusMessage = "⚠ Could not use that picture: " + ex.Message;
            }
        }

        [RelayCommand]
        private void ClearPresenterPhoto()
        {
            _configurationService.Settings.PresenterPhotoPath = string.Empty;
            _configurationService.SaveSettings();
            PresenterPhoto = null;
        }
    }
}
