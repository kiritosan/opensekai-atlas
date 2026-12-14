using System;
using System.Collections.Generic;
using System.Globalization;
using OpenSekai.App.Library;
using OpenSekai.Shared.Localization;
using UnityEngine;

namespace OpenSekai.App.UI
{
    /// <summary>
    /// How each series of achievements reads and looks: its color and emblem, and from a goal's own
    /// numbers what the level asks for in one line, what counts, and the few characters under its
    /// emblem. The names and the medals come from the goal. A special medal takes its own emblem.
    /// </summary>
    internal static class AchievementSeriesCopy
    {
        private static string RankedOnly => L.T("只计 Ranked 谱面");
        private static string NewDay => L.T("每天 04:00 换日");
        private static string ComboBreakRule => L.T("Good、Bad、Miss 各计 1 次断连");

        private static readonly Dictionary<string, AchievementLook> _looks = new Dictionary<string, AchievementLook>(StringComparer.Ordinal);
        private static LanguageInfo _looksLanguage;

        /// <summary>The look of <paramref name="goal"/>; null for a series this table does not know.</summary>
        internal static AchievementLook For(AchievementGoal goal)
        {
            // Switching the language reloads the scene, not the statics: what was built in the old one goes.
            if (_looksLanguage != L.Language)
            {
                _looks.Clear();
                _looksLanguage = L.Language;
            }

            if (_looks.TryGetValue(goal.Id, out AchievementLook look)) return look;
            look = Build(goal);
            if (look != null) _looks[goal.Id] = look;
            return look;
        }

