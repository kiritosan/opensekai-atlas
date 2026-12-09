using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using OpenSekai.NextSekai;

namespace OpenSekai.Tests.Core
{
    /// <summary>
    /// Unit tests for Next SEKAI engine extensions supporting Practice, Dan, Special Modes, rate scaling and seeking.
    /// </summary>
    public class NextSekaiModeTests
    {
        private const string ENGINE_DIRECTORY = "Assets/Game/Resources/NextSekai";
        private const string FIXTURE_DIRECTORY = "Tools/fixtures/next-sekai-stage";
        private const double FPS = 60.0;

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

        [TestCase(-0.3)]
        [TestCase(0.1)]
        [TestCase(0.45)]
        public void TheDrawClockCanLeadOrLagAPlayWithoutMovingTheJudgment(double drawLead)
        {
            SonolusLevel level = OnArcTestStage(new[] { TapNote("tap", 4.0, 0.0, 1.0) });
            var runtime = new SonolusPlayRuntime(_engine, level, new NullSonolusPlayHost(), 16.0 / 9.0,
                inputOffsetSeconds: drawLead);
            runtime.Prepare();
            int tap = FindEntity(runtime, "NormalTapNote");
            Assert.That(runtime.EntityData(tap, SonolusPlayRuntime.NOTE_INPUT_INTERVAL_START), Is.EqualTo(
                runtime.EntityData(tap, SonolusPlayRuntime.NOTE_UNADJUSTED_INPUT_INTERVAL_START) + drawLead).Within(1e-9));
            Assert.That(RunSingleTapAt(runtime, tap, 4.0, drawLead), Is.EqualTo(SonolusJudgmentTally.JUDGMENT_PERFECT));
        }

        [Test]
        public void InputIntervalOffsetsMatchThePinnedEngine()
        {
            JObject layout;
            using (var stream = File.OpenRead(Path.Combine(FIXTURE_DIRECTORY, "engine-layout.json.gz")))
            {
                layout = SonolusEngineFile.ReadObject(stream);
            }

            int checkedNotes = 0;
            foreach (var archetype in _engine.Archetypes.Where(a => a.Name.EndsWith("Note", StringComparison.Ordinal)))
            {
                var data = (JObject)layout["archetypes"][archetype.Name]?["data"];
                if (data == null || data["input_interval.start"] == null) continue;

                Assert.That((int)data["input_interval.start"], Is.EqualTo(SonolusPlayRuntime.NOTE_INPUT_INTERVAL_START), archetype.Name);
                Assert.That((int)data["input_interval.end"], Is.EqualTo(SonolusPlayRuntime.NOTE_INPUT_INTERVAL_END), archetype.Name);
                Assert.That((int)data["unadjusted_input_interval.start"],
                    Is.EqualTo(SonolusPlayRuntime.NOTE_UNADJUSTED_INPUT_INTERVAL_START), archetype.Name);
                Assert.That((int)data["unadjusted_input_interval.end"],
                    Is.EqualTo(SonolusPlayRuntime.NOTE_UNADJUSTED_INPUT_INTERVAL_END), archetype.Name);
                checkedNotes++;
            }

            Assert.That(checkedNotes, Is.GreaterThan(30));
        }

