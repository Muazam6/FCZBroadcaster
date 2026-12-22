using System;
using NAudio.Wave;
using NAudio.CoreAudioApi;

namespace FCZBroadcaster.Services.AudioService
{
    public class SystemAudioCaptureService : ISystemAudioCaptureService
    {
        private MMDevice? _renderDevice;
        private WasapiLoopbackCapture? _capture;
        private byte[] _captureBuffer = Array.Empty<byte>();
        private DateTime _lastPeakUiUpdate = DateTime.MinValue;

        public event EventHandler<SystemAudioChunk>? AudioDataAvailable;
        public event EventHandler<float>? PeakLevelChanged;

        public WaveFormat? WaveFormat => _capture?.WaveFormat;
        public bool IsCapturing => _capture?.CaptureState == CaptureState.Capturing;

        public void StartCapture(int sampleRate)
        {
            if (IsCapturing) return;

            StopCapture();

            using var enumerator = new MMDeviceEnumerator();
            _renderDevice = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);

            _capture = new WasapiLoopbackCapture(_renderDevice)
            {
                ShareMode = AudioClientShareMode.Shared
            };

            _capture.DataAvailable += OnCaptureDataAvailable;
            _capture.StartRecording();
        }

        private void OnCaptureDataAvailable(object? sender, WaveInEventArgs e)
        {
            if (e.BytesRecorded == 0 || _capture?.WaveFormat == null) return;

            if (_captureBuffer.Length < e.BytesRecorded)
                _captureBuffer = new byte[e.BytesRecorded];

            Array.Copy(e.Buffer, _captureBuffer, e.BytesRecorded);
            AudioDataAvailable?.Invoke(this, new SystemAudioChunk
            {
                Buffer = _captureBuffer,
                Count = e.BytesRecorded
            });

            var now = DateTime.UtcNow;
            if ((now - _lastPeakUiUpdate).TotalMilliseconds >= 100)
            {
                _lastPeakUiUpdate = now;
                float peak = ComputePeak(_capture.WaveFormat, _captureBuffer, e.BytesRecorded);
                PeakLevelChanged?.Invoke(this, peak);
            }
        }

        private static float ComputePeak(WaveFormat format, byte[] buffer, int bytesRecorded)
        {
            float max = 0;

            if (format.Encoding == WaveFormatEncoding.IeeeFloat)
            {
                int step = 4 * format.Channels;
                for (int i = 0; i + 3 < bytesRecorded; i += step)
                {
                    float sample = BitConverter.ToSingle(buffer, i);
                    float abs = Math.Abs(sample);
                    if (abs > max) max = abs;
                }
            }
            else if (format.BitsPerSample == 16)
            {
                int step = 2 * format.Channels;
                for (int i = 0; i + 1 < bytesRecorded; i += step)
                {
                    short sample = BitConverter.ToInt16(buffer, i);
                    float abs = Math.Abs(sample / 32768f);
                    if (abs > max) max = abs;
                }
            }

            return max;
        }

        public void StopCapture()
        {
            if (_capture != null)
            {
                try
                {
                    _capture.DataAvailable -= OnCaptureDataAvailable;
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine($"Error unsubscribing from System Audio Capture: {ex.Message}");
                }

                try
                {
                    _capture.StopRecording();
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine($"Error stopping System Audio Capture: {ex.Message}");
                }

                try
                {
                    _capture.Dispose();
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine($"Error disposing System Audio Capture: {ex.Message}");
                }

                _capture = null;
            }

            try { _renderDevice?.Dispose(); } catch { }
            _renderDevice = null;
        }

        public void Dispose()
        {
            StopCapture();
        }
    }
}
