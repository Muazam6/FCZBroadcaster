using System;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using FCZBroadcaster.Helpers;
using FCZBroadcaster.Models;
using FCZBroadcaster.Services.StreamingService;

namespace FCZBroadcaster.Views
{
    /// <summary>Add / edit an Icecast or Shoutcast server, with validation and a real login test.</summary>
    public partial class StreamServerDialog : Window
    {
        private static readonly Regex NonDigits = new("[^0-9]+", RegexOptions.Compiled);
        private readonly bool _isEditMode;
        private bool _syncingPassword;

        public StreamServer StreamServer { get; private set; }

        public StreamServerDialog(StreamServer? existingServer = null)
        {
            InitializeComponent();
            _isEditMode = existingServer != null;
            StreamServer = existingServer ?? new StreamServer
            {
                Name = "New server",
                ServerUrl = string.Empty,
                Port = 8000,
                MountPoint = "/stream",
                Username = "source",
                Protocol = StreamProtocol.Icecast,
                Format = AudioFormat.MP3,
                Bitrate = 128,
                IsEnabled = true,
                AutoReconnect = true
            };

            HeaderTitle.Text = _isEditMode ? "Edit server" : "Add server";
            LoadServerData(StreamServer);
            Loaded += (_, _) => { NameTextBox.Focus(); NameTextBox.SelectAll(); };
        }

        private void LoadServerData(StreamServer server)
        {
            NameTextBox.Text = server.Name;
            HostnameTextBox.Text = server.ServerUrl;
            PortTextBox.Text = server.Port.ToString();
            ServerTypeComboBox.SelectedIndex = server.Protocol == StreamProtocol.Shoutcast ? 1 : 0;
            if (server.Protocol == StreamProtocol.Shoutcast)
            {
                var sid = StreamHelpers.ParseShoutcastStreamId(server.MountPoint);
                SidTextBox.Text = sid?.ToString() ?? string.Empty;
                MountTextBox.Text = "/stream";
                UsernameTextBox.Text = "source";
            }
            else
            {
                MountTextBox.Text = string.IsNullOrWhiteSpace(server.MountPoint) ? "/stream" : server.MountPoint;
                UsernameTextBox.Text = string.IsNullOrWhiteSpace(server.Username) || server.Username == "Username" ? "source" : server.Username;
            }
            PasswordBox.Password = server.Password;
            EnabledToggle.IsChecked = server.IsEnabled || !_isEditMode;
            AutoReconnectCheckBox.IsChecked = server.AutoReconnect;
            UpdateServerTypeUi();
        }

        private bool IsShoutcast => ServerTypeComboBox.SelectedIndex == 1;

        /// <summary>Validates the form and returns a populated copy (does not modify the saved server).</summary>
        private StreamServer? BuildFromForm(bool showErrors)
        {
            string? error = null;
            Control? focus = null;

            string name = (NameTextBox.Text ?? string.Empty).Trim();
            string host = StreamHelpers.NormalizeHost(HostnameTextBox.Text);
            int.TryParse(PortTextBox.Text, out int port);
            string mount = (MountTextBox.Text ?? string.Empty).Trim();

            if (name.Length == 0) { error = "Enter a connection name."; focus = NameTextBox; }
            else if (host.Length == 0) { error = "Enter the server hostname or IP address."; focus = HostnameTextBox; }
            else if (host.Contains(' ') || Uri.CheckHostName(host) == UriHostNameType.Unknown) { error = $"\"{host}\" is not a valid hostname or IP address."; focus = HostnameTextBox; }
            else if (port < 1 || port > 65535) { error = "Enter a port between 1 and 65535."; focus = PortTextBox; }
            else if (!IsShoutcast && (mount.Length == 0 || mount.Contains(' '))) { error = "Enter a mount point such as /stream (no spaces)."; focus = MountTextBox; }
            else if (CurrentPassword.Length == 0) { error = "Enter the source password."; focus = PasswordBox; }

            if (error != null)
            {
                if (showErrors)
                {
                    MessageBox.Show(this, error, "Check the server details", MessageBoxButton.OK, MessageBoxImage.Warning);
                    focus?.Focus();
                }
                return null;
            }

            if (!IsShoutcast && !mount.StartsWith("/")) mount = "/" + mount;
            int? sid = int.TryParse(SidTextBox.Text, out int s) && s > 0 ? s : null;

            return new StreamServer
            {
                Id = StreamServer.Id,
                Name = name,
                ServerUrl = host,
                Port = port,
                Protocol = IsShoutcast ? StreamProtocol.Shoutcast : StreamProtocol.Icecast,
                MountPoint = IsShoutcast ? (sid.HasValue ? "/" + sid.Value : "/") : mount,
                Username = IsShoutcast ? string.Empty : (string.IsNullOrWhiteSpace(UsernameTextBox.Text) ? "source" : UsernameTextBox.Text.Trim()),
                Password = CurrentPassword,
                AutoReconnect = AutoReconnectCheckBox.IsChecked == true,
                IsEnabled = EnabledToggle.IsChecked == true,
                Format = AudioFormat.MP3
            };
        }

