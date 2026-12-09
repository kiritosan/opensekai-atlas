using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using NUnit.Framework;
using OpenSekai.EditorTools;

namespace OpenSekai.Tests.EditMode.Structure
{
    public sealed class ApkJarSignatureOrderTests
    {
        private const uint LOCAL_HEADER_SIGNATURE = 0x04034b50;
        private const uint CENTRAL_HEADER_SIGNATURE = 0x02014b50;
        private const uint END_OF_CENTRAL_DIRECTORY_SIGNATURE = 0x06054b50;
        private const int STORED = 0;
        private const int PAGE_SIZE = 16 * 1024;

        // The order the Android Gradle plugin writes: signature entries last.
        private static readonly string[] _gradleOrder =
        {
            "META-INF/com/android/build/gradle/app-metadata.properties",
            "classes.dex",
            "lib/arm64-v8a/libmain.so",
            "resources.arsc",
            "assets/bin/Data/data.unity3d",
            "META-INF/CERT.SF",
            "META-INF/CERT.RSA",
            "META-INF/MANIFEST.MF",
        };

        private string _directory;

        [SetUp]
        public void SetUp()
        {
            _directory = Path.Combine(Path.GetTempPath(), "apk-order-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_directory);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(_directory))
            {
                Directory.Delete(_directory, true);
            }
        }

        [Test]
        public void TheManifestAndSignatureFilesMoveToTheFront()
        {
            string source = WriteArchive("gradle.apk", _gradleOrder, stream => stream);
            string moved = Path.Combine(_directory, "moved.apk");

            Assert.That(ApkJarSignatureOrder.SignatureEntriesFirst(source), Is.False);
            ApkJarSignatureOrder.MoveSignatureEntriesFirst(source, moved);

            Assert.That(ApkJarSignatureOrder.ReadEntryNames(moved), Is.EqualTo(new[]
            {
                "META-INF/MANIFEST.MF",
                "META-INF/CERT.SF",
                "META-INF/CERT.RSA",
                "META-INF/com/android/build/gradle/app-metadata.properties",
                "classes.dex",
                "lib/arm64-v8a/libmain.so",
                "resources.arsc",
                "assets/bin/Data/data.unity3d",
            }));
            Assert.That(ApkJarSignatureOrder.SignatureEntriesFirst(moved), Is.True);
        }

        [Test]
        public void EveryEntryKeepsItsContentAndCompression()
        {
            string source = WriteArchive("gradle.apk", _gradleOrder, stream => stream);
            string moved = Path.Combine(_directory, "moved.apk");

            ApkJarSignatureOrder.MoveSignatureEntriesFirst(source, moved);

            Dictionary<string, (byte[] Content, long Compressed)> before = ReadAll(source);
            Dictionary<string, (byte[] Content, long Compressed)> after = ReadAll(moved);
            Assert.That(after.Keys, Is.EquivalentTo(before.Keys));
            foreach (string name in before.Keys)
            {
                Assert.That(after[name].Content, Is.EqualTo(before[name].Content), name);
                Assert.That(after[name].Compressed, Is.EqualTo(before[name].Compressed), name);
            }
        }

        [Test]
        public void EntriesWrittenWithDataDescriptorsAreCopiedWhole()
        {
            // A non-seekable target makes the zip writer follow each entry with a data descriptor.
            string source = WriteArchive("streamed.apk", _gradleOrder, stream => new ForwardOnlyStream(stream));
            string moved = Path.Combine(_directory, "moved.apk");

            ApkJarSignatureOrder.MoveSignatureEntriesFirst(source, moved);

            Dictionary<string, (byte[] Content, long Compressed)> before = ReadAll(source);
            Dictionary<string, (byte[] Content, long Compressed)> after = ReadAll(moved);
            foreach (string name in before.Keys)
            {
                Assert.That(after[name].Content, Is.EqualTo(before[name].Content), name);
            }

            Assert.That(ApkJarSignatureOrder.SignatureEntriesFirst(moved), Is.True);
        }

        [Test]
        public void AnApkWithoutAV1SignatureIsRefused()
        {
            string source = WriteArchive("v2-only.apk", new[] { "classes.dex", "resources.arsc" }, stream => stream);

            Assert.Throws<InvalidDataException>(() =>
                ApkJarSignatureOrder.MoveSignatureEntriesFirst(source, Path.Combine(_directory, "out.apk")));
            Assert.That(ApkJarSignatureOrder.SignatureEntriesFirst(source), Is.False);
        }

        [Test]
        public void TheArchiveCommentIsCarriedOver()
        {
            string source = WriteArchive("commented.apk", _gradleOrder, stream => stream);
            byte[] comment = Encoding.ASCII.GetBytes("OpenSekai Atlas release build");
            AppendComment(source, comment);
            string moved = Path.Combine(_directory, "moved.apk");

            ApkJarSignatureOrder.MoveSignatureEntriesFirst(source, moved);

            Assert.That(ReadComment(moved), Is.EqualTo(comment));
            Assert.That(ApkJarSignatureOrder.SignatureEntriesFirst(moved), Is.True);
            Assert.That(ReadAll(moved).Keys, Is.EquivalentTo(_gradleOrder), "the comment must not hide any entry");
        }

        [Test]
        public void ReorderingAReorderedApkGivesTheSameBytes()
        {
            string source = WriteArchive("gradle.apk", _gradleOrder, stream => stream);
            AppendComment(source, Encoding.ASCII.GetBytes("comment"));
            string once = Path.Combine(_directory, "once.apk");
            string twice = Path.Combine(_directory, "twice.apk");

            ApkJarSignatureOrder.MoveSignatureEntriesFirst(source, once);
            ApkJarSignatureOrder.MoveSignatureEntriesFirst(once, twice);

            Assert.That(File.ReadAllBytes(twice), Is.EqualTo(File.ReadAllBytes(once)));
        }

        [Test]
        public void AnApkAlreadyInSignatureOrderKeepsItsLayout()
        {
            string[] signatureFirst = _gradleOrder.Where(ApkJarSignatureOrder.IsJarSignatureEntry)
                .OrderBy(name => name == ApkJarSignatureOrder.MANIFEST_ENTRY ? 0 : name.EndsWith(".SF", StringComparison.Ordinal) ? 1 : 2)
                .Concat(_gradleOrder.Where(name => !ApkJarSignatureOrder.IsJarSignatureEntry(name))).ToArray();
            string source = WriteArchive("ordered.apk", signatureFirst, stream => stream);
            string moved = Path.Combine(_directory, "moved.apk");
            Assert.That(ApkJarSignatureOrder.SignatureEntriesFirst(source), Is.True);

            ApkJarSignatureOrder.MoveSignatureEntriesFirst(source, moved);

            Assert.That(ApkJarSignatureOrder.ReadEntryNames(moved), Is.EqualTo(signatureFirst));
            // Same order, so every local record stays at the offset it had.
            Assert.That(ReadLayout(moved), Is.EqualTo(ReadLayout(source)));
        }

#if UNITY_ANDROID
        [Test]
        public void ZipalignAfterReorderingAlignsStoredDataAndKeepsTheSignatureFirst()
        {
            string zipalign;
            try
            {
                zipalign = ReleaseSigningPostBuildStep.ResolveZipalign();
            }
            catch (UnityEditor.Build.BuildFailedException e)
            {
                Assert.Ignore("No Android build-tools with zipalign in this editor: " + e.Message);
                return;
            }

            // Mono's ZipArchive deflates even at NoCompression, so this fixture is written by hand with the arsc
            // and the native library stored, as a real APK has them.
            string source = WriteStoredArchive("gradle.apk", _gradleOrder);
            string reordered = Path.Combine(_directory, "reordered.apk");
            string aligned = Path.Combine(_directory, "aligned.apk");
            ApkJarSignatureOrder.MoveSignatureEntriesFirst(source, reordered);

            ReleaseSigningPostBuildStep.Align(zipalign, reordered, aligned);

            Assert.That(ApkJarSignatureOrder.ReadEntryNames(aligned), Is.EqualTo(ApkJarSignatureOrder.ReadEntryNames(reordered)));
            Assert.That(ApkJarSignatureOrder.SignatureEntriesFirst(aligned), Is.True);
            var stored = ReadLayout(aligned).Where(entry => entry.Method == STORED).ToArray();
            string[] storedNames = stored.Select(entry => entry.Name).ToArray();
            Assert.That(storedNames, Has.Member("resources.arsc"), "the fixture must hold stored entries for the alignment to mean anything");
            Assert.That(storedNames, Has.Member("lib/arm64-v8a/libmain.so"), "and a stored native library for the page alignment");
            foreach (var entry in stored)
            {
                Assert.That(entry.DataOffset % 4, Is.Zero, entry.Name + " data is not 4-byte aligned");
                if (entry.Name.EndsWith(".so", StringComparison.Ordinal))
                    Assert.That(entry.DataOffset % PAGE_SIZE, Is.Zero, entry.Name + " data is not on a 16 KB page");
            }

            Dictionary<string, (byte[] Content, long Compressed)> before = ReadAll(source);
            Dictionary<string, (byte[] Content, long Compressed)> after = ReadAll(aligned);
            foreach (string name in before.Keys)
            {
                Assert.That(after[name].Content, Is.EqualTo(before[name].Content), name);
            }
        }

        [Test]
        public void AFailedCommandIsReportedByItsTool()
        {
            Assert.That(ReleaseSigningPostBuildStep.DescribeCommand(@"C:\sdk\build-tools\36.0.0\zipalign.exe",
                new[] { "-P", "16", "4", "in.apk", "out.apk" }), Is.EqualTo("zipalign"));
            Assert.That(ReleaseSigningPostBuildStep.DescribeCommand("/sdk/build-tools/36.0.0/zipalign",
                new[] { "-c", "-P", "16", "4", "signed.apk" }), Is.EqualTo("zipalign"));
            Assert.That(ReleaseSigningPostBuildStep.DescribeCommand(@"C:\jdk\bin\java.exe",
                new[] { "-jar", @"C:\sdk\build-tools\36.0.0\lib\apksigner.jar", "verify", "-v" }), Is.EqualTo("apksigner verify"));
        }
#endif

        [TestCase("META-INF/MANIFEST.MF", true)]
        [TestCase("META-INF/CERT.SF", true)]
        [TestCase("META-INF/CERT.RSA", true)]
        [TestCase("META-INF/key.ec", true)]
        [TestCase("META-INF/com/android/build/gradle/app-metadata.properties", false)]
        [TestCase("META-INF/version-control-info.textproto", false)]
        [TestCase("assets/CERT.RSA", false)]
        public void SignatureEntriesAreRecognised(string name, bool expected)
        {
            Assert.That(ApkJarSignatureOrder.IsJarSignatureEntry(name), Is.EqualTo(expected));
        }

        private string WriteArchive(string fileName, IEnumerable<string> names, Func<Stream, Stream> wrap)
        {
            string path = Path.Combine(_directory, fileName);
            using (var file = new FileStream(path, FileMode.Create, FileAccess.Write))
            using (Stream target = wrap(file))
            using (var archive = new ZipArchive(target, ZipArchiveMode.Create))
            {
                foreach (string name in names)
                {
                    // arsc (and native libraries once extractNativeLibs is off) are stored in a real APK; the
                    // rest are deflated.
                    CompressionLevel level = name.EndsWith(".arsc", StringComparison.Ordinal)
                        || name.EndsWith(".so", StringComparison.Ordinal)
                        ? CompressionLevel.NoCompression
                        : CompressionLevel.Optimal;
                    ZipArchiveEntry entry = archive.CreateEntry(name, level);
                    using (Stream stream = entry.Open())
                    {
                        byte[] content = Encoding.UTF8.GetBytes(string.Concat(Enumerable.Repeat(name + "\n", 64)));
                        stream.Write(content, 0, content.Length);
                    }
                }
            }

            return path;
        }

        /// <summary>
        /// An archive with every entry stored (method 0) and no data descriptors, at unaligned offsets: the layout
        /// zipalign has to fix. Same contents as <see cref="WriteArchive"/>.
        /// </summary>
        private string WriteStoredArchive(string fileName, IEnumerable<string> names)
        {
            string path = Path.Combine(_directory, fileName);
            var central = new MemoryStream();
            int count = 0;
            using (var file = new FileStream(path, FileMode.Create, FileAccess.Write))
            using (var writer = new BinaryWriter(file))
            using (var centralWriter = new BinaryWriter(central))
            {
                foreach (string name in names)
                {
                    byte[] nameBytes = Encoding.UTF8.GetBytes(name);
                    byte[] content = Encoding.UTF8.GetBytes(string.Concat(Enumerable.Repeat(name + "\n", 64)));
                    uint crc = Crc32(content);
                    uint offset = (uint)file.Position;
                    writer.Write(0x04034b50u);
                    writer.Write((ushort)20);
                    writer.Write((ushort)0);
                    writer.Write((ushort)STORED);
                    writer.Write((ushort)0);
                    writer.Write((ushort)0x21);
                    writer.Write(crc);
                    writer.Write((uint)content.Length);
                    writer.Write((uint)content.Length);
                    writer.Write((ushort)nameBytes.Length);
                    writer.Write((ushort)0);
                    writer.Write(nameBytes);
                    writer.Write(content);

                    centralWriter.Write(CENTRAL_HEADER_SIGNATURE);
                    centralWriter.Write((ushort)20);
                    centralWriter.Write((ushort)20);
                    centralWriter.Write((ushort)0);
                    centralWriter.Write((ushort)STORED);
                    centralWriter.Write((ushort)0);
                    centralWriter.Write((ushort)0x21);
                    centralWriter.Write(crc);
                    centralWriter.Write((uint)content.Length);
                    centralWriter.Write((uint)content.Length);
                    centralWriter.Write((ushort)nameBytes.Length);
                    centralWriter.Write((ushort)0);
                    centralWriter.Write((ushort)0);
                    centralWriter.Write((ushort)0);
                    centralWriter.Write((ushort)0);
                    centralWriter.Write(0u);
                    centralWriter.Write(offset);
                    centralWriter.Write(nameBytes);
                    count++;
                }

                centralWriter.Flush();
                uint centralOffset = (uint)file.Position;
                writer.Write(central.ToArray());
                writer.Write(0x06054b50u);
                writer.Write((ushort)0);
                writer.Write((ushort)0);
                writer.Write((ushort)count);
                writer.Write((ushort)count);
                writer.Write((uint)central.Length);
                writer.Write(centralOffset);
                writer.Write((ushort)0);
            }

            return path;
        }

        private static uint Crc32(byte[] data)
        {
            uint crc = 0xFFFFFFFFu;
            foreach (byte value in data)
            {
                crc ^= value;
                for (int bit = 0; bit < 8; bit++)
                    crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320u : crc >> 1;
            }

            return ~crc;
        }
        private static Dictionary<string, (byte[] Content, long Compressed)> ReadAll(string path)
        {
            var result = new Dictionary<string, (byte[] Content, long Compressed)>();
            using (ZipArchive archive = ZipFileOpen(path))
            {
                foreach (ZipArchiveEntry entry in archive.Entries)
                {
                    using (Stream stream = entry.Open())
                    using (var memory = new MemoryStream())
                    {
                        stream.CopyTo(memory);
                        result[entry.FullName] = (memory.ToArray(), entry.CompressedLength);
                    }
                }
            }

            return result;
        }

        private static ZipArchive ZipFileOpen(string path)
        {
            return new ZipArchive(new FileStream(path, FileMode.Open, FileAccess.Read), ZipArchiveMode.Read);
        }

        /// <summary>Each entry's name, compression method and where its data starts, in central directory order.</summary>
        private static List<(string Name, int Method, long DataOffset)> ReadLayout(string path)
        {
            byte[] bytes = File.ReadAllBytes(path);
            int end = FindEndOfCentralDirectory(bytes);
            int count = ReadUInt16(bytes, end + 10);
            int position = checked((int)ReadUInt32(bytes, end + 16));
            var layout = new List<(string Name, int Method, long DataOffset)>(count);
            for (int i = 0; i < count; i++)
            {
                Assert.That(ReadUInt32(bytes, position), Is.EqualTo(CENTRAL_HEADER_SIGNATURE), "central header " + i);
                int method = ReadUInt16(bytes, position + 10);
                int nameLength = ReadUInt16(bytes, position + 28);
                int extraLength = ReadUInt16(bytes, position + 30);
                int commentLength = ReadUInt16(bytes, position + 32);
                int local = checked((int)ReadUInt32(bytes, position + 42));
                string name = Encoding.UTF8.GetString(bytes, position + 46, nameLength);
                Assert.That(ReadUInt32(bytes, local), Is.EqualTo(LOCAL_HEADER_SIGNATURE), name);
                long data = local + 30L + ReadUInt16(bytes, local + 26) + ReadUInt16(bytes, local + 28);
                layout.Add((name, method, data));
                position += 46 + nameLength + extraLength + commentLength;
            }

            return layout;
        }

        private static byte[] ReadComment(string path)
        {
            byte[] bytes = File.ReadAllBytes(path);
            int end = FindEndOfCentralDirectory(bytes);
            return bytes.Skip(end + 22).Take(ReadUInt16(bytes, end + 20)).ToArray();
        }

        /// <summary>Gives an archive written without a comment the comment <paramref name="comment"/>.</summary>
        private static void AppendComment(string path, byte[] comment)
        {
            byte[] bytes = File.ReadAllBytes(path);
            int end = FindEndOfCentralDirectory(bytes);
            Assert.That(ReadUInt16(bytes, end + 20), Is.Zero);
            bytes[end + 20] = (byte)comment.Length;
            bytes[end + 21] = (byte)(comment.Length >> 8);
            File.WriteAllBytes(path, bytes.Concat(comment).ToArray());
        }

        private static int FindEndOfCentralDirectory(byte[] bytes)
        {
            for (int i = bytes.Length - 22; i >= 0; i--)
            {
                if (ReadUInt32(bytes, i) == END_OF_CENTRAL_DIRECTORY_SIGNATURE && i + 22 + ReadUInt16(bytes, i + 20) == bytes.Length)
                {
                    return i;
                }
            }

            throw new InvalidDataException("No end of central directory record.");
        }

        private static int ReadUInt16(byte[] bytes, int index) => bytes[index] | (bytes[index + 1] << 8);

        private static uint ReadUInt32(byte[] bytes, int index) =>
            (uint)(bytes[index] | (bytes[index + 1] << 8) | (bytes[index + 2] << 16) | (bytes[index + 3] << 24));

        private sealed class ForwardOnlyStream : Stream
        {
            private readonly Stream _inner;
            private long _position;

            public ForwardOnlyStream(Stream inner)
            {
                _inner = inner;
            }

            public override bool CanRead => false;

            public override bool CanSeek => false;

            public override bool CanWrite => true;

            public override long Length => throw new NotSupportedException();

            public override long Position
            {
                get => _position;
                set => throw new NotSupportedException();
            }

            public override void Flush()
            {
                _inner.Flush();
            }

            public override int Read(byte[] buffer, int offset, int count)
            {
                throw new NotSupportedException();
            }

            public override long Seek(long offset, SeekOrigin origin)
            {
                throw new NotSupportedException();
            }

            public override void SetLength(long value)
            {
                throw new NotSupportedException();
            }

            public override void Write(byte[] buffer, int offset, int count)
            {
                _inner.Write(buffer, offset, count);
                _position += count;
            }

            protected override void Dispose(bool disposing)
            {
                if (disposing)
                {
                    _inner.Dispose();
                }

                base.Dispose(disposing);
            }
        }
    }
}
