using System;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using FCZBroadcaster.Helpers;

namespace FCZBroadcaster.Controls.Booth
{
    /// <summary>A record on a turntable. Spins (and drops the needle) while the deck plays.</summary>
    public class Turntable : BoothElement
    {
        public static readonly DependencyProperty IsPlayingProperty = Prop<Turntable, bool>(nameof(IsPlaying), false);
        public static readonly DependencyProperty LabelBrushProperty = Prop<Turntable, Brush?>(nameof(LabelBrush), null);
        public static readonly DependencyProperty DiscOnlyProperty = Prop<Turntable, bool>(nameof(DiscOnly), false);
        public bool IsPlaying { get => (bool)GetValue(IsPlayingProperty); set => SetValue(IsPlayingProperty, value); }
        public Brush? LabelBrush { get => (Brush?)GetValue(LabelBrushProperty); set => SetValue(LabelBrushProperty, value); }
        /// <summary>Just the record, without the deck and needle (About page).</summary>
        public bool DiscOnly { get => (bool)GetValue(DiscOnlyProperty); set => SetValue(DiscOnlyProperty, value); }

        private const double ArmRest = -2, ArmPlay = 33;
        private readonly DrawingVisual _disc = new();
        private readonly DrawingVisual _arm = new();
        private readonly RotateTransform _discTurn = new();
        private readonly RotateTransform _armTurn = new(ArmRest);
        private double _speed;
        private double _armSpeed;

        public Turntable()
        {
            _disc.Transform = _discTurn;
            _arm.Transform = _armTurn;
            Parts.Add(_disc);
            Parts.Add(_arm);
        }

        internal override bool NeedsFrames => Animated &&
            (IsPlaying || _speed > 0.5 || Math.Abs(_armTurn.Angle - (IsPlaying ? ArmPlay : ArmRest)) > 0.05 || Math.Abs(_armSpeed) > 0.05);

        private double Dial(double w, double h) => DiscOnly ? Math.Min(w, h) - 12 : Math.Min(h - 14, w * 0.6);

