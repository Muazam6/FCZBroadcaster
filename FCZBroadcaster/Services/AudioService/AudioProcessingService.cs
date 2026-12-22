using System;
using FCZBroadcaster.Models;

namespace FCZBroadcaster.Services.AudioService
{
    /// <summary>
    /// Broadcast DSP. All buffers are interleaved stereo float (L,R,L,R...).
    /// Every filter keeps separate state per channel and per signal path (mic vs. master mix),
    /// so nothing bleeds between channels or between the mic chain and the program mix.
    /// </summary>
    public class AudioProcessingService : IAudioProcessingService
    {
        private const int Channels = 2;
        // Broadcast voice curve: clean lows, less mud, clear mid presence, soft air, light de-ess
        // 4th-order Butterworth high-pass (two cascaded biquads): removes rumble, desk thumps and
        // plosive pops much more cleanly than a single 2nd-order stage, without thinning the voice.
        private const float MicHighPassHz = 80f;
        private const double ButterQ1 = 0.54119610;
        private const double ButterQ2 = 1.30656296;
        private const float MicWarmthHz = 200f;
        private const float MicWarmthDb = 1.0f;
        private const float MicMudHz = 320f;
        private const float MicMudDb = -2.0f;
        private const float MicPresenceHz = 4000f;
        private const float MicPresenceDb = 1.5f;
        private const float MicAirHz = 10000f;
        private const float MicAirDb = 0.8f;
        private const float MicDeEssHz = 7500f;
        private const float MicDeEssThresholdDb = -26f;
        private const float MicDeEssRatio = 3.5f;
        private const float MicDeEssMaxReduceDb = 6f;
        // Soft noise suppress: low threshold so quiet USB speech stays open; unity gain when speaking
        private const float MicNoiseGateThresholdDb = -54f;
        private const float MicNoiseGateAttackMs = 1.5f;
        private const float MicNoiseGateReleaseMs = 140f;
        // Gentle voice compressor — light makeup so speech doesn't burst into the limiter
        private const float MicVoiceCompThresholdDb = -16f;
        private const float MicVoiceCompRatio = 2.0f;
        private const float MicVoiceCompAttackMs = 12f;
        private const float MicVoiceCompReleaseMs = 120f;
        private const float MicVoiceCompMakeupDb = 0.5f;
        private const float MicCeilingDb = -4.0f;
        private const float MicLimiterReleaseMs = 100f;
        private const float MasterCeilingDb = -1.0f;
        private const float MasterLimiterReleaseMs = 80f;
        private const float LimiterLookaheadMs = 1.5f;
        private const float MasterLookaheadMs = 3.0f; // a little more lookahead = smoother, cleaner program peaks

        private readonly object _sync = new();
        private readonly float[] _currentSpectrum = new float[512];
        private readonly float[] _eqCenterFreqs = { 31.5f, 63f, 125f, 250f, 500f, 1000f, 2000f, 4000f, 8000f, 16000f };

        private float _sampleRate = 44100f;

        // Mic chain
        private readonly Biquad[] _micHighPass = { new(), new() };
        private readonly Biquad[] _micHighPass2 = { new(), new() };
        // Smoothed channel weights for the mono fold (see ApplyMicDynamicsOnly)
        private float _foldEnvL, _foldEnvR, _foldWeightL = 1f;
        private bool _foldPreferLeft = true;
        private float _masterGainApplied = 1f;
        private readonly Biquad[] _micWarmth = { new(), new() };
        private readonly Biquad[] _micMudCut = { new(), new() };
        private readonly Biquad[] _micPresence = { new(), new() };
        private readonly Biquad[] _micAir = { new(), new() };
        private readonly Biquad[] _micDeEssBand = { new(), new() };
        private readonly DeEsser _micDeEsser = new();
        private readonly Compressor _micCompressor = new();
        private readonly Compressor _micVoiceCompressor = new();
        private readonly NoiseGate _micGate = new();
        private readonly SpeechLeveler _micLeveler = new();
        private LookaheadLimiter _micLimiter = null!;

        // Voice effects
        private readonly Biquad[] _bassShelf = { new(), new() };
        private float _bassShelfDb = float.NaN;
        private readonly Biquad[] _radioHighPass = { new(), new() };
        private readonly Biquad[] _radioLowPass = { new(), new() };
        private float[][] _echoBuffers = null!;
        private int _echoWritePos;
        private readonly PitchShifter[] _pitchShifters = new PitchShifter[Channels];
        private double _roboticPhase;

        // Master (program) chain
        private readonly Biquad[,] _eq = new Biquad[Channels, 10];
        private readonly float[] _eqGains = new float[10];
        private LookaheadLimiter _masterLimiter = null!;
        private readonly Compressor _legacyCompressor = new();

