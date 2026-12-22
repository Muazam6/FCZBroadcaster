using System;
using FCZBroadcaster.Models;

namespace FCZBroadcaster.Services.AudioService
{
    public interface IAudioProcessingService
    {
        event EventHandler<float[]>? ProcessedAudioAvailable;

        float SampleRate { get; }
        float MicGainReductionDb { get; }
        float MasterGainReductionDb { get; }

        void Configure(int sampleRate);
        void Reset();

        void ProcessAudio(float[] inputSamples, AudioEffects effects);
        /// <summary>Program chain with master gain applied (ramped) before the limiter.</summary>
        void ProcessAudio(float[] inputSamples, AudioEffects effects, float masterGain);
        void ApplyMicDynamicsOnly(float[] samples, AudioEffects effects);
        void ApplyMicDynamicsOnly(float[] samples, int count, AudioEffects effects);
        void ApplyVoiceEffectsOnly(float[] samples, AudioEffects effects);
        void ApplyVoiceEffectsOnly(float[] samples, int count, AudioEffects effects);
        void ApplyMicLimiter(float[] samples, int count);
        void ApplyEqualizer(float[] samples, float[] bands);
        void ApplyCompressor(float[] samples, float threshold, float ratio, float attack, float release, float makeupGain = 0.0f);
        void ApplyLimiter(float[] samples, float threshold, float release);
        void ApplyNoiseGate(float[] samples, float threshold, float attack = 5.0f, float release = 100.0f);
        void ApplyNormalization(float[] samples, float targetLevel);
        float[] GetCurrentSpectrum();
    }
}
