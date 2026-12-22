using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using FCZBroadcaster.Services.AudioService;
using FCZBroadcaster.Services.StreamingService;
using FCZBroadcaster.Services.EncodingService;
using FCZBroadcaster.Services.RecordingService;
using FCZBroadcaster.Services.PlaylistService;
using FCZBroadcaster.Services.DeckService;
using FCZBroadcaster.Services.MetadataService;
using FCZBroadcaster.Services.SchedulerService;
using FCZBroadcaster.Services.Configuration;
using FCZBroadcaster.Services.HistoryService;
using FCZBroadcaster.Services.UpdateService;
using FCZBroadcaster.Services.Diagnostics;
using FCZBroadcaster.Services.Studio;
using FCZBroadcaster.ViewModels;
using FCZBroadcaster.Views;

namespace FCZBroadcaster
{
    public partial class App : Application
    {
        private readonly IHost _host;
        private static bool _comboBoxClickHandlerRegistered;
        private System.Threading.Mutex? _singleInstanceMutex;
        private System.Threading.EventWaitHandle? _activateEvent;
        private const string InstanceName = "FCZBroadcaster.Studio.SingleInstance";

        public App()
        {
            // Attach global exception handlers early
            AppDomain.CurrentDomain.UnhandledException += CurrentDomain_UnhandledException;
            TaskScheduler.UnobservedTaskException += TaskScheduler_UnobservedTaskException;
            this.DispatcherUnhandledException += App_DispatcherUnhandledException;

            _host = Host.CreateDefaultBuilder()
                .ConfigureServices((context, services) =>
                {
                    // Register Services
                    services.AddSingleton<IAudioCaptureService, AudioCaptureService>();
                    services.AddSingleton<ISystemAudioCaptureService, SystemAudioCaptureService>();
                    services.AddSingleton<IAudioProcessingService, AudioProcessingService>();
                    services.AddSingleton<IStreamingService, StreamingService>();
                    services.AddSingleton<IEncodingService, EncodingService>();
                    services.AddSingleton<IRecordingService, RecordingService>();
                    services.AddSingleton<IPlaylistService, PlaylistService>();
                    services.AddSingleton<IDualDeckService, DualDeckService>();
                    services.AddSingleton<IMetadataService, MetadataService>();
                    services.AddSingleton<ISchedulerService, SchedulerService>();
                    services.AddSingleton<IConfigurationService, ConfigurationService>();
                    services.AddSingleton<IThemeService, ThemeService>();
                    services.AddSingleton<IHistoryService, HistoryService>();
                    services.AddSingleton<IUpdateService, UpdateService>();
                    services.AddSingleton<INotificationService, NotificationService>();
                    services.AddSingleton<ISessionHistoryService, SessionHistoryService>();
                    services.AddSingleton<IAudioToolsService, AudioToolsService>();
                    services.AddSingleton<IHotkeyService, HotkeyService>();

                    // Register ViewModels
                    services.AddSingleton<MainViewModel>();
                    services.AddSingleton<AudioInputViewModel>();
                    services.AddSingleton<StreamViewModel>();
                    services.AddSingleton<PlaylistViewModel>();
                    services.AddSingleton<RecorderViewModel>();
                    services.AddSingleton<SettingsViewModel>();
                    services.AddSingleton<SchedulerViewModel>();
                    services.AddSingleton<HistoryViewModel>();
                    services.AddSingleton<DiagnosticsViewModel>();

                    // Register Views
                    services.AddSingleton<MainWindow>();
                })
                .Build();
        }

        protected override async void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);

            // async startup yields before Show(); without this WPF exits when no window is open yet
            ShutdownMode = ShutdownMode.OnExplicitShutdown;

