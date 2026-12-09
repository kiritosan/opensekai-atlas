using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using OpenSekai.NextSekai;
using OpenSekai.Shared.Live.Simulation;

namespace OpenSekai.Tests.Core
{
    public sealed class NextSekaiTimelineBoundsTests
    {
        private const string ENGINE_DIRECTORY = "Assets/Game/Resources/NextSekai";
        private const string FIXTURE_DIRECTORY = "Tools/fixtures/next-sekai-stage";

        private static SonolusEngine _engine;

        [OneTimeSetUp]
        public void LoadEngine()
        {
            if (_engine != null) return;
            using (var play = File.OpenRead(Path.Combine(ENGINE_DIRECTORY, "EnginePlay.bytes")))
            using (var configuration = File.OpenRead(Path.Combine(ENGINE_DIRECTORY, "EngineConfiguration.bytes")))
            {
                _engine = SonolusEngine.Load(play, configuration,
                    File.ReadAllBytes(Path.Combine(ENGINE_DIRECTORY, "EngineRom.bytes")));
            }
        }

        [Test]
        public void StaticInitialStageAndCameraKeyframesDoNotPullFirstActivityEarlier()
        {
            var level = BuildLevel(
                E("CameraChange", "cam0", V("#BEAT", 0), V("zoom", 1), V("ease", 1), R("next", "cam1")),
                E("CameraChange", "cam1", V("#BEAT", 10), V("zoom", 1), V("ease", 1)),
                E("StageMaskChange", "mask0", R("stage", "stage0"), V("#BEAT", 0), V("lane", 0), V("size", 6), V("ease", 1)),
                E("Stage", "stage0", V("fromStart", 1), V("untilEnd", 1), R("firstMaskChange", "mask0")),
                E("NormalTapNote", null, V("#BEAT", 20), R("#TIMESCALE_GROUP", "tsg"), R("stage", "stage0"), V("lane", 0), V("size", 1)));

            SonolusTimelineBounds bounds = Compute(level);

            Assert.That(bounds.HasNotes, Is.True);
            Assert.That(bounds.FirstNote, Is.EqualTo(10.0).Within(1e-6));
            Assert.That(bounds.FirstActivity, Is.EqualTo(10.0).Within(1e-6));
            Assert.That(bounds.LastNote, Is.EqualTo(10.0).Within(1e-6));
        }

        [Test]
        public void AnimatedStageIntroBeforeFirstNoteLowersFirstActivityAndDisablesEarlySkip()
        {
            var level = BuildLevel(
                E("StageMaskChange", "mask0", R("stage", "stage0"), V("#BEAT", 0), V("lane", 0), V("size", 0), V("ease", 2), R("next", "mask1")),
                E("StageMaskChange", "mask1", R("stage", "stage0"), V("#BEAT", 10), V("lane", 0), V("size", 6), V("ease", 1)),
                E("Stage", "stage0", V("fromStart", 1), V("untilEnd", 1), R("firstMaskChange", "mask0")),
                E("NormalTapNote", null, V("#BEAT", 10), R("#TIMESCALE_GROUP", "tsg"), R("stage", "stage0"), V("lane", 0), V("size", 1)));

            SonolusTimelineBounds bounds = Compute(level);
            var span = new LiveTimelineSpan(0f, 60f, (float)bounds.FirstActivity, (float)bounds.LastNote, 1f);

            Assert.That(bounds.FirstNote, Is.EqualTo(5.0).Within(1e-6));
            Assert.That(bounds.FirstActivity, Is.EqualTo(0.0).Within(1e-6));
            Assert.That(span.HasIntroSkip, Is.False);
        }

        [Test]
        public void StepEasedCameraChangeCountsAtTargetBeatNotInitialBeat()
        {
            var level = BuildLevel(
                E("CameraChange", "cam0", V("#BEAT", 0), V("zoom", 1), V("ease", 0), R("next", "cam1")),
                E("CameraChange", "cam1", V("#BEAT", 12), V("zoom", 1.5), V("ease", 0)),
                E("NormalTapNote", null, V("#BEAT", 20), R("#TIMESCALE_GROUP", "tsg"), V("lane", 0), V("size", 1)));

            SonolusTimelineBounds bounds = Compute(level);

            Assert.That(bounds.FirstNote, Is.EqualTo(10.0).Within(1e-6));
            Assert.That(bounds.FirstActivity, Is.EqualTo(6.0).Within(1e-6));
        }

