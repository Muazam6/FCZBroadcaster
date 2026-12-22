using System;
using System.Windows;
using System.Windows.Media;
using FCZBroadcaster.Helpers;

namespace FCZBroadcaster.Controls.Booth
{
    internal enum BotEyes { Open, Happy, Closed }

    /// <summary>Shared drawing of the FCZ radio robot's head.</summary>
    internal static class BotArt
    {
        internal static readonly Brush Navy = BoothElement.Fill(0x12293A), Shell = BoothElement.Fill(0xFFF7E8), Pink = BoothElement.Fill(0xF0437A),
            Cyan = BoothElement.Fill(0x5FE3FF), Teal = BoothElement.Fill(0x0FA3C7), TealDark = BoothElement.Fill(0x0B6F8A), Gold = BoothElement.Fill(0xFFC93C),
            Red = BoothElement.Fill(0xFF3B30), Steel = BoothElement.Fill(0xC6D3DB), Slate = BoothElement.Fill(0x2B4557);
        private static readonly Pen Band = BoothElement.Line(Pink, 7, false);
        private static readonly Pen NavyEdge = BoothElement.Line(Navy, 4, false);
        private static readonly Pen EyePen = BoothElement.Line(Cyan, 3.6);
        private static readonly Geometry BandShape = Parse("M34,60 C28,6 136,6 130,60");
        private static readonly Geometry HappyShape = Parse("M59,61 Q66,52 73,61 M91,61 Q98,52 105,61");
        private static readonly Geometry ClosedShape = Parse("M59,59 Q66,65 73,59 M91,59 Q98,65 105,59");

        private static Geometry Parse(string s) { var g = Geometry.Parse(s); g.Freeze(); return g; }

        internal static void Head(DrawingContext dc, BotEyes eyes, double mouth, Pen antenna, bool tipRed)
        {
            dc.DrawLine(antenna, new Point(104, 30), new Point(118, 8));
            dc.DrawEllipse(tipRed ? Red : Pink, null, new Point(119, 7), 6, 6);
            dc.DrawRoundedRectangle(Shell, NavyEdge, new Rect(34, 28, 96, 66), 27, 27);
            dc.DrawRoundedRectangle(Navy, null, new Rect(45, 40, 74, 42), 18, 18);
            switch (eyes)
            {
                case BotEyes.Open:
                    dc.DrawEllipse(Cyan, null, new Point(66, 58), 6.5, 6.5);
                    dc.DrawEllipse(Cyan, null, new Point(98, 58), 6.5, 6.5);
                    break;
                case BotEyes.Happy: dc.DrawGeometry(null, EyePen, HappyShape); break;
                default: dc.DrawGeometry(null, EyePen, ClosedShape); break;
            }
            dc.DrawEllipse(Pink, null, new Point(82, 71), 7, Math.Max(1.2, mouth));
            dc.DrawGeometry(null, Band, BandShape);
            dc.DrawRoundedRectangle(Pink, null, new Rect(23, 46, 17, 32), 8, 8);
            dc.DrawRoundedRectangle(Pink, null, new Rect(124, 46, 17, 32), 8, 8);
        }
    }

    /// <summary>
    /// The FCZ radio robot on its little stage. It dances to the beat of the decks, dozes when nothing plays,
    /// and picks up a microphone and talks when the mic is on. The bars behind it are the real spectrum.
    /// </summary>
    public class RadioBot : BoothElement
    {
        public static readonly DependencyProperty DeckAProperty = Prop<RadioBot, bool>(nameof(DeckA), false);
        public static readonly DependencyProperty DeckBProperty = Prop<RadioBot, bool>(nameof(DeckB), false);
        public static readonly DependencyProperty IsMicOnProperty = Prop<RadioBot, bool>(nameof(IsMicOn), false);
        public static readonly DependencyProperty MicLevelProperty = Prop<RadioBot, double>(nameof(MicLevel), 0.0);
        public static readonly DependencyProperty IsOnAirProperty = Prop<RadioBot, bool>(nameof(IsOnAir), false);
        public bool DeckA { get => (bool)GetValue(DeckAProperty); set => SetValue(DeckAProperty, value); }
        public bool DeckB { get => (bool)GetValue(DeckBProperty); set => SetValue(DeckBProperty, value); }
        public bool IsMicOn { get => (bool)GetValue(IsMicOnProperty); set => SetValue(IsMicOnProperty, value); }
        public double MicLevel { get => (double)GetValue(MicLevelProperty); set => SetValue(MicLevelProperty, value); }
        public bool IsOnAir { get => (bool)GetValue(IsOnAirProperty); set => SetValue(IsOnAirProperty, value); }

