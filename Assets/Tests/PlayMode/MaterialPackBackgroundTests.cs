using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading;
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
using UnityEngine.TestTools;
using UnityEngine.Video;
using Object = UnityEngine.Object;

namespace OpenSekai.Tests.PlayMode
{
    public sealed class MaterialPackBackgroundTests
    {
        [Test]
        public void MovieAndJacketUseIndependentBrightnessDuringTheIntroFade()
        {
            var host = new GameObject("Background brightness test");
            host.SetActive(false);
            try
            {
                var controller = host.AddComponent<BaseLiveController>();
                var settings = new LiveSettingData { Brightness = .4f, MovieBrightness = .7f };
                typeof(BaseLiveController).GetProperty(nameof(controller.Settings)).SetValue(controller, settings);
                var views = LiveViewFactory.Create(null, host.transform);
                var front = views.OfType<LiveFrontView>().Single();
                var background = views.OfType<Background2DView>().Single();
                front.Setup(controller);
                var material = front.transform.Find("Background").GetComponent<Renderer>().sharedMaterial;
                const System.Reflection.BindingFlags FLAGS = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
                var fade = typeof(LiveFrontView).GetMethod("SetBackgroundFade", FLAGS);
                var movieMode = typeof(Background2DView).GetMethod("SetMovieModeActive", FLAGS);

                fade.Invoke(front, new object[] { .5f });
                Assert.That(material.color.r, Is.EqualTo(.2f).Within(.001f));
                movieMode.Invoke(background, new object[] { true });
                Assert.That(material.color.r, Is.EqualTo(.5f).Within(.001f), "The movie quad already applies its own brightness.");
                movieMode.Invoke(background, new object[] { false });
                Assert.That(material.color.r, Is.EqualTo(.2f).Within(.001f), "Fallback must preserve the current intro fade.");
            }
            finally
            {
                Object.Destroy(host);
            }
        }

        [UnityTest]
        public IEnumerator StageAnimationResumesWhenMotionIsEnabledForTheNextPlay()
        {
            var host = new GameObject("Stage motion test");
            host.SetActive(false);
            var controller = host.AddComponent<BaseLiveController>();
            var settings = new LiveSettingData { LiveBackgroundId = LiveStages.DEEP_SPACE, LiveBackgroundMotion = false };
            typeof(BaseLiveController).GetProperty(nameof(controller.Settings)).SetValue(controller, settings);
            var target = RenderTexture.GetTemporary(64, 36, 24);
            typeof(BaseLiveController).GetProperty(nameof(controller.BackgroundTexture)).SetValue(controller, target);
            var view = Object.Instantiate(Resources.Load<GameObject>("live/view/Background2DView")).GetComponent<Background2DView>();
            var background = view.GetComponentsInChildren<SpriteRenderer>(true).Single(r => r.name == "Background");
            try
            {
                view.Setup(controller);
                view.OnLoad();
                yield return null;
                Assert.That(background.sharedMaterial.GetFloat("_StageTime"), Is.EqualTo(LiveStages.STILL_TIME));

                settings.LiveBackgroundMotion = true;
                view.Setup(controller);
                view.OnLoad();
                yield return null;
                var material = background.sharedMaterial;
                Assert.That(material.GetFloat("_StageTime"), Is.GreaterThan(LiveStages.STILL_TIME));

                view.Pause();
                float pausedTime = material.GetFloat("_StageTime");
                yield return null;
                Assert.That(material.GetFloat("_StageTime"), Is.EqualTo(pausedTime));
                view.Resume(0f);
                yield return null;
                Assert.That(material.GetFloat("_StageTime"), Is.GreaterThan(pausedTime));
            }
            finally
            {
                foreach (var camera in view.GetComponentsInChildren<Camera>(true)) camera.targetTexture = null;
                RenderTexture.ReleaseTemporary(target);
                Object.Destroy(view.gameObject);
                Object.Destroy(host);
            }
        }

