using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using OpenSekai.NextSekai;

namespace OpenSekai.Tests.Core
{
    /// <summary>
    /// Plays the upstream Next SEKAI test levels with <see cref="SonolusAutoplay"/>: the engine judges the planned
    /// touches itself, so every scored note should come out Perfect and no damage note should be hit.
    /// </summary>
    public class NextSekaiAutoplayTests
    {
        private const string ENGINE_DIRECTORY = "Assets/Game/Resources/NextSekai";
        private const string FIXTURE_DIRECTORY = "Tools/fixtures/next-sekai-stage";
        private const double FPS = 60;

        private static SonolusEngine _engine;

        private static readonly string[] _levels =
        {
            "arc-test", "color-demo", "elevation-demo", "note-elevation-test", "mask-notes-test", "test", "easing-demo",
            "lane-color-demo",
        };

        private static IEnumerable<string> Levels => _levels;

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
        public void NoteOffsetsMatchThePinnedEngine()
        {
            JObject layout;
            using (var stream = File.OpenRead(Path.Combine(FIXTURE_DIRECTORY, "engine-layout.json.gz")))
            {
                layout = SonolusEngineFile.ReadObject(stream);
            }

            int notes = 0;
            foreach (var archetype in _engine.Archetypes.Where(a => a.Name.EndsWith("Note", StringComparison.Ordinal)))
            {
                var fields = (JObject)layout["archetypes"][archetype.Name];
                Assert.That((int)fields["data"]["target_time"], Is.EqualTo(SonolusAutoplay.NOTE_TARGET_TIME), archetype.Name);
                Assert.That((int)fields["shared"]["hitbox.bounds.bl.x"], Is.EqualTo(SonolusAutoplay.NOTE_HITBOX_BOUNDS), archetype.Name);
                notes++;
            }

            Assert.That(notes, Is.GreaterThan(60));
        }

        // What SonolusPlayRuntime.Prepare checks of the layout holds on every scored note of the upstream levels, not
        // just the one note the check needs.
        [TestCaseSource(nameof(Levels))]
        public void EveryNoteKeepsItsTimeWindowAndHitboxAtThePinnedIndices(string level)
        {
            var runtime = new SonolusPlayRuntime(_engine, LoadLevel(level), new NullSonolusPlayHost(), 16.0 / 9.0);
            runtime.Prepare();

            int scored = 0;
            for (int e = 0; e < runtime.LevelEntityCount; e++)
            {
                if (!_engine.Archetypes[runtime.ArchetypeOf(e)].HasInput) continue;
                scored++;
                string note = $"{_engine.Archetypes[runtime.ArchetypeOf(e)].Name} #{e}";
                double target = runtime.EntityData(e, SonolusAutoplay.NOTE_TARGET_TIME);
                double start = runtime.EntityData(e, SonolusPlayRuntime.NOTE_UNADJUSTED_INPUT_INTERVAL_START);
                double end = runtime.EntityData(e, SonolusPlayRuntime.NOTE_UNADJUSTED_INPUT_INTERVAL_END);
                // A damage note's window is a single instant.
                Assert.That(start, Is.LessThanOrEqualTo(end), note);
                Assert.That(target, Is.InRange(start, end), note);
                Assert.That(runtime.EntityData(e, SonolusPlayRuntime.NOTE_INPUT_INTERVAL_START) - start, Is.EqualTo(
                    runtime.EntityData(e, SonolusPlayRuntime.NOTE_INPUT_INTERVAL_END) - end).Within(1e-9), note);
                double twiceArea = 0;
                for (int corner = 0; corner < 4; corner++)
                {
                    int next = (corner + 1) % 4;
                    twiceArea += runtime.EntitySharedMemory(e, SonolusAutoplay.NOTE_HITBOX_BOUNDS + corner * 2)
                            * runtime.EntitySharedMemory(e, SonolusAutoplay.NOTE_HITBOX_BOUNDS + next * 2 + 1)
                        - runtime.EntitySharedMemory(e, SonolusAutoplay.NOTE_HITBOX_BOUNDS + next * 2)
                            * runtime.EntitySharedMemory(e, SonolusAutoplay.NOTE_HITBOX_BOUNDS + corner * 2 + 1);
                }

                Assert.That(Math.Abs(twiceArea), Is.GreaterThan(1e-9), note);
            }

            Assert.That(scored, Is.GreaterThan(0));
        }