        protected override void Rebuild()
        {
            double w = ActualWidth, h = ActualHeight;
            if (w < 20 || h < 20) return;
            double d = Dial(w, h), r = d / 2;
            var c = DiscOnly ? new Point(w / 2, h / 2) : new Point(12 + r, h / 2);
            _discTurn.CenterX = c.X; _discTurn.CenterY = c.Y;

            using (var dc = _disc.RenderOpen())
            {
                dc.DrawEllipse(Fill(0x0D1114), null, c, r, r);
                var groove = Line(Fill(0x262E34), 0.9, false);
                for (double g = r * 0.42; g < r - 2; g += 3.2) dc.DrawEllipse(null, groove, c, g, g);
                // light catching the vinyl
                var shine = Fill(0xFFFFFF, 0.10);
                foreach (double a in new[] { -52.0, 128.0 })
                {
                    double a0 = (a - 15) * Math.PI / 180, a1 = (a + 15) * Math.PI / 180;
                    var fig = new PathFigure { StartPoint = c, IsClosed = true };
                    fig.Segments.Add(new LineSegment(new Point(c.X + r * Math.Cos(a0), c.Y + r * Math.Sin(a0)), false));
                    fig.Segments.Add(new ArcSegment(new Point(c.X + r * Math.Cos(a1), c.Y + r * Math.Sin(a1)), new Size(r, r), 0, false, SweepDirection.Clockwise, false));
                    var g = new PathGeometry(new[] { fig }); g.Freeze();
                    dc.DrawGeometry(shine, null, g);
                }
                double lr = r * 0.36;
                dc.DrawEllipse(LabelBrush ?? Res("StudioAccent"), null, c, lr, lr);
                dc.DrawEllipse(Brushes.White, null, c, Math.Max(2.5, lr * 0.14), Math.Max(2.5, lr * 0.14));
                var ft = new FormattedText("FCZ", CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                    new Typeface(new FontFamily("Bahnschrift, Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal),
                    Math.Max(8, lr * 0.4), Brushes.White, VisualTreeHelper.GetDpi(this).PixelsPerDip);
                dc.DrawText(ft, new Point(c.X - ft.Width / 2, c.Y - lr * 0.76));
            }
            _disc.CacheMode = new BitmapCache(VisualTreeHelper.GetDpi(this).DpiScaleX);

            using (var dc = _arm.RenderOpen())
            {
                if (!DiscOnly)
                {
                    double px = c.X + r + 20, py = 24, len = Math.Min(h - 80, 74);
                    _armTurn.CenterX = px; _armTurn.CenterY = py;
                    dc.DrawEllipse(Fill(0x6D8592), null, new Point(px, py), 11, 11);
                    dc.DrawEllipse(Fill(0xC6D3DB), null, new Point(px, py), 6, 6);
                    dc.DrawLine(Line(Fill(0xC3D1DA), 4), new Point(px, py), new Point(px, py + len));
                    dc.DrawLine(Line(Fill(0xF4F8FA), 5, false), new Point(px, py + len - 9), new Point(px, py + len + 3));
                }
            }
            if (!Animated) { _armTurn.Angle = IsPlaying ? ArmPlay : ArmRest; }
        }

        protected override void Draw(DrawingContext dc, double w, double h, double dt)
        {
            double r = Dial(w, h) / 2;
            if (DiscOnly)
            {
                dc.DrawEllipse(Fill(0x2B4557), null, new Point(w / 2, h / 2), r + 5, r + 5);
                return;
            }
            dc.DrawRoundedRectangle(Res("StudioNavyGradient"), null, new Rect(0, 0, w, h), 13, 13);
            var c = new Point(12 + r, h / 2);
            dc.DrawEllipse(Fill(0x2B4557), Line(Fill(0x7F98A6), 1, false), c, r + 4, r + 4);
            if (!Animated) _armTurn.Angle = IsPlaying ? ArmPlay : ArmRest;
        }

        protected override void OnTick(double dt)
        {
            _speed = Ease(_speed, IsPlaying ? 200 : 0, dt, 3);
            _discTurn.Angle = (_discTurn.Angle + _speed * dt) % 360;
            // needle: a light spring, so it lands with a small bounce
            double target = IsPlaying ? ArmPlay : ArmRest;
            _armSpeed += ((target - _armTurn.Angle) * 46 - _armSpeed * 8) * dt;
            _armTurn.Angle += _armSpeed * dt;
        }
    }

    /// <summary>Speaker tower whose cones follow the bass of the music that is really playing.</summary>
    public class SpeakerTower : BoothElement
    {
        private readonly DrawingVisual[] _cones = { new(), new(), new() };
        private readonly ScaleTransform[] _push = { new(1, 1), new(1, 1), new(1, 1) };
        private double _quiet;

        public static readonly DependencyProperty IsPlayingProperty = Prop<SpeakerTower, bool>(nameof(IsPlaying), false);
        public bool IsPlaying { get => (bool)GetValue(IsPlayingProperty); set => SetValue(IsPlayingProperty, value); }

        public SpeakerTower()
        {
            for (int i = 0; i < 3; i++) { _cones[i].Transform = _push[i]; Parts.Add(_cones[i]); }
        }

        internal override bool NeedsFrames => Animated && (IsPlaying || _quiet < 1.2);
        internal override bool UsesMusic => true;

        protected override void Rebuild()
        {
            double w = ActualWidth, h = ActualHeight;
            if (w < 12 || h < 40)
            {
                foreach (var cone in _cones) using (cone.RenderOpen()) { } // too narrow: draw nothing
                return;
            }
            double big = Math.Min(w * 0.42, h * 0.12), small = big * 0.54;
            double[] y = { h * 0.19, h * 0.455, h * 0.77 };
            for (int i = 0; i < 3; i++)
            {
                double r = i == 0 ? small : big;
                var c = new Point(w / 2, y[i]);
                _push[i].CenterX = c.X; _push[i].CenterY = c.Y;
                using (var dc = _cones[i].RenderOpen())
                {
                    dc.DrawEllipse(Fill(0x0A151D), null, c, r + 3, r + 3);
                    dc.DrawEllipse(Fill(0x4B6779), null, c, r, r);
                    dc.DrawEllipse(Fill(0x182C3A), null, c, r * 0.93, r * 0.93);
                    dc.DrawEllipse(Fill(0x3C5566), null, c, r * 0.44, r * 0.44);
                    dc.DrawEllipse(Fill(0x0A131A), null, c, r * 0.35, r * 0.35);
                }
            }
            if (!Animated) foreach (var p in _push) { p.ScaleX = p.ScaleY = 1; }
        }

        protected override void Draw(DrawingContext dc, double w, double h, double dt) =>
            dc.DrawRoundedRectangle(Res("StudioNavyGradient"), null, new Rect(0, 0, w, h), 12, 12);

        protected override void OnTick(double dt)
        {
            _quiet = IsPlaying ? 0 : _quiet + dt;
            double low = 1 + AudioPulse.Kick * 0.11;
            var bands = AudioPulse.Bands;
            double high = 1 + (bands[17] + bands[19] + bands[21]) / 3 * 0.12;
            _push[0].ScaleX = _push[0].ScaleY = high;
            _push[1].ScaleX = _push[1].ScaleY = _push[2].ScaleX = _push[2].ScaleY = low;
        }
    }

    /// <summary>Four little bars that dance next to "Playing".</summary>
    public class MiniBars : BoothElement
    {
        public static readonly DependencyProperty BarBrushProperty = Prop<MiniBars, Brush?>(nameof(BarBrush), null);
        public Brush? BarBrush { get => (Brush?)GetValue(BarBrushProperty); set => SetValue(BarBrushProperty, value); }
        internal override bool NeedsFrames => Animated;
        internal override bool UsesMusic => true;

        protected override void Draw(DrawingContext dc, double w, double h, double dt)
        {
            int[] pick = { 2, 7, 12, 17 };
            double bw = (w - 6) / 4;
            for (int i = 0; i < 4; i++)
            {
                double v = Animated ? Math.Max(0.15, AudioPulse.Bands[pick[i]]) : 0.55;
                double bh = Math.Max(2, v * h);
                dc.DrawRoundedRectangle(BarBrush ?? Res("StudioAccent"), null, new Rect(i * (bw + 2), h - bh, bw, bh), 1, 1);
            }
        }
    }
}
