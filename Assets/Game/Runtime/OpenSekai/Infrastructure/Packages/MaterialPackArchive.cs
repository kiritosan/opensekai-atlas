using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using OpenSekai.MaterialPacks;

namespace OpenSekai.Infrastructure.Packages
{
    internal static class MaterialPackArchive
    {
        // Archive limits apply before decoding. Each selected category also has a decoded budget.
        internal const int MAX_FILE_BYTES = 8 * 1024 * 1024;
        private const int MAX_ARCHIVE_BYTES = 32 * 1024 * 1024;
        internal const long MAX_ZIP_BYTES = MAX_ARCHIVE_BYTES + 1024 * 1024;
        private static readonly UTF8Encoding _utf8 = new(false, true);

        internal static InstalledMaterialPack Unpack(string zipPath, string stage, long? available, CancellationToken token)
        {
            using var file = File.OpenRead(zipPath);
            if (file.Length > MAX_ZIP_BYTES) throw new InvalidDataException("资源包 ZIP 过大。");
            CheckDirectory(file);
            file.Position = 0;
            using var zip = new ZipArchive(file, ZipArchiveMode.Read);
            if (zip.Entries.Count > MAX_ENTRIES) throw new InvalidDataException("资源包最多支持 256 项。");
            var files = new SortedSet<string>(StringComparer.Ordinal);
            var paths = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var entries = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            long total = 0;
            foreach (var entry in zip.Entries)
            {
                token.ThrowIfCancellationRequested();
                string name = entry.FullName;
                bool directory = name.EndsWith("/", StringComparison.Ordinal);
                if (directory) name = name.Substring(0, name.Length - 1);
                MaterialPackManifest.CheckPath(name);
                if (!entries.Add(name)) throw new InvalidDataException("重复 ZIP 路径 " + name);
                string prefix = "";
                foreach (string part in name.Split('/'))
                {
                    prefix = prefix.Length == 0 ? part : prefix + "/" + part;
                    if (paths.TryGetValue(prefix, out string previous) && prefix != previous)
                        throw new InvalidDataException("ZIP 路径大小写冲突 " + prefix);
                    paths[prefix] = prefix;
                }
                total += entry.Length;
                if (entry.Length > MAX_FILE_BYTES || total > MAX_ARCHIVE_BYTES || directory && entry.Length != 0
                    || name == "pack.json" && entry.Length > 256 * 1024)
                    throw new InvalidDataException("资源包文件超过大小限制 " + name);
                if (!directory) files.Add(name);
            }
            if (!files.Contains("pack.json")) throw new InvalidDataException("资源包根目录缺少 pack.json。");
            SafeZipExtractor.Extract(zip, stage, _ => token.ThrowIfCancellationRequested(), available);
            return Inspect(stage, files, token);
        }

        internal const int MAX_ENTRIES = 256;
        // 256 headers with long names and extra fields still fit; ZipArchive reads it all into memory.
        internal const long MAX_DIRECTORY_BYTES = 1024 * 1024;

        /// <summary>
        /// Reads the entry count and central directory size from the end record (and its ZIP64 form)
        /// before ZipArchive builds an entry object for every header (R-C-g4).
        /// </summary>
        internal static void CheckDirectory(Stream file)
        {
            const int END_SIZE = 22;
            int tail = (int)Math.Min(file.Length, END_SIZE + ushort.MaxValue);
            if (tail < END_SIZE) throw new InvalidDataException("资源包不是有效的 ZIP。");
            var buffer = new byte[tail];
            file.Position = file.Length - tail;
            ReadExactly(file, buffer, 0, tail);
            int end = -1;
            for (int i = tail - END_SIZE; i >= 0; i--)
                if (Read32(buffer, i) == 0x06054b50u) { end = i; break; }
            if (end < 0) throw new InvalidDataException("资源包不是有效的 ZIP。");
            ulong count = Read16(buffer, end + 10);
            ulong size = Read32(buffer, end + 12);
            if (count == ushort.MaxValue || size == uint.MaxValue)
            {
                // A ZIP64 locator sits right before the end record and points at the ZIP64 end record.
                if (end < 20 || Read32(buffer, end - 20) != 0x07064b50u) throw new InvalidDataException("资源包不是有效的 ZIP。");
                ulong at = Read64(buffer, end - 20 + 8);
                if (at > (ulong)file.Length - 56) throw new InvalidDataException("资源包不是有效的 ZIP。");
                var record = new byte[56];
                file.Position = (long)at;
                ReadExactly(file, record, 0, record.Length);
                if (Read32(record, 0) != 0x06064b50u) throw new InvalidDataException("资源包不是有效的 ZIP。");
                count = Read64(record, 32);
                size = Read64(record, 40);
            }
            if (count > MAX_ENTRIES) throw new InvalidDataException("资源包最多支持 256 项。");
            if (size > MAX_DIRECTORY_BYTES) throw new InvalidDataException("资源包的 ZIP 目录过大。");
        }

