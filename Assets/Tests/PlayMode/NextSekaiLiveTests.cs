using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using OpenSekai.MaterialPacks;
using OpenSekai.NextSekai;
using OpenSekai.NextSekai.Live;
using OpenSekai.Shared.Playback;
using Sekai;
using Sekai.Core.Live;
using Sekai.Live;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;
using UnitySceneManager = UnityEngine.SceneManagement.SceneManager;

namespace OpenSekai.Tests.PlayMode
{
    /// <summary>
    /// The dynamic-stage scene end to end: an upstream test level (no music, so the clock runs free) is played by
    /// autoplay from boot to result, alone and among the original live's views. Frames on a few beats are written
    /// to TestResults/next-sekai for a look.
    /// </summary>
    public sealed class NextSekaiLiveTests
    {
        private const string LEVEL = "arc-test";
        private static readonly double[] _snapshots = { 2.0, 5.0, 8.0 };

        private FreeLiveBootData _retainedBoot;

        // The views make their boot the retained live boot, as the original live's does.
        [SetUp]
        public void KeepRetainedBoot() => _retainedBoot = UserDataManager.Instance.FreeLiveBootData;

        [TearDown]
        public void RestoreRetainedBoot() => UserDataManager.Instance.FreeLiveBootData = _retainedBoot;

        /// <summary>Every upstream clip has a hit sound from the built-in set; autoplay drops the empty-lane one.</summary>
        [UnityTest]
        public IEnumerator EveryEngineClipHasAHitSound()
        {
            var loading = NextSekaiEngineCache.LoadAsync();
            while (!loading.IsCompleted) yield return null;
            SonolusEngine engine = loading.Result;
            UserDataManager.Instance.FreeLiveBootData = null;
            // The built-in hit sounds, which the library registers when it starts.
            bool loaded = false;
            SoundManager.Instance.LoadExternalSoundPack(() => loaded = true);
            float until = Time.realtimeSinceStartup + 30f;
            while (!loaded && Time.realtimeSinceStartup < until) yield return null;
            Assert.That(loaded, Is.True, "the built-in sound pack should load");

            var names = engine.EffectClipNames;
            Assert.That(names.Where(name => NextSekaiSoundOutput.CueOf(name) == null), Is.Empty, "clips without a cue");
            Assert.That(new NextSekaiSoundOutput(names, false).Available, Is.All.True);
            bool[] auto = new NextSekaiSoundOutput(names, true).Available;
            for (int i = 0; i < names.Count; i++) Assert.That(auto[i], Is.EqualTo(names[i] != "#STAGE"), names[i]);
        }

        [UnityTest]
        public IEnumerator AutoplayPlaysADynamicStageLevelToAFullScore() => Play(null);

        [UnityTest]
        public IEnumerator AutoplayPlaysADynamicStageLevelAmongTheLivesViews() => Play(CreateViews());

        /// <summary>
        /// The settings move and scale the stage (LiveStageFrame): the engine's stage node and the views' judgement
        /// text and combo are drawn there, the frame is published for the touches while the live runs, and it is
        /// gone after. A frame is written to TestResults/next-sekai for a look.
        /// </summary>
        [UnityTest]
        public IEnumerator AMovedStageIsDrawnWhereTheSettingsPutIt()
        {
            FreeLiveBootData views = CreateViews();
            views.LiveSettingData.StageScale = 0.7f;
            views.LiveSettingData.StageOffsetX = 0.1f;
            views.LiveSettingData.StageOffsetY = -0.05f;
            SonolusLevel level;
            using (var stream = File.OpenRead(Path.Combine("Tools/fixtures/next-sekai-stage", LEVEL, "level-data.json.gz")))
            {
                level = SonolusLevel.Load(stream);
            }

            PlayResultHandoff.Clear();
            NextSekaiBoot.Publish(new NextSekaiBootData
            {
                Level = level, BgmOffset = level.BgmOffset, IsAuto = true, Title = LEVEL, Views = views, ChartHash = "stage-hash",
                ReturnScene = SceneManager.Scene.None,
            });
            UnitySceneManager.LoadScene("NextSekaiLive");
            yield return null;

            NextSekaiLiveController live = null;
            bool checkedFrame = false;
            float until = Time.realtimeSinceStartup + 90f;
            while (PlayResultHandoff.Pending == null)
            {
                Assert.That(Time.realtimeSinceStartup, Is.LessThan(until), "the level should end within a minute and a half");
                if (live == null) live = Object.FindFirstObjectByType<NextSekaiLiveController>();
                if (!checkedFrame && live != null && live.EngineTime >= 5.0)
                {
                    LiveStageFrame frame = LiveStageFrame.Current;
                    Assert.That(frame.Scale, Is.EqualTo(0.7f), "the frame is published while the live runs");
                    Camera camera = live.StageCamera;
                    Transform stage = camera.transform.Find("NextSekaiStage");
                    float size = camera.orthographicSize;
                    Vector2 shift = frame.NdcShift;
                    Assert.That(stage.localScale.x, Is.EqualTo(size * 0.7f).Within(1e-4f));
                    Assert.That(stage.localPosition.x, Is.EqualTo(shift.x * size * camera.aspect).Within(1e-4f));
                    Assert.That(stage.localPosition.y, Is.EqualTo(shift.y * size).Within(1e-4f));
                    Assert.That(shift.x, Is.GreaterThan(0f), "moved right");

                    var judgment = Object.FindFirstObjectByType<JudgmentView>(FindObjectsInactive.Include);
                    var combo = Object.FindFirstObjectByType<ComboView>(FindObjectsInactive.Include);
                    Assert.That(judgment.transform.parent.name, Is.EqualTo("Stage"), "the judgement text follows the stage");
                    Assert.That(combo.transform.parent, Is.SameAs(judgment.transform.parent));
                    Assert.That(combo.transform.parent.localScale.x, Is.EqualTo(0.7f).Within(1e-4f));

                    string output = Path.GetFullPath(Path.Combine("TestResults", "next-sekai"));
                    Directory.CreateDirectory(output);
                    Capture(camera, Path.Combine(output, $"{LEVEL}-stage-frame.png"));
                    checkedFrame = true;
                }

                yield return null;
            }

            Assert.That(checkedFrame, Is.True);
            var result = PlayResultHandoff.Take();
            Assert.That(result.Kind, Is.EqualTo(PlayResultKind.Completed), result.Message);
            Assert.That(result.Score, Is.EqualTo(1_000_000));

            // The test keeps the scene (ReturnScene None); the library's scene change unloads it.
            var liveScene = UnitySceneManager.GetActiveScene();
            UnitySceneManager.SetActiveScene(UnitySceneManager.CreateScene("AfterTheLive"));
            yield return UnitySceneManager.UnloadSceneAsync(liveScene);
            Assert.That(LiveStageFrame.Current.IsIdentity, Is.True, "the frame goes with the live");
        }