        public event EventHandler<float[]>? ProcessedAudioAvailable;

        public float SampleRate => _sampleRate;

        public AudioProcessingService()
        {
            for (int ch = 0; ch < Channels; ch++)
                for (int b = 0; b < 10; b++)
                    _eq[ch, b] = new Biquad();

            BuildForSampleRate(_sampleRate);
        }

        public void Configure(int sampleRate)
        {
            if (sampleRate < 8000) sampleRate = 44100;
            lock (_sync)
            {
                BuildForSampleRate(sampleRate);
            }
        }

        public void Reset()
        {
            lock (_sync)
            {
                BuildForSampleRate(_sampleRate);
            }
        }

        private void BuildForSampleRate(float fs)
        {
            _sampleRate = fs;

            foreach (var hp in _micHighPass)
            {
                hp.SetHighPass(fs, MicHighPassHz, ButterQ1);
                hp.Reset();
            }
            foreach (var hp in _micHighPass2)
            {
                hp.SetHighPass(fs, MicHighPassHz, ButterQ2);
                hp.Reset();
            }
            _foldEnvL = _foldEnvR = 0f;
            _foldWeightL = 1f;
            _foldPreferLeft = true;

            float warmthFreq = Math.Min(MicWarmthHz, fs * 0.45f);
            float mudFreq = Math.Min(MicMudHz, fs * 0.45f);
            float presenceFreq = Math.Min(MicPresenceHz, fs * 0.45f);
            float airFreq = Math.Min(MicAirHz, fs * 0.45f);
            float deEssFreq = Math.Min(MicDeEssHz, fs * 0.45f);
            foreach (var f in _micWarmth)
            {
                f.SetLowShelf(fs, warmthFreq, MicWarmthDb);
                f.Reset();
            }
            foreach (var f in _micMudCut)
            {
                f.SetPeaking(fs, mudFreq, 0.9, MicMudDb);
                f.Reset();
            }
            foreach (var f in _micPresence)
            {
                f.SetPeaking(fs, presenceFreq, 1.1, MicPresenceDb);
                f.Reset();
            }
            foreach (var f in _micAir)
            {
                f.SetPeaking(fs, airFreq, 0.7, MicAirDb);
                f.Reset();
            }
            foreach (var f in _micDeEssBand)
            {
                f.SetBandPass(fs, deEssFreq, 1.8);
                f.Reset();
            }

            _micCompressor.Reset();
            _micVoiceCompressor.Reset();
            _legacyCompressor.Reset();
            _micGate.Reset();
            _micLeveler.Reset();
            _micDeEsser.Reset();
            _micLimiter = new LookaheadLimiter(fs, LimiterLookaheadMs, MicLimiterReleaseMs, MicCeilingDb);
            _masterLimiter = new LookaheadLimiter(fs, MasterLookaheadMs, MasterLimiterReleaseMs, MasterCeilingDb);

            _bassShelfDb = float.NaN;
            foreach (var f in _bassShelf) f.Reset();

            for (int ch = 0; ch < Channels; ch++)
            {
                _radioHighPass[ch].SetHighPass(fs, 400, 0.7071);
                _radioLowPass[ch].SetLowPass(fs, 3200, 0.7071);
                _radioHighPass[ch].Reset();
                _radioLowPass[ch].Reset();
                _pitchShifters[ch] = new PitchShifter(fs);
            }

            int echoFrames = (int)(fs * 2);
            _echoBuffers = new[] { new float[echoFrames], new float[echoFrames] };
            _echoWritePos = 0;
            _roboticPhase = 0;

            for (int b = 0; b < 10; b++)
            {
                for (int ch = 0; ch < Channels; ch++)
                {
                    _eq[ch, b].SetPeaking(fs, Math.Min(_eqCenterFreqs[b], fs * 0.45f), 1.0, _eqGains[b]);
                    _eq[ch, b].Reset();
                }
            }
        }

        // ================= MIC CHAIN =================

        /// <summary>
        /// Mic-only: mono fold → clarity EQ → soft gate → leveler → de-ess → dynamics.
        /// Music/system untouched.
        /// </summary>
        public void ApplyMicDynamicsOnly(float[] samples, AudioEffects effects)
        {
            ApplyMicDynamicsOnly(samples, samples.Length, effects);
        }

