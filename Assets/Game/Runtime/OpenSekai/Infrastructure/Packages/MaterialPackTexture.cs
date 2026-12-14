using System.IO;
using OpenSekai.MaterialPacks;
using OpenSekai.Shared.Localization;
using UnityEngine;

namespace OpenSekai.Infrastructure.Packages
{
    internal static class MaterialPackTexture
    {
        internal static (int width, int height) Dimensions(byte[] bytes, string name)
        {
            if (bytes.Length < 45 || Read(0) != unchecked((int)0x89504E47) || Read(4) != 0x0D0A1A0A
                || Read(8) != 13 || Read(12) != 0x49484452 || Read(bytes.Length - 12) != 0
                || Read(bytes.Length - 8) != 0x49454E44 || Read(bytes.Length - 4) != unchecked((int)0xAE426082))
                throw new InvalidDataException(L.T("PNG 文件不完整：{0}", name));
            int width = Read(16), height = Read(20);
            if (width is <= 0 or > MaterialSpriteSlot.MAX_DIMENSION || height is <= 0 or > MaterialSpriteSlot.MAX_DIMENSION)
                throw new InvalidDataException(L.T("PNG 尺寸越界：{0}", name));
            // Budget for a decoded RGBA32 texture, including indexed images with transparency.
            bool supported = bytes[25] switch
            {
                0 or 3 => bytes[24] is 1 or 2 or 4 or 8,
                2 or 4 or 6 => bytes[24] == 8,
                _ => false
            };
            if (!supported) throw new InvalidDataException(L.T("需要每通道最多 8 位的 PNG：{0}", name));
            return (width, height);

            int Read(int i) => bytes[i] << 24 | bytes[i + 1] << 16 | bytes[i + 2] << 8 | bytes[i + 3];
        }

