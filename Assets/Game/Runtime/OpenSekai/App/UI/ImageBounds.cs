namespace OpenSekai.App.UI
{
    /// <summary>
    /// An image's size read from its header, so that one too large to decode is refused before any pixel is
    /// allocated (P2-13). A cover is a few hundred to about 1,000 pixels a side; a server could otherwise send a
    /// small file that decodes to gigabytes.
    /// </summary>
    internal static class ImageBounds
    {
        /// <summary>The longest side decoded.</summary>
        internal const int MAX_SIDE = 4096;

        /// <summary>The most pixels decoded: 32 MB as RGBA.</summary>
        internal const long MAX_PIXELS = 8L * 1024 * 1024;

        internal static bool Fits(long width, long height) =>
            width > 0 && height > 0 && width <= MAX_SIDE && height <= MAX_SIDE && width * height <= MAX_PIXELS;

        /// <summary>Whether <paramref name="bytes"/> is a PNG or JPEG whose header names a size that <see cref="Fits"/>.</summary>
        internal static bool HeaderFits(byte[] bytes) => TryReadSize(bytes, out int width, out int height) && Fits(width, height);

        /// <summary>
        /// Whether <paramref name="bytes"/> has a PNG or JPEG header naming a size that does not <see cref="Fits"/>.
        /// A header this cannot read is not refused here; the decoder decides.
        /// </summary>
        internal static bool HeaderTooLarge(byte[] bytes) => TryReadSize(bytes, out int width, out int height) && !Fits(width, height);

        /// <summary>The size a PNG's IHDR or a JPEG's first SOF names; false for anything else or a cut-off header.</summary>
        internal static bool TryReadSize(byte[] bytes, out int width, out int height)
        {
            width = height = 0;
            if (bytes == null) return false;
            if (bytes.Length >= 24 && bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47
                && bytes[12] == (byte)'I' && bytes[13] == (byte)'H' && bytes[14] == (byte)'D' && bytes[15] == (byte)'R')
            {
                long w = BigEndian32(bytes, 16);
                long h = BigEndian32(bytes, 20);
                if (w > int.MaxValue || h > int.MaxValue) return false;
                width = (int)w;
                height = (int)h;
                return true;
            }

            if (bytes.Length < 4 || bytes[0] != 0xFF || bytes[1] != 0xD8) return false;
            int at = 2;
            while (at + 4 <= bytes.Length)
            {
                if (bytes[at] != 0xFF) return false;
                byte marker = bytes[at + 1];
                if (marker == 0xFF)
                {
                    at++;
                    continue;
                }

                // Markers without a length: restart markers, TEM, start and end of image.
                if (marker == 0x01 || (marker >= 0xD0 && marker <= 0xD9))
                {
                    at += 2;
                    continue;
                }

                int length = bytes[at + 2] << 8 | bytes[at + 3];
                if (length < 2) return false;
                // Every SOF but DHT (C4), JPG (C8) and DAC (CC).
                if (marker >= 0xC0 && marker <= 0xCF && marker != 0xC4 && marker != 0xC8 && marker != 0xCC)
                {
                    if (at + 9 > bytes.Length) return false;
                    height = bytes[at + 5] << 8 | bytes[at + 6];
                    width = bytes[at + 7] << 8 | bytes[at + 8];
                    return true;
                }

                if (marker == 0xDA) return false;
                at += 2 + length;
            }

            return false;
        }

        private static long BigEndian32(byte[] bytes, int at) =>
            (long)bytes[at] << 24 | (long)bytes[at + 1] << 16 | (long)bytes[at + 2] << 8 | bytes[at + 3];
    }
}
