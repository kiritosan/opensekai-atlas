using System;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using OpenSekai.App.Library;
using OpenSekai.Infrastructure.Packages;
using OpenSekai.Infrastructure.Sonolus;
using OpenSekai.Shared.Playback;

namespace OpenSekai.Tests.EditMode.Packages
{
    // Sbuga and sonolus.sekai.best serve Project SEKAI's charts, each in its own engine's data: one chart, two score keys.
    public class SameChartTests
    {
        private const string CHART = "pjsk-797-master";
        private string _root;
        private string _previousAliases;

        [SetUp]
        public void SetUp()
        {
            _root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "OpenSekai-same-chart-" + Guid.NewGuid().ToString("N"))).FullName;
            _previousAliases = SameChart.FilePath;
            SameChart.FilePath = Path.Combine(_root, "SameCharts.json");
        }

        [TearDown]
        public void TearDown()
        {
            SameChart.FilePath = _previousAliases;
            Directory.Delete(_root, true);
        }

        [TestCase("https://sonolus.sbuga.com", "sss-797-1354-master", CHART)]
        [TestCase("https://sonolus.sbuga.com/en", "sss-797-2141-master", CHART)]
        [TestCase("https://sonolus.sekai.best", "sekai-best-797-2141-master", CHART)]
        [TestCase("https://sonolus.sekai.best:443", "sekai-best-1-1-append", "pjsk-1-append")]
        [TestCase("https://sonolus.sekai.best", "sss-797-1354-master", null)]
        [TestCase("https://sonolus.sbuga.com", "sekai-best-797-1354-master", null)]
        [TestCase("https://sonolus.sbuga.com", "sss-797-1354-extra", null)]
        [TestCase("https://sonolus.sbuga.com", "sss-0797-1354-master", null)]
        [TestCase("https://untitledcharts.com", "sss-797-1354-master", null)]
        [TestCase("https://sonolus.sekai.best.other.test", "sekai-best-797-1354-master", null)]
        public void OneChartOnEitherServerAndEveryVocalSharesAKey(string url, string name, string expected)
        {
            Assert.That(SameChart.KeyOf(SonolusServerAddress.Parse(url), name), Is.EqualTo(expected));
        }

        [TestCase("https://sonolus.sekai.best", true)]
        [TestCase("https://sonolus.sekai.best:443", true)]
        [TestCase("https://sonolus.sekai.best:444", false)]
        [TestCase("https://sonolus.sekai.best.other.test", false)]
        public void SekaiBestRanksEveryLevel(string url, bool expected)
        {
            var server = SonolusServerAddress.Parse(url);
            var level = SonolusLevel.From(JObject.FromObject(new { name = "sekai-best-797-1354-master", rating = 30 }));
            Assert.That(ChartRankCache.IsRankedLevel(server, level), Is.EqualTo(expected));
            Assert.That(ChartRankCache.FromLevel(server, level, "original").Matches("original", 30), Is.EqualTo(expected));
            string key = ChartRankCache.SonolusKey(server, level.Name);
            if (expected) Assert.That(key, Does.Match("^sekaibest-[0-9a-f]{64}$"));
            else Assert.That(key, Is.Null);
            Assert.That(ChartRankCache.IsEveryLevelKey(key), Is.EqualTo(expected));
        }

        [Test]
        public void AVerifiedRankedCopyTeachesItsScoreKeyAndTheFileKeepsIt()
        {
            var server = SonolusServerAddress.Parse("https://sonolus.sbuga.com");
            var level = SonolusLevel.From(JObject.FromObject(new { name = "sss-797-1354-master", rating = 30 }));
            SameChart.Learn(server, level.Name, ChartRankCache.FromLevel(server, level, null));
            Assert.That(SameChart.Aliases, Is.Empty, "a copy that failed its check names no score key");
            SameChart.Learn(server, level.Name, ChartRankCache.FromLevel(server, level, "sbuga-file"));
            SameChart.Learn("sbuga-file", "pjsk-1-master");
            Assert.That(SameChart.Aliases["sbuga-file"], Is.EqualTo(CHART), "a score key keeps the first chart it was given");

            string file = SameChart.FilePath;
            SameChart.FilePath = file; // Forgets what is in memory.
            Assert.That(SameChart.Aliases["sbuga-file"], Is.EqualTo(CHART));
            Assert.That(CustomMusicScorePlayHistoryStorage.SummaryKeyOf("sbuga-file"), Is.EqualTo(CHART));
            Assert.That(CustomMusicScorePlayHistoryStorage.SummaryKeyOf("other"), Is.EqualTo("other"));
        }

        [Test]
        public void BestThirtyAndTheStoredScoresCountAChartPlayedOnBothServersOnce()
        {
            string path = Path.Combine(_root, "PlayHistory.jsonl");
            var history = new RankingHistory(path, new PlayHistorySummaryCache());
            // Recorded before chart keys: nothing says which chart it is yet.
            history.Submit(Play("sbuga-old", "sbuga-file", 995000), null, out _);
            history.Submit(Play("other", "other-file", 970000), null, out _);
            history.Submit(Play("sekai", "sekai-file", 980000, CHART), null, out var sekai);
            Assert.That(history.Read().Entries.Count, Is.EqualTo(3));
            Assert.That(sekai.PlayCount, Is.EqualTo(1));

            // The installed Sbuga copy is found to be that chart (its verdict names its score key).
            SameChart.Learn("sbuga-file", CHART);
            var board = history.Read();
            Assert.That(board.Entries.Select(entry => entry.Play.RecordId), Is.EqualTo(new[] { "sbuga-old", "other" }));
            var again = history.Submit(Play("sekai-again", "sekai-file", 990000, CHART), null, out var merged);
            Assert.That(again.Before.ChartBest, Is.EqualTo(again.After.ChartBest), "the Sbuga best still stands");
            Assert.That(again.Before.Total, Is.EqualTo(again.After.Total));
            Assert.That(merged.PlayCount, Is.EqualTo(3));
            Assert.That(merged.Best.RecordId, Is.EqualTo("sbuga-old"));

            var reopened = new RankingHistory(path, new PlayHistorySummaryCache());
            Assert.That(reopened.Read().Total, Is.EqualTo(board.Total));
            var summaries = new PlayHistorySummaryCache().Reload(path);
            Assert.That(summaries.Keys, Is.EquivalentTo(new[] { CHART, "other-file" }));
            Assert.That(summaries[CHART].PlayCount, Is.EqualTo(3));
        }

        [Test]
        public void ARunThatRecordedItsChartBringsTheOlderRunsOfItsCopyAlong()
        {
            string path = Path.Combine(_root, "PlayHistory.jsonl");
            var history = new RankingHistory(path, new PlayHistorySummaryCache());
            history.Submit(Play("old", "sbuga-file", 995000), null, out _);
            history.Submit(Play("sekai", "sekai-file", 980000, CHART), null, out _);
            Assert.That(history.Read().Entries.Count, Is.EqualTo(2));
            history.Submit(Play("new", "sbuga-file", 950000, CHART), null, out var summary);
            Assert.That(history.Read().Entries.Single().Play.RecordId, Is.EqualTo("old"));
            Assert.That(summary.PlayCount, Is.EqualTo(3));

            // Restored on a device that has learned nothing: the history alone groups them.
            SameChart.FilePath = Path.Combine(_root, "elsewhere.json");
            Assert.That(new RankingHistory(path, new PlayHistorySummaryCache()).Read().Entries.Single().Play.RecordId, Is.EqualTo("old"));
            Assert.That(new PlayHistorySummaryCache().Reload(path)[CHART].PlayCount, Is.EqualTo(3));
        }

        [Test]
        public void AnUnrankedRunNamesNoChart()
        {
            string path = Path.Combine(_root, "PlayHistory.jsonl");
            var history = new RankingHistory(path, new PlayHistorySummaryCache());
            var edited = Play("edited", "edited-file", 1000000, CHART);
            history.Submit(new CustomMusicScorePlayHistoryRecord
            {
                SchemaVersion = edited.SchemaVersion, RecordId = edited.RecordId, ScoreKey = edited.ScoreKey, Ranked = false, ChartGroup = CHART,
                FormulaVersion = edited.FormulaVersion, MaximumScore = edited.MaximumScore, EndReason = edited.EndReason,
                PlayedAtUtc = edited.PlayedAtUtc, Life = edited.Life, TotalComboCount = edited.TotalComboCount,
                TotalScore = edited.TotalScore, PlayLevel = edited.PlayLevel
            }, null, out _);
            Assert.That(SameChart.Aliases, Is.Empty);
            Assert.That(history.Read().Entries, Is.Empty);
        }

        private static CustomMusicScorePlayHistoryRecord Play(string id, string key, int raw, string chart = null) => new()
        {
            SchemaVersion = 3, RecordId = id, ScoreKey = key, Ranked = true, ChartGroup = chart,
            FormulaVersion = RankingRules.FORMULA_VERSION, MaximumScore = RankingRules.MAXIMUM_SCORE,
            EndReason = PlayResultKind.Completed, PlayedAtUtc = "2026-12-09T00:00:00Z", Life = 100, TotalComboCount = 300,
            TotalScore = raw, PlayLevel = 30
        };
    }
}