        // In the counted lines {0} is the target as a count, for the plural, and {1} the same number written with
        // thousands separators.
        private static AchievementLook Build(AchievementGoal goal)
        {
            string target = Number(goal.Target);
            int count = goal.Target;
            string level = "Lv." + goal.MinimumLevel;
            string keys = L.N("{1} 键", "{1} 键", goal.MinimumKeys, Number(goal.MinimumKeys));
            int threshold = goal.Threshold;
            switch (goal.Series)
            {
                case "HIT":
                    return Look(goal, new Color32(110, 200, 255, 255), target + " HITS", Short(goal.Target),
                        L.N("累计击打 {1} 个音符", "累计击打 {1} 个音符", count, target), AchievementCopy.HitsRule);
                case "SET":
                    return Look(goal, new Color32(255, 158, 138, 255), target + " CLEARS", "×" + Short(goal.Target),
                        L.N("通关 {1} 局，每首曲目至少 1 分钟", "通关 {1} 局，每首曲目至少 1 分钟", count, target),
                        L.T("重打同一张谱面也算；失败、自动演奏和段位中的曲目不计"));
                case "MAP":
                    return Look(goal, new Color32(96, 212, 188, 255), target + " CHARTS", "×" + target,
                        L.N("通关 {1} 张不同的谱面", "通关 {1} 张不同的谱面", count, target),
                        L.T("按谱面内容计数，换包或改名仍是同一张；同一首歌的不同难度分开算"));
                case "DAY":
                    return Look(goal, new Color32(160, 172, 255, 255), target + (goal.Target == 1 ? " DAY" : " DAYS"), target + " D",
                        goal.Target == 1 ? L.T("在一个游戏日通关 3 张不同的谱面")
                            : L.N("在 {1} 个游戏日，每天通关 3 张不同的谱面", "在 {1} 个游戏日，每天通关 3 张不同的谱面", count, target),
                        L.T("{0}；日子可以不连续", NewDay));
                case "RETRY":
                    return Look(goal, new Color32(152, 220, 124, 255), target + (goal.Target == 1 ? " RETRY" : " RETRIES"), "×" + target,
                        L.N("在同一张谱面上重试 {1} 次", "在同一张谱面上重试 {1} 次", count, target),
                        L.T("在暂停页或结算页点「重试」并成功开局才算，可以跨天累计；从曲库重新选曲不计"));
                case "COMBO":
                    return Look(goal, new Color32(255, 122, 134, 255), target + " COMBO", target,
                        L.T("单局最大连击达到 {0}，并通关", target), L.T("手动通关即可，不限谱面；段位中的曲目不计"));
                case "FC":
                    return Look(goal, new Color32(255, 198, 112, 255), Award("FULL COMBO", goal), Needs(goal),
                        goal.MinimumLevel == 0 ? L.T("在任意 Ranked 谱面取得全连")
                            // L10N: {1} is the number of charts, {2} the minimum level ("Lv.28"), {3} the minimum key count ("800 键").
                            : L.N("在 {1} 张 {2}+、{3}以上的谱面取得全连", "在 {1} 张 {2}+、{3}以上的谱面取得全连", count, target, level, keys),
                        L.T("{0}，同一张谱面只计 1 次；全 Perfect 也计为全连", RankedOnly));
                case "AP":
                    return Look(goal, new Color32(255, 150, 210, 255), Award("ALL PERFECT", goal), Needs(goal),
                        goal.MinimumLevel == 0 ? L.T("在任意 Ranked 谱面取得全 Perfect")
                            // L10N: {1} is the number of charts, {2} the minimum level ("Lv.28"), {3} the minimum key count ("800 键").
                            : L.N("在 {1} 张 {2}+、{3}以上的谱面取得全 Perfect", "在 {1} 张 {2}+、{3}以上的谱面取得全 Perfect", count, target, level, keys),
                        L.T("{0}，同一张谱面只计 1 次", RankedOnly));
                case "EAR":
                    return Look(goal, new Color32(126, 222, 226, 255), "PERFECT " + Percent(threshold), Percent(threshold),
                        // L10N: {1} is the number of plays, {2} the minimum level ("Lv.28"), {3} the minimum key count ("800 键"), {4} the Perfect rate to reach ("99.5%").
                        L.N("{1} 局 {2}+、{3}以上，Perfect 率不低于 {4}", "{1} 局 {2}+、{3}以上，Perfect 率不低于 {4}", count, target, level, keys,
                            Percent(threshold)),
                        L.T("{0}的通关局，可以重打同一张；按原始比例比较，不四舍五入", RankedOnly));
                case "GREAT":
                    return Look(goal, new Color32(214, 150, 255, 255), "ONE NOTE AWAY", "×" + target,
                        // L10N: {1} is the number of plays, {2} the minimum key count ("800 键").
                        L.N("{1} 局 {2}以上，通关且距全 Perfect 或全连恰差 1 个判定", "{1} 局 {2}以上，通关且距全 Perfect 或全连恰差 1 个判定",
                            count, target, keys),
                        L.T("差全 Perfect 指仅 1 个判定低于 Perfect，差全连指恰好断连 1 次。{0}。同一局只计 1 次", ComboBreakRule));
                case "LONG":
                    return Look(goal, new Color32(255, 170, 104, 255), threshold + " MINUTES", threshold + " MIN",
                        L.N("在 {0} 分钟以上的谱面取得 A 级或以上", "在 {0} 分钟以上的谱面取得 A 级或以上", threshold),
                        L.T("按完整曲长计算，不要求 Ranked"));
                case "DENSE":
                    return Look(goal, new Color32(255, 112, 156, 255), threshold + " NOTES / SEC", threshold + " / S",
                        // L10N: {1} is the minimum key count ("800 键").
                        L.N("在 {1}以上、每秒 {0} 键以上的谱面取得 S 级", "在 {1}以上、每秒 {0} 键以上的谱面取得 S 级", threshold, keys),
                        L.T("{0}；密度按总键数除以完整曲长计算", RankedOnly));
                case "FLICK":
                    return Look(goal, new Color32(255, 132, 176, 255), threshold + " FLICKS", threshold.ToString(CultureInfo.InvariantCulture),
                        L.N("通关有 {0} 个以上划键的谱面，划键判定均为 Perfect", "通关有 {0} 个以上划键的谱面，划键判定均为 Perfect", threshold),
                        L.T("带划动的尾键也计为划键；其余音符只需保证通关"));
                case "HOLD":
                    return Look(goal, new Color32(130, 226, 160, 255), threshold + " HOLDS × " + target, threshold + "+",
                        // L10N: {2} is how many holds a chart needs at least.
                        L.N("{1} 张有 {2} 条以上长按的谱面，计分中间点均为 Perfect", "{1} 张有 {2} 条以上长按的谱面，计分中间点均为 Perfect",
                            count, target, threshold),
                        L.T("首尾和其余音符只需保证通关，同一张谱面只计 1 次"));
                case "FCLVL":
                    return Look(goal, new Color32(255, 196, 96, 255), "FULL COMBO · LV." + goal.MinimumLevel, "LV " + goal.MinimumLevel,
                        L.T("在 1 张 {0} 及以上的 Ranked 谱面取得全连", level), L.T("全 Perfect 也计为全连；等级更高的谱面会一并达成前面的等级"));
                case "APLVL":
                    return Look(goal, new Color32(192, 154, 255, 255), "ALL PERFECT · LV." + goal.MinimumLevel, "LV " + goal.MinimumLevel,
                        L.T("在 1 张 {0} 及以上的 Ranked 谱面取得全 Perfect", level), L.T("等级更高的谱面会一并达成前面的等级"));
                case "SETLIST":
                    return Look(goal, new Color32(224, 214, 120, 255), target + " IN A DAY", "×" + target,
                        L.N("同一个游戏日在 {1} 张 Ranked 谱面取得 A 级以上", "同一个游戏日在 {1} 张 Ranked 谱面取得 A 级以上", count, target),
                        L.T("{0}；同一张谱面当天只算一次", NewDay));
                case "CHAIN":
                    return Look(goal, new Color32(255, 176, 88, 255), target + " IN A ROW", "×" + target,
                        L.N("连续 {1} 局在不同的 Ranked 谱面取得全连", "连续 {1} 局在不同的 Ranked 谱面取得全连", count, target),
                        L.T("失败、中途退出、重复谱面、Unranked 成绩或未全连都会中断；自动演奏和段位不影响连续"));
                case "REVIEW":
                    return Look(goal, new Color32(122, 170, 255, 255), target + " DAYS", target + " D",
                        L.N("在 {1} 个游戏日，对同一张谱面取得 S 级并全连", "在 {1} 个游戏日，对同一张谱面取得 S 级并全连", count, target),
                        L.T("{0}；{1}，日子可以不连续", RankedOnly, NewDay));
                case "STAIR":
                    return Look(goal, new Color32(142, 150, 255, 255), target + " STEPS UP", "×" + target,
                        L.N("连续 {1} 局全连，谱面等级一局比一局高", "连续 {1} 局全连，谱面等级一局比一局高", count, target),
                        // L10N: {1} is the lowest level the first chart may have ("Lv.25").
                        L.T("{0}，从 {1} 或以上起步；中间任何一局没有全连都要重来", RankedOnly, level));
                case "FIX":
                    return Look(goal, new Color32(120, 196, 214, 255), target + " MENDED", "×" + target,
                        goal.Target == 1 ? L.T("在同一张谱面先恰好断连 1 次并通关，再取得全连")
                            : L.N("在 {1} 张不同的谱面分别先恰好断连 1 次并通关，再取得全连", "在 {1} 张不同的谱面分别先恰好断连 1 次并通关，再取得全连",
                                count, target),
                        L.T("{0}。两次成绩须来自同一张谱面，中间可以打别的谱面", ComboBreakRule));
                case "B30":
                {
                    MedalEmblemArt.SeriesOf(goal.Id, out int tier);
                    return Look(goal, RankingTiers.Color(tier), "RANKING SCORE " + target, target,
                        L.T("Ranking Score 达到 {0}", target), L.T("按 Best 30 中的谱面积分合计"), goal.Id);
                }
                case "DAN":
                    return Look(goal, AchievementCopy.DanTint, "COURSE CLEAR", string.Empty,
                        L.T("首次通过任意一套段位"), L.T("打完段位的全部曲目时生命值大于 0 即为通过"));
                case "DANPASS":
                    return Look(goal, new Color32(150, 140, 255, 255), goal.Target == 1 ? "1 COURSE CLEAR" : target + " COURSE CLEARS", "×" + target,
                        L.N("通过 {1} 次段位", "通过 {1} 次段位", count, target), L.T("任何段位都算，可以重复挑战同一套"));
                case "GOLRIOLE":
                    return Look(goal, new Color32(255, 220, 140, 255), "PERFECT 99%", "×" + target,
                        L.N("通过 {1} 次段位，每首 Perfect 率不低于 99%", "通过 {1} 次段位，每首 Perfect 率不低于 99%", count, target),
                        L.T("整套中的每一首都须达到 99%；可以重复挑战同一套"));
                case "PRISM":
                    return Look(goal, new Color32(150, 170, 255, 255), "FIVE COLORS OF LIGHT", "AP ×5",
                        L.T("按红、黄、绿、蓝、紫的顺序连续 5 局取得全 Perfect"),
                        L.T("依次挑战 EXPERT、HARD、EASY、NORMAL、MASTER 五张不同的 Ranked 谱面。等级之和至少为 111"));
                case "ENCORE":
                    return Look(goal, new Color32(244, 112, 132, 255), "100TH ENCORE", "×100",
                        L.T("在同一张 Lv.33 及以上的 Ranked 谱面累计手动通关 100 次"), L.T("可以跨天累计，换谱或中途退出都会保留已有次数"));
                case "CODA":
                    return Look(goal, new Color32(240, 224, 190, 255), "FINALE", "AP ×4",
                        L.T("一次通过至少 4 首曲目的段位，每首均为全 Perfect"), L.T("每首都须是 Lv.32 及以上的 Ranked 谱面，第 5 首起同样检查"));
                default:
                    return null;
            }
        }

