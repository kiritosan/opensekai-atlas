using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using OpenSekai.NextSekai;
using OpenSekai.Shared.Scoring;
using Sekai;
using Sekai.Core.Live;

namespace OpenSekai.Tests.Core
{
    /// <summary>
    /// <see cref="SonolusJudgmentTally"/> scores a dynamic-stage run from the engine's own judgments by the
    /// project's cumulative rules.
    /// </summary>
    public class SonolusJudgmentTallyTests
    {
        private const string ENGINE_DIRECTORY = "Assets/Game/Resources/NextSekai";
        private const string FIXTURE_DIRECTORY = "Tools/fixtures/next-sekai-stage";
        private const double DELTA_TIME = 1.0 / 60.0;

        private static SonolusEngine _engine;

        [OneTimeSetUp]
        public void LoadEngine()
        {
            if (_engine != null) return;
            using (var play = File.OpenRead(Path.Combine(ENGINE_DIRECTORY, "EnginePlay.bytes")))
            using (var configuration = File.OpenRead(Path.Combine(ENGINE_DIRECTORY, "EngineConfiguration.bytes")))
            {
                _engine = SonolusEngine.Load(play, configuration, File.ReadAllBytes(Path.Combine(ENGINE_DIRECTORY, "EngineRom.bytes")));
            }
        }

        [Test]
        public void AnAutoplayRunScoresAMillionAndBreaksTheComboAsScoreLogicDoes()
        {
            var runtime = Prepare("color-demo");
            var autoplay = new SonolusAutoplay(runtime);
            var tally = new SonolusJudgmentTally(runtime, auto: true);
            Run(runtime, tally, autoplay);

            var score = tally.Score;
            Assert.That(tally.Remaining, Is.Zero);
            Assert.That(score.autoCount, Is.EqualTo(tally.NoteCount), "autoplay counts its notes as auto, as ScoreLogic does");
            Assert.That(score.perfectCount, Is.Zero);
            Assert.That(score.totalScore, Is.EqualTo(1_000_000));
            Assert.That(score.rank, Is.EqualTo(ScoreRank.S));
            // ScoreLogic.UpdateCombo: NoteResult.Auto is below Great, so the default autoplay mode keeps no combo.
            Assert.That(score.combo, Is.Zero);
            Assert.That(score.maxCombo, Is.Zero);
        }

        [Test]
        public void AFakePerfectAutoplayRunKeepsAFullCombo()
        {
            var runtime = Prepare("color-demo");
            var autoplay = new SonolusAutoplay(runtime);
            var tally = new SonolusJudgmentTally(runtime, auto: true, new SonolusTallyOptions { AutoKeepsCombo = true });
            Run(runtime, tally, autoplay);

            var score = tally.Score;
            Assert.That(score.autoCount, Is.EqualTo(tally.NoteCount), "the notes still count as auto");
            Assert.That(score.totalScore, Is.EqualTo(1_000_000));
            Assert.That(score.maxCombo, Is.EqualTo(tally.NoteCount), "as ScoreLogic with UsesAutoFakePerfectMode");
        }

        [Test]
        public void AKeptComboOptionLeavesAManualRunAlone()
        {
            var plain = Prepare("color-demo");
            var plainTally = new SonolusJudgmentTally(plain);
            Run(plain, plainTally, new SonolusAutoplay(plain));
            var kept = Prepare("color-demo");
            var keptTally = new SonolusJudgmentTally(kept, options: new SonolusTallyOptions { AutoKeepsCombo = true });
            Run(kept, keptTally, new SonolusAutoplay(kept));

            Assert.That(plainTally.Score.perfectCount, Is.EqualTo(plainTally.NoteCount));
            Assert.That(plainTally.Score.maxCombo, Is.EqualTo(plainTally.NoteCount));
            Assert.That(keptTally.Score, Is.EqualTo(plainTally.Score));
        }