        // Paused in the middle, the run stands still under the pause card, counts down after resuming and goes on
        // from where it stopped; a retry from a second pause plays the level again from the start to a full score.
        [UnityTest]
        public IEnumerator APauseHoldsTheRunAndARetryStartsItOver() => Play(CreateViews(), pause: true);

        // The run is written to the history through the library's recorder, like the original live's, and the result
        // carries the settlement it hands back.
        [UnityTest]
        public IEnumerator ARunIsHandedToTheHistoryRecorder()
        {
            var recorder = new RecordingHistory();
            PlayHistoryRecorder.Current = recorder;
            try
            {
                yield return Play(CreateViews(), recorder: recorder);
            }
            finally
            {
                PlayHistoryRecorder.Current = null;
            }
        }

        // Intro skip, outro skip and result-effect timing follow LiveTimelineSpan just like the native engine:
        // long intro offers intro skip; after the last note the live waits for audible music end + 1s, blocks pause,
        // shows outro skip 1s after the last note, and outro skip stops BGM and starts the result effect immediately.
        [UnityTest]
        public IEnumerator IntroAndOutroSkipsAndResultTimingMatchNativeEngine()
        {
            const string CUE = "custom_next_sekai_skip_timing_test";
            const int RATE = 8000;
            const int SECONDS = 35;
            var clip = AudioClip.Create(CUE, RATE * SECONDS, 1, RATE, false);
            var wave = new float[clip.samples];
            for (int i = 0; i < wave.Length; i++) wave[i] = 0.25f * Mathf.Sin(2f * Mathf.PI * 220f * i / RATE);
            clip.SetData(wave, 0);

            SonolusLevel level;
            using (var stream = File.OpenRead(Path.Combine("Tools/fixtures/next-sekai-stage", LEVEL, "level-data.json.gz")))
            {
                level = SonolusLevel.Load(stream);
            }

            try
            {
                SoundManager.Instance.RegisterPackageAudioClip(CUE, clip);
                PlayResultHandoff.Clear();
                NextSekaiBoot.Publish(new NextSekaiBootData
                {
                    Level = level,
                    MusicCueName = CUE,
                    BgmOffset = level.BgmOffset + 6.0,
                    IsAuto = true,
                    Title = LEVEL,
                    Views = CreateViews(),
                    ChartHash = "stage-skip-hash",
                    ReturnScene = SceneManager.Scene.None,
                });
                UnitySceneManager.LoadScene("NextSekaiLive");
                yield return null;

                NextSekaiLiveController live = null;
                float deadline = Time.realtimeSinceStartup + 90f;
                while (live == null || live.IsInIntro || live.TimelineSpan.EndSeconds <= 0f)
                {
                    Assert.That(Time.realtimeSinceStartup, Is.LessThan(deadline), "intro should finish");
                    if (live == null) live = Object.FindFirstObjectByType<NextSekaiLiveController>();
                    yield return null;
                }

                Assert.That(live.TimelineSpan.HasIntroSkip, Is.True, "long intro should offer intro skip");
                Assert.That(live.TimelineSpan.HasOutroSkip, Is.True, "long music outro should offer outro skip");
                Assert.That(live.TimelineSpan.ResultEffectSeconds, Is.GreaterThanOrEqualTo(SECONDS),
                    "result effect should wait until audible music end + 1s");
                Assert.That(live.IsSkipShown, Is.True, "intro skip should be shown once rhythm game starts");

                double introTarget = live.TimelineSpan.IntroSkipTargetSeconds;
                live.SkipIntro();
                Assert.That(live.IsSkipShown, Is.False, "intro skip should hide once pressed");
                Assert.That(live.TimelineSeconds, Is.GreaterThanOrEqualTo(introTarget),
                    "intro skip should jump timeline to target");

                while (!live.IsInOutro)
                {
                    Assert.That(Time.realtimeSinceStartup, Is.LessThan(deadline), "autoplay should reach outro");
                    Assert.That(live.IsFinished, Is.False, "must not finish before outro");
                    yield return null;
                }

                Assert.That(live.IsFinished, Is.False, "result effect must wait for music end, not start immediately");
                live.Pause();
                Assert.That(live.IsPaused, Is.False, "pause must be ignored during outro, matching native engine");

                while (!live.IsSkipShown)
                {
                    Assert.That(Time.realtimeSinceStartup, Is.LessThan(deadline), "outro skip should appear");
                    Assert.That(live.IsFinished, Is.False, "result effect should still be waiting");
                    yield return null;
                }

                Assert.That(live.TimelineSeconds, Is.GreaterThanOrEqualTo(live.TimelineSpan.OutroSkipAvailableSeconds),
                    "outro skip should only appear after last note + 1s");
                live.SkipOutro();
                Assert.That(live.IsSkipShown, Is.False, "outro skip should hide once pressed");
                Assert.That(live.IsFinished, Is.True, "outro skip should start result effect immediately");
                Assert.That(SoundManager.Instance.GetIngameStatus(), Is.Not.EqualTo(CriWare.CriAtomExPlayback.Status.Playing),
                    "outro skip should stop BGM immediately");

                while (PlayResultHandoff.Pending == null)
                {
                    Assert.That(Time.realtimeSinceStartup, Is.LessThan(deadline), "result handoff should arrive");
                    yield return null;
                }

                var result = PlayResultHandoff.Take();
                Assert.That(result.Kind, Is.EqualTo(PlayResultKind.Completed), result.Message);
                Assert.That(result.Score, Is.EqualTo(1_000_000));
            }
            finally
            {
                SoundManager.Instance.StopIngame();
                Object.Destroy(clip);
            }
        }

