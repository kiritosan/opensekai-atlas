using OpenSekai.Shared.Playback;
using OpenSekai.MaterialPacks;
using System;
using System.IO;
using System.Threading;
using NUnit.Framework;
using Newtonsoft.Json.Linq;
using OpenSekai.App.Playback;
using OpenSekai.Infrastructure.Packages;
using OpenSekai.Infrastructure.Sonolus;
using OpenSekai.Shared.Packages;
using OpenSekai.Shared.Settings;
using Sekai;
using Sekai.Core;
using Sekai.Core.Live;
using Cysharp.Threading.Tasks;

namespace OpenSekai.Tests.EditMode
{
    /// <summary>
    /// The start path with its dependencies replaced: the boot rollback, the lock and the guards are
    /// exercised without the live scene, a screen manager or a real audio clip.
    /// </summary>
    public sealed class PlayServiceDependencyTests
    {
        private static readonly string _fixtureDirectory = Path.GetFullPath("Tools/fixtures/baseline_tap");

        private FakeSurface _surface;
        private FakeBootPublisher _boot;
        private FakeAudioRegistrar _audio;
        private FakeDeckSelection _deck;
        private FakePlayHistoryRecorder _playHistory;
        private IPlayHistoryRecorder _previousRecorder;
        private PlayService _service;
        private LiveSettingsStore _settings;
        private string _root;

        [SetUp]
        public void SetUp()
        {
            _surface = new FakeSurface();
            _boot = new FakeBootPublisher();
            _audio = new FakeAudioRegistrar { Result = true };
            _deck = new FakeDeckSelection { SelectedDeckId = 7 };
            _playHistory = new FakePlayHistoryRecorder();
            _previousRecorder = PlayHistoryRecorder.Current;
            _root = Path.Combine(Path.GetTempPath(), "OpenSekai-play-" + Guid.NewGuid().ToString("N"));
            _settings = new LiveSettingsStore(Path.Combine(_root, "settings.json"));
            var packages = new OpenSekai.Infrastructure.Packages.SongPackageManager(_root);
            _service = new PlayService(packages, _settings, _boot, _surface, _audio, _deck, _playHistory);
        }

        [TearDown]
        public void TearDown()
        {
            PlayHistoryRecorder.Current = _previousRecorder;
            if (Directory.Exists(_root)) Directory.Delete(_root, true);
        }

        [TestCase(600d, 700d)]
        [TestCase(-700d, -600d)]
        public async System.Threading.Tasks.Task PracticeOutsideSongIsRejectedBeforeSceneTransition(double start, double end)
        {
            var plan = new PracticePlan(start, end, new PracticeTemplate("range", new[] { PracticeStep.Play(1) }),
                (_, __) => { });
            var request = new PlayRequest(_fixtureDirectory, false, SceneManager.Scene.Library) { Practice = plan };
            var result = await _service.StartAsync(request, CancellationToken.None);
            Assert.That(result.Started, Is.False);
            Assert.That(result.Message, Does.Contain("片段"));
            Assert.That(_boot.PublishCount, Is.Zero);
            Assert.That(_audio.ReleaseCount, Is.EqualTo(1));
        }

        // A full-song practice opens with the song info page like an ordinary live (7a6f0e48); only the range picker skips it.
        [TestCase(PracticePlanKind.Practice, true)]
        [TestCase(PracticePlanKind.Pick, false)]
        [TestCase(PracticePlanKind.Clip, true)]
        public async System.Threading.Tasks.Task PracticeBootShowsTheStartEffectExceptForTheRangePicker(PracticePlanKind kind, bool showInfo)
        {
            var plan = new PracticePlan(0, 1, new PracticeTemplate("warmup", new[] { PracticeStep.Play(0.7f) }),
                (_, __) => { }, kind: kind);
            var request = new PlayRequest(_fixtureDirectory, false, SceneManager.Scene.Library) { Practice = plan };

            var started = await _service.StartAsync(request, CancellationToken.None);

            Assert.That(started.Started, Is.True, started.Message);
            var boot = (FreeLiveBootData)_boot.State.Boot;
            Assert.That(boot.Practice, Is.SameAs(plan));
            Assert.That(boot.CustomMusicScoreRanked, Is.False);
            Assert.That(boot.MusicData.PlayStartEffectEnabled, Is.EqualTo(showInfo));
            Assert.That(new LiveContext(boot, PlayMode.None, "attempt", "chart", 1, _playHistory).PlayHistory, Is.Null);
        }

        [Test]
        public async System.Threading.Tasks.Task MaterialSelectionFollowsTheBootAndReleasesOnFailedTransition()
        {
            var store = new OpenSekai.Infrastructure.Packages.MaterialPackStore(Path.Combine(_root, "material-packs"));
            var pack = await store.ImportAsync("Tools/fixtures/material-audio.zip");
            var selection = new MaterialAudioSelection { Groups = { pack.GroupReference("clicks") } };
            long revision = store.SaveSelection(selection, store.List().Revision);
            File.Delete(Path.Combine(_root, "material-packs", "installed", pack.PackId, pack.Digest, "sound/click.wav"));
            _service = new PlayService(new OpenSekai.Infrastructure.Packages.SongPackageManager(_root),
                _settings, _boot, _surface, _audio, _deck, _playHistory, () => store);
            _surface.FailOnPush = true;
            Assert.That((await _service.StartAsync(Request(), CancellationToken.None)).Started, Is.False);
            revision = store.SaveSelection(selection, revision);
            _surface.FailOnPush = false;
            var started = await _service.StartAsync(Request(), CancellationToken.None);
            Assert.That(started.Started, Is.True);
            Assert.That(string.Join(" ", started.MaterialPackDiagnostics), Does.Contain("audio.perfect"));
            var boot = (FreeLiveBootData)_boot.State.Boot;
            try
            {
                Assert.That(boot.MaterialAudio, Is.Not.Null);
                Assert.Throws<OpenSekai.Infrastructure.Packages.MaterialPackBusyException>(() => store.SaveSelection(selection, revision));
            }
            finally { boot.ReleaseMaterialAudio(); }
            Assert.That(store.SaveSelection(selection, revision), Is.GreaterThan(revision));
        }