        [Test]
        public void TransformScrollFlattensAndScalesPreservingEntityIndices()
        {
            var level = LoadFixtureLevel("arc-test");
            var withChanges = new List<SonolusLevelEntity>(level.Entities)
            {
                new SonolusLevelEntity("#TIMESCALE_GROUP", "custom_group", new[]
                {
                    new SonolusLevelValue("first", 0, "custom_ts_1"),
                    new SonolusLevelValue("forceNoteSpeed", 2.0, null),
                }),
                new SonolusLevelEntity("#TIMESCALE_CHANGE", "custom_ts_1", new[]
                {
                    new SonolusLevelValue("#BEAT", 2.0, null),
                    new SonolusLevelValue("#TIMESCALE", 3.0, null),
                    new SonolusLevelValue("#TIMESCALE_SKIP", 1.5, null),
                    new SonolusLevelValue("#TIMESCALE_EASE", 1.0, null),
                    new SonolusLevelValue("transitionStyle", 2.0, null),
                    new SonolusLevelValue("#TIMESCALE_GROUP", 0, "custom_group"),
                }),
                new SonolusLevelEntity("StagePivotChange", "custom_pivot", new[]
                {
                    new SonolusLevelValue("#BEAT", 2.0, null),
                    new SonolusLevelValue("yBeatOffset", 4.0, null),
                    new SonolusLevelValue("stage", 0, "1_Stage"),
                }),
                new SonolusLevelEntity("NormalTapNote", "ungrouped_tap", new[]
                {
                    new SonolusLevelValue("#BEAT", 4.0, null),
                    new SonolusLevelValue("stage", 0, "1_Stage"),
                    new SonolusLevelValue("lane", 0, null),
                    new SonolusLevelValue("size", 1, null),
                }),
            };
            var source = new SonolusLevel(level.BgmOffset, withChanges);

            SonolusLevel flattened = source.TransformScroll(_engine, constantScroll: true, scrollMultiplier: 1.0);
            SonolusLevelEntity flatGroup = flattened.Entities.Single(e => e.Name == "custom_group");
            Assert.That(flatGroup.Data.Any(d => d.Name == "forceNoteSpeed"), Is.False);
            SonolusLevelEntity flatChange = flattened.Entities.Single(e => e.Name == "custom_ts_1");
            Assert.That(flatChange.Data.Single(d => d.Name == "#TIMESCALE").Value, Is.EqualTo(1.0));
            Assert.That(flatChange.Data.Single(d => d.Name == "#TIMESCALE_SKIP").Value, Is.EqualTo(0.0));
            Assert.That(flatChange.Data.Single(d => d.Name == "#TIMESCALE_EASE").Value, Is.EqualTo(0.0));
            Assert.That(flatChange.Data.Single(d => d.Name == "transitionStyle").Value, Is.EqualTo(0.0));

            SonolusLevel scaled = source.TransformScroll(_engine, constantScroll: false, scrollMultiplier: 2.0);
            Assert.That(scaled.Entities.Count, Is.GreaterThanOrEqualTo(source.Entities.Count));
            for (int i = 0; i < source.Entities.Count; i++)
            {
                Assert.That(scaled.Entities[i].Name, Is.EqualTo(source.Entities[i].Name), $"Entity {i} shifted index");
                Assert.That(scaled.Entities[i].Archetype, Is.EqualTo(source.Entities[i].Archetype), $"Entity {i} changed archetype");
            }

            SonolusLevelEntity scaledChange = scaled.Entities.Single(e => e.Name == "custom_ts_1");
            Assert.That(scaledChange.Data.Single(d => d.Name == "#TIMESCALE").Value, Is.EqualTo(6.0));
            Assert.That(scaledChange.Data.Single(d => d.Name == "#TIMESCALE_SKIP").Value, Is.EqualTo(3.0));
            SonolusLevelEntity scaledPivot = scaled.Entities.Single(e => e.Name == "custom_pivot");
            Assert.That(scaledPivot.Data.Single(d => d.Name == "yBeatOffset").Value, Is.EqualTo(8.0));

            SonolusLevelEntity ungrouped = scaled.Entities.Single(e => e.Name == "ungrouped_tap");
            string syntheticGroup = ungrouped.Data.Single(d => d.Name == "#TIMESCALE_GROUP").Reference;
            Assert.That(syntheticGroup, Does.StartWith("__os_ts_group_"));
            SonolusLevelEntity groupEntity = scaled.Entities.Single(e => e.Name == syntheticGroup);
            string markerName = groupEntity.Data.Single(d => d.Name == "first").Reference;
            SonolusLevelEntity markerEntity = scaled.Entities.Single(e => e.Name == markerName);
            Assert.That(markerEntity.Data.Single(d => d.Name == "#TIMESCALE").Value, Is.EqualTo(2.0));
        }

