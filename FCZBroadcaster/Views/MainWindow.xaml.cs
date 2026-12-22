using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Forms;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using FCZBroadcaster.Models;
using FCZBroadcaster.Services.Configuration;
using FCZBroadcaster.Services.Diagnostics;
using FCZBroadcaster.Services.Studio;
using FCZBroadcaster.Services.UpdateService;
using FCZBroadcaster.ViewModels;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace FCZBroadcaster.Views
{
    public partial class MainWindow : Window
    {
        private const int WM_DEVICECHANGE = 0x0219;
        private const int DBT_DEVNODES_CHANGED = 0x0007;
        private const int DBT_DEVICEARRIVAL = 0x8000;
        private const int DBT_DEVICEREMOVECOMPLETE = 0x8004;
        private const string FczUrl = "https://www.friendchatzone.com";

        private NotifyIcon? _notifyIcon;
        private readonly IConfigurationService _configurationService;
        private readonly IUpdateService? _updateService;
        private readonly IHotkeyService _hotkeys;
        private readonly INotificationService _notifications;
        private readonly MainViewModel _vm;
        /// <summary>Chat tabs that have been opened. The others are not loaded, which saves memory.</summary>
        private readonly HashSet<WebView2> _chatStarted = new();
        private CoreWebView2Environment? _webViewEnvironment;
        private DispatcherTimer? _deviceListRefreshDebounce;
        private bool _navCollapsed;
        private bool _chatCollapsed;
        private bool _closing;
        private readonly Dictionary<WebView2, bool> _webViewFailed = new();

        public MainWindow(MainViewModel viewModel, IConfigurationService configurationService, IUpdateService updateService,
                          IHotkeyService hotkeyService, INotificationService notificationService)
        {
            InitializeComponent();
            _vm = viewModel;
            _configurationService = configurationService;
            _updateService = updateService;
            _hotkeys = hotkeyService;
            _notifications = notificationService;

            Title = $"FCZBroadcaster {AppConstants.Version}";
            NavVersionText.Text = $"v{AppConstants.Version}";
            AboutVersionText.Text = $"Version {AppConstants.VersionDisplay}";
            DataContext = viewModel;

            InitializeTrayIcon();
            _notifications.TrayBalloon = ShowTrayBalloon;
            _notifications.IsWindowHidden = () => !IsVisible || WindowState == WindowState.Minimized || !IsActive;

            _vm.ConfirmEndBroadcast = ConfirmEndBroadcast;
            _vm.ConfirmRemoveServer = s => System.Windows.MessageBox.Show(this,
                $"Remove \"{s.Name}\" ({s.EndpointDisplay})?\n\nIts saved password is deleted too.",
                "Remove server", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;

            if (viewModel.SettingsViewModel != null)
            {
                viewModel.SettingsViewModel.CustomChatroomUrlChanged += OnCustomChatroomUrlChanged;
                viewModel.SettingsViewModel.HotkeysChanged += OnHotkeysChanged;
                viewModel.SettingsViewModel.EncoderSettingsChanged += OnEncoderSettingsChanged;
            }
            _hotkeys.HotkeyPressed += OnHotkeyPressed;
            _hotkeys.PushToTalkChanged += OnPushToTalkChanged;

            RestoreLayout();

            // WebView2 starts after the window is up so the studio appears instantly
            Dispatcher.InvokeAsync(async () =>
            {
                await Task.Delay(300);
                await InitializeWebView2Async();
            }, DispatcherPriority.Background);

            StateChanged += MainWindow_StateChanged;
            Closing += MainWindow_Closing;
            Loaded += async (_, _) => await CheckForUpdatesOnStartupAsync();
        }

        // ================================================================ window plumbing

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            if (PresentationSource.FromVisual(this) is HwndSource hwndSource)
            {
                hwndSource.AddHook(WndProcHook);
                ApplyNav(_configurationService.Settings.NavCollapsed, save: false);
                _hwnd = hwndSource.Handle;
                ApplyTitleBar(_hwnd, FCZBroadcaster.Models.AppTheme.Find(_configurationService.Settings.Theme));
                FCZBroadcaster.Services.Configuration.ThemeService.ThemeApplied += t => Dispatcher.BeginInvoke(new Action(() => ApplyTitleBar(_hwnd, t)));
                _hotkeys.Attach(hwndSource.Handle);
                ApplyHotkeys();
            }
        }

        protected override void OnClosed(EventArgs e)
        {
            if (PresentationSource.FromVisual(this) is HwndSource hwndSource)
                hwndSource.RemoveHook(WndProcHook);

            _deviceListRefreshDebounce?.Stop();
            _deviceListRefreshDebounce = null;
            try { _hotkeys?.Dispose(); } catch { }

            if (_vm?.SettingsViewModel != null)
            {
                _vm.SettingsViewModel.CustomChatroomUrlChanged -= OnCustomChatroomUrlChanged;
                _vm.SettingsViewModel.HotkeysChanged -= OnHotkeysChanged;
                _vm.SettingsViewModel.EncoderSettingsChanged -= OnEncoderSettingsChanged;
            }
            if (_hotkeys != null)
            {
                _hotkeys.HotkeyPressed -= OnHotkeyPressed;
                _hotkeys.PushToTalkChanged -= OnPushToTalkChanged;
            }
            StateChanged -= MainWindow_StateChanged;
            Closing -= MainWindow_Closing;
            base.OnClosed(e);
        }

        private IntPtr WndProcHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (_hotkeys.HandleMessage(msg, wParam))
            {
                handled = true;
                return IntPtr.Zero;
            }

            if (msg == WM_DEVICECHANGE)
            {
                var eventType = (int)(wParam.ToInt64() & 0xFFFF);
                if (eventType == DBT_DEVNODES_CHANGED || eventType == DBT_DEVICEARRIVAL || eventType == DBT_DEVICEREMOVECOMPLETE)
                    ScheduleAudioInputDeviceRefresh();
            }
            return IntPtr.Zero;
        }

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        private IntPtr _hwnd;

        /// <summary>Caption bar follows the theme (dark or light) on Windows 10 (1809+) and 11.</summary>
        private static void ApplyTitleBar(IntPtr hwnd, FCZBroadcaster.Models.AppTheme theme)
        {
            if (hwnd == IntPtr.Zero) return;
            try
            {
                int on = theme.IsDark ? 1 : 0;
                if (DwmSetWindowAttribute(hwnd, 20, ref on, sizeof(int)) != 0)
                    DwmSetWindowAttribute(hwnd, 19, ref on, sizeof(int));
                var c = theme.IsDark ? System.Windows.Media.Color.FromRgb(0x11, 0x14, 0x19) : theme.BackgroundTop;
                int caption = c.R | (c.G << 8) | (c.B << 16); // COLORREF (BGR)
                DwmSetWindowAttribute(hwnd, 35, ref caption, sizeof(int)); // Windows 11 caption colour (ignored on 10)
                int text = theme.IsDark ? 0x00F1ECE8 : 0x00272220;
                DwmSetWindowAttribute(hwnd, 36, ref text, sizeof(int));
            }
            catch { }
        }

        private void ScheduleAudioInputDeviceRefresh()
        {
            if (_deviceListRefreshDebounce == null)
            {
                _deviceListRefreshDebounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(750) };
                _deviceListRefreshDebounce.Tick += (_, _) =>
                {
                    _deviceListRefreshDebounce?.Stop();
                    _vm.RefreshAvailableInputDevices();
                };
            }
            _deviceListRefreshDebounce.Stop();
            _deviceListRefreshDebounce.Start();
        }

        // ================================================================ layout: navigation + chat panel

        private void RestoreLayout()
        {
            var s = _configurationService.Settings;
            SelectPage(1); // always open on the Studio screen
            Booth.SizeChanged += (_, e) => { if (e.WidthChanged) FitBooth(e.NewSize.Width); };
            if (Booth.ActualWidth > 0) FitBooth(Booth.ActualWidth);

            ChatColumn.Width = new GridLength(Math.Clamp(s.ChatPanelWidth, 300, Math.Max(300, SystemParameters.WorkArea.Width - 800)));
            if (s.ChatPanelCollapsed) SetChatCollapsed(true, save: false);
            if (s.ChatPanelSelectedTab == 1) ChatTabCustom.IsChecked = true;
        }

        private void SelectPage(int page)
        {
            var items = NavPanel.Children.OfType<System.Windows.Controls.RadioButton>().ToList();
            int from = items.FindIndex(b => b.Tag is string t && t == _vm.CurrentPage.ToString());
            int to = items.FindIndex(b => b.Tag is string t && t == page.ToString());
            if (page != _vm.CurrentPage)
            {
                FCZBroadcaster.Controls.Booth.Motion.Direction = to >= from ? 1 : -1;
                FlyOutCurrentPage();
            }
            _vm.CurrentPage = page;
            foreach (var rb in items)
                rb.IsChecked = rb.Tag is string t && t == page.ToString();
            if (to >= 0) GlideNavTo(items[to]);
        }

        private bool _navPlaced;

        /// <summary>Slides the menu highlight to the chosen page with a small bounce.</summary>
        private void GlideNavTo(FrameworkElement item)
        {
            if (!item.IsLoaded || item.ActualHeight < 1)
            {
                item.Loaded += OnNavItemLoaded;
                return;
            }
            double y = item.TranslatePoint(new System.Windows.Point(0, 0), (UIElement)NavBlob.Parent).Y + (item.ActualHeight - NavBlob.Height) / 2;
            if (!_navPlaced || !FCZBroadcaster.Controls.Booth.BoothClock.Enabled)
            {
                _navPlaced = true;
                NavBlobMove.BeginAnimation(System.Windows.Media.TranslateTransform.YProperty, null);
                NavBlobMove.Y = y;
                return;
            }
            NavBlobMove.BeginAnimation(System.Windows.Media.TranslateTransform.YProperty,
                new System.Windows.Media.Animation.DoubleAnimation(y, TimeSpan.FromSeconds(0.45))
                {
                    EasingFunction = new System.Windows.Media.Animation.BackEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut, Amplitude = 0.55 }
                });
        }

        private void OnNavItemLoaded(object sender, RoutedEventArgs e)
        {
            if (sender is System.Windows.Controls.RadioButton rb)
            {
                rb.Loaded -= OnNavItemLoaded;
                if (rb.IsChecked == true) GlideNavTo(rb);
            }
        }

        /// <summary>A picture of the page you are leaving drifts away while the new page springs in.</summary>
        private void FlyOutCurrentPage()
        {
            if (!FCZBroadcaster.Controls.Booth.BoothClock.Enabled || !IsLoaded || PageHost.ActualWidth < 50 || PageHost.ActualHeight < 50)
                return;
            try
            {
                PageGhost.Visibility = Visibility.Collapsed;
                var dpi = System.Windows.Media.VisualTreeHelper.GetDpi(this);
                var shot = new System.Windows.Media.Imaging.RenderTargetBitmap(
                    (int)Math.Ceiling(PageHost.ActualWidth * dpi.DpiScaleX), (int)Math.Ceiling(PageHost.ActualHeight * dpi.DpiScaleY),
                    dpi.PixelsPerInchX, dpi.PixelsPerInchY, System.Windows.Media.PixelFormats.Pbgra32);
                // Painted through a brush so the picture ignores where the page sits inside the window
                var dv = new System.Windows.Media.DrawingVisual();
                using (var dc = dv.RenderOpen())
                    dc.DrawRectangle(new System.Windows.Media.VisualBrush(PageHost) { Stretch = System.Windows.Media.Stretch.None, AlignmentX = System.Windows.Media.AlignmentX.Left, AlignmentY = System.Windows.Media.AlignmentY.Top },
                        null, new Rect(0, 0, PageHost.ActualWidth, PageHost.ActualHeight));
                shot.Render(dv);
                shot.Freeze();
                PageGhost.Source = shot;
                PageGhost.Visibility = Visibility.Visible;

                var group = (System.Windows.Media.TransformGroup)PageGhost.RenderTransform;
                if (group.IsFrozen) { group = group.Clone(); PageGhost.RenderTransform = group; }
                var time = TimeSpan.FromSeconds(0.24);
                var ease = new System.Windows.Media.Animation.CubicEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseIn };
                System.Windows.Media.Animation.DoubleAnimation To(double a, double b) => new(a, b, time) { EasingFunction = ease };
                group.Children[0].BeginAnimation(System.Windows.Media.ScaleTransform.ScaleXProperty, To(1, 0.965));
                group.Children[0].BeginAnimation(System.Windows.Media.ScaleTransform.ScaleYProperty, To(1, 0.965));
                group.Children[1].BeginAnimation(System.Windows.Media.TranslateTransform.YProperty, To(0, -46 * FCZBroadcaster.Controls.Booth.Motion.Direction));
                var fade = To(1, 0);
                fade.Completed += (_, _) =>
                {
                    if (!ReferenceEquals(PageGhost.Source, shot)) return; // a newer page change took over
                    PageGhost.Visibility = Visibility.Collapsed;
                    PageGhost.Source = null;
                };
                PageGhost.BeginAnimation(OpacityProperty, fade);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Page fly-out skipped: {ex.Message}");
                PageGhost.Visibility = Visibility.Collapsed;
            }
        }

        /// <summary>Keeps the booth tidy at every width: speakers shrink, then step aside, when the chatroom is wide.</summary>
        private void FitBooth(double width)
        {
            double speaker = width >= 940 ? 86 : width >= 840 ? 62 : 0;
            SpeakerL.Width = SpeakerR.Width = new GridLength(speaker);
            TowerL.Visibility = TowerR.Visibility = speaker > 0 ? Visibility.Visible : Visibility.Collapsed;
            double deck = (width - speaker * 2 - 232) / 2;
            Resources["DeckTimeSize"] = deck >= 285 ? 27.0 : deck >= 250 ? 22.0 : 18.0;
        }

        private void Nav_Click(object sender, RoutedEventArgs e)
        {
            if (sender is FrameworkElement fe && fe.Tag is string tag && int.TryParse(tag, out int page))
                SelectPage(page);
            // Auto-hide: when the menu was opened with the ☰ button and "keep open" is off, fold it back after a choice
            if (!_navCollapsed && _configurationService.Settings.NavCollapsed)
                ApplyNav(true, save: false);
        }

        private void NavToggle_Click(object sender, RoutedEventArgs e)
        {
            // ☰ opens the full menu temporarily; it folds back to icons after you pick a page.
            ApplyNav(!_navCollapsed, save: false);
        }

        private void ApplyNav(bool collapsed, bool save)
        {
            _navCollapsed = collapsed;
            NavColumn.Width = new GridLength(collapsed ? 56 : 188);
            Resources["NavLabelVisibility"] = collapsed ? Visibility.Collapsed : Visibility.Visible;
            if (save)
            {
                _configurationService.Settings.NavCollapsed = collapsed;
                _configurationService.RequestSave();
            }
        }

        private void ChatSplitter_DragCompleted(object sender, DragCompletedEventArgs e)
        {
            if (_chatCollapsed) return;
            double w = ChatColumn.ActualWidth;
            if (w < 220)
            {
                // Dragged almost shut: collapse instead of leaving an unusable sliver
                SetChatCollapsed(true);
                return;
            }
            _configurationService.Settings.ChatPanelWidth = Math.Round(w);
            _configurationService.RequestSave();
        }

        private void ChatCollapse_Click(object sender, RoutedEventArgs e) => SetChatCollapsed(true);
        private void ChatExpand_Click(object sender, RoutedEventArgs e) => SetChatCollapsed(false);

        /// <summary>
        /// Hides the panel without destroying the WebView2 controls, so the chat stays signed in and
        /// nothing reloads when it is shown again.
        /// </summary>
        private void SetChatCollapsed(bool collapsed, bool save = true)
        {
            _chatCollapsed = collapsed;
            if (collapsed)
            {
                if (ChatColumn.ActualWidth > 260)
                    _configurationService.Settings.ChatPanelWidth = Math.Round(ChatColumn.ActualWidth);
                ChatColumn.MinWidth = 0;
                ChatColumn.Width = new GridLength(0);
                SplitterColumn.Width = new GridLength(0);
                ChatStripColumn.Width = new GridLength(30);
                ChatPanel.Visibility = Visibility.Collapsed;
                ChatSplitter.Visibility = Visibility.Collapsed;
                ChatStrip.Visibility = Visibility.Visible;
            }
            else
            {
                ChatStripColumn.Width = new GridLength(0);
                ChatStrip.Visibility = Visibility.Collapsed;
                SplitterColumn.Width = new GridLength(5);
                ChatSplitter.Visibility = Visibility.Visible;
                ChatColumn.Width = new GridLength(Math.Clamp(_configurationService.Settings.ChatPanelWidth, 300, Math.Max(300, SystemParameters.WorkArea.Width - 800)));
                ChatPanel.Visibility = Visibility.Visible;
                if (IsLoaded) _ = InitializeWebView2Async();
            }
            SetChatMemory(low: collapsed);
            if (save)
            {
                _configurationService.Settings.ChatPanelCollapsed = collapsed;
                _configurationService.RequestSave();
            }
        }

        /// <summary>While the chatroom is hidden the browser gives memory back. The page stays open and signed in.</summary>
        private void SetChatMemory(bool low)
        {
            foreach (var browser in _chatStarted)
            {
                try
                {
                    if (browser.CoreWebView2 != null)
                        browser.CoreWebView2.MemoryUsageTargetLevel = low ? CoreWebView2MemoryUsageTargetLevel.Low : CoreWebView2MemoryUsageTargetLevel.Normal;
                }
                catch { } // older WebView2 runtimes do not support this
            }
        }

        // ================================================================ chatroom (WebView2)

        private WebView2? ActiveBrowser => ChatTabCustom?.IsChecked == true ? CustomChatroomBrowser : FriendChatZoneBrowser;

        private void ChatTab_Checked(object sender, RoutedEventArgs e)
        {
            if (FriendChatZoneBrowser == null || CustomChatroomBrowser == null) return;
            bool custom = ChatTabCustom.IsChecked == true;
            _configurationService.Settings.ChatPanelSelectedTab = custom ? 1 : 0;
            _configurationService.RequestSave();
            UpdateChatVisibility();
            if (IsLoaded) _ = InitializeWebView2Async(); // second tab loads the first time it is opened
        }

        private void UpdateChatVisibility()
        {
            if (FriendChatZoneBrowser == null || CustomChatroomBrowser == null) return;
            bool custom = ChatTabCustom.IsChecked == true;
            var active = custom ? CustomChatroomBrowser : FriendChatZoneBrowser;
            var inactive = custom ? FriendChatZoneBrowser : CustomChatroomBrowser;
            bool failed = _webViewFailed.TryGetValue(active, out var f) && f;

            inactive.Visibility = Visibility.Collapsed;
            active.Visibility = failed ? Visibility.Collapsed : Visibility.Visible;
            ChatErrorPanel.Visibility = failed ? Visibility.Visible : Visibility.Collapsed;
            if (!failed && active.CoreWebView2 != null) ChatLoadingPanel.Visibility = Visibility.Collapsed;
        }

        private async Task InitializeWebView2Async()
        {
            // Nothing is loaded while the chatroom is hidden: each chat site uses a lot of memory
            if (_chatCollapsed || _closing) return;
            var browser = ActiveBrowser;
            if (browser == null || !_chatStarted.Add(browser)) return;
            ChatErrorPanel.Visibility = Visibility.Collapsed;
            ChatLoadingPanel.Visibility = Visibility.Visible;
            browser.Visibility = Visibility.Collapsed;

            try
            {
                // Same profile folder as earlier versions: chatroom logins and cookies are preserved
                string cacheFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FCZBroadcaster", "WebView2");
                Directory.CreateDirectory(cacheFolder);
                _webViewEnvironment ??= await CoreWebView2Environment.CreateAsync(browserExecutableFolder: null, userDataFolder: cacheFolder, options: null);

                await SetupBrowserAsync(browser, ReferenceEquals(browser, FriendChatZoneBrowser) ? FczUrl : _configurationService.Settings.CustomChatroomUrl);
                AppLog.Info("Chatroom", $"WebView2 ready ({_webViewEnvironment.BrowserVersionString})");
            }
            catch (WebView2RuntimeNotFoundException)
            {
                _chatStarted.Remove(browser);
                ShowChatError("WebView2 Runtime is not installed",
                    "The chatroom needs the free Microsoft Edge WebView2 Runtime. Broadcasting works without it.", runtimeMissing: true);
                AppLog.Error("Chatroom", "WebView2 Runtime not found");
            }
            catch (Exception ex)
            {
                _chatStarted.Remove(browser);
                ShowChatError("The chatroom could not start", ex.Message, runtimeMissing: false);
                AppLog.Error("Chatroom", "WebView2 initialisation failed", ex);
            }
        }

        private async Task SetupBrowserAsync(WebView2 browser, string url)
        {
            await browser.EnsureCoreWebView2Async(_webViewEnvironment);
            var core = browser.CoreWebView2;
            if (core == null) return;

            var settings = core.Settings;
            settings.AreDevToolsEnabled = false;
            settings.AreDefaultContextMenusEnabled = true;
            settings.IsStatusBarEnabled = false;
            settings.IsZoomControlEnabled = true;
            settings.AreDefaultScriptDialogsEnabled = true;

            core.NavigationCompleted += (_, args) => OnNavigationCompleted(browser, args);
            core.ProcessFailed += (_, args) => OnBrowserProcessFailed(browser, args);
            // Links that try to open a new window stay inside the panel instead of spawning a bare popup
            core.NewWindowRequested += (_, args) =>
            {
                if (Uri.TryCreate(args.Uri, UriKind.Absolute, out var u) && (u.Scheme == Uri.UriSchemeHttps || u.Scheme == Uri.UriSchemeHttp))
                {
                    args.Handled = true;
                    core.Navigate(args.Uri);
                }
            };

            core.Navigate(url);
        }

        private void OnNavigationCompleted(WebView2 browser, CoreWebView2NavigationCompletedEventArgs args)
        {
            if (args.IsSuccess)
            {
                _webViewFailed[browser] = false;
                if (ReferenceEquals(browser, ActiveBrowser)) ChatLoadingPanel.Visibility = Visibility.Collapsed;
                UpdateChatVisibility();
                return;
            }
            if (args.WebErrorStatus == CoreWebView2WebErrorStatus.OperationCanceled) return;

            _webViewFailed[browser] = true;
            AppLog.Warn("Chatroom", $"Page failed to load ({args.WebErrorStatus})");
            if (ReferenceEquals(browser, ActiveBrowser))
                ShowChatError("The chatroom could not be loaded",
                    $"{FriendlyWebError(args.WebErrorStatus)} Your broadcast is not affected.", runtimeMissing: false);
        }

        private void OnBrowserProcessFailed(WebView2 browser, CoreWebView2ProcessFailedEventArgs args)
        {
            AppLog.Warn("Chatroom", $"Browser process failed: {args.ProcessFailedKind}");
            _webViewFailed[browser] = true;
            Dispatcher.BeginInvoke(() =>
            {
                if (ReferenceEquals(browser, ActiveBrowser))
                    ShowChatError("The chatroom stopped responding", "Press Try again to reload it. Your broadcast keeps running.", runtimeMissing: false);
            });
        }

        private static string FriendlyWebError(CoreWebView2WebErrorStatus s) => s switch
        {
            CoreWebView2WebErrorStatus.Disconnected or CoreWebView2WebErrorStatus.ConnectionAborted or CoreWebView2WebErrorStatus.ConnectionReset
                => "The internet connection was interrupted.",
            CoreWebView2WebErrorStatus.HostNameNotResolved => "The site address could not be found (no internet or DNS problem).",
            CoreWebView2WebErrorStatus.Timeout => "The site took too long to respond.",
            CoreWebView2WebErrorStatus.CannotConnect => "The site could not be reached.",
            _ => $"Error: {s}."
        };

        private void ShowChatError(string title, string text, bool runtimeMissing)
        {
            ChatLoadingPanel.Visibility = Visibility.Collapsed;
            ChatErrorTitle.Text = title;
            ChatErrorText.Text = text;
            ChatInstallRuntimeButton.Visibility = runtimeMissing ? Visibility.Visible : Visibility.Collapsed;
            ChatRetryButton.Visibility = runtimeMissing ? Visibility.Collapsed : Visibility.Visible;
            FriendChatZoneBrowser.Visibility = Visibility.Collapsed;
            CustomChatroomBrowser.Visibility = Visibility.Collapsed;
            ChatErrorPanel.Visibility = Visibility.Visible;
        }

        private void ChatRetry_Click(object sender, RoutedEventArgs e)
        {
            var b = ActiveBrowser;
            if (b == null) return;
            ChatErrorPanel.Visibility = Visibility.Collapsed;
            if (b.CoreWebView2 == null)
            {
                _chatStarted.Remove(b);
                _ = InitializeWebView2Async();
                return;
            }
            _webViewFailed[b] = false;
            ChatLoadingPanel.Visibility = Visibility.Visible;
            try
            {
                var src = b.CoreWebView2.Source;
                if (string.IsNullOrEmpty(src) || src == "about:blank")
                    b.CoreWebView2.Navigate(ReferenceEquals(b, FriendChatZoneBrowser) ? FczUrl : _configurationService.Settings.CustomChatroomUrl);
                else
                    b.CoreWebView2.Reload();
            }
            catch (Exception ex)
            {
                ShowChatError("The chatroom could not be reloaded", ex.Message, false);
            }
            b.Visibility = Visibility.Visible;
        }

        private void InstallWebView2_Click(object sender, RoutedEventArgs e) =>
            OpenUrl("https://go.microsoft.com/fwlink/p/?LinkId=2124703");

        private void OnCustomChatroomUrlChanged(object? sender, string newUrl)
        {
            try
            {
                CustomChatroomBrowser?.CoreWebView2?.Navigate(newUrl);
                ChatTabCustom.IsChecked = true;
                AppLog.Info("Chatroom", "Second chatroom tab updated");
            }
            catch (Exception ex)
            {
                AppLog.Warn("Chatroom", $"Could not open the custom chatroom: {ex.Message}");
            }
        }

        private void RefreshChatroom_Click(object sender, RoutedEventArgs e)
        {
            try { ActiveBrowser?.CoreWebView2?.Reload(); }
            catch (Exception ex) { AppLog.Warn("Chatroom", $"Reload failed: {ex.Message}"); }
        }

        private void ChatBack_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var core = ActiveBrowser?.CoreWebView2;
                if (core != null && core.CanGoBack) core.GoBack();
            }
            catch { }
        }

        private void OpenChatroomInBrowser_Click(object sender, RoutedEventArgs e)
        {
            string url = ActiveBrowser?.CoreWebView2?.Source ?? FczUrl;
            if (!url.StartsWith("http", StringComparison.OrdinalIgnoreCase)) url = FczUrl;
            OpenUrl(url);
        }

        private void OpenWebsite_Click(object sender, RoutedEventArgs e) => OpenUrl(FczUrl);

        private void OpenUrl(string url)
        {
            try
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo { FileName = url, UseShellExecute = true });
            }
            catch (Exception ex)
            {
                _notifications.Notify(AppLogLevel.Error, "Could not open the browser", ex.Message);
            }
        }

        // ================================================================ hotkeys

        private void ApplyHotkeys()
        {
            var s = _configurationService.Settings;
            var map = new Dictionary<HotkeyAction, string>
            {
                [HotkeyAction.ToggleMic] = s.HotkeyToggleMic,
                [HotkeyAction.ToggleRecording] = s.HotkeyToggleRecording,
                [HotkeyAction.ToggleChatPanel] = s.HotkeyToggleChatPanel,
                [HotkeyAction.GoLive] = s.HotkeyGoLive,
            };
            var errors = _hotkeys.Apply(s.GlobalHotkeysEnabled, map, s.GlobalHotkeysEnabled ? s.HotkeyPushToTalk : string.Empty);
            if (_vm.SettingsViewModel != null)
                _vm.SettingsViewModel.HotkeyStatus = errors.Count == 0 ? string.Empty
                    : string.Join("  ·  ", errors.Select(kv => $"{kv.Key}: {kv.Value}"));
            _vm.RefreshHotkeyInfo();
        }

        private void OnHotkeysChanged(object? sender, EventArgs e) => ApplyHotkeys();

        private void OnEncoderSettingsChanged(object? sender, EventArgs e)
        {
            _vm.RefreshEncoderInfo();
            _notifications.TrayNotificationsEnabled = _configurationService.Settings.ShowTrayNotifications;
        }

        private void OnHotkeyPressed(object? sender, HotkeyAction action)
        {
            switch (action)
            {
                case HotkeyAction.ToggleMic:
                    _vm.ToggleMicCommand.Execute(null);
                    _notifications.Notify(_vm.IsMicMuted ? AppLogLevel.Info : AppLogLevel.Success, _vm.IsMicMuted ? "Microphone off" : "Microphone live", "Hotkey", "Audio", log: false);
                    break;
                case HotkeyAction.ToggleRecording:
                    _vm.ToggleRecordingCommand.Execute(null);
                    break;
                case HotkeyAction.ToggleChatPanel:
                    SetChatCollapsed(!_chatCollapsed);
                    break;
                case HotkeyAction.GoLive:
                    _vm.ToggleBroadcastCommand.Execute(null);
                    break;
            }
        }

        private void OnPushToTalkChanged(object? sender, bool down) =>
            Dispatcher.BeginInvoke(() => _vm.SetPushToTalk(down));

        /// <summary>Hotkey capture box: records the pressed combination as text.</summary>
        private void HotkeyBox_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
        {
            if (sender is not System.Windows.Controls.TextBox box) return;
            e.Handled = true;
            var key = e.Key == Key.System ? e.SystemKey : e.Key;

            if (key is Key.Back or Key.Delete or Key.Escape)
            {
                SetHotkeyText(box, string.Empty);
                return;
            }
            if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin or Key.Tab)
                return;

            bool single = box.Tag as string == "single";
            var gesture = new KeyGesture2(single ? ModifierKeys.None : Keyboard.Modifiers, key);
            if (!single && gesture.Modifiers == ModifierKeys.None && !(key >= Key.F1 && key <= Key.F24))
            {
                _notifications.Notify(AppLogLevel.Warning, "Hotkeys", "Use Ctrl, Alt or Shift with a letter (e.g. Ctrl+Alt+M), so typing in the chatroom isn't affected.", "Hotkeys", log: false);
                return;
            }
            SetHotkeyText(box, gesture.ToString());
        }

        private static void SetHotkeyText(System.Windows.Controls.TextBox box, string text)
        {
            box.Text = text;
            box.GetBindingExpression(System.Windows.Controls.TextBox.TextProperty)?.UpdateSource();
        }

        // ================================================================ updates, settings, dialogs

        private async Task CheckForUpdatesOnStartupAsync()
        {
            if (_updateService == null || !_configurationService.Settings.CheckForUpdatesOnStartup)
                return;
            try
            {
                await Task.Delay(2500);
                if (!IsLoaded) return;
                var result = await _updateService.CheckForUpdatesAsync();
                if (result.UpdateAvailable)
                    await Dispatcher.InvokeAsync(() => ShowUpdateDialog(result));
            }
            catch { /* never block the app on update checks */ }
        }

        private async void CheckUpdatesNow_Click(object sender, RoutedEventArgs e)
        {
            if (_updateService == null) return;
            try
            {
                var result = await _updateService.CheckForUpdatesAsync();
                if (result.UpdateAvailable) ShowUpdateDialog(result);
                else if (!string.IsNullOrEmpty(result.Error))
                    _notifications.Notify(AppLogLevel.Warning, "Update check failed", result.Error, "App");
                else
                    _notifications.Notify(AppLogLevel.Success, "You're up to date", $"FCZBroadcaster {AppConstants.Version} is the latest version.", "App");
            }
            catch (Exception ex)
            {
                _notifications.Notify(AppLogLevel.Warning, "Update check failed", ex.Message, "App");
            }
        }

        private void ShowUpdateDialog(UpdateCheckResult result)
        {
            try
            {
                _notifyIcon?.ShowBalloonTip(8000, "FCZBroadcaster update", $"v{result.LatestVersion} is available.", ToolTipIcon.Info);
            }
            catch { }

            var dialog = new UpdateAvailableDialog(result) { Owner = this };
            var accepted = dialog.ShowDialog();
            if (accepted == true && dialog.OpenStore && _updateService != null)
                _updateService.OpenUpdatePage(result);
            else if (dialog.SkipThisVersion)
            {
                _configurationService.Settings.SkippedUpdateVersion = result.LatestVersion;
                try { _configurationService.SaveSettings(); } catch { }
            }
        }

        private void ResetSettings_Click(object sender, RoutedEventArgs e)
        {
            var answer = System.Windows.MessageBox.Show(this,
                "Restore default preferences?\n\nYour servers, passwords, station profiles, playlist and effects are kept. A backup of the current settings is saved first.",
                "Reset preferences", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);
            if (answer == MessageBoxResult.Yes)
            {
                _vm.SettingsViewModel.ResetSettingsCommand.Execute(null);
                ApplyHotkeys();
                AppLog.Info("Settings", "Preferences reset to defaults (servers and profiles kept)");
            }
        }

        private bool ConfirmEndBroadcast() =>
            System.Windows.MessageBox.Show(this, "End the broadcast and disconnect from all servers?", "End broadcast",
                MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;

        private static readonly Regex NonDigits = new("[^0-9]+", RegexOptions.Compiled);
        private void Numeric_PreviewTextInput(object sender, TextCompositionEventArgs e) => e.Handled = NonDigits.IsMatch(e.Text);

        private void TroubleshootingMenuItem_Click(object sender, RoutedEventArgs e) =>
            ShowDialogSafe(() => new TroubleshootingDialog { WindowStartupLocation = WindowStartupLocation.CenterOwner });

        private void LicenseAgreementMenuItem_Click(object sender, RoutedEventArgs e) =>
            ShowDialogSafe(() => new LicenseAgreementDialog());

        private void AboutMenuItem_Click(object sender, RoutedEventArgs e) =>
            ShowDialogSafe(() => new AboutDialog());

        private void HowToUseButton_Click(object sender, RoutedEventArgs e) =>
            ShowDialogSafe(() => new HowToUseVideoDialog { WindowStartupLocation = WindowStartupLocation.CenterOwner });

        private void ShowDialogSafe(Func<Window> create)
        {
            try
            {
                var w = create();
                w.Owner = this;
                w.ShowDialog();
            }
            catch (Exception ex)
            {
                AppLog.Error("App", "Dialog failed to open", ex);
                _notifications.Notify(AppLogLevel.Error, "Could not open window", ex.Message, log: false);
            }
        }

        private void ShowModeNormal_Click(object sender, RoutedEventArgs e) => SetShowMode(false);
        private void ShowModeCaller_Click(object sender, RoutedEventArgs e) => SetShowMode(true);

        private void SetShowMode(bool caller)
        {
            try
            {
                if (_vm.IsCallerShowMode == caller) return;
                _vm.SwitchShowMode(caller);
                AppLog.Info("Broadcast", caller ? "Caller show mode (browser audio captured)" : "Normal show mode");
            }
            catch (Exception ex)
            {
                AppLog.Error("Broadcast", "Show mode switch failed", ex);
            }
        }

        private void GoToServers_Click(object sender, RoutedEventArgs e) => SelectPage(4);
        private void PresenterChip_Click(object sender, RoutedEventArgs e) => SelectPage(7);

        // ================================================================ tray

        private void InitializeTrayIcon()
        {
            try
            {
                _notifyIcon = new NotifyIcon
                {
                    Icon = System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath ?? System.Reflection.Assembly.GetExecutingAssembly().Location),
                    Visible = true,
                    Text = "FCZBroadcaster"
                };
                _notifyIcon.DoubleClick += (_, _) => RestoreFromTray();

                var menu = new ContextMenuStrip();
                menu.Items.Add("Open FCZBroadcaster", null, (_, _) => RestoreFromTray());
                menu.Items.Add("Microphone on / off", null, (_, _) => Dispatcher.BeginInvoke(() => _vm.ToggleMicCommand.Execute(null)));
                menu.Items.Add(new ToolStripSeparator());
                menu.Items.Add("Exit", null, (_, _) => Dispatcher.BeginInvoke(() => Close()));
                _notifyIcon.ContextMenuStrip = menu;
            }
            catch (Exception ex)
            {
                AppLog.Warn("App", $"Tray icon unavailable: {ex.Message}");
            }
        }

        private void RestoreFromTray()
        {
            Show();
            if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
            Activate();
        }

        private void ShowTrayBalloon(AppLogLevel level, string title, string message)
        {
            try
            {
                _notifyIcon?.ShowBalloonTip(6000, string.IsNullOrWhiteSpace(title) ? "FCZBroadcaster" : title, message,
                    level == AppLogLevel.Error ? ToolTipIcon.Error : level == AppLogLevel.Warning ? ToolTipIcon.Warning : ToolTipIcon.Info);
            }
            catch { }
        }

        private void MainWindow_StateChanged(object? sender, EventArgs e)
        {
            if (WindowState == WindowState.Minimized && _configurationService.Settings.MinimizeToTray)
            {
                Hide();
                if (_vm.IsStreaming)
                    ShowTrayBalloon(AppLogLevel.Info, "Still on air", "FCZBroadcaster keeps broadcasting in the tray.");
            }
        }

        private void MainWindow_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
        {
            if (!_closing && _vm.IsStreaming)
            {
                var answer = System.Windows.MessageBox.Show(this,
                    "You are on air. Closing FCZBroadcaster ends the broadcast.\n\nEnd the broadcast and exit?",
                    "Exit FCZBroadcaster", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
                if (answer != MessageBoxResult.Yes)
                {
                    e.Cancel = true;
                    return;
                }
            }
            _closing = true;

            try
            {
                if (!_chatCollapsed && ChatColumn.ActualWidth > 260)
                {
                    _configurationService.Settings.ChatPanelWidth = Math.Round(ChatColumn.ActualWidth);
                    _configurationService.RequestSave();
                }

                try { FriendChatZoneBrowser?.Dispose(); } catch { }
                try { CustomChatroomBrowser?.Dispose(); } catch { }

                if (_vm.IsStreaming)
                    _vm.StopStreamingCore(waitForDisconnect: true);
                try { _vm.Dispose(); }
                catch (Exception ex) { AppLog.Error("App", "Error while closing", ex); }

                if (_notifyIcon != null)
                {
                    try { _notifyIcon.Visible = false; _notifyIcon.Dispose(); } catch { }
                    _notifyIcon = null;
                }
            }
            catch (Exception ex)
            {
                AppLog.Error("App", "Error while closing", ex);
            }
        }

        // ================================================================ playlist / deck drag & drop (unchanged behaviour)

        private System.Windows.Point _dragStartPoint;
        private PlaylistItem? _draggedItem;
        private DataGridRow? _lastHighlightedRow;

        private void PlaylistDataGrid_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            _dragStartPoint = e.GetPosition(null);
            var row = FindParent<DataGridRow>((DependencyObject)e.OriginalSource);
            if (row != null) _draggedItem = row.Item as PlaylistItem;
        }

        private void PlaylistDataGrid_PreviewMouseMove(object sender, System.Windows.Input.MouseEventArgs e)
        {
            if (e.LeftButton != MouseButtonState.Pressed || _draggedItem == null) return;
            var position = e.GetPosition(null);
            if (Math.Abs(position.X - _dragStartPoint.X) > SystemParameters.MinimumHorizontalDragDistance ||
                Math.Abs(position.Y - _dragStartPoint.Y) > SystemParameters.MinimumVerticalDragDistance)
            {
                var dataObject = new System.Windows.DataObject("PlaylistItem", _draggedItem);
                System.Windows.DragDrop.DoDragDrop(PlaylistDataGrid, dataObject, System.Windows.DragDropEffects.Move | System.Windows.DragDropEffects.Copy);
                _draggedItem = null;
                ClearDropHighlight();
            }
        }

        private void DeckCard_DragOver(object sender, System.Windows.DragEventArgs e)
        {
            e.Effects = e.Data.GetDataPresent("PlaylistItem") ? System.Windows.DragDropEffects.Copy : System.Windows.DragDropEffects.None;
            e.Handled = true;
        }

        private async void Deck1Card_Drop(object sender, System.Windows.DragEventArgs e)
        {
            if (e.Data.GetData("PlaylistItem") is PlaylistItem item && item.MediaFile != null)
            {
                await _vm.Deck1ViewModel.LoadTrack(item.MediaFile);
                await _vm.PlaylistViewModel.RemoveTrackItem(item);
            }
        }

        private async void Deck2Card_Drop(object sender, System.Windows.DragEventArgs e)
        {
            if (e.Data.GetData("PlaylistItem") is PlaylistItem item && item.MediaFile != null)
            {
                await _vm.Deck2ViewModel.LoadTrack(item.MediaFile);
                await _vm.PlaylistViewModel.RemoveTrackItem(item);
            }
        }

        private void PlaylistDataGrid_DragOver(object sender, System.Windows.DragEventArgs e)
        {
            if (e.Data.GetDataPresent(System.Windows.DataFormats.FileDrop))
            {
                e.Effects = System.Windows.DragDropEffects.Copy;
            }
            else if (e.Data.GetDataPresent("PlaylistItem"))
            {
                e.Effects = System.Windows.DragDropEffects.Move;
                var scrollViewer = FindVisualChild<ScrollViewer>(PlaylistDataGrid);
                if (scrollViewer != null)
                {
                    var position = e.GetPosition(PlaylistDataGrid);
                    if (position.Y < 50) scrollViewer.ScrollToVerticalOffset(scrollViewer.VerticalOffset - 3);
                    else if (position.Y > PlaylistDataGrid.ActualHeight - 50) scrollViewer.ScrollToVerticalOffset(scrollViewer.VerticalOffset + 3);
                }

                var targetRow = FindParent<DataGridRow>(e.OriginalSource as DependencyObject);
                if (_lastHighlightedRow != null && _lastHighlightedRow != targetRow) ClearDropHighlight();
                if (targetRow != null)
                {
                    targetRow.BorderBrush = (System.Windows.Media.Brush)FindResource("StudioAccent");
                    targetRow.BorderThickness = new Thickness(0, 2, 0, 0);
                    _lastHighlightedRow = targetRow;
                }
            }
            else
            {
                e.Effects = System.Windows.DragDropEffects.None;
            }
            e.Handled = true;
        }

        private void PlaylistDataGrid_DragLeave(object sender, System.Windows.DragEventArgs e) => ClearDropHighlight();

        private void ClearDropHighlight()
        {
            if (_lastHighlightedRow == null) return;
            _lastHighlightedRow.BorderBrush = null;
            _lastHighlightedRow.BorderThickness = new Thickness(0);
            _lastHighlightedRow = null;
        }

        private static readonly string[] AudioExtensions = { ".mp3", ".wav", ".flac", ".ogg", ".m4a", ".aac", ".wma" };

        private async void PlaylistDataGrid_Drop(object sender, System.Windows.DragEventArgs e)
        {
            e.Handled = true;
            ClearDropHighlight();

            if (e.Data.GetDataPresent(System.Windows.DataFormats.FileDrop))
            {
                if (e.Data.GetData(System.Windows.DataFormats.FileDrop) is not string[] files || files.Length == 0) return;
                int added = 0;
                foreach (var path in files)
                {
                    try
                    {
                        IEnumerable<string> candidates = File.Exists(path) ? new[] { path }
                            : Directory.Exists(path) ? Directory.GetFiles(path, "*.*", SearchOption.TopDirectoryOnly) : Array.Empty<string>();
                        foreach (var f in candidates.Where(f => AudioExtensions.Contains(Path.GetExtension(f).ToLowerInvariant())))
                        {
                            await _vm.PlaylistViewModel.AddMediaFile(f);
                            added++;
                        }
                    }
                    catch (Exception ex)
                    {
                        AppLog.Warn("Playlist", $"Could not add {Path.GetFileName(path)}: {ex.Message}");
                    }
                }
                if (added > 0) _notifications.Notify(AppLogLevel.Success, "Queue", $"Added {added} song(s).", "Playlist", log: false);
            }
            else if (e.Data.GetData("PlaylistItem") is PlaylistItem draggedItem && _vm.PlaylistViewModel.CurrentPlaylist != null)
            {
                var targetRow = FindParent<DataGridRow>(e.OriginalSource as DependencyObject);
                if (targetRow?.Item is PlaylistItem targetItem)
                {
                    int newIndex = _vm.PlaylistViewModel.CurrentPlaylist.Items.IndexOf(targetItem);
                    _vm.PlaylistViewModel.ReorderPlaylistItem(draggedItem, newIndex);
                }
            }
        }

        private void HistoryDataGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            try
            {
                if (_vm.HistoryViewModel?.SelectedHistoryItem != null)
                    _vm.HistoryViewModel.AddToPlaylistCommand.Execute(_vm.HistoryViewModel.SelectedHistoryItem);
            }
            catch (Exception ex)
            {
                AppLog.Warn("Playlist", $"Could not add history item: {ex.Message}");
            }
        }

        private static T? FindParent<T>(DependencyObject? child) where T : DependencyObject
        {
            while (child != null)
            {
                child = child is System.Windows.Media.Visual or System.Windows.Media.Media3D.Visual3D
                    ? System.Windows.Media.VisualTreeHelper.GetParent(child)
                    : LogicalTreeHelper.GetParent(child);
                if (child is T t) return t;
            }
            return null;
        }

        private static T? FindVisualChild<T>(DependencyObject parent) where T : DependencyObject
        {
            for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(parent); i++)
            {
                var child = System.Windows.Media.VisualTreeHelper.GetChild(parent, i);
                if (child is T t) return t;
                var nested = FindVisualChild<T>(child);
                if (nested != null) return nested;
            }
            return null;
        }
    }
}
