using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using OpenSekai.NextSekai;

namespace OpenSekai.Tests.Core
{
    /// <summary>
    /// <see cref="SonolusSoundEffects"/> plays an engine's sound effects as Sonolus does, and the upstream engine's
    /// calls through it give one sound per note time, with every hold's loop stopped by the end.
    /// </summary>
    public class SonolusSoundEffectsTests
    {
        private const string ENGINE_DIRECTORY = "Assets/Game/Resources/NextSekai";
        private const string FIXTURE_DIRECTORY = "Tools/fixtures/next-sekai-stage";
        private const double DELTA_TIME = 1.0 / 60.0;

        private static SonolusEngine _engine;

        private sealed class Recorder : ISonolusSoundOutput
        {
            internal readonly List<(int clip, bool loop, double at, double now)> Played = new List<(int, bool, double, double)>();
            internal readonly List<uint> Stopped = new List<uint>();
            internal double Now;
            private uint _next = 1;

            public uint Play(int clipId, bool loop, double at)
            {
                Played.Add((clipId, loop, at, Now));
                return _next++;
            }

            public void Stop(uint playback) => Stopped.Add(playback);
        }

        private static SonolusSoundEffects Create(Recorder recorder, int clips = 3) =>
            new SonolusSoundEffects(Enumerable.Repeat(true, clips).ToArray(), recorder);

        [Test]
        public void AClipPlayedWithinItsMinimumDistanceOfTheLastIsDropped()
        {
            var recorder = new Recorder();
            var sounds = Create(recorder);

            sounds.BeginFrame(1.0);
            sounds.Play(0, double.NaN, 0.02);
            sounds.Play(0, double.NaN, 0.02);
            sounds.Play(1, double.NaN, 0.02);
            sounds.BeginFrame(1.01);
            sounds.Play(0, double.NaN, 0.02);
            sounds.BeginFrame(1.03);
            sounds.Play(0, double.NaN, 0.02);

            Assert.That(recorder.Played.Select(p => p.clip), Is.EqualTo(new[] { 0, 1, 0 }));
            Assert.That(recorder.Played.All(p => double.IsNaN(p.at) && !p.loop));
        }

        [Test]
        public void ScheduledClipsPlayInTimeOrderOnTheFrameTheyAreDue()
        {
            var recorder = new Recorder();
            var sounds = Create(recorder);
            sounds.Play(2, 2.0, 0);
            sounds.Play(0, 1.0, 0);
            sounds.Play(1, 1.0, 0);
            sounds.Play(0, 1.5, 0);

            foreach (double now in new[] { 0.5, 1.0, 1.7, 2.5 })
            {
                recorder.Now = now;
                sounds.Update(now);
            }

            Assert.That(recorder.Played.Select(p => (p.clip, p.at, p.now)), Is.EqualTo(new[]
            {
                (0, 1.0, 1.0), (1, 1.0, 1.0), (0, 1.5, 1.7), (2, 2.0, 2.5),
            }));
            Assert.That(sounds.Pending, Is.Zero);
        }

        [Test]
        public void SeekingSortsTheWholeScheduleAndSkipsEarlierClips()
        {
            var recorder = new Recorder();
            var sounds = Create(recorder);
            sounds.Play(2, 4.0, 0);
            sounds.Play(0, 1.0, 0);
            sounds.Play(1, 3.0, 0);

            sounds.SeekScheduled(2.0);
            sounds.Update(3.0);
            Assert.That(recorder.Played.Select(p => p.clip), Is.EqualTo(new[] { 1 }));
            sounds.Update(4.0);
            Assert.That(recorder.Played.Select(p => p.clip), Is.EqualTo(new[] { 1, 2 }));

            recorder.Played.Clear();
            sounds.SeekScheduled(1.0);
            sounds.Update(3.0);
            Assert.That(recorder.Played.Select(p => p.clip), Is.EqualTo(new[] { 0, 1 }));
        }

        [Test]
        public void AScheduledLoopStartsAndStopsOnTime()
        {
            var recorder = new Recorder();
            var sounds = Create(recorder);
            int handle = sounds.PlayLooped(1, 1.0);
            sounds.StopLooped(handle, 3.0);

            sounds.Update(0.9);
            Assert.That(recorder.Played, Is.Empty);
            sounds.Update(1.0);
            Assert.That(recorder.Played.Single(), Is.EqualTo((1, true, 1.0, 0.0)));
            Assert.That(sounds.OpenLoops, Is.EqualTo(1));
            sounds.Update(2.9);
            Assert.That(recorder.Stopped, Is.Empty);
            sounds.Update(3.0);
            Assert.That(recorder.Stopped, Is.EqualTo(new[] { 1u }));
            Assert.That(sounds.OpenLoops, Is.Zero);
        }