        private static readonly Geometry FootL = Shape("M50,186 Q50,175 63,175 H72 V186 Z");
        private static readonly Geometry FootR = Shape("M114,186 Q114,175 101,175 H92 V186 Z");
        private static readonly Geometry ArmL = Shape("M40,112 Q20,120 17,138");
        private static readonly Geometry ArmR = Shape("M124,112 Q144,120 147,138");
        private static readonly Geometry BeamShape = Shape("M38,0 L52,0 L90,260 L0,260 Z");
        private static readonly Pen Handle = Line(Fill(0x5B7383), 6);
        private static readonly Pen MicEdge = Line(BotArt.Steel, 2, false);
        private Pen? _limb, _thinLimb;
        private Brush? _beamA, _beamB;
        private double _dance, _talk, _wait;

        private bool Playing => DeckA || DeckB;
        internal override bool NeedsFrames => Animated;
        internal override bool UsesMusic => true;

        protected override void Rebuild()
        {
            _limb = Line(Res("StudioLimb"), 9.5);
            _thinLimb = Line(Res("StudioLimb"), 4);
            _beamA = Beam(Res("StudioAccent"));
            _beamB = Beam(Res("StudioDeck2"));
        }

        private static Brush Beam(Brush source)
        {
            var c = source is SolidColorBrush s ? s.Color : Colors.White;
            var b = new LinearGradientBrush(Color.FromArgb(0x66, c.R, c.G, c.B), Color.FromArgb(0, c.R, c.G, c.B), 90);
            b.Freeze();
            return b;
        }

        protected override void OnTick(double dt)
        {
            // Asleep: a gentle breath needs far fewer frames
            _wait += dt;
            if (!Playing && !IsMicOn && _dance < 0.02 && _wait < 0.09) return;
            Paint(_wait);
            _wait = 0;
        }

