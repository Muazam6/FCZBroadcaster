using System;
using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;

namespace FCZBroadcaster.Converters
{
    public class InverseBooleanConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (value is bool boolValue)
                return !boolValue;
            return false;
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (value is bool boolValue)
                return !boolValue;
            return false;
        }
    }

    public class BoolToStreamingStatusConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (value is bool isStreaming)
                return isStreaming ? "LIVE" : "OFFLINE";
            return "OFFLINE";
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            throw new NotImplementedException();
        }
    }

    public class BoolToRecordingStatusConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (value is bool isRecording)
                return isRecording ? "REC" : "READY";
            return "READY";
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            throw new NotImplementedException();
        }
    }

    public class StatusToColorConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (value is Models.StreamStatus status)
            {
                return status switch
                {
                    Models.StreamStatus.Connected => new SolidColorBrush(Colors.Green),
                    Models.StreamStatus.Connecting => new SolidColorBrush(Colors.Orange),
                    Models.StreamStatus.Disconnected => new SolidColorBrush(Colors.Gray),
                    Models.StreamStatus.Error => new SolidColorBrush(Colors.Red),
                    Models.StreamStatus.Reconnecting => new SolidColorBrush(Colors.Yellow),
                    _ => new SolidColorBrush(Colors.Gray)
                };
            }
            return new SolidColorBrush(Colors.Gray);
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            throw new NotImplementedException();
        }
    }

    public class BooleanToVisibilityConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (value is bool boolValue)
            {
                if (parameter?.ToString() == "Inverse")
                    boolValue = !boolValue;

                return boolValue ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
            }
            return System.Windows.Visibility.Collapsed;
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            throw new NotImplementedException();
        }
    }

    public class NullToVisibilityConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            bool isNull = value == null || (value is string str && string.IsNullOrWhiteSpace(str));
            bool inverse = parameter?.ToString() == "Inverse";
            bool visible = inverse ? isNull : !isNull;
            return visible ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
            => throw new NotImplementedException();
    }

    public class LevelToHeightConverter : IMultiValueConverter
    {
        public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
        {
            if (values.Length < 3)
                return 0.0;

            var level = values[0] is double d ? d : 0;
            var max = values[1] is double m && m > 0 ? m : 1;
            var trackHeight = values[2] is double h ? h : 0;

            return Math.Max(0, trackHeight * Math.Clamp(level / max, 0, 1));
        }

        public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture)
            => throw new NotImplementedException();
    }

    /// <summary>Visible when the bound int equals the ConverterParameter (navigation pages, health levels).</summary>
    public class IntEqualsToVisibilityConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture)
        {
            int v = value is int i ? i : 0;
            bool inverse = false;
            string p = parameter?.ToString() ?? "0";
            if (p.StartsWith("!")) { inverse = true; p = p.Substring(1); }
            bool match = int.TryParse(p, out int target) && v == target;
            return (match ^ inverse) ? Visibility.Visible : Visibility.Collapsed;
        }

        public object ConvertBack(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture)
            => throw new NotSupportedException();
    }

    /// <summary>Visible when a count is 0 ("empty state"); ConverterParameter=Inverse for the opposite.</summary>
    public class ZeroToVisibilityConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture)
        {
            bool zero = value is int i ? i == 0 : value == null;
            if (parameter?.ToString() == "Inverse") zero = !zero;
            return zero ? Visibility.Visible : Visibility.Collapsed;
        }

        public object ConvertBack(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture)
            => throw new NotSupportedException();
    }
}