        public void ApplyMicDynamicsOnly(float[] samples, int count, AudioEffects effects)
        {
            if (samples == null || count <= 0) return;
            lock (_sync)
            {
                int frames = Math.Min(count, samples.Length) / Channels;

                // Mono fold. USB mics often put the voice on one channel only. The old code picked the
                // louder channel *per sample*, which flips between two different waveforms hundreds of
                // times a second and adds harsh distortion on real stereo/array mics. Instead, track each
                // channel's level slowly and follow the stronger channel with a smooth ~200 ms crossfade
                // (hysteresis prevents flapping). Averaging two spaced capsules would comb-filter the voice,
                // so we don't do that.
                float envCoef = (float)Math.Exp(-1.0 / (0.050 * _sampleRate));
                float weightCoef = (float)Math.Exp(-1.0 / (0.200 * _sampleRate));
                for (int f = 0, i = 0; f < frames; f++, i += Channels)
                {
                    float lIn = samples[i];
                    float rIn = samples[i + 1];

                    float al = Math.Abs(lIn), ar = Math.Abs(rIn);
                    _foldEnvL = al + (_foldEnvL - al) * envCoef;
                    _foldEnvR = ar + (_foldEnvR - ar) * envCoef;
                    float total = _foldEnvL + _foldEnvR;
                    if (total > 1e-5f)
                    {
                        float shareL = _foldEnvL / total;            // 0..1
                        if (_foldPreferLeft && shareL < 0.40f) _foldPreferLeft = false;
                        else if (!_foldPreferLeft && shareL > 0.60f) _foldPreferLeft = true;
                    }
                    float targetW = _foldPreferLeft ? 1f : 0f;
                    _foldWeightL = targetW + (_foldWeightL - targetW) * weightCoef;
                    float wL = _foldWeightL, wR = 1f - _foldWeightL;
                    float mono = lIn * wL + rIn * wR;

                    double l = _micHighPass[0].Process(mono);
                    double r = _micHighPass[1].Process(mono);
                    l = _micHighPass2[0].Process(l);
                    r = _micHighPass2[1].Process(r);
                    l = _micWarmth[0].Process(l);
                    r = _micWarmth[1].Process(r);
                    l = _micMudCut[0].Process(l);
                    r = _micMudCut[1].Process(r);
                    l = _micPresence[0].Process(l);
                    r = _micPresence[1].Process(r);
                    l = _micAir[0].Process(l);
                    r = _micAir[1].Process(r);
                    samples[i] = (float)l;
                    samples[i + 1] = (float)r;
                }

                float gateThreshold = effects.NoiseGateEnabled ? effects.NoiseGateThreshold : MicNoiseGateThresholdDb;
                float gateAttack = effects.NoiseGateEnabled ? effects.NoiseGateAttack : MicNoiseGateAttackMs;
                float gateRelease = effects.NoiseGateEnabled ? effects.NoiseGateRelease : MicNoiseGateReleaseMs;
                // Background gate is a gentle expander (-20 dB floor) so room tone never "breathes";
                // when the user turns the Noise Gate on, it closes harder (-30 dB).
                _micGate.FloorGain = effects.NoiseGateEnabled ? 0.0316f : 0.1f;
                _micGate.Process(samples, frames * Channels, _sampleRate, gateThreshold, gateAttack, gateRelease);

                // Boost quiet USB speech toward a broadcast target; never turns loud mics down
                _micLeveler.Process(samples, frames * Channels, _sampleRate);

                _micDeEsser.Process(samples, frames * Channels, _sampleRate,
                    _micDeEssBand, MicDeEssThresholdDb, MicDeEssRatio, MicDeEssMaxReduceDb);

                if (effects.CompressorEnabled)
                {
                    _micCompressor.Process(samples, frames * Channels, _sampleRate,
                        effects.CompressorThreshold, effects.CompressorRatio,
                        effects.CompressorAttack, effects.CompressorRelease, effects.CompressorMakeupGain);
                }
                else
                {
                    _micVoiceCompressor.Process(samples, frames * Channels, _sampleRate,
                        MicVoiceCompThresholdDb, MicVoiceCompRatio,
                        MicVoiceCompAttackMs, MicVoiceCompReleaseMs, MicVoiceCompMakeupDb);
                }
            }
        }

        public void ApplyVoiceEffectsOnly(float[] samples, AudioEffects effects)
        {
            ApplyVoiceEffectsOnly(samples, samples?.Length ?? 0, effects);
        }

        public void ApplyVoiceEffectsOnly(float[] samples, int count, AudioEffects effects)
        {
            if (samples == null || count <= 0) return;
            lock (_sync)
            {
                ApplyVoiceEffectsCore(samples, Math.Min(count, samples.Length), effects);
            }
        }

        /// <summary>
        /// Final mic safety stage after the mic fader: transparent peak limiting at -3 dBFS
        /// so loud voice never clips the mix bus.
        /// </summary>
        public void ApplyMicLimiter(float[] samples, int count)
        {
            if (samples == null || count <= 0) return;
            lock (_sync)
            {
                _micLimiter.Process(samples, Math.Min(count, samples.Length));
            }
        }

        public float MicGainReductionDb
        {
            get { lock (_sync) return _micLimiter.GainReductionDb; }
        }