        [Test]
        public async System.Threading.Tasks.Task TheResourcePackBuiltinSetsReachTheLiveSnapshotOnly()
        {
            var store = new OpenSekai.Infrastructure.Packages.MaterialPackStore(Path.Combine(_root, "material-packs"));
            var configuration = store.List().MixConfiguration();
            configuration.Builtin = new MaterialBuiltinSelection { Notes = 2, HitFx = 2 };
            store.SaveConfiguration(configuration, store.List().Revision);
            _service = new PlayService(new OpenSekai.Infrastructure.Packages.SongPackageManager(_root),
                _settings, _boot, _surface, _audio, _deck, _playHistory, () => store);

            var started = await _service.StartAsync(Request(), CancellationToken.None);

            Assert.That(started.Started, Is.True, started.Message);
            var boot = (FreeLiveBootData)_boot.State.Boot;
            try
            {
                Assert.That(boot.LiveSettingData.NoteSkinIndex, Is.EqualTo(1));
                Assert.That(boot.LiveSettingData.NoteEffect, Is.EqualTo(1));
                Assert.That(boot.LiveSettingData.NoteSeIndex, Is.Zero);
                Assert.That(_settings.Load().NoteSkinIndex, Is.Zero, "旧设置不被改写");
            }
            finally { boot.ReleaseMaterialAudio(); }
        }

        [Test]
        public async System.Threading.Tasks.Task ANotReadyLibraryIsRefusedBeforeTheBootIsTouched()
        {
            _surface.LibraryReady = false;

            PlayStartResult result = await _service.StartAsync(Request(), CancellationToken.None);

            Assert.That(result.Status, Is.EqualTo(PlayStartStatus.Failed));
            Assert.That(result.Message, Is.EqualTo("曲库界面尚未就绪。"));
            Assert.That(_boot.CaptureCount, Is.Zero);
            Assert.That(_boot.PublishCount, Is.Zero);
            Assert.That(_service.IsStarting, Is.False);
            // A refused start must not touch the scene-exit subscription: subscribing is the only
            // part that reaches into the scene manager.
            Assert.That(_surface.SubscribeCount, Is.Zero);
            Assert.That(_surface.UnsubscribeCount, Is.Zero);
        }

        [Test]
        public async System.Threading.Tasks.Task ANotReadyLiveLoadingScreenIsRefusedBeforeTheBootIsTouched()
        {
            _surface.LiveLoadingReady = false;

            PlayStartResult result = await _service.StartAsync(Request(), CancellationToken.None);

            Assert.That(result.Status, Is.EqualTo(PlayStartStatus.Failed));
            Assert.That(result.Message, Is.EqualTo("打歌加载界面尚未就绪。"));
            Assert.That(_boot.PublishCount, Is.Zero);
            Assert.That(_service.IsStarting, Is.False);
        }

        [Test]
        public async System.Threading.Tasks.Task ARequestThatTargetsAnotherReturnSceneIsRefused()
        {
            PlayStartResult result = await _service.StartAsync(
                new PlayRequest(_fixtureDirectory, false, SceneManager.Scene.Core), CancellationToken.None);

            Assert.That(result.Status, Is.EqualTo(PlayStartStatus.Failed));
            Assert.That(result.Message, Is.EqualTo("无法从当前场景开始游玩。"));
            Assert.That(_boot.PublishCount, Is.Zero);
        }

        [Test]
        public async System.Threading.Tasks.Task AStartOutsideTheLibrarySceneIsRefused()
        {
            _surface.Scene = SceneManager.Scene.Core;

            PlayStartResult result = await _service.StartAsync(Request(), CancellationToken.None);

            Assert.That(result.Status, Is.EqualTo(PlayStartStatus.Failed));
            Assert.That(result.Message, Is.EqualTo("曲库界面尚未就绪。"));
            Assert.That(_boot.PublishCount, Is.Zero);
            Assert.That(_service.IsStarting, Is.False);
        }

        [Test]
        public async System.Threading.Tasks.Task AStartThatCannotPushTheLoadingScreenRestoresThePreviousBoot()
        {
            _boot.State = new LiveBootState(null, PlayMode.None);
            _surface.FailOnPush = true;

            PlayStartResult result = await _service.StartAsync(Request(_fixtureDirectory), CancellationToken.None);

            Assert.That(result.Status, Is.EqualTo(PlayStartStatus.Failed));
            Assert.That(_boot.PublishCount, Is.EqualTo(1));
            Assert.That(_boot.RestoreCount, Is.EqualTo(1));
            Assert.That(_boot.LastRestored.Boot, Is.Null);
            Assert.That(_boot.LastRestored.Mode, Is.EqualTo(PlayMode.None));
            Assert.That(_service.IsStarting, Is.False);
            Assert.That(_surface.SceneExitHandlers, Is.Zero);
            Assert.That(_surface.SubscribeCount, Is.EqualTo(1));
            Assert.That(_surface.UnsubscribeCount, Is.EqualTo(1));
            Assert.That(_audio.ReleaseCount, Is.EqualTo(1));
        }