        [Test]
        public void StoppingEverythingStopsOpenLoopsAndDropsWhatIsScheduled()
        {
            var recorder = new Recorder();
            var sounds = Create(recorder);
            sounds.PlayLooped(0, double.NaN);
            sounds.PlayLooped(1, double.NaN);
            sounds.Play(2, 5.0, 0);

            sounds.StopAll();
            sounds.Update(10.0);

            Assert.That(recorder.Stopped, Is.EquivalentTo(new[] { 1u, 2u }));
            Assert.That(recorder.Played.Count(p => !p.loop), Is.Zero);
            Assert.That(sounds.OpenLoops, Is.Zero);
        }

        [Test]
        public void APauseQuietsTheLoopsAndKeepsTheSchedule()
        {
            var recorder = new Recorder();
            var sounds = Create(recorder);
            int held = sounds.PlayLooped(0, double.NaN);
            sounds.Play(2, 5.0, 0);
            int scheduled = sounds.PlayLooped(1, 3.0);

            sounds.Pause();
            Assert.That(recorder.Stopped, Is.EqualTo(new[] { 1u }));
            Assert.That(sounds.OpenLoops, Is.EqualTo(1), "still open");
            sounds.Resume();
            Assert.That(recorder.Played.Count(p => p.loop && p.clip == 0), Is.EqualTo(2), "plays again");
            sounds.Update(5.0);
            Assert.That(recorder.Played.Count(p => !p.loop), Is.EqualTo(1), "the schedule waited");
            Assert.That(sounds.OpenLoops, Is.EqualTo(2));

            sounds.StopLooped(held, double.NaN);
            sounds.StopLooped(scheduled, double.NaN);
            Assert.That(recorder.Stopped, Is.EqualTo(new[] { 1u, 2u, 3u }));
            Assert.That(sounds.OpenLoops, Is.Zero);
        }

        [Test]
        public void ALoopStoppedWhilePausedNeverPlaysAgain()
        {
            var recorder = new Recorder();
            var sounds = Create(recorder);
            int handle = sounds.PlayLooped(0, double.NaN);
            sounds.Pause();
            sounds.StopLooped(handle, double.NaN);
            sounds.Resume();

            Assert.That(recorder.Played.Count, Is.EqualTo(1));
            Assert.That(recorder.Stopped, Is.EqualTo(new[] { 1u }), "stopped once, by the pause");
            Assert.That(sounds.OpenLoops, Is.Zero);
        }

        // A retry starts the clock over from before the first note: a clip played late in the last run must not keep
        // the same clip quiet in the new one.
        [Test]
        public void AResetStartsOverFromAnEarlierTime()
        {
            var recorder = new Recorder();
            var sounds = Create(recorder);
            sounds.BeginFrame(30.0);
            sounds.Play(0, double.NaN, 0.02);
            sounds.Play(1, 40.0, 0);
            sounds.PlayLooped(2, double.NaN);

            sounds.Reset();
            sounds.BeginFrame(-2.0);
            sounds.Play(0, double.NaN, 0.02);
            sounds.Update(50.0);

            Assert.That(recorder.Played.Count(p => p.clip == 0), Is.EqualTo(2));
            Assert.That(recorder.Played.Count(p => p.clip == 1), Is.Zero, "the old schedule is gone");
            Assert.That(sounds.OpenLoops, Is.Zero);
            Assert.That(sounds.Pending, Is.Zero);
        }

        [Test]
        public void AClipWithoutASoundIsReportedMissingAndNeverPlays()
        {
            var recorder = new Recorder();
            var sounds = new SonolusSoundEffects(new[] { true, false }, recorder);

            Assert.That(sounds.Has(0), Is.True);
            Assert.That(sounds.Has(1), Is.False);
            Assert.That(sounds.Has(-1), Is.False, "the engine's empty effect");
            Assert.That(sounds.Has(2), Is.False);
            sounds.Play(1, double.NaN, 0);
            sounds.Play(1, 1.0, 0);
            int handle = sounds.PlayLooped(1, double.NaN);
            sounds.StopLooped(handle, double.NaN);
            sounds.Update(2.0);

            Assert.That(handle, Is.Not.Zero);
            Assert.That(recorder.Played, Is.Empty);
            Assert.That(recorder.Stopped, Is.Empty);
        }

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

