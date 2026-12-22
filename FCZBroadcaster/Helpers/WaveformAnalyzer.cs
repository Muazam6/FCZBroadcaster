using System;
using System.Threading;
using System.Threading.Tasks;
using NAudio.Wave;

namespace FCZBroadcaster.Helpers
{
    public static class WaveformAnalyzer
    {
        public static Task<float[]> AnalyzeAsync(string filePath, int barCount = 160, CancellationToken cancellationToken = default)
        {
            return Task.Run(() => Analyze(filePath, barCount, cancellationToken), cancellationToken);
        }

        private static float[] Analyze(string filePath, int barCount, CancellationToken cancellationToken)
        {
            var peaks = new float[Math.Max(8, barCount)];
            try
            {
                using var reader = new AudioFileReader(filePath);
                int channels = Math.Max(1, reader.WaveFormat.Channels);
                long totalFrames = Math.Max(1, reader.Length / Math.Max(1, reader.WaveFormat.BlockAlign));

                var buffer = new float[8192 * channels];
                long frameIndex = 0;
                bool[] touched = new bool[peaks.Length];

                int samplesRead;
                while ((samplesRead = reader.Read(buffer, 0, buffer.Length)) > 0)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    int frames = samplesRead / channels;
                    for (int f = 0; f < frames; f++)
                    {
                        float framePeak = 0f;
                        int baseIndex = f * channels;
                        for (int c = 0; c < channels; c++)
                        {
                            float abs = Math.Abs(buffer[baseIndex + c]);
                            if (abs > framePeak) framePeak = abs;
                        }

                        int bar = (int)Math.Min(peaks.Length - 1, (frameIndex * peaks.Length) / totalFrames);
                        if (framePeak > peaks[bar])
                            peaks[bar] = framePeak;
                        touched[bar] = true;
                        frameIndex++;
                    }
                }

                for (int i = 0; i < peaks.Length; i++)
                {
                    if (touched[i]) continue;
                    float left = i > 0 ? peaks[i - 1] : 0f;
                    float right = i + 1 < peaks.Length ? peaks[i + 1] : left;
                    peaks[i] = Math.Max(left, right) * 0.5f;
                }

                float max = 0.0001f;
                for (int i = 0; i < peaks.Length; i++)
                    if (peaks[i] > max) max = peaks[i];

                for (int i = 0; i < peaks.Length; i++)
                    peaks[i] = Math.Clamp(peaks[i] / max, 0.08f, 1f);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch
            {
                for (int i = 0; i < peaks.Length; i++)
                    peaks[i] = 0.2f;
            }

            return peaks;
        }
    }
}
