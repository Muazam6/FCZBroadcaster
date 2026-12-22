using System;
using FCZBroadcaster.Models;

namespace FCZBroadcaster.Services.EncodingService
{
    public interface IEncodingService
    {
        event EventHandler<byte[]>? EncodedDataAvailable;

        /// <summary>Bitrate (kbps) the encoder is currently producing, or 0 when not initialized.</summary>
        int CurrentBitrate { get; }

        /// <summary>Sample rate (Hz) the encoder is currently producing, or 0 when not initialized.</summary>
        int CurrentSampleRate { get; }

        void Initialize(AudioFormat format, int bitrate, int sampleRate, int channels);
        void EncodeAudio(float[] audioData);
        void EncodeAudio(float[] audioData, int count);
        byte[] GetEncodedData();
        void Flush();
        void Dispose();
    }
}