        private static void ReadExactly(Stream stream, byte[] buffer, int offset, int count)
        {
            while (count > 0)
            {
                int read = stream.Read(buffer, offset, count);
                if (read <= 0) throw new InvalidDataException("资源包不是有效的 ZIP。");
                offset += read;
                count -= read;
            }
        }

        private static ulong Read16(byte[] b, int i) => (ulong)(b[i] | b[i + 1] << 8);
        private static uint Read32(byte[] b, int i) => (uint)(b[i] | b[i + 1] << 8 | b[i + 2] << 16 | b[i + 3] << 24);
        private static ulong Read64(byte[] b, int i) => Read32(b, i) | (ulong)Read32(b, i + 4) << 32;

        /// <summary>
        /// Re-reads an installed revision's own files and manifest, for an index written before
        /// the manifest's extensions were read. Null when the files no longer match the digest.
        /// </summary>
        internal static InstalledMaterialPack Reinspect(string versionRoot, string expectedDigest, CancellationToken token)
        {
            var root = Path.GetFullPath(versionRoot).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var files = new SortedSet<string>(StringComparer.Ordinal);
            foreach (string path in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
            {
                token.ThrowIfCancellationRequested();
                string full = Path.GetFullPath(path);
                if (!full.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.Ordinal)) return null;
                if (new FileInfo(full).Length > MAX_FILE_BYTES) return null;
                files.Add(full.Substring(root.Length + 1).Replace('\\', '/'));
            }
            if (!files.Contains("pack.json")) return null;
            var pack = Inspect(root, files, token);
            return pack.Digest == expectedDigest ? pack : null;
        }

        /// <summary>Reads a file of an installed revision and checks it still has the hash the index recorded.</summary>
        internal static byte[] ReadVerified(string path, string expectedHash)
        {
            using var stream = File.OpenRead(path);
            if (stream.Length > MAX_FILE_BYTES) throw new InvalidDataException("文件大小已改变。");
            using var reader = new BinaryReader(stream);
            var bytes = reader.ReadBytes((int)stream.Length);
            if (Hex(Hash(bytes)) != expectedHash) throw new InvalidDataException("文件内容与安装修订不符。");
            return bytes;
        }

        private static InstalledMaterialPack Inspect(string stage, SortedSet<string> files, CancellationToken token)
        {
            using var digestBytes = new MemoryStream();
            using var digest = new BinaryWriter(digestBytes, _utf8, true);
            var media = new Dictionary<string, (string hash, MaterialPackWave wave)>(StringComparer.Ordinal);
            var images = new Dictionary<string, (string hash, int width, int height)>(StringComparer.Ordinal);
            foreach (string name in files)
            {
                token.ThrowIfCancellationRequested();
                byte[] bytes = File.ReadAllBytes(Path.Combine(stage, name));
                byte[] hash = Hash(bytes);
                byte[] pathBytes = _utf8.GetBytes(name);
                digest.Write(pathBytes.Length);
                digest.Write(pathBytes);
                digest.Write(hash.Length);
                digest.Write(hash);
                if (name == "pack.json") continue;
                if (name.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
                {
                    var (width, height) = MaterialPackTexture.Dimensions(bytes, name);
                    images.Add(name, (Hex(hash), width, height));
                    continue;
                }
                if (!name.EndsWith(".wav", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("需要 WAV 或 PNG：" + name);
                try { media.Add(name, (Hex(hash), MaterialPackWave.Read(bytes))); }
                catch (InvalidDataException e) { throw new InvalidDataException(name + "：" + e.Message, e); }
            }
            string json = _utf8.GetString(File.ReadAllBytes(Path.Combine(stage, "pack.json"))).TrimStart('\uFEFF');
            return MaterialPackManifest.Parse(json, Hex(Hash(digestBytes.ToArray())), media, images);
        }

        internal static byte[] Hash(byte[] bytes)
        {
            using var sha = SHA256.Create();
            return sha.ComputeHash(bytes);
        }

        internal static string Hex(byte[] hash) => BitConverter.ToString(hash).Replace("-", "").ToLowerInvariant();

    }
}
