using System;
using System.Collections.Generic;
using System.Globalization;
using OpenSekai.App.Library;
using OpenSekai.Shared.Localization;
using UnityEngine;

namespace OpenSekai.App.UI
{
    /// <summary>The page's filters: the backend's groups, in its order.</summary>
    internal enum AchievementCategory
    {
        All,
        Practice,
        Technique,
        Consistency,
        Course,
        Special
    }

    /// <summary>What a medal shows on its face.</summary>
    internal enum AchievementGlyph
    {
        Hits,
        FullCombo,
        AllPerfect,
        Dan,
        Trophy,

        /// <summary>The drawing <see cref="AchievementLook.Emblem"/> names.</summary>
        Emblem
    }

    /// <summary>How one achievement reads and looks: its name, what it asks for, how it is counted, its medal.</summary>
    internal sealed class AchievementLook
    {
        internal AchievementLook(string title, string latin, string goal, string rule, AchievementCategory category,
            AchievementGlyph glyph, string mark, string subMark, Color32 tint, int medalTier = MedalTiers.LOWEST,
            string medalName = null, string grade = null, string emblem = null)
        {
            Title = title;
            Latin = latin;
            Goal = goal;
            Rule = rule;
            Category = category;
            Glyph = glyph;
            Mark = mark;
            SubMark = subMark;
            Tint = tint;
            MedalTier = medalTier;
            MedalName = medalName ?? title;
            Grade = grade;
            Emblem = emblem;
        }

        /// <summary>The name, e.g. 万键之路.</summary>
        internal string Title { get; }

        /// <summary>A short Latin caption beside the name, e.g. 10,000 HITS.</summary>
        internal string Latin { get; }

        /// <summary>What the player has to do, in one line.</summary>
        internal string Goal { get; }

        /// <summary>What counts and what does not.</summary>
        internal string Rule { get; }

        internal AchievementCategory Category { get; }
        internal AchievementGlyph Glyph { get; }

        /// <summary>The big text on the medal (10K, FC, AP); empty for a drawn glyph.</summary>
        internal string Mark { get; }

        /// <summary>The small text under it (LV25+, ×10); may be empty.</summary>
        internal string SubMark { get; }

        internal Color32 Tint { get; }

        /// <summary>Which frame the medal it gives wears, one of <see cref="MedalTiers"/>.</summary>
        internal int MedalTier { get; }

        /// <summary>The medal's text, which its levels can share.</summary>
        internal string MedalName { get; }

        internal string Grade { get; }

        /// <summary>The series whose emblem it wears (<see cref="MedalEmblemArt"/>) or the special medal; null for a mark.</summary>
        internal string Emblem { get; }
    }

    /// <summary>
    /// The words and medals of the achievements. The backend owns the goals (ids, metrics,
    /// targets, what counts); <see cref="AchievementSeriesCopy"/> gives each series its copy and look,
    /// and this keeps the medals of an earlier version. An id neither knows still reads sensibly from
    /// its metric and target, so a new goal never shows a raw id.
    /// </summary>
    internal static class AchievementCopy
    {
        internal static readonly Color32 HitsTint = new Color32(110, 200, 255, 255);
        internal static readonly Color32 FullComboTint = new Color32(255, 198, 112, 255);
        internal static readonly Color32 FullComboDeepTint = new Color32(255, 160, 96, 255);
        internal static readonly Color32 AllPerfectTint = new Color32(255, 150, 210, 255);
        internal static readonly Color32 DanTint = new Color32(172, 146, 255, 255);

        /// <summary>The two ends of ALL PERFECT's letters, as on the result page.</summary>
        internal static readonly Color32 PrismStart = new Color32(255, 146, 214, 255);
        internal static readonly Color32 PrismEnd = new Color32(112, 224, 255, 255);

        internal static string HitsRule => L.T("Perfect、Great、Good、Bad 都算，段位各曲与中途退出前的击打也算；Miss 和自动演奏不计");

        /// <summary>The filters' names, in <see cref="AchievementCategory"/> order.</summary>
        internal static string[] CategoryNames => new[]
        {
            L.T("全部"), L.T("练习曲库"), L.T("单谱技巧"), L.T("稳定发挥"), L.T("段位组曲"), L.T("特殊奖牌")
        };

