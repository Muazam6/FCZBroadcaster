using System;
using System.Windows;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace FCZBroadcaster.Views
{
    public partial class HowToUseVideoDialog : Window
    {
        private const string VideoUrl = "https://www.friendchatzone.com/softvideo/software_use.mp4";

        public HowToUseVideoDialog()
        {
            InitializeComponent();
            LoadVideo();
        }

        private async void LoadVideo()
        {
            try
            {
                LoadingPanel.Visibility = Visibility.Visible;
                ErrorPanel.Visibility = Visibility.Collapsed;
                
                // Initialize WebView2 if not already initialized
                if (VideoWebView.CoreWebView2 == null)
                {
                    await VideoWebView.EnsureCoreWebView2Async(null);
                }
                
                // Navigate directly to the video URL
                // WebView2 will handle MP4 videos natively with browser controls
                VideoWebView.CoreWebView2?.Navigate(VideoUrl);
            }
            catch (Exception ex)
            {
                LoadingPanel.Visibility = Visibility.Collapsed;
                ErrorPanel.Visibility = Visibility.Visible;
                ErrorTextBlock.Text = $"Error loading video: {ex.Message}\n\nPlease check your internet connection and try again.\n\nVideo URL: {VideoUrl}";
            }
        }

        private void VideoWebView_NavigationCompleted(object? sender, CoreWebView2NavigationCompletedEventArgs e)
        {
            // Handle both success and failure cases
            if (e.IsSuccess)
            {
                LoadingPanel.Visibility = Visibility.Collapsed;
                ErrorPanel.Visibility = Visibility.Collapsed;
            }
            else
            {
                LoadingPanel.Visibility = Visibility.Collapsed;
                ErrorPanel.Visibility = Visibility.Visible;
                string errorMessage = e.WebErrorStatus.ToString();
                ErrorTextBlock.Text = $"Failed to load video.\n\nError: {errorMessage}\n\nPlease check your internet connection and ensure the video URL is accessible.\n\nVideo URL: {VideoUrl}";
            }
        }

        private void RetryButton_Click(object sender, RoutedEventArgs e)
        {
            LoadVideo();
        }

        private void CloseButton_Click(object sender, RoutedEventArgs e)
        {
            this.Close();
        }

        protected override void OnClosed(EventArgs e)
        {
            // Clean up WebView2 resources
            try
            {
                VideoWebView?.Dispose();
            }
            catch { /* Ignore disposal errors */ }
            base.OnClosed(e);
        }
    }
}