        [Test]
        public void RuntimeTimeScaleScalesBeatToTimeBpmAndJudgmentWindow()
        {
            SonolusLevel level = OnArcTestStage(new[]
            {
                TapNote("tap_at_4", beat: 4.0, lane: 0.0, size: 1.0),
            });

            var runtime1x = new SonolusPlayRuntime(_engine, level, new NullSonolusPlayHost(), 16.0 / 9.0, timeScale: 1.0);
            runtime1x.Prepare();
            var runtime2x = new SonolusPlayRuntime(_engine, level, new NullSonolusPlayHost(), 16.0 / 9.0, timeScale: 2.0);
            runtime2x.Prepare();

            int tap1 = FindEntity(runtime1x, "NormalTapNote");
            int tap2 = FindEntity(runtime2x, "NormalTapNote");
            Assert.That(runtime1x.EntityData(tap1, SonolusAutoplay.NOTE_TARGET_TIME), Is.EqualTo(4.0).Within(1e-6));
            Assert.That(runtime2x.EntityData(tap2, SonolusAutoplay.NOTE_TARGET_TIME), Is.EqualTo(2.0).Within(1e-6));

            // At 2x playback speed, 35ms physical offset equals 70ms chart time.
            // JudgmentFollows = true uses timeScale = 1.0 (offset 70ms -> Great);
            // JudgmentFollows = false uses timeScale = 2.0 (offset 35ms -> Perfect).
            double judgmentFollows = RunSingleTapAt(runtime1x, tap1, hitTime: 4.070);
            double judgmentFixed = RunSingleTapAt(runtime2x, tap2, hitTime: 2.035);

            Assert.That(judgmentFollows, Is.EqualTo(SonolusJudgmentTally.JUDGMENT_GREAT));
            Assert.That(judgmentFixed, Is.EqualTo(SonolusJudgmentTally.JUDGMENT_PERFECT));
        }

        [Test]
        public void RuntimeAndAutoplaySeekForwardBackwardAndClipEndExclusive()
        {
            SonolusLevel level = OnArcTestStage(new[]
            {
                TapNote("tap_1", beat: 2.0, lane: -1.0, size: 1.0),
                TapNote("tap_2", beat: 4.0, lane: 0.0, size: 1.0),
                TapNote("tap_3", beat: 6.0, lane: 1.0, size: 1.0),
                TapNote("tap_4", beat: 8.0, lane: 2.0, size: 1.0),
            });

            var runtime = new SonolusPlayRuntime(_engine, level, new NullSonolusPlayHost(), 16.0 / 9.0);
            runtime.Prepare();
            runtime.CapturePreparedSnapshot();
            var autoplay = new SonolusAutoplay(runtime);

            // Seek forward to [3.0, 7.0): tap_1 skipped, tap_2 and tap_3 played to Perfect, tap_4 untouched.
            runtime.Seek(3.0, endExclusiveTime: 7.0);
            autoplay.Seek(3.0, endExclusiveEngineTime: 7.0);
            var midTally = new SonolusJudgmentTally(runtime, auto: false, endExclusiveTime: 7.0);
            Assert.That(midTally.NoteCount, Is.EqualTo(4));
            Assert.That(midTally.Remaining, Is.EqualTo(2));

            StepUntil(runtime, autoplay, midTally, startTime: 3.0, untilTime: 9.0);
            Assert.That(midTally.Score.perfectCount, Is.EqualTo(2));
            Assert.That(midTally.Score.missCount, Is.Zero);
            Assert.That(midTally.Remaining, Is.Zero);

            // Rewind backward to 1.0 with no endExclusive: all 4 notes restored and played to Perfect.
            runtime.Seek(1.0);
            autoplay.Seek(1.0);
            var fullTally = new SonolusJudgmentTally(runtime, auto: false);
            Assert.That(fullTally.Remaining, Is.EqualTo(4));

            StepUntil(runtime, autoplay, fullTally, startTime: 1.0, untilTime: 10.0);
            Assert.That(fullTally.Score.perfectCount, Is.EqualTo(4));
            Assert.That(fullTally.Score.totalScore, Is.EqualTo(1_000_000));
            Assert.That(fullTally.Remaining, Is.Zero);
        }

        [Test]
        public void SeekWithSkipDespawnedAndTallyCarryOverPreservesPriorScore()
        {
            SonolusLevel level = OnArcTestStage(new[]
            {
                TapNote("tap_1", beat: 2.0, lane: -1.0, size: 1.0),
                TapNote("tap_2", beat: 5.0, lane: 1.0, size: 1.0),
            });

            var runtime1x = new SonolusPlayRuntime(_engine, level, new NullSonolusPlayHost(), 16.0 / 9.0, timeScale: 1.0);
            runtime1x.Prepare();
            var autoplay1x = new SonolusAutoplay(runtime1x);
            var tally1x = new SonolusJudgmentTally(runtime1x, auto: false);

            StepUntil(runtime1x, autoplay1x, tally1x, startTime: 0.0, untilTime: 3.5);
            Assert.That(tally1x.Score.perfectCount, Is.EqualTo(1));
            Assert.That(tally1x.Score.combo, Is.EqualTo(1));

            var despawned = new bool[runtime1x.LevelEntityCount];
            for (int e = 0; e < despawned.Length; e++)
                despawned[e] = runtime1x.StateOf(e) == SonolusPlayRuntime.STATE_DESPAWNED;

            // Rebuild at timeScale = 2.0 (beat 5 -> 2.5s) and seek to 1.75s with despawned notes carried over.
            var runtime2x = new SonolusPlayRuntime(_engine, level, new NullSonolusPlayHost(), 16.0 / 9.0, timeScale: 2.0);
            runtime2x.Prepare();
            runtime2x.CapturePreparedSnapshot();
            runtime2x.Seek(1.75, double.PositiveInfinity, skipDespawned: despawned);
            var autoplay2x = new SonolusAutoplay(runtime2x);
            autoplay2x.Seek(1.75);
            var carriedTally = new SonolusJudgmentTally(runtime2x, tally1x);
            Assert.That(carriedTally.Remaining, Is.EqualTo(1));
            Assert.That(carriedTally.Score.perfectCount, Is.EqualTo(1));

            StepUntil(runtime2x, autoplay2x, carriedTally, startTime: 1.75, untilTime: 4.0);
            Assert.That(carriedTally.Score.perfectCount, Is.EqualTo(2));
            Assert.That(carriedTally.Score.combo, Is.EqualTo(2));
            Assert.That(carriedTally.Score.totalScore, Is.EqualTo(1_000_000));
        }