            // One studio per Windows user: a second copy would grab the mic and double-stream.
            // Starting it again just brings the running window to the front.
            _singleInstanceMutex = new System.Threading.Mutex(true, InstanceName + "." + Environment.UserName, out bool isFirst);
            if (!isFirst)
            {
                try
                {
                    using var ev = System.Threading.EventWaitHandle.OpenExisting(InstanceName + ".Activate." + Environment.UserName);
                    ev.Set();
                }
                catch { }
                Shutdown();
                return;
            }
            _activateEvent = new System.Threading.EventWaitHandle(false, System.Threading.EventResetMode.AutoReset,
                InstanceName + ".Activate." + Environment.UserName);
            var activateThread = new System.Threading.Thread(() =>
            {
                try
                {
                    while (_activateEvent.WaitOne())
                    {
                        Dispatcher.BeginInvoke(() =>
                        {
                            if (MainWindow is Window w)
                            {
                                w.Show();
                                if (w.WindowState == WindowState.Minimized) w.WindowState = WindowState.Normal;
                                w.Activate();
                            }
                        });
                    }
                }
                catch { }
            }) { IsBackground = true, Name = "FCZ-SingleInstance" };
            activateThread.Start();

            try
            {
                RegisterComboBoxClickHandler();

                AppLog.Initialize(10);
                AppLog.Info("App", $"FCZBroadcaster {AppConstants.Version} starting on {Environment.OSVersion.VersionString} ({(Environment.Is64BitProcess ? "x64" : "x86")})");

                await _host.StartAsync();
                try { AppLog.Initialize(_host.Services.GetRequiredService<IConfigurationService>().Settings.MaxLogFiles); } catch { }

                var themeService = _host.Services.GetRequiredService<IThemeService>();
                themeService.ApplySettings();

                var configurationService = _host.Services.GetRequiredService<IConfigurationService>();
                var mainWindow = _host.Services.GetRequiredService<MainWindow>();
                MainWindow = mainWindow;

                mainWindow.Show();

                // Closing the main window should exit the app (startup used OnExplicitShutdown only during async init).
                ShutdownMode = ShutdownMode.OnMainWindowClose;

                if (configurationService.Settings.StartMinimized)
                {
                    mainWindow.WindowState = WindowState.Minimized;
                    if (configurationService.Settings.MinimizeToTray)
                    {
                        mainWindow.Hide();
                    }
                }
            }
            catch (Exception ex)
            {
                LogException(ex, "OnStartup");
                MessageBox.Show($"FCZBroadcaster could not start.\n\n{ex.Message}\n\nDetails were saved to:\n{System.IO.Path.Combine(ConfigurationService.UserDataFolder, "Logs")}",
                    "FCZBroadcaster - Error", MessageBoxButton.OK, MessageBoxImage.Error);
                Shutdown();
            }
        }

        protected override async void OnExit(ExitEventArgs e)
        {
            if (_activateEvent == null)
            {
                // Second instance that only woke the first one
                base.OnExit(e);
                return;
            }

            // Write any debounced settings change before shutdown starts
            try { _host.Services.GetRequiredService<IConfigurationService>().FlushPendingSave(); } catch { }

            AppLog.Info("App", "FCZBroadcaster closed");
            using (_host)
            {
                await _host.StopAsync(TimeSpan.FromSeconds(5));
            }
            AppLog.Shutdown();
            try { _singleInstanceMutex?.ReleaseMutex(); } catch { }
            _singleInstanceMutex?.Dispose();

            base.OnExit(e);
        }

        public static T GetService<T>() where T : class
        {
            return ((App)Current)._host.Services.GetRequiredService<T>();
        }

        private static void RegisterComboBoxClickHandler()
        {
            if (_comboBoxClickHandlerRegistered)
                return;

            try
            {
                EventManager.RegisterClassHandler(typeof(ComboBox), UIElement.PreviewMouseLeftButtonDownEvent,
                    new MouseButtonEventHandler(OnComboBoxPreviewMouseDown));
                EventManager.RegisterClassHandler(typeof(ComboBox), UIElement.PreviewMouseLeftButtonUpEvent,
                    new MouseButtonEventHandler(OnComboBoxPreviewMouseUp));
                _comboBoxClickHandlerRegistered = true;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"ComboBox click handler registration failed: {ex.Message}");
            }
        }

        private static ComboBox? _comboPressed;
        private static bool _comboWasOpenOnPress;

        // Remember the state at press time; let WPF / Material Design handle the press normally.
        private static void OnComboBoxPreviewMouseDown(object sender, MouseButtonEventArgs e)
        {
            if (sender is not ComboBox comboBox) return;
            _comboPressed = comboBox;
            _comboWasOpenOnPress = comboBox.IsDropDownOpen;
        }

        /// <summary>
        /// Clicking anywhere on a (non-editable) dropdown opens it, even where the theme's toggle
        /// area doesn't react. Opening on release avoids the open-then-immediately-close race.
        /// </summary>
        private static void OnComboBoxPreviewMouseUp(object sender, MouseButtonEventArgs e)
        {
            if (sender is not ComboBox comboBox || !ReferenceEquals(comboBox, _comboPressed)) return;
            _comboPressed = null;
            if (!comboBox.IsEnabled || comboBox.IsEditable || _comboWasOpenOnPress || comboBox.IsDropDownOpen)
                return;
            // Clicks on items inside the open popup are not on the ComboBox chrome
            if (e.OriginalSource is DependencyObject d && ItemsControl.ContainerFromElement(comboBox, d) != null)
                return;
            comboBox.Focus();
            comboBox.IsDropDownOpen = true;
            e.Handled = true;
        }

        private int _uiErrorCount;
        private DateTime _uiErrorWindowStart = DateTime.UtcNow;

        /// <summary>
        /// A bug in a dialog or button must not take a live show off the air. Log it, tell the user once,
        /// and keep running. Only if errors repeat rapidly (the UI is genuinely broken) do we shut down.
        /// </summary>
        private void App_DispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
        {
            LogException(e.Exception, "DispatcherUnhandledException");
            e.Handled = true;

            var now = DateTime.UtcNow;
            if ((now - _uiErrorWindowStart).TotalSeconds > 30)
            {
                _uiErrorWindowStart = now;
                _uiErrorCount = 0;
            }
            _uiErrorCount++;

            if (_uiErrorCount >= 10)
            {
                MessageBox.Show("FCZ Broadcaster hit repeated errors and needs to close. See the log file for details.",
                    "FCZBroadcaster - Error", MessageBoxButton.OK, MessageBoxImage.Error);
                Current.Shutdown();
                return;
            }

            if (_uiErrorCount == 1)
            {
                MessageBox.Show(
                    "Something went wrong, but your broadcast is still running.\n\n" +
                    $"Details were saved to the log file:\n{Path.Combine(ConfigurationService.UserDataFolder, "Logs", "last_crash.log")}",
                    "FCZBroadcaster", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void TaskScheduler_UnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
        {
            LogException(e.Exception, "UnobservedTaskException");
            e.SetObserved();
        }

        private void CurrentDomain_UnhandledException(object sender, UnhandledExceptionEventArgs e)
        {
            Exception? ex = e.ExceptionObject as Exception;
            LogException(ex, "CurrentDomain_UnhandledException");
        }

        private void LogException(Exception? ex, string source)
        {
            try { AppLog.Error("Crash", $"{source}: {ex?.GetType().Name}: {ex?.Message}"); } catch { }
            try
            {
                string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FCZBroadcaster", "Logs");
                Directory.CreateDirectory(folder);
                string file = Path.Combine(folder, "last_crash.log");

                using (var sw = new StreamWriter(file, true))
                {
                    sw.WriteLine("---");
                    sw.WriteLine($"Time: {DateTime.UtcNow:O}");
                    sw.WriteLine($"Source: {source}");
                    if (ex != null)
                    {
                        sw.WriteLine($"Exception: {ex.GetType().FullName}");
                        sw.WriteLine($"Message: {ex.Message}");
                        sw.WriteLine("StackTrace:");
                        sw.WriteLine(ex.StackTrace);
                        if (ex.InnerException != null)
                        {
                            sw.WriteLine("InnerException:");
                            sw.WriteLine(ex.InnerException.ToString());
                        }
                    }
                    else
                    {
                        sw.WriteLine("Exception object was null.");
                    }
                }
            }
            catch
            {
                // ignore logging failures
            }
        }
    }
}
