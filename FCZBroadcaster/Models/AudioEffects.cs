using CommunityToolkit.Mvvm.ComponentModel;
using System;

namespace FCZBroadcaster.Models
{
    public partial class AudioEffects : ObservableObject
    {
        public Guid Id { get; set; }
        public string Name { get; set; } = "Default";

        // ISO 10-band indices used by AudioProcessingService: 31.5, 63, 125, 250, 500, 1k, 2k, 4k, 8k, 16k Hz
        public float[] EqualizerBands { get; set; } = new float[10];

        [ObservableProperty]
        private bool _equalizerEnabled;

        [ObservableProperty]
        private bool _compressorEnabled;

        [ObservableProperty]
        private float _compressorThreshold = -20.0f;

        [ObservableProperty]
        private float _compressorRatio = 4.0f;

        [ObservableProperty]
        private float _compressorAttack = 10.0f;

        [ObservableProperty]
        private float _compressorRelease = 100.0f;

        [ObservableProperty]
        private float _compressorMakeupGain = 0.0f;

        [ObservableProperty]
        private bool _limiterEnabled;

        [ObservableProperty]
        private float _limiterThreshold = -1.0f;

        [ObservableProperty]
        private float _limiterRelease = 50.0f;

        [ObservableProperty]
        private bool _noiseGateEnabled;

        [ObservableProperty]
        private float _noiseGateThreshold = -40.0f;

        [ObservableProperty]
        private float _noiseGateAttack = 5.0f;

        [ObservableProperty]
        private float _noiseGateRelease = 100.0f;

        [ObservableProperty]
        private bool _stereoEnhancementEnabled;

        [ObservableProperty]
        private float _stereoWidth = 0.0f;

        [ObservableProperty]
        private bool _normalizationEnabled;

        [ObservableProperty]
        private float _normalizationLevel = -3.0f;

        [ObservableProperty]
        private bool _echoEnabled;

        [ObservableProperty]
        private float _echoDelay = 250.0f;

        [ObservableProperty]
        private float _echoFeedback = 0.3f;

        [ObservableProperty]
        private float _echoMix = 0.3f;

        [ObservableProperty]
        private bool _bassBoostEnabled;

        [ObservableProperty]
        private float _bassBoostAmount = 6.0f;

        [ObservableProperty]
        private bool _pitchShiftEnabled;

        [ObservableProperty]
        private float _pitchShiftSemitones = 0.0f;

        [ObservableProperty]
        private bool _roboticVoiceEnabled;

        [ObservableProperty]
        private float _roboticFrequency = 100.0f;

        [ObservableProperty]
        private float _roboticDepth = 0.5f;

        [ObservableProperty]
        private bool _radioEffectEnabled;

        [ObservableProperty]
        private float _radioDistortion = 0.3f;

        public AudioEffects()
        {
            Id = Guid.NewGuid();
            for (int i = 0; i < EqualizerBands.Length; i++)
            {
                EqualizerBands[i] = 0.0f;
            }
        }

        /// <summary>UI band mapped to 63 Hz (index 1).</summary>
        public float EqBand60Hz
        {
            get => EqualizerBands[1];
            set => SetEqBand(1, value, nameof(EqBand60Hz));
        }

        /// <summary>UI band mapped to 250 Hz (index 3).</summary>
        public float EqBand250Hz
        {
            get => EqualizerBands[3];
            set => SetEqBand(3, value, nameof(EqBand250Hz));
        }

        /// <summary>UI band mapped to 1 kHz (index 5).</summary>
        public float EqBand1kHz
        {
            get => EqualizerBands[5];
            set => SetEqBand(5, value, nameof(EqBand1kHz));
        }

        /// <summary>UI band mapped to 4 kHz (index 7).</summary>
        public float EqBand4kHz
        {
            get => EqualizerBands[7];
            set => SetEqBand(7, value, nameof(EqBand4kHz));
        }

        /// <summary>UI band mapped to 16 kHz (index 9).</summary>
        public float EqBand16kHz
        {
            get => EqualizerBands[9];
            set => SetEqBand(9, value, nameof(EqBand16kHz));
        }

        private void SetEqBand(int index, float value, string propertyName)
        {
            if (Math.Abs(EqualizerBands[index] - value) < 0.001f)
                return;

            EqualizerBands[index] = value;
            OnPropertyChanged(propertyName);
        }

        /// <summary>Resets Audio Effects tab controls (EQ, compressor, noise gate) to factory defaults.</summary>
        public void ResetAudioEffectsTabToDefaults()
        {
            EqualizerEnabled = false;
            CompressorEnabled = false;
            CompressorThreshold = -20.0f;
            CompressorRatio = 4.0f;
            CompressorAttack = 10.0f;
            CompressorRelease = 100.0f;
            CompressorMakeupGain = 0.0f;
            NoiseGateEnabled = false;
            NoiseGateThreshold = -40.0f;
            NoiseGateAttack = 5.0f;
            NoiseGateRelease = 100.0f;

            for (int i = 0; i < EqualizerBands.Length; i++)
                EqualizerBands[i] = 0.0f;

            NotifyEqBandsChanged();
        }

        /// <summary>Resets microphone voice effect settings to factory defaults.</summary>
        public void ResetVoiceEffectsToDefaults()
        {
            EchoEnabled = false;
            EchoDelay = 250.0f;
            EchoFeedback = 0.3f;
            EchoMix = 0.3f;
            BassBoostEnabled = false;
            BassBoostAmount = 6.0f;
            PitchShiftEnabled = false;
            PitchShiftSemitones = 0.0f;
            RoboticVoiceEnabled = false;
            RoboticFrequency = 100.0f;
            RoboticDepth = 0.5f;
            RadioEffectEnabled = false;
            RadioDistortion = 0.3f;
        }

        private void NotifyEqBandsChanged()
        {
            OnPropertyChanged(nameof(EqBand60Hz));
            OnPropertyChanged(nameof(EqBand250Hz));
            OnPropertyChanged(nameof(EqBand1kHz));
            OnPropertyChanged(nameof(EqBand4kHz));
            OnPropertyChanged(nameof(EqBand16kHz));
        }
    }
}