        public float MasterGainReductionDb
        {
            get { lock (_sync) return _masterLimiter.GainReductionDb; }
        }

        private void ApplyVoiceEffectsCore(float[] samples, int count, AudioEffects effects)
        {
            if (effects.PitchShiftEnabled && Math.Abs(effects.PitchShiftSemitones) > 0.01f)
                ApplyPitchShift(samples, count, effects.PitchShiftSemitones);

            if (effects.BassBoostEnabled && effects.BassBoostAmount > 0)
                ApplyBassBoost(samples, count, effects.BassBoostAmount);

            if (effects.RoboticVoiceEnabled)
                ApplyRoboticVoice(samples, count, effects.RoboticFrequency, effects.RoboticDepth);

            if (effects.RadioEffectEnabled)
                ApplyRadioEffect(samples, count, effects.RadioDistortion);

            if (effects.EchoEnabled)
                ApplyEcho(samples, count, effects.EchoDelay, effects.EchoFeedback, effects.EchoMix);
        }

        // ================= MASTER CHAIN =================

        /// <summary>
        /// Program mix: optional EQ, then the always-on master limiter (-1 dBFS ceiling),
        /// then hands the buffer to the encoder/recorder.
        /// </summary>
        public void ProcessAudio(float[] inputSamples, AudioEffects effects)
            => ProcessAudio(inputSamples, effects, 1f);

        /// <summary>
        /// Program mix with master gain applied BEFORE the limiter (ramped per block, click-free),
        /// so turning the master up can never push samples past the ceiling.
        /// </summary>
        public void ProcessAudio(float[] inputSamples, AudioEffects effects, float masterGain)
        {
            if (inputSamples == null || inputSamples.Length == 0)
                return;

            lock (_sync)
            {
                int count = inputSamples.Length;

                masterGain = Math.Clamp(masterGain, 0f, 4f);
                _masterGainApplied = Helpers.AudioDsp.ApplyGainRamp(inputSamples, 0, count, _masterGainApplied, masterGain);

                if (effects.EqualizerEnabled && effects.EqualizerBands is { Length: 10 })
                    ApplyEqualizerCore(inputSamples, count, effects.EqualizerBands);

                if (effects.CompressorEnabled)
                    _legacyCompressor.Process(inputSamples, count, _sampleRate,
                        effects.CompressorThreshold, effects.CompressorRatio,
                        effects.CompressorAttack, effects.CompressorRelease, effects.CompressorMakeupGain);

                _masterLimiter.Process(inputSamples, count);
            }

            ProcessedAudioAvailable?.Invoke(this, inputSamples);
        }

        public void ApplyEqualizer(float[] samples, float[] bands)
        {
            if (samples == null || bands == null || bands.Length != 10) return;
            lock (_sync)
            {
                ApplyEqualizerCore(samples, samples.Length, bands);
            }
        }

        private void ApplyEqualizerCore(float[] samples, int count, float[] bands)
        {
            bool anyActive = false;
            for (int b = 0; b < 10; b++)
            {
                float gain = Math.Clamp(bands[b], -15f, 15f);
                if (Math.Abs(gain - _eqGains[b]) > 0.001f)
                {
                    _eqGains[b] = gain;
                    float freq = Math.Min(_eqCenterFreqs[b], _sampleRate * 0.45f);
                    for (int ch = 0; ch < Channels; ch++)
                        _eq[ch, b].SetPeaking(_sampleRate, freq, 1.0, gain);
                }
                if (Math.Abs(_eqGains[b]) > 0.01f) anyActive = true;
            }

            if (!anyActive) return;

            int frames = count / Channels;
            for (int f = 0, i = 0; f < frames; f++, i += Channels)
            {
                for (int ch = 0; ch < Channels; ch++)
                {
                    double x = samples[i + ch];
                    for (int b = 0; b < 10; b++)
                        x = _eq[ch, b].Process(x);
                    samples[i + ch] = (float)x;
                }
            }
        }

        public void ApplyCompressor(float[] samples, float threshold, float ratio, float attack, float release, float makeupGain = 0.0f)
        {
            if (samples == null) return;
            lock (_sync)
            {
                _legacyCompressor.Process(samples, samples.Length, _sampleRate, threshold, ratio, attack, release, makeupGain);
            }
        }

        public void ApplyLimiter(float[] samples, float threshold, float release)
        {
            if (samples == null) return;
            lock (_sync)
            {
                _masterLimiter.Process(samples, samples.Length);
            }
        }

        public void ApplyNoiseGate(float[] samples, float threshold, float attack = 5.0f, float release = 100.0f)
        {
            if (samples == null) return;
            lock (_sync)
            {
                _micGate.Process(samples, samples.Length, _sampleRate, threshold, attack, release);
            }
        }