        [Test]
        public void AnEngineThatImportsLevelDataIntoTheNoteFieldsIsRefused()
        {
            // An upstream build that adds an imported field moves every field after the imports along by one.
            var engine = TamperedEngine(play =>
            {
                foreach (var archetype in ((JArray)play["archetypes"]).Cast<JObject>().Where(a => (bool?)a["hasInput"] == true))
                {
                    ((JArray)archetype["imports"]).Add(new JObject { ["name"] = "laterField", ["index"] = SonolusAutoplay.NOTE_TARGET_TIME });
                }
            });
            var runtime = new SonolusPlayRuntime(engine, LoadLevel("arc-test"), new NullSonolusPlayHost(), 16.0 / 9.0);

            var error = Assert.Throws<InvalidDataException>(() => runtime.Prepare());
            Assert.That(error.Message, Does.Contain("布局").And.Contain("laterField"));
        }

        [Test]
        public void AnEngineThatKeepsNoNoteFieldsAtThePinnedIndicesIsRefused()
        {
            // Notes whose preprocess no longer writes the pinned fields: the judgment time, windows and hitbox read 0.
            var engine = TamperedEngine(play =>
            {
                foreach (var archetype in ((JArray)play["archetypes"]).Cast<JObject>().Where(a => (bool?)a["hasInput"] == true))
                {
                    archetype.Remove("preprocess");
                    archetype.Remove("spawnOrder");
                }
            });
            var runtime = new SonolusPlayRuntime(engine, LoadLevel("arc-test"), new NullSonolusPlayHost(), 16.0 / 9.0);

            var error = Assert.Throws<InvalidDataException>(() => runtime.Prepare());
            Assert.That(error.Message, Does.Contain("布局"));
        }

        // Review P2-6: SonolusLevel.PlayableBy drops authored StaticStage, _InputManager and SlideManager entities,
        // which the pinned engine defines (archetypes 7, 8 and 85). That is safe: none imports any level data, so an
        // authored copy carries nothing the engine reads, and the engine spawns its own (Initialization.initialize
        // spawns one StaticStage and one _InputManager, each Connector heading a segment spawns a SlideManager), so a
        // kept copy would only run a second manager. The level plays exactly as without the authored copies.
        [Test]
        public void AuthoredCopiesOfEngineSpawnedManagersAreDroppedSafely()
        {
            string[] managers = { "StaticStage", "_InputManager", "SlideManager" };
            foreach (string manager in managers)
            {
                int id = _engine.ArchetypeId(manager);
                Assert.That(id, Is.GreaterThanOrEqualTo(0), manager + " is an engine archetype");
                Assert.That(_engine.Archetypes[id].Imports, Is.Empty, manager + " reads no level data");
                Assert.That(_engine.Archetypes[id].HasInput, Is.False, manager + " is not scored");
            }

            SonolusLevel original = LoadLevel("arc-test");
            Assert.That(original.Entities.Any(e => managers.Contains(e.Archetype)), Is.False);
            var authored = new List<SonolusLevelEntity>(original.Entities);
            authored.Insert(1, new SonolusLevelEntity("StaticStage", "authoredStaticStage", Array.Empty<SonolusLevelValue>()));
            authored.Insert(2, new SonolusLevelEntity("_InputManager", null, Array.Empty<SonolusLevelValue>()));
            authored.Add(new SonolusLevelEntity("SlideManager", "authoredSlideManager", Array.Empty<SonolusLevelValue>()));

            SonolusLevel playable = new SonolusLevel(original.BgmOffset, authored).PlayableBy(_engine);

            Assert.That(playable.Entities, Is.EqualTo(original.Entities), "the same entities, at the same indices");
            var runtime = new SonolusPlayRuntime(_engine, playable, new NullSonolusPlayHost(), 16.0 / 9.0);
            runtime.Prepare();
            var autoplay = new SonolusAutoplay(runtime);
            var tally = new SonolusJudgmentTally(runtime);
            double end = SonolusTimelineBounds.Compute(runtime).LastNote + 3;
            for (int n = 0; n / FPS < end && tally.Remaining > 0; n++)
            {
                runtime.Step(n / FPS, 1 / FPS, autoplay.Touches(n / FPS, 1 / FPS));
                tally.Update();
            }

            Assert.That(tally.Remaining, Is.Zero);
            Assert.That(tally.Score.perfectCount, Is.EqualTo(tally.NoteCount));
            var spawned = Enumerable.Range(runtime.LevelEntityCount, runtime.EntityCount - runtime.LevelEntityCount)
                .Select(e => _engine.Archetypes[runtime.ArchetypeOf(e)].Name).ToList();
            Assert.That(spawned.Count(n => n == "StaticStage"), Is.EqualTo(1), "the engine's own StaticStage");
            Assert.That(spawned.Count(n => n == "_InputManager"), Is.EqualTo(1), "the engine's own _InputManager");
            Assert.That(spawned.Count(n => n == "SlideManager"), Is.GreaterThan(0), "the slides' own SlideManagers");
        }