        [Test]
        public void DelayedVisibleStageAppearanceCountsWhileHiddenSpawnWaitsForFadeIn()
        {
            var visibleStage = BuildLevel(
                E("StageMaskChange", "mask0", R("stage", "stage0"), V("#BEAT", 8), V("lane", 0), V("size", 6), V("ease", 1)),
                E("Stage", "stage0", V("fromStart", 0), V("untilEnd", 1), R("firstMaskChange", "mask0")),
                E("NormalTapNote", null, V("#BEAT", 20), R("#TIMESCALE_GROUP", "tsg"), R("stage", "stage0"), V("lane", 0), V("size", 1)));

            var hiddenSpawn = BuildLevel(
                E("StageStyleChange", "style0", R("stage", "stage0"), V("#BEAT", 0),
                    V("laneAlpha", 0), V("judgeLineAlpha", 0), V("divisionLineAlpha", 0), V("noteAlpha", 0),
                    V("ease", 0), R("next", "style1")),
                E("StageStyleChange", "style1", R("stage", "stage0"), V("#BEAT", 12),
                    V("laneAlpha", 1), V("judgeLineAlpha", 1), V("divisionLineAlpha", 1), V("noteAlpha", 1),
                    V("ease", 1)),
                E("Stage", "stage0", V("fromStart", 0), V("untilEnd", 1), R("firstStyleChange", "style0")),
                E("NormalTapNote", null, V("#BEAT", 20), R("#TIMESCALE_GROUP", "tsg"), R("stage", "stage0"), V("lane", 0), V("size", 1)));

            Assert.That(Compute(visibleStage).FirstActivity, Is.EqualTo(4.0).Within(1e-6));
            Assert.That(Compute(hiddenSpawn).FirstActivity, Is.EqualTo(6.0).Within(1e-6));
        }

        [Test]
        public void VisualNotesPullFirstActivityEarlierWithoutExtendingLastNote()
        {
            var level = BuildLevel(
                E("AnchorNote", null, V("#BEAT", 2), R("#TIMESCALE_GROUP", "tsg"), V("lane", 0), V("size", 2)),
                E("NormalTapNote", null, V("#BEAT", 10), R("#TIMESCALE_GROUP", "tsg"), V("lane", 0), V("size", 1)),
                E("FakeNormalTapNote", null, V("#BEAT", 30), R("#TIMESCALE_GROUP", "tsg"), V("lane", 0), V("size", 1)));

            SonolusTimelineBounds bounds = Compute(level);

            Assert.That(bounds.FirstActivity, Is.EqualTo(1.0).Within(1e-6));
            Assert.That(bounds.FirstNote, Is.EqualTo(5.0).Within(1e-6));
            Assert.That(bounds.LastNote, Is.EqualTo(5.0).Within(1e-6));
        }

        [Test]
        public void UpstreamFixturesDistinguishStaticStagesFromAnimatedIntros()
        {
            SonolusTimelineBounds arc = ComputeFixture("arc-test");
            SonolusTimelineBounds elevation = ComputeFixture("elevation-demo");
            SonolusTimelineBounds test = ComputeFixture("test");

            Assert.That(arc.FirstActivity, Is.EqualTo(arc.FirstNote).Within(1e-6));
            Assert.That(elevation.FirstActivity, Is.LessThan(elevation.FirstNote));
            Assert.That(test.FirstActivity, Is.EqualTo(0.0).Within(1e-6));
            Assert.That(test.FirstNote, Is.GreaterThan(0.0));
        }

        private static SonolusTimelineBounds ComputeFixture(string name)
        {
            using (var stream = File.OpenRead(Path.Combine(FIXTURE_DIRECTORY, name, "level-data.json.gz")))
            {
                return Compute(SonolusLevel.Load(stream));
            }
        }

        private static SonolusTimelineBounds Compute(SonolusLevel level)
        {
            var runtime = new SonolusPlayRuntime(_engine, level.PlayableBy(_engine), new NullSonolusPlayHost(), 16.0 / 9.0);
            runtime.Prepare();
            return SonolusTimelineBounds.Compute(runtime);
        }

        private static SonolusLevel BuildLevel(params SonolusLevelEntity[] extra)
        {
            var entities = new List<SonolusLevelEntity>
            {
                E("Initialization", null, V("revision", 1), V("initialLife", 1000)),
                E("#BPM_CHANGE", null, V("#BEAT", 0), V("#BPM", 120)),
                E("#TIMESCALE_GROUP", "tsg", R("first", "tsc0")),
                E("#TIMESCALE_CHANGE", "tsc0", V("#BEAT", 0), V("#TIMESCALE", 1), R("#TIMESCALE_GROUP", "tsg")),
            };
            entities.AddRange(extra);
            return new SonolusLevel(0.0, entities);
        }

        private static SonolusLevelEntity E(string archetype, string name, params SonolusLevelValue[] values) =>
            new SonolusLevelEntity(archetype, name, values);

        private static SonolusLevelValue V(string name, double value) =>
            new SonolusLevelValue(name, value, null);

        private static SonolusLevelValue R(string name, string reference) =>
            new SonolusLevelValue(name, 0.0, reference);
    }
}