        private static AchievementLook Look(AchievementGoal goal, Color32 tint, string latin, string caption, string text, string rule,
            string emblem = null)
        {
            if (SpecialPlateArt.Has(goal.MedalFaceId)) emblem = goal.MedalFaceId;
            return new AchievementLook(goal.Title, latin, text, rule, AchievementCopy.CategoryOf(goal.Category), AchievementGlyph.Emblem,
                string.Empty, caption, tint, goal.MedalFrameTier, goal.MedalName, goal.MedalGrade, emblem ?? goal.Series);
        }

        /// <summary>"5 × FULL COMBO · LV.28+".</summary>
        private static string Award(string award, AchievementGoal goal) =>
            (goal.Target > 1 ? Number(goal.Target) + " × " : string.Empty) + award
            + (goal.MinimumLevel > 0 ? " · LV." + goal.MinimumLevel + "+" : string.Empty);

        /// <summary>"LV28+" under the emblem.</summary>
        private static string Needs(AchievementGoal goal) => goal.MinimumLevel == 0 ? string.Empty : "LV" + goal.MinimumLevel + "+";

        /// <summary>995 is 99.5%.</summary>
        private static string Percent(int perMille) => (perMille / 10d).ToString("0.#", CultureInfo.InvariantCulture) + "%";

        private static string Number(long value) => AchievementCopy.Number(value);

        private static string Short(long value) => AchievementCopy.Short(value);
    }
}
