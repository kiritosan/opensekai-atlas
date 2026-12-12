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
            SameChart.Learn(server, level.Name, ChartRankCache.FromLevel(server, level, null), replace: true);
            Assert.That(SameChart.Aliases, Is.Empty, "a copy that failed its check names no score key");
            SameChart.Learn(server, level.Name, ChartRankCache.FromLevel(server, level, "sbuga-file"), replace: true);
            SameChart.Learn("sbuga-file", "pjsk-1-master");
            Assert.That(SameChart.Aliases["sbuga-file"], Is.EqualTo(CHART), "only the server replaces a chart already known");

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

        // L18: a server that serves one chart's data under two names must not give it two places in Best 30.
        [Test]
        public void OneScoreKeyServedUnderTwoNamesTakesOnePlace()
        {
            string path = Path.Combine(_root, "PlayHistory.jsonl");
            var history = new RankingHistory(path, new PlayHistorySummaryCache());
            history.Submit(Play("first", "file", 980000, "pjsk-1-master"), null, out _);
            history.Submit(Play("second", "file", 990000, "pjsk-2-master"), null, out var summary);
            Assert.That(history.Read().Entries.Single().Play.RecordId, Is.EqualTo("second"));
            Assert.That(summary.PlayCount, Is.EqualTo(2));

            SameChart.FilePath = Path.Combine(_root, "elsewhere.json");
            Assert.That(new RankingHistory(path, new PlayHistorySummaryCache()).Read().Entries.Count, Is.EqualTo(1));
            Assert.That(new PlayHistorySummaryCache().Reload(path).Values.Single().PlayCount, Is.EqualTo(2));
        }

        // L17: a restored history groups by the chart keys its runs recorded, so a package must be looked up by them too.
        [Test]
        public void AScoreRestoredFromAnotherDeviceIsFoundByThePackage()
        {
            string path = Path.Combine(_root, "PlayHistory.jsonl");
            new RankingHistory(path, new PlayHistorySummaryCache()).Submit(Play("a", "file", 990000, CHART), null, out _);

            SameChart.FilePath = Path.Combine(_root, "elsewhere.json");
            var summaries = new PlayHistorySummaryCache().Load(path);
            Assert.That(summaries[CustomMusicScorePlayHistoryStorage.SummaryKeyOf("file")].PlayCount, Is.EqualTo(1));
        }

        // L19: the table holds what nothing else does for a deleted package, so a damaged file is set aside, not replaced.
        [TestCase("{\"known\":\"pjsk-")]
        [TestCase("")]
        [TestCase("[1]")]
        public void ADamagedTableIsKeptBesideTheNewOne(string damaged)
        {
            File.WriteAllText(SameChart.FilePath, damaged);
            SameChart.Learn("new", CHART);
            Assert.That(SameChart.Aliases.Keys, Is.EqualTo(new[] { "new" }));
            string aside = Directory.GetFiles(_root, "SameCharts.json.corrupt-*").Single();
            Assert.That(File.ReadAllText(aside), Is.EqualTo(damaged));
        }

        // The way out of a wrong name: what the server says now replaces what it said before; what is only remembered does not.
        [Test]
        public void ANewerAnswerFromTheServerMovesTheScoresToTheRightChart()
        {
            string path = Path.Combine(_root, "PlayHistory.jsonl");
            var cache = new PlayHistorySummaryCache();
            var history = new RankingHistory(path, cache);
            history.Submit(Play("wrong", "file", 980000, "pjsk-1-master"), null, out _);
            history.Submit(Play("other", "other", 970000, "pjsk-1-master"), null, out _);
            Assert.That(history.Read().Entries.Count, Is.EqualTo(1), "grouped with another chart by a wrong name");

            SameChart.Learn("file", "pjsk-2-master");
            Assert.That(SameChart.Aliases["file"], Is.EqualTo("pjsk-1-master"));
            var server = SonolusServerAddress.Parse("https://sonolus.sbuga.com");
            var level = SonolusLevel.From(JObject.FromObject(new { name = "sss-2-1-master", rating = 30 }));
            int changes = 0;
            void Count() => changes++;
            SameChart.Changed += Count;
            try
            {
                for (int i = 0; i < 2; i++) SameChart.Learn(server, level.Name, ChartRankCache.FromLevel(server, level, "file"), replace: true);
            }
            finally { SameChart.Changed -= Count; }
            Assert.That(changes, Is.EqualTo(1), "the same answer again changes nothing");

            Assert.That(history.Read().Entries.Count, Is.EqualTo(2));
            var summaries = cache.Load(path);
            Assert.That(summaries["pjsk-2-master"].Best.RecordId, Is.EqualTo("wrong"));
            Assert.That(summaries["pjsk-1-master"].PlayCount, Is.EqualTo(1));

            // After a restart, and folded again: the wrong name the run recorded does not come back.
            SameChart.FilePath = SameChart.FilePath;
            Assert.That(new PlayHistorySummaryCache().Load(path).Keys, Is.EquivalentTo(new[] { "pjsk-1-master", "pjsk-2-master" }));
            Assert.That(new PlayHistorySummaryCache().Reload(path).Keys, Is.EquivalentTo(new[] { "pjsk-1-master", "pjsk-2-master" }));
            Assert.That(new RankingHistory(path, new PlayHistorySummaryCache()).Read().Entries.Count, Is.EqualTo(2));
        }

        // L19: a table that cannot be read right now is not damaged; what it holds is kept and joined later.
        [Test]
        public void ATableInUseIsNeitherReplacedNorSetAside()
        {
            File.WriteAllText(SameChart.FilePath, "{\"known\":\"pjsk-1-master\"}");
            using (File.Open(SameChart.FilePath, FileMode.Open, FileAccess.Read, FileShare.None))
                SameChart.Learn("new", CHART);
            SameChart.Learn("newer", CHART);
            SameChart.FilePath = SameChart.FilePath;
            Assert.That(SameChart.Aliases.Keys, Is.EquivalentTo(new[] { "known", "new", "newer" }));
            Assert.That(Directory.GetFiles(_root, "*.corrupt-*"), Is.Empty);
        }

        // check-1: what was only remembered while the table could not be read gives way to the table; the server's answer does not.
        [Test]
        public void ATableReadLaterKeepsItsChartsUnlessTheServerAnswered()
        {
            File.WriteAllText(SameChart.FilePath, "{\"remembered\":\"pjsk-1-master\",\"answered\":\"pjsk-1-master\"}");
            using (File.Open(SameChart.FilePath, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                SameChart.Learn("remembered", "pjsk-2-master");
                SameChart.Learn("answered", "pjsk-2-master");
                SameChart.Learn("answered", "pjsk-2-master", replace: true);
            }
            SameChart.Learn("another", "pjsk-3-master");
            foreach (bool restarted in new[] { false, true })
            {
                if (restarted) SameChart.FilePath = SameChart.FilePath;
                Assert.That(SameChart.Aliases["remembered"], Is.EqualTo("pjsk-1-master"));
                Assert.That(SameChart.Aliases["answered"], Is.EqualTo("pjsk-2-master"));
                Assert.That(SameChart.Aliases["another"], Is.EqualTo("pjsk-3-master"));
            }
        }

        // check-1: a write that failed is tried again the next time the game learns, even when that is nothing new.
        [Test]
        public void AFailedSaveIsTriedAgain()
        {
            SameChart.Learn("known", CHART);
            using (File.Open(SameChart.FilePath, FileMode.Open, FileAccess.Read, FileShare.None))
                SameChart.Learn("new", CHART);
            int changes = 0;
            void Count() => changes++;
            SameChart.Changed += Count;
            try { SameChart.Learn("new", CHART); }
            finally { SameChart.Changed -= Count; }
            Assert.That(changes, Is.Zero);
            SameChart.FilePath = SameChart.FilePath;
            Assert.That(SameChart.Aliases.Keys, Is.EquivalentTo(new[] { "known", "new" }));
        }

        // check-1: a run saved late must not leave its older name in the snapshot, which teaches a lost table.
        [Test]
        public void ARunSavedLateDoesNotChangeTheChartTheSnapshotKeeps()
        {
            string path = Path.Combine(_root, "PlayHistory.jsonl");
            var history = new RankingHistory(path, new PlayHistorySummaryCache());
            history.Submit(Play("now", "file", 990000, "pjsk-2-master"), null, out _);
            history.Submit(Play("late", "file", 980000, "pjsk-1-master", "2026-12-01T00:00:00Z"), null, out _);
            SameChart.FilePath = Path.Combine(_root, "elsewhere.json");
            Assert.That(new PlayHistorySummaryCache().Load(path).Keys, Is.EqualTo(new[] { "pjsk-2-master" }));
            SameChart.FilePath = Path.Combine(_root, "elsewhere-2.json");
            Assert.That(new PlayHistorySummaryCache().Reload(path).Keys, Is.EqualTo(new[] { "pjsk-2-master" }));
        }

        private static CustomMusicScorePlayHistoryRecord Play(string id, string key, int raw, string chart = null,
            string playedAt = "2026-12-09T00:00:00Z") => new()
        {
            SchemaVersion = 3, RecordId = id, ScoreKey = key, Ranked = true, ChartGroup = chart,
            FormulaVersion = RankingRules.FORMULA_VERSION, MaximumScore = RankingRules.MAXIMUM_SCORE,
            EndReason = PlayResultKind.Completed, PlayedAtUtc = playedAt, Life = 100, TotalComboCount = 300,
            TotalScore = raw, PlayLevel = 30
        };
    }
}