        // The visual latency moves the picture, all of it: the stage and the live's views (HUD, background, movie) run
        // on one view clock, the audio timeline moved by the latency; judgement and music stay where they are.
        [UnityTest]
        public IEnumerator TheViewsDrawOnTheStagesViewClockWithAPositiveVisualLatency() => ViewsFollowVisualLatency(120f);

        [UnityTest]
        public IEnumerator TheViewsDrawOnTheStagesViewClockWithANegativeVisualLatency() => ViewsFollowVisualLatency(-120f);

        private static IEnumerator ViewsFollowVisualLatency(float latencyMs)
        {
            SonolusLevel level = LoadArcTest();
            PlayResultHandoff.Clear();
            NextSekaiBoot.Publish(new NextSekaiBootData
            {
                Level = level, BgmOffset = level.BgmOffset, IsAuto = true, Title = LEVEL, Views = CreateViews(skipIntro: true),
                ChartHash = "stage-latency-hash", ReturnScene = SceneManager.Scene.None, VisualLatencyMs = latencyMs,
            });
            UnitySceneManager.LoadScene("NextSekaiLive");
            yield return null;

            NextSekaiLiveController live = null;
            int checkedFrames = 0;
            float until = Time.realtimeSinceStartup + 90f;
            while (PlayResultHandoff.Pending == null)
            {
                Assert.That(Time.realtimeSinceStartup, Is.LessThan(until), "the level should end within a minute and a half");
                if (live == null) live = Object.FindFirstObjectByType<NextSekaiLiveController>();
                if (live != null && !live.IsInIntro && !live.IsPaused && !live.IsInOutro && !live.IsFinished
                    && live.EngineTime >= 1.0 && checkedFrames < 60)
                {
                    double views = live.ViewsDrawnAtSeconds;
                    Assert.That(views - live.TimelineSeconds, Is.EqualTo(latencyMs / 1000.0).Within(1e-6),
                        "the views draw the audio timeline moved by the visual latency");
                    Assert.That(views - live.BgmOffsetSeconds, Is.EqualTo(live.StageDrawChartSeconds).Within(1e-6),
                        "the views and the stage draw the same moment");
                    checkedFrames++;
                }

                yield return null;
            }

            Assert.That(checkedFrames, Is.EqualTo(60));
            var result = PlayResultHandoff.Take();
            Assert.That(result.Kind, Is.EqualTo(PlayResultKind.Completed), result.Message);
            Assert.That(result.Score, Is.EqualTo(1_000_000), "the latency moves the picture, not the judgement");
        }

        private sealed class RecordingHistory : IPlayHistoryRecorder
        {
            internal readonly List<(FreeLiveBootData Boot, LiveScore Score, PlayResultKind Kind, long Length, string SessionId, string Hash, int Rules)> Calls = new();
            internal readonly RankingSettlement Settlement = new(string.Empty, string.Empty, RankingEligibility.Eligible,
                HistorySaveState.Saved, ClearAward.AllPerfect, 0, new RankingStanding(0, null, null), new RankingStanding(0, null, null));

