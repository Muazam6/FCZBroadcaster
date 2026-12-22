using System;

namespace FCZBroadcaster.Helpers
{
    public static class AudioHelpers
    {
        /// <summary>
        /// Convert linear amplitude to decibels
        /// </summary>
        public static float LinearToDb(float linear)
        {
            if (linear <= 0)
                return -100f;
            return 20f * (float)Math.Log10(linear);
        }

        /// <summary>
        /// Convert decibels to linear amplitude
        /// </summary>
        public static float DbToLinear(float db)
        {
            return (float)Math.Pow(10, db / 20.0);
        }

        /// <summary>
        /// Clamp a value between min and max
        /// </summary>
        public static float Clamp(float value, float min, float max)
        {
            if (value < min) return min;
            if (value > max) return max;
            return value;
        }

        /// <summary>
        /// Convert samples from float to 16-bit PCM
        /// </summary>
        public static byte[] FloatToPcm16(float[] samples)
        {
            byte[] buffer = new byte[samples.Length * 2];
            for (int i = 0; i < samples.Length; i++)
            {
                short sample = (short)(Clamp(samples[i], -1.0f, 1.0f) * 32767f);
                buffer[i * 2] = (byte)(sample & 0xFF);
                buffer[i * 2 + 1] = (byte)((sample >> 8) & 0xFF);
            }
            return buffer;
        }

        /// <summary>
        /// Convert 16-bit PCM to float samples
        /// </summary>
        public static float[] Pcm16ToFloat(byte[] buffer, int length)
        {
            float[] samples = new float[length / 2];
            for (int i = 0; i < samples.Length; i++)
            {
                short sample = (short)((buffer[i * 2 + 1] << 8) | buffer[i * 2]);
                samples[i] = sample / 32768f;
            }
            return samples;
        }

        /// <summary>
        /// Calculate RMS (Root Mean Square) of audio samples
        /// </summary>
        public static float CalculateRms(float[] samples)
        {
            float sum = 0;
            foreach (var sample in samples)
            {
                sum += sample * sample;
            }
            return (float)Math.Sqrt(sum / samples.Length);
        }

        /// <summary>
        /// Calculate peak level of audio samples
        /// </summary>
        public static float CalculatePeak(float[] samples)
        {
            float peak = 0;
            foreach (var sample in samples)
            {
                float abs = Math.Abs(sample);
                if (abs > peak)
                    peak = abs;
            }
            return peak;
        }
    }
}

