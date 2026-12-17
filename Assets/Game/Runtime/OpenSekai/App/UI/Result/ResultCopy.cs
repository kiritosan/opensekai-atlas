using System.Globalization;
using OpenSekai.Shared.Localization;
using OpenSekai.Shared.Playback;

namespace OpenSekai.App.UI
{
    /// <summary>The words and numbers of the result page, kept apart from its layout.</summary>
    internal static class ResultCopy
    {
        internal static string NewRecord => L.T("新纪录");
        internal static string TierUp => L.T("个人评级提升");
        internal static string NotSaved => L.T("成绩未保存");

        internal static string Number(long value) => value.ToString("N0", CultureInfo.InvariantCulture);

        internal static string Signed(long value) => (value > 0 ? "+" : string.Empty) + Number(value);

        /// <summary>The big mark over the score. All perfect wins over full combo; empty for a load error.</summary>
        internal static string Award(PlayResult result)
        {
            if (!result.HasScore) return string.Empty;
            if (result.IsAuto) return "AUTO";
            switch (result.Award)
            {
                case ClearAward.AllPerfect: return "ALL PERFECT";
                case ClearAward.FullCombo: return "FULL COMBO";
            }

            switch (result.Kind)
            {
                case PlayResultKind.Completed: return "CLEAR";
                case PlayResultKind.Retired: return "RETIRED";
                default: return "FAILED";
            }
        }

        internal static string Mode(PlayResult result) => result.IsAuto ? LibraryModes.AutoTitle : LibraryModes.ManualTitle;

        /// <summary>Why this run adds nothing to the Ranking Score; null when it takes part.</summary>
        internal static string Exclusion(PlayResult result, RankingSettlement ranking)
        {
            switch (ranking.Eligibility)
            {
                case RankingEligibility.Eligible: return null;
                // L10N: {0} is the mode's name, 自动演奏.
                case RankingEligibility.Auto: return L.T("{0}不计入 Ranking Score", LibraryModes.AutoTitle);
                case RankingEligibility.Incomplete:
                    return result.Kind == PlayResultKind.Retired ? L.T("中途退出，本局不计入 Ranking Score") : L.T("本局未通关，不计入 Ranking Score");
                case RankingEligibility.TestPlay: return L.T("测试游玩不计入 Ranking Score");
                case RankingEligibility.Practice: return L.T("练习不计入 Ranking Score 与最佳成绩");
                case RankingEligibility.MissingChart: return L.T("谱面缺少标识，本局无法计入");
                case RankingEligibility.UnknownRules: return L.T("计分规则无法识别，本局无法计入");
                case RankingEligibility.InvalidChart: return L.T("谱面难度或满分无效，本局无法计入");
                case RankingEligibility.BelowRankC: return L.T("成绩评级未达到 C 级，本局不计入 Ranking Score");
                case RankingEligibility.Unranked: return L.T("本局成绩为 Unranked，不计入 Ranking Score");
                case RankingEligibility.LoadError: return L.T("无法加载曲包，本局未开始");
                case RankingEligibility.NextSekaiEngine: return L.T("这局的成绩没能记录，不计入 Ranking Score");
                default: return L.T("本局不计入 Ranking Score");
            }
        }

        /// <summary>The line under the total once the run is in: what it did to the Ranking Score.</summary>
        internal static string Standing(RankingSettlement ranking)
        {
            if (ranking.Delta > 0) return Number(ranking.Before.Total) + "  →  " + Number(ranking.After.Total);
            if (ranking.ChartImproved && !ranking.After.ChartPosition.HasValue) return L.T("谱面新纪录在 Best 30 之外，总分持平");
            if (!ranking.ChartImproved && ranking.Before.ChartBest.HasValue) return L.T("未超过该谱最佳，总分持平");
            return L.T("总分持平");
        }

        /// <summary>Base points, then the full combo or all perfect bonus when there is one.</summary>
        internal static string Breakdown(RankingSettlement ranking)
        {
            if (ranking.Eligibility != RankingEligibility.Eligible) return L.T("本局未获得积分");
            string text = L.T("基础 {0}", Number(ranking.BasePoints));
            if (ranking.Bonus <= 0) return text;
            string award = ranking.Award == ClearAward.AllPerfect
                ? L.T("全 Perfect 奖励 +{0}", Number(ranking.Bonus))
                : L.T("全连奖励 +{0}", Number(ranking.Bonus));
            return text + "   " + award;
        }

        /// <summary>This chart's best points after the run, with where it came from when it moved.</summary>
        internal static string ChartBest(RankingSettlement ranking)
        {
            long? after = ranking.After.ChartBest;
            if (!after.HasValue) return L.T("暂无记录");
            long? before = ranking.Before.ChartBest;
            return ranking.ChartImproved && before.HasValue
                ? Number(before.Value) + "  →  " + Number(after.Value)
                : Number(after.Value);
        }

        /// <summary>This chart's place in the Best 30 after the run.</summary>
        internal static string Position(RankingSettlement ranking)
        {
            int? after = ranking.After.ChartPosition;
            if (!after.HasValue) return ranking.After.ChartBest.HasValue ? L.T("榜外") : "—";
            int? before = ranking.Before.ChartPosition;
            return before.HasValue && before.Value != after.Value
                ? L.T("第 {0} → {1} 名", before.Value, after.Value)
                : L.T("第 {0} 名", after.Value);
        }
    }
}
