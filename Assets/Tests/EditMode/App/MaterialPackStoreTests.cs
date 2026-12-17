using OpenSekai.MaterialPacks;
using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using NUnit.Framework;
using Newtonsoft.Json.Linq;
using OpenSekai.Infrastructure.Packages;

namespace OpenSekai.Tests.EditMode
{
    public sealed class MaterialPackStoreTests
    {
        private const string SAMPLE = "Tools/fixtures/material-audio.zip";
        private string _root;
        private MaterialPackStore _store;

        [SetUp]
        public void SetUp()
        {
            _root = Path.Combine(Path.GetTempPath(), "material-test-" + Guid.NewGuid().ToString("N"));
            _store = new MaterialPackStore(_root);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(_root)) Directory.Delete(_root, true);
        }

        [Test]
        public async Task CollectionChecksAllMembersBeforePublishing()
        {
            Directory.CreateDirectory(_root);
            var path = Path.Combine(_root, "collection.zip");
            byte[] data = File.ReadAllBytes(SAMPLE);
            using var sha = System.Security.Cryptography.SHA256.Create();
            string hash = MaterialPackArchive.Hex(sha.ComputeHash(data));
            void Write(string second)
            {
                using var file = File.Create(path);
                using var zip = new ZipArchive(file, ZipArchiveMode.Create);
                void Part(string key)
                {
                    using var stream = zip.CreateEntry("atlas-v1/" + key + ".zip").Open();
                    stream.Write(data, 0, data.Length);
                }
                Part("00-" + hash);
                if (second != null) Part("01-" + second);
            }
            foreach (string invalid in new[] { new string('0', 64), hash })
            {
                Write(invalid);
                try
                {
                    await _store.ImportSelectionAsync(path, default);
                    Assert.Fail("Damaged members and duplicate IDs must be rejected.");
                }
                catch (InvalidDataException) { }
                Assert.IsEmpty(_store.List().Installed);
                Assert.AreEqual(0, _store.List().Revision);
            }
            Write(null);
            await _store.ImportSelectionAsync(path, default);
            await _store.ImportSelectionAsync(path, default);
            Assert.AreEqual(1, _store.List().Revision);
            Assert.AreEqual(1, _store.List().Installed.Count);
        }

        [Test]
        public void StereoLoopUsesFramesPerChannel()
        {
            Directory.CreateDirectory(_root);
            string path = Path.Combine(_root, "stereo.wav");
            AcbDecoder.WavWriter.WritePcm16(path, new AcbDecoder.AudioData(new[] { 0f, 0f, -1f, .5f, 1f, -.5f }, 44100, 2));
            var bytes = File.ReadAllBytes(path);
            var wave = MaterialPackWave.Read(bytes);
            Assert.That(wave.Frames, Is.EqualTo(3));
            var samples = wave.Decode(bytes, 1, 2);
            Assert.That(samples.Length, Is.EqualTo(2));
            Assert.That(samples[0], Is.EqualTo(-1f));
            Assert.That(samples[1], Is.EqualTo(.5f).Within(.0001f));
            bytes[34] = 8;
            Assert.Throws<InvalidDataException>(() => MaterialPackWave.Read(bytes));
        }

        [Test]
        public async Task RepackedArchiveKeepsDigestAndDoesNotChangeSelection()
        {
            var preview = await _store.ValidateAsync(SAMPLE);
            Assert.That(_store.List().Installed, Is.Empty);
            var pack = await _store.ImportAsync(SAMPLE);
            var duplicate = await _store.ImportAsync(Repack());
            Assert.That(duplicate.Digest, Is.EqualTo(preview.Digest));
            Assert.That(_store.List().Revision, Is.EqualTo(1));
            Assert.That(_store.List().Audio.Groups, Is.Empty);
            Assert.That(pack.Groups.Select(g => g.Id), Is.EquivalentTo(new[] { "clicks", "holds" }));
        }

        [Test]
        public async Task PriorityOverridesRestartAndUninstallUseTheSameResolution()
        {
            var a = await _store.ImportAsync(SAMPLE);
            var b = await _store.ImportAsync(Repack(s => s.Replace("opensekai.sound-check", "another")));
            string first = a.GroupReference("clicks"), second = b.GroupReference("clicks");
            var selection = new MaterialAudioSelection { Groups = { first, second, b.GroupReference("holds") } };
            var hits = _store.Resolve(selection).Single(x => x.Slot == "audio.tap");
            Assert.That(hits.Source, Is.EqualTo(first));
            Assert.That(hits.Candidates, Is.EqualTo(new[] { first, second }));
            selection.Overrides.Add("audio.tap", null);
            selection.Overrides.Add("audio.perfect", second);
            long revision = _store.SaveSelection(selection, _store.List().Revision);
            selection.Groups.Clear();
            _store = new MaterialPackStore(_root);
            var bindings = _store.Resolve(_store.List().Audio);
            Assert.That(bindings.Single(x => x.Slot == "audio.tap").Source, Is.Null);
            Assert.That(bindings.Single(x => x.Slot == "audio.perfect").Source, Is.EqualTo(second));
            Assert.That(bindings.Single(x => x.Slot == "audio.long").Source, Is.EqualTo(b.GroupReference("holds")));
            Assert.That(bindings.Single(x => x.Slot == "audio.flick").Source, Is.Null);
            Assert.Throws<MaterialPackConflictException>(() => _store.SaveSelection(selection, revision - 1));
            _store.Uninstall(b.PackId, b.Digest, revision);
            bindings = _store.Resolve(_store.List().Audio);
            Assert.That(bindings.Single(x => x.Slot == "audio.perfect").Source, Is.EqualTo(first));
            Assert.That(bindings.Single(x => x.Slot == "audio.long").Source, Is.Null);
        }