            public RankingSettlement Finish(FreeLiveBootData bootData, LiveScore score, PlayResultKind kind, long musicTimeMs,
                long musicLengthMs, string sessionId, string chartHash, int rulesVersion)
            {
                Calls.Add((bootData, score, kind, musicLengthMs, sessionId, chartHash, rulesVersion));
                return Settlement;
            }
        }

        private static IEnumerator Play(FreeLiveBootData views, bool pause = false, RecordingHistory recorder = null)
        {
            SonolusLevel level;
            using (var stream = File.OpenRead(Path.Combine("Tools/fixtures/next-sekai-stage", LEVEL, "level-data.json.gz")))
            {
                level = SonolusLevel.Load(stream);
            }

            PlayResultHandoff.Clear();
            NextSekaiBoot.Publish(new NextSekaiBootData
            {
                Level = level, BgmOffset = level.BgmOffset, IsAuto = true, Title = LEVEL, Views = views, ChartHash = "stage-hash",
                ReturnScene = SceneManager.Scene.None,
            });
            UnitySceneManager.LoadScene("NextSekaiLive");
            yield return null;

            string output = Path.GetFullPath(Path.Combine("TestResults", "next-sekai"));
            Directory.CreateDirectory(output);
            NextSekaiLiveController live = null;
            string suffix = views != null ? "-views" : "";
            int shot = pause ? _snapshots.Length : 0, mostParticles = 0;
            bool sawIntro = false, retried = false;
            float until = Time.realtimeSinceStartup + 90f;
            while (PlayResultHandoff.Pending == null)
            {
                Assert.That(Time.realtimeSinceStartup, Is.LessThan(until), "the level should end within a minute and a half");
                if (live == null) live = Object.FindFirstObjectByType<NextSekaiLiveController>();
                // Among the views the live's own hit effects play the engine's; alone, the stage draws them.
                if (live != null) mostParticles = Math.Max(mostParticles, views != null ? live.HitCount : live.ParticleCount);
                if (live != null && live.IsInIntro)
                {
                    sawIntro = true;
                    Assert.That(live.EngineTime, Is.LessThan(-1.0), "the clock waits at the start under the info page");
                }

                if (pause && !retried && live != null && live.EngineTime >= 3.0)
                {
                    yield return PauseAndResume(live);
                    live.Pause();
                    Assert.That(live.IsPaused, Is.True);
                    live.Retry();
                    Assert.That(live.IsPaused, Is.False);
                    Assert.That(live.EngineTime, Is.LessThan(0.0), "the level starts over");
                    Assert.That(live.ParticleCount, Is.Zero);
                    Assert.That(live.HeldCount, Is.Zero, "the holds let go");
                    retried = true;
                }

                if (live != null && shot < _snapshots.Length && live.EngineTime >= _snapshots[shot])
                {
                    if (views != null)
                    {
                        Assert.That(live.StageCamera.CompareTag("FrontCamera"), Is.True, "the stage should be drawn by the views' camera");
                        Assert.That(live.StageCamera.transform.Find("NextSekaiStage/NextSekaiQuads"), Is.Not.Null);
                        Assert.That(live.StageCamera.transform.Find("NextSekaiStage/NextSekaiQuads/NextSekaiParticles"), Is.Null,
                            "the live's own hit effects play the engine's");
                        Assert.That(live.PackSlotCount, Is.EqualTo(1), "the pack's tap note is drawn over the atlas");
                        Assert.That(live.PackEffectAtlasCount, Is.Zero);
                    }
                    else
                    {
                        // Alone, the stage and its particles share the camera's distance and the transparent queue:
                        // the order, not the engine's tie-break, puts the particles' light over the stage.
                        Transform quads = live.transform.Find("NextSekaiQuads");
                        Assert.That(quads, Is.Not.Null);
                        Transform particles = quads.Find("NextSekaiParticles");
                        Assert.That(particles, Is.Not.Null, "alone, the stage draws the particles");
                        Assert.That(particles.GetComponent<Renderer>().sortingOrder,
                            Is.GreaterThan(quads.GetComponent<Renderer>().sortingOrder), "the particles draw over the stage");
                    }

                    Capture(live.StageCamera, Path.Combine(output, $"{LEVEL}{suffix}-{_snapshots[shot]:0.0}s.png"));
                    shot++;
                }

                yield return null;
            }

            if (views != null)
            {
                Assert.That(UserDataManager.Instance.FreeLiveBootData, Is.SameAs(views), "the retained boot");
                Assert.That(sawIntro, Is.True, "the song's info page came first");
            }

            Assert.That(retried, Is.EqualTo(pause));
            var result = PlayResultHandoff.Take();
            Assert.That(result.Kind, Is.EqualTo(PlayResultKind.Completed), result.Message);
            Assert.That(result.TotalCombo, Is.GreaterThan(0));
            Assert.That(result.AutoCount, Is.EqualTo(result.TotalCombo));
            Assert.That(result.IsNextSekaiEngine, Is.True);
            Assert.That(result.Score, Is.EqualTo(1_000_000));
            if (recorder != null)
            {
                Assert.That(recorder.Calls, Has.Count.EqualTo(1), "one record per run, however many retries");
                var call = recorder.Calls[0];
                Assert.That(call.Boot, Is.SameAs(views));
                Assert.That(call.Kind, Is.EqualTo(PlayResultKind.Completed));
                Assert.That(call.Score.totalScore, Is.EqualTo(1_000_000));
                Assert.That(call.Hash, Is.EqualTo("stage-hash"));
                Assert.That(call.Rules, Is.EqualTo(PlaySessionContext.RULES_VERSION));
                Assert.That(call.SessionId, Is.Not.Empty);
                Assert.That(result.Settlement, Is.SameAs(recorder.Settlement));
            }
            Assert.That(shot, Is.EqualTo(_snapshots.Length));
            Assert.That(mostParticles, Is.GreaterThan(0), "the hits light up");
            Assert.That(live.ParticleCount, Is.Zero, "the light goes out with the run");
            Assert.That(live.HeldCount, Is.Zero, "the holds let go with the run");
        }