        [Test]
        public async System.Threading.Tasks.Task CancellationAfterAudioRegistrationReleasesTheClipWithoutPublishingBoot()
        {
            using var cancellation = new CancellationTokenSource();
            _audio.OnRegister = cancellation.Cancel;

            PlayStartResult result = await _service.StartAsync(Request(), cancellation.Token);

            Assert.That(result.Status, Is.EqualTo(PlayStartStatus.Cancelled));
            Assert.That(_audio.ReleaseCount, Is.EqualTo(1));
            Assert.That(_boot.PublishCount, Is.Zero);
            Assert.That(_service.IsStarting, Is.False);
        }

        [Test]
        public async System.Threading.Tasks.Task ReadingYieldsWithTheStartLockHeldAndCanBeCancelledBeforeAudio()
        {
            using var cancellation = new CancellationTokenSource();
            string progress = null;
            var start = _service.StartAsync(Request(), cancellation.Token, value => progress = value);
            Assert.That(progress, Is.EqualTo("正在读取谱面…"));
            Assert.That(start.Status, Is.EqualTo(UniTaskStatus.Pending));
            Assert.That(_service.IsStarting, Is.True);
            cancellation.Cancel();
            Assert.That((await start).Status, Is.EqualTo(PlayStartStatus.Cancelled));
            Assert.That(_audio.ReleaseCount, Is.Zero);
            Assert.That(_boot.PublishCount, Is.Zero);
            Assert.That(_service.IsStarting, Is.False);
        }

        [Test]
        public async System.Threading.Tasks.Task AStartedLiveKeepsTheLockUntilTheSceneExitsAndAllowsTheNextOne()
        {
            PlayStartResult first = await _service.StartAsync(Request(_fixtureDirectory), CancellationToken.None);

            Assert.That(first.Status, Is.EqualTo(PlayStartStatus.Started));
            Assert.That(_boot.PublishCount, Is.EqualTo(1));
            Assert.That(_boot.RestoreCount, Is.Zero);
            Assert.That(_service.IsStarting, Is.True);
            Assert.That(_surface.SceneExitHandlers, Is.EqualTo(1));
            Assert.That(_surface.PushedLiveLoading, Is.EqualTo(1));
            Assert.That(_audio.ReleaseCount, Is.Zero);
            // The published boot must carry the deck the port reported, not one read from a singleton.
            var published = _boot.State.Boot as FreeLiveBootData;
            Assert.That(published, Is.Not.Null);
            Assert.That(published.DeckData.UserInfo.DeckId, Is.EqualTo(7));

            PlayStartResult whileRunning = await _service.StartAsync(Request(_fixtureDirectory), CancellationToken.None);
            Assert.That(whileRunning.Status, Is.EqualTo(PlayStartStatus.Busy));

            _surface.RaiseSceneExit();

            Assert.That(_service.IsStarting, Is.False);
            Assert.That(_surface.SceneExitHandlers, Is.Zero);
            Assert.That(_surface.UnsubscribeCount, Is.EqualTo(1));

            PlayStartResult second = await _service.StartAsync(Request(_fixtureDirectory), CancellationToken.None);
            Assert.That(second.Status, Is.EqualTo(PlayStartStatus.Started));
            Assert.That(_boot.PublishCount, Is.EqualTo(2));
            Assert.That(_surface.SubscribeCount, Is.EqualTo(2));
            Assert.That(_audio.ReleaseCount, Is.Zero);
        }

        [TestCase(false, 0f)]
        [TestCase(true, 11f)]
        public async System.Threading.Tasks.Task AStartedLiveUsesTheMirrorSettingWhenConvertingTheChart(bool mirrored, float lane)
        {
            LiveSettingData settings = _settings.Load();
            bool previous = settings.IsMirror;
            try
            {
                settings.IsMirror = mirrored;
                PlayStartResult result = await _service.StartAsync(Request(), CancellationToken.None);

                Assert.That(result.Status, Is.EqualTo(PlayStartStatus.Started), result.Message);
                var boot = (FreeLiveBootData)_boot.State.Boot;
                Assert.That(boot.MusicData.MusicScore.NoteArray[0].LaneStartF, Is.EqualTo(lane));
            }
            finally
            {
                settings.IsMirror = previous;
            }
        }

        [Test]
        public async System.Threading.Tasks.Task AStartedLiveRegistersTheRecorderTheSceneWillRead()
        {
            PlayHistoryRecorder.Current = null;

            PlayStartResult result = await _service.StartAsync(Request(_fixtureDirectory), CancellationToken.None);

            Assert.That(result.Status, Is.EqualTo(PlayStartStatus.Started));
            Assert.That(PlayHistoryRecorder.Current, Is.SameAs(_playHistory));
        }

        private static PlayRequest Request()
            => Request(_fixtureDirectory);

        [Test]
        public async System.Threading.Tasks.Task LeavingTheLibraryWhileReadingDoesNotRegisterAudio()
        {
            var start = _service.StartAsync(Request(), CancellationToken.None);
            _surface.Scene = SceneManager.Scene.Core;
            bool registered = false;
            _audio.OnRegister = () => registered = true;

            Assert.That((await start).Status, Is.EqualTo(PlayStartStatus.Failed));
            Assert.That(registered, Is.False);
            Assert.That(_boot.PublishCount, Is.Zero);
            Assert.That(_service.IsStarting, Is.False);
        }