        protected override void Draw(DrawingContext dc, double w, double h, double dt)
        {
            if (_limb == null || _thinLimb == null) Rebuild();
            _dance = Animated ? Ease(_dance, Playing ? 1 : 0, dt, 4) : 0;
            double micDb = MicLevel <= 0.0001 ? 0 : Math.Clamp((20 * Math.Log10(MicLevel) + 45) / 39, 0, 1);
            _talk = Animated ? Ease(_talk, IsMicOn ? micDb : 0, dt, 22) : 0;
            double t = T, m = _dance, kick = AudioPulse.Kick * m, beat = AudioPulse.BeatPhase, s = Math.Sin(beat * Math.PI);

            dc.PushClip(TopRounded(w, h, 13));

            // stage lights
            if (m > 0.03)
            {
                dc.PushOpacity(m * (0.65 + 0.35 * AudioPulse.Level));
                double bx = w * 0.21;
                Turn(dc, -12 + 13 * Math.Sin(t * 1.3), 45, 0, bx - 45, -24); dc.DrawGeometry(_beamA, null, BeamShape); dc.Pop();
                Turn(dc, 12 + 13 * Math.Sin(t * 1.1 + 1), 45, 0, w - bx - 45, -24); dc.DrawGeometry(_beamB, null, BeamShape); dc.Pop();
                dc.Pop();
            }

            // real spectrum
            double floor = 24, max = h * 0.52, bw = w / AudioPulse.BandCount;
            dc.PushOpacity(0.45);
            for (int i = 0; i < AudioPulse.BandCount; i++)
            {
                double v = Animated ? AudioPulse.Bands[i] : Playing ? 0.3 + 0.25 * Math.Sin(i * 1.3) : 0;
                double bh = 3 + v * max;
                dc.DrawRoundedRectangle(Res(i < AudioPulse.BandCount / 2 ? "StudioAccent" : "StudioDeck2"), null,
                    new Rect(i * bw + bw * 0.16, h - floor - bh, bw * 0.68, bh), 2, 2);
            }
            dc.Pop();
            dc.DrawRectangle(Res("StudioStageFloor"), null, new Rect(0, h - floor, w, floor));

            double k = Math.Min(w * 0.83 / 164, (h - 16) / 194);
            var place = new Matrix(k, 0, 0, k, (w - 164 * k) / 2, h - 7 - 190 * k);
            dc.PushTransform(new MatrixTransform(place));

            dc.DrawEllipse(Fill(0x000000, 0.16), null, new Point(82, 187), 46, 5);
            double idle = Animated ? Math.Sin(t * 1.6) : 0;
            double by = -Math.Abs(s) * 7 * m + (1 - m) * idle * 1.2;

            Turn(dc, m * Math.Max(0, s) * 20, 66, 146, 0, -Math.Max(0, s) * 5 * m);
            dc.DrawLine(_limb, new Point(66, 146), new Point(66, 176)); dc.DrawGeometry(BotArt.Pink, null, FootL); dc.Pop();
            Turn(dc, -m * Math.Max(0, -s) * 20, 98, 146, 0, -Math.Max(0, -s) * 5 * m);
            dc.DrawLine(_limb, new Point(98, 146), new Point(98, 176)); dc.DrawGeometry(BotArt.Pink, null, FootR); dc.Pop();

            Turn(dc, s * 5 * m, 82, 150, s * 5 * m, by);

            Turn(dc, m * (95 + 38 * Math.Sin(beat * Math.PI * 2)), 40, 112);
            dc.DrawGeometry(null, _limb, ArmL); dc.DrawEllipse(BotArt.Gold, null, new Point(17, 140), 8, 8); dc.Pop();

            Turn(dc, IsMicOn ? -58 : -m * (95 + 38 * Math.Sin(beat * Math.PI * 2 + 1.5)), 124, 112);
            dc.DrawGeometry(null, _limb, ArmR); dc.DrawEllipse(BotArt.Gold, null, new Point(147, 140), 8, 8);
            if (IsMicOn)
            {
                dc.DrawLine(Handle, new Point(147, 138), new Point(142, 112));
                dc.DrawEllipse(BotArt.Slate, MicEdge, new Point(141, 108), 9, 9);
            }
            dc.Pop();

            // body: speaker, dial and buttons
            dc.DrawRoundedRectangle(BotArt.Teal, null, new Rect(38, 92, 88, 62), 17, 17);
            dc.DrawEllipse(BotArt.TealDark, null, new Point(62, 123), 19, 19);
            double push = 1 + kick * 0.24;
            dc.DrawEllipse(BotArt.Navy, null, new Point(62, 123), 13 * push, 13 * push);
            dc.DrawEllipse(BotArt.Cyan, null, new Point(62, 123), 5 * push, 5 * push);
            dc.DrawRoundedRectangle(BotArt.TealDark, null, new Rect(89, 107, 28, 10), 5, 5);
            dc.DrawRectangle(BotArt.Gold, null, new Rect(92 + Math.Min(20, (AudioPulse.Level * 14 + kick * 7) * m), 107, 3.4, 10));
            dc.DrawEllipse(BotArt.Gold, null, new Point(96, 134), 6, 6);
            dc.DrawEllipse(BotArt.Gold, null, new Point(112, 134), 6, 6);

            bool asleep = !Playing && !IsMicOn;
            bool blink = Animated && t % 4 < 0.13;
            var eyes = asleep || blink ? BotEyes.Closed : Playing && !IsMicOn ? BotEyes.Happy : BotEyes.Open;
            Turn(dc, Math.Sin(beat * Math.PI + 0.6) * 8 * m + (1 - m) * (IsMicOn ? 0 : 7), 82, 92, 0, -kick * 2);
            BotArt.Head(dc, eyes, IsMicOn ? 2 + _talk * 8 : Playing ? 4 : 1.5, _thinLimb!, IsOnAir && (!Animated || t % 1 < 0.5));
            dc.Pop();

            dc.Pop(); // body
            dc.Pop(); // placement
            dc.Pop(); // clip
        }
    }