        private static IEnumerator PauseAndResume(NextSekaiLiveController live)
        {
            live.Pause();
            Assert.That(live.IsPaused, Is.True);
            Assert.That(GameObject.Find("LivePausePanel"), Is.Not.Null, "the pause card");
            double held = live.EngineTime;
            int particles = live.ParticleCount, hits = live.HitCount, holds = live.HeldCount;
            for (int i = 0; i < 30; i++) yield return null;
            Assert.That(live.EngineTime, Is.EqualTo(held), "the clock stands still");
            Assert.That(live.ParticleCount, Is.EqualTo(particles), "the hits' light stays as it was");
            Assert.That(live.HitCount, Is.EqualTo(hits), "no hit plays while paused");
            Assert.That(live.HeldCount, Is.EqualTo(holds), "the holds stay lit as they were");

            live.ResumeFromPause();
            Assert.That(live.IsPaused, Is.True, "counting down");
            float countdown = Time.realtimeSinceStartup;
            while (live.IsPaused)
            {
                Assert.That(live.EngineTime, Is.EqualTo(held));
                Assert.That(Time.realtimeSinceStartup - countdown, Is.LessThan(5f), "the countdown ends");
                yield return null;
            }

            Assert.That(Time.realtimeSinceStartup - countdown, Is.GreaterThanOrEqualTo(2.9f), "three seconds");
            yield return null;
            yield return null;
            Assert.That(live.EngineTime, Is.GreaterThan(held), "the run goes on");
            Assert.That(live.EngineTime, Is.LessThan(held + 0.5), "from where it stopped");
        }

        [UnityTest]
        public IEnumerator DeathModeEndsEarlyAsFailed()
        {
            SonolusLevel level = ShortTapLevel(1.5, 4.0);
            FreeLiveBootData views = CreateViews(skipIntro: true);
            PlayResultHandoff.Clear();
            NextSekaiBoot.Publish(new NextSekaiBootData
            {
                Level = level,
                BgmOffset = 0.0,
                IsAuto = false,
                Death = true,
                Title = "death-test",
                Views = views,
                ChartHash = "death-hash",
                ReturnScene = SceneManager.Scene.None,
            });
            UnitySceneManager.LoadScene("NextSekaiLive");
            yield return null;

            float deadline = Time.realtimeSinceStartup + 30f;
            NextSekaiLiveController live = null;
            while (PlayResultHandoff.Pending == null)
            {
                Assert.That(Time.realtimeSinceStartup, Is.LessThan(deadline), "death mode should fail early");
                if (live == null) live = Object.FindFirstObjectByType<NextSekaiLiveController>();
                yield return null;
            }

            PlayResult result = PlayResultHandoff.Take();
            Assert.That(result.Kind, Is.EqualTo(PlayResultKind.Failed));
            Assert.That(result.DeathMode, Is.True);
            Assert.That(result.Miss, Is.EqualTo(1));
        }

        [UnityTest]
        public IEnumerator PerfectModeRetriesAutomaticallyOnNonPerfect()
        {
            var recorder = new RecordingHistory();
            PlayHistoryRecorder.Current = recorder;
            try
            {
                SonolusLevel level = ShortTapLevel(1.5, 3.0);
                FreeLiveBootData views = CreateViews(skipIntro: true);
                PlayResultHandoff.Clear();
                NextSekaiBoot.Publish(new NextSekaiBootData
                {
                    Level = level,
                    BgmOffset = 0.0,
                    IsAuto = false,
                    Perfect = true,
                    Title = "perfect-test",
                    Views = views,
                    ChartHash = "perfect-hash",
                    ReturnScene = SceneManager.Scene.None,
                });
                UnitySceneManager.LoadScene("NextSekaiLive");
                yield return null;

                float deadline = Time.realtimeSinceStartup + 30f;
                NextSekaiLiveController live = null;
                while (recorder.Calls.Count < 1)
                {
                    Assert.That(Time.realtimeSinceStartup, Is.LessThan(deadline), "perfect mode should retry on first miss");
                    if (live == null) live = Object.FindFirstObjectByType<NextSekaiLiveController>();
                    Assert.That(PlayResultHandoff.Pending, Is.Null);
                    yield return null;
                }

                Assert.That(recorder.Calls[0].Kind, Is.EqualTo(PlayResultKind.Retired));
                Assert.That(live.IsFinished, Is.False);
                Assert.That(PlayResultHandoff.Pending, Is.Null);
            }
            finally
            {
                PlayHistoryRecorder.Current = null;
            }
        }