        private static Dictionary<string, AchievementLook> _known;
        private static LanguageInfo _knownLanguage;

        /// <summary>The medals of an earlier version, in the player's language: built again when it changes.</summary>
        private static Dictionary<string, AchievementLook> Known()
        {
            if (_known != null && _knownLanguage == L.Language) return _known;
            _knownLanguage = L.Language;
            return _known = new Dictionary<string, AchievementLook>(StringComparer.Ordinal)
            {
                ["manual_hits_10000"] = new AchievementLook(L.T("万键之路"), "10,000 HITS", Hits(10000), HitsRule,
                    AchievementCategory.Practice, AchievementGlyph.Hits, "10K", "HITS", HitsTint, 1),
                ["manual_hits_50000"] = new AchievementLook(L.T("五万键之路"), "50,000 HITS", Hits(50000), HitsRule,
                    AchievementCategory.Practice, AchievementGlyph.Hits, "50K", "HITS", HitsTint, 2),
                ["manual_hits_100000"] = new AchievementLook(L.T("十万键之路"), "100,000 HITS", Hits(100000), HitsRule,
                    AchievementCategory.Practice, AchievementGlyph.Hits, "100K", "HITS", HitsTint, 2),
                ["manual_hits_500000"] = new AchievementLook(L.T("五十万键之路"), "500,000 HITS", Hits(500000), HitsRule,
                    AchievementCategory.Practice, AchievementGlyph.Hits, "500K", "HITS", HitsTint, 3),
                ["manual_hits_1000000"] = new AchievementLook(L.T("百万键之路"), "1,000,000 HITS", Hits(1000000), HitsRule,
                    AchievementCategory.Practice, AchievementGlyph.Hits, "1M", "HITS", HitsTint, 4),
                ["fc_lv25"] = new AchievementLook(L.T("高阶全连"), "FULL COMBO · LV.25+", L.T("在 Lv.25 及以上的谱面取得全连"),
                    L.T("全 Perfect 也计为全连；段位中的曲目不计"),
                    AchievementCategory.Technique, AchievementGlyph.FullCombo, "FC", "LV25+", FullComboTint, 2),
                ["fc_lv28_10"] = new AchievementLook(L.T("十面全连"), "10 × FULL COMBO · LV.28+", L.T("在 10 张 Lv.28 及以上的谱面取得全连"),
                    L.T("同一张谱面只计 1 次；全 Perfect 也计为全连"),
                    AchievementCategory.Technique, AchievementGlyph.FullCombo, "FC", "×10", FullComboDeepTint, 3),
                ["first_ap"] = new AchievementLook(L.T("完美无缺"), "ALL PERFECT", L.T("首次取得全 Perfect"),
                    L.T("手动通关且所有判定均为 Perfect；段位中的曲目不计"),
                    AchievementCategory.Technique, AchievementGlyph.AllPerfect, "AP", string.Empty, AllPerfectTint, 2),
                ["first_dan_pass"] = new AchievementLook(L.T("初获段位"), "COURSE CLEAR", L.T("首次通过段位挑战"),
                    L.T("打完段位的全部曲目时生命值大于 0 即为通过，任何段位都算"),
                    AchievementCategory.Course, AchievementGlyph.Dan, string.Empty, string.Empty, DanTint)
            };
        }

        /// <summary>"累计击打 10,000 个音符".</summary>
        private static string Hits(long count) => L.N("累计击打 {1} 个音符", "累计击打 {1} 个音符", count, Number(count));

        /// <summary>The copy of <paramref name="id"/>; from <paramref name="progress"/>'s metric when the id is new.</summary>
        internal static AchievementLook For(string id, AchievementProgress progress = null)
        {
            if (id != null && Known().TryGetValue(id, out AchievementLook look)) return look;
            AchievementGoal goal = AchievementGoals.Find(id);
            if (goal != null)
            {
                return AchievementSeriesCopy.For(goal) ?? new AchievementLook(goal.Title, goal.Id, goal.Description, string.Empty,
                    CategoryOf(goal.Category), AchievementGlyph.Trophy, string.Empty, string.Empty, FullComboTint, goal.MedalFrameTier,
                    goal.MedalName, goal.MedalGrade);
            }

            return progress != null ? FromMetric(progress) : new AchievementLook(L.T("新成就"), "ACHIEVEMENT", L.T("达成了一项新目标"), string.Empty,
                AchievementCategory.All, AchievementGlyph.Trophy, string.Empty, string.Empty, FullComboTint);
        }

