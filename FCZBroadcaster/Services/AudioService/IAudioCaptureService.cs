using System;
using System.Collections.Generic;
using FCZBroadcaster.Models;

namespace FCZBroadcaster.Services.AudioService
{
    public interface IAudioCaptureService
    {
        event EventHandler<float[]>? AudioDataAvailable;
        event EventHandler<float>? PeakLevelChanged;

        IEnumerable<CaptureDeviceInfo> GetAvailableInputDevices();
        void StartCapture(AudioInput input, int sampleRate = 44100, int bufferMilliseconds = 40);
        void StopCapture();
        bool IsCapturing { get; }
        float CurrentPeakLevel { get; }
        void SetInputVolume(float volume);
        void SetMute(bool muted);
    }
}
