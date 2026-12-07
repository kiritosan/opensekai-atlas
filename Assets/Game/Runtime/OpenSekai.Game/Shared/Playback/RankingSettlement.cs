using System;
using System.Collections.Generic;
using Sekai.Core.Live;
using OpenSekai.Shared.Scoring;

namespace OpenSekai.Shared.Playback
{
    public enum ClearAward { None, Clear, FullCombo, AllPerfect }
    public enum RankingEligibility { Eligible, Auto, Incomplete, TestPlay, MissingChart, UnknownRules, InvalidChart, LoadError, Unranked, BelowRankC, Practice, NextSekaiEngine }
    public enum HistorySaveState { NotRecorded, Saved, SaveFailed }

    public static class RankingRules
    {
        public const int FORMULA_VERSION = 3;
        public const int MAXIMUM_SCORE = ScoreGauge.MAXIMUM_SCORE;
        private const int POINTS_PER_LEVEL = 10;
        private const int SCORE_PER_POINT = 1000;
        private const int GRADE_LINE_BONUS = POINTS_PER_LEVEL / 2;
        private const int FIRST_TOP_SEGMENT = 1000;
        private const int TOP_SEGMENT_SHRINK = 50;
        private static readonly int[] _gradeLines = { ScoreGauge.SCORE_B, ScoreGauge.SCORE_A, ScoreGauge.SCORE_S };
        // Everything earned from the C line up to the S line, so the S line itself lands on ten points per level.
        private const int POINTS_FROM_C_TO_S =
            (ScoreGauge.SCORE_S - ScoreGauge.SCORE_C) / SCORE_PER_POINT + 3 * GRADE_LINE_BONUS;
        private static readonly int[] _tierStarts = { 0, 6000, 6900, 7800, 9000, 9900, 10500 };

        /// <summary>Returns the highest tier reached, or -1 below the first threshold.</summary>
        public static int Tier(long total) => Array.FindLastIndex(_tierStarts, threshold => total >= threshold);

        public static int TierStart(int tier) => _tierStarts[tier];

        /// <summary>Returns the next tier's starting total, or null at the highest tier.</summary>
        public static int? NextTierThreshold(long total)
        {
            int nextTier = Tier(total) + 1;
            return nextTier < _tierStarts.Length ? _tierStarts[nextTier] : null;
        }

        // Every history version contains the raw inputs needed to rebuild Best 30 under the current formula.
        public static bool SupportsFormula(int version) => version >= 1 && version <= FORMULA_VERSION;

        public static bool ReachesRankC(int score, int maximum) =>
            maximum > 0 && (long)score * MAXIMUM_SCORE >= (long)maximum * ScoreGauge.SCORE_C;

        /// <summary>
        /// Whole points only: a point counts once its score is reached. Below the S line each 1,000 is a point and
        /// each of the B, A and S lines adds half a level. Above it the last 10,000 split into segments that shrink
        /// from 1,000 by 50 down to 250, one point each. The S line alone is exactly ten points per level.
        /// </summary>
        public static long BasePoints(int level, int score, int maximum)
        {
            if (level <= 0 || maximum <= 0) throw new ArgumentOutOfRangeException();
            if (!ReachesRankC(score, maximum)) return 0;

            long normalized = (long)Math.Min(score, maximum) * MAXIMUM_SCORE / maximum;
            long belowS = Math.Min(normalized, ScoreGauge.SCORE_S) - ScoreGauge.SCORE_C;
            long points = (long)level * POINTS_PER_LEVEL - POINTS_FROM_C_TO_S + belowS / SCORE_PER_POINT;
            foreach (int line in _gradeLines)
                if (normalized >= line) points += GRADE_LINE_BONUS;
            long end = ScoreGauge.SCORE_S;
            for (int width = FIRST_TOP_SEGMENT; end < MAXIMUM_SCORE; width -= TOP_SEGMENT_SHRINK)
            {
                end += width;
                if (normalized < end) break;
                points++;
            }
            return Math.Max(0, points);
        }

        public static int Bonus(ClearAward award) =>
            award == ClearAward.AllPerfect ? POINTS_PER_LEVEL : award == ClearAward.FullCombo ? POINTS_PER_LEVEL / 2 : 0;

        public static ClearAward Award(PlayResultKind kind, bool auto, LiveScore score)
        {
            if (auto || kind != PlayResultKind.Completed || score.totalComboCount <= 0 || score.autoCount != 0)
                return ClearAward.None;
            if (score.goodCount == 0 && score.badCount == 0 && score.missCount == 0)
            {
                if (score.perfectCount == score.totalComboCount && score.greatCount == 0)
                    return ClearAward.AllPerfect;
                if (score.maxCombo == score.totalComboCount) return ClearAward.FullCombo;
            }
            return ClearAward.Clear;
        }
    }

    /// <summary>Chart best and personal ranking immediately before or after a play. Positions are one-based.</summary>
    public readonly struct RankingStanding
    {
        public long Total { get; }
        public int TierId => RankingRules.Tier(Total);
        public long? ChartBest { get; }
        public int? ChartPosition { get; }
        public RankingStanding(long total, long? chartBest, int? chartPosition)
        {
            Total = total;
            ChartBest = chartBest;
            ChartPosition = chartPosition;
        }
    }

    public sealed class RankingSettlement
    {
        public string PlayId { get; }
        public string ScoreKey { get; }
        public RankingEligibility Eligibility { get; }
        public HistorySaveState SaveState { get; }
        public ClearAward Award { get; }
        public long CoinReward { get; }
        public long BasePoints { get; }
        public int Bonus => Eligibility == RankingEligibility.Eligible ? RankingRules.Bonus(Award) : 0;
        public long Points => BasePoints + Bonus;
        public RankingStanding Before { get; }
        public RankingStanding After { get; }
        public long Delta => After.Total - Before.Total;
        public bool TierUp => After.TierId > Before.TierId;
        public bool ChartImproved => After.ChartBest.HasValue &&
            (!Before.ChartBest.HasValue || After.ChartBest.Value > Before.ChartBest.Value);
        public IReadOnlyList<string> ReachedAchievementIds { get; }

        public RankingSettlement(string playId, string scoreKey, RankingEligibility eligibility,
            HistorySaveState saveState, ClearAward award, long basePoints, RankingStanding before, RankingStanding after,
            IReadOnlyList<string> reachedAchievementIds = null, long coinReward = 0)
        {
            PlayId = playId;
            ScoreKey = scoreKey;
            Eligibility = eligibility;
            SaveState = saveState;
            Award = award;
            CoinReward = coinReward;
            BasePoints = basePoints;
            Before = before;
            After = after;
            ReachedAchievementIds = reachedAchievementIds == null || reachedAchievementIds.Count == 0
                ? Array.Empty<string>() : new List<string>(reachedAchievementIds).AsReadOnly();
        }
    }
}
