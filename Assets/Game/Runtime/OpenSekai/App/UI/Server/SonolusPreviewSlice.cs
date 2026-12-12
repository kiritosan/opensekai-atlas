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

        /// <summary>A chunk that adds less than this to what can be played ends the download: more of them would only cost requests.</summary>
        internal const float MIN_ADDED_SECONDS = 0.01f;

        /// <summary>
        /// After a chunk that adds less than this, the rest comes in one request: chunks would follow each other several
        /// times a second. A 320 kbps MP3 gets 1.6 s from each.
        /// </summary>
        internal const float MIN_CHUNK_SECONDS = 1f;

        private static readonly int[] _rates = { 44100, 48000, 32000 };
        private static readonly int[] _mpeg1Layer3 = { 0, 32, 40, 48, 56, 64, 80, 96, 112, 128, 160, 192, 224, 256, 320 };
        private static readonly int[] _mpeg1Layer2 = { 0, 32, 48, 56, 64, 80, 96, 112, 128, 160, 192, 224, 256, 320, 384 };
        private static readonly int[] _mpeg2 = { 0, 8, 16, 24, 32, 40, 48, 56, 64, 80, 96, 112, 128, 144, 160 };

        /// <summary>Whether, at <paramref name="position"/> seconds into what came in, the next chunk is due.</summary>
        internal static bool NeedsNext(float position, float available) => position >= available - NEXT_LEAD_SECONDS;

        /// <summary>
        /// Whether the first <paramref name="length"/> bytes of a clip end within the tags ahead of its audio, as with a
        /// large cover: they cannot be played, and say nothing against the rest. An MP3 has them in its ID3v2 tag, an OGG
        /// in header pages, whose granule position is 0 (or -1 where no packet ends).
        /// </summary>
        internal static bool IsOnlyTags(byte[] bytes, int length, string extension)
        {
            if (extension == ".mp3")
            {
                return Id3Length(bytes, length) >= length;
            }

            if (extension != ".ogg")
            {
                return false;
            }

            int at = 0;
            while (at + 27 <= length)
            {
                if (bytes[at] != 'O' || bytes[at + 1] != 'g' || bytes[at + 2] != 'g' || bytes[at + 3] != 'S')
                {
                    return false;
                }

                long granule = BitConverter.ToInt64(bytes, at + 6);
                int segments = bytes[at + 26];
                int end = at + 27 + segments;
                for (int i = at + 27; i < at + 27 + segments && i < length; i++)
                {
                    end += bytes[i];
                }

                if (granule > 0 && end <= length)
                {
                    return false;
                }

                at = end;
            }

            return true;
        }

        /// <summary>The length of the ID3v2 tag at the start of an MP3; 0 when there is none.</summary>
        private static int Id3Length(byte[] bytes, int length)
        {
            if (length < 10 || bytes[0] != 'I' || bytes[1] != 'D' || bytes[2] != '3')
            {
                return 0;
            }

            int tag = 10 + ((bytes[6] & 0x7f) << 21 | (bytes[7] & 0x7f) << 14 | (bytes[8] & 0x7f) << 7 | (bytes[9] & 0x7f));
            return (bytes[5] & 0x10) != 0 ? tag + 10 : tag;
        }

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

            int at = Id3Length(bytes, length);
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