        [Test]
        public void JudgmentTallyHandlesStandardDanDeathPerfectAndPracticeOptions()
        {
            // Standard mode: Miss on NormalTapNote costs min(500, ceil(20 * 1000 / total)), Miss on DamageNote costs 40.
            SonolusLevel damageLevel = OnArcTestStage(new[]
            {
                TapNote("tap_1", beat: 2.0, lane: 0.0, size: 1.0),
                DamageNote("dmg_1", beat: 3.0, lane: 0.0, size: 1.0),
            });
            var rtStd = new SonolusPlayRuntime(_engine, damageLevel, new NullSonolusPlayHost(), 16.0 / 9.0);
            rtStd.Prepare();
            var tallyStd = new SonolusJudgmentTally(rtStd, auto: false);
            var tapEntity = FindEntity(rtStd, "NormalTapNote");
            var dmgEntity = FindEntity(rtStd, "DamageNote");
            // Step with no input: tap_1 misses, dmg_1 is dodged (Perfect) -> 1000 - 500 = 500.
            StepRange(rtStd, tallyStd, 0.0, 5.0);
            Assert.That(rtStd.StateOf(tapEntity), Is.EqualTo(SonolusPlayRuntime.STATE_DESPAWNED));
            Assert.That(rtStd.StateOf(dmgEntity), Is.EqualTo(SonolusPlayRuntime.STATE_DESPAWNED));
            Assert.That(tallyStd.Score.missCount, Is.EqualTo(1));
            Assert.That(tallyStd.Score.life, Is.EqualTo(500));

            // Dan custom damage + StopOnLifeZero + LifeChanged + DrainLife.
            SonolusLevel twoTaps = OnArcTestStage(new[]
            {
                TapNote("tap_1", beat: 2.0, lane: 0.0, size: 1.0),
                TapNote("tap_2", beat: 4.0, lane: 0.0, size: 1.0),
            });
            var rtDan = new SonolusPlayRuntime(_engine, twoTaps, new NullSonolusPlayHost(), 16.0 / 9.0);
            rtDan.Prepare();
            var danTally = new SonolusJudgmentTally(rtDan, auto: false, new SonolusTallyOptions
            {
                InitialLife = 30,
                UseCustomDamage = true,
                DamageMiss = 25,
                StopOnLifeZero = true,
            });
            var lifeEvents = new List<int>();
            danTally.LifeChanged += lifeEvents.Add;
            StepRange(rtDan, danTally, 0.0, 5.5);
            Assert.That(danTally.Score.life, Is.Zero);
            Assert.That(danTally.LifeZero, Is.True);
            Assert.That(danTally.Stopped, Is.True);
            Assert.That(lifeEvents, Is.EqualTo(new[] { 5, 0 }));

            var rtDrain = new SonolusPlayRuntime(_engine, twoTaps, new NullSonolusPlayHost(), 16.0 / 9.0);
            rtDrain.Prepare();
            var drainTally = new SonolusJudgmentTally(rtDrain, auto: false, new SonolusTallyOptions { InitialLife = 100 });
            int drained = -1;
            drainTally.LifeChanged += v => drained = v;
            drainTally.DrainLife();
            Assert.That(drainTally.Score.life, Is.Zero);
            Assert.That(drained, Is.Zero);

            // DeathMode stops on first Miss.
            var rtDeath = new SonolusPlayRuntime(_engine, twoTaps, new NullSonolusPlayHost(), 16.0 / 9.0);
            rtDeath.Prepare();
            var deathTally = new SonolusJudgmentTally(rtDeath, auto: false, new SonolusTallyOptions { DeathMode = true });
            StepRange(rtDeath, deathTally, 0.0, 5.5);
            Assert.That(deathTally.ComboBroken, Is.True);
            Assert.That(deathTally.Stopped, Is.True);

            // PerfectMode sets PerfectBroken when !auto, NOT when auto, and suppressed when IsPractice.
            var rtPerfManual = new SonolusPlayRuntime(_engine, twoTaps, new NullSonolusPlayHost(), 16.0 / 9.0);
            rtPerfManual.Prepare();
            var perfManual = new SonolusJudgmentTally(rtPerfManual, auto: false, new SonolusTallyOptions { PerfectMode = true });
            StepRange(rtPerfManual, perfManual, 0.0, 3.0);
            Assert.That(perfManual.PerfectBroken, Is.True);
            Assert.That(perfManual.Stopped, Is.True);

            var rtPerfAuto = new SonolusPlayRuntime(_engine, twoTaps, new NullSonolusPlayHost(), 16.0 / 9.0);
            rtPerfAuto.Prepare();
            var perfAuto = new SonolusJudgmentTally(rtPerfAuto, auto: true, new SonolusTallyOptions { PerfectMode = true });
            StepRange(rtPerfAuto, perfAuto, 0.0, 3.0);
            Assert.That(perfAuto.PerfectBroken, Is.False);
            Assert.That(perfAuto.Stopped, Is.False);

            var rtPractice = new SonolusPlayRuntime(_engine, twoTaps, new NullSonolusPlayHost(), 16.0 / 9.0);
            rtPractice.Prepare();
            var practiceTally = new SonolusJudgmentTally(rtPractice, auto: false,
                new SonolusTallyOptions { DeathMode = true, PerfectMode = true, IsPractice = true });
            StepRange(rtPractice, practiceTally, 0.0, 5.5);
            Assert.That(practiceTally.ComboBroken, Is.False);
            Assert.That(practiceTally.PerfectBroken, Is.False);
            Assert.That(practiceTally.Stopped, Is.False);
        }

