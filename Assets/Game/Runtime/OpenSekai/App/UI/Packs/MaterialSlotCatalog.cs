using System;
using System.Collections.Generic;
using System.Text;
using OpenSekai.MaterialPacks;
using OpenSekai.Shared.Localization;
using UnityEngine;

namespace OpenSekai.App.UI
{
    /// <summary>
    /// What the resource pack page calls the nine categories and their slots. The registries in
    /// <c>OpenSekai.Core/Packaging</c> decide which slots exist; this only names them and sorts
    /// them into groups for display. A slot the rules here do not know still shows, under its key.
    /// </summary>
    internal static class MaterialSlotCatalog
    {
        internal readonly struct CategoryInfo
        {
            internal readonly string Id;
            internal readonly string Title;
            internal readonly string Eyebrow;
            internal readonly string Description;
            internal readonly Color32 Tint;
            internal readonly string[] BuiltinLabels;

            internal CategoryInfo(string id, string title, string eyebrow, string description, Color32 tint, params string[] builtin)
            {
                Id = id;
                Title = title;
                Eyebrow = eyebrow;
                Description = description;
                Tint = tint;
                BuiltinLabels = builtin;
            }
        }

        // The Chinese is kept here as written and translated in Category(): the table is built before the
        // language is loaded.
        private static readonly Dictionary<string, CategoryInfo> _categories = new Dictionary<string, CategoryInfo>(StringComparer.Ordinal)
        {
            [MaterialCategories.DJ] = new CategoryInfo(MaterialCategories.DJ, "DJ", "DJ", L.Mark("音符皮肤"), HomeTheme.Colors.Rose),
            [MaterialCategories.NOTES] = new CategoryInfo(MaterialCategories.NOTES, L.Mark("音符皮肤"), "NOTE SKIN",
                L.Mark("音头、长条、方向箭头、同时线"), HomeTheme.Colors.Rose, L.Mark("样式 1"), L.Mark("样式 2")),
            [MaterialCategories.HIT_FX] = new CategoryInfo(MaterialCategories.HIT_FX, L.Mark("打击特效"), "HIT EFFECTS",
                L.Mark("打击、长按、轨道反馈与演出"), HomeTheme.Colors.Violet, L.Mark("完整"), L.Mark("轻量")),
            [MaterialCategories.AUDIO] = new CategoryInfo(MaterialCategories.AUDIO, L.Mark("音效"), "SOUNDS",
                L.Mark("打击、循环、倒数与结算"), HomeTheme.Colors.Periwinkle, L.Mark("默认音效")),
            [MaterialCategories.JUDGMENT] = new CategoryInfo(MaterialCategories.JUDGMENT, L.Mark("判定文字"), "JUDGMENT",
                L.Mark("判定文字与快慢提示"), HomeTheme.Colors.Rose),
            [MaterialCategories.COMBO] = new CategoryInfo(MaterialCategories.COMBO, L.Mark("连击计数器"), "COMBO COUNTER",
                L.Mark("标签、数字与光晕"), HomeTheme.Colors.Violet),
            [MaterialCategories.LANE] = new CategoryInfo(MaterialCategories.LANE, L.Mark("轨道"), "LANE",
                L.Mark("轨道底板、分道线、判定线"), HomeTheme.Colors.Periwinkle),
            [MaterialCategories.BACKGROUND] = new CategoryInfo(MaterialCategories.BACKGROUND, L.Mark("背景"), "BACKGROUND",
                L.Mark("整组背景图层"), HomeTheme.Colors.Rose),
            [MaterialCategories.HUD] = new CategoryInfo(MaterialCategories.HUD, L.Mark("界面"), "HUD",
                L.Mark("分数、生命值、暂停、倒数与 AUTO"), HomeTheme.Colors.Violet),
            [MaterialCategories.RESULT_FX] = new CategoryInfo(MaterialCategories.RESULT_FX, L.Mark("结算特效"), "RESULT FX",
                L.Mark("结算模板部件与整段演出"), HomeTheme.Colors.Periwinkle),
        };

