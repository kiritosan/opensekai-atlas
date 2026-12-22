using System;
using System.IO;
using System.IO.Compression;
using System.Threading;
using Newtonsoft.Json;
using NUnit.Framework;
using OpenSekai.Infrastructure.Packages;
using OpenSekai.MaterialPacks;

namespace OpenSekai.Tests.EditMode
{
    /// <summary>
    /// The entry count and directory size are read from the ZIP's end record before ZipArchive builds an
    /// object for every header, so a crafted archive is refused without allocating its directory (R-C-g4).
    /// </summary>
    public sealed class MaterialPackArchiveTests
    {
        private string _root;

        [SetUp]
        public void SetUp() => _root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),
            "OpenSekai-PackArchive-" + Guid.NewGuid().ToString("N"))).FullName;

        [TearDown]
        public void TearDown() => Directory.Delete(_root, true);

        private string Zip(int entries, string comment = null)
        {
            string path = Path.Combine(_root, Guid.NewGuid().ToString("N") + ".zip");
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Create))
            {
                for (int i = 0; i < entries; i++) zip.CreateEntry("f" + i + ".wav");
            }
            if (comment != null)
            {
                // The end record is the last 22 bytes; its final two give the comment's length.
                byte[] bytes = File.ReadAllBytes(path);
                bytes[bytes.Length - 2] = (byte)(comment.Length & 0xFF);
                bytes[bytes.Length - 1] = (byte)(comment.Length >> 8);
                using var stream = new FileStream(path, FileMode.Create);
                stream.Write(bytes, 0, bytes.Length);
                byte[] text = System.Text.Encoding.ASCII.GetBytes(comment);
                stream.Write(text, 0, text.Length);
            }
            return path;
        }

        private static void Check(string path)
        {
            using var stream = File.OpenRead(path);
            MaterialPackArchive.CheckDirectory(stream);
        }

        [Test]
        public void AnArchiveWithinTheLimitPassesEvenWithATrailingComment()
        {
            Assert.DoesNotThrow(() => Check(Zip(MaterialPackArchive.MAX_ENTRIES)));
            Assert.DoesNotThrow(() => Check(Zip(3, new string('c', 4000))));
        }

        [TestCase(8, false)]
        [TestCase(9, true)]
        public void ThePackMayUnpackTo64Megabytes(int fullFiles, bool refused)
        {
            string path = Path.Combine(_root, "large.zip");
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Create))
            {
                var bytes = new byte[MaterialPackArchive.MAX_FILE_BYTES];
                for (int i = 0; i < fullFiles; i++)
                {
                    using var output = zip.CreateEntry("f" + i + ".wav", CompressionLevel.Fastest).Open();
                    output.Write(bytes, 0, bytes.Length);
                }
            }

            // Without a pack.json even a pack within the size limit is refused, but for that reason.
            var e = Assert.Throws<InvalidDataException>(() =>
                MaterialPackArchive.Unpack(path, Path.Combine(_root, "stage"), null, System.Threading.CancellationToken.None));
            Assert.That(e.Message, Does.Contain(refused ? "64 MB" : "pack.json"));
        }

        [Test]
        public void TooManyEntriesAreRefusedFromTheEndRecord()
        {
            var e = Assert.Throws<InvalidDataException>(() => Check(Zip(MaterialPackArchive.MAX_ENTRIES + 1)));
            StringAssert.Contains("256", e.Message);
        }

        [Test]
        public void BytesWithoutAnEndRecordAreNotAZip()
        {
            string path = Path.Combine(_root, "plain.zip");
            File.WriteAllBytes(path, new byte[100]);
            Assert.Throws<InvalidDataException>(() => Check(path));
        }

        [TestCase("atlas.png", true)]
        [TestCase("../atlas.png", false)]
        [TestCase("missing.png", false)]
        public void CompanionCanOnlyLoadDeclaredFilesFromItsRevision(string texture, bool valid)
        {
            string path = Path.Combine(_root, "companion.zip");
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Create))
            {
                Write("pack.json", "{\"schemaVersion\":1,\"packId\":\"test.live2d\",\"version\":\"1\",\"groups\":[{" +
                    "\"id\":\"model\",\"category\":\"hud\",\"extensions\":{" +
                    "\"opensekai.companion\":{\"hud.companion.idle\":{\"file\":\"model/atlas.png\"}}," +
                    "\"opensekai.companionScript\":{\"characterId\":\"role\",\"costumeId\":\"default\"}," +
                    "\"opensekai.companionModel\":{\"file\":\"model/role.model3.json\"," +
                    "\"files\":[\"model/role.model3.json\",\"model/role.moc3\",\"model/atlas.png\"]}}}]}");
                Write("model/role.model3.json", JsonConvert.SerializeObject(new
                {
                    FileReferences = new { Moc = "role.moc3", Textures = new[] { texture } }
                }));
                var moc = zip.CreateEntry("model/role.moc3");
                using (var stream = moc.Open()) stream.Write(new byte[] { 77, 79, 67, 51 }, 0, 4);
                using (var stream = zip.CreateEntry("model/atlas.png").Open())
                {
                    var png = Convert.FromBase64String(
                        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR4nGP4z8DwHwAFAAH/iZk9HQAAAABJRU5ErkJggg==");
                    stream.Write(png, 0, png.Length);
                }

                void Write(string name, string content)
                {
                    using var writer = new StreamWriter(zip.CreateEntry(name).Open());
                    writer.Write(content);
                }
            }
            string stage = Path.Combine(_root, "stage");
            Directory.CreateDirectory(stage);
            if (!valid)
            {
                Assert.Throws<InvalidDataException>(() => MaterialPackArchive.Unpack(path, stage, null, CancellationToken.None));
                return;
            }
            var pack = MaterialPackArchive.Unpack(path, stage, null, CancellationToken.None);
            var model = pack.Groups[0].Sprites[MaterialHudSlots.COMPANION_IDLE].CompanionAsset;
            Assert.That(model.Files.Keys, Is.EquivalentTo(new[] { "model/role.model3.json", "model/role.moc3", "model/atlas.png" }));
            Assert.That(MaterialPackArchive.ReadVerified(Path.Combine(stage, model.File), model.Files[model.File]), Is.Not.Empty);
        }
    }
}
