using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using FCZBroadcaster.Models;

using FCZBroadcaster.Services.Diagnostics;

namespace FCZBroadcaster.Services.AudioService
{
    /// <summary>
    /// WASAPI mic capture. Callback only buffers audio; a paced pump thread emits
    /// stereo float blocks so the mix clock never runs on the WASAPI realtime thread.
    /// </summary>
    public class AudioCaptureService : IAudioCaptureService, IDisposable
    {
        private readonly object _bufferLock = new();
        private MMDevice? _captureDevice;
        private WasapiCapture? _capture;
        private BufferedWaveProvider? _buffer;
        private ISampleProvider? _sampleProvider;
        private MediaFoundationResampler? _mfResampler;
        private float _currentPeakLevel;
        private float _inputVolume = 1.0f;
        private float _appliedVolume = 1.0f;
        private bool _isMuted;
        private float[] _emitBuffer = Array.Empty<float>();
        private int _emitFrames;
        private int _bufferMilliseconds = 40;
        private double _sourceBytesPerMs = 192.0;
        private volatile bool _deviceLost;

        private Thread? _pumpThread;
        private volatile bool _pumpRunning;
        private readonly AutoResetEvent _pumpWake = new(false);

        public event EventHandler<float[]>? AudioDataAvailable;
        public event EventHandler<float>? PeakLevelChanged;

        public bool IsCapturing =>
            _capture != null && _capture.CaptureState == CaptureState.Capturing;

        public float CurrentPeakLevel => _currentPeakLevel;

        public IEnumerable<CaptureDeviceInfo> GetAvailableInputDevices()
        {
            var list = new List<CaptureDeviceInfo>();
            try
            {
                using var enumerator = new MMDeviceEnumerator();
                var devices = enumerator.EnumerateAudioEndPoints(DataFlow.Capture, DeviceState.Active);
                int index = 0;
                foreach (var device in devices)
                {
                    try
                    {
                        list.Add(new CaptureDeviceInfo
                        {
                            ProductName = device.FriendlyName,
                            DeviceId = device.ID,
                            DeviceIndex = index++
                        });
                    }
                    finally
                    {
                        try { device.Dispose(); } catch { }
                    }
                }
            }
            catch (Exception ex)
            {
                AppLog.Error("Audio", $"Could not list microphones: {ex.Message}");
            }
            return list;
        }

        public void StartCapture(AudioInput input, int sampleRate = 44100, int bufferMilliseconds = 40)
        {
            StopCapture();

            if (sampleRate < 8000) sampleRate = 44100;
            _bufferMilliseconds = Math.Clamp(bufferMilliseconds, 20, 80);

            _captureDevice = ResolveDevice(input);
            if (_captureDevice == null)
                throw new InvalidOperationException("No capture device available.");

            // Event-driven WASAPI with a short device buffer: steady ~10 ms packets instead of
            // bursty 50 ms polling chunks -> lower latency and far less jitter in the voice path.
            _capture = CreateCapture(_captureDevice, useEventSync: true);

            var captureFormat = _capture.WaveFormat;
            _buffer = new BufferedWaveProvider(captureFormat)
            {
                DiscardOnBufferOverflow = true,
                BufferDuration = TimeSpan.FromMilliseconds(500),
                ReadFully = false
            };
            _sourceBytesPerMs = captureFormat.AverageBytesPerSecond / 1000.0;

            ISampleProvider source = _buffer.ToSampleProvider();
            if (source.WaveFormat.Channels == 1)
                source = new MonoToStereoSampleProvider(source);
            else if (source.WaveFormat.Channels > 2)
                source = new MultiplexingSampleProvider(new[] { source }, 2); // take first two channels of array mics

            if (source.WaveFormat.SampleRate != sampleRate)
            {
                try
                {
                    source = new WdlResamplingSampleProvider(source, sampleRate);
                    _mfResampler = null;
                }
                catch
                {
                    var target = WaveFormat.CreateIeeeFloatWaveFormat(sampleRate, 2);
                    _mfResampler = new MediaFoundationResampler(_buffer, target) { ResamplerQuality = 60 };
                    source = _mfResampler.ToSampleProvider();
                    if (source.WaveFormat.Channels == 1)
                        source = new MonoToStereoSampleProvider(source);
                }
            }
            else
            {
                _mfResampler = null;
            }

            _sampleProvider = source;
            _emitFrames = Math.Max(256, sampleRate * _bufferMilliseconds / 1000);
            _emitBuffer = new float[_emitFrames * 2];

            _capture.DataAvailable += OnDataAvailable;
            _capture.RecordingStopped += OnRecordingStopped;
            try
            {
                _capture.StartRecording();
            }
            catch (Exception ex)
            {
                // Some drivers reject event-driven shared mode; fall back to classic polling
                AppLog.Warn("Audio", $"Event-driven capture refused by the driver ({ex.Message}); using polling mode");
                try { _capture.DataAvailable -= OnDataAvailable; } catch { }
                try { _capture.RecordingStopped -= OnRecordingStopped; } catch { }
                try { _capture.Dispose(); } catch { }
                _capture = CreateCapture(_captureDevice, useEventSync: false);
                _capture.DataAvailable += OnDataAvailable;
                _capture.RecordingStopped += OnRecordingStopped;
                _capture.StartRecording();
            }

            _recoveryAttempts = 0;
            _deviceLost = false;
            _appliedVolume = _isMuted ? 0f : _inputVolume;
            _pumpRunning = true;
            _pumpThread = new Thread(PumpLoop)
            {
                IsBackground = true,
                Name = "FCZ-MicPump",
                Priority = ThreadPriority.AboveNormal
            };
            _pumpThread.Start();
        }