        public void ApplyNormalization(float[] samples, float targetLevel)
        {
            float max = 0;
            foreach (var sample in samples)
            {
                float abs = Math.Abs(sample);
                if (abs > max) max = abs;
            }

            if (max > 0)
            {
                float gain = DbToLinear(targetLevel) / max;
                for (int i = 0; i < samples.Length; i++)
                    samples[i] *= gain;
            }
        }

        public float[] GetCurrentSpectrum() => _currentSpectrum;

        private static float DbToLinear(float db) => (float)Math.Pow(10, db / 20.0);

        // ================= VOICE EFFECTS =================

        private void ApplyEcho(float[] samples, int count, float delayMs, float feedback, float mix)
        {
            int size = _echoBuffers[0].Length;
            int delayFrames = Math.Clamp((int)(delayMs * 0.001f * _sampleRate), 1, size - 1);
            feedback = Math.Clamp(feedback, 0f, 0.85f);
            mix = Math.Clamp(mix, 0f, 1f);

            int frames = count / Channels;
            for (int f = 0, i = 0; f < frames; f++, i += Channels)
            {
                int readPos = _echoWritePos - delayFrames;
                if (readPos < 0) readPos += size;

                for (int ch = 0; ch < Channels; ch++)
                {
                    var buf = _echoBuffers[ch];
                    float dry = samples[i + ch];
                    float wet = buf[readPos];
                    buf[_echoWritePos] = dry + wet * feedback;
                    samples[i + ch] = dry + wet * mix;
                }

                if (++_echoWritePos >= size) _echoWritePos = 0;
            }
        }

        private void ApplyBassBoost(float[] samples, int count, float boostDb)
        {
            boostDb = Math.Clamp(boostDb, 0f, 15f);
            if (Math.Abs(boostDb - _bassShelfDb) > 0.01f)
            {
                _bassShelfDb = boostDb;
                foreach (var f in _bassShelf) f.SetLowShelf(_sampleRate, 120, boostDb);
            }

            int frames = count / Channels;
            for (int f = 0, i = 0; f < frames; f++, i += Channels)
            {
                samples[i] = (float)_bassShelf[0].Process(samples[i]);
                samples[i + 1] = (float)_bassShelf[1].Process(samples[i + 1]);
            }
        }

        private void ApplyPitchShift(float[] samples, int count, float semitones)
        {
            double ratio = Math.Pow(2.0, Math.Clamp(semitones, -12f, 12f) / 12.0);
            int frames = count / Channels;
            for (int f = 0, i = 0; f < frames; f++, i += Channels)
            {
                samples[i] = _pitchShifters[0].Process(samples[i], ratio);
                samples[i + 1] = _pitchShifters[1].Process(samples[i + 1], ratio);
            }
        }

        private void ApplyRoboticVoice(float[] samples, int count, float frequency, float depth)
        {
            depth = Math.Clamp(depth, 0f, 1f);
            double inc = 2 * Math.PI * frequency / _sampleRate;
            int frames = count / Channels;
            for (int f = 0, i = 0; f < frames; f++, i += Channels)
            {
                float mod = (float)Math.Sin(_roboticPhase);
                float g = (1 - depth) + mod * depth;
                samples[i] *= g;
                samples[i + 1] *= g;
                _roboticPhase += inc;
                if (_roboticPhase > 2 * Math.PI) _roboticPhase -= 2 * Math.PI;
            }
        }

        private void ApplyRadioEffect(float[] samples, int count, float distortion)
        {
            distortion = Math.Clamp(distortion, 0f, 1f);
            float drive = 1f + distortion * 3f;
            float norm = 1f / (float)Math.Tanh(drive);
            int frames = count / Channels;
            for (int f = 0, i = 0; f < frames; f++, i += Channels)
            {
                for (int ch = 0; ch < Channels; ch++)
                {
                    double x = _radioHighPass[ch].Process(samples[i + ch]);
                    x = _radioLowPass[ch].Process(x);
                    samples[i + ch] = (float)Math.Tanh(x * drive) * norm * 0.8f;
                }
            }
        }

        // ================= BUILDING BLOCKS =================

        /// <summary>RBJ biquad, transposed direct form II, double precision state.</summary>
        private sealed class Biquad
        {
            private double _b0 = 1, _b1, _b2, _a1, _a2;
            private double _z1, _z2;

            public double Process(double x)
            {
                double y = _b0 * x + _z1;
                _z1 = _b1 * x - _a1 * y + _z2;
                _z2 = _b2 * x - _a2 * y;
                // Flush denormals: long silences otherwise make filter math crawl (CPU spikes, crackle)
                if (_z1 > -1e-25 && _z1 < 1e-25) _z1 = 0;
                if (_z2 > -1e-25 && _z2 < 1e-25) _z2 = 0;
                return y;
            }