        [Test]
        public async Task CompanionSlotSurvivesRestartAndSwapsOnlyCompanionAssets()
        {
            Directory.CreateDirectory(_root);
            var main = await _store.ImportAsync(CompanionPack("main", MaterialHudSlots.COMPANION_BREAK, MaterialPackAudio.COMPANION_BREAK));
            var guest = await _store.ImportAsync(CompanionPack("guest", MaterialHudSlots.COMPANION_CELEBRATE, MaterialPackAudio.COMPANION_COMBO));
            var state = _store.List();
            var mix = state.MixConfiguration();
            string mainHud = main.GroupReference("overlay");
            string guestHud = guest.GroupReference("overlay");
            string mainAudio = main.GroupReference("clicks");
            mix.Hud.Groups.Add(mainHud);
            mix.Audio.Groups.Add(mainAudio);
            mix.Hud.Overrides.Add(MaterialHudSlots.COMPANION_IDLE, guestHud);
            _store.SaveConfiguration(mix, state.Revision);

            _store = new MaterialPackStore(_root);
            state = _store.List();
            mix = state.MixConfiguration();
            Assert.That(mix.Hud.Groups, Is.EqualTo(new[] { mainHud }));
            Assert.That(mix.Audio.Groups, Is.EqualTo(new[] { mainAudio }));
            var bindings = _store.Bind(state.ActiveConfiguration());
            MaterialSpriteBinding Hud(string slot) => bindings.Hud.Single(x => x.Slot == slot);
            string Audio(string slot) => bindings.Audio.Single(x => x.Slot == slot).Source;
            Assert.That(Hud("hud.life.pause").Source, Is.EqualTo(mainHud));
            Assert.That(Hud(MaterialHudSlots.COMPANION_IDLE).Media.Script.CharacterId, Is.EqualTo("guest"));
            Assert.That(Hud(MaterialHudSlots.COMPANION_CELEBRATE).Source, Is.EqualTo(guestHud));
            Assert.That(Hud(MaterialHudSlots.COMPANION_BREAK).Source, Is.Null);
            Assert.That(Audio("audio.tap"), Is.EqualTo(mainAudio));
            string guestVoice = guest.GroupReference("guest-voice");
            Assert.That(Audio(MaterialPackAudio.COMPANION_COMBO), Is.EqualTo(guestVoice));
            Assert.That(Audio(MaterialPackAudio.COMPANION_BREAK), Is.Null);

            var followHud = new MaterialPackConfiguration();
            followHud.Hud.Groups.Add(guestHud);
            bindings = _store.Bind(followHud);
            Assert.That(Audio(MaterialPackAudio.COMPANION_COMBO), Is.EqualTo(guestVoice));

            mix.Hud.Overrides[MaterialHudSlots.COMPANION_IDLE] = null;
            bindings = _store.Bind(mix);
            Assert.That(bindings.Hud.Where(b => MaterialHudSlots.IsCompanion(b.Slot)), Has.All.Property("Source").Null);
            Assert.That(Audio(MaterialPackAudio.COMPANION_BREAK), Is.Null);
            Assert.That(Audio("audio.tap"), Is.EqualTo(mainAudio));

            _store.Uninstall(guest.PackId, guest.Digest, state.Revision);
            state = _store.List();
            Assert.That(state.Hud.Overrides, Does.Not.ContainKey(MaterialHudSlots.COMPANION_IDLE));
            bindings = _store.Bind(state.ActiveConfiguration());
            Assert.That(Hud(MaterialHudSlots.COMPANION_IDLE).Source, Is.EqualTo(mainHud));
            Assert.That(Hud(MaterialHudSlots.COMPANION_BREAK).Source, Is.EqualTo(mainHud));
            Assert.That(Audio(MaterialPackAudio.COMPANION_BREAK), Is.EqualTo(mainAudio));
        }

        private string CompanionPack(string id, string pose, string voice) => MixedPack("external", edit: manifest =>
        {
            manifest["packId"] = id;
            var groups = (JArray)manifest["groups"];
            var hud = (JObject)groups.First(group => (string)group["id"] == "overlay");
            if (id == "guest") hud.Remove("slots");
            hud["extensions"] = new JObject
            {
                ["opensekai.companion"] = new JObject
                {
                    [MaterialHudSlots.COMPANION_IDLE] = new JObject { ["file"] = "glyph.png" },
                    [pose] = new JObject { ["file"] = "glyph.png" }
                },
                ["opensekai.companionScript"] = new JObject { ["characterId"] = id, ["costumeId"] = "default" },
                ["opensekai.companionModel"] = new JObject
                {
                    ["file"] = "role.model3.json", ["files"] = new JArray("role.model3.json", "role.moc3", "glyph.png")
                }
            };
            var voiceClip = new JObject { ["file"] = "sound/click.wav" };
            var defaultAudio = groups.First(group => (string)group["id"] == "clicks")["slots"];
            defaultAudio[voice] = voiceClip;
            hud["extensions"]["opensekai.companionModel"]["voiceGroup"] = "clicks";
            if (id == "guest")
            {
                defaultAudio[MaterialPackAudio.COMPANION_BREAK] = voiceClip.DeepClone();
                hud["extensions"]["opensekai.companionModel"]["voiceGroup"] = "guest-voice";
                groups.Add(new JObject
                {
                    ["id"] = "guest-voice",
                    ["category"] = MaterialCategories.AUDIO,
                    ["slots"] = new JObject { [voice] = voiceClip.DeepClone() }
                });
            }
        });

        [Test]
        public async Task ExternalCompanionModelTexturesUseTheirOwnBudget()
        {
            Directory.CreateDirectory(_root);
            var pack = await _store.ImportAsync(ExternalCompanionPack(modelTextures: 1, poseSize: 2, hudSize: 2048));
            var configuration = new MaterialPackConfiguration();
            configuration.Hud.Groups.Add(pack.GroupReference("model"));
            Assert.DoesNotThrow(() => MaterialPackResolver.Validate(new[] { pack }, configuration, _root));
        }