        [Test]
        public async System.Threading.Tasks.Task LinkedSusChartCanStartFromAnUncachedFolder()
        {
            string directory = Directory.CreateDirectory(Path.Combine(_root, "sus")).FullName;
            var manifest = JObject.Parse(File.ReadAllText(Path.Combine(_fixtureDirectory, "manifest.json")));
            manifest["scoreFileName"] = "linked.sus";
            File.WriteAllText(Path.Combine(directory, "manifest.json"), manifest.ToString());
            File.Copy("Tools/fixtures/sus-p2-6/linked.sus", Path.Combine(directory, "linked.sus"));
            File.Copy(Path.Combine(_fixtureDirectory, "audio.wav"), Path.Combine(directory, "audio.wav"));
            int mainThread = Thread.CurrentThread.ManagedThreadId;
            int audioThread = 0;
            _audio.OnRegister = () => audioThread = Thread.CurrentThread.ManagedThreadId;

            var previousFrame = Sekai.Live.MusicScore.CurrentFrameInfo;
            try
            {
                Sekai.Live.MusicScore.CurrentFrameInfo.speedRatio = 2f;
                var result = await _service.StartAsync(Request(directory), CancellationToken.None);

                Assert.That(result.Status, Is.EqualTo(PlayStartStatus.Started), result.Message);
                Assert.That(audioThread, Is.EqualTo(mainThread));
                Assert.That(((FreeLiveBootData)_boot.State.Boot).MusicData.MusicScore.NoteArray, Is.Not.Empty);
                Assert.That(Sekai.Live.MusicScore.CurrentFrameInfo.speedRatio, Is.EqualTo(2f));
            }
            finally { Sekai.Live.MusicScore.CurrentFrameInfo = previousFrame; }
        }