        [Test]
        public void SoundEffectsSeekScheduledAndScaleMinDistanceByEngineRate()
        {
            var output = new RecordingSoundOutput();
            var sounds = new SonolusSoundEffects(new[] { true, true }, output);
            sounds.EngineRate = 2.0;

            sounds.Play(1, 1.0, 0.04);
            sounds.Play(1, 1.06, 0.04); // scaled threshold = 0.04 * 2 = 0.08 -> deduplicated
            sounds.Play(1, 1.09, 0.04); // 0.09 >= 0.08 -> played
            sounds.Play(1, 3.0, 0.04);
            sounds.Play(1, 5.0, 0.04);

            sounds.SeekScheduled(startTime: 2.0, endExclusiveTime: 4.5);
            sounds.BeginFrame(2.0);
            sounds.Update(4.0);
            Assert.That(output.PlayedClips, Is.EqualTo(new[] { 1 }));
            output.PlayedClips.Clear();

            // Event at 5.0 is >= endExclusive (4.5), so updating past it does not play it.
            sounds.BeginFrame(5.1);
            sounds.Update(5.1);
            Assert.That(output.PlayedClips, Is.Empty);

            // Rewind backward cleanly replays events in range.
            sounds.SeekScheduled(startTime: 0.5, endExclusiveTime: 2.5);
            sounds.BeginFrame(0.5);
            sounds.Update(2.0);
            Assert.That(output.PlayedClips.Count, Is.EqualTo(2));
        }

        private static SonolusLevel LoadFixtureLevel(string level)
        {
            using var stream = File.OpenRead(Path.Combine(FIXTURE_DIRECTORY, level, "level-data.json.gz"));
            return SonolusLevel.Load(stream);
        }

        private static SonolusLevel OnArcTestStage(IEnumerable<SonolusLevelEntity> notes)
        {
            SonolusLevel arcTest = LoadFixtureLevel("arc-test");
            var entities = arcTest.Entities
                .Where(e => !e.Archetype.EndsWith("Note", StringComparison.Ordinal) && e.Archetype != "Connector")
                .Concat(notes)
                .ToList();
            return new SonolusLevel(arcTest.BgmOffset, entities);
        }