        [Test]
        public async Task ExternalCompanionModelTexturesAtTheirOwnBudgetPass()
        {
            Directory.CreateDirectory(_root);
            var pack = await _store.ImportAsync(ExternalCompanionPack(modelTextures: 2, poseSize: 2));
            var configuration = new MaterialPackConfiguration();
            configuration.Hud.Groups.Add(pack.GroupReference("model"));
            Assert.DoesNotThrow(() => MaterialPackResolver.Validate(new[] { pack }, configuration, _root));
        }

        [Test]
        public async Task ExternalCompanionModelTexturesOverTheirOwnBudgetAreRejected()
        {
            Directory.CreateDirectory(_root);
            var pack = await _store.ImportAsync(ExternalCompanionPack(modelTextures: 3, poseSize: 2));
            var configuration = new MaterialPackConfiguration();
            configuration.Hud.Groups.Add(pack.GroupReference("model"));
            Assert.That(() => MaterialPackResolver.Validate(new[] { pack }, configuration, _root),
                Throws.InstanceOf<InvalidDataException>().With.Message.Contains("伙伴 Live2D"));
        }

        [Test]
        public async Task GalleryThumbnailDoesNotIncreaseModelTextureBudget()
        {
            Directory.CreateDirectory(_root);
            var pack = await _store.ImportAsync(ExternalCompanionPack(modelTextures: 1, poseSize: 2048));
            var configuration = new MaterialPackConfiguration();
            configuration.Hud.Groups.Add(pack.GroupReference("model"));
            Assert.DoesNotThrow(() => MaterialPackResolver.Validate(new[] { pack }, configuration, _root));
        }

        [Test]
        public async Task GalleryThumbnailCanAlsoServeAsAHudImage()
        {
            Directory.CreateDirectory(_root);
            var pack = await _store.ImportAsync(ExternalCompanionPack(modelTextures: 1, poseSize: 2048, modelSize: 1024));
            var group = pack.Groups.Single(g => g.Id == "model");
            var pose = group.Sprites[MaterialHudSlots.COMPANION_IDLE];
            var pause = group.Sprites["hud.life.pause"];
            pause.File = pose.File;
            pause.Hash = pose.Hash;
            pause.Width = pose.Width;
            pause.Height = pose.Height;
            var configuration = new MaterialPackConfiguration();
            configuration.Hud.Groups.Add(pack.GroupReference("model"));
            Assert.DoesNotThrow(() => MaterialPackResolver.Validate(new[] { pack }, configuration, _root));
        }

        [Test]
        public async Task CompanionModelBudgetCountsOnlyReferencedTextures()
        {
            Directory.CreateDirectory(_root);
            var pack = await _store.ImportAsync(ExternalCompanionPack(modelTextures: 1, poseSize: 2,
                modelSize: 1024, unreferencedTextures: 2));
            var configuration = new MaterialPackConfiguration();
            configuration.Hud.Groups.Add(pack.GroupReference("model"));
            Assert.DoesNotThrow(() => MaterialPackResolver.Validate(new[] { pack }, configuration, _root));
        }

        [Test]
        public async Task TotalTextureBudgetIncludesModelButNotGalleryThumbnail()
        {
            Directory.CreateDirectory(_root);
            var mixed = await _store.ImportAsync(MixedPack());
            var companion = await _store.ImportAsync(ExternalCompanionPack(modelTextures: 1, poseSize: 2048));
            foreach (string id in new[] { "numbers", "labels", "effects", "keys" })
                foreach (var sprite in mixed.Groups.Single(g => g.Id == id).Sprites.Values)
                    if (sprite.File != null) sprite.Width = sprite.Height = 2048;
            var configuration = new MaterialPackConfiguration();
            configuration.Hud.Groups.Add(companion.GroupReference("model"));
            configuration.Combo.Groups.Add(mixed.GroupReference("numbers"));
            configuration.Judgment.Groups.Add(mixed.GroupReference("labels"));
            configuration.HitFx.Groups.Add(mixed.GroupReference("effects"));
            configuration.Notes.Groups.Add(mixed.GroupReference("keys"));
            Assert.DoesNotThrow(() => MaterialPackResolver.Validate(new[] { mixed, companion }, configuration, _root));
        }

        [Test]
        public async Task LegacyExternalCompanionIndexRecoversModelTextureBytes()
        {
            Directory.CreateDirectory(_root);
            await _store.ImportAsync(ExternalCompanionPack(modelTextures: 3, poseSize: 2));
            RemoveTextureBytesFromState();

            _store = new MaterialPackStore(_root);
            var migrated = _store.List().Installed.Single();
            var configuration = new MaterialPackConfiguration();
            configuration.Hud.Groups.Add(migrated.GroupReference("model"));
            Assert.That(() => MaterialPackResolver.Validate(new[] { migrated }, configuration, _root),
                Throws.InstanceOf<InvalidDataException>().With.Message.Contains("伙伴 Live2D"));
        }

        [Test]
        public async Task LegacyExternalCompanionIndexIgnoresUnreferencedModelTextures()
        {
            Directory.CreateDirectory(_root);
            await _store.ImportAsync(ExternalCompanionPack(modelTextures: 1, poseSize: 2,
                modelSize: 1024, unreferencedTextures: 2));
            RemoveTextureBytesFromState();

            _store = new MaterialPackStore(_root);
            var migrated = _store.List().Installed.Single();
            var configuration = new MaterialPackConfiguration();
            configuration.Hud.Groups.Add(migrated.GroupReference("model"));
            Assert.DoesNotThrow(() => MaterialPackResolver.Validate(new[] { migrated }, configuration, _root));
        }

        private void RemoveTextureBytesFromState()
        {
            string statePath = Path.Combine(_root, "state.json");
            var state = JObject.Parse(File.ReadAllText(statePath));
            foreach (var installed in (JArray)state["Installed"])
            foreach (var group in (JArray)installed["Groups"])
            {
                var idle = ((JObject)group["Sprites"])?[MaterialHudSlots.COMPANION_IDLE];
                ((JObject)idle?["CompanionAsset"])?.Remove("TextureBytes");
            }
            File.WriteAllText(statePath, state.ToString());
        }

