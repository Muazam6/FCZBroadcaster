using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;

namespace FCZBroadcaster.Helpers
{
    /// <summary>
    /// Listens to what the decks play (never changes it) and turns it into numbers the studio animations use:
    /// loudness, bass kick, beat phase and a 24-band spectrum. The audio threads only copy samples into a ring;
    /// all analysis runs on the UI thread, and only while something animated is on screen.
    /// </summary>
    public static class AudioPulse
    {
        private const int RingSize = 65536;      // power of two
        private const int FftSize = 1024;
        private const int FftBits = 10;
        public const int BandCount = 24;

        public sealed class Tap
        {
            internal readonly float[] Ring = new float[RingSize];
            internal long Written;
            internal long LastFeed;
            internal int Rate = 44100;
            internal double Play;

            /// <summary>Called from an audio thread. No locks, no allocations.</summary>
            public void Feed(float[] buffer, int offset, int count, int channels, int sampleRate, float gain)
            {
                if (count <= 0 || channels <= 0) return;
                long w = Written;
                int end = offset + count - channels;
                for (int i = offset; i <= end; i += channels)
                {
                    float s = buffer[i];
                    if (channels > 1) s = (s + buffer[i + 1]) * 0.5f;
                    Ring[(int)(w & (RingSize - 1))] = s * gain;
                    w++;
                }
                Rate = sampleRate;
                Interlocked.Exchange(ref Written, w);
                Interlocked.Exchange(ref LastFeed, Stopwatch.GetTimestamp());
            }
        }

        private static readonly List<Tap> Taps = new();
        private static readonly float[] Mono = new float[FftSize];
        private static readonly NAudio.Dsp.Complex[] Fft = new NAudio.Dsp.Complex[FftSize];
        private static readonly double[] BandsSmooth = new double[BandCount];
        private static double _bassAverage;
        private static double _sinceBeat;
        private static double _period = 0.5;
        private static double _clock;

        /// <summary>Overall loudness of the decks, 0..1.</summary>
        public static double Level { get; private set; }
        /// <summary>Jumps up on every bass hit and falls away quickly, 0..1.</summary>
        public static double Kick { get; private set; }
        /// <summary>Counts beats; the fraction is the position inside the current beat.</summary>
        public static double BeatPhase { get; private set; }
        /// <summary>Spectrum, low to high, 0..1 each.</summary>
        public static IReadOnlyList<double> Bands => BandsSmooth;

        public static Tap CreateTap()
        {
            var tap = new Tap();
            lock (Taps) Taps.Add(tap);
            return tap;
        }

        /// <summary>UI thread, once per animation frame.</summary>
        public static void Update(double dt)
        {
            if (dt <= 0) return;
            _clock += dt;
            Array.Clear(Mono, 0, FftSize);
            bool any = false;
            int rate = 44100;

            lock (Taps)
            {
                foreach (var tap in Taps)
                {
                    long written = Interlocked.Read(ref tap.Written);
                    double age = (Stopwatch.GetTimestamp() - Interlocked.Read(ref tap.LastFeed)) / (double)Stopwatch.Frequency;
                    if (written < FftSize || age > 0.45) { tap.Play = written; continue; }

                    // Sound is heard a little after it is handed to Windows, so read slightly behind the newest sample
                    double target = written - 0.45 * tap.Rate;
                    if (Math.Abs(tap.Play - target) > 0.4 * tap.Rate) tap.Play = target;
                    else tap.Play += tap.Rate * dt + (target - tap.Play) * Math.Min(1, dt * 1.2);

                    long end = Math.Clamp((long)tap.Play, 0, written);
                    if (end < FftSize) continue;
                    for (int i = 0; i < FftSize; i++)
                        Mono[i] += tap.Ring[(int)((end - FftSize + i) & (RingSize - 1))];
                    rate = tap.Rate;
                    any = true;
                }
            }

            double bass = 0, level = 0;
            if (any)
            {
                double sum = 0;
                for (int i = 0; i < FftSize; i++)
                {
                    double window = 0.5 - 0.5 * Math.Cos(2 * Math.PI * i / (FftSize - 1));
                    sum += Mono[i] * Mono[i];
                    Fft[i].X = (float)(Mono[i] * window);
                    Fft[i].Y = 0;
                }
                level = Math.Min(1, Math.Sqrt(sum / FftSize) * 3.2);
                NAudio.Dsp.FastFourierTransform.FFT(true, FftBits, Fft);
            }

            double binHz = rate / (double)FftSize;
            for (int b = 0; b < BandCount; b++)
            {
                double value = 0;
                if (any)
                {
                    double lo = 45 * Math.Pow(260, b / (double)BandCount);          // 45 Hz … ~11.7 kHz
                    double hi = 45 * Math.Pow(260, (b + 1) / (double)BandCount);
                    int i0 = Math.Max(1, (int)(lo / binHz));
                    int i1 = Math.Min(FftSize / 2 - 1, Math.Max(i0, (int)(hi / binHz)));
                    double peak = 0;
                    for (int i = i0; i <= i1; i++)
                        peak = Math.Max(peak, Math.Sqrt(Fft[i].X * Fft[i].X + Fft[i].Y * Fft[i].Y));
                    if (b < 6) bass += peak;
                    double db = 20 * Math.Log10(peak + 1e-7);
                    value = Math.Clamp((db + 74 + b * 0.7) / 56, 0, 1);
                }
                double speed = value > BandsSmooth[b] ? 20 : 7;
                BandsSmooth[b] += (value - BandsSmooth[b]) * Math.Min(1, dt * speed);
            }

            Level += (level - Level) * Math.Min(1, dt * 10);
            _bassAverage += (bass - _bassAverage) * Math.Min(1, dt * 1.6);
            Kick *= Math.Exp(-7 * dt);
            _sinceBeat += dt;
            BeatPhase += dt / _period;

            if (any && bass > 0.01 && bass > _bassAverage * 1.22)
            {
                Kick = Math.Max(Kick, Math.Clamp((bass / Math.Max(_bassAverage, 0.0001) - 0.95) * 0.9, 0.35, 1));
                if (_sinceBeat > 0.29)
                {
                    if (_sinceBeat < 0.95) _period = Math.Clamp(_period + (_sinceBeat - _period) * 0.18, 0.36, 0.78);
                    _sinceBeat = 0;
                    BeatPhase -= (BeatPhase - Math.Round(BeatPhase)) * 0.4;         // ease onto the beat
                }
            }
        }
    }
}
