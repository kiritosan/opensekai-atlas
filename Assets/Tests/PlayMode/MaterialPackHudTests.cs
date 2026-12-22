using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Threading;
using CriWare;
using Cysharp.Threading.Tasks;
using Newtonsoft.Json;
using NUnit.Framework;
using OpenSekai.App.Playback;
using OpenSekai.App.UI;
using OpenSekai.Shared.Playback;
using OpenSekai.Shared.Settings;
using OpenSekai.Infrastructure.Packages;
using OpenSekai.MaterialPacks;
using Sekai;
using Sekai.Core.Live;
using Sekai.Live;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace OpenSekai.Tests.PlayMode
{
    public sealed class MaterialPackHudTests
    {
        [UnityTest]
        public IEnumerator ResultVoiceAndPortraitStartAutomatically() => UniTask.ToCoroutine(async () =>
        {
            string directory = Environment.GetEnvironmentVariable("ATLAS_EXTERNAL_COMPANION_DIR");
            if (string.IsNullOrEmpty(directory) || !File.Exists(Path.Combine(directory, "konoha.zip")))
                Assert.Ignore("External result voice fixture is local.");
            var shared = typeof(MaterialPackStore).GetField("_shared", BindingFlags.Static | BindingFlags.NonPublic);
            var previous = shared.GetValue(null);
            var settings = LiveSettingsStore.Shared.Load();
            var saved = (settings.CompanionVoiceEnabled, settings.CompanionResultVoice, settings.CompanionResultVisible, settings.CompanionVoiceVolume);
            string root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N").Substring(0, 16));
            Directory.CreateDirectory(root);
            var cover = new GameObject("Cover", typeof(RectTransform));
            ResultCompanion partner = null;
            try
            {
                var store = new MaterialPackStore(root);
                var packs = await store.ImportSelectionAsync(Path.Combine(directory, "konoha.zip"), CancellationToken.None);
                var pack = packs.Single();
                var outfit = pack.Groups.First(g => g.Provides(MaterialHudSlots.COMPANION_IDLE));
                var config = new MaterialPackConfiguration();
                config.Hud.Overrides[MaterialHudSlots.COMPANION_IDLE] = pack.GroupReference(outfit.Id);
                store.SaveConfiguration(config, store.List().Revision);
                shared.SetValue(null, store);
                settings.CompanionVoiceEnabled = settings.CompanionResultVoice = settings.CompanionResultVisible = true;
                settings.CompanionVoiceVolume = 1;
                partner = new ResultCompanion((RectTransform)cover.transform);
                var result = new PlayResult(PlayResultKind.Completed, false, "", "Stage", 1, default);
                partner.Bind(result, null);
                var voice = typeof(ResultCompanion).GetField("_announcement", BindingFlags.Instance | BindingFlags.NonPublic);
                var task = (System.Threading.Tasks.Task<CompanionVoice>)voice.GetValue(partner);
                Assert.NotNull(task);
                var played = await task;
                Assert.IsNotNull(played, "The audio system did not start the result clip.");
                Assert.IsTrue(played.Events.Any(e => e >= 10 && e <= 14));
                var panel = cover.transform.Find("Partner");
                for (int i = 0; i < 600 && !panel.gameObject.activeSelf; i++) await UniTask.NextFrame();
                Assert.IsTrue(panel.gameObject.activeSelf);
                var portrait = panel.Find("Portrait").GetComponent<UnityEngine.UI.RawImage>();
                Assert.IsNotNull(portrait.texture);
                var stage = (CompanionStage)typeof(ResultCompanion)
                    .GetField("_stage", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(partner);
                await UniTask.NextFrame();
                Assert.IsTrue(stage.ShowingModel);
                Assert.AreEqual(played.Clip, stage.LastVoice);
                if (outfit.Id == "role.konoha.konoha-kiskil-lilla")
                    StringAssert.StartsWith("Clear ", stage.MotionInfo);
                partner.Bind(result, null);
                Assert.IsTrue(panel.gameObject.activeSelf);
                Assert.AreSame(task, voice.GetValue(partner));
                partner.Close();
                Assert.IsNull(voice.GetValue(partner));
            }
            finally
            {
                partner?.Close();
                Object.Destroy(cover);
                shared.SetValue(null, previous);
                (settings.CompanionVoiceEnabled, settings.CompanionResultVoice, settings.CompanionResultVisible, settings.CompanionVoiceVolume) = saved;
                Directory.Delete(root, true);
            }
        });

        [UnityTest]
        public IEnumerator LayoutAndDynamicGlyphsSurviveRetryAndFallback() => Exercise(false);

        [UnityTest]
        public IEnumerator UpstreamZipDrivesTheGameplayHud() => Exercise(true);

        [Test]
        public void CompanionPrioritizesBreaksAndResultsAndResetsBetweenTakes()
        {
            var state = new LiveCompanionState();
            state.Combo(49);
            Assert.That(state.Pose, Is.EqualTo(LiveCompanionPose.Idle));
            state.Combo(51);
            Assert.That(state.Pose, Is.EqualTo(LiveCompanionPose.Celebrate));
            state.Life(25, 100);
            state.Combo(0);
            Assert.That(state.Pose, Is.EqualTo(LiveCompanionPose.Break));
            state.Paused = true;
            state.Advance(2f);
            Assert.That(state.Pose, Is.EqualTo(LiveCompanionPose.Break));
            state.Paused = false;
            state.Advance(1f);
            state.Life(30, 100);
            Assert.That(state.Pose, Is.EqualTo(LiveCompanionPose.LowLife));
            state.Life(33, 100);
            Assert.That(state.Pose, Is.EqualTo(LiveCompanionPose.Idle));

            state.Reset(110);
            state.Combo(111);
            Assert.That(state.Pose, Is.EqualTo(LiveCompanionPose.Idle));
            state.Combo(150);
            Assert.That(state.Pose, Is.EqualTo(LiveCompanionPose.Celebrate));
            state.Result(LiveResultAnimationType.AllPerfect);
            state.Combo(0);
            state.Advance(5f);
            Assert.That(state.Pose, Is.EqualTo(LiveCompanionPose.AllPerfect));
            state.Reset();
            Assert.That(state.Pose, Is.EqualTo(LiveCompanionPose.Idle));
        }

        [Test]
        public void MissingModelCannotFallBackToAnIdleSprite()
        {
            var root = new GameObject("Missing model");
            try
            {
                var skin = new LiveHudSkin();
                skin.BindCompanionModel(new MaterialSpriteSlot(), null);
                Assert.IsNull(LiveCompanionView.Create(root.transform, skin));
            }
            finally { Object.DestroyImmediate(root); }
        }

        [UnityTest]
        public IEnumerator ExternalCubismPacksSwapModelsAndVoiceGroups() => UniTask.ToCoroutine(async () =>
        {
            string directory = Environment.GetEnvironmentVariable("ATLAS_EXTERNAL_COMPANION_DIR");
            if (string.IsNullOrEmpty(directory) || !Directory.Exists(directory))
                Assert.Ignore("External Cubism models are local fixtures.");
            var archives = Directory.GetFiles(directory, "*.zip");
            Assert.That(archives.Length, Is.GreaterThanOrEqualTo(2));
            // Cubism file paths include two SHA-256 hashes. Leave headroom for Windows MAX_PATH.
            string root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N").Substring(0, 16));
            Directory.CreateDirectory(root);
            var store = new MaterialPackStore(root);
            var view = Object.Instantiate(Resources.Load<GameObject>("live/view/FrontUIView")).GetComponent<LiveFrontView>();
            var target = new RenderTexture(360, 240, 24, RenderTextureFormat.ARGB32);
            const BindingFlags FIELDS = BindingFlags.Instance | BindingFlags.NonPublic;
            var camera = (Camera)typeof(LiveFrontView).GetField("frontViewCamera", FIELDS).GetValue(view);
            var companionField = typeof(LiveFrontView).GetField("_companion", FIELDS);
            try
            {
                view.enabled = false;
                camera.targetTexture = target;
                // Isolate the model. An opaque lane hides small poses and unrelated HUD
                // animations can otherwise pass a pixel difference check on their own.
                foreach (var renderer in view.GetComponentsInChildren<Renderer>(true)) renderer.enabled = false;
                var imported = new List<InstalledMaterialPack>();
                foreach (string path in archives) imported.AddRange(await store.ImportSelectionAsync(path, CancellationToken.None));
                foreach (var pack in imported)
                foreach (var group in pack.Groups.Where(g => g.Provides(MaterialHudSlots.COMPANION_IDLE)))
                {
                    var selection = new MaterialPackConfiguration();
                    selection.Hud.Overrides[MaterialHudSlots.COMPANION_IDLE] = pack.GroupReference(group.Id);
                    var bindings = store.Bind(selection);
                    var prep = new MaterialAudioPreparation(bindings, null);
                    try
                    {
                        var diagnostics = new List<string>();
                        await prep.PrepareAsync(diagnostics, CancellationToken.None);
                        Assert.That(diagnostics, Is.Empty, group.Id);
                        Assert.That(prep.Hud.CompanionAsset, Is.Not.Null);
                        Assert.That(prep.Hud.CompanionFiles, Is.Not.Empty);
                        view.SetupHud(prep.Hud, null, prep.Audio);
                        var companion = (LiveCompanionView)companionField.GetValue(view);
                        Assert.That(companion, Is.Not.Null, group.Id);
                        companion.Place(camera, camera.pixelRect);
                        var model = view.GetComponentInChildren<LiveCompanionModel>();
                        Assert.That(model, Is.Not.Null, group.Id);
                        Assert.That(model.Supported, Is.True, group.Id);
                        companion.Draw(.12f);
                        await UniTask.DelayFrame(2);
                        var idle = CaptureCompanion(camera, target);
                        companion.Combo(49);
                        companion.Combo(50);
                        companion.Draw(0f);
                        companion.Draw(Mathf.Min(.65f, model.ReactionDuration(LiveCompanionPose.Celebrate) * .5f));
                        await UniTask.DelayFrame(2);
                        bool crew = prep.Hud.CompanionAsset.ResultsOnly;
                        Assert.That(companion.State.Pose, Is.EqualTo(crew ? LiveCompanionPose.Idle : LiveCompanionPose.Celebrate));
                        // Some long intros hold the first pose. Still require visible motion.
                        int changed = ChangedPixels(idle, CaptureCompanion(camera, target));
                        for (int step = 0; changed <= 8 && step < 6; step++)
                        {
                            companion.Draw(.5f);
                            await UniTask.DelayFrame(2);
                            changed = ChangedPixels(idle, CaptureCompanion(camera, target));
                        }
                        Assert.That(changed, Is.GreaterThan(8), group.Id);
                        Assert.IsFalse(bindings.Audio.Any(b => b.Source != null && MaterialPackAudio.CompanionSlots.Contains(b.Slot)));
                        var original = prep.Hud.CompanionAsset;
                        if (group.Id == "role.konoha.konoha-kiskil-lilla" && pack.Version == "8.0.0")
                        {
                            Assert.IsNotEmpty(original.Triggers);
                            companion.ConfigureStages(CompanionPerformanceMode.Fixed, 0);
                            Assert.IsTrue(companion.PreviewNextStage());
                            companion.Draw(24f);
                            var sampled = model.GetType().GetField("_sampled", FIELDS);
                            var clips = (Dictionary<string, AnimationClip>)model.GetType().GetField("_performances", FIELDS).GetValue(model);
                            var performance = clips[original.Triggers.Single(t => t.Stage == 1).Steps[0].Motion];
                            Assert.IsNotNull(performance);
                            Assert.AreSame(performance, sampled.GetValue(model));
                            companion.Draw(18f);
                            Assert.AreNotSame(performance, sampled.GetValue(model));
                            Assert.AreEqual(1, companion.CurrentStage);
                        }
                        if (original.SceneMotions.Length > 0)
                        {
                            for (int stage = 0; stage <= original.IdleStages.Length; stage++)
                            {
                                view.SetupHud(null, null);
                                await UniTask.NextFrame();
                                Assert.IsTrue(prep.Hud.SelectSceneActions(stage), group.Id);
                                Assert.AreSame(original.SpeechAt(stage), prep.Hud.CompanionAsset.SpeechAt(0));
                                prep.Hud.HoldResult = true;
                                view.SetupHud(prep.Hud, null, prep.Audio);
                                var result = (LiveCompanionView)companionField.GetValue(view);
                                Assert.IsNotNull(result, group.Id);
                                result.Place(camera, camera.pixelRect);
                                Assert.IsFalse(result.ContinuousIdle);
                                foreach (var pose in new[] { LiveCompanionPose.Clear, LiveCompanionPose.FullCombo,
                                    LiveCompanionPose.AllPerfect, LiveCompanionPose.Failure })
                                {
                                    result.Preview(pose, 0);
                                    result.Draw(15f);
                                    await UniTask.NextFrame();
                                    Assert.AreEqual(pose, result.State.Pose, group.Id);
                                }
                                Debug.Log($"ATLAS_SCENE_VERIFIED {group.Id} stage={stage}");
                            }
                        }
                        Debug.Log("ATLAS_EXTERNAL_COMPANION_VERIFIED " + group.Id);
                    }
                    finally
                    {
                        view.SetupHud(null, null);
                        prep.Hud?.Dispose();
                        prep.Audio.Dispose();
                    }
                    await UniTask.NextFrame();
                }
            }
            finally
            {
                camera.targetTexture = null;
                Object.Destroy(target);
                Object.Destroy(view.gameObject);
                Directory.Delete(root, true);
            }
        });

        private static Color32[] CaptureCompanion(Camera camera, RenderTexture texture, string output = null)
        {
            var request = new RenderPipeline.StandardRequest { destination = texture };
            Assert.That(RenderPipeline.SupportsRenderRequest(camera, request), Is.True);
            RenderPipeline.SubmitRenderRequest(camera, request);
            var before = RenderTexture.active;
            var image = new Texture2D(texture.width, texture.height, TextureFormat.RGBA32, false);
            try
            {
                RenderTexture.active = texture;
                image.ReadPixels(new Rect(0, 0, texture.width, texture.height), 0, 0);
                image.Apply();
                if (!string.IsNullOrEmpty(output)) File.WriteAllBytes(output, image.EncodeToPNG());
                return image.GetPixels32();
            }
            finally
            {
                RenderTexture.active = before;
                Object.Destroy(image);
            }
        }

        private static bool PixelChanged(Color32 a, Color32 b) =>
            Math.Abs(a.r - b.r) + Math.Abs(a.g - b.g) + Math.Abs(a.b - b.b) > 36;

        private static int ChangedPixels(Color32[] before, Color32[] after) =>
            before.Zip(after, PixelChanged).Count(changed => changed);

        private static IEnumerator Exercise(bool upstream) => UniTask.ToCoroutine(async () =>
        {
            string sample = Path.GetFullPath("LocalPacks/upstream-hud/32c91d9/upstream-hud.zip");
            if (upstream && (!Application.isEditor || !File.Exists(sample)))
                Assert.Ignore("The upstream HUD is a local editor fixture.");
            string root = Path.Combine(Application.temporaryCachePath, Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            var store = new MaterialPackStore(root);
            var boot = new FreeLiveBootData(1, "master", 0);
            var view = Object.Instantiate(Resources.Load<GameObject>("live/view/FrontUIView")).GetComponent<LiveFrontView>();
            Transform Node(string key) => view.transform.Find(MaterialHudSlots.Nodes[key]);
            SpriteRenderer Part(string key) => Node(key).GetComponent<SpriteRenderer>();
            var pause = Part("hud.life.pause");
            int baseOrder = Part("hud.score.base").sortingOrder;
            var original = pause.sprite;
            var oldPosition = pause.transform.localPosition;
            var oldScale = Node("hud.life.layout").localScale;
            var life = view.GetComponentInChildren<LifeView>(true);
            var ring = Node("hud.countdown.3.ring").GetComponent<ParticleSystemRenderer>();
            var ringScale = ring.transform.localScale;
            var block = new MaterialPropertyBlock();
            try
            {
                var pack = await store.ImportAsync(upstream ? sample : Generate(root));
                var group = pack.Groups.Single();
                store.SaveHudSelection(new MaterialGroupSelection { Groups = { pack.GroupReference(group.Id) } }, store.List().Revision);
                var prep = new MaterialAudioPreparation(new MaterialPackStore(root));
                boot.HudSkin = prep.Hud;
                boot.MaterialAudio = prep.Audio;
                var diagnostics = new List<string>();
                await prep.PrepareAsync(diagnostics, CancellationToken.None);
                Assert.That(diagnostics, Is.Empty);
                for (int retry = 0; retry < 2; retry++)
                {
                    view.SetupHud(boot.HudSkin, null);
                    Assert.That(Part("hud.score.base").sortingOrder, Is.LessThan(Part("hud.score.gaugeBase").sortingOrder));
                    var score = new LiveScore { totalScore = 232, rank = ScoreRank.C };
                    view.ScoreView.UpdateScore(ref score, 23);
                    life.Excute(123);
                    foreach (var slot in group.Sprites.Where(p => MaterialHudSlots.Nodes.ContainsKey(p.Key)
                        && !MaterialHudSlots.IsLayout(p.Key) && !MaterialHudSlots.IsRing(p.Key)))
                        Assert.That(Part(slot.Key).sprite.name, Is.EqualTo(slot.Key));
                    var spec = group.Sprites["hud.life.pause"];
                    Assert.That(pause.size.x, Is.EqualTo(spec.Size[0] * (spec.Scale?[0] ?? 1f) / 108f).Within(.0001f));
                    Assert.That(pause.transform.localPosition.x, Is.EqualTo(spec.Position[0] / 108f).Within(.0001f));
                    Assert.That(Node("hud.life.layout").localScale.x, Is.EqualTo(oldScale.x * group.Sprites["hud.life.layout"].Scale[0]).Within(.0001f));
                    var cells = Node("hud.score.digit.layout").GetComponentsInChildren<SpriteRenderer>(true);
                    Assert.That(cells[0].sprite.name, Is.EqualTo("hud.score.digit.2"));
                    Assert.That(cells[2].sprite, Is.SameAs(cells[0].sprite));
                    Assert.That(cells[2].transform.localPosition.x, Is.LessThan(cells[0].transform.localPosition.x));
                    var gauge = Part("hud.life.damageGauge");
                    Assert.That(gauge.size.x, Is.EqualTo(group.Sprites["hud.life.damageGauge"].Size[0] / 108f * .123f).Within(.0001f));
                    Assert.That(gauge.transform.parent.localScale, Is.EqualTo(Vector3.one));
                    var label = view.ScoreView.transform.Find("ScoreBase/RankBase/ScoreRankText").GetComponent<SpriteRenderer>();
                    Assert.That(label.sprite.name, Is.EqualTo("hud.score.rankLabel.C"));
                    score.rank = ScoreRank.S;
                    score.totalScore = 131;
                    view.ScoreView.UpdateScore(ref score, 0);
                    Assert.That(label.sprite.name, upstream ? Is.EqualTo("hud.score.rankLabel.S") : Is.Not.EqualTo("hud.score.rankLabel.C"));
                    Assert.That(cells[0].sprite.name, Is.Not.EqualTo("hud.score.digit.2"));
                    ring.GetPropertyBlock(block);
                    Assert.That(block.GetTexture("_MainTex"), Is.Not.Null);
                    if (!upstream)
                    {
                        Assert.That(ring.transform.localScale.x, Is.EqualTo(ringScale.x * 6).Within(.0001f));
                        Assert.That(ring.transform.localScale.y, Is.EqualTo(ringScale.y * 12).Within(.0001f));
                    }
                    life.ShowSkip(() => { });
                    Assert.That(Part("hud.life.skip").gameObject.activeSelf, Is.True);
                    life.HideSkip();
                }
                view.SetupHud(null, null);
                Assert.That(Part("hud.score.base").sortingOrder, Is.EqualTo(baseOrder));
                Assert.That(ring.transform.localScale, Is.EqualTo(ringScale));
                Assert.That(pause.sprite, Is.SameAs(original));
                Assert.That(pause.transform.localPosition, Is.EqualTo(oldPosition));
                Assert.That(Node("hud.life.layout").localScale, Is.EqualTo(oldScale));
                ring.GetPropertyBlock(block);
                Assert.That(block.GetTexture("_MainTex"), Is.Null);
            }
            finally
            {
                Object.Destroy(view.gameObject);
                boot.ReleaseMaterialAudio();
                Directory.Delete(root, true);
            }
        });

        private static string Generate(string root)
        {
            var texture = new Texture2D(4, 4);
            var png = texture.EncodeToPNG();
            Object.Destroy(texture);
            var graphic = new { file = "hud.png", size = new[] { 216, 54 }, position = new[] { -20, 42 } };
            var slots = new Dictionary<string, object>
            {
                ["hud.score.gaugeBase"] = graphic,
                ["hud.countdown.layout"] = new { scale = new[] { 3, 4 } },
                ["hud.life.pause"] = graphic, ["hud.life.damageGauge"] = graphic,
                ["hud.score.digit.2"] = graphic, ["hud.score.rankLabel.C"] = graphic,
                ["hud.life.layout"] = new { scale = new[] { 2, 1 } },
                ["hud.countdown.3.ring"] = new { file = "hud.png", scale = new[] { 2, 3 } }
            };
            var group = new Dictionary<string, object> { ["id"] = "overlay", ["category"] = "hud", ["slots"] = slots };
            var manifest = new { schemaVersion = 1, packId = "test.hud", version = "1", groups = new[] { group } };
            string path = Path.Combine(root, "hud.zip");
            using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
            using (var writer = new StreamWriter(zip.CreateEntry("pack.json").Open())) writer.Write(JsonConvert.SerializeObject(manifest));
            using var stream = zip.CreateEntry("hud.png").Open();
            stream.Write(png, 0, png.Length);
            return path;
        }
    }
}