        // With #EFFECT_AUTO the engine schedules every scored note's sound at its time while it prepares the level,
        // and the holds' loops from head to tail; none is played on a judging frame.
        [Test]
        public void AutoplayEffectsAreScheduledAtEveryNoteTime()
        {
            var (recorder, sounds, runtime, noteTimes) = Run("test", effectAuto: true);

            var shots = recorder.Played.Where(p => !p.loop).ToList();
            Assert.That(shots.Select(p => p.at).Distinct(), Is.EquivalentTo(noteTimes));
            Assert.That(shots.All(p => p.at <= p.now && p.at > p.now - DELTA_TIME), "each played on the frame it was due");
            Assert.That(shots.Select(p => p.at), Is.Ordered);
            int loops = recorder.Played.Count(p => p.loop);
            Assert.That(loops, Is.GreaterThan(0));
            Assert.That(recorder.Stopped.Count, Is.EqualTo(loops));
            Assert.That(sounds.OpenLoops, Is.Zero);
            Assert.That(sounds.Pending, Is.Zero);
        }

        // Without it, the engine plays a note's sound on the frame that judges it and holds a loop while the
        // hold's finger is down.
        [Test]
        public void PlayedEffectsSoundOnTheJudgingFrame()
        {
            var (recorder, sounds, _, noteTimes) = Run("test", effectAuto: false);

            var shots = recorder.Played.Where(p => !p.loop).ToList();
            Assert.That(shots, Is.Not.Empty);
            Assert.That(shots.All(p => double.IsNaN(p.at)));
            Assert.That(shots.Select(p => p.now).Distinct().Count(), Is.EqualTo(noteTimes.Count),
                "one judging frame per note time: autoplay hits each on time");
            Assert.That(recorder.Played.Count(p => p.loop), Is.GreaterThan(0));
            Assert.That(sounds.OpenLoops, Is.Zero, "every hold's loop stops");
        }

        private static (Recorder, SonolusSoundEffects, SonolusPlayRuntime, List<double>) Run(string level, bool effectAuto)
        {
            SonolusLevel sonolusLevel;
            using (var stream = File.OpenRead(Path.Combine(FIXTURE_DIRECTORY, level, "level-data.json.gz")))
            {
                sonolusLevel = SonolusLevel.Load(stream);
            }

            var recorder = new Recorder();
            var sounds = new SonolusSoundEffects(Enumerable.Repeat(true, _engine.EffectClipNames.Count).ToArray(), recorder);
            var host = new SoundHost(sounds);
            var options = new Dictionary<string, double> { ["#EFFECT_AUTO"] = effectAuto ? 1 : 0 };
            var runtime = new SonolusPlayRuntime(_engine, sonolusLevel, host, 16.0 / 9.0, options);
            runtime.Prepare();
            var autoplay = new SonolusAutoplay(runtime);

            var scored = Enumerable.Range(0, runtime.LevelEntityCount)
                .Where(e => _engine.Archetypes[runtime.ArchetypeOf(e)].HasInput).ToList();
            var noteTimes = scored.Select(e => runtime.EntityData(e, SonolusAutoplay.NOTE_TARGET_TIME)).Distinct().ToList();
            double end = noteTimes.Max() + 2;
            for (int n = 0; n * DELTA_TIME < end; n++)
            {
                double time = n * DELTA_TIME;
                recorder.Now = time;
                sounds.BeginFrame(time);
                runtime.Step(time, DELTA_TIME, autoplay.Touches(time, DELTA_TIME));
                sounds.Update(time);
            }

            Assert.That(scored.All(e => runtime.EntityInput(e, 0) == SonolusJudgmentTally.JUDGMENT_PERFECT));
            return (recorder, sounds, runtime, noteTimes);
        }

        private sealed class SoundHost : NullSonolusPlayHost
        {
            private readonly SonolusSoundEffects _sounds;

            internal SoundHost(SonolusSoundEffects sounds) => _sounds = sounds;

            public override bool HasEffectClip(int clipId) => _sounds.Has(clipId);

            public override void PlayEffect(int clipId, double time, double minDistance) => _sounds.Play(clipId, time, minDistance);

            public override int PlayLoopedEffect(int clipId, double time) => _sounds.PlayLooped(clipId, time);

            public override void StopLoopedEffect(int handle, double time) => _sounds.StopLooped(handle, time);
        }
    }
}