        [TestCaseSource(nameof(Levels))]
        public void AutoplayHitsEveryNotePerfect(string level)
        {
            SonolusLevel sonolusLevel;
            using (var stream = File.OpenRead(Path.Combine(FIXTURE_DIRECTORY, level, "level-data.json.gz")))
            {
                sonolusLevel = SonolusLevel.Load(stream);
            }

            AssertAutoplayPerfect(level, sonolusLevel);
        }

        // Each pair is a note autoplay plays without a finger coming down on it, next to a tap 0.1 s away whose
        // band covers it: a touch that started or lifted on the first note was the tap's early hit (server levels
        // coconut-next-sekai-15265, 18182 and 16471 did this). Beats are seconds (60 BPM).
        [TestCase("trace", "NormalTraceNote", 0, 4.0, 0.5, 1.5)]
        [TestCase("flick", "NormalFlickNote", 1, 4.0, -0.5, 1.0)]
        [TestCase("down flick", "CriticalFlickNote", 5, 4.0, -0.5, 1.0)]
        public void SpareTouchesStayOffANearbyTap(string name, string archetype, int direction, double beat, double lane, double size)
        {
            var notes = new List<SonolusLevelEntity>
            {
                Note("first", archetype, beat, lane, size, direction),
                Note("tap", "NormalTapNote", beat + 0.1, 0, 1),
            };

            AssertAutoplayPerfect(name, OnArcTestStage(notes));
        }

        // A finger that is done with a tap or a slide moves off the stage before it lifts: lifted in place, it
        // reads as a release to any release note there (server level coconut-next-sekai-16471 lost a slide's
        // release to a neighbouring tap's lift 0.11 s early).
        [Test]
        public void FingersLiftOffTheStage()
        {
            var notes = new List<SonolusLevelEntity>
            {
                Note("tap", "NormalTapNote", 4.0, 0, 1),
                Note("head", "NormalHeadTapNote", 5.0, 2, 1, next: "tick", activeHead: "head"),
                Note("tick", "NormalTickNote", 5.5, 2, 1, activeHead: "head"),
                Connector("connector", "head", "tick"),
            };
            var runtime = new SonolusPlayRuntime(_engine, OnArcTestStage(notes), new NullSonolusPlayHost(), 16.0 / 9.0);
            runtime.Prepare();
            var autoplay = new SonolusAutoplay(runtime);

            var lifts = new List<(double X, double Y)>();
            for (int n = 0; n * (1 / FPS) < 7; n++)
            {
                double time = n / FPS;
                foreach (var touch in autoplay.Touches(time, 1 / FPS).ToArray())
                {
                    if (touch.Ended) lifts.Add((touch.X, touch.Y));
                }
            }

            Assert.That(lifts, Has.Count.EqualTo(2));
            Assert.That(lifts, Has.All.Matches<(double X, double Y)>(p => Math.Abs(p.X) > 2 || Math.Abs(p.Y) > 1.5),
                "a finger lifted on the screen");
        }

        private static SonolusLevel LoadLevel(string level)
        {
            using (var stream = File.OpenRead(Path.Combine(FIXTURE_DIRECTORY, level, "level-data.json.gz")))
            {
                return SonolusLevel.Load(stream);
            }
        }

        /// <summary>The pinned engine with its play data changed by <paramref name="tamper"/>.</summary>
        private static SonolusEngine TamperedEngine(Action<JObject> tamper)
        {
            JObject play;
            using (var stream = File.OpenRead(Path.Combine(ENGINE_DIRECTORY, "EnginePlay.bytes")))
            {
                play = SonolusEngineFile.ReadObject(stream);
            }

            tamper(play);
            using (var data = new MemoryStream(Encoding.UTF8.GetBytes(play.ToString(Formatting.None))))
            using (var configuration = File.OpenRead(Path.Combine(ENGINE_DIRECTORY, "EngineConfiguration.bytes")))
            {
                return SonolusEngine.Load(data, configuration, File.ReadAllBytes(Path.Combine(ENGINE_DIRECTORY, "EngineRom.bytes")));
            }
        }