        /// <summary>The category's names in the player's language. Call while building a page.</summary>
        internal static CategoryInfo Category(string id)
        {
            if (!_categories.TryGetValue(id ?? string.Empty, out CategoryInfo info))
                return new CategoryInfo(id, id, id?.ToUpperInvariant(), string.Empty, HomeTheme.Colors.Violet);
            string[] builtin = info.BuiltinLabels == null ? null : Array.ConvertAll(info.BuiltinLabels, L.T);
            return new CategoryInfo(info.Id, L.T(info.Title), Eyebrow(info.Id) ?? info.Eyebrow, L.T(info.Description), info.Tint, builtin);
        }

        private static string Eyebrow(string id) => id switch
        {
            MaterialCategories.NOTES => L.Eyebrow("NOTE SKIN", "音符的样子"),
            MaterialCategories.HIT_FX => L.Eyebrow("HIT EFFECTS", "打中时的光效"),
            MaterialCategories.AUDIO => L.Eyebrow("SOUNDS", "打击与结算的声音"),
            MaterialCategories.JUDGMENT => L.Eyebrow("JUDGMENT", "判定与快慢"),
            MaterialCategories.COMBO => L.Eyebrow("COMBO COUNTER", "连击数"),
            MaterialCategories.LANE => L.Eyebrow("LANE", "音符落下的轨道"),
            MaterialCategories.BACKGROUND => L.Eyebrow("BACKGROUND", "打歌时的背景"),
            MaterialCategories.HUD => L.Eyebrow("HUD", "分数与生命"),
            MaterialCategories.RESULT_FX => L.Eyebrow("RESULT FX", "结算演出"),
            _ => null
        };

        /// <summary>The named set for a built-in category, "游戏默认" for the others.</summary>
        internal static string BuiltinLabel(string category, int set)
        {
            if (!_categories.TryGetValue(category ?? string.Empty, out CategoryInfo info)
                || info.BuiltinLabels == null || info.BuiltinLabels.Length == 0) return L.T("游戏默认");
            return L.T(info.BuiltinLabels[Mathf.Clamp(set - 1, 0, info.BuiltinLabels.Length - 1)]);
        }

        internal static string BuiltinLabel(string category, MaterialBuiltinSelection builtin) =>
            MaterialCategories.HasBuiltinSets(category) ? BuiltinLabel(category, (builtin ?? new MaterialBuiltinSelection()).Get(category)) : L.T("游戏默认");

        // ------------------------------------------------------------------ slots

        internal readonly struct SlotInfo
        {
            internal readonly string Name;
            internal readonly string Group;

            internal SlotInfo(string name, string group)
            {
                Name = name;
                Group = group;
            }
        }

