using System;
using System.Collections.Generic;
using FCZBroadcaster.Models;
using FCZBroadcaster.Services.Diagnostics;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace FCZBroadcaster.Services.Studio
{
    public interface IAudioToolsService : IDisposable
    {
        IReadOnlyList<CaptureDeviceInfo> GetOutputDevices();

        /// <summary>Off-air microphone check: opens the mic on its own just to measure the level.</summary>
        bool StartMicTest(string deviceId);
        void StopMicTest();
        bool IsMicTesting { get; }
        event EventHandler<float>? MicTestLevel;

        /// <summary>Headphone monitor of the processed microphone while live.</summary>
        bool StartMonitor(string deviceId, int sampleRate);
        void StopMonitor();
        bool IsMonitoring { get; }
        float MonitorVolume { get; set; }
        /// <summary>Called from the audio thread with interleaved stereo float samples.</summary>
        void FeedMonitor(float[] stereo, int count);
    }

    public sealed class AudioToolsService : IAudioToolsService
    {
        private readonly object _lock = new();
        private WasapiCapture? _testCapture;
        private MMDevice? _testDevice;
        private DateTime _lastLevelEvent;
        private float _levelHold;

        private WasapiOut? _monitorOut;
        private MMDevice? _monitorDevice;
        private BufferedWaveProvider? _monitorBuffer;
        private byte[] _monitorBytes = Array.Empty<byte>();
        private volatile float _monitorVolume = 0.8f;

        public event EventHandler<float>? MicTestLevel;

        public bool IsMicTesting { get { lock (_lock) return _testCapture != null; } }
        public bool IsMonitoring { get { lock (_lock) return _monitorOut != null; } }
        public float MonitorVolume { get => _monitorVolume; set => _monitorVolume = Math.Clamp(value, 0f, 1.5f); }

        public IReadOnlyList<CaptureDeviceInfo> GetOutputDevices()
        {
            var list = new List<CaptureDeviceInfo> { new CaptureDeviceInfo { ProductName = "Windows default output", DeviceId = string.Empty, DeviceIndex = -1 } };
            try
            {
                using var en = new MMDeviceEnumerator();
                int i = 0;
                foreach (var d in en.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
                {
                    try { list.Add(new CaptureDeviceInfo { ProductName = d.FriendlyName, DeviceId = d.ID, DeviceIndex = i++ }); }
                    finally { try { d.Dispose(); } catch { } }
                }
            }
            catch (Exception ex)
            {
                AppLog.Warn("Audio", $"Could not list output devices: {ex.Message}");
            }
            return list;
        }

        private static MMDevice? Resolve(MMDeviceEnumerator en, string deviceId, DataFlow flow)
        {
            if (!string.IsNullOrEmpty(deviceId))
            {
                try
                {
                    var d = en.GetDevice(deviceId);
                    if (d.State == DeviceState.Active) return d;
                    d.Dispose();
                }
                catch { }
            }
            try { return en.GetDefaultAudioEndpoint(flow, Role.Multimedia); } catch { return null; }
        }

        // ------------------------------------------------------------------ mic test

        public bool StartMicTest(string deviceId)
        {
            StopMicTest();
            try
            {
                using var en = new MMDeviceEnumerator();
                var device = Resolve(en, deviceId, DataFlow.Capture);
                if (device == null)
                {
                    AppLog.Warn("Audio", "Mic test: no microphone available");
                    return false;
                }
                var cap = new WasapiCapture(device, true, 30);
                cap.DataAvailable += OnTestData;
                cap.RecordingStopped += (_, e) =>
                {
                    if (e.Exception != null) AppLog.Warn("Audio", $"Mic test stopped: {e.Exception.Message}");
                };
                cap.StartRecording();
                lock (_lock)
                {
                    _testDevice = device;
                    _testCapture = cap;
                }
                AppLog.Info("Audio", $"Mic test started on \"{device.FriendlyName}\"");
                return true;
            }
            catch (Exception ex)
            {
                AppLog.Error("Audio", "Mic test could not open the microphone", ex);
                StopMicTest();
                return false;
            }
        }

        private void OnTestData(object? sender, WaveInEventArgs e)
        {
            var cap = sender as WasapiCapture;
            if (cap == null || e.BytesRecorded <= 0) return;
            var fmt = cap.WaveFormat;
            float peak = 0f;
            if (fmt.Encoding == WaveFormatEncoding.IeeeFloat || (fmt.Encoding == WaveFormatEncoding.Extensible && fmt.BitsPerSample == 32))
            {
                for (int i = 0; i + 3 < e.BytesRecorded; i += 4)
                {
                    float v = Math.Abs(BitConverter.ToSingle(e.Buffer, i));
                    if (v > peak) peak = v;
                }
            }
            else if (fmt.BitsPerSample == 16)
            {
                for (int i = 0; i + 1 < e.BytesRecorded; i += 2)
                {
                    float v = Math.Abs(BitConverter.ToInt16(e.Buffer, i) / 32768f);
                    if (v > peak) peak = v;
                }
            }
            _levelHold = Math.Max(peak, _levelHold);
            var now = DateTime.UtcNow;
            if ((now - _lastLevelEvent).TotalMilliseconds >= 50)
            {
                _lastLevelEvent = now;
                float l = _levelHold;
                _levelHold = 0;
                MicTestLevel?.Invoke(this, l);
            }
        }

        public void StopMicTest()
        {
            WasapiCapture? cap;
            MMDevice? dev;
            lock (_lock)
            {
                cap = _testCapture; _testCapture = null;
                dev = _testDevice; _testDevice = null;
            }
            if (cap != null)
            {
                try { cap.DataAvailable -= OnTestData; } catch { }
                try { cap.StopRecording(); } catch { }
                try { cap.Dispose(); } catch { }
                AppLog.Info("Audio", "Mic test stopped");
            }
            try { dev?.Dispose(); } catch { }
            MicTestLevel?.Invoke(this, 0f);
        }

        // ------------------------------------------------------------------ monitor

        public bool StartMonitor(string deviceId, int sampleRate)
        {
            StopMonitor();
            try
            {
                using var en = new MMDeviceEnumerator();
                var device = Resolve(en, deviceId, DataFlow.Render);
                if (device == null) return false;

                var fmt = WaveFormat.CreateIeeeFloatWaveFormat(sampleRate > 0 ? sampleRate : 44100, 2);
                var buffer = new BufferedWaveProvider(fmt)
                {
                    DiscardOnBufferOverflow = true,
                    BufferDuration = TimeSpan.FromMilliseconds(300),
                    ReadFully = true
                };
                var output = new WasapiOut(device, AudioClientShareMode.Shared, true, 40);
                output.Init(buffer);
                output.Play();
                lock (_lock)
                {
                    _monitorDevice = device;
                    _monitorBuffer = buffer;
                    _monitorOut = output;
                }
                AppLog.Info("Audio", $"Mic monitor on \"{device.FriendlyName}\"");
                return true;
            }
            catch (Exception ex)
            {
                AppLog.Error("Audio", "Mic monitor could not start", ex);
                StopMonitor();
                return false;
            }
        }

        public void FeedMonitor(float[] stereo, int count)
        {
            var buffer = _monitorBuffer;
            if (buffer == null || count <= 0) return;
            try
            {
                int bytes = count * 4;
                if (_monitorBytes.Length < bytes) _monitorBytes = new byte[bytes];
                float vol = _monitorVolume;
                for (int i = 0; i < count; i++)
                {
                    float s = Math.Clamp(stereo[i] * vol, -1f, 1f);
                    BitConverter.TryWriteBytes(new Span<byte>(_monitorBytes, i * 4, 4), s);
                }
                // Keep latency low: if the device fell behind, drop what's queued instead of drifting.
                if (buffer.BufferedDuration.TotalMilliseconds > 200) buffer.ClearBuffer();
                buffer.AddSamples(_monitorBytes, 0, bytes);
            }
            catch { }
        }

        public void StopMonitor()
        {
            WasapiOut? output;
            MMDevice? dev;
            lock (_lock)
            {
                output = _monitorOut; _monitorOut = null;
                dev = _monitorDevice; _monitorDevice = null;
                _monitorBuffer = null;
            }
            if (output != null)
            {
                try { output.Stop(); } catch { }
                try { output.Dispose(); } catch { }
                AppLog.Info("Audio", "Mic monitor stopped");
            }
            try { dev?.Dispose(); } catch { }
        }

        public void Dispose()
        {
            StopMicTest();
            StopMonitor();
        }
    }
}
