using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using FCZBroadcaster.Helpers;

namespace FCZBroadcaster.Controls
{
    /// <summary>
    /// SoundCloud-style bare waveform seek. Seek commits on mouse-up only.
    /// </summary>
    public class WaveformSeekBar : FrameworkElement
    {
        private float[]? _peaks;
        private CancellationTokenSource? _loadCts;
        private bool _isDragging;
        private string? _loadingPath;
        private double? _dragPosition;

        private static readonly Brush DefaultPlayed = CreateFrozenBrush(Color.FromRgb(0x00, 0xD4, 0xFF));
        private static readonly Brush DefaultUnplayed = CreateFrozenBrush(Color.FromArgb(0x70, 0x00, 0xD4, 0xFF));
        private static readonly Brush IdleLineBrush = CreateFrozenBrush(Color.FromArgb(0x66, 0x00, 0xD4, 0xFF));

        public static readonly DependencyProperty FilePathProperty =
            DependencyProperty.Register(nameof(FilePath), typeof(string), typeof(WaveformSeekBar),
                new PropertyMetadata(null, OnFilePathChanged));

        public static readonly DependencyProperty PositionProperty =
            DependencyProperty.Register(nameof(Position), typeof(double), typeof(WaveformSeekBar),
                new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, OnVisualChanged));

        public static readonly DependencyProperty DurationProperty =
            DependencyProperty.Register(nameof(Duration), typeof(double), typeof(WaveformSeekBar),
                new PropertyMetadata(0d, OnVisualChanged));

        public static readonly DependencyProperty PlayedBrushProperty =
            DependencyProperty.Register(nameof(PlayedBrush), typeof(Brush), typeof(WaveformSeekBar),
                new PropertyMetadata(DefaultPlayed, OnVisualChanged));

        public static readonly DependencyProperty UnplayedBrushProperty =
            DependencyProperty.Register(nameof(UnplayedBrush), typeof(Brush), typeof(WaveformSeekBar),
                new PropertyMetadata(DefaultUnplayed, OnVisualChanged));

        public string? FilePath
        {
            get => (string?)GetValue(FilePathProperty);
            set => SetValue(FilePathProperty, value);
        }

        public double Position
        {
            get => (double)GetValue(PositionProperty);
            set => SetValue(PositionProperty, value);
        }

        public double Duration
        {
            get => (double)GetValue(DurationProperty);
            set => SetValue(DurationProperty, value);
        }

        public Brush PlayedBrush
        {
            get => (Brush)GetValue(PlayedBrushProperty);
            set => SetValue(PlayedBrushProperty, value);
        }

        public Brush UnplayedBrush
        {
            get => (Brush)GetValue(UnplayedBrushProperty);
            set => SetValue(UnplayedBrushProperty, value);
        }

        public WaveformSeekBar()
        {
            Height = 26;
            MinHeight = 22;
            HorizontalAlignment = HorizontalAlignment.Stretch;
            ClipToBounds = true;
            SnapsToDevicePixels = true;
            Cursor = Cursors.Hand;
            Focusable = true;
        }

        private static Brush CreateFrozenBrush(Color color)
        {
            var b = new SolidColorBrush(color);
            b.Freeze();
            return b;
        }

        protected override Size MeasureOverride(Size availableSize)
        {
            double w = double.IsInfinity(availableSize.Width) ? 120 : Math.Max(0, availableSize.Width);
            double h = Height > 0 ? Height : 26;
            return new Size(w, h);
        }

        protected override Size ArrangeOverride(Size finalSize)
        {
            InvalidateVisual();
            return finalSize;
        }

