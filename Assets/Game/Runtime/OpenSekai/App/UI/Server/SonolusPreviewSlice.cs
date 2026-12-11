using System;
using UnityEngine;

namespace OpenSekai.App.UI
{
    /// <summary>
    /// How a preview is downloaded in chunks of <see cref="CHUNK_BYTES"/>: the first starts playing, and each next one
    /// is asked for only when what came in is about to run out. Most players listen for a second or two, so most
    /// visits cost one small request instead of the whole clip, and a long clip costs only what was listened to.
    /// </summary>
    internal static class SonolusPreviewSlice
    {
        /// <summary>Each request: 1.6 s of a 320 kbps MP3, 4 s of a 128 kbps one.</summary>
        internal const int CHUNK_BYTES = 64 * 1024;

        /// <summary>A first part shorter than this is not played on its own: the whole clip is downloaded first.</summary>
        internal const float MIN_PLAYED_SECONDS = 0.5f;

        /// <summary>
        /// The next chunk is asked for this long before what came in runs out: on a phone a chunk took about 0.1 s to
        /// come in, and the change of clip is scheduled 0.15 s ahead.
        /// </summary>
        internal const float NEXT_LEAD_SECONDS = 0.5f;

        private static readonly int[] _rates = { 44100, 48000, 32000 };
        private static readonly int[] _mpeg1Layer3 = { 0, 32, 40, 48, 56, 64, 80, 96, 112, 128, 160, 192, 224, 256, 320 };
        private static readonly int[] _mpeg1Layer2 = { 0, 32, 48, 56, 64, 80, 96, 112, 128, 160, 192, 224, 256, 320, 384 };
        private static readonly int[] _mpeg2 = { 0, 8, 16, 24, 32, 40, 48, 56, 64, 80, 96, 112, 128, 144, 160 };

        /// <summary>Whether, at <paramref name="position"/> seconds into what came in, the next chunk is due.</summary>
        internal static bool NeedsNext(float position, float available) => position >= available - NEXT_LEAD_SECONDS;

        /// <summary>
        /// Seconds of audio in the whole MPEG audio frames at the start of <paramref name="bytes"/>, after any ID3v2
        /// tag; -1 when there are none or the frames are of a kind not counted here (layer I, free format). The
        /// decoder's own length cannot stand in for this: a VBR file's Xing header gives the whole file's length even
        /// when only its first part is there.
        /// </summary>
        internal static float Mp3Seconds(byte[] bytes) => Mp3Seconds(bytes, bytes?.Length ?? 0);

        /// <summary>As <see cref="Mp3Seconds(byte[])"/>, over the first <paramref name="length"/> bytes.</summary>
        internal static float Mp3Seconds(byte[] bytes, int length)
        {
            if (bytes == null)
            {
                return -1f;
            }

            length = Math.Min(length, bytes.Length);

            int at = 0;
            if (length >= 10 && bytes[0] == 'I' && bytes[1] == 'D' && bytes[2] == '3')
            {
                at = 10 + ((bytes[6] & 0x7f) << 21 | (bytes[7] & 0x7f) << 14 | (bytes[8] & 0x7f) << 7 | (bytes[9] & 0x7f));
                if ((bytes[5] & 0x10) != 0)
                {
                    at += 10;
                }
            }

            long samples = 0;
            int rate = 0;
            while (at + 4 <= length && bytes[at] == 0xFF && (bytes[at + 1] & 0xE0) == 0xE0)
            {
                int version = (bytes[at + 1] >> 3) & 3;
                int layer = (bytes[at + 1] >> 1) & 3;
                int bitrateIndex = bytes[at + 2] >> 4;
                int rateIndex = (bytes[at + 2] >> 2) & 3;
                int padding = (bytes[at + 2] >> 1) & 1;
                // Version 1 is reserved; layer 3 is layer I, 0 reserved; bitrate 0 is free format, 15 invalid.
                if (version == 1 || layer == 0 || layer == 3 || bitrateIndex == 0 || bitrateIndex == 15 || rateIndex == 3)
                {
                    break;
                }

                bool mpeg1 = version == 3;
                bool layer3 = layer == 1;
                int frameRate = _rates[rateIndex] >> (mpeg1 ? 0 : version == 2 ? 1 : 2);
                if (rate != 0 && frameRate != rate)
                {
                    break;
                }

                int kbps = mpeg1 ? (layer3 ? _mpeg1Layer3[bitrateIndex] : _mpeg1Layer2[bitrateIndex]) : _mpeg2[bitrateIndex];
                int frameSamples = layer3 && !mpeg1 ? 576 : 1152;
                int frameLength = frameSamples / 8 * kbps * 1000 / frameRate + padding;
                if (at + frameLength > length)
                {
                    break;
                }

                rate = frameRate;
                samples += frameSamples;
                at += frameLength;
            }

            return rate == 0 ? -1f : (float)samples / rate;
        }
    }
}
