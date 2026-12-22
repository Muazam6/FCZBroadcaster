using System;
using System.Globalization;
using System.Windows;
using System.Windows.Data;
using FCZBroadcaster.Helpers;
using FCZBroadcaster.Models;

namespace FCZBroadcaster.Controls
{
    /// <summary>Small converters referenced with {x:Static controls:Converters.X}.</summary>
    public static class Converters
    {
        public static readonly IValueConverter FileSize = new FileSizeConverter();
        public static readonly IMultiValueConverter RetryVisibility = new RetryVisibilityConverter();

        public static readonly IValueConverter ShowName = new ShowNameConverter();
        private sealed class ShowNameConverter : IValueConverter
        {
            public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => value is true ? "Caller show" : "Normal show";
            public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
        }

        /// <summary>Queue rows count from 1.</summary>
        public static readonly IValueConverter PlusOne = new PlusOneConverter();
        private sealed class PlusOneConverter : IValueConverter
        {
            public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => value is int i ? (i + 1).ToString(culture) : "";
            public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
        }

        private sealed class FileSizeConverter : IValueConverter
        {
            public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
                value is long l ? StreamHelpers.FormatFileSize(l) : "0 B";
            public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
                throw new NotSupportedException();
        }

        /// <summary>"Retry now" is shown while live for an enabled server that is not connected.</summary>
        private sealed class RetryVisibilityConverter : IMultiValueConverter
        {
            public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
            {
                bool show = values.Length >= 3 &&
                            values[0] is StreamStatus st && st != StreamStatus.Connected && st != StreamStatus.Connecting &&
                            values[1] is bool live && live &&
                            values[2] is bool enabled && enabled;
                return show ? Visibility.Visible : Visibility.Collapsed;
            }
            public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) =>
                throw new NotSupportedException();
        }
    }
}