        /// <summary>
        /// Checks a PNG all the way through without Unity, so it can run on a worker thread: every
        /// chunk's CRC, IHDR first and IEND last, a palette before the image data of an indexed image,
        /// and image data that inflates to exactly the rows the header describes, each with a valid
        /// filter. Import used to decode every image at full size on Unity's thread for this (R-C-g1).
        /// </summary>
        internal static void Verify(byte[] bytes, string name)
        {
            var (width, height) = Dimensions(bytes, name);
            int depth = bytes[24], color = bytes[25], interlace = bytes[28];
            if (bytes[26] != 0 || bytes[27] != 0 || interlace > 1) throw new InvalidDataException(L.T("PNG 头无效：{0}", name));
            int channels = color switch { 0 => 1, 2 => 3, 3 => 1, 4 => 2, _ => 4 };
            using var data = new MemoryStream();
            bool palette = false, imageEnded = false, seenData = false;
            int at = 8;
            while (true)
            {
                if (at + 12 > bytes.Length) throw new InvalidDataException(L.T("PNG 文件不完整：{0}", name));
                int length = Read(at);
                if (length < 0 || at + 12L + length > bytes.Length) throw new InvalidDataException(L.T("PNG 文件不完整：{0}", name));
                int type = Read(at + 4);
                if (Crc(bytes, at + 4, length + 4) != (uint)Read(at + 8 + length)) throw new InvalidDataException(L.T("PNG 校验失败：{0}", name));
                bool first = at == 8;
                if (first != (type == 0x49484452)) throw new InvalidDataException(L.T("PNG 头无效：{0}", name));
                if (type == 0x504C5445) palette = true;
                if (type == 0x49444154)
                {
                    if (imageEnded) throw new InvalidDataException(L.T("PNG 图像数据不连续：{0}", name));
                    seenData = true;
                    data.Write(bytes, at + 8, length);
                }
                else if (seenData) imageEnded = true;
                at += 12 + length;
                if (type == 0x49454E44) break;
            }
            if (at != bytes.Length || !seenData || color == 3 && !palette) throw new InvalidDataException(L.T("PNG 结构无效：{0}", name));

            long expected = 0;
            if (interlace == 0) expected = Rows(width, height);
            else
            {
                // Adam7: the seven passes' sub-images, each with its own filtered rows.
                int[] x0 = { 0, 4, 0, 2, 0, 1, 0 }, dx = { 8, 8, 4, 4, 2, 2, 1 };
                int[] y0 = { 0, 0, 4, 0, 2, 0, 1 }, dy = { 8, 8, 8, 4, 4, 2, 2 };
                for (int pass = 0; pass < 7; pass++)
                {
                    int w = (width - x0[pass] + dx[pass] - 1) / dx[pass];
                    int h = (height - y0[pass] + dy[pass] - 1) / dy[pass];
                    if (w > 0 && h > 0) expected += Rows(w, h);
                }
            }

            byte[] stream = data.ToArray();
            if (stream.Length < 2 || (stream[0] & 0x0F) != 8 || (stream[0] << 8 | stream[1]) % 31 != 0 || (stream[1] & 0x20) != 0)
                throw new InvalidDataException(L.T("PNG 压缩数据无效：{0}", name));
            long rowBytes = interlace == 0 ? 1 + ((long)width * channels * depth + 7) / 8 : 0;
            long inflated = 0;
            var buffer = new byte[81920];
            try
            {
                using var inflate = new System.IO.Compression.DeflateStream(new MemoryStream(stream, 2, stream.Length - 2),
                    System.IO.Compression.CompressionMode.Decompress);
                int read;
                while ((read = inflate.Read(buffer, 0, buffer.Length)) > 0)
                {
                    if (rowBytes > 0)
                    {
                        // Each row starts with its filter type, 0 to 4.
                        for (long row = (inflated + rowBytes - 1) / rowBytes * rowBytes; row < inflated + read; row += rowBytes)
                            if (buffer[row - inflated] > 4) throw new InvalidDataException(L.T("PNG 行过滤类型无效：{0}", name));
                    }
                    inflated += read;
                    if (inflated > expected) throw new InvalidDataException(L.T("PNG 图像数据过长：{0}", name));
                }
            }
            catch (InvalidDataException) { throw; }
            catch (System.Exception e) when (e is IOException or System.ArgumentException)
            {
                throw new InvalidDataException(L.T("PNG 压缩数据无效：{0}", name), e);
            }
            if (inflated != expected) throw new InvalidDataException(L.T("PNG 图像数据不完整：{0}", name));

            long Rows(int w, int h) => (long)h * (1 + ((long)w * channels * depth + 7) / 8);
            int Read(int i) => bytes[i] << 24 | bytes[i + 1] << 16 | bytes[i + 2] << 8 | bytes[i + 3];
        }

        private static uint[] _crcTable;

        private static uint Crc(byte[] bytes, int offset, int count)
        {
            uint[] table = _crcTable;
            if (table == null)
            {
                table = new uint[256];
                for (uint n = 0; n < 256; n++)
                {
                    uint c = n;
                    for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
                    table[n] = c;
                }
                _crcTable = table;
            }
            uint crc = 0xFFFFFFFFu;
            for (int i = offset; i < offset + count; i++) crc = table[(crc ^ bytes[i]) & 0xFF] ^ (crc >> 8);
            return crc ^ 0xFFFFFFFFu;
        }

        internal static Texture2D Decode(byte[] bytes, string name)
        {
            var size = Dimensions(bytes, name);
            var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false) { name = name, wrapMode = TextureWrapMode.Clamp };
            try
            {
                if (!texture.LoadImage(bytes, true) || texture.width != size.width || texture.height != size.height)
                    throw new InvalidDataException(L.T("无法解码 PNG：{0}", name));
                return texture;
            }
            catch
            {
                Release(texture);
                throw;
            }
        }

        internal static void Release(Texture2D texture)
        {
            if (Application.isPlaying) Object.Destroy(texture);
            else Object.DestroyImmediate(texture);
        }
    }
}
