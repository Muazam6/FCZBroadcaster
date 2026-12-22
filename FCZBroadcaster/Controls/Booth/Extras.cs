using System;
using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace FCZBroadcaster.Controls.Booth
{
    /// <summary>Radio tower that sends out red waves while the station is on air.</summary>
    public class SignalTower : BoothElement
    {
        public static readonly DependencyProperty IsLiveProperty = Prop<SignalTower, bool>(nameof(IsLive), false);
        public bool IsLive { get => (bool)GetValue(IsLiveProperty); set => SetValue(IsLiveProperty, value); }
        private static readonly Geometry Mast = Shape("M110,40 L70,220 M110,40 L150,220 M98,94 H122 M90,130 H130 M82,166 H138 M98,94 L130,130 M122,94 L90,130 M90,130 L138,166 M130,130 L82,166");
        internal override bool NeedsFrames => Animated && IsLive;

        protected override void Draw(DrawingContext dc, double w, double h, double dt)
        {
            double k = Math.Min(w / 220, h / 226);
            dc.PushTransform(new MatrixTransform(k, 0, 0, k, (w - 220 * k) / 2, (h - 226 * k) / 2));
            var top = new Point(110, 40);
            for (int i = 0; i < 3; i++)
            {
                double r = 32 + i * 21;
                double q = (T * 0.75 - i * 0.16) % 1; if (q < 0) q += 1;
                double a = !IsLive ? 0.22 : !Animated ? 0.8 : q < 0.35 ? 0.12 + q / 0.35 * 0.88 : 1 - (q - 0.35) / 0.65 * 0.88;
                var pen = Line(Res(IsLive ? "StudioLiveBrush" : "StudioInkMute"), 5);
                dc.PushOpacity(a);
                foreach (int side in new[] { -1, 1 })
                {
                    double x = r * Math.Cos(0.62), y = r * Math.Sin(0.62);
                    var fig = new PathFigure { StartPoint = new Point(top.X + side * x, top.Y - y) };
                    fig.Segments.Add(new ArcSegment(new Point(top.X + side * x, top.Y + y), new Size(r, r), 0, false,
                        side > 0 ? SweepDirection.Clockwise : SweepDirection.Counterclockwise, true));
                    dc.DrawGeometry(null, pen, new PathGeometry(new[] { fig }));
                }
                dc.Pop();
            }
            dc.DrawGeometry(null, Line(Res("StudioLimb"), 5), Mast);
            dc.DrawEllipse(Res("StudioDeck2"), null, new Point(110, 38), 11, 11);
            dc.Pop();
        }
    }

    /// <summary>Line to a server; packets run along it while audio is being sent.</summary>
    public class SignalWire : BoothElement
    {
        public static readonly DependencyProperty IsActiveProperty = Prop<SignalWire, bool>(nameof(IsActive), false);
        public bool IsActive { get => (bool)GetValue(IsActiveProperty); set => SetValue(IsActiveProperty, value); }
        internal override bool NeedsFrames => Animated && IsActive;

        protected override void Draw(DrawingContext dc, double w, double h, double dt)
        {
            var r = new Rect(0, 0, w, h);
            dc.DrawRoundedRectangle(Res("StudioWell"), null, r, h / 2, h / 2);
            if (!IsActive) return;
            dc.PushClip(new RectangleGeometry(r, h / 2, h / 2));
            for (double x = (Animated ? T * 48 % 34 : 0) - 34; x < w; x += 34)
                dc.DrawRoundedRectangle(Res("StudioOkBrush"), null, new Rect(x, 0, 15, h), h / 2, h / 2);
            dc.Pop();
        }
    }

    /// <summary>Cassette tape; the reels turn while recording.</summary>
    public class CassetteTape : BoothElement
    {
        public static readonly DependencyProperty IsRecordingProperty = Prop<CassetteTape, bool>(nameof(IsRecording), false);
        public bool IsRecording { get => (bool)GetValue(IsRecordingProperty); set => SetValue(IsRecordingProperty, value); }
        public static readonly DependencyProperty CompactProperty = Prop<CassetteTape, bool>(nameof(Compact), false);
        /// <summary>Simplified drawing for the small tape in the header.</summary>
        public bool Compact { get => (bool)GetValue(CompactProperty); set => SetValue(CompactProperty, value); }
        private static readonly Brush Cream = Fill(0xFFF7E8), Navy = Fill(0x12293A);
        private double _angle;
        internal override bool NeedsFrames => Animated && IsRecording;

        protected override void Draw(DrawingContext dc, double w, double h, double dt)
        {
            if (IsRecording) _angle = (_angle + dt * 140) % 360;
            if (Compact) { DrawSmall(dc, w, h); return; }
            double k = Math.Min(w / 300, h / 180);
            dc.PushTransform(new MatrixTransform(k, 0, 0, k, (w - 300 * k) / 2, (h - 180 * k) / 2));
            dc.DrawRoundedRectangle(Res("StudioNavyGradient"), null, new Rect(8, 8, 284, 164), 16, 16);
            dc.DrawRoundedRectangle(Cream, null, new Rect(26, 24, 248, 106), 9, 9);
            dc.DrawRoundedRectangle(Res("StudioDeck2"), null, new Rect(26, 24, 248, 30), 9, 9);
            var ft = new FormattedText("FCZ show tape", CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                new Typeface(new FontFamily("Bahnschrift, Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal),
                15, Brushes.White, VisualTreeHelper.GetDpi(this).PixelsPerDip);
            dc.DrawText(ft, new Point(40, 30));
            dc.DrawRoundedRectangle(Navy, null, new Rect(62, 68, 176, 48), 24, 24);
            var spoke = Line(Navy, 4, false);
            foreach (double x in new[] { 92.0, 208.0 })
            {
                Turn(dc, _angle, x, 92);
                dc.DrawEllipse(Cream, null, new Point(x, 92), 19, 19);
                for (int i = 0; i < 4; i++)
                {
                    double a = i * Math.PI / 4, dx = Math.Cos(a) * 18, dy = Math.Sin(a) * 18;
                    dc.DrawLine(spoke, new Point(x - dx, 92 - dy), new Point(x + dx, 92 + dy));
                }
                dc.DrawEllipse(Navy, null, new Point(x, 92), 6, 6);
                dc.Pop();
            }
            dc.DrawGeometry(Fill(0x0A151E), null, Geometry.Parse("M70,172 L82,142 H218 L230,172 Z"));
            dc.Pop();
        }

        private void DrawSmall(DrawingContext dc, double w, double h)
        {
            double k = Math.Min(w / 34, h / 22);
            dc.PushTransform(new MatrixTransform(k, 0, 0, k, (w - 34 * k) / 2, (h - 22 * k) / 2));
            dc.DrawRoundedRectangle(Res("StudioNavyGradient"), null, new Rect(0, 0, 34, 22), 3.5, 3.5);
            dc.DrawRoundedRectangle(Cream, null, new Rect(2.5, 2.5, 29, 14), 2, 2);
            dc.DrawRoundedRectangle(Res("StudioLiveBrush"), null, new Rect(2.5, 2.5, 29, 3.5), 1.5, 1.5);
            var spoke = Line(Navy, 1.4, false);
            foreach (double x in new[] { 10.5, 23.5 })
            {
                Turn(dc, _angle, x, 11);
                dc.DrawEllipse(Navy, null, new Point(x, 11), 4.6, 4.6);
                dc.DrawEllipse(Cream, null, new Point(x, 11), 3.4, 3.4);
                for (int i = 0; i < 3; i++)
                {
                    double a = i * Math.PI / 3, dx = Math.Cos(a) * 3.4, dy = Math.Sin(a) * 3.4;
                    dc.DrawLine(spoke, new Point(x - dx, 11 - dy), new Point(x + dx, 11 + dy));
                }
                dc.Pop();
            }
            dc.Pop();
        }
    }

    /// <summary>Smooth curve through the five equalizer bands.</summary>
    public class EqCurve : BoothElement
    {
        public static readonly DependencyProperty Band1Property = Prop<EqCurve, double>(nameof(Band1), 0.0);
        public static readonly DependencyProperty Band2Property = Prop<EqCurve, double>(nameof(Band2), 0.0);
        public static readonly DependencyProperty Band3Property = Prop<EqCurve, double>(nameof(Band3), 0.0);
        public static readonly DependencyProperty Band4Property = Prop<EqCurve, double>(nameof(Band4), 0.0);
        public static readonly DependencyProperty Band5Property = Prop<EqCurve, double>(nameof(Band5), 0.0);
        public double Band1 { get => (double)GetValue(Band1Property); set => SetValue(Band1Property, value); }
        public double Band2 { get => (double)GetValue(Band2Property); set => SetValue(Band2Property, value); }
        public double Band3 { get => (double)GetValue(Band3Property); set => SetValue(Band3Property, value); }
        public double Band4 { get => (double)GetValue(Band4Property); set => SetValue(Band4Property, value); }
        public double Band5 { get => (double)GetValue(Band5Property); set => SetValue(Band5Property, value); }
        internal override bool NeedsFrames => Animated;

        protected override void Draw(DrawingContext dc, double w, double h, double dt)
        {
            double[] v = { Band1, Band2, Band3, Band4, Band5 };
            var p = new Point[5];
            for (int i = 0; i < 5; i++)
                p[i] = new Point(w * (i + 0.5) / 5, h / 2 - Math.Clamp(v[i], -12, 12) / 12 * (h / 2 - 5) + (Animated ? Math.Sin(T * 3 + i) * 1.4 : 0));
            dc.DrawLine(Line(Res("StudioWell"), 1.5, false), new Point(0, h / 2), new Point(w, h / 2));
            var fig = new PathFigure { StartPoint = new Point(0, p[0].Y) };
            fig.Segments.Add(new LineSegment(p[0], true));
            double d = w / 10;
            for (int i = 1; i < 5; i++)
                fig.Segments.Add(new BezierSegment(new Point(p[i - 1].X + d, p[i - 1].Y), new Point(p[i].X - d, p[i].Y), p[i], true));
            fig.Segments.Add(new LineSegment(new Point(w, p[4].Y), true));
            dc.DrawGeometry(null, Line(Res("StudioAccent"), 3), new PathGeometry(new[] { fig }));
        }
    }

    /// <summary>Rings that spread from the mic button while the mic is on; louder voice, stronger rings.</summary>
    public class MicRings : BoothElement
    {
        public static readonly DependencyProperty IsOnProperty = Prop<MicRings, bool>(nameof(IsOn), false);
        public static readonly DependencyProperty LevelProperty = Prop<MicRings, double>(nameof(Level), 0.0);
        public bool IsOn { get => (bool)GetValue(IsOnProperty); set => SetValue(IsOnProperty, value); }
        public double Level { get => (double)GetValue(LevelProperty); set => SetValue(LevelProperty, value); }
        internal override bool NeedsFrames => Animated && IsOn;

        protected override void Draw(DrawingContext dc, double w, double h, double dt)
        {
            if (!IsOn || !Animated) return;
            double r0 = 16, r1 = Math.Min(w, h) / 2 - 1;
            double loud = 0.35 + 0.65 * Math.Clamp(Level * 2.2, 0, 1);
            for (int i = 0; i < 2; i++)
            {
                double q = (T * 0.9 + i * 0.5) % 1;
                dc.PushOpacity((1 - q) * loud);
                double r = r0 + (r1 - r0) * q;
                dc.DrawEllipse(null, Line(Res("StudioOkBrush"), 2, false), new Point(w / 2, h / 2), r, r);
                dc.Pop();
            }
        }
    }

    /// <summary>A small radio set, one per station profile.</summary>
    public class MiniRadio : BoothElement
    {
        private static readonly Brush Cream = Fill(0xFFF7E8), Navy = Fill(0x12293A), Gold = Fill(0xF2A20C);
        internal override bool NeedsFrames => false;

        protected override void Draw(DrawingContext dc, double w, double h, double dt)
        {
            double k = Math.Min(w / 164, h / 112);
            dc.PushTransform(new MatrixTransform(k, 0, 0, k, (w - 164 * k) / 2, (h - 112 * k) / 2));
            dc.DrawLine(Line(Res("StudioLimb"), 6), new Point(44, 30), new Point(110, 4));
            dc.DrawRoundedRectangle(Res("StudioAccent"), null, new Rect(2, 28, 160, 82), 16, 16);
            dc.DrawEllipse(Navy, null, new Point(48, 70), 28, 28);
            dc.DrawEllipse(Cream, null, new Point(48, 70), 11, 11);
            dc.DrawRoundedRectangle(Cream, null, new Rect(90, 44, 58, 16), 8, 8);
            dc.DrawRectangle(Gold, null, new Rect(108, 44, 5, 16));
            dc.DrawEllipse(Cream, null, new Point(102, 84), 9, 9);
            dc.DrawEllipse(Cream, null, new Point(134, 84), 9, 9);
            dc.Pop();
        }
    }
}