            public void Reset() { _z1 = _z2 = 0; }

            public void SetPeaking(double fs, double f0, double q, double gainDb)
            {
                double a = Math.Pow(10, gainDb / 40.0);
                double w = 2 * Math.PI * f0 / fs;
                double alpha = Math.Sin(w) / (2 * q);
                double cs = Math.Cos(w);
                Set(1 + alpha * a, -2 * cs, 1 - alpha * a, 1 + alpha / a, -2 * cs, 1 - alpha / a);
            }

            public void SetHighPass(double fs, double f0, double q)
            {
                double w = 2 * Math.PI * f0 / fs;
                double alpha = Math.Sin(w) / (2 * q);
                double cs = Math.Cos(w);
                Set((1 + cs) / 2, -(1 + cs), (1 + cs) / 2, 1 + alpha, -2 * cs, 1 - alpha);
            }

            public void SetLowPass(double fs, double f0, double q)
            {
                double w = 2 * Math.PI * f0 / fs;
                double alpha = Math.Sin(w) / (2 * q);
                double cs = Math.Cos(w);
                Set((1 - cs) / 2, 1 - cs, (1 - cs) / 2, 1 + alpha, -2 * cs, 1 - alpha);
            }

            public void SetLowShelf(double fs, double f0, double gainDb)
            {
                double a = Math.Pow(10, gainDb / 40.0);
                double w = 2 * Math.PI * f0 / fs;
                double cs = Math.Cos(w);
                double alpha = Math.Sin(w) / 2 * Math.Sqrt(2);
                double sqA = 2 * Math.Sqrt(a) * alpha;
                Set(a * ((a + 1) - (a - 1) * cs + sqA),
                    2 * a * ((a - 1) - (a + 1) * cs),
                    a * ((a + 1) - (a - 1) * cs - sqA),
                    (a + 1) + (a - 1) * cs + sqA,
                    -2 * ((a - 1) + (a + 1) * cs),
                    (a + 1) + (a - 1) * cs - sqA);
            }

            public void SetBandPass(double fs, double f0, double q)
            {
                double w = 2 * Math.PI * f0 / fs;
                double alpha = Math.Sin(w) / (2 * q);
                double cs = Math.Cos(w);
                Set(alpha, 0, -alpha, 1 + alpha, -2 * cs, 1 - alpha);
            }

            private void Set(double b0, double b1, double b2, double a0, double a1, double a2)
            {
                _b0 = b0 / a0; _b1 = b1 / a0; _b2 = b2 / a0;
                _a1 = a1 / a0; _a2 = a2 / a0;
            }
        }

        /// <summary>
        /// Light stereo-linked de-esser: reduces sibilance (6–9 kHz) without dulling the whole voice.
        /// </summary>
        private sealed class DeEsser
        {
            private float _grDb;

            public void Reset() => _grDb = 0;

            public void Process(float[] s, int count, float fs, Biquad[] detectBand,
                float thresholdDb, float ratio, float maxReduceDb)
            {
                ratio = Math.Max(1.1f, ratio);
                float attackCoef = (float)Math.Exp(-1.0 / (0.003 * fs));
                float releaseCoef = (float)Math.Exp(-1.0 / (0.060 * fs));
                float slope = 1f / ratio - 1f;

                int frames = count / Channels;
                for (int f = 0, i = 0; f < frames; f++, i += Channels)
                {
                    float bandL = (float)detectBand[0].Process(s[i]);
                    float bandR = (float)detectBand[1].Process(s[i + 1]);
                    float bandPeak = Math.Max(Math.Abs(bandL), Math.Abs(bandR));
                    float xDb = 20f * (float)Math.Log10(Math.Max(bandPeak, 1e-6f));
                    float over = xDb - thresholdDb;
                    float targetGr = over > 0 ? Math.Max(-maxReduceDb, slope * over) : 0f;

                    float coef = targetGr < _grDb ? attackCoef : releaseCoef;
                    _grDb = targetGr + (_grDb - targetGr) * coef;

                    float g = (float)Math.Pow(10, _grDb / 20.0);
                    s[i] *= g;
                    s[i + 1] *= g;
                }
            }
        }

        /// <summary>
        /// Stereo-linked feed-forward compressor with soft knee and log-domain gain smoothing.
        /// </summary>
        private sealed class Compressor
        {
            private const float KneeDb = 6f;
            private float _grDb;

            public void Reset() { _grDb = 0; }