        [UnityTest]
        public IEnumerator ConstantScrollModeCompletesToOneMillion()
        {
            SonolusLevel level = LoadArcTest();
            FreeLiveBootData views = CreateViews(skipIntro: true);
            views.ConstantScroll = true;
            PlayResultHandoff.Clear();
            NextSekaiBoot.Publish(new NextSekaiBootData
            {
                Level = level,
                BgmOffset = level.BgmOffset,
                IsAuto = true,
                ConstantScroll = true,
                Title = LEVEL,
                Views = views,
                ChartHash = "constant-hash",
                ReturnScene = SceneManager.Scene.None,
            });
            UnitySceneManager.LoadScene("NextSekaiLive");
            yield return null;

            float deadline = Time.realtimeSinceStartup + 90f;
            while (PlayResultHandoff.Pending == null)
            {
                Assert.That(Time.realtimeSinceStartup, Is.LessThan(deadline), "constant scroll level should finish");
                yield return null;
            }

            PlayResult result = PlayResultHandoff.Take();
            Assert.That(result.Kind, Is.EqualTo(PlayResultKind.Completed), result.Message);
            Assert.That(result.Score, Is.EqualTo(1_000_000));
            Assert.That(result.ConstantScroll, Is.True);
        }

        [UnityTest]
        public IEnumerator DanSongSupportsRateLifeDamageAndNoPause()
        {
            // Part A: autoplay Dan song at 1.5x completes and reports score to DanLiveSong callbacks.
            bool finished = false;
            PlayResultKind finishKind = default;
            LiveScore finishScore = default;
            bool exited = false;
            bool exitRestart = true;
            var autoDan = new DanLiveSong(100, 100, new DanDamage(0, 1, 3, 6, 10),
                failOnZero: true, isLastSong: false, allowPause: true, rate: 1.5f,
                finish: (kind, score, _) => { finished = true; finishKind = kind; finishScore = score; },
                exit: restart => { exited = true; exitRestart = restart; },
                lifeChanged: null);

            SonolusLevel arcTest = LoadArcTest();
            FreeLiveBootData autoViews = CreateViews(skipIntro: true);
            autoViews.DanSong = autoDan;
            PlayResultHandoff.Clear();
            NextSekaiBoot.Publish(new NextSekaiBootData
            {
                Level = arcTest,
                BgmOffset = arcTest.BgmOffset,
                IsAuto = true,
                DanSong = autoDan,
                Title = LEVEL,
                Views = autoViews,
                ChartHash = "dan-auto-hash",
                ReturnScene = SceneManager.Scene.None,
            });
            UnitySceneManager.LoadScene("NextSekaiLive");
            yield return null;

            float deadline = Time.realtimeSinceStartup + 90f;
            while (!exited)
            {
                Assert.That(Time.realtimeSinceStartup, Is.LessThan(deadline), "dan autoplay should exit");
                yield return null;
            }

            Assert.That(finished, Is.True);
            Assert.That(finishKind, Is.EqualTo(PlayResultKind.Completed));
            Assert.That(finishScore.totalScore, Is.EqualTo(1_000_000));
            Assert.That(exitRestart, Is.False);
            Assert.That(PlayResultHandoff.Pending, Is.Null);

            // Part B: manual Dan song with AllowPause == false and FailOnZero == true drains custom damage to 0 and fails.
            var lifeEvents = new List<int>();
            bool failFinished = false;
            PlayResultKind failKind = default;
            bool failExited = false;
            var failDan = new DanLiveSong(100, 30, new DanDamage(0, 0, 0, 0, 20),
                failOnZero: true, isLastSong: false, allowPause: false, rate: 1f,
                finish: (kind, _, _) => { failFinished = true; failKind = kind; },
                exit: _ => failExited = true,
                lifeChanged: lifeEvents.Add);

            SonolusLevel shortLevel = ShortTapLevel(1.5, 3.0, 4.5);
            FreeLiveBootData failViews = CreateViews(skipIntro: true);
            failViews.DanSong = failDan;
            NextSekaiBoot.Publish(new NextSekaiBootData
            {
                Level = shortLevel,
                BgmOffset = 0.0,
                IsAuto = false,
                DanSong = failDan,
                Title = "dan-fail-test",
                Views = failViews,
                ChartHash = "dan-fail-hash",
                ReturnScene = SceneManager.Scene.None,
            });
            UnitySceneManager.LoadScene("NextSekaiLive");
            yield return null;

            NextSekaiLiveController live = null;
            bool checkedPause = false;
            deadline = Time.realtimeSinceStartup + 30f;
            while (!failExited)
            {
                Assert.That(Time.realtimeSinceStartup, Is.LessThan(deadline), "dan fail song should exit");
                if (live == null) live = Object.FindFirstObjectByType<NextSekaiLiveController>();
                if (live != null && !checkedPause && live.EngineTime >= 0.5)
                {
                    live.Pause();
                    Assert.That(live.IsPaused, Is.False, "no-pause Dan song must ignore Pause()");
                    checkedPause = true;
                }
                yield return null;
            }

            Assert.That(checkedPause, Is.True);
            Assert.That(failFinished, Is.True);
            Assert.That(failKind, Is.EqualTo(PlayResultKind.Failed));
            Assert.That(lifeEvents, Is.EqualTo(new[] { 10, 0 }));
        }