        private string ExternalCompanionPack(int modelTextures, int poseSize, int modelSize = 2048, int unreferencedTextures = 0,
            int hudSize = 2)
        {
            string path = Path.Combine(_root, Guid.NewGuid().ToString("N") + ".zip");
            using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
            byte[] small = Png(2);
            byte[] pose = poseSize == 2 ? small : Png(poseSize);
            byte[] atlas = Png(modelSize);
            byte[] hud = Png(hudSize);
            var files = new JArray("model/role.model3.json", "model/role.moc3");
            var textures = new JArray();
            for (int i = 0; i < modelTextures; i++)
            {
                string name = "model/atlas" + i + ".png";
                files.Add(name);
                textures.Add("atlas" + i + ".png");
                WriteBytes(name, atlas);
            }
            for (int i = 0; i < unreferencedTextures; i++)
            {
                string name = "model/unused" + i + ".png";
                files.Add(name);
                WriteBytes(name, Png(2048));
            }
            WriteText("pack.json", new JObject
            {
                ["schemaVersion"] = 1,
                ["packId"] = "test.external-budget",
                ["version"] = "1",
                ["groups"] = new JArray(new JObject
                {
                    ["id"] = "model",
                    ["category"] = "hud",
                    ["slots"] = new JObject
                    {
                        ["hud.life.pause"] = new JObject { ["file"] = "hud.png" },
                        ["hud.auto.label"] = new JObject { ["file"] = "hud-extra.png" }
                    },
                    ["extensions"] = new JObject
                    {
                        ["opensekai.companion"] = new JObject
                        {
                            [MaterialHudSlots.COMPANION_IDLE] = new JObject { ["file"] = "pose.png" }
                        },
                        ["opensekai.companionScript"] = new JObject { ["characterId"] = "role", ["costumeId"] = "default" },
                        ["opensekai.companionModel"] = new JObject
                        {
                            ["file"] = "model/role.model3.json",
                            ["files"] = files
                        }
                    }
                })
            }.ToString());
            WriteText("model/role.model3.json", new JObject
            {
                ["FileReferences"] = new JObject { ["Moc"] = "role.moc3", ["Textures"] = textures }
            }.ToString());
            WriteBytes("model/role.moc3", new byte[] { 77, 79, 67, 51 });
            WriteBytes("pose.png", pose);
            WriteBytes("hud.png", hud);
            WriteBytes("hud-extra.png", small);
            return path;

            void WriteText(string name, string content)
            {
                using var writer = new StreamWriter(zip.CreateEntry(name).Open());
                writer.Write(content);
            }

            void WriteBytes(string name, byte[] bytes)
            {
                using var stream = zip.CreateEntry(name).Open();
                stream.Write(bytes, 0, bytes.Length);
            }
        }

        private static byte[] Png(int size)
        {
            var texture = new UnityEngine.Texture2D(size, size, UnityEngine.TextureFormat.RGBA32, false);
            try { return UnityEngine.ImageConversion.EncodeToPNG(texture); }
            finally { UnityEngine.Object.DestroyImmediate(texture); }
        }

        [Test]
        public async Task UninstallDeletesTheRevisionsFilesRightAwayAndKeepsTheIndexReadable()
        {
            var kept = await _store.ImportAsync(SAMPLE);
            var removed = await _store.ImportAsync(Repack(s => s.Replace("opensekai.sound-check", "another")));
            string folder = MaterialPackResolver.VersionPath(Path.Combine(_root, "installed"), removed);
            Assert.That(Directory.Exists(folder), Is.True);
            _store.Uninstall(removed.PackId, removed.Digest, _store.List().Revision);
            // Not at some later write: the uninstall card says the files are deleted (R-C-g6).
            Assert.That(Directory.Exists(folder), Is.False);
            Assert.That(Directory.Exists(MaterialPackResolver.VersionPath(Path.Combine(_root, "installed"), kept)), Is.True);
            File.WriteAllText(Path.Combine(_root, "state.json"), "{");
            Assert.That(new MaterialPackStore(_root).List().Installed.Single().Digest, Is.EqualTo(kept.Digest));
        }

        [Test]
        public async Task AnIndexNeitherGenerationReadsCanBeSetAsideAndStartedOver()
        {
            await _store.ImportAsync(SAMPLE);
            _store.SaveSelection(new MaterialAudioSelection(), _store.List().Revision);
            File.WriteAllText(Path.Combine(_root, "state.json"), "{");
            File.WriteAllText(Path.Combine(_root, "state.json.bak"), "{");
            Assert.That(() => new MaterialPackStore(_root), Throws.InstanceOf<Exception>());
            string aside = MaterialPackStore.SetAside(_root);
            // Nothing is deleted: the broken index and the files it named are kept for recovery (R-C-g7).
            Assert.That(File.Exists(Path.Combine(aside, "state.json")), Is.True);
            Assert.That(Directory.Exists(Path.Combine(aside, "installed")), Is.True);
            var fresh = new MaterialPackStore(_root);
            Assert.That(fresh.List().Installed, Is.Empty);
            Assert.That((await fresh.ImportAsync(SAMPLE)).PackId, Is.Not.Empty);
        }

        [TestCase("Case")]
        [TestCase("Duplicate")]
        [TestCase("Range")]
        [TestCase("Unknown")]
        [TestCase("Missing")]
        [TestCase("InvalidWave")]
        [TestCase("Field")]
        [TestCase("Schema")]
        [TestCase("Traversal")]
        public async Task BadPackageCannotPublish(string fault)
        {
            var a = await _store.ImportAsync(SAMPLE);
            string path = Repack(s => fault switch
            {
                "Duplicate" => s.Replace("\"schemaVersion\":", "\"schemaVersion\":1,\"schemaVersion\":"),
                "Range" => s.Replace("5280", "999999"),
                "Unknown" => s.Replace("audio.tap", "notes.tap"),
                "Missing" => s.Replace("sound/click.wav", "sound/Click.wav"),
                "Field" => s.Replace("\"loopFrames\"", "\"loops\""),
                "Schema" => s.Replace("\"schemaVersion\": 1", "\"schemaVersion\": 2"),
                _ => s
            }, fault);
            try
            {
                await _store.ImportAsync(path);
                Assert.Fail("应拒绝无效资源包：" + fault);
            }
            catch (InvalidDataException) { }
            Assert.That(_store.List().Revision, Is.EqualTo(1));
            Assert.That(_store.List().Installed.Single().Digest, Is.EqualTo(a.Digest));
            // A refused pack leaves neither staged files nor an unindexed revision behind (X-C10).
            AssertDirectories(a);
        }

