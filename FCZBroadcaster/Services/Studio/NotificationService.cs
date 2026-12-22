using System;
using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FCZBroadcaster.Models;
using FCZBroadcaster.Services.Diagnostics;

namespace FCZBroadcaster.Services.Studio
{
    public partial class ToastNotification : ObservableObject
    {
        public AppLogLevel Level { get; init; }
        public string Title { get; init; } = string.Empty;
        public string Message { get; init; } = string.Empty;
        public DateTime CreatedAt { get; init; } = DateTime.Now;

        public string IconKind => Level switch
        {
            AppLogLevel.Success => "CheckCircle",
            AppLogLevel.Warning => "AlertCircle",
            AppLogLevel.Error => "CloseCircle",
            _ => "InformationOutline"
        };
    }

    public interface INotificationService
    {
        ObservableCollection<ToastNotification> Toasts { get; }
        /// <summary>Shows an in-app toast, writes the event log, and (for warnings/errors while the window is hidden) a tray balloon.</summary>
        void Notify(AppLogLevel level, string title, string message, string category = "App", bool log = true);
        void Dismiss(ToastNotification toast);
        /// <summary>Set by the main window: shows a Windows tray balloon.</summary>
        Action<AppLogLevel, string, string>? TrayBalloon { get; set; }
        /// <summary>Set by the main window: true while the window is minimized/hidden.</summary>
        Func<bool>? IsWindowHidden { get; set; }
        bool TrayNotificationsEnabled { get; set; }
    }

    public partial class NotificationService : ObservableObject, INotificationService
    {
        private const int MaxVisible = 4;

        public ObservableCollection<ToastNotification> Toasts { get; } = new();
        public Action<AppLogLevel, string, string>? TrayBalloon { get; set; }
        public Func<bool>? IsWindowHidden { get; set; }
        public bool TrayNotificationsEnabled { get; set; } = true;

        public IRelayCommand<ToastNotification> DismissCommand { get; }

        public NotificationService()
        {
            DismissCommand = new RelayCommand<ToastNotification>(t => { if (t != null) Dismiss(t); });
        }

        public void Notify(AppLogLevel level, string title, string message, string category = "App", bool log = true)
        {
            if (log)
                AppLog.Write(level, category, string.IsNullOrWhiteSpace(title) ? message : $"{title} — {message}");

            var app = Application.Current;
            if (app == null || app.Dispatcher.HasShutdownStarted) return;

            app.Dispatcher.BeginInvoke(() =>
            {
                var toast = new ToastNotification { Level = level, Title = title, Message = message };
                Toasts.Add(toast);
                while (Toasts.Count > MaxVisible) Toasts.RemoveAt(0);

                var timer = new DispatcherTimer
                {
                    Interval = TimeSpan.FromSeconds(level is AppLogLevel.Error or AppLogLevel.Warning ? 8 : 4.5)
                };
                timer.Tick += (_, _) => { timer.Stop(); Dismiss(toast); };
                timer.Start();

                try
                {
                    if (TrayNotificationsEnabled && (level is AppLogLevel.Warning or AppLogLevel.Error) &&
                        IsWindowHidden?.Invoke() == true)
                        TrayBalloon?.Invoke(level, title, message);
                }
                catch { }
            }, DispatcherPriority.Background);
        }

        public void Dismiss(ToastNotification toast)
        {
            var app = Application.Current;
            if (app == null) return;
            if (app.Dispatcher.CheckAccess()) Toasts.Remove(toast);
            else app.Dispatcher.BeginInvoke(() => Toasts.Remove(toast));
        }
    }
}