        [UnityTest]
        public IEnumerator PracticeModeSupportsSeekAndMidRunRateChangesWithJudgmentFollows() =>
            RunPracticeSeekAndRateTest(true);

        [UnityTest]
        public IEnumerator PracticeModeSupportsSeekAndMidRunRateChangesWithFixedJudgment() =>
            RunPracticeSeekAndRateTest(false);

        private IEnumerator RunPracticeSeekAndRateTest(bool judgmentFollows)
        {
            SonolusLevel level = LoadArcTest();
            var template = new PracticeTemplate("test", new[] { PracticeStep.Play(1f) });
            var plan = new PracticePlan(0.0, 9.5, template, (_, _) => { },
                speedFollows: true, judgmentFollows: judgmentFollows, recordResult: true,
                kind: PracticePlanKind.Practice);
            FreeLiveBootData views = CreateViews(skipIntro: true);
            views.Practice = plan;
            PlayResultHandoff.Clear();
            NextSekaiBoot.Publish(new NextSekaiBootData
            {
                Level = level,
                BgmOffset = level.BgmOffset,
                IsAuto = true,
                Practice = plan,
                Title = LEVEL,
                Views = views,
                ChartHash = "practice-hash",
                ReturnScene = SceneManager.Scene.None,
            });
            UnitySceneManager.LoadScene("NextSekaiLive");
            yield return null;

            float deadline = Time.realtimeSinceStartup + 90f;
            NextSekaiLiveController live = null;
            bool changedMidRunRate = false;
            bool verifiedSeek = false;
            while (PlayResultHandoff.Pending == null)
            {
                Assert.That(Time.realtimeSinceStartup, Is.LessThan(deadline), "practice run should finish");
                if (live == null) live = Object.FindFirstObjectByType<NextSekaiLiveController>();

                // An autoplay Perfect breaks the combo as in ScoreLogic (no fake-Perfect mode here), so the first
                // judged note is seen by the score, not the combo.
                if (live?.PracticeControls != null && !changedMidRunRate && live.CurrentScore.autoCount >= 1)
                {
                    int scoreBefore = live.CurrentScore.totalScore;
                    int autoBefore = live.CurrentScore.autoCount;
                    int comboBefore = live.CurrentScore.combo;
                    live.PracticeControls.SetRate(1.5);
                    yield return null;
                    Assert.That(live.CurrentScore.totalScore, Is.GreaterThanOrEqualTo(scoreBefore),
                        "mid-run rate change must preserve score");
                    Assert.That(live.CurrentScore.autoCount, Is.GreaterThanOrEqualTo(autoBefore),
                        "mid-run rate change must keep the judged notes");
                    Assert.That(live.CurrentScore.combo, Is.GreaterThanOrEqualTo(comboBefore),
                        "mid-run rate change must preserve combo");
                    changedMidRunRate = true;
                }
                else if (live?.PracticeControls != null && changedMidRunRate && !verifiedSeek && live.EngineTime >= 4.0)
                {
                    // Pause, seek backward to start, unpause, and play through at 1.25x to finish cleanly.
                    live.PracticeControls.TogglePause();
                    Assert.That(live.PracticeControls.Paused, Is.True);
                    live.PracticeControls.Seek(0.0);
                    live.PracticeControls.SetRate(1.25);
                    live.PracticeControls.TogglePause();
                    while (live.PracticeControls.PositionSeconds < 0.2)
                    {
                        Assert.That(Time.realtimeSinceStartup, Is.LessThan(deadline), "practice resume countdown should end");
                        yield return null;
                    }
                    verifiedSeek = true;
                }

                yield return null;
            }

            Assert.That(changedMidRunRate, Is.True);
            Assert.That(verifiedSeek, Is.True);
            PlayResult result = PlayResultHandoff.Take();
            Assert.That(result.Kind, Is.EqualTo(PlayResultKind.Completed), result.Message);
            Assert.That(result.IsPractice, Is.True);
            Assert.That(result.RateLow, Is.EqualTo(1.0).Within(1e-4));
            Assert.That(result.RateHigh, Is.EqualTo(1.5).Within(1e-4));
            Assert.That(result.JudgmentFollowsRate, Is.EqualTo(judgmentFollows));
        }

        private static SonolusLevel LoadArcTest()
        {
            using var stream = File.OpenRead(Path.Combine("Tools/fixtures/next-sekai-stage", LEVEL, "level-data.json.gz"));
            return SonolusLevel.Load(stream);
        }