        [Test]
        public async Task NewRevisionStaysOptionalAndCancelledImportLeavesTheIndexAlone()
        {
            var original = await _store.ImportAsync(SAMPLE);
            _store.SaveSelection(new MaterialAudioSelection { Groups = { original.GroupReference("clicks") } }, 1);
            string updated = Repack(s => s.Replace("0.1.0", "0.2.0"));
            using var cancel = new System.Threading.CancellationTokenSource();
            cancel.Cancel();
            try { await _store.ImportAsync(updated, cancel.Token); Assert.Fail("已取消的导入应终止"); }
            catch (OperationCanceledException) { }
            Assert.That(_store.List().Revision, Is.EqualTo(2));
            AssertDirectories(original);
            await _store.ImportAsync(SAMPLE);
            AssertDirectories(original);
            var revision = await _store.ImportAsync(updated);
            Assert.That(revision.PackId, Is.EqualTo(original.PackId));
            Assert.That(revision.Digest, Is.Not.EqualTo(original.Digest));
            Assert.That(_store.List().Installed.Count, Is.EqualTo(2));
            Assert.That(_store.Resolve(_store.List().Audio).Single(x => x.Slot == "audio.tap").Source,
                Is.EqualTo(original.GroupReference("clicks")));
            AssertDirectories(original, revision);
        }

        /// <summary>Nothing is staged, and installed/ holds exactly the folders of <paramref name="packs"/>.</summary>
        private void AssertDirectories(params InstalledMaterialPack[] packs)
        {
            string staging = Path.Combine(_root, "staging");
            Assert.That(!Directory.Exists(staging) || Directory.GetFileSystemEntries(staging).Length == 0, Is.True, "staging is empty");
            string installed = Path.Combine(_root, "installed");
            var folders = Directory.GetDirectories(installed).SelectMany(Directory.GetDirectories)
                .Select(d => Path.GetFileName(Path.GetDirectoryName(d)) + "/" + Path.GetFileName(d));
            Assert.That(folders, Is.EquivalentTo(packs.Select(p => p.PackId + "/" + p.Digest)));
        }

        [Test]
        public async Task DecodedBudgetCountsSharedClipsOnceAndDistinctClipsSeparately()
        {
            var pack = await _store.ValidateAsync(SAMPLE);
            var slots = pack.Groups[0].Slots;
            foreach (var slot in slots.Values)
                slot.Frames = slot.End = MaterialPackResolver.MAX_DECODED_BYTES / sizeof(float);
            var selection = new MaterialAudioSelection { Groups = { pack.GroupReference("clicks") } };
            Assert.DoesNotThrow(() => MaterialPackResolver.Resolve(new[] { pack }, selection, _root));
            slots["audio.perfect"].Hash = new string('0', 64);
            Assert.Throws<InvalidDataException>(() => MaterialPackResolver.Resolve(new[] { pack }, selection, _root));
        }

        [Test]
        public async Task ManifestNamesMayBeDecomposedButNotHuge()
        {
            Directory.CreateDirectory(_root);
            // macOS stores "ジ" decomposed (シ + combining voiced mark); such a pack used to be refused (X-C7).
            const string DECOMPOSED = "sound/ジ.wav";
            string path = Repack(json => json.Replace("sound/click.wav", DECOMPOSED));
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
            {
                var original = zip.GetEntry("sound/click.wav");
                using (var from = original.Open())
                using (var to = zip.CreateEntry(DECOMPOSED).Open()) from.CopyTo(to);
                original.Delete();
            }
            Assert.That((await _store.ImportAsync(path)).Groups[0].Slots["audio.tap"].File, Is.EqualTo(DECOMPOSED));

            // Names shown on every row of the pack page have a length limit (X-C8).
            try
            {
                await _store.ImportAsync(Repack(json => json.Replace("\"Short click\"", "\"" + new string('x', 129) + "\"")));
                Assert.Fail("a 129-character group name should be refused");
            }
            catch (InvalidDataException e) { Assert.That(e.Message, Does.Contain("128")); }
        }

        [Test]
        public async Task AComboGroupMayCarryOnlyALayout()
        {
            Directory.CreateDirectory(_root);
            var pack = await _store.ImportAsync(Repack(json =>
            {
                var manifest = JObject.Parse(json);
                ((JArray)manifest["groups"]).Add(new JObject { ["id"] = "placement", ["category"] = "combo",
                    ["layout"] = new JObject { ["scale"] = new JArray(1.5, 1.5) } });
                return manifest.ToString();
            }));
            Assert.That(pack.Groups.Single(g => g.Id == "placement").Layout, Is.Not.Null);
        }