        internal static AchievementLook For(AchievementProgress progress) => For(progress?.Id, progress);

        internal static AchievementCategory CategoryOf(AchievementCategoryGroup group)
        {
            switch (group)
            {
                case AchievementCategoryGroup.Practice: return AchievementCategory.Practice;
                case AchievementCategoryGroup.Technique: return AchievementCategory.Technique;
                case AchievementCategoryGroup.Consistency: return AchievementCategory.Consistency;
                case AchievementCategoryGroup.Course: return AchievementCategory.Course;
                case AchievementCategoryGroup.Special: return AchievementCategory.Special;
                default: return AchievementCategory.All;
            }
        }

        internal static bool IsUnlocked(AchievementProgress progress) => progress?.State == AchievementState.Unlocked;

        internal static bool IsReached(AchievementProgress progress) => progress?.ReachedAtUtc.HasValue == true;

        /// <summary>Rewards delivered when the player unlocks this goal.</summary>
        /// <param name="newAvatar">Whether the unlock handed over its avatar; an avatar already owned (from an
        /// older achievement, or a merged backup) is not given again and not named. Null: the goal's own.</param>
        internal static string Received(AchievementProgress progress, bool? newAvatar = null)
        {
            bool avatar = newAvatar ?? progress.Goal.AvatarId != null;
            string received = L.N("已获得 {1} 金币", "已获得 {1} 金币", progress.Goal.CoinReward, ProfileCopy.Number(progress.Goal.CoinReward));
            if (progress.Goal.GivesMedal) received += " · " + L.T("奖牌「{0}」", progress.Goal.MedalDisplayName ?? For(progress).Title);
            return avatar ? received + " · " + L.T("头像") : received;
        }

        /// <summary>True when the goal is reached once or not at all, so a bar would say nothing.</summary>
        internal static bool IsOneShot(AchievementProgress progress) => progress.Target <= 1;

        /// <summary>0 to 1, how far toward the target; 1 once reached.</summary>
        internal static float Fraction(AchievementProgress progress)
        {
            if (progress == null) return 0f;
            if (IsReached(progress)) return 1f;
            if (progress.Target <= 0) return 0f;
            return Mathf.Clamp01((float)((double)progress.Current / progress.Target));
        }

        /// <summary>A whole percentage; never 100 before the goal is reached.</summary>
        internal static int Percent(AchievementProgress progress)
        {
            if (IsReached(progress)) return 100;
            return Mathf.Min(99, Mathf.FloorToInt(Fraction(progress) * 100f));
        }

        /// <summary>Where the count stands, e.g. "6,240 / 10,000" or "3 / 10 张".</summary>
        internal static string Count(AchievementProgress progress)
        {
            string current = Number(Math.Min(progress.Current, progress.Target));
            string target = Number(progress.Target);
            long count = progress.Target;
            switch (progress.Metric)
            {
                case AchievementMetric.FullComboCharts:
                case AchievementMetric.AllPerfect:
                case AchievementMetric.ClearedCharts:
                case AchievementMetric.PerfectHoldCharts:
                case AchievementMetric.DailySetlist:
                case AchievementMetric.RepairedCharts: return L.N("{1} / {2} 张", "{1} / {2} 张", count, current, target);
                case AchievementMetric.LongEnoughClears:
                case AchievementMetric.PerfectRateClears:
                case AchievementMetric.NearMissClears:
                case AchievementMetric.DistinctComboStreak:
                case AchievementMetric.RisingLevels:
                case AchievementMetric.Prism: return L.N("{1} / {2} 局", "{1} / {2} 局", count, current, target);
                case AchievementMetric.PracticeDays:
                case AchievementMetric.ReviewDays: return L.N("{1} / {2} 天", "{1} / {2} 天", count, current, target);
                case AchievementMetric.ChartRetries:
                case AchievementMetric.PassedCourses:
                case AchievementMetric.PerfectRateCourses:
                case AchievementMetric.Encore: return L.N("{1} / {2} 次", "{1} / {2} 次", count, current, target);
                default: return current + " / " + target;
            }
        }