        private static readonly Dictionary<string, SlotInfo> _audio = new Dictionary<string, SlotInfo>(StringComparer.Ordinal)
        {
            ["audio.tap"] = new SlotInfo(L.Mark("空敲"), L.Mark("打击")),
            ["audio.perfect"] = new SlotInfo(L.Mark("PERFECT 打击"), L.Mark("打击")),
            ["audio.great"] = new SlotInfo(L.Mark("GREAT 打击"), L.Mark("打击")),
            ["audio.good"] = new SlotInfo(L.Mark("GOOD 打击"), L.Mark("打击")),
            ["audio.critical"] = new SlotInfo(L.Mark("CRITICAL 打击"), L.Mark("打击")),
            ["audio.long"] = new SlotInfo(L.Mark("长条持续（循环）"), L.Mark("长条与连接点")),
            ["audio.longCritical"] = new SlotInfo(L.Mark("CRITICAL 长条持续（循环）"), L.Mark("长条与连接点")),
            ["audio.connect"] = new SlotInfo(L.Mark("连接点"), L.Mark("长条与连接点")),
            ["audio.connectCritical"] = new SlotInfo(L.Mark("CRITICAL 连接点"), L.Mark("长条与连接点")),
            ["audio.flick"] = new SlotInfo(L.Mark("划键"), L.Mark("划键与摩擦")),
            ["audio.flickCritical"] = new SlotInfo(L.Mark("CRITICAL 划键"), L.Mark("划键与摩擦")),
            ["audio.trace"] = new SlotInfo(L.Mark("摩擦（循环）"), L.Mark("划键与摩擦")),
            ["audio.traceCritical"] = new SlotInfo(L.Mark("CRITICAL 摩擦（循环）"), L.Mark("划键与摩擦")),
            ["audio.countdown"] = new SlotInfo(L.Mark("倒数"), L.Mark("倒数与结算")),
            ["audio.clear"] = new SlotInfo(L.Mark("通关"), L.Mark("倒数与结算")),
            ["audio.fullCombo"] = new SlotInfo("FULL COMBO", L.Mark("倒数与结算")),
            ["audio.allPerfect"] = new SlotInfo("ALL PERFECT", L.Mark("倒数与结算")),
            [MaterialPackAudio.COMPANION_COMBO] = new SlotInfo(L.Mark("连击语音"), L.Mark("伙伴")),
            [MaterialPackAudio.COMPANION_COMBO_ALT] = new SlotInfo(L.Mark("备用连击语音"), L.Mark("伙伴")),
            [MaterialPackAudio.COMPANION_HELLO] = new SlotInfo(L.Mark("见面语音"), L.Mark("伙伴")),
            [MaterialPackAudio.COMPANION_COACH] = new SlotInfo(L.Mark("训练语音"), L.Mark("伙伴")),
            [MaterialPackAudio.COMPANION_MEMORY] = new SlotInfo(L.Mark("纪念语音"), L.Mark("伙伴")),
            [MaterialPackAudio.COMPANION_BREAK] = new SlotInfo(L.Mark("断连语音"), L.Mark("伙伴")),
        };

        private static readonly Dictionary<string, string> _noteHeads = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["notes.notes_0"] = L.Mark("CRITICAL 宽音头"),
            ["notes.notes_1"] = L.Mark("长条头"),
            ["notes.notes_2"] = L.Mark("点按"),
            ["notes.notes_3"] = L.Mark("划键"),
            ["notes.notes_4"] = L.Mark("摩擦 / 摩擦长条"),
            ["notes.notes_5"] = L.Mark("CRITICAL 摩擦"),
            ["notes.notes_6"] = L.Mark("摩擦划键"),
            ["notes.notes_damage"] = L.Mark("伤害音符"),
            ["notes.notes_long_among"] = L.Mark("长条连接点"),
            ["notes.notes_long_among_crtcl"] = L.Mark("CRITICAL 连接点"),
            ["notes.notes_friction_among_long"] = L.Mark("摩擦图标"),
            ["notes.notes_friction_among_flick"] = L.Mark("摩擦划键图标"),
            ["notes.notes_friction_among_crtcl"] = L.Mark("CRITICAL 摩擦图标"),
            ["notes.line.long"] = L.Mark("长条条身"),
            ["notes.line.guide"] = L.Mark("引导线"),
            ["notes.line.simultaneous"] = L.Mark("同时线"),
        };