        [Test]
        public async Task ImageCategoriesShareOneTotalTextureBudget()
        {
            Directory.CreateDirectory(_root);
            var pack = await _store.ImportAsync(MixedPack());
            // 2800² RGBA is just under one category's 32 MB; six fit in the 192 MB total, seven do not (X-C4).
            var configuration = new MaterialPackConfiguration();
            var categories = new (string group, MaterialGroupSelection selection)[]
            {
                ("numbers", configuration.Combo), ("labels", configuration.Judgment), ("effects", configuration.HitFx), ("keys", configuration.Notes),
                ("track", configuration.Lane), ("overlay", configuration.Hud), ("results", configuration.ResultFx)
            };
            for (int i = 0; i < categories.Length; i++)
            {
                foreach (var sprite in pack.Groups.Single(g => g.Id == categories[i].group).Sprites.Values)
                {
                    string hash = new string((char)('a' + i), 64);
                    foreach (var layer in sprite.Layers ?? Array.Empty<MaterialEffectLayer>())
                    {
                        layer.Width = layer.Height = 2800;
                        layer.Hash = hash;
                    }

                    if (sprite.File == null) continue;
                    sprite.Width = sprite.Height = 2800;
                    sprite.Hash = hash;
                }
            }
            for (int i = 0; i < 6; i++) categories[i].selection.Groups.Add(pack.GroupReference(categories[i].group));
            Assert.DoesNotThrow(() => MaterialPackResolver.Validate(new[] { pack }, configuration, _root));
            configuration.ResultFx.Groups.Add(pack.GroupReference("results"));
            Assert.That(() => MaterialPackResolver.Validate(new[] { pack }, configuration, _root),
                Throws.InstanceOf<InvalidDataException>().With.Message.Contains("合计 209.4 MB，上限 192 MB"));
        }

        [Test]
        public async Task CaptureBlocksWritesUntilReleaseAndBackupRestoresCompleteState()
        {
            var pack = await _store.ImportAsync(SAMPLE);
            var selection = new MaterialAudioSelection { Groups = { pack.GroupReference("holds") } };
            _store.SaveSelection(selection, 1);
            var captured = _store.Capture(out _, out _, out _, out _, out _, out _, out _, out _, out _);
            try
            {
                Assert.Throws<MaterialPackBusyException>(() => _store.SaveSelection(new MaterialAudioSelection(), 2));
                Assert.Throws<MaterialPackBusyException>(() => _store.Uninstall(pack.PackId, pack.Digest, 2));
                Assert.That(captured.Single(x => x.Slot == "audio.long").Source, Is.EqualTo(selection.Groups[0]));
            }
            finally { _store.Release(); }
            _store.SaveSelection(new MaterialAudioSelection(), 2);
            File.WriteAllText(Path.Combine(_root, "state.json"), "{");
            var recovered = new MaterialPackStore(_root).List();
            Assert.That(recovered.Revision, Is.EqualTo(2));
            Assert.That(recovered.Audio.Groups, Is.EqualTo(selection.Groups));
        }

        [Test]
        public async Task OldAudioStateAndMixedPackSelectionsSurviveIndependentChanges()
        {
            var audio = await _store.ImportAsync(SAMPLE);
            string clicks = audio.GroupReference("clicks");
            _store.SaveSelection(new MaterialAudioSelection { Groups = { clicks } }, 1);
            string index = Path.Combine(_root, "state.json");
            var legacy = JObject.Parse(File.ReadAllText(index));
            legacy.Remove("Combo");
            legacy.Remove("Judgment");
            legacy.Remove("HitFx");
            legacy.Remove("Notes");
            legacy.Remove("Lane");
            legacy.Remove("Background");
            legacy.Remove("Hud");
            legacy.Remove("ResultFx");
            foreach (var group in legacy["Installed"][0]["Groups"].Cast<JObject>())
            {
                group.Remove("Sprites");
                group.Remove("Category");
            }
            File.WriteAllText(index, legacy.ToString());
            _store = new MaterialPackStore(_root);
            Assert.That(_store.Resolve(_store.List().Audio).Single(x => x.Slot == "audio.tap").Source, Is.EqualTo(clicks));
            Assert.That(_store.List().Notes.Groups, Is.Empty);
            Assert.That(_store.List().Lane.Groups, Is.Empty);
            Assert.That(_store.List().Background.Groups, Is.Empty);
            Assert.That(_store.List().Hud.Groups, Is.Empty);
            Assert.That(_store.List().ResultFx.Groups, Is.Empty);
            var mixed = await _store.ImportAsync(MixedPack());
            var result = new MaterialGroupSelection { Groups = { mixed.GroupReference("results") } };
            _store.SaveResultFxSelection(result, _store.List().Revision);
            _store = new MaterialPackStore(_root);
            Assert.That(_store.ResolveResultFx(_store.List().ResultFx).Single(b => b.Slot == "resultFx.clear.layout").Source, Is.EqualTo(result.Groups[0]));
            Assert.Throws<InvalidDataException>(() => _store.ResolveHitFx(result));
            var hud = new MaterialGroupSelection { Groups = { mixed.GroupReference("overlay") } };
            _store.SaveHudSelection(hud, _store.List().Revision);
            _store = new MaterialPackStore(_root);
            Assert.That(_store.ResolveHud(_store.List().Hud).Single(x => x.Slot == "hud.score.layout").Source, Is.EqualTo(hud.Groups[0]));
            Assert.Throws<InvalidDataException>(() => _store.ResolveLane(hud));
            var combo = new MaterialGroupSelection { Groups = { mixed.GroupReference("numbers") } };
            Assert.Throws<InvalidDataException>(() => _store.ResolveCombo(new MaterialGroupSelection { Groups = { clicks } }));
            _store.SaveComboSelection(combo, _store.List().Revision);
            var judgment = new MaterialGroupSelection { Groups = { mixed.GroupReference("labels") } };
            Assert.Throws<InvalidDataException>(() => _store.ResolveJudgment(combo));
            _store.SaveJudgmentSelection(judgment, _store.List().Revision);
            _store = new MaterialPackStore(_root);
            Assert.That(_store.ResolveJudgment(_store.List().Judgment).Single(x => x.Slot == "judgment.perfect").Source,
                Is.EqualTo(judgment.Groups[0]));
            Assert.That(_store.List().Combo.Groups, Is.EqualTo(combo.Groups));
            var effects = new MaterialGroupSelection { Groups = { mixed.GroupReference("effects") } };
            _store.SaveHitFxSelection(effects, _store.List().Revision);
            _store = new MaterialPackStore(_root);
            Assert.That(_store.ResolveHitFx(_store.List().HitFx).Single(x => x.Slot == "hitFx.lane.tap").Source, Is.EqualTo(effects.Groups[0]));
            Assert.That(_store.List().Judgment.Groups, Is.EqualTo(judgment.Groups));
            Assert.That(_store.ResolveCombo(combo).Single(x => x.Slot == "combo.digit.1").Source, Is.EqualTo(combo.Groups[0]));
            Assert.That(_store.List().Audio.Groups, Is.EqualTo(new[] { clicks }));
            var notes = new MaterialGroupSelection { Groups = { mixed.GroupReference("keys") } };
            Assert.Throws<InvalidDataException>(() => _store.ResolveNotes(effects));
            _store.SaveNotesSelection(notes, _store.List().Revision);
            _store = new MaterialPackStore(_root);
            Assert.That(_store.ResolveNotes(_store.List().Notes).Single(x => x.Slot == "notes.notes_0").Source, Is.EqualTo(notes.Groups[0]));
            var lane = new MaterialGroupSelection { Groups = { mixed.GroupReference("track") } };
            Assert.Throws<InvalidDataException>(() => _store.ResolveLane(notes));
            _store.SaveLaneSelection(lane, _store.List().Revision);
            _store = new MaterialPackStore(_root);
            Assert.That(_store.ResolveLane(_store.List().Lane).Single(x => x.Slot == "lane.base").Source, Is.EqualTo(lane.Groups[0]));
            var background = new MaterialGroupSelection { Groups = { mixed.GroupReference("backdrop") } };
            Assert.Throws<InvalidDataException>(() => _store.ResolveBackground(lane));
            _store.SaveBackgroundSelection(background, _store.List().Revision);
            _store = new MaterialPackStore(_root);
            Assert.That(_store.ResolveBackground(_store.List().Background).Source, Is.EqualTo(background.Groups[0]));
            _store.Uninstall(mixed.PackId, mixed.Digest, _store.List().Revision);
            var state = new MaterialPackStore(_root).List();
            Assert.That(state.Combo.Groups, Is.Empty);
            Assert.That(state.Judgment.Groups, Is.Empty);
            Assert.That(state.HitFx.Groups, Is.Empty);
            Assert.That(state.Notes.Groups, Is.Empty);
            Assert.That(state.Lane.Groups, Is.Empty);
            Assert.That(state.Hud.Groups, Is.Empty);
            Assert.That(state.ResultFx.Groups, Is.Empty);
            Assert.That(state.Background.Groups, Is.Empty);
            Assert.That(state.Audio.Groups, Is.EqualTo(new[] { clicks }));
        }