        [Test]
        public void TheRankUsesTheChartsGaugeLikeScoreLogic()
        {
            // Without fingers only the avoided damage notes score: a low total that the standard table ranks D.
            var standardRun = Prepare("color-demo");
            var standard = new SonolusJudgmentTally(standardRun);
            Run(standardRun, standard, null);
            int total = standard.Score.totalScore;
            Assert.That(total, Is.GreaterThan(0).And.LessThan(ScoreGauge.SCORE_C));
            Assert.That(standard.Score.rank, Is.EqualTo(ScoreGauge.Standard.RankOf(total)).And.EqualTo(ScoreRank.D));

            // A chart whose own thresholds put that total at S, as MasterPlayLevelScore can.
            var chart = new MasterPlayLevelScore { s = total, a = total / 2 + 1, b = total / 3 + 1, c = total / 4 + 1 };
            var chartRun = Prepare("color-demo");
            var charted = new SonolusJudgmentTally(chartRun, options: new SonolusTallyOptions { Gauge = ScoreGauge.Create(chart) });
            Run(chartRun, charted, null);

            Assert.That(charted.Score.totalScore, Is.EqualTo(total));
            Assert.That(charted.Score.rank, Is.EqualTo(ScoreGauge.Create(chart).RankOf(total)).And.EqualTo(ScoreRank.S));
        }

        [Test]
        public void ClosingARunCountsTheNotesStillUnjudgedAsMisses()
        {
            // A run the host ends while notes are still out (the engine never despawned them): they become Misses.
            var runtime = Prepare("color-demo");
            var autoplay = new SonolusAutoplay(runtime);
            var tally = new SonolusJudgmentTally(runtime);
            double lastNote = SonolusTimelineBounds.Compute(runtime).LastNote;
            for (int n = 0; n * DELTA_TIME < lastNote / 2; n++)
            {
                double time = n * DELTA_TIME;
                runtime.Step(time, DELTA_TIME, autoplay.Touches(time, DELTA_TIME));
                tally.Update();
            }

            var before = tally.Score;
            int unjudged = tally.Remaining;
            Assert.That(unjudged, Is.GreaterThan(0));
            Assert.That(Counted(before), Is.EqualTo(tally.NoteCount - unjudged), "short of the note count before closing");
            int raised = 0, raisedPoints = 0;
            tally.Judged += (judgment, points) =>
            {
                Assert.That(judgment, Is.EqualTo(SonolusJudgmentTally.JUDGMENT_MISS));
                raised++;
                raisedPoints += points;
            };

            tally.Close();

            var after = tally.Score;
            Assert.That(tally.Remaining, Is.Zero);
            Assert.That(raised, Is.EqualTo(unjudged));
            Assert.That(raisedPoints, Is.Zero);
            Assert.That(after.missCount, Is.EqualTo(before.missCount + unjudged));
            Assert.That(Counted(after), Is.EqualTo(tally.NoteCount), "perfect + great + good + miss + auto = totalComboCount");
            Assert.That(after.totalScore, Is.EqualTo(before.totalScore));
            Assert.That(after.combo, Is.Zero);
            Assert.That(after.life, Is.LessThan(before.life), "a Miss costs life as it would have when judged");

            tally.Close();
            tally.Update();
            Assert.That(tally.Score, Is.EqualTo(after), "closing twice, or updating after, counts nothing more");
        }

        [Test]
        public void ClosingAFinishedRunChangesNothing()
        {
            var runtime = Prepare("color-demo");
            var tally = new SonolusJudgmentTally(runtime);
            Run(runtime, tally, new SonolusAutoplay(runtime));
            var finished = tally.Score;

            tally.Close();

            Assert.That(tally.Score, Is.EqualTo(finished));
            Assert.That(Counted(finished), Is.EqualTo(tally.NoteCount));
        }

