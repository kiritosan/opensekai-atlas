using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using NUnit.Framework;
using OpenSekai.App.UI;
using OpenSekai.Infrastructure.Packages;
using OpenSekai.MaterialPacks;

namespace OpenSekai.Tests.EditMode
{
    public sealed class DjSamplesTests
    {
        private string _folder;

        [SetUp]
        public void SetUp()
        {
            _folder = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_folder);
        }

        [TearDown]
        public void TearDown() => Directory.Delete(_folder, true);

        [Test]
        public async Task GearPartsFollowPrimarySlotAcrossOverrides()
        {
            string path = Path.Combine(_folder, "gear.zip");
            File.Copy("Tools/fixtures/Atlas-DJ-Solar.zip", path);
            using (var zip = System.IO.Compression.ZipFile.Open(path, System.IO.Compression.ZipArchiveMode.Update))
            {
                var entry = zip.GetEntry("pack.json");
                string json;
                using (var reader = new StreamReader(entry.Open())) json = reader.ReadToEnd();
                entry.Delete();
                using var writer = new StreamWriter(zip.CreateEntry("pack.json").Open());
                writer.Write(json.Replace("\"dj.lane\":", "\"dj.lane.panel\":{\"file\":\"record.png\"},\"dj.lane\":"));
            }
            var store = new MaterialPackStore(Path.Combine(_folder, "store"));
            var pack = await store.ImportAsync(path);
            store.ApplyPreset(pack.PackId, pack.Digest, store.List().Revision);
            Assert.That(store.BindDj().Art.Any(b => b.Slot == "dj.lane.panel" && b.Source != null));
            var mix = store.List().ActiveConfiguration();
            mix.Dj.Overrides["dj.lane"] = null;
            Assert.That(store.BindDj(mix).Art.Any(b => b.Slot == "dj.lane.panel"), Is.False);
        }

        [Test]
        public async Task ImportedPresetSupportsMixedSlotsRestartAndUninstall()
        {
            var store = new MaterialPackStore(_folder);
            var pack = await store.ImportAsync("Tools/fixtures/Atlas-DJ-Solar.zip");
            Assert.That(store.BindDj().Art.All(b => b.Source == null), Is.True);
            store.ApplyPreset(pack.PackId, pack.Digest, store.List().Revision);
            var selected = store.BindDj();
            Assert.That(selected.Art.Count(b => b.Source != null), Is.EqualTo(6));
            Assert.That(selected.Sounds.Count(b => b.Source != null), Is.EqualTo(3));
            Assert.That(new DjSamples(selected.Sounds).Tap.Pcm.Length, Is.EqualTo(3600));
            var mix = store.List().ActiveConfiguration();
            mix.Dj.Overrides["dj.record"] = null;
            mix.Audio.Overrides[MaterialPackAudio.DJ_REVERSE] = null;
            store.SaveConfiguration(mix, store.List().Revision);
            store = new MaterialPackStore(_folder);
            var reloaded = store.BindDj();
            Assert.That(reloaded.Art.Single(b => b.Source == null).Slot, Is.EqualTo("dj.record"));
            Assert.That(reloaded.Sounds.Single(b => b.Source == null).Slot, Is.EqualTo(MaterialPackAudio.DJ_REVERSE));
            store.Uninstall(pack.PackId, pack.Digest, store.List().Revision);
            var removed = new MaterialPackStore(_folder).BindDj();
            Assert.That(removed.Art.All(b => b.Source == null), Is.True);
            Assert.That(removed.Sounds.All(b => b.Source == null), Is.True);
        }

        [Test]
        public async Task CorruptInstalledAudioFallsBackWithoutChangingOtherSlots()
        {
            var store = new MaterialPackStore(_folder);
            var pack = await store.ImportAsync("Tools/fixtures/Atlas-DJ-Solar.zip");
            store.ApplyPreset(pack.PackId, pack.Digest, store.List().Revision);
            var sounds = store.BindDj().Sounds;
            File.WriteAllBytes(sounds.Single(x => x.Slot == MaterialPackAudio.DJ_TAP).Path, Pcm(12));
            var bank = new DjSamples(sounds);
            Assert.That(bank.Tap.Pcm.Length, Is.EqualTo(2400));
            Assert.That(bank.Forward.Pcm.Length, Is.EqualTo(8400));
        }

        [Test]
        public void DefaultSamplesAreDistinctBoundedAndFadeAtBothEnds()
        {
            var sounds = new DjSamples(_folder);
            foreach (var sound in new[] { sounds.Tap, sounds.Forward, sounds.Reverse })
            {
                Assert.That(sound.Rate, Is.EqualTo(48000));
                Assert.That(sound.Pcm[0], Is.Zero);
                Assert.That(sound.Pcm.Last(), Is.Zero);
                Assert.That(sound.Pcm.All(x => x >= -1 && x <= 1), Is.True);
                Assert.That(sound.Pcm.Max(), Is.GreaterThan(.2f));
            }
            Assert.That(sounds.Forward.Pcm.SequenceEqual(sounds.Reverse.Pcm), Is.False);
        }

        [Test]
        public void PartialPackReplacesOnlyValidSlots()
        {
            var defaults = new DjSamples(_folder);
            File.WriteAllBytes(Path.Combine(_folder, "scratch_forward.wav"), Pcm(48));
            File.WriteAllText(Path.Combine(_folder, "scratch_backward.wav"), "damaged");
            File.WriteAllBytes(Path.Combine(_folder, "hit.wav"), Pcm(48001));
            var pack = new DjSamples(_folder);
            Assert.That(pack.Forward.Pcm.Length, Is.EqualTo(48));
            Assert.That(pack.Forward.Pcm[0], Is.EqualTo(.5f).Within(.001));
            Assert.That(pack.Reverse.Pcm, Is.EqualTo(defaults.Reverse.Pcm));
            Assert.That(pack.Tap.Pcm, Is.EqualTo(defaults.Tap.Pcm));
        }

        [Test]
        public void ReloadPicksUpNewFileWithoutChangingExistingBank()
        {
            string path = Path.Combine(_folder, "hit.wav");
            File.WriteAllBytes(path, Pcm(256));
            var first = new DjSamples(_folder);
            File.WriteAllBytes(path, Pcm(512));
            Assert.That(new DjSamples(_folder).Tap.Pcm.Length, Is.EqualTo(512));
            Assert.That(first.Tap.Pcm.Length, Is.EqualTo(256));
        }

        private static byte[] Pcm(int frames)
        {
            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream);
            writer.Write(0x46464952);
            writer.Write(36 + frames * 2);
            writer.Write(0x45564157);
            writer.Write(0x20746d66);
            writer.Write(16);
            writer.Write((short)1);
            writer.Write((short)1);
            writer.Write(48000);
            writer.Write(96000);
            writer.Write((short)2);
            writer.Write((short)16);
            writer.Write(0x61746164);
            writer.Write(frames * 2);
            for (int i = 0; i < frames; i++) writer.Write((short)16384);
            return stream.ToArray();
        }
    }
}
