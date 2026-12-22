using System;

namespace FCZBroadcaster.Helpers
{
    /// <summary>
    /// Small real-time DSP utilities shared by the mixer, decks, encoder and recorder.
    /// All buffers are interleaved stereo float unless stated otherwise.
    /// </summary>
    public static class AudioDsp
    {
        /// <summary>
        /// Applies a gain that moves linearly from <paramref name="from"/> to <paramref name="to"/>
        /// across the block (per stereo frame), so fader moves, mutes and ducking never "zipper" or click.
        /// Returns the gain reached at the end of the block.
        /// </summary>
        public static float ApplyGainRamp(float[] buffer, int offset, int count, float from, float to)
        {
            if (count <= 0) return to;

            if (Math.Abs(from - to) < 1e-5f)
            {
                if (Math.Abs(to - 1f) < 1e-5f) return to;
                int end = offset + count;
                for (int i = offset; i < end; i++) buffer[i] *= to;
                return to;
            }

            int frames = count / 2;
            if (frames <= 0)
            {
                for (int i = offset; i < offset + count; i++) buffer[i] *= to;
                return to;
            }

            float step = (to - from) / frames;
            float g = from;
            int idx = offset;
            for (int f = 0; f < frames; f++)
            {
                g += step;
                buffer[idx] *= g;
                buffer[idx + 1] *= g;
                idx += 2;
            }
            // odd tail sample (should not happen with stereo, but be safe)
            if ((count & 1) == 1) buffer[offset + count - 1] *= to;
            return to;
        }

        /// <summary>
        /// Converts float samples to 16-bit little-endian PCM with TPDF dither and clamping.
        /// Dither removes the gritty truncation distortion on quiet passages and fades.
        /// </summary>
        public static void FloatToPcm16Dithered(float[] source, int count, byte[] destination, ref uint rngState)
        {
            const float scale = 32767f;
            const float lsb = 1f / 32768f;
            uint s = rngState == 0 ? 0x9E3779B9u : rngState;

            for (int n = 0; n < count; n++)
            {
                // two uniform randoms -> triangular PDF in (-1, 1) LSB
                s ^= s << 13; s ^= s >> 17; s ^= s << 5;
                float r1 = (s & 0xFFFFFF) / 16777216f;
                s ^= s << 13; s ^= s >> 17; s ^= s << 5;
                float r2 = (s & 0xFFFFFF) / 16777216f;

                float x = source[n];
                if (float.IsNaN(x)) x = 0f;
                x += (r1 - r2) * lsb;

                float scaled = x * scale;
                int v = (int)MathF.Round(scaled);
                if (v > 32767) v = 32767;
                else if (v < -32768) v = -32768;

                destination[n * 2] = (byte)(v & 0xFF);
                destination[n * 2 + 1] = (byte)((v >> 8) & 0xFF);
            }

            rngState = s;
        }

        /// <summary>Clamps every sample to [-1, 1] and replaces NaN/Infinity with silence.</summary>
        public static void Sanitize(float[] buffer, int count)
        {
            for (int i = 0; i < count; i++)
            {
                float x = buffer[i];
                if (float.IsNaN(x) || float.IsInfinity(x)) buffer[i] = 0f;
                else if (x > 1f) buffer[i] = 1f;
                else if (x < -1f) buffer[i] = -1f;
            }
        }
    }
}
