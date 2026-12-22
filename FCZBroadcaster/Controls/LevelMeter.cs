using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace FCZBroadcaster.Controls
{
    /// <summary>
    /// Broadcast-style segmented peak meter (dBFS scale, −60 … 0 dB) with peak-hold.
    /// Drawn directly in OnRender (no templates, no per-frame timers) so it stays cheap at 20 updates/s.
    /// Level is linear 0..1 (sample peak).
    /// </summary>
    public class LevelMeter : FrameworkElement
    {
        private const double MinDb = -60.0;
        private double _display;          // 0..1 on the dB scale
        private double _peakHold;         // 0..1
        private DateTime _peakHoldAt = DateTime.MinValue;
        private DateTime _lastUpdate = DateTime.UtcNow;
        private double _target;
        private System.Windows.Threading.DispatcherTimer? _decayTimer;

        private static readonly Brush OffBrush = Freeze(new SolidColorBrush(Color.FromArgb(0x1C, 0xFF, 0xFF, 0xFF)));
        private static readonly Brush GreenBrush = Freeze(new SolidColorBrush(Color.FromRgb(0x2B, 0xA8, 0x6B)));
        private static readonly Brush YellowBrush = Freeze(new SolidColorBrush(Color.FromRgb(0xF2, 0xA2, 0x0C)));
        private static readonly Brush RedBrush = Freeze(new SolidColorBrush(Color.FromRgb(0xE5, 0x32, 0x2D)));
        private static readonly Brush HoldBrush = Freeze(new SolidColorBrush(Color.FromRgb(0xF2, 0xF5, 0xF8)));

        public static readonly DependencyProperty LevelProperty = DependencyProperty.Register(
            nameof(Level), typeof(double), typeof(LevelMeter),
            new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender, OnLevelChanged));

        public static readonly DependencyProperty OrientationProperty = DependencyProperty.Register(
            nameof(Orientation), typeof(Orientation), typeof(LevelMeter),
            new FrameworkPropertyMetadata(Orientation.Horizontal, FrameworkPropertyMetadataOptions.AffectsRender));

        public static readonly DependencyProperty SegmentsProperty = DependencyProperty.Register(
            nameof(Segments), typeof(int), typeof(LevelMeter),
            new FrameworkPropertyMetadata(30, FrameworkPropertyMetadataOptions.AffectsRender));

        public double Level { get => (double)GetValue(LevelProperty); set => SetValue(LevelProperty, value); }
        public Orientation Orientation { get => (Orientation)GetValue(OrientationProperty); set => SetValue(OrientationProperty, value); }
        public int Segments { get => (int)GetValue(SegmentsProperty); set => SetValue(SegmentsProperty, value); }

        public LevelMeter()
        {
            SnapsToDevicePixels = true;
            UseLayoutRounding = true;
            Loaded += (_, _) => { FCZBroadcaster.Services.Configuration.ThemeService.ThemeApplied -= OnThemeApplied; FCZBroadcaster.Services.Configuration.ThemeService.ThemeApplied += OnThemeApplied; };
            Unloaded += (_, _) => FCZBroadcaster.Services.Configuration.ThemeService.ThemeApplied -= OnThemeApplied;
        }

        private static void OnLevelChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            var m = (LevelMeter)d;
            double lin = Math.Clamp((double)e.NewValue, 0, 2);
            double db = lin <= 0.000001 ? MinDb : 20 * Math.Log10(lin);
            double target = Math.Clamp((db - MinDb) / -MinDb, 0, 1);

            m._target = target;
            m.Step();
            // Keep falling smoothly even when updates stop (e.g. broadcast ended)
            if (m._display > m._target + 0.001 || m._peakHold > m._display + 0.001)
                m.EnsureDecayTimer();
        }

        private void Step()
        {
            var now = DateTime.UtcNow;
            double dt = Math.Clamp((now - _lastUpdate).TotalSeconds, 0.01, 0.5);
            _lastUpdate = now;

            // Instant attack, ~24 dB/s release (PPM-like ballistics)
            double fall = dt * (24.0 / -MinDb);
            _display = _target >= _display ? _target : Math.Max(_target, _display - fall);

            if (_display >= _peakHold) { _peakHold = _display; _peakHoldAt = now; }
            else if ((now - _peakHoldAt).TotalSeconds > 1.5) _peakHold = Math.Max(_display, _peakHold - dt * 0.6);
        }

        private void EnsureDecayTimer()
        {
            if (_decayTimer == null)
            {
                _decayTimer = new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.Render)
                { Interval = TimeSpan.FromMilliseconds(40) };
                _decayTimer.Tick += (_, _) =>
                {
                    if ((DateTime.UtcNow - _lastUpdate).TotalMilliseconds < 35) return; // live updates are driving it
                    Step();
                    InvalidateVisual();
                    if (_display <= _target + 0.001 && _peakHold <= _display + 0.001) _decayTimer!.Stop();
                };
            }
            if (!_decayTimer.IsEnabled) _decayTimer.Start();
        }

        private void OnThemeApplied(FCZBroadcaster.Models.AppTheme _) => Dispatcher.BeginInvoke(new Action(InvalidateVisual));

        protected override void OnRender(DrawingContext dc)
        {
            double w = ActualWidth, h = ActualHeight;
            if (w <= 1 || h <= 1) return;

            int n = Math.Max(4, Segments);
            bool vertical = Orientation == Orientation.Vertical;
            double length = vertical ? h : w;
            double thickness = vertical ? w : h;
            double gap = Math.Max(1.0, length / n * 0.18);
            double seg = (length - gap * (n - 1)) / n;
            if (seg <= 0.5) { seg = length / n; gap = 0; }

            // Theme-aware unlit / peak-hold colours (white-on-dark would be invisible on the light themes)
            Brush offBrush = TryFindResource("StudioMeterOff") as Brush ?? OffBrush;
            Brush holdBrush = TryFindResource("StudioMeterHold") as Brush ?? HoldBrush;

            int lit = (int)Math.Round(_display * n);
            int hold = (int)Math.Round(_peakHold * n) - 1;

            for (int i = 0; i < n; i++)
            {
                double frac = (i + 1.0) / n;               // top of this segment on the 0..1 dB scale
                double dbAtSeg = MinDb + frac * -MinDb;
                Brush on = dbAtSeg > -3 ? RedBrush : dbAtSeg > -12 ? YellowBrush : GreenBrush;
                Brush b = i < lit ? on : (i == hold && hold >= 0 ? holdBrush : offBrush);
                if (i == hold && hold >= lit && hold >= 0) b = on == GreenBrush ? holdBrush : on;

                double pos = i * (seg + gap);
                Rect r = vertical
                    ? new Rect(0, h - pos - seg, thickness, seg)
                    : new Rect(pos, 0, seg, thickness);
                dc.DrawRoundedRectangle(b, null, r, 1.5, 1.5);
            }
        }

        private static Brush Freeze(Brush b) { b.Freeze(); return b; }
    }
}