        [TestCase("rect")]
        [TestCase("pivot")]
        [TestCase("scale")]
        [TestCase("oversized")]
        [TestCase("truncated")]
        [TestCase("layout")]
        [TestCase("opacity")]
        [TestCase("size")]
        [TestCase("category")]
        [TestCase("removedJudgment")]
        [TestCase("effectScale")]
        [TestCase("effectTemplateRange")]
        [TestCase("effectTemplateCategory")]
        [TestCase("effectTemplateType")]
        [TestCase("trailLayout")]
        [TestCase("noteBounds")]
        [TestCase("lineRect")]
        [TestCase("noteSlot")]
        [TestCase("laneSlot")]
        [TestCase("backgroundFit")]
        [TestCase("backgroundJacketFile")]
        [TestCase("backgroundSize")]
        [TestCase("laneSize")]
        [TestCase("hudSlot")]
        [TestCase("hudBorder")]
        [TestCase("resultLayout")]
        [TestCase("resultLoop")]
        [TestCase("resultAnchor")]
        [TestCase("resultUnknown")]
        [TestCase("hudLayout")]
        [TestCase("hudRingRect")]
        [TestCase("lanePosition")]
        [TestCase("sequenceFrame")]
        [TestCase("sequenceLoop")]
        public async Task InvalidSpriteGroupCannotReplaceExistingPack(string fault)
        {
            var good = await _store.ImportAsync(SAMPLE);
            try { await _store.ImportAsync(MixedPack(fault)); Assert.Fail("应拒绝 " + fault); }
            catch (InvalidDataException) { }
            Assert.That(_store.List().Installed.Single().Digest, Is.EqualTo(good.Digest));
        }

