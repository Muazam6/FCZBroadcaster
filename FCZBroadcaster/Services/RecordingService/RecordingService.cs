using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using NAudio.Wave;
using NAudio.Lame;
using FCZBroadcaster.Helpers;
using FCZBroadcaster.Models;

namespace FCZBroadcaster.Services.RecordingService
{
    /// <summary>
    /// Show recorder. MP3 is encoded from 32-bit float (no truncation); WAV is written as
    /// 16-bit PCM with TPDF dither. Every sample is clamped so a hot mix can never wrap around.
    /// </summary>
    public class RecordingService : IRecordingService, IDisposable
    {
        private RecordingSession? _currentSession;
        private object? _writer; // WaveFileWriter or LameMP3FileWriter
        private bool _writerIsFloat;
        private readonly object _lockObject = new object();
        private byte[] _pcmWriteBuffer = Array.Empty<byte>();
        private float[] _floatScratch = Array.Empty<float>();
        private uint _ditherState = 0xA5A5A5A5u;
        private DateTime _lastDurationEvent = DateTime.MinValue;

        public event EventHandler<RecordingSession>? RecordingStatusChanged;
        public event EventHandler<TimeSpan>? RecordingDurationChanged;

        public RecordingSession? CurrentSession => _currentSession;
        public bool IsRecording => _currentSession?.Status == RecordingStatus.Recording;

        public Task StartRecordingAsync(RecordingSession session)
        {
            return Task.Run(() =>
            {
                lock (_lockObject)
                {
                    // Finalize any previous file properly (this used to deadlock on our own lock and leak the writer)
                    if (_currentSession != null &&
                        (_currentSession.Status == RecordingStatus.Recording || _currentSession.Status == RecordingStatus.Paused))
                    {
                        StopCore();
                    }

                    _currentSession = session;

                    var directory = Path.GetDirectoryName(session.FilePath);
                    if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
                        Directory.CreateDirectory(directory);

                    var sampleRate = session.SampleRate > 0 ? session.SampleRate : 44100;
                    string extension = Path.GetExtension(session.FilePath).ToLowerInvariant();
                    bool useMp3 = session.Format == AudioFormat.MP3 ||
                                  extension == ".mp3" ||
                                  session.Format is AudioFormat.AAC or AudioFormat.OGG or AudioFormat.FLAC;

                    if (useMp3)
                    {
                        if (extension != ".mp3")
                            session.FilePath = Path.ChangeExtension(session.FilePath, ".mp3");

                        int bitrate = session.Bitrate > 0 ? session.Bitrate : 96;
                        bitrate = Math.Clamp(bitrate, 64, 320);
                        var config = new LameConfig
                        {
                            BitRate = bitrate,
                            VBR = VBRMode.Off,
                            Mode = MPEGMode.JointStereo,
                        };

                        try
                        {
                            _writer = new LameMP3FileWriter(session.FilePath,
                                WaveFormat.CreateIeeeFloatWaveFormat(sampleRate, 2), config);
                            _writerIsFloat = true;
                        }
                        catch (Exception ex)
                        {
                            System.Diagnostics.Debug.WriteLine($"Float MP3 recorder init failed, using 16-bit: {ex.Message}");
                            _writer = new LameMP3FileWriter(session.FilePath, new WaveFormat(sampleRate, 16, 2), config);
                            _writerIsFloat = false;
                        }
                    }
                    else
                    {
                        _writer = new WaveFileWriter(session.FilePath, new WaveFormat(sampleRate, 16, 2));
                        _writerIsFloat = false;
                    }

                    _currentSession.Status = RecordingStatus.Recording;
                    _currentSession.StartedAt = DateTime.Now;
                    _lastDurationEvent = DateTime.MinValue;

                    RecordingStatusChanged?.Invoke(this, _currentSession);
                }
            });
        }

        public Task StopRecordingAsync()
        {
            return Task.Run(() =>
            {
                lock (_lockObject)
                {
                    StopCore();
                }
            });
        }