        [TestCase(true, true, PlayStartStatus.Started)]
        [TestCase(false, true, PlayStartStatus.Started)]
        [TestCase(true, false, PlayStartStatus.Failed)]
        public async System.Threading.Tasks.Task NativeDecorationOnlyChartsPlayInEitherModeWhenSomethingIsDrawn(
            bool auto, bool hasFakeKey, PlayStartStatus expected)
        {
            string directory = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),
                "OpenSekai-visual-playback-" + Guid.NewGuid().ToString("N"))).FullName;
            try
            {
                var manifest = JObject.Parse(File.ReadAllText(Path.Combine(_fixtureDirectory, "manifest.json")));
                manifest["chartFormat"] = "next-rush";
                File.WriteAllText(Path.Combine(directory, "manifest.json"), manifest.ToString());
                File.Copy(Path.Combine(_fixtureDirectory, "audio.wav"), Path.Combine(directory, "audio.wav"));
                var entities = JArray.Parse(@"[
                    {'archetype':'Initialization','data':[{'name':'revision','value':2}]},
                    {'archetype':'#BPM_CHANGE','data':[{'name':'#BEAT','value':0},{'name':'#BPM','value':120}]}
                ]");
                if (hasFakeKey)
                    entities.Add(JObject.Parse(@"{'archetype':'FakeNormalTapNote','data':[
                        {'name':'#BEAT','value':2},{'name':'lane','value':0},{'name':'size','value':1}]}"));
                File.WriteAllText(Path.Combine(directory, "score.json"),
                    new JObject { ["bgmOffset"] = 0, ["entities"] = entities }.ToString());

                var result = await _service.StartAsync(new PlayRequest(directory, auto, SceneManager.Scene.Library),
                    CancellationToken.None);
                Assert.That(result.Status, Is.EqualTo(expected), result.Message);
                Assert.That(_surface.PushedLiveLoading, Is.EqualTo(expected == PlayStartStatus.Started ? 1 : 0));
                if (expected == PlayStartStatus.Started)
                {
                    var boot = (FreeLiveBootData)_boot.State.Boot;
                    Assert.That(boot.IsAuto, Is.EqualTo(auto));
                    Assert.That(boot.MusicData.TotalNoteCount, Is.Zero, "nothing to judge, so the run scores 0");
                }
                else Assert.That(result.Message, Is.EqualTo("没有可游玩的音符。"));
            }
            finally { Directory.Delete(directory, true); }
        }

        [TestCase(false, false, PlayStartStatus.Started)]
        [TestCase(true, false, PlayStartStatus.Started)]
        [TestCase(false, true, PlayStartStatus.Started)]
        public async System.Threading.Tasks.Task DynamicStageChartsStartTheNextSekaiEngine(bool auto, bool death,
            PlayStartStatus expected)
        {
            string directory = WriteDynamicStagePackage();
            bool enabled = NextSekaiEngineSwitch.Enabled;
            NextSekaiEngineSwitch.Enabled = true;
            try
            {
                var request = new PlayRequest(directory, auto, SceneManager.Scene.Library) { Death = death };
                var result = await _service.StartAsync(request, CancellationToken.None);

                Assert.That(result.Status, Is.EqualTo(expected), result.Message);
                Assert.That(_surface.PushedLiveLoading, Is.Zero, "the original engine's loading screen stays out of it");
                Assert.That(_boot.PublishCount, Is.Zero, "the original engine's boot slot stays untouched");
                Assert.That(_surface.EnteredNextSekaiEngine, Is.EqualTo(expected == PlayStartStatus.Started ? 1 : 0));
                var boot = OpenSekai.NextSekai.Live.NextSekaiBoot.Peek();
                if (expected == PlayStartStatus.Started)
                {
                    Assert.That(boot.IsAuto, Is.EqualTo(auto));
                    Assert.That(boot.Death, Is.EqualTo(death));
                    Assert.That(boot.Level.Entities, Is.Not.Empty);
                    Assert.That(boot.MusicCueName, Is.Not.Empty);
                    Assert.That(boot.PackageDirectory, Is.EqualTo(directory));
                    Assert.That(boot.Views, Is.Not.Null, "the stage is drawn among the original live's views");
                    Assert.That(boot.Views.IsAuto, Is.EqualTo(auto));
                    Assert.That(boot.Views.Death, Is.EqualTo(death));
                    Assert.That(boot.Views.MusicData.PlayStartEffectEnabled,
                        Is.EqualTo(!boot.Views.LiveSettingData.SkipsCustomMusicScoreMusicInfo), "the song's info page, as the settings say");
                    Assert.That(boot.Views.LiveSettingData.ShowAccuracyBar, Is.False);
                }
                else
                {
                    Assert.That(boot, Is.Null);
                    Assert.That(result.Message, Does.Contain("Next SEKAI 引擎"));
                }
            }
            finally
            {
                NextSekaiEngineSwitch.Enabled = enabled;
                OpenSekai.NextSekai.Live.NextSekaiBoot.Take()?.Views?.ReleaseMaterialAudio();
                Directory.Delete(directory, true);
            }
        }

        // P3-11: inside the library the scene changes a frame or more after the start returned Started, once the
        // loading curtain is in. A change given up then withdraws the hand-over instead of leaving it in the slot.
        [Test]
        public async System.Threading.Tasks.Task AbandonedNextSekaiEntryWithdrawsTheHandOver()
        {
            string directory = WriteDynamicStagePackage();
            bool enabled = NextSekaiEngineSwitch.Enabled;
            NextSekaiEngineSwitch.Enabled = true;
            var earlier = new OpenSekai.NextSekai.Live.NextSekaiBootData();
            OpenSekai.NextSekai.Live.NextSekaiBoot.Publish(earlier);
            try
            {
                var result = await _service.StartAsync(new PlayRequest(directory, false, SceneManager.Scene.Library),
                    CancellationToken.None);
                Assert.That(result.Status, Is.EqualTo(PlayStartStatus.Started), result.Message);
                Assert.That(_service.IsStarting, Is.True, "the lock is held until the scene goes");
                Assert.That(PlayHistoryRecorder.Current, Is.SameAs(_playHistory));
                var boot = OpenSekai.NextSekai.Live.NextSekaiBoot.Peek();
                Assert.That(boot, Is.Not.SameAs(earlier));
                Assert.That(boot.Views, Is.Not.Null);
                int released = _audio.ReleaseCount;

                _surface.AbandonNextSekaiEntry();

                Assert.That(OpenSekai.NextSekai.Live.NextSekaiBoot.Peek(), Is.SameAs(earlier), "the earlier hand-over comes back");
                Assert.That(boot.Views, Is.Null, "the views' skins are released with the withdrawn boot");
                Assert.That(PlayHistoryRecorder.Current, Is.SameAs(_previousRecorder));
                Assert.That(_audio.ReleaseCount, Is.EqualTo(released + 1));
                Assert.That(_service.IsStarting, Is.False, "another start can begin");
                Assert.That(_surface.SceneExitHandlers, Is.Zero);

                // Once the scene has taken a boot, a late abandon leaves everything to the live.
                var second = await _service.StartAsync(new PlayRequest(directory, false, SceneManager.Scene.Library),
                    CancellationToken.None);
                Assert.That(second.Status, Is.EqualTo(PlayStartStatus.Started), second.Message);
                var taken = OpenSekai.NextSekai.Live.NextSekaiBoot.Take();
                released = _audio.ReleaseCount;
                _surface.AbandonNextSekaiEntry();
                Assert.That(taken.Views, Is.Not.Null);
                Assert.That(_audio.ReleaseCount, Is.EqualTo(released));
                Assert.That(_service.IsStarting, Is.True);
                taken.Views.ReleaseMaterialAudio();
                _surface.RaiseSceneExit();
            }
            finally
            {
                NextSekaiEngineSwitch.Enabled = enabled;
                OpenSekai.NextSekai.Live.NextSekaiBoot.Clear();
                Directory.Delete(directory, true);
            }
        }

        [Test]
        public async System.Threading.Tasks.Task DynamicStageChartsSupportConstantScrollAndPerfect()
        {
            string directory = WriteDynamicStagePackage();
            bool enabled = NextSekaiEngineSwitch.Enabled;
            NextSekaiEngineSwitch.Enabled = true;
            try
            {
                var constantResult = await _service.StartAsync(
                    new PlayRequest(directory, false, SceneManager.Scene.Library) { ConstantScroll = true },
                    CancellationToken.None);
                Assert.That(constantResult.Status, Is.EqualTo(PlayStartStatus.Started), constantResult.Message);
                var constantBoot = OpenSekai.NextSekai.Live.NextSekaiBoot.Take();
                try
                {
                    Assert.That(constantBoot.ConstantScroll, Is.True);
                    Assert.That(constantBoot.Views.ConstantScroll, Is.True);
                    Assert.That(constantBoot.Views.CustomMusicScoreRanked, Is.False);
                }
                finally
                {
                    constantBoot.Views?.ReleaseMaterialAudio();
                    _surface.RaiseSceneExit();
                }

                var perfectResult = await _service.StartAsync(
                    new PlayRequest(directory, false, SceneManager.Scene.Library) { Perfect = true },
                    CancellationToken.None);
                Assert.That(perfectResult.Status, Is.EqualTo(PlayStartStatus.Started), perfectResult.Message);
                var perfectBoot = OpenSekai.NextSekai.Live.NextSekaiBoot.Take();
                try
                {
                    Assert.That(perfectBoot.Perfect, Is.True);
                    Assert.That(perfectBoot.Views.Perfect, Is.True);
                }
                finally
                {
                    perfectBoot.Views?.ReleaseMaterialAudio();
                }
            }
            finally
            {
                NextSekaiEngineSwitch.Enabled = enabled;
                OpenSekai.NextSekai.Live.NextSekaiBoot.Take()?.Views?.ReleaseMaterialAudio();
                Directory.Delete(directory, true);
            }
        }

        [Test]
        public async System.Threading.Tasks.Task DynamicStageChartsSupportPracticeAndPickAndRejectOutOfRange()
        {
            string directory = WriteDynamicStagePackage();
            bool enabled = NextSekaiEngineSwitch.Enabled;
            NextSekaiEngineSwitch.Enabled = true;
            try
            {
                var template = new PracticeTemplate("test", new[] { PracticeStep.Play(1f) });
                var practicePlan = new PracticePlan(1.0, 5.0, template, (_, _) => { },
                    kind: PracticePlanKind.Practice);
                var practiceResult = await _service.StartAsync(
                    new PlayRequest(directory, false, SceneManager.Scene.Library) { Practice = practicePlan },
                    CancellationToken.None);
                Assert.That(practiceResult.Status, Is.EqualTo(PlayStartStatus.Started), practiceResult.Message);
                var practiceBoot = OpenSekai.NextSekai.Live.NextSekaiBoot.Take();
                try
                {
                    Assert.That(practiceBoot.Practice, Is.SameAs(practicePlan));
                    Assert.That(practiceBoot.Views.Practice, Is.SameAs(practicePlan));
                    Assert.That(practiceBoot.Views.MusicData.PlayStartEffectEnabled,
                        Is.EqualTo(!practiceBoot.Views.LiveSettingData.SkipsCustomMusicScoreMusicInfo));
                }
                finally
                {
                    practiceBoot.Views?.ReleaseMaterialAudio();
                    _surface.RaiseSceneExit();
                }

                var pickPlan = new PracticePlan(1.0, 5.0, template, (_, _) => { },
                    kind: PracticePlanKind.Pick);
                var pickResult = await _service.StartAsync(
                    new PlayRequest(directory, false, SceneManager.Scene.Library) { Practice = pickPlan },
                    CancellationToken.None);
                Assert.That(pickResult.Status, Is.EqualTo(PlayStartStatus.Started), pickResult.Message);
                var pickBoot = OpenSekai.NextSekai.Live.NextSekaiBoot.Take();
                try
                {
                    Assert.That(pickBoot.Practice, Is.SameAs(pickPlan));
                    Assert.That(pickBoot.Views.MusicData.PlayStartEffectEnabled, Is.False);
                }
                finally
                {
                    pickBoot.Views?.ReleaseMaterialAudio();
                    _surface.RaiseSceneExit();
                }

                int enteredBefore = _surface.EnteredNextSekaiEngine;
                var invalidPlan = new PracticePlan(100.0, 105.0, template, (_, _) => { },
                    kind: PracticePlanKind.Practice);
                var invalidResult = await _service.StartAsync(
                    new PlayRequest(directory, false, SceneManager.Scene.Library) { Practice = invalidPlan },
                    CancellationToken.None);
                Assert.That(invalidResult.Status, Is.EqualTo(PlayStartStatus.Failed));
                Assert.That(OpenSekai.NextSekai.Live.NextSekaiBoot.Peek(), Is.Null);
                Assert.That(_surface.EnteredNextSekaiEngine, Is.EqualTo(enteredBefore));
            }
            finally
            {
                NextSekaiEngineSwitch.Enabled = enabled;
                OpenSekai.NextSekai.Live.NextSekaiBoot.Take()?.Views?.ReleaseMaterialAudio();
                Directory.Delete(directory, true);
            }
        }

        [Test]
        public async System.Threading.Tasks.Task DynamicStageChartsAttachDanSong()
        {
            string directory = WriteDynamicStagePackage();
            bool enabled = NextSekaiEngineSwitch.Enabled;
            NextSekaiEngineSwitch.Enabled = true;
            try
            {
                var danSong = new DanLiveSong(100, 80, new DanDamage(0, 1, 3, 6, 10),
                    failOnZero: true, isLastSong: false, allowPause: false,
                    rate: 1.25f, finish: null, exit: null, lifeChanged: null);
                var result = await _service.StartAsync(
                    new PlayRequest(directory, danSong, SceneManager.Scene.Library),
                    CancellationToken.None);
                Assert.That(result.Status, Is.EqualTo(PlayStartStatus.Started), result.Message);
                var boot = OpenSekai.NextSekai.Live.NextSekaiBoot.Take();
                try
                {
                    Assert.That(boot.DanSong, Is.SameAs(danSong));
                    Assert.That(boot.Views.DanSong, Is.SameAs(danSong));
                }
                finally
                {
                    boot.Views?.ReleaseMaterialAudio();
                }
            }
            finally
            {
                NextSekaiEngineSwitch.Enabled = enabled;
                OpenSekai.NextSekai.Live.NextSekaiBoot.Take()?.Views?.ReleaseMaterialAudio();
                Directory.Delete(directory, true);
            }
        }

        [Test]
        public void DanSongPreparationAcceptsScoredDynamicStageAndRejectsDecorationOnlyChart()
        {
            string root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),
                "OpenSekai-dan-prep-" + Guid.NewGuid().ToString("N"))).FullName;
            bool enabled = NextSekaiEngineSwitch.Enabled;
            NextSekaiEngineSwitch.Enabled = true;
            try
            {
                var packages = new SongPackageManager(Path.Combine(root, "packages"));
                var scored = packages.CreateNewEntry();
                var scoredManifest = JObject.Parse(File.ReadAllText(Path.Combine(_fixtureDirectory, "manifest.json")));
                scoredManifest["chartFormat"] = "next-rush";
                File.WriteAllText(scored.ManifestPath, scoredManifest.ToString());
                File.Copy(Path.Combine(_fixtureDirectory, "audio.wav"), Path.Combine(scored.RootDirectory, "audio.wav"), overwrite: true);
                File.Copy(Path.GetFullPath("Tools/fixtures/next-sekai-stage/arc-test/level-data.json.gz"),
                    Path.Combine(scored.RootDirectory, "score.json"), overwrite: true);

                var decoration = packages.CreateNewEntry();
                var decorManifest = JObject.Parse(File.ReadAllText(Path.Combine(_fixtureDirectory, "manifest.json")));
                decorManifest["chartFormat"] = "next-rush";
                File.WriteAllText(decoration.ManifestPath, decorManifest.ToString());
                File.Copy(Path.Combine(_fixtureDirectory, "audio.wav"), Path.Combine(decoration.RootDirectory, "audio.wav"), overwrite: true);
                File.WriteAllText(Path.Combine(decoration.RootDirectory, "score.json"), @"{'bgmOffset':0,'entities':[
                    {'archetype':'Initialization','data':[{'name':'revision','value':2}]},
                    {'archetype':'Stage','name':'stage','data':[]},
                    {'archetype':'#BPM_CHANGE','data':[{'name':'#BEAT','value':0},{'name':'#BPM','value':120}]},
                    {'archetype':'FakeNormalTapNote','data':[{'name':'#BEAT','value':2},{'name':'lane','value':0},{'name':'size','value':1}]}]}"
                    .Replace('\'', '"'));

                var items = packages.RescanItems();
                SongPackageItem scoredItem = System.Linq.Enumerable.Single(items, i => i.Entry.RootDirectory == scored.RootDirectory);
                SongPackageItem decorItem = System.Linq.Enumerable.Single(items, i => i.Entry.RootDirectory == decoration.RootDirectory);

                var installer = new SonolusLevelInstaller(packages, Path.Combine(root, "index"), Path.Combine(root, "staging"));
                using var preparation = new DanSongPreparation(installer, Path.Combine(root, "pinned"));

                Assert.That(preparation.HasPlayableNotes(scoredItem.Entry), Is.True);
                Assert.That(preparation.HasPlayableNotes(decorItem.Entry), Is.False);
            }
            finally
            {
                NextSekaiEngineSwitch.Enabled = enabled;
                Directory.Delete(root, true);
            }
        }

        [Test]
        public async System.Threading.Tasks.Task DynamicStageChartsAreRefusedAsBeforeWhileTheSwitchIsOff()
        {
            string directory = WriteDynamicStagePackage();
            bool enabled = NextSekaiEngineSwitch.Enabled;
            NextSekaiEngineSwitch.Enabled = false;
            try
            {
                var result = await _service.StartAsync(new PlayRequest(directory, true, SceneManager.Scene.Library),
                    CancellationToken.None);

                Assert.That(result.Status, Is.EqualTo(PlayStartStatus.Failed));
                Assert.That(result.Message, Does.Contain("动态舞台（"), "the original engine's refusal names the stage entity");
                Assert.That(_surface.EnteredNextSekaiEngine, Is.Zero);
                Assert.That(OpenSekai.NextSekai.Live.NextSekaiBoot.Peek(), Is.Null);
            }
            finally
            {
                NextSekaiEngineSwitch.Enabled = enabled;
                Directory.Delete(directory, true);
            }
        }

        [TestCase(true, PlayStartStatus.Started)]
        [TestCase(false, PlayStartStatus.Failed)]
        public async System.Threading.Tasks.Task ChartsTheOriginalEngineRefusesStartTheNextSekaiEngine(bool switchOn,
            PlayStartStatus expected)
        {
            string directory = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),
                "OpenSekai-refused-native-" + Guid.NewGuid().ToString("N"))).FullName;
            bool enabled = NextSekaiEngineSwitch.Enabled;
            NextSekaiEngineSwitch.Enabled = switchOn;
            try
            {
                var manifest = JObject.Parse(File.ReadAllText(Path.Combine(_fixtureDirectory, "manifest.json")));
                manifest["chartFormat"] = "next-rush";
                File.WriteAllText(Path.Combine(directory, "manifest.json"), manifest.ToString());
                File.Copy(Path.Combine(_fixtureDirectory, "audio.wav"), Path.Combine(directory, "audio.wav"));
                // The original engine draws no elevated notes; upstream does.
                File.WriteAllText(Path.Combine(directory, "score.json"), @"{'bgmOffset':0,'entities':[
                    {'archetype':'Initialization','data':[{'name':'revision','value':2}]},
                    {'archetype':'#BPM_CHANGE','data':[{'name':'#BEAT','value':0},{'name':'#BPM','value':120}]},
                    {'archetype':'NormalTapNote','data':[{'name':'#BEAT','value':2},{'name':'lane','value':0},
                        {'name':'size','value':1},{'name':'elevation','value':1}]}]}".Replace('\'', '"'));

                var result = await _service.StartAsync(new PlayRequest(directory, true, SceneManager.Scene.Library),
                    CancellationToken.None);

                Assert.That(result.Status, Is.EqualTo(expected), result.Message);
                Assert.That(_surface.EnteredNextSekaiEngine, Is.EqualTo(switchOn ? 1 : 0));
                Assert.That(_boot.PublishCount, Is.Zero, "the original engine never starts the chart");
                if (switchOn) Assert.That(OpenSekai.NextSekai.Live.NextSekaiBoot.Peek().Level.Entities, Has.Count.EqualTo(3));
                else Assert.That(result.Message, Does.Contain("音符高度"), "with the switch off the original refusal stands");
            }
            finally
            {
                NextSekaiEngineSwitch.Enabled = enabled;
                OpenSekai.NextSekai.Live.NextSekaiBoot.Take()?.Views?.ReleaseMaterialAudio();
                Directory.Delete(directory, true);
            }
        }

        private string WriteDynamicStagePackage()
        {
            string directory = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),
                "OpenSekai-dynamic-stage-" + Guid.NewGuid().ToString("N"))).FullName;
            var manifest = JObject.Parse(File.ReadAllText(Path.Combine(_fixtureDirectory, "manifest.json")));
            manifest["chartFormat"] = "next-rush";
            File.WriteAllText(Path.Combine(directory, "manifest.json"), manifest.ToString());
            File.Copy(Path.Combine(_fixtureDirectory, "audio.wav"), Path.Combine(directory, "audio.wav"));
            File.Copy(Path.GetFullPath("Tools/fixtures/next-sekai-stage/arc-test/level-data.json.gz"),
                Path.Combine(directory, "score.json"));
            return directory;
        }

        private static PlayRequest Request(string directory)
        {
            return new PlayRequest(directory, false, SceneManager.Scene.Library);
        }

        private sealed class FakeBootPublisher : IPlayBootPublisher
        {
            public LiveBootState State { get; set; }
            public int CaptureCount { get; private set; }
            public int PublishCount { get; private set; }
            public int RestoreCount { get; private set; }
            public LiveBootState LastRestored { get; private set; }

            public LiveBootState Capture()
            {
                CaptureCount++;
                return State;
            }

            public void Publish(FreeLiveBootData boot)
            {
                PublishCount++;
                State = new LiveBootState(boot, PlayMode.SoloLive);
            }

            public void Restore(LiveBootState state)
            {
                RestoreCount++;
                LastRestored = state;
                State = state;
            }
        }

        private sealed class FakeAudioRegistrar : IPackageAudioRegistrar
        {
            public bool Result { get; set; }
            public Action OnRegister { get; set; }
            public int ReleaseCount { get; private set; }

            public UniTask<bool> RegisterAsync(SongPackage package, CancellationToken cancellationToken)
            {
                OnRegister?.Invoke();
                return UniTask.FromResult(Result);
            }

            public UniTask<double> PreparePracticeAsync(CancellationToken cancellationToken) => UniTask.FromResult(40d);

            public void Release() => ReleaseCount++;
        }

        private sealed class FakeDeckSelection : ILiveDeckSelection
        {
            public int SelectedDeckId { get; set; }
        }

        private sealed class FakePlayHistoryRecorder : IPlayHistoryRecorder
        {
            public RankingSettlement Finish(
                FreeLiveBootData bootData,
                LiveScore score,
                PlayResultKind kind,
                long musicTimeMs,
                long musicLengthMs,
                string sessionId,
                string chartHash,
                int rulesVersion)
            {
                return null;
            }
        }

        private sealed class FakeSurface : IPlaySurface
        {
            private Action _sceneExit;

            public bool Exists { get; set; } = true;
            public SceneManager.Scene Scene { get; set; } = SceneManager.Scene.Library;
            public bool LibraryReady { get; set; } = true;
            public bool LiveLoadingReady { get; set; } = true;
            public bool FailOnPush { get; set; }
            public int PushedLiveLoading { get; private set; }
            public int SubscribeCount { get; private set; }
            public int UnsubscribeCount { get; private set; }
            public int SceneExitHandlers => _sceneExit?.GetInvocationList().Length ?? 0;

            public SceneManager.Scene CurrentScene => Scene;

            public bool IsLibraryReady => LibraryReady;

            public UniTask<bool> PrepareLiveLoadingAsync(CancellationToken token) => UniTask.FromResult(LiveLoadingReady);

            public void BeginSession(string chartHash)
            {
            }

            public void ForceFinishTransition()
            {
            }

            public void EnterCore() => PushLiveLoading();

            public void EnterNextSekaiEngine(Action onAbandoned)
            {
                EnteredNextSekaiEngine++;
                AbandonNextSekaiEntry = onAbandoned;
            }

            public int EnteredNextSekaiEngine { get; private set; }

            /// <summary>What the curtain calls when the deferred scene change is given up.</summary>
            public Action AbandonNextSekaiEntry { get; private set; }
            public void PushLiveLoading()
            {
                if (FailOnPush)
                {
                    throw new InvalidOperationException("Push failed.");
                }
                PushedLiveLoading++;
            }

            public void SubscribeSceneExit(Action handler)
            {
                SubscribeCount++;
                _sceneExit += handler;
            }

            public void UnsubscribeSceneExit(Action handler)
            {
                UnsubscribeCount++;
                _sceneExit -= handler;
            }

            public void RaiseSceneExit()
            {
                _sceneExit?.Invoke();
            }
        }
    }
}