            public void Process(float[] s, int count, float fs, float thresholdDb, float ratio,
                float attackMs, float releaseMs, float makeupDb)
            {
                ratio = Math.Max(1f, ratio);
                float attackCoef = (float)Math.Exp(-1.0 / (Math.Max(0.1f, attackMs) * 0.001 * fs));
                float releaseCoef = (float)Math.Exp(-1.0 / (Math.Max(1f, releaseMs) * 0.001 * fs));
                float slope = 1f / ratio - 1f;

                int frames = count / Channels;
                for (int f = 0, i = 0; f < frames; f++, i += Channels)
                {
                    float peak = Math.Max(Math.Abs(s[i]), Math.Abs(s[i + 1]));
                    float xDb = 20f * (float)Math.Log10(Math.Max(peak, 1e-6f));
                    float over = xDb - thresholdDb;

                    float targetGr;
                    if (2 * over < -KneeDb) targetGr = 0f;
                    else if (2 * Math.Abs(over) <= KneeDb)
                    {
                        float k = over + KneeDb / 2;
                        targetGr = slope * k * k / (2 * KneeDb);
                    }
                    else targetGr = slope * over;

                    float coef = targetGr < _grDb ? attackCoef : releaseCoef;
                    _grDb = targetGr + (_grDb - targetGr) * coef;

                    float g = (float)Math.Pow(10, (_grDb + makeupDb) / 20.0);
                    s[i] *= g;
                    s[i + 1] *= g;
                }
            }
        }

        /// <summary>
        /// Stereo-linked downward gate: long hold + hysteresis so soft consonants aren't chopped;
        /// when open, gain is exactly 1 (voice level untouched).
        /// </summary>
        private sealed class NoiseGate
        {
            public float FloorGain { get; set; } = 0.1f; // residual gain when closed
            private float _env;
            private float _gain = 1f;
            private bool _open = true;
            private int _holdFrames;

            public void Reset() { _env = 0; _gain = 1f; _open = true; _holdFrames = 0; }

            public void Process(float[] s, int count, float fs, float thresholdDb, float attackMs, float releaseMs)
            {
                float openLevel = DbToLinear(thresholdDb);
                float closeLevel = DbToLinear(thresholdDb - 8f);
                float envRelease = (float)Math.Exp(-1.0 / (0.025 * fs));
                float attackCoef = (float)Math.Exp(-1.0 / (Math.Max(0.5f, attackMs) * 0.001 * fs));
                float releaseCoef = (float)Math.Exp(-1.0 / (Math.Max(5f, releaseMs) * 0.001 * fs));
                int holdMax = (int)(0.28f * fs); // hold through short gaps in speech

                int frames = count / Channels;
                for (int f = 0, i = 0; f < frames; f++, i += Channels)
                {
                    float peak = Math.Max(Math.Abs(s[i]), Math.Abs(s[i + 1]));
                    _env = peak > _env ? peak : peak + (_env - peak) * envRelease;

                    if (_env >= openLevel) { _open = true; _holdFrames = holdMax; }
                    else if (_env < closeLevel)
                    {
                        if (_holdFrames > 0) _holdFrames--;
                        else _open = false;
                    }

                    float target = _open ? 1f : FloorGain;
                    float coef = target > _gain ? attackCoef : releaseCoef;
                    _gain = target + (_gain - target) * coef;

                    s[i] *= _gain;
                    s[i + 1] *= _gain;
                }
            }
        }

        /// <summary>
        /// Slow speech-only boost toward a broadcast loudness target.
        /// Raises quiet USB mics; does not turn loud laptop mics down (compressor handles that).
        /// Releases boost during silence so noise is not amplified.
        /// </summary>
        private sealed class SpeechLeveler
        {
            private const float TargetRms = 0.08f;      // ~-22 dBFS — solid without bursting
            private const float SpeechFloor = 0.0032f;  // ~-50 dBFS — ignore below this
            private const float MaxGain = 2.0f;         // +6 dB max (was +12 — caused blasting)
            private const float MinGain = 0.7f;         // mild turn-down when already hot
            private float _gain = 1f;
            private float _rms;

            public void Reset() { _gain = 1f; _rms = 0f; }

            public void Process(float[] s, int count, float fs)
            {
                float rmsAttack = (float)Math.Exp(-1.0 / (0.08 * fs));
                float rmsRelease = (float)Math.Exp(-1.0 / (0.25 * fs));
                float gainUp = (float)Math.Exp(-1.0 / (0.70 * fs));   // slower boost = less pump
                float gainDown = (float)Math.Exp(-1.0 / (0.50 * fs));
                float silenceDown = (float)Math.Exp(-1.0 / (1.00 * fs));

                int frames = count / Channels;
                for (int f = 0, i = 0; f < frames; f++, i += Channels)
                {
                    float peak = Math.Max(Math.Abs(s[i]), Math.Abs(s[i + 1]));
                    float instant = 0.7071f * peak;

                    float rmsCoef = instant > _rms ? rmsAttack : rmsRelease;
                    _rms = instant + (_rms - instant) * rmsCoef;

                    float targetGain;
                    if (peak < SpeechFloor)
                    {
                        targetGain = 1f;
                    }
                    else
                    {
                        float needed = TargetRms / Math.Max(_rms, 1e-5f);
                        targetGain = Math.Clamp(needed, MinGain, MaxGain);
                    }

                    float coef = targetGain > _gain ? gainUp : (peak < SpeechFloor ? silenceDown : gainDown);
                    _gain = targetGain + (_gain - targetGain) * coef;

                    s[i] *= _gain;
                    s[i + 1] *= _gain;
                }
            }
        }