        private static SonolusLevel ShortTapLevel(params double[] beats)
        {
            SonolusLevel arcTest = LoadArcTest();
            var entities = arcTest.Entities
                .Where(e => !e.Archetype.EndsWith("Note", StringComparison.Ordinal) && e.Archetype != "Connector")
                .ToList();
            for (int i = 0; i < beats.Length; i++)
            {
                entities.Add(new SonolusLevelEntity("NormalTapNote", $"short_tap_{i}", new SonolusLevelValue[]
                {
                    new SonolusLevelValue("#BEAT", beats[i], null),
                    new SonolusLevelValue("#TIMESCALE_GROUP", 0, "8_#TIMESCALE_GROUP"),
                    new SonolusLevelValue("stage", 0, "1_Stage"),
                    new SonolusLevelValue("lane", 0.0, null),
                    new SonolusLevelValue("size", 1.0, null),
                }));
            }

            return new SonolusLevel(0.0, entities);
        }

        /// <summary>The views' boot the library makes for a dynamic-stage live (LegacyLiveBootAdapter.CreateStageViews), without a package.</summary>
        private static FreeLiveBootData CreateViews(bool skipIntro = false)
        {
            var settings = new LiveSettingData
            {
                ShowAccuracyBar = false,
                CustomMusicScoreMusicInfoDisplayMode = skipIntro
                    ? LiveSettingData.MUSIC_INFO_DISPLAY_MODE_SKIP
                    : LiveSettingData.MUSIC_INFO_DISPLAY_MODE_CUSTOM_SCORE,
            };
            var boot = new FreeLiveBootData(0, "master", 0, 0, LivePlayMode.Free, LiveMusicData.CollaborationModeState.Off, MusicCategory.image)
            {
                LiveEventData = new LiveEventData(Array.Empty<IngameLotterySkill>(), Array.Empty<IngameComboCutin>(), 0, true),
                LiveSettingData = settings,
                MaterialAudio = new LiveMaterialAudio(null),
                MVQualityType = settings.QualityType,
                MusicCategory = MusicCategory.image,
                IsAuto = true,
                IsCustomMusicScore = true,
                CustomMusicScoreTitle = LEVEL,
            };
            boot.MusicData.Music = new MasterMusic { id = 0, title = LEVEL };
            boot.MusicData.Difficulty = new MasterMusicDifficulty { id = MasterMusicDifficulty.INVALID_ID, musicDifficulty = "master" };
            boot.MusicData.Score = new MasterPlayLevelScore { liveType = LiveType.solo.ToString() };
            boot.MusicData.PlayStartEffectEnabled = !skipIntro;
            boot.NoteSkin = PackNotes();
            boot.HitFxSkin = PackEffects();
            return boot;
        }

        /// <summary>A resource pack's tap note: a plain magenta body where the skin's body is, so the shots show it.</summary>
        private static LiveNoteSkin PackNotes()
        {
            const int WIDTH = 354, HEIGHT = 186;
            var pixels = new Color32[WIDTH * HEIGHT];
            for (int y = 0; y < HEIGHT; y++)
            {
                for (int x = 0; x < WIDTH; x++)
                {
                    // Rows from the top: the body covers 49 to 132 of the sprite, 55 to 299 across.
                    int row = HEIGHT - 1 - y;
                    bool body = row >= 49 && row <= 132 && x >= 55 && x <= 299;
                    pixels[y * WIDTH + x] = body ? new Color32(230, 40, 200, 255) : new Color32(230, 40, 200, 0);
                }
            }

            var texture = new Texture2D(WIDTH, HEIGHT, TextureFormat.RGBA32, false);
            texture.SetPixels32(pixels);
            texture.Apply();
            var skin = new LiveNoteSkin();
            skin.Bind("notes.notes_2", texture, new MaterialSpriteSlot { Width = WIDTH, Height = HEIGHT });
            return skin;
        }

        /// <summary>
        /// A resource pack's hit effects: one magenta atlas for the slide hits and the held slide's glow, so the shots
        /// show them.
        /// </summary>
        private static LiveHitEffectSkin PackEffects()
        {
            const int SIZE = 64;
            var pixels = new Color32[SIZE * SIZE];
            for (int i = 0; i < pixels.Length; i++) pixels[i] = new Color32(230, 40, 200, 160);
            var texture = new Texture2D(SIZE, SIZE, TextureFormat.RGBA32, false);
            texture.SetPixels32(pixels);
            texture.Apply();
            var skin = new LiveHitEffectSkin();
            skin.Bind("hitFx.long.aura", texture, new MaterialSpriteSlot { Width = SIZE, Height = SIZE });
            skin.Bind("hitFx.long.hold.aura", texture, new MaterialSpriteSlot { Width = SIZE, Height = SIZE });
            return skin;
        }

        private static void Capture(Camera camera, string path)
        {
            // The screen's own size: the views lay themselves out for the screen, not for the target.
            var target = RenderTexture.GetTemporary(Mathf.Max(1, Screen.width), Mathf.Max(1, Screen.height), 24);
            var previous = camera.targetTexture;
            var active = RenderTexture.active;
            try
            {
                camera.targetTexture = target;
                camera.Render();
                RenderTexture.active = target;
                var texture = new Texture2D(target.width, target.height, TextureFormat.RGB24, false);
                texture.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0);
                texture.Apply();
                File.WriteAllBytes(path, texture.EncodeToPNG());
                Object.Destroy(texture);
            }
            finally
            {
                camera.targetTexture = previous;
                RenderTexture.active = active;
                RenderTexture.ReleaseTemporary(target);
            }
        }
    }
}
