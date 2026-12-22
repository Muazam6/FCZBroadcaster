using System;
using NAudio.Wave;

namespace FCZBroadcaster.Services.AudioService
{
    public interface ISystemAudioCaptureService : IDisposable
    {
        event EventHandler<SystemAudioChunk>? AudioDataAvailable;
        event EventHandler<float>? PeakLevelChanged;
        
        WaveFormat? WaveFormat { get; }

        void StartCapture(int sampleRate);
        void StopCapture();
        bool IsCapturing { get; }
    }
}