        public void StopCapture()
        {
            _pumpRunning = false;
            try { _pumpWake.Set(); } catch { }

            var pump = _pumpThread;
            _pumpThread = null;
            if (pump != null && pump.IsAlive)
            {
                try { pump.Join(500); } catch { }
            }

            WasapiCapture? capture;
            lock (_restartLock)
            {
                capture = _capture;
                _capture = null;
            }
            if (capture != null)
            {
                try { capture.DataAvailable -= OnDataAvailable; } catch { }
                try { capture.RecordingStopped -= OnRecordingStopped; } catch { }
                try
                {
                    if (capture.CaptureState != CaptureState.Stopped)
                        capture.StopRecording();
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine($"Error stopping WASAPI capture: {ex.Message}");
                }
                try { capture.Dispose(); } catch { }
            }

            lock (_bufferLock)
            {
                try { _mfResampler?.Dispose(); } catch { }
                _mfResampler = null;
                _sampleProvider = null;
                _buffer = null;
            }

            try { _captureDevice?.Dispose(); } catch { }
            _captureDevice = null;
            _currentPeakLevel = 0;
        }

        private static WasapiCapture CreateCapture(MMDevice device, bool useEventSync)
        {
            return new WasapiCapture(device, useEventSync, useEventSync ? 20 : 100)
            {
                ShareMode = AudioClientShareMode.Shared
            };
        }

        /// <summary>True when the mic stopped delivering audio (unplugged/disabled). Music keeps flowing.</summary>
        public bool IsDeviceLost => _deviceLost;

        public void SetInputVolume(float volume) => _inputVolume = Math.Clamp(volume, 0.0f, 2.0f);

        public void SetMute(bool muted) => _isMuted = muted;