        private static SonolusLevelEntity Connector(string name, string head, string tail) =>
            new SonolusLevelEntity("Connector", name, new[]
            {
                Reference("head", head), Reference("tail", tail), Reference("segmentHead", "head"),
                Reference("segmentTail", "tail"), Reference("activeHead", "head"), Reference("activeTail", "tail"),
            });

        /// <summary>The arc-test level's stages, timescale and tempo (60 BPM) with the given notes in place of its own.</summary>
        private static SonolusLevel OnArcTestStage(IEnumerable<SonolusLevelEntity> notes)
        {
            SonolusLevel arcTest;
            using (var stream = File.OpenRead(Path.Combine(FIXTURE_DIRECTORY, "arc-test", "level-data.json.gz")))
            {
                arcTest = SonolusLevel.Load(stream);
            }

            var entities = arcTest.Entities
                .Where(e => !e.Archetype.EndsWith("Note", StringComparison.Ordinal) && e.Archetype != "Connector")
                .Concat(notes).ToList();
            return new SonolusLevel(arcTest.BgmOffset, entities);
        }

        private static SonolusLevelEntity Note(string name, string archetype, double beat, double lane, double size,
            int direction = 0, string next = null, string activeHead = null)
        {
            var data = new List<SonolusLevelValue>
            {
                new SonolusLevelValue("#BEAT", beat, null), Reference("#TIMESCALE_GROUP", "8_#TIMESCALE_GROUP"),
                Reference("stage", "1_Stage"), new SonolusLevelValue("lane", lane, null),
                new SonolusLevelValue("size", size, null), new SonolusLevelValue("direction", direction, null),
                new SonolusLevelValue("connectorEase", 1, null), new SonolusLevelValue("isSeparator", 1, null),
                new SonolusLevelValue("segmentKind", 1, null), new SonolusLevelValue("segmentAlpha", 1, null),
            };
            if (next != null) data.Add(Reference("next", next));
            if (activeHead != null) data.Add(Reference("activeHead", activeHead));
            return new SonolusLevelEntity(archetype, name, data);
        }

        private static SonolusLevelValue Reference(string name, string target) => new SonolusLevelValue(name, 0, target);

        private static void AssertAutoplayPerfect(string level, SonolusLevel sonolusLevel)
        {
            var runtime = new SonolusPlayRuntime(_engine, sonolusLevel, new NullSonolusPlayHost(), 16.0 / 9.0);
            runtime.Prepare();
            var autoplay = new SonolusAutoplay(runtime);
            var scored = new List<int>();
            double end = 0;
            for (int e = 0; e < runtime.LevelEntityCount; e++)
            {
                if (!_engine.Archetypes[runtime.ArchetypeOf(e)].HasInput) continue;
                scored.Add(e);
                end = Math.Max(end, runtime.EntityData(e, SonolusAutoplay.NOTE_TARGET_TIME));
            }

            Assert.That(scored, Is.Not.Empty);
            double deltaTime = 1 / FPS;
            for (int n = 0; n * deltaTime < end + 3 && scored.Any(e => runtime.StateOf(e) != SonolusPlayRuntime.STATE_DESPAWNED); n++)
            {
                double time = n * deltaTime;
                runtime.Step(time, deltaTime, autoplay.Touches(time, deltaTime));
            }

            var failures = new List<string>();
            foreach (int e in scored)
            {
                string name = _engine.Archetypes[runtime.ArchetypeOf(e)].Name;
                double judgment = runtime.EntityInput(e, 0);
                if (runtime.StateOf(e) == SonolusPlayRuntime.STATE_DESPAWNED && judgment == SonolusJudgmentTally.JUDGMENT_PERFECT)
                {
                    continue;
                }

                failures.Add($"{name} #{e} at {runtime.EntityData(e, SonolusAutoplay.NOTE_TARGET_TIME):0.000}: " +
                    $"state {runtime.StateOf(e)}, judgment {judgment}, accuracy {runtime.EntityInput(e, 1):0.0000}");
            }

            Assert.That(failures, Is.Empty, $"{level}: {failures.Count} of {scored.Count} notes not Perfect\n" +
                string.Join("\n", failures.Take(25)));
        }
    }
}
