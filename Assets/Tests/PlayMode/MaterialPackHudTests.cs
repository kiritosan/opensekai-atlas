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

        [UnityTest]
        public IEnumerator IndependentCompanionUsesSelectedDisplayAndKeepsItsIdlePose() => UniTask.ToCoroutine(async () =>
        {
            string root = Path.Combine(Application.temporaryCachePath, Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            var store = new MaterialPackStore(root);
            var boot = new FreeLiveBootData(1, "master", 0);
            var view = Object.Instantiate(Resources.Load<GameObject>("live/view/FrontUIView")).GetComponent<LiveFrontView>();
            try
            {
                var mainHud = await store.ImportAsync(Generate(root));
                var companionPack = await store.ImportAsync(Generate(root, companion: true));
                var selection = new MaterialGroupSelection
                {
                    Groups = { mainHud.GroupReference(mainHud.Groups.Single().Id) },
                    Overrides = { [MaterialHudSlots.COMPANION_IDLE] = companionPack.GroupReference(companionPack.Groups.Single().Id) }
                };
                store.SaveHudSelection(selection, store.List().Revision);
                var prep = new MaterialAudioPreparation(new MaterialPackStore(root));
                boot.HudSkin = prep.Hud;
                boot.MaterialAudio = prep.Audio;
                var diagnostics = new List<string>();
                var spriteSettings = new LiveSettingData { CompanionDisplay = LiveSettingData.CompanionDisplayType.Sprites };
                await prep.PrepareAsync(diagnostics, CancellationToken.None, spriteSettings);
                Assert.That(diagnostics, Is.Empty);
                Assert.That(boot.HudSkin.CompanionModel, Is.EqualTo("missing-local-model"));

                const BindingFlags INSTANCE_FIELD = BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Public;
                var field = typeof(LiveFrontView).GetField("_companion", INSTANCE_FIELD);
                var liveRoot = view.transform.Find("LiveUI");
                var companion = LiveCompanionView.Create(liveRoot, boot.HudSkin, settings: spriteSettings);
                field.SetValue(view, companion);
                var renderer = view.transform.Find("LiveUI/Live companion").GetComponent<SpriteRenderer>();
                var camera = (Camera)typeof(LiveFrontView).GetField("frontViewCamera", INSTANCE_FIELD).GetValue(view);
                var area = camera.pixelRect;
                companion.Place(camera, area);
                Assert.That(renderer.enabled, Is.True);
                Assert.That(camera.WorldToViewportPoint(renderer.bounds.center).x, Is.GreaterThan(.75f));
                Assert.That(camera.WorldToScreenPoint(renderer.bounds.min).x, Is.GreaterThan(area.xMin));
                Assert.That(camera.WorldToScreenPoint(renderer.bounds.max).x, Is.LessThan(area.xMax));

                view.SetupScore(new LiveScore { combo = 49, life = 1000 });
                view.UpdateCombo(new LiveScore { combo = 50 });
                companion.Draw(0f);
                Assert.That(renderer.sprite.name, Is.EqualTo(MaterialHudSlots.COMPANION_CELEBRATE));
                view.UpdateCombo(new LiveScore { combo = 0 });
                companion.Draw(0f);
                Assert.That(companion.State.Pose, Is.EqualTo(LiveCompanionPose.Break));
                Assert.That(renderer.sprite.name, Is.EqualTo(MaterialHudSlots.COMPANION_IDLE));

                view.ClearPracticeFrame();
                companion.Draw(0f);
                Assert.That(companion.State.Pose, Is.EqualTo(LiveCompanionPose.Idle));
                companion.State.Result(LiveResultAnimationType.FullCombo);
                companion.Draw(0f);
                Assert.That(renderer.sprite.name, Is.EqualTo(MaterialHudSlots.COMPANION_CLEAR));
                Assert.That(renderer.sortingOrder, Is.EqualTo(short.MinValue));
                var settings = new LiveSettingData
                {
                    CompanionPositionX = 0f,
                    CompanionPositionY = 1f,
                    CompanionDisplay = LiveSettingData.CompanionDisplayType.Sprites,
                    CompanionLayer = LiveSettingData.CompanionLayerType.InFrontOfLane
                };
                using (var foreground = LiveCompanionView.Create(view.transform.Find("LiveUI"), boot.HudSkin, settings: settings))
                {
                    foreground.Place(camera, area);
                    var sprite = view.transform.Find("LiveUI").GetComponentsInChildren<SpriteRenderer>()
                        .Single(part => part.sortingOrder == short.MaxValue);
                    Assert.That(sprite.enabled, Is.True);
                    Assert.That(camera.WorldToViewportPoint(sprite.bounds.center).x, Is.LessThan(.5f));
                    Assert.That(camera.WorldToViewportPoint(sprite.bounds.center).y, Is.GreaterThan(.5f));
                }
                using (var modelOnly = LiveCompanionView.Create(liveRoot, boot.HudSkin,
                    settings: new LiveSettingData { CompanionDisplay = LiveSettingData.CompanionDisplayType.Model }))
                {
                    modelOnly.Place(camera, area);
                    modelOnly.Draw(.1f);
                    Assert.That(liveRoot.GetComponentsInChildren<SpriteRenderer>()
                        .Where(part => part.gameObject.name == "Live companion" && part != renderer)
                        .Any(part => part.enabled && part.sprite != null), Is.True);
                }
                view.SetupHud(null, null);
                Assert.That(field.GetValue(view), Is.Null);
            }
            finally
            {
                Object.Destroy(view.gameObject);
                boot.ReleaseMaterialAudio();
                Directory.Delete(root, true);
            }
        });

        [UnityTest]
        public IEnumerator LocalCakeModelRendersAndReactsThroughTheLiveHud() => UniTask.ToCoroutine(async () =>
        {
            string zip = Environment.GetEnvironmentVariable("ATLAS_CAKE_LIVE2D_ZIP");
            if (string.IsNullOrEmpty(zip) || !File.Exists(zip)) Assert.Ignore("The Cake model and pack are local fixtures.");

            string root = Path.Combine(Application.temporaryCachePath, Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            var store = new MaterialPackStore(root);
            var boot = new FreeLiveBootData(1, "master", 0);
            var view = Object.Instantiate(Resources.Load<GameObject>("live/view/FrontUIView")).GetComponent<LiveFrontView>();
            var target = new RenderTexture(720, 480, 24, RenderTextureFormat.ARGB32);
            try
            {
                var pack = await store.ImportAsync(zip);
                store.ApplyPreset(pack.PackId, pack.Digest, store.List().Revision);
                var prep = new MaterialAudioPreparation(new MaterialPackStore(root));
                boot.HudSkin = prep.Hud;
                boot.MaterialAudio = prep.Audio;
                var diagnostics = new List<string>();
                await prep.PrepareAsync(diagnostics, CancellationToken.None);
                Assert.That(diagnostics, Is.Empty);
                Assert.That(boot.HudSkin.CompanionModel, Is.EqualTo("cake-sweet"));

                const BindingFlags FIELDS = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
                view.enabled = false;
                view.SetupHud(boot.HudSkin, null, boot.MaterialAudio);
                var companion = (LiveCompanionView)typeof(LiveFrontView).GetField("_companion", FIELDS).GetValue(view);
                var camera = (Camera)typeof(LiveFrontView).GetField("frontViewCamera", FIELDS).GetValue(view);
                camera.targetTexture = target;
                camera.aspect = (float)target.width / target.height;
                companion.Place(camera, new Rect(0, 0, target.width, target.height));
                var model = view.GetComponentInChildren<LiveCompanionModel>();
                Assert.That(model, Is.Not.Null);
                Assert.That(model.transform.parent.GetComponent<SpriteRenderer>().enabled, Is.False);
                Assert.That(model.gameObject.layer, Is.EqualTo(view.transform.Find("LiveUI").gameObject.layer));
                Vector3 placement = camera.WorldToViewportPoint(model.transform.position);
                Assert.That(placement.x, Is.InRange(.80f, .92f), "Cake sits inside the right HUD area on a 3:2 display");
                Assert.That(placement.y, Is.InRange(.48f, .75f));
                bool hasVoices = boot.MaterialAudio.Contains(MaterialPackAudio.Cue(MaterialPackAudio.COMPANION_COMBO));
                var voiceField = typeof(LiveCompanionView).GetField("_voicePlayback", FIELDS);
                CriAtomExPlayback Voice() => (CriAtomExPlayback)voiceField.GetValue(companion);

                string idleCapture = Environment.GetEnvironmentVariable("ATLAS_CAKE_LIVE2D_IDLE_CAPTURE");
                if (!string.IsNullOrEmpty(idleCapture))
                {
                    await UniTask.DelayFrame(2);
                    CaptureCompanion(camera, target, idleCapture);
                }

                view.SetupScore(new LiveScore { combo = 49, life = 1000 });
                view.UpdateCombo(new LiveScore { combo = 50 });
                var comboVoice = Voice();
                if (hasVoices) Assert.That(comboVoice.id, Is.Not.Zero, "The Cake pack supplies a real combo voice");
                companion.Draw(0f);
                companion.Draw(.8f);
                companion.SetAlpha(0f);
                companion.Draw(0f);
                await UniTask.DelayFrame(2);
                var transparent = CaptureCompanion(camera, target);
                companion.SetAlpha(1f);
                companion.Draw(0f);
                await UniTask.DelayFrame(2);
                Assert.That(companion.State.Pose, Is.EqualTo(LiveCompanionPose.Celebrate));
                var celebrate = CaptureCompanion(camera, target,
                    Environment.GetEnvironmentVariable("ATLAS_CAKE_LIVE2D_CAPTURE"));
                Assert.That(ChangedPixels(transparent, celebrate), Is.GreaterThan(100));
                int[] visibleRows = Enumerable.Range(0, target.height).Where(row =>
                    Enumerable.Range((int)(target.width * .72f), target.width - (int)(target.width * .72f))
                        .Any(x => PixelChanged(transparent[row * target.width + x], celebrate[row * target.width + x])))
                    .ToArray();
                Assert.That(visibleRows, Is.Not.Empty);
                Assert.That(visibleRows.Last() - visibleRows.First() + 1, Is.GreaterThan(target.height * .25f),
                    "Cake should occupy more than a quarter of the screen height on a 3:2 display");

                // This fixed camera and motion frame put the eyelids and mouth inside this patch of the face.
                // The skin layer alone is light and almost uniform when drawn over the features.
                int facialPixels = 0;
                for (int y = 176; y < 188; y++)
                for (int x = 643; x < 659; x++)
                {
                    Color32 pixel = celebrate[(target.height - 1 - y) * target.width + x];
                    if (pixel.r is > 30 and < 144 && pixel.g is > 20 and < 135 && pixel.r - pixel.g > 7 && pixel.b > 40)
                        facialPixels++;
                }
                Assert.That(facialPixels, Is.GreaterThan(8), "The HUD must draw Cake's expression above the face base");

                view.UpdateCombo(new LiveScore { combo = 0 });
                if (hasVoices) Assert.That(Voice().id, Is.EqualTo(comboVoice.id), "A voice already playing is not interrupted");
                companion.Draw(0f);
                companion.Draw(.5f);
                await UniTask.DelayFrame(2);
                Assert.That(companion.State.Pose, Is.EqualTo(LiveCompanionPose.Break));
                Assert.That(ChangedPixels(celebrate, CaptureCompanion(camera, target)), Is.GreaterThan(50));

                view.ClearPracticeFrame();
                companion.Draw(0f);
                Assert.That(companion.State.Pose, Is.EqualTo(LiveCompanionPose.Idle));
                Assert.That(Voice().id, Is.Zero);
                if (hasVoices)
                {
                    Assert.That(comboVoice.GetStatus(), Is.EqualTo(CriAtomExPlayback.Status.Stop));
                    view.SetupScore(new LiveScore { combo = 20, life = 1000 });
                    view.UpdateCombo(new LiveScore { combo = 0 });
                    Assert.That(Voice().id, Is.Not.Zero, "A new take can play the original break voice");
                }
                camera.targetTexture = null;
            }
            finally
            {
                Object.Destroy(target);
                Object.Destroy(view.gameObject);
                boot.ReleaseMaterialAudio();
                Directory.Delete(root, true);
            }
        });

        [UnityTest]
        public IEnumerator ExternalCubismPacksSwapModelsAndVoiceGroups() => UniTask.ToCoroutine(async () =>
        {
            string directory = Environment.GetEnvironmentVariable("ATLAS_EXTERNAL_COMPANION_DIR");
            if (string.IsNullOrEmpty(directory) || !Directory.Exists(directory))
                Assert.Ignore("External Cubism models are local fixtures.");
            var archives = Directory.GetFiles(directory, "*-Atlas-External-Live2D-v2.0.zip");
            Assert.That(archives.Length, Is.GreaterThanOrEqualTo(2));
            string root = Path.Combine(Application.temporaryCachePath, Guid.NewGuid().ToString("N"));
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
                var imported = new List<InstalledMaterialPack>();
                foreach (string path in archives) imported.Add(await store.ImportAsync(path));
                foreach (var pack in imported)
                {
                    var group = pack.Groups.Single(g => g.Provides(MaterialHudSlots.COMPANION_IDLE));
                    var selection = new MaterialPackConfiguration();
                    selection.Hud.Overrides[MaterialHudSlots.COMPANION_IDLE] = pack.GroupReference(group.Id);
                    var bindings = store.Bind(selection);
                    var prep = new MaterialAudioPreparation(bindings, null);
                    try
                    {
                        var diagnostics = new List<string>();
                        await prep.PrepareAsync(diagnostics, CancellationToken.None);
                        Assert.That(diagnostics, Is.Empty, group.Id);
                        Assert.That(prep.Hud.CompanionModel, Is.Null);
                        Assert.That(prep.Hud.CompanionFiles, Is.Not.Empty);
                        view.SetupHud(prep.Hud, null, prep.Audio);
                        var companion = (LiveCompanionView)companionField.GetValue(view);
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
                        bool crew = MaterialAudioPreparation.IsCrew(pack.GroupReference(group.Id));
                        Assert.That(companion.State.Pose, Is.EqualTo(crew ? LiveCompanionPose.Idle : LiveCompanionPose.Celebrate));
                        Assert.That(ChangedPixels(idle, CaptureCompanion(camera, target)), Is.GreaterThan(8), group.Id);
                        string voice = group.Sprites[MaterialHudSlots.COMPANION_IDLE].CompanionVoiceGroup;
                        if (voice != null)
                        {
                            Assert.That(bindings.Audio.Where(b => b.Source != null).Select(b => b.Source),
                                Has.All.EqualTo(pack.GroupReference(voice)));
                            Assert.That(prep.Audio.Contains(MaterialPackAudio.Cue(MaterialPackAudio.COMPANION_COMBO)), Is.EqualTo(!crew));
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

        [UnityTest]
        public IEnumerator LocalCollectionBindsEachCharactersModelMotionAndVoice() => UniTask.ToCoroutine(async () =>
        {
            string zip = Environment.GetEnvironmentVariable("ATLAS_COMPANION_COLLECTION_ZIP");
            if (string.IsNullOrEmpty(zip) || !File.Exists(zip)) Assert.Ignore("The LAB collection is a local fixture.");
            string root = Path.Combine(Application.temporaryCachePath, Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            var store = new MaterialPackStore(root);
            var view = Object.Instantiate(Resources.Load<GameObject>("live/view/FrontUIView")).GetComponent<LiveFrontView>();
            var target = new RenderTexture(360, 240, 24, RenderTextureFormat.ARGB32);
            const BindingFlags FIELDS = BindingFlags.Instance | BindingFlags.NonPublic;
            var camera = (Camera)typeof(LiveFrontView).GetField("frontViewCamera", FIELDS).GetValue(view);
            var companionField = typeof(LiveFrontView).GetField("_companion", FIELDS);
            var voiceField = typeof(LiveCompanionView).GetField("_voicePlayback", FIELDS);
            try
            {
                var pack = await store.ImportAsync(zip);
                var groups = pack.Groups.Where(g => g.Provides(MaterialHudSlots.COMPANION_IDLE)).ToArray();
                Assert.That(groups, Has.Length.EqualTo(16));
                view.enabled = false;
                camera.targetTexture = target;
                camera.aspect = (float)target.width / target.height;
                foreach (var group in groups)
                {
                    string id = group.Id.Substring("companion-".Length);
                    var selection = new MaterialPackConfiguration();
                    selection.Hud.Overrides[MaterialHudSlots.COMPANION_IDLE] = pack.GroupReference(group.Id);
                    var bindings = store.Bind(selection);
                    var voices = bindings.Audio.Where(b => b.Source != null).ToArray();
                    Assert.That(voices, Has.Length.EqualTo(3), id);
                    Assert.That(voices.Select(b => b.Source), Has.All.EqualTo(pack.GroupReference("voice-" + id)), id);
                    var prep = new MaterialAudioPreparation(bindings, null);
                    try
                    {
                        var diagnostics = new List<string>();
                        await prep.PrepareAsync(diagnostics, CancellationToken.None);
                        Assert.That(diagnostics, Is.Empty, id);
                        Assert.That(prep.Hud.CompanionModel, Is.EqualTo(id));
                        view.SetupHud(prep.Hud, null, prep.Audio);
                        var companion = (LiveCompanionView)companionField.GetValue(view);
                        companion.Place(camera, new Rect(0f, 0f, target.width, target.height));
                        var model = view.GetComponentInChildren<LiveCompanionModel>();
                        Assert.That(model, Is.Not.Null, id);
                        Assert.That(model.ReactionDuration(LiveCompanionPose.Celebrate), Is.GreaterThan(0f), id);
                        Assert.That(model.ReactionDuration(LiveCompanionPose.Break), Is.GreaterThan(0f), id);
                        companion.Draw(.15f);
                        await UniTask.DelayFrame(2);
                        var idle = CaptureCompanion(camera, target);

                        view.SetupScore(new LiveScore { combo = 49, life = 1000 });
                        view.UpdateCombo(new LiveScore { combo = 50, life = 1000 });
                        Assert.That(((CriAtomExPlayback)voiceField.GetValue(companion)).id, Is.Not.Zero, id);
                        companion.Draw(0f);
                        companion.Draw(Mathf.Min(.55f, model.ReactionDuration(LiveCompanionPose.Celebrate) * .5f));
                        await UniTask.DelayFrame(2);
                        Assert.That(companion.State.Pose, Is.EqualTo(LiveCompanionPose.Celebrate), id);
                        Assert.That(ChangedPixels(idle, CaptureCompanion(camera, target)), Is.GreaterThan(8), id);

                        view.ClearPracticeFrame();
                        view.SetupScore(new LiveScore { combo = 20, life = 1000 });
                        view.UpdateCombo(new LiveScore { life = 1000 });
                        Assert.That(((CriAtomExPlayback)voiceField.GetValue(companion)).id, Is.Not.Zero, id + " break voice");
                        Debug.Log("ATLAS_COLLECTION_VERIFIED " + id);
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

        private static string Generate(string root, bool companion = false)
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
            if (companion)
            {
                var pose = new { file = "hud.png", size = new[] { 180, 240 } };
                group["extensions"] = new Dictionary<string, object>
                {
                    ["opensekai.companion"] = new Dictionary<string, object>
                    {
                        [MaterialHudSlots.COMPANION_IDLE] = pose,
                        [MaterialHudSlots.COMPANION_CELEBRATE] = pose,
                        [MaterialHudSlots.COMPANION_CLEAR] = pose
                    },
                    ["opensekai.companionModel"] = new { id = "missing-local-model" }
                };
            }
            var manifest = new { schemaVersion = 1, packId = "test.hud", version = "1", groups = new[] { group } };
            string path = Path.Combine(root, companion ? "companion.zip" : "hud.zip");
            using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
            using (var writer = new StreamWriter(zip.CreateEntry("pack.json").Open())) writer.Write(JsonConvert.SerializeObject(manifest));
            using var stream = zip.CreateEntry("hud.png").Open();
            stream.Write(png, 0, png.Length);
            return path;
        }
    }
}