        /// <summary>What the player has piled up beyond the goal, e.g. "累计 12,480 键"; null when nothing more to say.</summary>
        internal static string Total(AchievementProgress progress)
        {
            switch (progress.Metric)
            {
                case AchievementMetric.ManualHits: return L.N("累计 {1} 键", "累计 {1} 键", progress.Current, Number(progress.Current));
                case AchievementMetric.FullComboCharts:
                    return progress.Current > 0 ? L.N("已全连 {1} 张", "已全连 {1} 张", progress.Current, Number(progress.Current)) : null;
                default: return null;
            }
        }

        /// <summary>The day and time it was unlocked, on this device's clock.</summary>
        internal static string When(DateTimeOffset when) =>
            when.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);

        /// <summary>The names of <paramref name="ids"/> in 「」, joined for one line.</summary>
        internal static string Names(IReadOnlyList<string> ids, int limit = 3)
        {
            if (ids == null || ids.Count == 0) return string.Empty;
            var parts = new List<string>();
            for (int i = 0; i < ids.Count && i < limit; i++) parts.Add(For(ids[i]).Title);
            string names = UiText.QuotedList(parts);
            // L10N: {1} names the first few achievements, each in its own quotes; {0} is how many there are in all.
            return ids.Count > limit ? L.N("{1} 等 {0} 项", "{1} 等 {0} 项", ids.Count, names) : names;
        }

        internal static string Number(long value) => value.ToString("N0", CultureInfo.InvariantCulture);

        private static AchievementLook FromMetric(AchievementProgress progress)
        {
            string target = Number(progress.Target);
            long count = progress.Target;
            switch (progress.Metric)
            {
                case AchievementMetric.ManualHits:
                    return new AchievementLook(L.T("累计击打 {0}", target), target + " HITS", Hits(progress.Target),
                        L.T("Perfect、Great、Good、Bad 都算；Miss 和自动演奏不计"), AchievementCategory.Practice, AchievementGlyph.Hits,
                        Short(progress.Target), "HITS", HitsTint);
                case AchievementMetric.FullComboCharts:
                    return new AchievementLook(L.N("{1} 张全连", "{1} 张全连", count, target), target + " × FULL COMBO",
                        progress.MinimumLevel > 0
                            ? L.N("在 {1} 张 Lv.{2} 及以上的谱面取得全连", "在 {1} 张 Lv.{2} 及以上的谱面取得全连", count, target, progress.MinimumLevel)
                            : L.N("在 {1} 张谱面取得全连", "在 {1} 张谱面取得全连", count, target),
                        L.T("同一张谱面只计 1 次；全 Perfect 也计为全连"),
                        AchievementCategory.Technique, AchievementGlyph.FullCombo, "FC",
                        progress.Target > 1 ? "×" + target : progress.MinimumLevel > 0 ? "LV" + progress.MinimumLevel + "+" : string.Empty,
                        FullComboTint);
                case AchievementMetric.AllPerfect:
                    return new AchievementLook("ALL PERFECT", "ALL PERFECT", L.T("取得全 Perfect"), L.T("手动通关且所有判定均为 Perfect"),
                        AchievementCategory.Technique, AchievementGlyph.AllPerfect, "AP", string.Empty, AllPerfectTint);
                default:
                    return new AchievementLook(L.T("段位通关"), "COURSE CLEAR", L.T("通过段位挑战"), L.T("打完段位的全部曲目时生命值大于 0 即为通过"),
                        AchievementCategory.Course, AchievementGlyph.Dan, string.Empty, string.Empty, DanTint);
            }
        }

        /// <summary>10000 → 10K, 2500 → 2.5K, 900 → 900, 2000000 → 2M.</summary>
        internal static string Short(long value)
        {
            if (value < 1000) return value.ToString(CultureInfo.InvariantCulture);
            bool millions = value >= 1000000;
            double scaled = value / (millions ? 1000000d : 1000d);
            return scaled.ToString("0.#", CultureInfo.InvariantCulture) + (millions ? "M" : "K");
        }
    }
}
