using System;
using System.Collections.Generic;
using OpenSekai.App.Library;
using OpenSekai.Shared.Playback;
using OpenSekai.Shared.Scoring;
using Sekai.Core.Live;

namespace OpenSekai.App.Playback
{
    public enum SettlementExample
    {
        FirstClear, SameChartFullCombo, NewChartAllPerfectTierUp, OutsideBest30,
        Auto, Failed, Retired, SaveFailed
    }

    /// <summary>Deterministic, memory-only results for the result screen. Safe to call from a preview.</summary>
    public static class SettlementSamples
    {
        public static PlayResult Create(SettlementExample example) => Create(example, "preview-" + example);

        internal static PlayResult Create(SettlementExample example, string playId)
        {
            var board = new Best30Index();
            var prior = new List<CustomMusicScorePlayHistoryRecord>();
            void Seed(string id, string chart, int chartLevel, LiveScore live)
            {
                var saved = Record(id, chart, chart, chartLevel, live, PlayResultKind.Completed);
                prior.Add(saved);
                board.Evaluate(saved, HistorySaveState.Saved);
            }
            var kind = PlayResultKind.Completed;
            var state = HistorySaveState.Saved;
            var mode = (RankingEligibility?)null;
            string key = "preview-chart";
            int level = 30;
            var score = NormalClear();
            switch (example)
            {
                case SettlementExample.FirstClear:
                    break;
                case SettlementExample.SameChartFullCombo:
                    Seed("prior", key, level, NormalClear());
                    score = FullCombo();
                    break;
                case SettlementExample.NewChartAllPerfectTierUp:
                case SettlementExample.OutsideBest30:
                    for (int i = 1; i <= 30; i++)
                    {
                        int seedLevel = i <= 6 ? 24 : 23;
                        Seed("seed-" + i, "chart-" + i, seedLevel, AllPerfect());
                    }
                    if (example == SettlementExample.OutsideBest30)
                    {
                        level = 20;
                        Seed("off-board", key, level, NormalClear());
                        score = FullCombo();
                    }
                    else score = AllPerfect();
                    break;
                case SettlementExample.Auto:
                    score = new LiveScore { autoCount = 300, totalComboCount = 300, totalScore = 1000000, life = 1000 };
                    mode = RankingEligibility.Auto;
                    state = HistorySaveState.NotRecorded;
                    break;
                case SettlementExample.Failed:
                case SettlementExample.Retired:
                    kind = example == SettlementExample.Failed ? PlayResultKind.Failed : PlayResultKind.Retired;
                    score = new LiveScore { perfectCount = 90, missCount = 10, totalComboCount = 300,
                        totalScore = 300000, maxCombo = 90, rank = Sekai.ScoreRank.D, life = kind == PlayResultKind.Failed ? 0 : 500 };
                    break;
                case SettlementExample.SaveFailed:
                    Seed("prior", key, level, NormalClear());
                    score = FullCombo();
                    state = HistorySaveState.SaveFailed;
                    break;
                default: throw new ArgumentOutOfRangeException(nameof(example));
            }

            string title = "联调谱面 · " + level; // l10n-ignore: a sample run for screenshots
            var record = Record(playId, key, title, level, score, kind);
            IReadOnlyList<string> reached = Array.Empty<string>();
            if (state == HistorySaveState.Saved)
            {
                var before = AchievementIndex.Build(prior, null).Snapshot();
                prior.Add(record);
                reached = AchievementIndex.NewlyReached(before, AchievementIndex.Build(prior, null).Snapshot());
            }
            var receipt = board.Evaluate(record, state, mode, reached);
            bool auto = mode == RankingEligibility.Auto;
            // A run with GREATs swiped a few flicks the wrong way. Only the page sees them, so the record
            // and the achievements it reaches stay as they were.
            LiveScore shown = score;
            if (score.greatCount > 0) (shown.flickJudgments, shown.perfectFlicks, shown.flickCount) = (40, 37, 3);
            return new PlayResult(kind, auto, string.Empty, title, level, shown, settlement: receipt, difficulty: "master")
                .WithTiming(auto ? HitTimingSummary.Empty
                    : SampleTiming(score.perfectCount + score.greatCount + score.goodCount + score.badCount, (int)example,
                        score.greatCount + score.goodCount + score.badCount == 0));
        }

        /// <summary>
        /// A run's worth of offsets leaning a little late, the way a phone's touch delay usually leaves them,
        /// graded by the 普通 note's windows. The same example always draws the same offsets.
        /// </summary>
        /// <param name="perfectOnly">An ALL PERFECT run: every hit inside the PERFECT window.</param>
        internal static HitTimingSummary SampleTiming(int hits, int seed, bool perfectOnly)
        {
            var random = new Random(9173 + seed);
            var offsets = new float[hits];
            var grades = new byte[hits];
            for (int i = 0; i < hits; i++)
            {
                // Box–Muller: a normal spread around a 14 ms lean.
                double u = 1d - random.NextDouble();
                double v = random.NextDouble();
                double normal = Math.Sqrt(-2d * Math.Log(u)) * Math.Cos(2d * Math.PI * v);
                double limit = perfectOnly ? 41d : 124d;
                float offset = (float)Math.Max(-limit, Math.Min(limit, perfectOnly ? 6d + 11d * normal : 14d + 21d * normal));
                float distance = Math.Abs(offset);
                offsets[i] = offset;
                grades[i] = (byte)(distance <= 41.7f ? 0 : distance <= 83.3f ? 1 : distance <= 108.3f ? 2 : 3);
            }

            return new HitTimingSummary(offsets, grades, 1000f / 120f);
        }

        private static CustomMusicScorePlayHistoryRecord Record(string id, string key, string title, int level,
            LiveScore score, PlayResultKind kind)
        {
            var award = RankingRules.Award(kind, score.autoCount > 0, score);
            return new CustomMusicScorePlayHistoryRecord
            {
                SchemaVersion = 3, RecordId = id, ScoreKey = key, Ranked = true, Title = title, PlayLevel = level,
                PlayedAtUtc = "2026-11-22T00:00:00.0000000Z", EndReason = kind,
                FormulaVersion = RankingRules.FORMULA_VERSION, MaximumScore = RankingRules.MAXIMUM_SCORE,
                TotalScore = score.totalScore, Life = score.life, TotalComboCount = score.totalComboCount,
                AutoCount = score.autoCount, PerfectCount = score.perfectCount, GreatCount = score.greatCount,
                MissCount = score.missCount, MaxCombo = score.maxCombo, Difficulty = "master",
                IsFullCombo = award == ClearAward.FullCombo || award == ClearAward.AllPerfect,
                IsAllPerfect = award == ClearAward.AllPerfect
            };
        }

        private static LiveScore NormalClear() => new() { totalScore = 980000, totalComboCount = 300,
            perfectCount = 294, missCount = 6, maxCombo = 180, life = 640, rank = Sekai.ScoreRank.A };
        private static LiveScore FullCombo() => new() { totalScore = 980000, totalComboCount = 300,
            perfectCount = 280, greatCount = 20, maxCombo = 300, life = 1000, rank = Sekai.ScoreRank.A };
        private static LiveScore AllPerfect() => new() { totalScore = 1000000, totalComboCount = 300,
            perfectCount = 300, maxCombo = 300, life = 1000, rank = Sekai.ScoreRank.S };
    }
}