        private string CurrentPassword => ShowPasswordToggle.IsChecked == true ? PasswordVisibleBox.Text : PasswordBox.Password;

        private void OkButton_Click(object sender, RoutedEventArgs e)
        {
            var f = BuildFromForm(showErrors: true);
            if (f == null) return;

            StreamServer.Name = f.Name;
            StreamServer.ServerUrl = f.ServerUrl;
            StreamServer.Port = f.Port;
            StreamServer.Protocol = f.Protocol;
            StreamServer.MountPoint = f.MountPoint;
            StreamServer.Username = f.Username;
            StreamServer.Password = f.Password;
            StreamServer.AutoReconnect = f.AutoReconnect;
            StreamServer.IsEnabled = f.IsEnabled;
            StreamServer.Format = AudioFormat.MP3;

            DialogResult = true;
        }

        private void CancelButton_Click(object sender, RoutedEventArgs e) => DialogResult = false;

        private async void TestStreamButton_Click(object sender, RoutedEventArgs e)
        {
            var probe = BuildFromForm(showErrors: true);
            if (probe == null) return;

            TestButton.IsEnabled = false;
            TestButtonText.Text = "Testing…";
            TestResultPanel.Visibility = Visibility.Collapsed;
            try
            {
                var streaming = App.GetService<IStreamingService>();
                var (ok, message) = await streaming.TestConnectionAsync(probe);
                ShowResult(ok, message);
            }
            catch (Exception ex)
            {
                ShowResult(false, ex.Message);
            }
            finally
            {
                TestButton.IsEnabled = true;
                TestButtonText.Text = "Test connection";
            }
        }

        private void ShowResult(bool ok, string message)
        {
            TestResultPanel.Visibility = Visibility.Visible;
            TestResultIcon.Kind = ok ? MaterialDesignThemes.Wpf.PackIconKind.CheckCircle : MaterialDesignThemes.Wpf.PackIconKind.AlertCircle;
            TestResultIcon.Foreground = (Brush)FindResource(ok ? "StudioOkBrush" : "StudioLiveBrush");
            TestResultText.Text = message;
        }

        private void ServerTypeComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateServerTypeUi();

        private void UpdateServerTypeUi()
        {
            if (IcecastFields == null) return;
            bool sc = IsShoutcast;
            IcecastFields.Visibility = sc ? Visibility.Collapsed : Visibility.Visible;
            ShoutcastHintTextBlock.Visibility = sc ? Visibility.Visible : Visibility.Collapsed;
            ShoutcastSidPanel.Visibility = sc ? Visibility.Visible : Visibility.Collapsed;
            PortHintTextBlock.Text = sc ? "Shoutcast: use the source port from your host. If login fails on that port, the next port up is tried automatically." : string.Empty;
            PortHintTextBlock.Visibility = sc ? Visibility.Visible : Visibility.Collapsed;
        }

        private void HostnameTextBox_LostFocus(object sender, RoutedEventArgs e)
        {
            // Pasted "http://host:8010/live" → host, port and mount filled in
            var raw = HostnameTextBox.Text?.Trim() ?? string.Empty;
            if (!raw.Contains("://") && !raw.Contains(':')) return;
            if (Uri.TryCreate(raw.Contains("://") ? raw : "http://" + raw, UriKind.Absolute, out var uri))
            {
                HostnameTextBox.Text = uri.Host;
                if (!uri.IsDefaultPort) PortTextBox.Text = uri.Port.ToString();
                if (!IsShoutcast && uri.AbsolutePath.Length > 1) MountTextBox.Text = uri.AbsolutePath;
            }
        }

        private void ShowPasswordToggle_Changed(object sender, RoutedEventArgs e)
        {
            _syncingPassword = true;
            if (ShowPasswordToggle.IsChecked == true)
            {
                PasswordVisibleBox.Text = PasswordBox.Password;
                PasswordVisibleBox.Visibility = Visibility.Visible;
                PasswordBox.Visibility = Visibility.Collapsed;
            }
            else
            {
                PasswordBox.Password = PasswordVisibleBox.Text;
                PasswordBox.Visibility = Visibility.Visible;
                PasswordVisibleBox.Visibility = Visibility.Collapsed;
                PasswordVisibleBox.Text = string.Empty;
            }
            _syncingPassword = false;
        }

        private void PasswordBox_PasswordChanged(object sender, RoutedEventArgs e) { }

        private void PasswordVisibleBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (_syncingPassword) return;
        }

        private void NumericTextBox_PreviewTextInput(object sender, TextCompositionEventArgs e) =>
            e.Handled = NonDigits.IsMatch(e.Text);
    }
}