        /// <summary>Must be called while holding <see cref="_lockObject"/>.</summary>
        private void StopCore()
        {
            if (_currentSession == null)
                return;

            try
            {
                if (_writer is WaveFileWriter waveWriter)
                {
                    waveWriter.Flush();
                    waveWriter.Dispose();
                }
                else if (_writer is LameMP3FileWriter mp3Writer)
                {
                    mp3Writer.Flush();
                    mp3Writer.Dispose();
                }
            }
            catch (Exception ex)
            {
                FCZBroadcaster.Services.Diagnostics.AppLog.Error("Recording", $"Error finalizing recording: {ex.Message}");
            }
            _writer = null;

            if (_currentSession.Status is RecordingStatus.Recording or RecordingStatus.Paused)
            {
                _currentSession.Status = RecordingStatus.Stopped;
                _currentSession.StoppedAt = DateTime.Now;

                if (_currentSession.StartedAt.HasValue)
                    _currentSession.Duration = DateTime.Now - _currentSession.StartedAt.Value;

                try
                {
                    if (File.Exists(_currentSession.FilePath))
                        _currentSession.FileSize = new FileInfo(_currentSession.FilePath).Length;
                }
                catch { }

                RecordingStatusChanged?.Invoke(this, _currentSession);
            }

            _currentSession = null;
        }

        public Task PauseRecordingAsync()
        {
            return Task.Run(() =>
            {
                lock (_lockObject)
                {
                    if (_currentSession != null && _currentSession.Status == RecordingStatus.Recording)
                    {
                        _currentSession.Status = RecordingStatus.Paused;
                        RecordingStatusChanged?.Invoke(this, _currentSession);
                    }
                }
            });
        }

        public Task ResumeRecordingAsync()
        {
            return Task.Run(() =>
            {
                lock (_lockObject)
                {
                    if (_currentSession != null && _currentSession.Status == RecordingStatus.Paused)
                    {
                        _currentSession.Status = RecordingStatus.Recording;
                        RecordingStatusChanged?.Invoke(this, _currentSession);
                    }
                }
            });
        }

        public void WriteAudioData(float[] audioData)
        {
            if (audioData == null || audioData.Length == 0) return;

            TimeSpan? durationToReport = null;
            lock (_lockObject)
            {
                if (_currentSession?.Status != RecordingStatus.Recording || _writer == null)
                    return;

                int count = audioData.Length;
                if (_floatScratch.Length < count)
                    _floatScratch = new float[count];
                Array.Copy(audioData, _floatScratch, count);
                AudioDsp.Sanitize(_floatScratch, count);

                try
                {
                    if (_writerIsFloat && _writer is LameMP3FileWriter floatMp3)
                    {
                        floatMp3.Write(MemoryMarshal.AsBytes(_floatScratch.AsSpan(0, count)));
                    }
                    else
                    {
                        int byteCount = count * 2;
                        if (_pcmWriteBuffer.Length < byteCount)
                            _pcmWriteBuffer = new byte[byteCount];
                        AudioDsp.FloatToPcm16Dithered(_floatScratch, count, _pcmWriteBuffer, ref _ditherState);

                        if (_writer is WaveFileWriter waveWriter)
                            waveWriter.Write(_pcmWriteBuffer, 0, byteCount);
                        else if (_writer is LameMP3FileWriter mp3Writer)
                            mp3Writer.Write(_pcmWriteBuffer, 0, byteCount);
                    }
                }
                catch (Exception ex)
                {
                    // Disk full / file locked: keep the show running, just log it
                    System.Diagnostics.Debug.WriteLine($"Recording write error: {ex.Message}");
                }

                // Throttle UI duration updates (was firing ~25x/second from the audio thread)
                var now = DateTime.UtcNow;
                if (_currentSession.StartedAt.HasValue && (now - _lastDurationEvent).TotalMilliseconds >= 250)
                {
                    _lastDurationEvent = now;
                    durationToReport = DateTime.Now - _currentSession.StartedAt.Value;
                }
            }

            if (durationToReport.HasValue)
                RecordingDurationChanged?.Invoke(this, durationToReport.Value);
        }

        public void Dispose()
        {
            try
            {
                lock (_lockObject)
                {
                    StopCore();
                }
            }
            catch (Exception ex)
            {
                FCZBroadcaster.Services.Diagnostics.AppLog.Error("Recording", $"Error stopping recording: {ex.Message}");
            }
        }
    }
}