        [Test]
        public void AChainCanStartItsNextSongAtZeroLife()
        {
            var runtime = Prepare("color-demo");
            var tally = new SonolusJudgmentTally(runtime,
                options: new SonolusTallyOptions { InitialLife = 0, UseCustomDamage = true });

            Assert.That(tally.Score.life, Is.Zero);
            Assert.That(tally.LifeZero, Is.True);
            Assert.That(tally.Stopped, Is.False);
            Run(runtime, tally, null);
            Assert.That(tally.Score.life, Is.Zero);
            Assert.That(tally.Stopped, Is.False);
            Assert.That(new SonolusJudgmentTally(runtime).Score.life, Is.EqualTo(1000));
        }

        [Test]
        public void AnExplicitZeroInLevelDataIsAnInitialLifeValue()
        {
            var initialization = new SonolusLevelEntity("Initialization", null,
                new[] { new SonolusLevelValue("initialLife", 0, null) });
            var level = new SonolusLevel(0, new[] { initialization });

            Assert.That(level.InitialLife, Is.Zero);
        }

        [Test]
        public void EachCountedNoteIsRaisedWithThePointsItAdded()
        {
            var runtime = Prepare("color-demo");
            var tally = new SonolusJudgmentTally(runtime);
            int raised = 0, points = 0, misses = 0;
            tally.Judged += (judgment, added) =>
            {
                raised++;
                points += added;
                if (judgment == SonolusJudgmentTally.JUDGMENT_MISS) misses++;
                Assert.That(tally.Score.totalScore, Is.EqualTo(points), "the score already includes the raised note");
            };
            Run(runtime, tally, null);

            Assert.That(raised, Is.EqualTo(tally.NoteCount));
            Assert.That(points, Is.EqualTo(tally.Score.totalScore));
            Assert.That(misses, Is.EqualTo(tally.Score.missCount));
        }

        [Test]
        public void WithoutFingersOnlyTheAvoidedDamageNotesScore()
        {
            var runtime = Prepare("color-demo");
            var tally = new SonolusJudgmentTally(runtime);
            Run(runtime, tally, null);

            int damage = Enumerable.Range(0, runtime.LevelEntityCount)
                .Count(e => _engine.Archetypes[runtime.ArchetypeOf(e)].HasInput
                    && _engine.Archetypes[runtime.ArchetypeOf(e)].Name.Contains("Damage"));
            var score = tally.Score;
            Assert.That(tally.Remaining, Is.Zero);
            Assert.That(score.perfectCount, Is.EqualTo(damage), "an untouched damage note counts as avoided");
            Assert.That(score.missCount, Is.EqualTo(tally.NoteCount - damage));
            Assert.That(score.greatCount + score.goodCount, Is.Zero);
            // Each note is worth about 1,000,000 / n; the damage notes alone add up to about that share.
            Assert.That(score.totalScore, Is.EqualTo(1_000_000.0 * damage / tally.NoteCount).Within(damage + 1));
            Assert.That(score.maxCombo, Is.LessThanOrEqualTo(damage));
        }

        private static SonolusPlayRuntime Prepare(string level)
        {
            SonolusLevel sonolusLevel;
            using (var stream = File.OpenRead(Path.Combine(FIXTURE_DIRECTORY, level, "level-data.json.gz")))
            {
                sonolusLevel = SonolusLevel.Load(stream);
            }

            var runtime = new SonolusPlayRuntime(_engine, sonolusLevel, new NullSonolusPlayHost(), 16.0 / 9.0);
            runtime.Prepare();
            return runtime;
        }

        private static int Counted(LiveScore score) =>
            score.perfectCount + score.greatCount + score.goodCount + score.missCount + score.autoCount;

        private static void Run(SonolusPlayRuntime runtime, SonolusJudgmentTally tally, SonolusAutoplay autoplay)
        {
            for (int n = 0; tally.Remaining > 0; n++)
            {
                Assert.That(n, Is.LessThan(60 * 120), "the level should be judged within two minutes");
                double time = n * DELTA_TIME;
                runtime.Step(time, DELTA_TIME, autoplay != null ? autoplay.Touches(time, DELTA_TIME) : ReadOnlySpan<SonolusTouch>.Empty);
                tally.Update();
            }
        }
    }
}