        /// <summary>
        /// Stereo-linked lookahead peak limiter. The gain reaches its target before the peak
        /// leaves the delay line, so peaks are reduced smoothly instead of being clipped.
        /// </summary>
        private sealed class LookaheadLimiter
        {
            private readonly float[] _delayL;
            private readonly float[] _delayR;
            private readonly float[] _required;
            private readonly int _length;
            private readonly float _target;
            private readonly float _ceiling;
            private readonly float _attackCoef;
            private readonly float _releaseCoef;
            private int _pos;
            private float _gain = 1f;
            private float _minGainSeen = 1f;

            public LookaheadLimiter(float fs, float lookaheadMs, float releaseMs, float ceilingDb)
            {
                _length = Math.Max(8, (int)(fs * lookaheadMs * 0.001f));
                _delayL = new float[_length];
                _delayR = new float[_length];
                _required = new float[_length];
                Array.Fill(_required, 1f);
                _ceiling = DbToLinear(ceilingDb);
                _target = _ceiling * 0.97f;
                _attackCoef = (float)Math.Exp(-5.0 / _length);
                _releaseCoef = (float)Math.Exp(-1.0 / (releaseMs * 0.001 * fs));
            }

            public float GainReductionDb
            {
                get
                {
                    float g = _minGainSeen;
                    _minGainSeen = 1f;
                    return 20f * (float)Math.Log10(Math.Max(g, 1e-4f));
                }
            }

            public void Process(float[] s, int count)
            {
                int frames = count / Channels;
                for (int f = 0, i = 0; f < frames; f++, i += Channels)
                {
                    float inL = s[i], inR = s[i + 1];
                    float peak = Math.Max(Math.Abs(inL), Math.Abs(inR));

                    float leaving = _required[_pos];
                    _required[_pos] = peak > _target ? _target / peak : 1f;

                    float windowMin = leaving;
                    for (int k = 0; k < _length; k++)
                    {
                        float r = _required[k];
                        if (r < windowMin) windowMin = r;
                    }

                    float coef = windowMin < _gain ? _attackCoef : _releaseCoef;
                    _gain = windowMin + (_gain - windowMin) * coef;
                    if (_gain < _minGainSeen) _minGainSeen = _gain;

                    s[i] = SafetyClip(_delayL[_pos] * _gain);
                    s[i + 1] = SafetyClip(_delayR[_pos] * _gain);

                    _delayL[_pos] = inL;
                    _delayR[_pos] = inR;
                    if (++_pos >= _length) _pos = 0;
                }
            }

            private float SafetyClip(float x)
            {
                float a = Math.Abs(x);
                if (a <= _target) return x;
                float range = _ceiling - _target;
                float y = _target + range * (float)Math.Tanh((a - _target) / range);
                return x < 0 ? -y : y;
            }
        }

        /// <summary>
        /// Two-tap crossfading delay-line pitch shifter (smooth, click-free).
        /// </summary>
        private sealed class PitchShifter
        {
            private readonly float[] _buffer;
            private readonly int _window;
            private int _write;
            private double _phase;

            public PitchShifter(float fs)
            {
                _window = Math.Max(256, (int)(fs * 0.04f));
                _buffer = new float[_window * 2 + 4];
            }

            public float Process(float x, double ratio)
            {
                _buffer[_write] = x;

                _phase += (1.0 - ratio) / _window;
                _phase -= Math.Floor(_phase);
                double p2 = _phase + 0.5;
                if (p2 >= 1.0) p2 -= 1.0;

                float y1 = Read(_phase * _window);
                float y2 = Read(p2 * _window);
                double g1 = Math.Sin(Math.PI * _phase);
                double g2 = Math.Sin(Math.PI * p2);

                if (++_write >= _buffer.Length) _write = 0;
                return (float)(y1 * g1 * g1 + y2 * g2 * g2);
            }

            private float Read(double delay)
            {
                double pos = _write - delay - 1;
                int n = _buffer.Length;
                while (pos < 0) pos += n;
                int i0 = (int)pos;
                double frac = pos - i0;
                int i1 = i0 + 1;
                if (i0 >= n) i0 -= n;
                if (i1 >= n) i1 -= n;
                return (float)(_buffer[i0] * (1 - frac) + _buffer[i1] * frac);
            }
        }
    }
}
