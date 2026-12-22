using System;
using System.IO;
using System.Runtime.InteropServices;
using FCZBroadcaster.Models;
using NAudio.Lame;
using NAudio.Wave;

namespace FCZBroadcaster.Services.EncodingService
{
    /// <summary>
    /// Live MP3 encoder for the stream. Feeds 32-bit float straight into LAME (no 16-bit truncation),
    /// constant bitrate joint-stereo, no Xing/VBR header (it would be garbage at the start of a live stream).
    /// </summary>
    public class EncodingService : IEncodingService, IDisposable
    {
        private static readonly int[] ValidMp3Bitrates = { 32, 40, 48, 56, 64, 80, 96, 112, 128, 160, 192, 224, 256, 320 };

        private readonly object _sync = new();
        private AudioFormat _format;
        private int _bitrate;
        private int _sampleRate;
        private int _channels;
        private LameMP3FileWriter? _mp3Writer;
        private EventStream? _eventStream;
        private float[] _scratch = Array.Empty<float>();

        public event EventHandler<byte[]>? EncodedDataAvailable;

        public int CurrentBitrate { get { lock (_sync) return _mp3Writer != null ? _bitrate : 0; } }
        public int CurrentSampleRate { get { lock (_sync) return _mp3Writer != null ? _sampleRate : 0; } }

        public void Initialize(AudioFormat format, int bitrate, int sampleRate, int channels)
        {
            lock (_sync)
            {
                DisposeEncoders();

                _format = format;
                _bitrate = SnapBitrate(bitrate);
                _sampleRate = sampleRate > 0 ? sampleRate : 44100;
                _channels = channels is 1 or 2 ? channels : 2;

                if (_format != AudioFormat.MP3)
                    return;

                _eventStream = new EventStream();
                _eventStream.DataWritten += OnEncodedFrameWritten;

                var config = new LameConfig
                {
                    BitRate = _bitrate,
                    VBR = VBRMode.Off,
                    Mode = _channels == 1 ? MPEGMode.Mono : MPEGMode.JointStereo,
                    WriteVBRTag = false,
                    Original = true,
                };

                try
                {
                    // Float input: the mix stays at full resolution all the way into the encoder
                    var floatFormat = WaveFormat.CreateIeeeFloatWaveFormat(_sampleRate, _channels);
                    _mp3Writer = new LameMP3FileWriter(_eventStream, floatFormat, config);
                }
                catch (Exception ex)
                {
                    FCZBroadcaster.Services.Diagnostics.AppLog.Warn("Encoder", $"32-bit float input not accepted by LAME ({ex.Message}); using 16-bit dithered input");
                    _usePcm16 = true;
                    var pcmFormat = new WaveFormat(_sampleRate, 16, _channels);
                    _mp3Writer = new LameMP3FileWriter(_eventStream, pcmFormat, config);
                    return;
                }
                _usePcm16 = false;
            }
        }

        private bool _usePcm16;
        private DateTime _lastErrorLog = DateTime.MinValue;
        private byte[] _pcmBuffer = Array.Empty<byte>();
        private uint _ditherState = 0x1234567u;

        private void OnEncodedFrameWritten(object? sender, byte[] data) =>
            EncodedDataAvailable?.Invoke(this, data);

        public void EncodeAudio(float[] audioData) => EncodeAudio(audioData, audioData?.Length ?? 0);

        public void EncodeAudio(float[] audioData, int count)
        {
            if (audioData == null || count <= 0) return;
            count = Math.Min(count, audioData.Length);

            lock (_sync)
            {
                if (_format != AudioFormat.MP3 || _mp3Writer == null) return;

                if (_scratch.Length < count)
                    _scratch = new float[count];
                Array.Copy(audioData, _scratch, count);
                Helpers.AudioDsp.Sanitize(_scratch, count);

                try
                {
                    if (_usePcm16)
                    {
                        int bytes = count * 2;
                        if (_pcmBuffer.Length < bytes) _pcmBuffer = new byte[bytes];
                        Helpers.AudioDsp.FloatToPcm16Dithered(_scratch, count, _pcmBuffer, ref _ditherState);
                        _mp3Writer.Write(_pcmBuffer, 0, bytes);
                    }
                    else
                    {
                        var byteSpan = MemoryMarshal.AsBytes(_scratch.AsSpan(0, count));
                        _mp3Writer.Write(byteSpan);
                    }
                }
                catch (Exception ex)
                {
                    if ((DateTime.UtcNow - _lastErrorLog).TotalSeconds > 10) { _lastErrorLog = DateTime.UtcNow; FCZBroadcaster.Services.Diagnostics.AppLog.Error("Encoder", $"MP3 encode error: {ex.Message}"); }
                }
            }
        }

        public byte[] GetEncodedData() => Array.Empty<byte>();

        public void Flush()
        {
            lock (_sync)
            {
                try { _mp3Writer?.Flush(); } catch { }
            }
        }

        private static int SnapBitrate(int kbps)
        {
            if (kbps <= 0) return 128;
            int best = ValidMp3Bitrates[0];
            foreach (var b in ValidMp3Bitrates)
                if (Math.Abs(b - kbps) < Math.Abs(best - kbps)) best = b;
            return best;
        }

        private void DisposeEncoders()
        {
            try { _mp3Writer?.Dispose(); } catch { }
            _mp3Writer = null;
            if (_eventStream != null)
            {
                try { _eventStream.DataWritten -= OnEncodedFrameWritten; } catch { }
                try { _eventStream.Dispose(); } catch { }
                _eventStream = null;
            }
        }

        public void Dispose()
        {
            lock (_sync)
            {
                DisposeEncoders();
                _scratch = Array.Empty<float>();
                _pcmBuffer = Array.Empty<byte>();
            }
        }

        /// <summary>
        /// LAME writes here. Copies into a tightly sized array once per frame
        /// (required because the send queue retains the buffer asynchronously).
        /// </summary>
        private sealed class EventStream : Stream
        {
            public event EventHandler<byte[]>? DataWritten;

            public override bool CanRead => false;
            public override bool CanSeek => false;
            public override bool CanWrite => true;
            public override long Length => 0;
            public override long Position { get; set; }

            public override void Flush() { }

            public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

            public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

            public override void SetLength(long value) => throw new NotSupportedException();

            public override void Write(byte[] buffer, int offset, int count)
            {
                if (count <= 0) return;
                byte[] data = new byte[count];
                Buffer.BlockCopy(buffer, offset, data, 0, count);
                DataWritten?.Invoke(this, data);
            }

            public override void Write(ReadOnlySpan<byte> buffer)
            {
                if (buffer.Length <= 0) return;
                DataWritten?.Invoke(this, buffer.ToArray());
            }
        }
    }
}