        private static void OnFilePathChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (d is WaveformSeekBar bar)
                _ = bar.ReloadWaveformAsync();
        }

        private static void OnVisualChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (d is WaveformSeekBar bar && !bar._isDragging)
                bar.InvalidateVisual();
        }

        private async Task ReloadWaveformAsync()
        {
            _loadCts?.Cancel();
            _loadCts?.Dispose();
            _loadCts = new CancellationTokenSource();
            var token = _loadCts.Token;
            var path = FilePath;
            _loadingPath = path;
            _peaks = null;
            _dragPosition = null;
            InvalidateVisual();

            if (string.IsNullOrWhiteSpace(path) || !System.IO.File.Exists(path))
                return;

            try
            {
                var peaks = await WaveformAnalyzer.AnalyzeAsync(path, 120, token);
                if (!token.IsCancellationRequested && string.Equals(_loadingPath, path, StringComparison.OrdinalIgnoreCase))
                {
                    _peaks = peaks;
                    // Marshal back to UI thread for redraw
                    Dispatcher.InvokeAsync(() => InvalidateVisual());
                }
            }
            catch (OperationCanceledException)
            {
            }
            catch
            {
            }
        }

        protected override void OnRender(DrawingContext drawingContext)
        {
            base.OnRender(drawingContext);
            var width = ActualWidth;
            var height = ActualHeight;
            if (width <= 1 || height <= 1)
                return;

            var peaks = _peaks;
            double midY = height * 0.5;
            bool hasTrack = !string.IsNullOrWhiteSpace(FilePath) && peaks != null && peaks.Length > 0;

            // Idle / loading: single line only
            if (!hasTrack)
            {
                drawingContext.DrawRectangle(UnplayedBrush ?? IdleLineBrush, null, new Rect(0, Math.Floor(midY), width, 1));
                return;
            }

            double duration = Duration > 0.01 ? Duration : 1.0;
            double displayPosition = _dragPosition ?? Position;
            double progress = Math.Clamp(displayPosition / duration, 0, 1);

            // Pack bars to fit exactly inside width (no overflow into timers)
            const double barGap = 0.8;
            int count = peaks!.Length;
            double barWidth = Math.Max(1.0, (width - barGap * (count - 1)) / count);
            // If math overflowed (tiny width), reduce count visually by stretching fewer bars
            if (barWidth * count + barGap * (count - 1) > width + 0.5)
            {
                barWidth = Math.Max(1.0, (width - barGap * (count - 1)) / count);
            }

            var played = PlayedBrush ?? DefaultPlayed;
            var unplayed = UnplayedBrush ?? DefaultUnplayed;

            for (int i = 0; i < count; i++)
            {
                double t = i / (double)Math.Max(1, count - 1);
                bool isPlayed = t <= progress;
                double amp = Math.Max(0.12, peaks[i]);

                if (!isPlayed)
                {
                    double fade = Math.Clamp((t - progress) / Math.Max(0.001, 1 - progress), 0, 1);
                    amp *= 1.0 - fade * 0.4;
                }

                double barH = Math.Max(3, amp * (height - 2));
                double x = i * (barWidth + barGap);
                if (x >= width - 0.5)
                    break;

                double drawW = Math.Min(barWidth, width - x);
                if (drawW < 0.5)
                    break;

                drawingContext.DrawRoundedRectangle(isPlayed ? played : unplayed, null,
                    new Rect(x, midY - barH * 0.5, drawW, barH), drawW / 2, drawW / 2);
            }
        }

        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonDown(e);
            if (Duration <= 0.01 || string.IsNullOrWhiteSpace(FilePath) || _peaks == null)
                return;

            _isDragging = true;
            CaptureMouse();
            UpdateDragFromPoint(e.GetPosition(this));
            e.Handled = true;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (_isDragging && e.LeftButton == MouseButtonState.Pressed)
                UpdateDragFromPoint(e.GetPosition(this));
        }

        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonUp(e);
            if (!_isDragging)
                return;

            UpdateDragFromPoint(e.GetPosition(this));
            CommitSeek();
            e.Handled = true;
        }

        protected override void OnLostMouseCapture(MouseEventArgs e)
        {
            base.OnLostMouseCapture(e);
            if (_isDragging)
                CommitSeek();
        }

        private void UpdateDragFromPoint(Point point)
        {
            if (Duration <= 0.01 || ActualWidth <= 1)
                return;

            double ratio = Math.Clamp(point.X / ActualWidth, 0, 1);
            _dragPosition = ratio * Duration;
            InvalidateVisual();
        }

        private void CommitSeek()
        {
            _isDragging = false;
            if (_dragPosition.HasValue && Duration > 0.01)
                Position = _dragPosition.Value;
            _dragPosition = null;
            if (IsMouseCaptured)
                ReleaseMouseCapture();
            InvalidateVisual();
        }
    }
}