        private string MixedPack(string fault = null, Action<JObject> edit = null)
        {
            string path = Repack(json =>
            {
                var manifest = JObject.Parse(json);
                var sprite = new JObject { ["file"] = "glyph.png" };
                if (fault == "rect") sprite["rect"] = new JArray(0, 1, int.MaxValue, 1);
                if (fault == "pivot") sprite["pivot"] = new JArray(-1, 0);
                if (fault == "scale") sprite["scale"] = new JArray(1, 0);
                if (fault == "opacity") sprite["opacity"] = .5f;
                if (fault == "size") sprite["size"] = new JArray(100, -1);
                ((JArray)manifest["groups"]).Add(new JObject { ["id"] = "numbers",
                    ["layout"] = new JObject { ["scale"] = new JArray(1, fault == "layout" ? 0 : 1) },
                    ["category"] = fault == "category" ? "audio" : "combo",
                    ["slots"] = new JObject { ["combo.digit.1"] = sprite } });
                ((JArray)manifest["groups"]).Add(new JObject { ["id"] = "labels", ["category"] = "judgment",
                    ["slots"] = new JObject { [fault == "removedJudgment" ? "judgment.justPerfect" : "judgment.perfect"] =
                        new JObject { ["file"] = "glyph.png", ["position"] = new JArray(0, 0) } } });
                ((JArray)manifest["groups"]).Add(new JObject { ["id"] = "effects", ["category"] = "hitFx",
                    ["slots"] = new JObject { [fault == "trailLayout" ? "hitFx.critical.aura.trail" : "hitFx.lane.tap"] =
                        new JObject { ["file"] = "glyph.png", ["scale"] = new JArray(fault == "effectScale" ? -1 : 2, 1) } } });
                if (fault == "effectTemplateRange") manifest["groups"].Last["templateSet"] = 3;
                if (fault == "effectTemplateCategory") manifest["groups"].First["templateSet"] = 1;
                if (fault == "effectTemplateType") manifest["groups"].Last["templateSet"] = "2";
                if (fault is "sequenceFrame" or "sequenceLoop")
                {
                    var layer = new JObject { ["file"] = "glyph.png", ["frames"] = new JArray(new JObject
                        { ["rect"] = new JArray(0, 0, fault == "sequenceFrame" ? 3 : 2, 2), ["durationMs"] = 50 }) };
                    if (fault == "sequenceLoop") layer["loopFrameRange"] = new JArray(0, 1);
                    manifest["groups"].Last["slots"]["hitFx.lane.tap"] = new JObject { ["kind"] = "sequence", ["layers"] = new JArray(layer) };
                }
                var key = new JObject { ["file"] = "glyph.png", ["rect"] = new JArray(.5, .25, fault == "noteBounds" ? 2 : 1, 1) };
                string slot = fault switch { "lineRect" => "notes.line.long", "noteSlot" => "notes.notes_7", _ => "notes.notes_0" };
                ((JArray)manifest["groups"]).Add(new JObject { ["id"] = "keys", ["category"] = "notes", ["slots"] = new JObject { [slot] = key } });
                var lane = new JObject { ["file"] = "glyph.png", ["size"] = new JArray(100, fault == "laneSize" ? 0 : 200),
                    ["position"] = new JArray(0, fault == "lanePosition" ? 8193 : -200) };
                ((JArray)manifest["groups"]).Add(new JObject { ["id"] = "track", ["category"] = "lane",
                    ["slots"] = new JObject { [fault == "laneSlot" ? "lane.mask" : "lane.base"] = lane } });
                var resultLayer = new JObject { ["file"] = "glyph.png", ["anchor"] = fault == "resultAnchor" ? "hit" : "center",
                    ["frames"] = new JArray(new JObject { ["rect"] = new JArray(0, 0, 2, 2), ["durationMs"] = 50 }) };
                if (fault == "resultLoop") resultLayer["loopFrameRange"] = new JArray(0, 1);
                ((JArray)manifest["groups"]).Add(new JObject { ["id"] = "results", ["category"] = "resultFx",
                    ["slots"] = new JObject { ["resultFx.clear.layout"] = new JObject { ["scale"] = new JArray(1, fault == "resultLayout" ? 0 : 2) },
                        [fault == "resultUnknown" ? "resultFx.unknown" : "resultFx.clear"] = new JObject { ["kind"] = "sequence", ["layers"] = new JArray(resultLayer) } } });
                var hud = new JObject { ["hud.score.layout"] = new JObject { ["scale"] = new JArray(1, fault == "hudLayout" ? 0 : 1) },
                    [fault == "hudSlot" ? "hud.life.unknown" : "hud.life.pause"] = new JObject { ["file"] = "glyph.png",
                        ["border"] = new JArray(1, 0, fault == "hudBorder" ? 2 : 0, 0) } };
                if (fault == "hudRingRect") hud["hud.countdown.1.ring"] = new JObject { ["file"] = "glyph.png", ["rect"] = new JArray(0, 0, 1, 1) };
                ((JArray)manifest["groups"]).Add(new JObject { ["id"] = "overlay", ["category"] = "hud", ["slots"] = hud });
                var bg = new JObject { ["type"] = fault == "backgroundJacketFile" ? "jacket" : "image",
                    ["file"] = "glyph.png", ["fit"] = fault == "backgroundFit" ? "invalid" : "contain",
                    ["size"] = new JArray(1080, fault == "backgroundSize" ? 0 : 720) };
                ((JArray)manifest["groups"]).Add(new JObject { ["id"] = "backdrop", ["category"] = "background",
                    ["layers"] = new JArray(bg, new JObject { ["type"] = "jacket" }) });
                edit?.Invoke(manifest);
                return manifest.ToString();
            });
            var tex = new UnityEngine.Texture2D(2, 2, UnityEngine.TextureFormat.RGBA32, false);
            byte[] bytes;
            try { bytes = UnityEngine.ImageConversion.EncodeToPNG(tex); }
            finally { UnityEngine.Object.DestroyImmediate(tex); }
            if (fault == "oversized") bytes[16] = 127;
            if (fault == "truncated") Array.Resize(ref bytes, 33);
            using var zip = ZipFile.Open(path, ZipArchiveMode.Update);
            if (fault == "external")
            {
                using (var writer = new StreamWriter(zip.CreateEntry("role.model3.json").Open()))
                    writer.Write(@"{""FileReferences"":{""Moc"":""role.moc3"",""Textures"":[""glyph.png""]}}");
                using (var moc = zip.CreateEntry("role.moc3").Open()) moc.Write(new byte[] { 77, 79, 67, 51 }, 0, 4);
            }
            using var output = zip.CreateEntry("glyph.png").Open();
            output.Write(bytes, 0, bytes.Length);
            return path;
        }

        private string Repack(Func<string, string> edit = null, string fault = null)
        {
            string path = Path.Combine(_root, Guid.NewGuid().ToString("N") + ".zip");
            using var input = ZipFile.OpenRead(SAMPLE);
            using var output = ZipFile.Open(path, ZipArchiveMode.Create);
            foreach (var item in input.Entries.Reverse())
            {
                using var src = item.Open();
                using var dst = output.CreateEntry(item.FullName, CompressionLevel.NoCompression).Open();
                if (item.FullName == "pack.json" && edit != null)
                {
                    using var reader = new StreamReader(src);
                    byte[] bytes = Encoding.UTF8.GetBytes(edit(reader.ReadToEnd()));
                    dst.Write(bytes, 0, bytes.Length);
                }
                else if (fault == "InvalidWave" && item.FullName == "sound/click.wav") dst.WriteByte(1);
                else src.CopyTo(dst);
            }
            if (fault == "Case") output.CreateEntry("SOUND/click.wav");
            if (fault == "Traversal") output.CreateEntry("../escape.wav");
            return path;
        }
    }
}