        private static readonly Dictionary<string, string> _words = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            // Hit effects.
            ["lane"] = L.Mark("轨道"), ["tap"] = L.Mark("空敲"), ["normal"] = string.Empty, ["critical"] = "CRITICAL", ["flick"] = L.Mark("划键"),
            ["trace"] = L.Mark("摩擦"), ["tick"] = L.Mark("连接点"), ["long"] = L.Mark("长条"), ["hold"] = L.Mark("持续"), ["aura"] = L.Mark("光圈"),
            ["particles"] = L.Mark("粒子"), ["flash"] = L.Mark("闪光"), ["trail"] = L.Mark("拖尾"), ["perfect"] = "PERFECT", ["great"] = "GREAT",
            ["good"] = "GOOD", ["screen"] = L.Mark("全屏"), ["damage"] = L.Mark("伤害"),
            // HUD.
            ["score"] = L.Mark("分数"), ["life"] = L.Mark("生命"), ["add"] = L.Mark("加分"), ["auto"] = "AUTO", ["continuous"] = L.Mark("连续自动"),
            ["countdown"] = L.Mark("倒数"), ["layout"] = L.Mark("布局"), ["base"] = L.Mark("底板"), ["gaugeBase"] = L.Mark("进度槽"), ["gauge"] = L.Mark("进度填充"),
            ["rankPlate"] = L.Mark("成绩评级底板"), ["skill"] = L.Mark("技能高亮"), ["normalGauge"] = L.Mark("普通填充"), ["damageGauge"] = L.Mark("受伤填充"),
            ["icon"] = L.Mark("心形"), ["pause"] = L.Mark("暂停"), ["pauseDisabled"] = L.Mark("暂停（禁用）"), ["skip"] = L.Mark("跳过"), ["label"] = L.Mark("标识"),
            ["shade"] = L.Mark("遮罩"), ["text"] = L.Mark("文字"), ["ring"] = L.Mark("圆环"), ["marker"] = L.Mark("分数线"), ["line"] = L.Mark("线条"),
            ["digit"] = L.Mark("数字"), ["outline"] = L.Mark("描边"), ["plus"] = L.Mark("正号"), ["minus"] = L.Mark("负号"), ["rank"] = L.Mark("评级"),
            ["rankLabel"] = L.Mark("RANK 标签"),
            // Result effects.
            ["failure"] = L.Mark("失败"), ["lifeZero"] = L.Mark("生命耗尽"), ["clear"] = L.Mark("通关"), ["fullCombo"] = "FULL COMBO",
            ["allPerfect"] = "ALL PERFECT", ["background"] = L.Mark("结算背景"), ["flare"] = L.Mark("光芒"), ["mesh"] = L.Mark("网格"),
            ["glow"] = L.Mark("光晕"), ["circle"] = L.Mark("圆环"), ["bang"] = L.Mark("感叹号"), ["bang1"] = L.Mark("感叹号 1"), ["bang2"] = L.Mark("感叹号 2"),
        };

        private static readonly Dictionary<string, string> _hudGroups = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["score"] = L.Mark("分数面板"), ["life"] = L.Mark("生命面板"), ["add"] = L.Mark("加分数字"), ["auto"] = L.Mark("AUTO 标识"),
            ["continuous"] = L.Mark("连续自动打歌"), ["countdown"] = L.Mark("倒数"),
        };

        /// <summary>The slot's name and group in the player's language. Call while building a page.</summary>
        internal static SlotInfo Slot(string category, string slot)
        {
            if (string.IsNullOrEmpty(slot)) return new SlotInfo(string.Empty, string.Empty);
            switch (category)
            {
                case MaterialCategories.DJ:
                    return new SlotInfo(slot switch
                    {
                        "dj.record" => "VINYL", "dj.tap" => L.T("点击"), "dj.scratch" => "SCRATCH",
                        "dj.impact" => L.T("打击特效"), "dj.lane" => L.T("轨道"), _ => L.T("背景")
                    }, "DJ");
                case MaterialCategories.AUDIO:
                    if (MaterialPackAudio.IsDj(slot))
                        return new SlotInfo(slot == MaterialPackAudio.DJ_TAP ? "DJ TAP" :
                            slot == MaterialPackAudio.DJ_FORWARD ? "SCRATCH +" : "SCRATCH −", "DJ");
                    return _audio.TryGetValue(slot, out SlotInfo audio) ? new SlotInfo(L.T(audio.Name), L.T(audio.Group)) : new SlotInfo(slot, L.T("其他"));
                case MaterialCategories.NOTES:
                    return NoteSlot(slot);
                case MaterialCategories.JUDGMENT:
                    return JudgmentSlot(slot);
                case MaterialCategories.COMBO:
                    return ComboSlot(slot);
                case MaterialCategories.LANE:
                    return new SlotInfo(slot switch
                    {
                        MaterialLaneSlots.BASE => L.T("轨道底板"),
                        MaterialLaneSlots.DIVIDERS => L.T("分道线"),
                        MaterialLaneSlots.JUDGE_LINE => L.T("判定线"),
                        MaterialLaneSlots.STAGE_FLOOR => L.T("动态舞台轨道底板"),
                        MaterialLaneSlots.STAGE_DIVIDER => L.T("动态舞台分道线"),
                        MaterialLaneSlots.STAGE_BORDER => L.T("动态舞台边线"),
                        MaterialLaneSlots.STAGE_JUDGE_LINE => L.T("动态舞台判定线"),
                        MaterialLaneSlots.STAGE_JUDGE_TICK => L.T("动态舞台判定线刻度"),
                        MaterialLaneSlots.STAGE_JUDGE_EDGE => L.T("动态舞台判定线两端边条"),
                        _ => slot
                    }, L.T("轨道"));
                case MaterialCategories.BACKGROUND:
                    return new SlotInfo(L.T("整组背景图层"), L.T("背景"));
                case MaterialCategories.HIT_FX:
                    return HitFxSlot(slot);
                case MaterialCategories.HUD:
                    return HudSlot(slot);
                case MaterialCategories.RESULT_FX:
                    return ResultSlot(slot);
                default:
                    return new SlotInfo(slot, L.T("其他"));
            }
        }

        private static SlotInfo NoteSlot(string slot)
        {
            if (_noteHeads.TryGetValue(slot, out string name))
            {
                string group = slot.StartsWith("notes.line.", StringComparison.Ordinal) ? L.T("线条")
                    : slot.Contains("among") ? L.T("连接点与图标") : L.T("音头");
                return new SlotInfo(L.T(name), group);
            }

            const string ARROW = "notes.notes_flick_arrow_";
            if (slot.StartsWith(ARROW, StringComparison.Ordinal))
            {
                string rest = slot.Substring(ARROW.Length);
                bool critical = rest.StartsWith("crtcl_", StringComparison.Ordinal);
                if (critical) rest = rest.Substring("crtcl_".Length);
                bool down = rest.EndsWith("_down", StringComparison.Ordinal);
                if (down) rest = rest.Substring(0, rest.Length - "_down".Length);
                bool diagonal = rest.EndsWith("_diagonal", StringComparison.Ordinal);
                if (diagonal) rest = rest.Substring(0, rest.Length - "_diagonal".Length);
                string width = rest.TrimStart('0');
                string label = down ? (diagonal ? L.T("斜下划箭头") : L.T("直下划箭头")) : (diagonal ? L.T("斜划箭头") : L.T("直划箭头"));
                // L10N: {0} is the kind of flick arrow, {1} the width of the note it is drawn for, in lanes.
                label = L.T("{0} · 宽 {1}", label, width);
                return new SlotInfo(critical ? "CRITICAL " + label : label,
                    critical ? L.T("CRITICAL 方向箭头") : L.T("方向箭头"));
            }

            return new SlotInfo(slot, L.T("其他"));
        }

        private static SlotInfo JudgmentSlot(string slot)
        {
            switch (slot)
            {
                case "judgment.fast": return new SlotInfo("FAST", L.T("快慢提示"));
                case "judgment.late": return new SlotInfo("LATE", L.T("快慢提示"));
                case "judgment.flickMiss": return new SlotInfo(L.T("划键 MISS"), L.T("判定文字"));
                default:
                    string word = slot.StartsWith("judgment.", StringComparison.Ordinal) ? slot.Substring("judgment.".Length) : slot;
                    return new SlotInfo(word.ToUpperInvariant(), L.T("判定文字"));
            }
        }

        private static SlotInfo ComboSlot(string slot)
        {
            bool allPerfect = slot.StartsWith("combo.ap.", StringComparison.Ordinal);
            bool glow = !allPerfect && slot.StartsWith("combo.glow.", StringComparison.Ordinal);
            string group = allPerfect ? "ALL PERFECT" : glow ? L.T("光晕") : L.T("普通");
            int digit = slot.LastIndexOf(".digit.", StringComparison.Ordinal);
            string name = slot.EndsWith(".label", StringComparison.Ordinal) ? L.T("COMBO 标签")
                : digit >= 0 ? L.T("数字 {0}", slot.Substring(digit + ".digit.".Length))
                : null;
            if (name == null) return new SlotInfo(slot, group);
            return new SlotInfo(allPerfect ? "AP " + name : glow ? L.T("光晕 · {0}", name) : name, group);
        }

        private static SlotInfo HitFxSlot(string slot)
        {
            string[] parts = Parts(slot, "hitFx.");
            bool critical = Array.IndexOf(parts, "critical") >= 0;
            string group;
            if (Array.IndexOf(parts, "lane") >= 0) group = L.T("轨道反馈");
            else if (Array.IndexOf(parts, "screen") >= 0) group = L.T("全屏演出");
            else if (Array.IndexOf(parts, "flick") >= 0) group = L.T("划键");
            else if (Array.IndexOf(parts, "trace") >= 0) group = L.T("摩擦");
            else if (Array.IndexOf(parts, "long") >= 0 || Array.IndexOf(parts, "tick") >= 0) group = L.T("长条与连接点");
            else group = L.T("打击");
            if (critical) group = "CRITICAL " + group;
            return new SlotInfo(Words(parts), group);
        }

        private static SlotInfo HudSlot(string slot)
        {
            if (slot == MaterialHudSlots.COMPANION_HELLO) return new SlotInfo(L.T("问候姿态"), L.T("伙伴"));
            if (slot == MaterialHudSlots.COMPANION_COACH) return new SlotInfo(L.T("指导姿态"), L.T("伙伴"));
            if (slot == MaterialHudSlots.COMPANION_MEMORY) return new SlotInfo(L.T("纪念姿态"), L.T("伙伴"));
            if (slot == MaterialHudSlots.COMPANION_IDLE) return new SlotInfo(L.T("伙伴"), L.T("伙伴"));
            string[] parts = Parts(slot, "hud.");
            if (parts.Length == 0) return new SlotInfo(slot, L.T("其他"));
            string group = _hudGroups.TryGetValue(parts[0], out string known) ? L.T(known) : L.T("其他");
            if (parts.Length > 1 && (parts[1] == "digit" || parts[1] == "outline") && parts[0] != "add")
                group = parts[0] == "score" ? L.T("分数数字") : parts[0] == "life" ? L.T("生命数字") : L.T("数字");
            else if (parts.Length > 1 && parts[1] == "marker") group = L.T("分数线");
            else if (parts.Length > 1 && (parts[1] == "rank" || parts[1] == "rankLabel")) group = L.T("评级");
            return new SlotInfo(Words(parts), group);
        }

        private static SlotInfo ResultSlot(string slot)
        {
            if (slot == MaterialResultFxSlots.BACKGROUND) return new SlotInfo(L.T("结算背景"), L.T("结算背景"));
            string[] parts = Parts(slot, "resultFx.");
            if (parts.Length == 0) return new SlotInfo(slot, L.T("其他"));
            string group = _words.TryGetValue(parts[0], out string name) ? L.T(name) : parts[0];
            // L10N: {0} is a result effect (clear, full combo…); the slot is the whole animation, not one part of it.
            if (parts.Length == 1) return new SlotInfo(L.T("{0} · 整段演出", group), group);
            string part = parts[1];
            string label = part == "layout" ? L.T("布局")
                : _words.TryGetValue(part, out string word) ? L.T(word)
                // L10N: {0} is a letter of the word drawn in the result effect.
                : L.T("字母 {0}", part);
            return new SlotInfo(group + " · " + label, group);
        }

        private static string[] Parts(string slot, string prefix)
        {
            string rest = slot.StartsWith(prefix, StringComparison.Ordinal) ? slot.Substring(prefix.Length) : slot;
            return rest.Split('.');
        }

        private static string Words(string[] parts)
        {
            var builder = new StringBuilder();
            foreach (string part in parts)
            {
                string word = _words.TryGetValue(part, out string known) ? L.T(known) : part;
                if (word.Length == 0) continue;
                if (builder.Length > 0) builder.Append(' ');
                builder.Append(word);
            }

            return builder.Length > 0 ? builder.ToString() : string.Join(".", parts);
        }
    }
}