    /// <summary>The robot's head on its own: acts out voice effects, and nods in pop-up messages.</summary>
    public class BotHead : BoothElement
    {
        public static readonly DependencyProperty EchoProperty = Prop<BotHead, bool>(nameof(Echo), false);
        public static readonly DependencyProperty BassProperty = Prop<BotHead, bool>(nameof(Bass), false);
        public static readonly DependencyProperty PitchProperty = Prop<BotHead, bool>(nameof(Pitch), false);
        public static readonly DependencyProperty RobotProperty = Prop<BotHead, bool>(nameof(Robot), false);
        public static readonly DependencyProperty RadioProperty = Prop<BotHead, bool>(nameof(Radio), false);
        public bool Echo { get => (bool)GetValue(EchoProperty); set => SetValue(EchoProperty, value); }
        public bool Bass { get => (bool)GetValue(BassProperty); set => SetValue(BassProperty, value); }
        public bool Pitch { get => (bool)GetValue(PitchProperty); set => SetValue(PitchProperty, value); }
        public bool Robot { get => (bool)GetValue(RobotProperty); set => SetValue(RobotProperty, value); }
        public bool Radio { get => (bool)GetValue(RadioProperty); set => SetValue(RadioProperty, value); }

        private static readonly Pen Antenna = Line(Fill(0x7FA3B8), 4);
        internal override bool NeedsFrames => Animated;

        protected override void Draw(DrawingContext dc, double w, double h, double dt)
        {
            double t = Animated ? T : 0, m = Animated ? 1 : 0;
            double k = Math.Min(w / (Echo ? 158 : 124), h / 112);
            double tilt = (Robot ? Math.Round(Math.Sin(t * 5) * 2) * 7 : Math.Sin(t * 2.4) * 6) * m;
            double hop = (Pitch ? -12 * Math.Abs(Math.Sin(t * 4)) : Math.Sin(t * 2) * 2) * m;
            double size = 1 + (Bass ? 0.09 * Math.Abs(Math.Sin(t * 6)) * m : 0);
            for (int i = Echo ? 2 : 0; i >= 0; i--)
            {
                var p = Matrix.Identity;
                p.RotateAt(tilt, 82, 60);
                p.ScaleAt(size, size * (Pitch ? 1.1 : 1), 82, 60);
                p.Translate(-22 + i * 15, 6 + hop);
                p.Scale(k, k);
                dc.PushOpacity(i == 0 ? 1 : 0.32 / i);
                dc.PushTransform(new MatrixTransform(p));
                BotArt.Head(dc, BotEyes.Happy, 4, Antenna, false);
                if (Radio)
                {
                    // crackling "old radio" waves
                    var pen = Line(BotArt.Gold, 3);
                    for (int r = 0; r < 2; r++)
                    {
                        double a = 0.35 + 0.65 * Math.Abs(Math.Sin(t * 7 + r * 2));
                        dc.PushOpacity(a);
                        dc.DrawLine(pen, new Point(50 + r * 10, 14 - r * 6), new Point(56 + r * 10, 8 - r * 6));
                        dc.DrawLine(pen, new Point(56 + r * 10, 14 - r * 6), new Point(62 + r * 10, 8 - r * 6));
                        dc.Pop();
                    }
                }
                dc.Pop();
                dc.Pop();
            }
        }
    }
}