        [UnityTest]
        public IEnumerator PackMotionUsesTheLiveSettingAndPauses() => UniTask.ToCoroutine(async () =>
        {
            string root = Path.Combine(Application.temporaryCachePath, Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            var host = new GameObject("Pack motion test");
            host.SetActive(false);
            var controller = host.AddComponent<BaseLiveController>();
            var boot = new FreeLiveBootData(1, "master", 0);
            var settings = new LiveSettingData { LiveBackgroundMotion = true };
            typeof(BaseLiveController).GetProperty(nameof(controller.BootData)).SetValue(controller, boot);
            typeof(BaseLiveController).GetProperty(nameof(controller.Settings)).SetValue(controller, settings);
            var view = Object.Instantiate(Resources.Load<GameObject>("live/view/Background2DView")).GetComponent<Background2DView>();
            try
            {
                string zip = Path.Combine(root, "motion.zip");
                using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
                {
                    using (var writer = new StreamWriter(archive.CreateEntry("pack.json").Open()))
                        writer.Write(@"{
                            ""schemaVersion"":1,""packId"":""test.motion"",""version"":""1"",
                            ""groups"":[{""id"":""petals"",""category"":""background"",""layers"":[
                                {""type"":""image"",""file"":""picture.png"",""size"":[170,170],
                                ""extensions"":{""opensekai.motion"":{""period"":3,""orbit"":[70,120],""roll"":12}}}
                            ]}]
                        }");
                    using var image = archive.CreateEntry("picture.png").Open();
                    byte[] png = MakePng(Color.green);
                    image.Write(png, 0, png.Length);
                }
                var store = new MaterialPackStore(root);
                var pack = await store.ImportAsync(zip);
                store.SaveBackgroundSelection(new MaterialGroupSelection { Groups = { pack.GroupReference("petals") } }, store.List().Revision);
                var prep = new MaterialAudioPreparation(new MaterialPackStore(root));
                boot.MaterialAudio = prep.Audio;
                boot.BackgroundSkin = prep.Background;
                await prep.PrepareAsync(new List<string>(), CancellationToken.None);
                view.Setup(controller);
                view.OnLoad();
                var petal = view.transform.Find("Background layers/background.layers.0/background.layers.0");
                Assert.That(petal, Is.Not.Null);
                Vector3 initial = petal.localPosition;
                await UniTask.Delay(TimeSpan.FromSeconds(.15), ignoreTimeScale: true);
                Assert.That(Vector3.Distance(initial, petal.localPosition), Is.GreaterThan(.005f));

                view.Pause();
                Vector3 paused = petal.localPosition;
                await UniTask.Delay(TimeSpan.FromSeconds(.15), ignoreTimeScale: true);
                Assert.That(petal.localPosition, Is.EqualTo(paused));
                view.Resume(0);
                await UniTask.Delay(TimeSpan.FromSeconds(.15), ignoreTimeScale: true);
                Assert.That(Vector3.Distance(paused, petal.localPosition), Is.GreaterThan(.005f));

                settings.LiveBackgroundMotion = false;
                view.Setup(controller);
                view.OnLoad();
                petal = view.transform.Find("Background layers").GetComponentsInChildren<SpriteRenderer>(true)
                    .SingleOrDefault(r => r.gameObject.activeSelf)?.transform;
                await UniTask.NextFrame();
                // Setup destroys the previous composition at frame end.
                petal = view.transform.Find("Background layers/background.layers.0/background.layers.0");
                Assert.That(petal, Is.Not.Null);
                Assert.That(petal.localPosition, Is.EqualTo(Vector3.zero));
                await UniTask.Delay(TimeSpan.FromSeconds(.15), ignoreTimeScale: true);
                Assert.That(petal.localPosition, Is.EqualTo(Vector3.zero));
            }
            finally
            {
                boot.ReleaseMaterialAudio();
                Object.Destroy(view.gameObject);
                if (controller.BackgroundTexture != null)
                {
                    foreach (var camera in view.GetComponentsInChildren<Camera>(true)) camera.targetTexture = null;
                    controller.BackgroundTexture.Release();
                    Object.Destroy(controller.BackgroundTexture);
                }
                Object.Destroy(host);
                Directory.Delete(root, true);
            }
        });

        [UnityTest]
        public IEnumerator ShopStageReplacesOnlyThePacksBottomLayer() => UniTask.ToCoroutine(async () =>
        {
            string root = Path.Combine(Application.temporaryCachePath, Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            var store = new MaterialPackStore(root);
            var boot = new FreeLiveBootData(1, "master", 0) { TemporaryJacketData = MakePng(Color.magenta) };
            var host = new GameObject("Stage under pack test");
            host.SetActive(false);
            var controller = host.AddComponent<BaseLiveController>();
            typeof(BaseLiveController).GetProperty(nameof(controller.BootData)).SetValue(controller, boot);
            var settings = new LiveSettingData { LiveBackgroundId = LiveStages.DEEP_SPACE, LiveBackgroundMotion = true };
            typeof(BaseLiveController).GetProperty(nameof(controller.Settings)).SetValue(controller, settings);
            var view = Object.Instantiate(Resources.Load<GameObject>("live/view/Background2DView")).GetComponent<Background2DView>();
            var camera = view.GetComponentsInChildren<Camera>(true).Single(c => c.name == "jacketCamera");
            try
            {
                var pack = await store.ImportAsync(MakeZip(root));
                store.SaveBackgroundSelection(new MaterialGroupSelection { Groups = { pack.GroupReference(pack.Groups.Single().Id) } }, store.List().Revision);
                var prep = new MaterialAudioPreparation(new MaterialPackStore(root));
                boot.MaterialAudio = prep.Audio;
                boot.BackgroundSkin = prep.Background;
                await prep.PrepareAsync(new List<string>(), CancellationToken.None);
                view.Setup(controller);
                view.OnLoad();

                Assert.That(camera.transform.parent.gameObject.activeSelf, Is.False, "the pack's scene is drawn, not the built-in one");
                var custom = view.transform.Find("Background layers");
                var drawn = custom.GetComponentsInChildren<SpriteRenderer>(true);
                Assert.That(drawn.Select(r => r.name), Is.EquivalentTo(new[]
                {
                    "background.stage", "background.layers.1", "background.layers.2", "background.layers.3"
                }), "the stage stands in for the bottom picture; the cover and the frame stay");
                var stage = drawn.Single(r => r.name == "background.stage");
                Assert.That(stage.sharedMaterial.HasProperty("_StageTime"), Is.True);

                var frame = ReadFrame(controller.BackgroundTexture);
                Assert.That(frame.GetPixel(frame.width / 2, frame.height / 2).g, Is.GreaterThan(.9f), "the pack's frame is in front");
                Assert.That(frame.GetPixel(1, frame.height / 2).b, Is.LessThan(.5f), "the pack's blue bottom picture is gone");
                Object.Destroy(frame);

                float before = stage.sharedMaterial.GetFloat("_StageTime");
                await UniTask.NextFrame();
                await UniTask.NextFrame();
                Assert.That(stage.sharedMaterial.GetFloat("_StageTime"), Is.GreaterThan(before), "the stage keeps moving under the pack");
            }
            finally
            {
                boot.ReleaseMaterialAudio();
                Object.Destroy(view.gameObject);
                if (controller.BackgroundTexture != null)
                {
                    camera.targetTexture = null;
                    controller.BackgroundTexture.Release();
                    Object.Destroy(controller.BackgroundTexture);
                }
                Object.Destroy(host);
                Directory.Delete(root, true);
            }
        });

        [UnityTest]
        public IEnumerator MovingStageRedrawsTheBackgroundUntilPaused([Values(false, true)] bool withPack) => UniTask.ToCoroutine(async () =>
        {
            string root = Path.Combine(Application.temporaryCachePath, Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            var boot = new FreeLiveBootData(1, "master", 0) { TemporaryJacketData = MakePng(Color.magenta) };
            var host = new GameObject("Stage redraw test");
            host.SetActive(false);
            var controller = host.AddComponent<BaseLiveController>();
            typeof(BaseLiveController).GetProperty(nameof(controller.BootData)).SetValue(controller, boot);
            var settings = new LiveSettingData { LiveBackgroundId = LiveStages.ORBIT_TUNNEL, LiveBackgroundMotion = true };
            typeof(BaseLiveController).GetProperty(nameof(controller.Settings)).SetValue(controller, settings);
            var view = Object.Instantiate(Resources.Load<GameObject>("live/view/Background2DView")).GetComponent<Background2DView>();
            try
            {
                if (withPack)
                {
                    var store = new MaterialPackStore(root);
                    var pack = await store.ImportAsync(MakeZip(root));
                    store.SaveBackgroundSelection(new MaterialGroupSelection { Groups = { pack.GroupReference(pack.Groups.Single().Id) } }, store.List().Revision);
                    var prep = new MaterialAudioPreparation(new MaterialPackStore(root));
                    boot.MaterialAudio = prep.Audio;
                    boot.BackgroundSkin = prep.Background;
                    await prep.PrepareAsync(new List<string>(), CancellationToken.None);
                }
                view.Setup(controller);
                view.OnLoad();
                Assert.That(view.transform.Find("Background layers") != null, Is.EqualTo(withPack));

                // The stage's clock is not enough: it once ran on while no camera drew the pack's scene.
                Assert.That(await ChangedPixels(), Is.GreaterThan(0), "the moving stage is drawn again");
                view.Pause();
                Assert.That(await ChangedPixels(), Is.Zero, "a paused stage stands still");
                view.Resume(0f);
                Assert.That(await ChangedPixels(), Is.GreaterThan(0), "the stage is drawn again after a pause");
            }
            finally
            {
                boot.ReleaseMaterialAudio();
                foreach (var camera in view.GetComponentsInChildren<Camera>(true)) camera.targetTexture = null;
                Object.Destroy(view.gameObject);
                if (controller.BackgroundTexture != null)
                {
                    controller.BackgroundTexture.Release();
                    Object.Destroy(controller.BackgroundTexture);
                }
                Object.Destroy(host);
                Directory.Delete(root, true);
            }

            async UniTask<int> ChangedPixels()
            {
                await UniTask.DelayFrame(2);
                var first = ReadFrame(controller.BackgroundTexture);
                await UniTask.Delay(TimeSpan.FromSeconds(.5), ignoreTimeScale: true);
                var second = ReadFrame(controller.BackgroundTexture);
                var before = first.GetPixels32();
                var after = second.GetPixels32();
                Object.Destroy(first);
                Object.Destroy(second);
                return before.Where((color, i) => Diff(color, after[i]) > 3).Count();
            }
        });

        [UnityTest]
        public IEnumerator OrderedImagesAndSongJacketsSurviveMissingArtAndRetry() => Exercise(false);

        [UnityTest]
        public IEnumerator UpstreamCompositionMatchesOriginalWithJacketsAndMasks() => Exercise(true);

        private static IEnumerator Exercise(bool upstream) => UniTask.ToCoroutine(async () =>
        {
            string folder = Path.GetFullPath("LocalPacks/upstream-background/32c91d9");
            string sample = Path.Combine(folder, "upstream-background.zip");
            if (upstream && (!Application.isEditor || !File.Exists(sample)))
                Assert.Ignore("The upstream background is a local editor fixture.");
            string root = Path.Combine(upstream ? folder : Application.temporaryCachePath, Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            var store = new MaterialPackStore(root);
            var boot = new FreeLiveBootData(1, "master", 0) { TemporaryJacketData = MakePng(Color.magenta, upstream), MusicCategory = MusicCategory.mv_2d };
            var host = new GameObject("Background test controller");
            host.SetActive(false);
            var controller = host.AddComponent<BaseLiveController>();
            typeof(BaseLiveController).GetProperty(nameof(controller.BootData)).SetValue(controller, boot);
            var view = Object.Instantiate(Resources.Load<GameObject>("live/view/Background2DView")).GetComponent<Background2DView>();
            var renderers = view.GetComponentsInChildren<SpriteRenderer>(true);
            var movie = renderers.Single(r => r.name == "Movie");
            var camera = view.GetComponentsInChildren<Camera>(true).Single(c => c.name == "jacketCamera");
            var diagnostics = new List<string>();
            try
            {
                string video = Path.Combine(folder, "validation.mp4");
                if (!upstream && Application.isEditor && File.Exists(video))
                    SetVideo();
                var pack = await store.ImportAsync(upstream ? sample : MakeZip(root));
                var selection = new MaterialGroupSelection { Groups = { pack.GroupReference(pack.Groups.Single().Id) } };
                store.SaveBackgroundSelection(selection, store.List().Revision);
                await Load();
                Assert.That(diagnostics, Is.Empty);
                Assert.That(movie.gameObject.activeSelf, Is.False);
                Assert.That(camera.transform.parent.gameObject.activeSelf, Is.False);
                var custom = view.transform.Find("Background layers");
                var planes = custom.GetComponentsInChildren<SpriteRenderer>(true).OrderBy(r => r.sortingOrder).ToArray();
                Assert.That(planes.Length, Is.EqualTo(upstream ? 16 : 4));
                Assert.That(view.GetComponentInChildren<VideoPlayer>(true), Is.Null);
                view.Retry();
                view.MusicPlaybackStart(0);
                view.OnUpdate(1);
                if (upstream)
                {
                    Assert.That(custom.GetComponentsInChildren<SpriteMask>(true).Length, Is.EqualTo(pack.Groups.Single().Background.Layers.Sum(l => l.Masks?.Length ?? 0)));
                    CompareUpstream(folder, view, custom.GetComponentInChildren<Camera>(true));
                }
                else
                {
                    var packed = ReadFrame(controller.BackgroundTexture);
                    var center = packed.GetPixel(packed.width / 2, packed.height / 2);
                    Assert.That(center.g, Is.GreaterThan(.9f));
                    Assert.That(center.r, Is.LessThan(.1f));
                    var outside = packed.GetPixel(1, packed.height / 2);
                    Assert.That(outside.b, Is.GreaterThan(.9f));
                    Object.Destroy(packed);
                    Assert.That(planes[1].sprite, Is.SameAs(planes[3].sprite));
                    var plane = planes[2].transform;
                    var compositionCamera = custom.GetComponentInChildren<Camera>(true);
                    // The pack defines a 1080-high canvas at 16:9. Narrower screens keep its width and see more height.
                    float viewHeight = 1080f * Mathf.Max(1f, Sekai.Core.SekaiCameraAspect.TargetAspect / compositionCamera.aspect);
                    Vector2 canvas = new Vector2(viewHeight * compositionCamera.aspect, viewHeight);
                    Vector2 position = compositionCamera.WorldToViewportPoint(plane.position);
                    CheckVector(position, Vector2.one * .5f + new Vector2(108, -54) / canvas);
                    var bounds = planes[2].sprite.bounds;
                    Vector2 ProjectCorner(Vector2 corner) => compositionCamera.WorldToViewportPoint(plane.TransformPoint(corner));
                    CheckVector(ProjectCorner(bounds.max) - ProjectCorner(bounds.min), new Vector2(972, 216) / canvas);
                    var oldTexture = planes[2].sprite.texture;
                    boot.ReleaseMaterialAudio();
                    await UniTask.NextFrame();
                    Assert.That(oldTexture == null, Is.True);
                    string installed = Directory.GetFiles(Path.Combine(root, "installed"), "full.png", SearchOption.AllDirectories).Single();
                    File.WriteAllBytes(installed, new byte[] { 0 });
                    await Load();
                    Assert.That(diagnostics.Single(), Does.Contain("background.layers.2"));
                    var fallback = ReadFrame(controller.BackgroundTexture);
                    Assert.That(fallback.GetPixel(fallback.width / 2, fallback.height / 2).r, Is.GreaterThan(.9f));
                    Object.Destroy(fallback);
                }
                boot.ReleaseMaterialAudio();
                boot.CustomMusicScorePath = null;
                store.SaveBackgroundSelection(new MaterialGroupSelection(), store.List().Revision);
                await Load();
                Assert.That(boot.BackgroundSkin, Is.Null);
                Assert.That(camera.transform.parent.gameObject.activeSelf, Is.True);
                var builtIn = camera.transform.parent;
                Assert.That(builtIn.Find("Left"), Is.Null);
                Assert.That(builtIn.Find("Right"), Is.Null);
                var jackets = renderers.Where(r => r.name == "Jacket").ToArray();
                Assert.That(jackets.Select(r => r.transform.parent.name), Is.EquivalentTo(new[] { "Main", "Bottom" }));
                Assert.That(jackets.All(r => r.gameObject.activeSelf && r.sprite != null), Is.True);
                if (!upstream)
                {
                    boot.ReleaseMaterialAudio();
                    string coverZip = Path.Combine(root, "cover.zip");
                    using (var archive = ZipFile.Open(coverZip, ZipArchiveMode.Create))
                    using (var writer = new StreamWriter(archive.CreateEntry("pack.json").Open()))
                        writer.Write(JsonConvert.SerializeObject(new { schemaVersion = 1, packId = "test.cover", version = "1",
                            groups = new[] { new { id = "cover", category = "background", layers = new[] { new { type = "jacket", fit = "contain" } } } } }));
                    var cover = await store.ImportAsync(coverZip);
                    store.SaveBackgroundSelection(new MaterialGroupSelection { Groups = { cover.GroupReference("cover") } }, store.List().Revision);
                    await Load();
                    var frame = ReadFrame(controller.BackgroundTexture);
                    Assert.That(frame.GetPixel(frame.width / 2, frame.height / 2).r, Is.GreaterThan(.9f));
                    if (frame.width > frame.height)
                        Assert.That(frame.GetPixel(0, frame.height / 2).r, Is.LessThan(.1f));
                    Object.Destroy(frame);
                    boot.ReleaseMaterialAudio();
                    boot.TemporaryJacketData = null;
                    await Load();
                    Assert.That(camera.transform.parent.gameObject.activeSelf, Is.True);
                }
                if (upstream && File.Exists(video))
                {
                    SetVideo();
                    boot.MusicData = null;
                    foreach (var choice in new[] { new MaterialGroupSelection(), selection })
                    {
                        boot.ReleaseMaterialAudio();
                        store.SaveBackgroundSelection(choice, store.List().Revision);
                        await Load();
                        var player = movie.GetComponent<VideoPlayer>();
                        Assert.That(player, Is.Not.Null);
                        Assert.That(camera.transform.parent.gameObject.activeSelf, Is.False);
                        view.MusicStart(0);
                        float timeout = Time.realtimeSinceStartup + 10;
                        while ((!player.isPrepared || player.width != player.targetTexture.width) && Time.realtimeSinceStartup < timeout)
                            await UniTask.NextFrame();
                        Assert.That(player.isPrepared, Is.True);
                        Assert.That(player.targetTexture.width, Is.EqualTo((int)player.width));
                        view.MusicPlaybackStart(0);
                        await UniTask.Delay(TimeSpan.FromSeconds(1), ignoreTimeScale: true);
                        string mode = choice.Groups.Count == 0 ? "builtin" : "pack";
                        File.WriteAllText(Path.Combine(folder, "mv-" + mode + ".txt"), $"frame={player.frame}, playing={player.isPlaying}, frames={player.frameCount}");
                        var movieCam = view.GetComponentsInChildren<Camera>(true).Single(c => c.name == "movieCamera");
                        Assert.That(movieCam.enabled, Is.True);
                        Assert.That(movieCam.targetTexture, Is.SameAs(controller.BackgroundTexture));
                        movieCam.Render();
                        var movieFrame = ReadFrame(controller.BackgroundTexture);
                        File.WriteAllBytes(Path.Combine(folder, "mv-" + mode + ".png"), movieFrame.EncodeToPNG());
                        var colors = movieFrame.GetPixels32();
                        Object.Destroy(movieFrame);
                        Assert.That(colors.Max(c => c.r) - colors.Min(c => c.r), Is.GreaterThan(64), "The movie surface must contain the decoded test pattern.");
                        view.OnUnload();
                    }
                }

                void SetVideo()
                {
                    File.Copy(video, Path.Combine(root, "video.mp4"));
                    File.WriteAllText(Path.Combine(root, "manifest.json"), JsonConvert.SerializeObject(new { id = "bg", videoFileName = "video.mp4" }));
                    boot.CustomMusicScorePath = root;
                }
            }
            finally
            {
                boot.ReleaseMaterialAudio();
                Object.Destroy(view.gameObject);
                if (controller.BackgroundTexture != null)
                {
                    camera.targetTexture = null;
                    controller.BackgroundTexture.Release();
                    Object.Destroy(controller.BackgroundTexture);
                }
                Object.Destroy(host);
                Directory.Delete(root, true);
            }

            async System.Threading.Tasks.Task Load()
            {
                var prep = new MaterialAudioPreparation(new MaterialPackStore(root));
                boot.MaterialAudio = prep.Audio;
                boot.BackgroundSkin = prep.Background;
                await prep.PrepareAsync(diagnostics, CancellationToken.None);
                view.Setup(controller);
                view.OnLoad();
            }
        });

        private static void CompareUpstream(string folder, Background2DView view, Camera camera)
        {
            // The reference was captured from the pinned upstream prefab with all six jacket surfaces.
            var reference = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            var previousTarget = camera.targetTexture;
            float previousAspect = camera.aspect;
            float previousFov = camera.fieldOfView;
            bool wasActive = view.gameObject.activeSelf;
            RenderTexture target = null;
            Texture2D actual = null;
            try
            {
                Assert.That(reference.LoadImage(File.ReadAllBytes(Path.Combine(folder, "reference.png"))), Is.True);
                target = RenderTexture.GetTemporary(reference.width, reference.height, 24, RenderTextureFormat.ARGB32);
                view.gameObject.SetActive(true);
                camera.targetTexture = target;
                camera.aspect = (float)reference.width / reference.height;
                // The scene was fitted to the screen: take back the 16:9 field of view and fit it to the reference.
                float targetAspect = Sekai.Core.SekaiCameraAspect.TargetAspect;
                float baseFov = previousAspect < targetAspect
                    ? 2f * Mathf.Atan(Mathf.Tan(.5f * previousFov * Mathf.Deg2Rad) * previousAspect / targetAspect) * Mathf.Rad2Deg
                    : previousFov;
                camera.fieldOfView = Sekai.Core.SekaiCameraAspect.CalculateVerticalFov(baseFov, camera.aspect);
                camera.ResetProjectionMatrix();
                UnityEngine.Rendering.SortingGroup.UpdateAllSortingGroups();
                camera.Render();
                actual = ReadFrame(target);
                File.WriteAllBytes(Path.Combine(folder, "pack-render.png"), actual.EncodeToPNG());
                var expected = reference.GetPixels32();
                var observed = actual.GetPixels32();
                int different = expected.Where((color, i) => Diff(color, observed[i]) > 3).Count();
                Assert.That(different, Is.LessThanOrEqualTo(expected.Length / 1000), "Pixels differing by more than 3/255");
            }
            finally
            {
                camera.targetTexture = previousTarget;
                camera.aspect = previousAspect;
                camera.fieldOfView = previousFov;
                view.gameObject.SetActive(wasActive);
                if (target != null) RenderTexture.ReleaseTemporary(target);
                Object.Destroy(actual);
                Object.Destroy(reference);
            }
        }

        private static int Diff(Color32 a, Color32 b) => Math.Max(Math.Abs(a.r - b.r), Math.Max(Math.Abs(a.g - b.g), Math.Abs(a.b - b.b)));

        private static Texture2D ReadFrame(RenderTexture target)
        {
            var old = RenderTexture.active;
            var texture = new Texture2D(target.width, target.height, TextureFormat.RGBA32, false);
            try
            {
                RenderTexture.active = target;
                texture.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0);
                texture.Apply();
                return texture;
            }
            finally { RenderTexture.active = old; }
        }

        private static void CheckVector(Vector2 actual, Vector2 expected) =>
            Assert.That(Vector2.Distance(actual, expected), Is.LessThan(.0001f));

        private static byte[] MakePng(Color color, bool pattern = false)
        {
            var texture = new Texture2D(8, 4, TextureFormat.RGBA32, false);
            texture.SetPixels(Enumerable.Range(0, 32).Select(i => pattern ? new Color(i % 8 / 7f, i / 8 / 3f, i % 3 / 2f, 1) : color).ToArray());
            texture.Apply();
            byte[] bytes = texture.EncodeToPNG();
            Object.Destroy(texture);
            return bytes;
        }

        private static string MakeZip(string root)
        {
            var layers = new object[]
            {
                new { type = "image", file = "base.png", fit = "cover" },
                new { type = "jacket", size = new[] { 200, 200 }, fit = "contain" },
                new { type = "image", file = "full.png", size = new[] { 648, 432 }, scale = new[] { 1.5f, .5f }, position = new[] { 108, -54 } },
                new { type = "jacket", size = new[] { 108, 108 }, position = new[] { -430, 0 } }
            };
            var manifest = new { schemaVersion = 1, packId = "test.background", version = "1",
                groups = new[] { new { id = "background", category = "background", preferVideo = false, layers } } };
            string path = Path.Combine(root, "background.zip");
            using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
            foreach (var pair in new[] { ("base.png", Color.blue), ("full.png", Color.green) })
            {
                var bytes = MakePng(pair.Item2);
                using var stream = zip.CreateEntry(pair.Item1).Open();
                stream.Write(bytes, 0, bytes.Length);
            }
            using var writer = new StreamWriter(zip.CreateEntry("pack.json").Open());
            writer.Write(JsonConvert.SerializeObject(manifest));
            return path;
        }
    }
}
