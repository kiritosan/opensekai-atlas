using System;
using System.Linq;
using NUnit.Framework;
using OpenSekai.App.Library;
using OpenSekai.App.Playback;
using OpenSekai.Infrastructure.Packages;
using OpenSekai.Shared.Packages;
using OpenSekai.Shared.Playback;
using OpenSekai.Shared.Scoring;

namespace OpenSekai.Tests.EditMode
{
    public sealed class TrainingRecommendationsTests
    {
        private static SongPackageItem Song(char key) => new(
            new SongPackage(key.ToString(), new SongPackageManifest { id = key.ToString(), playLevel = 28 }),
            default, true, true, true, false, default, new string(key, 64));

        private static CustomMusicScorePlayHistoryRecord Play(int breaks, int greats) => new()
        {
            EndReason = PlayResultKind.Completed, TotalComboCount = 100, MissCount = breaks,
            GreatCount = greats, IsFullCombo = breaks == 0, IsAllPerfect = breaks + greats == 0
        };

        [Test]
        public void OlderFullComboAndPerfectRunsPreventRepeatedRecommendations()
        {
            var song = Song('a');
            var fc = new TrainingRecommendations.Candidate(song, new[] { Play(0, 3), Play(1, 0) }, 0, false);
            Assert.That(fc.Breaks, Is.Zero);
            Assert.That(fc.Greats, Is.EqualTo(3));
            var ap = new TrainingRecommendations.Candidate(song, new[] { Play(0, 0), Play(0, 2) }, 0, false);
            Assert.That(ap.Greats, Is.Zero);
            Assert.That(ap.Potential, Is.Zero);
        }

        [Test]
        public void RankingPotentialSubtractsExistingContributionOrCutoff()
        {
            long maximum = RankingRules.BasePoints(28, 1000000, 1000000) + RankingRules.Bonus(ClearAward.AllPerfect);
            var item = Song('a');
            var none = Array.Empty<CustomMusicScorePlayHistoryRecord>();
            Assert.That(new TrainingRecommendations.Candidate(item, none, maximum - 4, true).Potential, Is.EqualTo(4));
            Assert.That(new TrainingRecommendations.Candidate(item, none, maximum + 1, true).Potential, Is.Zero);
        }

        [Test]
        public void DailyPlanUsesInstalledChartsAndAvoidsRepeatingTheWarmupForTheChallenge()
        {
            var songs = new[] { Song('a'), Song('b') };
            var planner = new TrainingRecommendations(songs, Array.Empty<CustomMusicScorePlayHistoryRecord>(),
                new Best30Snapshot(0, Array.Empty<Best30Entry>()));
            var patterns = ChartPatterns.Analyze(Array.Empty<double>(), new[] { 1d, 2, 3 }, 0);
            var charts = songs.Select(s => new AtlasChart(s, patterns, 0)).ToArray();
            var log = new TrainingProgress();
            var day = new DateTime(2026, 12, 13);
            var plan = planner.Daily(log, charts, day);
            Assert.That(plan.Count, Is.EqualTo(3));
            Assert.That(plan[1].To, Is.GreaterThan(plan[1].From));
            Assert.That(plan[0].Chart, Is.Not.EqualTo(plan[2].Chart));
            Assert.That(planner.Daily(log, charts, day).Select(t => t.Chart), Is.EqualTo(plan.Select(t => t.Chart)));
        }
    }
}