        private static SonolusLevelEntity TapNote(string name, double beat, double lane, double size) =>
            new SonolusLevelEntity("NormalTapNote", name, new SonolusLevelValue[]
            {
                new SonolusLevelValue("#BEAT", beat, null),
                new SonolusLevelValue("#TIMESCALE_GROUP", 0, "8_#TIMESCALE_GROUP"),
                new SonolusLevelValue("stage", 0, "1_Stage"),
                new SonolusLevelValue("lane", lane, null),
                new SonolusLevelValue("size", size, null),
            });

        private static SonolusLevelEntity DamageNote(string name, double beat, double lane, double size) =>
            new SonolusLevelEntity("DamageNote", name, new SonolusLevelValue[]
            {
                new SonolusLevelValue("#BEAT", beat, null),
                new SonolusLevelValue("#TIMESCALE_GROUP", 0, "8_#TIMESCALE_GROUP"),
                new SonolusLevelValue("stage", 0, "1_Stage"),
                new SonolusLevelValue("lane", lane, null),
                new SonolusLevelValue("size", size, null),
            });

        private static int FindEntity(SonolusPlayRuntime runtime, string archetypeName)
        {
            for (int e = 0; e < runtime.LevelEntityCount; e++)
            {
                if (runtime.Engine.Archetypes[runtime.ArchetypeOf(e)].Name == archetypeName) return e;
            }

            throw new AssertionException($"Missing archetype {archetypeName}");
        }

        private static double RunSingleTapAt(SonolusPlayRuntime runtime, int tapEntity, double hitTime, double drawLead = 0)
        {
            double delta = 1.0 / FPS;
            bool touched = false;
            var touches = new SonolusTouch[1];
            for (int i = 0; i * delta <= hitTime + 0.5 && runtime.StateOf(tapEntity) != SonolusPlayRuntime.STATE_DESPAWNED; i++)
            {
                double t = i * delta;
                if (!touched && Math.Abs(t - hitTime) < delta * 0.5)
                {
                    double x = 0.5 * (runtime.EntitySharedMemory(tapEntity, SonolusAutoplay.NOTE_HITBOX_BOUNDS + 0)
                        + runtime.EntitySharedMemory(tapEntity, SonolusAutoplay.NOTE_HITBOX_BOUNDS + 2));
                    double y = 0.5 * (runtime.EntitySharedMemory(tapEntity, SonolusAutoplay.NOTE_HITBOX_BOUNDS + 1)
                        + runtime.EntitySharedMemory(tapEntity, SonolusAutoplay.NOTE_HITBOX_BOUNDS + 3));
                    touches[0] = new SonolusTouch
                    {
                        Id = 1,
                        Started = true,
                        Ended = false,
                        Time = hitTime,
                        StartTime = hitTime,
                        X = x,
                        Y = y,
                        StartX = x,
                        StartY = y,
                    };
                    touched = true;
                    runtime.Step(hitTime + drawLead, delta, touches);
                }
                else
                {
                    runtime.Step(t + drawLead, delta, ReadOnlySpan<SonolusTouch>.Empty);
                }
            }

            Assert.That(runtime.StateOf(tapEntity), Is.EqualTo(SonolusPlayRuntime.STATE_DESPAWNED));
            return runtime.EntityInput(tapEntity, 0);
        }

        private static void StepUntil(SonolusPlayRuntime runtime, SonolusAutoplay autoplay, SonolusJudgmentTally tally,
            double startTime, double untilTime)
        {
            double delta = 1.0 / FPS;
            for (double t = startTime; t <= untilTime && tally.Remaining > 0; t += delta)
            {
                runtime.Step(t, delta, autoplay.Touches(t, delta));
                tally.Update();
            }
        }

        private static void StepRange(SonolusPlayRuntime runtime, SonolusJudgmentTally tally, double startTime, double untilTime)
        {
            double delta = 1.0 / FPS;
            for (double t = startTime; t <= untilTime && !tally.Stopped; t += delta)
            {
                runtime.Step(t, delta, ReadOnlySpan<SonolusTouch>.Empty);
                tally.Update();
            }
        }

        private sealed class RecordingSoundOutput : ISonolusSoundOutput
        {
            public List<int> PlayedClips { get; } = new List<int>();
            private uint _handle = 1;

            public uint Play(int clipId, bool loop, double at)
            {
                PlayedClips.Add(clipId);
                return _handle++;
            }

            public void Stop(uint playback) { }
        }
    }
}