        private static MMDevice? ResolveDevice(AudioInput input)
        {
            using var enumerator = new MMDeviceEnumerator();

            if (!string.IsNullOrWhiteSpace(input.DeviceId))
            {
                try { return enumerator.GetDevice(input.DeviceId); }
                catch { /* fall through */ }
            }

            try
            {
                var devices = enumerator.EnumerateAudioEndPoints(DataFlow.Capture, DeviceState.Active);
                MMDevice? chosen = null;
                int index = 0;
                foreach (var d in devices)
                {
                    bool take =
                        (!string.IsNullOrWhiteSpace(input.Name) &&
                         string.Equals(d.FriendlyName, input.Name, StringComparison.OrdinalIgnoreCase))
                        || (string.IsNullOrWhiteSpace(input.Name) && index == input.DeviceIndex);

                    if (take && chosen == null)
                        chosen = d;
                    else
                        try { d.Dispose(); } catch { }

                    index++;
                }
                if (chosen != null) return chosen;
            }
            catch { /* fall through to default */ }

            // "Default Device" in Windows Sound settings is the Console/Multimedia role
            try
            {
                return enumerator.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Multimedia);
            }
            catch
            {
                try { return enumerator.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Communications); }
                catch { return null; }
            }
        }

        private void OnRecordingStopped(object? sender, StoppedEventArgs e)
        {
            if (e.Exception == null)
                return;

            AppLog.Error("Audio", $"Microphone stopped unexpectedly: {e.Exception.Message} — trying to recover");
            _deviceLost = true;

            // Auto-recover (driver hiccup, sleep/resume, exclusive-mode grab by another app).
            // Music and the stream keep running on silence meanwhile.
            if (!_pumpRunning || _recoveryAttempts >= 5)
                return;
            _recoveryAttempts++;
            var stoppedCapture = sender as WasapiCapture;
            System.Threading.Tasks.Task.Run(async () =>
            {
                await System.Threading.Tasks.Task.Delay(1000 * _recoveryAttempts).ConfigureAwait(false);
                TryRestartCapture(stoppedCapture);
            });
        }

        private int _recoveryAttempts;

        private void TryRestartCapture(WasapiCapture? stoppedCapture)
        {
            lock (_restartLock)
            {
                if (!_pumpRunning || _captureDevice == null || !ReferenceEquals(_capture, stoppedCapture))
                    return;
                try
                {
                    var old = _capture;
                    if (old != null)
                    {
                        try { old.DataAvailable -= OnDataAvailable; } catch { }
                        try { old.RecordingStopped -= OnRecordingStopped; } catch { }
                        try { old.Dispose(); } catch { }
                    }

                    var fresh = CreateCapture(_captureDevice, useEventSync: false);
                    if (_buffer != null && !fresh.WaveFormat.Equals(_buffer.WaveFormat))
                    {
                        // Device format changed under us; a full restart (Stop/Go Live) is needed
                        fresh.Dispose();
                        _capture = null;
                        return;
                    }
                    fresh.DataAvailable += OnDataAvailable;
                    fresh.RecordingStopped += OnRecordingStopped;
                    _capture = fresh;
                    fresh.StartRecording();
                    AppLog.Success("Audio", "Microphone recovered");
                }
                catch (Exception ex)
                {
                    AppLog.Warn("Audio", $"Microphone recovery attempt failed: {ex.Message}");
                }
            }
        }

        private readonly object _restartLock = new();

        private void OnDataAvailable(object? sender, WaveInEventArgs e)
        {
            if (e.BytesRecorded <= 0) return;

            lock (_bufferLock)
            {
                try { _buffer?.AddSamples(e.Buffer, 0, e.BytesRecorded); }
                catch { }
            }

            try { _pumpWake.Set(); } catch { }
        }

        /// <summary>
        /// Mic-clocked pump: emits a block as soon as the mic has delivered one, so the mix follows the
        /// microphone's own clock (no drift, no zero-padding dropouts). If the mic stops delivering
        /// (unplugged, driver hiccup) it falls back to a wall clock and emits silence so music,
        /// encoding and the stream keep running.
        /// </summary>
        private void PumpLoop()
        {
            var clock = Stopwatch.StartNew();
            long lastEmitMs = 0;
            int blockMs = _bufferMilliseconds;
            double maxLatencyMs = Math.Max(blockMs * 4, 120);

            while (_pumpRunning)
            {
                _pumpWake.WaitOne(Math.Max(5, blockMs / 2));
                if (!_pumpRunning) break;

                int emitted = 0;
                // Drain everything that is ready (normally one block); cap to avoid starving the CPU
                while (_pumpRunning && emitted < 8)
                {
                    double bufferedMs = GetBufferedMilliseconds();

                    // After a stall the backlog would add permanent delay; skip ahead to stay live
                    if (bufferedMs > maxLatencyMs)
                        DropOldest(bufferedMs - blockMs * 2);

                    // small margin so the resampler always gets a full read (a short read would mean a click)
                    if (GetBufferedMilliseconds() < blockMs + 6)
                        break;

                    if (!TryEmitOneBlock())
                        break;

                    emitted++;
                    lastEmitMs = clock.ElapsedMilliseconds;
                    _deviceLost = false;
                    _recoveryAttempts = 0;
                }

                if (emitted == 0)
                {
                    long now = clock.ElapsedMilliseconds;
                    // No mic data for ~3 blocks: keep the program alive on the wall clock
                    if (now - lastEmitMs >= blockMs * 3L)
                    {
                        EmitSilenceBlock();
                        lastEmitMs = now - blockMs * 2L; // continue at ~1 block per blockMs while silent
                        if (now > 1000) _deviceLost = true;
                    }
                }
            }
        }

        private double GetBufferedMilliseconds()
        {
            lock (_bufferLock)
            {
                var b = _buffer;
                if (b == null || _sourceBytesPerMs <= 0) return 0;
                return b.BufferedBytes / _sourceBytesPerMs;
            }
        }

        private void DropOldest(double ms)
        {
            lock (_bufferLock)
            {
                var b = _buffer;
                if (b == null || ms <= 0) return;
                int align = b.WaveFormat.BlockAlign;
                int bytes = (int)(ms * _sourceBytesPerMs);
                bytes -= bytes % Math.Max(1, align);
                if (bytes <= 0) return;
                var trash = new byte[Math.Min(bytes, b.BufferedBytes)];
                b.Read(trash, 0, trash.Length);
            }
        }

        private void EmitSilenceBlock()
        {
            if (_emitBuffer.Length == 0) return;
            Array.Clear(_emitBuffer, 0, _emitBuffer.Length);
            _currentPeakLevel = 0;
            try { AudioDataAvailable?.Invoke(this, _emitBuffer); }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Mic silence emit error: {ex.Message}");
            }
        }

        private bool TryEmitOneBlock()
        {
            float[] emit;
            int frames;

            lock (_bufferLock)
            {
                emit = _emitBuffer;
                frames = _emitFrames;
                if (_sampleProvider == null || emit.Length == 0 || frames <= 0)
                    return false;
            }

            int needed = frames * 2;
            int read;
            try
            {
                lock (_bufferLock)
                {
                    if (_sampleProvider == null) return false;
                    read = _sampleProvider.Read(emit, 0, needed);
                }
            }
            catch
            {
                return false;
            }

            if (read < needed)
            {
                // Partial read (resampler edge): pad the tail rather than dropping what we have
                Array.Clear(emit, read, needed - read);
                read = needed;
            }

            float peak = 0f;
            float targetVol = _isMuted ? 0f : _inputVolume;
            float vol = _appliedVolume;
            float step = (targetVol - vol) / Math.Max(1, read / 2);
            for (int i = 0; i < read; i += 2)
            {
                vol += step;
                float l = emit[i] * vol;
                float r = emit[i + 1] * vol;
                // Keep float headroom here; the mic limiter downstream handles peaks cleanly.
                // Only guard against absurd values (driver glitches) so they can't blow up the DSP.
                if (l > 4f) l = 4f; else if (l < -4f) l = -4f;
                if (r > 4f) r = 4f; else if (r < -4f) r = -4f;
                emit[i] = l;
                emit[i + 1] = r;
                float a = Math.Max(Math.Abs(l), Math.Abs(r));
                if (a > peak) peak = a;
            }
            _appliedVolume = targetVol;
            if (peak > 1f) peak = 1f;

            _currentPeakLevel = peak;

            try { AudioDataAvailable?.Invoke(this, emit); }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Mic AudioDataAvailable error: {ex.Message}");
            }

            return true;
        }

        public void Dispose()
        {
            StopCapture();
            try { _pumpWake.Dispose(); } catch { }
        }
    }
}
